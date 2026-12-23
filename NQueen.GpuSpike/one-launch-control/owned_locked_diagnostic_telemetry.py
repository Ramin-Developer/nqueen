"""No-argument, read-only observation of the LOCKED diagnostic; never runs CUDA.

A fixed environment bit enables a 15-second post-rejection CPU hold. A named
ready event proves the executable reached that hold. The retained process handle
binds image path, PID, creation time and liveness around the existing collector.
The supervisor terminates its job after observation, including on failure.
"""

import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import sys
import time

import owned_telemetry_cpu as owned
import cpu_process_supervisor as supervisor

EXECUTABLE = (Path(__file__).resolve().parents[2] / 'NQueen.CudaDiagnostic' /
              'bin' / 'Release' / 'net11.0' / 'NQueen.CudaDiagnostic.exe')
CONTROL = 'NQUEEN_LOCKED_TELEMETRY'
REJECTION = (b'CUDA diagnostic rejected: CUDA diagnostic is locked pending completion, '
             b'review and explicit risk acceptance.')


def image_path(handle):
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD,
                                                wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
    kernel.QueryFullProcessImageNameW.restype = wintypes.BOOL
    size = wintypes.DWORD(32768)
    buffer = ctypes.create_unicode_buffer(size.value)
    if not kernel.QueryFullProcessImageNameW(handle, 0, buffer, ctypes.byref(size)):
        raise ctypes.WinError(ctypes.get_last_error(), 'QueryFullProcessImageNameW')
    path = Path(buffer.value).resolve()
    if path != EXECUTABLE.resolve():
        raise ValueError('retained handle is not the fixed diagnostic executable')
    return str(path)


def wait_ready(handle, deadline):
    kernel = supervisor._windows_api()
    kernel.OpenEventW.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.LPCWSTR]
    kernel.OpenEventW.restype = wintypes.HANDLE
    pid, _ = owned._identity(handle)
    until = min(deadline, time.monotonic() + 4)
    while time.monotonic() < until:
        owned._identity(handle)
        event = kernel.OpenEventW(0x00100000, False,
                                 f'Local\\NQueen.CudaDiagnostic.LockedTelemetry.{pid}')
        if event:
            try:
                if kernel.WaitForSingleObject(event, 0) == 0:
                    return
            finally:
                if not kernel.CloseHandle(event):
                    raise ctypes.WinError(ctypes.get_last_error(), 'CloseHandle(ready)')
        elif ctypes.get_last_error() != 2:
            raise ctypes.WinError(ctypes.get_last_error(), 'OpenEventW')
        time.sleep(0.01)
    raise supervisor.WorkerTimeout('locked diagnostic readiness deadline expired')


def observe(handle, deadline):
    before = owned._identity(handle)
    before_image = image_path(handle)
    wait_ready(handle, deadline)
    report = owned.observe(handle, deadline)
    after_image = image_path(handle)
    after = owned._identity(handle)
    if before != after or before_image != after_image:
        raise ValueError('retained diagnostic identity changed')
    if before != (report['ownerPid'], report['ownerCreationTicks']):
        raise ValueError('collector report does not match retained diagnostic')
    report['diagnosticObservation'] = {
        'state': 'LOCKED_NO_GPU_AUTHORIZATION',
        'imageBefore': before_image, 'imageAfter': after_image,
        'pidBefore': before[0], 'pidAfter': after[0],
        'creationTicksBefore': before[1], 'creationTicksAfter': after[1],
        'aliveBeforeAndAfter': True, 'lockedReadyEventObserved': True,
        'cleanup': 'SUPERVISOR_JOB_TERMINATION',
    }
    report['observationLimitations'] = (
        'The LOCKED diagnostic performs no GPU work. Retained handle identity and '
        'liveness do not establish GPU attribution, utilization, idleness, CUDA '
        'coverage or authorization. Missing instances are no observation, not zero. '
        'Adapter identity is not bound to CUDA. Fixed-path discovery is unverified. '
        'Native calls, process creation and cleanup are best effort, not hard deadlines.'
    )
    return report


def run():
    if sys.platform != 'win32':
        raise OSError('locked diagnostic observation requires Windows')
    for path in (EXECUTABLE, owned.COLLECTOR):
        if not path.is_file():
            raise FileNotFoundError(str(path))
    reports = []
    previous = os.environ.get(CONTROL)
    try:
        # Only the fixed executable is launched, with no command-line arguments.
        os.environ[CONTROL] = '1'
        result = supervisor.run_cpu_worker(
            [str(EXECUTABLE)], 20, owned.OUTPUT_LIMIT,
            observe_and_stop=lambda handle, deadline: reports.append(observe(handle, deadline)))
    finally:
        if previous is None:
            os.environ.pop(CONTROL, None)
        else:
            os.environ[CONTROL] = previous
    if result.returncode != 1 or result.stdout or result.stderr.strip() != REJECTION or len(reports) != 1:
        raise ValueError('locked diagnostic returned unexpected output or status')
    return reports[0]


def main():
    if len(sys.argv) != 1:
        raise ValueError('locked diagnostic telemetry takes no arguments')
    print(json.dumps(run(), allow_nan=False))


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, KeyError, TypeError, supervisor.SupervisionError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
