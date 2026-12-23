"""Offline comparison only; success does not authorize or validate GPU execution."""
import argparse
from pathlib import Path
import struct

COUNT = 2045
DEPTH = 6
RECORD = struct.Struct('<i5I3Q6I')
HEADER = struct.Struct('<iii')


def verify(directory, variant):
    if variant not in ('baseline', 'candidate'):
        raise ValueError('invalid variant')
    directory = Path(directory)
    host = (directory / 'inputs.bin').read_bytes()
    if len(host) != HEADER.size + COUNT * RECORD.size:
        raise ValueError('invalid input length')
    if HEADER.unpack_from(host) != (10, DEPTH, COUNT):
        raise ValueError('invalid input header')
    metadata = (directory / 'device-metadata.bin').read_bytes()
    states = (directory / 'device-states.bin').read_bytes()
    boards = (directory / 'device-boards.bin').read_bytes()
    if (len(metadata), len(states), len(boards)) != (COUNT * 20, COUNT * 24, COUNT * 24):
        raise ValueError('invalid device input length')
    for i in range(COUNT):
        record = host[HEADER.size + i * RECORD.size:HEADER.size + (i + 1) * RECORD.size]
        if struct.unpack_from('<i', record)[0] != i:
            raise ValueError(f'invalid input index {i}')
        if (record[4:24] != metadata[i * 20:(i + 1) * 20] or
                record[24:48] != states[i * 24:(i + 1) * 24] or
                record[48:72] != boards[i * 24:(i + 1) * 24]):
            raise ValueError(f'device input mismatch at index {i}')
        cols = down = up = 0
        for row, bit in enumerate(struct.unpack_from('<6I', record, 48)):
            if not bit or bit & (bit - 1) or bit >= 1 << 10 or cols & bit or down & (bit << row) or up & (bit << (9 - row)):
                raise ValueError(f'illegal prefix at index {i}')
            cols |= bit
            down |= bit << row
            up |= bit << (9 - row)
        if struct.unpack_from('<3Q', record, 24) != (cols, down, up):
            raise ValueError(f'invalid state at index {i}')
    host_map = (directory / 'map.bin').read_bytes()
    device_map = (directory / 'device-map.bin').read_bytes()
    if len(host_map) != COUNT * 4 or host_map != device_map:
        raise ValueError('map readback mismatch or length')
    indices = struct.unpack('<2045i', host_map)
    for start, end in ((0, 1024), (1024, COUNT)):
        if sorted(indices[start:end]) != list(range(start, end)):
            raise ValueError('map is not a window permutation')
    if variant == 'baseline' and indices != tuple(range(COUNT)):
        raise ValueError('baseline map is not identity')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path)
    parser.add_argument('--variant', choices=('baseline', 'candidate'), required=True)
    args = parser.parse_args()
    verify(args.directory, args.variant)
    print('PASS: offline readback matches host input and map; GPU execution and authorization not established')


if __name__ == '__main__':
    main()
