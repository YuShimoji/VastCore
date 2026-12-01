"""Batch asset kit: fetch CC0 scans and decals, normalize them in Blender, write Unity .meta and source records.

One table (ROCKS, DECALS) drives the whole batch, so a new kit is a new row and a rerun. No Unity is launched.

    python scripts/asset_kit_batch.py fetch              # Poly Haven glTF 2K + ambientCG 1K-PNG into the source cache
    python scripts/asset_kit_batch.py rocks              # Blender: real-scale pivot, LOD0/LOD1, original Poly Haven normals
    python scripts/asset_kit_batch.py rock-kit           # fetch and rebuild rock FBX, textures, source records and .meta only
    python scripts/asset_kit_batch.py decals             # ambientCG decals + Blender-baked generated decals (RGBA PBR)
    python scripts/asset_kit_batch.py meta               # Unity .meta and rock material bindings (DS-012 import defaults)
    python scripts/asset_kit_batch.py records            # model-source.json / texture-source.json rows
    python scripts/asset_kit_batch.py track-a2           # CC0 cliff, pebble and foliage pairs + layout parts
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
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
DEFAULT_BLENDER = Path(r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe")
DEFAULT_CACHE = Path("D:/AI-Runs/VastCore/asset-kit-sources")
ALPINE_SOURCES = Path("D:/AI-Runs/VastCore/environment-packages/AlpineRiver/vignette/source-assets")
USER_AGENT = "VastCore-asset-kit/1.0"
MODELS = REPO / "Assets/Art/Models"
TEXTURES = REPO / "Assets/Art/Textures"
RETRIEVED = "2026-12-01"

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


def fetch_url(url: str, dest: Path) -> None:
    if dest.is_file() and dest.stat().st_size > 0:
        return
    dest.parent.mkdir(parents=True, exist_ok=True)
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    tmp = dest.with_suffix(dest.suffix + ".part")
    with urllib.request.urlopen(request, timeout=300) as response, open(tmp, "wb") as out:
        shutil.copyfileobj(response, out)
    tmp.replace(dest)
    print(f"  fetched {dest.name} ({dest.stat().st_size / 1e6:.1f} MB)")


def fetch_json(url: str) -> dict:
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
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


def natural_surfaces(cache: Path, source: Path, out: Path, asset_id: str, origins: dict[str, str]) -> tuple[dict, list[dict]]:
    """Keep the photographed UVs and publish explicit RegionProp material slots for layout.json."""
    from PIL import Image

    def surface(key, color, normal, arm=None, *, ao=None, rough=None, cutout=False):
        prefix = f"{key}_"
        maps = {"color": prefix + ("Color.png" if cutout else "Color.jpg"),
                "normal": prefix + "NormalGL.jpg", "roughness": prefix + "arm.png"}
        paths = {name: f"Assets/Art/Textures/NAT/{asset_id}/{file}" for name, file in maps.items()}
        for name, image in (("color", color), ("normal", normal)):
            if image.is_relative_to(REPO):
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


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("step", choices=("fetch", "rocks", "rock-kit", "decals", "meta", "records", "track-a2", "all"))
    parser.add_argument("--cache", type=Path, default=DEFAULT_CACHE)
    parser.add_argument("--blender", type=Path, default=DEFAULT_BLENDER)
    parser.add_argument("--alpine-sources", type=Path, default=ALPINE_SOURCES, help="Track A2 AlpineRiver source-assets folder")
    parser.add_argument("--only", default="", help="Limit rock operations to these comma-separated Poly Haven ids")
    args = parser.parse_args()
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
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
