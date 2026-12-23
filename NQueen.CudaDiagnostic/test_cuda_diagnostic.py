import os
from pathlib import Path
import subprocess
import sys
import unittest


PROJECT_DIR = Path(__file__).resolve().parent
sys.path.insert(0, str(PROJECT_DIR.parent / 'NQueen.GpuSpike' / 'one-launch-control'))
import cpu_process_supervisor
EXECUTABLE = PROJECT_DIR / 'bin' / 'Release' / 'net11.0' / (
    'NQueen.CudaDiagnostic.exe' if os.name == 'nt' else 'NQueen.CudaDiagnostic'
)


class CudaDiagnosticIntegrationTests(unittest.TestCase):
    def run_diagnostic(self, *args):
        self.assertTrue(EXECUTABLE.is_file(), f'Build the Release executable first: {EXECUTABLE}')
        return subprocess.run(
            [str(EXECUTABLE), *args], cwd=PROJECT_DIR, stdin=subprocess.DEVNULL,
            capture_output=True, text=True, encoding='utf-8', timeout=20, check=False,
        )

    def assert_rejected(self, result, code, message):
        self.assertEqual(code, result.returncode, result.stderr)
        self.assertEqual('', result.stdout)
        self.assertEqual(message, result.stderr.strip())

    def test_no_arguments_is_always_locked(self):
        for attempt in range(2):
            with self.subTest(attempt=attempt):
                result = self.run_diagnostic()
                self.assert_rejected(
                    result, 1,
                    'CUDA diagnostic rejected: CUDA diagnostic is locked pending completion, review and explicit risk acceptance.',
                )

    def test_any_arguments_are_rejected(self):
        for args in [('',), ('--help',), ('--',), ('normal', 'extra')]:
            with self.subTest(args=args):
                result = self.run_diagnostic(*args)
                self.assert_rejected(result, 2, 'CUDA diagnostic rejected: no arguments are accepted.')

    def test_solver_protocol_is_unconditionally_locked_before_configuration(self):
        environment = os.environ.copy()
        environment['NQUEEN_CUDA_SOLVER_PROTOCOL'] = '{}'
        result = subprocess.run([str(EXECUTABLE)], cwd=PROJECT_DIR, stdin=subprocess.DEVNULL,
                                capture_output=True, text=True, encoding='utf-8', timeout=20,
                                env=environment, check=False)
        self.assert_rejected(result, 1,
                             'CUDA protocol failed: InvalidOperationException: '
                             'Supervised solver workload is unconditionally locked.')

    @unittest.skipUnless(os.name == 'nt', 'Windows Job Objects are required')
    def test_locked_executable_under_job_supervisor(self):
        self.assertTrue(EXECUTABLE.is_file(), f'Build the Release executable first: {EXECUTABLE}')
        result = cpu_process_supervisor.run_cpu_worker([str(EXECUTABLE)], 20, 16 * 1024)
        self.assertEqual(1, result.returncode)
        self.assertEqual(b'', result.stdout)
        self.assertIn(b'CUDA diagnostic is locked', result.stderr)


if __name__ == '__main__':
    unittest.main()
