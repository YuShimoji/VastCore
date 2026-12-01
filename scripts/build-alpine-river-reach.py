"""Author the Alpine River Reach terrain and water meshes and its layout.json with Blender (Track C, no C#).

blender -b -t 4 --python scripts/build-alpine-river-reach.py -- --output Assets/Art/EnvironmentPackages/AlpineRiverReach
A 30 m eye-level view up a clear mountain river (target D:/AI-Runs/VastCore/environment-packages/AlpineRiver/target.png):
the left-bank trail and meadow, layered scan boulders at the water's edge, the shallow cobble margin seen through the
water, the stacked scan cliff on the right bank with firs on top, and the valley curving behind wooded spurs to snow ridges.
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
SEARSIA = f"{TEX}/searsia_lucida/searsia_lucida"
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
        gentle = 0.65 * smooth(0, 5.5, e) + 0.065 * max(0.0, e - 5.0) + 0.0022 * max(0.0, e - 5.0) ** 2
        steep = 8.2 * smooth(0, 3.8, e) + 0.17 * max(0.0, e - 4.0) + 0.0030 * max(0.0, e - 4.0) ** 2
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


def classify(x, z):
    """Authored material slot of the ground (grassScatter picks Meadow) and the RGB(+exposure) paint."""
    centre, half = channel(z)
    d = x - centre
    s = slope(x, z)
    patch = n2(x, z, 0.12, 5.5)
    fine = n2(x, z, 0.42, 12.3)
    if z < 172 and abs(d) <= half + 0.22:
        return "Riverbed", (0.08, 0.0, 0.92, 0.84)
    if d < -half:
        e = -d - half
        width = 0.98 * (1 - smooth(42, 76, z))
        if abs(x - trail(z)) < width:
            t = (1 - smooth(0.42 * width, width, abs(x - trail(z)))) * (1 - smooth(32, 76, z))
            return "Trail", (0.36 + 0.42 * t, 0.52 * (1 - t), 0.22 + 0.34 * t, 0.96)
        if z < 165 and e < 2.9:
            b = 1 - smooth(0.7, 2.9, e)
            return "Bank", (0.28 + 0.12 * fine, 0.62 * (1 - b), 0.68 * b + 0.10, 0.96)
        forest = max(smooth(26, 48, e), 0.88 * smooth(115, 185, z)) * (
            0.62 + 0.38 * smooth(-0.2, 0.3, n2(x, z, 0.02, 9.1))
        )
        rock = smooth(0.68, 1.08, s)
        soil = 0.36 + 0.38 * smooth(-0.05, 0.48, patch) + 0.36 * rock
        cobble = 0.06 + 0.14 * smooth(0.25, 0.65, fine) * (1 - smooth(6.0, 22.0, e))
        slot = "Meadow" if e < 76 and z < 145 and s < 0.66 else "Slope"
        return slot, (soil, max(0.08, 0.92 - soil * 0.55 - rock * 0.5), cobble, 1.0 - 0.72 * forest)
    e = max(0.0, d - half)
    k = cliff_weight(z)
    if z < 165 and k > 0.35 and e < 4.6:
        return "Bank", (0.46, 0.12, 0.62, 0.68)
    forest = max(smooth(3.5, 14.0, e), 0.88 * smooth(105, 175, z)) * (
        0.72 + 0.28 * smooth(-0.2, 0.3, n2(x, z, 0.02, 4.4))
    )
    rock = smooth(0.72, 1.15, s)
    return "Slope", (0.38 + 0.38 * rock, max(0.08, 0.88 - rock * 0.68), 0.08, 1.0 - 0.78 * forest)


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
    "coastal_cliff_01": "#A6AEB4",
    "coast_rocks_05": "#AEB6BC",
    "mountainside": "#BCC2C6",
    "namaqualand_boulder_04": "#94A2AE",
    "boulder_01": "#B2B8BC",
    "namaqualand_cliff_01": "#A8B2B8",
    "rock_face_01": "#B4BAC0",
    "rock_face_02": "#B8BEBC",
    "rock_moss_set_02": "#C0C6BE",
}


def rock(name, kind, x, z, *, yaw, scale, sink, role="cluster", y=None):
    folder, slot, texture = ROCKS[kind]
    stem = f"{NAT}/{folder}/{folder}__{kind}"
    base = height(x, z) if y is None else y
    return part(name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, base - sink, z), yaw=yaw,
                scale=scale, materials=[scan_surface(slot, texture, ROCK_TINT.get(texture, "#D2D0C8"))], source=SCAN,
                lod0_height=0.05)


PEBBLES = {
    "waterline_cobbles": ("DS011_Baked_ganges_river_pebbles", "ganges_river_pebbles", "#C2BEB0"),
    "dry_trail_pebbles": ("DS011_Baked_dry_river_pebbles", "dry_river_pebbles", "#C8C0AE"),
}


def pebbles(name, kind, x, z, yaw, scale, role="cluster", sink=0.03):
    slot, texture, tint = PEBBLES[kind]
    stem = f"{NAT}/nat_river_pebble_patch/nat_river_pebble_patch__{kind}"
    return part(name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, height(x, z) - sink, z),
                yaw=yaw, scale=scale, materials=[scan_surface(slot, texture, tint, 0.26, 0.9)], source=SCAN,
                lod0_height=0.04)


FIR_MATERIALS = [
    surface("DS011_Baked_fir_sapling_medium_branches", "#968E80", f"{FIR}/FirBranches_Color.jpg",
            f"{FIR}/FirBranches_NormalGL.jpg", "", 1.0, 0.16, 0.8),
    dict(slot="DS011_Baked_fir_sapling_medium_twigs", tint="#8FA07A", color=f"{FIR}/FirTwigs_Color.png",
         cutoff=0.40, smoothness=0.14),
]


def fir(name, x, z, scale, yaw):
    stem = f"{NAT}/nat_riparian_fir/nat_riparian_fir__alpine_fir"
    ground = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (0.8, 0), (-0.8, 0), (0, 0.8), (0, -0.8)))
    return part(name, "context", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, ground - 0.28, z),
                yaw=yaw, scale=scale, materials=FIR_MATERIALS,
                foliage=["DS011_Baked_fir_sapling_medium_twigs"],
                source="Poly Haven Fir Sapling Medium (CC0) via Track A2 kit (9978082); uniform scale only",
                lod0_height=0.12)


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
    dict(slot="Leaf", tint="#868B54", smoothness=0.22),
    dict(slot="Stem", tint="#9C935C", smoothness=0.24),
    dict(slot="Seed", tint="#B8A66C", smoothness=0.15),
    dict(slot="*", tint="#828852", smoothness=0.21),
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


def place(rng):
    parts = []
    # Hero angular grey-granite boulders at the left water's edge + flat rock in the clear shallows (target foreground).
    parts.append(rock("Hero slab, front", "wave_cut_shore_rock", -0.35, 4.1, yaw=24, scale=1.16, sink=0.22,
                      role="landmark"))
    parts.append(rock("Hero slab, behind", "wave_cut_shore_rock", 0.75, 6.8, yaw=-18, scale=1.24, sink=0.16,
                      role="landmark"))
    parts.append(rock("Flat rock in the shallows", "wave_cut_shore_rock", 5.2, 6.4, yaw=76, scale=0.95, sink=0.38,
                      role="landmark", y=level(6.4)))
    parts.append(rock("Boulder beside the hero slabs", "craggy_weathered_boulder", 2.3, 2.5, yaw=142, scale=0.64,
                      sink=0.22))

    # Continuous left-bank rock shelf upstream: mossy groups overlapped and rotated, never stretched.
    for i, (z, inset, yaw, scale) in enumerate(((12.5, 0.3, 96, 0.95), (18.0, 0.8, 81, 0.84), (24.5, 0.2, 104, 1.05),
                                                (32.0, 0.5, 88, 0.92), (40.5, 0.3, 99, 1.0), (50.0, 0.4, 92, 0.88))):
        x = bank_point(z, -1, inset)
        parts.append(rock(f"Left-bank mossy shelf {i + 1}", "mossy_rock_group", x, z, yaw=yaw, scale=scale,
                          sink=0.36, y=max(height(x, z), level(z) + 0.08)))

    # Boulders in the stream and along the whitewater riffle steps.
    for i, (x, z, scale) in enumerate(STREAM_BOULDERS):
        kind = "wave_cut_shore_rock" if i % 3 == 1 else "craggy_weathered_boulder"
        bed = height(x, z)
        parts.append(rock(f"Stream boulder {i + 1}", kind, x, z, yaw=rng.uniform(0, 360), scale=scale,
                          sink=0.16 if kind == "craggy_weathered_boulder" else 0.32, y=bed))

    # Right bank: jointed 3D scan cliff buttresses and layered granite faces (no flat vertical retaining slabs in close view).
    sequence = [
        ("mountainside_buttress", 0.94, 14, -0.1),
        ("mountainside_buttress", 0.88, 22, 0.2),
        ("mossy_layered_face", 0.92, 30, 0.0),
        ("mountainside_buttress", 0.96, 38, -0.2),
        ("mossy_layered_face", 0.94, 46, 0.1),
        ("mountainside_buttress", 0.86, 54, -0.1),
        ("mossy_layered_face", 0.90, 63, 0.1),
        ("mountainside_buttress", 0.84, 72, -0.2),
        ("upright_sedimentary_wall", 0.90, 81, 0.0),
        ("mountainside_buttress", 0.80, 91, -0.1),
        ("mountainside_buttress", 0.78, 102, -0.2),
        ("mossy_layered_face", 0.84, 112, 0.0),
    ]
    for i, (kind, scale, z, drop) in enumerate(sequence):
        x = bank_point(z, 1, 0.75)
        yaw_offset = 18.0 if i == 1 else rng.uniform(-10, 10)
        parts.append(rock(f"Right-bank cliff {i + 1}", kind, x, z, yaw=cliff_yaw(z) + yaw_offset,
                          scale=scale, sink=0.8 + drop, role="landmark", y=level(z)))
    # Waterline rock ledges at the right cliff toe so cliff bases meet the cascade with broken boulders.
    for i, (z, scale) in enumerate(((16, 1.05), (24, 1.15), (33, 1.0), (42, 1.10), (58, 0.95))):
        x = bank_point(z, 1, -0.4)
        parts.append(rock(f"Right-bank toe rock {i + 1}", "wave_cut_shore_rock", x, z,
                          yaw=cliff_yaw(z) + rng.uniform(-25, 25), scale=scale, sink=0.35, role="cluster", y=level(z)))
    for i, (z, scale) in enumerate(((18, 0.82), (34, 0.78), (50, 0.86), (68, 0.75), (86, 0.80))):
        x = bank_point(z, 1, 4.4)
        parts.append(rock(f"Cliff second tier {i + 1}", "mountainside_buttress", x, z,
                          yaw=cliff_yaw(z) + rng.uniform(-14, 14), scale=scale, sink=2.6, role="landmark",
                          y=level(z) + 6.4))
    for i, z in enumerate((26, 58, 90)):
        x = bank_point(z, 1, 6.2)
        foot = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (1.2, 0), (-1.2, 0), (0, 1.2), (0, -1.2)))
        parts.append(rock(f"Cliff-top tor {i + 1}", "granite_tor_outcrop", x, z, yaw=cliff_yaw(z) + 180, scale=0.88,
                          sink=1.4, role="landmark", y=foot))

    # Cobbles along the dry shoreline AND submerged across the clear shallow margin (seen through RegionAlpineWater).
    cobble_idx = 0
    for z in span(-5, 32, 1.55):
        for band_offset in (rng.uniform(-1.3, 0.4), rng.uniform(0.6, 3.2)):
            if z > 20 and band_offset > 1.2:
                continue
            x = bank_point(z, -1, -band_offset)
            if abs(x + 0.35) < 1.5 and abs(z - 4.1) < 1.7:
                continue
            cobble_idx += 1
            parts.append(pebbles(f"Waterline cobbles {cobble_idx}", "waterline_cobbles", x, z, rng.uniform(0, 360),
                                 rng.uniform(0.88, 1.18), sink=0.02))
    for i, z in enumerate(span(-8, 36, 1.85)):
        x = trail(z) + rng.uniform(-0.55, 0.55)
        parts.append(pebbles(f"Trail pebbles {i + 1}", "dry_trail_pebbles", x, z, rng.uniform(0, 360),
                             rng.uniform(0.74, 0.98), sink=0.04))

    # Seeded grass tussocks hugging the foreground hero rocks and waterline (avoid right in front of the 1.5 m lens).
    tufts = [
        (-1.6, 3.3), (0.8, 3.1), (-2.0, 5.4), (1.8, 5.1), (2.5, 6.8), (-0.9, 8.8), (1.9, 9.4), (3.0, 4.2),
        (3.4, 11.2), (-1.1, 12.2), (3.2, 15.8), (1.1, 19.8), (-5.2, 4.2), (-5.8, 7.2),
    ]
    for i, (x, z) in enumerate(tufts):
        kind = ("seeded_tall_grass", "lush_meadow_clump", "trailside_short_tuft")[i % 3]
        parts.append(tussock(f"Bank tussock {i + 1}", kind, x, z, rng.uniform(0, 360), rng.uniform(0.70, 0.96)))

    # Poly Haven CC0 scan shrubs along the left bank and sunny right-cliff ledges (replaces flat star-card bushes).
    shrub_spots = [
        (-2.8, 17.5, 1.45), (-0.8, 25.0, 1.30), (-6.2, 35.0, 1.55), (0.4, 41.0, 1.25),
        (-7.5, 52.0, 1.45), (2.2, 30.0, 1.15),
        (bank_point(24, 1, 3.2), 24.0, 1.35), (bank_point(43, 1, 3.6), 43.0, 1.45),
        (bank_point(66, 1, 3.4), 66.0, 1.30),
    ]
    for i, (x, z, s) in enumerate(shrub_spots):
        parts.append(scan_shrub(f"Riparian shrub {i + 1}", x, z, rng.uniform(0, 360), s))

    # Firs: prominent left-foreground framing conifer + dense cliff-crest & mid-valley stands screening the river bend.
    firs = [
        (-10.8, 8.6, 3.05), (-14.0, 15.0, 3.00), (-17.8, 8.8, 2.75), (-10.6, 27.5, 2.65),
        (-19.5, 23.0, 2.90), (-24.5, 37.0, 2.80), (-14.5, 45.0, 2.60), (-28.5, 17.5, 2.95),
    ]
    # Right cliff crest & slope forest (tight stands like target.png upper-right).
    for _ in range(62):
        z = rng.uniform(10, 165)
        e = rng.uniform(4.8, 62)
        firs.append((bank_point(z, 1, e), z, rng.uniform(2.35, 3.25)))
    # Left meadow treeline & mid-valley hillside stands.
    for _ in range(52):
        z = rng.uniform(14, 160)
        min_e = 18.0 if z < 55 else 8.5
        e = rng.uniform(min_e, 88)
        firs.append((bank_point(z, -1, e), z, rng.uniform(2.25, 3.15)))
    # Valley bend & background spur forest screening z = 145-275 m.
    for _ in range(48):
        z = rng.uniform(145, 275)
        x = rng.uniform(-65, 85)
        firs.append((x, z, rng.uniform(2.4, 3.25)))
    for i, (x, z, s) in enumerate(firs):
        parts.append(fir(f"Fir {i + 1}", x, z, s, rng.uniform(0, 360)))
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
        rc.surface("Rock", "#868E98", f"{MOUNTAIN}_diff_2k.jpg", f"{MOUNTAIN}_nor_gl_2k.jpg",
                   f"{MOUNTAIN}_rough_2k.jpg", 0.016, 0.14, 0.95),
        rc.ambient("Forest", TURF, "#384632", 0.02, smoothness=0.09, strength=0.5),
        rc.surface("Snow", "#E6ECF2", f"{SNOW}_Color.jpg", f"{SNOW}_NormalGL.jpg", "", 0.03, 0.30, 0.35),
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
    )
    parts = [
        part("Valley floor, trail, banks and wooded spurs", "terrain", "ValleyTerrain.fbx",
             materials=[rc.ambient("Meadow", TURF, "#918B5B", 0.55)], ground_layers=ground_layers),
        river_part,
        part("Far snow ridges", "context", "FarRidges.fbx", ground_layers=ridge_layers,
             source=ORIGINAL + " (distant 3D alpine peaks, no photo backdrop)"),
    ]
    parts += place(rng)

    avoid = [
        dict(points=[-2.2, 2.5, 1.9, 2.3, 2.3, 6.2, -2.0, 6.4]),
        dict(points=[-1.2, 6.0, 3.2, 5.8, 3.2, 9.2, -1.2, 9.2]),
    ]
    grass = [
        dict(
            name="Left-bank meadow",
            area=[-82, -16, 2.4, -16, 2.2, 12, -0.4, 32, -4.5, 65, -18, 115, -82, 115],
            avoid=avoid,
            slots=["Meadow"],
            spacing=0.88,
            nearSpacing=0.28,
            nearReach=26,
            height=[0.20, 0.50],
            coverage=[0.54, 0.95],
            minNormalY=0.66,
            routeClearance=0.58,
            accent=0.20,
            tint="#B8B880",
            seed=11,
            source="RegionGrasslandCover meadow (wide curtains + near clumps & fine blades) via RegionPackageGrassScatter on the terrain's Meadow slot",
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
        reference="D:/AI-Runs/VastCore/environment-packages/AlpineRiver/target.png",
        views=views,
        walk=[{"values": [round(x, 3), 0, round(z, 3)]} for x, z in walk],
        parts=parts,
        farClip=2600,
        atmosphere=dict(
            sunIntensity=3.65,
            ambientIntensity=1.14,
            cloudCover=0.66,
            cloudShadow=0.18,
            cloudSeed=7,
            fogDensity=0.00055,
            fogFalloffMeters=360,
            zenith=[0.38, 0.60, 0.90],
            fog=[0.76, 0.83, 0.92],
        ),
        grassScatter=grass,
    )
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
