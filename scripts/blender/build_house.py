"""Build the stage 9 direction-2 house kit: Australian brick-veneer / rendered detached houses.

blender -b --factory-startup -P build_house.py -- <texture_dir> <out_dir>

Each variant is one footprint (W along the ridge, D across it), storeys 1 or 2, roof hip or gable.
Unity scales the nearest variant to the town map footprint (RegionHouses), so the variants are a size
ladder, not exact houses. Units are metres; the floor is z = 0 and a concrete plinth hangs to z = -1.5 to
cover sloped ground.

LOD0: walls with window and door openings (brick reveals, aluminium frames, glass or blinds, brick sills),
eave overhang with soffit, fascia, gutters and downpipes, hip or gable roof with ridge and hip caps.
LOD1: the same walls without openings, glass quads on the wall, the roof with its overhang and fascia.

Material slots (Unity remaps them by name): house_wall, house_roof, house_trim, house_glass,
house_glass_blind, house_door, house_concrete. Wall and roof UVs are metres on the surface.
"""
import json
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # Blender does not add the script folder
from building_parts import (BLIND, CONC, DOOR, GLASS, PLINTH, REVEAL, ROOF, SLOTS, TRIM, UP, WALL, Mesh, Wall,  # noqa: E402,F401
                            frame_border, opening, plinth, tex_mat, wall_with_openings)

args = sys.argv[sys.argv.index("--") + 1:]
TEX, OUT = args[0], args[1]
os.makedirs(OUT, exist_ok=True)

PITCH = math.radians(22.5)
TAN = math.tan(PITCH)
OVER = 0.55       # eave overhang from the wall
GOVER = 0.35      # gable (rake) overhang
FASCIA = 0.19


def layout(w, front, back, storeys, he, rng):
    """Openings for one wall: (u0, u1, z0, z1, kind)."""
    L = w.length
    out = []
    floors = [(0.0, he if storeys == 1 else 2.85)] + ([(2.85, he)] if storeys == 2 else [])
    for level, (f0, f1) in enumerate(floors):
        base = PLINTH + f0
        if L < 4.2:
            if rng.random() < 0.6:
                c = L / 2
                out.append((c - 0.3, c + 0.3, base + 1.45, base + 2.05, "window"))
            continue
        bays = max(1, int((L - 1.0) / 3.1))
        step = (L - 1.0) / bays
        door_bay = -1
        if level == 0 and front:
            door_bay = min(bays - 1, max(0, int(bays * 0.35)))
        slide_bay = -1
        if level == 0 and back and bays >= 3:
            slide_bay = bays // 2
        for k in range(bays):
            c = 0.5 + step * (k + 0.5)
            if k == door_bay:
                out.append((c - 0.68, c + 0.68, base, base + 2.1, "door"))
                continue
            if k == slide_bay:
                out.append((c - 1.2, c + 1.2, base, base + 2.1, "slider"))
                continue
            if not front and not back and rng.random() < 0.35:
                continue  # side walls have blank bays
            kind = rng.random()
            if kind < 0.18:      # small high window (bathroom, laundry)
                hw, s, h = 0.45, 1.45, 0.6
            elif kind < 0.62:    # bedroom
                hw, s, h = 0.75 + 0.15 * rng.random(), 0.9, 1.2
            else:                # living room
                hw, s, h = min(step / 2 - 0.35, 1.2), 0.65, 1.5
            out.append((c - hw, c + hw, base + s, base + s + h, "window"))
    return [o for o in out if o[0] > 0.3 and o[1] < L - 0.3]


def roof(m, hu, hv, zf, hip):
    """Roof surfaces, fascia, soffit, gutters and ridge caps. Returns ridge height."""
    Y = hv + OVER
    X = hu + (OVER if hip else GOVER)
    zr = zf + Y * TAN
    cosp = math.cos(PITCH)
    if hip:
        rx = max(0.0, X - Y)
        for s in (-1, 1):
            m.poly([Vector((-X, s * Y, zf)), Vector((X, s * Y, zf)), Vector((rx, 0, zr)), Vector((-rx, 0, zr))],
                   [(-X, 0), (X, 0), (rx, Y / cosp), (-rx, Y / cosp)], ROOF, Vector((0, s, 1)))
            m.poly([Vector((s * X, -Y, zf)), Vector((s * X, Y, zf)), Vector((s * rx, 0, zr))],
                   [(-Y, 0), (Y, 0), (0, (X - rx) / cosp)], ROOF, Vector((s, 0, 1)))
        eaves = [((-X, -Y), (X, -Y)), ((X, -Y), (X, Y)), ((X, Y), (-X, Y)), ((-X, Y), (-X, -Y))]
        caps = [((-rx, 0, zr), (rx, 0, zr))] + [((s * X, t * Y, zf), (s * rx, 0, zr)) for s in (-1, 1) for t in (-1, 1)]
    else:
        for s in (-1, 1):
            m.poly([Vector((-X, s * Y, zf)), Vector((X, s * Y, zf)), Vector((X, 0, zr)), Vector((-X, 0, zr))],
                   [(-X, 0), (X, 0), (X, Y / cosp), (-X, Y / cosp)], ROOF, Vector((0, s, 1)))
            # rake underside (overhang beyond the gable wall) and barge boards
            for e in (-1, 1):
                x0, x1 = e * hu, e * X
                m.poly([Vector((x0, s * Y, zf - 0.05)), Vector((x1, s * Y, zf - 0.05)), Vector((x1, 0, zr - 0.05)), Vector((x0, 0, zr - 0.05))],
                       [(0, 0), (1, 0), (1, 1), (0, 1)], TRIM, Vector((0, -s * TAN, -1)))
                m.poly([Vector((x1, s * Y, zf - FASCIA)), Vector((x1, 0, zr - FASCIA)), Vector((x1, 0, zr + 0.02)), Vector((x1, s * Y, zf + 0.02))],
                       [(0, 0), (1, 0), (1, 1), (0, 1)], TRIM, Vector((e, 0, 0)))
        eaves = [((-X, -Y), (X, -Y)), ((X, Y), (-X, Y))]
        caps = [((-X, 0, zr), (X, 0, zr))]
    for (ax, ay), (bx, by) in eaves:
        a, b = Vector((ax, ay, 0)), Vector((bx, by, 0))
        t = (b - a).normalized()
        n = Vector((t.y, -t.x, 0))
        L = (b - a).length
        def P(u, z, d):
            return a + t * u + n * d + UP * z
        # fascia, gutter (front, bottom, top lip)
        m.poly([P(0, zf - FASCIA, 0), P(L, zf - FASCIA, 0), P(L, zf + 0.02, 0), P(0, zf + 0.02, 0)], [(0, 0), (L, 0), (L, 1), (0, 1)], TRIM, n)
        g0, g1 = zf - 0.15, zf - 0.02
        m.poly([P(0, g0, 0.13), P(L, g0, 0.13), P(L, g1, 0.13), P(0, g1, 0.13)], [(0, 0), (L, 0), (L, 1), (0, 1)], TRIM, n)
        m.poly([P(0, g0, 0.0), P(L, g0, 0.0), P(L, g0, 0.13), P(0, g0, 0.13)], [(0, 0), (L, 0), (L, 1), (0, 1)], TRIM, -UP)
        m.poly([P(0, g1, 0.0), P(L, g1, 0.0), P(L, g1, 0.13), P(0, g1, 0.13)], [(0, 0), (L, 0), (L, 1), (0, 1)], TRIM, UP)
    for p0, p1 in caps:
        a, b = Vector(p0), Vector(p1)
        if (b - a).length < 0.05:
            continue
        L = (b - a).length
        d = (b - a).normalized()
        side = d.cross(UP).normalized()
        lift = side.cross(d).normalized()
        if lift.z < 0:
            lift = -lift
        top_a, top_b = a + lift * 0.09, b + lift * 0.09
        for s in (-1, 1):
            m.poly([a + side * (0.15 * s) + lift * 0.01, b + side * (0.15 * s) + lift * 0.01, top_b, top_a],
                   [(0, 0), (L, 0), (L, 0.18), (0, 0.18)], ROOF, side * s + lift)
    return zr


def soffit(m, hu, hv, he, hip):
    X = hu + (OVER if hip else GOVER)
    Y = hv + OVER
    z = he
    rings = [((-X, -Y), (X, -Y), (hu, -hv), (-hu, -hv)), ((X, Y), (-X, Y), (-hu, hv), (hu, hv))]
    if hip:
        rings += [((X, -Y), (X, Y), (hu, hv), (hu, -hv)), ((-X, Y), (-X, -Y), (-hu, -hv), (-hu, hv))]
    else:
        rings = [((-X, -Y), (X, -Y), (X, -hv), (-X, -hv)), ((X, Y), (-X, Y), (-X, hv), (X, hv))]
    for quad in rings:
        m.poly([Vector((x, y, z)) for x, y in quad], [(x, y) for x, y in quad], TRIM, -UP)


def walls(hu, hv):
    c = [(-hu, -hv), (hu, -hv), (hu, hv), (-hu, hv)]
    return [Wall(c[k], c[(k + 1) % 4]) for k in range(4)]  # 0 front (-y), 1 east end, 2 back, 3 west end


def gable_wall(m, w, he, hv, zf):
    """Triangle above the eave on a gable end wall, under the roof."""
    Y = hv + OVER
    def zw(y):
        return zf + (Y - abs(y)) * TAN - 0.06
    L = w.length
    m.poly([w.p(0, he), w.p(L, he), w.p(L, zw(hv)), w.p(L / 2, zw(0)), w.p(0, zw(hv))],
           [(0, he), (L, he), (L, zw(hv)), (L / 2, zw(0)), (0, zw(hv))], WALL, w.n)


def build(variant, lod):
    W, D, storeys, hip = variant["W"], variant["D"], variant["storeys"], variant["hip"]
    hu, hv = W / 2, D / 2
    he = 2.85 if storeys == 1 else 5.6
    zf = he + 0.17
    rng = random.Random(variant["id"])
    m = Mesh(MATS)
    ws = walls(hu, hv)
    plinth(m, ws)
    for k, w in enumerate(ws):
        ops = layout(w, k == 0, k == 2, storeys, he, rng)
        if lod == 0:
            wall_with_openings(m, w, PLINTH, he, [o[:4] for o in ops])
            for o in ops:
                opening(m, w, o, rng)
        else:
            w.rect(m, 0, w.length, PLINTH, he, 0.0, WALL)
            for u0, u1, z0, z1, kind in ops:
                w.rect(m, u0, u1, z0, z1, 0.012, DOOR if kind == "door" else GLASS)
        if not hip and k in (1, 3):
            gable_wall(m, w, he, hv, zf)
    zr = roof(m, hu, hv, zf, hip) if lod == 0 else roof_lod1(m, hu, hv, zf, hip)
    if lod == 0:
        soffit(m, hu, hv, he, hip)
        # downpipes near the corners of the eave walls
        for w in (ws[0], ws[2]) if not hip else ws:
            for u in (0.35, w.length - 0.35):
                # a 90 mm square pipe 25 mm off the wall: front face and two sides
                h = he - 0.1
                for (u0, d0), (u1, d1), nrm in (((-0.045, 0.115), (0.045, 0.115), w.n),
                                                ((-0.045, 0.025), (-0.045, 0.115), -w.t),
                                                ((0.045, 0.115), (0.045, 0.025), w.t)):
                    p0, p1 = w.p(u + u0, 0.0, d0), w.p(u + u1, 0.0, d1)
                    m.poly([p0, p1, p1 + UP * h, p0 + UP * h], [(0, 0), (1, 0), (1, 1), (0, 1)], TRIM, nrm)
        # front door step
        door = [o for o in layout(ws[0], True, False, storeys, he, random.Random(variant["id"])) if o[4] == "door"]
        for u0, u1, *_ in door[:1]:
            w = ws[0]
            a0, a1 = u0 - 0.25, u1 + 0.25
            w.rect(m, a0, a1, -0.4, PLINTH - 0.04, 0.9, CONC)
            m.poly([w.p(a0, PLINTH - 0.04, 0.0), w.p(a1, PLINTH - 0.04, 0.0), w.p(a1, PLINTH - 0.04, 0.9), w.p(a0, PLINTH - 0.04, 0.9)],
                   [(a0, 0), (a1, 0), (a1, 0.9), (a0, 0.9)], CONC, UP)
            for ue, s in ((a0, -1), (a1, 1)):
                m.poly([w.p(ue, -0.4, 0.0), w.p(ue, -0.4, 0.9), w.p(ue, PLINTH - 0.04, 0.9), w.p(ue, PLINTH - 0.04, 0.0)],
                       [(0, 0), (0.9, 0), (0.9, 0.5), (0, 0.5)], CONC, w.t * s)
    ob = m.finish(f"house_{variant['id']}_LOD{lod}")
    return ob, zr


def roof_lod1(m, hu, hv, zf, hip):
    Y = hv + OVER
    X = hu + (OVER if hip else GOVER)
    zr = zf + Y * TAN
    if hip:
        rx = max(0.0, X - Y)
        for s in (-1, 1):
            m.poly([Vector((-X, s * Y, zf)), Vector((X, s * Y, zf)), Vector((rx, 0, zr)), Vector((-rx, 0, zr))],
                   [(-X, 0), (X, 0), (rx, Y), (-rx, Y)], ROOF, Vector((0, s, 1)))
            m.poly([Vector((s * X, -Y, zf)), Vector((s * X, Y, zf)), Vector((s * rx, 0, zr))],
                   [(-Y, 0), (Y, 0), (0, X - rx)], ROOF, Vector((s, 0, 1)))
        edges = [((-X, -Y), (X, -Y)), ((X, -Y), (X, Y)), ((X, Y), (-X, Y)), ((-X, Y), (-X, -Y))]
    else:
        for s in (-1, 1):
            m.poly([Vector((-X, s * Y, zf)), Vector((X, s * Y, zf)), Vector((X, 0, zr)), Vector((-X, 0, zr))],
                   [(-X, 0), (X, 0), (X, Y), (-X, Y)], ROOF, Vector((0, s, 1)))
        edges = [((-X, -Y), (X, -Y)), ((X, Y), (-X, Y))]
    for (ax, ay), (bx, by) in edges:
        a, b = Vector((ax, ay, zf - FASCIA)), Vector((bx, by, zf - FASCIA))
        t = (b - a).normalized()
        n = Vector((t.y, -t.x, 0))
        m.poly([a, b, b + UP * (FASCIA + 0.02), a + UP * (FASCIA + 0.02)], [(0, 0), (1, 0), (1, 1), (0, 1)], TRIM, n)
        # flat soffit strip so the overhang is not see-through from below
        m.poly([a, b, b - n * OVER, a - n * OVER], [(0, 0), (1, 0), (1, 1), (0, 1)], TRIM, -UP)
    return zr


# ---------- materials (Blender preview only; Unity makes its own) ----------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene

MATS = {
    "house_wall": tex_mat(TEX, "house_wall", "Bricks105", (2.4, 1.2)),
    "house_roof": tex_mat(TEX, "house_roof", "CorrugatedSteel005", (0.9, 0.9), tint=(0.5, 0.52, 0.55), rough=0.5),
    "house_trim": tex_mat(TEX, "house_trim", None, None, tint=(0.82, 0.81, 0.77), rough=0.5),
    "house_glass": tex_mat(TEX, "house_glass", None, None, tint=(0.03, 0.035, 0.04), rough=0.05),
    "house_glass_blind": tex_mat(TEX, "house_glass_blind", None, None, tint=(0.55, 0.52, 0.46), rough=0.3),
    "house_door": tex_mat(TEX, "house_door", None, None, tint=(0.22, 0.12, 0.06), rough=0.5),
    "house_concrete": tex_mat(TEX, "house_concrete", "Plaster001", (2.0, 2.0), tint=(0.62, 0.61, 0.58), rough=0.9),
}

# ---------- variants ----------
VARIANTS = []
for storeys, depths, aspects in ((1, (6.5, 9.0, 11.5, 14.5), (1.0, 1.4, 1.9)), (2, (9.0, 11.5, 14.5), (1.0, 1.4))):
    for D in depths:
        for a in aspects:
            W = round(D * a, 1)
            if W > 22.0:
                continue
            for hip in (True, False):
                VARIANTS.append({"id": f"{storeys}s_{int(D * 10)}x{int(W * 10)}_{'hip' if hip else 'gable'}",
                                 "W": W, "D": D, "storeys": storeys, "hip": hip})

stats = {"pitchDeg": 22.5, "overhang": OVER, "variants": []}
objs = []
for v in VARIANTS:
    entry = dict(v)
    for lod in (0, 1):
        ob, zr = build(v, lod)
        ob.data.calc_loop_triangles()
        entry[f"trisLOD{lod}"] = len(ob.data.loop_triangles)
        entry["ridge"] = round(zr, 3)
        objs.append(ob)
    stats["variants"].append(entry)

bpy.ops.object.select_all(action="DESELECT")
for o in objs:
    o.select_set(True)
bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, "house_kit.fbx"), use_selection=True,
                         apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y",
                         mesh_smooth_type="FACE", use_custom_props=False, path_mode="STRIP")
with open(os.path.join(OUT, "stats.json"), "w", encoding="utf-8") as f:
    json.dump(stats, f, indent=1)

# ---------- preview renders ----------
for o in objs:
    o.hide_render = True
scene.render.engine = "BLENDER_EEVEE"
scene.eevee.taa_render_samples = 32
scene.view_settings.view_transform = "AgX"
world = bpy.data.worlds.new("w")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.55, 0.68, 0.9, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.8
scene.world = world
sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
sun.data.energy = 4.0
sun.data.angle = math.radians(1.5)
sun.rotation_euler = (math.radians(48), 0, math.radians(-35))
scene.collection.objects.link(sun)
gme = bpy.data.meshes.new("g")
gbm = bmesh.new()
bmesh.ops.create_grid(gbm, x_segments=1, y_segments=1, size=80)
gbm.to_mesh(gme)
gm = bpy.data.materials.new("gm")
gm.use_nodes = True
gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.2, 0.26, 0.12, 1)
gme.materials.append(gm)
scene.collection.objects.link(bpy.data.objects.new("ground", gme))
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
scene.collection.objects.link(cam)
scene.camera = cam
cam.data.lens = 28
scene.render.resolution_x, scene.render.resolution_y = 960, 600
by_name = {o.name: o for o in objs}
for vid, label in (("1s_115x161_hip", "hip"), ("1s_90x126_gable", "gable"), ("2s_115x161_hip", "two")):
    for lod in (0, 1):
        o = by_name[f"house_{vid}_LOD{lod}"]
        o.hide_render = False
        for view, loc, tgt in (("street", (9.0, -14.0, 1.6), (0, 0, 2.2)), ("high", (22.0, -30.0, 20.0), (0, 0, 1.5))):
            cam.location = loc
            cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
            scene.render.filepath = os.path.join(OUT, f"{label}-{view}-LOD{lod}.png")
            bpy.ops.render.render(write_still=True)
        o.hide_render = True
print("STATS", json.dumps({v["id"]: (v["trisLOD0"], v["trisLOD1"]) for v in stats["variants"]}))
