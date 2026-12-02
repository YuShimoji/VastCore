"""Author the UrbanMainStreet FBXs and Unity layout.json with Blender 5.2.

blender -b -t 4 --python scripts/build-urban-main-street.py -- --output Assets/Art/EnvironmentPackages/UrbanMainStreet
"""

import argparse
import json
import math
from pathlib import Path
import random
import sys

import bpy
from mathutils import Vector
from mathutils.noise import noise


ROOT = Path(__file__).resolve().parents[1]
MODELS = "Assets/Art/Models"
ORIGINAL = "VastCore original mesh; Blender authoring in scripts/build-urban-main-street.py"

ASPHALT = "Assets/Art/Textures/STR/urban_asphalt/Asphalt010_1K-JPG"
ASPHALT_SCAN = "Assets/Resources/MapGenerator/Textures/Asphalt010_1K-JPG/Asphalt010_1K-JPG_Color.jpg"
BRICK = "Assets/Art/Houses/Textures/Bricks105_1K-JPG"
PLASTER = "Assets/Art/Houses/Textures/Plaster001_1K-JPG"
CORRUGATED_COL = "Assets/Art/Houses/Textures/CorrugatedSteel005_Paint_Color.jpg"
CORRUGATED_NOR = "Assets/Art/Houses/Textures/CorrugatedSteel005_1K-JPG_NormalGL.jpg"
PAVING = "Assets/Resources/MapGenerator/Textures/PavingStones099_1K-JPG/PavingStones099_1K-JPG"
CONCRETE_SF = "Assets/Art/ModernCity/Textures/Storefront/Concrete034_1K-JPG"
LIMESTONE = "Assets/Art/ModernCity/Textures/Storefront/Limestone_Mottled_Color.jpg"
LOAM = "Assets/Art/Textures/NAT/grassland_loam_soil/Ground009_1K-JPG"
TURF = "Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG"
GRAVEL = "Assets/Resources/RegionMap3D/Surfaces/Wash/Ground007_1K-JPG"
TIMBER = "Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall"
IRON = "Assets/Art/Textures/CNT/forged_weathered_iron/forged_weathered_iron"

STREET_TREE_PREFAB = "Assets/Resources/RegionMap3D/StreetTrees/StreetTreeJacaranda.prefab"
BANK_TREE_DIR = "Assets/Art/EnvironmentPackages/RiverGravelBar"
HOUSES_DIR = "Assets/Resources/RegionMap3D/Houses"


def lerp(a, b, t):
    return a + (b - a) * t


def smooth(low, high, value):
    t = max(0.0, min(1.0, (value - low) / (high - low)))
    return t * t * (3.0 - 2.0 * t)


def noise_at(x, z, scale, seed=0.0):
    return noise(Vector((x * scale, z * scale, seed)))


class Mesh:
    """Geometry authored in Unity metres and axes, converted once on FBX export."""

    def __init__(self):
        self.points = []
        self.faces = []
        self.surfaces = []
        self.texcoords = []
        self.shaded = []
        self.paint = []

    def vertex(self, point):
        self.points.append(tuple(point))
        return len(self.points) - 1

    def face(self, indices, surface_name, uv=None, shaded=False):
        pts = list(indices)
        if len(pts) < 3 or len(set(pts)) < 3:
            return
        self.faces.append(tuple(pts))
        self.surfaces.append(surface_name)
        self.texcoords.append(uv)
        self.shaded.append(shaded)

    def quad(self, p0, p1, p2, p3, surface_name, uv=None, shaded=False, outward=None):
        if outward is not None:
            n = (Vector(p1) - Vector(p0)).cross(Vector(p2) - Vector(p0))
            if n.dot(Vector(outward)) < 0:
                p0, p1, p2, p3 = p0, p3, p2, p1
                if uv is not None:
                    uv = [uv[0], uv[3], uv[2], uv[1]]
        v0 = self.vertex(p0)
        v1 = self.vertex(p1)
        v2 = self.vertex(p2)
        v3 = self.vertex(p3)
        self.face((v0, v1, v2, v3), surface_name, uv=uv, shaded=shaded)

    def tri(self, p0, p1, p2, surface_name, uv=None, shaded=False, outward=None):
        if outward is not None:
            n = (Vector(p1) - Vector(p0)).cross(Vector(p2) - Vector(p0))
            if n.dot(Vector(outward)) < 0:
                p0, p1, p2 = p0, p2, p1
                if uv is not None:
                    uv = [uv[0], uv[2], uv[1]]
        v0 = self.vertex(p0)
        v1 = self.vertex(p1)
        v2 = self.vertex(p2)
        self.face((v0, v1, v2), surface_name, uv=uv, shaded=shaded)

    def box(self, cx, cy, cz, sx, sy, sz, surface_name, uv_scale=1.0, v_scale=1.0, skip_bottom=False):
        hx, hy, hz = sx * 0.5, sy * 0.5, sz * 0.5
        x0, x1 = cx - hx, cx + hx
        y0, y1 = cy - hy, cy + hy
        z0, z1 = cz - hz, cz + hz
        v = [
            self.vertex((x0, y0, z0)),  # 0
            self.vertex((x1, y0, z0)),  # 1
            self.vertex((x1, y1, z0)),  # 2
            self.vertex((x0, y1, z0)),  # 3
            self.vertex((x0, y0, z1)),  # 4
            self.vertex((x1, y0, z1)),  # 5
            self.vertex((x1, y1, z1)),  # 6
            self.vertex((x0, y1, z1)),  # 7
        ]
        s = uv_scale
        sv = uv_scale * v_scale
        self.face((v[0], v[3], v[2], v[1]), surface_name, [(0, 0), (0, sy * sv), (sx * s, sy * sv), (sx * s, 0)])
        self.face((v[5], v[6], v[7], v[4]), surface_name, [(0, 0), (0, sy * sv), (sx * s, sy * sv), (sx * s, 0)])
        self.face((v[4], v[7], v[3], v[0]), surface_name, [(0, 0), (0, sy * sv), (sz * s, sy * sv), (sz * s, 0)])
        self.face((v[1], v[2], v[6], v[5]), surface_name, [(0, 0), (0, sy * sv), (sz * s, sy * sv), (sz * s, 0)])
        self.face((v[3], v[7], v[6], v[2]), surface_name, [(0, 0), (0, sz * s), (sx * s, sz * s), (sx * s, 0)])
        if not skip_bottom:
            self.face((v[4], v[0], v[1], v[5]), surface_name, [(0, 0), (0, sz * s), (sx * s, sz * s), (sx * s, 0)])

    def cylinder(self, p0, p1, r0, r1, sides, surface_name, cap_top=True, cap_bottom=True):
        a = Vector(p0)
        b = Vector(p1)
        axis = b - a
        length = axis.length
        if length < 1e-5:
            return
        axis.normalize()
        ref = Vector((1, 0, 0)) if abs(axis.x) < 0.85 else Vector((0, 0, 1))
        t1 = axis.cross(ref).normalized()
        t2 = axis.cross(t1).normalized()
        ring0, ring1 = [], []
        for k in range(sides):
            ang = math.tau * k / sides
            dir_v = t1 * math.cos(ang) + t2 * math.sin(ang)
            ring0.append(self.vertex(a + dir_v * r0))
            ring1.append(self.vertex(b + dir_v * r1))
        for k in range(sides):
            k1 = (k + 1) % sides
            self.face((ring0[k], ring0[k1], ring1[k1], ring1[k]), surface_name,
                      [(k / sides, 0), ((k + 1) / sides, 0), ((k + 1) / sides, length), (k / sides, length)], True)
        if cap_bottom and r0 > 1e-4:
            self.face(tuple(reversed(ring0)), surface_name,
                      [(0.5 + 0.5 * math.cos(math.tau * k / sides), 0.5 + 0.5 * math.sin(math.tau * k / sides)) for k in range(sides)])
        if cap_top and r1 > 1e-4:
            self.face(tuple(ring1), surface_name,
                      [(0.5 + 0.5 * math.cos(math.tau * k / sides), 0.5 + 0.5 * math.sin(math.tau * k / sides)) for k in range(sides)])

    def projected_uv(self, face):
        a, b, c = (Vector(self.points[index]) for index in face[:3])
        normal = (b - a).cross(c - a)
        axis = max(range(3), key=lambda i: abs(normal[i]))
        u, v = ((2, 1), (0, 2), (0, 1))[axis]
        return [(self.points[index][u], self.points[index][v]) for index in face]

    def export(self, folder, name):
        data = bpy.data.meshes.new(name)
        data.from_pydata([(-x, -z, y) for x, y, z in self.points], [],
                         [face[::-1] for face in self.faces])
        slots = {}
        for s_name in dict.fromkeys(self.surfaces):
            slots[s_name] = len(slots)
            data.materials.append(bpy.data.materials.get(s_name) or bpy.data.materials.new(s_name))
        uv_layer = data.uv_layers.new(name="UVMap")
        for i, polygon in enumerate(data.polygons):
            polygon.material_index = slots[self.surfaces[i]]
            polygon.use_smooth = self.shaded[i]
            uv = self.texcoords[i] or self.projected_uv(self.faces[i])
            for index, pair in zip(polygon.loop_indices, reversed(uv)):
                uv_layer.data[index].uv = pair
        if self.paint:
            colours = data.color_attributes.new(name="TerrainMix", type="FLOAT_COLOR", domain="POINT")
            colours.data.foreach_set("color", [v for colour in self.paint for v in colour])
        obj = bpy.data.objects.new(name, data)
        bpy.context.collection.objects.link(obj)
        for selected in bpy.context.selected_objects:
            selected.select_set(False)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.export_scene.fbx(
            filepath=str(folder / f"{name}.fbx"),
            use_selection=True,
            object_types={"MESH"},
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_UNITS",
            axis_forward="-Z",
            axis_up="Y",
            bake_space_transform=True,
            mesh_smooth_type="OFF",
            use_triangles=True,
            path_mode="STRIP",
            colors_type="LINEAR",
        )
        data.calc_loop_triangles()
        tris = len(data.loop_triangles)
        print(f"{name}: {tris} triangles", flush=True)
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.meshes.remove(data)
        return tris


def surface(slot, tint="#FFFFFF", color="", normal="", roughness="", tile=1.0,
            smoothness=0.22, strength=0.72, metallic=0.0, opacity=1.0, packed=False):
    d = dict(slot=slot, tint=tint, color=color, normal=normal, roughness=roughness,
             tile=tile, smoothness=smoothness, normalStrength=strength, metallic=metallic, opacity=opacity)
    if packed:
        d["packed"] = True
    return d


def ambient(slot, prefix, tint="#FFFFFF", tile=1.0, smoothness=0.22, strength=0.68, has_roughness=True):
    return surface(slot, tint, prefix + "_Color.jpg", prefix + "_NormalGL.jpg",
                   prefix + "_Roughness.jpg" if has_roughness else "", tile, smoothness, strength)


def polyhaven_rough(slot, prefix, res, tint="#FFFFFF", tile=1.0, smoothness=0.25, strength=0.72, metallic=0.0):
    return surface(slot, tint, f"{prefix}_diff_{res}.jpg", f"{prefix}_nor_gl_{res}.jpg",
                   f"{prefix}_rough_{res}.jpg", tile, smoothness, strength, metallic, packed=False)


def part(name, role, asset, *, lod1="", position=(0, 0, 0), yaw=0, scale=1, materials=(),
         source=ORIGINAL, ground_layers=None, keep_ground=(), lod0_height=None):
    x, y, z = position
    result = dict(name=name, role=role, asset=asset, lod1=lod1, x=round(x, 4), y=round(y, 4), z=round(z, 4),
                  yaw=round(yaw, 2), scale=round(scale, 4), materials=list(materials), source=source)
    if ground_layers:
        result["groundLayers"] = ground_layers
        result["keepGroundSlots"] = list(keep_ground)
    if lod0_height is not None:
        result["lod0ScreenHeight"] = lod0_height
    return result


# ---------------------------------------------------------------------------
# Terrain: East-West Main Street (along X), North Sidewalk (+Z), Service Lane (+X)
# ---------------------------------------------------------------------------

ROAD_Z0 = -9.5
ROAD_Z1 = 0.0
NORTH_CURB_W = 0.25
NORTH_SW_Z0 = 0.25
NORTH_SW_Z1 = 4.50
SOUTH_SW_Z0 = -13.50
SOUTH_SW_Z1 = -9.75

NORTH_TREE_PITS = [-24.5, -9.5, 5.2, 20.2]
SOUTH_TREE_PITS = [-18.0, 0.0, 18.0]
PIT_HALF = 0.62

LANE_X0 = 28.0
LANE_X1 = 34.5
CHIP_X = 37.4
CHIP_Z = -0.17


def road_height(z):
    t = (z - (ROAD_Z0 + ROAD_Z1) * 0.5) / ((ROAD_Z1 - ROAD_Z0) * 0.5)
    return 0.04 * (1.0 - min(1.0, t * t))


def pavement_point(x, z, damage):
    height = road_height(z)
    weathering = 0.50 + 0.25 * noise_at(x, z, 0.19, 4.1)
    gravel = 0.0
    if damage:
        # The chip sits clear of the road marking and the curb, with a physical depression in the road collider.
        chip = math.hypot((x - CHIP_X) / 0.55, (z - CHIP_Z) / 0.15)
        chip += noise_at(x, z, 7.0, 3.4) * 0.22
        floor = 1.0 - smooth(0.18, 1.0, chip)
        height -= 0.028 * floor
        gutter = (1.0 - smooth(0.04, 0.26, -z)) * smooth(27.0, 32.0, x) * (1.0 - smooth(39.0, 43.0, x))
        gravel = max(0.89 * floor, gutter * (0.32 + 0.28 * noise_at(x, z, 1.1, 5.2)))
        # A thin deposit up against the kerb fades down to the intact asphalt.
        height += 0.008 * gutter * (1.0 - floor) * smooth(0.0, 0.035, -z)
    return (x, height, z), ((1.0 - gravel) * weathering, (1.0 - gravel) * (1.0 - weathering), gravel, 1.0)


def hill_height(x, z):
    dx = max(0.0, abs(x - 4.0) - 52.0)
    dz = max(0.0, abs(z) - 28.0)
    dist = math.hypot(dx, dz)
    if dist <= 0.01:
        return 0.0
    t = smooth(0.0, 95.0, dist)
    # Keep a natural open road corridor at both ends so hills rise gracefully beside the road
    corridor = smooth(6.5, 28.0, abs(z + 4.75))
    undulation = 0.55 + 0.45 * noise_at(x, z, 0.024, 3.7) + 0.22 * noise_at(x, z, 0.065, 9.1)
    return t * corridor * (7.2 * undulation + 1.6)


def build_urban_terrain(folder, damage=True, ground_only=False):
    mesh = Mesh()
    pavement = Mesh()

    x_breaks = [-46.0, -38.0, -27.5]
    for px in NORTH_TREE_PITS + SOUTH_TREE_PITS:
        x_breaks.extend([px - PIT_HALF - 0.14, px - PIT_HALF, px + PIT_HALF, px + PIT_HALF + 0.14])
    x_breaks.extend([24.4, 25.6, LANE_X0, LANE_X0 + 0.6, LANE_X1 - 0.6, LANE_X1, 42.0, 52.0])
    if damage:
        x_breaks.extend(CHIP_X + i * 0.11 for i in range(-6, 7))
        x_breaks.extend([36.0, 40.0, 44.0])
    x_breaks = sorted(set(round(v, 3) for v in x_breaks))
    x_vals = []
    for a, b in zip(x_breaks, x_breaks[1:]):
        n = max(1, math.ceil((b - a) / 2.5))
        for i in range(n):
            x_vals.append(lerp(a, b, i / n))
    x_vals.append(x_breaks[-1])

    z_bands = [
        (-13.80, -13.50, "Ground", (0.15, 0.85, 0.0, 0.9)),
        (-13.50, -11.42, "SidewalkPaving", None),
        (-11.42, -10.18, "SidewalkPaving", None),
        (-10.18, -9.75, "SidewalkPaving", None),
        (-9.75, -9.50, "ConcreteCurb", None),
        (-9.50, -4.75, "AsphaltRoad", None),
        (-4.75, 0.00, "AsphaltRoad", None),
        (0.00, 0.25, "ConcreteCurb", None),
        (0.25, 0.68, "SidewalkPaving", None),
        (0.68, 1.92, "SidewalkPaving", None),
        (1.92, 4.50, "SidewalkPaving", None),
        (4.50, 17.00, "Ground", (0.25, 0.10, 0.65, 0.82)),
        (17.00, 25.50, "Ground", (0.12, 0.08, 0.80, 0.88)),
        (25.50, 28.00, "Ground", (0.20, 0.65, 0.15, 0.92)),
    ]
    if damage:
        verge_band = next(i for i, band in enumerate(z_bands) if band[0] == NORTH_SW_Z1)
        start, end, slot, paint = z_bands[verge_band]
        verge_edges = [start, 4.8, 5.25, 6.1, end]
        z_bands[verge_band:verge_band + 1] = [(a, b, slot, paint) for a, b in zip(verge_edges, verge_edges[1:])]

    def cell_surface_and_heights(x0, x1, z0, z1, default_surf, default_paint):
        xm = 0.5 * (x0 + x1)
        zm = 0.5 * (z0 + z1)
        in_lane = LANE_X0 <= xm <= LANE_X1
        if -13.50 <= zm <= -9.50:
            if -9.75 <= zm <= -9.50:
                return "ConcreteCurb", 0.16, 0.0, (0, 0, 1, 1)
            for px in SOUTH_TREE_PITS:
                if abs(xm - px) <= PIT_HALF and -11.42 <= zm <= -10.18:
                    return "Ground", 0.12, 0.12, (0.95, 0.05, 0.0, 0.78)
                if abs(xm - px) <= PIT_HALF + 0.15 and -11.57 <= zm <= -10.03:
                    return "BrickEdge", 0.165, 0.165, (0, 0, 1, 1)
            return "SidewalkPaving", 0.16, 0.16, (0, 0, 1, 1)

        if ROAD_Z0 <= zm <= ROAD_Z1:
            return "AsphaltRoad", road_height(z0), road_height(z1), (0, 0, 1, 1)

        if 0.0 <= zm <= NORTH_CURB_W:
            if in_lane:
                return "ConcreteCurb", 0.01, 0.05, (0, 0, 1, 1)
            if 24.4 <= xm <= 25.6:
                return "ConcreteCurb", 0.005, 0.14, (0, 0, 1, 1)
            return "ConcreteCurb", 0.0, 0.16, (0, 0, 1, 1)

        if NORTH_SW_Z0 <= zm <= NORTH_SW_Z1:
            if in_lane:
                t0 = (z0 - NORTH_SW_Z0) / (NORTH_SW_Z1 - NORTH_SW_Z0)
                t1 = (z1 - NORTH_SW_Z0) / (NORTH_SW_Z1 - NORTH_SW_Z0)
                return "ConcreteCurb", lerp(0.05, 0.16, t0), lerp(0.05, 0.16, t1), (0, 0, 1, 1)
            if 0.25 <= zm <= 0.55:
                return "BrickEdge", 0.162, 0.162, (0, 0, 1, 1)
            for px in NORTH_TREE_PITS:
                if abs(xm - px) <= PIT_HALF and 0.68 <= zm <= 1.92:
                    return "Ground", 0.12, 0.12, (0.95, 0.05, 0.0, 0.75)
                if abs(xm - px) <= PIT_HALF + 0.15 and 0.53 <= zm <= 2.07:
                    return "BrickEdge", 0.165, 0.165, (0, 0, 1, 1)
            return "SidewalkPaving", 0.16, 0.16, (0, 0, 1, 1)

        if 4.50 <= zm <= 25.50:
            if in_lane or (17.0 <= zm <= 25.50 and -14.0 <= xm <= 36.0):
                return "Ground", 0.15, 0.15, (0.18, 0.04, 0.78, 0.88)
            return "Ground", 0.14, 0.14, (0.28, 0.52, 0.20, 0.90)

        return default_surf, 0.12, 0.12, default_paint

    for i in range(len(x_vals) - 1):
        x0, x1 = x_vals[i], x_vals[i + 1]
        for z0, z1, surf_def, paint_def in z_bands:
            surf, y0, y1, pt = cell_surface_and_heights(x0, x1, z0, z1, surf_def, paint_def)
            if surf == "AsphaltRoad":
                bands = [z0, z1]
                if z1 == ROAD_Z1 and damage:
                    bands[1:1] = [-0.43, -0.32, -0.26, -0.21, -0.17, -0.12, -0.07, -0.035]
                for a, b in zip(bands, bands[1:]):
                    corners = [(x0, a), (x0, b), (x1, b), (x1, a)]
                    points, paint = zip(*(pavement_point(x, z, damage) for x, z in corners))
                    pavement.quad(*points, surf, uv=corners)
                    pavement.paint.extend(paint)
                continue
            if surf == "ConcreteCurb" and abs(y1 - y0) > 0.08:
                if z0 >= 0:
                    va = mesh.vertex((x0, 0.0, z0))
                    vb = mesh.vertex((x0, 0.16, z0 + 0.04))
                    vc = mesh.vertex((x1, 0.16, z0 + 0.04))
                    vd = mesh.vertex((x1, 0.0, z0))
                    ve = mesh.vertex((x0, 0.16, z1))
                    vf = mesh.vertex((x1, 0.16, z1))
                    mesh.paint.extend([pt] * 6)
                    mesh.face((va, vb, vc, vd), "ConcreteCurb", [(x0, 0), (x0, 0.16), (x1, 0.16), (x1, 0)])
                    mesh.face((vb, ve, vf, vc), "ConcreteCurb", [(x0, z0), (x0, z1), (x1, z1), (x1, z0)])
                else:
                    va = mesh.vertex((x0, 0.16, z0))
                    vb = mesh.vertex((x0, 0.16, z1 - 0.04))
                    vc = mesh.vertex((x1, 0.16, z1 - 0.04))
                    vd = mesh.vertex((x1, 0.16, z0))
                    ve = mesh.vertex((x0, 0.0, z1))
                    vf = mesh.vertex((x1, 0.0, z1))
                    mesh.paint.extend([pt] * 6)
                    mesh.face((va, vb, vc, vd), "ConcreteCurb", [(x0, z0), (x0, z1), (x1, z1), (x1, z0)])
                    mesh.face((vb, ve, vf, vc), "ConcreteCurb", [(x0, 0), (x0, 0.16), (x1, 0.16), (x1, 0)])
            else:
                positions = [(x0, y0, z0), (x0, y1, z1), (x1, y1, z1), (x1, y0, z0)]
                ids = []
                for x, y, z in positions:
                    edge = 0.0
                    if damage and surf == "Ground" and NORTH_SW_Z1 <= z0 < 6.1:
                        # Blend dust and grit into the service-lane verge and meet the sidewalk without a ledge.
                        edge = (1.0 - smooth(4.50, 6.10, z)) * smooth(34.5, 36.0, x) * (1.0 - smooth(40.0, 44.0, x))
                    grit = 0.63 + 0.25 * noise_at(x, z, 0.5, 6.6) if edge else 0.0
                    ids.append(mesh.vertex((x, lerp(y, 0.16, edge), z)))
                    mesh.paint.append(tuple(lerp(a, b, edge) for a, b in zip(pt, (1.0 - grit, 0.0, grit, 0.93))))
                uv = [(x0, z0 * 2.0), (x0, z1 * 2.0), (x1, z1 * 2.0), (x1, z0 * 2.0)] if surf == "BrickEdge" else [(x0, z0), (x0, z1), (x1, z1), (x1, z0)]
                mesh.face(ids, surf, uv, shaded=False)

    outer_x = [-135, -105, -75, -58, -46.0, -25, 0, 28, 52.0, 68, 95, 135]
    outer_z = [-135, -105, -75, -50, -32, -13.8, -9.5, -4.75, 0.0, 4.5, 17.0, 28.0, 45, 70, 100, 135]
    grid = {}
    for j, z in enumerate(outer_z):
        for i, x in enumerate(outer_x):
            on_road = (-9.5 <= z <= 0.0) and (x < -45.0 or x > 51.0)
            y = road_height(z) if on_road else hill_height(x, z)
            if (-46.0 <= x <= 52.0) and (-13.8 <= z <= 28.0):
                y = 0.12
            idx = mesh.vertex((x, y, z))
            n = noise_at(x, z, 0.08, 4.2)
            if on_road:
                pt = (0.15, 0.05, 0.80, 0.90)
            elif y > 1.2:
                g = smooth(-0.3, 0.4, n) * 0.65 + 0.25
                pt = (1.0 - g, g, 0.0, lerp(0.85, 1.0, smooth(-0.2, 0.3, n)))
            else:
                pt = (0.15, 0.78, 0.07, 0.92)
            mesh.paint.append(pt)
            grid[(i, j)] = idx

    for j in range(len(outer_z) - 1):
        for i in range(len(outer_x) - 1):
            x0, x1 = outer_x[i], outer_x[i + 1]
            z0, z1 = outer_z[j], outer_z[j + 1]
            xm, zm = 0.5 * (x0 + x1), 0.5 * (z0 + z1)
            if (-46.0 <= xm <= 52.0) and (-13.8 <= zm <= 28.0):
                continue
            on_road = (-9.5 <= zm <= 0.0)
            uv = [(x0, z0), (x0, z1), (x1, z1), (x1, z0)]
            if on_road:
                points, paint = zip(*(pavement_point(x, z, False) for x, z in uv))
                pavement.quad(*points, "AsphaltRoad", uv=uv)
                pavement.paint.extend(paint)
            else:
                mesh.face((grid[(i, j)], grid[(i, j + 1)], grid[(i + 1, j + 1)], grid[(i + 1, j)]), "Ground", uv, shaded=True)

    mesh.export(folder, "UrbanTerrain")
    pavement.export(folder, "UrbanPavement")
    if ground_only:
        return

    marks = Mesh()
    for x in range(-44, 52, 6):
        marks.box(x + 1.5, 0.046, -4.75, 2.8, 0.008, 0.14, "TrafficPaint")
    for x in range(-44, 52, 8):
        marks.box(x + 3.5, 0.012, -0.35, 7.6, 0.006, 0.10, "TrafficPaint")
        marks.box(x + 3.5, 0.012, -9.15, 7.6, 0.006, 0.10, "TrafficPaint")
    marks.export(folder, "RoadMarkings")


# ---------------------------------------------------------------------------
# Architectural Wall-With-Openings & Storefront Builders (Real Cutouts)
# ---------------------------------------------------------------------------

def wall_with_cutouts(mesh, axis, plane_coord, outward_sign, u0, u1, y0, y1, openings, wall_mat, v_scale=2.0):
    """Build a solid exterior wall plane split cleanly around rectangular openings (windows/doors/loading bay).
    openings = list of (ua, ub, ya, yb) in local axis coordinates.
    """
    u_cuts = sorted({u0, u1} | {o[0] for o in openings} | {o[1] for o in openings})
    for a, b in zip(u_cuts, u_cuts[1:]):
        if b - a < 1e-4:
            continue
        mid = 0.5 * (a + b)
        spans = sorted((o[2], o[3]) for o in openings if o[0] <= mid <= o[1])
        yc = y0
        for sy0, sy1 in spans:
            if sy0 > yc + 1e-4:
                _wall_quad(mesh, axis, plane_coord, outward_sign, a, b, yc, sy0, wall_mat, v_scale)
            yc = max(yc, sy1)
        if yc < y1 - 1e-4:
            _wall_quad(mesh, axis, plane_coord, outward_sign, a, b, yc, y1, wall_mat, v_scale)


def _wall_quad(mesh, axis, c, sign, u0, u1, y0, y1, mat, v_scale):
    uv = [(u0, y0 * v_scale), (u1, y0 * v_scale), (u1, y1 * v_scale), (u0, y1 * v_scale)]
    if axis == "X":
        mesh.quad((c, y0, u0), (c, y0, u1), (c, y1, u1), (c, y1, u0), mat, uv, outward=(sign, 0, 0))
    else:
        mesh.quad((u0, y0, c), (u1, y0, c), (u1, y1, c), (u0, y1, c), mat, uv, outward=(0, 0, sign))


def add_recessed_window(mesh, axis, plane_coord, outward_sign, center_u, y0, width, height, *,
                        wall_mat="BrickWall", sill_mat="ConcreteTrim", frame_mat="FrameIron", glass_mat="UpperGlass"):
    """Build real 0.16m recessed opening reveals + concrete sill/lintel + sash frame + reflective glass."""
    hw = width * 0.5
    u0, u1 = center_u - hw, center_u + hw
    y1 = y0 + height
    rec = -0.16 * outward_sign
    gx = plane_coord + rec

        # Reveals (top, left, right)
    if axis == "X":
        c = plane_coord
        mesh.quad((c, y1, u0), (c, y1, u1), (gx, y1, u1), (gx, y1, u0), wall_mat, outward=(0, -1, 0))
        mesh.quad((c, y0, u0), (gx, y0, u0), (gx, y1, u0), (c, y1, u0), wall_mat, outward=(0, 0, 1))
        mesh.quad((gx, y0, u1), (c, y0, u1), (c, y1, u1), (gx, y1, u1), wall_mat, outward=(0, 0, -1))
        # Sill & lintel
        mesh.box(c + 0.05 * outward_sign, y0 - 0.05, center_u, 0.24, 0.10, width + 0.18, sill_mat)
        mesh.box(c + 0.04 * outward_sign, y1 + 0.11, center_u, 0.18, 0.22, width + 0.16, sill_mat)
        # Sash frame & glass inside recess
        fx = gx - 0.03 * outward_sign
        mesh.box(fx, y0 + height * 0.5, u0 + 0.04, 0.08, height, 0.08, frame_mat)
        mesh.box(fx, y0 + height * 0.5, u1 - 0.04, 0.08, height, 0.08, frame_mat)
        mesh.box(fx, y0 + 0.04, center_u, 0.08, 0.08, width, frame_mat)
        mesh.box(fx, y1 - 0.04, center_u, 0.08, 0.08, width, frame_mat)
        mesh.box(fx, y0 + height * 0.52, center_u, 0.08, 0.05, width, frame_mat)
        _wall_quad(mesh, "X", gx, outward_sign, u0 + 0.04, u1 - 0.04, y0 + 0.04, y1 - 0.04, glass_mat, 1.0)
    else:
        c = plane_coord
        mesh.quad((u0, y1, c), (u1, y1, c), (u1, y1, gx), (u0, y1, gx), wall_mat, outward=(0, -1, 0))
        mesh.quad((u0, y0, c), (u0, y0, gx), (u0, y1, gx), (u0, y1, c), wall_mat, outward=(1, 0, 0))
        mesh.quad((u1, y0, gx), (u1, y0, c), (u1, y1, c), (u1, y1, gx), wall_mat, outward=(-1, 0, 0))
        mesh.box(center_u, y0 - 0.05, c + 0.05 * outward_sign, width + 0.18, 0.10, 0.24, sill_mat)
        mesh.box(center_u, y1 + 0.11, c + 0.04 * outward_sign, width + 0.16, 0.22, 0.18, sill_mat)
        fz = gx - 0.03 * outward_sign
        mesh.box(u0 + 0.04, y0 + height * 0.5, fz, 0.08, height, 0.08, frame_mat)
        mesh.box(u1 - 0.04, y0 + height * 0.5, fz, 0.08, height, 0.08, frame_mat)
        mesh.box(center_u, y0 + 0.04, fz, width, 0.08, 0.08, frame_mat)
        mesh.box(center_u, y1 - 0.04, fz, width, 0.08, 0.08, frame_mat)
        mesh.box(center_u, y0 + height * 0.52, fz, width, 0.05, 0.08, frame_mat)
        _wall_quad(mesh, "Z", gx, outward_sign, u0 + 0.04, u1 - 0.04, y0 + 0.04, y1 - 0.04, glass_mat, 1.0)


def add_shopfront_bay(mesh, x_face, z_center, width, y_bottom, height, *,
                      frame_mat="FrameIron", glass_mat="ShopGlass", interior_mat="ShopInterior",
                      stall_mat="BrickWall", sill_mat="ConcreteTrim", is_door=False, v_scale=2.0):
    hw = width * 0.5
    sill_h = 0.0 if is_door else 0.56
    head_y = y_bottom + height - 0.15
    recess = 0.45 if not is_door else 0.72
    glass_x = x_face + recess - 0.06

    if sill_h > 0.02:
        mesh.box(x_face + 0.16, y_bottom + sill_h * 0.5, z_center, 0.32, sill_h, width, stall_mat, v_scale=v_scale)
        mesh.box(x_face + 0.08, y_bottom + sill_h + 0.04, z_center, 0.34, 0.08, width + 0.08, sill_mat)

    win_y0 = y_bottom + sill_h + (0.08 if sill_h > 0 else 0.0)
    win_h = head_y - win_y0
    win_yc = 0.5 * (win_y0 + head_y)

    mesh.quad((x_face + recess + 0.25, win_y0, z_center - hw),
              (x_face + recess + 0.25, win_y0, z_center + hw),
              (x_face + recess + 0.25, head_y, z_center + hw),
              (x_face + recess + 0.25, head_y, z_center - hw), interior_mat,
              [(0, 0), (width, 0), (width, win_h), (0, win_h)])
    mesh.quad((x_face, win_y0, z_center - hw), (x_face + recess + 0.25, win_y0, z_center - hw),
              (x_face + recess + 0.25, win_y0, z_center + hw), (x_face, win_y0, z_center + hw),
              sill_mat if is_door else interior_mat)
    mesh.quad((x_face, head_y, z_center + hw), (x_face + recess + 0.25, head_y, z_center + hw),
              (x_face + recess + 0.25, head_y, z_center - hw), (x_face, head_y, z_center - hw), interior_mat)
    mesh.quad((x_face, win_y0, z_center - hw), (x_face, head_y, z_center - hw),
              (x_face + recess + 0.25, head_y, z_center - hw), (x_face + recess + 0.25, win_y0, z_center - hw), stall_mat)
    mesh.quad((x_face + recess + 0.25, win_y0, z_center + hw), (x_face + recess + 0.25, head_y, z_center + hw),
              (x_face, head_y, z_center + hw), (x_face, win_y0, z_center + hw), stall_mat)

    if is_door:
        mesh.box(x_face - 0.12, y_bottom + 0.04, z_center, 0.45, 0.08, width + 0.14, sill_mat)

    fw = 0.065
    mesh.box(glass_x, win_yc, z_center - hw + fw * 0.5, 0.09, win_h, fw, frame_mat)
    mesh.box(glass_x, win_yc, z_center + hw - fw * 0.5, 0.09, win_h, fw, frame_mat)
    mesh.box(glass_x, head_y - fw * 0.5, z_center, 0.09, fw, width, frame_mat)
    mesh.box(glass_x, win_y0 + fw * 0.5, z_center, 0.09, fw, width, frame_mat)
    transom_y = min(head_y - 0.42, y_bottom + 2.45)
    mesh.box(glass_x, transom_y, z_center, 0.09, 0.055, width, frame_mat)
    if is_door:
        mesh.box(glass_x, 0.5 * (win_y0 + transom_y), z_center, 0.09, transom_y - win_y0, 0.08, frame_mat)
        for s in (-0.11, 0.11):
            mesh.box(glass_x - 0.06, y_bottom + 1.05, z_center + s, 0.04, 0.36, 0.025, sill_mat)
    else:
        divs = max(2, round(width / 1.15))
        for k in range(1, divs):
            mz = z_center - hw + width * (k / divs)
            mesh.box(glass_x, win_yc, mz, 0.08, win_h, 0.045, frame_mat)

    mesh.quad((glass_x, win_y0 + 0.04, z_center - hw + 0.04),
              (glass_x, win_y0 + 0.04, z_center + hw - 0.04),
              (glass_x, head_y - 0.04, z_center + hw - 0.04),
              (glass_x, head_y - 0.04, z_center - hw + 0.04), glass_mat,
              [(0, 0), (width, 0), (width, win_h), (0, win_h)])


# ---------------------------------------------------------------------------
# Hero Building 1: 2-Storey Red Brick Storefront + Post-Supported Verandah
# ---------------------------------------------------------------------------

def build_brick_verandah_building(folder):
    def make(lod1=False):
        m = Mesh()
        depth, width = 11.0, 14.0
        # Foundation plinth
        m.box(depth * 0.5, 0.04, 0.0, depth + 0.16, 0.42, width + 0.16, "ConcreteTrim")
        # Ground floor backing box
        m.box(depth * 0.5 + 0.40, 1.95, 0.0, depth - 0.80, 3.60, width - 0.04, "BrickWall", v_scale=2.0)

        # Ground floor front brick piers & lintel
        for pz in (-6.5, -2.15, 2.15, 6.5):
            m.box(0.28, 1.95, pz, 0.56, 3.60, 1.0, "BrickWall", v_scale=2.0)
        m.box(0.28, 3.55, 0.0, 0.58, 0.45, width, "BrickWall", v_scale=2.0)

        if not lod1:
            add_shopfront_bay(m, 0.0, -4.32, 3.35, 0.16, 3.30, stall_mat="BrickWall")
            add_shopfront_bay(m, 0.0, 0.0, 3.30, 0.16, 3.30, stall_mat="BrickWall", is_door=True)
            add_shopfront_bay(m, 0.0, 4.32, 3.35, 0.16, 3.30, stall_mat="BrickWall")
        else:
            m.quad((-0.02, 0.65, -6.0), (-0.02, 0.65, 6.0), (-0.02, 3.25, 6.0), (-0.02, 3.25, -6.0), "UpperGlass")

        # Sloped timber-soffit verandah awning projecting out to X = -3.45
        aw_x0, aw_x1 = -3.45, 0.05
        aw_y0, aw_y1 = 3.12, 3.72
        m.quad((aw_x0, aw_y0, -6.95), (aw_x0, aw_y0, 6.95), (aw_x1, aw_y1, 6.95), (aw_x1, aw_y1, -6.95), "MetalRoof", outward=(-0.17, 1.0, 0))
        m.quad((aw_x1, aw_y1 - 0.10, -6.95), (aw_x1, aw_y1 - 0.10, 6.95), (aw_x0, aw_y0 - 0.08, 6.95), (aw_x0, aw_y0 - 0.08, -6.95), "TimberSoffit", outward=(0.17, -1.0, 0))
        m.box(aw_x0 + 0.04, aw_y0 - 0.04, 0.0, 0.09, 0.18, width - 0.1, "FrameIron")
        for sz in (-6.92, 6.92):
            m.quad((aw_x0, aw_y0 - 0.08, sz), (aw_x1, aw_y1 - 0.10, sz), (aw_x1, aw_y1, sz), (aw_x0, aw_y0, sz), "FrameIron", outward=(0, 0, sz))

        for pz in (-6.4, -3.2, 0.0, 3.2, 6.4):
            m.box(-3.28, 0.06, pz, 0.22, 0.14, 0.22, "ConcreteTrim")
            m.box(-3.28, 1.50, pz, 0.13, 2.85, 0.13, "TimberSoffit" if not lod1 else "FrameIron")
            if not lod1:
                m.box(-3.28, 2.95, pz, 0.18, 0.12, 0.18, "FrameIron")

        for sz in (-3.4, 3.4):
            m.box(-3.32, 3.58, sz, 0.16, 0.72, 5.6, "SignBoard")
            m.box(-3.34, 3.96, sz, 0.20, 0.06, 5.7, "FrameIron")
            m.box(-3.34, 3.20, sz, 0.20, 0.06, 5.7, "FrameIron")

        # Upper storey walls (front has real window cutouts; sides & rear solid/cutout)
        win_zs = (-5.0, -1.68, 1.68, 5.0)
        front_ops = [(wz - 0.625, wz + 0.625, 4.65, 6.80) for wz in win_zs] if not lod1 else []
        wall_with_cutouts(m, "X", 0.0, -1, -7.0, 7.0, 3.70, 8.40, front_ops, "BrickWall", v_scale=2.0)
        if not lod1:
            for wz in win_zs:
                add_recessed_window(m, "X", 0.0, -1, wz, 4.65, 1.25, 2.15, wall_mat="BrickWall")
        else:
            for wz in win_zs:
                _wall_quad(m, "X", -0.02, -1, wz - 0.62, wz + 0.62, 4.65, 6.80, "UpperGlass", 1.0)

        rear_ops = [(-3.8, -2.6, 4.70, 6.50), (2.6, 3.8, 4.70, 6.50)] if not lod1 else []
        wall_with_cutouts(m, "X", depth, 1, -7.0, 7.0, 3.70, 8.40, rear_ops, "BrickWall", v_scale=2.0)
        if not lod1:
            add_recessed_window(m, "X", depth, 1, -3.2, 4.70, 1.2, 1.8, wall_mat="BrickWall")
            add_recessed_window(m, "X", depth, 1, 3.2, 4.70, 1.2, 1.8, wall_mat="BrickWall")
            m.box(depth + 0.04, 1.25, 0.0, 0.10, 2.2, 1.2, "FrameIron")
        wall_with_cutouts(m, "Z", -7.0, -1, 0.0, depth, 3.70, 8.40, [], "BrickWall", v_scale=2.0)
        wall_with_cutouts(m, "Z", 7.0, 1, 0.0, depth, 3.70, 8.40, [], "BrickWall", v_scale=2.0)

        for pz in (-6.7, -3.35, 0.0, 3.35, 6.7):
            m.box(-0.07, 6.05, pz, 0.14, 4.70, 0.48, "BrickWall", v_scale=2.0)

        # Decorative brick parapet cornice & pediment
        m.box(-0.10, 8.48, 0.0, 0.36, 0.24, width + 0.24, "ConcreteTrim")
        m.box(0.22, 8.95, 0.0, 0.44, 0.75, width, "BrickWall", v_scale=2.0)
        m.box(0.20, 9.38, 0.0, 0.50, 0.14, width + 0.18, "ConcreteTrim")
        m.box(0.22, 9.52, 0.0, 0.46, 0.78, 3.4, "BrickWall", v_scale=2.0)
        m.box(0.20, 9.96, 0.0, 0.52, 0.16, 3.6, "ConcreteTrim")
        for pz in (-6.7, 6.7):
            m.box(0.22, 9.58, pz, 0.50, 0.46, 0.62, "BrickWall", v_scale=2.0)
            m.box(0.22, 9.86, pz, 0.56, 0.12, 0.70, "ConcreteTrim")

        m.quad((0.5, 8.4, -6.9), (0.5, 8.4, 6.9), (5.5, 9.9, 6.9), (5.5, 9.9, -6.9), "MetalRoof", outward=(-0.3, 1.0, 0))
        m.quad((5.5, 9.9, -6.9), (5.5, 9.9, 6.9), (depth, 8.4, 6.9), (depth, 8.4, -6.9), "MetalRoof", outward=(0.3, 1.0, 0))
        m.tri((0.5, 8.4, -6.9), (depth, 8.4, -6.9), (5.5, 9.9, -6.9), "BrickWall", outward=(0, 0, -1))
        m.tri((0.5, 8.4, 6.9), (depth, 8.4, 6.9), (5.5, 9.9, 6.9), "BrickWall", outward=(0, 0, 1))
        return m

    return make(False).export(folder, "ShopBuilding_BrickVerandah_lod0"), make(True).export(folder, "ShopBuilding_BrickVerandah_lod1")


# ---------------------------------------------------------------------------
# Hero Building 2: 2.5-Storey Warm Cream Stucco Building with Upper Balcony
# ---------------------------------------------------------------------------

def build_stucco_balcony_building(folder):
    def make(lod1=False):
        m = Mesh()
        depth, width = 11.5, 14.0
        m.box(depth * 0.5, 0.04, 0.0, depth + 0.16, 0.42, width + 0.16, "ConcreteTrim")
        m.box(depth * 0.5 + 0.40, 2.0, 0.0, depth - 0.80, 3.70, width - 0.04, "StuccoWall")

        for pz in (-6.55, -2.2, 2.2, 6.55):
            m.box(0.28, 2.0, pz, 0.56, 3.70, 0.90, "StuccoWall")
            m.box(-0.04, 2.0, pz, 0.12, 3.70, 0.58, "ConcreteTrim")
        m.box(0.28, 3.65, 0.0, 0.58, 0.42, width, "StuccoWall")

        if not lod1:
            add_shopfront_bay(m, 0.0, -4.35, 3.45, 0.16, 3.40, stall_mat="StuccoWall", v_scale=1.0)
            add_shopfront_bay(m, 0.0, 0.0, 3.40, 0.16, 3.40, stall_mat="StuccoWall", v_scale=1.0)
            add_shopfront_bay(m, 0.0, 4.35, 3.45, 0.16, 3.40, stall_mat="StuccoWall", is_door=True, v_scale=1.0)
        else:
            m.quad((-0.02, 0.65, -6.0), (-0.02, 0.65, 6.0), (-0.02, 3.35, 6.0), (-0.02, 3.35, -6.0), "UpperGlass")

        # Recessed upper balcony bay (wall plane at X = 1.90)
        win_zs = (-4.4, 0.0, 4.4)
        bal_ops = [(wz - 0.75, wz + 0.75, 4.25, 6.80) for wz in win_zs] if not lod1 else []
        rear_ops = [(-4.2, -3.0, 4.65, 6.45), (3.0, 4.2, 4.65, 6.45)] if not lod1 else []
        wall_with_cutouts(m, "X", 1.90, -1, -7.0, 7.0, 3.85, 8.65, bal_ops, "StuccoWall", v_scale=1.0)
        wall_with_cutouts(m, "X", depth, 1, -7.0, 7.0, 0.16, 8.65, rear_ops, "StuccoWall", v_scale=1.0)
        wall_with_cutouts(m, "Z", -7.0, -1, 1.90, depth, 3.85, 8.65, [], "StuccoWall", v_scale=1.0)
        wall_with_cutouts(m, "Z", 7.0, 1, 1.90, depth, 3.85, 8.65, [], "StuccoWall", v_scale=1.0)
        if not lod1:
            add_recessed_window(m, "X", depth, 1, -3.6, 4.65, 1.2, 1.8, wall_mat="StuccoWall")
            add_recessed_window(m, "X", depth, 1, 3.6, 4.65, 1.2, 1.8, wall_mat="StuccoWall")
            m.box(depth + 0.04, 1.22, 0.0, 0.12, 2.15, 1.10, "FrameIron")
            m.box(depth + 0.06, 1.22, 0.0, 0.10, 2.05, 0.96, "MetalRoof")
        for sz in (-6.75, 6.75):
            m.box(0.95, 6.25, sz, 1.90, 4.80, 0.50, "StuccoWall")

        if not lod1:
            for wz in win_zs:
                add_recessed_window(m, "X", 1.90, -1, wz, 4.25, 1.50, 2.55, wall_mat="StuccoWall")
        else:
            for wz in win_zs:
                _wall_quad(m, "X", 1.88, -1, wz - 0.75, wz + 0.75, 4.25, 6.80, "UpperGlass", 1.0)

        # Cantilevered upper verandah balcony deck & roof
        m.box(-0.78, 3.84, 0.0, 1.66, 0.26, width, "ConcreteTrim")
        m.box(-0.78, 8.20, 0.0, 1.75, 0.30, width, "ConcreteTrim")
        for pz in (-6.5, -2.2, 2.2, 6.5):
            m.box(-1.50, 6.02, pz, 0.16, 4.10, 0.16, "TimberSoffit")
        m.box(-1.50, 4.92, 0.0, 0.09, 0.08, width - 0.5, "TimberSoffit")
        m.box(-1.50, 4.08, 0.0, 0.09, 0.08, width - 0.5, "TimberSoffit")
        if not lod1:
            for bz_i in range(-31, 32):
                bz = bz_i * 0.21
                m.box(-1.50, 4.50, bz, 0.04, 0.78, 0.04, "TimberSoffit")
        else:
            m.box(-1.50, 4.50, 0.0, 0.05, 0.80, width - 0.6, "TimberSoffit")

        # Stepped classical stucco parapet
        m.box(-0.12, 8.58, 0.0, 0.36, 0.42, width + 0.24, "ConcreteTrim")
        m.box(0.25, 9.25, 0.0, 0.50, 0.96, width, "StuccoWall")
        m.box(0.22, 9.80, 0.0, 0.58, 0.18, width + 0.16, "ConcreteTrim")
        m.box(0.25, 10.30, 0.0, 0.54, 0.92, 5.2, "StuccoWall")
        m.box(0.22, 10.82, 0.0, 0.62, 0.18, 5.45, "ConcreteTrim")
        m.quad((0.5, 8.65, -6.9), (0.5, 8.65, 6.9), (5.8, 10.2, 6.9), (5.8, 10.2, -6.9), "MetalRoof", outward=(-0.3, 1.0, 0))
        m.quad((5.8, 10.2, -6.9), (5.8, 10.2, 6.9), (depth, 8.65, 6.9), (depth, 8.65, -6.9), "MetalRoof", outward=(0.3, 1.0, 0))
        m.tri((0.5, 8.65, -6.9), (depth, 8.65, -6.9), (5.8, 10.2, -6.9), "StuccoWall", outward=(0, 0, -1))
        m.tri((0.5, 8.65, 6.9), (depth, 8.65, 6.9), (5.8, 10.2, 6.9), "StuccoWall", outward=(0, 0, 1))
        return m

    return make(False).export(folder, "ShopBuilding_StuccoBalcony_lod0"), make(True).export(folder, "ShopBuilding_StuccoBalcony_lod1")


# ---------------------------------------------------------------------------
# Hero Building 3: 2-Storey Corner Store + Service-Lane Loading Bay Facade
# ---------------------------------------------------------------------------

def build_corner_service_building(folder):
    def make(lod1=False):
        m = Mesh()
        depth, width = 12.5, 12.0
        # Plinth
        m.box(depth * 0.5, 0.04, 0.0, depth + 0.16, 0.42, width + 0.16, "ConcreteTrim")

        # Front (-X) ground piers & lintel
        for pz in (-5.55, -1.8, 1.8, 5.55):
            m.box(0.28, 1.95, pz, 0.56, 3.60, 0.88, "PaintedBrick", v_scale=2.0)
        m.box(0.28, 3.55, 0.0, 0.58, 0.45, width, "PaintedBrick", v_scale=2.0)
        m.box(0.10, 4.0, -5.85, 0.40, 7.75, 0.45, "ConcreteTrim")

        if not lod1:
            add_shopfront_bay(m, 0.0, -3.65, 2.95, 0.16, 3.30, stall_mat="PaintedBrick")
            add_shopfront_bay(m, 0.0, 0.0, 2.85, 0.16, 3.30, stall_mat="PaintedBrick", is_door=True)
            add_shopfront_bay(m, 0.0, 3.65, 2.95, 0.16, 3.30, stall_mat="PaintedBrick")
        else:
            m.quad((-0.02, 0.65, -5.2), (-0.02, 0.65, 5.2), (-0.02, 3.25, 5.2), (-0.02, 3.25, -5.2), "UpperGlass")

        # Shallower cantilevered awning (1.55m projection so Jacaranda tree never clips awning!) + timber soffit
        m.box(-0.78, 3.52, 0.0, 1.56, 0.16, width - 0.1, "MetalRoof")
        m.box(-0.78, 3.41, 0.0, 1.54, 0.08, width - 0.12, "TimberSoffit")
        m.box(-1.58, 3.48, 0.0, 0.08, 0.34, width - 0.05, "SignBoard")

        # Front upper wall with real window cutouts
        front_wzs = (-3.6, 0.0, 3.6)
        front_ops = [(wz - 0.625, wz + 0.625, 4.55, 6.60) for wz in front_wzs] if not lod1 else []
        wall_with_cutouts(m, "X", 0.0, -1, -6.0, 6.0, 3.70, 7.85, front_ops, "PaintedBrick", v_scale=2.0)
        if not lod1:
            for wz in front_wzs:
                add_recessed_window(m, "X", 0.0, -1, wz, 4.55, 1.25, 2.05, wall_mat="PaintedBrick")
        else:
            for wz in front_wzs:
                _wall_quad(m, "X", -0.02, -1, wz - 0.62, wz + 0.62, 4.55, 6.60, "UpperGlass", 1.0)

        # --- SERVICE LANE WALL (Z = -6.0, facing -Z -> world +X at yaw=-90) ---
        # Real openings for upper windows, roller loading bay, and service door!
        bay_x, bay_w, bay_h = 6.5, 2.90, 2.85
        svc_wxs = (2.5, 6.5, 10.2)
        svc_ops = [
            (bay_x - bay_w * 0.5, bay_x + bay_w * 0.5, 0.16, 0.16 + bay_h),  # Loading bay cutout
            (10.08, 11.12, 0.16, 2.28),                                       # Pedestrian service door cutout
        ]
        if not lod1:
            svc_ops.extend((wx - 0.59, wx + 0.59, 4.55, 6.50) for wx in svc_wxs)
        wall_with_cutouts(m, "Z", -6.0, -1, 0.0, depth, 0.16, 7.85, svc_ops, "PaintedBrick", v_scale=2.0)

        if not lod1:
            for wx in svc_wxs:
                add_recessed_window(m, "Z", -6.0, -1, wx, 4.55, 1.18, 1.95, wall_mat="PaintedBrick")
        else:
            for wx in svc_wxs:
                _wall_quad(m, "Z", -6.02, -1, wx - 0.58, wx + 0.58, 4.55, 6.50, "UpperGlass", 1.0)

        # Recessed dark loading bay interior + concrete apron + steel jambs + ribbed roller shutter!
        m.box(bay_x, 0.04, -6.65, bay_w + 0.70, 0.12, 1.35, "ConcreteTrim")
        # Bay interior dark cavity (0.6m deep) so partial-open shutter shows real interior depth
        m.quad((bay_x - bay_w * 0.5, 0.16, -5.40), (bay_x + bay_w * 0.5, 0.16, -5.40),
               (bay_x + bay_w * 0.5, 0.16 + bay_h, -5.40), (bay_x - bay_w * 0.5, 0.16 + bay_h, -5.40), "ShopInterior", outward=(0, 0, -1))
        m.quad((bay_x - bay_w * 0.5, 0.16, -6.0), (bay_x - bay_w * 0.5, 0.16, -5.40),
               (bay_x - bay_w * 0.5, 0.16 + bay_h, -5.40), (bay_x - bay_w * 0.5, 0.16 + bay_h, -6.0), "ConcreteTrim", outward=(1, 0, 0))
        m.quad((bay_x + bay_w * 0.5, 0.16, -5.40), (bay_x + bay_w * 0.5, 0.16, -6.0),
               (bay_x + bay_w * 0.5, 0.16 + bay_h, -6.0), (bay_x + bay_w * 0.5, 0.16 + bay_h, -5.40), "ConcreteTrim", outward=(-1, 0, 0))
        m.quad((bay_x - bay_w * 0.5, 0.16, -5.40), (bay_x - bay_w * 0.5, 0.16, -6.0),
               (bay_x + bay_w * 0.5, 0.16, -6.0), (bay_x + bay_w * 0.5, 0.16, -5.40), "ConcreteTrim", outward=(0, 1, 0))

        # Steel doorway frame + hooded shutter box + ribbed roller slats (open 0.55m at bottom!)
        m.box(bay_x - bay_w * 0.5 - 0.06, 1.60, -6.02, 0.12, bay_h + 0.1, 0.18, "FrameIron")
        m.box(bay_x + bay_w * 0.5 + 0.06, 1.60, -6.02, 0.12, bay_h + 0.1, 0.18, "FrameIron")
        m.box(bay_x, 3.12, -6.14, bay_w + 0.28, 0.36, 0.34, "FrameIron")
        slats = 4 if lod1 else 12
        for i in range(slats):
            sy = 0.72 + (i + 0.5) * ((bay_h - 0.70) / slats)
            m.box(bay_x, sy, -5.88, bay_w - 0.04, (bay_h - 0.74) / slats * 0.84, 0.06, "MetalRoof")

        # Pedestrian service door (recessed metal door + frame + threshold)
        m.box(10.6, 1.22, -5.98, 1.05, 2.15, 0.14, "FrameIron")
        m.box(10.6, 1.20, -5.94, 0.92, 2.05, 0.10, "MetalRoof")
        m.box(10.6, 0.18, -6.12, 1.12, 0.06, 0.26, "ConcreteTrim")
        # Electrical meter cabinet
        m.box(2.6, 1.55, -6.08, 0.62, 0.82, 0.20, "FrameIron")

        # Rear (+X) & South (+Z) walls
        wall_with_cutouts(m, "X", depth, 1, -6.0, 6.0, 0.16, 7.85, [], "PaintedBrick", v_scale=2.0)
        wall_with_cutouts(m, "Z", 6.0, 1, 0.0, depth, 0.16, 7.85, [], "PaintedBrick", v_scale=2.0)
        m.box(depth + 0.04, 1.22, -1.5, 0.10, 2.12, 1.05, "FrameIron")

        # Hipped corrugated metal roof with overhanging eaves & fascia
        ov = 0.50
        eave_y, ridge_y = 7.85, 9.95
        rx0, rx1 = 3.0, depth - 3.0
        x0, x1 = -ov, depth + ov
        z0, z1 = -width * 0.5 - ov, width * 0.5 + ov
        m.quad((x0, eave_y, z0), (x1, eave_y, z0), (rx1, ridge_y, 0), (rx0, ridge_y, 0), "MetalRoof", outward=(0, 1.0, -0.35))
        m.quad((x1, eave_y, z1), (x0, eave_y, z1), (rx0, ridge_y, 0), (rx1, ridge_y, 0), "MetalRoof", outward=(0, 1.0, 0.35))
        m.tri((x0, eave_y, z1), (x0, eave_y, z0), (rx0, ridge_y, 0), "MetalRoof", [(z1, 0), (z0, 0), (0, 3.0)], outward=(-0.55, 1.0, 0))
        m.tri((x1, eave_y, z0), (x1, eave_y, z1), (rx1, ridge_y, 0), "MetalRoof", [(z0, 0), (z1, 0), (0, 3.0)], outward=(0.55, 1.0, 0))
        m.box(depth * 0.5, eave_y - 0.10, z0 + 0.04, depth + ov * 2, 0.20, 0.08, "ConcreteTrim")
        m.box(depth * 0.5, eave_y - 0.10, z1 - 0.04, depth + ov * 2, 0.20, 0.08, "ConcreteTrim")
        m.box(x0 + 0.04, eave_y - 0.10, 0.0, 0.08, 0.20, width + ov * 2, "ConcreteTrim")
        m.box(x1 - 0.04, eave_y - 0.10, 0.0, 0.08, 0.20, width + ov * 2, "ConcreteTrim")
        return m

    return make(False).export(folder, "ShopBuilding_CornerService_lod0"), make(True).export(folder, "ShopBuilding_CornerService_lod1")


def build_context_shop_block(folder):
    def make(lod1=False):
        m = Mesh()
        depth, width = 10.5, 22.0
        m.box(depth * 0.5, 0.04, 0.0, depth + 0.12, 0.42, width + 0.12, "ConcreteTrim")
        # Ground floor backing + front piers
        m.box(depth * 0.5 + 0.25, 1.75, -5.5, depth - 0.5, 3.20, 10.8, "BrickWall", v_scale=2.0)
        m.box(depth * 0.5 + 0.25, 1.75, 5.5, depth - 0.5, 3.20, 10.8, "StuccoWall")
        # Upper walls with real front & rear window cutouts
        front_ops_a = [(wz - 0.58, wz + 0.58, 4.0, 5.65) for wz in (-8.4, -5.5, -2.6)] if not lod1 else []
        front_ops_b = [(wz - 0.58, wz + 0.58, 3.65, 5.10) for wz in (2.6, 5.5, 8.4)] if not lod1 else []
        wall_with_cutouts(m, "X", 0.0, -1, -10.9, -0.1, 3.30, 6.45, front_ops_a, "BrickWall", v_scale=2.0)
        wall_with_cutouts(m, "X", 0.0, -1, 0.1, 10.9, 3.30, 5.45, front_ops_b, "StuccoWall", v_scale=1.0)
        # Rear walls with service windows & doors so opposite blocks look finished from overview!
        rear_ops_a = [(-7.5, -6.3, 4.0, 5.5), (-3.5, -2.3, 4.0, 5.5)] if not lod1 else []
        rear_ops_b = [(2.3, 3.5, 3.8, 5.1), (6.3, 7.5, 3.8, 5.1)] if not lod1 else []
        wall_with_cutouts(m, "X", depth, 1, -10.9, -0.1, 3.30, 6.45, rear_ops_a, "BrickWall", v_scale=2.0)
        wall_with_cutouts(m, "X", depth, 1, 0.1, 10.9, 3.30, 5.45, rear_ops_b, "StuccoWall", v_scale=1.0)
        wall_with_cutouts(m, "Z", -10.9, -1, 0.0, depth, 3.30, 6.45, [], "BrickWall", v_scale=2.0)
        wall_with_cutouts(m, "Z", 10.9, 1, 0.0, depth, 3.30, 5.45, [], "StuccoWall", v_scale=1.0)
        m.box(depth + 0.04, 1.20, -5.5, 0.10, 2.1, 1.1, "FrameIron")
        m.box(depth + 0.04, 1.20, 5.5, 0.10, 2.1, 1.1, "FrameIron")

        if not lod1:
            for wz in (-8.4, -5.5, -2.6):
                add_recessed_window(m, "X", 0.0, -1, wz, 4.0, 1.16, 1.65, wall_mat="BrickWall")
            for wz in (2.6, 5.5, 8.4):
                add_recessed_window(m, "X", 0.0, -1, wz, 3.65, 1.16, 1.45, wall_mat="StuccoWall")
            for wz in (-6.9, -2.9):
                add_recessed_window(m, "X", depth, 1, wz, 4.0, 1.2, 1.5, wall_mat="BrickWall")
            for wz in (2.9, 6.9):
                add_recessed_window(m, "X", depth, 1, wz, 3.8, 1.2, 1.3, wall_mat="StuccoWall")

        # Parapets & awnings
        m.box(0.25, 6.7, -5.5, 0.45, 0.65, 10.8, "BrickWall", v_scale=2.0)
        m.box(0.25, 5.7, 5.5, 0.45, 0.55, 10.8, "StuccoWall")
        m.box(0.20, 7.05, -5.5, 0.52, 0.14, 11.0, "ConcreteTrim")
        m.box(0.20, 6.00, 5.5, 0.52, 0.14, 11.0, "ConcreteTrim")
        m.box(-1.45, 3.25, 0.0, 2.9, 0.16, width - 0.3, "MetalRoof")
        m.box(-1.45, 3.15, 0.0, 2.86, 0.06, width - 0.34, "TimberSoffit")
        m.box(-2.90, 3.18, 0.0, 0.12, 0.26, width - 0.3, "SignBoard")
        for pz in (-9.6, -5.4, -1.2, 2.8, 6.8, 9.8):
            m.box(-2.76, 1.50, pz, 0.12, 3.05, 0.12, "FrameIron")
        m.quad((-0.02, 0.65, -9.8), (-0.02, 0.65, -1.0), (-0.02, 2.95, -1.0), (-0.02, 2.95, -9.8), "UpperGlass")
        m.quad((-0.02, 0.65, 1.0), (-0.02, 0.65, 9.8), (-0.02, 2.95, 9.8), (-0.02, 2.95, 1.0), "UpperGlass")
        # Pitched roofs
        m.quad((0.4, 6.45, -10.9), (0.4, 6.45, 0.0), (5.2, 7.2, 0.0), (5.2, 7.2, -10.9), "MetalRoof", outward=(-0.15, 1.0, 0))
        m.quad((5.2, 7.2, -10.9), (5.2, 7.2, 0.0), (depth, 6.45, 0.0), (depth, 6.45, -10.9), "MetalRoof", outward=(0.15, 1.0, 0))
        m.tri((0.4, 6.45, -10.9), (depth, 6.45, -10.9), (5.2, 7.2, -10.9), "BrickWall", outward=(0, 0, -1))
        m.tri((0.4, 6.45, 0.0), (depth, 6.45, 0.0), (5.2, 7.2, 0.0), "BrickWall", outward=(0, 0, 1))
        m.quad((0.4, 5.45, 0.0), (0.4, 5.45, 10.9), (5.2, 6.2, 10.9), (5.2, 6.2, 0.0), "MetalRoof", outward=(-0.15, 1.0, 0))
        m.quad((5.2, 6.2, 0.0), (5.2, 6.2, 10.9), (depth, 5.45, 10.9), (depth, 5.45, 0.0), "MetalRoof", outward=(0.15, 1.0, 0))
        m.tri((0.4, 5.45, 0.0), (depth, 5.45, 0.0), (5.2, 6.2, 0.0), "StuccoWall", outward=(0, 0, -1))
        m.tri((0.4, 5.45, 10.9), (depth, 5.45, 10.9), (5.2, 6.2, 10.9), "StuccoWall", outward=(0, 0, 1))
        return m

    return make(False).export(folder, "ContextShopBlock_lod0"), make(True).export(folder, "ContextShopBlock_lod1")


# ---------------------------------------------------------------------------
# 8 Custom Close-Up Streetscape & Service-Alley Props (LOD0 + LOD1)
# ---------------------------------------------------------------------------

def build_drain_grate(folder):
    def make(lod1=False):
        m = Mesh()
        m.box(0.0, 0.08, 0.18, 1.24, 0.16, 0.36, "ConcreteTrim")
        m.box(0.0, -0.015, -0.22, 1.12, 0.03, 0.56, "ConcreteTrim")
        m.box(-0.51, 0.004, -0.22, 0.06, 0.025, 0.48, "FrameIron")
        m.box(0.51, 0.004, -0.22, 0.06, 0.025, 0.48, "FrameIron")
        bars = 4 if lod1 else 13
        for i in range(bars):
            bx = lerp(-0.43, 0.43, i / (bars - 1))
            m.box(bx, 0.008, -0.22, 0.032, 0.022, 0.44, "FrameIron")
        return m

    return make(False).export(folder, "DrainGrate_lod0"), make(True).export(folder, "DrainGrate_lod1")


def build_street_bench(folder):
    def make(lod1=False):
        m = Mesh()
        length = 1.85
        for sx in (-0.76, 0.76):
            m.box(sx, 0.22, -0.22, 0.06, 0.44, 0.06, "FrameIron")
            m.box(sx, 0.22, 0.22, 0.06, 0.44, 0.06, "FrameIron")
            m.box(sx, 0.42, 0.0, 0.055, 0.055, 0.52, "FrameIron")
            m.box(sx, 0.64, 0.24, 0.05, 0.46, 0.055, "FrameIron")
            if not lod1:
                m.box(sx, 0.60, 0.02, 0.055, 0.04, 0.44, "FrameIron")
                m.box(sx, 0.51, -0.18, 0.045, 0.18, 0.045, "FrameIron")
        slats = 2 if lod1 else 4
        for i in range(slats):
            sz = lerp(-0.18, 0.14, i / max(1, slats - 1))
            m.box(0.0, 0.455, sz, length, 0.032, 0.075, "TimberSoffit")
        bslats = 2 if lod1 else 3
        for i in range(bslats):
            sy = lerp(0.58, 0.82, i / max(1, bslats - 1))
            m.box(0.0, sy, 0.21, length, 0.075, 0.032, "TimberSoffit")
        return m

    return make(False).export(folder, "StreetBench_lod0"), make(True).export(folder, "StreetBench_lod1")


def build_street_trash_bin(folder):
    def make(lod1=False):
        m = Mesh()
        m.box(0.0, 0.04, 0.0, 0.56, 0.08, 0.56, "ConcreteTrim")
        m.box(0.0, 0.46, 0.0, 0.46, 0.78, 0.46, "FrameIron")
        if not lod1:
            for a in (-0.16, 0.0, 0.16):
                m.box(a, 0.46, -0.24, 0.08, 0.64, 0.025, "MetalRoof")
                m.box(a, 0.46, 0.24, 0.08, 0.64, 0.025, "MetalRoof")
                m.box(-0.24, 0.46, a, 0.025, 0.64, 0.08, "MetalRoof")
                m.box(0.24, 0.46, a, 0.025, 0.64, 0.08, "MetalRoof")
        for sx in (-0.21, 0.21):
            m.box(sx, 0.94, 0.0, 0.04, 0.22, 0.42, "FrameIron")
        m.box(0.0, 1.07, 0.0, 0.52, 0.07, 0.52, "FrameIron")
        return m

    return make(False).export(folder, "StreetTrashBin_lod0"), make(True).export(folder, "StreetTrashBin_lod1")


def build_street_lamp(folder):
    def make(lod1=False):
        m = Mesh()
        sides = 6 if lod1 else 10
        m.cylinder((0, 0.0, 0), (0, 0.65, 0), 0.18, 0.14, sides, "FrameIron")
        m.cylinder((0, 0.65, 0), (0, 1.10, 0), 0.13, 0.095, sides, "FrameIron")
        m.cylinder((0, 1.10, 0), (0, 5.40, 0), 0.085, 0.055, sides, "FrameIron")
        m.cylinder((0, 5.20, 0), (0, 5.55, -1.15), 0.045, 0.036, 6 if lod1 else 8, "FrameIron")
        if not lod1:
            m.cylinder((0, 4.75, 0), (0, 5.42, -0.75), 0.022, 0.022, 6, "FrameIron")
        m.box(0.0, 5.58, -1.22, 0.28, 0.12, 0.52, "FrameIron")
        m.box(0.0, 5.50, -1.25, 0.22, 0.06, 0.40, "SignBoard")
        return m

    return make(False).export(folder, "StreetLamp_lod0"), make(True).export(folder, "StreetLamp_lod1")


def build_exhaust_duct(folder):
    def make(lod1=False):
        m = Mesh()
        m.box(0.18, 2.60, 0.0, 0.42, 0.44, 0.44, "MetalRoof")
        m.box(0.34, 5.45, 0.0, 0.42, 5.95, 0.42, "MetalRoof")
        if not lod1:
            for fy in (3.2, 4.8, 6.4, 7.9):
                m.box(0.34, fy, 0.0, 0.48, 0.05, 0.48, "FrameIron")
                m.box(0.08, fy, 0.0, 0.18, 0.06, 0.54, "FrameIron")
        m.cylinder((0.34, 8.42, 0.0), (0.34, 8.65, 0.0), 0.16, 0.16, 8, "MetalRoof")
        m.cylinder((0.34, 8.68, 0.0), (0.34, 8.85, 0.0), 0.36, 0.04, 8, "MetalRoof")
        return m

    return make(False).export(folder, "ExhaustDuct_lod0"), make(True).export(folder, "ExhaustDuct_lod1")


def build_ac_condenser(folder):
    def make(lod1=False):
        m = Mesh()
        for bz in (-0.32, 0.32):
            m.box(0.20, -0.05, bz, 0.42, 0.04, 0.04, "FrameIron")
            m.box(0.02, -0.22, bz, 0.04, 0.36, 0.04, "FrameIron")
        m.box(0.22, 0.34, 0.0, 0.36, 0.68, 0.92, "ConcreteTrim")
        m.cylinder((0.39, 0.36, -0.14), (0.42, 0.36, -0.14), 0.24, 0.24, 8 if lod1 else 16, "FrameIron")
        if not lod1:
            for gy in (0.18, 0.27, 0.36, 0.45, 0.54):
                m.box(0.43, gy, -0.14, 0.02, 0.018, 0.44, "FrameIron")
            m.box(0.06, 0.24, 0.52, 0.08, 0.72, 0.08, "FrameIron")
        return m

    return make(False).export(folder, "ACCondenser_lod0"), make(True).export(folder, "ACCondenser_lod1")


def build_projecting_sign(folder):
    def make(lod1=False):
        m = Mesh()
        m.box(0.0, 0.0, 0.02, 0.14, 0.76, 0.04, "FrameIron")
        m.box(0.0, 0.32, -0.55, 0.05, 0.05, 1.12, "FrameIron")
        m.box(0.0, -0.32, -0.55, 0.05, 0.05, 1.12, "FrameIron")
        if not lod1:
            m.box(0.0, 0.14, -0.28, 0.035, 0.035, 0.52, "FrameIron")
        m.box(0.0, 0.0, -0.62, 0.07, 0.58, 0.88, "FrameIron")
        m.box(0.0, 0.0, -0.62, 0.085, 0.50, 0.80, "SignBoard")
        return m

    return make(False).export(folder, "ProjectingSign_lod0"), make(True).export(folder, "ProjectingSign_lod1")


def build_service_fence(folder):
    def make(lod1=False):
        m = Mesh()
        m.box(-1.45, 0.98, 0.0, 0.11, 2.04, 0.11, "TimberSoffit")
        m.box(1.45, 0.98, 0.0, 0.11, 2.04, 0.11, "TimberSoffit")
        m.box(0.0, 1.94, 0.0, 3.00, 0.07, 0.09, "FrameIron")
        m.box(0.0, 0.95, 0.0, 2.86, 1.88, 0.04, "MetalRoof")
        if not lod1:
            for rx in range(-12, 13, 2):
                m.box(rx * 0.11, 0.95, 0.0, 0.04, 1.86, 0.065, "MetalRoof")
        return m

    return make(False).export(folder, "ServiceFence_lod0"), make(True).export(folder, "ServiceFence_lod1")


def update_pavement_layout(layout):
    terrain = next(item for item in layout["parts"] if item["asset"] == "UrbanTerrain.fbx")
    terrain["materials"] = [slot for slot in terrain["materials"] if slot["slot"] != "AsphaltRoad"]
    terrain["keepGroundSlots"] = [slot for slot in terrain["keepGroundSlots"] if slot != "AsphaltRoad"]
    asphalt_colour = ASPHALT + "_Color.png"
    road = part("Asphalt carriageway", "terrain", "UrbanPavement.fbx", ground_layers=[
        surface("Asphalt", "#F2EFE9", asphalt_colour, ASPHALT + "_NormalGL.jpg", ASPHALT + "_Roughness.jpg",
                tile=0.25, strength=0.85),
        surface("Weathered asphalt", "#DED8D1", asphalt_colour, ASPHALT + "_NormalGL.jpg", ASPHALT + "_Roughness.jpg",
                tile=0.31, strength=0.70),
        ambient("Exposed aggregate", GRAVEL, "#8B8175", tile=1.50, strength=0.62),
    ])
    layout["parts"] = [item for item in layout["parts"] if item["asset"] != road["asset"]]
    layout["parts"].insert(1, road)

    detail_views = [
        dict(id="asphalt-close", eye=[40.4, 0.95, -3.4], look=[36.7, 0.03, -1.9], fov=48),
        dict(id="kerb-close", eye=[39.3, 0.57, -0.83], look=[37.35, 0.015, -0.10], fov=48),
        dict(id="verge-close", eye=[38.9, 0.87, 2.6], look=[37.0, 0.14, 5.35], fov=48),
    ]
    detail_ids = {view["id"] for view in detail_views}
    layout["views"] = [view for view in layout["views"] if view["id"] not in detail_ids] + detail_views

def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def prepare_pavement_colour():
    import numpy as np

    photo = bpy.data.images.load(str(ROOT / ASPHALT_SCAN))
    photo.colorspace_settings.name = "Non-Color"
    width, height = photo.size
    pixels = np.array(photo.pixels[:], dtype=np.float32).reshape(height, width, 4)
    rgb = pixels[:, :, :3]
    middle = float(np.median(rgb))
    # Calibrate the scan for the shared ground shader while retaining its aggregate and colour variation.
    rgb[:] = np.clip(1.48 * middle + 1.28 * (rgb - middle), 0, 1)
    output = bpy.data.images.new("Urban asphalt colour", width, height, alpha=False)
    output.colorspace_settings.name = "Non-Color"
    output.pixels.foreach_set(pixels.reshape(-1))
    output.file_format = "PNG"
    output.filepath_raw = str(ROOT / (ASPHALT + "_Color.png"))
    output.save()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", default="Assets/Art/EnvironmentPackages/UrbanMainStreet")
    parser.add_argument("--ground-only", action="store_true", help="Re-export only the two ground meshes and update an existing layout")
    parser.add_argument("--material-only", action="store_true", help="Use the pavement material without the physical recess or deposits")
    parser.add_argument("--prepare-pavement-colour", action="store_true", help="Calibrate the existing asphalt scan for the shared ground shader")
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    if args.prepare_pavement_colour:
        prepare_pavement_colour()
        return
    folder = ROOT / args.output
    folder.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)

    damage = not args.material_only
    build_urban_terrain(folder, damage, args.ground_only)
    if args.ground_only:
        layout_path = folder / "layout.json"
        layout = json.loads(layout_path.read_text(encoding="utf-8-sig"))
        update_pavement_layout(layout)
        write_json(layout_path, layout)
        sources_path = folder / "model-source.json"
        sources = json.loads(sources_path.read_text(encoding="utf-8-sig"))
        terrain_source = next(item for item in sources["models"] if "UrbanTerrain.fbx" in item["files"])
        terrain_source["files"] = sorted(set(terrain_source["files"]) | {"UrbanPavement.fbx"})
        write_json(sources_path, sources)
        return
    build_brick_verandah_building(folder)
    build_stucco_balcony_building(folder)
    build_corner_service_building(folder)
    build_context_shop_block(folder)
    build_drain_grate(folder)
    build_street_bench(folder)
    build_street_trash_bin(folder)
    build_street_lamp(folder)
    build_exhaust_duct(folder)
    build_ac_condenser(folder)
    build_projecting_sign(folder)
    build_service_fence(folder)

    ground_layers = [
        ambient("Soil", LOAM, "#8E7A64", tile=0.85, smoothness=0.14, strength=0.68),
        ambient("Turf", TURF, "#A4A778", tile=0.55, smoothness=0.14, strength=0.58),
        ambient("Gravel", GRAVEL, "#ACA79B", tile=0.72, smoothness=0.20, strength=0.72),
    ]
    terrain_mats = [
        surface("ConcreteCurb", "#D4CFC4", f"{CONCRETE_SF}_Color.jpg", f"{CONCRETE_SF}_NormalGL.jpg",
                tile=0.78, smoothness=0.24, strength=0.62),
        ambient("SidewalkPaving", PAVING, "#E7D5BA", tile=0.45, smoothness=0.22, strength=0.62),
        ambient("BrickEdge", BRICK, "#C9755D", tile=0.42, smoothness=0.20, strength=0.68, has_roughness=False),
    ]

    shop_mats = [
        ambient("BrickWall", BRICK, "#CE7E68", tile=0.42, smoothness=0.18, strength=0.74, has_roughness=False),
        ambient("StuccoWall", PLASTER, "#EFE1C6", tile=0.50, smoothness=0.18, strength=0.48, has_roughness=False),
        surface("PaintedBrick", "#EAE5DA", f"{PLASTER}_Color.jpg", f"{BRICK}_NormalGL.jpg",
                tile=0.42, smoothness=0.22, strength=0.62),
        surface("ConcreteTrim", "#DDD6C8", f"{CONCRETE_SF}_Color.jpg", f"{CONCRETE_SF}_NormalGL.jpg",
                tile=0.80, smoothness=0.24, strength=0.55),
        surface("MetalRoof", "#889199", CORRUGATED_COL, CORRUGATED_NOR,
                tile=1.10, smoothness=0.42, strength=0.72, metallic=0.32),
        polyhaven_rough("TimberSoffit", TIMBER, "2k", "#C4A07A", tile=0.50, smoothness=0.24, strength=0.66),
        polyhaven_rough("FrameIron", IRON, "1k", "#50545A", tile=1.0, smoothness=0.42, strength=0.58, metallic=0.48),
        surface("SignBoard", "#EDE7D2", f"{CONCRETE_SF}_Color.jpg", f"{CONCRETE_SF}_NormalGL.jpg",
                tile=0.90, smoothness=0.32, strength=0.24),
        surface("ShopInterior", "#2B2825", f"{CONCRETE_SF}_Color.jpg", f"{CONCRETE_SF}_NormalGL.jpg",
                tile=0.80, smoothness=0.12, strength=0.30),
        surface("ShopGlass", "#8BA4B4", smoothness=0.94, metallic=0.12, opacity=0.34),
        surface("UpperGlass", "#222E38", smoothness=0.92, metallic=0.12),
    ]

    prop_mats = [
        surface("ConcreteTrim", "#D8D2C6", f"{CONCRETE_SF}_Color.jpg", f"{CONCRETE_SF}_NormalGL.jpg",
                tile=0.85, smoothness=0.25, strength=0.58),
        polyhaven_rough("FrameIron", IRON, "1k", "#4E5258", tile=1.2, smoothness=0.44, strength=0.60, metallic=0.48),
        polyhaven_rough("TimberSoffit", TIMBER, "2k", "#C69D71", tile=0.65, smoothness=0.25, strength=0.65),
        surface("MetalRoof", "#98A0A7", CORRUGATED_COL, CORRUGATED_NOR,
                tile=1.10, smoothness=0.44, strength=0.68, metallic=0.38),
        surface("SignBoard", "#F0EAD6", f"{CONCRETE_SF}_Color.jpg", f"{CONCRETE_SF}_NormalGL.jpg",
                tile=1.0, smoothness=0.35, strength=0.22),
    ]

    parts = [
        part("Main street road, curbs, sidewalks, service lane and hills", "terrain", "UrbanTerrain.fbx",
             materials=terrain_mats, ground_layers=ground_layers,
             keep_ground=("ConcreteCurb", "SidewalkPaving", "BrickEdge")),
        part("Road lane markings", "context", "RoadMarkings.fbx",
             materials=[surface("TrafficPaint", "#E5E0D0", f"{CONCRETE_SF}_Color.jpg", f"{CONCRETE_SF}_NormalGL.jpg",
                                tile=0.8, smoothness=0.28, strength=0.28)]),

        # Hero Buildings along Z = 4.5 facing -Z (yaw = -90)
        part("Hero Building 1: Brick Verandah Shopfront", "context", "ShopBuilding_BrickVerandah_lod0.fbx",
             lod1="ShopBuilding_BrickVerandah_lod1.fbx", position=(-5.0, 0.16, 4.5), yaw=-90.0,
             materials=shop_mats, lod0_height=0.05),
        part("Hero Building 2: Stucco Balcony Commercial", "context", "ShopBuilding_StuccoBalcony_lod0.fbx",
             lod1="ShopBuilding_StuccoBalcony_lod1.fbx", position=(9.0, 0.16, 4.5), yaw=-90.0,
             materials=shop_mats, lod0_height=0.05),
        part("Hero Building 3: Corner Store & Loading Service Wall", "context", "ShopBuilding_CornerService_lod0.fbx",
             lod1="ShopBuilding_CornerService_lod1.fbx", position=(22.0, 0.16, 4.5), yaw=-90.0,
             materials=shop_mats, lod0_height=0.05),

        # Context Shopfront Blocks
        part("West Main Street Shopfront Block", "context", "ContextShopBlock_lod0.fbx",
             lod1="ContextShopBlock_lod1.fbx", position=(-24.0, 0.16, 4.5), yaw=-90.0,
             materials=shop_mats, lod0_height=0.04),
        part("South Side Opposite Shopfronts", "context", "ContextShopBlock_lod0.fbx",
             lod1="ContextShopBlock_lod1.fbx", position=(2.0, 0.16, -13.5), yaw=90.0,
             materials=shop_mats, lod0_height=0.04),
        part("South Side West Shopfronts", "context", "ContextShopBlock_lod0.fbx",
             lod1="ContextShopBlock_lod1.fbx", position=(-24.0, 0.16, -13.5), yaw=90.0,
             materials=shop_mats, lod0_height=0.04),
    ]

    house_placements = [
        ("Background House 1", "house_1s_90x126_hip.prefab", (-18.0, 0.14, 36.0), 0.0),
        ("Background House 2", "house_1s_115x161_gable.prefab", (4.0, 0.14, 37.0), 0.0),
        ("Background House 3", "house_2s_90x126_hip.prefab", (24.0, 0.14, 38.0), -90.0),
        ("Background House 4", "house_1s_115x161_gable.prefab", (-12.0, 0.14, -32.0), 180.0),
        ("Background House 5", "house_1s_90x126_hip.prefab", (14.0, 0.14, -33.0), 180.0),
    ]
    for hname, hprefab, hpos, hyaw in house_placements:
        parts.append(part(hname, "context", f"{HOUSES_DIR}/{hprefab}", position=hpos, yaw=hyaw,
                          source="Direction-2 Australian house kit (scripts/blender/build_house.py)"))

    for i, dx in enumerate((25.0, 1.5, -20.0), 1):
        parts.append(part(f"Curb Storm Drain Grate {i}", "landmark", "DrainGrate_lod0.fbx",
                          lod1="DrainGrate_lod1.fbx", position=(dx, 0.005, 0.0), yaw=0.0,
                          materials=prop_mats, lod0_height=0.04))

    for i, (bx, bz, byaw) in enumerate(((22.8, 2.55, 180.0), (7.2, 2.55, 180.0), (-7.8, 2.55, 180.0)), 1):
        parts.append(part(f"Timber & Iron Street Bench {i}", "landmark", "StreetBench_lod0.fbx",
                          lod1="StreetBench_lod1.fbx", position=(bx, 0.16, bz), yaw=byaw,
                          materials=prop_mats, lod0_height=0.05))

    for i, (tx, tz) in enumerate(((16.2, 1.95), (-0.5, 1.95), (10.5, -11.35)), 1):
        parts.append(part(f"Hooded Street Trash Bin {i}", "landmark", "StreetTrashBin_lod0.fbx",
                          lod1="StreetTrashBin_lod1.fbx", position=(tx, 0.16, tz), yaw=0.0 if tz > 0 else 180.0,
                          materials=prop_mats, lod0_height=0.04))

    for i, (lx, lz, lyaw) in enumerate(((26.8, 0.72, 0.0), (11.5, 0.72, 0.0), (-14.0, 0.72, 0.0),
                                        (20.0, -10.25, 180.0), (-8.0, -10.25, 180.0)), 1):
        parts.append(part(f"Main Street Lamp {i}", "landmark", "StreetLamp_lod0.fbx",
                          lod1="StreetLamp_lod1.fbx", position=(lx, 0.16, lz), yaw=lyaw,
                          materials=prop_mats, lod0_height=0.05))

    parts.append(part("Service Wall Exhaust Duct", "landmark", "ExhaustDuct_lod0.fbx",
                      lod1="ExhaustDuct_lod1.fbx", position=(28.0, 0.16, 14.4), yaw=0.0,
                      materials=prop_mats, lod0_height=0.04))

    for i, (ax, ay, az, ayaw) in enumerate((
        (28.0, 2.45, 8.6, 0.0),
        (28.0, 3.15, 15.6, 0.0),
        (20.5, 2.55, 17.0, -90.0),
    ), 1):
        parts.append(part(f"Wall-Mounted AC Condenser {i}", "landmark", "ACCondenser_lod0.fbx",
                          lod1="ACCondenser_lod1.fbx", position=(ax, ay, az), yaw=ayaw,
                          materials=prop_mats, lod0_height=0.04))

    for i, (sx, sy, sz) in enumerate(((25.8, 3.55, 4.5), (9.0, 3.65, 4.5), (-5.0, 3.45, 4.5)), 1):
        parts.append(part(f"Shopfront Projecting Sign {i}", "landmark", "ProjectingSign_lod0.fbx",
                          lod1="ProjectingSign_lod1.fbx", position=(sx, sy, sz), yaw=0.0,
                          materials=prop_mats, lod0_height=0.04))

    for i, (fx, fz, fyaw) in enumerate((
        (34.5, 18.5, 90.0), (34.5, 21.5, 90.0), (34.5, 24.5, 90.0),
        (31.5, 25.2, 0.0), (28.5, 25.2, 0.0), (25.5, 25.2, 0.0),
        (22.5, 25.2, 0.0), (19.5, 25.2, 0.0),
    ), 1):
        parts.append(part(f"Service Alley Fence {i}", "cluster", "ServiceFence_lod0.fbx",
                          lod1="ServiceFence_lod1.fbx", position=(fx, 0.14, fz), yaw=fyaw,
                          materials=prop_mats, lod0_height=0.04))

    for i, (px, pz, pyaw) in enumerate(((28.35, 4.10, 15.0), (-14.8, 3.4, 12.0), (27.5, -11.2, -170.0)), 1):
        parts.append(part(f"Wooden Utility Pole {i}", "landmark", f"{MODELS}/STR/str_utility_pole/wooden_power_pole_lod0.fbx",
                          lod1=f"{MODELS}/STR/str_utility_pole/wooden_power_pole_lod1.fbx",
                          position=(px, 0.14, pz), yaw=pyaw, scale=1.0,
                          source="DS-011 shared model STR/str_utility_pole"))

    for i, (px, py, pz, pyaw, slug) in enumerate((
        (29.2, 0.15, 13.2, 12.0, "pallet_standard_intact"),
        (29.22, 0.29, 13.25, 18.0, "pallet_worn_chipped"),
        (26.5, 0.15, 18.2, -78.0, "pallet_standard_intact"),
    ), 1):
        parts.append(part(f"Loading Bay Pallet {i}", "cluster", f"{MODELS}/CNT/cnt_supply_pallet/{slug}_lod0.fbx",
                          lod1=f"{MODELS}/CNT/cnt_supply_pallet/{slug}_lod1.fbx",
                          position=(px, py, pz), yaw=pyaw, scale=1.0,
                          source="DS-011 shared model CNT/cnt_supply_pallet"))

    for i, (dx, dz, dyaw) in enumerate(((28.8, 15.8, 25.0), (29.1, 16.5, -40.0), (23.0, 18.6, 80.0)), 1):
        parts.append(part(f"Service Alley Steel Drum {i}", "cluster", f"{MODELS}/CNT/cnt_steel_drum/ribbed_200L_upright_lod0.fbx",
                          lod1=f"{MODELS}/CNT/cnt_steel_drum/ribbed_200L_upright_lod1.fbx",
                          position=(dx, 0.15, dz), yaw=dyaw, scale=1.0,
                          source="DS-011 shared model CNT/cnt_steel_drum"))

    parts.append(part("Loading Bay Delivery Crate 1", "cluster", f"{MODELS}/CNT/cnt_wood_crate/framed_xbrace_1m.fbx",
                      position=(29.2, 0.43, 13.2), yaw=22.0, scale=0.72,
                      source="DS-011 shared model CNT/cnt_wood_crate"))
    parts.append(part("Service Wall Pipe Valve", "cluster", f"{MODELS}/MAC/mac_pipe_module/valve_wheel_unit_lod0.fbx",
                      lod1=f"{MODELS}/MAC/mac_pipe_module/valve_wheel_unit_lod1.fbx",
                      position=(24.5, 1.15, 16.95), yaw=0.0, scale=0.85,
                      source="DS-011 shared model MAC/mac_pipe_module"))

    # Street Trees scaled to 0.64..0.68 so canopy shades sidewalk cleanly without piercing awnings
    for i, (tx, tz, sc, tyaw) in enumerate((
        (20.2, 1.30, 0.63, 24.0),
        (5.2, 1.30, 0.68, 138.0),
        (-9.5, 1.30, 0.65, 252.0),
        (-24.5, 1.30, 0.66, 60.0),
        (18.0, -10.80, 0.66, 110.0),
        (0.0, -10.80, 0.64, 215.0),
        (-18.0, -10.80, 0.68, 305.0),
    ), 1):
        parts.append(part(f"Main Street Jacaranda Tree {i}", "landmark", STREET_TREE_PREFAB,
                          position=(tx, 0.10, tz), yaw=tyaw, scale=sc,
                          source="Poly Haven CC0 jacaranda_tree via StreetTreeJacaranda.prefab"))

    bank_layout = json.loads((ROOT / BANK_TREE_DIR / "layout.json").read_text(encoding="utf-8-sig"))["parts"]
    bank_tree = next(item for item in bank_layout if item["asset"] == "BankTree_lod0.fbx")
    rng = random.Random(2026)
    bg_tree_coords = [
        (38.0, 24.0, 1.35), (15.0, 30.0, 1.45), (-5.0, 32.0, 1.25), (-28.0, 28.0, 1.40),
        (32.0, -22.0, 1.30), (-4.0, -26.0, 1.45), (-32.0, -24.0, 1.35),
        (42.0, -36.0, 1.55), (-52.0, 14.0, 1.50), (-56.0, -16.0, 1.45),
        (-42.0, 45.0, 1.60), (-48.0, -45.0, 1.50), (32.0, 48.0, 1.55),
        (-62.0, 4.0, 1.55), (-65.0, -14.0, 1.50),
    ]
    for i, (tx, tz, sc) in enumerate(bg_tree_coords, 1):
        parts.append(part(f"Background Town Tree {i}", "cluster", f"{BANK_TREE_DIR}/{bank_tree['asset']}",
                          lod1=f"{BANK_TREE_DIR}/{bank_tree['lod1']}",
                          position=(tx, hill_height(tx, tz) - 0.05, tz), yaw=rng.uniform(0, 360), scale=sc,
                          materials=bank_tree["materials"],
                          source=bank_tree["source"]))
        parts[-1]["foliageSlots"] = bank_tree.get("foliageSlots", [])

    for i, (gx, gz, sc) in enumerate((
        (19.8, 1.00, 0.52), (20.5, 1.60, 0.48),
        (4.8, 1.00, 0.50), (5.5, 1.60, 0.46),
        (-9.9, 1.00, 0.52), (-9.2, 1.60, 0.46),
        (27.0, 26.2, 1.1), (30.5, 26.5, 1.2), (33.5, 26.3, 1.0),
        (26.0, -14.5, 1.1), (12.0, -14.8, 1.2), (-15.0, -14.6, 1.15),
    ), 1):
        parts.append(part(f"Verge Grass Tuft {i}", "cover",
                          f"{MODELS}/NAT/nat_grass_tussock/nat_grass_tussock__trailside_short_tuft_lod0.fbx",
                          lod1=f"{MODELS}/NAT/nat_grass_tussock/nat_grass_tussock__trailside_short_tuft_lod1.fbx",
                          position=(gx, 0.11, gz), yaw=rng.uniform(0, 360), scale=sc,
                          source="DS-011 shared model NAT/nat_grass_tussock"))

    views = [
        dict(id="ground", eye=[41.5, 1.68, -3.2], look=[14.5, 3.25, 8.2], fov=54),
        dict(id="overview", eye=[49.0, 22.0, -25.0], look=[6.0, 2.2, 5.5], fov=52),
    ]
    walk = [
        {"values": [-24.0, 0, 2.6]},
        {"values": [-14.0, 0, 2.6]},
        {"values": [-4.0, 0, 2.6]},
        {"values": [6.0, 0, 2.6]},
        {"values": [16.0, 0, 2.6]},
        {"values": [26.0, 0, 2.6]},
        {"values": [31.2, 0, 2.8]},
        {"values": [31.2, 0, 8.5]},
        {"values": [31.2, 0, 14.5]},
        {"values": [30.5, 0, 19.8]},
        {"values": [22.0, 0, 19.8]},
    ]
    layout_data = dict(
        label="地方都市の目抜き通り・店舗前と裏道",
        reference="https://commons.wikimedia.org/wiki/File:Baylis_Street,_Wagga_Wagga.jpg",
        views=views,
        walk=walk,
        parts=parts,
    )
    update_pavement_layout(layout_data)
    write_json(folder / "layout.json", layout_data)

    models = {}
    for item in layout_data["parts"]:
        if item["asset"].startswith("Assets/"):
            continue
        for f in (item["asset"], item.get("lod1", "")):
            if f:
                models.setdefault(item["source"], []).append(f)
    (folder / "model-source.json").write_text(
        json.dumps({
            "models": [
                {"files": sorted(set(files)), "origin": "original", "author": "VastCore",
                 "license": "project", "notes": src}
                for src, files in models.items()
            ]
        }, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
    )
    print(f"Wrote Round 2 layout.json with {len(parts)} parts.", flush=True)


if __name__ == "__main__":
    main()
