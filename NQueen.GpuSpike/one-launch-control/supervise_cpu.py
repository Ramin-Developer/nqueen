"""Supervise only the separate CPU diagnostic; never authorize GPU work."""

import json
from pathlib import Path
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[2]
CPU_DLL = ROOT / 'NQueen.CpuDiagnostic' / 'bin' / 'Release' / 'net11.0' / 'NQueen.CpuDiagnostic.dll'
TIMEOUT_SECONDS = 20
EXPECTED_VALUES = [3 * lane + 7 for lane in range(32)]


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f'duplicate output field: {key}')
        result[key] = value
    return result


def validate_output(text):
    result = json.loads(text, object_pairs_hook=_unique_object)
    if not isinstance(result, dict) or set(result) != {'kind', 'assessment', 'authorization', 'values'}:
        raise ValueError('unexpected CPU diagnostic output shape')
    if (result['kind'], result['assessment'], result['authorization']) != (
            'CPU_ONLY', 'INCONCLUSIVE', 'NOT_AUTHORIZED'):
        raise ValueError('unexpected CPU diagnostic outcome')
    values = result['values']
    if (not isinstance(values, list) or len(values) != 32 or
            any(type(value) is not int for value in values) or values != EXPECTED_VALUES):
        raise ValueError('CPU diagnostic readback mismatch')
    return result


def run():
    if not CPU_DLL.is_file():
        raise FileNotFoundError(f'CPU diagnostic binary not found: {CPU_DLL}; build the Release project first')
    result = subprocess.run(['dotnet', str(CPU_DLL)], stdin=subprocess.DEVNULL,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                            text=True, encoding='utf-8', timeout=TIMEOUT_SECONDS, check=True)
    if result.stderr.strip():
        raise ValueError('CPU diagnostic reported stderr: ' + result.stderr.strip())
    return validate_output(result.stdout)


def main():
    if len(sys.argv) != 1:
        raise ValueError('CPU supervisor takes no arguments')
    print(json.dumps(run(), allow_nan=False))


if __name__ == '__main__':
    try:
        main()
    except subprocess.CalledProcessError as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        if exc.stderr:
            print('CPU diagnostic stderr: ' + exc.stderr.rstrip(), file=sys.stderr)
        sys.exit(1)
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
