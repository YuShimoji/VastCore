"""VIM-003 parts kit: a block with a portal and window rows, built from its design dimensions -> meshes, 3 LODs, FBX, check renders.

    blender -b --factory-startup -t 4 -P kit_build.py -- --spec kit_modern_hall.json --out <kit> [--fbx] [--views hero,close] [--old <modern_hall>]

Nothing is estimated from pictures here. Axes as in solve.py: metres, Z up, front wall on y=0 looking to -y. Wall quads are cut at the panel
joints and at the openings, and every panel takes one cell of the atlas of kit_texture.py.
LOD0 = whole window part (trim, reveal, frame, glass, room, lights); LOD1 = trim, reveal, closed glass; LOD2 = uncut wall with flat windows on it.
Objects L<n>_body, L<n>_glassF, L<n>_glassB: front and back glass are apart so that each side takes its own reflection probe.
"""
import json
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
opt = {argv[i][2:]: (argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith("--") else True) for i in range(len(argv)) if argv[i].startswith("--")}
spec = json.loads(Path(opt["spec"]).read_text("utf-8")); ident = spec["id"]; out = Path(opt["out"]).resolve(); tex = out / "model"
v = {**spec["design"], **spec["layout"]}; W, D, H, S, ZC, WIN, XA, X0, P = (v[k] for k in ("W", "D", "H", "S", "Zc", "win", "xa", "x0", "pitch"))
BAYS, PANEL, NC = spec["bays"], spec["panel"], len(spec["texture"]["cols"]) - 1
BANDS = [0, v["z0"] - spec["jointDrop"], v["z1"] - spec["jointDrop"], H]; ROWS = [v["z0"], v["z1"]]
PAR, CAP = 0.9, 0.45  # roof upstand, its width

bpy.ops.wm.read_factory_settings(use_empty=True); scene = bpy.context.scene


class Bag(list):
    """quads: (4 points, uv of the 4 points, material)"""
    def add(self, pts, mat, uv=None):
        self.append(([tuple(map(float, q)) for q in pts], uv or [(q[0], q[1]) for q in pts], mat))

    def moved(self, f):
        return Bag((([f(q) for q in pts], uv, m) for pts, uv, m in self))


def cell_uv(col, u, z, row):
    e = .0012  # stay half a texel inside the cell
    return ((col + min(max(u, e), 1 - e)) / NC, min(max(z / H, BANDS[row] / H + e), BANDS[row + 1] / H - e))


def wall(bag, origin, du, length, seed, z0=0., z1=None, holes=(), cut=True):
    """vertical wall from origin along du (outside is on the right of du seen from above), panels of PANEL m, holes (u0, z0, u1, z1)"""
    z1 = H if z1 is None else z1; n = max(1, round(length / PANEL)); pw = length / n
    us = {round(i * pw, 4) for i in range(n + 1)}; zs = {z0, z1, *[b for b in BANDS if z0 < b < z1]}
    for a, b, c, d in holes:
        us |= {round(a, 4), round(c, 4)}; zs |= {b, d}
    us, zs = sorted(us), sorted(z for z in zs if z0 <= z <= z1)
    for a, b in zip(us, us[1:]):
        for c, d in zip(zs, zs[1:]):
            mu, mz = (a + b) / 2, (c + d) / 2
            if any(h[0] < mu < h[2] and h[1] < mz < h[3] for h in holes):
                continue
            i = int(mu / pw); row = next(r for r in range(3) if mz < BANDS[r + 1]); col = (i * 3 + row * 2 + seed + (i // NC)) % NC
            q = [(a, c), (b, c), (b, d), (a, d)]
            bag.add([(origin[0] + du[0] * s, origin[1] + du[1] * s, z) for s, z in q], "Wall", [cell_uv(col, (s - i * pw) / pw, z, row) for s, z in q])


def slab(bag, x0, x1, y0, y1, z, seed):
    """soffit, seen from below: 4 m panels with the lowest storey's concrete"""
    nx, ny = round((x1 - x0) / PANEL), round((y1 - y0) / PANEL)
    for i in range(nx):
        for j in range(ny):
            a, b, c, d = (x0 + (x1 - x0) * i / nx, x0 + (x1 - x0) * (i + 1) / nx, y0 + (y1 - y0) * j / ny, y0 + (y1 - y0) * (j + 1) / ny)
            col = (i * 2 + j * 3 + seed) % NC
            bag.add([(a, c, z), (a, d, z), (b, d, z), (b, c, z)], "Wall", [cell_uv(col, s, t * 4 + 6.6, 0) for s, t in ((0, 0), (0, 1), (1, 1), (1, 0))])


def window(level):
    """one window part, opening WIN x WIN, lower left corner of the opening at the origin"""
    body, glass = Bag(), Bag(); w = WIN; t, proud, deep, fr = .10, .03, .34, .07
    def ring(o, i, y, yi=None):  # frame between square o and square i (offsets from the opening edge), facing -y when flat
        yi = y if yi is None else yi; a = [(o, y, o), (w - o, y, o), (w - o, y, w - o), (o, y, w - o)]; b = [(i, yi, i), (w - i, yi, i), (w - i, yi, w - i), (i, yi, w - i)]
        for k in range(4):
            m = (k + 1) % 4; body.add([a[k], a[m], b[m], b[k]], "Bronze")
    if level == 2:
        ring(-t, fr, -.05); glass.add([(fr, -.05, fr), (w - fr, -.05, fr), (w - fr, -.05, w - fr), (fr, -.05, w - fr)], "GlassFar"); return body, glass
    ring(-t, 0, -proud); ring(-t, -t, 0, -proud)      # trim and its outer edge
    ring(0, 0, -proud, deep)                         # bronze reveal
    if level == 0:
        ring(0, fr, deep - .06); ring(fr, fr, deep - .06, deep)
    g = fr if level == 0 else 0; glass.add([(g, deep - .01, g), (w - g, deep - .01, g), (w - g, deep - .01, w - g), (g, deep - .01, w - g)], "Glass" if level == 0 else "GlassFar")
    if level == 0:
        e, dp, lo, hi, y = 1.2, 7., -.5, w + .5, deep + .02
        body.add([(-e, y, lo), (w + e, y, lo), (w + e, dp, lo), (-e, dp, lo)], "RoomFloor")
        body.add([(-e, y, hi), (-e, dp, hi), (w + e, dp, hi), (w + e, y, hi)], "Room"); body.add([(-e, dp, lo), (w + e, dp, lo), (w + e, dp, hi), (-e, dp, hi)], "Room")
        body.add([(-e, y, lo), (-e, dp, lo), (-e, dp, hi), (-e, y, hi)], "Room"); body.add([(w + e, y, lo), (w + e, y, hi), (w + e, dp, hi), (w + e, dp, lo)], "Room")
        for x in (1.0, w - 1.0):
            body.add([(x - .06, 2.2, hi - .05), (x - .06, 5.8, hi - .05), (x + .06, 5.8, hi - .05), (x + .06, 2.2, hi - .05)], "Lamp")
    return body, glass


def build(level):
    body, gf, gb = Bag(), Bag(), Bag()
    turn = lambda q: (W - q[0], D - q[1], q[2])
    holes = [(XA, -1, XA + S, ZC)] + ([] if level == 2 else [(X0 + P * i, z, X0 + P * i + WIN, z + WIN) for i in range(BAYS) for z in ROWS])
    wall(body, (0, 0), (1, 0), W, 0, holes=holes)
    back = [(W - h[2], h[1], W - h[0], h[3]) for h in holes[:1]] + holes[1:]  # the rear keeps the same window grid seen from outside
    wall(body, (W, D), (-1, 0), W, 2, holes=back)
    wall(body, (0, D), (0, -1), D, 1); wall(body, (W, 0), (0, 1), D, 3)
    wall(body, (XA, 0), (0, 1), D, 4, 0, ZC); wall(body, (XA + S, D), (0, -1), D, 1, 0, ZC); slab(body, XA, XA + S, 0, D, ZC, 0)
    b, g = window(level)
    for z in ROWS:
        for i in range(BAYS):
            f = lambda q, x=X0 + P * i, z=z: (q[0] + x, q[1], q[2] + z)
            body += b.moved(f); gf += g.moved(f); body += b.moved(lambda q: turn(f(q))); gb += g.moved(lambda q: turn(f(q)))
    # roof: gravel bed, upstand, metal coping with a small drip
    c, zr, o, zt = CAP, H - PAR, .04, H + .05
    if level == 2:
        body.add([(0, 0, H), (W, 0, H), (W, D, H), (0, D, H)], "Gravel")
        return body, gf, gb
    body.add([(c, c, zr), (W - c, c, zr), (W - c, D - c, zr), (c, D - c, zr)], "Gravel")
    for p, q in (((c, c), (W - c, c)), ((W - c, c), (W - c, D - c)), ((W - c, D - c), (c, D - c)), ((c, D - c), (c, c))):  # inner faces of the upstand
        body.add([(*q, zr), (*p, zr), (*p, H), (*q, H)], "Coping")
    def loop(m, z):
        return [(m, m, z), (W - m, m, z), (W - m, D - m, z), (m, D - m, z)]
    for a, b_ in ((loop(-o, H - .06), loop(-o, zt)), (loop(-o, zt), loop(c + o, zt)), (loop(c + o, zt), loop(c + o, H - .06)), (loop(0, H - .06), loop(-o, H - .06))):
        for k in range(4):
            m = (k + 1) % 4; body.add([a[k], a[m], b_[m], b_[k]], "Coping")
    return body, gf, gb


# ---- materials (Blender look; Unity gets its own in PlateKitCheck.cs, slots by name)
def mat(name, colour, rough, metal=0., glow=0.):
    m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*colour, 1); b.inputs["Roughness"].default_value = rough; b.inputs["Metallic"].default_value = metal
    if glow:
        b.inputs["Emission Color"].default_value = (*colour, 1); b.inputs["Emission Strength"].default_value = glow
    return m, nt, b


def image(nt, name, colour, scale=(1, 1)):
    t = nt.nodes.new("ShaderNodeTexImage"); t.image = bpy.data.images.load(str(tex / f"{ident}_{name}.png")); t.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    uv, mp = nt.nodes.new("ShaderNodeUVMap"), nt.nodes.new("ShaderNodeMapping"); mp.inputs["Scale"].default_value = (*scale, 1); nt.links.new(uv.outputs[0], mp.inputs[0]); nt.links.new(mp.outputs[0], t.inputs[0]); return t


DETAIL = (NC * PANEL / 1.1, H / .55)  # repeats of the 1.1 x 0.55 m concrete over the atlas
MATS = {}
m, nt, b = mat("Wall", (.4, .4, .4), .78); MATS["Wall"] = m
mx = nt.nodes.new("ShaderNodeMix"); mx.data_type = "RGBA"; mx.blend_type = "MULTIPLY"; mx.inputs["Factor"].default_value = 1; ci = [i for i in mx.inputs if i.type == "RGBA"]
gain = nt.nodes.new("ShaderNodeVectorMath"); gain.operation = "SCALE"; gain.inputs["Scale"].default_value = 2; nt.links.new(image(nt, "Detail_Color", False, DETAIL).outputs[0], gain.inputs[0])
nt.links.new(image(nt, "Wall_BaseColor", True).outputs[0], ci[0]); nt.links.new(gain.outputs[0], ci[1]); nt.links.new(next(o for o in mx.outputs if o.type == "RGBA"), b.inputs["Base Color"])
n1 = nt.nodes.new("ShaderNodeNormalMap"); nt.links.new(image(nt, "Wall_Normal", False).outputs[0], n1.inputs["Color"]); nt.links.new(n1.outputs[0], b.inputs["Normal"])
m, nt, b = mat("Gravel", (.3, .3, .3), .95); MATS["Gravel"] = m; nt.links.new(image(nt, "Gravel_BaseColor", True, (.4, .4)).outputs[0], b.inputs["Base Color"])
for name, a in dict(Bronze=((.060, .043, .031), .38, .75), Coping=((.42, .41, .39), .45, .6), Room=((.30, .29, .27), .85), RoomFloor=((.12, .11, .10), .5), Lamp=((1, .86, .66), .5, 0, 1.6)).items():
    MATS[name] = mat(name, *a)[0]
for name, clear in (("Glass", (.27, .33, .37)), ("GlassFar", (.012, .02, .028))):  # solar-control glass: strong, slightly blue mirror over a dim room
    g = bpy.data.materials.new(name); g.use_nodes = True; nt = g.node_tree; nt.nodes.clear(); MATS[name] = g
    o, gl, tr, ms, fr = (nt.nodes.new("ShaderNode" + x) for x in ("OutputMaterial", "BsdfGlossy", "BsdfTransparent" if name == "Glass" else "BsdfDiffuse", "MixShader", "Fresnel"))
    gl.inputs["Roughness"].default_value = .01; gl.inputs["Color"].default_value = (.60, .80, 1, 1); tr.inputs["Color"].default_value = (*clear, 1); fr.inputs["IOR"].default_value = 2.7
    for x, y in ((fr.outputs[0], ms.inputs[0]), (tr.outputs[0], ms.inputs[1]), (gl.outputs[0], ms.inputs[2]), (ms.outputs[0], o.inputs[0])):
        nt.links.new(x, y)


def mesh(name, bag):
    """weld per flat facet: same point, uv, facing and material share a vertex"""
    key, verts, uvs, faces, slots, idx = {}, [], [], [], [], []
    for pts, uv, m in bag:
        n = (Vector(pts[1]) - Vector(pts[0])).cross(Vector(pts[2]) - Vector(pts[0])).normalized(); f = []
        for q, t in zip(pts, uv):
            k = tuple(round(x, 4) for x in (*q, *t, *n)) + (m,)
            if k not in key:
                key[k] = len(verts); verts.append(q); uvs.append(t)
            f.append(key[k])
        slots.append(m) if m not in slots else None; faces.append(f); idx.append(slots.index(m))
    me = bpy.data.meshes.new(name); me.from_pydata(verts, [], faces); me.uv_layers.new(name="UVMap").data.foreach_set("uv", np.array([uvs[i] for f in faces for i in f]).ravel())
    for s in slots:
        me.materials.append(MATS[s])
    me.polygons.foreach_set("material_index", idx); me.update(); ob = bpy.data.objects.new(name, me); scene.collection.objects.link(ob); return ob


LOD, stats = [], []
for level in range(3):
    obs = [mesh(f"L{level}_{n}", b) for n, b in zip(("body", "glassF", "glassB"), build(level))]; LOD.append(obs)
    stats.append({"lod": level, "triangles": sum(2 * len(o.data.polygons) for o in obs), "vertices": sum(len(o.data.vertices) for o in obs), "materialSlots": sum(len(o.data.materials) for o in obs)})
part = [2 * len(b) for b in window(0)]; info = {"id": ident, "dimensions": v, "windowPartTriangles": sum(part), "windows": 2 * BAYS * len(ROWS), "lods": stats, "detailRepeat": DETAIL}
print("STATS", json.dumps(info)); (tex / "stats.json").write_text(json.dumps(info, indent=1), "utf-8")
if "fbx" in opt:
    for o in sum(LOD, []):
        o.select_set(True)
    bpy.context.view_layer.objects.active = LOD[0][0]
    bpy.ops.export_scene.fbx(filepath=str(tex / f"{ident}.fbx"), use_selection=True, object_types={"MESH"}, apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS", bake_space_transform=True,
                             axis_forward="-Z", axis_up="Y", mesh_smooth_type="FACE", use_tspace=False, add_leaf_bones=False, bake_anim=False, path_mode="STRIP", embed_textures=False)

if "views" in opt:
    pose = json.loads((out / "pose.json").read_text("utf-8"))["design"]["plates"]; (out / "check").mkdir(exist_ok=True)
    g = 300; ground = bpy.data.meshes.new("ground"); ground.from_pydata([(-g, -g, 0), (g, -g, 0), (g, g, 0), (-g, g, 0)], [], [(0, 1, 2, 3)]); ground.uv_layers.new(name="UVMap").data.foreach_set("uv", [-g, -g, g, -g, g, g, -g, g])
    m, nt, b = mat("Plaza", (.4, .4, .4), .75); nt.links.new(image(nt, "Plaza_BaseColor", True, (1 / 2.4, 1 / 2.4)).outputs[0], b.inputs["Base Color"]); ground.materials.append(m); go = bpy.data.objects.new("ground", ground); scene.collection.objects.link(go)
    w = bpy.data.worlds.new("w"); scene.world = w; w.use_nodes = True; nt = w.node_tree; bg = next(x for x in nt.nodes if x.type == "BACKGROUND"); env = nt.nodes.new("ShaderNodeTexEnvironment"); nt.links.new(env.outputs[0], bg.inputs[0])
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")); scene.collection.objects.link(sun)
    r = scene.render; r.engine = "CYCLES"; c = scene.cycles; c.device = "CPU"; c.samples = 32; c.use_denoising = True; c.max_bounces = 5; c.transparent_max_bounces = 8; scene.view_settings.view_transform = "Standard"; r.image_settings.file_format = "PNG"
    cam = bpy.data.objects.new("c", bpy.data.cameras.new("c")); scene.collection.objects.link(cam); scene.camera = cam; cam.data.sensor_fit = "HORIZONTAL"; cam.data.clip_end = 3000
    FREE = {k: x for k, x in spec["views"].items()}
    for tag in opt["views"].split(","):
        name, _, tail = tag.partition(":"); dusk = "dusk" in tail; level = int(tail[-1]) if tail[-1:].isdigit() else 0
        env.image = bpy.data.images.load(str(tex / ("sky_dusk.hdr" if dusk else "sky_day.hdr")), check_existing=True)
        L = spec["light"]["dusk" if dusk else "day"]; sun.data.energy, sun.data.angle, sun.data.color = L["sun"] * math.pi, .02 if dusk else .3, L["colour"]; sun.matrix_world = Vector(L["to"]).to_track_quat("Z", "Y").to_matrix().to_4x4()
        for i, obs in enumerate(LOD):
            for o in obs:
                o.hide_render = i != level
        if name in pose:
            q = pose[name]["camera"]; R = np.array(q["R"]); cam.matrix_world = Matrix.Translation(Vector(q["eye"])) @ Matrix((R.T @ np.diag([1, -1, -1])).tolist()).to_4x4(); cam.data.lens = q["focalPx"] / q["size"][0] * 36
        else:
            q = FREE[name]; cam.matrix_world = Matrix.Translation(q["eye"]) @ (Vector(q["target"]) - Vector(q["eye"])).to_track_quat("-Z", "Y").to_matrix().to_4x4(); cam.data.lens = q["lens"]
        r.resolution_x, r.resolution_y = 936, 624; r.filepath = str(out / "check" / f"{tag.replace(':', '_')}.png"); bpy.ops.render.render(write_still=True)
