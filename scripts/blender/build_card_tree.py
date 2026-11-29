"""Build LOD0-2 of a dense CC0 tree as baked leaf-group cards plus reduced wood.

blender -b --factory-startup -P build_card_tree.py -- <src.fbx> <tex_dir> <out_dir> [target_height_m] [species]

species: "jacaranda" (Poly Haven jacaranda_tree, default) or "plane" (build_plane_tree.py output, whose
leaves are already one twig card each, so LOD0 keeps all of them at their own size).

Steps
1. Split the source mesh by material (trunk / branches / leaves), ground it, scale to the target height.
2. Find leaf clusters (loose parts) and group them on a voxel grid per LOD (cell size per LOD).
3. Render 16 representative groups per LOD from outside (albedo + alpha, unlit) into a 4x4 atlas.
4. Place two crossed cards per group facing outward from the canopy centre; normals point outward
   (spherical canopy normals) so the cards light like a volume. Groups in the upper half of the crown
   also get one flat card seen from above (tiles 8..15), so the crown stays full from the air.
5. Keep the largest branch parts and decimate wood to the LOD budget.
6. Export park/street tree FBX (*_LOD0.._LOD2), atlases, stats and source-vs-LOD renders.
"""
import json
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Vector, Matrix

args = sys.argv[sys.argv.index("--") + 1:]
SRC, TEX, OUT = args[0], args[1], args[2]
TARGET_H = float(args[3]) if len(args) > 3 else 12.0
SPECIES = {
    "jacaranda": {"name": "street_tree_jacaranda", "lod0_keep": 0.3,
                  "leaf_diff": "textures/jacaranda_tree_leaves_diff_1k.png",
                  "leaf_alpha": "textures/jacaranda_tree_leaves_alpha_1k.png",
                  "trunk_diff": "textures/jacaranda_tree_trunk_diff_1k.png",
                  "branch_diff": "textures/jacaranda_tree_branches_diff_1k.png"},
    "plane": {"name": "street_tree_plane", "lod0_keep": 1.0,
              "leaf_diff": "textures/plane_tree_leaves_diff_1k.png",
              "leaf_alpha": "textures/plane_tree_leaves_alpha_1k.png",
              "trunk_diff": "textures/plane_tree_bark_diff_1k.png",
              "branch_diff": "textures/plane_tree_bark_diff_1k.png"},
}
SP = SPECIES[args[4] if len(args) > 4 else "jacaranda"]
NAME = SP["name"]
os.makedirs(OUT, exist_ok=True)

# lod, voxel cell (m, at target scale), cards per group, trunk tris, branch parts kept, branch tris, tile px
LODS = [
    ("LOD0", "fronds", SP["lod0_keep"], 1800, 260, 5000, 0),  # jacaranda: keep 30% of the fronds, shell-weighted
    ("LOD1", 2.6, 2, 500, 50, 900, 256),  # two tilted outward cards per group
    ("LOD2", 5.0, 1, 120, 0, 0, 128),
]
TILES = 16
rng = random.Random(7)


def tris(ob):
    ob.data.calc_loop_triangles()
    return len(ob.data.loop_triangles)


def img(name):
    return bpy.data.images.load(os.path.join(TEX, name))


# ---------- load and split ----------
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SRC)
src = [o for o in bpy.context.scene.objects if o.type == "MESH"][0]
bpy.context.view_layer.objects.active = src
src.select_set(True)
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.separate(type="MATERIAL")
bpy.ops.object.mode_set(mode="OBJECT")
parts = {}
for o in bpy.context.scene.objects:
    if o.type == "MESH":
        key = o.data.materials[0].name.split("_")[-1]  # branches / trunk / leaves
        o.name = key
        parts[key] = o

zmin = min(v.co.z for o in parts.values() for v in o.data.vertices)
zmax = max(v.co.z for o in parts.values() for v in o.data.vertices)
trunk_base = [v.co for v in parts["trunk"].data.vertices if v.co.z < zmin + 0.3]
cx = sum(v.x for v in trunk_base) / len(trunk_base)
cy = sum(v.y for v in trunk_base) / len(trunk_base)
s = TARGET_H / (zmax - zmin)
M = Matrix.Scale(s, 4) @ Matrix.Translation(Vector((-cx, -cy, -zmin)))
for o in parts.values():
    o.data.transform(M)
# The source wood is split per face (seams), so collapse decimation cannot reduce it. Weld it first.
for k in ("trunk", "branches"):
    wbm = bmesh.new()
    wbm.from_mesh(parts[k].data)
    bmesh.ops.remove_doubles(wbm, verts=wbm.verts, dist=0.0005)
    wbm.to_mesh(parts[k].data)
    wbm.free()
src_tris = {k: tris(o) for k, o in parts.items()}


# ---------- materials ----------
def leaf_unlit_material():
    m = bpy.data.materials.new("leaf_unlit")
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    trans = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    diff = nt.nodes.new("ShaderNodeTexImage")
    diff.image = img(SP["leaf_diff"])
    alpha = nt.nodes.new("ShaderNodeTexImage")
    alpha.image = img(SP["leaf_alpha"])
    alpha.image.colorspace_settings.name = "Non-Color"
    nt.links.new(diff.outputs["Color"], emit.inputs["Color"])
    nt.links.new(alpha.outputs["Color"], mix.inputs["Fac"])
    nt.links.new(trans.outputs[0], mix.inputs[1])
    nt.links.new(emit.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    m.surface_render_method = "DITHERED"
    return m


def lit_material(name, diff_name, alpha_name=None, transmission=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    d = nt.nodes.new("ShaderNodeTexImage")
    d.image = bpy.data.images.load(diff_name) if os.path.isabs(diff_name) else img(diff_name)
    nt.links.new(d.outputs["Color"], bsdf.inputs["Base Color"])
    if alpha_name == "self":
        nt.links.new(d.outputs["Alpha"], bsdf.inputs["Alpha"])
    elif alpha_name:
        a = nt.nodes.new("ShaderNodeTexImage")
        a.image = img(alpha_name)
        a.image.colorspace_settings.name = "Non-Color"
        nt.links.new(a.outputs["Color"], bsdf.inputs["Alpha"])
    bsdf.inputs["Roughness"].default_value = 0.75
    if transmission and "Transmission Weight" in bsdf.inputs:
        bsdf.inputs["Transmission Weight"].default_value = transmission
    m.surface_render_method = "DITHERED"
    return m


mat_trunk = lit_material("bark", SP["trunk_diff"])
mat_branch = lit_material("branch", SP["branch_diff"])
mat_leaf_src = lit_material("leaf_src", SP["leaf_diff"], SP["leaf_alpha"], transmission=0.1)
for k, m in (("trunk", mat_trunk), ("branches", mat_branch), ("leaves", mat_leaf_src)):
    parts[k].data.materials.clear()
    parts[k].data.materials.append(m)

# ---------- leaf clusters ----------
leaves = parts["leaves"]
bm = bmesh.new()
bm.from_mesh(leaves.data)
bm.faces.ensure_lookup_table()
seen = [False] * len(bm.faces)
clusters = []  # (centroid, [face indices])
for f in bm.faces:
    if seen[f.index]:
        continue
    stack, idx = [f], []
    seen[f.index] = True
    while stack:
        cur = stack.pop()
        idx.append(cur.index)
        for e in cur.edges:
            for nf in e.link_faces:
                if not seen[nf.index]:
                    seen[nf.index] = True
                    stack.append(nf)
    c = Vector()
    for i in idx:
        c += bm.faces[i].calc_center_median()
    c /= len(idx)
    r = max((v.co - c).length for i in idx for v in bm.faces[i].verts)
    clusters.append((c, idx, r))
canopy_c = sum((c[0] for c in clusters), Vector()) / len(clusters)


def group(cell):
    g = {}
    for ci, (c, _, _) in enumerate(clusters):
        key = (math.floor(c.x / cell), math.floor(c.y / cell), math.floor(c.z / cell))
        g.setdefault(key, []).append(ci)
    out = []
    for members in g.values():
        if len(members) < 2:
            continue
        cen = sum((clusters[m][0] for m in members), Vector()) / len(members)
        out.append((cen, members))
    return out


def frame(cen, members, axes):
    """Square that encloses the group's clusters seen along axes (d, right, vup): (centre, half size)."""
    d, right, vup = axes
    xs = [((clusters[m][0] - cen).dot(right), clusters[m][2]) for m in members]
    ys = [((clusters[m][0] - cen).dot(vup), clusters[m][2]) for m in members]
    x0, x1 = min(x - r for x, r in xs), max(x + r for x, r in xs)
    y0, y1 = min(y - r for y, r in ys), max(y + r for y, r in ys)
    return cen + right * ((x0 + x1) / 2) + vup * ((y0 + y1) / 2), max(x1 - x0, y1 - y0) / 2 * 1.04


def group_object(members, name):
    """Make a temporary mesh with only the faces of the given clusters."""
    gbm = bmesh.new()
    vmap = {}
    for m in members:
        for fi in clusters[m][1]:
            f = bm.faces[fi]
            vs = []
            for v in f.verts:
                if v.index not in vmap:
                    vmap[v.index] = gbm.verts.new(v.co)
                vs.append(vmap[v.index])
            try:
                nf = gbm.faces.new(vs)
            except ValueError:
                continue
            uv_src = bm.loops.layers.uv.active
            uv_dst = gbm.loops.layers.uv.verify()
            for l_src, l_dst in zip(f.loops, nf.loops):
                l_dst[uv_dst].uv = l_src[uv_src].uv
    me = bpy.data.meshes.new(name)
    gbm.to_mesh(me)
    gbm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


# ---------- tile renders ----------
scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.film_transparent = True
scene.eevee.taa_render_samples = 32
scene.view_settings.view_transform = "Standard"
world = bpy.data.worlds.new("w")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.0
scene.world = world
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
cam.data.type = "ORTHO"
scene.collection.objects.link(cam)
scene.camera = cam
leaf_unlit = leaf_unlit_material()


def outward(cen):
    d = cen - canopy_c
    d.z *= 0.6
    return d.normalized() if d.length > 1e-3 else Vector((0, 0, 1))


def basis(cen):
    d = outward(cen)
    up = Vector((0, 0, 1)) if abs(d.z) < 0.95 else Vector((1, 0, 0))
    right = d.cross(up).normalized()
    return d, right, d.cross(right).normalized()  # right-handed: right x vup = d (camera +Z)


def basis_over(yaw):
    """Seen from above (the dive and the drone look down on the town): the card lies flat and faces up."""
    d = Vector((0, 0, 1))
    right = Vector((math.cos(yaw), math.sin(yaw), 0))
    return d, right, d.cross(right).normalized()


def upper(groups):
    return [g for g in groups if g[0].z > canopy_c.z]


def basis_under(yaw):
    """Seen from below (street level looking up): the card lies flat and faces down."""
    d = Vector((0, 0, -1))
    right = Vector((math.cos(yaw), math.sin(yaw), 0))
    return d, right, d.cross(right).normalized()


HALF = TILES // 2  # tiles 0..7 seen from outside, 8..15 seen from above (upper groups)


def render_atlas(groups, lod, px):
    for o in list(parts.values()) + list(lod_objs.values()):
        o.hide_render = True
    dense = sorted(groups, key=lambda g: len(g[1]), reverse=True)[:HALF]
    tops = sorted(upper(groups), key=lambda g: len(g[1]), reverse=True)[:HALF]
    tiles = []
    for t in range(min(TILES, HALF + len(tops))):
        cen, members = dense[t % len(dense)] if t < HALF else tops[t - HALF]
        ob = group_object(members, f"tile_{lod}_{t}")
        ob.data.materials.append(leaf_unlit)
        d, right, vup = basis(cen) if t < HALF else basis_over(0.0)
        cen, rad = frame(cen, members, (d, right, vup))
        cam.location = cen + d * (rad * 4 + 2)
        cam.rotation_euler = Matrix((right, vup, d)).transposed().to_euler()
        cam.data.ortho_scale = rad * 2.0
        scene.render.resolution_x = scene.render.resolution_y = px
        path = os.path.join(OUT, f"tile_{lod}_{t:02d}.png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        bpy.data.objects.remove(ob, do_unlink=True)
        tiles.append(path)
    # 4x4 atlas
    n = 4
    atlas = bpy.data.images.new(f"{NAME}_{lod}_leafcards", px * n, px * n, alpha=True)
    buf = [0.0] * (px * n * px * n * 4)
    for t, p in enumerate(tiles):
        im = bpy.data.images.load(p)
        pix = list(im.pixels)
        tx, ty = t % n, t // n
        for y in range(px):
            row = (ty * px + y) * px * n + tx * px
            buf[row * 4:(row + px) * 4] = pix[y * px * 4:(y + 1) * px * 4]
        bpy.data.images.remove(im)
        os.remove(p)
    atlas.pixels = buf
    apath = os.path.join(OUT, f"{NAME}_{lod}_leafcards.png")
    atlas.filepath_raw = apath
    atlas.file_format = "PNG"
    atlas.save()
    return apath, len(tiles)


def card_mesh(groups, cards_per_group, ntiles, name):
    cbm = bmesh.new()
    uv = cbm.loops.layers.uv.verify()
    nrm = []
    tops = {id(g) for g in upper(groups)}
    for g in groups:
        gcen, members = g
        # outward cards (tiles seen from outside), plus one flat card on top for upper groups (tiles seen from
        # above). Round 4 tried flat cards under the groups; they read as slabs from the side, so only the top.
        over_card = id(g) in tops and ntiles > HALF
        for k in range(cards_per_group + (1 if over_card else 0)):
            over = k == cards_per_group
            axes = basis_over(rng.uniform(0, math.tau)) if over else basis(gcen)
            cen, rad = frame(gcen, members, axes)
            d, right, vup = axes
            t = (HALF + rng.randrange(ntiles - HALF)) if over else rng.randrange(min(HALF, ntiles))
            u0, v0 = (t % 4) / 4.0, (t // 4) / 4.0
            spin = Matrix.Rotation(rng.uniform(-0.5, 0.5), 3, d)
            tilt = Matrix.Rotation((0.45 if k % 2 else -0.45) * (1 if cards_per_group > 1 and not over else 0), 3, spin @ vup)
            r, u = tilt @ spin @ right * rad, tilt @ spin @ vup * rad
            vs = [cbm.verts.new(cen - r - u), cbm.verts.new(cen + r - u),
                  cbm.verts.new(cen + r + u), cbm.verts.new(cen - r + u)]
            f = cbm.faces.new(vs)
            for l, (a, b) in zip(f.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
                l[uv].uv = (u0 + a * 0.25, v0 + b * 0.25)
            nrm.extend([outward(v.co) for v in vs])
    me = bpy.data.meshes.new(name)
    cbm.to_mesh(me)
    cbm.free()
    me.normals_split_custom_set_from_vertices([n for n in nrm])
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob


FRONDS_PER_LOD0 = None


def frond_mesh(keep, grow, name):
    """Each source leaf cluster is a frond sheet with an alpha mask. Replace kept fronds by one quad that
    carries the frond's own UV rectangle (fit P = A*uv + b by least squares), grown about its centre."""
    import numpy as np
    uvl = bm.loops.layers.uv.active
    fbm = bmesh.new()
    fuv = fbm.loops.layers.uv.verify()
    nrm = []
    frng = random.Random(23)
    kept = 0
    # Street level sees the crown's shell: keep outer fronds more often than inner ones (mean stays keep).
    shell = [(c - canopy_c) * Vector((1.0, 1.0, 1.6)) for c, _, _ in clusters]
    rmax = max(v.length for v in shell)
    weight = [0.4 + 1.2 * (v.length / rmax) for v in shell]
    wmean = sum(weight) / len(weight)
    for (c, idx, r), w in zip(clusters, weight):
        if keep < 1.0 and frng.random() >= keep * w / wmean:
            continue
        P, U = [], []
        for fi in idx:
            for l in bm.faces[fi].loops:
                P.append(tuple(l.vert.co))
                U.append((l[uvl].uv.x, l[uvl].uv.y, 1.0))
        P, U = np.array(P), np.array(U)
        if len(P) < 4:
            continue
        coef, *_ = np.linalg.lstsq(U, P, rcond=None)  # 3x3: rows u, v, 1
        u0, v0 = U[:, 0].min(), U[:, 1].min()
        u1, v1 = U[:, 0].max(), U[:, 1].max()
        corners = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
        pts = [Vector(np.array([u, v, 1.0]) @ coef) for u, v in corners]
        ctr = sum(pts, Vector()) / 4
        vs = [fbm.verts.new(ctr + (q - ctr) * grow) for q in pts]
        try:
            f = fbm.faces.new(vs)
        except ValueError:
            continue
        for l, uvv in zip(f.loops, corners):
            l[fuv].uv = uvv
        nrm.extend([outward(v.co) for v in vs])
        kept += 1
    me = bpy.data.meshes.new(name)
    fbm.to_mesh(me)
    fbm.free()
    me.normals_split_custom_set_from_vertices(nrm)
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob, kept


def wood(lod, wood_ratio, branch_keep, branch_tris):
    objs = []
    t = parts["trunk"].copy()
    t.data = parts["trunk"].data.copy()
    scene.collection.objects.link(t)
    mod = t.modifiers.new("d", "DECIMATE")
    mod.ratio = min(1.0, wood_ratio / max(1, src_tris["trunk"]))
    bpy.context.view_layer.objects.active = t
    bpy.ops.object.modifier_apply(modifier=mod.name)
    objs.append(t)
    if branch_keep > 0:
        b = parts["branches"].copy()
        b.data = parts["branches"].data.copy()
        scene.collection.objects.link(b)
        bbm = bmesh.new()
        bbm.from_mesh(b.data)
        bbm.faces.ensure_lookup_table()
        seen_b = [False] * len(bbm.faces)
        bparts = []
        for f in bbm.faces:
            if seen_b[f.index]:
                continue
            stack, part = [f], []
            seen_b[f.index] = True
            while stack:
                cur = stack.pop()
                part.append(cur)
                for e in cur.edges:
                    for nf in e.link_faces:
                        if not seen_b[nf.index]:
                            seen_b[nf.index] = True
                            stack.append(nf)
            bparts.append(part)
        bparts.sort(key=lambda p: sum(x.calc_area() for x in p), reverse=True)
        keep = min(len(bparts), branch_keep)
        bmesh.ops.delete(bbm, geom=[x for p in bparts[keep:] for x in p], context="FACES")
        # Collapse decimation stalls on the fine twig tubes (about 67k tris floor). Drop the smallest
        # faces first (the thin twigs hidden inside the leaf cards), then decimate what is left.
        faces = sorted(bbm.faces, key=lambda x: x.calc_area(), reverse=True)
        if len(faces) > branch_tris * 3:
            bmesh.ops.delete(bbm, geom=faces[branch_tris * 3:], context="FACES")
        bmesh.ops.delete(bbm, geom=[v for v in bbm.verts if not v.link_faces], context="VERTS")
        bbm.to_mesh(b.data)
        bbm.free()
        mod = b.modifiers.new("d", "DECIMATE")
        b.data.calc_loop_triangles()
        mod.ratio = min(1.0, branch_tris / max(1, len(b.data.loop_triangles)))
        bpy.context.view_layer.objects.active = b
        bpy.ops.object.modifier_apply(modifier=mod.name)
        objs.append(b)
    return objs


lod_objs = {}
stats = {"source": src_tris, "heightM": TARGET_H, "scale": round(s, 4), "leafClusters": len(clusters), "lods": {}}
for lod, cell, cpg, wood_ratio, branch_keep, branch_tris, px in LODS:
    if cell == "fronds":
        cards, kept = frond_mesh(cpg, 1.0 / math.sqrt(cpg) ** 0.6, f"fronds_{lod}")
        cards.data.materials.append(mat_leaf_src)
        groups, apath = [None] * kept, os.path.basename(SP["leaf_diff"]) + " (source RGBA)"
    else:
        groups = group(cell)
        apath, ntiles = render_atlas(groups, lod, px)
        leaf_mat = lit_material(f"{NAME}_{lod}_leafcards", apath, alpha_name="self", transmission=0.15)
        cards = card_mesh(groups, cpg, ntiles, f"cards_{lod}")
        cards.data.materials.append(leaf_mat)
    objs = [cards] + wood(lod, wood_ratio, branch_keep, branch_tris)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = cards
    bpy.ops.object.join()
    j = bpy.context.view_layer.objects.active
    j.name = f"{NAME}_{lod}"
    lod_objs[lod] = j
    stats["lods"][lod] = {"tris": tris(j), "groups": len(groups), "cell": cell, "atlas": os.path.basename(apath)}

# ---------- export ----------
for o in parts.values():
    o.hide_set(True)
bpy.ops.object.select_all(action="DESELECT")
for o in lod_objs.values():
    o.select_set(True)
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, f"{NAME}.fbx"), use_selection=True,
                         apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y",
                         mesh_smooth_type="OFF", use_custom_props=False, path_mode="STRIP")

# ---------- comparison renders (lit) ----------
scene.render.film_transparent = False
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.62, 0.72, 0.85, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.9
sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
sun.data.energy = 3.5
sun.rotation_euler = (math.radians(50), 0, math.radians(35))
scene.collection.objects.link(sun)
gme = bpy.data.meshes.new("g")
gbm = bmesh.new()
bmesh.ops.create_grid(gbm, x_segments=1, y_segments=1, size=200)
gbm.to_mesh(gme)
gm = bpy.data.materials.new("gm")
gm.use_nodes = True
gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.25, 0.32, 0.16, 1)
gme.materials.append(gm)
scene.collection.objects.link(bpy.data.objects.new("ground", gme))
cam.data.type = "PERSP"
cam.data.lens = 50
scene.render.resolution_x = scene.render.resolution_y = 640
for o in parts.values():
    o.hide_set(False)


def show(objs):
    for o in list(parts.values()) + list(lod_objs.values()):
        o.hide_render = o not in objs


views = (("street", 0.0, "LOD0"), ("near", 18.0, "LOD0"), ("mid", 45.0, "LOD1"), ("far", 110.0, "LOD2"),
         ("air-mid", 160.0, "LOD1"), ("air-far", 320.0, "LOD2"))
for label, dist, lod in views:
    tgt = Vector((0, 0, TARGET_H * 0.5))
    cam.location = tgt + Vector((dist * 0.94, -dist * 0.34, dist * 0.06))
    if label.startswith("air"):  # the dive and drone views look down about 35 degrees on the town
        cam.location = tgt + Vector((0.77, -0.28, 0.57)) * dist
        cam.data.lens = 50 * dist / 45.0  # keep the tree about as large on screen as in the mid view
    if label == "street":  # standing on the pavement 8 m away, eye height 1.7 m
        tgt = Vector((0, 0, TARGET_H * 0.55))
        cam.location = Vector((7.4, -3.0, 1.7))
    cam.rotation_euler = (tgt - cam.location).to_track_quat("-Z", "Y").to_euler()
    if not label.startswith("air"):
        cam.data.lens = 50
    for variant, objs in (("source", list(parts.values())), (lod, [lod_objs[lod]])):
        show(objs)
        scene.render.filepath = os.path.join(OUT, f"{label}-{variant}.png")
        bpy.ops.render.render(write_still=True)

with open(os.path.join(OUT, "stats.json"), "w", encoding="utf-8") as f:
    json.dump(stats, f, indent=2)
print("STATS", json.dumps(stats))
