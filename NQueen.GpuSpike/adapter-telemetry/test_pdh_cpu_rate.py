"""Windows-only control of one fixed CPU rate counter; no GPU work."""

from datetime import datetime
import json
import math
from pathlib import Path
import subprocess
import unittest


SCRIPT = Path(__file__).with_name('ProbePdhCpuRate.ps1')


class CpuRateTests(unittest.TestCase):
    def test_baseline_and_successive_samples(self):
        result = subprocess.run(['pwsh', '-NoProfile', '-NonInteractive', '-File', str(SCRIPT)],
                                capture_output=True, text=True, encoding='utf-8', timeout=30, check=True)
        self.assertEqual('', result.stderr.strip())
        report = json.loads(result.stdout)
        self.assertEqual(r'\Processor(_Total)\% Processor Time', report['counter'])
        self.assertGreater(report['frequency'], 0)
        samples = report['samples']
        self.assertEqual(3, len(samples))
        self.assertEqual(0xC0000BC6, samples[0]['FormatCallStatus'])
        self.assertIsNone(samples[0]['Value'])
        for index, sample in enumerate(samples):
            with self.subTest(sample=index):
                self.assertIn(sample['RawStatus'], (0, 1))
                self.assertGreater(sample['RawFileTime'], 0)
                self.assertGreater(sample['QueryFileTime'], 0)
                self.assertLessEqual(sample['BeforeTicks'], sample['AfterTicks'])
                self.assertLessEqual(datetime.fromisoformat(sample['BeforeUtc']), datetime.fromisoformat(sample['AfterUtc']))
                if index:
                    previous = samples[index - 1]
                    self.assertGreater(sample['RawFileTime'], previous['RawFileTime'])
                    self.assertGreater(sample['QueryFileTime'], previous['QueryFileTime'])
                    self.assertGreater(sample['BeforeTicks'], previous['AfterTicks'])
                    self.assertEqual(0, sample['FormatCallStatus'])
                    self.assertIn(sample['FormatStatus'], (0, 1))
                    self.assertTrue(math.isfinite(sample['Value']))
                    self.assertGreaterEqual(sample['Value'], 0)
                    self.assertLessEqual(sample['Value'], 100)
        self.assertIn('do not establish GPU measurement intervals', report['note'])


if __name__ == '__main__':
    unittest.main()
