"""Best-effort Job Object supervision for an explicitly supplied command.

This generic runner does not discover or authorize GPU work, but it does not
restrict commands to CPU: a caller-supplied arbitrary command could launch GPU
work. Only use it with a separately reviewed, fixed, inert CPU worker.
"""

from __future__ import annotations

import ctypes
from ctypes import wintypes
from collections.abc import Mapping
from dataclasses import dataclass
import math
import subprocess
import sys
import threading
import time
from typing import Sequence


DEFAULT_MAX_OUTPUT_BYTES = 64 * 1024
MAX_OUTPUT_BYTES = 1024 * 1024
MAX_TIMEOUT_SECONDS = 24 * 60 * 60
_CLEANUP_WAIT_SECONDS = 2.0
_READ_SIZE = 4096


class SupervisionError(RuntimeError):
    """The worker could not be supervised or returned unusable output."""


class CleanupIncomplete(SupervisionError):
    """At least one supervisor cleanup operation could not be verified."""


class WorkerTimeout(SupervisionError):
    """The worker did not exit before its monotonic deadline."""


class OutputLimitExceeded(SupervisionError):
    """Combined stdout and stderr exceeded the configured byte limit."""


@dataclass(frozen=True)
class WorkerResult:
    returncode: int
    stdout: bytes
    stderr: bytes


class _STARTUPINFOW(ctypes.Structure):
    _fields_ = [
        ("cb", wintypes.DWORD),
        ("lpReserved", wintypes.LPWSTR),
        ("lpDesktop", wintypes.LPWSTR),
        ("lpTitle", wintypes.LPWSTR),
        ("dwX", wintypes.DWORD),
        ("dwY", wintypes.DWORD),
        ("dwXSize", wintypes.DWORD),
        ("dwYSize", wintypes.DWORD),
        ("dwXCountChars", wintypes.DWORD),
        ("dwYCountChars", wintypes.DWORD),
        ("dwFillAttribute", wintypes.DWORD),
        ("dwFlags", wintypes.DWORD),
        ("wShowWindow", wintypes.WORD),
        ("cbReserved2", wintypes.WORD),
        ("lpReserved2", ctypes.POINTER(ctypes.c_ubyte)),
        ("hStdInput", wintypes.HANDLE),
        ("hStdOutput", wintypes.HANDLE),
        ("hStdError", wintypes.HANDLE),
    ]


class _STARTUPINFOEXW(ctypes.Structure):
    _fields_ = [("StartupInfo", _STARTUPINFOW), ("lpAttributeList", ctypes.c_void_p)]


class _PROCESS_INFORMATION(ctypes.Structure):
    _fields_ = [
        ("hProcess", wintypes.HANDLE),
        ("hThread", wintypes.HANDLE),
        ("dwProcessId", wintypes.DWORD),
        ("dwThreadId", wintypes.DWORD),
    ]


class _SECURITY_ATTRIBUTES(ctypes.Structure):
    _fields_ = [
        ("nLength", wintypes.DWORD),
        ("lpSecurityDescriptor", ctypes.c_void_p),
        ("bInheritHandle", wintypes.BOOL),
    ]


class _BASIC_LIMIT_INFORMATION(ctypes.Structure):
    _fields_ = [
        ("PerProcessUserTimeLimit", ctypes.c_longlong),
        ("PerJobUserTimeLimit", ctypes.c_longlong),
        ("LimitFlags", wintypes.DWORD),
        ("MinimumWorkingSetSize", ctypes.c_size_t),
        ("MaximumWorkingSetSize", ctypes.c_size_t),
        ("ActiveProcessLimit", wintypes.DWORD),
        ("Affinity", ctypes.c_size_t),
        ("PriorityClass", wintypes.DWORD),
        ("SchedulingClass", wintypes.DWORD),
    ]


class _IO_COUNTERS(ctypes.Structure):
    _fields_ = [(name, ctypes.c_ulonglong) for name in (
        "ReadOperationCount", "WriteOperationCount", "OtherOperationCount",
        "ReadTransferCount", "WriteTransferCount", "OtherTransferCount")]


class _BASIC_ACCOUNTING_INFORMATION(ctypes.Structure):
    _fields_ = [(name, ctypes.c_longlong) for name in (
        "TotalUserTime", "TotalKernelTime", "ThisPeriodTotalUserTime", "ThisPeriodTotalKernelTime")] + [
        (name, wintypes.DWORD) for name in (
            "TotalPageFaultCount", "TotalProcesses", "ActiveProcesses", "TotalTerminatedProcesses")]


class _EXTENDED_LIMIT_INFORMATION(ctypes.Structure):
    _fields_ = [
        ("BasicLimitInformation", _BASIC_LIMIT_INFORMATION),
        ("IoInfo", _IO_COUNTERS),
        ("ProcessMemoryLimit", ctypes.c_size_t),
        ("JobMemoryLimit", ctypes.c_size_t),
        ("PeakProcessMemoryUsed", ctypes.c_size_t),
        ("PeakJobMemoryUsed", ctypes.c_size_t),
    ]


class _OutputCapture:
    def __init__(self, limit: int) -> None:
        self.limit = limit
        self.stdout = bytearray()
        self.stderr = bytearray()
        self.total = 0
        self.lock = threading.Lock()
        self.exceeded = threading.Event()
        self.error_event = threading.Event()
        self.errors: list[BaseException] = []

    def append(self, target: bytearray, data: bytes) -> None:
        with self.lock:
            remaining = self.limit - self.total
            accepted = data[:max(0, remaining)]
            target.extend(accepted)
            self.total += len(accepted)
            if len(accepted) != len(data):
                self.exceeded.set()


def _validate(command: Sequence[str], timeout_seconds: float, max_output_bytes: int) -> list[str]:
    if (isinstance(command, (str, bytes)) or not isinstance(command, Sequence) or
            not command or any(type(arg) is not str or "\0" in arg for arg in command) or
            not command[0]):
        raise ValueError("command must be a non-empty sequence of NUL-free strings")
    if (isinstance(timeout_seconds, bool) or not isinstance(timeout_seconds, (int, float)) or
            not math.isfinite(timeout_seconds) or not 0 < timeout_seconds <= MAX_TIMEOUT_SECONDS):
        raise ValueError(f"timeout_seconds must be finite and in (0, {MAX_TIMEOUT_SECONDS}]")
    if (isinstance(max_output_bytes, bool) or not isinstance(max_output_bytes, int) or
            not 1 <= max_output_bytes <= MAX_OUTPUT_BYTES):
        raise ValueError(f"max_output_bytes must be in [1, {MAX_OUTPUT_BYTES}]")
    return list(command)


def _environment_block(environment):
    if environment is None:
        return None
    if not isinstance(environment, Mapping):
        raise ValueError("environment must be a mapping")
    entries = []
    seen = set()
    for key, value in environment.items():
        if (type(key) is not str or not key or '=' in key or '\0' in key
                or type(value) is not str or '\0' in value):
            raise ValueError("environment requires NUL-free string names and values")
        folded = key.upper()
        if folded in seen:
            raise ValueError("environment names must be case-insensitively unique")
        seen.add(folded)
        entries.append((folded, f"{key}={value}"))
    entries.sort(key=lambda entry: entry[0])
    return ctypes.create_unicode_buffer('\0'.join(entry[1] for entry in entries) + '\0\0')


def _windows_api():
    if sys.platform != "win32":
        raise OSError("CPU process supervision requires Windows Job Objects")
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.CreateJobObjectW.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR]
    kernel.CreateJobObjectW.restype = wintypes.HANDLE
    kernel.SetInformationJobObject.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD]
    kernel.SetInformationJobObject.restype = wintypes.BOOL
    kernel.AssignProcessToJobObject.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
    kernel.AssignProcessToJobObject.restype = wintypes.BOOL
    kernel.IsProcessInJob.argtypes = [wintypes.HANDLE, wintypes.HANDLE, ctypes.POINTER(wintypes.BOOL)]
    kernel.IsProcessInJob.restype = wintypes.BOOL
    kernel.QueryInformationJobObject.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p,
                                                   wintypes.DWORD, ctypes.POINTER(wintypes.DWORD)]
    kernel.QueryInformationJobObject.restype = wintypes.BOOL
    kernel.TerminateJobObject.argtypes = [wintypes.HANDLE, wintypes.UINT]
    kernel.TerminateJobObject.restype = wintypes.BOOL
    kernel.CreatePipe.argtypes = [ctypes.POINTER(wintypes.HANDLE), ctypes.POINTER(wintypes.HANDLE),
                                  ctypes.POINTER(_SECURITY_ATTRIBUTES), wintypes.DWORD]
    kernel.CreatePipe.restype = wintypes.BOOL
    kernel.SetHandleInformation.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.DWORD]
    kernel.SetHandleInformation.restype = wintypes.BOOL
    kernel.InitializeProcThreadAttributeList.argtypes = [ctypes.c_void_p, wintypes.DWORD,
                                                           wintypes.DWORD, ctypes.POINTER(ctypes.c_size_t)]
    kernel.InitializeProcThreadAttributeList.restype = wintypes.BOOL
    kernel.UpdateProcThreadAttribute.argtypes = [ctypes.c_void_p, wintypes.DWORD, ctypes.c_size_t,
                                                   ctypes.c_void_p, ctypes.c_size_t,
                                                   ctypes.c_void_p, ctypes.c_void_p]
    kernel.UpdateProcThreadAttribute.restype = wintypes.BOOL
    kernel.DeleteProcThreadAttributeList.argtypes = [ctypes.c_void_p]
    kernel.DeleteProcThreadAttributeList.restype = None
    kernel.CreateProcessW.argtypes = [wintypes.LPCWSTR, wintypes.LPWSTR, ctypes.c_void_p, ctypes.c_void_p,
                                      wintypes.BOOL, wintypes.DWORD, ctypes.c_void_p, wintypes.LPCWSTR,
                                      ctypes.POINTER(_STARTUPINFOW), ctypes.POINTER(_PROCESS_INFORMATION)]
    kernel.CreateProcessW.restype = wintypes.BOOL
    kernel.ResumeThread.argtypes = [wintypes.HANDLE]
    kernel.ResumeThread.restype = wintypes.DWORD
    kernel.ReadFile.argtypes = [wintypes.HANDLE, ctypes.c_void_p, wintypes.DWORD,
                                ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p]
    kernel.ReadFile.restype = wintypes.BOOL
    kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
    kernel.WaitForSingleObject.restype = wintypes.DWORD
    kernel.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
    kernel.GetExitCodeProcess.restype = wintypes.BOOL
    kernel.TerminateProcess.argtypes = [wintypes.HANDLE, wintypes.UINT]
    kernel.TerminateProcess.restype = wintypes.BOOL
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.CloseHandle.restype = wintypes.BOOL
    return kernel


def run_cpu_worker(command: Sequence[str], timeout_seconds: float,
                   max_output_bytes: int = DEFAULT_MAX_OUTPUT_BYTES, *,
                   observe_and_stop=None, observe_job_and_stop=None,
                   environment=None, verify_empty_job=False) -> WorkerResult:
    """Run a worker in a kill-on-close Job, optionally observing its live handle.

    The observation callback receives the borrowed process handle and monotonic
    deadline, must honor that deadline itself, and must not close the handle.
    Alternatively, observe_job_and_stop also receives the borrowed exact Job
    handle, between the process handle and deadline. It must not close either
    handle and requires verified cleanup. On its return the job is terminated.
    Output remains capped throughout; a
    callback cannot be forcibly interrupted by this synchronous supervisor.
    An explicit environment replaces inheritance for the child only. When
    requested, verify membership in the retained Job before resuming and its
    active-process count after termination; this does not prove GPU cleanup.
    """
    args = _validate(command, timeout_seconds, max_output_bytes)
    if type(verify_empty_job) is not bool:
        raise ValueError("verify_empty_job must be a boolean")
    if observe_job_and_stop is not None and (observe_and_stop is not None or not verify_empty_job):
        raise ValueError("Job observation requires verified cleanup and no other observation callback")
    environment_block = _environment_block(environment)
    started = time.monotonic()
    deadline = started + float(timeout_seconds)
    kernel = _windows_api()

    job = process = thread = None
    pipe_handles: list[wintypes.HANDLE] = []
    reader_threads: list[threading.Thread] = []
    attr_list = None
    attr_list_initialized = False
    assigned = False
    capture = _OutputCapture(max_output_bytes)
    primary_error: BaseException | None = None
    exit_code_value: int | None = None

    def check_deadline() -> None:
        if time.monotonic() >= deadline:
            raise WorkerTimeout("CPU worker deadline expired before it could be resumed")

    def check(ok: int, operation: str) -> None:
        if not ok:
            raise ctypes.WinError(ctypes.get_last_error(), operation)

    def close(handle) -> None:
        if handle:
            if not kernel.CloseHandle(handle):
                raise ctypes.WinError(ctypes.get_last_error(), "CloseHandle")

    try:
        job = kernel.CreateJobObjectW(None, None)
        check(job, "CreateJobObjectW")
        limits = _EXTENDED_LIMIT_INFORMATION()
        limits.BasicLimitInformation.LimitFlags = 0x00002000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        check(kernel.SetInformationJobObject(job, 9, ctypes.byref(limits), ctypes.sizeof(limits)),
              "SetInformationJobObject")

        security = _SECURITY_ATTRIBUTES(ctypes.sizeof(_SECURITY_ATTRIBUTES), None, True)
        child_in, parent_in = wintypes.HANDLE(), wintypes.HANDLE()
        parent_out, child_out = wintypes.HANDLE(), wintypes.HANDLE()
        parent_err, child_err = wintypes.HANDLE(), wintypes.HANDLE()
        for read_handle, write_handle in ((child_in, parent_in), (parent_out, child_out),
                                          (parent_err, child_err)):
            check(kernel.CreatePipe(ctypes.byref(read_handle), ctypes.byref(write_handle),
                                    ctypes.byref(security), 0), "CreatePipe")
            pipe_handles.extend((read_handle, write_handle))
        for handle in (parent_in, parent_out, parent_err):
            check(kernel.SetHandleInformation(handle, 1, 0), "SetHandleInformation")

        attribute_bytes = ctypes.c_size_t()
        kernel.InitializeProcThreadAttributeList(None, 1, 0, ctypes.byref(attribute_bytes))
        attr_buffer = ctypes.create_string_buffer(attribute_bytes.value)
        attr_list = ctypes.cast(attr_buffer, ctypes.c_void_p)
        check(kernel.InitializeProcThreadAttributeList(attr_list, 1, 0, ctypes.byref(attribute_bytes)),
              "InitializeProcThreadAttributeList")
        attr_list_initialized = True
        inherited_handles = (wintypes.HANDLE * 3)(child_in, child_out, child_err)
        check(kernel.UpdateProcThreadAttribute(attr_list, 0, 0x00020002,
                                               ctypes.cast(inherited_handles, ctypes.c_void_p),
                                               ctypes.sizeof(inherited_handles), None, None),
              "UpdateProcThreadAttribute(HANDLE_LIST)")

        startup_ex = _STARTUPINFOEXW()
        startup_ex.StartupInfo.cb = ctypes.sizeof(_STARTUPINFOEXW)
        startup_ex.StartupInfo.dwFlags = 0x00000100  # STARTF_USESTDHANDLES
        startup_ex.StartupInfo.hStdInput = child_in
        startup_ex.StartupInfo.hStdOutput = child_out
        startup_ex.StartupInfo.hStdError = child_err
        startup_ex.lpAttributeList = attr_list
        command_line = ctypes.create_unicode_buffer(subprocess.list2cmdline(args))
        info = _PROCESS_INFORMATION()
        check_deadline()
        flags = 0x00000004 | 0x00080000 | 0x08000000  # SUSPENDED | EXTENDED_STARTUPINFO | NO_WINDOW
        if environment_block is not None:
            flags |= 0x00000400  # CREATE_UNICODE_ENVIRONMENT
        check(kernel.CreateProcessW(args[0], command_line, None, None, True, flags, environment_block, None,
                                    ctypes.cast(ctypes.byref(startup_ex), ctypes.POINTER(_STARTUPINFOW)),
                                    ctypes.byref(info)), "CreateProcessW")
        process, thread = info.hProcess, info.hThread
        check_deadline()
        kernel.DeleteProcThreadAttributeList(attr_list)
        attr_list = None
        attr_list_initialized = False

        for handle in (child_in, parent_in, child_out, child_err):
            close(handle)
            pipe_handles.remove(handle)
        # stdin's parent end is closed: the worker sees EOF without any writer thread.

        def drain(handle, target: bytearray) -> None:
            buffer = ctypes.create_string_buffer(_READ_SIZE)
            amount = wintypes.DWORD()
            try:
                while True:
                    ctypes.set_last_error(0)
                    if not kernel.ReadFile(handle, buffer, _READ_SIZE, ctypes.byref(amount), None):
                        error = ctypes.get_last_error()
                        if error == 109:  # ERROR_BROKEN_PIPE is normal EOF for an anonymous pipe.
                            break
                        raise ctypes.WinError(error, "ReadFile")
                    if amount.value == 0:
                        break
                    capture.append(target, buffer.raw[:amount.value])
            except BaseException as exc:
                with capture.lock:
                    capture.errors.append(exc)
                    capture.error_event.set()

        reader_threads = [
            threading.Thread(target=drain, args=(parent_out, capture.stdout), daemon=True),
            threading.Thread(target=drain, args=(parent_err, capture.stderr), daemon=True),
        ]
        for reader in reader_threads:
            reader.start()

        check(kernel.AssignProcessToJobObject(job, process), "AssignProcessToJobObject")
        assigned = True
        if verify_empty_job:
            member = wintypes.BOOL()
            check(kernel.IsProcessInJob(process, job, ctypes.byref(member)), "IsProcessInJob")
            if not member.value:
                raise SupervisionError("worker is not a member of its retained Job")
        check_deadline()
        previous_suspend_count = kernel.ResumeThread(thread)
        if previous_suspend_count == 0xFFFFFFFF:
            raise ctypes.WinError(ctypes.get_last_error(), "ResumeThread")
        if previous_suspend_count != 1:
            raise SupervisionError(f"unexpected initial thread suspend count: {previous_suspend_count}")
        close(thread)
        thread = None

        if observe_and_stop is not None or observe_job_and_stop is not None:
            if time.monotonic() >= deadline:
                raise WorkerTimeout("CPU worker deadline expired before observation")
            if observe_job_and_stop is not None:
                observe_job_and_stop(process, job, deadline)
            else:
                observe_and_stop(process, deadline)
            if time.monotonic() >= deadline:
                raise WorkerTimeout("CPU worker deadline expired during observation")
            if capture.error_event.is_set():
                raise SupervisionError(f"failed to drain worker output: {capture.errors[0]}")
            if capture.exceeded.is_set():
                raise OutputLimitExceeded(f"combined worker output exceeded {max_output_bytes} bytes")
            alive = kernel.WaitForSingleObject(process, 0)
            if alive == 0:
                raise SupervisionError("CPU worker exited during observation")
            if alive != 258:
                raise ctypes.WinError(ctypes.get_last_error(), "observation liveness check")
            check(kernel.TerminateJobObject(job, 1), "TerminateJobObject")

        wait_result = 258
        while wait_result == 258:
            if capture.error_event.is_set():
                raise SupervisionError(f"failed to drain worker output: {capture.errors[0]}")
            if capture.exceeded.is_set():
                raise OutputLimitExceeded(f"combined worker output exceeded {max_output_bytes} bytes")
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise WorkerTimeout("CPU worker deadline expired")
            wait_result = kernel.WaitForSingleObject(process, min(50, max(1, math.ceil(remaining * 1000))))
        if wait_result == 0xFFFFFFFF:
            raise ctypes.WinError(ctypes.get_last_error(), "WaitForSingleObject")
        exit_code = wintypes.DWORD()
        check(kernel.GetExitCodeProcess(process, ctypes.byref(exit_code)), "GetExitCodeProcess")
        exit_code_value = exit_code.value
    except BaseException as exc:
        primary_error = exc

    cleanup_errors: list[BaseException] = []
    if attr_list is not None and attr_list_initialized:
        try:
            kernel.DeleteProcThreadAttributeList(attr_list)
        except BaseException as exc:
            cleanup_errors.append(exc)
    if thread:
        try:
            close(thread)
        except BaseException as exc:
            cleanup_errors.append(exc)
    if process and not assigned:
        try:
            check(kernel.TerminateProcess(process, 1), "TerminateProcess")
        except BaseException as exc:
            cleanup_errors.append(exc)
    if job and assigned and verify_empty_job:
        try:
            check(kernel.TerminateJobObject(job, 1), "TerminateJobObject during cleanup")
            cleanup_deadline = time.monotonic() + _CLEANUP_WAIT_SECONDS
            while True:
                accounting = _BASIC_ACCOUNTING_INFORMATION()
                check(kernel.QueryInformationJobObject(job, 1, ctypes.byref(accounting),
                                                       ctypes.sizeof(accounting), None),
                      "QueryInformationJobObject")
                if accounting.ActiveProcesses == 0:
                    break
                remaining = cleanup_deadline - time.monotonic()
                if remaining <= 0:
                    raise TimeoutError("Job still has active processes after termination")
                time.sleep(min(0.02, remaining))
        except BaseException as exc:
            cleanup_errors.append(exc)
    if job:
        try:
            close(job)  # KILL_ON_JOB_CLOSE also stops any surviving descendants on success.
        except BaseException as exc:
            cleanup_errors.append(exc)
    if process:
        try:
            wait = kernel.WaitForSingleObject(process, int(_CLEANUP_WAIT_SECONDS * 1000))
            if wait == 258:
                cleanup_errors.append(TimeoutError("worker did not exit during bounded cleanup"))
            elif wait == 0xFFFFFFFF:
                cleanup_errors.append(ctypes.WinError(ctypes.get_last_error(), "cleanup wait"))
        except BaseException as exc:
            cleanup_errors.append(exc)
    for reader in reader_threads:
        reader.join(_CLEANUP_WAIT_SECONDS)
        if reader.is_alive():
            cleanup_errors.append(TimeoutError("worker output reader did not stop during bounded cleanup"))
    for handle in pipe_handles:
        try:
            close(handle)
        except BaseException as exc:
            cleanup_errors.append(exc)
    if process:
        try:
            close(process)
        except BaseException as exc:
            cleanup_errors.append(exc)

    if cleanup_errors:
        detail = "; ".join(str(error) for error in cleanup_errors)
        raise CleanupIncomplete(f"worker cleanup was incomplete: {detail}") from primary_error
    if primary_error is not None:
        raise primary_error
    if capture.exceeded.is_set():
        raise OutputLimitExceeded(f"combined worker output exceeded {max_output_bytes} bytes")
    if capture.errors:
        raise SupervisionError(f"failed to drain worker output: {capture.errors[0]}")
    assert exit_code_value is not None
    return WorkerResult(exit_code_value, bytes(capture.stdout), bytes(capture.stderr))
