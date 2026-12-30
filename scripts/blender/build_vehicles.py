"""Build the vehicles from their recipes (Assets/Art/Vehicles/recipes/*.json).

blender -b --factory-startup --python-exit-code 1 -P scripts/blender/build_vehicles.py -- [--only id,id] [--preview DIR]
        [--textures] [--no-export]

Per vehicle: <id>_lod0..2.fbx (nodes Body, Wheel, Hub, Arm, Shock, Rotor; one material) and one row in vehicles.json.
Vertex colour: R occlusion, G edge wear, B a constant per part for small tone differences. UV0: metres for the tiling
detail, or the cell of the decal layer. UV1: material number, material under a decal.
--textures writes the one shared texture, vehicle_detail.png: 6 layers of 1024 px stacked from the top (grain, paint,
weave, chequer, cast: normal xy, roughness and tone around 0.5; decals: colour and coverage).
"""
import argparse
import json
import math
import os
import random
import sys
import time

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from vehicle_kit import DECALS, MATS, Kit, frame_to  # noqa: E402

REPO = os.path.dirname(os.path.dirname(HERE))
ART = os.path.join(REPO, "Assets", "Art", "Vehicles")
BG = {"gauge": "plastic", "hazard": "metal", "vent": "frame", "number": "paint", "plate": "metal_dark", "label": "metal",
      "target": "metal", "mesh": "frame"}
# sRGB colour, roughness, metallic for the Blender preview; RegionVehicle.shader has the same table
LOOK = {"metal": ((.62, .62, .61), .34, 1), "metal_dark": ((.20, .20, .21), .5, .8), "rubber": ((.115, .112, .108), .88, 0),
        "plastic": ((.12, .125, .13), .55, 0), "fabric": ((.17, .175, .185), .9, 0), "canvas": ((.47, .42, .31), .92, 0),
        "chequer": ((.60, .60, .59), .42, 1), "lens_clear": ((.10, .13, .16), .06, 0), "lens_red": ((.52, .03, .03), .12, 0),
        "lens_amber": ((.80, .36, .04), .12, 0), "lamp": ((.80, .80, .74), .10, 0), "webbing": ((.62, .16, .06), .8, 0)}


def load_recipe(name):
    with open(os.path.join(ART, "recipes", name + ".json"), encoding="utf-8") as f:
        r = json.load(f)
    if "extends" in r:
        base = load_recipe(r["extends"])
        drop = set(r.get("without", []))
        parts = [p for p in base["parts"] if p.get("tag") not in drop] + r["parts"]
        r = {k: v for k, v in {**base, **r, "parts": parts}.items() if v is not None}  # null removes an inherited value
    return r


# -------------------------------------------------------------------- mesh values

def corner_normals(P, F, limit=0.72):
    """Area-weighted normals that keep edges sharper than about 44 degrees."""
    fn, area, at = [], [], [[] for _ in P]
    for i, f in enumerate(F):
        n = Vector()
        for a, b in zip(f, f[1:] + f[:1]):
            n += P[a].cross(P[b])
        area.append(n.length)
        fn.append(n.normalized() if n.length > 1e-12 else Vector((0, 1, 0)))
        for v in f:
            at[v].append(i)
    out = []
    for i, f in enumerate(F):
        row = []
        for v in f:
            n = Vector()
            for j in at[v]:
                if fn[j].dot(fn[i]) > limit:
                    n += fn[j] * area[j]
            row.append(n.normalized() if n.length > 1e-12 else fn[i])
        out.append(row)
    return out


def hemisphere(n):
    out = []
    for k in range(n):
        r, a = math.sqrt((k + 0.5) / n), k * 2.399963
        out.append(Vector((r * math.cos(a), r * math.sin(a), math.sqrt(1 - r * r))))
    return out


def occlusion(tree, p, n, rays, reach=0.7):
    M = frame_to(n)
    o, hit = p + n * 0.004, 0.0
    for d in rays:
        h = tree.ray_cast(o, M @ d, reach)
        if h[0] is not None:
            hit += 1.0 - h[3] / reach
    return max(0.0, 1.0 - hit / len(rays))


def placements(recipe):
    """Rest pose: node -> list of 3x3, position. The same numbers are used by RegionVehicleRig in the game."""
    out = {"Body": [(Matrix.Identity(3), Vector())]}
    for x, y, z in recipe.get("wheels", []):
        for s in (1, -1):
            S = Matrix.Diagonal((s, 1, 1))
            hub = Vector((s * x, y, z))
            out.setdefault("Wheel", []).append((S, hub))
            out.setdefault("Hub", []).append((S, hub))
            if "armPivot" not in recipe:
                continue
            pivot = Vector((s * recipe["armPivot"][0], recipe["armPivot"][1], z))
            inner = hub - Vector((s * 0.17, 0, 0))
            out.setdefault("Arm", []).append((stretch(inner - pivot), pivot))
            foot = pivot.lerp(inner, 0.62) + Vector((0, 0.03, 0))
            top = Vector((s * recipe["shockTop"][0], recipe["shockTop"][1], z))
            out.setdefault("Shock", []).append((stretch(foot - top), top))
    if "spare" in recipe:
        out["Wheel"].append((Matrix.Rotation(math.radians(90), 3, "Y"), Vector(recipe["spare"])))
    for x, y, z in recipe.get("rotors", []):
        for s in (1, -1):
            out.setdefault("Rotor", []).append((Matrix.Rotation(0.6 * s + z, 3, "Y"), Vector((s * x, y, z))))
    return out


def stretch(d):
    M = frame_to(d)
    return M @ Matrix.Diagonal((1, 1, d.length))


def standing(nodes, recipe):
    """One Body for a vehicle that never moves: the wheels and hubs are placed and joined."""
    out = []
    for name, spots in placements(recipe).items():
        for M, t in spots:
            flip = M.determinant() < 0
            for P, F, A, W, U, large in nodes.get(name, []):
                out.append(([M @ p + t for p in P], [f[::-1] for f in F] if flip else F, A, W, [u[::-1] for u in U] if flip else U, large))
    return {"Body": out}


def bake(nodes, recipe, rays):
    """Returns node -> dict of flat arrays with normals and occlusion."""
    place = placements(recipe)
    verts, polys = [], []
    for name, spots in place.items():
        for M, t in spots:
            for P, F, _, _, _, large in nodes.get(name, []):
                if not large:  # a hinge or a cable would leave a dark star on the coarse panel behind it
                    continue
                o = len(verts)
                verts += [M @ p + t for p in P]
                polys += [[i + o for i in f] for f in F]
    o, g = len(verts), recipe.get("ground", 0)
    if "rotors" not in recipe:
        verts += [Vector((x, g, z)) for x, z in ((-9, -9), (9, -9), (9, 9), (-9, 9))]
        polys.append([o, o + 1, o + 2, o + 3])
    whole = BVHTree.FromPolygons(verts, polys)
    R = hemisphere(rays)
    rnd = random.Random(7)
    out = {}
    for name, parts in nodes.items():
        tree = whole
        if name != "Body":
            v2, f2 = [], []
            for P, F, *_ in parts:
                b = len(v2)
                v2 += P
                f2 += [[i + b for i in f] for f in F]
            tree = BVHTree.FromPolygons(v2, f2)
        d = dict(P=[], F=[], N=[], C=[], U=[], M=[])
        for P, F, A, W, U, _ in parts:
            N = corner_normals(P, F)
            wear = [0.0] * len(P)
            for f, w in zip(F, W):
                for v in f:
                    wear[v] = max(wear[v], float(w))
            tone, cache, b = rnd.random(), {}, len(d["P"])
            d["P"] += P
            for f, n, a, w, u in zip(F, N, A, W, U):
                d["F"].append([i + b for i in f])
                d["M"].append((a, MATS.index(BG[DECALS[cell_of(u)]]) if a == 15 else 0))
                for i, v in enumerate(f):
                    key = (v, round(n[i].x, 1), round(n[i].y, 1), round(n[i].z, 1))
                    if key not in cache:
                        cache[key] = occlusion(tree, P[v], n[i], R)
                    d["N"].append(n[i])
                    d["U"].append(u[i])
                    d["C"].append((cache[key], wear[v] if w else 0.0, tone, 1.0))
        out[name] = d
    return out


def cell_of(uv):
    u, v = sum(p[0] for p in uv) / 4, sum(p[1] for p in uv) / 4
    return int(u * 4) + 4 * int((1 - v) * 2)


def to_blender(v):
    return Vector((v.x, v.z, v.y))  # with axis_forward -Z, axis_up Y and Unity's import this comes back as (x, y, z)


def make_object(name, d):
    me = bpy.data.meshes.new(name)
    faces = [f[::-1] for f in d["F"]]
    me.from_pydata([to_blender(p) for p in d["P"]], [], faces)
    order, k = [], 0  # corner order after the winding flip
    for f in d["F"]:
        order += list(range(k + len(f) - 1, k - 1, -1))
        k += len(f)
    n = len(order)
    uv0, uv1 = me.uv_layers.new(name="Detail"), me.uv_layers.new(name="Material")
    U = np.array([d["U"][i] for i in order], np.float32)
    uv0.data.foreach_set("uv", U.ravel())
    per = np.array([m for m, f in zip(d["M"], d["F"]) for _ in f], np.float32)
    uv1.data.foreach_set("uv", per.ravel())
    col = me.color_attributes.new("Color", "FLOAT_COLOR", "CORNER")
    col.data.foreach_set("color", np.array([d["C"][i] for i in order], np.float32).ravel())
    me.polygons.foreach_set("use_smooth", [True] * len(faces))
    me.normals_split_custom_set([to_blender(d["N"][i]) for i in order])
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    assert n == len(me.loops)
    return ob


def triangles(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


# -------------------------------------------------------------------- shared texture

def textures(path):
    S = 1024
    rng = np.random.default_rng(20261230)
    fx, fy = np.meshgrid(np.fft.fftfreq(S) * S, np.fft.fftfreq(S) * S)
    fr = np.hypot(fx, fy)

    def noise(lo, hi, slope=0.0):
        s = np.fft.fft2(rng.standard_normal((S, S))) * ((fr >= lo) & (fr <= hi)) * np.maximum(fr, 1) ** -slope
        h = np.real(np.fft.ifft2(s))
        return h / h.std()

    def layer(h, rough, tone):
        gx, gy = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) / 2, (np.roll(h, -1, 0) - np.roll(h, 1, 0)) / 2
        n = np.stack([-gx, -gy, np.ones_like(h)], -1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True)
        return np.clip(np.stack([n[..., 0] * .5 + .5, n[..., 1] * .5 + .5, .5 + rough, .5 + tone], -1), 0, 1)
    y, x = np.mgrid[0:S, 0:S] / S  # y up
    out = []
    g = noise(60, 260)
    out.append(layer(g * .10, .06 * noise(2, 12, 1), .05 * noise(2, 14, 1)))                           # grain
    sc = np.zeros((S, S))
    for _ in range(210):                                                                              # paint: scratches
        a, L = rng.normal(0, .5) + (math.pi / 2 if rng.random() < .2 else 0), rng.uniform(20, 260)
        t = np.arange(int(L))
        px, py = rng.integers(0, S, 2)
        sc[(py + t * math.sin(a)).astype(int) % S, (px + t * math.cos(a)).astype(int) % S] += rng.uniform(.2, 1)
    smudge = noise(1, 9, 1.2)
    out.append(layer(noise(20, 60) * .05 - sc * .25, .07 * smudge + .22 * np.minimum(sc, 1), .035 * noise(1, 8, 1) + .10 * np.minimum(sc, 1)))
    k = 64                                                                                            # weave
    wx, wy = np.abs(np.sin(math.pi * x * k)), np.abs(np.sin(math.pi * y * k))
    over = ((np.floor(x * k) + np.floor(y * k)) % 2) > 0
    out.append(layer(np.where(over, wx * (.6 + .4 * wy), wy * (.6 + .4 * wx)) * 2.2, .03 * noise(2, 20, 1),
                     np.where(over, wx, wy) * .16 - .10 + .05 * noise(2, 16, 1)))
    c = 8                                                                                             # chequer plate
    u, v = x * c, y * c
    odd = ((np.floor(u) + np.floor(v)) % 2) > 0
    fu, fv = u % 1 - .5, v % 1 - .5
    p, q = np.where(odd, fu + fv, fu - fv) * .7071, np.where(odd, fu - fv, fu + fv) * .7071
    lens = 1 - (p / .46) ** 2 - (np.abs(q) / .13) ** 1.6
    bump = np.clip(lens * 1.6, 0, 1)
    out.append(layer(bump * 9 + noise(80, 300) * .05, -.10 * bump + .07 * noise(2, 18, 1), .12 * bump - .05 + .05 * noise(2, 12, 1)))
    out.append(layer(noise(14, 200, .7) * .35, .10 * noise(2, 30, 1), .08 * noise(2, 20, 1)))          # cast metal
    out.append(decals(S))
    img = np.concatenate(out, 0)  # layer 0 at the bottom row block of the array below, flipped so layer 0 is at the top
    img = np.concatenate([img[i * S:(i + 1) * S] for i in reversed(range(6))], 0)
    im = bpy.data.images.new("vehicle_detail", S, S * 6, alpha=True, float_buffer=False)
    im.colorspace_settings.name = "Non-Color"
    im.alpha_mode = "CHANNEL_PACKED"
    im.pixels.foreach_set(img.astype(np.float32).ravel())
    im.filepath_raw, im.file_format = path, "PNG"
    im.save()


def letters(body, W, H, box, weight=0.0):
    """Coverage 0..1 of a line of text that fills box = (x0, x1, y0, y1) of a W x H picture. Inter (OFL), shipped with Blender."""
    font = os.path.join(bpy.utils.system_resource("DATAFILES"), "fonts", "Inter.woff2")
    curve = bpy.data.curves.new("text", "FONT")
    curve.body, curve.font, curve.offset, curve.resolution_u = body, bpy.data.fonts.load(font), weight, 6
    ob = bpy.data.objects.new("text", curve)
    bpy.context.scene.collection.objects.link(ob)
    me = ob.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
    P = np.array([v.co[:2] for v in me.vertices])
    lo, size = P.min(0), np.ptp(P, 0)
    q = 3  # samples per pixel along each axis
    P = (np.array([box[0], box[2]]) + (P - lo) / size * np.array([box[1] - box[0], box[3] - box[2]])) * (W * q, H * q)
    out = np.zeros((H * q, W * q))
    me.calc_loop_triangles()
    for t in me.loop_triangles:
        a, b, c = P[list(t.vertices)]
        x0, y0 = np.floor(np.minimum(np.minimum(a, b), c)).astype(int)
        x1, y1 = np.ceil(np.maximum(np.maximum(a, b), c)).astype(int) + 1
        y, x = np.mgrid[y0:y1, x0:x1] + .5
        e = [(v[0] - u[0]) * (y - u[1]) - (v[1] - u[1]) * (x - u[0]) for u, v in ((a, b), (b, c), (c, a))]
        out[y0:y1, x0:x1][((e[0] >= 0) & (e[1] >= 0) & (e[2] >= 0)) | ((e[0] <= 0) & (e[1] <= 0) & (e[2] <= 0))] = 1
    bpy.data.objects.remove(ob)
    return out.reshape(H, q, W, q).mean((1, 3))


def decals(S):
    W, H = S // 4, S // 2
    v, u = np.mgrid[0:H, 0:W]
    u, v = (u + .5) / W, (v + .5) / H  # 0..1, v up
    img = np.zeros((S, S, 4))

    def put(name, layers):
        i = DECALS.index(name)
        c = np.zeros((H, W, 4))
        c[..., :3] = layers[0][1]  # colour of the uncovered part, so the smaller mips do not get a foreign fringe
        for mask, col in layers:
            a = mask.astype(float)[..., None]
            c[..., :3] = np.where(c[..., 3:] > 0, c[..., :3] * (1 - a) + np.array(col) * a, np.where(a > 0, col, c[..., :3]))
            c[..., 3:] = np.maximum(c[..., 3:], a)
        y0 = (1 - i // 4) * H
        img[y0:y0 + H, (i % 4) * W:(i % 4 + 1) * W] = c

    white, black, red = (.82, .81, .77), (.05, .05, .055), (.70, .10, .06)
    d1, d2 = np.hypot((u - .27) * 1.0, (v - .5) * .5) / .24, np.hypot((u - .74), (v - .5) * .5) / .20
    a1, a2 = np.degrees(np.arctan2((v - .5) * .5, u - .27)), np.degrees(np.arctan2((v - .5) * .5, u - .74))
    put("gauge", [(d1 < 1, black), (d2 < 1, black), ((abs(d1 - .95) < .05) | (abs(d2 - .95) < .06), white),
                  ((d1 > .7) & (d1 < .88) & (np.abs((a1 % 30) - 15) > 12.5), white), ((d2 > .66) & (d2 < .86) & (np.abs((a2 % 45) - 22) > 19), white),
                  ((d1 < .8) & (np.abs(a1 - 130) < 4), red), ((d2 < .8) & (np.abs(a2 - 60) < 5), red)])
    put("hazard", [(u > -1, (.80, .56, .06)), (((u * 5 + v * .5) % 1) < .5, black)])
    slot = (np.abs(u - .5) < .42) & (np.abs((v * 9) % 1 - .5) < .30) & (v > .03) & (v < .97)
    put("vent", [(slot, (.012, .012, .014))])
    put("number", [(letters("07", W, H, (.06, .94, .10, .90), .03), white)])
    put("plate", [(u > -1, white), ((u < .02) | (u > .98) | (v < .05) | (v > .95), black), (letters("VC 07-21", W, H, (.07, .93, .24, .76), .02), black)])
    tri = (v > .62) & (v < .92) & (np.abs(u - .2) < (.92 - v) * .5)
    lines = (np.abs((v * 11) % 1 - .5) < .22) & (((u > .42) & (u < .92 - .25 * (np.floor(v * 11) % 3 == 1))) | ((v < .55) & (u > .08) & (u < .92 - .3 * (np.floor(v * 11) % 2))))
    put("label", [(u > -1, (.80, .60, .10)), (tri, black), (lines & (v > .06) & (v < .95), black)])
    disc = np.hypot(u - .5, v - .5)  # survey target
    put("target", [(disc < .5, black), (disc < .46, white), ((disc < .40) & ((u > .5) == (v > .5)), black), (disc < .06, red)])
    hexa = (np.hypot((u * 12) % 1 - .5, (v * 12 + .5 * (np.floor(u * 12) % 2)) % 1 - .5) < .38)
    put("mesh", [(hexa, (.012, .012, .014))])
    return img


# -------------------------------------------------------------------- preview

def lin(c):
    return tuple(((x + .055) / 1.055) ** 2.4 if x > .04045 else x / 12.92 for x in c)


def preview_material(name, recipe, detail):
    look = dict(LOOK, paint=(recipe["paint"], .36, 0), frame=(recipe["frame"], .5, 0), accent=(recipe["accent"], .4, 0),
                decal=((.5, .5, .5), .5, 0))
    colour, rough, metal = look[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Roughness"].default_value, b.inputs["Metallic"].default_value = rough, metal
    if name in ("paint", "accent"):
        b.inputs["Coat Weight"].default_value = .6
    at = nt.nodes.new("ShaderNodeVertexColor")
    at.layer_name = "Color"
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(at.outputs[0], sep.inputs[0])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    c = [s for s in mix.inputs if s.type == "RGBA"]
    c[0].default_value = (*lin(colour), 1)
    c[1].default_value = (*lin((.5, .49, .47)), 1)
    half = nt.nodes.new("ShaderNodeMath")
    half.operation = "MULTIPLY"
    half.inputs[1].default_value = .4 if name in ("paint", "frame", "accent", "metal_dark") else 0
    nt.links.new(sep.outputs[1], half.inputs[0])
    nt.links.new(half.outputs[0], next(s for s in mix.inputs if s.type == "VALUE"))
    src = next(s for s in mix.outputs if s.type == "RGBA")
    if name == "decal" and detail:
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = detail
        mp = nt.nodes.new("ShaderNodeMapping")
        mp.inputs["Scale"].default_value = (1, 1 / 6, 1)
        uv = nt.nodes.new("ShaderNodeUVMap")
        uv.uv_map = "Detail"
        nt.links.new(uv.outputs[0], mp.inputs[0])
        nt.links.new(mp.outputs[0], t.inputs[0])
        # uncovered parts show the paint or, for vents, the dark frame colour under them
        below = nt.nodes.new("ShaderNodeUVMap")
        below.uv_map = "Material"
        xyz = nt.nodes.new("ShaderNodeSeparateXYZ")
        nt.links.new(below.outputs[0], xyz.inputs[0])
        for factor, first, second in ((xyz.outputs[1], recipe["paint"], recipe["frame"]), (t.outputs[1], None, None)):
            m2 = nt.nodes.new("ShaderNodeMix")
            m2.data_type = "RGBA"
            c = [i for i in m2.inputs if i.type == "RGBA"]
            nt.links.new(factor, next(i for i in m2.inputs if i.type == "VALUE"))
            if first:
                c[0].default_value, c[1].default_value = (*lin(first), 1), (*lin(second), 1)
            else:
                nt.links.new(src, c[0])
                nt.links.new(t.outputs[0], c[1])
            src = next(o for o in m2.outputs if o.type == "RGBA")
        nt.links.new(src, b.inputs["Base Color"])
        src = None
    if src:
        mul = nt.nodes.new("ShaderNodeVectorMath")
        mul.operation = "SCALE"
        nt.links.new(src, mul.inputs[0])
        nt.links.new(sep.outputs[0], mul.inputs[3] if len(mul.inputs) > 3 else mul.inputs["Scale"])
        nt.links.new(mul.outputs[0], b.inputs["Base Color"])
    if name == "lamp":
        b.inputs["Emission Color"].default_value, b.inputs["Emission Strength"].default_value = (1, .95, .8, 1), .6
    return m


def preview(recipe, objs, folder, tag, views, size=(760, 500), samples=20):
    sc = bpy.context.scene
    png = os.path.join(ART, "vehicle_detail.png")
    detail = bpy.data.images.load(png) if os.path.exists(png) else None
    if detail:
        detail.alpha_mode = "CHANNEL_PACKED"
    mats = [preview_material(n, recipe, detail) for n in MATS]
    B = Matrix(((1, 0, 0), (0, 0, 1), (0, 1, 0)))  # Unity to Blender axes
    shown = []
    for name, spots in placements(recipe).items():
        ob = objs.get(name)
        if not ob:
            continue
        me = ob.data
        me.materials.clear()
        for m in mats:
            me.materials.append(m)
        ids = np.empty(len(me.loops) * 2, np.float32)
        me.uv_layers["Material"].data.foreach_get("uv", ids)
        starts = np.empty(len(me.polygons), np.int32)
        me.polygons.foreach_get("loop_start", starts)
        me.polygons.foreach_set("material_index", ids[starts * 2].astype(np.int32))
        ob.hide_render = True
        for M, t in spots:
            c = ob.copy()
            c.hide_render = False
            c.matrix_world = Matrix.Translation(to_blender(t)) @ (B @ M @ B.inverted()).to_4x4()
            sc.collection.objects.link(c)
            shown.append(c)
    g = recipe.get("ground", 0)
    bpy.ops.mesh.primitive_plane_add(size=120, location=(0, 0, g))
    gm = bpy.data.materials.new("ground")
    gm.use_nodes = True
    next(n for n in gm.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (.23, .19, .14, 1)
    bpy.context.object.data.materials.append(gm)
    w = bpy.data.worlds.new("w")
    sc.world = w
    w.use_nodes = True
    sky = w.node_tree.nodes.new("ShaderNodeTexSky")
    sky.sun_elevation, sky.sun_rotation = math.radians(38), math.radians(200)
    bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
    w.node_tree.links.new(sky.outputs[0], bg.inputs[0])
    bg.inputs[1].default_value = .12
    cam = bpy.data.cameras.new("c")
    co = bpy.data.objects.new("c", cam)
    sc.collection.objects.link(co)
    sc.camera = co
    sc.render.engine = "CYCLES"
    sc.cycles.samples, sc.cycles.use_denoising = samples, True
    try:
        pr = bpy.context.preferences.addons["cycles"].preferences
        pr.compute_device_type = "OPTIX"
        pr.get_devices()
        for d in pr.devices:
            d.use = True
        sc.cycles.device = "GPU"
    except Exception as error:
        print("cpu render:", error)
    sc.render.resolution_x, sc.render.resolution_y = size
    sc.render.image_settings.file_format = "JPEG"
    os.makedirs(folder, exist_ok=True)
    for view, (eye, aim, lens) in views.items():
        co.location = to_blender(Vector(eye))
        co.rotation_euler = (to_blender(Vector(aim)) - co.location).to_track_quat("-Z", "Y").to_euler()
        cam.lens = lens
        sc.render.filepath = os.path.join(folder, f"{recipe['id']}_{tag}_{view}.jpg")
        bpy.ops.render.render(write_still=True)


VIEWS = {"rear": ((-3.6, 2.6, -5.2), (0, .55, -.1), 50), "front": ((3.3, 1.5, 4.9), (0, .5, 0), 50),
         "side": ((6.2, 1.1, .2), (0, .55, 0), 48)}
LARGE = {"rear": ((-4.6, 2.9, -6.2), (0, .92, -.1), 50), "front": ((4.3, 1.9, 6.0), (0, .9, 0), 50), "side": ((8.4, 1.4, .2), (0, 1.0, 0), 48)}
SMALL = {"rear": ((-1.5, 1.2, -2.3), (0, 0, 0), 48), "front": ((1.5, .5, 2.4), (0, -.02, 0), 48), "side": ((.4, 2.6, -1.4), (0, 0, 0), 48)}
FIGURE = {"rear": ((-1.4, 1.2, -1.7), (0, .32, .2), 48), "front": ((1.1, .95, 1.9), (0, .32, .2), 48), "side": ((2.3, .5, .3), (0, .3, .28), 48)}


# -------------------------------------------------------------------- main

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default="")
    ap.add_argument("--preview", default="")
    ap.add_argument("--textures", action="store_true")
    ap.add_argument("--no-export", action="store_true")
    ap.add_argument("--lods", type=int, default=3)
    A = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    if A.textures:
        textures(os.path.join(ART, "vehicle_detail.png"))
    names = [n for n in A.only.split(",") if n] or sorted(f[:-5] for f in os.listdir(os.path.join(ART, "recipes")) if f.endswith(".json"))
    table_path = os.path.join(ART, "vehicles.json")
    table = json.load(open(table_path, encoding="utf-8")) if os.path.exists(table_path) else {"vehicles": []}
    rows = {r["id"]: r for r in table["vehicles"] if os.path.exists(os.path.join(ART, "recipes", r["id"] + ".json"))}
    for name in names:
        recipe = load_recipe(name)
        row = {k: recipe[k] for k in ("id", "title", "paint", "frame", "accent", "ground", "wheels", "armPivot", "shockTop", "spare", "rotors", "driver", "standing", "colliders", "dust")
               if k in recipe}
        for k in ("paint", "frame", "accent"):
            row[k] = dict(zip("rgba", recipe[k] + [1]))
        for k in ("wheels", "rotors"):
            if k in row:
                row[k] = [dict(zip("xyz", v)) for v in row[k]]
        for k in ("spare", "driver"):
            if k in row:
                row[k] = dict(zip("xyz", row[k]))
        for k in ("armPivot", "shockTop"):
            if k in row:
                row[k] = dict(zip("xy", row[k]))
        if "colliders" in row:
            row["colliders"] = [{"center": dict(zip("xyz", c)), "size": dict(zip("xyz", s))} for c, s in row["colliders"]]
        row["triangles"] = []
        started = time.perf_counter()
        for lod in range(A.lods):
            bpy.ops.wm.read_factory_settings(use_empty=True)
            nodes = Kit(lod).build(recipe)
            posed = recipe
            if recipe.get("standing"):
                nodes, posed = standing(nodes, recipe), {k: v for k, v in recipe.items() if k not in ("wheels", "spare")}
            data = bake(nodes, posed, (32, 20, 12)[lod])
            objs = {n: make_object(n, d) for n, d in data.items()}
            spots = placements(posed)
            if lod == 0:  # Unity compares this point after the import, so a swapped or mirrored axis stops there
                row["highest"] = dict(zip("xyz", (round(c, 3) for c in max(data["Body"]["P"], key=lambda p: p.y))))
                print("VEHICLE nodes", {n: triangles(o) for n, o in objs.items()})
            row["triangles"].append(sum(triangles(o) * len(spots.get(n, [0])) for n, o in objs.items()))
            if not A.no_export:
                only = bpy.data.materials.new("vehicle")
                for o in objs.values():
                    o.data.materials.append(only)
                    o.select_set(True)
                bpy.ops.export_scene.fbx(filepath=os.path.join(ART, f"{name}_lod{lod}.fbx"), use_selection=True,
                                         apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y", bake_space_transform=True,
                                         object_types={"MESH"}, mesh_smooth_type="FACE", colors_type="LINEAR", path_mode="STRIP")
            if A.preview:
                views = LARGE if recipe.get("large") else SMALL if "rotors" in recipe else FIGURE if recipe.get("figure") else VIEWS
                preview(posed, objs, A.preview, f"lod{lod}", views if lod == 0 else {"rear": views["rear"]})
        row["buildSeconds"] = round(time.perf_counter() - started, 1)
        print("VEHICLE", name, row["triangles"], "seconds", row["buildSeconds"])
        rows[name] = row
    if not A.no_export:
        with open(table_path, "w", encoding="utf-8", newline="\n") as f:
            f.write('{\n  "vehicles": [\n' + ",\n".join("    " + json.dumps(rows[k], ensure_ascii=False) for k in sorted(rows)) + "\n  ]\n}\n")


main()
