"""Bake the 2x2 alpha-cutout woodland foliage atlas from Poly Haven CC0 3D scenes using Blender.

Usage:
    python scripts/bake-woodland-foliage.py <blender_exe> <sources_dir> <work_dir> <output_png>

Expected under <sources_dir>:
    tree_small_02/tree_small_02_1k.blend (+ textures/)
    fir_sapling_medium/fir_sapling_medium_1k.blend (+ textures/)

Quadrants (each 512x512, stem root near bottom-center):
    (0, 0) top-left:     Broadleaf sprig cluster A (tree_small_02_leaves_a/b/c_LOD0)
    (1, 0) top-right:    Broadleaf / shrub cluster B (tree_small_02_leaves_a/b/c/d_LOD0)
    (0, 1) bottom-left:  Conifer branch spray A (fir_sapling_medium_twigs_a_LOD0)
    (1, 1) bottom-right: Conifer branch spray B (fir_sapling_medium_twigs_c_LOD0)
"""

import argparse
import math
import subprocess
import sys
from pathlib import Path


TILE = 512


def run_blender_bake(sources: Path, work: Path) -> None:
    import bpy
    from mathutils import Vector

    work.mkdir(parents=True, exist_ok=True)

    def setup_cycles(scene, res: int = TILE):
        scene.render.engine = "CYCLES"
        scene.cycles.device = "CPU"
        scene.cycles.samples = 16
        scene.cycles.transparent_max_bounces = 32
        scene.render.film_transparent = True
        scene.render.resolution_x = res
        scene.render.resolution_y = res
        scene.render.resolution_percentage = 100
        scene.render.image_settings.file_format = "PNG"
        scene.render.image_settings.color_mode = "RGBA"
        scene.view_settings.view_transform = "Standard"
        scene.view_settings.look = "None"
        # Flat neutral white world so baked colors carry natural AO without directional cast
        if not scene.world:
            scene.world = bpy.data.worlds.new("BakeWorld")
        scene.world.use_nodes = True
        nt = scene.world.node_tree
        nt.nodes.clear()
        bg = nt.nodes.new("ShaderNodeBackground")
        bg.inputs["Color"].default_value = (1.0, 1.0, 1.0, 1.0)
        bg.inputs["Strength"].default_value = 1.35
        out = nt.nodes.new("ShaderNodeOutputWorld")
        nt.links.new(bg.outputs["Background"], out.inputs["Surface"])

    def world_bounds(objs):
        mins = Vector((1e9, 1e9, 1e9))
        maxs = Vector((-1e9, -1e9, -1e9))
        for obj in objs:
            for corner in obj.bound_box:
                w = obj.matrix_world @ Vector(corner)
                mins.x = min(mins.x, w.x)
                mins.y = min(mins.y, w.y)
                mins.z = min(mins.z, w.z)
                maxs.x = max(maxs.x, w.x)
                maxs.y = max(maxs.y, w.y)
                maxs.z = max(maxs.z, w.z)
        return mins, maxs

    def render_top_down(scene, objs, out_path: Path, pad: float = 1.06):
        bpy.context.view_layer.update()
        mins, maxs = world_bounds(objs)
        center = (mins + maxs) * 0.5
        span_x = maxs.x - mins.x
        span_y = maxs.y - mins.y
        cam_data = bpy.data.cameras.new("OrthoCam")
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = max(span_x, span_y) * pad
        cam = bpy.data.objects.new("OrthoCam", cam_data)
        scene.collection.objects.link(cam)
        cam.location = (center.x, center.y, maxs.z + 4.0)
        cam.rotation_euler = (0.0, 0.0, 0.0)
        scene.camera = cam
        scene.render.filepath = str(out_path)
        bpy.ops.render.render(write_still=True)

    # 1) Broadleaf clusters from tree_small_02
    bpy.ops.wm.open_mainfile(filepath=str(sources / "tree_small_02/tree_small_02_1k.blend"), load_ui=False)
    scene = bpy.context.scene
    setup_cycles(scene)
    for o in scene.objects:
        o.hide_render = True

    broad_recipes = [
        ("q00.png", [
            ("tree_small_02_leaves_a_LOD0", (0.00, 0.00, 0.02), (0, 0, 0), 1.05),
            ("tree_small_02_leaves_b_LOD0", (-0.04, 0.02, 0.00), (0, 0, 34), 0.96),
            ("tree_small_02_leaves_c_LOD0", (0.04, 0.02, 0.01), (0, 0, -34), 0.96),
            ("tree_small_02_leaves_b_LOD0", (-0.07, -0.02, -0.02), (0, 0, 62), 0.85),
            ("tree_small_02_leaves_c_LOD0", (0.07, -0.02, -0.02), (0, 0, -60), 0.85),
        ]),
        ("q10.png", [
            ("tree_small_02_leaves_b_LOD0", (0.00, 0.02, 0.02), (0, 0, -6), 1.05),
            ("tree_small_02_leaves_c_LOD0", (-0.05, 0.01, 0.00), (0, 0, 28), 0.98),
            ("tree_small_02_leaves_a_LOD0", (0.05, 0.01, 0.00), (0, 0, -30), 0.98),
            ("tree_small_02_leaves_d_LOD0", (-0.06, 0.14, 0.03), (0, 0, 48), 1.15),
            ("tree_small_02_leaves_d_LOD0", (0.06, 0.14, 0.03), (0, 0, -45), 1.15),
            ("tree_small_02_leaves_a_LOD0", (0.00, -0.03, -0.02), (0, 0, 56), 0.88),
        ]),
    ]
    for fname, items in broad_recipes:
        created = []
        for name, loc, rot_deg, sc in items:
            src_obj = bpy.data.objects[name]
            dup = bpy.data.objects.new("BakeSprig", src_obj.data.copy())
            scene.collection.objects.link(dup)
            dup.location = loc
            dup.rotation_euler = tuple(math.radians(a) for a in rot_deg)
            dup.scale = (sc, sc, sc)
            dup.hide_render = False
            created.append(dup)
        render_top_down(scene, created, work / fname, pad=1.08)
        for o in created:
            bpy.data.objects.remove(o, do_unlink=True)

    # 2) Conifer branch sprays are assembled directly from the crisp CC0 twig cutouts in assemble_atlas.


def build_conifer_quadrants(sources: Path):
    from PIL import Image, ImageEnhance

    diff = Image.open(sources / "fir_sapling_medium/textures/fir_sapling_medium_twigs_diff_1k.png").convert("RGB")
    alpha = Image.open(sources / "fir_sapling_medium/textures/fir_sapling_medium_twigs_alpha_1k.png").convert("L")
    fir = diff.convert("RGBA")
    fir.putalpha(alpha)

    def crop_trim(box_frac):
        w, h = fir.size
        sub = fir.crop((int(w * box_frac[0]), int(h * box_frac[1]), int(w * box_frac[2]), int(h * box_frac[3])))
        bbox = sub.getchannel("A").point(lambda v: 255 if v > 20 else 0).getbbox()
        return sub.crop(bbox) if bbox else sub

    def paste_sprig(canvas, sprig, anchor_xy, scale, angle_deg, brightness=1.0, flip_x=False):
        s = sprig.copy()
        if flip_x:
            s = s.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
        if brightness != 1.0:
            r, g, b, a = s.split()
            rgb = ImageEnhance.Brightness(Image.merge("RGB", (r, g, b))).enhance(brightness)
            s = rgb.convert("RGBA")
            s.putalpha(a)
        nw, nh = max(8, int(s.width * scale)), max(8, int(s.height * scale))
        s = s.resize((nw, nh), Image.Resampling.LANCZOS)
        pad = max(nw, nh)
        padded = Image.new("RGBA", (pad * 2, pad * 2), (0, 0, 0, 0))
        padded.alpha_composite(s, (pad - nw // 2, pad - nh + int(nh * 0.05)))
        rotated = padded.rotate(angle_deg, resample=Image.Resampling.BICUBIC, expand=False)
        canvas.alpha_composite(rotated, (int(canvas.width * anchor_xy[0]) - pad, int(canvas.height * anchor_xy[1]) - pad))

    fir_main = crop_trim((0.30, 0.39, 0.63, 0.78))
    fir_v = crop_trim((0.63, 0.44, 0.90, 0.76))
    fir_top_l = crop_trim((0.18, 0.04, 0.43, 0.32))
    fir_top_r = crop_trim((0.65, 0.04, 0.95, 0.38))

    q01 = Image.new("RGBA", (TILE, TILE), (0, 0, 0, 0))
    for src, anchor, sc, ang, br, fl in [
        (fir_top_l, (0.48, 0.94), 1.15, 36, 0.80, False),
        (fir_top_r, (0.52, 0.94), 1.05, -34, 0.82, True),
        (fir_v, (0.50, 0.96), 1.02, 14, 0.92, False),
        (fir_main, (0.50, 0.97), 1.08, -4, 1.04, False),
    ]:
        paste_sprig(q01, src, anchor, sc, ang, br, fl)

    q11 = Image.new("RGBA", (TILE, TILE), (0, 0, 0, 0))
    for src, anchor, sc, ang, br, fl in [
        (fir_top_r, (0.48, 0.95), 1.05, 38, 0.80, False),
        (fir_top_l, (0.52, 0.95), 1.15, -36, 0.82, True),
        (fir_main, (0.50, 0.96), 1.04, -16, 0.92, True),
        (fir_v, (0.50, 0.97), 1.08, 6, 1.04, False),
    ]:
        paste_sprig(q11, src, anchor, sc, ang, br, fl)

    return q01, q11


def dilate_rgb(rgba, passes: int = 16):
    from PIL import Image, ImageFilter

    r, g, b, a = rgba.split()
    rgb = Image.merge("RGB", (r, g, b))
    mask = a.point(lambda v: 255 if v >= 24 else 0)
    stat_px = [p for p, m in zip(rgb.getdata(), mask.getdata()) if m > 0]
    avg = tuple(sum(c[i] for c in stat_px) // len(stat_px) for i in range(3)) if stat_px else (64, 92, 48)
    filled = Image.new("RGB", rgba.size, avg)
    filled.paste(rgb, mask=mask)
    cur = filled
    for _ in range(passes):
        blurred = cur.filter(ImageFilter.GaussianBlur(radius=2))
        blurred.paste(rgb, mask=mask)
        cur = blurred
    out = cur.convert("RGBA")
    out.putalpha(a)
    return out


def assemble_atlas(sources: Path, work: Path, out_png: Path) -> None:
    from PIL import Image

    atlas = Image.new("RGBA", (TILE * 2, TILE * 2), (0, 0, 0, 0))
    for fname, pos in [
        ("q00.png", (0, 0)),
        ("q10.png", (TILE, 0)),
    ]:
        tile = Image.open(work / fname).convert("RGBA").resize((TILE, TILE), Image.Resampling.LANCZOS)
        atlas.paste(tile, pos)
    q01, q11 = build_conifer_quadrants(sources)
    atlas.paste(q01, (0, TILE))
    atlas.paste(q11, (TILE, TILE))
    atlas = dilate_rgb(atlas, passes=16)
    out_png.parent.mkdir(parents=True, exist_ok=True)
    atlas.save(out_png, format="PNG")
    print(f"Wrote {out_png} ({atlas.size[0]}x{atlas.size[1]}, {out_png.stat().st_size} bytes)")


def main() -> None:
    if "--blender-worker" in sys.argv:
        idx = sys.argv.index("--blender-worker")
        sources = Path(sys.argv[idx + 1])
        work = Path(sys.argv[idx + 2])
        run_blender_bake(sources, work)
        return

    parser = argparse.ArgumentParser(description="Bake 2x2 woodland foliage atlas via Blender Cycles.")
    parser.add_argument("blender", type=Path)
    parser.add_argument("sources", type=Path)
    parser.add_argument("work", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()

    cmd = [
        str(args.blender),
        "--background",
        "--python",
        str(Path(__file__).resolve()),
        "--",
        "--blender-worker",
        str(args.sources.resolve()),
        str(args.work.resolve()),
    ]
    subprocess.run(cmd, check=True)
    assemble_atlas(args.sources.resolve(), args.work.resolve(), args.output.resolve())


if __name__ == "__main__":
    main()
