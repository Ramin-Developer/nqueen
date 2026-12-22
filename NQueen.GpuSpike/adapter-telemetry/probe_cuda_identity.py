"""Query CUDA/DXGI device identity only; never authorizes or launches GPU work."""

import ctypes
import json
from pathlib import Path
import re
import subprocess
import sys
import uuid


SCRIPT = Path(__file__).with_name('ProbeCudaIdentity.ps1')


def adapter_identity():
    result = subprocess.run(['pwsh.exe', '-NoProfile', '-NonInteractive', '-File', str(SCRIPT)],
                            capture_output=True, text=True, encoding='utf-8', timeout=15, check=True)
    if result.stderr.strip():
        raise ValueError('adapter query stderr: ' + result.stderr.strip())
    return json.loads(result.stdout)


def configure(driver):
    signatures = {
        'cuInit': [ctypes.c_uint],
        'cuDeviceGetCount': [ctypes.POINTER(ctypes.c_int)],
        'cuDeviceGet': [ctypes.POINTER(ctypes.c_int), ctypes.c_int],
        'cuDeviceGetUuid': [ctypes.c_void_p, ctypes.c_int],
        'cuDeviceGetLuid': [ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint), ctypes.c_int],
    }
    for name, args in signatures.items():
        function = getattr(driver, name)
        function.argtypes = args
        function.restype = ctypes.c_int


def checked(function, *args):
    status = function(*args)
    if status != 0:
        raise ValueError(f'{function.__name__} failed with CUDA status {status}')


def cuda_identity(driver):
    configure(driver)
    checked(driver.cuInit, 0)
    count = ctypes.c_int()
    checked(driver.cuDeviceGetCount, ctypes.byref(count))
    if count.value != 1:
        raise ValueError('expected exactly one CUDA device')
    device = ctypes.c_int()
    checked(driver.cuDeviceGet, ctypes.byref(device), 0)
    raw_uuid = (ctypes.c_ubyte * 16)()
    raw_luid = (ctypes.c_ubyte * 8)()
    node_mask = ctypes.c_uint()
    checked(driver.cuDeviceGetUuid, raw_uuid, device.value)
    checked(driver.cuDeviceGetLuid, raw_luid, ctypes.byref(node_mask), device.value)
    if node_mask.value == 0:
        raise ValueError('CUDA device returned an empty node mask')
    if not any(raw_uuid) or not any(raw_luid):
        raise ValueError('CUDA device returned a nil UUID or zero LUID')
    low = int.from_bytes(bytes(raw_luid[:4]), 'little')
    high = int.from_bytes(bytes(raw_luid[4:]), 'little')
    return {'uuid': 'GPU-' + str(uuid.UUID(bytes=bytes(raw_uuid))),
            'luid': f'0x{high:08x}_0x{low:08x}', 'nodeMask': node_mask.value}


def normalized_uuid(value):
    if not isinstance(value, str):
        raise ValueError('invalid UUID')
    value = value.lower().removeprefix('gpu-')
    parsed = uuid.UUID(value)
    if str(parsed) != value or parsed.int == 0:
        raise ValueError('invalid or nil UUID')
    return value


def normalized_luid(value):
    if not isinstance(value, str) or re.fullmatch(r'0x[0-9a-f]{8}_0x[0-9a-f]{8}', value, re.IGNORECASE | re.ASCII) is None:
        raise ValueError('invalid LUID')
    value = value.lower()
    if value == '0x00000000_0x00000000':
        raise ValueError('zero LUID')
    return value


def compare(before, cuda, after):
    for key in ('uuid', 'pci', 'luid', 'physical'):
        if key not in before or key not in after or before[key] != after[key]:
            raise ValueError('adapter identity missing or changed: ' + key)
    if not isinstance(before['pci'], str) or not before['pci'].strip():
        raise ValueError('invalid adapter PCI identity')
    if any(type(identity['physical']) is not int or identity['physical'] != 0 for identity in (before, after)):
        raise ValueError('unexpected physical-index filter')
    if type(cuda['nodeMask']) is not int or not 0 < cuda['nodeMask'] < 2 ** 32:
        raise ValueError('invalid CUDA node mask')
    if (normalized_uuid(before['uuid']) != normalized_uuid(cuda['uuid']) or
            normalized_luid(before['luid']) != normalized_luid(cuda['luid'])):
        raise ValueError('CUDA and DXGI/NVIDIA identities do not match')
    return {'outcome': 'CUDA_DXGI_IDENTITY_MATCH', 'cudaUuid': cuda['uuid'],
            'cudaLuid': cuda['luid'], 'cudaNodeMask': cuda['nodeMask'],
            'note': 'Metadata only; does not validate ILGPU selection, physical-index mapping, GPU activity, counter coverage or safety.'}


def main():
    before = adapter_identity()
    driver = ctypes.WinDLL('nvcuda.dll', winmode=0x800)
    cuda = cuda_identity(driver)
    after = adapter_identity()
    print(json.dumps(compare(before, cuda, after), indent=2))


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, KeyError, TypeError, AttributeError, subprocess.SubprocessError) as exc:
        print('STOP: ' + str(exc), file=sys.stderr)
        sys.exit(1)
