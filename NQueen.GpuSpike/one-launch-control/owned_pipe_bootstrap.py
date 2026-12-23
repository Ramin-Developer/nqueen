"""Owned CPU protocol bootstrap plus native streaming collector integration.

Only the fixed CPU executable can be launched here. CUDA entry points and locks
are not involved. A future live bootstrap must be separately reviewed. The native
PDH source is callable but CPU tests inject synthetic samples instead.
"""

import ctypes
from ctypes import wintypes
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import struct
import sys
import threading
import time
import uuid

import cpu_process_supervisor as supervisor
import owned_telemetry_cpu as owned
import native_streaming_collector as streaming
import supervise_cpu

ROOT = Path(__file__).resolve().parents[2]
EXECUTABLE = ROOT / 'NQueen.CpuDiagnostic' / 'bin' / 'Release' / 'net11.0' / 'NQueen.CpuDiagnostic.exe'
TIMEOUT = 15
MAX_FRAME = 16 * 1024
ENVIRONMENT = 'NQUEEN_CPU_PROTOCOL'
UUID = '00112233-4455-6677-8899-aabbccddeeff'
ADAPTER = {'NvidiaUuid': UUID, 'DxgiLuid': 123, 'Pci': '00000000:01:00.0', 'PhysicalFilter': 0}
SELECTED = {'Uuid': UUID, 'Luid': 123, 'NodeMask': 1}


class Journal:
    def __init__(self, path, run_id, assessment='CPU_SYNTHETIC_INCONCLUSIVE'):
        self._file = Path(path).open('xb')
        self._run = run_id
        self._assessment = assessment
        self._sequence = 0
        self._lock = threading.Lock()

    def write(self, kind, payload=None):
        with self._lock:
            self._sequence += 1
            record = {'runId': self._run, 'sequence': self._sequence, 'kind': kind,
                      'utc': datetime.now(timezone.utc).isoformat(), 'timestamp': time.monotonic_ns(),
                      'timestampFrequency': 1_000_000_000, 'authorization': 'NOT_AUTHORIZED',
                      'assessment': self._assessment, 'payload': payload}
            self._file.write(json.dumps(record, allow_nan=False).encode('utf-8') + b'\n')
            self._file.flush()
            os.fsync(self._file.fileno())

    def close(self):
        self._file.close()


class OwnedPipe:
    """One local nonblocking byte pipe; no reconnection or arbitrary commands."""
    def __init__(self, name):
        prefixes = ('NQueen.CpuProtocol.', 'NQueen.CudaProtocol.')
        if not any(name.startswith(prefix) and len(name) == len(prefix) + 32 and
                   all(c in '0123456789abcdef' for c in name[len(prefix):]) for prefix in prefixes):
            raise ValueError('invalid fixed diagnostic pipe name')
        self._api = supervisor._windows_api()
        for function, args, result in [
            ('CreateNamedPipeW', [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD,
                wintypes.DWORD, wintypes.DWORD, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p], wintypes.HANDLE),
            ('ConnectNamedPipe', [wintypes.HANDLE, ctypes.c_void_p], wintypes.BOOL),
            ('DisconnectNamedPipe', [wintypes.HANDLE], wintypes.BOOL),
            ('GetNamedPipeClientProcessId', [wintypes.HANDLE, ctypes.POINTER(wintypes.ULONG)], wintypes.BOOL),
            ('PeekNamedPipe', [wintypes.HANDLE, ctypes.c_void_p, wintypes.DWORD,
                ctypes.c_void_p, ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p], wintypes.BOOL),
            ('WriteFile', [wintypes.HANDLE, ctypes.c_void_p, wintypes.DWORD,
                ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p], wintypes.BOOL),
        ]:
            native = getattr(self._api, function)
            native.argtypes, native.restype = args, result
        # First server only, reject remote clients, nonblocking byte mode. Peer
        # PID is checked against the retained process handle before any message.
        self._handle = self._api.CreateNamedPipeW('\\\\.\\pipe\\' + name,
            0x00000003 | 0x00080000, 0x00000001 | 0x00000008, 1, 32768, 32768, 0, None)
        if self._handle == ctypes.c_void_p(-1).value:
            self._handle = None
            raise ctypes.WinError(ctypes.get_last_error(), 'CreateNamedPipeW')
        self.check = lambda: None

    def _check_deadline(self, deadline):
        self.check()
        if time.monotonic() >= deadline:
            raise supervisor.WorkerTimeout('owned pipe deadline expired')

    def _wait(self, deadline):
        self._check_deadline(deadline)
        time.sleep(0.005)

    def connect(self, deadline):
        self._check_deadline(deadline)
        while not self._api.ConnectNamedPipe(self._handle, None):
            error = ctypes.get_last_error()
            if error == 535:  # ERROR_PIPE_CONNECTED
                return
            if error != 536:  # ERROR_PIPE_LISTENING
                raise ctypes.WinError(error, 'ConnectNamedPipe')
            self._wait(deadline)

    def peer_pid(self):
        pid = wintypes.ULONG()
        if not self._api.GetNamedPipeClientProcessId(self._handle, ctypes.byref(pid)):
            raise ctypes.WinError(ctypes.get_last_error(), 'GetNamedPipeClientProcessId')
        return pid.value

    def read(self, size, deadline):
        output = bytearray()
        while len(output) < size:
            self._check_deadline(deadline)
            available = wintypes.DWORD()
            if not self._api.PeekNamedPipe(self._handle, None, 0, None, ctypes.byref(available), None):
                raise ctypes.WinError(ctypes.get_last_error(), 'PeekNamedPipe')
            if available.value:
                count = min(size - len(output), available.value)
                buffer, received = ctypes.create_string_buffer(count), wintypes.DWORD()
                if not self._api.ReadFile(self._handle, buffer, count, ctypes.byref(received), None):
                    raise ctypes.WinError(ctypes.get_last_error(), 'ReadFile(pipe)')
                if received.value == 0:
                    raise EOFError('owned pipe disconnected')
                output.extend(buffer.raw[:received.value])
            self._wait(deadline)
        return bytes(output)

    def write(self, data, deadline):
        offset = 0
        while offset < len(data):
            self._check_deadline(deadline)
            buffer = ctypes.create_string_buffer(data[offset:])
            written = wintypes.DWORD()
            if not self._api.WriteFile(self._handle, buffer, len(data) - offset, ctypes.byref(written), None):
                raise ctypes.WinError(ctypes.get_last_error(), 'WriteFile(pipe)')
            offset += written.value
            self._wait(deadline)

    def close(self):
        if self._handle:
            handle, self._handle = self._handle, None
            # Closing the server end breaks pending worker reads without a final retry.
            if not self._api.CloseHandle(handle):
                raise ctypes.WinError(ctypes.get_last_error(), 'CloseHandle(pipe)')


def _constant(value):
    raise ValueError('invalid JSON constant: ' + value)


class Wire:
    def __init__(self, pipe, run_id, journal):
        self.pipe, self.run_id, self.journal = pipe, run_id, journal
        self.sent = self.received = 0

    def receive(self, kind, deadline):
        size = struct.unpack('<i', self.pipe.read(4, deadline))[0]
        if not 0 < size <= MAX_FRAME:
            raise ValueError('invalid protocol frame length')
        message = json.loads(self.pipe.read(size, deadline).decode('utf-8'),
                             object_pairs_hook=supervise_cpu._unique_object, parse_constant=_constant)
        self.received += 1
        if (not isinstance(message, dict) or set(message) != {'RunId', 'Sequence', 'Kind', 'Payload'}
                or message['RunId'] != self.run_id or type(message['Sequence']) is not int
                or message['Sequence'] != self.received or message['Kind'] != kind):
            raise ValueError('unexpected protocol run, sequence or kind')
        self.journal.write('receive:' + kind, message['Payload'])
        return message['Payload']

    def send(self, kind, payload, deadline):
        self.sent += 1
        message = {'RunId': self.run_id, 'Sequence': self.sent, 'Kind': kind, 'Payload': payload}
        data = json.dumps(message, allow_nan=False).encode('utf-8')
        if len(data) > MAX_FRAME:
            raise ValueError('protocol frame exceeds its cap')
        self.journal.write('send:' + kind, payload)
        self.pipe.write(struct.pack('<i', len(data)) + data, deadline)


def bind_owner(pipe, handle, expected, journal, boundary):
    actual = owned._identity(handle)
    peer = pipe.peer_pid()
    if actual != expected or peer != expected[0] or owned._identity(handle) != expected:
        raise ValueError('pipe peer does not match retained live owner handle')
    if journal is not None:
        journal.write('owner-binding:' + boundary, {'pid': actual[0], 'creationTicks': actual[1], 'pipePeerPid': peer})


def _same_identity(actual, expected):
    return json.dumps(actual, sort_keys=True, allow_nan=False) == json.dumps(expected, sort_keys=True, allow_nan=False)


def coordinate(pipe, handle, deadline, run_id, journal, source_factory):
    expected_owner = owned._identity(handle)
    def check_owner():
        if owned._identity(handle) != expected_owner:
            raise ValueError('owner identity changed')
    pipe.check = check_owner
    pipe.connect(deadline)
    bind_owner(pipe, handle, expected_owner, journal, 'connect')
    expected = {'Owner': {'Pid': expected_owner[0], 'CreationTicks': expected_owner[1]},
                'Adapter': ADAPTER, 'Selected': SELECTED}
    wire = Wire(pipe, run_id, journal)
    identity = wire.receive('identity-ready', deadline)
    if not _same_identity(identity, expected):
        raise ValueError('CPU worker identity differs from fixed synthetic identity/retained owner')
    collector = streaming.StreamingCollector(identity, lambda: source_factory(identity), journal,
        lambda: bind_owner(pipe, handle, expected_owner, None, 'sample'))
    try:
        baseline = collector.start(deadline)
        wire.send('baseline-ready', baseline, deadline)
        pipe.check = collector.check
        prepared = wire.receive('prepared', deadline)
        if not _same_identity(prepared, expected):
            raise ValueError('prepared identity mismatch')
        collector.check()
        bind_owner(pipe, handle, expected_owner, journal, 'release')
        wire.send('release-once', expected, deadline)
        completion = wire.receive('completed', deadline)
        if (not isinstance(completion, dict) or set(completion) != {'Identity', 'Values'}
                or not _same_identity(completion['Identity'], expected) or completion['Values'] != [3 * lane + 7 for lane in range(32)]
                or any(type(value) is not int for value in completion['Values'])):
            raise ValueError('completion identity/readback mismatch')
        bind_owner(pipe, handle, expected_owner, journal, 'completion')
        final = collector.finish(deadline)
        collector.close()
        bind_owner(pipe, handle, expected_owner, journal, 'ack')
        pipe.check = lambda: bind_owner(pipe, handle, expected_owner, None, 'ack')
        wire.send('collection-complete', final, deadline)
        # The CPU worker remains alive until supervisor job termination, letting
        # the parent prove ownership after the protocol acknowledgement.
        ready = wire.receive('cpu-hold-ready', deadline)
        if not _same_identity(ready, expected):
            raise ValueError('CPU hold identity mismatch')
        journal.write('protocol-complete-inconclusive')
    except BaseException as error:
        errors = [error]
        for cleanup in (pipe.close, collector.close):
            try:
                cleanup()
            except BaseException as failure:
                errors.append(failure)
        if len(errors) > 1:
            raise BaseExceptionGroup('Owned protocol and cleanup failed', errors) from None
        raise


def reserve_child_evidence(directory, run_id):
    for filename, kind in (('worker.jsonl', 'worker'), ('outcome.json', 'outcome')):
        with (directory / filename).open('xb') as reservation:
            reservation.write(json.dumps({'reservationRunId': run_id, 'kind': kind}).encode('utf-8'))
            reservation.flush()
            os.fsync(reservation.fileno())


def run_cpu(evidence_directory, source_factory):
    """Fixed CPU-only executable + supplied read-only source; no CUDA path."""
    directory = Path(evidence_directory).resolve()
    if not directory.is_dir() or not EXECUTABLE.is_file():
        raise FileNotFoundError('CPU executable and existing evidence directory are required')
    run_id = str(uuid.uuid4())
    name = 'NQueen.CpuProtocol.' + run_id.replace('-', '')
    journal = Journal(directory / 'supervisor.jsonl', run_id)
    pipe = None
    previous = os.environ.get(ENVIRONMENT)
    try:
        journal.write('reserved', {'cudaInitialized': False, 'source': 'CPU_TEST_INJECTED_COUNTERS',
            'limitations': 'No GPU authorization or native timing/coverage proof; native calls and cleanup are best effort.'})
        reserve_child_evidence(directory, run_id)
        journal.write('child-evidence-reserved')
        pipe = OwnedPipe(name)
        os.environ[ENVIRONMENT] = json.dumps({'RunId': run_id, 'Pipe': name, 'Directory': str(directory),
                                             'SupervisorPid': os.getpid()})
        result = supervisor.run_cpu_worker([str(EXECUTABLE)], TIMEOUT, 16 * 1024,
            observe_and_stop=lambda handle, deadline: coordinate(pipe, handle, deadline, run_id,
                                                                  journal, source_factory))
        if result.returncode != 1 or result.stdout or result.stderr:
            raise ValueError('CPU protocol worker returned unexpected status/output')
        journal.write('job-cleanup-observed', {'exitCode': result.returncode})
        return run_id
    except BaseException as error:
        # Preserve unexpected errors and interrupts, never turn them into success.
        try:
            journal.write('failed', {'type': type(error).__name__, 'message': str(error)})
        except OSError as evidence_error:
            raise BaseExceptionGroup('CPU bootstrap and failure evidence failed', [error, evidence_error]) from None
        raise
    finally:
        if previous is None:
            os.environ.pop(ENVIRONMENT, None)
        else:
            os.environ[ENVIRONMENT] = previous
        try:
            if pipe is not None:
                pipe.close()
        finally:
            journal.close()
