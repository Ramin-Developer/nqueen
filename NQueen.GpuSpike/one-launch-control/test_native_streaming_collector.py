import ctypes
from ctypes import wintypes
import json
import math
import struct
import sys
import time
import unittest
from unittest import mock

import native_streaming_collector as streaming
import owned_pipe_bootstrap as bootstrap


class FakePdh:
    def __init__(self):
        self.fail_add = self.fail_collect = self.fail_close = 0
        self.bad_length = self.bad_name = self.oversized = self.churn = False
        self.raw_bad_length = self.raw_bad_name = self.raw_oversized = self.raw_churn = False
        self.raw_mismatch = False
        self.raw_timestamp = 134000000000000000
        self.counter_handle = 789
        self.name = 'pid_42_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_Compute'
        self.PdhOpenQueryW = mock.Mock(side_effect=self.open)
        self.PdhAddEnglishCounterW = mock.Mock(side_effect=self.add)
        self.PdhCollectQueryData = mock.Mock(side_effect=lambda query: self.fail_collect)
        self.PdhCloseQuery = mock.Mock(side_effect=lambda query: self.fail_close)
        self.PdhGetFormattedCounterArrayW = mock.Mock(side_effect=self.array)
        self.PdhGetRawCounterArrayW = mock.Mock(side_effect=self.raw_array)

    def open(self, source, user, query):
        ctypes.cast(query, ctypes.POINTER(wintypes.HANDLE))[0] = 123
        return 0

    def add(self, query, path, user, counter):
        if self.fail_add:
            return self.fail_add
        ctypes.cast(counter, ctypes.POINTER(wintypes.HANDLE))[0] = self.counter_handle
        return 0

    def array(self, counter, format, size, count, buffer):
        bytes_pointer = ctypes.cast(size, ctypes.POINTER(wintypes.DWORD))
        count_pointer = ctypes.cast(count, ctypes.POINTER(wintypes.DWORD))
        capacity = ctypes.sizeof(streaming._Item) + (len(self.name) + 1) * ctypes.sizeof(ctypes.c_wchar)
        bytes_pointer[0] = 17 * 1024 * 1024 if self.oversized else capacity
        count_pointer[0] = 1
        if buffer is None or self.churn:
            return streaming.NativePdhSource.MORE_DATA
        if self.bad_length:
            count_pointer[0] = 99999
            return 0
        address = ctypes.addressof(buffer)
        item = ctypes.cast(buffer, ctypes.POINTER(streaming._Item))
        string = ctypes.create_unicode_buffer(self.name)
        ctypes.memmove(address + ctypes.sizeof(streaming._Item), string, ctypes.sizeof(string))
        item[0].name = 1 if self.bad_name else address + ctypes.sizeof(streaming._Item)
        item[0].formatted.status = 0
        item[0].formatted.value = 12.5
        return 0

    def raw_array(self, counter, size, count, buffer):
        bytes_pointer = ctypes.cast(size, ctypes.POINTER(wintypes.DWORD))
        count_pointer = ctypes.cast(count, ctypes.POINTER(wintypes.DWORD))
        raw_name = self.name + '_different' if self.raw_mismatch else self.name
        capacity = ctypes.sizeof(streaming._RawItem) + (len(raw_name) + 1) * ctypes.sizeof(ctypes.c_wchar)
        bytes_pointer[0] = 17 * 1024 * 1024 if self.raw_oversized else capacity
        count_pointer[0] = 1
        if buffer is None or self.raw_churn:
            return streaming.NativePdhSource.MORE_DATA
        if self.raw_bad_length:
            count_pointer[0] = 99999
            return 0
        address = ctypes.addressof(buffer)
        item = ctypes.cast(buffer, ctypes.POINTER(streaming._RawItem))
        string = ctypes.create_unicode_buffer(raw_name)
        ctypes.memmove(address + ctypes.sizeof(streaming._RawItem), string, ctypes.sizeof(string))
        item[0].name = 1 if self.raw_bad_name else address + ctypes.sizeof(streaming._RawItem)
        raw = item[0].raw
        raw.status = 0
        self.raw_timestamp += 10_000_000
        raw.timestamp.dwLowDateTime = self.raw_timestamp & 0xffffffff
        raw.timestamp.dwHighDateTime = self.raw_timestamp >> 32
        raw.first = 111
        raw.second = 222
        raw.multi_count = 1
        return 0


class NativeInteropTests(unittest.TestCase):
    def test_native_source_primes_once_and_copies_bounded_formatted_array(self):
        api = FakePdh()
        with mock.patch.object(ctypes, 'WinDLL', return_value=api) as load:
            source = streaming.NativePdhSource()
            self.assertEqual([(api.name, 0, 12.5)], source.read())
            raw = source.read_raw()
            self.assertEqual([(api.name, 0, api.raw_timestamp, 111, 222, 1)], raw)
            self.assertEqual([(api.name, 0, 12.5)], source.read())
            source.close()
            source.close()
        load.assert_called_once_with('pdh.dll', use_last_error=True, winmode=0x800)
        self.assertEqual(1, api.PdhOpenQueryW.call_count)
        self.assertEqual(1, api.PdhAddEnglishCounterW.call_count)
        self.assertEqual(streaming.NativePdhSource.PATH, api.PdhAddEnglishCounterW.call_args.args[1])
        self.assertEqual(api.counter_handle, api.PdhGetFormattedCounterArrayW.call_args.args[0].value)
        self.assertEqual(api.counter_handle, api.PdhGetRawCounterArrayW.call_args.args[0].value)
        self.assertEqual(3, api.PdhCollectQueryData.call_count)
        self.assertEqual(4, api.PdhGetRawCounterArrayW.call_count)
        api.PdhCloseQuery.assert_called_once()
        with self.assertRaises(ValueError):
            source.read()

    def test_setup_errors_close_query_and_preserve_close_error(self):
        for close_error in (0, 5):
            api = FakePdh()
            api.fail_add, api.fail_close = 123, close_error
            with mock.patch.object(ctypes, 'WinDLL', return_value=api), self.assertRaises(ExceptionGroup if close_error else OSError):
                streaming.NativePdhSource()
            api.PdhCloseQuery.assert_called_once()

    def test_native_errors_lengths_pointer_and_reallocation_caps(self):
        for failure in ('bad_length', 'bad_name', 'oversized', 'churn', 'collect',
                        'raw_bad_length', 'raw_bad_name', 'raw_oversized', 'raw_churn', 'raw_mismatch'):
            api = FakePdh()
            with mock.patch.object(ctypes, 'WinDLL', return_value=api):
                source = streaming.NativePdhSource()
                if failure == 'collect':
                    api.fail_collect = 321
                else:
                    setattr(api, failure, True)
                with self.assertRaises((ValueError, OSError)):
                    source.read()
                if failure == 'raw_mismatch':
                    with self.assertRaisesRegex(ValueError, 'unavailable before a successful read'):
                        source.read_raw()
                source.close()
            self.assertLessEqual(api.PdhGetFormattedCounterArrayW.call_count, 8)

    def test_native_close_failure_is_explicit_not_retried(self):
        api = FakePdh()
        with mock.patch.object(ctypes, 'WinDLL', return_value=api):
            source = streaming.NativePdhSource()
            api.fail_close = 5
            with self.assertRaises(OSError):
                source.close()
            source.close()
        api.PdhCloseQuery.assert_called_once()


@unittest.skipUnless(sys.platform == 'win32', 'Windows PDH is required')
class RealCpuCounterTests(unittest.TestCase):
    def test_native_reader_collects_two_cpu_rate_arrays(self):
        class CpuCounterSource(streaming.NativePdhSource):
            PATH = r'\Processor(*)\% Processor Time'

        self.assertEqual(r'\GPU Engine(*)\Utilization Percentage', streaming.NativePdhSource.PATH)
        source = CpuCounterSource()
        self.addCleanup(source.close)
        for sample in range(2):
            time.sleep(1)
            records = source.read()
            raw_records = source.read_raw()
            with self.subTest(sample=sample):
                totals = [(status, value) for name, status, value in records if name == '_Total']
                self.assertEqual(1, len(totals))
                status, value = totals[0]
                self.assertIn(status, (0, 1))
                self.assertTrue(math.isfinite(value))
                self.assertGreaterEqual(value, 0)
                self.assertLessEqual(value, 100)
                raw_totals = [record for record in raw_records if record[0] == '_Total']
                self.assertEqual(1, len(raw_totals))
                self.assertIn(raw_totals[0][1], (0, 1))
                self.assertGreater(raw_totals[0][2], 0)
        source.close()
        with self.assertRaisesRegex(ValueError, 'closed'):
            source.read()


class WireTests(unittest.TestCase):
    def test_duplicate_fields_bad_run_sequence_and_length_rejected(self):
        messages = [b'{"RunId":"run","RunId":"run"}',
                    json.dumps({'RunId': 'other', 'Sequence': 1, 'Kind': 'identity-ready', 'Payload': {}}).encode(),
                    json.dumps({'RunId': 'run', 'Sequence': 2, 'Kind': 'identity-ready', 'Payload': {}}).encode(),
                    json.dumps({'RunId': 'run', 'Sequence': True, 'Kind': 'identity-ready', 'Payload': {}}).encode(),
                    b'NaN', b'\xff']
        for data in messages:
            pipe, journal = mock.Mock(), mock.Mock()
            pipe.read.side_effect = [struct.pack('<i', len(data)), data]
            wire = bootstrap.Wire(pipe, 'run', journal)
            with self.subTest(data=data), self.assertRaises(ValueError):
                wire.receive('identity-ready', 1)
            journal.write.assert_not_called()
        for size in (-1, 0, bootstrap.MAX_FRAME + 1):
            pipe = mock.Mock()
            pipe.read.return_value = struct.pack('<i', size)
            with self.assertRaises(ValueError):
                bootstrap.Wire(pipe, 'run', mock.Mock()).receive('identity-ready', 1)
            pipe.read.assert_called_once()

    def test_wire_records_before_send_and_rejects_identity_boolean_substitutions(self):
        calls = []
        pipe, journal = mock.Mock(), mock.Mock()
        journal.write.side_effect = lambda *args: calls.append('evidence')
        pipe.write.side_effect = lambda *args: calls.append('pipe')
        bootstrap.Wire(pipe, 'run', journal).send('release-once', {}, 1)
        self.assertEqual(['evidence', 'pipe'], calls)
        self.assertFalse(bootstrap._same_identity({'NodeMask': True}, {'NodeMask': 1}))


if __name__ == '__main__':
    unittest.main(verbosity=2)
