"""建物制作の共通部（Blender 側）。形の様式は持たない: 壁・屋根・窓・階段の関数はここへ足さない。
持つのは、部品と置き方の記録、歩行検査、費用と形の測定、描画、出力だけ。各作品は works/<ID>.py が自分の作り方で形を作る。
単位は m、床の上面が z、作品の外は z=0。"""
import json, math, sys, time
from collections import Counter, deque
from pathlib import Path

import bmesh, bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

ROOT = Path(__file__).resolve().parents[2]
OUT = Path("D:/AI-Runs/VastCore/building-lab")
ART = ROOT / "Assets/Art"
TEX = {  # 既にリポジトリにある CC0 の質感だけを使う
    "brick": "Houses/Textures/Bricks105_1K-JPG_Color.jpg", "brick2": "ModernCity/Textures/Portable/Bricks102_Color.jpg",
    "plaster": "Houses/Textures/Plaster001_1K-JPG_Color.jpg", "steel": "Houses/Textures/CorrugatedSteel005_Paint_Color.jpg",
    "tile": "Houses/Textures/RoofingTiles013A_Terracotta_Color.jpg", "slate": "Houses/Textures/RoofingTiles013A_1K-JPG_Color.jpg",
    "plank": "Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg", "wood": "Textures/SET/painted_wooden_table/painted_wooden_table_diff_1k.jpg",
    "concrete": "ModernCity/Textures/Storefront/Concrete034_1K-JPG_Color.jpg", "limestone": "ModernCity/Textures/Storefront/Limestone_Mottled_Color.jpg",
    "paving": "ModernCity/Textures/Portable/PavingStones073_Color.jpg", "rock": "Textures/RUB/sandstone_rubble_weathered/worn_rock_natural_01_diff_2k.jpg",
}


def solid(pts, z0, z1, m):
    """平面の多角形を立ち上げた閉じた立体（素の幾何。建物の部位ではない）"""
    n = len(pts); return [(x, y, z0) for x, y in pts] + [(x, y, z1) for x, y in pts], [tuple(range(n)), tuple(range(n, 2 * n))] + [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)], m


def block(x0, y0, z0, x1, y1, z1, m): return solid([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], z0, z1, m)


def bar(a, b, t, m, w=None):
    """二点を結ぶ角材。t は上下の厚み、w は横幅"""
    a, b = Vector(a), Vector(b); d = (b - a).normalized(); s = d.cross(Vector((0, 0, 1))); s = s.normalized() if s.length > .1 else Vector((1, 0, 0)); u = s.cross(d); w = w or t
    c = [s * x * w / 2 + u * y * t / 2 for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    return [a + k for k in c] + [b + k for k in c], [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], m


class Work:
    def __init__(self, wid, title, method):
        """method: 作り方の札。operator（形を出す操作）・unit（繰り返す単位）・interior（内部の出し方）・plan（動線の形）・structure（支え方）"""
        bpy.ops.wm.read_factory_settings(use_empty=True)
        self.id, self.title, self.method = wid, title, method
        self.t0, self.mats, self.meshes, self.rooms, self.views = time.time(), {}, {}, [], []
        self.dir = OUT / wid; self.dir.mkdir(parents=True, exist_ok=True)

    # ---- 質感
    def mat(self, name, tex=None, tint=(1, 1, 1), size=1.0, rough=0.85, metal=0.0, glass=False, glow=0.0):
        m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; m["size"] = size
        b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"); out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
        b.inputs["Roughness"].default_value = rough; b.inputs["Metallic"].default_value = metal; b.inputs["Base Color"].default_value = (*tint, 1)
        m.diffuse_color = (*tint, 1)
        if glow: b.inputs["Emission Color"].default_value = (*tint, 1); b.inputs["Emission Strength"].default_value = glow
        if glass: b.inputs["Alpha"].default_value = 0.25; b.inputs["Roughness"].default_value = 0.05
        if tex:
            t = nt.nodes.new("ShaderNodeTexImage"); t.image = bpy.data.images.load(str(ART / TEX[tex]), check_existing=True)
            mx = nt.nodes.new("ShaderNodeMix"); mx.data_type = "RGBA"; mx.blend_type = "MULTIPLY"; mx.inputs["Factor"].default_value = 1
            ca, cb = [i for i in mx.inputs if i.type == "RGBA"][:2]; co = next(o for o in mx.outputs if o.type == "RGBA")
            nt.links.new(t.outputs["Color"], ca); cb.default_value = (*tint, 1); nt.links.new(co, b.inputs["Base Color"])
        # 描画時だけ: 切り口（閉じた立体の裏面）を墨で塗る
        g, e, s = (nt.nodes.new(k) for k in ("ShaderNodeNewGeometry", "ShaderNodeEmission", "ShaderNodeMixShader"))
        e.inputs["Color"].default_value = (0.035, 0.03, 0.03, 1)
        nt.links.new(g.outputs["Backfacing"], s.inputs[0]); nt.links.new(b.outputs[0], s.inputs[1]); nt.links.new(e.outputs[0], s.inputs[2]); nt.links.new(s.outputs[0], out.inputs["Surface"])
        self.mats[name] = m; return name

    # ---- 部品（同じ形は一度だけ作り、置くだけにする）
    def piece(self, name, *shapes, smooth=False, keep=False):
        """shapes: (頂点, 面, 質感名) の並び。UV は面の向きから実寸で張る。"""
        me = bpy.data.meshes.new(f"{self.id}_{name}"); bm = bmesh.new(); uv = bm.loops.layers.uv.new("UVMap"); slots = []
        for vs, fs, m in shapes:
            if m not in slots: slots.append(m); me.materials.append(self.mats[m])
            bv = [bm.verts.new(v) for v in vs]; k = slots.index(m); size = self.mats[m]["size"]; new = []
            for f in fs:
                try: new.append(bm.faces.new([bv[i] for i in f]))
                except ValueError: continue
            if not keep: bmesh.ops.recalc_face_normals(bm, faces=new)      # 開いた面の集まりは向きを変えない（keep）
            for f in new:
                f.material_index = k; f.smooth = smooth; n = f.normal if not keep else (f.normal_update() or f.normal); a = max(range(3), key=lambda i: abs(n[i]))
                for l in f.loops:
                    c = l.vert.co; p = (c.y, c.z) if a == 0 else (c.x, c.z) if a == 1 else (c.x, c.y)
                    l[uv].uv = (p[0] / size, p[1] / size)
        bm.to_mesh(me); bm.free(); self.meshes[name] = me; return name

    def put(self, name, at=(0, 0, 0), rot=0.0, tilt=(0, 0), scale=(1, 1, 1)):
        o = bpy.data.objects.new(name, self.meshes[name]); bpy.context.scene.collection.objects.link(o)
        o.matrix_world = Matrix.Translation(at) @ Matrix.Rotation(rot, 4, "Z") @ Matrix.Rotation(tilt[0], 4, "X") @ Matrix.Rotation(tilt[1], 4, "Y") @ Matrix.Diagonal((*scale, 1))
        return o

    def room(self, name, at): self.rooms.append((name, Vector(at)))
    def view(self, name, eye, to, lens=28, expo=0.0, cut=None, ortho=None, size=(900, 600)): self.views.append((name, eye, to, lens, expo, cut, ortho, size))

    # ---- 検査
    def _bvh(self):
        vs, ps, own = [], [], []
        for o in bpy.context.scene.objects:
            if o.type != "MESH": continue
            k = len(vs); mw = o.matrix_world; vs += [mw @ v.co for v in o.data.vertices]
            for p in o.data.polygons: ps.append([k + i for i in p.vertices]); own.append(o)
        k = len(vs); vs += [Vector(v) for v in ((-200, -200, 0), (200, -200, 0), (200, 200, 0), (-200, 200, 0))]; ps.append([k, k + 1, k + 2, k + 3])   # 作品の外の地面
        return BVHTree.FromPolygons(vs, ps), own

    def walk(self, start, step=0.25, r=0.22, head=1.85, climb=0.32):
        """入口から、人の幅・頭上・段差で床を塗り広げ、着けた部屋を返す。"""
        b, _ = self._bvh(); up, dn = Vector((0, 0, 1)), Vector((0, 0, -1)); lo = 9.0; mx = 0.0
        def floor(x, y, z):
            for o in ((0, 0), (0.03, 0.04), (-0.04, -0.03)):    # 板の継ぎ目の細い隙間には落ちない
                h = b.ray_cast(Vector((x + o[0], y + o[1], z + climb + 0.08)), dn, 2 * climb + 0.1)
                if h[0] is not None and abs(h[0].z - z) <= climb: break
            if h[0] is None or abs(h[1].z) < 0.6 or abs(h[0].z - z) > climb: return None
            t = b.ray_cast(h[0] + up * 0.03, up, 3.0); c = t[3] if t[0] else 3.0
            if c < head: return None
            for d in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                if b.ray_cast(h[0] + up * 1.0, Vector((*d, 0)), r)[0]: return None
            return h[0].z, c
        s = Vector(start); f = floor(s.x, s.y, s.z)
        pts = [o.matrix_world @ Vector(c) for o in bpy.context.scene.objects if o.type == "MESH" for c in o.bound_box]
        x0, x1, y0, y1 = min(p.x for p in pts) - 2, max(p.x for p in pts) + 2, min(p.y for p in pts) - 2, max(p.y for p in pts) + 2
        if not f: return dict(reached=[], missed=[n for n, _ in self.rooms], area=0, note="入口に立てない")
        seen = {(0, 0, round(f[0] * 3))}; todo = deque([(0, 0, f[0])]); cells = [(s.x, s.y, f[0])]; inside = 0
        while todo and len(cells) < 60000:
            i, j, z = todo.popleft()
            for di, dj in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                x, y = s.x + (i + di) * step, s.y + (j + dj) * step; f = floor(x, y, z) if x0 < x < x1 and y0 < y < y1 else None
                if not f or (i + di, j + dj, round(f[0] * 3)) in seen: continue
                a, d = Vector((x - di * step, y - dj * step, z)), Vector((di, dj, 0))
                lift = up * max(0, f[0] - z)            # 足元は一歩ぶん、胴と頭は体の幅まで見る
                if any(b.ray_cast(a + lift + up * h, d, step + e)[0] for h, e in ((0.5, 0), (1.0, r), (1.6, r))): continue
                seen.add((i + di, j + dj, round(f[0] * 3))); todo.append((i + di, j + dj, f[0])); cells.append((x, y, f[0])); inside += f[1] < 3.0 or f[0] > 0.3; lo = min(lo, f[1]); mx = max(mx, abs(f[0] - z))
        hit = lambda p: any((c[0] - p.x) ** 2 + (c[1] - p.y) ** 2 < 0.4 and abs(c[2] - p.z) < 0.45 for c in cells)
        ok = [n for n, p in self.rooms if hit(p)]
        if "cells" in sys.argv:                            # 着けない理由を探す時: 高さごとの到達範囲
            for lv in sorted({round(c[2], 1) for c in cells}): g = [c for c in cells if round(c[2], 1) == lv]; print("REPORT", lv, len(g), "x %.1f..%.1f y %.1f..%.1f" % (min(c[0] for c in g), max(c[0] for c in g), min(c[1] for c in g), max(c[1] for c in g)))
        if len(cells) >= 60000: raise SystemExit("REPORT 歩行検査が上限に達した。作品の外の広い面を減らす")
        return dict(reached=ok, missed=[n for n, _ in self.rooms if n not in ok], area=round(inside * step * step, 1), headroom=round(lo, 2), step=round(mx, 2), levels=len({round(c[2], 0) for c in cells}))

    def measure(self):
        obs = [o for o in bpy.context.scene.objects if o.type == "MESH"]; tri = lambda m: sum(len(p.vertices) - 2 for p in m.polygons)
        use = Counter(o.data.name for o in obs); uniq = {o.data.name: o.data for o in obs}
        pts = [o.matrix_world @ Vector(c) for o in obs for c in o.bound_box]; lo = [min(p[i] for p in pts) for i in range(3)]; hi = [max(p[i] for p in pts) for i in range(3)]
        dirs, slant, area = Counter(), 0.0, 0.0
        for o in obs:
            r = o.matrix_world.to_3x3()
            for p in o.data.polygons:
                n = (r @ p.normal).normalized(); area += p.area; k = max(abs(c) for c in n); slant += p.area * (k < 0.9986)
                dirs[(round(n.x * 2), round(n.y * 2), round(n.z * 2))] += p.area
        ent = -sum(a / area * math.log(a / area) for a in dirs.values() if a)
        # 宙に浮いた部品: 触れ合う箱をつないで、地面に届かない塊を数える
        box = [([min((o.matrix_world @ Vector(c))[i] for c in o.bound_box) - 0.015 for i in range(3)], [max((o.matrix_world @ Vector(c))[i] for c in o.bound_box) + 0.015 for i in range(3)]) for o in obs]
        got = [i for i, b in enumerate(box) if b[0][2] <= 0.03]; left = set(range(len(obs))) - set(got)
        while got:
            i = got.pop(); near = [j for j in left if all(box[i][0][k] <= box[j][1][k] and box[j][0][k] <= box[i][1][k] for k in range(3))]
            left -= set(near); got += near
        return dict(tris=sum(tri(uniq[n]) * c for n, c in use.items()), tris_unique=sum(map(tri, uniq.values())), pieces=len(uniq), placed=len(obs), materials=len(self.mats),
                    size=[round(h - l, 1) for l, h in zip(lo, hi)], slant=round(slant / area, 3), direction_entropy=round(ent, 2), floating=sorted({obs[i].name.split(".")[0] for i in left}))

    # ---- 描画と出力
    def finish(self, entrance, sun=(50, 35), sky=0.9, samples=40, ground=(0.30, 0.29, 0.25)):
        for a in sys.argv:                                 # 検査の検査: swap=戸口の部品:壁の部品 で塞ぎ、着けなくなることを見る
            if a.startswith("swap="):
                x, y = a[5:].split(":"); [setattr(o, "data", self.meshes[y]) for o in bpy.context.scene.objects if o.type == "MESH" and o.data == self.meshes[x]]
                r = self.walk(entrance); print("REPORT 塞いだ時", len(r["reached"]), "/", len(self.rooms)); return
        rep = dict(id=self.id, title=self.title, method=self.method, walk=self.walk(entrance), **self.measure()); sc = bpy.context.scene
        rep["tint"] = [[round(c, 2) for c in m.diffuse_color[:3]] for m in self.mats.values()]
        bpy.ops.export_scene.gltf(filepath=str(self.dir / f"{self.id}.glb"), export_format="GLB", export_image_format="JPEG", export_jpeg_quality=80)
        for o in [o for o in sc.objects if o.type == "MESH"]: o.select_set(True)
        bpy.ops.export_scene.fbx(filepath=str(self.dir / f"{self.id}.fbx"), use_selection=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", path_mode="STRIP")
        rep["build_seconds"] = round(time.time() - self.t0, 1)
        gm = bpy.data.materials.new("ground"); gm.use_nodes = True; next(n for n in gm.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (*ground, 1)
        me = bpy.data.meshes.new("ground"); me.from_pydata([(-300, -300, -0.02), (300, -300, -0.02), (300, 300, -0.02), (-300, 300, -0.02)], [], [(0, 1, 2, 3)]); me.materials.append(gm); sc.collection.objects.link(bpy.data.objects.new("ground", me))
        w = bpy.data.worlds.new("w"); sc.world = w; w.use_nodes = True; bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND"); bg.inputs[0].default_value = (0.55, 0.68, 0.9, 1); bg.inputs[1].default_value = sky
        l = bpy.data.lights.new("sun", "SUN"); l.energy = 4.2; l.angle = 0.01; l.color = (1, 0.94, 0.85); so = bpy.data.objects.new("sun", l); sc.collection.objects.link(so); so.rotation_euler = (math.radians(90 - sun[0]), 0, math.radians(sun[1]))
        sc.render.engine = "CYCLES"; sc.cycles.samples = samples; sc.cycles.use_denoising = True; sc.cycles.max_bounces = 6; sc.view_settings.view_transform = "AgX"
        try:
            pr = bpy.context.preferences.addons["cycles"].preferences; pr.compute_device_type = "OPTIX"; pr.get_devices()
            for d in pr.devices: d.use = d.type == "OPTIX"
            sc.cycles.device = "GPU"
        except Exception as e: print("GPUを使わず描く", e)
        cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
        only = [a[5:] for a in sys.argv if a.startswith("view=")]
        for name, eye, to, lens, expo, cut, ortho, size in self.views:
            if only and name not in only: continue
            c = cam.data; c.type = "ORTHO" if ortho else "PERSP"; c.lens = lens; c.clip_end = 900; c.clip_start = cut or 0.05
            if ortho: c.ortho_scale = ortho
            cam.location = eye; d = Vector(to) - Vector(eye); cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
            sc.view_settings.exposure = expo; sc.render.resolution_x, sc.render.resolution_y = size
            sc.render.image_settings.file_format = "JPEG"; sc.render.image_settings.quality = 88; sc.render.filepath = str(self.dir / f"{name}.jpg"); bpy.ops.render.render(write_still=True)
        rep["views"] = [v[0] for v in self.views]; rep["total_seconds"] = round(time.time() - self.t0, 1)
        (self.dir / "report.json").write_text(json.dumps(rep, ensure_ascii=False, indent=1), encoding="utf-8")
        print("REPORT", json.dumps({k: rep[k] for k in ("walk", "tris", "tris_unique", "pieces", "placed", "size", "slant", "direction_entropy", "floating", "build_seconds", "total_seconds")}, ensure_ascii=False))
