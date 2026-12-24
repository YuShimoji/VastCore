"""Batch asset kit: fetch CC0 scans and decals, normalize them in Blender, write Unity .meta and source records.

One table (ROCKS, DECALS) drives the whole batch, so a new kit is a new row and a rerun. No Unity is launched.

    python scripts/asset_kit_batch.py fetch              # Poly Haven glTF 2K + ambientCG 1K-PNG into the source cache
    python scripts/asset_kit_batch.py fetch-plants       # approved 2K glTF plants and cache records only
    python scripts/asset_kit_batch.py meadow-plants      # offline VPR-011: ten selected plants only
    python scripts/asset_kit_batch.py forest-floor       # offline VFR-010: seven forest floor CC0 assets only
    python scripts/asset_kit_batch.py rocks              # Blender: real-scale pivot, LOD0/LOD1, original Poly Haven normals
    python scripts/asset_kit_batch.py ground-rocks       # Offline candidate FBX pairs and measured contact sheet outside Assets
    python scripts/asset_kit_batch.py rock-kit           # fetch and rebuild rock FBX, textures, source records and .meta only
    python scripts/asset_kit_batch.py decals             # ambientCG decals + Blender-baked generated decals (RGBA PBR)
    python scripts/asset_kit_batch.py meta               # Unity .meta and rock material bindings (DS-012 import defaults)
    python scripts/asset_kit_batch.py records            # model-source.json / texture-source.json rows
    python scripts/asset_kit_batch.py track-a2           # CC0 cliff, pebble and foliage pairs + layout parts
    python scripts/asset_kit_batch.py granite            # Track A-4: light grey granite slabs on scan UVs
    python scripts/asset_kit_batch.py conifers           # Track A-4: mature fir card trees and far stand clusters
    python scripts/asset_kit_batch.py all                # rebuild the original rock and decal kit

Sources stay outside git in --cache (default D:/AI-Runs/VastCore/asset-kit-sources). Assets are CC0 only.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import subprocess
import sys
import urllib.request
import uuid
import zipfile
from datetime import date
from pathlib import Path
from urllib.parse import unquote, urlsplit

REPO = Path(__file__).resolve().parents[1]
DEFAULT_BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")
DEFAULT_CACHE = Path("D:/AI-Runs/VastCore/asset-kit-sources")
ALPINE_SOURCES = Path("D:/AI-Runs/VastCore/environment-packages/AlpineRiver/vignette/source-assets")
USER_AGENT = "VastCore-asset-kit/1.0"
MODELS = REPO / "Assets/Art/Models"
TEXTURES = REPO / "Assets/Art/Textures"
RETRIEVED = "2026-12-01"

# VPR-008. Keep this opt-in and independent of the rock and decal batches.
PLANTS = (
    "grass_medium_01", "grass_medium_02", "grass_bermuda_01", "dandelion_01",
    "celandine_01", "weed_plant_02", "nettle_plant", "shrub_01",
    "shrub_02", "shrub_03", "shrub_04", "tree_small_02",
)
PLANT_USER_AGENT = "AssetDownloader/1.0"

# Natural rock scan kit. Every row is a Poly Haven CC0 photogrammetry scan.
# catalog: Assets/Art/Models/NAT/<catalog>/<catalog>__<variant>_lod0.fbx
# lod0: LOD0 triangle target (DS-011 3.3), lod1: LOD1 share of LOD0, pivot: share of height above the lowest point
# role: what the module is for in a vignette.
ROCKS = [
    {"id": "rock_face_02", "catalog": "nat_scan_cliff_face", "variant": "mossy_layered_face", "lod0": 14000,
     "lod1": 0.3, "pivot": 0.0, "role": "mossy layered rock face module, 2.7 x 2.5 m (cliff band, river cut)"},
    {"id": "mountainside", "catalog": "nat_scan_cliff_face", "variant": "mountainside_buttress", "lod0": 15000,
     "lod1": 0.3, "pivot": 0.0, "role": "tall layered cliff buttress, 10.2 x 10.5 m (sea cliff, backdrop face)",
     "local": ALPINE_SOURCES / "mountainside"},
    {"id": "namaqualand_cliff_01", "catalog": "nat_scan_outcrop", "variant": "granite_tor_outcrop", "lod0": 15000,
     "lod1": 0.3, "pivot": 0.0, "role": "granite tor on bedrock, 8.3 x 5.0 m (outcrop, headland top)"},
    {"id": "coast_rocks_05", "catalog": "nat_scan_coast_rock", "variant": "wave_cut_shore_rock", "lod0": 12000,
     "lod1": 0.3, "pivot": 0.12, "role": "low shore rock on a wave-cut platform, 4.0 x 1.3 m"},
    {"id": "namaqualand_boulder_04", "catalog": "nat_scan_boulder", "variant": "lichen_granite_boulder",
     "lod0": 8000, "lod1": 0.3, "pivot": 0.15, "role": "lichen-covered granite boulder, 2.5 x 1.9 m"},
    {"id": "boulder_01", "catalog": "nat_scan_boulder", "variant": "craggy_weathered_boulder", "lod0": 8000,
     "lod1": 0.3, "pivot": 0.15, "role": "craggy weathered boulder, 1.8 x 1.0 m",
     "local": ALPINE_SOURCES / "boulder_01"},
    {"id": "rock_moss_set_02", "catalog": "nat_scan_boulder", "variant": "mossy_rock_group", "lod0": 12000,
     "lod1": 0.3, "pivot": 0.12, "role": "six mossy rocks spread over 8.3 x 3.4 m (forest floor, stream bank)"},
    {"id": "rock_moss_set_01", "catalog": "nat_scan_boulder", "variant": "angular_rock_slab",
     "object": "rock_moss_set_01_rock06", "lod0": 9000, "lod1": 0.3, "pivot": 0.0, "layoutRole": "landmark",
     "role": "individual forest rock with an inclined planar face and a sharp ridge (foreground bank)"},
    {"id": "rock_moss_set_01", "catalog": "nat_scan_boulder", "variant": "low_waterline_slab",
     "object": "rock_moss_set_01_rock03", "lod0": 5000, "lod1": 0.3, "pivot": 0.0, "layoutRole": "cover",
     "role": "individual low slab with a broad top (shallow water, partially buried)"},
    {"id": "coastal_cliff_02", "catalog": "nat_scan_cliff_face", "variant": "jointed_rock_wall",
     "lod0": 24000, "lod1": 0.4, "pivot": 0.0, "layoutRole": "landmark",
     "role": "continuous grey rock face with stepped blocks and deep vertical joints (right bank, open ends)"},
]
ROCK_TEXTURE_RES = "2k"

# Track A2 is independently reproducible without rebuilding the first scan/decal kit.
# Cliffs use an upright, metric salvage scan and a 26 m cut of the 92 m coastal scan.
NATURAL_KIT = (
    {"id": "rock_face_01", "kind": "cliff", "catalog": "nat_scan_cliff_face", "variant": "upright_sedimentary_wall",
     "budgets": (16000, 6000), "localModel": "rock_face_01/RockFace_Upright.fbx", "role": "landmark",
     "reference": "Dario Barresi scan; reuse the AlpineRiver upright transform, no additional scale."},
    {"id": "coastal_cliff_01", "kind": "cliff", "catalog": "nat_scan_cliff_face", "variant": "continuous_coastal_wall",
     "budgets": (24000, 10000), "cropX": (-19, 7), "role": "landmark",
     "reference": "Metric section of the coastal photogrammetry scan. Hide the two open ends in adjoining terrain."},
    {"id": "dry_river_pebbles", "kind": "pebbles", "catalog": "nat_river_pebble_patch", "variant": "dry_trail_pebbles",
     "budgets": (12000, 4800), "footprint": (2.0, 2.0), "reliefM": 0.105, "role": "cover",
     "reference": "Photo displacement at source texel scale; tapered perimeter; place on the path surface."},
    {"id": "ganges_river_pebbles", "kind": "pebbles", "catalog": "nat_river_pebble_patch", "variant": "waterline_cobbles",
     "budgets": (12000, 4800), "footprint": (2.2, 2.2), "reliefM": 0.13, "role": "cover",
     "reference": "Photo displacement at source texel scale; tapered perimeter; place on the bank surface."},
    {"id": "fir_sapling_medium", "kind": "plant", "catalog": "nat_riparian_fir", "variant": "alpine_fir",
     "budgets": (19016, 8000), "heightM": 8.8, "role": "context",
     "reference": "Poly Haven variant A, from the normalized AlpineFir FBX; restored uniformly to its approx. 8.8 m source height."},
    {"id": "searsia_lucida", "kind": "plant", "catalog": "nat_coastal_shrub", "variant": "low_searsia",
     "budgets": (14000, 5700), "object": "searsia_lucida_e_LOD0", "role": "cover",
     "reference": "Poly Haven variant E, a low woody shrub for sheltered coastal banks, at source scale."},
)

# The source node names are also the variant keys, minus the source LOD suffix.
# Never include these in a fetch, track-a2 or all run.
MEADOW_PLANTS = (
    ("dandelion_01", "cde", "nat_meadow_forb", (700, 250), "_LOD0"),
    ("celandine_01", "abe", "nat_meadow_forb", (700, 250), "_LOD0"),
    ("shrub_02", "abcd", "nat_meadow_leafy_shrub", (6000, 2000), ""),
)

# VFR-010: approved Poly Haven CC0 2K glTF forest floor kit (2026-12-23).
# Offline only; never included in fetch, track-a2 or all.
# Tuple: (asset_id, letters, catalog, lod_budgets, suffix, cutout, mode)
FOREST_FLOOR = (
    ("fern_02", "abcd", "nat_forest_fern", (960, 320, 96), "", True, "variants"),
    ("moss_01", "abc", "nat_forest_moss", (900, 320, 100), "", True, "moss_cluster"),
    ("tree_stump_01", "", "nat_forest_stump", (3600, 1400, 450), "", False, "single"),
    ("dead_tree_trunk", "", "nat_forest_dead_trunk", (4000, 1600, 500), "", False, "single"),
    ("dry_branches_medium_01", "abc", "nat_forest_dry_branches", (1600, 600, 200), "", False, "variants"),
    ("bark_debris_01", "abcd", "nat_forest_bark_debris", (900, 320, 140), "", False, "variants"),
    ("root_cluster_01", "", "nat_forest_root_cluster", (6500, 2500, 750), "", False, "single"),
)

# Track A-4 light grey granite: the rock_moss_set_01 scan shapes (angular joints, planar breaks) keep their geometry,
# UVs, OpenGL normal map and ARM; only the albedo is rebaked from the ambientCG Rock046L granite/lichen photo,
# box-projected at its published 2.0 m tile and multiplied by the scan's own luminance detail.
GRANITE = {
    "source": "rock_moss_set_01", "surface": "rock_moss_set_01_granite", "catalog": "nat_granite_slab",
    "photo": "Rock046L", "tileM": 2.0, "gain": 1.0, "mossAmount": 0.35,
    "variants": [
        {"variant": "granite_lichen_slab", "object": "rock_moss_set_01_rock06", "lod0": 9000, "layoutRole": "landmark",
         "role": "light grey granite slab with an inclined planar break, sharp ridge and white lichen (foreground bank)"},
        {"variant": "granite_waterline_slab", "object": "rock_moss_set_01_rock03", "lod0": 5000, "layoutRole": "cover",
         "role": "low light grey granite slab with a broad top (shallow water, partially buried)"},
        {"variant": "granite_flat_block", "object": "rock_moss_set_01_rock05", "lod0": 10000, "layoutRole": "landmark",
         "role": "flat-topped light grey granite block with jointed sides (bank edge, path side)"},
    ],
}

# Track A-4 mature conifers (TD-020): Poly Haven fir_tree_01, three modelled firs at their source size (isotropic
# scale 1.0). Foliage becomes branch-spray cards rendered from the real twig geometry; trunk and wood keep their UVs.
# lods: branch sector height dz and arc width (m), cards per branch (rolled around its axis), card segments along
# the branch, trunk / wood triangle budgets (decimated thin branch wood collapses into slabs, so cards carry it).
# Clusters place coarse-card firs (x, y, yaw) into one mesh for the 80-250 m wooded slopes.
CONIFERS = {
    "id": "fir_tree_01", "catalog": "nat_alpine_conifer", "atlasTree": "a", "tilePx": 256,
    "twigAlpha": False, "cardTint": (0.80, 0.84, 0.78),
    "trees": {
        "a": {"object": "fir_tree_01_a_LOD0", "variant": "mature_fir_a",
              "role": "mature fir, 18.9 m, dense layered crown (foreground framing, bank stands)"},
        "b": {"object": "fir_tree_01_b_LOD0", "variant": "fir_b",
              "role": "mid-size fir, 14.0 m at scale 1.0, narrow crown (stand filler, stand edge in front of mature_fir_a, cliff crest; accepted as mid-size, the 18-26 m class is mature_fir_a)"},
        "c": {"object": "fir_tree_01_c_LOD0", "variant": "fir_c",
              "role": "mid-size fir, 14.4 m at scale 1.0, open crown (stand edge in front of mature_fir_a, cliff crest; accepted as mid-size, the 18-26 m class is mature_fir_a)"},
    },
    "lods": [
        {"dz": 0.38, "arc": 0.8, "planes": 3, "segments": 3, "trunk": 2400, "wood": 0},
        {"dz": 0.6, "arc": 1.3, "planes": 2, "segments": 1, "trunk": 500, "wood": 0},
    ],
    "cluster": [{"dz": 0.75, "arc": 1.5, "planes": 1, "segments": 2, "trunk": 40},
                {"dz": 1.2, "arc": 2.2, "planes": 1, "segments": 1, "trunk": 12}],
    "clusters": [
        {"variant": "far_fir_stand_9", "role": "nine firs on a 22 x 18 m patch (wooded slope 80-250 m)",
         "members": [["a", 0, 0, 0], ["b", 5.2, 2.1, 70], ["c", -4.6, 3.0, 140], ["a", 1.5, 7.4, 210],
                     ["b", -6.8, -3.4, 280], ["c", 6.6, -4.2, 30], ["b", -1.8, -6.9, 100], ["a", -8.4, 7.9, 320],
                     ["c", 9.4, 6.5, 250]]},
        {"variant": "far_fir_ridge_14", "role": "fourteen firs in a 40 x 12 m band (ridge line, valley side 80-250 m)",
         "members": [[k, x, y, yaw] for k, x, y, yaw in (
             ("a", -18.5, 0.5, 10), ("b", -14.6, 3.6, 95), ("c", -11.2, -1.8, 170), ("a", -7.4, 2.7, 250),
             ("b", -3.9, -2.9, 330), ("a", 0.0, 1.2, 45), ("c", 3.6, 4.4, 120), ("b", 6.8, -1.5, 200),
             ("a", 10.6, 2.0, 290), ("c", 13.9, -2.6, 15), ("b", 17.4, 1.7, 160), ("c", -16.2, -4.8, 220),
             ("b", 2.0, -5.3, 300), ("a", 19.6, -4.4, 75))]},
    ],
}

# Urban weathering decal kit (URP DBuffer decals). Each set folder lives in Assets/Art/Textures/DEC/<set>/.
# kind "acg": ambientCG CC0 decal, "baked": generated by scripts/blender/bake_asset_kit_decals.py.
DECALS = [
    {"set": "asphalt_crack_patch", "items": [
        {"name": "asphalt_damage_crack", "kind": "acg", "id": "AsphaltDamage001", "size": [1.2, 1.2]},
        {"name": "asphalt_sealed_patch", "kind": "baked", "size": [2.0, 1.0], "px": [2048, 1024]},
    ]},
    {"set": "lane_tire_oil", "items": [
        {"name": "tire_skid_marks", "kind": "baked", "size": [4.0, 2.0], "px": [2048, 1024]},
        {"name": "oil_drip_stain", "kind": "baked", "size": [1.2, 1.2], "px": [1024, 1024]},
    ]},
    {"set": "wall_rain_streaks", "items": [
        {"name": "wall_rain_streaks", "kind": "acg", "id": "Leaking004", "size": [2.0, 1.0]},
        {"name": "wall_leak_runoff", "kind": "acg", "id": "Leaking006", "size": [0.5, 2.0]},
        {"name": "foundation_damp_band", "kind": "baked", "size": [2.0, 1.0], "px": [2048, 1024],
         "tilesX": True},
    ]},
    {"set": "manhole_drain", "items": [
        {"name": "manhole_cover_cast", "kind": "acg", "id": "ManholeCover005", "size": [0.8, 0.8]},
        {"name": "manhole_cover_rusted", "kind": "acg", "id": "ManholeCover009", "size": [0.8, 0.8]},
        {"name": "gully_drain_grate", "kind": "baked", "size": [0.6, 0.45], "px": [1024, 1024]},
    ]},
]
DECAL_RES = 1024
TILING_DECAL_PREFIXES = tuple(item["name"] + "_" for group in DECALS for item in group["items"] if item.get("tilesX"))


def fetch_url(url: str, dest: Path, *, user_agent: str = USER_AGENT) -> None:
    if dest.is_file() and dest.stat().st_size > 0:
        return
    dest.parent.mkdir(parents=True, exist_ok=True)
    request = urllib.request.Request(url, headers={"User-Agent": user_agent})
    tmp = dest.with_suffix(dest.suffix + ".part")
    with urllib.request.urlopen(request, timeout=300) as response, open(tmp, "wb") as out:
        shutil.copyfileobj(response, out)
    tmp.replace(dest)
    print(f"  fetched {dest.name} ({dest.stat().st_size / 1e6:.1f} MB)")


def fetch_json(url: str, *, user_agent: str = USER_AGENT) -> dict:
    request = urllib.request.Request(url, headers={"User-Agent": user_agent})
    with urllib.request.urlopen(request, timeout=120) as response:
        return json.loads(response.read().decode("utf-8"))


def rock_source_dir(cache: Path, rock: dict) -> Path:
    return cache / "polyhaven" / rock["id"]


def rock_texture(folder: Path, asset_id: str, kind: str) -> Path:
    return folder / f"{asset_id}_{kind}_{ROCK_TEXTURE_RES}.jpg"


def rock_work_dir(cache: Path, rock: dict) -> Path:
    root = cache / "_work" / rock["id"]
    return root / rock["variant"] if "object" in rock else root


def rock_fbx(rock: dict, lod: int) -> Path:
    catalog = rock["catalog"]
    return MODELS / "NAT" / catalog / f"{catalog}__{rock['variant']}_lod{lod}.fbx"


def fetch_rocks(cache: Path, selected: list[dict]) -> None:
    for rock in {rock["id"]: rock for rock in selected}.values():
        folder = rock_source_dir(cache, rock)
        local = rock.get("local")
        files = fetch_json(f"https://api.polyhaven.com/files/{rock['id']}")
        gltf = files["gltf"][ROCK_TEXTURE_RES]["gltf"]
        print(f"[polyhaven] {rock['id']}")
        fetch_url(gltf["url"], folder / Path(gltf["url"]).name)
        for rel, item in gltf["include"].items():
            # Reuse the AlpineRiver download for the geometry and any texture already at this resolution.
            reused = local / rel if local else None
            target = folder / rel
            if reused and reused.is_file() and not target.is_file():
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(reused, target)
                print(f"  reused {rel} from {local}")
                continue
            fetch_url(item["url"], target)
        # Some glTF packages have a roughness map only. Poly Haven publishes the packed AO/roughness separately.
        arm = files.get("arm", {}).get(ROCK_TEXTURE_RES, {}).get("jpg")
        if arm:
            fetch_url(arm["url"], rock_texture(folder / "textures", rock["id"], "arm"))


def fetch_plants(cache: Path) -> None:
    if cache.resolve().is_relative_to(REPO):
        raise ValueError("Plant sources must stay outside the repository")
    for asset_id in PLANTS:
        folder = cache / "polyhaven" / asset_id
        files = fetch_json(f"https://api.polyhaven.com/files/{asset_id}", user_agent=PLANT_USER_AGENT)
        gltf = files["gltf"]["2k"]["gltf"]
        rows = []

        def download(rel: str, item: dict) -> Path:
            path = folder / rel
            url = urlsplit(item["url"])
            if (url.scheme != "https" or not (url.hostname or "").endswith((".polyhaven.org", ".polyhaven.com"))
                    or not path.resolve().is_relative_to(folder.resolve()) or ":" in rel):
                raise ValueError(f"Unexpected Poly Haven file: {rel} {item['url']}")
            fetch_url(item["url"], path, user_agent=PLANT_USER_AGENT)
            size = path.stat().st_size
            if not size or size != item["size"]:
                raise ValueError(f"Unexpected file size: {path}")
            if item.get("md5") and hashlib.md5(path.read_bytes()).hexdigest() != item["md5"]:
                raise ValueError(f"Poly Haven checksum mismatch: {path}")
            rows.append({"file": rel, "url": item["url"], "sha256": sha256(path), "bytes": size})
            return path

        model = download(f"{asset_id}_2k.gltf", gltf)
        doc = json.loads(model.read_text(encoding="utf-8"))
        if not doc.get("buffers") or any(not buf.get("uri") for buf in doc["buffers"]):
            raise ValueError(f"{asset_id}: missing glTF buffer URI")
        if not doc.get("images") or any(not img.get("uri") and "bufferView" not in img for img in doc["images"]):
            raise ValueError(f"{asset_id}: missing glTF image")
        refs = {unquote(entry["uri"]) for group in ("buffers", "images") for entry in doc[group]
                if "uri" in entry and not entry["uri"].startswith("data:")}
        for rel in sorted(refs):
            if rel not in gltf["include"]:
                raise ValueError(f"{asset_id}: missing Poly Haven reference: {rel}")
            download(rel, gltf["include"][rel])

        total = sum(row["bytes"] for row in rows)
        record = {"source": f"https://polyhaven.com/a/{asset_id}", "license": "CC0-1.0",
                  "retrieved": date.fromtimestamp(model.stat().st_mtime).isoformat(),
                  "bytes": total, "files": rows}
        ledger = folder / "model-source.json"
        tmp = ledger.with_suffix(".json.part")
        tmp.write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
        tmp.replace(ledger)
        print(f"[polyhaven] {asset_id}: {len(rows)} files, {total} bytes, missing=0, {ledger}")


def fetch_decals(cache: Path) -> None:
    for group in DECALS:
        for item in group["items"]:
            if item["kind"] != "acg":
                continue
            zip_path = cache / "ambientcg" / f"{item['id']}_1K-PNG.zip"
            print(f"[ambientcg] {item['id']}")
            fetch_url(f"https://ambientcg.com/get?file={item['id']}_1K-PNG.zip", zip_path)
            out = zip_path.with_suffix("")
            if not out.is_dir():
                with zipfile.ZipFile(zip_path) as archive:
                    for member in archive.namelist():
                        # Flat archives only; refuse paths that climb out of the folder.
                        if member.startswith(("/", "\\")) or ".." in Path(member).parts:
                            raise ValueError(f"unsafe path in {zip_path}: {member}")
                    archive.extractall(out)


def run_blender(blender: Path, script: Path, args: list[str]) -> None:
    cmd = [str(blender), "-b", "--factory-startup", "--python-exit-code", "1", "--python", str(script), "--", *args]
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    log = [line for line in proc.stdout.splitlines() if line.startswith(("KIT", "Error", "Traceback"))]
    print("\n".join(log))
    if proc.returncode != 0:
        print(proc.stderr[-3000:], file=sys.stderr)
        raise SystemExit(f"Blender failed: {script.name} {args}")


def rocks(cache: Path, blender: Path, selected: list[dict]) -> None:
    worker = REPO / "scripts/blender/build_asset_kit_rocks.py"
    finished_textures = set()
    for rock in selected:
        asset_id = rock["id"]
        folder = rock_source_dir(cache, rock)
        gltf = folder / f"{asset_id}_{ROCK_TEXTURE_RES}.gltf"
        textures = folder / "textures"
        has_arm = rock_texture(textures, asset_id, "arm").is_file()
        surface = "arm" if has_arm or "object" in rock else "rough"
        for path in (gltf, *(rock_texture(textures, asset_id, kind) for kind in ("diff", "nor_gl", surface))):
            if not path.is_file():
                raise FileNotFoundError(f"Missing Poly Haven source: {path}")
        work = rock_work_dir(cache, rock)
        job = dict(rock)
        job.pop("local", None)
        job.update({
            "gltf": str(gltf),
            "modelDir": str(rock_fbx(rock, 0).parent),
            "res": ROCK_TEXTURE_RES,
            "work": str(work),
            "bakeAO": not has_arm,
        })
        work.mkdir(parents=True, exist_ok=True)
        job_path = work / "job.json"
        job_path.write_text(json.dumps(job, indent=2), encoding="utf-8")
        print(f"[rocks] {asset_id}: {rock['variant']}")
        run_blender(blender, worker, [str(job_path)])
        if asset_id not in finished_textures:
            finish_rock_textures(asset_id, textures, cache / "_work" / asset_id)
            finished_textures.add(asset_id)


def finish_rock_textures(rid: str, source: Path, work: Path) -> None:
    """Keep the scan's diffuse and OpenGL normal JPEGs intact and complete the PBR set."""
    from PIL import Image

    res = ROCK_TEXTURE_RES
    out = TEXTURES / "NAT" / rid
    out.mkdir(parents=True, exist_ok=True)
    origins = {}

    for kind in ("diff", "nor_gl"):
        original = rock_texture(source, rid, kind)
        shutil.copy2(original, out / original.name)
        origins[original.name] = "downloaded"
    arm = rock_texture(source, rid, "arm")
    if arm.is_file():
        shutil.copy2(arm, out / f"{rid}_arm_{res}.jpg")
        origins[f"{rid}_arm_{res}.jpg"] = "downloaded"
        r, g, _ = Image.open(arm).convert("RGB").split()
        g.save(out / f"{rid}_rough_{res}.jpg", quality=95)
        r.save(out / f"{rid}_ao_{res}.jpg", quality=95)
        origins[f"{rid}_rough_{res}.jpg"] = "split-arm"
        origins[f"{rid}_ao_{res}.jpg"] = "split-arm"
    else:
        rough_source = rock_texture(source, rid, "rough")
        rough = Image.open(rough_source).convert("L")
        ao = Image.open(work / "ao.png").convert("L")
        if ao.size != rough.size:
            ao = ao.resize(rough.size, Image.Resampling.LANCZOS)
        shutil.copy2(rough_source, out / rough_source.name)
        origins[f"{rid}_rough_{res}.jpg"] = "downloaded"
        ao.save(out / f"{rid}_ao_{res}.jpg", quality=95)
        origins[f"{rid}_ao_{res}.jpg"] = "baked-ao"
        Image.merge("RGB", (ao, rough, Image.new("L", rough.size, 0))).save(out / f"{rid}_arm_{res}.jpg", quality=95)
        origins[f"{rid}_arm_{res}.jpg"] = "packed-arm"
    (work / "texture-origins.json").write_text(json.dumps(origins, indent=2), encoding="utf-8")
    print(f"  textures -> {out.relative_to(REPO).as_posix()} ({len(origins)} maps)")


def decals(cache: Path, blender: Path) -> None:
    from PIL import Image

    baked = []
    work = cache / "_work" / "decals"
    for group in DECALS:
        out_dir = TEXTURES / "DEC" / group["set"]
        out_dir.mkdir(parents=True, exist_ok=True)
        for item in group["items"]:
            if item["kind"] == "baked":
                baked.append({"name": item["name"], "dir": str(out_dir), "size": item["size"], "px": item["px"],
                              "work": str(work)})
                continue
            src = cache / "ambientcg" / f"{item['id']}_1K-PNG"
            write_acg_decal(Image, src, item, out_dir)
    if baked:
        job_path = cache / "_work" / "decals.json"
        job_path.parent.mkdir(parents=True, exist_ok=True)
        job_path.write_text(json.dumps(baked, indent=2), encoding="utf-8")
        run_blender(blender, REPO / "scripts/blender/bake_asset_kit_decals.py", [str(job_path)])
        for job in baked:
            pack_baked_decal(Image, work, job)


def pack_baked_decal(Image, work: Path, job: dict) -> None:
    name, out_dir = job["name"], Path(job["dir"])
    color = Image.open(work / f"{name}__color.png").convert("RGB")
    alpha = Image.open(work / f"{name}__alpha.png").convert("L")
    rgba = color.copy()
    rgba.putalpha(alpha)
    rgba.save(out_dir / f"{name}_Color.png", optimize=True)
    alpha.save(out_dir / f"{name}_Opacity.png", optimize=True)
    Image.open(work / f"{name}__normal.png").convert("RGB").save(out_dir / f"{name}_NormalGL.png", optimize=True)
    Image.open(work / f"{name}__rough.png").convert("L").save(out_dir / f"{name}_Roughness.png", optimize=True)
    cavity_ao(Image.open(work / f"{name}__height.png")).save(out_dir / f"{name}_AmbientOcclusion.png", optimize=True)
    print(f"[decal] {name} <- Cycles bake")


def find_map(src: Path, *suffixes: str) -> Path | None:
    for suffix in suffixes:
        hit = next(iter(sorted(src.glob(f"*_{suffix}.png"))), None)
        if hit:
            return hit
    return None


def to_gray8(image):
    """8-bit gray from any PIL mode; 16-bit heights (I;16) are scaled, not clipped to white."""
    if image.mode in ("I;16", "I;16B", "I;16L", "I"):
        return image.convert("I").point(lambda v: v * (1 / 256)).convert("L")
    return image.convert("L")


def cavity_ao(height, strength: float = 1.6, floor: int = 140):
    """Ambient occlusion from a height map: how far each texel sits below its blurred surroundings.

    A decal only darkens what it adds, so the result never drops under `floor` (0.55)."""
    from PIL import ImageChops, ImageFilter

    h = to_gray8(height)
    wide = h.filter(ImageFilter.GaussianBlur(radius=max(2, max(h.size) // 96)))
    below = ImageChops.subtract(wide, h)
    return below.point(lambda v: max(floor, 255 - int(v * strength)))


def write_acg_decal(Image, src: Path, item: dict, out_dir: Path) -> None:
    name = item["name"]
    color_path = find_map(src, "Color")
    opacity_path = find_map(src, "Opacity")
    normal_path = find_map(src, "NormalGL")
    rough_path = find_map(src, "Roughness")
    height_path = find_map(src, "Displacement")
    ao_path = find_map(src, "AmbientOcclusion")
    if not (color_path and opacity_path and normal_path):
        raise SystemExit(f"{item['id']}: decal needs Color, Opacity and NormalGL maps in {src}")
    color = Image.open(color_path).convert("RGB")
    # Keep the published aspect (Leaking004 is 2:1, Leaking006 1:4); only shrink the long side to DECAL_RES.
    shrink = min(1.0, DECAL_RES / max(color.size))
    size = (int(color.width * shrink), int(color.height * shrink))
    opacity = Image.open(opacity_path).convert("L")
    if color.size != opacity.size:
        opacity = opacity.resize(color.size, Image.Resampling.LANCZOS)
    rgba = color.copy()
    rgba.putalpha(opacity)
    rgba.resize(size, Image.Resampling.LANCZOS).save(out_dir / f"{name}_Color.png", optimize=True)
    opacity.resize(size, Image.Resampling.LANCZOS).save(out_dir / f"{name}_Opacity.png", optimize=True)
    Image.open(normal_path).convert("RGB").resize(size, Image.Resampling.LANCZOS).save(
        out_dir / f"{name}_NormalGL.png", optimize=True)
    if rough_path:
        rough = Image.open(rough_path).convert("L")
    else:
        rough = Image.new("L", color.size, 200)
    rough.resize(size, Image.Resampling.LANCZOS).save(out_dir / f"{name}_Roughness.png", optimize=True)
    if ao_path:
        ao = Image.open(ao_path).convert("L")
    elif height_path:
        ao = cavity_ao(Image.open(height_path))
    else:
        ao = Image.new("L", color.size, 255)
    ao.resize(size, Image.Resampling.LANCZOS).save(out_dir / f"{name}_AmbientOcclusion.png", optimize=True)
    metal_path = find_map(src, "Metalness")
    if metal_path:
        to_gray8(Image.open(metal_path)).resize(size, Image.Resampling.LANCZOS).save(
            out_dir / f"{name}_Metallic.png", optimize=True)
    print(f"[decal] {name} <- {item['id']}")


# ---- Unity .meta without Unity -------------------------------------------------------------------------------------

def new_guid(seed: str) -> str:
    # Stable per path so a rerun on another machine writes the same GUID.
    return uuid.uuid5(uuid.NAMESPACE_URL, "vastcore-asset-kit:" + seed).hex


KIND_TOKENS = [
    ("normal", ("normalgl", "normal", "nor", "norgl")),
    ("height", ("displacement", "disp", "height", "bump")),
    ("data", ("roughness", "rough", "ambientocclusion", "ao", "occlusion", "arm", "metallic", "opacity", "alpha", "mask")),
    ("color", ("color", "colour", "diff", "diffuse", "albedo", "basecolor", "col")),
]


def texture_kind(name: str) -> str:
    tokens = [t.lower() for t in Path(name).stem.replace("-", "_").split("_")]
    for kind, words in KIND_TOKENS:
        if any(t in words for t in tokens):
            return kind
    return "color"


def texture_meta(guid: str, kind: str, has_alpha: bool, clamp: bool = False) -> str:
    srgb = 1 if kind == "color" else 0
    texture_type = 1 if kind == "normal" else 0
    compression = 2 if kind in ("color", "normal") else 1  # CompressedHQ for color/normal, Compressed for data
    alpha_transparency = 1 if (kind == "color" and has_alpha) else 0
    alpha_usage = 1 if has_alpha else 0
    wrap = 1 if clamp else 0
    return f"""fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: {srgb}
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 1
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 4
    mipBias: 0
    wrapU: {wrap}
    wrapV: {wrap}
    wrapW: 0
  nPOTScale: 1
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: 100
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: {alpha_usage}
  alphaIsTransparency: {alpha_transparency}
  spriteTessellationDetail: -1
  textureType: {texture_type}
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: {compression}
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData:
    physicsShape: []
    bones: []
    spriteID:
    internalID: 0
    vertices: []
    indices:
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {{}}
  mipmapLimitGroupName:
  pSDRemoveMatte: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"""


FOLDER_META = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""

TEXT_META = """fileFormatVersion: 2
guid: {guid}
TextScriptImporter:
  externalObjects: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""

# The FBX importer block is copied from an existing DS-011 model so new files import like the rest of the catalog.
FBX_META_TEMPLATE = MODELS / "NAT/nat_grassland_outcrop/nat_grassland_outcrop__moss_capped_boulder_lod0.fbx.meta"


def png_has_alpha(path: Path) -> bool:
    if path.suffix.lower() != ".png":
        return False
    from PIL import Image

    with Image.open(path) as im:
        return im.mode in ("RGBA", "LA") or "transparency" in im.info


def write_meta_tree(root: Path) -> int:
    written = 0
    rel_root = root.relative_to(REPO).as_posix()
    paths = [root, *sorted(root.rglob("*"))]
    # Every parent folder below Assets/ needs its .meta too.
    parent = root.parent
    while parent != REPO / "Assets" and REPO / "Assets" in parent.parents:
        paths.insert(0, parent)
        parent = parent.parent
    template = FBX_META_TEMPLATE.read_text(encoding="utf-8")
    for path in paths:
        if path.suffix == ".meta" or path.name.startswith(("_", ".")):
            continue
        meta = path.with_name(path.name + ".meta")
        if meta.exists():
            continue
        rel = path.relative_to(REPO).as_posix()
        guid = new_guid(rel)
        if path.is_dir():
            text = FOLDER_META.format(guid=guid)
        elif path.suffix.lower() in (".png", ".jpg", ".jpeg"):
            # Decals clamp so mips do not bleed the opposite edge in; a decal that tiles along X keeps Repeat.
            clamp = "/Textures/DEC/" in rel and not path.name.startswith(TILING_DECAL_PREFIXES)
            text = texture_meta(guid, texture_kind(path.name), png_has_alpha(path), clamp)
        elif path.suffix.lower() == ".fbx":
            lines = template.splitlines(keepends=True)
            text = "".join(f"guid: {guid}\n" if line.startswith("guid:") else line for line in lines)
        elif path.suffix.lower() == ".json":
            text = TEXT_META.format(guid=guid)
        else:
            continue
        meta.write_text(text, encoding="utf-8", newline="\n")
        written += 1
    print(f"[meta] {written} new .meta under {rel_root}")
    return written


def rock_material(rock: dict) -> dict:
    asset_id = rock["id"]
    folder = (TEXTURES / "NAT" / asset_id).relative_to(REPO)
    return {
        "slot": "DS011_Baked_" + asset_id,
        "color": rock_texture(folder, asset_id, "diff").as_posix(),
        "normal": rock_texture(folder, asset_id, "nor_gl").as_posix(),
        "roughness": rock_texture(folder, asset_id, "arm").as_posix(),
        "packed": True,
    }


def rock_meta(selected: list[dict]) -> None:
    roots = {rock_fbx(rock, 0).parent for rock in selected}
    roots |= {TEXTURES / "NAT" / rock["id"] for rock in selected}
    for root in sorted(roots):
        if root.exists():
            write_meta_tree(root)

    for rock in selected:
        if "layoutRole" not in rock or not rock_fbx(rock, 0).is_file():
            continue
        material = rock_material(rock)
        guid = write_natural_material(rock_fbx(rock, 0).parent, material)
        for i in range(2):
            write_natural_fbx_meta(rock_fbx(rock, i), {material["slot"]: guid})


# ---- Source records ------------------------------------------------------------------------------------------------

def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def rock_records(cache: Path, selected: list[dict]) -> None:
    origins_by_id = {}
    for asset_id in dict.fromkeys(rock["id"] for rock in selected):
        origins_path = cache / "_work" / asset_id / "texture-origins.json"
        origins = json.loads(origins_path.read_text(encoding="utf-8"))
        normal = rock_texture(Path(), asset_id, "nor_gl").name
        if origins.get(normal) != "downloaded":
            raise ValueError(f"{asset_id} needs a rebuild with rock-kit to restore its source normal")
        origins_by_id[asset_id] = origins

    model_source = MODELS / "model-source.json"
    data = json.loads(model_source.read_text(encoding="utf-8"))
    updates = {}
    for rock in selected:
        report = rock_work_dir(cache, rock) / "build-report.json"
        built = json.loads(report.read_text(encoding="utf-8"))
        source = f"https://polyhaven.com/a/{rock['id']}"
        for i, lod in enumerate(built["lods"]):
            rel = f"NAT/{rock['catalog']}/{lod['file']}"
            row = {
                "fbx": rel,
                "fbxSha256": sha256(MODELS / rel),
                "triangles": lod["triangles"],
                "source": source,
                "license": "CC0-1.0",
                "converter": "scripts/blender/build_asset_kit_rocks.py via scripts/asset_kit_batch.py (Blender 5.2)",
                "reference": f"photogrammetry scan; {rock['role']}; {built['sourceTriangles']:,} source tris; "
                             f"isotropic scale {built['isotropicScale']:.1f}; original UVs and OpenGL normal map",
            }
            if "object" in rock:
                row["reference"] += f"; source object {rock['object']}"
            if i == 0 and "layoutRole" in rock:
                row["layoutPart"] = {
                    "name": rock["variant"],
                    "role": rock["layoutRole"],
                    "asset": rock_fbx(rock, 0).relative_to(REPO).as_posix(),
                    "lod1": rock_fbx(rock, 1).relative_to(REPO).as_posix(),
                    "materials": [rock_material(rock)],
                    "source": source,
                }
            updates[rel] = row
    data["files"] = [updates.pop(row["fbx"], row) for row in data["files"]] + list(updates.values())
    model_source.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[records] model-source.json: {len(data['files'])} rows")

    notes = {
        "downloaded": ("downloaded", "scripts/asset_kit_batch.py",
                       "Original Poly Haven textures on the scan UVs, copied byte-for-byte. ARM packs AO (R), "
                       "roughness (G) and metallic (B)."),
        "baked-ao": ("generated", "scripts/blender/build_asset_kit_rocks.py",
                     "Ambient occlusion baked in Cycles from the full scan onto LOD0 (the scan ships no AO)."),
        "split-arm": ("generated", "scripts/asset_kit_batch.py",
                      "Roughness (G) and AO (R) split from the downloaded arm map."),
        "packed-arm": ("generated", "scripts/asset_kit_batch.py",
                       "arm packed from the baked AO (R), downloaded roughness (G) and metallic 0 (B)."),
    }
    for asset_id, origins in origins_by_id.items():
        folder = TEXTURES / "NAT" / asset_id
        sets = []
        for key, (origin, generator, note) in notes.items():
            files = sorted(f for f, o in origins.items() if o == key)
            if not files:
                continue
            row = {"files": files, "origin": origin, "source": f"https://polyhaven.com/a/{asset_id}",
                   "license": "CC0-1.0", "author": "Poly Haven", "retrieved": RETRIEVED, "tileMetres": 0,
                   "notes": note}
            if origin == "generated":
                row["generator"] = generator
            sets.append(row)
        write_texture_source(folder, sets)


def decal_records(cache: Path) -> None:
    for group in DECALS:
        folder = TEXTURES / "DEC" / group["set"]
        sets = []
        for item in group["items"]:
            files = sorted(p.name for p in folder.glob(f"{item['name']}_*.png"))
            note = f"URP DBuffer decal, {item['size'][0]} x {item['size'][1]} m projector. Color alpha = Opacity."
            if item["kind"] == "acg":
                src = cache / "ambientcg" / f"{item['id']}_1K-PNG"
                own_ao = find_map(src, "AmbientOcclusion") is not None
                downloaded = [f for f in files if own_ao or not f.endswith("_AmbientOcclusion.png")]
                sets.append({"files": downloaded, "origin": "downloaded",
                             "source": f"https://ambientcg.com/view?id={item['id']}", "license": "CC0-1.0",
                             "author": "ambientCG", "retrieved": RETRIEVED, "tileMetres": 0,
                             "notes": note + " Color and Opacity packed into one RGBA PNG; resized to 1K."})
                if not own_ao:
                    sets.append({"files": [f"{item['name']}_AmbientOcclusion.png"], "origin": "generated",
                                 "generator": "scripts/asset_kit_batch.py",
                                 "source": f"https://ambientcg.com/view?id={item['id']}", "license": "CC0-1.0",
                                 "author": "ambientCG", "retrieved": RETRIEVED, "tileMetres": 0,
                                 "notes": "Cavity AO derived from the downloaded Displacement map (cavity_ao)."})
            else:
                sets.append({"files": files, "origin": "generated",
                             "generator": "scripts/blender/bake_asset_kit_decals.py", "license": "project",
                             "retrieved": RETRIEVED, "tileMetres": 0,
                             "notes": note + " Procedural Cycles node bake, no photo input."})
        write_texture_source(folder, sets)


def write_texture_source(folder: Path, sets: list[dict]) -> None:
    path = folder / "texture-source.json"
    path.write_text(json.dumps({"sets": sets}, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[records] {path.relative_to(REPO).as_posix()}: {sum(len(s['files']) for s in sets)} files")


def natural_source(cache: Path, alpine: Path, asset: dict) -> tuple[Path, Path]:
    """Acquire only the source assets missing from the shared cache or AlpineRiver handoff."""
    asset_id = asset["id"]
    folder = rock_source_dir(cache, asset)
    if "localModel" in asset:
        path = alpine / asset["localModel"]
        return path, path.parent
    if asset_id == "fir_sapling_medium":
        local = REPO / "Assets/Resources/RegionMap3D/AlpineFir"
        return local / "AlpineFir-near.fbx", local
    maps = {"Displacement": ("disp", "png"), "Diffuse": ("diff", "jpg"),
            "nor_gl": ("nor_gl", "jpg"), "AO": ("ao", "jpg"), "Rough": ("rough", "jpg")}
    if asset["kind"] == "pebbles":
        names = [f"{asset_id}_{name}_2k.{ext}" for name, ext in maps.values()]
        local = alpine / asset_id
        if all((local / name).is_file() for name in names):
            return local / names[0], local
        needed = [folder / name for name in names]
        if not all(path.is_file() for path in needed):
            files = fetch_json(f"https://api.polyhaven.com/files/{asset_id}")
            for (key, (_, ext)), path in zip(maps.items(), needed):
                fetch_url(files[key]["2k"][ext]["url"], path)
        return needed[0], folder

    path = folder / f"{asset_id}_2k.gltf"
    alpha = folder / f"{asset_id}_alpha_2k.png"
    includes = [folder / f"{asset_id}.bin", *(folder / "textures" / f"{asset_id}_{kind}_2k.jpg"
                for kind in ("diff", "nor_gl", "arm"))]
    if not (path.is_file() and all(src.is_file() for src in includes) and (asset["kind"] != "plant" or alpha.is_file())):
        files = fetch_json(f"https://api.polyhaven.com/files/{asset_id}")
        gltf = files["gltf"]["2k"]["gltf"]
        fetch_url(gltf["url"], path)
        for name, item in gltf["include"].items():
            fetch_url(item["url"], folder / name)
        if asset["kind"] == "plant":
            fetch_url(files["Alpha"]["2k"]["png"]["url"], alpha)
    return path, folder


def meadow_opacity(mask):
    # Pillow clamps I;16 to 255 on direct conversion. Preserve the entire ramp.
    if mask.mode.startswith("I;16"):
        return mask.convert("I").point(lambda value: (value + 128) / 257).convert("L")
    return mask.convert("L")


def natural_surfaces(cache: Path, source: Path, out: Path, asset_id: str, origins: dict[str, str]) -> tuple[dict, list[dict]]:
    """Keep the photographed UVs and publish explicit RegionProp material slots for layout.json."""
    from PIL import Image

    def surface(key, color, normal, arm=None, *, ao=None, rough=None, cutout=False, mask=None):
        prefix = f"{key}_"
        maps = {"color": prefix + ("Color.png" if cutout else "Color.jpg"),
                "normal": prefix + "NormalGL.jpg", "roughness": prefix + "arm.png"}
        paths = {name: f"Assets/Art/Textures/NAT/{asset_id}/{file}" for name, file in maps.items()}
        for name, image in (("color", color), ("normal", normal)):
            if name == "color" and mask is not None:
                with Image.open(image) as rgb, Image.open(mask) as opacity:
                    rgba = rgb.convert("RGB")
                    rgba.putalpha(meadow_opacity(opacity))
                    rgba.save(out / maps[name])
                origins[maps[name]] = "generated"
            elif image.is_relative_to(REPO):
                paths[name] = image.relative_to(REPO).as_posix()
            else:
                shutil.copyfile(image, out / maps[name])
                origins[maps[name]] = "downloaded"
        if arm:
            with Image.open(arm) as packed:
                red, green, _ = packed.convert("RGB").split()
        else:
            with Image.open(ao) as occ, Image.open(rough) as gloss:
                red, green = occ.convert("L"), gloss.convert("L")
        red.save(out / (prefix + "AmbientOcclusion.png"))
        green.save(out / (prefix + "Roughness.png"))
        Image.merge("RGB", (red, green, Image.new("L", red.size, 0))).save(out / maps["roughness"])
        for filename in (prefix + "AmbientOcclusion.png", prefix + "Roughness.png", maps["roughness"]):
            origins[filename] = "generated"
        return {"slot": f"DS011_Baked_{key}", **paths, "packed": True, **({"cutoff": 0.5} if cutout else {})}

    out.mkdir(parents=True, exist_ok=True)
    if asset_id == "fir_sapling_medium":
        packed = rock_source_dir(cache, {"id": asset_id})
        specs = [(kind, packed / f"{asset_id}_{kind}_arm_1k.jpg") for kind in ("branches", "twigs")]
        if not all(path.is_file() for _, path in specs):
            files = fetch_json(f"https://api.polyhaven.com/files/{asset_id}")
            for kind, path in specs:
                fetch_url(files[kind + "_arm"]["1k"]["jpg"]["url"], path)
        branches = surface(asset_id + "_branches", source / "FirBranches_Color.jpg", source / "FirBranches_NormalGL.jpg",
                           specs[0][1])
        # The repo's twig atlas already carries source opacity in A.
        twig_material = surface(asset_id + "_twigs", source / "FirTwigs_Color.png", source / "FirTwigs_NormalGL.jpg",
                                specs[1][1], cutout=True)
        return {asset_id + "_branches": branches["slot"], asset_id + "_branches_dead": branches["slot"],
                asset_id + "_twigs": twig_material["slot"]}, [branches, twig_material]

    if asset_id == "rock_face_01":
        material = surface(asset_id, source / "RockFace_Color.jpg", source / "RockFace_NormalGL.jpg",
                           ao=source / "RockFace_AO.jpg", rough=source / "RockFace_Roughness.jpg")
        return {"": material["slot"]}, [material]
    if asset_id.endswith("_pebbles"):
        material = surface(asset_id, source / f"{asset_id}_diff_2k.jpg", source / f"{asset_id}_nor_gl_2k.jpg",
                           ao=source / f"{asset_id}_ao_2k.jpg", rough=source / f"{asset_id}_rough_2k.jpg")
        return {"": material["slot"]}, [material]
    color, normal, arm = (source / "textures" / f"{asset_id}_{kind}_2k.jpg" for kind in ("diff", "nor_gl", "arm"))
    if any(asset_id == row[0] for row in MEADOW_PLANTS) or any(asset_id == row[0] and row[5] for row in FOREST_FLOOR):
        material = surface(asset_id, color, normal, arm, cutout=True, mask=source / f"{asset_id}_alpha_2k.png")
        return {asset_id: material["slot"]}, [material]
    material = surface(asset_id, color, normal, arm)
    if asset_id == "searsia_lucida":
        cutout_key = asset_id + "_cutout"
        cutout = dict(material, slot=f"DS011_Baked_{cutout_key}", cutoff=0.5)
        with Image.open(color) as rgb, Image.open(source / f"{asset_id}_alpha_2k.png") as mask:
            rgba = rgb.convert("RGB")
            rgba.putalpha(mask.convert("L"))
            rgba.save(out / f"{cutout_key}_Color.png")
        origins[f"{cutout_key}_Color.png"] = "generated"
        cutout["color"] = f"Assets/Art/Textures/NAT/{asset_id}/{cutout_key}_Color.png"
        return {asset_id: material["slot"], asset_id + "_leaves": cutout["slot"],
                asset_id + "_twigs": cutout["slot"]}, [material, cutout]
    return {asset_id: material["slot"]}, [material]


def write_natural_material(model_dir: Path, spec: dict) -> str:
    """Remap the FBX slot to the same maps and cutout settings used by layout.json."""
    def asset_guid(path):
        meta = Path(str(path) + ".meta").read_text(encoding="utf-8")
        return next(line.split()[1] for line in meta.splitlines() if line.startswith("guid:"))

    name = spec["slot"]
    material = model_dir / f"{name}.mat"
    guid = new_guid(material.relative_to(REPO).as_posix())
    shader = asset_guid(REPO / "Assets/Resources/RegionMap3D/RegionProp.shader")
    cutoff = spec.get("cutoff", 0.0)
    keywords = "\n  - _ALPHATEST_ON" if cutoff else " []"
    tags = "\n    RenderType: TransparentCutout" if cutoff else " {}"
    maps = ""
    for prop, key in (("_BaseMap", "color"), ("_NormalMap", "normal"), ("_RoughnessMap", "roughness")):
        texture = asset_guid(REPO / spec[key])
        maps += (f"    - {prop}:\n        m_Texture: {{fileID: 2800000, guid: {texture}, type: 3}}\n"
                 "        m_Scale: {x: 1, y: 1}\n        m_Offset: {x: 0, y: 0}\n")
    material.write_text(f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!21 &2100000
Material:
  serializedVersion: 8
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}
  m_Shader: {{fileID: 4800000, guid: {shader}, type: 3}}
  m_Parent: {{fileID: 0}}
  m_ModifiedSerializedProperties: 0
  m_ValidKeywords:{keywords}
  m_InvalidKeywords: []
  m_LightmapFlags: 4
  m_EnableInstancingVariants: 1
  m_DoubleSidedGI: {int(bool(cutoff))}
  m_CustomRenderQueue: {2450 if cutoff else -1}
  stringTagMap:{tags}
  disabledShaderPasses: []
  m_SavedProperties:
    serializedVersion: 3
    m_TexEnvs:
{maps}    m_Ints: []
    m_Floats:
    - _Cull: {0 if cutoff else 2}
    - _Cutoff: {cutoff}
    - _NormalStrength: 1
    - _PackedSurface: 1
    - _UseRoughnessMap: 1
    m_Colors:
    - _BaseColor: {{r: 1, g: 1, b: 1, a: 1}}
  m_BuildTextureStacks: []
  m_AllowLocking: 1
""", encoding="utf-8", newline="\n")
    material.with_suffix(".mat.meta").write_text(f"""fileFormatVersion: 2
guid: {guid}
NativeFormatImporter:
  externalObjects: {{}}
  mainObjectFileID: 2100000
  userData:
  assetBundleName:
  assetBundleVariant:
""", encoding="utf-8", newline="\n")
    return guid


def write_natural_fbx_meta(fbx: Path, material_guids: dict[str, str]) -> None:
    meta = fbx.with_suffix(".fbx.meta")
    template = FBX_META_TEMPLATE.read_text(encoding="utf-8")
    guid = new_guid(fbx.relative_to(REPO).as_posix())
    if meta.is_file():
        guid = next(line.split()[1] for line in meta.read_text(encoding="utf-8").splitlines() if line.startswith("guid:"))
    remaps = "  externalObjects:\n"
    for slot, material in sorted(material_guids.items()):
        remaps += ("  - first:\n      type: UnityEngine:Material\n      assembly: UnityEngine.CoreModule\n"
                   f"      name: {slot}\n    second: {{fileID: 2100000, guid: {material}, type: 2}}\n")
    text = "\n".join(f"guid: {guid}" if line.startswith("guid:") else line.rstrip() for line in template.splitlines()) + "\n"
    meta.write_text(text.replace("  externalObjects: {}\n", remaps, 1), encoding="utf-8", newline="\n")


def meadow_plants(cache: Path, blender: Path) -> None:
    """Offline only. Validate the entire batch before creating even the work directory."""
    cache = cache.resolve()
    if cache.is_relative_to(REPO):
        raise ValueError("Plant sources must stay outside the repository")
    inputs = {}
    for key, *_ in MEADOW_PLANTS:
        folder = cache / "polyhaven" / key
        inputs[key] = [folder / "model-source.json", folder / f"{key}_2k.gltf", folder / f"{key}.bin",
                       *(folder / "textures" / f"{key}_{kind}_2k.jpg" for kind in ("diff", "nor_gl", "arm")),
                       folder / f"{key}_alpha_2k.png"]
    missing = [str(p) for paths in inputs.values() for p in paths if not p.is_file() or not p.stat().st_size]
    if missing:
        raise SystemExit("Missing meadow inputs (offline):\n" + "\n".join(missing))

    from PIL import Image

    records = {}
    for key, paths in inputs.items():
        ledger, gltf, binary, color, normal, arm, alpha = paths
        record = json.loads(ledger.read_text(encoding="utf-8"))
        if record["source"] != f"https://polyhaven.com/a/{key}" or record["license"] != "CC0-1.0":
            raise ValueError(f"Unexpected provenance: {ledger}")
        hashes = {row["file"]: row["sha256"] for row in record["files"]}
        for path in (gltf, binary, color, normal, arm):
            if sha256(path) != hashes.get(path.relative_to(ledger.parent).as_posix()):
                raise ValueError(f"Source SHA-256 mismatch: {path}")
        doc = json.loads(gltf.read_text(encoding="utf-8"))
        refs = {item["uri"] for group in ("buffers", "images") for item in doc[group]}
        if refs != {path.relative_to(ledger.parent).as_posix() for path in (binary, color, normal, arm)}:
            raise ValueError(f"Unexpected glTF dependencies: {gltf}")
        with Image.open(alpha) as mask, Image.open(color) as rgb:
            if mask.format != "PNG" or mask.size != rgb.size or len(set(meadow_opacity(mask).getextrema())) == 1:
                raise ValueError(f"Need a nonconstant opacity PNG matching {color}: {alpha}")
        records[key] = dict(source=record["source"], license=record["license"], author="Poly Haven",
                            retrieved=record["retrieved"], sourceSha256=hashes, alphaSha256=sha256(alpha))

    work = cache / "_work" / "meadow-plants"
    jobs, surfaces, origins = [], {}, {}
    for key, letters, family, budgets, suffix in MEADOW_PLANTS:
        gltf = inputs[key][1]
        origins[key] = {}
        slots, surfaces[key] = natural_surfaces(cache, gltf.parent, work / "textures" / key, key, origins[key])
        for letter in letters:
            variant = f"{key}_{letter}"
            jobs.append(dict(id=key, kind="plant", catalog=family, variant=variant, object=variant + suffix,
                             input=str(gltf), modelDir=str(work / "models" / family), slots=slots,
                             budgets=budgets, meadow=True))
    manifest = work / "track-a2-jobs.json"
    manifest.write_text(json.dumps(jobs, indent=2), encoding="utf-8")
    run_blender(blender, REPO / "scripts/blender/build_asset_kit_natural.py", [str(manifest)])
    report = json.loads((work / "track-a2-build.json").read_text(encoding="utf-8"))

    generator = "scripts/asset_kit_batch.py meadow-plants"
    for key, files in origins.items():
        target = TEXTURES / "NAT" / key
        target.mkdir(parents=True, exist_ok=True)
        for name in files:
            shutil.copyfile(work / "textures" / key / name, target / name)
        sets = []
        for origin in sorted(set(files.values())):
            names = sorted(name for name in files if files[name] == origin)
            sets.append(dict(records[key], origin=origin, files=names, tileMetres=0,
                             sha256={name: sha256(target / name) for name in names},
                             **({"generator": generator} if origin == "generated" else {})))
        write_texture_source(target, sets)
        write_meta_tree(target)

    # Family-local sets, like the meadow recipes. Never reserialize the shared
    # Models/model-source.json or traverse other NAT folders on a meadow build.
    families, bindings = {}, {}
    for job in jobs:
        key, family = job["id"], job["catalog"]
        target = MODELS / "NAT" / family
        target.mkdir(parents=True, exist_ok=True)
        if key not in bindings:
            bindings[key] = {spec["slot"]: write_natural_material(target, spec) for spec in surfaces[key]}
        pair = report[family + "__" + job["variant"]]
        for lod in pair:
            fbx = target / lod["file"]
            shutil.copyfile(Path(job["modelDir"]) / fbx.name, fbx)
            write_natural_fbx_meta(fbx, bindings[key])
            lod["fbxSha256"] = sha256(fbx)
        families.setdefault(target, []).append(dict(records[key], files=[lod["file"] for lod in pair],
            origin="generated", generator=generator, variant=job["variant"], sourceObject=job["object"],
            lods=pair, materials=surfaces[key]))
    for target, sets in families.items():
        (target / "model-source.json").write_text(json.dumps({"sets": sets}, indent=2) + "\n", encoding="utf-8")
        write_meta_tree(target)


def track_a2(cache: Path, blender: Path, alpine: Path) -> None:
    work = cache / "_work" / "track-a2"
    work.mkdir(parents=True, exist_ok=True)
    jobs, material_sets, texture_origins = [], {}, {}
    for asset in NATURAL_KIT:
        path, source = natural_source(cache, alpine, asset)
        if not path.is_file():
            raise FileNotFoundError(f"Track A2 source is missing: {path}")
        asset_id = asset["id"]
        texture_origins[asset_id] = {}
        slots, material_sets[asset_id] = natural_surfaces(cache, source, work / "textures" / asset_id,
                                                         asset_id, texture_origins[asset_id])
        jobs.append(dict(asset, input=str(path), modelDir=str(work / "models" / asset["catalog"]), slots=slots))
    manifest = work / "track-a2-jobs.json"
    manifest.write_text(json.dumps(jobs, indent=2), encoding="utf-8")
    worker = REPO / "scripts/blender/build_asset_kit_natural.py"
    run_blender(blender, worker, [str(manifest)])
    report = json.loads((work / "track-a2-build.json").read_text(encoding="utf-8"))

    ledger = MODELS / "model-source.json"
    catalog = json.loads(ledger.read_text(encoding="utf-8"))
    rows = {}
    for job in jobs:
        asset_id, family = job["id"], job["catalog"]
        source_url = f"https://polyhaven.com/a/{asset_id}"
        materials = material_sets[asset_id]
        model_dir = MODELS / "NAT" / family
        model_dir.mkdir(parents=True, exist_ok=True)
        texture_dir = TEXTURES / "NAT" / asset_id
        texture_dir.mkdir(parents=True, exist_ok=True)
        origins = texture_origins[asset_id]
        for name in sorted(origins):
            shutil.copyfile(work / "textures" / asset_id / name, texture_dir / name)
        sets = []
        for origin in sorted(set(origins.values())):
            sets.append({"files": sorted(name for name in origins if origins[name] == origin), "origin": origin,
                         "source": source_url, "license": "CC0-1.0", "author": "Poly Haven", "retrieved": RETRIEVED,
                         "tileMetres": job.get("footprint", [0])[0],
                         **({"generator": "scripts/asset_kit_batch.py",
                             "notes": "track-a2: AO and roughness split or packed as ARM; source opacity packed into color alpha where needed."}
                            if origin == "generated" else {})})
        write_texture_source(texture_dir, sets)
        write_meta_tree(texture_dir)
        material_guids = {spec["slot"]: write_natural_material(model_dir, spec) for spec in materials}
        pair = report[family + "__" + job["variant"]]
        part = {"name": job["variant"], "role": job["role"],
                "asset": f"Assets/Art/Models/NAT/{family}/{pair[0]['file']}",
                "lod1": f"Assets/Art/Models/NAT/{family}/{pair[1]['file']}",
                "materials": materials, "source": source_url}
        for i, lod in enumerate(pair):
            fbx = model_dir / lod["file"]
            shutil.copyfile(Path(job["modelDir"]) / fbx.name, fbx)
            write_natural_fbx_meta(fbx, material_guids)
            rel = fbx.relative_to(MODELS).as_posix()
            rows[rel] = {"fbx": rel, "fbxSha256": sha256(fbx), "triangles": lod["triangles"],
                         "source": source_url, "license": "CC0-1.0", "converter": "scripts/asset_kit_batch.py track-a2",
                         "reference": job["reference"], **({"layoutPart": part} if i == 0 else {})}
        write_meta_tree(model_dir)
    catalog["files"] = [row for row in catalog["files"] if row["fbx"] not in rows] + list(rows.values())
    ledger.write_text(json.dumps(catalog, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


# ---- Track A-4: light grey granite slabs ---------------------------------------------------------------------------

def fetch_acg_material(cache: Path, asset_id: str, res: str = "2K-JPG") -> Path:
    zip_path = cache / "ambientcg" / f"{asset_id}_{res}.zip"
    fetch_url(f"https://ambientcg.com/get?file={asset_id}_{res}.zip", zip_path)
    out = zip_path.with_suffix("")
    if not out.is_dir():
        with zipfile.ZipFile(zip_path) as archive:
            for member in archive.namelist():
                if member.startswith(("/", "\\")) or ".." in Path(member).parts:
                    raise ValueError(f"unsafe path in {zip_path}: {member}")
            archive.extractall(out)
    return out


def granite_masks(scan_color: Path, work: Path) -> tuple[Path, Path]:
    """Local luminance detail (cracks, joints, cavities) and the scan's own moss, both on the scan UVs."""
    import numpy as np
    from PIL import Image, ImageFilter

    rgb = Image.open(scan_color).convert("RGB")
    lum = np.asarray(rgb.convert("L"), dtype=np.float32) + 1.0
    wide = np.asarray(rgb.convert("L").filter(ImageFilter.GaussianBlur(24)), dtype=np.float32) + 1.0
    detail = np.clip((lum / wide) ** 0.6, 0.55, 1.35) * 0.5
    detail_path = work / "granite_detail.png"
    Image.fromarray((detail * 255).round().astype(np.uint8), "L").save(detail_path)
    hue, sat, val = (np.asarray(c, dtype=np.float32) for c in rgb.convert("HSV").split())
    green = (hue > 35) & (hue < 105) & (sat > 70) & (val > 30)
    moss = Image.fromarray((green * 255).astype(np.uint8), "L").filter(ImageFilter.GaussianBlur(3))
    moss_path = work / "granite_moss.png"
    moss.save(moss_path)
    return detail_path, moss_path


def granite_material_spec() -> dict:
    src, surf = GRANITE["source"], GRANITE["surface"]
    return {
        "slot": "DS011_Baked_" + surf,
        "color": f"Assets/Art/Textures/NAT/{surf}/{surf}_diff_{ROCK_TEXTURE_RES}.jpg",
        "normal": f"Assets/Art/Textures/NAT/{src}/{src}_nor_gl_{ROCK_TEXTURE_RES}.jpg",
        "roughness": f"Assets/Art/Textures/NAT/{src}/{src}_arm_{ROCK_TEXTURE_RES}.jpg",
        "packed": True,
    }


def granite(cache: Path, blender: Path) -> None:
    from PIL import Image

    src, surf, catalog = GRANITE["source"], GRANITE["surface"], GRANITE["catalog"]
    fetch_rocks(cache, [{"id": src}])
    photo = fetch_acg_material(cache, GRANITE["photo"])
    folder = rock_source_dir(cache, {"id": src})
    gltf = folder / f"{src}_{ROCK_TEXTURE_RES}.gltf"
    scan_color = rock_texture(folder / "textures", src, "diff")
    work = cache / "_work" / surf
    work.mkdir(parents=True, exist_ok=True)
    detail, moss = granite_masks(scan_color, work)
    job = {"gltf": str(gltf), "graniteColor": str(photo / f"{GRANITE['photo']}_2K-JPG_Color.jpg"),
           "scanColor": str(scan_color), "detail": str(detail), "moss": str(moss), "tileM": GRANITE["tileM"],
           "gain": GRANITE["gain"], "mossAmount": GRANITE["mossAmount"], "res": 2048,
           "out": str(work / "granite_albedo.png")}
    job_path = work / "bake.json"
    job_path.write_text(json.dumps(job, indent=2), encoding="utf-8")
    print(f"[granite] bake {surf} from {GRANITE['photo']}")
    run_blender(blender, REPO / "scripts/blender/bake_granite_scan.py", [str(job_path)])
    tex_dir = TEXTURES / "NAT" / surf
    tex_dir.mkdir(parents=True, exist_ok=True)
    spec = granite_material_spec()
    Image.open(work / "granite_albedo.png").convert("RGB").save(REPO / spec["color"], quality=95)

    model_dir = MODELS / "NAT" / catalog
    reports = {}
    for row in GRANITE["variants"]:
        rock = {"id": src, "catalog": catalog, "variant": row["variant"], "object": row["object"],
                "lod0": row["lod0"], "lod1": 0.3, "pivot": 0.0}
        rwork = work / row["variant"]
        rwork.mkdir(parents=True, exist_ok=True)
        rjob = dict(rock, gltf=str(gltf), modelDir=str(model_dir), res=ROCK_TEXTURE_RES, work=str(rwork),
                    bakeAO=False, material=spec["slot"])
        (rwork / "job.json").write_text(json.dumps(rjob, indent=2), encoding="utf-8")
        print(f"[granite] {row['variant']} <- {row['object']}")
        run_blender(blender, REPO / "scripts/blender/build_asset_kit_rocks.py", [str(rwork / "job.json")])
        reports[row["variant"]] = json.loads((rwork / "build-report.json").read_text(encoding="utf-8"))

    write_texture_source(tex_dir, [{
        "files": [Path(spec["color"]).name], "origin": "generated", "generator": "scripts/blender/bake_granite_scan.py",
        "source": f"https://ambientcg.com/view?id={GRANITE['photo']}", "license": "CC0-1.0", "author": "ambientCG",
        "retrieved": RETRIEVED, "tileMetres": 0,
        "notes": (f"Albedo baked onto the {src} scan UVs (https://polyhaven.com/a/{src}, CC0, Poly Haven): "
                  f"{GRANITE['photo']} 2K color box-projected at {GRANITE['tileM']} m, x scan luminance detail, "
                  f"{GRANITE['mossAmount']:.0%} of the scan moss kept. Normal and ARM stay the original "
                  f"Assets/Art/Textures/NAT/{src} maps."),
    }])
    write_meta_tree(tex_dir)
    write_meta_tree(model_dir)
    guid = write_natural_material(model_dir, spec)
    ledger = MODELS / "model-source.json"
    data = json.loads(ledger.read_text(encoding="utf-8"))
    rows = {}
    for row in GRANITE["variants"]:
        built = reports[row["variant"]]
        rock = {"catalog": catalog, "variant": row["variant"]}
        for i, lod in enumerate(built["lods"]):
            fbx = rock_fbx(rock, i)
            write_natural_fbx_meta(fbx, {spec["slot"]: guid})
            rel = fbx.relative_to(MODELS).as_posix()
            rows[rel] = {
                "fbx": rel, "fbxSha256": sha256(fbx), "triangles": lod["triangles"],
                "source": f"https://polyhaven.com/a/{src}", "license": "CC0-1.0",
                "converter": "scripts/blender/build_asset_kit_rocks.py via scripts/asset_kit_batch.py granite (Blender 5.2)",
                "reference": (f"photogrammetry scan; {row['role']}; {built['sourceTriangles']:,} source tris; isotropic "
                              f"scale 1.0; original UVs and OpenGL normal map; source object {row['object']}; albedo "
                              f"rebaked from ambientCG {GRANITE['photo']} (CC0)"),
                **({"layoutPart": {"name": row["variant"], "role": row["layoutRole"],
                                   "asset": fbx.relative_to(REPO).as_posix(),
                                   "lod1": rock_fbx(rock, 1).relative_to(REPO).as_posix(),
                                   "materials": [spec], "source": f"https://polyhaven.com/a/{src}"}} if i == 0 else {}),
            }
    data["files"] = [row for row in data["files"] if row["fbx"] not in rows] + list(rows.values())
    ledger.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[records] model-source.json: {len(data['files'])} rows")


# ---- Track A-4: mature conifers ------------------------------------------------------------------------------------

def conifer_sources(cache: Path) -> tuple[Path, dict]:
    asset_id = CONIFERS["id"]
    folder = rock_source_dir(cache, {"id": asset_id})
    files = None
    gltf = folder / f"{asset_id}_2k.gltf"
    alpha = folder / "textures" / f"{asset_id}_twig_alpha_2k.png"
    if not gltf.is_file() or not alpha.is_file():
        files = fetch_json(f"https://api.polyhaven.com/files/{asset_id}")
        package = files["gltf"]["2k"]["gltf"]
        fetch_url(package["url"], gltf)
        for rel, item in package["include"].items():
            fetch_url(item["url"], folder / rel)
        fetch_url(files["twig_alpha"]["2k"]["png"]["url"], alpha)
    doc = json.loads(gltf.read_text(encoding="utf-8"))
    transforms = {}
    for material in doc["materials"]:
        ext = material["pbrMetallicRoughness"]["baseColorTexture"].get("extensions", {}).get("KHR_texture_transform")
        if ext:
            if ext.get("rotation"):
                raise ValueError(f"{material['name']}: rotated texture transform is not supported")
            transforms[material["name"]] = {"offset": ext.get("offset", [0, 0]), "scale": ext.get("scale", [1, 1])}
    return gltf, transforms


def conifer_slots() -> dict:
    """Source glTF material -> (part, FBX slot). trunk_c and dead branches use the bark images in the source."""
    asset_id = CONIFERS["id"]
    bark = f"DS011_Baked_{asset_id}_bark"
    return {f"{asset_id}_trunk_a": ("trunk", f"DS011_Baked_{asset_id}_trunk_a"),
            f"{asset_id}_trunk_b": ("trunk", f"DS011_Baked_{asset_id}_trunk_b"),
            f"{asset_id}_trunk_c": ("trunk", bark),
            f"{asset_id}_bark": ("wood", bark),
            f"{asset_id}_dead_branches": ("wood", bark),
            f"{asset_id}_twig": ("twig", f"DS011_Baked_{asset_id}_cards")}


def conifer_material_specs() -> dict:
    asset_id = CONIFERS["id"]
    tex = f"Assets/Art/Textures/NAT/{asset_id}"
    specs = {}
    for name in ("trunk_a", "trunk_b", "bark"):
        specs[f"DS011_Baked_{asset_id}_{name}"] = {
            "slot": f"DS011_Baked_{asset_id}_{name}", "color": f"{tex}/{asset_id}_{name}_diff_2k.jpg",
            "normal": f"{tex}/{asset_id}_{name}_nor_gl_2k.jpg", "roughness": f"{tex}/{asset_id}_{name}_arm_2k.jpg",
            "packed": True}
    specs[f"DS011_Baked_{asset_id}_cards"] = {
        "slot": f"DS011_Baked_{asset_id}_cards", "color": f"{tex}/{asset_id}_cards_Color.png",
        "normal": f"{tex}/{asset_id}_cards_NormalGL.png", "roughness": f"{tex}/{asset_id}_cards_arm.png",
        "packed": True, "cutoff": 0.5}
    return specs


def dilate_rgba(image, rounds: int = 24):
    """Fill transparent texels with the nearest leaf colour so mipmaps of a cutout never bleed black."""
    import numpy as np
    from PIL import Image

    rgba = np.asarray(image.convert("RGBA"), dtype=np.float32)
    color, alpha = rgba[..., :3].copy(), rgba[..., 3] / 255.0
    known = alpha > 0.02
    color[~known] = 0
    for _ in range(rounds):
        acc = np.zeros_like(color)
        cnt = np.zeros(alpha.shape, dtype=np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            shifted = np.roll(np.roll(known, dy, 0), dx, 1)
            acc += np.roll(np.roll(color, dy, 0), dx, 1) * shifted[..., None]
            cnt += shifted
        grow = (~known) & (cnt > 0)
        color[grow] = acc[grow] / cnt[grow][:, None]
        known = known | grow
    fill = color[known].mean(axis=0) if known.any() else np.zeros(3)
    color[~known] = fill
    out = np.dstack([color, rgba[..., 3]]).clip(0, 255).astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def ragged_edge(tile, seed: int):
    """Trim a 1 x 2 branch tile to a fir spray outline: wide near the base, tapering to the tip, with an uneven edge.

    The edge band is narrow, so the cutout follows the needles instead of drawing a soft oval."""
    import numpy as np
    from PIL import Image, ImageFilter

    width, height = tile.size
    rng = np.random.default_rng(seed)
    noise = Image.fromarray((rng.random((height // 24, width // 24)) * 255).astype(np.uint8), "L")
    noise = np.asarray(noise.resize((width, height), Image.Resampling.BICUBIC).filter(ImageFilter.GaussianBlur(2)),
                       dtype=np.float32) / 255.0
    along = 1.0 - (np.arange(height)[:, None] + 0.5) / height  # 0 at the base (bottom row), 1 at the tip
    across = np.abs((np.arange(width)[None, :] + 0.5) / width - 0.5) * 2.0
    half = (1.0 - 0.6 * along ** 1.4) * (0.86 + 0.28 * noise)
    keep = np.clip((half - across) / 0.05, 0.0, 1.0) * np.clip((along - 0.02) / 0.04, 0.0, 1.0)
    keep *= np.clip((0.99 - along) / 0.03, 0.0, 1.0)
    alpha = np.asarray(tile.getchannel("A"), dtype=np.float32) * keep
    tile = tile.copy()
    tile.putalpha(Image.fromarray(alpha.round().astype(np.uint8), "L"))
    return tile


def compose_card_atlas(tiles_dir: Path, out_dir: Path, tile_px: int) -> None:
    import numpy as np
    from PIL import Image, ImageFilter

    cols, rows = 8, 4  # 1 x 2 branch tiles: 0-15 top views, 16-31 side views
    atlas = Image.new("RGBA", (cols * tile_px, rows * tile_px * 2), (0, 0, 0, 0))
    for index in range(cols * rows):
        tile = Image.open(tiles_dir / f"tile_{index:02d}.png").convert("RGBA")
        tile = ragged_edge(tile.resize((tile_px, tile_px * 2), Image.Resampling.LANCZOS), index)
        atlas.paste(tile, ((index % cols) * tile_px, (index // cols) * tile_px * 2))
    # Grade the twig albedo toward the dark olive spruce crowns of the reference (median lit crown ~ sRGB 43,47,32).
    r, g, b, a = atlas.split()
    tint = CONIFERS["cardTint"]
    atlas = Image.merge("RGBA", (*(ch.point(lambda v, k=k: round(v * k)) for ch, k in zip((r, g, b), tint)), a))
    atlas = dilate_rgba(atlas)
    name = CONIFERS["id"] + "_cards"
    atlas.save(out_dir / f"{name}_Color.png", optimize=True)
    size = atlas.size
    Image.new("RGB", size, (128, 128, 255)).save(out_dir / f"{name}_NormalGL.png", optimize=True)
    # Cards: AO from the spray's own density (thick centres darker), roughness 0.82, metallic 0.
    alpha = np.asarray(atlas.getchannel("A").filter(ImageFilter.GaussianBlur(6)), dtype=np.float32) / 255.0
    ao = (255 * (1.0 - 0.35 * alpha)).astype(np.uint8)
    Image.merge("RGB", (Image.fromarray(ao, "L"), Image.new("L", size, 209), Image.new("L", size, 0))).save(
        out_dir / f"{name}_arm.png", optimize=True)


def conifers(cache: Path, blender: Path, tiles_only: bool = False) -> None:
    asset_id, catalog = CONIFERS["id"], CONIFERS["catalog"]
    gltf, transforms = conifer_sources(cache)
    textures = gltf.parent / "textures"
    work = cache / "_work" / asset_id
    work.mkdir(parents=True, exist_ok=True)
    model_dir = MODELS / "NAT" / catalog
    model_dir.mkdir(parents=True, exist_ok=True)
    job = {key: CONIFERS[key] for key in ("catalog", "atlasTree", "tilePx", "twigAlpha", "trees", "lods",
                                          "cluster", "clusters")}
    job.update({
        "gltf": str(gltf), "work": str(work), "modelDir": str(model_dir), "uvTransforms": transforms,
        "materials": conifer_slots(), "cardSlot": f"DS011_Baked_{asset_id}_cards", "tilesOnly": tiles_only,
        "textures": {"twigDiff": str(textures / f"{asset_id}_twig_diff_2k.jpg"),
                     "twigAlpha": str(textures / f"{asset_id}_twig_alpha_2k.png"),
                     "barkDiff": str(textures / f"{asset_id}_bark_diff_2k.jpg")},
    })
    job_path = work / "job.json"
    job_path.write_text(json.dumps(job, indent=2), encoding="utf-8")
    print(f"[conifers] {asset_id} -> {catalog}")
    run_blender(blender, REPO / "scripts/blender/build_conifer_cards.py", [str(job_path)])
    tex_dir = TEXTURES / "NAT" / asset_id
    tex_dir.mkdir(parents=True, exist_ok=True)
    compose_card_atlas(work / "tiles", tex_dir, CONIFERS["tilePx"])
    if tiles_only:
        return

    downloaded = []
    for name in ("trunk_a", "trunk_b", "bark"):
        for kind in ("diff", "nor_gl", "arm"):
            file = f"{asset_id}_{name}_{kind}_2k.jpg"
            shutil.copy2(textures / file, tex_dir / file)
            downloaded.append(file)
    cards = [f"{asset_id}_cards_{kind}" for kind in ("Color.png", "NormalGL.png", "arm.png")]
    source = f"https://polyhaven.com/a/{asset_id}"
    write_texture_source(tex_dir, [
        {"files": sorted(downloaded), "origin": "downloaded", "source": source, "license": "CC0-1.0",
         "author": "Poly Haven", "retrieved": RETRIEVED, "tileMetres": 0,
         "notes": "Original 2K trunk and bark maps, byte-for-byte. glTF KHR_texture_transform of bark and trunk_c is "
                  "baked into the model UVs, so Unity samples them without a transform. ARM = AO/roughness/metallic."},
        {"files": sorted(cards), "origin": "generated", "generator": "scripts/blender/build_conifer_cards.py",
         "source": source, "license": "CC0-1.0", "author": "Poly Haven", "retrieved": RETRIEVED, "tileMetres": 0,
         "notes": (f"8 x 4 atlas of 1 x 2 branch tiles: orthographic, depth-darkened renders of 16 real branch "
                   f"sectors of tree {CONIFERS['atlasTree']} from above the branch plane (0-15) and edge-on (16-31), "
                   f"base at the bottom, tapering spray-outline trim, graded x{CONIFERS['cardTint']} toward the reference crowns. "
                   "Colour alpha = cutout; transparent texels dilated. Flat normal; "
                   "ARM AO from spray density, roughness 0.82, metallic 0.")},
    ])
    write_meta_tree(tex_dir)
    # Cutout foliage keeps its alpha-tested coverage in the mip chain, so far crowns do not thin out.
    card_meta = tex_dir / f"{asset_id}_cards_Color.png.meta"
    card_meta.write_text(card_meta.read_text(encoding="utf-8").replace("mipMapsPreserveCoverage: 0",
                                                                       "mipMapsPreserveCoverage: 1"),
                         encoding="utf-8", newline="\n")
    specs = conifer_material_specs()
    guids = {slot: write_natural_material(model_dir, spec) for slot, spec in specs.items()}
    report = json.loads((work / "build-report.json").read_text(encoding="utf-8"))
    write_meta_tree(model_dir)

    def materials_of(fbx: Path) -> list[dict]:
        data = fbx.read_bytes()
        return [spec for slot, spec in specs.items() if slot.encode() in data]

    rows = {}
    for key, tree in report["trees"].items():
        spec = CONIFERS["trees"][key]
        for i, lod in enumerate(tree["lods"]):
            fbx = model_dir / lod["file"]
            used = materials_of(fbx)
            write_natural_fbx_meta(fbx, {m["slot"]: guids[m["slot"]] for m in used})
            rel = fbx.relative_to(MODELS).as_posix()
            rows[rel] = {
                "fbx": rel, "fbxSha256": sha256(fbx), "triangles": lod["triangles"], "source": source,
                "license": "CC0-1.0",
                "converter": "scripts/blender/build_conifer_cards.py via scripts/asset_kit_batch.py conifers (Blender 5.2)",
                "reference": (f"{spec['role']}; source object {tree['object']} ({tree['sourceTriangles']:,} tris); "
                              f"height {tree['heightM']} m; isotropic scale {tree['isotropicScale']}; crown radius "
                              f"{tree['crownRadiusM']} m; {lod['branchSectors']} branch sectors; trunk and bark keep source UVs"),
                **({"layoutPart": {"name": spec["variant"], "role": "context", "asset": fbx.relative_to(REPO).as_posix(),
                                   "lod1": (model_dir / tree["lods"][1]["file"]).relative_to(REPO).as_posix(),
                                   "materials": used, "foliage": [f"DS011_Baked_{asset_id}_cards"],
                                   "source": source}} if i == 0 else {}),
            }
    for variant, built in report["clusters"].items():
        role = next(c["role"] for c in CONIFERS["clusters"] if c["variant"] == variant)
        files = [model_dir / lod["file"] for lod in built["lods"]]
        for i, (fbx, lod) in enumerate(zip(files, built["lods"])):
            used = materials_of(fbx)
            write_natural_fbx_meta(fbx, {m["slot"]: guids[m["slot"]] for m in used})
            rel = fbx.relative_to(MODELS).as_posix()
            rows[rel] = {
                "fbx": rel, "fbxSha256": sha256(fbx), "triangles": lod["triangles"], "source": source,
                "license": "CC0-1.0",
                "converter": "scripts/blender/build_conifer_cards.py via scripts/asset_kit_batch.py conifers (Blender 5.2)",
                "reference": f"{role}; {built['trees']} firs a/b/c at source size (isotropic scale 1.0), coarse cards",
                **({"layoutPart": {"name": variant, "role": "context", "asset": fbx.relative_to(REPO).as_posix(),
                                   "lod1": files[1].relative_to(REPO).as_posix(), "materials": used,
                                   "foliage": [f"DS011_Baked_{asset_id}_cards"], "source": source}} if i == 0 else {}),
            }
    ledger = MODELS / "model-source.json"
    data = json.loads(ledger.read_text(encoding="utf-8"))
    data["files"] = [row for row in data["files"] if row["fbx"] not in rows] + list(rows.values())
    ledger.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"[records] model-source.json: {len(data['files'])} rows")


def forest_floor(cache: Path, blender: Path) -> None:
    """Offline VFR-010 build for the seven approved forest floor CC0 assets."""
    cache = cache.resolve()
    if cache.is_relative_to(REPO):
        raise ValueError("Forest floor sources must stay outside the repository")
    inputs = {}
    cutout_by_id = {}
    for key, _, _, _, _, cutout, _ in FOREST_FLOOR:
        cutout_by_id[key] = cutout
        folder = cache / "polyhaven" / key
        paths = [folder / "model-source.json", folder / f"{key}_2k.gltf", folder / f"{key}.bin",
                 *(folder / "textures" / f"{key}_{kind}_2k.jpg" for kind in ("diff", "nor_gl", "arm"))]
        if cutout:
            paths.append(folder / f"{key}_alpha_2k.png")
        inputs[key] = paths
    missing = [str(p) for paths in inputs.values() for p in paths if not p.is_file() or not p.stat().st_size]
    if missing:
        raise SystemExit("Missing forest-floor inputs (offline):\n" + "\n".join(missing))

    from PIL import Image

    records = {}
    for key, paths in inputs.items():
        ledger, gltf, binary, color, normal, arm = paths[:6]
        record = json.loads(ledger.read_text(encoding="utf-8"))
        if record["source"] != f"https://polyhaven.com/a/{key}" or record["license"] != "CC0-1.0":
            raise ValueError(f"Unexpected provenance: {ledger}")
        hashes = {row["file"]: row["sha256"] for row in record["files"]}
        for path in (gltf, binary, color, normal, arm):
            if sha256(path) != hashes.get(path.relative_to(ledger.parent).as_posix()):
                raise ValueError(f"Source SHA-256 mismatch: {path}")
        doc = json.loads(gltf.read_text(encoding="utf-8"))
        refs = {item["uri"] for group in ("buffers", "images") for item in doc[group]}
        if refs != {path.relative_to(ledger.parent).as_posix() for path in (binary, color, normal, arm)}:
            raise ValueError(f"Unexpected glTF dependencies: {gltf}")
        entry = dict(source=record["source"], license=record["license"], author="Poly Haven",
                     retrieved=record["retrieved"], sourceSha256=hashes)
        if cutout_by_id[key]:
            alpha = paths[6]
            with Image.open(alpha) as mask, Image.open(color) as rgb:
                if mask.format != "PNG" or mask.size != rgb.size or len(set(meadow_opacity(mask).getextrema())) == 1:
                    raise ValueError(f"Need a nonconstant opacity PNG matching {color}: {alpha}")
            entry["alphaSha256"] = sha256(alpha)
        records[key] = entry

    work = cache / "_work" / "forest-floor"
    jobs, surfaces, origins = [], {}, {}
    for key, letters, family, budgets, suffix, cutout, mode in FOREST_FLOOR:
        gltf = inputs[key][1]
        origins[key] = {}
        slots, surfaces[key] = natural_surfaces(cache, gltf.parent, work / "textures" / key, key, origins[key])
        model_dir = work / "models" / family
        if mode == "moss_cluster":
            for letter in letters:
                variant = f"{key}_{letter}"
                jobs.append(dict(id=key, kind="plant", catalog=family, variant=variant,
                                 input=str(gltf), modelDir=str(model_dir), slots=slots,
                                 budgets=budgets, meadow=True, forestFloor=True, mossCluster=True))
        elif mode == "variants":
            for letter in letters:
                variant = f"{key}_{letter}"
                jobs.append(dict(id=key, kind="plant" if cutout else "scan", catalog=family, variant=variant,
                                 object=variant + suffix, input=str(gltf), modelDir=str(model_dir), slots=slots,
                                 budgets=budgets, meadow=True, forestFloor=True))
        else:
            jobs.append(dict(id=key, kind="scan", catalog=family, variant=key,
                             object=key + suffix, input=str(gltf), modelDir=str(model_dir), slots=slots,
                             budgets=budgets, meadow=True, forestFloor=True))

    manifest = work / "track-a2-jobs.json"
    manifest.parent.mkdir(parents=True, exist_ok=True)
    manifest.write_text(json.dumps(jobs, indent=2), encoding="utf-8")
    run_blender(blender, REPO / "scripts/blender/build_asset_kit_natural.py", [str(manifest)])
    report = json.loads((work / "track-a2-build.json").read_text(encoding="utf-8"))

    generator = "scripts/asset_kit_batch.py"
    generator_note = "forest-floor (VFR-010)"
    for key, files in origins.items():
        target = TEXTURES / "NAT" / key
        target.mkdir(parents=True, exist_ok=True)
        for name in files:
            shutil.copyfile(work / "textures" / key / name, target / name)
        sets = []
        for origin in sorted(set(files.values())):
            names = sorted(name for name in files if files[name] == origin)
            sets.append(dict(records[key], origin=origin, files=names, tileMetres=0,
                             sha256={name: sha256(target / name) for name in names},
                             **({"generator": generator, "notes": generator_note} if origin == "generated" else {})))
        write_texture_source(target, sets)
        write_meta_tree(target)
        if cutout_by_id[key]:
            color_meta = target / f"{key}_Color.png.meta"
            text = color_meta.read_text(encoding="utf-8")
            color_meta.write_text(text.replace("mipMapsPreserveCoverage: 0", "mipMapsPreserveCoverage: 1"),
                                  encoding="utf-8", newline="\n")

    families, bindings = {}, {}
    for job in jobs:
        key, family = job["id"], job["catalog"]
        target = MODELS / "NAT" / family
        target.mkdir(parents=True, exist_ok=True)
        if key not in bindings:
            bindings[key] = {spec["slot"]: write_natural_material(target, spec) for spec in surfaces[key]}
        lods = report[family + "__" + job["variant"]]
        for lod in lods:
            fbx = target / lod["file"]
            shutil.copyfile(Path(job["modelDir"]) / fbx.name, fbx)
            write_natural_fbx_meta(fbx, bindings[key])
            lod["fbxSha256"] = sha256(fbx)
        families.setdefault(target, []).append(dict(
            records[key], files=[lod["file"] for lod in lods],
            origin="generated", generator=generator, notes=generator_note, variant=job["variant"],
            sourceObject=job.get("object", "moss_01_*_LOD0 (cluster)"),
            dimensionsM=lods[0].get("dimensions"),
            lods=lods, materials=surfaces[key]))
    for target, sets in families.items():
        (target / "model-source.json").write_text(json.dumps({"sets": sets}, indent=2) + "\n", encoding="utf-8")
        write_meta_tree(target)


def ground_rocks(blender: Path) -> None:
    catalog = REPO / "Assets/Resources/RegionMap3D/GroundRockCatalog.json"
    kit = json.loads(catalog.read_text(encoding="utf-8"))
    props = json.loads((REPO / "docs/02_design/environment-props-catalog.json").read_text(encoding="utf-8-sig"))
    candidates = {p["id"] for p in props["props"] if p["lifecycle"] == "candidate" and p["domain"] == "NAT"}
    parts = kit["parts"]
    groups = {"Massive", "Layered", "Friable"}
    if {p["lithology"] for p in parts} != groups or len({p["id"] for p in parts}) != len(parts):
        raise ValueError("Expected three lithologies and unique ground rock ids")
    wall = kit["wall"]
    if (wall["socketLithologies"] != ["Massive", "Layered"] or wall["joinPitchM"] != wall["widthM"]
            or min(wall["backEmbedM"], wall["topEmbedM"]) <= 0):
        raise ValueError("Incompatible DS-017 sockets")
    for group in groups:
        rows = [p for p in parts if p["lithology"] == group]
        for role, count in (("wall", 2), ("outcrop", 3)):
            shapes = {(p["source"], tuple(p.get("window", []))) for p in rows if p["role"] == role}
            if len(shapes) < count:
                raise ValueError(f"Missing distinct {group} {role} variants")
        if sorted(p["spanM"] for p in rows if p["role"] == "debris") != [0.24, 0.55, 1.1]:
            raise ValueError(f"Missing {group} talus sizes")
    orientations = {"wall": "contour", "outcrop": "bedding", "debris": "downslope"}
    for p in parts:
        family, variant = p["source"].split("/")
        stem = variant if "__" in variant else f"{family}__{variant}"
        source = MODELS / "NAT" / family / (stem + "_lod0.fbx")
        if (family not in candidates or family == "nat_river_pebble_patch" or not source.is_file()
                or p["lifecycle"] != "candidate" or p["orientation"] != orientations[p["role"]]
                or not p["id"].replace("_", "").isalnum()):
            raise ValueError(f"Invalid candidate {p['id']} from {source}")
        p["input"] = str(source)
    out = Path("D:/AI-Runs/VastCore/ground-state/VGS-011")
    out.mkdir(parents=True, exist_ok=True)
    job = out / "ground-rocks.json"
    job.write_text(json.dumps(kit, indent=2), encoding="utf-8")
    run_blender(blender, REPO / "scripts/blender/build_asset_kit_rocks.py", ["ground-rocks", str(job)])


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("step", choices=("fetch", "rocks", "rock-kit", "decals", "meta", "records", "track-a2",
                                         "granite", "conifers", "fetch-plants", "meadow-plants", "forest-floor", "ground-rocks", "all"))
    parser.add_argument("--cache", type=Path, default=DEFAULT_CACHE)
    parser.add_argument("--blender", type=Path, default=DEFAULT_BLENDER)
    parser.add_argument("--alpine-sources", type=Path, default=ALPINE_SOURCES, help="Track A2 AlpineRiver source-assets folder")
    parser.add_argument("--tiles-only", action="store_true", help="conifers: render the card atlas only")
    parser.add_argument("--only", default="", help="Limit rock operations to these comma-separated Poly Haven ids")
    args = parser.parse_args()
    if args.step == "ground-rocks":
        if args.only or args.tiles_only:
            parser.error("ground-rocks validates the complete kit")
        ground_rocks(args.blender)
        return 0
    if args.step == "forest-floor":
        if args.only or args.tiles_only:
            parser.error("forest-floor uses the fixed VFR-010 selection")
        forest_floor(args.cache, args.blender)
        return 0
    if args.step == "meadow-plants":
        if args.only or args.tiles_only:
            parser.error("meadow-plants uses the fixed VPR-011 selection")
        meadow_plants(args.cache, args.blender)
        return 0
    if args.step == "fetch-plants":
        if args.only:
            parser.error("--only is for rock operations")
        fetch_plants(args.cache)
        return 0
    ids = {asset_id.strip() for asset_id in args.only.split(",")} if args.only else set()
    unknown = ids - {rock["id"] for rock in ROCKS}
    if unknown:
        parser.error(f"unknown rock ID(s): {', '.join(sorted(unknown))}")
    selected = [rock for rock in ROCKS if not ids or rock["id"] in ids]
    if args.step == "rock-kit":
        fetch_rocks(args.cache, selected)
        rocks(args.cache, args.blender, selected)
        rock_records(args.cache, selected)
        rock_meta(selected)
        return 0

    steps = ("fetch", "rocks", "decals", "records", "meta") if args.step == "all" else (args.step,)
    for step in steps:
        if step == "fetch":
            fetch_rocks(args.cache, selected)
            fetch_decals(args.cache)
        elif step == "rocks":
            rocks(args.cache, args.blender, selected)
        elif step == "decals":
            decals(args.cache, args.blender)
        elif step == "meta":
            rock_meta(selected)
            if (TEXTURES / "DEC").is_dir():
                write_meta_tree(TEXTURES / "DEC")
        elif step == "records":
            rock_records(args.cache, selected)
            decal_records(args.cache)
        elif step == "track-a2":
            track_a2(args.cache, args.blender, args.alpine_sources)
        elif step == "granite":
            granite(args.cache, args.blender)
        elif step == "conifers":
            conifers(args.cache, args.blender, args.tiles_only)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
