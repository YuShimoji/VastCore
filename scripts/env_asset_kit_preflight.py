"""Track A preflight: Fast Unity-free 3D Asset Kit inspector & Blender studio contact sheet generator.

Purpose:
  Eliminates the failure mode where agents spend 10+ Unity batch rounds tweaking scenes built on
  blocky procedural cubes/cylinders, UV-less meshes, or unassessed FBX files.
  Runs in seconds without launching Unity:
    1. Inspects every FBX / glTF / OBJ in a kit folder (or explicit file list) via Blender 5.2 Python.
    2. Checks triangle counts, LOD0->LOD1 reduction ratio, real-world dimensions (metres), pivot height,
       UV map presence, flat-normal / boxy-face heuristics, and material slot counts.
    3. Optionally renders a 2x2 studio contact sheet (PBR front-3/4, PBR back-3/4, clay shading to expose
       blocky geometry, and wireframe) next to a 1.70 m human scale reference bar.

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
        "dimensionsM": [round(dims.x, 3), round(dims.y, 3), round(dims.z, 3)],
        "minZM": round(bbox_min.z, 3),
        "hasUV": has_uv,
        "hasVertexColor": has_vcol,
        "axisAlignedPolyRatio": axis_ratio,
        "materials": sorted(mat_names),
        "issues": issues,
        "warnings": warnings,
    }

def bind_kit_textures(meshes):
    """FBX files carry material names only. DS011_Baked_<id> maps to Assets/Art/Textures/*/<id>/<id>_{diff,nor_gl,arm}_*.jpg
    (the convention RegionPropAssets.BakedSurface and export-props-3d-library.py use), so the shaded view shows the PBR set."""
    import glob
    bound = 0
    for obj in meshes:
        for slot in obj.material_slots:
            mat = slot.material
            if not mat or not textures_root or not mat.name.lower().startswith("ds011_baked_"):
                continue
            asset = mat.name.split(".")[0][len("DS011_Baked_"):]
            def find(kind):
                hits = sorted(glob.glob(os.path.join(textures_root, "*", asset, f"{asset}_{kind}_*.jpg")))
                return hits[0] if hits else ""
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

def render_preview(meshes, info, out_png: str):
    scn = bpy.context.scene
    info["texturedMaterials"] = bind_kit_textures(meshes)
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
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=max(0.03, span * 0.012), depth=1.70,
                                        location=(dims[0] * 0.62 + span * 0.18, 0.0, info["minZM"] + 0.85))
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
    cam_data.lens = 42.0
    cam = bpy.data.objects.new("KitCam", cam_data)
    scn.collection.objects.link(cam)
    scn.camera = cam

    dist = span * 1.95
    target = Vector((0.0, 0.0, center_z))

    # Render 1: Shaded 3/4 view
    cam.location = Vector((dist * 0.72, -dist * 0.82, center_z + span * 0.45))
    direction = target - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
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
    for o in meshes:
        o.data.materials.clear()
        o.data.materials.append(clay_mat)
    cam.location = Vector((-dist * 0.68, -dist * 0.85, center_z + span * 0.38))
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    p2 = out_png + ".clay.png"
    scn.render.filepath = p2
    bpy.ops.render.render(write_still=True)

results = []
for t in targets:
    meshes = import_model(t)
    info = inspect_meshes(meshes, t)
    if do_render and info.get("valid"):
        stem = os.path.splitext(os.path.basename(t))[0]
        out_base = os.path.join(sheet_dir, stem)
        render_preview(meshes, info, out_base)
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

    # Inspect all models; if --render is set and many models exist, prioritize LOD0 / non-LOD1 for rendering
    inspect_list = [str(m) for m in models]
    if args.render and len(inspect_list) > args.limit:
        inspect_list = [m for m in inspect_list if "_lod1." not in m.lower() and "_lod2." not in m.lower()][: args.limit]

    blender = Path(args.blender)
    if not blender.is_file():
        print(f"ERROR: Blender executable not found at {blender}", file=sys.stderr)
        return 2

    with tempfile.TemporaryDirectory() as tmp:
        tmp_path = Path(tmp)
        manifest_in = tmp_path / "targets.json"
        script_py = tmp_path / "inspect_worker.py"
        report_json = out_dir / "kit-preflight-report.json"

        manifest_in.write_text(json.dumps(inspect_list, ensure_ascii=False), encoding="utf-8")
        script_py.write_text(BLENDER_INSPECT_SCRIPT, encoding="utf-8")

        cmd = [
            str(blender),
            "-b",
            "--factory-startup",
            "-P",
            str(script_py),
            "--",
            str(manifest_in),
            str(report_json),
            "1" if args.render else "0",
            "1" if args.natural else "0",
            str(renders_dir),
            str(Path(__file__).resolve().parents[1] / "Assets" / "Art" / "Textures"),
        ]
        proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
        if proc.returncode != 0 or not report_json.is_file():
            print("ERROR: Blender inspection failed:", proc.stderr[-1200:] or proc.stdout[-1200:], file=sys.stderr)
            return 1

    items = json.loads(report_json.read_text(encoding="utf-8"))
    check_lod_pairs(items)
    sheet_path = build_contact_sheet(items, out_dir) if args.render else None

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
    return 1 if summary["failedCount"] > 0 else 0


if __name__ == "__main__":
    raise SystemExit(main())
