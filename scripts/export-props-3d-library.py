"""Export grounded WebGL 3D mesh bundles (.js JSONP for offline file://) and uncropped 3/4 studio thumbnails
for all real FBX props using Blender.

Each prop gets:
    - <out>/thumbs/<prop_id>.jpg  (384x384 grounded 3/4 studio thumbnail, guaranteed full framing with margin)
    - <out>/meshes/<prop_id>.js   (window.__VC3D_LOAD("<prop_id>", {...}) with grounded Y-up mesh + embedded color atlas)

Usage:
    python scripts/export-props-3d-library.py <blender_exe> [--out D:/AI-Runs/VastCore/props-3d] [--only id1,id2]
"""

import argparse
import base64
import io
import json
import math
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from environment_package_parts import ENVIRONMENT_PACKAGES, environment_package_parts, package_asset


REPO_ROOT = Path(__file__).resolve().parent.parent
THUMB_SIZE = 384
MAX_TRIS = 12000
REPRESENTATIVES = {
    "cnt_fabric_sack": "tied_upright_sack",
    "cnt_supply_pallet": "pallet_standard_intact",
    "cnt_wood_barrel": "upright_closed",
    "cnt_wood_crate": "framed_xbrace_1m",
    "set_expedition_tent": "canvas_aframe_open",
    "set_trail_signpost": "marker-intact",
}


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
            preferred = REPRESENTATIVES.get(pid)
            chosen = next((f for f in lod0 if f.stem.removesuffix("_lod0") == preferred), (lod0 or files)[0])
            reps[pid] = str(chosen.resolve())

    creek_root = repo / "Assets/Art/WoodlandDryCreek"
    if (creek_root / "fern_02_1k.fbx").exists():
        reps["creek_fern_02"] = str((creek_root / "fern_02_1k.fbx").resolve())
    if (creek_root / "tree_small_02.fbx").exists():
        reps["creek_tree_small_02"] = str((creek_root / "tree_small_02.fbx").resolve())
    for package_id in ENVIRONMENT_PACKAGES:
        for part in environment_package_parts(repo, package_id):
            if part["path"].lower().endswith(".fbx"):
                reps[part["id"]] = str((repo / part["path"]).resolve())
    return reps


def pick_texture_path(repo: Path, prop_id: str) -> Path | None:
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
    low = prop_id.lower()
    for key, path in tex_map.items():
        if key in low and path.exists():
            return path
    return None


def preview_surface(repo, id, material_name):
    name = material_name.lower().split(".", 1)[0]
    textures = repo / "Assets/Art/Textures"
    pack = "ds011_baked_"
    if name.startswith(pack):
        stem = name.removeprefix(pack)
        path = next(iter(textures.glob(f"*/{stem}/{stem}_diff_*k.jpg")), None)
    elif name in ("survey_concrete", "concrete_fracture"):
        path = repo / "Assets/Art/ModernCity/Textures/Storefront/Concrete034_1K-JPG_Color.jpg"
    elif name == "ds011_lantern_glass":
        return {"path": "", "color": (0.79, 0.73, 0.62), "glass": True}
    elif name == "solar_cell":
        return {"path": "", "color": (0.019, 0.037, 0.075)}
    elif name in ("survey_bronze", "survey_bronze_stamp", "mat_metal_agedcopper"):
        solid = {
            "survey_bronze": (0.39, 0.232, 0.092),
            "survey_bronze_stamp": (0.079, 0.043, 0.022),
            "mat_metal_agedcopper": (0.39, 0.232, 0.092),
        }
        return {"path": "", "color": solid[name]}
    elif any(word in name for word in ("fabric", "canvas", "burlap", "rope", "lashing")):
        path = textures / "CNT/field_canvas_burlap/field_canvas_burlap_diff_1k.jpg"
    elif "iron" in name or "metal" in name or name.startswith("steel_"):
        path = textures / "CNT/forged_weathered_iron/forged_weathered_iron_diff_1k.jpg"
    elif any(word in name for word in ("wood", "plank", "timber", "bark")):
        path = pick_texture_path(repo, "log" if "bark" in name else "wood")
    elif any(word in name for word in ("stone", "granite", "rock")):
        path = pick_texture_path(repo, "outcrop" if "granite" in name else "rubble")
    else:
        path = pick_texture_path(repo, id)
    return {"path": str(path) if path and path.is_file() else "", "color": (0.52, 0.49, 0.44)}


def studio_material(bpy, material, surface):
    material.use_nodes = True
    nodes = material.node_tree.nodes
    nodes.clear()
    links = material.node_tree.links
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.78
    bsdf.inputs["Base Color"].default_value = (*surface["color"], 1)
    if surface.get("glass"):
        bsdf.inputs["Alpha"].default_value = 0.24
        bsdf.inputs["Roughness"].default_value = 0.12
    links.new(bsdf.outputs["BSDF"], nodes.new("ShaderNodeOutputMaterial").inputs["Surface"])
    if not surface["path"]:
        return
    path = Path(surface["path"])
    photo = nodes.new("ShaderNodeTexImage")
    photo.image = bpy.data.images.load(str(path), check_existing=True)
    links.new(photo.outputs["Color"], bsdf.inputs["Base Color"])
    normal_path = path.with_name(path.name.replace("_diff_", "_nor_gl_").replace("_Color.", "_NormalGL."))
    if normal_path != path and normal_path.exists():
        normal = nodes.new("ShaderNodeTexImage")
        normal.image = bpy.data.images.load(str(normal_path), check_existing=True)
        normal.image.colorspace_settings.name = "Non-Color"
        normal_map = nodes.new("ShaderNodeNormalMap")
        links.new(normal.outputs["Color"], normal_map.inputs["Color"])
        links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])
    arm_path = path.with_name(path.name.replace("_diff_", "_arm_"))
    if arm_path != path and arm_path.exists():
        packed = nodes.new("ShaderNodeTexImage")
        packed.image = bpy.data.images.load(str(arm_path), check_existing=True)
        packed.image.colorspace_settings.name = "Non-Color"
        channels = nodes.new("ShaderNodeSeparateColor")
        links.new(packed.outputs["Color"], channels.inputs["Color"])
        links.new(channels.outputs["Green"], bsdf.inputs["Roughness"])
        links.new(channels.outputs["Blue"], bsdf.inputs["Metallic"])


def run_blender_worker(repo: Path, manifest_path: Path, out_dir: Path) -> None:
    import bpy
    from mathutils import Vector

    jobs: dict[str, str] = json.loads(manifest_path.read_text(encoding="utf-8"))
    package_slots = {}
    for package_id in ENVIRONMENT_PACKAGES:
        for part in environment_package_parts(repo, package_id):
            if part["id"] not in jobs:
                continue
            slots = {}
            for slot in part.get("materials", []):
                path = package_asset(repo, package_id, slot["color"]) if slot.get("color") else None
                tint = slot.get("tint", "#FFFFFF").lstrip("#")
                color = tuple((int(tint[i:i + 2], 16) / 255) ** 2.2 for i in (0, 2, 4))
                slots[slot["slot"].casefold()] = {"path": str(path) if path and path.is_file() else "", "color": color}
            package_slots[part["id"]] = slots
    thumbs_dir = out_dir / "thumbs"
    raw_dir = out_dir / "_raw"
    thumbs_dir.mkdir(parents=True, exist_ok=True)
    raw_dir.mkdir(parents=True, exist_ok=True)

    for pid, fbx_path in jobs.items():
        bpy.ops.wm.read_factory_settings(use_empty=True)
        scene = bpy.context.scene
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = THUMB_SIZE
        scene.render.resolution_y = THUMB_SIZE
        scene.render.resolution_percentage = 100
        scene.render.image_settings.file_format = "JPEG"
        scene.render.image_settings.quality = 88
        scene.view_settings.view_transform = "Standard"

        world = bpy.data.worlds.new("StudioWorld")
        scene.world = world
        world.use_nodes = True
        bg = world.node_tree.nodes.get("Background")
        if bg:
            bg.inputs["Color"].default_value = (0.14, 0.16, 0.14, 1.0)
            bg.inputs["Strength"].default_value = 1.0

        bpy.ops.import_scene.fbx(filepath=fbx_path)
        meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
        if not meshes:
            continue

        # Compute exact world vertex bounds (not just bound_box) and ground strictly to Z=0, centered X/Y=0
        depsgraph = bpy.context.evaluated_depsgraph_get()
        mins = Vector((1e9, 1e9, 1e9))
        maxs = Vector((-1e9, -1e9, -1e9))
        for obj in meshes:
            ev = obj.evaluated_get(depsgraph)
            me = ev.to_mesh()
            mat = obj.matrix_world
            for v in me.vertices:
                w = mat @ v.co
                mins.x, mins.y, mins.z = min(mins.x, w.x), min(mins.y, w.y), min(mins.z, w.z)
                maxs.x, maxs.y, maxs.z = max(maxs.x, w.x), max(maxs.y, w.y), max(maxs.z, w.z)
            ev.to_mesh_clear()

        cx = (mins.x + maxs.x) * 0.5
        cy = (mins.y + maxs.y) * 0.5
        min_z = mins.z
        shift = Vector((-cx, -cy, -min_z))
        for obj in scene.objects:
            if obj.parent is None:
                obj.location += shift
        bpy.context.view_layer.update()

        size = maxs - mins
        sx, sy, sz = max(0.01, size.x), max(0.01, size.y), max(0.01, size.z)
        center_grounded = Vector((0.0, 0.0, sz * 0.5))
        radius = max(0.1, math.sqrt((sx * 0.5) ** 2 + (sy * 0.5) ** 2 + (sz * 0.5) ** 2))

        # Keep source material assignments on each part, including handles and seams.
        fallback = bpy.data.materials.new(f"Studio_{pid}")
        surfaces = {}
        material_overrides = package_slots.get(pid, {})
        for obj in meshes:
            if not obj.material_slots:
                obj.data.materials.append(fallback)
            for slot in obj.material_slots:
                if not slot.material:
                    slot.material = fallback
                material = slot.material
                if material.name not in surfaces:
                    preview = material_overrides.get(material.name.casefold().split(".", 1)[0], material_overrides.get("*"))
                    if preview is None:
                        preview = preview_surface(repo, pid, material.name)
                    surfaces[material.name] = preview
                    studio_material(bpy, material, preview)

        # Export grounded Y-up mesh data for WebGL viewer (decimate if > MAX_TRIS)
        positions: list[float] = []
        normals: list[float] = []
        uvs: list[float] = []
        triangle_materials = []
        total_tris = sum(sum(len(face.vertices) - 2 for face in o.data.polygons) for o in meshes)
        decimate_ratio = min(1.0, MAX_TRIS / max(1, total_tris)) if total_tris > MAX_TRIS else 1.0

        for obj in meshes:
            work_obj = obj.copy()
            work_obj.data = obj.data.copy()
            scene.collection.objects.link(work_obj)
            if decimate_ratio < 0.98:
                mod = work_obj.modifiers.new("Decimate", "DECIMATE")
                mod.ratio = max(0.08, decimate_ratio)
            bpy.context.view_layer.update()
            dg = bpy.context.evaluated_depsgraph_get()
            ev = work_obj.evaluated_get(dg)
            me = ev.to_mesh()
            me.calc_loop_triangles()
            wmat = work_obj.matrix_world
            nmat = wmat.to_3x3().inverted().transposed()
            uv_layer = me.uv_layers.active.data if me.uv_layers.active else None

            for tri in me.loop_triangles:
                name = me.materials[tri.material_index].name
                if surfaces[name].get("glass"):
                    continue
                triangle_materials.append(name)
                for li in tri.loops:
                    loop = me.loops[li]
                    v = wmat @ me.vertices[loop.vertex_index].co
                    # Blender Z-up (X, Y, Z) -> WebGL Y-up (X, Z, -Y)
                    positions.extend([round(v.x, 4), round(v.z, 4), round(-v.y, 4)])
                    n = (nmat @ me.corner_normals[li].vector).normalized()
                    normals.extend([round(n.x, 4), round(n.z, 4), round(-n.y, 4)])
                    if uv_layer:
                        uv = uv_layer[li].uv
                        uvs.extend([round(uv.x, 4), round(uv.y, 4)])
                    else:
                        # Box-projected fallback UV
                        uvs.extend([round((v.x + v.y) * 0.5, 4), round(v.z * 0.5, 4)])
            ev.to_mesh_clear()
            bpy.data.objects.remove(work_obj, do_unlink=True)

        raw_mesh = {
            "id": pid,
            "size": [round(sx, 3), round(sz, 3), round(sy, 3)],  # W, H, D in Y-up
            "radius": round(radius, 4),
            "tris": len(triangle_materials),
            "surfaces": surfaces,
            "triangleMaterials": triangle_materials,
            "pos": positions,
            "nor": normals,
            "uv": uvs,
        }
        (raw_dir / f"{pid}.json").write_text(json.dumps(raw_mesh), encoding="utf-8")

        # Grounded floor plane at Z=0 for thumbnail
        bpy.ops.mesh.primitive_plane_add(size=radius * 8.0, location=(0.0, 0.0, 0.0))
        floor = bpy.context.active_object
        fmat = bpy.data.materials.new("StudioFloor")
        fmat.use_nodes = True
        fmat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.19, 0.21, 0.19, 1.0)
        fmat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.95
        floor.data.materials.append(fmat)

        def add_sun(name, rot_deg, energy, color=(1, 1, 1)):
            ldata = bpy.data.lights.new(name, type="SUN")
            ldata.energy = energy
            ldata.color = color
            lobj = bpy.data.objects.new(name, ldata)
            scene.collection.objects.link(lobj)
            lobj.rotation_euler = tuple(math.radians(a) for a in rot_deg)

        add_sun("Key", (50, 0, 38), 2.8, (1.0, 0.97, 0.92))
        add_sun("Fill", (35, 0, -110), 1.15, (0.80, 0.88, 1.0))
        add_sun("Rim", (25, 0, 160), 0.9, (1.0, 0.95, 0.85))

        # Exact framing so nothing is ever clipped at top/bottom/sides
        cam_data = bpy.data.cameras.new("ThumbCam")
        cam_data.lens = 50
        cam_data.sensor_width = 36
        fov = 2.0 * math.atan(18.0 / 50.0)
        dist = (radius / math.sin(fov * 0.5)) * 1.24
        az = math.radians(-38.0)
        el = math.radians(24.0)
        cam = bpy.data.objects.new("ThumbCam", cam_data)
        scene.collection.objects.link(cam)
        cam.location = (
            center_grounded.x + dist * math.cos(el) * math.sin(az),
            center_grounded.y + (1 if pid == "set_expedition_tent" else -1) * dist * math.cos(el) * math.cos(az),
            center_grounded.z + dist * math.sin(el),
        )
        direction = center_grounded - cam.location
        cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        scene.camera = cam
        scene.render.filepath = str(thumbs_dir / f"{pid}.jpg")
        bpy.ops.render.render(write_still=True)


def pack_color_atlas(data):
    from PIL import Image

    materials = data.pop("triangleMaterials")
    surfaces = data.pop("surfaces")
    uvs = data["uv"]
    groups = {}
    for index, name in enumerate(materials):
        groups.setdefault(name, []).extend((index * 6, index * 6 + 2, index * 6 + 4))
    cells = 1
    while cells * cells < len(groups):
        cells *= 2
    size, padding = 256, 2
    atlas = Image.new("RGB", (size * cells, size * cells))
    for index, (name, points) in enumerate(groups.items()):
        surface = surfaces[name]
        col, row = index % cells, index // cells
        left = math.floor(min(uvs[p] for p in points))
        bottom = math.floor(min(uvs[p + 1] for p in points))
        width = max(1, math.ceil(max(uvs[p] for p in points)) - left)
        height = max(1, math.ceil(max(uvs[p + 1] for p in points)) - bottom)
        if surface["path"]:
            with Image.open(surface["path"]) as photo:
                block = photo.convert("RGB").resize((max(1, size // width), max(1, size // height)), Image.Resampling.LANCZOS)
            tile = Image.new("RGB", (block.width * width, block.height * height))
            for x in range(width):
                for y in range(height):
                    tile.paste(block, (x * block.width, y * block.height))
            tile = tile.resize((size, size), Image.Resampling.LANCZOS)
        else:
            color = tuple(round(255 * pow(channel, 1 / 2.2)) for channel in surface["color"])
            tile = Image.new("RGB", (size, size), color)
        atlas.paste(tile, (col * size, (cells - 1 - row) * size))
        interior = size - 2 * padding
        for p in points:
            uvs[p] = round((col * size + padding + interior * (uvs[p] - left) / width) / atlas.width, 6)
            uvs[p + 1] = round((row * size + padding + interior * (uvs[p + 1] - bottom) / height) / atlas.height, 6)
    buffer = io.BytesIO()
    atlas.save(buffer, format="JPEG", quality=84)
    return "data:image/jpeg;base64," + base64.b64encode(buffer.getvalue()).decode("ascii")


def finalize_js_bundles(out_dir: Path, prop_ids: list[str]) -> None:
    raw_dir = out_dir / "_raw"
    meshes_dir = out_dir / "meshes"
    meshes_dir.mkdir(parents=True, exist_ok=True)

    for pid in prop_ids:
        rp = raw_dir / f"{pid}.json"
        if not rp.exists():
            continue
        data = json.loads(rp.read_text(encoding="utf-8"))
        data["tex"] = pack_color_atlas(data)
        js_text = f"window.__VC3D_LOAD({json.dumps(pid)}, {json.dumps(data, separators=(',', ':'))});\n"
        dest = meshes_dir / f"{pid}.js"
        dest.write_text(js_text, encoding="utf-8")
        print(f"3D Bundle OK: {pid} ({data['tris']} tris, {dest.stat().st_size // 1024} KB)")


def main() -> None:
    if "--blender-worker" in sys.argv:
        idx = sys.argv.index("--blender-worker")
        run_blender_worker(Path(sys.argv[idx + 1]), Path(sys.argv[idx + 2]), Path(sys.argv[idx + 3]))
        return

    parser = argparse.ArgumentParser(description="Export grounded WebGL 3D bundles and uncropped thumbnails.")
    parser.add_argument("blender", type=Path)
    parser.add_argument("--out", type=Path, default=Path("D:/AI-Runs/VastCore/props-3d"))
    parser.add_argument("--only", default="")
    args = parser.parse_args()

    reps = discover_representative_fbx(REPO_ROOT)
    if args.only:
        wanted = {x.strip() for x in args.only.split(",") if x.strip()}
        reps = {k: v for k, v in reps.items() if k in wanted}
    if not reps:
        print("No FBX models found.")
        return

    args.out.mkdir(parents=True, exist_ok=True)
    manifest = args.out / "_jobs.json"
    manifest.write_text(json.dumps(reps, ensure_ascii=False, indent=2), encoding="utf-8")

    subprocess.run([
        str(args.blender), "--background", "--python", str(Path(__file__).resolve()), "--",
        "--blender-worker", str(REPO_ROOT), str(manifest), str(args.out),
    ], check=True)
    finalize_js_bundles(args.out, list(reps.keys()))
    import shutil
    shutil.rmtree(args.out / "_raw", ignore_errors=True)
    manifest.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
