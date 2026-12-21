import importlib.util
import os
from pathlib import Path
import sys
import tempfile
import time
import unittest

ROOT = Path(os.environ.get('PILOT_CONTROLLER_DIR', Path(__file__).resolve().parent))
spec = importlib.util.spec_from_file_location('deadline_controller', ROOT / 'controller.py')
controller = importlib.util.module_from_spec(spec)
spec.loader.exec_module(controller)


class DeadlineTests(unittest.TestCase):
    def run_child(self, health, *, total=10, silence=5, expected_reason=None):
        protocol = controller.Protocol(10, 'all', 'baseline')
        with tempfile.TemporaryDirectory(prefix='nqueen-deadline-') as folder:
            prefix = Path(folder) / 'child'
            args = [sys.executable, str(ROOT / 'synthetic_child.py'), 'ok']
            if expected_reason is None:
                status = controller.supervise(args, prefix, protocol, health, startup=5, silence=silence, total=total)
                self.assertIsNone(status['reason'])
            else:
                with self.assertRaisesRegex(ValueError, expected_reason):
                    controller.supervise(args, prefix, protocol, health, startup=5, silence=silence, total=total)
            replies = Path(str(prefix) + '.control').read_text(encoding='utf-8').splitlines()
            return protocol, replies

    def test_normal_full_protocol(self):
        protocol, replies = self.run_child(lambda: True)
        self.assertEqual('DONE', protocol.phase)
        self.assertEqual(64, protocol.position)
        self.assertEqual(65, protocol.authorizations)
        self.assertEqual(65, len(replies))
        self.assertEqual('GO warmup 0 1 0', replies[0])
        self.assertEqual('GO batch 2016 29 1024', replies[-1])

    def test_total_deadline_during_warmup_health(self):
        def health():
            time.sleep(.5)
            return True
        protocol, replies = self.run_child(health, total=.35, expected_reason='total timeout')
        self.assertEqual('REQUEST_WARMUP', protocol.phase)
        self.assertEqual(0, protocol.authorizations)
        self.assertEqual([], replies)

    def test_total_deadline_during_batch_health(self):
        calls = 0
        def health():
            nonlocal calls
            calls += 1
            if calls == 2:
                time.sleep(.5)
            return True
        protocol, replies = self.run_child(health, total=.35, expected_reason='total timeout')
        self.assertEqual(2, calls)
        self.assertEqual('REQUEST_BATCH', protocol.phase)
        self.assertEqual(0, protocol.position)
        self.assertEqual(1, protocol.authorizations)
        self.assertEqual(['GO warmup 0 1 0'], replies)

    def test_silence_deadline_during_health(self):
        def health():
            time.sleep(.5)
            return True
        protocol, replies = self.run_child(health, silence=.35, expected_reason='silence timeout')
        self.assertEqual('REQUEST_WARMUP', protocol.phase)
        self.assertEqual(0, protocol.authorizations)
        self.assertEqual([], replies)

    def test_health_failure_sends_nothing(self):
        protocol, replies = self.run_child(lambda: False, expected_reason='health not established')
        self.assertEqual('REQUEST_WARMUP', protocol.phase)
        self.assertEqual(0, protocol.authorizations)
        self.assertEqual([], replies)

    def test_send_failure_does_not_advance(self):
        protocol = controller.Protocol(10, 'all', 'baseline')
        protocol.phase = 'REQUEST_WARMUP'
        event = {'kind': 'REQUEST', 'timestamp': '2026-12-21T19:00:00+00:00',
                 'data': {'phase': 'warmup', 'offset': 0, 'length': 1, 'window': 0}}
        def send(_reply):
            raise ValueError('injected send failure')
        with self.assertRaisesRegex(ValueError, 'injected send failure'):
            protocol.request(event, lambda: True, send)
        self.assertEqual('REQUEST_WARMUP', protocol.phase)
        self.assertEqual(0, protocol.authorizations)

    def test_controller_still_locked(self):
        self.assertTrue(controller.GPU_LAUNCH_LOCKED)
        with self.assertRaisesRegex(ValueError, 'GPU launch locked'):
            controller.execute_gpu_stages()


if __name__ == '__main__':
    unittest.main(verbosity=2)
