"""Rebuild ARC-P01: blender -b -t 4 -P build_library.py.

Plan coordinates are Unity metres (x east, z north). Floor levels are 0.10,
3.70 and 7.30. The south forecourt enters between the two folded wings.
An east-side switchback connects both reading galleries; the cuts in the
gallery slabs follow the actual flights. A double-height west wall and the
north bridge frame the central volume.
"""

from collections import defaultdict
from math import ceil, hypot
from pathlib import Path

import bpy
from mathutils import Vector


OUT = Path(__file__).resolve().parent
MATERIALS = {
    "Concrete": (0.56, 0.51, 0.45), "Stone": (0.25, 0.25, 0.23),
    "Bronze": (0.28, 0.14, 0.065), "Graphite": (0.047, 0.049, 0.051),
    "Oak": (0.55, 0.32, 0.15), "Glass": (0.26, 0.43, 0.45),
    "Plaza": (0.47, 0.46, 0.42), "Lawn": (0.19, 0.23, 0.12),
    "Cream": (0.79, 0.70, 0.49), "Blue": (0.06, 0.23, 0.29),
    "Rust": (0.36, 0.11, 0.06), "Green": (0.16, 0.24, 0.14),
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


def span(material, a, b, width, depth):
    x0, y0, z0 = a
    x1, y1, z1 = b
    length = hypot(x1 - x0, z1 - z0)
    dx, dz = (z0 - z1) * width / (2 * length), (x1 - x0) * width / (2 * length)
    slab(material, [(x0 + dx, z0 + dz), (x1 + dx, z1 + dz),
                    (x1 - dx, z1 - dz), (x0 - dx, z0 - dz)], [y0, y1, y1, y0], depth)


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
            uv_axes = ((1, 2), (0, 2), (0, 1))[axis]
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


def facade(a, b, top_a, top_b, count, entrance=False):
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
        width = 0.38 if panel == "Concrete" else 0.035
        span(panel, (xa, ya, za), (xb, yb, zb), width, min(ya, yb) - tmin)
        if ya != yb:
            # The panel above is a raked extrusion. Close the triangular difference at the sill.
            low = min(ya, yb)
            span(panel, (xa, tmin + ya - low, za), (xb, tmin + yb - low, zb), width,
                 max(0.015, abs(ya - yb)))
        box("Graphite", xa - 0.049, xa + 0.049, za - 0.049, za + 0.049,
            tmin if door and i == count // 2 else 0.11, ya)
    for y in [3.30, 3.70, 7.30, 10.20]:
        span("Bronze", (x0, y, z0), (x1, y, z1), 0.105, 0.085)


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
    box("Oak", x, x + 0.08, z, z + 1.48, base, base + 2.03)
    for limit in [z, z + 1.40]:
        box("Oak", x + 0.08, x + 0.50, limit, limit + 0.08, base, base + 2.03)
    for level in range(5):
        y = base + 0.10 + level * 0.38
        box("Oak", x + 0.08, x + 0.50, z, z + 1.48, y, y + 0.033)
        if level == 4:
            break
        offset = 0.13
        for i in range(10):
            width = 0.071 + ((i + level * 3 + bay) % 4) * 0.012
            height = 0.17 + ((2 * i + level + bay) % 5) * 0.026
            color = ("Cream", "Green", "Blue", "Rust", "Cream")[(i + 2 * level + bay) % 5]
            box(color, x + 0.14, x + 0.44, z + offset, z + offset + width, y + 0.033, y + height)
            offset += width + (0.07 if i in {2, 6} else 0.018)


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
export("Forecourt.fbx")

south = [(-15.2, -18), (-6.0, -20), (-4.2, -14.7), (4.2, -14.7), (7.0, -18.1), (14.8, -17)]
north = [(-12.4, 17.8), (-7.1, 19.8), (-4.2, 19.8), (4.2, 19.8), (7.0, 19.1), (14.8, 17.6)]
south_height = [10.95, 12.45, 10.35, 10.35, 11.35, 12.05]
north_height = [11.9, 11.4, 11.0, 11.0, 11.65, 10.8]
slab("Concrete", south + north[::-1], 0.10, 0.40)
for i in range(len(south) - 1):
    profile = [south_height[i], south_height[i + 1], north_height[i + 1], north_height[i]]
    slab("Bronze", [south[i], south[i + 1], north[i + 1], north[i]], profile, 0.28)
    span("Bronze", (south[i][0], south_height[i] + 0.13, south[i][1] - 0.54),
         (south[i + 1][0], south_height[i + 1] + 0.13, south[i + 1][1] - 0.54), 0.88, 0.49)
    facade(south[i], south[i + 1], south_height[i], south_height[i + 1], 6, entrance=(i == 2))
    facade(north[i], north[i + 1], north_height[i], north_height[i + 1], 4)
facade(south[0], north[0], south_height[0], north_height[0], 22)
facade(south[-1], north[-1], south_height[-1], north_height[-1], 22)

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
    slab("Oak", west, floor, 0.28)
    guard((-5.2, -17.4), (-5.2, 5.5), floor)
    guard((-5.2, 5.5), (-3.7, 12.0), floor)
    box("Oak", 5.6, 14.5, -3, 17, floor - 0.28, floor)
    box("Oak", 5.6, 14.5, -16.3, -10.2, floor - 0.28, floor)
    box("Oak", 5.6, 7.25, -10.2, -3, floor - 0.28, floor)
    box("Oak", 13.50, 14.5, -10.2, -3, floor - 0.28, floor)
    box("Oak", -9.4, 6.1, 12.0, 16.3, floor - 0.28, floor)
    guard((5.61, -16.3), (5.61, 12.0), floor)
    guard((-3.7, 12.0), (5.61, 12.0), floor)
    for x in [-8.7, -7.3, -5.9, 6.1]:
        box("Oak", x, x + 0.09, -15.7, 11.6, floor - 0.39, floor - 0.27)
    for z in [12.6, 13.3, 14.0, 14.7, 15.4]:
        box("Oak", -9.0, 5.7, z, z + 0.085, floor - 0.37, floor - 0.27)
    for x in [-11.9, -9.8, -7.7, 13.8]:
        for i, z in enumerate([0.0, 2.1, 4.2, 6.3, 8.4]):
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
export("Library.fbx")
