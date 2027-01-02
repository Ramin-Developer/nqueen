import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor


ROOT = Path(__file__).resolve().parent
REPOSITORY_ROOT = ROOT.parent.parent
CPU_DIAGNOSTIC_DLL = REPOSITORY_ROOT / "NQueen.CpuDiagnostic" / "bin" / "Release" / "net11.0" / "NQueen.CpuDiagnostic.dll"
DOTNET_EXE = shutil.which("dotnet")
CPU_DIAGNOSTIC_COMMAND = [DOTNET_EXE, str(CPU_DIAGNOSTIC_DLL)]


@unittest.skipUnless(sys.platform == "win32", "Windows Job Objects are required")
class CpuProcessSupervisorTests(unittest.TestCase):
    def run_python(self, source, timeout=5, limit=4096, *, verify_empty_job=False):
        return supervisor.run_cpu_worker([sys.executable, "-c", source], timeout, limit,
                                         verify_empty_job=verify_empty_job)

    def test_success_captures_bounded_stdout_and_stderr(self):
        result = self.run_python("import sys; print('cpu-ok'); print('note', file=sys.stderr)")
        self.assertEqual(0, result.returncode)
        self.assertEqual(b"cpu-ok\r\n", result.stdout)
        self.assertEqual(b"note\r\n", result.stderr)

    def test_timeout_stops_worker(self):
        started = time.monotonic()
        with self.assertRaises(supervisor.WorkerTimeout):
            self.run_python("import time; time.sleep(30)", timeout=0.4)
        self.assertLess(time.monotonic() - started, 5)

    def test_retained_job_membership_is_checked_before_resume(self):
        kernel = supervisor._windows_api()
        class WrongJobKernel:
            def __getattr__(self, name):
                return getattr(kernel, name)

            @staticmethod
            def IsProcessInJob(_process, _job, member):
                ctypes.cast(member, ctypes.POINTER(wintypes.BOOL))[0] = 0
                return 1

        proxy = mock.Mock(wraps=WrongJobKernel())
        with (mock.patch.object(supervisor, '_windows_api', return_value=proxy),
              self.assertRaisesRegex(supervisor.SupervisionError, 'not a member')):
            self.run_python("raise RuntimeError('must not run')", verify_empty_job=True)
        proxy.ResumeThread.assert_not_called()

    def test_retained_job_reports_zero_after_success(self):
        kernel = supervisor._windows_api()
        counts = []
        class RecordingKernel:
            def __getattr__(self, name):
                return getattr(kernel, name)

            @staticmethod
            def QueryInformationJobObject(job, kind, value, size, returned):
                result = kernel.QueryInformationJobObject(job, kind, value, size, returned)
                if result:
                    counts.append(ctypes.cast(value, ctypes.POINTER(
                        supervisor._BASIC_ACCOUNTING_INFORMATION))[0].ActiveProcesses)
                return result

        with mock.patch.object(supervisor, '_windows_api', return_value=RecordingKernel()):
            result = self.run_python("print('done')", verify_empty_job=True)
        self.assertEqual(0, result.returncode)
        self.assertTrue(counts)
        self.assertEqual(0, counts[-1])

    def test_job_observer_receives_exact_job_for_descendant(self):
        with tempfile.TemporaryDirectory() as folder:
            pid_file = Path(folder) / 'child.pid'
            pending_file = Path(folder) / 'child.pending'
            child = (f"import os,pathlib,time; pathlib.Path({str(pending_file)!r}).write_text(str(os.getpid())); "
                     f"os.replace({str(pending_file)!r}, {str(pid_file)!r}); time.sleep(30)")
            source = f"import subprocess,sys,time; subprocess.Popen([sys.executable, '-c', {child!r}]); time.sleep(30)"
            kernel = supervisor._windows_api()
            kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
            kernel.OpenProcess.restype = wintypes.HANDLE
            kernel.GetCurrentProcess.restype = wintypes.HANDLE
            identities = []

            def observe(process, job, deadline):
                while not pid_file.exists():
                    if time.monotonic() >= deadline:
                        raise supervisor.WorkerTimeout('child did not start')
                    time.sleep(0.01)
                while not (value := pid_file.read_text(encoding='utf-8')).isdecimal():
                    if time.monotonic() >= deadline:
                        raise supervisor.WorkerTimeout('child identity unavailable')
                    time.sleep(0.01)
                child_handle = kernel.OpenProcess(0x00101000, False, int(value))
                if not child_handle:
                    raise ctypes.WinError(ctypes.get_last_error(), 'OpenProcess')
                try:
                    for handle in (process, child_handle, kernel.GetCurrentProcess()):
                        member = wintypes.BOOL()
                        if not kernel.IsProcessInJob(handle, job, ctypes.byref(member)):
                            raise ctypes.WinError(ctypes.get_last_error(), 'IsProcessInJob')
                        identities.append(bool(member.value))
                finally:
                    if not kernel.CloseHandle(child_handle):
                        raise ctypes.WinError(ctypes.get_last_error(), 'CloseHandle')

            result = supervisor.run_cpu_worker([sys.executable, '-c', source], 10,
                                               observe_job_and_stop=observe, verify_empty_job=True)
            self.assertEqual([True, True, False], identities)
            self.assertEqual(1, result.returncode)

    def test_job_observer_requires_verified_cleanup_and_exclusive_callback(self):
        callback = lambda *_args: None
        for options in ({'observe_job_and_stop': callback},
                        {'observe_job_and_stop': callback, 'observe_and_stop': callback,
                         'verify_empty_job': True}):
            with self.subTest(options=options), mock.patch.object(supervisor, '_windows_api') as api:
                with self.assertRaisesRegex(ValueError, 'Job observation requires'):
                    supervisor.run_cpu_worker([sys.executable, '-c', 'pass'], 1, **options)
                api.assert_not_called()

    def test_job_query_failure_is_incomplete_cleanup_with_primary_cause(self):
        kernel = supervisor._windows_api()
        class FailingQueryKernel:
            def __getattr__(self, name):
                return getattr(kernel, name)

            @staticmethod
            def QueryInformationJobObject(*_args):
                ctypes.set_last_error(5)
                return 0

        def fail(_handle, _deadline):
            raise ValueError('primary failure')
        with (mock.patch.object(supervisor, '_windows_api', return_value=FailingQueryKernel()),
              self.assertRaises(supervisor.CleanupIncomplete) as raised):
            supervisor.run_cpu_worker([sys.executable, '-c', 'import time; time.sleep(30)'], 5,
                                      observe_and_stop=fail, verify_empty_job=True)
        self.assertIn('QueryInformationJobObject', str(raised.exception))
        self.assertIsInstance(raised.exception.__cause__, ValueError)
        self.assertEqual('primary failure', str(raised.exception.__cause__))

    def test_job_still_active_expires_cleanup_budget(self):
        kernel = supervisor._windows_api()
        class ActiveJobKernel:
            def __getattr__(self, name):
                return getattr(kernel, name)

            @staticmethod
            def QueryInformationJobObject(_job, _kind, value, _size, _returned):
                ctypes.cast(value, ctypes.POINTER(supervisor._BASIC_ACCOUNTING_INFORMATION))[0].ActiveProcesses = 1
                return 1

        with (mock.patch.object(supervisor, '_windows_api', return_value=ActiveJobKernel()),
              mock.patch.object(supervisor, '_CLEANUP_WAIT_SECONDS', 0.1),
              self.assertRaisesRegex(supervisor.CleanupIncomplete, 'Job still has active processes')):
            self.run_python("pass", verify_empty_job=True)

    def test_job_termination_failure_is_incomplete_cleanup(self):
        kernel = supervisor._windows_api()
        class FailingTerminationKernel:
            def __getattr__(self, name):
                return getattr(kernel, name)

            @staticmethod
            def TerminateJobObject(*_args):
                ctypes.set_last_error(5)
                return 0

        with (mock.patch.object(supervisor, '_windows_api', return_value=FailingTerminationKernel()),
              self.assertRaisesRegex(supervisor.CleanupIncomplete, 'TerminateJobObject during cleanup')):
            self.run_python("pass", verify_empty_job=True)

    def test_explicit_child_environment_is_isolated_and_unicode(self):
        import os
        with mock.patch.dict(os.environ, {'NQUEEN_ENV_TEST': 'parent', 'NQUEEN_PARENT_ONLY': 'secret'}):
            result = supervisor.run_cpu_worker(
                [sys.executable, '-c', "import os,sys; assert 'NQUEEN_PARENT_ONLY' not in os.environ; sys.stdout.buffer.write(os.environ['NQUEEN_ENV_TEST'].encode('utf-8'))"],
                5, environment={'NQUEEN_ENV_TEST': 'child-\u00e6'})
            self.assertEqual(0, result.returncode)
            self.assertEqual('child-\u00e6'.encode('utf-8'), result.stdout)
            self.assertEqual('parent', os.environ['NQUEEN_ENV_TEST'])

    def test_invalid_environment_is_rejected_before_process_creation(self):
        for environment in ({'A': '1', 'a': '2'}, {'': 'value'}, {'A=B': 'value'},
                            {'A': 'bad\0value'}, {'A': 1}, 'invalid'):
            with self.subTest(environment=environment), mock.patch.object(supervisor, '_windows_api') as api:
                with self.assertRaises(ValueError):
                    supervisor.run_cpu_worker([sys.executable, '-c', 'pass'], 1, environment=environment)
                api.assert_not_called()

    def test_stdout_overflow_fails(self):
        source = "import sys; sys.stdout.write('x' * 1000000); sys.stdout.flush()"
        with self.assertRaises(supervisor.OutputLimitExceeded):
            self.run_python(source, timeout=5, limit=128)

    def test_stderr_overflow_fails(self):
        source = "import sys; sys.stderr.write('x' * 1000000); sys.stderr.flush()"
        with self.assertRaises(supervisor.OutputLimitExceeded):
            self.run_python(source, timeout=5, limit=128)

    def test_combined_stream_overflow_fails(self):
        source = "import sys; sys.stdout.write('o' * 80); sys.stdout.flush(); sys.stderr.write('e' * 80); sys.stderr.flush()"
        with self.assertRaises(supervisor.OutputLimitExceeded):
            self.run_python(source, timeout=5, limit=128)

    def test_fixed_cpu_diagnostic_runs_and_reports_inconclusive(self):
        self.assertTrue(DOTNET_EXE, "dotnet executable is required")
        self.assertTrue(CPU_DIAGNOSTIC_DLL.is_file(), "build the Release CPU diagnostic first")
        result = supervisor.run_cpu_worker(CPU_DIAGNOSTIC_COMMAND, timeout_seconds=20)
        self.assertEqual(0, result.returncode)
        self.assertEqual(b"", result.stderr)
        document = json.loads(result.stdout)
        self.assertEqual("CPU_ONLY", document["kind"])
        self.assertEqual("INCONCLUSIVE", document["assessment"])
        self.assertEqual("NOT_AUTHORIZED", document["authorization"])
        self.assertEqual([3 * lane + 7 for lane in range(32)], document["values"])

    def test_fixed_cpu_diagnostic_rejects_arguments_with_nonzero_exit(self):
        self.assertTrue(DOTNET_EXE, "dotnet executable is required")
        self.assertTrue(CPU_DIAGNOSTIC_DLL.is_file(), "build the Release CPU diagnostic first")
        result = supervisor.run_cpu_worker(
            [*CPU_DIAGNOSTIC_COMMAND, "--gpu"], timeout_seconds=20)
        self.assertEqual(2, result.returncode)
        self.assertEqual(b"", result.stdout)
        self.assertIn(b"takes no arguments", result.stderr)

    def test_read_file_errors_fail_supervision(self):
        kernel = supervisor._windows_api()

        class FailingReadKernel:
            def __getattr__(self, name):
                return getattr(kernel, name)

            @staticmethod
            def ReadFile(*_args):
                ctypes.set_last_error(5)  # ERROR_ACCESS_DENIED
                return 0

        with mock.patch.object(supervisor, "_windows_api", return_value=FailingReadKernel()):
            with self.assertRaisesRegex(supervisor.SupervisionError, "failed to drain worker output"):
                self.run_python("pass")

    def test_incomplete_cleanup_has_distinct_type_and_preserves_primary_error(self):
        kernel = supervisor._windows_api()
        class IncompleteCleanupKernel:
            def __getattr__(self, name):
                return getattr(kernel, name)

            @staticmethod
            def WaitForSingleObject(handle, milliseconds):
                result = kernel.WaitForSingleObject(handle, milliseconds)
                return 258 if milliseconds == 2000 else result

        for primary_failure in (False, True):
            with self.subTest(primary_failure=primary_failure):
                def observe(_handle, _deadline):
                    raise ValueError('observation failed')
                with (mock.patch.object(supervisor, '_windows_api', return_value=IncompleteCleanupKernel()),
                      self.assertRaises(supervisor.CleanupIncomplete) as raised):
                    supervisor.run_cpu_worker([sys.executable, '-c', 'import time; time.sleep(0.2)'],
                                              5, observe_and_stop=observe if primary_failure else None)
                self.assertIsInstance(raised.exception, supervisor.SupervisionError)
                self.assertIn('worker did not exit during bounded cleanup', str(raised.exception))
                if primary_failure:
                    self.assertIsInstance(raised.exception.__cause__, ValueError)
                    self.assertEqual('observation failed', str(raised.exception.__cause__))
                else:
                    self.assertIsNone(raised.exception.__cause__)

    def test_deadline_prevents_create_or_resume(self):
        kernel = supervisor._windows_api()
        proxy = mock.Mock(wraps=kernel)
        with (mock.patch.object(supervisor, "_windows_api", return_value=proxy),
              mock.patch.object(supervisor.time, "monotonic", side_effect=[1.0, 2.0]),
              self.assertRaises(supervisor.WorkerTimeout)):
            supervisor.run_cpu_worker([sys.executable, "-c", "pass"], timeout_seconds=0.5)
        proxy.CreateProcessW.assert_not_called()
        proxy.ResumeThread.assert_not_called()

    def test_deadline_after_create_still_prevents_resume(self):
        kernel = supervisor._windows_api()
        proxy = mock.Mock(wraps=kernel)
        with (mock.patch.object(supervisor, "_windows_api", return_value=proxy),
              mock.patch.object(supervisor.time, "monotonic", side_effect=[1.0, 1.1, 2.0]),
              self.assertRaises(supervisor.WorkerTimeout)):
            supervisor.run_cpu_worker([sys.executable, "-c", "pass"], timeout_seconds=0.5)
        proxy.CreateProcessW.assert_called_once()
        proxy.ResumeThread.assert_not_called()

    def test_deadline_after_resume_fails_even_if_process_might_have_exited(self):
        kernel = supervisor._windows_api()
        proxy = mock.Mock(wraps=kernel)
        with (mock.patch.object(supervisor, "_windows_api", return_value=proxy),
              mock.patch.object(supervisor.time, "monotonic", side_effect=[1.0, 1.1, 1.2, 1.3, 2.0]),
              self.assertRaises(supervisor.WorkerTimeout)):
            supervisor.run_cpu_worker([sys.executable, "-c", "pass"], timeout_seconds=0.5)
        proxy.ResumeThread.assert_called_once()

    def test_parent_exit_kills_descendant_holding_inherited_pipes(self):
        with tempfile.TemporaryDirectory(prefix="cpu-supervisor-pipe-", dir=ROOT) as folder:
            pid_file = Path(folder) / "descendant.pid"
            release_file = Path(folder) / "parent.release"
            source = (
                "import subprocess,sys,pathlib,time; "
                "p=subprocess.Popen([sys.executable,'-c','import time; time.sleep(30)']); "
                f"pathlib.Path({str(pid_file)!r}).write_text(str(p.pid)); "
                f"release=pathlib.Path({str(release_file)!r}); "
                "deadline=time.monotonic()+4; "
                "exec('while not release.exists() and time.monotonic()<deadline: time.sleep(0.01)')"
            )
            outcomes = []

            def supervise():
                try:
                    outcomes.append(self.run_python(source, timeout=6, verify_empty_job=True))
                except BaseException as exc:
                    outcomes.append(exc)

            thread = threading.Thread(target=supervise)
            thread.start()
            deadline = time.monotonic() + 2
            child_pid = None
            while time.monotonic() < deadline:
                if pid_file.exists():
                    value = pid_file.read_text(encoding="utf-8")
                    if value.isdecimal():
                        child_pid = int(value)
                        break
                time.sleep(0.01)
            self.assertIsNotNone(child_pid, "synthetic CPU descendant did not start")
            kernel = ctypes.WinDLL("kernel32", use_last_error=True)
            kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
            kernel.OpenProcess.restype = wintypes.HANDLE
            kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
            kernel.WaitForSingleObject.restype = wintypes.DWORD
            kernel.CloseHandle.argtypes = [wintypes.HANDLE]
            kernel.CloseHandle.restype = wintypes.BOOL
            handle = kernel.OpenProcess(0x00100000, False, child_pid)  # SYNCHRONIZE
            self.assertTrue(handle, "could not open synthetic descendant")
            try:
                started = time.monotonic()
                release_file.write_text("exit", encoding="utf-8")
                thread.join(5)
                self.assertFalse(thread.is_alive(), "inherited pipe prevented supervisor completion")
                self.assertEqual(1, len(outcomes))
                self.assertIsInstance(outcomes[0], supervisor.WorkerResult)
                self.assertEqual(0, outcomes[0].returncode)
                self.assertLess(time.monotonic() - started, 5)
                self.assertEqual(0, kernel.WaitForSingleObject(handle, 2000),
                                 "descendant holding inherited pipes was not terminated")
            finally:
                release_file.write_text("exit", encoding="utf-8")
                thread.join(6)
                kernel.CloseHandle(handle)

    def test_timeout_terminates_descendant_in_nested_job(self):
        with tempfile.TemporaryDirectory(prefix="cpu-supervisor-", dir=ROOT) as folder:
            pid_file = Path(folder) / "descendant.pid"
            child = ("import os,time,pathlib; "
                     f"pathlib.Path({str(pid_file)!r}).write_text(str(os.getpid())); "
                     "time.sleep(30)")
            source = (f"import sys; sys.path.insert(0, {str(ROOT)!r}); "
                      "import cpu_process_supervisor as supervisor; "
                      f"supervisor.run_cpu_worker([sys.executable, '-c', {child!r}], 30)")
            errors = []

            def supervise():
                try:
                    self.run_python(source, timeout=2, verify_empty_job=True)
                except BaseException as exc:
                    errors.append(exc)

            thread = threading.Thread(target=supervise)
            thread.start()
            deadline = time.monotonic() + 1.5
            child_pid = None
            while time.monotonic() < deadline:
                if pid_file.exists():
                    value = pid_file.read_text(encoding="utf-8")
                    if value.isdecimal():
                        child_pid = int(value)
                        break
                time.sleep(0.01)
            self.assertIsNotNone(child_pid, "synthetic CPU descendant did not start")

            kernel = ctypes.WinDLL("kernel32", use_last_error=True)
            kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
            kernel.OpenProcess.restype = wintypes.HANDLE
            kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
            kernel.WaitForSingleObject.restype = wintypes.DWORD
            kernel.CloseHandle.argtypes = [wintypes.HANDLE]
            kernel.CloseHandle.restype = wintypes.BOOL
            handle = kernel.OpenProcess(0x00100000, False, child_pid)  # SYNCHRONIZE
            self.assertTrue(handle, "could not open synthetic descendant")
            try:
                thread.join(6)
                self.assertFalse(thread.is_alive(), "supervisor did not return after timeout")
                self.assertEqual(1, len(errors))
                self.assertIsInstance(errors[0], supervisor.WorkerTimeout)
                self.assertEqual(0, kernel.WaitForSingleObject(handle, 2000),
                                 "descendant remained alive after owned job cleanup")
            finally:
                kernel.CloseHandle(handle)

    def test_invalid_budget_rejected_before_process_creation(self):
        for timeout in (0, -1, float("nan"), float("inf"), True):
            with self.subTest(timeout=timeout), self.assertRaises(ValueError):
                supervisor.run_cpu_worker([sys.executable, "-c", "pass"], timeout)
        for output_limit in (0, supervisor.MAX_OUTPUT_BYTES + 1, True):
            with self.subTest(output_limit=output_limit), self.assertRaises(ValueError):
                supervisor.run_cpu_worker([sys.executable, "-c", "pass"], 1, output_limit)
        for value in (1, None, 'true'):
            with self.subTest(verify_empty_job=value), self.assertRaises(ValueError):
                supervisor.run_cpu_worker([sys.executable, "-c", "pass"], 1, verify_empty_job=value)


if __name__ == "__main__":
    unittest.main(verbosity=2)
