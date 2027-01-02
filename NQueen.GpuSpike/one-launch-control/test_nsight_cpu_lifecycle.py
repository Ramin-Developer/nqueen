from contextlib import closing
import json
from pathlib import Path
import sqlite3
import tempfile
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor
import nsight_cpu_lifecycle as lifecycle


class CpuLifecycleTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.folder = Path(self.temp.name)
        self.session = 'NQueen-' + 'a' * 32

    def test_worker_reservation_must_match_exactly(self):
        reservation = self.folder / 'session-reservation.json'
        reservation.write_text(json.dumps({'session': self.session, 'state': 'reserved'}))
        lifecycle._validate_reservation(self.folder, self.session)
        with self.assertRaisesRegex(ValueError, 'does not match'):
            lifecycle._validate_reservation(self.folder, 'NQueen-' + 'b' * 32)
        reservation.write_text('{"session":"a","session":"b","state":"reserved"}')
        with self.assertRaisesRegex(ValueError, 'duplicate'):
            lifecycle._validate_reservation(self.folder, self.session)

    def test_owner_requires_successful_start_before_launch(self):
        with (mock.patch.object(lifecycle, '_start', side_effect=RuntimeError('start failed')),
              mock.patch.object(lifecycle, '_stage', return_value=supervisor.WorkerResult(0, b'[]', b'')) as stage,
              self.assertRaisesRegex(RuntimeError, 'start failed')):
            lifecycle._owner(self.folder, self.session)
        self.assertEqual(['sessions-before'], [call.args[1] for call in stage.call_args_list])

    def test_failure_records_read_only_session_state_without_reconciliation(self):
        primary = supervisor.CleanupIncomplete('cleanup unproved')
        for output in (b'[]', b'null', b'[{"name":"other"}]', b'invalid'):
            with self.subTest(output=output), tempfile.TemporaryDirectory() as temp:
                with (mock.patch.object(type(lifecycle.NSYS), 'is_file', return_value=True),
                      mock.patch.object(lifecycle.binding, 'run_bound_session', side_effect=primary),
                      mock.patch.object(lifecycle, '_stage',
                                        return_value=supervisor.WorkerResult(0, output, b'')) as stage):
                    if output == b'[]':
                        with self.assertRaises(supervisor.CleanupIncomplete) as raised:
                            lifecycle.run_cpu_lifecycle(Path(temp))
                        self.assertIs(primary, raised.exception)
                    else:
                        with self.assertRaises(BaseExceptionGroup) as raised:
                            lifecycle.run_cpu_lifecycle(Path(temp))
                        self.assertIs(primary, raised.exception.exceptions[0])
                self.assertEqual('sessions-after-failure', stage.call_args.args[1])
                self.assertEqual('list', stage.call_args.args[2][2])

    def test_owner_rejects_failed_launch_before_finalize(self):
        result = supervisor.WorkerResult(1, b'', b'failed')
        with (mock.patch.object(lifecycle, '_start'),
              mock.patch.object(lifecycle, '_stage', side_effect=[supervisor.WorkerResult(0, b'[]', b''), result]) as stage,
              self.assertRaisesRegex(RuntimeError, 'target failed')):
            lifecycle._owner(self.folder, self.session)
        self.assertEqual(['sessions-before', 'launch'], [call.args[1] for call in stage.call_args_list])

    def test_existing_or_unrecognized_session_list_prevents_start(self):
        for output in (b'null', b'{}', b'[{"name":"other"}]'):
            with self.subTest(output=output), tempfile.TemporaryDirectory() as temp:
                with (mock.patch.object(lifecycle, '_start') as start,
                      mock.patch.object(lifecycle, '_stage', return_value=supervisor.WorkerResult(0, output, b'')),
                      self.assertRaisesRegex(RuntimeError, 'not empty before start')):
                    lifecycle._owner(Path(temp), self.session)
                start.assert_not_called()

    def test_missing_finalized_report_fails(self):
        results = [supervisor.WorkerResult(0, b'[]', b''), supervisor.WorkerResult(0, b'', b''),
                   supervisor.WorkerResult(0, b'', b'')]
        with (mock.patch.object(lifecycle, '_start'),
              mock.patch.object(lifecycle, '_stage', side_effect=results) as stage,
              self.assertRaisesRegex(RuntimeError, 'did not finalize')):
            lifecycle._owner(self.folder, self.session)
        self.assertEqual(['sessions-before', 'launch', 'finalize'], [call.args[1] for call in stage.call_args_list])

    def test_worker_trace_requires_matching_session_and_thread_pid(self):
        pid = 1234
        (self.folder / 'stop.json').write_text(json.dumps({'session': self.session, 'pid': pid,
            'returncode': 0, 'stdout': 'Report generation deferred (id: abcdef12).'}))
        (self.folder / 'finalize.json').write_text(json.dumps({'returncode': 0,
            'stdout': f'Finalizing (session: {self.session}, id: abcdef12)\nFinalized 1 of 1 deferred collection(s).'}))
        with closing(sqlite3.connect(self.folder / 'trace.sqlite')) as db, db:
            db.execute('CREATE TABLE ThreadNames (globalTid INTEGER)')
            db.execute('INSERT INTO ThreadNames VALUES (?)', ((1 << 48) | (pid << 24) | 42,))
        lifecycle._verify_worker_trace(self.folder, self.session)
        self.assertEqual(1, json.loads((self.folder / 'worker-trace.json').read_text())['threadRecords'])
        with self.assertRaisesRegex(ValueError, 'identity is invalid'):
            lifecycle._verify_worker_trace(self.folder, 'NQueen-' + 'b' * 32)
        with closing(sqlite3.connect(self.folder / 'trace.sqlite')) as db, db:
            db.execute('DELETE FROM ThreadNames')
        with self.assertRaisesRegex(ValueError, 'no CPU worker thread'):
            lifecycle._verify_worker_trace(self.folder, self.session)

    def test_target_rechecks_owner_after_stop_and_records_cleanup(self):
        def worker(command, timeout, *, observe_and_stop, verify_empty_job):
            self.assertTrue(verify_empty_job)
            observe_and_stop(42, 100)
            return supervisor.WorkerResult(1, b'', b'')
        with (mock.patch.object(lifecycle.supervisor, 'run_cpu_worker', side_effect=worker),
              mock.patch.object(lifecycle.owned, '_identity', return_value=(99, 123)),
              mock.patch.object(lifecycle.time, 'monotonic', return_value=90),
              mock.patch.object(lifecycle.trace, 'stop_session',
                                return_value=supervisor.WorkerResult(0, b'deferred', b'')) as stop):
            lifecycle._target(self.folder, self.session)
        self.assertEqual(self.session, json.loads((self.folder / 'stop.json').read_text())['session'])
        self.assertEqual(1, json.loads((self.folder / 'worker-cleanup.json').read_text())['returncode'])
        stop.assert_called_once()

    def test_changed_owner_rejects_stop_before_cleanup_record(self):
        def worker(command, timeout, *, observe_and_stop, verify_empty_job):
            observe_and_stop(42, 100)
        with (mock.patch.object(lifecycle.supervisor, 'run_cpu_worker', side_effect=worker),
              mock.patch.object(lifecycle.owned, '_identity', side_effect=[(99, 123), (99, 124)]),
              mock.patch.object(lifecycle.time, 'monotonic', return_value=90),
              mock.patch.object(lifecycle.trace, 'stop_session',
                                return_value=supervisor.WorkerResult(0, b'', b'')),
              self.assertRaisesRegex(RuntimeError, 'identity changed')):
            lifecycle._target(self.folder, self.session)
        self.assertFalse((self.folder / 'worker-cleanup.json').exists())


if __name__ == '__main__':
    unittest.main()
