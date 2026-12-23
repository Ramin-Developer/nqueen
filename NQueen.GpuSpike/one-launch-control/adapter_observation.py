"""Fixed NVIDIA/DXGI metadata observation. No CUDA APIs or workloads are used."""

from datetime import datetime, timezone
import json
from pathlib import Path
import re
import shutil
import time
import uuid

import cpu_process_supervisor as supervisor
import supervise_cpu

SCRIPT = Path(__file__).resolve().parent.parent / 'adapter-telemetry' / 'ObserveAdapter.ps1'
TIMEOUT = 8
OUTPUT_LIMIT = 16 * 1024


def _reject_constant(value):
    raise ValueError('invalid JSON constant: ' + value)


def validate(document):
    if not isinstance(document, dict) or set(document) != {'uuid', 'pci', 'luid', 'physical'}:
        raise ValueError('adapter observation requires exactly uuid, pci, luid and physical')
    if type(document['physical']) is not int or document['physical'] != 0:
        raise ValueError('adapter physical filter must be integer zero')
    if any(not isinstance(document[key], str) for key in ('uuid', 'pci', 'luid')):
        raise ValueError('adapter identity fields must be strings')
    text = document['uuid']
    text = text[4:] if text[:4].lower() == 'gpu-' else text
    parsed = uuid.UUID(text)
    if parsed.int == 0 or str(parsed) != text.lower():
        raise ValueError('adapter UUID is malformed or nil')
    luid = document['luid']
    if not re.fullmatch(r'0x[0-9a-f]{8}_0x[0-9a-f]{8}', luid, re.IGNORECASE):
        raise ValueError('adapter LUID is malformed')
    if int(luid[2:10] + luid[13:21], 16) == 0:
        raise ValueError('adapter LUID is zero')
    if not re.fullmatch(r'[0-9a-f]{8}:[0-9a-f]{2}:[0-9a-f]{2}\.[0-7]', document['pci'], re.IGNORECASE):
        raise ValueError('adapter PCI bus identity is malformed')
    return {'uuid': str(parsed), 'pci': document['pci'].lower(),
            'luid': luid.lower(), 'physical': 0}


def observe(deadline):
    if not SCRIPT.is_file():
        raise FileNotFoundError(str(SCRIPT))
    executable = shutil.which('pwsh.exe')
    if not executable:
        raise FileNotFoundError('PowerShell 7 executable not found')
    remaining = deadline - time.monotonic()
    if remaining <= 0:
        raise supervisor.WorkerTimeout('adapter observation deadline expired')
    started = datetime.now(timezone.utc).isoformat()
    result = supervisor.run_cpu_worker(
        [executable, '-NoProfile', '-NonInteractive', '-File', str(SCRIPT)],
        min(TIMEOUT, remaining), OUTPUT_LIMIT)
    if result.returncode != 0:
        raise ValueError(f'adapter observation exited with code {result.returncode}: '
                         + result.stderr.decode('utf-8', errors='replace').strip())
    if result.stderr.strip():
        raise ValueError('adapter observation stderr: '
                         + result.stderr.decode('utf-8', errors='strict').strip())
    identity = validate(json.loads(result.stdout.decode('utf-8', errors='strict'),
                                  object_pairs_hook=supervise_cpu._unique_object,
                                  parse_constant=_reject_constant))
    if time.monotonic() >= deadline:
        raise supervisor.WorkerTimeout('adapter observation completed after deadline')
    return {'identity': identity, 'startedUtc': started,
            'receivedUtc': datetime.now(timezone.utc).isoformat(),
            'source': 'FIXED_NVIDIA_SMI_AND_DXGI_METADATA_NO_CUDA'}
