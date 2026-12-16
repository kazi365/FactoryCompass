"""Build a self-contained comparison of actual serialized FactoryCompass pages.

Use TopologyChecks.ps1 for both source trees. For mall exports run the same
script with -ReadPages in each shop.csv directory. No game files are embedded.
"""
import argparse
import csv
import json
from collections import defaultdict
from pathlib import Path


def rows(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        yield from csv.DictReader(stream)


def geometry(folder):
    pages = {}
    for row in rows(folder / "nodes.csv"):
        key = row["page"]
        w, h = int(row["width"]), int(row["height"])
        page = pages.setdefault(key, dict(key=key, w=w, h=h, pieces=[]))
        if (page["w"], page["h"]) != (w, h) or len(page["pieces"]) != int(row["index"]):
            raise ValueError(f"{key} 蓝图索引不连续或尺寸不一致")
        # Keep original floating-point sorter endpoints and stretched belts.
        part = [row["kind"], int(row["id"]), float(row["x"]), float(row["y"]),
                float(row["z"]), int(row["output"]), row["label"]]
        if row["kind"] == "arm":
            part.extend([float(row["x2"]), float(row["y2"]), int(row["input"])])
        if row["kind"] == "belt":
            part.extend([int(row["marker"]), int(row["rate"]), int(row["input"])])
        page["pieces"].append(part)
    return pages


def turns(parts):
    result = 0
    for a in parts:
        if a[0] != "belt" or a[5] == -1:
            continue
        b = parts[a[5]]
        if b[0] != "belt" or b[5] == -1:
            continue
        c = parts[b[5]]
        if c[0] != "belt":
            continue
        dx, dy = b[2] - a[2], b[3] - a[3]
        vx, vy = c[2] - b[2], c[3] - b[3]
        result += abs(dx * vy - dy * vx) > .001 or dx * vx + dy * vy < 0
    return result


def index(folder, mall):
    pages = geometry(folder)
    result = {}
    for row in rows(folder / ("shop.csv" if mall else "lines.csv")):
        key = row["case"]
        if key in result:
            raise ValueError(f"{folder} 重复场景 {key}")
        if mall and key in pages:
            drawings = [pages.pop(key)]
        else:
            drawings = [pages.pop(f"{key}-{i + 1}") for i in range(int(row["pages"]))]
        parts = [p for page in drawings for p in page["pieces"]]
        belts = [p for p in parts if p[0] == "belt"]
        metrics = dict(pages=len(drawings), area=sum(p["w"] * p["h"] for p in drawings),
                       width=max(p["w"] for p in drawings), height=max(p["h"] for p in drawings),
                       parts=len(parts), belts=len(belts), raised=sum(p[4] > .1 for p in belts),
                       turns=sum(turns(page["pieces"]) for page in drawings))
        for field, value in metrics.items():
            if field in row and int(row[field]) != value:
                raise ValueError(f"{folder} {key} {field} 图纸与统计不一致")
        info = dict(name=row["name"], limit=int(row["limit"]), **metrics)
        if mall:
            ids = row["ids"].split()
            first = dict(pair.split("=") for pair in row["firstByProduct"].split())
            products = row["name"].split("·")
            if len(ids) != len(products):
                raise ValueError(f"{key} 货架清单与名称不符")
            feeds = sorted(int(f) for f in row["feeds"].split())
            if not feeds:
                raise ValueError(f"{key} 未记录进料边界")
            boundary = row.get("boundary") or ("原矿" if max(feeds) < 1100 else "零件")
            info.update(ids=ids, mode="mall", boundary=boundary, feeds=feeds,
                        first=int(row["first"]), full=int(row["full"]),
                        fill=float(row["fill"]), starved=int(row["starved"]),
                        firsts=[[p, first.get(i, "—")] for p, i in zip(products, ids)],
                        ok=int(not int(row["starved"]) and float(row["fill"]) >= .999999
                               and len(drawings) == 1 and len(parts) <= int(row["limit"])))
        else:
            if int(row["seconds"]) != 21600:
                raise ValueError(f"{key} 缺少 6 小时供料结果")
            info.update(mode=row["mode"], id=row["id"], goal=int(row["goal"]), full=float(row["full"]),
                        exact=float(row["exact"]), strict=int(row["strict"]), inputs=row["inputs"],
                        uncapped=int(row["uncapped"]), blocked=int(row["blocked"]), side=int(row["side"]),
                        pressure=int(row["pressure"]), ok=int(row["ok"]), reason=row["reason"])
        result[key] = dict(info, drawings=drawings)
    if pages:
        raise ValueError(f"{folder} 存在未计入统计的图纸 {list(pages)[:5]}")
    return result


def compare(old, new, mall):
    a, b = index(old, mall), index(new, mall)
    if a.keys() != b.keys() or len(a) < (32 if mall else 34):
        raise ValueError(f"{old} 与 {new} 缺少完整的同组对照")
    for key, x in a.items():
        y = b[key]
        for field in ("name", "mode", "ids" if mall else "id", "limit", *(() if mall else ("goal",))):
            if x[field] != y[field]:
                raise ValueError(f"{key} 对照条件不同 {field}")
        yield dict(key=key, mode=x["mode"], a=x, b=y, same=x.get("feeds") == y.get("feeds"))


def metrics(cases, dest):
    output = []
    for case in cases:
        prev, curr = case["a"], case["b"]
        data = dict(case=case["key"], mode=case["mode"], name=prev["name"], goal=prev.get("goal", ""),
                    limit=prev["limit"], same_inlets=int(case["same"]) if case["mode"] == "mall" else "")
        for field in ("pages", "width", "height", "area", "parts", "belts", "raised", "turns",
                      "ok", "uncapped", "full", "exact", "strict", "blocked", "side", "first", "starved", "fill", "boundary"):
            data["old_" + field] = prev.get(field, "")
            data["new_" + field] = curr.get(field, "")
        for field in ("area", "belts", "parts", "raised"):
            data["saved_" + field + "_pct"] = round(100 * (1 - curr[field] / prev[field]), 3) if prev[field] else ""
        output.append(data)
    with dest.open("w", encoding="utf-8-sig", newline="") as fp:
        writer = csv.DictWriter(fp, fieldnames=list(output[0]))
        writer.writeheader()
        writer.writerows(output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("old", type=Path)
    parser.add_argument("new", type=Path)
    parser.add_argument("--mall-old", type=Path, action="append", default=[])
    parser.add_argument("--mall-new", type=Path, action="append", default=[])
    parser.add_argument("--check", action="store_true", help="校验单页、补货、降幅与高架门槛")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--label", default="本地开发版")
    args = parser.parse_args()
    cases = list(compare(args.old, args.new, False))
    if len(args.mall_old) != len(args.mall_new):
        parser.error("需要成对指定新旧超市目录")
    for old, new in zip(args.mall_old, args.mall_new):
        cases += list(compare(old, new, True))
    if len({c["key"] for c in cases}) != len(cases):
        parser.error("重复的场景编号")
    if args.check:
        for c in cases:
            a, b = c["a"], c["b"]
            if not b["ok"]:
                raise ValueError(c["key"] + " 单页供料或补货未达标")
            if c["mode"] == "mall":
                continue
            if a["id"] in ("1301", "1202", "1201", "1111", "1112", "1131"):
                if b["raised"] or b["area"] > .65*a["area"] or b["belts"] > .65*a["belts"]:
                    raise ValueError(c["key"] + " 小产线面积、带数或高架未达标")
            if a["id"] in ("1203", "1303"):
                if b["area"] > .75*a["area"] or b["raised"] > .6*a["raised"]:
                    raise ValueError(c["key"] + " 面积或高架未达标")
    if args.out.suffix.lower() != ".html":
        parser.error("请指定 .html 输出文件")
    args.out.parent.mkdir(parents=True, exist_ok=True)
    metrics(cases, args.out.with_suffix(".csv"))
    payload = json.dumps(dict(cases=cases, label=args.label), allow_nan=False,
                         ensure_ascii=False, separators=(",", ":")).replace("<", "\\u003c")
    template = Path(__file__).with_suffix(".html").read_text(encoding="utf-8-sig")
    args.out.write_text(template.replace("/*REPORT_DATA*/", payload), encoding="utf-8")
    grouped = defaultdict(list)
    for c in cases:
        grouped[c["mode"]].append(c)
    for mode, group in grouped.items():
        print(f"{mode} {sum(c['b']['ok'] for c in group)}/{len(group)}")
        group = [c for c in group if c["same"]]
        print(f"  comparable {len(group)}",
              *[field + " " + " → ".join(str(sum(c[v][field] for c in group)) for v in ("a", "b"))
                for field in ("area", "parts", "belts", "raised", "turns")])


if __name__ == "__main__":
    main()
