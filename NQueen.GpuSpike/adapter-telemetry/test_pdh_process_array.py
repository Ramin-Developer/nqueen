"""Windows-only, CPU-process integration control; no GPU work is launched."""

import json
from pathlib import Path
import subprocess
import unittest


SCRIPT = Path(__file__).with_name('ProbePdhProcessArray.ps1')


class PdhProcessArrayTests(unittest.TestCase):
    def test_owned_process_appears_and_disappears(self):
        for attempt in range(2):
            with self.subTest(attempt=attempt):
                result = subprocess.run(['pwsh', '-NoProfile', '-NonInteractive', '-File', str(SCRIPT)],
                                        capture_output=True, text=True, encoding='utf-8', timeout=30, check=True)
                self.assertEqual('', result.stderr.strip())
                report = json.loads(result.stdout)
                self.assertEqual('OBSERVED_CPU_START_AND_EXIT', report['outcome'])
                self.assertGreater(report['baselineCount'], 0)
                self.assertEqual(0, report['baselineInvalid'])
                self.assertEqual(0, report['liveInvalid'])
                self.assertEqual(0, report['stoppedInvalid'])
                self.assertTrue(report['childObservedWhileLive'])
                self.assertFalse(report['childObservedAfterExit'])
                self.assertIn('does not validate GPU', report['note'])


if __name__ == '__main__':
    unittest.main()
