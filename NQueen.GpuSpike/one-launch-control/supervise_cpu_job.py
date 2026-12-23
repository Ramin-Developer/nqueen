"""Run the fixed CPU diagnostic with the experimental Windows job supervisor."""

import json
from pathlib import Path
import shutil
import sys

import cpu_process_supervisor
import supervise_cpu


TIMEOUT_SECONDS = 20
MAX_OUTPUT_BYTES = 16 * 1024


def run():
    if not supervise_cpu.CPU_DLL.is_file():
        raise FileNotFoundError(f'CPU diagnostic binary not found: {supervise_cpu.CPU_DLL}; build the Release project first')
    dotnet = shutil.which('dotnet')
    if dotnet is None:
        raise FileNotFoundError('dotnet executable not found')
    result = cpu_process_supervisor.run_cpu_worker(
        [str(Path(dotnet).resolve()), str(supervise_cpu.CPU_DLL)], TIMEOUT_SECONDS, MAX_OUTPUT_BYTES)
    if result.returncode != 0:
        raise ValueError(f'CPU diagnostic exited with code {result.returncode}: {result.stderr.decode("utf-8", errors="replace").strip()}')
    if result.stderr.strip():
        raise ValueError('CPU diagnostic reported stderr: ' + result.stderr.decode('utf-8', errors='strict').strip())
    return supervise_cpu.validate_output(result.stdout.decode('utf-8', errors='strict'))


def main():
    if len(sys.argv) != 1:
        raise ValueError('CPU job supervisor takes no arguments')
    print(json.dumps(run(), allow_nan=False))


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, cpu_process_supervisor.SupervisionError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
