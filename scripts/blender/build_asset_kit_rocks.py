"""Normalize one CC0 photogrammetry rock scan into DS-011 LOD0/LOD1 FBX with a baked normal map.

    blender -b --factory-startup --python scripts/blender/build_asset_kit_rocks.py -- <job.json>

Called by scripts/asset_kit_batch.py (step "rocks"). The job names the glTF, the output folders and the targets.
Rules (DS-011 3.1 / 3.3): the scan keeps its real size (isotropic scale 1.0, never stretched), the pivot sits at the
XY centre and `pivot` x height above the lowest point, LOD0 is decimated to the triangle target and LOD1 to a share of
LOD0. Fine relief lost by decimation is baked from the full scan (with its own normal map) onto LOD0 in Cycles, so the
low mesh keeps the scan's surface. Textures are written to <work>/ and finished by the batch script.
"""

import json
import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree


def log(*parts):
    print("KIT", *parts, flush=True)


def triangles(obj):
    mesh = obj.data
    mesh.calc_loop_triangles()
    return len(mesh.loop_triangles)


def import_scan(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(path))
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise ValueError(f"no mesh in {path}")
    for obj in meshes:
        world = obj.matrix_world.copy()
        obj.parent = None
        obj.matrix_world = world
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1:
        bpy.ops.object.join()
    high = bpy.context.view_layer.objects.active
    high.name = "Scan_High"
    for empty in [o for o in bpy.context.scene.objects if o.type != "MESH"]:
        bpy.data.objects.remove(empty, do_unlink=True)
    # glTF splits vertices at every UV/normal seam; collapse decimation cannot shrink such open fans. UVs live on
    # loops in Blender, so welding coincident positions keeps the layout and lets the budget be reached.
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.remove_doubles(threshold=0.00005)
    bpy.ops.object.mode_set(mode="OBJECT")
    return high


def normalize_pivot(high, pivot_share):
    points = [v.co for v in high.data.vertices]
    lower = Vector(tuple(min(p[i] for p in points) for i in range(3)))
    upper = Vector(tuple(max(p[i] for p in points) for i in range(3)))
    size = upper - lower
    if max(size) < 0.05 or max(size) > 200:
        raise ValueError(f"scan size {tuple(round(s, 3) for s in size)} m is not a real-world rock; refusing to rescale")
    base = Vector(((lower.x + upper.x) * 0.5, (lower.y + upper.y) * 0.5, lower.z + size.z * pivot_share))
    # Translation only: the scan's metric size is kept (isotropic scale 1.0).
    high.data.transform(Matrix.Translation(-base))
    high.data.update()
    return size


def decimated_copy(source, name, target_tris):
    obj = source.copy()
    obj.data = source.data.copy()
    obj.name = name
    bpy.context.collection.objects.link(obj)
    count = triangles(obj)
    if count > target_tris:
        mod = obj.modifiers.new("LOD triangle budget", "DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = target_tris / count
        mod.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.ops.object.modifier_apply(modifier=mod.name)
    mesh = obj.data
    if mesh.has_custom_normals:
        bpy.context.view_layer.objects.active = obj
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    for poly in mesh.polygons:
        poly.use_smooth = True
    mesh.update()
    return obj


def cage_distance(high, low):
    """99th-percentile gap between the scan and the decimated mesh: how far the bake rays must reach."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    tree = BVHTree.FromObject(low, depsgraph)
    verts = high.data.vertices
    step = max(1, len(verts) // 20000)
    gaps = []
    for i in range(0, len(verts), step):
        hit = tree.find_nearest(verts[i].co)
        if hit[0] is not None:
            gaps.append(hit[3])
    gaps.sort()
    return gaps[int(len(gaps) * 0.99)] if gaps else 0.01


def bake_normal(high, low, material_name, res, out_png, ao_png=None):
    scene = bpy.context.scene
    try:
        scene.render.engine = "CYCLES"
    except TypeError as error:
        raise RuntimeError(f"Cycles is required for the bake: {error}")
    scene.cycles.samples = 4
    scene.cycles.device = "CPU"
    image = bpy.data.images.new("BakedNormal", width=res, height=res, alpha=False, float_buffer=False)
    image.colorspace_settings.name = "Non-Color"
    image.generated_color = (0.5, 0.5, 1.0, 1.0)

    mat = bpy.data.materials.new(material_name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    target = nodes.new("ShaderNodeTexImage")
    target.image = image
    nodes.active = target
    low.data.materials.clear()
    low.data.materials.append(mat)

    gap = cage_distance(high, low)
    bake_to(high, low, "NORMAL", gap, image, out_png)
    if ao_png is not None:
        # The scan ships no AO map: bake it from the full scan onto the same LOD0 layout. The low mesh overlaps
        # the scan, so it must not block the occlusion rays.
        scene.cycles.samples = 64
        ao = bpy.data.images.new("BakedAO", width=res, height=res, alpha=False, float_buffer=False)
        ao.colorspace_settings.name = "Non-Color"
        target.image = ao
        for flag in ("visible_diffuse", "visible_glossy", "visible_shadow", "visible_transmission"):
            setattr(low, flag, False)
        bake_to(high, low, "AO", gap, ao, ao_png)
        target.image = image
    return mat


def bake_to(high, low, bake_type, gap, image, out_png):
    scene = bpy.context.scene
    bake = scene.render.bake
    bake.use_selected_to_active = True
    bake.use_cage = False
    bake.cage_extrusion = gap * 1.25 + 0.002
    bake.max_ray_distance = gap * 2.5 + 0.01
    bake.normal_space = "TANGENT"
    bake.normal_r, bake.normal_g, bake.normal_b = "POS_X", "POS_Y", "POS_Z"
    bake.margin = 16
    bake.margin_type = "EXTEND"
    bake.target = "IMAGE_TEXTURES"

    for obj in scene.objects:
        obj.hide_render = obj not in (high, low)
        obj.select_set(False)
    high.select_set(True)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    bpy.ops.object.bake(type=bake_type)
    image.filepath_raw = str(out_png)
    image.file_format = "PNG"
    image.save()
    log("baked", bake_type, out_png.name, f"cage={bake.cage_extrusion:.3f} m", f"rays={bake.max_ray_distance:.3f} m")
    return True


def export_fbx(obj, path, *, export_tangents=True):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=str(path), use_selection=True, object_types={"MESH"}, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True, axis_forward="-Z", axis_up="Y",
        mesh_smooth_type="FACE", use_mesh_modifiers=True, use_tspace=export_tangents, add_leaf_bones=False, bake_anim=False,
        path_mode="STRIP", embed_textures=False,
    )


def main():
    job = json.loads(Path(sys.argv[sys.argv.index("--") + 1]).read_text(encoding="utf-8"))
    work = Path(job["work"])
    work.mkdir(parents=True, exist_ok=True)
    res = {"1k": 1024, "2k": 2048, "4k": 4096}[job["res"]]

    high = import_scan(job["gltf"])
    source_tris = triangles(high)
    size = normalize_pivot(high, job["pivot"])
    log(job["id"], f"scan {source_tris:,} tris", "size m", tuple(round(s, 3) for s in size))

    low0 = decimated_copy(high, "LOD0", job["lod0"])
    material_name = "DS011_Baked_" + job["id"]
    mat = bake_normal(high, low0, material_name, res, work / "nor_gl.png",
                      work / "ao.png" if job.get("bakeAO") else None)
    low1 = decimated_copy(low0, "LOD1", max(300, int(triangles(low0) * job["lod1"])))
    low1.data.materials.clear()
    low1.data.materials.append(mat)
    bpy.data.objects.remove(high, do_unlink=True)

    model_dir = Path(job["modelDir"])
    lods = []
    for index, obj in enumerate((low0, low1)):
        obj.name = f"{job['catalog']}__{job['variant']}_lod{index}"
        name = obj.name + ".fbx"
        export_fbx(obj, model_dir / name)
        lods.append({"file": name, "triangles": triangles(obj)})
        log("exported", name, f"{lods[-1]['triangles']:,} tris")

    report = {"id": job["id"], "sourceTriangles": source_tris, "sizeM": [round(s, 3) for s in size],
              "isotropicScale": 1.0, "pivotShare": job["pivot"], "lods": lods,
              "material": material_name, "normalPng": str(work / "nor_gl.png")}
    (work / "build-report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
