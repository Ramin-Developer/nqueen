import ctypes
from ctypes import wintypes
import json
import math
from pathlib import Path
import subprocess
import sys
import time


class HealthTimeout(TimeoutError):
    pass


def run_worker(command, payload, timeout):
    if isinstance(timeout, bool) or not isinstance(timeout, (int, float)) or not math.isfinite(timeout):
        raise ValueError('invalid health timeout')
    if timeout <= 0:
        raise HealthTimeout('health deadline expired')
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.CreateJobObjectW.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR]
    kernel.CreateJobObjectW.restype = wintypes.HANDLE
    kernel.AssignProcessToJobObject.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
    kernel.AssignProcessToJobObject.restype = wintypes.BOOL
    kernel.TerminateJobObject.argtypes = [wintypes.HANDLE, wintypes.UINT]
    kernel.TerminateJobObject.restype = wintypes.BOOL
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.CloseHandle.restype = wintypes.BOOL
    job = kernel.CreateJobObjectW(None, None)
    if not job:
        raise ctypes.WinError(ctypes.get_last_error())
    process = None
    assigned = False
    started = time.monotonic()
    try:
        process = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                   stderr=subprocess.PIPE, text=True, encoding='utf-8')
        if not kernel.AssignProcessToJobObject(job, wintypes.HANDLE(process._handle)):
            raise ctypes.WinError(ctypes.get_last_error())
        assigned = True
        remaining = timeout - (time.monotonic() - started)
        if remaining <= 0:
            raise HealthTimeout('health deadline expired')
        try:
            stdout, stderr = process.communicate(json.dumps(payload) + '\n', timeout=remaining)
        except subprocess.TimeoutExpired as exc:
            raise HealthTimeout('health deadline expired') from exc
        if process.returncode != 0 or stderr.strip():
            raise ValueError('health worker failed: ' + stderr.strip())
        try:
            result = json.loads(stdout)
        except json.JSONDecodeError as exc:
            raise ValueError('malformed health worker result') from exc
        if result is not True:
            raise ValueError('health not established')
        return True
    finally:
        try:
            if assigned:
                if not kernel.TerminateJobObject(job, 1):
                    raise ctypes.WinError(ctypes.get_last_error())
            elif process is not None and process.poll() is None:
                process.kill()
            if process is not None:
                process.communicate(timeout=10)
        finally:
            if not kernel.CloseHandle(job):
                raise ctypes.WinError(ctypes.get_last_error())


def real_health(owner, timeout):
    worker = Path(__file__).with_name('health_worker.py')
    return run_worker([sys.executable, str(worker)], {'owner': owner}, timeout)
