"""Build the DS-011 ruins, worksite and utility FBXs in Blender.

Blender -b --factory-startup --python scripts/build-ds011-field-props.py -- <sources> <output>
Grab3D downloads use <sources>/<listing-id>/model.glb. The Poly Haven pole kit
uses its original 1K glTF download layout. Source UVs survive Unity FBX import.
"""

import hashlib
import json
import math
import random
import runpy
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Matrix, Vector


shared = runpy.run_path(str(Path(__file__).with_name("build-ds011-props.py")))
surface = shared["surface"]
ring_faces = shared["ring_faces"]
tube = shared["tube"]
material = shared["material"]
export = shared["export"]
triangles = shared["triangle_count"]


def dressed_block(name, center, size, stone, rng, bevel):
    """Closed, off-square stone with individually worn edges and an inset bottom."""
    corners = [(1, .80), (.80, 1), (-.80, 1), (-1, .80),
               (-1, -.80), (-.80, -1), (.80, -1), (1, -.80)]
    width, depth, height = size
    x, y, z = center
    vertices = []
    for at, inset in ((0, bevel), (.2, 0), (.78, 0), (1, bevel)):
        for a, b in corners:
            wear = rng.uniform(0, min(bevel, .04))
            vertices.append((x + a * (width / 2 - inset - wear),
                             y + b * (depth / 2 - inset - wear),
                             z + at * height + rng.uniform(-.25, .25) * bevel))
    return surface(name, vertices, ring_faces(8, 4, True, True), stone)


def broken_concrete(lod):
    rng = random.Random(7301)
    casts = [
        ((-.21, .11, -.11), (1.65, 1.19, .31)),
        ((-.47, .09, .15), (.92, .70, .26)),
        ((.35, -.22, .06), (.92, .68, .26)),
        ((.34, .23, .23), (.99, .56, .31)),
        ((-.66, .38, .33), (.69, .57, .31)),
        ((-.75, -.53, -.035), (.49, .52, .20)),
    ]
    for i, (point, size) in enumerate(casts):
        dressed_block("Broken concrete slab", point, size,
                      ("Survey_Concrete", "Concrete_Fracture", "Survey_Concrete")[i % 3], rng, .075)
    chips = []
    for i in range(21):
        t = rng.random() * math.tau
        radius = rng.uniform(.63, 1.27)
        width = rng.uniform(.10, .24)
        chips.append(dressed_block("Aggregate chip", (radius * math.cos(t), .83 * radius * math.sin(t), -.035),
                                   (width, width * .73, width * .57), "Concrete_Fracture", rng, .023))
    if lod != 0:
        chip_bounds = [bounds([c]) for c in chips]
        keep = set(range(min(8, len(chips))))
        for axis in range(3):
            keep.add(min(range(len(chips)), key=lambda idx: chip_bounds[idx][0][axis]))
            keep.add(max(range(len(chips)), key=lambda idx: chip_bounds[idx][1][axis]))
        for idx, obj in enumerate(chips):
            if idx not in keep:
                bpy.data.objects.remove(obj, do_unlink=True)
    for i in range(3):
        x = -.78 + i * .28
        path = [(x, -.21, .37), (x + .04, -.32, .41), (x + .09, -.53, .35),
                (x + .17, -.77, .19 + i * .043)]
        tube("Bent exposed reinforcing bar", path, .016, 8 if lod == 0 else 5, "Steel_Rusted")
        if lod == 0:
            for j in range(1, 7):
                t = j / 7
                position = Vector(path[2]).lerp(Vector(path[3]), t)
                tube("Rebar rib", [position, position + (Vector(path[3]) - Vector(path[2])) * .035],
                     .019, 6, "Steel_Rusted")


def scrap_metal(lod):
    for index, (offset, angle, width, length) in enumerate((
        ((-.13, .07, .10), .21, 1.43, .86), ((.41, .02, .18), -.41, 1.25, .73),
        ((-.46, -.37, .21), .54, .81, .79),
    )):
        across = 44 if lod == 0 else 22
        along = 8 if lod == 0 else 4
        vertices, uv = [], []
        for u_index in range(across + 1):
            u = u_index / across
            for v_index in range(along + 1):
                v = v_index / along
                x, y = (u - .5) * width, (v - .5) * length + .031 * math.sin(u * 18)
                z = (.028 * math.cos(u * math.tau * 11) + .16 * (u - .28) ** 2
                     + .13 * math.sin(math.pi * v) * u + .15 * max(0, v - .67))
                vertices.append((offset[0] + x * math.cos(angle) - y * math.sin(angle),
                                 offset[1] + x * math.sin(angle) + y * math.cos(angle), offset[2] + z))
                uv.append((x + .09 * index, y))
        faces = [(i * (along + 1) + j, (i + 1) * (along + 1) + j,
                  (i + 1) * (along + 1) + j + 1, i * (along + 1) + j + 1)
                 for i in range(across) for j in range(along)]
        sheet = surface("Bent corrugated sheet", vertices, faces, ("Steel_Zinc", "Steel_Rusted", "Steel_Zinc")[index],
                        uv, smooth=True)
        sheet.modifiers.new("Folded sheet thickness", "SOLIDIFY").thickness = .008
    tube("Bent conduit", [(-.88, -.25, .08), (-.68, .07, .19), (-.35, .26, .32),
                         (.05, .51, .29), (.39, .69, .11)], .030, 8, "Steel_Rusted")
    tube("Discarded pipe", [(-.42, -.64, .04), (-.12, -.57, .07), (.54, -.45, .05)], .048, 9, "Steel_Rusted")


def stairs(lod):
    rng = random.Random(221)
    for i in range(5):
        depth = .395
        z = -.14 + i * .196
        for column in (-1, 1):
            dressed_block("Dressed stair tread", (column * .495, -.80 + i * depth, -.15),
                          (.988, depth + .016, z + .341), "Sandstone_PBR_Warm" if (i + column) % 2 else
                          "Sandstone_PBR_Pale", rng, .033)
        if lod == 0:
            for side in (-1, 1):
                dressed_block("Chipped edge", (side * rng.uniform(.84, 1.06), -.87 + i * depth, z + .142),
                              (.13, .18, .054), "Sandstone_PBR_Deep", rng, .017)


def altar(lod):
    rng = random.Random(2190)
    for i, (z, width, depth, height) in enumerate((
        (-.14, 2.78, 2.76, .31), (.16, 2.33, 2.21, .26), (.41, 1.73, 1.61, .23),
        (.63, 1.17, 1.09, .54), (1.15, 1.56, 1.40, .19),
    )):
        dressed_block("Altar masonry course", (0, 0, z), (width, depth, height),
                      "Sandstone_PBR_Warm" if i % 2 else "Sandstone_PBR_Pale", rng, .047)
    sides = 36 if lod == 0 else 18
    rings = [(1.322, .54), (1.392, .52), (1.429, .48), (1.422, .42), (1.342, .34)]
    vertices = [(radius * math.cos(math.tau * j / sides), radius * math.sin(math.tau * j / sides), height)
                for height, radius in rings for j in range(sides)]
    surface("Cut circular offering recess", vertices, ring_faces(sides, len(rings), True, True), "Sandstone_PBR_Warm")
    for i in range(12 if lod == 0 else 6):
        theta = math.tau * i / (12 if lod == 0 else 6)
        x, y = .548 * math.cos(theta), .548 * math.sin(theta)
        dressed_block("Worn radial mark", (x, y, 1.331), (.038, .039, .021),
                      "Sandstone_PBR_Deep", rng, .008)


def stele(lod):
    rng = random.Random(805)
    dressed_block("Footing", (0, .02, -.11), (.90, .45, .28), "Sandstone_PBR_Deep", rng, .039)
    dressed_block("Eroded carved stone", (0, .015, .135), (.76, .312, 2.254),
                  "Sandstone_PBR_Warm", rng, .072)
    dressed_block("Relief face", (0, -.127, .36), (.61, .095, 1.69), "Sandstone_PBR_Pale", rng, .036)
    depth = -.177
    sides = 38 if lod == 0 else 18
    for radius, thickness in ((.219, .022), (.177, .012)):
        circle = [(radius * math.cos(math.tau * i / sides), depth, 1.51 + radius * math.sin(math.tau * i / sides))
                  for i in range(sides + 1)]
        tube("Carved ring", circle, thickness, 6 if lod == 0 else 4, "Sandstone_PBR_Warm")
    for i in range(6 if lod == 0 else 3):
        theta = math.tau * i / (6 if lod == 0 else 3)
        path = [(r * math.cos(theta), depth, 1.51 + r * math.sin(theta)) for r in (.042, .133)]
        tube("Radial carved stroke", path, .012, 5, "Sandstone_PBR_Warm")
    for row in range(4):
        z = .71 + .123 * row
        offset = rng.uniform(-.031, .03)
        tube("Carved zigzag band", [(offset + j * .08, depth, z + (.03 if j % 2 else 0))
                                   for j in range(-3, 4)], .013, 5 if lod == 0 else 3, "Sandstone_PBR_Warm")


def bounds(meshes):
    coords = [obj.matrix_world @ vertex.co for obj in meshes for vertex in obj.data.vertices]
    return (Vector(tuple(min(vertex[i] for vertex in coords) for i in range(3))),
            Vector(tuple(max(vertex[i] for vertex in coords) for i in range(3))))


def crop_scaffold(meshes):
    lo, hi = bounds(meshes)
    axis = 0 if hi.x - lo.x > hi.y - lo.y else 1
    for obj in meshes:
        me = bmesh.new()
        me.from_mesh(obj.data)
        me.transform(obj.matrix_world)
        for coordinate, limit in ((axis, .516 * hi[axis] + .484 * lo[axis]), (2, .575 * hi.z + .425 * lo.z)):
            plane = Vector((0, 0, 0))
            normal = Vector((0, 0, 0))
            plane[coordinate], normal[coordinate] = limit, 1
            bmesh.ops.bisect_plane(me, geom=list(me.verts) + list(me.edges) + list(me.faces),
                                  dist=.0001, plane_co=plane, plane_no=normal, clear_outer=True)
        me.transform(obj.matrix_world.inverted())
        me.to_mesh(obj.data)
        me.free()


def imported(path, key, dimensions, budget):
    bpy.ops.import_scene.gltf(filepath=str(path))
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH" and len(obj.data.vertices)]
    for obj in list(meshes):
        if (key == "wooden_power_pole" and not obj.name.startswith("preset_02_")) or (
            key == "antenna_relay" and "lights_glow" in obj.name
        ):
            meshes.remove(obj)
            bpy.data.objects.remove(obj, do_unlink=True)
    if not meshes:
        raise ValueError(f"No source meshes for {key}")
    if key == "scaffold_frame":
        crop_scaffold(meshes)
    if key in ("pipe_valve", "ore_cart_rail"):
        rotate = Matrix.Rotation(-math.pi / 2, 4, "Z")
        for obj in meshes:
            obj.matrix_world = rotate @ obj.matrix_world
    lo, hi = bounds(meshes)
    size = hi - lo
    origin = Vector(((lo.x + hi.x) * .5, (lo.y + hi.y) * .5, lo.z))
    if key == "wooden_power_pole":
        scale = [dimensions[2] / size.z] * 3  # Preserve the crossarm outside the shaft footprint.
    elif key in ("pipe_valve", "ore_cart_rail"):
        scale = [dimensions[0] / size.x] * 3  # Keep flanges, the handwheel and wheels circular.
    else:
        scale = [axis / extent for axis, extent in zip(dimensions, size)]
    fit = Matrix.Diagonal((*scale, 1)) @ Matrix.Translation(-origin)
    for obj in meshes:
        transform = obj.matrix_world.copy()
        cells = key == "solar_array" and "cells" in obj.name
        surface_key = "pipe_valve_handle" if key == "pipe_valve" and "handle" in obj.name else key
        obj.parent = None
        obj.matrix_world = Matrix.Identity(4)
        obj.data = obj.data.copy()
        obj.data.transform(fit @ transform)
        if cells:
            # Give the glazing clearance on the backing through both LODs.
            obj.data.transform(Matrix.Translation((0.0, 0.0, .016)))
        obj.data.materials.clear()
        obj.data.materials.append(material("Solar_Cell" if cells else "DS011_Baked_" + surface_key))
        for polygon in obj.data.polygons:
            polygon.material_index = 0
    count = sum(triangles(obj) for obj in meshes)
    if count > budget:
        for obj in meshes:
            decimate = obj.modifiers.new("DS-011 triangle budget", "DECIMATE")
            decimate.ratio = budget / count
            decimate.use_collapse_triangulate = True
    join_material_parts(meshes)


def join_material_parts(meshes):
    # A prop has one renderer for each material at each LOD.
    parts = {}
    for obj in meshes:
        parts.setdefault(obj.data.materials[0].name, []).append(obj)
    for group in parts.values():
        if len(group) == 1:
            continue
        bpy.ops.object.select_all(action="DESELECT")
        for obj in group:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = group[0]
        bpy.ops.object.convert(target="MESH")
        bpy.ops.object.join()


ORIGINALS = (
    ("RUB/rub_concrete_debris/slab_with_rebar", broken_concrete),
    ("RUB/rub_scrap_metal_pile/corrugated_sheet_bent", scrap_metal),
    ("STR/str_stone_stair_slab/stair_chipped_settled", stairs),
    ("EXP/exp_stone_altar_pedestal/stepped_plinth_altar", altar),
    ("EXP/exp_carved_relief_stele/tall_stele_intact", stele),
)
# Dimensions here are Blender X, Y (depth), Z (up), in metres.
IMPORTS = (
    ("shipping-container-proz", "shipping_container", "CNT/cnt_metal_cargo_container/iso_20ft_closed",
     (6.0, 2.4, 2.6), (4400, 1700), "city/shipping-container-proz"),
    ("scaffolding", "scaffold_frame", "STR/str_scaffold_frame/frame_bay_2m",
     (2.0, 1.2, 2.5), (4100, 1850), "buildings/scaffolding"),
    ("modular_electricity_poles", "wooden_power_pole", "STR/str_utility_pole/wooden_power_pole",
     (.5, .5, 7.0), (4200, 1750), ""),
    ("pipe-valve", "pipe_valve", "MAC/mac_pipe_module/valve_wheel_unit",
     (2.0, .60, .60), (3600, 1350), "props/pipe-valve"),
    ("antenna-array", "antenna_relay", "MAC/mac_antenna_relay/lattice_mast_4m",
     (1.2, 1.2, 4.5), (4200, 1800), "sci-fi/antenna-array"),
    ("mine-cart", "ore_cart_rail", "MAC/mac_ore_cart_rail/ore_cart_filled",
     (2.0, 1.2, 1.1), (4400, 1900), "vehicles/mine-cart"),
    ("solar-panel", "solar_array", "MAC/mac_solar_array/single_frame_tilt",
     (2.4, 1.5, 1.6), (4200, 1700), "electronics/solar-panel"),
)


def main():
    sources, output = map(Path, sys.argv[sys.argv.index("--") + 1:])
    rows = []
    for relative, recipe in ORIGINALS:
        for lod in (0, 1):
            bpy.ops.wm.read_factory_settings(use_empty=True)
            recipe(lod)
            join_material_parts([obj for obj in bpy.context.scene.objects if obj.type == "MESH"])
            export(output, f"{relative}_lod{lod}.fbx", "VastCore original", rows)
    for asset, key, relative, size, limits, listing in IMPORTS:
        filename = "model.glb" if listing else f"{asset}_1k.gltf"
        path = sources / asset / filename
        source = f"https://grab3d.com/models/{listing}/" if listing else f"https://polyhaven.com/a/{asset}"
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        for lod, budget in enumerate(limits):
            bpy.ops.wm.read_factory_settings(use_empty=True)
            imported(path, key, size, budget)
            export(output, f"{relative}_lod{lod}.fbx", source, rows)
            rows[-1].update(license="CC0-1.0", sourceSha256=digest)
    (output / "_build_report.json").write_text(json.dumps(rows, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
