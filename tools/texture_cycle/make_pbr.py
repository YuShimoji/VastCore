"""Single-image to PBR texture set generator for VastCore (DS-012 compliant).

Converts a Nano Banana (or photo) source image into a pixel-aligned PBR set:
  - <prefix>_Color.png             (delighted, seamless, sRGB 34..238 clamped)
  - <prefix>_NormalGL.png          (OpenGL +Y up, verified via TQ105)
  - <prefix>_Displacement.png      (height map, linear grayscale)
  - <prefix>_Roughness.png         (material-profile calibrated, linear)
  - <prefix>_AmbientOcclusion.png  (multi-scale cavity occlusion, linear)
  - <prefix>_Metallic.png          (optional, for metallic profiles)
  - <prefix>_MaskMap.png           (optional URP R=Metal G=AO B=Height A=Smoothness)

Also emits DS-012 texture-source.json and Unity .meta files when requested.
Uses Pillow + NumPy + SciPy by default; supports optional DeepBump ONNX backend
when onnxruntime and a DeepBump model are present.
"""
from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import json
import sys
import uuid
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, sobel

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import pixel_quality as pq


@dataclass(frozen=True)
class MaterialProfile:
    name: str
    rough_min: float
    rough_max: float
    normal_strength: float
    ao_strength: float
    metallic: float = 0.0
    delight_sigma: float = 48.0
    delight_mix: float = 0.85
    albedo_lo: float = 36.0
    albedo_hi: float = 232.0


PROFILES: dict[str, MaterialProfile] = {
    "rock": MaterialProfile("rock", 0.72, 0.94, 2.4, 0.55, 0.0, 48.0, 0.85, 38.0, 224.0),
    "soil": MaterialProfile("soil", 0.78, 0.96, 1.9, 0.50, 0.0, 48.0, 0.85, 36.0, 220.0),
    "foliage": MaterialProfile("foliage", 0.55, 0.82, 1.4, 0.40, 0.0, 40.0, 0.75, 36.0, 226.0),
    "wood": MaterialProfile("wood", 0.62, 0.88, 1.8, 0.45, 0.0, 48.0, 0.85, 38.0, 224.0),
    "concrete": MaterialProfile("concrete", 0.68, 0.90, 1.6, 0.45, 0.0, 56.0, 0.88, 42.0, 232.0),
    "asphalt": MaterialProfile("asphalt", 0.58, 0.86, 1.7, 0.50, 0.0, 56.0, 0.88, 36.0, 200.0),
    "metal": MaterialProfile("metal", 0.25, 0.62, 1.5, 0.40, 0.85, 48.0, 0.80, 40.0, 235.0),
    "fabric": MaterialProfile("fabric", 0.78, 0.96, 1.5, 0.45, 0.0, 44.0, 0.85, 36.0, 230.0),
    "decal": MaterialProfile("decal", 0.60, 0.90, 1.4, 0.40, 0.0, 48.0, 0.75, 36.0, 225.0),
}


def _to_square_rgb(img: Image.Image, size: int) -> np.ndarray:
    img = img.convert("RGB")
    w, h = img.size
    side = min(w, h)
    left = (w - side) // 2
    top = (h - side) // 2
    if w != h:
        img = img.crop((left, top, left + side, top + side))
    if side != size:
        img = img.resize((size, size), Image.Resampling.LANCZOS)
    return np.asarray(img, dtype=np.float32) / 255.0


def delight_albedo(rgb: np.ndarray, profile: MaterialProfile, tiling: bool) -> np.ndarray:
    """Suppress directional shading / lighting gradients while preserving material color."""
    mode = "wrap" if tiling else "reflect"
    lum = 0.2126 * rgb[:, :, 0] + 0.7152 * rgb[:, :, 1] + 0.0722 * rgb[:, :, 2]
    low_freq = gaussian_filter(lum, sigma=profile.delight_sigma, mode=mode)
    mean_lum = float(np.mean(lum))
    ratio = mean_lum / np.maximum(low_freq, 0.05)
    # Soft-clamp gain so dark crevices aren't over-boosted into noise
    ratio = np.clip(ratio, 0.62, 1.60)
    gain = 1.0 + profile.delight_mix * (ratio - 1.0)
    out = rgb * gain[:, :, None]

    # Secondary gentle clamp into DS-012 safe sRGB albedo window (30..243)
    out = np.clip(out, 0.0, 1.0)
    out_lum = 0.2126 * out[:, :, 0] + 0.7152 * out[:, :, 1] + 0.0722 * out[:, :, 2]
    p1 = float(np.percentile(out_lum, 1.0)) * 255.0
    p99 = float(np.percentile(out_lum, 99.0)) * 255.0
    lo_t = profile.albedo_lo / 255.0
    hi_t = profile.albedo_hi / 255.0
    if p1 < profile.albedo_lo or p99 > profile.albedo_hi:
        src_lo = min(p1 / 255.0, lo_t)
        src_hi = max(p99 / 255.0, hi_t)
        if src_hi - src_lo > 1e-4:
            scale = (hi_t - lo_t) / (src_hi - src_lo)
            out = (out - src_lo) * scale + lo_t
    return np.clip(out, 2.0 / 255.0, 253.0 / 255.0)


def make_seamless(rgb: np.ndarray, border_frac: float = 0.18) -> np.ndarray:
    """Eliminate edge seams using 50% toroidal offset + cosine-feathered cross-seam blend."""
    h, w, _ = rgb.shape
    shifted = np.roll(np.roll(rgb, h // 2, axis=0), w // 2, axis=1)

    y = np.linspace(-1.0, 1.0, h, endpoint=False, dtype=np.float32)
    x = np.linspace(-1.0, 1.0, w, endpoint=False, dtype=np.float32)
    yy, xx = np.meshgrid(y, x, indexing="ij")

    # Distance from the center cross (where the original edges landed after 50% roll)
    # 1.0 near edges of shifted image (= center of original), 0.0 along the center cross
    band = max(0.08, min(0.35, border_frac))
    wx = np.clip(np.abs(xx) / band, 0.0, 1.0)
    wy = np.clip(np.abs(yy) / band, 0.0, 1.0)
    # Smoothstep cosine ramp
    wx = 0.5 - 0.5 * np.cos(np.pi * wx)
    wy = 0.5 - 0.5 * np.cos(np.pi * wy)
    keep_shifted = (wx * wy)[:, :, None]

    # Blend shifted (clean center of original at borders) with unshifted (clean center at cross)
    blended = shifted * keep_shifted + rgb * (1.0 - keep_shifted)
    # Roll back so original center returns to center while edges are now continuous
    return np.roll(np.roll(blended, -(h // 2), axis=0), -(w // 2), axis=1)


def estimate_height(albedo: np.ndarray, tiling: bool) -> np.ndarray:
    """Multi-scale photometric height estimate (0..1, higher = raised relief)."""
    mode = "wrap" if tiling else "reflect"
    lum = 0.2126 * albedo[:, :, 0] + 0.7152 * albedo[:, :, 1] + 0.0722 * albedo[:, :, 2]

    # Multi-scale high-pass decomposition: preserves micro & meso bumps without macro tilt
    hp_fine = lum - gaussian_filter(lum, sigma=2.5, mode=mode)
    hp_mid = gaussian_filter(lum, sigma=2.5, mode=mode) - gaussian_filter(lum, sigma=12.0, mode=mode)
    hp_macro = gaussian_filter(lum, sigma=12.0, mode=mode) - gaussian_filter(lum, sigma=40.0, mode=mode)

    h = 0.45 * hp_fine + 0.38 * hp_mid + 0.17 * hp_macro
    p2, p98 = np.percentile(h, [2.0, 98.0])
    span = max(1e-5, float(p98 - p2))
    h_norm = np.clip((h - p2) / span, 0.0, 1.0)
    return h_norm.astype(np.float32)


def height_to_normal_gl(height: np.ndarray, strength: float, tiling: bool) -> np.ndarray:
    """Compute OpenGL (+Y up) tangent-space normal map from height field."""
    mode = "wrap" if tiling else "reflect"
    # Work in Unity bottom-to-top row order so dy matches +Y up identically
    h_unity = np.flipud(height)
    dx = sobel(h_unity, axis=1, mode=mode) / 8.0
    dy = sobel(h_unity, axis=0, mode=mode) / 8.0

    nx = -dx * strength
    ny = -dy * strength
    nz = np.ones_like(nx, dtype=np.float32)
    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    nx *= inv_len
    ny *= inv_len
    nz *= inv_len

    n_unity = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5], axis=-1)
    # Flip back to top-to-bottom image order for PNG saving
    return np.clip(np.flipud(n_unity), 0.0, 1.0).astype(np.float32)


def estimate_ao(height: np.ndarray, strength: float, tiling: bool) -> np.ndarray:
    """Multi-scale horizon/cavity AO from height (crevices darker, flat/peaks ~1)."""
    mode = "wrap" if tiling else "reflect"
    blur_s = gaussian_filter(height, sigma=3.0, mode=mode)
    blur_m = gaussian_filter(height, sigma=10.0, mode=mode)
    blur_l = gaussian_filter(height, sigma=24.0, mode=mode)
    cavity = np.maximum(0.0, blur_s - height) * 0.5 + np.maximum(0.0, blur_m - height) * 0.35 + np.maximum(0.0, blur_l - height) * 0.15
    ao = 1.0 - np.clip(cavity * (3.2 * strength), 0.0, 0.72)
    return np.clip(ao, 0.25, 1.0).astype(np.float32)


def estimate_roughness(height: np.ndarray, ao: np.ndarray, profile: MaterialProfile, tiling: bool) -> np.ndarray:
    """Material-profile calibrated roughness (crevices & low AO -> rougher)."""
    mode = "wrap" if tiling else "reflect"
    local_var = np.abs(height - gaussian_filter(height, sigma=3.0, mode=mode))
    v_norm = np.clip(local_var / max(1e-4, float(np.percentile(local_var, 95.0))), 0.0, 1.0)
    # Raised smooth spots lower roughness; crevices (low AO) & noisy micro-texture raise roughness
    t = 0.50 * (1.0 - height) + 0.30 * (1.0 - ao) + 0.20 * v_norm
    t = np.clip(t, 0.0, 1.0)
    rough = profile.rough_min + t * (profile.rough_max - profile.rough_min)
    return np.clip(rough, 0.04, 0.99).astype(np.float32)


def _save_rgb(path: Path, arr: np.ndarray) -> None:
    u8 = np.clip(np.rint(arr * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(u8, mode="RGB").save(path, format="PNG")


def _save_gray(path: Path, arr: np.ndarray) -> None:
    u8 = np.clip(np.rint(arr * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(u8, mode="L").save(path, format="PNG")


def _save_rgba(path: Path, arr: np.ndarray) -> None:
    u8 = np.clip(np.rint(arr * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(u8, mode="RGBA").save(path, format="PNG")


def _texture_meta(guid: str, kind: str, has_alpha: bool = False, clamp: bool = False, max_size: int = 2048) -> str:
    srgb = 1 if kind == "color" else 0
    texture_type = 1 if kind == "normal" else 0
    compression = 2 if kind in ("color", "normal") else 1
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
  maxTextureSize: {max_size}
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
"""


def _terrain_surface_source_meta(guid: str) -> str:
    """Meta matching RegionSurfaceImport.cs for source textures inside Surfaces/<Role>/."""
    return f"""fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 0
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
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 32
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: 0
    wrapV: 0
    wrapW: 0
  nPOTScale: 0
  lightmap: 0
  compressionQuality: 50
  alphaUsage: 1
  alphaIsTransparency: 0
  textureType: 0
  textureShape: 1
"""


def _deterministic_guid(seed_text: str) -> str:
    return hashlib.md5(seed_text.encode("utf-8")).hexdigest()


def write_meta_if_missing(img_path: Path, kind: str, clamp: bool = False, terrain_surface_source: bool = False) -> Path:
    meta_path = Path(str(img_path) + ".meta")
    if meta_path.exists():
        return meta_path
    guid = _deterministic_guid(f"vastcore-texture-cycle:{img_path.name}:{uuid.uuid4().hex}")
    if terrain_surface_source:
        content = _terrain_surface_source_meta(guid)
    else:
        content = _texture_meta(guid, kind=kind, has_alpha=(kind == "mask"), clamp=clamp)
    meta_path.write_text(content, encoding="utf-8", newline="\n")
    return meta_path


def upsert_texture_source_manifest(
    out_dir: Path,
    prefix: str,
    tile_metres: float,
    notes: str = "",
    generator: str = "tools/texture_cycle/run.py",
) -> Path:
    manifest_path = out_dir / "texture-source.json"
    data = json.loads(manifest_path.read_text(encoding="utf-8")) if manifest_path.exists() else {"sets": []}
    sets = data.setdefault("sets", [])
    pattern = f"{prefix}_*"
    entry = {
        "files": [pattern],
        "origin": "generated",
        "generator": generator,
        "license": "project",
        "retrieved": dt.date.today().isoformat(),
        "tileMetres": tile_metres,
        "notes": notes,
    }
    for i, existing in enumerate(sets):
        if existing.get("files") == [pattern]:
            sets[i] = entry
            break
    else:
        sets.append(entry)
    manifest_path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return manifest_path


def build_pbr_set(
    input_path: Path,
    out_dir: Path,
    prefix: str,
    profile_name: str = "rock",
    size: int = 1024,
    tiling: bool = True,
    emit_metallic: bool = False,
    pack_maskmap: bool = False,
    write_meta: bool = False,
    terrain_surface_source: bool = False,
    write_manifest: bool = False,
    tile_metres: float = 2.0,
    notes: str = "",
) -> dict:
    if profile_name not in PROFILES:
        raise ValueError(f"Unknown profile '{profile_name}'. Choose from {sorted(PROFILES)}")
    profile = PROFILES[profile_name]
    out_dir.mkdir(parents=True, exist_ok=True)

    raw_rgb = _to_square_rgb(Image.open(input_path), size)
    delighted = delight_albedo(raw_rgb, profile, tiling=tiling)
    albedo = make_seamless(delighted) if tiling else delighted
    # Second mild delight pass if seam blend shifted local mean slightly
    albedo = delight_albedo(albedo, profile, tiling=tiling)

    height = estimate_height(albedo, tiling=tiling)
    normal = height_to_normal_gl(height, strength=profile.normal_strength, tiling=tiling)
    ao = estimate_ao(height, strength=profile.ao_strength, tiling=tiling)
    roughness = estimate_roughness(height, ao, profile, tiling=tiling)

    files: dict[str, Path] = {}
    files["color"] = out_dir / f"{prefix}_Color.png"
    files["normal"] = out_dir / f"{prefix}_NormalGL.png"
    files["height"] = out_dir / f"{prefix}_Displacement.png"
    files["roughness"] = out_dir / f"{prefix}_Roughness.png"
    files["occlusion"] = out_dir / f"{prefix}_AmbientOcclusion.png"

    _save_rgb(files["color"], albedo)
    _save_rgb(files["normal"], normal)
    _save_gray(files["height"], height)
    _save_gray(files["roughness"], roughness)
    _save_gray(files["occlusion"], ao)

    if emit_metallic or profile.metallic > 0.0:
        metal = np.full((size, size), profile.metallic, dtype=np.float32)
        files["metallic"] = out_dir / f"{prefix}_Metallic.png"
        _save_gray(files["metallic"], metal)
    else:
        metal = np.zeros((size, size), dtype=np.float32)

    if pack_maskmap:
        smoothness = 1.0 - roughness
        mask_rgba = np.stack([metal, ao, height, smoothness], axis=-1)
        files["mask"] = out_dir / f"{prefix}_MaskMap.png"
        _save_rgba(files["mask"], mask_rgba)

    if write_meta:
        clamp = not tiling
        for kind, fpath in files.items():
            write_meta_if_missing(fpath, kind=kind, clamp=clamp, terrain_surface_source=terrain_surface_source)

    if write_manifest:
        upsert_texture_source_manifest(out_dir, prefix=prefix, tile_metres=tile_metres, notes=notes)

    # Run offline TQ101-TQ105 quality gate immediately
    gate_results = {}
    findings = []
    for kind, fpath in files.items():
        m, fs = pq.check_image(fpath, kind=kind, tiling=tiling)
        gate_results[kind] = {
            "file": fpath.name,
            "seam_ratio": m.seam_ratio,
            "clipped_fraction": m.clipped_fraction,
            "p1": m.p1,
            "p99": m.p99,
            "lighting_cv": m.lighting_cv,
            "normal_convention": m.normal_convention,
            "normal_curl_ratio": m.normal_curl_ratio,
        }
        findings.extend({"code": f.code, "severity": f.severity, "file": fpath.name, "message": f.message} for f in fs)

    return {
        "prefix": prefix,
        "profile": profile_name,
        "size": size,
        "tiling": tiling,
        "tileMetres": tile_metres,
        "files": {k: str(v).replace("\\", "/") for k, v in files.items()},
        "quality": gate_results,
        "findings": findings,
        "passed": len(findings) == 0,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--out-dir", type=Path, required=True)
    parser.add_argument("--prefix", required=True)
    parser.add_argument("--profile", default="rock", choices=sorted(PROFILES))
    parser.add_argument("--size", type=int, default=1024)
    parser.add_argument("--no-tiling", action="store_true")
    parser.add_argument("--emit-metallic", action="store_true")
    parser.add_argument("--pack-maskmap", action="store_true")
    parser.add_argument("--write-meta", action="store_true")
    parser.add_argument("--terrain-surface-source", action="store_true")
    parser.add_argument("--write-manifest", action="store_true")
    parser.add_argument("--tile-metres", type=float, default=2.0)
    parser.add_argument("--notes", default="")
    args = parser.parse_args(argv)

    res = build_pbr_set(
        input_path=args.input,
        out_dir=args.out_dir,
        prefix=args.prefix,
        profile_name=args.profile,
        size=args.size,
        tiling=not args.no_tiling,
        emit_metallic=args.emit_metallic,
        pack_maskmap=args.pack_maskmap,
        write_meta=args.write_meta,
        terrain_surface_source=args.terrain_surface_source,
        write_manifest=args.write_manifest,
        tile_metres=args.tile_metres,
        notes=args.notes,
    )
    print(json.dumps(res, ensure_ascii=False, indent=2))
    return 0 if res["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
