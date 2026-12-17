"""Synthetic checks for the preset audit's comparison and aggregation rules."""
import sys
import unittest
from unittest.mock import patch
from decimal import Decimal
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from PresetAudit import dominates, installed_tiers, main, same_inlets, spray_table


class PresetAuditTests(unittest.TestCase):
    def setUp(self):
        self.base = dict(area=60, parts=35, MW=Decimal("1.1"), raw=Decimal("12"),
                         pages=2, towers=2, machines=5, name="sample", coaters=3)

    def test_one_strict_cost_and_both_limits(self):
        for change in ({}, {"towers": 1}, {"pages": 1}, {"parts": 34, "pages": 3},
                       {"area": 59, "towers": 3}, {"area": 59, "raw": Decimal("12.00000001")}):
            self.assertFalse(dominates(dict(self.base, **change), self.base), change)
        for field in ("area", "parts", "MW", "raw"):
            self.assertTrue(dominates(dict(self.base, **{field: self.base[field] - 1}), self.base))

    def test_inlets_by_id_with_layout_tolerance(self):
        a = {"inputs": "1=3 2=7"}
        self.assertTrue(same_inlets(a, {"inputs": "2=7.00000001 1=3.0"}))
        for text in ("2=7 1=3.0001", "3=7 1=3", "1=3", "1=3 2=7 3=0"):
            self.assertFalse(same_inlets(a, {"inputs": text}))

    def test_area_and_machine_count_are_independent(self):
        manual = dict(self.base, coaters=0, area=48, machines=4)
        runs = {"Balanced": {"x": self.base, "y": manual}, "Manual": {"x": manual, "y": manual}}
        row, = spray_table(runs)
        self.assertEqual((row["areaDelta"], row["machinesDelta"]), (12, 1))
        self.assertEqual(row["perMachine"], row["manualPerMachine"])

    def test_installed_transport_includes_every_tier(self):
        self.assertEqual(installed_tiers({2003, 2001}, 2000, 3), "1+3")
        self.assertEqual(installed_tiers({2014}, 2010, 4), "4")
        self.assertEqual(installed_tiers(set(), 2010, 4), "0")
        with self.assertRaises(ValueError):
            installed_tiers({2011}, 2000, 3)

    @patch("builtins.print")
    @patch("PresetAudit.audit")
    def test_dominance_exit_includes_non_auto_pairs(self, audit, _print):
        audit.return_value = {"dominance": {"pairs": 1, "bothAuto": 0}}
        self.assertEqual(main(["run"]), 0)
        self.assertEqual(main(["run", "--check-dominance"]), 1)
        audit.return_value = {"dominance": {"pairs": 0, "bothAuto": 0}}
        self.assertEqual(main(["run", "--check-dominance"]), 0)


if __name__ == "__main__":
    unittest.main()
