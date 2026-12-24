"""Fit a nonnegative additive spray cost prior from d5940a3 offline exports.

Generate the per-recipe rows with Benchmark.ps1 -AutoSpray -SpraySamples rows.csv
on the same source and vanilla.tsv as before. Run
python test/tools/SprayFit.py --extract before rows.csv --data test/tools/spray-d5940a3.csv
then python test/tools/SprayFit.py to reproduce the coefficients without game files.

The target is the excess bill over Manual at matched machine count. This
removes the first-order yield effect. Routes, tiers, packing and tower usage
can still differ, so these predictions may rank probes but never grant a win.
"""
import argparse
import csv
import math
from collections import defaultdict
from pathlib import Path

FEATURES = ("inputRows", "coatedMachines", "coatedRows")
DEFAULT = Path(__file__).with_name("spray-d5940a3.csv")


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as fp:
        return list(csv.DictReader(fp))


def extract(root, features, dest):
    cases = defaultdict(list)
    for item in read(features):
        cases[item["case"]].append(item)
    runs, counts = {}, {}
    for name in ("Balanced", "Manual"):
        runs[name] = {r["case"]: r for r in read(root / (name + ".csv"))}
        counts[name] = defaultdict(int)
        for p in read(root / (name + "-stats.csv")):
            counts[name][p["page"].rsplit("-", 1)[0]] += int(p["machines"])
    if cases.keys() != {k for k, r in runs["Balanced"].items() if int(r["coaters"]) > 0}:
        raise ValueError("Feature rows must cover exactly the coated Balanced cases")
    rows = []
    for key, group in sorted(cases.items()):
        b, m = (run[key] for run in runs.values())
        machines, bare = (run[key] for run in counts.values())
        if (b["id"], b["goal"]) != (m["id"], m["goal"]) or m["coaters"] != "0" or min(bare, machines) <= 0:
            raise ValueError("Unmatched Manual reference " + key)
        if sum(int(n["units"]) for n in group) != machines:
            raise ValueError("Feature bill differs from decoded pages " + key)
        sprayed = [n for n in group if n["applies"] == "1"]
        rows.append(dict(case=key, machines=machines, manualMachines=bare,
                         area=b["area"], manualArea=m["area"], parts=b["parts"], manualParts=m["parts"],
                         inputRows=sum(int(n["inputs"]) * int(n["rows"]) for n in sprayed),
                         coatedMachines=sum(int(n["units"]) for n in sprayed),
                         coatedRows=sum(int(n["rows"]) for n in sprayed)))
    with dest.open("w", encoding="utf-8", newline="") as fp:
        writer = csv.DictWriter(fp, fieldnames=rows[0], lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def fit(data, field):
    # Unit-length columns and a small ridge term keep the correlated row
    # and input counts from producing large opposite coefficients.
    target = [int(r[field]) - int(r["manual" + field.title()]) * int(r["machines"]) /
              int(r["manualMachines"]) for r in data]
    cols = [[int(r[k]) for r in data] for k in FEATURES]
    norms = [math.sqrt(sum(t*t for t in x)) for x in cols]
    scaled = [[t/n for t in x] for x, n in zip(cols, norms)]
    beta = [0.] * len(scaled)
    residual = target.copy()
    for _ in range(1000):
        largest = 0.
        for i, x in enumerate(scaled):
            old = beta[i]
            beta[i] = max(0., (old + sum(t*y for t, y in zip(x, residual))) / 1.15)
            diff = beta[i] - old
            residual = [y - diff*t for t, y in zip(x, residual)]
            largest = max(largest, abs(diff))
        if largest < 1e-8:
            break
    return [round(t/n, 3) for t, n in zip(beta, norms)]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--extract", nargs=2, type=Path, metavar=("BEFORE", "ROWS"))
    parser.add_argument("--data", type=Path, default=DEFAULT)
    args = parser.parse_args()
    if args.extract:
        extract(*args.extract, args.data)
    data = read(args.data)
    print(len(data), "pairs", *FEATURES)
    for label in ("area", "parts"):
        print(label, *fit(data, label))
