"""VIM-003 (2) D1 Flowing Ribbon Cultural Pavilion (v2): sculptural thick ribbon arch + bold curved corners + panelized glass.

    blender -b --factory-startup -t 4 -P ribbon_build.py -- --out <dir> [--fbx] [--preview]

v2 refinements from v1 visual comparison against multi-view plates:
- Stronger rounded-quad footprint (p=3.8) with distinct high right-front main hall (+X) and lower left wing (-X),
  eliminating the overly circular disc look in aerial & hero views.
- Sculptural lower canopy ribbon with deep, thick concrete abutment legs sweeping into the plaza (ground contact),
  a soaring front cantilevered arch (14 m reach, vault soffit), and continuous aluminum fascia (1.8-2.2 m).
- Bolder upper roof ribbon fascia (2.1-2.5 m) with crisp chamfered aluminum panel joints and contoured roof valley
  connecting main hall and left wing.
- Deeply recessed flat-faceted dark glass curtain wall with physical dark aluminum mullions, floor slab bands,
  and per-panel normalized UV [0,1]x[0,1] + deterministic room seed in vertex color for KitArchGlass.shader.
"""
from __future__ import annotations

import json
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
opt = {argv[i][2:]: (argv[i + 1] if i + 1 < len(argv) and not argv[i + 1].startswith("--") else True)
       for i in range(len(argv)) if argv[i].startswith("--")}

out = Path(opt.get("out", "D:/AI-Runs/VastCore/vim-lighting-20261230/m003/d1_ribbon")).resolve()
model_dir = out / "model"
prev_dir = out / "blender_preview"
model_dir.mkdir(parents=True, exist_ok=True)
prev_dir.mkdir(parents=True, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


# ---------------------------------------------------------------------------
# Parametric footprint & flowing elevation profiles
# ---------------------------------------------------------------------------
def smooth_bump(theta: float, center: float, width: float) -> float:
    d = math.atan2(math.sin(theta - center), math.cos(theta - center))
    if abs(d) >= width:
        return 0.0
    t = 0.5 * (1.0 + math.cos(math.pi * d / width))
    return t * t


def plan_point(theta: float, inset: float = 0.0) -> tuple[float, float]:
    """Bold rounded-rectangle organic footprint (p=3.8) with taller, deeper right main hall (+X)
    and compact lower left wing (-X), tighter aspect ratio matching the hero plate.
    """
    c, s = math.cos(theta), math.sin(theta)
    p = 3.8
    r_base = (abs(c) ** p + abs(s) ** p) ** (-1.0 / p)
    rx = 36.5
    ry = 24.0
    depth_mod = (
        1.0
        + 0.16 * math.tanh(c * 1.6)
        - 0.15 * smooth_bump(theta, -0.70 * math.pi, 0.32 * math.pi)
        - 0.08 * smooth_bump(theta, 0.72 * math.pi, 0.28 * math.pi)
    )
    x = c * r_base * rx
    y = s * r_base * ry * depth_mod
    if inset != 0.0:
        eps = 1e-4
        x1, y1 = plan_point(theta + eps, 0.0)
        x0, y0 = plan_point(theta - eps, 0.0)
        tx, ty = x1 - x0, y1 - y0
        ln = math.hypot(tx, ty) + 1e-9
        nx, ny = ty / ln, -tx / ln
        x -= nx * inset
        y -= ny * inset
    return x, y


def upper_roof_z(theta: float) -> float:
    """Upper sweeping ribbon roofline: soaring right-front corner (~24.8m), tall rear (~20.5m),
    graceful waist dip (~11.0m), lower left wing (~14.5m).
    """
    z = 15.2
    z += 9.8 * smooth_bump(theta, -0.18 * math.pi, 0.56 * math.pi)
    z += 4.8 * smooth_bump(theta, 0.38 * math.pi, 0.50 * math.pi)
    z -= 4.4 * smooth_bump(theta, -0.70 * math.pi, 0.30 * math.pi)
    z -= 1.0 * smooth_bump(theta, 0.96 * math.pi, 0.42 * math.pi)
    return max(10.2, z)


def upper_overhang(theta: float) -> float:
    """Generous outward cantilever of the upper roof ribbon, strongest at the front-right brow."""
    ov = 4.2
    ov += 4.4 * smooth_bump(theta, -0.18 * math.pi, 0.48 * math.pi)
    ov += 2.2 * smooth_bump(theta, 0.35 * math.pi, 0.45 * math.pi)
    ov += 1.8 * smooth_bump(theta, 0.98 * math.pi, 0.42 * math.pi)
    return ov


def upper_fascia_thick(theta: float) -> float:
    return 2.20 + 0.65 * smooth_bump(theta, -0.18 * math.pi, 0.52 * math.pi)


def lower_ribbon_profile(theta: float) -> tuple[float, float, float, float]:
    """Returns (z_bottom_edge, overhang_out, fascia_thick, foot_ground_blend).
    Front entrance (-0.54*pi): arches up to z_top=14.0m (soffit ~11.8m), cantilevers 16m outward!
    """
    plinth = 0.6
    arch = smooth_bump(theta, -0.54 * math.pi, 0.27 * math.pi)
    td_left = smooth_bump(theta, -0.80 * math.pi, 0.17 * math.pi)
    td_right = smooth_bump(theta, -0.24 * math.pi, 0.22 * math.pi)
    td_rear = smooth_bump(theta, 0.24 * math.pi, 0.18 * math.pi)
    wave_r = smooth_bump(theta, 0.00 * math.pi, 0.18 * math.pi)

    z_top = 7.6 + 6.4 * arch + 3.8 * wave_r - 1.4 * td_left - 0.8 * td_right - 1.0 * td_rear
    fascia = 1.85 + 0.50 * arch + 0.25 * wave_r

    td = max(td_left, td_right, 0.82 * td_rear)
    z_bot_free = z_top - fascia
    z_bot = z_bot_free * (1.0 - td) + plinth * td

    ov = 3.4 + 13.6 * arch + 4.0 * td_right + 2.8 * td_left + 1.8 * wave_r + 1.5 * td_rear
    return z_bot, ov, fascia, td


def ribbon_edge_point(theta: float, overhang: float) -> tuple[float, float]:
    return plan_point(theta, inset=-overhang)


# ---------------------------------------------------------------------------
# Mesh Bag builder
# ---------------------------------------------------------------------------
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


def add_lower_sculptural_ribbon(bag: Bag, n_seg: int, bevel: float = 0.06):
    """Builds the iconic sculptural lower canopy ribbon where:
    - Outer top rim is a continuous flowing white aluminum fascia band (1.75-2.2 m tall)
    - Below the fascia, a thick sculpted architectural concrete shell sweeps down to form the
      ground-touching abutment legs flanking the front arch, and vaults smoothly inward to the glass wall!
    """
    thetas = [2.0 * math.pi * i / n_seg for i in range(n_seg)]
    prof = [lower_ribbon_profile(t) for t in thetas]
    outer_xy = [ribbon_edge_point(t, p[1]) for t, p in zip(thetas, prof)]
    inner_xy = [plan_point(t, inset=1.6) for t in thetas]

    arc = [0.0]
    for i in range(n_seg):
        p0, p1 = outer_xy[i], outer_xy[(i + 1) % n_seg]
        arc.append(arc[-1] + math.hypot(p1[0] - p0[0], p1[1] - p0[1]))

    rings = []
    for i, (t, (z_bot, ov, fascia, td)) in enumerate(zip(thetas, prof)):
        ox, oy = outer_xy[i]
        ix, iy = inner_xy[i]
        # Top of aluminum fascia
        z_top = max(z_bot + fascia, (7.6 + 6.4 * smooth_bump(t, -0.54 * math.pi, 0.27 * math.pi)
                                     + 3.8 * smooth_bump(t, 0.0, 0.18 * math.pi)
                                     - 1.4 * smooth_bump(t, -0.80 * math.pi, 0.17 * math.pi)
                                     - 0.8 * smooth_bump(t, -0.24 * math.pi, 0.22 * math.pi)
                                     - 1.0 * smooth_bump(t, 0.24 * math.pi, 0.18 * math.pi)))
        z_fas_bot = z_top - fascia
        # Concrete underside drops from z_fas_bot down to z_bot at the abutment legs (sculptural sweeping wall!)
        dx, dy = ix - ox, iy - oy
        ln = math.hypot(dx, dy) + 1e-6
        ux, uy = dx / ln, dy / ln

        # Sculptural sweep under the fascia: tapers slightly inward as it sweeps to the ground
        leg_in = 1.4 * td
        lx, ly = ox + ux * leg_in, oy + uy * leg_in

        # Mid soffit vault point (arches upward cleanly under the wide front canopy)
        mx = lx + (ix - lx) * 0.48
        my = ly + (iy - ly) * 0.48
        arch_lift = (1.0 - td) * min(1.35, ln * 0.09)
        mz_b = z_bot + arch_lift
        mz_t = z_top + min(0.45, ln * 0.03)
        b = bevel if bevel > 0 else 0.0

        rings.append({
            "ib": (ix, iy, max(0.6, z_bot + arch_lift * 0.7)),
            "mb": (mx, my, max(0.6, mz_b)),
            "lb": (lx, ly, z_bot),
            "ob0": (ox + ux * b, oy + uy * b, z_fas_bot),
            "ob1": (ox, oy, z_fas_bot + b),
            "ot1": (ox, oy, z_top - b),
            "ot0": (ox + ux * b, oy + uy * b, z_top),
            "mt": (ox + dx * 0.50, oy + dy * 0.50, mz_t),
            "it": (ix, iy, z_top + 0.15),
            "span": ln,
        })

    for i in range(n_seg):
        r0, r1 = rings[i], rings[(i + 1) % n_seg]
        s0, s1 = arc[i], arc[i + 1]
        u0, u1 = s0 / 2.4, s1 / 2.4
        cu0, cu1 = s0 / 4.0, s1 / 4.0
        sp = 0.5 * (r0["span"] + r1["span"]) / 4.0

        # White brushed aluminum outer fascia
        bag.add([r0["ob1"], r1["ob1"], r1["ot1"], r0["ot1"]], "Aluminum",
                [(u0, 0.08), (u1, 0.08), (u1, 0.92), (u0, 0.92)])
        if bevel > 0:
            bag.add([r0["ob0"], r1["ob0"], r1["ob1"], r0["ob1"]], "Aluminum",
                    [(u0, 0.0), (u1, 0.0), (u1, 0.08), (u0, 0.08)])
            bag.add([r0["ot1"], r1["ot1"], r1["ot0"], r0["ot0"]], "Aluminum",
                    [(u0, 0.92), (u1, 0.92), (u1, 1.0), (u0, 1.0)])

        # Sculpted concrete sweep from bottom of fascia down to leg base (forms the dramatic slanted concrete piers!)
        bag.add([r0["lb"], r1["lb"], r1["ob0"], r0["ob0"]], "Concrete",
                [(cu0, 0.0), (cu1, 0.0), (cu1, 1.0), (cu0, 1.0)])
        # Vaulted concrete soffit underneath canopy
        bag.add([r0["mb"], r1["mb"], r1["lb"], r0["lb"]], "Concrete",
                [(cu0, 0.0), (cu1, 0.0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["ib"], r1["ib"], r1["mb"], r0["mb"]], "Concrete",
                [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])

        # Upper deck of lower ribbon
        bag.add([r0["ot0"], r1["ot0"], r1["mt"], r0["mt"]], "Concrete",
                [(cu0, 0.0), (cu1, 0.0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["mt"], r1["mt"], r1["it"], r0["it"]], "Concrete",
                [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])
        # Close inner back edge
        bag.add([r0["it"], r1["it"], r1["ib"], r0["ib"]], "Concrete",
                [(cu0, 0.0), (cu1, 0.0), (cu1, 0.6), (cu0, 0.6)])


def add_upper_roof_shell(bag: Bag, n_seg: int, bevel: float = 0.06):
    """Builds the bold upper sweeping roof ribbon shell with thick aluminum fascia,
    concrete soffit, and contoured double-lobe roof deck."""
    thetas = [2.0 * math.pi * i / n_seg for i in range(n_seg)]
    outer_xy = [ribbon_edge_point(t, upper_overhang(t)) for t in thetas]
    inner_xy = [plan_point(t, inset=1.2) for t in thetas]

    arc = [0.0]
    for i in range(n_seg):
        p0, p1 = outer_xy[i], outer_xy[(i + 1) % n_seg]
        arc.append(arc[-1] + math.hypot(p1[0] - p0[0], p1[1] - p0[1]))

    rings = []
    for i, t in enumerate(thetas):
        ox, oy = outer_xy[i]
        ix, iy = inner_xy[i]
        zb = upper_roof_z(t)
        th = upper_fascia_thick(t)
        zt = zb + th
        dx, dy = ix - ox, iy - oy
        ln = math.hypot(dx, dy) + 1e-6
        ux, uy = dx / ln, dy / ln
        mx, my = ox + dx * 0.5, oy + dy * 0.5
        b = bevel if bevel > 0 else 0.0
        rings.append({
            "ib": (ix, iy, zb + 0.35),
            "mb": (mx, my, zb + 0.25),
            "ob0": (ox + ux * b, oy + uy * b, zb),
            "ob1": (ox, oy, zb + b),
            "ot1": (ox, oy, zt - b),
            "ot0": (ox + ux * b, oy + uy * b, zt),
            "mt": (mx, my, zt + 0.45),
            "it": (ix, iy, zt + 0.75),
            "span": ln,
        })

    for i in range(n_seg):
        r0, r1 = rings[i], rings[(i + 1) % n_seg]
        s0, s1 = arc[i], arc[i + 1]
        u0, u1 = s0 / 2.4, s1 / 2.4
        cu0, cu1 = s0 / 4.0, s1 / 4.0
        sp = 0.5 * (r0["span"] + r1["span"]) / 4.0

        bag.add([r0["ob1"], r1["ob1"], r1["ot1"], r0["ot1"]], "Aluminum",
                [(u0, 0.08), (u1, 0.08), (u1, 0.92), (u0, 0.92)])
        if bevel > 0:
            bag.add([r0["ob0"], r1["ob0"], r1["ob1"], r0["ob1"]], "Aluminum",
                    [(u0, 0.0), (u1, 0.0), (u1, 0.08), (u0, 0.08)])
            bag.add([r0["ot1"], r1["ot1"], r1["ot0"], r0["ot0"]], "Aluminum",
                    [(u0, 0.92), (u1, 0.92), (u1, 1.0), (u0, 1.0)])

        bag.add([r0["ib"], r1["ib"], r1["mb"], r0["mb"]], "Concrete",
                [(cu0, 0.0), (cu1, 0.0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["mb"], r1["mb"], r1["ob0"], r0["ob0"]], "Concrete",
                [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])

        bag.add([r0["ot0"], r1["ot0"], r1["mt"], r0["mt"]], "Roof",
                [(cu0, 0.0), (cu1, 0.0), (cu1, sp * 0.5), (cu0, sp * 0.5)])
        bag.add([r0["mt"], r1["mt"], r1["it"], r0["it"]], "Roof",
                [(cu0, sp * 0.5), (cu1, sp * 0.5), (cu1, sp), (cu0, sp)])

    # Smooth sculpted roof deck closing the top (gentle crown without central pit)
    ring_prev = [r["it"] for r in rings]
    for frac in (0.72, 0.42, 0.16, 0.0):
        ring_cur = []
        for i, t in enumerate(thetas):
            px, py, pz = rings[i]["it"]
            sx = max(-20.0, min(18.0, px * 0.50))
            sy = 0.0
            # Smooth monotonic crown from left wing (17.2m) up to right main hall (25.6m)
            u_s = max(0.0, min(1.0, (sx + 20.0) / 38.0))
            crown_z = 17.2 + 8.4 * (u_s * u_s * (3.0 - 2.0 * u_s))
            nx = sx + (px - sx) * frac
            ny = sy + (py - sy) * frac
            # Smooth convex blend (prevents any concave pinch/dent in aerial view)
            nz = crown_z * (1.0 - frac) + pz * frac + 0.55 * math.sin(math.pi * frac)
            ring_cur.append((nx, ny, nz))
        for i in range(n_seg):
            j = (i + 1) % n_seg
            p0, p1, p2, p3 = ring_prev[i], ring_prev[j], ring_cur[j], ring_cur[i]
            uv = [(p[0] / 6.0, p[1] / 6.0) for p in (p0, p1, p2, p3)]
            bag.add([p0, p1, p2, p3], "Roof", uv)
        ring_prev = ring_cur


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


def add_panelized_curtain_wall(bag: Bag, n_panels: int, level: int):
    plinth = 0.6
    thetas = [2.0 * math.pi * i / n_panels for i in range(n_panels)]
    # Recessed 1.2 m inside baseline, and recessed deeply (-4.5 m extra) inside the front entrance arch!
    pts = [
        plan_point(t, inset=1.2 + 4.5 * smooth_bump(t, -0.54 * math.pi, 0.25 * math.pi))
        for t in thetas
    ]
    floor_levels = [plinth, 5.0, 9.6, 14.4, 19.4, 26.5]

    for i in range(n_panels):
        j = (i + 1) % n_panels
        t0, t1 = thetas[i], thetas[j]
        tm = 0.5 * (t0 + t1)
        p0, p1 = pts[i], pts[j]
        dx, dy = p1[0] - p0[0], p1[1] - p0[1]
        seg_len = math.hypot(dx, dy) + 1e-6
        ux, uy = dx / seg_len, dy / seg_len

        z_top0 = upper_roof_z(t0) + 0.55
        z_top1 = upper_roof_z(t1) + 0.55
        z_top_max = max(z_top0, z_top1)

        panel_norm = (i % 19) / 19.0
        side_norm = 0.25 if math.sin(tm) < 0 else 0.75

        for fl_idx in range(len(floor_levels) - 1):
            zb = floor_levels[fl_idx]
            zt = floor_levels[fl_idx + 1]
            if zb >= z_top_max - 0.2:
                break
            zt0 = min(zt, z_top0)
            zt1 = min(zt, z_top1)
            if min(zt0, zt1) <= zb + 0.25:
                continue

            mw = 0.08 if level < 2 else 0.04
            mh = 0.08 if level < 2 else 0.04
            g0 = (p0[0] + ux * mw, p0[1] + uy * mw)
            g1 = (p1[0] - ux * mw, p1[1] - uy * mw)
            col_seed = [(panel_norm, (fl_idx + 1) / 5.0, side_norm)] * 4

            bag.add(
                [(g0[0], g0[1], zb + mh), (g1[0], g1[1], zb + mh),
                 (g1[0], g1[1], zt1 - mh), (g0[0], g0[1], zt0 - mh)],
                "Glass",
                [(0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)],
                col_seed,
            )

            if level == 0:
                add_box_prism(bag, p0, p1, zb - 0.08, zb + 0.08, 0.18, 0.16, "Mullion")
            elif level == 1 and fl_idx in (0, 1, 2):
                add_box_prism(bag, p0, p1, zb - 0.07, zb + 0.07, 0.14, 0.08, "Mullion")

        if level == 0:
            m0 = (p0[0] - ux * 0.08, p0[1] - uy * 0.08)
            m1 = (p0[0] + ux * 0.08, p0[1] + uy * 0.08)
            add_box_prism(bag, m0, m1, plinth, z_top0, 0.26, 0.18, "Mullion")
        elif level == 1 and (i % 2 == 0):
            m0 = (p0[0] - ux * 0.07, p0[1] - uy * 0.07)
            m1 = (p0[0] + ux * 0.07, p0[1] + uy * 0.07)
            add_box_prism(bag, m0, m1, plinth, z_top0, 0.18, 0.10, "Mullion")


def add_plinth_and_steps(bag: Bag, level: int):
    x0, x1, y0, y1 = -52.0, 52.0, -40.0, 34.0
    z0, z1 = 0.0, 0.6
    bag.add([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], "Plaza",
            [(x0 / 2.4, y0 / 2.4), (x1 / 2.4, y0 / 2.4), (x1 / 2.4, y1 / 2.4), (x0 / 2.4, y1 / 2.4)])
    for a, b in (((x0, y0), (x1, y0)), ((x1, y0), (x1, y1)), ((x1, y1), (x0, y1)), ((x0, y1), (x0, y0))):
        ln = math.hypot(b[0] - a[0], b[1] - a[1]) / 2.4
        bag.add([(a[0], a[1], z0), (b[0], b[1], z0), (b[0], b[1], z1), (a[0], a[1], z1)], "Plaza",
                [(0.0, 0.0), (ln, 0.0), (ln, 0.25), (0.0, 0.25)])
    if level == 0:
        for s in range(3):
            sy0 = y0 - (s + 1) * 0.45
            sy1 = y0 - s * 0.45
            sz = z1 - (s + 1) * 0.18
            bag.add([(-34.0, sy0, sz), (18.0, sy0, sz), (18.0, sy1, sz), (-34.0, sy1, sz)], "Plaza",
                    [(0, 0), (20, 0), (20, 0.2), (0, 0.2)])
            bag.add([(-34.0, sy0, 0.0), (18.0, sy0, 0.0), (18.0, sy0, sz), (-34.0, sy0, sz)], "Plaza",
                    [(0, 0), (20, 0), (20, 0.15), (0, 0.15)])


def build_lod(level: int) -> Bag:
    bag = Bag()
    n_ribbon = (144, 72, 36)[level]
    n_glass = (80, 48, 28)[level]
    bevel = (0.06, 0.03, 0.0)[level]

    add_plinth_and_steps(bag, level)
    add_panelized_curtain_wall(bag, n_glass, level)
    add_lower_sculptural_ribbon(bag, n_ribbon, bevel=bevel)
    add_upper_roof_shell(bag, n_ribbon, bevel=bevel)
    return bag


def _save_rgba_png(arr_u8: np.ndarray, path: Path, is_data: bool = False):
    h, w, _ = arr_u8.shape
    img = bpy.data.images.new(path.stem, width=w, height=h, alpha=True)
    if is_data:
        img.colorspace_settings.name = "Non-Color"
    flipped = np.flipud(arr_u8).astype(np.float32) / 255.0
    img.pixels.foreach_set(flipped.ravel())
    img.filepath_raw = str(path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def write_aluminum_textures(dest: Path):
    w, h = 1024, 512
    rng = np.random.default_rng(42)
    arr = np.full((h, w, 4), 255, dtype=np.float32)
    arr[:, :, 0] = 228.0
    arr[:, :, 1] = 231.0
    arr[:, :, 2] = 235.0
    for p in range(4):
        x0, x1 = p * 256, (p + 1) * 256
        arr[:, x0:x1, :3] += rng.uniform(-5.0, 5.0)
    arr[:, :, :3] = np.clip(arr[:, :, :3] + rng.normal(0.0, 1.5, (h, w, 1)), 0, 255)
    for x in (0, 256, 512, 768):
        arr[:, x:min(w, x + 5), 0] = 95.0
        arr[:, x:min(w, x + 5), 1] = 100.0
        arr[:, x:min(w, x + 5), 2] = 108.0
    arr[:6, :, :3] = (160.0, 165.0, 172.0)
    arr[-6:, :, :3] = (150.0, 156.0, 162.0)
    _save_rgba_png(arr.astype(np.uint8), dest / "d1_ribbon_Aluminum_BaseColor.png", is_data=False)

    mask = np.zeros((h, w, 4), dtype=np.uint8)
    mask[:, :, 0] = 122
    mask[:, :, 1] = 248
    mask[:, :, 2] = 180
    mask[:, :, 3] = 178
    for x in (0, 256, 512, 768):
        mask[:, x:min(w, x + 5), 1] = 80
        mask[:, x:min(w, x + 5), 3] = 60
    _save_rgba_png(mask, dest / "d1_ribbon_Aluminum_MaskMap.png", is_data=True)

    # Smooth architectural pale-grey concrete texture (subtle formwork panels, neutral warm-white)
    cw, ch = 1024, 1024
    c_arr = np.full((ch, cw, 4), 255, dtype=np.float32)
    c_arr[:, :, 0] = 212.0
    c_arr[:, :, 1] = 210.0
    c_arr[:, :, 2] = 204.0
    # Soft architectural concrete mottle (low-freq + fine grain)
    gy, gx = np.mgrid[0:ch, 0:cw]
    mottle = (np.sin(gx * 2 * math.pi / 256.0) * np.cos(gy * 2 * math.pi / 256.0) * 4.5
              + np.sin((gx + gy) * 2 * math.pi / 512.0) * 3.5)
    c_arr[:, :, :3] += mottle[:, :, None] + rng.normal(0.0, 2.2, (ch, cw, 1))
    # Subtle formwork joint lines (2x4 grid)
    for y in (0, 256, 512, 768):
        c_arr[y:min(ch, y + 3), :, :3] -= 16.0
    for x in (0, 512):
        c_arr[:, x:min(cw, x + 3), :3] -= 14.0
    c_arr[:, :, :3] = np.clip(c_arr[:, :, :3], 0, 255)
    _save_rgba_png(c_arr.astype(np.uint8), dest / "d1_ribbon_Concrete_BaseColor.png", is_data=False)

    cmask = np.zeros((ch, cw, 4), dtype=np.uint8)
    cmask[:, :, 0] = 0    # dielectric concrete
    cmask[:, :, 1] = 242  # AO
    cmask[:, :, 2] = 128  # height
    cmask[:, :, 3] = 68   # matte-satin smoothness (~0.27)
    for y in (0, 256, 512, 768):
        cmask[y:min(ch, y + 3), :, 1] = 175
    _save_rgba_png(cmask, dest / "d1_ribbon_Concrete_MaskMap.png", is_data=True)


def make_materials(dest: Path) -> dict[str, bpy.types.Material]:
    mats = {}
    specs = {
        "Concrete": ((0.76, 0.75, 0.72, 1.0), 0.0, 0.78),
        "Roof": ((0.78, 0.77, 0.74, 1.0), 0.0, 0.80),
        "Aluminum": ((0.88, 0.90, 0.92, 1.0), 0.48, 0.28),
        "Mullion": ((0.06, 0.07, 0.08, 1.0), 0.75, 0.30),
        "Glass": ((0.04, 0.08, 0.11, 1.0), 0.15, 0.05),
        "Plaza": ((0.64, 0.63, 0.60, 1.0), 0.0, 0.85),
    }
    alu_tex = dest / "d1_ribbon_Aluminum_BaseColor.png"
    for name, (col, met, rough) in specs.items():
        m = bpy.data.materials.new(name)
        bsdf = m.node_tree.nodes["Principled BSDF"] if m.use_nodes else None
        if bsdf is None:
            m.use_nodes = True
            bsdf = m.node_tree.nodes["Principled BSDF"]
        bsdf.inputs["Base Color"].default_value = col
        bsdf.inputs["Metallic"].default_value = met
        bsdf.inputs["Roughness"].default_value = rough
        if name == "Aluminum" and alu_tex.exists():
            img = bpy.data.images.load(str(alu_tex))
            tex_node = m.node_tree.nodes.new("ShaderNodeTexImage")
            tex_node.image = img
            m.node_tree.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
        mats[name] = m
    return mats


def create_mesh_object(name: str, bag: Bag, mats: dict[str, bpy.types.Material], smooth_mats=("Concrete", "Roof", "Aluminum")):
    import bmesh
    mat_names = sorted({m for _, _, m, _ in bag.quads})
    mat_idx = {m: i for i, m in enumerate(mat_names)}
    smooth_mat_ids = {mat_idx[m] for m in smooth_mats if m in mat_idx}

    verts, faces, uvs, cols, f_mats, f_smooth = [], [], [], [], [], []
    for pts, uv, mat, col in bag.quads:
        base_v = len(verts)
        verts.extend(pts)
        faces.append([base_v, base_v + 1, base_v + 2, base_v + 3])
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

    # Weld vertices on curved shell materials (preserving per-corner UV & vertex color)
    # and split sharp creases (>40 deg) or material boundaries so curved surfaces shade silky-smooth in Unity
    # while architectural fascia edges remain razor-sharp.
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    smooth_verts = list({v for f in bm.faces if f.material_index in smooth_mat_ids for v in f.verts})
    bmesh.ops.remove_doubles(bm, verts=smooth_verts, dist=0.002)
    bm.normal_update()

    sharp_edges = []
    crease_rad = math.radians(40.0)
    for e in bm.edges:
        if len(e.link_faces) == 2:
            f0, f1 = e.link_faces[0], e.link_faces[1]
            if f0.material_index != f1.material_index:
                sharp_edges.append(e)
            elif f0.material_index in smooth_mat_ids and f0.normal.angle(f1.normal, 0.0) > crease_rad:
                sharp_edges.append(e)
    if sharp_edges:
        bmesh.ops.split_edges(bm, edges=sharp_edges)
    bm.normal_update()
    bm.to_mesh(me)
    bm.free()
    me.update()

    obj = bpy.data.objects.new(name, me)
    scene.collection.objects.link(obj)
    return obj, len(me.polygons) * 2, len(mat_names)


def render_previews():
    bpy.ops.mesh.primitive_plane_add(size=400.0, location=(0, 0, 0))
    ground = bpy.context.active_object
    gm = bpy.data.materials.new("PreviewPlaza")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.50, 0.49, 0.46, 1.0)
    gm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.88
    ground.data.materials.append(gm)

    world = bpy.data.worlds.new("Overcast")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.76, 0.80, 0.86, 1.0)
    bg.inputs["Strength"].default_value = 0.85

    sun_data = bpy.data.lights.new("Sun", type="SUN")
    sun_data.energy = 2.8
    sun_data.angle = math.radians(14.0)
    sun_obj = bpy.data.objects.new("Sun", sun_data)
    sun_obj.rotation_euler = (math.radians(46), math.radians(15), math.radians(-35))
    scene.collection.objects.link(sun_obj)

    cam_data = bpy.data.cameras.new("Cam")
    cam_data.clip_end = 1000.0
    cam_obj = bpy.data.objects.new("Cam", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 960
    scene.render.resolution_y = 720
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX"

    views = {
        "hero": ((-34.0, -78.0, 7.0), (2.0, -2.0, 9.5), 28.0),
        "aerial": ((-48.0, -74.0, 44.0), (0.0, 0.0, 6.0), 30.0),
        "rear": ((46.0, 72.0, 7.0), (-2.0, 0.0, 9.5), 28.0),
        "left": ((-80.0, -34.0, 7.0), (-4.0, 0.0, 9.0), 28.0),
        "close": ((-16.0, -48.0, 4.2), (6.0, -18.0, 8.5), 35.0),
    }
    for name, (pos, tgt, lens) in views.items():
        cam_data.lens = lens
        cam_obj.location = Vector(pos)
        direction = Vector(tgt) - Vector(pos)
        cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = str(prev_dir / f"{name}.png")
        bpy.ops.render.render(write_still=True)

    bpy.data.objects.remove(ground, do_unlink=True)
    bpy.data.objects.remove(sun_obj, do_unlink=True)
    bpy.data.objects.remove(cam_obj, do_unlink=True)


write_aluminum_textures(model_dir)
mats = make_materials(model_dir)
stats = {"id": "d1_ribbon", "lods": {}}
lod_objs = []

for lv in (0, 1, 2):
    bag = build_lod(lv)
    obj, tris, n_mats = create_mesh_object(f"d1_ribbon_LOD{lv}", bag, mats)
    lod_objs.append(obj)
    stats["lods"][f"LOD{lv}"] = {"tris": tris, "materials": n_mats}

(model_dir / "stats.json").write_text(json.dumps(stats, indent=2), encoding="utf-8")
print("STATS:", json.dumps(stats))

if "preview" in opt:
    for lv, obj in enumerate(lod_objs):
        obj.hide_render = (lv != 0)
        obj.hide_viewport = (lv != 0)
    render_previews()
    for obj in lod_objs:
        obj.hide_render = False
        obj.hide_viewport = False

if "fbx" in opt:
    bpy.ops.object.select_all(action="DESELECT")
    for obj in lod_objs:
        obj.select_set(True)
    fbx_path = model_dir / "d1_ribbon.fbx"
    bpy.ops.export_scene.fbx(
        filepath=str(fbx_path),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        mesh_smooth_type="FACE",
        bake_space_transform=True,
    )
    print("EXPORTED:", fbx_path)
