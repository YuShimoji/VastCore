"""Author the Alpine River Reach terrain and water meshes and its layout.json with Blender (Track C, no C#).

blender -b -t 4 --python scripts/build-alpine-river-reach.py -- --output Assets/Art/EnvironmentPackages/AlpineRiverReach
A 30 m eye-level view up a clear mountain river (target D:/AI-Runs/VastCore/environment-packages/AlpineRiverReach/target.png):
the left-bank trail and meadow, layered scan boulders at the water's edge, the shallow cobble margin seen through the
water, the stacked scan cliff on the right bank with firs on top, and the valley curving behind wooded spurs to snow ridges.
The script writes only the two VastCore meshes (valley terrain, river surface), the far ridge arc and layout.json;
every rock, pebble patch, tree and shrub is an existing shared asset under Assets/Art/Models/NAT placed by the
common RegionEnvironmentPackageMenu (no package-specific C# or shader).
"""

import argparse
import importlib.util
import json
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
SEARSIA = f"{TEX}/searsia_lucida/searsia_lucida"
ORIGINAL = "VastCore original mesh; Blender authoring in scripts/build-alpine-river-reach.py"
SCAN = "Poly Haven CC0 photogrammetry scan via Track A asset kit (scripts/asset_kit_batch.py, 7f1a1b7/9978082)"
ANGULAR_GRAVEL = "Poly Haven rock_moss_set_01 and ambientCG Rock046L (CC0); Track A ground transition kit"
GRAVEL_EDGE = "Assets/Art/Textures/DEC/ground_014_angular_gravel_edge/ground_014_angular_gravel_edge"
GRAVEL_ROCKFOOT = "Assets/Art/Textures/DEC/ground_014_angular_gravel_rockfoot/ground_014_angular_gravel_rockfoot"
TARGET = "D:/AI-Runs/VastCore/environment-packages/AlpineRiverReach/target.png"

model_sources = json.loads((ROOT / "Assets/Art/Models/model-source.json").read_text(encoding="utf-8"))
A4_PARTS = {
    entry["layoutPart"]["name"]: entry["layoutPart"]
    for entry in model_sources["files"]
    if entry["fbx"].startswith(("NAT/nat_granite_slab/", "NAT/nat_alpine_conifer/")) and "layoutPart" in entry
}
GROUND_KIT_PARTS = {
    entry["layoutPart"]["name"]: entry["layoutPart"]
    for entry in model_sources["files"]
    if entry["fbx"].startswith("NAT/nat_angular_gravel/") and "layoutPart" in entry
}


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


# z, channel centre x, half width. Curves behind the wooded right-bank spur past 115 m so no gravel channel climbs a far hill.
CHANNEL = [
    (-60, 19.0, 15.0),
    (0, 16.0, 13.0),
    (20, 14.8, 11.8),
    (45, 11.5, 9.2),
    (75, 10.6, 7.2),
    (105, 13.8, 5.4),
    (140, 27.5, 4.3),
    (180, 56.0, 3.6),
    (230, 92.0, 3.0),
]
TRAIL = [
    (-60, -3.4),
    (-12, -3.9),
    (0, -4.3),
    (10, -5.6),
    (22, -7.8),
    (35, -10.4),
    (50, -13.6),
    (70, -17.5),
    (95, -22.0),
    (140, -28.0),
]

STREAM_BOULDERS = [
    (9.5, 17.0, 0.78), (12.8, 9.8, 0.58), (7.4, 23.5, 0.66), (15.4, 29.0, 0.92), (10.2, 35.5, 0.74),
    (18.2, 33.0, 0.98), (6.4, 44.5, 0.85), (12.4, 47.5, 0.95), (9.0, 50.5, 0.72), (16.2, 51.5, 0.82),
    (5.2, 54.0, 0.68), (11.2, 57.5, 0.90), (8.2, 63.0, 0.80), (6.0, 68.5, 0.72), (11.5, 74.0, 0.86),
    (9.8, 86.0, 0.82), (13.2, 93.0, 0.88),
]

# The deposits widen where the cliff ribs and toe rocks interrupt the flow.
CLIFF_DEPOSITS = [(12.3, 2.7), (17.2, 1.8), (24.0, 3.0), (32.8, 2.5), (42.8, 3.3), (58.4, 3.2)]


def bell(delta, radius):
    t = delta / radius
    return math.exp(-t * t)


def channel(z):
    centre, half = interp(CHANNEL, z)
    return centre, half


def trail(z):
    return interp(TRAIL, z)[0]


def level(z):
    """Water level: calm glide near the camera, cascade step at 25-37 m, main riffle at 46-68 m, upper rapid at 82-108 m."""
    return (
        0.22 * smooth(24, 37, z)
        + 0.56 * smooth(45, 68, z)
        + 0.48 * smooth(80, 108, z)
        + 0.011 * max(0.0, z - 108)
    )


def cliff_weight(z):
    return smooth(4, 18, z) * (1 - smooth(108, 148, z))


def n2(x, z, scale, seed):
    return noise(Vector((x * scale, z * scale, seed)))


def height(x, z):
    centre, half = channel(z)
    water = level(z)
    d = x - centre
    hummock = 0.34 * n2(x, z, 0.07, 3.1) + 0.13 * n2(x, z, 0.31, 7.7)
    bend_fade = 1.0 - smooth(160, 195, z)
    if abs(d) <= half and bend_fade > 0.01:
        u = (d + half) / (2 * half)
        # Left margin (u < 0.28) stays 0.07-0.32 m shallow so submerged cobbles refract clearly; main thalweg reaches ~1.18 m.
        shallow_shelf = 0.06 + 0.26 * smooth(0.02, 0.28, u)
        deep_channel = 0.92 * smooth(0.24, 0.58, u) * (1.0 - 0.65 * smooth(0.84, 1.0, u))
        riffle_shoal = 1.0 - 0.28 * max(bell(z - 56, 10.0), bell(z - 94, 10.0))
        depth = (shallow_shelf + deep_channel * riffle_shoal) * bend_fade
        y = water - depth + 0.045 * n2(x, z, 0.52, 1.3)
    elif d < -half:
        e = -d - half
        y = water + 0.58 * smooth(0, 4.2, e) + 0.042 * max(0.0, e - 5.5) + 0.0017 * max(0.0, e - 6.0) ** 2
        y += hummock * smooth(1.6, 7.5, e) * (1 + 0.022 * e)
        offset = abs(x - trail(z))
        y -= 0.075 * (1 - smooth(0.35, 1.05, offset)) * (1 - smooth(42, 76, z))
    else:
        e = max(0.0, d - half)
        k = cliff_weight(z)
        e_cliff = max(0.0, e - 2.6)
        gentle = 0.65 * smooth(0, 5.5, e) + 0.065 * max(0.0, e - 5.0) + 0.0022 * max(0.0, e - 5.0) ** 2
        steep = (
            0.42 * smooth(0, 2.6, e)
            + 6.6 * smooth(0, 4.2, e_cliff)
            + 0.19 * max(0.0, e_cliff - 4.2)
            + 0.0030 * max(0.0, e_cliff - 4.2) ** 2
        )
        y = water + lerp(gentle, steep, k) + hummock * smooth(2, 10, e) * (1 + 0.03 * e)

    # Interlocking wooded spurs frame a low V-shaped alpine valley floor instead of a tall flat green wall.
    notch = abs(x - 16.0)
    spur_left = 18.0 * smooth(135, 235, z) * smooth(-8.0, -58.0, x - 14.0)
    spur_right = 16.0 * smooth(120, 210, z) * smooth(6.0, 52.0, x - 12.0)
    far_floor = (9.5 + 0.18 * notch) * smooth(185, 315, z)
    y += spur_left + spur_right + far_floor
    return y


def slope(x, z, step=0.6):
    dx = (height(x + step, z) - height(x - step, z)) / (2 * step)
    dz = (height(x, z + step) - height(x, z - step)) / (2 * step)
    return math.sqrt(dx * dx + dz * dz)


def base_ground(x, z):
    """The valley's material slots and paint before local sediment."""
    centre, half = channel(z)
    d = x - centre
    s = slope(x, z)
    patch = n2(x, z, 0.12, 5.5)
    fine = n2(x, z, 0.42, 12.3)
    if z < 172 and abs(d) <= half + 0.22:
        return "Riverbed", (0.08, 0.0, 0.92, 0.84)
    if d < -half:
        e = -d - half
        width = 0.84 * (1 - smooth(42, 76, z))
        if abs(x - trail(z)) < width:
            t = (1 - smooth(0.42 * width, width, abs(x - trail(z)))) * (1 - smooth(32, 76, z))
            return "Trail", (0.36 + 0.42 * t, 0.52 * (1 - t), 0.22 + 0.34 * t, 0.96)
        if z < 165 and e < 1.05:
            b = 1 - smooth(0.20, 1.05, e)
            return "Bank", (0.28 + 0.12 * fine, 0.62 * (1 - b), 0.68 * b + 0.10, 0.96)
        forest = max(smooth(26, 48, e), 0.88 * smooth(115, 185, z)) * (
            0.62 + 0.38 * smooth(-0.2, 0.3, n2(x, z, 0.02, 9.1))
        )
        rock = smooth(0.68, 1.08, s)
        soil = 0.36 + 0.38 * smooth(-0.05, 0.48, patch) + 0.36 * rock
        cobble = 0.06 + 0.14 * smooth(0.25, 0.65, fine) * (1 - smooth(6.0, 22.0, e))
        slot = "Meadow" if e < 76 and z < 145 and s < 0.72 else "Slope"
        return slot, (soil, max(0.08, 0.92 - soil * 0.55 - rock * 0.5), cobble, 1.0 - 0.72 * forest)
    e = max(0.0, d - half)
    k = cliff_weight(z)
    if z < 165 and k > 0.35 and e < 3.6:
        return "Bank", (0.46, 0.12, 0.62, 0.68)
    forest = max(smooth(3.2, 12.0, e), 0.88 * smooth(105, 175, z)) * (
        0.72 + 0.28 * smooth(-0.2, 0.3, n2(x, z, 0.02, 4.4))
    )
    rock = smooth(1.05, 1.65, s)
    return "Slope", (0.24 + 0.32 * rock, max(0.22, 0.90 - rock * 0.60), 0.04, 1.0 - 0.76 * forest)


def classify(x, z):
    """Preserve the valley grid and feather sediment through its existing Height Blend layers."""
    slot, paint = base_ground(x, z)
    if slot in ("Meadow", "Trail", "Bank") and -5.2 < x < 3.5 and -2.0 < z < 11.0:
        # Interlocking pockets at the slab feet leave grass between the rocks and the trail.
        apron = max(bell(x + 0.76, 2.03) * bell(z - 3.40, 2.20),
                    bell(x + 1.78, 1.23) * bell(z - 4.92, 1.4),
                    0.88 * bell(x - 0.77, 1.27) * bell(z - 5.1, 2.02))
        apron = smooth(0.13, 0.78, apron + 0.13 * n2(x, z, 1.2, 4.2))
        trail_edge = 0.52 * bell(x - trail(z) - 0.87, 0.42) * bell(z - 4.4, 4.0)
        sediment = max(apron, trail_edge)
        if sediment > 0:
            stone = lerp(0.32, 0.73, apron) + 0.14 * n2(x, z, 2.9, 4.4)
            deposit = (1.0 - stone, 0.0, stone, lerp(0.98, 0.91, apron))
            # Grass still uses the original scatter and seed. Only the slab apron is a non-meadow surface.
            if slot == "Meadow" and apron > 0.54:
                slot = "RockApron"
            paint = tuple(lerp(a, b, sediment) for a, b in zip(paint, deposit))
    elif slot == "Bank" and 6.0 < z < 65.0:
        shore = bank_point(z, 1, 0)
        if shore < x < shore + 3.6:
            pockets = max(bell(z - center, radius) for center, radius in CLIFF_DEPOSITS)
            toe = bell(x - shore - 1.02, 0.96) * pockets
            amount = toe * (0.74 + 0.24 * n2(x, z, 1.0, 6.4))
            paint = tuple(lerp(a, b, amount) for a, b in zip(paint, (0.27, 0.04, 0.80, 0.87)))
    return slot, paint


def valley_terrain():
    xs = (
        span(-200, -70, 5)
        + span(-70, -30, 1.5)[1:]
        + span(-30, 34, 0.5)[1:]
        + span(34, 76, 1.5)[1:]
        + span(76, 220, 5)[1:]
    )
    zs = (
        span(-60, -15, 5)
        + span(-15, 56, 0.5)[1:]
        + span(56, 140, 1.5)[1:]
        + span(140, 320, 5)[1:]
    )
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


def rapid_at(x, z, side):
    """0..1 whitewater intensity for Vastcore/RegionAlpineWater (TEXCOORD0.y)."""
    cascade_right = 0.88 * bell(z - 31.0, 6.2) * smooth(-0.05, 0.45, side)
    main_riffle = 0.94 * bell(z - 56.0, 10.5)
    upper_rapid = 0.86 * bell(z - 94.0, 12.0)
    wake = 0.0
    for bx, bz, bscale in [(5.4, 6.6, 0.95)] + STREAM_BOULDERS:
        dist2 = (x - bx) ** 2 + ((z - bz) * 0.75) ** 2
        wake = max(wake, 0.68 * math.exp(-dist2 / max(1.4, 3.2 * bscale)))
    base = 0.08 + 0.10 * smooth(14.0, 28.0, z)
    return min(1.0, max(base, cascade_right, main_riffle, upper_rapid, wake))


def river_surface():
    mesh = Mesh()
    zs = span(-45, 76, 0.6) + span(76, 172, 1.5)[1:]
    across = 14
    rows = []
    uv_rows = []
    for z in zs:
        centre, half = channel(z)
        row = []
        uv_row = []
        for i in range(across + 1):
            side = -1.0 + 2.0 * i / across
            x = centre + side * (half + 1.1)
            row.append(mesh.vertex((x, level(z), z)))
            uv_row.append((round(side, 4), round(rapid_at(x, z, side), 4)))
        rows.append(row)
        uv_rows.append(uv_row)
    for (a, b), (ua, ub) in zip(zip(rows, rows[1:]), zip(uv_rows, uv_rows[1:])):
        for i in range(across):
            mesh.face(
                (a[i], b[i], b[i + 1], a[i + 1]),
                "RiverWater",
                uv=[ua[i], ub[i], ub[i + 1], ua[i + 1]],
                shaded=True,
            )
    return mesh


def ridge_height(r, angle):
    deg = math.degrees(angle)
    rise = smooth(235, 1380, r)
    # Classic twin alpine peaks at ~15 deg elevation so generous blue sky & cumulus clouds remain above the summits.
    left_peak = 315.0 * math.exp(-((deg + 15.0) / 13.5) ** 2) * smooth(420, 1250, r)
    right_peak = 295.0 * math.exp(-((deg - 19.0) / 15.0) ** 2) * smooth(450, 1300, r)
    far_pass_peak = 225.0 * math.exp(-((deg - 1.5) / 12.5) ** 2) * smooth(1150, 1800, r)
    flank = (105.0 + 185.0 * smooth(18.0, 58.0, abs(deg - 1.5))) * rise
    ridged = 1.0 - abs(noise(Vector((math.cos(angle) * r * 0.0026, math.sin(angle) * r * 0.0026, 2.6))))
    ribs = 1.0 - abs(noise(Vector((angle * 6.4, r * 0.0022, 6.4))))
    carve = 0.70 + 0.24 * ridged ** 2 + 0.20 * ribs ** 3
    skirt = lerp(-8.0, 16.0, smooth(230, 290, r))
    return skirt + (flank + left_peak + right_peak + far_pass_peak) * carve


def far_ridges():
    """An arc of distant alpine ridges (3D geometry, no backdrop photo) intersecting cleanly beneath the far valley floor."""
    mesh = Mesh()
    centre = (16.0, 70.0)
    angles = [math.radians(a) for a in span(-118, 118, 0.8)]
    radii = span(230, 530, 30) + span(580, 1850, 55)
    grid = []
    for r in radii:
        row = []
        for a in angles:
            x, z = centre[0] + r * math.sin(a), centre[1] + r * math.cos(a)
            y = ridge_height(r, a)
            row.append(mesh.vertex((x, y, z)))
            gully = noise(Vector((a * 14.0 + r * 0.0022, y * 0.009, 4.2)))
            fine_gully = noise(Vector((x * 0.0085, z * 0.0085, 1.9)))
            # Narrow snow couloirs in gullies and upper ledges so dark-grey alpine granite ribs dominate the peaks.
            couloir = smooth(0.16, 0.44, 0.65 * gully + 0.35 * fine_gully)
            snow = smooth(195, 330, y + 45 * fine_gully) * couloir * 0.88
            rock = smooth(85, 165, y + 25 * gully) * (1.0 - snow)
            forest = (1.0 - rock) * (1.0 - snow)
            exposure = lerp(0.32, 0.98, max(rock * 0.88, snow))
            mesh.paint.append((rock, forest, snow, exposure))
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
    "angular_rock_slab": ("nat_scan_boulder", "DS011_Baked_rock_moss_set_01", "rock_moss_set_01"),
    "low_waterline_slab": ("nat_scan_boulder", "DS011_Baked_rock_moss_set_01", "rock_moss_set_01"),
    "jointed_rock_wall": ("nat_scan_cliff_face", "DS011_Baked_coastal_cliff_02", "coastal_cliff_02"),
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
ROCK_TINT = {
    "rock_moss_set_01": "#8E9EB2",
    "coastal_cliff_02": "#CFD6DC",
    "coastal_cliff_01": "#BCC4CA",
    "coast_rocks_05": "#BCC4CA",
    "mountainside": "#C8D0D8",
    "namaqualand_boulder_04": "#94A2AE",
    "boulder_01": "#BCC4C8",
    "namaqualand_cliff_01": "#C0C8CE",
    "rock_face_01": "#C6CED4",
    "rock_face_02": "#C8D0CC",
    "rock_moss_set_02": "#B4BEB6",
}


def rock(name, kind, x, z, *, yaw, scale, sink, role="cluster", y=None, detail=(0.45, 0.45, 22.0)):
    base = height(x, z) if y is None else y
    if kind in A4_PARTS:
        asset = A4_PARTS[kind]
        material = dict(asset["materials"][0], tint="#999FA3", smoothness=0.22, normalStrength=0.95)
        result = part(name, role, asset["asset"], lod1=asset["lod1"], position=(x, base - sink, z), yaw=yaw,
                      scale=scale, materials=[material], lod0_height=0.05,
                      source=f"{asset['source']} and ambientCG Rock046L (CC0); Track A-4")
    else:
        folder, slot, texture = ROCKS[kind]
        stem = f"{NAT}/{folder}/{folder}__{kind}"
        material = scan_surface(slot, texture, ROCK_TINT.get(texture, "#D2D0C8"), 0.22, 0.95)
        result = part(name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, base - sink, z), yaw=yaw,
                      scale=scale, materials=[material], source=SCAN, lod0_height=0.05)
    if detail and detail[0] > 0:
        result["detailNormalStrength"] = detail[0]
        result["detailNormalMetres"] = detail[1]
        result["detailNormalFade"] = detail[2]
    return result


PEBBLES = {
    "waterline_cobbles": ("DS011_Baked_ganges_river_pebbles", "ganges_river_pebbles", "#C2BEB0"),
    "dry_trail_pebbles": ("DS011_Baked_dry_river_pebbles", "dry_river_pebbles", "#C8C0AE"),
}


def pebbles(name, kind, x, z, yaw, scale, role="cluster", sink=0.03, tint=None):
    slot, texture, default_tint = PEBBLES[kind]
    stem = f"{NAT}/nat_river_pebble_patch/nat_river_pebble_patch__{kind}"
    return part(name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, height(x, z) - sink, z),
                yaw=yaw, scale=scale, materials=[scan_surface(slot, texture, tint or default_tint, 0.26, 0.9)], source=SCAN,
                lod0_height=0.04)


def fir(name, kind, x, z, yaw, scale, *, ground=None, lod0_height=0.12):
    asset = A4_PARTS[kind]
    if ground is None:
        ground = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (0.8, 0), (-0.8, 0), (0, 0.8), (0, -0.8)))
    # Use the kit's two-sided RegionProp cutout so the cards keep their baked NormalGL and ARM maps.
    return part(name, "context", asset["asset"], lod1=asset["lod1"], position=(x, ground - 0.20, z),
                yaw=yaw, scale=scale, materials=asset["materials"],
                source=f"{asset['source']} (CC0); Track A-4", lod0_height=lod0_height)


def fir_grove(name, kind, x, z):
    # The kit has level roots. Align its long axis with the contour and bury the roots on the downslope edge.
    width, depth = (9.5, 8.0) if kind == "far_fir_stand_9" else (19.6, 5.3)
    dx = height(x + 2, z) - height(x - 2, z)
    dz = height(x, z + 2) - height(x, z - 2)
    yaw = math.atan2(dx, dz)
    c, s = math.cos(yaw), math.sin(yaw)
    ground = min(height(x + u * c + v * s, z - u * s + v * c)
                 for u in (-width, 0, width) for v in (-depth, 0, depth))
    return fir(name, kind, x, z, math.degrees(yaw), 1.0, ground=ground, lod0_height=0.08)


SEARSIA_BARK = surface(
    "DS011_Baked_searsia_lucida", "#8E8578", f"{SEARSIA}_Color.jpg", f"{SEARSIA}_NormalGL.jpg",
    f"{SEARSIA}_arm.png", 1.0, 0.18, 0.85,
)
SEARSIA_BARK["packed"] = True
SEARSIA_MATERIALS = [
    SEARSIA_BARK,
    dict(slot="DS011_Baked_searsia_lucida_cutout", tint="#8EA25E", color=f"{SEARSIA}_cutout_Color.png",
         cutoff=0.42, smoothness=0.18),
]


def scan_shrub(name, x, z, yaw, scale):
    stem = f"{NAT}/nat_coastal_shrub/nat_coastal_shrub__low_searsia"
    ground = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (0.5, 0), (-0.5, 0), (0, 0.5), (0, -0.5)))
    return part(name, "context", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, ground - 0.14, z),
                yaw=yaw, scale=scale, materials=SEARSIA_MATERIALS,
                foliage=["DS011_Baked_searsia_lucida_cutout"],
                source=SCAN, lod0_height=0.06)


GRASS_MATERIALS = [
    dict(slot="Leaf", tint="#7A8A4E", smoothness=0.22),
    dict(slot="Stem", tint="#8C8B52", smoothness=0.24),
    dict(slot="Seed", tint="#A49E64", smoothness=0.15),
    dict(slot="*", tint="#78864C", smoothness=0.21),
]


def tussock(name, kind, x, z, yaw, scale):
    stem = f"{NAT}/nat_grass_tussock/nat_grass_tussock__{kind}"
    return part(name, "cover", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, height(x, z) - 0.04, z),
                yaw=yaw, scale=scale, materials=GRASS_MATERIALS,
                source="VastCore grass tussock kit (scripts/blender/build_grass_tussocks.py), reused from RiverGravelBar",
                lod0_height=0.04)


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


def angular_gravel(name, variant, x, z, yaw, scale, sink):
    asset = GROUND_KIT_PARTS[variant]
    material = dict(asset["materials"][0], tint="#999FA3", smoothness=0.22, normalStrength=0.95)
    return part(name, "cluster", asset["asset"], lod1=asset["lod1"],
                position=(x, height(x, z) - sink, z), yaw=yaw, scale=scale, materials=[material],
                source=ANGULAR_GRAVEL, lod0_height=0.018)


def surface_deposits():
    """Use scan LOD pairs for stones above the texture grain; the trail and banks keep their colliders."""
    deposits = []
    slab_chips = [(-1.51, 2.54, 28, 0.18), (-0.81, 2.12, -13, 0.11), (-0.20, 2.31, 84, 0.125),
                  (-2.32, 4.24, -39, 0.17), (0.88, 3.15, 139, 0.145), (1.28, 4.19, 214, 0.11)]
    for index, (x, z, yaw, scale) in enumerate(slab_chips, 1):
        deposits.append(rock(f"Slab-foot angular fragment {index}", "granite_flat_block", x, z,
                             yaw=yaw, scale=scale, sink=0.20 * scale, detail=None))
    dry_pockets = [
        ("rockfoot_sparse", -1.90, 2.74, 38, 1.03), ("rockfoot_dense", -0.92, 2.16, 110, 0.94),
        ("rockfoot_sparse", -0.12, 2.65, 181, 1.12), ("rockfoot_dense", -2.48, 4.62, -34, 1.01),
        ("rockfoot_dense", 0.76, 2.98, 23, 0.98), ("rockfoot_sparse", 1.44, 4.00, 152, 1.08),
    ]
    for index, (variant, x, z, yaw, scale) in enumerate(dry_pockets, 1):
        deposits.append(angular_gravel(f"Rock-foot fine angular gravel {index}", variant, x, z, yaw,
                                       scale, sink=0))
    for index, (z, radius) in enumerate(CLIFF_DEPOSITS, 1):
        crestward = bank_point(z, 1, 0.74)
        yaw = cliff_yaw(z)
        scale = 0.22 + 0.035 * radius
        deposits.append(rock(f"Cliff-foot angular block {index}", "angular_rock_slab", crestward, z,
                             yaw=yaw + 9, scale=scale, sink=0.26 * scale, detail=None))
        pebble_z = z + 0.52 * radius
        deposits.append(pebbles(f"Cliff-foot rounded cobbles {index}", "waterline_cobbles",
                                bank_point(pebble_z, 1, 0.43), pebble_z, yaw - 21, 0.70 + 0.10 * radius,
                                sink=0.035))
        if index in (1, 3, 4, 5):
            talus_z = z + 0.26 * radius
            deposits.append(angular_gravel(f"Cliff-foot mixed talus {index}", "cliff_foot_talus",
                                           bank_point(talus_z, 1, 0.95), talus_z, yaw - 7 + 4 * index,
                                           0.68 + 0.12 * radius, sink=0.024))
    return deposits


def sediment_decals():
    # Keep the three Height Blend layers, including Ganges pebbles in the riverbed.
    # A shallow projection adds Ground014 only over the dry apron and the trail edge.
    rockfoot = [(-1.13, 2.67, 23, 2.10, 1.0), (0.84, 3.14, -52, 2.00, 1.0),
                (-2.02, 4.30, 107, 1.95, 1.0)]
    verge = [(trail(z) + offset, z, yaw, size, opacity) for z, offset, yaw, size, opacity in
             [(0.3, 0.77, 84, 1.44, 0.31), (2.0, 0.81, -104, 1.62, 0.37),
              (4.2, 0.73, 77, 1.70, 0.40), (6.4, 0.78, 95, 1.46, 0.34),
              (8.1, 0.83, -67, 1.52, 0.28)]]
    sites = [(site, GRAVEL_ROCKFOOT, 0.48, 0.11) for site in rockfoot]
    sites += [(site, GRAVEL_EDGE, 0.24, 0.18) for site in verge]
    return [
        dict(name=f"Dry angular gravel transition {index}", baseMap=f"{material}_Color.png",
             normalMap=f"{GRAVEL_EDGE}_NormalGL.png", normalBlend=normal_blend,
             position=[round(x, 4), round(height(x, z) - 0.025, 4), z],
             size=[size, size, depth], yaw=yaw, pitch=90, opacity=opacity, drawDistance=24,
             source="ambientCG Ground014 (CC0); Track A feathered ground transition decal")
        for index, ((x, z, yaw, size, opacity), material, normal_blend, depth) in enumerate(sites, 1)
    ]


def apply_surface_deposits(layout):
    additions = surface_deposits()
    groups = ("Slab-foot angular fragment ", "Dry sediment pocket ", "Rock-foot fine angular gravel ",
              "Cliff-foot angular block ", "Cliff-foot rounded cobbles ", "Cliff-foot mixed talus ")
    layout["parts"] = [item for item in layout["parts"] if not item["name"].startswith(groups)] + additions
    layout["decals"] = [decal for decal in layout.get("decals", [])
                        if not decal["name"].startswith("Dry angular gravel transition ")] + sediment_decals()
    terrain = next(item for item in layout["parts"] if item["asset"] == "ValleyTerrain.fbx")
    terrain["source"] = ORIGINAL


def place(rng):
    parts = []
    # Hero angular grey-granite slabs overlapping at the left water's edge + broad low slab in the clear shallows (target foreground).
    hero_slabs = [
        ("Hero slab, front", "granite_flat_block", -0.65, 3.50, 27, 1.04, 0.23),
        ("Hero slab, behind", "granite_lichen_slab", 0.45, 5.30, -18, 1.28, 0.12),
        ("Hero slab, shoulder", "granite_lichen_slab", -1.63, 4.92, 61, 0.80, 0.38),
    ]
    for name, kind, hx, hz, hyaw, hscale, hsink in hero_slabs:
        parts.append(rock(name, kind, hx, hz, yaw=hyaw, scale=hscale, sink=hsink, role="landmark",
                          detail=(0.32, 0.40, 18.0)))
    parts.append(rock("Flat rock in the shallows", "granite_waterline_slab", 4.55, 5.85, yaw=44, scale=1.12, sink=0.74,
                      role="landmark", y=level(5.85), detail=(0.32, 0.40, 18.0)))

    # Continuous left-bank rock shelf upstream: mossy groups overlapped and rotated, never stretched.
    for i, (z, inset, yaw, scale) in enumerate(((12.5, 0.3, 96, 0.95), (18.0, 0.8, 81, 0.84), (24.5, 0.2, 104, 1.05),
                                                (32.0, 0.5, 88, 0.92), (40.5, 0.3, 99, 1.0), (50.0, 0.4, 92, 0.88))):
        x = bank_point(z, -1, inset)
        parts.append(rock(f"Left-bank mossy shelf {i + 1}", "mossy_rock_group", x, z, yaw=yaw, scale=scale,
                          sink=0.36, y=max(height(x, z), level(z) + 0.08)))

    # Boulders in the stream and along the whitewater riffle steps.
    for i, (x, z, scale) in enumerate(STREAM_BOULDERS):
        kind = "angular_rock_slab" if i % 3 == 1 else "craggy_weathered_boulder"
        bed = height(x, z)
        parts.append(rock(f"Stream boulder {i + 1}", kind, x, z, yaw=rng.uniform(0, 360), scale=scale,
                          sink=0.18 if kind == "craggy_weathered_boulder" else 0.30, y=bed))

    # Overlap the modules and break up their exposed ends with an irregular buttress at the bend.
    parts.append(rock("Right-bank cliff wall 1", "jointed_rock_wall", bank_point(28.7, 1, 2.5), 28.7,
                      yaw=cliff_yaw(28.7) + 2.0, scale=0.82, sink=0.75, role="landmark", y=level(28.7),
                      detail=(0.42, 0.65, 34.0)))
    parts.append(rock("Right-bank cliff wall 2", "jointed_rock_wall", bank_point(60.4, 1, 2.3), 60.4,
                      yaw=cliff_yaw(60.4) - 3.0, scale=0.78, sink=0.75, role="landmark", y=level(60.4),
                      detail=(0.42, 0.65, 34.0)))
    sequence = [
        ("mountainside_buttress", 0.88, 11.5, 0.2, 1.6),
        ("mountainside_buttress", 0.73, 44.8, 0.1, 0.95),
        ("upright_sedimentary_wall", 0.86, 80.0, 0.1, 1.7),
        ("mountainside_buttress", 0.80, 91.0, 0.1, 1.7),
        ("mossy_layered_face", 0.82, 103.0, 0.1, 1.7),
    ]
    for i, (kind, scale, z, drop, inset) in enumerate(sequence):
        x = bank_point(z, 1, inset)
        parts.append(rock(f"Right-bank cliff frame {i + 1}", kind, x, z, yaw=cliff_yaw(z) + rng.uniform(-8, 8),
                          scale=scale, sink=0.85 + drop, role="landmark", y=level(z), detail=(0.40, 0.65, 30.0)))
    # Waterline rock ledges at the right cliff toe so cliff bases meet the cascade with broken boulders.
    for i, (z, scale) in enumerate(((16, 1.02), (24, 1.08), (33, 0.98), (42, 1.06), (58, 0.95))):
        x = bank_point(z, 1, 0.15)
        parts.append(rock(f"Right-bank toe rock {i + 1}", "angular_rock_slab", x, z,
                          yaw=cliff_yaw(z) + rng.uniform(-25, 25), scale=scale, sink=0.35, role="cluster", y=level(z)))
    # Low recessed crest ledges tucked into the upper cliff rim so shrubs and firs crown the wall naturally.
    for i, (kind, z, inset, scale) in enumerate((
        ("mossy_layered_face", 18, 4.4, 0.78),
        ("angular_rock_slab", 28, 4.2, 1.15),
        ("mossy_layered_face", 39, 4.5, 0.82),
        ("angular_rock_slab", 52, 4.2, 1.10),
        ("mossy_layered_face", 66, 4.6, 0.76),
    )):
        x = bank_point(z, 1, inset)
        parts.append(rock(f"Cliff crest ledge {i + 1}", kind, x, z,
                          yaw=cliff_yaw(z) + rng.uniform(-18, 18), scale=scale, sink=0.85, role="cluster",
                          y=height(x, z), detail=(0.35, 0.65, 32.0)))

    # Cobbles along the wet shoreline AND submerged across the clear shallow margin (kept clear of hero slab bases).
    cobble_idx = 0
    for z in span(-4, 32, 1.55):
        for band_offset in (rng.uniform(0.15, 0.80), rng.uniform(1.05, 2.95)):
            if z > 20 and band_offset > 1.2:
                continue
            x = bank_point(z, -1, -band_offset)
            if any(math.hypot(x - hx, z - hz) < 1.85 for _, _, hx, hz, _, _, _ in hero_slabs):
                continue
            if math.hypot(x - 4.55, z - 5.85) < 1.40:
                continue
            cobble_idx += 1
            parts.append(pebbles(f"Waterline cobbles {cobble_idx}", "waterline_cobbles", x, z, rng.uniform(0, 360),
                                 rng.uniform(0.86, 1.12), sink=0.05))
    for i, z in enumerate(span(-8, 36, 1.95)):
        x = trail(z) + rng.uniform(-0.45, 0.45)
        parts.append(pebbles(f"Trail pebbles {i + 1}", "dry_trail_pebbles", x, z, rng.uniform(0, 360),
                             rng.uniform(0.68, 0.90), sink=0.055))

    # Riparian sedge tufts tucked into the rock-water pocket (none on the open trail or meadow).
    tufts = [
        (1.25, 3.85), (1.65, 4.75), (2.05, 5.70), (0.15, 4.55), (1.40, 6.55),
    ]
    for i, (x, z) in enumerate(tufts):
        kind = ("seeded_tall_grass", "lush_meadow_clump", "trailside_short_tuft")[i % 3]
        parts.append(tussock(f"Bank tussock {i + 1}", kind, x, z, rng.uniform(0, 360), rng.uniform(0.72, 0.92)))

    # Poly Haven CC0 scan shrubs along the left bank and sunny right-cliff crest (replaces flat star-card bushes).
    shrub_spots = [
        (-2.8, 17.5, 1.45), (-0.8, 25.0, 1.30), (-6.2, 35.0, 1.55), (0.4, 41.0, 1.25),
        (-7.5, 52.0, 1.45), (2.2, 30.0, 1.15),
        (bank_point(16, 1, 3.8), 16.0, 1.35), (bank_point(24, 1, 3.6), 24.0, 1.45),
        (bank_point(33, 1, 4.0), 33.0, 1.40), (bank_point(43, 1, 3.8), 43.0, 1.50),
        (bank_point(55, 1, 4.0), 55.0, 1.35), (bank_point(66, 1, 3.8), 66.0, 1.35),
    ]
    for i, (x, z, s) in enumerate(shrub_spots):
        parts.append(scan_shrub(f"Riparian shrub {i + 1}", x, z, rng.uniform(0, 360), s))

    # Mature firs frame the near view. Mid-size trees fill gaps in front of the taller crowns and along the cliff lip.
    firs = [
        ("mature_fir_a", -8.65, 12.1, 1.02), ("fir_b", -15.8, 16.0, 1.03),
        ("mature_fir_a", -19.8, 21.5, 0.98), ("fir_c", -12.9, 23.2, 0.99),
        ("fir_c", -14.7, 29.2, 0.99), ("fir_b", -19.0, 35.8, 1.02),
        ("mature_fir_a", -26.8, 35.1, 1.08), ("fir_b", -22.8, 44.2, 0.97),
        ("mature_fir_a", -24.0, 55.4, 1.08), ("fir_c", -18.4, 52.2, 0.98),
        ("fir_b", -19.4, 64.0, 1.03), ("mature_fir_a", -28.0, 65.6, 1.12),
        ("mature_fir_a", -37.0, 60.8, 1.04), ("fir_c", -34.3, 73.5, 1.01),
        ("fir_b", -21.6, 79.9, 1.03), ("mature_fir_a", -14.0, 82.6, 0.92),
        ("fir_c", -45.2, 75.1, 1.05), ("mature_fir_a", -41.2, 81.6, 1.04),
    ]
    for i, z in enumerate((17, 23, 29, 35, 42, 48, 55, 61, 68, 74, 81, 88)):
        edge_kind = "fir_b" if i % 2 == 0 else "fir_c"
        firs.append((edge_kind, bank_point(z, 1, rng.uniform(6.5, 10.0)), z, rng.uniform(0.94, 1.05)))
        firs.append(("mature_fir_a", bank_point(z, 1, rng.uniform(12.5, 19.0)), z + rng.uniform(-2.5, 2.5),
                     rng.uniform(0.94, 1.12)))
    for i, z in enumerate((30, 39, 47, 52, 60, 68, 76, 84, 91)):
        kind = ("fir_c", "mature_fir_a", "fir_b")[i % 3]
        firs.append((kind, bank_point(z, 1, rng.uniform(22.0, 28.0)), z, rng.uniform(0.95, 1.06)))
    for i, (kind, x, z, scale) in enumerate(firs):
        parts.append(fir(f"Fir {i + 1}", kind, x, z, rng.uniform(0, 360), scale))

    # Use pre-combined stands in the middle distance and long crowns along the distant spurs.
    stands = [(-37, 86), (-55, 101), (-26, 107), (-44, 111), (-37, 124),
              (40, 88), (57, 108), (45, 126),
              (-46, 130), (-15, 135), (-33, 150), (52, 148), (69, 172), (25, 178), (61, 210), (47, 239)]
    ridges = [(-68, 119), (-63, 161), (-54, 196), (-37, 224), (-66, 232),
              (73, 135), (72, 198), (22, 219), (9, 245), (65, 245)]
    for kind, sites in (("far_fir_stand_9", stands), ("far_fir_ridge_14", ridges)):
        for i, (x, z) in enumerate(sites, 1):
            parts.append(fir_grove(f"{kind} {i}", kind, x, z))
    return parts


def build(folder):
    rng = random.Random(9907)
    valley_terrain().export(folder, "ValleyTerrain")
    river_surface().export(folder, "RiverSurface")
    far_ridges().export(folder, "FarRidges")

    ground_layers = [
        rc.ambient("Soil", LOAM, "#A4957C", 0.62, smoothness=0.12, strength=0.75),
        rc.ambient("Turf", TURF, "#8D8758", 0.55, smoothness=0.12, strength=0.75),
        rc.surface("Cobble", "#C6C1B2", f"{COBBLE}_Color.jpg", f"{COBBLE}_NormalGL.jpg", f"{COBBLE}_Roughness.png",
                   0.48, 0.24, 0.92),
    ]
    ridge_layers = [
        rc.surface("Rock", "#96A0AC", f"{MOUNTAIN}_diff_2k.jpg", f"{MOUNTAIN}_nor_gl_2k.jpg",
                   f"{MOUNTAIN}_rough_2k.jpg", 0.016, 0.14, 0.95),
        rc.ambient("Forest", TURF, "#3F4E38", 0.02, smoothness=0.09, strength=0.5),
        rc.surface("Snow", "#F0F4F8", f"{SNOW}_Color.jpg", f"{SNOW}_NormalGL.jpg", "", 0.03, 0.30, 0.35),
    ]
    river_part = part(
        "Clear river with shallow cobble refraction and riffles",
        "water",
        "RiverSurface.fbx",
        source="VastCore original water surface with (side, rapid) UVs; Vastcore/RegionAlpineWater + CC0 CoastalFoam_Mask",
    )
    river_part["riverWater"] = dict(
        enabled=True,
        foam=f"{TEX}/coastal_water/CoastalFoam_Mask.png",
        clearShallows=True,
        reflectionStrength=0.86,
    )
    parts = [
        part("Valley floor, trail, banks and wooded spurs", "terrain", "ValleyTerrain.fbx",
             materials=[rc.ambient("Meadow", TURF, "#848858", 0.55)], ground_layers=ground_layers),
        river_part,
        part("Far snow ridges", "context", "FarRidges.fbx", ground_layers=ridge_layers,
             source=ORIGINAL + " (distant 3D alpine peaks, no photo backdrop)"),
    ]
    parts += place(rng)

    avoid = [
        dict(points=[-1.2, 3.1, 0.2, 3.1, 0.2, 4.3, -1.2, 4.3]),
        dict(points=[0.0, 4.8, 1.5, 4.8, 1.5, 6.2, 0.0, 6.2]),
        dict(points=[-2.0, 4.4, -0.9, 4.4, -0.9, 5.5, -2.0, 5.5]),
    ]
    grass = [
        dict(
            name="Left-bank meadow",
            area=[-82, -16, 4.0, -16, 3.6, 12, 1.4, 32, 2.4, 65, 3.8, 115, -82, 115],
            avoid=avoid,
            slots=["Meadow"],
            spacing=0.76,
            nearSpacing=0.24,
            nearReach=32,
            height=[0.15, 0.38],
            coverage=[0.76, 0.98],
            minNormalY=0.62,
            routeClearance=0.48,
            routeFeather=0.85,
            patchContrast=0.38,
            accent=0.14,
            tint="#A6AD80",
            seed=11,
            source="RegionGrasslandCover meadow (wide curtains + near colonies & fine blades) via RegionPackageGrassScatter on the terrain's Meadow slot",
        )
    ]

    walk = [(trail(z) + 0.35, z) for z in span(-4, 44, 4)]
    eye = (-2.6, height(-2.6, -1.8) + 1.66, -1.8)
    views = [
        view("ground", eye, (6.0, 1.4, 40.0), 52),
        view("overview", (-38, 40, -46), (10, 2, 62), 55),
    ]
    layout = dict(
        label="高山渓流の河岸（Track C）",
        reference=TARGET,
        views=views,
        walk=[{"values": [round(x, 3), 0, round(z, 3)]} for x, z in walk],
        parts=parts,
        farClip=2600,
        atmosphere=dict(
            sunIntensity=3.60,
            sunAzimuth=45,
            ambientIntensity=1.42,
            skyIntensity=1.22,
            horizonSharpness=3.4,
            cloudBase=1200,
            cloudTop=4200,
            cloudBrightness=1.42,
            cloudRelief=1.80,
            cloudCover=0.74,
            cloudShadow=0.10,
            cloudSeed=23,
            fogDensity=0.00038,
            fogFalloffMeters=380,
            zenith=[0.48, 0.70, 0.96],
            fog=[0.78, 0.85, 0.94],
        ),
        grassScatter=grass,
    )
    apply_surface_deposits(layout)
    write_json(folder / "layout.json", layout)
    source_manifests(folder, layout["parts"])


def rebuild_ground_surface(folder):
    """Refresh only the valley and deposits in an already assembled package."""
    layout_path = folder / "layout.json"
    layout = json.loads(layout_path.read_text(encoding="utf-8-sig"))
    apply_surface_deposits(layout)
    sources_path = folder / "model-source.json"
    sources = json.loads(sources_path.read_text(encoding="utf-8-sig"))
    valley = next(item for item in sources["models"] if "ValleyTerrain.fbx" in item["files"])
    valley["notes"] = ORIGINAL
    valley_terrain().export(folder, "ValleyTerrain")
    write_json(layout_path, layout)
    write_json(sources_path, sources)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    scope = parser.add_mutually_exclusive_group()
    scope.add_argument("--ground-surface-only", action="store_true", help="Update the valley ground and deposits in the existing layout")
    scope.add_argument("--ground-layout-only", action="store_true", help="Update only the ground deposits and decals in the existing layout")
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    options.output.mkdir(parents=True, exist_ok=True)
    if options.ground_layout_only:
        layout_path = options.output / "layout.json"
        layout = json.loads(layout_path.read_text(encoding="utf-8-sig"))
        apply_surface_deposits(layout)
        write_json(layout_path, layout)
    elif options.ground_surface_only:
        rebuild_ground_surface(options.output)
    else:
        build(options.output)


if __name__ == "__main__":
    main()
