"""The regression gate compares IDs, including stress cases and intermediate runs."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from CompareBenchmark import check_pair, regressions, cost_regressions


def result(met, ok=True):
    return {"ok": str(int(ok)), "met": str(int(met))}


class BenchmarkGuard(unittest.TestCase):
    def test_equal_total_does_not_cancel_a_loss(self):
        old = {"base-1610": result(True), "base-2014": result(False)}
        new = {"base-1610": result(False), "base-2014": result(True)}
        self.assertEqual(list(regressions([old, new])), [("base-1610", "met")])
        self.assertEqual(list(regressions([old, new, dict.fromkeys(old, result(True))])), [])
        self.assertEqual(list(regressions([old, new, old])), [("base-2014", "met")])

    def test_failed_layout_even_if_previously_below_target(self):
        self.assertEqual(list(regressions([{"latitude": result(False)},
                                           {"latitude": result(False, False)}])), [("latitude", "ok")])

    def test_cost_cannot_shift_to_another_case(self):
        r = dict(result(True), area=100, parts=25, MW=2, raw=20, pages=1, belts=15, towers=0, largest=25)
        old = {"A": r, "B": r}
        new = {"A": dict(r, area=98, raw=22), "B": dict(r, area=102, raw=18)}
        self.assertEqual(list(cost_regressions(old, new)), [("A", "raw"), ("B", "area")])
        with self.assertRaisesRegex(ValueError, "Invalid A MW"):
            list(cost_regressions(old, dict(new, A=dict(r, MW="nan"))))

    def test_preference_and_site_must_match(self):
        old = {"id": "2311", "goal": "6", "limit": "0", "height": "100"}
        new = dict(old, width="0", noStations="0", preference="Standard")
        check_pair({"case": old}, {"case": new})
        for field, value in [("preference", "Rare"), ("width", "80"), ("noStations", "1")]:
            with self.assertRaisesRegex(ValueError, field):
                check_pair({"case": new}, {"case": dict(new, **{field: value})})


if __name__ == "__main__":
    unittest.main()
