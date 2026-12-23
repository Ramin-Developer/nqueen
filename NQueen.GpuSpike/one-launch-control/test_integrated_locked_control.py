import copy
import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import sys
import time
import unittest
from unittest import mock
import uuid

import adapter_observation as adapter
import cpu_process_supervisor as supervisor
import integrated_locked_control as control
import owned_locked_diagnostic_telemetry as locked
import owned_telemetry_cpu as owned
import test_owned_telemetry_cpu as fixtures

IDENTITY = {'uuid': 'GPU-00112233-4455-6677-8899-aabbccddeeff',
            'luid': '0x00000000_0x00001234', 'pci': '00000000:01:00.0', 'physical': 0}


def observation():
    return {'identity': adapter.validate(IDENTITY), 'startedUtc': 'before', 'receivedUtc': 'after'}


def telemetry():
    return {'adapter': IDENTITY.copy(), 'status': 'CPU_ONLY_NO_GPU_AUTHORIZATION',
            'diagnosticObservation': {'state': 'LOCKED_NO_GPU_AUTHORIZATION'}}


class EvidenceCase(unittest.TestCase):
    def setUp(self):
        # Scratch artifacts are repository-local, never system temporary files.
        self.path = Path(__file__).resolve().parents[2] / 'Results' / ('locked-test-' + uuid.uuid4().hex + '.json')
        self.patch = mock.patch.object(control, 'EVIDENCE', self.path)
        self.patch.start()
        self.addCleanup(self.patch.stop)
        self.addCleanup(self.path.unlink, missing_ok=True)

    def evidence(self):
        return json.loads(self.path.read_text(encoding='utf-8'))


class AdapterProviderTests(unittest.TestCase):
    def test_strict_identity_and_normalization(self):
        self.assertEqual(adapter.validate(IDENTITY), adapter.validate({
            **IDENTITY, 'uuid': IDENTITY['uuid'][4:].upper(), 'pci': '00000000:01:00.0'}))
        invalid = [None, [], {**IDENTITY, 'extra': 1},
                   *({**IDENTITY, key: value} for key, value in [
                       ('uuid', '0' * 32), ('uuid', '00112233445566778899aabbccddeeff'),
                       ('uuid', None), ('luid', '0x00000000_0x00000000'),
                       ('luid', '1234'), ('pci', 'unknown'), ('physical', False), ('physical', 1)])]
        for document in invalid:
            with self.subTest(document=document), self.assertRaises((ValueError, TypeError)):
                adapter.validate(document)

    def test_fixed_supervised_command_and_strict_output(self):
        result = supervisor.WorkerResult(0, json.dumps(IDENTITY).encode(), b'')
        with (mock.patch.object(adapter.shutil, 'which', return_value='fixed-pwsh.exe'),
              mock.patch.object(supervisor, 'run_cpu_worker', return_value=result) as worker):
            observed = adapter.observe(time.monotonic() + 10)
        self.assertEqual(adapter.validate(IDENTITY), observed['identity'])
        command, timeout, limit = worker.call_args.args
        self.assertEqual(['fixed-pwsh.exe', '-NoProfile', '-NonInteractive', '-File', str(adapter.SCRIPT)], command)
        self.assertLessEqual(timeout, 8)
        self.assertEqual(16 * 1024, limit)

    def test_errors_are_explicit_and_never_retried(self):
        for result in [supervisor.WorkerResult(1, b'', b'nvidia failure'),
                       supervisor.WorkerResult(0, b'{}', b'warning'),
                       supervisor.WorkerResult(0, b'{"uuid":1,"uuid":2}', b''),
                       supervisor.WorkerResult(0, b'NaN', b''),
                       supervisor.WorkerResult(0, b'\xff', b''),
                       supervisor.WorkerResult(0, b'[]', b'')]:
            with (self.subTest(result=result),
                  mock.patch.object(adapter.shutil, 'which', return_value='fixed-pwsh.exe'),
                  mock.patch.object(supervisor, 'run_cpu_worker', return_value=result) as worker,
                  self.assertRaises(ValueError)):
                adapter.observe(time.monotonic() + 10)
            worker.assert_called_once()

    def test_missing_dependency_and_deadline_prevent_launch(self):
        with (mock.patch.object(adapter.shutil, 'which', return_value=None),
              mock.patch.object(supervisor, 'run_cpu_worker') as worker,
              self.assertRaises(FileNotFoundError)):
            adapter.observe(time.monotonic() + 10)
        worker.assert_not_called()
        with (mock.patch.object(adapter.shutil, 'which', return_value='fixed-pwsh.exe'),
              mock.patch.object(supervisor, 'run_cpu_worker') as worker,
              self.assertRaises(supervisor.WorkerTimeout)):
            adapter.observe(time.monotonic() - 1)
        worker.assert_not_called()

    def test_timeout_and_overflow_propagate_once(self):
        for error in [supervisor.WorkerTimeout('adapter timeout'),
                      supervisor.OutputLimitExceeded('adapter overflow')]:
            with (mock.patch.object(adapter.shutil, 'which', return_value='fixed-pwsh.exe'),
                  mock.patch.object(supervisor, 'run_cpu_worker', side_effect=error) as worker,
                  self.assertRaises(type(error))):
                adapter.observe(time.monotonic() + 10)
            worker.assert_called_once()

    @unittest.skipUnless(sys.platform == 'win32', 'Windows supervised PowerShell required')
    def test_real_metadata_script_rejects_arguments_before_native_query(self):
        executable = adapter.shutil.which('pwsh.exe')
        self.assertIsNotNone(executable)
        result = supervisor.run_cpu_worker(
            [executable, '-NoProfile', '-NonInteractive', '-File', str(adapter.SCRIPT), '--gpu'],
            8, adapter.OUTPUT_LIMIT)
        self.assertNotEqual(0, result.returncode)
        self.assertEqual(b'', result.stdout)
        self.assertIn(b'Adapter observation takes no arguments.', result.stderr)


class CoordinationTests(EvidenceCase):
    def test_complete_ordered_observation_is_not_authorization(self):
        calls = []
        def observe(deadline):
            self.assertTrue(self.path.is_file())
            calls.append('adapter')
            return observation()
        def collect():
            calls.append('telemetry')
            return telemetry()
        with (mock.patch.object(adapter, 'observe', side_effect=observe),
              mock.patch.object(locked, 'run', side_effect=collect)):
            report = control.run()
        self.assertEqual(['adapter', 'telemetry', 'adapter'], calls)
        self.assertEqual('OBSERVATION_COMPLETE_LOCKED_NO_GPU_AUTHORIZATION', report['state'])
        self.assertFalse(report['gpuWorkAuthorized'])
        self.assertFalse(report['cudaInitialized'])
        self.assertEqual(report, self.evidence())
        self.assertEqual(8, len(report['events']))

    def test_failure_retains_phase_partial_evidence_and_stops(self):
        for stage in ['before', 'telemetry', 'after', 'mismatch', 'state']:
            with self.subTest(stage=stage):
                self.path.unlink(missing_ok=True)
                final = observation()
                if stage == 'mismatch':
                    final['identity']['pci'] = '00000000:02:00.0'
                report = telemetry()
                if stage == 'state':
                    report['diagnosticObservation']['state'] = 'CUDA_SUCCESS'
                values = [ValueError('before failure') if stage == 'before' else observation(),
                          ValueError('after failure') if stage == 'after' else final]
                with (mock.patch.object(adapter, 'observe', side_effect=values) as observe,
                      mock.patch.object(locked, 'run', side_effect=ValueError('collector failure') if stage == 'telemetry' else None,
                                        return_value=report) as collect,
                      self.assertRaises(ValueError)):
                    control.run()
                evidence = self.evidence()
                self.assertEqual('FAILED_INCONCLUSIVE_NO_GPU_AUTHORIZATION', evidence['state'])
                self.assertFalse(evidence['gpuWorkAuthorized'])
                self.assertIsNotNone(evidence['error'])
                if stage == 'before':
                    collect.assert_not_called()
                if stage in ('before', 'telemetry'):
                    self.assertEqual(1, observe.call_count)
                else:
                    self.assertIsNotNone(evidence['telemetry'])
                    if stage == 'after':
                        self.assertIsNone(evidence['adapterAfter'])
                    else:
                        self.assertIsNotNone(evidence['adapterAfter'])

    def test_existing_evidence_prevents_all_observation(self):
        self.path.write_bytes(b'prior evidence')
        with (mock.patch.object(adapter, 'observe') as observe,
              mock.patch.object(locked, 'run') as collect,
              self.assertRaises(FileExistsError)):
            control.run()
        observe.assert_not_called()
        collect.assert_not_called()
        self.assertEqual(b'prior evidence', self.path.read_bytes())

    def test_timeout_and_interrupt_record_failure(self):
        for error in [supervisor.WorkerTimeout('deadline'), KeyboardInterrupt()]:
            self.path.unlink(missing_ok=True)
            with (mock.patch.object(adapter, 'observe', side_effect=error),
                  self.assertRaises(type(error))):
                control.run()
            self.assertEqual('FAILED_INCONCLUSIVE_NO_GPU_AUTHORIZATION', self.evidence()['state'])

    def test_evidence_write_failure_prevents_child(self):
        with (mock.patch.object(control, '_persist', side_effect=OSError('disk full')),
              mock.patch.object(adapter, 'observe') as observe,
              self.assertRaises(ExceptionGroup) as raised):
            control.run()
        observe.assert_not_called()
        self.assertEqual(2, len(raised.exception.exceptions))

    def test_invalid_cli_rejects_before_reservation(self):
        with mock.patch.object(sys, 'argv', ['control', '--cuda']), self.assertRaises(ValueError):
            control.main()
        self.assertFalse(self.path.exists())


@unittest.skipUnless(sys.platform == 'win32', 'Windows retained process handles required')
class RealLockedIntegrationTests(EvidenceCase):
    def test_real_locked_owner_metadata_provider_collector_and_evidence(self):
        original = supervisor.run_cpu_worker
        retained = []
        commands = []
        def worker(command, timeout, limit, **kwargs):
            commands.append(command)
            if kwargs:
                def observe(handle, deadline):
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
                    retained.append((kernel, duplicate))
                    self.addCleanup(kernel.CloseHandle, duplicate)
                    kwargs['observe_and_stop'](handle, deadline)
                return original(command, timeout, limit, observe_and_stop=observe)
            if command[-1] == str(adapter.SCRIPT):
                return supervisor.WorkerResult(0, json.dumps(IDENTITY).encode(), b'')
            self.assertEqual(str(owned.COLLECTOR), command[-3])
            document = copy.deepcopy(fixtures.fixtures.document())
            document['identity'] = IDENTITY.copy()
            for sample in document['samples']:
                sample['owned'] = []
            return supervisor.WorkerResult(0, json.dumps(document).encode(), b'')

        with (mock.patch.object(supervisor, 'run_cpu_worker', side_effect=worker),
              mock.patch.object(owned, 'datetime') as clock):
            clock.now.return_value = fixtures.NOW
            report = control.run()
        self.assertEqual(4, len(commands))
        self.assertEqual([str(locked.EXECUTABLE)], commands[1])
        self.assertEqual('OBSERVATION_COMPLETE_LOCKED_NO_GPU_AUTHORIZATION', report['state'])
        self.assertTrue(report['telemetry']['diagnosticObservation']['lockedReadyEventObserved'])
        self.assertEqual(0, retained[0][0].WaitForSingleObject(retained[0][1], 0))
        self.assertEqual(report, self.evidence())


if __name__ == '__main__':
    unittest.main(verbosity=2)
