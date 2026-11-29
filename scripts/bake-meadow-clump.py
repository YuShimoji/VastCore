"""Bake high-density flowing meadow grass curtains and seamless far canopy texture using Blender Cycles.

Usage:
    python scripts/bake-meadow-clump.py Assets/Resources/RegionMap3D/MeadowClumps.png [evidence-dir] [--far-canopy Assets/Resources/RegionMap3D/MeadowFarCanopy.png]
"""

import argparse
from pathlib import Path
import subprocess
import sys


DEFAULT_BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")


def _blender_worker(work_dir: Path, far_canopy_out: str) -> None:
    import bpy
    import math
    import numpy as np
    from mathutils import Vector

    def clear_scene():
        bpy.ops.wm.read_factory_settings(use_empty=True)

    def create_grass_material():
        mat = bpy.data.materials.new("MeadowGrassCycles")
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()

        vcol = nt.nodes.new("ShaderNodeVertexColor")
        vcol.layer_name = "Col"

        ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
        ao.samples = 8
        ao.inputs["Distance"].default_value = 0.16

        # Darken occluded roots without crushing sunlit tips.
        ao_ramp = nt.nodes.new("ShaderNodeMixRGB")
        ao_ramp.blend_type = "MIX"
        ao_ramp.inputs[1].default_value = (0.34, 0.34, 0.30, 1.0)
        ao_ramp.inputs[2].default_value = (1.0, 1.0, 1.0, 1.0)
        nt.links.new(ao.outputs["AO"], ao_ramp.inputs["Fac"])

        mul = nt.nodes.new("ShaderNodeMixRGB")
        mul.blend_type = "MULTIPLY"
        mul.inputs["Fac"].default_value = 1.0
        nt.links.new(vcol.outputs["Color"], mul.inputs[1])
        nt.links.new(ao_ramp.outputs["Color"], mul.inputs[2])

        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        bsdf.inputs["Roughness"].default_value = 0.68
        if "Specular IOR Level" in bsdf.inputs:
            bsdf.inputs["Specular IOR Level"].default_value = 0.18
        if "Subsurface Weight" in bsdf.inputs:
            bsdf.inputs["Subsurface Weight"].default_value = 0.12
        nt.links.new(mul.outputs["Color"], bsdf.inputs["Base Color"])

        translucent = nt.nodes.new("ShaderNodeBsdfTranslucent")
        nt.links.new(mul.outputs["Color"], translucent.inputs["Color"])

        mix_shader = nt.nodes.new("ShaderNodeMixShader")
        mix_shader.inputs["Fac"].default_value = 0.16
        nt.links.new(bsdf.outputs["BSDF"], mix_shader.inputs[1])
        nt.links.new(translucent.outputs["BSDF"], mix_shader.inputs[2])

        out = nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(mix_shader.outputs["Shader"], out.inputs["Surface"])
        return mat

    def srgb_to_linear(c):
        return tuple((x ** 2.2) for x in c)

    def build_grass_mesh(name, seed, n_low, n_tall, n_heads, dry_bias, width_span=1.68, depth_span=0.52,
                         wind_bias=1.0, tile_periodic=False, period=2.4):
        rng = np.random.default_rng(seed)
        verts = []
        faces = []
        vcols = []

        def add_blade(rx, ry, rz, height, base_w, arch_len, azim, roll, straw, is_head=False):
            ca, sa = math.cos(azim), math.sin(azim)
            fwd = Vector((ca, sa, 0.0))
            side = Vector((-sa, ca, 0.0))
            segs = 7 if not is_head else 6
            start_idx = len(verts)

            # Rich deep olive-green meadow palette with subtle dry blades.
            c_root_g = np.array([0.11, 0.16, 0.055])
            c_mid_g = np.array([0.26, 0.35, 0.125])
            c_tip_g = np.array([0.39, 0.45, 0.185])
            c_root_s = np.array([0.24, 0.23, 0.105])
            c_tip_s = np.array([0.62, 0.55, 0.28])

            hue_shift = rng.uniform(0.86, 1.12)
            green_shift = np.array([rng.uniform(0.92, 1.07), rng.uniform(0.95, 1.09), rng.uniform(0.88, 1.06)])

            for j in range(segs + 1):
                t = j / segs
                # Smooth wind bend + gravity droop near tip.
                z = rz + height * (t * (1.35 - 0.38 * t) if not is_head else t)
                bend = arch_len * (t ** 1.55)
                pos = Vector((rx, ry, z)) + fwd * bend
                if is_head:
                    w = base_w * (0.65 if t < 0.75 else 0.55) * (1.0 - 0.7 * max(0.0, t - 0.85) / 0.15)
                else:
                    w = base_w * math.sin(max(0.05, 1.0 - t * 0.94) * math.pi * 0.52)

                # Slight twist along blade length.
                twist = roll + 0.35 * t
                local_side = (side * math.cos(twist) + Vector((0.0, 0.0, 0.35)) * math.sin(twist)).normalized()

                if t < 0.5:
                    gcol = c_root_g * (1.0 - 2.0 * t) + c_mid_g * (2.0 * t)
                else:
                    gcol = c_mid_g * (2.0 - 2.0 * t) + c_tip_g * (2.0 * t - 1.0)
                scol = c_root_s * (1.0 - t) + c_tip_s * t
                col = (gcol * (1.0 - straw) + scol * straw) * hue_shift * green_shift
                # Height gradient so the bottom of the curtain naturally carries deeper shadow.
                v_ao = 0.60 + 0.42 * min(1.0, t * 1.25)
                lin = srgb_to_linear(np.clip(col * v_ao, 0.01, 0.98))

                for sign in (-1.0, 1.0):
                    p = pos + local_side * (w * sign)
                    verts.append((p.x, p.y, p.z))
                    shade = 0.94 if sign < 0 else 1.06
                    vcols.append((min(1.0, lin[0] * shade), min(1.0, lin[1] * shade), min(1.0, lin[2] * shade), 1.0))

                if j > 0:
                    k = start_idx + (j - 1) * 2
                    faces.append((k, k + 1, k + 3, k + 2))

            if is_head:
                # Add delicate slender spikelets along the upper 22% of the stalk.
                n_spikelets = rng.integers(8, 13)
                c_spike_base = np.array([0.48, 0.45, 0.20]) * hue_shift
                c_spike_tip = np.array([0.66, 0.58, 0.29]) * hue_shift
                for sp in range(n_spikelets):
                    st = 0.77 + 0.22 * (sp / max(1, n_spikelets - 1))
                    sz = rz + height * st
                    sbend = arch_len * (st ** 1.55)
                    spos = Vector((rx, ry, sz)) + fwd * sbend
                    side_sign = 1.0 if (sp % 2 == 0) else -1.0
                    s_dir = (fwd * 0.48 + Vector((0.0, 0.0, 0.82)) + side * (0.20 * side_sign)).normalized()
                    s_perp = s_dir.cross(Vector((0.0, 1.0, 0.0)))
                    if s_perp.length < 0.1:
                        s_perp = s_dir.cross(Vector((1.0, 0.0, 0.0)))
                    s_perp.normalize()
                    slen = rng.uniform(0.018, 0.032)
                    swid = rng.uniform(0.0026, 0.0040)
                    base_idx = len(verts)
                    p0 = spos
                    p1 = spos + s_dir * (slen * 0.45) - s_perp * swid
                    p2 = spos + s_dir * slen
                    p3 = spos + s_dir * (slen * 0.45) + s_perp * swid
                    l0 = srgb_to_linear(np.clip(c_spike_base, 0.02, 0.98))
                    l1 = srgb_to_linear(np.clip(c_spike_tip, 0.02, 0.98))
                    verts.extend([(p0.x, p0.y, p0.z), (p1.x, p1.y, p1.z), (p2.x, p2.y, p2.z), (p3.x, p3.y, p3.z)])
                    vcols.extend([(*l0, 1.0), (*l0, 1.0), (*l1, 1.0), (*l1, 1.0)])
                    faces.append((base_idx, base_idx + 1, base_idx + 2, base_idx + 3))

        def place_cluster(count, h_range, w_range, arch_range, straw_scale, is_head=False):
            for _ in range(count):
                if tile_periodic:
                    rx = rng.uniform(-period * 0.5, period * 0.5)
                    ry = rng.uniform(-period * 0.5, period * 0.5)
                    edge_fade = 1.0
                else:
                    # Taper gently near left/right borders so overlapping curtains don't show hard quad edges.
                    rx = rng.uniform(-width_span * 0.5, width_span * 0.5)
                    edge_t = abs(rx) / (width_span * 0.5)
                    if edge_t > 0.78 and rng.random() > (1.0 - (edge_t - 0.78) / 0.24):
                        continue
                    ry = rng.uniform(-depth_span * 0.5, depth_span * 0.5)
                    edge_fade = 1.0 - 0.25 * max(0.0, (edge_t - 0.72) / 0.28)
                rz = rng.uniform(-0.045, 0.005)
                h = rng.uniform(*h_range) * edge_fade
                bw = rng.uniform(*w_range)
                arch = rng.uniform(*arch_range) * wind_bias
                # Dominant wind flow (+X in curtain space) with natural spread.
                azim = rng.normal(0.0, 0.58 if not tile_periodic else 0.36)
                roll = rng.uniform(-0.7, 0.7)
                straw = min(0.55, straw_scale * (0.20 + 0.55 * rng.beta(1.3, 5.5) + dry_bias))
                if is_head:
                    straw = rng.uniform(0.48, 0.78)
                if tile_periodic:
                    for ox in (-period, 0.0, period):
                        for oy in (-period, 0.0, period):
                            add_blade(rx + ox, ry + oy, rz, h, bw, arch, azim, roll, straw, is_head=is_head)
                else:
                    add_blade(rx, ry, rz, h, bw, arch, azim, roll, straw, is_head=is_head)

        place_cluster(n_low, (0.28, 0.56), (0.0085, 0.015), (0.16, 0.38), 0.32, is_head=False)
        place_cluster(n_tall, (0.50, 0.88), (0.0065, 0.0115), (0.24, 0.52), 0.28, is_head=False)
        place_cluster(n_heads, (0.72, 1.04), (0.0032, 0.0048), (0.18, 0.36), 0.85, is_head=True)

        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(verts, [], faces)
        mesh.update()

        color_attr = mesh.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="CORNER")
        loop_colors = []
        for poly in mesh.polygons:
            for vi in poly.vertices:
                loop_colors.extend(vcols[vi])
        color_attr.data.foreach_set("color", loop_colors)

        obj = bpy.data.objects.new(name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        return obj

    def setup_cycles(res_x, res_y, transparent=True):
        scene = bpy.context.scene
        scene.render.engine = "CYCLES"
        scene.cycles.device = "CPU"
        scene.cycles.samples = 24
        scene.cycles.use_denoising = True
        scene.cycles.transparent_max_bounces = 32
        scene.cycles.max_bounces = 4
        scene.cycles.diffuse_bounces = 2
        scene.render.film_transparent = transparent
        scene.render.resolution_x = res_x
        scene.render.resolution_y = res_y
        scene.render.resolution_percentage = 100
        scene.render.image_settings.file_format = "PNG"
        scene.render.image_settings.color_mode = "RGBA" if transparent else "RGB"
        scene.view_settings.view_transform = "Standard"
        scene.view_settings.look = "None"
        scene.view_settings.exposure = 0.0
        scene.view_settings.gamma = 1.0

        world = bpy.data.worlds.new("MeadowWorld")
        scene.world = world
        world.use_nodes = True
        wnt = world.node_tree
        bg = wnt.nodes.get("Background")
        bg.inputs["Color"].default_value = (0.72, 0.78, 0.84, 1.0)
        bg.inputs["Strength"].default_value = 0.95

        # Soft directional sun light (elevation ~38 deg) so baked shading matches Unity lighting naturally.
        sun_data = bpy.data.lights.new("MeadowSun", type="SUN")
        sun_data.energy = 2.6
        sun_data.angle = math.radians(14.0)
        sun_data.color = (1.0, 0.97, 0.91)
        sun_obj = bpy.data.objects.new("MeadowSun", sun_data)
        scene.collection.objects.link(sun_obj)
        sun_obj.rotation_euler = (math.radians(50.0), math.radians(12.0), math.radians(-28.0))

    def render_curtain_tile(tile_idx, seed, n_low, n_tall, n_heads, dry_bias, elevation_deg, out_path):
        clear_scene()
        setup_cycles(1280, 896, transparent=True)
        mat = create_grass_material()
        obj = build_grass_mesh(
            f"GrassTile{tile_idx}", seed, n_low, n_tall, n_heads, dry_bias,
            width_span=1.74, depth_span=0.58 if elevation_deg < 20 else 0.90, wind_bias=1.0
        )
        obj.data.materials.append(mat)

        cam_data = bpy.data.cameras.new("Cam")
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = 1.66
        cam = bpy.data.objects.new("Cam", cam_data)
        bpy.context.scene.collection.objects.link(cam)
        bpy.context.scene.camera = cam

        el = math.radians(elevation_deg)
        focus = Vector((0.0, 0.0, 0.47 if elevation_deg < 20 else 0.40))
        cam.location = focus + Vector((0.0, -4.0 * math.cos(el), 4.0 * math.sin(el)))
        cam.rotation_euler = (focus - cam.location).to_track_quat("-Z", "Y").to_euler()

        bpy.context.scene.render.filepath = str(out_path)
        bpy.ops.render.render(write_still=True)

    def render_far_canopy(out_path):
        clear_scene()
        setup_cycles(1024, 1024, transparent=False)
        mat = create_grass_material()
        # Dark olive turf soil base plane so no white/black gaps ever show from top-down.
        bpy.ops.mesh.primitive_plane_add(size=8.0, location=(0.0, 0.0, -0.02))
        plane = bpy.context.active_object
        pmat = bpy.data.materials.new("TurfBase")
        pmat.use_nodes = True
        bsdf = pmat.node_tree.nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value = (*srgb_to_linear((0.20, 0.25, 0.10)), 1.0)
        bsdf.inputs["Roughness"].default_value = 0.92
        plane.data.materials.append(pmat)

        obj = build_grass_mesh(
            "FarCanopy", seed=4401, n_low=1200, n_tall=1400, n_heads=85, dry_bias=0.05,
            wind_bias=1.35, tile_periodic=True, period=2.4
        )
        obj.data.materials.append(mat)

        cam_data = bpy.data.cameras.new("FarCam")
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = 2.4
        cam = bpy.data.objects.new("FarCam", cam_data)
        bpy.context.scene.collection.objects.link(cam)
        bpy.context.scene.camera = cam
        cam.location = Vector((0.0, 0.0, 4.0))
        cam.rotation_euler = (0.0, 0.0, 0.0)

        bpy.context.scene.render.filepath = str(out_path)
        bpy.ops.render.render(write_still=True)

    work_dir.mkdir(parents=True, exist_ok=True)
    # Tile 0 (top-left): Dense tall flowing olive meadow with delicate sparse seed heads
    render_curtain_tile(0, 1011, 880, 820, 26, 0.04, 9.0, work_dir / "tile_0.png")
    # Tile 1 (top-right): Seed-head accent meadow (moderate golden panicles)
    render_curtain_tile(1, 2023, 800, 760, 58, 0.09, 9.0, work_dir / "tile_1.png")
    # Tile 2 (bottom-left): Extra-thick lush lower/mid olive curtain
    render_curtain_tile(2, 3037, 1140, 620, 12, 0.05, 11.0, work_dir / "tile_2.png")
    # Tile 3 (bottom-right): Elevated-angle continuous olive grass wave for mid/overlook
    render_curtain_tile(3, 4049, 1040, 860, 22, 0.05, 27.0, work_dir / "tile_3.png")

    if far_canopy_out:
        render_far_canopy(Path(far_canopy_out))


def dilate_rgb_into_transparent(rgba, radius=24):
    """Nearest-neighbor RGB color bleed into transparent pixels to prevent mipmap halos."""
    import numpy as np
    from scipy.ndimage import distance_transform_edt

    alpha = rgba[:, :, 3]
    mask = alpha > 24
    if not mask.any() or mask.all():
        return rgba
    out = rgba.copy()
    _, indices = distance_transform_edt(~mask, return_indices=True)
    # Apply within bounded radius for speed and clean boundaries.
    filled = rgba[indices[0], indices[1], :3]
    out[~mask, :3] = filled[~mask]
    return out


def dilate_rgb_numpy(rgba, iterations=20):
    """Pure-NumPy fast 8-connected RGB dilation into alpha==0 region (no scipy dependency)."""
    import numpy as np

    out = rgba.copy()
    valid = out[:, :, 3] > 24
    rgb = out[:, :, :3].copy()
    for _ in range(iterations):
        if valid.all():
            break
        padded_rgb = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode="edge")
        padded_val = np.pad(valid, ((1, 1), (1, 1)), mode="constant", constant_values=False)
        acc = np.zeros_like(rgb, dtype=np.int32)
        cnt = np.zeros(valid.shape, dtype=np.int32)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                if dx == 0 and dy == 0:
                    continue
                sl_y = slice(1 + dy, 1 + dy + valid.shape[0])
                sl_x = slice(1 + dx, 1 + dx + valid.shape[1])
                v = padded_val[sl_y, sl_x]
                acc += padded_rgb[sl_y, sl_x] * v[:, :, None]
                cnt += v
        fill = (~valid) & (cnt > 0)
        if not fill.any():
            break
        rgb[fill] = (acc[fill] // cnt[fill, None]).astype(np.uint8)
        valid[fill] = True
    out[:, :, :3] = rgb
    return out


def assemble_atlas(work_dir: Path, output: Path, evidence: Path | None, far_canopy_path: Path | None):
    import json
    import numpy as np
    from PIL import Image

    tile_px = 1024
    sheet = Image.new("RGBA", (tile_px * 2, tile_px * 2), (0, 0, 0, 0))
    stats = []
    positions = [(0, 0), (1, 0), (0, 1), (1, 1)]
    for idx, (col, row) in enumerate(positions):
        src = Image.open(work_dir / f"tile_{idx}.png").convert("RGBA")
        resized = src.resize((tile_px, tile_px), Image.Resampling.LANCZOS)
        arr = np.asarray(resized)
        bleed = dilate_rgb_numpy(arr, iterations=24)
        tile_img = Image.fromarray(bleed, mode="RGBA")
        sheet.paste(tile_img, (col * tile_px, row * tile_px))

        positive = bleed[:, :, 3] > 88
        stats.append({
            "tile": idx,
            "col": col,
            "rowFromTop": row,
            "alphaCoverageAt0p35": float(positive.mean()),
            "lowerHalfCoverage": float(positive[tile_px // 2 :, :].mean()),
            "rgbMedian": np.median(bleed[:, :, :3][positive], axis=0).tolist() if positive.any() else [0, 0, 0],
        })

    output.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(output, optimize=True)

    if far_canopy_path is not None and (work_dir / "far_canopy_raw.png").exists():
        far_src = Image.open(work_dir / "far_canopy_raw.png").convert("RGB")
        far_canopy_path.parent.mkdir(parents=True, exist_ok=True)
        far_src.save(far_canopy_path, optimize=True)

    if evidence is not None:
        evidence.mkdir(parents=True, exist_ok=True)
        preview = Image.new("RGB", sheet.size, "#1e2a14")
        preview.paste(sheet, (0, 0), sheet)
        preview.resize((1024, 1024), Image.Resampling.LANCZOS).save(evidence / "atlas-proof.jpg", quality=94)
        (evidence / "atlas-receipt.json").write_text(json.dumps(stats, indent=2), encoding="utf-8")


def main():
    if "--" in sys.argv:
        args = sys.argv[sys.argv.index("--") + 1:]
        work_dir = Path(args[0])
        far_raw = args[1] if len(args) > 1 else ""
        _blender_worker(work_dir, far_raw)
        return

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="Output 2048x2048 MeadowClumps.png path")
    parser.add_argument("evidence", nargs="?", type=Path, default=None, help="Optional evidence directory")
    parser.add_argument("--blender", type=Path, default=DEFAULT_BLENDER)
    parser.add_argument("--far-canopy", type=Path, default=None, help="Optional 1024x1024 MeadowFarCanopy.png path")
    parser.add_argument("--work-dir", type=Path, default=None)
    args = parser.parse_args()

    work_dir = args.work_dir or (args.evidence / "bake-work" if args.evidence else args.output.parent / "_bake_work")
    work_dir.mkdir(parents=True, exist_ok=True)
    far_raw = str((work_dir / "far_canopy_raw.png").resolve()) if args.far_canopy else ""

    cmd = [
        str(args.blender), "-b", "-Y", "--factory-startup", "-t", "8",
        "--python-exit-code", "2", "--python", str(Path(__file__).resolve()),
        "--", str(work_dir.resolve()), far_raw,
    ]
    subprocess.run(cmd, check=True)
    assemble_atlas(work_dir, args.output, args.evidence, args.far_canopy)


if __name__ == "__main__":
    main()
