"""Compare two complete sets of Benchmark.ps1 -SupplyCsv results, one CSV pair per mode."""
import argparse
import csv
import math
from pathlib import Path

from CompareBenchmark import check_pair, read_run, save


MODES = ("Balanced", "Compact", "Economy", "Resources", "Manual")
COSTS = ("area", "parts", "pages", "belts", "MW", "raw")
NAMES = {"area": "面积", "parts": "件数", "pages": "页数", "belts": "传送带",
         "MW": "设备功耗", "raw": "原料折价", "met": "满供", "strict": "严格供料"}


def load(folder, mode):
    path = folder / (mode + ".csv")
    main = read_run(path)
    feed = folder / (mode + "-feed.csv")
    with feed.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    supply = {}
    for r in rows:
        key = r["case"]
        if key in supply:
            raise ValueError(f"{feed} 场景 {key} 重复")
        supply[key] = r
    if main.keys() != supply.keys():
        raise ValueError(f"{feed} 与主表的场景不一致，差异为 {sorted(main.keys() ^ supply.keys())}")
    for key, r in main.items():
        f = supply[key]
        if r["preset"] != ("Balanced" if mode == "Manual" else mode) or f["mode"] != mode:
            raise ValueError(f"{path} {key} 模式不匹配")
        for k in ("id", "goal", "pages", "area", "parts"):
            if f[k] != r[k]:
                raise ValueError(f"{feed} {key} 的 {k} 与主表不符")
        if f["strict"] not in ("0", "1") or f["seconds"] != "21600":
            raise ValueError(f"{feed} {key} 未完成六小时供料审计，{f['issue']}")
        for k in COSTS:
            r[k] = float(r[k]) if k in ("MW", "raw") else int(r[k])
            if not math.isfinite(r[k]) or r[k] < 0:
                raise ValueError(f"{path} {key} 的 {k} 无效")
        if not math.isfinite(float(f["exact"])):
            raise ValueError(f"{feed} {key} 的实测速率无效")
        for k in ("strict", "exact", "issue", "budget", "kind"):
            r[k] = f[k]
    return main


def compare(old, new):
    rows = []
    for mode in MODES:
        a, b = load(old, mode), load(new, mode)
        check_pair(a, b)
        for key, x in a.items():
            y = b[key]
            row = dict(mode=mode, case=key, name=x["name"], goal=x["goal"])
            for k in COSTS + ("ok", "met", "strict", "kind", "rate", "exact", "budget", "issue", "reason"):
                row["old_" + k], row["new_" + k] = x[k], y[k]
            for k in COSTS:
                delta = y[k] - x[k]
                row["delta_" + k] = 0 if abs(delta) <= 1e-9 else round(delta, 10)
            row["lost"] = " ".join(k for k in ("met", "strict") if x[k] > y[k])
            row["increased"] = " ".join(k for k in COSTS if row["delta_" + k] > 0)
            row["error"] = " ".join(tag for tag, r in (("old", x), ("new", y))
                                    if r["ok"] != "1" or r["issue"] not in ("", "short"))
            rows.append(row)
    return rows


def summary(label, group):
    def counts(k):
        diffs = [r["delta_" + k] for r in group]
        return f"{sum(v < 0 for v in diffs)} / {sum(v > 0 for v in diffs)}"

    def totals(k):
        old, new = (sum(int(r[p + k]) for r in group) for p in ("old_", "new_"))
        return f"{old:,} → {new:,}"

    def delta(k):
        return f"{sum(r['delta_' + k] for r in group):+,.3f}"

    return (f"| {label} | {len(group)} | {totals('met')} | {totals('strict')} | {totals('pages')} | "
            f"{totals('area')} | {counts('area')} | {totals('parts')} | {counts('parts')} | "
            f"{delta('MW')} | {delta('raw')} |")


def report(rows):
    header = ["| 分组 | 项数 | 满供 | 严格供料 | 总页数 | 总面积 | 面积减 / 增 | 总件数 | 件数减 / 增 | Δ MW | Δ 原料折价 |",
              "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |"]
    lines = ["# 产线紧排对比", "", "箭头从旧版指向新版。严格供料采用标称用料六小时结果。减 / 增表示场景数，差值为新版减旧版。",
             "", "## 按模式", ""] + header
    for mode in MODES:
        lines.append(summary(mode, [r for r in rows if r["mode"] == mode]))
    lines.append(summary("合计", rows))
    lines.extend(["", "## 按旧版页数", ""] + header)
    lines.append(summary("多页合计", [r for r in rows if r["old_pages"] > 1]))
    for pages in sorted({r["old_pages"] for r in rows}):
        lines.append(summary(f"{pages} 页", [r for r in rows if r["old_pages"] == pages]))
    lines.extend(["", "## 逐项退化", ""])
    for field, label in (("error", "生成或供料审计失败"), ("met", "满供退化"), ("strict", "严格供料退化")):
        cases = [f"{r['mode']}/{r['case']}（{r['name']}）" for r in rows
                 if (r["error"] if field == "error" else field in r["lost"])]
        lines.append(f"- {label} {len(cases)} 项" + ("，" + "、".join(cases) if cases else ""))
    for k in COSTS:
        larger = sorted((r for r in rows if r["delta_" + k] > 0),
                        key=lambda r: -r["delta_" + k])
        examples = "、".join(f"{r['mode']}/{r['case']}（+{r['delta_' + k]}）" for r in larger[:5])
        lines.append(f"- {NAMES[k]}增加 {len(larger)} 项" + ("，增幅靠前的有 " + examples if examples else ""))
    lines.extend(["", "逐项明细见 [comparison.csv](comparison.csv)，lost 列标出掉项，increased 列标出成本增加项。"])
    return "\n".join(lines) + "\n"


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("old", type=Path)
    ap.add_argument("new", type=Path)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--check-costs", action="store_true", help="成本逐项增加也返回非零")
    args = ap.parse_args()
    try:
        rows = compare(args.old, args.new)
        args.out.mkdir(parents=True, exist_ok=True)
        save(args.out / "comparison.csv", rows)
        (args.out / "summary.md").write_text(report(rows), encoding="utf-8")
    except (OSError, csv.Error, KeyError, TypeError, ValueError) as exc:
        ap.error(str(exc))
    print(summary("合计", rows))
    failures = [r for r in rows if r["lost"] or r["error"] or (args.check_costs and r["increased"])]
    if failures:
        raise SystemExit(f"{len(failures)} 项退化或审计失败，详见 {args.out / 'summary.md'}")


if __name__ == "__main__":
    main()
