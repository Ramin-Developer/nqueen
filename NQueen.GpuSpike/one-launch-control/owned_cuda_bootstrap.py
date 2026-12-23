"""Supervise the actual CUDA diagnostic only through its unconditional lock.

This fixed, non-authorizing control verifies pipe ownership and a lock rejection.
It does not initialize CUDA, collect GPU counters or exercise live coordination.
"""

import json
import os
from pathlib import Path
import uuid

import cpu_process_supervisor as supervisor
import owned_pipe_bootstrap as bootstrap
import owned_telemetry_cpu as owned
import supervise_cpu

EXECUTABLE = bootstrap.ROOT / 'NQueen.CudaDiagnostic' / 'bin' / 'Release' / 'net11.0' / 'NQueen.CudaDiagnostic.exe'
ENVIRONMENT = 'NQUEEN_CUDA_PROTOCOL'
TIMEOUT = 15


def observe_locked(pipe, handle, deadline, run_id, journal):
    owner = owned._identity(handle)
    def check_owner():
        if owned._identity(handle) != owner:
            raise ValueError('CUDA diagnostic owner identity changed')
    pipe.check = check_owner
    pipe.connect(deadline)
    bootstrap.bind_owner(pipe, handle, owner, journal, 'connect')
    wire = bootstrap.Wire(pipe, run_id, journal)
    rejection = wire.receive('locked-rejected', deadline)
    if rejection != {'Pid': owner[0], 'CreationTicks': owner[1]} or any(
            type(value) is not int for value in rejection.values()):
        raise ValueError('lock rejection does not match retained diagnostic owner')
    bootstrap.bind_owner(pipe, handle, owner, journal, 'lock-rejection')
    journal.write('lock-observed-no-gpu-authorization')


def run(evidence_directory):
    directory = Path(evidence_directory).resolve()
    if not directory.is_dir() or not EXECUTABLE.is_file():
        raise FileNotFoundError('CUDA diagnostic executable and existing evidence directory are required')
    run_id = str(uuid.uuid4())
    journal = bootstrap.Journal(directory / 'supervisor.jsonl', run_id, 'LOCKED_INCONCLUSIVE')
    pipe = None
    previous = os.environ.get(ENVIRONMENT)
    try:
        journal.write('reserved', {'gpuWorkAuthorized': False,
            'limitations': 'Locked rejection only; CUDA, live counter coverage, provenance and hard deadlines remain unverified.'})
        bootstrap.reserve_child_evidence(directory, run_id)
        journal.write('child-evidence-reserved')
        pipe = bootstrap.OwnedPipe('NQueen.CudaProtocol.' + run_id.replace('-', ''))
        os.environ[ENVIRONMENT] = json.dumps({'RunId': run_id, 'Pipe': 'NQueen.CudaProtocol.' + run_id.replace('-', ''),
                                             'Directory': str(directory), 'SupervisorPid': os.getpid()})
        result = supervisor.run_cpu_worker([str(EXECUTABLE)], TIMEOUT, 16 * 1024,
            observe_and_stop=lambda handle, deadline: observe_locked(pipe, handle, deadline, run_id, journal))
        if result.returncode != 1 or result.stdout or result.stderr:
            raise ValueError('locked diagnostic returned unexpected output or status')
        with (directory / 'outcome.json').open(encoding='utf-8') as stream:
            marker = json.load(stream, object_pairs_hook=supervise_cpu._unique_object)
        if marker != {'reservationRunId': run_id, 'kind': 'outcome'}:
            raise ValueError('locked diagnostic unexpectedly changed its outcome reservation')
        journal.write('job-cleanup-observed', {'exitCode': result.returncode})
        return run_id
    except BaseException as error:
        try:
            journal.write('failed', {'type': type(error).__name__, 'message': str(error)})
        except OSError as evidence_error:
            raise BaseExceptionGroup('Locked diagnostic and failure evidence failed', [error, evidence_error]) from None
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
