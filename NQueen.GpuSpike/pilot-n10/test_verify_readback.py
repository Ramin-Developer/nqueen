import os
import struct
import tempfile
from pathlib import Path
import unittest

from verify_readback import COUNT, DEPTH, HEADER, RECORD, verify


class ReadbackTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='nqueen-readback-')
        self.addCleanup(self.temp.cleanup)
        self.path = Path(self.temp.name)
        board = [1 << col for col in (0, 2, 5, 7, 9, 4)]
        cols = sum(board)
        down = sum(bit << row for row, bit in enumerate(board))
        up = sum(bit << (9 - row) for row, bit in enumerate(board))
        self.write('inputs.bin', HEADER.pack(10, DEPTH, COUNT) + b''.join(
            RECORD.pack(i, 1, 2, 3, 4, 5, cols, down, up, *board) for i in range(COUNT)))
        self.write('device-metadata.bin', struct.pack('<5I', 1, 2, 3, 4, 5) * COUNT)
        self.write('device-states.bin', struct.pack('<3Q', cols, down, up) * COUNT)
        self.write('device-boards.bin', struct.pack('<6I', *board) * COUNT)
        self.set_map(list(range(COUNT)))

    def write(self, name, data):
        (self.path / name).write_bytes(data)

    def set_map(self, indices):
        data = struct.pack('<2045i', *indices)
        self.write('map.bin', data)
        self.write('device-map.bin', data)

    def flip(self, name, offset=0):
        data = bytearray((self.path / name).read_bytes())
        data[offset] ^= 1
        self.write(name, data)

    def test_baseline_and_candidate(self):
        verify(self.path, 'baseline')
        indices = list(range(COUNT))
        indices[0], indices[1] = indices[1], indices[0]
        self.set_map(indices)
        verify(self.path, 'candidate')
        with self.assertRaisesRegex(ValueError, 'baseline'):
            verify(self.path, 'baseline')

    def test_corrupt_each_readback(self):
        for name in ('device-metadata.bin', 'device-states.bin', 'device-boards.bin', 'device-map.bin'):
            with self.subTest(name=name):
                original = (self.path / name).read_bytes()
                self.flip(name)
                with self.assertRaises(ValueError):
                    verify(self.path, 'candidate')
                self.write(name, original)

    def test_length_header_and_missing_file(self):
        original = (self.path / 'inputs.bin').read_bytes()
        for bad in (original[:-1], b'\x00' + original[1:]):
            self.write('inputs.bin', bad)
            with self.assertRaises(ValueError):
                verify(self.path, 'baseline')
        self.write('inputs.bin', original)
        (self.path / 'device-states.bin').unlink()
        with self.assertRaises(FileNotFoundError):
            verify(self.path, 'baseline')

    def test_invalid_identity_and_state_even_if_both_copies_agree(self):
        self.flip('inputs.bin', HEADER.size)
        with self.assertRaisesRegex(ValueError, 'index'):
            verify(self.path, 'baseline')
        self.flip('inputs.bin', HEADER.size)
        self.flip('inputs.bin', HEADER.size + 24)
        self.flip('device-states.bin')
        with self.assertRaisesRegex(ValueError, 'state'):
            verify(self.path, 'baseline')

    def test_duplicate_and_cross_window_maps(self):
        indices = list(range(COUNT))
        indices[1] = 0
        self.set_map(indices)
        with self.assertRaisesRegex(ValueError, 'permutation'):
            verify(self.path, 'candidate')
        indices = list(range(COUNT))
        indices[0], indices[1024] = indices[1024], indices[0]
        self.set_map(indices)
        with self.assertRaisesRegex(ValueError, 'permutation'):
            verify(self.path, 'candidate')

    def test_invalid_variant(self):
        with self.assertRaisesRegex(ValueError, 'variant'):
            verify(self.path, 'other')

    @unittest.skipUnless(os.environ.get('PILOT_SYNTHETIC_STAGES'), 'retained synthetic stages not supplied')
    def test_retained_synthetic_stages(self):
        root = Path(os.environ['PILOT_SYNTHETIC_STAGES'])
        for mode in ('all', 'unique'):
            for variant in ('baseline', 'candidate'):
                with self.subTest(mode=mode, variant=variant):
                    source = root / (mode + '-' + variant)
                    host = (source / 'host-input.bin').read_bytes()
                    self.write('inputs.bin', host)
                    records = [host[HEADER.size + i * RECORD.size:HEADER.size + (i + 1) * RECORD.size]
                               for i in range(COUNT)]
                    for name, start, end in (('device-metadata.bin', 4, 24),
                                             ('device-states.bin', 24, 48),
                                             ('device-boards.bin', 48, 72)):
                        self.write(name, b''.join(record[start:end] for record in records))
                    self.write('map.bin', (source / 'host-map.bin').read_bytes())
                    self.write('device-map.bin', (source / 'device-map.bin').read_bytes())
                    self.assertEqual(host, (source / 'device-input.bin').read_bytes())
                    verify(self.path, variant)


if __name__ == '__main__':
    unittest.main()
