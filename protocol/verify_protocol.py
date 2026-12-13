#!/usr/bin/env python3
"""Independent fail-closed verifier for SmartAccount & Post-Quantum Protocol (Witness-First)."""
import hashlib
import json
import re
import struct
import sys
import unicodedata
from pathlib import Path

import rfc8785

ROOT = Path(__file__).resolve().parent
SPEC_PATH = ROOT / "NEO_SmartAccount_Protocol.md"
PROFILE_PATH = ROOT / "profile.json"
ABI_PATH = ROOT / "smartaccount-native.abi.json"
VECTORS_PATH = ROOT / "vectors.json"
REQ_PATH = ROOT / "requirements.json"
NEPS_DIR = ROOT / "neps"


def sha256(data: bytes) -> bytes:
    return hashlib.sha256(data).digest()


def hash160(data: bytes) -> bytes:
    return hashlib.new("ripemd160", sha256(data)).digest()


BASE58_ALPHABET = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz"


def neo_address(wire20: bytes) -> str:
    payload = bytes([0x35]) + wire20
    raw = payload + sha256(sha256(payload))[:4]
    num = int.from_bytes(raw, "big")
    chars = []
    while num > 0:
        num, rem = divmod(num, 58)
        chars.append(BASE58_ALPHABET[rem])
    leading = len(raw) - len(raw.lstrip(b"\x00"))
    return ("1" * leading) + "".join(reversed(chars))


def push_bytes(data: bytes) -> bytes:
    n = len(data)
    if n <= 255:
        return bytes([0x0C, n]) + data
    if n <= 65535:
        return b"\x0d" + struct.pack("<H", n) + data
    return b"\x0e" + struct.pack("<I", n) + data


def jcs_string(value: str) -> str:
    out = ['"']
    for ch in value:
        code = ord(ch)
        if ch == '"':
            out.append('\\"')
        elif ch == "\\":
            out.append("\\\\")
        elif code < 0x20:
            out.append("\\u%04x" % code)
        else:
            out.append(ch)
    out.append('"')
    return "".join(out)


def hand_jcs(value) -> str:
    if value is None:
        return "null"
    if value is True:
        return "true"
    if value is False:
        return "false"
    if type(value) is int:
        return str(value)
    if type(value) is str:
        return jcs_string(value)
    if type(value) is list:
        return "[" + ",".join(hand_jcs(x) for x in value) + "]"
    if type(value) is dict:
        keys = sorted(value.keys(), key=lambda k: k.encode("utf-16-be"))
        return "{" + ",".join(jcs_string(k) + ":" + hand_jcs(value[k]) for k in keys) + "}"
    raise ValueError(type(value))


def main():
    errors = []
    def check(cond, msg):
        if not cond:
            errors.append(msg)

    profile = json.loads(PROFILE_PATH.read_text(encoding="utf-8"))
    abi = json.loads(ABI_PATH.read_text(encoding="utf-8"))
    vectors = json.loads(VECTORS_PATH.read_text(encoding="utf-8"))
    reqs = json.loads(REQ_PATH.read_text(encoding="utf-8"))
    spec_text = SPEC_PATH.read_text(encoding="utf-8")

    # 1. RFC 8785 JCS vs hand-written JCS vs ABI/vectors/spec
    jcs_ref = rfc8785.dumps(profile)
    jcs_hw = hand_jcs(profile).encode("utf-8")
    check(jcs_ref == jcs_hw, "RFC 8785 mismatch vs hand-written JCS")
    digest = sha256(b"NeoSmartAccount/Profile" + jcs_ref).hex()
    check(len(jcs_ref) == 1627 and vectors["profileJcsBytes"] == 1627, f"JCS len {len(jcs_ref)}")
    check(abi["profileParameterDigest"] == digest, "ABI digest mismatch")
    check(vectors["profileDigest"] == digest, "Vectors digest mismatch")
    check(vectors["profileSha256"] == sha256(PROFILE_PATH.read_bytes()).hex(), "Vectors profileSha256 mismatch")
    check(digest in spec_text, "Spec missing profileDigest")

    # 2. Core 38 B derivation & interop4
    core_script = bytes.fromhex(vectors["core"]["scriptHex"])
    check(len(core_script) == 38, "Core script != 38 B")
    check(hash160(core_script).hex() == vectors["core"]["wireHex"], "Core wireHex mismatch")
    check("0x" + hash160(core_script)[::-1].hex() == "0x398dc3f0227d7efac5533ed5ce9937390c158084", "Core display mismatch")
    check(sha256(b"System.Crypto.CheckSigGeneric")[:4].hex() == "2d9c4132", "CheckSigGeneric interop4 mismatch")
    check(sha256(b"System.Contract.Call")[:4].hex() == "627d5b52", "Contract.Call interop4 mismatch")

    # 3. 39 B native script & 60 B proxy script + Neo N3 Base58Check (0x35 || wire20)
    fix = vectors["fixtures"]
    native_script = bytes.fromhex(fix["nativeUnifiedVerifScriptHex"])
    check(len(native_script) == 39, "Native unified script != 39 B")
    native_addr_wire = hash160(native_script)
    check(native_addr_wire.hex() == fix["nativeUnifiedAddressWireHex"], "Native address mismatch")
    check(neo_address(native_addr_wire) == fix["nativeUnifiedAddressBase58"], "Native Base58Check address mismatch")
    check(fix["nativeUnifiedCommitmentCHex"] == fix["sampleKeyHash04Hex"], "Track A commitment must match unified keyHash")
    check(fix["nativeUnifiedAddressBase58"] == "Ng1qqttnacsrrihgAQ1ZUNETZDcGUATtLK", "Native Base58Check pin mismatch")
    proxy_script = bytes.fromhex(fix["smartAccountProxyScriptHex"])
    check(len(proxy_script) == 60, "SmartAccount proxy script != 60 B")
    check(proxy_script[22:25] == bytes([0x12, 0xC0, 0x15]), "proxyScript must use PUSH2 PACK PUSH5(ReadOnly)")
    proxy_addr_wire = hash160(proxy_script)
    check(proxy_addr_wire.hex() == fix["smartAccountProxyAddressWireHex"], "Proxy address mismatch")
    check(neo_address(proxy_addr_wire) == fix["smartAccountProxyAddressBase58"], "Proxy Base58Check address mismatch")
    check(fix["smartAccountProxyAddressBase58"] == "NcPhtxey1bKhrn31BFPXd8xnpFFQhuavov", "Proxy Base58Check pin mismatch")

    tg = fix["thresholdGenesis2of3"]
    tg_members = [bytes.fromhex(m) for m in tg["membersHex"]]
    check(tg_members == sorted(tg_members) and len(tg_members) == 3 and tg["thresholdM"] == 2, "thresholdGenesis roster invalid")
    tg_hash = sha256(bytes([0x02, 2, 3]) + b"".join(tg_members))
    check(tg_hash.hex() == tg["genesisHashHex"], "thresholdGenesis hash mismatch")
    check(tg_hash[:20].hex() == tg["accountIdWireHex"], "thresholdGenesis accountId mismatch")
    tg_proxy_script = bytes.fromhex(tg["proxyScriptHex"])
    check(len(tg_proxy_script) == 60 and hash160(tg_proxy_script).hex() == tg["proxyAddressWireHex"], "thresholdGenesis proxy script mismatch")
    check(neo_address(bytes.fromhex(tg["proxyAddressWireHex"])) == tg["proxyAddressBase58"], "thresholdGenesis Base58 mismatch")

    # 4. Signing domains & schemeMetrics independent recomputation from fixtures
    sd = vectors["signingDomains"]
    magic_mainnet = fix["networkMagicMainnet"]
    tx_hash_wire = bytes.fromhex(fix["txHashWireHex"])
    core20_wire = hash160(core_script)
    sample_key_hash_04 = bytes.fromhex(fix["sampleKeyHash04Hex"])
    account_id_wire = bytes.fromhex(fix["sampleAccountIdWireHex"])
    check(account_id_wire == sample_key_hash_04[:20], "accountId != keyHash[0..19]")

    dnative_pre = struct.pack("<I", magic_mainnet) + tx_hash_wire + bytes([0x04])
    check(dnative_pre.hex() == sd["Dnative"]["preimageHex"] and len(dnative_pre) == 37, "Dnative preimage mismatch")
    check(sha256(dnative_pre).hex() == sd["Dnative"]["digestHex"], "Dnative digest mismatch")

    dsatx_pre = b"NeoSA/Tx\x01" + struct.pack("<I", magic_mainnet) + core20_wire + account_id_wire + struct.pack(">QQ", 1, 0) + tx_hash_wire
    check(dsatx_pre.hex() == sd["DsaTx"]["preimageHex"] and len(dsatx_pre) == 101, "DsaTx preimage mismatch")
    check(sha256(dsatx_pre).hex() == sd["DsaTx"]["digestHex"], "DsaTx digest mismatch")

    def admin_digest(ep: int, rg: int, action: int, payload32: bytes) -> bytes:
        pre = b"NeoSA/Admin\x01" + struct.pack("<I", magic_mainnet) + core20_wire + account_id_wire + struct.pack(">QQ", ep, rg) + bytes([action]) + payload32
        check(len(pre) == 105, f"DsaAdmin action {action:#x} preimage != 105 B")
        return sha256(pre)

    new_kh_07 = sha256(b"\x07" + b"\x77" * 32)
    expiry_block = 1_234_567

    rot_ph = sha256(b"\x07" + new_kh_07 + struct.pack("<I", expiry_block))
    check(rot_ph.hex() == sd["DsaAdminRotate"]["payloadHashHex"], "DsaAdminRotate payloadHash mismatch")
    check(admin_digest(1, 0, 0x01, rot_ph).hex() == sd["DsaAdminRotate"]["digestHex"], "DsaAdminRotate digest mismatch")

    members = sorted([sample_key_hash_04, new_kh_07, sha256(b"\x01" + b"\x02" * 33)])
    prop_ph = sha256(struct.pack("<I", expiry_block) + bytes([2, 3]) + b"".join(members))
    prop_rid = admin_digest(1, 0, 0x02, prop_ph)
    check(prop_ph.hex() == sd["DsaAdminProposeThreshold"]["payloadHashHex"], "DsaAdminProposeThreshold payloadHash mismatch")
    check(prop_rid.hex() == sd["DsaAdminProposeThreshold"]["ridHex"], "DsaAdminProposeThreshold rid mismatch")

    check(admin_digest(2, 1, 0x03, prop_rid).hex() == sd["DsaAdminCancelThreshold"]["digestHex"], "DsaAdminCancelThreshold digest mismatch")

    gs = sd["DsaAdminGrantSession"]
    sess_kh = bytes.fromhex(gs["sessionKeyHashHex"])
    allowed_wire = bytes.fromhex(gs["allowedContractWireHex"])
    check(allowed_wire != bytes(20) and allowed_wire != core20_wire and allowed_wire != proxy_addr_wire, "GrantSession fixture allowedContract violates safety invariant")
    grant_ph = sha256(
        sess_kh
        + bytes([gs["scopeMode"]])
        + allowed_wire
        + struct.pack("<I", gs["validUntilBlock"])
        + struct.pack("<Q", gs["maxFeePerTxDatoshi"])
        + struct.pack("<I", expiry_block)
        + struct.pack(">Q", gs["sessionEpoch"])
    )
    check(grant_ph.hex() == gs["payloadHashHex"], "DsaAdminGrantSession payloadHash mismatch")
    check(admin_digest(1, 0, 0x04, grant_ph).hex() == gs["digestHex"], "DsaAdminGrantSession digest mismatch")

    rev_ph = sha256(bytes.fromhex(sd["DsaAdminRevokeSession"]["sessionKeyHashHex"]) + struct.pack("<I", expiry_block))
    check(rev_ph.hex() == sd["DsaAdminRevokeSession"]["payloadHashHex"], "DsaAdminRevokeSession payloadHash mismatch")
    check(admin_digest(1, 0, 0x05, rev_ph).hex() == sd["DsaAdminRevokeSession"]["digestHex"], "DsaAdminRevokeSession digest mismatch")

    guardians = sorted([sample_key_hash_04, new_kh_07, sha256(b"\x01" + b"\x03" * 33)])
    sg_gen = sd["DsaAdminSetGuardians"]["guardianGen"]
    sg_ph = sha256(struct.pack("<I", expiry_block) + struct.pack(">Q", sg_gen) + bytes([2, 3]) + b"".join(guardians))
    check(sg_ph.hex() == sd["DsaAdminSetGuardians"]["payloadHashHex"], "DsaAdminSetGuardians payloadHash mismatch")
    check(admin_digest(1, 0, 0x06, sg_ph).hex() == sd["DsaAdminSetGuardians"]["digestHex"], "DsaAdminSetGuardians digest mismatch")

    rec_ph = sha256(b"\x07" + new_kh_07 + struct.pack("<I", expiry_block))
    rec_pre = b"NeoSA/Guardian\x01" + struct.pack("<I", magic_mainnet) + core20_wire + account_id_wire + struct.pack(">QQ", 1, 1) + b"\x01" + rec_ph
    check(len(rec_pre) == 108 and sd["DsaGuardianInitiateRecovery"]["preimageBytes"] == 108, "DsaGuardian preimage != 108 B")
    rec_rid = sha256(rec_pre)
    check(rec_ph.hex() == sd["DsaGuardianInitiateRecovery"]["payloadHashHex"], "DsaGuardianInitiateRecovery payloadHash mismatch")
    check(rec_rid.hex() == sd["DsaGuardianInitiateRecovery"]["ridHex"], "DsaGuardianInitiateRecovery rid mismatch")

    check(admin_digest(1, 0, 0x07, rec_rid).hex() == sd["DsaAdminCancelRecovery"]["digestHex"], "DsaAdminCancelRecovery digest mismatch")

    rev_all_ph = sha256(struct.pack("<I", expiry_block) + struct.pack(">Q", 0))
    check(rev_all_ph.hex() == sd["DsaAdminRevokeAllSessions"]["payloadHashHex"], "DsaAdminRevokeAllSessions payloadHash mismatch")
    check(admin_digest(1, 0, 0x08, rev_all_ph).hex() == sd["DsaAdminRevokeAllSessions"]["digestHex"], "DsaAdminRevokeAllSessions digest mismatch")

    sg3 = sd["DsaAdminSetGuardiansGen3"]
    check(sg3["guardianGen"] == 3, "DsaAdminSetGuardiansGen3 guardianGen must be 3")
    sg3_ph = sha256(struct.pack("<I", expiry_block) + struct.pack(">Q", 3) + bytes([2, 3]) + b"".join(guardians))
    check(sg3_ph.hex() == sg3["payloadHashHex"], "DsaAdminSetGuardiansGen3 payloadHash mismatch")
    check(admin_digest(1, 0, 0x06, sg3_ph).hex() == sg3["digestHex"], "DsaAdminSetGuardiansGen3 digest mismatch")

    ra7 = sd["DsaAdminRevokeAllSessionsEpoch7"]
    check(ra7["sessionEpoch"] == 7, "DsaAdminRevokeAllSessionsEpoch7 sessionEpoch must be 7")
    ra7_ph = sha256(struct.pack("<I", expiry_block) + struct.pack(">Q", 7))
    check(ra7_ph.hex() == ra7["payloadHashHex"], "DsaAdminRevokeAllSessionsEpoch7 payloadHash mismatch")
    check(admin_digest(1, 0, 0x08, ra7_ph).hex() == ra7["digestHex"], "DsaAdminRevokeAllSessionsEpoch7 digest mismatch")

    app_dom_sha = sha256(sd["DsaMsg"]["appDomain"].encode("utf-8"))
    dsamsg_pre = b"NeoSA/Msg\x01" + struct.pack("<I", magic_mainnet) + core20_wire + account_id_wire + struct.pack(">QQ", 1, 0) + app_dom_sha + tx_hash_wire
    check(dsamsg_pre.hex() == sd["DsaMsg"]["preimageHex"] and len(dsamsg_pre) == 134, "DsaMsg preimage != 134 B")
    check(sha256(dsamsg_pre).hex() == sd["DsaMsg"]["digestHex"], "DsaMsg digest mismatch")

    # 4b. Verify schemeMetrics against profile.json
    check(len(vectors["schemeMetrics"]) == len(profile["scheme"]), "schemeMetrics count mismatch")
    for s, row in zip(profile["scheme"], vectors["schemeMetrics"]):
        check(row["id"] == s["id"] and row["name"] == s["name"] and row["launchStatus"] == s["launchStatus"], f"schemeMetrics header mismatch for {s['id']}")
        if s["keyBytes"] is None:
            check(row["keyBytes"] is None and row["signatureBytes"] is None, f"schemeMetrics reserved-null mismatch for {s['id']}")
            continue
        pk_b, sig_b, cpu = s["keyBytes"], s["signatureBytes"], s["verificationCpuUnits"]
        exp_native_inv = 1 + len(push_bytes(bytes(pk_b))) + len(push_bytes(bytes(sig_b)))
        exp_native_gas = ((cpu * 1000 + 7242) * 300_000 + 9_999_999) // 10_000_000
        exp_db_row = 37 + 1 + pk_b
        exp_sa_inv = len(push_bytes(bytes(1 + sig_b)))
        exp_sa_gas = (((32768 + profile["baseCpuUnits"] + cpu) * 1000 + 17381) * 300_000 + 9_999_999) // 10_000_000
        check(row["nativeUnifiedInvocationBytes"] == exp_native_inv, f"scheme {s['id']} nativeUnifiedInvocationBytes mismatch")
        check(row["nativeUnifiedGasAtF300k"] == exp_native_gas, f"scheme {s['id']} nativeUnifiedGasAtF300k mismatch")
        check(row["dbKeyRowBytes"] == exp_db_row and row["storageFeeDatoshiAt100k"] == exp_db_row * 100_000, f"scheme {s['id']} storage fee mismatch")
        check(row["smartAccountSingleInvocationBytes"] == exp_sa_inv, f"scheme {s['id']} smartAccountSingleInvocationBytes mismatch")
        check(row["smartAccountSingleGasAtF300k"] == exp_sa_gas, f"scheme {s['id']} smartAccountSingleGasAtF300k mismatch")
        exp_max_m = 0
        for m_try in range(1, 11):
            t_inv = len(push_bytes(bytes(3 + m_try * sig_b)))
            t_gas = (((32768 + profile["baseCpuUnits"] + m_try * cpu) * 1000 + 17381) * 300_000 + 9_999_999) // 10_000_000
            if t_inv <= profile["witnessInvocationMaxBytes"] and t_gas <= 150_000_000:
                exp_max_m = m_try
        exp_max_proof = 3 + exp_max_m * sig_b if exp_max_m else None
        exp_max_inv = len(push_bytes(bytes(exp_max_proof))) if exp_max_proof else None
        exp_max_gas = (((32768 + profile["baseCpuUnits"] + exp_max_m * cpu) * 1000 + 17381) * 300_000 + 9_999_999) // 10_000_000 if exp_max_m else None
        check(row["maxThresholdM_under67kAnd150M"] == exp_max_m, f"scheme {s['id']} maxThresholdM mismatch")
        check(row["maxThresholdProofBytes"] == exp_max_proof, f"scheme {s['id']} maxThresholdProofBytes mismatch")
        check(row["maxThresholdInvocationBytes"] == exp_max_inv, f"scheme {s['id']} maxThresholdInvocationBytes mismatch")
        check(row["maxThresholdGasAtF300k"] == exp_max_gas, f"scheme {s['id']} maxThresholdGasAtF300k mismatch")

    # 4c. Independently verify Layer-2 vectors (BIP39, neo-pq-seed/v1, neo-pq-slh128s/v1, Dmsg, hardware framing & firmware KAT)
    l2 = vectors.get("layer2Vectors")
    check(isinstance(l2, dict), "vectors.json missing layer2Vectors")
    if isinstance(l2, dict):
        def pbkdf2_bip39(mn: str, pp: str = "") -> bytes:
            return hashlib.pbkdf2_hmac(
                "sha512",
                unicodedata.normalize("NFKD", mn).encode("utf-8"),
                ("mnemonic" + unicodedata.normalize("NFKD", pp)).encode("utf-8"),
                2048,
                64,
            )

        abandon12 = ("abandon " * 11) + "about"
        zoo24 = ("zoo " * 23) + "vote"
        zoo_root = pbkdf2_bip39(zoo24, "")
        check(l2["bip39"]["abandon12TrezorRootSeedHex"] == pbkdf2_bip39(abandon12, "TREZOR").hex(), "BIP39 abandon12+TREZOR mismatch")
        check(l2["bip39"]["abandon12EmptyRootSeedHex"] == pbkdf2_bip39(abandon12, "").hex(), "BIP39 abandon12+empty mismatch")
        check(l2["bip39"]["zoo24EmptyRootSeedHex"] == zoo_root.hex(), "BIP39 zoo24+empty mismatch")

        pq_seed = l2["pqSeedV1"]
        check(pq_seed["preimageBytes"] == 88 and len(pq_seed["zoo24Vectors"]) == 16, "pqSeedV1 grid count mismatch")
        for row in pq_seed["zoo24Vectors"]:
            pre88 = b"\x0eneo-pq-seed/v1" + bytes([row["schemeId"]]) + struct.pack(">II", row["account"], row["index"]) + zoo_root
            check(len(pre88) == 88 and hashlib.shake_256(pre88).digest(32).hex() == row["xiHex"], f"pqSeedV1 xi mismatch {row}")
        xi07 = hashlib.shake_256(b"\x0eneo-pq-seed/v1\x07" + struct.pack(">II", 0, 0) + zoo_root).digest(32)
        check(pq_seed["slh128sExpanded48Hex"] == hashlib.shake_256(b"\x11neo-pq-slh128s/v1" + xi07).digest(48).hex(), "neo-pq-slh128s/v1 48B mismatch")
        csg4 = bytes.fromhex("2d9c4132")
        kh04 = bytes.fromhex(pq_seed["mldsa65Xi04_0_0KeyHashHex"])
        check(neo_address(hash160(push_bytes(kh04) + b"\x41" + csg4)) == "NYu4LAN2eQexnjDUbVqMYLizhdqJjLhNt6", "xi(04,0,0) Track A address mismatch")
        pk01_watch = bytes.fromhex(pq_seed["watchOnlyP256PublicKeyHex"])
        kh01_watch = sha256(b"\x01" + pk01_watch)
        check(pq_seed["watchOnlyP256KeyHashHex"] == kh01_watch.hex(), "watch-only P-256 keyHash mismatch")
        check(neo_address(hash160(push_bytes(kh01_watch) + b"\x41" + csg4)) == "NQ47j3VVpUSUfXCL8c42RfKFQMCo7uUBgH", "watch-only P-256 Track A address mismatch")

        dm = l2["dmsg"]
        app_b = dm["appId"].encode("utf-8")
        msg_b = dm["message"].encode("utf-8")
        for mag, sid, key in [
            (168496141, 4, "testMagic168496141Scheme04DigestHex"),
            (168496141, 1, "testMagic168496141Scheme01DigestHex"),
            (860833102, 4, "mainnet860833102Scheme04DigestHex"),
        ]:
            pre_dm = struct.pack("<I", mag) + b"\x11neo-native-msg/v1" + bytes([sid]) + struct.pack(">I", len(app_b)) + app_b + msg_b
            check(len(pre_dm) == 107 and sha256(pre_dm).hex() == dm[key], f"Dmsg mismatch for {key}")

        hw = l2["hardwareSigner"]
        check(hw["frameMagicAscii"] == "SA" and hw["frameHeaderBytes"] == 16, "Hardware frame header spec mismatch")
        for row_label, entry in hw["chunkMatrix"].items():
            tot = entry["totalBytes"]
            for tr, cap in hw["usablePayloadBytes"].items():
                check(entry["chunks"][tr] == (tot + cap - 1) // cap, f"Hardware chunk count mismatch {row_label}/{tr}")

        # Cross-check Layer-2 KAT presence directly inside NEP markdowns
        derivation_txt = (NEPS_DIR / "nep-pq-key-derivation.md").read_text(encoding="utf-8")
        ci_txt = (NEPS_DIR / "nep-smartaccount-client-interop.md").read_text(encoding="utf-8")
        hw_txt = (NEPS_DIR / "nep-pq-hardware-signer.md").read_text(encoding="utf-8")
        for row in pq_seed["zoo24Vectors"]:
            check(row["xiHex"] in derivation_txt, f"nep-pq-key-derivation.md missing xi KAT {row['xiHex']}")
        check(l2["bip39"]["abandon12TrezorRootSeedHex"] in derivation_txt, "nep-pq-key-derivation.md missing abandon12+TREZOR rootSeed")
        check(l2["bip39"]["abandon12EmptyRootSeedHex"] in derivation_txt, "nep-pq-key-derivation.md missing abandon12+empty rootSeed")
        for key in ("testMagic168496141Scheme04DigestHex", "testMagic168496141Scheme01DigestHex", "mainnet860833102Scheme04DigestHex"):
            check(dm[key] in ci_txt, f"nep-smartaccount-client-interop.md missing Dmsg KAT {dm[key]}")
        fw_kat = hw["firmwareKat04"]
        check(fw_kat["vendorPkSha256Hex"] in hw_txt, "nep-pq-hardware-signer.md missing vendor pk SHA-256")
        check(fw_kat["firmwareImageSha256Hex"] in hw_txt, "nep-pq-hardware-signer.md missing firmware image SHA-256")
        check(fw_kat["deterministicRndZeroSigSha256Hex"] in hw_txt, "nep-pq-hardware-signer.md missing deterministic firmware sig SHA-256")

    # 5. ABI 23 methods / 13 events parity with spec
    check(len(abi["methods"]) == 23, f"Expected 23 ABI methods, got {len(abi['methods'])}")
    check(len(abi["events"]) == 13, f"Expected 13 ABI events, got {len(abi['events'])}")
    for m in abi["methods"]:
        check(f"`{m['name']}(" in spec_text, f"Spec missing ABI method {m['name']}")
    for ev in abi["events"]:
        check(f"`{ev['name']}`" in spec_text, f"Spec missing ABI event {ev['name']}")

    # 6. Requirements registry check
    ids = [r["id"] for r in reqs["requirements"]]
    check(len(ids) == len(set(ids)), "Duplicate REQ-SA IDs")
    for r in reqs["requirements"]:
        check(re.fullmatch(r"REQ-SA-[A-Z]+-\d{3}", r["id"]) is not None, f"Bad REQ ID {r['id']}")
        check(r["specAnchor"] in spec_text, f"Unresolved specAnchor: {r['specAnchor']}")

    # 7. NEP-1 compliance & zero stale leakage across all NEPs
    nep_files = [
        NEPS_DIR / "nep-pq-native-witness.md",
        NEPS_DIR / "nep-smartaccount.md",
        NEPS_DIR / "nep-pq-key-derivation.md",
        NEPS_DIR / "nep-smartaccount-verification-script.md",
        NEPS_DIR / "nep-pq-wallet.md",
        NEPS_DIR / "nep-pq-keystore.md",
        NEPS_DIR / "nep-smartaccount-client-interop.md",
        NEPS_DIR / "nep-pq-hardware-signer.md",
    ]
    actual_nep_names = sorted(p.name for p in NEPS_DIR.glob("nep-*.md"))
    expected_nep_names = sorted(p.name for p in nep_files)
    check(actual_nep_names == expected_nep_names, f"Unexpected NEP directory inventory: {actual_nep_names} != {expected_nep_names}")
    req_sections = ["Abstract", "Motivation", "Specification", "Rationale", "Backwards Compatibility", "Test Cases", "Implementations"]
    forbidden_tokens = [
        "executeUserOp", "validateUserOp", "UserOperation", "Hscope5", "getOperationDigest",
        "NonceChannelOpened", "NonceChannelExhausted", "07cdbe33", "66.610", "StorageKey.PrefixLength",
        "three protocol signing domains", "three protocol consensus domains",
        "neo-sa-operator-backup", "Legacy AA-to-SA",
        "fa952e80d62a5dfc", "NTpyeWYFFJF7pdJPTVjW1pffHRuZWuLgmg",
        "NT5wgyo1tSajuBomfuMbC4NRz9i8njdFck", "NcudmDBUUhVK6pB9d57XbXzUo4L1d9Yocb",
    ]
    # The singleton itself is height-gated. A disabled network cannot promise
    # an RPC result from a contract it has not deployed (REQ-SA-ACT-001).
    check("未启用返回 `-1`" not in spec_text, "Disabled Track B cannot guarantee getProtocolInfo()")
    for nf in nep_files:
        if not nf.exists():
            errors.append(f"Missing NEP file: {nf.name}")
            continue
        txt = nf.read_text(encoding="utf-8")
        check("`activationHeight = -1` when Track B is disabled" not in txt
              and "`activationHeight = -1` in `getProtocolInfo()` when disabled" not in txt,
              f"{nf.name} promises getProtocolInfo() from a disabled singleton")
        cjk = [c for c in txt if "\u4e00" <= c <= "\u9fff"]
        check(len(cjk) == 0, f"{nf.name} contains {len(cjk)} CJK chars")
        m_title = re.search(r"^Title:\s*(.+)$", txt, re.M)
        check(m_title is not None and len(m_title.group(1).strip()) <= 44, f"{nf.name} Title invalid or >44 chars")
        for hdr in ["NEP:", "Title:", "Author:", "Discussions-To:", "Status:", "Type:", "Created:"]:
            check(hdr in txt[:500], f"{nf.name} missing header {hdr}")
        headings = re.findall(r"^## (.+)$", txt, re.M)
        check(headings[:len(req_sections)] == req_sections, f"{nf.name} bad NEP-1 section order: {headings}")
        check("## Copyright" not in txt, f"{nf.name} must not have Copyright section")
        check(digest in txt, f"{nf.name} missing profileDigest {digest}")
        for tok in forbidden_tokens:
            check(tok not in txt, f"{nf.name} contains forbidden legacy token: {tok}")
        check("7,864,565" not in txt, f"{nf.name} contains 1-datoshi fee typo 7,864,565 (should be 7,864,564)")
        if nf.name == "nep-smartaccount-client-interop.md":
            check("BE64(guardianGen)` inside `SetGuardians` (`0x06`), `CancelRecovery`" not in txt, f"{nf.name} contains stale guardianGen table wording")

    # 8. NEP README SHA-256, line, and byte table matches actual file digests
    repo_root = ROOT.parent
    neps_readme = (NEPS_DIR / "README.md").read_text(encoding="utf-8")
    for nf in nep_files:
        raw_bytes = nf.read_bytes()
        actual_sha = hashlib.sha256(raw_bytes).hexdigest()
        actual_lines = raw_bytes.decode("utf-8").count("\n")
        actual_bytes = len(raw_bytes)
        m_row = re.search(
            rf"\|\s*\[`{re.escape(nf.name)}`\]\({re.escape(nf.name)}\)\s*\|[^|]*\|[^|]*\|[^|]*\|[^|]*\|[^|]*\|\s*(\d+)\s*\|\s*([\d,]+)\s*\|\s*`([0-9a-f]{{64}})`\s*\|",
            neps_readme,
        )
        check(m_row is not None, f"neps/README.md missing row for {nf.name}")
        if m_row is not None:
            check(int(m_row.group(1)) == actual_lines, f"neps/README.md lines mismatch for {nf.name}: {m_row.group(1)} != {actual_lines}")
            check(int(m_row.group(2).replace(",", "")) == actual_bytes, f"neps/README.md bytes mismatch for {nf.name}: {m_row.group(2)} != {actual_bytes}")
            check(m_row.group(3) == actual_sha, f"neps/README.md sha256 mismatch for {nf.name}: {m_row.group(3)} != {actual_sha}")

    # 9. contracts/native/profile.json & docs/SA-NATIVE-OPEN-BOUNDARIES.json parity
    native_profile = json.loads((repo_root / "contracts/native/profile.json").read_text(encoding="utf-8"))
    open_boundaries = json.loads((repo_root / "docs/SA-NATIVE-OPEN-BOUNDARIES.json").read_text(encoding="utf-8"))
    for label, doc in [("contracts/native/profile.json", native_profile), ("docs/SA-NATIVE-OPEN-BOUNDARIES.json", open_boundaries)]:
        check(doc.get("profileDigest") == digest, f"{label} profileDigest mismatch")
        check(doc.get("protocolVersion") == 1, f"{label} protocolVersion != 1")
        check(doc.get("abiVersion") == 1, f"{label} abiVersion != 1")
        check(doc.get("recordSchemaVersion") == 1, f"{label} recordSchemaVersion != 1")
        check(doc.get("implementationVerified") is False, f"{label} implementationVerified must be False")
    profile_gates = [(g.get("id"), g.get("owner"), g.get("evidence")) for g in native_profile.get("openGates", [])]
    ledger_gates = [(b.get("id"), b.get("owner"), b.get("evidence")) for b in open_boundaries.get("boundaries", [])]
    check(len(profile_gates) == 8 and profile_gates == ledger_gates, "profile.json openGates disagree with SA-NATIVE-OPEN-BOUNDARIES.json")

    if errors:
        print("FAIL:", len(errors), "error(s):")
        for e in errors:
            print("  -", e)
        sys.exit(1)
    print(f"PASS: SmartAccount Witness-First verification clean (digest={digest[:16]}..., 23 methods, 13 events, {len(ids)} REQs, {len(nep_files)} NEPs)")


if __name__ == "__main__":
    main()
