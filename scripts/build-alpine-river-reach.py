"""Author the Alpine River Reach terrain and water meshes and its layout.json with Blender (Track C, no C#).

blender -b -t 4 --python scripts/build-alpine-river-reach.py -- --output Assets/Art/EnvironmentPackages/AlpineRiverReach
A 30 m eye-level view up a clear mountain river (target D:/AI-Runs/VastCore/environment-packages/AlpineRiver/target.png):
the left-bank trail and meadow, layered scan boulders at the water's edge, the shallow cobble margin seen through the
water, the stacked scan cliff on the right bank with firs on top, and the valley running on to the snow ridges.
The script writes only the two VastCore meshes (valley terrain, river surface), the far ridge arc and layout.json;
every rock, pebble patch, tree and shrub is an existing shared asset under Assets/Art/Models/NAT placed by the
common RegionEnvironmentPackageMenu (no package-specific C# or shader).
"""

import argparse
import importlib.util
import math
from pathlib import Path
import random
import sys

from mathutils import Vector
from mathutils.noise import noise

_spec = importlib.util.spec_from_file_location("rural_coastal", Path(__file__).with_name("build-rural-coastal.py"))
rc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(rc)
Mesh, part, surface, view, span, smooth, lerp = rc.Mesh, rc.part, rc.surface, rc.view, rc.span, rc.smooth, rc.lerp
write_json, source_manifests = rc.write_json, rc.source_manifests
ROOT = rc.ROOT

NAT = "Assets/Art/Models/NAT"
TEX = "Assets/Art/Textures/NAT"
LOAM = f"{TEX}/grassland_loam_soil/Ground009_1K-JPG"
TURF = f"{TEX}/grassland_meadow_turf/Grass005_1K-JPG"
COBBLE = f"{TEX}/ganges_river_pebbles/ganges_river_pebbles"
MOUNTAIN = f"{TEX}/mountainside/mountainside"
SNOW = "Assets/Art/Houses/Textures/Plaster001_1K-JPG"
FIR = "Assets/Resources/RegionMap3D/AlpineFir"
ORIGINAL = "VastCore original mesh; Blender authoring in scripts/build-alpine-river-reach.py"
SCAN = "Poly Haven CC0 photogrammetry scan via Track A asset kit (scripts/asset_kit_batch.py, 7f1a1b7/9978082)"


# ---------------------------------------------------------------- the valley (Unity axes, metres)

def interp(table, z):
    """Piecewise smoothstep interpolation of (z, value...) control rows."""
    if z <= table[0][0]:
        return table[0][1:]
    for (z0, *a), (z1, *b) in zip(table, table[1:]):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            t = t * t * (3 - 2 * t)
            return [lerp(u, v, t) for u, v in zip(a, b)]
    return table[-1][1:]


# z, channel centre x, half width. Left edge stays ~3 m right of the trail near the camera; the right bank swings in.
CHANNEL = [(-60, 19, 15), (0, 16.2, 13.2), (20, 15.0, 12.0), (45, 10.5, 9.5), (75, 5.5, 7.5),
           (110, 1.0, 6.0), (160, -5.0, 5.5), (220, -12.0, 5.0), (300, -24.0, 5.0)]
TRAIL = [(-60, -3.4), (-12, -4.0), (0, -4.6), (10, -6.0), (22, -8.5), (35, -11.5), (50, -15.0), (70, -21.0),
         (95, -28.0), (140, -38.0)]


def channel(z):
    centre, half = interp(CHANNEL, z)
    return centre, half


def trail(z):
    return interp(TRAIL, z)[0]


def level(z):
    """Water level: still near the camera, a riffle step at 35-60 m, then a gentle gradient up the valley."""
    return 0.6 * smooth(35, 60, z) + 0.008 * max(0.0, z - 60)


def cliff_weight(z):
    return smooth(4, 18, z) * (1 - smooth(120, 160, z))


def n2(x, z, scale, seed):
    return noise(Vector((x * scale, z * scale, seed)))


def height(x, z):
    centre, half = channel(z)
    water = level(z)
    d = x - centre
    hummock = 0.32 * n2(x, z, 0.07, 3.1) + 0.12 * n2(x, z, 0.31, 7.7)
    if abs(d) <= half:
        u = (d + half) / (2 * half)
        depth = 0.95 * (1 - abs(2 * u - 1) ** 2.2) * lerp(0.75, 1.0, u)
        y = water - depth + 0.05 * n2(x, z, 0.5, 1.3)
    elif d < -half:
        e = -d - half
        y = water + 0.62 * smooth(0, 4.5, e) + 0.035 * max(0.0, e - 7) + 0.0016 * max(0.0, e - 7) ** 2
        y += hummock * smooth(2, 8, e) * (1 + 0.02 * e)
        offset = abs(x - trail(z))
        y -= 0.07 * (1 - smooth(0.35, 1.0, offset)) * (1 - smooth(40, 75, z))
    else:
        e = d - half
        k = cliff_weight(z)
        gentle = 0.5 * smooth(0, 5, e) + 0.05 * max(0.0, e - 5) + 0.0024 * max(0.0, e - 5) ** 2
        steep = 8.0 * smooth(0, 3.8, e) + 0.17 * max(0.0, e - 4) + 0.0032 * max(0.0, e - 4) ** 2
        y = water + lerp(gentle, steep, k) + hummock * smooth(2, 10, e) * (1 + 0.03 * e)
    # The valley turns behind a saddle, so the floor never ends in mid-air at the far edge.
    y += 52 * smooth(235, 320, z)
    return y


def slope(x, z, step=0.6):
    dx = (height(x + step, z) - height(x - step, z)) / (2 * step)
    dz = (height(x, z + step) - height(x, z - step)) / (2 * step)
    return math.sqrt(dx * dx + dz * dz)


def classify(x, z):
    """Authored material slot of the ground (grassScatter picks Meadow) and the RGB(+exposure) paint."""
    centre, half = channel(z)
    d = x - centre
    y = height(x, z)
    s = slope(x, z)
    patch = n2(x, z, 0.11, 5.5)
    if abs(d) <= half + 0.15:
        return "Riverbed", (0.06, 0.0, 0.94, 0.78)
    if d < -half:
        e = -d - half
        # Round 2: the trail narrows and fades into the meadow by 75 m instead of climbing the slope like a road.
        width = 0.95 * (1 - smooth(40, 75, z))
        if abs(x - trail(z)) < width:
            t = (1 - smooth(0.45 * width, width, abs(x - trail(z)))) * (1 - smooth(30, 75, z))
            return "Trail", (0.3 + 0.5 * t, 0.7 * (1 - t), 0.15 + 0.3 * t, 1.0)
        if e < 2.6:
            b = 1 - smooth(0.8, 2.6, e)
            return "Bank", (0.2, 0.8 - b * 0.6, 0.6 * b + 0.05, 1.0)
        forest = max(smooth(28, 48, e), 0.85 * smooth(110, 170, z)) * \
            (0.6 + 0.4 * smooth(-0.2, 0.3, n2(x, z, 0.02, 9.1)))
        rock = smooth(0.75, 1.1, s)
        # Round 2: steep ground shows soil, not the river cobble layer; the meadow mixes more bare loam.
        soil = 0.26 + 0.34 * smooth(0.05, 0.55, patch) + 0.4 * rock
        slot = "Meadow" if e < 70 and z < 140 and s < 0.6 else "Slope"
        return slot, (soil, 1.0 - rock * 0.7, 0.04, 1.0 - 0.72 * forest)
    e = d - half
    k = cliff_weight(z)
    if k > 0.4 and e < 4.5:
        return "Bank", (0.45, 0.15, 0.6, 0.7)
    forest = max(smooth(3, 14, e), 0.85 * smooth(110, 170, z)) * \
        (0.7 + 0.3 * smooth(-0.2, 0.3, n2(x, z, 0.02, 4.4)))
    rock = smooth(0.8, 1.2, s)
    return "Slope", (0.3 + 0.4 * rock, 1.0 - rock * 0.7, 0.05, 1.0 - 0.78 * forest)


def valley_terrain():
    xs = span(-200, -70, 5) + span(-70, -30, 1.5)[1:] + span(-30, 32, 0.5)[1:] + span(32, 70, 1.5)[1:] + \
        span(70, 220, 5)[1:]
    zs = span(-60, -15, 5) + span(-15, 52, 0.5)[1:] + span(52, 132, 1.5)[1:] + span(132, 320, 5)[1:]
    mesh = Mesh()
    width = len(xs)
    for z in zs:
        for x in xs:
            mesh.vertex((x, height(x, z), z))
            mesh.paint.append(classify(x, z)[1])
    for row in range(len(zs) - 1):
        for col in range(width - 1):
            a = row * width + col
            cx, cz = (xs[col] + xs[col + 1]) / 2, (zs[row] + zs[row + 1]) / 2
            mesh.face((a, a + width, a + width + 1, a + 1), classify(cx, cz)[0], shaded=True)
    return mesh


def river_surface():
    mesh = Mesh()
    zs = span(-60, 250, 1.0)
    across = 10
    rows = []
    for z in zs:
        centre, half = channel(z)
        row = []
        for i in range(across + 1):
            x = centre - half - 1.6 + (2 * half + 3.2) * i / across
            row.append(mesh.vertex((x, level(z), z)))
        rows.append(row)
    for a, b in zip(rows, rows[1:]):
        for i in range(across):
            mesh.face((a[i], b[i], b[i + 1], a[i + 1]), "RiverWater", shaded=True)
    return mesh


def ridge_height(r, angle):
    base = 18 + 640 * smooth(250, 1350, r)
    ridged = 1 - abs(noise(Vector((math.cos(angle) * r * 0.0021, math.sin(angle) * r * 0.0021, 2.6))))
    peaks = 1 - abs(noise(Vector((angle * 3.1, r * 0.0012, 6.4))))
    return base * (0.42 + 0.38 * ridged ** 2 + 0.3 * peaks ** 3)


def far_ridges():
    """An arc of distant ridges in front of the valley (geometry, not a backdrop photo), tucked under the valley edge."""
    mesh = Mesh()
    centre = (0.0, 110.0)
    angles = [math.radians(a) for a in span(-118, 118, 1.25)]
    radii = [250, 300, 370, 460, 570, 700, 850, 1020, 1200, 1400, 1620, 1850]
    grid = []
    for r in radii:
        row = []
        for a in angles:
            x, z = centre[0] + r * math.sin(a), centre[1] + r * math.cos(a)
            y = ridge_height(r, a)
            row.append(mesh.vertex((x, y, z)))
            snow = smooth(430, 560, y + 60 * noise(Vector((x * 0.004, z * 0.004, 1.9))))
            rock = smooth(230, 360, y) * (1 - snow)
            mesh.paint.append((rock, (1 - rock) * (1 - snow), snow, lerp(0.18, 1.0, max(rock, snow))))
        grid.append(row)
    for inner, outer in zip(grid, grid[1:]):
        for i in range(len(angles) - 1):
            mesh.face((inner[i], outer[i], outer[i + 1], inner[i + 1]), "FarRidge", shaded=True)
    return mesh


# ---------------------------------------------------------------- materials of the shared assets

def scan_surface(slot, folder, tint="#D2D0C8", smoothness=0.2, strength=0.9):
    """A Track A scan's PBR set (colour, NormalGL, packed ARM) from Assets/Art/Textures/NAT/<folder>."""
    files = sorted(p.name for p in (ROOT / TEX / folder).iterdir() if p.suffix.lower() in (".jpg", ".png"))
    pick = lambda *keys: next(f"{TEX}/{folder}/{n}" for n in files if any(k in n for k in keys))
    result = surface(slot, tint, pick("_diff_", "_Color"), pick("_nor_gl_", "_NormalGL"), pick("_arm"),
                     1.0, smoothness, strength)
    result["packed"] = True
    return result


ROCKS = {
    "lichen_granite_boulder": ("nat_scan_boulder", "DS011_Baked_namaqualand_boulder_04", "namaqualand_boulder_04"),
    "craggy_weathered_boulder": ("nat_scan_boulder", "DS011_Baked_boulder_01", "boulder_01"),
    "mossy_rock_group": ("nat_scan_boulder", "DS011_Baked_rock_moss_set_02", "rock_moss_set_02"),
    "wave_cut_shore_rock": ("nat_scan_coast_rock", "DS011_Baked_coast_rocks_05", "coast_rocks_05"),
    "continuous_coastal_wall": ("nat_scan_cliff_face", "DS011_Baked_coastal_cliff_01", "coastal_cliff_01"),
    "mossy_layered_face": ("nat_scan_cliff_face", "DS011_Baked_rock_face_02", "rock_face_02"),
    "mountainside_buttress": ("nat_scan_cliff_face", "DS011_Baked_mountainside", "mountainside"),
    "upright_sedimentary_wall": ("nat_scan_cliff_face", "DS011_Baked_rock_face_01", "rock_face_01"),
    "granite_tor_outcrop": ("nat_scan_outcrop", "DS011_Baked_namaqualand_cliff_01", "namaqualand_cliff_01"),
}
# Round 2: cool multipliers so the warm scan albedos read as the target's grey granite (tint only; no new textures).
ROCK_TINT = {"coastal_cliff_01": "#A9B1B6", "coast_rocks_05": "#B4BCC0", "mountainside": "#C2C6C8",
             "namaqualand_boulder_04": "#A8B2B8", "boulder_01": "#B9BEC0", "namaqualand_cliff_01": "#B0B8BC",
             "rock_face_01": "#B8BEC0", "rock_face_02": "#C0C4C2", "rock_moss_set_02": "#C8CCC4"}


def rock(name, kind, x, z, *, yaw, scale, sink, role="cluster", y=None):
    folder, slot, texture = ROCKS[kind]
    stem = f"{NAT}/{folder}/{folder}__{kind}"
    base = height(x, z) if y is None else y
    return part(name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, base - sink, z), yaw=yaw,
                scale=scale, materials=[scan_surface(slot, texture, ROCK_TINT.get(texture, "#D2D0C8"))], source=SCAN,
                lod0_height=0.05)


PEBBLES = {
    "waterline_cobbles": ("DS011_Baked_ganges_river_pebbles", "ganges_river_pebbles", "#C9C5B8"),
    "dry_trail_pebbles": ("DS011_Baked_dry_river_pebbles", "dry_river_pebbles", "#CFC8B6"),
}


def pebbles(name, kind, x, z, yaw, scale, role="cluster", sink=0.03):
    slot, texture, tint = PEBBLES[kind]
    stem = f"{NAT}/nat_river_pebble_patch/nat_river_pebble_patch__{kind}"
    return part(name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, height(x, z) - sink, z),
                yaw=yaw, scale=scale, materials=[scan_surface(slot, texture, tint, 0.22, 0.85)], source=SCAN,
                lod0_height=0.06)


FIR_MATERIALS = [
    surface("DS011_Baked_fir_sapling_medium_branches", "#A39A8C", f"{FIR}/FirBranches_Color.jpg",
            f"{FIR}/FirBranches_NormalGL.jpg", "", 1.0, 0.16, 0.8),
    dict(slot="DS011_Baked_fir_sapling_medium_twigs", tint="#9FAE8C", color=f"{FIR}/FirTwigs_Color.png",
         cutoff=0.42, smoothness=0.14),
]


def fir(name, x, z, scale, yaw):
    stem = f"{NAT}/nat_riparian_fir/nat_riparian_fir__alpine_fir"
    ground = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (0.8, 0), (-0.8, 0), (0, 0.8), (0, -0.8)))
    return part(name, "context", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, ground - 0.25, z),
                yaw=yaw, scale=scale, materials=FIR_MATERIALS,
                foliage=["DS011_Baked_fir_sapling_medium_twigs"],
                source="Poly Haven Fir Sapling Medium (CC0) via Track A2 kit (9978082); uniform scale only",
                lod0_height=0.16)


GRASS_MATERIALS = [dict(slot="Leaf", tint="#7C8450", smoothness=0.24), dict(slot="Stem", tint="#918B58", smoothness=0.25),
                   dict(slot="Seed", tint="#AD9C66", smoothness=0.15), dict(slot="*", tint="#7A8250", smoothness=0.21)]


def tussock(name, kind, x, z, yaw, scale):
    stem = f"{NAT}/nat_grass_tussock/nat_grass_tussock__{kind}"
    return part(name, "cover", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, height(x, z) - 0.04, z),
                yaw=yaw, scale=scale, materials=GRASS_MATERIALS,
                source="VastCore grass tussock kit (scripts/blender/build_grass_tussocks.py), reused from RiverGravelBar",
                lod0_height=0.05)


def shrub(name, kind, x, z, yaw, scale, tint="#6E7E4E"):
    stem = f"{NAT}/nat_meadow_shrub/nat_meadow_shrub__{kind}"
    return part(name, "context", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, height(x, z) - 0.05, z),
                yaw=yaw, scale=scale, materials=[dict(slot="*", tint=tint, smoothness=0.25)],
                source="VastCore meadow shrub kit, reused from RiverGravelBar")


# ---------------------------------------------------------------- placement

def bank_point(z, side, inset):
    centre, half = channel(z)
    return centre + side * (half + inset)


def cliff_yaw(z):
    """Yaw that turns a scan wall (face +Z at yaw 0) to the river along the right bank."""
    dz = 1.0
    dx = bank_point(z + dz, 1, 0) - bank_point(z - dz, 1, 0)
    tx, tz = dx / (2 * dz), 1.0
    length = math.hypot(tx, tz)
    tx, tz = tx / length, tz / length
    return math.degrees(math.atan2(-tz, tx))


def place(rng):
    parts = []
    # Hero boulders at the left water's edge (target: two stacked slabs and a flat rock in the shallows).
    parts.append(rock("Hero slab, front", "lichen_granite_boulder", -0.4, 4.4, yaw=28, scale=1.2, sink=0.62,
                      role="landmark"))
    parts.append(rock("Hero slab, behind", "wave_cut_shore_rock", 0.9, 7.6, yaw=-12, scale=1.22, sink=0.18,
                      role="landmark"))
    parts.append(rock("Flat rock in the shallows", "wave_cut_shore_rock", 6.2, 6.9, yaw=74, scale=0.92, sink=0.42,
                      role="landmark", y=level(6.9)))
    parts.append(rock("Boulder beside the hero slabs", "craggy_weathered_boulder", 2.4, 2.2, yaw=140, scale=0.62,
                      sink=0.24))
    # Continuous left-bank rock shelf upstream: mossy groups overlapped and rotated, never stretched.
    for i, (z, inset, yaw, scale) in enumerate(((13.5, 0.4, 96, 0.95), (19.0, 0.9, 81, 0.82), (25.5, 0.2, 104, 1.05),
                                                (33.0, 0.6, 88, 0.9), (41.0, 0.3, 99, 1.0))):
        x = bank_point(z, -1, inset)
        parts.append(rock(f"Left-bank mossy shelf {i + 1}", "mossy_rock_group", x, z, yaw=yaw, scale=scale,
                          sink=0.35, y=max(height(x, z), level(z) + 0.1)))
    # Boulders in the stream and the riffle line (white water itself is a Track A residual).
    stream = [(9.5, 17, 0.78), (12.6, 9.5, 0.58), (6.8, 23.5, 0.66), (14.2, 29, 0.9), (9.0, 36, 0.72),
              (17.5, 39, 1.0), (4.5, 44, 0.85), (11.5, 47, 0.95), (7.8, 49.5, 0.7), (15.0, 50.5, 0.8),
              (2.5, 52, 0.65), (9.2, 55, 0.9), (5.0, 61, 0.8), (1.5, 66, 0.7), (7.5, 70, 0.85)]
    for i, (x, z, scale) in enumerate(stream):
        kind = "lichen_granite_boulder" if i % 3 == 1 else "craggy_weathered_boulder"
        bed = height(x, z)
        parts.append(rock(f"Stream boulder {i + 1}", kind, x, z, yaw=rng.uniform(0, 360), scale=scale,
                          sink=0.15 if kind == "craggy_weathered_boulder" else 0.45, y=bed))
    # Right bank: stacked scan cliff modules following the bank, with a buttress and tor between them.
    # Round 2: the long coastal wall read as one flat-topped retaining wall. Alternate jointed buttresses and
    # upright walls with varied scale, yaw and footing, then a stepped second tier and tors on the rim.
    sequence = [("mountainside_buttress", 0.86, 15, 0.0), ("upright_sedimentary_wall", 1.12, 22, -0.4),
                ("continuous_coastal_wall", 0.62, 31, 0.3), ("mountainside_buttress", 0.95, 40, -0.2),
                ("upright_sedimentary_wall", 1.0, 47, 0.2), ("mountainside_buttress", 0.8, 55, 0.0),
                ("continuous_coastal_wall", 0.58, 65, 0.4), ("upright_sedimentary_wall", 0.94, 74, -0.3),
                ("mountainside_buttress", 0.78, 82, 0.1), ("continuous_coastal_wall", 0.55, 93, 0.0),
                ("mountainside_buttress", 0.72, 104, -0.2), ("upright_sedimentary_wall", 0.9, 113, 0.2)]
    for i, (kind, scale, z, drop) in enumerate(sequence):
        x = bank_point(z, 1, 1.2 if kind == "continuous_coastal_wall" else 0.7)
        parts.append(rock(f"Right-bank cliff {i + 1}", kind, x, z, yaw=cliff_yaw(z) + rng.uniform(-11, 11),
                          scale=scale, sink=0.7 + drop, role="landmark", y=level(z)))
    for i, (z, scale) in enumerate(((19, 0.8), (36, 0.7), (52, 0.85), (70, 0.72), (88, 0.78))):
        x = bank_point(z, 1, 4.6)
        parts.append(rock(f"Cliff second tier {i + 1}", "upright_sedimentary_wall", x, z,
                          yaw=cliff_yaw(z) + rng.uniform(-14, 14), scale=scale, sink=2.4, role="landmark",
                          y=level(z) + 7.2))
    for i, z in enumerate((27, 61, 96)):
        x = bank_point(z, 1, 7.5)
        parts.append(rock(f"Cliff-top tor {i + 1}", "granite_tor_outcrop", x, z, yaw=cliff_yaw(z) + 180, scale=0.95,
                          sink=1.0, role="landmark"))
    # Cobbles along the waterline (half of them under the clear water) and pebbles on the trail.
    for i, z in enumerate(span(-6, 30, 1.7)):
        x = bank_point(z, -1, rng.uniform(-1.9, 1.2))
        if abs(x + 0.4) < 1.6 and abs(z - 4.4) < 1.8:
            continue
        parts.append(pebbles(f"Waterline cobbles {i + 1}", "waterline_cobbles", x, z, rng.uniform(0, 360),
                             rng.uniform(0.85, 1.15)))
    for i, z in enumerate(span(-8, 34, 2.1)):
        x = trail(z) + rng.uniform(-0.6, 0.6)
        parts.append(pebbles(f"Trail pebbles {i + 1}", "dry_trail_pebbles", x, z, rng.uniform(0, 360),
                             rng.uniform(0.7, 0.95), sink=0.05))
    # Tussocks hugging the hero rocks and the bank (the meadow itself is grassScatter).
    tufts = [(-1.9, 3.2), (0.9, 3.0), (-2.2, 5.6), (1.9, 5.4), (2.6, 7.0), (-0.8, 9.1), (2.0, 9.6), (3.1, 4.4),
             (3.6, 11.5), (-1.0, 12.6), (3.4, 16.0), (1.2, 20.5)]
    for i, (x, z) in enumerate(tufts):
        kind = ("seeded_tall_grass", "lush_meadow_clump", "trailside_short_tuft")[i % 3]
        parts.append(tussock(f"Bank tussock {i + 1}", kind, x, z, rng.uniform(0, 360), rng.uniform(0.75, 1.1)))
    # Broadleaf shrubs on the meadow and the bank.
    for i, (x, z, s) in enumerate(((-3.6, 21.5, 1.9), (-1.2, 27.5, 1.5), (-7.5, 39, 1.7), (-0.5, 43, 1.4),
                                   (-9.0, 55, 1.6), (2.5, 31.5, 1.2))):
        kind = "leafy_hedge_shrub" if i % 2 == 0 else "windswept_low_bush"
        parts.append(shrub(f"Meadow shrub {i + 1}", kind, x, z, rng.uniform(0, 360), s))
    # Firs: the big ones on the left like the target, the cliff top, then both valley sides up to the saddle.
    firs = [(-13.5, 15.5, 3.0), (-17.5, 8.0, 2.6), (-10.0, 30.5, 2.4), (-21.0, 25.0, 2.8), (-26.0, 39.0, 2.7),
            (-15.5, 47.0, 2.5), (-30.0, 18.0, 2.9)]
    for _ in range(46):
        z = rng.uniform(12, 150)
        e = rng.uniform(22, 95)
        firs.append((bank_point(z, -1, e), z, rng.uniform(2.2, 3.1)))
    for _ in range(54):
        z = rng.uniform(14, 170)
        e = rng.uniform(5.5, 70)
        firs.append((bank_point(z, 1, e), z, rng.uniform(2.2, 3.2)))
    for _ in range(40):
        z = rng.uniform(150, 300)
        side = rng.choice((-1, 1))
        firs.append((bank_point(z, side, rng.uniform(10, 90)), z, rng.uniform(2.4, 3.2)))
    for i, (x, z, s) in enumerate(firs):
        parts.append(fir(f"Fir {i + 1}", x, z, s, rng.uniform(0, 360)))
    return parts


def build(folder):
    rng = random.Random(9907)
    valley_terrain().export(folder, "ValleyTerrain")
    river_surface().export(folder, "RiverSurface")
    ridges = far_ridges()
    ridges.export(folder, "FarRidges")

    ground_layers = [
        rc.ambient("Soil", LOAM, "#A69983", 0.62, smoothness=0.12, strength=0.7),
        rc.ambient("Turf", TURF, "#9C9466", 0.55, smoothness=0.13, strength=0.7),
        rc.surface("Cobble", "#C8C3B4", f"{COBBLE}_Color.jpg", f"{COBBLE}_NormalGL.jpg", f"{COBBLE}_Roughness.png",
                   0.48, 0.22, 0.9),
    ]
    ridge_layers = [
        rc.surface("Rock", "#B4B2AE", f"{MOUNTAIN}_diff_2k.jpg", f"{MOUNTAIN}_nor_gl_2k.jpg",
                   f"{MOUNTAIN}_rough_2k.jpg", 0.012, 0.15, 0.9),
        rc.ambient("Forest", TURF, "#4F5C38", 0.02, smoothness=0.1, strength=0.5),
        rc.surface("Snow", "#E2E7EC", f"{SNOW}_Color.jpg", f"{SNOW}_NormalGL.jpg", "", 0.03, 0.35, 0.3),
    ]
    parts = [
        part("Valley floor, trail, banks and slopes to the saddle", "terrain", "ValleyTerrain.fbx",
             materials=[rc.ambient("Meadow", TURF, "#A6A16C", 0.55)], ground_layers=ground_layers),
        part("Clear river with riffle step", "water", "RiverSurface.fbx",
             materials=[dict(slot="RiverWater", tint="#3E5C57", smoothness=0.46, opacity=0.3, normalStrength=0.34,
                             normal=f"{TEX}/coastal_water/CoastalRipples_Normal.png")],
             source="VastCore original water surface; existing project CoastalRipples normal (as RiverGravelBar)"),
        part("Far snow ridges", "context", "FarRidges.fbx", ground_layers=ridge_layers,
             source=ORIGINAL + " (distant ridge geometry, no photo backdrop)"),
    ]
    parts += place(rng)

    avoid = [dict(points=[-2.4, 2.4, 1.8, 2.2, 2.2, 6.2, -2.2, 6.4]),
             dict(points=[-1.4, 6.2, 3.4, 6.0, 3.4, 9.4, -1.4, 9.4])]
    grass = [dict(name="Left-bank meadow", area=[-70, -14, 1.6, -14, 1.2, 10, -1.2, 30, -6, 60, -20, 100, -70, 100],
                  avoid=avoid, slots=["Meadow"], spacing=1.0, nearSpacing=0.34, nearReach=0,
                  height=[0.2, 0.46], coverage=[0.32, 0.82], minNormalY=0.72, routeClearance=0.5, accent=0.16,
                  tint="#CFCB8E", seed=11,
                  source="RegionGrasslandCover meadow via RegionPackageGrassScatter on the terrain's Meadow slot; "
                         "nearReach 0 because the near atlas clumps render black on this package (Track B residual)")]

    walk = [(trail(z) + 0.35, z) for z in span(-4, 44, 4)]
    eye = (-2.6, height(-2.6, -1.8) + 1.66, -1.8)
    views = [view("ground", eye, (6.0, 1.1, 40.0), 52),
             view("overview", (-38, 40, -46), (6, 2, 60), 55)]
    layout = dict(label="高山渓流の河岸（Track C）",
                  reference="D:/AI-Runs/VastCore/environment-packages/AlpineRiver/target.png",
                  views=views, walk=[{"values": [round(x, 3), 0, round(z, 3)]} for x, z in walk],
                  parts=parts, farClip=2600,
                  atmosphere=dict(cloudCover=0.36, fogDensity=0.00055),
                  grassScatter=grass)
    write_json(folder / "layout.json", layout)
    source_manifests(folder, parts)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    options.output.mkdir(parents=True, exist_ok=True)
    build(options.output)


if __name__ == "__main__":
    main()
