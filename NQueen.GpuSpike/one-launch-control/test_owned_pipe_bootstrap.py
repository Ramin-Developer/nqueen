import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import sys
import threading
import time
import unittest
from unittest import mock
import uuid

import native_streaming_collector as streaming
import owned_pipe_bootstrap as bootstrap
import owned_telemetry_cpu as owned
import cpu_process_supervisor as supervisor


def identity(pid=42):
    return {'Owner': {'Pid': pid, 'CreationTicks': 123},
            'Adapter': bootstrap.ADAPTER.copy(), 'Selected': bootstrap.SELECTED.copy()}


def records(owner, value=0.25):
    return [(f'pid_{owner["Owner"]["Pid"]}_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_Compute', 0, value)]


class Source:
    def __init__(self, owner, failure=None):
        self.identity = owner
        self.failure = failure
        self.reads = 0
        self.closed = False

    def read(self):
        self.reads += 1
        if self.failure == 'read':
            raise OSError('synthetic native query failure')
        if self.failure == 'missing':
            return [(name.replace(f'pid_{self.identity["Owner"]["Pid"]}_', 'pid_99999_'), status, value)
                    for name, status, value in records(self.identity)]
        if self.failure == 'invalid':
            return [(name, 0xC0000BBA, value) for name, _, value in records(self.identity)]
        if self.failure == 'churn' and self.reads > 1:
            return [(name.replace('eng_0', 'eng_1'), status, value) for name, status, value in records(self.identity)]
        return records(self.identity)

    def close(self):
        self.closed = True
        if self.failure == 'close':
            raise OSError('synthetic native close failure')


class MemoryJournal:
    def __init__(self):
        self.events = []

    def write(self, kind, payload=None):
        self.events.append((kind, payload))


class CollectorTests(unittest.TestCase):
    def test_persistent_streaming_baseline_and_post_completion_sample(self):
        source = Source(identity())
        journal = MemoryJournal()
        collector = streaming.StreamingCollector(identity(), lambda: source, journal, lambda: None)
        try:
            baseline = collector.start(time.monotonic() + 4)
            self.assertGreaterEqual(baseline['ValidSamples'], 2)
            self.assertGreaterEqual((baseline['LastTimestamp'] - baseline['FirstTimestamp']) / 1e9, 0.5)
            final = collector.finish(time.monotonic() + 3)
            self.assertGreater(final['ValidSamples'], baseline['ValidSamples'])
            self.assertEqual(final['FirstTimestamp'], baseline['FirstTimestamp'])
            self.assertGreater(final['LastTimestamp'], baseline['LastTimestamp'])
        finally:
            collector.close()
        self.assertTrue(source.closed)
        self.assertEqual(source.reads, len(journal.events))

    def test_missing_invalid_churning_and_native_failures_prevent_baseline(self):
        for failure in ('read', 'missing', 'invalid', 'churn', 'close'):
            with self.subTest(failure=failure):
                source = Source(identity(), failure)
                collector = streaming.StreamingCollector(identity(), lambda: source, MemoryJournal(), lambda: None)
                try:
                    if failure == 'close':
                        collector.start(time.monotonic() + 4)
                    else:
                        with self.assertRaises((ValueError, OSError)):
                            collector.start(time.monotonic() + 4)
                finally:
                    if failure in ('read', 'missing', 'invalid', 'churn', 'close'):
                        with self.assertRaises((ValueError, OSError)):
                            collector.close()
                self.assertTrue(source.closed)

    def test_deadline_and_owner_loss_fail_explicitly(self):
        source = Source(identity())
        collector = streaming.StreamingCollector(identity(), lambda: source, MemoryJournal(), lambda: None)
        try:
            with self.assertRaises(TimeoutError):
                collector.start(time.monotonic() + 0.01)
        finally:
            collector.close()
        collector = streaming.StreamingCollector(identity(), lambda: source, MemoryJournal(),
                                                 lambda: (_ for _ in ()).throw(ValueError('owner exited')))
        with self.assertRaisesRegex(ValueError, 'owner exited'):
            collector.start(time.monotonic() + 1)
        with self.assertRaises(ValueError):
            collector.close()

    def test_stalled_native_read_reports_unbounded_cleanup_and_eventually_closes(self):
        entered, release = threading.Event(), threading.Event()
        source = Source(identity())
        def read():
            entered.set()
            release.wait(5)
            return records(identity())
        source.read = read
        collector = streaming.StreamingCollector(identity(), lambda: source, MemoryJournal(), lambda: None)
        try:
            with self.assertRaises(TimeoutError):
                collector.start(time.monotonic() + 0.7)
            self.assertTrue(entered.is_set())
            with self.assertRaisesRegex(TimeoutError, 'not hard-bounded'):
                collector.close()
        finally:
            release.set()
            collector.close()
        self.assertTrue(source.closed)

    def test_unexpected_thread_failure_is_propagated(self):
        collector = streaming.StreamingCollector(identity(),
            lambda: (_ for _ in ()).throw(RuntimeError('unexpected source failure')), MemoryJournal(), lambda: None)
        with self.assertRaisesRegex(RuntimeError, 'unexpected source failure'):
            collector.start(time.monotonic() + 1)
        with self.assertRaises(RuntimeError):
            collector.close()

    def test_valid_sample_filter_never_persists_unrelated_process_identity(self):
        collector = streaming.StreamingCollector(identity(), None, None, None)
        record = records(identity()) + records(identity(99))
        raw = [(record[0], 0, 134000000000000000, 10, 20, 1) for record in record]
        sample = collector._sample(record, 1, 2, raw)
        self.assertEqual(2, sample['selectedCount'])
        self.assertEqual(1, len(sample['owned']))
        self.assertEqual(134000000000000000, sample['owned'][0]['rawTimestampFileTimeLocal'])
        self.assertIn('NOT_MEASUREMENT_INTERVAL', sample['rawTimestampSemantics'])
        self.assertNotIn('pid_99_', json.dumps(sample))
        for record in [records(identity(), float('nan')), records(identity(), True),
                       records(identity(), 101), records(identity()) * 2]:
            with self.assertRaises(ValueError):
                collector._sample(record, 1, 2)


class BindingTests(unittest.TestCase):
    def test_wrong_peer_and_changed_handle_fail_closed(self):
        for peer, observations in [(99, [(42, 123)]), (42, [(42, 123), (42, 124)])]:
            pipe = mock.Mock()
            pipe.peer_pid.return_value = peer
            with mock.patch.object(owned, '_identity', side_effect=observations), self.assertRaises(ValueError):
                bootstrap.bind_owner(pipe, 9, (42, 123), MemoryJournal(), 'release')

    def test_matching_retained_owner_and_pipe_peer_is_recorded(self):
        pipe = mock.Mock()
        pipe.peer_pid.return_value = 42
        journal = MemoryJournal()
        with mock.patch.object(owned, '_identity', return_value=(42, 123)):
            bootstrap.bind_owner(pipe, 9, (42, 123), journal, 'release')
        self.assertEqual(('owner-binding:release', {'pid': 42, 'creationTicks': 123, 'pipePeerPid': 42}), journal.events[0])

    def test_stale_child_evidence_blocks_pipe_and_process_before_startup(self):
        for filename in ('worker.jsonl', 'outcome.json'):
            with self.subTest(filename=filename):
                directory = Path(__file__).resolve().parents[2] / 'Results' / ('pipe-test-' + uuid.uuid4().hex)
                directory.mkdir()
                path = directory / filename
                path.write_bytes(b'prior child evidence')
                try:
                    with (mock.patch.object(bootstrap, 'OwnedPipe') as pipe,
                          mock.patch.object(supervisor, 'run_cpu_worker') as worker,
                          self.assertRaises(FileExistsError)):
                        bootstrap.run_cpu(directory, Source)
                    pipe.assert_not_called()
                    worker.assert_not_called()
                    self.assertEqual(b'prior child evidence', path.read_bytes())
                    events = [json.loads(line) for line in (directory / 'supervisor.jsonl').read_text().splitlines()]
                    self.assertEqual('failed', events[-1]['kind'])
                    self.assertNotIn('child-evidence-reserved', [event['kind'] for event in events])
                finally:
                    for artifact in directory.iterdir():
                        artifact.unlink()
                    directory.rmdir()

    def test_child_reservation_flush_failure_prevents_all_startup(self):
        for failed_flush in (2, 3):
            with self.subTest(failed_flush=failed_flush):
                directory = Path(__file__).resolve().parents[2] / 'Results' / ('pipe-test-' + uuid.uuid4().hex)
                directory.mkdir()
                original = bootstrap.os.fsync
                calls = 0
                def flush(handle):
                    nonlocal calls
                    calls += 1
                    if calls == failed_flush:
                        raise OSError('synthetic child reservation flush failure')
                    original(handle)
                try:
                    with (mock.patch.object(bootstrap.os, 'fsync', side_effect=flush),
                          mock.patch.object(bootstrap, 'OwnedPipe') as pipe,
                          mock.patch.object(supervisor, 'run_cpu_worker') as worker,
                          self.assertRaisesRegex(OSError, 'reservation flush failure')):
                        bootstrap.run_cpu(directory, Source)
                    pipe.assert_not_called()
                    worker.assert_not_called()
                    events = [json.loads(line) for line in (directory / 'supervisor.jsonl').read_text().splitlines()]
                    self.assertEqual('failed', events[-1]['kind'])
                finally:
                    for artifact in directory.iterdir():
                        artifact.unlink()
                    directory.rmdir()

    def test_all_child_reservations_are_durable_before_pipe_creation(self):
        directory = Path(__file__).resolve().parents[2] / 'Results' / ('pipe-test-' + uuid.uuid4().hex)
        directory.mkdir()
        def pipe(name):
            markers = [json.loads((directory / filename).read_text()) for filename in ('worker.jsonl', 'outcome.json')]
            self.assertEqual(markers[0]['reservationRunId'], markers[1]['reservationRunId'])
            self.assertEqual(['worker', 'outcome'], [marker['kind'] for marker in markers])
            raise OSError('synthetic stop before child startup')
        try:
            with (mock.patch.object(bootstrap, 'OwnedPipe', side_effect=pipe),
                  mock.patch.object(supervisor, 'run_cpu_worker') as worker,
                  self.assertRaisesRegex(OSError, 'before child startup')):
                bootstrap.run_cpu(directory, Source)
            worker.assert_not_called()
        finally:
            for artifact in directory.iterdir():
                artifact.unlink()
            directory.rmdir()

    def test_bootstrap_existing_evidence_prevents_launch(self):
        directory = Path(__file__).resolve().parents[2] / 'Results' / ('pipe-test-' + uuid.uuid4().hex)
        directory.mkdir()
        path = directory / 'supervisor.jsonl'
        path.write_text('prior evidence', encoding='utf-8')
        try:
            with mock.patch.object(supervisor, 'run_cpu_worker') as worker, self.assertRaises(FileExistsError):
                bootstrap.run_cpu(directory, Source)
            worker.assert_not_called()
            self.assertEqual('prior evidence', path.read_text(encoding='utf-8'))
        finally:
            path.unlink()
            directory.rmdir()


@unittest.skipUnless(sys.platform == 'win32', 'Windows native pipes and retained process handles required')
class RealCpuBootstrapTests(unittest.TestCase):
    def setUp(self):
        self.directory = Path(__file__).resolve().parents[2] / 'Results' / ('pipe-test-' + uuid.uuid4().hex)
        self.directory.mkdir()
        self.addCleanup(self.cleanup)
        original = supervisor.run_cpu_worker
        def worker(command, timeout, limit=supervisor.DEFAULT_MAX_OUTPUT_BYTES, *, observe_and_stop):
            def observe(handle, deadline):
                kernel = supervisor._windows_api()
                kernel.GetCurrentProcess.restype = wintypes.HANDLE
                kernel.DuplicateHandle.argtypes = [wintypes.HANDLE, wintypes.HANDLE, wintypes.HANDLE,
                    ctypes.POINTER(wintypes.HANDLE), wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
                kernel.DuplicateHandle.restype = wintypes.BOOL
                current, retained = kernel.GetCurrentProcess(), wintypes.HANDLE()
                if not kernel.DuplicateHandle(current, handle, current, ctypes.byref(retained), 0, False, 2):
                    raise ctypes.WinError(ctypes.get_last_error(), 'DuplicateHandle(test)')
                def verify_cleanup():
                    try:
                        self.assertEqual(0, kernel.WaitForSingleObject(retained, 0), 'owned CPU worker survived cleanup')
                    finally:
                        self.assertTrue(kernel.CloseHandle(retained))
                self.addCleanup(verify_cleanup)
                observe_and_stop(handle, deadline)
            return original(command, timeout, limit, observe_and_stop=observe)
        patch = mock.patch.object(supervisor, 'run_cpu_worker', side_effect=worker)
        patch.start()
        self.addCleanup(patch.stop)

    def cleanup(self):
        for path in self.directory.iterdir():
            path.unlink()
        self.directory.rmdir()

    def test_actual_owned_cpu_worker_streaming_release_completion_and_job_cleanup(self):
        run_id = bootstrap.run_cpu(self.directory, Source)
        events = [json.loads(line) for line in (self.directory / 'supervisor.jsonl').read_text().splitlines()]
        self.assertEqual('job-cleanup-observed', events[-1]['kind'])
        for phase in ('connect', 'release', 'completion'):
            binding = next(event['payload'] for event in events if event['kind'] == 'owner-binding:' + phase)
            self.assertEqual(binding['pid'], binding['pipePeerPid'])
            self.assertGreater(binding['creationTicks'], 0)
        self.assertEqual(1, sum(event['kind'] == 'send:release-once' for event in events))
        self.assertGreaterEqual(sum(event['kind'] == 'counter-sample' for event in events), 3)
        self.assertTrue(all(event['authorization'] == 'NOT_AUTHORIZED' and event['runId'] == run_id for event in events))
        outcome = json.loads((self.directory / 'outcome.json').read_text())
        worker_events = [json.loads(line) for line in (self.directory / 'worker.jsonl').read_text().splitlines()]
        self.assertIn('send:cpu-hold-ready', [event['kind'] for event in worker_events])
        self.assertNotIn('cpu-hold-failed', [event['kind'] for event in worker_events])
        self.assertEqual('RETURNED', outcome['outcome'])
        self.assertEqual(run_id, outcome['runId'])
        self.assertEqual([3 * lane + 7 for lane in range(32)], outcome['values'])

    def test_native_source_failure_no_release_and_no_retry(self):
        calls = []
        def source(identity):
            calls.append(identity)
            return Source(identity, 'read')
        with self.assertRaises((OSError, ExceptionGroup)):
            bootstrap.run_cpu(self.directory, source)
        self.assertEqual(1, len(calls))
        events = [json.loads(line) for line in (self.directory / 'supervisor.jsonl').read_text().splitlines()]
        self.assertEqual('failed', events[-1]['kind'])
        self.assertNotIn('send:release-once', [event['kind'] for event in events])

    def test_failed_counter_evidence_prevents_release_and_is_reported(self):
        original = bootstrap.Journal.write
        def write(journal, kind, payload=None):
            if kind == 'counter-sample':
                raise OSError('synthetic disk full')
            return original(journal, kind, payload)
        with mock.patch.object(bootstrap.Journal, 'write', new=write), self.assertRaises((OSError, ExceptionGroup)):
            bootstrap.run_cpu(self.directory, Source)
        events = [json.loads(line) for line in (self.directory / 'supervisor.jsonl').read_text().splitlines()]
        self.assertEqual('failed', events[-1]['kind'])
        self.assertNotIn('send:release-once', [event['kind'] for event in events])

    def test_unrelated_real_pipe_peer_is_rejected(self):
        # Connect from this test process, but bind against a different retained
        # live owner (the inert Python child supplied by the existing supervisor).
        run_id = str(uuid.uuid4())
        pipe = bootstrap.OwnedPipe('NQueen.CpuProtocol.' + run_id.replace('-', ''))
        self.addCleanup(pipe.close)
        journal = MemoryJournal()
        kernel = supervisor._windows_api()
        kernel.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD,
                                      ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
        kernel.CreateFileW.restype = wintypes.HANDLE
        client = kernel.CreateFileW('\\\\.\\pipe\\NQueen.CpuProtocol.' + run_id.replace('-', ''),
                                    0xC0000000, 0, None, 3, 0, None)
        self.assertNotEqual(ctypes.c_void_p(-1).value, client)
        self.addCleanup(kernel.CloseHandle, client)
        def observe(handle, deadline):
            pipe.connect(deadline)
            self.assertEqual(__import__('os').getpid(), pipe.peer_pid())
            with self.assertRaisesRegex(ValueError, 'pipe peer'):
                bootstrap.bind_owner(pipe, handle, owned._identity(handle), journal, 'connect')
        supervisor.run_cpu_worker([str(Path(sys.executable).resolve()), '-I', '-B', '-c',
                                   'import time; time.sleep(20)'], 5, observe_and_stop=observe)
        self.assertEqual([], journal.events)


if __name__ == '__main__':
    unittest.main(verbosity=2)
