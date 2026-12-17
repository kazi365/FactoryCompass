"""Acceptance checks for the five complete 168-case exports and the eight layout checks."""
import argparse
import csv
import math
import statistics
from pathlib import Path

import PackedStats
import PortAudit


MODES = ("Balanced", "Compact", "Economy", "Resources", "Manual")


def rows(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def by_case(path, count=168):
    records = rows(path)
    indexed = {r["case"]: r for r in records}
    if len(indexed) != count or len(records) != count:
        raise ValueError(f"{path}: expected {count} unique cases")
    return indexed


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("previous", type=Path, help="3e2b28f exports")
    ap.add_argument("current", type=Path)
    ap.add_argument("layout", type=Path, help="LayoutChecks CSV")
    ap.add_argument("--original", type=Path, help="0.3.4 release exports")
    args = ap.parse_args()
    problems = []

    def require(ok, what):
        if not ok:
            problems.append(what)

    for key, item in by_case(args.layout, 8).items():
        require((item["ok"], item["met"], item["pages"], item["towers"]) == ("1", "1", "1", "0"), key)
    # Regenerate the port audit from decoded buildings, not a saved success log.
    PortAudit.audit(args.current, MODES)
    page_data = rows(args.current / "pages-audit.csv")
    passed = 0
    for m in MODES:
        current = by_case(args.current / (m + ".csv"))
        previous = by_case(args.previous / (m + ".csv"))
        feed = by_case(args.current / (m + "-feed.csv"))
        old_feed = by_case(args.previous / (m + "-feed.csv"))
        original = by_case(args.original / (m + ".csv")) if args.original else previous
        if not current.keys() == previous.keys() == feed.keys() == old_feed.keys() == original.keys():
            raise ValueError("Different case sets in " + m)
        for k, item in current.items():
            tag = m + "/" + k
            sample = feed[k]
            for old in (previous[k], original[k]):
                require(item["id"] == old["id"] and item["goal"] == old["goal"], tag + " product or rate")
                require(old["pages"] != "1" or item["pages"] == "1", tag + " single split")
            require(item["met"] == item["ok"] == "1", tag + " full feed")
            require(item["fatalBlocked"] == item["steadySideBlocked"] == "0", tag + " full blockage")
            require(sample["seconds"] == "21600" and sample["area"] == item["area"] and
                    sample["parts"] == item["parts"], tag + " supply audit mismatch")
            require(int(sample["strict"]) >= int(old_feed[k]["strict"]), tag + " lost finite supply")
            require(all(int(sample[t]) <= int(old_feed[k][t]) for t in ("blocked", "side")), tag + " blockage")
            if m == "Balanced" and args.original:
                for field in ("MW", "raw"):
                    require(float(item[field]) <= float(original[k][field])+1e-6, tag + " increased " + field)
                require(original[k]["coaters"] == "0" or int(item["coaters"]) > 0, tag + " coating dropped")
        require(current["base-5111"]["pages"] == "1", m + " corvette")
        matched = sum(int(q["strict"]) for q in feed.values())
        passed += matched
        times = sorted(float(q["ms"]) for q in current.values())
        print(m, "full", sum(int(q["met"]) for q in current.values()), "finite", matched, "median / p90 / max ms",
              statistics.median(times), times[math.ceil(.9*len(times))-1], times[-1])
        if m == "Balanced":
            p = {q["page"]: q for q in page_data if q["mode"] == m}
            missile, alloy = p["base-3005-1"], p["base-1107-1"]
            require(int(missile["area"]) <= 290 and int(missile["belts"]) <= 80 and
                    int(missile["raised"]) <= 6 and int(missile["direct"]) > 0, "missile turret")
            require(int(alloy["belts"]) <= 896 and int(alloy["raised"]) <= 103, "titanium alloy")
            bank = [q for q in PackedStats.read_pages(args.current / (m + "-pages/nodes.csv")) if q.towers]
            area = sum(q.area for q in bank)
            outside = 100 * (1 - sum(q.block_area() for q in bank) / area)
            restricted = sum(int(q["equator"]) for q in p.values())
            print("Balanced tower pages", len(bank), "equatorial", restricted, "outside %", round(outside, 4))
            require(outside <= 55 and restricted/len(bank) <= .04, "tower envelope / spacing")
    require(passed >= 829, "finite supply count")
    if problems:
        raise SystemExit("\n".join(problems))
    print("PASS LayoutChecks 8/8, 840/840 full,", passed, "/840 finite, no lost passes or single-page regressions")


if __name__ == "__main__":
    main()
