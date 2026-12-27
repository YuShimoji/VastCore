"""Author the FjordGlacialValley Track C environment package from the 5 accepted Nano Banana concepts.

blender -b -t 4 --python scripts/build-fjord-valley.py -- --output Assets/Art/EnvironmentPackages/FjordGlacialValley

Unified world coordinate system (Unity metres, Y=0 sea level, +Z looking deep up the fjord, -X left bank, +X right bank):
  - ground   <-> concepts/03_waterline_eyelevel.png   (left rocky headland shoreline, ~1.7 m eye height)
  - overview <-> concepts/01_master_overview.png      (left elevated ridge overlook, ~205 m ASL)
  - aerial   <-> concepts/02_topdown_plan_elevation.png (high oblique aerial view over S-curve inlet)
  - cliff    <-> concepts/04_cliff_waterfall_midground.png (oblique low-mid view of right cliff & twin waterfalls)
  - reverse  <-> concepts/05_ridge_overlook_reverse.png (right plateau rim looking back out the valley)

Only Track C assets are emitted (4 FBX meshes, WaterfallStreak.png, layout.json, model-source.json);
no package-specific C# or shader is added.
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
write_json, source_manifests, write_rgba, pixel8 = rc.write_json, rc.source_manifests, rc.write_rgba, rc.pixel8
ROOT = rc.ROOT

NAT = "Assets/Art/Models/NAT"
TEX = "Assets/Art/Textures/NAT"
CLIFF_DARK = f"{TEX}/coastal_cliff_02/coastal_cliff_02"
MOUNTAIN = f"{TEX}/mountainside/mountainside"
TURF = f"{TEX}/grassland_meadow_turf/Grass005_1K-JPG"
COBBLE = f"{TEX}/ganges_river_pebbles/ganges_river_pebbles"
SNOW = "Assets/Art/Houses/Textures/Plaster001_1K-JPG"
SEARSIA = f"{TEX}/searsia_lucida/searsia_lucida"
BEECH_BARK = "Assets/Art/StreetTrees/Jacaranda/jacaranda_tree_trunk"
BEECH_LEAF = "Assets/Art/StreetTrees/Plane/plane_tree_leaves_rgba_1k.png"
ORIGINAL = "VastCore original mesh; Blender authoring in scripts/build-fjord-valley.py"
SCAN = "Poly Haven CC0 photogrammetry scan via Track A asset kit (scripts/asset_kit_batch.py)"
CONCEPT_DIR = "D:/AI-Runs/VastCore/fjord-nano-banana-exp/concepts"

model_sources = json.loads((ROOT / "Assets/Art/Models/model-source.json").read_text(encoding="utf-8"))
A4_PARTS = {
    entry["layoutPart"]["name"]: entry["layoutPart"]
    for entry in model_sources["files"]
    if entry["fbx"].startswith(("NAT/nat_granite_slab/", "NAT/nat_alpine_conifer/")) and "layoutPart" in entry
}


# ---------------------------------------------------------------- helpers

def interp(table, z):
    if z <= table[0][0]:
        return table[0][1:]
    for (z0, *a), (z1, *b) in zip(table, table[1:]):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            t = t * t * (3.0 - 2.0 * t)
            return [lerp(u, v, t) for u, v in zip(a, b)]
    return table[-1][1:]


def bell(delta, radius):
    t = delta / max(radius, 1e-4)
    return math.exp(-t * t)


def n2(x, z, scale, seed=0.0):
    return noise(Vector((x * scale, z * scale, seed)))


def fbm(x, z, base_scale, octaves=4, seed=1.3):
    val = 0.0
    amp = 0.5
    freq = base_scale
    norm = 0.0
    for i in range(octaves):
        val += amp * n2(x, z, freq, seed + i * 7.3)
        norm += amp
        freq *= 2.07
        amp *= 0.5
    return val / max(norm, 1e-5)


def ridged(x, z, base_scale, octaves=3, seed=2.7):
    val = 0.0
    amp = 0.5
    freq = base_scale
    norm = 0.0
    for i in range(octaves):
        r = 1.0 - abs(n2(x, z, freq, seed + i * 5.9))
        val += amp * r * r
        norm += amp
        freq *= 2.13
        amp *= 0.48
    return val / max(norm, 1e-5)


def clamp01(v):
    return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)


# ---------------------------------------------------------------- S-curve fjord layout

# (z, centre_x, half_width) in metres.
INLET = [
    (-900, 145.0, 185.0),
    (-450, 82.0, 142.0),
    (-160, 42.0, 118.0),
    (0, 18.0, 112.0),
    (160, 2.0, 110.0),
    (365, -24.0, 116.0),
    (625, -42.0, 108.0),
    (920, 48.0, 94.0),
    (1320, 145.0, 84.0),
    (1780, 42.0, 78.0),
    (2350, -110.0, 72.0),
    (3100, -185.0, 64.0),
]

# Two slender white waterfalls on the right-bank sheer wall.
# WF1 is nearer/right in views 01/03/04 with a large boulder fan and upper plateau feeder stream (02).
# WF2 is further/left in views 01/03/04 with a mid-sized boulder fan.
WATERFALLS = [
    dict(id="wf1", z=365.0, rim_dist=36.0, lip_y=268.0, fan_peak_y=42.0, fan_rx=44.0, fan_rz=66.0,
         protrude=22.0, width=7.8, mist_r=20.0),
    dict(id="wf2", z=625.0, rim_dist=38.0, lip_y=282.0, fan_peak_y=36.0, fan_rx=38.0, fan_rz=54.0,
         protrude=18.0, width=6.4, mist_r=16.5),
]


def inlet(z):
    cx, hw = interp(INLET, z)
    return cx, hw


def shore_x(z, side):
    cx, hw = inlet(z)
    # Subtle natural headland / cove undulation along each shoreline.
    wobble = 14.0 * n2(z, side * 19.0, 0.0042, 4.1) + 5.5 * n2(z, side * 7.0, 0.015, 9.2)
    if side < 0:
        # Left foreground rocky headland projecting subtly into the inlet around z=18..75 m (matches 01, 03).
        wobble -= 14.0 * bell(z - 42.0, 58.0)
        # Left downstream forested headland visible in 05 reverse view.
        wobble -= 16.0 * bell(z + 185.0, 95.0)
        return cx - hw - wobble
    else:
        # Keep waterfall cliff zone cleaner so the sheer wall & fans read sharply.
        wf_calm = 1.0 - 0.65 * max(bell(z - 365.0, 110.0), bell(z - 625.0, 100.0))
        return cx + hw + wobble * wf_calm


def wf_notch_mask(z, d):
    """Stream groove across the right-bank plateau feeding WF1 (matching 02 aerial view)."""
    # Curve from (d=290, z=215) to (d=32, z=365)
    t = clamp01((d - 30.0) / 260.0)
    z_stream = 365.0 - 150.0 * (t ** 0.85) + 18.0 * math.sin(t * math.pi * 1.4)
    return bell(z - z_stream, 11.0 + 9.0 * t) * smooth(24.0, 48.0, d) * (1.0 - smooth(290.0, 380.0, d))


def fan_height(x, z):
    """Return (height_add, fan_mask, wetness_mask) from the two right-bank talus/boulder fans."""
    cx, hw = inlet(z)
    rx = shore_x(z, 1)
    h_add = -999.0
    mask = 0.0
    wet = 0.0
    for wf in WATERFALLS:
        dz = (z - wf["z"]) / wf["fan_rz"]
        dx_centre = (rx + 18.0) - wf["protrude"] * 0.4
        dx = (x - dx_centre) / wf["fan_rx"]
        r = math.hypot(dx, dz)
        if r < 1.65:
            # Conical apron steep against the cliff, tapering below sea level into the inlet.
            cone = wf["fan_peak_y"] * (1.0 - smooth(0.0, 1.32, r))
            cone += 5.5 * (0.5 + 0.5 * fbm(x, z, 0.06, 3, 12.1)) * (1.0 - smooth(0.25, 1.25, r))
            # Shallow braided stream channel down the fan centre.
            channel_cut = 3.2 * bell(z - wf["z"], 7.5 + 10.0 * smooth(rx + 12.0, rx - wf["protrude"], x))
            candidate = cone - channel_cut - 6.0 * smooth(0.88, 1.45, r)
            if candidate > h_add:
                h_add = candidate
            local_mask = 1.0 - smooth(0.62, 1.20, r)
            mask = max(mask, local_mask)
            local_wet = bell(z - wf["z"], 11.0) * smooth(rx - wf["protrude"] - 4.0, rx + 2.0, x) * (1.0 - smooth(rx + 28.0, rx + 42.0, x))
            wet = max(wet, local_wet)
    return h_add, mask, wet


def height(x, z):
    """Unified terrain elevation in metres (Y=0 sea level)."""
    lx = shore_x(z, -1)
    rx = shore_x(z, 1)
    mid = 0.5 * (lx + rx)
    half = max(30.0, 0.5 * (rx - lx))

    # Deep U-shaped fjord bathymetery below sea level.
    if lx <= x <= rx:
        u = abs(x - mid) / half  # 0 at centre, 1 at shoreline
        # Steep drop on right cliff side, gentler rocky shelf on left foreground side.
        shelf_right = smooth(0.82, 1.0, u) if x > mid else smooth(0.76, 1.0, u)
        base_y = lerp(-26.0, 0.0, shelf_right)
        # Subtle rocky shallows near the left foreground shoreline (ground view 03).
        if x < mid:
            near_left = bell(z - 22.0, 75.0) * smooth(0.66, 1.0, u)
            base_y = max(base_y, lerp(-3.8, -0.1, near_left))
        base_y += 0.45 * fbm(x, z, 0.08, 2, 3.2) * shelf_right
        # Allow right-bank boulder fans to protrude out into the fjord.
        f_h, f_mask, _ = fan_height(x, z)
        if f_mask > 0.01:
            base_y = max(base_y, f_h)
        return base_y

    macro = fbm(x, z, 0.0022, 4, 1.7)
    detail = fbm(x, z, 0.016, 3, 6.4)
    ribs = ridged(x, z, 0.0085, 3, 11.3)

    if x < lx:
        d = lx - x  # metres inland on LEFT bank
        shore_fade = smooth(0.0, 24.0, d)
        # Gentle rocky shelf -> forested talus apron -> steeper upper metamorphic wall -> glaciated ridge.
        shelf = 18.0 * smooth(0.0, 26.0, d)
        apron = 118.0 * smooth(16.0, 210.0, d)
        upper_cliff = 152.0 * smooth(175.0, 315.0, d)
        plateau = 95.0 * smooth(295.0, 620.0, d)

        # Keep overview vantage ridge around (-235, -135) commanding (~195-210 m ASL) with clear sightline.
        overview_ridge = 72.0 * bell(x + 245.0, 125.0) * bell(z + 135.0, 155.0) * shore_fade
        # Lower foreground headland gentle bench so `ground` (03) sees across wide water without left wall blocking frame.
        headland_ease = 1.0 - 0.56 * bell(z - 22.0, 95.0) * smooth(6.0, 120.0, d)
        # Tall left-side fjord wall further upstream (seen in 01, 02, 03).
        upstream_rise = smooth(210.0, 760.0, z) * 105.0 * smooth(45.0, 235.0, d)
        # Reverse view opposite cliff massif near z=-260..120 (seen in 05).
        opp_massif = 68.0 * bell(z + 180.0, 240.0) * smooth(115.0, 320.0, d)

        y = (shelf * headland_ease + apron * headland_ease + upper_cliff + plateau + upstream_rise + overview_ridge + opp_massif)
        # Natural rocky ribs and glaciated saddles on the left wall.
        saddle = 1.0 - 0.28 * bell(z - 430.0, 140.0) * smooth(120.0, 360.0, d)
        y *= saddle
        steep_amt = smooth(120.0, 240.0, d) * (1.0 - smooth(380.0, 560.0, d))
        y += macro * (22.0 + 38.0 * smooth(80.0, 380.0, d)) * shore_fade
        y += (ribs - 0.45) * 38.0 * steep_amt
        y += detail * (1.2 + 8.5 * smooth(15.0, 120.0, d)) * smooth(0.0, 14.0, d)

        # Slight flatten right under overview camera foot so overlook rock outcrop sits cleanly.
        y = lerp(y, 198.0 + 2.5 * detail, 0.35 * bell(x + 235.0, 26.0) * bell(z + 125.0, 28.0) * shore_fade)
        return max(0.0, y)

    else:
        d = x - rx  # metres inland on RIGHT bank
        shore_fade_r = smooth(0.0, 14.0, d)
        # Dramatic sculpted headland dome around the twin waterfalls (01, 03, 04), dropping into saddles on either side!
        base_top = 205.0 + 35.0 * smooth(-120.0, 260.0, z)
        wf_dome = 96.0 * bell(z - 520.0, 210.0) + 52.0 * bell(z - 340.0, 130.0)
        upstream_drop = -58.0 * smooth(730.0, 960.0, z) + 88.0 * smooth(980.0, 1360.0, z)
        cliff_top = base_top + wf_dome + upstream_drop + 26.0 * macro
        wall = cliff_top * smooth(0.0, 62.0, d)
        # Sheer face right across the twin waterfalls (62 m -> 42 m rise zone).
        wf_steep = max(bell(z - 365.0, 130.0), bell(z - 625.0, 115.0))
        sheer_wall = cliff_top * smooth(0.0, 42.0, d)
        y = lerp(wall, sheer_wall, 0.78 * wf_steep)

        # Undulating glaciated high plateau inland behind the cliff rim.
        plateau_rise = 135.0 * smooth(120.0, 680.0, d)
        y += plateau_rise + macro * 42.0 * smooth(50.0, 220.0, d)

        # Vertical fracture ribs & horizontal rock ledge steps on the sheer face.
        face_band = smooth(2.0, 10.0, d) * (1.0 - smooth(52.0, 95.0, d))
        vert_joint = ridged(z * 1.35, y * 0.16, 0.045, 3, 21.4)
        horiz_ledge = math.sin(y * 0.145 + n2(z, y, 0.03, 5.1) * 1.8)
        y += (vert_joint - 0.5) * 24.0 * face_band
        y += horiz_ledge * 5.2 * face_band
        y += detail * (1.8 + 10.0 * smooth(8.0, 80.0, d)) * shore_fade_r

        # Carve shallow notches at the two waterfall lips + plateau feeder stream for WF1 (seen in 02).
        for wf in WATERFALLS:
            notch = bell(z - wf["z"], 13.0) * smooth(14.0, 36.0, d) * (1.0 - smooth(42.0, 76.0, d))
            y -= 10.0 * notch
        y -= 12.0 * wf_notch_mask(z, d)

        # Keep right-bank plateau rim around reverse overlook camera (z=505, d=48) elevated & open toward -Z.
        rev_flat = bell(z - 505.0, 28.0) * bell(d - 48.0, 20.0) * shore_fade_r
        y = lerp(y, max(y, 338.0 + 2.5 * detail), 0.45 * rev_flat)

        # Merge the conical angular boulder/talus fans at the foot of both waterfalls.
        f_h, f_mask, _ = fan_height(x, z)
        if f_mask > 0.01:
            y = max(y, f_h)
        return max(0.0, y)


def slope_normal_y(x, z, eps=2.0):
    dx = (height(x + eps, z) - height(x - eps, z)) / (2.0 * eps)
    dz = (height(x, z + eps) - height(x, z - eps)) / (2.0 * eps)
    return 1.0 / math.sqrt(1.0 + dx * dx + dz * dz)


def classify_terrain(x, z, y):
    """Return (material_slot, (rock_R, moss_G, scree_B, exposure_A))."""
    lx = shore_x(z, -1)
    rx = shore_x(z, 1)
    ny = slope_normal_y(x, z, 2.5 if -40 <= z <= 760 else 5.0)
    noise_m = fbm(x, z, 0.025, 3, 17.3)
    fine = n2(x, z, 0.14, 29.1)

    f_h, f_mask, f_wet = fan_height(x, z)
    on_fan = f_mask > 0.18 and y < 56.0

    # Steep rock faces always expose dark blue-grey gneiss.
    steep_rock = 1.0 - smooth(0.56, 0.78, ny)
    # High glaciated plateaus mix exposed bedrock with alpine moss.
    high_bare = smooth(255.0, 375.0, y + 40.0 * noise_m) * (0.45 + 0.55 * smooth(-0.2, 0.35, noise_m))

    rock = max(steep_rock, high_bare * 0.78)
    moss = (1.0 - rock) * smooth(1.2, 9.0, y + 4.0 * fine) * (1.0 - smooth(310.0, 420.0, y))
    scree = 0.0

    # Shoreline intertidal wet stone & pebble band.
    if y < 3.4:
        shore_b = 1.0 - smooth(0.6, 3.4, y)
        scree = max(scree, shore_b * 0.85)
        rock = max(rock, shore_b * 0.52)
        moss *= smooth(1.1, 3.6, y)

    # Underwater bed is dark cobble/rock.
    if y < 0.0:
        scree = 0.78
        rock = 0.55
        moss = 0.0

    # Angular boulder/talus fans beneath both waterfalls.
    if on_fan:
        scree = max(scree, f_mask * 0.92)
        rock = max(rock, f_mask * 0.42)
        moss *= 1.0 - f_mask * 0.75

    # Gentle left shoreline zone designated for Meadow grassScatter near ground camera.
    in_meadow = (x < lx - 1.5 and x > lx - 58.0 and -28.0 <= z <= 145.0 and y >= 0.8 and ny > 0.62)
    if in_meadow:
        moss = max(moss, 0.82)
        scree *= 0.35

    # Normalise RGB weights while keeping contrast crisp for HeightBlend3.
    total = rock + moss + scree
    if total < 1e-4:
        r, g, b = 0.6, 0.3, 0.1
    else:
        r, g, b = rock / total, moss / total, scree / total

    # Exposure / darkening (A): wet dark seepage streaks around both waterfalls & concave gullies.
    exposure = 0.88 + 0.12 * noise_m
    if y < 2.2:
        exposure *= lerp(0.56, 1.0, smooth(-0.2, 2.2, y))
    if x > rx - 8.0 and x < rx + 95.0:
        for wf in WATERFALLS:
            seep = bell(z - wf["z"], 26.0) * smooth(rx - 4.0, rx + 8.0, x) * (1.0 - smooth(rx + 60.0, rx + 90.0, x))
            streak = 0.5 + 0.5 * n2(z, y * 0.08, 0.16, 33.7)
            exposure *= 1.0 - 0.50 * seep * (0.45 + 0.55 * streak)
    # Plateau stream channel darkening leading into WF1.
    if x > rx + 25.0:
        stream_wet = wf_notch_mask(z, x - rx)
        exposure *= 1.0 - 0.38 * stream_wet
    # Darker rock creases on sheer cliff faces.
    exposure *= lerp(0.68, 1.0, smooth(-0.35, 0.4, ridged(z, y, 0.03, 2, 41.0)))
    exposure = max(0.32, min(1.0, exposure))

    slot = "Meadow" if in_meadow else "Ground"
    return slot, (round(r, 4), round(g, 4), round(b, 4), round(exposure, 4))


# ---------------------------------------------------------------- mesh builders

def build_terrain():
    xs = (
        span(-920, -320, 30)
        + span(-320, -145, 10)[1:]
        + span(-145, -72, 3.0)[1:]
        + span(-72, 72, 9.0)[1:]
        + span(72, 225, 3.5)[1:]
        + span(225, 420, 12)[1:]
        + span(420, 920, 32)[1:]
    )
    zs = (
        span(-650, -210, 28)
        + span(-210, -30, 10)[1:]
        + span(-30, 125, 3.2)[1:]
        + span(125, 250, 8.0)[1:]
        + span(250, 740, 4.5)[1:]
        + span(740, 1180, 16)[1:]
        + span(1180, 1680, 28)[1:]
    )
    mesh = Mesh()
    width = len(xs)
    for z in zs:
        for x in xs:
            y = height(x, z)
            mesh.vertex((x, y, z))
            mesh.paint.append(classify_terrain(x, z, y)[1])
    for row in range(len(zs) - 1):
        for col in range(width - 1):
            a = row * width + col
            cx, cz = 0.5 * (xs[col] + xs[col + 1]), 0.5 * (zs[row] + zs[row + 1])
            cy = 0.5 * (mesh.points[a][1] + mesh.points[a + width + 1][1])
            slot = classify_terrain(cx, cz, cy)[0]
            mesh.face((a, a + width, a + width + 1, a + 1), slot, shaded=True)
    return mesh


def build_water():
    mesh = Mesh()
    zs = (
        span(-880, -100, 30)
        + span(-100, 160, 8)[1:]
        + span(160, 760, 8)[1:]
        + span(760, 1800, 24)[1:]
        + span(1800, 3200, 50)[1:]
    )
    across = 22
    rows = []
    uv_rows = []
    for z in zs:
        lx = shore_x(z, -1) - 18.0
        rx = shore_x(z, 1) + 22.0
        row = []
        uv_row = []
        for i in range(across + 1):
            side = -1.0 + 2.0 * i / across
            x = lerp(lx, rx, i / across)
            row.append(mesh.vertex((x, 0.0, z)))
            rapid = 0.035 + 0.015 * smooth(200.0, 900.0, z)
            # Local whitewater foam plumes where both waterfall fans discharge into the fjord.
            for wf in WATERFALLS:
                d_entry = math.hypot(x - (shore_x(wf["z"], 1) - wf["protrude"] * 0.72), (z - wf["z"]) * 0.75)
                rapid = max(rapid, 0.86 * math.exp(-(d_entry / 22.0) ** 2))
            uv_row.append((round(side, 4), round(min(1.0, rapid), 4)))
        rows.append(row)
        uv_rows.append(uv_row)
    for (a, b), (ua, ub) in zip(zip(rows, rows[1:]), zip(uv_rows, uv_rows[1:])):
        for i in range(across):
            mesh.face((a[i], b[i], b[i + 1], a[i + 1]), "FjordWater",
                      uv=[ua[i], ub[i], ub[i + 1], ua[i + 1]], shaded=True)
    return mesh


def build_far_ridges():
    """Continuous 3D glacial cirque mountains and outer fjord ridges (no photo backdrop)."""
    mesh = Mesh()
    centre = (-20.0, 760.0)
    angles = [math.radians(a) for a in span(-180, 180, 0.95)]
    radii = [980, 1090, 1210, 1340, 1480, 1630, 1790, 1960, 2140, 2330, 2530, 2740, 2960, 3200]
    grid = []
    for r in radii:
        row = []
        for a in angles:
            x = centre[0] + r * math.sin(a)
            z = centre[1] + r * math.cos(a)
            inlet_cx, inlet_hw = inlet(max(-900.0, min(3100.0, z)))
            corridor = bell(x - inlet_cx, inlet_hw * 1.65 + 90.0)
            head_wall = smooth(2100.0, 3100.0, z)
            rise = smooth(980.0, 2300.0, r)
            rg = ridged(x, z, 0.00095, 3, 7.2)
            fb = fbm(x, z, 0.0008, 4, 14.5)
            base_ridge = (235.0 + 215.0 * rg + 150.0 * (0.5 + 0.5 * fb)) * rise
            cirque_peaks = (210.0 + 140.0 * rg) * head_wall * smooth(1200.0, 2400.0, r)
            skirt = lerp(-45.0, 14.0, smooth(980.0, 1280.0, r))
            y = skirt + (base_ridge + cirque_peaks) * (1.0 - 0.72 * corridor * (1.0 - head_wall * 0.80))
            row.append(mesh.vertex((x, y, z)))

            # Fine-grained late-summer snow patches tucked into high gullies/cirques (no giant white capes).
            gully = fbm(x, z, 0.0055, 4, 3.8)
            couloir = ridged(x, z, 0.0038, 3, 19.4)
            snow_alt = smooth(395.0, 560.0, y + 75.0 * gully)
            snow = snow_alt * smooth(0.46, 0.78, couloir * 0.65 + (0.5 + 0.5 * gully) * 0.35) * 0.78
            rock = smooth(145.0, 255.0, y + 35.0 * fb) * (1.0 - snow)
            forest = max(0.0, 1.0 - rock - snow)
            exposure = lerp(0.56, 0.96, max(rock * 0.74, snow))
            mesh.paint.append((round(rock, 4), round(forest, 4), round(snow, 4), round(exposure, 4)))
        grid.append(row)
    cols = len(angles)
    for inner, outer in zip(grid, grid[1:]):
        for i in range(cols - 1):
            mesh.face((inner[i], outer[i], outer[i + 1], inner[i + 1]), "FarRidge", shaded=True)
    return mesh


def write_waterfall_texture(folder):
    """Author a seamless RGBA vertical feathered water-streak texture for FjordWaterfalls.fbx."""
    size = 256
    out = folder / "WaterfallStreak.png"

    def pixel(u, v):
        # Soft horizontal fade so ribbons have zero hard polygon edges.
        edge = smooth(0.0, 0.24, u) * smooth(0.0, 0.24, 1.0 - u)
        # Layered vertical falling streaks.
        s1 = 0.5 + 0.5 * math.sin(u * 26.0 + n2(u * 6.0, v * 3.0, 1.0, 2.1) * 3.2)
        s2 = 0.5 + 0.5 * n2(u * 14.0, v * 2.2, 1.0, 8.7)
        s3 = 0.5 + 0.5 * n2(u * 32.0, v * 5.0, 1.0, 15.3)
        streak = 0.35 + 0.42 * s1 + 0.28 * s2 + 0.20 * s3
        alpha = clamp01(edge * streak)
        # Bright cool-white foam (linearly balanced so it does not clip under ACES sun).
        lum = lerp(0.84, 0.98, s2)
        return (pixel8(lum * 0.96), pixel8(lum * 0.98), pixel8(lum), pixel8(alpha))

    write_rgba(out, size, pixel)
    write_json(folder / "texture-source.json", {
        "files": [
            {
                "file": "WaterfallStreak.png",
                "license": "VastCore original procedural",
                "source": "scripts/build-fjord-valley.py write_waterfall_texture()",
                "purpose": "Vertical feathered RGBA waterfall foam ribbon mask",
            },
            {
                "file": "WaterfallMist.png",
                "license": "VastCore original procedural",
                "source": "scripts/build-fjord-valley.py write_waterfall_texture()",
                "purpose": "Soft radial RGBA plunge mist veil mask",
            },
        ]
    })

    mist_out = folder / "WaterfallMist.png"

    def mist_pixel(u, v):
        dx, dy = (u - 0.5) * 2.0, (v - 0.5) * 2.0
        r = math.hypot(dx, dy)
        falloff = (1.0 - smooth(0.18, 0.96, r)) ** 1.4
        wisps = 0.55 + 0.45 * fbm(u * 4.5, v * 4.5, 1.0, 3, 19.2)
        alpha = clamp01(falloff * wisps)
        return (pixel8(0.94), pixel8(0.97), pixel8(1.0), pixel8(alpha))

    write_rgba(mist_out, size, mist_pixel)


def add_ribbon(mesh, spine, widths, slot, v_scale=0.04):
    """Build a curved ribbon mesh facing outward (-X / riverward) along a list of (x, y, z) points."""
    rows = []
    vs = []
    acc = 0.0
    prev = None
    for i, (px, py, pz) in enumerate(spine):
        if prev is not None:
            acc += math.dist(prev, (px, py, pz))
        prev = (px, py, pz)
        hw = widths[i] * 0.5
        a = mesh.vertex((px - 0.8, py, pz - hw))
        b = mesh.vertex((px - 0.8, py, pz + hw))
        rows.append((a, b))
        vs.append(acc * v_scale)
    for i in range(len(rows) - 1):
        (a0, a1), (b0, b1) = rows[i], rows[i + 1]
        v0, v1 = vs[i], vs[i + 1]
        mesh.face((a0, b0, b1, a1), slot, uv=[(0.0, v0), (0.0, v1), (1.0, v1), (1.0, v0)], shaded=True)


def find_cliff_front_x(y_target, z0, rx):
    """March from water (-X) toward the cliff (+X) to locate the exact front rock face at elevation y_target."""
    for probe in span(rx - 22.0, rx + 68.0, 1.0):
        if height(probe, z0) >= y_target:
            return probe
    return rx + 40.0


def build_waterfalls():
    """Twin sheer cliff waterfalls + mist veils + braided talus fan rivulets (matching 01, 03, 04)."""
    mesh = Mesh()
    for wf in WATERFALLS:
        z0 = wf["z"]
        rx = shore_x(z0, 1)
        lip_x = rx + wf["rim_dist"]
        lip_y = height(lip_x, z0)
        # Actual top of the boulder fan sits just above fan_peak_y (~42 m for wf1, ~36 m for wf2).
        foot_y = wf["fan_peak_y"] + 2.0
        steps = 28
        spine = []
        widths = []
        mist_spine = []
        mist_widths = []
        for i in range(steps + 1):
            t = i / steps
            y = lerp(lip_y + 1.0, foot_y, t)
            x_rock = find_cliff_front_x(y, z0, rx)
            # Stay cleanly in front of the rock face from top lip all the way down to the fan crest.
            x = x_rock - (2.8 + 2.6 * math.sin(t * math.pi))
            sway_z = z0 + 2.0 * math.sin(t * math.pi * 1.8 + (0.0 if wf["id"] == "wf1" else 1.4))
            spine.append((x, y, sway_z))
            widths.append(wf["width"] * (0.72 + 1.05 * t))
            mist_spine.append((x - 1.6, y, sway_z))
            mist_widths.append(wf["width"] * (1.35 + 2.15 * t))
        add_ribbon(mesh, spine, widths, "WaterfallCore", v_scale=0.032)
        add_ribbon(mesh, mist_spine, mist_widths, "WaterfallMist", v_scale=0.024)

        # Plunge mist veil cloud cards right at the foot of the waterfall (atop the angular boulder fan).
        px, py, pz = spine[-1]
        for yaw_deg in (0.0, 48.0, -48.0):
            rad = math.radians(yaw_deg)
            cz, cx = math.cos(rad), math.sin(rad)
            mw = wf["mist_r"] * 1.1
            mh = wf["mist_r"] * 1.2
            p0 = mesh.vertex((px - 1.5 - cx * mw * 0.5, py - 4.0, pz - cz * mw * 0.5))
            p1 = mesh.vertex((px - 1.5 + cx * mw * 0.5, py - 4.0, pz + cz * mw * 0.5))
            p2 = mesh.vertex((px - 1.5 + cx * mw * 0.5, py + mh, pz + cz * mw * 0.5))
            p3 = mesh.vertex((px - 1.5 - cx * mw * 0.5, py + mh, pz - cz * mw * 0.5))
            mesh.face((p0, p1, p2, p3), "WaterfallMist", uv=[(0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)], shaded=True)

        # Organic meandering whitewater rivulets across the angular boulder fan into the fjord.
        branches = (-0.26, 0.03, 0.30) if wf["id"] == "wf1" else (-0.18, 0.20)
        entry_x = rx - wf["protrude"] * 0.88
        for bi, b_off in enumerate(branches):
            r_spine = []
            r_widths = []
            for i in range(19):
                t = i / 18.0
                bx = lerp(px + 2.2, entry_x, t)
                meander = (4.8 * math.sin(t * math.pi * 3.1 + bi * 2.3)
                           + 2.4 * math.sin(t * math.pi * 6.7 + bi * 1.1)
                           + 3.6 * n2(bx, z0 + bi * 31.0, 0.055, 17.4))
                bz = z0 + b_off * wf["fan_rz"] * (t ** 0.78) + meander * smooth(0.0, 0.25, t)
                by = max(0.28, height(bx, bz) + 0.55)
                r_spine.append((bx, by, bz))
                # Narrower broken braided width, widening gently at sea entry.
                w_var = 0.72 + 0.55 * (0.5 + 0.5 * math.sin(t * math.pi * 4.3 + bi * 1.9))
                r_widths.append(lerp(1.8, 3.8, t) * w_var)
            rows = []
            for i, (bx, by, bz) in enumerate(r_spine):
                hw = r_widths[i] * 0.5
                a = mesh.vertex((bx, by, bz - hw))
                b = mesh.vertex((bx, by, bz + hw))
                rows.append((a, b))
            for i in range(len(rows) - 1):
                (a0, a1), (b0, b1) = rows[i], rows[i + 1]
                mesh.face((a0, b0, b1, a1), "WaterfallCore",
                          uv=[(0.0, i * 0.28), (0.0, (i + 1) * 0.28), (1.0, (i + 1) * 0.28), (1.0, i * 0.28)], shaded=True)

        # Secondary slender trickle slightly south-left on the WF2 cliff side (as seen in 04).
        if wf["id"] == "wf2":
            s_z = z0 + 96.0
            s_rx = shore_x(s_z, 1)
            s_spine = []
            s_widths = []
            for i in range(14):
                t = i / 13.0
                sy = lerp(112.0, 2.0, t)
                sx = find_cliff_front_x(sy, s_z, s_rx) - 2.6
                s_spine.append((sx, sy, s_z + 1.4 * math.sin(t * 4.0)))
                s_widths.append(lerp(2.6, 5.4, t))
            add_ribbon(mesh, s_spine, s_widths, "WaterfallCore", v_scale=0.05)

    return mesh


# ---------------------------------------------------------------- shared asset helpers

def scan_surface(slot, folder, tint="#D2D0C8", smoothness=0.2, strength=0.9):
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
}

ROCK_TINT = {
    "rock_moss_set_01": "#A6B0BA",
    "coastal_cliff_02": "#A8B2BC",
    "coastal_cliff_01": "#9FA9B4",
    "coast_rocks_05": "#98A2AC",
    "mountainside": "#A4AEB8",
    "namaqualand_boulder_04": "#9CA6B0",
    "boulder_01": "#ACB6BE",
    "rock_face_01": "#A8B2BC",
    "rock_face_02": "#9EA9A5",
    "rock_moss_set_02": "#99A69E",
}


def ground_min(x, z, r=1.8):
    return min(height(x + dx, z + dz) for dx in (-r, 0.0, r) for dz in (-r, 0.0, r))


def rock(name, kind, x, z, *, yaw, scale, sink, role="cluster", y=None, detail=(0.24, 0.55, 24.0), tint=None):
    base = ground_min(x, z, max(1.2, scale * 1.4)) if y is None else y
    if kind in A4_PARTS:
        asset = A4_PARTS[kind]
        material = dict(asset["materials"][0], tint=tint or "#AAB4BE", smoothness=0.20, normalStrength=0.72)
        result = part(name, role, asset["asset"], lod1=asset["lod1"], position=(x, base - sink, z), yaw=yaw,
                      scale=scale, materials=[material], lod0_height=0.06,
                      source=f"{asset['source']} and ambientCG Rock046L (CC0); Track A-4")
    else:
        folder, slot, texture = ROCKS[kind]
        stem = f"{NAT}/{folder}/{folder}__{kind}"
        material = scan_surface(slot, texture, tint or ROCK_TINT.get(texture, "#A4AEB8"), 0.20, 0.78)
        result = part(name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx", position=(x, base - sink, z), yaw=yaw,
                      scale=scale, materials=[material], source=SCAN, lod0_height=0.06)
    if detail and detail[0] > 0:
        result["detailNormalStrength"] = detail[0]
        result["detailNormalMetres"] = detail[1]
        result["detailNormalFade"] = detail[2]
    return result


PEBBLES = {
    "waterline_cobbles": ("DS011_Baked_ganges_river_pebbles", "ganges_river_pebbles", "#8F9499"),
    "dry_trail_pebbles": ("DS011_Baked_dry_river_pebbles", "dry_river_pebbles", "#969A9E"),
}


def pebbles(name, kind, x, z, yaw, scale, sink=0.05):
    slot, texture, default_tint = PEBBLES[kind]
    stem = f"{NAT}/nat_river_pebble_patch/nat_river_pebble_patch__{kind}"
    return part(name, "cluster", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
                position=(x, height(x, z) - sink, z), yaw=yaw, scale=scale,
                materials=[scan_surface(slot, texture, default_tint, 0.28, 0.9)], source=SCAN, lod0_height=0.04)


def fir(name, kind, x, z, yaw, scale, *, ground=None, lod0_height=0.10):
    asset = A4_PARTS[kind]
    if ground is None:
        ground = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (1.0, 0), (-1.0, 0), (0, 1.0), (0, -1.0)))
    return part(name, "context", asset["asset"], lod1=asset["lod1"], position=(x, ground - 0.35 * scale, z),
                yaw=yaw, scale=scale, materials=asset["materials"],
                source=f"{asset['source']} (CC0); Track A-4", lod0_height=lod0_height)


def fir_grove(name, kind, x, z, scale=1.0, yaw=None):
    width, depth = ((9.5, 8.0) if kind == "far_fir_stand_9" else (19.6, 5.3))
    width *= scale
    depth *= scale
    if yaw is None:
        dx = height(x + 4, z) - height(x - 4, z)
        dz = height(x, z + 4) - height(x, z - 4)
        yaw = math.degrees(math.atan2(dx, dz))
    rad = math.radians(yaw)
    c, s = math.cos(rad), math.sin(rad)
    ground = min(height(x + u * c + v * s, z - u * s + v * c)
                 for u in (-width * 0.7, 0.0, width * 0.7) for v in (-depth * 0.7, 0.0, depth * 0.7))
    return fir(name, kind, x, z, yaw, scale, ground=ground, lod0_height=0.07)


BEECH_MATERIALS = [
    surface("broadleaf_bark", "#746C5E", f"{BEECH_BARK}_diff_1k.jpg", f"{BEECH_BARK}_nor_gl_1k.jpg", "",
            1.0, 0.16, 0.85),
    dict(slot="plane_tree_leaves", tint="#86A454", color=BEECH_LEAF, cutoff=0.42, smoothness=0.22),
]


def birch_like(name, mature, x, z, yaw, scale):
    folder = "nat_forest_beech_mature" if mature else "nat_forest_beech_young"
    stem = f"{NAT}/{folder}/{folder}__0"
    ground = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (0.8, 0), (-0.8, 0), (0, 0.8), (0, -0.8)))
    return part(name, "context", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
                position=(x, ground - 0.25 * scale, z), yaw=yaw, scale=scale,
                materials=BEECH_MATERIALS, foliage=["plane_tree_leaves"],
                source="VastCore NAT deciduous tree (CC0 Plane/Jacaranda textures); birch/alder shoreline stand-in",
                lod0_height=0.08)


SEARSIA_BARK = surface(
    "DS011_Baked_searsia_lucida", "#7E786A", f"{SEARSIA}_Color.jpg", f"{SEARSIA}_NormalGL.jpg",
    f"{SEARSIA}_arm.png", 1.0, 0.18, 0.85,
)
SEARSIA_BARK["packed"] = True
SEARSIA_MATERIALS = [
    SEARSIA_BARK,
    dict(slot="DS011_Baked_searsia_lucida_cutout", tint="#748A4C", color=f"{SEARSIA}_cutout_Color.png",
         cutoff=0.42, smoothness=0.18),
]


def scan_shrub(name, x, z, yaw, scale):
    stem = f"{NAT}/nat_coastal_shrub/nat_coastal_shrub__low_searsia"
    ground = min(height(x + dx, z + dz) for dx, dz in ((0, 0), (0.6, 0), (-0.6, 0), (0, 0.6), (0, -0.6)))
    return part(name, "context", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
                position=(x, ground - 0.14 * scale, z), yaw=yaw, scale=scale,
                materials=SEARSIA_MATERIALS, foliage=["DS011_Baked_searsia_lucida_cutout"],
                source=SCAN, lod0_height=0.05)


GRASS_MATERIALS = [
    dict(slot="Leaf", tint="#6C7D46", smoothness=0.22),
    dict(slot="Stem", tint="#7D7B4A", smoothness=0.24),
    dict(slot="Seed", tint="#96905C", smoothness=0.15),
    dict(slot="*", tint="#697944", smoothness=0.21),
]


def tussock(name, kind, x, z, yaw, scale):
    stem = f"{NAT}/nat_grass_tussock/nat_grass_tussock__{kind}"
    return part(name, "cover", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
                position=(x, height(x, z) - 0.05, z), yaw=yaw, scale=scale,
                materials=GRASS_MATERIALS,
                source="VastCore grass tussock kit (scripts/blender/build_grass_tussocks.py)",
                lod0_height=0.04)


# ---------------------------------------------------------------- placement

def place_all(rng, ground_eye):
    parts = []
    gx, gz = ground_eye[0], ground_eye[2]

    # 1. Near-field shoreline boulders, wet rock slabs, cobbles & shrubs around `ground` camera (03_waterline_eyelevel).
    # Keep direct center sightline clear; frame left rocky bank and lower-right shallow water with deeply grounded scan rocks.
    for i, (dz, dx_off, kind, scale, sink) in enumerate((
        (6.8, 3.6, "wave_cut_shore_rock", 0.95, 0.65),
        (9.5, 5.2, "craggy_weathered_boulder", 1.05, 0.72),
        (12.2, 2.8, "angular_rock_slab", 1.08, 0.68),
        (15.5, 6.0, "wave_cut_shore_rock", 1.15, 0.78),
        (19.0, 3.4, "mossy_rock_group", 1.12, 0.75),
        (23.5, 5.8, "lichen_granite_boulder", 1.18, 0.72),
        (28.0, 3.2, "craggy_weathered_boulder", 1.25, 0.76),
        (33.5, 4.6, "wave_cut_shore_rock", 1.28, 0.80),
        (40.0, 2.2, "angular_rock_slab", 1.32, 0.78),
        (6.2, -3.2, "mossy_rock_group", 1.02, 0.72),
        (11.0, -4.6, "angular_rock_slab", 1.12, 0.76),
        (16.8, -5.8, "lichen_granite_boulder", 1.08, 0.72),
        (13.5, 8.2, "craggy_weathered_boulder", 0.92, 0.85),
        (21.5, 8.6, "angular_rock_slab", 1.02, 0.92),
    )):
        z = gz + dz
        x = shore_x(z, -1) + dx_off
        parts.append(rock(f"Shore rock {i + 1}", kind, x, z, yaw=rng.uniform(0, 360),
                          scale=scale, sink=sink, role="landmark" if i < 6 else "cluster",
                          detail=(0.24, 0.48, 22.0)))

    # Shoreline & submerged cobble patches along the left foreground headland.
    ci = 0
    for z in span(gz + 2.0, gz + 56.0, 3.5):
        lx = shore_x(z, -1)
        for off in (rng.uniform(-2.8, -0.3), rng.uniform(0.6, 4.2)):
            ci += 1
            parts.append(pebbles(f"Shore cobbles {ci}", "waterline_cobbles" if off > -0.5 else "dry_trail_pebbles",
                                 lx + off, z, rng.uniform(0, 360), rng.uniform(1.0, 1.35), sink=0.08))

    # Ground shrubs and grass tussocks flanking the left headland camera (never blocking central sightline).
    shrub_offsets = [
        (4.5, -4.2, 1.4), (7.8, -6.0, 1.5), (12.0, -4.5, 1.35), (16.5, -7.8, 1.6),
        (22.0, -5.8, 1.55), (27.5, -8.2, 1.65), (34.0, -6.5, 1.5), (9.5, -9.2, 1.45),
    ]
    for i, (dz, off, sc) in enumerate(shrub_offsets, 1):
        z = gz + dz
        parts.append(scan_shrub(f"Headland shrub {i}", shore_x(z, -1) + off, z, rng.uniform(0, 360), sc))

    for i in range(20):
        z = gz + rng.uniform(3.0, 36.0)
        x = shore_x(z, -1) + rng.uniform(-9.0, -1.0)
        kind = ("seeded_tall_grass", "lush_meadow_clump", "trailside_short_tuft")[i % 3]
        parts.append(tussock(f"Shore tussock {i + 1}", kind, x, z, rng.uniform(0, 360), rng.uniform(0.85, 1.25)))

    # Framing conifers and birch branches on the left edge of `ground` view (matching 03).
    ground_trees = [
        ("mature_fir_a", -13.5, gz + 12.0, 1.08),
        ("fir_b", -10.5, gz + 20.5, 0.96),
        ("fir_c", -16.0, gz + 29.0, 1.12),
        ("mature_fir_a", -19.5, gz + 38.0, 1.15),
    ]
    for i, (kind, off, z, sc) in enumerate(ground_trees, 1):
        parts.append(fir(f"Ground framing fir {i}", kind, shore_x(z, -1) + off, z, rng.uniform(0, 360), sc))
    for i, (off, z, sc) in enumerate(((-7.5, gz + 11.0, 0.85), (-11.0, gz + 24.0, 0.98), (-8.5, gz + 40.0, 1.05)), 1):
        parts.append(birch_like(f"Ground shoreline birch {i}", i > 1, shore_x(z, -1) + off, z, rng.uniform(0, 360), sc))

    # 2. Overview ridge foreground rocks/shrubs/firs around (-235, -125) (deeply grounded, clear center).
    for i, (dx, dz, kind, sc) in enumerate((
        (16.0, 20.0, "mossy_rock_group", 1.55),
        (-8.0, 22.0, "angular_rock_slab", 1.45),
        (24.0, 32.0, "lichen_granite_boulder", 1.60),
    ), 1):
        parts.append(rock(f"Overview rock {i}", kind, -235.0 + dx, -125.0 + dz, yaw=rng.uniform(0, 360),
                          scale=sc, sink=1.6, detail=(0.24, 0.65, 32.0)))
    for i, (dx, dz, sc) in enumerate(((14.0, 20.0, 1.8), (-6.0, 24.0, 1.7), (24.0, 34.0, 1.9), (6.0, 28.0, 1.6)), 1):
        parts.append(scan_shrub(f"Overview shrub {i}", -235.0 + dx, -125.0 + dz, rng.uniform(0, 360), sc))
    for i, (dx, dz, kind, sc) in enumerate((
        (-16.0, 24.0, "mature_fir_a", 1.18),
        (-26.0, 42.0, "fir_b", 1.24),
        (32.0, 48.0, "fir_c", 1.15),
        (46.0, 74.0, "mature_fir_a", 1.22),
    ), 1):
        parts.append(fir(f"Overview framing fir {i}", kind, -235.0 + dx, -125.0 + dz, rng.uniform(0, 360), sc))

    # 3. Reverse overlook plateau foreground rock/heather/wind-bent conifers around right rim (z=505, d=48).
    rev_x = shore_x(505.0, 1) + 48.0
    rev_z = 505.0
    for i, (dx, dz, kind, sc) in enumerate((
        (-12.0, -22.0, "mossy_rock_group", 1.65),
        (8.0, -20.0, "angular_rock_slab", 1.55),
        (-6.0, -34.0, "craggy_weathered_boulder", 1.60),
    ), 1):
        parts.append(rock(f"Reverse rim rock {i}", kind, rev_x + dx, rev_z + dz, yaw=rng.uniform(0, 360),
                          scale=sc, sink=2.0, detail=(0.24, 0.65, 32.0)))
    for i, (dx, dz, sc) in enumerate(((-8.0, -18.0, 1.8), (-16.0, -22.0, 1.95), (2.0, -24.0, 1.75), (10.0, -22.0, 1.8)), 1):
        parts.append(scan_shrub(f"Reverse rim shrub {i}", rev_x + dx, rev_z + dz, rng.uniform(0, 360), sc))
    for i, (dx, dz, kind, sc) in enumerate((
        (12.0, -34.0, "fir_b", 1.05),
        (-22.0, -48.0, "fir_c", 0.98),
        (20.0, -58.0, "mature_fir_a", 1.08),
    ), 1):
        parts.append(fir(f"Reverse framing fir {i}", kind, rev_x + dx, rev_z + dz, rng.uniform(0, 360), sc))

    # 4. Left-bank dense boreal conifer forest covering talus apron (-360..+1100 m) — high density Nordic spruce carpet.
    for z in span(-360.0, 1080.0, 30.0):
        lx = shore_x(z, -1)
        for band_idx, d_in in enumerate((26.0, 62.0, 102.0, 148.0, 200.0)):
            x = lx - d_in + rng.uniform(-11.0, 11.0)
            zz = z + rng.uniform(-12.0, 12.0)
            if math.hypot(x + 235.0, zz + 125.0) < 34.0:
                continue
            if math.hypot(x - gx, zz - gz) < 26.0:
                continue
            if slope_normal_y(x, zz, 4.0) < 0.54:
                continue
            kind = "far_fir_ridge_14" if band_idx in (1, 2, 3) else "far_fir_stand_9"
            sc = rng.uniform(1.32, 1.82)
            parts.append(fir_grove(f"Left forest {int(z)}_{band_idx}", kind, x, zz, scale=sc))

    # Brighter green deciduous shoreline belt along the gentle left bank only (strict slope/height guard).
    for i, z in enumerate(span(-280.0, 920.0, 30.0), 1):
        x = shore_x(z, -1) - rng.uniform(8.0, 22.0)
        if math.hypot(x - gx, z - gz) < 22.0:
            continue
        if height(x, z) < 1.2 or height(x, z) > 42.0 or slope_normal_y(x, z, 3.0) < 0.68:
            continue
        parts.append(birch_like(f"Left shore deciduous {i}", i % 2 == 0, x, z, rng.uniform(0, 360),
                                rng.uniform(0.95, 1.35)))

    # 5. Right-bank lower cliff toe rock buttresses (large scale, deeply embedded at sea level, no floating spots).
    cliff_specs = [
        ("jointed_rock_wall", 285.0, 6.0, 2.5),
        ("jointed_rock_wall", 455.0, 5.0, 2.6),
        ("jointed_rock_wall", 545.0, 5.0, 2.5),
        ("mountainside_buttress", 230.0, 4.0, 3.4),
        ("mountainside_buttress", 425.0, 4.0, 3.6),
        ("mountainside_buttress", 705.0, 4.0, 3.5),
    ]
    for i, (kind, z, d_in, sc) in enumerate(cliff_specs, 1):
        rx = shore_x(z, 1)
        x = rx + d_in
        dz = 4.0
        tx = shore_x(z + dz, 1) - shore_x(z - dz, 1)
        yaw = math.degrees(math.atan2(-2.0 * dz, tx))
        parts.append(rock(f"Right cliff toe {i}", kind, x, z, yaw=yaw + rng.uniform(-5, 5),
                          scale=sc, sink=4.5, role="landmark", y=0.0, tint="#8C97A4",
                          detail=(0.24, 0.75, 48.0)))

    # Dense angular boulders piling down both waterfall fans and shoreline margins.
    bi = 0
    for wf in WATERFALLS:
        rx = shore_x(wf["z"], 1)
        for j in range(28):
            ang = rng.uniform(-1.22, 1.22)
            rad = rng.uniform(0.16, 0.96)
            bx = rx + 10.0 - wf["protrude"] * 0.45 + math.cos(ang) * wf["fan_rx"] * rad * 0.72
            bz = wf["z"] + math.sin(ang) * wf["fan_rz"] * rad * 0.80
            if height(bx, bz) < 0.2:
                continue
            bi += 1
            kind = ("angular_rock_slab", "craggy_weathered_boulder", "lichen_granite_boulder", "mossy_rock_group")[j % 4]
            parts.append(rock(f"Fan boulder {bi}", kind, bx, bz, yaw=rng.uniform(0, 360),
                              scale=rng.uniform(2.0, 3.9), sink=1.8, role="cluster",
                              detail=(0.24, 0.65, 38.0)))
        # Shoreline birch/shrub clusters strictly on gentle lower fan margins only (no cliff-hanging trees!).
        for side_s in (-1.0, 1.0):
            for k in range(5):
                bz = wf["z"] + side_s * (wf["fan_rz"] * (0.42 + 0.16 * k))
                bx = shore_x(bz, 1) - rng.uniform(2.0, 10.0)
                if height(bx, bz) < 0.6 or height(bx, bz) > 26.0 or slope_normal_y(bx, bz, 3.0) < 0.68:
                    continue
                parts.append(birch_like(f"{wf['id']} fan birch {bi}_{k}", k % 2 == 0, bx, bz,
                                        rng.uniform(0, 360), rng.uniform(0.95, 1.32)))

    # Denser conifers crowning the right-bank plateau rim (scale cue for 300 m cliff wall!).
    for z in span(80.0, 880.0, 38.0):
        rx = shore_x(z, 1)
        for d_in in (64.0, 112.0, 162.0):
            x = rx + d_in + rng.uniform(-11.0, 11.0)
            zz = z + rng.uniform(-12.0, 12.0)
            if abs(zz - 505.0) < 34.0 and abs(x - rev_x) < 32.0:
                continue
            if slope_normal_y(x, zz, 4.0) < 0.62:
                continue
            parts.append(fir_grove(f"Right rim forest {int(z)}_{int(d_in)}", "far_fir_stand_9",
                                   x, zz, scale=rng.uniform(1.15, 1.55)))

    # Right-bank lower forested toe south and north of the sheer waterfall wall (strict slope check).
    for z in (120.0, 170.0, 745.0, 810.0, 880.0, 955.0):
        x = shore_x(z, 1) + rng.uniform(6.0, 18.0)
        if height(x, z) > 0.6 and height(x, z) < 32.0 and slope_normal_y(x, z, 3.0) >= 0.68:
            parts.append(birch_like(f"Right shore deciduous {int(z)}", True, x, z, rng.uniform(0, 360), rng.uniform(1.0, 1.35)))

    return parts


def render_workbench_previews(folder, preview_dir, views):
    """Render fast Workbench 5-view geometry/composition previews (Unity coords -> Blender (-x, -z, y))."""
    import bpy
    preview_dir.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x = 640
    scene.render.resolution_y = 360
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_cavity = True
    scene.world = bpy.data.worlds.new("Sky")
    scene.world.color = (0.58, 0.72, 0.88)

    configs = [
        ("FjordValleyTerrain.fbx", (0.28, 0.34, 0.27, 1.0)),
        ("FjordWaterSurface.fbx", (0.08, 0.22, 0.28, 1.0)),
        ("FjordFarRidges.fbx", (0.42, 0.49, 0.58, 1.0)),
        ("FjordWaterfalls.fbx", (0.94, 0.96, 0.99, 1.0)),
    ]
    for fbx_name, rgba in configs:
        bpy.ops.import_scene.fbx(filepath=str(folder / fbx_name))
        mat = bpy.data.materials.new(fbx_name)
        mat.diffuse_color = rgba
        for obj in bpy.context.selected_objects:
            if obj.type == "MESH":
                obj.data.materials.clear()
                obj.data.materials.append(mat)

    def to_blender(p):
        return Vector((-p[0], -p[2], p[1]))

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.clip_start = 0.5
    cam_data.clip_end = 8000.0
    cam_obj = bpy.data.objects.new("PreviewCam", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    for v in views:
        pos = to_blender(v["eye"])
        tgt = to_blender(v["look"])
        cam_obj.location = pos
        direction = (tgt - pos).normalized()
        cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        # Convert Unity vertical FOV to Blender horizontal sensor fit.
        vfov = math.radians(v["fov"])
        aspect = 16.0 / 9.0
        cam_data.sensor_fit = "HORIZONTAL"
        cam_data.angle = 2.0 * math.atan(math.tan(vfov * 0.5) * aspect)
        out_path = preview_dir / f"preview-{v['id']}.png"
        scene.render.filepath = str(out_path)
        bpy.ops.render.render(write_still=True)
        print(f"PREVIEW: {out_path}", flush=True)


def build(folder, preview_dir=None):
    rng = random.Random(20261227)
    write_waterfall_texture(folder)
    build_terrain().export(folder, "FjordValleyTerrain")
    build_water().export(folder, "FjordWaterSurface")
    build_far_ridges().export(folder, "FjordFarRidges")
    build_waterfalls().export(folder, "FjordWaterfalls")

    ground_layers = [
        rc.surface("Gneiss", "#9AA4B0", f"{CLIFF_DARK}_diff_2k.jpg", f"{CLIFF_DARK}_nor_gl_2k.jpg",
                   f"{CLIFF_DARK}_rough_2k.jpg", 0.016, 0.18, 0.90),
        rc.ambient("Moss", TURF, "#3F5130", 0.12, smoothness=0.12, strength=0.72),
        rc.surface("Scree", "#969CA2", f"{COBBLE}_Color.jpg", f"{COBBLE}_NormalGL.jpg",
                   f"{COBBLE}_Roughness.png", 0.095, 0.22, 0.88),
    ]
    ridge_layers = [
        rc.surface("Rock", "#86909C", f"{MOUNTAIN}_diff_2k.jpg", f"{MOUNTAIN}_nor_gl_2k.jpg",
                   f"{MOUNTAIN}_rough_2k.jpg", 0.008, 0.15, 0.95),
        rc.ambient("Forest", TURF, "#384834", 0.014, smoothness=0.10, strength=0.55),
        rc.surface("Snow", "#EEF4F9", f"{SNOW}_Color.jpg", f"{SNOW}_NormalGL.jpg", "", 0.02, 0.30, 0.35),
    ]

    # 5 views aligned to the 5 accepted Nano Banana concept images.
    gz = 16.0
    gx = shore_x(gz, -1) - 1.8
    ground_eye = (gx, max(1.8, height(gx, gz) + 1.72), gz)

    ox, oz = -235.0, -125.0
    overview_eye = (ox, height(ox, oz) + 5.8, oz)

    aerial_eye = (-118.0, 560.0, -365.0)
    cliff_eye = (-126.0, 42.0, 118.0)

    rx_cam = shore_x(505.0, 1) + 46.0
    rz_cam = 505.0
    reverse_eye = (rx_cam, height(rx_cam, rz_cam) + 18.0, rz_cam)

    views = [
        view("ground", ground_eye, (46.0, 76.0, 495.0), 50),
        view("overview", overview_eye, (28.0, 80.0, 565.0), 52),
        view("aerial", aerial_eye, (18.0, 62.0, 530.0), 50),
        view("cliff", cliff_eye, (86.0, 148.0, 468.0), 50),
        view("reverse", reverse_eye, (-18.0, 42.0, -260.0), 54),
    ]

    water_part = part(
        "Deep glacial fjord water with twin waterfall foam zones",
        "water",
        "FjordWaterSurface.fbx",
        source=ORIGINAL + "; Vastcore/RegionAlpineWater + CC0 CoastalFoam_Mask",
    )
    water_part["riverWater"] = dict(
        enabled=True,
        foam=f"{TEX}/coastal_water/CoastalFoam_Mask.png",
        clearShallows=True,
        reflectionStrength=0.86,
    )

    waterfall_mats = [
        surface("WaterfallCore", "#F4F8FC", "WaterfallStreak.png", "", "", 1.0, 0.30, 0.20, opacity=0.78),
        surface("WaterfallMist", "#EBF2F8", "WaterfallMist.png", "", "", 1.0, 0.18, 0.12, opacity=0.46),
    ]

    parts = [
        part("Fjord valley terrain, left talus slope, right sheer gneiss cliff and fans", "terrain",
             "FjordValleyTerrain.fbx",
             materials=[rc.ambient("Meadow", TURF, "#5B6B44", 0.22)],
             ground_layers=ground_layers),
        water_part,
        part("Far snow-patched glacial cirque ridges", "context", "FjordFarRidges.fbx",
             ground_layers=ridge_layers,
             source=ORIGINAL + " (continuous 3D distant mountains, no photo backdrop)"),
        part("Twin cliff waterfalls, plunge mist and braided fan rivulets", "context", "FjordWaterfalls.fbx",
             materials=waterfall_mats,
             source=ORIGINAL + " + procedural WaterfallStreak.png RGBA"),
    ]
    parts += place_all(rng, ground_eye)

    # Near-field grass scatter along the left rocky headland meadow (`ground` camera).
    grass = [
        dict(
            name="Left headland moss and sedge",
            area=[round(shore_x(-20, -1) - 52, 1), -20, round(shore_x(-20, -1) - 2, 1), -20,
                  round(shore_x(135, -1) - 2, 1), 135, round(shore_x(135, -1) - 52, 1), 135],
            avoid=[],
            slots=["Meadow"],
            spacing=1.15,
            nearSpacing=0.38,
            nearReach=38,
            height=[0.16, 0.38],
            coverage=[0.66, 0.90],
            minNormalY=0.62,
            routeClearance=0.55,
            routeFeather=0.9,
            patchContrast=0.42,
            accent=0.14,
            tint="#72824E",
            seed=41,
            source="RegionPackageGrassScatter on FjordValleyTerrain Meadow slot",
        )
    ]

    walk = []
    for wz in span(gz - 8.0, gz + 48.0, 5.0):
        wx = shore_x(wz, -1) - 3.6
        walk.append({"values": [round(wx, 3), 0, round(wz, 3)]})

    layout = dict(
        label="氷河フィヨルド全体（Nano Banana複数図案実験）",
        reference=f"{CONCEPT_DIR}/03_waterline_eyelevel.png",
        views=views,
        walk=walk,
        parts=parts,
        farClip=4500,
        atmosphere=dict(
            sunIntensity=3.85,
            sunAzimuth=52,
            ambientIntensity=1.72,
            skyIntensity=1.36,
            horizonSharpness=3.2,
            cloudBase=1200,
            cloudTop=4200,
            cloudBrightness=1.48,
            cloudRelief=1.85,
            cloudCover=0.70,
            cloudShadow=0.08,
            cloudSeed=23,
            fogDensity=0.00028,
            fogFalloffMeters=440,
            zenith=[0.36, 0.62, 0.94],
            fog=[0.74, 0.84, 0.94],
        ),
        grassScatter=grass,
    )
    write_json(folder / "layout.json", layout)
    source_manifests(folder, layout["parts"])

    print("=== FJORD CAMERA CLEARANCE ===", flush=True)
    for v in views:
        ex, ey, ez = v["eye"]
        print(f"  {v['id']:8s}: eye=({ex:.1f}, {ey:.1f}, {ez:.1f}) ground={height(ex, ez):.1f} clearance={ey - height(ex, ez):.1f} m", flush=True)
    print(f"Total parts: {len(parts)}", flush=True)
    if preview_dir is not None:
        render_workbench_previews(folder, preview_dir, views)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--preview-dir", type=Path, default=None)
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    options.output.mkdir(parents=True, exist_ok=True)
    build(options.output, options.preview_dir)


if __name__ == "__main__":
    main()
