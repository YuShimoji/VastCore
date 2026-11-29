"""Grow a dense, round-crowned plane tree as a source mesh for build_card_tree.py (species "plane").

blender -b --factory-startup -P build_plane_tree.py -- <leafset010_dir> <bark_diff.png> <out_dir> [seed]

1. Twig sprays: lay the four scanned leaves of ambientCG LeafSet010 (CC0) along thin stems and render
   them unlit from above into a 2x2 atlas. The colour is darkened to a summer plane leaf and bled into
   the transparent pixels (no dark fringes in the mips). Writes textures/plane_tree_leaves_diff_1k.png,
   _alpha_1k.png and _rgba_1k.png (the one Unity uses).
2. Skeleton: a straight clear trunk, then space colonization towards attraction points in an ellipsoid
   crown (dome on top, flat underside), lightly smoothed. Radii by the pipe model.
3. Wood: every branch chain (follow the thickest child, side children start new chains) is one tube
   with bark UVs; thick chains get the trunk material, the rest the branches material.
4. Leaves: one twig card (a quad on one atlas tile) at each outer twig node, facing out and up.
5. Export plane_tree.fbx (one mesh, materials plane_tree_trunk / _branches / _leaves) and stats.
"""
import json
import math
import os
import random
import shutil
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.kdtree import KDTree

args = sys.argv[sys.argv.index("--") + 1:]
LEAFSET, BARK, OUT = args[0], args[1], args[2]
SEED = int(args[3]) if len(args) > 3 else 5
TEXDIR = os.path.join(OUT, "textures")
os.makedirs(TEXDIR, exist_ok=True)
rng = random.Random(SEED)

# Leaf boxes in LeafSet010_1K (pixels, y down): x0, y0, x1, y1, petiole end x, y
LEAVES = [(69, 48, 478, 471, 220, 466), (582, 46, 922, 511, 762, 470),
          (77, 513, 450, 1005, 290, 996), (613, 512, 922, 991, 722, 986)]
TEX_PX = 1024
TILE_PX = 512
DARKEN = np.array([0.50, 0.56, 0.80])  # LeafSet010 is a bright fresh leaf (mean sRGB 116/156/35)

# crown and growth (metres; build_card_tree.py rescales to the target height)
CROWN_C = Vector((0.0, 0.0, 7.0))
CROWN_R = Vector((4.9, 4.9, 3.5))  # core of the crown; lobes on its shell make the outline lumpy
N_LOBES, LOBE_R = 8, (2.2, 3.1)
CROWN_BASE = 3.4  # flat underside of the crown
TRUNK_H = 2.9  # clear trunk before the first limbs
N_ATTRACT = 6000
SEG, INFLUENCE, KILL = 0.28, 2.2, 0.5
TROPISM = Vector((0.0, 0.0, 0.18))
PIPE_EXP = 2.4
BASE_R = 0.34
N_CARDS = 4200


# ---------- 1. twig spray atlas ----------
def srgb_to_lin(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def leaf_quad(bm, uvl, col, leaf, size, at, ang, z, tint):
    x0, y0, x1, y1, ax, ay = leaf
    k = size / (y1 - y0)
    rot = Matrix.Rotation(ang, 3, "Z")
    pts = [((x0 - ax) * k, (ay - y1) * k), ((x1 - ax) * k, (ay - y1) * k),
           ((x1 - ax) * k, (ay - y0) * k), ((x0 - ax) * k, (ay - y0) * k)]
    uvs = [(x0 / TEX_PX, 1 - y1 / TEX_PX), (x1 / TEX_PX, 1 - y1 / TEX_PX),
           (x1 / TEX_PX, 1 - y0 / TEX_PX), (x0 / TEX_PX, 1 - y0 / TEX_PX)]
    vs = [bm.verts.new(at + rot @ Vector((px, py, 0)) + Vector((0, 0, z))) for px, py in pts]
    f = bm.faces.new(vs)
    f.material_index = 0
    for l, uv in zip(f.loops, uvs):
        l[uvl].uv = uv
        l[col] = (*tint, 1.0)
    return [v.co.copy() for v in vs]


def stem_strip(bm, pts, width, z):
    for a, b in zip(pts, pts[1:]):
        d = (b - a).normalized()
        n = Vector((-d.y, d.x, 0)) * width / 2
        f = bm.faces.new([bm.verts.new(a - n + Vector((0, 0, z))), bm.verts.new(b - n + Vector((0, 0, z))),
                          bm.verts.new(b + n + Vector((0, 0, z))), bm.verts.new(a + n + Vector((0, 0, z)))])
        f.material_index = 1


def twig(variant):
    """One spray in a 1 x 1 m tile: a main stem and 1-2 side stems with alternate leaves and a tip cluster."""
    r = random.Random(100 + variant)
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.verify()
    col = bm.loops.layers.float_color.new("tint")
    stems = []
    base = Vector((r.uniform(-0.04, 0.04), -0.5, 0))
    main_dir = Vector((r.uniform(-0.25, 0.25), 1, 0)).normalized()
    stems.append((base, main_dir, 0.85))
    for s in range(2):
        t = r.uniform(0.2, 0.3) + 0.25 * s
        side = 1 if (s + variant) % 2 else -1
        stems.append((base + main_dir * 0.85 * t, (main_dir + Vector((side * 1.1, 0.15, 0))).normalized(),
                      r.uniform(0.38, 0.5)))
    corners, z = [], 0.0
    for si, (s0, d, length) in enumerate(stems):
        bend = r.uniform(-0.25, 0.25)
        pts = [s0 + (d * (length * i / 8)) + Vector((-d.y, d.x, 0)) * bend * length * (i / 8) ** 2 for i in range(9)]
        stem_strip(bm, pts, 0.012 if si == 0 else 0.009, 0.0)
        n = 10 if si == 0 else 6
        for i in range(n):
            t = 0.18 + 0.82 * (i + 1) / n
            at = pts[min(8, int(round(t * 8)))]
            side = 1 if i % 2 else -1
            ang = math.atan2(d.y, d.x) - math.pi / 2 + side * math.radians(r.uniform(35, 70))
            size = r.uniform(0.26, 0.34) * (0.88 if si else 1.0)
            z += 0.0005
            v = r.uniform(0.82, 1.1)
            corners += leaf_quad(bm, uvl, col, LEAVES[r.randrange(4)], size, at, ang, z,
                                 (v * r.uniform(0.92, 1.06), v, v * r.uniform(0.9, 1.1)))
        tip = pts[-1]
        for j in (-1, 0, 1):  # terminal cluster
            z += 0.0005
            ang = math.atan2(d.y, d.x) - math.pi / 2 + j * math.radians(r.uniform(20, 40))
            v = r.uniform(0.9, 1.12)
            corners += leaf_quad(bm, uvl, col, LEAVES[r.randrange(4)], r.uniform(0.24, 0.3), tip, ang, z,
                                 (v, v, v))
    # fit the spray into the tile (no leaf cut by the card edge)
    xs, ys = [c.x for c in corners], [c.y for c in corners]
    sc = 0.96 / max(max(xs) - min(xs), max(ys) - min(ys))
    off = Vector(((max(xs) + min(xs)) / 2, (max(ys) + min(ys)) / 2, 0))
    for v in bm.verts:
        v.co = Vector(((v.co.x - off.x) * sc, (v.co.y - off.y) * sc, v.co.z))
    me = bpy.data.meshes.new(f"twig{variant}")
    bm.to_mesh(me)
    bm.free()
    return me


def twig_atlas():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.film_transparent = True
    scene.eevee.taa_render_samples = 32
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.0
    scene.world = world
    leaf = bpy.data.materials.new("twig_leaf")
    leaf.use_nodes = True
    nt = leaf.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    trans = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    diff = nt.nodes.new("ShaderNodeTexImage")
    diff.image = bpy.data.images.load(os.path.join(LEAFSET, "LeafSet010_1K-JPG_Color.jpg"))
    alpha = nt.nodes.new("ShaderNodeTexImage")
    alpha.image = bpy.data.images.load(os.path.join(LEAFSET, "LeafSet010_1K-JPG_Opacity.jpg"))
    alpha.image.colorspace_settings.name = "Non-Color"
    attr = nt.nodes.new("ShaderNodeAttribute")
    attr.attribute_name = "tint"
    mul = nt.nodes.new("ShaderNodeVectorMath")
    mul.operation = "MULTIPLY"
    nt.links.new(diff.outputs["Color"], mul.inputs[0])
    nt.links.new(attr.outputs["Color"], mul.inputs[1])
    nt.links.new(mul.outputs[0], emit.inputs["Color"])
    nt.links.new(alpha.outputs["Color"], mix.inputs["Fac"])
    nt.links.new(trans.outputs[0], mix.inputs[1])
    nt.links.new(emit.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    leaf.surface_render_method = "DITHERED"
    stem = bpy.data.materials.new("twig_stem")
    stem.use_nodes = True
    snt = stem.node_tree
    snt.nodes.clear()
    so = snt.nodes.new("ShaderNodeOutputMaterial")
    se = snt.nodes.new("ShaderNodeEmission")
    se.inputs["Color"].default_value = (srgb_to_lin(0.42), srgb_to_lin(0.36), srgb_to_lin(0.22), 1)
    snt.links.new(se.outputs[0], so.inputs["Surface"])
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = 1.0
    cam.location = (0, 0, 5)
    scene.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x = scene.render.resolution_y = TILE_PX
    atlas = np.zeros((TILE_PX * 2, TILE_PX * 2, 4), dtype=np.float32)
    for t in range(4):
        ob = bpy.data.objects.new(f"twig{t}", twig(t))
        ob.data.materials.append(leaf)
        ob.data.materials.append(stem)
        scene.collection.objects.link(ob)
        path = os.path.join(TEXDIR, f"twig_{t}.png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        bpy.data.objects.remove(ob, do_unlink=True)
        im = bpy.data.images.load(path)
        px = np.array(im.pixels[:], dtype=np.float32).reshape(TILE_PX, TILE_PX, 4)  # rows bottom-up
        bpy.data.images.remove(im)
        os.remove(path)
        tx, ty = t % 2, t // 2  # UV tile (u0, v0) = (tx / 2, ty / 2)
        atlas[ty * TILE_PX:(ty + 1) * TILE_PX, tx * TILE_PX:(tx + 1) * TILE_PX] = px
    a = atlas[..., 3]
    rgb = atlas[..., :3] / np.maximum(a[..., None], 1e-4)  # film_transparent premultiplies
    rgb = np.clip(rgb * DARKEN, 0, 1)
    # bleed the leaf colour into the transparent pixels
    known = a > 0.5
    fill = np.where(known[..., None], rgb, 0)
    for _ in range(40):
        acc = np.zeros_like(fill)
        cnt = np.zeros(known.shape, dtype=np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            acc += np.roll(np.roll(fill * known[..., None], dy, 0), dx, 1)
            cnt += np.roll(np.roll(known.astype(np.float32), dy, 0), dx, 1)
        grow = (~known) & (cnt > 0)
        fill[grow] = acc[grow] / cnt[grow][:, None]
        known = known | grow
    fill[~known] = rgb[a > 0.5].mean(0)
    cover = float((a > 0.45).mean())

    def save(name, arr):
        im = bpy.data.images.new(name, TILE_PX * 2, TILE_PX * 2, alpha=True)
        im.pixels = arr.ravel().tolist()
        im.filepath_raw = os.path.join(TEXDIR, name + ".png")
        im.file_format = "PNG"
        im.save()

    ones = np.ones_like(a)
    save("plane_tree_leaves_diff_1k", np.dstack([fill, ones]))
    save("plane_tree_leaves_alpha_1k", np.dstack([a, a, a, ones]))
    save("plane_tree_leaves_rgba_1k", np.dstack([fill, a]))
    return cover, [float(x) for x in (fill[a > 0.5].mean(0) * 255)]


# ---------- 2. skeleton ----------
def grow():
    lobes = []
    for i in range(N_LOBES):
        az = 2 * math.pi * (i + rng.uniform(-0.3, 0.3)) / N_LOBES
        el = math.radians(rng.uniform(-5, 60))
        d = Vector((math.cos(az) * math.cos(el), math.sin(az) * math.cos(el), math.sin(el)))
        lobes.append((CROWN_C + Vector((d.x * CROWN_R.x, d.y * CROWN_R.y, d.z * CROWN_R.z)) * 0.8 + CROWN_C * 0.2,
                      rng.uniform(*LOBE_R)))
    lo = CROWN_C - CROWN_R - Vector((3, 3, 3))
    hi = CROWN_C + CROWN_R + Vector((3, 3, 3))
    att = []
    while len(att) < N_ATTRACT:
        q = Vector((rng.uniform(lo.x, hi.x), rng.uniform(lo.y, hi.y), rng.uniform(lo.z, hi.z)))
        e = q - CROWN_C
        core = (e.x / CROWN_R.x) ** 2 + (e.y / CROWN_R.y) ** 2 + (e.z / CROWN_R.z) ** 2 <= 1
        if q.z >= CROWN_BASE and (core or any((q - c).length <= r for c, r in lobes)):
            att.append(q)
    pos, par = [Vector((0, 0, 0))], [-1]
    lean = Vector((rng.uniform(-0.04, 0.04), rng.uniform(-0.04, 0.04), 1)).normalized()
    while pos[-1].z < TRUNK_H:
        pos.append(pos[-1] + lean * SEG + Vector((rng.gauss(0, 0.012), rng.gauss(0, 0.012), 0)))
        par.append(len(pos) - 2)
    first = next(i for i, p in enumerate(pos) if p.z > TRUNK_H - 0.7)  # limbs start near the trunk top
    taken = set()
    for it in range(400):
        if not att:
            break
        kd = KDTree(len(pos) - first)
        for i in range(first, len(pos)):
            kd.insert(pos[i], i)
        kd.balance()
        pull = {}
        for a in att:
            co, i, d = kd.find(a)
            if d < INFLUENCE:
                pull[i] = pull.get(i, Vector()) + (a - pos[i]).normalized()
        n0 = len(pos)
        for i, dv in pull.items():
            dv = dv.normalized() + TROPISM + Vector((rng.gauss(0, 0.08), rng.gauss(0, 0.08), rng.gauss(0, 0.08)))
            q = pos[i] + dv.normalized() * SEG
            key = (round(q.x / 0.08), round(q.y / 0.08), round(q.z / 0.08))
            if key in taken:
                continue
            taken.add(key)
            pos.append(q)
            par.append(i)
        if len(pos) == n0:
            break
        kd2 = KDTree(len(pos))
        for i, p in enumerate(pos):
            kd2.insert(p, i)
        kd2.balance()
        att = [a for a in att if kd2.find(a)[2] > KILL]
    kids = [[] for _ in pos]
    for i, p in enumerate(par):
        if p >= 0:
            kids[p].append(i)
    for _ in range(2):  # soften the zig-zag of the growth steps (keep the trunk)
        new = [p.copy() for p in pos]
        for i in range(first + 1, len(pos)):
            if kids[i]:
                m = sum((pos[c] for c in kids[i]), Vector()) / len(kids[i])
                new[i] = pos[i] * 0.5 + pos[par[i]] * 0.25 + m * 0.25
        pos = new
    rad = [0.0] * len(pos)
    for i in reversed(range(len(pos))):
        rad[i] = 1.0 if not kids[i] else sum(rad[c] ** PIPE_EXP for c in kids[i]) ** (1 / PIPE_EXP)
    k = BASE_R / rad[0]
    rad = [r * k for r in rad]
    return pos, par, kids, rad, it, len(att)


# ---------- 3. wood and 4. leaves ----------
def build_tree(pos, par, kids, rad):
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.verify()
    chains, stack = [], [(0, None)]
    while stack:
        s, p = stack.pop()
        ch = [] if p is None else [p]
        i = s
        while True:
            ch.append(i)
            if not kids[i]:
                break
            main = max(kids[i], key=lambda c: rad[c])
            for c in kids[i]:
                if c != main:
                    stack.append((c, i))
            i = main
        chains.append((ch, p is not None))
    tip_r = min(rad)
    for ch, side in chains:
        pts = [pos[n] for n in ch]
        rs = [rad[n] for n in ch]
        if side:
            rs[0] = rs[1]
        if len(ch) == 1 or max(rs) < tip_r * 1.6:
            continue  # bare tip twigs live in the twig cards
        rs = [max(r, 0.006) for r in rs]
        if not side:
            rs[0] *= 1.35  # root flare
            rs[1] *= 1.12
        sides = 10 if rs[0] > 0.12 else 6 if rs[0] > 0.035 else 4
        mat = 0 if rs[0] > 0.09 else 1
        urep = max(1, round(2 * math.pi * rs[0] / 0.8))
        tangents = [(pts[min(j + 1, len(pts) - 1)] - pts[max(j - 1, 0)]).normalized() for j in range(len(pts))]
        t0 = tangents[0]
        nrm = t0.cross(Vector((1, 0, 0)) if abs(t0.x) < 0.9 else Vector((0, 1, 0))).normalized()
        rings, s_len = [], 0.0
        for j, (p, t, r) in enumerate(zip(pts, tangents, rs)):
            if j:
                nrm = tangents[j - 1].rotation_difference(t) @ nrm
                nrm = (nrm - t * nrm.dot(t)).normalized()
                s_len += (p - pts[j - 1]).length
            bi = t.cross(nrm)
            ring = [bm.verts.new(p + (nrm * math.cos(a) + bi * math.sin(a)) * r)
                    for a in (2 * math.pi * q / sides for q in range(sides + 1))]
            rings.append((ring, s_len / 0.8))
        for (ra, va), (rb, vb) in zip(rings, rings[1:]):
            for q in range(sides):
                f = bm.faces.new([ra[q], ra[q + 1], rb[q + 1], rb[q]])
                f.material_index = mat
                for l, (u, v) in zip(f.loops, ((q, va), (q + 1, va), (q + 1, vb), (q, vb))):
                    l[uvl].uv = (u / sides * urep, v)
    wood_faces = len(bm.faces)
    # twig cards at the outer twig nodes
    twig_nodes = [n for n in range(len(pos)) if par[n] >= 0 and rad[n] < tip_r * 2.4 and pos[n].z > CROWN_BASE - 0.4]
    p_keep = min(1.0, N_CARDS / max(1, len(twig_nodes)))
    cards = 0
    for n in twig_nodes:
        if rng.random() > p_keep:
            continue
        d = (pos[n] - pos[par[n]]).normalized()
        out = pos[n] - CROWN_C
        out.z *= 0.5
        out = out.normalized() if out.length > 1e-3 else Vector((0, 0, 1))
        jit = Vector((rng.gauss(0, 1), rng.gauss(0, 1), rng.gauss(0, 1))) * 0.45
        nz = (out * 0.75 + Vector((0, 0, 0.55)) + jit).normalized()
        y = d - nz * d.dot(nz)
        if y.length < 1e-3:
            y = nz.cross(Vector((1, 0, 0)))
        y = Matrix.Rotation(rng.uniform(-0.6, 0.6), 3, nz) @ y.normalized()
        x = y.cross(nz)
        size = rng.uniform(0.85, 1.2)
        cen = pos[n] + y * size * 0.4
        hx, hy = x * size / 2, y * size / 2
        vs = [bm.verts.new(cen - hx - hy), bm.verts.new(cen + hx - hy),
              bm.verts.new(cen + hx + hy), bm.verts.new(cen - hx + hy)]
        f = bm.faces.new(vs)
        f.material_index = 2
        t = rng.randrange(4)
        u0, v0 = (t % 2) * 0.5, (t // 2) * 0.5
        for l, (a, b) in zip(f.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
            l[uvl].uv = (u0 + a * 0.5, v0 + b * 0.5)
        cards += 1
    me = bpy.data.meshes.new("plane_tree")
    bm.to_mesh(me)
    bm.free()
    for nm in ("plane_tree_trunk", "plane_tree_branches", "plane_tree_leaves"):
        me.materials.append(bpy.data.materials.new(nm))
    ob = bpy.data.objects.new("plane_tree", me)
    bpy.context.scene.collection.objects.link(ob)
    return ob, len(chains), wood_faces, cards, len(twig_nodes)


cover, mean_rgb = twig_atlas()
shutil.copyfile(BARK, os.path.join(TEXDIR, "plane_tree_bark_diff_1k.png"))
bpy.ops.wm.read_factory_settings(use_empty=True)
pos, par, kids, rad, iters, left = grow()
ob, nchains, wood_faces, cards, twig_nodes = build_tree(pos, par, kids, rad)
bpy.ops.object.select_all(action="DESELECT")
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "plane_tree.fbx"), use_selection=True,
                         mesh_smooth_type="OFF", path_mode="STRIP")
zs = [p.z for p in pos]
stats = {"seed": SEED, "twigAtlasCover": round(cover, 3), "twigMeanSRGB": [round(c) for c in mean_rgb],
         "nodes": len(pos), "iterations": iters, "attractorsLeft": left, "chains": nchains,
         "woodQuads": wood_faces, "twigNodes": twig_nodes, "cards": cards,
         "baseRadius": round(rad[0], 3), "tipRadius": round(min(rad), 4), "heightM": round(max(zs), 2),
         "crownRadiusM": round(max(math.hypot(p.x, p.y) for p in pos), 2)}
with open(os.path.join(OUT, "plane_stats.json"), "w", encoding="utf-8") as f:
    json.dump(stats, f, indent=2)
print("PLANE", json.dumps(stats))
