"""Parked vehicles for the stage 9 town (P2): sedan, van, SUV and a single-cab ute with an alloy tray.

The body is a loft of 16-point cross-sections taken every ~0.1 m along the length (+X is the front). Each car is
described by piecewise-linear tables over x: the silhouette top, the beltline, the bottom (with the wheel arches cut
out of it), the half width at the belt and at the roof. Window quads are chosen by their ring segment and x range.
Sizes follow common Australian fleet vehicles of the reference photos (large sedan, commercial van, 4WD wagon,
cab-chassis ute); no maker's shape, badge or name is copied.
"""
import math

from mathutils import Vector

from street_prop_geom import Part, rounded_rect
from street_prop_types import rot_x, rot_z

V = Vector


def interp(table, x):
    if x <= table[0][0]:
        return table[0][1]
    for (x0, y0), (x1, y1) in zip(table, table[1:]):
        if x <= x1:
            t = (x - x0) / (x1 - x0) if x1 > x0 else 0.0
            return y0 + (y1 - y0) * t
    return table[-1][1]


def in_ranges(x, ranges):
    return any(a <= x <= b for a, b in ranges)


SPECS = {
    "sedan": dict(
        paint="carpaint_red", L=4.9, R=0.32, wheels=(1.45, -1.34), track=0.78, tyre_w=0.22,
        top=[(-2.45, 0.74), (-2.4, 0.96), (-2.2, 1.02), (-1.55, 1.05), (-1.42, 1.12), (-0.8, 1.4), (-0.5, 1.44),
             (0.3, 1.45), (0.55, 1.42), (1.15, 0.99), (1.25, 0.96), (2.2, 0.86), (2.4, 0.76), (2.45, 0.62)],
        belt=[(-2.45, 0.68), (-2.38, 0.9), (-1.5, 0.95), (0.0, 0.93), (1.2, 0.92), (2.3, 0.8), (2.45, 0.6)],
        bottom=[(-2.45, 0.42), (-2.3, 0.22), (-2.0, 0.17), (2.0, 0.17), (2.35, 0.24), (2.45, 0.4)],
        hw=[(-2.45, 0.76), (-2.3, 0.89), (-1.8, 0.92), (1.8, 0.92), (2.3, 0.86), (2.45, 0.7)],
        hwt=[(-2.45, 0.6), (0.0, 0.67), (2.45, 0.6)],
        windscreen=(0.57, 1.14), rear_window=(-1.48, -0.82), side=[(-0.74, 0.02), (0.14, 1.04)],
        bumper="paint", plate="plate_au_white", x_end=(-2.45, 2.45)),
    "van": dict(
        paint="carpaint_white", L=5.15, R=0.33, wheels=(1.75, -1.45), track=0.82, tyre_w=0.22,
        top=[(-2.575, 1.82), (-2.52, 1.93), (1.25, 1.93), (1.45, 1.86), (2.05, 1.12), (2.45, 1.02), (2.575, 0.88)],
        belt=[(-2.575, 0.98), (-2.5, 1.05), (1.9, 1.05), (2.45, 0.96), (2.575, 0.82)],
        bottom=[(-2.575, 0.45), (-2.45, 0.25), (2.4, 0.25), (2.575, 0.42)],
        hw=[(-2.575, 0.9), (-2.45, 0.96), (2.3, 0.96), (2.575, 0.82)],
        hwt=[(-2.575, 0.84), (0.0, 0.88), (1.4, 0.87), (2.575, 0.7)],
        windscreen=(1.46, 2.04), rear_window=None, side=[(0.82, 1.4)],
        bumper="black", plate="plate_au_yellow", x_end=(-2.575, 2.575)),
    "suv": dict(
        paint="carpaint_silver", L=4.8, R=0.38, wheels=(1.4, -1.39), track=0.8, tyre_w=0.26,
        top=[(-2.4, 1.18), (-2.36, 1.74), (-2.2, 1.84), (0.55, 1.86), (0.75, 1.83), (1.3, 1.22), (2.25, 1.12),
             (2.4, 0.95)],
        belt=[(-2.4, 1.1), (-2.3, 1.17), (1.2, 1.16), (2.3, 1.08), (2.4, 0.9)],
        bottom=[(-2.4, 0.6), (-2.3, 0.33), (2.25, 0.33), (2.4, 0.55)],
        hw=[(-2.4, 0.86), (-2.3, 0.93), (2.25, 0.93), (2.4, 0.84)],
        hwt=[(-2.4, 0.74), (0.0, 0.79), (2.4, 0.72)],
        windscreen=(0.76, 1.29), rear_window=None, side=[(-2.12, -1.26), (-1.14, -0.06), (0.06, 0.72)],
        bumper="black", plate="plate_au_white", x_end=(-2.4, 2.4)),
    "ute": dict(
        paint="carpaint_white", L=2.45, R=0.37, wheels=(1.75, -1.33), track=0.78, tyre_w=0.24,
        top=[(0.15, 1.76), (0.3, 1.8), (0.95, 1.8), (1.45, 1.2), (2.4, 1.08), (2.6, 0.88)],
        belt=[(0.15, 1.1), (1.4, 1.1), (2.45, 1.02), (2.6, 0.85)],
        bottom=[(0.15, 0.4), (2.4, 0.4), (2.6, 0.52)],
        hw=[(0.15, 0.88), (2.4, 0.88), (2.6, 0.78)],
        hwt=[(0.15, 0.75), (2.6, 0.7)],
        windscreen=(0.96, 1.44), rear_window=None, side=[(0.26, 0.9)],
        bumper="chrome", plate="plate_au_yellow", x_end=(0.15, 2.6)),
}


def _stations(sp):
    x0, x1 = sp["x_end"]
    xs = set()
    n = int((x1 - x0) / 0.18)
    for k in range(n + 1):
        xs.add(round(x0 + (x1 - x0) * k / n, 4))
    marks = [sp["windscreen"][0], sp["windscreen"][1]] + [v for r in sp["side"] for v in r]
    if sp["rear_window"]:
        marks += list(sp["rear_window"])
    for xw in sp["wheels"]:
        for k in range(-5, 6):
            xs.add(round(xw + k * 0.085, 4))
    for m in marks:
        xs.add(round(m, 4))
    return sorted(x for x in xs if x0 <= x <= x1)


def _bottom(sp, x):
    zb = interp(sp["bottom"], x)
    R = sp["R"] + 0.06
    for xw in sp["wheels"]:
        dx = x - xw
        if abs(dx) < R:
            zb = max(zb, sp["R"] + math.sqrt(R * R - dx * dx))
    return zb


def car_body(p, sp):
    rings, kinds = [], []
    xs = _stations(sp)
    for x in xs:
        zb = _bottom(sp, x)
        zbelt = interp(sp["belt"], x)
        ztop = interp(sp["top"], x)
        hw = interp(sp["hw"], x)
        hwt = interp(sp["hwt"], x)
        zb = min(zb, zbelt - 0.08)
        green = ztop > zbelt + 0.12
        if green:
            up = [(hw * 0.955, zbelt + 0.025), (hwt, ztop - 0.07), (hwt * 0.86, ztop - 0.012)]
        else:
            up = [(hw * 0.96, zbelt + 0.012), (hw * 0.9, max(ztop - 0.012, zbelt + 0.02)),
                  (hw * 0.6, max(ztop, zbelt + 0.03))]
        side = [(hw * 0.9, zb), (hw * 0.985, zb + min(0.1, (zbelt - zb) * 0.3)), (hw, zb + (zbelt - zb) * 0.6),
                (hw, zbelt)] + up
        top_c = max(ztop + (0.012 if green else 0.01), side[-1][1])
        ring = [V((x, 0.0, zb))] + [V((x, -y, z)) for y, z in side] + [V((x, 0.0, top_c))] + \
               [V((x, y, z)) for y, z in reversed(side)]
        rings.append(ring)
    paint = sp["paint"]
    ws, rw, sides = sp["windscreen"], sp["rear_window"], sp["side"]

    def key(i, j):
        xm = (xs[i] + xs[i + 1]) / 2
        if j in (6, 7, 8, 9) and ws[0] <= xm <= ws[1]:
            return "glass"
        if rw and j in (6, 7, 8, 9) and rw[0] <= xm <= rw[1]:
            return "glass"
        if j in (5, 10) and in_ranges(xm, sides):
            return "glass"
        if j in (0, 15):
            return "plastic_black"
        return paint
    p.loft(rings, paint, keys=key)
    return xs


def wheel(p, sp, x, side):
    R, w = sp["R"], sp["tyre_w"]
    y = side * sp["track"]
    c = V((x, y, R))
    rot = rot_x(90 if side < 0 else -90)  # local +z points away from the car
    rim_r = R * 0.62
    tyre = [(rim_r, -w / 2), (R - 0.03, -w / 2 - 0.006), (R - 0.004, -w / 2 + 0.03), (R + 0.004, 0.0),
            (R - 0.004, w / 2 - 0.03), (R - 0.03, w / 2 + 0.006), (rim_r, w / 2)]
    p.lathe(tyre, 16, "tyre", origin=c, rot=rot)
    rim = [(0.0, w / 2 - 0.05), (rim_r * 0.3, w / 2 - 0.045), (rim_r * 0.88, w / 2 - 0.02), (rim_r, w / 2 - 0.005),
           (rim_r, w / 2 - 0.035), (0.0, w / 2 - 0.08)]
    p.lathe(rim, 12, "alloy", origin=c, rot=rot)
    for k in range(5):
        a = math.radians(90 + 72 * k)
        r_mid = rim_r * 0.55
        loc_dir = V((math.cos(a), math.sin(a), 0))
        q = c + rot @ (loc_dir * r_mid + V((0, 0, w / 2 - 0.035)))
        p.box(q, (0.04, 0.03, rim_r * 0.78), "alloy", rot=rot @ rot_z(math.degrees(a) + 90) @ rot_x(90))
    p.lathe([(0, 0), (0.035, 0), (0.035, 0.012), (0, 0.016)], 6, "chrome", origin=c + rot @ V((0, 0, w / 2 - 0.035)), rot=rot)


def lights_and_trim(p, sp, front_x, rear_x, belt_f, belt_r, hw_f, hw_r, bumper_key):
    paint = sp["paint"]
    bk = {"paint": paint, "black": "plastic_black", "chrome": "chrome"}[bumper_key]
    zbf = interp(sp["bottom"], front_x - 0.05) + 0.02
    zbr = interp(sp["bottom"], rear_x + 0.05) + 0.02
    # bumpers
    p.box(V((front_x - 0.02, 0, zbf + 0.12)), (0.16, hw_f * 2 * 0.98, 0.24), bk)
    p.box(V((rear_x + 0.02, 0, zbr + 0.12)), (0.16, hw_r * 2 * 0.98, 0.24), bk)
    # grille and headlights
    zh = belt_f - 0.1
    p.box(V((front_x + 0.005, 0, zh - 0.02)), (0.04, hw_f * 0.9, 0.16), "plastic_black")
    for s in (-1, 1):
        p.box(V((front_x - 0.01, s * hw_f * 0.68, zh)), (0.06, hw_f * 0.42, 0.13), "lens_clear")
        p.box(V((front_x - 0.02, s * hw_f * 0.9, zh - 0.06)), (0.05, 0.1, 0.05), "lens_amber")
        p.box(V((rear_x - 0.01, s * hw_r * 0.78, belt_r - 0.12)), (0.05, hw_r * 0.32, 0.18), "lens_red")
    # plates
    for x, sgn, z in ((front_x + 0.075, 1, zbf + 0.12), (rear_x - 0.075, -1, zbr + 0.32 if bumper_key != "chrome" else zbr + 0.2)):
        keys = {"+x" if sgn > 0 else "-x": ("img:" + sp["plate"], "fwd" if sgn > 0 else "rev")}
        p.box(V((x, 0, z)), (0.012, 0.372, 0.134), "aluminium", keys=keys)


def door_lines(p, sp, xs_list, z0, z1, hw):
    for x in xs_list:
        for s in (-1, 1):
            p.box(V((x, s * (hw + 0.001), (z0 + z1) / 2)), (0.006, 0.006, z1 - z0), "plastic_black")


def mirrors(p, sp, x, z, hw):
    for s in (-1, 1):
        p.box(V((x, s * (hw + 0.08), z)), (0.1, 0.14, 0.1), sp["paint"])
        p.box(V((x - 0.051, s * (hw + 0.08), z)), (0.005, 0.12, 0.08), "glass")
        p.box(V((x + 0.02, s * (hw + 0.02), z - 0.02)), (0.06, 0.05, 0.03), "plastic_black")


def handles(p, sp, xs_list, z, hw):
    for x in xs_list:
        for s in (-1, 1):
            p.box(V((x, s * (hw + 0.008), z)), (0.16, 0.02, 0.035), "chrome" if sp["bumper"] == "chrome" else "plastic_black")


def well_blockers(p, sp):
    for xw in sp["wheels"]:
        p.box(V((xw, 0, sp["R"] + 0.15)), (sp["R"] * 2.0, 2 * (sp["track"] - sp["tyre_w"] / 2 - 0.02), 0.5), "plastic_black")


def car(form):
    sp = SPECS[form]
    p = Part()
    car_body(p, sp)
    for x in sp["wheels"]:
        for s in (-1, 1):
            wheel(p, sp, x, s)
    if form != "ute":
        well_blockers(p, sp)
    x_front, x_rear = sp["x_end"][1], sp["x_end"][0]
    hw_f, hw_r = interp(sp["hw"], x_front - 0.1), interp(sp["hw"], x_rear + 0.1)
    belt_f, belt_r = interp(sp["belt"], x_front - 0.15), interp(sp["belt"], x_rear + 0.15)
    zb_mid = interp(sp["bottom"], 0.0 if form != "ute" else 1.2)
    hw = interp(sp["hw"], 0.0 if form != "ute" else 1.0)
    if form == "ute":
        lights_and_trim(p, sp, x_front, -2.6, belt_f, 0.95, hw_f, 0.9, "chrome")
        ute_tray(p, sp)
    else:
        lights_and_trim(p, sp, x_front, x_rear, belt_f, belt_r, hw_f, hw_r, sp["bumper"])
    beltz = interp(sp["belt"], 0.0 if form != "ute" else 1.0)
    if form == "sedan":
        door_lines(p, sp, [1.08, 0.1, -0.86], zb_mid + 0.05, beltz, hw)
        handles(p, sp, [0.42, -0.6], beltz - 0.08, hw)
        mirrors(p, sp, 1.08, beltz + 0.08, hw)
        p.tube([V((-1.9, 0.3, 1.03)), V((-1.95, 0.3, 1.28))], 0.004, 4, "plastic_black")  # antenna
    elif form == "van":
        door_lines(p, sp, [1.42, 0.78, -0.62, -2.5], zb_mid + 0.05, 1.85, hw)
        p.box(V((-0.6, -(hw + 0.015), 1.62)), (2.4, 0.02, 0.03), "plastic_black")  # sliding door rail
        handles(p, sp, [1.0, 0.65], beltz - 0.1, hw)
        mirrors(p, sp, 1.45, beltz + 0.12, hw)
        p.box(V((-2.58, 0, 1.45)), (0.012, 1.5, 0.5), "glass")  # rear door windows
        p.box(V((-2.585, 0, 1.2)), (0.012, 0.01, 1.4), "plastic_black")  # barn door split
    elif form == "suv":
        door_lines(p, sp, [1.12, 0.0, -1.2, -2.25], zb_mid + 0.05, beltz, hw)
        handles(p, sp, [0.55, -0.6], beltz - 0.08, hw)
        mirrors(p, sp, 1.12, beltz + 0.1, hw)
        p.box(V((-2.405, 0, 1.48)), (0.012, 1.3, 0.42), "glass")  # tailgate window
        for s in (-1, 1):  # roof rails
            p.tube([V((-1.9, s * 0.62, 1.86)), V((0.4, s * 0.62, 1.88))], 0.018, 6, "plastic_black")
        c = V((-2.52, 0, 0.98))  # spare wheel on the tailgate
        rot = rot_z(-90) @ rot_x(90)
        tyre = [(0.24, -0.12), (0.36, -0.125), (0.39, -0.08), (0.395, 0.0), (0.39, 0.08), (0.36, 0.125), (0.24, 0.12)]
        p.lathe(tyre, 20, "tyre", origin=c, rot=rot)
        p.lathe([(0.0, 0.1), (0.25, 0.1), (0.25, 0.06), (0.0, 0.07)], 16, "plastic_black", origin=c, rot=rot)
    else:
        door_lines(p, sp, [1.42, 0.25], interp(sp["bottom"], 1.0) + 0.05, 1.1, hw)
        handles(p, sp, [0.4], 0.98, hw)
        mirrors(p, sp, 1.42, 1.18, hw)
        p.box(V((0.145, 0, 1.45)), (0.012, 1.2, 0.36), "glass")  # cab rear window
    return p


def ute_tray(p, sp):
    deck_z, x0, x1, half = 0.98, 0.06, -2.6, 0.94
    p.box(V(((x0 + x1) / 2, 0, deck_z)), (x0 - x1, half * 2, 0.05), "aluminium")
    for s in (-1, 1):  # drop sides
        p.box(V(((x0 + x1) / 2, s * (half - 0.02), deck_z + 0.17)), (x0 - x1, 0.04, 0.3), "aluminium")
        p.box(V((x1 + 0.4, s * 0.45, deck_z - 0.16)), (0.03, 0.12, 0.25), "aluminium")  # tray support
        p.box(V((-1.33, s * 0.8, 0.86)), (0.9, 0.3, 0.02), "aluminium")  # guard over the rear wheel
        p.box(V((-1.78, s * 0.8, 0.55)), (0.01, 0.28, 0.32), "rubber")  # mud flap
    p.box(V((x1 + 0.02, 0, deck_z + 0.17)), (0.04, half * 2, 0.3), "aluminium")  # tailgate
    p.box(V((x0 - 0.02, 0, deck_z + 0.42)), (0.04, half * 2, 0.8), "aluminium")  # headboard
    for y in (-0.6, -0.2, 0.2, 0.6):
        p.box(V((x0 - 0.045, y, deck_z + 0.82)), (0.03, 0.03, 0.12), "aluminium")
    p.tube([V((x0 - 0.04, -0.9, deck_z + 0.88)), V((x0 - 0.04, 0.9, deck_z + 0.88))], 0.022, 8, "aluminium")
    for s in (-1, 1):  # chassis rails
        p.box(V((-1.2, s * 0.42, 0.72)), (2.8, 0.07, 0.2), "plastic_black")
    for s in (-1, 1):
        p.box(V((x1 - 0.02, s * 0.75, deck_z - 0.1)), (0.04, 0.2, 0.1), "lens_red")


CAR_TYPES = {
    "car_sedan": dict(build=lambda f: car("sedan"), forms=["red"], tex=2048, bevel=0.0, title="車（セダン）"),
    "car_van": dict(build=lambda f: car("van"), forms=["white"], tex=2048, bevel=0.0, title="車（バン）"),
    "car_suv": dict(build=lambda f: car("suv"), forms=["silver"], tex=2048, bevel=0.0, title="車（SUV）"),
    "car_ute": dict(build=lambda f: car("ute"), forms=["white_tray"], tex=2048, bevel=0.0, title="車（ユート）"),
}
