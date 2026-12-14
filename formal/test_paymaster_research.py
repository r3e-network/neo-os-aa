"""Independent Coq checks for the draft, outside the v1 model inventory."""

import os
from pathlib import Path
import re
import tempfile
import unittest

if __package__:
    from . import verify
else:
    import verify


class AtomicSponsorship(unittest.TestCase):
    source = verify.ROOT / "research" / "PaymasterAtomicity.v"

    def test_candidate_invariants(self):
        source = self.source
        text = source.read_text(encoding="utf-8")
        names = verify.assumptions_to_audit(text)
        self.assertTrue({
            "window_exact", "receipt_exact", "failure_discards_block",
            "ordinary_fault_fee", "accepted_accounting", "no_reuse",
            "usage_exact", "sponsorship_exact",
            "action_policy_exact", "action_step_exact", "action_pair_exact",
            "action_block_accounting", "action_quota_exceeded", "action_failure_rollback",
        }.issubset(names))
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            (folder / source.name).write_text(text, encoding="utf-8")
            proof = verify.run([os.environ.get("COQC", "coqc"), "-q", source.name],
                               folder, folder / "proof.log")
            self.assertEqual(proof.returncode, 0, proof.stdout[-1600:])
            self.assertNotIn("Axioms:", proof.stdout)
            self.assertEqual(proof.stdout.splitlines().count("Closed under the global context"), len(names))
            checked = verify.run([os.environ.get("COQCHK", "coqchk"), "-silent", source.stem],
                                 folder, folder / "kernel.log")
            self.assertEqual(checked.returncode, 0, checked.stdout[-1600:])

    def test_rule_mutations(self):
        changes = (
            ("enabled c &&", "true &&"),
            ("activation c <=?", "activation c <?"),
            ("&& parent_service c", "&& true"),
            ("&& parent_plan c", "&& true"),
            ("expiry <=? finish c", "true"),
            ("halted r &&", "true &&"),
            ("created r &&", "true &&"),
            ("returned && event", "returned && true"),
            ("returned && event", "true && event"),
            ("if successful r then", "if true then"),
            ("if eligible c expiry &&", "if true &&"),
            ("if cost t <=? balance s", "if true"),
            ("negb (existsb (N.eqb id) (used s))\n          then", "true\n          then"),
            ("f <=? cap c", "f <? cap c"),
            ("f <=? budget s", "true"),
            ("1 <=? slots s", "true"),
            ("(budget s - f)", "(budget s)"),
            ("(slots s - 1)", "(slots s)"),
            ("(id :: used s)", "(used s)"),
            ("(balance s - f) (budget s) (slots s)", "(balance s) (budget s) (slots s)"),
            ("actor_signed a &&", "true &&"),
            ("&& address_allowed a", "&& true"),
            ("&& bound_script a", "&& true"),
            ("target_installed a &&", "true &&"),
            ("&& target_at_parent a", "&& true"),
            ("&& target_at_entry a", "&& true"),
            ("confined a &&", "true &&"),
            ("&& call_halted a", "&& true"),
            ("&& returned_true a", "&& true"),
            ("(0 <? per_user p)", "true"),
            ("(per_user p <=? plan_count p)", "true"),
            ("(action_fee a <=? cap (window p))", "true"),
            ("(uses s (actor a) <? per_user p)", "(uses s (actor a) <=? per_user p)"),
            ("(action_fee a <=? allowance s)", "true"),
            ("(0 <? places_left s)", "true"),
            ("(allowance s - action_fee a)", "(allowance s)"),
            ("(places_left s - 1)", "(places_left s)"),
            ("if who =? actor a then 1 else 0", "1"),
            ("action_trial p next tail", "action_trial p s tail"),
            ("| None => parent", "| None => ActionFunds 0 0 0 (uses parent)"),
        )
        compiler = os.environ.get("COQC", "coqc")
        text = self.source.read_text(encoding="utf-8")
        theorem_count = len(verify.assumptions_to_audit(text))
        for old, new in changes:
            with self.subTest(rule=old, replacement=new), tempfile.TemporaryDirectory() as tmp:
                folder = Path(tmp)
                mutant = verify.replace_once(text, old, new)
                # The definitions are interleaved with their proofs.
                definitions, count = re.subn(
                    r"(?ms)^Theorem .*?^Print Assumptions \w+\.", "", mutant,
                )
                self.assertEqual(count, theorem_count)
                (folder / "Rules.v").write_text(definitions, encoding="utf-8")
                rules = verify.run([compiler, "-q", "Rules.v"], folder, folder / "rules.log")
                self.assertEqual(rules.returncode, 0, rules.stdout[-1600:])
                (folder / self.source.name).write_text(mutant, encoding="utf-8")
                result = verify.run([compiler, "-q", self.source.name], folder, folder / "proof.log")
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("Error:", result.stdout)
                self.assertNotIn("Syntax error", result.stdout)
