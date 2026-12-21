"""Rebuild the three nat_grass_tussock FBX variants (LOD0 and LOD1) with dense curved blades and natural seed heads.

Usage:
    python scripts/blender/build_grass_tussocks.py [--preview-dir <dir>]
"""

import argparse
from pathlib import Path
import subprocess
import sys


DEFAULT_BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")


def _blender_worker(out_dir: Path, preview_dir: str) -> None:
    import bpy
    import math
    import numpy as np
    from mathutils import Vector

    def ensure_material(name, srgb_tint):
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = (*[c ** 2.2 for c in srgb_tint], 1.0)
            bsdf.inputs["Roughness"].default_value = 0.74
        return mat

    def build_variant(variant_name, seed, n_blades, n_heads, radius_xy, h_range, w_range, arch_range, lod1=False, keep_blades=None, keep_heads=None):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        rng = np.random.default_rng(seed)

        mat_blade = ensure_material("Mat_Grass_LushBlade", (0.28, 0.37, 0.14))
        mat_ochre = ensure_material("Mat_Grass_SeededOchre", (0.64, 0.56, 0.27))

        def pick_lod1_specs(specs, keep_count):
            if not specs or keep_count >= len(specs):
                return list(specs)

            def extents(spec):
                rx, ry, rz, height, _base_w, arch_len, azim, _roll, is_head = spec
                ca, sa = math.cos(azim), math.sin(azim)
                xs, ys, zs = [], [], []
                for j in range(7):
                    t = j / 6
                    z = rz + height * (t if is_head else t * (1.44 - 0.46 * t))
                    bend = arch_len * (t ** 1.55)
                    xs.append(rx + ca * bend)
                    ys.append(ry + sa * bend)
                    zs.append(z)
                return min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)

            bounds = [extents(s) for s in specs]
            chosen = set()
            for axis_idx, use_max in ((0, False), (1, True), (2, False), (3, True), (4, False), (5, True)):
                fn = max if use_max else min
                best_i = fn(range(len(specs)), key=lambda idx: bounds[idx][axis_idx])
                chosen.add(best_i)
            step = max(1, len(specs) // max(1, keep_count))
            for idx in range(0, len(specs), step):
                if len(chosen) >= keep_count:
                    break
                chosen.add(idx)
            for idx in range(len(specs)):
                if len(chosen) >= keep_count:
                    break
                chosen.add(idx)
            out = []
            for idx in sorted(chosen):
                rx, ry, rz, h, bw, arch, azim, roll, is_head = specs[idx]
                out.append((rx, ry, rz, h, bw * 1.40, arch, azim, roll, is_head))
            return out

        def create_blade_mesh(mesh_name, blades_spec, mat):
            verts = []
            faces = []
            uvs = []
            for spec in blades_spec:
                rx, ry, rz, height, base_w, arch_len, azim, roll, is_head = spec
                ca, sa = math.cos(azim), math.sin(azim)
                fwd = Vector((ca, sa, 0.0))
                side = Vector((-sa, ca, 0.0))
                segs = 4 if lod1 else (6 if is_head else 6)
                for face_side in (1.0, -1.0):
                    start_idx = len(verts)
                    for j in range(segs + 1):
                        t = j / segs
                        z = rz + height * (t if is_head else t * (1.44 - 0.46 * t))
                        bend = arch_len * (t ** 1.55)
                        pos = Vector((rx, ry, z)) + fwd * bend
                        if is_head:
                            # Smooth swell in the panicle region rather than chunky separate diamonds.
                            panicle = math.exp(-((t - 0.87) / 0.11) ** 2)
                            w = base_w * (0.55 + 1.35 * panicle) * (1.0 - 0.88 * max(0.0, t - 0.92) / 0.08)
                        else:
                            w = base_w * math.sin(max(0.05, 1.0 - t * 0.94) * math.pi * 0.52)
                        twist = roll + 0.30 * t
                        local_side = (side * math.cos(twist) + Vector((0.0, 0.0, 0.30)) * math.sin(twist)).normalized()
                        p_l = pos - local_side * w
                        p_r = pos + local_side * w
                        verts.append((p_l.x, p_l.y, p_l.z))
                        verts.append((p_r.x, p_r.y, p_r.z))
                        uvs.append((0.1, t))
                        uvs.append((0.9, t))
                        if j > 0:
                            k = start_idx + (j - 1) * 2
                            if face_side > 0:
                                faces.append((k, k + 1, k + 3, k + 2))
                            else:
                                faces.append((k, k + 2, k + 3, k + 1))

                if is_head and not lod1:
                    # Slender overlapping spikelets hugging the upper stalk.
                    n_sp = 8
                    for sp in range(n_sp):
                        st = 0.74 + 0.23 * (sp / max(1, n_sp - 1))
                        sz = rz + height * st
                        sbend = arch_len * (st ** 1.55)
                        spos = Vector((rx, ry, sz)) + fwd * sbend
                        ssign = 1.0 if (sp % 2 == 0) else -1.0
                        s_dir = (fwd * 0.38 + Vector((0.0, 0.0, 0.90)) + side * (0.14 * ssign)).normalized()
                        s_perp = s_dir.cross(Vector((0.0, 1.0, 0.0)))
                        if s_perp.length < 0.1:
                            s_perp = s_dir.cross(Vector((1.0, 0.0, 0.0)))
                        s_perp.normalize()
                        slen = 0.036
                        swid = 0.0042
                        p0 = spos
                        p1 = spos + s_dir * (slen * 0.38) - s_perp * swid
                        p2 = spos + s_dir * slen
                        p3 = spos + s_dir * (slen * 0.38) + s_perp * swid
                        for face_side in (1.0, -1.0):
                            bi = len(verts)
                            verts.extend([(p0.x, p0.y, p0.z), (p1.x, p1.y, p1.z), (p2.x, p2.y, p2.z), (p3.x, p3.y, p3.z)])
                            uvs.extend([(0.5, 0.0), (0.2, 0.5), (0.5, 1.0), (0.8, 0.5)])
                            if face_side > 0:
                                faces.append((bi, bi + 1, bi + 2, bi + 3))
                            else:
                                faces.append((bi, bi + 3, bi + 2, bi + 1))

            mesh = bpy.data.meshes.new(mesh_name)
            mesh.from_pydata(verts, [], faces)
            for p in mesh.polygons:
                p.use_smooth = True
            mesh.update()
            uv_layer = mesh.uv_layers.new(name="UVMap")
            loop_uvs = []
            for poly in mesh.polygons:
                for vi in poly.vertices:
                    loop_uvs.extend(uvs[vi])
            uv_layer.data.foreach_set("uv", loop_uvs)
            mesh.materials.append(mat)
            obj = bpy.data.objects.new(mesh_name, mesh)
            bpy.context.scene.collection.objects.link(obj)
            return obj

        blade_specs = []
        head_specs = []
        for i in range(n_blades):
            ang = rng.uniform(0.0, 2.0 * math.pi)
            # Bias roots toward center for a thick continuous core.
            rad = (rng.random() ** 0.75) * radius_xy
            rx, ry = rad * math.cos(ang), rad * math.sin(ang)
            rz = -0.045
            h = rng.uniform(*h_range) * (1.0 - 0.16 * (rad / max(0.01, radius_xy)))
            bw = rng.uniform(*w_range)
            arch = rng.uniform(*arch_range)
            azim = math.atan2(math.sin(ang) * 0.60, math.cos(ang) * 0.60 + 0.62) + rng.normal(0.0, 0.24)
            roll = rng.uniform(-0.5, 0.5)
            blade_specs.append((rx, ry, rz, h, bw, arch, azim, roll, False))

        for i in range(n_heads):
            ang = rng.uniform(0.0, 2.0 * math.pi)
            rad = math.sqrt(rng.random()) * radius_xy * 0.58
            rx, ry = rad * math.cos(ang), rad * math.sin(ang)
            rz = -0.045
            h = rng.uniform(h_range[1] * 1.04, h_range[1] * 1.34)
            bw = rng.uniform(0.0038, 0.0058)
            arch = rng.uniform(arch_range[0] * 0.65, arch_range[1] * 0.85)
            azim = rng.normal(0.15, 0.42)
            roll = rng.uniform(-0.4, 0.4)
            head_specs.append((rx, ry, rz, h, bw, arch, azim, roll, True))

        if lod1:
            if keep_blades is not None:
                blade_specs = pick_lod1_specs(blade_specs, keep_blades)
            if keep_heads is not None:
                head_specs = pick_lod1_specs(head_specs, keep_heads)

        if "seeded" in variant_name:
            split = len(blade_specs) // 2
            create_blade_mesh(f"GrassBlades_{variant_name}", blade_specs[:split], mat_blade)
            create_blade_mesh(f"SeedHeads_{variant_name}", blade_specs[split:] + head_specs, mat_ochre)
        else:
            create_blade_mesh(f"GrassBlades_{variant_name}", blade_specs, mat_blade)
            if head_specs:
                create_blade_mesh(f"SeedHeads_{variant_name}", head_specs, mat_ochre)

        suffix = "lod1" if lod1 else "lod0"
        fbx_path = out_dir / f"nat_grass_tussock__{variant_name}_{suffix}.fbx"
        bpy.ops.export_scene.fbx(
            filepath=str(fbx_path),
            object_types={"MESH"},
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_UNITS",
            bake_space_transform=True,
            axis_forward="-Z",
            axis_up="Y",
            mesh_smooth_type="FACE",
            use_mesh_modifiers=True,
            add_leaf_bones=False,
            bake_anim=False,
            path_mode="STRIP",
            embed_textures=False,
        )

        if preview_dir and not lod1:
            pdir = Path(preview_dir)
            pdir.mkdir(parents=True, exist_ok=True)
            scene = bpy.context.scene
            scene.render.engine = "CYCLES"
            scene.cycles.device = "CPU"
            scene.cycles.samples = 16
            scene.cycles.use_denoising = True
            scene.render.resolution_x = 512
            scene.render.resolution_y = 512
            world = bpy.data.worlds.new("PreviewWorld")
            scene.world = world
            world.use_nodes = True
            world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.35, 0.40, 0.34, 1.0)
            sun = bpy.data.lights.new("Sun", type="SUN")
            sun.energy = 2.4
            so = bpy.data.objects.new("Sun", sun)
            scene.collection.objects.link(so)
            so.rotation_euler = (math.radians(48), 0, math.radians(-30))
            cam_d = bpy.data.cameras.new("Cam")
            cam = bpy.data.objects.new("Cam", cam_d)
            scene.collection.objects.link(cam)
            scene.camera = cam
            focus = Vector((0.08, 0.0, 0.25))
            cam.location = Vector((0.1, -1.35, 0.58))
            cam.rotation_euler = (focus - cam.location).to_track_quat("-Z", "Y").to_euler()
            scene.render.filepath = str(pdir / f"tussock_{variant_name}_preview.png")
            bpy.ops.render.render(write_still=True)

    configs = [
        ("lush_meadow_clump", 7101, 110, 8, 0.36, (0.34, 0.66), (0.0065, 0.0110), (0.20, 0.42)),
        ("seeded_tall_grass", 7202, 95, 16, 0.35, (0.44, 0.80), (0.0055, 0.0098), (0.22, 0.46)),
        ("trailside_short_tuft", 7303, 90, 0, 0.32, (0.20, 0.44), (0.0062, 0.0105), (0.14, 0.32)),
    ]
    for vname, seed, nb, nh, rad, hr, wr, ar in configs:
        build_variant(vname, seed, nb, nh, rad, hr, wr, ar, lod1=False)
        build_variant(
            vname, seed, nb, nh, rad, hr, wr, ar, lod1=True,
            keep_blades=max(24, nb // 3),
            keep_heads=max(1, nh // 3) if nh > 0 else 0,
        )


def main():
    if "--" in sys.argv:
        args = sys.argv[sys.argv.index("--") + 1:]
        _blender_worker(Path(args[0]), args[1] if len(args) > 1 else "")
        return

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out-dir", type=Path, default=Path("Assets/Art/Models/NAT/nat_grass_tussock"))
    parser.add_argument("--preview-dir", type=Path, default=None)
    parser.add_argument("--blender", type=Path, default=DEFAULT_BLENDER)
    args = parser.parse_args()

    cmd = [
        str(args.blender), "-b", "-Y", "--factory-startup", "-t", "8",
        "--python-exit-code", "2", "--python", str(Path(__file__).resolve()),
        "--", str(args.out_dir.resolve()), str(args.preview_dir.resolve()) if args.preview_dir else "",
    ]
    subprocess.run(cmd, check=True)


if __name__ == "__main__":
    main()
