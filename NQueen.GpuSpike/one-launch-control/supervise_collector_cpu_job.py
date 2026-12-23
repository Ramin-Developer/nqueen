"""Run the fixed read-only collector and its inert CPU child under a Windows job."""

from datetime import datetime, timezone
import json
from pathlib import Path
import sys

import cpu_process_supervisor
import supervise_cpu


COLLECTOR_DIR = Path(__file__).resolve().parent.parent / 'adapter-telemetry'
sys.path.insert(0, str(COLLECTOR_DIR))
import collect_cpu


COLLECTOR = COLLECTOR_DIR / 'collect_cpu.py'
TIMEOUT_SECONDS = 30
MAX_OUTPUT_BYTES = 64 * 1024


def validate_report(text, received_utc):
    report = json.loads(text, object_pairs_hook=supervise_cpu._unique_object)
    if not isinstance(report, dict):
        raise ValueError('collector report must be an object')
    pid = report['ownerPid']
    created = report['ownerCreationTicks']
    if type(pid) is not int or pid <= 0 or type(created) is not int or created <= 0:
        raise ValueError('invalid owner identity')
    document = {key: report[key] for key in ('queryStartUtc', 'queryEndUtc', 'queryStartTicks',
                                              'queryEndTicks', 'tickFrequency', 'samples')}
    document['identity'] = report['adapter']
    checked = collect_cpu.validate(document, pid, created, created, received_utc)
    if report != checked:
        raise ValueError('collector report differs from independently validated shape')
    return checked


def run():
    if not COLLECTOR.is_file():
        raise FileNotFoundError(f'CPU collector not found: {COLLECTOR}')
    result = cpu_process_supervisor.run_cpu_worker(
        [str(Path(sys.executable).resolve()), '-B', str(COLLECTOR)], TIMEOUT_SECONDS, MAX_OUTPUT_BYTES)
    if result.returncode != 0:
        raise ValueError(f'CPU collector exited with code {result.returncode}: {result.stderr.decode("utf-8", errors="replace").strip()}')
    if result.stderr.strip():
        raise ValueError('CPU collector reported stderr: ' + result.stderr.decode('utf-8', errors='strict').strip())
    return validate_report(result.stdout.decode('utf-8', errors='strict'), datetime.now(timezone.utc))


def main():
    if len(sys.argv) != 1:
        raise ValueError('CPU collector job supervisor takes no arguments')
    print(json.dumps(run(), allow_nan=False))


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, KeyError, TypeError, cpu_process_supervisor.SupervisionError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
