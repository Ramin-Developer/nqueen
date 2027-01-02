import ctypes
from ctypes import wintypes
import sys
import time
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor
import nsight_trace_stop as trace
import owned_telemetry_cpu as owned


class StopSessionTests(unittest.TestCase):
    def setUp(self):
        self.session = 'NQueen-' + 'a' * 32
        self.exe = r'C:\Program Files\NVIDIA Corporation\nsys.exe'
        self.runner = mock.Mock(return_value=supervisor.WorkerResult(0, b'stopped', b''))
        self.file_patch = mock.patch('pathlib.Path.is_file', return_value=True)
        self.file_patch.start()
        self.addCleanup(self.file_patch.stop)

    def test_scoped_stop_is_bounded_and_deferred(self):
        result = trace.stop_session(self.exe, self.session, 110, run=self.runner, clock=lambda: 100)
        self.assertEqual(b'stopped', result.stdout)
        self.runner.assert_called_once_with(
            [self.exe, 'stop', '--session=' + self.session, '--defer-report', '--keep=0'], 3.0, 16384)

    def test_invalid_input_and_short_budget_never_start_helper(self):
        for path, session, deadline in ((self.exe, 'other', 110), (r'nsys.exe', self.session, 110),
                                        (self.exe, self.session, 107)):
            with self.subTest(path=path, session=session, deadline=deadline):
                with self.assertRaises((ValueError, supervisor.WorkerTimeout)):
                    trace.stop_session(path, session, deadline, run=self.runner, clock=lambda: 100)
                self.runner.assert_not_called()

    def test_nonzero_timeout_and_overflow_propagate(self):
        for failure in (supervisor.WorkerResult(1, b'', b'bad session'),
                        supervisor.WorkerTimeout('deadline'), supervisor.OutputLimitExceeded('cap')):
            with self.subTest(failure=failure):
                self.runner.reset_mock()
                if isinstance(failure, BaseException):
                    self.runner.side_effect = failure
                else:
                    self.runner.side_effect = None
                    self.runner.return_value = failure
                with self.assertRaises((RuntimeError, supervisor.WorkerTimeout, supervisor.OutputLimitExceeded)):
                    trace.stop_session(self.exe, self.session, 110, run=self.runner, clock=lambda: 100)
                self.runner.assert_called_once()

    @unittest.skipUnless(sys.platform == 'win32', 'Windows Job Objects are required')
    def test_timed_out_stop_still_terminates_original_worker(self):
        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
        kernel.OpenProcess.restype = wintypes.HANDLE
        kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
        kernel.WaitForSingleObject.restype = wintypes.DWORD
        kernel.CloseHandle.argtypes = [wintypes.HANDLE]
        kernel.CloseHandle.restype = wintypes.BOOL
        retained = []

        def observe(handle, deadline):
            pid, _ = owned._identity(handle)
            observed = kernel.OpenProcess(0x00100000, False, pid)
            if not observed:
                raise ctypes.WinError(ctypes.get_last_error())
            retained.append(observed)

            def timed_out_helper(args, timeout, limit):
                return supervisor.run_cpu_worker([sys.executable, '-c', 'import time; time.sleep(30)'],
                                                 0.3, limit)

            trace.stop_session(self.exe, self.session, min(deadline, time.monotonic() + 10),
                               run=timed_out_helper)

        try:
            with self.assertRaises(supervisor.WorkerTimeout):
                supervisor.run_cpu_worker([sys.executable, '-c', 'import time; time.sleep(30)'],
                                          12, observe_and_stop=observe)
            self.assertEqual(1, len(retained))
            self.assertEqual(0, kernel.WaitForSingleObject(retained[0], 2000),
                             'original worker survived failed trace stop')
        finally:
            for handle in retained:
                kernel.CloseHandle(handle)


if __name__ == '__main__':
    unittest.main()
