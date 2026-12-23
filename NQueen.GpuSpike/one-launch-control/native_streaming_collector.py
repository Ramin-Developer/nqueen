"""Read-only PDH streaming provider. No CUDA import, initialization or workload.

A usable baseline requires two consecutive valid owner-instance snapshots from
one persistent query, after priming. This is not proof of GPU timing coverage.
The native source is intentionally not invoked by the CPU bootstrap tests.
"""

import ctypes
from ctypes import wintypes
from datetime import datetime, timezone
import math
import re
import threading
import time


class _Value(ctypes.Structure):
    _fields_ = [('status', wintypes.DWORD), ('value', ctypes.c_double)]


class _Item(ctypes.Structure):
    _fields_ = [('name', ctypes.c_void_p), ('formatted', _Value)]


class _RawValue(ctypes.Structure):
    _fields_ = [('status', wintypes.DWORD), ('timestamp', wintypes.FILETIME),
                ('first', ctypes.c_longlong), ('second', ctypes.c_longlong),
                ('multi_count', wintypes.DWORD)]


class _RawItem(ctypes.Structure):
    _fields_ = [('name', ctypes.c_void_p), ('raw', _RawValue)]


class NativePdhSource:
    PATH = r'\GPU Engine(*)\Utilization Percentage'
    MORE_DATA = 0x800007D2
    MAX_BYTES = 16 * 1024 * 1024
    MAX_ITEMS = 65536

    def __init__(self):
        self._query = wintypes.HANDLE()
        self._counter = wintypes.HANDLE()
        self._last_raw = None
        self._api = ctypes.WinDLL('pdh.dll', use_last_error=True, winmode=0x800)
        for name, args in {
            'PdhOpenQueryW': [wintypes.LPCWSTR, ctypes.c_size_t, ctypes.POINTER(wintypes.HANDLE)],
            'PdhAddEnglishCounterW': [wintypes.HANDLE, wintypes.LPCWSTR, ctypes.c_size_t,
                                     ctypes.POINTER(wintypes.HANDLE)],
            'PdhCollectQueryData': [wintypes.HANDLE],
            'PdhGetFormattedCounterArrayW': [wintypes.HANDLE, wintypes.DWORD,
                ctypes.POINTER(wintypes.DWORD), ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p],
            'PdhGetRawCounterArrayW': [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD),
                ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p],
            'PdhCloseQuery': [wintypes.HANDLE],
        }.items():
            function = getattr(self._api, name)
            function.argtypes = args
            function.restype = wintypes.DWORD
        self._check(self._api.PdhOpenQueryW(None, 0, ctypes.byref(self._query)), 'PdhOpenQueryW')
        try:
            self._check(self._api.PdhAddEnglishCounterW(self._query, self.PATH, 0,
                        ctypes.byref(self._counter)), 'PdhAddEnglishCounterW')
            # Rate counters need an initial collection before formatted samples.
            self._check(self._api.PdhCollectQueryData(self._query), 'PdhCollectQueryData(prime)')
        except OSError as error:
            try:
                self.close()
            except OSError as cleanup:
                raise ExceptionGroup('PDH setup and cleanup failed', [error, cleanup]) from None
            raise

    @staticmethod
    def _check(status, operation):
        if status != 0:
            raise OSError(f'{operation} failed with PDH status 0x{status:08x}')

    @staticmethod
    def _read_array(counter, function, item_type, unpack, operation, arguments=()):
        for _ in range(4):
            size, count = wintypes.DWORD(), wintypes.DWORD()
            status = function(counter, *arguments, ctypes.byref(size), ctypes.byref(count), None)
            if status != NativePdhSource.MORE_DATA or not 0 < size.value <= NativePdhSource.MAX_BYTES:
                raise OSError(f'{operation} size unavailable/invalid: 0x{status:08x}')
            allocated = size.value
            buffer = ctypes.create_string_buffer(allocated)
            status = function(counter, *arguments, ctypes.byref(size), ctypes.byref(count), buffer)
            if status == NativePdhSource.MORE_DATA:
                continue
            NativePdhSource._check(status, operation)
            if size.value > allocated or count.value > min(
                    NativePdhSource.MAX_ITEMS, allocated // ctypes.sizeof(item_type)):
                raise ValueError(f'{operation} exceeds its allocation or item cap')
            items = ctypes.cast(buffer, ctypes.POINTER(item_type))
            start = ctypes.addressof(buffer)
            result = []
            for index in range(count.value):
                address = items[index].name
                if not address or not start <= address < start + allocated:
                    raise ValueError(f'{operation} instance name is outside its buffer')
                capacity = min(512, (start + allocated - address) // ctypes.sizeof(ctypes.c_wchar))
                text = ctypes.wstring_at(address, capacity)
                if '\0' not in text:
                    raise ValueError(f'{operation} instance name is unterminated or too long')
                result.append((text.split('\0', 1)[0], *unpack(items[index])))
            return result
        raise OSError(f'{operation} array repeatedly changed size; no stable snapshot')

    @staticmethod
    def _unpack_formatted(item):
        return int(item.formatted.status), float(item.formatted.value)

    @staticmethod
    def _unpack_raw(item):
        raw = item.raw
        timestamp = (int(raw.timestamp.dwHighDateTime) << 32) | int(raw.timestamp.dwLowDateTime)
        return (int(raw.status), timestamp, int(raw.first), int(raw.second), int(raw.multi_count))

    def read(self):
        if not self._query:
            raise ValueError('PDH query is closed')
        self._last_raw = None
        self._check(self._api.PdhCollectQueryData(self._query), 'PdhCollectQueryData')
        formatted = self._read_array(self._counter, self._api.PdhGetFormattedCounterArrayW, _Item,
                                     self._unpack_formatted, 'PdhGetFormattedCounterArrayW', (0x200,))
        raw = self._read_array(self._counter, self._api.PdhGetRawCounterArrayW, _RawItem,
                               self._unpack_raw, 'PdhGetRawCounterArrayW')
        if ({name.casefold() for name, *_ in formatted} !=
                {name.casefold() for name, *_ in raw}):
            raise ValueError('formatted and raw PDH instance arrays differ for the collected query')
        self._last_raw = raw
        return formatted

    def read_raw(self):
        if self._last_raw is None:
            raise ValueError('raw PDH values are unavailable before a successful read')
        return list(self._last_raw)

    def close(self):
        self._last_raw = None
        if self._query:
            query, self._query = self._query, wintypes.HANDLE()
            self._check(self._api.PdhCloseQuery(query), 'PdhCloseQuery')


class StreamingCollector:
    INTERVAL = 0.5
    MAX_SAMPLES = 80

    def __init__(self, identity, source_factory, journal, check_owner):
        self.identity = identity
        self._source_factory = source_factory
        self._journal = journal
        self._check_owner = check_owner
        self._stop = threading.Event()
        self._condition = threading.Condition()
        self._error = None
        self._samples = []
        self._thread = None
        self._closed = False
        self._baseline = None

    def _sample(self, records, before, after, raw_records=None):
        raw_by_name = None
        if raw_records is not None:
            raw_by_name = {}
            for raw_record in raw_records:
                if not isinstance(raw_record, (tuple, list)) or len(raw_record) != 6:
                    raise ValueError('invalid raw PDH record shape')
                raw_name = raw_record[0]
                if not isinstance(raw_name, str) or raw_name.casefold() in raw_by_name:
                    raise ValueError('invalid or duplicate raw PDH instance name')
                raw_by_name[raw_name.casefold()] = raw_record[1:]
        adapter = self.identity['Adapter']
        luid = f'0x{adapter["DxgiLuid"] >> 32:08x}_0x{adapter["DxgiLuid"] & 0xffffffff:08x}'
        marker = '_luid_' + luid
        pattern = re.compile(r'pid_(\d+)_luid_' + re.escape(luid)
                             + r'_phys_(\d+)_eng_(\d+)_engtype_(.+)', re.IGNORECASE)
        selected = set()
        owned = []
        for name, status, value in records:
            if not isinstance(name, str):
                raise ValueError('PDH returned a missing instance name')
            if marker not in name.lower():
                continue
            match = pattern.fullmatch(name)
            if not match:
                raise ValueError('malformed selected-adapter PDH instance')
            pid, physical, engine = map(int, match.group(1, 2, 3))
            if physical != adapter['PhysicalFilter']:
                continue
            key = name.lower()
            if key in selected:
                raise ValueError('duplicate selected-adapter PDH instance')
            selected.add(key)
            if pid != self.identity['Owner']['Pid']:
                continue
            if (type(status) is not int or status not in (0, 1) or isinstance(value, bool)
                    or not isinstance(value, (int, float)) or not math.isfinite(value) or not 0 <= value <= 100):
                raise ValueError('invalid owner PDH formatted sample')
            item = {'instance': key, 'status': status, 'value': value,
                    'physical': physical, 'engine': engine, 'kind': match[4]}
            if raw_by_name is not None:
                raw = raw_by_name.get(key)
                if raw is None:
                    raise ValueError('owner instance missing from raw PDH array')
                raw_status, raw_timestamp, first, second, multi_count = raw
                if (type(raw_status) is not int or raw_status not in (0, 1)
                        or type(raw_timestamp) is not int or raw_timestamp <= 0
                        or any(type(value) is not int for value in (first, second, multi_count))):
                    raise ValueError('invalid owner raw PDH sample')
                item.update(rawStatus=raw_status, rawTimestampFileTimeLocal=raw_timestamp,
                            rawFirstValue=first, rawSecondValue=second, rawMultiCount=multi_count)
            owned.append(item)
            if len(owned) > 128:
                raise ValueError('owned counter evidence exceeds its per-sample cap')
        if not selected:
            raise ValueError('no selected-adapter instances; not a baseline')
        if not owned:
            raise ValueError('inconclusive: no owner instances after setup; absence cannot establish baseline readiness')
        return {'beforeNs': before, 'afterNs': after, 'utc': datetime.now(timezone.utc).isoformat(),
                'selectedCount': len(selected), 'owned': owned,
                'rawTimestampSemantics': 'LOCAL_FILETIME_COLLECTION_TIMESTAMP_NOT_MEASUREMENT_INTERVAL',
                'measurementIntervals': 'UNVERIFIED_HOST_QUERY_BOUNDARIES_ONLY'}

    def _pump(self):
        source = None
        error = None
        try:
            self._check_owner()
            source = self._source_factory()
            previous = None
            for _ in range(self.MAX_SAMPLES):
                if self._stop.wait(self.INTERVAL):
                    return
                self._check_owner()
                before = time.monotonic_ns()
                records = source.read()
                read_raw = getattr(source, 'read_raw', None)
                raw_records = read_raw() if callable(read_raw) else None
                after = time.monotonic_ns()
                self._check_owner()
                sample = self._sample(records, before, after, raw_records)
                names = {record['instance'] for record in sample['owned']}
                if previous is not None and names != previous:
                    raise ValueError('owner instance continuity lost; no rate baseline assumed for churn')
                previous = names
                self._journal.write('counter-sample', sample)
                with self._condition:
                    self._samples.append(sample)
                    self._condition.notify_all()
            raise TimeoutError('streaming collector sample cap reached')
        except BaseException as caught:
            # Thread failures must reach the waiting supervisor, not disappear in stderr.
            error = caught
        finally:
            if source is not None:
                try:
                    source.close()
                except BaseException as cleanup:
                    error = cleanup if error is None else BaseExceptionGroup('Collection and PDH cleanup failed', [error, cleanup])
            with self._condition:
                self._error = error
                self._closed = True
                self._condition.notify_all()

    def _wait(self, minimum, deadline, after_ns=0):
        with self._condition:
            while True:
                if self._error is not None:
                    raise self._error
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise TimeoutError('streaming baseline/completion deadline expired')
                if len(self._samples) >= minimum and self._samples[-1]['beforeNs'] > after_ns:
                    return self._snapshot()
                if self._closed:
                    raise ValueError('streaming collector stopped before required observation')
                self._condition.wait(min(remaining, 0.05))

    def _snapshot(self):
        return {'Identity': self.identity, 'FirstTimestamp': self._samples[0]['beforeNs'],
                'LastTimestamp': self._samples[-1]['afterNs'], 'TimestampFrequency': 1_000_000_000,
                'ObservedUtc': self._samples[-1]['utc'], 'ValidSamples': len(self._samples)}

    def start(self, deadline):
        if self._thread is not None:
            raise ValueError('streaming collector is single-use')
        self._thread = threading.Thread(target=self._pump, name='diagnostic-pdh', daemon=True)
        self._thread.start()
        self._baseline = self._wait(2, deadline)
        return self._baseline

    def check(self):
        with self._condition:
            if self._error is not None:
                raise self._error
            if self._closed:
                raise ValueError('streaming collector stopped unexpectedly')
        self._check_owner()

    def finish(self, deadline):
        if self._baseline is None:
            raise ValueError('completion without baseline')
        # Require a fresh sample whose query starts after worker completion was received.
        received = time.monotonic_ns()
        return self._wait(self._baseline['ValidSamples'] + 1, deadline, received)

    def close(self):
        self._stop.set()
        if self._thread is not None:
            self._thread.join(1)
            if self._thread.is_alive():
                raise TimeoutError('native collector did not stop; native calls are not hard-bounded')
        if self._error is not None:
            raise self._error
