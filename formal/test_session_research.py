"""Experimental account dependencies and costs. Excluded from v1 proof counts."""

from pathlib import Path
import os
import shutil
import subprocess
import tempfile
import unittest

if __package__:
    from . import verify
else:
    import verify


class SessionResearch(unittest.TestCase):
    def test_costs(self):
        subprocess.run([os.environ.get("NODE", "node"), "--test", "formal/session-economics.test.mjs",
                        "formal/session-markers.test.mjs", "formal/account-revisions.test.mjs"],
                       cwd=verify.ROOT.parent, check=True, timeout=60)

    def test_account_revisions(self):
        source = verify.ROOT / "research" / "AccountRevisions.v"
        names = verify.assumptions_to_audit(source.read_text(encoding="utf-8"))
        self.assertEqual(set(names), {"authority_match", "delegation_match", "recovery_match",
                                      "guardian_update_match", "independent_histories"})
        self.check_proofs(source, names)

    def test_counter_observations(self):
        source = verify.ROOT / "research" / "SessionSnapshot.v"
        names = verify.assumptions_to_audit(source.read_text(encoding="utf-8"))
        self.assertEqual(set(names), {"sum_fits", "sum_needs_more_than_eight_bytes", "sum_roundtrip",
                                      "ordered_sum_matches", "active_equivalence", "grant_equivalence",
                                      "shared_storage_cutoff", "release_cutoff", "height_cannot_encode_deadline",
                                      "lease_ninety", "lease_ninety_five", "lease_layout_difference",
                                      "same_generation_needs_evidence", "older_marker_is_irrelevant",
                                      "parent_excludes_all_children", "clock_never_reopens",
                                      "remaining_marker_cutoff", "full_batch_rate_cutoff",
                                      "packed_retention", "packed_reuse_cutoff", "head_reset_exact"})
        self.check_proofs(source, names, verify.ROOT / verify.MODEL, verify.ROOT / verify.SESSION)

    def check_proofs(self, source, names, *dependencies):
        with tempfile.TemporaryDirectory() as scratch:
            base = Path(scratch)
            for path in (*dependencies, source):
                shutil.copyfile(path, base / path.name)
                result = verify.run([os.environ.get("COQC", "coqc"), "-q", path.name], base, base / (path.stem + ".log"))
                self.assertEqual(result.returncode, 0, result.stdout[-1500:])
            self.assertEqual(result.stdout.splitlines().count("Closed under the global context"), len(names))
            result = verify.run([os.environ.get("COQCHK", "coqchk"), "-silent", source.stem], base, base / "kernel.log")
            self.assertEqual(result.returncode, 0, result.stdout[-1500:])
