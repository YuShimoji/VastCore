"""Space colonization shared by the plane source and DS-011 recipe baker (Blender Z-up)."""
import math

from mathutils import Vector
from mathutils.kdtree import KDTree


def grow(rng, *, CROWN_C, CROWN_R, N_LOBES, LOBE_R, CROWN_BASE, TRUNK_H,
         N_ATTRACT, SEG, INFLUENCE, KILL, TROPISM, PIPE_EXP, BASE_R):
    lobes = []
    for i in range(N_LOBES):
        az = 2 * math.pi * (i + rng.uniform(-0.3, 0.3)) / N_LOBES
        el = math.radians(rng.uniform(-5, 60))
        d = Vector((math.cos(az) * math.cos(el), math.sin(az) * math.cos(el), math.sin(el)))
        lobes.append((CROWN_C + Vector((d.x * CROWN_R.x, d.y * CROWN_R.y, d.z * CROWN_R.z)) * 0.8 + CROWN_C * 0.2,
                      rng.uniform(*LOBE_R)))
    lo = CROWN_C - CROWN_R - Vector((3, 3, 3))
    hi = CROWN_C + CROWN_R + Vector((3, 3, 3))
    att = []
    while len(att) < N_ATTRACT:
        q = Vector((rng.uniform(lo.x, hi.x), rng.uniform(lo.y, hi.y), rng.uniform(lo.z, hi.z)))
        e = q - CROWN_C
        core = (e.x / CROWN_R.x) ** 2 + (e.y / CROWN_R.y) ** 2 + (e.z / CROWN_R.z) ** 2 <= 1
        if q.z >= CROWN_BASE and (core or any((q - c).length <= r for c, r in lobes)):
            att.append(q)
    pos, par = [Vector((0, 0, 0))], [-1]
    lean = Vector((rng.uniform(-0.04, 0.04), rng.uniform(-0.04, 0.04), 1)).normalized()
    while pos[-1].z < TRUNK_H:
        pos.append(pos[-1] + lean * SEG + Vector((rng.gauss(0, 0.012), rng.gauss(0, 0.012), 0)))
        par.append(len(pos) - 2)
    first = next(i for i, p in enumerate(pos) if p.z > TRUNK_H - 0.7)  # limbs start near the trunk top
    taken = set()
    for it in range(400):
        if not att:
            break
        kd = KDTree(len(pos) - first)
        for i in range(first, len(pos)):
            kd.insert(pos[i], i)
        kd.balance()
        pull = {}
        for a in att:
            co, i, d = kd.find(a)
            if d < INFLUENCE:
                pull[i] = pull.get(i, Vector()) + (a - pos[i]).normalized()
        n0 = len(pos)
        for i, dv in pull.items():
            dv = dv.normalized() + TROPISM + Vector((rng.gauss(0, 0.08), rng.gauss(0, 0.08), rng.gauss(0, 0.08)))
            q = pos[i] + dv.normalized() * SEG
            key = (round(q.x / 0.08), round(q.y / 0.08), round(q.z / 0.08))
            if key in taken:
                continue
            taken.add(key)
            pos.append(q)
            par.append(i)
        if len(pos) == n0:
            break
        kd2 = KDTree(len(pos))
        for i, p in enumerate(pos):
            kd2.insert(p, i)
        kd2.balance()
        att = [a for a in att if kd2.find(a)[2] > KILL]
    kids = [[] for _ in pos]
    for i, p in enumerate(par):
        if p >= 0:
            kids[p].append(i)
    for _ in range(2):  # soften the zig-zag of the growth steps (keep the trunk)
        new = [p.copy() for p in pos]
        for i in range(first + 1, len(pos)):
            if kids[i]:
                m = sum((pos[c] for c in kids[i]), Vector()) / len(kids[i])
                new[i] = pos[i] * 0.5 + pos[par[i]] * 0.25 + m * 0.25
        pos = new
    rad = [0.0] * len(pos)
    for i in reversed(range(len(pos))):
        rad[i] = 1.0 if not kids[i] else sum(rad[c] ** PIPE_EXP for c in kids[i]) ** (1 / PIPE_EXP)
    k = BASE_R / rad[0]
    rad = [r * k for r in rad]
    return pos, par, kids, rad, it, len(att)
