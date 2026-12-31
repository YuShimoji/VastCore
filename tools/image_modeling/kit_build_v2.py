"""VIM-003 parts kit v2: chamfered architectural edges, merged MetalTrim slot, Interior Mapping UVs & bay seeds on all LODs.

    blender -b --factory-startup -t 4 -P kit_build_v2.py -- --spec kit_modern_hall.json --out <kit_v2> --fbx

Changes vs kit_build.py:
- Removes hollow empty Room/RoomFloor/Lamp meshes and slots (replaced by unified Interior Mapping shader in KitArchGlass.shader -> LOD0/1/2 continuity!).
- Merges Bronze (window frame/reveal) + Coping (roof metal cap) into a single MetalTrim material slot using the 2-band Trim Sheet UV.
  Result: LOD0 drawsPerPass drops from 9 -> 5 (Wall, Gravel, MetalTrim + glassF + glassB), LOD1 6 -> 5, LOD2 5 -> 5.
- Adds crisp architectural chamfers (1-segment bevels, 0.035 m outer block corners, 0.030 m portal corners, 0.015 m bronze trim lip, 0.015 m coping drip edge)
  while preserving exact overall bounds (72 x 24 x 26 m) and exact window opening corners so kit_measure keeps matching 18/18.
- Gives EVERY window pane on LOD0, LOD1, LOD2 normalized per-window UV [0,1]x[0,1] plus deterministic per-bay seed in vertex COLOR (R=bayNorm, G=rowNorm, B=sideNorm).
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
opt = {argv[i][2:]: (argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith("--") else True)
       for i in range(len(argv)) if argv[i].startswith("--")}

spec = json.loads(Path(opt["spec"]).read_text("utf-8"))
ident = spec["id"] + "_v2"
out = Path(opt["out"]).resolve()
tex = out / "model"
tex.mkdir(parents=True, exist_ok=True)

v = {**spec["design"], **spec["layout"]}
W, D, H, S, ZC, WIN, XA, X0, P = (v[k] for k in ("W", "D", "H", "S", "Zc", "win", "xa", "x0", "pitch"))
BAYS, PANEL, NC = spec["bays"], spec["panel"], len(spec["texture"]["cols"]) - 1
BANDS = [0, v["z0"] - spec["jointDrop"], v["z1"] - spec["jointDrop"], H]
ROWS = [v["z0"], v["z1"]]
PAR, CAP = 0.9, 0.45

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


class Bag(list):
    """quads: (4 points, uv of 4 points, material, optional 4 vertex colors RGB)"""
    def add(self, pts, mat, uv=None, col=None):
        c = col if col is not None else [(1.0, 1.0, 1.0)] * len(pts)
        self.append(([tuple(map(float, q)) for q in pts], uv or [(q[0], q[1]) for q in pts], mat, c))

    def moved(self, f, col_override=None):
        return Bag(([f(q) for q in pts], uv, m, col_override if col_override is not None else c) for pts, uv, m, c in self)


def cell_uv(col, u, z, row):
    e = 0.0012
    return ((col + min(max(u, e), 1 - e)) / NC, min(max(z / H, BANDS[row] / H + e), BANDS[row + 1] / H - e))


def trim_uv(is_bronze: bool, u0: float, u1: float, v0: float, v1: float):
    # Top half of Trim_BaseColor image = UV v in [0.52, 0.98] -> Dark Bronze
    # Bottom half of Trim_BaseColor image = UV v in [0.02, 0.48] -> Roof Coping
    lo, hi = (0.52, 0.98) if is_bronze else (0.02, 0.48)
    vt0 = lo + (hi - lo) * max(0.0, min(1.0, v0))
    vt1 = lo + (hi - lo) * max(0.0, min(1.0, v1))
    return [(u0, vt0), (u1, vt0), (u1, vt1), (u0, vt1)]


def wall(bag: Bag, origin, du, length, seed, z0=0.0, z1=None, holes=(), cham_start=0.0, cham_end=0.0):
    """Vertical wall with PANEL m joints, holes, and optional edge chamfer inset so 45-degree corner bevel strips fit flush without z-fighting."""
    z1 = H if z1 is None else z1
    n = max(1, round(length / PANEL))
    pw = length / n
    us = {round(i * pw, 4) for i in range(n + 1)}
    zs = {z0, z1, *[b for b in BANDS if z0 < b < z1]}
    for a, b, c, d in holes:
        us |= {round(a, 4), round(c, 4)}
        zs |= {b, d}
    if cham_start > 0:
        us.add(round(cham_start, 4))
    if cham_end > 0:
        us.add(round(length - cham_end, 4))
    us, zs = sorted(us), sorted(z for z in zs if z0 <= z <= z1)
    for a, b in zip(us, us[1:]):
        if cham_start > 0 and b <= cham_start + 1e-5:
            continue
        if cham_end > 0 and a >= length - cham_end - 1e-5:
            continue
        for c, d in zip(zs, zs[1:]):
            mu, mz = (a + b) / 2, (c + d) / 2
            if any(h[0] < mu < h[2] and h[1] < mz < h[3] for h in holes):
                continue
            i = min(n - 1, max(0, int(mu / pw)))
            row = next(r for r in range(3) if mz < BANDS[r + 1])
            # Shift seed slightly more varied so adjacent walls don't show matching cells side by side
            col = (i * 3 + row * 2 + seed + (i // NC) * 2) % NC
            # Note: avoid repeating col=0 row=0 next to itself using deterministic remap
            q = [(a, c), (b, c), (b, d), (a, d)]
            # Encode subtle panel variation seed in vertex color R (0.45..0.55 neutral around 0.5)
            pv = 0.45 + 0.10 * (((i * 37 + row * 17 + seed * 13) % 11) / 10.0)
            bag.add(
                [(origin[0] + du[0] * s, origin[1] + du[1] * s, z) for s, z in q],
                "Wall",
                [cell_uv(col, (s - i * pw) / pw, z, row) for s, z in q],
                [(pv, 0.5, 0.5)] * 4,
            )


def add_vert_chamfer(bag: Bag, p0_2d, p1_2d, z0, z1, col_idx=1, seed=0):
    """Add a vertical 45-degree chamfer strip facing outward between p0_2d and p1_2d (ordered CCW from outside)."""
    zs = sorted({z0, z1, *[b for b in BANDS if z0 < b < z1]})
    for c, d in zip(zs, zs[1:]):
        mz = (c + d) / 2
        row = next(r for r in range(3) if mz < BANDS[r + 1])
        col = (col_idx + row * 2 + seed) % NC
        pts = [(p0_2d[0], p0_2d[1], c), (p1_2d[0], p1_2d[1], c), (p1_2d[0], p1_2d[1], d), (p0_2d[0], p0_2d[1], d)]
        uvs = [cell_uv(col, 0.45, c, row), cell_uv(col, 0.48, c, row), cell_uv(col, 0.48, d, row), cell_uv(col, 0.45, d, row)]
        bag.add(pts, "Wall", uvs, [(0.5, 0.5, 0.5)] * 4)


def slab(bag: Bag, x0, x1, y0, y1, z, seed, cham_y0=0.0, cham_y1=0.0):
    """Portal soffit facing down (-Z)."""
    nx, ny = round((x1 - x0) / PANEL), round((y1 - y0) / PANEL)
    for i in range(nx):
        for j in range(ny):
            a = x0 + (x1 - x0) * i / nx
            b = x0 + (x1 - x0) * (i + 1) / nx
            c = y0 + (y1 - y0) * j / ny
            d = y0 + (y1 - y0) * (j + 1) / ny
            if i == 0:
                a += cham_y0
            if i == nx - 1:
                b -= cham_y0
            if j == 0:
                c += cham_y1
            if j == ny - 1:
                d -= cham_y1
            col = (i * 2 + j * 3 + seed) % NC
            bag.add(
                [(a, c, z), (a, d, z), (b, d, z), (b, c, z)],
                "Wall",
                [cell_uv(col, s, t * 4 + 6.6, 0) for s, t in ((0, 0), (0, 1), (1, 1), (1, 0))],
                [(0.5, 0.5, 0.5)] * 4,
            )


def window(level: int):
    """One window part (opening WIN x WIN, lower-left corner at origin, front faces -Y).
    No empty Room/RoomFloor/Lamp boxes: KitArchGlass renders Interior Mapping uniformly across LOD0/1/2!
    """
    body, glass = Bag(), Bag()
    w = WIN
    t, proud, deep, fr = 0.10, 0.032, 0.34, 0.072

    def ring_uv(o, i, y, yi=None, v_off=0.0):
        yi = y if yi is None else yi
        a = [(o, y, o), (w - o, y, o), (w - o, y, w - o), (o, y, w - o)]
        b = [(i, yi, i), (w - i, yi, i), (w - i, yi, w - i), (i, yi, w - i)]
        for k in range(4):
            m = (k + 1) % 4
            body.add([a[k], a[m], b[m], b[k]], "MetalTrim", trim_uv(True, 0.0, 1.0, 0.1 + v_off, 0.8 + v_off * 0.2))

    if level == 2:
        ring_uv(-t, fr, -0.05)
        glass.add([(fr, -0.05, fr), (w - fr, -0.05, fr), (w - fr, -0.05, w - fr), (fr, -0.05, w - fr)],
                  "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)])
        return body, glass

    # Level 0 & 1: deep chamfered bronze trim + reveal (gives physical parallax depth on LOD0 & LOD1)
    bvl = 0.014 if level == 0 else 0.0
    if bvl > 0:
        ring_uv(-t + bvl, 0, -proud)                         # front trim face
        ring_uv(-t, -t + bvl, -proud + bvl, -proud)          # 45-degree outer chamfer lip catching sky light
        ring_uv(-t, -t, 0, -proud + bvl)                     # side of trim
    else:
        ring_uv(-t, 0, -proud)
        ring_uv(-t, -t, 0, -proud)
    ring_uv(0, 0, -proud, deep)                              # bronze deep reveal
    if level == 0:
        ring_uv(0, fr, deep - 0.06, deep - 0.06)             # inner mullion frame front
        ring_uv(fr, fr, deep - 0.06, deep)                   # inner mullion edge
        g = fr
    else:
        g = fr if level == 1 else 0.0
        ring_uv(0, fr, deep - 0.04, deep - 0.04)             # keep matching inner frame silhouette on LOD1

    # Glass quad with exact [0,1]x[0,1] Interior Mapping UV (u=right, v=up facing -Y)
    glass.add(
        [(g, deep - 0.01, g), (w - g, deep - 0.01, g), (w - g, deep - 0.01, w - g), (g, deep - 0.01, w - g)],
        "Glass",
        [(0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)],
    )
    return body, glass


def build(level: int):
    body, gf, gb = Bag(), Bag(), Bag()
    turn = lambda q: (W - q[0], D - q[1], q[2])
    use_bevel = (level == 0)
    co = 0.035 if use_bevel else 0.0   # outer building vertical corner chamfer
    cp = 0.030 if use_bevel else 0.0   # portal opening vertical/soffit chamfer

    # Keep front/back holes exact for kit_measure, inset only wall face strips adjacent to chamfer
    holes = [(XA, -1, XA + S, ZC)] + ([] if level == 2 else [(X0 + P * i, z, X0 + P * i + WIN, z + WIN) for i in range(BAYS) for z in ROWS])
    front_holes = [(XA + cp, -1, XA + S - cp, ZC - cp)] + holes[1:] if use_bevel else holes
    back_holes = [(W - (XA + S) + cp, -1, W - XA - cp, ZC - cp)] + holes[1:] if use_bevel else ([(W - h[2], h[1], W - h[0], h[3]) for h in holes[:1]] + holes[1:])

    wall(body, (0, 0), (1, 0), W, 0, holes=holes, cham_start=co, cham_end=co)
    wall(body, (W, D), (-1, 0), W, 2, holes=[(W - h[2], h[1], W - h[0], h[3]) for h in holes[:1]] + holes[1:], cham_start=co, cham_end=co)
    wall(body, (0, D), (0, -1), D, 1, cham_start=co, cham_end=co)
    wall(body, (W, 0), (0, 1), D, 3, cham_start=co, cham_end=co)

    # Portal walls + soffit
    wall(body, (XA, 0), (0, 1), D, 4, 0, ZC, cham_start=cp, cham_end=cp)
    wall(body, (XA + S, D), (0, -1), D, 1, 0, ZC, cham_start=cp, cham_end=cp)
    slab(body, XA, XA + S, 0, D, ZC, 0, cham_y0=0.0, cham_y1=0.0)

    if use_bevel:
        # 4 outer building vertical corner chamfers (catching overcast/dusk grazing light!)
        add_vert_chamfer(body, (0, co), (co, 0), 0, H, 1, 0)
        add_vert_chamfer(body, (W - co, 0), (W, co), 0, H, 2, 1)
        add_vert_chamfer(body, (W, D - co), (W - co, D), 0, H, 3, 2)
        add_vert_chamfer(body, (co, D), (0, D - co), 0, H, 4, 3)
        # 4 portal vertical entrance chamfers
        add_vert_chamfer(body, (XA, 0), (XA + cp, cp), 0, ZC, 2, 4)
        add_vert_chamfer(body, (XA + S - cp, cp), (XA + S, 0), 0, ZC, 3, 4)
        add_vert_chamfer(body, (XA + cp, D - cp), (XA, D), 0, ZC, 1, 2)
        add_vert_chamfer(body, (XA + S, D), (XA + S - cp, D - cp), 0, ZC, 4, 2)

    b, g = window(level)
    for r_idx, z in enumerate(ROWS):
        for i in range(BAYS):
            f = lambda q, x=X0 + P * i, z=z: (q[0] + x, q[1], q[2] + z)
            bay_col_f = [(i / max(BAYS - 1, 1), r_idx / max(len(ROWS) - 1, 1), 0.2)] * 4
            bay_col_b = [(i / max(BAYS - 1, 1), r_idx / max(len(ROWS) - 1, 1), 0.8)] * 4
            body += b.moved(f)
            gf += g.moved(f, bay_col_f)
            body += b.moved(lambda q: turn(f(q)))
            gb += g.moved(lambda q: turn(f(q)), bay_col_b)

    # Roof gravel bed, upstand, chamfered MetalTrim coping
    c, zr, o, zt = CAP, H - PAR, 0.045, H + 0.055
    if level == 2:
        body.add([(0, 0, H), (W, 0, H), (W, D, H), (0, D, H)], "Gravel")
        return body, gf, gb

    body.add([(c, c, zr), (W - c, c, zr), (W - c, D - c, zr), (c, D - c, zr)], "Gravel")
    for p_, q_ in (((c, c), (W - c, c)), ((W - c, c), (W - c, D - c)), ((W - c, D - c), (c, D - c)), ((c, D - c), (c, c))):
        body.add([(*q_, zr), (*p_, zr), (*p_, H), (*q_, H)], "MetalTrim", trim_uv(False, 0, 1, 0, 1))

    def loop(m, z):
        return [(m, m, z), (W - m, m, z), (W - m, D - m, z), (m, D - m, z)]

    if use_bevel:
        cb = 0.015
        rings = (
            (loop(-o, H - 0.06), loop(-o, zt - cb)),
            (loop(-o, zt - cb), loop(-o + cb, zt)),
            (loop(-o + cb, zt), loop(c + o - cb, zt)),
            (loop(c + o - cb, zt), loop(c + o, zt - cb)),
            (loop(c + o, zt - cb), loop(c + o, H - 0.06)),
            (loop(0, H - 0.06), loop(-o, H - 0.06)),
        )
    else:
        rings = (
            (loop(-o, H - 0.06), loop(-o, zt)),
            (loop(-o, zt), loop(c + o, zt)),
            (loop(c + o, zt), loop(c + o, H - 0.06)),
            (loop(0, H - 0.06), loop(-o, H - 0.06)),
        )
    for a_, b_ in rings:
        for k in range(4):
            m = (k + 1) % 4
            body.add([a_[k], a_[m], b_[m], b_[k]], "MetalTrim", trim_uv(False, 0, 1, 0.1, 0.9))
    return body, gf, gb


# Minimal Blender materials (just slot names + preview textures; Unity uses KitWallPBR.shader / KitArchGlass.shader / URP Lit)
def make_mat(name, col, rough, metal=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    b.inputs["Base Color"].default_value = (*col, 1.0)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    return m

MATS = {
    "Wall": make_mat("Wall", (0.4, 0.4, 0.4), 0.78),
    "Gravel": make_mat("Gravel", (0.3, 0.3, 0.3), 0.92),
    "MetalTrim": make_mat("MetalTrim", (0.2, 0.2, 0.2), 0.42, 0.72),
    "Glass": make_mat("Glass", (0.04, 0.05, 0.06), 0.02, 0.0),
}


def mesh(name, bag: Bag):
    key, verts, uvs, cols, faces, slots, idx = {}, [], [], [], [], [], []
    for pts, uv, m, vc in bag:
        n = (Vector(pts[1]) - Vector(pts[0])).cross(Vector(pts[2]) - Vector(pts[0])).normalized()
        f = []
        for q, t, c in zip(pts, uv, vc):
            k = tuple(round(x, 4) for x in (*q, *t, *n, *c)) + (m,)
            if k not in key:
                key[k] = len(verts)
                verts.append(q)
                uvs.append(t)
                cols.append((c[0], c[1], c[2], 1.0))
            f.append(key[k])
        if m not in slots:
            slots.append(m)
        faces.append(f)
        idx.append(slots.index(m))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.uv_layers.new(name="UVMap").data.foreach_set("uv", np.array([uvs[i] for f in faces for i in f], np.float32).ravel())
    col_attr = me.color_attributes.new(name="Col", type="BYTE_COLOR", domain="CORNER")
    col_attr.data.foreach_set("color", np.array([cols[i] for f in faces for i in f], np.float32).ravel())
    for s in slots:
        me.materials.append(MATS[s])
    me.polygons.foreach_set("material_index", idx)
    me.update()
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob


LOD, stats = [], []
for level in range(3):
    obs = [mesh(f"L{level}_{n}", b) for n, b in zip(("body", "glassF", "glassB"), build(level))]
    LOD.append(obs)
    stats.append({
        "lod": level,
        "triangles": sum(2 * len(o.data.polygons) for o in obs),
        "vertices": sum(len(o.data.vertices) for o in obs),
        "materialSlots": sum(len(o.data.materials) for o in obs),
        "slotsByObj": {o.name: [m.name for m in o.data.materials] for o in obs},
    })

info = {
    "id": ident,
    "dimensions": v,
    "windows": 2 * BAYS * len(ROWS),
    "lods": stats,
    "chamferM": {"outerBlock": 0.035, "portal": 0.030, "bronzeTrim": 0.014, "coping": 0.015},
    "materialConsolidation": "Bronze+Coping -> MetalTrim trim sheet; Room+RoomFloor+Lamp removed -> Interior Mapping shader",
}
print("STATS", json.dumps(info))
(tex / "stats.json").write_text(json.dumps(info, indent=1), "utf-8")

if "fbx" in opt:
    for o in sum(LOD, []):
        o.select_set(True)
    bpy.context.view_layer.objects.active = LOD[0][0]
    bpy.ops.export_scene.fbx(
        filepath=str(tex / f"{ident}.fbx"),
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        bake_space_transform=True,
        axis_forward="-Z",
        axis_up="Y",
        mesh_smooth_type="FACE",
        use_tspace=False,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="STRIP",
        embed_textures=False,
        colors_type="LINEAR",
    )
