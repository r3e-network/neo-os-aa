"""Offline candidate schedule and quorum model. No ledger or signing operations."""

from dataclasses import dataclass
from enum import Enum, IntEnum, auto
from typing import NamedTuple


class Status(IntEnum):
    INACTIVE = 0
    ACTIVE = 1
    RETIRING = 2


def _height(value: int) -> None:
    if type(value) is not int or not 0 <= value < 2**32:
        raise ValueError("Expected a UInt32 block height")


@dataclass(frozen=True, slots=True)
class Descriptor:
    """Only the per-network visibility and status schedule of one assigned ID."""

    scheme_id: int
    introduced: int
    active: int | None = None
    retiring: int | None = None
    retired: int | None = None

    def __post_init__(self) -> None:
        if type(self.scheme_id) is not int or not 1 <= self.scheme_id <= 255:
            raise ValueError("Scheme ID must be a nonzero byte")
        if self.scheme_id == 5 and self.active is not None:
            raise ValueError("Scheme 05 is permanently reserved")
        _height(self.introduced)
        if self.active is not None:
            _height(self.active)
            if self.active < self.introduced:
                raise ValueError("Activation cannot precede introduction")
        for start, end in ((self.active, self.retiring), (self.retiring, self.retired)):
            if end is not None:
                _height(end)
                if start is None or end <= start:
                    raise ValueError("Each sunset stage needs a strictly earlier prior stage")

    def at(self, height: int) -> Status | None:
        """None means not yet visible. A retired row stays visible as inactive."""
        _height(height)
        if height < self.introduced:
            return None
        if self.active is None or height < self.active:
            return Status.INACTIVE
        if self.retired is not None and height >= self.retired:
            return Status.INACTIVE
        if self.retiring is not None and height >= self.retiring:
            return Status.RETIRING
        return Status.ACTIVE


def registry_at(
    descriptors: tuple[Descriptor, ...], height: int,
) -> tuple[tuple[int, Status], ...]:
    """Produce the visible rows in ascending numeric order for a single height."""
    _height(height)
    if len({row.scheme_id for row in descriptors}) != len(descriptors):
        raise ValueError("A scheme ID cannot be reused")
    return tuple(sorted(
        (row.scheme_id, status)
        for row in descriptors if (status := row.at(height)) is not None
    ))


class Family(Enum):
    """Externally established classification, never inferred from an ID."""

    PQ = auto()
    CLASSIC = auto()
    UNKNOWN = auto()


class Group(Enum):
    PQ = auto()
    CLASSIC = auto()
    OTHER = auto()
    UNAVAILABLE = auto()


def classify(status: Status | None, family: Family) -> Group:
    """Classify an existing credential with a known network verification status."""
    if not isinstance(family, Family) or (status is not None and not isinstance(status, Status)):
        raise ValueError("Expected a family and a known network status or absent row")
    if status is None or status is Status.INACTIVE:
        return Group.UNAVAILABLE
    if status is Status.RETIRING or family is Family.UNKNOWN:
        return Group.OTHER
    return Group.PQ if family is Family.PQ else Group.CLASSIC


class Minimums(NamedTuple):
    pq: int
    classic: int
    other: int


def minimums(m: int, roster: tuple[Group, ...]) -> Minimums | None:
    """Return independent lower bounds on groups in a signature set, or no quorum."""
    if type(m) is not int or not 1 <= m <= len(roster) <= 10:
        raise ValueError("Expected 1 <= M <= N <= 10")
    if not all(isinstance(member, Group) for member in roster):
        raise ValueError("Expected a classified roster")
    eligible = len(roster) - roster.count(Group.UNAVAILABLE)
    if eligible < m:
        return None
    # At most eligible - m signers in any one group can be omitted.
    return Minimums(*(max(0, roster.count(group) - (eligible - m))
                      for group in (Group.PQ, Group.CLASSIC, Group.OTHER)))
