"""Track A preflight: Fast Unity-free 3D Asset Kit inspector & Blender studio contact sheet generator.

Purpose:
  Eliminates the failure mode where agents spend 10+ Unity batch rounds tweaking scenes built on
  blocky procedural cubes/cylinders, UV-less meshes, or unassessed FBX files.
  Runs in seconds without launching Unity:
    1. Inspects every FBX / glTF / OBJ in a kit folder (or explicit file list) via Blender 5.2 Python.
    2. Checks triangle counts, LOD0->LOD1 reduction ratio, real-world dimensions (metres), pivot height,
       UV map presence, flat-normal / boxy-face heuristics, and material slot counts.
    3. Optionally renders shaded and clay views next to a 1.70 m human scale reference bar.

Usage:
    python scripts/env_asset_kit_preflight.py <kit_dir_or_model> [--out <output_dir>] [--render] [--natural]
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

DEFAULT_BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")
MODEL_EXTS = {".fbx", ".gltf", ".glb", ".obj"}

BLENDER_INSPECT_SCRIPT = r'''
import bpy
import bmesh
import json
import math
import os
import sys
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
manifest_in = argv[0]
report_out = argv[1]
do_render = argv[2] == "1"
natural_strict = argv[3] == "1"
sheet_dir = argv[4]
textures_root = argv[5] if len(argv) > 5 else ""
repo_root = os.path.dirname(os.path.dirname(os.path.dirname(textures_root)))

with open(manifest_in, "r", encoding="utf-8") as f:
    targets = json.load(f)

def import_model(filepath: str):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ext = os.path.splitext(filepath)[1].lower()
    if ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=filepath)
    elif ext in (".gltf", ".glb"):
        bpy.ops.import_scene.gltf(filepath=filepath)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=filepath)
    return [o for o in bpy.context.scene.objects if o.type == "MESH"]

def inspect_meshes(meshes, filepath: str):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    total_tris = 0
    total_verts = 0
    has_uv = True
    has_vcol = False
    mat_names = set()
    bbox_min = Vector((1e9, 1e9, 1e9))
    bbox_max = Vector((-1e9, -1e9, -1e9))
    axis_aligned_normals = 0
    sampled_polys = 0

    for obj in meshes:
        eval_obj = obj.evaluated_get(depsgraph)
        me = eval_obj.to_mesh()
        me.transform(obj.matrix_world)
        me.calc_loop_triangles()
        total_tris += len(me.loop_triangles)
        total_verts += len(me.vertices)
        if len(me.uv_layers) == 0 and len(me.vertices) > 0:
            has_uv = False
        if len(me.color_attributes) > 0:
            has_vcol = True
        for slot in obj.material_slots:
            if slot.material:
                mat_names.add(slot.material.name)
        for v in me.vertices:
            bbox_min.x = min(bbox_min.x, v.co.x)
            bbox_min.y = min(bbox_min.y, v.co.y)
            bbox_min.z = min(bbox_min.z, v.co.z)
            bbox_max.x = max(bbox_max.x, v.co.x)
            bbox_max.y = max(bbox_max.y, v.co.y)
            bbox_max.z = max(bbox_max.z, v.co.z)
        step = max(1, len(me.polygons) // 600)
        for idx in range(0, len(me.polygons), step):
            n = me.polygons[idx].normal
            sampled_polys += 1
            if max(abs(n.x), abs(n.y), abs(n.z)) > 0.985:
                axis_aligned_normals += 1
        eval_obj.to_mesh_clear()

    if total_verts == 0:
        return {"path": filepath, "valid": False, "issues": ["empty_mesh"]}

    dims = bbox_max - bbox_min
    axis_ratio = round(axis_aligned_normals / max(1, sampled_polys), 3)
    issues = []
    warnings = []
    if not has_uv:
        issues.append("missing_uv_layer")
    if max(dims.x, dims.y, dims.z) < 0.02:
        issues.append(f"tiny_dimensions_m ({dims.x:.3f}x{dims.y:.3f}x{dims.z:.3f})")
    if max(dims.x, dims.y, dims.z) > 500.0:
        warnings.append(f"huge_dimensions_m ({dims.x:.1f}x{dims.y:.1f}x{dims.z:.1f} - check FBX unit scale)")
    if abs(bbox_min.z) > max(0.5, dims.z * 0.65):
        warnings.append(f"pivot_far_from_base (minZ={bbox_min.z:.2f}m, height={dims.z:.2f}m)")
    if natural_strict and axis_ratio > 0.45:
        issues.append(f"boxy_axis_aligned_geometry (axisAlignedRatio={axis_ratio} > 0.45 for natural asset)")
    if natural_strict and total_tris < 120 and max(dims.x, dims.y, dims.z) > 1.0:
        issues.append(f"low_poly_coarse_natural_mesh (tris={total_tris} for {max(dims.x, dims.y, dims.z):.1f}m object)")

    return {
        "path": filepath,
        "name": os.path.basename(filepath),
        "valid": True,
        "triangles": total_tris,
        "vertices": total_verts,
        "meshCount": len(meshes),
        "dimensionsM": [round(dims.x, 3), round(dims.y, 3), round(dims.z, 3)],
        "boundsMinM": list(bbox_min),
        "boundsMaxM": list(bbox_max),
        "minZM": round(bbox_min.z, 3),
        "hasUV": has_uv,
        "hasVertexColor": has_vcol,
        "axisAlignedPolyRatio": axis_ratio,
        "materials": sorted(mat_names),
        "issues": issues,
        "warnings": warnings,
    }

def bind_kit_textures(meshes, bindings):
    """Prefer a catalog layout part's explicit bindings, then the existing DS011_Baked convention."""
    import glob
    bound = 0
    for obj in meshes:
        for slot in obj.material_slots:
            mat = slot.material
            if not mat or not textures_root or not mat.name.lower().startswith("ds011_baked_"):
                continue
            slot = mat.name.split(".")[0]
            asset = slot[len("DS011_Baked_"):]
            def find(kind):
                hits = sorted(glob.glob(os.path.join(textures_root, "*", asset, f"{asset}_{kind}_*.jpg")))
                return hits[0] if hits else ""
            spec = bindings.get(slot)
            if spec:
                diff, nor, arm = (os.path.join(repo_root, spec[k]) for k in ("color", "normal", "roughness"))
            else:
                diff, nor, arm = find("diff"), find("nor_gl"), find("arm")
            if not diff:
                continue
            mat.use_nodes = True
            nt = mat.node_tree
            nt.nodes.clear()
            out = nt.nodes.new("ShaderNodeOutputMaterial")
            bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
            nt.links.new(bsdf.outputs[0], out.inputs["Surface"])
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = bpy.data.images.load(diff, check_existing=True)
            nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
            if spec and spec.get("cutoff"):
                clip = nt.nodes.new("ShaderNodeMath")
                clip.operation = "GREATER_THAN"
                clip.inputs[1].default_value = spec["cutoff"]
                nt.links.new(tex.outputs["Alpha"], clip.inputs[0])
                nt.links.new(clip.outputs[0], bsdf.inputs["Alpha"])
            if nor:
                ntex = nt.nodes.new("ShaderNodeTexImage")
                ntex.image = bpy.data.images.load(nor, check_existing=True)
                ntex.image.colorspace_settings.name = "Non-Color"
                nmap = nt.nodes.new("ShaderNodeNormalMap")
                nt.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
                nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
            if arm:
                atex = nt.nodes.new("ShaderNodeTexImage")
                atex.image = bpy.data.images.load(arm, check_existing=True)
                atex.image.colorspace_settings.name = "Non-Color"
                sep = nt.nodes.new("ShaderNodeSeparateColor")
                nt.links.new(atex.outputs["Color"], sep.inputs["Color"])
                nt.links.new(sep.outputs[1], bsdf.inputs["Roughness"])
                nt.links.new(sep.outputs[2], bsdf.inputs["Metallic"])
            bound += 1
    return bound

def render_preview(meshes, info, bindings, out_png: str):
    scn = bpy.context.scene
    info["texturedMaterials"] = bind_kit_textures(meshes, bindings)
    avail = {e.identifier for e in scn.render.bl_rna.properties["engine"].enum_items}
    scn.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in avail else ("BLENDER_EEVEE" if "BLENDER_EEVEE" in avail else "CYCLES")
    if scn.render.engine == "CYCLES":
        scn.cycles.samples = 16
    scn.render.resolution_x = 640
    scn.render.resolution_y = 480
    scn.render.film_transparent = False

    world = bpy.data.worlds.new("KitStudio")
    scn.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.16, 0.18, 0.21, 1.0)
        bg.inputs[1].default_value = 1.1

    dims = info["dimensionsM"]
    span = max(dims[0], dims[1], dims[2], 0.5)
    center_z = info["minZM"] + dims[2] * 0.48

    # Add 1.70m human height reference bar next to the asset
    bar_radius = max(0.025, min(0.07, span * 0.01))
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=bar_radius, depth=1.70,
                                        location=(0, 0, info["minZM"] + 0.85))
    ref_bar = bpy.context.active_object
    ref_mat = bpy.data.materials.new("ScaleRef170m")
    ref_mat.use_nodes = True
    bsdf = ref_mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (0.95, 0.42, 0.08, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.5
    ref_bar.data.materials.append(ref_mat)

    # Key + Rim lights
    for lname, energy, rot in [("KeySun", 3.4, (0.85, 0.0, 0.65)), ("FillSun", 0.9, (1.1, 0.0, -2.2))]:
        ldata = bpy.data.lights.new(name=lname, type="SUN")
        ldata.energy = energy
        lobj = bpy.data.objects.new(name=lname, object_data=ldata)
        scn.collection.objects.link(lobj)
        lobj.rotation_euler = rot

    cam_data = bpy.data.cameras.new("KitCam")
    cam_data.type = "ORTHO"
    cam = bpy.data.objects.new("KitCam", cam_data)
    scn.collection.objects.link(cam)
    scn.camera = cam

    from itertools import product
    bounds = [Vector(point) for point in product(*zip(info["boundsMinM"], info["boundsMaxM"]))]
    lo, hi = info["boundsMinM"], info["boundsMaxM"]
    target = Vector(((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, center_z))

    def frame(direction):
        rotation = direction.to_track_quat("Z", "Y")
        points = [rotation.inverted() @ (point - target) for point in bounds]
        right = rotation @ Vector((1, 0, 0))
        bar_offset = max(point.x for point in points) + max(0.15, span * 0.055)
        ref_bar.location = Vector((target.x, target.y, info["minZM"] + 0.85)) + right * bar_offset
        points += [rotation.inverted() @ (ref_bar.location + Vector((0, 0, z)) - target) for z in (-0.85, 0.85)]
        low_x, high_x = min(p.x for p in points), max(p.x for p in points)
        low_y, high_y = min(p.y for p in points), max(p.y for p in points)
        shift = Vector(((low_x + high_x) / 2, (low_y + high_y) / 2, span * 2.1))
        cam.location = target + rotation @ shift
        cam.rotation_euler = rotation.to_euler()
        cam_data.ortho_scale = max(high_x - low_x + bar_radius, (high_y - low_y) * 4 / 3) * 1.13

    # Render 1: Shaded 3/4 view
    frame(Vector((0.45, -1, 0.58 if dims[2] / span < 0.2 else 0.28)))
    p1 = out_png + ".shaded.png"
    scn.render.filepath = p1
    bpy.ops.render.render(write_still=True)

    # Render 2: Pure clay geometry check (exposes flat/boxy meshes hidden by textures)
    clay_mat = bpy.data.materials.new("ClayAudit")
    clay_mat.use_nodes = True
    cbsdf = clay_mat.node_tree.nodes.get("Principled BSDF")
    if cbsdf:
        cbsdf.inputs["Base Color"].default_value = (0.55, 0.53, 0.50, 1.0)
        cbsdf.inputs["Roughness"].default_value = 0.78
    for obj in meshes:
        for slot in obj.material_slots:
            spec = bindings.get(slot.material.name) if slot.material else None
            if spec and spec.get("cutoff"):
                cutout_clay = slot.material.copy()
                bsdf = next(n for n in cutout_clay.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
                for key in ("Base Color", "Normal", "Roughness", "Metallic"):
                    for link in list(bsdf.inputs[key].links):
                        cutout_clay.node_tree.links.remove(link)
                bsdf.inputs["Base Color"].default_value = cbsdf.inputs["Base Color"].default_value
                bsdf.inputs["Roughness"].default_value = cbsdf.inputs["Roughness"].default_value
                slot.material = cutout_clay
            else:
                slot.material = clay_mat
        if not obj.material_slots:
            obj.data.materials.append(clay_mat)
    frame(Vector((-0.45, -1, 0.52 if dims[2] / span < 0.2 else 0.24)))
    p2 = out_png + ".clay.png"
    scn.render.filepath = p2
    bpy.ops.render.render(write_still=True)

results = []
for item in targets:
    t = item["path"]
    meshes = import_model(t)
    info = inspect_meshes(meshes, t)
    bindings = {spec["slot"]: spec for spec in item.get("materials", [])}
    if bindings and info.get("valid"):
        if set(info["materials"]) != set(bindings):
            info["issues"].append("catalog_material_slots_do_not_match_fbx")
        if info["meshCount"] != 1:
            info["issues"].append("catalog_part_requires_one_mesh")
    if do_render and item["render"] and info.get("valid"):
        stem = os.path.splitext(os.path.basename(t))[0]
        out_base = os.path.join(sheet_dir, stem)
        render_preview(meshes, info, bindings, out_base)
        info["shadedPreview"] = out_base + ".shaded.png"
        info["clayPreview"] = out_base + ".clay.png"
    results.append(info)

with open(report_out, "w", encoding="utf-8") as f:
    json.dump(results, f, ensure_ascii=False, indent=2)
'''


def collect_models(targets: list[Path]) -> list[Path]:
    found: list[Path] = []
    for target in targets:
        if target.is_file() and target.suffix.lower() in MODEL_EXTS:
            found.append(target.resolve())
        elif target.is_dir():
            found.extend(p.resolve() for p in sorted(target.rglob("*")) if p.suffix.lower() in MODEL_EXTS)
    return found


def build_manifest(models: list[Path], repo: Path, render: bool, limit: int) -> list[dict]:
    ledger = repo / "Assets/Art/Models/model-source.json"
    bindings = {}
    if ledger.is_file():
        for row in json.loads(ledger.read_text(encoding="utf-8"))["files"]:
            part = row.get("layoutPart")
            if part:
                for key in ("asset", "lod1"):
                    bindings[repo / part[key]] = part["materials"]
    lod0 = [path for path in models if not path.stem.lower().endswith(("_lod1", "_lod2"))]
    rendered = set((lod0 or models)[:limit]) if render else set()
    return [{"path": str(path), "render": path in rendered, "materials": bindings.get(path, [])} for path in models]


def check_lod_pairs(items: list[dict]) -> list[str]:
    by_name = {it["name"].lower(): it for it in items if it.get("valid")}
    lod_issues = []
    for name, it in by_name.items():
        if "_lod0." in name:
            lod1_name = name.replace("_lod0.", "_lod1.")
            if lod1_name not in by_name:
                it.setdefault("warnings", []).append("missing_lod1_pair")
            else:
                t0 = it["triangles"]
                t1 = by_name[lod1_name]["triangles"]
                if t0 > 0 and t1 >= t0:
                    msg = f"lod1_not_reduced ({name}: {t0} tris -> {lod1_name}: {t1} tris)"
                    it.setdefault("issues", []).append(msg)
                    lod_issues.append(msg)
    return lod_issues


def build_contact_sheet(items: list[dict], out_dir: Path) -> Path | None:
    from PIL import Image, ImageDraw

    rendered = [it for it in items if it.get("shadedPreview") and Path(it["shadedPreview"]).is_file()]
    if not rendered:
        return None
    cols = 2
    tile_w, tile_h = 480, 360
    header_h = 52
    rows = len(rendered)
    canvas = Image.new("RGB", (cols * tile_w, rows * (tile_h + header_h)), (24, 26, 30))
    draw = ImageDraw.Draw(canvas)

    for idx, it in enumerate(rendered):
        y0 = idx * (tile_h + header_h)
        status = "FAIL" if it.get("issues") else ("WARN" if it.get("warnings") else "PASS")
        color = (235, 90, 90) if status == "FAIL" else ((240, 195, 80) if status == "WARN" else (110, 220, 130))
        dims = "x".join(str(d) for d in it.get("dimensionsM", []))
        label = (
            f"[{status}] {it['name']} | {it['triangles']:,} tris | {dims} m "
            f"| axisBoxRatio={it.get('axisAlignedPolyRatio')} | PBR maps bound={it.get('texturedMaterials', 0)} "
            f"(orange bar = 1.70m)"
        )
        draw.text((12, y0 + 8), label, fill=color)
        if it.get("issues") or it.get("warnings"):
            notes = "; ".join(it.get("issues", []) + it.get("warnings", []))
            draw.text((12, y0 + 28), notes[:125], fill=(210, 210, 210))

        for c_idx, key in enumerate(("shadedPreview", "clayPreview")):
            p = Path(it[key])
            if p.is_file():
                im = Image.open(p).convert("RGB").resize((tile_w, tile_h))
                canvas.paste(im, (c_idx * tile_w, y0 + header_h))
                draw.text((c_idx * tile_w + 10, y0 + header_h + 8),
                          "Shaded + 1.7m Ref" if c_idx == 0 else "Clay Geometry Check",
                          fill=(240, 240, 240))

    sheet_path = out_dir / "kit-contact-sheet.jpg"
    canvas.save(sheet_path, quality=88)
    return sheet_path


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("target", nargs="+", help="Folders of FBX/glTF models and/or model files")
    ap.add_argument("--out", default="", help="Output directory for JSON report and contact sheet")
    ap.add_argument("--blender", default=str(DEFAULT_BLENDER), help="Path to blender.exe")
    ap.add_argument("--render", action="store_true", help="Render shaded + clay studio contact sheet")
    ap.add_argument("--natural", action="store_true", help="Enforce anti-boxy / organic mesh checks for rocks/trees")
    ap.add_argument("--limit", type=int, default=24, help="Max LOD0/standalone models to render in contact sheet")
    args = ap.parse_args()
    if args.limit < 1:
        ap.error("--limit must be at least 1")

    targets = [Path(t) for t in args.target]
    target = targets[0]
    models = collect_models(targets)
    if not models:
        print(f"ERROR: No model files ({', '.join(MODEL_EXTS)}) found in {', '.join(map(str, targets))}", file=sys.stderr)
        return 2

    out_dir = Path(args.out) if args.out else (target if target.is_dir() else target.parent) / "_kit_preflight"
    out_dir.mkdir(parents=True, exist_ok=True)
    renders_dir = out_dir / "renders"
    if args.render:
        renders_dir.mkdir(parents=True, exist_ok=True)

    blender = Path(args.blender)
    if not blender.is_file():
        print(f"ERROR: Blender executable not found at {blender}", file=sys.stderr)
        return 2

    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        manifest_in = tmp_path / "targets.json"
        script_py = tmp_path / "inspect_worker.py"
        report_json = out_dir / "kit-preflight-report.json"
        blender_report = tmp_path / "inspection.json"
        repo = Path(__file__).resolve().parents[1]

        manifest = build_manifest(models, repo, args.render, args.limit)
        manifest_in.write_text(json.dumps(manifest, ensure_ascii=False), encoding="utf-8")
        script_py.write_text(BLENDER_INSPECT_SCRIPT, encoding="utf-8")

        cmd = [
            str(blender),
            "-b",
            "--factory-startup",
            "--python-exit-code", "1",
            "-P",
            str(script_py),
            "--",
            str(manifest_in),
            str(blender_report),
            "1" if args.render else "0",
            "1" if args.natural else "0",
            str(renders_dir),
            str(repo / "Assets/Art/Textures"),
        ]
        proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
        if proc.returncode != 0 or not blender_report.is_file():
            print("ERROR: Blender inspection failed:", proc.stderr[-1200:] or proc.stdout[-1200:], file=sys.stderr)
            return 1
        items = json.loads(blender_report.read_text(encoding="utf-8"))

    check_lod_pairs(items)
    sheet_path = build_contact_sheet(items, out_dir) if args.render else None
    if args.render and not sheet_path:
        print("ERROR: No rendered studio views", file=sys.stderr)
        return 1

    summary = {
        "target": str(target.resolve()) if len(targets) == 1 else [str(t.resolve()) for t in targets],
        "inspectedCount": len(items),
        "totalTriangles": sum(it.get("triangles", 0) for it in items),
        "failedCount": sum(1 for it in items if it.get("issues")),
        "warningCount": sum(1 for it in items if it.get("warnings")),
        "contactSheet": str(sheet_path) if sheet_path else None,
        "items": items,
    }
    report_json.write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")

    print(f"=== Asset Kit Preflight ({summary['inspectedCount']} models) ===")
    for it in items:
        st = "FAIL" if it.get("issues") else ("WARN" if it.get("warnings") else "PASS")
        dims = "x".join(f"{d:.2f}" for d in it.get("dimensionsM", []))
        print(
            f"  [{st}] {it.get('name','?'):38s} | {it.get('triangles',0):7,d} tris | "
            f"{dims:18s} m | axisRatio={it.get('axisAlignedPolyRatio',0):.2f}"
        )
        for iss in it.get("issues", []):
            print(f"         ERROR: {iss}")
        for wrn in it.get("warnings", []):
            print(f"         WARN : {wrn}")
    if sheet_path:
        print(f"Contact sheet: {sheet_path}")
    print(f"Report JSON  : {report_json}")
    print(f"FAIL={summary['failedCount']} WARN={summary['warningCount']}")
    return 1 if summary["failedCount"] > 0 else 0


if __name__ == "__main__":
    raise SystemExit(main())
