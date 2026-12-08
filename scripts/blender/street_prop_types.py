"""Shapes of the stage 9 street props (P2), one builder per type. Measurements come from the P0 reference
photos (Goulburn NSW Auburn Street, Bozeman MT Main Street, Galena IL Main Street) and common Australian /
North American street hardware sizes; CC0 models are not used.

Each builder returns a list of (form name, Part). Extra non-baked objects (the overhead wire span) are returned by
`extras`. Origins: the base centre on the ground; the street-facing side is -Y unless noted; arms reach +X.
"""
import math

from mathutils import Matrix, Vector

from street_prop_geom import Part, arc, placement, rounded_rect

V = Vector


def rot_z(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Z")


def rot_y(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Y")


def rot_x(deg):
    return Matrix.Rotation(math.radians(deg), 3, "X")


def bolts(p, centre, radius, n, r_bolt, h, key, z0=0.0, phase=45.0):
    for k in range(n):
        a = math.radians(phase + 360.0 * k / n)
        c = V((centre.x + radius * math.cos(a), centre.y + radius * math.sin(a), z0))
        p.lathe([(0, 0), (r_bolt, 0), (r_bolt, h * 0.6), (r_bolt * 0.75, h), (0, h)], 6, key, origin=c)


# ================================================================ swan-neck lamp (Goulburn)


def _swan_head(p, end, key_body, key_glass, scale=1.0):
    s = scale
    p.tube([end + V((0, 0, 0.02)), end + V((0, 0, -0.1 * s))], 0.035 * s, 8, key_body, caps=(False, True))
    o = end + V((0, 0, -0.1 * s - 0.3 * s))
    shade = [(0.0, 0.32), (0.07, 0.315), (0.17, 0.25), (0.235, 0.12), (0.26, 0.02), (0.262, 0.0), (0.24, 0.0),
             (0.215, 0.1), (0.15, 0.22), (0.06, 0.28), (0.0, 0.285)]
    p.lathe([(r * s, z * s) for r, z in shade], 20, key_body, origin=o)
    bowl = [(0.0, 0.0), (0.238, 0.0), (0.22, -0.06), (0.16, -0.115), (0.07, -0.14), (0.0, -0.145)]
    p.lathe([(r * s, z * s) for r, z in bowl], 16, key_glass, origin=o + V((0, 0, 0.004)))


def swan_neck(form):
    p = Part()
    body, glass = "paint_rustbrown", "lamp_glass"
    H = {"flood": 8.2, "twin": 8.2, "pedestrian": 4.6}[form]
    R = 0.9 if form != "pedestrian" else 0.55
    base = [(0.0, 0.0), (0.2, 0.0), (0.2, 0.06), (0.16, 0.11), (0.13, 0.5), (0.14, 0.56), (0.108, 0.62), (0.0, 0.62)]
    if form == "pedestrian":
        base = [(r * 0.8, z * 0.8) for r, z in base]
    p.lathe(base, 16, body)
    bolts(p, V(), 0.165 if form != "pedestrian" else 0.13, 4, 0.016, 0.05, "galvanized", z0=0.06 if form != "pedestrian" else 0.048)
    z0 = base[-2][1] - 0.02
    r0, r1 = (0.1, 0.058) if form != "pedestrian" else (0.075, 0.05)
    pole = [V((0, 0, z0)), V((0, 0, H))]
    p.tube(pole, [r0, r1], 12, body, caps=(False, False))
    # hand-hole door and an asset tag
    p.box(V((0, -r0 + 0.004, 1.05 if form != "pedestrian" else 0.85)), (0.09, 0.02, 0.26), body)
    p.box(V((0, -r0 * 0.93, 2.3)), (0.06, 0.006, 0.09), "aluminium")
    sides = [1] if form != "twin" else [1, -1]
    for sgn in sides:
        neck = [V((0, 0, H - 0.4))] + [V((sgn * (R - R * math.cos(math.radians(a))), 0, H + R * math.sin(math.radians(a))))
                                       for a in range(0, 91, 10)]
        tail = R * 0.75
        for k in range(1, 6):
            t = k / 5
            neck.append(V((sgn * (R + tail * t), 0, H + R - 0.18 * R * t * t)))
        rr = r1 * 0.9
        p.tube(neck, [rr] * len(neck), 10, body, caps=(False, True))
        _swan_head(p, neck[-1] + V((sgn * 0.02, 0, -0.04)), body, glass, 1.0 if form != "pedestrian" else 0.8)
    if form == "flood":
        zf = 6.4
        p.box(V((0.11, 0, zf)), (0.12, 0.08, 0.08), body)
        p.tube([V((0.17, 0, zf)), V((0.34, 0, zf - 0.03))], 0.022, 8, body)
        M = Matrix.Translation(V((0.42, 0, zf - 0.08))) @ rot_y(-25).to_4x4()
        hous = [(-0.11, -0.16), (0.11, -0.16), (0.12, 0.16), (-0.12, 0.16)]
        p.prism(hous, 0.11, "paint_grey", M @ rot_x(90).to_4x4() @ Matrix.Translation(V((0, 0, -0.055))))
        p.box(M @ V((0.065, 0, 0)), (0.012, 0.2, 0.28), "glass", rot=M.to_3x3())
    return p


# ================================================================ timber power pole + span


HV_Y = (-1.05, -0.35, 1.05)


def _crossarm(p, z, with_pins=True):
    p.box(V((0, 0, z)), (0.1, 2.4, 0.1), "timber_pole")
    for sgn in (-1, 1):  # flat steel braces from the arm to the pole
        a, b = V((0, sgn * 0.75, z - 0.05)), V((0.12 * 0, sgn * 0.12, z - 0.62))
        mid = (a + b) / 2
        d = b - a
        ang = math.degrees(math.atan2(d.z, d.y))
        p.box(mid + V((0.06, 0, 0)), (0.008, d.length, 0.045), "galvanized", rot=rot_x(ang))
    p.box(V((0.075, 0, z)), (0.02, 0.18, 0.2), "galvanized")  # through-bolt plate
    if with_pins:
        for y in HV_Y:
            c = V((0, y, z + 0.05))
            p.tube([c, c + V((0, 0, 0.1))], 0.012, 6, "galvanized", caps=(False, False))
            ins = [(0.0, 0.0), (0.035, 0.0), (0.06, 0.03), (0.04, 0.05), (0.065, 0.075), (0.045, 0.095),
                   (0.055, 0.12), (0.03, 0.15), (0.0, 0.15)]
            p.lathe(ins, 10, "porcelain", origin=c + V((0, 0, 0.06)))


def _transformer(p, z):
    c = V((-0.62, 0, z))
    p.box(V((-0.2, 0, z + 0.55)), (0.32, 0.5, 0.06), "galvanized")  # hanger bracket
    p.box(V((-0.2, 0, z - 0.3)), (0.32, 0.4, 0.06), "galvanized")
    tank = [(0.0, -0.45), (0.3, -0.45), (0.33, -0.42), (0.33, 0.42), (0.3, 0.46), (0.31, 0.5), (0.0, 0.53)]
    p.lathe(tank, 16, "paint_grey", origin=c)
    for k in range(6):  # cooling fins
        a = math.radians(205 + k * 22)
        q = c + V((0.36 * math.cos(a), 0.36 * math.sin(a), -0.05))
        p.box(q, (0.07, 0.008, 0.62), "paint_grey", rot=rot_z(math.degrees(a)))
    for y in (-0.15, 0.0, 0.15):  # HV bushings
        q = c + V((0.05, y, 0.53))
        p.lathe([(0, 0), (0.035, 0), (0.05, 0.04), (0.03, 0.07), (0.045, 0.1), (0.025, 0.14), (0, 0.15)], 8,
                "porcelain", origin=q)
    for y in (-0.12, 0.12):  # LV bushings on the side
        q = c + V((-0.3, y, 0.25))
        p.tube([q, q + V((-0.08, 0, 0))], 0.022, 8, "porcelain")
    p.box(c + V((0, -0.33, 0.0)), (0.12, 0.01, 0.08), "aluminium")  # rating plate


def power_pole(form):
    p = Part()
    top = 11.0
    p.tube([V((0, 0, -0.1)), V((0, 0, top))], [0.165, 0.125], 14, "timber_pole", caps=(True, False))
    p.lathe([(0, 0), (0.135, 0), (0.12, 0.03), (0.06, 0.06), (0, 0.065)], 14, "galvanized", origin=V((0, 0, top - 0.005)))
    p.box(V((0, -0.15, 2.6)), (0.12, 0.01, 0.16), "aluminium")  # pole number plate
    for k, zb in enumerate((3.6, 4.1, 4.6, 5.1, 5.6, 6.1)):  # step bolts
        a = math.radians(90 + 180 * (k % 2))
        b = V((0.15 * math.cos(a), 0.15 * math.sin(a), zb))
        p.tube([b, b + V((0.17 * math.cos(a), 0.17 * math.sin(a), 0.0))], 0.011, 6, "galvanized")
    _crossarm(p, 10.45)
    # low-voltage ABC bundle clamp
    p.box(V((0.14, 0, 8.8)), (0.12, 0.08, 0.14), "galvanized")
    p.tube([V((0.2, 0, 8.86)), V((0.3, 0, 8.86))], 0.018, 8, "plastic_black")
    # earth wire down the pole
    p.tube([V((0.0, 0.14, 0.1)), V((0.0, 0.14, 10.2))], 0.006, 5, "galvanized", caps=(False, False))
    if form == "transformer":
        _crossarm(p, 9.95, with_pins=False)
        for y in (-0.8, 0.0, 0.8):  # drop-out fuses on the lower arm
            q = V((0, y, 10.0))
            p.tube([q, q + V((0.0, 0.0, -0.38))], 0.022, 8, "porcelain")
            p.tube([q + V((0, 0, -0.38)), V((-0.6, y * 0.18, 8.35))], 0.006, 5, "galvanized")
        _transformer(p, 7.8)
        p.tube([V((0.0, -0.17, 0.0)), V((0.0, -0.17, 3.0))], 0.045, 10, "plastic_black")  # riser conduit
        p.box(V((0.0, -0.17, 3.05)), (0.1, 0.1, 0.12), "plastic_black")
    return p


def wire_span(length=38.0):
    """Overhead conductors between two poles `length` apart along +X; flat material 'wire' (not baked)."""
    p = Part()
    pts = [(V((0, y, 10.65)), 0.75, 0.011, 5) for y in HV_Y] + [(V((0.3, 0, 8.86)), 1.0, 0.026, 6)]
    for a, sag, r, sides in pts:
        path = []
        n = 18
        for k in range(n + 1):
            t = k / n
            x = a.x + (length - 2 * a.x * 0) * t
            z = a.z - sag * 4 * t * (1 - t)
            path.append(V((x, a.y, z)))
        p.tube(path, r, sides, "wire", caps=(False, False), seg=1000.0)
    return p


# ================================================================ cobra-head street light (Bozeman)


def _cobra(p, at, yaw=0.0):
    """Cobra-head luminaire whose mounting end is at `at`, pointing +X (rotated by yaw)."""
    R = rot_z(yaw)
    rings = []
    stations = [(0.0, 0.06, 0.05, 0.05), (0.08, 0.1, 0.08, 0.06), (0.25, 0.17, 0.11, 0.07), (0.45, 0.18, 0.1, 0.075),
                (0.62, 0.14, 0.07, 0.07), (0.72, 0.07, 0.04, 0.05), (0.75, 0.02, 0.02, 0.03)]
    for x, hw, top, bot in stations:
        ring = []
        for k in range(14):
            a = 2 * math.pi * k / 14
            c, s = math.cos(a), math.sin(a)
            y = hw * math.copysign(abs(c) ** 0.6, c)
            zz = (top if s > 0 else bot) * math.copysign(abs(s) ** 0.8, s)
            ring.append(at + R @ V((x, y, zz)))
        rings.append(ring)
    p.loft(rings, "paint_grey")
    lens = rounded_rect(0.42, 0.26, 0.09, 3)
    M = Matrix.Translation(at + R @ V((0.42, 0, -0.072))) @ R.to_4x4()
    p.prism(lens, 0.02, "lens_clear", M @ Matrix.Translation(V((0, 0, -0.02))))
    p.lathe([(0, 0), (0.035, 0), (0.035, 0.03), (0.03, 0.05), (0, 0.055)], 10, "plastic_black",
            origin=at + R @ V((0.5, 0, 0.09)))  # photocell


def cobra_head(form):
    p = Part()
    if form == "davit":
        p.box(V((0, 0, 0.015)), (0.36, 0.36, 0.03), "galvanized")
        for sx in (-1, 1):
            for sy in (-1, 1):
                c = V((sx * 0.14, sy * 0.14, 0.03))
                p.lathe([(0, 0), (0.022, 0), (0.022, 0.03), (0.0, 0.03)], 6, "galvanized", origin=c)
                p.tube([c, c + V((0, 0, 0.08))], 0.01, 6, "galvanized")
        H = 9.0
        p.tube([V((0, 0, 0.03)), V((0, 0, H))], [0.11, 0.068], 14, "galvanized", caps=(False, False))
        p.box(V((0, -0.1, 0.7)), (0.09, 0.02, 0.24), "galvanized")
        arm = [V((0, 0, H - 0.5))] + [V((0.9 - 0.9 * math.cos(math.radians(a)), 0, H + 0.6 * math.sin(math.radians(a))))
                                      for a in range(0, 91, 10)] + [V((1.5, 0, H + 0.62)), V((2.2, 0, H + 0.66))]
        p.tube(arm, 0.05, 10, "galvanized", caps=(False, True))
        _cobra(p, V((2.2, 0, H + 0.66)))
    else:  # bracket arm for a timber pole: origin at the pole face, arm along +X
        p.box(V((0.01, 0, 0)), (0.02, 0.16, 0.42), "galvanized")
        p.tube([V((0.02, 0, -0.15)), V((0.9, 0, 0.05)), V((1.6, 0, 0.2))], 0.03, 8, "galvanized", caps=(False, True))
        p.tube([V((0.02, 0, 0.15)), V((0.6, 0, 0.12))], 0.02, 8, "galvanized")
        _cobra(p, V((1.6, 0, 0.2)), yaw=0.0)
    return p


# ================================================================ regulatory signs


def _plate(p, centre, w, h, face, back="aluminium", r=0.03, t=0.004, yaw=0.0):
    """Sign plate facing -Y (rotated by yaw) with the image on the front."""
    M = Matrix.Translation(centre) @ rot_z(yaw).to_4x4() @ rot_x(90).to_4x4()
    # local z = -Y after rot_x(90): z=0 cap faces +Y (back), z=depth cap faces -Y (front)
    p.prism(rounded_rect(w, h, r), t, back, M @ Matrix.Translation(V((0, 0, -t / 2))),
            cap_keys=(back, "img:" + face), img_caps=(None, "fwd"))


def _clamp(p, c, r_post):
    p.box(c + V((0, 0.012, 0)), (r_post * 2.6, 0.03, 0.05), "galvanized")


def reg_sign(form):
    p = Part()
    if form in ("au_2p", "au_stack"):
        H = 3.0
        p.tube([V((0, 0, -0.05)), V((0, 0, H))], 0.031, 10, "galvanized", caps=(False, False))
        p.lathe([(0, 0), (0.034, 0), (0.034, 0.03), (0.0, 0.045)], 10, "plastic_black", origin=V((0, 0, H)))
        if form == "au_2p":
            _plate(p, V((0, -0.035, 2.55)), 0.45, 0.6, "au_2p_ticket")
            for z in (2.35, 2.75):
                _clamp(p, V((0, -0.02, z)), 0.031)
        else:
            _plate(p, V((0, -0.035, 2.62)), 0.45, 0.6, "au_no_stopping")
            _plate(p, V((0, -0.035, 1.95)), 0.45, 0.6, "au_alcohol_free")
            for z in (2.42, 2.82, 1.75, 2.15):
                _clamp(p, V((0, -0.02, z)), 0.031)
    else:  # US square perforated post with a breakaway sleeve
        H = 2.9
        p.box(V((0, 0, H / 2)), (0.05, 0.05, H), "galvanized")
        p.box(V((0, 0, 0.2)), (0.064, 0.064, 0.4), "galvanized")
        _plate(p, V((0, -0.03, 2.4)), 0.6, 0.75, "us_speed_35", r=0.035)
        for z in (2.15, 2.65):
            p.box(V((0, -0.022, z)), (0.012, 0.012, 0.025), "galvanized")
    return p


# ================================================================ street name signs


def _blade(p, centre, w, h, face, yaw):
    M = Matrix.Translation(centre) @ rot_z(yaw).to_4x4() @ rot_x(90).to_4x4()
    p.prism(rounded_rect(w, h, 0.02), 0.012, "aluminium", M @ Matrix.Translation(V((0, 0, -0.006))),
            cap_keys=("img:" + face, "img:" + face), img_caps=("rev", "fwd"))


def street_name(form):
    p = Part()
    if form == "au":
        H = 3.0
        p.tube([V((0, 0, -0.05)), V((0, 0, H))], 0.038, 12, "galvanized", caps=(False, False))
        p.lathe([(0, 0), (0.05, 0), (0.05, 0.06), (0.03, 0.12), (0.045, 0.16), (0.0, 0.24)], 12, "paint_black",
                origin=V((0, 0, H)))
        p.box(V((0, 0, H - 0.2)), (0.1, 0.1, 0.38), "paint_black")
        _blade(p, V((0.0, 0.0, H - 0.1)), 0.9, 0.18, "au_blade_wattle", 0.0)
        _blade(p, V((0.0, 0.0, H - 0.31)), 0.9, 0.18, "au_blade_railway", 90.0)
    else:
        H = 3.1
        p.box(V((0, 0, H / 2)), (0.05, 0.05, H), "galvanized")
        p.box(V((0, 0, H - 0.25)), (0.08, 0.08, 0.5), "galvanized")
        _blade(p, V((0.0, 0.0, H - 0.1)), 0.9, 0.2, "us_blade_main", 0.0)
        _blade(p, V((0.0, 0.0, H - 0.35)), 0.9, 0.2, "us_blade_3rd", 90.0)
    return p


# ================================================================ wheel stops


def wheel_stop(form):
    p = Part()
    if form == "rubber":
        L, prof = 1.65, [(-0.075, 0.0), (0.075, 0.0), (0.07, 0.06), (0.04, 0.1), (-0.04, 0.1), (-0.07, 0.06)]
        key = "rubber_stripes"
    elif form == "concrete_yellow":
        L, prof = 1.8, [(-0.1, 0.0), (0.1, 0.0), (0.095, 0.08), (0.06, 0.115), (-0.06, 0.115), (-0.095, 0.08)]
        key = "concrete_yellow"
    else:
        L, prof = 1.8, [(-0.1, 0.0), (0.1, 0.0), (0.095, 0.08), (0.06, 0.115), (-0.06, 0.115), (-0.095, 0.08)]
        key = "concrete"
    M = placement(V((-L / 2, 0, 0)), (0, 1, 0), (0, 0, 1))  # outline in the YZ plane, extruded along +X
    p.prism(prof, L, key, M)
    top = prof[3][1]
    for x in ((-0.55, 0.0, 0.55) if form == "rubber" else (-0.6, 0.6)):
        c = V((x, 0, top - 0.004))
        if form == "rubber":
            p.lathe([(0, 0), (0.028, 0), (0.028, 0.006), (0.0, 0.008)], 10, "galvanized", origin=c)
        else:
            p.lathe([(0, -0.02), (0.022, -0.02), (0.022, 0.004), (0, 0.004)], 10, "rust", origin=c)
    return p


# ================================================================ bins


def litter_bin(form):
    p = Part()
    if form == "council":
        p.box(V((0, 0, 0.04)), (0.62, 0.62, 0.08), "concrete")
        prof, n = [], 28
        body = []
        for k in range(n):  # fluted drum
            a = 2 * math.pi * k / n
            r = 0.29 if k % 2 == 0 else 0.275
            body.append((r * math.cos(a), r * math.sin(a)))
        p.prism(body, 0.86, "paint_green", Matrix.Translation(V((0, 0, 0.08))))
        p.lathe([(0.0, 0.0), (0.305, 0.0), (0.305, 0.04), (0.0, 0.04)], 28, "paint_green", origin=V((0, 0, 0.92)))
        hood = [(0.0, 0.0), (0.3, 0.0), (0.3, 0.04), (0.26, 0.14), (0.15, 0.22), (0.0, 0.24)]
        p.lathe(hood, 24, "paint_green", origin=V((0, 0, 0.96)))
        p.box(V((0, -0.255, 1.04)), (0.3, 0.08, 0.12), "plastic_black")  # throw opening shadow plate
        M = Matrix.Translation(V((0, -0.293, 0.62))) @ rot_x(90).to_4x4()
        p.prism(rounded_rect(0.3, 0.15, 0.015), 0.004, "aluminium", M, cap_keys=("aluminium", "img:label_litter"),
                img_caps=(None, "fwd"))
        return p
    lid = "hdpe_red" if form == "wheelie_red" else "hdpe_yellow"
    rings = []
    for z, w, d in ((0.06, 0.48, 0.56), (0.2, 0.5, 0.6), (0.9, 0.57, 0.7), (0.98, 0.58, 0.72)):
        rr = rounded_rect(w, d, 0.06, 2)
        rings.append([V((x, y, z)) for x, y in rr])
    p.loft(rings, "hdpe_green")
    p.box(V((0, 0.0, 1.0)), (0.6, 0.74, 0.04), "hdpe_green")  # rim
    p.box(V((0, -0.015, 1.04)), (0.62, 0.77, 0.04), lid)  # lid
    p.box(V((0, -0.385, 1.0)), (0.5, 0.03, 0.07), lid)  # lid front lip
    p.tube([V((-0.22, 0.4, 0.96)), V((0.22, 0.4, 0.96))], 0.016, 8, "hdpe_green")  # handle bar
    for sx in (-1, 1):
        p.box(V((sx * 0.22, 0.38, 0.98)), (0.03, 0.06, 0.08), "hdpe_green")
        w = [(0, -0.025), (0.08, -0.025), (0.1, -0.015), (0.1, 0.015), (0.08, 0.025), (0, 0.025)]
        p.lathe(w, 14, "tyre", origin=V((sx * 0.28, 0.27, 0.1)), rot=rot_y(90))
    p.tube([V((-0.3, 0.27, 0.1)), V((0.3, 0.27, 0.1))], 0.012, 6, "galvanized")
    M = Matrix.Translation(V((0, -0.33, 0.7))) @ rot_x(84).to_4x4()
    p.prism(rounded_rect(0.3, 0.15, 0.01), 0.002, "hdpe_green", M, cap_keys=("hdpe_green", "img:label_general_waste"),
            img_caps=(None, "fwd"))
    return p


# ================================================================ benches


def bench(form):
    p = Part()
    L = 1.8
    frame = "paint_black"
    for sx in (-1, 1):
        x = sx * (L / 2 - 0.12)
        if form == "backed":
            side = [(-0.28, 0.0), (-0.22, 0.0), (-0.2, 0.4), (0.2, 0.4), (0.24, 0.0), (0.3, 0.0), (0.26, 0.44),
                    (0.3, 0.46), (0.3, 0.64), (0.26, 0.66), (0.24, 0.47), (-0.16, 0.47), (-0.18, 0.5), (-0.26, 0.9),
                    (-0.32, 0.88), (-0.24, 0.47)]
        else:
            side = [(-0.22, 0.0), (-0.16, 0.0), (-0.14, 0.38), (0.14, 0.38), (0.16, 0.0), (0.22, 0.0), (0.2, 0.44),
                    (-0.2, 0.44)]
        M = placement(V((x - 0.02, 0, 0)), (0, 1, 0), (0, 0, 1))
        p.prism(side, 0.04, frame, M)
        p.box(V((x, 0, 0.012)), (0.1, 0.62 if form == "backed" else 0.48, 0.024), frame)  # foot plate
    slats = []
    if form == "backed":
        slats = [(-0.18 + 0.075 * k, 0.48, 0.0) for k in range(5)]
        for k in range(3):
            y = -0.205 - 0.025 * k
            slats.append((y, 0.58 + 0.105 * k, 18.0))
    else:
        slats = [(-0.15 + 0.075 * k, 0.465, 0.0) for k in range(5)]
    for y, z, tilt in slats:
        p.box(V((0, y, z)), (L, 0.068, 0.035), "timber_bench", rot=rot_x(tilt))
    return p


# ================================================================ banner poles


def _banner(p, x0, z_top, h, w, face, back_face):
    """Vertical fabric banner hanging from an arm at z_top, from x0 outward along +X (or -X if w < 0)."""
    sgn = 1 if w > 0 else -1
    w = abs(w)
    rows, cols = 10, 6
    # each layer sits on the side it faces: the street-side (-Y) layer reads left to right from -Y
    for side, key, img_mode in ((-0.0015, "fabric:" + face, "fwd"), (0.0015, "fabric:" + back_face, "rev")):
        P, UV, IM = [], [], []
        for i in range(rows + 1):
            z = z_top - h * i / rows
            row, uvr, imr = [], [], []
            for j in range(cols + 1):
                t = j / cols
                x = x0 + sgn * w * t
                y = 0.035 * math.sin(math.pi * t * 1.0) * (0.6 + 0.4 * i / rows) + side
                row.append(V((x, y, z)))
                uvr.append((w * t, h * (1 - i / rows)))
                u = t if (sgn > 0) == (img_mode == "fwd") else 1 - t
                imr.append((u, 1 - i / rows))
            P.append(row)
            UV.append(uvr)
            IM.append(imr)
        out = V((0, -1 if side < 0 else 1, 0))
        p.grid(P, UV, key, lambda i, j, c, o=out: o, img=IM)


def banner_pole(form):
    p = Part()
    H = 6.0
    p.lathe([(0, 0), (0.13, 0), (0.13, 0.05), (0.09, 0.12), (0.075, 0.4), (0, 0.4)], 14, "galvanized")
    p.tube([V((0, 0, 0.38)), V((0, 0, H))], [0.068, 0.055], 12, "galvanized", caps=(False, True))
    dirs = [1] if form == "single" else [1, -1]
    faces = {1: ("banner_festival", "banner_festival"), -1: ("banner_shoplocal", "banner_shoplocal")}
    for sgn in dirs:
        for z in (5.55, 3.75):
            p.tube([V((sgn * 0.05, 0, z)), V((sgn * 0.72, 0, z))], 0.016, 8, "fibreglass", caps=(False, True))
            p.box(V((sgn * 0.06, 0, z)), (0.04, 0.09, 0.09), "galvanized")
        f, b = faces[sgn]
        _banner(p, sgn * 0.08, 5.53, 1.76, sgn * 0.6, f, b)
    return p


# ================================================================ shop signs


def shop_sign(form):
    p = Part()
    if form.startswith("fascia_"):
        W, Hh, D, zc = 4.0, 0.6, 0.06, 3.2
        y0, y1, z0, z1 = -0.02, -0.02 - D, zc - Hh / 2, zc + Hh / 2
        pieces = 4  # the 4 m face is cut into 1 m UV islands so it packs tightly; the image stays continuous
        for k in range(pieces):
            xa, xb = -W / 2 + W * k / pieces, -W / 2 + W * (k + 1) / pieces
            p.face([V((xa, y1, z0)), V((xb, y1, z0)), V((xb, y1, z1)), V((xa, y1, z1))],
                   [(0, 0), (xb - xa, 0), (xb - xa, Hh), (0, Hh)], "img:" + form, V((0, -1, 0)),
                   [(k / pieces, 0), ((k + 1) / pieces, 0), ((k + 1) / pieces, 1), (k / pieces, 1)])
            p.face([V((xa, y0, z0)), V((xb, y0, z0)), V((xb, y0, z1)), V((xa, y0, z1))],
                   [(0, 0), (xb - xa, 0), (xb - xa, Hh), (0, Hh)], "paint_black", V((0, 1, 0)))
            for z, n in ((z0, -1), (z1, 1)):
                p.face([V((xa, y0, z)), V((xb, y0, z)), V((xb, y1, z)), V((xa, y1, z))],
                       [(0, 0), (xb - xa, 0), (xb - xa, D), (0, D)], "aluminium", V((0, 0, n)))
        for x, n in ((-W / 2, -1), (W / 2, 1)):
            p.face([V((x, y0, z0)), V((x, y1, z0)), V((x, y1, z1)), V((x, y0, z1))],
                   [(0, 0), (D, 0), (D, Hh), (0, Hh)], "aluminium", V((n, 0, 0)))
        for x in (-1.6, 0.0, 1.6):  # standoff brackets
            p.box(V((x, -0.01, 3.2)), (0.05, 0.02, 0.5), "galvanized")
    elif form.startswith("hang_"):
        W, Hh, D = 1.2, 0.4, 0.03
        M = Matrix.Translation(V((0, D / 2, 2.55))) @ rot_x(90).to_4x4()
        p.prism(rounded_rect(W, Hh, 0.03), D, "paint_black", M, cap_keys=("img:" + form, "img:" + form),
                img_caps=("rev", "fwd"))
        for x in (-0.45, 0.45):
            p.tube([V((x, 0, 2.75)), V((x, 0, 3.15))], 0.008, 6, "galvanized")
            p.lathe([(0, 0), (0.03, 0), (0.03, 0.012), (0, 0.012)], 8, "galvanized", origin=V((x, 0, 3.15)))
    else:  # projecting blade sign on a wall bracket, wall at y = 0, sign projects -Y
        W, Hh, D = 0.6, 1.2, 0.09
        M = Matrix.Translation(V((D / 2, -0.55, 3.4))) @ rot_y(-90).to_4x4() @ rot_z(-90).to_4x4()
        p.prism(rounded_rect(W, Hh, 0.04), D, "aluminium", M, cap_keys=("img:" + form, "img:" + form),
                img_caps=("rev", "fwd"))
        for z in (3.95, 2.85):
            p.tube([V((0, 0, z)), V((0, -0.3, z))], 0.022, 8, "paint_black", caps=(False, False))
            p.box(V((0, -0.01, z)), (0.14, 0.02, 0.14), "paint_black")
    return p


# ================================================================ registry

TYPES = {
    "swan_neck_lamp": dict(build=swan_neck, forms=["flood", "twin", "pedestrian"], tex=2048, bevel=0.006,
                           title="白鳥首の街灯"),
    "timber_power_pole": dict(build=power_pole, forms=["single", "transformer"], tex=2048, bevel=0.008, seg=1,
                              title="木の電柱と架空線"),
    "cobra_head_light": dict(build=cobra_head, forms=["davit", "pole_bracket"], tex=2048, bevel=0.006,
                             title="コブラヘッド街灯"),
    "regulatory_sign": dict(build=reg_sign, forms=["au_2p", "au_stack", "us_speed"], tex=1024, bevel=0.003,
                            title="規制標識"),
    "street_name_sign": dict(build=street_name, forms=["au", "us"], tex=1024, bevel=0.003, title="通り名標識"),
    "wheel_stop": dict(build=wheel_stop, forms=["rubber", "concrete_yellow", "concrete"], tex=1024, bevel=0.008,
                       title="車止め"),
    "litter_bin": dict(build=litter_bin, forms=["council", "wheelie_red", "wheelie_yellow"], tex=2048, bevel=0.005,
                       title="ゴミ箱"),
    "bench": dict(build=bench, forms=["backed", "backless"], tex=2048, bevel=0.005, title="ベンチ"),
    "banner_pole": dict(build=banner_pole, forms=["single", "double"], tex=2048, bevel=0.004, title="のぼり旗"),
    "shop_sign": dict(build=shop_sign, forms=["fascia_bakery", "fascia_news", "fascia_hair", "hang_cafe", "hang_books",
                                              "blade_chemist"], tex=2048, bevel=0.004, title="帯看板と吊り看板"),
}


def extras(type_name):
    if type_name == "timber_power_pole":
        return [("span_38m", wire_span(38.0))]
    return []
