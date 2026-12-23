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


class NativePdhSource:
    PATH = r'\GPU Engine(*)\Utilization Percentage'
    MORE_DATA = 0x800007D2
    MAX_BYTES = 16 * 1024 * 1024
    MAX_ITEMS = 65536

    def __init__(self):
        self._query = wintypes.HANDLE()
        self._counter = wintypes.HANDLE()
        self._api = ctypes.WinDLL('pdh.dll', use_last_error=True, winmode=0x800)
        for name, args in {
            'PdhOpenQueryW': [wintypes.LPCWSTR, ctypes.c_size_t, ctypes.POINTER(wintypes.HANDLE)],
            'PdhAddEnglishCounterW': [wintypes.HANDLE, wintypes.LPCWSTR, ctypes.c_size_t,
                                     ctypes.POINTER(wintypes.HANDLE)],
            'PdhCollectQueryData': [wintypes.HANDLE],
            'PdhGetFormattedCounterArrayW': [wintypes.HANDLE, wintypes.DWORD,
                ctypes.POINTER(wintypes.DWORD), ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p],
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

    def read(self):
        if not self._query:
            raise ValueError('PDH query is closed')
        self._check(self._api.PdhCollectQueryData(self._query), 'PdhCollectQueryData')
        for _ in range(4):
            size, count = wintypes.DWORD(), wintypes.DWORD()
            status = self._api.PdhGetFormattedCounterArrayW(self._counter, 0x200,
                ctypes.byref(size), ctypes.byref(count), None)
            if status != self.MORE_DATA or not 0 < size.value <= self.MAX_BYTES:
                raise OSError(f'PDH array size unavailable/invalid: 0x{status:08x}')
            allocated = size.value
            buffer = ctypes.create_string_buffer(allocated)
            status = self._api.PdhGetFormattedCounterArrayW(self._counter, 0x200,
                ctypes.byref(size), ctypes.byref(count), buffer)
            if status == self.MORE_DATA:
                continue
            self._check(status, 'PdhGetFormattedCounterArrayW')
            if size.value > allocated or count.value > min(self.MAX_ITEMS, allocated // ctypes.sizeof(_Item)):
                raise ValueError('PDH array exceeds its allocation or item cap')
            items = ctypes.cast(buffer, ctypes.POINTER(_Item))
            start = ctypes.addressof(buffer)
            result = []
            for i in range(count.value):
                address = items[i].name
                if not address or not start <= address < start + allocated:
                    raise ValueError('PDH instance name is outside its buffer')
                capacity = min(512, (start + allocated - address) // ctypes.sizeof(ctypes.c_wchar))
                text = ctypes.wstring_at(address, capacity)
                if '\0' not in text:
                    raise ValueError('PDH instance name is unterminated or too long')
                result.append((text.split('\0', 1)[0], int(items[i].formatted.status),
                               float(items[i].formatted.value)))
            return result
        raise OSError('PDH array repeatedly changed size; no stable snapshot')

    def close(self):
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

    def _sample(self, records, before, after):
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
            owned.append({'instance': key, 'status': status, 'value': value,
                          'physical': physical, 'engine': engine, 'kind': match[4]})
            if len(owned) > 128:
                raise ValueError('owned counter evidence exceeds its per-sample cap')
        if not selected:
            raise ValueError('no selected-adapter instances; not a baseline')
        if not owned:
            raise ValueError('inconclusive: no owner instances after setup; absence cannot establish baseline readiness')
        return {'beforeNs': before, 'afterNs': after, 'utc': datetime.now(timezone.utc).isoformat(),
                'selectedCount': len(selected), 'owned': owned,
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
                after = time.monotonic_ns()
                self._check_owner()
                sample = self._sample(records, before, after)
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
