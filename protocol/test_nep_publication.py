"""Regression checks for the public NEP drafts, offline."""
import base64
import hashlib
import json
from pathlib import Path
import re
import subprocess
import unittest

import rfc8785

ROOT = Path(__file__).resolve().parent
SPEC = (ROOT / "NEO_SmartAccount_Protocol.md").read_text(encoding="utf-8")
DRAFTS = {p.stem: p.read_text(encoding="utf-8") for p in (ROOT / "neps").glob("nep-*.md")}
ACCOUNT = DRAFTS["nep-smartaccount"]
WITNESS = DRAFTS["nep-pq-native-witness"]
CLIENT = DRAFTS["nep-smartaccount-client-interop"]
PROFILE = json.loads((ROOT / "profile.json").read_text(encoding="utf-8"))
VECTORS = json.loads((ROOT / "vectors.json").read_text(encoding="utf-8"))


class Publication(unittest.TestCase):
    def test_account_receipts_and_cancellation_authority(self):
        def row(method):
            return next(line for line in ACCOUNT.splitlines() if line.startswith(f"| `{method}` |"))

        with self.subTest(method="bootstrapAccount"):
            self.assertRegex(row("bootstrapAccount"), r"KeyRegistered.*AccountCreated.*ThresholdApplied.*genesisRid")
        with self.subTest(method="cancelRecovery"):
            cancel = row("cancelRecovery")
            for term in ("Mode 0", "Mode 1", "quorum", "matching `rid`"):
                self.assertIn(term, cancel)

    def test_discovery_and_account_snapshots_have_distinct_shapes(self):
        discovery = "[1, networkMagic, genesisHash, core20, profileDigest, activationHeight, schemeStatuses, storagePrice, baseCpuUnits]"
        account = "[exists, custodySchemeId, custodyKeyHash, mode, epoch, rosterGen, thresholdM, members, pendingChange, sessionEpoch]"
        for method, layout in (("getProtocolInfo", discovery), ("getAccount", account)):
            for source in (SPEC, ACCOUNT):
                rows = [line for line in source.splitlines() if line.startswith(f"| `{method}") and layout in line]
                self.assertEqual(len(rows), 1, method)
        for path, key in (("contracts/native/profile.json", "openGates"), ("docs/SA-NATIVE-OPEN-BOUNDARIES.json", "boundaries")):
            with self.subTest(path=path):
                gates = json.loads((ROOT.parent / path).read_text(encoding="utf-8"))[key]
                rows = [g for g in gates if g["id"] == "CURRENT-PROFILE-ARTIFACT-READBACK"]
                self.assertEqual(len(rows), 1)
                self.assertIn(f"getProtocolInfo() 9-element tuple {discovery}", rows[0]["evidence"])

    def test_readback_checks_do_not_rely_on_two_ledgers_agreeing(self):
        if __package__:
            from .verify_protocol import valid_protocol_info_readback
        else:
            from verify_protocol import valid_protocol_info_readback
        gates = json.loads((ROOT.parent / "contracts/native/profile.json").read_text(encoding="utf-8"))["openGates"]
        row = next(g for g in gates if g["id"] == "CURRENT-PROFILE-ARTIFACT-READBACK")
        self.assertTrue(valid_protocol_info_readback(gates))
        self.assertFalse(valid_protocol_info_readback([g for g in gates if g != row]))
        self.assertFalse(valid_protocol_info_readback(gates + [row]))
        for old, new in (("9-element", "10-element"), ("storagePrice, baseCpuUnits", "baseCpuUnits, storagePrice"),
                         ("schemeStatuses, ", ""), ("getProtocolInfo()", "getAccount()")):
            with self.subTest(old=old):
                altered = dict(row, evidence=row["evidence"].replace(old, new))
                self.assertFalse(valid_protocol_info_readback([altered if g == row else g for g in gates]))

    def test_explicit_target_and_algorithm_visibility(self):
        exit_row = VECTORS["signingDomains"]["DsaAdminReturnToSingle"]
        for page in (SPEC, ACCOUNT, CLIENT, DRAFTS["nep-pq-hardware-signer"]):
            self.assertIn("M=0, N=1", page)
            self.assertIn("custodyKeyHash", page)
        for page in (SPEC, ACCOUNT):
            self.assertIn(exit_row["ridHex"], page)
            self.assertIn("93 B", page)
        self.assertNotIn("M=0, members=[]", SPEC)
        self.assertNotIn("M=0, []", ACCOUNT.split("| `proposeThreshold` |")[1].splitlines()[0])
        for page in (SPEC, WITNESS, ACCOUNT):
            self.assertIn("introduced", page)
            self.assertIn("retired", page)
        script = DRAFTS["nep-smartaccount-verification-script"]
        self.assertIn("committed parent", script)
        self.assertIn("v1 entry point", script)

    def test_origin_profile(self):
        vector = json.loads((ROOT.parent / "tests/fixtures/sa-origin-v1.json").read_text(encoding="utf-8"))
        for page in (SPEC, CLIENT, DRAFTS["nep-pq-key-derivation"], DRAFTS["nep-pq-wallet"]):
            self.assertIn("neo-sa-origin/v1", page)
        for page in (SPEC, CLIENT, DRAFTS["nep-pq-key-derivation"]):
            self.assertIn("0xffffffff", page)
        for field in ("originKeyHash", "proxyWireHex"):
            self.assertIn(vector[field], CLIENT)
        self.assertIn("U8(schemeId) || rawPublicKey", CLIENT)
        self.assertIn("epoch=1, rosterGen=0", CLIENT)
        self.assertIn("before displaying a receiving address for funding", CLIENT)
        self.assertIn("Retiring is not an emergency freeze", CLIENT)
        for suffix in (".md", ".zh-CN.md"):
            for name in ("README", "docs/GUIDE", "docs/SECURITY", "docs/ARCHITECTURE"):
                with self.subTest(name=name, suffix=suffix):
                    content = (ROOT.parent / (name + suffix)).read_text(encoding="utf-8")
                    self.assertIn("neo-sa-origin/v1", content)
                    if name == "docs/SECURITY":
                        for term in ("0x01", "0x04", "Retiring", "ML-DSA-65"):
                            self.assertIn(term, content)

    def test_admin_actions(self):
        actions = re.findall(r"actionTag = (0x0[1-8])`（`([^`]+)`）：`payloadHash32 = ([^`]+)`", SPEC)
        expected = []
        for tag, name, payload in actions:
            payload = payload.replace(" ‖ ", " || ").replace("U8(guardianN)", "U8(N)")
            for key in ("memberKeyHash", "guardianKeyHash"):
                payload = payload.replace(key + "_0 || … || " + key + "_{N-1}", key + "_0..N-1")
            expected.append((tag, name, payload))
        self.assertEqual([a[0] for a in expected], [f"0x{i:02x}" for i in range(1, 9)])
        self.assertCountEqual(re.findall(r"^   - `(0x0[1-8])` \(`([^`]+)`\): `([^`]+)`", ACCOUNT, re.M), expected)
        self.assertCountEqual(re.findall(r"^\| `(0x0[1-8])` \| `([^`]+)` \| `([^`]+)`",
                                         CLIENT.replace(r"\|", "|"), re.M), expected)

    def test_activation_and_scheme_tables(self):
        for draft in DRAFTS.values():
            with self.subTest(draft=draft.splitlines()[2]):
                self.assertIn("`HF_Iara`", draft)
                self.assertNotRegex(draft, r"HF_(PostQuantum|Paymaster)|SmartAccount(ActivationHeight|Enabled)|H_SA|H_fee")
        self.assertEqual(PROFILE["preferredPqcSchemeId"], 9)
        self.assertEqual([s["id"] for s in PROFILE["scheme"] if s["launchStatus"] == "Active"],
                         [1, 2, 3, 4, 8, 9])
        for draft in (ACCOUNT, WITNESS, SPEC):
            header = next(line for line in draft.splitlines() if line.startswith("| ID |"))
            self.assertIn("`HF_Iara`", header)
            for row in PROFILE["scheme"]:
                line = next(line for line in draft.splitlines() if line.startswith(f"| `{row['id']:02}` |"))
                status = re.split(r"(?<!\\)\|", line)[-2]
                self.assertIn(row["launchStatus"], status)
                if row["keyBytes"] is not None and draft != ACCOUNT:
                    self.assertIn(f"| {row['keyBytes']:,} / {row['signatureBytes']:,} | "
                                  f"{row['verificationCpuUnits']:,} |", line)

    def test_sponsorship_activation_and_creation_event(self):
        draft = DRAFTS["nep-smartaccount-paymaster"]
        for term in ("H + 1", "H + 2", "AccountCreated(accountId, newProxy, schemeId, keyHash)"):
            self.assertIn(term, draft)
        opening = next(line for line in draft.splitlines() if line.startswith("| 1 | New proxy"))
        self.assertEqual(re.findall(r"`(\d\d)`", opening), ["03", "04", "08", "09"])
        self.assertIn("`tag = 0x05`", ACCOUNT)
        self.assertIn("`0x05`", DRAFTS["nep-smartaccount-verification-script"])

    def test_falcon_seed_vectors_and_sqisign_backup(self):
        derivation = DRAFTS["nep-pq-key-derivation"]
        root = hashlib.pbkdf2_hmac("sha512", b"zoo " * 23 + b"vote", b"mnemonic", 2048)
        for a in range(2):
            for i in range(2):
                path = a.to_bytes(4, "big") + i.to_bytes(4, "big")
                seed = hashlib.shake_256(b"\x0eneo-pq-seed/v1\x09" + path + root).digest(32)
                self.assertIn(f"| `09` | `{a}` | `{i}` | `{seed.hex()}` |", derivation)
                if a == i == 0:
                    expanded = hashlib.shake_256(b"\x14neo-pq-falcon1024/v1" + seed).hexdigest(48)
                    self.assertIn(expanded, derivation)
        for name in ("pq-key-derivation", "pq-keystore", "pq-wallet"):
            draft = DRAFTS["nep-" + name]
            self.assertIn("SQIsign", draft)
            self.assertIn("270", draft)
            self.assertIn("Falcon-padded-1024", draft)

    def test_discovery_and_rotation(self):
        fields = ("networkMagic, genesisHash, core20, profileDigest, activationHeight, "
                  "schemeStatuses, storagePrice, baseCpuUnits")
        for draft in (SPEC, ACCOUNT):
            self.assertIn("[1, " + fields + "]", draft)
        self.assertIn("[protocolVersion, " + fields + "]", CLIENT)
        self.assertIn("第 8 项（索引 7）`storagePrice`", SPEC)
        for field in ("storagePrice", "baseCpuUnits"):
            index = 1 + fields.split(", ").index(field)
            self.assertIn(f"`{field}` (index {index})", CLIENT)
        self.assertNotRegex(CLIENT, r"(?i)ninth (?:element|item) `storagePrice`")
        for name in ("docs/SDK.md", "docs/SDK.zh-CN.md", "sdk/js/PACKAGING.md",
                     "docs/OPERATIONS.md", "docs/OPERATIONS.zh-CN.md"):
            with self.subTest(name=name):
                page = (ROOT.parent / name).read_text(encoding="utf-8")
                discovery = next(line for line in page.splitlines() if "`activationHeight = -1`" in line)
                self.assertIn("网关" if "zh-CN" in name else "gateway", discovery)
                self.assertIn("`schemeStatuses`", discovery)
                self.assertNotIn("`>= 10`", discovery)
                self.assertNotIn("`activationHeight = -1` when SmartAccount is disabled", page)
                self.assertNotIn("SmartAccount 未启用时 `activationHeight = -1`", page)
        events = [line for line in ACCOUNT.splitlines() if line.startswith("| `rotateCustody` | `ThresholdCancelled`")]
        self.assertEqual(events, ["| `rotateCustody` | `ThresholdCancelled`, `RecoveryCancelled`, `CustodyRotated` | `epoch` |"])
        abi = ACCOUNT.split("#### 5.1 Closed ABI", 1)[1].split("\n#### ", 1)[0]
        row, = [line for line in abi.splitlines() if line.startswith("| `rotateCustody` |")]
        for token in ("`oldAuth = []`", "`DsaTx`", "`newSig`", "`DsaAdmin(Rotate)`"):
            self.assertIn(token, row)

    def test_transaction_resource_limits(self):
        limits = WITNESS.split("### 4. Resource limits", 1)[1].split("## Rationale", 1)[0]
        for field, ceiling in (("InvocationScript", 1024),
                               ("VerificationScript", PROFILE["verificationScriptMaxBytes"]),
                               ("SmartAccount invocation", PROFILE["witnessInvocationMaxBytes"]),
                               ("Serialized transaction", PROFILE["transactionMaxBytes"])):
            self.assertIn(f"| {field} | {ceiling:,} B |", limits)
        for term in ("committed parent", "MaxVerificationGas", "3,000,000,000 datoshi",
                     "NetworkFee - size * FeePerByte - attributeFees", "min(remaining, MaxVerificationGas)"):
            self.assertIn(term, limits)

    def test_recurring_and_opening_quorum_sizes(self):
        def sizes(proof):
            invocation = proof + (2 if proof < 256 else 3 if proof < 65536 else 5)
            suffix = " (over limit)" if invocation > PROFILE["witnessInvocationMaxBytes"] else ""
            return f"{proof:,} / {invocation:,}{suffix}"

        n = PROFILE["thresholdRosterMax"]
        expected = []
        for scheme in VECTORS["schemeMetrics"]:
            if scheme["keyBytes"] is None:
                continue
            m = scheme["maxThresholdM"]
            signatures = m * scheme["signatureBytes"]
            recurring = 3 + signatures
            opening = 5 + n * (1 + scheme["keyBytes"]) + signatures
            expected.append(f"| `{scheme['id']:02}` | {m}/{n} | {sizes(recurring)} | {sizes(opening)} | "
                            f"{scheme['maxThresholdGasAtF300k']:,} |")
        rows = [line for line in ACCOUNT.splitlines() if re.match(r"^\| `\d{2}` \| \d+/\d+ \|", line)]
        self.assertEqual(rows, expected)
        self.assertIn("`0x02` payment", ACCOUNT)
        self.assertIn("`0x04` opening", ACCOUNT)
        self.assertIn("52,628 B", CLIENT)

    def test_sponsors_and_relayed_authority(self):
        section = CLIENT.split("#### 4.2 ", 1)[1].split("| Action Tag |", 1)[0]
        for item in ("[payer(None), proxy(CalledByEntry)]", "DsaTx", "Transfer", "[relayer(None)]",
                     "DsaAdmin(RevokeAllSessions)", "revokeAllSessions(accountId, expiryBlock, authProof)",
                     "AllSessionsRevoked(accountId, sessionEpoch + 1)", "authProof = []"):
            self.assertIn(item, section)

    def test_backup_example_in_sdk(self):
        example = re.search(r'```json\n( *\{\n +"schema": "neo-sa-backup/v1".*?\n *\})\n *```', CLIENT, re.S)
        self.assertIsNotNone(example)
        source = """
          import { createPostRotationBackupRecord } from './shared/nativeSmartAccount.mjs';
          import fs from 'node:fs';
          const fx = JSON.parse(fs.readFileSync('protocol/vectors.json')).fixtures;
          process.stdout.write(JSON.stringify(createPostRotationBackupRecord({
            accountId: Buffer.from(fx.sampleAccountIdWireHex, 'hex'),
            receivingAddress: Buffer.from(fx.smartAccountProxyAddressWireHex, 'hex'),
            schemeId: 4, keyHash: fx.sampleKeyHash04Hex, epoch: 1n, networkMagic: fx.networkMagicMainnet
          })));
        """
        rendered = subprocess.check_output(["node", "--input-type=module", "-e", source], cwd=ROOT.parent)
        self.assertEqual(json.loads(example[1]), json.loads(rendered))

    def test_review_index(self):
        index = (ROOT / "neps/README.md").read_text(encoding="utf-8")
        total_bytes = sum(len(draft.encode("utf-8")) for draft in DRAFTS.values())
        total_lines = sum(draft.count("\n") for draft in DRAFTS.values())
        self.assertIn(f"{len(DRAFTS)} Standard drafts, **{total_bytes:,}** bytes total "
                      f"({total_lines:,} LF lines total)", index)
        prs = set()
        for name, draft in DRAFTS.items():
            link = re.search(r"^Discussions-To: (.+)$", draft, re.M)[1]
            row = next(line for line in index.splitlines() if link in line)
            self.assertIn(name + ".md", row)
            self.assertIn(hashlib.sha256(draft.encode()).hexdigest(), index)
            prs.add(re.search(r"github.com/neo-project/proposals/pull/(\d+)", row)[1])
        self.assertEqual(len(prs), len(DRAFTS))
        for path in ("AGENTS.md", "CLAUDE.md", "docs/INDEX.md", "docs/INDEX.zh-CN.md"):
            with self.subTest(path=path):
                text = (ROOT.parent / path).read_text(encoding="utf-8")
                self.assertEqual(set(re.findall(r"\b(nep-[\w-]+)\.md\b", text)), set(DRAFTS))
        client_row = next(line for line in index.splitlines() if "[`nep-smartaccount-client-interop.md`]" in line)
        self.assertIn("Derivation", client_row)
        self.assertIn("issues/258", CLIENT.split("Related drafts pending NEP numbering", 1)[1].splitlines()[0])
        audit = (ROOT.parent / "docs/SA-CONSISTENCY-AUDIT.zh-CN.md").read_text(encoding="utf-8")
        self.assertIn(hashlib.sha256(SPEC.encode()).hexdigest(), audit)
        formal = (ROOT.parent / "docs/SA-FORMAL-VERIFICATION.zh-CN.md").read_text(encoding="utf-8")
        self.assertIn(f"{len(DRAFTS)} 份 NEP", formal)

    def test_preamble_and_topic(self):
        conversations = set()
        self.assertEqual(len(DRAFTS), 9)
        for name, draft in DRAFTS.items():
            with self.subTest(name=name):
                header = draft.split("```", 2)[1].splitlines()[1:]
                fields = dict(line.split(": ", 1) for line in header)
                self.assertEqual(fields["Type"], "Standard")
                self.assertEqual(fields["Status"], "Draft")
                self.assertRegex(fields["Author"], r"^[A-Za-z]+ [A-Za-z -]+$")
                url = fields["Discussions-To"]
                self.assertRegex(url, r"^https://github\.com/neo-project/proposals/issues/[1-9]\d*$")
                conversations.add(url)
                self.assertRegex(fields.get("Requires", "1"), r"^\d+(, \d+)*$")
                self.assertIn(VECTORS["profileDigest"], draft)
        self.assertEqual(len(conversations), len(DRAFTS))

    def test_paymaster_wire_vectors(self):
        draft = DRAFTS["nep-smartaccount-paymaster"]
        self.assertTrue(draft.isascii())
        self.assertIn("A failed check invalidates the entire candidate.", draft)
        self.assertIn("An ordinary transaction that faults after inclusion still pays its fees", draft)
        fields = dict(re.findall(r"^([A-Za-z0-9 ()]+?) +?= ([0-9a-f]+)(?: repeated \d+ times)?$", draft, re.M))

        def raw(name):
            return bytes.fromhex(fields[name])

        def digest(data):
            return hashlib.sha256(data).digest()

        terms = b"\x00" + b"".join(n.to_bytes(w, "little") for n, w in
            [(1_000_001, 4), (1_100_000, 4), (600_000_000, 8), (60_000_000_000, 8), (100, 4)])
        self.assertEqual(raw("terms"), terms)
        sponsor = raw("sponsorId20") * 20
        core = raw("core20")
        preimage = (b"NeoSA/FeePlan\x01" + int(fields["networkMagic"]).to_bytes(4, "little")
                    + core + sponsor + int(fields["epoch"]).to_bytes(8, "big")
                    + int(fields["rosterGen"]).to_bytes(8, "big") + raw("adminTxHash") * 32)
        self.assertEqual(len(preimage), 106)
        self.assertEqual(digest(preimage), raw("planId"))
        call = b"\x41" + digest(b"System.Contract.Call")[:4]

        def proxy(account_id):
            return (b"\x0c\x14" + account_id + b"\x12\xc0\x15\x0c\x06verify\x0c\x14" + core + call)

        witness = b"\x03\x0c\x01\x05\x3c" + proxy(sponsor)
        self.assertEqual(len(witness), 65)
        self.assertEqual(digest(witness), raw("SHA256(serialized fee witness)"))
        account = raw("accountId20")
        self.assertEqual(hashlib.new("ripemd160", digest(proxy(account))).digest(), raw("newProxy20"))
        script = (b"\x0c\x14" + account + b"\x11\xc0\x1f\x0c\x10bootstrapAccount\x0c\x14"
                  + core + call + b"\x0c\x20" + raw("planId") + b"\x45")
        self.assertEqual(len(script), 105)
        self.assertEqual(digest(script), raw("SHA256(script without transfer)"))
        script += (b"\x0b\x11\x0c\x14" + raw("newProxy20") + b"\x0c\x14" + raw("source20")
                   + b"\x14\xc0\x1f\x0c\x08transfer\x0c\x14" + raw("gasHash20") + call + b"\x39")
        self.assertEqual(len(script), 192)
        self.assertEqual(digest(script), raw("SHA256(script with transfer)"))

        # Scope bits change the plan terms. They do not change the fee witness.
        legal = {mode | invitation | source_flag
                 for mode in range(4) for invitation in (0, 0x80)
                 for source_flag in ((0, 0x40) if mode == 2 else (0,))}
        modes = re.findall(r"^\| `(0x[0-9A-F]{2})` \|", draft, re.M)
        self.assertCountEqual(modes, [f"0x{mode:02X}" for mode in legal])
        common = terms[1:]
        required = (b"\xc2" + common + raw("gasHash20") + (1).to_bytes(32, "little")
                    + (128).to_bytes(32, "little") + raw("source20") + raw("newProxy20"))
        self.assertEqual(len(required), 153)
        self.assertEqual(digest(required), raw("SHA256(migration terms)"))

        actor = raw("source20")
        target = b"\x54" * 20
        revision = (0x01020304).to_bytes(4, "little") + (0x0506).to_bytes(2, "little")
        offsets = re.findall(r"^\| (\d+) \| (\d+) \| ([A-Za-z]+) \|",
                             draft.split("#### Application action", 1)[1].split("####", 1)[0], re.M)
        self.assertEqual(offsets, [("29", "20", "target"), ("49", "4", "deploymentId"),
                                   ("53", "2", "updateCounter"), ("55", "4", "perUser"),
                                   ("59", "1", "methodLength")])
        self.assertIn("0C 14 <actor20> <arity> C0 1B 0C <methodLength> <method>", draft)
        for kind, mode, per_user, data, invitees, terms_len, script_len in (
            ("public", 0x03, 3, b"", b"", 66, 95),
            ("invited", 0x83, 1, b"\x07\x01", actor, 88, 99),
        ):
            with self.subTest(kind=kind):
                app_terms = (bytes([mode]) + common + target + revision
                             + per_user.to_bytes(4, "little") + b"\x05claim"
                             + bytes([len(data)]) + data + invitees)
                self.assertEqual(len(app_terms), terms_len)
                self.assertEqual(digest(app_terms), raw(f"SHA256({kind} action terms)"))
                args = (b"\x0c\x02" + data if data else b"") + b"\x0c\x14" + actor
                arity = b"\x12" if data else b"\x11"
                action = (b"\x0c\x20" + raw("planId") + b"\x45" + args + arity
                          + b"\xc0\x1b\x0c\x05claim\x0c\x14" + target + call + b"\x39")
                self.assertEqual(len(action), script_len)
                self.assertEqual(digest(action), raw(f"SHA256({kind} action script)"))

    def test_distinct_format_owners(self):
        for name, title, marker in [
            ("pq-native-witness", "Signature Algorithms", "Cross-Family Cryptographic Scheme Registry"),
            ("smartaccount-verification-script", "Verification Script", '0C 06 || UTF8("verify")'),
            ("smartaccount-paymaster", "Fee Sponsorship", 'ASCII("NeoSA/FeePlan")'),
            ("pq-keystore", "Private Key Encryption", 'AAD = UTF8("neo-pq-keystore")'),
            ("pq-key-derivation", "Key Derivation", "xi(schemeId, account, index) ="),
            ("pq-wallet", "NEP-6 Wallets", '"pqKeystore": {'),
        ]:
            with self.subTest(name=name):
                owner = "nep-" + name
                self.assertIn(owner, DRAFTS)
                self.assertIn(title, DRAFTS[owner].splitlines()[2])
                self.assertEqual([key for key, draft in DRAFTS.items() if marker in draft], [owner])

    def test_script_vectors_in_sdk(self):
        proxy = DRAFTS["nep-smartaccount-verification-script"]
        fixtures = VECTORS["fixtures"]
        genesis = fixtures["thresholdGenesis2of3"]
        pairs = [(fixtures["sampleAccountIdWireHex"], fixtures["smartAccountProxyScriptHex"],
                  fixtures["smartAccountProxyAddressBase58"]),
                 (genesis["accountIdWireHex"], genesis["proxyScriptHex"], genesis["proxyAddressBase58"])]
        for account, script, address in pairs:
            for value in (account, script, address):
                self.assertIn(value, proxy)
        source = """
          import { proxyScript } from './shared/nativeSmartAccount.mjs';
          import assert from 'node:assert/strict';
          for (const [id, script] of JSON.parse(process.argv[1]))
            assert.equal(Buffer.from(proxyScript(Buffer.from(id, 'hex'))).toString('hex'), script);
        """
        subprocess.run(["node", "--input-type=module", "-e", source, json.dumps(pairs)], cwd=ROOT.parent, check=True)

    def test_wallet_example(self):
        wallet = DRAFTS["nep-pq-wallet"].split("```json\n", 1)[1].split("\n```", 1)[0]
        record = DRAFTS["nep-pq-keystore"].split("```json\n", 1)[1].split("\n```", 1)[0]
        entry = json.loads(wallet)["accounts"][0]
        self.assertEqual(entry["extra"]["pqKeystore"], json.loads(record))
        script = base64.b64decode(entry["contract"]["script"], validate=True)
        self.assertEqual(len(script), 60)
        self.assertIn(script[2:22].hex(), DRAFTS["nep-pq-key-derivation"])
        source = """
          import { validateNep6PqAccountEntry } from './shared/pqKeystore.mjs';
          import { proxyScript, fromDisplayHash160 } from './shared/nativeSmartAccount.mjs';
          import assert from 'node:assert/strict';
          import { readFileSync } from 'node:fs';
          const entry = JSON.parse(readFileSync(0,'utf8')).accounts[0];
          const script = Buffer.from(entry.contract.script, 'base64');
          assert.deepEqual(Buffer.from(proxyScript(fromDisplayHash160(entry.extra.pqKeystore.meta.accountId))), script);
          assert.equal(validateNep6PqAccountEntry(entry), true);
          for (const mutate of [
            x => { x.extra.scheme = 1; }, x => { x.key = 'invalid'; },
            x => { x.extra.pqKeystore.addressHint = ''; }, x => { x.extra.curve = 'invalid'; }
          ]) {
            const copy = structuredClone(entry);
            mutate(copy);
            assert.throws(() => validateNep6PqAccountEntry(copy));
          }
        """
        subprocess.run(["node", "--input-type=module", "-e", source], cwd=ROOT.parent,
                       input=wallet, text=True, check=True)

    def test_requirements_and_tables(self):
        registry = json.loads((ROOT / "requirements.json").read_text(encoding="utf-8"))
        self.assertEqual({r["id"] for r in registry["requirements"]},
                         set(re.findall(r"REQ-SA-[A-Z]+-\d{3}", "\n".join(DRAFTS.values()))))
        for name, draft in DRAFTS.items():
            width = 0
            for number, line in enumerate(draft.splitlines(), 1):
                if line.startswith("|"):
                    count = len(re.findall(r"(?<!\\)\|", line))
                    self.assertEqual(width or count, count, (name, number))
                    self.assertEqual(line.count("`") % 2, 0, (name, number))
                    width = count
                else:
                    width = 0

    def test_abi(self):
        abi = json.loads((ROOT / "smartaccount-native.abi.json").read_text(encoding="utf-8"))
        table = ACCOUNT.split("#### 5.1", 1)[1].split("#### 5.2", 1)[0]
        expected = set()
        for method in abi["methods"]:
            args = ", ".join(p["name"] + ": " + p["type"] for p in method["parameters"])
            expected.add((method["name"], f"({args})", method["returntype"],
                          str(method["safe"]).lower(), method["callFlags"]))
        rows = [tuple(re.findall(r"`([^`]+)`", line.replace(r"\|", "|"))[:5])
                for line in table.splitlines() if line.startswith("| `")]
        self.assertCountEqual(rows, expected)
        events = table.split("**Events (13):**", 1)[1].split("\n", 1)[0]
        self.assertEqual(re.findall(r"`([^`]+)` \((\d+)\)", events),
                         [(e["name"] + "(" + ", ".join(p["name"] for p in e["parameters"]) + ")",
                           str(e["id"])) for e in abi["events"]])

    def test_profile_and_domains(self):
        embedded = WITNESS.split("```json\n", 1)[1].split("\n```", 1)[0]
        self.assertEqual(rfc8785.dumps(json.loads(embedded)), rfc8785.dumps(PROFILE))
        fx = VECTORS["fixtures"]
        self.assertIn(fx["smartAccountProxyScriptHex"], ACCOUNT)
        self.assertNotIn("nativeUnifiedVerifScriptHex", fx)
        for row in PROFILE["scheme"]:
            if row["keyBytes"] is None:
                continue
            inv = row["keyBytes"] + row["signatureBytes"] + 2
            size = inv + (2 if inv < 256 else 3 if inv < 65536 else 5)
            self.assertIn(f"| `{row['id']:02}` | `{size:,}` |", WITNESS)
            for factor in (300000, 300001):
                fee = (((65536 + row["verificationCpuUnits"]) * 1000 + 17381) * factor + 9999999) // 10000000
                line = next(entry for entry in WITNESS.split("### TC-4:", 1)[1].splitlines()
                            if entry.startswith(f"| `{row['id']:02}` |"))
                self.assertIn(f"`{fee:,}`", line)

    def test_boundaries(self):
        self.assertIn("NEP-30", ACCOUNT)
        self.assertIn("Transaction.Nonce", ACCOUNT)
        self.assertIn("0x04", DRAFTS["nep-pq-hardware-signer"])
        self.assertIn("MUST query the SmartAccount service", DRAFTS["nep-pq-hardware-signer"])
        self.assertIn("NEP-2", DRAFTS["nep-pq-keystore"])
        self.assertNotIn("at 0 fee", ACCOUNT)
        sdk = (ROOT.parent / "sdk/js/src/native/smartAccount.d.ts").read_text(encoding="utf-8")
        levels = re.search(r"export type PqSecurityLevel = (.*);", sdk)[1]
        for level in re.findall(r"'([a-z_]+)'", levels):
            self.assertIn(f"`{level}`", CLIENT)

    def test_recovery_fields_and_hardware_frame_counts(self):
        self.assertIn("[rid, targetSchemeId, targetKeyHash, readyHeight, endHeight, epoch, guardianGen]", ACCOUNT)
        transport = DRAFTS["nep-pq-hardware-signer"].split("#### 3.2", 1)[0]
        rows = [re.findall(r"\x60([\d,]+)\x60", line)[-5:] for line in transport.splitlines()
                if line.startswith("| `") and line.count("|") == 7]
        self.assertEqual(len(rows), 8)
        for row in rows:
            size, *counts = [int(value.replace(",", "")) for value in row]
            self.assertEqual(counts, [(size + cap - 1) // cap for cap in (48, 239, 228, 224)])
        self.assertNotIn("single-APDU", DRAFTS["nep-pq-hardware-signer"])
