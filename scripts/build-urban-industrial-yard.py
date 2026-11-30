"""Author the Urban Industrial Yard FBXs, textures and Unity layout with Blender.

blender -b -t 4 --python scripts/build-urban-industrial-yard.py -- --output Assets/Art/EnvironmentPackages/UrbanIndustrialYard
A warehouse and service yard at the edge of a regional town (SP-021 stage 9, direction 2: Australia and
North America): a steel-clad warehouse with a raised loading dock, a workshop shed, a site office, a
jointed concrete hardstand, the arterial road and its verge, the boundary fence and the yard Props.
Unity builds the placeable prefab from layout.json (Vastcore > Region Map > Environment Packages).
"""

import argparse
import importlib.util
import math
from pathlib import Path
import random
import sys

import numpy as np
from mathutils import Vector

_spec = importlib.util.spec_from_file_location("rural_coastal", Path(__file__).with_name("build-rural-coastal.py"))
rc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(rc)
Mesh, part, surface, ambient, polyhaven, view = rc.Mesh, rc.part, rc.surface, rc.ambient, rc.polyhaven, rc.view
terrain, span, write_rgba, pixel8, bevel_slab = rc.terrain, rc.span, rc.write_rgba, rc.pixel8, rc.bevel_slab
smooth, lerp, noise_at, grain, write_json, source_manifests = (rc.smooth, rc.lerp, rc.noise_at, rc.grain,
                                                               rc.write_json, rc.source_manifests)
ROOT = rc.ROOT
MODELS = rc.MODELS
TEX = "Assets/Resources/MapGenerator/Textures"
ASPHALT = f"{TEX}/Asphalt010_1K-JPG/Asphalt010_1K-JPG"
SOIL = f"{TEX}/Ground054_1K-JPG/Ground054_1K-JPG"
GRAVEL = f"{TEX}/Ground007_1K-JPG/Ground007_1K-JPG"
GRASS = f"{TEX}/Grass005_1K-JPG/Grass005_1K-JPG"
CONCRETE = "Assets/Art/ModernCity/Textures/Storefront/Concrete034_1K-JPG"
HOUSES = "Assets/Art/Houses/Textures"
STEEL_PAINT = f"{HOUSES}/CorrugatedSteel005_Paint_Color.jpg"
STEEL_RIBS = f"{HOUSES}/CorrugatedSteel005_1K-JPG_NormalGL.jpg"
PLASTER = f"{HOUSES}/Plaster001_1K-JPG"
BRICK = f"{HOUSES}/Bricks105_1K-JPG"
IRON = rc.IRON
BLADE = "Assets/Art/Textures/NAT/meadow_foliage_blade/meadow_foliage_blade"
BANK_TREE = rc.BANK_TREE
ORIGINAL = "VastCore original mesh; Blender authoring in scripts/build-urban-industrial-yard.py"
PAD = 0.30          # finished level of the site pad
XR = -38.0          # arterial road centre line (runs north-south)
FENCE_X = -24.4     # road frontage fence
GATE = (-16.0, -6.0)
SITE = (-25.6, 68.0, -38.0, 42.0)   # pad x0, x1, z0, z1


# ---------------------------------------------------------------- geometry helpers (Unity axes, metres)

def quad(mesh, points, material, out=None, uv=None, shaded=False):
    """A polygon; `out` flips the winding so the face looks along it (Mesh faces are clockwise from outside)."""
    indices = [mesh.vertex(p) for p in points]
    if out is not None:
        a, b, c = (Vector(p) for p in points[:3])
        if (b - a).cross(c - a).dot(Vector(out)) < 0:
            indices.reverse()
            uv = uv[::-1] if uv else None
    mesh.face(tuple(indices), material, uv, shaded)


def block(mesh, x0, x1, y0, y1, z0, z1, material, sides=None, skip=()):
    sides = sides or {}
    faces = {
        "top": ([(x0, y1, z0), (x0, y1, z1), (x1, y1, z1), (x1, y1, z0)], (0, 1, 0)),
        "bottom": ([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], (0, -1, 0)),
        "s": ([(x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (x1, y0, z0)], (0, 0, -1)),
        "n": ([(x1, y0, z1), (x1, y1, z1), (x0, y1, z1), (x0, y0, z1)], (0, 0, 1)),
        "w": ([(x0, y0, z1), (x0, y1, z1), (x0, y1, z0), (x0, y0, z0)], (-1, 0, 0)),
        "e": ([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], (1, 0, 0)),
    }
    for key, (points, out) in faces.items():
        if key not in skip:
            quad(mesh, points, sides.get(key, material), out)


def tube(mesh, centres, radii, sides, material, caps=(False, False), cap_material=None):
    """A swept tube with UVs in metres (u around, v along), optionally closed at either end."""
    rings, length = [], 0.0
    steps = len(centres) - 1
    if isinstance(radii, (int, float)):
        radii = [radii] * len(centres)
    for j, (centre, radius) in enumerate(zip(centres, radii)):
        centre = Vector(centre)
        before, after = Vector(centres[max(j - 1, 0)]), Vector(centres[min(j + 1, steps)])
        axis = (after - before).normalized()
        reference = Vector((1, 0, 0)) if abs(axis.x) < 0.85 else Vector((0, 0, 1))
        tangent = axis.cross(reference).normalized()
        across = tangent.cross(axis)
        if j:
            length += (centre - Vector(centres[j - 1])).length
        rings.append(([mesh.vertex(centre + radius * (across * math.cos(math.tau * k / sides) +
                                                       tangent * math.sin(math.tau * k / sides)))
                       for k in range(sides)], length, radius, centre))
    for j in range(steps):
        (a, va, ra, _), (b, vb, rb, _) = rings[j], rings[j + 1]
        for k in range(sides):
            k1 = (k + 1) % sides
            ua, ub = math.tau * ra * k / sides, math.tau * ra * (k + 1) / sides
            mesh.face((a[k], a[k1], b[k1], b[k]), material, [(ua, va), (ub, va), (ub, vb), (ua, vb)], True)
    for end, closed in ((0, caps[0]), (-1, caps[1])):
        if not closed:
            continue
        ring, _, radius, centre = rings[end]
        other = rings[1 if end == 0 else -2][3]
        out = (centre - other).normalized()
        points = [mesh.points[i] for i in ring]
        quad(mesh, points, cap_material or material, out)


def wall(mesh, origin, direction, length, y0, y1, material, out, openings=()):
    """A flat wall face from u=0..length and y0..y1 with rectangular holes (u0, u1, v0, v1)."""
    origin, direction = Vector(origin), Vector(direction)

    def at(u, y):
        p = origin + direction * u
        return (p.x, y, p.z)

    cuts = sorted({0.0, length} | {max(0.0, min(length, o[i])) for o in openings for i in (0, 1)})
    for ua, ub in zip(cuts, cuts[1:]):
        if ub - ua < 1e-4:
            continue
        mid = (ua + ub) / 2
        holes = sorted((max(y0, o[2]), min(y1, o[3])) for o in openings if o[0] <= mid <= o[1] and o[3] > y0 and o[2] < y1)
        edges = [y0] + [v for hole in holes for v in hole] + [y1]
        for ya, yb in zip(edges[::2], edges[1::2]):
            if yb - ya > 1e-4:
                quad(mesh, [at(ua, ya), at(ua, yb), at(ub, yb), at(ub, ya)], material, out)


def opening(mesh, origin, direction, out, u0, u1, v0, v1, depth, frame, panel, rib_uv=False, sill=None):
    """Reveal faces and the recessed leaf of a door or window cut by `wall`."""
    origin, direction, out = Vector(origin), Vector(direction), Vector(out)

    def at(u, y, d=0.0):
        p = origin + direction * u - out * d
        return (p.x, y, p.z)

    inward = -out
    quad(mesh, [at(u0, v0), at(u0, v1), at(u0, v1, depth), at(u0, v0, depth)], frame, direction)
    quad(mesh, [at(u1, v0), at(u1, v0, depth), at(u1, v1, depth), at(u1, v1)], frame, -direction)
    quad(mesh, [at(u0, v1), at(u1, v1), at(u1, v1, depth), at(u0, v1, depth)], frame, Vector((0, -1, 0)))
    quad(mesh, [at(u0, v0), at(u0, v0, depth), at(u1, v0, depth), at(u1, v0)], sill or frame, Vector((0, 1, 0)))
    uv = None
    if rib_uv:  # roller door slats run across the opening
        uv = [(v0, u0), (v1, u0), (v1, u1), (v0, u1)]
    quad(mesh, [at(u0, v0, depth), at(u0, v1, depth), at(u1, v1, depth), at(u1, v0, depth)], panel, out, uv)
    _ = inward


def oriented_box(mesh, centre, along, half_along, half_height, half_out, material, out_axis=None):
    """A box aligned with a horizontal direction (`along`), used for frames and flashings on walls."""
    c, a = Vector(centre), Vector(along).normalized()
    n = Vector(out_axis) if out_axis else Vector((a.z, 0, -a.x))
    up = Vector((0, 1, 0))
    corners = {}
    for sa in (-1, 1):
        for sy in (-1, 1):
            for sn in (-1, 1):
                p = c + a * half_along * sa + up * half_height * sy + n * half_out * sn
                corners[(sa, sy, sn)] = (p.x, p.y, p.z)
    for axis, vector in ((0, a), (1, up), (2, n)):
        for sign in (-1, 1):
            keys = [k for k in corners if k[axis] == sign]
            others = [i for i in range(3) if i != axis]
            keys.sort(key=lambda k: math.atan2(k[others[1]], k[others[0]]))
            quad(mesh, [corners[k] for k in keys], material, vector * sign)


# ---------------------------------------------------------------- buildings

def shed(mesh, x0, x1, z0, z1, floor, dado, eave, pitch, mats, openings, low=False, overhang=0.32, gable_overhang=0.22,
         downpipes=(), skip_gutter=()):
    """A portal-frame shed with the ridge along x: precast dado, ribbed cladding, gables, roof, flashings."""
    mid = (z0 + z1) / 2
    rise = (z1 - z0) / 2 * math.tan(math.radians(pitch))
    ridge = eave + rise
    walls = {"s": ((x0, z0), (1, 0, 0), x1 - x0, (0, 0, -1)),
             "n": ((x1, z1), (-1, 0, 0), x1 - x0, (0, 0, 1)),
             "w": ((x0, z1), (0, 0, -1), z1 - z0, (-1, 0, 0)),
             "e": ((x1, z0), (0, 0, 1), z1 - z0, (1, 0, 0))}
    for side, (origin, direction, length, out) in walls.items():
        holes = openings.get(side, ())
        o3 = (origin[0], 0, origin[1])
        wall(mesh, o3, direction, length, floor, dado, mats["dado"], out, holes)
        wall(mesh, o3, direction, length, dado, eave, mats["clad"], out, holes)
        if not low:  # base flashing over the precast panels
            d = Vector(direction)
            ob = Vector(o3) + d * length / 2 + Vector(out) * 0.025
            oriented_box(mesh, (ob.x, dado + 0.03, ob.z), d, length / 2 + 0.03, 0.035, 0.03, mats["trim"], out)
            for u in span(0, length, 4.0)[1:-1]:  # precast panel joints
                p = Vector(o3) + d * u + Vector(out) * 0.004
                if not any(h[0] - 0.05 <= u <= h[1] + 0.05 for h in holes):
                    oriented_box(mesh, (p.x, (floor + dado) / 2, p.z), d, 0.012, (dado - floor) / 2, 0.004, mats["joint"], out)
        for hole in holes:
            u0, u1, v0, v1, panel, ribs, depth = hole[:7]
            if low:
                depth = 0.02
            opening(mesh, o3, direction, out, u0, u1, v0, v1, depth, mats["frame"], panel, ribs)
        if side in ("w", "e"):  # gable triangle above the eave
            a = Vector(o3)
            d = Vector(direction)
            points = [tuple(a + d * 0) , tuple(a + d * length), tuple(a + d * (length / 2))]
            points = [(points[0][0], eave, points[0][2]), (points[2][0], ridge, points[2][2]), (points[1][0], eave, points[1][2])]
            quad(mesh, points, mats["clad"], out)
    # Corner flashings
    if not low:
        for x, z in ((x0, z0), (x1, z0), (x0, z1), (x1, z1)):
            block(mesh, x - 0.07, x + 0.07, dado, eave, z - 0.07, z + 0.07, mats["trim"])
    # Roof: two slopes, the sheet edge, soffit, barge and ridge flashings, gutters
    ex0, ex1 = x0 - gable_overhang, x1 + gable_overhang
    drop = overhang * math.tan(math.radians(pitch))
    t = 0.06
    for zf, sign in ((z0 - overhang, -1), (z1 + overhang, 1)):
        ye = eave - drop
        top = [(ex0, ye + t, zf), (ex0, ridge + t, mid), (ex1, ridge + t, mid), (ex1, ye + t, zf)]
        quad(mesh, top, mats["roof"], (0, 1, 0))
        quad(mesh, [(ex0, ye, zf), (ex1, ye, zf), (ex1, ridge, mid), (ex0, ridge, mid)], mats["soffit"], (0, -1, 0))
        quad(mesh, [(ex0, ye, zf), (ex0, ye + t, zf), (ex1, ye + t, zf), (ex1, ye, zf)], mats["trim"], (0, 0, sign))
        for xe, s in ((ex0, -1), (ex1, 1)):  # barge flashing
            quad(mesh, [(xe, ye - 0.08, zf), (xe, ye + t + 0.03, zf), (xe, ridge + t + 0.03, mid), (xe, ridge - 0.08, mid)],
                 mats["trim"], (s, 0, 0))
        if not low and sign not in skip_gutter:
            g0, g1 = (zf - 0.16, zf) if sign < 0 else (zf, zf + 0.16)
            block(mesh, ex0, ex1, ye - 0.17, ye - 0.01, g0, g1, mats["gutter"])
    if not low:
        block(mesh, ex0, ex1, ridge + t - 0.01, ridge + t + 0.05, mid - 0.2, mid + 0.2, mats["trim"])
        for x, z, out in downpipes:
            zz = z + 0.09 * out
            block(mesh, x - 0.05, x + 0.05, floor, eave - 0.25, zz - 0.05, zz + 0.05, mats["gutter"])
    return ridge


def warehouse(low):
    """Main warehouse, local x 0..40, z 0..24 (south wall z=0 faces the yard)."""
    m = Mesh()
    mats = dict(dado="PrecastPanel", clad="Cladding", trim="Flashing", roof="Zincalume", soffit="Cladding",
                gutter="Gutter", frame="DoorFrame", joint="PanelJoint")
    doors = [(u, u + 4.0, 1.5, 6.1, "RollerDoor", True, 0.18) for u in (5.0, 15.0, 25.0)]
    pa = [(31.6, 32.52, 1.5, 3.6, "PersonnelDoor", False, 0.08)]
    louvre = [(10.0, 13.0, 7.0, 8.0, "Louvre", True, 0.1)]
    shed(m, 0, 40, 0, 24, PAD, 2.7, 8.6, 5.0, mats,
         {"s": doors + pa, "w": [(3.4, 4.32, PAD, 2.4, "PersonnelDoor", False, 0.08)], "e": louvre, "n": []},
         low, downpipes=[(x, 0 if i % 2 else 24, -1 if i % 2 else 1) for i, x in enumerate((0.6, 0.6, 13.2, 13.2, 26.8, 26.8, 39.4, 39.4))])
    # Raised loading dock with a steel nosing, rubber bumpers, leveller plates and a steel stair.
    block(m, 2.0, 33.0, PAD - 0.05, 1.5, -3.4, 0.0, "DockConcrete", skip=("bottom",))
    block(m, 2.0, 33.0, 1.38, 1.505, -3.46, -3.38, "SteelNosing")
    block(m, 2.0, 33.0, 1.505, 1.508, -3.38, -3.2, "SafetyYellow")
    for u in (5.0, 15.0, 25.0):
        block(m, u + 0.3, u + 3.7, 1.5, 1.512, -2.6, -0.05, "CheckerPlate")
        if low:
            continue
        for x in (u + 0.05, u + 3.7):
            block(m, x, x + 0.25, 0.82, 1.34, -3.58, -3.4, "Rubber")
        block(m, u - 0.18, u + 4.18, 6.1, 6.62, -0.62, -0.02, "Flashing")  # roller drum hood
    if not low:
        for i in range(7):  # stair down from the dock's east end
            x = 33.0 + 0.28 * i
            top = 1.5 - 0.171 * (i + 1)
            block(m, x, x + 0.28, top - 0.05, top, -3.2, -1.9, "CheckerPlate")
        for z in (-3.2, -1.9):
            rail = [(33.0, 2.5, z), (34.96, 1.33, z), (35.2, 1.33, z)]
            tube(m, rail, 0.022, 8, "Galvanised")
            for x in (33.1, 34.0, 34.9):
                y = 1.5 - (x - 33.0) / 0.28 * 0.171
                tube(m, [(x, max(PAD, y - 0.05), z), (x, 2.5 - (x - 33.0) / 1.96 * 1.17, z)], 0.02, 6, "Galvanised")
        block(m, 33.0, 35.0, PAD - 0.05, 0.47, -3.2, -1.9, "DockConcrete", skip=("bottom", "top"))
    # Cantilevered awning over the dock with tie rods back to the wall.
    ya, yf = 7.2, 7.0
    for top, bottom in ((ya + 0.08, ya), ):
        quad(m, [(1.4, top, 0.0), (1.4, yf + 0.08, -3.9), (33.6, yf + 0.08, -3.9), (33.6, top, 0.0)], "Zincalume", (0, 1, 0))
        quad(m, [(1.4, bottom, 0.0), (33.6, bottom, 0.0), (33.6, yf, -3.9), (1.4, yf, -3.9)], "Cladding", (0, -1, 0))
    quad(m, [(1.4, yf - 0.22, -3.9), (1.4, yf + 0.1, -3.9), (33.6, yf + 0.1, -3.9), (33.6, yf - 0.22, -3.9)], "Flashing", (0, 0, -1))
    for x in (1.4, 33.6):
        s = -1 if x < 2 else 1
        quad(m, [(x, yf - 0.22, -3.9), (x, ya, 0.0), (x, ya + 0.1, 0.0), (x, yf + 0.1, -3.9)], "Flashing", (s, 0, 0))
    if not low:
        for x in (4.0, 12.0, 20.0, 28.0, 33.0):
            tube(m, [(x, 9.1, 0.02), (x, yf + 0.1, -3.7)], 0.018, 6, "Galvanised")
    return m


def workshop(low):
    """Workshop shed, local x 0..14, z 0..16, dark cladding, roller door on the south wall."""
    m = Mesh()
    mats = dict(dado="PrecastPanel", clad="CladdingDark", trim="FlashingDark", roof="Zincalume", soffit="CladdingDark",
                gutter="GutterDark", frame="DoorFrame", joint="PanelJoint")
    shed(m, 0, 14, 0, 16, PAD, 1.2, 5.4, 10.0, mats,
         {"s": [(4.0, 9.0, PAD, 4.5, "RollerDoor", True, 0.16), (11.0, 11.92, PAD, 2.4, "PersonnelDoor", False, 0.08)],
          "w": [(6.0, 8.0, 1.5, 2.7, "Glass", False, 0.1)], "e": [], "n": []},
         low, downpipes=[(0.5, 0, -1), (13.5, 0, -1), (0.5, 16, 1), (13.5, 16, 1)])
    if not low:  # concrete apron in front of the door
        block(m, 3.4, 9.6, PAD - 0.05, PAD + 0.06, -2.2, 0.0, "DockConcrete", skip=("bottom",))
    return m


def office(low):
    """Site office, local x 0..12, z 0..9: face brick base, rendered walls, aluminium windows, entry canopy."""
    m = Mesh()
    mats = dict(dado="FaceBrick", clad="Render", trim="Flashing", roof="RoofSheet", soffit="Render",
                gutter="Gutter", frame="Aluminium", joint="FaceBrick")
    windows = [(u, u + 1.8, 1.2, 2.4, "Glass", False, 0.1) for u in (0.9, 3.2, 8.4)]
    shed(m, 0, 12, 0, 9, PAD + 0.15, 1.05, 3.6, 3.0, mats,
         {"s": windows + [(5.6, 6.8, PAD + 0.15, 2.55, "Glass", False, 0.12)],
          "e": [(2.6, 4.4, 1.2, 2.4, "Glass", False, 0.1)], "w": [(4.6, 6.4, 1.2, 2.4, "Glass", False, 0.1)],
          "n": [(2.0, 3.8, 1.2, 2.4, "Glass", False, 0.1), (8.0, 9.2, 1.6, 2.4, "Glass", False, 0.1)]},
         low, overhang=0.6, gable_overhang=0.45, downpipes=[(0.3, 0, -1), (11.7, 0, -1)])
    block(m, -0.1, 12.1, PAD - 0.05, PAD + 0.15, -0.1, 9.1, "DockConcrete", skip=("bottom", "top"))
    if not low:
        block(m, 5.2, 7.2, PAD - 0.05, PAD + 0.15, -1.6, -0.1, "DockConcrete", skip=("bottom",))
        quad(m, [(4.9, 2.95, -1.8), (4.9, 2.95, 0.0), (7.5, 2.95, 0.0), (7.5, 2.95, -1.8)], "RoofSheet", (0, 1, 0))
        quad(m, [(4.9, 2.88, -1.8), (7.5, 2.88, -1.8), (7.5, 2.88, 0.0), (4.9, 2.88, 0.0)], "Render", (0, -1, 0))
        quad(m, [(4.9, 2.88, -1.8), (4.9, 2.95, -1.8), (7.5, 2.95, -1.8), (7.5, 2.88, -1.8)], "Flashing", (0, 0, -1))
        for u in (0.9, 3.2, 8.4):  # mullions
            block(m, u + 0.87, u + 0.93, 1.2, 2.4, -0.06, -0.03, "Aluminium")
        for z in (2.2, 5.4):  # split-system condensers on the east wall
            block(m, 12.05, 12.38, PAD + 0.45, PAD + 1.05, z, z + 0.85, "Condenser")
            block(m, 12.379, 12.385, PAD + 0.55, PAD + 0.95, z + 0.1, z + 0.55, "Louvre")
            tube(m, [(12.0, PAD + 0.9, z + 0.7), (12.0, 2.6, z + 0.7)], 0.03, 6, "Gutter")
    return m


# ---------------------------------------------------------------- props

def bollard(low):
    m = Mesh()
    sides = 8 if low else 18
    tube(m, [(0, -0.1, 0), (0, 1.12, 0)], 0.0705, sides, "SafetyYellow")
    tube(m, [(0, 1.12, 0), (0, 1.17, 0), (0, 1.195, 0)], [0.0705, 0.055, 0.0], sides, "BollardCap")
    if not low:
        tube(m, [(0, -0.02, 0), (0, 0.02, 0)], [0.16, 0.13], 14, "Concrete", caps=(False, True))
        for y in (0.82, 0.9):
            tube(m, [(0, y, 0), (0, y + 0.05, 0)], 0.0715, sides, "Reflector")
    return m


def wheel_stop(low):
    m = Mesh()
    L, w, h = 1.65, 0.21, 0.11
    c = 0.035
    profile = [(-w / 2, 0), (-w / 2, h - c), (-w / 2 + c, h), (w / 2 - c, h), (w / 2, h - c), (w / 2, 0)]
    for (za, ya), (zb, yb) in zip(profile, profile[1:]):
        n = Vector((0, zb - za, -(yb - ya))).normalized()
        quad(m, [(-L / 2, ya, za), (-L / 2, yb, zb), (L / 2, yb, zb), (L / 2, ya, za)], "WheelStopConcrete",
             (0, -n.y, n.z) if False else (0, (n.y), (n.z)))
    for x in (-L / 2, L / 2):
        quad(m, [(x, y, z) for z, y in profile], "WheelStopConcrete", (1 if x > 0 else -1, 0, 0))
    if not low:
        for x0 in (-0.6, 0.38):
            block(m, x0, x0 + 0.22, h - 0.001, h + 0.002, -0.07, 0.07, "SafetyYellow")
        for x in (-0.55, 0.55):
            tube(m, [(x, h - 0.02, 0), (x, h + 0.01, 0)], 0.022, 8, "Galvanised", caps=(False, True))
    return m


def light_pole(low):
    """9 m tapered octagonal galvanised pole, base plate on a footing, outreach arm and two LED floods."""
    m = Mesh()
    sides = 8
    tube(m, [(0, 0.35, 0), (0, 9.0, 0)], [0.095, 0.05], sides, "Galvanised", caps=(False, True))
    tube(m, [(0, -0.2, 0), (0, 0.35, 0)], 0.3, 10 if not low else 6, "Concrete", caps=(False, True))
    block(m, -0.17, 0.17, 0.35, 0.375, -0.17, 0.17, "Galvanised")
    if not low:
        for x, z in ((-0.12, -0.12), (0.12, -0.12), (-0.12, 0.12), (0.12, 0.12)):
            tube(m, [(x, 0.37, z), (x, 0.43, z)], 0.015, 6, "Galvanised", caps=(False, True))
        block(m, -0.06, 0.06, 1.0, 1.35, 0.05, 0.11, "Galvanised")  # access hatch
    tube(m, [(0, 8.8, 0), (0, 9.0, -0.4), (0, 9.05, -0.85)], 0.04, 6, "Galvanised")
    for x in (-0.32, 0.32):
        # LED flood heads tilted down toward the yard
        block(m, x - 0.27, x + 0.27, 8.9, 9.02, -1.15, -0.7, "LedHousing")
        block(m, x - 0.25, x + 0.25, 8.895, 8.9, -1.13, -0.72, "LedLens")
        if not low:
            for k in range(5):
                xx = x - 0.22 + k * 0.11
                block(m, xx - 0.01, xx + 0.01, 9.02, 9.08, -1.12, -0.73, "LedHousing")
    block(m, -0.62, 0.62, 9.0, 9.06, -0.88, -0.82, "Galvanised")
    return m


def switchboard(low):
    """Outdoor main switchboard on a plinth against a wall (wall plane z=0, the cabinet stands at -z)."""
    m = Mesh()
    block(m, -0.7, 0.7, 0.0, 0.12, -0.55, 0.0, "Concrete", skip=("bottom",))
    block(m, -0.62, 0.62, 0.12, 1.95, -0.45, 0.0, "SwitchboardPaint", skip=("bottom",))
    block(m, -0.66, 0.66, 1.95, 2.0, -0.5, 0.02, "SwitchboardPaint")
    if not low:
        for x0, x1 in ((-0.6, -0.01), (0.01, 0.6)):  # door leaves with shadow gaps
            block(m, x0, x1, 0.16, 1.9, -0.456, -0.45, "SwitchboardPaint")
            block(m, x0 + 0.08, x1 - 0.08, 1.55, 1.75, -0.459, -0.456, "Louvre")
            block(m, x0 + 0.08, x1 - 0.08, 0.3, 0.5, -0.459, -0.456, "Louvre")
        for x in (-0.06, 0.06):
            block(m, x - 0.015, x + 0.015, 0.95, 1.12, -0.48, -0.456, "Galvanised")
        block(m, -0.4, -0.2, 1.25, 1.42, -0.46, -0.457, "SafetyYellow")  # danger sign
        for x in (-0.4, 0.0, 0.4):  # conduits into the ground and up the wall
            tube(m, [(x, -0.15, -0.2), (x, 0.12, -0.2)], 0.03, 8, "ConduitGrey")
        tube(m, [(0.2, 2.0, -0.2), (0.2, 2.6, -0.2), (0.2, 2.8, -0.06), (0.2, 3.6, -0.06)], 0.04, 8, "ConduitGrey")
    return m


def wall_pipes(low, length=12.0):
    """Gas and fire water pipes on galvanised brackets along a wall (wall at z=0, pipes at -z), with a drop and valve."""
    m = Mesh()
    sides = 6 if low else 12
    for x in span(0.3, length - 0.3, 2.0):
        block(m, x - 0.03, x + 0.03, 2.3, 3.15, -0.34, -0.0, "Galvanised")
        if not low:
            block(m, x - 0.06, x + 0.06, 2.22, 3.23, -0.02, 0.0, "Galvanised")
    tube(m, [(0, 2.95, -0.2), (length, 2.95, -0.2)], 0.057, sides, "GasPipe")
    tube(m, [(0, 2.55, -0.24), (length - 1.2, 2.55, -0.24), (length - 0.8, 2.15, -0.24), (length - 0.8, 0.55, -0.24),
             (length - 0.8, 0.1, -0.24)], 0.054, sides, "FireMain")
    if not low:
        for x in span(0.3, length - 0.3, 2.0):
            for y, r, z in ((2.95, 0.06, -0.2), (2.55, 0.057, -0.24)):
                tube(m, [(x - 0.012, y, z), (x + 0.012, y, z)], r + 0.008, 8, "Galvanised")
        tube(m, [(length - 0.8, 1.1, -0.24), (length - 0.8, 1.26, -0.24)], 0.08, 12, "FireMain")  # valve body
        tube(m, [(length - 0.8, 1.18, -0.24), (length - 0.8, 1.18, -0.5)], 0.015, 6, "Galvanised")
        tube(m, [(length - 0.8, 1.18, -0.5), (length - 0.8, 1.18, -0.52)], 0.12, 14, "FireMain", caps=(True, True))
        block(m, length - 1.05, length - 0.55, 0.0, 0.1, -0.5, 0.0, "Concrete", skip=("bottom",))
    return m


def trench_grate(low, length=6.0):
    """Precast trench drain with a galvanised slotted grate, flush with the slab (top at y=0)."""
    m = Mesh()
    w = 0.25
    block(m, 0, length, -0.02, 0.003, -w / 2 - 0.06, -w / 2, "Concrete", skip=("bottom",))
    block(m, 0, length, -0.02, 0.003, w / 2, w / 2 + 0.06, "Concrete", skip=("bottom",))
    block(m, 0, length, -0.18, -0.17, -w / 2, w / 2, "DrainSilt", skip=("bottom",))
    if low:
        block(m, 0, length, -0.012, -0.002, -w / 2, w / 2, "Grate", skip=("bottom",))
        return m
    for x0 in span(0, length, 0.5)[:-1]:
        block(m, x0 + 0.005, x0 + 0.495, -0.012, -0.002, -w / 2, -w / 2 + 0.02, "Grate", skip=("bottom",))
        block(m, x0 + 0.005, x0 + 0.495, -0.012, -0.002, w / 2 - 0.02, w / 2, "Grate", skip=("bottom",))
        for i in range(1, 11):
            x = x0 + i * 0.045
            block(m, x - 0.006, x + 0.006, -0.03, -0.002, -w / 2 + 0.02, w / 2 - 0.02, "Grate", skip=("bottom",))
    return m


def pit_lid(low, round_cover=False):
    """Stormwater pit grate (0.9 m) or a cast iron access cover (0.6 m) in a concrete surround."""
    m = Mesh()
    if round_cover:
        sides = 12 if low else 28
        tube(m, [(0, -0.05, 0), (0, 0.004, 0)], 0.42, sides, "Concrete", caps=(False, True))
        tube(m, [(0, 0.0, 0), (0, 0.012, 0)], 0.31, sides, "CastIron", caps=(False, True))
        if not low:
            for k in range(6):
                a = math.pi * k / 6
                d = Vector((math.cos(a), 0, math.sin(a))) * 0.27
                tube(m, [(-d.x, 0.012, -d.z), (d.x, 0.012, d.z)], 0.008, 4, "CastIron")
            for r in (0.12, 0.22):
                ring = [(r * math.cos(math.tau * k / 24), 0.016, r * math.sin(math.tau * k / 24)) for k in range(25)]
                tube(m, ring, 0.006, 4, "CastIron")
        return m
    block(m, -0.6, 0.6, -0.08, 0.004, -0.6, 0.6, "Concrete", skip=("bottom",))
    block(m, -0.45, 0.45, -0.03, 0.006, -0.45, 0.45, "Grate", skip=("bottom",))
    block(m, -0.44, 0.44, -0.6, -0.59, -0.44, 0.44, "DrainSilt", skip=("bottom",))
    if not low:
        for i in range(1, 18):
            z = -0.45 + i * 0.05
            block(m, -0.43, 0.43, 0.006, 0.014, z - 0.007, z + 0.007, "Grate", skip=("bottom",))
    return m


def roof_vent(low):
    """Turbine roof ventilator ("whirlybird") on a flashed throat."""
    m = Mesh()
    sides = 10 if low else 24
    tube(m, [(0, -0.1, 0), (0, 0.04, 0)], [0.42, 0.36], sides, "Flashing")
    tube(m, [(0, 0.0, 0), (0, 0.32, 0)], 0.17, sides, "Zincalume")
    if low:
        tube(m, [(0, 0.32, 0), (0, 0.52, 0), (0, 0.6, 0)], [0.2, 0.2, 0.0], sides, "Galvanised")
        return m
    vanes = 28
    for k in range(vanes):
        a0 = math.tau * k / vanes
        pts = []
        for j in range(5):
            t = j / 4
            a = a0 + 0.35 * t
            r = 0.2 + 0.02 * math.sin(math.pi * t)
            pts.append((r * math.cos(a), 0.32 + 0.22 * t, r * math.sin(a)))
        tube(m, pts, 0.012, 3, "Galvanised")
    tube(m, [(0, 0.54, 0), (0, 0.6, 0), (0, 0.63, 0)], [0.2, 0.12, 0.0], sides, "Galvanised")
    tube(m, [(0, 0.3, 0), (0, 0.33, 0)], 0.2, sides, "Galvanised")
    return m


def guide_post(low):
    """Roadside guide post: white post, black band and a red reflector facing the traffic."""
    m = Mesh()
    w, d = 0.1, 0.045
    block(m, -w / 2, w / 2, -0.15, 0.92, -d / 2, d / 2, "PostWhite", skip=("bottom",))
    block(m, -w / 2 - 0.001, w / 2 + 0.001, 0.75, 0.88, -d / 2 - 0.001, d / 2 + 0.001, "PostBlack", skip=("bottom", "top"))
    if not low:
        block(m, -0.03, 0.03, 0.78, 0.86, -d / 2 - 0.004, -d / 2, "Reflector", skip=("bottom",))
    return m


def chain_fence(segments, low, height=2.1):
    """Chain-link fence: posts every ~3 m, top rail, fabric with a cut-out wire texture, three barbed strands."""
    m = Mesh()
    sides = 6 if low else 10
    for x0, z0, x1, z1 in segments:
        a, b = Vector((x0, 0, z0)), Vector((x1, 0, z1))
        length = (b - a).length
        d = (b - a) / length
        out = Vector((-d.z, 0, d.x))
        n = max(1, round(length / 3.0))
        base = lambda p: PAD if inside_pad(p.x, p.z) else height_at(p.x, p.z)
        ground = [base(a + d * (length * i / n)) for i in range(n + 1)]
        for i in range(n + 1):
            p = a + d * (length * i / n)
            y0 = ground[i]
            r = 0.038 if i in (0, n) else 0.03
            tube(m, [(p.x, y0 - 0.3, p.z), (p.x, y0 + height + 0.06, p.z)], r, sides, "Galvanised", caps=(False, True))
            if not low:
                tube(m, [(p.x, y0 - 0.04, p.z), (p.x, y0 + 0.04, p.z)], 0.09, 10, "Concrete", caps=(False, True))
                arm = p + out * 0.3
                tube(m, [(p.x, y0 + height, p.z), (arm.x, y0 + height + 0.3, arm.z)], 0.012, 4, "Galvanised")
        # top rail and fabric, following the ground between posts
        tops = [(a + d * (length * i / n), ground[i]) for i in range(n + 1)]
        tube(m, [(p.x, y + height, p.z) for p, y in tops], 0.021, sides, "Galvanised")
        for k in range(3):
            off = out * (0.1 * (k + 1))
            tube(m, [((p + off).x, y + height + 0.1 * (k + 1), (p + off).z) for p, y in tops], 0.0035, 3, "Galvanised")
        u = 0.0
        for (p, y), (q, yq) in zip(tops, tops[1:]):
            s = (q - p).length
            quad(m, [(p.x, y + 0.04, p.z), (p.x, y + height, p.z), (q.x, yq + height, q.z), (q.x, yq + 0.04, q.z)],
                 "ChainLink", None, [(u, 0.04), (u, height), (u + s, height), (u + s, 0.04)])
            u += s
    return m


def sliding_gate(low):
    """An open cantilever sliding gate parked inside the fence: tube frame with chain-link infill."""
    m = Mesh()
    L, H = 10.4, 2.0
    sides = 6 if low else 10
    frame = [(0, 0.12, 0), (L, 0.12, 0), (L, H, 0), (0, H, 0), (0, 0.12, 0)]
    for p, q in zip(frame, frame[1:]):
        tube(m, [p, q], 0.025, sides, "Galvanised")
    for x in (L / 3, 2 * L / 3):
        tube(m, [(x, 0.12, 0), (x, H, 0)], 0.02, sides, "Galvanised")
    quad(m, [(0, 0.12, 0), (0, H, 0), (L, H, 0), (L, 0.12, 0)], "ChainLink", None,
         [(0, 0.12), (0, H), (L, H), (L, 0.12)])
    if not low:
        for x in (1.2, 4.2):
            block(m, x - 0.15, x + 0.15, 0.0, 0.12, -0.08, 0.08, "Galvanised")
    return m


# ---------------------------------------------------------------- ground

def inside_pad(x, z, margin=0.0):
    x0, x1, z0, z1 = SITE
    return x0 - margin <= x <= x1 + margin and z0 - margin <= z <= z1 + margin


def pad_weight(x, z, batter=3.2):
    x0, x1, z0, z1 = SITE
    dx = max(x0 - x, 0.0, x - x1)
    dz = max(z0 - z, 0.0, z - z1)
    return 1.0 - smooth(0.0, batter, math.hypot(dx, dz))


def plain(x, z):
    r = math.hypot(x - 14, z - 2)
    hills = smooth(118, 205, r) ** 1.4 * (17 + 11 * noise_at(x, z, 0.012, 4.1)) +         smooth(200, 330, r) * 14 * noise_at(x, z, 0.007, 8.3)
    return 0.05 + 0.22 * noise_at(x, z, 0.018, 1.7) + 0.05 * grain(x, z) + max(0.0, hills)


def road_profile(x, z):
    """Cross-section of the arterial road reserve, with the site's frontage verge on the east side."""
    d = x - XR
    a = abs(d)
    pad_z = 1.0 - smooth(0.0, 4.0, max(SITE[2] - z, 0.0, z - SITE[3]))
    if a <= 4.2:
        y = 0.16 + 0.05 * (1 - (a / 4.2) ** 2)
    elif a <= 5.4:
        y = lerp(0.16, 0.12, (a - 4.2) / 1.2)
    elif d > 0:
        east = lerp(0.06, PAD, pad_z)
        if x < -30.0:
            y = lerp(0.12, -0.38, smooth(XR + 5.4, -30.0, x))
        else:
            y = lerp(-0.38, east, smooth(-30.0, SITE[0], x))
    else:
        y = lerp(0.12, -0.3, smooth(5.4, 8.0, a)) if a < 8.0 else lerp(-0.3, 0.0, smooth(8.0, 11.0, a))
    # Driveway crossover: the swale is piped under an embankment between the road and the gate.
    g = (1 - smooth(0.0, 1.4, max(GATE[0] - 1.2 - z, 0.0, z - GATE[1] - 1.2)))
    if d > 4.2 and x <= SITE[0] + 0.5:
        ramp = lerp(0.16, PAD, smooth(XR + 4.2, SITE[0], x))
        y = lerp(y, ramp, g)
    return y


def height_at(x, z):
    wc = 1.0 - smooth(11.0, 14.0, abs(x - XR))
    y = lerp(plain(x, z), road_profile(x, z), wc)
    if x > XR + 5.4:
        y = lerp(y, PAD, pad_weight(x, z) if x > SITE[0] else 0.0)
    return y


def paint_at(x, z, y):
    """Vertex RGB = soil, dry grass, gravel; A = ground brightness."""
    a = abs(x - XR)
    patch = noise_at(x, z, 0.09, 6.2) * 0.6 + grain(x, z) * 0.4
    soil = smooth(0.15, 0.55, patch) * 0.55
    gravel = 0.0
    if a <= 6.0:
        gravel = 1.0 - smooth(5.2, 6.0, a)
    swale = (1 - smooth(0.4, 1.6, abs(x + 30.0))) * (1 - smooth(-0.1, 0.4, y))
    soil = max(soil, swale * 0.8)
    if inside_pad(x, z):
        x0, x1, z0, z1 = SITE
        edge = min(x - x0, x1 - x, z - z0, z1 - z)
        yard = smooth(1.2, 2.6, edge)
        gravel = max(gravel, yard * (0.82 + 0.18 * patch))
        soil = max(soil * (1 - yard), yard * 0.25 * smooth(0.3, 0.8, patch))
    grass = max(0.0, 1.0 - gravel - soil)
    total = grass + gravel + soil
    shade = 0.9 + 0.1 * noise_at(x, z, 0.21, 3.3)
    # Round 8 (structural pivot after two colour-only rounds read as sand): the paddocks get 30-60 m patches of darker,
    # denser dry grass through the shader's brightness channel, as the mottled pasture in the concept.
    # Round 9: Round 8's patches moved the image by at most 13 levels against the concept's 60-127 spread, so the patch
    # edges are sharpened and a 5-10 m tuft scale added (exposure then spans about 0.6-0.95).
    paddock = smooth(12.0, 22.0, a) * (1.0 - pad_weight(x, z, 10.0))
    patches = smooth(0.3, 0.75, 0.5 + 1.5 * noise_at(x, z, 0.021, 9.1) + 0.35 * noise_at(x, z, 0.07, 2.4))
    tufts = min(1.0, max(0.0, 0.5 + noise_at(x, z, 0.19, 5.5)))
    shade *= 1.0 - paddock * (0.62 * patches + 0.25 * tufts)
    return soil / total, grass / total, gravel / total, shade


def ground_mesh(low):
    far = 16.0 if low else 10.0  # outer ring carries the hills past the crest so no terrain edge shows
    xs = span(-335, -185, far) + span(-185, -50, 5.0 if low else 3.0)[1:] + span(-50, -24, 1.0 if low else 0.5)[1:] +         span(-24, 72, 2.0 if low else 1.0)[1:] + span(72, 190, 5.0 if low else 3.0)[1:] + span(190, 340, far)[1:]
    zs = span(-320, -165, far) + span(-165, -44, 5.0 if low else 3.0)[1:] + span(-44, 48, 2.0 if low else 1.0)[1:] +         span(48, 195, 5.0 if low else 3.0)[1:] + span(195, 345, far)[1:]
    return terrain(xs, zs, height_at, paint_at)


def surface_strip(mesh, x0, x1, z0, z1, material, step_x, step_z, lift, height=None, uv_scale=1.0):
    """A thin paved surface following the ground (or a fixed height), with an edge skirt down into the ground."""
    height = height or height_at
    xs, zs = span(x0, x1, step_x), span(z0, z1, step_z)
    rows = [[mesh.vertex((x, height(x, z) + lift, z)) for x in xs] for z in zs]
    for j in range(len(zs) - 1):
        for i in range(len(xs) - 1):
            mesh.face((rows[j][i], rows[j + 1][i], rows[j + 1][i + 1], rows[j][i + 1]), material)
    for line, out in ((zs[0], (0, 0, -1)), (zs[-1], (0, 0, 1))):
        for xa, xb in zip(xs, xs[1:]):
            ya, yb = height(xa, line) + lift, height(xb, line) + lift
            quad(mesh, [(xa, ya - 0.25, line), (xa, ya, line), (xb, yb, line), (xb, yb - 0.25, line)], material, out)
    for line, out in ((xs[0], (-1, 0, 0)), (xs[-1], (1, 0, 0))):
        for za, zb in zip(zs, zs[1:]):
            ya, yb = height(line, za) + lift, height(line, zb) + lift
            quad(mesh, [(line, ya - 0.25, za), (line, ya, za), (line, yb, zb), (line, yb - 0.25, zb)], material, out)


def road(low):
    m = Mesh()
    z0, z1 = -165.0, 195.0
    surface_strip(m, XR - 4.2, XR + 4.2, z0, z1, "RoadAsphalt", 1.4 if not low else 4.2, 3.0 if not low else 9.0, 0.02)
    lift = 0.026
    # centre line: 3 m dashes with 9 m gaps; edge lines 0.1 m, broken at the driveway
    z = z0
    while z < z1 - 3:
        surface_strip(m, XR - 0.05, XR + 0.05, z, z + 3.0, "LinePaint", 0.1, 3.0, lift)
        z += 12.0
    for x in (XR - 3.55, XR + 3.55):
        for a, b in ((z0, GATE[0] - 2.5), (GATE[1] + 2.5, z1)):
            if x < XR:
                a, b = z0, z1
            surface_strip(m, x - 0.05, x + 0.05, a, b, "LinePaint", 0.1, 6.0 if not low else 30.0, lift)
    return m


def yard_paving(low):
    """Driveway crossover, yard asphalt with parking lines, and the jointed concrete hardstand."""
    m = Mesh()
    flat = lambda x, z: PAD
    surface_strip(m, XR + 4.2, SITE[0] + 1.2, GATE[0], GATE[1], "DriveConcrete", 0.6, 1.0, 0.03)
    surface_strip(m, SITE[0] + 1.2, -2.0, -20.0, 12.0, "YardAsphalt", 2.0, 2.0, 0.03, flat)
    surface_strip(m, -24.0, -2.0, 12.0, 14.0, "YardAsphalt", 2.0, 2.0, 0.03, flat)
    if not low:
        for i in range(7):  # car park bays in front of the office (2.6 m x 5.4 m)
            x = -21.6 + 2.6 * i
            surface_strip(m, x - 0.05, x + 0.05, 7.4, 12.8, "LinePaint", 0.1, 5.4, 0.035, flat)
        for k in range(8):  # give-way line across the driveway mouth
            z = GATE[0] + 0.4 + k * 1.2
            surface_strip(m, XR + 4.8, XR + 5.1, z, z + 0.6, "LinePaint", 0.3, 0.6, 0.035)
        surface_strip(m, -21.0, -6.0, -19.0, -18.9, "YellowLine", 15.0, 0.1, 0.035, flat)
    # Concrete hardstand: 6 m slabs on a continuous joint base.
    bevel_slab(m, -2.0, 52.0, PAD + 0.038, 0.2, -22.0, 6.0, 0.05, "SlabJoint")
    rng = random.Random(1907)
    xs = [-2.0 + 6.0 * i for i in range(10)]
    zs = [-22.0, -16.0, -10.0, -4.0, 2.6, 6.0]
    for i in range(len(xs) - 1):
        for j in range(len(zs) - 1):
            stained = 4.0 < xs[i] < 34.0 and zs[j] >= -4.0
            top = rng.choice(("SlabConcreteA", "SlabConcreteB", "SlabConcreteC")) if not stained else "SlabConcreteStained"
            bevel_slab(m, xs[i] + 0.006, xs[i + 1] - 0.006, PAD + 0.05 + rng.uniform(-0.004, 0.004), 0.18,
                       zs[j] + 0.006, zs[j + 1] - 0.006, 0.01 if not low else 0.0001, top)
    # Office footpath
    surface_strip(m, -21.0, -6.5, 13.8, 14.6, "DriveConcrete", 2.0, 0.8, 0.045, flat)
    return m


# ---------------------------------------------------------------- textures

def chainlink_texture(folder):
    """50 mm diamond chain-link, 8 x 8 diamonds per 0.4 m tile; RGB galvanised wire, A wire coverage."""
    size = 512
    n = 8
    v, u = np.mgrid[0:size, 0:size] / size
    wire = 0.0030 / 0.4  # 3.15 mm galvanised wire on 50 mm mesh, about 12 % of the fabric
    out = np.zeros((size, size, 4))
    d1 = np.abs(((u + v) * n) % 1.0 - 0.5)
    d2 = np.abs(((u - v) * n) % 1.0 - 0.5)
    d = (0.5 - np.maximum(d1, d2)) / n / math.sqrt(2)
    d = np.minimum((0.5 - d1) / n / math.sqrt(2), (0.5 - d2) / n / math.sqrt(2))
    alpha = np.clip(1.0 - (d - wire * 0.5) / (wire * 0.35), 0, 1)
    shade = 0.62 + 0.18 * np.cos(np.minimum(d / wire, 1.0) * math.pi / 2)
    speck = 0.06 * np.sin(u * 211.0 + v * 97.0) * np.sin(v * 173.0)
    for c, tint in enumerate((0.74, 0.76, 0.76)):
        out[..., c] = np.clip((shade + speck) * tint, 0, 1)
    out[..., 3] = alpha
    write_array(folder / "ChainLink_Color.png", out[::-1])


def safety_yellow_texture(folder):
    """Worn safety-yellow paint over the existing forged iron photo: chips, grime and a dirty foot."""
    import bpy
    photo = bpy.data.images.load(str(ROOT / (IRON + "_diff_1k.jpg")), check_existing=True)
    w, h = photo.size
    iron = np.array(photo.pixels[:], dtype=np.float32).reshape(h, w, 4)[..., :3]
    size = 512
    v, u = np.mgrid[0:size, 0:size] / size
    iron = iron[(v * (h - 1)).astype(int), (u * (w - 1)).astype(int)]
    rng = np.random.default_rng(31)
    field = np.zeros((size, size))
    for scale, weight in ((4, 0.5), (11, 0.3), (29, 0.2)):
        coarse = rng.random((scale + 1, scale + 1))
        yi, xi = (v * scale), (u * scale)
        y0, x0 = yi.astype(int), xi.astype(int)
        fy, fx = yi - y0, xi - x0
        y1, x1 = np.minimum(y0 + 1, scale), np.minimum(x0 + 1, scale)
        field += weight * ((coarse[y0, x0] * (1 - fx) + coarse[y0, x1] * fx) * (1 - fy) +
                           (coarse[y1, x0] * (1 - fx) + coarse[y1, x1] * fx) * fy)
    chips = np.clip((field - 0.70) / 0.06, 0, 1)
    paint = np.array((0.86, 0.62, 0.07)) * (0.88 + 0.12 * iron.mean(axis=2, keepdims=True) / max(iron.mean(), 1e-3))
    streak = 0.08 * np.clip(np.sin(u * 61.0) * np.sin(u * 23.0 + 1.3), 0, 1)[..., None]
    foot = (1 - np.clip(v / 0.12, 0, 1))[..., None] * 0.35
    colour = paint * (1 - streak - foot) + iron * chips[..., None] * 0.9
    colour = colour * (1 - chips[..., None] * 0.1) + iron * 0.0
    out = np.ones((size, size, 4))
    out[..., :3] = np.clip(np.where(chips[..., None] > 0.5, iron * 0.9, colour), 0, 1)
    write_array(folder / "SafetyYellow_Color.png", out[::-1])


def write_array(path, rgba):
    """Row 0 is the top of the image. 8-bit RGBA PNG written straight from the array."""
    import struct
    import zlib
    data = (np.clip(rgba, 0, 1) * 255 + 0.5).astype(np.uint8)
    h, w = data.shape[:2]
    raw = np.concatenate([np.zeros((h, 1), np.uint8), data.reshape(h, w * 4)], axis=1).tobytes()

    def chunk(name, body):
        return struct.pack(">I", len(body)) + name + body + struct.pack(">I", zlib.crc32(name + body))
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) +
                     chunk(b"IDAT", zlib.compress(raw, 7)) + chunk(b"IEND", b""))


def load_photo(relative):
    """An existing CC0 photo as a float array, row 0 at the top."""
    import bpy
    photo = bpy.data.images.load(str(ROOT / relative), check_existing=True)
    w, h = photo.size
    return np.array(photo.pixels[:], dtype=np.float32).reshape(h, w, 4)[::-1, :, :3]


def dry_regrade(source, folder, name, dark, light, keep=0.18, gamma=1.0):
    """Re-grade a green CC0 grass photo into the dry straw-olive of a regional verge, keeping its detail.

    Luminance drives a dark-to-light straw ramp; `keep` mixes a little of the original hue back for life."""
    rgb = load_photo(source)
    lum = rgb @ np.array((0.2126, 0.7152, 0.0722), dtype=np.float32)
    lo, hi = np.percentile(lum, 2), np.percentile(lum, 98)
    t = np.clip((lum - lo) / max(hi - lo, 1e-4), 0, 1) ** gamma
    ramp = np.array(dark, np.float32) + (np.array(light, np.float32) - np.array(dark, np.float32)) * t[..., None]
    grey = lum[..., None]
    hue = rgb / np.maximum(grey, 1e-3) * ramp.mean(axis=2, keepdims=True)
    out = np.ones(rgb.shape[:2] + (4,), np.float32)
    out[..., :3] = ramp * (1 - keep) + np.clip(hue, 0, 1) * keep
    write_array(folder / name, out)


CONTAINER = "Assets/Art/Textures/CNT/shipping_container/shipping_container"
CONTAINER_PAINTS = {"ContainerOxide": (0.60, 0.27, 0.17), "ContainerRed": (0.55, 0.19, 0.14),
                    "ContainerGreen": (0.27, 0.37, 0.25)}


def container_paints(folder):
    """Round 6: repaint the shared container atlas's blue panels in the oxide, red and green of the concept's box stack.

    Only blue-dominant texels change; rust, decals and the dark frame keep their own colour. Half resolution (1024)."""
    rgb = load_photo(CONTAINER + "_diff_2k.jpg")[::2, ::2]
    lum = rgb @ np.array((0.2126, 0.7152, 0.0722), dtype=np.float32)
    mask = np.clip((rgb[..., 2] - rgb[..., :2].mean(axis=2) - 0.03) / 0.07, 0, 1)
    ref = float(np.median(lum[mask > 0.5])) if (mask > 0.5).any() else 0.4
    for name, paint in CONTAINER_PAINTS.items():
        recolour = np.clip(np.array(paint, np.float32) * (lum / ref)[..., None], 0, 1)
        out = np.ones(rgb.shape[:2] + (4,), np.float32)
        out[..., :3] = rgb * (1 - mask[..., None]) + recolour * mask[..., None]
        write_array(folder / f"{name}_Color.png", out)


def trimdek_profile(u):
    """Height 0..1 of a trapezoidal roof/wall sheet across u in metres: ribs at 190 mm, 25 mm crests, two pan stiffeners."""
    x = np.mod(u, 0.19) - 0.095
    d = np.abs(x)
    rib = np.clip((0.0325 - d) / 0.020, 0, 1)
    stiff = 0.10 * np.clip(1 - np.abs(d - 0.060) / 0.004, 0, 1)
    return np.maximum(rib, stiff)


def cladding_textures(folder):
    """Profiled steel sheet: a neutral colour map with the rib cavities and weathering baked in, and its GL normal map.

    One tile is 0.76 m square (four ribs). Ribs run along v, so walls show vertical ribs and roofs ribs down the slope."""
    size, metres = 512, 0.76
    v, u = np.mgrid[0:size, 0:size].astype(np.float32) / size * metres
    h = trimdek_profile(u)
    eps = metres / size
    slope = (trimdek_profile(u + eps) - trimdek_profile(u - eps)) / (2 * eps) * 0.029  # 29 mm rib height
    rng = np.random.default_rng(907)
    streak = np.interp(u[0], np.linspace(0, metres, 33), rng.normal(0, 1, 33))[None, :]
    flank = np.clip(np.abs(slope) / 1.2, 0, 1)
    value = 0.86 + 0.05 * h - 0.10 * flank + 0.012 * streak + 0.01 * np.sin(v * 41.0) * np.sin(u * 7.0)
    out = np.ones((size, size, 4), np.float32)
    out[..., :3] = value[..., None]
    write_array(folder / "ProfiledSheet_Color.png", out[::-1])
    n = np.stack([-slope, np.zeros_like(slope), np.ones_like(slope)], axis=-1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    normal = np.ones((size, size, 4), np.float32)
    normal[..., :3] = n * 0.5 + 0.5
    write_array(folder / "ProfiledSheet_NormalGL.png", normal[::-1])
    normal_import_meta(folder / "ProfiledSheet_NormalGL.png")


def normal_import_meta(png):
    """Import a generated PNG as a linear normal map (Unity otherwise treats a new PNG as an sRGB colour texture)."""
    import hashlib
    meta = png.with_name(png.name + ".meta")
    template = (ROOT / (STEEL_RIBS + ".meta")).read_text(encoding="utf-8")
    guid = hashlib.md5(("VastCore/UrbanIndustrialYard/" + png.name).encode()).hexdigest()
    lines = ["guid: " + guid if line.startswith("guid:") else line for line in template.splitlines()]
    meta.write_text("\n".join(lines) + "\n", encoding="utf-8")


# ---------------------------------------------------------------- materials

def paint(slot, tint, smoothness=0.4, metallic=0.2, normal="", strength=0.6, tile=0.43):
    return surface(slot, tint, STEEL_PAINT, normal, "", tile, smoothness, strength, metallic)


def sheet(slot, tint, smoothness=0.42, metallic=0.25, strength=1.0):
    """Profiled steel sheet from the generated Trimdek-style maps (0.76 m tile)."""
    return surface(slot, tint, "ProfiledSheet_Color.png", "ProfiledSheet_NormalGL.png", "", 1 / 0.76, smoothness, strength, metallic)


def materials():
    concrete = lambda slot, tint, tile=0.42, s=0.2: surface(slot, tint, CONCRETE + "_Color.jpg", CONCRETE + "_NormalGL.jpg",
                                                            "", tile, s, 0.55)
    return {
        "PrecastPanel": concrete("PrecastPanel", "#C2BDB2", 0.36),
        "PanelJoint": concrete("PanelJoint", "#5E5A53"),
        "DockConcrete": concrete("DockConcrete", "#BBB6AB"),
        "Concrete": concrete("Concrete", "#B8B3A8"),
        "WheelStopConcrete": concrete("WheelStopConcrete", "#C6C1B6", 0.9),
        "DriveConcrete": concrete("DriveConcrete", "#C9C4B8", 0.4),
        # Round 6: a narrower spread so the hardstand reads as one weathered slab field, not a checkerboard.
        "SlabConcreteA": concrete("SlabConcreteA", "#C6C2B8", 0.42),
        "SlabConcreteB": concrete("SlabConcreteB", "#C1BDB2", 0.42),
        "SlabConcreteC": concrete("SlabConcreteC", "#BBB7AC", 0.42),
        "SlabConcreteStained": concrete("SlabConcreteStained", "#A39E94", 0.42, 0.26),
        "SlabJoint": concrete("SlabJoint", "#3E3C38"),
        "Cladding": sheet("Cladding", "#E6E3D8", 0.42, 0.25),
        "CladdingDark": sheet("CladdingDark", "#6E716B", 0.42, 0.25),
        "Zincalume": sheet("Zincalume", "#C6C9C7", 0.5, 0.6, 0.8),
        "RoofSheet": sheet("RoofSheet", "#585C5C", 0.4, 0.25, 0.8),
        "RollerDoor": paint("RollerDoor", "#A7ABAB", 0.4, 0.3, STEEL_RIBS, 0.65, 1.15),
        "Flashing": paint("Flashing", "#D1CFC6", 0.45, 0.25),
        "FlashingDark": paint("FlashingDark", "#575A55", 0.45, 0.25),
        "Gutter": paint("Gutter", "#D4D2C9", 0.45, 0.25),
        "GutterDark": paint("GutterDark", "#555852", 0.45, 0.25),
        "DoorFrame": paint("DoorFrame", "#8E9292", 0.4, 0.5),
        "PersonnelDoor": paint("PersonnelDoor", "#B4B7B3", 0.45, 0.2),
        "Louvre": paint("Louvre", "#9DA1A0", 0.4, 0.5, STEEL_RIBS, 0.9, 2.2),
        "Galvanised": paint("Galvanised", "#A3A7A7", 0.48, 0.6),
        "ConduitGrey": paint("ConduitGrey", "#8F918C", 0.35, 0.0),
        "SwitchboardPaint": paint("SwitchboardPaint", "#C9C4B3", 0.42, 0.2),
        "Condenser": paint("Condenser", "#D9D7CF", 0.45, 0.15),
        "GasPipe": surface("GasPipe", "#FFFFFF", "SafetyYellow_Color.png", "", "", 1.0, 0.35, 0.5, 0.2),
        "FireMain": paint("FireMain", "#A3301F", 0.42, 0.2),
        "BollardCap": paint("BollardCap", "#D8A21E", 0.35, 0.2),
        "SafetyYellow": surface("SafetyYellow", "#FFFFFF", "SafetyYellow_Color.png", "", "", 1.0, 0.32, 0.5, 0.2),
        "Reflector": surface("Reflector", "#C9C9C3", "", "", "", 1.0, 0.75, 0.5, 0.3),
        "SteelNosing": polyhaven("SteelNosing", IRON, "1k", "#8D8A84", 1.0, 0.35, 0.6, 0.6),
        "CheckerPlate": polyhaven("CheckerPlate", IRON, "1k", "#A19F99", 1.2, 0.4, 0.9, 0.65),
        "CastIron": polyhaven("CastIron", IRON, "1k", "#6E6860", 1.6, 0.28, 0.8, 0.5),
        "Grate": polyhaven("Grate", IRON, "1k", "#9B9C98", 2.0, 0.42, 0.5, 0.6),
        "DrainSilt": ambient("DrainSilt", SOIL, "#6F6356", 0.8, 0.12),
        "Rubber": surface("Rubber", "#2E2E2D", CONCRETE + "_Color.jpg", CONCRETE + "_NormalGL.jpg", "", 1.6, 0.18, 0.35),
        "LedHousing": paint("LedHousing", "#5B5E5F", 0.4, 0.5),
        "LedLens": surface("LedLens", "#DDE4E6", "", "", "", 1.0, 0.85, 0.5, 0.1),
        "Render": surface("Render", "#E2D9C8", PLASTER + "_Color.jpg", PLASTER + "_NormalGL.jpg", "", 0.5, 0.18, 0.5),
        "FaceBrick": surface("FaceBrick", "#C7A386", BRICK + "_Color.jpg", BRICK + "_NormalGL.jpg", "", 1 / 2.4, 0.2, 0.8),
        "Aluminium": paint("Aluminium", "#B9BBB8", 0.55, 0.7),
        "Glass": surface("Glass", "#1D2427", "", "", "", 1.0, 0.92, 0.5, 0.35),
        # Matte, non-metallic: URP's transparent blend keeps specular over the holes, which veiled the fence in sky reflection.
        "ChainLink": surface("ChainLink", "#C7CBCB", "ChainLink_Color.png", "", "", 2.5, 0.0, 0.5, 0.0, opacity=0.99),
        "PostWhite": surface("PostWhite", "#E7E5DE", PLASTER + "_Color.jpg", "", "", 1.5, 0.35, 0.4),
        "PostBlack": surface("PostBlack", "#202120", "", "", "", 1.0, 0.3, 0.4),
        "RoadAsphalt": ambient("RoadAsphalt", ASPHALT, "#ABA79F", 0.42, 0.18, 0.75),
        "YardAsphalt": ambient("YardAsphalt", ASPHALT, "#BAB4A8", 0.45, 0.16, 0.7),
        "LinePaint": surface("LinePaint", "#ECE9DF", PLASTER + "_Color.jpg", "", "", 0.6, 0.32, 0.4),
        "YellowLine": surface("YellowLine", "#FFFFFF", "SafetyYellow_Color.png", "", "", 1.0, 0.3, 0.4),
    }


def pick(table, *names):
    return [table[name] for name in names]


# ---------------------------------------------------------------- layout

def build(folder):
    rng = random.Random(4417)
    M = materials()
    chainlink_texture(folder)
    safety_yellow_texture(folder)
    cladding_textures(folder)
    # Round 6 warmed the olive that read green in Unity (G/R 0.95); Round 7 pulled the overshoot back from desert orange
    # towards the concept's muted straw (rendered verge G/R 0.79, B/R 0.54).
    dry_regrade(GRASS + "_Color.jpg", folder, "DryGrass_Color.png", (0.33, 0.27, 0.18), (0.83, 0.68, 0.52), 0.10)
    container_paints(folder)
    dry_regrade(BLADE + "_diff_1k.jpg", folder, "DryBlade_Color.png", (0.30, 0.27, 0.15), (0.82, 0.74, 0.50), 0.25)

    ground_mesh(False).export(folder, "YardGround_lod0")
    ground_mesh(True).export(folder, "YardGround_lod1")
    ground_layers = [ambient("RedSoil", SOIL, "#B08868", 0.55, 0.12, 0.62),
                     surface("DryGrass", "#F4F0E6", "DryGrass_Color.png", GRASS + "_NormalGL.jpg", GRASS + "_Roughness.jpg",
                             0.72, 0.12, 0.55),
                     ambient("CrushedRock", GRAVEL, "#BCB4A6", 0.6, 0.2, 0.8)]
    for g in ground_layers:
        g.pop("roughness", None)
    parts = [part("Paddock, road reserve and site pad", "terrain", "YardGround_lod0.fbx", lod1="YardGround_lod1.fbx",
                  ground_layers=ground_layers,
                  source=ORIGINAL + "; ambientCG Ground054, Grass005 and Ground007 (CC0)", lod0_height=0.02)]

    builders = [("ArterialRoad", road, "terrain", (0, 0, 0), 0, ("RoadAsphalt", "LinePaint"), "Arterial road, sealed shoulders and lines"),
                ("YardPaving", yard_paving, "terrain", (0, 0, 0), 0,
                 ("DriveConcrete", "YardAsphalt", "LinePaint", "YellowLine", "SlabJoint", "SlabConcreteA", "SlabConcreteB",
                  "SlabConcreteC", "SlabConcreteStained"), "Driveway, yard asphalt and jointed concrete hardstand"),
                ("Warehouse", warehouse, "landmark", (0, 0, 6.0), 0,
                 ("PrecastPanel", "Cladding", "Flashing", "Zincalume", "Gutter", "DoorFrame", "PanelJoint", "RollerDoor",
                  "PersonnelDoor", "Louvre", "DockConcrete", "SteelNosing", "SafetyYellow", "CheckerPlate", "Rubber",
                  "Galvanised"), "Warehouse with raised loading dock, roller doors and awning"),
                ("Workshop", workshop, "landmark", (46.0, 0, 10.0), 0,
                 ("PrecastPanel", "CladdingDark", "FlashingDark", "Zincalume", "GutterDark", "DoorFrame", "PanelJoint",
                  "RollerDoor", "PersonnelDoor", "Glass", "DockConcrete"), "Workshop shed"),
                ("SiteOffice", office, "landmark", (-20.0, 0, 14.6), 0,
                 ("FaceBrick", "Render", "Flashing", "RoofSheet", "Gutter", "Aluminium", "Glass", "DockConcrete", "Condenser",
                  "Louvre"), "Site office")]
    for name, make, role, position, yaw, slots, label in builders:
        make(False).export(folder, f"{name}_lod0")
        make(True).export(folder, f"{name}_lod1")
        parts.append(part(label, role, f"{name}_lod0.fbx", lod1=f"{name}_lod1.fbx", position=position, yaw=yaw,
                          materials=pick(M, *slots), lod0_height=0.04 if role == "terrain" else 0.06))

    fence_runs = [(FENCE_X, SITE[2] + 0.6, FENCE_X, GATE[0] - 0.2), (FENCE_X, GATE[1] + 0.2, FENCE_X, SITE[3] - 0.6),
                  (FENCE_X, SITE[2] + 0.6, SITE[1] - 0.6, SITE[2] + 0.6), (SITE[1] - 0.6, SITE[2] + 0.6, SITE[1] - 0.6, SITE[3] - 0.6),
                  (SITE[1] - 0.6, SITE[3] - 0.6, FENCE_X, SITE[3] - 0.6)]
    chain_fence(fence_runs, False).export(folder, "BoundaryFence_lod0")
    chain_fence(fence_runs, True).export(folder, "BoundaryFence_lod1")
    parts.append(part("Chain-link boundary fence with barbed strands", "context", "BoundaryFence_lod0.fbx",
                      lod1="BoundaryFence_lod1.fbx", materials=pick(M, "Galvanised", "Concrete", "ChainLink"), lod0_height=0.05))
    sliding_gate(False).export(folder, "SlidingGate_lod0")
    sliding_gate(True).export(folder, "SlidingGate_lod1")
    parts.append(part("Open cantilever sliding gate", "landmark", "SlidingGate_lod0.fbx", lod1="SlidingGate_lod1.fbx",
                      position=(FENCE_X + 0.45, PAD, GATE[1] + 0.1), yaw=-90, materials=pick(M, "Galvanised", "ChainLink")))

    props = {"PipeBollard": (bollard, ("SafetyYellow", "BollardCap", "Concrete", "Reflector")),
             "WheelStop": (wheel_stop, ("WheelStopConcrete", "SafetyYellow", "Galvanised")),
             "YardLightPole": (light_pole, ("Galvanised", "Concrete", "LedHousing", "LedLens")),
             "Switchboard": (switchboard, ("Concrete", "SwitchboardPaint", "Louvre", "Galvanised", "SafetyYellow", "ConduitGrey")),
             "WallPipeRun": (wall_pipes, ("Galvanised", "GasPipe", "FireMain", "Concrete")),
             "TrenchGrate": (trench_grate, ("Concrete", "DrainSilt", "Grate")),
             "PitGrate": (pit_lid, ("Concrete", "Grate", "DrainSilt")),
             "AccessCover": (lambda low: pit_lid(low, True), ("Concrete", "CastIron")),
             "RoofVentilator": (roof_vent, ("Flashing", "Zincalume", "Galvanised")),
             "GuidePost": (guide_post, ("PostWhite", "PostBlack", "Reflector"))}
    for name, (make, _) in props.items():
        make(False).export(folder, f"{name}_lod0")
        make(True).export(folder, f"{name}_lod1")

    def prop(name, label, position, yaw=0.0, role="landmark", scale=1.0):
        parts.append(part(label, role, f"{name}_lod0.fbx", lod1=f"{name}_lod1.fbx", position=position, yaw=yaw,
                          scale=scale, materials=pick(M, *props[name][1])))

    top = PAD + 0.05
    for i, (x, z) in enumerate(((1.5, 2.3), (33.5, 2.3), (35.6, 2.6), (-0.9, 9.0), (-0.9, 11.4), (-4.4, -6.4),
                                (19.6, -21.4), (47.6, -6.4), (-17.6, 13.2), (-12.4, 13.2), (44.6, 7.6), (51.4, 7.6))):
        prop("PipeBollard", f"Pipe bollard {i + 1}", (x, top if x > -2 else PAD + 0.03, z), rng.uniform(0, 360))
    for i in range(6):
        prop("WheelStop", f"Wheel stop {i + 1}", (-20.3 + 2.6 * i, PAD + 0.03, 12.6), rng.uniform(-2, 2))
    for i, (x, z, yaw) in enumerate(((-4.0, -6.0, 20), (20.0, -21.0, 0), (48.0, -6.0, -25), (-14.0, 2.0, 40))):
        prop("YardLightPole", f"Yard light pole {i + 1}", (x, top if x > -2 else PAD + 0.03, z), yaw + 180)
    prop("Switchboard", "Main switchboard", (-0.02, PAD, 10.2), 90)
    prop("WallPipeRun", "Gas and fire water pipes", (-0.02, 0.0 + PAD - 0.3, 25.0), 90)
    for i, x in enumerate((3.0, 9.0, 15.0, 21.0, 27.0)):
        prop("TrenchGrate", f"Dock apron trench drain {i + 1}", (x, top + 0.004, 1.85), 0)
    for i, (x, z) in enumerate(((10.0, -10.0), (40.0, -10.0), (-10.0, -4.0), (-16.0, 8.0))):
        prop("PitGrate", f"Stormwater pit {i + 1}", (x, (top if x > -2 else PAD + 0.03) + 0.002, z))
    prop("AccessCover", "Sewer access cover", (26.0, top + 0.002, -16.0))
    ridge = 8.6 + 12.0 * math.tan(math.radians(5.0))
    for i, x in enumerate((6.0, 14.0, 22.0, 30.0, 38.0)):
        z = 6.0 + 12.0 + (1.8 if i % 2 else -1.8)
        y = ridge - 1.8 * math.tan(math.radians(5.0)) + 0.06
        prop("RoofVentilator", f"Turbine roof ventilator {i + 1}", (x, y, z), rng.uniform(0, 360))
    z = -160.0
    while z < 190.0:
        for side, yaw in ((-1, 0), (1, 180)):
            if side > 0 and GATE[0] - 4 < z < GATE[1] + 4:
                continue
            x = XR + side * 5.75
            prop("GuidePost", f"Guide post {len(parts)}", (x, height_at(x, z), z + side * 6.0), yaw, "context")
        z += 24.0

    def shared(name, family, slug, position, yaw=0.0, role="landmark", scale=1.0, lod=True, materials=()):
        base = f"{MODELS}/{family}/{slug}"
        parts.append(part(name, role, base + ("_lod0.fbx" if lod else ".fbx"), lod1=base + "_lod1.fbx" if lod else "",
                          position=position, yaw=yaw, scale=scale, materials=materials,
                          source=f"DS-011 shared model {family}"))

    # Pallets and stock along the dock and in the storage bay
    stacks = [(8.4, -1.8, 3), (10.0, -1.6, 1), (19.3, -2.4, 5), (29.6, -1.9, 2), (24.0, -9.0, 4), (25.4, -9.2, 2),
              (24.2, -10.6, 6), (36.0, -27.0, 3), (37.5, -27.2, 5), (39.0, -27.0, 1)]
    for i, (x, z, count) in enumerate(stacks):
        yaw = rng.uniform(-6, 6) + (90 if i % 3 == 0 else 0)
        for k in range(count):
            slug = "pallet_worn_chipped" if (i + k) % 3 == 0 else "pallet_standard_intact"
            shared(f"Pallet {i + 1}.{k + 1}", "CNT/cnt_supply_pallet", slug,
                   (x + rng.uniform(-0.04, 0.04), top + 0.145 * k, z + rng.uniform(-0.04, 0.04)), yaw + rng.uniform(-2, 2))
    for i, (x, z, slug, on) in enumerate(((10.0, -1.6, "framed_xbrace_1m", 1), (12.2, -2.2, "plank_closed_1m", 0),
                                          (29.6, -1.9, "long_crate_15x05m", 2), (25.4, -9.2, "plank_closed_1m", 2),
                                          (55.0, 7.4, "framed_xbrace_1m", 0), (56.3, 7.6, "lid_open_1m", 0))):
        shared(f"Timber crate {i + 1}", "CNT/cnt_wood_crate", slug, (x, top + 0.145 * on, z), rng.uniform(-8, 8), lod=False)
    for i, (x, z) in enumerate(((58.2, 6.8), (58.9, 6.9), (58.5, 6.2), (59.2, 6.3), (57.8, 7.5))):
        shared(f"Steel drum {i + 1}", "CNT/cnt_steel_drum", "ribbed_200L_upright", (x, top - 0.05, z), rng.uniform(0, 360))
    shared("Tipped steel drum", "CNT/cnt_steel_drum", "tipped_drum", (60.6, top - 0.05, 5.6), 63)
    # Round 6: the shared atlas is blue; the concept's stack is oxide, red and green, so each box gets a repainted map.
    paints = ("ContainerOxide", "ContainerGreen", "ContainerRed", "ContainerRed")
    for i, (x, z, y) in enumerate(((25.0, -31.0, 0.0), (32.5, -31.0, 0.0), (40.0, -30.6, 0.0), (25.2, -31.0, 2.59))):
        paint = [surface("DS011_Baked_shipping_container", "#FFFFFF", f"{paints[i]}_Color.png", CONTAINER + "_nor_gl_2k.jpg",
                         "", 1.0, 0.15, 1.0)]
        shared(f"20 ft container {i + 1}", "CNT/cnt_metal_cargo_container", "iso_20ft_closed",
               (x, PAD + 0.01 + y, z), rng.uniform(-1.5, 1.5) + (180 if i % 2 else 0), materials=paint)
    for i, x in enumerate((21.0, 23.2, 45.0, 47.2)):
        shared(f"Concrete barrier {i + 1}", "STR/str_metal_barricade", "damaged_chipped_barrier", (x, top - 0.05, -23.4), rng.uniform(-3, 3))
    shared("Fire main isolation valve", "MAC/mac_pipe_module", "valve_wheel_unit", (-1.2, top - 0.05, 13.6), 90)
    for i, z in enumerate(span(-130, 185, 45.0)):  # phased so no pole stands in the frontage view
        x = XR + 8.6
        shared(f"Power pole {i + 1}", "STR/str_utility_pole", "wooden_power_pole", (x, height_at(x, z), z), rng.uniform(-4, 4), "context")

    # Eucalypts in the paddocks and along the road reserve, reusing the bank tree.
    trees = []
    while len(trees) < 46:
        x, z = rng.uniform(-170, 175), rng.uniform(-150, 180)
        if -50 < x < 75 and -46 < z < 50:
            continue
        if abs(x - XR) < 14:
            continue
        trees.append((x, z, rng.uniform(1.35, 2.1)))  # Round 6: concept eucalypts are 12-16 m, not 8-10 m
    for z in span(-120, 150, 19.0):
        x = XR - 12.5 + rng.uniform(-1.5, 1.5)
        trees.append((x, z + rng.uniform(-4, 4), rng.uniform(1.0, 1.45)))
    rc.bank_trees(parts, height_at, trees, rng)
    for p in parts:  # Round 4: paddock trees drop to LOD1 sooner (about 35 m for an 8 m crown) to pay for the extra cover
        if p["name"].startswith("Woodland edge"):
            p["lod0ScreenHeight"] = 0.22

    # Dry grass on the verge, the swale banks, along the fence and the pad batters.
    slugs = ("nat_grass_tussock__trailside_short_tuft", "nat_grass_tussock__seeded_tall_grass",
             "nat_grass_tussock__lush_meadow_clump")
    dry_blades = [surface(slot, tint, "DryBlade_Color.png", BLADE + "_nor_gl_1k.jpg", BLADE + "_rough_1k.jpg", 1.0, 0.2, 0.5)
                  for slot, tint in (("Mat_Grass_LushBlade", "#E4DDC6"), ("Mat_Grass_SeededOchre", "#F2E3BE"))]
    tufts = []
    while len(tufts) < 230:
        kind = rng.random()
        if kind < 0.55:
            x, z = rng.uniform(XR + 5.8, FENCE_X - 0.4), rng.uniform(-70, 60)
            if GATE[0] - 1.6 < z < GATE[1] + 1.6:
                continue
        elif kind < 0.75:
            x, z = rng.uniform(XR - 11, XR - 5.8), rng.uniform(-70, 60)
        elif kind < 0.9:
            x, z = FENCE_X + rng.uniform(0.15, 1.1), rng.uniform(SITE[2] + 1, SITE[3] - 1)
            if GATE[0] - 1 < z < GATE[1] + 10.5:
                continue
        else:
            x, z = rng.uniform(-24, 66), SITE[2] + rng.uniform(-3.2, 1.2)
        tufts.append((x, z))
    # Round 4: denser tussocks where the walk starts on the frontage verge. (140 more on the batters outside the
    # boundary raised the overview cover by only 0.003, within noise, and were taken out in round 5.)
    while len(tufts) < 230 + 60:
        x, z = rng.uniform(XR + 5.8, FENCE_X - 0.4), rng.uniform(-44, -19)
        if not GATE[0] - 1.6 < z < GATE[1] + 1.6:
            tufts.append((x, z))
    for i, (x, z) in enumerate(tufts):
        slug = slugs[0] if i % 5 < 3 else slugs[1 if i % 5 == 3 else 2]
        rc.shared_rocks.__globals__  # keep the shared helper reachable for readers
        parts.append(part(f"Dry verge grass {i + 1}", "cover", f"{MODELS}/NAT/nat_grass_tussock/{slug}_lod0.fbx",
                          lod1=f"{MODELS}/NAT/nat_grass_tussock/{slug}_lod1.fbx",
                          position=(x, height_at(x, z) if not inside_pad(x, z, -0.2) else PAD - 0.02, z),
                          yaw=rng.uniform(0, 360), scale=rng.uniform(0.75, 1.45), materials=dry_blades,
                          source="DS-011 shared model NAT/nat_grass_tussock; blades re-graded to DryBlade_Color.png"))
    # Gravel and broken concrete gathered against the fence and in the swale.
    for i in range(14):
        x, z = rng.uniform(-31.0, -29.0), rng.uniform(-60, 50)
        if GATE[0] - 2 < z < GATE[1] + 2:
            continue
        parts.append(part(f"Swale gravel {i + 1}", "cluster", f"{MODELS}/NAT/nat_pebble_cluster/" +
                          ("nat_pebble_cluster__sparse_angular_gravel_lod0.fbx"),
                          lod1=f"{MODELS}/NAT/nat_pebble_cluster/nat_pebble_cluster__sparse_angular_gravel_lod1.fbx",
                          position=(x, height_at(x, z) - 0.03, z), yaw=rng.uniform(0, 360), scale=rng.uniform(0.8, 1.3),
                          source="DS-011 shared model NAT/nat_pebble_cluster"))

    walk = [(XR + 5.1, -30.0), (XR + 5.1, -13.0), (-24.0, -11.0), (-8.0, -11.0), (-2.0, -3.0), (16.0, -1.0),
            (34.0, -1.0), (44.0, -6.0)]
    ground_eye = (XR + 5.6, height_at(XR + 5.6, -30.0) + 1.63, -30.0)
    views = [view("ground", ground_eye, (2.0, 2.4, -2.0), 55), view("overview", (-62, 31, -60), (14, 0, 4), 55)]
    rc.layout(folder, "地方都市周縁の倉庫・作業ヤードと幹線道路の境界",
              "https://commons.wikimedia.org/wiki/File:Coates_Hire,_Crestmead_Industrial_Estate,_2014.JPG", walk, views, parts)
    source_manifests(folder, parts)
    write_json(folder / "texture-source.json", {"sets": [
        dict(files=["ChainLink_Color.png"], origin="generated", generator="scripts/build-urban-industrial-yard.py",
             license="project", author="VastCore", tileMetres=0.4,
             notes="50 mm diamond chain-link, 8 x 8 diamonds per 0.4 m tile; RGB galvanised wire, A wire coverage for the cut-out fence fabric."),
        dict(files=["SafetyYellow_Color.png"], origin="generated", generator="scripts/build-urban-industrial-yard.py",
             license="project", author="VastCore; base photo Poly Haven forged_weathered_iron (CC0)",
             source="https://polyhaven.com/a/forged_weathered_iron", tileMetres=1.0,
             notes="Worn safety-yellow paint over the existing CC0 forged iron photo: chips show the iron, grime streaks and a dirty foot."),
        dict(files=["ProfiledSheet_Color.png", "ProfiledSheet_NormalGL.png"], origin="generated",
             generator="scripts/build-urban-industrial-yard.py", license="project", author="VastCore", tileMetres=0.76,
             notes="Trapezoidal steel sheet, 190 mm rib pitch and 29 mm ribs: neutral colour with baked rib cavities, GL normal map."),
        dict(files=[f"{name}_Color.png" for name in CONTAINER_PAINTS], origin="generated",
             generator="scripts/build-urban-industrial-yard.py", license="CC0-1.0", author="VastCore; base atlas Grab3D (CC0)",
             source="https://grab3d.com/models/city/shipping-container-proz/", tileMetres=6.06,
             notes="The shared container atlas at half resolution with its blue panels repainted oxide, red and green (luminance kept); UV atlas of one 6.06 m box."),
        dict(files=["DryGrass_Color.png"], origin="generated", generator="scripts/build-urban-industrial-yard.py",
             license="project", author="VastCore; base photo ambientCG Grass005 (CC0)", source="https://ambientcg.com/view?id=Grass005",
             tileMetres=round(1 / 0.72, 3), notes="Grass005 re-graded from lawn green to the dry straw-olive of a regional road verge."),
        dict(files=["DryBlade_Color.png"], origin="generated", generator="scripts/build-urban-industrial-yard.py",
             license="project", author="VastCore; base map GameProjects meadow_foliage_blade (CC0)",
             source="Assets/Art/Textures/NAT/meadow_foliage_blade", tileMetres=0.8,
             notes="Shared tussock blade map re-graded to dry straw for the verge tussocks."),
    ]})
    return parts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    options.output.mkdir(parents=True, exist_ok=True)
    parts = build(options.output)
    print(f"UrbanIndustrialYard: {len(parts)} parts", flush=True)


if __name__ == "__main__":
    main()
