"""Deterministic examples and a finite independent block oracle for the candidate."""

from dataclasses import replace
from hashlib import new, sha256
from itertools import permutations, product
import json
from pathlib import Path
import subprocess
import unittest

from fee_sponsorship import (
    AccountCreated, Authority, Opening, OpeningResult, Payment, Revoke, Sponsor, Terms, Transfer,
    apply_block, charge_block,
)


REPO = Path(__file__).resolve().parents[2]
FIXTURE = json.loads((REPO / "tests/fixtures/sa-registered-key.json").read_bytes())
ALICE = bytes.fromhex(FIXTURE["accountId"])
KEY = bytes.fromhex(FIXTURE["keyHash"])
SOURCE = bytes.fromhex(FIXTURE["recipient"])
PROXY = bytes.fromhex(FIXTURE["receivingAddress"])
GAS = bytes.fromhex("cf76e28bd0062c4a478ee35561011319f3cfa4d2")
UNIT = 100_000_000
MAX_AMOUNT = 2**255 - 1
BOB, CAROL = b"B" * 20, b"C" * 20
ROOT = b"R" * 32
CORE = bytes.fromhex("8480150c393799ced53e53c5fa7e7d22f0c38d39")
NETWORK = 860833102
# The fixture has one CalledByEntry signer, no attributes and a one-byte script length.
PREFIX = bytes.fromhex(FIXTURE["opening"])[49:119]
GRANT = Terms(admin_tx=b"g" * 32, root=ROOT, start=10, end=13, cap=5, budget=9, success_limit=3)
ALLOWLIST = replace(GRANT, token=GAS, minimum=1, maximum=1)
PUBLIC = replace(GRANT, root=None)
MIGRATIONS = replace(ALLOWLIST, root=None, maximum=MAX_AMOUNT)
OPENED = OpeningResult(True, AccountCreated(CORE, ALICE, PROXY, 4, KEY))
MOVED = Transfer(GAS, SOURCE, PROXY, 1)
MIGRATED = replace(OPENED, transfer_returned=True, transfers=(MOVED,))
# GAS.transfer(source, A, 1, null) ASSERT. Source signs at slot 2.
TRANSFER = (b"\x0b\x11\x0c\x14" + PROXY + b"\x0c\x14" + SOURCE
            + bytes.fromhex("14c01f0c087472616e736665720c14cf76e28bd0062c4a478ee35561011319f3cfa4d241627d5b5239"))


def opened(account):
    script = bytes.fromhex("0c14") + account + bytes.fromhex(
        "12c0150c067665726966790c148480150c393799ced53e53c5fa7e7d22f0c38d3941627d5b52")
    proxy = new("ripemd160", sha256(script).digest()).digest()
    return OpeningResult(True, AccountCreated(CORE, account, proxy, 4, KEY))


def js_scripts(plan, cases):
    """Use the independent repository builders, preserving 256-bit amounts as decimal strings."""
    code = """
        import { createHash } from 'node:crypto';
        import { bootstrapPrefixScript, contractCallScript, proxyScript, pushBytes }
            from './shared/nativeSmartAccount.mjs';
        const [plan, source, token, inputs] = JSON.parse(process.argv[1]);
        const raw = hex => Buffer.from(hex, 'hex');
        const digest = (name, data) => createHash(name).update(data).digest();
        const scripts = inputs.map(([account, amount]) => {
            const proxy = digest('ripemd160', digest('sha256', proxyScript(raw(account))));
            const call = contractCallScript(raw(token), 'transfer', [raw(source), proxy, BigInt(amount), null]);
            return Buffer.concat([bootstrapPrefixScript(raw(account)), pushBytes(raw(plan)),
                Buffer.of(0x45), call, Buffer.of(0x39)]).toString('hex');
        });
        process.stdout.write(JSON.stringify(scripts));
    """
    data = [plan.hex(), SOURCE.hex(), GAS.hex(), [(who.hex(), str(n)) for who, n in cases]]
    output = subprocess.check_output(["node", "--input-type=module", "-e", code, json.dumps(data)],
                                     cwd=REPO, timeout=20)
    return [bytes.fromhex(value) for value in json.loads(output)]


class FeeSponsorshipTests(unittest.TestCase):
    def setUp(self):
        self.owner = Sponsor(network=NETWORK, core=CORE, account_id=b"S" * 20, epoch=2, roster_gen=1, gas=15)
        self.grant = Payment(0, 1, change=ALLOWLIST)
        self.parent = apply_block(self.owner, 9, (self.grant,), (True,))
        self.assertEqual(self.parent.gas, 14)
        self.plan_id = self.parent.plan.plan_id

    def opening(self, account=ALICE, fee=5, *, plan_id=None):
        prefix = PREFIX[:2] + account + PREFIX[22:]
        marker = b"\x0c\x20" + (plan_id or self.plan_id) + b"\x45"
        request = Opening(
            script=prefix + marker, account_id=account, valid_until=13,
            version=0, attribute_count=0, tag=1, scheme=4, active=True,
            signers=((opened(self.owner.account_id).created.proxy, 0), (opened(account).created.proxy, 1)),
            key_hash=KEY, signatures_verified=True, new_account=True,
            eligibility=(ROOT, account),
        )
        return Payment(fee - 1, 1, opening=request)

    def public_opening(self, account=ALICE, script=None, amount=None, fee=5):
        req = self.opening(account).opening
        req = replace(req, eligibility=None, public_invocation=b"\x0c\x01\x05")
        if script is not None:
            req = replace(req, script=script, signers=req.signers + ((SOURCE, 1),), amount=amount)
        return Payment(fee - 1, 1, req)

    def test_iara_opening_binds_the_exact_active_pq_scheme(self):
        row = self.opening()
        for scheme in (3, 4, 8, 9):
            payment = replace(row, opening=replace(row.opening, scheme=scheme))
            receipt = replace(OPENED, created=replace(OPENED.created, scheme=scheme))
            self.assertEqual(apply_block(self.parent, 10, (payment,), (receipt,)).gas, 9)
            mismatch = replace(receipt, created=replace(receipt.created, scheme=3 if scheme != 3 else 4))
            with self.assertRaises(ValueError):
                apply_block(self.parent, 10, (payment,), (mismatch,))
        for scheme in (0, 1, 2, 5, 6, 7, 10, 255, 256, 8.0):
            payment = replace(row, opening=replace(row.opening, scheme=scheme))
            with self.assertRaises(ValueError):
                charge_block(self.parent, 10, (payment,))

    def test_public_transaction_envelope(self):
        parent = self.owner.install(MIGRATIONS, 9)
        plain = self.public_opening()
        migration = self.public_opening(script=plain.opening.script + TRANSFER, amount=1)
        for tx in (plain, migration):
            request = tx.opening
            signers = request.signers
            self.assertEqual(charge_block(parent, 10, (tx,)).gas, 10)
            invalid = [dict(version=1), dict(attribute_count=1), dict(version=False),
                       dict(attribute_count=-1), dict(tag=True), dict(scheme=4.0)]
            invalid.extend(dict(signers=order) for order in permutations(signers) if order != signers)
            for i, (address, scope) in enumerate(signers):
                for other in ((address, scope ^ 1), (address, 128), (address, bool(scope)),
                              (BOB, scope), (b"", scope), (address,), None):
                    invalid.append(dict(signers=signers[:i] + (other,) + signers[i + 1:]))
            for extra in ((), signers[:-1], signers + ((CAROL, 1),), None):
                invalid.append(dict(signers=extra))
            for change in invalid:
                with self.subTest(fields=change), self.assertRaises(ValueError):
                    charge_block(parent, 10, (replace(tx, opening=replace(request, **change)),))
        with self.assertRaises(ValueError):
            charge_block(parent, 10, (self.public_opening(self.owner.account_id),))

    def test_public_opening_only_rejects_even_a_valid_transfer(self):
        parent = self.owner.install(PUBLIC, 9)
        request = self.public_opening().opening
        for tail in (TRANSFER, b"\x45"):
            migration = self.public_opening(script=request.script + tail, amount=1)
            with self.subTest(tail_size=len(tail)), self.assertRaises(ValueError):
                charge_block(parent, 10, (migration,))

    def test_management_end_must_be_later_than_its_block(self):
        with self.assertRaises(ValueError):
            apply_block(self.owner, GRANT.end, (self.grant,), (True,))
        self.assertEqual(apply_block(self.owner, GRANT.end, (self.grant,), (False,)),
                         replace(self.owner, gas=14))
        self.assertIsNotNone(apply_block(self.owner, GRANT.end - 1, (self.grant,), (True,)).plan)
        self.assertIsNone(apply_block(self.parent, GRANT.end + 1, (), ()).plan)

    def test_public_terms_wire_format_and_bounds(self):
        terms = Terms(b"g" * 32, None, 1_000_001, 1_100_000, 6 * UNIT, 600 * UNIT, 100)
        plain = bytes.fromhex("0041420f00e0c810000046c32300000000005847f80d00000064000000")
        extended = b"\x01" + plain[1:] + GAS + b"\x01" + bytes(31) + b"\xff" * 31 + b"\x7f"
        self.assertEqual((len(plain), len(extended)), (29, 113))
        for raw, expected in ((plain, terms), (extended, replace(terms, token=GAS, minimum=1, maximum=MAX_AMOUNT))):
            self.assertEqual(Terms.from_wire(terms.admin_tx, raw), expected)
            self.assertEqual(expected.to_wire(), raw)
            for wrong in (raw[:-1], raw + b"\x00", bytes([raw[0] ^ 1]) + raw[1:], b"\x02" + raw[1:]):
                with self.assertRaises(ValueError):
                    Terms.from_wire(terms.admin_tx, wrong)
        for raw in (b"", None, plain[:25] + bytes(4), plain[:9] + bytes(8) + plain[17:],
                    plain[:17] + b"\xff" * 8 + plain[25:], extended[:29] + bytes(20) + extended[49:],
                    extended[:49] + bytes(32) + extended[81:], extended[:81] + bytes(32),
                    extended[:-1] + b"\x80"):
            with self.assertRaises(ValueError):
                Terms.from_wire(terms.admin_tx, raw)
        for invalid in (ALLOWLIST, replace(terms, minimum=1), replace(terms, maximum=1),
                        replace(terms, token=GAS), replace(MIGRATIONS, maximum=MAX_AMOUNT + 1),
                        replace(MIGRATIONS, minimum=2, maximum=1), replace(MIGRATIONS, minimum=True)):
            with self.assertRaises(ValueError):
                invalid.to_wire()

    def test_public_migration_matches_shared_js_across_all_integer_widths(self):
        amounts = [1, 16, 17, MAX_AMOUNT]
        for bits in (7, 15, 31, 63, 127):
            amounts.extend((2**bits - 1, 2**bits))
        scripts = js_scripts(self.plan_id, [(ALICE, value) for value in amounts])
        self.assertEqual(scripts[0], self.opening().opening.script + TRANSFER)
        self.assertEqual(len(scripts[0]), 192)
        self.assertEqual(sha256(scripts[0]).hexdigest(),
                         "606294079a5158ff14f84eb66fa3c7a431918ed8fd0023f6d7812f8cc28836b7")
        parent = self.owner.install(MIGRATIONS, 9)
        plain = self.public_opening()
        self.assertEqual(sha256(plain.opening.script).hexdigest(),
                         "a549f6a04b221b0cdd4ed5e02a65b85f102bc127253d3a09ef5c4acfa6224d20")
        expected = apply_block(parent, 10, (plain,), (OPENED,))
        for amount, script in zip(amounts, scripts, strict=True):
            row = self.public_opening(script=script, amount=amount)
            result = replace(MIGRATED, transfers=(replace(MOVED, amount=amount),))
            self.assertEqual(apply_block(parent, 10, (row,), (result,)), expected)
        narrow = self.owner.install(replace(MIGRATIONS, minimum=16, maximum=17), 9)
        for amount, script in zip(amounts, scripts, strict=True):
            row = self.public_opening(script=script, amount=amount)
            if amount in (16, 17):
                self.assertEqual(charge_block(narrow, 10, (row,)).plan.remaining, 4)
            else:
                with self.assertRaises(ValueError):
                    charge_block(narrow, 10, (row,))

    def test_migration_requires_exact_script_and_signer(self):
        script = self.opening().opening.script + TRANSFER
        row = self.public_opening(script=script, amount=1)
        parent = self.owner.install(MIGRATIONS, 9)
        invalid = [script[:-1], script + b"\x45", script[:106] + b"\x00\x01" + script[107:]]
        invalid += [script[:i] + bytes([script[i] ^ 1]) + script[i + 1:] for i in range(105, len(script))]
        for changed in invalid:
            with self.assertRaises(ValueError):
                charge_block(parent, 10, (replace(row, opening=replace(row.opening, script=changed)),))
        for fields in (dict(amount=True), dict(amount=2), dict(amount=0), dict(amount=None), dict(amount=2**255)):
            with self.assertRaises(ValueError):
                charge_block(parent, 10, (replace(row, opening=replace(row.opening, **fields)),))
        for duplicate in (PROXY, opened(self.owner.account_id).created.proxy):
            request = replace(row.opening, signers=row.opening.signers[:2] + ((duplicate, 1),),
                              script=script.replace(SOURCE, duplicate))
            with self.assertRaises(ValueError):
                charge_block(parent, 10, (replace(row, opening=request),))
        with self.assertRaises(ValueError):
            charge_block(self.owner.install(replace(MIGRATIONS, token=BOB), 9), 10, (row,))

    def test_receipts_bind_to_opening_key_and_token_call(self):
        parent = self.owner.install(MIGRATIONS, 9)
        row = self.public_opening(script=self.opening().opening.script + TRANSFER, amount=1)
        for fields in (dict(core=BOB), dict(account_id=BOB), dict(proxy=BOB),
                       dict(scheme=1), dict(key_hash=ROOT)):
            wrong = replace(MIGRATED, created=replace(OPENED.created, **fields))
            with self.assertRaises(ValueError):
                apply_block(parent, 10, (row,), (wrong,))
        for fields in (dict(token=BOB), dict(source=BOB), dict(destination=BOB),
                       dict(amount=2), dict(amount=True)):
            wrong = replace(MOVED, **fields)
            with self.assertRaises(ValueError):
                apply_block(parent, 10, (row,), (replace(MIGRATED, transfers=(wrong,)),))
            result = replace(MIGRATED, transfers=(wrong, MOVED))
            self.assertEqual(apply_block(parent, 10, (row,), (result,)).plan.remaining, 4)
        rows = (Payment(0, 1), row)
        paid = apply_block(parent, 10, rows, (False, MIGRATED))
        self.assertEqual((paid.gas, paid.plan.remaining), (9, 4))

    def test_ordered_gas_migrations_rebuild_from_parent(self):
        grant = replace(MIGRATIONS, cap=6 * UNIT, budget=600 * UNIT, success_limit=100,
                        minimum=UNIT, maximum=2 * UNIT)
        owner = replace(self.owner, gas=700 * UNIT).install(grant, 9)
        balances = {SOURCE: 2 * UNIT}
        cases = [(ALICE, UNIT), (BOB, 2 * UNIT)]
        scripts = js_scripts(owner.plan.plan_id, cases)
        rows = tuple(Payment(3 * UNIT, UNIT, self.public_opening(who, script, amount).opening)
                     for (who, amount), script in zip(cases, scripts, strict=True))

        def trial(candidate):
            # Isolated GAS ledger for this published example only. Never fund fees from it.
            trial_balances = balances.copy()
            results = []
            for tx in candidate:
                req = tx.opening
                receipt = opened(req.account_id)
                proxy = receipt.created.proxy
                source = req.signers[2][0]
                if trial_balances[source] < req.amount:
                    results.append(OpeningResult(False, None, False, ()))
                    continue
                trial_balances[source] -= req.amount
                trial_balances[proxy] = trial_balances.get(proxy, 0) + req.amount
                event = Transfer(GAS, source, proxy, req.amount)
                results.append(replace(receipt, transfer_returned=True, transfers=(event,)))
            return apply_block(owner, 10, candidate, tuple(results)), trial_balances

        for order in (rows, rows[::-1]):
            with self.assertRaises(ValueError):
                trial(order)
            self.assertEqual(balances, {SOURCE: 2 * UNIT})
            self.assertEqual((owner.gas, owner.plan.remaining, owner.plan.beneficiaries),
                             (700 * UNIT, 600 * UNIT, set()))
        after, tokens = trial(rows[:1])
        self.assertEqual(tokens, {SOURCE: UNIT, PROXY: UNIT})
        self.assertEqual((after.gas, after.plan.remaining, after.plan.beneficiaries),
                         (696 * UNIT, 596 * UNIT, {ALICE}))
        self.assertEqual(grant.success_limit - len(after.plan.beneficiaries), 99)
        self.assertEqual(trial(rows[1:])[1], {SOURCE: 0, opened(BOB).created.proxy: 2 * UNIT})

    def test_script_commitment_and_independent_transfer_source(self):
        row = self.opening()
        req = row.opening
        self.assertEqual(req.script[:70], PREFIX)
        self.assertEqual(len(req.script), 105)
        self.assertEqual(req.script[70:], b"\x0c\x20" + self.plan_id + b"\x45")
        for source in (None, 0, 1, 2):
            signers = list(req.signers)
            if source is not None:
                signers.insert(source, (SOURCE, 1))
            transfer = replace(row, opening=replace(req, script=req.script + TRANSFER,
                                                    signers=tuple(signers), amount=1))
            if source == 2:
                self.assertEqual(charge_block(self.parent, 10, (transfer,)),
                                 charge_block(self.parent, 10, (row,)))
            else:
                with self.assertRaises(ValueError):
                    charge_block(self.parent, 10, (transfer,))

    def test_plan_id_binds_network_core_and_current_authority(self):
        self.assertEqual(self.plan_id.hex(), "9e25c3d7c26a8e6aa0ab73b967a43e45d7b0243e4b14b51caf102d836c06a593")
        for field in (dict(network=NETWORK + 1), dict(core=b"D" * 20),
                      dict(epoch=3), dict(roster_gen=2), dict(account_id=b"Q" * 20)):
            other = apply_block(replace(self.owner, **field), 9, (self.grant,), (True,))
            self.assertNotEqual(other.plan.plan_id, self.plan_id)
            with self.assertRaises(ValueError):
                charge_block(replace(self.parent, **field), 10, (self.opening(),))

    def test_public_success_limit_independent_of_budget(self):
        grant = replace(self.grant, change=replace(GRANT, admin_tx=b"p" * 32, root=None, success_limit=2))
        public = apply_block(self.owner, 9, (grant,), (True,))
        public_id = public.plan.plan_id
        a, b, c = (Payment(0, 1, opening=replace(self.opening(who, plan_id=public_id).opening,
                                               eligibility=None, public_invocation=b"\x0c\x01\x05"))
                   for who in (ALICE, BOB, CAROL))
        with self.assertRaises(ValueError):
            charge_block(public, 10, (self.opening(plan_id=public_id),))
        with self.assertRaises(ValueError):
            charge_block(public, 10, (a, b, c))
        with self.assertRaises(ValueError):
            apply_block(public, 10, (a, b), (OPENED, OpeningResult(False, False)))
        self.assertEqual((public.gas, public.plan.remaining, public.plan.beneficiaries), (14, 9, set()))
        charged = apply_block(public, 10, (a, b), (OPENED, opened(BOB)))
        self.assertEqual((charged.plan.remaining, len(charged.plan.beneficiaries)), (7, 2))
        with self.assertRaises(ValueError):
            charge_block(charged, 11, (c,))

    def test_public_campaign_does_not_request_a_sponsor_signature(self):
        gas = 100_000_000
        admin = Terms(b"p" * 32, None, 1_000_001, 1_100_000, 6 * gas, 600 * gas, 100)
        state = replace(self.owner, gas=700 * gas).install(admin, 1_000_000)
        plan = state.plan.plan_id

        def sponsored(index, invocation=b"\x0c\x01\x05"):
            req = self.opening(index.to_bytes(20, "big"), plan_id=plan).opening
            return Payment(3 * gas, gas, replace(req, eligibility=None,
                           public_invocation=invocation, valid_until=admin.end))

        for invalid in (None, b"", b"\x05", b"\x0c\x01\x00", b"\x0c\x01\x05\x00"):
            with self.assertRaises(ValueError):
                charge_block(state, admin.start, (sponsored(1, invalid),))
        for index in range(1, 101):
            state = apply_block(state, 1_000_000 + index, (sponsored(index),), (opened(index.to_bytes(20, "big")),))
            self.assertEqual(state.plan.remaining, (600 - 4 * index) * gas)
            self.assertEqual(state.gas, (700 - 4 * index) * gas)
        self.assertEqual(len(state.plan.beneficiaries), 100)
        with self.assertRaises(ValueError):
            charge_block(state, 1_000_101, (sponsored(101),))

    def test_only_checked_openings_bound_to_this_plan_and_account(self):
        row = self.opening()
        req = row.opening
        for change in (
            dict(signers=req.signers[::-1]), dict(tag=4), dict(scheme=1),
            dict(active=False), dict(new_account=False), dict(key_hash=b""),
            dict(signatures_verified=False), dict(eligibility=None),
            dict(public_invocation=b"\x0c\x01\x05"),
            dict(eligibility=(b"X" * 32, ALICE)), dict(eligibility=(ROOT, BOB)),
            dict(account_id=BOB), dict(script=req.script[:70]),
            dict(script=b"\x45" + req.script), dict(script=req.script[:-1]),
            dict(script=req.script[:70] + b"\x0d\x20\x00" + self.plan_id + b"\x45"),
            dict(script=PREFIX + b"\x0c\x20" + bytes(32) + b"\x45"),
            dict(script=req.script[:-1] + b"\x40"),
        ):
            with self.subTest(fields=tuple(change)), self.assertRaises(ValueError):
                charge_block(self.parent, 10, (replace(row, opening=replace(req, **change)),))
        with self.assertRaises(ValueError):
            charge_block(self.parent, 10, (replace(row, change=Revoke()),))

    def test_inclusive_heights_and_valid_until(self):
        parent = replace(self.owner, gas=14).install(PUBLIC, 9)
        row = self.public_opening()
        for height, vub in product(range(9, 15), repeat=2):
            candidate = replace(row, opening=replace(row.opening, valid_until=vub))
            if 10 <= height <= vub <= 13:
                self.assertEqual(charge_block(parent, height, (candidate,)).gas, 9)
            else:
                with self.assertRaises(ValueError):
                    charge_block(parent, height, (candidate,))

    def test_exact_cap_budget_and_gas_with_ordinary_payments(self):
        a, b = self.opening(), self.opening(BOB, 4)
        exact = (a, Payment(4, 1), b)
        charged = charge_block(self.parent, 10, exact)
        self.assertEqual((charged.gas, charged.plan.remaining), (0, 0))
        self.assertEqual(charged.plan.beneficiaries, {ALICE, BOB})
        self.assertEqual(charged, charge_block(self.parent, 10, exact[::-1]))
        for rows in ((self.opening(fee=6),), (a, self.opening(BOB)),
                     (a, b, Payment(5, 1)), (a, a), (a, self.opening(fee=1))):
            with self.assertRaises(ValueError):
                charge_block(self.parent, 10, rows)
            self.assertEqual((self.parent.gas, self.parent.plan.remaining), (14, 9))
            self.assertFalse(self.parent.plan.beneficiaries)

    def test_public_ordered_candidates(self):
        terms = replace(MIGRATIONS, cap=6 * UNIT, budget=10 * UNIT, success_limit=2)
        parent = replace(self.owner, gas=13 * UNIT).install(terms, 9)
        a6 = self.public_opening(ALICE, fee=6 * UNIT)
        b6 = self.public_opening(BOB, fee=6 * UNIT)
        b4 = self.public_opening(BOB, fee=4 * UNIT)
        with self.assertRaises(ValueError):
            charge_block(parent, 10, (a6, b6))
        paid = apply_block(parent, 10, (a6, b4), (OPENED, opened(BOB)))
        self.assertEqual((paid.gas, paid.plan.remaining, paid.plan.beneficiaries), (3 * UNIT, 0, {ALICE, BOB}))

        migration = self.public_opening(ALICE, a6.opening.script + TRANSFER, 1, fee=UNIT)
        dave = b"D" * 20
        # The final three columns are independent inputs for the acceptance oracle.
        cases = (
            (Payment(0, UNIT), True, None, 1, True),
            (Payment(UNIT, UNIT), False, None, 2, True),
            (a6, OPENED, ALICE, 6, True),
            (b6, opened(BOB), BOB, 6, True),
            (b4, opened(BOB), BOB, 4, True),
            (self.public_opening(CAROL, fee=UNIT), opened(CAROL), CAROL, 1, True),
            (self.public_opening(dave, fee=UNIT), opened(dave), dave, 1, True),
            (self.public_opening(CAROL, fee=7 * UNIT), opened(CAROL), CAROL, 7, True),
            (a6, OpeningResult(False, None), ALICE, 6, False),
            (migration, replace(MIGRATED, transfers=()), ALICE, 1, False),
        )
        for block in product(cases, repeat=4):
            rows, receipts, ids, fees, results = zip(*block, strict=True)
            sponsored = [fee for who, fee in zip(ids, fees, strict=True) if who]
            used = set(ids) - {None}
            accepted = (all(results) and sum(fees) <= 13 and sum(sponsored) <= 10
                        and len(used) == len(sponsored) <= 2 and max(sponsored, default=0) <= 6)
            if not accepted:
                with self.assertRaises(ValueError, msg=(ids, fees, results)):
                    apply_block(parent, 10, rows, receipts)
                continue
            state = apply_block(parent, 10, rows, receipts)
            self.assertEqual(state.gas, (13 - sum(fees)) * UNIT)
            self.assertEqual(state.plan.remaining, (10 - sum(sponsored)) * UNIT)
            self.assertEqual(state.plan.beneficiaries, used)
        self.assertEqual(parent, replace(self.owner, gas=13 * UNIT).install(terms, 9))

    def test_sponsored_openings_require_more_than_a_vm_status(self):
        for status in (False, True):
            with self.subTest(status=status), self.assertRaises(ValueError):
                apply_block(self.parent, 10, (self.opening(),), (status,))

    def test_exact_result_for_each_opening_template(self):
        parent = replace(self.owner, gas=14).install(MIGRATIONS, 9)
        plain = self.public_opening()
        migrated = self.public_opening(script=plain.opening.script + TRANSFER, amount=1)
        # Only the two exact receipts pass. The integer 1 must not count as True.
        for row, expected in ((plain, (True, True, None, None)), (migrated, (True,) * 4)):
            for fields in product((True, False, None, 1), repeat=4):
                halt, created, returned, events = fields
                result = OpeningResult(halt, OPENED.created if created is True else created,
                                       returned, (MOVED,) if events is True else events)
                with self.subTest(signers=len(row.opening.signers), fields=fields):
                    if all(a is b for a, b in zip(fields, expected, strict=True)):
                        after = apply_block(parent, 10, (row,), (result,))
                        self.assertEqual((after.gas, after.plan.remaining), (9, 4))
                        self.assertEqual(after.plan.beneficiaries, {ALICE})
                    else:
                        with self.assertRaises(ValueError):
                            apply_block(parent, 10, (row,), (result,))

    def test_rebuild_from_parent_then_retry_failed_transfer(self):
        a = self.opening()
        migration = replace(a, opening=replace(a.opening, script=a.opening.script + TRANSFER,
                                              signers=a.opening.signers + ((SOURCE, 1),), amount=1))
        b = self.opening(BOB, 4)
        revoke = Payment(1, 0, change=Revoke())
        rows = (b, revoke, migration)
        reserved = charge_block(self.parent, 10, rows)
        self.assertEqual((reserved.gas, reserved.plan.remaining), (4, 0))
        # Every candidate starts from the same parent. The failed row cancels even a
        # successful revocation in the discarded candidate's execution snapshot.
        missing_event = replace(MIGRATED, transfers=())
        with self.assertRaises(ValueError):
            apply_block(self.parent, 10, rows, (opened(BOB), True, missing_event))
        self.assertEqual(self.parent, replace(self.owner, gas=14).install(ALLOWLIST, 9))
        revoked = apply_block(self.parent, 10, (b, revoke), (opened(BOB), True))
        self.assertEqual(revoked, replace(self.parent, gas=9, plan=None))

        # In a candidate with no revocation, retry the same account in the next block.
        with self.assertRaises(ValueError):
            apply_block(self.parent, 10, (b, migration), (opened(BOB), missing_event))
        rebuilt = apply_block(self.parent, 10, (b,), (opened(BOB),))
        self.assertEqual((rebuilt.gas, rebuilt.plan.remaining), (10, 5))
        self.assertEqual(rebuilt.plan.beneficiaries, {BOB})
        retried = apply_block(rebuilt, 11, (migration,), (MIGRATED,))
        self.assertEqual((retried.gas, retried.plan.remaining), (5, 0))
        self.assertEqual(retried.plan.beneficiaries, {ALICE, BOB})
        with self.assertRaises(ValueError):
            charge_block(retried, 12, (migration,))

    def test_ordinary_fault_keeps_fee_but_skips_administration(self):
        rows = (Payment(1, 1), Payment(1, 0, change=Revoke()))
        self.assertEqual(apply_block(self.parent, 10, rows, (False, False)),
                         replace(self.parent, gas=11))
        for invalid in (OPENED, 1, None):
            with self.assertRaises(ValueError):
                apply_block(self.parent, 10, rows, (True, invalid))

    def test_revocation_or_authority_change_only_affects_the_next_block(self):
        a = self.opening()
        for change in (Revoke(), Authority(3, 1), Authority(2, 2)):
            admin = Payment(0, 1, change=change)
            for rows in ((admin, a), (a, admin)):
                after = apply_block(self.parent, 10, rows, tuple(OPENED if tx.opening else True for tx in rows))
                self.assertEqual(after.gas, 8)
                self.assertIsNone(after.plan)
                with self.assertRaises(ValueError):
                    charge_block(after, 11, (self.opening(BOB, 4),))
                failed = apply_block(self.parent, 10, rows, tuple(OPENED if tx.opening else False for tx in rows))
                self.assertEqual(failed.plan.remaining, 4)
                self.assertEqual(failed.plan.beneficiaries, {ALICE})

    def test_replacement_resets_beneficiaries_and_requires_the_new_plan_id(self):
        a = self.opening()
        with self.assertRaises(ValueError):
            charge_block(self.owner, 10, (self.grant, a))
        after = apply_block(self.parent, 10, (a,), (OPENED,))
        replacement = Payment(0, 1, change=replace(GRANT, admin_tx=b"h" * 32))
        updated = apply_block(after, 11, (replacement,), (True,))
        self.assertNotEqual(updated.plan.plan_id, self.plan_id)
        self.assertEqual(updated.plan.remaining, 9)
        self.assertFalse(updated.plan.beneficiaries)
        with self.assertRaises(ValueError):
            charge_block(updated, 12, (a,))
        fresh = self.opening(BOB, plan_id=updated.plan.plan_id)
        self.assertEqual(charge_block(updated, 12, (fresh,)).plan.remaining, 4)

    def test_integer_bounds_and_incomplete_receipts(self):
        for invalid in (dict(gas=-1), dict(network=2**32), dict(account_id=bytes(20)),
                        dict(epoch=0), dict(roster_gen=2**64)):
            with self.assertRaises(ValueError):
                replace(self.owner, **invalid)
        for row in (Payment(-1, 2), Payment(1, -1), Payment(True, 1), Payment(2**63 - 1, 1)):
            with self.assertRaises(ValueError):
                charge_block(self.parent, 10, (row,))
        for terms in (replace(GRANT, cap=0), replace(GRANT, budget=-1),
                      replace(GRANT, success_limit=0),
                      replace(GRANT, start=14), replace(GRANT, end=2**32),
                      replace(GRANT, root=b""), replace(GRANT, admin_tx=b"")):
            with self.assertRaises(ValueError):
                apply_block(self.owner, 9, (Payment(0, 1, change=terms),), (True,))
        for receipts in ((), (OPENED, OPENED), (1,), (None,)):
            with self.assertRaises(ValueError):
                apply_block(self.parent, 10, (self.opening(),), receipts)
        with self.assertRaises(ValueError):
            apply_block(self.parent, 10, (Payment(0, 1, change="unknown"),), (True,))

    def test_all_short_blocks_against_an_independent_sum_and_set_oracle(self):
        parent = replace(self.owner, gas=14).install(PUBLIC, 9)
        choices = ((None, 6), (ALICE, 4), (ALICE, 5), (BOB, 5), (CAROL, 1), (CAROL, 6))
        for size in range(4):
            for case in product(choices, repeat=size):
                rows = tuple(self.public_opening(a, fee=f) if a else Payment(f - 1, 1) for a, f in case)
                ids = [a for a, _ in case if a]
                total = sum(f for _, f in case)
                sponsored = sum(f for a, f in case if a)
                feasible = (len(ids) == len(set(ids)) and total <= 14 and sponsored <= 9
                            and all(f <= 5 for a, f in case if a))
                if feasible:
                    charged = charge_block(parent, 10, rows)
                    self.assertEqual(charged.gas, 14 - total)
                    self.assertEqual(charged.plan.remaining, 9 - sponsored)
                    self.assertEqual(charged.plan.beneficiaries, set(ids))
                    results = tuple(opened(tx.opening.account_id) if tx.opening else False for tx in rows)
                    self.assertEqual(apply_block(parent, 10, rows, results), charged)
                else:
                    with self.assertRaises(ValueError):
                        charge_block(parent, 10, rows)
