"""Executable examples and independent finite checks for the research model."""

import unittest
from itertools import combinations, combinations_with_replacement, product
from math import comb

from algorithm_lifecycle import (
    Descriptor, Family, Group, Minimums, Status, classify, minimums, registry_at,
)


class VisibilityTests(unittest.TestCase):
    def test_historical_views_are_independent_of_later_additions(self):
        baseline = (Descriptor(4, 0, 0), Descriptor(5, 0))
        extra = Descriptor(0x80, 10, 20, 30, 40)
        upgraded = (extra, *baseline)
        for height in reversed(range(10)):
            self.assertEqual(registry_at(upgraded, height), registry_at(baseline, height))
            self.assertIsNone(extra.at(height))
        for height, status in (
            (10, 0), (11, 0), (19, 0), (20, 1), (21, 1),
            (29, 1), (30, 2), (31, 2), (39, 2), (40, 0), (41, 0),
        ):
            self.assertEqual(extra.at(height), status)
            self.assertEqual(registry_at(upgraded, height), ((4, 1), (5, 0), (128, status)))
        self.assertEqual(extra.at(20), Status.ACTIVE)

    def test_new_schedule_leaves_earlier_heights_unchanged(self):
        timeline = (
            Descriptor(255, 2), Descriptor(255, 2, 7),
            Descriptor(255, 2, 7, 12), Descriptor(255, 2, 7, 12, 20),
        )
        for before, after, cutoff in zip(timeline, timeline[1:], (7, 12, 20)):
            for height in range(cutoff):
                self.assertEqual(before.at(height), after.at(height))
            self.assertNotEqual(before.at(cutoff), after.at(cutoff))
        self.assertEqual(Descriptor(1, 3, 3).at(3), Status.ACTIVE)
        self.assertEqual(Descriptor(1, 3, 3).at(2**32 - 1), Status.ACTIVE)

    def test_invalid_descriptors_and_heights(self):
        for args in (
            (0, 0), (256, 0), (True, 0), (5, 0, 2), (4, -1), (4, False),
            (4, 0, 2**32), (4, 3, 2), (4, 3, None, 4),
            (4, 3, 5, 5), (4, 3, 5, None, 8), (4, 3, 5, 7, 7),
        ):
            with self.subTest(args=args), self.assertRaises(ValueError):
                Descriptor(*args)
        with self.assertRaises(ValueError):
            registry_at((Descriptor(1, 0), Descriptor(1, 1)), 0)
        with self.assertRaises(ValueError):
            registry_at((), -1)
        with self.assertRaises(ValueError):
            Descriptor(1, 0).at(4.5)


class QuorumTests(unittest.TestCase):
    def test_classification_keeps_unknown_and_retiring_separate_from_classic(self):
        for family, status in product(Family, (None, *Status)):
            if status in (None, Status.INACTIVE):
                expected = Group.UNAVAILABLE
            elif status is Status.RETIRING or family is Family.UNKNOWN:
                expected = Group.OTHER
            else:
                expected = Group.PQ if family is Family.PQ else Group.CLASSIC
            self.assertEqual(classify(status, family), expected)
        with self.assertRaises(ValueError):
            classify(3, Family.PQ)
        with self.assertRaises(ValueError):
            classify(Status.ACTIVE, "guess")

    def test_same_roster_through_retirement(self):
        scheme = Descriptor(7, 0, 5, 10, 20)
        for height, expected in (
            (4, None), (5, Minimums(1, 1, 0)), (10, Minimums(0, 1, 1)), (20, None),
        ):
            member = classify(scheme.at(height), Family.PQ)
            self.assertEqual(minimums(2, (member, Group.CLASSIC)), expected)
        self.assertEqual(minimums(2, (Group.PQ, Group.PQ, Group.CLASSIC)), Minimums(1, 0, 0))

    def test_invalid_quorum(self):
        for m, roster in ((0, ()), (True, (Group.PQ,)), (2, (Group.PQ,)),
                          (1, (Group.PQ,) * 11), (1, ("unknown",))):
            with self.assertRaises(ValueError):
                minimums(m, roster)

    def test_all_roster_compositions_and_signing_subsets(self):
        # Enumerate positions, including indistinguishable members as distinct signers.
        groups = (Group.PQ, Group.CLASSIC, Group.OTHER)
        cases = subsets = 0
        for size in range(1, 11):
            for roster in combinations_with_replacement(Group, size):
                for m in range(1, size + 1):
                    cases += 1
                    feasible = []
                    for selected in combinations(roster, m):
                        subsets += 1
                        if Group.UNAVAILABLE not in selected:
                            feasible.append(tuple(selected.count(g) for g in groups))
                    expected = Minimums(*map(min, zip(*feasible))) if feasible else None
                    self.assertEqual(minimums(m, roster), expected, (m, roster))
        self.assertEqual(cases, sum(n * comb(n + 3, 3) for n in range(1, 11)))
        self.assertEqual(subsets, sum((2**n - 1) * comb(n + 3, 3) for n in range(1, 11)))


if __name__ == "__main__":
    unittest.main()
