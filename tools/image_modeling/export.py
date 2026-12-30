"""Blender side: LOD arrays from fuse.py -> FBX, and renders through the solved plate cameras.

    blender -b --factory-startup -P export.py -- --asset <dir> [--plates hero,rear] [--views views.json] [--no-fbx] [--out <render dir>]

FBX axes and scale follow scripts/blender/build_asset_kit_rocks.py. Renders go to <dir>/render/.
views.json: [{"name": "...", "eye": [x,y,z], "target": [x,y,z], "lens": 35, "lod": 0, "sun": true, "size": [1248, 832], "clay": false}]
A view may also carry (VIM-002, lighting study) "camera": a solved plate camera, "light": {"sky": [r,g,b], "skyStrength": s, "sun": energy, "sunRot": [elevDeg, azimuthDeg], "sunAngle": rad,
"exposure": ev, "transform": "Standard"|"AgX"|"Filmic", "ao": 0..1, "zenith": [r,g,b]} and "mat": "skin"|"clay"|"albedo"|"flat"|"noao" ("albedo" = colour map only, "flat" = colour map + roughness, no AO, no normal; "nonormal" = AO kept).
"""
import json
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
opt = {argv[i][2:]: (argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith("--") else True) for i in range(len(argv)) if argv[i].startswith("--")}
root = Path(opt["asset"]).resolve()
recipe = json.loads((root / "recipe.json").read_text("utf-8"))
ident = recipe["id"]
model = root / "model"
data = np.load(model / f"{ident}.npz")

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


def material(textured=True, ao_amount=0.6, normal=True, albedo_only=False):
    m = bpy.data.materials.new(ident if textured else "clay")
    if m.node_tree is None:
        m.use_nodes = True
    nodes, links = m.node_tree.nodes, m.node_tree.links
    shader = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
    if not textured:
        shader.inputs["Base Color"].default_value = (0.42, 0.42, 0.42, 1); shader.inputs["Roughness"].default_value = 0.85
        return m
    def tex(kind, colour):
        n = nodes.new("ShaderNodeTexImage"); n.image = bpy.data.images.load(str(model / f"{ident}_{kind}.png"))
        n.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
        return n
    base, normal_tex, mask = tex("BaseColor", True), tex("Normal", False), tex("Mask", False)
    if albedo_only:
        links.new(base.outputs["Color"], shader.inputs["Base Color"]); shader.inputs["Roughness"].default_value = 0.9
        return m
    sep = nodes.new("ShaderNodeSeparateColor"); links.new(mask.outputs["Color"], sep.inputs["Color"])
    ao = nodes.new("ShaderNodeMix"); ao.data_type = "RGBA"; ao.blend_type = "MULTIPLY"; ao.inputs["Factor"].default_value = ao_amount
    grey = nodes.new("ShaderNodeCombineColor")
    for c in ("Red", "Green", "Blue"):
        links.new(sep.outputs["Green"], grey.inputs[c])
    colour_in = [s for s in ao.inputs if s.type == "RGBA"]
    links.new(base.outputs["Color"], colour_in[0]); links.new(grey.outputs["Color"], colour_in[1])
    links.new(next(s for s in ao.outputs if s.type == "RGBA"), shader.inputs["Base Color"])
    inv = nodes.new("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1
    links.new(mask.outputs["Alpha"], inv.inputs[1]); links.new(inv.outputs[0], shader.inputs["Roughness"])
    if normal:
        bump = nodes.new("ShaderNodeNormalMap"); links.new(normal_tex.outputs["Color"], bump.inputs["Color"]); links.new(bump.outputs["Normal"], shader.inputs["Normal"])
    return m


skin, clay = material(), material(False)
variants = {"skin": skin, "clay": clay, "albedo": material(albedo_only=True), "noao": material(ao_amount=0.0), "nonormal": material(normal=False), "flat": material(ao_amount=0.0, normal=False)}
objects = []
for level in range(int(data["levels"])):
    v, n, uv, f = (data[f"{k}{level}"] for k in ("verts", "normals", "uv", "faces"))
    mesh = bpy.data.meshes.new(f"{ident}_LOD{level}")
    mesh.from_pydata(v.tolist(), [], f.tolist())
    layer = mesh.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", uv[f.ravel()].ravel())
    mesh.polygons.foreach_set("use_smooth", np.ones(len(f), bool))
    mesh.materials.append(skin)
    mesh.update()
    mesh.normals_split_custom_set_from_vertices(n.tolist())
    obj = bpy.data.objects.new(mesh.name, mesh)
    scene.collection.objects.link(obj)
    objects.append(obj)

if "no-fbx" not in opt:
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    bpy.ops.export_scene.fbx(filepath=str(model / f"{ident}.fbx"), use_selection=True, object_types={"MESH"}, apply_unit_scale=True,
                             apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True, axis_forward="-Z", axis_up="Y",
                             mesh_smooth_type="FACE", use_mesh_modifiers=True, use_tspace=False, add_leaf_bones=False, bake_anim=False,
                             path_mode="STRIP", embed_textures=False)

views = []
if "plates" in opt:
    book = json.loads((root / "solution.json").read_text("utf-8"))
    solution = {**book["plates"], **{n: c for n, c in book.get("holdout", {}).items() if c}}
    names = list(solution) if opt["plates"] is True else opt["plates"].split(",")
    views += [{"name": f"plate_{n}", "camera": solution[n], "size": solution[n]["size"], "alpha": True} for n in names if n in solution]
if "views" in opt:
    views += json.loads(Path(opt["views"]).read_text("utf-8"))
if views:
    out = Path(opt["out"]).resolve() if "out" in opt else root / "render"
    out.mkdir(parents=True, exist_ok=True)
    for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            scene.render.engine = engine; break
        except TypeError:
            continue
    scene.eevee.taa_render_samples = 32
    try:
        scene.eevee.use_raytracing = True
    except AttributeError:
        pass
    scene.view_settings.view_transform = "Standard"
    world = scene.world or bpy.data.worlds.new("sky"); scene.world = world
    if world.node_tree is None:
        world.use_nodes = True
    back = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")); scene.collection.objects.link(sun)
    sun.rotation_euler = (np.radians(52), 0, np.radians(-38)); sun.data.angle = 0.02
    ground_mesh = bpy.data.meshes.new("ground"); g = 60
    ground_mesh.from_pydata([(-g, -g, 0), (g, -g, 0), (g, g, 0), (-g, g, 0)], [], [(0, 1, 2, 3)])
    gm = bpy.data.materials.new("ground")
    if gm.node_tree is None:
        gm.use_nodes = True
    next(n for n in gm.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (0.055, 0.075, 0.025, 1)
    ground_mesh.materials.append(gm)
    ground = bpy.data.objects.new("ground", ground_mesh); scene.collection.objects.link(ground)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); scene.collection.objects.link(cam); scene.camera = cam
    cam.data.sensor_fit = "HORIZONTAL"; cam.data.sensor_width = 36
    for view in views:
        scene.render.resolution_x, scene.render.resolution_y = view.get("size", [1248, 832])
        for i, obj in enumerate(objects):
            obj.hide_render = i != view.get("lod", 0)
            obj.data.materials[0] = clay if view.get("clay") else variants[view.get("mat", "skin")]
        if "camera" in view:
            c = view["camera"]
            R = np.array(c["R"])
            cam.matrix_world = Matrix.Translation(Vector(c["eye"])) @ Matrix((R.T @ np.diag([1, -1, -1])).tolist()).to_4x4()
            cam.data.lens = c["focalPx"] / c["size"][0] * 36
        else:
            cam.location = view["eye"]
            cam.rotation_euler = (Vector(view["target"]) - Vector(view["eye"])).to_track_quat("-Z", "Y").to_euler()
            cam.data.lens = view.get("lens", 35)
        lit = view.get("sun", False)
        back.inputs["Color"].default_value = (0.50, 0.62, 0.80, 1) if lit else (0.80, 0.84, 0.90, 1)
        back.inputs["Strength"].default_value = 0.55 if lit else 1.0
        sun.data.energy = 3.2 if lit else 0.35
        sun.rotation_euler = (np.radians(52), 0, np.radians(-38)); sun.data.angle = 0.02
        scene.view_settings.view_transform = "Standard"; scene.view_settings.exposure = 0.0
        light = view.get("light")
        if light:
            back.inputs["Color"].default_value = (*light.get("sky", (0.8, 0.84, 0.9)), 1)
            back.inputs["Strength"].default_value = light.get("skyStrength", 1.0)
            sun.data.energy = light.get("sun", 0.0)
            if "sunRot" in light:
                sun.rotation_euler = (np.radians(light["sunRot"][0]), 0, np.radians(light["sunRot"][1]))
            sun.data.angle = light.get("sunAngle", 0.02)
            scene.view_settings.exposure = light.get("exposure", 0.0)
            try:
                scene.view_settings.view_transform = light.get("transform", "Standard")
            except TypeError:
                pass
        scene.render.film_transparent = bool(view.get("alpha"))
        ground.hide_render = bool(view.get("alpha"))
        scene.render.image_settings.file_format = "PNG"
        scene.render.image_settings.color_mode = "RGBA" if view.get("alpha") else "RGB"
        scene.render.filepath = str(out / f"{view['name']}.png")
        bpy.ops.render.render(write_still=True)
print("DONE", ident, [len(o.data.polygons) for o in objects])
