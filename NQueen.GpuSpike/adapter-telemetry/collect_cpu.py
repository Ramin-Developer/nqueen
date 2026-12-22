"""CPU-only diagnostic of selected-adapter counter collection; never authorizes GPU work."""

import ctypes
from ctypes import wintypes
from datetime import datetime, timedelta, timezone
import json
import math
from pathlib import Path
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parent


def creation_ticks(process):
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    get_times = kernel.GetProcessTimes
    get_times.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    get_times.restype = wintypes.BOOL
    created, exited, kernel_time, user_time = (wintypes.FILETIME() for _ in range(4))
    if not get_times(wintypes.HANDLE(process._handle), ctypes.byref(created), ctypes.byref(exited),
                     ctypes.byref(kernel_time), ctypes.byref(user_time)):
        raise ctypes.WinError(ctypes.get_last_error())
    return (created.dwHighDateTime << 32) | created.dwLowDateTime


def parse_time(value):
    if not isinstance(value, str):
        raise ValueError('missing timestamp')
    stamp = datetime.fromisoformat(value.replace('Z', '+00:00'))
    if stamp.tzinfo is None or stamp.utcoffset() is None:
        raise ValueError('timestamp lacks timezone')
    return stamp.astimezone(timezone.utc)


def validate(document, pid, before_ticks, after_ticks, received_utc):
    if before_ticks != after_ticks or before_ticks <= 0:
        raise ValueError('owner creation identity changed')
    identity = document['identity']
    if not all(isinstance(identity.get(key), str) and identity[key] for key in ('uuid', 'pci', 'luid')) or identity.get('physical') != 0:
        raise ValueError('missing adapter identity')
    start = parse_time(document['queryStartUtc'])
    end = parse_time(document['queryEndUtc'])
    if end < start or end > received_utc + timedelta(seconds=1) or received_utc - end > timedelta(seconds=10):
        raise ValueError('invalid query time window')
    a, b, frequency = (document[key] for key in ('queryStartTicks', 'queryEndTicks', 'tickFrequency'))
    if any(isinstance(x, bool) or not isinstance(x, int) for x in (a, b, frequency)) or frequency <= 0 or b <= a:
        raise ValueError('invalid monotonic query window')
    duration = (b - a) / frequency
    if not 1 <= duration <= 10 or abs((end - start).total_seconds() - duration) > 2:
        raise ValueError('inconsistent query clocks')
    samples = document['samples']
    if not isinstance(samples, list) or len(samples) != 3:
        raise ValueError('expected three samples')
    last = None
    last_arrival = a
    previous_count = None
    sets = []
    for index, sample in enumerate(samples):
        stamp = parse_time(sample['utc'])
        if stamp < start or stamp > end or (last is not None and not 0.5 <= (stamp - last).total_seconds() <= 3):
            raise ValueError('invalid sample timestamp')
        last = stamp
        arrival = sample['arrivalTicks']
        if isinstance(arrival, bool) or not isinstance(arrival, int) or not last_arrival < arrival <= b:
            raise ValueError('invalid sample arrival')
        elapsed_utc = (stamp - start).total_seconds()
        elapsed_monotonic = (arrival - a) / frequency
        if abs(elapsed_utc - elapsed_monotonic) > 1:
            raise ValueError('sample timestamp disagrees with arrival clock')
        last_arrival = arrival
        count = sample['selectedCount']
        if isinstance(count, bool) or not isinstance(count, int) or count <= 0:
            raise ValueError('missing selected-adapter samples')
        for field in ('added', 'removed'):
            value = sample[field]
            if index == 0:
                if value is not None:
                    raise ValueError('unexpected initial churn')
            elif isinstance(value, bool) or not isinstance(value, int) or value < 0:
                raise ValueError('invalid instance churn')
        if index and (sample['removed'] > previous_count or sample['added'] > count or
                      previous_count + sample['added'] - sample['removed'] != count):
            raise ValueError('inconsistent instance churn')
        previous_count = count
        owned = sample['owned']
        if not isinstance(owned, list) or len(owned) > count:
            raise ValueError('invalid owner records')
        seen = set()
        for record in owned:
            name = record['instance']
            pattern = rf'pid_{pid}_luid_{re.escape(identity["luid"])}_phys_(\d+)_eng_(\d+)_engtype_(.+)'
            match = re.fullmatch(pattern, name, re.IGNORECASE) if isinstance(name, str) else None
            if not match or int(match[1]) != identity['physical'] or record['physical'] != int(match[1]) or record['engine'] != int(match[2]) or record['kind'].lower() != match[3].lower():
                raise ValueError('unexpected process, adapter or instance identity')
            normalized = name.lower()
            if normalized in seen:
                raise ValueError('duplicate owner instance')
            seen.add(normalized)
            if isinstance(record['status'], bool) or record['status'] != 0 or isinstance(record['value'], bool) or not isinstance(record['value'], (int, float)) or not math.isfinite(record['value']) or not 0 <= record['value'] <= 100:
                raise ValueError('invalid owner sample')
        if index and (len(seen - sets[-1]) > sample['added'] or
                      len(sets[-1] - seen) > sample['removed']):
            raise ValueError('owner churn exceeds adapter churn')
        sets.append(seen)
    return {'status': 'CPU_ONLY_NO_GPU_AUTHORIZATION', 'ownerPid': pid, 'ownerCreationTicks': before_ticks,
            'adapter': identity, 'queryStartUtc': document['queryStartUtc'], 'queryEndUtc': document['queryEndUtc'],
            'queryStartTicks': a, 'queryEndTicks': b, 'tickFrequency': frequency, 'samples': samples,
            'ownedInstanceChanges': [{'added': len(sets[i] - sets[i-1]), 'removed': len(sets[i-1] - sets[i])}
                                     for i in range(1, len(sets))],
            'dynamicDiscovery': 'UNVERIFIED_FIXED_PATH_EXPANSION',
            'interpretation': 'Missing owner instances are no observation, not zero utilization. Get-Counter may miss instances created after wildcard expansion; reported changes describe returned paths only. Arrival ticks are not measurement boundaries; late instances lack a verified baseline. CUDA coverage is unverified.'}


def main():
    with subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(20)'],
                          stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as owner:
        try:
            before = creation_ticks(owner)
            if owner.poll() is not None:
                raise ValueError('CPU-only child exited before sampling')
            cmd = ['pwsh.exe', '-NoProfile', '-NonInteractive', '-File', str(ROOT / 'collect_cpu.ps1'), '-OwnedPid', str(owner.pid)]
            result = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', timeout=12, check=True)
            if result.stderr.strip():
                raise ValueError('collector stderr: ' + result.stderr.strip())
            if owner.poll() is not None:
                raise ValueError('CPU-only child exited during sampling')
            after = creation_ticks(owner)
            if owner.poll() is not None:
                raise ValueError('CPU-only child exited during identity check')
            report = validate(json.loads(result.stdout), owner.pid, before, after, datetime.now(timezone.utc))
            print(json.dumps(report, indent=2, allow_nan=False))
        finally:
            if owner.poll() is None:
                owner.terminate()
            owner.wait(timeout=5)


if __name__ == '__main__':
    try:
        main()
    except subprocess.CalledProcessError as exc:
        print('STOP: collector failed: ' + (exc.stderr or str(exc)), file=sys.stderr)
        sys.exit(1)
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
