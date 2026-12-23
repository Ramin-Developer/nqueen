"""Supervise the actual CUDA diagnostic only through its unconditional lock.

This fixed, non-authorizing control verifies pipe ownership and a lock rejection.
It does not initialize CUDA, collect GPU counters or exercise live coordination.
"""

import copy
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import time
import uuid

import adapter_observation as adapter
import cpu_process_supervisor as supervisor
import native_streaming_collector as streaming
import owned_pipe_bootstrap as bootstrap
import owned_telemetry_cpu as owned
import supervise_cpu

EXECUTABLE = bootstrap.ROOT / 'NQueen.CudaDiagnostic' / 'bin' / 'Release' / 'net11.0' / 'NQueen.CudaDiagnostic.exe'
ENVIRONMENT = 'NQUEEN_CUDA_PROTOCOL'
TIMEOUT = 15


def _streaming_lock():
    # Independent of the CUDA host and backend locks; no configuration enables it.
    raise RuntimeError('CUDA streaming coordination is unconditionally locked')


def _adapter_identity(observation):
    value = adapter.validate(observation['identity'])
    luid = int(value['luid'][2:10] + value['luid'][13:21], 16)
    return {'NvidiaUuid': value['uuid'], 'DxgiLuid': luid,
            'Pci': value['pci'], 'PhysicalFilter': value['physical']}


def _validate_identity(identity, owner, independent):
    if not isinstance(identity, dict) or set(identity) != {'Owner', 'Adapter', 'Selected'}:
        raise ValueError('invalid worker identity shape')
    selected = identity['Selected']
    if (not bootstrap._same_identity(identity['Owner'], {'Pid': owner[0], 'CreationTicks': owner[1]})
            or not bootstrap._same_identity(identity['Adapter'], independent)
            or not isinstance(selected, dict) or set(selected) != {'Uuid', 'Luid', 'NodeMask'}
            or type(selected['Luid']) is not int or type(selected['NodeMask']) is not int
            or not 0 < selected['NodeMask'] <= 0xffffffff
            or selected['Uuid'] != independent['NvidiaUuid'] or selected['Luid'] != independent['DxgiLuid']):
        raise ValueError('worker identity differs from retained owner or independently observed adapter')


def _validate_baseline(snapshot, expected):
    if (not isinstance(snapshot, dict) or set(snapshot) != {'Identity', 'FirstTimestamp', 'LastTimestamp',
            'TimestampFrequency', 'ObservedUtc', 'ValidSamples'}
            or not bootstrap._same_identity(snapshot['Identity'], expected)
            or any(type(snapshot[key]) is not int for key in ('FirstTimestamp', 'LastTimestamp',
                                                               'TimestampFrequency', 'ValidSamples'))):
        raise ValueError('invalid collector baseline')
    first, last, frequency = (snapshot[key] for key in ('FirstTimestamp', 'LastTimestamp', 'TimestampFrequency'))
    if (snapshot['ValidSamples'] < 2 or first <= 0 or frequency <= 0 or last <= first
            or not 0.5 <= (last - first) / frequency <= 10):
        raise ValueError('invalid collector baseline interval')
    try:
        observed = datetime.fromisoformat(snapshot['ObservedUtc'].replace('Z', '+00:00'))
        age = (datetime.now(timezone.utc) - observed).total_seconds()
    except (AttributeError, TypeError, ValueError, OverflowError) as error:
        raise ValueError('invalid collector observation time') from error
    if not -1 <= age <= 10:
        raise ValueError('collector baseline is stale')


def coordinate_streaming_locked(pipe, handle, deadline, run_id, journal, observe_adapter, source_factory):
    """Unwired, independently locked protocol; supplied sources are for synthetic tests only.

    This is not a launch authorization or a claim that the current executable can
    complete the protocol. Its rejection bootstrap has no completion hold.
    """
    _streaming_lock()
    collector = None
    cleanup_attempted = False
    try:
        owner = owned._identity(handle)
        if (len(owner) != 2 or any(type(value) is not int or value <= 0 for value in owner)):
            raise ValueError('invalid retained owner identity')

        def bind(boundary, record=False):
            bootstrap.bind_owner(pipe, handle, owner, journal if record else None, boundary)
            if time.monotonic() >= deadline:
                raise supervisor.WorkerTimeout('CUDA coordination deadline expired')

        def observe(boundary):
            bind(boundary)
            observation = observe_adapter(deadline)
            journal.write('independent-adapter:' + boundary, observation)
            bind(boundary)
            return _adapter_identity(observation)

        pipe.check = lambda: bind('pipe')
        pipe.connect(deadline)
        bind('connect', True)
        wire = bootstrap.Wire(pipe, run_id, journal)
        identity = wire.receive('identity-ready', deadline)
        independent = observe('identity-ready')
        _validate_identity(identity, owner, independent)
        collector = streaming.StreamingCollector(identity, lambda: source_factory(copy.deepcopy(identity)), journal,
                                                  lambda: bind('sample'))
        baseline = collector.start(deadline)
        _validate_baseline(baseline, identity)
        collector.check()
        bind('baseline')
        pipe.check = lambda: (collector.check(), bind('pipe'))
        wire.send('baseline-ready', baseline, deadline)
        prepared = wire.receive('prepared', deadline)
        _validate_identity(prepared, owner, observe('prepared'))
        if not bootstrap._same_identity(prepared, identity):
            raise ValueError('prepared identity changed')
        collector.check()
        bind('release', True)
        wire.send('release-once', identity, deadline)
        completion = wire.receive('completed', deadline)
        if (not isinstance(completion, dict) or set(completion) != {'Identity', 'Values'}
                or not bootstrap._same_identity(completion['Identity'], identity)
                or not isinstance(completion['Values'], list)
                or len(completion['Values']) != 32
                or any(type(value) is not int or value != 3 * index + 7
                       for index, value in enumerate(completion['Values']))):
            raise ValueError('completion identity or readback mismatch')
        _validate_identity(completion['Identity'], owner, observe('completion'))
        bind('completion', True)
        final = collector.finish(deadline)
        _validate_baseline(final, identity)
        if (final['TimestampFrequency'] != baseline['TimestampFrequency']
                or final['FirstTimestamp'] != baseline['FirstTimestamp']
                or final['LastTimestamp'] <= baseline['LastTimestamp']
                or final['ValidSamples'] <= baseline['ValidSamples']):
            raise ValueError('collection did not continue beyond baseline')
        cleanup_attempted = True
        collector.close()
        bind('ack', True)
        pipe.check = lambda: bind('ack')
        wire.send('collection-complete', final, deadline)
        journal.write('streaming-protocol-complete-inconclusive-no-cleanup-proof')
    except BaseException as error:
        errors = [error]
        for cleanup in (pipe.close, None if collector is None or cleanup_attempted else collector.close):
            if cleanup is not None:
                try:
                    cleanup()
                except BaseException as failure:
                    errors.append(failure)
        try:
            journal.write('streaming-failed', {'type': type(error).__name__, 'message': str(error)})
        except BaseException as failure:
            errors.append(failure)
        if len(errors) > 1:
            raise BaseExceptionGroup('CUDA streaming protocol and cleanup failed', errors) from None
        raise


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
