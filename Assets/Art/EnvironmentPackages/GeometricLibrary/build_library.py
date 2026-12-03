"""Rebuild ARC-P01: blender -b -t 4 -P build_library.py.

Plan coordinates are Unity metres (x east, z north). Floor levels are 0.10,
3.70 and 7.30. The south forecourt enters between the two folded wings.
An east-side switchback connects both reading galleries; the cuts in the
gallery slabs follow the actual flights. A double-height west wall and the
north bridge frame the central volume.
"""

from collections import defaultdict
from math import ceil, cos, hypot, pi, sin
from pathlib import Path
from random import Random
import sys

import bpy
from mathutils import Vector


OUT = Path(__file__).resolve().parent
ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
LIBRARY_ONLY = "--library-only" in ARGS
MATERIALS = {
    "Concrete": (0.56, 0.51, 0.45), "Stone": (0.25, 0.25, 0.23),
    "Bronze": (0.28, 0.14, 0.065), "Graphite": (0.047, 0.049, 0.051),
    "Oak": (0.55, 0.32, 0.15), "Glass": (0.26, 0.43, 0.45),
    "ReadingBayGlass": (0.26, 0.43, 0.45),
    "Plaza": (0.47, 0.46, 0.42), "Lawn": (0.19, 0.23, 0.12),
    "Cream": (0.79, 0.70, 0.49), "Blue": (0.06, 0.23, 0.29),
    "Rust": (0.36, 0.11, 0.06), "Green": (0.16, 0.24, 0.14),
    "CanopyTimber": (0.52, 0.35, 0.20), "Soffit": (0.72, 0.61, 0.48),
    "ReadingFloor": (0.65, 0.47, 0.30), "Diffuser": (0.96, 0.86, 0.66),
    "Gasket": (0.035, 0.040, 0.038), "Pages": (0.69, 0.62, 0.48),
    "PlantingSoil": (0.20, 0.16, 0.11),
}
materials = {}
batches = defaultdict(lambda: ([], []))


def geometry(material, vertices, faces):
    points, polygons = batches[material]
    offset = len(points)
    # The same X reflection and winding conversion as build-rural-coastal.py.
    points.extend((-x, -z, y) for x, y, z in vertices)
    polygons.extend(tuple(offset + i for i in reversed(face)) for face in faces)


def slab(material, outline, top, depth):
    if isinstance(top, (float, int)):
        top = [top] * len(outline)
    # Counter-clockwise in x-z becomes clockwise on the Blender ground plane.
    polygon_area = sum(a[0] * b[1] - a[1] * b[0]
                       for a, b in zip(outline, outline[1:] + outline[:1]))
    if polygon_area > 0:
        outline, top = outline[::-1], top[::-1]
    n = len(outline)
    vertices = [(x, y, z) for (x, z), y in zip(outline, top)]
    vertices += [(x, y - depth, z) for (x, z), y in zip(outline, top)]
    faces = [tuple(range(n)), tuple(range(2 * n - 1, n - 1, -1))]
    faces += [(i, n + i, n + (i + 1) % n, (i + 1) % n) for i in range(n)]
    geometry(material, vertices, faces)


def box(material, x0, x1, z0, z1, base, top):
    slab(material, [(x0, z0), (x1, z0), (x1, z1), (x0, z1)], top, top - base)


def edge_profile(material, a, b, width, bottom_a, bottom_b):
    x0, y0, z0 = a
    x1, y1, z1 = b
    length = hypot(x1 - x0, z1 - z0)
    dx, dz = (z0 - z1) * width / (2 * length), (x1 - x0) * width / (2 * length)
    outline = [(x0 + dx, z0 + dz), (x1 + dx, z1 + dz),
               (x1 - dx, z1 - dz), (x0 - dx, z0 - dz)]
    vertices = [(x, y, z) for (x, z), y in zip(outline, [y0, y1, y1, y0])]
    vertices += [(x, y, z) for (x, z), y in zip(outline, [bottom_a, bottom_b, bottom_b, bottom_a])]
    faces = [(0, 1, 2, 3), (7, 6, 5, 4), (0, 4, 5, 1),
             (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
    geometry(material, vertices, faces)


def span(material, a, b, width, depth):
    edge_profile(material, a, b, width, a[1] - depth, b[1] - depth)


def export(name):
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for material, (vertices, faces) in batches.items():
        mesh = bpy.data.meshes.new(material)
        mesh.from_pydata(vertices, [], faces)
        mesh.update()
        mesh.materials.append(materials[material])
        uv = mesh.uv_layers.new(name="Metres")
        for face in mesh.polygons:
            axis = max(range(3), key=lambda i: abs(face.normal[i]))
            long_grain = material in {"CanopyTimber", "ReadingFloor"}
            uv_axes = ((1, 2), (0, 2), (1, 0) if long_grain else (0, 1))[axis]
            for loop_index in face.loop_indices:
                vertex = mesh.vertices[mesh.loops[loop_index].vertex_index].co
                uv.data[loop_index].uv = (vertex[uv_axes[0]], vertex[uv_axes[1]])
        obj = bpy.data.objects.new(material, mesh)
        bpy.context.collection.objects.link(obj)
        obj.select_set(True)
        if material in {"Concrete", "Bronze", "Graphite"}:
            bevel = obj.modifiers.new("Edge breaks", "BEVEL")
            bevel.width, bevel.segments = 0.013, 1
            bevel.limit_method = "ANGLE"
    bpy.ops.export_scene.fbx(filepath=str(OUT / name), use_selection=True, object_types={"MESH"},
                             apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True,
                             use_triangles=True, bake_anim=False, add_leaf_bones=False)
    batches.clear()


def facade(a, b, top_a, top_b, count, entrance=False, reading_bay_pane=None):
    x0, z0 = a
    x1, z1 = b

    def point(t):
        return x0 + (x1 - x0) * t, z0 + (z1 - z0) * t, top_a + (top_b - top_a) * t

    for i in range(count):
        xa, za, ya = point(i / count)
        xb, zb, yb = point((i + 1) / count)
        panel = "Concrete" if not entrance and (i + 1) % 4 == 0 else "Glass"
        door = entrance and i in {count // 2 - 1, count // 2}
        tmin = 3.28 if door else 0.14
        width = 0.38 if panel == "Concrete" else 0.024
        pane = "ReadingBayGlass" if i == reading_bay_pane and panel == "Glass" else panel
        edge_profile(pane, (xa, ya, za), (xb, yb, zb), width, tmin, tmin)
        foot = tmin if door and i == count // 2 else 0.11
        box("Graphite", xa - 0.039, xa + 0.039, za - 0.084, za + 0.084, foot, ya)
        box("Bronze", xa - 0.026, xa + 0.026, za - 0.090, za + 0.090, foot, ya - 0.05)
        if panel == "Glass":
            sill = 3.34 if door else 0.25
            span("Gasket", (xa, sill, za), (xb, sill, zb), 0.086, 0.045)
            span("Bronze", (xa, sill - 0.04, za), (xb, sill - 0.04, zb), 0.125, 0.045)
            if entrance and not door:
                inset = 0.16
                span("Graphite", (xa, sill, za + inset), (xb, sill, zb + inset), 0.22, 0.11)
                box("Graphite", xa - 0.043, xa + 0.043, za + 0.075, za + 0.28, 0.11, ya)
                if i == count // 2 - 2:
                    box("Graphite", xb - 0.043, xb + 0.043, zb + 0.075, zb + 0.28, 0.11, yb)
    for y in [3.70, 7.30]:
        span("Bronze", (x0, y, z0), (x1, y, z1), 0.138, 0.084)
        span("Gasket", (x0, y - 0.08, z0), (x1, y - 0.08, z1), 0.092, 0.026)
    span("Graphite", (x0, top_a - 0.05, z0), (x1, top_b - 0.05, z1), 0.15, 0.14)


def guard(a, b, base_a, base_b=None):
    base_b = base_a if base_b is None else base_b
    ax, az = a
    bx, bz = b
    count = ceil(hypot(bx - ax, bz - az) / 0.48)
    for i in range(count + 1):
        t = i / count
        x, z, y = ax + (bx - ax) * t, az + (bz - az) * t, base_a + (base_b - base_a) * t
        box("Graphite", x - 0.021, x + 0.021, z - 0.023, z + 0.023, y - 0.04, y + 1.02)
    span("Bronze", (ax, base_a + 1.07, az), (bx, base_b + 1.07, bz), 0.075, 0.07)


def staircase(x0, x1, z0, z1, base):
    for i in range(20):
        a = z0 + (z1 - z0) * i / 20
        b = z0 + (z1 - z0) * (i + 1) / 20
        top = base + 0.18 * (i + 1)
        box("Oak", x0, x1, min(a, b), max(a, b), top - 0.19, top)
        nose = a + (0.025 if b > a else -0.025)
        box("Bronze", x0, x1, min(a, nose), max(a, nose), top - 0.026, top + 0.001)
    for x in [x0 + 0.06, x1 - 0.06]:
        guard((x, z0), (x, z1), base, base + 3.60)
        span("Graphite", (x, base - 0.12, z0), (x, base + 3.48, z1), 0.15, 0.23)


def shelves(x, z, base, bay):
    rng = Random(f"{x}:{z}:{base}:{bay}")
    box("Gasket", x + 0.04, x + 0.46, z + 0.04, z + 1.44, base, base + 0.075)
    box("Oak", x, x + 0.048, z, z + 1.48, base + 0.075, base + 2.03)
    for limit in [z, z + 1.40]:
        box("Oak", x + 0.08, x + 0.50, limit, limit + 0.08, base, base + 2.03)
    for level, height in enumerate([0.12, 0.50, 0.88, 1.24, 1.59, 1.99]):
        y = base + height
        box("Oak", x + 0.08, x + 0.50, z, z + 1.48, y, y + 0.033)
        if level == 5:
            break
        box("Bronze", x + 0.495, x + 0.509, z + 0.04, z + 1.44, y, y + 0.018)
        offset = rng.uniform(0.12, 0.22)
        books = rng.randint(10, 19)
        for i in range(books):
            width = rng.uniform(0.026, 0.073)
            if offset + width > 1.37:
                break
            height = rng.uniform(0.168, 0.295)
            face = x + rng.uniform(0.39, 0.47)
            low = y + 0.033
            spine = rng.choice(("Cream", "Green", "Blue", "Rust", "Gasket", "Cream"))
            box(spine, face - 0.027, face, z + offset, z + offset + width, low, low + height)
            box("Pages", face - 0.205, face - 0.027, z + offset + 0.004, z + offset + width - 0.004,
                low + 0.003, low + height - 0.004)
            for cover in (offset, offset + width - 0.004):
                box(spine, face - 0.216, face - 0.021, z + cover, z + cover + 0.004, low, low + height)
            if i % 3 == 0:
                box("Pages", face, face + 0.001, z + offset + 0.007, z + offset + width - 0.007,
                    low + 0.06, low + 0.067)
            offset += width + (rng.uniform(0.04, 0.09) if i in {3, 9} else 0.007)


def strip_light(x, z0, z1, ceiling):
    box("Graphite", x - 0.034, x + 0.034, z0, z1, ceiling - 0.055, ceiling)
    box("Diffuser", x - 0.025, x + 0.025, z0 + 0.024, z1 - 0.024, ceiling - 0.061, ceiling - 0.051)


def reading_bay(near):
    """One 1.48 m bay, with its origin at the centre of the floor contact."""
    box("Gasket", -0.21, 0.21, -0.69, 0.69, 0.0, 0.075)
    box("Oak", -0.25, -0.218, -0.74, 0.74, 0.075, 2.03)
    for start, end in ((-0.74, -0.705), (0.705, 0.74)):
        box("Oak", -0.22, 0.25, start, end, 0.075, 2.03)
    box("Oak", -0.218, 0.25, -0.705, 0.705, 1.99, 2.03)
    # The hood hides the source from eye level; the lens faces the shelf below.
    box("Graphite", 0.207, 0.249, -0.60, 0.60, 1.963, 1.99)
    box("Diffuser", 0.210, 0.238, -0.57, 0.57, 1.960, 1.964)
    rng = Random(7106)
    for row, y in enumerate((0.12, 0.50, 0.88, 1.24, 1.59)):
        box("Oak", -0.218, 0.25, -0.705, 0.705, y, y + 0.033)
        box("Bronze", 0.237, 0.25, -0.68, 0.68, y + 0.006, y + 0.019)
        base = y + 0.033
        for group, (left, color) in enumerate(((-0.652, "Blue"), (-0.26, "Cream"), (0.24, "Green"))):
            offset = left + (0.045 if (row + group) % 3 == 1 else 0.0)
            end = offset + (0.30 if (row + group) % 3 == 2 else 0.37)
            while offset + 0.054 < end:
                width = min(rng.uniform(0.026, 0.065), end - offset)
                height = rng.uniform(0.19, 0.30)
                front = rng.uniform(0.150, 0.183)
                back = front - rng.uniform(0.13, 0.20)
                spine = color if rng.random() > 0.27 else rng.choice(("Rust", "Gasket"))
                if near:
                    # A rounded bound spine wraps around the page block and cover boards.
                    depth = min(width * 0.52, 0.023)
                    centre = offset + width * 0.5
                    arc = [(front + depth * cos(i * pi / 6), centre + width * 0.5 * sin(i * pi / 6))
                           for i in range(-3, 4)]
                    slab(spine, [(front - 0.009, offset), *arc, (front - 0.009, offset + width)],
                         base + height, height)
                    box("Pages", back + 0.006, front - 0.004, offset + 0.004, offset + width - 0.004,
                        base + 0.004, base + height - 0.005)
                    for side in (offset, offset + width - 0.003):
                        box(spine, back, front, side, side + 0.003, base, base + height)
                    if (row + group) % 2 == 0:
                        slab("Pages", [(x + 0.001, z) for x, z in arc[2:5]] + [(front + 0.001, arc[4][1]),
                                                                            (front + 0.001, arc[2][1])],
                             base + 0.065, 0.012)
                else:
                    box(spine, back, front + min(width * 0.52, 0.023), offset, offset + width,
                        base, base + height)
                offset += width + 0.006


bpy.ops.wm.read_factory_settings(use_empty=True)
for name, color in MATERIALS.items():
    material = bpy.data.materials.new(name)
    material.diffuse_color = (*color, 1)
    materials[name] = material

# The grass perimeter stays continuous behind the paved arrival court.
box("Lawn", -115, 115, -112, 115, -0.40, -0.07)
box("Plaza", -14, 14, -36, -14.7, -0.09, 0.10)
for x in [-13.6, -10.0, -6.4, -2.8, 2.8, 6.4, 10.0, 13.6]:
    box("Stone", x, x + 0.018, -36, -14.7, 0.10, 0.113)
for z in range(-35, -14, 2):
    box("Stone", -14, 14, z, z + 0.016, 0.10, 0.113)
outer_beds = [(x, z0, z1) for x in (-12.8, 9.8) for z0, z1 in ((-32, -28.5), (-24.2, -20.5))]
for x, z0, z1 in outer_beds + [(-6.35, -30.4, -26.7), (3.75, -30.9, -26.7)]:
    box("PlantingSoil", x, x + 3.0, z0, z1, 0.09, 0.21)
    for edge in (x, x + 2.9):
        box("Stone", edge, edge + 0.10, z0, z1, 0.10, 0.29)
    for edge in (z0, z1 - 0.10):
        box("Stone", x + 0.10, x + 2.90, edge, edge + 0.10, 0.10, 0.29)
if LIBRARY_ONLY:
    batches.clear()
else:
    export("Forecourt.fbx")

south = [(-15.2, -18), (-6.0, -20), (-4.2, -14.7), (4.2, -14.7), (7.0, -18.1), (14.8, -17)]
north = [(-12.4, 17.8), (-7.1, 19.8), (-4.2, 19.8), (4.2, 19.8), (7.0, 19.1), (14.8, 17.6)]
south_height = [10.95, 12.45, 10.35, 10.35, 11.35, 12.05]
north_height = [11.9, 11.4, 11.0, 11.0, 11.65, 10.8]
slab("Concrete", south + north[::-1], 0.10, 0.40)
box("ReadingFloor", -3.9, 3.9, -14.65, 12.0, 0.099, 0.109)
roof_edge = [(x, z - overhang) for (x, z), overhang in zip(south, [1.16, 1.25, 2.05, 2.05, 1.25, 1.12])]
for i in range(len(south) - 1):
    profile = [south_height[i], south_height[i + 1], north_height[i + 1], north_height[i]]
    profile = [height + 0.12 for height in profile]
    slab("Bronze", [roof_edge[i], roof_edge[i + 1], north[i + 1], north[i]], profile, 0.26)
    soffit = [height - 0.25 for height in profile[:2]]
    slab("CanopyTimber", [roof_edge[i], roof_edge[i + 1], south[i + 1], south[i]], soffit + soffit[::-1], 0.09)
    for material, rise, width, depth in [("Bronze", 0.14, 0.16, 0.39), ("Gasket", -0.19, 0.19, 0.038)]:
        ax, az = roof_edge[i]
        bx, bz = roof_edge[i + 1]
        span(material, (ax, south_height[i] + rise, az), (bx, south_height[i + 1] + rise, bz), width, depth)
    facade(south[i], south[i + 1], south_height[i], south_height[i + 1], 6,
           entrance=(i == 2), reading_bay_pane=4 if i == 0 else None)
    facade(north[i], north[i + 1], north_height[i], north_height[i + 1], 4)
facade(south[0], north[0], south_height[0], north_height[0], 22)
facade(south[-1], north[-1], south_height[-1], north_height[-1], 22)

# The lower entrance canopy attaches below the curtain-wall spandrel.
slab("Bronze", [(-4.36, -14.78), (-4.82, -17.38), (4.82, -17.38), (4.36, -14.78)],
     [3.86, 3.66, 3.66, 3.86], 0.16)
slab("CanopyTimber", [(-4.33, -14.77), (-4.76, -17.30), (4.76, -17.30), (4.33, -14.77)],
     [3.69, 3.49, 3.49, 3.69], 0.085)
for x in [-3.2, -1.6, 0, 1.6, 3.2]:
    span("Graphite", (x, 3.65, -14.75), (x, 3.45, -17.30), 0.085, 0.105)
    span("Diffuser", (x, 3.54, -15.19), (x, 3.41, -16.92), 0.032, 0.012)

# Tapered concrete buttresses give the folded elevation its scale and depth.
for x, z, lean, height in [(-12.4, -18.9, 1.9, 11.55), (-6, -20, 1.35, 12.30),
                            (7, -18.1, -1.6, 11.32), (13.8, -17.3, -0.8, 11.65)]:
    geometry("Concrete", [(x - 0.65, 0.10, z - 0.12), (x + 0.65, 0.10, z - 0.12),
                          (x + 0.33 + lean, height, z - 0.12), (x - 0.76 + lean, height, z - 0.12),
                          (x - 0.65, 0.10, z + 0.47), (x + 0.65, 0.10, z + 0.47),
                          (x + 0.33 + lean, height, z + 0.47), (x - 0.76 + lean, height, z + 0.47)],
             [(3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (2, 3, 7, 6), (1, 2, 6, 5), (3, 0, 4, 7)])

for floor in [3.70, 7.30]:
    west = [(-14.2, -17.4), (-5.2, -17.4), (-5.2, 5.5), (-3.7, 12.0), (-11.8, 17.7)]
    slab("ReadingFloor", west, floor, 0.28)
    slab("Soffit", west, floor - 0.275, 0.027)
    guard((-5.2, -17.4), (-5.2, 5.5), floor)
    guard((-5.2, 5.5), (-3.7, 12.0), floor)
    east_and_bridge = [(5.6, 14.5, -3, 17), (5.6, 14.5, -16.3, -10.2),
                       (5.6, 7.25, -10.2, -3), (13.5, 14.5, -10.2, -3),
                       (-9.4, 6.1, 12.0, 16.3)]
    for x0, x1, z0, z1 in east_and_bridge:
        box("ReadingFloor", x0, x1, z0, z1, floor - 0.28, floor)
        box("Soffit", x0, x1, z0, z1, floor - 0.302, floor - 0.275)
    guard((5.61, -16.3), (5.61, 12.0), floor)
    guard((-3.7, 12.0), (5.61, 12.0), floor)
    for x in [-8.7, -7.3, -5.9, 6.1]:
        box("Oak", x, x + 0.09, -15.7, 11.6, floor - 0.39, floor - 0.27)
    for z in [12.6, 13.3, 14.0, 14.7, 15.4]:
        box("Oak", -9.0, 5.7, z, z + 0.085, floor - 0.37, floor - 0.27)
    for x, start in [(-11.0, -15.3), (-7.1, -16.1), (6.4, -15.0), (11.9, -2.0)]:
        for z in range(0, 4):
            z0 = start + z * 5.2
            strip_light(x, z0, z0 + 3.3, floor - 0.31)
    for x in [-11.9, -9.8, -7.7, 13.8]:
        for i, z in enumerate([0.0, 2.1, 4.2, 6.3, 8.4]):
            if (x, z, floor) == (-7.7, 2.1, 7.30):
                continue  # Replaced by the local-pivot bay in layout.json.
            shelves(x, z, floor, i)
for x in [-12.7, -10.5, -8.3, 12.8]:
    for i, z in enumerate([-6.2, -3.8, -1.4, 1.0, 3.4]):
        shelves(x, z, 0.10, i)
staircase(7.45, 9.86, -10.20, -3, 0.10)
staircase(10.63, 13.20, -3, -10.20, 3.70)
# Guard the gallery's stair cutbacks; leave the lower and upper landings open.
guard((10.63, -10.19), (13.2, -10.19), 3.70)
guard((7.45, -10.2), (9.87, -10.2), 7.30)
guard((7.45, -3.02), (13.2, -3.02), 7.30)
for x in [-12, -4, 4, 12]:
    box("Graphite", x - 0.16, x + 0.16, 13.9, 14.2, 0.10, 10.72)

# Bridge across the hall under the folded roof and suspend the main fixtures.
for z in [-9.1, -2.2, 4.7, 11.6]:
    span("CanopyTimber", (-11.5, 10.06, z), (13.85, 10.43, z), 0.22, 0.35)
    for x in [-3.8, 3.8]:
        box("Graphite", x - 0.016, x + 0.016, z - 0.024, z + 0.024, 9.45, 9.88)
    span("Graphite", (-3.85, 9.47, z), (3.85, 9.47, z), 0.078, 0.064)
    span("Diffuser", (-3.78, 9.407, z), (3.78, 9.407, z), 0.051, 0.009)
export("Library.fbx")
if not LIBRARY_ONLY:
    for near in (True, False):
        reading_bay(near)
        export("ReadingBay_lod0.fbx" if near else "ReadingBay_lod1.fbx")
