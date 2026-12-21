"""Windows-only control for a late CPU-process rate instance; no GPU work."""

import json
import math
from pathlib import Path
import subprocess
import unittest


SCRIPT = Path(__file__).with_name('ProbePdhLateCpuRate.ps1')


class LateCpuRateTests(unittest.TestCase):
    def test_late_instance_is_observed_without_assuming_its_first_baseline(self):
        result = subprocess.run(['pwsh', '-NoProfile', '-NonInteractive', '-File', str(SCRIPT)],
                                capture_output=True, text=True, encoding='utf-8', timeout=30, check=True)
        self.assertEqual('', result.stderr.strip())
        report = json.loads(result.stdout)
        self.assertEqual(r'\Process V2(*)\% Processor Time', report['counter'])
        self.assertGreater(report['frequency'], 0)
        samples = [report[key] for key in ('baseline', 'first', 'second', 'afterExit')]
        for index, sample in enumerate(samples):
            with self.subTest(sample=index):
                self.assertLessEqual(sample['BeforeTicks'], sample['AfterTicks'])
                if index:
                    self.assertGreater(sample['BeforeTicks'], samples[index - 1]['AfterTicks'])
                    self.assertGreaterEqual((sample['BeforeTicks'] - samples[index - 1]['AfterTicks']) /
                                            report['frequency'], 1.0)
        first, second, after = samples[1:]
        self.assertEqual(1, first['Matches'])
        self.assertIsNotNone(first['Status'])
        if first['Status'] not in (0, 1):
            self.assertIsNone(first['Value'])
        else:
            self.assertTrue(math.isfinite(first['Value']))
        self.assertEqual(1, second['Matches'])
        self.assertIn(second['Status'], (0, 1))
        self.assertTrue(math.isfinite(second['Value']))
        self.assertGreaterEqual(second['Value'], 0)
        self.assertEqual(0, after['Matches'])
        self.assertIsNone(after['Value'])
        self.assertIn('must not be assumed', report['note'])


if __name__ == '__main__':
    unittest.main()
