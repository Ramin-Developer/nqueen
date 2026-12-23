"""Offline, non-authorizing inventory of selected diagnostic files.

This records file contents, not trusted provenance or a sealed launch. It does
not start processes, inspect the GPU, or change either diagnostic lock.
"""

import hashlib
import json
import os
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
CONTROL = Path('NQueen.GpuSpike') / 'one-launch-control'
OUTPUT = Path('NQueen.CudaDiagnostic') / 'bin' / 'Release' / 'net11.0'
FIXED_FILES = (
    CONTROL / 'cuda_provenance.py',
    CONTROL / 'owned_cuda_bootstrap.py',
    CONTROL / 'New-DiagnosticEvidenceDirectory.ps1',
    CONTROL / 'owned_pipe_bootstrap.py',
    CONTROL / 'cpu_process_supervisor.py',
    CONTROL / 'owned_telemetry_cpu.py',
    CONTROL / 'native_streaming_collector.py',
    CONTROL / 'adapter_observation.py',
    CONTROL / 'supervise_cpu.py',
    Path('NQueen.GpuSpike') / 'adapter-telemetry' / 'ObserveAdapter.ps1',
    Path('NQueen.GpuSpike') / 'adapter-telemetry' / 'GetAdapterIdentity.ps1',
    Path('NQueen.GpuSpike') / 'adapter-telemetry' / 'ReadOnlyDxgiAdapters.cs.txt',
    Path('NQueen.GpuSpike') / 'adapter-telemetry' / 'collect_cpu.py',
)
REQUIRED_OUTPUTS = ('NQueen.CudaDiagnostic.exe', 'NQueen.CudaDiagnostic.dll',
                    'NQueen.CudaDiagnostic.deps.json', 'NQueen.CudaDiagnostic.runtimeconfig.json')
MAX_FILE_SIZE = 128 * 1024 * 1024


def _digest(path):
    if path.is_symlink() or not path.is_file():
        raise ValueError(f'expected a regular non-symlink file: {path}')
    with path.open('rb') as stream:
        before = os.fstat(stream.fileno())
        if before.st_size > MAX_FILE_SIZE:
            raise ValueError(f'file exceeds inventory limit: {path}')
        digest = hashlib.sha256()
        size = 0
        while chunk := stream.read(1024 * 1024):
            size += len(chunk)
            if size > MAX_FILE_SIZE:
                raise ValueError(f'file exceeds inventory limit: {path}')
            digest.update(chunk)
        after = os.fstat(stream.fileno())
    if (before.st_size != size or after.st_size != size or before.st_mtime_ns != after.st_mtime_ns
            or before.st_ino != after.st_ino or before.st_dev != after.st_dev):
        raise ValueError(f'file changed during inventory: {path}')
    return {'size': size, 'sha256': digest.hexdigest()}


def snapshot(root=ROOT):
    root = Path(root)
    output = root / OUTPUT
    if output.is_symlink() or not output.is_dir():
        raise ValueError(f'diagnostic output directory is missing or a symlink: {output}')
    paths = list(FIXED_FILES)
    outputs = sorted(path for path in output.iterdir() if path.suffix.lower() in ('.exe', '.dll', '.json'))
    present = {path.name for path in outputs}
    if not set(REQUIRED_OUTPUTS).issubset(present):
        raise FileNotFoundError('required Release diagnostic outputs are missing')
    paths.extend(path.relative_to(root) for path in outputs)
    records = {path.as_posix(): _digest(root / path) for path in paths}
    return {'format': 'NQUEEN_OFFLINE_INVENTORY_V1', 'authorization': 'NOT_AUTHORIZED',
            'assessment': 'INCONCLUSIVE', 'files': records}


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f'duplicate JSON key: {key}')
        result[key] = value
    return result


def capture(destination, root=ROOT):
    destination = Path(destination)
    output = (Path(root) / OUTPUT).resolve()
    if destination.resolve().parent == output:
        raise ValueError('inventory cannot be written into the diagnostic output directory')
    data = snapshot(root)
    with destination.open('xb') as stream:
        stream.write((json.dumps(data, indent=2, sort_keys=True) + '\n').encode('utf-8'))
        stream.flush()
        os.fsync(stream.fileno())


def _reject_constant(value):
    raise ValueError('invalid JSON constant: ' + value)


def compare(destination, root=ROOT):
    with Path(destination).open(encoding='utf-8') as stream:
        expected = json.load(stream, object_pairs_hook=_unique_object, parse_constant=_reject_constant)
    if json.dumps(expected, sort_keys=True) != json.dumps(snapshot(root), sort_keys=True):
        raise ValueError('diagnostic inventory differs from the recorded snapshot')


def main(args):
    if len(args) != 2 or args[0] not in ('capture', 'compare'):
        raise ValueError('usage: cuda_provenance.py capture|compare <inventory-file>')
    if args[0] == 'capture':
        capture(args[1])
    else:
        compare(args[1])
    print('Inventory ' + args[0] + ' completed; INCONCLUSIVE and NOT_AUTHORIZED.')


if __name__ == '__main__':
    try:
        main(sys.argv[1:])
    except (OSError, ValueError) as error:
        print(f'Inventory failed: {error}', file=sys.stderr)
        sys.exit(1)
