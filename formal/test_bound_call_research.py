"""Scope mode 3 (BoundCall) invocation-script model. Excluded from v1 proof counts."""

from pathlib import Path
import os
import re
import shutil
import subprocess
import tempfile
import unittest

if __package__:
    from . import verify
else:
    import verify

MODEL = "BoundCall.v"
BOUND_CALL_TESTS = "formal/bound-call.test.mjs"
BOUND_CALL_CORPUS = "formal/bound-call-corpus.mjs"

THEOREMS = {
    "le_width", "little_endian_roundtrip", "le_split", "put_le_get_le", "half_is_previous_bound",
    "bound_below_power", "bounds_increase", "half_bound_min", "firstn_exact", "skipn_exact",
    "int_at_push", "push_int_chain_step", "push_int_from_step", "push_int_from_reach",
    "push_int_from_at", "push_int_from_wide", "prefix_is_encoding", "int_at_sound", "leb_true",
    "leb_false", "push_int_small", "push_int_big", "read_int_of_nat", "chain_decodes",
    "push_int_decodes", "read_int_encodes", "list_eqb_eq", "list_eqb_refl", "read_data_sound",
    "read_data_push", "get_be_put_be", "put_be_length", "Forall_firstn", "Forall_skipn",
    "put_be_get_be_length", "parse_constraint_canonical", "Forall_app_r", "take_data_sound",
    "take_amount_sound", "take_count_sound", "take_target_sound", "recognize_sound",
}

# Each mutation drops one normative condition of the reader, the matcher or the constraint parser.
# The mutated model must still typecheck (checked with every proof admitted) while at least one
# proof fails, so a passing theorem really depends on the condition it names.
MUTATIONS = {
    "int-push-not-minimal": (
        "if negb (u <? width_bound k) then None else",
        "if false then None else",
    ),
    "data-maximum-ignored": (
        "if ((n <=? 255)%nat && (n <=? max)%nat) && (length (firstn n body) =? n)%nat",
        "if ((n <=? 255)%nat) && (length (firstn n body) =? n)%nat",
    ),
    "pushdata2-not-minimal": (
        "if ((256 <=? raw) && (raw <=? 65535) && (n <=? max)%nat) && (length (firstn n body) =? n)%nat",
        "if ((raw <=? 65535) && (n <=? max)%nat) && (length (firstn n body) =? n)%nat",
    ),
    "data-content-ignored": (
        "if list_eqb d expected then Some rest else None",
        "if true then Some rest else None",
    ),
    "amount-cap-ignored": (
        "if (0 <? n) && (n <=? cap) then Some (n, rest) else None",
        "if (0 <? n) then Some (n, rest) else None",
    ),
    "count-opcode-ignored": (
        "if (count =? N.of_nat (16 + args)%nat) && (op1 =? 192) && (op2 =? 31) then Some rest else None",
        "if (count =? N.of_nat (16 + args)%nat) && (op1 =? 192) then Some rest else None",
    ),
    "target-tail-ignored": (
        "if list_eqb d target && negb (list_eqb target (repeat 0 20)) && list_eqb rest tail_bytes",
        "if list_eqb d target && negb (list_eqb target (repeat 0 20))",
    ),
    "constraint-method-overrun": (
        "(1 <=? ml)%nat && (ml <=? MaxMethod)%nat && (ml <=? length rest)%nat",
        "(1 <=? ml)%nat && (ml <=? MaxMethod)%nat",
    ),
    "constraint-data-length-ignored": (
        "if (dl <=? MaxData)%nat && (length d =? dl)%nat",
        "if (dl <=? MaxData)%nat",
    ),
    "constraint-cap-width-ignored": (
        "if (length terms =? 8)%nat then",
        "if true then",
    ),
    "fixed-data-order-swapped": (
        "| Some s1 => match take_data s1 proxy with",
        "| Some s1 => match take_data s1 d with",
    ),
    "fixed-data-argument-count": (
        "match take_count s2 (fixed_args d) with",
        "match take_count s2 2 with",
    ),
}

PROOF = re.compile(r"Proof\.[\s\S]*?(?:Qed|Defined)\.")


def admitted(source):
    """Every proof script replaced by Admitted: the statements still typecheck, no proof is checked."""
    return PROOF.sub("Proof. Admitted.", source)


class BoundCallResearch(unittest.TestCase):
    def test_wire_agreement(self):
        node = os.environ.get("NODE", "node")
        subprocess.run([node, "--test", BOUND_CALL_TESTS], cwd=verify.ROOT.parent, check=True, timeout=120)
        subprocess.run([node, BOUND_CALL_CORPUS, "--check"], cwd=verify.ROOT.parent, check=True, timeout=120)

    def test_model(self):
        source = verify.ROOT / "research" / MODEL
        names = verify.assumptions_to_audit(source.read_text(encoding="utf-8"))
        self.assertEqual(set(names), THEOREMS)
        with tempfile.TemporaryDirectory() as scratch:
            base = Path(scratch)
            shutil.copyfile(source, base / MODEL)
            result = verify.run([os.environ.get("COQC", "coqc"), "-q", MODEL], base, base / "bound-call.log")
            self.assertEqual(result.returncode, 0, result.stdout[-1500:])
            self.assertNotIn("Axioms:", result.stdout)
            self.assertEqual(result.stdout.splitlines().count("Closed under the global context"), len(names))
            kernel = verify.run([os.environ.get("COQCHK", "coqchk"), "-silent", Path(MODEL).stem],
                                base, base / "kernel.log")
            self.assertEqual(kernel.returncode, 0, kernel.stdout[-1500:])

    def test_mutations(self):
        source = verify.ROOT / "research" / MODEL
        code = source.read_text(encoding="utf-8")
        self.assertEqual(len(PROOF.findall(code)), len(THEOREMS))
        with tempfile.TemporaryDirectory() as scratch:
            base = Path(scratch)
            for label, (old, new) in MUTATIONS.items():
                with self.subTest(mutation=label):
                    mutant = verify.replace_once(code, old, new)
                    directory = base / label
                    directory.mkdir()
                    (directory / "Admitted.v").write_text(admitted(mutant), encoding="utf-8")
                    shape = verify.run([os.environ.get("COQC", "coqc"), "-q", "Admitted.v"],
                                       directory, directory / "admitted.log")
                    self.assertEqual(shape.returncode, 0,
                                     f"Mutation is not a well-formed model change: {label}\n{shape.stdout[-1500:]}")
                    (directory / MODEL).write_text(mutant, encoding="utf-8")
                    result = verify.run([os.environ.get("COQC", "coqc"), "-q", MODEL],
                                        directory, directory / "proof.log")
                    self.assertNotEqual(result.returncode, 0, f"Mutation was not rejected: {label}")
                    self.assertIn("Error:", result.stdout)
                    self.assertNotIn("Syntax error", result.stdout)


if __name__ == "__main__":
    unittest.main()
