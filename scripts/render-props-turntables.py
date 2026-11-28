"""Render 12-angle (360-deg) interactive turntable sprite sheets for all real FBX props using Blender.

Each prop gets a 4x3 sprite sheet JPEG (1024x768, each frame 256x256, 30 deg per step)
saved to <out_dir>/<prop_id>.jpg, usable offline over file:// with zero CORS issues.

Usage:
    python scripts/render-props-turntables.py <blender_exe> [--out D:/AI-Runs/VastCore/props-turntables] [--only id1,id2]
"""

import argparse
import json
import math
import subprocess
import sys
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parent.parent
FRAME_SIZE = 256
ANGLES = 12
COLS = 4
ROWS = 3


def discover_representative_fbx(repo: Path) -> dict[str, str]:
    reps: dict[str, str] = {}
    models_root = repo / "Assets/Art/Models"
    if models_root.exists():
        by_prop: dict[str, list[Path]] = {}
        for p in sorted(models_root.rglob("*.fbx")):
            parts = p.relative_to(models_root).parts
            if len(parts) >= 3:
                by_prop.setdefault(parts[1], []).append(p)
        for pid, files in sorted(by_prop.items()):
            lod0 = [f for f in files if "lod1" not in f.name.lower() and "lod2" not in f.name.lower()]
            chosen = lod0[0] if lod0 else files[0]
            reps[pid] = str(chosen.resolve())

    creek_root = repo / "Assets/Art/WoodlandDryCreek"
    if (creek_root / "fern_02_1k.fbx").exists():
        reps["creek_fern_02"] = str((creek_root / "fern_02_1k.fbx").resolve())
    if (creek_root / "tree_small_02.fbx").exists():
        reps["creek_tree_small_02"] = str((creek_root / "tree_small_02.fbx").resolve())
    return reps


def run_blender_worker(repo: Path, manifest_path: Path, work_dir: Path) -> None:
    import bpy
    from mathutils import Vector

    jobs: dict[str, str] = json.loads(manifest_path.read_text(encoding="utf-8"))
    work_dir.mkdir(parents=True, exist_ok=True)

    # Map domain/id keywords to shared PBR diffuse textures in the repo for realistic turntable look
    tex_map = {
        "rock": repo / "Assets/Art/Textures/RUB/sandstone_rubble_weathered/worn_rock_natural_01_diff_2k.jpg",
        "rubble": repo / "Assets/Art/Textures/RUB/sandstone_rubble_weathered/worn_rock_natural_01_diff_2k.jpg",
        "masonry": repo / "Assets/Art/Textures/NAT/weathered_lichen_rock/lichen_rock_diff_1k.jpg",
        "ruin": repo / "Assets/Art/Textures/NAT/weathered_lichen_rock/lichen_rock_diff_1k.jpg",
        "outcrop": repo / "Assets/Art/Textures/NAT/mossy_granite_outcrop/mossy_granite_outcrop_diff_1k.jpg",
        "slab": repo / "Assets/Art/Textures/RUB/sandstone_rubble_weathered/worn_rock_natural_01_diff_2k.jpg",
        "cliff": repo / "Assets/Art/Textures/RUB/sandstone_rubble_weathered/worn_rock_natural_01_diff_2k.jpg",
        "pebble": repo / "Assets/Art/Textures/NAT/weathered_lichen_rock/lichen_rock_diff_1k.jpg",
        "sand": repo / "Assets/Resources/RegionMap3D/Surfaces/Sand/Ground054_1K-JPG_Color.jpg",
        "wood": repo / "Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg",
        "crate": repo / "Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg",
        "barrel": repo / "Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg",
        "pallet": repo / "Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg",
        "fence": repo / "Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg",
        "log": repo / "Assets/Resources/RegionMap3D/Woodland/bark_brown_02_diff_1k.jpg",
        "signpost": repo / "Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg",
        "grass": repo / "Assets/Art/Textures/NAT/meadow_foliage_blade/meadow_foliage_blade_diff_1k.jpg",
        "shrub": repo / "Assets/Art/Textures/NAT/meadow_foliage_blade/meadow_foliage_blade_diff_1k.jpg",
        "turf": repo / "Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG_Color.jpg",
        "fern": repo / "Assets/Art/WoodlandDryCreek/fern_02_diff_1k.png",
        "tree_small": repo / "Assets/Art/WoodlandDryCreek/tree_small_02_diff_1k.jpg",
    }

    def pick_texture(prop_id: str) -> Path | None:
        low = prop_id.lower()
        for key, path in tex_map.items():
            if key in low and path.exists():
                return path
        return None

    def make_studio_material(prop_id: str):
        mat = bpy.data.materials.new(f"Studio_{prop_id}")
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        bsdf.inputs["Roughness"].default_value = 0.78
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
        tex_path = pick_texture(prop_id)
        if tex_path:
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = bpy.data.images.load(str(tex_path), check_existing=True)
            nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        else:
            bsdf.inputs["Base Color"].default_value = (0.48, 0.45, 0.40, 1.0)
        return mat

    for pid, fbx_path in jobs.items():
        bpy.ops.wm.read_factory_settings(use_empty=True)
        scene = bpy.context.scene
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = FRAME_SIZE
        scene.render.resolution_y = FRAME_SIZE
        scene.render.resolution_percentage = 100
        scene.render.image_settings.file_format = "PNG"
        scene.render.film_transparent = False
        scene.view_settings.view_transform = "Standard"

        world = bpy.data.worlds.new("TurntableWorld")
        scene.world = world
        world.use_nodes = True
        nt = world.node_tree
        bg = nt.nodes.get("Background")
        if bg:
            bg.inputs["Color"].default_value = (0.12, 0.14, 0.12, 1.0)
            bg.inputs["Strength"].default_value = 1.0

        # Import FBX
        bpy.ops.import_scene.fbx(filepath=fbx_path)
        meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
        if not meshes:
            continue

        # Assign fallback studio material only when existing materials have no image texture
        studio_mat = make_studio_material(pid)
        for obj in meshes:
            has_img = False
            for slot in obj.material_slots:
                m = slot.material
                if m and m.use_nodes:
                    for n in m.node_tree.nodes:
                        if n.type == "TEX_IMAGE" and n.image is not None:
                            has_img = True
                            break
            if not has_img:
                obj.data.materials.clear()
                obj.data.materials.append(studio_mat)

        # Compute world bounds
        bpy.context.view_layer.update()
        mins = Vector((1e9, 1e9, 1e9))
        maxs = Vector((-1e9, -1e9, -1e9))
        for obj in meshes:
            for c in obj.bound_box:
                w = obj.matrix_world @ Vector(c)
                mins.x, mins.y, mins.z = min(mins.x, w.x), min(mins.y, w.y), min(mins.z, w.z)
                maxs.x, maxs.y, maxs.z = max(maxs.x, w.x), max(maxs.y, w.y), max(maxs.z, w.z)
        center = (mins + maxs) * 0.5
        size = maxs - mins
        radius = max(0.15, size.length * 0.5)

        # Parent under pivot at center so we can rotate cleanly
        pivot = bpy.data.objects.new("Pivot", None)
        scene.collection.objects.link(pivot)
        pivot.location = center
        for obj in meshes:
            obj.parent = pivot
            obj.matrix_parent_inverse = pivot.matrix_world.inverted()

        # Subtle ground disc
        bpy.ops.mesh.primitive_cylinder_add(vertices=32, radius=radius * 1.15, depth=radius * 0.02, location=(center.x, center.y, mins.z - radius * 0.01))
        disc = bpy.context.active_object
        dmat = bpy.data.materials.new("GroundDisc")
        dmat.use_nodes = True
        dmat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.18, 0.20, 0.17, 1.0)
        dmat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.95
        disc.data.materials.append(dmat)

        # 3-point lighting
        def add_sun(name, rot_deg, energy, color=(1, 1, 1)):
            ldata = bpy.data.lights.new(name, type="SUN")
            ldata.energy = energy
            ldata.color = color
            lobj = bpy.data.objects.new(name, ldata)
            scene.collection.objects.link(lobj)
            lobj.rotation_euler = tuple(math.radians(a) for a in rot_deg)

        add_sun("Key", (52, 0, 35), 2.8, (1.0, 0.96, 0.90))
        add_sun("Fill", (35, 0, -110), 1.1, (0.78, 0.86, 1.0))
        add_sun("Rim", (25, 0, 165), 0.9, (1.0, 0.95, 0.85))

        # Camera looking at pivot center
        cam_data = bpy.data.cameras.new("Cam")
        cam_data.lens = 50
        cam = bpy.data.objects.new("Cam", cam_data)
        scene.collection.objects.link(cam)
        dist = radius * 2.55
        cam.location = (center.x, center.y - dist, center.z + radius * 0.55)
        direction = center - cam.location
        cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        scene.camera = cam

        prop_dir = work_dir / pid
        prop_dir.mkdir(parents=True, exist_ok=True)
        for step in range(ANGLES):
            pivot.rotation_euler.z = math.radians(step * (360.0 / ANGLES))
            scene.render.filepath = str(prop_dir / f"f_{step:02d}.png")
            bpy.ops.render.render(write_still=True)


def pack_sheets(work_dir: Path, out_dir: Path, prop_ids: list[str]) -> None:
    from PIL import Image

    out_dir.mkdir(parents=True, exist_ok=True)
    for pid in prop_ids:
        pdir = work_dir / pid
        if not pdir.exists():
            continue
        sheet = Image.new("RGB", (FRAME_SIZE * COLS, FRAME_SIZE * ROWS), (30, 34, 30))
        ok = True
        for step in range(ANGLES):
            fp = pdir / f"f_{step:02d}.png"
            if not fp.exists():
                ok = False
                break
            im = Image.open(fp).convert("RGB").resize((FRAME_SIZE, FRAME_SIZE), Image.Resampling.LANCZOS)
            sheet.paste(im, ((step % COLS) * FRAME_SIZE, (step // COLS) * FRAME_SIZE))
        if ok:
            dest = out_dir / f"{pid}.jpg"
            sheet.save(dest, format="JPEG", quality=88)
            print(f"Turntable OK: {dest.name} ({dest.stat().st_size} bytes)")


def main() -> None:
    if "--blender-worker" in sys.argv:
        idx = sys.argv.index("--blender-worker")
        repo = Path(sys.argv[idx + 1])
        manifest = Path(sys.argv[idx + 2])
        work_dir = Path(sys.argv[idx + 3])
        run_blender_worker(repo, manifest, work_dir)
        return

    parser = argparse.ArgumentParser(description="Render 360-deg turntable sprite sheets for real FBX props.")
    parser.add_argument("blender", type=Path)
    parser.add_argument("--out", type=Path, default=Path("D:/AI-Runs/VastCore/props-turntables"))
    parser.add_argument("--only", default="", help="Comma-separated prop IDs to render")
    args = parser.parse_args()

    reps = discover_representative_fbx(REPO_ROOT)
    if args.only:
        wanted = {x.strip() for x in args.only.split(",") if x.strip()}
        reps = {k: v for k, v in reps.items() if k in wanted}
    if not reps:
        print("No FBX models found.")
        return

    work_dir = args.out / "_frames"
    work_dir.mkdir(parents=True, exist_ok=True)
    manifest = work_dir / "jobs.json"
    manifest.write_text(json.dumps(reps, ensure_ascii=False, indent=2), encoding="utf-8")

    cmd = [
        str(args.blender),
        "--background",
        "--python",
        str(Path(__file__).resolve()),
        "--",
        "--blender-worker",
        str(REPO_ROOT),
        str(manifest),
        str(work_dir),
    ]
    subprocess.run(cmd, check=True)
    pack_sheets(work_dir, args.out, list(reps.keys()))
    # Clean intermediate frame PNGs
    import shutil
    shutil.rmtree(work_dir, ignore_errors=True)


if __name__ == "__main__":
    main()
