from contextlib import redirect_stderr
from io import StringIO
import json
from pathlib import Path
import runpy
import subprocess
import sys
import unittest
from unittest import mock

import supervise_cpu as supervisor


VALID = {'kind': 'CPU_ONLY', 'assessment': 'INCONCLUSIVE', 'authorization': 'NOT_AUTHORIZED',
         'values': [3 * lane + 7 for lane in range(32)]}


class CpuSupervisorTests(unittest.TestCase):
    def test_exact_result_is_accepted(self):
        self.assertEqual(VALID, supervisor.validate_output(json.dumps(VALID)))

    def test_rejects_bad_outcomes_shapes_and_values(self):
        cases = [None, [], {}, {**VALID, 'kind': 'CUDA'}, {**VALID, 'assessment': 'PASS'},
                 {**VALID, 'authorization': 'AUTHORIZED'}, {**VALID, 'extra': 1},
                 {**VALID, 'values': VALID['values'][:-1]},
                 {**VALID, 'values': [True] + VALID['values'][1:]},
                 {**VALID, 'values': VALID['values'][:-1] + [99]}]
        for document in cases:
            with self.subTest(document=document), self.assertRaises(ValueError):
                supervisor.validate_output(json.dumps(document))
        with self.assertRaises(ValueError):
            supervisor.validate_output('{"kind":"CPU_ONLY","kind":"CUDA"}')
        with self.assertRaises(ValueError):
            supervisor.validate_output('{')

    @mock.patch.object(supervisor.subprocess, 'run')
    @mock.patch.object(Path, 'is_file', return_value=True)
    def test_run_uses_only_fixed_cpu_command(self, _exists, execute):
        execute.return_value = subprocess.CompletedProcess([], 0, json.dumps(VALID), '')
        self.assertEqual(VALID, supervisor.run())
        execute.assert_called_once_with(['dotnet', str(supervisor.CPU_DLL)], stdin=subprocess.DEVNULL,
                                        stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                        text=True, encoding='utf-8', timeout=20, check=True)

    @mock.patch.object(supervisor.subprocess, 'run')
    @mock.patch.object(Path, 'is_file', return_value=True)
    def test_run_rejects_worker_stderr_timeout_and_nonzero_exit(self, _exists, execute):
        execute.return_value = subprocess.CompletedProcess([], 0, json.dumps(VALID), 'error')
        with self.assertRaisesRegex(ValueError, 'stderr'):
            supervisor.run()
        for failure in (subprocess.TimeoutExpired('dotnet', 20),
                        subprocess.CalledProcessError(1, 'dotnet')):
            execute.side_effect = failure
            with self.subTest(failure=failure), self.assertRaises(type(failure)):
                supervisor.run()

    def test_timeout_terminates_started_inert_child_without_retry(self):
        real_run = subprocess.run
        real_popen = subprocess.Popen
        children = []

        def start_child(*args, **kwargs):
            child = real_popen(*args, **kwargs)
            children.append(child)
            return child

        def run_inert_child(command, **kwargs):
            self.assertEqual(['dotnet', str(supervisor.CPU_DLL)], command)
            return real_run([sys.executable, '-u', '-c',
                             "import threading; print('started', flush=True); threading.Event().wait(30)"],
                            **kwargs)

        with (mock.patch.object(Path, 'is_file', return_value=True),
              mock.patch.object(supervisor, 'TIMEOUT_SECONDS', 5),
              mock.patch.object(subprocess, 'Popen', side_effect=start_child),
              mock.patch.object(subprocess, 'run', side_effect=run_inert_child) as run,
              self.assertRaises(subprocess.TimeoutExpired) as timeout):
            supervisor.run()
        output = timeout.exception.output
        self.assertIsNotNone(output, 'child did not report that it started before timeout')
        if isinstance(output, bytes):
            output = output.decode('utf-8')
        self.assertIn('started', output)
        self.assertEqual(1, run.call_count)
        self.assertEqual(1, len(children))
        self.assertIsNotNone(children[0].poll())

    def test_cli_reports_worker_failure_details(self):
        error = subprocess.CalledProcessError(3, 'dotnet', stderr='worker failure')
        stderr = StringIO()
        with (mock.patch.object(Path, 'is_file', return_value=True),
              mock.patch.object(subprocess, 'run', side_effect=error),
              mock.patch.object(sys, 'argv', ['supervise_cpu.py']),
              redirect_stderr(stderr), self.assertRaises(SystemExit) as exit_code):
            runpy.run_path(supervisor.__file__, run_name='__main__')
        self.assertEqual(1, exit_code.exception.code)
        self.assertIn('worker failure', stderr.getvalue())
        self.assertIn('STOP:', stderr.getvalue())

    @mock.patch.object(supervisor.subprocess, 'run')
    @mock.patch.object(Path, 'is_file', return_value=False)
    def test_missing_binary_stops_before_process_creation(self, _exists, execute):
        with self.assertRaises(FileNotFoundError):
            supervisor.run()
        execute.assert_not_called()

    @mock.patch.object(supervisor, 'run')
    def test_cli_arguments_stop_before_process_creation(self, run):
        with mock.patch.object(sys, 'argv', ['supervise_cpu.py', '--gpu']):
            with self.assertRaises(ValueError):
                supervisor.main()
        run.assert_not_called()

    def test_real_cpu_worker_and_invalid_worker_arguments(self):
        self.assertEqual(VALID, supervisor.run())
        result = subprocess.run(['dotnet', str(supervisor.CPU_DLL), '--gpu'],
                                capture_output=True, text=True, timeout=20, check=False)
        self.assertEqual(2, result.returncode)
        self.assertEqual('', result.stdout)
        self.assertIn('takes no arguments', result.stderr)


if __name__ == '__main__':
    unittest.main(verbosity=2)
