#!/usr/bin/env python3
"""Check SmartAccount Witness-First policy abstractions offline; implementation gate remains OPEN."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parent
SPEC = "protocol/NEO_SmartAccount_Protocol.md"
PROFILE = "protocol/profile.json"
PROFILE_DIGEST = "7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e"
MODEL = "coq/SmartAccountWitnessFirst.v"
JOINT = "coq/SmartAccountPostQuantum.v"
SESSION = "coq/SmartAccountSessionWire.v"
SESSION_VECTORS = "tests/fixtures/session-slot-refinement.json"
SESSION_EXAMPLES = "SessionWireExamples"

# Each mutation removes or weakens a normative condition in SmartAccountWitnessFirst.v.
# Definitions must still typecheck while at least one theorem proof fails.
MUTATIONS = {
    "mode-not-exclusive": (
        "  | ModeSingleKey => N.eqb (custody_key c) signer_key && N.eqb (epoch c) signed_epoch\n  | ModeThreshold => false",
        "  | ModeSingleKey => N.eqb (custody_key c) signer_key && N.eqb (epoch c) signed_epoch\n  | ModeThreshold => N.eqb (custody_key c) signer_key",
    ),
    "rotation-same-epoch": (
        "State (Control new_key new_is_pq (mode c) (N.succ (epoch c)) (roster_gen c) (session_epoch c) (guardian_gen c)) None",
        "State (Control new_key new_is_pq (mode c) (epoch c) (roster_gen c) (session_epoch c) (guardian_gen c)) None",
    ),
    "rotation-keeps-pending": (
        "State (Control new_key new_is_pq (mode c) (N.succ (epoch c)) (roster_gen c) (session_epoch c) (guardian_gen c)) None",
        "State (Control new_key new_is_pq (mode c) (N.succ (epoch c)) (roster_gen c) (session_epoch c) (guardian_gen c)) (st_pending st)",
    ),
    "mode-threshold-allows-single-admin": (
        "| ModeThreshold => has_quorum",
        "| ModeThreshold => has_custody_sig",
    ),
    "zero-block-delay": (
        "Definition THRESHOLD_DELAY_BLOCKS : N := 40320%N.",
        "Definition THRESHOLD_DELAY_BLOCKS : N := 0%N.",
    ),
    "early-threshold-apply": (
        "  if N.leb (prop_ready p) now && N.leb now (prop_end p) &&",
        "  if true && N.leb now (prop_end p) &&",
    ),
    "expired-threshold-apply": (
        "  if N.leb (prop_ready p) now && N.leb now (prop_end p) &&",
        "  if N.leb (prop_ready p) now && true &&",
    ),
    "cancel-single-without-custody": (
        "| ModeSingleKey => has_custody_sig",
        "| ModeSingleKey => true",
    ),
    "cancel-threshold-same-roster-gen": (
        "Some (Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c))",
        "Some (Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (guardian_gen c))",
    ),
    "pq-quorum-allows-classic": (
        "| ModeThreshold => classic_count (members r) <? threshold_m r",
        "| ModeThreshold => true",
    ),
    "pq-guardian-allows-classic": (
        "| Some gr => classic_count (guardians gr) <? guard_m gr",
        "| Some gr => true",
    ),
    "session-skips-epoch-check": (
        "N.eqb (sess_epoch s) (epoch c) &&",
        "true &&",
    ),
    "worst-case-underbounds": (
        "overhead + m * max_unit_cost <=? budget.",
        "true.",
    ),
    "session-skips-fee-cap": (
        "N.leb tx_fee (sess_max_fee s) &&",
        "true &&",
    ),
    "revoke-all-same-session-epoch": (
        "  Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (N.succ (session_epoch c)) (guardian_gen c).",
        "  Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (guardian_gen c).",
    ),
    "grant-session-ignores-tombstone": (
        "  if negb tombstoned &&",
        "  if true &&",
    ),
    "grant-session-skips-session-epoch-bind": (
        "     N.eqb signed_session_epoch (session_epoch c) &&",
        "     true &&",
    ),
    "set-guardians-same-guard-gen": (
        "    let next_c := Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (N.succ (guardian_gen c)) in",
        "    let next_c := Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (guardian_gen c) in",
    ),
    "initiate-recovery-same-guard-gen": (
        "    let next_gen := N.succ (guardian_gen c) in",
        "    let next_gen := guardian_gen c in",
    ),
    "cancel-recovery-same-guard-gen": (
        "    Some (Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (N.succ (guardian_gen c)))",
        "    Some (Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (guardian_gen c))",
    ),
    "zero-recovery-delay": (
        "Definition RECOVERY_MIN_DELAY_BLOCKS : N := 40320%N.",
        "Definition RECOVERY_MIN_DELAY_BLOCKS : N := 0%N.",
    ),
    "verify-message-allows-session": (
        "  | 2 => match mode c with ModeThreshold => has_quorum | ModeSingleKey => false end\n  | _ => false",
        "  | 2 => match mode c with ModeThreshold => has_quorum | ModeSingleKey => false end\n  | 3 => true\n  | _ => false",
    ),
    "disable-threshold-allows-unspendable-custody": (
        "      if custody_spendable && explicit_custody_target c (prop_members p) then",
        "      if explicit_custody_target c (prop_members p) then",
    ),
    "exit-accepts-empty-target": (
        "  match mode c, targets with",
        "  match mode c, targets with\n  | ModeThreshold, [] => true",
    ),
    "exit-accepts-other-key": (
        "| ModeThreshold, [(key, _)] => N.eqb key (custody_key c)",
        "| ModeThreshold, [(key, _)] => true",
    ),
    "exit-accepts-multiple-targets": (
        "| ModeThreshold, [(key, _)] => N.eqb key (custody_key c)",
        "| ModeThreshold, (key, _) :: _ => N.eqb key (custody_key c)",
    ),
    "exit-accepts-single-mode": (
        "| ModeThreshold, [(key, _)] => N.eqb key (custody_key c)",
        "| _, [(key, _)] => N.eqb key (custody_key c)",
    ),
    "exit-proposal-ignores-spendability": (
        "then custody_spendable && explicit_custody_target c new_members",
        "then explicit_custody_target c new_members",
    ),
    "exit-proposal-drops-target": (
        "(epoch c) (roster_gen c) new_m new_members)",
        "(epoch c) (roster_gen c) new_m (if new_m =? 0 then [] else new_members))",
    ),
    "exit-apply-ignores-target": (
        "      if custody_spendable && explicit_custody_target c (prop_members p) then",
        "      if custody_spendable then",
    ),
    "propose-overwrite-same-roster-gen": (
        "           | Some _ => Control (custody_key c0) (custody_is_pq c0) (mode c0) (epoch c0) (N.succ (roster_gen c0)) (session_epoch c0) (guardian_gen c0)",
        "           | Some _ => c0",
    ),
    "session-skips-roster-gen-check": (
        "  N.eqb (sess_gen s) (roster_gen c) &&",
        "  true &&",
    ),
    "session-allows-core-target": (
        "  negb (N.eqb (sess_allowed_contract s) smart_account_core_id) &&",
        "  true &&",
    ),
    "session-skips-expiry-check": (
        "  N.leb now (sess_valid_until s) &&",
        "  true &&",
    ),
    "finalize-recovery-keeps-pending": (
        "  | Some c' => Some (State c' None)",
        "  | Some c' => Some (State c' (st_pending st))",
    ),
    "finalize-recovery-same-epoch": (
        "                  (N.succ (epoch c)) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c))",
        "                  (epoch c) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c))",
    ),
    "expired-recovery-allows-live-overwrite": (
        "                  | Some prev => pending_recovery_live c prev now",
        "                  | Some prev => false",
    ),
    "scheme-5-allowed-when-active": (
        "  negb (scheme_id =? BANNED_SCHEME_FALCON_UNPADDED) &&\n  match status with\n  | StatusActive => true",
        "  true &&\n  match status with\n  | StatusActive => true",
    ),
    "retiring-allows-new-adoption": (
        "  | StatusActive => true\n  | StatusReserved => false\n  | StatusRetiring => false",
        "  | StatusActive => true\n  | StatusReserved => false\n  | StatusRetiring => true",
    ),
    "bootstrap-allows-zero-account-id": (
        "  : option account_control :=\n  if negb (N.eqb account_id 0%N) &&",
        "  : option account_control :=\n  if true &&",
    ),
    "rotate-custody-allows-same-key": (
        "     negb (N.eqb new_key (custody_key c)) &&",
        "     true &&",
    ),
    "set-guardians-keeps-pending-recovery": (
        "  | Some (c', g_opt) => Some (FullState c' (full_pending fst) None, g_opt)",
        "  | Some (c', g_opt) => Some (FullState c' (full_pending fst) (full_recovery fst), g_opt)",
    ),
    "grant-session-allows-same-gen-overwrite": (
        "                 | SlotActive prev => session_matches_current_gen c prev",
        "                 | SlotActive _ => false",
    ),
    "live-check-witness-allows-tombstone": (
        "  | SlotTombstone ep gen se => false\n  | SlotEmpty => false",
        "  | SlotTombstone ep gen se => true\n  | SlotEmpty => false",
    ),
    "multi-witness-ignores-gas-ceiling": (
        "  N.leb (sum_witness_gas costs) MAX_VERIFICATION_GAS_DATOSHI.",
        "  true.",
    ),
    "witness-rules-or-weakens-boundary": (
        "  | WcOr l r => cond_enforces_boundary req_caller target_h l && cond_enforces_boundary req_caller target_h r",
        "  | WcOr l r => cond_enforces_boundary req_caller target_h l || cond_enforces_boundary req_caller target_h r",
    ),
    "witness-rules-default-allow": (
        "  | [] => false\n  | rw :: rest =>",
        "  | [] => true\n  | rw :: rest =>",
    ),
    "declarative-retiring-stays-active": (
        "             | Some hr => if N.leb hr now then StatusRetiring else StatusActive",
        "             | Some hr => StatusActive",
    ),
    "check-witness-live-bootstrap-ignores-epoch": (
        "          N.eqb (epoch ctrl) 1%N && N.eqb (roster_gen ctrl) 0%N &&\n          N.eqb signed_epoch 0%N && N.eqb signed_gen 0%N && sig_matches_live",
        "          N.eqb signed_epoch 0%N && N.eqb signed_gen 0%N && sig_matches_live",
    ),
    "witness-first-allows-session-admin": (
        "  | TagBootstrapThreshold, ModeThreshold => true\n  | _, _ => false",
        "  | TagBootstrapThreshold, ModeThreshold => true\n  | TagSession, _ => true\n  | _, _ => false",
    ),
    "witness-first-ignores-entry-frame": (
        "  is_entry_caller &&\n  negb is_oracle &&\n  witness_scope_ok &&",
        "  negb is_oracle &&\n  witness_scope_ok &&",
    ),
    "witness-first-ignores-oracle-exclusion": (
        "  is_entry_caller &&\n  negb is_oracle &&\n  witness_scope_ok &&",
        "  is_entry_caller &&\n  witness_scope_ok &&",
    ),
    "apply-threshold-keeps-pending-recovery": (
        "  | Some (c', r_opt) => Some (FullState c' None None, r_opt)",
        "  | Some (c', r_opt) => Some (FullState c' None (full_recovery fst), r_opt)",
    ),
    "retiring-member-still-counts-as-pq": (
        "  | StatusReserved | StatusRetiring => false",
        "  | StatusReserved => false\n  | StatusRetiring => is_pq",
    ),
    "timelock-drops-baseline-floor": (
        "  N.max base_blocks scaled.",
        "  scaled.",
    ),
    "get-recovery-hides-cleared-guardian-gen": (
        "    | Some _, None, None => true",
        "    | Some _, None, None => false",
    ),
    "proxy-ignores-disabled": (
        "  match iara, deployed_parent with",
        "  match iara, deployed_parent with\n  | None, Some _ => true",
    ),
    "proxy-drops-fork-floor": (
        "  | Some h, Some p => N.leb h p && N.eqb (N.succ p) candidate",
        "  | Some h, Some p => N.eqb (N.succ p) candidate",
    ),
    "proxy-excludes-first-parent": (
        "  | Some h, Some p => N.leb h p && N.eqb (N.succ p) candidate",
        "  | Some h, Some p => N.ltb h p && N.eqb (N.succ p) candidate",
    ),
    "plan-same-block-use": (
        "N.ltb h installed && N.ltb installed candidate",
        "N.ltb h installed && N.leb installed candidate",
    ),
    "plan-installed-before-service": (
        "N.ltb h installed && N.ltb installed candidate",
        "N.leb h installed && N.ltb installed candidate",
    ),
    "proxy-allows-missing-parent": (
        "  match iara, deployed_parent with",
        "  match iara, deployed_parent with\n  | Some _, None => true",
    ),
    "proxy-accepts-unrelated-state": (
        "  | Some h, Some p => N.leb h p && N.eqb (N.succ p) candidate",
        "  | Some h, Some p => N.leb h p",
    ),
    "threshold-genesis-allows-retiring-member": (
        "     valid_roster_dims init_m init_members &&\n     all_members_active then",
        "     valid_roster_dims init_m init_members then",
    ),
    "threshold-genesis-allows-single-witness-first": (
        "  | TagBootstrapThreshold, ModeThreshold => true\n  | _, _ => false",
        "  | TagBootstrapThreshold, ModeThreshold => true\n  | TagBootstrapThreshold, ModeSingleKey => true\n  | _, _ => false",
    ),
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def replace_once(source, old, new):
    require(source.count(old) == 1 and old != new, f"Mutation must change exactly one match: {old!r}")
    return source.replace(old, new, 1)


def unique_object(pairs):
    obj = dict(pairs)
    require(len(obj) == len(pairs), "Duplicate profile member")
    return obj


def profile_digest(raw):
    profile = json.loads(raw, object_pairs_hook=unique_object)

    def check(value):
        if type(value) is dict:
            for k, v in value.items():
                check(k)
                check(v)
        elif type(value) is list:
            for item in value:
                check(item)
        elif type(value) is str:
            require(value.isascii(), "Non-ASCII string in normative profile")
        else:
            require(
                value is None or (type(value) is int and abs(value) < 2**53),
                "Unsupported JSON value in normative profile",
            )

    check(profile)
    require(
        type(profile) is dict
        and all(
            profile.get(k) == v
            for k, v in {
                "protocolVersion": 1,
                "recordSchemaVersion": 1,
                "thresholdRosterMax": 10,
                "guardianRosterMax": 10,
                "builtinThresholdChangeDelayBlocks": 40320,
                "recoveryMinDelayBlocks": 40320,
                "recoveryWindowBlocks": 40320,
            }.items()
        ),
        "Not the SmartAccount Witness-First 40320-block model profile",
    )
    canonical = json.dumps(profile, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("ascii")
    return hashlib.sha256(b"NeoSmartAccount/Profile" + canonical).hexdigest()


def check_witness_constants(source, profile):
    expected = {
        "INVOCATION_LIMIT": profile["witnessInvocationMaxBytes"],
        "ROSTER_LIMIT": profile["thresholdRosterMax"],
    }
    for sid, name in ((3, "UOV"), (4, "ML65"), (8, "SQI"), (9, "FALCON1024")):
        row = next(row for row in profile["scheme"] if row["id"] == sid)
        require(row["launchStatus"] == "Active", f"Expected active Iara scheme {sid}")
        expected[name + "_PK"] = row["keyBytes"]
        expected[name + "_SIG"] = row["signatureBytes"]
    code = strip_coq_comments(source)
    for name, value in expected.items():
        matches = re.findall(rf"^Definition\s+{name}\s*:\s*N\s*:=\s*(\d+)%N\.", code, re.M)
        require(matches == [str(value)], f"Coq {name} differs from protocol/profile.json")


def session_examples(raw):
    """Emit closed Coq computations from the same wire data used by the native tests."""
    rows = json.loads(raw, object_pairs_hook=unique_object)
    require(isinstance(rows, list) and len(rows) == 3, "Expected three session vectors")
    lines = ["From Coq Require Import Lists.List NArith.NArith.",
             "Require Import SmartAccountWitnessFirst SmartAccountSessionWire.",
             "Import ListNotations.", "Local Open Scope N_scope."]

    for i, row in enumerate(rows):
        require(isinstance(row, dict), f"Expected session object at index {i}")

        def number(field, bits, minimum=0):
            value = row.get(field)
            require(type(value) is int and minimum <= value < 1 << bits, f"Invalid {field} at index {i}")
            return value

        def octets(field, width):
            value = row.get(field)
            require(isinstance(value, str) and re.fullmatch(rf"[0-9a-fA-F]{{{width * 2}}}", value),
                    f"Invalid {field} at index {i}")
            return bytes.fromhex(value)

        scope = number("scope", 8)
        require(scope in (1, 2), f"Invalid scope at index {i}")
        height = number("validUntil", 32)
        contract = int.from_bytes(octets("contractWireHex", 20), "big")
        require(contract != 0, f"Zero contractWireHex at index {i}")
        fee = number("maxFee", 64, 1)
        counters = f'{number("epoch", 64, 1)} {number("rosterGen", 64)} {number("sessionEpoch", 64)}'
        active = f"SlotActive (SessionKey {scope}%nat {height} {contract} {fee} {counters})"
        for tag, slot, data in (("active", active, octets("sessionHex", 58)),
                                ("revoked", f"SlotTombstone {counters}", octets("revokedHex", 25))):
            suffix = f"{tag}_{i}"
            encoded = "; ".join(map(str, data))
            lines.extend([
                f"Definition case_{suffix} := {slot}.",
                f"Definition bytes_{suffix} : option (list N) := Some [{encoded}].",
                f"Example wire_{suffix} : and (encode_slot case_{suffix} = bytes_{suffix})",
                f"  (decode_slot bytes_{suffix} = Some case_{suffix}).",
                "Proof. vm_compute. now split. Qed.",
                f"Print Assumptions wire_{suffix}.",
            ])
    return "\n".join(lines) + "\n"


def snapshot(root):
    paths = (SPEC, PROFILE, f"formal/{MODEL}", f"formal/{JOINT}", f"formal/{SESSION}", SESSION_VECTORS)
    source = {name: (root / name).read_bytes() for name in paths}
    spec = source[SPEC].decode("utf-8")
    require(spec.startswith("# Neo N3 原生抗量子与 SmartAccount 协议"), "Wrong normative spec")
    require(
        PROFILE_DIGEST in spec and profile_digest(source[PROFILE]) == PROFILE_DIGEST,
        "Normative protocol profile fingerprint changed; review model applicability",
    )
    check_witness_constants(source[f"formal/{JOINT}"].decode("utf-8"), json.loads(source[PROFILE]))
    return source


DECLARATION = r"(?:Theorem|Lemma|Corollary|Proposition|Fact|Example|Remark)"


def strip_coq_comments(source):
    out = []
    i = 0
    n = len(source)
    depth = 0
    in_string = False
    while i < n:
        ch = source[i]
        if depth == 0:
            if ch == '"':
                out.append(ch)
                i += 1
                if in_string and i < n and source[i] == '"':
                    out.append(source[i])
                    i += 1
                else:
                    in_string = not in_string
                continue
            if not in_string and source.startswith("(*", i):
                depth = 1
                i += 2
                continue
            out.append(ch)
            i += 1
        else:
            if source.startswith("(*", i):
                depth += 1
                i += 2
            elif source.startswith("*)", i):
                depth -= 1
                i += 2
            elif ch == '"':
                i += 1
                while i < n:
                    if source[i] == '"':
                        i += 1
                        if i < n and source[i] == '"':
                            i += 1
                            continue
                        break
                    i += 1
            else:
                i += 1
    require(depth == 0, "Unterminated Coq comment")
    return "".join(out)


def assumptions_to_audit(source):
    source = strip_coq_comments(source)
    require(
        not re.search(r"\b(Admitted|admit|Abort|Axiom|Parameter|Hypothesis|give_up)\b", source),
        "Coq proof gap",
    )
    names = re.findall(rf"\b{DECLARATION}\s+(\w+)\s*:", source)
    audits = re.findall(r"\bPrint\s+Assumptions\s+(\w+)\s*\.", source)
    require(names and len(names) == len(set(names)) and sorted(names) == sorted(audits),
            "Every theorem must be audited exactly once")
    return names


def run(args, cwd, log):
    result = subprocess.run(
        args,
        cwd=cwd,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        encoding="utf-8",
        errors="replace",
        timeout=180,
        check=False,
    )
    log.write_text(result.stdout, encoding="utf-8")
    return result


def check_kernel(base, logs):
    checker = shutil.which(os.environ.get("COQCHK", "coqchk"))
    require(checker is not None, "Coq kernel checker not found (set COQCHK to coqchk)")
    modules = [Path(MODEL).stem, Path(JOINT).stem, Path(SESSION).stem, SESSION_EXAMPLES]
    result = run([checker, "-silent", *modules], base, logs / "coqchk.log")
    require(result.returncode == 0, "Coq kernel check failed (see coqchk.log)")
    return modules


def check_model(inputs, logs):
    coqc = shutil.which(os.environ.get("COQC", "coqc"))
    require(coqc is not None, "Coq compiler not found (set COQC to coqc)")
    name = Path(MODEL).name
    source = inputs[f"formal/{MODEL}"].decode("utf-8")
    version = run([coqc, "--version"], ROOT, logs / "coq-version.log")
    require(version.returncode == 0 and version.stdout.strip(), "Cannot read Coq version")
    with tempfile.TemporaryDirectory(prefix="sa-formal-") as scratch:
        base = Path(scratch)
        names = []
        examples = []
        sources = [(Path(module).name, inputs[f"formal/{module}"].decode("utf-8"), log, names)
                   for module, log in ((MODEL, "baseline.log"), (JOINT, "joint.log"), (SESSION, "session.log"))]
        sources.append((f"{SESSION_EXAMPLES}.v", session_examples(inputs[SESSION_VECTORS]),
                        "session-examples.log", examples))
        for filename, code, log, audited in sources:
            declarations = assumptions_to_audit(code)
            require(not set(names).intersection(declarations), "Ambiguous theorem name across models")
            (base / filename).write_text(code, encoding="utf-8")
            compiled = run([coqc, "-q", filename], base, logs / log)
            require(
                compiled.returncode == 0
                and "Axioms:" not in compiled.stdout
                and compiled.stdout.splitlines().count("Closed under the global context") == len(declarations),
                f"Coq model or assumption audit failed (see {log})",
            )
            audited.extend(declarations)
        modules = check_kernel(base, logs)

        def check_mutation(label):
            old, new = MUTATIONS[label]
            mutant = replace_once(source, old, new)
            directory = base / label
            directory.mkdir()
            prefix = re.split(rf"^{DECLARATION}\s", mutant, maxsplit=1, flags=re.M)[0]
            (directory / "Definitions.v").write_text(prefix, encoding="utf-8")
            definitions = run([coqc, "-q", "Definitions.v"], directory, logs / f"{label}-definitions.log")
            require(definitions.returncode == 0, f"Malformed mutation: {label}")
            (directory / name).write_text(mutant, encoding="utf-8")
            result = run([coqc, "-q", name], directory, logs / f"{label}-proof.log")
            require(
                result.returncode != 0 and "Error:" in result.stdout and "Syntax error" not in result.stdout,
                f"Model mutation was not rejected by a proof: {label}",
            )
            return label

        # Independent scratch directories, with deterministic receipt ordering.
        with ThreadPoolExecutor(max_workers=min(4, os.cpu_count() or 1)) as pool:
            rejected = list(pool.map(check_mutation, MUTATIONS))
    return {"toolVersions": {"coq": version.stdout.splitlines()[0]}, "theorems": names,
            "sessionWireExamples": examples, "kernelModules": modules, "coqMutationsRejected": rejected}


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path)
    parser.add_argument(
        "--native-core-root",
        type=Path,
        default=os.environ.get("NEOOS_NATIVE_CORE_SOURCE"),
        help="Accepted for release callers; an unreviewed core never closes the implementation gate",
    )
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--model-only", action="store_true", help="Run abstract Coq checks, not the release gate")
    mode.add_argument("--reference-models", action="store_true", help="Retired: prior models are archived")
    args = parser.parse_args(argv)
    logs = (args.output or ROOT / ".runs" / ("model" if args.model_only else "latest")).resolve()
    logs.mkdir(parents=True, exist_ok=True)
    report = dict(
        schema="sa-formal-result/v1",
        protocol=1,
        abi=1,
        recordSchema=1,
        mode="model-only" if args.model_only else "implementation-gate",
        modelChecksPassed=False,
        releaseGatePassed=False,
        implementationVerified=False,
    )
    path = logs / ("model-result.json" if args.model_only else "result.json")

    def save():
        path.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")

    save()
    try:
        require(not args.reference_models, "Retired prior models are not evidence for this protocol")
        require(
            args.model_only,
            "OPEN: no reviewed implementation/source/NeoVM refinement receipt; "
            "Use --model-only for abstract checks.",
        )
        inputs = snapshot(ROOT.parent)
        result = check_model(inputs, logs)
        require(snapshot(ROOT.parent) == inputs, "Inputs changed during verification")
        report.update(
            result,
            modelChecksPassed=True,
            profileDigest=PROFILE_DIGEST,
            inputSha256={name: hashlib.sha256(value).hexdigest() for name, value in inputs.items()},
        )
        print(
            f"PASS: SmartAccount Witness-First model only ({len(result['theorems'])} theorems, "
            f"{len(result['coqMutationsRejected'])} rejected mutations); implementation gate OPEN"
        )
        return 0
    except (ValueError, OSError, subprocess.TimeoutExpired) as error:
        report["failure"] = str(error)
        print(f"FAIL: {error}", file=sys.stderr)
        return 1
    finally:
        save()


if __name__ == "__main__":
    sys.exit(main())
