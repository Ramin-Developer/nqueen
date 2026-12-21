import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import shutil
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock

import bounded_health
import controller

ROOT = Path(__file__).resolve().parent
WORKER = [sys.executable, str(ROOT / 'synthetic_health_worker.py')]


class BoundedHealthTests(unittest.TestCase):
    def run_worker(self, mode, timeout=3, **kwargs):
        return bounded_health.run_worker(WORKER, {'mode': mode, **kwargs}, timeout)

    def test_pass(self):
        self.assertIs(self.run_worker('pass'), True)

    def test_false_malformed_and_error_fail_closed(self):
        for mode, message in [('false', 'health not established'), ('malformed', 'malformed'), ('error', 'worker failed')]:
            with self.subTest(mode=mode), self.assertRaisesRegex(ValueError, message):
                self.run_worker(mode)

    def test_worker_timeout(self):
        started = time.monotonic()
        with self.assertRaises(bounded_health.HealthTimeout):
            self.run_worker('sleep', timeout=.5)
        self.assertLess(time.monotonic() - started, 5)

    def test_real_worker_with_synthetic_health_module(self):
        with tempfile.TemporaryDirectory(prefix='nqueen-health-module-') as folder:
            path = Path(folder)
            shutil.copyfile(ROOT / 'health_worker.py', path / 'health_worker.py')
            (path / 'health.py').write_text(
                "def real_health(owner):\n    return owner == {'pid': 42}\n", encoding='utf-8')
            command = [sys.executable, str(path / 'health_worker.py')]
            self.assertIs(bounded_health.run_worker(command, {'owner': {'pid': 42}}, 3), True)
            with self.assertRaisesRegex(ValueError, 'worker failed'):
                bounded_health.run_worker(command, {'owner': None}, 3)

    def test_timeout_terminates_owned_descendant(self):
        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
        kernel.OpenProcess.restype = wintypes.HANDLE
        kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
        kernel.WaitForSingleObject.restype = wintypes.DWORD
        kernel.CloseHandle.argtypes = [wintypes.HANDLE]
        kernel.CloseHandle.restype = wintypes.BOOL
        with tempfile.TemporaryDirectory(prefix='nqueen-health-tree-') as folder:
            pid_file = Path(folder) / 'child.pid'
            outcomes = []
            def run():
                try:
                    self.run_worker('tree', timeout=2, pid_file=str(pid_file))
                except Exception as exc:
                    outcomes.append(exc)
            thread = threading.Thread(target=run)
            thread.start()
            limit = time.monotonic() + 1.5
            pid = ''
            while time.monotonic() < limit:
                if pid_file.exists():
                    pid = pid_file.read_text(encoding='utf-8')
                    if pid.isdigit():
                        break
                time.sleep(.01)
            self.assertTrue(pid.isdigit(), 'synthetic child did not start')
            handle = kernel.OpenProcess(0x00100000, False, int(pid))
            self.assertTrue(handle, 'could not open owned synthetic child')
            try:
                thread.join(6)
                self.assertFalse(thread.is_alive(), 'health supervisor did not return')
                self.assertEqual(1, len(outcomes))
                self.assertIsInstance(outcomes[0], bounded_health.HealthTimeout)
                self.assertEqual(0, kernel.WaitForSingleObject(handle, 2000), 'owned descendant still running')
            finally:
                kernel.CloseHandle(handle)

    def test_supervisor_does_not_authorize_after_health_timeout(self):
        def fake_live_health(owner=None, timeout=30):
            return self.run_worker('sleep', timeout=timeout)
        with tempfile.TemporaryDirectory(prefix='nqueen-health-supervisor-') as folder:
            protocol = controller.Protocol(10, 'all', 'baseline')
            prefix = Path(folder) / 'child'
            command = [sys.executable, str(ROOT / 'synthetic_child.py'), 'ok']
            started = time.monotonic()
            with mock.patch.object(controller, 'real_health', fake_live_health):
                with self.assertRaisesRegex(ValueError, 'health deadline expired'):
                    controller.supervise(command, prefix, protocol, fake_live_health, startup=5, silence=5, total=.7)
            self.assertLess(time.monotonic() - started, 5)
            self.assertEqual(0, protocol.authorizations)
            self.assertEqual('REQUEST_WARMUP', protocol.phase)
            self.assertEqual('', Path(str(prefix) + '.control').read_text(encoding='utf-8'))

    def test_batch_health_timeout_sends_no_batch_authorization(self):
        calls = 0
        def fake_live_health(owner=None, timeout=30):
            nonlocal calls
            calls += 1
            return self.run_worker('pass' if calls == 1 else 'sleep', timeout=timeout)
        with tempfile.TemporaryDirectory(prefix='nqueen-health-supervisor-') as folder:
            protocol = controller.Protocol(10, 'all', 'baseline')
            prefix = Path(folder) / 'child'
            command = [sys.executable, str(ROOT / 'synthetic_child.py'), 'ok']
            with mock.patch.object(controller, 'real_health', fake_live_health):
                with self.assertRaisesRegex(ValueError, 'health deadline expired'):
                    controller.supervise(command, prefix, protocol, fake_live_health, startup=5, silence=5, total=.8)
            self.assertEqual(2, calls)
            self.assertEqual(1, protocol.authorizations)
            self.assertEqual(0, protocol.position)
            self.assertEqual('GO warmup 0 1 0\n', Path(str(prefix) + '.control').read_text(encoding='utf-8'))

    def test_supervisor_normal_protocol(self):
        def fake_live_health(owner=None, timeout=30):
            return self.run_worker('pass', timeout=timeout)
        with tempfile.TemporaryDirectory(prefix='nqueen-health-supervisor-') as folder:
            protocol = controller.Protocol(10, 'all', 'baseline')
            prefix = Path(folder) / 'child'
            command = [sys.executable, str(ROOT / 'synthetic_child.py'), 'ok']
            with mock.patch.object(controller, 'real_health', fake_live_health):
                controller.supervise(command, prefix, protocol, fake_live_health, startup=5, silence=5, total=30)
            self.assertEqual('DONE', protocol.phase)
            self.assertEqual(65, protocol.authorizations)

    def test_no_timeout_budget(self):
        with self.assertRaises(bounded_health.HealthTimeout):
            self.run_worker('pass', timeout=0)
        for timeout in (float('nan'), float('inf'), True, None):
            with self.subTest(timeout=timeout), self.assertRaisesRegex(ValueError, 'invalid health timeout'):
                self.run_worker('pass', timeout=timeout)

    def test_gpu_lock_unchanged(self):
        self.assertTrue(controller.GPU_LAUNCH_LOCKED)
        with self.assertRaisesRegex(ValueError, 'GPU launch locked'):
            controller.execute_gpu_stages()


if __name__ == '__main__':
    unittest.main(verbosity=2)
