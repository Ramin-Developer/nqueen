import ctypes
from ctypes import wintypes
from datetime import datetime
import json
from pathlib import Path
import sys
import time
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor
import owned_telemetry_cpu as owned
import test_collect_cpu as fixtures

NOW = datetime.fromisoformat('2026-01-01T00:00:05+00:00')


def result(document=None, code=0, stderr=b''):
    return supervisor.WorkerResult(code, json.dumps(document or fixtures.document()).encode(), stderr)


class ObservationTests(unittest.TestCase):
    def observe(self, identities, worker_result=None):
        with (mock.patch.object(owned, '_identity', side_effect=identities),
              mock.patch.object(owned.shutil, 'which', return_value='pwsh.exe'),
              mock.patch.object(supervisor, 'run_cpu_worker', return_value=worker_result or result()) as worker,
              mock.patch.object(owned, 'datetime') as clock):
            clock.now.return_value = NOW
            report = owned.observe(987, time.monotonic() + 15)
            return report, worker

    def test_valid_document_uses_handle_identity_and_fixed_collector(self):
        report, worker = self.observe([(fixtures.PID, 123456)] * 2)
        expected = fixtures.check(fixtures.document())
        limitations = report.pop('observationLimitations')
        self.assertEqual(expected, report)
        self.assertIn('does not establish GPU attribution', limitations)
        self.assertIn('not hard deadline guarantees', limitations)
        command, timeout, limit = worker.call_args.args
        self.assertEqual(['pwsh.exe', '-NoProfile', '-NonInteractive', '-File', str(owned.COLLECTOR),
                          '-OwnedPid', str(fixtures.PID)], command)
        self.assertGreater(timeout, 0)
        self.assertLessEqual(timeout, 12)
        self.assertEqual(owned.OUTPUT_LIMIT, limit)
        self.assertIn('no observation', report['interpretation'])
        self.assertEqual('CPU_ONLY_NO_GPU_AUTHORIZATION', report['status'])

    def test_identity_failures_and_changed_creation_rejected(self):
        for identities in ([ValueError('before exit')], [(fixtures.PID, 123456), ValueError('after exit')],
                           [(fixtures.PID, 123456), (fixtures.PID + 1, 123456)],
                           [(fixtures.PID, 123456), (fixtures.PID, 123457)]):
            with self.subTest(identities=identities), self.assertRaises(ValueError):
                self.observe(identities)

    def test_collector_failures_rejected(self):
        cases = [result(code=1, stderr=b'failed'), result(stderr=b'warning'),
                 supervisor.WorkerResult(0, b'\xff', b''),
                 supervisor.WorkerResult(0, b'{', b''),
                 supervisor.WorkerResult(0, b'{"x":1,"x":2}', b''),
                 supervisor.WorkerResult(0, b'{"x":NaN}', b''),
                 result({'identity': {}})]
        for item in cases:
            with self.subTest(item=item), self.assertRaises((ValueError, KeyError, TypeError)):
                self.observe([(fixtures.PID, 123456)] * 2, item)

    def test_expired_deadline_does_not_start_collector(self):
        with (mock.patch.object(owned, '_identity', return_value=(fixtures.PID, 123456)),
              mock.patch.object(owned.shutil, 'which', return_value='pwsh.exe'),
              mock.patch.object(supervisor, 'run_cpu_worker') as worker,
              self.assertRaises(supervisor.WorkerTimeout)):
            owned.observe(987, time.monotonic() - 1)
        worker.assert_not_called()

    def test_collector_supervision_failure_propagates_without_retry(self):
        for error in (supervisor.WorkerTimeout('deadline'), supervisor.OutputLimitExceeded('overflow'),
                      supervisor.SupervisionError('cleanup failed')):
            with (self.subTest(error=error), mock.patch.object(owned, '_identity', return_value=(123, 123456)),
                  mock.patch.object(owned.shutil, 'which', return_value='pwsh.exe'),
                  mock.patch.object(supervisor, 'run_cpu_worker', side_effect=error) as worker,
                  self.assertRaises(type(error))):
                owned.observe(987, time.monotonic() + 10)
            self.assertEqual(1, worker.call_count)

    def test_missing_collector_and_arguments_fail_before_launch(self):
        with (mock.patch.object(Path, 'is_file', return_value=False),
              mock.patch.object(supervisor, 'run_cpu_worker') as worker,
              self.assertRaises(FileNotFoundError)):
            owned.run()
        worker.assert_not_called()
        with (mock.patch.object(sys, 'argv', ['owned_telemetry_cpu.py', '--gpu']),
              self.assertRaises(ValueError)):
            owned.main()

    def test_missing_powershell_fails_before_collector_launch(self):
        with (mock.patch.object(owned, '_identity', return_value=(123, 123456)),
              mock.patch.object(owned.shutil, 'which', return_value=None),
              mock.patch.object(supervisor, 'run_cpu_worker') as worker,
              self.assertRaises(FileNotFoundError)):
            owned.observe(987, time.monotonic() + 10)
        worker.assert_not_called()

    def test_owner_output_or_exit_failure_discards_report(self):
        for item in (supervisor.WorkerResult(0, b'', b''),
                     supervisor.WorkerResult(1, b'output', b''),
                     supervisor.WorkerResult(1, b'', b'warning')):
            with (self.subTest(item=item), mock.patch.object(Path, 'is_file', return_value=True),
                  mock.patch.object(supervisor, 'run_cpu_worker', return_value=item),
                  self.assertRaises(ValueError)):
                owned.run()


@unittest.skipUnless(sys.platform == 'win32', 'Windows process handles and jobs required')
class RealWindowsTests(unittest.TestCase):
    def duplicate_handle(self, handle):
        kernel = supervisor._windows_api()
        kernel.GetCurrentProcess.restype = wintypes.HANDLE
        kernel.DuplicateHandle.argtypes = [wintypes.HANDLE, wintypes.HANDLE, wintypes.HANDLE,
                                           ctypes.POINTER(wintypes.HANDLE), wintypes.DWORD,
                                           wintypes.BOOL, wintypes.DWORD]
        kernel.DuplicateHandle.restype = wintypes.BOOL
        duplicate = wintypes.HANDLE()
        current = kernel.GetCurrentProcess()
        if not kernel.DuplicateHandle(current, handle, current, ctypes.byref(duplicate), 0, False, 2):
            raise ctypes.WinError(ctypes.get_last_error())
        self.addCleanup(kernel.CloseHandle, duplicate)
        return kernel, duplicate

    def test_native_identity_failures_are_explicit(self):
        for failure in ('wait', 'pid', 'times', 'second_wait'):
            with self.subTest(failure=failure):
                kernel = mock.MagicMock()
                kernel.WaitForSingleObject.side_effect = [0 if failure == 'wait' else 258,
                                                         0 if failure == 'second_wait' else 258]
                kernel.GetProcessId.return_value = 0 if failure == 'pid' else 123
                kernel.GetProcessTimes.return_value = failure != 'times'
                with mock.patch.object(owned.ctypes, 'WinDLL', return_value=kernel):
                    with self.assertRaises((ValueError, OSError)):
                        owned._identity(987)

    def test_real_collector_observes_owned_inert_process_and_cleanup(self):
        original = owned._identity
        seen = []
        handles = []

        def identity(handle):
            if not handles:
                handles.append(self.duplicate_handle(handle))
            value = original(handle)
            seen.append(value)
            return value

        with mock.patch.object(owned, '_identity', side_effect=identity):
            report = owned.run()
        self.assertEqual(2, len(seen))
        self.assertEqual(seen[0], seen[1])
        self.assertEqual(seen[0], (report['ownerPid'], report['ownerCreationTicks']))
        self.assertEqual(0, handles[0][0].WaitForSingleObject(handles[0][1], 0))
        with self.assertRaisesRegex(ValueError, 'owner exited'):
            original(handles[0][1])
        self.assertEqual(3, len(report['samples']))
        self.assertEqual('UNVERIFIED_FIXED_PATH_EXPANSION', report['dynamicDiscovery'])

    def test_callback_failure_cleans_owned_process(self):
        handles = []

        def fail(handle, _deadline):
            handles.append(self.duplicate_handle(handle))
            raise ValueError('observation failed')

        with self.assertRaisesRegex(ValueError, 'observation failed'):
            supervisor.run_cpu_worker(owned.OWNER_COMMAND, 5, 1024, observe_and_stop=fail)
        self.assertEqual(0, handles[0][0].WaitForSingleObject(handles[0][1], 0))

    def test_callback_deadline_and_owner_exit_are_failures(self):
        with self.assertRaises(supervisor.WorkerTimeout):
            supervisor.run_cpu_worker(owned.OWNER_COMMAND, 0.5, 1024,
                                      observe_and_stop=lambda _h, _d: time.sleep(0.7))
        with self.assertRaisesRegex(supervisor.SupervisionError, 'exited during observation'):
            supervisor.run_cpu_worker([sys.executable, '-c', 'pass'], 5, 1024,
                                      observe_and_stop=lambda _h, _d: time.sleep(0.5))

    def test_owner_output_overflow_during_callback_fails(self):
        command = [sys.executable, '-c',
                   "import sys,time; sys.stdout.write('x'*100000); sys.stdout.flush(); time.sleep(10)"]
        with self.assertRaises(supervisor.OutputLimitExceeded):
            supervisor.run_cpu_worker(command, 5, 128,
                                      observe_and_stop=lambda _h, _d: time.sleep(0.5))


if __name__ == '__main__':
    unittest.main(verbosity=2)
