"""Audit the final deserialized geometry exported by TopologyChecks -ReadPages."""
import argparse
import csv
import itertools
import math
from pathlib import Path

AXES = [(0, 1), (1, 0), (0, -1), (-1, 0)]
TOWERS = {2103, 2104}


def pages(folder):
    with open(Path(folder) / "nodes.csv", encoding="utf-8-sig", newline="") as stream:
        for key, group in itertools.groupby(csv.DictReader(stream), key=lambda r: r["page"]):
            yield key, list(group)


def measure(nodes):
    w, h = int(nodes[0]["width"]), int(nodes[0]["height"])
    towers, ports, machines = [], [], []
    blocked, incoming = set(), set()
    belts = raised = direct = spray = 0
    for i, r in enumerate(nodes):
        assert int(r["index"]) == i
        item = int(r["id"])
        x, y, z = (float(r[k]) for k in ("x", "y", "z"))
        if item in TOWERS:
            towers.append((item, x, y))
        if r["kind"] == "arm":
            if all(int(r[t]) >= 0 and int(nodes[int(r[t])]["recipe"]) for t in ("input", "output")):
                direct += 1
            continue
        if r["kind"] == "belt":
            belts += 1
            raised += z > 0.1
            b = int(r["output"])
            if b >= 0:
                incoming.add(b)
                other = nodes[b]
                if other["kind"] == "belt":
                    for coord in ("x", "y"):
                        a0, a1 = sorted((float(r[coord]), float(other[coord])))
                        for j in range(math.ceil(a0), math.floor(a1) + 1):
                            blocked.add((j, y) if coord == "x" else (x, j))
            blocked.add((x, y))
            continue
        spray += item == 2313
        engine = int(r["recipe"]) > 0 or item == 2314
        if engine:
            machines.append((x, y, item, int(r["recipe"])))
        dx, dy = {2308: (1, 3), 2309: (3, 2), 2317: (3, 2), 2310: (4, 2),
                  2901: (2, 2), 2902: (2, 2), 2314: (2, 2)}.get(item, (1, 1) if engine else (0, 0))
        if round(float(r["yaw"]) / 90) % 2:
            dx, dy = dy, dx
        for a in range(-dx, dx + 1):
            for b in range(-dy, dy + 1):
                blocked.add((x + a, y + b))
    if not towers:
        for i, r in enumerate(nodes):
            if r["kind"] != "belt" or int(r["marker"]) <= 0:
                continue
            exit_port = int(r["output"]) < 0
            if not exit_port and (i in incoming or int(r["input"]) >= 0):
                continue
            x, y = float(r["x"]), float(r["y"])
            face = (round(float(r["yaw"]) / 90) + (0 if exit_port else 2)) % 4
            dx, dy = AXES[face]
            edge = x <= 0 or y <= 0 or x >= w-1 or y >= h-1
            a, b = x + dx, y + dy
            hit = ""
            while not edge and 0 <= a < w and 0 <= b < h:
                if (a, b) in blocked:
                    hit = f"{a:g},{b:g}"
                    break
                a, b = a + dx, b + dy
            # A tangent endpoint on an outer edge is accessible from
            # that edge. Count real approach sides rather than tangent yaw.
            edges = [side for side, touch in enumerate((y >= h-1, x >= w-1, y <= 0, x <= 0)) if touch]
            side = edges[0] if edges and face not in edges else face
            ports.append(dict(index=i, item=r["marker"], name=r["label"], output=int(exit_port),
                              x=x, y=y, face=face, side=side, edge=int(edge), hit=hit))
    equator = any(math.hypot(x-u, y-v) < (28 if 2104 in (i, j) else 18) - .001
                  for (i, x, y), (j, u, v) in itertools.combinations(towers, 2))
    return dict(w=w, h=h, area=w*h, machines=len(machines), towers=len(towers), spray=spray, direct=direct,
                belts=belts, raised=raised, equator=int(equator), faces=len(set(p["side"] for p in ports)),
                ports=ports, buried=sum(bool(p["hit"]) for p in ports))


def audit(root, modes, baseline=False):
    stats, ports = [], []
    for m in modes:
        part = []
        for key, nodes in pages(root / (m + "-pages")):
            info = measure(nodes)
            port_rows = info.pop("ports")
            ports.extend(dict(mode=m, page=key, **p) for p in port_rows)
            part.append(dict(mode=m, page=key, connections=len(port_rows), **info))
        if not part:
            raise ValueError("No pages for " + m)
        with (root / (m + ".csv")).open(encoding="utf-8-sig", newline="") as f:
            expected = {r["case"] + "-" + str(i + 1) for r in csv.DictReader(f) for i in range(int(r["pages"]))}
        if len(part) != len(expected) or {p["page"] for p in part} != expected:
            raise ValueError("Missing, extra or duplicated page in " + m)
        stats.extend(part)
        print(m, "pages", len(part), "open", sum(not r["towers"] for r in part),
              "ports", sum(r["connections"] for r in part), "blocked", sum(r["buried"] for r in part),
              "equatorial", sum(r["equator"] for r in part), "3+ sides", sum(r["faces"] >= 3 for r in part))
    for filename, group in [("pages-audit", stats), ("ports-audit", ports)]:
        with open(root / (filename + ".csv"), "w", encoding="utf-8-sig", newline="") as out:
            writer = csv.DictWriter(out, fieldnames=list(group[0]))
            writer.writeheader()
            writer.writerows(group)
    failures = [r for r in ports if r["hit"]]
    if failures and not baseline:
        raise SystemExit(f"{len(failures)} inaccessible ports. See ports-audit.csv")


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("root", type=Path)
    ap.add_argument("--modes", nargs="+", default="Balanced Compact Economy Resources Manual".split())
    ap.add_argument("--baseline", action="store_true", help="Report legacy failures without aborting")
    args = ap.parse_args()
    audit(args.root, args.modes, args.baseline)


if __name__ == "__main__":
    main()
