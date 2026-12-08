"""Geometry and material helpers for the stage 9 street props (scripts/blender/build_street_props.py).

Every face carries two UV maps while building:
    metric  metres on the surface (tubes: u along the axis, v around; boxes and prisms: planar), cut into islands of
            at most SEG metres along long members, so the bake can pack islands at one uniform texel density;
    img     0..1 over an image face (sign plates, banners, plates, labels); a copy of metric elsewhere.
The bake later adds UVMap (the packed copy of metric) and the exported meshes keep only UVMap.
Units are metres, Z up, the prop stands on z = 0.
"""
import math

import bmesh
import bpy
from mathutils import Matrix, Vector

SEG = 2.5  # longest UV island along a member (m)
Z = Vector((0, 0, 1))


def _perp(t):
    a = Vector((1, 0, 0)) if abs(t.x) < 0.9 else Vector((0, 1, 0))
    n1 = t.cross(a).normalized()
    return n1, t.cross(n1).normalized()


class Part:
    """bmesh under construction. keys = material keys in slot order."""

    def __init__(self):
        self.bm = bmesh.new()
        self.uvm = self.bm.loops.layers.uv.new("metric")
        self.uvi = self.bm.loops.layers.uv.new("img")
        self.keys = []

    def mat(self, key):
        if key not in self.keys:
            self.keys.append(key)
        return self.keys.index(key)

    def face(self, pts, uvs, key, out=None, img=None):
        """A polygon. out: outward reference direction (flips the face to agree)."""
        vs = [self.bm.verts.new(p) for p in pts]
        try:
            f = self.bm.faces.new(vs)
        except ValueError:
            return None
        f.material_index = self.mat(key)
        f.normal_update()
        if out is not None and f.normal.dot(out) < 0:
            f.normal_flip()
            # normal_flip reverses the loops; UVs travel with their loops, so nothing else to do
        for l in f.loops:
            i = vs.index(l.vert)
            l[self.uvm].uv = uvs[i]
            l[self.uvi].uv = img[i] if img else uvs[i]
        return f

    def grid(self, P, UV, key, outward, img=None):
        """Quads over a rows x cols grid of points. outward(i, j, face_centre) -> outward direction."""
        rows, cols = len(P), len(P[0])
        for i in range(rows - 1):
            for j in range(cols - 1):
                q = [(i, j), (i, j + 1), (i + 1, j + 1), (i + 1, j)]
                pts = [P[a][b] for a, b in q]
                uvs = [UV[a][b] for a, b in q]
                im = [img[a][b] for a, b in q] if img else None
                keep = [0]
                for k in range(1, 4):
                    if (pts[k] - pts[keep[-1]]).length > 1e-6 and (k < 3 or (pts[k] - pts[0]).length > 1e-6):
                        keep.append(k)
                if len(keep) < 3:
                    continue
                c = sum((pts[k] for k in keep), Vector()) / len(keep)
                self.face([pts[k] for k in keep], [uvs[k] for k in keep], key, outward(i, j, c),
                          [im[k] for k in keep] if im else None)

    # ------------------------------------------------------------ primitives

    def tube(self, path, radius, sides, key, caps=(True, True), seg=SEG, phase=0.0):
        """Tube along a polyline. radius: float or list per path point. Parallel-transport frames."""
        n = len(path)
        rad = radius if isinstance(radius, (list, tuple)) else [radius] * n
        # split rows at island cuts
        pts, rs, us = [path[0]], [rad[0]], [0.0]
        acc = 0.0
        for k in range(1, n):
            a, b = path[k - 1], path[k]
            L = (b - a).length
            nxt = (math.floor(acc / seg) + 1) * seg
            while nxt < acc + L - 1e-4:
                t = (nxt - acc) / L
                pts.append(a.lerp(b, t))
                rs.append(rad[k - 1] + (rad[k] - rad[k - 1]) * t)
                us.append(nxt)
                nxt += seg
            acc += L
            pts.append(b)
            rs.append(rad[k])
            us.append(acc)
        # frames
        tans = []
        for k in range(len(pts)):
            a = pts[max(k - 1, 0)]
            b = pts[min(k + 1, len(pts) - 1)]
            tans.append((b - a).normalized())
        n1, _ = _perp(tans[0])
        frames = []
        for k, t in enumerate(tans):
            if k:
                n1 = (n1 - t * n1.dot(t)).normalized()
            frames.append((n1.copy(), t.cross(n1).normalized()))
        ring = []
        for k, p in enumerate(pts):
            a1, a2 = frames[k]
            row = []
            for j in range(sides + 1):
                ang = phase + 2 * math.pi * j / sides
                row.append(p + (a1 * math.cos(ang) + a2 * math.sin(ang)) * rs[k])
            ring.append(row)
        # sections between cuts
        start = 0
        for k in range(1, len(pts)):
            cut = abs((us[k] / seg) - round(us[k] / seg)) < 1e-6 and us[k] > 0
            if cut or k == len(pts) - 1:
                P = ring[start:k + 1]
                u0 = us[start]
                UV = [[(us[i] - u0, 2 * math.pi * rs[i] * j / sides) for j in range(sides + 1)]
                      for i in range(start, k + 1)]

                def outward(i, j, c, s=start):
                    return c - pts[s + i]
                self.grid(P, UV, key, outward)
                start = k
        if caps[0]:
            self.cap(ring[0][:-1], pts[0], -tans[0], key)
        if caps[1]:
            self.cap(ring[-1][:-1], pts[-1], tans[-1], key)

    def cap(self, loop, centre, normal, key):
        a1, a2 = _perp(normal)
        uvs = [((p - centre).dot(a1), (p - centre).dot(a2)) for p in loop]
        self.face(list(loop), uvs, key, normal)

    def lathe(self, profile, sides, key, origin=Vector(), closed=True, phase=0.0, rot=None):
        """Revolve a (r, z) profile around the vertical axis through origin. A closed profile (default) is a solid
        whose outline runs either way; faces are flipped to face away from the profile's inside. rot: 3x3 Matrix
        turning the local vertical axis (e.g. a wheel)."""
        R = rot or Matrix.Identity(3)
        prof = list(profile)
        if closed and prof[0] != prof[-1]:
            prof.append(prof[0])
        area = sum(prof[k][0] * prof[k + 1][1] - prof[k + 1][0] * prof[k][1] for k in range(len(prof) - 1))
        sgn = 1.0 if area >= 0 else -1.0
        P, UV = [], []
        u = 0.0
        for k, (r, z) in enumerate(prof):
            if k:
                u += math.hypot(r - prof[k - 1][0], z - prof[k - 1][1])
            row, uvr = [], []
            for j in range(sides + 1):
                ang = phase + 2 * math.pi * j / sides
                row.append(origin + R @ Vector((r * math.cos(ang), r * math.sin(ang), z)))
                uvr.append((u, ang * max(r, 0.01)))
            P.append(row)
            UV.append(uvr)

        def outward(i, j, c):
            (r0, z0), (r1, z1) = prof[i], prof[i + 1]
            nr, nz = (z1 - z0) * sgn, -(r1 - r0) * sgn  # 2D outward normal of a CCW outline
            ang = phase + 2 * math.pi * (j + 0.5) / sides
            return R @ Vector((nr * math.cos(ang), nr * math.sin(ang), nz))
        self.grid(P, UV, key, outward)

    def box(self, centre, size, key, rot=None, keys=None):
        """Box. rot: 3x3 Matrix. keys: optional dict face -> key for '+x','-x','+y','-y','+z','-z'."""
        R = rot or Matrix.Identity(3)
        hx, hy, hz = size[0] / 2, size[1] / 2, size[2] / 2
        c = Vector(centre)
        faces = {
            "+x": ([(hx, -hy, -hz), (hx, hy, -hz), (hx, hy, hz), (hx, -hy, hz)], (1, 0, 0), (1, 2)),
            "-x": ([(-hx, hy, -hz), (-hx, -hy, -hz), (-hx, -hy, hz), (-hx, hy, hz)], (-1, 0, 0), (1, 2)),
            "+y": ([(hx, hy, -hz), (-hx, hy, -hz), (-hx, hy, hz), (hx, hy, hz)], (0, 1, 0), (0, 2)),
            "-y": ([(-hx, -hy, -hz), (hx, -hy, -hz), (hx, -hy, hz), (-hx, -hy, hz)], (0, -1, 0), (0, 2)),
            "+z": ([(-hx, -hy, hz), (hx, -hy, hz), (hx, hy, hz), (-hx, hy, hz)], (0, 0, 1), (0, 1)),
            "-z": ([(-hx, hy, -hz), (hx, hy, -hz), (hx, -hy, -hz), (-hx, -hy, -hz)], (0, 0, -1), (0, 1)),
        }
        out = {}
        for name, (corners, nrm, ax) in faces.items():
            pts = [c + R @ Vector(p) for p in corners]
            uvs = [(p[ax[0]] + size[ax[0]] / 2, p[ax[1]] + size[ax[1]] / 2) for p in corners]
            k = (keys or {}).get(name, key)
            img = None
            if isinstance(k, tuple):  # (key, image uv mode 'fwd' or 'rev')
                k, mode = k
                img = [(p[ax[0]] / size[ax[0]] + 0.5, p[ax[1]] / size[ax[1]] + 0.5) for p in corners]
                if mode == "rev":
                    img = [(1.0 - a, b) for a, b in img]
            out[name] = self.face(pts, uvs, k, R @ Vector(nrm), img)
        return out

    def prism(self, outline, depth, key, M=None, cap_keys=(None, None), img_caps=(None, None)):
        """Extrude a 2D outline (x, y list, either winding) along local +z by depth. M: 4x4 placement.
        cap_keys: keys for the z=0 and z=depth caps (default key). img_caps: 'fwd'/'rev' maps the cap image
        over the outline's bounding box (rev mirrors u, for a back face)."""
        M = M or Matrix.Identity(4)
        R = M.to_3x3()
        pts2 = list(outline)
        area = sum(pts2[k][0] * pts2[(k + 1) % len(pts2)][1] - pts2[(k + 1) % len(pts2)][0] * pts2[k][1]
                   for k in range(len(pts2)))
        if area < 0:
            pts2.reverse()
        cx = sum(p[0] for p in pts2) / len(pts2)
        cy = sum(p[1] for p in pts2) / len(pts2)
        xs, ys = [p[0] for p in pts2], [p[1] for p in pts2]
        x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
        u = 0.0
        for k in range(len(pts2)):
            a, b = pts2[k], pts2[(k + 1) % len(pts2)]
            L = math.hypot(b[0] - a[0], b[1] - a[1])
            q = [M @ Vector((a[0], a[1], 0)), M @ Vector((b[0], b[1], 0)), M @ Vector((b[0], b[1], depth)),
                 M @ Vector((a[0], a[1], depth))]
            nrm = R @ Vector((b[1] - a[1], -(b[0] - a[0]), 0))
            self.face(q, [(u, 0), (u + L, 0), (u + L, depth), (u, depth)], key, nrm)
            u += L
        for zc, kk, mode, sgn in ((0.0, cap_keys[0], img_caps[0], -1), (depth, cap_keys[1], img_caps[1], 1)):
            q = [M @ Vector((p[0], p[1], zc)) for p in pts2]
            uvs = [(p[0] - x0, p[1] - y0) for p in pts2]
            img = None
            if mode:
                img = [((p[0] - x0) / (x1 - x0), (p[1] - y0) / (y1 - y0)) for p in pts2]
                if mode == "rev":
                    img = [(1.0 - a, b) for a, b in img]
            self.face(q, uvs, kk or key, R @ Vector((0, 0, sgn)), img)

    def loft(self, rings, key, close_ends=True, centres=None, keys=None):
        """Surface through closed rings (lists of Vector, same count). keys(i, j) -> key per quad (optional)."""
        n = len(rings[0])
        P, UV = [], []
        us = [0.0]
        for i in range(1, len(rings)):
            c0 = sum(rings[i - 1], Vector()) / n
            c1 = sum(rings[i], Vector()) / n
            us.append(us[-1] + (c1 - c0).length)
        for i, r in enumerate(rings):
            row = list(r) + [r[0]]
            v = [0.0]
            for j in range(1, len(row)):
                v.append(v[-1] + (row[j] - row[j - 1]).length)
            P.append(row)
            UV.append([(us[i], vv) for vv in v])
        cs = centres or [sum(r, Vector()) / n for r in rings]
        if keys is None:
            self.grid(P, UV, key, lambda i, j, c: c - cs[i])
        else:
            for i in range(len(P) - 1):
                for j in range(n):
                    sub_p = [P[i][j:j + 2], P[i + 1][j:j + 2]]
                    sub_uv = [UV[i][j:j + 2], UV[i + 1][j:j + 2]]
                    self.grid(sub_p, sub_uv, keys(i, j), lambda a, b, c, ii=i: c - cs[ii])
        if close_ends:
            self.cap(rings[0], cs[0], cs[0] - cs[1], key)
            self.cap(rings[-1], cs[-1], cs[-1] - cs[-2], key)

    # ------------------------------------------------------------ finish

    def finish(self, name, sharp_deg=40.0):
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=0.0004)
        bmesh.ops.dissolve_degenerate(self.bm, edges=self.bm.edges, dist=0.0001)
        for f in self.bm.faces:
            f.smooth = True
        lim = math.radians(sharp_deg)
        for e in self.bm.edges:
            if not e.is_manifold:
                e.smooth = False
                continue
            e.smooth = e.calc_face_angle(0) < lim
        me = bpy.data.meshes.new(name)
        self.bm.to_mesh(me)
        self.bm.free()
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        ob["keys"] = list(self.keys)
        return ob


# ---------------------------------------------------------------- shapes


def arc(centre, radius, a0, a1, n, plane=("x", "z")):
    """Points on a circular arc in an axis plane (angles in degrees)."""
    out = []
    ax = {"x": 0, "y": 1, "z": 2}
    for k in range(n + 1):
        a = math.radians(a0 + (a1 - a0) * k / n)
        p = Vector(centre)
        p[ax[plane[0]]] += radius * math.cos(a)
        p[ax[plane[1]]] += radius * math.sin(a)
        out.append(p)
    return out


def rounded_rect(w, h, r, n=3):
    """Outline of a w x h rectangle centred on the origin with corner radius r."""
    pts = []
    for cx, cy, a0 in ((w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90), (-w / 2 + r, -h / 2 + r, 180),
                       (w / 2 - r, -h / 2 + r, 270)):
        for k in range(n + 1):
            a = math.radians(a0 + 90 * k / n)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def placement(origin, x_axis, y_axis):
    """4x4 matrix with local x, y along the given directions and z = x cross y, at origin."""
    x = Vector(x_axis).normalized()
    y = Vector(y_axis).normalized()
    z = x.cross(y).normalized()
    y = z.cross(x)
    M = Matrix.Identity(4)
    for r in range(3):
        M[r][0], M[r][1], M[r][2], M[r][3] = x[r], y[r], z[r], origin[r]
    return M
