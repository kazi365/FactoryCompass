"""Generate a self-contained visual comparison from two sets of decoded DSP pages."""
import argparse
import base64
import csv
import gzip
import json
from pathlib import Path

from PortAudit import pages, measure


def read_mode(folder, mode):
    with (folder / (mode + ".csv")).open(encoding="utf-8-sig", newline="") as f:
        rows = {r["case"]: r for r in csv.DictReader(f)}
    groups = {key: [None] * int(row["pages"]) for key, row in rows.items()}
    for name, nodes in pages(folder / (mode + "-pages")):
        key, pos = name.rsplit("-", 1)
        summary = measure(nodes)
        parts, recipes = [], []
        for r in nodes:
            item, recipe = int(r["id"]), int(r["recipe"])
            kind = r["kind"]
            if recipe > 0 or item == 2314:
                kind = "machine"
                recipes.append(recipe or -item)
            parts.append([kind, item, r["label"] if kind == "machine" else "",
                          *[float(r[t]) for t in ("x", "y", "z", "x2", "y2", "z2")],
                          int(r["input"]), int(r["output"]), int(r["marker"]), float(r["yaw"])])
        summary.update(items=parts, recipes=sorted(recipes))
        groups[key][int(pos)-1] = summary
    for k, group in groups.items():
        if not all(group) or sum(p["area"] for p in group) != int(rows[k]["area"]):
            raise ValueError("Missing page or incorrect envelope " + k)
    return rows, groups


def pack(data):
    raw = json.dumps(data, ensure_ascii=False, separators=(",", ":")).encode()
    return base64.b64encode(gzip.compress(raw, compresslevel=3, mtime=0)).decode()


def totals(row, group):
    return dict(pages=len(group), MW=float(row["MW"]), raw=float(row["raw"]),
                towers=int(row["towers"]), area=int(row["area"]), spray=int(row["coaters"]),
                eq=sum(p["equator"] for p in group), buried=sum(p["buried"] for p in group))


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("before", type=Path)
    ap.add_argument("after", type=Path)
    ap.add_argument("out", type=Path)
    ap.add_argument("--label", default="3e2b28f")
    ap.add_argument("--modes", nargs="+", default="Balanced Compact Economy Resources Manual".split())
    args = ap.parse_args()
    data = {}
    for mode in args.modes:
        left, before = read_mode(args.before, mode)
        right, after = read_mode(args.after, mode)
        if set(left) != set(right):
            raise ValueError("Different case sets in " + mode)
        result = {}
        for k in left:
            a, b = before[k], after[k]
            # Compare page membership, including multiplicity, before publishing
            # any per-page percentage. Keep the whole group visible on both sides.
            changed = [p["recipes"] for p in a] != [p["recipes"] for p in b]
            result[k] = dict(name=right[k]["name"], rate=float(right[k]["goal"]),
                             a=totals(left[k], a), b=totals(right[k], b),
                             regroup=changed and max(len(a), len(b)) > 1, changed=changed,
                             drawings=[pack([a[i] if i < len(a) else None, b[i] if i < len(b) else None])
                                       for i in range(max(len(a), len(b)))])
        data[mode] = result
        print(mode, len(result), "cases", sum(len(v["drawings"]) for v in result.values()), "comparisons")
    template = Path(__file__).with_suffix(".html").read_text(encoding="utf-8")
    content = json.dumps([args.label, data], ensure_ascii=False, separators=(",", ":")).replace("<", r"\u003c")
    args.out.parent.mkdir(exist_ok=True, parents=True)
    args.out.write_text(template.replace("/*COMPARISON*/null", content), encoding="utf-8")


if __name__ == "__main__":
    main()
