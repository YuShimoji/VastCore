"""Build the stage 9 street props (P2): shapes, Cycles bakes at two wear levels, LOD0-2 FBX.

blender -b --factory-startup -P scripts/blender/build_street_props.py -- --surfaces <dir> --out <dir> --work <dir>
        [--only type,type] [--tex-scale 1.0] [--samples 1.0]

--surfaces  P1 tiles and sign faces (scripts/build-street-surfaces.py --work)
--out       Assets/Art/StreetProps (FBX per type: <type>_LOD0/1/2.fbx, objects <type>_<form>_LOD<n>)
--work      raw baked PNGs (<work>/<type>/<map>.png) and stats (<work>/<type>/stats.json); the finishing step
            (scripts/finish-street-props.py) turns them into the repo textures, metas and source records.

Per type all forms share one texture set (forms packed into one UV square at one texel density):
Color (light / heavy wear), Roughness (light / heavy), NormalGL, AmbientOcclusion (geometry x surface), Metallic.
Exported meshes keep one UV map (UVMap) and one material slot named street_<type> (street_wire for the span).
LOD1 and LOD2 are collapse-decimated copies of LOD0 (UVs kept), about 40 % and 12 % of LOD0.
Shapes: scripts/blender/street_prop_types.py, materials and wear: street_prop_materials.py.
"""
import argparse
import json
import math
import os
import sys
import time

import bmesh
import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from street_prop_materials import build_material, clear_cache, flat_material, set_channel  # noqa: E402
from street_prop_cars import CAR_TYPES  # noqa: E402
from street_prop_types import TYPES, extras  # noqa: E402

TYPES = {**TYPES, **CAR_TYPES}

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ap = argparse.ArgumentParser()
ap.add_argument("--surfaces", required=True)
ap.add_argument("--out", required=True)
ap.add_argument("--work", required=True)
ap.add_argument("--only", default="")
ap.add_argument("--tex-scale", type=float, default=1.0)
ap.add_argument("--samples", type=float, default=1.0)
A = ap.parse_args(argv)
SIGNS = os.path.join(A.surfaces, "signs")
os.makedirs(A.out, exist_ok=True)
LOD_RATIO = {1: 0.4, 2: 0.12}
WEAR = {"light": 0.3, "heavy": 1.0}


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    clear_cache()
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    world = bpy.data.worlds.new("bake_world")
    sc.world = world
    world.light_settings.distance = 0.6
    sc.render.bake.margin_type = "EXTEND"
    sc.tool_settings.use_uv_select_sync = True
    return sc


def apply_bevel(ob, width, segments=2):
    mod = ob.modifiers.new("bevel", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.limit_method = "ANGLE"
    mod.angle_limit = math.radians(35)
    mod.profile = 0.7
    mod.use_clamp_overlap = True
    mod.harden_normals = False
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    old = ob.data
    ob.modifiers.clear()
    ob.data = me
    bpy.data.meshes.remove(old)
    smooth_by_angle(me)


def smooth_by_angle(me, deg=40.0):
    bm = bmesh.new()
    bm.from_mesh(me)
    lim = math.radians(deg)
    for f in bm.faces:
        f.smooth = True
    for e in bm.edges:
        e.smooth = e.is_manifold and e.calc_face_angle(0) < lim
    bm.to_mesh(me)
    bm.free()


def tris(me):
    return sum(len(p.vertices) - 2 for p in me.polygons)


def select_only(objs, active):
    for o in bpy.context.scene.objects:
        o.select_set(False)
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active


def make_bake_uv(objs, tex):
    for ob in objs:
        uvs = ob.data.uv_layers
        uvs.active = uvs["metric"]
        new = uvs.new(name="UVMap", do_init=True)
        uvs.active = new
        new.active_render = True
    select_only(objs, objs[0])
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    # islands sit 2 x the bake margin + 2 px apart, so the margin never paints into a neighbour
    bpy.ops.uv.pack_islands(rotate=True, scale=True, margin=(2 * bake_margin(tex) + 2) / tex, shape_method="CONCAVE")
    bpy.ops.object.mode_set(mode="OBJECT")


def bake_margin(tex):
    return max(2, tex // 512)


def density(objs, tex):
    a3 = auv = 0.0
    for ob in objs:
        me = ob.data
        uv = me.uv_layers["UVMap"].data
        for p in me.polygons:
            a3 += p.area
            pts = [uv[li].uv for li in p.loop_indices]
            s = 0.0
            for k in range(len(pts)):
                x0, y0 = pts[k]
                x1, y1 = pts[(k + 1) % len(pts)]
                s += x0 * y1 - x1 * y0
            auv += abs(s) / 2
    return tex * math.sqrt(auv / a3) if a3 else 0.0, auv


def new_image(name, size, colour):
    img = bpy.data.images.new(name, size, size, alpha=False, float_buffer=False)
    img.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    return img


def bake(handles, img, channel, kind, samples, uv="UVMap"):
    for h in handles:
        h["target"].image = img
        h["nb"].t.nodes.active = h["target"]
        if channel:
            set_channel(h, channel)
    bpy.context.scene.cycles.samples = max(1, int(samples * A.samples))
    kw = dict(type=kind, uv_layer=uv, use_clear=True, margin=bake_margin(img.size[0]))
    if kind == "NORMAL":
        kw.update(normal_space="TANGENT", normal_r="POS_X", normal_g="POS_Y", normal_b="POS_Z")
    bpy.ops.object.bake(**kw)


def save_png(img, path):
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()


def decimate_copy(ob, ratio, name):
    me = ob.data.copy()
    cp = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(cp)
    cp.location = ob.location
    mod = cp.modifiers.new("dec", "DECIMATE")
    mod.decimate_type = "COLLAPSE"
    mod.ratio = ratio
    mod.use_collapse_triangulate = True
    dg = bpy.context.evaluated_depsgraph_get()
    m2 = bpy.data.meshes.new_from_object(cp.evaluated_get(dg))
    cp.modifiers.clear()
    cp.data = m2
    smooth_by_angle(m2)
    return cp


def export(objs, path):
    select_only(objs, objs[0])
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", use_custom_props=False,
                             path_mode="STRIP", use_tspace=True)


def build_type(tname, T):
    t0 = time.time()
    reset()
    work = os.path.join(A.work, tname)
    os.makedirs(work, exist_ok=True)
    objs = []
    for i, form in enumerate(T["forms"]):
        part = T["build"](form)
        ob = part.finish(f"{tname}_{form}")
        ob.location.x = i * 14.0  # apart, so the AO bake does not see the neighbours
        if T["bevel"] > 0:
            apply_bevel(ob, T["bevel"], T.get("seg", 2))
        else:
            smooth_by_angle(ob.data)
        objs.append(ob)
    tex = int(T["tex"] * A.tex_scale)
    make_bake_uv(objs, tex)
    px_m, uv_fill = density(objs, tex)

    # materials in each object's slot order
    mats, handles = {}, []
    for ob in objs:
        for key in ob["keys"]:
            if key not in mats:
                m, h = build_material(key, A.surfaces, SIGNS)
                mats[key] = m
                handles.append(h)
            ob.data.materials.append(mats[key])
    select_only(objs, objs[0])
    imgs = {}
    for wear, w in WEAR.items():
        for h in handles:
            h["wear"].outputs[0].default_value = w
        for ch, nm, colour in (("color", "Color", True), ("rough", "Roughness", False)):
            img = new_image(f"{tname}_{nm}_{wear}", tex, colour)
            bake(handles, img, ch, "EMIT", 4)
            save_png(img, os.path.join(work, f"{nm}_{wear}.png"))
            imgs[f"{nm}_{wear}"] = img
    for h in handles:
        h["wear"].outputs[0].default_value = WEAR["light"]
    for ch, nm, kind, samples in (("metal", "Metallic", "EMIT", 2), ("texao", "TexAO", "EMIT", 2),
                                  ("normal", "NormalGL", "NORMAL", 4), (None, "GeoAO", "AO", 48)):
        img = new_image(f"{tname}_{nm}", tex, False)
        bake(handles, img, ch, kind, samples)
        save_png(img, os.path.join(work, f"{nm}.png"))
    t_bake = time.time() - t0

    # export copies: one material slot, only UVMap, forms back at the origin
    out_mat = flat_material(f"street_{tname}", (180, 180, 180), 0.6)
    stats = {"type": tname, "title": T["title"], "texturePx": tex, "pxPerMetre": round(px_m, 1),
             "uvFill": round(uv_fill, 3), "forms": []}
    lods = {0: [], 1: [], 2: []}
    for ob in objs:
        me = ob.data
        for uvn in ("metric", "img"):
            if uvn in me.uv_layers:
                me.uv_layers.remove(me.uv_layers[uvn])
        for p in me.polygons:
            p.material_index = 0
        me.materials.clear()
        me.materials.append(out_mat)
        ob.location.x = 0.0
        form = ob.name[len(tname) + 1:]
        ob.name = f"{tname}_{form}_LOD0"
        lods[0].append(ob)
        entry = {"form": form, "trisLOD0": tris(me)}
        for n, r in LOD_RATIO.items():
            cp = decimate_copy(ob, r, f"{tname}_{form}_LOD{n}")
            lods[n].append(cp)
            entry[f"trisLOD{n}"] = tris(cp.data)
        stats["forms"].append(entry)
    for name, part in extras(tname):
        ob = part.finish(f"{tname}_{name}")
        me = ob.data
        for uvn in ("metric", "img"):
            me.uv_layers.remove(me.uv_layers[uvn])
        uvs = me.uv_layers.new(name="UVMap")
        for p in me.polygons:
            p.material_index = 0
        me.materials.append(flat_material("street_wire", (38, 38, 38), 0.6))
        stats["forms"].append({"form": name, "trisLOD0": tris(me), "trisLOD1": tris(me), "trisLOD2": tris(me),
                               "material": "street_wire (flat, not baked)"})
        for n in (0, 1, 2):
            if n == 0:
                ob.name = f"{tname}_{name}_LOD0"
                lods[0].append(ob)
            else:
                cp = bpy.data.objects.new(f"{tname}_{name}_LOD{n}", me)
                bpy.context.scene.collection.objects.link(cp)
                lods[n].append(cp)
    for n, group in lods.items():
        export(group, os.path.join(A.out, f"{tname}_LOD{n}.fbx"))
    stats["bakeSeconds"] = round(t_bake, 1)
    stats["totalSeconds"] = round(time.time() - t0, 1)
    with open(os.path.join(work, "stats.json"), "w", encoding="utf-8") as f:
        json.dump(stats, f, indent=2, ensure_ascii=False)
    print("BUILT", tname, json.dumps(stats, ensure_ascii=False), flush=True)


only = [s for s in A.only.split(",") if s]
for tname, T in TYPES.items():
    if only and tname not in only:
        continue
    build_type(tname, T)
