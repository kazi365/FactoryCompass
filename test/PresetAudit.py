"""Audit six complete Benchmark exports without mixing the six preset semantics.

For each MODE supply MODE.csv, MODE-stats.csv (LayoutStats) and
MODE-pages/nodes.csv (TopologyChecks -ReadPages). Run, for example:
    python -B test/PresetAudit.py path/to/run --out path/to/report --check-dominance

The dominance table contains all ordered pairs. Counts use distinct losing
(mode, case) keys. Neither inlet equality nor equipment equality is assumed
by this diagnostic. They are reported separately from the cost comparison.
"""
import argparse
from collections import Counter
import csv
from decimal import Decimal
import json
import math
from pathlib import Path
import statistics

from CompareBenchmark import check_pair, read_run
from PortAudit import TOWERS, pages


AUTO = ("Balanced", "Compact", "Economy", "Resources")
MODES = AUTO + ("Manual", "Construction")
COST = ("area", "parts", "MW", "raw")
LIMITS = ("pages", "towers")
COMPARE = COST + LIMITS
EXTRA = ("largest", "belts", "raised", "machines", "coaters", "tested", "beltIds", "armIds")


def dominates(candidate, pick):
    """One of the four costs must decrease. Fewer pages/towers alone is insufficient."""
    return (all(candidate[k] <= pick[k] for k in COMPARE)
            and any(candidate[k] < pick[k] for k in COST))


def net_inlets(s):
    result = {}
    for token in s.split():
        key, value = token.split("=")
        if key in result or not math.isfinite(float(value)):
            raise ValueError("Invalid net inlets: " + s)
        result[key] = float(value)
    return result


def same_inlets(a, b):
    x, y = net_inlets(a["inputs"]), net_inlets(b["inputs"])
    return x.keys() == y.keys() and all(abs(x[k] - y[k]) <= 1e-7 for k in x)


def write_csv(path, fields, data):
    with path.open("w", encoding="utf-8-sig", newline="") as f:
        w = csv.DictWriter(f, fieldnames=fields)
        w.writeheader()
        w.writerows(data)


def installed_tiers(ids, base, levels):
    if any(item <= base or item > base + levels for item in ids):
        raise ValueError(f"Unexpected transport IDs {ids}")
    return "+".join(str(item - base) for item in sorted(ids)) or "0"


def scan(root, mode, rows):
    """Count real towers and machine instances. Stacked labs count by floor."""
    with (root / (mode + "-stats.csv")).open(encoding="utf-8-sig", newline="") as stream:
        stats = list(csv.DictReader(stream))
    by_page = {p["page"]: p for p in stats}
    expected = {f"{key}-{i}" for key, r in rows.items() for i in range(1, int(r["pages"]) + 1)}
    if len(stats) != len(expected) or expected != by_page.keys():
        raise ValueError(f"{mode}: incomplete or duplicated LayoutStats pages")
    for key, r in rows.items():
        expected_preset = "Balanced" if mode == "Manual" else mode
        if r["preset"] != expected_preset:
            raise ValueError(f"{mode}/{key}: expected preset {expected_preset}")
        if r["met"] != "1" or r["ok"] != "1" or int(r["pages"]) <= 0:
            raise ValueError(f"{mode}/{key}: incomplete benchmark")
        for k in COMPARE + ("largest", "belts", "coaters", "tested"):
            n = Decimal(r[k])
            if not n.is_finite() or n < 0:
                raise ValueError(f"{mode}/{key}: invalid {k}")
            r[k] = n if k in ("MW", "raw") else int(r[k])
        r.update(machines=0, raised=0, beltIds=set(), armIds=set(), totals=Counter(), maxParts=0)
    multi = []
    for page, nodes in pages(root / (mode + "-pages")):
        stat = by_page.pop(page, None)
        if stat is None:
            raise ValueError(f"{mode}/{page}: unexpected or duplicate topology page")
        key, number = page.rsplit("-", 1)
        r = rows[key]
        machines = Counter()
        belts = raised = towers = coaters = 0
        for node in nodes:
            item = int(node["id"])
            if node["kind"] == "belt":
                r["beltIds"].add(item)
                belts += 1
                # Match ChainSheets.RaisedBelts, not LayoutStats' >0.1 display threshold.
                raised += float(node["z"]) > 0
            elif node["kind"] == "arm":
                r["armIds"].add(item)
            towers += item in TOWERS
            coaters += item == 2313
            if int(node["recipe"]) > 0 or item == 2314:
                machines[node["label"]] += 1
        count = sum(machines.values())
        area = int(nodes[0]["width"]) * int(nodes[0]["height"])
        if (count, area, len(nodes), belts) != tuple(int(stat[k]) for k in ("machines", "area", "parts", "belts")):
            raise ValueError(f"{mode}/{page}: LayoutStats disagrees with topology")
        r["machines"] += count
        r["raised"] += raised
        r["totals"].update(area=area, parts=len(nodes), towers=towers, belts=belts, coaters=coaters)
        r["maxParts"] = max(r["maxParts"], len(nodes))
        if r["pages"] > 1:
            names = " + ".join(f"{name} × {n}" for name, n in sorted(machines.items()))
            multi.append(dict(mode=mode, case=key, name=r["name"], page=int(number), pages=r["pages"],
                              machines=count, towers=towers, parts=len(nodes), area=area, products=names))
    if by_page:
        raise ValueError(f"{mode}: missing topology pages, e.g. {next(iter(by_page))}")
    for key, r in rows.items():
        if (not r["machines"] or r["maxParts"] != r["largest"]
                or any(r[k] != r["totals"][k] for k in ("area", "parts", "towers", "belts", "coaters"))):
            raise ValueError(f"{mode}/{key}: benchmark totals disagree with pages")
        for part, base, levels in (("belt", 2000, 3), ("arm", 2010, 4)):
            ids, tier = part + "Ids", part + "Tier"
            # Historical exports predate these columns. Validate the full
            # physical mix whenever either new column is present.
            if "beltTier" in r or "armTier" in r:
                if r.get(tier) != installed_tiers(r[ids], base, levels):
                    raise ValueError(f"{mode}/{key}: {tier} disagrees with topology")
            r[ids] = " ".join(map(str, sorted(r[ids])))
    return sorted(multi, key=lambda p: (p["case"], p["page"]))


def dominance_table(runs):
    for mode, rows in runs.items():
        for key, pick in rows.items():
            for other, data in runs.items():
                if mode == other:
                    continue
                candidate = data[key]
                if not dominates(candidate, pick):
                    continue
                record = dict(mode=mode, case=key, name=pick["name"], better=other,
                              bothAuto=int(mode in AUTO and other in AUTO),
                              sameInlets=int(same_inlets(pick, candidate)),
                              dropsSpray=int(pick["coaters"] > 0 and candidate["coaters"] == 0))
                for field in COMPARE + EXTRA:
                    record[field] = pick[field]
                    record["other_" + field] = candidate[field]
                yield record


def spray_table(runs):
    for key, b in runs["Balanced"].items():
        if b["coaters"] <= 0:
            continue
        m = runs["Manual"][key]
        yield dict(case=key, name=b["name"], coaters=b["coaters"], manualCoaters=m["coaters"],
                   area=b["area"], machines=b["machines"], perMachine=b["area"] / b["machines"],
                   manualArea=m["area"], manualMachines=m["machines"], manualPerMachine=m["area"] / m["machines"],
                   areaDelta=b["area"] - m["area"], machinesDelta=b["machines"] - m["machines"],
                   partsDelta=b["parts"] - m["parts"], mwDelta=b["MW"] - m["MW"], rawDelta=b["raw"] - m["raw"])


def audit(root, out):
    runs = {m: read_run(root / (m + ".csv")) for m in MODES}
    for mode in MODES:
        check_pair(runs["Balanced"], runs[mode])
    multi = {m: scan(root, m, runs[m]) for m in MODES}
    pairs = list(dominance_table(runs))
    spray = list(spray_table(runs))
    page_rows = [r for group in multi.values() for r in group]
    fields = ["mode", "case", "name", "better", "bothAuto", "sameInlets", "dropsSpray"]
    fields += [column for k in COMPARE + EXTRA for column in (k, "other_" + k)]
    out.mkdir(parents=True, exist_ok=True)
    write_csv(out / "dominance.csv", fields, pairs)
    write_csv(out / "spray.csv", ("case name coaters manualCoaters area machines perMachine manualArea "
                                  "manualMachines manualPerMachine areaDelta machinesDelta partsDelta mwDelta rawDelta").split(), spray)
    columns = "mode case name page pages machines towers parts area products".split()
    write_csv(out / "multipage.csv", columns, page_rows)
    write_csv(out / "small-pages.csv", columns, (r for r in page_rows if r["machines"] <= 2))
    summary = {}
    summary["dominance"] = dict(pairs=len(pairs), bothAuto=sum(r["bothAuto"] for r in pairs),
                                affected=len({(r["mode"], r["case"]) for r in pairs}))
    for mode, group in multi.items():
        affected = {x["case"] for x in pairs if x["mode"] == mode}
        auto = {x["case"] for x in pairs if x["mode"] == mode and x["bothAuto"]}
        summary[mode] = dict(dominated=len(affected), dominatedAmongAuto=len(auto) if mode in AUTO else None,
                             multiCases=len({r["case"] for r in group}), multiPages=len(group),
                             multiTowers=sum(r["towers"] for r in group), smallPages=sum(r["machines"] <= 2 for r in group))
    summary["spray"] = dict(cases=len(spray), larger=sum(r["areaDelta"] > 0 for r in spray),
                            largerWithFewerMachines=sum(r["areaDelta"] > 0 and r["machinesDelta"] < 0 for r in spray))
    if spray:
        for mode, area, machines in (("Balanced", "area", "machines"), ("Manual", "manualArea", "manualMachines")):
            ratios = [r[area] / r[machines] for r in spray]
            summary["spray"][mode] = dict(
                weighted=sum(r[area] for r in spray) / sum(r[machines] for r in spray),
                mean=statistics.mean(ratios), median=statistics.median(ratios))
    (out / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    return summary


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--out", type=Path)
    parser.add_argument("--check-dominance", action="store_true",
                        help="Fail on any dominated pair across all six modes, after writing the full audit")
    args = parser.parse_args(argv)
    report = audit(args.root, args.out or args.root / "preset-audit")
    for name, value in report.items():
        print(name, value)
    return int(args.check_dominance and report["dominance"]["pairs"] > 0)


if __name__ == "__main__":
    raise SystemExit(main())
