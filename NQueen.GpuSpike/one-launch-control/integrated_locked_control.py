"""Coordinate fixed read-only adapter metadata, locked child telemetry and evidence.

This is not a live CUDA control. Neither completion nor any evidence authorizes
CUDA initialization, kernel launches or a pilot. The executable's locks remain
unconditional. Native calls and cleanup have only best-effort deadlines.
"""

from datetime import datetime, timezone
import json
import os
from pathlib import Path
import sys
import time

import adapter_observation as adapter
import cpu_process_supervisor as supervisor
import owned_locked_diagnostic_telemetry as locked

EVIDENCE = Path(__file__).resolve().parents[2] / 'Results' / 'integrated-locked-control.json'
TIMEOUT = 40
LIMITATIONS = (
    'LOCKED observational control only; no CUDA initialization or GPU workload. '
    'NVIDIA/DXGI metadata agreement is not a selected CUDA device binding. '
    'Missing owner counters are no observation, never zero utilization. '
    'Fixed wildcard discovery, GPU attribution, rate baselines, competing work, '
    'idleness, binary provenance and CUDA coverage remain unverified. '
    'Process creation, synchronous native calls and cleanup have best-effort, '
    'not hard, deadlines. Incomplete or missing evidence is inconclusive. '
    'No outcome authorizes GPU work.'
)


def _utc():
    return datetime.now(timezone.utc).isoformat()


def _persist(stream, report):
    # Complete snapshots are flushed to disk. A torn rewrite is inconclusive.
    data = json.dumps(report, allow_nan=False, indent=2).encode('utf-8') + b'\n'
    stream.seek(0)
    stream.write(data)
    stream.truncate()
    stream.flush()
    os.fsync(stream.fileno())


def run():
    # Reserve before launching even metadata children; never overwrite evidence.
    with EVIDENCE.open('xb') as stream:
        report = {'schema': 1, 'state': 'INCOMPLETE_NO_GPU_AUTHORIZATION',
                  'gpuWorkAuthorized': False, 'cudaInitialized': False,
                  'startedUtc': _utc(), 'phase': 'reserve', 'events': [],
                  'adapterBefore': None, 'telemetry': None, 'adapterAfter': None,
                  'error': None, 'limitations': LIMITATIONS}
        deadline = time.monotonic() + TIMEOUT

        def boundary(phase, kind):
            report['phase'] = phase
            report['events'].append({'phase': phase, 'boundary': kind, 'utc': _utc(),
                                     'monotonicNs': time.monotonic_ns()})
            _persist(stream, report)
            if time.monotonic() >= deadline:
                raise supervisor.WorkerTimeout('integrated observational deadline expired')

        try:
            boundary('adapterBefore', 'started')
            report['adapterBefore'] = adapter.observe(deadline)
            boundary('adapterBefore', 'completed')
            boundary('lockedTelemetry', 'started')
            report['telemetry'] = locked.run()
            boundary('lockedTelemetry', 'completed')
            boundary('adapterAfter', 'started')
            report['adapterAfter'] = adapter.observe(deadline)
            boundary('adapterAfter', 'completed')
            boundary('identityValidation', 'started')
            before = adapter.validate(report['adapterBefore']['identity'])
            after = adapter.validate(report['adapterAfter']['identity'])
            collected = adapter.validate(report['telemetry']['adapter'])
            if before != after or before != collected:
                raise ValueError('adapter identity differs across observation and telemetry')
            if (report['telemetry']['status'] != 'CPU_ONLY_NO_GPU_AUTHORIZATION' or
                    report['telemetry']['diagnosticObservation']['state'] != 'LOCKED_NO_GPU_AUTHORIZATION'):
                raise ValueError('unexpected locked telemetry state')
            boundary('identityValidation', 'completed')
            report['state'] = 'OBSERVATION_COMPLETE_LOCKED_NO_GPU_AUTHORIZATION'
            report['finishedUtc'] = _utc()
            _persist(stream, report)
        except (OSError, ValueError, KeyError, TypeError, supervisor.SupervisionError,
                KeyboardInterrupt) as error:
            report['state'] = 'FAILED_INCONCLUSIVE_NO_GPU_AUTHORIZATION'
            report['finishedUtc'] = _utc()
            report['error'] = {'type': type(error).__name__, 'message': str(error)}
            try:
                _persist(stream, report)
            except OSError as evidence_error:
                raise BaseExceptionGroup('Observation and evidence persistence both failed',
                                         [error, evidence_error]) from None
            raise
        return report


def main():
    if len(sys.argv) != 1:
        raise ValueError('integrated locked control takes no arguments')
    report = run()
    print(json.dumps({'state': report['state'], 'evidence': str(EVIDENCE),
                      'gpuWorkAuthorized': False}, allow_nan=False))


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, KeyError, TypeError, supervisor.SupervisionError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
