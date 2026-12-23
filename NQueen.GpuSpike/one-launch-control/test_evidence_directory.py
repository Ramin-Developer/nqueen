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
        result = self.run_script(target)
        self.assertEqual(0, result.returncode, result.stderr)
        with (mock.patch.object(cuda.adapter, 'observe', side_effect=AssertionError('GPU metadata query')),
              mock.patch.object(cuda.streaming, 'NativePdhSource', side_effect=AssertionError('native PDH query'))):
            run_id = cuda.run(target)
        directory = self.acl(target)
        expected = {directory['current'], 'S-1-5-18'}
        for name in ('supervisor.jsonl', 'worker.jsonl', 'outcome.json'):
            with self.subTest(name=name):
                file = target / name
                self.assertIn(run_id, file.read_text(encoding='utf-8'))
                rules = self.acl(file)['rules']
                self.assertEqual(expected, {rule['sid'] for rule in rules})
                self.assertTrue(all(rule['inherited'] and rule['type'] == 'Allow' for rule in rules))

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


if __name__ == '__main__':
    unittest.main(verbosity=2)
