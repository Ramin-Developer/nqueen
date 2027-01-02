import copy
from datetime import datetime, timedelta, timezone
import json
import struct
import time
import unittest
from unittest import mock

import cpu_process_supervisor as supervisor
import native_streaming_collector as streaming
import owned_cuda_bootstrap as cuda
import owned_pipe_bootstrap as bootstrap
import owned_telemetry_cpu as owned


RUN = '3ea6c756-365d-492b-90d6-f8c36af7565c'
OWNER = (42, 123)
IDENTITY = {'Owner': {'Pid': 42, 'CreationTicks': 123},
            'Adapter': bootstrap.ADAPTER.copy(), 'Selected': bootstrap.SELECTED.copy()}
OBSERVATION = {'identity': {'uuid': bootstrap.UUID, 'luid': '0x00000000_0x0000007b',
                            'pci': '00000000:01:00.0', 'physical': 0},
               'source': 'SYNTHETIC_INDEPENDENT_OBSERVER'}


def frame(sequence, kind, payload, run=RUN):
    body = json.dumps({'RunId': run, 'Sequence': sequence, 'Kind': kind, 'Payload': payload}).encode()
    return struct.pack('<i', len(body)) + body


def completion():
    return {'Identity': copy.deepcopy(IDENTITY), 'Values': [3 * i + 7 for i in range(32)]}


def solver_completion():
    now = datetime.now(timezone.utc)
    started = now.isoformat()
    finished = (now + timedelta(seconds=1)).isoformat()
    return {'Identity': copy.deepcopy(IDENTITY), 'BoardSize': 19, 'SolutionMode': 'All',
            'DisplayMode': 'Hide', 'StorageMode': 'CountOnly', 'Count': cuda.EXPECTED_NINETEEN_COUNT,
            'ExpectedCount': cuda.EXPECTED_NINETEEN_COUNT, 'ElapsedSeconds': 1.5,
            'TaskCount': 100, 'GpuTaskCount': 100, 'BatchSize': 32, 'BatchCount': 4,
            'DispatchStartTimestamp': 1_000_000_000, 'DispatchEndTimestamp': 2_000_000_000,
            'TimestampFrequency': 1_000_000_000, 'DispatchStartedUtc': started,
            'DispatchCompletedUtc': finished}


def snapshot(samples=2):
    return {'Identity': copy.deepcopy(IDENTITY), 'FirstTimestamp': 1_000_000_000,
            'LastTimestamp': 1_000_000_000 + (samples - 1) * 500_000_000,
            'TimestampFrequency': 1_000_000_000, 'ObservedUtc': datetime.now(timezone.utc).isoformat(),
            'ValidSamples': samples}


class Pipe:
    def __init__(self, data):
        self.data = data
        self.sent = []
        self.closed = False
        self.check = lambda: None

    def connect(self, deadline):
        self.check()

    def peer_pid(self):
        return 42

    def read(self, size, deadline):
        self.check()
        if len(self.data) < size:
            raise EOFError('synthetic pipe disconnected')
        result, self.data = self.data[:size], self.data[size:]
        return result

    def write(self, data, deadline):
        self.check()
        size = struct.unpack('<i', data[:4])[0]
        assert size == len(data) - 4
        self.sent.append(json.loads(data[4:]))

    def close(self):
        self.closed = True


class Journal:
    def __init__(self):
        self.events = []

    def write(self, kind, payload=None):
        self.events.append((kind, copy.deepcopy(payload)))


class Source:
    def __init__(self):
        self.reads = 0
        self.closed = False

    def read(self):
        self.reads += 1
        return [('pid_42_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_Compute', 0, 0.1)]

    def close(self):
        self.closed = True


class CoordinationTests(unittest.TestCase):
    def setUp(self):
        self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                         + frame(3, 'completed', completion())
                         + frame(4, 'completion-hold-ready', IDENTITY['Owner']))
        self.journal = Journal()
        self.observer = mock.Mock(return_value=copy.deepcopy(OBSERVATION))
        self.source = mock.Mock()
        self.deadline = time.monotonic() + 8
        self.owner_patch = mock.patch.object(owned, '_identity', return_value=OWNER)
        self.owner_patch.start()
        self.addCleanup(self.owner_patch.stop)

    def run_protocol(self):
        cuda.coordinate_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                         self.observer, self.source)

    def test_unconditional_lock_precedes_all_operations(self):
        with self.assertRaisesRegex(RuntimeError, 'unconditionally locked'):
            self.run_protocol()
        self.assertEqual([], self.journal.events)
        self.observer.assert_not_called()
        self.source.assert_not_called()
        self.assertEqual([], self.pipe.sent)
        owned._identity.assert_not_called()

    def test_synthetic_streaming_full_order_and_retained_binding(self):
        source = Source()
        def make_source(identity):
            identity['Owner']['Pid'] = 999
            return source
        self.source.side_effect = make_source
        with mock.patch.object(cuda, '_streaming_lock'):
            self.run_protocol()
        self.assertEqual(['baseline-ready', 'release-once', 'collection-complete'],
                         [message['Kind'] for message in self.pipe.sent])
        self.assertEqual(IDENTITY, self.pipe.sent[1]['Payload'])
        self.assertEqual([1, 2, 3], [message['Sequence'] for message in self.pipe.sent])
        self.assertGreaterEqual(source.reads, 3)
        self.assertTrue(source.closed)
        self.assertEqual(3, self.observer.call_count)
        kinds = [event[0] for event in self.journal.events]
        for earlier, later in [('receive:identity-ready', 'independent-adapter:identity-ready'),
                               ('send:baseline-ready', 'receive:prepared'),
                               ('independent-adapter:prepared', 'send:release-once'),
                               ('receive:completed', 'independent-adapter:completion'),
                               ('owner-binding:completion', 'send:collection-complete'),
                               ('receive:completion-hold-ready', 'owner-binding:hold')]:
            self.assertLess(kinds.index(earlier), kinds.index(later))
        self.assertEqual('streaming-protocol-complete-inconclusive-no-cleanup-proof', kinds[-1])
        self.assertFalse(self.pipe.closed)

    def test_trace_stop_occurs_after_valid_hold_and_rechecks_owner(self):
        self.source.return_value = Source()
        result = {'session': 'owned', 'stdout': 'stopped', 'stderr': ''}
        stop = mock.Mock(return_value=result)
        with mock.patch.object(cuda, '_streaming_lock'):
            cuda.coordinate_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                             self.observer, self.source, stop_trace=stop)
        stop.assert_called_once()
        self.assertIn(('trace-stop-completed', result), self.journal.events)
        kinds = [event[0] for event in self.journal.events]
        for earlier, later in [('receive:completion-hold-ready', 'owner-binding:hold'),
                               ('owner-binding:hold', 'trace-stop-started'),
                               ('trace-stop-started', 'owner-binding:trace-stop'),
                               ('owner-binding:trace-stop', 'trace-stop-completed')]:
            self.assertLess(kinds.index(earlier), kinds.index(later))

    def test_streaming_entry_forwards_trace_stop_callback(self):
        stop = mock.Mock()
        with (mock.patch.object(cuda, '_streaming_lock'),
              mock.patch.object(cuda, '_run') as run,
              mock.patch.object(cuda, 'coordinate_streaming_locked') as coordinate):
            cuda.run_streaming('evidence', stop_trace=stop)
            callback = run.call_args.args[1]
            callback(self.pipe, 9, self.deadline, RUN, self.journal)
        self.assertIs(stop, coordinate.call_args.kwargs['stop_trace'])

    def test_trace_stop_failures_and_invalid_hold_fail_closed(self):
        for failure in ('hold', 'stop', 'owner'):
            with self.subTest(failure=failure):
                ready = {'Pid': 99, 'CreationTicks': 123} if failure == 'hold' else IDENTITY['Owner']
                self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                                 + frame(3, 'completed', completion()) + frame(4, 'completion-hold-ready', ready))
                self.journal = Journal()
                self.source.return_value = Source()
                def stop(deadline):
                    if failure == 'stop':
                        raise RuntimeError('stop failed')
                    if failure == 'owner':
                        owned._identity.return_value = (42, 124)
                stop_mock = mock.Mock(side_effect=stop)
                with mock.patch.object(cuda, '_streaming_lock'), self.assertRaises((ValueError, RuntimeError)):
                    cuda.coordinate_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                                     self.observer, self.source, stop_trace=stop_mock)
                owned._identity.return_value = OWNER
                if failure == 'hold':
                    stop_mock.assert_not_called()
                else:
                    stop_mock.assert_called_once()
                self.assertTrue(self.pipe.closed)
                self.assertNotIn('trace-stop-completed', [event[0] for event in self.journal.events])
                self.assertEqual('streaming-failed', self.journal.events[-1][0])

    def test_trace_stop_overrun_fails_closed(self):
        self.source.return_value = Source()
        def stop(deadline):
            clock = mock.patch.object(cuda.time, 'monotonic', return_value=deadline + 1)
            clock.start()
            self.addCleanup(clock.stop)
        with (mock.patch.object(cuda, '_streaming_lock'),
              self.assertRaisesRegex(supervisor.WorkerTimeout, 'exceeded completion hold budget')):
            cuda.coordinate_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                             self.observer, self.source, stop_trace=stop)
        self.assertTrue(self.pipe.closed)
        self.assertEqual('streaming-failed', self.journal.events[-1][0])

    def test_trace_stop_evidence_failure_fails_closed(self):
        self.source.return_value = Source()
        write = self.journal.write
        def fail_completed(kind, payload=None):
            if kind == 'trace-stop-completed':
                raise OSError('trace evidence failed')
            write(kind, payload)
        self.journal.write = fail_completed
        with (mock.patch.object(cuda, '_streaming_lock'),
              self.assertRaisesRegex(OSError, 'trace evidence failed')):
            cuda.coordinate_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                             self.observer, self.source, stop_trace=lambda _: {})
        self.assertTrue(self.pipe.closed)
        self.assertEqual('streaming-failed', self.journal.events[-1][0])

    def test_wrong_identity_or_independent_observation_fails_before_collection(self):
        for mutation in ('owner', 'adapter', 'selected', 'node', 'independent', 'invalid-observation'):
            with self.subTest(mutation=mutation):
                identity = copy.deepcopy(IDENTITY)
                observation = copy.deepcopy(OBSERVATION)
                if mutation == 'owner': identity['Owner']['CreationTicks'] += 1
                if mutation == 'adapter': identity['Adapter']['Pci'] = '00000000:02:00.0'
                if mutation == 'selected': identity['Selected']['Luid'] += 1
                if mutation == 'node': identity['Selected']['NodeMask'] = True
                if mutation == 'independent': observation['identity']['pci'] = '00000000:02:00.0'
                if mutation == 'invalid-observation': observation['identity']['physical'] = True
                self.pipe = Pipe(frame(1, 'identity-ready', identity))
                self.observer.return_value = observation
                with mock.patch.object(cuda, '_streaming_lock'), self.assertRaises(ValueError):
                    self.run_protocol()
                self.assertEqual([], self.pipe.sent)
                self.assertTrue(self.pipe.closed)
                self.source.assert_not_called()
                self.assertEqual('streaming-failed', self.journal.events[-1][0])
                self.journal.events.clear()

    def test_recheck_failures_and_protocol_errors_do_not_release(self):
        for failure in ('prepared', 'adapter-change', 'peer', 'owner', 'frame', 'baseline', 'deadline'):
            with self.subTest(failure=failure):
                self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY))
                self.journal = Journal()
                self.observer = mock.Mock(return_value=copy.deepcopy(OBSERVATION))
                collector = mock.Mock()
                collector.start.return_value = snapshot()
                if failure == 'prepared':
                    changed = copy.deepcopy(IDENTITY); changed['Selected']['NodeMask'] = 2
                    self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', changed))
                elif failure == 'adapter-change':
                    changed = copy.deepcopy(OBSERVATION); changed['identity']['pci'] = '00000000:02:00.0'
                    self.observer.side_effect = [copy.deepcopy(OBSERVATION), changed]
                elif failure == 'peer': self.pipe.peer_pid = lambda: 99
                elif failure == 'owner': owned._identity.side_effect = [OWNER, (42, 124)]
                elif failure == 'frame': self.pipe = Pipe(frame(2, 'identity-ready', IDENTITY))
                elif failure == 'baseline': collector.start.return_value = snapshot(1)
                elif failure == 'deadline': self.deadline = time.monotonic() - 1
                with (mock.patch.object(cuda, '_streaming_lock'),
                      mock.patch.object(streaming, 'StreamingCollector', return_value=collector),
                      self.assertRaises((ValueError, supervisor.WorkerTimeout))):
                    self.run_protocol()
                owned._identity.side_effect = None
                self.deadline = time.monotonic() + 8
                self.assertNotIn('release-once', [item['Kind'] for item in self.pipe.sent])
                self.assertTrue(self.pipe.closed)
                if collector.start.called:
                    collector.close.assert_called_once()
                self.assertEqual('streaming-failed', self.journal.events[-1][0])

    def test_bad_completion_and_cleanup_failure_are_preserved(self):
        bad = completion(); bad['Values'][0] = True
        self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                         + frame(3, 'completed', bad))
        collector = mock.Mock()
        collector.start.return_value = snapshot()
        collector.close.side_effect = OSError('synthetic cleanup failure')
        with (mock.patch.object(cuda, '_streaming_lock'),
              mock.patch.object(streaming, 'StreamingCollector', return_value=collector),
              self.assertRaises(BaseExceptionGroup) as raised):
            self.run_protocol()
        self.assertEqual([ValueError, OSError], [type(error) for error in raised.exception.exceptions])
        self.assertEqual(['baseline-ready', 'release-once'], [item['Kind'] for item in self.pipe.sent])
        self.assertTrue(self.pipe.closed)
        self.assertEqual('streaming-failed', self.journal.events[-1][0])

    def test_locked_rejection_never_enters_streaming_path_or_sends_release(self):
        self.pipe = Pipe(frame(1, 'locked-rejected', {'Pid': 42, 'CreationTicks': 123}))
        with (mock.patch.object(cuda, 'coordinate_streaming_locked') as coordinate,
              mock.patch.object(streaming, 'StreamingCollector') as collector):
            cuda.observe_locked(self.pipe, 9, self.deadline, RUN, self.journal)
        coordinate.assert_not_called()
        collector.assert_not_called()
        self.assertEqual([], self.pipe.sent)
        self.assertEqual('lock-observed-no-gpu-authorization', self.journal.events[-1][0])

    def test_framing_failures_never_observe_or_release(self):
        frames = (struct.pack('<i', 0), struct.pack('<i', bootstrap.MAX_FRAME + 1),
                  frame(1, 'identity-ready', IDENTITY, 'wrong-run'),
                  frame(1, 'prepared', IDENTITY), b'\x08\x00\x00\x00bad')
        for data in frames:
            with self.subTest(data=data[:16]):
                self.pipe = Pipe(data)
                self.journal = Journal()
                with mock.patch.object(cuda, '_streaming_lock'), self.assertRaises((ValueError, EOFError)):
                    self.run_protocol()
                self.observer.assert_not_called()
                self.source.assert_not_called()
                self.assertTrue(self.pipe.closed)
                self.assertEqual([], self.pipe.sent)

    def test_failed_collection_or_ack_never_retries(self):
        for failure in ('baseline', 'collection-check', 'final', 'close'):
            with self.subTest(failure=failure):
                self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                                 + frame(3, 'completed', completion()))
                self.journal = Journal()
                collector = mock.Mock()
                collector.start.return_value = snapshot()
                collector.finish.return_value = snapshot(3)
                if failure == 'baseline': collector.start.side_effect = OSError('sample failed')
                elif failure == 'collection-check': collector.check.side_effect = OSError('collector stopped')
                elif failure == 'final': collector.finish.return_value = snapshot()
                else: collector.close.side_effect = OSError('close failed')
                with (mock.patch.object(cuda, '_streaming_lock'),
                      mock.patch.object(streaming, 'StreamingCollector', return_value=collector) as factory,
                      self.assertRaises((ValueError, OSError))):
                    self.run_protocol()
                factory.assert_called_once()
                collector.start.assert_called_once()
                collector.close.assert_called_once()
                self.assertTrue(self.pipe.closed)
                self.assertNotIn('collection-complete', [item['Kind'] for item in self.pipe.sent])
                if failure in ('baseline', 'collection-check'):
                    self.assertEqual([], self.pipe.sent)
                self.assertEqual('streaming-failed', self.journal.events[-1][0])

    def test_missing_or_wrong_hold_does_not_complete(self):
        for hold in (b'', frame(4, 'completion-hold-ready', {'Pid': 43, 'CreationTicks': 123}),
                     frame(5, 'completion-hold-ready', IDENTITY['Owner'])):
            with self.subTest(hold=hold):
                self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                                 + frame(3, 'completed', completion()) + hold)
                self.journal = Journal()
                collector = mock.Mock()
                collector.start.return_value = snapshot()
                collector.finish.return_value = snapshot(3)
                with (mock.patch.object(cuda, '_streaming_lock'),
                      mock.patch.object(streaming, 'StreamingCollector', return_value=collector),
                      self.assertRaises((ValueError, EOFError))):
                    self.run_protocol()
                self.assertTrue(self.pipe.closed)
                self.assertNotIn('streaming-protocol-complete-inconclusive-no-cleanup-proof',
                                 [kind for kind, _ in self.journal.events])
                collector.close.assert_called_once()

    def test_streaming_wrapper_is_locked_before_evidence_or_process(self):
        with (mock.patch.object(bootstrap, 'Journal') as journal,
              mock.patch.object(supervisor, 'run_cpu_worker') as worker,
              self.assertRaisesRegex(RuntimeError, 'unconditionally locked')):
            cuda.run_streaming('not-used')
        journal.assert_not_called()
        worker.assert_not_called()

    def test_outcome_requires_correlated_inconclusive_readback(self):
        valid = {'kind': 'HOST_OUTCOME_SNAPSHOT', 'runId': RUN, 'authorization': 'NOT_AUTHORIZED',
                 'assessment': 'INCONCLUSIVE', 'outcome': 'RETURNED', 'errorType': None,
                 'values': [3 * index + 7 for index in range(32)]}
        cuda._validate_streaming_outcome(valid, RUN)
        for field, bad in (('runId', 'wrong'), ('authorization', 'AUTHORIZED'),
                           ('assessment', 'PASS'), ('outcome', 'THREW'),
                           ('errorType', 'Error'), ('values', [True] * 32)):
            with self.subTest(field=field):
                outcome = dict(valid, **{field: bad})
                with self.assertRaises(ValueError):
                    cuda._validate_streaming_outcome(outcome, RUN)

    def test_final_snapshot_uses_session_limit_and_requires_continuity(self):
        baseline = snapshot()
        for limit in (cuda.STREAMING_COORDINATION_TIMEOUT, cuda.SOLVER_COORDINATION_TIMEOUT):
            with self.subTest(limit=limit):
                final = snapshot(3)
                final['LastTimestamp'] = final['FirstTimestamp'] + limit * final['TimestampFrequency']
                cuda._validate_final(final, baseline, IDENTITY, limit)
                for field, value in (('LastTimestamp', final['LastTimestamp'] + 1),
                                     ('LastTimestamp', baseline['LastTimestamp']),
                                     ('FirstTimestamp', final['FirstTimestamp'] + 1),
                                     ('TimestampFrequency', 2_000_000_000),
                                     ('ValidSamples', baseline['ValidSamples']),
                                     ('Identity', dict(IDENTITY, Owner={'Pid': 43, 'CreationTicks': 123})),
                                     ('ObservedUtc', (datetime.now(timezone.utc) - timedelta(seconds=11)).isoformat())):
                    with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                        cuda._validate_final(dict(final, **{field: value}), baseline, IDENTITY, limit)
        for samples in (2, 21):
            cuda._validate_baseline(snapshot(samples), IDENTITY)
        for samples in (1, 22):
            with self.subTest(samples=samples), self.assertRaisesRegex(ValueError, 'interval'):
                cuda._validate_baseline(snapshot(samples), IDENTITY)

    def test_solver_completion_accepts_only_canonical_count_and_bounded_dispatch(self):
        valid = solver_completion()
        cuda._validate_solver_completion(valid, IDENTITY)
        for field, bad in (('Count', cuda.EXPECTED_NINETEEN_COUNT - 1), ('BoardSize', 18),
                           ('SolutionMode', 'Unique'), ('GpuTaskCount', 99), ('BatchCount', 5),
                           ('DispatchEndTimestamp', 1_000_000_000), ('ElapsedSeconds', float('nan'))):
            with self.subTest(field=field):
                invalid = dict(valid, **{field: bad})
                with self.assertRaises(ValueError):
                    cuda._validate_solver_completion(invalid, IDENTITY)

    def test_solver_outcome_must_match_supervisor_completion_frame(self):
        completion = solver_completion()
        outcome = {'kind': 'SOLVER_OUTCOME_SNAPSHOT', 'runId': RUN, 'assessment': 'INCONCLUSIVE',
                   'authorization': 'NOT_AUTHORIZED', 'outcome': 'RETURNED', 'errorType': None,
                   'completion': copy.deepcopy(completion)}
        cuda._validate_solver_outcome(outcome, RUN, completion)
        changed = copy.deepcopy(completion)
        changed['Identity']['Selected']['Luid'] += 1
        with self.assertRaisesRegex(ValueError, 'differs from the supervisor-validated completion'):
            cuda._validate_solver_outcome(dict(outcome, completion=changed), RUN, completion)
        with self.assertRaisesRegex(ValueError, 'differs from the supervisor-validated completion'):
            cuda._validate_solver_outcome(outcome, RUN)

    def test_solver_protocol_correlates_identity_count_and_job_hold(self):
        count = solver_completion()
        self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                         + frame(3, 'solver-completed', count)
                         + frame(4, 'completion-hold-ready', IDENTITY['Owner']))
        self.journal = Journal()
        collector = mock.Mock()
        collector.start.return_value = snapshot()
        collector.finish.return_value = snapshot(24)
        with (mock.patch.object(cuda, '_solver_lock'),
              mock.patch.object(streaming, 'StreamingCollector', return_value=collector)):
            cuda.coordinate_solver_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                                    self.observer, self.source)
        self.assertEqual(['baseline-ready', 'release-once', 'collection-complete'],
                         [message['Kind'] for message in self.pipe.sent])
        self.assertEqual(1, [message['Kind'] for message in self.pipe.sent].count('release-once'))
        collector.close.assert_called_once()
        kinds = [event[0] for event in self.journal.events]
        for earlier, later in [('receive:identity-ready', 'send:baseline-ready'),
                               ('receive:prepared', 'send:release-once'),
                               ('receive:solver-completed', 'solver-independent-adapter:completion'),
                               ('owner-binding:completion', 'send:collection-complete'),
                               ('receive:completion-hold-ready', 'owner-binding:hold')]:
            self.assertLess(kinds.index(earlier), kinds.index(later))
        self.assertEqual('solver-streaming-protocol-complete-inconclusive-no-cleanup-proof', kinds[-1])

    def test_solver_final_exceeding_limit_fails_before_ack(self):
        self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                         + frame(3, 'solver-completed', solver_completion()))
        collector = mock.Mock()
        collector.start.return_value = snapshot()
        collector.finish.return_value = snapshot(222)
        with (mock.patch.object(cuda, '_solver_lock'),
              mock.patch.object(streaming, 'StreamingCollector', return_value=collector),
              self.assertRaisesRegex(ValueError, 'interval')):
            cuda.coordinate_solver_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                                    self.observer, self.source)
        self.assertEqual(['baseline-ready', 'release-once'], [message['Kind'] for message in self.pipe.sent])
        collector.close.assert_called_once()
        self.assertTrue(self.pipe.closed)

    def test_solver_completion_count_mismatch_fails_closed_after_single_release(self):
        bad = solver_completion()
        bad['Count'] -= 1
        self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                         + frame(3, 'solver-completed', bad))
        self.journal = Journal()
        collector = mock.Mock()
        collector.start.return_value = snapshot()
        with (mock.patch.object(cuda, '_solver_lock'),
              mock.patch.object(streaming, 'StreamingCollector', return_value=collector),
              self.assertRaisesRegex(ValueError, 'canonical count mismatch')):
            cuda.coordinate_solver_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                                    self.observer, self.source)
        self.assertEqual(['baseline-ready', 'release-once'], [message['Kind'] for message in self.pipe.sent])
        self.assertEqual(1, [message['Kind'] for message in self.pipe.sent].count('release-once'))
        self.assertTrue(self.pipe.closed)
        collector.close.assert_called_once()
        self.assertEqual('solver-streaming-failed', self.journal.events[-1][0])

    def test_solver_identity_mismatch_fails_before_baseline_or_release(self):
        changed = copy.deepcopy(IDENTITY)
        changed['Selected']['Luid'] += 1
        self.pipe = Pipe(frame(1, 'identity-ready', changed))
        self.journal = Journal()
        with (mock.patch.object(cuda, '_solver_lock'),
              mock.patch.object(streaming, 'StreamingCollector') as collector,
              self.assertRaisesRegex(ValueError, 'worker identity differs')):
            cuda.coordinate_solver_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                                    self.observer, self.source)
        self.assertEqual([], self.pipe.sent)
        self.assertTrue(self.pipe.closed)
        collector.assert_not_called()
        self.source.assert_not_called()
        self.assertEqual('solver-streaming-failed', self.journal.events[-1][0])

    def test_solver_expired_deadline_fails_before_connect_or_collection(self):
        self.journal = Journal()
        with (mock.patch.object(cuda, '_solver_lock'),
              mock.patch.object(streaming, 'StreamingCollector') as collector,
              self.assertRaises(supervisor.WorkerTimeout)):
            cuda.coordinate_solver_streaming_locked(self.pipe, 9, time.monotonic() - 1,
                                                    RUN, self.journal, self.observer, self.source)
        self.assertTrue(self.pipe.closed)
        self.assertEqual([], self.pipe.sent)
        self.observer.assert_not_called()
        collector.assert_not_called()
        self.source.assert_not_called()
        self.assertEqual('solver-streaming-failed', self.journal.events[-1][0])

    def test_solver_final_adapter_mismatch_fails_before_collection_ack(self):
        self.pipe = Pipe(frame(1, 'identity-ready', IDENTITY) + frame(2, 'prepared', IDENTITY)
                         + frame(3, 'solver-completed', solver_completion()))
        self.journal = Journal()
        changed = copy.deepcopy(OBSERVATION)
        changed['identity']['pci'] = '00000000:02:00.0'
        self.observer.side_effect = [copy.deepcopy(OBSERVATION), copy.deepcopy(OBSERVATION), changed]
        collector = mock.Mock()
        collector.start.return_value = snapshot()
        with (mock.patch.object(cuda, '_solver_lock'),
              mock.patch.object(streaming, 'StreamingCollector', return_value=collector),
              self.assertRaisesRegex(ValueError, 'worker identity differs')):
            cuda.coordinate_solver_streaming_locked(self.pipe, 9, self.deadline, RUN, self.journal,
                                                    self.observer, self.source)
        self.assertEqual(['baseline-ready', 'release-once'], [message['Kind'] for message in self.pipe.sent])
        collector.finish.assert_not_called()
        collector.close.assert_called_once()
        self.assertTrue(self.pipe.closed)
        self.assertEqual('solver-streaming-failed', self.journal.events[-1][0])

    def test_solver_streaming_entry_is_unconditionally_locked(self):
        with (mock.patch.object(bootstrap, 'Journal') as journal,
              mock.patch.object(supervisor, 'run_cpu_worker') as worker,
              self.assertRaisesRegex(RuntimeError, 'unconditionally locked')):
            cuda.run_solver_streaming('not-used')
        journal.assert_not_called()
        worker.assert_not_called()


if __name__ == '__main__':
    unittest.main()
