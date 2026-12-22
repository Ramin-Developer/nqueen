from dataclasses import replace
import sys
from pathlib import Path
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parent))

from one_launch_control import (
    EXPECTED_VALUES,
    SENTINEL,
    VALUE_COUNT,
    DeviceIdentity,
    IdentityEvidence,
    OneLaunchProtocol,
    ProtocolError,
    State,
)


UUID = "6f9619ff-8b86-d011-b42d-00cf4fc964ff"
LUID = "0x0102abcd_0x05060708"


class OneLaunchProtocolTests(unittest.TestCase):
    def make_identity(self):
        return IdentityEvidence(
            cuda=DeviceIdentity(UUID, LUID),
            nvidia_uuid=UUID,
            dxgi_luid=LUID,
            selected_device=DeviceIdentity(UUID, LUID),
        )

    def prepared(self):
        protocol = OneLaunchProtocol()
        protocol.prepare([SENTINEL] * VALUE_COUNT)
        return protocol

    def ready(self):
        protocol = self.prepared()
        protocol.bind_identity(self.make_identity())
        protocol.mark_ready()
        return protocol

    def launched(self):
        protocol = self.ready()
        protocol.record_launch_attempt()
        return protocol

    def synchronized(self):
        protocol = self.launched()
        protocol.record_synchronized()
        return protocol

    def test_complete_ordered_synthetic_protocol(self):
        protocol = self.ready()
        protocol.record_launch_attempt()
        self.assertEqual(1, protocol.launch_attempts)
        protocol.record_synchronized()
        protocol.record_readback(EXPECTED_VALUES)
        result = protocol.finish()

        self.assertEqual(State.COMPLETE, protocol.state)
        self.assertEqual(EXPECTED_VALUES, result.values)
        self.assertEqual((7, 100), (result.values[0], result.values[-1]))
        self.assertEqual("synthetic", result.evidence_kind)
        self.assertEqual("inconclusive", result.assessment)
        self.assertEqual("not-authorized", result.authorization)
        self.assertEqual(result, protocol.result_value)

    def test_fixed_values_and_sentinel_are_exact_and_disjoint(self):
        self.assertEqual(tuple(3 * index + 7 for index in range(32)), EXPECTED_VALUES)
        self.assertEqual(32, len(EXPECTED_VALUES))
        self.assertNotIn(SENTINEL, EXPECTED_VALUES)

    def test_state_is_read_only_to_callers(self):
        protocol = OneLaunchProtocol()
        with self.assertRaises(AttributeError):
            protocol.state = State.READY
        with self.assertRaises(AttributeError):
            protocol.failure_reason = "fake success"
        self.assertEqual(State.NEW, protocol.state)
        self.assertIsNone(protocol.failure_reason)

    def test_prepare_rejects_wrong_length_or_non_sentinel_and_fails_permanently(self):
        for host_values in (None, [], [SENTINEL] * 31, [SENTINEL] * 33,
                            [SENTINEL] * 31 + [0], [SENTINEL] * 31 + [True]):
            with self.subTest(host_values=host_values):
                protocol = OneLaunchProtocol()
                with self.assertRaises(ProtocolError):
                    protocol.prepare(host_values)
                self.assertEqual(State.FAILED, protocol.state)
                with self.assertRaisesRegex(ProtocolError, "permanently failed"):
                    protocol.prepare([SENTINEL] * VALUE_COUNT)

    def test_prepare_is_required_before_identity_binding(self):
        protocol = OneLaunchProtocol()
        with self.assertRaises(ProtocolError):
            protocol.bind_identity(self.make_identity())
        self.assertEqual(State.FAILED, protocol.state)

    def evidence_with(self, source, value):
        evidence = self.make_identity()
        if source == "cuda_uuid":
            return replace(evidence, cuda=replace(evidence.cuda, uuid=value))
        if source == "cuda_luid":
            return replace(evidence, cuda=replace(evidence.cuda, luid=value))
        if source == "selected_uuid":
            return replace(evidence, selected_device=replace(evidence.selected_device, uuid=value))
        if source == "selected_luid":
            return replace(evidence, selected_device=replace(evidence.selected_device, luid=value))
        return replace(evidence, **{source: value})

    def test_identity_binding_requires_matching_uuid_and_luid_for_all_sources(self):
        for source in ("cuda_uuid", "nvidia_uuid", "selected_uuid"):
            with self.subTest(source=source):
                protocol = self.prepared()
                with self.assertRaisesRegex(ProtocolError, "UUIDs do not match"):
                    protocol.bind_identity(self.evidence_with(source, "00000000-0000-0000-0000-000000000001"))
                self.assertEqual(State.FAILED, protocol.state)
                with self.assertRaisesRegex(ProtocolError, "permanently failed"):
                    protocol.bind_identity(self.make_identity())
        for source in ("cuda_luid", "dxgi_luid", "selected_luid"):
            with self.subTest(source=source):
                protocol = self.prepared()
                with self.assertRaisesRegex(ProtocolError, "LUIDs do not match"):
                    protocol.bind_identity(self.evidence_with(source, "0x00000000_0x00000001"))
                self.assertEqual(State.FAILED, protocol.state)

    def test_uuid_validation_for_every_source(self):
        invalid = (None, True, "", "not-a-uuid", UUID.replace("-", ""),
                   "{" + UUID + "}", " GPU-" + UUID, "GPU-" + UUID + " ",
                   "GPU-GPU-" + UUID, "00000000-0000-0000-0000-000000000000",
                   "GPU-00000000-0000-0000-0000-000000000000")
        for source in ("cuda_uuid", "nvidia_uuid", "selected_uuid"):
            for value in invalid:
                with self.subTest(source=source, value=value):
                    protocol = self.prepared()
                    with self.assertRaisesRegex(ProtocolError, "UUID"):
                        protocol.bind_identity(self.evidence_with(source, value))
                    self.assertEqual(State.FAILED, protocol.state)

    def test_luid_validation_for_every_source(self):
        invalid = (None, True, "", "0102030405060708", "0x102abcd_0x05060708",
                   "0x0102abcd_05060708", "0x0102abcd-0x05060708",
                   "0x0102abcz_0x05060708", " 0x0102abcd_0x05060708",
                   "0x0102abcd_0x05060708 ", "0x00000000_0x00000000")
        for source in ("cuda_luid", "dxgi_luid", "selected_luid"):
            for value in invalid:
                with self.subTest(source=source, value=value):
                    protocol = self.prepared()
                    with self.assertRaisesRegex(ProtocolError, "LUID"):
                        protocol.bind_identity(self.evidence_with(source, value))
                    self.assertEqual(State.FAILED, protocol.state)

    def test_identity_normalizes_case_and_optional_uuid_prefix(self):
        evidence = IdentityEvidence(
            cuda=DeviceIdentity("GPU-" + UUID.upper(), LUID.upper()),
            nvidia_uuid="gpu-" + UUID.lower(),
            dxgi_luid=LUID.lower(),
            selected_device=DeviceIdentity(UUID.upper(), "0x0102ABCD_0x05060708"),
        )
        protocol = self.prepared()
        protocol.bind_identity(evidence)
        self.assertEqual(State.IDENTITY_BOUND, protocol.state)
        protocol.mark_ready()
        protocol.record_launch_attempt()
        protocol.record_synchronized()
        protocol.record_readback(EXPECTED_VALUES)
        result = protocol.finish()
        self.assertEqual(("synthetic", "inconclusive", "not-authorized"),
                         (result.evidence_kind, result.assessment, result.authorization))

    def test_luid_with_one_zero_half_is_valid(self):
        for luid in ("0x00000000_0x00000001", "0x00000001_0x00000000"):
            with self.subTest(luid=luid):
                evidence = IdentityEvidence(DeviceIdentity(UUID, luid), UUID, luid,
                                            DeviceIdentity(UUID, luid))
                protocol = self.prepared()
                protocol.bind_identity(evidence)
                self.assertEqual(State.IDENTITY_BOUND, protocol.state)

    def test_identity_evidence_must_have_expected_shape(self):
        for evidence in (None, object(), replace(self.make_identity(), cuda=None),
                         replace(self.make_identity(), selected_device=True),
                         replace(self.make_identity(), dxgi_luid=DeviceIdentity(UUID, LUID))):
            with self.subTest(evidence=evidence):
                protocol = self.prepared()
                with self.assertRaises(ProtocolError):
                    protocol.bind_identity(evidence)
                self.assertEqual(State.FAILED, protocol.state)

    def test_ready_and_launch_cannot_precede_identity_binding(self):
        for action in ("mark_ready", "record_launch_attempt"):
            with self.subTest(action=action):
                protocol = self.prepared()
                with self.assertRaises(ProtocolError):
                    getattr(protocol, action)()
                self.assertEqual(State.FAILED, protocol.state)

    def test_launch_synchronization_readback_and_result_order_is_enforced(self):
        cases = (
            (OneLaunchProtocol(), "record_synchronized"),
            (self.ready(), "record_synchronized"),
            (self.launched(), "record_readback", EXPECTED_VALUES),
            (self.synchronized(), "finish"),
        )
        for case in cases:
            protocol, action, *args = case
            with self.subTest(state=protocol.state, action=action):
                with self.assertRaises(ProtocolError):
                    getattr(protocol, action)(*args)
                self.assertEqual(State.FAILED, protocol.state)

    def test_duplicate_transitions_fail_permanently(self):
        protocol = OneLaunchProtocol()
        protocol.prepare([SENTINEL] * VALUE_COUNT)
        with self.assertRaises(ProtocolError):
            protocol.prepare([SENTINEL] * VALUE_COUNT)
        self.assertEqual(State.FAILED, protocol.state)

        protocol = self.prepared()
        evidence = self.make_identity()
        protocol.bind_identity(evidence)
        with self.assertRaises(ProtocolError):
            protocol.bind_identity(evidence)
        self.assertEqual(State.FAILED, protocol.state)

        protocol = self.ready()
        with self.assertRaises(ProtocolError):
            protocol.mark_ready()
        self.assertEqual(State.FAILED, protocol.state)
        self.assertEqual(0, protocol.launch_attempts)

        protocol = self.launched()
        with self.assertRaises(ProtocolError):
            protocol.record_launch_attempt()
        self.assertEqual(State.FAILED, protocol.state)
        self.assertEqual(1, protocol.launch_attempts)

        protocol = self.synchronized()
        with self.assertRaises(ProtocolError):
            protocol.record_synchronized()
        self.assertEqual(State.FAILED, protocol.state)

        protocol = self.synchronized()
        protocol.record_readback(EXPECTED_VALUES)
        with self.assertRaises(ProtocolError):
            protocol.record_readback(EXPECTED_VALUES)
        self.assertEqual(State.FAILED, protocol.state)

    def test_readback_mismatch_or_wrong_shape_fails_permanently(self):
        wrong_values = list(EXPECTED_VALUES)
        wrong_values[17] += 1
        for values in (None, [*EXPECTED_VALUES, 999], EXPECTED_VALUES[:-1], wrong_values,
                       list(EXPECTED_VALUES[:10]) + [True] + list(EXPECTED_VALUES[11:])):
            with self.subTest(values=values):
                protocol = self.synchronized()
                with self.assertRaises(ProtocolError):
                    protocol.record_readback(values)
                self.assertEqual(State.FAILED, protocol.state)
                self.assertEqual(1, protocol.launch_attempts)

    def test_timeout_and_cancellation_are_terminal_without_retry(self):
        for method, reason in (("timeout", "timeout"), ("cancel", "cancelled")):
            with self.subTest(method=method):
                protocol = self.launched()
                with self.assertRaisesRegex(ProtocolError, reason):
                    getattr(protocol, method)()
                self.assertEqual(State.FAILED, protocol.state)
                self.assertEqual(1, protocol.launch_attempts)
                with self.assertRaisesRegex(ProtocolError, "permanently failed"):
                    protocol.record_launch_attempt()
                self.assertEqual(1, protocol.launch_attempts)

    def test_timeout_and_cancellation_can_stop_before_any_launch(self):
        for method in ("timeout", "cancel"):
            with self.subTest(method=method):
                protocol = OneLaunchProtocol()
                with self.assertRaises(ProtocolError):
                    getattr(protocol, method)()
                self.assertEqual(State.FAILED, protocol.state)
                self.assertEqual(0, protocol.launch_attempts)

    def test_completion_is_terminal_and_does_not_change_result(self):
        protocol = self.synchronized()
        protocol.record_readback(EXPECTED_VALUES)
        result = protocol.finish()
        with self.assertRaisesRegex(ProtocolError, "already complete"):
            protocol.record_launch_attempt()
        self.assertEqual(State.COMPLETE, protocol.state)
        self.assertEqual(1, protocol.launch_attempts)
        self.assertEqual(result, protocol.result_value)


if __name__ == "__main__":
    unittest.main(verbosity=2)
