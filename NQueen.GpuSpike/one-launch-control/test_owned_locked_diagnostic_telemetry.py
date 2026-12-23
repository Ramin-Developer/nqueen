import ctypes
from ctypes import wintypes
import json
import os
import sys
import time
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor
import owned_locked_diagnostic_telemetry as locked
import owned_telemetry_cpu as owned
import test_owned_telemetry_cpu as fixtures


class ContractTests(unittest.TestCase):
    def test_arguments_rejected_before_launch(self):
        with (mock.patch.object(sys, 'argv', ['telemetry', '--gpu']),
              mock.patch.object(locked, 'run') as run,
              self.assertRaises(ValueError)):
            locked.main()
        run.assert_not_called()

    def test_identity_change_and_wrong_report_fail(self):
        for after, pid in [((43, 123), 42), ((42, 124), 42), ((42, 123), 43)]:
            with (self.subTest(after=after, pid=pid),
                  mock.patch.object(owned, '_identity', side_effect=[(42, 123), after]),
                  mock.patch.object(locked, 'image_path', return_value=str(locked.EXECUTABLE)),
                  mock.patch.object(locked, 'wait_ready'),
                  mock.patch.object(owned, 'observe', return_value={'ownerPid': pid, 'ownerCreationTicks': 123}),
                  self.assertRaises(ValueError)):
                locked.observe(999, time.monotonic() + 10)

    def test_unexpected_exit_or_output_rejects_report_and_restores_environment(self):
        for result in [supervisor.WorkerResult(0, b'', locked.REJECTION),
                       supervisor.WorkerResult(1, b'GPU success', locked.REJECTION),
                       supervisor.WorkerResult(1, b'', b'wrong rejection')]:
            def worker(command, timeout, limit, *, observe_and_stop):
                self.assertEqual([str(locked.EXECUTABLE)], command)
                self.assertEqual('1', os.environ[locked.CONTROL])
                observe_and_stop(999, time.monotonic() + 10)
                return result
            with (self.subTest(result=result), mock.patch.object(locked.Path, 'is_file', return_value=True),
                  mock.patch.dict(os.environ, {locked.CONTROL: 'previous'}),
                  mock.patch.object(locked, 'observe', return_value={}),
                  mock.patch.object(supervisor, 'run_cpu_worker', side_effect=worker),
                  self.assertRaises(ValueError)):
                try:
                    locked.run()
                finally:
                    self.assertEqual('previous', os.environ[locked.CONTROL])


@unittest.skipUnless(sys.platform == 'win32', 'Windows retained process handles required')
class RealLockedExecutableTests(unittest.TestCase):
    def retain(self, handle):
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

    def test_real_executable_mocked_collector_and_cleanup(self):
        original = supervisor.run_cpu_worker
        retained = []
        calls = []

        def collector(command, timeout, limit, **kwargs):
            if kwargs:
                def observe(handle, deadline):
                    retained.append(self.retain(handle))
                    kwargs['observe_and_stop'](handle, deadline)
                return original(command, timeout, limit, observe_and_stop=observe)
            calls.append(command)
            pid, ticks = owned._identity(retained[0][1])
            self.assertEqual(str(pid), command[-1])
            self.assertEqual(str(locked.EXECUTABLE.resolve()), locked.image_path(retained[0][1]))
            document = fixtures.fixtures.document()
            # Empty owner counters are deliberately valid: no GPU work is performed.
            for sample in document['samples']:
                sample['owned'] = []
            return supervisor.WorkerResult(0, json.dumps(document).encode(), b'')

        # Match the fixture's query timestamps, while all process identity calls stay native.
        with (mock.patch.object(supervisor, 'run_cpu_worker', side_effect=collector),
              mock.patch.object(owned, 'datetime') as clock):
            clock.now.return_value = fixtures.NOW
            report = locked.run()
        self.assertEqual(1, len(calls))
        proof = report['diagnosticObservation']
        self.assertTrue(proof['aliveBeforeAndAfter'])
        self.assertTrue(proof['lockedReadyEventObserved'])
        self.assertEqual(proof['pidBefore'], proof['pidAfter'])
        self.assertEqual(proof['creationTicksBefore'], proof['creationTicksAfter'])
        self.assertEqual('LOCKED_NO_GPU_AUTHORIZATION', proof['state'])
        self.assertEqual(0, retained[0][0].WaitForSingleObject(retained[0][1], 0))

    def test_collector_failure_is_not_retried_and_job_is_cleaned(self):
        original = supervisor.run_cpu_worker
        retained = []
        collector_calls = []

        def worker(command, timeout, limit, **kwargs):
            if kwargs:
                def observe(handle, deadline):
                    retained.append(self.retain(handle))
                    kwargs['observe_and_stop'](handle, deadline)
                return original(command, timeout, limit, observe_and_stop=observe)
            collector_calls.append(command)
            raise supervisor.WorkerTimeout('fake collector timeout')

        with (mock.patch.object(supervisor, 'run_cpu_worker', side_effect=worker),
              self.assertRaisesRegex(supervisor.WorkerTimeout, 'fake collector timeout')):
            locked.run()
        self.assertEqual(1, len(collector_calls))
        self.assertEqual(0, retained[0][0].WaitForSingleObject(retained[0][1], 0))


if __name__ == '__main__':
    unittest.main(verbosity=2)
