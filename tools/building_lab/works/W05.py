"""W05 丘の中の住まい。作り方: 先に空洞だけを設計し、丘から引く。壁は設計しない（掘り残りが壁になる）。"""
import math, sys; from pathlib import Path; sys.path.insert(0, str(Path(__file__).resolve().parents[1])); from bl import *
w = Work("W05", "丘の中の住まい", dict(operator="塊からの引き算", unit="掘り跡の型（部屋・通路・天窓・寝床）", interior="空洞そのものが設計", plan="枝分かれする空洞", structure="掘り残した塊"))
w.mat("turf", "rock", (.42, .52, .24), 4); w.mat("raw", "rock", (.86, .74, .56), 2.6); w.mat("lime", "plaster", (.98, .95, .88), 3); w.mat("cloth", None, (.62, .16, .1)); w.mat("clay", None, (.5, .26, .16)); w.mat("sky", None, (.45, .66, .85)); w.mat("floor", "limestone", (.62, .42, .32), 1.6, .6); w.mat("water", None, (.02, .16, .2), rough=.03); w.mat("door", "wood", (.2, .5, .5), 1); w.mat("wood", "plank", (.8, .62, .42), 1.2); w.mat("lamp", None, (1, .62, .25), glow=260); w.mat("leaf", None, (.12, .3, .1))
# 空洞の一覧: 始点・終点（床の高さ）・半径・天井高。これが間取りのすべて
HALL, BED, KIT, UP, BATH = (0, 0, .12), (-7.2, 2.6, .5), (6.6, 1.2, .12), (2.2, 7.6, 3.1), (-4.2, 8.6, 1.3)
V = [("居間", (-1.4, 0, .12), (1.4, .4, .12), 2.9, 4.6), ("寝室", BED, BED, 2.0, 2.7), ("台所", KIT, (7.6, 1.6, .12), 1.9, 2.8), ("二階の間", UP, (3.8, 8.2, 3.1), 2.1, 2.7), ("水の間", BATH, (-5.0, 8.8, 1.3), 2.1, 3.2),
     ("", (0, -14, .12), (0, -2, .12), 1.0, 2.5), ("", (-2, .8, .12), BED, 1.05, 2.6), ("", (2, .6, .12), KIT, 1.05, 2.6), ("", (7.1, 2.9, .12), (7.9, 5.6, 1.7), 1.1, 2.6), ("", (7.9, 5.6, 1.7), (5.9, 7.9, 3.1), 1.1, 2.6), ("", (-6.2, 4.2, .5), (-4.8, 6.7, 1.3), 1.05, 2.6), ("", (-2.3, 8.4, 1.3), (.3, 7.8, 3.1), 1.05, 2.6), ("", (7.4, -12, .12), (7.2, .6, .12), .8, 2.2),
     ("", (0, -7, .12), (0, -4.0, .12), 2.1, 3.7), ("", (-7.2, 4.0, 1.0), (-7.4, 4.6, 1.0), .95, 1.5), ("", (-9.0, 2.4, 1.0), (-9.2, 2.2, 1.0), 1.0, 1.4), ("", (8.6, .2, .95), (8.9, .1, .95), .7, 1.2), ("", (5.4, 8.8, 3.55), (5.8, 9.2, 3.55), 1.0, 1.4)]
def lump(a, b, r, h, n=9):                                # 二つの楕円体を結ぶ塊（空洞の素）
    vs, fs, k = [], [], 12
    for t in range(n):
        f = t / (n - 1); c = Vector(a).lerp(Vector(b), f); d = Vector(b) - Vector(a)
        for i in range(k + 1):
            for j in range(k): p, q = math.pi * i / k, 2 * math.pi * j / k; vs.append(c + Vector((r * math.sin(p) * math.cos(q), r * math.sin(p) * math.sin(q), h * .42 + h * .58 * math.cos(p))))
        o = t * (k + 1) * k; fs += [(o + i * k + j, o + i * k + (j + 1) % k, o + (i + 1) * k + (j + 1) % k, o + (i + 1) * k + j) for i in range(k) for j in range(k)]
        if (Vector(b) - Vector(a)).length < .01: break
    return vs, fs
def raw(name, vs, fs):
    me = bpy.data.meshes.new(name); me.from_pydata(vs, [], fs); o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o); return o
vs, fs = [], []
for _, a, b, r, h in V:
    n = max(2, int((Vector(b) - Vector(a)).length / (r * .35)) + 1); x, y = lump(a, b, r, h, n); fs += [tuple(i + len(vs) for i in f) for f in y]; vs += x
for (x, y, z), r0, r1 in (((0, .2, 3.6), 1.3, .55), ((-5, 8.8, 3.4), 1.0, .45), ((7.0, 1.4, 2.2), .8, .4)):   # 天窓: 下へ開いた筒が光を広げる
    k = 14; o = len(vs); vs += [(x + r * math.cos(6.2832 * i / k), y + r * math.sin(6.2832 * i / k), q) for r, q in ((r0, z), (r1, z + 2), (r1, 14)) for i in range(k)]; fs += [(o + j * k + i, o + j * k + (i + 1) % k, o + (j + 1) * k + (i + 1) % k, o + (j + 1) * k + i) for j in (0, 1) for i in range(k)] + [tuple(range(o, o + k))[::-1], tuple(range(o + 2 * k, o + 3 * k))]
void = raw("void", vs, fs); m = void.modifiers.new("u", "REMESH"); m.mode = "VOXEL"; m.voxel_size = .19
dg = bpy.context.evaluated_depsgraph_get(); vm = bpy.data.meshes.new_from_object(void.evaluated_get(dg))
def base(p):                                              # その場所の床の高さ
    best = None
    for _, a, b, r, h in V:
        a, b = Vector(a), Vector(b); d = b - a; t = max(0, min(1, (p - a).dot(d) / d.length_squared)) if d.length > .01 else 0; c = a + d * t; e = math.hypot(p.x - c.x, p.y - c.y) - r
        if e < .25 and c.z - 1.3 < p.z < c.z + h and (best is None or e < best[0]): best = (e, c.z)
    return best[1] if best else None
for v in vm.vertices:
    z = base(v.co)
    if z is not None and v.co.z < z + .16: v.co.z = z
void.modifiers.clear(); void.data = vm
# 丘: 前面だけ垂直に切り立てる
NX, NY = 46, 40; hv, hf = [], []
hgt = lambda x, y: 9.4 * max(0, 1 - ((x - .4) / 15.5) ** 2 - ((y - 5) / 16.5) ** 2) ** .62 + .35 * math.sin(x * .9) * math.cos(y * .7)
for j in range(NY + 1):
    for i in range(NX + 1): x, y = -14.4 + 29.6 * i / NX, -4.4 + 23.5 * j / NY; hv.append((x, y + (.35 * math.sin(x * 1.3) if j == 0 else 0), max(.02, hgt(x, y))))
q = len(hv); hv += [(x, y, -.6) for x, y, _ in hv]; id_ = lambda i, j: j * (NX + 1) + i
for j in range(NY):
    for i in range(NX): f = (id_(i, j), id_(i + 1, j), id_(i + 1, j + 1), id_(i, j + 1)); hf += [f, tuple(q + k for k in f[::-1])]
rim = [id_(i, 0) for i in range(NX)] + [id_(NX, j) for j in range(NY)] + [id_(i, NY) for i in range(NX, 0, -1)] + [id_(0, j) for j in range(NY, 0, -1)]
hf += [(rim[i], q + rim[i], q + rim[(i + 1) % len(rim)], rim[(i + 1) % len(rim)]) for i in range(len(rim))]
hill = raw("hill", hv, hf)
for o in (hill, void):
    bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(o.data); bm.free()
m = hill.modifiers.new("d", "BOOLEAN"); m.operation = "DIFFERENCE"; m.object = void; m.solver = "EXACT"
bpy.context.view_layer.update(); hm = bpy.data.meshes.new_from_object(hill.evaluated_get(bpy.context.evaluated_depsgraph_get())); bm = bmesh.new(); bm.from_mesh(hm)                         # 腰壁の塗り分け線で面を切っておく
for h in (3.0,): bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=(0, 0, h), plane_no=(0, 0, 1))
bm.to_mesh(hm); bm.free(); hm.calc_loop_triangles(); tree = BVHTree.FromPolygons([v.co for v in vm.vertices], [tuple(p.vertices) for p in vm.polygons]); parts = {}
for t in hm.loop_triangles:
    c, n = Vector(t.center), t.normal; near = tree.find_nearest(c); z = base(c + n * .15) if near[3] is not None and near[3] < .12 else None
    if near[3] is not None and near[3] < .12 and c.y > -4.3: k = "floor" if n.z > .9 else "sky" if c.z > 3.0 and math.hypot(c.x, c.y) < 3.4 and c.z < 4.9 else "lime"
    else: k = "turf" if n.z > .45 else "raw"
    parts.setdefault(k, []).append(tuple(t.vertices))
shapes = []
for k, fl in parts.items(): ids = sorted({i for f in fl for i in f}); mp = {i: j for j, i in enumerate(ids)}; shapes.append(([hm.vertices[i].co.copy() for i in ids], [tuple(mp[i] for i in f) for f in fl], k))
for o in (hill, void): bpy.data.objects.remove(o)
w.piece("hill", *shapes, keep=True); w.put("hill")
# 口をふさぐ正面の板壁と戸、灯、水、作り物の木
w.piece("front", block(-1.3, 0, .1, -.55, .14, 2.9, "wood"), block(.55, 0, .1, 1.3, .14, 2.9, "wood"), block(-.55, 0, 2.2, .55, .14, 2.9, "wood"), block(-.6, -.04, .1, -.52, .2, 2.24, "door"), block(.52, -.04, .1, .6, .2, 2.24, "door"), block(.55, -.95, .14, .62, 0, 2.18, "door"))
w.piece("mouth", block(-2.6, 0, 0, -1.75, .26, 4, "lime"), block(-1.75, 0, 0, -1.05, .26, 1.05, "lime"), block(-1.75, 0, 1.75, -1.05, .26, 4, "lime"), block(-1.05, 0, 0, -.5, .26, 4, "lime"), block(.5, 0, 0, 2.6, .26, 4, "lime"), block(-.5, 0, 2.15, .5, .26, 2.45, "lime"), block(-.5, 0, 2.95, .5, .26, 4, "lime"),
        block(-.58, -.05, .1, -.48, .3, 2.2, "door"), block(.48, -.05, .1, .58, .3, 2.2, "door"), block(-.58, -.05, 2.12, .58, .3, 2.2, "door"), block(.46, -.95, .14, .53, 0, 2.12, "door"), *[bar((-1.68 + .14 * k, .1, 1.05), (-1.68 + .14 * k, .1, 1.75), .03, "door") for k in range(5)], *[bar((-.4 + .2 * k, .1, 2.45), (-.4 + .2 * k, .1, 2.95), .03, "door") for k in range(5)])
w.put("mouth", (0, -3.0, 0)); w.put("front", (7.3, -3.7, 0), scale=(.85, 1, .92))
cup = lambda r, z0, z1, m, x=0, y=0, k=10: solid([(x + r * math.cos(i * 6.2832 / k), y + r * math.sin(i * 6.2832 / k)) for i in range(k)], z0, z1, m)
w.piece("lamp", cup(.09, -.04, .02, "clay"), cup(.02, .02, .09, "lamp", .04))                 # 素焼きの油皿
for x, y, z in ((-2.45, -.9, 1.5), (2.5, -.7, 1.5), (-7.2, 4.5, 1.6), (8.7, .2, 1.05), (4.9, 9.3, 4.2), (2.0, 6.0, 4.6), (-5.4, 10.4, 2.4), (-3.2, 7.0, 2.6), (7.9, 6.9, 3.0), (-4.4, 1.9, 1.7)): w.put("lamp", (x, y, z))
w.piece("pool", solid([(1.15 * math.cos(i * .524), .9 * math.sin(i * .524)) for i in range(12)], 0, .3, "lime"), solid([(1.0 * math.cos(i * .524), .76 * math.sin(i * .524)) for i in range(12)], .2, .32, "water")); w.put("pool", (-5.4, 9.3, 1.28))
w.piece("tree", *[bar((0, 0, .0), (0, .1, 2.2), .24, "wood"), bar((0, .1, 1.5), (.7, .3, 2.7), .1, "wood"), bar((0, .1, 1.7), (-.6, -.1, 2.8), .1, "wood")], *[([(x + r * a, y + r * b, z + r * c * .7) for a, b, c in ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1))], [(0, 2, 4), (2, 1, 4), (1, 3, 4), (3, 0, 4), (2, 0, 5), (1, 2, 5), (3, 1, 5), (0, 3, 5)], "leaf") for x, y, z, r in ((0, .1, 2.8, .75), (.8, .35, 2.75, .55), (-.7, -.1, 2.9, .6), (.1, .6, 3.1, .5))]); w.put("tree", (1.5, 1.5, .1))
w.piece("bed", block(-1.0, -.7, 0, 1.0, .7, .4, "lime"), block(-.95, -.66, .4, .95, .66, .52, "cloth"), block(-.9, -.6, .52, -.45, .6, .64, "lime")); w.put("bed", (-7.5, 3.6, .5)); w.put("bed", (3.0, 9.2, 3.1), .1)
w.piece("hearth", block(-.9, -.35, 0, .9, .35, .85, "lime"), block(-.95, -.4, .85, .95, .4, .92, "clay"), cup(.17, .92, 1.2, "clay", -.5), cup(.12, .92, 1.08, "wood", .1), cup(.2, .92, 1.0, "clay", .55)); w.put("hearth", (8.0, 2.75, .12), -.5)
w.piece("jar", cup(.2, 0, .1, "clay"), cup(.28, .1, .5, "clay"), cup(.17, .5, .62, "clay"), cup(.21, .62, .68, "clay")); w.piece("table", cup(.55, .4, .46, "wood", k=14), *[bar((.35 * math.cos(q), .35 * math.sin(q), 0), (.3 * math.cos(q), .3 * math.sin(q), .4), .05, "wood") for q in (.5, 2.6, 4.7)], cup(.09, .46, .58, "clay", .15, .1), cup(.14, .46, .5, "clay", -.15)); w.piece("rug", cup(1.25, 0, .02, "cloth", k=20), cup(.95, .02, .03, "lime", k=20), cup(.7, .03, .04, "cloth", k=20))
for x, y, z in ((5.4, 2.6, .12), (5.9, 2.9, .12), (2.2, -1.7, .12), (-3.4, 10.2, 1.3), (-6.0, 1.3, .5)): w.put("jar", (x, y, z), x)
w.put("rug", (-.7, .3, .125)); w.put("table", (-.7, .3, .16)); w.put("rug", (2.6, 7.6, 3.11), scale=(.8, .8, 1))
w.piece("bench", block(-1, -.3, 0, 1, .3, .42, "lime"), block(-1.0, -.32, .42, 1, .32, .5, "door")); w.put("bench", (-1.9, -1.35, .12), .9); w.put("bench", (3.3, 9.3, 3.1), .1)
for n, a, *_ in V[:5]: w.room(n, a if n != "水の間" else (-3.9, 8.0, 1.3))
w.view("hero", (-13, -23, 6), (0.5, 2, 3.0), 30); w.view("section", (0, -30, 5.2), (0, 0, 5.2), cut=30.3, ortho=33, expo=1.5); w.view("inside", (-1.6, -2.0, 1.7), (1.2, 2.2, 1.95), 17, expo=2.0); w.view("inside2", (-2.7, 7.6, 2.8), (-6.2, 9.6, 2.3), 17, expo=1.9); w.view("plan", (0, 5, 60), (0, 5.001, 0), cut=58.3, ortho=33, expo=1.2)
w.finish((0, -6, 0), sun=(48, 160), ground=(.3, .33, .17))
