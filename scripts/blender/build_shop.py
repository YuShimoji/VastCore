"""Build the stage 9-2 main-street shop kit: 1-3 storey parapet shops with verandahs (direction 2).

blender -b --factory-startup -P scripts/blender/build_shop.py -- <texture_dir> <out_dir> [<report_dir>]

Direction 2 (Australian regional town main street, reference Baylis Street Wagga Wagga and the stage 9 town
reference photos): a continuous row of narrow parapet shops. Each variant is one shop building of a size
ladder: style {brick, render, modern} x storeys {1, 2, 3} x depth D {24, 34} m x frontage W {7, 10, 14, 20} m
= 72 variants. Unity picks the nearest size with the same storeys, then a style by a hash of the lot, and
scales X / Z only (never Y), like the mid-rise kit.

Units are metres; the floor is z = 0, the frontage runs along X, the street front faces -Y, the origin is the
footprint centre on the floor and a concrete plinth hangs to z = -1.5 to cover sloped ground. The ground floor
is 4.2 m (shop), upper floors 3.3 m. The front parapet top matches the town map heights: 1 storey 5.6 m,
2 storeys 8.7 m, 3 storeys 11.9 m (map bands 5-6.2, 8.2-9.2, 11.4-12.4 m).

Front (-Y): per shop unit (1 unit below 12 m frontage, 2 at 14 m, 3 at 20 m) a recessed shopfront in a 0.3 m
reveal: stall riser, framed display glass with mullions and a transom, highlight glass, a recessed entry door
(centre for wide units, else to one side). Brick and render styles carry a posted verandah over the footpath
(corrugated roof, painted soffit, signwritten fascia, posts at 2.75 m, hanging signs per unit), upper floors
with sash windows (brick: hoods and string courses; render: moulded surrounds), a cornice and a parapet with
a sign panel or a pediment. The modern style has a cantilevered awning with a fascia band, ribbon windows and
a plain parapet with metal capping. Sides are blank party walls; the back has a roller door, a service door,
small hooded windows, a wall condenser, a flue and downpipes; the flat deck behind low side parapets carries
condensers and a skylight on deep lots.

LOD0: the above. LOD1: one quad per wall, shopfront / windows as quads offset 0.012 m, verandah roof and
fascia, parapet cap and deck.

Material slots (Unity remaps them by name): the house kit slots (house_wall = face brick, house_roof = deck,
house_trim, house_glass, house_glass_blind, house_door, house_concrete) plus shop_render, shop_awning,
shop_sign and shop_display. Wall and roof UVs are metres on the surface.
Exports shop_kit_LOD0.fbx and shop_kit_LOD1.fbx to <out_dir>. With <report_dir>, also writes stats.json and
Eevee previews there. Textures are reused from the house kit.
"""
import json
import math
import os
import random
import sys
import time

import bmesh
import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # Blender does not add the script folder
from building_parts import (BLIND, CONC, DOOR, GLASS, PLINTH, REVEAL, ROOF, SLOTS, TRIM, UP, WALL, Mesh, Wall,  # noqa: E402
                            frame_border, opening, plinth, tex_mat, wall_with_openings)

args = sys.argv[sys.argv.index("--") + 1:]
TEX, OUT = os.path.abspath(args[0]), os.path.abspath(args[1])
REPORT = os.path.abspath(args[2]) if len(args) > 2 else None
os.makedirs(OUT, exist_ok=True)
if REPORT:
    os.makedirs(REPORT, exist_ok=True)
T0 = time.time()

SHOP_SLOTS = SLOTS + ["shop_render", "shop_awning", "shop_sign", "shop_display"]
RENDER, AWNING, SIGN, DISPLAY = range(len(SLOTS), len(SHOP_SLOTS))

GF = 4.2           # ground floor (shop) floor to floor
UF = 3.3           # upper floor to floor
SF_HEAD = 3.35     # shopfront head (fascia band above to the first floor line)
SR = 0.3           # shopfront reveal depth
DR = 1.2           # entry door recess behind the glass line
PT = 0.25          # parapet thickness
DECK = 0.3         # roof deck above the top floor line
SIDE_PARA = 0.45   # side and back parapet above the deck
FRONT_PARA = {1: 1.4, 2: 1.2, 3: 1.1}
VD = 2.9           # verandah depth over the footpath (the footpath is 3.2 m)
V_IN, V_OUT = 3.85, 3.5
POST_D = 2.75


class ShopMesh(Mesh):
    """building_parts.Mesh with the shop slots appended; walls of rendered styles move to shop_render."""

    def __init__(self, mats, rendered):
        super().__init__(mats)
        self.rendered = rendered

    def finish(self, name):
        if self.rendered:
            for f in self.bm.faces:
                if f.material_index == WALL:
                    f.material_index = RENDER
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=0.0005)
        me = bpy.data.meshes.new(name)
        self.bm.to_mesh(me)
        self.bm.free()
        for s in SHOP_SLOTS:
            me.materials.append(self.mats[s])
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        return ob


# ---------- small helpers ----------
def wbox(m, w, u0, u1, d0, d1, z0, z1, mat, faces, top_mat=None, front_mat=None):
    """Box in a wall's frame. faces: f front (d1), b back (d0), l (u0), r (u1), t top, u underside."""
    n, t = w.n, w.t
    if "f" in faces:
        m.poly([w.p(u0, z0, d1), w.p(u1, z0, d1), w.p(u1, z1, d1), w.p(u0, z1, d1)], [(u0, z0), (u1, z0), (u1, z1), (u0, z1)],
               front_mat if front_mat is not None else mat, n)
    if "b" in faces:
        m.poly([w.p(u0, z0, d0), w.p(u1, z0, d0), w.p(u1, z1, d0), w.p(u0, z1, d0)], [(u0, z0), (u1, z0), (u1, z1), (u0, z1)], mat, -n)
    for key, u, nrm in (("l", u0, -t), ("r", u1, t)):
        if key in faces:
            m.poly([w.p(u, z0, d0), w.p(u, z0, d1), w.p(u, z1, d1), w.p(u, z1, d0)], [(d0, z0), (d1, z0), (d1, z1), (d0, z1)], mat, nrm)
    if "t" in faces:
        m.poly([w.p(u0, z1, d0), w.p(u1, z1, d0), w.p(u1, z1, d1), w.p(u0, z1, d1)], [(u0, d0), (u1, d0), (u1, d1), (u0, d1)],
               top_mat if top_mat is not None else mat, UP)
    if "u" in faces:
        m.poly([w.p(u0, z0, d0), w.p(u1, z0, d0), w.p(u1, z0, d1), w.p(u0, z0, d1)], [(u0, d0), (u1, d0), (u1, d1), (u0, d1)], mat, -UP)


def xbox(m, x0, x1, y0, y1, z0, z1, side, top):
    """World axis-aligned box without a bottom (roof items)."""
    for pts, nrm in (([(x0, y0), (x1, y0)], Vector((0, -1, 0))), ([(x1, y1), (x0, y1)], Vector((0, 1, 0))),
                     ([(x0, y1), (x0, y0)], Vector((-1, 0, 0))), ([(x1, y0), (x1, y1)], Vector((1, 0, 0)))):
        (ax, ay), (bx, by) = pts
        m.poly([Vector((ax, ay, z0)), Vector((bx, by, z0)), Vector((bx, by, z1)), Vector((ax, ay, z1))],
               [(0, z0), (1, z0), (1, z1), (0, z1)], side, nrm)
    m.poly([Vector((x0, y0, z1)), Vector((x1, y0, z1)), Vector((x1, y1, z1)), Vector((x0, y1, z1))],
           [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], top, UP)


def reveal(m, w, u0, u1, z0, z1, depth, floor_mat=CONC):
    """Reveal faces of a rectangular hole depth deep (sides, head, sill floor), facing into the hole."""
    r = -depth
    m.poly([w.p(u0, z0, 0), w.p(u0, z0, r), w.p(u0, z1, r), w.p(u0, z1, 0)], [(0, z0), (depth, z0), (depth, z1), (0, z1)], WALL, w.t)
    m.poly([w.p(u1, z0, 0), w.p(u1, z0, r), w.p(u1, z1, r), w.p(u1, z1, 0)], [(0, z0), (depth, z0), (depth, z1), (0, z1)], WALL, -w.t)
    m.poly([w.p(u0, z1, 0), w.p(u1, z1, 0), w.p(u1, z1, r), w.p(u0, z1, r)], [(u0, 0), (u1, 0), (u1, depth), (u0, depth)], WALL, -UP)
    if floor_mat is not None:
        m.poly([w.p(u0, z0, 0), w.p(u1, z0, 0), w.p(u1, z0, r), w.p(u0, z0, r)], [(u0, 0), (u1, 0), (u1, depth), (u0, depth)], floor_mat, UP)


def band(m, w, u0, u1, z0, z1, out=0.06, mat=CONC):
    """String course / cornice band projecting `out`, closed at both ends."""
    wbox(m, w, u0 - out, u1 + out, 0.0, out, z0, z1, mat, "flrtu")


def walls(hu, hv):
    c = [(-hu, -hv), (hu, -hv), (hu, hv), (-hu, hv)]
    return [Wall(c[k], c[(k + 1) % 4]) for k in range(4)]  # 0 front (-y), 1 east side, 2 back, 3 west side


def heights(n):
    top = GF + UF * (n - 1)
    deck = top + DECK
    return top, deck, deck + SIDE_PARA, top + FRONT_PARA[n]


# ---------- plan ----------
def make_plan(v):
    W, D, n, style = v["W"], v["D"], v["storeys"], v["style"]
    rng = random.Random(v["id"])
    units = 1 if W < 12 else (2 if W < 17 else 3)
    pier_end, pier_mid = 0.45, 0.5
    uw = (W - 2 * pier_end - (units - 1) * pier_mid) / units
    shopfronts = []
    for i in range(units):
        ua = pier_end + i * (uw + pier_mid)
        ub = ua + uw
        if uw >= 8.0:
            dc = (ua + ub) / 2
        elif rng.random() < 0.5:
            dc = ua + 0.25 + 0.55
        else:
            dc = ub - 0.25 - 0.55
        shopfronts.append({"ua": ua, "ub": ub, "door": (dc - 0.55, dc + 0.55)})
    # upper floors: sash windows (brick, render) or one ribbon per floor (modern)
    upper = []
    if style == "modern":
        for k in range(1, n):
            z0 = GF + UF * (k - 1)
            upper.append([(0.7, W - 0.7, z0 + 0.95, z0 + 2.35, "ribbon")])
    else:
        count = max(1, int(round((W - 1.0) / 2.5)))
        step = (W - 1.2) / count
        for k in range(1, n):
            z0 = GF + UF * (k - 1)
            ops = []
            for j in range(count):
                c = 0.6 + step * (j + 0.5)
                ops.append((c - 0.5, c + 0.5, z0 + 0.95, z0 + 2.65, "window"))
            upper.append(ops)
    # back: roller door on wide lots, a service door, small windows above
    back_ground = [(0.7, 1.6, PLINTH, PLINTH + 2.1, "door")]
    roller = (W / 2 - 1.5, W / 2 + 1.5) if W >= 10 else None
    back_upper = []
    for k in range(1, n):
        z0 = GF + UF * (k - 1)
        cs = [W * 0.3, W * 0.7] if W >= 10 else [W * 0.55]
        back_upper.append([(c - 0.45, c + 0.45, z0 + 1.2, z0 + 2.3, "window") for c in cs])
    return {"W": W, "D": D, "n": n, "style": style, "rng": rng, "shopfronts": shopfronts, "upper": upper,
            "back_ground": back_ground, "roller": roller, "back_upper": back_upper,
            "parapet_sign": style != "modern" and rng.random() < (0.6 if n == 1 else 0.3),
            "pediment": style == "brick" and W >= 10 and rng.random() < 0.6,
            "flue": rng.random() < 0.45, "wall_ac": rng.random() < 0.7}


# ---------- LOD0 pieces ----------
def shopfront0(m, w, sf, stall_mat):
    ua, ub = sf["ua"], sf["ub"]
    du0, du1 = sf["door"]
    reveal(m, w, ua, ub, PLINTH, SF_HEAD, SR)
    gd = -SR + 0.02            # glass line
    fw = 0.06
    # display spans: the unit minus the door bay
    spans = [(a, b) for a, b in ((ua, du0), (du1, ub)) if b - a > 0.3]
    for a, b in spans:
        wbox(m, w, a, b, -SR, -SR + 0.12, PLINTH, 0.62, stall_mat, "ft")          # stall riser
        wbox(m, w, a, b, -SR, -SR + 0.16, 0.62, 0.66, TRIM, "ftu")                # sill
        frame_border(m, w, a, b, 0.66, SF_HEAD, gd + 0.02, fw)
        w.rect(m, a + fw, b - fw, 2.77, 2.83, gd + 0.03, TRIM)                    # transom bar
        mull = max(0, int(round((b - a) / 1.9)) - 1)
        for j in range(1, mull + 1):
            u = a + (b - a) * j / (mull + 1)
            w.rect(m, u - 0.03, u + 0.03, 0.66 + fw, SF_HEAD - fw, gd + 0.03, TRIM)
        w.rect(m, a + fw, b - fw, 0.66 + fw, 2.77, gd, DISPLAY)
        w.rect(m, a + fw, b - fw, 2.83, SF_HEAD - fw, gd, GLASS)
    # recessed entry: glass returns, ceiling, tiled floor, framed glass door at the back
    zd = 2.6
    back = gd - DR
    m.poly([w.p(du0, PLINTH, gd), w.p(du0, PLINTH, back), w.p(du0, zd, back), w.p(du0, zd, gd)],
           [(0, 0), (DR, 0), (DR, zd), (0, zd)], DISPLAY, w.t)
    m.poly([w.p(du1, PLINTH, gd), w.p(du1, PLINTH, back), w.p(du1, zd, back), w.p(du1, zd, gd)],
           [(0, 0), (DR, 0), (DR, zd), (0, zd)], DISPLAY, -w.t)
    m.poly([w.p(du0, zd, gd), w.p(du1, zd, gd), w.p(du1, zd, back), w.p(du0, zd, back)],
           [(du0, 0), (du1, 0), (du1, DR), (du0, DR)], CONC, -UP)
    m.poly([w.p(du0, PLINTH, gd), w.p(du1, PLINTH, gd), w.p(du1, PLINTH, back), w.p(du0, PLINTH, back)],
           [(du0, 0), (du1, 0), (du1, DR), (du0, DR)], CONC, UP)
    frame_border(m, w, du0, du1, zd, SF_HEAD, gd + 0.02, fw)
    w.rect(m, du0 + fw, du1 - fw, zd + fw, SF_HEAD - fw, gd, GLASS)
    frame_border(m, w, du0, du1, PLINTH, zd, back + 0.02, fw)
    w.rect(m, du0 + fw, du1 - fw, PLINTH + fw, zd - fw, back, GLASS)
    w.rect(m, du0 + 0.15, du1 - 0.15, 1.0, 1.06, back + 0.04, TRIM)               # push bar


def verandah0(m, w, W, plan, rng):
    a, b = -0.05, W + 0.05
    # corrugated roof falling to the street, painted soffit below it
    m.poly([w.p(a, V_IN + 0.02, 0), w.p(b, V_IN + 0.02, 0), w.p(b, V_OUT, VD), w.p(a, V_OUT, VD)],
           [(a, 0), (b, 0), (b, VD), (a, VD)], AWNING, UP)
    m.poly([w.p(a, V_IN - 0.1, 0), w.p(b, V_IN - 0.1, 0), w.p(b, V_OUT - 0.12, VD), w.p(a, V_OUT - 0.12, VD)],
           [(a, 0), (b, 0), (b, VD), (a, VD)], CONC, -UP)
    for u, nrm in ((a, -w.t), (b, w.t)):
        m.poly([w.p(u, V_IN - 0.1, 0), w.p(u, V_OUT - 0.12, VD), w.p(u, V_OUT, VD), w.p(u, V_IN + 0.02, 0)],
               [(0, 0), (VD, 0), (VD, 0.12), (0, 0.12)], TRIM, nrm)
    # signwritten fascia board along the street edge
    wbox(m, w, a, b, VD - 0.05, VD + 0.03, V_OUT - 0.3, V_OUT + 0.06, SIGN, "flrt", top_mat=TRIM)
    # posts at the kerb side of the footpath
    count = max(2, int(math.ceil((W - 0.5) / 3.8)) + 1)
    for j in range(count):
        u = 0.25 + (W - 0.5) * j / (count - 1)
        wbox(m, w, u - 0.05, u + 0.05, POST_D - 0.05, POST_D + 0.05, 0.0, V_OUT - 0.3, TRIM, "fblr")
        wbox(m, w, u - 0.09, u + 0.09, POST_D - 0.09, POST_D + 0.09, 0.0, 0.12, CONC, "fblrt")
    # hanging signs under the verandah, one per shop unit (perpendicular to the facade)
    for sf in plan["shopfronts"]:
        uc = (sf["ua"] + sf["ub"]) / 2 + (rng.random() - 0.5) * 1.5
        wbox(m, w, uc - 0.025, uc + 0.025, 0.7, 1.9, 2.72, 3.08, SIGN, "flrtu")
        for d in (0.85, 1.75):
            wbox(m, w, uc - 0.01, uc + 0.01, d - 0.01, d + 0.01, 3.08, V_IN - 0.1 - (V_IN - V_OUT) * d / VD, TRIM, "fl")


def awning0(m, w, W):
    """Modern cantilevered awning: a concrete slab with a metal fascia band."""
    wbox(m, w, 0.0, W, 0.0, 2.2, 3.5, 3.72, CONC, "lrtu")
    w.rect(m, -0.02, W + 0.02, 3.42, 3.8, 2.21, SIGN)
    for u, nrm in ((-0.02, -w.t), (W + 0.02, w.t)):
        m.poly([w.p(u, 3.42, 2.2), w.p(u, 3.42, 2.21), w.p(u, 3.8, 2.21), w.p(u, 3.8, 2.2)], [(0, 0), (1, 0), (1, 1), (0, 1)], SIGN, nrm)


def ribbon(m, w, o, rng):
    u0, u1, z0, z1, _ = o
    reveal(m, w, u0, u1, z0, z1, REVEAL, floor_mat=TRIM)
    fd, gd, fw = -REVEAL + 0.05, -REVEAL + 0.02, 0.05
    frame_border(m, w, u0, u1, z0, z1, fd, fw)
    panes = max(2, int(round((u1 - u0) / 1.5)))
    step = (u1 - u0) / panes
    for j in range(panes):
        a = u0 + step * j
        if j:
            w.rect(m, a - 0.03, a + 0.03, z0 + fw, z1 - fw, fd + 0.01, TRIM)
        w.rect(m, a + (fw if j == 0 else 0.03), a + step - (fw if j == panes - 1 else 0.03), z0 + fw, z1 - fw, gd,
               BLIND if rng.random() < 0.3 else GLASS)


def surround(m, w, o):
    """Moulded render surround and sill around a sash window."""
    u0, u1, z0, z1 = o[:4]
    s = 0.12
    for a0, a1, b0, b1 in ((u0 - s, u1 + s, z1, z1 + s), (u0 - s, u0, z0, z1), (u1, u1 + s, z0, z1)):
        wbox(m, w, a0, a1, 0.0, 0.04, b0, b1, CONC, "flrt")
    wbox(m, w, u0 - s - 0.05, u1 + s + 0.05, 0.0, 0.08, z0 - 0.12, z0, CONC, "flrtu")


def front0(m, w, plan, rng):
    W, n, style = plan["W"], plan["n"], plan["style"]
    top, deck, side_top, ptop = heights(n)
    stall = {"brick": WALL, "render": WALL, "modern": CONC}[style]
    wall_with_openings(m, w, PLINTH, GF, [(sf["ua"], sf["ub"], PLINTH, SF_HEAD) for sf in plan["shopfronts"]])
    for sf in plan["shopfronts"]:
        shopfront0(m, w, sf, stall)
    for k, ops in enumerate(plan["upper"], start=1):
        z0 = GF + UF * (k - 1)
        wall_with_openings(m, w, z0, z0 + UF, [o[:4] for o in ops])
        for o in ops:
            if o[4] == "ribbon":
                ribbon(m, w, o, rng)
            else:
                opening(m, w, o[:5], rng)
                if style == "brick":
                    wbox(m, w, o[0] - 0.12, o[1] + 0.12, 0.0, 0.16, o[3] + 0.02, o[3] + 0.2, CONC, "flrtu")
                else:
                    surround(m, w, o)
        if style != "modern":
            band(m, w, 0.0, W, z0 + 0.02, z0 + 0.2)
    # parapet: front face, inner face, end caps above the side parapets
    w.rect(m, 0.0, W, top, ptop, 0.0, WALL)
    m.poly([w.p(0, deck, -PT), w.p(W, deck, -PT), w.p(W, ptop, -PT), w.p(0, ptop, -PT)],
           [(0, deck), (W, deck), (W, ptop), (0, ptop)], WALL, -w.n)
    for u, nrm in ((0.0, -w.t), (W, w.t)):
        m.poly([w.p(u, side_top, 0), w.p(u, side_top, -PT), w.p(u, ptop, -PT), w.p(u, ptop, 0)],
               [(0, side_top), (PT, side_top), (PT, ptop), (0, ptop)], WALL, nrm)
    if style == "modern":
        awning0(m, w, W)
        wbox(m, w, -0.03, W + 0.03, -PT - 0.03, 0.04, ptop, ptop + 0.06, TRIM, "flrtu")
        if n == 1:
            w.rect(m, 0.4, W - 0.4, top + 0.25, ptop - 0.2, 0.012, SIGN)
        return
    verandah0(m, w, W, plan, rng)
    band(m, w, 0.0, W, top + 0.08, top + 0.32, out=0.18)                           # cornice
    wbox(m, w, -0.05, W + 0.05, -PT - 0.04, 0.06, ptop, ptop + 0.08, CONC, "flrtu")  # capping
    if plan["parapet_sign"]:
        half = min(W * 0.36, 4.5)
        zs0 = top + 0.45
        wbox(m, w, W / 2 - half, W / 2 + half, 0.0, 0.05, zs0, min(ptop - 0.1, zs0 + 0.7), SIGN, "flrtu")
    if plan["pediment"]:
        pw = min(4.0, W * 0.32)
        wbox(m, w, W / 2 - pw / 2, W / 2 + pw / 2, -PT, 0.0, ptop + 0.08, ptop + 0.7, WALL, "flrt")
        wbox(m, w, W / 2 - pw / 2 - 0.06, W / 2 + pw / 2 + 0.06, -PT - 0.04, 0.06, ptop + 0.7, ptop + 0.78, CONC, "flrtu")
        for u in (0.0, W - 0.45):   # end piers rising through the capping
            wbox(m, w, u, u + 0.45, -PT, 0.05, ptop + 0.08, ptop + 0.4, WALL, "flrt")


def back0(m, w, plan, rng):
    W, n = plan["W"], plan["n"]
    top, deck, side_top, ptop = heights(n)
    ops = [o[:4] for o in plan["back_ground"]]
    if plan["roller"]:
        ops.append((plan["roller"][0], plan["roller"][1], PLINTH, 3.0))
    for lst in plan["back_upper"]:
        ops += [o[:4] for o in lst]
    wall_with_openings(m, w, PLINTH, side_top, ops)
    for o in plan["back_ground"]:
        opening(m, w, o, rng)
    for lst in plan["back_upper"]:
        for o in lst:
            opening(m, w, o, rng)
            wbox(m, w, o[0] - 0.1, o[1] + 0.1, 0.0, 0.2, o[3] + 0.03, o[3] + 0.11, CONC, "flrtu")
    if plan["roller"]:
        a, b = plan["roller"]
        reveal(m, w, a, b, PLINTH, 3.0, 0.15)
        w.rect(m, a, b, PLINTH, 3.0, -0.14, TRIM)
        z = PLINTH + 0.25
        while z < 2.9:
            w.rect(m, a, b, z, z + 0.04, -0.13, CONC)
            z += 0.3
        wbox(m, w, a - 0.12, b + 0.12, 0.0, 0.32, 3.0, 3.42, TRIM, "flrtu")
    if plan["wall_ac"]:
        u = 2.0 if W < 10 else W * 0.18
        wbox(m, w, u, u + 0.85, 0.02, 0.36, 2.35, 3.0, TRIM, "flrtu")
    if plan["flue"]:
        u = W - 1.2
        wbox(m, w, u, u + 0.3, 0.05, 0.35, 2.2, side_top + 1.1, TRIM, "flrt")
    for u in (0.3, W - 0.3):   # downpipes at the back corners
        wbox(m, w, u - 0.045, u + 0.045, 0.025, 0.115, 0.0, side_top, TRIM, "flr")
    # parapet inner face and metal capping
    m.poly([w.p(0, deck, -PT), w.p(W, deck, -PT), w.p(W, side_top, -PT), w.p(0, side_top, -PT)],
           [(0, deck), (W, deck), (W, side_top), (0, side_top)], WALL, -w.n)
    wbox(m, w, -0.03, W + 0.03, -PT - 0.03, 0.04, side_top, side_top + 0.06, TRIM, "flrtu")


def side0(m, w, plan):
    top, deck, side_top, ptop = heights(plan["n"])
    L = w.length
    w.rect(m, 0.0, L, PLINTH, side_top, 0.0, WALL)
    m.poly([w.p(PT, deck, -PT), w.p(L - PT, deck, -PT), w.p(L - PT, side_top, -PT), w.p(PT, side_top, -PT)],
           [(PT, deck), (L - PT, deck), (L - PT, side_top), (PT, side_top)], WALL, -w.n)
    wbox(m, w, PT, L - PT, -PT - 0.03, 0.04, side_top, side_top + 0.06, TRIM, "flrtu")


def roof0(m, hu, hv, plan, rng):
    W, D, n = plan["W"], plan["D"], plan["n"]
    top, deck, side_top, ptop = heights(n)
    x, y = hu - PT, hv - PT
    m.poly([Vector((-x, -y, deck)), Vector((x, -y, deck)), Vector((x, y, deck)), Vector((-x, y, deck))],
           [(-x, -y), (x, -y), (x, y), (-x, y)], ROOF, UP)
    for _ in range(rng.randint(1, 3)):
        cx = rng.uniform(-hu + 1.4, hu - 1.4)
        cy = rng.uniform(-hv + 4.0, hv - 2.0)
        xbox(m, cx - 0.45, cx + 0.45, cy - 0.3, cy + 0.3, deck, deck + rng.choice((0.6, 0.75, 0.9)), TRIM, TRIM)
    if D >= 30 and W >= 10 and rng.random() < 0.7:
        cy = rng.uniform(-hv + 6.0, hv - 6.0)
        xbox(m, -1.2, 1.2, cy - 1.6, cy + 1.6, deck, deck + 0.35, TRIM, GLASS)


# ---------- LOD1 ----------
def build_lod1(m, ws, hu, hv, plan):
    W, D, n, style = plan["W"], plan["D"], plan["n"], plan["style"]
    top, deck, side_top, ptop = heights(n)
    front, east, back, west = ws
    front.rect(m, 0.0, W, PLINTH, ptop, 0.0, WALL)
    for sf in plan["shopfronts"]:
        front.rect(m, sf["ua"], sf["ub"], PLINTH, SF_HEAD, 0.012, DISPLAY)
    for ops in plan["upper"]:
        for o in ops:
            front.rect(m, o[0], o[1], o[2], o[3], 0.012, GLASS)
    if style == "modern":
        wbox(m, front, 0.0, W, 0.0, 2.2, 3.5, 3.72, CONC, "lrtu", )
        front.rect(m, -0.02, W + 0.02, 3.42, 3.8, 2.21, SIGN)
    else:
        a, b = -0.05, W + 0.05
        m.poly([front.p(a, V_IN, 0), front.p(b, V_IN, 0), front.p(b, V_OUT, VD), front.p(a, V_OUT, VD)],
               [(a, 0), (b, 0), (b, VD), (a, VD)], AWNING, UP)
        m.poly([front.p(a, V_IN, 0), front.p(b, V_IN, 0), front.p(b, V_OUT, VD), front.p(a, V_OUT, VD)],
               [(a, 0), (b, 0), (b, VD), (a, VD)], CONC, -UP)
        front.rect(m, a, b, V_OUT - 0.3, V_OUT + 0.06, VD + 0.03, SIGN)
        if plan["parapet_sign"]:
            half = min(W * 0.36, 4.5)
            front.rect(m, W / 2 - half, W / 2 + half, top + 0.45, min(ptop - 0.1, top + 1.15), 0.05, SIGN)
    m.poly([front.p(0, ptop, 0), front.p(W, ptop, 0), front.p(W, ptop, -PT), front.p(0, ptop, -PT)],
           [(0, 0), (W, 0), (W, PT), (0, PT)], CONC, UP)
    m.poly([front.p(0, deck, -PT), front.p(W, deck, -PT), front.p(W, ptop, -PT), front.p(0, ptop, -PT)],
           [(0, deck), (W, deck), (W, ptop), (0, ptop)], WALL, -front.n)
    for u, nrm in ((0.0, -front.t), (W, front.t)):
        m.poly([front.p(u, side_top, 0), front.p(u, side_top, -PT), front.p(u, ptop, -PT), front.p(u, ptop, 0)],
               [(0, side_top), (PT, side_top), (PT, ptop), (0, ptop)], WALL, nrm)
    for w in (east, back, west):
        w.rect(m, 0.0, w.length, PLINTH, side_top, 0.0, WALL)
    if plan["roller"]:
        back.rect(m, plan["roller"][0], plan["roller"][1], PLINTH, 3.0, 0.012, TRIM)
    x, y = hu, hv
    m.poly([Vector((-x, -y + PT, side_top)), Vector((x, -y + PT, side_top)), Vector((x, y, side_top)), Vector((-x, y, side_top))],
           [(-x, -y), (x, -y), (x, y), (-x, y)], ROOF, UP)


# ---------- build ----------
def build(v, lod, plan):
    hu, hv = v["W"] / 2, v["D"] / 2
    ws = walls(hu, hv)
    m = ShopMesh(MATS, v["style"] != "brick")
    plinth(m, ws)
    if lod == 0:
        rng = random.Random(v["id"] + "f")
        front0(m, ws[0], plan, rng)
        side0(m, ws[1], plan)
        back0(m, ws[2], plan, rng)
        side0(m, ws[3], plan)
        roof0(m, hu, hv, plan, random.Random(v["id"] + "r"))
    else:
        build_lod1(m, ws, hu, hv, plan)
    return m.finish(f"shop_{v['id']}_LOD{lod}")


# ---------- materials (Blender preview only; Unity makes its own) ----------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
MATS = {
    "house_wall": tex_mat(TEX, "house_wall", "Bricks105", (2.4, 1.2), tint=(0.95, 0.62, 0.5)),
    "house_roof": tex_mat(TEX, "house_roof", None, None, tint=(0.5, 0.5, 0.49), rough=0.85),
    "house_trim": tex_mat(TEX, "house_trim", None, None, tint=(0.74, 0.75, 0.76), rough=0.4),
    "house_glass": tex_mat(TEX, "house_glass", None, None, tint=(0.03, 0.035, 0.04), rough=0.05),
    "house_glass_blind": tex_mat(TEX, "house_glass_blind", None, None, tint=(0.55, 0.52, 0.46), rough=0.3),
    "house_door": tex_mat(TEX, "house_door", None, None, tint=(0.22, 0.12, 0.06), rough=0.5),
    "house_concrete": tex_mat(TEX, "house_concrete", "Plaster001", (2.0, 2.0), tint=(0.8, 0.78, 0.74), rough=0.9),
    "shop_render": tex_mat(TEX, "shop_render", "Plaster001", (2.0, 2.0), tint=(0.93, 0.86, 0.72), rough=0.85),
    "shop_awning": tex_mat(TEX, "shop_awning", "CorrugatedSteel005", (1.0, 1.0), tint=(0.62, 0.65, 0.68), rough=0.45),
    "shop_sign": tex_mat(TEX, "shop_sign", None, None, tint=(0.12, 0.25, 0.42), rough=0.4),
    "shop_display": tex_mat(TEX, "shop_display", None, None, tint=(0.1, 0.11, 0.12), rough=0.05),
}

# ---------- variants ----------
VARIANTS = []
for style in ("brick", "render", "modern"):
    for storeys in (1, 2, 3):
        for D in (24, 34):
            for W in (7, 10, 14, 20):
                VARIANTS.append({"id": f"{style}_{storeys}s_{D * 10}x{W * 10}", "style": style, "W": float(W),
                                 "D": float(D), "storeys": storeys})

stats = {"groundFloor": GF, "upperFloor": UF, "frontParapetTop": {n: round(heights(n)[3], 3) for n in (1, 2, 3)},
         "variants": []}
objs0, objs1 = [], []
for v in VARIANTS:
    plan = make_plan(v)
    entry = {"id": v["id"], "n": v["storeys"], "D": v["D"], "W": v["W"], "units": len(plan["shopfronts"])}
    for lod in (0, 1):
        ob = build(v, lod, plan)
        ob.data.calc_loop_triangles()
        entry[f"trisLOD{lod}"] = len(ob.data.loop_triangles)
        (objs0 if lod == 0 else objs1).append(ob)
        zs = [vt.co.z for vt in ob.data.vertices]
        ptop = heights(v["storeys"])[3]
        assert any(abs(z - ptop) < 1e-4 for z in zs), "front parapet top missing"
        assert max(zs) <= ptop + 1.6, (v["id"], max(zs))
        if lod == 0:
            entry["parapetTop"] = round(ptop, 3)
            entry["maxZ"] = round(max(zs), 3)
            xs = [vt.co.x for vt in ob.data.vertices]
            ys = [vt.co.y for vt in ob.data.vertices]
            entry["boundsX"] = [round(min(xs), 2), round(max(xs), 2)]
            entry["boundsY"] = [round(min(ys), 2), round(max(ys), 2)]
    stats["variants"].append(entry)
    print("BUILT", entry["id"], entry["trisLOD0"], entry["trisLOD1"], flush=True)

for objs, name in ((objs0, "shop_kit_LOD0.fbx"), (objs1, "shop_kit_LOD1.fbx")):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, name), use_selection=True,
                             apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y",
                             mesh_smooth_type="FACE", use_custom_props=False, path_mode="STRIP")
stats["buildSeconds"] = round(time.time() - T0, 1)
if REPORT:
    with open(os.path.join(REPORT, "stats.json"), "w", encoding="utf-8") as f:
        json.dump(stats, f, indent=1)

# ---------- preview renders: a short row of shops along a street ----------
if REPORT:
    allobjs = objs0 + objs1
    for o in allobjs:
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
    bmesh.ops.create_grid(gbm, x_segments=1, y_segments=1, size=200)
    gbm.to_mesh(gme)
    gm = bpy.data.materials.new("gm")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.32, 0.32, 0.31, 1)
    gme.materials.append(gm)
    scene.collection.objects.link(bpy.data.objects.new("ground", gme))
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam.data.lens = 24
    scene.render.resolution_x, scene.render.resolution_y = 1280, 720
    by_name = {o.name: o for o in allobjs}
    row = os.environ.get("SHOP_PREVIEW_ROW",
                         "brick_1s_240x100,render_2s_240x70,modern_1s_240x140,brick_2s_340x140,render_1s_240x100,"
                         "brick_3s_340x100,modern_2s_240x70,render_1s_340x200").split(",")
    for lod in (0, 1):
        x = 0.0
        shown = []
        for vid in row:
            v = next(e for e in VARIANTS if e["id"] == vid)
            o = by_name[f"shop_{vid}_LOD{lod}"]
            o.location = (x + v["W"] / 2, v["D"] / 2, 0)
            o.hide_render = False
            shown.append(o)
            x += v["W"]
        views = (("street", (x * 0.25, -14.0, 1.7), (x * 0.45, 0, 4.0)),
                 ("oblique", (-6.0, -18.0, 9.0), (x * 0.35, 6.0, 3.5)),
                 ("high", (x * 0.5, -45.0, 38.0), (x * 0.5, 10.0, 0.0)),
                 ("back", (x * 0.7, 60.0, 14.0), (x * 0.5, 20.0, 3.0)))
        for view, loc, tgt in views:
            cam.location = loc
            cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
            scene.render.filepath = os.path.join(REPORT, f"row-{view}-LOD{lod}.png")
            bpy.ops.render.render(write_still=True)
        for o in shown:
            o.hide_render = True
            o.location = (0, 0, 0)
print("STATS", json.dumps({e["id"]: (e["trisLOD0"], e["trisLOD1"]) for e in stats["variants"]}))
print("BUILD_SECONDS", stats["buildSeconds"])
