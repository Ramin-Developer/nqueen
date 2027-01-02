import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor
import nsight_session_binding as binding


class SessionBindingTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.directory = Path(self.temporary.name)
        self.reconcile = mock.Mock()
        self.command = mock.Mock(side_effect=lambda session, directory: ['owner', session, str(directory)])

    def test_success_uses_one_reserved_identity_and_verified_job(self):
        def run(command, timeout, limit, **kwargs):
            reservation = json.loads((self.directory / 'session-reservation.json').read_text())
            self.assertEqual({'session': command[1], 'state': 'reserved'}, reservation)
            self.assertEqual(90, timeout)
            self.assertEqual(65536, limit)
            self.assertTrue(kwargs['verify_empty_job'])
            return supervisor.WorkerResult(0, json.dumps({'session': command[1], 'state': 'stopped'}).encode(), b'')
        session = binding.run_bound_session(self.directory, self.command, self.reconcile, run=run)
        self.assertRegex(session, r'^NQueen-[0-9a-f]{32}$')
        self.reconcile.assert_called_once_with(session)
        self.command.assert_called_once_with(session, self.directory)
        evidence = json.loads((self.directory / 'session-owner-result.json').read_text())
        self.assertEqual(session, evidence['session'])
        self.assertEqual(0, evidence['returncode'])

    def test_stale_reservation_never_starts_or_reconciles(self):
        path = self.directory / 'session-reservation.json'
        path.write_text('existing evidence')
        run = mock.Mock()
        with self.assertRaises(FileExistsError):
            binding.run_bound_session(self.directory, self.command, self.reconcile, run=run)
        self.assertEqual('existing evidence', path.read_text())
        self.command.assert_not_called()
        run.assert_not_called()
        self.reconcile.assert_not_called()

    def test_reservation_flush_failure_prevents_owner_start(self):
        run = mock.Mock()
        with (mock.patch.object(binding.os, 'fsync', side_effect=OSError('flush failed')),
              self.assertRaisesRegex(OSError, 'flush failed')):
            binding.run_bound_session(self.directory, self.command, self.reconcile, run=run)
        self.command.assert_not_called()
        run.assert_not_called()
        self.reconcile.assert_not_called()

    def test_owner_evidence_flush_failure_prevents_reconciliation(self):
        result = supervisor.WorkerResult(0, b'{}', b'')
        with (mock.patch.object(binding.os, 'fsync', side_effect=[None, OSError('owner evidence failed')]),
              self.assertRaisesRegex(OSError, 'owner evidence failed')):
            binding.run_bound_session(self.directory, self.command, self.reconcile,
                                      run=mock.Mock(return_value=result))
        self.reconcile.assert_not_called()

    def test_supervision_failures_never_reconcile_or_retry(self):
        for failure in (supervisor.CleanupIncomplete('unproved cleanup'),
                        supervisor.WorkerTimeout('deadline'), RuntimeError('start failure')):
            with self.subTest(failure=failure), tempfile.TemporaryDirectory() as temp:
                run = mock.Mock(side_effect=failure)
                with self.assertRaises(type(failure)):
                    binding.run_bound_session(Path(temp), self.command, self.reconcile, run=run)
                run.assert_called_once()
                self.reconcile.assert_not_called()

    def test_invalid_or_unrelated_acknowledgement_never_reconciles(self):
        cases = (b'', b'{}', b'\xff', b'{"session":"NQueen-00000000000000000000000000000000","state":"stopped"}',
                 b'{"session":"a","session":"b","state":"stopped"}')
        for output in cases:
            with self.subTest(output=output), tempfile.TemporaryDirectory() as temp:
                run = mock.Mock(return_value=supervisor.WorkerResult(0, output, b''))
                with self.assertRaises(binding.SessionBindingError):
                    binding.run_bound_session(Path(temp), self.command, self.reconcile, run=run)
                run.assert_called_once()
                self.reconcile.assert_not_called()

    def test_nonzero_or_stderr_never_reconciles(self):
        for result in (supervisor.WorkerResult(1, b'', b''), supervisor.WorkerResult(0, b'{}', b'warning')):
            with self.subTest(result=result), tempfile.TemporaryDirectory() as temp:
                with self.assertRaises(binding.SessionBindingError):
                    binding.run_bound_session(Path(temp), self.command, self.reconcile,
                                              run=mock.Mock(return_value=result))
                self.reconcile.assert_not_called()

    @unittest.skipUnless(sys.platform == 'win32', 'Windows Job Objects are required')
    def test_real_inert_owner_and_verified_job_cleanup(self):
        def command(session, directory):
            code = 'import json,sys; print(json.dumps({"session":sys.argv[1],"state":"stopped"}))'
            return [sys.executable, '-c', code, session]
        session = binding.run_bound_session(self.directory, command, self.reconcile)
        self.reconcile.assert_called_once_with(session)


if __name__ == '__main__':
    unittest.main()
