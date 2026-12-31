"""VIM-003 (3) Parametric Non-Box Modern Architecture Generator (Blender 5.2, zero external deps).

    blender -b --factory-startup --python-exit-code 1 -t 4 -P modern_arch_gen.py -- \
        --presets modern_presets.json --out <dir> [--only id1,id2]

Supports 3 distinct non-box parametric archetypes from JSON recipes:
  1. ribbon           : Flowing double-ribbon roof + cantilevered entrance arch + recessed panelized glass
  2. cantilever_stack : Shifting/rotating curved floor slabs with deep overhangs + faceted curtain wall
  3. twisted_tower    : Tapering, smoothly twisting curved glass high-rise + spiral aluminum bands + curved podium

Shared production guarantees across all archetypes:
- Watertight curved shells welded via bmesh.ops.remove_doubles + 40-deg sharp edge split (silky curves, crisp fascia)
- Flat-faceted panelized glass with physical dark aluminum mullions (LOD0/1)
- Per-panel normalized UV [0,1]x[0,1] + deterministic room seed in vertex color for KitArchGlass.shader
- Automatic LOD0, LOD1, LOD2 in one FBX + shared procedural PBR textures (Aluminum + Concrete) + manifest.json
"""
from __future__ import annotations

import json
import math
import sys
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
opt = {argv[i][2:]: (argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith("--") else True)
       for i in range(len(argv)) if argv[i].startswith("--")}

presets_path = Path(opt["presets"]).resolve()
out_dir = Path(opt["out"]).resolve()
models_dir = out_dir / "models"
models_dir.mkdir(parents=True, exist_ok=True)

only_ids = set(opt["only"].split(",")) if "only" in opt and isinstance(opt["only"], str) else None
cfg = json.loads(presets_path.read_text(encoding="utf-8"))
presets = [p for p in cfg["presets"] if (only_ids is None or p["id"] in only_ids)]


# ---------------------------------------------------------------------------
# Shared geometry helpers
# ---------------------------------------------------------------------------
def smooth_bump(theta: float, center: float, width: float) -> float:
    d = math.atan2(math.sin(theta - center), math.cos(theta - center))
    if abs(d) >= width:
        return 0.0
    t = 0.5 * (1.0 + math.cos(math.pi * d / width))
    return t * t


def superellipse_pt(theta: float, rx: float, ry: float, p: float,
                    cx: float = 0.0, cy: float = 0.0, rot_rad: float = 0.0) -> tuple[float, float]:
    c, s = math.cos(theta), math.sin(theta)
    r = (abs(c) ** p + abs(s) ** p) ** (-1.0 / p)
    lx, ly = c * r * rx, s * r * ry
    cr, sr = math.cos(rot_rad), math.sin(rot_rad)
    return cx + lx * cr - ly * sr, cy + lx * sr + ly * cr


def offset_closed_loop(pts: list[tuple[float, float]], offset_out: float) -> list[tuple[float, float]]:
    """Offsets a CCW 2D closed polygon outward by offset_out (negative = inward)."""
    n = len(pts)
    res = []
    for i in range(n):
        p_prev = pts[(i - 1) % n]
        p_next = pts[(i + 1) % n]
        tx, ty = p_next[0] - p_prev[0], p_next[1] - p_prev[1]
        ln = math.hypot(tx, ty) + 1e-9
        nx, ny = ty / ln, -tx / ln
        res.append((pts[i][0] + nx * offset_out, pts[i][1] + ny * offset_out))
    return res


class Bag:
    def __init__(self):
        self.quads = []

    def add(self, pts, mat: str, uv=None, col=None):
        if uv is None:
            uv = [(0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)]
        if col is None:
            col = [(0.5, 0.5, 0.5)] * len(pts)
        self.quads.append(([tuple(map(float, p)) for p in pts],
                           [tuple(map(float, t)) for t in uv],
                           mat,
                           [tuple(map(float, c)) for c in col]))


def add_box_prism(bag: Bag, p0, p1, z0, z1, thick_out, thick_in, mat: str):
    dx, dy = p1[0] - p0[0], p1[1] - p0[1]
    ln = math.hypot(dx, dy) + 1e-9
    nx, ny = dy / ln, -dx / ln
    a0 = (p0[0] + nx * thick_out, p0[1] + ny * thick_out)
    a1 = (p1[0] + nx * thick_out, p1[1] + ny * thick_out)
    b0 = (p0[0] - nx * thick_in, p0[1] - ny * thick_in)
    b1 = (p1[0] - nx * thick_in, p1[1] - ny * thick_in)
    uv = [(0.0, 0.55), (1.0, 0.55), (1.0, 0.95), (0.0, 0.95)]
    bag.add([(a0[0], a0[1], z0), (a1[0], a1[1], z0), (a1[0], a1[1], z1), (a0[0], a0[1], z1)], mat, uv)
    bag.add([(b1[0], b1[1], z0), (b0[0], b0[1], z0), (b0[0], b0[1], z1), (b1[0], b1[1], z1)], mat, uv)
    bag.add([(a0[0], a0[1], z1), (a1[0], a1[1], z1), (b1[0], b1[1], z1), (b0[0], b0[1], z1)], mat, uv)
    bag.add([(b0[0], b0[1], z0), (b1[0], b1[1], z0), (a1[0], a1[1], z0), (a0[0], a0[1], z0)], mat, uv)
    bag.add([(b0[0], b0[1], z0), (a0[0], a0[1], z0), (a0[0], a0[1], z1), (b0[0], b0[1], z1)], mat, uv)
    bag.add([(a1[0], a1[1], z0), (b1[0], b1[1], z0), (b1[0], b1[1], z1), (a1[0], a1[1], z1)], mat, uv)


def add_plinth(bag: Bag, hx: float, hy: float, level: int):
    x0, x1, y0, y1 = -hx, hx, -hy, hy
    z0, z1 = 0.0, 0.6
    bag.add([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], "Plaza",
            [(x0 / 2.4, y0 / 2.4), (x1 / 2.4, y0 / 2.4), (x1 / 2.4, y1 / 2.4), (x0 / 2.4, y1 / 2.4)])
    for a, b in (((x0, y0), (x1, y0)), ((x1, y0), (x1, y1)), ((x1, y1), (x0, y1)), ((x0, y1), (x0, y0))):
        ln = math.hypot(b[0] - a[0], b[1] - a[1]) / 2.4
        bag.add([(a[0], a[1], z0), (b[0], b[1], z0), (b[0], b[1], z1), (a[0], a[1], z1)], "Plaza",
                [(0.0, 0.0), (ln, 0.0), (ln, 0.25), (0.0, 0.25)])
    if level == 0:
        sw = min(22.0, hx * 0.55)
        for s in range(3):
            sy0 = y0 - (s + 1) * 0.45
            sy1 = y0 - s * 0.45
            sz = z1 - (s + 1) * 0.18
            bag.add([(-sw, sy0, sz), (sw, sy0, sz), (sw, sy1, sz), (-sw, sy1, sz)], "Plaza",
                    [(0, 0), (sw, 0), (sw, 0.2), (0, 0.2)])
            bag.add([(-sw, sy0, 0.0), (sw, sy0, 0.0), (sw, sy0, sz), (-sw, sy0, sz)], "Plaza",
                    [(0, 0), (sw, 0), (sw, 0.15), (0, 0.15)])


def add_flat_curved_slab(bag: Bag, outer_pts: list[tuple[float, float]], z_bot: float, thick: float,
                         top_mat: str = "Roof", bevel: float = 0.06, center_xy: tuple[float, float] = (0.0, 0.0)):
    """Watertight extruded horizontal curved slab with aluminum fascia, bevels, concrete soffit, and top deck."""
    n = len(outer_pts)
    z_top = z_bot + thick
    inner_pts = offset_closed_loop(outer_pts, -bevel) if bevel > 0 else outer_pts
    arc = [0.0]
    for i in range(n):
        p0, p1 = outer_pts[i], outer_pts[(i + 1) % n]
        arc.append(arc[-1] + math.hypot(p1[0] - p0[0], p1[1] - p0[1]))

    cx, cy = center_xy
    for i in range(n):
        j = (i + 1) % n
        o0, o1 = outer_pts[i], outer_pts[j]
        i0, i1 = inner_pts[i], inner_pts[j]
        u0, u1 = arc[i] / 2.4, arc[i + 1] / 2.4
        # Outer aluminum fascia
        bag.add([(o0[0], o0[1], z_bot + bevel), (o1[0], o1[1], z_bot + bevel),
                 (o1[0], o1[1], z_top - bevel), (o0[0], o0[1], z_top - bevel)],
                "Aluminum", [(u0, 0.08), (u1, 0.08), (u1, 0.92), (u0, 0.92)])
        if bevel > 0:
            bag.add([(i0[0], i0[1], z_bot), (i1[0], i1[1], z_bot),
                     (o1[0], o1[1], z_bot + bevel), (o0[0], o0[1], z_bot + bevel)],
                    "Aluminum", [(u0, 0.0), (u1, 0.0), (u1, 0.08), (u0, 0.08)])
            bag.add([(o0[0], o0[1], z_top - bevel), (o1[0], o1[1], z_top - bevel),
                     (i1[0], i1[1], z_top), (i0[0], i0[1], z_top)],
                    "Aluminum", [(u0, 0.92), (u1, 0.92), (u1, 1.0), (u0, 1.0)])
        # Top & bottom caps as 2-ring fan to center (clean quads, zero long slivers)
        m0 = (cx + (i0[0] - cx) * 0.45, cy + (i0[1] - cy) * 0.45)
        m1 = (cx + (i1[0] - cx) * 0.45, cy + (i1[1] - cy) * 0.45)
        # Top cap
        bag.add([(i0[0], i0[1], z_top), (i1[0], i1[1], z_top), (m1[0], m1[1], z_top), (m0[0], m0[1], z_top)],
                top_mat, [(i0[0] / 6, i0[1] / 6), (i1[0] / 6, i1[1] / 6), (m1[0] / 6, m1[1] / 6), (m0[0] / 6, m0[1] / 6)])
        bag.add([(m0[0], m0[1], z_top), (m1[0], m1[1], z_top), (cx, cy, z_top), (cx, cy, z_top)],
                top_mat, [(m0[0] / 6, m0[1] / 6), (m1[0] / 6, m1[1] / 6), (cx / 6, cy / 6), (cx / 6, cy / 6)])
        # Bottom soffit
        bag.add([(m0[0], m0[1], z_bot), (m1[0], m1[1], z_bot), (i1[0], i1[1], z_bot), (i0[0], i0[1], z_bot)],
                "Concrete", [(m0[0] / 4, m0[1] / 4), (m1[0] / 4, m1[1] / 4), (i1[0] / 4, i1[1] / 4), (i0[0] / 4, i0[1] / 4)])
        bag.add([(cx, cy, z_bot), (cx, cy, z_bot), (m1[0], m1[1], z_bot), (m0[0], m0[1], z_bot)],
                "Concrete", [(cx / 4, cy / 4), (cx / 4, cy / 4), (m1[0] / 4, m1[1] / 4), (m0[0] / 4, m0[1] / 4)])


# ---------------------------------------------------------------------------
# Archetype 1: Flowing Ribbon Pavilion (parametric D1 family)
# ---------------------------------------------------------------------------
def build_ribbon(spec: dict, level: int) -> Bag:
    bag = Bag()
    rx, ry, p_exp = spec["rx"], spec["ry"], spec["superellipse_p"]
    upper_base = spec["upper_base_z"]
    peak_boost = spec["peak_boost"]
    rear_boost = spec["rear_boost"]
    waist_dip = spec["waist_dip"]
    arch_boost = spec["arch_boost"]
    arch_ov = spec["arch_overhang"]
    fl_pitch = spec["floor_pitch"]
    fascia_base = spec["fascia_thick"]

    n_rib = (144, 72, 36)[level]
    n_glass = (80, 48, 28)[level]
    bevel = (0.06, 0.03, 0.0)[level]

    def plan_pt(theta: float, inset: float = 0.0):
        c, s = math.cos(theta), math.sin(theta)
        rb = (abs(c) ** p_exp + abs(s) ** p_exp) ** (-1.0 / p_exp)
        dm = (1.0 + 0.16 * math.tanh(c * 1.6)
              - 0.15 * smooth_bump(theta, -0.70 * math.pi, 0.32 * math.pi)
              - 0.08 * smooth_bump(theta, 0.72 * math.pi, 0.28 * math.pi))
        x, y = c * rb * rx, s * rb * ry * dm
        if inset != 0.0:
            e = 1e-4
            x1, y1 = plan_pt(theta + e, 0.0)
            x0, y0 = plan_pt(theta - e, 0.0)
            tx, ty = x1 - x0, y1 - y0
            ln = math.hypot(tx, ty) + 1e-9
            x -= (ty / ln) * inset
            y -= (-tx / ln) * inset
        return x, y

    def uz(t: float):
        z = (upper_base
             + peak_boost * smooth_bump(t, -0.18 * math.pi, 0.56 * math.pi)
             + rear_boost * smooth_bump(t, 0.38 * math.pi, 0.50 * math.pi)
             - waist_dip * smooth_bump(t, -0.70 * math.pi, 0.30 * math.pi)
             - 1.0 * smooth_bump(t, 0.96 * math.pi, 0.42 * math.pi))
        return max(upper_base * 0.65, z)

    def uov(t: float):
        return (rx * 0.115 + (rx * 0.12) * smooth_bump(t, -0.18 * math.pi, 0.48 * math.pi)
                + (rx * 0.06) * smooth_bump(t, 0.35 * math.pi, 0.45 * math.pi)
                + (rx * 0.05) * smooth_bump(t, 0.98 * math.pi, 0.42 * math.pi))

    def lprof(t: float):
        plinth = 0.6
        arch = smooth_bump(t, -0.54 * math.pi, 0.27 * math.pi)
        td_l = smooth_bump(t, -0.80 * math.pi, 0.17 * math.pi)
        td_r = smooth_bump(t, -0.24 * math.pi, 0.22 * math.pi)
        td_b = smooth_bump(t, 0.24 * math.pi, 0.18 * math.pi)
        wr = smooth_bump(t, 0.0, 0.18 * math.pi)
        zt = (upper_base * 0.50) + arch_boost * arch + (arch_boost * 0.58) * wr - 1.4 * td_l - 0.8 * td_r - 1.0 * td_b
        fas = fascia_base * 0.84 + 0.45 * arch + 0.2 * wr
        td = max(td_l, td_r, 0.82 * td_b)
        zb = (zt - fas) * (1.0 - td) + plinth * td
        ov = rx * 0.09 + arch_ov * arch + (rx * 0.11) * td_r + (rx * 0.075) * td_l + 1.6 * wr + 1.3 * td_b
        return zb, zt, ov, fas, td

    add_plinth(bag, rx + arch_ov * 0.65, ry + arch_ov * 0.9, level)

    # Panelized glass curtain wall (1st floor fi==0 uses real transparent LobbyGlass on LOD0/1 + real interior lobby!)
    thetas_g = [2.0 * math.pi * i / n_glass for i in range(n_glass)]
    pts_g = [plan_pt(t, inset=1.2 + (arch_ov * 0.32) * smooth_bump(t, -0.54 * math.pi, 0.25 * math.pi)) for t in thetas_g]
    max_h = upper_base + peak_boost + 4.0
    floors = [0.6 + k * fl_pitch for k in range(int(max_h / fl_pitch) + 2)]
    for i in range(n_glass):
        j = (i + 1) % n_glass
        t0, t1 = thetas_g[i], thetas_g[j]
        p0, p1 = pts_g[i], pts_g[j]
        dx, dy = p1[0] - p0[0], p1[1] - p0[1]
        sl = math.hypot(dx, dy) + 1e-6
        ux, uy = dx / sl, dy / sl
        zt0, zt1 = uz(t0) + 0.5, uz(t1) + 0.5
        pnorm, snorm = (i % 19) / 19.0, 0.25 if math.sin(0.5 * (t0 + t1)) < 0 else 0.75
        for fi in range(len(floors) - 1):
            zb, zt = floors[fi], floors[fi + 1]
            if zb >= max(zt0, zt1) - 0.2:
                break
            a1, b1 = min(zt, zt0), min(zt, zt1)
            if min(a1, b1) <= zb + 0.25:
                continue
            m = 0.08 if level < 2 else 0.04
            g0, g1 = (p0[0] + ux * m, p0[1] + uy * m), (p1[0] - ux * m, p1[1] - uy * m)
            is_lobby = (fi == 0 and level < 2)
            mat_g = "LobbyGlass" if is_lobby else "Glass"
            bag.add([(g0[0], g0[1], zb + m), (g1[0], g1[1], zb + m), (g1[0], g1[1], b1 - m), (g0[0], g0[1], a1 - m)],
                    mat_g, [(0, 0), (1, 0), (1, 1), (0, 1)], [(pnorm, (fi + 1) / 5.0, snorm)] * 4)
            if level == 0:
                add_box_prism(bag, p0, p1, zb - 0.08, zb + 0.08, 0.18, 0.16, "Mullion")
                # Double-door entrance frames in the front lobby arch zone
                if is_lobby and (-0.72 * math.pi < t0 < -0.35 * math.pi) and (i % 2 == 0):
                    add_box_prism(bag, p0, p1, zb + 2.65, zb + 2.82, 0.18, 0.16, "Mullion")
            elif level == 1 and fi in (0, 1, 2):
                add_box_prism(bag, p0, p1, zb - 0.07, zb + 0.07, 0.14, 0.08, "Mullion")
        if level == 0:
            add_box_prism(bag, (p0[0] - ux * 0.08, p0[1] - uy * 0.08), (p0[0] + ux * 0.08, p0[1] + uy * 0.08),
                          0.6, zt0, 0.26, 0.18, "Mullion")
        elif level == 1 and (i % 2 == 0):
            add_box_prism(bag, (p0[0] - ux * 0.07, p0[1] - uy * 0.07), (p0[0] + ux * 0.07, p0[1] + uy * 0.07),
                          0.6, zt0, 0.18, 0.10, "Mullion")

    # Real 1st-floor lobby interior geometry visible through LobbyGlass (LOD0 & LOD1):
    # stone floor, recessed concrete back core wall, structural columns, ceiling soffit + warm linear light strips!
    if level < 2:
        lz0, lz1 = 0.62, floors[1] - 0.08
        n_in = (36, 20)[level]
        t_in = [2.0 * math.pi * i / n_in for i in range(n_in)]
        core_pts = [plan_pt(t, inset=9.5 + 3.5 * smooth_bump(t, -0.54 * math.pi, 0.28 * math.pi)) for t in t_in]
        outer_in = [plan_pt(t, inset=1.5 + (arch_ov * 0.32) * smooth_bump(t, -0.54 * math.pi, 0.25 * math.pi)) for t in t_in]
        for i in range(n_in):
            j = (i + 1) % n_in
            c0, c1 = core_pts[i], core_pts[j]
            o0, o1 = outer_in[i], outer_in[j]
            # Lobby back core wall (faces outward toward glass)
            bag.add([(c0[0], c0[1], lz0), (c1[0], c1[1], lz0), (c1[0], c1[1], lz1), (c0[0], c0[1], lz1)],
                    "Concrete", [(i * 0.8, 0), ((i + 1) * 0.8, 0), ((i + 1) * 0.8, 1.2), (i * 0.8, 1.2)])
            # Lobby floor & ceiling slab spanning between core wall and curtain wall
            bag.add([(o0[0], o0[1], lz0), (o1[0], o1[1], lz0), (c1[0], c1[1], lz0), (c0[0], c0[1], lz0)],
                    "Plaza", [(o0[0] / 3, o0[1] / 3), (o1[0] / 3, o1[1] / 3), (c1[0] / 3, c1[1] / 3), (c0[0] / 3, c0[1] / 3)])
            bag.add([(c0[0], c0[1], lz1), (c1[0], c1[1], lz1), (o1[0], o1[1], lz1), (o0[0], o0[1], lz1)],
                    "Concrete", [(c0[0] / 4, c0[1] / 4), (c1[0] / 4, c1[1] / 4), (o1[0] / 4, o1[1] / 4), (o0[0] / 4, o0[1] / 4)])
            # Recessed warm linear architectural ceiling light strip halfway inside the lobby
            m0 = (0.55 * o0[0] + 0.45 * c0[0], 0.55 * o0[1] + 0.45 * c0[1])
            m1 = (0.55 * o1[0] + 0.45 * c1[0], 0.55 * o1[1] + 0.45 * c1[1])
            m0b = (0.48 * o0[0] + 0.52 * c0[0], 0.48 * o0[1] + 0.52 * c0[1])
            m1b = (0.48 * o1[0] + 0.52 * c1[0], 0.48 * o1[1] + 0.52 * c1[1])
            bag.add([(m0b[0], m0b[1], lz1 - 0.04), (m1b[0], m1b[1], lz1 - 0.04), (m1[0], m1[1], lz1 - 0.04), (m0[0], m0[1], lz1 - 0.04)],
                    "LobbyLight", [(0, 0), (1, 0), (1, 1), (0, 1)])
            # Structural interior lobby columns every 3 segments
            if i % 3 == 0:
                col_c = (0.62 * o0[0] + 0.38 * c0[0], 0.62 * o0[1] + 0.38 * c0[1])
                add_box_prism(bag, (col_c[0] - 0.38, col_c[1]), (col_c[0] + 0.38, col_c[1]), lz0, lz1, 0.38, 0.38, "Concrete")

    # Lower sculptural ribbon
    thetas = [2.0 * math.pi * i / n_rib for i in range(n_rib)]
    lps = [lprof(t) for t in thetas]
    oxy = [plan_pt(t, inset=-lp[2]) for t, lp in zip(thetas, lps)]
    ixy = [plan_pt(t, inset=1.6) for t in thetas]
    arc = [0.0]
    for i in range(n_rib):
        arc.append(arc[-1] + math.hypot(oxy[(i + 1) % n_rib][0] - oxy[i][0], oxy[(i + 1) % n_rib][1] - oxy[i][1]))
    rings = []
    for i, (t, (zb, zt, ov, fas, td)) in enumerate(zip(thetas, lps)):
        ox, oy = oxy[i]
        ix, iy = ixy[i]
        zf_bot = zt - fas
        dx, dy = ix - ox, iy - oy
        ln = math.hypot(dx, dy) + 1e-6
        ux, uy = dx / ln, dy / ln
        lx, ly = ox + ux * (1.4 * td), oy + uy * (1.4 * td)
        mx, my = lx + (ix - lx) * 0.48, ly + (iy - ly) * 0.48
        lift = (1.0 - td) * min(1.35, ln * 0.09)
        rings.append({
            "ib": (ix, iy, max(0.6, zb + lift * 0.7)), "mb": (mx, my, max(0.6, zb + lift)), "lb": (lx, ly, zb),
            "ob0": (ox + ux * bevel, oy + uy * bevel, zf_bot), "ob1": (ox, oy, zf_bot + bevel),
            "ot1": (ox, oy, zt - bevel), "ot0": (ox + ux * bevel, oy + uy * bevel, zt),
            "mt": (ox + dx * 0.5, oy + dy * 0.5, zt + min(0.45, ln * 0.03)), "it": (ix, iy, zt + 0.15), "sp": ln,
        })
    for i in range(n_rib):
        r0, r1 = rings[i], rings[(i + 1) % n_rib]
        u0, u1, cu0, cu1 = arc[i] / 2.4, arc[i + 1] / 2.4, arc[i] / 4.0, arc[i + 1] / 4.0
        sp = 0.5 * (r0["sp"] + r1["sp"]) / 4.0
        bag.add([r0["ob1"], r1["ob1"], r1["ot1"], r0["ot1"]], "Aluminum", [(u0, 0.08), (u1, 0.08), (u1, 0.92), (u0, 0.92)])
        if bevel > 0:
            bag.add([r0["ob0"], r1["ob0"], r1["ob1"], r0["ob1"]], "Aluminum", [(u0, 0.0), (u1, 0.0), (u1, 0.08), (u0, 0.08)])
            bag.add([r0["ot1"], r1["ot1"], r1["ot0"], r0["ot0"]], "Aluminum", [(u0, 0.92), (u1, 0.92), (u1, 1.0), (u0, 1.0)])
        bag.add([r0["lb"], r1["lb"], r1["ob0"], r0["ob0"]], "Concrete", [(cu0, 0), (cu1, 0), (cu1, 1), (cu0, 1)])
        bag.add([r0["mb"], r1["mb"], r1["lb"], r0["lb"]], "Concrete", [(cu0, 0), (cu1, 0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["ib"], r1["ib"], r1["mb"], r0["mb"]], "Concrete", [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])
        bag.add([r0["ot0"], r1["ot0"], r1["mt"], r0["mt"]], "Concrete", [(cu0, 0), (cu1, 0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["mt"], r1["mt"], r1["it"], r0["it"]], "Concrete", [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])
        bag.add([r0["it"], r1["it"], r1["ib"], r0["ib"]], "Concrete", [(cu0, 0), (cu1, 0), (cu1, 0.6), (cu0, 0.6)])

    # Upper roof ribbon + convex dome deck
    u_oxy = [plan_pt(t, inset=-uov(t)) for t in thetas]
    u_ixy = [plan_pt(t, inset=1.2) for t in thetas]
    uarc = [0.0]
    for i in range(n_rib):
        uarc.append(uarc[-1] + math.hypot(u_oxy[(i + 1) % n_rib][0] - u_oxy[i][0], u_oxy[(i + 1) % n_rib][1] - u_oxy[i][1]))
    urings = []
    for i, t in enumerate(thetas):
        ox, oy = u_oxy[i]
        ix, iy = u_ixy[i]
        zb = uz(t)
        th = fascia_base + 0.55 * smooth_bump(t, -0.18 * math.pi, 0.52 * math.pi)
        zt = zb + th
        dx, dy = ix - ox, iy - oy
        ln = math.hypot(dx, dy) + 1e-6
        ux, uy = dx / ln, dy / ln
        urings.append({
            "ib": (ix, iy, zb + 0.35), "mb": (ox + dx * 0.5, oy + dy * 0.5, zb + 0.25),
            "ob0": (ox + ux * bevel, oy + uy * bevel, zb), "ob1": (ox, oy, zb + bevel),
            "ot1": (ox, oy, zt - bevel), "ot0": (ox + ux * bevel, oy + uy * bevel, zt),
            "mt": (ox + dx * 0.5, oy + dy * 0.5, zt + 0.45), "it": (ix, iy, zt + 0.75), "sp": ln,
        })
    for i in range(n_rib):
        r0, r1 = urings[i], urings[(i + 1) % n_rib]
        u0, u1, cu0, cu1 = uarc[i] / 2.4, uarc[i + 1] / 2.4, uarc[i] / 4.0, uarc[i + 1] / 4.0
        sp = 0.5 * (r0["sp"] + r1["sp"]) / 4.0
        bag.add([r0["ob1"], r1["ob1"], r1["ot1"], r0["ot1"]], "Aluminum", [(u0, 0.08), (u1, 0.08), (u1, 0.92), (u0, 0.92)])
        if bevel > 0:
            bag.add([r0["ob0"], r1["ob0"], r1["ob1"], r0["ob1"]], "Aluminum", [(u0, 0.0), (u1, 0.0), (u1, 0.08), (u0, 0.08)])
            bag.add([r0["ot1"], r1["ot1"], r1["ot0"], r0["ot0"]], "Aluminum", [(u0, 0.92), (u1, 0.92), (u1, 1.0), (u0, 1.0)])
        bag.add([r0["ib"], r1["ib"], r1["mb"], r0["mb"]], "Concrete", [(cu0, 0), (cu1, 0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["mb"], r1["mb"], r1["ob0"], r0["ob0"]], "Concrete", [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])
        bag.add([r0["ot0"], r1["ot0"], r1["mt"], r0["mt"]], "Roof", [(cu0, 0), (cu1, 0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["mt"], r1["mt"], r1["it"], r0["it"]], "Roof", [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])

    ring_prev = [r["it"] for r in urings]
    c_lo, c_hi = upper_base + 1.8, upper_base + peak_boost + 0.8
    for frac in (0.72, 0.42, 0.16, 0.0):
        ring_cur = []
        for i in range(n_rib):
            px, py, pz = urings[i]["it"]
            sx = max(-rx * 0.55, min(rx * 0.50, px * 0.50))
            u_s = max(0.0, min(1.0, (sx + rx * 0.55) / (rx * 1.05)))
            cz = c_lo + (c_hi - c_lo) * (u_s * u_s * (3.0 - 2.0 * u_s))
            ring_cur.append((sx + (px - sx) * frac, py * frac, cz * (1.0 - frac) + pz * frac + 0.5 * math.sin(math.pi * frac)))
        for i in range(n_rib):
            j = (i + 1) % n_rib
            p0, p1, p2, p3 = ring_prev[i], ring_prev[j], ring_cur[j], ring_cur[i]
            bag.add([p0, p1, p2, p3], "Roof", [(p[0] / 6.0, p[1] / 6.0) for p in (p0, p1, p2, p3)])
        ring_prev = ring_cur
    return bag


# ---------------------------------------------------------------------------
# Archetype 2: Curved Stacked Cantilever Museum (parametric D2 family)
# ---------------------------------------------------------------------------
def build_cantilever_stack(spec: dict, level: int) -> Bag:
    bag = Bag()
    rx, ry, p_exp = spec["rx"], spec["ry"], spec["superellipse_p"]
    layers = spec["layers"]
    fh = spec["floor_height"]
    st = spec["slab_thick"]
    ov = spec["overhang"]
    shifts = spec["shifts"]

    n_slab = (112, 64, 32)[level]
    n_glass = (64, 40, 24)[level]
    bevel = (0.06, 0.03, 0.0)[level]

    add_plinth(bag, rx + 14.0, ry + 12.0, level)

    thetas_s = [2.0 * math.pi * i / n_slab for i in range(n_slab)]
    thetas_g = [2.0 * math.pi * i / n_glass for i in range(n_glass)]
    plinth = 0.6

    for k in range(layers):
        sx, sy, rot_d, sc = shifts[k % len(shifts)]
        rot_r = math.radians(rot_d)
        zb = plinth + k * fh
        zt = zb + fh - st

        # Keep glass drum safely inset within BOTH current slab and previous slab below (prevents overhanging mullions)
        if k > 0:
            psx, psy, prot_d, psc = shifts[(k - 1) % len(shifts)]
            gsx, gsy = 0.55 * sx + 0.45 * psx, 0.55 * sy + 0.45 * psy
            grot_r = math.radians(0.55 * rot_d + 0.45 * prot_d)
            gsc = min(sc, psc)
        else:
            gsx, gsy, grot_r, gsc = sx, sy, rot_r, sc

        # Recessed faceted glass drum for floor k
        g_rx, g_ry = rx * gsc - ov * 0.95, ry * gsc - ov * 0.95
        g_pts = [superellipse_pt(t, g_rx, g_ry, p_exp, gsx, gsy, grot_r) for t in thetas_g]
        for i in range(n_glass):
            j = (i + 1) % n_glass
            p0, p1 = g_pts[i], g_pts[j]
            dx, dy = p1[0] - p0[0], p1[1] - p0[1]
            sl = math.hypot(dx, dy) + 1e-6
            ux, uy = dx / sl, dy / sl
            m = 0.075 if level < 2 else 0.04
            g0, g1 = (p0[0] + ux * m, p0[1] + uy * m), (p1[0] - ux * m, p1[1] - uy * m)
            pnorm, snorm = ((i + k * 5) % 19) / 19.0, 0.25 if math.sin(thetas_g[i]) < 0 else 0.75
            bag.add([(g0[0], g0[1], zb + m), (g1[0], g1[1], zb + m), (g1[0], g1[1], zt - m), (g0[0], g0[1], zt - m)],
                    "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)], [(pnorm, (k + 1) / float(layers + 1), snorm)] * 4)
            if level == 0:
                add_box_prism(bag, (p0[0] - ux * 0.07, p0[1] - uy * 0.07), (p0[0] + ux * 0.07, p0[1] + uy * 0.07),
                              zb, zt, 0.22, 0.16, "Mullion")
                add_box_prism(bag, p0, p1, zb, zb + 0.14, 0.18, 0.14, "Mullion")
            elif level == 1 and (i % 2 == 0):
                add_box_prism(bag, (p0[0] - ux * 0.06, p0[1] - uy * 0.06), (p0[0] + ux * 0.06, p0[1] + uy * 0.06),
                              zb, zt, 0.16, 0.10, "Mullion")

        # Bold cantilevered curved white slab topping floor k
        s_rx, s_ry = rx * sc + ov * 0.45, ry * sc + ov * 0.45
        s_pts = [superellipse_pt(t, s_rx, s_ry, p_exp, sx, sy, rot_r) for t in thetas_s]
        top_mat = "Roof" if k == layers - 1 else "Concrete"
        add_flat_curved_slab(bag, s_pts, zt, st, top_mat=top_mat, bevel=bevel, center_xy=(sx, sy))

    return bag


# ---------------------------------------------------------------------------
# Archetype 3: Twisted Fluid Glass High-Rise Tower (parametric D4 family)
# ---------------------------------------------------------------------------
def build_twisted_tower(spec: dict, level: int) -> Bag:
    bag = Bag()
    rx0, ry0 = spec["base_rx"], spec["base_ry"]
    top_sc = spec["top_scale"]
    p_exp = spec["superellipse_p"]
    floors = spec["floors"]
    fh = spec["floor_height"]
    twist_rad = math.radians(spec["twist_total_deg"])
    band_every = spec["band_every"]
    pod_rx, pod_ry, pod_fl = spec["podium_rx"], spec["podium_ry"], spec["podium_floors"]

    n_seg = (48, 32, 20)[level]
    n_pod = (80, 48, 28)[level]
    bevel = (0.05, 0.025, 0.0)[level]
    plinth = 0.6

    add_plinth(bag, pod_rx + 10.0, pod_ry + 10.0, level)

    # Curved 2-story podium base
    thetas_p = [2.0 * math.pi * i / n_pod for i in range(n_pod)]
    for k in range(pod_fl):
        sc = 1.0 - 0.10 * k
        zb, zt = plinth + k * 4.4, plinth + (k + 1) * 4.4 - 1.1
        g_pts = [superellipse_pt(t, (pod_rx - 2.6) * sc, (pod_ry - 2.6) * sc, 3.2) for t in thetas_p]
        for i in range(n_pod):
            j = (i + 1) % n_pod
            p0, p1 = g_pts[i], g_pts[j]
            dx, dy = p1[0] - p0[0], p1[1] - p0[1]
            sl = math.hypot(dx, dy) + 1e-6
            ux, uy = dx / sl, dy / sl
            m = 0.07 if level < 2 else 0.03
            bag.add([(p0[0] + ux * m, p0[1] + uy * m, zb + m), (p1[0] - ux * m, p1[1] - uy * m, zb + m),
                     (p1[0] - ux * m, p1[1] - uy * m, zt - m), (p0[0] + ux * m, p0[1] + uy * m, zt - m)],
                    "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)], [((i % 17) / 17.0, 0.2, 0.5)] * 4)
            if level == 0 and (i % 2 == 0):
                add_box_prism(bag, (p0[0] - ux * 0.06, p0[1] - uy * 0.06), (p0[0] + ux * 0.06, p0[1] + uy * 0.06),
                              zb, zt, 0.18, 0.12, "Mullion")
        s_pts = [superellipse_pt(t, pod_rx * sc, pod_ry * sc, 3.2) for t in thetas_p]
        add_flat_curved_slab(bag, s_pts, zt, 1.1, top_mat="Concrete", bevel=bevel)

    # Twisting tapering tower body
    thetas = [2.0 * math.pi * i / n_seg for i in range(n_seg)]
    z_start = plinth + pod_fl * 4.4

    def ring_pts(k: int, out_extra: float = 0.0):
        u = k / float(floors)
        sc = 1.0 - (1.0 - top_sc) * (u ** 1.15)
        ang = twist_rad * u
        return [superellipse_pt(t, rx0 * sc + out_extra, ry0 * sc + out_extra, p_exp, 0.0, 0.0, ang) for t in thetas]

    for k in range(floors):
        zb = z_start + k * fh
        zt = zb + fh
        r0 = ring_pts(k, 0.0)
        r1 = ring_pts(k + 1, 0.0)
        is_band = (k % band_every == 0) or (k == floors - 1)

        # Panelized twisting glass facade (each floor segment is a clean quad)
        for i in range(n_seg):
            j = (i + 1) % n_seg
            p00, p10 = r0[i], r0[j]
            p01, p11 = r1[i], r1[j]
            pnorm = ((i + k * 3) % 19) / 19.0
            flnorm = ((k % 6) + 1) / 7.0
            snorm = 0.25 if math.sin(thetas[i]) < 0 else 0.75
            bag.add([(p00[0], p00[1], zb), (p10[0], p10[1], zb), (p11[0], p11[1], zt), (p01[0], p01[1], zt)],
                    "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)], [(pnorm, flnorm, snorm)] * 4)

            # Horizontal spandrel/mullion ring (LOD0: every floor, LOD1: every 2 floors)
            if (level == 0) or (level == 1 and k % 2 == 0):
                add_box_prism(bag, p00, p10, zb - 0.09, zb + 0.09, 0.20, 0.12, "Mullion")

        # Continuous spiraling white aluminum structural bands every N floors & at crown
        if is_band:
            b_pts = ring_pts(k + 1, 0.75)
            add_flat_curved_slab(bag, b_pts, zt - 0.95, 0.95,
                                 top_mat="Roof" if k == floors - 1 else "Aluminum", bevel=bevel)

        # 3 continuous spiraling white aluminum edge ribs wrapping the full height of the tower!
        for rib_idx in (0, n_seg // 3, (2 * n_seg) // 3):
            i = rib_idx % n_seg
            j = (i + 1) % n_seg
            a0, a1 = ring_pts(k, 0.65)[i], ring_pts(k, 0.65)[j]
            b0, b1 = ring_pts(k + 1, 0.65)[i], ring_pts(k + 1, 0.65)[j]
            bag.add([(a0[0], a0[1], zb), (a1[0], a1[1], zb), (b1[0], b1[1], zt), (b0[0], b0[1], zt)],
                    "Aluminum", [(0, k * 0.5), (1, k * 0.5), (1, (k + 1) * 0.5), (0, (k + 1) * 0.5)])

    return bag


# ---------------------------------------------------------------------------
# Archetype 4: Undulating Fin & Glass Organic Shell (parametric D3 family)
# ---------------------------------------------------------------------------
def build_shell_fins(spec: dict, level: int) -> Bag:
    bag = Bag()
    span_x = spec["span_x"]
    depth_y = spec["depth_y"]
    peak_z = spec["peak_z"]
    arch_z = spec["arch_z"]
    rib_count = (spec["rib_count"], max(14, spec["rib_count"] // 2), 8)[level]

    nx = (72, 44, 24)[level]
    ny = (24, 14, 8)[level]
    n_g = (44, 26, 16)[level]
    plinth = 0.6

    add_plinth(bag, span_x * 0.56, depth_y * 0.65, level)

    def shell_z(u: float, v: float) -> float:
        """u in [-1, 1] along X, v in [-1, 1] along Y (-1=front, +1=rear).
        Aerodynamic double-wave shell peaking near center, sweeping down to plaza at both ends,
        and arching gracefully up at the front & rear center portals.
        """
        env_x = max(0.0, 1.0 - u * u)
        # Smooth organic roof crest along X (slight double-wave)
        crest = peak_z * (env_x ** 0.72) * (1.0 + 0.10 * math.cos(u * math.pi * 2.2))
        # Along Y, arches down toward front & rear edges EXCEPT lifted in center for grand glass portal
        portal_lift = math.exp(-((u / 0.44) ** 2))
        edge_drop = (v * v) * (1.0 - 0.68 * portal_lift)
        z = plinth + crest * (1.0 - 0.78 * edge_drop)
        # Front/rear portal arch rim height
        if abs(v) > 0.85:
            t_edge = (abs(v) - 0.85) / 0.15
            z_rim = plinth + arch_z * (portal_lift ** 1.15) * (env_x ** 0.4)
            z = z * (1.0 - 0.35 * t_edge) + max(z, z_rim) * (0.35 * t_edge)
        return max(plinth, z)

    def shell_pt(u: float, v: float, dz: float = 0.0) -> tuple[float, float, float]:
        # Taper depth smoothly near ends u=+-1 so footprint is aerodynamic oval
        taper_y = 0.55 + 0.45 * math.sqrt(max(0.0, 1.0 - 0.82 * u * u))
        x = u * (span_x * 0.5)
        y = v * (depth_y * 0.5) * taper_y
        z = shell_z(u, v) + dz
        return x, y, z

    # Outer & inner aerodynamic concrete/roof shell with thick aluminum-rimmed front/rear edges
    thick = 1.25
    us = [-1.0 + 2.0 * i / nx for i in range(nx + 1)]
    vs = [-1.0 + 2.0 * j / ny for j in range(ny + 1)]

    for i in range(nx):
        for j in range(ny):
            u0, u1, v0, v1 = us[i], us[i + 1], vs[j], vs[j + 1]
            # Top roof shell
            p00, p10 = shell_pt(u0, v0, thick), shell_pt(u1, v0, thick)
            p11, p01 = shell_pt(u1, v1, thick), shell_pt(u0, v1, thick)
            bag.add([p00, p10, p11, p01], "Roof", [(p[0] / 6, p[1] / 6) for p in (p00, p10, p11, p01)])
            # Bottom soffit shell
            b00, b10 = shell_pt(u0, v0, 0.0), shell_pt(u1, v0, 0.0)
            b11, b01 = shell_pt(u1, v1, 0.0), shell_pt(u0, v1, 0.0)
            bag.add([b01, b11, b10, b00], "Concrete", [(p[0] / 4, p[1] / 4) for p in (b01, b11, b10, b00)])

    # Front & rear aluminum fascia edges closing shell thickness
    for v_edge, flip in ((-1.0, False), (1.0, True)):
        for i in range(nx):
            u0, u1 = us[i], us[i + 1]
            b0, b1 = shell_pt(u0, v_edge, 0.0), shell_pt(u1, v_edge, 0.0)
            t0, t1 = shell_pt(u0, v_edge, thick), shell_pt(u1, v_edge, thick)
            pts = [b1, b0, t0, t1] if flip else [b0, b1, t1, t0]
            bag.add(pts, "Aluminum", [(i * 0.5, 0.05), ((i + 1) * 0.5, 0.05), ((i + 1) * 0.5, 0.95), (i * 0.5, 0.95)])

    # Flowing warm-timber / brushed metallic parametric louver ribs sweeping horizontally across the shell!
    rib_depth = 0.55
    rib_h = 0.24
    for r in range(rib_count):
        v_rib = -0.96 + 1.92 * (r / max(1, rib_count - 1))
        for i in range(nx):
            u0, u1 = us[i], us[i + 1]
            p0 = shell_pt(u0, v_rib, thick + 0.08)
            p1 = shell_pt(u1, v_rib, thick + 0.08)
            # Small extruded fin crest along the shell
            q0 = (p0[0], p0[1], p0[2] + rib_depth)
            q1 = (p1[0], p1[1], p1[2] + rib_depth)
            # Front, back, top of each flowing rib
            uv = [(i * 0.4, 0.0), ((i + 1) * 0.4, 0.0), ((i + 1) * 0.4, 1.0), (i * 0.4, 1.0)]
            bag.add([(p0[0], p0[1] - rib_h, p0[2]), (p1[0], p1[1] - rib_h, p1[2]),
                     (q1[0], q1[1] - rib_h * 0.6, q1[2]), (q0[0], q0[1] - rib_h * 0.6, q0[2])], "Timber", uv)
            bag.add([(p1[0], p1[1] + rib_h, p1[2]), (p0[0], p0[1] + rib_h, p0[2]),
                     (q0[0], q0[1] + rib_h * 0.6, q0[2]), (q1[0], q1[1] + rib_h * 0.6, q1[2])], "Timber", uv)
            bag.add([(q0[0], q0[1] - rib_h * 0.6, q0[2]), (q1[0], q1[1] - rib_h * 0.6, q1[2]),
                     (q1[0], q1[1] + rib_h * 0.6, q1[2]), (q0[0], q0[1] + rib_h * 0.6, q0[2])], "Timber", uv)

    # Recessed arched panelized glass curtain walls inside front & rear portals
    floors = [plinth, 4.6, 8.8, 13.0, 17.5, 22.0]
    for v_wall, sgn in ((-0.76, -1.0), (0.76, 1.0)):
        ugs = [-0.88 + 1.76 * i / n_g for i in range(n_g + 1)]
        for i in range(n_g):
            u0, u1 = ugs[i], ugs[i + 1]
            p0 = shell_pt(u0, v_wall, 0.35)
            p1 = shell_pt(u1, v_wall, 0.35)
            # Ensure outward facing normal
            if sgn > 0:
                p0, p1 = p1, p0
            dx, dy = p1[0] - p0[0], p1[1] - p0[1]
            sl = math.hypot(dx, dy) + 1e-6
            ux, uy = dx / sl, dy / sl
            zt0, zt1 = p0[2], p1[2]
            if max(zt0, zt1) <= plinth + 0.5:
                continue
            pnorm = (i % 19) / 19.0
            for fi in range(len(floors) - 1):
                zb, zt = floors[fi], floors[fi + 1]
                if zb >= max(zt0, zt1) - 0.2:
                    break
                a1, b1 = min(zt, zt0), min(zt, zt1)
                if min(a1, b1) <= zb + 0.25:
                    continue
                m = 0.07 if level < 2 else 0.03
                g0, g1 = (p0[0] + ux * m, p0[1] + uy * m), (p1[0] - ux * m, p1[1] - uy * m)
                bag.add([(g0[0], g0[1], zb + m), (g1[0], g1[1], zb + m), (g1[0], g1[1], b1 - m), (g0[0], g0[1], a1 - m)],
                        "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)], [(pnorm, (fi + 1) / 5.0, 0.25 if sgn < 0 else 0.75)] * 4)
                if level == 0:
                    add_box_prism(bag, p0, p1, zb - 0.07, zb + 0.07, 0.16, 0.14, "Mullion")
            if level == 0:
                add_box_prism(bag, (p0[0] - ux * 0.07, p0[1] - uy * 0.07), (p0[0] + ux * 0.07, p0[1] + uy * 0.07),
                              plinth, zt0, 0.22, 0.16, "Mullion")
            elif level == 1 and (i % 2 == 0):
                add_box_prism(bag, (p0[0] - ux * 0.06, p0[1] - uy * 0.06), (p0[0] + ux * 0.06, p0[1] + uy * 0.06),
                              plinth, zt0, 0.16, 0.10, "Mullion")
    return bag


# ---------------------------------------------------------------------------
# Archetype 5: Sculptural Void Atrium (parametric D5 family)
# ---------------------------------------------------------------------------
def build_void_atrium(spec: dict, level: int) -> Bag:
    """Clean quad-topology monumental arch/ring shell with a massive rounded central through-void,
    curved faceted glass atrium lining the inner void walls, and a sleek skybridge spanning the opening.
    Zero messy booleans — pure analytical arch-loop parameterization!
    """
    bag = Bag()
    rx_out = spec["outer_rx"]
    z_out = spec["outer_z"]
    depth_y = spec["depth_y"]
    vrx = spec["void_rx"]
    vz = spec["void_z"]
    bridge_z = spec["bridge_z"]

    nu = (64, 36, 20)[level]  # around the arch from left ground (0) over crown (pi/2) to right ground (pi)
    nv = (20, 12, 8)[level]   # along depth Y (-1..+1)
    plinth = 0.6

    add_plinth(bag, rx_out + 10.0, depth_y * 0.85, level)

    def arch_pt(u: float, v: float, is_inner: bool) -> tuple[float, float, float]:
        """u in [0, pi]: 0 = right foot (+X), pi/2 = top crown, pi = left foot (-X).
        v in [-1, 1]: -1 = front (-Y), +1 = rear (+Y).
        """
        c, s = math.cos(u), math.sin(u)
        if not is_inner:
            # Sculptural pinched-foot fluid arch (tapers gracefully inward near ground, blooms wide at mid-height)
            bloom = 0.78 + 0.28 * math.sin(u) + 0.08 * math.sin(2.0 * u)
            ax = rx_out * bloom * c
            az = plinth + (z_out - plinth) * (s ** 0.74) * (1.0 + 0.09 * c)
            hy = depth_y * 0.5 * (0.76 + 0.24 * (1.0 - s * 0.45)) * (1.0 - 0.10 * v * v)
            return ax, v * hy, max(plinth, az)
        else:
            flare = 1.0 + 0.24 * (v * v)
            ix = vrx * flare * c
            iz = plinth + (vz * 2.0 * (0.94 + 0.14 * v * v)) * (s ** 0.80)
            hy = depth_y * 0.5 * (0.76 + 0.24 * (1.0 - s * 0.45)) * (1.0 - 0.10 * v * v)
            return ix, v * hy, max(plinth, iz)

    us = [math.pi * i / nu for i in range(nu + 1)]
    vs = [-1.0 + 2.0 * j / nv for j in range(nv + 1)]

    # 1. Outer monolithic white architectural concrete / roof shell
    for i in range(nu):
        for j in range(nv):
            u0, u1, v0, v1 = us[i], us[i + 1], vs[j], vs[j + 1]
            p00, p10 = arch_pt(u0, v0, False), arch_pt(u1, v0, False)
            p11, p01 = arch_pt(u1, v1, False), arch_pt(u0, v1, False)
            mat = "Roof" if 0.25 * math.pi < 0.5 * (u0 + u1) < 0.75 * math.pi else "Concrete"
            bag.add([p00, p01, p11, p10], mat, [(i * 0.4, j * 0.4), (i * 0.4, (j + 1) * 0.4), ((i + 1) * 0.4, (j + 1) * 0.4), ((i + 1) * 0.4, j * 0.4)])

    # 2. Inner through-void lining: curved panelized dark glass atrium with physical mullions!
    for i in range(nu):
        for j in range(nv):
            u0, u1, v0, v1 = us[i], us[i + 1], vs[j], vs[j + 1]
            p00, p10 = arch_pt(u0, v0, True), arch_pt(u1, v0, True)
            p11, p01 = arch_pt(u1, v1, True), arch_pt(u0, v1, True)
            pnorm = ((i + j * 3) % 19) / 19.0
            flnorm = ((i % 5) + 1) / 6.0
            is_glass = (0.03 * math.pi < 0.5 * (u0 + u1) < 0.43 * math.pi) or (0.57 * math.pi < 0.5 * (u0 + u1) < 0.97 * math.pi)
            if is_glass:
                bag.add([p00, p10, p11, p01], "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)], [(pnorm, flnorm, 0.5)] * 4)
                # Crisp dark aluminum mullions framing the curved atrium glass (LOD0/1)
                if (level == 0 and (j % 2 == 0)) or (level == 1 and (j % 4 == 0)):
                    # Rib along u
                    add_box_prism(bag, (p00[0], p00[1]), (p10[0], p10[1]), min(p00[2], p10[2]) - 0.08, max(p00[2], p10[2]) + 0.08, 0.12, 0.12, "Mullion")
                if level == 0 and (i % 3 == 0):
                    # Horizontal bar along v
                    add_box_prism(bag, (p00[0], p00[1]), (p01[0], p01[1]), p00[2] - 0.08, p00[2] + 0.08, 0.12, 0.12, "Mullion")
            else:
                bag.add([p00, p10, p11, p01], "Concrete", [(i * 0.4, j * 0.4), ((i + 1) * 0.4, j * 0.4), ((i + 1) * 0.4, (j + 1) * 0.4), (i * 0.4, (j + 1) * 0.4)])

    # 3. Front & rear sculpted faces bridging outer shell to inner void (white concrete + aluminum rim)
    # Note: u runs from +X (0) over top (pi/2) to -X (pi), so on front face (-Y, normal=(0,-1,0)) CCW is [i1, i0, m0, m1].
    for v_end, flip in ((-1.0, True), (1.0, False)):
        for i in range(nu):
            u0, u1 = us[i], us[i + 1]
            o0, o1 = arch_pt(u0, v_end, False), arch_pt(u1, v_end, False)
            i0, i1 = arch_pt(u0, v_end, True), arch_pt(u1, v_end, True)
            # Midpoint ring to separate crisp aluminum inner-void rim from concrete body
            m0 = (i0[0] + (o0[0] - i0[0]) * 0.14, i0[1], i0[2] + (o0[2] - i0[2]) * 0.14)
            m1 = (i1[0] + (o1[0] - i1[0]) * 0.14, i1[1], i1[2] + (o1[2] - i1[2]) * 0.14)
            q_rim = [i1, i0, m0, m1] if flip else [i0, i1, m1, m0]
            q_body = [m1, m0, o0, o1] if flip else [m0, m1, o1, o0]
            bag.add(q_rim, "Aluminum", [(i * 0.5, 0.05), ((i + 1) * 0.5, 0.05), ((i + 1) * 0.5, 0.95), (i * 0.5, 0.95)])
            bag.add(q_body, "Concrete", [(p[0] / 5, p[2] / 5) for p in q_body])

    # 4. Sleek skybridge spanning across the through-void!
    bx0, bx1 = -(vrx + 3.0), (vrx + 3.0)
    by0, by1 = -3.4, 3.4
    bz0, bz1 = bridge_z, bridge_z + 1.15
    # Bridge white aluminum deck box
    bag.add([(bx0, by0, bz1), (bx1, by0, bz1), (bx1, by1, bz1), (bx0, by1, bz1)], "Concrete", [(0, 0), (8, 0), (8, 2), (0, 2)])
    bag.add([(bx0, by1, bz0), (bx1, by1, bz0), (bx1, by0, bz0), (bx0, by0, bz0)], "Concrete", [(0, 0), (8, 0), (8, 2), (0, 2)])
    bag.add([(bx0, by0, bz0), (bx1, by0, bz0), (bx1, by0, bz1), (bx0, by0, bz1)], "Aluminum", [(0, 0.05), (12, 0.05), (12, 0.95), (0, 0.95)])
    bag.add([(bx1, by1, bz0), (bx0, by1, bz0), (bx0, by1, bz1), (bx1, by1, bz1)], "Aluminum", [(0, 0.05), (12, 0.05), (12, 0.95), (0, 0.95)])
    # Glass balustrade railings along both sides of skybridge
    for r_y, flip in ((by0 + 0.1, False), (by1 - 0.1, True)):
        p_a, p_b = (bx0, r_y), (bx1, r_y)
        if flip:
            p_a, p_b = p_b, p_a
        bag.add([(p_a[0], p_a[1], bz1), (p_b[0], p_b[1], bz1), (p_b[0], p_b[1], bz1 + 1.35), (p_a[0], p_a[1], bz1 + 1.35)],
                "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)], [(0.5, 0.5, 0.5)] * 4)

    return bag


# ---------------------------------------------------------------------------
# Archetype 6: Terraced Biophilic Curve Complex (parametric D6 family)
# ---------------------------------------------------------------------------
def build_terraced_curve(spec: dict, level: int) -> Bag:
    """Cascading fluid white curved terraces stepping back like an organic hill,
    with continuous curved greenery planter bands and deeply recessed panelized glass facades.
    """
    bag = Bag()
    rx0 = spec["base_rx"]
    ry0 = spec["base_ry"]
    layers = spec["layers"]
    fh = spec["floor_height"]
    st = spec["slab_thick"]

    n_slab = (112, 64, 32)[level]
    n_glass = (64, 40, 24)[level]
    bevel = (0.06, 0.03, 0.0)[level]
    plinth = 0.6

    add_plinth(bag, rx0 + 10.0, ry0 + 10.0, level)

    thetas_s = [2.0 * math.pi * i / n_slab for i in range(n_slab)]
    thetas_g = [2.0 * math.pi * i / n_glass for i in range(n_glass)]

    def wave_curve_pt(theta: float, rx: float, ry: float, cx: float, cy: float, k: int) -> tuple[float, float]:
        """Organic undulating hill-terrace contour with gentle S-wave ripples."""
        c, s = math.cos(theta), math.sin(theta)
        rb = (abs(c) ** 3.0 + abs(s) ** 3.0) ** (-1.0 / 3.0)
        ripple = 1.0 + 0.09 * math.sin(theta * 3.0 + k * 0.45) + 0.05 * math.cos(theta * 2.0 - 0.6)
        return cx + c * rb * rx * ripple, cy + s * rb * ry * ripple

    for k in range(layers):
        u = k / max(1, layers - 1)
        # Step back progressively toward the left-rear hill crest (-X, +Y)
        sc_x = 1.0 - 0.42 * (u ** 1.08)
        sc_y = 1.0 - 0.38 * (u ** 1.05)
        cx = -10.0 * u
        cy = 5.5 * u
        zb = plinth + k * fh
        zt = zb + fh - st

        # Recessed faceted glass curtain wall under terrace k
        g_pts = [wave_curve_pt(t, rx0 * sc_x - 3.6, ry0 * sc_y - 3.6, cx, cy, k) for t in thetas_g]
        for i in range(n_glass):
            j = (i + 1) % n_glass
            p0, p1 = g_pts[i], g_pts[j]
            dx, dy = p1[0] - p0[0], p1[1] - p0[1]
            sl = math.hypot(dx, dy) + 1e-6
            ux, uy = dx / sl, dy / sl
            m = 0.075 if level < 2 else 0.04
            g0, g1 = (p0[0] + ux * m, p0[1] + uy * m), (p1[0] - ux * m, p1[1] - uy * m)
            pnorm, snorm = ((i + k * 4) % 19) / 19.0, 0.25 if math.sin(thetas_g[i]) < 0 else 0.75
            bag.add([(g0[0], g0[1], zb + m), (g1[0], g1[1], zb + m), (g1[0], g1[1], zt - m), (g0[0], g0[1], zt - m)],
                    "Glass", [(0, 0), (1, 0), (1, 1), (0, 1)], [(pnorm, (k + 1) / float(layers + 1), snorm)] * 4)
            if level == 0:
                add_box_prism(bag, (p0[0] - ux * 0.07, p0[1] - uy * 0.07), (p0[0] + ux * 0.07, p0[1] + uy * 0.07),
                              zb, zt, 0.20, 0.14, "Mullion")
                add_box_prism(bag, p0, p1, zb, zb + 0.14, 0.16, 0.12, "Mullion")
            elif level == 1 and (i % 2 == 0):
                add_box_prism(bag, (p0[0] - ux * 0.06, p0[1] - uy * 0.06), (p0[0] + ux * 0.06, p0[1] + uy * 0.06),
                              zb, zt, 0.14, 0.08, "Mullion")

        # Sweeping white terrace slab
        s_pts = [wave_curve_pt(t, rx0 * sc_x, ry0 * sc_y, cx, cy, k) for t in thetas_s]
        add_flat_curved_slab(bag, s_pts, zt, st, top_mat="Roof" if k == layers - 1 else "Concrete", bevel=bevel, center_xy=(cx, cy))

        # Biophilic planter curb + scatter point export for real Unity FoliageKit (kit_heath) clusters!
        if k < layers - 1:
            f_out = offset_closed_loop(s_pts, -0.35)
            f_in = offset_closed_loop(s_pts, -2.20)
            f_mid = offset_closed_loop(s_pts, -1.25)
            z_base = zt + st
            # Planter dark soil bed (so real foliage kits sit naturally in soil planters)
            for i in range(n_slab):
                j = (i + 1) % n_slab
                o0, o1, in0, in1 = f_out[i], f_out[j], f_in[i], f_in[j]
                bag.add([(o0[0], o0[1], z_base + 0.06), (o1[0], o1[1], z_base + 0.06),
                         (in1[0], in1[1], z_base + 0.06), (in0[0], in0[1], z_base + 0.06)],
                        "Soil", [(i * 0.4, 0), ((i + 1) * 0.4, 0), ((i + 1) * 0.4, 1), (i * 0.4, 1)])
            # Export dense FoliageKit scatter points once (at LOD0)
            if level == 0:
                if "_foliage_pts" not in spec:
                    spec["_foliage_pts"] = []
                rng_f = np.random.default_rng(100 + k * 31)
                for i in range(0, n_slab, 2):
                    mx, my = f_mid[i]
                    ox, oy = f_out[i]
                    # Two staggered rows along the curved planter rim for lush architectural greenery
                    for row_t in (0.35, 0.72):
                        px = ox + (mx - ox) * row_t + float(rng_f.uniform(-0.22, 0.22))
                        py = oy + (my - oy) * row_t + float(rng_f.uniform(-0.22, 0.22))
                        yaw = float(rng_f.uniform(0.0, 360.0))
                        sc = float(rng_f.uniform(0.95, 1.55))
                        variant = int(rng_f.integers(0, 4))
                        spec["_foliage_pts"].append([round(px, 3), round(py, 3), round(z_base + 0.02, 3), round(yaw, 1), round(sc, 3), variant])

    return bag


# ---------------------------------------------------------------------------
# Procedural shared PBR textures (zero PIL dependency)
# ---------------------------------------------------------------------------
def _save_rgba_png(arr_u8: np.ndarray, path: Path, is_data: bool = False):
    h, w, _ = arr_u8.shape
    img = bpy.data.images.new(path.stem, width=w, height=h, alpha=True)
    if is_data:
        img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set((np.flipud(arr_u8).astype(np.float32) / 255.0).ravel())
    img.filepath_raw = str(path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def write_shared_textures(dest: Path):
    rng = np.random.default_rng(42)
    # 1. Brushed white aluminum fascia panels (vertical joints)
    w, h = 1024, 512
    arr = np.full((h, w, 4), 255, dtype=np.float32)
    arr[:, :, :3] = (228.0, 231.0, 235.0)
    for p in range(4):
        arr[:, p * 256:(p + 1) * 256, :3] += rng.uniform(-5.0, 5.0)
    arr[:, :, :3] = np.clip(arr[:, :, :3] + rng.normal(0.0, 1.5, (h, w, 1)), 0, 255)
    for x in (0, 256, 512, 768):
        arr[:, x:min(w, x + 5), :3] = (95.0, 100.0, 108.0)
    arr[:6, :, :3] = (160.0, 165.0, 172.0)
    arr[-6:, :, :3] = (150.0, 156.0, 162.0)
    _save_rgba_png(arr.astype(np.uint8), dest / "modern_Aluminum_BaseColor.png", is_data=False)

    mask = np.zeros((h, w, 4), dtype=np.uint8)
    mask[:, :, 0], mask[:, :, 1], mask[:, :, 2], mask[:, :, 3] = 122, 248, 180, 178
    for x in (0, 256, 512, 768):
        mask[:, x:min(w, x + 5), 1] = 80
        mask[:, x:min(w, x + 5), 3] = 60
    _save_rgba_png(mask, dest / "modern_Aluminum_MaskMap.png", is_data=True)

    # 1b. Brushed aluminum panel Normal Map: sharp vertical seam V-grooves + subtle architectural oil-canning pillowing!
    ay, ax = np.mgrid[0:h, 0:w].astype(np.float32)
    h_map = np.zeros((h, w), dtype=np.float32)
    for p in range(4):
        x0, x1 = p * 256, (p + 1) * 256
        u_loc = (ax[:, x0:x1] - x0) / 256.0
        v_loc = ay[:, x0:x1] / float(h)
        # Subtle panel pillowing / oil-canning distortion (different phase per panel)
        ph = p * 1.7 + 0.5
        oil = (np.sin(math.pi * u_loc) * np.sin(math.pi * v_loc) * (0.35 + 0.15 * math.sin(ph))
               + 0.18 * np.sin(2.0 * math.pi * u_loc + ph) * np.sin(math.pi * v_loc))
        h_map[:, x0:x1] = oil * 0.25
    # Crisp vertical V-groove panel seams
    for x in (0, 256, 512, 768):
        for dx, depth in ((0, -2.4), (1, -3.2), (2, -3.2), (3, -2.4), (4, -1.0)):
            if x + dx < w:
                h_map[:, x + dx] += depth
    # Top/bottom lip edge groove
    h_map[:4, :] -= 1.2
    h_map[-4:, :] -= 1.2
    # Convert heightmap -> tangent-space GL normal map
    gx_n = (np.roll(h_map, -1, axis=1) - np.roll(h_map, 1, axis=1)) * 0.55
    gy_n = (np.roll(h_map, -1, axis=0) - np.roll(h_map, 1, axis=0)) * 0.55
    nz = np.ones_like(gx_n)
    inv_l = 1.0 / np.sqrt(gx_n * gx_n + gy_n * gy_n + nz * nz)
    n_arr = np.full((h, w, 4), 255, dtype=np.uint8)
    n_arr[:, :, 0] = np.clip((-gx_n * inv_l * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    n_arr[:, :, 1] = np.clip((gy_n * inv_l * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    n_arr[:, :, 2] = np.clip((nz * inv_l * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    _save_rgba_png(n_arr, dest / "modern_Aluminum_Normal.png", is_data=True)

    # 2. Neutral pale architectural concrete (no heavy grid normal artifacts on roof)
    cw, ch = 1024, 1024
    c_arr = np.full((ch, cw, 4), 255, dtype=np.float32)
    c_arr[:, :, :3] = (214.0, 212.0, 206.0)
    gy, gx = np.mgrid[0:ch, 0:cw]
    mottle = (np.sin(gx * 2 * math.pi / 256.0) * np.cos(gy * 2 * math.pi / 256.0) * 4.0
              + np.sin((gx + gy) * 2 * math.pi / 512.0) * 3.0)
    c_arr[:, :, :3] = np.clip(c_arr[:, :, :3] + mottle[:, :, None] + rng.normal(0.0, 2.0, (ch, cw, 1)), 0, 255)
    for y in (0, 256, 512, 768):
        c_arr[y:min(ch, y + 3), :, :3] -= 14.0
    for x in (0, 512):
        c_arr[:, x:min(cw, x + 3), :3] -= 12.0
    _save_rgba_png(np.clip(c_arr, 0, 255).astype(np.uint8), dest / "modern_Concrete_BaseColor.png", is_data=False)

    cmask = np.zeros((ch, cw, 4), dtype=np.uint8)
    cmask[:, :, 0], cmask[:, :, 1], cmask[:, :, 2], cmask[:, :, 3] = 0, 242, 128, 66
    for y in (0, 256, 512, 768):
        cmask[y:min(ch, y + 3), :, 1] = 175
    _save_rgba_png(cmask, dest / "modern_Concrete_MaskMap.png", is_data=True)

    # 3. Warm architectural timber / anodized bronze louver texture (D3)
    tw, th = 512, 512
    t_arr = np.full((th, tw, 4), 255, dtype=np.float32)
    t_arr[:, :, :3] = (176.0, 144.0, 108.0)
    tgy, tgx = np.mgrid[0:th, 0:tw]
    grain = np.sin(tgy * 0.35 + np.sin(tgx * 0.04) * 3.0) * 10.0 + rng.normal(0.0, 3.5, (th, tw))
    t_arr[:, :, :3] = np.clip(t_arr[:, :, :3] + grain[:, :, None], 0, 255)
    _save_rgba_png(t_arr.astype(np.uint8), dest / "modern_Timber_BaseColor.png", is_data=False)
    tmask = np.zeros((th, tw, 4), dtype=np.uint8)
    tmask[:, :, 0], tmask[:, :, 1], tmask[:, :, 2], tmask[:, :, 3] = 18, 240, 128, 92
    _save_rgba_png(tmask, dest / "modern_Timber_MaskMap.png", is_data=True)

    # 4. Biophilic lush greenery planter texture (D6)
    fw, fh_p = 512, 512
    f_arr = np.full((fh_p, fw, 4), 255, dtype=np.float32)
    fgy, fgx = np.mgrid[0:fh_p, 0:fw]
    leaf = (np.sin(fgx * 0.25) * np.cos(fgy * 0.25) * 18.0
            + np.sin((fgx + fgy) * 0.6) * 12.0
            + rng.normal(0.0, 14.0, (fh_p, fw)))
    f_arr[:, :, 0] = np.clip(64.0 + leaf * 0.6, 20, 150)
    f_arr[:, :, 1] = np.clip(104.0 + leaf * 1.1, 45, 195)
    f_arr[:, :, 2] = np.clip(48.0 + leaf * 0.4, 18, 110)
    _save_rgba_png(f_arr.astype(np.uint8), dest / "modern_Foliage_BaseColor.png", is_data=False)
    fmask = np.zeros((fh_p, fw, 4), dtype=np.uint8)
    fmask[:, :, 0], fmask[:, :, 1], fmask[:, :, 2], fmask[:, :, 3] = 0, 220, 128, 42
    _save_rgba_png(fmask, dest / "modern_Foliage_MaskMap.png", is_data=True)


# ---------------------------------------------------------------------------
# Mesh export (welded curved shells + 40 deg sharp edge split)
# ---------------------------------------------------------------------------
def _fibonacci_hemisphere(n: int) -> list[Vector]:
    dirs = []
    ga = math.pi * (3.0 - math.sqrt(5.0))
    for i in range(n):
        z = (i + 0.5) / n  # [0..1] upper hemisphere
        r = math.sqrt(max(0.0, 1.0 - z * z))
        th = ga * i
        dirs.append(Vector((math.cos(th) * r, math.sin(th) * r, z)).normalized())
    return dirs


_HEMI_16 = _fibonacci_hemisphere(16)


def bake_vertex_ao(bm: bmesh.types.BMesh, skip_mat_ids: set[int], max_dist: float = 16.0):
    """Raycast geometric architectural AO onto vertex color G channel for all non-glass surfaces
    (captures deep canopy soffits, arched vaults, slab overhangs, and facade recesses)."""
    bvh = BVHTree.FromBMesh(bm)
    col_layer = bm.loops.layers.color.get("Color")
    if col_layer is None:
        return
    # Compute AO per vertex (weighted by average normal of non-glass faces)
    bm.verts.ensure_lookup_table()
    v_ao = {}
    for v in bm.verts:
        n = v.normal
        if n.length < 1e-5:
            v_ao[v.index] = 1.0
            continue
        n = n.normalized()
        up = Vector((0.0, 0.0, 1.0)) if abs(n.z) < 0.9 else Vector((1.0, 0.0, 0.0))
        t = n.cross(up).normalized()
        b = n.cross(t).normalized()
        origin = v.co + n * 0.08
        occ = 0.0
        for d in _HEMI_16:
            wdir = (t * d.x + b * d.y + n * d.z).normalized()
            hit, _, _, dist = bvh.ray_cast(origin, wdir, max_dist)
            if hit is not None:
                # Closer occlusion darkens more strongly (physically-inspired architectural falloff)
                occ += max(0.0, 1.0 - (dist / max_dist) ** 0.75)
        ao = max(0.18, min(1.0, 1.0 - (occ / len(_HEMI_16)) * 1.15))
        v_ao[v.index] = ao

    for f in bm.faces:
        if f.material_index in skip_mat_ids:
            continue
        for lp in f.loops:
            c = lp[col_layer]
            ao = v_ao.get(lp.vert.index, 1.0)
            lp[col_layer] = (c[0], ao, c[2], 1.0)


def create_mesh(scene, name: str, bag: Bag, mats: dict, smooth_mats=("Concrete", "Roof", "Aluminum", "Timber", "Foliage", "Soil")):
    mat_names = sorted({m for _, _, m, _ in bag.quads})
    mat_idx = {m: i for i, m in enumerate(mat_names)}
    smooth_ids = {mat_idx[m] for m in smooth_mats if m in mat_idx}
    glass_ids = {mat_idx[m] for m in ("Glass", "LobbyGlass", "LobbyLight") if m in mat_idx}

    verts, faces, uvs, cols, f_mats, f_smooth = [], [], [], [], [], []
    for pts, uv, mat, col in bag.quads:
        bv = len(verts)
        verts.extend(pts)
        faces.append([bv, bv + 1, bv + 2, bv + 3])
        uvs.extend(uv)
        cols.extend(col)
        f_mats.append(mat_idx[mat])
        f_smooth.append(mat in smooth_mats)

    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    for mn in mat_names:
        me.materials.append(mats[mn])
    for poly, mi, sm in zip(me.polygons, f_mats, f_smooth):
        poly.material_index = mi
        poly.use_smooth = sm

    uv_layer = me.uv_layers.new(name="UVMap")
    for li, uv in enumerate(uvs):
        uv_layer.data[li].uv = uv
    col_attr = me.color_attributes.new(name="Color", type="BYTE_COLOR", domain="CORNER")
    for li, c in enumerate(cols):
        col_attr.data[li].color = (c[0], c[1], c[2], 1.0)
    me.update()

    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    sverts = list({v for f in bm.faces if f.material_index in smooth_ids for v in f.verts})
    bmesh.ops.remove_doubles(bm, verts=sverts, dist=0.002)
    bm.normal_update()

    # Bake true geometric architectural AO into vertex color G channel before edge split
    bake_vertex_ao(bm, skip_mat_ids=glass_ids, max_dist=16.0)

    sharp = []
    crease = math.radians(40.0)
    for e in bm.edges:
        if len(e.link_faces) == 2:
            f0, f1 = e.link_faces[0], e.link_faces[1]
            if f0.material_index != f1.material_index:
                sharp.append(e)
            elif f0.material_index in smooth_ids and f0.normal.angle(f1.normal, 0.0) > crease:
                sharp.append(e)
    if sharp:
        bmesh.ops.split_edges(bm, edges=sharp)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    me.update()

    obj = bpy.data.objects.new(name, me)
    scene.collection.objects.link(obj)
    return obj, len(me.polygons) * 2, len(mat_names)


def make_mats():
    mats = {}
    for name in ("Concrete", "Roof", "Aluminum", "Mullion", "Glass", "LobbyGlass", "LobbyLight", "Plaza", "Timber", "Foliage", "Soil"):
        mats[name] = bpy.data.materials.new(name)
    return mats


BUILDERS = {
    "ribbon": build_ribbon,
    "cantilever_stack": build_cantilever_stack,
    "shell_fins": build_shell_fins,
    "twisted_tower": build_twisted_tower,
    "void_atrium": build_void_atrium,
    "terraced_curve": build_terraced_curve,
}

bpy.ops.wm.read_factory_settings(use_empty=True)
write_shared_textures(models_dir)

manifest = []
for spec in presets:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    mats = make_mats()
    builder = BUILDERS[spec["archetype"]]
    ident = spec["id"]
    lod_objs = []
    lods_info = {}
    for lv in (0, 1, 2):
        bag = builder(spec, lv)
        obj, tris, nm = create_mesh(scene, f"{ident}_LOD{lv}", bag, mats)
        lod_objs.append(obj)
        lods_info[f"LOD{lv}"] = {"tris": tris, "materials": nm}

    bpy.ops.object.select_all(action="DESELECT")
    for obj in lod_objs:
        obj.select_set(True)
    fbx_path = models_dir / f"{ident}.fbx"
    bpy.ops.export_scene.fbx(
        filepath=str(fbx_path),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        mesh_smooth_type="FACE",
        bake_space_transform=True,
    )
    if "_foliage_pts" in spec and spec["_foliage_pts"]:
        fp = models_dir / f"{ident}_foliage_points.txt"
        fp.write_text("\n".join(" ".join(map(str, row)) for row in spec["_foliage_pts"]) + "\n", encoding="utf-8")
    entry = {
        "id": ident,
        "title": spec["title"],
        "archetype": spec["archetype"],
        "fbx": f"{ident}.fbx",
        "foliage_points": f"{ident}_foliage_points.txt" if "_foliage_pts" in spec else "",
        "lods": lods_info,
        "cam_hero": spec["cam_hero"],
        "cam_tgt": spec["cam_tgt"],
        "cam_close": spec["cam_close"],
        "cam_close_tgt": spec["cam_close_tgt"],
    }
    manifest.append(entry)
    print("BUILT:", ident, json.dumps(lods_info))

(models_dir / "manifest.json").write_text(json.dumps({"models": manifest}, ensure_ascii=False, indent=2), encoding="utf-8")
print("MANIFEST:", models_dir / "manifest.json")
