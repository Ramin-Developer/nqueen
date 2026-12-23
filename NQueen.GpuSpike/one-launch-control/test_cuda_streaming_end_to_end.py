"""Windows pipe/job integration using only a separate synthetic test worker.

The production Python streaming lock is patched in this test process only; no
production executable or CUDA/metadata/PDH implementation is invoked.
"""
import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import shutil
import sys
import time
import unittest
from unittest import mock
import uuid

import cpu_process_supervisor as supervisor
import owned_cuda_bootstrap as cuda
import owned_pipe_bootstrap as bootstrap


WORKER = (bootstrap.ROOT / 'NQueen.GpuSpike' / 'one-launch-control' / 'CudaProtocolTestWorker'
          / 'bin' / 'Release' / 'net11.0' / 'CudaProtocolTestWorker.exe')
OBSERVATION = {'identity': {'uuid': bootstrap.UUID, 'luid': '0x00000000_0x0000007b',
                            'pci': '00000000:01:00.0', 'physical': 0},
               'source': 'SYNTHETIC_TEST_OBSERVER'}


class SyntheticSource:
    def __init__(self, identity):
        self.pid = identity['Owner']['Pid']
        self.reads = 0
        self.closed = False

    def read(self):
        self.reads += 1
        return [(f'pid_{self.pid}_luid_0x00000000_0x0000007b_phys_0_eng_0_engtype_Compute', 0, 0.1)]

    def close(self):
        self.closed = True


@unittest.skipUnless(sys.platform == 'win32', 'Windows named pipes and Job Objects required')
class StreamingEndToEndTests(unittest.TestCase):
    def setUp(self):
        self.assertTrue(WORKER.is_file(), 'Build CudaProtocolTestWorker in Release first')
        self.directory = bootstrap.ROOT / 'Results' / ('cuda-streaming-e2e-' + uuid.uuid4().hex)
        self.directory.mkdir(parents=True)
        self.addCleanup(shutil.rmtree, self.directory)
        self.retained = []
        self.sources = []
        self.observations = []

    def supervise(self, command, timeout, limit, *, observe_and_stop, environment):
        self.assertEqual([str(WORKER)], command)
        original = self.original_supervisor

        def capture(handle, deadline):
            kernel = supervisor._windows_api()
            kernel.GetCurrentProcess.restype = wintypes.HANDLE
            kernel.DuplicateHandle.argtypes = [wintypes.HANDLE, wintypes.HANDLE, wintypes.HANDLE,
                                               ctypes.POINTER(wintypes.HANDLE), wintypes.DWORD,
                                               wintypes.BOOL, wintypes.DWORD]
            kernel.DuplicateHandle.restype = wintypes.BOOL
            duplicate = wintypes.HANDLE()
            current = kernel.GetCurrentProcess()
            if not kernel.DuplicateHandle(current, handle, current, ctypes.byref(duplicate), 0, False, 2):
                raise ctypes.WinError(ctypes.get_last_error())
            self.retained.append((kernel, duplicate))
            self.addCleanup(kernel.CloseHandle, duplicate)
            observe_and_stop(handle, deadline)
            while not list(self.directory.glob('test-hold-entered-*')):
                self.assertLess(time.monotonic(), deadline, 'worker did not enter the completion hold')
                self.assertEqual(0x102, kernel.WaitForSingleObject(duplicate, 0))
                time.sleep(0.01)
            self.assertEqual(0x102, kernel.WaitForSingleObject(duplicate, 0))

        return original(command, timeout, limit, observe_and_stop=capture, environment=environment)

    def coordinate(self, mismatch):
        def observe(deadline):
            self.observations.append(deadline)
            identity = dict(OBSERVATION['identity'])
            if mismatch:
                identity['pci'] = '00000000:02:00.0'
            return {'identity': identity, 'source': OBSERVATION['source']}

        def source(identity):
            instance = SyntheticSource(identity)
            self.sources.append(instance)
            return instance

        return lambda pipe, handle, deadline, run_id, journal: cuda.coordinate_streaming_locked(
            pipe, handle, deadline, run_id, journal, observe, source)

    def run_test_worker(self, mismatch=False):
        self.original_supervisor = supervisor.run_cpu_worker
        with (mock.patch.object(cuda, 'EXECUTABLE', WORKER),
              mock.patch.object(cuda, '_streaming_lock'),
              mock.patch.object(cuda.adapter, 'observe', side_effect=AssertionError('native observer invoked')),
              mock.patch.object(cuda.streaming, 'NativePdhSource', side_effect=AssertionError('native PDH invoked')),
              mock.patch.object(supervisor, 'run_cpu_worker', side_effect=self.supervise)):
            return cuda._run(self.directory, self.coordinate(mismatch), cuda._validate_streaming_outcome)

    def records(self, name):
        return [json.loads(line) for line in (self.directory / name).read_text(encoding='utf-8').splitlines()]

    def assert_terminated(self):
        self.assertEqual(1, len(self.retained))
        kernel, handle = self.retained[0]
        self.assertEqual(0, kernel.WaitForSingleObject(handle, 0), 'job did not terminate worker')

    def test_real_protocol_success_then_job_terminates_held_worker(self):
        original_finish = cuda.streaming.StreamingCollector.finish

        def long_synthetic_snapshot(collector, deadline):
            final = original_finish(collector, deadline)
            final['LastTimestamp'] = final['FirstTimestamp'] + 11 * final['TimestampFrequency']
            return final

        with mock.patch.object(cuda.streaming.StreamingCollector, 'finish', long_synthetic_snapshot):
            run_id = self.run_test_worker()
        self.assert_terminated()
        self.assertEqual([self.directory / ('test-hold-entered-' + uuid.UUID(run_id).hex)],
                         list(self.directory.glob('test-hold-entered-*')))
        supervisor_events = self.records('supervisor.jsonl')
        worker_events = self.records('worker.jsonl')
        for events in (supervisor_events, worker_events):
            self.assertTrue(events)
            self.assertTrue(all(event['runId'] == run_id and event['authorization'] == 'NOT_AUTHORIZED'
                                for event in events))
            self.assertEqual(list(range(1, len(events) + 1)), [event['sequence'] for event in events])
        kinds = [event['kind'] for event in supervisor_events]
        expected = ['receive:identity-ready', 'send:baseline-ready', 'receive:prepared', 'send:release-once',
                    'receive:completed', 'send:collection-complete', 'receive:completion-hold-ready',
                    'owner-binding:hold', 'job-cleanup-observed']
        self.assertEqual(sorted(kinds.index(kind) for kind in expected), [kinds.index(kind) for kind in expected])
        final = next(event['payload'] for event in supervisor_events if event['kind'] == 'send:collection-complete')
        self.assertEqual(11 * final['TimestampFrequency'], final['LastTimestamp'] - final['FirstTimestamp'])
        identity = next(event['payload'] for event in supervisor_events if event['kind'] == 'receive:identity-ready')
        self.assertEqual(bootstrap.ADAPTER, identity['Adapter'])
        self.assertEqual(bootstrap.SELECTED, identity['Selected'])
        binding = next(event['payload'] for event in supervisor_events if event['kind'] == 'owner-binding:hold')
        self.assertEqual(identity['Owner'], {'Pid': binding['pid'], 'CreationTicks': binding['creationTicks']})
        self.assertEqual(binding['pid'], binding['pipePeerPid'])
        self.assertEqual(identity['Owner'], next(event['payload'] for event in supervisor_events
                                                 if event['kind'] == 'receive:completion-hold-ready'))
        self.assertIn('send:completion-hold-ready', [event['kind'] for event in worker_events])
        self.assertNotIn('completion-hold-failed', [event['kind'] for event in worker_events])
        outcome = json.loads((self.directory / 'outcome.json').read_text(encoding='utf-8'))
        self.assertEqual(run_id, outcome['runId'])
        self.assertEqual('INCONCLUSIVE', outcome['assessment'])
        self.assertEqual('NOT_AUTHORIZED', outcome['authorization'])
        self.assertEqual('RETURNED', outcome['outcome'])
        for field in ('adapterBefore', 'adapterPrepared', 'adapterAfter'):
            self.assertEqual(identity['Adapter'], outcome[field])
        for field in ('selectedBefore', 'selectedPrepared', 'selectedAfter'):
            self.assertEqual(identity['Selected'], outcome[field])
        expected_values = [3 * index + 7 for index in range(32)]
        completion = next(event['payload'] for event in supervisor_events if event['kind'] == 'receive:completed')
        self.assertEqual({'Identity': identity, 'Values': expected_values}, completion)
        self.assertEqual(expected_values, outcome['values'])
        self.assertEqual(expected_values, outcome['readbackValues'])
        self.assertEqual(32, outcome['readbackLength'])
        self.assertEqual(3, len(self.observations))
        self.assertEqual(1, len(self.sources))
        self.assertGreaterEqual(self.sources[0].reads, 3)
        self.assertTrue(self.sources[0].closed)

    def test_identity_mismatch_fails_before_baseline_or_release_and_cleans_job(self):
        with self.assertRaisesRegex(ValueError, 'worker identity differs'):
            self.run_test_worker(mismatch=True)
        self.assert_terminated()
        events = self.records('supervisor.jsonl')
        kinds = [event['kind'] for event in events]
        self.assertIn('receive:identity-ready', kinds)
        self.assertIn('streaming-failed', kinds)
        self.assertEqual('failed', kinds[-1])
        self.assertNotIn('send:baseline-ready', kinds)
        self.assertNotIn('send:release-once', kinds)
        self.assertNotIn('job-cleanup-observed', kinds)
        self.assertEqual([], list(self.directory.glob('test-hold-entered-*')))
        self.assertEqual([], self.sources)
        self.assertEqual(1, len(self.observations))
        self.assertEqual(1, len({event['runId'] for event in events}))
        self.assertTrue(all(event['authorization'] == 'NOT_AUTHORIZED' for event in events))


if __name__ == '__main__':
    unittest.main(verbosity=2)
