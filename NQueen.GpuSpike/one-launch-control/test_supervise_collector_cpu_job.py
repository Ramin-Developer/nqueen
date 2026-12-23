from datetime import datetime
import json
from pathlib import Path
import sys
import unittest
from unittest import mock

import cpu_process_supervisor
import supervise_collector_cpu_job as supervisor
import test_collect_cpu as fixtures


NOW = datetime.fromisoformat('2026-01-01T00:00:05+00:00')


def valid_report():
    return fixtures.check(fixtures.document())


class CpuCollectorJobTests(unittest.TestCase):
    def test_valid_report_stays_inconclusive(self):
        report = valid_report()
        self.assertEqual(report, supervisor.validate_report(json.dumps(report), NOW))
        self.assertEqual('CPU_ONLY_NO_GPU_AUTHORIZATION', report['status'])
        self.assertEqual('UNVERIFIED_FIXED_PATH_EXPANSION', report['dynamicDiscovery'])

    def test_malformed_reports_are_rejected(self):
        for field, value in (('status', 'PASS'), ('dynamicDiscovery', 'VERIFIED'),
                             ('ownerPid', True), ('ownerCreationTicks', 0), ('extra', 1)):
            report = valid_report()
            report[field] = value
            with self.subTest(field=field), self.assertRaises((ValueError, KeyError, TypeError)):
                supervisor.validate_report(json.dumps(report), NOW)
        with self.assertRaises(ValueError):
            supervisor.validate_report('{"status":"A","status":"B"}', NOW)
        with self.assertRaises(ValueError):
            supervisor.validate_report('{', NOW)

    @mock.patch.object(Path, 'is_file', return_value=True)
    @mock.patch.object(cpu_process_supervisor, 'run_cpu_worker')
    def test_fixed_command_and_explicit_failures(self, execute, _exists):
        report = valid_report()
        execute.return_value = cpu_process_supervisor.WorkerResult(0, json.dumps(report).encode(), b'')
        with mock.patch.object(supervisor, 'datetime') as clock:
            clock.now.return_value = NOW
            self.assertEqual(report, supervisor.run())
        execute.assert_called_once_with([str(Path(sys.executable).resolve()), '-B', str(supervisor.COLLECTOR)],
                                        30, 64 * 1024)
        for result in (cpu_process_supervisor.WorkerResult(1, b'', b'collector failed'),
                       cpu_process_supervisor.WorkerResult(0, b'{}', b'warning'),
                       cpu_process_supervisor.WorkerResult(0, b'\xff', b'')):
            execute.reset_mock()
            execute.return_value = result
            with self.subTest(result=result), self.assertRaises(ValueError):
                supervisor.run()
            execute.assert_called_once()
        execute.reset_mock()
        execute.side_effect = cpu_process_supervisor.WorkerTimeout('deadline')
        with self.assertRaises(cpu_process_supervisor.WorkerTimeout):
            supervisor.run()
        execute.assert_called_once()

    @mock.patch.object(cpu_process_supervisor, 'run_cpu_worker')
    def test_no_arguments_or_missing_collector_never_start_worker(self, execute):
        with mock.patch.object(Path, 'is_file', return_value=False), self.assertRaises(FileNotFoundError):
            supervisor.run()
        with mock.patch.object(sys, 'argv', ['supervisor.py', '--gpu']), self.assertRaises(ValueError):
            supervisor.main()
        execute.assert_not_called()


if __name__ == '__main__':
    unittest.main(verbosity=2)
