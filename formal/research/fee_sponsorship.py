"""Offline candidate for one SmartAccount's fee reservations over a whole block."""

from dataclasses import dataclass, replace
from hashlib import new, sha256
from struct import Struct

MAX_FEE = 2**63 - 1
MAX_U32 = 2**32 - 1
MAX_AMOUNT = 2**255 - 1
TERMS_HEADER = Struct("<BIIQQI")
ASSET_LIMITS = Struct("<20s32s32s")
BOOTSTRAP_CALL = b"\x11\xc0\x1f\x0c\x10bootstrapAccount\x0c\x14"
CONTRACT_CALL = b"\x41" + sha256(b"System.Contract.Call").digest()[:4]
PUBLIC_INVOCATION = b"\x0c\x01\x05"  # Minimal push of one fee-only proof byte


def _number(n: int, maximum: int, minimum: int = 0) -> None:
    if type(n) is not int or not minimum <= n <= maximum:
        raise ValueError(f"Expected an integer in [{minimum}, {maximum}]")


def _identifier(raw: bytes, length: int) -> None:
    if type(raw) is not bytes or len(raw) != length or (length == 20 and not any(raw)):
        raise ValueError(f"Invalid {length}-byte identifier")


def _proxy(core: bytes, account_id: bytes) -> bytes:
    script = (b"\x0c\x14" + account_id + b"\x12\xc0\x15\x0c\x06verify\x0c\x14"
              + core + CONTRACT_CALL)
    return new("ripemd160", sha256(script).digest()).digest()


def _push_amount(value: int) -> bytes:
    """The plan bounds have already established a positive signed NeoVM integer."""
    if value <= 16:
        return bytes([0x10 + value])
    width = (value.bit_length() + 8) // 8  # One extra sign bit.
    opcode = (width - 1).bit_length()  # Integer pushes use 1, 2, 4, 8, 16 or 32 bytes.
    return bytes([opcode]) + value.to_bytes(1 << opcode, "little", signed=True)


@dataclass(frozen=True, slots=True)
class Terms:
    """The externally authorized admin transaction commits to all these limits."""
    admin_tx: bytes
    root: bytes | None
    start: int
    end: int
    cap: int
    budget: int
    success_limit: int
    token: bytes | None = None
    minimum: int | None = None
    maximum: int | None = None

    def check(self) -> None:
        _identifier(self.admin_tx, 32)
        if self.root is not None:
            _identifier(self.root, 32)
        _number(self.start, MAX_U32)
        _number(self.end, MAX_U32, self.start)
        _number(self.cap, MAX_FEE, 1)
        _number(self.budget, MAX_FEE, 1)
        _number(self.success_limit, MAX_U32, 1)
        if self.token is None:
            if self.minimum is not None or self.maximum is not None:
                raise ValueError("Opening-only plans have no asset limits")
        else:
            _identifier(self.token, 20)
            _number(self.minimum, MAX_AMOUNT, 1)
            _number(self.maximum, MAX_AMOUNT, self.minimum)

    def to_wire(self) -> bytes:
        self.check()
        if self.root is not None:
            raise ValueError("Membership research plans have no public wire encoding")
        header = TERMS_HEADER.pack(int(self.token is not None), self.start, self.end,
                                   self.cap, self.budget, self.success_limit)
        if self.token is None:
            return header
        return header + ASSET_LIMITS.pack(self.token, self.minimum.to_bytes(32, "little"),
                                          self.maximum.to_bytes(32, "little"))

    @classmethod
    def from_wire(cls, admin_tx: bytes, raw: bytes) -> "Terms":
        if type(raw) is not bytes or not raw or raw[0] not in (0, 1):
            raise ValueError("Expected public plan mode 0 or 1")
        if len(raw) != TERMS_HEADER.size + raw[0] * ASSET_LIMITS.size:
            raise ValueError("Public plan length does not match its mode")
        mode, *limits = TERMS_HEADER.unpack_from(raw)
        if mode:
            token, low, high = ASSET_LIMITS.unpack_from(raw, TERMS_HEADER.size)
            terms = cls(admin_tx, None, *limits, token, int.from_bytes(low, "little"),
                        int.from_bytes(high, "little"))
        else:
            terms = cls(admin_tx, None, *limits)
        terms.check()
        return terms


@dataclass(frozen=True, slots=True)
class Plan:
    plan_id: bytes
    terms: Terms
    remaining: int
    beneficiaries: frozenset[bytes] = frozenset()


@dataclass(frozen=True, slots=True)
class Sponsor:
    network: int
    core: bytes
    account_id: bytes
    epoch: int
    roster_gen: int
    gas: int
    plan: Plan | None = None

    def __post_init__(self):
        _number(self.network, MAX_U32)
        _identifier(self.core, 20)
        _identifier(self.account_id, 20)
        _number(self.epoch, 2**64 - 1, 1)
        _number(self.roster_gen, 2**64 - 1)
        if type(self.gas) is not int or self.gas < 0:
            raise ValueError("Invalid GAS balance")

    def plan_id(self, admin_tx: bytes) -> bytes:
        _identifier(admin_tx, 32)
        return sha256(b"NeoSA/FeePlan\x01" + self.network.to_bytes(4, "little")
                      + self.core + self.account_id + self.epoch.to_bytes(8, "big")
                      + self.roster_gen.to_bytes(8, "big") + admin_tx).digest()

    def install(self, terms: Terms, height: int) -> "Sponsor":
        terms.check()
        _number(height, MAX_U32)
        if terms.end <= height:
            raise ValueError("A management call must allow a later block to use its plan")
        return replace(self, plan=Plan(self.plan_id(terms.admin_tx), terms, terms.budget))


@dataclass(frozen=True, slots=True)
class Opening:
    """Projection of a signed transaction with independently verified witness inputs."""
    script: bytes
    account_id: bytes
    valid_until: int
    version: int
    attribute_count: int
    signers: tuple[tuple[bytes, int], ...]
    tag: int
    scheme: int
    active: bool
    key_hash: bytes
    signatures_verified: bool
    new_account: bool
    eligibility: tuple[bytes, bytes] | None  # Verified (eligibility root, new account ID)
    amount: int | None = None
    public_invocation: bytes | None = None  # Only public plans use the fixed invocation

    def _check_signers(self, parent: Sponsor, proxy: bytes) -> None:
        payer = _proxy(parent.core, parent.account_id)
        count = 2 if self.amount is None else 3
        if type(self.signers) is not tuple or len(self.signers) != count:
            raise ValueError("Signer count must match the opening template")
        for entry in self.signers:
            if type(entry) is not tuple or len(entry) != 2:
                raise ValueError("Expected a signer address and scope")
            _identifier(entry[0], 20)
            _number(entry[1], 255)
        if self.signers[:2] != ((payer, 0), (proxy, 1)) or payer == proxy:
            raise ValueError("Expected the fee payer (None) and a distinct new proxy (CalledByEntry)")
        if count == 3:
            source, scope = self.signers[2]
            if scope != 1 or source in (payer, proxy):
                raise ValueError("Expected a distinct transfer source with CalledByEntry")

    def check(self, plan: Plan, height: int, parent: Sponsor) -> None:
        _identifier(self.account_id, 20)
        _identifier(self.key_hash, 32)
        _number(self.valid_until, MAX_U32)
        if self.signatures_verified is not True:
            raise ValueError("All other signatures are required")
        _number(self.version, 0)
        _number(self.attribute_count, 0)
        _number(self.tag, 1, 1)
        _number(self.scheme, 255)
        if self.scheme not in (3, 4, 8, 9):
            raise ValueError("Opening requires an Iara post-quantum scheme")
        proxy = _proxy(parent.core, self.account_id)
        self._check_signers(parent, proxy)
        if self.active is not True or self.new_account is not True:
            raise ValueError("Expected a new single-key active post-quantum opening")
        if plan.terms.root is None:
            if self.public_invocation != PUBLIC_INVOCATION or self.eligibility is not None:
                raise ValueError("A public plan requires only the canonical fee-only invocation")
        elif self.public_invocation is not None or self.eligibility != (plan.terms.root, self.account_id):
            raise ValueError("A verified membership must match the plan root and account")
        if not plan.terms.start <= height <= self.valid_until <= plan.terms.end:
            raise ValueError("Outside the approved inclusion window")
        prefix = b"\x0c\x14" + self.account_id + BOOTSTRAP_CALL + parent.core + CONTRACT_CALL
        signed = prefix + b"\x0c\x20" + plan.plan_id + b"\x45"
        if self.amount is not None:
            terms = plan.terms
            if terms.token is None:
                raise ValueError("Migration requires a mode 1 plan")
            _number(self.amount, terms.maximum, terms.minimum)
            source, _ = self.signers[2]
            signed += (b"\x0b" + _push_amount(self.amount) + b"\x0c\x14" + proxy
                       + b"\x0c\x14" + source + b"\x14\xc0\x1f\x0c\x08transfer\x0c\x14"
                       + terms.token + CONTRACT_CALL + b"\x39")
        if type(self.script) is not bytes or self.script != signed:
            raise ValueError("Script must exactly match the signed opening, plan and optional transfer")


@dataclass(frozen=True, slots=True)
class AccountCreated:
    core: bytes
    account_id: bytes
    proxy: bytes
    scheme: int
    key_hash: bytes


@dataclass(frozen=True, slots=True)
class Transfer:
    token: bytes
    source: bytes
    destination: bytes
    amount: int


@dataclass(frozen=True, slots=True)
class OpeningResult:
    """Evidence from trial execution in block order, with no transfer fields for plain openings."""
    halted: bool
    created: AccountCreated | None
    transfer_returned: bool | None = None
    transfers: tuple[Transfer, ...] | None = None

    def check(self, opening: Opening, core: bytes, terms: Terms) -> None:
        proxy = _proxy(core, opening.account_id)
        expected = AccountCreated(core, opening.account_id, proxy, opening.scheme, opening.key_hash)
        if self.halted is not True or self.created != expected:
            raise ValueError("Sponsored opening must HALT and create the expected account")
        if opening.amount is None:
            if self.transfer_returned is not None or self.transfers is not None:
                raise ValueError("Unexpected transfer receipt for a plain opening")
            return
        event = Transfer(terms.token, opening.signers[2][0], proxy, opening.amount)
        if (self.transfer_returned is not True or type(self.transfers) is not tuple
                or not any(item == event and type(item.amount) is int for item in self.transfers)):
            raise ValueError("Migration requires true and a matching Transfer event")


@dataclass(frozen=True, slots=True)
class Revoke:
    """An externally authorized revocation."""


@dataclass(frozen=True, slots=True)
class Authority:
    epoch: int
    roster_gen: int


@dataclass(frozen=True, slots=True)
class Payment:
    """An ordinary row has no opening. Only ordinary rows may administer a plan."""
    system_fee: int
    network_fee: int
    opening: Opening | None = None
    change: Terms | Revoke | Authority | None = None


def charge_block(parent: Sponsor, height: int, rows: tuple[Payment, ...]) -> Sponsor:
    """Return provisional reservations only. Commit exclusively through apply_block."""
    _number(height, MAX_U32)
    plan = parent.plan
    if plan is not None and (height > plan.terms.end or plan.plan_id != parent.plan_id(plan.terms.admin_tx)):
        plan = None
    gas = parent.gas
    sponsored = 0
    pending: set[bytes] = set()
    for tx in rows:
        _number(tx.system_fee, MAX_FEE)
        _number(tx.network_fee, MAX_FEE)
        fee = tx.system_fee + tx.network_fee
        _number(fee, MAX_FEE, 1)
        gas -= fee
        if gas < 0:
            raise ValueError("All sender fees must fit the parent's GAS balance")
        if tx.opening is None:
            continue
        if plan is None or tx.change is not None:
            raise ValueError("A fee-only opening needs an existing plan and no admin action")
        tx.opening.check(plan, height, parent)
        account = tx.opening.account_id
        if account in plan.beneficiaries or account in pending:
            raise ValueError("Account already sponsored or reserved in this block")
        pending.add(account)
        if len(plan.beneficiaries) + len(pending) > plan.terms.success_limit:
            raise ValueError("Plan sponsorship limit exceeded")
        sponsored += fee
        if fee > plan.terms.cap or sponsored > plan.remaining:
            raise ValueError("Per-transaction cap or aggregate budget exceeded")
    if plan is not None and pending:
        plan = replace(plan, remaining=plan.remaining - sponsored, beneficiaries=plan.beneficiaries | pending)
    return replace(parent, gas=gas, plan=plan)


def apply_block(parent: Sponsor, height: int, rows: tuple[Payment, ...],
                results: tuple[bool | OpeningResult, ...]) -> Sponsor:
    """Reject the entire candidate on any failed sponsorship. Ordinary FAULTs still pay."""
    state = charge_block(parent, height, rows)
    for tx, result in zip(rows, results, strict=True):
        if tx.opening is not None:
            if not isinstance(result, OpeningResult):
                raise ValueError("Missing sponsored opening result")
            # Admission fixed the terms at the parent, even if an earlier call revoked the plan.
            result.check(tx.opening, parent.core, parent.plan.terms)
            continue
        if type(result) is not bool:
            raise ValueError("Expected a HALT or FAULT result for an ordinary transaction")
        change = tx.change
        if not result or change is None:
            continue
        if isinstance(change, Terms):
            state = state.install(change, height)
        elif isinstance(change, Revoke):
            state = replace(state, plan=None)
        elif isinstance(change, Authority):
            state = replace(state, epoch=change.epoch, roster_gen=change.roster_gen, plan=None)
        else:
            raise ValueError("Unknown administration action")
    return state
