"""Build ARC-P02 with Blender.

blender -b -t 4 --python Assets/Art/EnvironmentPackages/ConnectedResidentialQuarter/build-quarter.py

Dimensions and camera routes use Unity metres (X east, Y up, Z north).
"""

from copy import deepcopy
import importlib.util
import json
from pathlib import Path
import random


FOLDER = Path(__file__).resolve().parent
ROOT = FOLDER.parents[3]
SOURCE_PATH = ROOT / "scripts" / "build-rural-coastal.py"
SPEC = importlib.util.spec_from_file_location("environment_mesh_export", SOURCE_PATH)
EXPORTER = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(EXPORTER)
Mesh = EXPORTER.Mesh
surface = EXPORTER.surface
ambient = EXPORTER.ambient
write_json = EXPORTER.write_json

CITY = "Assets/Art/ModernCity"
RESIDENTIAL = "Assets/Art/EnvironmentPackages/UrbanSuburbanResidential"
CITY_TEXTURES = CITY + "/Textures"
TURF = "Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG"
LOAM = "Assets/Art/Textures/NAT/grassland_loam_soil/Ground009_1K-JPG"
CONCRETE = CITY_TEXTURES + "/Storefront/Concrete034_1K-JPG"
SCRIPT = "Assets/Art/EnvironmentPackages/ConnectedResidentialQuarter/build-quarter.py"
ORIGINAL = "VastCore original; metre-scale Blender assembly in " + SCRIPT

# Inside corners of the two buildings' outer walls.
COURTYARD_EDGES = (-8, 8)
FRONT, BACK = -12, 12
BRIDGE_HEIGHT, BRIDGE_CENTER, BRIDGE_WIDTH = 6, 2, 2.8
STAIR_START, STAIR_RUN, STAIR_OFFSET, STAIR_TURN = 4, 2.61, 0.93, 7.36
BUILDINGS = (
    ("A", -24, COURTYARD_EDGES[0], -14, 3, -6, "Brick", -90),
    ("B", COURTYARD_EDGES[1], 24, 14, 4, 6, "Stone", 90),
)
BED_RECTS = (
    (-6.9, -2.55, -10.9, -7.25),
    (2.5, 6.9, -10.9, -4.0),
    (-6.9, -2.5, 8.4, 14.2),
    (2.5, 6.9, 8.4, 14.2),
)


def box(mesh, x0, x1, y0, y1, z0, z1, material, top=None):
    corners = ((x0, z0), (x0, z1), (x1, z1), (x1, z0))
    upper = [mesh.vertex((x, y1, z)) for x, z in corners]
    lower = [mesh.vertex((x, y0, z)) for x, z in corners]
    mesh.face(upper, top or material)
    mesh.face(lower[::-1], material)
    for i in range(4):
        j = (i + 1) % 4
        mesh.face((upper[i], lower[i], lower[j], upper[j]), material)


def rectangle(mesh, x0, x1, y, z0, z1, material):
    mesh.face([mesh.vertex((x, y, z)) for x, z in
               ((x0, z0), (x0, z1), (x1, z1), (x1, z0))], material)


def ground():
    mesh = Mesh()
    # Continuous grade beyond the 60 m block. The only changes in level at
    # the precinct edge are visible curb faces.
    rectangle(mesh, -110, 110, -0.14, -110, 110, "Turf")
    box(mesh, -30, 30, -0.14, 0, -25.8, 23, "Curb", "Paver")
    box(mesh, -60, 60, -0.142, -0.12, -32.2, -25.8, "Asphalt")
    box(mesh, -60, 60, -0.14, 0, -33.7, -32.2, "Curb", "Paver")
    for x in (-26, -18, 18, 26):
        box(mesh, x - 2.9, x + 2.9, -0.1, 0.13, -21.4, -15.2, "Curb", "Turf")
    # The raised beds are below eye level and outside the through path.
    for x0, x1, z0, z1 in BED_RECTS:
        box(mesh, x0, x1, 0, 0.41, z0, z1, "Curb", "Loam")
        for x in (x0, x1 - 0.18):
            box(mesh, x, x + 0.18, 0.39, 0.46, z0, z1, "Curb")
        for z in (z0, z1 - 0.18):
            box(mesh, x0 + 0.18, x1 - 0.18, 0.39, 0.46, z, z + 0.18, "Curb")
    # Border and paving bands register the two entrances; the cross joints
    # also read from the bridge.
    for z in (-24, -13, -8, 5.0, 7.0, 16.0):
        rectangle(mesh, -7.5, 7.5, 0.003, z, z + 0.19, "Border")
    for x in (-2.1, 1.91):
        rectangle(mesh, x, x + 0.19, 0.006, -24, 16.2, "Border")
    return mesh


def structure():
    mesh = Mesh()
    for name, west, east, stair, storeys, entrance, _, yaw in BUILDINGS:
        # The apron supplies the ground-floor walk surface at Y=0.
        for level in range(1, storeys + 1):
            y = level * 3
            finish = "Curb" if level == storeys else "Terrazzo"
            if level == storeys:
                sections = ((west, east, FRONT, BACK),)
            else:
                sections = ((west, east, FRONT, STAIR_START),
                            (west, east, STAIR_START + 4, BACK),
                            (west, stair - 2, STAIR_START, STAIR_START + 4),
                            (stair + 2, east, STAIR_START, STAIR_START + 4))
            for x0, x1, z0, z1 in sections:
                box(mesh, x0, x1, y - 0.26, y, z0, z1, "Concrete", finish)
            box(mesh, west - 0.12, east + 0.12, y - 0.28, y - 0.04, FRONT - 0.2, FRONT, "Curb")
            box(mesh, west - 0.12, east + 0.12, y - 0.28, y - 0.04, BACK, BACK + 0.2, "Curb")

        inside_x = east if name == "A" else west
        inner_left, inner_right = sorted((inside_x - 0.21, inside_x + 0.21))
        for y, centre, width, height in ((0, entrance, 2.5, 2.57),
                                         (BRIDGE_HEIGHT, BRIDGE_CENTER, BRIDGE_WIDTH, 2.48)):
            for z0, z1, low in ((centre - 2, centre - width / 2, y),
                                 (centre + width / 2, centre + 2, y),
                                 (centre - width / 2, centre + width / 2, y + height)):
                box(mesh, inner_left, inner_right, low, y + 3, z0, z1, "Curb")
            for z in (centre - width / 2, centre + width / 2):
                box(mesh, inner_left - 0.044, inner_right + 0.044, y, y + height, z - 0.025, z + 0.025,
                    "Painted steel")
            box(mesh, inner_left - 0.045, inner_right + 0.045, y + height - 0.06, y + height,
                centre - width / 2, centre + width / 2, "Painted steel")
        # Bridge bearings at the facade. The span leaves the courtyard open.
        direction = 1 if yaw < 0 else -1
        x0, x1 = sorted((inside_x, inside_x + direction * 0.72))
        for z in (BRIDGE_CENTER - 1.1, BRIDGE_CENTER + 1.1):
            box(mesh, x0, x1, BRIDGE_HEIGHT - 1.16, BRIDGE_HEIGHT - 0.42, z - 0.38, z + 0.38, "Curb")

    x0, x1 = COURTYARD_EDGES
    y, z = BRIDGE_HEIGHT, BRIDGE_CENTER
    half = BRIDGE_WIDTH / 2
    box(mesh, x0, x1, y - 0.29, y, z - half, z + half, "Concrete", "Paver")
    for z0 in (z - half, z + half - 0.17):
        box(mesh, x0, x1, y - 0.62, y - 0.18, z0, z0 + 0.17, "Painted steel")
        box(mesh, x0, x1, y - 0.62, y - 0.55, z0 - 0.06, z0 + 0.23, "Painted steel")
    for x in (-6, -4, -2, 0, 2, 4, 6):
        box(mesh, x - 0.07, x + 0.07, y - 0.52, y - 0.27, z - 1.27, z + 1.27, "Painted steel")
    return mesh


def place(parts, name, asset, x, y, z, yaw=0, *, category="Buildings", role="landmark", scale=1):
    parts.append(dict(name=name, role=role, asset=f"{CITY}/Prefabs/{category}/{asset}.prefab",
                      x=x, y=y, z=z, yaw=yaw, scale=scale,
                      source=f"VastCore ModernCity {category} kit; existing {asset} prefab"))


def buildings(parts):
    for name, west, east, stair, storeys, entrance, facade, yaw in BUILDINGS:
        yard_x = east if name == "A" else west
        outside_x = west if name == "A" else east
        for floor in range(storeys):
            y = floor * 3
            prefix = f"{name} level {floor + 1}"
            for bay, z in enumerate(range(-10, 12, 4)):
                alternative = "Brick paired window" if facade == "Brick" else "Stone loggia"
                window = alternative if (bay + floor) % 3 == 1 else facade + " window"
                outer = facade + " blank bay" if bay in (0, 5) and floor % 2 == 0 else window
                place(parts, prefix + f" street side {bay + 1}", outer, outside_x, y, z, -yaw)
                if (floor, z) not in ((0, entrance), (2, BRIDGE_CENTER)):
                    inner = window
                    if floor == 0 and z in (-10, -6, -2) and facade == "Brick":
                        inner = "Brick shop display"
                    if floor == 0 and z in (-6, -2, 2) and facade == "Stone":
                        inner = "Shop display"
                    place(parts, prefix + f" courtyard side {bay + 1}", inner, yard_x, y, z, yaw)
            for bay, x in enumerate(range(west + 2, east, 4)):
                window = facade + " window"
                place(parts, prefix + f" south {bay + 1}", window, x, y, FRONT)
                place(parts, prefix + f" north {bay + 1}", window, x, y, BACK, 180)
            if floor < storeys - 1:
                place(parts, prefix + " stair flights and intermediate landing", "Switchback stair", stair, y, STAIR_START)
                place(parts, prefix + " half-landing rear guard", "Stair guard", stair, y + 1.5, STAIR_START + 3.95)
                place(parts, prefix + " half-landing right guard", "Half stair guard", stair + 1.89,
                      y + 1.5, STAIR_START + 3.24, 90)
            if floor > 0:
                for side in (-1, 1):
                    place(parts, prefix + f" side stair guard {side:+}", "Stair guard", stair + side * 1.95,
                          y, STAIR_START + 2, 90)
                place(parts, prefix + " rear stair guard", "Stair guard", stair, y, STAIR_START + 3.95)
                if floor == storeys - 1:
                    place(parts, prefix + " landing return guard", "Half stair guard", stair - 1,
                          y, STAIR_START + 0.02)
            if floor > 0 and name == "A":
                for z in (-10, -6, -2):
                    place(parts, prefix + f" dwelling divider {z}", "Open partition", -18, y, z, 90)
            if floor > 0 and name == "B":
                for z in (-10, -6, -2):
                    place(parts, prefix + f" dwelling divider {z}", "Open partition", 18, y, z, -90)

        parapet = "Deep cornice parapet" if name == "A" else "Parapet"
        for z in range(-10, 12, 4):
            for x in (west, east):
                place(parts, f"{name} roof side {x},{z}", parapet, x, storeys * 3, z, 90)
        for x in range(west + 2, east, 4):
            for z in (FRONT, BACK):
                place(parts, f"{name} roof end {x},{z}", parapet, x, storeys * 3, z)
        for index, z in enumerate((-7, 8)):
            place(parts, f"{name} roof services {index + 1}", "Roof plant screen", stair, storeys * 3, z)
        place(parts, name + " ground entrance canopy", "Canvas awning" if name == "A" else "Lobby canopy",
              yard_x, 0, entrance, yaw)

    for x in (-6, -2, 2, 6):
        for z in (0.66, 3.34):
            place(parts, f"Bridge guard {x},{z}", "Terrace guard", x, BRIDGE_HEIGHT, z)


def garden(parts):
    def prop(name, asset, x, y, z, yaw=0, *, scale=1):
        place(parts, name, asset, x, y, z, yaw, category="Props", role="cover", scale=scale)

    residential = json.loads((ROOT / RESIDENTIAL / "layout.json").read_text(encoding="utf-8-sig"))
    shrub = next(p for p in residential["parts"] if p["asset"] == "GardenShrub_lod0.fbx")
    rng = random.Random(372)
    for index, (x0, x1, z0, z1) in enumerate(BED_RECTS, 1):
        centre = (x0 + x1) / 2
        front = z0 + 0.67
        prop(f"Courtyard canopy {index}", "Courtyard tree", centre, 0.41, (z0 + z1) / 2, index * 51, scale=0.92)
        # The uniform intervals define a trimmed hedge instead of random scatter.
        for n in range(5):
            plant = deepcopy(shrub)
            plant.update(name=f"Bed {index} hedge {n + 1}", asset=RESIDENTIAL + "/" + shrub["asset"],
                         lod1=RESIDENTIAL + "/" + shrub["lod1"], x=round(x0 + 0.53 + n * 0.75, 3), y=0.41,
                         z=round(front, 3), yaw=rng.randrange(360), scale=round(rng.uniform(0.73, 0.82), 3))
            parts.append(plant)
        for n, offset in enumerate((-1.3, 1.26), 1):
            prop(f"Courtyard planter {index}.{n}", "Limestone planter", round(centre + offset, 3),
                 0, round(z1 + 0.47, 3), 180 if index > 2 else 0)
        if index == 1:
            prop("Garden bench 1", "Street bench", -7.52, 0, -9.1, 90)
        else:
            bench_x = x0 + 0.5 if index % 2 == 1 else x1 - 0.5
            prop(f"Garden bench {index}", "Street bench", round(bench_x, 3), 0, round(z1 + 1.45, 3))

    for x in (-26, -18, 18, 26):
        prop(f"Avenue tree {x:+}", "Street tree", x, 0.13, -18.6, int(x * 17) % 360, scale=0.95)
    for x in (-12, 12):
        prop(f"Approach lamp {x:+}", "Street lamp", x, 0, -24.4, 0)
    prop("Cafe cycle stand", "Bike rack", -6.5, 0, -13.2, 90)
    prop("Cafe parked bicycle", "City bicycle", -6.28, 0, -13.34, 100)
    prop("Cafe counter", "Ribbed order counter", -21.3, 0, -9.6, 0)
    prop("Cafe menu", "Sandwich board", -7.15, 0, -4.05, 71)
    prop("Cafe entrance lantern", "Bronze wall lantern", -7.76, 1.85, -4.58, -90)
    prop("Common room entrance lantern", "Bronze wall lantern", 7.76, 1.85, 4.58, 90)
    for i, (x, z) in enumerate(((-19.5, -7.8), (-19.5, -4.9), (-5.65, -2.9), (-5.65, -0.4)), 1):
        prop(f"Cafe table {i}", "Round cafe table", x, 0, z)
        for side in (-1, 1):
            prop(f"Cafe chair {i} {side:+}", "Cafe chair", round(x + side * 0.62, 2), 0, z, 90 * side)
    prop("Common room lounge", "Lobby sofa", 21.2, 0, 0.3, 90)
    prop("Common room long table", "Low coffee table", 18.9, 0, 0.4, 90)
    prop("Common room reading chair", "Lounge chair", 18.6, 0, 2.1, 180)
    prop("Common room storage", "Stocked timber cabinet", 21.2, 0, 5.2, 90)
    prop("Common room window shelf", "Product shelving", 20.9, 0, -2.6, 90)
    prop("Common room entrance planter", "Round planter", 7.15, 0, 7.65)
    prop("A bridge landing planter", "Round planter", -9.6, 6, 3.7)
    prop("B bridge landing planter", "Round planter", 9.6, 6, 3.7)
    for name, x in (("A", -11.1), ("B", 11.1)):
        prop(f"{name} bridge landing bench", "Street bench", x, BRIDGE_HEIGHT, -0.15)


def ascent(x, y):
    return [(x - STAIR_OFFSET, y, STAIR_START),
            (x - STAIR_OFFSET, y + 1.5, STAIR_START + STAIR_RUN),
            (x - STAIR_OFFSET, y + 1.5, STAIR_TURN),
            (x + STAIR_OFFSET, y + 1.5, STAIR_TURN),
            (x + STAIR_OFFSET, y + 1.5, STAIR_START + STAIR_RUN),
            (x + STAIR_OFFSET, y + 3, STAIR_START)]


def route():
    a, b = BUILDINGS[0][3], BUILDINGS[1][3]
    anchors = [(0, 0, -24), (0, 0, -13), (0, 0, -6), (-4.3, 0, -6), (-8, 0, -6),
               (-10.7, 0, -6), (a - STAIR_OFFSET, 0, -3)]
    anchors += ascent(a, 0) + [(a + STAIR_OFFSET, 3, 2.5), (a - STAIR_OFFSET, 3, 2.5)] + ascent(a, 3)
    anchors += [(a + STAIR_OFFSET, 6, BRIDGE_CENTER), (-8, 6, BRIDGE_CENTER),
                (0, 6, BRIDGE_CENTER), (8, 6, BRIDGE_CENTER), (b + STAIR_OFFSET, 6, BRIDGE_CENTER)]
    anchors += list(reversed(ascent(b, 3))) + [(b - STAIR_OFFSET, 3, 2.5), (b + STAIR_OFFSET, 3, 2.5)]
    anchors += list(reversed(ascent(b, 0)))
    anchors += [(b - STAIR_OFFSET, 0, 2.8), (10.4, 0, 2.8), (10.4, 0, 6),
                (8, 0, 6), (4, 0, 6), (0, 0, 6), (0, 0, -24)]
    return [{"values": [round(n, 3) for n in p]} for p in anchors]


def view(id, eye, look, fov):
    return dict(id=id, eye=eye, look=look, fov=fov)


def build():
    ground().export(FOLDER, "QuarterGround")
    structure().export(FOLDER, "QuarterStructure")
    concrete = surface("Concrete", "#B7ACA0", CONCRETE + "_Color.jpg",
                       CONCRETE + "_NormalGL.jpg", tile=0.55, strength=0.56)
    curb = dict(concrete, slot="Curb", tint="#C0B8A5")
    paver = surface("Paver", "#CFC1AC", CITY_TEXTURES + "/Portable/PavingStones073_Color.jpg",
                    CONCRETE + "_NormalGL.jpg", tile=0.68, strength=0.31)
    parts = [
        dict(name="Continuous grade, stone courtyard and raised planting beds", role="terrain",
             asset="QuarterGround.fbx", source=ORIGINAL, materials=[
                 ambient("Turf", TURF, "#8C9A81", 0.30, 0.1),
                 ambient("Loam", LOAM, "#847667", 1.3, 0.14),
                 curb, paver,
                 surface("Asphalt", "#888687", CITY_TEXTURES + "/Portable/Asphalt010_Color.jpg", tile=0.45),
                 surface("Border", "#7D776D", CITY_TEXTURES + "/Portable/PavingStones073_Color.jpg", tile=0.87),
             ]),
        dict(name="Floor plates, bridge deck and open portals", role="landmark", asset="QuarterStructure.fbx",
             source=ORIGINAL, collidable=True, materials=[
                 concrete, curb, paver, dict(concrete, slot="Terrazzo", tint="#D4C8B3", tile=0.8),
                 surface("Painted steel", "#465A55", smoothness=0.32, metallic=0.33),
             ]),
    ]
    buildings(parts)
    garden(parts)
    for part in parts:
        path = ROOT / part["asset"] if part["asset"].startswith("Assets/") else FOLDER / part["asset"]
        if not path.is_file():
            raise FileNotFoundError(path)

    write_json(FOLDER / "layout.json", dict(
        label="Connected Residential Quarter", reference="https://www.barbican.org.uk/our-story/architecture/our-building",
        authoredWalk=True, freeWalk=True, farClip=210,
        views=[
            view("ground", (0, 1.64, -24), (0, 4.7, 3.5), 58),
            view("overview", (29, 30, -34), (0, 4.5, 0), 53),
            view("courtyard", (1.2, 1.64, -6.8), (-5.5, 5.2, 2), 63),
            view("cafe", (-10.4, 1.64, -6.0), (-20.3, 1.25, -7.3), 64),
            view("stair", (-14.93, 1.64, 2.3), (-14.93, 2.67, 7.2), 61),
            view("landing", (-11.45, 7.64, 2), (10, 7.05, 2), 61),
            view("bridge", (-3.1, 7.64, 1.45), (1.7, 1.1, -11), 61),
            view("common", (10.5, 1.64, 4.7), (20.0, 1.3, 0.9), 61),
        ],
        walk=route(), atmosphere=dict(sunAzimuth=29, ambientIntensity=1.05, sunIntensity=1.65, cloudCover=0.13),
        parts=parts,
    ))
    write_json(FOLDER / "model-source.json", {
        "models": [{"files": ["QuarterGround.fbx", "QuarterStructure.fbx"], "origin": "original",
                    "author": "VastCore", "license": "project", "notes": ORIGINAL}],
    })


if __name__ == "__main__":
    build()
