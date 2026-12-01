"""Build the stage 9-2 mid-rise kit: 2-8 storey flat-roof face-brick apartment blocks.

blender -b --factory-startup -P scripts/blender/build_midrise.py -- <texture_dir> <out_dir> [<report_dir>]

Direction 2 (Australian regional town / North American garden apartments, 1960s-90s walk-ups; the 5-8 storey
rungs are the same slab as taller town-centre blocks). One building type as a parametric size ladder: storeys
{2, 3, 4, 5, 6, 7, 8} x depth D {12, 16} m x length W {40, 56, 78, 110, 154} m = 70 variants (the 2-4 storey
rungs are unchanged from the first 30-variant kit; each variant seeds its own random generator from its id).
Unity picks the nearest variant and scales X / Z by at most about 20 percent (never Y).
Units are metres; the floor is z = 0, the long side runs along X, the front (balcony side) faces -Y, the origin
is the footprint centre on the floor and a concrete plinth hangs to z = -1.5 to cover sloped ground. Floor to
floor is 3.0 m, the roof deck is 0.35 m above the top ceiling line and the parapet top is storeys * 3 + 1.2 m.

Plan: bays of about 3.6 m along X, two bays per flat, four bays per stair core (two flats per floor on each
side of it), brick piers close both ends. Front (-Y): per flat one cantilevered concrete balcony slab with an
open metal railing (house_trim frame, house_glass_blind infill panels) in front of a sliding door, and a
bedroom window in the other bay. Back (+Y): mixed bedroom / kitchen / bathroom windows with thin concrete
hoods, and a 0.5 m recessed full-height stair core (ground entry door and canopy, a glazed vertical strip with
house_trim mullions and transoms and concrete spandrels). Ends (+-X): blank brick with one small hooded window
per floor and corner downpipes. Concrete slab-edge bands wrap each floor level; a brick parapet with metal
capping closes a flat deck carrying roof-access hatches and a few condenser boxes.

LOD0: brick walls with openings (reveals, aluminium frames, glass or blinds, brick sills via building_parts),
balcony slabs with railings, window hoods, slab bands, parapet, capping, roof items.
LOD1: the same silhouette: one brick quad per wall, windows / doors as quads offset 0.012 m, balcony slabs and
railing panels as simple outward boxes, slab bands as quads, deck, parapet and capping.

Material slots (Unity remaps them by name): house_wall, house_roof, house_trim, house_glass,
house_glass_blind, house_door, house_concrete. Wall and roof UVs are metres on the surface.
Exports midrise_kit_LOD0.fbx and midrise_kit_LOD1.fbx to <out_dir>. With <report_dir>, also writes stats.json
and Eevee previews there. Textures are reused from the house kit (flat or nested folder layout).
"""
import copy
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
from building_parts import (BLIND, CONC, DOOR, GLASS, PLINTH, REVEAL, ROOF, TRIM, UP, WALL, Mesh, Wall,  # noqa: E402
                            frame_border, opening, plinth, tex_mat, wall_with_openings)

args = sys.argv[sys.argv.index("--") + 1:]
TEX, OUT = os.path.abspath(args[0]), os.path.abspath(args[1])
REPORT = os.path.abspath(args[2]) if len(args) > 2 else None
os.makedirs(OUT, exist_ok=True)
if REPORT:
    os.makedirs(REPORT, exist_ok=True)
T0 = time.time()

FLOOR = 3.0        # floor to floor
BAND_H = 0.25      # slab-edge band height (top at the floor line)
BAND_OUT = 0.04    # slab-edge band projection
RECESS = 0.5       # stair core recess
CORE_W = 2.4       # stair core width
PARAPET = 1.15     # brick parapet top above the top floor line
CAP_TOP = 1.2      # metal capping top above the top floor line (= parapet top of the brief)
DECK = 0.35        # roof deck above the top floor line
PARA_T = 0.2       # parapet thickness
BAL_D = 1.3        # balcony depth
SLAB_T = 0.18      # balcony slab thickness
PIER = 1.2         # end brick pier


# ---------- small helpers ----------
class FixedRng:
    """random() always returns v (v < 0.35 gives frosted/blind glass in opening(), 0.99 gives clear glass)."""

    def __init__(self, v):
        self.v = v

    def random(self):
        return self.v


def shifted(w, d):
    s = copy.copy(w)
    s.a = w.a + w.n * d
    return s


def seg_complement(L, rs):
    segs, cur = [], 0.0
    for a, b in sorted(rs):
        if a > cur + 1e-9:
            segs.append((cur, a))
        cur = b
    if cur < L - 1e-9:
        segs.append((cur, L))
    return segs


def wbox(m, w, u0, u1, d0, d1, z0, z1, mat, faces, top_mat=None):
    """Box in a wall's frame. faces: f front (d1), b back (d0), l (u0), r (u1), t top, u underside."""
    n, t = w.n, w.t
    if "f" in faces:
        m.poly([w.p(u0, z0, d1), w.p(u1, z0, d1), w.p(u1, z1, d1), w.p(u0, z1, d1)], [(u0, z0), (u1, z0), (u1, z1), (u0, z1)], mat, n)
    if "b" in faces:
        m.poly([w.p(u0, z0, d0), w.p(u1, z0, d0), w.p(u1, z1, d0), w.p(u0, z1, d0)], [(u0, z0), (u1, z0), (u1, z1), (u0, z1)], mat, -n)
    for key, u, nrm in (("l", u0, -t), ("r", u1, t)):
        if key in faces:
            m.poly([w.p(u, z0, d0), w.p(u, z0, d1), w.p(u, z1, d1), w.p(u, z1, d0)], [(d0, z0), (d1, z0), (d1, z1), (d0, z1)], mat, nrm)
    if "t" in faces:
        m.poly([w.p(u0, z1, d0), w.p(u1, z1, d0), w.p(u1, z1, d1), w.p(u0, z1, d1)], [(u0, d0), (u1, d0), (u1, d1), (u0, d1)], top_mat if top_mat is not None else mat, UP)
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


def band(m, w, u0, u1, z0, z1, ext0=0.0, ext1=0.0, cap0=False, cap1=False):
    """Concrete slab-edge band projecting BAND_OUT; ext extends round a corner, cap closes an interrupted end."""
    P = BAND_OUT
    a, b = u0 - ext0, u1 + ext1
    w.rect(m, a, b, z0, z1, P, CONC)
    for z, nrm in ((z1, UP), (z0, -UP)):
        m.poly([w.p(a, z, P), w.p(b, z, P), w.p(u1, z, 0), w.p(u0, z, 0)], [(a, P), (b, P), (u1, 0), (u0, 0)], CONC, nrm)
    if cap0:
        m.poly([w.p(u0, z0, 0), w.p(u0, z0, P), w.p(u0, z1, P), w.p(u0, z1, 0)], [(0, z0), (P, z0), (P, z1), (0, z1)], CONC, -w.t)
    if cap1:
        m.poly([w.p(u1, z0, 0), w.p(u1, z0, P), w.p(u1, z1, P), w.p(u1, z1, 0)], [(0, z0), (P, z0), (P, z1), (0, z1)], CONC, w.t)


def hood(m, w, o):
    """Thin flat concrete hood over a window (~0.2 m projection, 0.08 m thick, a little wider than the opening)."""
    u0, u1, z0, z1, kind = o[:5]
    wbox(m, w, u0 - 0.1, u1 + 0.1, 0.0, 0.2, z1 + 0.03, z1 + 0.11, CONC, "frltu")


# ---------- plan ----------
def make_plan(v):
    W, D, n = v["W"], v["D"], v["storeys"]
    rng = random.Random(v["id"])
    nb = max(4, int(round((W - 2 * PIER) / 3.6 / 4)) * 4)
    b = (W - 2 * PIER) / nb
    ops = [[[] for _ in range(n)] for _ in range(4)]   # per wall (front, east, back, west), per storey
    cores, balconies = [], []
    zf = lambda k: PLINTH if k == 0 else FLOOR * k
    for i in range(nb):
        u0 = PIER + i * b
        c = u0 + b / 2
        r, j = i % 4, i // 4
        cc = PIER + (4 * j + 2) * b
        # front: window | balcony balcony | window around each core line
        for k in range(n):
            if r in (0, 3):
                ww = min(1.8, b - 1.1)
                ops[0][k].append((c - ww / 2, c + ww / 2, zf(k) + 0.9, zf(k) + 2.15, "window"))
            else:
                sw = min(2.4, b - 0.7)
                zs = zf(k) + (0.03 if k else 0.0)
                ops[0][k].append((c - sw / 2, c + sw / 2, zs, zs + 2.1, "slider"))
        if r in (1, 2):
            balconies.append((c, min(3.0, b - 0.4)))
        # back: mixed windows, small high ones beside the core
        if r in (0, 3):
            kit = rng.random() < 0.5
            hw, sill, h = (0.8, 0.95, 1.1) if kit else (0.65, 0.9, 1.2)
            for k in range(n):
                ops[2][k].append((c - hw, c + hw, zf(k) + sill, zf(k) + sill + h, "window"))
        else:
            free = (u0, cc - CORE_W / 2) if r == 1 else (cc + CORE_W / 2, u0 + b)
            fw = free[1] - free[0]
            if fw > 0.8:
                hw = min(0.45, (fw - 0.5) / 2)
                cx = (free[0] + free[1]) / 2
                sill, h = (1.55, 0.6) if rng.random() < 0.6 else (1.45, 0.7)
                for k in range(n):
                    ops[2][k].append((cx - hw, cx + hw, zf(k) + sill, zf(k) + sill + h, "window"))
        if r == 1:
            cores.append(cc)
    # end walls: one small window per floor near the centre
    for wi in (1, 3):
        for k in range(n):
            ops[wi][k].append((D / 2 - 0.5, D / 2 + 0.5, zf(k) + 1.0, zf(k) + 2.1, "window"))
    # back wall coordinates run along -X: convert from front u
    ops[2] = [[(W - o[1], W - o[0], o[2], o[3], o[4]) for o in lst] for lst in ops[2]]
    recess = {2: [(W - (cc + CORE_W / 2), W - (cc - CORE_W / 2)) for cc in cores]}
    core_u = [W - cc for cc in cores]   # back-wall u of each core centre
    return {"W": W, "D": D, "n": n, "b": b, "nb": nb, "ops": ops, "cores": cores, "core_u": core_u,
            "balconies": balconies, "recess": recess, "rng": rng}


# ---------- LOD0 pieces ----------
def balcony0(m, w, c, bw, zt):
    u0, u1 = c - bw / 2, c + bw / 2
    P = BAND_OUT
    wbox(m, w, u0, u1, P, BAL_D, zt - SLAB_T, zt, CONC, "flrtu")      # slab: front edge, sides, top, underside
    zr = zt + 1.0
    pw = 0.05
    # open metal railing: thin posts, top rail, infill panels (house_glass_blind) set between posts
    for u in (u0 + 0.04, (u0 + u1) / 2, u1 - 0.04):                    # front posts
        wbox(m, w, u - pw / 2, u + pw / 2, BAL_D - 0.05 - pw / 2, BAL_D - 0.05 + pw / 2, zt, zr, TRIM, "flr")
    for u in (u0 + 0.04, u1 - 0.04):                                   # side posts at the wall
        wbox(m, w, u - pw / 2, u + pw / 2, 0.0, pw, zt, zr, TRIM, "fl" if u < c else "fr")
    dp = BAL_D - 0.05
    wbox(m, w, u0 + 0.015, u1 - 0.015, dp - pw / 2, dp + pw / 2, zr - 0.04, zr + 0.02, TRIM, "ftb")   # front top rail
    for u in (u0 + 0.04, u1 - 0.04):
        out = -1 if u < c else 1
        wbox(m, w, u - pw / 2, u + pw / 2, pw, dp - pw / 2, zr - 0.04, zr + 0.02, TRIM, "lt" if out < 0 else "rt")
    # infill panels: front panel (out + in), side panels (out + in)
    zp0, zp1 = zt + 0.1, zr - 0.06
    m.poly([w.p(u0 + 0.065, zp0, dp + 0.012), w.p(u1 - 0.065, zp0, dp + 0.012), w.p(u1 - 0.065, zp1, dp + 0.012), w.p(u0 + 0.065, zp1, dp + 0.012)],
           [(0, 0), (1, 0), (1, 1), (0, 1)], BLIND, w.n)
    m.poly([w.p(u0 + 0.065, zp0, dp - 0.012), w.p(u1 - 0.065, zp0, dp - 0.012), w.p(u1 - 0.065, zp1, dp - 0.012), w.p(u0 + 0.065, zp1, dp - 0.012)],
           [(0, 0), (1, 0), (1, 1), (0, 1)], BLIND, -w.n)
    for u, s in ((u0 + 0.04, -1), (u1 - 0.04, 1)):
        for off, nrm in ((s * 0.012, w.t * s), (-s * 0.012, -w.t * s)):
            m.poly([w.p(u + off, zp0, 0.06), w.p(u + off, zp0, dp - 0.03), w.p(u + off, zp1, dp - 0.03), w.p(u + off, zp1, 0.06)],
                   [(0, 0), (1, 0), (1, 1), (0, 1)], BLIND, nrm)


def patio0(m, w, c, bw):
    u0, u1 = c - bw / 2, c + bw / 2
    wbox(m, w, u0, u1, 0.0, BAL_D, -0.4, PLINTH - 0.04, CONC, "flrt")


def core0(m, w, wr, uc, zr_top, n, rng_clear):
    """Stair core in the recessed wall: entry door, canopy, entry pad, glazed vertical strip."""
    # entry door
    opening(m, wr, (uc - 0.68, uc + 0.68, PLINTH, PLINTH + 2.1, "door"), rng_clear)
    # canopy and entry pad
    wbox(m, w, uc - 1.3, uc + 1.3, -RECESS, 0.9, PLINTH + 2.43, PLINTH + 2.55, CONC, "flrtu")
    wbox(m, w, uc - 1.0, uc + 1.0, -RECESS + 0.05, 1.0, -0.4, PLINTH - 0.04, CONC, "flrt")
    # glazed strip with trim mullions and transoms, concrete spandrels at the floor lines
    s0, s1 = uc - 0.8, uc + 0.8
    z0, z1 = FLOOR, FLOOR * n - 0.45
    if z1 - z0 < 1.0:
        return
    r = -REVEAL
    d0 = -RECESS
    m.poly([wr.p(s0, z0, 0), wr.p(s0, z0, r), wr.p(s0, z1, r), wr.p(s0, z1, 0)], [(0, z0), (REVEAL, z0), (REVEAL, z1), (0, z1)], WALL, wr.t)
    m.poly([wr.p(s1, z0, 0), wr.p(s1, z0, r), wr.p(s1, z1, r), wr.p(s1, z1, 0)], [(0, z0), (REVEAL, z0), (REVEAL, z1), (0, z1)], WALL, -wr.t)
    m.poly([wr.p(s0, z1, 0), wr.p(s1, z1, 0), wr.p(s1, z1, r), wr.p(s0, z1, r)], [(s0, 0), (s1, 0), (s1, REVEAL), (s0, REVEAL)], WALL, -UP)
    m.poly([wr.p(s0, z0, 0), wr.p(s1, z0, 0), wr.p(s1, z0, r), wr.p(s0, z0, r)], [(s0, 0), (s1, 0), (s1, REVEAL), (s0, REVEAL)], CONC, UP)
    fd, gd, fw = r + 0.05, r + 0.02, 0.06
    # horizontal cuts: spandrels at the floor lines inside the strip, transoms mid-storey
    ivs = []   # (za, zb, kind)
    cur = z0
    for k in range(1, n):
        zl = FLOOR * k
        if zl - BAND_H > cur + 0.3 and zl < z1 - 0.2:
            ivs.append((cur, zl - BAND_H, "glass"))
            ivs.append((zl - BAND_H, zl, "span"))
            cur = zl
        zm = zl + FLOOR / 2
        if zm < z1 - 0.3 and zm > cur + 0.3:
            ivs.append((cur, zm, "glass"))
            cur = zm
    ivs.append((cur, z1, "glass"))
    wr.rect(m, s0, s1, z0, z0 + fw, fd, TRIM)
    wr.rect(m, s0, s1, z1 - fw, z1, fd, TRIM)
    wr.rect(m, s0, s0 + fw, z0 + fw, z1 - fw, fd, TRIM)
    wr.rect(m, s1 - fw, s1, z0 + fw, z1 - fw, fd, TRIM)
    mid = uc
    wr.rect(m, mid - 0.035, mid + 0.035, z0 + fw, z1 - fw, fd + 0.01, TRIM)
    for za, zb, kind in ivs:
        za2, zb2 = max(za, z0 + fw), min(zb, z1 - fw)
        if kind == "span":
            wr.rect(m, s0 + fw, s1 - fw, za2, zb2, gd, CONC)
            continue
        wr.rect(m, s0 + fw, mid - 0.035, za2, zb2, gd, GLASS)
        wr.rect(m, mid + 0.035, s1 - fw, za2, zb2, gd, GLASS)
        if zb < z1 - 1e-6:
            wr.rect(m, s0 + fw, s1 - fw, zb - 0.035, zb + 0.035, fd + 0.005, TRIM)   # transom bar


def facade0(m, w, wi, plan, rng):
    n = plan["n"]
    L = w.length
    rec = plan["recess"].get(wi, [])
    wr = shifted(w, -RECESS) if rec else None
    main = seg_complement(L, rec)
    top = FLOOR * n
    for k in range(n):
        z0 = PLINTH if k == 0 else FLOOR * k
        z1 = FLOOR * (k + 1) - BAND_H
        ops = plan["ops"][wi][k]
        for ua, ub in main:
            wall_with_openings(m, w, z0, z1, [o[:4] for o in ops if o[0] >= ua - 1e-6 and o[1] <= ub + 1e-6], ua, ub)
        for o in ops:
            opening(m, w, o[:5], rng)
            if wi in (1, 2, 3):
                hood(m, w, o)
    # recessed stair cores (back wall)
    for (ua, ub), uc in zip(rec, plan["core_u"]):
        n_z1 = top - BAND_H
        zs0, zs1 = FLOOR, FLOOR * n - 0.45
        door = (uc - 0.68, uc + 0.68, PLINTH, PLINTH + 2.1)
        strip = (uc - 0.8, uc + 0.8, zs0, zs1) if zs1 - zs0 >= 1.0 else None
        wall_with_openings(m, wr, PLINTH, n_z1, [door] + ([strip] if strip else []), ua, ub)
        for u, nrm in ((ua, w.t), (ub, -w.t)):
            m.poly([w.p(u, PLINTH, 0), w.p(u, PLINTH, -RECESS), w.p(u, n_z1, -RECESS), w.p(u, n_z1, 0)],
                   [(0, PLINTH), (RECESS, PLINTH), (RECESS, n_z1), (0, n_z1)], WALL, nrm)
        m.poly([w.p(ua, n_z1, 0), w.p(ub, n_z1, 0), w.p(ub, n_z1, -RECESS), w.p(ua, n_z1, -RECESS)],
               [(ua, 0), (ub, 0), (ub, RECESS), (ua, RECESS)], CONC, -UP)
        core0(m, w, wr, uc, n_z1, n, FixedRng(0.99))
    # slab bands
    for lv in range(1, n + 1):
        zt = FLOOR * lv
        for ua, ub in (main if lv < n else [(0.0, L)]):
            e0 = BAND_OUT if ua < 1e-9 else 0.0
            e1 = BAND_OUT if ub > L - 1e-9 else 0.0
            band(m, w, ua, ub, zt - BAND_H, zt, e0, e1, lv < n and ua > 1e-9, lv < n and ub < L - 1e-9)


def roof_and_parapet(m, ws, hu, hv, n, lod, plan, rng):
    top = FLOOR * n
    zp, zc, zd = top + PARAPET, top + CAP_TOP, top + DECK
    zl = zc - 0.08
    for w in ws:
        L = w.length
        w.rect(m, 0, L, top, zp if lod == 0 else zc, 0.0, WALL)
        if lod == 0:
            m.poly([w.p(0.2, zd, -PARA_T), w.p(L - 0.2, zd, -PARA_T), w.p(L - 0.2, zp, -PARA_T), w.p(0.2, zp, -PARA_T)],
                   [(0.2, zd), (L - 0.2, zd), (L - 0.2, zp), (0.2, zp)], WALL, -w.n)
            # metal capping: top, outer and inner drip lips, undersides (mitred at the corners)
            m.poly([w.p(-0.04, zc, 0.04), w.p(L + 0.04, zc, 0.04), w.p(L - 0.24, zc, -0.24), w.p(0.24, zc, -0.24)],
                   [(-0.04, 0.04), (L + 0.04, 0.04), (L - 0.24, -0.24), (0.24, -0.24)], TRIM, UP)
            w.rect(m, -0.04, L + 0.04, zl, zc, 0.04, TRIM)
            w.rect(m, 0.24, L - 0.24, zl, zc, -0.24, TRIM, -w.n)
            m.poly([w.p(-0.04, zl, 0.04), w.p(L + 0.04, zl, 0.04), w.p(L, zl, 0), w.p(0, zl, 0)],
                   [(-0.04, 0.04), (L + 0.04, 0.04), (L, 0), (0, 0)], TRIM, -UP)
            m.poly([w.p(0.24, zl, -0.24), w.p(L - 0.24, zl, -0.24), w.p(L - 0.2, zl, -0.2), w.p(0.2, zl, -0.2)],
                   [(0.24, -0.24), (L - 0.24, -0.24), (L - 0.2, -0.2), (0.2, -0.2)], TRIM, -UP)
        else:
            m.poly([w.p(-0.04, zc, 0.04), w.p(L + 0.04, zc, 0.04), w.p(L - 0.24, zc, -0.24), w.p(0.24, zc, -0.24)],
                   [(-0.04, 0.04), (L + 0.04, 0.04), (L - 0.24, -0.24), (0.24, -0.24)], TRIM, UP)
            m.poly([w.p(0.2, zd, -PARA_T), w.p(L - 0.2, zd, -PARA_T), w.p(L - 0.2, zc, -PARA_T), w.p(0.2, zc, -PARA_T)],
                   [(0.2, zd), (L - 0.2, zd), (L - 0.2, zc), (0.2, zc)], WALL, -w.n)
    x, y = hu - PARA_T, hv - PARA_T
    m.poly([Vector((-x, -y, zd)), Vector((x, -y, zd)), Vector((x, y, zd)), Vector((-x, y, zd))],
           [(-x, -y), (x, -y), (x, y), (-x, y)], ROOF, UP)
    # roof items: one access hatch per stair core, 2-4 condenser boxes (all <= 1.2 m high)
    for cc in plan["cores"]:
        cx = cc - hu
        if lod == 0:
            xbox(m, cx - 0.55, cx + 0.55, hv - 2.5, hv - 1.5, zd, zd + 0.85, CONC, TRIM)
        else:
            xbox(m, cx - 0.55, cx + 0.55, hv - 2.5, hv - 1.5, zd, zd + 0.85, CONC, CONC)
    if lod == 0:
        for _ in range(rng.randint(2, 4)):
            cx = rng.uniform(-hu + 3.0, hu - 3.0)
            cy = rng.uniform(-hv + 2.5, hv - 5.0)
            xbox(m, cx - 0.45, cx + 0.45, cy - 0.25, cy + 0.25, zd, zd + rng.choice((0.55, 0.7, 0.9)), TRIM, TRIM)


def downpipes(m, ws, n):
    h = FLOOR * n + 1.0
    for w in (ws[1], ws[3]):
        for u in (0.35, w.length - 0.35):
            for (u0, d0), (u1, d1), nrm in (((-0.045, 0.115), (0.045, 0.115), w.n),
                                            ((-0.045, 0.025), (-0.045, 0.115), -w.t),
                                            ((0.045, 0.115), (0.045, 0.025), w.t)):
                p0, p1 = w.p(u + u0, 0.0, d0), w.p(u + u1, 0.0, d1)
                m.poly([p0, p1, p1 + UP * h, p0 + UP * h], [(0, 0), (1, 0), (1, 1), (0, 1)], TRIM, nrm)


def walls(hu, hv):
    c = [(-hu, -hv), (hu, -hv), (hu, hv), (-hu, hv)]
    return [Wall(c[k], c[(k + 1) % 4]) for k in range(4)]  # 0 front (-y), 1 east end, 2 back, 3 west end


# ---------- LOD1 pieces ----------
def balcony1(m, w, c, bw, zt):
    u0, u1 = c - bw / 2, c + bw / 2
    wbox(m, w, u0, u1, BAND_OUT, BAL_D, zt - SLAB_T, zt, CONC, "flrtu")
    dp = BAL_D - 0.05
    zp0, zp1 = zt + 0.05, zt + 1.0
    m.poly([w.p(u0, zp0, dp), w.p(u1, zp0, dp), w.p(u1, zp1, dp), w.p(u0, zp1, dp)], [(0, 0), (1, 0), (1, 1), (0, 1)], BLIND, w.n)
    for u, s in ((u0, -1), (u1, 1)):
        m.poly([w.p(u, zp0, 0.04), w.p(u, zp0, dp), w.p(u, zp1, dp), w.p(u, zp1, 0.04)], [(0, 0), (1, 0), (1, 1), (0, 1)], BLIND, w.t * s)


def facade1(m, w, wi, plan):
    n = plan["n"]
    L = w.length
    w.rect(m, 0, L, PLINTH, FLOOR * n, 0.0, WALL)    # parapet part is added by roof_and_parapet
    for lv in range(1, n + 1):
        zt = FLOOR * lv
        w.rect(m, -BAND_OUT, L + BAND_OUT, zt - BAND_H, zt, BAND_OUT, CONC)
    for k in range(n):
        for u0, u1, z0, z1, kind in plan["ops"][wi][k]:
            w.rect(m, u0, u1, z0, z1, 0.012, DOOR if kind == "door" else GLASS)
    if wi == 2:
        for uc in plan["core_u"]:
            w.rect(m, uc - 0.68, uc + 0.68, PLINTH, PLINTH + 2.1, 0.012, DOOR)
            if n > 1:
                w.rect(m, uc - 0.8, uc + 0.8, FLOOR, FLOOR * n - 0.45, 0.012, GLASS)
            wbox(m, w, uc - 1.3, uc + 1.3, 0.0, 0.9, PLINTH + 2.43, PLINTH + 2.55, CONC, "flrtu")


# ---------- build ----------
def build(v, lod, plan):
    n = v["storeys"]
    hu, hv = v["W"] / 2, v["D"] / 2
    ws = walls(hu, hv)
    m = Mesh(MATS)
    rng_o = random.Random(v["id"] + "o")
    rng_r = random.Random(v["id"] + "r")
    plinth(m, ws)
    for wi, w in enumerate(ws):
        if lod == 0:
            facade0(m, w, wi, plan, rng_o)
        else:
            facade1(m, w, wi, plan)
    # front balconies and ground patios
    for c, bw in plan["balconies"]:
        for k in range(n):
            if k == 0:
                if lod == 0:
                    patio0(m, ws[0], c, bw)
            elif lod == 0:
                balcony0(m, ws[0], c, bw, FLOOR * k)
            else:
                balcony1(m, ws[0], c, bw, FLOOR * k)
    roof_and_parapet(m, ws, hu, hv, n, lod, plan, rng_r)
    if lod == 0:
        downpipes(m, ws, n)
    return m.finish(f"midrise_{v['id']}_LOD{lod}")


# ---------- materials (Blender preview only; Unity makes its own) ----------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
MATS = {
    "house_wall": tex_mat(TEX, "house_wall", "Bricks105", (2.4, 1.2)),
    "house_roof": tex_mat(TEX, "house_roof", None, None, tint=(0.14, 0.145, 0.15), rough=0.85),
    "house_trim": tex_mat(TEX, "house_trim", None, None, tint=(0.74, 0.75, 0.76), rough=0.4),
    "house_glass": tex_mat(TEX, "house_glass", None, None, tint=(0.03, 0.035, 0.04), rough=0.05),
    "house_glass_blind": tex_mat(TEX, "house_glass_blind", None, None, tint=(0.55, 0.52, 0.46), rough=0.3),
    "house_door": tex_mat(TEX, "house_door", None, None, tint=(0.22, 0.12, 0.06), rough=0.5),
    "house_concrete": tex_mat(TEX, "house_concrete", "Plaster001", (2.0, 2.0), tint=(0.55, 0.55, 0.54), rough=0.9),
}

# ---------- variants ----------
VARIANTS = []
for storeys in (2, 3, 4, 5, 6, 7, 8):
    for D in (12, 16):
        for W in (40, 56, 78, 110, 154):
            VARIANTS.append({"id": f"{storeys}s_{D * 10}x{W * 10}", "W": float(W), "D": float(D), "storeys": storeys})

stats = {"floorToFloor": FLOOR, "bayModule": 3.6, "variants": []}
objs0, objs1 = [], []
for v in VARIANTS:
    plan = make_plan(v)
    entry = {"id": v["id"], "n": v["storeys"], "D": v["D"], "W": v["W"], "bays": plan["nb"], "cores": len(plan["cores"])}
    for lod in (0, 1):
        ob = build(v, lod, plan)
        ob.data.calc_loop_triangles()
        entry[f"trisLOD{lod}"] = len(ob.data.loop_triangles)
        (objs0 if lod == 0 else objs1).append(ob)
        if lod == 0:
            zs = [vt.co.z for vt in ob.data.vertices]
            zc = v["storeys"] * FLOOR + CAP_TOP
            assert any(abs(z - zc) < 1e-4 for z in zs), "parapet capping top missing"
            entry["parapetTop"] = round(zc, 3)
            entry["maxZ"] = round(max(zs), 3)   # tallest roof item; must stay below parapetTop + 1.2
            assert max(zs) <= zc + 1.2
            entry["trisPerMetre"] = round(entry["trisLOD0"] / v["W"], 1)
    stats["variants"].append(entry)
    print("BUILT", entry["id"], entry["trisLOD0"], entry["trisLOD1"], flush=True)

for objs, name in ((objs0, "midrise_kit_LOD0.fbx"), (objs1, "midrise_kit_LOD1.fbx")):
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

# ---------- preview renders ----------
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
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.2, 0.26, 0.12, 1)
    gme.materials.append(gm)
    scene.collection.objects.link(bpy.data.objects.new("ground", gme))
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam.data.lens = 28
    scene.render.resolution_x, scene.render.resolution_y = 960, 600
    by_name = {o.name: o for o in allobjs}
    plans = {v["id"]: make_plan(v) for v in VARIANTS}
    for vid in (os.environ.get("MIDRISE_PREVIEW", "3s_160x780,4s_160x1100,2s_120x400")).split(","):
        v = next(x for x in VARIANTS if x["id"] == vid)
        hv = v["D"] / 2
        pl = plans[vid]
        cx = pl["cores"][min(1, len(pl["cores"]) - 1)] - v["W"] / 2
        top = FLOOR * v["storeys"]
        hz = max(32.0, top + 8.0)   # tall rungs: camera above the roof so the whole block is in frame
        sd = max(25.0, top * 1.7)   # street / back camera distance: tall rungs stand further off
        views = (("street", (cx - 6.0, -hv - sd, 1.6), (cx, 0, top * 0.55)),
                 ("high", (cx + 28.0, -hv - 36.0, hz), (cx, 0, 4.0 if top < 20 else top * 0.25)),
                 ("back", (cx + 6.0, hv + sd, 1.6), (cx, 0, top * 0.55)),
                 ("end", (v["W"] / 2 + 25.0, -hv - 8.0, 1.6), (v["W"] / 2, 0, top * 0.55)),
                 ("closeback", (cx + 4.0, hv + 11.0, 1.6), (cx, hv, top * 0.5)),
                 ("closefront", (cx - 3.0, -hv - 11.0, 1.6), (cx, -hv, top * 0.55)))
        for lod in (0, 1):
            o = by_name[f"midrise_{vid}_LOD{lod}"]
            o.hide_render = False
            for view, loc, tgt in views:
                cam.location = loc
                cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
                scene.render.filepath = os.path.join(REPORT, f"{vid}-{view}-LOD{lod}.png")
                bpy.ops.render.render(write_still=True)
            o.hide_render = True
print("STATS", json.dumps({e["id"]: (e["trisLOD0"], e["trisLOD1"]) for e in stats["variants"]}))
print("BUILD_SECONDS", stats["buildSeconds"])
