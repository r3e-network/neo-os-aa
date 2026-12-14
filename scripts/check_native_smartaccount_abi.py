#!/usr/bin/env python3
"""Check the SmartAccount Witness-First ABI, manifest fixture, shared manifest, and profile constants.

The ordinary build must still expose the 23 v1 methods and 13 events. The
SMARTACCOUNT_PAYMASTER build may add exactly the four HF_Paymaster methods
in the fee sponsorship draft. Both projections must preserve all v1 exports,
events, fees, profile constants and CryptoLib registration boundaries.
"""
import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

import rfc8785

ROOT = Path(__file__).resolve().parents[1]
ABI = ROOT / "protocol/smartaccount-native.abi.json"
PROFILE = ROOT / "contracts/native/profile.json"
PARAMETER_PATH = "protocol/profile.json"
PARAMETERS = ROOT / PARAMETER_PATH
FIXTURE = ROOT / "tests/fixtures/native-smartaccount.manifest.json"
SHARED_MANIFEST = ROOT / "shared/nativeManifest.mjs"
SHARED_SDK = ROOT / "shared/nativeSmartAccount.mjs"
SDK_DTS = ROOT / "sdk/js/src/native/smartAccount.d.ts"
NATIVE = ROOT / "contracts/native/SmartAccount"

METHOD = re.compile(
    r"\[\s*ContractMethod\(\s*(?:Hardfork\.(\w+)\s*,\s*)?"
    r"CpuFee\s*=\s*(BaseCpuFee|\d+)\s*,\s*RequiredCallFlags\s*=\s*"
    r"(CallFlags\.\w+(?:\s*\|\s*CallFlags\.\w+)*)\s*\)\s*\]\s*"
    r"(?:private|public|internal|protected)\s+(?:static\s+)?(?:async\s+)?"
    r"(\S+)\s+(\w+)\s*\(([^()]*)\)"
)
EVENT = re.compile(
    r'\[\s*ContractEvent\(\s*Hardfork\.(\w+)\s*,\s*(\d+)\s*,\s*(?:"(\w+)"|(SmartAccountProtocol\.\w+))'
    r'((?:\s*,\s*"\w+"\s*,\s*ContractParameterType\.\w+)*)\s*\)\s*\]'
)
EVENT_FIELD = re.compile(r'"(\w+)"\s*,\s*ContractParameterType\.(\w+)')
STRING_CONSTANT = re.compile(r'\bconst\s+string\s+(\w+)\s*=\s*"([^"]*)"\s*;')
WIRE_CONSTANT = re.compile(r"\bconst\s+(?:uint|int|byte|long)\s+(\w+)\s*=\s*(0x[0-9a-fA-F]+|\d+)[uUlL]?\s*;")
COMMENTS_OR_STRINGS = re.compile(r'//[^\n]*|/\*[\s\S]*?\*/|@"(?:[^"]|"")*"|"(?:[^"\\]|\\.)*"|\'(?:[^\'\\]|\\.)\'')

ABI_TYPES = {
    "void": "Void",
    "bool": "Boolean",
    "int": "Integer",
    "BigInteger": "Integer",
    "UInt160": "Hash160",
    "byte[]": "ByteArray",
    "Array": "Array",
    "StackItem": "Any",
}
INJECTED = {"ApplicationEngine", "IReadOnlyStore"}
SAFE_FLAGS = {"None", "ReadStates", "AllowCall", "ReadOnly"}
METHOD_FIELDS = ("name", "parameters", "returntype", "safe")
EVENT_FIELDS = ("name", "parameters")

PROFILE_CONSTANTS = {
    "ProtocolVersion": "protocolVersion",
    "RecordSchemaVersion": "recordSchemaVersion",
    "PreferredPqcSchemeId": "preferredPqcSchemeId",
    "BaseCpuUnits": "baseCpuUnits",
    "ThresholdRosterMax": "thresholdRosterMax",
    "GuardianRosterMax": "guardianRosterMax",
    "ThresholdDelayBlocks": "builtinThresholdChangeDelayBlocks",
    "ThresholdWindowBlocks": "builtinThresholdChangeWindowBlocks",
    "RecoveryMinDelayBlocks": "recoveryMinDelayBlocks",
    "RecoveryWindowBlocks": "recoveryWindowBlocks",
    "WitnessInvocationMaxBytes": "witnessInvocationMaxBytes",
    "VerificationScriptMaxBytes": "verificationScriptMaxBytes",
    "TransactionMaxBytes": "transactionMaxBytes",
}
PREFIX_CONSTANTS = {
    "PrefixProxyIndex": "addressIndex",
    "PrefixAccountControl": "accountControl",
    "PrefixThresholdRoster": "thresholdRoster",
    "PrefixPendingThreshold": "thresholdPending",
    "PrefixKeyRegistry": "publicKey",
    "PrefixSessionKey": "sessionKey",
    "PrefixGuardianRoster": "guardianRoster",
    "PrefixPendingRecovery": "recoveryPending",
}
WIRE_CONSTANT_FILES = ("CryptoLib.PostQuantum.cs", "SmartAccountProtocol.cs", "SmartAccountRecords.cs")
WIRE_CONSTANT_ALIAS = re.compile(r"\bconst\s+(?:uint|int|byte|long)\s+(\w+)\s*=\s*([A-Za-z_]\w*\.[A-Za-z_]\w*)\s*;")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, f"duplicate JSON key: {key}")
        result[key] = value
    return result


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_object)


def profile_digest(path):
    profile = load(path)
    return hashlib.sha256(b"NeoSmartAccount/Profile" + rfc8785.dumps(profile)).hexdigest()


def parameter(name, kind):
    return {"name": name, "type": kind}


def vm_type(kind, name):
    kind = kind.removesuffix("?")
    if kind == "ContractTask":
        return "Void"
    if kind.startswith("ContractTask<") and kind.endswith(">"):
        kind = kind[len("ContractTask<"):-1].removesuffix("?")
    require(kind in ABI_TYPES, f"source {name}: unsupported ABI type {kind}")
    return ABI_TYPES[kind]


def source_parameters(raw, name):
    fields = [field.strip().split() for field in raw.split(",")] if raw.strip() else []
    require(all(len(field) == 2 for field in fields), f"source {name}: unsupported parameters")
    if fields and fields[0][0] in INJECTED:
        fields = fields[1:]
    return [parameter(field, vm_type(kind, name)) for kind, field in fields]


def string_constants(sources):
    table = {}
    for filename, text in sources.items():
        cls = filename.removesuffix(".cs")
        for key, value in STRING_CONSTANT.findall(text):
            table[f"{cls}.{key}"] = value
            table[key] = value
    return table


def paymaster_methods():
    sponsor = parameter("sponsorId", "Hash160")
    expected = parameter("expectedId", "ByteArray")
    signatures = (
        ("setFeePlan", "ByteArray", "All", [sponsor, expected, parameter("terms", "ByteArray")]),
        ("revokeFeePlan", "Void", "All", [sponsor, expected]),
        ("getFeePlan", "Array", "ReadStates", [sponsor]),
        ("hasUsedFeePlan", "Boolean", "ReadStates",
         [sponsor, parameter("planId", "ByteArray"), parameter("accountId", "Hash160")]),
    )
    return [
        {"name": name, "returntype": result, "parameters": fields, "safe": flags == "ReadStates",
         "callFlags": flags, "activeIn": "HF_Paymaster"}
        for name, result, flags, fields in signatures
    ]


def project_source(text, filename, paymaster):
    """Read the production profile. Only the crypto registry may contain test hooks."""
    guards = {"#if SMARTACCOUNT_PAYMASTER": paymaster}
    if filename == "CryptoLib.PostQuantum.cs":
        guards["#if SMARTACCOUNT_TEST_HOOKS"] = False
    include = None
    output = []
    for line in text.splitlines():
        directive = line.strip()
        if include is None and directive in guards:
            include = guards[directive]
        elif include is not None and directive == "#endif":
            include = None
        elif re.match(r"#\s*(?:if|elif|else|endif|define|undef)\b", directive):
            raise ValueError(f"{filename}: unsupported conditional {directive!r}")
        elif include is not False:
            output.append(line)
    require(include is None, f"{filename}: unterminated conditional")
    return "\n".join(output)


def source_abi(native, base_cpu, *, paymaster=False):
    methods, events, raw_events, sources = [], [], [], {}
    for path in sorted(native.glob("*.cs")):
        text = COMMENTS_OR_STRINGS.sub(
            lambda m: " " if m[0].startswith(("//", "/*")) else m[0],
            path.read_text(encoding="utf-8"),
        )
        text = project_source(text, path.name, paymaster)
        sources[path.name] = text
        if not path.name.startswith("SmartAccount"):
            continue
        method_matches = METHOD.findall(text)
        event_matches = EVENT.findall(text)
        for attribute, matches in (("ContractMethod", method_matches), ("ContractEvent", event_matches)):
            require(
                len(matches) == len(re.findall(rf"\b{attribute}(?:Attribute)?\s*(?:\(|\])", text)),
                f"{path.name}: unsupported {attribute} declaration",
            )
        for activation, fee, raw_flags, returns, name, raw_parameters in method_matches:
            name = name[0].lower() + name[1:]
            flags = [flag.strip() for flag in raw_flags.replace("CallFlags.", "").split("|")]
            require((base_cpu if fee == "BaseCpuFee" else int(fee)) == base_cpu,
                    f"source {name}: cpuFee differs from pinned base fee")
            methods.append({
                "name": name,
                "parameters": source_parameters(raw_parameters, name),
                "returntype": vm_type(returns, name),
                "safe": set(flags) <= SAFE_FLAGS,
                "callFlags": " | ".join(flags),
                "activeIn": activation or None,
            })
        for activation, event_id, literal_name, const_name, payload in event_matches:
            raw_events.append((int(event_id), activation, literal_name, const_name, payload))

    str_table = string_constants(sources)
    for event_id, activation, literal_name, const_name, payload in raw_events:
        resolved = literal_name or str_table.get(const_name)
        require(bool(resolved), f"unresolved ContractEvent name {const_name}")
        events.append({
            "id": event_id,
            "name": resolved,
            "activeIn": activation,
            "parameters": [parameter(field, kind) for field, kind in EVENT_FIELD.findall(payload)],
        })
    return sorted(methods, key=lambda row: row["name"]), sorted(events, key=lambda row: row["id"]), sources, str_table


def wire_constants(source, filename):
    rows = WIRE_CONSTANT.findall(source)
    constants = {name: int(number, 0) for name, number in rows}
    require(len(rows) == len(constants), f"{filename}: duplicate SmartAccount wire constant")
    return constants


def check_wire_constants(sources, profile):
    declared = {}
    for filename in WIRE_CONSTANT_FILES:
        constants = wire_constants(sources[filename], filename)
        declared.update(constants)
    for filename in WIRE_CONSTANT_FILES:
        for name, ref in WIRE_CONSTANT_ALIAS.findall(sources[filename]):
            target = ref.split(".")[-1]
            if target in declared:
                declared[name] = declared[target]
    for key, header in PROFILE_CONSTANTS.items():
        require(key in declared, f"source {key} not declared by covered SmartAccount native files (canonical {header})")
        require(declared[key] == profile[header],
                f"source {key} ({declared[key]}) differs from canonical {header} ({profile[header]})")
    for key, name in PREFIX_CONSTANTS.items():
        require(key in declared, f"source {key} not declared by covered SmartAccount native files")
        require(declared[key] == profile["prefix"][name],
                f"source {key} differs from canonical prefix.{name}")


def check_cryptolib_verify_by_key_hash(sources, base_cpu):
    source = sources.get("CryptoLib.PostQuantum.cs", "")
    pattern = re.compile(
        r"\[\s*ContractMethod\(\s*Hardfork\.(\w+)\s*,\s*CpuFee\s*=\s*([^,]+?)\s*,\s*RequiredCallFlags\s*=\s*CallFlags\.(\w+)\s*\)\s*\]\s*"
        r"(?:private|public|internal|protected)\s+bool\s+VerifyByKeyHash\s*\(\s*"
        r"ApplicationEngine\s+\w+\s*,\s*byte\[\]\s+\w+\s*,\s*byte\[\]\s+\w+\s*,\s*byte\[\]\s+\w+\s*\)"
    )
    matches = pattern.findall(source)
    require(len(matches) == 1, "CryptoLib.PostQuantum.cs must declare exact VerifyByKeyHash ContractMethod")
    activation, raw_fee, flags = matches[0]
    require(activation == "HF_PostQuantum", f"CryptoLib.VerifyByKeyHash activeIn: expected HF_PostQuantum, got {activation}")
    require(flags == "ReadOnly", f"CryptoLib.VerifyByKeyHash callFlags: expected ReadOnly, got {flags}")
    raw_fee = raw_fee.strip()
    m_shift = re.fullmatch(r"(\d+)\s*<<\s*(\d+)", raw_fee)
    if m_shift:
        fee_val = int(m_shift[1]) << int(m_shift[2])
    elif re.fullmatch(r"0x[0-9a-fA-F]+|\d+", raw_fee):
        fee_val = int(raw_fee, 0)
    else:
        raise ValueError(f"CryptoLib.VerifyByKeyHash unsupported cpuFee expression: {raw_fee}")
    require(fee_val == base_cpu, f"CryptoLib.VerifyByKeyHash cpuFee ({fee_val}) differs from baseCpuUnits ({base_cpu})")


SHARED_SDK_CONSTANTS = {
    "PROTOCOL_VERSION": "protocolVersion",
    "RECORD_SCHEMA_VERSION": "recordSchemaVersion",
    "THRESHOLD_DELAY_BLOCKS": "builtinThresholdChangeDelayBlocks",
    "THRESHOLD_WINDOW_BLOCKS": "builtinThresholdChangeWindowBlocks",
    "RECOVERY_MIN_DELAY_BLOCKS": "recoveryMinDelayBlocks",
    "RECOVERY_WINDOW_BLOCKS": "recoveryWindowBlocks",
    "THRESHOLD_ROSTER_MAX": "thresholdRosterMax",
    "GUARDIAN_ROSTER_MAX": "guardianRosterMax",
    "WITNESS_INVOCATION_MAX_BYTES": "witnessInvocationMaxBytes",
    "VERIFICATION_SCRIPT_MAX_BYTES": "verificationScriptMaxBytes",
    "TRANSACTION_MAX_BYTES": "transactionMaxBytes",
    "BASE_CPU_UNITS": "baseCpuUnits",
}
SHARED_SDK_FIXED_INTS = {
    "APP_DOMAIN_MAX_BYTES": 256,
    "CONTRACT_CALL_CPU_UNITS": 32768,
    "HUYAO_PROXY_OPCODE_FEMTO_UNITS": 17381,
    "MAX_VERIFICATION_GAS_DATOSHI": 150000000,
    "SESSION_SCOPE_DIRECT_CONTRACT": 1,
    "SESSION_SCOPE_CALLED_BY_GUARD": 2,
    "ACTION_ROTATE": 1,
    "ACTION_PROPOSE_THRESHOLD": 2,
    "ACTION_CANCEL_THRESHOLD": 3,
    "ACTION_GRANT_SESSION": 4,
    "ACTION_REVOKE_SESSION": 5,
    "ACTION_SET_GUARDIANS": 6,
    "ACTION_CANCEL_RECOVERY": 7,
    "ACTION_REVOKE_ALL_SESSIONS": 8,
    "GUARDIAN_ACTION_INITIATE_RECOVERY": 1,
    "PROOF_TAG_SINGLE": 0,
    "PROOF_TAG_BOOTSTRAP": 1,
    "PROOF_TAG_THRESHOLD": 2,
    "PROOF_TAG_SESSION": 3,
    "PROOF_TAG_BOOTSTRAP_THRESHOLD": 4,
    "REGISTER_KEY_STORAGE_OVERHEAD_BYTES": 38,
    "HARDWARE_FRAME_HEADER_BYTES": 16,
}
SHARED_SDK_FIXED_STRINGS = {
    "CORE_HASH": "0x398dc3f0227d7efac5533ed5ce9937390c158084",
    "CONTRACT_CALL_INTEROP": "627d5b52",
    "HARDWARE_FRAME_MAGIC": "SA",
}


def check_shared_sdk(path, profile, digest):
    text = path.read_text(encoding="utf-8")
    m_digest = re.search(r"\bexport\s+const\s+PROFILE_DIGEST\s*=\s*'([0-9a-f]{64})'\s*;", text)
    require(m_digest is not None and m_digest[1] == digest,
            "shared/nativeSmartAccount.mjs PROFILE_DIGEST differs from canonical profile")
    for js_name, prof_key in SHARED_SDK_CONSTANTS.items():
        m = re.search(rf"\bexport\s+const\s+{js_name}\s*=\s*(\d+)n?\s*;", text)
        require(m is not None, f"shared/nativeSmartAccount.mjs missing {js_name}")
        require(int(m[1]) == profile[prof_key],
                f"shared/nativeSmartAccount.mjs {js_name} ({m[1]}) differs from canonical {prof_key} ({profile[prof_key]})")
    for js_name, expected_val in SHARED_SDK_FIXED_INTS.items():
        m = re.search(rf"\bexport\s+const\s+{js_name}\s*=\s*(0x[0-9a-fA-F]+|\d+)n?\s*;", text)
        require(m is not None, f"shared/nativeSmartAccount.mjs missing {js_name}")
        require(int(m[1], 0) == expected_val,
                f"shared/nativeSmartAccount.mjs {js_name} ({m[1]}) differs from pinned {expected_val}")
    for js_name, expected_str in SHARED_SDK_FIXED_STRINGS.items():
        m = re.search(rf"\bexport\s+const\s+{js_name}\s*=\s*'([^']+)'\s*;", text)
        require(m is not None and m[1] == expected_str,
                f"shared/nativeSmartAccount.mjs {js_name} differs from pinned {expected_str}")

    m_schemes = re.search(r"\bexport\s+const\s+SCHEMES\s*=\s*Object\.freeze\(\{([\s\S]*?)\}\);", text)
    require(m_schemes is not None, "shared/nativeSmartAccount.mjs missing SCHEMES")
    entry_re = re.compile(
        r"(\d+)\s*:\s*Object\.freeze\(\{\s*"
        r"id\s*:\s*(\d+)\s*,\s*"
        r"name\s*:\s*'([^']+)'\s*,\s*"
        r"family\s*:\s*'([^']+)'\s*,\s*"
        r"keyBytes\s*:\s*(\d+|null)\s*,\s*"
        r"signatureBytes\s*:\s*(\d+|null)\s*,\s*"
        r"verificationCpuUnits\s*:\s*(\d+n|null)\s*,\s*"
        r"launchStatus\s*:\s*'([^']+)'\s*\}\)"
    )
    parsed = {}
    for row in entry_re.findall(m_schemes[1]):
        outer_id, inner_id, name, family, kb, sb, cpu, status = row
        require(outer_id == inner_id, f"shared SCHEMES key {outer_id} != id {inner_id}")
        sid = int(inner_id)
        require(sid not in parsed, f"shared SCHEMES duplicate id {sid}")
        parsed[sid] = {
            "id": sid,
            "name": name,
            "family": family,
            "keyBytes": None if kb == "null" else int(kb),
            "signatureBytes": None if sb == "null" else int(sb),
            "verificationCpuUnits": None if cpu == "null" else int(cpu.rstrip("n")),
            "launchStatus": status,
        }
    expected = {row["id"]: row for row in profile["scheme"]}
    require(parsed == expected, "shared/nativeSmartAccount.mjs SCHEMES differs from canonical profile")


def check_sdk_dts(path, profile, digest):
    text = path.read_text(encoding="utf-8")
    m_digest = re.search(r"\bexport\s+const\s+PROFILE_DIGEST\s*:\s*'([0-9a-f]{64})'\s*;", text)
    require(m_digest is not None and m_digest[1] == digest,
            "sdk/js/src/native/smartAccount.d.ts PROFILE_DIGEST differs from canonical profile")
    for js_name, prof_key in SHARED_SDK_CONSTANTS.items():
        m = re.search(rf"\bexport\s+const\s+{js_name}\s*:\s*(\d+)n?\s*;", text)
        require(m is not None, f"sdk/js/src/native/smartAccount.d.ts missing literal {js_name}")
        require(int(m[1]) == profile[prof_key],
                f"sdk/js/src/native/smartAccount.d.ts {js_name} ({m[1]}) differs from canonical {prof_key} ({profile[prof_key]})")
    for js_name, expected_val in SHARED_SDK_FIXED_INTS.items():
        m = re.search(rf"\bexport\s+const\s+{js_name}\s*:\s*(0x[0-9a-fA-F]+|\d+)n?\s*;", text)
        require(m is not None, f"sdk/js/src/native/smartAccount.d.ts missing literal {js_name}")
        require(int(m[1], 0) == expected_val,
                f"sdk/js/src/native/smartAccount.d.ts {js_name} ({m[1]}) differs from pinned {expected_val}")
    for js_name, expected_str in SHARED_SDK_FIXED_STRINGS.items():
        m = re.search(rf"\bexport\s+const\s+{js_name}\s*:\s*'([^']+)'\s*;", text)
        require(m is not None and m[1] == expected_str,
                f"sdk/js/src/native/smartAccount.d.ts {js_name} differs from pinned {expected_str}")


def parse_shared_manifest(path):
    text = path.read_text(encoding="utf-8")
    ver_match = re.search(r"\bexport\s+const\s+ABI_VERSION\s*=\s*(\d+)\s*;", text)
    require(ver_match is not None and int(ver_match[1]) == 1, "shared/nativeManifest.mjs must export ABI_VERSION = 1")

    def extract_array(var_name):
        m = re.search(rf"\bexport\s+const\s+{var_name}\s*=\s*(\[[\s\S]*?\]);", text)
        require(m is not None, f"shared/nativeManifest.mjs missing {var_name}")
        # Evaluate safe JSON-like array (all double or single quotes; convert single to double JSON)
        raw = m[1].replace("'", '"')
        raw = re.sub(r",\s*(\])", r"\1", raw)
        return json.loads(raw)

    methods_rows = extract_array("METHODS")
    events_rows = extract_array("EVENTS")
    methods = [
        {
            "name": row[0],
            "returntype": row[1],
            "safe": row[2],
            "parameters": [{"name": p.split(":")[0], "type": p.split(":")[1]} for p in row[3:]],
        }
        for row in methods_rows
    ]
    events = [
        {
            "name": row[0],
            "parameters": [{"name": p.split(":")[0], "type": p.split(":")[1]} for p in row[1:]],
        }
        for row in events_rows
    ]
    return methods, events


def compare_rows(expected, actual, fields, label):
    expected_names = [row["name"] for row in expected]
    actual_names = [row["name"] for row in actual]
    require(len(actual_names) == len(set(actual_names)), f"{label} contains duplicate names")
    require(
        set(expected_names) == set(actual_names),
        f"{label} set differs: missing {sorted(set(expected_names) - set(actual_names))}, "
        f"extra {sorted(set(actual_names) - set(expected_names))}",
    )
    by_name = {row["name"]: row for row in actual}
    for row in expected:
        name = row["name"]
        for field in fields:
            got, want = by_name[name][field], row[field]
            require(type(got) is type(want) and got == want,
                    f"{label} {name}: {field}: expected {want!r}, got {got!r}")
    require(expected_names == actual_names, f"{label} order differs from the canonical declaration")


def check_profile_metadata(metadata):
    for field in ("protocolVersion", "abiVersion", "recordSchemaVersion"):
        require(type(metadata.get(field)) is int and metadata[field] == 1,
                f"native profile {field}: expected 1")
    require(metadata["protocolParameters"] == PARAMETER_PATH,
            f"native profile protocolParameters: expected {PARAMETER_PATH}")


def validate(declaration, fixture, parameters, native, shared_manifest=SHARED_MANIFEST, shared_sdk=SHARED_SDK, sdk_dts=SDK_DTS):
    require(type(declaration["abiVersion"]) is int and declaration["abiVersion"] == 1,
            "expected a native SmartAccount ABI declaration")
    methods, events = declaration["methods"], declaration["events"]
    require(len(methods) == 23 and len(events) == 13,
            f"expected 23 SmartAccount methods and 13 events, got {len(methods)}/{len(events)}")
    require(len({event["id"] for event in events}) == len(events), "duplicate SmartAccount event ID")

    profile = load(parameters)
    base_cpu = profile["baseCpuUnits"]
    digest = declaration["profileParameterDigest"]
    require(profile_digest(parameters) == digest, "profile digest differs from canonical ABI")

    for enabled in (False, True):
        source_methods, source_events, sources, str_table = source_abi(native, base_cpu, paymaster=enabled)
        expected = sorted(methods + paymaster_methods(), key=lambda row: row["name"]) if enabled else methods
        label = "Paymaster source" if enabled else "source"
        compare_rows(expected, source_methods, METHOD_FIELDS + ("callFlags", "activeIn"), f"{label} method")
        compare_rows(events, source_events, EVENT_FIELDS + ("id",), f"{label} event")
        require(all(row["activeIn"] == "HF_PostQuantum" for row in source_events),
                "all SmartAccount events must declare Hardfork.HF_PostQuantum")
        require(str_table.get("SmartAccountProtocol.ProfileDigestHex") == digest,
                "source SmartAccountProtocol.ProfileDigestHex differs from canonical profile")
        check_wire_constants(sources, profile)
        check_cryptolib_verify_by_key_hash(sources, base_cpu)

    require(fixture["name"] == declaration["name"] == "SmartAccount", "manifest name differs from SmartAccount")
    extra = fixture["extra"]["smartAccount"]
    require(type(extra["abiVersion"]) is int and extra["abiVersion"] == 1, "manifest abiVersion is not 1")
    require(extra["profileParameterDigest"] == digest, "manifest profileParameterDigest differs from profile")
    compare_rows(methods, fixture["abi"]["methods"], METHOD_FIELDS, "manifest method")
    compare_rows(events, fixture["abi"]["events"], EVENT_FIELDS, "manifest event")

    if shared_manifest is not None:
        shared_methods, shared_events = parse_shared_manifest(shared_manifest)
        compare_rows(methods, shared_methods, METHOD_FIELDS, "shared method")
        compare_rows(events, shared_events, EVENT_FIELDS, "shared event")

    if shared_sdk is not None:
        check_shared_sdk(shared_sdk, profile, digest)

    if sdk_dts is not None:
        check_sdk_dts(sdk_dts, profile, digest)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fixture", type=Path, default=FIXTURE, help="emitted manifest to verify")
    args = parser.parse_args()
    declaration = load(ABI)
    check_profile_metadata(load(PROFILE))
    validate(declaration, load(args.fixture), PARAMETERS, NATIVE, SHARED_MANIFEST, SHARED_SDK)
    print(f"SmartAccount native ABI verified: {len(declaration['methods'])} methods, {len(declaration['events'])} events"
          f"; opt-in HF_Paymaster adds {len(paymaster_methods())} methods")


if __name__ == "__main__":
    try:
        main()
    except (OSError, KeyError, TypeError, ValueError) as exc:
        sys.exit(f"SmartAccount native ABI check failed: {exc}")
