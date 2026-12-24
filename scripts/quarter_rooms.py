"""Stage a residential candidate outside Assets. Run with --output <temporary folder>.

Use --comparisons to emit baseline and one-field variants in sibling folders.
For a single layout use --set dining.finish=walnut or add a value next to
the default in the JSON table.

In the isolated preview copy only, put the resulting layout.json under
Assets/Art/EnvironmentPackages/QuarterRooms, then Rebuild Selected Package Prefab
and Open Selected Package. Always rebuild after changing the table. The existing
quarter supplies all models, including the shell and its original raised beds.
"""
import argparse
import ast
import json
import random
import re
from copy import deepcopy
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PACKAGES = ROOT / "Assets/Art/EnvironmentPackages"
TABLE = Path(__file__).with_suffix(".json")
ZONES = ("dining", "reading", "terrace", "cycle")


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def parameters(table, overrides):
    values = {}
    for zone in ZONES:
        values[zone] = {}
        for name, spec in table[zone]["parameters"].items():
            key = f"{zone}.{name}"
            value = overrides.get(key, spec.get("value", spec["default"]))
            kind, limits = spec["type"], spec["range"]
            if kind == "enum":
                valid = value in limits
            else:
                valid = type(value) in {"int": (int,), "float": (int, float)}[kind] and limits[0] <= value <= limits[1]
            if not valid:
                raise ValueError(f"{key}: {value!r} outside {limits}")
            values[zone][name] = value
    unknown = overrides.keys() - {f"{z}.{k}" for z in values for k in values[z]}
    if unknown:
        raise ValueError(f"Unknown fields: {sorted(unknown)}")
    return values


def bed_rectangles(folder):
    # Read the same dimensions as the Blender builder without loading bpy.
    tree = ast.parse((folder / "build-quarter.py").read_text(encoding="utf-8-sig"))
    return next(ast.literal_eval(node.value) for node in tree.body
                if isinstance(node, ast.Assign) and any(isinstance(t, ast.Name) and t.id == "BED_RECTS"
                                                        for t in node.targets))


def generate(table, overrides=None):
    values = parameters(table, overrides or {})
    base = PACKAGES / table["base"]
    layout = read(base)
    beds = bed_rectangles(base.parent)
    parts = layout["parts"]
    for item in parts:
        for key in ("asset", "lod1", "lod2"):
            if item.get(key) and not item[key].startswith("Assets/"):
                item[key] = (base.parent / item[key]).relative_to(ROOT).as_posix()
    catalog = {p["name"]: p for p in parts}
    if len(catalog) != len(parts):
        raise ValueError("Ambiguous source names")
    planting = tuple(f"Bed {table[zone]['bed']} planting " for zone in ("terrace", "cycle"))
    removed = {p for p in catalog if p.startswith(("Cafe table ", "Cafe chair ", *planting))}
    removed.update(("Common room lounge", "Common room reading chair", "Common room long table",
                    "Common room reading lamp", "Cafe cycle stand", "Cafe parked bicycle"))
    parts[:] = [p for p in parts if p["name"] not in removed]

    veneer = next(slot for p in parts for slot in p.get("materials", []) if slot["slot"] == "Oak veneer")

    def place(template, name, x, z, *, finish=None, **changes):
        part = deepcopy(catalog[template])
        part.update(name=name, x=round(x, 4), z=round(z, 4), **changes)
        if finish:
            surface = table["finishes"][finish]
            part["materials"] = [veneer | surface if surface["slot"] == "Timber" else deepcopy(surface)]
        parts.append(part)

    def tea_set(label, x, z, diameter, finish):
        # Scale the top in plan only. All chair feet and the tabletop stay at kit height.
        # Mesh extents from ModernCity/Meshes/Props/Round cafe table.asset.
        scale = [diameter / 0.71267152, 1, diameter / 0.72]
        place("Cafe table 1", label + " table", x, z, scaleXYZ=scale, finish=finish)
        for side in (-1, 1):
            place(f"Cafe chair 1 {side:+}", f"{label} chair {side:+}",
                  x + side * (diameter / 2 + 0.28), z)

    d = values["dining"]
    x, z = table["dining"]["origin"]
    for bank in (-1, 1):
        place("Cafe rear sideboard", f"Dining sideboard {bank:+}", x + (d["columns"] - 1) * d["pitch"],
              z + bank * d["width"] / 2, yaw=0 if bank > 0 else 180)
        row = z + bank * (d["aisle"] + d["diameter"]) / 2
        for i in range(d["columns"]):
            tea_set(f"Dining {bank:+} {i}", x + i * d["pitch"], row, d["diameter"], d["finish"])
        catalog[f"Cafe pendant {2 if bank < 0 else 3}"].update(x=x + d["pitch"], z=row)

    r = values["reading"]
    x, z = table["reading"]["origin"]
    half = r["span"] / 2
    for i in range(2):
        place("Common room window shelf", f"Reading shelf {i}", x - 0.8 - i * 1.6, z - r["depth"], yaw=180)
    place("Common room lounge", "Reading sofa", x + half, z, finish=r["fabric"])
    place("Common room long table", "Reading table", x, z)
    place("Common room reading chair", "Reading west chair", x - half, z, yaw=-90, finish=r["fabric"])
    if r["seats"] == 2:
        place("Common room reading chair", "Reading north chair", x, z + 1.55, finish=r["fabric"])
    place("Common room reading lamp", "Reading light", x - half, z + 0.94)

    for i, (x, z) in enumerate(table["terrace"]["tables"]):
        tea_set(f"Terrace {i}", x, z, 0.71, None)
    x, z = table["cycle"]["rackOrigin"]
    for i in range(values["cycle"]["racks"]):
        place("Cafe cycle stand", f"Cycle rack {i}", x + i * 1.4, z)
    # Align the tyre with the paving using the bicycle mesh's lower bound.
    place("Cafe parked bicycle", "Cycle bicycle", x + 0.65, z, yaw=0, y=-0.011616)

    for zone in ("terrace", "cycle"):
        config, settings = table[zone], values[zone]
        rng = random.Random(config["seed"])
        index = config["bed"]
        left, right, front, back = beds[index - 1]
        tree = catalog[f"Courtyard canopy {index}"]
        width = settings["crownWidth"]
        # Center the asymmetric mesh over the soil, not the trunk pivot.
        # ModernCity/Meshes/Props/Courtyard tree.asset, m_LocalAABB.m_Center.
        direction = {0: 1, 180: -1}[config["treeYaw"]]
        tree.update(scale=1, scaleXYZ=[width, settings["branchHeight"], width], yaw=config["treeYaw"],
                    x=(left + right) / 2 - direction * width * 0.037178278,
                    z=(front + back) / 2 + direction * width * 0.31753725)
        # Keep a low strip behind the flowers, and flank the long bed on both sides.
        spacing = settings["spacing"]
        if zone == "terrace":
            lines = [(left, right, back - 0.85)]
        else:
            lines = [(front, back, left + 0.9), (front, back, right - 0.9)]
        for line, (start, end, fixed) in enumerate(lines):
            intervals = int((end - start - 1.7) / spacing)
            for i in range(intervals + 1):
                along = (start + end) / 2 + (i - intervals / 2) * spacing
                x, z = (along, fixed) if zone == "terrace" else (fixed, along)
                place(f"Bed {index} planting 1", f"{zone} hedge {line}.{i}", x, z,
                      y=tree["y"], yaw=rng.randrange(360), scale=round(rng.uniform(0.43, 0.54), 3))

    layout["label"] = "Residential quarter / dining and reading"
    layout["views"].extend(deepcopy(table["views"]))
    layout["walk"] = [{"values": [x, 0, z]} for x, z in table["routeXZ"]]
    return layout


def main():
    from quality import evidence

    parser = argparse.ArgumentParser(description=__doc__)
    evidence.options(parser)
    parser.add_argument("--table", type=Path, default=TABLE)
    parser.add_argument("--output", required=True, type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--comparisons", action="store_true")
    mode.add_argument("--set", action="append", default=[], metavar="zone.field=value")
    args = parser.parse_args()
    evidence.configure(parser, args)
    output = args.output.resolve()
    if output.is_relative_to(ROOT) and not (args.card and output.is_relative_to(ROOT / "artifacts/quality")):
        parser.error("Stage outside the checkout to protect the original package")
    overrides = {}
    for entry in args.set:
        key, value = entry.split("=", 1)
        try:
            overrides[key] = json.loads(value)
        except json.JSONDecodeError:
            overrides[key] = value
    table = read(args.table)
    cases = {"baseline": {}, **table["comparisons"]} if args.comparisons else {"": overrides}
    if args.card:
        base = PACKAGES / table["base"]
        source = read(base)
        assets = set()
        for part in source["parts"]:
            for key in ("asset", "lod1", "lod2"):
                if part.get(key):
                    path = (ROOT if part[key].startswith("Assets/") else base.parent) / part[key]
                    assets.add(path)
                    if path.suffix == ".prefab":
                        mesh = Path(str(path).replace("Prefabs", "Meshes")).with_suffix(".asset")
                        if mesh.exists():
                            assets.add(mesh)
        for path in re.findall(r'"(Assets/[^"]+)"', json.dumps([source, table["finishes"]])):
            assets.add(ROOT / path)
        common = dict(code=evidence.files([Path(__file__), base.parent / "build-quarter.py"]),
                      assets=evidence.files(assets), base=evidence.digest(base),
                      recipe=evidence.fingerprint({k: v for k, v in table.items() if k != "comparisons"}),
                      seed={k: table[k]["seed"] for k in ("cycle", "terrace")})
    for name, changes in cases.items():
        target = (output / name).resolve()
        if not target.is_relative_to(output):
            parser.error("Comparison folder must be under the output directory")
        if args.card:
            stage = evidence.Stage(args, target, "layout", dict(common, variant=name, settings=changes),
                                   [target / "layout.json"], "walk and capture matching views")
            if not stage.begin():
                continue
        layout = generate(table, changes)
        target.mkdir(parents=True, exist_ok=True)
        (target / "layout.json").write_text(json.dumps(layout, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        if args.card:
            stage.finish(True, views=layout["views"], light=layout["atmosphere"], route=layout["walk"])


if __name__ == "__main__":
    main()
