"""The regression gate compares IDs, including stress cases and intermediate runs."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from CompareBenchmark import check_pair, regressions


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

    def test_preference_and_site_must_match(self):
        old = {"id": "2311", "goal": "6", "limit": "0", "height": "100"}
        new = dict(old, width="0", noStations="0", preference="Standard")
        check_pair({"case": old}, {"case": new})
        for field, value in [("preference", "Rare"), ("width", "80"), ("noStations", "1")]:
            with self.assertRaisesRegex(ValueError, field):
                check_pair({"case": new}, {"case": dict(new, **{field: value})})


if __name__ == "__main__":
    unittest.main()
