#!/usr/bin/env python3
"""Deterministic generator for SmartAccount & Post-Quantum Witness-First golden vectors and ABI digest."""
import hashlib
import json
import struct
import unicodedata
from pathlib import Path

import rfc8785

ROOT = Path(__file__).resolve().parent
PROFILE_PATH = ROOT / "profile.json"
ABI_PATH = ROOT / "smartaccount-native.abi.json"
VECTORS_PATH = ROOT / "vectors.json"

STORAGE_PRICE_DATOSHI = 100_000
EXAMPLE_EXEC_FACTOR_PICO = 300_000
MAX_VERIFICATION_GAS_DATOSHI = 150_000_000
HUYAO_UNIFIED_OPCODE_FEMTO = 7_242
HUYAO_PROXY_OPCODE_FEMTO = 17_381
BASE58_ALPHABET = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz"


def sha256(data: bytes) -> bytes:
    return hashlib.sha256(data).digest()


def hash160(data: bytes) -> bytes:
    return hashlib.new("ripemd160", sha256(data)).digest()


def base58check_encode(payload: bytes) -> str:
    chk = sha256(sha256(payload))[:4]
    raw = payload + chk
    num = int.from_bytes(raw, "big")
    chars = []
    while num > 0:
        num, rem = divmod(num, 58)
        chars.append(BASE58_ALPHABET[rem])
    leading_zeros = len(raw) - len(raw.lstrip(b"\x00"))
    return ("1" * leading_zeros) + "".join(reversed(chars))


def neo_address(wire20: bytes) -> str:
    assert len(wire20) == 20
    return base58check_encode(bytes([0x35]) + wire20)


def push_bytes(data: bytes) -> bytes:
    n = len(data)
    if n <= 255:
        return bytes([0x0C, n]) + data
    if n <= 65535:
        return b"\x0d" + struct.pack("<H", n) + data
    return b"\x0e" + struct.pack("<I", n) + data


def push_int_small(n: int) -> bytes:
    if 0 <= n <= 16:
        return bytes([0x10 + n])
    raise ValueError(f"Only 0..16 supported here: {n}")


def main():
    profile = json.loads(PROFILE_PATH.read_text(encoding="utf-8"))
    jcs_bytes = rfc8785.dumps(profile)
    profile_digest = sha256(b"NeoSmartAccount/Profile" + jcs_bytes).hex()

    # Patch ABI file
    abi = json.loads(ABI_PATH.read_text(encoding="utf-8"))
    abi["profileParameterDigest"] = profile_digest
    ABI_PATH.write_text(json.dumps(abi, indent=2) + "\n", encoding="utf-8")

    # Core derivation (38 B)
    core_script = (
        bytes([0x38])
        + push_bytes(bytes(20))
        + push_int_small(0)
        + push_bytes(b"SmartAccount")
    )
    assert len(core_script) == 38
    core20_wire = hash160(core_script)
    core20_display = "0x" + core20_wire[::-1].hex()

    # Interop hashes
    check_sig_generic = sha256(b"System.Crypto.CheckSigGeneric")[:4]
    contract_call = sha256(b"System.Contract.Call")[:4]

    # Sample inputs for deterministic golden vectors
    magic_testnet = 894710606
    magic_mainnet = 860833102
    tx_hash_wire = bytes(range(32))
    sample_pk_04 = bytes([0x04]) + bytes(range(1, 32)) + b"\xaa" * (1952 - 32)
    assert len(sample_pk_04) == 1952
    sample_key_hash_04 = sha256(bytes([0x04]) + sample_pk_04)
    account_id_wire = sample_key_hash_04[:20]

    # Track A native unified template (39 B) - unified keyHash = SHA256(U8(schemeId) || pk)
    commitment_c = sample_key_hash_04
    native_verif_script = push_bytes(commitment_c) + bytes([0x41]) + check_sig_generic
    assert len(native_verif_script) == 39
    native_address_wire = hash160(native_verif_script)

    # Track B direct Threshold Genesis derivation (tag 0x04 / domain prefix 0x02)
    threshold_genesis_m = 2
    threshold_genesis_members = sorted([
        sample_key_hash_04,
        sha256(b"\x01" + b"\x02" * 33),
        sha256(b"\x02" + b"\x03" * 33),
    ])
    threshold_genesis_hash = sha256(
        bytes([0x02, threshold_genesis_m, len(threshold_genesis_members)])
        + b"".join(threshold_genesis_members)
    )
    threshold_genesis_account_id_wire = threshold_genesis_hash[:20]
    threshold_genesis_proxy_script = (
        push_bytes(threshold_genesis_account_id_wire)
        + push_int_small(2)
        + bytes([0xC0])
        + push_int_small(5)
        + push_bytes(b"verify")
        + push_bytes(core20_wire)
        + bytes([0x41])
        + contract_call
    )
    assert len(threshold_genesis_proxy_script) == 60
    threshold_genesis_proxy_address_wire = hash160(threshold_genesis_proxy_script)

    # Track B SmartAccount proxy script (60 B)
    # Invocation pushes proofBlob; proxyScript pushes accountId -> PUSH2 PACK -> [accountId, proofBlob]
    proxy_script = (
        push_bytes(account_id_wire)
        + push_int_small(2)
        + bytes([0xC0])  # PACK
        + push_int_small(5)  # CallFlags.ReadOnly
        + push_bytes(b"verify")
        + push_bytes(core20_wire)
        + bytes([0x41])
        + contract_call
    )
    assert len(proxy_script) == 60
    proxy_address_wire = hash160(proxy_script)

    # Signing domains (5 total: Dnative, DsaTx, DsaAdmin, DsaGuardian, DsaMsg)
    # 1. Dnative (37 B)
    dnative_pre = struct.pack("<I", magic_mainnet) + tx_hash_wire + bytes([0x04])
    assert len(dnative_pre) == 37
    dnative_digest = sha256(dnative_pre)

    # 2. DsaTx (101 B)
    epoch = 1
    roster_gen = 0
    dsatx_pre = (
        b"NeoSA/Tx"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + tx_hash_wire
    )
    assert len(dsatx_pre) == 101
    dsatx_digest = sha256(dsatx_pre)

    # 3. DsaAdmin (105 B)
    new_scheme = 7
    new_key_hash = sha256(bytes([0x07]) + b"\x77" * 32)
    expiry_block = 1_234_567
    rotate_payload_hash = sha256(bytes([new_scheme]) + new_key_hash + struct.pack("<I", expiry_block))
    dsaadmin_rotate_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x01])
        + rotate_payload_hash
    )
    assert len(dsaadmin_rotate_pre) == 105
    dsaadmin_rotate_digest = sha256(dsaadmin_rotate_pre)

    # ProposeThreshold & CancelThreshold golden digests
    m_thresh, n_thresh = 2, 3
    members = sorted([sample_key_hash_04, new_key_hash, sha256(b"\x01" + b"\x02" * 33)])
    propose_payload_hash = sha256(
        struct.pack("<I", expiry_block)
        + bytes([m_thresh, n_thresh])
        + b"".join(members)
    )
    dsaadmin_propose_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x02])
        + propose_payload_hash
    )
    assert len(dsaadmin_propose_pre) == 105
    rid32 = sha256(dsaadmin_propose_pre)

    dsaadmin_cancel_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch + 1, roster_gen + 1)
        + bytes([0x03])
        + rid32
    )
    assert len(dsaadmin_cancel_pre) == 105
    dsaadmin_cancel_digest = sha256(dsaadmin_cancel_pre)

    # 4. DsaMsg (134 B) + Session grant/revoke admin actions
    app_domain_hash = sha256(b"app.neo.org")
    dsamsg_pre = (
        b"NeoSA/Msg"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + app_domain_hash
        + tx_hash_wire
    )
    assert len(dsamsg_pre) == 134
    dsamsg_digest = sha256(dsamsg_pre)

    session_scope_mode = 2  # CalledByGuard (AgentPolicyGuard Layer-2 contract)
    session_valid_until = 1_500_000
    session_max_fee_per_tx = 100_000_000  # 1 GAS in datoshi
    session_epoch = 0
    session_key_hash = sample_key_hash_04  # Active scheme 04 at launch
    allowed_contract_wire = bytes.fromhex("cf76e28bd0062c4a478ee35561011319f3cfa4d2")  # Native GAS (wire order)
    allowed_contract_display = "0x" + allowed_contract_wire[::-1].hex()
    grant_session_payload_hash = sha256(
        session_key_hash
        + bytes([session_scope_mode])
        + allowed_contract_wire
        + struct.pack("<I", session_valid_until)
        + struct.pack("<Q", session_max_fee_per_tx)
        + struct.pack("<I", expiry_block)
        + struct.pack(">Q", session_epoch)
    )
    dsaadmin_grant_session_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x04])
        + grant_session_payload_hash
    )
    assert len(dsaadmin_grant_session_pre) == 105
    dsaadmin_grant_session_digest = sha256(dsaadmin_grant_session_pre)

    revoke_session_payload_hash = sha256(session_key_hash + struct.pack("<I", expiry_block))
    dsaadmin_revoke_session_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x05])
        + revoke_session_payload_hash
    )
    assert len(dsaadmin_revoke_session_pre) == 105
    dsaadmin_revoke_session_digest = sha256(dsaadmin_revoke_session_pre)

    # SetGuardians (action 0x06), CancelRecovery (action 0x07), RevokeAllSessions (action 0x08)
    guardian_m, set_guardians_gen, guardian_gen = 2, 0, 1
    guardians = sorted([sample_key_hash_04, new_key_hash, sha256(b"\x01" + b"\x03" * 33)])
    set_guardians_payload_hash = sha256(
        struct.pack("<I", expiry_block)
        + struct.pack(">Q", set_guardians_gen)
        + bytes([guardian_m, len(guardians)])
        + b"".join(guardians)
    )
    dsaadmin_set_guardians_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x06])
        + set_guardians_payload_hash
    )
    assert len(dsaadmin_set_guardians_pre) == 105
    dsaadmin_set_guardians_digest = sha256(dsaadmin_set_guardians_pre)

    initiate_recovery_payload_hash = sha256(
        bytes([new_scheme]) + new_key_hash + struct.pack("<I", expiry_block)
    )
    dsaguardian_initiate_pre = (
        b"NeoSA/Guardian"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, guardian_gen)
        + bytes([0x01])
        + initiate_recovery_payload_hash
    )
    assert len(dsaguardian_initiate_pre) == 108
    recovery_rid32 = sha256(dsaguardian_initiate_pre)

    dsaadmin_cancel_recovery_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x07])
        + recovery_rid32
    )
    assert len(dsaadmin_cancel_recovery_pre) == 105
    dsaadmin_cancel_recovery_digest = sha256(dsaadmin_cancel_recovery_pre)

    revoke_all_payload_hash = sha256(
        struct.pack("<I", expiry_block) + struct.pack(">Q", session_epoch)
    )
    dsaadmin_revoke_all_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x08])
        + revoke_all_payload_hash
    )
    assert len(dsaadmin_revoke_all_pre) == 105
    dsaadmin_revoke_all_digest = sha256(dsaadmin_revoke_all_pre)

    set_guardians_gen_3 = 3
    set_guardians_gen3_payload_hash = sha256(
        struct.pack("<I", expiry_block)
        + struct.pack(">Q", set_guardians_gen_3)
        + bytes([guardian_m, len(guardians)])
        + b"".join(guardians)
    )
    dsaadmin_set_guardians_gen3_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x06])
        + set_guardians_gen3_payload_hash
    )
    assert len(dsaadmin_set_guardians_gen3_pre) == 105
    dsaadmin_set_guardians_gen3_digest = sha256(dsaadmin_set_guardians_gen3_pre)

    revoke_all_epoch_7 = 7
    revoke_all_epoch7_payload_hash = sha256(
        struct.pack("<I", expiry_block) + struct.pack(">Q", revoke_all_epoch_7)
    )
    dsaadmin_revoke_all_epoch7_pre = (
        b"NeoSA/Admin"
        + bytes([0x01])
        + struct.pack("<I", magic_mainnet)
        + core20_wire
        + account_id_wire
        + struct.pack(">QQ", epoch, roster_gen)
        + bytes([0x08])
        + revoke_all_epoch7_payload_hash
    )
    assert len(dsaadmin_revoke_all_epoch7_pre) == 105
    dsaadmin_revoke_all_epoch7_digest = sha256(dsaadmin_revoke_all_epoch7_pre)

    # Per-scheme sizes, fees, and M-of-N witness capacities
    scheme_metrics = []
    for s in profile["scheme"]:
        sid = s["id"]
        pk_b = s["keyBytes"]
        sig_b = s["signatureBytes"]
        cpu = s["verificationCpuUnits"]
        if pk_b is None:
            scheme_metrics.append({
                "id": sid,
                "name": s["name"],
                "launchStatus": s["launchStatus"],
                "keyBytes": None,
                "signatureBytes": None,
            })
            continue
        push_pk = len(push_bytes(bytes(pk_b)))
        push_sig = len(push_bytes(bytes(sig_b)))
        native_inv = 1 + push_pk + push_sig
        native_gas = ((cpu * 1000 + HUYAO_UNIFIED_OPCODE_FEMTO) * EXAMPLE_EXEC_FACTOR_PICO + 9_999_999) // 10_000_000
        db_row_bytes = 37 + 1 + pk_b
        storage_fee_datoshi = db_row_bytes * STORAGE_PRICE_DATOSHI
        sa_single_proof = 1 + sig_b
        sa_single_inv = len(push_bytes(bytes(sa_single_proof)))
        sa_single_cpu = 32768 + profile["baseCpuUnits"] + cpu
        sa_single_gas = ((sa_single_cpu * 1000 + HUYAO_PROXY_OPCODE_FEMTO) * EXAMPLE_EXEC_FACTOR_PICO + 9_999_999) // 10_000_000
        # Max M in M-of-N bitmask proof (0x02 || LE16(mask) || M * rawSig)
        # under 67,072 B InvocationScript AND 1.5 GAS MaxVerificationGas
        # Exact NeoVM Huyao+Faun proxy fee: System.Contract.Call (32768) + BaseCpuUnits (32768) + m*cpu + 17381 femto opcodes
        max_m_by_bytes = 0
        max_m_by_gas = 0
        for m in range(1, 11):
            t_proof = 3 + m * sig_b
            t_inv = len(push_bytes(bytes(t_proof)))
            fixed_cpu = 32768 + profile["baseCpuUnits"] + m * cpu
            t_gas = ((fixed_cpu * 1000 + HUYAO_PROXY_OPCODE_FEMTO) * EXAMPLE_EXEC_FACTOR_PICO + 9_999_999) // 10_000_000
            if t_inv <= profile["witnessInvocationMaxBytes"]:
                max_m_by_bytes = m
            if t_gas <= MAX_VERIFICATION_GAS_DATOSHI:
                max_m_by_gas = m
        max_m = min(max_m_by_bytes, max_m_by_gas)
        max_m_proof = 3 + max_m * sig_b if max_m else None
        max_m_inv = len(push_bytes(bytes(max_m_proof))) if max_m_proof else None
        fixed_cpu_max = (32768 + profile["baseCpuUnits"] + max_m * cpu) if max_m else None
        max_m_gas = ((fixed_cpu_max * 1000 + HUYAO_PROXY_OPCODE_FEMTO) * EXAMPLE_EXEC_FACTOR_PICO + 9_999_999) // 10_000_000 if max_m else None
        scheme_metrics.append({
            "id": sid,
            "name": s["name"],
            "family": s["family"],
            "launchStatus": s["launchStatus"],
            "keyBytes": pk_b,
            "signatureBytes": sig_b,
            "verificationCpuUnits": cpu,
            "nativeUnifiedInvocationBytes": native_inv,
            "nativeUnifiedGasAtF300k": native_gas,
            "dbKeyRowBytes": db_row_bytes,
            "storageFeeDatoshiAt100k": storage_fee_datoshi,
            "storageFeeGasAt100k": f"{storage_fee_datoshi / 1e8:.3f}",
            "smartAccountSingleProofBytes": sa_single_proof,
            "smartAccountSingleInvocationBytes": sa_single_inv,
            "smartAccountSingleGasAtF300k": sa_single_gas,
            "maxThresholdM_under67kAnd150M": max_m,
            "maxThresholdProofBytes": max_m_proof,
            "maxThresholdInvocationBytes": max_m_inv,
            "maxThresholdGasAtF300k": max_m_gas,
        })

    out = {
        "schema": "neo-smartaccount-vectors/v1",
        "profileDigest": profile_digest,
        "profileJcsBytes": len(jcs_bytes),
        "profileSha256": sha256(PROFILE_PATH.read_bytes()).hex(),
        "interop4": {
            "CheckSigGeneric": check_sig_generic.hex(),
            "ContractCall": contract_call.hex(),
        },
        "core": {
            "scriptHex": core_script.hex(),
            "scriptBytes": len(core_script),
            "wireHex": core20_wire.hex(),
            "displayHex": core20_display,
        },
        "fixtures": {
            "networkMagicMainnet": magic_mainnet,
            "networkMagicTestnet": magic_testnet,
            "txHashWireHex": tx_hash_wire.hex(),
            "sampleKeyHash04Hex": sample_key_hash_04.hex(),
            "sampleAccountIdWireHex": account_id_wire.hex(),
            "nativeUnifiedCommitmentCHex": commitment_c.hex(),
            "nativeUnifiedVerifScriptHex": native_verif_script.hex(),
            "nativeUnifiedVerifScriptBytes": len(native_verif_script),
            "nativeUnifiedAddressWireHex": native_address_wire.hex(),
            "nativeUnifiedAddressBase58": neo_address(native_address_wire),
            "smartAccountProxyScriptHex": proxy_script.hex(),
            "smartAccountProxyScriptBytes": len(proxy_script),
            "smartAccountProxyAddressWireHex": proxy_address_wire.hex(),
            "smartAccountProxyAddressBase58": neo_address(proxy_address_wire),
            "thresholdGenesis2of3": {
                "thresholdM": threshold_genesis_m,
                "membersHex": [m.hex() for m in threshold_genesis_members],
                "genesisHashHex": threshold_genesis_hash.hex(),
                "accountIdWireHex": threshold_genesis_account_id_wire.hex(),
                "proxyScriptHex": threshold_genesis_proxy_script.hex(),
                "proxyAddressWireHex": threshold_genesis_proxy_address_wire.hex(),
                "proxyAddressBase58": neo_address(threshold_genesis_proxy_address_wire),
            },
        },
        "signingDomains": {
            "Dnative": {
                "preimageBytes": len(dnative_pre),
                "preimageHex": dnative_pre.hex(),
                "digestHex": dnative_digest.hex(),
            },
            "DsaTx": {
                "preimageBytes": len(dsatx_pre),
                "preimageHex": dsatx_pre.hex(),
                "digestHex": dsatx_digest.hex(),
            },
            "DsaAdminRotate": {
                "preimageBytes": len(dsaadmin_rotate_pre),
                "payloadHashHex": rotate_payload_hash.hex(),
                "digestHex": dsaadmin_rotate_digest.hex(),
            },
            "DsaAdminProposeThreshold": {
                "preimageBytes": len(dsaadmin_propose_pre),
                "payloadHashHex": propose_payload_hash.hex(),
                "ridHex": rid32.hex(),
            },
            "DsaAdminCancelThreshold": {
                "preimageBytes": len(dsaadmin_cancel_pre),
                "digestHex": dsaadmin_cancel_digest.hex(),
            },
            "DsaMsg": {
                "preimageBytes": len(dsamsg_pre),
                "appDomain": "app.neo.org",
                "appDomainSha256Hex": app_domain_hash.hex(),
                "preimageHex": dsamsg_pre.hex(),
                "digestHex": dsamsg_digest.hex(),
            },
            "DsaAdminGrantSession": {
                "preimageBytes": len(dsaadmin_grant_session_pre),
                "sessionKeyHashHex": session_key_hash.hex(),
                "scopeMode": session_scope_mode,
                "allowedContractWireHex": allowed_contract_wire.hex(),
                "allowedContractDisplayHex": allowed_contract_display,
                "validUntilBlock": session_valid_until,
                "maxFeePerTxDatoshi": session_max_fee_per_tx,
                "sessionEpoch": session_epoch,
                "payloadHashHex": grant_session_payload_hash.hex(),
                "digestHex": dsaadmin_grant_session_digest.hex(),
            },
            "DsaAdminRevokeSession": {
                "preimageBytes": len(dsaadmin_revoke_session_pre),
                "sessionKeyHashHex": session_key_hash.hex(),
                "payloadHashHex": revoke_session_payload_hash.hex(),
                "digestHex": dsaadmin_revoke_session_digest.hex(),
            },
            "DsaAdminSetGuardians": {
                "preimageBytes": len(dsaadmin_set_guardians_pre),
                "guardianGen": set_guardians_gen,
                "payloadHashHex": set_guardians_payload_hash.hex(),
                "digestHex": dsaadmin_set_guardians_digest.hex(),
            },
            "DsaGuardianInitiateRecovery": {
                "preimageBytes": len(dsaguardian_initiate_pre),
                "payloadHashHex": initiate_recovery_payload_hash.hex(),
                "ridHex": recovery_rid32.hex(),
            },
            "DsaAdminCancelRecovery": {
                "preimageBytes": len(dsaadmin_cancel_recovery_pre),
                "digestHex": dsaadmin_cancel_recovery_digest.hex(),
            },
            "DsaAdminRevokeAllSessions": {
                "preimageBytes": len(dsaadmin_revoke_all_pre),
                "payloadHashHex": revoke_all_payload_hash.hex(),
                "digestHex": dsaadmin_revoke_all_digest.hex(),
            },
            "DsaAdminSetGuardiansGen3": {
                "preimageBytes": len(dsaadmin_set_guardians_gen3_pre),
                "guardianGen": set_guardians_gen_3,
                "payloadHashHex": set_guardians_gen3_payload_hash.hex(),
                "digestHex": dsaadmin_set_guardians_gen3_digest.hex(),
            },
            "DsaAdminRevokeAllSessionsEpoch7": {
                "preimageBytes": len(dsaadmin_revoke_all_epoch7_pre),
                "sessionEpoch": revoke_all_epoch_7,
                "payloadHashHex": revoke_all_epoch7_payload_hash.hex(),
                "digestHex": dsaadmin_revoke_all_epoch7_digest.hex(),
            },
        },
        "schemeMetrics": scheme_metrics,
        "layer2Vectors": build_layer2_vectors(check_sig_generic),
    }
    VECTORS_PATH.write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    print("PROFILE_DIGEST =", profile_digest)
    print("PROFILE_JCS_BYTES =", len(jcs_bytes))
    print("ABI methods =", len(abi["methods"]), "events =", len(abi["events"]))
    for m in scheme_metrics:
        if m["keyBytes"] is not None:
            print(
                f"  scheme {m['id']:02d} ({m['launchStatus']:8s}): "
                f"nativeInv={m['nativeUnifiedInvocationBytes']:5d} B | "
                f"dbRow={m['dbKeyRowBytes']:5d} B ({m['storageFeeGasAt100k']} GAS) | "
                f"saSingleInv={m['smartAccountSingleInvocationBytes']:4d} B | "
                f"maxM={m['maxThresholdM_under67kAnd150M']:2d}-of-10 "
                f"(inv={m['maxThresholdInvocationBytes']} B, gas={m['maxThresholdGasAtF300k']:,})"
            )


def bip39_root_seed(mnemonic: str, passphrase: str = "") -> bytes:
    pwd = unicodedata.normalize("NFKD", mnemonic).encode("utf-8")
    salt = ("mnemonic" + unicodedata.normalize("NFKD", passphrase)).encode("utf-8")
    return hashlib.pbkdf2_hmac("sha512", pwd, salt, 2048, 64)


def derive_pq_xi(root_seed: bytes, scheme_id: int, account: int, index: int) -> bytes:
    assert len(root_seed) == 64 and scheme_id in (3, 4, 6, 7)
    pre = b"\x0eneo-pq-seed/v1" + bytes([scheme_id]) + struct.pack(">II", account, index) + root_seed
    assert len(pre) == 88
    return hashlib.shake_256(pre).digest(32)


def dmsg_digest(network_magic: int, scheme_id: int, app_id: str, message: str) -> tuple[bytes, bytes]:
    app_bytes = app_id.encode("utf-8")
    msg_bytes = message.encode("utf-8")
    assert 1 <= len(app_bytes) <= 256
    pre = (
        struct.pack("<I", network_magic)
        + b"\x11neo-native-msg/v1"
        + bytes([scheme_id])
        + struct.pack(">I", len(app_bytes))
        + app_bytes
        + msg_bytes
    )
    return pre, sha256(pre)


def build_layer2_vectors(check_sig_generic: bytes) -> dict:
    abandon12 = ("abandon " * 11) + "about"
    zoo24 = ("zoo " * 23) + "vote"
    zoo_root = bip39_root_seed(zoo24, "")
    xi_grid = []
    for sid in (3, 4, 6, 7):
        for acct in (0, 1):
            for idx in (0, 1):
                xi_grid.append({
                    "schemeId": sid,
                    "account": acct,
                    "index": idx,
                    "xiHex": derive_pq_xi(zoo_root, sid, acct, idx).hex(),
                })
    xi_07_0_0 = derive_pq_xi(zoo_root, 7, 0, 0)
    slh_material_48 = hashlib.shake_256(b"\x11neo-pq-slh128s/v1" + xi_07_0_0).digest(48)

    mldsa_xi04_pk_sha256 = bytes.fromhex("5ae25477e0a9fcae12f3785c58298a26678961d7ca3cc5f5e9633b90c51e3c61")
    mldsa_xi04_key_hash = bytes.fromhex("67b8303b3b2d6d36a3a7a7d3ab39c4e35e575b1432d841a4990fb9f84f773fc7")
    mldsa_xi04_track_a_addr = neo_address(hash160(push_bytes(mldsa_xi04_key_hash) + b"\x41" + check_sig_generic))
    watch_only_pk01 = bytes.fromhex("036b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296")
    watch_only_kh01 = sha256(b"\x01" + watch_only_pk01)
    watch_only_addr01 = neo_address(hash160(push_bytes(watch_only_kh01) + b"\x41" + check_sig_generic))

    dmsg_app = "wallet.example.org"
    dmsg_msg = "Sign in to Example: nonce=8f3a2b, expires=2026-12-11T12:00:00Z"
    pre_t04, dig_t04 = dmsg_digest(168496141, 4, dmsg_app, dmsg_msg)
    pre_t01, dig_t01 = dmsg_digest(168496141, 1, dmsg_app, dmsg_msg)
    pre_m04, dig_m04 = dmsg_digest(860833102, 4, dmsg_app, dmsg_msg)
    assert len(pre_t04) == 107 and len(pre_t01) == 107 and len(pre_m04) == 107

    usable = {"HID": 48, "APDU": 239, "BLE": 228, "QR": 224}
    chunk_matrix = {}
    for label, total_b in [
        ("trackANative04_5268", 5268),
        ("smartAccountSingle04_3313", 3313),
        ("rawMldsa65Sig_3309", 3309),
        ("trackANative07_7894", 7894),
        ("uovNativePk03_66576", 66576),
    ]:
        chunk_matrix[label] = {
            "totalBytes": total_b,
            "chunks": {k: (total_b + cap - 1) // cap for k, cap in usable.items()},
        }

    return {
        "bip39": {
            "abandon12TrezorRootSeedHex": bip39_root_seed(abandon12, "TREZOR").hex(),
            "abandon12EmptyRootSeedHex": bip39_root_seed(abandon12, "").hex(),
            "zoo24Mnemonic": zoo24,
            "zoo24EmptyRootSeedHex": zoo_root.hex(),
        },
        "pqSeedV1": {
            "preimageBytes": 88,
            "zoo24Vectors": xi_grid,
            "slh128sExpanded48Hex": slh_material_48.hex(),
            "mldsa65Xi04_0_0PkSha256Hex": mldsa_xi04_pk_sha256.hex(),
            "mldsa65Xi04_0_0KeyHashHex": mldsa_xi04_key_hash.hex(),
            "mldsa65Xi04_0_0TrackAAddress": mldsa_xi04_track_a_addr,
            "watchOnlyP256PublicKeyHex": watch_only_pk01.hex(),
            "watchOnlyP256KeyHashHex": watch_only_kh01.hex(),
            "watchOnlyP256TrackAAddress": watch_only_addr01,
        },
        "dmsg": {
            "appId": dmsg_app,
            "message": dmsg_msg,
            "preimageBytes": 107,
            "testMagic168496141Scheme04DigestHex": dig_t04.hex(),
            "testMagic168496141Scheme01DigestHex": dig_t01.hex(),
            "mainnet860833102Scheme04DigestHex": dig_m04.hex(),
        },
        "hardwareSigner": {
            "frameMagicAscii": "SA",
            "frameHeaderBytes": 16,
            "usablePayloadBytes": usable,
            "chunkMatrix": chunk_matrix,
            "firmwareKat04": {
                "vendorPkSha256Hex": mldsa_xi04_pk_sha256.hex(),
                "firmwareImageSha256Hex": "dae304547aa6c1dc5a8cc911c2072ba886cf41b73d4b16b045bd7afdf6026eab",
                "deterministicRndZeroSigSha256Hex": "a947944ea30549397fab7e7db39167c80dd2c62d2870f586cd149587d0359fd2",
            },
        },
    }


if __name__ == "__main__":
    main()
