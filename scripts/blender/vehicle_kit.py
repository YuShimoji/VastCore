"""Shared parts for the vehicles (scripts/blender/build_vehicles.py). A vehicle is a JSON recipe that lists these parts.

Space: Unity root space of the vehicle in metres, (x right, y up, z forward). build_vehicles.py converts on export.
No part carries its own texture. Every face has a material number (MATS), a UV in metres for the shared tiling detail,
and two vertex values made here: wear (faces born from a bevel) and occlusion (build_vehicles.py).
LODs are rebuilt from the same recipe with fewer sides, no bevels and without the small parts; nothing is decimated.
"""
import math
from bisect import bisect_right

import bmesh
from mathutils import Matrix, Vector
from mathutils.geometry import tessellate_polygon

V = Vector
MATS = ["paint", "frame", "metal", "metal_dark", "rubber", "plastic", "fabric", "canvas", "chequer", "lens_clear",
        "lens_red", "lens_amber", "lamp", "accent", "webbing", "decal"]
MID = {n: i for i, n in enumerate(MATS)}
DECALS = ["gauge", "hazard", "vent", "number", "plate", "label", "target", "mesh"]  # 4 x 2 cells of the decal layer


def rot(e):
    """Euler degrees (x, y, z), applied z, x, y like Unity."""
    x, y, z = (math.radians(a) for a in e)
    return Matrix.Rotation(y, 3, "Y") @ Matrix.Rotation(x, 3, "X") @ Matrix.Rotation(z, 3, "Z")


def frame_to(d):
    """3x3 matrix whose +z points along d, +y as close to up as possible."""
    d = V(d).normalized()
    up = V((0, 1, 0)) if abs(d.y) < 0.95 else V((0, 0, 1))
    x = up.cross(d).normalized()
    return Matrix((x, d.cross(x), d)).transposed()


def fillet(pts, radius, n):
    """Round the inner corners of a polyline."""
    pts = [V(p) for p in pts]
    if radius <= 0 or n < 1 or len(pts) < 3:
        return pts
    out = [pts[0]]
    for a, b, c in zip(pts, pts[1:], pts[2:]):
        r = min(radius, (a - b).length * 0.45, (c - b).length * 0.45)
        p, q = b + (a - b).normalized() * r, b + (c - b).normalized() * r
        for k in range(n + 1):
            t = k / n
            out.append(p * (1 - t) ** 2 + b * 2 * t * (1 - t) + q * t * t)
    return out + [pts[-1]]


def follow(line, t):
    """Value at t of a polyline [[t, value], ...], held flat past its ends."""
    if t <= line[0][0]:
        return line[0][1]
    for (a, x), (b, y) in zip(line, line[1:]):
        if t <= b:
            return x + (y - x) * (t - a) / (b - a)
    return line[-1][1]


def closed_outline(items, radius, step, n):
    """Counter-clockwise 2D outline from [a, b] corners and [centre a, centre b, r, from, to] arcs; corners rounded."""
    pts = []
    for i in items:
        if len(i) == 2:
            pts.append(V((*i, 0)))
        else:
            m = max(2, round(abs(i[4] - i[3]) / step))
            for q in range(m + 1):
                a = math.radians(i[3] + (i[4] - i[3]) * q / m)
                pts.append(V((i[0] + i[2] * math.cos(a), i[1] + i[2] * math.sin(a), 0)))
    if sum(a.x * b.y - b.x * a.y for a, b in zip(pts, pts[1:] + pts[:1])) < 0:
        pts.reverse()
    out = []
    for a, b, c in zip(pts[-1:] + pts[:-1], pts, pts[1:] + pts[:1]):
        if radius <= 0 or n < 1 or (b - a).angle(c - b) < 0.5:
            out.append(b)
            continue
        r = min(radius, (a - b).length * 0.45, (c - b).length * 0.45)
        p, q = b + (a - b).normalized() * r, b + (c - b).normalized() * r
        out += [p * (1 - t) ** 2 + b * 2 * t * (1 - t) + q * t * t for t in (k / n for k in range(n + 1))]
    return out


def inset_outline(pts, d):
    """Move a counter-clockwise outline inwards by d."""
    if not d:
        return pts
    out = []
    for a, b, c in zip(pts[-1:] + pts[:-1], pts, pts[1:] + pts[:1]):
        u, v = (b - a).normalized(), (c - b).normalized()
        m = V((-u.y - v.y, u.x + v.x, 0))
        out.append(b + m * (d / max(0.3, 1 + u.dot(v))))
    return out


def superellipse(w, h, e, n):
    """n points, half width w, half height h, exponent e (2 = ellipse, 4+ = rounded box)."""
    out = []
    for k in range(n):
        a = 2 * math.pi * (k + 0.5) / n
        c, s = math.cos(a), math.sin(a)
        out.append((w * math.copysign(abs(c) ** (2 / e), c), h * math.copysign(abs(s) ** (2 / e), s)))
    return out


class Kit:
    def __init__(self, lod=0):
        self.L = lod
        self.nodes = {}

    # ---------------------------------------------------------------- core

    def sides(self, n, least=3):
        return max(least, int(round(n * (1.0, 0.6, 0.36)[self.L])))

    def add(self, verts, faces, mat, M=None, at=(0, 0, 0), bevel=0.0, mirror=False, node="Body", lod=2, uv=None,
            closed=True):
        if self.L > lod:
            return
        bm = bmesh.new()
        layer = bm.faces.layers.int.new("wear")
        vs = [bm.verts.new(v) for v in verts]
        for f in faces:
            try:
                bm.faces.new([vs[i] for i in f])
            except ValueError:
                pass
        if closed:
            bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
            bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.normal_update()
        if bevel > 0 and (self.L == 0 or (self.L == 1 and bevel >= 0.02)):
            edges = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle(0) > 0.6]
            if edges:
                r = bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=2 if self.L == 0 and bevel >= 0.012 else 1,
                                    profile=0.6, affect="EDGES", clamp_overlap=True)
                for f in r["faces"]:
                    f[layer] = 1
        bm.normal_update()
        bm.verts.index_update()
        P = [v.co.copy() for v in bm.verts]
        F, W, A, U = [], [], [], []
        for f in bm.faces:
            F.append([v.index for v in f.verts])
            W.append(f[layer])
            A.append(MID[mat(f.normal, f.calc_center_median()) if callable(mat) else mat])
            n = f.normal
            ax = max(range(3), key=lambda i: abs(n[i]))
            i, j = [(2, 1), (0, 2), (0, 1)][ax]
            U.append(uv if uv else [(v.co[i], v.co[j]) for v in f.verts])
        bm.free()
        M = M or Matrix.Identity(3)
        P = [M @ p + V(at) for p in P]
        self.nodes.setdefault(node, []).append((P, F, A, W, U, lod == 2))
        if mirror:
            Q = [V((-p.x, p.y, p.z)) for p in P]
            self.nodes[node].append((Q, [f[::-1] for f in F], A, W, [u[::-1] for u in U], lod == 2))

    # ---------------------------------------------------------------- simple parts (used directly in recipes)

    def p_box(self, at, size, mat="frame", rot_deg=(0, 0, 0), bevel=0.01, taper=(1, 1), **k):
        """taper: x and z scale of the top face."""
        x, y, z = (s / 2 for s in size)
        tx, tz = taper
        v = [(-x, -y, -z), (x, -y, -z), (x, -y, z), (-x, -y, z),
             (-x * tx, y, -z * tz), (x * tx, y, -z * tz), (x * tx, y, z * tz), (-x * tx, y, z * tz)]
        f = [(0, 1, 2, 3), (7, 6, 5, 4), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
        self.add(v, f, mat, rot(rot_deg), at, bevel, **k)

    def p_tube(self, pts, r=0.025, mat="frame", round=0.0, sides=10, closed_loop=False, **k):
        path = fillet(pts, round, (4, 2, 1)[self.L])
        radii = r if isinstance(r, list) else [r]
        n = self.sides(sides if max(radii) >= 0.012 else 6)
        verts, faces, x = [], [], None
        N = len(path)
        for i, p in enumerate(path):
            t = (path[(i + 1) % N] - path[i - 1]) if closed_loop else (path[min(i + 1, N - 1)] - path[max(i - 1, 0)])
            t.normalize()
            x = frame_to(t).col[0].copy() if x is None else (x - t * x.dot(t)).normalized()
            y = t.cross(x)
            q = i / (N - 1) * (len(radii) - 1)
            rr = radii[int(q)] + (radii[min(int(q) + 1, len(radii) - 1)] - radii[int(q)]) * (q % 1)
            for j in range(n):
                a = 2 * math.pi * j / n
                verts.append(p + (x * math.cos(a) + y * math.sin(a)) * rr)
        for i in range(N if closed_loop else N - 1):
            for j in range(n):
                a, b, c = i * n, ((i + 1) % N) * n, (j + 1) % n
                faces.append((a + j, a + c, b + c, b + j))
        if not closed_loop:
            faces += [tuple(range(n))[::-1], tuple(range((N - 1) * n, N * n))]
        self.add(verts, faces, mat, **k)

    def p_lathe(self, at, profile, mat="metal", axis=(0, 0, 1), sides=20, bevel=0.0, phase=0.0, **k):
        """Solid of revolution. profile: (radius, along axis), from one end on the axis to the other."""
        n = self.sides(sides, 5)
        M = frame_to(axis)
        verts, faces, rows = [], [], []
        for r, h in profile:
            if r < 1e-5:
                rows.append([len(verts)] * n)
                verts.append((0, 0, h))
            else:
                rows.append(list(range(len(verts), len(verts) + n)))
                verts += [(r * math.cos(2 * math.pi * (j + phase) / n), r * math.sin(2 * math.pi * (j + phase) / n), h)
                          for j in range(n)]
        for a, b in zip(rows, rows[1:]):
            for j in range(n):
                q = [a[j], a[(j + 1) % n], b[(j + 1) % n], b[j]]
                q = [v for i, v in enumerate(q) if v not in q[:i]]
                if len(q) > 2:
                    faces.append(q)
        ring = tuple(profile[0]) == tuple(profile[-1])  # a closed outline has a hole through it, so no end caps
        for row, flip in ((rows[0], True), (rows[-1], False)):
            if row[0] != row[-1] and not ring:
                faces.append(row[::-1] if flip else row)
        self.add(verts, faces, mat, M, at, bevel, **k)

    def p_plate(self, at, outline, thick, mat="paint", rot_deg=(0, 0, 0), bevel=0.008, **k):
        """Flat outline (local x, y) extruded along local z, centred on it."""
        n, h = len(outline), thick / 2
        v = [(x, y, -h) for x, y in outline] + [(x, y, h) for x, y in outline]
        f = [tuple(range(n))[::-1], tuple(range(n, 2 * n))] + [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
        self.add(v, f, mat, rot(rot_deg), at, bevel, **k)

    def p_panel(self, outline, skin, on="side", plan=None, crown=0.0, holes=(), thick=0.02, out=0.0, inset=0.0, round=0.0,
                mat="paint", bevel=0.005, **k):
        """Body panel: a flat drawing laid on a curved skin, so neighbours share one surface and an even gap (inset).
        on side: drawn in (z, y), skin [[y, x]], plan [[z, added x]]. on top: (x, z), skin [[z, y]]. on front or rear: (x, y),
        skin [[y, z]]. crown: how much top, front and rear fall away per x squared. out: offset outwards. The inside is left open."""
        face = -1 if on == "rear" else 1
        step, n = (11, 20, 36)[self.L], (4, 2, 0)[self.L]
        loops = [inset_outline(closed_outline(outline, round, step, n), inset)]
        loops += [inset_outline(closed_outline(h, round, step, n), -inset) for h in holes]
        flat = [p for loop in loops for p in loop]
        lo, hi = (min(p.x for p in loops[0]), max(p.x for p in loops[0]))
        cut_b = [b for b, _ in skin[1:-1]]
        cut_a = [z for z, _ in (plan or [])[1:-1]] if on == "side" else [lo + (hi - lo) * i / m for m in [(6, 4, 2)[self.L]] for i in range(1, m)] if crown else []
        cut_a += [sum(p.x for p in h) / len(h) for h in loops[1:]]
        # enough points inside a big panel for the occlusion to fall off smoothly
        gap = (0.24, 0.45, 9)[self.L]
        for cuts, axis in ((cut_a, 0), (cut_b, 1)):
            ends = sorted([min(p[axis] for p in loops[0]), max(p[axis] for p in loops[0])] + cuts)
            for a, b in zip(ends, ends[1:]):
                m = int((b - a) / gap)
                cuts += [a + (b - a) * i / (m + 1) for i in range(1, m + 1)]
        cut_a, cut_b = sorted(cut_a), sorted(cut_b)
        bm = bmesh.new()
        vs = [bm.verts.new(p) for p in flat]
        for t in tessellate_polygon(loops):
            if (flat[t[1]] - flat[t[0]]).cross(flat[t[2]] - flat[t[0]]).z < 0:
                t = t[::-1]
            bm.faces.new([vs[i] for i in t])
        for cuts, axis in ((cut_a, 0), (cut_b, 1)):
            for c in cuts:
                bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5, plane_co=(c, c, 0),
                                       plane_no=(1 - axis, axis, 0))

        def cell(f):
            m = f.calc_center_median()
            return bisect_right(cut_a, m.x), bisect_right(cut_b, m.y)
        same = [e for e in bm.edges if len(e.link_faces) == 2 and cell(e.link_faces[0]) == cell(e.link_faces[1])]
        bmesh.ops.dissolve_edges(bm, edges=same, use_verts=False, use_face_split=False)
        idle = [v for v in bm.verts if len(v.link_edges) == 2 and abs(v.calc_edge_angle(0)) < 1e-3]
        bmesh.ops.dissolve_verts(bm, verts=idle)
        bm.verts.index_update()

        def place(p, back):
            a, b = p.x, p.y
            d = follow(skin, b) + (follow(plan, a) if plan else 0) - face * crown * a * a + face * (out - back)
            return (d, b, a) if on == "side" else (a, d, b) if on == "top" else (a, b, d)
        N = len(bm.verts)
        verts = [place(v.co, 0) for v in bm.verts] + [place(v.co, thick) for v in bm.verts]
        # (z, y) and (x, z) are left-handed seen from outside, (x, y) is right-handed from the front
        flip = on != "front"
        faces = []
        for f in bm.faces:
            ring = [v.index for v in f.verts]
            if f.normal.z < 0:
                ring.reverse()
            if flip:
                ring.reverse()
            faces.append(ring)
            for a, b in zip(ring, ring[1:] + ring[:1]):
                e = bm.edges.get((bm.verts[a], bm.verts[b])) if bm.verts.ensure_lookup_table() is None else None
                if e and len(e.link_faces) == 1:
                    faces.append([b, a, a + N, b + N])
        bm.free()
        self.add(verts, faces, mat, bevel=bevel, closed=False, **k)

    def p_loft(self, sections, mat="paint", top=None, top_min=0.5, e=3.0, n=24, bevel=0.0, **k):
        """Closed skin through sections (centre xyz, half width, half height[, tilt degrees about x]).
        top: other material for the faces that look up more than top_min."""
        n = max(8, self.sides(n) // 2 * 2)
        verts, faces = [], []
        for s in sections:
            c, w, h = V(s[0]), s[1], s[2]
            R = rot((s[3] if len(s) > 3 else 0, 0, 0))
            verts += [c + R @ V((x, y, 0)) for x, y in superellipse(w, h, e, n)]
        for i in range(len(sections) - 1):
            for j in range(n):
                a, b, c = i * n, (i + 1) * n, (j + 1) % n
                faces.append((a + j, a + c, b + c, b + j))
        m = len(sections) - 1
        faces += [tuple(range(n))[::-1], tuple(range(m * n, m * n + n))]
        key = (lambda nn, c: top if nn.y > top_min else mat) if top else mat
        self.add(verts, faces, key, bevel=bevel, **k)

    def p_arc(self, at, radius, width, a0, a1, mat="plastic", thick=0.012, dome=0.03, lip=0.03, steps=14, **k):
        """Mudguard: an arc about the x axis (0 = forward, 90 = up) with a domed section and turned-down edges."""
        S = max(4, self.sides(steps))
        w = width / 2
        sec = [(-w, -lip), (-w * 0.96, 0), (-w * 0.5, dome * 0.8), (0, dome), (w * 0.5, dome * 0.8), (w * 0.96, 0), (w, -lip)]
        sec += [(x * 0.96, y - thick) for x, y in reversed(sec)]
        m = len(sec)
        verts, faces = [], []
        for i in range(S + 1):
            a = math.radians(a0 + (a1 - a0) * i / S)
            for x, y in sec:
                verts.append((x, (radius + y) * math.sin(a), (radius + y) * math.cos(a)))
        for i in range(S):
            for j in range(m):
                faces.append((i * m + j, i * m + (j + 1) % m, (i + 1) * m + (j + 1) % m, (i + 1) * m + j))
        faces += [tuple(range(m)), tuple(range(S * m, S * m + m))[::-1]]
        self.add(verts, faces, mat, at=at, **k)

    def p_decal(self, at, size, cell, rot_deg=(0, 0, 0), lod=1, **k):
        """Quad with a cell of the shared decal layer. Local +z is the visible side."""
        x, y = size[0] / 2, size[1] / 2
        i = DECALS.index(cell)
        u0, v0 = (i % 4) / 4, 1 - (i // 4 + 1) / 2
        g = 0.004
        # the kit space is shown left-handed, so the picture runs from +x to -x
        uv = [(u0 + 0.25 - g, v0 + g), (u0 + g, v0 + g), (u0 + g, v0 + 0.5 - g), (u0 + 0.25 - g, v0 + 0.5 - g)]
        self.add([(-x, -y, 0), (x, -y, 0), (x, y, 0), (-x, y, 0)], [(0, 1, 2, 3)], "decal", rot(rot_deg), at, uv=uv,
                 closed=False, lod=lod, **k)

    # ---------------------------------------------------------------- built parts

    def p_wheel(self, at=(0, 0, 0), R=0.38, width=0.30, rim=0.215, lugs=18, rim_mat="metal", ring_mat="accent",
                node="Wheel", mirror=False):
        """Off-road wheel on the x axis, outer face at +x. Tread blocks are geometry, so the outline is not a circle."""
        k = dict(node=node, mirror=mirror)
        c, w, ax = V(at), width / 2, (1, 0, 0)
        Rc = R - 0.024
        self.p_lathe(c, [(rim * 0.9, -w * 0.72), (rim, -w * 0.86), (rim + 0.03, -w * 0.99), (Rc - 0.075, -w * 1.02),
                         (Rc - 0.025, -w * 0.93), (Rc, -w * 0.7), (Rc + 0.004, 0), (Rc, w * 0.7), (Rc - 0.025, w * 0.93),
                         (Rc - 0.075, w * 1.02), (rim + 0.03, w * 0.99), (rim, w * 0.86), (rim * 0.9, w * 0.72), (rim * 0.9, -w * 0.72)],
                     "rubber", ax, 36, **k)
        n = lugs if self.L == 0 else lugs // 2
        for i in range(n if self.L < 2 else 0):
            for row, (x, half, ln, sk) in enumerate(((-0.74, 0.26, 0.050, 0), (-0.24, 0.21, 0.056, 24), (0.24, 0.21, 0.056, -24),
                                                     (0.74, 0.26, 0.050, 0))):
                a = 2 * math.pi * (i + (0.5 if row in (1, 3) else 0)) / n
                Q = Matrix.Rotation(a, 3, "X")
                drop = 0.010 if row in (0, 3) else 0.0
                M = Q @ Matrix.Rotation(math.radians(sk), 3, "Y")
                ln2 = ln * (1.0 if self.L == 0 else 1.7)
                bx, bz, y0, y1 = half * w, ln2 / 2, -0.03, 0.0
                v = [(-bx, y0, -bz), (bx, y0, -bz), (bx, y0, bz), (-bx, y0, bz),
                     (-bx * .9, y1, -bz * .8), (bx * .9, y1, -bz * .8), (bx * .9, y1, bz * .8), (-bx * .9, y1, bz * .8)]
                self.add(v, [(7, 6, 5, 4), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)], "rubber", M,
                         c + V((x * w, 0, 0)) + Q @ V((0, R - drop, 0)), lod=1, closed=False, **k)
        # rim: barrel, dish, spokes, bead ring with bolts, hub
        self.p_lathe(c, [(rim * 0.55, -w * 0.5), (rim * 0.93, -w * 0.55), (rim * 0.93, w * 0.55), (rim * 0.86, w * 0.55),
                         (rim * 0.80, w * 0.05), (0, w * 0.02)], "metal_dark", ax, 24, **k)
        for i in range(6):
            a = 2 * math.pi * i / 6
            Q = Matrix.Rotation(a, 3, "X")
            s0, s1, x0, x1 = 0.024, 0.038, w * 0.60, w * 0.70
            y0, y1 = 0.03, rim * 0.92
            v = [(x0 - .03, y0, -s0), (x0 - .03, y0, s0), (x1 - .03, y1, s1), (x1 - .03, y1, -s1),
                 (x0 + .012, y0, -s0 * .8), (x0 + .012, y0, s0 * .8), (x1, y1, s1 * .8), (x1, y1, -s1 * .8)]
            self.add(v, [(3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], rim_mat, Q, c,
                     0.006, lod=1, **k)
        self.p_lathe(c, [(rim * 0.88, w * 0.62), (rim * 1.05, w * 0.72), (rim * 1.07, w * 0.92), (rim * 0.98, w * 0.98),
                         (rim * 0.88, w * 0.86), (rim * 0.88, w * 0.62)], ring_mat, ax, 28, **k)
        for i in range(12):
            a = 2 * math.pi * (i + 0.5) / 12
            self.p_lathe(c + V((w * 0.95, rim * 0.98 * math.cos(a), rim * 0.98 * math.sin(a))),
                         [(0, -0.006), (0.009, -0.006), (0.009, 0.007), (0, 0.007)], "metal", ax, 6, lod=0, **k)
        self.p_lathe(c, [(0.062, w * 0.1), (0.062, w * 0.62), (0.045, w * 0.74), (0, w * 0.76)], "metal", ax, 14, 0.004, lod=1, **k)
        for i in range(5):
            a = 2 * math.pi * i / 5
            self.p_lathe(c + V((w * 0.66, 0.045 * math.cos(a), 0.045 * math.sin(a))), [(0.008, -0.02), (0.008, 0.02), (0, 0.022)],
                         "metal", ax, 6, lod=0, **k)

    def p_hub(self, R=0.38, width=0.30, node="Hub"):
        """Knuckle, disc and mudguard. Moves with the suspension and the steering, does not spin. Outer side at +x."""
        k = dict(node=node)
        w = width / 2
        self.p_lathe((-w * 0.55, 0, 0), [(0, -0.008), (0.15, -0.008), (0.15, 0.008), (0, 0.008)], "metal", (1, 0, 0), 24, lod=1, **k)
        self.p_box((-w * 0.72, 0.09, 0.075), (0.07, 0.13, 0.075), "accent", (30, 0, 0), 0.012, lod=1, **k)
        self.p_box((-w * 1.05, 0.0, 0), (0.08, 0.24, 0.10), "metal_dark", bevel=0.015, taper=(0.8, 0.7), **k)
        self.p_arc((0, 0, 0), R + 0.06, width + 0.07, 8, 158, "frame", 0.014, 0.022, 0.035, **k)
        for a in (52, 118):
            c, s = math.cos(math.radians(a)), math.sin(math.radians(a))
            self.p_tube([(-w * 1.05, 0.06 * s, 0.05 * c), (-w * 1.28, 0.25 * s, 0.25 * c), (-w * 1.1, (R + .05) * s, (R + .05) * c),
                         (0, (R + .065) * s, (R + .065) * c)], 0.010, "metal_dark", 0.05, 8, lod=1, **k)

    def p_arm(self, spread=0.20, rise=0.17, node="Arm"):
        """Double wishbone from the chassis pivots (z = 0) to the knuckle (z = 1); the game scales z to the real length."""
        k = dict(node=node)
        for y, r, s in ((-0.045, 0.021, spread), (rise - 0.045, 0.016, spread * 0.8)):
            for d in (-1, 1):
                self.p_tube([(d * s, y, 0), (d * 0.028, y * 0.75, 0.94)], r, "frame", 0, 10, **k)
                self.p_lathe((d * s, y, 0.0), [(0.032, -0.035), (0.032, 0.035)], "metal_dark", (1, 0, 0), 10, 0.004, lod=0, **k)
            self.p_tube([(-s * 0.55, y * 0.9, 0.43), (s * 0.55, y * 0.9, 0.43)], r * 0.8, "frame", 0, 8, lod=1, **k)
            self.p_lathe((0, y * 0.75, 0.96), [(0.030, -0.03), (0.036, 0), (0.030, 0.03)], "metal", (0, 1, 0), 10, lod=1, **k)
        self.p_tube([(-spread * 0.5, 0.05, 0.0), (-0.05, 0.03, 0.95)], 0.010, "metal", 0, 8, lod=0, **k)  # tie rod
        self.p_tube([(0.10, 0.12, 0.0), (0.14, 0.24, 0.45), (0.05, 0.05, 0.96)], 0.007, "rubber", 0.1, 6, lod=0, **k)  # hose

    def p_shock(self, r=0.050, wire=0.0095, turns=7, node="Shock"):
        """Coil-over of length 1 along z: body, rod, spring, reservoir. The game scales z to the real length."""
        k = dict(node=node)
        ax = (0, 0, 1)
        self.p_lathe((0, 0, 0), [(0, 0), (0.024, 0.0), (0.024, 0.06), (0.032, 0.07), (0.032, 0.60), (0.016, 0.62), (0.016, 0.94),
                                 (0.024, 0.95), (0.024, 1.0), (0, 1.0)], "metal", ax, 14, **k)
        for z in (0.10, 0.90):
            self.p_lathe((0, 0, z), [(0, -0.02), (r + 0.012, -0.02), (r + 0.012, 0.02), (0, 0.02)], "metal_dark", ax, 14, lod=1, **k)
        if self.L < 2:
            step = (10, 6)[self.L]
            pts = []
            for i in range(turns * step + 1):
                a = 2 * math.pi * i / step
                pts.append((r * math.cos(a), r * math.sin(a), 0.12 + 0.76 * i / (turns * step)))
            self.p_tube(pts, wire, "accent", 0, 6, **k)
        else:
            self.p_lathe((0, 0, 0), [(r, 0.12), (r, 0.88)], "accent", ax, 14, **k)

    def p_seat(self, at, w=0.25, lean=14, belt="webbing", **k):
        """Bucket seat; at = front lower edge centre of the cushion."""
        x, y, z = at
        self.p_loft([((x, y + .06, z + .02), w * .86, .045), ((x, y + .09, z - .06), w * .98, .075), ((x, y + .07, z - .30), w * .98, .075),
                     ((x, y + .05, z - .46), w * .9, .06)], "fabric", e=4, n=20, **k)
        L, u = math.sin(math.radians(lean)), math.cos(math.radians(lean))

        def b(t, f=0.0):  # point on the back: t metres up, f forward
            return (x, y + .10 + t * u + f * L, z - .43 - t * L + f * u)
        T = -90 - lean
        self.p_loft([(b(0), w * .92, .055, T), (b(.12), w, .06, T), (b(.38), w * .98, .055, T), (b(.55), w * .74, .05, T),
                     (b(.60), w * .52, .045, T), (b(.72), w * .50, .05, T), (b(.76), w * .40, .035, T)], "fabric", e=4, n=20, **k)
        for s in (-1, 1):  # bolsters and shell edge
            p = [b(.02, .06), b(.20, .085), b(.40, .06), b(.52, .02)]
            self.p_tube([(q[0] + s * w * .88, q[1], q[2]) for q in p], [.030, .042, .038, .02], "plastic", 0, 10, **k)
            self.p_tube([(x + s * w * .86, y + .11, z + .0), (x + s * w * .93, y + .15, z - .18), (x + s * w * .88, y + .12, z - .40)],
                        [.02, .04, .03], "plastic", 0, 10, **k)
            c, d = b(.56, .058), b(.04, .075)
            self.p_tube([(x + s * .07, c[1], c[2]), (x + s * .085, (c[1] + d[1]) / 2, (c[2] + d[2]) / 2 + .015), (x + s * .05, d[1], d[2])],
                        .013, belt, 0, 4, lod=1, **{a: v for a, v in k.items() if a != "lod"})
        self.p_box((x, y, z - .22), (w * 1.5, .06, .40), "metal_dark", lod=1, **{a: v for a, v in k.items() if a != "lod"})

    def p_lamp(self, at, r=0.075, axis=(0, 0, 1), lens="lamp", body="plastic", depth=0.09, guard=False, **k):
        """Round lamp: bowl, bezel, recessed lens."""
        self.p_lathe(at, [(0, -depth), (r * .55, -depth), (r * .95, -depth * .35), (r * 1.08, -.012), (r * 1.08, .012), (r * .94, .016),
                          (r * .90, -.004)], body, axis, 18, **k)
        self.p_lathe(at, [(r * .92, -.012), (r * .92, -.002), (r * .6, .010), (0, .014)], lens, axis, 18, **k)
        if guard:
            M = frame_to(axis)
            for s in (-1, 1):
                self.p_tube([V(at) + M @ V((-r, s * r * .35, .02)), V(at) + M @ V((0, s * r * .38, .034)), V(at) + M @ V((r, s * r * .35, .02))],
                            .005, "metal_dark", .02, 6, lod=0, **{a: v for a, v in k.items() if a != "lod"})

    def p_engine(self, at=(0, 0, 0), **k):
        """Air-cooled flat engine with ducting, exhaust and belt drive; at = block centre, output end towards -z."""
        c = V(at)
        self.p_box(c, (.34, .30, .46), "metal_dark", bevel=.02, **k)
        self.p_box(c + V((0, -.17, 0)), (.28, .06, .40), "metal", bevel=.012, taper=(1.1, 1.05), **k)
        for s in (-1, 1):
            for z in (-.11, .11):
                for i in range(7 if self.L == 0 else 3):
                    q = i / (6 if self.L == 0 else 2)
                    self.p_box(c + V((s * (.19 + .13 * q), -.02, z)), (.010 if self.L == 0 else .03, .19, .19), "metal", bevel=.004, lod=1, **k)
            self.p_box(c + V((s * .36, -.02, 0)), (.06, .16, .43), "accent", bevel=.018, **k)
        self.p_lathe(c + V((0, .02, -.235)), [(0, -.05), (.10, -.05), (.105, -.03), (.085, -.02), (.105, -.01), (.10, .01), (0, .01)], "metal",
                     (0, 0, 1), 20, lod=1, **k)
        self.p_lathe(c + V((.12, .20, -.20)), [(0, -.06), (.055, -.06), (.06, -.04), (.06, .10), (0, .10)], "metal_dark", (0, 0, 1), 16, .006, lod=1, **k)
        # intake: two filters on runners
        for s in (-1, 1):
            self.p_tube([c + V((s * .26, .06, .02)), c + V((s * .24, .22, .02)), c + V((s * .15, .27, .02))], .026, "metal", .06, 10, lod=1, **k)
            self.p_lathe(c + V((s * .12, .27, .02)), [(.04, -.09), (.062, -.09), (.066, -.07), (.066, .07), (.062, .09), (0, .09)], "accent",
                         (0, 0, 1), 16, .004, **k)

    def p_exhaust(self, at, half=0.30, r=0.075, **k):
        """Cross-mounted silencer with straps, two tips and four headers running forward."""
        c = V(at)
        self.p_lathe(c, [(0, -half), (r * .8, -half), (r, -half + .03), (r, half - .03), (r * .8, half), (0, half)], "metal", (1, 0, 0), 20, **k)
        for s in (-1, 1):
            self.p_lathe(c + V((s * half * .55, 0, 0)), [(r + .006, -.014), (r + .006, .014)], "metal_dark", (1, 0, 0), 20, lod=1, **k)
            self.p_tube([c + V((s * half * .3, -.02, -.02)), c + V((s * half * .34, -.035, -r - .04)), c + V((s * half * .36, .0, -r - .16))],
                        .026, "metal", .04, 12, **k)
            for d in (0, .14):
                self.p_tube([c + V((s * (half - .05 - d), 0, .03)), c + V((s * (half + .06 - d * .5), -.10, .16)), c + V((s * .33, -.16, .36 + d))],
                            .018, "metal", .08, 8, lod=1, **k)

    def p_jerrycan(self, at, mat="paint", rot_deg=(0, 0, 0), **k):
        R, c = rot(rot_deg), V(at)
        self.p_box(c, (.17, .40, .33), mat, rot_deg, .028, **k)
        for s in (-1, 1):
            for z in (-1, 1):
                self.p_box(c + R @ V((s * .086, -.02, 0)), (.008, .035, .30), mat, tuple(V(rot_deg) + V((z * 42, 0, 0))), .003, lod=0, **k)
        for x in (-.045, 0, .045):
            self.p_tube([c + R @ V((x, .19, -.10)), c + R @ V((x, .245, -.08)), c + R @ V((x, .245, .06)), c + R @ V((x, .19, .08))], .009, mat, .02, 6,
                        lod=0, **k)
        self.p_lathe(c + R @ V((0, .215, .13)), [(.032, -.03), (.032, .025), (0, .03)], "metal_dark", R @ V((0, 1, 0)), 12, .004, lod=1, **k)

    def p_bag(self, at, size, mat="canvas", straps=2, strap_mat="webbing", **k):
        """Soft roll lying along x with straps."""
        c = V(at)
        L, h, d = (s / 2 for s in size)
        n = max(8, self.sides(18) // 2 * 2)
        rows, verts, faces = [(-1, .55), (-.93, .86), (-.6, 1.0), (-.2, .96), (.25, 1.0), (.65, .97), (.93, .84), (1, .5)], [], []
        for i, (x, s) in enumerate(rows):
            verts += [(x * L, y * s * (1 + .04 * math.sin(i * 2.1)), z * s) for z, y in superellipse(d, h, 2.5, n)]
        for i in range(len(rows) - 1):
            for j in range(n):
                faces.append((i * n + j, i * n + (j + 1) % n, (i + 1) * n + (j + 1) % n, (i + 1) * n + j))
        faces += [tuple(range(n)), tuple(range((len(rows) - 1) * n, len(rows) * n))]
        self.add(verts, faces, mat, at=c, **k)
        for i in range(straps):
            x = L * 1.1 * ((i + .5) / straps * 2 - 1) * .75
            ring = [c + V((x, y * 1.015, z * 1.015)) for z, y in superellipse(d, h, 2.5, n)]
            self.p_tube(ring, .012, strap_mat, 0, 4, closed_loop=True, lod=1, **k)

    def p_rotor(self, r=0.41, blades=3, chord=0.075, node="Rotor", mat="plastic"):
        """Twisted propeller blades and spinner about +y."""
        k = dict(node=node)
        st = [(.05, .55, 24, .010), (.12, .95, 20, .010), (.35, 1.0, 13, .007), (.7, .78, 8, .005), (.95, .5, 5, .004), (1.0, .22, 4, .002)]
        if self.L:
            st = [st[0], st[2], st[4], st[5]]
        for b in range(blades):
            Q = Matrix.Rotation(2 * math.pi * b / blades, 3, "Y")
            verts, faces = [], []
            for t, cs, tw, th in st:
                h, a = chord * cs / 2, math.radians(tw)
                for z, y in ((-h, 0), (0, th), (h, 0), (0, -th * .4)):
                    verts.append((r * t, z * math.sin(a) + y * math.cos(a), z * math.cos(a) - y * math.sin(a)))
            for i in range(len(st) - 1):
                for j in range(4):
                    faces.append((i * 4 + j, i * 4 + (j + 1) % 4, (i + 1) * 4 + (j + 1) % 4, (i + 1) * 4 + j))
            faces += [(0, 1, 2, 3), tuple(range(len(st) * 4 - 4, len(st) * 4))]
            tip = (lambda nn, c: "accent" if c.length > r * .82 else mat)
            self.add(verts, faces, tip, Q, **k)
        self.p_lathe((0, 0, 0), [(0, -.012), (.045, -.012), (.045, .015), (.02, .04), (0, .042)], "metal", (0, 1, 0), 14, **k)

    # ---------------------------------------------------------------- recipe

    def build(self, recipe):
        for item in recipe["parts"]:
            a = {k: v for k, v in item.items() if k not in ("part", "tag", "note", "rot")}
            if "rot" in item:
                a["rot_deg"] = item["rot"]
            if isinstance(a.get("skin"), str):
                a = {**recipe["skins"][a["skin"]], **{k: v for k, v in a.items() if k != "skin"}}
            try:
                getattr(self, "p_" + item["part"])(**a)
            except Exception as error:
                raise ValueError(f"part {item}: {error}") from error
        return self.nodes
