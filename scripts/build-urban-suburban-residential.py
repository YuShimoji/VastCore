"""Author Urban Suburban Residential FBXs and layout in Blender 5.2.

blender -b --python scripts/build-urban-suburban-residential.py -- [--output <folder>]
Rebuild the Unity prefab from layout.json with Environment Packages / Rebuild Selected Package Prefab.
"""

import argparse
import math
import random
import runpy
import sys
from pathlib import Path

from mathutils import Vector


# Use the same metre-space FBX conversion and layout format as the other packages.
common = runpy.run_path(str(Path(__file__).with_name("build-rural-coastal.py")))
Mesh = common["Mesh"]
layout = common["layout"]
part = common["part"]
view = common["view"]
surface = common["surface"]
ambient = common["ambient"]
polyhaven = common["polyhaven"]
sweep = common["ring_tube"]
noise_at = common["noise_at"]
smooth = common["smooth"]
lerp = common["lerp"]

ROOT = Path(__file__).resolve().parents[1]
PACKAGE = ROOT / "Assets/Art/EnvironmentPackages/UrbanSuburbanResidential"
ORIGINAL = "VastCore original mesh; Blender 5.2, scripts/build-urban-suburban-residential.py"
REFERENCES = "https://wagga.nsw.gov.au/imagesfiles/documents/building-and-development/heritage-study/Wagga-Wagga-HS_Final-Report_Vol_1.pdf"
MODERN = "Assets/Art/ModernCity/Textures"
PORTABLE = f"{MODERN}/Portable"
CONCRETE = f"{MODERN}/Storefront/Concrete034_1K-JPG"
LOAM = "Assets/Art/Textures/NAT/grassland_loam_soil/Ground009_1K-JPG"
TURF = "Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG"
WOODLAND = "Assets/Resources/RegionMap3D"
WOOD = f"{WOODLAND}/Woodland"
BARK = f"{WOOD}/bark_brown_02"
IRON = "Assets/Art/Textures/CNT/forged_weathered_iron/forged_weathered_iron"
FENCE = "Assets/Art/Models/STR/str_wooden_fence/str_wooden_fence__rail_2bar_intact"
TREE_PREFAB = f"Assets/Resources/RegionMap3D/StreetTrees/StreetTreeJacaranda.prefab"

COLOURS = {
    "Brick": surface("Brick", "#CEB1A1", f"{PORTABLE}/Bricks102_Color.jpg", tile=0.4, smoothness=0.13),
    "WarmBrick": surface("WarmBrick", "#B78369", f"{PORTABLE}/Bricks102_Color.jpg", tile=0.53, smoothness=0.13),
    "Mortar": ambient("Mortar", CONCRETE, "#AA9480", 1.60, 0.13, 0.42, has_roughness=False),
    "OchreBrick": ambient("OchreBrick", CONCRETE, "#A6553B", 1.52, 0.15, 0.51, has_roughness=False),
    "RedBrick": ambient("RedBrick", CONCRETE, "#A15D49", 1.52, 0.15, 0.54, has_roughness=False),
    "OxideBrick": ambient("OxideBrick", CONCRETE, "#814032", 1.52, 0.14, 0.48, has_roughness=False),
    "Siding": surface("Siding", "#A9B4A0", f"{PORTABLE}/RawPlankWall_Color.jpg",
                      f"{PORTABLE}/RawPlankWall_NormalGL.jpg", tile=0.50, smoothness=0.28, strength=0.34),
    "Trim": ambient("Trim", CONCRETE, "#E7DBBC", 0.70, 0.27, 0.25, has_roughness=False),
    "Paint": ambient("Paint", CONCRETE, "#D4CCBC", 0.76, 0.18, 0.38, has_roughness=False),
    "Clay": ambient("Clay", CONCRETE, "#9C6050", 0.81, 0.16, 0.65, has_roughness=False),
    "ClayOld": ambient("ClayOld", CONCRETE, "#8A5143", 0.81, 0.16, 0.65, has_roughness=False),
    "ClayLight": ambient("ClayLight", CONCRETE, "#AD7259", 0.81, 0.17, 0.65, has_roughness=False),
    "RoofSteel": ambient("RoofSteel", CONCRETE, "#75847C", 0.89, 0.35, 0.22, has_roughness=False),
    "RoofSlate": ambient("RoofSlate", CONCRETE, "#585954", 0.89, 0.31, 0.26, has_roughness=False),
    "Porch": ambient("Porch", CONCRETE, "#B6AA94", 0.55, 0.17, 0.62, has_roughness=False),
    "Walk": ambient("Walk", CONCRETE, "#C0B9A9", 0.46, 0.16, 0.50, has_roughness=False),
    "Drive": ambient("Drive", CONCRETE, "#A99E8D", 0.55, 0.16, 0.58, has_roughness=False),
    "Kerb": ambient("Kerb", CONCRETE, "#B3AA96", 0.66, 0.17, 0.54, has_roughness=False),
    "Joint": ambient("Joint", CONCRETE, "#777361", 0.66, 0.13, 0.55, has_roughness=False),
    "ParkWalk": ambient("ParkWalk", CONCRETE, "#C7B9A1", 0.52, 0.16, 0.48, has_roughness=False),
    "Asphalt": surface("Asphalt", "#858178", f"{PORTABLE}/Asphalt010_Color.jpg",
                       f"{CONCRETE}_NormalGL.jpg", tile=0.25, smoothness=0.1, strength=0.22),
    "Gutter": surface("Gutter", "#71695D", f"{PORTABLE}/Asphalt010_Color.jpg",
                      f"{CONCRETE}_NormalGL.jpg", tile=0.25, smoothness=0.10, strength=0.28),
    "DarkWood": surface("DarkWood", "#615951", f"{PORTABLE}/RawPlankWall_Color.jpg",
                        f"{PORTABLE}/RawPlankWall_NormalGL.jpg", tile=0.52, smoothness=0.17, strength=0.53),
    "Cedar": surface("Cedar", "#9D8B77", f"{PORTABLE}/RawPlankWall_Color.jpg",
                     f"{PORTABLE}/RawPlankWall_NormalGL.jpg", tile=0.52, smoothness=0.22, strength=0.57),
    "PaleWood": surface("PaleWood", "#82766A", f"{PORTABLE}/RawPlankWall_Color.jpg",
                        f"{PORTABLE}/RawPlankWall_NormalGL.jpg", tile=0.52, smoothness=0.17, strength=0.46),
    "Iron": polyhaven("Iron", IRON, "1k", "#70746C", 0.8, 0.33, 0.48, metallic=0.60),
    "PaintedGreen": ambient("PaintedGreen", CONCRETE, "#56614C", 0.86, 0.30, 0.14, has_roughness=False),
    "Rubber": ambient("Rubber", CONCRETE, "#4E4B45", 0.65, 0.1, 0.25, has_roughness=False),
    "Glass": surface("Glass", "#526261", smoothness=0.47, metallic=0.12),
    "GlassLit": surface("GlassLit", "#728078", smoothness=0.50, metallic=0.16),
    "Recess": ambient("Recess", CONCRETE, "#49443C", 0.69, 0.12, 0.45, has_roughness=False),
    "Porcelain": surface("Porcelain", "#E6D5A6", smoothness=0.28),
    "TreeBark": polyhaven("TreeBark", BARK, "1k", "#D0CAAB", 0.83, 0.15, 0.48),
    "TreeLeaves": dict(surface("TreeLeaves", "#BCC693", f"{WOODLAND}/WoodlandFoliage.png"), cutoff=0.39),
    "Understory": dict(surface("Understory", "#C1C994", f"{WOODLAND}/WoodlandFoliage.png"), cutoff=0.42),
    "Grasses": dict(surface("Grasses", "#D8D3A4", f"{WOODLAND}/MeadowClumps.png"), cutoff=0.36),
    "DistantLeaves": dict(surface("DistantLeaves", "#89957D", f"{WOODLAND}/WoodlandFoliage.png"), cutoff=0.40),
    "DryLeaf": polyhaven("DryLeaf", f"{WOOD}/forest_floor", "1k", "#B89D70", 2.75, 0.12, 0.45),
    "OldLeaf": polyhaven("OldLeaf", f"{WOOD}/forest_floor", "1k", "#A58360", 2.75, 0.10, 0.49),
}
GROUND = [
    ambient("Garden soil", LOAM, "#9D8B70", 0.58, 0.15, 0.73),
    ambient("Turf", TURF, "#C8BE99", 0.63, 0.12, 0.85),
    polyhaven("Mulch", f"{WOOD}/forest_floor", "1k", "#A79579", 0.63, 0.12, 0.72),
]


def quad(mesh, points, material, *, upward=False, uv=None):
    points = tuple(points)
    if upward:
        a, b, c = map(Vector, points[:3])
        if (b - a).cross(c - a).y < 0:
            points = points[::-1]
            if uv is not None:
                uv = uv[::-1]
    mesh.face([mesh.vertex(p) for p in points], material, uv)


def block(mesh, x0, y0, z0, x1, y1, z1, material, bevel=0.0):
    """Rectangular joinery with optional clipped corners and profiled top."""
    bevel = min(bevel, (x1 - x0) * .24, (z1 - z0) * .24, (y1 - y0) * .24)
    outline = (
        (x0 + bevel, z0), (x1 - bevel, z0), (x1, z0 + bevel), (x1, z1 - bevel),
        (x1 - bevel, z1), (x0 + bevel, z1), (x0, z1 - bevel), (x0, z0 + bevel),
    ) if bevel else ((x0, z0), (x1, z0), (x1, z1), (x0, z1))
    bottom = [mesh.vertex((x, y0, z)) for x, z in outline]
    shoulder_y = y1 - bevel
    shoulder = [mesh.vertex((x, shoulder_y, z)) for x, z in outline]
    if bevel:
        center_x, center_z = (x0+x1)*.5, (z0+z1)*.5
        top = [mesh.vertex((lerp(x, center_x, 0.08), y1, lerp(z, center_z, 0.08))) for x, z in outline]
    else:
        top = shoulder
    for i in range(len(outline)):
        following = (i + 1) % len(outline)
        mesh.face((bottom[i], shoulder[i], shoulder[following], bottom[following]), material)
        if bevel:
            mesh.face((shoulder[i], top[i], top[following], shoulder[following]), material)
    mesh.face(tuple(reversed(top)), material)
    mesh.face(bottom, material)


def cylinder(mesh, centers, radii, sides, material):
    sweep(mesh, [Vector(p) for p in centers], radii, sides, material)


def facade(mesh, a, b, bottom, top, material, openings, boards, masonry=False):
    """Lay out wall bays and recesses in metres along one face."""
    width = math.dist(a, b)
    dx, dz = (b[0] - a[0])/width, (b[1] - a[1])/width

    def point(t, y, projection=0):
        return (a[0] + dx*t + dz*projection, y, a[1] + dz*t - dx*projection)

    def panel(left, low, right, high, mat, d0=0, d1=None):
        d1 = d0 if d1 is None else d1
        quad(mesh, (point(left, low, d0), point(left, high, d1),
                    point(right, high, d1), point(right, low, d0)), mat,
             uv=((left, low), (left, high), (right, high), (right, low)))

    xc = sorted({0, width, *(v for x0, x1, _, _, _ in openings for v in (x0, x1))})
    yc = {bottom, top, *(v for _, _, y0, y1, _ in openings for v in (y0, y1))}
    if boards:
        yc.update(bottom + i*.175 for i in range(1, math.ceil((top-bottom)/.175)))
    yc = sorted(yc)
    for left, right in zip(xc, xc[1:]):
        for low, high in zip(yc, yc[1:]):
            if any(x0 <= left and right <= x1 and y0 <= low and high <= y1
                   for x0, x1, y0, y1, _ in openings):
                continue
            panel(left, low, right, high, "Mortar" if masonry else material, .018 if boards else 0, 0)
            if masonry:
                # Real staggered mortar joints continue around every opening.
                for course in range(math.floor(low/.074), math.ceil(high/.074)):
                    y0, y1 = max(low,course*.074+.005), min(high,(course+1)*.074-.005)
                    if y1-y0 < .0005:
                        continue
                    stagger=(course%2)*.116
                    first=math.floor((left-stagger)/.232)
                    stop=math.ceil((right-stagger)/.232)
                    for col in range(first,stop):
                        l=max(left,col*.232+stagger+.004)
                        r=min(right,(col+1)*.232+stagger-.004)
                        if r-l < .001:
                            continue
                        tone=("RedBrick","RedBrick","OchreBrick","RedBrick","OxideBrick","OchreBrick","RedBrick")
                        panel(l,y0,r,y1,tone[(course*31+col*51)%len(tone)],.013,.011)
    for l, r, y0, y1, door in openings:
        recess = -0.165
        quad(mesh, (point(l,y1),point(l,y1,recess),point(l,y0,recess),point(l,y0)), material)
        quad(mesh, (point(r,y1,recess),point(r,y1),point(r,y0),point(r,y0,recess)), material)
        quad(mesh, (point(l, y0), point(r, y0), point(r, y0, recess), point(l, y0, recess)), "Porch", upward=True)
        quad(mesh, (point(l,y1),point(r,y1),point(r,y1,recess),point(l,y1,recess)), "Recess")
        panel(l, y0, r, y1, "DarkWood" if door else "Glass", recess)
        ledge = 0.085
        panel(l - .035, y0 - .053, r + .035, y0 + .028, "Trim", ledge)
        quad(mesh, (point(l-.035,y0+.028,ledge), point(r+.035,y0+.028,ledge),
                    point(r+.035,y0+.028,recess), point(l-.035,y0+.028,recess)), "Trim", upward=True)
        for p, q in ((l-.018, l+.072), (r-.072, r+.018)):
            panel(p, y0+.028, q, y1+.032, "Trim", .039)
        panel(l+.066, y1-.066, r-.066, y1+.034, "Trim", .041)
        if door:
            panel(l + .12, y1-.67, r-.12, y1-.16, "GlassLit", recess+.008)
            panel(r-.18, y0+.92, r-.09, y0+.956, "Porcelain", recess+.03)
            panel(l+.17, y0+.20, r-.15, y0+.72, "Cedar", recess+.011)
        else:
            mid = (l+r)*0.5
            panel(l+.084, y0+.082, mid-.019, y1-.071, "GlassLit", recess+.004)
            panel(mid-.025, y0+.025, mid+.025, y1-.025, "Trim", recess+.043)
            if boards or r-l > 1.3:
                panel(l+.063, y0+(y1-y0)*.59, r-.063, y0+(y1-y0)*.59+.039, "Trim", recess+.035)


def roof_plane(mesh, foot_a, foot_b, ridge_b, ridge_a, material, fine, seed):
    """Base roof skin plus overlapping clay courses or standing steel seams."""
    fa, fb, rb, ra = map(Vector, (foot_a, foot_b, ridge_b, ridge_a))

    def at(u, v, lift=0):
        p = fa.lerp(fb, u).lerp(ra.lerp(rb, u), v)
        return (p.x, p.y+lift, p.z)

    corners = [at(0,0), at(1,0), at(1,1), at(0,1)]
    if (ra-rb).length < 1e-5:
        corners.pop()
    quad(mesh, corners, material, upward=True)
    if not fine:
        return
    width = (fa-fb).length
    run = ((ra+rb-fb-fa)*.5).length
    if material == "Clay":
        rng = random.Random(seed)
        rows = math.ceil(run/.34)
        for row in range(rows):
            low, high = row/rows, (row+1)/rows
            count = max(1, math.ceil((fa.lerp(ra, low)-fb.lerp(rb, low)).length/.35))
            for col in range(count):
                u0, u1 = col/count, (col+0.984)/count
                tint = rng.choices(("Clay", "ClayOld", "ClayLight"), (9, 2, 2))[0]
                quad(mesh, (at(u0,low,.046), at(u1,low,.046), at(u1,high,.017), at(u0,high,.017)), tint, upward=True)
                quad(mesh, (at(u1,low,.002), at(u1,low,.046), at(u0,low,.046), at(u0,low,.002)), tint)
    else:
        count = max(2, math.ceil(width/.49))
        for i in range(1, count):
            u = i/count
            delta = min(.026 / width, .08)
            quad(mesh, (at(u-delta,0), at(u,0,.036), at(u,.995,.036), at(u-delta,.995)), material, upward=True)
            quad(mesh, (at(u,0,.036), at(u+delta,0), at(u+delta,.995), at(u,.995,.036)), material, upward=True)


def roof(mesh, x0, x1, z0, z1, eave, ridge, material, fine, *, hip=False, seed=0):
    mid = (x0+x1)*.5
    a,b,c,d = (x0,eave,z0),(x1,eave,z0),(x1,eave,z1),(x0,eave,z1)
    setback = min((x1-x0)*.33, (z1-z0)*.31) if hip else 0
    p,q = (mid,ridge,z0+setback),(mid,ridge,z1-setback)
    roof_plane(mesh,a,d,q,p,material,fine,seed)
    roof_plane(mesh,c,b,p,q,material,fine,seed+1)
    if hip:
        roof_plane(mesh,b,a,p,p,material,fine,seed+2)
        roof_plane(mesh,d,c,q,q,material,fine,seed+3)
    else:
        quad(mesh,(a,p,b),"Trim")
        quad(mesh,(c,q,d),"Trim")
        if fine:
            # Paint-grade gable boards and a louvred vent under the ridge.
            for x in [mid+.22*i for i in range(math.ceil((x0-mid)/.22),math.floor((x1-mid)/.22)+1)]:
                limit=eave+(ridge-eave)*(1-abs(x-mid)/((x1-x0)*.5))
                if limit > eave+.15:
                    block(mesh,x-.009,eave+.058,z0-.021,x+.009,limit-.09,z0+.002,"Paint")
            upper=eave+(ridge-eave)*.57
            block(mesh,mid-.36,upper-.25,z0-.026,mid+.36,upper+.25,z0+.001,"Recess",.01)
            for i in range(5):
                y=upper-.21+i*.084
                block(mesh,mid-.318,y,z0-.056,mid+.318,y+.036,z0-.020,"Trim",.007)
    gutter_runs = [(a,d),(c,b)] + ([(b,a),(d,c)] if hip else [])
    for start,end in gutter_runs:
        cylinder(mesh, (start, end), (.056,.056), 6 if fine else 4, "RoofSlate")
    fascia = [(a,d),(d,c),(c,b),(b,a)] if hip else [(a,d),(d,q),(q,c),(c,b),(b,p),(p,a)]
    for start,end in fascia:
        quad(mesh,(start,end,(end[0],end[1]-.17,end[2]),(start[0],start[1]-.17,start[2])),"Trim")
    # Close the underside from gable to gable, including a low, shaded veranda ceiling.
    soffit=eave-.15
    quad(mesh,((x0,soffit,z0),(x1,soffit,z0),(x1,soffit,z1),(x0,soffit,z1)),"Trim")
    cylinder(mesh,(p,q),(.087,.087),8 if fine else 4,material)


def house(kind, fine):
    """Three single-storey plans with different setbacks, openings and roof profiles."""
    mesh = Mesh()
    width, depth, eave, rise, facade_mat, roofing, hip = {
        "BrickBungalow": (9.9, 8.65, 3.03, 2.06, "Brick", "Clay", False),
        "WeatherboardCottage": (9.2, 8.30, 2.92, 1.77, "Siding", "RoofSteel", True),
        "StuccoCottage": (10.1, 8.55, 3.02, 1.66, "Paint", "RoofSlate", True),
    }[kind]
    w, d = width*.5, depth*.5
    block(mesh, -w-.028, -.22, -d-.028, w+.028, .29, d+.028, "Porch", .036)
    front = ((.82, 2.24, 1.07, 2.36, False), (3.18, 4.21, .29, 2.44, True),
             (5.82, width-.98, 1.04, 2.37, False))
    if kind == "WeatherboardCottage":
        front = ((.72, 3.03, 1.01, 2.39, False), (4.17, 5.11, .29, 2.39, True), (6.46, 8.21, 1.07, 2.33, False))
    if kind == "StuccoCottage":
        front = ((.92, 2.93, .89, 2.31, False), (4.42, 5.46, .29, 2.4, True), (6.56, 8.8, 1.07, 2.26, False))
    side = ((1.63, 2.94, 1.15, 2.28, False), (5.75, 7.2, 1.12, 2.31, False))
    back = ((1.08, 2.76, 1.0, 2.31, False), (width-3.2, width-1.14, .98, 2.24, False))
    boards = fine and facade_mat == "Siding"
    masonry=kind=="BrickBungalow" and fine
    facade(mesh, (-w,-d), (w,-d), .29, eave, facade_mat, front, boards, masonry)
    facade(mesh, (w,-d), (w,d), .29, eave, facade_mat, side, boards, masonry)
    facade(mesh, (w,d), (-w,d), .29, eave, facade_mat, back, boards, masonry)
    facade(mesh, (-w,d), (-w,-d), .29, eave, facade_mat, side, boards, masonry)
    roof(mesh, -w-.49, w+.49, -d-.50, d+.49, eave-.07, eave+rise, roofing, fine, hip=hip, seed=19)

    porch_x0, porch_x1 = (-w+.10, 1.38) if kind == "BrickBungalow" else (-1.26, 1.64)
    porch_front = -d - (1.78 if kind == "BrickBungalow" else 1.32)
    block(mesh,porch_x0,.025,porch_front+.09,porch_x1,.29,-d+.08,"Porch",.048)
    door_center = (front[1][0]+front[1][1])*.5-w
    block(mesh,door_center-.74,-.018,porch_front-.34,door_center+.74,.139,porch_front+.16,"Porch",.025)
    for x in (porch_x0+.17, porch_x1-.17):
        block(mesh,x-.16,.26,porch_front+.12,x+.16,.79,porch_front+.44,facade_mat,.022)
        block(mesh,x-.088,.76,porch_front+.191,x+.088,2.58,porch_front+.369,"Trim",.016)
        block(mesh,x-.118,2.49,porch_front+.16,x+.118,2.62,porch_front+.40,"Trim",.01)
    roof(mesh,porch_x0-.18,porch_x1+.18,porch_front-.19,-d+.59,2.56,eave+.68,
         roofing,fine,hip=kind=="StuccoCottage",seed=93)
    chimney_x, chimney_z = w*.41, d*.33
    chimney_top = eave+rise+.42 if hip else eave+rise+.21
    block(mesh,chimney_x-.35,eave-.10,chimney_z-.28,chimney_x+.35,chimney_top,chimney_z+.28,"WarmBrick",.018)
    block(mesh,chimney_x-.42,chimney_top,chimney_z-.35,chimney_x+.42,chimney_top+.10,chimney_z+.35,"Porch",.023)
    if fine:
        for x in (-w+.02, w-.035):
            cylinder(mesh,((x,eave-.08,d+.40),(x,eave-.28,d+.062),(x,.40,d+.062),(x+.14,.27,d+.15)),
                     (.045,.045,.043,.04),7,"RoofSlate")
        # Porch lamp and fascia depth remain visible in low sunlight.
        block(mesh,door_center-.77,1.91,-d-.105,door_center-.56,2.24,-d-.044,"Iron",.015)
        block(mesh,door_center-.75,1.956,-d-.166,door_center-.58,2.17,-d-.108,"Porcelain",.013)
    return mesh


def rain_pilot_cottage(output):
    """Open one existing cottage for the residential rain walk."""
    shell = house("WeatherboardCottage", True)
    faces = list(zip(shell.faces, shell.surfaces, shell.texcoords, shell.shaded))
    shell.faces, shell.surfaces, shell.texcoords, shell.shaded = [], [], [], []
    leaf = Mesh()
    for face, slot, uv, shaded in faces:
        points = [shell.points[index] for index in face]
        if (slot in {"DarkWood", "GlassLit", "Porcelain", "Cedar"}
                and all(-.431 <= x <= .511 and -4.02 <= z <= -3.954 for x, _, z in points)):
            leaf.face([leaf.vertex((x + .43, y, z + 3.985)) for x, y, z in points], slot, uv, shaded)
            continue
        shell.face(face, slot, uv, shaded)
        if slot in {"Glass", "GlassLit", "Trim", "Recess"} and all(.28 <= y <= 2.93 for _, y, _ in points):
            lining = [(x * .997, y, z * .997) for x, y, z in points]
            shell.face([shell.vertex(p) for p in reversed(lining)], slot, uv[::-1] if uv else None, shaded)

    # The external lap siding is shaped course by course. Use the same facade's
    # planar LOD for the inner lining so joints do not open into the garden.
    lining_source = house("WeatherboardCottage", False)
    for face, slot, uv in zip(lining_source.faces, lining_source.surfaces, lining_source.texcoords):
        points = [lining_source.points[index] for index in face]
        if slot == "Siding" and all(.29 <= y <= 2.92 for _, y, _ in points):
            lining = [(x * .985, y, z * .985) for x, y, z in points]
            shell.face([shell.vertex(p) for p in reversed(lining)], slot, uv[::-1] if uv else None)

    block(leaf, .006, .307, .004, .934, 2.383, .051, "DarkWood", .009)
    quad(shell, ((-4.57, .306, -4.11), (4.57, .306, -4.11),
                 (4.57, .306, 4.11), (-4.57, .306, 4.11)), "PaleWood", upward=True)
    block(shell, -4.57, 2.77, -4.11, 4.57, 2.87, 4.11, "Trim", .008)
    output.mkdir(parents=True, exist_ok=True)
    shell.export(output, "RainPilotCottage")
    leaf.export(output, "RainPilotCottageDoor")


def carport(fine):
    mesh=Mesh()
    for x in (-1.74,1.74):
        for z in (-2.90,2.90):
            block(mesh,x-.16,-.13,z-.16,x+.16,.14,z+.16,"Porch",.024)
            block(mesh,x-.073,.06,z-.073,x+.073,2.64,z+.073,"Trim",.014)
        block(mesh,x-.11,2.43,-3.03,x+.11,2.64,3.03,"DarkWood",.02)
    roof_plane(mesh,(-1.97,2.59,-3.17),(1.97,2.59,-3.17),(1.97,2.89,3.15),(-1.97,2.89,3.15),
               "RoofSteel",fine,18)
    for z,y in ((-3.17,2.59),(3.15,2.89)):
        block(mesh,-1.98,y-.12,z-.055,1.98,y+.02,z+.055,"Trim",.014)
    if fine:
        for z in (-2.02,-1,0,1,2.02):
            y=2.54+.30*(z+3.17)/6.32
            block(mesh,-1.91,y-.055,z-.052,1.91,y,z+.052,"DarkWood")
    return mesh


def picket_fence(fine):
    mesh=Mesh()
    for x in (-1.16, 1.16):
        block(mesh,x-.069,-.14,-.067,x+.069,1.035,.067,"DarkWood",.012)
        block(mesh,x-.09,1.035,-.085,x+.09,1.092,.085,"Cedar",.016)
    for y in (.25,.73):
        block(mesh,-1.17,y,-.026,1.17,y+.102,.058,"DarkWood",.012)
    for i in range(20):
        x=-1.08+i*.1135
        height=.94 + .021*math.sin(i*2.71)
        tone = ("PaleWood","DarkWood","DarkWood","Cedar")[i%4]
        block(mesh,x,-.046,-.052,x+.087,height,-.008,tone,.010 if fine else 0)
        if fine:
            block(mesh,x+.039,.76,-.055,x+.048,.769,-.052,"Iron")
    return mesh


def mailbox(fine):
    mesh=Mesh()
    block(mesh,-.05,-.10,-.05,.05,.91,.05,"Cedar",.015)
    block(mesh,-.19,.87,-.208,.19,1.125,.19,"Iron",.033)
    block(mesh,-.215,1.119,-.227,.215,1.17,.214,"Trim",.027)
    block(mesh,-.16,.89,-.223,.16,1.117,-.207,"PaintedGreen",.014)
    block(mesh,-.108,1.063,-.231,.108,1.095,-.222,"Recess",.004)
    block(mesh,-.08,1.094,-.24,.08,1.101,-.223,"Trim",.003)
    if fine:
        block(mesh,-.16,.907,-.242,-.12,.924,-.221,"Iron",.003)
        block(mesh,.12,.907,-.242,.16,.924,-.221,"Iron",.003)
        block(mesh,-.048,.968,-.237,.048,1.02,-.223,"Porcelain",.005)
    return mesh


def bin_prop(fine):
    mesh=Mesh()
    points=[(-1,-1),(1,-1),(1,1),(-1,1)]
    rings=[]
    for y,w,d in ((.105,.228,.226),(.84,.275,.272),(.91,.285,.28)):
        rings.append([mesh.vertex((x*w,y,z*d)) for x,z in points])
    for low,high in zip(rings,rings[1:]):
        for i in range(len(low)):
            j=(i+1)%len(low)
            mesh.face((low[i],high[i],high[j],low[j]),"PaintedGreen")
    block(mesh,-.302,.886,-.309,.302,.962,.291,"RoofSlate",.057)
    for x in (-.244,.244):
        cylinder(mesh,((x-.045,.109,.226),(x+.046,.109,.226)),(.106,.106),14 if fine else 8,"Rubber")
        if fine:
            cylinder(mesh,((x-.048,.109,.226),(x+.049,.109,.226)),(.041,.041),10,"Iron")
    cylinder(mesh,((-.22,.898,.278),(.22,.898,.278)),(.038,.038),8,"PaintedGreen")
    if fine:
        for x in (-.18,-.085,.085,.18):
            block(mesh,x-.02,.955,-.23,x+.02,.967,.22,"RoofSlate",.008)
    return mesh


def bench(fine):
    mesh=Mesh()
    for x in (-.68,.68):
        cylinder(mesh,((x,-.10,-.20),(x,.10,-.19),(x,.435,-.16),(x,.47,.19),(x,.91,.27)),
                 (.047,.041,.034,.034,.028),9 if fine else 5,"Iron")
        cylinder(mesh,((x,-.07,.255),(x,.19,.23),(x,.44,.19)),(.045,.039,.032),9 if fine else 5,"Iron")
        cylinder(mesh,((x,.43,-.26),(x,.61,-.22),(x,.615,.10),(x,.60,.213)),
                 (.027,.026,.025,.025),10 if fine else 5,"Iron")
    for i in range(5):
        z=-.244+i*.095
        block(mesh,-.965,.435,z,.965,.487,z+.080,"Cedar",.017 if fine else 0)
    for i in range(4):
        y=.57+i*.102
        z=.18+i*.022
        block(mesh,-.965,y,z,.965,y+.081,z+.055,"Cedar",.016 if fine else 0)
        if fine:
            for x in (-.68,.68):
                cylinder(mesh,((x,y+.037,z-.003),(x,y+.037,z+.002)),(.012,.012),6,"Iron")
    return mesh


def lamp(fine):
    mesh=Mesh()
    cylinder(mesh,((0,-.12,0),(0,.03,0),(0,.19,0),(0,.31,0),(0,3.47,0),(0,4.10,-.12),(0,4.42,-.46),(0,4.43,-.77)),
             (.19,.19,.143,.078,.056,.051,.043,.04),12 if fine else 7,"Iron")
    block(mesh,-.144,4.365,-1.03,.144,4.514,-.65,"RoofSlate",.054)
    block(mesh,-.106,4.348,-.978,.106,4.380,-.72,"Porcelain",.018)
    if fine:
        block(mesh,-.048,.24,-.145,.048,.405,-.132,"PaintedGreen",.006)
    return mesh


def service_box(fine):
    mesh=Mesh()
    block(mesh,-.24,-.12,-.155,.24,.10,.155,"Porch",.038)
    block(mesh,-.208,.075,-.144,.208,.725,.144,"PaintedGreen",.036)
    block(mesh,-.230,.712,-.17,.230,.769,.166,"PaintedGreen",.032)
    block(mesh,-.167,.145,-.149,.167,.663,-.141,"Recess",.019)
    block(mesh,-.153,.159,-.153,.153,.653,-.148,"PaintedGreen",.014)
    if fine:
        for i in range(5):
            y=.241+i*.033
            block(mesh,-.115,y,-.164,.074,y+.009,-.153,"Iron",.003)
        block(mesh,.093,.457,-.17,.115,.511,-.153,"Iron",.007)
    return mesh


def bollard(fine):
    mesh=Mesh()
    block(mesh,-.092,-.16,-.092,.092,.737,.092,"Cedar",.021 if fine else .009)
    block(mesh,-.095,.569,-.095,.095,.619,.095,"Trim",.009)
    if fine:
        block(mesh,-.066,.631,-.102,.066,.660,-.091,"Iron",.005)
    return mesh


def stone_edging(fine):
    mesh=Mesh()
    rng=random.Random(17)
    for i in range(5 if fine else 3):
        n=5 if fine else 3
        x=-.63+i*1.26/n
        z=rng.uniform(-.043,.043)
        block(mesh,x,-.14,z-.113,x+1.26/n-.022,rng.uniform(.117,.174),z+.113,
              "Kerb" if i%3 else "Joint",.033 if fine else .012)
    return mesh


# The road's bend, crossover cuts and path heights are shared by layout and terrain generation.
DRIVES = ((-0.9,1.45,16.5),(26.37,1.74,19.25),(43.63,1.53,16.9),(65.6,1.6,16.3),(87.74,1.66,17.8))
CROSSING = 34.5
ROAD_END = 128.0


def center(z):
    run=max(0,z+4)
    return -.00154*min(run,64)**2 - .1971*max(0,run-64)


def grade(z):
    return .0048*z + .080*math.sin(z*.078)


def world(u,z):
    return (center(z)+u,z)


def cut(z,side):
    stations=[(CROSSING,1.28)]
    if side < 0:
        stations += [(p,half) for p,half,_ in DRIVES]
    return max(1-smooth(half,half+.86,abs(z-p)) for p,half in stations)


def verge_height(z,side):
    return grade(z)+.126-.095*cut(z,side)


def verge_slope(u,z,side):
    distance=abs(u)
    foot=5.53 if side < 0 else 6.0
    return lerp(verge_height(z,side),grade(z)+.101,smooth(4.02,foot,distance))


def grade_green(u,z):
    if u < 0:
        rise=smooth(7.23,21.5,-u)*(.31+.135*math.sin(z*.065))
        return grade(z)+.067+rise
    rise=smooth(7.4,27,u)*(.55+.34*math.sin(z*.080+1.5))
    return grade(z)+.055+rise+smooth(12,19,u)*.08*math.sin(u*.35+z*.18)


def path_center(z):
    meander=13.40+4.7*math.sin((z-CROSSING)*.064)+.081*(z-CROSSING)
    return lerp(meander,6.88,smooth(70,107,z))


def plant_height(u,z):
    side=1 if u>0 else -1
    return verge_slope(u,z,side) if abs(u)<(7.35 if side<0 else 7.85) else grade_green(u,z)


def strip(mesh, rows, columns, material, joint=None):
    """Use the same longitudinal rows on touching surfaces to avoid cracks."""
    prior=None
    for z in rows:
        current=[]
        for column in columns:
            u,y=column(z)
            current.append(mesh.vertex((center(z)+u,y,z)))
        if prior is not None:
            mat = "Joint" if joint is not None and joint(z) else material
            for i in range(len(current)-1):
                mesh.face((prior[i],current[i],current[i+1],prior[i+1]),mat)
        prior=current


def hardscape():
    mesh=Mesh()
    joints = [2.7*i+.26 for i in range(-11,48)]
    rows = {-27,ROAD_END,*(-27+i*.50 for i in range(310)),*(v for j in joints for v in (j-.011,j+.011))}
    rows.update(z for p, half in ((CROSSING,1.28), *((p, h) for p,h,_ in DRIVES))
                for z in (p-half-.86,p-half,p+half,p+half+.86))
    rows=sorted(z for z in rows if -27<=z<=ROAD_END)

    def joint(z):
        return any(abs(z-(j+.011))<1e-5 for j in joints)

    def road_col(u,dy,lip=0):
        return lambda z: (u,grade(z)+dy+lip)

    strip(mesh,rows,[road_col(-3.48,0),road_col(-1.83,.016),road_col(0,.041),
                     road_col(1.83,.016),road_col(3.48,0)],"Asphalt")
    for side in (-1,1):
        gutter=[road_col(side*3.48,0),road_col(side*3.70,-.012),road_col(side*3.75,-.003)]
        kerb=[gutter[-1],lambda z:(side*3.805,lerp(grade(z),verge_height(z,side),.80)),
              lambda z:(side*3.855,verge_height(z,side)),lambda z:(side*4.02,verge_height(z,side))]
        foot=5.53 if side<0 else 6.0
        width=1.70 if side<0 else 1.75
        walk=[lambda z:(side*foot,grade(z)+.101),lambda z:(side*(foot+width),grade(z)+.095)]
        strip(mesh,rows,gutter if side>0 else list(reversed(gutter)),"Gutter")
        strip(mesh,rows,kerb if side>0 else list(reversed(kerb)),"Kerb",joint)
        strip(mesh,rows,walk if side>0 else list(reversed(walk)),"Walk",joint)

    def driveway(start, stop, p, half, side=-1):
        rows = sorted({p-half-.27,p-half,p+half,p+half+.27,
                       *(z for z in rows_global if p-half-.27 < z < p+half+.27)})
        def column(d):
            def edge(z):
                if d <= (5.53 if side < 0 else 6.0):
                    return side*d,verge_slope(side*d,z,side)+.014
                if d <= (7.23 if side<0 else 7.75):
                    return side*d,grade(z)+.107
                return side*d,grade_green(side*d,z)+.035
            return edge
        values=[start,4.46,5.53 if side<0 else 6.0,6.5 if side<0 else 6.8,7.23 if side<0 else 7.75,stop]
        values.extend(8.2+i*.48 for i in range(max(0,math.floor((stop-8.2)/.48))))
        cols=[column(d) for d in sorted({d for d in values if start<=d<=stop})]
        strip(mesh,rows,cols if side>0 else cols[::-1],"Drive")

    rows_global=rows
    for p,half,depth in DRIVES:
        driveway(4.02,depth,p,half)
    driveway(4.02,7.23,CROSSING,1.16)
    driveway(4.02,path_center(CROSSING)+.83,CROSSING,1.16,1)

    rows=[19.3+i*.42 for i in range(210)]
    strip(mesh,rows,[lambda z,off=off:(path_center(z)+off,grade_green(path_center(z)+off,z)+.029)
                    for off in (-.95,0,.95)],"ParkWalk")

    # Front approaches meet the doors and read as a distinct, narrower route.
    for p,depth in ((5.6,10.3),(20.2,11.94),(39.4,11.5),(55.2,11.2),(76.4,11.5)):
        driveway(7.23,depth,p,.53)
    return mesh


def parcel_ground(min_u,max_u,min_z,max_z,side,verge):
    mesh=Mesh()
    cols=10 if verge else 78
    rows=math.ceil((max_z-min_z)/(.54 if verge else 1.24))
    for i in range(rows+1):
        z=lerp(min_z,max_z,i/rows)
        for j in range(cols+1):
            u=lerp(min_u,max_u,j/cols)
            y=verge_slope(u,z,side) if verge else grade_green(u,z)
            x=center(z)+u
            grain=noise_at(x,z,.52,8.3)
            broad=noise_at(x,z,.155,2.5)
            dirt=max(0,.11+grain*.20+broad*.13)
            if verge:
                dirt+=.60*(1-smooth(4.01,4.27,abs(u)))
            if side>0 and not verge:
                dirt+=.23*smooth(.07,.48,noise_at(x,z,.25,6.6))
            if side<0 and not verge:
                dirt+=.79*(1-smooth(8.58,10.2,abs(u)))*smooth(.06,.52,grain+.24)
            if side>0 and not verge:
                bed=math.sqrt(((u-10.8)/2.4)**2+((z-11.1)/5.9)**2)
                dirt+=.78*(1-smooth(.62,1.15,bed))
            litter=max(0,.27*broad+.19*grain)
            grass=max(.02,1-dirt-litter)
            shade=1-.10*smooth(.25,.78,abs(grain))
            mesh.vertex((x,y,z))
            mesh.paint.append((dirt,grass,litter,shade))
    for row in range(rows):
        for col in range(cols):
            a=row*(cols+1)+col
            mesh.face((a,a+cols+1,a+cols+2,a+1),"Ground",shaded=True)
    return mesh


HILL_MASSES=((-89,176,23,50,35),(30,204,30,55,45),(98,243,35,49,38),
             (-164,223,34,63,55),(-6,170,12,46,34),(153,177,28,63,35),
             (-77,-115,21,62,38),(42,-141,28,64,54),(-123,70,31,46,63),
             (155,66,27,40,73))


def lane_center(z):
    return -20*smooth(ROAD_END,ROAD_END+45,z)+10*smooth(ROAD_END+45,ROAD_END+81,z)


def lane_elevation(z):
    length=max(0,z-ROAD_END)
    return grade(ROAD_END) + .038*length + .32*smooth(ROAD_END+3,ROAD_END+39,z)


def outer_grade(u,z):
    x=center(z)+u
    edge_u=max(-61,min(83,u))
    edge_z=max(-27,min(ROAD_END,z))
    gap=math.hypot(u-edge_u,z-edge_z)
    base=grade_green(edge_u,edge_z)
    rises=sum(h*math.exp(-((x-cx)/w)**2-((z-cz)/d)**2) for cx,cz,h,w,d in HILL_MASSES)
    band=smooth(0,32,gap)
    n=noise_at(x,z,.057,15.1)
    height=base+band*(rises+3*n+1.6*noise_at(x,z,.097,5.3))
    if z>=ROAD_END:
        # A graded corridor through the hillside leaves room for a ground-level northbound lane.
        from_lane=abs(u-lane_center(z))
        roadbed=(1-smooth(4.65,23.5,from_lane))*(1-smooth(ROAD_END+77,ROAD_END+95,z))
        height=lerp(height,lane_elevation(z)-.13,roadbed)
    return height


def distant_hills():
    mesh=Mesh()
    fields=((-375,375,-322,-27),(-375,375,ROAD_END,346),
            (-375,-61,-27,ROAD_END),(83,375,-27,ROAD_END))
    for u0,u1,z0,z1 in fields:
        cols,rows=math.ceil((u1-u0)/3.2),math.ceil((z1-z0)/3.2)
        offset=len(mesh.points)
        for i in range(rows+1):
            z=lerp(z0,z1,i/rows)
            for j in range(cols+1):
                u=lerp(u0,u1,j/cols)
                x=center(z)+u
                n=noise_at(x,z,.095,15.1)
                m=noise_at(x,z,.047,4.2)
                mesh.vertex((x,outer_grade(u,z),z))
                mesh.paint.append((max(.06,.29+.25*n),.67,max(.04,.25-.31*n),.82-.17*smooth(0,.41,m)))
        for row in range(rows):
            for col in range(cols):
                a=offset+row*(cols+1)+col
                mesh.face((a,a+cols+1,a+cols+2,a+1),"Ground",shaded=True)
    return mesh


def bending_lane():
    mesh=Mesh()
    rows=[ROAD_END+i*.78 for i in range(109)]

    def column(offset):
        def position(z):
            width=lerp(3.48,2.1,smooth(ROAD_END+12,ROAD_END+77,z))
            camber=(.041 if offset==0 else .016 if abs(offset)<1 else 0)
            return lane_center(z)+offset*width,lane_elevation(z)+camber
        return position

    strip(mesh,rows,[column(offset) for offset in (-1,-1.83/3.48,0,1.83/3.48,1)],"Asphalt")
    return mesh


def leaves_card(mesh, point, width, height, yaw, tilt, material, tile):
    center_pt=Vector(point)
    right=Vector((math.cos(yaw),0,math.sin(yaw)))
    perpendicular=Vector((-math.sin(yaw),0,math.cos(yaw)))
    up=Vector((0, math.cos(tilt), 0))+perpendicular*math.sin(tilt)
    u0,v0,u1,v1=tile
    quad(mesh,(center_pt-right*width*.5-up*height*.5,center_pt+right*width*.5-up*height*.5,
               center_pt+right*width*.5+up*height*.5,center_pt-right*width*.5+up*height*.5),material,
         uv=((u0,v0),(u1,v0),(u1,v1),(u0,v1)))


# U/V bounds crop around the upper two broadleaf bakes and four grass clumps.
BROADLEAF=((.024,.596,.473,.854),(.531,.555,.967,.954))
MEADOW=((.012,.510,.485,.990),(.520,.511,.985,.990),(.019,.006,.485,.495),(.521,.010,.985,.493))


def canopy(seed,fine):
    """An asymmetric, tapering trunk and crowns driven by branch endpoints."""
    mesh=Mesh()
    rng=random.Random(seed)
    trunk=[Vector(p) for p in ((0,-.18,0),(.026,.41,.02),(.08,1.55,.088),(-.04,3.09,.17),
                               (-.20,4.72,.36),(-.08,6.65,.48),(.16,8.75,.55),(.42,10.87,.36))]
    sweep(mesh,trunk,(.43,.32,.255,.213,.158,.115,.075,.024),12 if fine else 7,"TreeBark")
    for index in range(7 if fine else 4):
        theta=index*math.tau/(7 if fine else 4)+.23
        length=rng.uniform(.65,1.30)
        delta=Vector((math.cos(theta)*length,0,math.sin(theta)*length))
        sweep(mesh,(Vector((0,.45,0)),delta*.51+Vector((0,.13,0)),delta+Vector((0,-.068,0))),
              (.13,.078,.009),6 if fine else 4,"TreeBark")
    for index in range(10):
        theta=index*2.39996+rng.uniform(-.20,.20)
        dh=math.sin(index*.72)
        origin=trunk[3]+Vector((0,index*.33,0))
        distance=rng.uniform(2.7,4.9)*(1-.044*index)
        go=Vector((math.cos(theta)*distance,2.65+dh,math.sin(theta)*distance))
        end=origin+go
        joint=origin+go*.54-Vector((0,.46,0))
        sweep(mesh,(origin,origin+go*.26-Vector((0,.33,0)),joint,end),
              (.149-index*.008,.107-index*.005,.058-index*.002,.013),9 if fine else 5,"TreeBark")
        for arm in range(3):
            branch_rng=random.Random(seed+index*29+arm*127)
            angle=theta+(arm-1)*1.27
            reach=branch_rng.uniform(.80,1.53)
            twig_end=end+Vector((reach*math.cos(angle),branch_rng.uniform(.08,1.13),reach*math.sin(angle)))
            root=joint.lerp(end,.21+arm*.15)
            sweep(mesh,(root,root.lerp(twig_end,.56)-Vector((0,.19,0)),twig_end),
                  (.054,.026,.006),6 if fine else 4,"TreeBark")
            count=24 if fine else 12
            for leaf in range(count):
                inner=1.28*math.sqrt((leaf+.4)/count)
                spread=leaf*2.399963+theta
                cloud=twig_end.lerp(root,branch_rng.uniform(.0,.37))+Vector((
                    math.cos(spread)*inner,branch_rng.uniform(-1.08,.92),math.sin(spread)*inner))
                size=branch_rng.uniform(1.14,1.94) if fine else branch_rng.uniform(1.56,2.18)
                leaves_card(mesh,cloud,size,size*branch_rng.uniform(.78,.99),spread,
                            branch_rng.uniform(-1.47,1.45),"TreeLeaves",BROADLEAF[(leaf+index)%2])
    for leaf in range(52 if fine else 26):
        angle=leaf*2.39996
        anchor=trunk[6].lerp(trunk[7],rng.uniform(.04,.76))
        crown=anchor+Vector((math.cos(angle)*rng.uniform(.55,2.1),rng.uniform(-.6,.68),math.sin(angle)*rng.uniform(.71,2.2)))
        size=rng.uniform(1.12,1.89)
        leaves_card(mesh,crown,size,size*.82,angle,rng.uniform(-1.5,1.5),"TreeLeaves",BROADLEAF[leaf%2])
    return mesh


def shrub(seed,fine):
    mesh=Mesh()
    rng=random.Random(seed)
    for i in range(16 if fine else 7):
        theta=i*2.39996
        r=rng.uniform(.20,.74)
        h=rng.uniform(.36,.92)*(1-.3*r)
        outer=Vector((math.cos(theta)*r,h,math.sin(theta)*r))
        if fine:
            sweep(mesh,(Vector((0,-.045,0)),outer*.58-Vector((0,.056,0)),outer),(.018,.012,.005),4,"TreeBark")
        width=rng.uniform(.32,.68)
        leaves_card(mesh,outer,width,width*.89,theta,rng.uniform(-1.19,1.26),"Understory",BROADLEAF[i%2])
        leaves_card(mesh,outer*.82,width, width*.75,theta+1.42,rng.uniform(-1,1),"Understory",BROADLEAF[(i+1)%2])
    return mesh


def distant_tree_belt():
    mesh=Mesh()
    rng=random.Random(5414)
    for u0,z0,dx,dz,count in (
            (-48,139,20,18,18),(19,146,16,16,14),(-10,165,29,14,20),
            (58,163,22,14,18),(-71,96,14,23,20),(100,86,11,27,18),
            (55,-46,28,16,20),(-22,-57,24,17,25),(10,193,25,24,30),
            (-68,197,28,26,28)):
        for tree in range(count):
            u=u0+rng.uniform(-dx,dx)
            z=z0+rng.uniform(-dz,dz)
            x=center(z)+u
            if z>ROAD_END and abs(u-lane_center(z)) < 4.7:
                continue
            h=rng.uniform(3.4,6.9)
            y=outer_grade(u,z) if z>ROAD_END or z<-27 or u<-61 or u>83 else grade_green(u,z)
            for k in range(4):
                a=tree*2.39996+k*1.71
                leaves_card(mesh,(x+.97*math.cos(a),y+h*.55,z+.97*math.sin(a)),h*1.15,h*1.11,
                            a,(-.78,-.26,.51,1.31)[k],"DistantLeaves",BROADLEAF[k%2])
    return mesh


def gutter_litter():
    mesh=Mesh()
    rng=random.Random(15005)
    for i in range(224):
        side=1 if i%2 else -1
        z=rng.uniform(-5,64)
        if cut(z,side)>.12 or noise_at(z,i%5,.18,12)<-.24:
            continue
        u=side*rng.uniform(3.28,3.71)
        x=center(z)+u
        y=grade(z)+.006
        a=rng.uniform(0,math.tau)
        length=rng.uniform(.035,.095)
        width=length*rng.uniform(.18,.34)
        axis=Vector((math.cos(a),0,math.sin(a)))
        across=Vector((-axis.z,.1,axis.x))
        p=Vector((x,y,z))
        points=(p-axis*length*.56,p-across*width,p+axis*length*.46,p+across*width)
        quad(mesh,points,"DryLeaf" if i%3 else "OldLeaf",upward=True)
    return mesh


def verge_herbs(seed,fine):
    mesh=Mesh()
    rng=random.Random(seed)
    for n in range(12 if fine else 4):
        theta=n*2.39996
        width=rng.uniform(.17,.42)
        height=rng.uniform(.095,.24)
        point=(rng.uniform(-.38,.38),height*.47-.017,rng.uniform(-.30,.30))
        leaves_card(mesh,point,width,height,theta,rng.uniform(-.24,.24),"Grasses",MEADOW[n%len(MEADOW)])
    return mesh


def build(output):
    output.mkdir(parents=True,exist_ok=True)
    parts=[]
    rng=random.Random(71702)

    def add(name,role,asset,*,u=0,z=0,y=0,yaw=0,scale=1,materials=(),lod=False,threshold=.12,
            foliage=(),ground=None,source=ORIGINAL):
        file=f"{asset}_lod0.fbx" if lod else asset
        parts.append(part(name,role,file,lod1=f"{asset}_lod1.fbx" if lod else "",
                          position=(center(z)+u,y,z),yaw=yaw,scale=scale,materials=materials,source=source,
                          ground_layers=ground,foliage=foliage,lod0_height=threshold if lod else None))

    def export(mesh,name):
        mesh.export(output,name)
        return [COLOURS[m] for m in dict.fromkeys(mesh.surfaces) if m in COLOURS]

    def export_pair(name,make):
        mapping={}
        for level in (0,1):
            for material in export(make(level==0),f"{name}_lod{level}"):
                mapping[material["slot"]]=material
        return list(mapping.values())

    # Finish the reusable building and prop models before laying out the street.
    houses=("BrickBungalow","WeatherboardCottage","StuccoCottage")
    materials={key:export_pair(key,lambda fine,key=key: house(key,fine)) for key in houses}
    for key, make in (("Carport",carport),("PicketFence",picket_fence),("Mailbox",mailbox),("WheelieBin",bin_prop),
                      ("ParkBench",bench),("StreetLamp",lamp),("ServiceBox",service_box),
                      ("TimberBollard",bollard),("StoneEdging",stone_edging),
                      ("SpreadingTree",lambda fine:canopy(6603,fine)),("GardenShrub",lambda fine:shrub(458,fine)),
                      ("VergeHerbs",lambda fine:verge_herbs(8153,fine))):
        materials[key]=export_pair(key,make)

    add("Asphalt, kerbs, crossings and walks","terrain","StreetAndPaths.fbx",materials=export(hardscape(),"StreetAndPaths"))
    for label,limits,side,verge in (
        ("HouseVerge",(-5.53,-4.02),-1,True),("ParkVerge",(4.02,6.0),1,True),
        ("FrontAndBackGardens",(-61,-7.23),-1,False),("ParkAndBackyards",(7.75,83),1,False),
    ):
        export(parcel_ground(*limits,-27,ROAD_END,side,verge),label)
        add(label,"terrain",f"{label}.fbx",ground=GROUND)
    export(distant_hills(),"Hills")
    add("Distant ridgeline","context","Hills.fbx",ground=GROUND)
    add("Lane continuation","context","LaneContinuation.fbx",materials=export(bending_lane(),"LaneContinuation"))
    add("Tree belt beyond the lots","context","DistantTreeBelt.fbx",
        materials=export(distant_tree_belt(),"DistantTreeBelt"),foliage=("DistantLeaves",))
    add("Dry leaves caught in the gutter","cover","GutterLitter.fbx",materials=export(gutter_litter(),"GutterLitter"))

    def place(name,asset,u,z,role="landmark",scale=1,yaw=0,threshold=.12,dy=0,foliage=()):
        add(name,role,asset,u=u,z=z,y=plant_height(u,z)+dy,yaw=yaw,scale=scale,lod=True,threshold=threshold,
            materials=materials[asset],foliage=foliage)

    for u,z,key,yaw,scale in (
        (-14.45,6.82,houses[0],-90,1),(-15.5,20.2,houses[1],-91,1),
        (-15.8,39.51,houses[2],-96,1),(-16.1,55.8,houses[0],-99,.87),
        (-15.9,76.5,houses[2],-100,1.02),(-15.2,96.3,houses[1],-98,1.07),
        (-15.7,113.6,houses[0],-100,.88),(-40,20.5,houses[1],13,1.07),
        (-36,38.7,houses[2],-16,1),(-34,61.2,houses[0],-3,.89),(-42,76.0,houses[1],4,.94),
        (24.5,91.6,houses[2],76,.94),(24.8,108.9,houses[1],78,.89),(29.5,124,houses[0],108,.91),
    ):
        name=key+f" / {z:g}m"
        if z >= 90:
            add(name,"context",f"{key}_lod1.fbx",u=u,z=z,y=plant_height(u,z),yaw=yaw,scale=scale,
                materials=materials[key])
        else:
            place(name,key,u,z,"context",scale,yaw,.16)
    place("Sheltered cottage driveway","Carport",-15.9,26.37,"context",1,-90,.13,dy=-.025)

    fenced=((-7.76,-.65),(.95,4.96),(6.27,10.78),(11.20,19.50),(20.95,24.47),
            (28.31,32.55),(36.35,38.80),(40.18,41.76),(45.39,50.08),(51.10,54.52),
            (56.03,63.67),(68.05,74.62),(77.2,85.7))
    for begin,end in fenced:
        count=max(1,round((end-begin)/2.36))
        for i in range(count):
            z=lerp(begin,end,(i+.5)/count)
            scale=(end-begin)/(count*2.38)
            yaw=math.degrees(math.atan2(-1,(center(z+.25)-center(z-.25))/.5))
            place(f"Front boundary {z:.2f}m","PicketFence",-8.07,z,"cluster",scale,yaw,.15,dy=-.02)

    for i,z in enumerate((12.8,15.6,18.5,59.2,62.1,65.0,67.9,70.8)):
        u=28 if i>2 else 8.35
        add(f"DS-011 park boundary rail {i+1}","cluster",FENCE,u=u,z=z,y=plant_height(u,z)-.04,
            yaw=-96,scale=.94,lod=True,source="DS-011 STR/str_wooden_fence, rail_2bar_intact")
    for u,z,key,yaw in (
        (-7.91,4.88,"Mailbox",-84),(-7.95,19.28,"Mailbox",-93),(-7.89,40.22,"Mailbox",-98),
        (-7.86,25.4,"WheelieBin",-103),(-7.68,-.11,"WheelieBin",-93),(-7.91,46,"ServiceBox",-90),
        (-7.84,10.82,"ServiceBox",-88),(-4.65,23,"StreetLamp",-85),(4.87,27.4,"StreetLamp",93),
        (4.86,56.8,"StreetLamp",86),
        (7.3,32.96,"TimberBollard",-57),(8.5,35.9,"TimberBollard",-64),
    ):
        place(key+f" / {z:g}m",key,u,z,"landmark",1,yaw)

    benches=((8.83,10.91,-39),(path_center(43)-1.89,43,-48),(path_center(60)+2.14,60,68))
    for u,z,yaw in benches:
        place(f"ParkBench / {z:g}m","ParkBench",u,z,"landmark",1,yaw)

    for i in range(10):
        angle=i*.275 - 1.52
        u=10.66 + math.cos(angle)*2.55
        z=11.3 + math.sin(angle)*5.46
        place(f"Park edge block {i+1}","StoneEdging",u,z,"cluster",rng.uniform(.83,1.11),
              math.degrees(math.atan2(-math.cos(angle)*5.46, -math.sin(angle)*2.55)))

    # A deliberate tree rhythm: taller crowns on the park side, gaps at crossings, and rooflines between.
    broad_trees=((-4.87,-8.60,.96),(5.18,10.8,1.02),(5.18,25.8,.96),
                 (-4.91,15.9,.82),(-4.64,37.3,.84),(4.80,41.6,.90),
                 (17.8,5.5,.94),(26.2,21.7,1.03),(29.5,41.5,.93),(26.0,62.0,1.14),
                 (44.4,31.4,1.10),(-27.1,14.9,1.13),(-30.2,29.7,1.04),(35.3,77.6,1.02),
                 (-27.2,68.9,.96),(19.3,80.1,1.07),(-5.0,58.2,.89),(4.95,67.5,1.09))
    for i,(u,z,scale) in enumerate(broad_trees,1):
        place(f"Spreading broadleaf {i}","SpreadingTree",u,z,"context",scale,rng.uniform(-180,180),
              .23,dy=-.06,foliage=("TreeLeaves",))
    trees=((-4.8,28,.81),(5.0,-6,.92),(5.13,18.1,.70),(4.9,51.0,.82),
           (-4.82,48.8,.76),(4.9,81.2,.76),(-23.0,3.2,.80),(-22.3,48.5,.94),
           (31.5,11.1,.98),(36.2,50.2,.92),(22.4,74.5,.81),(49,58,1.1),(54,89,1.13),
           (-38,108,.89),(-24,86,1.13),(-42,83,1.07))
    for i,(u,z,scale) in enumerate(trees,1):
        add(f"Jacaranda {i}","context",TREE_PREFAB,u=u,z=z,y=plant_height(u,z)-.042,
            yaw=rng.uniform(-180,180),scale=scale,
            source="Poly Haven / Rico Cilliers, Jacaranda Tree; CC0-1.0, VastCore LOD prefab")

    for u,z,radius,length,quantity in ((-9.0,1.35,.67,2.31,11),(-9.3,8.7,.74,2.09,10),
        (-9.7,14.52,.87,3.3,12),(-10.81,22.86,.90,1.55,7),(-10.0,39.23,.74,1.52,8),
        (-8.83,46.68,.58,1.70,7),(-9.52,31.1,.66,1.18,6),(10.52,10.59,1.43,4.19,22),
        (6.28,16.46,.48,1.01,4),(path_center(42)+2.77,42,1.0,1.41,9),(23.55,59.41,1.06,2.28,12),
        (26.0,31.71,1.7,2.7,8),(-22.9,13.53,1.6,2.0,11),(-24.2,49,1.3,2.7,7),
        (11.7,28.8,.74,1.41,9),(20.34,47.5,1.16,1.78,10),(25.7,10.18,1.73,2.36,13),
        (32.9,45.2,1.54,2.77,12),(14.4,15.71,.78,2.07,12)):
        for i in range(quantity):
            dz=rng.uniform(-length,length)
            dx=rng.uniform(-radius,radius)
            # The route and front approaches stay open.
            if abs(dz/length)+abs(dx/radius)>1.48 or (u<0 and abs(z+dz-39.4)<.89):
                continue
            scale,yaw=rng.uniform(.67,1.33),rng.uniform(-180,180)
            x=center(z+dz)+u+dx
            if any(math.dist((x,z+dz),world(bu,bz))<1.0+1.03*scale for bu,bz,_ in benches):
                continue
            place(f"Lower planting {len(parts)}","GardenShrub",u+dx,z+dz,"cluster",
                  scale,yaw,.069,foliage=("Understory",))
    for side in (-1,1):
        for i in range(90):
            z=rng.uniform(-14,84)
            u=side*rng.uniform(4.28,5.19)
            if cut(z,side)>.065:
                continue
            if noise_at(u,z,.43,1.3)<-.18:
                continue
            place(f"Verge grass {len(parts)}","VergeHerbs",u,z,"cover",rng.uniform(.54,.93),
                  rng.uniform(-180,180),.033,dy=-.015,foliage=("Grasses",))
    for i in range(43):
        z=rng.uniform(6,16.7)
        u=rng.uniform(8.6,12.47)
        place(f"Park bed grass {len(parts)}","VergeHerbs",u,z,"cover",rng.uniform(.5,1.07),
              rng.uniform(-180,180),.033,dy=-.012,foliage=("Grasses",))

    def eye(u,z):
        x,_=world(u,z)
        return x,grade(z)+.101+1.64,z

    travel=[world(-6.28,z) for z in (-4.65,1.5,8,15,22,28,32.9,34.5)]
    travel += [world(u,CROSSING) for u in (-3.81,-1.5,1.65,4.06,7.05,10.2,path_center(CROSSING))]
    travel += [world(path_center(z),z) for z in (36.4,39,42,45,49,53,57.2)]
    views = [
        view("ground",eye(-6.28,-4.65),(-1.75,1.91,20.0),49),
        view("overview",(30.8,38.6,-12.4),(-6.4,1.0,36.3),47),
        view("close",eye(-5.50,-1.72),(-10.80,1.11,5.36),51),
        view("park",(17.50,2.03,41.1),(6.25,1.97,10.1),50),
    ]
    layout(output,"Urban Suburban Residential",REFERENCES,travel,views,parts)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output",type=Path,default=PACKAGE)
    parser.add_argument("--rain-pilot-cottage", action="store_true")
    args=parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if args.rain_pilot_cottage:
        rain_pilot_cottage(args.output)
    else:
        build(args.output)


if __name__=="__main__":
    main()
