"""Synthetic-only state model for the proposed one-launch diagnostic.

This module has no GPU, process, command, filesystem, or telemetry interface.
Every transition records synthetic protocol events only.
"""

from dataclasses import dataclass
from enum import Enum, auto
import re


VALUE_COUNT = 32
SENTINEL = 0xDEADBEEF
EXPECTED_VALUES = tuple(3 * index + 7 for index in range(VALUE_COUNT))

if len(EXPECTED_VALUES) != VALUE_COUNT or SENTINEL in EXPECTED_VALUES:
    raise RuntimeError("synthetic sentinel must not overlap expected values")


class State(Enum):
    NEW = auto()
    PREPARED = auto()
    IDENTITY_BOUND = auto()
    READY = auto()
    LAUNCH_RECORDED = auto()
    SYNCHRONIZED = auto()
    READBACK_RECORDED = auto()
    COMPLETE = auto()
    FAILED = auto()


class ProtocolError(RuntimeError):
    """An invalid transition or synthetic input; the protocol fails closed."""


@dataclass(frozen=True)
class DeviceIdentity:
    uuid: str
    luid: str


@dataclass(frozen=True)
class IdentityEvidence:
    cuda: DeviceIdentity
    nvidia_uuid: str
    dxgi_luid: str
    selected_device: DeviceIdentity


@dataclass(frozen=True)
class SyntheticResult:
    values: tuple[int, ...]
    evidence_kind: str = "synthetic"
    assessment: str = "inconclusive"
    authorization: str = "not-authorized"


class OneLaunchProtocol:
    """Pure state machine; methods only accept and record supplied synthetic data."""

    def __init__(self) -> None:
        self._state = State.NEW
        self._failure_reason: str | None = None
        self._launch_attempts = 0
        self._result: SyntheticResult | None = None

    @property
    def state(self) -> State:
        return self._state

    @property
    def failure_reason(self) -> str | None:
        return self._failure_reason

    @property
    def launch_attempts(self) -> int:
        return self._launch_attempts

    @property
    def result_value(self) -> SyntheticResult | None:
        return self._result

    def prepare(self, host_values: tuple[int, ...] | list[int]) -> None:
        self._require(State.NEW, "prepare")
        if (type(host_values) not in (tuple, list)
                or len(host_values) != VALUE_COUNT
                or any(type(value) is not int or value != SENTINEL for value in host_values)):
            self._fail("preparation requires exactly 32 integer sentinel values")
        self._state = State.PREPARED

    def bind_identity(self, evidence: IdentityEvidence) -> None:
        self._require(State.PREPARED, "bind identity")
        if type(evidence) is not IdentityEvidence:
            self._fail("identity evidence is missing or malformed")

        if (type(evidence.cuda) is not DeviceIdentity
                or type(evidence.selected_device) is not DeviceIdentity):
            self._fail("identity evidence is missing or malformed")

        def normalize_uuid(value: str) -> str:
            if (type(value) is not str
                    or re.fullmatch(r"(?:GPU-)?[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}",
                                    value, re.IGNORECASE | re.ASCII) is None):
                self._fail("identity UUID is missing or malformed")
            normalized = value.lower().removeprefix("gpu-")
            if normalized == "00000000-0000-0000-0000-000000000000":
                self._fail("identity UUID is nil")
            return normalized

        def normalize_luid(value: str) -> str:
            if (type(value) is not str
                    or re.fullmatch(r"0x[0-9a-f]{8}_0x[0-9a-f]{8}", value,
                                    re.IGNORECASE | re.ASCII) is None):
                self._fail("identity LUID is missing or malformed")
            normalized = value.lower()
            if normalized == "0x00000000_0x00000000":
                self._fail("identity LUID is zero")
            return normalized

        cuda_uuid = normalize_uuid(evidence.cuda.uuid)
        nvidia_uuid = normalize_uuid(evidence.nvidia_uuid)
        selected_uuid = normalize_uuid(evidence.selected_device.uuid)
        cuda_luid = normalize_luid(evidence.cuda.luid)
        dxgi_luid = normalize_luid(evidence.dxgi_luid)
        selected_luid = normalize_luid(evidence.selected_device.luid)
        if cuda_uuid != nvidia_uuid or cuda_uuid != selected_uuid:
            self._fail("CUDA, NVIDIA, and selected-device UUIDs do not match")
        if cuda_luid != dxgi_luid or cuda_luid != selected_luid:
            self._fail("CUDA, DXGI, and selected-device LUIDs do not match")
        self._state = State.IDENTITY_BOUND

    def mark_ready(self) -> None:
        self._require(State.IDENTITY_BOUND, "mark ready")
        self._state = State.READY

    def record_launch_attempt(self) -> None:
        """Record the one synthetic launch event; this does not launch anything."""
        self._require(State.READY, "record launch")
        if self._launch_attempts != 0:
            self._fail("a launch attempt was already recorded")
        self._launch_attempts = 1
        self._state = State.LAUNCH_RECORDED

    def record_synchronized(self) -> None:
        self._require(State.LAUNCH_RECORDED, "record synchronization")
        self._state = State.SYNCHRONIZED

    def record_readback(self, values: tuple[int, ...] | list[int]) -> None:
        self._require(State.SYNCHRONIZED, "record readback")
        if (type(values) not in (tuple, list)
                or len(values) != VALUE_COUNT
                or any(type(value) is not int for value in values)
                or tuple(values) != EXPECTED_VALUES):
            self._fail("readback does not match the 32 expected synthetic values")
        self._state = State.READBACK_RECORDED

    def finish(self) -> SyntheticResult:
        self._require(State.READBACK_RECORDED, "finish")
        self._result = SyntheticResult(EXPECTED_VALUES)
        self._state = State.COMPLETE
        return self._result

    def timeout(self) -> None:
        self._fail("timeout")

    def cancel(self) -> None:
        self._fail("cancelled")

    def _require(self, expected: State, action: str) -> None:
        if self.state is State.FAILED:
            raise ProtocolError("protocol is permanently failed")
        if self.state is State.COMPLETE:
            raise ProtocolError("protocol is already complete")
        if self.state is not expected:
            self._fail(f"out-of-order or duplicate {action} in {self.state.name}")

    def _fail(self, reason: str) -> None:
        if self.state is State.FAILED:
            raise ProtocolError("protocol is permanently failed")
        if self.state is State.COMPLETE:
            raise ProtocolError("protocol is already complete")
        self._failure_reason = reason
        self._state = State.FAILED
        raise ProtocolError(reason)
