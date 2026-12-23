import json
from pathlib import Path
import subprocess
import sys
import unittest
from unittest import mock

import cpu_process_supervisor
import supervise_cpu
import supervise_cpu_job as supervisor


VALID = {'kind': 'CPU_ONLY', 'assessment': 'INCONCLUSIVE', 'authorization': 'NOT_AUTHORIZED',
         'values': [3 * lane + 7 for lane in range(32)]}


class CpuJobSupervisorTests(unittest.TestCase):
    @mock.patch.object(supervisor.shutil, 'which', return_value=r'C:\dotnet\dotnet.exe')
    @mock.patch.object(Path, 'is_file', return_value=True)
    @mock.patch.object(cpu_process_supervisor, 'run_cpu_worker')
    def test_fixed_command_and_validation(self, execute, _exists, _which):
        execute.return_value = cpu_process_supervisor.WorkerResult(0, json.dumps(VALID).encode(), b'')
        self.assertEqual(VALID, supervisor.run())
        execute.assert_called_once_with([str(Path(r'C:\dotnet\dotnet.exe').resolve()), str(supervise_cpu.CPU_DLL)],
                                        20, 16 * 1024)

    @mock.patch.object(supervisor.shutil, 'which', return_value=r'C:\dotnet\dotnet.exe')
    @mock.patch.object(Path, 'is_file', return_value=True)
    @mock.patch.object(cpu_process_supervisor, 'run_cpu_worker')
    def test_rejects_bad_results_without_retry(self, execute, _exists, _which):
        cases = [cpu_process_supervisor.WorkerResult(3, b'', b'worker failed'),
                 cpu_process_supervisor.WorkerResult(0, json.dumps(VALID).encode(), b'warning'),
                 cpu_process_supervisor.WorkerResult(0, b'\xff', b''),
                 cpu_process_supervisor.WorkerResult(0, b'{}', b'')]
        for result in cases:
            with self.subTest(result=result):
                execute.reset_mock()
                execute.return_value = result
                with self.assertRaises((ValueError, UnicodeDecodeError)):
                    supervisor.run()
                execute.assert_called_once()
        for failure in (cpu_process_supervisor.WorkerTimeout('deadline'),
                        cpu_process_supervisor.OutputLimitExceeded('too much output')):
            execute.reset_mock()
            execute.side_effect = failure
            with self.subTest(failure=failure), self.assertRaises(type(failure)):
                supervisor.run()
            execute.assert_called_once()

    @mock.patch.object(cpu_process_supervisor, 'run_cpu_worker')
    def test_missing_worker_or_dotnet_stops_before_process_creation(self, execute):
        with mock.patch.object(Path, 'is_file', return_value=False), self.assertRaises(FileNotFoundError):
            supervisor.run()
        with (mock.patch.object(Path, 'is_file', return_value=True),
              mock.patch.object(supervisor.shutil, 'which', return_value=None),
              self.assertRaises(FileNotFoundError)):
            supervisor.run()
        execute.assert_not_called()

    @mock.patch.object(supervisor, 'run')
    def test_arguments_rejected_before_start(self, run):
        with mock.patch.object(sys, 'argv', ['supervise_cpu_job.py', '--gpu']):
            with self.assertRaises(ValueError):
                supervisor.main()
        run.assert_not_called()

    @unittest.skipUnless(sys.platform == 'win32', 'Windows Job Objects are required')
    def test_real_fixed_cpu_worker(self):
        self.assertEqual(VALID, supervisor.run())
        script = str(Path(supervisor.__file__).resolve())
        result = subprocess.run([sys.executable, script], capture_output=True, timeout=30, check=False)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(b'', result.stderr)
        self.assertEqual(VALID, json.loads(result.stdout))
        result = subprocess.run([sys.executable, script, '--gpu'], capture_output=True, timeout=20, check=False)
        self.assertNotEqual(0, result.returncode)
        self.assertEqual(b'', result.stdout)
        self.assertIn(b'takes no arguments', result.stderr)


if __name__ == '__main__':
    unittest.main(verbosity=2)
