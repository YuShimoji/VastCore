"""VIM-003 Greybox-First guide renderer: renders exact design-dimension clay + crisp architectural linework
at the exact target viewpoints (hero, check, aerial) from pose.json, and saves ground-truth projected corners.

    blender -b --factory-startup -t 4 -P greybox_render.py -- --spec kit_modern_hall.json --pose <kit>/pose.json --out <greybox_exp>/guides
"""
from __future__ import annotations

import json
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
opt = {argv[i][2:]: (argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith("--") else True)
       for i in range(len(argv)) if argv[i].startswith("--")}

spec = json.loads(Path(opt["spec"]).read_text("utf-8"))
pose = json.loads(Path(opt["pose"]).read_text("utf-8"))["design"]["plates"]
out = Path(opt["out"]).resolve()
out.mkdir(parents=True, exist_ok=True)

v = {**spec["design"], **spec["layout"]}
W, D, H, S, ZC, WIN, XA, X0, P = (v[k] for k in ("W", "D", "H", "S", "Zc", "win", "xa", "x0", "pitch"))
BAYS, PANEL = spec["bays"], spec["panel"]
BANDS = [0, v["z0"] - spec["jointDrop"], v["z1"] - spec["jointDrop"], H]
ROWS = [v["z0"], v["z1"]]

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


class Bag(list):
    def add(self, pts, mat):
        self.append(([tuple(map(float, q)) for q in pts], mat))

    def moved(self, f):
        return Bag(([f(q) for q in pts], m) for pts, m in self)


def wall(bag, origin, du, length, z0=0.0, z1=None, holes=()):
    z1 = float(H) if z1 is None else float(z1)
    n = max(1, round(length / PANEL))
    pw = length / n
    us = {round(i * pw, 4) for i in range(n + 1)}
    zs = {float(z0), float(z1), *[float(b) for b in BANDS if z0 < b < z1]}
    for a, b, c, d in holes:
        us |= {round(a, 4), round(c, 4)}
        zs |= {float(b), float(d)}
    us, zs = sorted(us), sorted(z for z in zs if z0 <= z <= z1)
    for a, b in zip(us, us[1:]):
        for c, d in zip(zs, zs[1:]):
            mu, mz = (a + b) / 2, (c + d) / 2
            if any(h[0] < mu < h[2] and h[1] < mz < h[3] for h in holes):
                continue
            q = [(a, c), (b, c), (b, d), (a, d)]
            bag.add([(origin[0] + du[0] * s, origin[1] + du[1] * s, z) for s, z in q], "Clay")


def window_part():
    b = Bag()
    w, t, proud, deep, fr = WIN, 0.10, 0.03, 0.34, 0.07
    def ring(o, i, y, yi=None):
        yi = y if yi is None else yi
        a = [(o, y, o), (w - o, y, o), (w - o, y, w - o), (o, y, w - o)]
        bb = [(i, yi, i), (w - i, yi, i), (w - i, yi, w - i), (i, yi, w - i)]
        for k in range(4):
            m = (k + 1) % 4
            b.add([a[k], a[m], bb[m], bb[k]], "Frame")
    ring(-t, 0, -proud)
    ring(-t, -t, 0, -proud)
    ring(0, 0, -proud, deep)
    ring(0, fr, deep - 0.06)
    b.add([(fr, deep - 0.01, fr), (w - fr, deep - 0.01, fr), (w - fr, deep - 0.01, w - fr), (fr, deep - 0.01, w - fr)], "GlassGuide")
    return b


body = Bag()
turn = lambda q: (W - q[0], D - q[1], q[2])
holes = [(XA, -1, XA + S, ZC)] + [(X0 + P * i, z, X0 + P * i + WIN, z + WIN) for i in range(BAYS) for z in ROWS]
wall(body, (0, 0), (1, 0), W, holes=holes)
back = [(W - h[2], h[1], W - h[0], h[3]) for h in holes[:1]] + holes[1:]
wall(body, (W, D), (-1, 0), W, holes=back)
wall(body, (0, D), (0, -1), D)
wall(body, (W, 0), (0, 1), D)
wall(body, (XA, 0), (0, 1), D, 0.0, ZC)
wall(body, (XA + S, D), (0, -1), D, 0.0, ZC)
# Portal soffit
body.add([(XA, 0, ZC), (XA, D, ZC), (XA + S, D, ZC), (XA + S, 0, ZC)], "Clay")
# Roof flat slab
body.add([(0, 0, H), (W, 0, H), (W, D, H), (0, D, H)], "ClayRoof")

wp = window_part()
for z in ROWS:
    for i in range(BAYS):
        f = lambda q, x=X0 + P * i, z=z: (q[0] + x, q[1], q[2] + z)
        body += wp.moved(f)
        body += wp.moved(lambda q: turn(f(q)))

def make_mat(name, col, rough=0.8):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*col, 1.0)
    b.inputs["Roughness"].default_value = rough
    return m

MATS = {
    "Clay": make_mat("Clay", (0.76, 0.76, 0.75), 0.90),
    "ClayRoof": make_mat("ClayRoof", (0.58, 0.58, 0.57), 0.92),
    "Frame": make_mat("Frame", (0.14, 0.12, 0.10), 0.55),
    "GlassGuide": make_mat("GlassGuide", (0.20, 0.25, 0.30), 0.18),
    "Plaza": make_mat("Plaza", (0.83, 0.83, 0.81), 0.85),
    "EdgeLine": make_mat("EdgeLine", (0.05, 0.05, 0.05), 1.0),
}

# Build building mesh
verts, faces, slots, idx = [], [], [], []
for pts, m in body:
    base = len(verts)
    verts.extend(pts)
    faces.append(list(range(base, base + len(pts))))
    if m not in slots:
        slots.append(m)
    idx.append(slots.index(m))
me = bpy.data.meshes.new("Greybox")
me.from_pydata(verts, [], faces)
for s in slots:
    me.materials.append(MATS[s])
me.polygons.foreach_set("material_index", idx)
me.update()
ob = bpy.data.objects.new("Greybox", me)
scene.collection.objects.link(ob)

# Ground plane
g = 300
gm = bpy.data.meshes.new("Ground")
gm.from_pydata([(-g, -g, 0), (g, -g, 0), (g, g, 0), (-g, g, 0)], [], [(0, 1, 2, 3)])
gm.materials.append(MATS["Plaza"])
go = bpy.data.objects.new("Ground", gm)
scene.collection.objects.link(go)

# Thin architectural wireframe/panel-joint guide lines rendered as crisp dark tubes/ribbons
# (Avoids Freestyle quirks across Blender versions while staying pixel-exact!)
import bmesh
bm_edges = bmesh.new()
def add_line(p0, p1, r=0.035):
    v0, v1 = Vector(p0), Vector(p1)
    dv = v1 - v0
    if dv.length < 1e-4:
        return
    z_ax = dv.normalized()
    up = Vector((0, 0, 1)) if abs(z_ax.z) < 0.9 else Vector((1, 0, 0))
    x_ax = z_ax.cross(up).normalized() * r
    y_ax = z_ax.cross(x_ax).normalized() * r
    a = [bm_edges.verts.new(v0 + x_ax + y_ax), bm_edges.verts.new(v0 - x_ax + y_ax),
         bm_edges.verts.new(v0 - x_ax - y_ax), bm_edges.verts.new(v0 + x_ax - y_ax)]
    b = [bm_edges.verts.new(v1 + x_ax + y_ax), bm_edges.verts.new(v1 - x_ax + y_ax),
         bm_edges.verts.new(v1 - x_ax - y_ax), bm_edges.verts.new(v1 + x_ax - y_ax)]
    for k in range(4):
        m = (k + 1) % 4
        bm_edges.faces.new([a[k], a[m], b[m], b[k]])

# Outer silhouette edges (bold)
corners_3d = {
    "o": (0, 0, 0), "ot": (0, 0, H), "e": (W, 0, 0), "et": (W, 0, H),
    "b": (0, D, 0), "bt": (0, D, H), "eb": (W, D, 0), "ebt": (W, D, H),
    "p_bl": (XA, 0, 0), "p_br": (XA + S, 0, 0), "p_tr": (XA + S, 0, ZC), "p_tl": (XA, 0, ZC),
    "pb_bl": (XA, D, 0), "pb_br": (XA + S, D, 0), "pb_tr": (XA + S, D, ZC), "pb_tl": (XA, D, ZC),
}
for a_, b_ in [("o", "ot"), ("e", "et"), ("b", "bt"), ("eb", "ebt"),
               ("ot", "et"), ("et", "ebt"), ("ebt", "bt"), ("bt", "ot"),
               ("o", "p_bl"), ("p_br", "e"), ("o", "b"), ("e", "eb"),
               ("p_bl", "p_tl"), ("p_tl", "p_tr"), ("p_tr", "p_br"),
               ("p_bl", "pb_bl"), ("p_br", "pb_br"), ("p_tl", "pb_tl"), ("p_tr", "pb_tr")]:
    add_line(corners_3d[a_], corners_3d[b_], r=0.055)
# Subtle storey joint lines
for zj in BANDS[1:3]:
    add_line((0, -0.02, zj), (W, -0.02, zj), r=0.025)
    add_line((-0.02, 0, zj), (-0.02, D, zj), r=0.025)

em = bpy.data.meshes.new("GuideLines")
bm_edges.to_mesh(em)
bm_edges.free()
em.materials.append(MATS["EdgeLine"])
eo = bpy.data.objects.new("GuideLines", em)
scene.collection.objects.link(eo)

# Soft overcast world + sun
w = bpy.data.worlds.new("w")
scene.world = w
w.use_nodes = True
bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
bg.inputs["Color"].default_value = (0.86, 0.88, 0.90, 1.0)
bg.inputs["Strength"].default_value = 0.85
sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
scene.collection.objects.link(sun)
sun.data.energy = 0.9
sun.data.angle = 0.45
sun.matrix_world = Vector((-0.45, -0.75, 0.75)).to_track_quat("Z", "Y").to_matrix().to_4x4()

# Render with Cycles CPU (fast on simple clay box, super clean shadows & AO!)
r = scene.render
r.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 24
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 3
scene.view_settings.view_transform = "Standard"
r.image_settings.file_format = "PNG"

cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
scene.collection.objects.link(cam)
scene.camera = cam
cam.data.sensor_fit = "HORIZONTAL"
cam.data.clip_end = 3000

target_views = opt.get("views", "hero,check,aerial").split(",")
guides = {}
for name in target_views:
    q = pose[name]["camera"]
    R = np.array(q["R"])
    t = np.array(q["t"])
    sz = q["size"]
    fpx = q["focalPx"]
    cam.matrix_world = Matrix.Translation(Vector(q["eye"])) @ Matrix((R.T @ np.diag([1, -1, -1])).tolist()).to_4x4()
    cam.data.lens = fpx / sz[0] * 36.0
    r.resolution_x, r.resolution_y = sz[0], sz[1]
    out_png = out / f"whitebox_{name}.png"
    r.filepath = str(out_png)
    bpy.ops.render.render(write_still=True)

    # Save exact projected corner & window positions for direct zero-cheat measurement
    def proj(pt):
        X = R @ np.array(pt, float) + t
        return [round(float(fpx * X[0] / X[2] + sz[0] / 2.0), 2), round(float(fpx * X[1] / X[2] + sz[1] / 2.0), 2)]

    mark_keys = list(spec["marks"][name].keys())
    c_proj = {k: proj(corners_3d[k]) for k in mark_keys}
    w_proj = {}
    for j, z in enumerate(ROWS):
        for i in range(BAYS):
            w_proj[f"{i},{j}"] = [
                proj((X0 + P * i, 0, z + WIN)),
                proj((X0 + P * i + WIN, 0, z + WIN)),
                proj((X0 + P * i + WIN, 0, z)),
                proj((X0 + P * i, 0, z)),
            ]
    guides[name] = {"file": str(out_png), "camera": q, "block": c_proj, "windows": w_proj}

(out / "guide_corners.json").write_text(json.dumps(guides, indent=1), "utf-8")
print("GREYBOX DONE:", list(guides.keys()))
