"""Cross-check the address contract using independent vectors and recorded receipts."""
import json
from pathlib import Path
import unittest

from address_continuity import address, hash160, proxy, sha, target

ROOT = Path(__file__).resolve().parents[2]


def read(path):
    return json.loads((ROOT / path).read_text(encoding="utf-8-sig"))


class Continuity(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.vectors = read("protocol/vectors.json")
        cls.fx = cls.vectors["fixtures"]
        cls.account = bytes.fromhex(cls.fx["sampleAccountIdWireHex"])

    def test_native_call_contract(self):
        self.assertEqual(target().hex(), "8480150c393799ced53e53c5fa7e7d22f0c38d39")
        self.assertEqual(target().hex(), self.vectors["core"]["wireHex"])
        abi = read("protocol/smartaccount-native.abi.json")
        self.assertEqual(abi["profileParameterDigest"], self.vectors["profileDigest"])
        [entry] = [m for m in abi["methods"] if m["name"] == "verify"]
        self.assertEqual([(p["name"], p["type"]) for p in entry["parameters"]],
                         [("accountId", "Hash160"), ("proof", "ByteArray")])
        self.assertEqual((entry["returntype"], entry["safe"], entry["callFlags"]),
                         ("Boolean", True, "ReadOnly"))

    def test_only_identity_varies_between_single_and_threshold(self):
        fx = self.fx
        self.assertEqual(bytes.fromhex(fx["sampleKeyHash04Hex"])[:20], self.account)
        single = proxy(self.account)
        self.assertEqual(single.hex(), fx["smartAccountProxyScriptHex"])
        self.assertEqual(hash160(single).hex(), fx["smartAccountProxyAddressWireHex"])
        self.assertEqual(address(single), fx["smartAccountProxyAddressBase58"])
        th = fx["thresholdGenesis2of3"]
        members = [bytes.fromhex(k) for k in th["membersHex"]]
        self.assertEqual(members, sorted(set(members)))
        digest = sha(bytes((2, th["thresholdM"], len(members))) + b"".join(members))
        self.assertEqual(digest.hex(), th["genesisHashHex"])
        self.assertEqual(digest[:20].hex(), th["accountIdWireHex"])
        group = proxy(digest[:20])
        self.assertEqual(group.hex(), th["proxyScriptHex"])
        self.assertEqual(hash160(group).hex(), th["proxyAddressWireHex"])
        self.assertEqual(address(group), th["proxyAddressBase58"])
        self.assertEqual((len(single), len(group)), (60, 60))
        self.assertNotEqual(single[2:22], group[2:22])
        self.assertEqual(single[:2] + single[22:], group[:2] + group[22:])

    def test_id_boundary(self):
        for bad in (b"", bytes(20), b"x" * 19, b"x" * 21):
            with self.subTest(length=len(bad)), self.assertRaises(ValueError):
                proxy(bad)
        for valid in (bytes(19) + b"\x01", b"\xff" * 20):
            self.assertEqual(proxy(valid)[2:22], valid)

    def test_four_domains_bind_same_identity(self):
        fx = self.fx
        domains = self.vectors["signingDomains"]
        tx = bytes.fromhex(fx["txHashWireHex"])
        change = b"\x01" + bytes.fromhex(domains["DsaAdminRotate"]["payloadHashHex"])
        self.assertEqual(domains["DsaAdminRotate"]["payloadHashHex"],
                         domains["DsaGuardianInitiateRecovery"]["payloadHashHex"])
        msg = sha(domains["DsaMsg"]["appDomain"].encode()) + tx
        examples = (
            ("DsaTx", b"Tx", 0, tx, "digestHex"),
            ("DsaAdminRotate", b"Admin", 0, change, "digestHex"),
            ("DsaGuardianInitiateRecovery", b"Guardian", 1, change, "ridHex"),
            ("DsaMsg", b"Msg", 0, msg, "digestHex"),
        )
        for name, label, generation, payload, field in examples:
            with self.subTest(name=name):
                row = domains[name]
                preimage = (b"NeoSA/" + label + b"\x01" + fx["networkMagicMainnet"].to_bytes(4, "little")
                            + target() + self.account + (1).to_bytes(8) + generation.to_bytes(8) + payload)
                self.assertEqual(len(preimage), row["preimageBytes"])
                self.assertEqual(sha(preimage).hex(), row[field])

    def test_origin_and_fee_payer_do_not_change_identity(self):
        origin = read("tests/fixtures/sa-origin-v1.json")
        stable = hash160(proxy(bytes.fromhex(origin["originKeyHash"])[:20])).hex()
        self.assertEqual(stable, origin["proxyWireHex"])
        rows = read("docs/engineering/ORIGIN-FUNDING.json")
        self.assertEqual(len(rows), 4)
        self.assertEqual({(r["opening"], r["sponsored"]) for r in rows},
                         {(op, s) for op in ("bootstrap", origin["profile"]) for s in (False, True)})
        for row in rows:
            self.assertEqual(row["proxyWireHex"], stable)
            self.assertEqual((row["epoch"], row["scheme"]),
                             (1, 4) if row["opening"] == "bootstrap" else (2, 1))
            self.assertEqual(row["openingBalance"], 0 if row["sponsored"] else row["total"])
            self.assertEqual((row["empty"], row["shortByOne"], row["exact"]),
                             ("InsufficientFunds", "InsufficientFunds", "Succeed"))

    def test_same_and_cross_algorithm_archive(self):
        for archive in ("iara", "iara/public"):
            self._check_archive(archive)

    def _check_archive(self, archive):
        for filename, nodes, expected in (
            ("VERIFICATION", 1, [("opening", 4, 4, 1), ("payment", 4, 4, 1),
                                 ("rotation", 4, 1, 2), ("rotatedPayment", 1, 1, 2)]),
            ("PQ-ROTATION", 4, [("openingPayment", 4, 4, 1), ("rotation", 4, 4, 2),
                                ("rotatedPayment", 4, 4, 2)]),
        ):
            with self.subTest(archive=archive, scenario=filename):
                doc = read(f"docs/engineering/{archive}/NEO-EXPRESS-{filename}.json")
                # The iara receipts predate the measured CPU pricing/profile update; keep
                # their original digest bound to the archived evidence.
                self.assertEqual(doc["profileDigest"],
                    "88f02d97b331c6e086b44a22c886d4975eea458cdb223036a2fd229b30435c35")
                self.assertEqual(doc["consensusNodes"], nodes)
                self.assertEqual(doc["coreHash"], "0x" + target()[::-1].hex())
                account = bytes.fromhex(doc["accountId"].removeprefix("0x"))[::-1]
                script = proxy(account)
                self.assertEqual(script.hex(), doc["verificationScript"])
                self.assertEqual(address(script), doc["proxy"])
                results = doc["results"]
                self.assertEqual([(r["stage"], r["signingScheme"], r["custodyScheme"], r["epoch"])
                                  for r in results], expected)
                self.assertTrue(all(r["vmState"] == "HALT" for r in results))
                self.assertIn("AccountCreated", results[0]["events"])
                self.assertIn("CustodyRotated", results[-2]["events"])
                self.assertIn("Transfer", results[-1]["events"])
                rotation = doc if filename == "PQ-ROTATION" else doc["pqRotation"]
                first = rotation["initialPublicDigest"]
                rotated = rotation["rotatedPublicDigest"]
                for digest in (first, rotated):
                    self.assertRegex(digest, r"^[0-9a-f]{64}$")
                original = proxy(bytes.fromhex(first)[:20])
                self.assertEqual(original.hex(), rotation["verificationScript"])
                self.assertEqual(address(original), rotation["proxy"])
                self.assertNotEqual(address(proxy(bytes.fromhex(rotated)[:20])), rotation["proxy"])
                self.assertEqual([(r["stage"], r["signingPublicDigest"], r["custodyPublicDigest"], r["epoch"])
                                  for r in rotation["results"]],
                                 [("openingPayment", first, first, 1), ("rotation", first, rotated, 2),
                                  ("rotatedPayment", rotated, rotated, 2)])
