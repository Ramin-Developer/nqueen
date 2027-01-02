"""CPU-only building block for binding a future profiler session to one invocation.

This module does not start Nsight or authorize GPU work. Its command and
reconciliation callbacks must be supplied by a separately reviewed owner.
"""

import json
import os
from pathlib import Path
import uuid

import cpu_process_supervisor as supervisor


class SessionBindingError(RuntimeError):
    """The owned session could not be verified and must not be reconciled."""


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('duplicate acknowledgement field')
        result[key] = value
    return result


def run_bound_session(directory, make_command, reconcile, *, environment=None,
                      timeout_seconds=90, run=supervisor.run_cpu_worker):
    """Reserve one identity, supervise its owner, and reconcile only after confirmed cleanup.

    The caller must provide a newly created, access-controlled directory and a
    trusted fixed command. timeout_seconds covers the outer owner, not later
    reconciliation. The command receives the session name and directory
    through make_command. On success it must emit exactly one JSON acknowledgement
    with the generated session and state 'stopped'; this is an assertion by the
    trusted command, not independent proof of Nsight session ownership.
    Any supervision, cleanup, output or acknowledgement failure blocks
    reconciliation. A failed attempt is not retried.
    """
    directory = Path(directory)
    if not directory.is_absolute() or not directory.is_dir():
        raise ValueError('an existing absolute evidence directory is required')
    session = 'NQueen-' + uuid.uuid4().hex
    reservation = {'session': session, 'state': 'reserved'}
    with (directory / 'session-reservation.json').open('x', encoding='utf-8') as stream:
        json.dump(reservation, stream, allow_nan=False)
        stream.flush()
        os.fsync(stream.fileno())

    command = make_command(session, directory)
    result = run(command, timeout_seconds, 65536, environment=environment, verify_empty_job=True)
    with (directory / 'session-owner-result.json').open('x', encoding='utf-8') as stream:
        json.dump({'session': session, 'returncode': result.returncode,
                   'stdout': result.stdout.decode('utf-8', errors='replace'),
                   'stderr': result.stderr.decode('utf-8', errors='replace')}, stream, allow_nan=False)
        stream.flush()
        os.fsync(stream.fileno())
    if result.returncode != 0 or result.stderr:
        detail = result.stderr.decode('utf-8', errors='replace').strip()
        raise SessionBindingError(f'session owner failed (exit {result.returncode}): {detail}; '
                                  'no reconciliation attempted')
    try:
        acknowledgement = json.loads(result.stdout.decode('utf-8', errors='strict'),
                                     object_pairs_hook=_unique_object)
    except (UnicodeDecodeError, ValueError) as error:
        raise SessionBindingError('invalid session acknowledgement; no reconciliation attempted') from error
    if acknowledgement != {'session': session, 'state': 'stopped'}:
        raise SessionBindingError('session acknowledgement differs from this invocation; no reconciliation attempted')
    reconcile(session)
    return session
