"""Check measured process changes independently of geometry-only cost gates."""
import argparse
import csv
from decimal import Decimal
from pathlib import Path

from CompareBenchmark import check_pair, read_run

WEIGHTS = {
    "Balanced": (30, 25, 20, 25), "Compact": (45, 35, 10, 10),
    "Economy": (15, 15, 55, 15), "Resources": (10, 10, 15, 65),
    "Manual": (30, 25, 20, 25),
}
COSTS = ("area", "parts", "MW", "raw")
FIELDS = COSTS + ("pages", "towers", "largest", "belts", "coaters")


def score(old, new, weights):
    total = Decimal(0)
    for field, weight in zip(COSTS, weights):
        a, b = Decimal(old[field]), Decimal(new[field])
        if not a.is_finite() or not b.is_finite() or min(a, b) < 0:
            raise ValueError("Invalid cost " + field)
        total += weight * (b / a if a else 1 + b)
    return total / sum(weights)


def compare(root, current, dest):
    changes, errors = [], []
    for mode in (*WEIGHTS, "Construction"):
        before, after = [read_run(p / (mode + ".csv")) for p in (root, current)]
        check_pair(before, after)
        with (current / (mode + "-feed.csv")).open(encoding="utf-8-sig", newline="") as fp:
            rows = list(csv.DictReader(fp))
        feed = {r["case"]: r for r in rows}
        if feed.keys() != after.keys() or len(rows) != len(feed):
            raise ValueError("Unmatched finite supply checks " + mode)
        values = []
        for key, old in before.items():
            new, trial = after[key], feed[key]
            if old["preset"] != new["preset"] or new["met"] != "1" or trial["strict"] != "1" or \
                    trial["seconds"] != "21600" or any(trial[f] != new[f] for f in ("area", "parts", "pages")):
                errors.append((mode, key, "run or feed mismatch"))
            diff = {f: Decimal(new[f]) - Decimal(old[f]) for f in FIELDS}
            # Construction has a separate cost model. Stage 2a does not
            # change this view, so require its physical bill to be identical.
            if mode == "Construction":
                if any(diff.values()) or old["inputs"] != new["inputs"]:
                    errors.append((mode, key, "construction changed"))
                continue
            value = score(old, new, WEIGHTS[mode])
            values.append(value)
            if value > 1 or mode in ("Balanced", "Resources") and diff["raw"] > 0 or \
                    mode == "Balanced" and (diff["MW"] > 0 or old["coaters"] != "0" and new["coaters"] == "0"):
                errors.append((mode, key, str(value)))
            if any(diff.values()) or old["inputs"] != new["inputs"]:
                record = dict(mode=mode, case=key, name=new["name"], score=value)
                for f in FIELDS:
                    record.update({f + "Before": old[f], f + "After": new[f], f + "Delta": diff[f]})
                changes.append(record)
        print(mode, "cases", len(after), "changed", sum(c["mode"] == mode for c in changes),
              "max score", str(max(values)) if values else "independent")
    header = ["mode", "case", "name", "score"] + [f+s for f in FIELDS for s in ("Before", "After", "Delta")]
    with dest.open("w", encoding="utf-8-sig", newline="") as fp:
        writer = csv.DictWriter(fp, fieldnames=header)
        writer.writeheader()
        writer.writerows(changes)
    if errors:
        raise SystemExit("Failed cases: " + str(errors))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("previous", type=Path)
    parser.add_argument("current", type=Path)
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    compare(args.previous, args.current, args.out or args.current / "process-changes.csv")
