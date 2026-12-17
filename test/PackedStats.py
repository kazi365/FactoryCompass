"""Summarise real pages exported with TopologyChecks.ps1 -ReadPages."""
import argparse
import csv
from dataclasses import dataclass, field
from pathlib import Path


# Same discrete rectangles as the geometry audit. Elevated lab floors share
# the footprint of their base. Conveyor counts include stubs and ramps.
FOOTPRINT = {2308: 21, 2309: 28, 2317: 28, 2310: 45, 2901: 25, 2902: 25, 2314: 25}


@dataclass
class Page:
    area: int
    height: int
    belts: int = 0
    raised: int = 0
    towers: int = 0
    machines: int = 0
    footprint: int = 0
    centers: list = field(default_factory=list)
    recipes: dict = field(default_factory=dict)

    def add(self, row):
        item, recipe = int(row["id"]), int(row["recipe"])
        if item in (2103, 2104):
            self.towers += 1
        if row["kind"] == "belt":
            self.belts += 1
            self.raised += float(row["z"]) > 0.1
        if recipe > 0 or item == 2314:
            x, y = float(row["x"]), float(row["y"])
            self.centers.append((x, y))
            self.recipes.setdefault(y, set()).add(recipe)
            self.machines += 1
            if float(row["z"]) < 0.1:
                self.footprint += FOOTPRINT.get(item, 9)

    def block_area(self):
        if not self.centers:
            return 0
        x, y = zip(*self.centers)
        return (max(x) - min(x) + 3) * (max(y) - min(y) + 3)


def read_pages(path):
    pages = {}
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            key = row["page"]
            if key not in pages:
                height = int(row["height"])
                pages[key] = Page(int(row["width"]) * height, height)
            pages[key].add(row)
    if not pages:
        raise ValueError(f"Empty page set in {path}")
    return list(pages.values())


def metrics(pages):
    area = sum(p.area for p in pages)
    machines = sum(p.machines for p in pages)
    summary = {
        "pages": len(pages), "machines": machines, "area": area,
        "belts": sum(p.belts for p in pages), "raised": sum(p.raised for p in pages),
        "rows": sum(len(p.recipes) for p in pages),
        "mixed": sum(len(formulas) > 1 for p in pages for formulas in p.recipes.values()),
        "h44": sum(p.height <= 44 for p in pages),
        "h60": sum(p.height >= 60 for p in pages),
        "singleTower": sum(p.towers == 1 for p in pages),
    }
    summary["cellsPerMachine"] = round(area / machines, 3) if machines else None
    summary["beltsPerMachine"] = round(summary["belts"] / machines, 3) if machines else None
    summary["meanFootprintPct"] = round(100 * sum(p.footprint / p.area for p in pages) / len(pages), 3)
    summary["outsidePct"] = round(100 * (1 - sum(p.block_area() for p in pages) / area), 3)
    return summary


def groups(pages):
    yield "all", pages
    yield "open-small", [p for p in pages if not p.towers and p.machines < 10]
    yield "open-large", [p for p in pages if not p.towers and p.machines >= 10]
    yield "tower", [p for p in pages if p.towers]
    yield "tower-small", [p for p in pages if p.towers and p.machines <= 6]
    yield "tower-large", [p for p in pages if p.towers and p.machines > 6]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("nodes", type=Path, nargs="+", help="One or more exported nodes.csv files")
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    rows = []
    for path in args.nodes:
        for group, pages in groups(read_pages(path)):
            if pages:
                rows.append(dict(folder=path.parent.name, group=group, **metrics(pages)))
    with args.out.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)


if __name__ == "__main__":
    main()
