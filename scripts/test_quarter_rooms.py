"""CPU checks of staged placements. Does not simulate Unity physics or rendering."""
import itertools
import math
import re
import unittest
from functools import lru_cache

from quarter_rooms import PACKAGES, ROOT, TABLE, ZONES, bed_rectangles, generate, read


@lru_cache(None)
def collider(asset):
    text = (ROOT / asset).read_text(encoding="utf-8-sig")
    if "BoxCollider:" not in text:
        return None
    box = text.split("BoxCollider:", 1)[1].split("---", 1)[0]

    def vector(key):
        m = re.search(key + r": \{x: (.*?), y: .*?, z: (.*?)\}", box)
        return tuple(map(float, m.groups()))

    return vector("m_Center"), vector("m_Size")


def prefix(path):
    with path.open("rb") as stream:
        return stream.read(40)


@lru_cache(None)
def mesh_bounds(asset):
    path = ROOT / asset.replace("/Prefabs/", "/Meshes/").replace(".prefab", ".asset")
    if not path.exists():
        return None
    data = path.read_text(encoding="utf-8-sig").split("\n  m_LocalAABB:", 1)[1]
    guid = re.search(r"guid: (\w+)", path.with_suffix(".asset.meta").read_text()).group(1)
    if guid not in (ROOT / asset).read_text():
        return None

    def triple(key):
        return tuple(map(float, re.search(key + r": \{x: (.*?), y: (.*?), z: (.*?)\}", data).groups()))

    return triple("m_Center"), triple("m_Extent")


def footprint(p, use_mesh=False):
    box = collider(p["asset"])
    if use_mesh:
        bounds = mesh_bounds(p["asset"])
        if bounds:
            (cx, _, cz), (dx, _, dz) = bounds
            box = (cx, cz), (2 * dx, 2 * dz)
    if not box:
        return None
    (cx, cz), (w, d) = box
    sx, _, sz = p.get("scaleXYZ", [p["scale"]] * 3)
    a = math.radians(p["yaw"])
    c, s = math.cos(a), math.sin(a)
    x = p["x"] + cx * sx * c + cz * sz * s
    z = p["z"] - cx * sx * s + cz * sz * c
    dx = (abs(w * sx * c) + abs(d * sz * s)) / 2
    dz = (abs(w * sx * s) + abs(d * sz * c)) / 2
    return x - dx, x + dx, z - dz, z + dz


def intersects(a, b, gap=0):
    return (max(a[0], b[0]) < min(a[1], b[1]) + gap and
            max(a[2], b[2]) < min(a[3], b[3]) + gap)


class QuarterRooms(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.table = read(TABLE)
        cls.base = generate(cls.table)
        cls.beds = bed_rectangles((PACKAGES / cls.table["base"]).parent)

    def test_package_references_and_slots(self):
        layout = self.base
        self.assertTrue(layout["authoredWalk"] and layout["freeWalk"])
        self.assertEqual(len(layout["parts"]), len({p["name"] for p in layout["parts"]}))
        self.assertEqual(len(layout["views"]), len({v["id"] for v in layout["views"]}))
        for p in layout["parts"]:
            self.assertTrue(p["source"])
            for key in ("asset", "lod1"):
                if p.get(key):
                    path = ROOT / p[key]
                    self.assertTrue(path.is_file(), path)
                    self.assertFalse(prefix(path).startswith(b"version https://git-lfs"), path)
            if p["name"].startswith(("Dining ", "Reading ")):
                for mat in p.get("materials", []):
                    meta = ROOT / "Assets/Art/ModernCity/Materials" / (mat["slot"] + ".mat.meta")
                    guid = re.search(r"guid: (\w+)", meta.read_text()).group(1)
                    self.assertIn(guid, (ROOT / p["asset"]).read_text())
                    for field in ("color", "normal"):
                        if mat.get(field):
                            self.assertTrue((ROOT / mat[field]).is_file())

    def test_controls_are_live_and_repeatable(self):
        self.assertEqual(self.base, generate(self.table))
        for zone in ZONES:
            for name, spec in self.table[zone]["parameters"].items():
                key = f"{zone}.{name}"
                with self.subTest(key=key):
                    alternate = next(v for v in spec["range"] if v != spec["default"])
                    changed = generate(self.table, {key: alternate})
                    self.assertNotEqual(self.base["parts"], changed["parts"])
                    self.assertEqual(self.base["views"], changed["views"])
                    self.assertEqual(self.base["walk"], changed["walk"])
                    with self.assertRaises(ValueError):
                        generate(self.table, {key: False})
        with self.assertRaises(ValueError):
            generate(self.table, {"dining.typo": 1})

    def test_single_field_comparisons(self):
        original = {p["name"]: p for p in self.base["parts"]}
        for case, override in self.table["comparisons"].items():
            with self.subTest(case=case):
                self.assertEqual(len(override), 1)
                variant = generate(self.table, override)
                self.assertEqual(self.base["views"], variant["views"])
                self.assertEqual(self.base["walk"], variant["walk"])
                updated = {p["name"]: p for p in variant["parts"]}
                delta = {name for name in original.keys() | updated.keys() if original.get(name) != updated.get(name)}
                allowed = {"dining.aisle": ("Dining ", "Cafe pendant "), "cycle.spacing": ("cycle hedge ",)}
                self.assertTrue(delta)
                self.assertTrue(all(name.startswith(allowed[next(iter(override))]) for name in delta))

    def test_clearance(self):
        # Include worst-case combinations of dining dimensions as well as each extreme.
        fields = ["dining.columns", "dining.pitch", "dining.width", "dining.aisle", "dining.diameter"]
        limits = [self.table["dining"]["parameters"][k.split(".")[1]]["range"] for k in fields]
        variants = [{}] + [dict(zip(fields, combo)) for combo in itertools.product(*limits)]
        for end in (0, 1):
            variants.append({f"{z}.{n}": spec["range"][end] for z in ZONES
                             for n, spec in self.table[z]["parameters"].items()})
        for overrides in variants:
            layout = generate(self.table, overrides)
            self.check_path(layout, False)
            self.check_path(layout, True)

    def check_path(self, layout, use_mesh):
        objects = {}
        for p in layout["parts"]:
            if abs(p.get("y", 0)) < 0.02 and "/Props/" in p["asset"]:
                bounds = footprint(p, use_mesh)
                if bounds:
                    objects[p["name"]] = bounds
        for a, b in itertools.combinations(objects, 2):
            if any(n.startswith(("Dining ", "Reading ", "Cycle ", "Terrace ")) for n in (a, b)):
                self.assertFalse(intersects(objects[a], objects[b]), (a, b, use_mesh))
        points = [p["values"] for p in layout["walk"]]
        # RegionBuildingWalk capsule radius 0.24 m plus 0.06 m margin.
        for (x, _, z), (u, _, v) in zip(points, points[1:]):
            self.assertTrue(x == u or z == v)
            path = min(x, u), max(x, u), min(z, v), max(z, v)
            for obstacle in [*objects.values(), *self.beds]:
                self.assertFalse(intersects(path, obstacle, 0.30), (path, obstacle))
            for wall, door in ((-8, -6), (8, 6)):
                if path[0] <= wall <= path[1]:
                    self.assertLess(abs(z - door) + 0.30, 1.25 - 0.025)

    def test_mesh_ground_and_crowns(self):
        for end in (0, 1):
            changes = {f"{zone}.{key}": spec["range"][end] for zone in ("terrace", "cycle")
                       for key, spec in self.table[zone]["parameters"].items()}
            layout = generate(self.table, changes)
            for p in layout["parts"]:
                tree = p["name"] in ("Courtyard canopy 1", "Courtyard canopy 4")
                if not tree and not p["name"].startswith(("Dining ", "Reading ", "Cycle ", "Terrace ")):
                    continue
                center, extent = mesh_bounds(p["asset"])
                scale = p.get("scaleXYZ", [p["scale"]] * 3)
                self.assertLessEqual(max(scale) / min(scale), 1.35)
                bottom = p["y"] + (center[1] - extent[1]) * scale[1]
                self.assertAlmostEqual(bottom, 0.41 if tree else 0, delta=0.008, msg=p["name"])
                if tree:
                    left, right, front, back = self.beds[int(p["name"][-1]) - 1]
                    x0, x1, z0, z1 = footprint(p, True)
                    self.assertTrue(left < x0 < x1 < right and front < z0 < z1 < back)

    def test_planting(self):
        for zone in ("terrace", "cycle"):
            spec = self.table[zone]
            left, right, front, back = self.beds[spec["bed"] - 1]
            for spacing in spec["parameters"]["spacing"]["range"]:
                parts = generate(self.table, {zone + ".spacing": spacing})["parts"]
                hedge = [p for p in parts if p["name"].startswith(zone + " hedge")]
                self.assertGreaterEqual(len(hedge), 2)
                for p in hedge:
                    # Builder's maximum stem reach plus leaf half-diagonal, inside the curb.
                    margin = 0.18 + (0.74 + math.hypot(0.34, 0.34 * 0.89)) * p["scale"]
                    self.assertEqual(p["y"], 0.41)
                    self.assertTrue(left + margin < p["x"] < right - margin)
                    self.assertTrue(front + margin < p["z"] < back - margin)
                self.assertAlmostEqual(math.hypot(hedge[1]["x"] - hedge[0]["x"],
                                                  hedge[1]["z"] - hedge[0]["z"]), spacing)


if __name__ == "__main__":
    unittest.main()
