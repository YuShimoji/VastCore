"""Author the BasaltColumnCanyon (LOC-001) shared basalt column kit (Track A) and package layout (Track C, no C#).

Usage:
    # Track A only (shared kit under Assets/Art/Models/NAT/nat_basalt_column/)
    blender -b -t 4 --python scripts/build-basalt-column-canyon.py -- --kit-only

    # Full Track A + Track C build (package under Assets/Art/EnvironmentPackages/BasaltColumnCanyon)
    blender -b -t 4 --python scripts/build-basalt-column-canyon.py -- --output Assets/Art/EnvironmentPackages/BasaltColumnCanyon

Design anchor: board/locations/loc/LOC-001.jpg (approved target concept).
Left foreground: stepped dark basalt hexagonal terraces (walkable 40 m corridor) with wet waterline ledges,
fractured hex blocks and sparse crevice moss. Left wall: shadowed tall basalt column cliff.
Right wall: sunlit monumental vertical basalt columns rising above a low stepped toe.
Center: turquoise glacier-fed river with shallow refraction, bank reflections and a mid-distance whitewater riffle,
opening through a gentle bend to distant rolling basalt ridges under a clear pale-blue sky.
"""

import argparse
import hashlib
import importlib.util
import json
import math
from pathlib import Path
import random
import sys

import bpy
from mathutils import Vector
from mathutils.noise import noise

_spec = importlib.util.spec_from_file_location("rural_coastal", Path(__file__).with_name("build-rural-coastal.py"))
rc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(rc)
Mesh, part, surface, view, span, smooth, lerp = rc.Mesh, rc.part, rc.surface, rc.view, rc.span, rc.smooth, rc.lerp
write_json, source_manifests = rc.write_json, rc.source_manifests
ROOT = rc.ROOT

NAT = "Assets/Art/Models/NAT"
TEX = "Assets/Art/Textures/NAT"
DEC = "Assets/Art/Textures/DEC"
KIT_CATALOG = "nat_basalt_column"
KIT_DIR = ROOT / NAT / KIT_CATALOG

LOAM = f"{TEX}/grassland_loam_soil/Ground009_1K-JPG"
TURF = f"{TEX}/grassland_meadow_turf/Grass005_1K-JPG"
COBBLE = f"{TEX}/ganges_river_pebbles/ganges_river_pebbles"
CLIFF02 = f"{TEX}/coastal_cliff_02/coastal_cliff_02"
ROCK01 = f"{TEX}/rock_face_01/rock_face_01"
ROCK02 = f"{TEX}/rock_face_02/rock_face_02"
MOUNTAIN = f"{TEX}/mountainside/mountainside"
FOAM = f"{TEX}/coastal_water/CoastalFoam_Mask.png"

ORIGINAL = "VastCore original mesh; Blender 5.2 authoring in scripts/build-basalt-column-canyon.py"
KIT_SOURCE = "VastCore Track A basalt column kit (scripts/build-basalt-column-canyon.py) + Poly Haven CC0 PBR (coastal_cliff_02 / rock_face_01)"
SCAN = "Poly Haven CC0 photogrammetry scan via Track A asset kit (scripts/asset_kit_batch.py)"
TARGET = "board/locations/loc/LOC-001.jpg"


# ---------------------------------------------------------------- helpers

def n2(x, z, scale, seed=0.0):
    return noise(Vector((x * scale, z * scale, seed)))


def n3(x, y, z, scale, seed=0.0):
    return noise(Vector((x * scale + seed * 1.7, y * scale - seed * 0.9, z * scale + seed * 2.3)))


def bell(delta, radius):
    t = delta / radius
    return math.exp(-t * t)


def interp(table, z):
    if z <= table[0][0]:
        return table[0][1:]
    for (z0, *a), (z1, *b) in zip(table, table[1:]):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            t = t * t * (3.0 - 2.0 * t)
            return [lerp(u, v, t) for u, v in zip(a, b)]
    return table[-1][1:]


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


# ---------------------------------------------------------------- Track A: hexagonal basalt column generator

def add_basalt_column(
    mesh: Mesh,
    cx: float,
    cz: float,
    base_y: float,
    height_m: float,
    radius: float,
    rng: random.Random,
    *,
    sides: int = 6,
    tilt_x: float = 0.0,
    tilt_z: float = 0.0,
    top_slope_x: float = 0.0,
    top_slope_z: float = 0.0,
    surface_name: str = "BasaltColumnDry",
    wet_cut_y: float = -10.0,
    lod: int = 0,
    seed_offset: float = 0.0,
):
    """Build one sculpted basalt column with chamfered ribs, horizontal joint steps, tilted conchoidal cap and real-scale UVs.

    Avoids axis-aligned boxes: rotated polygon profile, slight column lean, tilted fractured cap, and micro surface displacement.
    """
    if height_m < 0.28:
        return

    # Rotate column away from world X/Z axes so side faces never bunch on axis-aligned normals.
    base_rot = rng.uniform(0.18, 0.95) + rng.randint(0, sides - 1) * (math.tau / sides)
    angles = []
    radii = []
    for i in range(sides):
        a = base_rot + (math.tau * i) / sides + rng.uniform(-0.11, 0.11)
        r = radius * rng.uniform(0.87, 1.13)
        angles.append(a)
        radii.append(r)

    # For LOD0, insert a tight chamfer pair around each polygon corner so crisp edge highlights catch sunlight.
    profile = []
    if lod == 0:
        chamfer_frac = 0.11
        for i in range(sides):
            i_prev = (i - 1) % sides
            i_next = (i + 1) % sides
            p_prev = Vector((math.cos(angles[i_prev]) * radii[i_prev], math.sin(angles[i_prev]) * radii[i_prev]))
            p_curr = Vector((math.cos(angles[i]) * radii[i], math.sin(angles[i]) * radii[i]))
            p_next = Vector((math.cos(angles[i_next]) * radii[i_next], math.sin(angles[i_next]) * radii[i_next]))
            p_a = p_curr.lerp(p_prev, chamfer_frac)
            p_b = p_curr.lerp(p_next, chamfer_frac)
            profile.append((p_a.x, p_a.y))
            profile.append((p_b.x, p_b.y))
    else:
        for i in range(sides):
            profile.append((math.cos(angles[i]) * radii[i], math.sin(angles[i]) * radii[i]))

    n_ring = len(profile)
    # Perimeter distance for real-scale U coordinate (metres * 0.42 -> ~2.4 m PBR tile).
    uv_scale = 0.42
    perim = [0.0]
    for i in range(n_ring):
        x0, z0 = profile[i]
        x1, z1 = profile[(i + 1) % n_ring]
        perim.append(perim[-1] + math.hypot(x1 - x0, z1 - z0))

    # Build vertical joint levels (horizontal cross-joints: finer on short near terraces, broader on tall 18m walls).
    if lod == 0:
        joint_step = rng.uniform(1.75, 2.65) if height_m > 7.0 else rng.uniform(0.95, 1.45)
    else:
        joint_step = rng.uniform(3.2, 4.8) if height_m > 7.0 else rng.uniform(2.0, 3.0)
    ys = [0.0]
    y_cur = 0.0
    joint_indices = set()
    while y_cur + joint_step < height_m - 0.22:
        y_cur += joint_step * rng.uniform(0.78, 1.24)
        if lod == 0:
            # Narrow notch around horizontal fracture joint
            ys.append(max(ys[-1] + 0.04, y_cur - 0.05))
            joint_indices.add(len(ys))
            ys.append(y_cur)
            ys.append(min(height_m - 0.14, y_cur + 0.05))
        else:
            ys.append(y_cur)
    if lod == 0 and height_m - ys[-1] > 0.12:
        # Top edge chamfer ring
        ys.append(height_m - 0.075)
    ys.append(height_m)

    # Slight taper and surface displacement per ring
    rings = []
    ring_heights = []
    ring_surfaces = []
    u_offset = rng.uniform(0.0, 2.0)
    v_offset = rng.uniform(0.0, 2.0)

    for r_idx, y_rel in enumerate(ys):
        t_h = y_rel / max(height_m, 0.01)
        is_joint = r_idx in joint_indices
        is_top_lip = (r_idx == len(ys) - 1)
        # Minimal taper so tall canyon walls stay tightly interlocked without gaps
        scale_r = 1.0 - 0.008 * t_h
        if is_joint:
            scale_r *= rng.uniform(0.94, 0.97)
        if is_top_lip and lod == 0:
            scale_r *= 0.94

        row = []
        y_avg = 0.0
        for p_idx, (px, pz) in enumerate(profile):
            rx = px * scale_r
            rz = pz * scale_r
            # Apply top fracture plane tilt gradually near top, and column lean across full height
            top_blend = smooth(0.72, 1.0, t_h)
            y_local = base_y + y_rel + (rx * top_slope_x + rz * top_slope_z) * top_blend
            wx = cx + rx + tilt_x * y_rel
            wz = cz + rz + tilt_z * y_rel
            # Rock surface micro-displacement along radial direction
            disp = 0.022 * n3(wx, y_local, wz, 1.65, seed_offset) + 0.010 * n3(wx, y_local, wz, 4.3, seed_offset + 5.1)
            if is_top_lip:
                disp *= 0.45
            rad_len = max(1e-4, math.hypot(rx, rz))
            wx += (rx / rad_len) * disp
            wz += (rz / rad_len) * disp
            if is_top_lip:
                y_local += 0.028 * n2(wx, wz, 2.1, seed_offset + 9.3)
            row.append(mesh.vertex((wx, y_local, wz)))
            y_avg += y_local
        rings.append(row)
        y_avg /= n_ring
        ring_heights.append(y_rel)
        ring_surfaces.append("BasaltColumnWet" if y_avg <= wet_cut_y else surface_name)

    # Side quads
    for r_idx in range(len(rings) - 1):
        a = rings[r_idx]
        b = rings[r_idx + 1]
        v0 = v_offset + ring_heights[r_idx] * uv_scale
        v1 = v_offset + ring_heights[r_idx + 1] * uv_scale
        mat = ring_surfaces[r_idx]
        for i in range(n_ring):
            ni = (i + 1) % n_ring
            u0 = u_offset + perim[i] * uv_scale
            u1 = u_offset + perim[i + 1] * uv_scale
            # Hard-edged columnar facets look crisp with flat shading on LOD0 bevels
            mesh.face((a[i], b[i], b[ni], a[ni]), mat, uv=[(u0, v0), (u0, v1), (u1, v1), (u1, v0)], shaded=False)

    # Fractured cap (conchoidal center vertex tilted with top_slope)
    top_ring = rings[-1]
    top_y_center = base_y + height_m + rng.uniform(-0.035, 0.045)
    top_cx = cx + tilt_x * height_m
    top_cz = cz + tilt_z * height_m
    cap_mat = "BasaltColumnWet" if top_y_center <= wet_cut_y else surface_name
    c_idx = mesh.vertex((top_cx, top_y_center, top_cz))
    for i in range(n_ring):
        ni = (i + 1) % n_ring
        p0 = mesh.points[top_ring[i]]
        p1 = mesh.points[top_ring[ni]]
        uv = [
            (top_cx * uv_scale, top_cz * uv_scale),
            (p1[0] * uv_scale, p1[2] * uv_scale),
            (p0[0] * uv_scale, p0[2] * uv_scale),
        ]
        # Winding (c, ni, i) gives upward (+Y) outward normal after Mesh.export's axis conversion
        mesh.face((c_idx, top_ring[ni], top_ring[i]), cap_mat, uv=uv, shaded=False)


def add_fallen_hex_segment(
    mesh: Mesh,
    pos: tuple,
    length: float,
    radius: float,
    yaw: float,
    pitch: float,
    roll: float,
    rng: random.Random,
    *,
    surface_name: str = "BasaltColumnDry",
    lod: int = 0,
):
    """Build a fallen broken hexagonal column segment lying at an angle on terraces or talus."""
    sides = 6
    cy, sy = math.cos(yaw), math.sin(yaw)
    cp, sp = math.cos(pitch), math.sin(pitch)
    cr, sr = math.cos(roll), math.sin(roll)

    def xform(lx, ly, lz):
        # Local Y is along the column length; rotate by roll(Z), pitch(X), yaw(Y)
        x1 = lx * cr - ly * sr
        y1 = lx * sr + ly * cr
        z1 = lz
        y2 = y1 * cp - z1 * sp
        z2 = y1 * sp + z1 * cp
        x3 = x1 * cy + z2 * sy
        z3 = -x1 * sy + z2 * cy
        return (pos[0] + x3, pos[1] + y2, pos[2] + z3)

    base_rot = rng.uniform(0.15, 0.9)
    angles = [base_rot + math.tau * i / sides + rng.uniform(-0.08, 0.08) for i in range(sides)]
    radii = [radius * rng.uniform(0.88, 1.12) for _ in range(sides)]

    profile = []
    if lod == 0:
        for i in range(sides):
            ip, inx = (i - 1) % sides, (i + 1) % sides
            pp = Vector((math.cos(angles[ip]) * radii[ip], math.sin(angles[ip]) * radii[ip]))
            pc = Vector((math.cos(angles[i]) * radii[i], math.sin(angles[i]) * radii[i]))
            pn = Vector((math.cos(angles[inx]) * radii[inx], math.sin(angles[inx]) * radii[inx]))
            pa = pc.lerp(pp, 0.12)
            pb = pc.lerp(pn, 0.12)
            profile.extend([(pa.x, pa.y), (pb.x, pb.y)])
    else:
        profile = [(math.cos(angles[i]) * radii[i], math.sin(angles[i]) * radii[i]) for i in range(sides)]

    n_ring = len(profile)
    y_levels = [-length * 0.5, -length * 0.44, 0.0, length * 0.44, length * 0.5] if lod == 0 else [-length * 0.5, length * 0.5]
    rings = []
    for k, ly in enumerate(y_levels):
        sc = 0.92 if (lod == 0 and (k == 0 or k == len(y_levels) - 1)) else 1.0
        row = []
        for px, pz in profile:
            slant = (0.14 * px - 0.10 * pz) if ly > 0 else (-0.11 * px + 0.09 * pz)
            wx, wy, wz = xform(px * sc, ly + slant, pz * sc)
            wx += 0.015 * n3(wx, wy, wz, 2.5, yaw)
            wy += 0.015 * n3(wx, wy, wz, 2.5, pitch + 3.1)
            wz += 0.015 * n3(wx, wy, wz, 2.5, roll + 7.2)
            row.append(mesh.vertex((wx, wy, wz)))
        rings.append(row)

    uv_s = 0.48
    for r_idx in range(len(rings) - 1):
        a, b = rings[r_idx], rings[r_idx + 1]
        v0, v1 = y_levels[r_idx] * uv_s, y_levels[r_idx + 1] * uv_s
        for i in range(n_ring):
            ni = (i + 1) % n_ring
            u0, u1 = (i / n_ring) * radius * math.tau * uv_s, ((i + 1) / n_ring) * radius * math.tau * uv_s
            mesh.face((a[i], b[i], b[ni], a[ni]), surface_name, uv=[(u0, v0), (u0, v1), (u1, v1), (u1, v0)], shaded=False)

    # Both end caps (outward normals after Mesh.export axis conversion)
    for end_idx, flip in ((0, True), (-1, False)):
        ring = rings[end_idx]
        c_pt = xform(0.0, y_levels[end_idx] + (0.025 if not flip else -0.025), 0.0)
        ci = mesh.vertex(c_pt)
        for i in range(n_ring):
            ni = (i + 1) % n_ring
            tri = (ci, ring[i], ring[ni]) if flip else (ci, ring[ni], ring[i])
            mesh.face(tri, surface_name, shaded=False)


def hex_grid_points(nx, nz, spacing):
    pts = []
    row_dz = spacing * 0.8660254
    for iz in range(nz):
        z = (iz - (nz - 1) * 0.5) * row_dz
        x_off = (spacing * 0.5) if (iz % 2 == 1) else 0.0
        for ix in range(nx):
            x = (ix - (nx - 1) * 0.5) * spacing + x_off
            pts.append((ix, iz, x, z))
    return pts


def build_kit_tall_wall(lod: int) -> Mesh:
    """Monumental tightly-packed vertical basalt column wall (~11.5 m wide x 4.6 m deep x 20 m tall)."""
    rng = random.Random(1011)
    mesh = Mesh()
    spacing = 0.94
    for ix, iz, x, z in hex_grid_points(12, 4, spacing):
        edge_t = abs(x) / 5.7
        if edge_t > 0.92 and iz == 0:
            continue
        jx = x + rng.uniform(-0.04, 0.04)
        jz = z + rng.uniform(-0.04, 0.04)
        # Tightly interlocked basalt wall: stepped front ledges, solid monumental upper rim
        if iz == 0:
            h = rng.uniform(3.2, 11.8) * (1.0 - 0.16 * edge_t * edge_t)
        elif iz == 1:
            h = rng.uniform(13.8, 18.2) * (1.0 - 0.10 * edge_t * edge_t)
        else:
            h = rng.uniform(17.6, 20.4) * (1.0 - 0.06 * edge_t * edge_t)
        r = rng.uniform(0.55, 0.65)
        add_basalt_column(
            mesh, jx, jz, -0.4, h + 0.4, r, rng,
            sides=6 if rng.random() > 0.14 else 5,
            tilt_x=rng.uniform(-0.010, 0.010),
            tilt_z=rng.uniform(-0.012, 0.012),
            top_slope_x=rng.uniform(-0.22, 0.22),
            top_slope_z=rng.uniform(-0.24, 0.24),
            surface_name="BasaltColumnDry",
            wet_cut_y=1.15,
            lod=lod,
            seed_offset=ix * 1.3 + iz * 4.7,
        )
    return mesh


def build_kit_stepped_terrace(lod: int) -> Mesh:
    """Walkable tightly-interlocked stepped hexagonal terrace (~7.5 m wide x 6.0 m deep x 3.6 m high)."""
    rng = random.Random(2023)
    mesh = Mesh()
    spacing = 0.92
    for ix, iz, x, z in hex_grid_points(8, 6, spacing):
        jx = x + rng.uniform(-0.04, 0.04)
        jz = z + rng.uniform(-0.04, 0.04)
        u_side = smooth(3.4, -3.4, jx)
        tier = round(u_side * 4.2) / 4.2
        h = 0.55 + tier * 2.85 + rng.uniform(-0.16, 0.20)
        if u_side < 0.15 and rng.random() < 0.26:
            continue
        r = rng.uniform(0.52, 0.61)
        add_basalt_column(
            mesh, jx, jz, -0.5, h + 0.5, r, rng,
            sides=6 if rng.random() > 0.16 else 5,
            tilt_x=rng.uniform(-0.010, 0.010),
            tilt_z=rng.uniform(-0.010, 0.010),
            top_slope_x=rng.uniform(-0.14, 0.14),
            top_slope_z=rng.uniform(-0.14, 0.14),
            surface_name="BasaltColumnDry",
            wet_cut_y=1.05,
            lod=lod,
            seed_offset=ix * 2.1 + iz * 3.9,
        )
    return mesh


def build_kit_fractured_toe(lod: int) -> Mesh:
    """Waterline fractured and leaning basalt toe cluster (~4.8 m x 3.8 m x 2.6 m)."""
    rng = random.Random(3037)
    mesh = Mesh()
    spacing = 0.88
    for ix, iz, x, z in hex_grid_points(5, 4, spacing):
        dist = math.hypot(x * 0.75, z)
        if dist > 2.2 and rng.random() < 0.40:
            continue
        jx = x + rng.uniform(-0.06, 0.06)
        jz = z + rng.uniform(-0.06, 0.06)
        h = lerp(2.5, 0.65, smooth(0.2, 2.3, dist)) + rng.uniform(-0.22, 0.28)
        r = rng.uniform(0.46, 0.58)
        add_basalt_column(
            mesh, jx, jz, -0.4, max(0.55, h + 0.4), r, rng,
            sides=6 if rng.random() > 0.2 else 5,
            tilt_x=rng.uniform(-0.07, 0.07),
            tilt_z=rng.uniform(-0.07, 0.07),
            top_slope_x=rng.uniform(-0.26, 0.26),
            top_slope_z=rng.uniform(-0.26, 0.26),
            surface_name="BasaltColumnDry",
            wet_cut_y=1.25,
            lod=lod,
            seed_offset=ix * 3.1 + iz * 6.3,
        )
    return mesh


def build_kit_overhang_buttress(lod: int) -> Mesh:
    """Tightly-packed gently leaning basalt column buttress (~9.5 m x 5.0 m x 16.5 m)."""
    rng = random.Random(4049)
    mesh = Mesh()
    spacing = 0.94
    for ix, iz, x, z in hex_grid_points(10, 4, spacing):
        edge_t = abs(x) / 4.8
        if edge_t > 0.90 and iz == 0:
            continue
        jx = x + rng.uniform(-0.04, 0.04)
        jz = z + rng.uniform(-0.04, 0.04)
        h = (6.5 + iz * 3.3 + rng.uniform(-0.9, 1.4)) * (1.0 - 0.12 * edge_t * edge_t)
        r = rng.uniform(0.54, 0.64)
        add_basalt_column(
            mesh, jx, jz, -0.4, h + 0.4, r, rng,
            sides=6 if rng.random() > 0.15 else 5,
            tilt_x=rng.uniform(-0.02, 0.02),
            tilt_z=-0.042 + rng.uniform(-0.018, 0.015),
            top_slope_x=rng.uniform(-0.24, 0.24),
            top_slope_z=rng.uniform(-0.26, 0.26),
            surface_name="BasaltColumnDry",
            wet_cut_y=1.0,
            lod=lod,
            seed_offset=ix * 1.9 + iz * 5.2,
        )
    return mesh


def build_kit_fallen_blocks(lod: int) -> Mesh:
    """Cluster of broken hexagonal basalt column segments scattered on terraces (~3.4 m x 2.8 m x 1.0 m)."""
    rng = random.Random(5051)
    mesh = Mesh()
    specs = [
        ((-0.75, 0.30, -0.45), 1.05, 0.36, 0.45, 1.38, 0.25),
        ((0.45, 0.28, -0.20), 0.92, 0.34, 1.95, 1.48, -0.18),
        ((-0.10, 0.44, 0.35), 1.18, 0.38, 2.70, 1.26, 0.34),
        ((0.95, 0.24, 0.55), 0.78, 0.31, 0.92, 1.52, -0.12),
        ((-1.15, 0.22, 0.42), 0.85, 0.32, 3.60, 1.42, 0.20),
        ((0.15, 0.62, -0.05), 0.76, 0.33, 5.10, 1.18, -0.35),
        ((-0.42, 0.24, 0.95), 0.72, 0.29, 2.15, 1.50, 0.14),
    ]
    for pos, length, radius, yaw, pitch, roll in specs:
        add_fallen_hex_segment(mesh, pos, length, radius, yaw, pitch, roll, rng,
                               surface_name="BasaltColumnDry", lod=lod)
    return mesh


KIT_BUILDERS = [
    ("tall_wall_cluster", build_kit_tall_wall, "landmark",
     "tall vertical basalt column wall cluster, 11 x 4.5 x 19 m (canyon walls, cliff faces)"),
    ("stepped_terrace", build_kit_stepped_terrace, "cluster",
     "walkable stepped hexagonal basalt terrace, 7.5 x 6.0 x 3.6 m (foreground steps, river banks)"),
    ("fractured_toe_cluster", build_kit_fractured_toe, "cover",
     "waterline fractured and leaning basalt toe cluster, 4.8 x 3.8 x 2.6 m (river margin, wet toe)"),
    ("overhang_buttress", build_kit_overhang_buttress, "landmark",
     "gently leaning basalt column buttress, 9.5 x 5.0 x 15 m (canyon bends, upper cliff shoulders)"),
    ("fallen_hex_blocks", build_kit_fallen_blocks, "cover",
     "scattered broken hexagonal basalt segments, 3.4 x 2.8 x 1.0 m (terrace debris, talus transition)"),
]


def basalt_materials(dry_tint="#8E9296", wet_tint="#495057", dry_smooth=0.18, wet_smooth=0.46):
    return [
        surface(
            "BasaltColumnDry", dry_tint,
            f"{CLIFF02}_diff_2k.jpg", f"{CLIFF02}_nor_gl_2k.jpg", f"{CLIFF02}_arm_2k.jpg",
            1.0, dry_smooth, 0.95,
        ) | {"packed": True},
        surface(
            "BasaltColumnWet", wet_tint,
            f"{ROCK01}_Color.jpg", f"{ROCK01}_NormalGL.jpg", f"{ROCK01}_arm.png",
            1.0, wet_smooth, 0.92,
        ) | {"packed": True},
    ]


def build_shared_kit():
    """Export all Track A basalt column kit FBXs (LOD0 + LOD1) and update Assets/Art/Models/model-source.json."""
    KIT_DIR.mkdir(parents=True, exist_ok=True)
    kit_records = []
    for variant, fn, layout_role, role_desc in KIT_BUILDERS:
        for lod in (0, 1):
            stem = f"{KIT_CATALOG}__{variant}_lod{lod}"
            mesh = fn(lod)
            mesh.export(KIT_DIR, stem)
            fbx_path = KIT_DIR / f"{stem}.fbx"
            rel_fbx = f"NAT/{KIT_CATALOG}/{stem}.fbx"
            # Count triangles roughly from faces (quads=2, tris=1)
            tris = sum(2 if len(f) == 4 else 1 for f in mesh.faces)
            rec = {
                "fbx": rel_fbx,
                "fbxSha256": sha256_file(fbx_path),
                "triangles": tris,
                "source": "VastCore procedural basalt column kit + Poly Haven CC0 PBR (coastal_cliff_02, rock_face_01)",
                "license": "CC0-1.0",
                "converter": "scripts/build-basalt-column-canyon.py --kit-only (Blender 5.2)",
                "reference": role_desc,
            }
            if lod == 0:
                used_slots = set(mesh.surfaces)
                mats = [m for m in basalt_materials() if m["slot"] in used_slots]
                rec["layoutPart"] = {
                    "name": variant,
                    "role": layout_role,
                    "asset": f"{NAT}/{KIT_CATALOG}/{KIT_CATALOG}__{variant}_lod0.fbx",
                    "lod1": f"{NAT}/{KIT_CATALOG}/{KIT_CATALOG}__{variant}_lod1.fbx",
                    "materials": mats,
                    "source": KIT_SOURCE,
                }
            kit_records.append(rec)

    # Update Assets/Art/Models/model-source.json idempotently
    ms_path = ROOT / "Assets/Art/Models/model-source.json"
    if ms_path.is_file():
        ms = json.loads(ms_path.read_text(encoding="utf-8-sig"))
        kept = [row for row in ms.get("files", []) if not row.get("fbx", "").startswith(f"NAT/{KIT_CATALOG}/")]
        ms["files"] = kept + kit_records
        write_json(ms_path, ms)
        print(f"Updated {ms_path} with {len(kit_records)} basalt kit records.", flush=True)


# ---------------------------------------------------------------- Track C: canyon geometry (Unity axes, metres)

# z -> (channel center x, half-width m). Wide foreground corridor (~29 m wall-to-wall) narrowing toward a distant bend,
# matching LOC-001.jpg so daylight reaches the stepped left terraces, turquoise river and full height of the right cliff.
CHANNEL = [
    (-50,  5.6, 8.2),
    (-10,  5.0, 7.2),
    (0,    4.8, 6.6),
    (18,   4.4, 5.8),
    (40,   3.5, 4.9),
    (66,   1.8, 4.2),
    (95,  -1.0, 3.6),
    (130, -5.2, 3.3),
    (175, -10.5, 3.1),
    (230, -15.0, 3.0),
]

# Left-bank walkable terrace corridor (wide unobstructed shelf away from left wall)
TRAIL = [
    (-16, -4.6),
    (-4,  -4.8),
    (6,   -4.6),
    (18,  -4.4),
    (30,  -4.6),
    (42,  -5.1),
]


def channel(z):
    return interp(CHANNEL, z)


def trail(z):
    return interp(TRAIL, z)[0]


def water_level(z):
    """Calm turquoise foreground pool, bright whitewater riffle around z=38..66 m, upper glide beyond."""
    return (
        0.0
        + 0.40 * smooth(34.0, 58.0, z)
        + 0.44 * smooth(74.0, 108.0, z)
        + 0.010 * max(0.0, z - 108.0)
    )


def canyon_height(x, z):
    centre, half = channel(z)
    wl = water_level(z)
    d = x - centre
    macro = 0.75 * n2(x, z, 0.042, 1.7) + 0.28 * n2(x, z, 0.14, 5.4)
    canyon_fade = 1.0 - smooth(122.0, 185.0, z)

    if abs(d) <= half:
        u = (d + half) / (2.0 * half)
        shallow_edge = 0.14 + 0.34 * smooth(0.0, 0.18, u) * smooth(1.0, 0.82, u)
        deep = 1.35 * smooth(0.14, 0.45, u) * smooth(0.88, 0.55, u)
        riffle_lift = 0.26 * bell(z - 48.0, 10.0)
        depth = max(0.10, (shallow_edge + deep - riffle_lift) * (0.4 + 0.6 * canyon_fade))
        return wl - depth + 0.05 * n2(x, z, 0.45, 2.3)

    if d < -half:
        # Left bank: wide ~11 m stepped basalt terrace shelf, then sheer 18 m canyon wall tucked tightly behind columns
        e = -d - half
        terrace = 0.38 * smooth(0.0, 1.8, e) + 1.85 * smooth(1.6, 8.8, e)
        walk_flat = 1.0 - smooth(1.6, 4.2, abs(x - trail(z)))
        terrace = lerp(terrace, 1.18 + 0.012 * max(0.0, z), walk_flat * 0.65 * (1.0 - smooth(44, 68, z)))
        wall_start = lerp(10.6, 5.2, smooth(6.0, 72.0, z))
        wall_e = max(0.0, e - wall_start)
        cliff = (17.2 * smooth(0.0, 5.2, wall_e) + 0.14 * max(0.0, wall_e - 5.2)) * canyon_fade
        upper_hills = (5.0 * smooth(0.0, 26.0, e) + 0.09 * max(0.0, e - 18.0)) * (1.0 - canyon_fade)
        return wl + terrace + cliff + upper_hills + macro * smooth(2.0, 10.0, e)

    # Right bank: narrow 3.2 m stepped basalt toe, then monumental 21 m sunlit column wall
    e = d - half
    toe = 0.45 * smooth(0.0, 1.4, e) + 1.35 * smooth(1.2, 3.2, e)
    wall_start = lerp(3.4, 2.2, smooth(6.0, 72.0, z))
    wall_e = max(0.0, e - wall_start)
    cliff = (20.8 * smooth(0.0, 5.0, wall_e) + 0.16 * max(0.0, wall_e - 5.0)) * canyon_fade
    upper_hills = (5.8 * smooth(0.0, 28.0, e) + 0.10 * max(0.0, e - 18.0)) * (1.0 - canyon_fade)
    return wl + toe + cliff + upper_hills + macro * smooth(2.0, 10.0, e)


def classify_terrain(x, z):
    centre, half = channel(z)
    wl = water_level(z)
    y = canyon_height(x, z)
    d = x - centre
    above = y - wl
    g = 0.5 + 0.5 * n2(x, z, 0.14, 9.1)
    g2 = 0.5 + 0.5 * n2(x, z, 0.045, 2.7)

    if abs(d) <= half + 0.9 or above < 0.24:
        # Bright turquoise-reflecting river cobble bed (layer B)
        return "BasaltGround", (0.08, 0.02, 0.90, 0.98)
    if above > 14.5:
        # Icelandic basalt rim: dark volcanic scree mixed with muted olive-brown tundra turf (no bright lawn green)
        turf = smooth(15.0, 21.5, above) * (0.28 + 0.42 * g * g2)
        return "RimTundra", (1.0 - turf, turf, 0.0, lerp(0.84, 0.95, g2))
    wet = 1.0 - smooth(0.2, 1.4, above)
    darkness = lerp(0.92, 0.72, wet)
    return "BasaltGround", (0.88, 0.04 * g, 0.08 + 0.16 * wet, darkness)


def build_canyon_terrain() -> Mesh:
    xs = (
        span(-180, -58, 5.0)
        + span(-58, -26, 1.5)[1:]
        + span(-26, 34, 0.65)[1:]
        + span(34, 68, 1.5)[1:]
        + span(68, 190, 5.0)[1:]
    )
    zs = (
        span(-55, -14, 4.0)
        + span(-14, 64, 0.7)[1:]
        + span(64, 145, 1.6)[1:]
        + span(145, 290, 5.0)[1:]
    )
    mesh = Mesh()
    width = len(xs)
    for z in zs:
        for x in xs:
            mesh.vertex((x, canyon_height(x, z), z))
            mesh.paint.append(classify_terrain(x, z)[1])
    for row in range(len(zs) - 1):
        for col in range(width - 1):
            a = row * width + col
            cx, cz = (xs[col] + xs[col + 1]) * 0.5, (zs[row] + zs[row + 1]) * 0.5
            mesh.face((a, a + width, a + width + 1, a + 1), classify_terrain(cx, cz)[0], shaded=True)
    return mesh


def rapid_at(x, z, side):
    """0..1 whitewater intensity for RegionAlpineWater (TEXCOORD0.y)."""
    mid_riffle = 0.88 * bell(z - 46.0, 9.5)
    upper_riffle = 0.80 * bell(z - 84.0, 11.0)
    near_streak = 0.24 * bell(z - 22.0, 7.5) * smooth(-0.4, 0.3, side)
    shore_ripple = 0.20 * smooth(0.68, 0.96, abs(side)) * smooth(4.0, 26.0, z)
    base = 0.08 + 0.06 * smooth(10.0, 32.0, z)
    return min(1.0, max(base, near_streak, mid_riffle, upper_riffle, shore_ripple))


def build_river_surface() -> Mesh:
    mesh = Mesh()
    zs = span(-45, 72, 0.7) + span(72, 185, 1.8)[1:]
    across = 14
    rows = []
    uv_rows = []
    for z in zs:
        centre, half = channel(z)
        wl = water_level(z)
        row = []
        uv_row = []
        for i in range(across + 1):
            side = -1.0 + 2.0 * i / across
            x = centre + side * (half + 1.5)
            row.append(mesh.vertex((x, wl, z)))
            uv_row.append((round(side, 4), round(rapid_at(x, z, side), 4)))
        rows.append(row)
        uv_rows.append(uv_row)
    for (a, b), (ua, ub) in zip(zip(rows, rows[1:]), zip(uv_rows, uv_rows[1:])):
        for i in range(across):
            mesh.face((a[i], b[i], b[i + 1], a[i + 1]), "RiverWater",
                      uv=[ua[i], ub[i], ub[i + 1], ua[i + 1]], shaded=True)
    return mesh


def build_far_ridges() -> Mesh:
    """Continuous distant basalt hills & highland ridges beyond z=180..1200 m (no photo backdrop)."""
    mesh = Mesh()
    centre = (-8.0, 80.0)
    angles = [math.radians(a) for a in span(-115, 115, 1.0)]
    radii = span(220, 480, 26) + span(520, 1300, 65)
    grid = []
    for r in radii:
        row = []
        for a in angles:
            x, z = centre[0] + r * math.sin(a), centre[1] + r * math.cos(a)
            deg = math.degrees(a)
            rise = smooth(215.0, 900.0, r)
            valley_gap = 1.0 - 0.62 * math.exp(-((deg + 2.5) / 15.0) ** 2)
            flank = (34.0 + 82.0 * smooth(10.0, 48.0, abs(deg + 2.0))) * rise * valley_gap
            far_dome = 44.0 * math.exp(-((deg + 1.0) / 18.0) ** 2) * smooth(620.0, 1250.0, r)
            undul = 0.78 + 0.22 * noise(Vector((x * 0.004, z * 0.004, 3.7)))
            y = lerp(-4.0, 12.0, smooth(215.0, 290.0, r)) + (flank + far_dome) * undul
            row.append(mesh.vertex((x, y, z)))
            rock = smooth(10.0, 45.0, y) * 0.78
            turf = 1.0 - rock
            mesh.paint.append((rock, turf, 0.0, lerp(0.72, 0.96, rock)))
        grid.append(row)
    for inner, outer in zip(grid, grid[1:]):
        for i in range(len(angles) - 1):
            mesh.face((inner[i], outer[i], outer[i + 1], inner[i + 1]), "FarRidge", shaded=True)
    return mesh


# ---------------------------------------------------------------- Track C: placement helpers

def basalt_part(name, variant, role, x, y, z, *, yaw=0.0, scale=1.0, scale_xyz=None,
                dry_tint="#989EA4", wet_tint="#626B73", dry_smooth=0.22, wet_smooth=0.58):
    stem = f"{NAT}/{KIT_CATALOG}/{KIT_CATALOG}__{variant}"
    mats = basalt_materials(dry_tint, wet_tint, dry_smooth, wet_smooth)
    if variant == "fallen_hex_blocks":
        mats = [mats[0]]
    item = part(
        name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
        position=(x, y, z), yaw=yaw, scale=scale,
        materials=mats,
        source=KIT_SOURCE, lod0_height=0.04,
    )
    if scale_xyz is not None:
        item["scaleXYZ"] = [round(v, 3) for v in scale_xyz]
    item["detailNormalStrength"] = 0.56
    item["detailNormalMetres"] = 0.38
    item["detailNormalFade"] = 28.0
    return item


def scan_surface(slot, folder, tint="#90969C", smoothness=0.26, strength=0.95):
    files = sorted(p.name for p in (ROOT / TEX / folder).iterdir() if p.suffix.lower() in (".jpg", ".png"))
    pick = lambda *keys: next(f"{TEX}/{folder}/{n}" for n in files if any(k in n for k in keys))
    res = surface(slot, tint, pick("_diff_", "_Color"), pick("_nor_gl_", "_NormalGL"), pick("_arm"),
                  1.0, smoothness, strength)
    res["packed"] = True
    return res


def scan_rock(name, catalog, variant, slot, tex_folder, x, z, *, yaw=0.0, scale=1.0, sink=0.2,
              role="cover", tint="#8A9096", smoothness=0.30, y=None):
    base_y = canyon_height(x, z) if y is None else y
    stem = f"{NAT}/{catalog}/{catalog}__{variant}"
    item = part(
        name, role, f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
        position=(x, base_y - sink, z), yaw=yaw, scale=scale,
        materials=[scan_surface(slot, tex_folder, tint, smoothness, 0.95)],
        source=SCAN, lod0_height=0.05,
    )
    item["detailNormalStrength"] = 0.45
    item["detailNormalMetres"] = 0.40
    item["detailNormalFade"] = 22.0
    return item


def tussock_part(name, kind, x, z, yaw, scale, y=None):
    base_y = canyon_height(x, z) if y is None else y
    stem = f"{NAT}/nat_grass_tussock/nat_grass_tussock__{kind}"
    mat = surface(
        "MeadowBlade", "#6E7E46",
        f"{TEX}/meadow_foliage_blade/MeadowFoliageBlade_Color.png",
        f"{TEX}/meadow_foliage_blade/MeadowFoliageBlade_NormalGL.png",
        f"{TEX}/meadow_foliage_blade/MeadowFoliageBlade_Roughness.png",
        1.0, 0.18, 0.72,
    )
    mat["cutoff"] = 0.42
    return part(
        name, "cover", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
        position=(x, base_y - 0.04, z), yaw=yaw, scale=scale,
        materials=[mat], foliage=["MeadowBlade"],
        source="DS-011/Track A shared grass tussock reused as sparse basalt crevice moss-grass",
        lod0_height=0.04,
    )


def place_canyon_parts(rng: random.Random):
    parts = []

    # 1. Wide left foreground & mid-distance stepped hexagonal basalt terraces (x = -12.5 .. -2.0 m)
    # Two interlocked rows form the crisp walkable staircase & sunlit/sky-lit wet ledges of LOC-001.jpg.
    left_terrace_zs = [-4.5, 1.0, 6.5, 12.2, 18.0, 23.8, 29.8, 36.0, 42.5, 49.5, 57.0]
    for i, z in enumerate(left_terrace_zs):
        centre, half = channel(z)
        wl = water_level(z)
        bank_x = centre - half
        yaw = rng.uniform(-7.0, 7.0) + (i % 2) * 2.5
        # Waterline stepped tier (wet sheen catches bright sky reflections)
        parts.append(basalt_part(
            f"Left waterline terrace {i + 1}", "stepped_terrace", "cluster",
            bank_x - 2.9 + rng.uniform(-0.2, 0.2), wl - 0.22, z,
            yaw=yaw, scale=rng.uniform(0.96, 1.10),
            dry_tint="#989FA6", wet_tint="#68747E", dry_smooth=0.28, wet_smooth=0.66,
        ))
        # Mid-upper terrace tier stepping up toward the left basalt cliff
        if z < 48.0:
            parts.append(basalt_part(
                f"Left upper terrace {i + 1}", "stepped_terrace", "cluster",
                bank_x - 7.8 + rng.uniform(-0.25, 0.25), wl + 1.55, z + 1.6,
                yaw=yaw + rng.uniform(-6, 6), scale=rng.uniform(1.02, 1.15),
                dry_tint="#8E959C", wet_tint="#5E6870", dry_smooth=0.24, wet_smooth=0.55,
            ))

    # 2. Left monumental basalt column wall (set back 10.5 m at foreground so light floods the corridor)
    left_wall_zs = [-8, 1, 10, 19, 28, 37, 46, 56, 66, 77, 89, 102, 116]
    for i, z in enumerate(left_wall_zs):
        centre, half = channel(z)
        wl = water_level(z)
        bank_x = centre - half
        setback = lerp(11.4, 4.8, smooth(4.0, 72.0, z))
        wx = bank_x - setback
        variant = "overhang_buttress" if (i % 3 == 2) else "tall_wall_cluster"
        sc_y = rng.uniform(0.96, 1.14)
        sc_xz = rng.uniform(0.98, 1.10)
        parts.append(basalt_part(
            f"Left basalt wall {i + 1}", variant, "landmark",
            wx, wl + (1.2 if z < 40 else -0.2), z,
            yaw=90.0 + rng.uniform(-5.0, 5.0),
            scale=1.0, scale_xyz=[sc_xz, sc_y, sc_xz],
            dry_tint="#969CA4", wet_tint="#5C666E", dry_smooth=0.20, wet_smooth=0.48,
        ))

    # 3. Right monumental sunlit basalt column wall (hero warm-lit cliff face, full height illuminated)
    right_wall_zs = [-8, 1, 10, 19, 28, 37, 46, 56, 66, 77, 89, 102, 116, 130]
    for i, z in enumerate(right_wall_zs):
        centre, half = channel(z)
        wl = water_level(z)
        bank_x = centre + half
        wx = bank_x + lerp(4.0, 2.6, smooth(0.0, 82.0, z))
        variant = "tall_wall_cluster" if (i % 4 != 3) else "overhang_buttress"
        sc_y = rng.uniform(1.06, 1.22)
        sc_xz = rng.uniform(0.98, 1.10)
        parts.append(basalt_part(
            f"Right basalt wall {i + 1}", variant, "landmark",
            wx, wl - 0.35, z,
            yaw=-90.0 + rng.uniform(-4.5, 4.5),
            scale=1.0, scale_xyz=[sc_xz, sc_y, sc_xz],
            dry_tint="#C4BEB2", wet_tint="#70787E", dry_smooth=0.20, wet_smooth=0.52,
        ))

    # 4. Right waterline low stepped basalt toe
    for i, z in enumerate([-4, 3, 10, 17, 25, 34, 44, 56, 70]):
        centre, half = channel(z)
        wl = water_level(z)
        bank_x = centre + half
        parts.append(basalt_part(
            f"Right waterline terrace {i + 1}", "stepped_terrace", "cluster",
            bank_x + 2.1, wl - 0.25, z,
            yaw=180.0 + rng.uniform(-8.0, 8.0), scale=rng.uniform(0.86, 1.04),
            dry_tint="#B6B1A6", wet_tint="#646F76", dry_smooth=0.24, wet_smooth=0.58,
        ))

    # 5. Waterline fractured toe clusters & semi-submerged stepping slabs
    toe_spots = [
        (-1.4, 2.2, 22, 0.90), (-1.7, 10.6, -18, 0.88), (-1.3, 20.8, 40, 0.94),
        (-1.8, 32.5, 110, 0.90), (-2.3, 45.5, 65, 0.94),
        (11.6, 4.8, 165, 0.92), (10.6, 16.0, 205, 0.90), (9.5, 29.0, 150, 0.88),
        (7.8, 43.0, 190, 0.92), (5.8, 60.0, 175, 0.88),
    ]
    for i, (tx, tz, yaw, sc) in enumerate(toe_spots):
        wl = water_level(tz)
        parts.append(basalt_part(
            f"Waterline fractured toe {i + 1}", "fractured_toe_cluster", "cover",
            tx, wl - 0.30, tz, yaw=yaw, scale=sc,
            dry_tint="#8E959C", wet_tint="#5C6770", dry_smooth=0.26, wet_smooth=0.64,
        ))

    # 6. Fallen broken hexagonal basalt blocks on foreground left terraces (key foreground detail in LOC-001.jpg)
    fallen_spots = [
        (-5.6, 0.2, 18, 0.94), (-8.4, 3.2, 72, 1.08), (-3.4, 4.2, 134, 0.88),
        (-7.4, 8.6, 215, 1.04), (-3.0, 10.4, 285, 0.86), (-8.6, 15.2, 44, 1.05),
        (-3.8, 17.8, 160, 0.90), (-7.8, 24.5, 95, 1.02), (-4.2, 30.2, 240, 0.90),
        (10.8, 8.2, 310, 0.95), (9.8, 21.5, 125, 0.96),
    ]
    for i, (fx, fz, yaw, sc) in enumerate(fallen_spots):
        fy = canyon_height(fx, fz) + 0.14
        parts.append(basalt_part(
            f"Fallen hex blocks {i + 1}", "fallen_hex_blocks", "cover",
            fx, fy, fz, yaw=yaw, scale=sc,
            dry_tint="#949BA2", wet_tint="#626C74", dry_smooth=0.28, wet_smooth=0.58,
        ))

    # 7. Grounded CC0 photogrammetry scan boulders & jointed basalt talus (no tall floating mountainside buttresses)
    scan_boulders = [
        ("nat_scan_boulder", "angular_rock_slab", "DS011_Baked_rock_moss_set_01", "rock_moss_set_01", -6.8, 1.8, 35, 0.84, 0.22),
        ("nat_scan_boulder", "low_waterline_slab", "DS011_Baked_rock_moss_set_01", "rock_moss_set_01", -1.9, 6.0, 140, 0.88, 0.18),
        ("nat_scan_boulder", "angular_rock_slab", "DS011_Baked_rock_moss_set_01", "rock_moss_set_01", -9.0, 12.2, 210, 0.96, 0.25),
        ("nat_scan_boulder", "craggy_weathered_boulder", "DS011_Baked_boulder_01", "boulder_01", -2.6, 14.5, 82, 0.80, 0.20),
        ("nat_scan_boulder", "low_waterline_slab", "DS011_Baked_rock_moss_set_01", "rock_moss_set_01", 10.2, 12.6, 260, 0.92, 0.20),
        ("nat_scan_boulder", "craggy_weathered_boulder", "DS011_Baked_boulder_01", "boulder_01", -8.6, 22.4, 15, 0.94, 0.24),
        ("nat_scan_boulder", "angular_rock_slab", "DS011_Baked_rock_moss_set_01", "rock_moss_set_01", 9.0, 33.5, 118, 1.00, 0.22),
    ]
    for i, (cat, var, slot, tex, rx, rz, yaw, sc, sink) in enumerate(scan_boulders):
        role = "landmark" if "cliff" in cat else "cover"
        parts.append(scan_rock(f"Scan basalt transition {i + 1}", cat, var, slot, tex, rx, rz,
                               yaw=yaw, scale=sc, sink=sink, role=role, tint="#8E949A", smoothness=0.30))

    # 8. Wet waterline river cobble patches tucked at shallow shelf edges
    for i, (px, pz, yaw, sc) in enumerate([
        (-2.1, 1.5, 15, 0.95), (-1.7, 8.6, 70, 0.92), (-1.9, 17.0, 130, 0.96),
        (-2.4, 26.5, 45, 0.95), (10.5, 9.2, 195, 0.90),
    ]):
        stem = f"{NAT}/nat_river_pebble_patch/nat_river_pebble_patch__waterline_cobbles"
        mat = scan_surface("DS011_Baked_ganges_river_pebbles", "ganges_river_pebbles", "#7C8A8E", 0.48, 0.92)
        parts.append(part(
            f"Waterline cobble patch {i + 1}", "cover", f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
            position=(px, water_level(pz) - 0.04, pz), yaw=yaw, scale=sc,
            materials=[mat], source=SCAN, lod0_height=0.05,
        ))

    # 9. Sparse crevice moss/tussocks tucked into left terrace joints
    crevice_tufts = [
        (-6.6, 1.4, 0.44), (-7.8, 4.8, 0.50), (-4.2, 7.2, 0.38), (-7.2, 11.2, 0.48),
        (-4.8, 14.4, 0.40), (-8.0, 19.0, 0.52), (-4.6, 22.8, 0.42), (-7.4, 28.2, 0.48),
        (10.4, 17.5, 0.44), (9.4, 28.0, 0.42),
    ]
    for i, (gx, gz, sc) in enumerate(crevice_tufts):
        kind = ("trailside_short_tuft", "lush_meadow_clump")[i % 2]
        parts.append(tussock_part(f"Crevice moss tuft {i + 1}", kind, gx, gz, rng.uniform(0, 360), sc))

    return parts


def build_package(folder: Path, rebuild_kit: bool = False):
    if rebuild_kit or not (KIT_DIR / f"{KIT_CATALOG}__tall_wall_cluster_lod0.fbx").is_file():
        build_shared_kit()

    rng = random.Random(1001)
    folder.mkdir(parents=True, exist_ok=True)
    build_canyon_terrain().export(folder, "CanyonTerrain")
    build_river_surface().export(folder, "CanyonRiverSurface")
    build_far_ridges().export(folder, "FarCanyonRidges")

    ground_layers = [
        surface("BasaltBedrock", "#868C92",
                f"{CLIFF02}_diff_2k.jpg", f"{CLIFF02}_nor_gl_2k.jpg", f"{CLIFF02}_rough_2k.jpg",
                0.35, 0.24, 0.95),
        # Muted Icelandic highland moss/scree (no saturated lawn green)
        rc.ambient("RimTundra", LOAM, "#88836E", 0.36, smoothness=0.14, strength=0.78),
        # Luminous turquoise-tinted shallow cobble riverbed so RegionAlpineWater glows turquoise
        surface("RiverBed", "#8AD2CA",
                f"{COBBLE}_Color.jpg", f"{COBBLE}_NormalGL.jpg", f"{COBBLE}_Roughness.png",
                0.44, 0.36, 0.88),
    ]
    ridge_layers = [
        surface("BasaltRidgeRock", "#8C939C",
                f"{MOUNTAIN}_diff_2k.jpg", f"{MOUNTAIN}_nor_gl_2k.jpg", f"{MOUNTAIN}_rough_2k.jpg",
                0.018, 0.14, 0.92),
        rc.ambient("HighlandTurf", LOAM, "#85806E", 0.024, smoothness=0.12, strength=0.60),
        rc.ambient("RidgeSoil", LOAM, "#918D7E", 0.030, smoothness=0.12, strength=0.55),
    ]

    river_part = part(
        "Turquoise basalt canyon river with shallow refraction, bank reflections and riffles",
        "water",
        "CanyonRiverSurface.fbx",
        source="VastCore original water surface with (side, rapid) UVs; Vastcore/RegionAlpineWater + CC0 CoastalFoam_Mask",
    )
    river_part["riverWater"] = dict(
        enabled=True,
        foam=FOAM,
        clearShallows=True,
        reflectionStrength=0.74,
    )

    parts = [
        part("Continuous basalt canyon terrain, terraces and riverbed", "terrain", "CanyonTerrain.fbx",
             materials=[surface("BasaltGround", "#868C92",
                                f"{CLIFF02}_diff_2k.jpg", f"{CLIFF02}_nor_gl_2k.jpg", f"{CLIFF02}_rough_2k.jpg",
                                0.35, 0.24, 0.95)],
             ground_layers=ground_layers),
        river_part,
        part("Distant rolling basalt highland ridges", "context", "FarCanyonRidges.fbx",
             ground_layers=ridge_layers,
             source=ORIGINAL + " (continuous distant 3D ridges, no photo backdrop)"),
    ]
    parts += place_canyon_parts(rng)

    # URP DBuffer decals (DS-016 T8-DECAL) for water stains & damp bands on terraces and right wall
    decals = [
        dict(
            name="Foreground terrace water stain 1",
            baseMap=f"{DEC}/wall_rain_streaks/wall_rain_streaks_Color.png",
            normalMap=f"{DEC}/wall_rain_streaks/wall_rain_streaks_NormalGL.png",
            position=[-4.6, canyon_height(-4.6, 3.0) + 0.55, 3.0],
            size=[2.8, 2.4, 1.6],
            yaw=25.0,
            pitch=90.0,
            opacity=0.45,
            source="Track A DBuffer decal (wall_rain_streaks) reused for damp basalt terrace staining",
        ),
        dict(
            name="Foreground terrace crack wear 2",
            baseMap=f"{DEC}/asphalt_crack_patch/asphalt_damage_crack_Color.png",
            normalMap=f"{DEC}/asphalt_crack_patch/asphalt_damage_crack_NormalGL.png",
            position=[-5.8, canyon_height(-5.8, 8.8) + 0.65, 8.8],
            size=[2.0, 2.0, 1.4],
            yaw=62.0,
            pitch=90.0,
            opacity=0.50,
            source="Track A DBuffer decal (asphalt_damage_crack) reused for fractured basalt joint wear",
        ),
        dict(
            name="Right cliff rain streak 3",
            baseMap=f"{DEC}/wall_rain_streaks/wall_rain_streaks_Color.png",
            normalMap=f"{DEC}/wall_rain_streaks/wall_rain_streaks_NormalGL.png",
            position=[14.2, water_level(18.0) + 7.2, 18.0],
            size=[4.8, 9.5, 2.4],
            yaw=-90.0,
            pitch=0.0,
            opacity=0.38,
            source="Track A DBuffer decal (wall_rain_streaks) reused for vertical cliff weathering",
        ),
    ]

    # Subtle sparse dry tundra tufts confined to narrow upper rim strips (no giant rectangular lawn patches)
    grass = [
        dict(
            name="Right rim sparse tundra verge",
            area=[14, -4, 24, -4, 19, 90, 9, 90],
            avoid=[],
            slots=["RimTundra"],
            spacing=1.25,
            nearSpacing=0.65,
            nearReach=30,
            height=[0.12, 0.28],
            coverage=[0.35, 0.65],
            minNormalY=0.62,
            routeClearance=1.0,
            routeFeather=0.9,
            patchContrast=0.52,
            accent=0.14,
            tint="#7B7E52",
            seed=101,
            source="RegionGrasslandCover via RegionPackageGrassScatter on upper right canyon rim",
        )
    ]

    # Walkable 40 m left-bank terrace corridor (unobstructed; integrates VCL-009 30 m forward viewpoint insight)
    walk = [(trail(z), z) for z in span(-4, 40, 4)]
    ground_eye = (-5.8, canyon_height(-5.8, -3.5) + 2.65, -3.5)
    walk30_eye = (-4.5, canyon_height(-4.5, 28.0) + 2.45, 28.0)
    views = [
        view("ground", ground_eye, (2.2, 4.4, 56.0), 54),
        view("walk30m", walk30_eye, (1.4, 5.2, 92.0), 52),
        view("overview", (-28.0, 38.0, -36.0), (2.0, 6.0, 52.0), 52),
    ]

    layout = dict(
        label="柱状節理の玄武岩峡谷（BasaltColumnCanyon / LOC-001）",
        reference=TARGET,
        views=views,
        walk=[{"values": [round(x, 3), 0, round(z, 3)]} for x, z in walk],
        parts=parts,
        farClip=2200,
        atmosphere=dict(
            sunIntensity=4.15,
            # Sunlight travels from left-back toward right-front (+X/-Z), matching LOC-001.jpg:
            # illuminates left foreground terraces, turquoise river, and full sunlit right basalt wall.
            sunAzimuth=146,
            ambientIntensity=1.95,
            skyIntensity=1.42,
            horizonSharpness=2.6,
            cloudBase=1400,
            cloudTop=3600,
            cloudBrightness=1.36,
            cloudRelief=1.35,
            cloudCover=0.38,
            cloudShadow=0.04,
            cloudSeed=41,
            fogDensity=0.00046,
            fogFalloffMeters=340,
            zenith=[0.46, 0.70, 0.96],
            fog=[0.81, 0.88, 0.95],
        ),
        decals=decals,
        grassScatter=grass,
    )
    write_json(folder / "layout.json", layout)
    source_manifests(folder, layout["parts"])
    print(f"Wrote BasaltColumnCanyon layout.json ({len(parts)} parts, {len(decals)} decals) to {folder}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, help="Package output folder (Track C)")
    parser.add_argument("--kit-only", action="store_true", help="Build only the shared Track A basalt column kit")
    parser.add_argument("--rebuild-kit", action="store_true", help="Force rebuild of the shared Track A kit before Track C")
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])

    if args.kit_only:
        build_shared_kit()
        return
    if not args.output:
        parser.error("--output is required unless --kit-only is set")
    build_package(args.output, rebuild_kit=args.rebuild_kit)


if __name__ == "__main__":
    main()
