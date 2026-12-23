import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

import owned_cuda_bootstrap as cuda

SCRIPT = Path(__file__).with_name('New-DiagnosticEvidenceDirectory.ps1')
POWERSHELL = shutil.which('pwsh.exe')


@unittest.skipUnless(sys.platform == 'win32', 'Windows ACLs are required')
class EvidenceDirectoryTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(POWERSHELL, 'PowerShell 7 is required')
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)

    def run_script(self, path):
        return subprocess.run([POWERSHELL, '-NoProfile', '-NonInteractive', '-File', str(SCRIPT), '-Path', str(path)],
                              capture_output=True, text=True, timeout=30)

    def acl(self, path):
        command = ("$a=Get-Acl -LiteralPath $env:NQUEEN_TEST_PATH; "
                   "$r=@($a.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]) | "
                   "ForEach-Object { @{ sid=$_.IdentityReference.Value; inherited=$_.IsInherited; "
                   "rights=[int]$_.FileSystemRights; type=$_.AccessControlType.ToString() } }); "
                   "@{ protected=$a.AreAccessRulesProtected; owner=$a.GetOwner([Security.Principal.SecurityIdentifier]).Value; "
                   "current=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value; rules=$r } | ConvertTo-Json -Compress -Depth 4")
        result = subprocess.run([POWERSHELL, '-NoProfile', '-NonInteractive', '-Command', command],
                                env={**os.environ, 'NQUEEN_TEST_PATH': str(path)},
                                capture_output=True, text=True, timeout=30, check=True)
        return json.loads(result.stdout)

    def test_created_directory_and_file_have_expected_acl(self):
        target = self.root / 'evidence'
        result = self.run_script(target)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(os.path.samefile(target, result.stdout.strip()))
        directory = self.acl(target)
        self.assertTrue(directory['protected'])
        self.assertEqual(directory['current'], directory['owner'])
        expected = {directory['current'], 'S-1-5-18'}
        self.assertEqual(expected, {rule['sid'] for rule in directory['rules']})
        self.assertTrue(all(not rule['inherited'] and rule['type'] == 'Allow' and
                            rule['rights'] & 0x1F01FF == 0x1F01FF for rule in directory['rules']))
        evidence = target / 'sample.jsonl'
        evidence.write_text('synthetic', encoding='utf-8')
        child = self.acl(evidence)
        self.assertEqual(expected, {rule['sid'] for rule in child['rules']})
        self.assertTrue(all(rule['inherited'] and rule['type'] == 'Allow' and
                            rule['rights'] & 0x1F01FF == 0x1F01FF for rule in child['rules']))

    def test_locked_worker_evidence_inherits_restricted_acl(self):
        target = self.root / 'locked-evidence'
        with (mock.patch.object(cuda.adapter, 'observe', side_effect=AssertionError('GPU metadata query')),
              mock.patch.object(cuda.streaming, 'NativePdhSource', side_effect=AssertionError('native PDH query'))):
            run_id = cuda.run_protected(target)
        directory = self.acl(target)
        expected = {directory['current'], 'S-1-5-18'}
        for name in ('supervisor.jsonl', 'worker.jsonl', 'outcome.json'):
            with self.subTest(name=name):
                file = target / name
                self.assertIn(run_id, file.read_text(encoding='utf-8'))
                rules = self.acl(file)['rules']
                self.assertEqual(expected, {rule['sid'] for rule in rules})
                self.assertTrue(all(rule['inherited'] and rule['type'] == 'Allow' for rule in rules))

    def test_streaming_lock_rejects_before_preflight_or_worker(self):
        target = self.root / 'streaming-evidence'
        with (mock.patch.object(cuda, '_create_protected_directory') as preflight,
              mock.patch.object(cuda, 'run_streaming') as worker):
            with self.assertRaisesRegex(RuntimeError, 'unconditionally locked'):
                cuda.run_protected_streaming(target)
            preflight.assert_not_called()
            worker.assert_not_called()
        self.assertFalse(target.exists())

    def test_protected_streaming_passes_created_directory_to_worker(self):
        target = self.root / 'streaming-evidence'
        def worker(directory):
            self.assertTrue(os.path.samefile(target, directory))
            self.assertTrue(self.acl(directory)['protected'])
            return 'synthetic-result'
        with (mock.patch.object(cuda, '_streaming_lock'),
              mock.patch.object(cuda, 'run_streaming', side_effect=worker) as run_streaming):
            self.assertEqual('synthetic-result', cuda.run_protected_streaming(target))
            run_streaming.assert_called_once_with(target)

    def test_protected_streaming_reaches_only_locked_worker(self):
        target = self.root / 'streaming-evidence'
        with (mock.patch.object(cuda, '_streaming_lock'),
              mock.patch.object(cuda.adapter, 'observe', side_effect=AssertionError('GPU metadata query')) as observe,
              mock.patch.object(cuda.streaming, 'NativePdhSource', side_effect=AssertionError('native PDH query')) as source,
              self.assertRaisesRegex(ValueError, 'unexpected protocol')):
            cuda.run_protected_streaming(target)
        observe.assert_not_called()
        source.assert_not_called()
        directory = self.acl(target)
        expected = {directory['current'], 'S-1-5-18'}
        for name in ('supervisor.jsonl', 'worker.jsonl', 'outcome.json'):
            with self.subTest(name=name):
                rules = self.acl(target / name)['rules']
                self.assertEqual(expected, {rule['sid'] for rule in rules})
                self.assertTrue(all(rule['inherited'] and rule['type'] == 'Allow' for rule in rules))
        events = [json.loads(line) for line in (target / 'supervisor.jsonl').read_text(encoding='utf-8').splitlines()]
        self.assertEqual('failed', events[-1]['kind'])
        self.assertNotIn('send:release-once', [event['kind'] for event in events])

    def test_streaming_preflight_failures_prevent_worker(self):
        target = self.root / 'existing'
        target.mkdir()
        other = self.root / 'other'
        other.mkdir()
        results = (mock.Mock(returncode=1, stdout=b'', stderr=b'failure'),
                   mock.Mock(returncode=0, stdout=b'', stderr=b'warning'),
                   mock.Mock(returncode=0, stdout=str(other).encode('utf-8'), stderr=b''),
                   mock.Mock(returncode=0, stdout=b'', stderr=b''),
                   cuda.supervisor.WorkerTimeout('helper timed out'))
        for result in results:
            with (self.subTest(result=result), mock.patch.object(cuda, '_streaming_lock'),
                  mock.patch.object(cuda, 'run_streaming') as worker,
                  mock.patch.object(cuda.supervisor, 'run_cpu_worker') as helper):
                if isinstance(result, Exception):
                    helper.side_effect = result
                else:
                    helper.return_value = result
                with self.assertRaises((ValueError, RuntimeError)):
                    cuda.run_protected_streaming(target)
                worker.assert_not_called()
        with (mock.patch.object(cuda, '_streaming_lock'),
              mock.patch.object(cuda.shutil, 'which', return_value=None),
              mock.patch.object(cuda, 'run_streaming') as worker):
            with self.assertRaisesRegex(FileNotFoundError, 'PowerShell'):
                cuda.run_protected_streaming(self.root / 'new')
            worker.assert_not_called()
        with (mock.patch.object(cuda, '_streaming_lock'), mock.patch.object(cuda, 'run_streaming') as worker):
            with self.assertRaisesRegex(RuntimeError, 'preflight failed'):
                cuda.run_protected_streaming(target)
            worker.assert_not_called()

    def test_existing_directory_is_never_modified(self):
        target = self.root / 'existing'
        target.mkdir()
        sentinel = target / 'keep.txt'
        sentinel.write_text('prior evidence', encoding='utf-8')
        before = self.acl(target)
        result = self.run_script(target)
        self.assertNotEqual(0, result.returncode)
        self.assertEqual(before, self.acl(target))
        self.assertEqual('prior evidence', sentinel.read_text(encoding='utf-8'))

    def test_missing_parent_and_relative_path_fail(self):
        for path in (self.root / 'missing' / 'evidence', Path('relative-evidence')):
            with self.subTest(path=path):
                result = self.run_script(path)
                self.assertNotEqual(0, result.returncode)
                self.assertFalse((self.root / 'missing').exists())

    def test_integrated_preflight_refuses_existing_directory_before_worker(self):
        target = self.root / 'existing'
        target.mkdir()
        sentinel = target / 'keep.txt'
        sentinel.write_text('prior evidence', encoding='utf-8')
        before = self.acl(target)
        with mock.patch.object(cuda, 'run') as worker:
            with self.assertRaisesRegex(RuntimeError, 'preflight failed'):
                cuda.run_protected(target)
            worker.assert_not_called()
        self.assertEqual(before, self.acl(target))
        self.assertEqual('prior evidence', sentinel.read_text(encoding='utf-8'))

    def test_integrated_preflight_rejects_bad_helper_result_before_worker(self):
        target = self.root / 'target'
        target.mkdir()
        other = self.root / 'other'
        other.mkdir()
        results = ((1, b'', b'failure'), (0, b'', b'warning'),
                   (0, str(other).encode('utf-8') + b'\n', b''), (0, b'', b''))
        for code, output, error in results:
            with self.subTest(code=code, output=output, error=error):
                result = mock.Mock(returncode=code, stdout=output, stderr=error)
                with (mock.patch.object(cuda.supervisor, 'run_cpu_worker', return_value=result),
                      mock.patch.object(cuda, 'run') as worker):
                    with self.assertRaises((ValueError, RuntimeError)):
                        cuda.run_protected(target)
                    worker.assert_not_called()

    def test_integrated_preflight_rejects_relative_path_before_worker(self):
        with (mock.patch.object(cuda.supervisor, 'run_cpu_worker') as helper,
              mock.patch.object(cuda, 'run') as worker):
            with self.assertRaisesRegex(ValueError, 'absolute'):
                cuda.run_protected('relative-evidence')
            helper.assert_not_called()
            worker.assert_not_called()

    def test_integrated_preflight_missing_powershell_prevents_worker(self):
        with (mock.patch.object(cuda.shutil, 'which', return_value=None),
              mock.patch.object(cuda.supervisor, 'run_cpu_worker') as helper,
              mock.patch.object(cuda, 'run') as worker):
            with self.assertRaisesRegex(FileNotFoundError, 'PowerShell'):
                cuda.run_protected(self.root / 'target')
            helper.assert_not_called()
            worker.assert_not_called()

    def test_integrated_preflight_timeout_prevents_worker(self):
        with (mock.patch.object(cuda.supervisor, 'run_cpu_worker',
                                side_effect=cuda.supervisor.WorkerTimeout('helper timed out')),
              mock.patch.object(cuda, 'run') as worker):
            with self.assertRaisesRegex(cuda.supervisor.WorkerTimeout, 'helper timed out'):
                cuda.run_protected(self.root / 'target')
            worker.assert_not_called()

    def test_integrated_preflight_missing_parent_prevents_worker(self):
        with mock.patch.object(cuda, 'run') as worker:
            with self.assertRaisesRegex(RuntimeError, 'preflight failed'):
                cuda.run_protected(self.root / 'missing' / 'evidence')
            worker.assert_not_called()
        self.assertFalse((self.root / 'missing').exists())


if __name__ == '__main__':
    unittest.main(verbosity=2)
