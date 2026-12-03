"""Build ARC-P02 with Blender.

blender -b -t 4 --python Assets/Art/EnvironmentPackages/ConnectedResidentialQuarter/build-quarter.py

Dimensions and camera routes use Unity metres (X east, Y up, Z north).
"""

from copy import deepcopy
import importlib.util
import json
from math import cos, sin, tau
from pathlib import Path
import random
import sys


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
bevel_slab = EXPORTER.bevel_slab

CITY = "Assets/Art/ModernCity"
RESIDENTIAL = "Assets/Art/EnvironmentPackages/UrbanSuburbanResidential"
CITY_TEXTURES = CITY + "/Textures"
TURF = "Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG"
LOAM = "Assets/Art/Textures/NAT/grassland_loam_soil/Ground009_1K-JPG"
CONCRETE = CITY_TEXTURES + "/Storefront/Concrete034_1K-JPG"
TIMBER = CITY_TEXTURES + "/Portable/RawPlankWall"
DECALS = "Assets/Art/Textures/DEC/"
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
JULIET_BAYS = ((1, -6), (1, 2), (2, -2), (2, 6))
STONE_LOGGIAS = ((1, -10), (1, -6), (1, 6), (2, -10), (2, 10),
                 (3, -6), (3, -2), (3, 6))
WALL_CONDENSERS = ((-7.61, 3.09, -8.18, 90), (-7.61, 6.12, 8.13, 90),
                   (7.61, 3.18, -8.19, -90), (7.61, 9.18, -4.15, -90))
DWELLING_ORIGIN = (-18.14, 6, -7.375)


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


def courtyard_flowers(near):
    """Original small white flowers for the raised bed, measured from the soil surface."""
    mesh = Mesh()
    rng = random.Random(152)
    for stalk in range(17 if near else 9):
        x, z = rng.uniform(-.29, .29), rng.uniform(-.22, .22)
        height = rng.uniform(.16, .34)
        sway = rng.uniform(-.04, .04)
        tip = (x + sway, height, z)
        for axis in (0, 1):
            radius = .0035
            dx, dz = (radius, 0) if axis == 0 else (0, radius)
            points = [(x-dx, 0, z-dz), (x+dx, 0, z+dz), (tip[0]+dx, height, z+dz), (tip[0]-dx, height, z-dz)]
            mesh.face([mesh.vertex(p) for p in points], "StemLeaf")
        for leaf in range(4 if near else 2):
            theta = stalk * 2.4 + leaf * 2.4
            dx, dz = cos(theta), sin(theta)
            level = height * (.19 + .13 * leaf)
            length, width = rng.uniform(.06, .12), rng.uniform(.014, .023)
            points = [(x, level, z), (x+dx*length*.46-dz*width, level+.017, z+dz*length*.46+dx*width),
                      (x+dx*length, level+.036, z+dz*length), (x+dx*length*.46+dz*width, level+.014, z+dz*length*.46-dx*width)]
            mesh.face([mesh.vertex(p) for p in points], "StemLeaf")
        size = rng.uniform(.023, .043)
        for petal in range(7 if near else 5):
            step = tau / (7 if near else 5)
            angle = petal * step
            points = [(tip[0]+cos(angle+offset)*size*radius, height+rise, z+sin(angle+offset)*size*radius)
                      for offset, radius, rise in ((-.32, .25, 0), (-.28, .83, .004), (0, 1.10, .007),
                                                   (.28, .83, .004), (.32, .25, 0))]
            mesh.face([mesh.vertex(p) for p in points][::-1], "Petal")
        mesh.face([mesh.vertex((tip[0]+cos(-i*tau/7)*size*.28, height+.006, z+sin(-i*tau/7)*size*.28))
                   for i in range(7)], "Pollen")
    return mesh


def export_courtyard_flowers():
    for level in (0, 1):
        courtyard_flowers(level == 0).export(FOLDER, f"CourtyardFlowers_lod{level}")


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


def envelope_details():
    mesh = Mesh()
    # The brick elevation has shallow rails at its tall windows. The stone
    # elevation uses the existing recessed balcony modules instead.
    for floor, z in JULIET_BAYS:
        y = floor * 3
        bevel_slab(mesh, -8.06, -7.58, y + 0.66, 0.13, z - 1.63, z + 1.63, 0.025, "Sill stone")
        for height in (0.72, 1.20):
            box(mesh, -7.69, -7.64, y + height, y + height + 0.037, z - 1.61, z + 1.61, "Painted steel")
        for index in range(23):
            bar = z - 1.55 + index * 0.141
            box(mesh, -7.68, -7.65, y + 0.715, y + 1.22, bar, bar + 0.021, "Painted steel")
        for side in (-1, 1):
            anchor = z + side * 1.56
            box(mesh, -7.96, -7.64, y + 1.17, y + 1.22, anchor - 0.038, anchor + 0.038, "Painted steel")

    # Leader heads, offsets and runoff shoes follow a solid pier on each block.
    for name, west, east, _, storeys, _, _, _ in BUILDINGS:
        wall_x, sign = (east, 1) if name == "A" else (west, -1)
        for z in (-11.67, 11.61):
            top = storeys * 3 - 0.21
            x = wall_x + sign * 0.265
            head0, head1 = sorted((wall_x + sign * 0.126, x + sign * 0.08))
            box(mesh, head0, head1, top - 0.28, top, z - 0.105, z + 0.105, "Drain enamel")
            path = ((x, top - 0.26, z), (x, 0.40, z), (x + sign * 0.055, 0.30, z),
                    (x + sign * 0.17, 0.25, z))
            EXPORTER.ring_tube(mesh, [EXPORTER.Vector(p) for p in path], [0.046] * len(path), 12, "Drain enamel")
            for floor in range(storeys):
                y = floor * 3 + 0.43
                box(mesh, head0, head1, y, y + 0.039, z - 0.061, z + 0.061, "Painted steel")

    # Mail banks are set against the entrance return, outside both openings.
    for x, z, sign in ((-8.42, -7.65, -1), (8.42, 7.65, 1)):
        box(mesh, x - 0.19, x + 0.19, 0.72, 1.52, z - 0.53, z + 0.53, "Painted steel")
        front0, front1 = sorted((x + sign * 0.191, x + sign * 0.198))
        slot0, slot1 = sorted((x + sign * 0.199, x + sign * 0.205))
        for row in range(4):
            y = 0.755 + row * 0.185
            for column in range(4):
                cell = z - 0.491 + column * 0.249
                box(mesh, front0, front1, y, y + 0.168, cell, cell + 0.230, "Drain enamel")
                box(mesh, slot0, slot1, y + 0.112, y + 0.126, cell + 0.036, cell + 0.194, "Painted steel")
                box(mesh, slot0, slot1, y + 0.046, y + 0.077, cell + 0.036, cell + 0.080, "Sill stone")
    for x, y, z, yaw in WALL_CONDENSERS:
        wall = -8.02 if yaw == 90 else 8.02
        mount, face = sorted((wall, x))
        for offset in (-0.24, 0.24):
            box(mesh, mount, face, y + 0.005, y + 0.048,
                z + offset - 0.026, z + offset + 0.026, "Painted steel")
    return mesh


def dwelling():
    mesh = Mesh()
    entry, y, _ = DWELLING_ORIGIN
    west, front, back = -23.80, -11.74, -3.66
    opening = (-7.99, -6.76)
    for z0, z1, base in ((front, opening[0], y), (opening[1], back, y),
                         (opening[0], opening[1], y + 2.19)):
        box(mesh, entry - 0.12, entry + 0.08, base, y + 2.74, z0, z1, "Lime plaster")
    box(mesh, west, entry, y, y + 2.74, back, back + 0.13, "Lime plaster")
    for z in opening:
        box(mesh, entry - 0.15, entry + 0.11, y, y + 2.22, z - 0.037, z + 0.037, "Oak veneer")
    box(mesh, entry - 0.15, entry + 0.11, y + 2.17, y + 2.23, *opening, "Oak veneer")
    rectangle(mesh, west, entry + 0.08, y + 0.009, front, back, "Oak veneer")
    for z0, z1 in ((front, opening[0] - 0.04), (opening[1] + 0.04, back)):
        box(mesh, entry - 0.14, entry - 0.113, y + 0.008, y + 0.091, z0, z1, "Oak veneer")
    box(mesh, west, entry - 0.12, y + 0.008, y + 0.091, back - 0.023, back, "Oak veneer")

    # Bedstead, rounded bedding and stitched cover are kept in the window bay.
    box(mesh, -23.50, -21.34, y + 0.12, y + 0.30, -10.71, -9.23, "Oak veneer")
    box(mesh, -23.56, -23.45, y + 0.13, y + 0.97, -10.76, -9.18, "Oak veneer")
    for x in (-23.31, -21.58):
        for z in (-10.55, -9.39):
            box(mesh, x - 0.033, x + 0.033, y + 0.009, y + 0.19, z - 0.033, z + 0.033, "Oak veneer")
    bevel_slab(mesh, -23.45, -21.34, y + 0.49, 0.21, -10.70, -9.24, 0.075, "Natural linen")
    bevel_slab(mesh, -22.86, -21.32, y + 0.53, 0.070, -10.72, -9.22, 0.048, "Woven blue")
    for z in (-10.36, -9.61):
        bevel_slab(mesh, -23.35, -22.90, y + 0.60, 0.13, z - 0.29, z + 0.29, 0.09, "Natural linen")
    rectangle(mesh, -22.49, -20.27, y + 0.018, -9.15, -8.20, "Woven blue")

    # The service wall faces the entrance, with joints between panels and a
    # recessed sink rather than a single counter face.
    for index in range(4):
        x0 = -23.38 + index * 0.62
        box(mesh, x0, x0 + 0.612, y + 0.10, y + 0.86, -4.46, -3.84, "Kitchen paint")
        box(mesh, x0 + 0.05, x0 + 0.21, y + 0.76, y + 0.78, -4.482, -4.449, "Drain enamel")
    box(mesh, -23.40, -20.89, y + 0.02, y + 0.105, -4.41, -3.86, "Painted steel")
    for x0, x1, z0, z1 in ((-23.42, -22.68, -4.49, -3.81), (-22.15, -20.88, -4.49, -3.81),
                            (-22.68, -22.15, -4.49, -4.37), (-22.68, -22.15, -3.98, -3.81)):
        box(mesh, x0, x1, y + 0.855, y + 0.912, z0, z1, "Sill stone")
    box(mesh, -22.68, -22.15, y + 0.860, y + 0.87, -4.37, -3.98, "Drain enamel")
    faucet = ((-22.41, y + 0.91, -3.89), (-22.41, y + 1.15, -3.89),
              (-22.41, y + 1.19, -4.00), (-22.41, y + 1.14, -4.07))
    EXPORTER.ring_tube(mesh, [EXPORTER.Vector(p) for p in faucet], [0.014] * len(faucet), 10, "Drain enamel")
    for col in range(16):
        for row in range(3):
            x = -23.42 + col * 0.158
            height = y + 0.918 + row * 0.134
            box(mesh, x, x + 0.153, height, height + 0.128, -3.826, -3.798, "Glazed tile")

    # The interior sill projects past the masonry and the curtains stack at the jambs.
    bevel_slab(mesh, -23.86, -23.51, y + 0.92, 0.055, -7.14, -4.86, 0.015, "Oak veneer")
    for z in (-7.14, -4.92):
        box(mesh, -23.85, -23.62, y + 0.92, y + 2.46, z, z + 0.055, "Oak veneer")
    # A slim track carries two drawn linen panels. Their folds open toward the hem.
    box(mesh, -23.47, -23.385, y + 2.61, y + 2.635, -7.30, -4.70, "Painted steel")
    for offset in (-1.31, 0.66):
        for index in range(32):
            t0, t1 = index / 32, (index + 1) / 32
            for low, high in ((0.43, 0.49), (0.49, 1.42), (1.42, 2.57), (2.57, 2.603)):
                for side in (-1, 1):
                    cloth = []
                    for t, level in ((t0, low), (t1, low), (t1, high), (t0, high)):
                        depth = 0.023 + 0.028 * (1 - level / 2.61)
                        thickness = 0.003 if level <= 0.43 or level >= 2.603 else 0.0015
                        cloth.append(mesh.vertex((-23.43 + side * thickness + depth * sin(tau * t * 5),
                                                  y + level, -6 + offset + t * 0.62)))
                    mesh.face(cloth if side > 0 else cloth[::-1], "Natural linen", shaded=True)
        for hook in range(6):
            z = -6 + offset + 0.62 * hook / 5
            box(mesh, -23.443, -23.417, y + 2.60, y + 2.617, z - 0.009, z + 0.009, "Painted steel")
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
                    if facade == "Brick" and (floor, z) in JULIET_BAYS:
                        inner = "Brick paired window"
                    if facade == "Stone" and floor > 0:
                        inner = "Stone loggia" if (floor, z) in STONE_LOGGIAS else "Stone window"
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
            if floor == 1 and name == "A":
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
    for index, asset, x, z, yaw, scale in (
        (1, "Distant masonry frontage", -27, -49, 4, 0.65),
        (2, "Distant masonry frontage", -6, -53, -3, 0.54),
        (3, "Distant glazed frontage", 14, -53, -8, 0.61),
        (4, "Distant masonry frontage", 31, -49, 2, 0.68),
        (5, "Distant masonry frontage", -15, 50, -4, 0.61),
        (6, "Distant masonry frontage", 22, 49, 4, 0.65),
    ):
        place(parts, f"Neighbouring street frontage {index}", asset, x, -0.14, z, yaw, role="context", scale=scale)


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
        # The repeated front row is a hedge. A staggered understory leaves
        # clear soil around the trunk and avoids alignment seen from above.
        depth = min(2.05, (z1 - z0) * 0.40)
        plants = [(x0 + 0.53 + n * 0.75, front) for n in range(5)]
        plants += [(x0 + 0.82, z1 - 0.72), (x1 - 0.78, z1 - 0.83),
                   (x0 + 0.63, z0 + depth), (x1 - 0.66, z0 + depth + 0.22)]
        for n, (x, z) in enumerate(plants, 1):
            plant = deepcopy(shrub)
            plant.update(name=f"Bed {index} planting {n}", asset=RESIDENTIAL + "/" + shrub["asset"],
                         lod1=RESIDENTIAL + "/" + shrub["lod1"], x=round(x, 3), y=0.41,
                         z=round(z, 3), yaw=rng.randrange(360), scale=round(rng.uniform(0.73, 0.94), 3))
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
    for x, z, scale in ((-20, -39, 0.94), (-1, -41, 0.84), (21, -39, 0.96), (3, 34, 1.02)):
        prop(f"Neighbourhood tree {x:+}", "Street tree", x, -0.14, z, int(x * 29) % 360, scale=scale)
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


def furnishings(parts):
    def prop(name, asset, x, y, z, yaw=0, *, scale=1):
        place(parts, name, asset, x, y, z, yaw, category="Props", scale=scale)

    # Equipment stays at solid window piers. Light fixtures are meshes from
    # the city kit, while the aperture carries the daylight under the shared rig.
    for index, (x, y, z, yaw) in enumerate(WALL_CONDENSERS, 1):
        prop(f"Wall condenser {index}", "Wall condenser", x, y, z, yaw, scale=0.84)
    prop("Cafe wall sign", "Cafe sign", -7.73, 2.65, -6.01, 90)
    prop("Cafe espresso machine", "Espresso machine", -21.75, 1.038, -9.64)
    prop("Cafe cup stacks", "Cup stack", -20.94, 1.038, -9.63)
    prop("Cafe pastry case", "Glass display case", -19.66, 0, -9.62, 180, scale=0.85)
    prop("Cafe rear stock", "Stocked timber cabinet", -23.13, 0, -7.1, 90)
    prop("Cafe rear sideboard", "Sideboard", -23.04, 0, -5.25, 90)
    for index, (x, z) in enumerate(((-20.55, -8.94), (-19.50, -7.80), (-19.50, -4.90)), 1):
        prop(f"Cafe pendant {index}", "Pendant light", x, 2.732, z)
    for index, (x, z) in enumerate(((14.7, 1.1), (12.45, -1.0), (20.0, 2.65)), 1):
        prop(f"Common room ceiling fixture {index}", "Linear ceiling light", x, 2.735, z, 90)
    prop("Common room reading lamp", "Floor lamp", 19.02, 0, 2.83)
    prop("Common room residents directory", "Lobby directory", 8.82, 0, 7.84, -90)
    for index, (x, z, yaw) in enumerate(((-20.6, -8.18, 160), (-20.57, -6.93, 18)), 1):
        prop(f"Dwelling dining chair {index}", "Bentwood cafe chair", x, 6, z, yaw)
    prop("Dwelling dining table", "Round cafe table", -20.58, 6, -7.57)
    prop("Dwelling facing the window", "Lounge chair", -22.67, 6, -6.76, -90)
    prop("Dwelling reading lamp", "Floor lamp", -23.12, 6, -8.16)
    prop("Dwelling window plant", "Round planter", -23.05, 6, -5.47, 0, scale=0.72)
    prop("Dwelling bedside pendant", "Pendant light", -22.62, 8.725, -10.01)
    prop("Dwelling kitchen pendant", "Pendant light", -21.98, 8.725, -5.19)
    prop("Dwelling corridor fixture", "Linear ceiling light", -16.90, 8.725, -7.43, 90)


def street_decals():
    def decal(name, texture, position, size, yaw, pitch, opacity, source):
        return dict(name=name, baseMap=DECALS + texture + "_Color.png",
                    normalMap=DECALS + texture + "_NormalGL.png", position=position, size=size,
                    yaw=yaw, pitch=pitch, opacity=opacity, normalBlend=0.28, drawDistance=26, source=source)

    return [
        decal("Brick entry runoff", "wall_rain_streaks/wall_leak_runoff",
              (-7.98, 0.92, -11.67), (0.51, 1.75, 0.54), -90, 0, 0.37, "ambientCG Leaking006, CC0"),
        decal("Stone entry runoff", "wall_rain_streaks/wall_leak_runoff",
              (7.98, 0.86, -11.67), (0.51, 1.63, 0.54), 90, 0, 0.27, "ambientCG Leaking006, CC0"),
        decal("Courtyard catch basin west", "manhole_drain/gully_drain_grate",
              (-6.05, 0.002, -11.42), (0.58, 0.44, 0.12), 0, 90, 0.94, "VastCore shared baked DBuffer decal"),
        decal("Courtyard catch basin east", "manhole_drain/gully_drain_grate",
              (6.06, 0.002, 7.94), (0.58, 0.44, 0.12), 180, 90, 0.94, "VastCore shared baked DBuffer decal"),
    ]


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
    envelope_details().export(FOLDER, "QuarterEnvelope")
    unit = dwelling()
    x, y, z = DWELLING_ORIGIN
    unit.points = [(px - x, py - y, pz - z) for px, py, pz in unit.points]
    unit.export(FOLDER, "QuarterDwelling")
    export_courtyard_flowers()
    concrete = surface("Concrete", "#B7ACA0", CONCRETE + "_Color.jpg",
                       CONCRETE + "_NormalGL.jpg", tile=0.55, strength=0.56)
    curb = dict(concrete, slot="Curb", tint="#C0B8A5")
    paver = surface("Paver", "#CFC1AC", CITY_TEXTURES + "/Portable/PavingStones073_Color.jpg",
                    CONCRETE + "_NormalGL.jpg", tile=0.68, strength=0.31)
    steel = surface("Painted steel", "#465A55", smoothness=0.32, metallic=0.33)
    enamel = surface("Drain enamel", "#878C81", smoothness=0.41, metallic=0.20)
    sill = dict(concrete, slot="Sill stone", tint="#C6B197", smoothness=0.32)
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
                 steel,
             ]),
        dict(name="Window rails, drainage fittings and mail banks", role="landmark", asset="QuarterEnvelope.fbx",
             source=ORIGINAL, materials=[sill, steel, enamel]),
        dict(name="A level 3 dwelling with open entrance, kitchen and window bay", role="landmark",
             asset="QuarterDwelling.fbx", source=ORIGINAL, collidable=True, x=x, y=y, z=z, materials=[
                 dict(concrete, slot="Lime plaster", tint="#E4D9C4", strength=0.20), enamel, steel, sill,
                 surface("Oak veneer", "#B7946A", TIMBER + "_Color.jpg", TIMBER + "_NormalGL.jpg",
                         tile=0.69, smoothness=0.31, strength=0.32),
                 surface("Natural linen", "#C7BB9F", smoothness=0.07),
                 surface("Woven blue", "#586F75", smoothness=0.09),
                 surface("Kitchen paint", "#929789", smoothness=0.31),
                 surface("Glazed tile", "#B6C3BC", smoothness=0.52),
             ]),
    ]
    buildings(parts)
    garden(parts)
    furnishings(parts)
    decals = street_decals()
    for part in parts:
        path = ROOT / part["asset"] if part["asset"].startswith("Assets/") else FOLDER / part["asset"]
        if not path.is_file():
            raise FileNotFoundError(path)
    for decal in decals:
        for key in ("baseMap", "normalMap"):
            if not (ROOT / decal[key]).is_file():
                raise FileNotFoundError(decal[key])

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
            view("dwelling-entry", (-15.7, 7.64, -7.33), (-21.92, 7.16, -7.55), 60),
            view("dwelling", (-19.02, 7.64, -7.41), (-23.34, 7.12, -7.21), 70),
        ],
        walk=route(), atmosphere=dict(sunAzimuth=29, ambientIntensity=1.05, sunIntensity=1.65, cloudCover=0.13),
        parts=parts, decals=decals,
    ))
    write_json(FOLDER / "model-source.json", {
        "models": [{"files": ["QuarterGround.fbx", "QuarterStructure.fbx", "QuarterEnvelope.fbx", "QuarterDwelling.fbx",
                              "CourtyardFlowers_lod0.fbx", "CourtyardFlowers_lod1.fbx"], "origin": "original",
                    "author": "VastCore", "license": "project", "notes": ORIGINAL}],
    })


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if "--flowers-only" in args:
        export_courtyard_flowers()
    else:
        build()
