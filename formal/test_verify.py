import contextlib
import hashlib
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import patch

if __package__:
    from . import check_cil, verify
else:
    import check_cil
    import verify


class FormalRunnerTests(unittest.TestCase):
    def test_wire_examples_against_joint_proofs(self):
        node = shutil.which(os.environ.get("NODE", "node"))
        coqc = shutil.which(os.environ.get("COQC", "coqc"))
        checker = shutil.which(os.environ.get("COQCHK", "coqchk"))
        if not (node and coqc and checker):
            self.skipTest("wire comparisons need Node.js, coqc and coqchk")
        examples = subprocess.check_output([node, "formal/wire_examples.mjs"], cwd=verify.ROOT.parent,
                                           encoding="utf-8", timeout=60)
        self.assertEqual(len(verify.assumptions_to_audit(examples)), 4 + 3 + 2 * 55 + 2)
        for case in ("wire_single_proxy", "wire_threshold_proxy"):
            self.assertIn(case, verify.assumptions_to_audit(examples))
        with tempfile.TemporaryDirectory() as scratch:
            base = Path(scratch)
            for source in (verify.MODEL, verify.JOINT):
                shutil.copyfile(verify.ROOT / source, base / Path(source).name)
            (base / "WireExamples.v").write_text(examples, encoding="utf-8")
            for filename in (Path(verify.MODEL).name, Path(verify.JOINT).name, "WireExamples.v"):
                result = verify.run([coqc, "-q", filename], base, base / (filename + ".log"))
                self.assertEqual(result.returncode, 0, result.stdout[-1200:])
            self.assertEqual(result.stdout.splitlines().count("Closed under the global context"), 119)
            kernel = verify.run([checker, "-silent", "WireExamples"], base, base / "kernel.log")
            self.assertEqual(kernel.returncode, 0, kernel.stdout[-1200:])

    def test_reviewed_profile_fingerprint_and_model_inventory(self):
        inputs = verify.snapshot(verify.ROOT.parent)
        self.assertEqual(set(inputs), {verify.SPEC, verify.PROFILE, f"formal/{verify.MODEL}",
                                      "formal/coq/SmartAccountPostQuantum.v",
                                      "formal/coq/SmartAccountSessionWire.v", "tests/fixtures/session-slot-refinement.json"})
        self.assertEqual(verify.profile_digest(inputs[verify.PROFILE]), verify.PROFILE_DIGEST)
        reports = verify.ROOT.parent / "docs/engineering/iara"
        model = json.loads((reports / "MODEL.json").read_bytes())
        cil = json.loads((reports / "CIL.json").read_bytes())
        for report, passed in ((model, "modelChecksPassed"), (cil, "cilChecksPassed")):
            self.assertIs(report[passed], True)
            self.assertIs(report["implementationVerified"], False)
            self.assertIs(report["releaseGatePassed"], False)
            self.assertEqual(report["profileDigest"], verify.PROFILE_DIGEST)
        self.assertEqual(model["inputSha256"], {
            path: hashlib.sha256(raw).hexdigest() for path, raw in inputs.items()
        })
        names = [name for module in (verify.MODEL, verify.JOINT, verify.SESSION)
                 for name in verify.assumptions_to_audit(inputs[f"formal/{module}"].decode("utf-8"))]
        self.assertEqual(model["theorems"], names)
        self.assertEqual(model["coqMutationsRejected"], list(verify.MUTATIONS))
        sources = check_cil.sources()
        self.assertEqual(cil["modelSha256"], {
            name: hashlib.sha256(source.encode("utf-8")).hexdigest() for name, source in sources.items()
        })
        self.assertEqual(cil["proofs"], verify.assumptions_to_audit(sources["SmartAccountCil"]))

    def test_explicit_custody_target_is_checked_at_proposal_and_application(self):
        source = (verify.ROOT / verify.MODEL).read_text(encoding="utf-8")
        names = verify.assumptions_to_audit(source)
        for theorem in ("explicit_custody_target_iff", "propose_single_key_exit_iff", "apply_single_key_exit_iff"):
            self.assertIn(theorem, names)
        for label in ("exit-accepts-empty-target", "exit-accepts-other-key", "exit-accepts-multiple-targets",
                      "exit-accepts-single-mode", "exit-proposal-ignores-spendability",
                      "exit-proposal-drops-target", "exit-apply-ignores-target"):
            self.assertIn(label, verify.MUTATIONS)

    def test_proxy_activation_uses_one_entry_and_the_committed_parent(self):
        source = (verify.ROOT / verify.MODEL).read_text(encoding="utf-8")
        names = verify.assumptions_to_audit(source)
        for theorem in ("proxy60_entry_iff", "smartaccount_activation_unavailable",
                        "iara_first_plan_use", "proxy60_activation_boundaries",
                        "proxy60_genesis_deployment"):
            self.assertIn(theorem, names)
        for label in ("proxy-ignores-disabled", "proxy-drops-fork-floor", "proxy-excludes-first-parent",
                      "plan-same-block-use", "plan-installed-before-service",
                      "proxy-allows-missing-parent", "proxy-accepts-unrelated-state"):
            self.assertIn(label, verify.MUTATIONS)
            old, new = verify.MUTATIONS[label]
            self.assertNotEqual(verify.replace_once(source, old, new), source)

    def test_joint_obligations_are_present_and_audited(self):
        source = (verify.ROOT / "coq/SmartAccountPostQuantum.v").read_text(encoding="utf-8")
        names = verify.assumptions_to_audit(source)
        for name in ("trace_counters_monotone", "revocation_survives_all_traces",
                     "threshold_masks_iff", "guardian_masks_iff", "effective_masks_iff",
                     "policy_timelock_minimum", "signing_lengths_separate_domains",
                     "iara_pq_invocation_sizes", "ml_dsa_65_threshold_budget", "invalid_schedule_rejected_iff",
                     "scheme_visibility_before_introduction", "complete_scheme_timeline",
                     "full_retirement_is_permanent", "retiring_without_cutoff_remains_usable",
                     "retiring_preserves_only_existing_roles", "permanently_reserved_row",
                     "payment_resolves_registered_credential", "retired_credential_cannot_pay",
                     "checked_threshold_window_iff", "checked_threshold_window_profiles",
                     "propose_threshold_baseline_agrees", "timed_single_key_exit_iff",
                     "timed_single_key_apply_iff", "sa_v1_script_length", "sa_v1_extract_exact",
                     "sa_v1_fixed_call", "sa_v1_recognize_exact", "sa_v1_history_exact",
                     "sa_v1_rotation_changes_authority"):
            self.assertIn(name, names)
        self.assertNotIn("retirement_is_permanent_for_fixed_schedule", names)

    def test_joint_witness_constants_follow_reviewed_profile(self):
        profile = json.loads((verify.ROOT.parent / verify.PROFILE).read_bytes())
        source = (verify.ROOT / "coq/SmartAccountPostQuantum.v").read_text(encoding="utf-8")
        verify.check_witness_constants(source, profile)
        for name in ("ML65_PK", "ML65_SIG", "UOV_PK", "UOV_SIG", "SQI_PK", "SQI_SIG",
                     "FALCON1024_PK", "FALCON1024_SIG", "INVOCATION_LIMIT", "ROSTER_LIMIT"):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, name):
                verify.check_witness_constants(source.replace(f"{name} : N :=", f"{name} : N := 1 +"), profile)

    def test_session_refinement_obligations_and_concrete_examples(self):
        source = (verify.ROOT / "coq/SmartAccountSessionWire.v").read_text(encoding="utf-8")
        names = verify.assumptions_to_audit(source)
        for theorem in ("big_endian_roundtrip", "decode_encoded_slot", "slot_guard_refines_grant",
                        "slot_guard_refines_revocation", "checked_revoke_all_no_wrap"):
            self.assertIn(theorem, names)
        data = (verify.ROOT.parent / verify.SESSION_VECTORS).read_bytes()
        generated = verify.session_examples(data)
        self.assertEqual(len(verify.assumptions_to_audit(generated)), 6)
        rows = json.loads(data)
        for field, value in (("scope", 3), ("epoch", -1), ("sessionEpoch", 1 << 64),
                             ("validUntil", True), ("sessionHex", "00"), ("contractWireHex", "zz" * 20)):
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, field):
                verify.session_examples(json.dumps([{**rows[0], field: value}, *rows[1:]]))
        with self.assertRaisesRegex(ValueError, "three"):
            verify.session_examples("[]")

    def test_kernel_checks_all_modules_and_rejects_failure(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            with patch.object(verify.shutil, "which", return_value=None):
                with self.assertRaisesRegex(ValueError, "coqchk"):
                    verify.check_kernel(root, root)
            with patch.object(verify.shutil, "which", return_value="coqchk"), patch.object(verify, "run") as run:
                run.return_value.returncode = 1
                with self.assertRaisesRegex(ValueError, "kernel"):
                    verify.check_kernel(root, root)
                run.return_value.returncode = 0
                names = verify.check_kernel(root, root)
                self.assertEqual(names, ["SmartAccountWitnessFirst", "SmartAccountPostQuantum",
                                         "SmartAccountSessionWire", "SessionWireExamples"])
                self.assertEqual(run.call_args.args[0], ["coqchk", "-silent", *names])

    def test_every_mutation_matches_model_once(self):
        source = (verify.ROOT / verify.MODEL).read_text(encoding="utf-8")
        for label, (old, new) in verify.MUTATIONS.items():
            with self.subTest(mutation=label):
                mutated = verify.replace_once(source, old, new)
                self.assertNotEqual(mutated, source)

    def test_drifted_profile_is_not_current(self):
        inputs = verify.snapshot(verify.ROOT.parent)
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            for name, content in inputs.items():
                path = root / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(content)
            profile = json.loads(inputs[verify.PROFILE])
            profile["thresholdRosterMax"] = 11
            (root / verify.PROFILE).write_text(json.dumps(profile), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Not the SmartAccount Witness-First"):
                verify.snapshot(root)
            profile = json.loads(inputs[verify.PROFILE])
            profile["baseCpuUnits"] += 1
            (root / verify.PROFILE).write_text(json.dumps(profile), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "fingerprint changed"):
                verify.snapshot(root)

    def test_duplicate_profile_member_fails_before_canonicalization(self):
        with self.assertRaisesRegex(ValueError, "Duplicate profile member"):
            verify.profile_digest('{"protocolVersion": 0, "protocolVersion": 1}')

    def test_fail_closed_overwrites_existing_success_and_rejects_reference_mode(self):
        for mode, message in (([], "no reviewed implementation"), (["--reference-models"], "Retired prior")):
            with self.subTest(mode=mode), tempfile.TemporaryDirectory() as temp:
                receipt = Path(temp) / "result.json"
                receipt.write_text('{"implementationVerified":true,"releaseGatePassed":true}')
                with contextlib.redirect_stderr(io.StringIO()), patch.object(verify, "check_model") as model:
                    self.assertEqual(verify.main(["--output", temp, "--native-core-root", temp, *mode]), 1)
                model.assert_not_called()
                report = json.loads(receipt.read_text())
                self.assertEqual(report["mode"], "implementation-gate")
                self.assertFalse(report["releaseGatePassed"])
                self.assertFalse(report["implementationVerified"])
                self.assertFalse(report["modelChecksPassed"])
                self.assertIn(message, report["failure"])

    def test_missing_prover_does_not_write_success(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(verify.shutil, "which", return_value=None):
            with contextlib.redirect_stderr(io.StringIO()):
                self.assertEqual(verify.main(["--model-only", "--output", temp]), 1)
            report = json.loads((Path(temp) / "model-result.json").read_text())
            self.assertFalse(report["modelChecksPassed"])
            self.assertIn("compiler not found", report["failure"])

    def test_model_only_never_writes_release_receipt(self):
        with tempfile.TemporaryDirectory() as temp:
            result = {"theorems": ["an abstract theorem"], "coqMutationsRejected": ["a mutation"]}
            with patch.object(verify, "check_model", return_value=result), contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(verify.main(["--model-only", "--output", temp]), 0)
            self.assertFalse((Path(temp) / "result.json").exists())
            report = json.loads((Path(temp) / "model-result.json").read_text())
            self.assertTrue(report["modelChecksPassed"])
            self.assertFalse(report["releaseGatePassed"])
            self.assertFalse(report["implementationVerified"])

    def test_audit_rejects_an_unaudited_or_unproven_theorem(self):
        for source in (
            "Theorem t : True. Proof. exact I. Qed.",
            "Theorem t : True. Admitted. Print Assumptions t.",
        ):
            with self.subTest(source=source), self.assertRaises(ValueError):
                verify.assumptions_to_audit(source)

    def test_mutation_must_match_once(self):
        for source in ("no match", "guard guard"):
            with self.subTest(source=source), self.assertRaisesRegex(ValueError, "exactly one match"):
                verify.replace_once(source, "guard", "true")


if __name__ == "__main__":
    unittest.main()
