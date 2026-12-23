import importlib.util
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest import mock

ROOT = Path(os.environ['PILOT_CONTROLLER_DIR'])
spec = importlib.util.spec_from_file_location('n10_controller', ROOT / 'controller.py')
controller = importlib.util.module_from_spec(spec)
spec.loader.exec_module(controller)


class N10ScopeTests(unittest.TestCase):
    def test_exact_stages_and_batches(self):
        expected = [(10, mode, variant) for mode in ('all', 'unique')
                    for variant in ('baseline', 'candidate')]
        self.assertEqual(expected, controller.stage_sequence())
        self.assertEqual([(0, 1024), (1024, 1021)], controller.windows(10))
        batches = controller.batches(10)
        self.assertEqual(64, len(batches))
        self.assertEqual((2016, 29, 1024), batches[-1])
        self.assertEqual(2045, sum(length for _, length, _ in batches))
        for target in expected:
            self.assertEqual(batches, controller.Protocol(*target).expected)

    def test_other_boards_are_rejected(self):
        for n in (4, 16, 18, 19, 20, 10.0, True, '10'):
            with self.subTest(n=n):
                with self.assertRaises(ValueError):
                    controller.windows(n)
                with self.assertRaises(ValueError):
                    controller.Protocol(n, 'all', 'baseline')

    def test_failure_stops_later_stages(self):
        seen = []
        def stage(*target):
            seen.append(target)
            return len(seen) < 2
        with self.assertRaisesRegex(ValueError, 'stage failed'):
            controller.orchestrate(stage, lambda: True)
        self.assertEqual(controller.stage_sequence()[:2], seen)

    def test_missing_health_prevents_stage(self):
        stage = mock.Mock()
        with self.assertRaisesRegex(ValueError, 'preflight'):
            controller.orchestrate(stage, lambda: False)
        stage.assert_not_called()

    def test_launch_lock_precedes_manifest_or_worker(self):
        self.assertIs(controller.GPU_LAUNCH_LOCKED, True)
        with mock.patch.object(controller, 'verify_manifest') as verify:
            with self.assertRaisesRegex(ValueError, 'locked'):
                controller.execute_gpu_stages()
            verify.assert_not_called()

    def test_locked_child_and_four_cpu_synthetic_stages(self):
        binary = ROOT / 'bin' / 'Release' / 'net11.0' / 'Pilot.dll'
        self.assertTrue(binary.is_file(), 'build the isolated locked pilot first')
        locked = subprocess.run(['dotnet', str(binary), 'gpu', '10', 'all', 'baseline',
                                 'unused', 'unused'], capture_output=True, text=True, timeout=10)
        self.assertNotEqual(0, locked.returncode)
        self.assertIn('GPU execution hard-locked', locked.stdout)
        with tempfile.TemporaryDirectory(prefix='nqueen-n10-synthetic-') as folder:
            root = Path(folder)
            outputs = {}
            for n, mode, variant in controller.stage_sequence():
                with self.subTest(mode=mode, variant=variant):
                    stage = root / (mode + '-' + variant)
                    stage.mkdir()
                    protocol = controller.Protocol(n, mode, variant, synthetic=True)
                    command = ['dotnet', str(binary), 'synthetic', mode, variant, str(stage)]
                    status = controller.supervise(command, stage / 'child', protocol, lambda: True,
                                                  startup=10, silence=10, total=30)
                    self.assertIsNone(status['reason'])
                    self.assertEqual(65, protocol.authorizations)
                    self.assertEqual(64, protocol.position)
                    self.assertEqual(724 if mode == 'all' else 92, protocol.result['result'])
                    self.assertFalse(protocol.result['gpuExactlyOnceClaimed'])
                    outputs[mode, variant] = (stage / 'output.bin').read_bytes()
                    self.assertEqual((stage / 'host-input.bin').read_bytes(),
                                     (stage / 'device-input.bin').read_bytes())
                    self.assertEqual((stage / 'host-map.bin').read_bytes(),
                                     (stage / 'device-map.bin').read_bytes())
            for mode in ('all', 'unique'):
                self.assertEqual(outputs[mode, 'baseline'], outputs[mode, 'candidate'])


if __name__ == '__main__':
    unittest.main()
