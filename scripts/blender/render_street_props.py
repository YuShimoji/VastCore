"""Render review stills of the stage 9 street props from the exported FBX and the baked maps (the same wiring Unity
uses: Color -> base colour, NormalGL -> tangent normal, Roughness, Metallic, AmbientOcclusion), at 3 m and 20 m.

blender -b --factory-startup -P scripts/blender/render_street_props.py -- --fbx <dir> --tex <dir> --surfaces <dir>
        --out <dir> [--only type,type] [--samples 48] [--res 1200x800]

--tex holds <type>/<Map>[_<wear>].<png|jpg> (raw bake folder) or the repo Textures folder with
<type>[_<wear>]_<Map>.jpg names (scripts/finish-street-props.py). Writes <out>/<type>_near_<wear>.jpg, <type>_far_light.jpg.
"""
import argparse
import glob
import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from street_prop_materials import NB, clear_cache, lin3, load_image, preview_material  # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument("--fbx", required=True)
ap.add_argument("--tex", required=True)
ap.add_argument("--surfaces", required=True)
ap.add_argument("--out", required=True)
ap.add_argument("--only", default="")
ap.add_argument("--samples", type=int, default=48)
ap.add_argument("--res", default="1200x800")
A = ap.parse_args(argv)
os.makedirs(A.out, exist_ok=True)
RW, RH = (int(v) for v in A.res.split("x"))


def find_map(tname, name):
    pats = [f"{tname}/{name}.png", f"{tname}_{name}.jpg", f"{tname}/{name}.jpg"]
    if "_" in name:  # repo names put the wear first: <type>_<wear>_<Map>.jpg
        m, wear = name.split("_", 1)
        pats.insert(0, f"{tname}_{wear}_{m}.jpg")
    for pat in pats:
        hit = glob.glob(os.path.join(A.tex, pat))
        if hit:
            return hit[0]
    return None


def scene_setup():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    clear_cache()
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = A.samples
    sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = RW, RH
    sc.render.image_settings.file_format = "JPEG"
    sc.render.image_settings.quality = 90
    world = bpy.data.worlds.new("w")
    sc.world = world
    nb = NB(world)
    bg = nb.node("ShaderNodeBackground")
    sky = nb.node("ShaderNodeTexGradient")
    tc = nb.node("ShaderNodeTexCoord")
    sep = nb.node("ShaderNodeSeparateXYZ")
    nb.link(tc.outputs["Generated"], sep.inputs[0])
    t = nb.rng(sep.outputs[2], 0.45, 0.75)
    col = nb.clerp(nb.vec(lin3((196, 200, 196))), nb.vec(lin3((120, 156, 206))), t)
    nb.link(col, bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 1.0
    out = nb.node("ShaderNodeOutputWorld")
    nb.link(bg.outputs[0], out.inputs["Surface"])
    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 4.2
    sun.angle = math.radians(1.5)
    sun.color = (1.0, 0.93, 0.84)
    so = bpy.data.objects.new("sun", sun)
    so.rotation_euler = (math.radians(58), 0, math.radians(-38))
    sc.collection.objects.link(so)
    # ground: P1 concrete footpath tile
    bpy.ops.mesh.primitive_plane_add(size=80)
    g = bpy.context.active_object
    m = bpy.data.materials.new("ground")
    nb = NB(m)
    tc = nb.node("ShaderNodeTexCoord")
    uv = nb.v("SCALE", tc.outputs["Object"], scale=0.25)
    bsdf = nb.node("ShaderNodeBsdfPrincipled")
    c = nb.image(load_image(os.path.join(A.surfaces, "concrete_Color.jpg"), True), uv).outputs[0]
    nb.link(nb.v("SCALE", c, scale=0.92), bsdf.inputs["Base Color"])
    nb.link(nb.image(load_image(os.path.join(A.surfaces, "concrete_Roughness.jpg"), False), uv).outputs[0],
            bsdf.inputs["Roughness"])
    o = nb.node("ShaderNodeOutputMaterial")
    nb.link(bsdf.outputs[0], o.inputs["Surface"])
    g.data.materials.append(m)
    return sc


def camera(sc, loc, target, lens=50):
    cam = bpy.data.cameras.new("cam")
    cam.lens = lens
    cam.sensor_width = 36
    co = bpy.data.objects.new("cam", cam)
    sc.collection.objects.link(co)
    co.location = loc
    d = Vector(target) - Vector(loc)
    co.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    sc.camera = co
    return co


def import_type(tname, wear):
    path = os.path.join(A.fbx, f"{tname}_LOD0.fbx")
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    objs = [o for o in bpy.data.objects if o not in before and o.type == "MESH"]
    maps = {k: find_map(tname, k) for k in ("NormalGL", "AmbientOcclusion", "Metallic")}
    maps["Color"] = find_map(tname, f"Color_{wear}")
    maps["Roughness"] = find_map(tname, f"Roughness_{wear}")
    maps = {k: v for k, v in maps.items() if v}
    mat = preview_material(f"prev_{tname}_{wear}", maps)
    wire = bpy.data.materials.new("wire")
    wire.use_nodes = True
    next(n for n in wire.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (0.02, 0.02, 0.02, 1)
    for o in objs:
        o.data.materials.clear()
        o.data.materials.append(wire if "span" in o.name else mat)
        if "bracket" in o.name:  # pole-mounted arm: origin is the mounting point, show it at lamp height
            o.location.z += 8.0
    # forms in a row, origin on the ground; spans stay where they are (they start at a pole)
    x = 0.0
    placed = []
    for o in sorted(objs, key=lambda o: o.name):
        if "span" in o.name:
            continue
        bpy.context.view_layer.update()
        xs = [(o.matrix_world @ Vector(c)).x for c in o.bound_box]
        w = max(xs) - min(xs)
        o.location.x += x - min(xs) + o.location.x * 0
        x += w + 1.2
        placed.append(o)
    bpy.context.view_layer.update()
    return objs, placed


def bbox(objs):
    pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def render(sc, path):
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


def main():
    types = [os.path.basename(p)[:-len("_LOD0.fbx")] for p in sorted(glob.glob(os.path.join(A.fbx, "*_LOD0.fbx")))]
    only = [s for s in A.only.split(",") if s]
    for tname in types:
        if only and tname not in only:
            continue
        for wear in ("light", "heavy"):
            sc = scene_setup()
            objs, placed = import_type(tname, wear)
            first = placed[0]
            lo, hi = bbox([first])
            h = hi.z - lo.z
            cx = (lo.x + hi.x) / 2
            near_d = 3.0
            if hi.z > 2.5:  # tall or raised hardware: look at the head / sign / banner from 3 m at its height
                eye, tz = hi.z - 0.5, hi.z - 0.8
            else:
                tz = min(max(h * 0.45, 0.35), 1.5)
                eye = min(1.6, max(h * 0.8, 0.9))
            camera(sc, (cx + 0.9, lo.y - near_d, eye), (cx, (lo.y + hi.y) / 2, tz), lens=35 if hi.z > 2.5 else 50)
            render(sc, os.path.join(A.out, f"{tname}_near_{wear}.jpg"))
            if wear == "light":
                lo, hi = bbox(placed)
                cx = (lo.x + hi.x) / 2
                cz = (hi.z - lo.z) * 0.45
                camera(sc, (cx + 3.0, lo.y - 20.0, 1.6), (cx, (lo.y + hi.y) / 2, cz),
                       lens=50 if hi.z < 7.0 else 32)
                render(sc, os.path.join(A.out, f"{tname}_far_{wear}.jpg"))
        print("RENDERED", tname, flush=True)


main()
