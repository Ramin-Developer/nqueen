"""Read-only telemetry for one supervised inert CPU process; never authorizes GPU work.

The retained process handle binds PID and creation time across the query. The
collector observes returned counter paths only; absence is not zero utilization,
and neither GPU attribution nor dynamic discovery is established. Job cleanup,
process creation and synchronous native calls are best effort, not hard bounded.
"""

import ctypes
from ctypes import wintypes
from datetime import datetime, timezone
import json
from pathlib import Path
import shutil
import sys
import time

import cpu_process_supervisor as supervisor
import supervise_cpu

COLLECTOR_DIR = Path(__file__).resolve().parent.parent / 'adapter-telemetry'
sys.path.insert(0, str(COLLECTOR_DIR))
import collect_cpu

COLLECTOR = COLLECTOR_DIR / 'collect_cpu.ps1'
OWNER_TIMEOUT = 20
COLLECTOR_TIMEOUT = 12
OUTPUT_LIMIT = 64 * 1024
OWNER_COMMAND = [str(Path(sys.executable).resolve()), '-I', '-B', '-c',
                 'import time; time.sleep(60)']


def _identity(handle):
    """Read identity from the retained process handle, checking liveness around it."""
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
    kernel.WaitForSingleObject.restype = wintypes.DWORD
    kernel.GetProcessId.argtypes = [wintypes.HANDLE]
    kernel.GetProcessId.restype = wintypes.DWORD
    kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    kernel.GetProcessTimes.restype = wintypes.BOOL

    def alive():
        result = kernel.WaitForSingleObject(handle, 0)
        if result == 0:
            raise ValueError('supervised owner exited during observation')
        if result != 258:
            raise ctypes.WinError(ctypes.get_last_error(), 'owner liveness check')

    alive()
    pid = kernel.GetProcessId(handle)
    if not pid:
        raise ctypes.WinError(ctypes.get_last_error(), 'GetProcessId')
    created, exited, kernel_time, user_time = (wintypes.FILETIME() for _ in range(4))
    if not kernel.GetProcessTimes(handle, ctypes.byref(created), ctypes.byref(exited),
                                  ctypes.byref(kernel_time), ctypes.byref(user_time)):
        raise ctypes.WinError(ctypes.get_last_error(), 'GetProcessTimes')
    ticks = (created.dwHighDateTime << 32) | created.dwLowDateTime
    alive()
    if pid > 2147483647 or ticks <= 0:
        raise ValueError('invalid supervised owner identity')
    return pid, ticks


def _reject_constant(value):
    raise ValueError('invalid JSON constant: ' + value)


def observe(handle, deadline):
    before_pid, before_ticks = _identity(handle)
    executable = shutil.which('pwsh.exe')
    if not executable:
        raise FileNotFoundError('PowerShell 7 executable not found')
    remaining = deadline - time.monotonic()
    if remaining <= 0:
        raise supervisor.WorkerTimeout('owner deadline expired before collection')
    result = supervisor.run_cpu_worker(
        [executable, '-NoProfile', '-NonInteractive', '-File', str(COLLECTOR),
         '-OwnedPid', str(before_pid)], min(COLLECTOR_TIMEOUT, remaining), OUTPUT_LIMIT)
    received = datetime.now(timezone.utc)
    after_pid, after_ticks = _identity(handle)
    if before_pid != after_pid:
        raise ValueError('supervised owner PID changed')
    if result.returncode != 0:
        raise ValueError(f'collector exited with code {result.returncode}: '
                         + result.stderr.decode('utf-8', errors='replace').strip())
    if result.stderr.strip():
        raise ValueError('collector stderr: ' + result.stderr.decode('utf-8', errors='strict').strip())
    document = json.loads(result.stdout.decode('utf-8', errors='strict'),
                          object_pairs_hook=supervise_cpu._unique_object,
                          parse_constant=_reject_constant)
    report = collect_cpu.validate(document, before_pid, before_ticks, after_ticks, received)
    report['observationLimitations'] = (
        'This inert CPU owner does not establish GPU attribution, CUDA coverage, '
        'other-process activity, GPU idleness or authorization. Adapter identity '
        'is not bound to a CUDA device. Process creation, native calls, synchronous '
        'observation and cleanup are best effort, not hard deadline guarantees.'
    )
    return report


def run():
    if not COLLECTOR.is_file():
        raise FileNotFoundError(f'CPU collector not found: {COLLECTOR}')
    reports = []
    result = supervisor.run_cpu_worker(
        OWNER_COMMAND, OWNER_TIMEOUT, OUTPUT_LIMIT,
        observe_and_stop=lambda handle, deadline: reports.append(observe(handle, deadline)))
    if result.returncode != 1 or result.stdout or result.stderr or len(reports) != 1:
        raise ValueError('supervised inert owner returned unexpected output or exit status')
    return reports[0]


def main():
    if len(sys.argv) != 1:
        raise ValueError('owned CPU telemetry takes no arguments')
    print(json.dumps(run(), allow_nan=False))


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, KeyError, TypeError, supervisor.SupervisionError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
