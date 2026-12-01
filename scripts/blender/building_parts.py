"""Shared Blender building primitives for the stage 9 base-part kits (houses, mid-rise blocks).

Imported by build_house.py and build_midrise.py (Blender does not put the script folder on sys.path, so the
callers add it first). Units are metres, the floor is z = 0, walls run counter-clockwise so their outward
normal is on the right.

Material slots (Unity remaps them by name): house_wall, house_roof, house_trim, house_glass,
house_glass_blind, house_door, house_concrete. Wall and roof UVs are metres on the surface.
"""
import glob
import os

import bmesh
import bpy
from mathutils import Vector

REVEAL = 0.11     # brick reveal depth of an opening
PLINTH = 0.12     # top of the concrete slab edge; walls start here
SLOTS = ["house_wall", "house_roof", "house_trim", "house_glass", "house_glass_blind", "house_door", "house_concrete"]
WALL, ROOF, TRIM, GLASS, BLIND, DOOR, CONC = range(7)
UP = Vector((0, 0, 1))


class Mesh:
    """A bmesh with one UV map. `mats` maps slot name -> Blender material (all SLOTS are appended in order)."""

    def __init__(self, mats):
        self.mats = mats
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")

    def poly(self, pts, uvs, mat, out):
        vs = [self.bm.verts.new(p) for p in pts]
        try:
            f = self.bm.faces.new(vs)
        except ValueError:
            return None
        f.material_index = mat
        for l, uv in zip(f.loops, uvs):
            l[self.uv].uv = uv
        f.normal_update()
        if f.normal.dot(out) < 0:
            f.normal_flip()
        return f

    def finish(self, name):
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=0.0005)
        me = bpy.data.meshes.new(name)
        self.bm.to_mesh(me)
        self.bm.free()
        for s in SLOTS:
            me.materials.append(self.mats[s])
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        return ob


class Wall:
    """A wall plane: start a, unit direction t, outward normal n. point(u, z, d): d > 0 is outside."""

    def __init__(self, a, b):
        self.a = Vector((a[0], a[1], 0))
        d = Vector((b[0] - a[0], b[1] - a[1], 0))
        self.length = d.length
        self.t = d.normalized()
        self.n = Vector((self.t.y, -self.t.x, 0))  # walls run counter-clockwise, so the right side is out

    def p(self, u, z, d=0.0):
        return self.a + self.t * u + self.n * d + UP * z

    def rect(self, m, u0, u1, z0, z1, d, mat, out=None):
        m.poly([self.p(u0, z0, d), self.p(u1, z0, d), self.p(u1, z1, d), self.p(u0, z1, d)],
               [(u0, z0), (u1, z0), (u1, z1), (u0, z1)], mat, out if out is not None else self.n)


def wall_with_openings(m, w, z0, z1, openings, u_lo=0.0, u_hi=None):
    """Wall quads between z0 and z1 for u in [u_lo, u_hi] (default the whole wall), leaving the openings out."""
    if u_hi is None:
        u_hi = w.length
    cuts = sorted({u_lo, u_hi} | {o[0] for o in openings} | {o[1] for o in openings})
    for ua, ub in zip(cuts, cuts[1:]):
        mid = (ua + ub) / 2
        spans = sorted((o[2], o[3]) for o in openings if o[0] <= mid <= o[1])
        z = z0
        for s0, s1 in spans:
            if s0 > z:
                w.rect(m, ua, ub, z, s0, 0.0, WALL)
            z = max(z, s1)
        if z < z1:
            w.rect(m, ua, ub, z, z1, 0.0, WALL)


def frame_border(m, w, u0, u1, z0, z1, d, width):
    """Aluminium frame face (a rectangular ring) at depth d."""
    for a0, a1, b0, b1 in ((u0, u1, z0, z0 + width), (u0, u1, z1 - width, z1),
                           (u0, u0 + width, z0 + width, z1 - width), (u1 - width, u1, z0 + width, z1 - width)):
        w.rect(m, a0, a1, b0, b1, d, TRIM)


def opening(m, w, o, rng):
    u0, u1, z0, z1, kind = o
    r = -REVEAL
    # reveals (wall material), facing into the opening
    m.poly([w.p(u0, z0, 0), w.p(u0, z0, r), w.p(u0, z1, r), w.p(u0, z1, 0)], [(0, z0), (REVEAL, z0), (REVEAL, z1), (0, z1)], WALL, w.t)
    m.poly([w.p(u1, z0, 0), w.p(u1, z0, r), w.p(u1, z1, r), w.p(u1, z1, 0)], [(0, z0), (REVEAL, z0), (REVEAL, z1), (0, z1)], WALL, -w.t)
    m.poly([w.p(u0, z1, 0), w.p(u1, z1, 0), w.p(u1, z1, r), w.p(u0, z1, r)], [(u0, 0), (u1, 0), (u1, REVEAL), (u0, REVEAL)], WALL, -UP)
    fd, gd, fw = r + 0.05, r + 0.02, 0.05
    if kind == "window":
        # brick sill on edge: sloped top, front face below the opening
        m.poly([w.p(u0 - 0.05, z0 - 0.02, 0.045), w.p(u1 + 0.05, z0 - 0.02, 0.045), w.p(u1 + 0.05, z0, r + 0.06), w.p(u0 - 0.05, z0, r + 0.06)],
               [(u0, 0), (u1, 0), (u1, 0.16), (u0, 0.16)], WALL, UP)
        m.poly([w.p(u0 - 0.05, z0 - 0.11, 0.045), w.p(u1 + 0.05, z0 - 0.11, 0.045), w.p(u1 + 0.05, z0 - 0.02, 0.045), w.p(u0 - 0.05, z0 - 0.02, 0.045)],
               [(u0, z0 - 0.11), (u1, z0 - 0.11), (u1, z0), (u0, z0)], WALL, w.n)
        for ue, s in ((u0 - 0.05, -1), (u1 + 0.05, 1)):
            m.poly([w.p(ue, z0 - 0.11, 0), w.p(ue, z0 - 0.11, 0.045), w.p(ue, z0 - 0.02, 0.045), w.p(ue, z0, 0)],
                   [(0, 0), (0.045, 0), (0.045, 0.1), (0, 0.1)], WALL, w.t * s)
        frame_border(m, w, u0, u1, z0, z1, fd, fw)
        mats = BLIND if rng.random() < 0.35 else GLASS
        panes = [(u0 + fw, u1 - fw)]
        if u1 - u0 > 1.3:  # sliding window: a meeting stile in the middle
            mid = (u0 + u1) / 2
            w.rect(m, mid - 0.03, mid + 0.03, z0 + fw, z1 - fw, fd + 0.01, TRIM)
            panes = [(u0 + fw, mid - 0.03), (mid + 0.03, u1 - fw)]
        for a, b in panes:
            w.rect(m, a, b, z0 + fw, z1 - fw, gd, mats)
    elif kind == "door":
        # timber door with a glass side light, frame around both
        m.poly([w.p(u0, z0, 0), w.p(u1, z0, 0), w.p(u1, z0, r), w.p(u0, z0, r)], [(u0, 0), (u1, 0), (u1, REVEAL), (u0, REVEAL)], CONC, UP)
        frame_border(m, w, u0, u1, z0, z1, fd, fw)
        side = u0 + fw + 0.36
        w.rect(m, side, side + 0.05, z0 + fw, z1 - fw, fd, TRIM)
        w.rect(m, u0 + fw, side, z0 + fw, z1 - fw, gd, GLASS)
        w.rect(m, side + 0.05, u1 - fw, z0 + fw, z1 - fw, gd + 0.005, DOOR)
    else:  # sliding glass door
        m.poly([w.p(u0, z0, 0), w.p(u1, z0, 0), w.p(u1, z0, r), w.p(u0, z0, r)], [(u0, 0), (u1, 0), (u1, REVEAL), (u0, REVEAL)], TRIM, UP)
        frame_border(m, w, u0, u1, z0, z1, fd, fw)
        mid = (u0 + u1) / 2
        w.rect(m, mid - 0.035, mid + 0.035, z0 + fw, z1 - fw, fd + 0.01, TRIM)
        mats = BLIND if rng.random() < 0.5 else GLASS
        w.rect(m, u0 + fw, mid - 0.035, z0 + fw, z1 - fw, gd, mats)
        w.rect(m, mid + 0.035, u1 - fw, z0 + fw, z1 - fw, gd, GLASS)


def plinth(m, ws):
    for w in ws:
        w.rect(m, -0.015, w.length + 0.015, -1.5, PLINTH, 0.015, CONC)


def _find_texture(tex_dir, folder, kind):
    """Colour or normal map of an ambientCG set, in a nested (<dir>/<Name>/<Name>_1K-JPG_Color.jpg) or flat layout."""
    suffix = "Color" if kind == "color" else "NormalGL"
    name = f"{folder}_1K-JPG_{suffix}.jpg"
    for cand in (os.path.join(tex_dir, folder, name), os.path.join(tex_dir, name)):
        if os.path.isfile(cand):
            return cand
    hits = sorted(glob.glob(os.path.join(tex_dir, f"{folder}_*{suffix}.jpg")))
    if hits:
        return hits[0]
    raise FileNotFoundError(f"texture {name} not found under {tex_dir}")


def tex_mat(tex_dir, name, folder, size, tint=(1, 1, 1), rough=0.8):
    """Preview material (Unity makes its own). folder None -> plain tint; size is the tile size in metres."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = rough
    if folder is None:
        bsdf.inputs["Base Color"].default_value = (*tint, 1)
        return m
    uv = nt.nodes.new("ShaderNodeTexCoord")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (1 / size[0], 1 / size[1], 1)
    nt.links.new(uv.outputs["UV"], mp.inputs["Vector"])
    col = nt.nodes.new("ShaderNodeTexImage")
    col.image = bpy.data.images.load(_find_texture(tex_dir, folder, "color"))
    nt.links.new(mp.outputs["Vector"], col.inputs["Vector"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    mix.blend_type = "MULTIPLY"
    mix.inputs["Factor"].default_value = 1.0
    nt.links.new(col.outputs["Color"], mix.inputs["A"])
    mix.inputs["B"].default_value = (*tint, 1)
    nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
    nrm = nt.nodes.new("ShaderNodeTexImage")
    nrm.image = bpy.data.images.load(_find_texture(tex_dir, folder, "normal"))
    nrm.image.colorspace_settings.name = "Non-Color"
    nt.links.new(mp.outputs["Vector"], nrm.inputs["Vector"])
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(nrm.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return m
