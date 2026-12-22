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


def driver(count=1, mask=1, init_status=0, uuid_bytes=UUID_BYTES, luid_bytes=LUID_BYTES):
    result = mock.Mock()
    result.cuInit = Function('cuInit', lambda flags: init_status)
    result.cuDeviceGetCount = Function('cuDeviceGetCount',
        lambda out: setattr(ctypes.cast(out, ctypes.POINTER(ctypes.c_int)).contents, 'value', count) or 0)
    result.cuDeviceGet = Function('cuDeviceGet',
        lambda out, ordinal: setattr(ctypes.cast(out, ctypes.POINTER(ctypes.c_int)).contents, 'value', ordinal) or 0)
    result.cuDeviceGetUuid = Function('cuDeviceGetUuid', lambda out, dev: ctypes.memmove(out, uuid_bytes, 16) and 0)
    def get_luid(out, node, dev):
        ctypes.memmove(out, luid_bytes, 8)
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
        for name in ('cuDeviceGetCount', 'cuDeviceGet', 'cuDeviceGetUuid', 'cuDeviceGetLuid'):
            fake = driver()
            setattr(fake, name, Function(name, lambda *args: 999))
            with self.subTest(function=name), self.assertRaisesRegex(ValueError, name):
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
        for key, value in (('uuid', 'GPU-00112233-4455-6677-8899-aabbccddee00'),
                           ('luid', '0x90abcdef_0x12345679')):
            changed = dict(CUDA)
            changed[key] = value
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, 'do not match'):
                probe.compare(IDENTITY, changed, IDENTITY)

    def test_rejects_empty_or_invalid_adapter_fields(self):
        for key, value in (('uuid', ''), ('pci', ''), ('luid', ''), ('physical', True), ('physical', 1)):
            changed = dict(IDENTITY)
            changed[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                probe.compare(changed, CUDA, changed)

    def test_rejects_nil_cuda_driver_identifiers(self):
        for fake in (driver(uuid_bytes=bytes(16)), driver(luid_bytes=bytes(8))):
            with self.subTest(fake=fake), self.assertRaises(ValueError):
                probe.cuda_identity(fake)

    def test_rejects_matching_invalid_uuid_and_luid(self):
        invalid = {
            'uuid': ('GPU-00000000-0000-0000-0000-000000000000', 'not-a-uuid',
                     'GPU-00112233445566778899aabbccddeeff', ' GPU-' + IDENTITY['uuid'][4:]),
            'luid': ('0x00000000_0x00000000', 'not-a-luid', '0x90abcdef_0x1234567',
                     '0x90abcdef-0x12345678'),
        }
        for key, values in invalid.items():
            for value in values:
                adapter = {**IDENTITY, key: value}
                cuda = {**CUDA, key: value}
                with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                    probe.compare(adapter, cuda, adapter)

    def test_rejects_invalid_cuda_node_mask_and_adapter_filter(self):
        for mask in (0, -1, True, 1.0, None, 2 ** 32):
            with self.subTest(mask=mask), self.assertRaises(ValueError):
                probe.compare(IDENTITY, {**CUDA, 'nodeMask': mask}, IDENTITY)
        for physical in (False, 0.0, None):
            adapter = {**IDENTITY, 'physical': physical}
            with self.subTest(physical=physical), self.assertRaises(ValueError):
                probe.compare(adapter, CUDA, adapter)
            with self.subTest(after_physical=physical), self.assertRaises(ValueError):
                probe.compare(IDENTITY, CUDA, adapter)

    def test_identifiers_accept_case_and_optional_gpu_prefix(self):
        cuda = {**CUDA, 'uuid': IDENTITY['uuid'][4:].upper(), 'luid': IDENTITY['luid'].upper()}
        self.assertEqual('CUDA_DXGI_IDENTITY_MATCH', probe.compare(IDENTITY, cuda, IDENTITY)['outcome'])
        for luid in ('0x00000000_0x00000001', '0x00000001_0x00000000'):
            adapter = {**IDENTITY, 'luid': luid}
            with self.subTest(luid=luid):
                self.assertEqual('CUDA_DXGI_IDENTITY_MATCH',
                                 probe.compare(adapter, {**CUDA, 'luid': luid}, adapter)['outcome'])

    def test_match_does_not_authorize_gpu_work(self):
        self.assertIn('does not validate', probe.compare(IDENTITY, CUDA, IDENTITY)['note'])


if __name__ == '__main__':
    unittest.main()
