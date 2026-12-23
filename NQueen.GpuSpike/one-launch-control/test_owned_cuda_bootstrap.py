import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import sys
import tempfile
import time
from types import SimpleNamespace
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor
import owned_cuda_bootstrap as cuda
import owned_pipe_bootstrap as bootstrap
import owned_telemetry_cpu as owned


class ContractTests(unittest.TestCase):
    def test_pipe_name_rejects_noncanonical_run_ids_before_native_calls(self):
        for name in ('NQueen.CudaProtocol.' + 'z' * 32,
                     'NQueen.CudaProtocol.' + 'A' * 32,
                     'NQueen.CudaProtocol.' + 'a' * 31,
                     'NQueen.OtherProtocol.' + 'a' * 32):
            with self.subTest(name=name), mock.patch.object(supervisor, '_windows_api') as api:
                with self.assertRaises(ValueError):
                    bootstrap.OwnedPipe(name)
                api.assert_not_called()

    def test_wrong_rejection_or_owner_fails_closed(self):
        for rejection in ({'Pid': 43, 'CreationTicks': 123},
                          {'Pid': 42, 'CreationTicks': 124},
                          {'Pid': True, 'CreationTicks': 123},
                          {'Pid': 42, 'CreationTicks': 123, 'extra': 1}):
            pipe, journal = mock.Mock(), mock.Mock()
            with (self.subTest(rejection=rejection),
                  mock.patch.object(owned, '_identity', return_value=(42, 123)),
                  mock.patch.object(bootstrap, 'bind_owner'),
                  mock.patch.object(bootstrap.Wire, 'receive', return_value=rejection),
                  self.assertRaises(ValueError)):
                cuda.observe_locked(pipe, 9, time.monotonic() + 1, 'run', journal)

    def test_stale_evidence_prevents_pipe_and_worker_start(self):
        root = bootstrap.ROOT / 'Results'
        for filename in ('worker.jsonl', 'outcome.json'):
            with self.subTest(filename=filename), tempfile.TemporaryDirectory(dir=root) as temp:
                path = Path(temp) / filename
                path.write_bytes(b'prior evidence')
                with (mock.patch.object(cuda.EXECUTABLE.__class__, 'is_file', return_value=True),
                      mock.patch.object(bootstrap, 'OwnedPipe') as pipe,
                      mock.patch.object(supervisor, 'run_cpu_worker') as worker,
                      self.assertRaises(FileExistsError)):
                    cuda.run(temp)
                pipe.assert_not_called()
                worker.assert_not_called()
                self.assertEqual(b'prior evidence', path.read_bytes())
                events = [json.loads(line) for line in (Path(temp) / 'supervisor.jsonl').read_text().splitlines()]
                self.assertEqual('failed', events[-1]['kind'])
                self.assertTrue(all(event['authorization'] == 'NOT_AUTHORIZED' for event in events))

    def test_worker_failure_or_unexpected_output_fails_without_retry_and_restores_environment(self):
        cases = (RuntimeError('worker timeout'),
                 SimpleNamespace(returncode=0, stdout=b'', stderr=b''),
                 SimpleNamespace(returncode=1, stdout=b'unexpected', stderr=b''),
                 SimpleNamespace(returncode=1, stdout=b'', stderr=b'unexpected'))
        for outcome in cases:
            with self.subTest(outcome=outcome), tempfile.TemporaryDirectory(dir=bootstrap.ROOT / 'Results') as temp:
                pipe = mock.Mock()
                with (mock.patch.dict(os.environ, {cuda.ENVIRONMENT: 'previous'}),
                      mock.patch.object(cuda.EXECUTABLE.__class__, 'is_file', return_value=True),
                      mock.patch.object(bootstrap, 'OwnedPipe', return_value=pipe),
                      mock.patch.object(supervisor, 'run_cpu_worker') as worker):
                    def run_worker(*args, environment, **kwargs):
                        self.assertEqual('previous', os.environ[cuda.ENVIRONMENT])
                        configuration = json.loads(environment[cuda.ENVIRONMENT])
                        self.assertEqual(str(Path(temp).resolve()), configuration['Directory'])
                        self.assertEqual(os.getpid(), configuration['SupervisorPid'])
                        if isinstance(outcome, Exception):
                            raise outcome
                        return outcome
                    worker.side_effect = run_worker
                    with self.assertRaises((RuntimeError, ValueError)):
                        cuda.run(temp)
                    worker.assert_called_once()
                    pipe.close.assert_called_once()
                    self.assertEqual('previous', os.environ[cuda.ENVIRONMENT])
                events = [json.loads(line) for line in (Path(temp) / 'supervisor.jsonl').read_text().splitlines()]
                self.assertEqual('failed', events[-1]['kind'])
                self.assertNotIn('job-cleanup-observed', [event['kind'] for event in events])

    def test_cleanup_failures_preserve_supervision_and_all_cleanup_errors(self):
        for worker_fails, pipe_fails, journal_fails in ((True, True, True), (True, True, False),
                                                        (True, False, True), (False, True, True),
                                                        (False, True, False), (False, False, True)):
            with self.subTest(worker_fails=worker_fails, pipe_fails=pipe_fails, journal_fails=journal_fails), \
                    tempfile.TemporaryDirectory(dir=bootstrap.ROOT / 'Results') as temp:
                pipe, journal = mock.Mock(), mock.Mock()
                worker_error = RuntimeError('worker failed')
                pipe_error = OSError('pipe close failed')
                journal_error = OSError('journal close failed')
                pipe.close.side_effect = pipe_error if pipe_fails else None
                journal.close.side_effect = journal_error if journal_fails else None
                result = SimpleNamespace(returncode=1, stdout=b'', stderr=b'')
                with (mock.patch.object(cuda.EXECUTABLE.__class__, 'is_file', return_value=True),
                      mock.patch.object(bootstrap, 'Journal', return_value=journal),
                      mock.patch.object(bootstrap, 'OwnedPipe', return_value=pipe),
                      mock.patch.object(supervisor, 'run_cpu_worker') as worker):
                    worker.side_effect = worker_error if worker_fails else None
                    worker.return_value = result
                    with self.assertRaises(BaseException) as raised:
                        cuda.run(temp)
                expected = ([worker_error] if worker_fails else []) + ([pipe_error] if pipe_fails else []) + \
                           ([journal_error] if journal_fails else [])
                actual = list(raised.exception.exceptions) if isinstance(raised.exception, BaseExceptionGroup) else [raised.exception]
                self.assertEqual(expected, actual)
                pipe.close.assert_called_once()
                journal.close.assert_called_once()
                if worker_fails:
                    journal.write.assert_any_call('failed', {'type': 'RuntimeError', 'message': 'worker failed'})

    def test_failure_evidence_and_cleanup_errors_are_all_preserved(self):
        with tempfile.TemporaryDirectory(dir=bootstrap.ROOT / 'Results') as temp:
            pipe, journal = mock.Mock(), mock.Mock()
            worker_error, evidence_error = RuntimeError('worker failed'), ValueError('evidence failed')
            pipe_error, journal_error = OSError('pipe failed'), OSError('journal failed')
            def write(kind, *args):
                if kind == 'failed':
                    raise evidence_error
            journal.write.side_effect = write
            pipe.close.side_effect, journal.close.side_effect = pipe_error, journal_error
            with (mock.patch.object(cuda.EXECUTABLE.__class__, 'is_file', return_value=True),
                  mock.patch.object(bootstrap, 'Journal', return_value=journal),
                  mock.patch.object(bootstrap, 'OwnedPipe', return_value=pipe),
                  mock.patch.object(supervisor, 'run_cpu_worker', side_effect=worker_error),
                  self.assertRaises(BaseExceptionGroup) as raised):
                cuda.run(temp)
            group, actual_pipe, actual_journal = raised.exception.exceptions
            self.assertEqual((worker_error, evidence_error), group.exceptions)
            self.assertIs(pipe_error, actual_pipe)
            self.assertIs(journal_error, actual_journal)
            pipe.close.assert_called_once()
            journal.close.assert_called_once()

    def test_parent_environment_changes_are_not_overwritten_on_failure(self):
        with tempfile.TemporaryDirectory(dir=bootstrap.ROOT / 'Results') as temp:
            def run_worker(*args, environment, **kwargs):
                self.assertNotEqual('previous', environment[cuda.ENVIRONMENT])
                os.environ[cuda.ENVIRONMENT] = 'updated'
                raise RuntimeError('worker failed')
            with (mock.patch.dict(os.environ, {cuda.ENVIRONMENT: 'previous'}),
                  mock.patch.object(cuda.EXECUTABLE.__class__, 'is_file', return_value=True),
                  mock.patch.object(bootstrap, 'OwnedPipe'),
                  mock.patch.object(supervisor, 'run_cpu_worker', side_effect=run_worker)):
                with self.assertRaisesRegex(RuntimeError, 'worker failed'):
                    cuda.run(temp)
                self.assertEqual('updated', os.environ[cuda.ENVIRONMENT])


@unittest.skipUnless(sys.platform == 'win32', 'Windows Job Objects and named pipes required')
class RealLockedWorkerTests(unittest.TestCase):
    def test_locked_worker_owner_and_job_cleanup_without_gpu(self):
        self.assertTrue(cuda.EXECUTABLE.is_file(), 'Build the Release CUDA diagnostic first')
        original = supervisor.run_cpu_worker
        retained = []
        def worker(command, timeout, limit, *, observe_and_stop, environment):
            def capture(handle, deadline):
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
                retained.append((kernel, duplicate))
                self.addCleanup(kernel.CloseHandle, duplicate)
                observe_and_stop(handle, deadline)
            return original(command, timeout, limit, observe_and_stop=capture, environment=environment)
        with tempfile.TemporaryDirectory(dir=bootstrap.ROOT / 'Results') as temp:
            with mock.patch.object(supervisor, 'run_cpu_worker', side_effect=worker):
                run_id = cuda.run(temp)
            self.assertEqual(0, retained[0][0].WaitForSingleObject(retained[0][1], 0))
            events = [json.loads(line) for line in (Path(temp) / 'supervisor.jsonl').read_text().splitlines()]
            self.assertEqual('job-cleanup-observed', events[-1]['kind'])
            self.assertTrue(all(event['runId'] == run_id and event['authorization'] == 'NOT_AUTHORIZED'
                                for event in events))
            self.assertIn('lock-observed-no-gpu-authorization', [event['kind'] for event in events])
            self.assertNotIn('send:release-once', [event['kind'] for event in events])
            worker_events = [json.loads(line) for line in (Path(temp) / 'worker.jsonl').read_text().splitlines()]
            self.assertIn('locked-rejected', [event['kind'] for event in worker_events])
            self.assertEqual({'reservationRunId': run_id, 'kind': 'outcome'},
                             json.loads((Path(temp) / 'outcome.json').read_text()))

    def test_streaming_wiring_rejects_real_locked_worker_without_gpu_queries(self):
        self.assertTrue(cuda.EXECUTABLE.is_file(), 'Build the Release CUDA diagnostic first')
        original = supervisor.run_cpu_worker
        retained = []
        def worker(command, timeout, limit, *, observe_and_stop, environment):
            def capture(handle, deadline):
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
                retained.append((kernel, duplicate))
                self.addCleanup(kernel.CloseHandle, duplicate)
                observe_and_stop(handle, deadline)
            return original(command, timeout, limit, observe_and_stop=capture, environment=environment)
        with tempfile.TemporaryDirectory(dir=bootstrap.ROOT / 'Results') as temp:
            with (mock.patch.object(cuda, '_streaming_lock'),
                  mock.patch.object(cuda.adapter, 'observe') as observe,
                  mock.patch.object(cuda.streaming, 'NativePdhSource') as source,
                  mock.patch.object(supervisor, 'run_cpu_worker', side_effect=worker),
                  self.assertRaisesRegex(ValueError, 'unexpected protocol')):
                cuda.run_streaming(temp)
            observe.assert_not_called()
            source.assert_not_called()
            self.assertEqual(0, retained[0][0].WaitForSingleObject(retained[0][1], 0))
            events = [json.loads(line) for line in (Path(temp) / 'supervisor.jsonl').read_text().splitlines()]
            self.assertEqual('failed', events[-1]['kind'])
            self.assertNotIn('send:release-once', [event['kind'] for event in events])
            self.assertNotIn('job-cleanup-observed', [event['kind'] for event in events])
            self.assertEqual('outcome', json.loads((Path(temp) / 'outcome.json').read_text())['kind'])


if __name__ == '__main__':
    unittest.main(verbosity=2)
