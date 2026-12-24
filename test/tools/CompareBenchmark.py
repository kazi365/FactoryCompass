"""Compare complete runs of Benchmark.ps1. Uses the Python standard library."""
import argparse
import csv
import math
from collections import Counter
from pathlib import Path

def read_run(path):
    with Path(path).open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    data = {r["case"]: r for r in rows}
    base = [r for r in rows if r["case"].startswith("base-")]
    if (len(data) != len(rows) or len(base) != 151 or len({r["id"] for r in base}) != 151
            or len(rows) != 168 or any(r["case"] != "base-" + r["id"] for r in base)):
        raise ValueError(f"{path}: expected 151 distinct products and 17 stress cases")
    for r in rows:
        if r["ok"] not in {"0", "1"} or r["met"] not in {"0", "1"} or not math.isfinite(float(r["fulfilment"])):
            raise ValueError(f"{path}: invalid result for {r['case']}")
        # FC020 and earlier CSVs have no steady stop counters. Never
        # reinterpret their warm-up events using the newer safety gate.
        measured = r.get("fatalBlocked", "") != ""
        threshold = 1 - 1e-10 if measured else .999999
        safe = float(r["fulfilment"]) >= threshold
        if measured:
            safe &= int(r["fatalBlocked"]) == 0 and int(r["steadySideBlocked"]) == 0
        if int(r["met"]) != int(r["ok"] == "1" and safe):
            raise ValueError(f"{path}: inconsistent pass flag for {r['case']}")
    return data

def check_pair(a, b):
    if a.keys() != b.keys():
        raise ValueError("Different scenarios")
    for key in a:
        for field in ("id", "goal", "limit", "height", "width", "noStations", "preference"):
            # Original 0.2.1 exports lack these three new columns.
            if field == "preference" and (field not in a[key] or field not in b[key]):
                continue
            if a[key].get(field,"0") != b[key].get(field,"0"):
                raise ValueError(f"Different settings for {key}, {field}")

def regressions(stages):
    # Keep each earlier success, even if another product gained a pass.
    final = stages[-1]
    for key, row in final.items():
        for field in ("ok", "met"):
            if row[field] == "0" and any(run[key][field] == "1" for run in stages[:-1]):
                yield key, field
                break

def cost_regressions(before, after):
    """Each successful preset/case has its own v0.3.0 quality floor."""
    for key, old in before.items():
        new = after[key]
        if old.get("preset") != new.get("preset"):
            raise ValueError(f"Different presets for {key}")
        if old["met"] != "1" or new["met"] != "1":
            continue
        for field in ("area", "parts", "MW", "raw", "pages", "belts", "towers", "largest"):
            a, b = float(old[field]), float(new[field])
            if not (math.isfinite(a) and math.isfinite(b) and min(a, b) >= 0):
                raise ValueError(f"Invalid {key} {field}")
            if b > a + 1e-9:
                yield key, field

def total(rows, field):
    n = sum(float(row[field]) for row in rows)
    return int(n) if int(n) == n else round(n, 5)

def save(path, rows):
    with path.open("w", encoding="utf-8-sig", newline="") as out:
        csv_out = csv.DictWriter(out, fieldnames=list(rows[0]))
        csv_out.writeheader()
        csv_out.writerows(rows)

def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("runs", nargs="+", type=Path, help="Baseline, optional intermediate CSVs, final CSV")
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--check-costs", action="store_true",
                    help="Also reject per-case layout cost increases vs the first CSV (v0.3.0+)")
    ap.add_argument("--report-only", action="store_true",
                    help="Write historical comparisons without failing on a lost validation or target")
    args = ap.parse_args()
    if len(args.runs) < 2:
        ap.error("At least two complete CSVs are required")
    stages = [read_run(p) for p in args.runs]
    a, b = stages[0], stages[-1]
    for run in stages[:-1]:
        check_pair(run, b)
    args.out.mkdir(parents=True, exist_ok=True)
    summary, causes = [], []
    for base, label in [(True, "原版151"), (False, "压力17")]:
        keys = [k for k in a if k.startswith("base-") == base]
        common = [k for k in keys if a[k]["ok"] == b[k]["ok"] == "1"]
        diffs = []
        for key in keys:
            x, y = a[key], b[key]
            row = {"场景":key, "物品ID":x["id"], "产物":x["name"], "目标每分":x["goal"],
                   "件数上限":x["limit"], "高度上限":x["height"]}
            for field, name in [("ok","通过"), ("reason","失败原因"), ("met","模拟达标"),
                                ("rate","预计每分"), ("fulfilment","达标比例"), ("pages","图数"),
                                ("largest","单页最大件数"), ("area","面积"), ("parts","总件数"),
                                ("belts","传送带"), ("lowBelts","一二级带"), ("MW","设备MW"),
                                ("ms","规划毫秒"), ("ports","入塔口"), ("towers","塔数"),
                                ("pilers","集装机"), ("recipe","成品配方"), ("notes","提示")]:
                row["前_"+name], row["后_"+name] = x[field], y[field]
                if field in ("area", "parts", "belts", "MW", "ms"):
                    row["变化_"+name] = round(float(y[field])-float(x[field]),5) if key in common else ""
            for key_name, title in (("backpressure","正常背压"),("fatalBlocked","致命堵塞"),("steadySideBlocked","稳态副产物堵塞")):
                row["前_"+title], row["后_"+title] = x.get(key_name,""), y.get(key_name,"")
            row["候选数"] = y.get("tested","")
            row["完整模拟次数"] = y.get("forecasts","")
            row["模拟秒数"] = y.get("simSeconds","")
            row["另测第60分钟末三分钟均值"] = y.get("lateRate","")
            row["等待物料前3项"] = y.get("waits","")
            diffs.append(row)
        save(args.out / (label+"对比.csv"), diffs)
        for path, run in zip(args.runs, stages):
            rows = [run[k] for k in keys]
            valid = [row for row in rows if row["ok"]=="1"]
            both = [run[k] for k in common if run[k]["ok"]=="1"]
            met = total(rows,"met")
            item = {"范围":label,"阶段":path.stem,"场景数":len(rows),"有效":len(valid),
                    "成功率%":round(100*len(valid)/len(rows),2),"达标":met,
                    "全部达标率%":round(100*met/len(rows),2),"规划毫秒":total(rows,"ms"),
                    "多页数":sum(int(r["pages"])>1 for r in valid)}
            for title, sub in [("有效",valid), ("首末均有效且本轮有效",both)]:
                item[title+"数量"] = len(sub)
                for f in ("area","parts","belts","lowBelts","MW","ms"):
                    item[title+"_"+f] = total(sub,f)
            for field in ("backpressure", "fatalBlocked", "steadySideBlocked"):
                item[field] = total(valid,field) if valid and valid[0].get(field,"") else ""
            summary.append(item)
            for why, count in Counter(r["reason"] for r in rows if r["ok"]!="1").items():
                causes.append({"范围":label,"阶段":path.stem,"原因":why,"次数":count})
        print(label, "valid", total([a[k] for k in keys],"ok"), "->", total([b[k] for k in keys],"ok"),
              "met", total([a[k] for k in keys],"met"), "->", total([b[k] for k in keys],"met"),
              "lost", [k for k in keys if a[k]["met"]>b[k]["met"]])
    save(args.out / "分阶段汇总.csv", summary)
    save(args.out / "失败原因.csv", causes or [{"范围":"全部","阶段":"全部","原因":"无","次数":0}])

    lost = list(regressions(stages))
    for key, field in lost:
        print(f"Regression {key} ({b[key]['name']}): {field} 1 -> 0")
    if args.check_costs:
        for key, field in cost_regressions(a, b):
            print(f"Regression {key} ({b[key]['name']}): {field} {a[key][field]} -> {b[key][field]}")
            lost.append((key, field))
    if lost and not args.report_only:
        raise SystemExit(f"{len({key for key, _ in lost})} scenario(s) regressed. See {args.out}")

if __name__ == "__main__":
    main()

