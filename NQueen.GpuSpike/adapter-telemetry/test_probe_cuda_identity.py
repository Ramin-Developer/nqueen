import ctypes
import unittest
from unittest import mock

import probe_cuda_identity as probe


UUID_BYTES = bytes.fromhex('00112233445566778899aabbccddeeff')
LUID_BYTES = bytes.fromhex('78563412efcdab90')
IDENTITY = {'uuid': 'GPU-00112233-4455-6677-8899-aabbccddeeff',
            'pci': '00000000:01:00.0', 'luid': '0x90abcdef_0x12345678', 'physical': 0}
CUDA = {'uuid': IDENTITY['uuid'], 'luid': IDENTITY['luid'], 'nodeMask': 1}


class Function:
    def __init__(self, name, action):
        self.__name__ = name
        self.action = action

    def __call__(self, *args):
        return self.action(*args)


def driver(count=1, mask=1, init_status=0):
    result = mock.Mock()
    result.cuInit = Function('cuInit', lambda flags: init_status)
    result.cuDeviceGetCount = Function('cuDeviceGetCount',
        lambda out: setattr(ctypes.cast(out, ctypes.POINTER(ctypes.c_int)).contents, 'value', count) or 0)
    result.cuDeviceGet = Function('cuDeviceGet',
        lambda out, ordinal: setattr(ctypes.cast(out, ctypes.POINTER(ctypes.c_int)).contents, 'value', ordinal) or 0)
    result.cuDeviceGetUuid = Function('cuDeviceGetUuid', lambda out, dev: ctypes.memmove(out, UUID_BYTES, 16) and 0)
    def get_luid(out, node, dev):
        ctypes.memmove(out, LUID_BYTES, 8)
        ctypes.cast(node, ctypes.POINTER(ctypes.c_uint)).contents.value = mask
        return 0
    result.cuDeviceGetLuid = Function('cuDeviceGetLuid', get_luid)
    return result


class CudaIdentityTests(unittest.TestCase):
    def test_driver_bytes_and_match(self):
        actual = probe.cuda_identity(driver())
        self.assertEqual(CUDA, actual)
        self.assertEqual('CUDA_DXGI_IDENTITY_MATCH', probe.compare(IDENTITY, actual, IDENTITY)['outcome'])

    def test_rejects_cuda_failures_and_ambiguous_devices(self):
        for fake in (driver(count=0), driver(count=2), driver(mask=0), driver(init_status=3)):
            with self.subTest(fake=fake), self.assertRaises(ValueError):
                probe.cuda_identity(fake)

    def test_rejects_changed_or_missing_identity(self):
        for key in IDENTITY:
            changed = dict(IDENTITY)
            del changed[key]
            with self.subTest(missing=key), self.assertRaises(ValueError):
                probe.compare(IDENTITY, CUDA, changed)
            changed = dict(IDENTITY)
            changed[key] = 'changed'
            with self.subTest(changed=key), self.assertRaises(ValueError):
                probe.compare(IDENTITY, CUDA, changed)

    def test_rejects_mismatched_cuda_uuid_or_luid(self):
        for key in ('uuid', 'luid'):
            changed = dict(CUDA)
            changed[key] = 'different'
            with self.subTest(key=key), self.assertRaises(ValueError):
                probe.compare(IDENTITY, changed, IDENTITY)

    def test_rejects_empty_or_invalid_adapter_fields(self):
        for key, value in (('uuid', ''), ('pci', ''), ('luid', ''), ('physical', True), ('physical', 1)):
            changed = dict(IDENTITY)
            changed[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                probe.compare(changed, CUDA, changed)

    def test_match_does_not_authorize_gpu_work(self):
        self.assertIn('does not validate', probe.compare(IDENTITY, CUDA, IDENTITY)['note'])


if __name__ == '__main__':
    unittest.main()
