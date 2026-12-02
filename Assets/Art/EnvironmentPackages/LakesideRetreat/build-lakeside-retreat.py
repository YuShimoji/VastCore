"""Author the ARC-P03 package in Blender.

blender -b --python-exit-code 1 --python Assets/Art/EnvironmentPackages/LakesideRetreat/build-lakeside-retreat.py
The shared Environment Packages browser builds the Unity prefab from layout.json.
Coordinates below are Unity metres. The source recipes own the FBX axis conversion.
"""

from copy import deepcopy
import json
import math
from pathlib import Path
import random
import runpy
import sys


OUT = Path(__file__).resolve().parent
ROOT = OUT.parents[3]
PACKAGES = "Assets/Art/EnvironmentPackages"
SOURCE = f"VastCore; Blender source {PACKAGES}/LakesideRetreat/build-lakeside-retreat.py"
COMMON = runpy.run_path(str(ROOT / "scripts/build-rural-coastal.py"))
SUBURBAN = runpy.run_path(str(ROOT / "scripts/build-urban-suburban-residential.py"))
Mesh = COMMON["Mesh"]
smooth, part, view = (COMMON[name] for name in ("smooth", "part", "view"))
ambient, surface, polyhaven = (COMMON[name] for name in ("ambient", "surface", "polyhaven"))
block, cylinder, quad = (SUBURBAN[name] for name in ("block", "cylinder", "quad"))
noise = COMMON["noise_at"]
TEX = "Assets/Art/Textures"
WOOD = f"{TEX}/CNT/weathered_pine_timber/raw_plank_wall"
STONE = "Assets/Art/ModernCity/Textures/Storefront/Limestone_Mottled_Color.jpg"
PEBBLE = f"{TEX}/NAT/ganges_river_pebbles/ganges_river_pebbles"

COTTAGE_X, COTTAGE_Y, COTTAGE_Z = 0.0, 1.05, 8.0
DECK_Y, PIER_Y = 1.20, .60
PIER_Z = 10.32
BENCH_X, BENCH_Z, BENCH_YAW = 21.94, 11.79, -90
PATH = [(-8.4, -7.0), (-3.3, -5.0), (1.3, -3.3), (4.9, -1.4), (6.65, .4), (6.65, 1.65)]


def read_parts(folder):
    path = ROOT / PACKAGES / folder / "layout.json"
    return json.loads(path.read_text(encoding="utf-8-sig"))["parts"]


def west_bank(z):
    return 12.4 + 3.6 * math.sin(.073 * z) - 2.7 * math.sin(.15 * z) - 4.2 * math.exp(-((z - 35) / 10) ** 2)


def east_bank(z):
    return 123 + 13 * math.cos(.032 * z) + 6 * math.sin(.09 * z)


def shore_distance(x, z):
    return max(west_bank(z) - x, x - east_bank(z), -82.0 + 6 * math.sin(.045 * x) - z,
               z - 108.0 + 8 * math.sin(.037 * x))


def height(x, z):
    land = shore_distance(x, z)
    if land < 0:
        return -5.4 * smooth(0, 24, -land) - 0.20 * smooth(0, 3, -land)
    cottage_slope = .77 - .044 * x + .012 * (z - 8) + .083 * noise(x, z, .21, 5.4)
    near = 1 - smooth(14, 31, math.hypot(x, z - 6))
    hillock = 2.0 + 2.2 * noise(x, z, .028, 8.1)
    far_hills = (18.5 * math.exp(-((x - 146) / 44) ** 2 - ((z - 34) / 73) ** 2)
                 + 25.0 * math.exp(-((x - 98) / 78) ** 2 - ((z - 143) / 29) ** 2)
                 + 13.0 * math.exp(-((x + 58) / 55) ** 2 - ((z - 31) / 72) ** 2))
    land_rise = (hillock + far_hills + .72 * noise(x, z, .11, 4.3)) * smooth(0, 22, land)
    return cottage_slope * near * smooth(0, 4.8, land) + land_rise * (1 - near)


def distance_to_path(x, z):
    distance = math.inf
    for (ax, az), (bx, bz) in zip(PATH, PATH[1:]):
        dx, dz = bx - ax, bz - az
        t = max(0.0, min(1.0, ((x - ax) * dx + (z - az) * dz) / (dx * dx + dz * dz)))
        distance = min(distance, math.hypot(x - ax - t * dx, z - az - t * dz))
    return distance


def ground_type(x, z):
    land = shore_distance(x, z)
    path = 1 - smooth(.58, 1.28, distance_to_path(x, z) + .18 * noise(x, z, .8, 13))
    gravel = max(path, 1 - smooth(.18, 1.82, land))
    herb = (1 - gravel) * (.77 + .20 * noise(x, z, .15, 11))
    soil = max(0.0, 1 - gravel - herb)
    slot = "Lakebed" if land < .38 else "GravelPath" if path > .50 else "Meadow"
    return slot, (soil, herb, gravel, 1.0)


def terrain():
    mesh = Mesh()
    span = COMMON["span"]
    xs = span(-175, -40, 5) + span(-40, -18, 2)[1:] + span(-18, 30, .5)[1:] + span(30, 210, 3)[1:]
    zs = span(-165, -25, 4) + span(-25, -12, 1)[1:] + span(-12, 28, .5)[1:] + span(28, 180, 4)[1:]
    width = len(xs)
    for z in zs:
        for x in xs:
            mesh.vertex((x, height(x, z), z))
            mesh.paint.append(ground_type(x, z)[1])
    for row in range(len(zs) - 1):
        for col in range(len(xs) - 1):
            a = row * width + col
            slot = ground_type((xs[col] + xs[col + 1]) / 2, (zs[row] + zs[row + 1]) / 2)[0]
            mesh.face((a, a + width, a + width + 1, a + 1), slot, shaded=True)
    return mesh


def lake():
    mesh = Mesh()
    quad(mesh, ((1, 0, -96), (1, 0, 121), (153, 0, 121), (153, 0, -96)), "Lake", upward=True,
         uv=((0, 0), (0, 0), (1, 0), (1, 0)))
    return mesh


def foundation():
    """Three exposed faces of the stepped plinth, tied into the hillside at the back."""
    mesh = Mesh()
    rng = random.Random(248)
    for course in range(3):
        top = .851 - course * .196
        bottom = top - .202
        block(mesh, -4.10, bottom - .05, 3.44, 4.12, top - .025, 12.56, "MortarBed")
        for side in (3.41, 12.59):
            x = -3.85 - course % 2 * .27
            while x < 4.18:
                end = min(4.24, x + rng.uniform(.47, .93))
                block(mesh, x, bottom, side - .16, end, top, side + .16,
                      rng.choice(("StoneWarm", "StoneCool", "StoneWarm")), .017)
                x = end + .012
        z = 3.46 + (course % 2) * .19
        while z < 12.53:
            end = min(12.62, z + rng.uniform(.52, .90))
            block(mesh, 3.94, bottom, z, 4.24, top, end, rng.choice(("StoneWarm", "StoneCool")), .018)
            z = end + .011
    return mesh


def cottage(fine):
    """Reuse the weatherboard house recipe and keep its lake-facing opening traversable."""
    source = SUBURBAN["house"]("WeatherboardCottage", fine)
    mesh = Mesh()
    mesh.points = list(source.points)
    for face, slot, uv, shaded in zip(source.faces, source.surfaces, source.texcoords, source.shaded):
        pts = [source.points[index] for index in face]
        door = (slot in {"DarkWood", "GlassLit", "Porcelain", "Cedar"}
                and all(-.435 <= x <= .515 and -4.005 < z < -3.94 for x, _, z in pts))
        if door or slot == "GlassLit":
            continue
        mesh.face(face, slot, uv, shaded)
        if slot == "Siding" and all(y > .285 for _, y, _ in pts):
            # The outer recipe uses one-sided lap siding. Line it while keeping the existing apertures.
            vx = [p[0] for p in pts]
            vz = [p[2] for p in pts]
            if min(vx) > 4.59 or max(vx) < -4.59:
                lining = [(math.copysign(4.43, x), y, z) for x, y, z in pts]
            elif max(vz) < -4.14 or min(vz) > 4.14:
                lining = [(x, y, math.copysign(3.98, z)) for x, y, z in pts]
            else:
                continue
            mesh.face([mesh.vertex(p) for p in reversed(lining)], "InteriorLining")
    block(mesh, -.46, .32, -4.10, -.39, 2.37, -3.225, "DoorCedar", .013)
    block(mesh, -.395, 1.13, -3.34, -.36, 1.17, -3.26, "Iron", .006)
    block(mesh, -4.45, 2.78, -4.0, 4.45, 2.88, 4.0, "InteriorLining", .015)
    if fine:
        for z in (-4.66, 4.66):
            block(mesh, -4.93, 2.74, z - .075, 4.93, 2.84, z + .075, "RoofSlate", .015)
    return mesh


def floor():
    mesh = Mesh()
    block(mesh, -3.99, 1.33, 3.59, 4.16, 1.371, 12.41, "IndoorFloor", .004)
    # Through the original door threshold; local door widths -0.43 ... 0.51.
    block(mesh, 4.13, 1.33, 7.59, 4.26, 1.371, 8.49, "IndoorFloor", .004)
    block(mesh, 4.25, 1.327, 6.63, 5.40, 1.353, 9.48, "PorchCap", .008)
    quad(mesh, ((5.34, 1.353, 7.29), (5.34, 1.353, 8.81), (5.66, DECK_Y, 8.81),
                (5.66, DECK_Y, 7.29)), "PorchCap", upward=True)
    return mesh


def board_run(mesh, x0, x1, z0, z1, top, along_x, start_index=0):
    length = x1 - x0 if along_x else z1 - z0
    count = math.ceil(length / .24)
    for i in range(count):
        lo = length * i / count
        hi = length * (i + 1) / count
        # Hairline joints hold the plank rhythm. The lower boards back the joints for ray hits.
        slot = ("DeckSilvery", "DeckCedar", "DeckCedar", "DeckWeathered", "DeckCedar")[(start_index + i * 13) % 5]
        if along_x:
            block(mesh, x0 + lo, top - .069, z0, x0 + hi - .003, top, z1, slot, .002)
        else:
            block(mesh, x0, top - .069, z0 + lo, x1, top, z0 + hi - .003, slot, .002)
    block(mesh, x0, top - .074, z0, x1, top - .015, z1, "Joist")


def deck():
    mesh = Mesh()
    board_run(mesh, 5.47, 8.44, 3.20, 12.9, DECK_Y, False)
    for i, top in enumerate((.51, .68, .85, 1.03, DECK_Y)):
        z = 1.60 + i * .32
        block(mesh, 5.91, top - .25, z, 7.39, top, z + .325, "DeckCedar", .007)
    for i, top in enumerate((1.05, .90, .75, PIER_Y)):
        x = 8.438 + i * .405
        block(mesh, x, top - .24, 9.19, x + .410, top, 11.45, "DeckWeathered", .007)
    board_run(mesh, 10.053, 20.76, 9.19, 11.45, PIER_Y, True, 2)
    board_run(mesh, 20.76, 23.58, 8.0, 12.82, PIER_Y, True, 3)
    return mesh


def deck_frame():
    mesh = Mesh()
    for x in (5.58, 8.22):
        block(mesh, x - .08, .92, 3.26, x + .08, 1.133, 12.8, "Joist", .012)
        for z in (3.38, 5.72, 8.52, 10.84, 12.73):
            ground = height(x, z)
            block(mesh, x - .18, ground - .16, z - .18, x + .18, ground + .13, z + .18, "StoneWarm", .026)
            block(mesh, x - .095, ground + .07, z - .095, x + .095, 1.10, z + .095, "Joist", .016)
    for z in (9.29, 11.35):
        block(mesh, 10.15, .29, z - .11, 23.52, .538, z + .11, "Joist", .013)
    for x in (10.28, 12.88, 15.49, 18.11, 20.70, 23.43):
        block(mesh, x - .115, .265, 9.1, x + .115, .423, 11.56, "Joist", .013)
        for z in ((8.15, 9.32, 11.36, 12.68) if x > 20.6 else (9.32, 11.36)):
            bottom = min(-.25, height(x, z) - .35)
            block(mesh, x - .122, bottom, z - .122, x + .122, -.035, z + .122, "WaterlineTimber", .012)
            block(mesh, x - .122, -.04, z - .122, x + .122, .76, z + .122, "Joist", .012)
    for z in (3.36, 4.68, 6.0, 7.34, 8.72, 11.59, 12.76):
        block(mesh, 8.27, 1.15, z - .068, 8.405, 2.07, z + .068, "Joist", .011)
    for z0, z1 in ((3.36, 8.72), (11.59, 12.76)):
        block(mesh, 8.25, 1.98, z0, 8.43, 2.076, z1, "DeckCedar", .014)
        block(mesh, 8.275, 1.62, z0, 8.405, 1.688, z1, "DeckWeathered", .010)
    block(mesh, 5.48, 1.98, 12.72, 8.43, 2.08, 12.895, "DeckCedar", .014)
    for x in (5.56, 6.96):
        block(mesh, x - .065, 1.15, 12.74, x + .065, 2.08, 12.87, "Joist", .010)
    for x, z in ((20.95, 8.18), (23.15, 8.18), (23.15, 12.57)):
        block(mesh, x - .073, .49, z - .073, x + .073, .94, z + .073, "Joist", .012)
        cylinder(mesh, ((x, .82, z - .11), (x, .82, z + .11)), (.044, .044), 12, "Hardware")
    return mesh


def materials():
    shades = {
        "DeckCedar": "#AF9575", "DeckSilvery": "#C3AF96", "DeckWeathered": "#9F8A72", "Joist": "#78654F",
        "WaterlineTimber": "#554E39", "IndoorFloor": "#BC9A70", "InteriorLining": "#DFBFA0", "DoorCedar": "#896A44",
    }
    wood = [polyhaven(name, WOOD, "2k", tint, .68, .22, .59) for name, tint in shades.items()]
    concrete = SUBURBAN["COLOURS"]["Porch"]
    masonry = [surface(name, tint, STONE, concrete["normal"], tile=1.2, strength=.42)
               for name, tint in (("StoneWarm", "#9F9680"), ("StoneCool", "#8C9088"), ("MortarBed", "#666052"))]
    hardware = dict(SUBURBAN["COLOURS"]["Iron"], slot="Hardware")
    return wood + masonry + [dict(concrete, slot="PorchCap"), hardware]


def furnished_parts(rng):
    alpine = read_parts("AlpineRiverReach")
    suburban = read_parts("UrbanSuburbanResidential")

    def reuse(parts, folder, original, name, x, z, scale, yaw=None, y=None):
        p = deepcopy(next(p for p in parts if p["name"].startswith(original)))
        for field in ("asset", "lod1"):
            if p[field] and not p[field].startswith("Assets/"):
                p[field] = f"{PACKAGES}/{folder}/{p[field]}"
        p.update(name=name, x=round(x, 4), y=round(height(x, z) if y is None else y, 4), z=round(z, 4),
                 scale=scale, yaw=rng.uniform(0, 360) if yaw is None else yaw)
        return p

    parts = [reuse(suburban, "UrbanSuburbanResidential", "ParkBench /", "Bench facing the lake", BENCH_X, BENCH_Z, 1,
                   yaw=BENCH_YAW, y=PIER_Y),
             part("Bench seat interaction", "landmark", "PierBenchSeat.prefab",
                  position=(BENCH_X, PIER_Y, BENCH_Z), yaw=BENCH_YAW,
                  source="VastCore; RegionBuildingInteractable on the pier bench with the seat eye anchor")]
    trees = [(-9, -3, .95), (-8, 4.0, 1.04), (-9.8, 10.4, 1.08), (-7.4, 17.4, 1.12),
             (1.8, 17.8, .95), (-3.4, 15.2, .91), (7.4, 20.3, .87), (-12, 17, 1), (-13.2, 4.0, 1.05),
             (-18.1, 2.0, .99), (-18.7, 12.8, 1.02), (-20.5, 21.9, 1), (-8.1, 24.5, .99),
             (5.8, 25.3, .93), (1.7, 29.3, .93), (-12.6, -10.2, 1.0), (-17.3, -13.6, 1.14),
             (3.1, -10.2, .89), (9.0, -13.2, 1.04), (5.7, -19.0, 1.1), (-7.2, -21.8, 1.0)]
    for i, (x, z, scale) in enumerate(trees):
        p = reuse(alpine, "AlpineRiverReach", ("Fir 1", "Fir 2", "Fir 4")[i % 3], f"Shore woodland fir {i + 1}",
                  x, z, scale, y=height(x, z) - .08)
        parts.append(p)
    groves = [(-27, 25), (-45, 59), (-23, 53), (-16, 38), (-32, -24), (-16, -39), (6, -38),
              (-3, -55), (9, 55), (10, 75), (27, 109), (44, 112), (68, 118), (80, 119), (98, 127),
              (120, 106), (132, 78), (135, 51), (146, 26), (145, -1), (153, -22), (139, -44), (116, -75),
              (77, -90), (43, -91), (19, -95), (165, 77), (107, 147), (138, 134), (65, 140)]
    for i, (x, z) in enumerate(groves):
        parts.append(reuse(alpine, "AlpineRiverReach", "far_fir_stand_9" if i < 11 else "far_fir_ridge_14",
                           f"Wooded background {i + 1}", x, z, 1.0, y=height(x, z) - .24))
    for i, (x, z, scale) in enumerate(((4, 16, .79), (7.9, 16.4, .85), (9.0, 13.4, .86), (9.2, 5.7, .77),
                                       (10.0, 3.25, .70), (7, -3.9, .79), (1.2, -5.8, .75), (-8.5, -2, .9),
                                       (-7.0, 13.5, .95), (-6.8, 4.4, .77), (5.2, 20.5, .97), (1.2, 14.8, .85))):
        parts.append(reuse(alpine, "AlpineRiverReach", "Riparian shrub 1", f"Woodland margin shrub {i + 1}", x, z, scale))
    for i, (z, scale, shift) in enumerate(((-7.1, .54, .4), (-3.2, .50, -.1), (1.3, .59, .6), (4.7, .74, .8),
                                           (7.9, .42, .3), (12.9, .56, .05), (17.6, .71, .35), (20.9, .79, .48),
                                           (23.1, .43, .31), (26.3, .81, .65), (31.2, .67, .42))):
        x = west_bank(z) - shift
        parts.append(reuse(alpine, "AlpineRiverReach", "Hero slab, front" if i % 3 else "Left-bank mossy shelf 1",
                           f"Shore scan {i + 1}", x, z, scale, y=height(x, z) - .19))
    return parts


def build_layout():
    wood_and_stone = materials()
    cottage_slots = deepcopy(SUBURBAN["COLOURS"])
    cottage_slots["Siding"]["tint"] = "#A0A890"
    cottage_slots["RoofSteel"]["tint"] = "#575E57"
    cottage_slots["Glass"].update(tint="#537985", opacity=.23, smoothness=.68, metallic=.04)
    used = {"Siding", "RoofSteel", "Trim", "Glass", "Porch", "WarmBrick", "RoofSlate", "Iron", "Porcelain", "Recess"}
    soilturf = [ambient("Loam", COMMON["LOAM"], "#8E8163", .70, .18),
                ambient("Turf", COMMON["TURF"], "#A1A56F", .58, .18),
                surface("Gravel and shallow cobbles", "#B9B3A4", f"{PEBBLE}_Color.jpg", f"{PEBBLE}_NormalGL.jpg",
                        f"{PEBBLE}_Roughness.png", .76, .19, .78)]
    parts = [part("Curved lake basin, wooded slopes and gravel path", "terrain", "ShoreTerrain.fbx", source=SOURCE,
                  ground_layers=soilturf),
             part("Sheltered lake and reflections", "water", "LakeSurface.fbx",
                  source=SOURCE + "; shared Vastcore/RegionAlpineWater"),
             part("Weatherboard lodge and open front door", "landmark", "Cottage_lod0.fbx", lod1="Cottage_lod1.fbx",
                  position=(COTTAGE_X, COTTAGE_Y, COTTAGE_Z), yaw=-90, lod0_height=.14,
                  materials=[cottage_slots[s] for s in sorted(used)] + wood_and_stone,
                  source=SOURCE + "; adapted from scripts/build-urban-suburban-residential.py WeatherboardCottage"),
             part("Sloped masonry plinth", "context", "StonePlinth.fbx", materials=wood_and_stone, source=SOURCE),
             part("Porch landing, threshold and lodge floor", "terrain", "EntryFloor.fbx", materials=wood_and_stone, source=SOURCE),
             part("Terrace steps, boardwalk and pier", "terrain", "WalkDeck.fbx", materials=wood_and_stone, source=SOURCE),
             part("Footings, joists, handrails and mooring piles", "context", "DeckFrame.fbx", materials=wood_and_stone, source=SOURCE)]
    parts[1]["riverWater"] = dict(enabled=True, clearShallows=True, reflectionStrength=.78)
    parts[2]["collidable"] = True
    parts[6]["collidable"] = True
    parts.extend(furnished_parts(random.Random(413)))
    walk = [(x, height(x, z), z) for x, z in PATH] + [
        (6.65, DECK_Y, 3.38), (6.65, DECK_Y, 7.28), (6.40, DECK_Y, 8.04),
        (4.64, 1.353, 8.04), (3.29, 1.371, 8.04), (2.26, 1.371, 8.29),
        (3.29, 1.371, 8.04), (4.64, 1.353, 8.04), (6.56, DECK_Y, 8.04),
        (7.05, DECK_Y, 9.84), (7.84, DECK_Y, PIER_Z), (10.36, PIER_Y, PIER_Z),
        (17.40, PIER_Y, PIER_Z), (21.2, PIER_Y, PIER_Z), (22.63, PIER_Y, 10.05),
    ]
    grass = dict(name="Lodge clearing and damp shore margin", area=[-32, -19, 9, -19, 13, -6, 11, 1, 11, 10,
                  12, 20, 9, 30, -24, 30, -32, 11], slots=["Meadow"], spacing=.64,
                 nearSpacing=.29, nearReach=31, height=[.09, .28], coverage=[.63, .91], minNormalY=.70,
                 routeClearance=.70, routeFeather=1.12, patchContrast=.44, accent=.06, tint="#A6B781", seed=31,
                 avoid=[dict(points=[-4.75, 3.05, 4.62, 3.05, 5.46, 6.13, 5.46, 13.29, -4.75, 13.29]),
                        dict(points=[5.47, 1.43, 8.44, 1.43, 8.44, 12.92, 5.47, 12.92])],
                 source="Shared RegionGrasslandCover via RegionPackageGrassScatter")
    layout = dict(label="Lakeside Retreat / 湖畔のロッジ", reference="ARC-P03 Phase I brief, provisional assembly",
                  views=[view("ground", (6.85, 2.42, -5.1), (5.8, 1.98, 10.0), 60),
                         view("overview", (30, 21.5, -19), (4.6, 1.0, 9.1), 52),
                         view("terrace", (6.55, 2.86, 6.0), (53, .35, 28), 53),
                         view("entry", (6.9, 2.83, 7.23), (2.3, 2.3, 8.12), 57),
                         view("window", (1.8, 2.81, 5.72), (25.5, 1.65, 5.71), 53),
                         view("pier", (22.48, 2.24, 9.85), (3.7, 2.2, 7.9), 58),
                         view("seat-view", (BENCH_X + .105, PIER_Y + 1.20, BENCH_Z), (62, 1.80, BENCH_Z), 53)],
                  walk=[dict(values=[round(x, 4), round(y, 4), round(z, 4)]) for x, y, z in walk],
                  parts=parts, grassScatter=[grass], farClip=335, freeWalk=True, authoredWalk=True,
                  atmosphere=dict(sunAzimuth=-32, sunIntensity=3.32, ambientIntensity=1.33, skyIntensity=1.12,
                                  fogDensity=.00175, fogFalloffMeters=200, cloudSeed=51, cloudCover=.55,
                                  fog=[.79, .86, .93], zenith=[.44, .67, .90]))
    COMMON["write_json"](OUT / "layout.json", layout)
    COMMON["source_manifests"](OUT, parts)


if __name__ == "__main__":
    options = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--layout-only" not in options:
        for name, mesh in (("ShoreTerrain", terrain()), ("LakeSurface", lake()), ("StonePlinth", foundation()),
                           ("Cottage_lod0", cottage(True)), ("Cottage_lod1", cottage(False)), ("EntryFloor", floor()),
                           ("WalkDeck", deck()), ("DeckFrame", deck_frame())):
            mesh.export(OUT, name)
    build_layout()
