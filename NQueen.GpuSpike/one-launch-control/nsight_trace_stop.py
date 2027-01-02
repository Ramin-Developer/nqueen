"""Stop one explicitly named Nsight session without authorizing GPU activity."""

from pathlib import Path
import re
import time

import cpu_process_supervisor as supervisor


MAX_STOP_SECONDS = 3.0
CLEANUP_MARGIN_SECONDS = 7.0
SESSION_PATTERN = re.compile(r'NQueen-[0-9a-f]{32}\Z')


def stop_session(executable, session, deadline, *, run=supervisor.run_cpu_worker, clock=time.monotonic):
    path = Path(executable)
    if not path.is_absolute() or path.name.lower() != 'nsys.exe' or not path.is_file():
        raise ValueError('an existing absolute nsys.exe path is required')
    if not isinstance(session, str) or not SESSION_PATTERN.fullmatch(session):
        raise ValueError('invalid owned Nsight session name')
    remaining = deadline - clock() - CLEANUP_MARGIN_SECONDS
    if remaining <= 0:
        raise supervisor.WorkerTimeout('insufficient time to stop trace and clean up')
    result = run([str(path), 'stop', '--session=' + session, '--defer-report', '--keep=0'],
                 min(MAX_STOP_SECONDS, remaining), 16 * 1024)
    if result.returncode != 0:
        raise RuntimeError(f'Nsight stop failed with exit code {result.returncode}: '
                           + result.stderr.decode('utf-8', errors='replace').strip())
    return result
