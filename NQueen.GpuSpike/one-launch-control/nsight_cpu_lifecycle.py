"""CPU-only Nsight lifecycle experiment; does not launch a CUDA workload.

Nsight itself may query GPU metadata. Call run_cpu_lifecycle only with a newly
created, access-controlled directory; profiler output is local evidence.
"""

from contextlib import closing
import json
import os
from pathlib import Path
import re
import sqlite3
import subprocess
import sys
import threading
import time

import cpu_process_supervisor as supervisor
import nsight_session_binding as binding
import nsight_trace_stop as trace
import owned_telemetry_cpu as owned

NSYS = Path(r'C:\Program Files\NVIDIA Corporation\Nsight Systems 2026.6.1\target-windows-x64\nsys.exe')
OUTPUT_LIMIT = 65536


def _record(directory, name, data):
    with (directory / (name + '.json')).open('x', encoding='utf-8') as stream:
        json.dump(data, stream, allow_nan=False)
        stream.flush()
        os.fsync(stream.fileno())


def _validate_reservation(directory, session):
    with (directory / 'session-reservation.json').open(encoding='utf-8') as stream:
        reservation = json.load(stream, object_pairs_hook=binding._unique_object)
    if reservation != {'session': session, 'state': 'reserved'}:
        raise ValueError('CPU lifecycle worker does not match the session reservation')


def _stage(directory, name, command, timeout, environment):
    try:
        result = supervisor.run_cpu_worker(command, timeout, OUTPUT_LIMIT, environment=environment,
                                           verify_empty_job=True)
    except BaseException as error:
        try:
            _record(directory, name + '-failure', {'type': type(error).__name__, 'message': str(error)})
        except BaseException as evidence_error:
            raise BaseExceptionGroup('stage and evidence failed', [error, evidence_error]) from None
        raise
    _record(directory, name, {'returncode': result.returncode,
                              'stdout': result.stdout.decode('utf-8', 'replace'),
                              'stderr': result.stderr.decode('utf-8', 'replace')})
    return result


def _start(directory, command, environment):
    # The long-lived owner is inside the retained outer Job. Do not isolate start
    # in a short-lived Job: closing that Job also terminated the Nsight session.
    process = subprocess.Popen(command, env=environment, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    buffers = [bytearray(), bytearray()]
    errors = []
    overflow = threading.Event()
    lock = threading.Lock()

    def drain(index, pipe):
        try:
            while chunk := pipe.read(4096):
                with lock:
                    remaining = OUTPUT_LIMIT - sum(map(len, buffers))
                    buffers[index].extend(chunk[:max(remaining, 0)])
                    if len(chunk) > remaining:
                        overflow.set()
        except BaseException as error:
            errors.append(error)

    threads = [threading.Thread(target=drain, args=(i, pipe), daemon=True)
               for i, pipe in enumerate((process.stdout, process.stderr))]
    for thread in threads:
        thread.start()
    deadline = time.monotonic() + 10
    while process.poll() is None and not overflow.is_set() and not errors and time.monotonic() < deadline:
        time.sleep(0.05)
    if process.poll() is None:
        raise RuntimeError('Nsight start timed out or output capture failed; outer Job must terminate it')
    for thread in threads:
        thread.join(2)
    if overflow.is_set() or errors or any(thread.is_alive() for thread in threads):
        raise RuntimeError('Nsight start output incomplete or exceeded its limit')
    result = {'returncode': process.returncode, 'stdout': buffers[0].decode('utf-8', 'replace'),
              'stderr': buffers[1].decode('utf-8', 'replace')}
    _record(directory, 'start', result)
    if process.returncode:
        raise RuntimeError('Nsight start failed; session ownership is not established')


def _target(directory, session):
    def observe(handle, deadline):
        identity = owned._identity(handle)
        result = trace.stop_session(NSYS, session, min(deadline, time.monotonic() + 10))
        if owned._identity(handle) != identity:
            raise RuntimeError('CPU worker identity changed during trace stop')
        _record(directory, 'stop', {'session': session, 'pid': identity[0],
                                    'returncode': result.returncode,
                                    'stdout': result.stdout.decode('utf-8', 'replace'),
                                    'stderr': result.stderr.decode('utf-8', 'replace')})
    result = supervisor.run_cpu_worker([sys.executable, '-c', 'import time; time.sleep(60)'], 25,
                                       observe_and_stop=observe, verify_empty_job=True)
    if result.returncode != 1 or result.stdout or result.stderr:
        raise RuntimeError('unexpected inert worker outcome')
    _record(directory, 'worker-cleanup', {'returncode': result.returncode})


def _verify_worker_trace(directory, session):
    stop = json.loads((directory / 'stop.json').read_text(encoding='utf-8'))
    if not isinstance(stop, dict):
        raise ValueError('CPU worker trace identity is invalid')
    pid = stop.get('pid')
    if (stop.get('session') != session or stop.get('returncode') != 0
            or type(pid) is not int or not 0 < pid <= 0xffffff):
        raise ValueError('CPU worker trace identity is invalid')
    deferred = re.search(r'deferred \(id: ([0-9a-f]{8})\)', stop.get('stdout', ''))
    final = json.loads((directory / 'finalize.json').read_text(encoding='utf-8'))
    if (not deferred or not isinstance(final, dict) or final.get('returncode') != 0
            or f'session: {session}, id: {deferred.group(1)}' not in final.get('stdout', '')
            or 'Finalized 1 of 1 deferred collection(s).' not in final.get('stdout', '')):
        raise ValueError('finalized report does not match the owned deferred collection')
    path = directory / 'trace.sqlite'
    with closing(sqlite3.connect(path.as_uri() + '?mode=ro', uri=True)) as db:
        count = db.execute('SELECT COUNT(*) FROM ThreadNames WHERE ((globalTid >> 24) & 16777215) = ?',
                           (pid,)).fetchone()[0]
    if count < 1:
        raise ValueError('finalized trace contains no CPU worker thread record')
    _record(directory, 'worker-trace', {'pid': pid, 'threadRecords': count})


def _owner(directory, session):
    temp = directory / 'nsys-temp'
    temp.mkdir()
    environment = os.environ.copy()
    environment['NSYS_TMPDIR'] = str(temp)
    before = _stage(directory, 'sessions-before', [str(NSYS), 'sessions', 'list', '--output-format=json'],
                    5, environment)
    if before.returncode or json.loads(before.stdout) != []:
        raise RuntimeError('Nsight session list was not empty before start')
    _start(directory, [str(NSYS), 'start', '--session-new=' + session, '--sample=none',
                       '--cpuctxsw=none', '--gpu-metrics-devices=none', '--discard-environment=true',
                       '--force-overwrite=false', '--output=' + str(directory / 'trace')], environment)
    launch = _stage(directory, 'launch', [str(NSYS), 'launch', '--session=' + session, '--wait=all',
                    '--trace=nvtx', sys.executable, '-B', str(Path(__file__).resolve()),
                    'target', str(directory), session], 35, environment)
    if launch.returncode:
        raise RuntimeError('Nsight launch or CPU target failed')
    final = _stage(directory, 'finalize', [str(NSYS), 'finalize', '--session=' + session,
                   '--output=' + str(directory), '--force-overwrite=false'], 15, environment)
    if final.returncode or not (directory / 'trace.nsys-rep').is_file():
        raise RuntimeError('Nsight deferred report did not finalize')
    export = _stage(directory, 'export', [str(NSYS), 'export', '--type=sqlite', '--force-overwrite=false',
                    '--output=' + str(directory / 'trace.sqlite'), str(directory / 'trace.nsys-rep')],
                    15, environment)
    if export.returncode:
        raise RuntimeError('Nsight report export failed')
    _verify_worker_trace(directory, session)
    print(json.dumps({'session': session, 'state': 'stopped'}))


def run_cpu_lifecycle(directory):
    directory = Path(directory)
    if not NSYS.is_file():
        raise FileNotFoundError('installed Nsight Systems 2026.6.1 is required')
    environment = os.environ.copy()
    environment['NSYS_TMPDIR'] = str(directory / 'nsys-temp')

    def command(session, folder):
        return [sys.executable, '-B', str(Path(__file__).resolve()), 'owner', str(folder), session]

    def reconcile(session):
        result = _stage(directory, 'sessions-after', [str(NSYS), 'sessions', 'list', '--output-format=json'],
                        15, environment)
        if result.returncode:
            raise RuntimeError('Nsight session enumeration failed')
        if json.loads(result.stdout) != []:
            raise RuntimeError('Nsight session list is not empty; no automatic shutdown attempted')

    try:
        return binding.run_bound_session(directory, command, reconcile, timeout_seconds=120)
    except BaseException as error:
        try:
            result = _stage(directory, 'sessions-after-failure',
                            [str(NSYS), 'sessions', 'list', '--output-format=json'], 15, environment)
            if result.returncode or json.loads(result.stdout) != []:
                raise RuntimeError('Nsight session status is nonempty or unknown after failure')
        except BaseException as evidence_error:
            raise BaseExceptionGroup('CPU lifecycle failed and session status is unresolved',
                                     [error, evidence_error]) from None
        raise


if __name__ == '__main__':
    if len(sys.argv) != 4 or sys.argv[1] not in ('owner', 'target'):
        raise SystemExit('CPU lifecycle worker accepts only its internal owner or target invocation')
    folder = Path(sys.argv[2])
    session_name = sys.argv[3]
    if not folder.is_absolute() or not folder.is_dir() or not trace.SESSION_PATTERN.fullmatch(session_name):
        raise SystemExit('invalid CPU lifecycle worker arguments')
    _validate_reservation(folder, session_name)
    if sys.argv[1] == 'owner':
        _owner(folder, session_name)
    else:
        _target(folder, session_name)
