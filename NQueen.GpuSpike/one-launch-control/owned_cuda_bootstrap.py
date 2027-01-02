"""Supervise the actual CUDA diagnostic only through its unconditional lock.

This fixed, non-authorizing control verifies pipe ownership and a lock rejection.
It does not initialize CUDA, collect GPU counters or exercise live coordination.
"""

import copy
from datetime import datetime, timezone
import json
import math
import os
from pathlib import Path
import shutil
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
SOLVER_ENVIRONMENT = 'NQUEEN_CUDA_SOLVER_PROTOCOL'
TIMEOUT = 45
SOLVER_TIMEOUT = 120
STREAMING_COORDINATION_TIMEOUT = 40
SOLVER_COORDINATION_TIMEOUT = 110
EXPECTED_NINETEEN_COUNT = 4_968_057_848
EVIDENCE_HELPER = Path(__file__).with_name('New-DiagnosticEvidenceDirectory.ps1')


def _streaming_lock():
    # Independent of the CUDA host and backend locks; no configuration enables it.
    raise RuntimeError('CUDA streaming coordination is unconditionally locked')


def _solver_lock():
    raise RuntimeError('Supervised CUDA solver workload is unconditionally locked')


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


def _validate_snapshot(snapshot, expected, max_interval):
    if (not isinstance(snapshot, dict) or set(snapshot) != {'Identity', 'FirstTimestamp', 'LastTimestamp',
            'TimestampFrequency', 'ObservedUtc', 'ValidSamples'}
            or not bootstrap._same_identity(snapshot['Identity'], expected)
            or any(type(snapshot[key]) is not int for key in ('FirstTimestamp', 'LastTimestamp',
                                                               'TimestampFrequency', 'ValidSamples'))):
        raise ValueError('invalid collector snapshot')
    first, last, frequency = (snapshot[key] for key in ('FirstTimestamp', 'LastTimestamp', 'TimestampFrequency'))
    if (snapshot['ValidSamples'] < 2 or first <= 0 or frequency <= 0 or last <= first
            or 2 * (last - first) < frequency or last - first > max_interval * frequency):
        raise ValueError('invalid collector snapshot interval')
    try:
        observed = datetime.fromisoformat(snapshot['ObservedUtc'].replace('Z', '+00:00'))
        age = (datetime.now(timezone.utc) - observed).total_seconds()
    except (AttributeError, TypeError, ValueError, OverflowError) as error:
        raise ValueError('invalid collector observation time') from error
    if not -1 <= age <= 10:
        raise ValueError('collector snapshot is stale')


def _validate_baseline(snapshot, expected):
    _validate_snapshot(snapshot, expected, 10)


def _validate_final(final, baseline, expected, max_interval):
    _validate_snapshot(final, expected, max_interval)
    if (final['TimestampFrequency'] != baseline['TimestampFrequency']
            or final['FirstTimestamp'] != baseline['FirstTimestamp']
            or final['LastTimestamp'] <= baseline['LastTimestamp']
            or final['ValidSamples'] <= baseline['ValidSamples']):
        raise ValueError('collection did not continue beyond baseline')


def coordinate_streaming_locked(pipe, handle, deadline, run_id, journal, observe_adapter, source_factory,
                                stop_trace=None):
    """Independently locked protocol; tests use synthetic sources only.

    This is not a launch authorization or a claim of native GPU coverage.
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

        def check_before_connect():
            if owned._identity(handle) != owner:
                raise ValueError('CUDA diagnostic owner identity changed')
            if time.monotonic() >= deadline:
                raise supervisor.WorkerTimeout('CUDA coordination deadline expired')

        pipe.check = check_before_connect
        pipe.connect(deadline)
        bind('connect', True)
        pipe.check = lambda: bind('pipe')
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
        _validate_final(final, baseline, identity, STREAMING_COORDINATION_TIMEOUT)
        cleanup_attempted = True
        collector.close()
        bind('ack', True)
        pipe.check = lambda: bind('ack')
        hold_deadline = min(deadline, time.monotonic() + 10)
        wire.send('collection-complete', final, deadline)
        ready = wire.receive('completion-hold-ready', deadline)
        if not bootstrap._same_identity(ready, {'Pid': owner[0], 'CreationTicks': owner[1]}):
            raise ValueError('CUDA completion hold owner differs from retained process')
        bind('hold', True)
        if stop_trace is not None:
            if time.monotonic() >= hold_deadline:
                raise supervisor.WorkerTimeout('insufficient completion hold time for trace stop')
            journal.write('trace-stop-started')
            stop_result = stop_trace(hold_deadline)
            if time.monotonic() >= hold_deadline:
                raise supervisor.WorkerTimeout('trace stop exceeded completion hold budget')
            bind('trace-stop', True)
            journal.write('trace-stop-completed', stop_result)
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


def _validate_solver_completion(completion, identity):
    fields = {'Identity', 'BoardSize', 'SolutionMode', 'DisplayMode', 'StorageMode', 'Count',
              'ExpectedCount', 'ElapsedSeconds', 'TaskCount', 'GpuTaskCount', 'BatchSize', 'BatchCount',
              'DispatchStartTimestamp', 'DispatchEndTimestamp', 'TimestampFrequency',
              'DispatchStartedUtc', 'DispatchCompletedUtc'}
    if not isinstance(completion, dict) or set(completion) != fields:
        raise ValueError('solver completion has an unexpected shape')
    if (not bootstrap._same_identity(completion['Identity'], identity)
            or completion['BoardSize'] != 19 or completion['SolutionMode'] != 'All'
            or completion['DisplayMode'] != 'Hide' or completion['StorageMode'] != 'CountOnly'
            or type(completion['Count']) is not int or completion['Count'] != EXPECTED_NINETEEN_COUNT
            or type(completion['ExpectedCount']) is not int or completion['ExpectedCount'] != EXPECTED_NINETEEN_COUNT):
        raise ValueError('solver completion identity, configuration or canonical count mismatch')
    integer_fields = ('TaskCount', 'GpuTaskCount', 'BatchSize', 'BatchCount',
                      'DispatchStartTimestamp', 'DispatchEndTimestamp', 'TimestampFrequency')
    if any(type(completion[name]) is not int or completion[name] <= 0 for name in integer_fields):
        raise ValueError('solver completion has invalid task or timestamp metadata')
    if (completion['GpuTaskCount'] != completion['TaskCount']
            or completion['BatchCount'] != (completion['GpuTaskCount'] + completion['BatchSize'] - 1) // completion['BatchSize']
            or completion['DispatchEndTimestamp'] <= completion['DispatchStartTimestamp']):
        raise ValueError('solver completion does not describe one complete GPU dispatch window')
    elapsed = completion['ElapsedSeconds']
    if type(elapsed) not in (int, float) or not math.isfinite(elapsed) or not 0 < elapsed < SOLVER_TIMEOUT:
        raise ValueError('solver elapsed time is invalid')
    dispatch_seconds = ((completion['DispatchEndTimestamp'] - completion['DispatchStartTimestamp'])
                        / completion['TimestampFrequency'])
    if not 0 < dispatch_seconds <= elapsed + 1:
        raise ValueError('solver dispatch window is inconsistent with total elapsed time')
    try:
        started = datetime.fromisoformat(completion['DispatchStartedUtc'].replace('Z', '+00:00'))
        finished = datetime.fromisoformat(completion['DispatchCompletedUtc'].replace('Z', '+00:00'))
        wall_seconds = (finished - started).total_seconds()
    except (AttributeError, TypeError, ValueError, OverflowError) as error:
        raise ValueError('solver dispatch UTC boundaries are invalid') from error
    if started.tzinfo is None or finished.tzinfo is None or not 0 < wall_seconds <= elapsed + 1:
        raise ValueError('solver dispatch UTC boundaries are inconsistent')


def coordinate_solver_streaming_locked(pipe, handle, deadline, run_id, journal,
                                       observe_adapter, source_factory):
    _solver_lock()
    collector = None
    cleanup_attempted = False
    try:
        owner = owned._identity(handle)
        if len(owner) != 2 or any(type(value) is not int or value <= 0 for value in owner):
            raise ValueError('invalid retained solver owner identity')

        def bind(boundary, record=False):
            bootstrap.bind_owner(pipe, handle, owner, journal if record else None, boundary)
            if time.monotonic() >= deadline:
                raise supervisor.WorkerTimeout('CUDA solver coordination deadline expired')

        def observe(boundary):
            bind(boundary)
            observation = observe_adapter(deadline)
            journal.write('solver-independent-adapter:' + boundary, observation)
            bind(boundary)
            return _adapter_identity(observation)

        def check_before_connect():
            if owned._identity(handle) != owner:
                raise ValueError('CUDA solver owner identity changed')
            if time.monotonic() >= deadline:
                raise supervisor.WorkerTimeout('CUDA solver coordination deadline expired')

        pipe.check = check_before_connect
        pipe.connect(deadline)
        bind('connect', True)
        pipe.check = lambda: bind('pipe')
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
            raise ValueError('prepared solver identity changed')
        collector.check()
        bind('release', True)
        wire.send('release-once', identity, deadline)
        completion = wire.receive('solver-completed', deadline)
        _validate_solver_completion(completion, identity)
        _validate_identity(completion['Identity'], owner, observe('completion'))
        bind('completion', True)
        final = collector.finish(deadline)
        _validate_final(final, baseline, identity, SOLVER_COORDINATION_TIMEOUT)
        cleanup_attempted = True
        collector.close()
        bind('ack', True)
        pipe.check = lambda: bind('ack')
        wire.send('collection-complete', final, deadline)
        ready = wire.receive('completion-hold-ready', deadline)
        if not bootstrap._same_identity(ready, {'Pid': owner[0], 'CreationTicks': owner[1]}):
            raise ValueError('CUDA solver completion hold owner differs from retained process')
        bind('hold', True)
        journal.write('solver-streaming-protocol-complete-inconclusive-no-cleanup-proof')
        return completion
    except BaseException as error:
        errors = [error]
        for cleanup in (pipe.close, None if collector is None or cleanup_attempted else collector.close):
            if cleanup is not None:
                try:
                    cleanup()
                except BaseException as failure:
                    errors.append(failure)
        try:
            journal.write('solver-streaming-failed', {'type': type(error).__name__, 'message': str(error)})
        except BaseException as failure:
            errors.append(failure)
        if len(errors) > 1:
            raise BaseExceptionGroup('CUDA solver protocol and cleanup failed', errors) from None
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
    return _run(evidence_directory, observe_locked, _validate_locked_outcome)


def _create_protected_directory(evidence_directory):
    directory = Path(evidence_directory)
    if not directory.is_absolute():
        raise ValueError('an absolute new evidence directory is required')
    if not EXECUTABLE.is_file():
        raise FileNotFoundError('CUDA diagnostic executable is required')
    if not EVIDENCE_HELPER.is_file():
        raise FileNotFoundError('evidence directory helper is required')
    powershell = shutil.which('pwsh.exe')
    if not powershell:
        raise FileNotFoundError('PowerShell 7 executable not found')
    result = supervisor.run_cpu_worker(
        [powershell, '-NoProfile', '-NonInteractive', '-File', str(EVIDENCE_HELPER), '-Path', str(directory)],
        30, 16 * 1024)
    if result.returncode != 0 or result.stderr:
        raise RuntimeError(f'evidence directory preflight failed (exit {result.returncode}): '
                           + result.stderr.decode('utf-8', errors='replace').strip())
    created = result.stdout.decode('utf-8', errors='strict').rstrip('\r\n')
    if not created or not os.path.samefile(directory, created):
        raise ValueError('evidence directory preflight returned an unexpected path')
    return directory


def run_protected(evidence_directory):
    """Create protected evidence, then run only the unconditionally locked diagnostic."""
    return run(_create_protected_directory(evidence_directory))


def run_protected_streaming(evidence_directory):
    """Locked streaming entry point with protected-directory preflight."""
    _streaming_lock()
    return run_streaming(_create_protected_directory(evidence_directory))


def run_streaming(evidence_directory, *, stop_trace=None):
    _streaming_lock()
    return _run(evidence_directory,
        lambda pipe, handle, deadline, run_id, journal: coordinate_streaming_locked(
            pipe, handle, deadline, run_id, journal, adapter.observe, lambda _: streaming.NativePdhSource(),
            stop_trace=stop_trace),
        _validate_streaming_outcome)


def run_solver_streaming(evidence_directory):
    _solver_lock()
    return _run(evidence_directory,
        lambda pipe, handle, deadline, run_id, journal: coordinate_solver_streaming_locked(
            pipe, handle, deadline, run_id, journal, adapter.observe, lambda _: streaming.NativePdhSource()),
        _validate_solver_outcome, environment_key=SOLVER_ENVIRONMENT, timeout=SOLVER_TIMEOUT)


def run_solver_protected(evidence_directory):
    _solver_lock()
    return run_solver_streaming(_create_protected_directory(evidence_directory))


def _validate_locked_outcome(outcome, run_id, coordination_result=None):
    if outcome != {'reservationRunId': run_id, 'kind': 'outcome'}:
        raise ValueError('locked diagnostic unexpectedly changed its outcome reservation')


def _validate_streaming_outcome(outcome, run_id, coordination_result=None):
    values = outcome.get('values') if isinstance(outcome, dict) else None
    if (not isinstance(outcome, dict) or outcome.get('kind') != 'HOST_OUTCOME_SNAPSHOT'
            or outcome.get('runId') != run_id or outcome.get('authorization') != 'NOT_AUTHORIZED'
            or outcome.get('assessment') != 'INCONCLUSIVE' or outcome.get('outcome') != 'RETURNED'
            or outcome.get('errorType') is not None or not isinstance(values, list) or len(values) != 32
            or any(type(value) is not int or value != 3 * index + 7 for index, value in enumerate(values))):
        raise ValueError('CUDA diagnostic outcome does not match completed inconclusive run')


def _validate_solver_outcome(outcome, run_id, coordination_result=None):
    fields = {'kind', 'runId', 'assessment', 'authorization', 'outcome', 'errorType', 'completion'}
    if (not isinstance(outcome, dict) or set(outcome) != fields
            or outcome['kind'] != 'SOLVER_OUTCOME_SNAPSHOT' or outcome['runId'] != run_id
            or outcome['assessment'] != 'INCONCLUSIVE' or outcome['authorization'] != 'NOT_AUTHORIZED'
            or outcome['outcome'] != 'RETURNED' or outcome['errorType'] is not None):
        raise ValueError('CUDA solver outcome does not match the supervised inconclusive run contract')
    completion = outcome['completion']
    if not isinstance(coordination_result, dict) or completion != coordination_result:
        raise ValueError('CUDA solver outcome differs from the supervisor-validated completion frame')
    _validate_solver_completion(completion, coordination_result['Identity'])


def _run(evidence_directory, coordinate, validate_outcome, *, environment_key=ENVIRONMENT, timeout=TIMEOUT):
    directory = Path(evidence_directory).resolve()
    if not directory.is_dir() or not EXECUTABLE.is_file():
        raise FileNotFoundError('CUDA diagnostic executable and existing evidence directory are required')
    run_id = str(uuid.uuid4())
    journal = bootstrap.Journal(directory / 'supervisor.jsonl', run_id, 'LOCKED_INCONCLUSIVE')
    pipe = None
    primary_error = None
    try:
        journal.write('reserved', {'gpuWorkAuthorized': False,
            'limitations': 'CUDA, live counter coverage, provenance and hard deadlines remain unverified.'})
        bootstrap.reserve_child_evidence(directory, run_id)
        journal.write('child-evidence-reserved')
        pipe = bootstrap.OwnedPipe('NQueen.CudaProtocol.' + run_id.replace('-', ''))
        environment = os.environ.copy()
        environment.pop(ENVIRONMENT, None)
        environment.pop(SOLVER_ENVIRONMENT, None)
        environment[environment_key] = json.dumps({'RunId': run_id, 'Pipe': 'NQueen.CudaProtocol.' + run_id.replace('-', ''),
                                                   'Directory': str(directory), 'SupervisorPid': os.getpid()})
        coordination_result = None

        def observe_and_stop(handle, deadline):
            nonlocal coordination_result
            coordination_result = coordinate(pipe, handle, deadline, run_id, journal)

        result = supervisor.run_cpu_worker([str(EXECUTABLE)], timeout, 16 * 1024, environment=environment,
            observe_and_stop=observe_and_stop)
        if result.returncode != 1 or result.stdout or result.stderr:
            raise ValueError('diagnostic returned unexpected output or status')
        with (directory / 'outcome.json').open(encoding='utf-8') as stream:
            outcome = json.load(stream, object_pairs_hook=supervise_cpu._unique_object)
        validate_outcome(outcome, run_id, coordination_result)
        journal.write('job-cleanup-observed', {'exitCode': result.returncode})
        return run_id
    except BaseException as error:
        primary_error = error
        try:
            journal.write('failed', {'type': type(error).__name__, 'message': str(error)})
        except BaseException as evidence_error:
            primary_error = BaseExceptionGroup('Locked diagnostic and failure evidence failed', [error, evidence_error])
            raise primary_error from None
        raise
    finally:
        cleanup_errors = []
        for cleanup in (None if pipe is None else pipe.close, journal.close):
            if cleanup is not None:
                try:
                    cleanup()
                except BaseException as cleanup_error:
                    cleanup_errors.append(cleanup_error)
        if cleanup_errors:
            if primary_error is not None:
                cleanup_errors.insert(0, primary_error)
            if len(cleanup_errors) == 1:
                raise cleanup_errors[0]
            raise BaseExceptionGroup('CUDA supervision and cleanup failed', cleanup_errors) from None
