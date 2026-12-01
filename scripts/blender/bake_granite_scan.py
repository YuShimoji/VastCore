"""Bake a light grey granite albedo onto a photogrammetry scan's own UV atlas.

    blender -b --factory-startup --python scripts/blender/bake_granite_scan.py -- <job.json>

Called by scripts/asset_kit_batch.py (step "granite"). The scan keeps its geometry, UVs, OpenGL normal map and ARM.
Only the albedo changes: a CC0 granite/lichen photo material is box-projected in metres around every scan object
(no UV seams, no stretching), multiplied by the scan's own local luminance detail so cracks, joints and cavities
line up with the scan normal map, and the scan's green moss is kept in part where it grew.
"""

import json
import sys
from pathlib import Path

import bpy


def log(*parts):
    print("KIT", *parts, flush=True)


def image(path, non_color=False):
    img = bpy.data.images.load(str(path), check_existing=True)
    if non_color:
        img.colorspace_settings.name = "Non-Color"
    return img


def granite_material(job):
    mat = bpy.data.materials.new("GraniteBake")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    new = nt.nodes.new
    link = nt.links.new

    coords = new("ShaderNodeTexCoord")
    mapping = new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (1 / job["tileM"],) * 3
    link(coords.outputs["Object"], mapping.inputs["Vector"])
    granite = new("ShaderNodeTexImage")
    granite.image = image(job["graniteColor"])
    granite.projection = "BOX"
    granite.projection_blend = 0.3
    link(mapping.outputs["Vector"], granite.inputs["Vector"])

    detail = new("ShaderNodeTexImage")
    detail.image = image(job["detail"], non_color=True)
    gain = new("ShaderNodeMath")
    gain.operation = "MULTIPLY"
    gain.inputs[1].default_value = 2.0 * job["gain"]
    link(detail.outputs["Color"], gain.inputs[0])
    shaded = new("ShaderNodeVectorMath")
    shaded.operation = "SCALE"
    link(granite.outputs["Color"], shaded.inputs[0])
    link(gain.outputs[0], shaded.inputs["Scale"])

    scan = new("ShaderNodeTexImage")
    scan.image = image(job["scanColor"])
    moss = new("ShaderNodeTexImage")
    moss.image = image(job["moss"], non_color=True)
    amount = new("ShaderNodeMath")
    amount.operation = "MULTIPLY"
    amount.inputs[1].default_value = job["mossAmount"]
    link(moss.outputs["Color"], amount.inputs[0])
    mix = new("ShaderNodeMix")
    mix.data_type = "RGBA"
    link(amount.outputs[0], mix.inputs["Factor"])
    link(shaded.outputs[0], mix.inputs["A"])
    link(scan.outputs["Color"], mix.inputs["B"])

    emit = new("ShaderNodeEmission")
    link(mix.outputs["Result"], emit.inputs["Color"])
    out = new("ShaderNodeOutputMaterial")
    link(emit.outputs[0], out.inputs["Surface"])

    target = new("ShaderNodeTexImage")
    res = job["res"]
    baked = bpy.data.images.new("GraniteAlbedo", width=res, height=res, alpha=False, float_buffer=False)
    target.image = baked
    nt.nodes.active = target
    return mat, baked


def main():
    job = json.loads(Path(sys.argv[sys.argv.index("--") + 1]).read_text(encoding="utf-8"))
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=job["gltf"])
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    mat, baked = granite_material(job)
    for obj in meshes:
        obj.data.materials.clear()
        obj.data.materials.append(mat)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 8
    bake = scene.render.bake
    bake.use_selected_to_active = False
    bake.margin = 24
    bake.margin_type = "EXTEND"
    bake.target = "IMAGE_TEXTURES"
    bake.use_clear = True
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    # Every rock of the set shares one atlas; baking them together fills each object's own islands.
    bpy.ops.object.bake(type="EMIT")
    baked.filepath_raw = job["out"]
    baked.file_format = "PNG"
    baked.save()
    log("granite albedo", Path(job["out"]).name, f"{len(meshes)} scan objects", f"tile {job['tileM']} m")


if __name__ == "__main__":
    main()
