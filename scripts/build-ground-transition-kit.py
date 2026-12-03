"""Rebuild the shared metric ground-transition FBX/LOD and photo-PBR kit without Unity."""

from __future__ import annotations

import argparse
import json
import shutil
from pathlib import Path

import asset_kit_batch as kit


REPO = Path(__file__).resolve().parents[1]
CATALOG = "nat_angular_gravel"
SURFACE = "ground_014_angular_gravel"
EDGE = SURFACE + "_edge"
ROCKFOOT = SURFACE + "_rockfoot"
SURFACE_ASSET = "Ground014"
SURFACE_RESOLUTION = "2K-JPG"
SCAN_ID = "rock_moss_set_01"
SOURCE = f"https://polyhaven.com/a/{SCAN_ID}"
VARIANTS = (
    {"name": "rockfoot_sparse", "seed": 18023, "role": "cluster", "lobes": (
        (-0.10, -0.02, 0.11, 0.09, 11, 0.017, 0.047),
        (0.10, 0.06, 0.12, 0.07, 10, 0.014, 0.042),
        (0.12, -0.08, 0.08, 0.04, 4, 0.014, 0.031),
    )},
    {"name": "rockfoot_dense", "seed": 41319, "role": "cluster", "lobes": (
        (-0.15, 0.02, 0.15, 0.10, 16, 0.021, 0.050),
        (0.07, 0.03, 0.17, 0.11, 17, 0.015, 0.045),
        (-0.01, -0.09, 0.14, 0.08, 9, 0.012, 0.035),
        (0.20, -0.07, 0.08, 0.05, 7, 0.010, 0.033),
    )},
    # Blender local -Y maps to the river-facing +Z of the installed bank asset.
    {"name": "cliff_foot_talus", "seed": 29331, "role": "cluster", "sizeBias": 0.72, "lobes": (
        (-0.96, -0.22, 0.45, 0.22, 12, 0.16, 0.38),
        (-0.25, -0.12, 0.53, 0.24, 14, 0.15, 0.36),
        (0.45, -0.23, 0.48, 0.24, 13, 0.14, 0.34),
        (1.00, -0.03, 0.37, 0.24, 9, 0.13, 0.31),
        (-0.55, -0.59, 0.48, 0.12, 8, 0.045, 0.13),
        (0.67, -0.56, 0.43, 0.11, 7, 0.040, 0.12),
    )},
)
MAPS = ("Color", "NormalGL", "Roughness", "AmbientOcclusion", "Displacement")


def write_surface(cache, texture_dir):
    source = kit.fetch_acg_material(cache, SURFACE_ASSET, SURFACE_RESOLUTION)
    stem = f"{SURFACE_ASSET}_{SURFACE_RESOLUTION}"
    texture_dir.mkdir(parents=True, exist_ok=True)
    files = []
    for kind in MAPS:
        filename = f"{SURFACE}_{kind}.jpg"
        shutil.copyfile(source / f"{stem}_{kind}.jpg", texture_dir / filename)
        files.append(filename)
    kit.write_texture_source(texture_dir, [{
        "files": files, "origin": "downloaded",
        "source": f"https://ambientcg.com/view?id={SURFACE_ASSET}",
        "license": "CC0-1.0", "author": "ambientCG", "retrieved": "2026-12-03", "tileMetres": 1.7,
        "notes": "Unmodified 2K-JPG surface photogrammetry maps; grey angular gravel in a sandy ground matrix.",
    }])


def write_transition_decals(texture_dir, decals_root):
    import numpy as np
    from PIL import Image, ImageFilter

    size = (kit.DECAL_RES, kit.DECAL_RES)
    source_color = Image.open(texture_dir / f"{SURFACE}_Color.jpg").convert("RGB").resize(size, Image.Resampling.LANCZOS)
    height = Image.open(texture_dir / f"{SURFACE}_Displacement.jpg").convert("L").resize(size, Image.Resampling.LANCZOS)
    normal = Image.open(texture_dir / f"{SURFACE}_NormalGL.jpg").convert("RGB").resize(size, Image.Resampling.LANCZOS)
    axis = np.linspace(-1.0, 1.0, kit.DECAL_RES, dtype=np.float32)
    x, y = np.meshgrid(axis, axis)
    detail = np.asarray(height, dtype=np.float32) / 255.0
    relief = np.asarray(height.filter(ImageFilter.GaussianBlur(8)), dtype=np.float32) / 255.0
    border = ramp((0.97 - np.maximum(abs(x), abs(y))) / 0.12)

    def lobes(footprints):
        return np.maximum.reduce([
            1.0 - ((x - cx) / rx) ** 2 - ((y - cy) / ry) ** 2
            for cx, cy, rx, ry in footprints
        ])

    # Separate deposits along the path; high-frequency height detail breaks up
    # the edges around individual grains while the intervening soil shows through.
    trail = lobes(((-0.57, -0.05, 0.30, 0.25), (-0.06, 0.12, 0.28, 0.19),
                  (0.48, -0.10, 0.34, 0.25), (0.70, 0.15, 0.18, 0.11)))
    trail_alpha = ramp((trail + 1.5 * (detail - relief)) / 0.85) * border * 0.83

    # A wider, dense bed near the rock base with a frayed perimeter. A near
    # opaque centre masks the old cobble albedo instead of tinting the cobbles.
    apron = lobes(((-0.26, -0.06, 0.74, 0.70), (0.24, 0.09, 0.74, 0.78),
                  (0.04, -0.33, 0.45, 0.57)))
    apron_alpha = ramp((apron + 1.8 * (detail - relief)) / 0.80) * border

    for name, opacity, rgb_scale, notes in (
        (EDGE, trail_alpha, (0.83, 0.73, 0.60),
         "Warm dry-soil grade; separated height-frayed footprints for a trail verge."),
        (ROCKFOOT, apron_alpha, (0.85, 0.76, 0.65),
         "Dense dry sand and angular grit in the interior, with a height-frayed footprint at the edge."),
    ):
        color = Image.fromarray(np.clip(np.asarray(source_color, dtype=np.float32) * rgb_scale, 0, 255)
                                .round().astype(np.uint8))
        alpha = Image.fromarray((opacity * 255).round().astype(np.uint8))
        color.putalpha(alpha)
        decal_dir = decals_root / name
        decal_dir.mkdir(parents=True, exist_ok=True)
        maps = {"Color": color, "Opacity": alpha}
        if name == EDGE:
            maps["NormalGL"] = normal
        files = [f"{name}_{kind}.png" for kind in maps]
        for image, file in zip(maps.values(), files):
            image.save(decal_dir / file, optimize=True)
        kit.write_texture_source(decal_dir, [{
            "files": files, "origin": "generated", "generator": "scripts/build-ground-transition-kit.py",
            "source": f"https://ambientcg.com/view?id={SURFACE_ASSET}",
            "license": "CC0-1.0", "author": "ambientCG", "retrieved": "2026-12-03", "tileMetres": 1.7,
            "notes": notes + f" DBuffer uses Color alpha and the shared {EDGE}_NormalGL.png.",
        }])
        kit.write_meta_tree(decal_dir)


def ramp(value):
    import numpy as np
    t = np.clip(value, 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def build(cache, blender, destination, scan):
    if scan is None:
        scan = kit.rock_source_dir(cache, {"id": SCAN_ID}) / f"{SCAN_ID}_{kit.ROCK_TEXTURE_RES}.gltf"
        if not scan.is_file():
            kit.fetch_rocks(cache, [{"id": SCAN_ID}])
    # Resolve bindings against the existing Track A4 files before redirecting
    # output helpers to the staging root.
    material = kit.granite_material_spec()
    slot = material["slot"]
    material_meta = REPO / "Assets/Art/Models/NAT/nat_granite_slab" / f"{slot}.mat.meta"
    guid = next(line.split()[1] for line in material_meta.read_text(encoding="utf-8").splitlines()
                if line.startswith("guid:"))
    models_rel = Path("Assets/Art/Models")
    model_dir = destination / models_rel / "NAT" / CATALOG
    texture_dir = destination / "Assets/Art/Textures/NAT" / SURFACE
    decals_root = destination / "Assets/Art/Textures/DEC"
    work = cache / "_work" / "ground-transition-kit"
    work.mkdir(parents=True, exist_ok=True)
    job = work / "ground-transition-job.json"
    job.write_text(json.dumps({"gltf": str(scan), "modelDir": str(model_dir), "slot": slot,
                               "catalog": CATALOG, "variants": VARIANTS}, indent=2), encoding="utf-8")
    kit.run_blender(blender, REPO / "scripts/blender/build_asset_kit_ground_transition.py", [str(job)])
    report = json.loads(job.with_name("ground-transition-build.json").read_text(encoding="utf-8"))
    kit.REPO = destination
    write_surface(cache, texture_dir)
    write_transition_decals(texture_dir, decals_root)
    kit.write_meta_tree(texture_dir)
    kit.write_meta_tree(model_dir)

    ledger = destination / models_rel / "model-source.json"
    baseline = ledger if ledger.is_file() else REPO / models_rel / "model-source.json"
    data = json.loads(baseline.read_text(encoding="utf-8"))
    rows = {}
    for variant in VARIANTS:
        detail = report[variant["name"]]
        meshes = [model_dir / lod["file"] for lod in detail["lods"]]
        part = {
            "name": variant["name"], "role": variant["role"],
            "asset": meshes[0].relative_to(destination).as_posix(),
            "lod1": meshes[1].relative_to(destination).as_posix(),
            "materials": [material], "source": SOURCE,
        }
        for i, (lod, fbx) in enumerate(zip(detail["lods"], meshes)):
            kit.write_natural_fbx_meta(fbx, {slot: guid})
            rel = fbx.relative_to(destination / models_rel).as_posix()
            rows[rel] = {
                "fbx": rel, "fbxSha256": kit.sha256(fbx), "triangles": lod["triangles"],
                "source": SOURCE, "license": "CC0-1.0",
                "converter": "scripts/build-ground-transition-kit.py (Blender 5.2)",
                "reference": (f"{detail['grainCount']} independently rotated and isotropically resized CC0 scan chips; "
                              f"long-axis source sizes {detail['grainSizeRangeM']} m before rotation, "
                              "XZ-centred nominal ground origin; bases buried by 18% of each chip's height. "
                              "Uses the Track A4 granite colour and original scan NormalGL/ARM, with preserved UVs."),
                **({"layoutPart": part} if i == 0 else {}),
            }
    data["files"] = [row for row in data["files"] if row["fbx"] not in rows] + list(rows.values())
    ledger.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"Ground transition kit: {len(rows)} FBX, five 2K textures and two 1K DBuffer decals; build report: {job.with_name('ground-transition-build.json')}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, default=kit.DEFAULT_CACHE)
    parser.add_argument("--blender", type=Path, default=kit.DEFAULT_BLENDER)
    parser.add_argument("--output-root", type=Path, default=REPO,
                        help="Optional staging root. Only generated assets and ledger are written here.")
    parser.add_argument("--scan", type=Path, help="Use an existing complete rock_moss_set_01 2K glTF download.")
    args = parser.parse_args()
    build(args.cache.resolve(), args.blender, args.output_root.resolve(),
          args.scan.resolve() if args.scan else None)


if __name__ == "__main__":
    main()
