"""Blender 5.2 -b --factory-startup --python-exit-code 1 -P scripts/blender/build_recipe_tree.py --
   --recipe Assets/Art/PropRecipes --out Assets/Art/Models --check

A file selects one recipe. A directory selects tree/shrub recipes only.
--check repeats generation and reads exported FBXs back. --check --quick
uses sparse growth in memory only and never overwrites production models.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import re
import sys

import numpy as np

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE))
from recipe_canopy import build, check_plane, nearest
from recipe_deform import check_portable_vector, resolve

CATALOG = ROOT / "docs/02_design/environment-props-catalog.json"
TEXTURES = {
    "broadleaf_bark": "Assets/Art/StreetTrees/Jacaranda/jacaranda_tree_trunk_diff_1k.jpg",
    "plane_tree_leaves": "Assets/Art/StreetTrees/Plane/plane_tree_leaves_rgba_1k.png",
}
PARAMS = {
    "tree": "heightM trunkRadiusM crownBaseM crownShape crownWidthM branchAngleDeg branchDensity upTropism leafSizeM leafAmount deadRatio",
    "shrub": "heightM spreadM stems branchDensity leafSizeM leafAmount trim deadRatio",
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def number(value):
    require(type(value) in (float, int) and math.isfinite(value), f"invalid number {value}")
    return value


def bounds(value):
    if not isinstance(value, list):
        return number(value), value
    require(len(value) == 2 and number(value[0]) <= number(value[1]), f"invalid range {value}")
    return value


def keys(obj, required, optional=""):
    require(isinstance(obj, dict), "expected object")
    missing = set(required.split()) - obj.keys()
    extra = obj.keys() - set((required+" "+optional).split())
    require(not missing and not extra, f"missing={missing} unknown={extra}")


def validate(r, catalog):
    keys(r, "schemaVersion id family catalogId seed variants params lods sources", "deform")
    family = r["family"]
    require(number(r["schemaVersion"]) == 1 and family in PARAMS, "invalid schema or family")
    for key in ("id", "catalogId"):
        require(re.fullmatch("[A-Za-z0-9_-]+", r[key]), key)
    for key in ("seed", "variants"):
        require(type(r[key]) is int and -2**31 <= r[key] < 2**31, key)
    prop = next((x for x in catalog["props"] if x["id"] == r["catalogId"]), None)
    require(prop and prop["deformClass"] == family and prop["domain"] == "NAT", "catalog mismatch")
    require(r["variants"] == len(prop["meshVariants"]) > 0, "variant count differs from catalog")
    require(all(re.fullmatch("[A-Za-z0-9_-]+", name) for name in prop["meshVariants"]), "variant name")
    require(isinstance(r["sources"], list) and r["sources"]
            and all(isinstance(s, str) and s.strip() for s in r["sources"]), "missing sources")
    p = r["params"]
    keys(p, PARAMS[family])
    for name, value in p.items():
        if name == "crownShape":
            require(value in ("round", "oval", "cone", "flat", "wind"), name)
            continue
        lo, hi = bounds(value)
        if name in ("trim", "deadRatio"):
            require(0 <= lo <= hi <= 1, name)
        elif name not in ("upTropism", "branchAngleDeg"):
            require(lo > 0, name)
    if family == "tree":
        require(bounds(p["crownBaseM"])[1] < bounds(p["heightM"])[0], "crownBaseM >= heightM")
    else:
        require(bounds(p["stems"])[0] >= 1, "stems")
    require(bounds(p["leafAmount"])[0]*(1-bounds(p["deadRatio"])[1]) >= 6, "too few live cards")
    limits = catalog["deformStandard"]["maxAmount"][family]
    keys(r.get("deform", {}), "", " ".join(limits))
    for name, value in r.get("deform", {}).items():
        lo, hi = bounds(value)
        require(0 <= lo <= hi <= limits[name], f"{family}.{name} exceeds limit")
    require(isinstance(r["lods"], list) and len(r["lods"]) == 3, "expected three LODs")
    distance = 0
    for lod in r["lods"]:
        keys(lod, "maxM", "leafKeep leafScale")
        require(number(lod["maxM"]) > distance and 0 < number(lod.get("leafKeep", 1)) <= 1
                and number(lod.get("leafScale", 1)) > 0, f"invalid LOD {lod}")
        distance = lod["maxM"]
    return prop, catalog["technicalStandards"]["lodPolicy"][prop["lodTier"]]


def load(path):
    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))
    jobs = []
    for file in sorted(path.glob("*.json")) if path.is_dir() else [path]:
        r = json.loads(file.read_text(encoding="utf-8-sig"))
        if path.is_dir() and r.get("family") == "grass":
            continue
        try:
            prop, policy = validate(r, catalog)
        except Exception as exc:
            raise ValueError(f"{file}: {exc}") from exc
        jobs.append((file, r, prop, policy))
    require(jobs and len({job[2]["id"] for job in jobs}) == len(jobs), "empty or duplicate recipes")
    return jobs


def inspect_canopy(r, p, level, mesh, label):
    cards = mesh.vertices[4*mesh.wood_quads:].astype(float).reshape(-1, 4, 3)
    centers = cards.mean(axis=1)
    segments = mesh.segments()
    lod = r["lods"][level]
    scale = lod.get("leafScale", 1/math.sqrt(lod.get("leafKeep", 1)))
    limit = p["leafSizeM"]*scale*(0.6 if level < 2 else 1.0)
    distances = np.linalg.norm(centers-nearest(centers, segments), axis=1)
    print(label, "max_gap_m", distances.max(), "limit_m", limit)
    require(distances.max() <= limit, f"{label} detached card {distances.argmax()}: {distances.max()} > {limit}")
    if r["family"] != "shrub":
        return
    roots = segments[mesh.root_edges, 0][:, [0, 2]]
    spread = np.linalg.norm(roots-roots.mean(axis=0), axis=1).max()
    bottom = cards[:, :, 1].min()
    height = np.ptp(mesh.vertices[:, 1])
    print(label, "lowest_leaf_m", bottom, "height_m", height, "root_radius_m", spread)
    require(len(roots) == round(p["stems"]) and spread >= 0.05*p["spreadM"], label+" insufficient root spread")
    require(bottom <= 0.25*height, label+" no low foliage")
    if r["id"] == "meadow_cushion":
        # Count the whole card if any corner crosses the outer 80% boundary.
        radius = np.linalg.norm(cards[:, :, [0, 2]], axis=2).max(axis=1)
        core = np.linalg.norm(centers[:, [0, 2]], axis=1) <= 0.5*radius.max()
        rim = radius > 0.8*radius.max()
        require(core.any() and rim.any(), label+" missing core or rim")
        peak, outer = cards[core, :, 1].max(), cards[rim, :, 1].max()
        print(label, "rim_to_core", outer/peak)
        require(outer <= 0.75*peak, f"{label} rim/core {outer/peak} > 0.75")


def inspect_meshes(r, index, policy, meshes, repeat):
    p = resolve(r["params"], r["seed"], index)
    previous = math.inf
    base_area = meshes[0].leaf_area
    require(base_area > 0, "empty LOD0 foliage")
    for level, mesh in enumerate(meshes):
        label = f"{r['id']} variant={index} lod={level}"
        require(np.isfinite(mesh.vertices).all() and np.isfinite(mesh.normals).all()
                and np.allclose(np.linalg.norm(mesh.normals, axis=1), 1, atol=1e-5), label+" invalid mesh")
        size = np.ptp(mesh.vertices, axis=0)
        area = mesh.leaf_area
        ratio = policy["lodRatios"][level]
        low, high = policy["lod0Tris"]
        print(label, "sizeXYZ_m", size, "triangles", mesh.triangles,
              "card_m2", round(area, 5), "area_ratio", round(area/base_area, 5))
        require(low*ratio <= mesh.triangles <= high*ratio and mesh.triangles < previous,
                f"{label} triangles outside {low*ratio}..{high*ratio} or nondecreasing")
        previous = mesh.triangles
        width_key = "spreadM" if r["family"] == "shrub" else "crownWidthM"
        # The recipe range describes the plant itself (LOD0). Enlarged far cards may
        # reach past it, so later LODs are held to the LOD0 outline instead.
        if level == 0:
            outline = size
            for name, value in (("heightM", size[1]), (width_key, max(size[0], size[2]))):
                lo, hi = bounds(r["params"][name])
                require(lo <= value <= hi, f"{label} {name}={value} outside {lo}..{hi}")
        require(np.max(np.abs(size/outline-1)) <= 0.1, f"{label} outline {size} differs from LOD0 {outline}")
        require(area > 0 and abs(area/base_area-1) <= 0.05, label+" leaf area drift >5%")
        inspect_canopy(r, p, level, mesh, label)
        if repeat is not None:
            require(mesh.vertices.tobytes() == repeat[level].vertices.tobytes(), label+" vertex mismatch")
            print(label, "repeat identical vertices", len(mesh.vertices))


def materials():
    import bpy
    result = []
    for name, path in TEXTURES.items():
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        shader = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
        image = nodes.new("ShaderNodeTexImage")
        image.image = bpy.data.images.load(str(ROOT/path), check_existing=True)
        mat.node_tree.links.new(image.outputs["Color"], shader.inputs["Base Color"])
        if name.endswith("leaves"):
            mat.node_tree.links.new(image.outputs["Alpha"], shader.inputs["Alpha"])
        result.append(mat)
    return result


def z_up(v):
    return np.column_stack((v[:, 0], -v[:, 2], v[:, 1]))


def export(path, mesh, mats, check):
    import bpy
    data = bpy.data.meshes.new(path.stem)
    v = z_up(mesh.vertices)
    data.from_pydata(v.tolist(), [], np.arange(len(v)).reshape(-1, 4).tolist())
    for mat in mats:
        data.materials.append(mat)
    uv = data.uv_layers.new(name="UVMap")
    uv.data.foreach_set("uv", mesh.uv.astype(np.float32).ravel())
    for polygon in data.polygons:
        polygon.material_index = int(polygon.index >= mesh.wood_quads)
        polygon.use_smooth = True
    data.update()
    data.normals_split_custom_set_from_vertices(z_up(mesh.normals).tolist())
    ob = bpy.data.objects.new(path.stem, data)
    bpy.context.scene.collection.objects.link(ob)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    # Metres and Y-up go into the vertices, not the root node: the instanced
    # scatter draws meshes in root space and would otherwise get a 6 cm tree on its side.
    status = bpy.ops.export_scene.fbx(filepath=str(path), use_selection=True, bake_anim=False,
                                      apply_unit_scale=True, apply_scale_options="FBX_SCALE_UNITS",
                                      bake_space_transform=True, axis_forward="-Z", axis_up="Y",
                                      mesh_smooth_type="OFF", path_mode="RELATIVE", use_triangles=True)
    bpy.data.objects.remove(ob, do_unlink=True)
    bpy.data.meshes.remove(data)
    require("FINISHED" in status and path.stat().st_size > 0, f"FBX export failed: {path}")
    if check:
        status = bpy.ops.import_scene.fbx(filepath=str(path), use_anim=False)
        objects = list(bpy.context.selected_objects)
        require("FINISHED" in status and len(objects) == 1 and objects[0].type == "MESH", str(path))
        obj = objects[0]
        data = obj.data
        xyz = np.array([tuple(obj.matrix_world @ point.co) for point in data.vertices])
        data.calc_loop_triangles()
        indices = [tuple(t.vertices) for t in data.loop_triangles if t.material_index == 1]
        require(indices, f"FBX missing leaf cards: {path}")
        a, b, c = xyz[indices].transpose(1, 0, 2)
        area = np.linalg.norm(np.cross(b-a, c-a), axis=1).sum()/2
        require(len(data.loop_triangles) == mesh.triangles
                and abs(area/mesh.leaf_area-1) < 0.01
                and np.allclose(np.ptp(xyz, axis=0), np.ptp(v, axis=0), atol=1e-4)
                and np.allclose(xyz.min(axis=0), v.min(axis=0), atol=1e-4)
                and len(data.uv_layers) and len(data.materials) == 2, f"FBX readback failed: {path}")
        print("FBX readback", path.name, len(data.loop_triangles), "triangles, card_m2", round(area, 5))
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.meshes.remove(data)


def provenance(file, r, index, paths):
    return dict(files=[p.name for p in paths], source=r["sources"][0], origin="generated",
                license="CC0-1.0", author="ambientCG (LeafSet010), Rico Cilliers (jacaranda bark), VastCore (geometry)",
                retrieved="2026-11-30", generator="scripts/blender/build_recipe_tree.py",
                recipe=r["id"], recipeFile=file.name, recipeSha256=hashlib.sha256(file.read_bytes()).hexdigest(),
                seed=r["seed"], variant=index, sources=r["sources"], textures=TEXTURES,
                notes="LeafSet010 atlas from build_plane_tree.py (2026-11-30). Poly Haven jacaranda_tree bark (2026-11-29).")


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--recipe", type=Path, default=ROOT/"Assets/Art/PropRecipes")
    parser.add_argument("--out", type=Path, default=ROOT/"Assets/Art/Models")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--quick", action="store_true")
    args = parser.parse_args(argv)
    require(not args.quick or args.check, "--quick requires --check")
    jobs = load(args.recipe)
    if args.check:
        check_portable_vector()
        check_plane()
    if not args.quick:
        import bpy
        bpy.ops.wm.read_factory_settings(use_empty=True)
        mats = materials()
    for file, r, prop, policy in jobs:
        folder = args.out.resolve()/prop["domain"]/prop["id"]
        records = []
        for index, name in enumerate(prop["meshVariants"]):
            meshes = build(r, index, policy, args.quick)
            repeat = build(r, index, policy, args.quick) if args.check else None
            inspect_meshes(r, index, policy, meshes, repeat)
            if not args.quick:
                folder.mkdir(parents=True, exist_ok=True)
                paths = [folder/f"{name}_lod{i}.fbx" for i in range(len(meshes))]
                for path, mesh in zip(paths, meshes):
                    export(path, mesh, mats, args.check)
                records.append(provenance(file, r, index, paths))
        if records:
            (folder/"model-source.json").write_text(json.dumps({"sets": records}, indent=2)+"\n", encoding="utf-8")
    print("OK", len(jobs), "recipes", "quick (no files)" if args.quick else args.out)


if __name__ == "__main__":
    main(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else sys.argv[1:])
