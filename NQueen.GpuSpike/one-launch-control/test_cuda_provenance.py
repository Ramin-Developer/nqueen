import json
from pathlib import Path
import tempfile
import unittest
from unittest import mock

import cuda_provenance as provenance


class InventoryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        for path in provenance.FIXED_FILES:
            self.write(path, str(path).encode())
        for name in provenance.REQUIRED_OUTPUTS:
            self.write(provenance.OUTPUT / name, name.encode())
        self.inventory = self.root / 'inventory.json'

    def write(self, path, data):
        path = self.root / path
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
        return path

    def test_capture_compare_and_no_overwrite(self):
        with mock.patch('subprocess.Popen', side_effect=AssertionError('unexpected process')):
            provenance.capture(self.inventory, self.root)
            document = json.loads(self.inventory.read_text(encoding='utf-8'))
            self.assertEqual('NOT_AUTHORIZED', document['authorization'])
            self.assertEqual('INCONCLUSIVE', document['assessment'])
            self.assertEqual(len(provenance.FIXED_FILES) + len(provenance.REQUIRED_OUTPUTS), len(document['files']))
            provenance.compare(self.inventory, self.root)
            original = self.inventory.read_bytes()
            with self.assertRaises(FileExistsError):
                provenance.capture(self.inventory, self.root)
            self.assertEqual(original, self.inventory.read_bytes())

    def test_changed_added_or_missing_input_fails_comparison(self):
        for scenario in ('changed', 'added', 'missing'):
            with self.subTest(scenario=scenario), tempfile.TemporaryDirectory() as temp:
                recorded = Path(temp) / 'inventory.json'
                provenance.capture(recorded, self.root)
                path = self.root / provenance.OUTPUT / provenance.REQUIRED_OUTPUTS[0]
                original = path.read_bytes()
                extra = self.root / provenance.OUTPUT / 'unexpected.dll'
                try:
                    if scenario == 'changed':
                        path.write_bytes(b'changed')
                    elif scenario == 'added':
                        extra.write_bytes(b'extra')
                    else:
                        path.unlink()
                    with self.assertRaises((ValueError, FileNotFoundError)):
                        provenance.compare(recorded, self.root)
                finally:
                    path.write_bytes(original)
                    extra.unlink(missing_ok=True)

    def test_missing_or_oversized_input_creates_no_inventory(self):
        path = self.root / provenance.FIXED_FILES[0]
        path.unlink()
        with self.assertRaises(ValueError):
            provenance.capture(self.inventory, self.root)
        self.assertFalse(self.inventory.exists())
        path.write_bytes(b'123')
        with mock.patch.object(provenance, 'MAX_FILE_SIZE', 2):
            with self.assertRaisesRegex(ValueError, 'exceeds'):
                provenance.capture(self.inventory, self.root)
        self.assertFalse(self.inventory.exists())

    def test_tampered_or_duplicate_json_is_rejected(self):
        provenance.capture(self.inventory, self.root)
        document = json.loads(self.inventory.read_text(encoding='utf-8'))
        document['authorization'] = 'AUTHORIZED'
        self.inventory.write_text(json.dumps(document), encoding='utf-8')
        with self.assertRaises(ValueError):
            provenance.compare(self.inventory, self.root)
        self.inventory.write_text('{"files": {}, "files": {}}', encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'duplicate'):
            provenance.compare(self.inventory, self.root)

    def test_same_size_script_change_is_detected(self):
        provenance.capture(self.inventory, self.root)
        path = self.root / provenance.FIXED_FILES[0]
        original = path.read_bytes()
        path.write_bytes(b'x' * len(original))
        with self.assertRaisesRegex(ValueError, 'differs'):
            provenance.compare(self.inventory, self.root)

    def test_output_inside_release_directory_is_rejected(self):
        destination = self.root / provenance.OUTPUT / 'inventory.json'
        with self.assertRaises(ValueError):
            provenance.capture(destination, self.root)
        self.assertFalse(destination.exists())


if __name__ == '__main__':
    unittest.main(verbosity=2)
