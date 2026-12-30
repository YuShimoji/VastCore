"""Build one lofted monument from a recipe: body curves -> stamps -> hand sculpt -> LODs, normal maps, map heights.

blender -b --factory-startup --python-exit-code 1 -P scripts/blender/build_monument.py -- RECIPE.json --out DIR
        [--preview] [--export] [--edit] [--capture FILE.blend] [--check]

--edit     writes <id>_sculpt.blend. Sculpt the object "Sculpt" in it with any brush that keeps the vertices
           (no Dyntopo, no Remesh), and save.
--capture  stores that sculpt next to the recipe as <id>.sculpt.npz. Later builds apply it, whatever the body curves are.
--export   <id>_lod0..2.fbx, one normal map per LOD, and <id>_top.r32 (heights seen from straight above, for the map).

Recipe (metres, Z up, heights as t = 0 at the foot .. 1 at the top):
  id, heightM, sinkM
  body   width, depth   [[t, half size m], ...]     spine  [[t, x, y], ...]     twistDeg  [[t, deg], ...]
         roundness      [[t, e], ...]  2 = ellipse, 4+ = rounded box            lobes     {"n": 3, "depth": [[t, 0..0.3], ...]}
  stamps [{kind: dome | scale | rib | image, at: [u, t], sizeM: [across, along], heightM, lipM, rotateDeg,
           repeat: {nu, nt, stepT, stagger, shrink}, image, vector}]
Positions are fractions of the surface and sizes are metres, so stamps move with the body and are not stretched by it.
A negative heightM carves. "image" reads a grey height picture, or with "vector": true an EXR whose RGB is the
across / along / outward offset (a Blender VDM brush), scaled by heightM.
Sections are horizontal slices: holes, branches and arches need another route.
"""
import argparse
import json
import math
import os
import sys
import time

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

LODS = ((192, 288, 2048), (96, 128, 1024), (40, 48, 512))  # around, up, normal map px
DETAIL = (512, 768)


def curve(rows, t):
    """Shape-preserving cubic through [[t, value...], ...]: smooth, and never overshoots the given values."""
    a = np.asarray(rows, float)
    x, y = a[:, 0], a[:, 1:]
    if len(x) == 1:
        return np.repeat(y, len(t), 0)
    h = np.diff(x)[:, None]
    if (h <= 0).any():
        raise ValueError(f"t must increase: {rows}")
    d = np.diff(y, axis=0) / h
    m = np.vstack((d[:1], np.zeros((len(x) - 2, y.shape[1])), d[-1:]))
    same = d[:-1] * d[1:] > 0
    w1, w2 = 2 * h[1:] + h[:-1], h[1:] + 2 * h[:-1]
    with np.errstate(divide="ignore", invalid="ignore"):
        m[1:-1] = np.where(same, (w1 + w2) / (w1 / d[:-1] + w2 / d[1:]), 0)
    t = np.clip(t, x[0], x[-1])
    i = np.clip(np.searchsorted(x, t, "right") - 1, 0, len(x) - 2)
    s = ((t - x[i]) / h[i, 0])[:, None]
    return ((1 + 2*s) * (1-s)**2 * y[i] + s * (1-s)**2 * h[i] * m[i]
            + s*s * (3 - 2*s) * y[i+1] + s*s * (s-1) * h[i] * m[i+1])


def smooth(k):
    k = np.clip(k, 0, 1)
    return k * k * (3 - 2 * k)


def unit(a):
    return a / np.maximum(np.linalg.norm(a, axis=-1, keepdims=True), 1e-12)


def bilinear(img, x, y, wrap):
    """img[row, column, channel] at pixel coordinates."""
    h, w = img.shape[:2]
    i, j = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = (x - i)[..., None], (y - j)[..., None]
    ix = (lambda k: k % w) if wrap else (lambda k: np.clip(k, 0, w - 1))
    jy = lambda k: np.clip(k, 0, h - 1)  # noqa: E731
    return ((img[jy(j), ix(i)] * (1-fx) + img[jy(j), ix(i+1)] * fx) * (1-fy)
            + (img[jy(j+1), ix(i)] * (1-fx) + img[jy(j+1), ix(i+1)] * fx) * fy)


class Monument:
    def __init__(self, recipe, folder, sculpt=None):
        self.r, self.folder, self.sculpt = recipe, folder, sculpt
        self.images = {}
        self.stamps = [s for row in recipe.get("stamps", []) for s in self.expand(row)]

    @staticmethod
    def expand(row):
        if row["kind"] not in ("dome", "scale", "rib", "image"):
            raise ValueError("Unknown stamp: " + row["kind"])
        rep = row.get("repeat", {})
        nu, nt = rep.get("nu", 1), rep.get("nt", 1)
        for j in range(nt):
            k = 1 - rep.get("shrink", 0) * j / max(1, nt - 1)
            for i in range(nu):
                yield {**row, "at": (row["at"][0] + (i + rep.get("stagger", 0) * (j % 2)) / nu,
                                     row["at"][1] + j * rep.get("stepT", 0)),
                       "sizeM": [s * k for s in row["sizeM"]], "heightM": row["heightM"] * k,
                       "lipM": row.get("lipM", 0) * k}

    def body(self, u, t):
        """Points for the grid t x u. u runs by arc length, so columns stay evenly spaced on any section."""
        b, n = self.r["body"], 720
        a = np.arange(n + 1) * 2 * math.pi / n
        c, s = np.cos(a), np.sin(a)
        e = 2 / curve(b.get("roundness", [[0, 2]]), t)
        x = np.sign(c) * abs(c) ** e * curve(b["width"], t)
        y = np.sign(s) * abs(s) ** e * curve(b["depth"], t)
        if "lobes" in b:
            k = 1 + curve(b["lobes"]["depth"], t) * np.cos(b["lobes"]["n"] * a)
            x, y = x * k, y * k
        run = np.hypot(np.diff(x), np.diff(y)).cumsum(1)
        run = np.hstack((np.zeros((len(t), 1)), run))
        w = np.mod(u, 1)
        X, Y = np.empty((len(t), len(u))), np.empty((len(t), len(u)))
        for j in range(len(t)):
            X[j], Y[j] = np.interp(w * run[j, -1], run[j], x[j]), np.interp(w * run[j, -1], run[j], y[j])
        th = np.radians(curve(b.get("twistDeg", [[0, 0]]), t))
        c, s = np.cos(th), np.sin(th)
        spine = curve(b.get("spine", [[0, 0, 0]]), t)
        sink = self.r.get("sinkM", 0)
        z = -sink + t * (self.r["heightM"] + sink)
        return np.stack((X*c - Y*s + spine[:, :1], X*s + Y*c + spine[:, 1:], np.repeat(z[:, None], len(u), 1)), -1)

    def frame(self, u, t):
        """Across, along, outward unit vectors and metres per unit of u and t."""
        e = 2e-3
        lo, hi = np.clip(t - e, 0, 1), np.clip(t + e, 0, 1)
        pu = (self.body(u + e, t) - self.body(u - e, t)) / (2 * e)
        pt = (self.body(u, hi) - self.body(u, lo)) / (hi - lo)[:, None, None]
        out, along = unit(np.cross(pu, pt)), unit(pt)
        return (np.stack((unit(np.cross(along, out)), along, out), -2),
                np.linalg.norm(pu, axis=-1).mean(1), np.linalg.norm(pt, axis=-1).mean(1))

    def picture(self, name):
        if name not in self.images:
            img = bpy.data.images.load(os.path.join(self.folder, name))
            img.colorspace_settings.is_data = True
            self.images[name] = np.array(img.pixels[:]).reshape(img.size[1], img.size[0], img.channels)
        return self.images[name]

    def offsets(self, u, t, sculpt=True):
        """Stamps and sculpt as across / along / outward metres."""
        F, mu, mt = self.frame(u, t)
        D = np.zeros((len(t), len(u), 3))
        for s in self.stamps:
            (u0, t0), (w, h) = s["at"], (s["sizeM"][0] / 2, s["sizeM"][1] / 2)
            reach = math.hypot(w, h)
            per_u, per_t = np.interp(t0, t, mu), np.interp(t0, t, mt)
            js = np.flatnonzero(abs(t - t0) * per_t < reach)
            du = np.mod(u - u0 + .5, 1) - .5
            is_ = np.flatnonzero(abs(du) * per_u < reach)
            if not len(js) or not len(is_):
                continue
            x, y = np.meshgrid(du[is_] * per_u, (t[js] - t0) * per_t)
            a = math.radians(s.get("rotateDeg", 0))
            x, y = (x*math.cos(a) + y*math.sin(a)) / w, (y*math.cos(a) - x*math.sin(a)) / h
            d = np.zeros(x.shape + (3,))
            if s["kind"] == "image":
                img = self.picture(s["image"])
                px = bilinear(img, (x+1)/2 * (img.shape[1]-1), (y+1)/2 * (img.shape[0]-1), False)
                px = px * ((abs(x) <= 1) & (abs(y) <= 1))[..., None]
                d = px[..., :3] * s["heightM"] if s.get("vector") else d
                if not s.get("vector"):
                    d[..., 2] = px[..., 0] * s["heightM"]
            elif s["kind"] == "rib":
                d[..., 2] = smooth(1 - abs(x)) * smooth((1 - abs(y)) * 3) * s["heightM"]
            else:
                k = smooth(1 - np.hypot(x, y))
                d[..., 2] = k * s["heightM"]
                if s["kind"] == "scale":
                    d[..., 1] = -k * k * s["lipM"]
            c, q = math.cos(a), math.sin(a)
            d[..., 0], d[..., 1] = d[..., 0]*c - d[..., 1]*q, d[..., 0]*q + d[..., 1]*c
            D[np.ix_(js, is_)] += d
        if sculpt and self.sculpt is not None:
            S = self.sculpt
            U, T = np.meshgrid(np.mod(u, 1) * S.shape[1], t * (S.shape[0] - 1))
            D += bilinear(S, U, T, True)
        return D, F

    def points(self, u, t, sculpt=True):
        D, F = self.offsets(u, t, sculpt)
        return self.body(u, t) + np.einsum("jik,jikl->jil", D, F)


def axes(nu, nt):
    return np.arange(nu) / nu, np.linspace(0, 1, nt + 1)


def make(m, name, nu, nt, sculpt=True):
    P = m.points(*axes(nu, nt), sculpt)
    I = np.arange(nu * (nt + 1)).reshape(nt + 1, nu)
    R = np.roll(I, -1, 1)
    quads = np.stack((I[:-1], R[:-1], R[1:], I[1:]), -1).reshape(-1, 4)
    top = len(I) * nu
    verts = np.vstack((P.reshape(-1, 3), P[-1].mean(0), P[0].mean(0)))
    faces = quads.tolist() + [(a, b, top) for a, b in zip(I[-1], R[-1])] + [(b, a, top + 1) for a, b in zip(I[0], R[0])]
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts.tolist(), [], faces)
    u0 = np.tile(np.arange(nu) / nu, nt)
    t0 = np.repeat(np.arange(nt) / nt, nu)
    du, dt = 1 / nu, 1 / nt
    # The body fills 0..0.96 of the map height; the two caps share the strip above it.
    uv = np.stack((np.stack((u0, u0+du, u0+du, u0), 1), np.stack((t0, t0, t0+dt, t0+dt), 1) * .96), -1).reshape(-1, 2)
    k = np.arange(nu) / nu
    cap = [np.stack((np.stack((k, k+du, k+du/2), 1), np.tile([a, a, a + .015], (nu, 1))), -1).reshape(-1, 2) for a in (.965, .983)]
    me.uv_layers.new(name="UVMap").data.foreach_set("uv", np.vstack((uv, *cap)).ravel())
    me.polygons.foreach_set("use_smooth", [True] * len(faces))
    me.update()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    return o


def coords(o):
    a = np.empty(len(o.data.vertices) * 3)
    o.data.vertices.foreach_get("co", a)
    return a.reshape(-1, 3)


def capture(blend):
    """The sculpted vertices minus the surface they were built from, in that surface's own directions."""
    with bpy.data.libraries.load(blend) as (_, dst):
        dst.objects = ["Sculpt"]
    o = dst.objects[0]
    nu, nt = o["grid"]
    if len(o.data.vertices) != nu * (nt + 1) + 2:
        raise SystemExit("The vertex count changed (Dyntopo, Remesh or an edit). Undo that, then capture again.")
    rest = Monument(json.loads(o["recipe"]), o["folder"])
    u, t = axes(nu, nt)
    D, F = rest.offsets(u, t)
    delta = coords(o)[:-2].reshape(nt + 1, nu, 3) - rest.body(u, t) - np.einsum("jik,jikl->jil", D, F)
    return np.einsum("jil,jikl->jik", delta, F).astype(np.float32)


def edit(m, path):
    o = make(m, "Sculpt", *DETAIL)
    o["grid"], o["recipe"], o["folder"] = list(DETAIL), json.dumps(m.r), m.folder
    bpy.ops.wm.save_as_mainfile(filepath=path, compress=True, copy=True)
    return o


def top_heights(o, path, cell=4.0):
    """Highest surface under each cell centre, rows from south to north; NaN-free: outside is 0."""
    P = coords(o)
    lo, hi = P[:, :2].min(0), P[:, :2].max(0)
    n = np.ceil((hi - lo) / cell).astype(int)
    tree = BVHTree.FromPolygons(P.tolist(), [tuple(p.vertices) for p in o.data.polygons])
    z = np.zeros((n[1], n[0]), "<f4")
    for j in range(n[1]):
        for i in range(n[0]):
            hit = tree.ray_cast(Vector((lo[0] + (i+.5)*cell, lo[1] + (j+.5)*cell, 1e4)), Vector((0, 0, -1)))[0]
            z[j, i] = max(0, hit.z) if hit else 0
    z.tofile(path)
    return dict(file=os.path.basename(path), width=int(n[0]), height=int(n[1]), cellM=cell, originM=lo.round(3).tolist())


def cycles(samples):
    sc = bpy.context.scene
    sc.render.engine, sc.cycles.device, sc.cycles.samples = "CYCLES", "CPU", samples
    sc.render.threads_mode, sc.render.threads = "FIXED", max(1, (os.cpu_count() or 4) - 4)
    return sc


def material(name, image=None):
    mat = bpy.data.materials.new(name)
    nodes = mat.node_tree.nodes
    p = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Base Color"].default_value, p.inputs["Roughness"].default_value = (.30, .26, .215, 1), .85
    if image:
        t = nodes.new("ShaderNodeTexImage")
        t.image = image
        nodes.active = t
    return mat


def bake(high, low, px, path):
    img = bpy.data.images.new(low.name + "_n", px, px)
    img.colorspace_settings.is_data = True
    low.data.materials.clear()
    low.data.materials.append(material(low.name, img))
    for o in bpy.context.scene.objects:
        o.select_set(o in (high, low))
        o.hide_render = o not in (high, low)
    bpy.context.view_layer.objects.active = low
    cycles(1)
    reach = max(high.dimensions) * .04
    bpy.ops.object.bake(type="NORMAL", use_selected_to_active=True, cage_extrusion=reach, max_ray_distance=reach * 2,
                        margin=8)
    img.filepath_raw, img.file_format = path, "PNG"
    img.save()


def preview(o, path, height, px=(900, 1200), yaw=0):
    """Same view as the direction plates: 35 degrees down, long lens, sun from the upper left."""
    sc = cycles(20)
    sc.cycles.use_denoising = True
    for x in sc.objects:
        x.hide_render = x is not o
    o.data.materials.clear()
    o.data.materials.append(material("stone"))
    o.rotation_euler.z = math.radians(yaw)
    s = height * 12
    g = bpy.data.meshes.new("ground")
    g.from_pydata([(-s, -s, 0), (s, -s, 0), (s, s, 0), (-s, s, 0)], [], [(0, 1, 2, 3)])
    ground = bpy.data.objects.new("ground", g)
    g.materials.append(material("ground"))
    next(n for n in g.materials[0].node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (.55, .55, .54, 1)
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy, sun.data.angle, sun.rotation_euler = 3.4, .01, (math.radians(50), 0, math.radians(-55))
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    view = Vector((0, math.cos(math.radians(35)), -math.sin(math.radians(35))))
    cam.data.type, cam.data.ortho_scale, cam.data.clip_end = "ORTHO", height * 1.35, height * 30
    cam.rotation_euler = view.to_track_quat("-Z", "Y").to_euler()
    cam.location = Vector((0, 0, height * .44)) - view * height * 6
    for x in (ground, sun, cam):
        sc.collection.objects.link(x)
    sc.camera = cam
    sc.world = bpy.data.worlds.new("w")
    b = next(n for n in sc.world.node_tree.nodes if n.type == "BACKGROUND")
    b.inputs[0].default_value, b.inputs[1].default_value = (.72, .78, .86, 1), .6
    sc.render.resolution_x, sc.render.resolution_y, sc.render.filepath = *px, path
    bpy.ops.render.render(write_still=True)
    for x in (ground, sun, cam):
        bpy.data.objects.remove(x)
    o.rotation_euler.z = 0


def open_edges(o):
    count = {}
    for p in o.data.polygons:
        for e in p.edge_keys:
            count[e] = count.get(e, 0) + 1
    return sum(c != 2 for c in count.values())


def check(m, out):
    """Sculpt -> save -> capture -> change the body and the resolution: the carving must come back unchanged."""
    path = os.path.join(out, m.r["id"] + "_check.blend")
    bare = Monument(m.r, m.folder)
    o = edit(bare, path)
    nu, nt = DETAIL
    u, t = axes(nu, nt)
    U, T = np.meshgrid(u, t)
    k = np.exp(-((U - .3) / .05) ** 2 - ((T - .45) / .04) ** 2)[..., None]
    want = k * np.array([6.0, -9.0, 14.0])  # metres across, along, outward: a pulled, drooping lump
    _, F = bare.frame(u, t)[0], bare.frame(u, t)[0]
    P = coords(o)
    P[:-2] += np.einsum("jik,jikl->jil", want, F).reshape(-1, 3)
    o.data.vertices.foreach_set("co", P.ravel())
    bpy.ops.wm.save_as_mainfile(filepath=path, compress=True, copy=True)
    got = capture(path)
    r = json.loads(json.dumps(m.r))
    r["body"]["twistDeg"] = [[0, 0], [1, -70]]
    r["body"]["width"] = [[a, b * 1.3] for a, b in r["body"]["width"]]
    moved = Monument(r, m.folder, got)
    u2, t2 = axes(200, 300)
    D1, F2 = moved.offsets(u2, t2)
    D0, _ = moved.offsets(u2, t2, False)
    U, T = np.meshgrid(u2, t2)
    k = np.exp(-((U - .3) / .05) ** 2 - ((T - .45) / .04) ** 2)[..., None]
    os.remove(path)
    res = dict(captureErrorM=float(abs(got - want).max()),
               followErrorM=float(abs(D1 - D0 - k * np.array([6.0, -9.0, 14.0])).max()),
               openEdges=[open_edges(make(m, f"c{i}", a, b)) for i, (a, b, _) in enumerate(LODS)])
    if res["captureErrorM"] > .01 or res["followErrorM"] > .2 or any(res["openEdges"]):
        raise SystemExit(f"CHECK FAILED {res}")
    return res


def main():
    a = argparse.ArgumentParser()
    a.add_argument("recipe")
    a.add_argument("--out", required=True)
    a.add_argument("--capture")
    a.add_argument("--yaw", type=float, default=0)
    for f in ("preview", "export", "edit", "check"):
        a.add_argument("--" + f, action="store_true")
    a = a.parse_args(sys.argv[sys.argv.index("--") + 1:])
    start = time.time()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    with open(a.recipe, encoding="utf-8") as f:
        r = json.load(f)
    folder = os.path.dirname(os.path.abspath(a.recipe))
    store = os.path.join(folder, r["id"] + ".sculpt.npz")
    if a.capture:
        np.savez_compressed(store, delta=capture(a.capture))
    m = Monument(r, folder, np.load(store)["delta"].astype(float) if os.path.exists(store) else None)
    os.makedirs(a.out, exist_ok=True)
    at = lambda s: os.path.join(os.path.abspath(a.out), r["id"] + s)  # noqa: E731
    report = dict(id=r["id"], stamps=len(m.stamps), sculpt=m.sculpt is not None)
    if a.check:
        report["check"] = check(m, os.path.abspath(a.out))
    if a.edit:
        edit(m, at("_sculpt.blend"))
    if a.preview or a.export:
        high = make(m, r["id"] + "_detail", *DETAIL)
        n = np.empty(len(high.data.polygons) * 3)
        high.data.polygons.foreach_get("normal", n)
        area = np.empty(len(high.data.polygons))
        high.data.polygons.foreach_get("area", area)
        body = slice(0, DETAIL[0] * DETAIL[1])
        report["overhangShare"] = round(float(area[body][n.reshape(-1, 3)[body, 2] < -.2].sum() / area[body].sum()), 4)
        report["sizeM"] = [round(v, 1) for v in high.dimensions]
    if a.export:
        report["lods"] = []
        for i, (nu, nt, px) in enumerate(LODS):
            low = make(m, f"{r['id']}_lod{i}", nu, nt)
            bake(high, low, px, at(f"_lod{i}_n.png"))
            for o in bpy.context.scene.objects:
                o.select_set(o is low)
            low.data.materials.clear()
            low.data.materials.append(bpy.data.materials.get("monument") or material("monument"))
            bpy.ops.export_scene.fbx(filepath=at(f"_lod{i}.fbx"), use_selection=True, use_tspace=True, bake_anim=False,
                                     axis_forward="-Z", axis_up="Y", apply_scale_options="FBX_SCALE_ALL")
            low.data.calc_loop_triangles()
            report["lods"].append(len(low.data.loop_triangles))
            if i == 0:
                report["top"] = top_heights(low, at("_top.r32"))
    if a.preview:
        preview(high, at("_preview.png"), r["heightM"], yaw=a.yaw)
    report["seconds"] = round(time.time() - start, 1)
    with open(at("_report.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, indent=1)
    print("REPORT", json.dumps(report))


if __name__ == "__main__":
    main()
