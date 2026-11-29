"""Build DS-011 FBX models from Blender and the CC0 Poly Haven 1K glTF downloads.

blender -b --factory-startup --python scripts/build-ds011-props.py -- <source> <output>
Source layout: <source>/<asset id>/<asset id>_1k.gltf, with its original dependencies.
"""

import hashlib
import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Vector


POLY_HAVEN = (
    # source ID, model folder, variant, width/height/depth in metres, triangle targets
    ("barrel_03", "CNT/cnt_steel_drum", "ribbed_200L_upright", (0.6, 0.9, 0.6), (1600, 760)),
    ("painted_wooden_table", "SET/set_work_table_bench", "rough_plank_table", (1.6, 0.8, 0.8), (1000, 360)),
    ("Lantern_01", "SET/set_lantern_beacon", "iron_oil_lantern", (0.26, 0.48, 0.245), (1800, 900)),
    ("portable_generator", "MAC/mac_field_generator", "open_cage_diesel_gen", (1.4, 1.0, 0.8), (4000, 1900)),
    ("concrete_road_barrier_02", "STR/str_metal_barricade", "damaged_chipped_barrier", (2.0, 1.0, 0.6), (4000, 1850)),
)


def material(name):
    return bpy.data.materials.get(name) or bpy.data.materials.new(name)


def surface(name, vertices, faces, material_name, uvs=None, smooth=False):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    mesh.materials.append(material(material_name))
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    layer = mesh.uv_layers.new()
    for polygon in mesh.polygons:
        polygon.use_smooth = smooth
        normal = polygon.normal
        local_up = abs(normal.z) >= max(abs(normal.x), abs(normal.y))
        for index in polygon.loop_indices:
            vertex = mesh.loops[index].vertex_index
            x, y, z = vertices[vertex]
            layer.data[index].uv = uvs[vertex] if uvs is not None else (
                (x, y) if local_up else (y, z) if abs(normal.x) > abs(normal.y) else (x, z))
    return obj


def ring_faces(sides, count, cap_bottom, cap_top):
    faces = []
    if cap_bottom:
        faces.append(tuple(reversed(range(sides))))
    for ring in range(count - 1):
        for side in range(sides):
            i = ring * sides + side
            j = ring * sides + (side + 1) % sides
            faces.append((i, j, j + sides, i + sides))
    if cap_top:
        faces.append(tuple(range((count - 1) * sides, count * sides)))
    return faces


def survey_marker(lod):
    # A shallow, beveled concrete monument and a 92 mm bronze survey disk.
    # NOAA CO-OPS User's Guide to Vertical Control, figures 2.1 and 2.7.
    levels = ((-0.075, 0.379), (0.03, 0.4), (0.151, 0.382), (0.175, 0.349))
    corners = ((1, 0.87), (0.88, 1), (-0.89, 0.99), (-0.99, 0.87),
               (-1, -0.85), (-0.87, -0.99), (0.88, -1), (0.98, -0.88))
    block = []
    for level, (height, radius) in enumerate(levels):
        for index, (x, y) in enumerate(corners):
            chip = 1 - 0.025 * max(0, math.sin(index * 7.87 + level * 2.14))
            block.append((x * radius * chip, y * radius * chip, height))
    surface("Weathered cast footing", block, ring_faces(8, len(levels), True, True), "Survey_Concrete")

    sides = 40 if lod == 0 else 20
    disk = ((0.174, 0.0455), (0.179, 0.046), (0.182, 0.0445),
            (0.182, 0.0415), (0.1795, 0.04))
    vertices = [
        (radius * math.cos(math.tau * i / sides), radius * math.sin(math.tau * i / sides), z)
        for z, radius in disk for i in range(sides)
    ]
    surface("Cast bronze disk and raised rim", vertices, ring_faces(sides, len(disk), False, True), "Survey_Bronze")
    stamp_z = 0.1797
    strokes = [
        ((-0.014, -0.008), (0.014, -0.008)),
        ((0.014, -0.008), (0.0, 0.015)),
        ((0.0, 0.015), (-0.014, -0.008)),
        ((-0.003, 0.0), (0.003, 0.0)),
        ((0.0, -0.003), (0.0, 0.003)),
    ]
    if lod == 0:
        for i in range(12):
            angle = math.tau * i / 12
            x, y = math.cos(angle), math.sin(angle)
            strokes.append(((0.032 * x, 0.032 * y), (0.036 * x, 0.036 * y)))
    stamped = []
    for start, end in strokes:
        dx, dy = end[0] - start[0], end[1] - start[1]
        normal = Vector((-dy, dx)).normalized() * 0.00055
        stamped.extend((x + sign * normal.x, y + sign * normal.y, stamp_z)
                       for (x, y), sign in ((start, 1), (start, -1), (end, -1), (end, 1)))
    surface("Incised station triangle and register", stamped,
            [(i, i + 1, i + 2, i + 3) for i in range(0, len(stamped), 4)], "Survey_Bronze_Stamp")


def tube(name, path, radius, sides, material_name):
    path = list(map(Vector, path))
    points = []
    uv = []
    length = 0.0
    for i, center in enumerate(path):
        tangent = (path[min(i + 1, len(path) - 1)] - path[max(0, i - 1)]).normalized()
        reference = Vector((1, 0, 0)) if abs(tangent.x) < 0.9 else Vector((0, 1, 0))
        u = tangent.cross(reference).normalized()
        v = tangent.cross(u)
        if i:
            length += (center - path[i - 1]).length
        for j in range(sides):
            angle = math.tau * j / sides
            points.append(tuple(center + radius * (u * math.cos(angle) + v * math.sin(angle))))
            uv.append((length, j / sides))
    surface(name, points, ring_faces(sides, len(path), True, True), material_name, uv, smooth=True)


def expedition_tent(lod):
    cloth = "Mat_Fabric_BleachedCanvas"
    canvas_hem = "Mat_Fabric_Burlap"
    timber = "Mat_Wood_WeatheredCedar"
    rope = "Mat_Rope_Hemp"
    steps = 20 if lod == 0 else 10
    across = 14 if lod == 0 else 7

    def canopy(u, t):
        x = u * (1.35 + 0.025 * math.cos(t * math.tau)) + 0.018 * t
        y = 2.42 * t - 1.21
        sag = math.sin(math.pi * t) * (0.044 + 0.084 * math.sin(math.pi * abs(u)))
        wrinkles = 0.024 * abs(u) ** 3 * math.sin(t * math.tau * 3.5 + 1.4 * u)
        return x, y, 2.055 - 1.88 * abs(u) - sag + wrinkles

    for side in (-1, 1):
        vertices = [canopy(side * i / across, j / steps)
                    for j in range(steps + 1) for i in range(across + 1)]
        faces = []
        for j in range(steps):
            for i in range(across):
                k = j * (across + 1) + i
                face = (k, k + 1, k + across + 2, k + across + 1)
                faces.append(face if side > 0 else face[::-1])
        panel = surface("Tensioned roof canvas", vertices, faces, cloth,
                        [(y, z * 1.18) for x, y, z in vertices], smooth=True)
        panel.modifiers.new("Canvas thickness", "SOLIDIFY").thickness = 0.006
        for fraction in (0.0, 0.49, 1.0):
            seam = [(x, y, z + 0.005) for x, y, z in
                    (canopy(side * i / across, fraction) for i in range(across + 1))]
            tube("Bound seam", seam, 0.009, 5 if lod == 0 else 3, canvas_hem)
        tube("Stitched eave", [canopy(side, j / steps) for j in range(steps + 1)],
             0.017, 6 if lod == 0 else 4, canvas_hem)

    # Rear canvas closes the shelter. The front has a tied roll and stays walk-in open.
    back = [canopy(i / across, 0) for i in range(-across, across + 1)]
    back.extend([(x, y + 0.025, 0.055) for x, y, _ in back])
    rear = surface("Rear canvas", back,
                   [(i, i + 1, i + 2 * across + 2, i + 2 * across + 1) for i in range(2 * across)],
                   cloth, [(x, z) for x, y, z in back], smooth=True)
    rear.modifiers.new("Canvas thickness", "SOLIDIFY").thickness = 0.005

    tube("Ridge pole", [(0, -1.27, 1.995), (0.02, 1.27, 1.984)], 0.043, 9, timber)
    for y in (-1.13, 1.13):
        for side in (-1, 1):
            tube("A-frame pole", [(1.33 * side, y, 0.006), (0.008, y, 2.074)], 0.033, 8, timber)
            tube("Guy line", [(side * 1.16, y, 0.408), (side * 1.41, y, 0.179),
                              (side * 1.58, y * 1.13, 0.072)], 0.007, 5, rope)
            tube("Angled wooden peg", [(side * 1.58, y * 1.13, -0.045),
                                       (side * 1.55, y * 1.13, 0.096)], 0.016, 6, timber)
    roll = [(-0.38, 1.225, 1.485), (0.02, 1.215, 1.475), (0.40, 1.222, 1.478)]
    tube("Rolled front flap", roll, 0.054, 12 if lod == 0 else 7, cloth)
    for x in (-0.23, 0.23):
        tie = [(x, 1.218 + 0.057 * math.cos(j * math.tau / 10), 1.478 + 0.057 * math.sin(j * math.tau / 10))
               for j in range(11)]
        tube("Flap tie", tie, 0.006, 5, rope)
        _, _, edge = canopy(x / 1.35, 1)
        tube("Flap suspension strap", [(x, 1.208, edge - 0.016), (x, 1.22, 1.525)],
             0.007, 5, canvas_hem)


def triangle_count(obj):
    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = evaluated.to_mesh()
    mesh.calc_loop_triangles()
    count = len(mesh.loop_triangles)
    evaluated.to_mesh_clear()
    return count


def imported_model(path, asset, dimensions, budget, tipped=False):
    bpy.ops.import_scene.gltf(filepath=str(path))
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    # The separate gauge lens preserves its geometry and shows the printed dial under it.
    if asset == "portable_generator":
        lenses = [obj for obj in meshes if all(mat and mat.name.endswith("_glass") for mat in obj.data.materials)]
        for obj in lenses:
            meshes.remove(obj)
            bpy.data.objects.remove(obj, do_unlink=True)
    if not meshes:
        raise ValueError(f"No meshes in {path}")
    transforms = {obj: obj.matrix_world.copy() for obj in meshes}
    if tipped:
        roll = Matrix.Rotation(math.pi / 2, 4, "Y")
        transforms = {obj: roll @ matrix for obj, matrix in transforms.items()}
    points = [transforms[obj] @ v.co for obj in meshes for v in obj.data.vertices]
    lower = Vector(tuple(min(v[i] for v in points) for i in range(3)))
    upper = Vector(tuple(max(v[i] for v in points) for i in range(3)))
    target = Vector((dimensions[2], dimensions[1], dimensions[0]) if tipped else (dimensions[0], dimensions[2], dimensions[1]))
    size = upper - lower
    scale = Matrix.Diagonal((*[target[i] / size[i] for i in range(3)], 1.0))
    base = Vector(((lower.x + upper.x) * 0.5, (lower.y + upper.y) * 0.5, lower.z))
    for obj in meshes:
        glass = asset == "Lantern_01" and all(mat and mat.name.endswith("_glass") for mat in obj.data.materials)
        obj.parent = None
        obj.data = obj.data.copy()
        obj.data.transform(scale @ Matrix.Translation(-base) @ transforms[obj])
        obj.matrix_world = Matrix.Identity(4)
        obj.data.materials.clear()
        obj.data.materials.append(material("DS011_Lantern_Glass" if glass else "DS011_Baked_" + asset.lower()))
        for face in obj.data.polygons:
            face.material_index = 0
    count = sum(triangle_count(obj) for obj in meshes)
    if count > budget:
        retained = sum(triangle_count(obj) for obj in meshes if triangle_count(obj) < 120)
        ratio = (budget - retained) / (count - retained)
        for obj in meshes:
            if triangle_count(obj) < 120:
                continue
            simplify = obj.modifiers.new("Prop triangle budget", "DECIMATE")
            simplify.ratio = ratio
            simplify.use_collapse_triangulate = True


def export(output, relative, source, rows):
    path = output / relative
    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=str(path), object_types={"MESH"}, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True,
        axis_forward="-Z", axis_up="Y", mesh_smooth_type="OFF", use_mesh_modifiers=True,
        add_leaf_bones=False, bake_anim=False, path_mode="STRIP", embed_textures=False,
    )
    count = sum(triangle_count(obj) for obj in bpy.context.scene.objects if obj.type == "MESH")
    rows.append({"fbx": relative, "fbxSha256": hashlib.sha256(path.read_bytes()).hexdigest(),
                 "triangles": count, "source": source})


def main():
    assets, output = map(Path, sys.argv[sys.argv.index("--") + 1:])
    report = []
    authored = (
        ("EXP/exp_survey_marker", "ground_benchmark_plate", survey_marker,
         "VastCore original, reference: https://www.co-ops.nos.noaa.gov/publications/Users_Guide_to_Vertical_Control_and_Geodetic_Leveling_for_CO-OPS_Observing_Systems-May_2018.pdf"),
        ("SET/set_expedition_tent", "canvas_aframe_open", expedition_tent, "VastCore original"),
    )
    for folder, name, build, source in authored:
        for lod in range(2):
            bpy.ops.wm.read_factory_settings(use_empty=True)
            build(lod)
            export(output, f"{folder}/{name}_lod{lod}.fbx", source, report)
    for asset, folder, name, dimensions, budgets in POLY_HAVEN:
        for lod, budget in enumerate(budgets):
            bpy.ops.wm.read_factory_settings(use_empty=True)
            path = assets / asset / f"{asset}_1k.gltf"
            imported_model(path, asset, dimensions, budget)
            export(output, f"{folder}/{name}_lod{lod}.fbx", f"https://polyhaven.com/a/{asset}", report)
            if asset == "barrel_03":
                bpy.ops.wm.read_factory_settings(use_empty=True)
                imported_model(path, asset, (0.9, 0.6, 0.6), budget, tipped=True)
                export(output, f"{folder}/tipped_drum_lod{lod}.fbx", f"https://polyhaven.com/a/{asset}", report)
    (output / "_build_report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
