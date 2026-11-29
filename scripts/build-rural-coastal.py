"""Author the Rural Coastal FBXs and their Unity layouts with Blender.

blender -b -t 4 --python scripts/build-rural-coastal.py -- --output <folder> [--section Wetland]
The output contains source meshes and textures. Unity builds the placeable prefabs from layout.json.
"""

import argparse
import json
import math
from pathlib import Path
import random
import struct
import sys
import zlib

import bpy
from mathutils import Vector
from mathutils.noise import noise


ROOT = Path(__file__).resolve().parents[1]
SURFACES = "Assets/Resources/RegionMap3D/Surfaces"
MODELS = "Assets/Art/Models"
LOAM = "Assets/Art/Textures/NAT/grassland_loam_soil/Ground009_1K-JPG"
TURF = "Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG"
MUD = "Assets/Resources/RegionMap3D/Surfaces/Wash/Ground007_1K-JPG"
CLIFF = f"{SURFACES}/Cliff/rock_boulder_cracked"
TALUS = f"{SURFACES}/Talus/rocks_ground_06"
BANK_TREE = "Assets/Art/EnvironmentPackages/RiverGravelBar"
CONCRETE = "Assets/Art/ModernCity/Textures/Storefront/Concrete034_1K-JPG"
IRON = "Assets/Art/Textures/CNT/forged_weathered_iron/forged_weathered_iron"
ORIGINAL = "VastCore original mesh; Blender authoring in scripts/build-rural-coastal.py"


def lerp(a, b, t):
    return a + (b - a) * t


def smooth(low, high, value):
    t = max(0.0, min(1.0, (value - low) / (high - low)))
    return t * t * (3.0 - 2.0 * t)


def noise_at(x, z, scale, seed=0.0):
    return noise(Vector((x * scale, z * scale, seed)))


def grain(x, z):
    return noise_at(x, z, 0.53, 8.1) * 0.64 + noise_at(x, z, 1.74, 11.6) * 0.36


class Mesh:
    """Geometry in Unity metres and axes, converted once at FBX export."""

    def __init__(self):
        self.points = []
        self.faces = []
        self.surfaces = []
        self.texcoords = []
        self.shaded = []
        self.paint = []

    def vertex(self, point):
        self.points.append(tuple(point))
        return len(self.points) - 1

    def face(self, indices, surface, uv=None, shaded=False):
        self.faces.append(tuple(indices))
        self.surfaces.append(surface)
        self.texcoords.append(uv)
        self.shaded.append(shaded)

    def attach(self, source, position, yaw=0.0, scale=1.0):
        offset = len(self.points)
        sine, cosine = math.sin(yaw), math.cos(yaw)
        for a, b, c in source.points:
            self.vertex((position[0] + scale * (a * cosine + c * sine),
                         position[1] + scale * b,
                         position[2] + scale * (-a * sine + c * cosine)))
        for face, material, uv, shaded in zip(source.faces, source.surfaces, source.texcoords, source.shaded):
            self.face((index + offset for index in face), material, uv, shaded)

    def projected_uv(self, face):
        a, b, c = (Vector(self.points[index]) for index in face[:3])
        normal = (b - a).cross(c - a)
        axis = max(range(3), key=lambda i: abs(normal[i]))
        u, v = ((2, 1), (0, 2), (0, 1))[axis]
        return [(self.points[index][u], self.points[index][v]) for index in face]

    def export(self, folder, name):
        data = bpy.data.meshes.new(name)
        # Unity's baked-axis import then preserves the authored X/Z positions.
        data.from_pydata([(-x, -z, y) for x, y, z in self.points], [],
                         [face[::-1] for face in self.faces])
        slots = {}
        for surface in dict.fromkeys(self.surfaces):
            slots[surface] = len(slots)
            data.materials.append(bpy.data.materials.get(surface) or bpy.data.materials.new(surface))
        uv_layer = data.uv_layers.new(name="UVMap")
        for i, polygon in enumerate(data.polygons):
            polygon.material_index = slots[self.surfaces[i]]
            polygon.use_smooth = self.shaded[i]
            uv = self.texcoords[i] or self.projected_uv(self.faces[i])
            for index, pair in zip(polygon.loop_indices, reversed(uv)):
                uv_layer.data[index].uv = pair
        if self.paint:
            colours = data.color_attributes.new(name="TerrainMix", type="FLOAT_COLOR", domain="POINT")
            colours.data.foreach_set("color", [v for colour in self.paint for v in colour])
        obj = bpy.data.objects.new(name, data)
        bpy.context.collection.objects.link(obj)
        for selected in bpy.context.selected_objects:
            selected.select_set(False)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.export_scene.fbx(filepath=str(folder / f"{name}.fbx"), use_selection=True, object_types={"MESH"},
                                 apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
                                 axis_forward="-Z", axis_up="Y", bake_space_transform=True,
                                 mesh_smooth_type="OFF", use_triangles=True, path_mode="STRIP", colors_type="LINEAR")
        data.calc_loop_triangles()
        print(f"{name}: {len(data.loop_triangles)} triangles", flush=True)
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.meshes.remove(data)


def surface(slot, tint="#FFFFFF", color="", normal="", roughness="", tile=1.0,
            smoothness=0.24, strength=0.72, metallic=0.0, opacity=1.0):
    return dict(slot=slot, tint=tint, color=color, normal=normal, roughness=roughness,
                tile=tile, smoothness=smoothness, normalStrength=strength, metallic=metallic, opacity=opacity)


def ambient(slot, prefix, tint="#FFFFFF", tile=1.0, smoothness=0.25, strength=0.68, has_roughness=True):
    return surface(slot, tint, prefix + "_Color.jpg", prefix + "_NormalGL.jpg",
                   prefix + "_Roughness.jpg" if has_roughness else "", tile, smoothness, strength)


def polyhaven(slot, prefix, resolution, tint="#FFFFFF", tile=1.0, smoothness=0.25, strength=0.7, metallic=0.0):
    return surface(slot, tint, f"{prefix}_diff_{resolution}.jpg", f"{prefix}_nor_gl_{resolution}.jpg",
                   f"{prefix}_rough_{resolution}.jpg", tile, smoothness, strength, metallic)


def part(name, role, asset, *, lod1="", position=(0, 0, 0), yaw=0, scale=1, materials=(),
         source=ORIGINAL, ground_layers=None, keep_ground=(), foliage=(), water=None, lod0_height=None):
    x, y, z = position
    result = dict(name=name, role=role, asset=asset, lod1=lod1, x=round(x, 4), y=round(y, 4), z=round(z, 4),
                  yaw=round(yaw, 2), scale=round(scale, 4), materials=list(materials), source=source)
    if ground_layers:
        result["groundLayers"] = ground_layers
        result["keepGroundSlots"] = list(keep_ground)
    if foliage:
        result["foliageSlots"] = list(foliage)
    if water:
        result["coastWater"] = water
    if lod0_height is not None:
        result["lod0ScreenHeight"] = lod0_height
    return result


def view(id, eye, look, fov=51):
    return dict(id=id, eye=[round(v, 4) for v in eye], look=list(look), fov=fov)


def eye_at(height, x, z):
    return (x, height(x, z) + 1.63, z)


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def layout(folder, label, reference, walk, views, parts):
    write_json(folder / "layout.json", dict(label=label, reference=reference,
               views=views, walk=[{"values": [round(x, 3), 0, round(z, 3)]} for x, z in walk], parts=parts))


def terrain(x_values, z_values, height, paint):
    result = Mesh()
    width = len(x_values)
    for z in z_values:
        for x in x_values:
            y = height(x, z)
            result.vertex((x, y, z))
            result.paint.append(paint(x, z, y))
    for row in range(len(z_values) - 1):
        for col in range(width - 1):
            a = row * width + col
            result.face((a, a + width, a + width + 1, a + 1), "Ground", shaded=True)
    return result


def span(start, end, step):
    steps = math.ceil((end - start) / step)
    return [lerp(start, end, i / steps) for i in range(steps + 1)]


def write_rgba(path, size, pixel):
    """Write 8-bit, untagged PNG data. UV (0,0) is the lower-left corner."""
    def chunk(name, body):
        return struct.pack(">I", len(body)) + name + body + struct.pack(">I", zlib.crc32(name + body))

    image = bytearray()
    for row in reversed(range(size)):
        image.append(0)
        for col in range(size):
            image.extend(pixel(col / (size - 1), row / (size - 1)))
    contents = b"\x89PNG\r\n\x1a\n"
    contents += chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
    contents += chunk(b"IDAT", zlib.compress(image, 7))
    contents += chunk(b"IEND", b"")
    path.write_bytes(contents)


def pixel8(value):
    return max(0, min(255, round(value * 255)))


def water_surface(folder, extent, mesh_span, level, depth, *, protected_pool):
    mesh = Mesh()
    half = mesh_span * 0.5
    mesh.face(tuple(mesh.vertex((x, level, z)) for x, z in
              ((-half, -half), (-half, half), (half, half), (half, -half))), "Water")
    mesh.export(folder, "WaterSurface")

    def shore(u, v):
        x, z = (u - 0.5) * extent, (v - 0.5) * extent
        d = depth(x, z)
        exposure = 0.08 if protected_pool else 0.18
        return (pixel8(max(0.0, d) / 12.75), pixel8(exposure), pixel8(0.1),
                pixel8(smooth(-0.07, 0.015, d)))

    write_rgba(folder / "Shore_Mask.png", 512, shore)
    return part("Shallow channel" if protected_pool else "Sheltered harbor water", "water", "WaterSurface.fbx",
                materials=[surface("Water", "#416571", smoothness=0.9, opacity=0.78)],
                water=dict(shore="Shore_Mask.png", extent=extent, pool=protected_pool))


def source_manifests(folder, parts, textures=()):
    models = {}
    for item in parts:
        if item["asset"].startswith("Assets/"):
            continue
        for file in (item["asset"], item["lod1"]):
            if file:
                models.setdefault(item["source"], []).append(file)
    write_json(folder / "model-source.json", {
        "models": [
            {"files": sorted(set(files)), "origin": "original", "author": "VastCore",
             "license": "project", "notes": source}
            for source, files in models.items()
        ]
    })
    if textures:
        write_json(folder / "texture-source.json", {"sets": [
            dict(files=[name], origin="original", author="VastCore", license="project",
                 source=source, tileMetres=size, notes=notes)
            for name, source, size, notes in textures
        ]})


def shoreline_source():
    return ("Shore_Mask.png", ORIGINAL, 0,
            "Linear lookup data for RegionCoastWater. R is depth, G exposure, B sediment and A water mask.")


def shared_rocks(name, family, slug, position, scale, yaw, role="cluster"):
    base = f"{MODELS}/{family}/{slug}"
    return part(name, role, base + "_lod0.fbx", lod1=base + "_lod1.fbx",
                position=position, scale=scale, yaw=yaw, source=f"DS-011 shared model {family}")


def bank_trees(parts, height, positions, rng):
    source_parts = json.loads((ROOT / BANK_TREE / "layout.json").read_text(encoding="utf-8-sig"))["parts"]
    tree = next(item for item in source_parts if item["asset"] == "BankTree_lod0.fbx")
    for i, (x, z, scale) in enumerate(positions):
        parts.append(part(f"Woodland edge {i + 1}", "context", f"{BANK_TREE}/{tree['asset']}",
                          lod1=f"{BANK_TREE}/{tree['lod1']}", position=(x, height(x, z) - 0.045, z),
                          yaw=rng.uniform(0, 360), scale=scale, materials=tree["materials"],
                          foliage=tree.get("foliageSlots", ()), source=tree["source"]))


def ring_tube(mesh, centers, radii, sides, material):
    """A tapered tube swept along a stem or metal fastener."""
    rings = []
    steps = len(centers) - 1
    for j, (center, radius) in enumerate(zip(centers, radii)):
        before, after = centers[max(j - 1, 0)], centers[min(j + 1, steps)]
        axis = (after - before).normalized()
        reference = Vector((1, 0, 0)) if abs(axis.x) < 0.85 else Vector((0, 0, 1))
        tangent = axis.cross(reference).normalized()
        across = tangent.cross(axis)
        ring = []
        for k in range(sides):
            angle = math.tau * k / sides
            ring.append(mesh.vertex(center + radius * (across * math.cos(angle) + tangent * math.sin(angle))))
        rings.append(ring)
    for j in range(steps):
        for k in range(sides):
            k1 = (k + 1) % sides
            mesh.face((rings[j][k], rings[j][k1], rings[j + 1][k1], rings[j + 1][k]), material,
                      [(k / sides, j / steps), ((k + 1) / sides, j / steps),
                       ((k + 1) / sides, (j + 1) / steps), (k / sides, (j + 1) / steps)], True)
    mesh.face(rings[0][::-1], material)
    mesh.face(rings[-1], material)


def marsh_center(z):
    return 3.0 * math.sin((z + 11) * 0.071) + 1.55 * math.sin((z - 3) * 0.137)


def marsh_width(z):
    return 3.75 + 1.65 * smooth(-13, 15, z) + 0.65 * math.sin(z * 0.19)


def marsh_margin(x, z):
    return abs(x - marsh_center(z)) - marsh_width(z) + 1.05 * noise_at(x, z, 0.13, 6.4)


def marsh_path(z):
    return marsh_center(z) - marsh_width(z) - 4.1 - 0.48 * math.sin(z * 0.18)


def marsh_height(x, z):
    margin = marsh_margin(x, z)
    bed = -0.85 + 0.87 * smooth(-4.7, 0.0, margin)
    bed += 0.26 * smooth(-0.18, 3.2, margin) + 0.67 * smooth(2.5, 10.5, margin)
    banks = smooth(6.0, 23.0, margin) * (1.45 + 2.4 * noise_at(x, z, 0.035, 7.5))
    banks += smooth(64, 103, z) * (1.9 + 4.4 * noise_at(x, z, 0.036, 5.14))
    hummocks = 0.16 * noise_at(x, z, 0.42, 2.8) + 0.07 * grain(x, z)
    path = 1.0 - smooth(0.42, 1.12, abs(x - marsh_path(z)))
    return bed + banks + hummocks * lerp(1.0, 0.26, path) - 0.065 * path


def marsh_paint(x, z, y):
    path = 1.0 - smooth(0.45, 1.18, abs(x - marsh_path(z)))
    mud = 1.0 - smooth(0.08, 0.44, y + 0.23 * noise_at(x, z, 0.34, 2.7))
    grass = smooth(0.18, 0.78, y + grain(x, z) * 0.42) * (1 - 0.88 * path) * (1 - mud)
    return (max(0.0, 1 - grass - mud), grass, mud, 0.86 + 0.13 * smooth(0.02, 0.58, y))


def reed_leaf(mesh, base, angle, length, width, rise, material, segments):
    forward = Vector((math.cos(angle), 0, math.sin(angle)))
    across = Vector((-forward.z, 0, forward.x))
    rows = []
    for i in range(segments + 1):
        t = i / segments
        middle = base + length * t * forward + Vector((0, rise * t + 0.21 * length * math.sin(math.pi * t), 0))
        half = width * max(0.014, math.sin(math.pi * (0.12 + 0.88 * t)) ** 0.86) * 0.5
        fold = Vector((0, -half * (0.27 + 0.19 * t), 0))
        rows.append((mesh.vertex(middle - across * half + fold),
                     mesh.vertex(middle),
                     mesh.vertex(middle + across * half + fold)))
    for i in range(segments):
        for k in range(2):
            mesh.face((rows[i][k], rows[i + 1][k], rows[i + 1][k + 1], rows[i][k + 1]), material,
                      [(k / 2, i / segments), (k / 2, (i + 1) / segments),
                       ((k + 1) / 2, (i + 1) / segments), ((k + 1) / 2, i / segments)], True)


def reed_clump(seed, low=False):
    mesh = Mesh()
    rng = random.Random(seed)
    stem_count = 7 if low else 12
    for i in range(stem_count):
        angle = rng.uniform(0, math.tau)
        root = Vector((rng.uniform(-0.31, 0.31), -0.035, rng.uniform(-0.26, 0.26)))
        height = rng.uniform(0.83, 1.87)
        bend = Vector((math.cos(angle) * 0.23 + 0.10, 0, math.sin(angle) * 0.22))
        centre = lambda t: root + bend * t * t + Vector((0, t * height, 0))
        dry = i % 5 == 0
        material = "DryBlade" if dry else ("ReedBlade" if i % 3 else "NewBlade")
        stem = "DryStem" if dry else "ReedStem"
        sides = 3 if low else 4
        ring_tube(mesh, [centre(t) for t in (0, 0.36, 0.73, 1)],
                  [0.009, 0.007, 0.005, 0.002], sides, stem)
        for j in range(2 if low else rng.choice((2, 3, 4))):
            t = rng.uniform(0.22, 0.42) + j * 0.143
            leaf_length = rng.uniform(0.21, 0.66) * (1.12 - t * 0.52)
            reed_leaf(mesh, centre(t), angle + j * 2.49, leaf_length, rng.uniform(0.018, 0.033),
                      rng.uniform(-0.21, 0.13), material, 3 if low else 5)
        if i % 3 != 1:
            tip = centre(1)
            head = rng.uniform(0.13, 0.29)
            plume_tips = 3 if low else 5
            for j in range(plume_tips):
                a = angle + j * 2.4
                t = j / plume_tips
                shoot = tip + Vector((0.08 * t, head * t, 0))
                reach = head * (0.28 - t * 0.21)
                end = shoot + Vector((math.cos(a) * reach + 0.025, head * 0.33, math.sin(a) * reach))
                ring_tube(mesh, [shoot, shoot.lerp(end, 0.68), end], [0.005, 0.007, 0.001], 3, "ReedPlume")
    return mesh


def leaf_texture(folder, name, crop):
    def pixel(u, v):
        along = 0.72 + 0.28 * v
        center = math.exp(-abs(u - 0.5) * (65 if crop else 84))
        if crop:
            rib = (v + 0.52 * abs(u - 0.5) + 0.2 * (u - 0.5) ** 2) * 9.0
            branches = math.exp(-30 * abs(rib - round(rib))) * 0.66
        else:
            branches = 0.37 * math.sin(u * 93.0) ** 8
        micro = 0.025 * noise_at(u, v, 23.0, 8.9)
        light = along * (0.65 + 0.24 * center + 0.15 * branches) + micro
        return pixel8(light), pixel8(light * 1.05), pixel8(light * 0.91), 255

    write_rgba(folder / name, 256, pixel)


def floating_leaves(seed, level):
    result = Mesh()
    rng = random.Random(seed)
    for i in range(21):
        z = rng.uniform(-15.5, -1.8)
        x = marsh_center(z) - marsh_width(z) + rng.uniform(0.3, 1.35)
        if marsh_height(x, z) > level - 0.025:
            continue
        radius = rng.uniform(0.048, 0.108)
        angle = rng.uniform(0, math.tau)
        middle = result.vertex((x, level + 0.009, z))
        rim = []
        for j in range(13):
            a = angle + (math.tau - 0.36) * j / 12
            rim.append(result.vertex((x + math.cos(a) * radius, level + 0.012 + 0.009 * math.cos(a),
                                      z + math.sin(a) * radius)))
        for j in range(len(rim) - 1):
            result.face((middle, rim[j + 1], rim[j]), "FloatingLeaf", shaded=True)
    return result


def build_wetland(folder):
    rng = random.Random(6149)
    x_values = span(-96, -48, 2.0)[:-1] + span(-48, 48, 0.46) + span(48, 96, 2.0)[1:]
    z_values = span(-35, 79, 0.46) + span(79, 151, 1.75)[1:]
    ground = terrain(x_values, z_values, marsh_height, marsh_paint)
    ground.export(folder, "MarshTerrain")
    layers = [ambient("BankLoam", LOAM, "#B8B49C", 0.68),
              ambient("WetMeadow", TURF, "#929277", 0.63, strength=0.64),
              ambient("Silt", MUD, "#88806D", 1.06, smoothness=0.4)]
    parts = [part("Mud shelves, channel and dry bank", "terrain", "MarshTerrain.fbx",
                  materials=[ambient("Ground", LOAM, "#9E9B7C", 0.73)], ground_layers=layers)]
    parts.append(water_surface(folder, 192, 192, 0.008, lambda x, z: 0.008 - marsh_height(x, z), protected_pool=True))

    leaf_texture(folder, "Reed_Color.png", False)
    reed_surfaces = [surface(name, tint, color="Reed_Color.png") for name, tint in (
        ("ReedBlade", "#696F3B"), ("NewBlade", "#879054"), ("DryBlade", "#A69B6B"),
        ("ReedStem", "#777C4B"), ("DryStem", "#A79567"), ("ReedPlume", "#9B8253"))]
    prototypes = [[reed_clump(9021 + n * 3, low) for n in range(6)] for low in (False, True)]
    for side in (-1, 1):
        for index, z0 in enumerate(range(-25, 57, 12)):
            near, far = Mesh(), Mesh()
            for j in range(48):
                z = z0 + rng.uniform(0.20, 11.8)
                offset = rng.uniform(-0.56, 3.22)
                x = marsh_center(z) + side * (marsh_width(z) + offset)
                y = marsh_height(x, z)
                patch = noise_at(x, z, 0.21, 4.7)
                if y < -0.17 or abs(x - marsh_path(z)) < 1.0 or (patch < -0.22 and j % 3):
                    continue
                scale = rng.uniform(0.78, 1.31) * lerp(1.20, 0.87, smooth(-0.15, 0.44, y))
                if offset > 2.0 and patch > 0.18:
                    scale *= 0.54
                yaw = rng.uniform(0, math.tau)
                model = rng.randrange(len(prototypes[0]))
                origin = (x, y - 0.025, z)
                near.attach(prototypes[0][model], origin, yaw, scale)
                far.attach(prototypes[1][model], origin, yaw, scale)
            if not near.faces:
                continue
            near.paint = [(1, 0.72, 0, 1)] * len(near.points)
            far.paint = [(1, 0.72, 0, 1)] * len(far.points)
            slug = f"ReedStand{'West' if side < 0 else 'East'}{index + 1:02}"
            near.export(folder, f"{slug}_lod0")
            far.export(folder, f"{slug}_lod1")
            parts.append(part(slug, "cover", f"{slug}_lod0.fbx", lod1=f"{slug}_lod1.fbx",
                              materials=reed_surfaces, foliage=[v["slot"] for v in reed_surfaces], lod0_height=0.28))
    floats = floating_leaves(52, 0.008)
    floats.paint = [(1, 0.88, 0, 1)] * len(floats.points)
    floats.export(folder, "FloatingLeaves")
    parts.append(part("Floating leaves in the quiet margin", "cluster", "FloatingLeaves.fbx",
                      materials=[surface("FloatingLeaf", "#75804A", color="Reed_Color.png")],
                      foliage=["FloatingLeaf"]))

    trees = [(rng.uniform(14, 34) * side, z, rng.uniform(0.88, 1.51))
             for side in (-1, 1) for z in (6, 14, 21, 31, 38, 46, 51, 58, 62, 70, 77)]
    bank_trees(parts, marsh_height, trees, rng)
    walk = [(marsh_path(z), z) for z in range(-21, 37, 4)]
    views = [view("ground", eye_at(marsh_height, marsh_path(-11) + 1.55, -11), (-0.7, 0.52, 10), 48),
             view("overview", (-18, 26, -27), (0, 0, 16), 49)]
    layout(folder, "湿地・ヨシの水路", "https://www.fws.gov/apps/carp/sites/default/files/documents/"
           "2024-10/marsh-migration-and-thin-layer-placement-on-blackwater-national-wildlife-refuge-1_1.pdf",
           walk, views, parts)
    source_manifests(folder, parts, (shoreline_source(),
                     ("Reed_Color.png", ORIGINAL, 0.64, "Hand-authored blade and stem tone and venation.")))


def cliff_toe(z):
    return 23 + 3.6 * math.sin(z * 0.073) + 2.1 * math.sin(z * 0.19)


def apron_width(z):
    return 15 + 14 * math.exp(-((z - 7) / 21) ** 2) + 9 * math.exp(-((z - 31) / 16) ** 2)


def talus_run(x, z):
    return (cliff_toe(z) - x) / apron_width(z)


def talus_path(z):
    return cliff_toe(z) - apron_width(z) - 2.6 + math.sin(z * 0.17) * 0.7


def talus_height(x, z):
    run = talus_run(x, z)
    low = 0.45 + 1.1 * noise_at(x, z, 0.049, 4.7) + 0.010 * (z + 23)
    flank = 9.3 * max(0.0, 1 - run) ** 1.38 if 0 < run < 1 else 9.3 * (1 - smooth(0, 1, run))
    ridges = 0.85 * noise_at(x, z, 0.15, 4.3) + 0.36 * grain(x, z)
    trail = 1.0 - smooth(0.45, 1.03, abs(x - talus_path(z)))
    return low + flank + ridges * lerp(1.0, 0.21, trail) * lerp(1.0, 0.3, smooth(0.35, 1.12, run)) - trail * 0.07


def talus_paint(x, z, y):
    run = talus_run(x, z) + 0.15 * grain(x, z)
    gravel = 0.94 * (1.0 - smooth(0.71, 1.11, run))
    grass = (1.0 - gravel) * smooth(0.13, 0.76, grain(x, z) + 0.67)
    grass *= smooth(0.53, 1.28, abs(x - talus_path(z)))
    return 1.0 - gravel - grass, grass, gravel, 0.91 + 0.09 * smooth(-0.15, 0.19, grain(x, z))


def rock_face():
    mesh = Mesh()
    # Narrow vertical joints intersect thicker, near-horizontal beds. Rims continue onto the cap.
    floors = (0, 0.75, 2.2, 2.37, 4.7, 5.31, 5.72, 8.4, 8.64,
              12.2, 12.55, 13.45, 16.75, 17.03, 19.95, 20.51, 20.94, 24.05, 24.37, 25.9)
    bends = (0.16, 0.85, 0.26, 0.04, 1.21, 1.56, 0.69, 0.95, 0.29, 1.2,
             0.25, 0.54, 0.71, 0.39, 1.4, 0.68, 0.36, 0.62, 0.13, 0.39)
    z_values = span(-40, 94, 0.65)
    columns = []
    for z in z_values:
        y0 = talus_height(cliff_toe(z), z) - 0.7
        ledge = 1.3 * noise_at(z, 0, 0.12, 4.15)
        shoulder = smooth(-40, -23, z) * (1 - smooth(67, 94, z))
        joint = 1.0 - smooth(0.035, 0.21, abs(math.sin((z + 1.35 * math.sin(z * 0.163)) * 0.49)))
        column = []
        for level, bend in zip(floors, bends):
            height = y0 + level * shoulder + 0.8 * noise_at(z, level, 0.12, 3.46)
            height += 0.46 * math.sin(z * 0.11 + 0.047 * level)
            x = cliff_toe(z) + 0.092 * level - bend + ledge + joint * (0.59 + 0.028 * level)
            x += 1.12 * noise_at(z, level, 0.22, 3.1)
            if level == 0:
                height = talus_height(x, z) - 1.45
            column.append(mesh.vertex((x, height, z)))
        top_x, top_y, _ = mesh.points[column[-1]]
        column.append(mesh.vertex((top_x + 3.8, top_y + 0.40 * noise_at(z, 0, 0.24, 1.1), z)))
        column.append(mesh.vertex((top_x + 18, top_y - 1.6 + 1.5 * noise_at(z, 0, 0.07, 3.1), z)))
        columns.append(column)
    for i in range(len(columns) - 1):
        a, b = columns[i:i + 2]
        for j in range(len(a) - 1):
            indices = (a[j], b[j], b[j + 1], a[j + 1])
            band = "DarkParting" if j in (2, 7, 9, 12, 15, 17) else ("UpperBeds" if j > 9 else "LowerBeds")
            if band == "DarkParting" and noise_at(i, j, 0.12, 6.55) > 0.23:
                band = "LowerBeds"
            uvs = [(mesh.points[k][2] + mesh.points[k][0] * 0.18, mesh.points[k][1]) for k in indices]
            mesh.face(indices, band, uvs, True)
    return mesh


def meadow_props(parts, height, positions, rng):
    for i, (x, z) in enumerate(positions):
        scale = rng.uniform(0.72, 1.7)
        slug = ("nat_grass_tussock__seeded_tall_grass" if i % 4 == 0
                else "nat_grass_tussock__lush_meadow_clump")
        parts.append(shared_rocks(f"Grass at the edge {i + 1}", "NAT/nat_grass_tussock", slug,
                                 (x, height(x, z) - 0.045, z), scale, rng.uniform(0, 360), "cover"))


def build_talus(folder):
    rng = random.Random(8834)
    z_values = span(-46, 76, 0.49) + span(76, 138, 1.35)[1:]
    slope = terrain(span(-63, 56, 0.53), z_values, talus_height, talus_paint)
    slope.export(folder, "TalusTerrain")
    rock_face().export(folder, "StratifiedCliff")
    layers = [ambient("ApronDust", LOAM, "#B2A48E", 0.78),
              ambient("ToeMeadow", TURF, "#959978", 0.62),
              polyhaven("Rockfall", TALUS, "1k", "#C5BDB2", 0.68, strength=0.78)]
    faces = [polyhaven("LowerBeds", CLIFF, "1k", "#86807A", 0.63),
             polyhaven("UpperBeds", CLIFF, "1k", "#97918B", 0.59),
             polyhaven("DarkParting", CLIFF, "1k", "#817A74", 0.67, strength=0.88)]
    parts = [part("Talus slope and meadow toe", "terrain", "TalusTerrain.fbx", ground_layers=layers),
             part("Jointed and bedded rock face", "terrain", "StratifiedCliff.fbx", materials=faces)]
    parts[-1]["rockTextureMetres"] = 2.6

    slabs = ("stratified_ledge__fractured_edge", "fractured_boulder__split_cleft",
             "stratified_ledge__horizontal_step", "weathered_slab__tapered_shale")
    talus_stone = polyhaven("*", CLIFF, "1k", "#8F8982", 0.94, strength=0.77)
    for i in range(52):
        z = rng.uniform(-29, 69)
        run = rng.uniform(0.12, 0.93)
        x = cliff_toe(z) - apron_width(z) * run
        y = talus_height(x, z)
        scale = rng.uniform(0.61, 1.44) * lerp(0.82, 1.58, run)
        block = shared_rocks(f"Fallen bed block {i + 1}", "NAT/nat_stratified_slab",
                             slabs[i % len(slabs)], (x, y - 0.24 * scale, z), scale,
                             rng.uniform(0, 360), "landmark")
        block["materials"] = [talus_stone]
        block["rockTextureMetres"] = 1.42
        parts.append(block)
    for i in range(262):
        z = rng.uniform(-30, 69)
        run = rng.uniform(0.12, 1.0)
        x = cliff_toe(z) - apron_width(z) * run
        if noise_at(x, z, 0.22, 3.8) < -0.22 and i % 2:
            continue
        scale = rng.uniform(0.67, 2.04) * lerp(0.99, 0.72, run)
        scale *= 1 + 0.23 * smooth(0.22, 0.47, run) * (1 - smooth(0.79, 0.97, run))
        y = talus_height(x, z)
        slug = "nat_pebble_cluster__dense_talus_patch" if i % 3 else "nat_pebble_cluster__sparse_angular_gravel"
        parts.append(shared_rocks(f"Angular debris patch {i + 1}", "NAT/nat_pebble_cluster", slug,
                                  (x, y - 0.08 * scale, z), scale, rng.uniform(0, 360)))
        parts[-1]["materials"] = [polyhaven("*", CLIFF, "1k", "#918C82", 0.92, strength=0.78)]
        parts[-1]["rockTextureMetres"] = 0.81
    grasses = [(talus_path(z) + rng.choice((-1, 1)) * rng.uniform(1.0, 3.8), z)
               for z in (rng.uniform(-24, 50) for _ in range(60))]
    meadow_props(parts, talus_height, grasses, rng)
    trees = [(-rng.uniform(25, 43), rng.uniform(28, 80), rng.uniform(0.9, 1.8)) for _ in range(23)]
    bank_trees(parts, talus_height, trees, rng)
    walk = [(talus_path(z), z) for z in range(-25, 52, 6)]
    views = [view("ground", eye_at(talus_height, talus_path(-15), -15), (10, 8.5, 16), 51),
             view("overview", (-28, 34, -28), (12, 9, 19), 56)]
    layout(folder, "崖錐・割れ岩の斜面", "https://irma.nps.gov/DataStore/FileSource/Get/"
           "2230193?filename=MORA_Geomorphology_20160705.pdf", walk, views, parts)
    source_manifests(folder, parts)


ROW_PITCH = 0.94
FIELD_ORIGIN = -22.83


def field_bank(z):
    return 0.37 * math.sin(z * 0.20) + 0.50 * math.sin(z * 0.072)


def field_beds(x, z):
    limits = smooth(-27.5, -25.2, z) * (1 - smooth(35.5, 40.8, z))
    left = smooth(-25.4, -23.3, x) * (1 - smooth(-2.7, -1.67, x - field_bank(z)))
    right = smooth(2.65, 3.54, x - field_bank(z)) * (1 - smooth(27.7, 29.5, x))
    return limits * left, limits * right


def row_offset(z):
    return 0.18 * math.sin(z * 0.13) + 0.12 * math.sin(z * 0.38)


def field_height(x, z):
    bank = field_bank(z)
    left, right = field_beds(x, z)
    outside = 1 - max(left, right)
    y = 0.64 + 0.028 * (z + 24) + 0.54 * noise_at(x, z, 0.073, 2.71)
    y += 0.38 * smooth(-2.4, 1.1, x - bank)
    bank_width = 1.0 - smooth(0.53, 1.76, abs(x - bank))
    y += 0.45 * bank_width * smooth(-29, -25, z) * (1 - smooth(37, 45, z))
    ridge = 0.5 + 0.5 * math.cos(math.tau * (x - FIELD_ORIGIN - row_offset(z)) / ROW_PITCH)
    bare_ridge = 0.5 + 0.5 * math.cos(math.tau * (x - z * 0.065) / 0.66)
    y += (0.18 * ridge ** 1.6 - 0.042) * left + (0.105 * bare_ridge ** 1.4 - 0.025) * right
    y += grain(x, z) * (0.13 * outside + 0.039)
    y += (smooth(28, 51, abs(x)) + smooth(43, 81, z)) * (2.6 + 4.2 * noise_at(x, z, 0.030, 5.0))
    return y


def field_paint(x, z, y):
    left, right = field_beds(x, z)
    path = 1.0 - smooth(0.24, 0.69, abs(x - field_bank(z) - 0.73))
    margin = (1 - min(1, left + right)) * (1 - 0.82 * path)
    grass = margin * lerp(0.64, 0.99, smooth(-0.32, 0.46, grain(x, z)))
    exposed_clods = (left + right) * smooth(-0.09, 0.40, grain(x, z)) * 0.31
    return 1 - grass - exposed_clods, grass, exposed_clods, lerp(0.84, 1, smooth(-0.25, 0.3, grain(x, z)))


def crop_leaf(mesh, angle, size, rise, rng, material, lod1):
    width = rng.uniform(0.19, 0.30) * size / 0.36
    steps = 4 if lod1 else 7
    across_steps = 2 if lod1 else 4
    forward = Vector((math.cos(angle), 0, math.sin(angle)))
    right = Vector((-forward.z, 0, forward.x))
    rows = []
    for row in range(steps + 1):
        t = row / steps
        length = size * t
        y = 0.032 + rise * (1.13 * math.sin(math.pi * t * 0.75) - 0.22 * t)
        taper = (math.sin(math.pi * (0.04 + 0.955 * t)) ** 0.8) * smooth(0.04, 0.32, t)
        row_indices = []
        for col in range(across_steps + 1):
            u = col / across_steps * 2 - 1
            lobes = 1 + abs(u) * math.cos(t * 24 + angle) * 0.11
            position = length * forward + right * (0.5 * width * taper * u * lobes)
            position.y = y - (0.034 * abs(u) + 0.014 * math.cos(t * 28) * u) * taper
            row_indices.append(mesh.vertex(position))
        rows.append(row_indices)
    for row in range(steps):
        for col in range(across_steps):
            indices = (rows[row][col], rows[row][col + 1], rows[row + 1][col + 1], rows[row + 1][col])
            uv = [(col / across_steps, row / steps), ((col + 1) / across_steps, row / steps),
                  ((col + 1) / across_steps, (row + 1) / steps), (col / across_steps, (row + 1) / steps)]
            mesh.face(indices, material, uv, True)


def crop_plant(seed, low):
    rng = random.Random(seed)
    mesh = Mesh()
    angles = rng.uniform(0, math.tau)
    for i in range(5 if low else 8):
        inner = i >= (3 if low else 5)
        crop_leaf(mesh, angles + i * 2.39 + rng.uniform(-0.24, 0.24),
                  rng.uniform(0.23, 0.47) * (0.66 if inner else 1.0),
                  rng.uniform(0.09, 0.19) * (1.65 if inner else 1.0), rng,
                  "YoungLeaf" if inner else ("PaleLeaf" if i % 4 == 0 else "CropLeaf"), low)
    return mesh


def build_fields(folder):
    rng = random.Random(1885)
    near_x = span(-31, 32, 0.145)
    x_values = span(-62, -31, 0.9)[:-1] + near_x + span(32, 62, 0.9)[1:]
    ground = terrain(x_values, span(-38, 64, 0.46) + span(64, 148, 1.78)[1:], field_height, field_paint)
    ground.export(folder, "FieldTerrain")
    layers = [ambient("TilledLoam", LOAM, "#9D8C79", 0.89, strength=0.91),
              ambient("BankGrass", TURF, "#909B72", 0.79),
              ambient("DryClods", LOAM, "#BEA88B", 1.36, strength=0.97)]
    parts = [part("Furrows, earthen bank and field access", "terrain", "FieldTerrain.fbx", ground_layers=layers)]
    leaf_texture(folder, "Crop_Color.png", True)
    surfaces = [surface(name, tint, color="Crop_Color.png") for name, tint in (
        ("CropLeaf", "#60794C"), ("PaleLeaf", "#7C8867"), ("YoungLeaf", "#819254"))]
    plants = [([crop_plant(717 + i, False) for i in range(6)]), ([crop_plant(717 + i, True) for i in range(6)])]
    for row0 in range(0, 23, 6):
        for segment, start in enumerate(range(-24, 35, 14)):
            near, far = Mesh(), Mesh()
            for row in range(row0, min(row0 + 6, 23)):
                count = 19
                for j in range(count):
                    if rng.random() < 0.07:
                        continue
                    z = start + (j + rng.uniform(-0.24, 0.34)) * 14 / count
                    x = FIELD_ORIGIN + row * ROW_PITCH + row_offset(z) + rng.uniform(-0.125, 0.125)
                    if field_beds(x, z)[0] < 0.86:
                        continue
                    model = rng.randrange(len(plants[0]))
                    position = x, field_height(x, z) - 0.026, z
                    yaw = rng.uniform(0, math.tau)
                    scale = rng.uniform(0.72, 1.23) * lerp(0.87, 1.08, smooth(-0.26, 0.26, grain(x, z)))
                    near.attach(plants[0][model], position, yaw, scale)
                    far.attach(plants[1][model], position, yaw, scale)
            if not near.faces:
                continue
            near.paint = [(1, 0.84, 0, 1)] * len(near.points)
            far.paint = [(1, 0.84, 0, 1)] * len(far.points)
            slug = f"PlantedBeds{row0 // 6 + 1}{segment + 1}"
            near.export(folder, f"{slug}_lod0")
            far.export(folder, f"{slug}_lod1")
            parts.append(part(slug, "cover", f"{slug}_lod0.fbx", lod1=f"{slug}_lod1.fbx",
                              materials=surfaces, foliage=[v["slot"] for v in surfaces], lod0_height=0.28))

    positions = [(field_bank(z) - rng.uniform(0.75, 1.40), z) for z in
                 (rng.uniform(-27, 37) for _ in range(86))]
    meadow_props(parts, field_height, positions, rng)
    for index, x in enumerate((-26.5, -23.7, -20.9, -18.1, -15.3, -12.5, -9.7)):
        z = 40
        parts.append(shared_rocks(f"Field boundary rail {index + 1}", "STR/str_wooden_fence",
                                 "str_wooden_fence__rail_2bar_intact", (x, field_height(x, z) - 0.10, z),
                                 0.90, 0, "landmark"))
    trees = [(rng.uniform(-51, 48), rng.uniform(49, 75), rng.uniform(0.88, 1.49)) for _ in range(27)]
    bank_trees(parts, field_height, trees, rng)
    walk = [(field_bank(z) + 0.73, z) for z in range(-23, 41, 5)]
    views = [view("ground", eye_at(field_height, field_bank(-17) + 0.79, -17), (-6, 1.3, 9), 52),
             view("overview", (26, 34, -36), (-1, 2, 8), 52)]
    layout(folder, "農村の畑と畦", "https://www.maff.go.jp/kanto/chiikinet/chiba/photo/index_2023.html",
           walk, views, parts)
    source_manifests(folder, parts, (("Crop_Color.png", ORIGINAL, 0.52,
                                     "Hand-authored leaf midrib, secondary veins and surface tone."),))


QUAY_LEVEL = 2.44


def harbor_height(x, z):
    shore = 2.6 + 0.75 * math.sin(z * 0.072) + 0.26 * math.sin(z * 0.19)
    back = 2.28 + smooth(26.5, 53, -x) * (4.8 + 5.5 * noise_at(x, z, 0.044, 9.2))
    back += smooth(42, 66, z) * (2.9 + 4.0 * noise_at(x, z, 0.07, 9.5))
    quay = smooth(-38, -35.57, z) * (1 - smooth(47.47, 50, z))
    cut = lerp(smooth(-0.21, 5.4, x), smooth(-0.39, 0.002, x), quay)
    harbor = lerp(back, -3.4 + 0.53 * noise_at(x, z, 0.078, 3.5), cut)
    headland = smooth(35, 58, x + z * 0.37) * smooth(29, 53, z)
    waterbed = -2.85 + (shore + 4.35 * noise_at(x, z, 0.041, 8.8)) * headland * 2.0
    return lerp(harbor, waterbed, smooth(4, 10, x))


def harbor_paint(x, z, y):
    turf = smooth(0.35, 2.2, y + grain(x, z) * 0.78)
    turf *= max(smooth(24, 31, -x), smooth(46, 57, z), smooth(20, 40, x))
    shore = (1 - turf) * (0.43 + 0.48 * (1 - smooth(-0.1, 2.5, y)))
    return 1 - turf - shore, turf, shore, 0.96


def bevel_slab(mesh, x0, x1, y, depth, z0, z1, bevel, top, sides=None):
    sides = sides or top

    def perimeter(inset, height):
        left, right = x0 + inset, x1 - inset
        front, back = z0 + inset, z1 - inset
        corner = bevel * (1 if not inset else 0.63)
        corners = ((left + corner, front), (left, front + corner),
                   (left, back - corner), (left + corner, back),
                   (right - corner, back), (right, back - corner),
                   (right, front + corner), (right - corner, front))
        return [mesh.vertex((x, height, z)) for x, z in corners]

    lower = perimeter(bevel * 0.4, y - depth)
    edge = perimeter(0, y - bevel * 0.57)
    upper = perimeter(bevel * 0.49, y)
    for ring, nxt in ((lower, edge), (edge, upper)):
        for i in range(8):
            j = (i + 1) % 8
            mesh.face((ring[i], ring[j], nxt[j], nxt[i]), sides)
    mesh.face(upper, top)
    mesh.face(lower[::-1], sides)


def quay_apron():
    mesh = Mesh()
    # The recessed joint is visible, with continuous support for the walking route.
    bevel_slab(mesh, -32.0, -0.045, QUAY_LEVEL - 0.018, 0.32, -35.6, 47.5, 0.08, "Joint")
    rng = random.Random(2747)
    columns = (-31.9, -24.4, -15.7, -7.6, -1.04, -0.016)
    for col in range(len(columns) - 1):
        z = -35.52
        while z < 47.35:
            finish = min(47.46, z + rng.uniform(3.5, 6.0))
            if finish - z < 0.10:
                break
            thin = col == len(columns) - 2
            top = "QuayCoping" if thin else ("PatchedConcrete" if rng.random() < 0.26 else "Apron")
            bevel_slab(mesh, columns[col] + 0.009, columns[col + 1] - 0.011,
                       QUAY_LEVEL + rng.uniform(-0.009, 0.009), 0.20, z, finish - 0.025,
                       0.018 if not thin else 0.034, top)
            z = finish
    # The lower access ledge reveals the wall face from the landward end.
    for i in range(9):
        x = -1.35 + 0.35 * i
        bevel_slab(mesh, x, x + 0.348, QUAY_LEVEL - (i + 1) * 0.149, 0.48,
                   -23.35, -20.52, 0.038, "QuayCoping")
    for z in (-12.8, 3.5, 22.2, 37.1):
        bevel_slab(mesh, -5.7, -4.92, QUAY_LEVEL + 0.007, 0.027, z, z + 0.29, 0.015, "Joint")
        for i in range(7):
            x = -5.67 + 0.105 * i
            bevel_slab(mesh, x, x + 0.073, QUAY_LEVEL + 0.017, 0.015,
                       z + 0.022, z + 0.272, 0.006, "Apron")
    return mesh


def quay_wall():
    mesh = Mesh()
    rng = random.Random(6403)
    z = -35.6
    while z < 47.49:
        length = min(47.5 - z, rng.uniform(3.9, 5.1))
        joint = min(0.012, length * 0.08)
        start, end = z + joint, z + length - joint
        x = rng.uniform(-0.027, 0.006)
        levels = (-2.8, -0.64, -0.035, 0.18, 0.53, 1.31, 1.64, 2.16, 2.385)
        rings = [(mesh.vertex((x, y, start)), mesh.vertex((x, y, end))) for y in levels]
        offset = rng.random()
        for j in range(len(levels) - 1):
            y0, y1 = [(y + 2.8) / 5.185 for y in levels[j:j + 2]]
            indices = (rings[j][0], rings[j + 1][0], rings[j + 1][1], rings[j][1])
            mesh.face(indices, "TideMarkedConcrete",
                      [(offset, y0), (offset, y1), (offset + length / 4.8, y1), (offset + length / 4.8, y0)])
        mesh.face((mesh.vertex((x - 0.11, -2.8, end)), rings[0][1], rings[-1][1],
                   mesh.vertex((x - 0.11, 2.385, end))), "TideMarkedConcrete")
        z += length
    # Continuous core behind the very small joints and the seaward return at the end.
    bevel_slab(mesh, -0.42, -0.065, QUAY_LEVEL - 0.055, 5.21, -35.63, 47.53, 0.035, "SeamInside")
    bevel_slab(mesh, -21.7, -0.055, QUAY_LEVEL - 0.075, 4.91, 47.36, 47.51, 0.025, "QuayReturn")
    return mesh


def tide_texture(folder):
    photo = bpy.data.images.load(str(ROOT / (CONCRETE + "_Color.jpg")), check_existing=True)
    width, height = photo.size
    rgba = list(photo.pixels[:])
    import numpy as np
    values = np.array(rgba, dtype=np.float32).reshape(height, width, 4)
    # Repeat the source within the 4.8 m face UV to maintain the aggregate scale.
    repeats = 2

    def pixel(u, v):
        col = round((u * repeats % 1.0) * (width - 1))
        row = round((v * repeats % 1.0) * (height - 1))
        base = values[row, col, :3]
        irregular = 0.043 * noise_at(u, 0, 8.2, 2.3) + 0.026 * noise_at(u, v, 15.0, 7.8)
        tide = 0.54 + irregular
        wet = 1 - smooth(tide - 0.028, tide + 0.046, v)
        algae = (1 - smooth(tide + 0.02, tide + 0.094, v)) * smooth(tide - 0.115, tide - 0.011, v)
        algae *= smooth(-0.51, 0.58, noise_at(u * 1.68, v, 31.0, 1.5)) * 0.52
        runoff = smooth(0.20, 0.68, noise_at(u * 6.8, v * 0.44, 13.0, 1.8)) * 0.21
        salt = (1 - smooth(0.012, 0.039, abs(v - tide - 0.024))) * 0.095
        out = (base * (1 - wet * 0.36 - runoff) + salt) * (1 - algae)
        out += np.array((0.29, 0.277, 0.185)) * algae
        return pixel8(out[0]), pixel8(out[1]), pixel8(out[2]), 255

    write_rgba(folder / "QuayFace_Color.png", 1024, pixel)


def bollard(lod1):
    mesh = Mesh()
    bevel_slab(mesh, -0.255, 0.256, 0.048, 0.048, -0.216, 0.225, 0.024, "CastIron")
    points = ((0.042, 0.158), (0.077, 0.167), (0.135, 0.129), (0.224, 0.102),
              (0.309, 0.107), (0.36, 0.139), (0.404, 0.20), (0.462, 0.218),
              (0.488, 0.21), (0.508, 0.17), (0.514, 0.092))
    if lod1:
        points = points[::2]
    centres = [Vector((0.079 * smooth(0.26, 0.51, y), y, 0)) for y, radius in points]
    ring_tube(mesh, centres, [radius for y, radius in points], 12 if lod1 else 28, "CastIron")
    for x, z in ((-0.184, -0.156), (-0.184, 0.156), (0.184, -0.156), (0.184, 0.156)):
        ring_tube(mesh, [Vector((x, y, z)) for y in (0.035, 0.079, 0.093)],
                  [0.03, 0.03, 0.019], 6, "AnchorBolts")
    return mesh


def fender(lod1):
    mesh = Mesh()
    center = Vector((0, 0.89, 0))
    # Reused marine tire fender profile with real inner opening and rounded sidewalls.
    profile = ((0.022, 0.235), (0.042, 0.34), (0.090, 0.403), (0.145, 0.428),
               (0.192, 0.433), (0.261, 0.430), (0.327, 0.408), (0.36, 0.353),
               (0.366, 0.286), (0.355, 0.233), (0.284, 0.212), (0.091, 0.21))
    if lod1:
        profile = profile[::2]
    sides = 22 if lod1 else 54
    contours = []
    for index, (front, radius) in enumerate(profile):
        ring = []
        for k in range(sides):
            a = math.tau * k / sides
            groove = 0.008 * (index in (3, 4, 5) and (k + index) % 3 == 0 and not lod1)
            r = radius - groove
            ring.append(mesh.vertex((front + center.x, center.y + r * math.cos(a), center.z + r * math.sin(a))))
        contours.append(ring)
    for j, ring in enumerate(contours):
        j1 = (j + 1) % len(contours)
        for k in range(sides):
            k1 = (k + 1) % sides
            indices = ring[k], ring[k1], contours[j1][k1], contours[j1][k]
            mesh.face(indices, "Rubber", [(k / sides, j / len(contours)), ((k + 1) / sides, j / len(contours)),
                                         ((k + 1) / sides, (j + 1) / len(contours)),
                                         (k / sides, (j + 1) / len(contours))], True)
    for i in range(6):
        turn = (i % 2) * math.pi / 2
        centers = [Vector((0.093 + 0.045 * math.cos(a) * math.cos(turn),
                           1.21 + 0.073 * i + 0.057 * math.sin(a),
                           0.045 * math.cos(a) * math.sin(turn))) for a in
                   (math.tau * k / 12 for k in range(13))]
        ring_tube(mesh, centers, [0.011] * len(centers), 4 if lod1 else 6, "AnchorBolts")
    return mesh


def build_harbor(folder):
    rng = random.Random(5248)
    x_values = span(-65, -0.55, 0.68) + [-0.36, -0.20, -0.06, 0.006, 0.12] + span(0.62, 83, 0.68)
    ground = terrain(x_values, span(-44, 95, 0.68), harbor_height, harbor_paint)
    ground.export(folder, "HarborTerrain")
    quay_apron().export(folder, "QuayApron")
    quay_wall().export(folder, "QuayWall")
    tide_texture(folder)
    ground_layers = [ambient("ShoreLoam", LOAM, "#A9A18D", 0.75),
                     ambient("HarborGrass", TURF, "#A1A379", 0.72),
                     polyhaven("ShoreStone", TALUS, "1k", "#B9B6A6", 0.63, strength=0.87)]
    concrete = [ambient(name, CONCRETE, tint, 0.59, strength=0.65, has_roughness=False) for name, tint in (
        ("Apron", "#BDBAB2"), ("PatchedConcrete", "#B0ADA5"),
        ("QuayCoping", "#D0C9B8"), ("Joint", "#77756D"), ("QuayReturn", "#A7A39B"),
        ("SeamInside", "#6A6256"))]
    face = surface("TideMarkedConcrete", "#B9B5A8", "QuayFace_Color.png",
                   CONCRETE + "_NormalGL.jpg", smoothness=0.18, strength=0.71)
    parts = [part("Back shore and harbor bed", "terrain", "HarborTerrain.fbx", ground_layers=ground_layers),
             part("Jointed concrete apron and access steps", "terrain", "QuayApron.fbx", materials=concrete),
             part("Vertical berth face and tide marks", "context", "QuayWall.fbx", materials=[face, *concrete])]
    parts.append(water_surface(folder, 192, 460, 0.004, lambda x, z: 0.004 - harbor_height(x, z),
                               protected_pool=False))
    for suffix, low in (("lod0", False), ("lod1", True)):
        bollard(low).export(folder, f"MooringBollard_{suffix}")
        fender(low).export(folder, f"TireFender_{suffix}")
    iron = [polyhaven("CastIron", IRON, "1k", "#7B7061", smoothness=0.24, metallic=0.48),
            polyhaven("AnchorBolts", IRON, "1k", "#9F8A6E", smoothness=0.24, metallic=0.43)]
    rubber = ambient("Rubber", CONCRETE, "#474849", 0.97, smoothness=0.16, strength=0.24, has_roughness=False)
    for index, z in enumerate((-19.0, -10.4, -1.8, 6.8, 15.4, 24.0, 32.6, 41.2)):
        parts.append(part(f"Recessed cast mooring bollard {index + 1}", "landmark", "MooringBollard_lod0.fbx",
                          lod1="MooringBollard_lod1.fbx", position=(-0.61, QUAY_LEVEL, z),
                          yaw=rng.uniform(-8, 8), scale=rng.uniform(0.95, 1.08), materials=iron))
        parts.append(part(f"Berth tire fender {index + 1}", "landmark", "TireFender_lod0.fbx",
                          lod1="TireFender_lod1.fbx", position=(0.019, rng.uniform(-0.16, 0), z + 0.7),
                          scale=rng.uniform(0.92, 1.07), materials=[rubber, *iron]))
    for i, (x, z) in enumerate(((-6.2, -12.8), (-6.15, -12.82), (-7.5, 1.2), (-7.62, 2.11), (-13.1, 20.5))):
        y = QUAY_LEVEL + (0.150 if i == 1 else -0.004)
        parts.append(shared_rocks(f"Loading pallet {i + 1}", "CNT/cnt_supply_pallet", "pallet_standard_intact",
                                  (x, y, z), 1, rng.uniform(-12, 15), "landmark"))
    trees = [(-rng.uniform(36, 56), rng.uniform(-18, 78), rng.uniform(0.80, 1.48)) for _ in range(28)]
    trees += [(rng.uniform(33, 69), rng.uniform(58, 87), rng.uniform(0.83, 1.62)) for _ in range(24)]
    bank_trees(parts, harbor_height, trees, rng)
    walk = [(-2.12, z) for z in range(-24, 43, 5)]
    views = [view("ground", (1.82, 3.33, -21.79), (-0.97, 1.55, 6.4), 48),
             view("overview", (23, 27, -26), (-1, 1.4, 10), 53)]
    layout(folder, "港の岸壁と係船設備", "https://www.notofukkousuishin.pa.hrr.mlit.go.jp/storage/"
           "002/202603/260331_notokouwan.pdf", walk, views, parts)
    texture = ("QuayFace_Color.png", "https://ambientcg.com/view?id=Concrete034", 5.0,
               "Original tide and formwork weathering over the existing CC0 Concrete034 colour.")
    source_manifests(folder, parts, (shoreline_source(), texture))


def main():
    builders = {"Wetland": build_wetland, "CliffTalus": build_talus,
                "FieldsAndBanks": build_fields, "HarborQuay": build_harbor}
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--section", choices=builders)
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    for name, build in builders.items():
        if options.section and options.section != name:
            continue
        folder = options.output / name
        folder.mkdir(parents=True, exist_ok=True)
        build(folder)


if __name__ == "__main__":
    main()
