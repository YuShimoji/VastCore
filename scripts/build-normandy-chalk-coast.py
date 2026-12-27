"""Author NormandyChalkCoast PBR textures, Track A chalk cliff kit, and Track C package layout.

Multi-design experiment anchored to 4 reference-linked Nano Banana concept views:
  - Design A (hero ground):       D:/AI-Runs/VastCore/normandy-chalk-coast-exp/designs/design-a-hero.png
  - Design B (aerial oblique):    D:/AI-Runs/VastCore/normandy-chalk-coast-exp/designs/design-b-aerial.png
  - Design C (cliff/flint close): D:/AI-Runs/VastCore/normandy-chalk-coast-exp/designs/design-c-cliff-detail.png
  - Design D (shingle/swash):     D:/AI-Runs/VastCore/normandy-chalk-coast-exp/designs/design-d-beach-turf-detail.png

Usage:
  # 1. Generate 2K chalk/flint & flint-shingle PBR sets (requires venv with pillow + numpy)
  <venv>/python.exe scripts/build-normandy-chalk-coast.py --textures-only

  # 2. Build Track A shared kit (Assets/Art/Models/NAT/nat_chalk_cliff/)
  blender -b -t 4 --python scripts/build-normandy-chalk-coast.py -- --kit-only

  # 3. Build Track C package (Assets/Art/EnvironmentPackages/NormandyChalkCoast)
  blender -b -t 4 --python scripts/build-normandy-chalk-coast.py -- --output Assets/Art/EnvironmentPackages/NormandyChalkCoast
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import random
import struct
import sys
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAT_TEX = "Assets/Art/Textures/NAT"
NAT_MOD = "Assets/Art/Models/NAT"
DEC_TEX = "Assets/Art/Textures/DEC"

CHALK_TEX_DIR = ROOT / NAT_TEX / "normandy_chalk_cliff"
SHINGLE_TEX_DIR = ROOT / NAT_TEX / "normandy_chalk_shingle"
CHALK_TEX_PREFIX = f"{NAT_TEX}/normandy_chalk_cliff/normandy_chalk_cliff"
SHINGLE_TEX_PREFIX = f"{NAT_TEX}/normandy_chalk_shingle/normandy_chalk_shingle"

TURF = f"{NAT_TEX}/grassland_meadow_turf/Grass005_1K-JPG"
LOAM = f"{NAT_TEX}/grassland_loam_soil/Ground009_1K-JPG"
WET_BASE_ROCK = f"{NAT_TEX}/rock_face_01/rock_face_01"

KIT_CATALOG = "nat_chalk_cliff"
KIT_DIR = ROOT / NAT_MOD / KIT_CATALOG

TARGET_REF = "D:/AI-Runs/VastCore/normandy-chalk-coast-exp/target.jpg"
ORIGINAL = "VastCore original mesh; Blender 5.2 authoring in scripts/build-normandy-chalk-coast.py"
SCAN_SRC = "Poly Haven CC0 photogrammetry scan via Track A asset kit (scripts/asset_kit_batch.py)"


# ---------------------------------------------------------------- helpers (pure python)

def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def smooth(low: float, high: float, value: float) -> float:
    t = max(0.0, min(1.0, (value - low) / (high - low)))
    return t * t * (3.0 - 2.0 * t)


def clamp(v: float, lo: float = 0.0, hi: float = 1.0) -> float:
    return max(lo, min(hi, v))


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def write_json(path: Path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


# ---------------------------------------------------------------- PBR Texture Synthesizer (PIL + numpy)

def _fbm_tileable(h: int, w: int, octaves: list[tuple[int, int, float]], seed: int = 0):
    """Generate smooth tileable 2D FBM noise in [0, 1] using bilinear upsampling of periodic grids."""
    import numpy as np

    rng = np.random.default_rng(seed)
    acc = np.zeros((h, w), dtype=np.float32)
    weight_sum = 0.0
    yy = np.linspace(0.0, 1.0, h, endpoint=False, dtype=np.float32)
    xx = np.linspace(0.0, 1.0, w, endpoint=False, dtype=np.float32)
    for gy, gx, amp in octaves:
        grid = rng.random((gy, gx), dtype=np.float32)
        fy = yy * gy
        fx = xx * gx
        y0 = np.floor(fy).astype(np.int32) % gy
        x0 = np.floor(fx).astype(np.int32) % gx
        y1 = (y0 + 1) % gy
        x1 = (x0 + 1) % gx
        ty = (fy - np.floor(fy))
        tx = (fx - np.floor(fx))
        ty = ty * ty * (3.0 - 2.0 * ty)
        tx = tx * tx * (3.0 - 2.0 * tx)
        v00 = grid[np.ix_(y0, x0)]
        v01 = grid[np.ix_(y0, x1)]
        v10 = grid[np.ix_(y1, x0)]
        v11 = grid[np.ix_(y1, x1)]
        layer = (v00 * (1 - tx)[None, :] + v01 * tx[None, :]) * (1 - ty)[:, None] + \
                (v10 * (1 - tx)[None, :] + v11 * tx[None, :]) * ty[:, None]
        acc += layer * amp
        weight_sum += amp
    return acc / max(weight_sum, 1e-6)


def _height_to_normal_gl(height, strength: float = 2.0):
    """Convert periodic height array [0,1] into tangent-space OpenGL normal uint8 RGB."""
    import numpy as np

    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5 * strength
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5 * strength
    # OpenGL: +X right, +Y up (array row increases downward so negate dy)
    nx = -dx
    ny = dy
    nz = np.ones_like(height)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    rgb = np.stack([nx * inv * 0.5 + 0.5, ny * inv * 0.5 + 0.5, nz * inv * 0.5 + 0.5], axis=-1)
    return np.clip(rgb * 255.0, 0, 255).astype(np.uint8)


def _blend_normals(n_base, n_add, weight: float = 0.65):
    import numpy as np

    a = n_base.astype(np.float32) / 255.0 * 2.0 - 1.0
    b = n_add.astype(np.float32) / 255.0 * 2.0 - 1.0
    # RNM-lite: add xy slopes, preserve z
    out = np.empty_like(a)
    out[..., 0] = a[..., 0] + b[..., 0] * weight
    out[..., 1] = a[..., 1] + b[..., 1] * weight
    out[..., 2] = np.maximum(0.15, a[..., 2] * (1.0 - 0.15 * weight) + b[..., 2] * (0.15 * weight))
    inv = 1.0 / np.sqrt(np.sum(out * out, axis=-1, keepdims=True) + 1e-8)
    return np.clip((out * inv * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)


def generate_textures():
    """Synthesize Normandy chalk/flint cliff PBR & flint shingle PBR using existing CC0 2K bases."""
    import numpy as np
    from PIL import Image

    CHALK_TEX_DIR.mkdir(parents=True, exist_ok=True)
    SHINGLE_TEX_DIR.mkdir(parents=True, exist_ok=True)

    # --- 1. normandy_chalk_cliff (2K, tileMetres=10.0 -> 204.8 px/m >= 128) ---
    # Use seamless tileable rock_boulder_cracked (1K -> 2K periodic) instead of UV-island cliff scan atlas
    # to eliminate any polygonal UV seam patches on bright chalk faces.
    h, w = 2048, 2048
    src_dir = ROOT / "Assets/Resources/RegionMap3D/Surfaces/Cliff"
    c1_col = np.asarray(Image.open(src_dir / "rock_boulder_cracked_diff_1k.jpg").convert("RGB").resize((w, h), Image.Resampling.BICUBIC), dtype=np.float32) / 255.0
    c1_nor = np.asarray(Image.open(src_dir / "rock_boulder_cracked_nor_gl_1k.jpg").convert("RGB").resize((w, h), Image.Resampling.BICUBIC), dtype=np.uint8)
    c1_rgh = np.asarray(Image.open(src_dir / "rock_boulder_cracked_rough_1k.jpg").convert("L").resize((w, h), Image.Resampling.BICUBIC), dtype=np.float32) / 255.0
    c1_ao = np.asarray(Image.open(src_dir / "rock_boulder_cracked_ao_1k.jpg").convert("L").resize((w, h), Image.Resampling.BICUBIC), dtype=np.float32) / 255.0

    # Tileable chalk micro-grain & macro tonal variation (Design C: matte ivory-cream chalk)
    lum = 0.2126 * c1_col[..., 0] + 0.7152 * c1_col[..., 1] + 0.0722 * c1_col[..., 2]
    lum_norm = np.clip((lum - 0.14) / 0.58, 0.0, 1.0)
    micro_noise = _fbm_tileable(h, w, [(64, 64, 0.35), (192, 192, 0.35), (512, 512, 0.30)], seed=107)
    fine_noise = _fbm_tileable(h, w, [(16, 16, 0.45), (48, 48, 0.55)], seed=101)
    macro_noise = _fbm_tileable(h, w, [(3, 3, 0.50), (8, 8, 0.50)], seed=202)
    # Controlled alabaster-chalk palette (Linear-safe, avoids white blowout under direct afternoon sun)
    chalk_base = np.stack([
        0.58 + 0.16 * lum_norm + 0.08 * (fine_noise - 0.5) + 0.07 * (macro_noise - 0.5) + 0.04 * (micro_noise - 0.5),
        0.56 + 0.15 * lum_norm + 0.08 * (fine_noise - 0.5) + 0.07 * (macro_noise - 0.5) + 0.04 * (micro_noise - 0.5),
        0.51 + 0.14 * lum_norm + 0.07 * (fine_noise - 0.5) + 0.06 * (macro_noise - 0.5) + 0.04 * (micro_noise - 0.5),
    ], axis=-1)

    # Irregular sedimentary bedding planes (avoid uniform sin stripes!)
    y_norm = np.linspace(0.0, 1.0, h, endpoint=False, dtype=np.float32)[:, None]
    x_norm = np.linspace(0.0, 1.0, w, endpoint=False, dtype=np.float32)[None, :]
    warp_y = y_norm + 0.010 * (macro_noise - 0.5) + 0.003 * (fine_noise - 0.5)
    bed_rng = np.random.default_rng(707)
    bed_shade = np.ones((h, w), dtype=np.float32)
    bed_height = np.zeros((h, w), dtype=np.float32)
    bed_positions = sorted(bed_rng.uniform(0.02, 0.98, size=26))
    for bp in bed_positions:
        bw = float(bed_rng.uniform(0.003, 0.011))
        depth_s = float(bed_rng.uniform(0.09, 0.25))
        d_y = np.abs(((warp_y - bp + 0.5) % 1.0) - 0.5)
        groove = np.exp(-(d_y / bw) ** 2) * (0.55 + 0.45 * fine_noise)
        bed_shade *= (1.0 - depth_s * groove)
        bed_height -= depth_s * groove * 1.6
    chalk_col = chalk_base * bed_shade[..., None]

    # Irregular dark-grey/black flint nodule strata bands (Design C: discontinuous lumpy flint pebbles embedded in chalk)
    band_specs = [
        (0.06, 0.009, 0.95),
        (0.17, 0.006, 0.72),
        (0.27, 0.013, 1.00),
        (0.39, 0.008, 0.85),
        (0.52, 0.012, 1.00),
        (0.65, 0.007, 0.76),
        (0.76, 0.014, 1.00),
        (0.88, 0.008, 0.82),
        (0.95, 0.006, 0.70),
    ]
    flint_nodules = _fbm_tileable(h, w, [(48, 128, 0.45), (128, 320, 0.55)], seed=303)
    flint_gaps = _fbm_tileable(h, w, [(4, 14, 0.65), (10, 32, 0.35)], seed=304)
    flint_mask = np.zeros((h, w), dtype=np.float32)
    for bc, bw, bstr in band_specs:
        d_y = np.abs(((warp_y - bc + 0.5) % 1.0) - 0.5)
        thick_var = bw * (0.55 + 0.95 * flint_gaps)
        band = np.clip(1.0 - d_y / thick_var, 0.0, 1.0) ** 1.25
        nodule_cut = np.clip((flint_nodules - 0.36) * 4.2, 0.0, 1.0)
        gap_cut = np.clip((flint_gaps - 0.22) * 2.1, 0.0, 1.0)
        flint_mask = np.maximum(flint_mask, band * nodule_cut * (0.35 + 0.65 * gap_cut) * bstr)
    flint_mask = np.clip(flint_mask * 1.25, 0.0, 1.0)

    # Dark flint nodule colour (#15181C..#363C42)
    flint_col = np.stack([
        0.09 + 0.12 * flint_nodules,
        0.10 + 0.12 * flint_nodules,
        0.12 + 0.13 * flint_nodules,
    ], axis=-1)
    chalk_col = chalk_col * (1.0 - flint_mask[..., None] * 0.92) + flint_col * (flint_mask[..., None] * 0.92)

    # Vertical pale ochre/rust-tan rain streaks draining across strata (Design C: clustered organic stains)
    streak_x = _fbm_tileable(h, w, [(2, 18, 0.48), (4, 52, 0.32), (8, 128, 0.20)], seed=405)
    streak_y = _fbm_tileable(h, w, [(3, 6, 0.55), (10, 20, 0.45)], seed=406)
    streak_mask = np.clip((streak_x - 0.50) * 3.5, 0.0, 1.0) * (0.40 + 0.60 * streak_y)
    seep_zone = _fbm_tileable(h, w, [(1, 4, 0.65), (2, 8, 0.35)], seed=409)
    streak_mask *= np.clip((seep_zone - 0.24) * 1.9, 0.0, 1.0)
    crack_boost = np.clip((0.70 - c1_ao) * 1.7, 0.0, 1.0)
    ochre_mask = np.clip(streak_mask * 0.72 + crack_boost * 0.25, 0.0, 0.78) * (1.0 - flint_mask * 0.45)
    ochre_col = np.array([0.52, 0.38, 0.22], dtype=np.float32)
    chalk_col = chalk_col * (1.0 - ochre_mask[..., None]) + ochre_col * ochre_mask[..., None]

    # Ambient occlusion + chalk fracture relief
    chalk_ao = np.clip(c1_ao * 0.74 + 0.26 - 0.22 * (1.0 - bed_shade) - 0.24 * flint_mask, 0.18, 1.0)
    chalk_col *= (0.76 + 0.24 * chalk_ao[..., None])
    chalk_col = np.clip(chalk_col, 0.03, 0.78)

    # Roughness: chalk matte (0.85-0.97), flint nodules semi-glossy (0.42-0.58), rain streaks slightly lower
    chalk_rgh = np.clip(0.85 + 0.12 * c1_rgh + 0.04 * (micro_noise - 0.5) - 0.38 * flint_mask - 0.08 * ochre_mask, 0.36, 0.98)

    # Height -> extra strata + flint nodule + micro chalk pitting normal relief
    extra_h = bed_height + 1.05 * flint_mask * (0.45 + 0.55 * flint_nodules) + 0.18 * micro_noise
    extra_nor = _height_to_normal_gl(extra_h, strength=16.0)
    chalk_nor = _blend_normals(c1_nor, extra_nor, weight=0.72)

    chalk_arm = np.stack([chalk_ao, chalk_rgh, np.zeros_like(chalk_ao)], axis=-1)

    Image.fromarray(np.clip(chalk_col * 255.0, 0, 255).astype(np.uint8), "RGB").save(
        CHALK_TEX_DIR / "normandy_chalk_cliff_diff_2k.jpg", quality=92
    )
    Image.fromarray(chalk_nor, "RGB").save(
        CHALK_TEX_DIR / "normandy_chalk_cliff_nor_gl_2k.jpg", quality=93
    )
    Image.fromarray(np.clip(chalk_rgh * 255.0, 0, 255).astype(np.uint8), "L").save(
        CHALK_TEX_DIR / "normandy_chalk_cliff_rough_2k.jpg", quality=92
    )
    Image.fromarray(np.clip(chalk_ao * 255.0, 0, 255).astype(np.uint8), "L").save(
        CHALK_TEX_DIR / "normandy_chalk_cliff_ao_2k.jpg", quality=92
    )
    Image.fromarray(np.clip(chalk_arm * 255.0, 0, 255).astype(np.uint8), "RGB").save(
        CHALK_TEX_DIR / "normandy_chalk_cliff_arm_2k.jpg", quality=92
    )
    write_json(CHALK_TEX_DIR / "texture-source.json", {
        "sets": [
            {
                "files": [
                    "normandy_chalk_cliff_diff_2k.jpg",
                    "normandy_chalk_cliff_nor_gl_2k.jpg",
                    "normandy_chalk_cliff_rough_2k.jpg",
                    "normandy_chalk_cliff_ao_2k.jpg",
                    "normandy_chalk_cliff_arm_2k.jpg",
                ],
                "origin": "generated",
                "source": "Derived from Poly Haven CC0 rock_boulder_cracked (https://polyhaven.com/a/rock_boulder_cracked)",
                "license": "CC0-1.0",
                "author": "VastCore (derived from Poly Haven CC0)",
                "retrieved": "2026-12-27",
                "tileMetres": 10.0,
                "generator": "scripts/build-normandy-chalk-coast.py",
                "notes": "Seamless Normandy alabaster chalk cliff PBR anchored to Design C: ivory-cream matte chalk, irregular discontinuous flint nodule strata, clustered ochre rain seepage streaks, matte chalk roughness (0.85-0.97) vs flint (0.42-0.58)."
            }
        ]
    })

    # --- 2. normandy_chalk_shingle (2K, tileMetres=2.2 -> 930 px/m) ---
    # Re-tint ganges_river_pebbles to Normandy blue-grey / ivory-white / charcoal / pale-ochre galets (Design D)
    p_col = np.asarray(Image.open(ROOT / NAT_TEX / "ganges_river_pebbles/ganges_river_pebbles_Color.jpg").convert("RGB"), dtype=np.float32) / 255.0
    p_nor = np.asarray(Image.open(ROOT / NAT_TEX / "ganges_river_pebbles/ganges_river_pebbles_NormalGL.jpg").convert("RGB"), dtype=np.uint8)
    p_rgh = np.asarray(Image.open(ROOT / NAT_TEX / "ganges_river_pebbles/ganges_river_pebbles_Roughness.png").convert("L"), dtype=np.float32) / 255.0
    p_ao = np.asarray(Image.open(ROOT / NAT_TEX / "ganges_river_pebbles/ganges_river_pebbles_AmbientOcclusion.png").convert("L"), dtype=np.float32) / 255.0
    ph, pw, _ = p_col.shape

    plum = 0.2126 * p_col[..., 0] + 0.7152 * p_col[..., 1] + 0.0722 * p_col[..., 2]
    prgb_hue = p_col[..., 0] - p_col[..., 2]  # warm vs cool pebble selector
    peb_var = _fbm_tileable(ph, pw, [(28, 28, 0.55), (84, 84, 0.45)], seed=505)
    # Map luminance + original hue shift to: charcoal flint, blue-grey flint, ivory chalk pebble, rare pale ochre
    t_white = np.clip((plum - 0.54) * 2.8 + (peb_var - 0.52) * 0.5, 0.0, 1.0)
    t_dark = np.clip((0.36 - plum) * 2.8 + (0.42 - peb_var) * 0.4, 0.0, 1.0)
    t_ochre = np.clip((prgb_hue - 0.06) * 4.5, 0.0, 0.55) * (1.0 - t_dark)

    blue_grey = np.array([0.46, 0.49, 0.53], dtype=np.float32)
    ivory = np.array([0.82, 0.80, 0.75], dtype=np.float32)
    charcoal = np.array([0.21, 0.23, 0.26], dtype=np.float32)
    ochre_peb = np.array([0.66, 0.58, 0.43], dtype=np.float32)

    sh_col = blue_grey[None, None, :] * (0.72 + 0.55 * plum[..., None])
    sh_col = sh_col * (1.0 - t_white[..., None]) + ivory[None, None, :] * t_white[..., None]
    sh_col = sh_col * (1.0 - t_dark[..., None]) + charcoal[None, None, :] * t_dark[..., None]
    sh_col = sh_col * (1.0 - t_ochre[..., None]) + ochre_peb[None, None, :] * t_ochre[..., None]
    # Crisp crevice darkening from AO
    sh_col *= (0.42 + 0.58 * np.clip(p_ao, 0.0, 1.0)[..., None])
    sh_col = np.clip(sh_col, 0.03, 0.92)

    # Dry upper shingle roughness (0.58-0.88), slightly lower on rounded dark flint
    sh_rgh = np.clip(0.62 + 0.26 * p_rgh - 0.12 * t_dark, 0.42, 0.94)
    sh_arm = np.stack([p_ao, sh_rgh, np.zeros_like(p_ao)], axis=-1)

    Image.fromarray(np.clip(sh_col * 255.0, 0, 255).astype(np.uint8), "RGB").save(
        SHINGLE_TEX_DIR / "normandy_chalk_shingle_diff_2k.jpg", quality=92
    )
    Image.fromarray(p_nor, "RGB").save(
        SHINGLE_TEX_DIR / "normandy_chalk_shingle_nor_gl_2k.jpg", quality=93
    )
    Image.fromarray(np.clip(sh_rgh * 255.0, 0, 255).astype(np.uint8), "L").save(
        SHINGLE_TEX_DIR / "normandy_chalk_shingle_rough_2k.jpg", quality=92
    )
    Image.fromarray(np.clip(p_ao * 255.0, 0, 255).astype(np.uint8), "L").save(
        SHINGLE_TEX_DIR / "normandy_chalk_shingle_ao_2k.jpg", quality=92
    )
    Image.fromarray(np.clip(sh_arm * 255.0, 0, 255).astype(np.uint8), "RGB").save(
        SHINGLE_TEX_DIR / "normandy_chalk_shingle_arm_2k.jpg", quality=92
    )
    write_json(SHINGLE_TEX_DIR / "texture-source.json", {
        "sets": [
            {
                "files": [
                    "normandy_chalk_shingle_diff_2k.jpg",
                    "normandy_chalk_shingle_nor_gl_2k.jpg",
                    "normandy_chalk_shingle_rough_2k.jpg",
                    "normandy_chalk_shingle_ao_2k.jpg",
                    "normandy_chalk_shingle_arm_2k.jpg",
                ],
                "origin": "generated",
                "source": "Derived from Poly Haven CC0 ganges_river_pebbles (https://polyhaven.com/a/ganges_river_pebbles)",
                "license": "CC0-1.0",
                "author": "VastCore (derived from Poly Haven CC0)",
                "retrieved": "2026-12-27",
                "tileMetres": 2.2,
                "generator": "scripts/build-normandy-chalk-coast.py",
                "notes": "Normandy rounded flint shingle (galets) PBR anchored to Design D: blue-grey, charcoal, ivory-white and rare pale-ochre rounded pebbles."
            }
        ]
    })
    print(f"Generated PBR sets in {CHALK_TEX_DIR} and {SHINGLE_TEX_DIR}", flush=True)


# ---------------------------------------------------------------- Geometry & Coastal Layout (Blender 5.2)

def _import_blender_utils():
    import bpy
    from mathutils import Vector
    from mathutils.noise import noise
    return bpy, Vector, noise


def n2(x: float, z: float, scale: float, seed: float = 0.0) -> float:
    _, Vector, noise = _import_blender_utils()
    return noise(Vector((x * scale, z * scale, seed)))


def n3(x: float, y: float, z: float, scale: float, seed: float = 0.0) -> float:
    _, Vector, noise = _import_blender_utils()
    return noise(Vector((x * scale + seed * 1.7, y * scale - seed * 0.9, z * scale + seed * 2.3)))


class Mesh:
    """Geometry in Unity metres and axes (+X land, -X sea, +Z northeast, +Y up), converted once at FBX export."""

    def __init__(self):
        self.points: list[tuple[float, float, float]] = []
        self.faces: list[tuple[int, ...]] = []
        self.surfaces: list[str] = []
        self.texcoords: list[list[tuple[float, float]] | None] = []
        self.shaded: list[bool] = []
        self.paint: list[tuple[float, float, float, float]] = []

    def vertex(self, point: tuple[float, float, float]) -> int:
        self.points.append((float(point[0]), float(point[1]), float(point[2])))
        return len(self.points) - 1

    def face(self, indices, surface_name: str, uv=None, shaded: bool = False):
        self.faces.append(tuple(indices))
        self.surfaces.append(surface_name)
        self.texcoords.append(uv)
        self.shaded.append(shaded)

    def projected_uv(self, face_idx):
        _, Vector, _ = _import_blender_utils()
        a, b, c = (Vector(self.points[i]) for i in face_idx[:3])
        normal = (b - a).cross(c - a)
        axis = max(range(3), key=lambda i: abs(normal[i]))
        u, v = ((2, 1), (0, 2), (0, 1))[axis]
        return [(self.points[i][u], self.points[i][v]) for i in face_idx]

    def export(self, folder: Path, name: str):
        bpy, _, _ = _import_blender_utils()
        folder.mkdir(parents=True, exist_ok=True)
        data = bpy.data.meshes.new(name)
        # Unity baked-axis import preserves authored X/Z/Y positions
        data.from_pydata([(-x, -z, y) for x, y, z in self.points], [],
                         [face[::-1] for face in self.faces])
        slots = {}
        for s in dict.fromkeys(self.surfaces):
            slots[s] = len(slots)
            data.materials.append(bpy.data.materials.get(s) or bpy.data.materials.new(s))
        uv_layer = data.uv_layers.new(name="UVMap")
        for i, polygon in enumerate(data.polygons):
            polygon.material_index = slots[self.surfaces[i]]
            polygon.use_smooth = self.shaded[i]
            uv = self.texcoords[i] or self.projected_uv(self.faces[i])
            for index, pair in zip(polygon.loop_indices, reversed(uv)):
                uv_layer.data[index].uv = pair
        if self.paint:
            colours = data.color_attributes.new(name="TerrainMix", type="FLOAT_COLOR", domain="POINT")
            colours.data.foreach_set("color", [v for colour in self.paint for v in colour])
        obj = bpy.data.objects.new(name, data)
        bpy.context.collection.objects.link(obj)
        for selected in bpy.context.selected_objects:
            selected.select_set(False)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.export_scene.fbx(
            filepath=str(folder / f"{name}.fbx"),
            use_selection=True,
            object_types={"MESH"},
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_UNITS",
            axis_forward="-Z",
            axis_up="Y",
            bake_space_transform=True,
            mesh_smooth_type="OFF",
            use_triangles=True,
            path_mode="STRIP",
            colors_type="LINEAR",
        )
        data.calc_loop_triangles()
        tris = len(data.loop_triangles)
        print(f"{name}: {tris} triangles", flush=True)
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.meshes.remove(data)
        return tris


# ---------------------------------------------------------------- Coastal height & curve model (Design A + B)

def cliff_base_x(z: float) -> float:
    """World X of the chalk cliff foot curving from right foreground into the cove and beyond."""
    # Foreground (z = -20..40): cliff foot sweeps close to right of camera then recesses slightly into the cove
    cove = 16.0 * smooth(-10.0, 46.0, z) - 9.0 * smooth(54.0, 86.0, z)
    # Beyond arch (z > 88): coastline bends further landward (+X) so sea stack sits cleanly offshore
    recess_after_arch = 24.0 * smooth(86.0, 128.0, z) - 10.0 * smooth(150.0, 210.0, z)
    wave = 3.2 * math.sin(z * 0.055 + 0.4) + 1.6 * math.cos(z * 0.13)
    return 14.5 + cove + recess_after_arch + wave


def shore_x(z: float) -> float:
    """World X of waterline (Y = 0) along the curving shingle beach."""
    cove = 10.0 * smooth(-15.0, 48.0, z) - 5.5 * smooth(62.0, 88.0, z)
    recess = 22.0 * smooth(86.0, 130.0, z) - 8.0 * smooth(152.0, 210.0, z)
    return -7.5 + cove + recess + 2.2 * math.sin(z * 0.048)


def cliff_top_y(x: float, z: float) -> float:
    """Undulating Normandy chalk plateau height (42-50 m) sloping gently toward the headland."""
    base = 44.0 - 5.5 * smooth(62.0, 115.0, z) + 3.2 * smooth(135.0, 195.0, z)
    und = 2.6 * n2(x, z, 0.018, 4.3) + 1.4 * n2(x, z, 0.045, 7.1)
    # Gentle rolling inland rise
    inland = 6.5 * smooth(25.0, 110.0, x - cliff_base_x(z))
    return base + und + inland


def coast_height(x: float, z: float) -> float:
    """Continuous terrain heightfield from deep seabed (-X) across shingle beach and chalk cliff to green plateau (+X)."""
    sx = shore_x(z)
    cx = cliff_base_x(z)
    top_y = cliff_top_y(x, z)

    # Distance relative to waterline and cliff foot
    dx_shore = x - sx
    dx_cliff = x - cx

    # Seabed (x < sx): gentle turquoise shallow shelf dropping into deep sea
    shallow = 0.085 * dx_shore - 0.028 * max(0.0, -dx_shore - 14.0)
    sea_rough = 0.18 * n2(x, z, 0.08, 2.2) + 0.08 * n2(x, z, 0.25, 5.4)
    y_sea = shallow + sea_rough

    # Shingle beach (sx <= x < cx): sloping pebble berm reaching ~2.8-3.4 m at cliff foot
    beach_u = clamp(dx_shore / max(4.0, cx - sx))
    berm = 0.42 * math.sin(beach_u * math.pi) * smooth(0.0, 0.18, beach_u)
    y_beach = lerp(0.0, 3.05, beach_u ** 0.78) + berm + 0.12 * n2(x, z, 0.18, 1.1)

    # Cliff face + rounded turf crown (x >= cx)
    # Make terrain cliff wall slightly behind the Track A buttress modules so sculpted modules lead silhouettes cleanly
    cliff_rise_w = 6.5 + 1.6 * n2(x, z, 0.09, 3.8)
    cliff_t = smooth(0.0, cliff_rise_w, dx_cliff)
    # Add horizontal stepped bedding jogs on the base cliff terrain
    step_j = 0.55 * math.sin(cliff_t * math.pi * 6.0) * cliff_t * (1.0 - cliff_t)
    # Slight cliff recess behind sea arch bay so arch buttresses out over open water
    arch_bay = math.exp(-((z - 84.0) / 14.0) ** 2) * smooth(-2.0, 12.0, dx_cliff)
    y_cliff = lerp(3.05, top_y, cliff_t) + step_j * 2.5
    if dx_cliff > 0.0 and z > 72.0 and z < 98.0:
        # Pull terrain slope landward right beside the arch opening so water enters under the arch cleanly
        y_cliff = lerp(y_cliff, lerp(0.8, top_y, smooth(6.0, 18.0, dx_cliff)), 0.72 * arch_bay)

    # Subtle coastal footpath carved gently back from the cliff edge (Design B)
    path_offset = 19.0 + 4.5 * math.sin(z * 0.045)
    path_dist = abs(dx_cliff - path_offset)
    path_dip = -0.22 * (1.0 - smooth(0.0, 2.2, path_dist)) * smooth(6.0, 12.0, dx_cliff)

    y = lerp(y_sea, y_beach, smooth(-1.2, 0.8, dx_shore))
    y = lerp(y, y_cliff, smooth(-1.8, 0.6, dx_cliff))
    y += path_dip
    return y


def coast_paint(x: float, z: float, y: float) -> tuple[float, float, float, float]:
    """3-layer HeightBlend vertex mix: R = flint shingle, G = coastal turf/grass, B = chalk cliff rock."""
    cx = cliff_base_x(z)
    sx = shore_x(z)
    dx_cliff = x - cx

    # Cliff face rock mask (B)
    rock = smooth(-1.2, 1.5, dx_cliff) * (1.0 - smooth(4.5, 9.5, dx_cliff))
    if y > 5.0 and y < cliff_top_y(x, z) - 3.0:
        rock = max(rock, 0.85)

    # Coastal turf mask (G): top plateau above cliff shoulder
    turf = smooth(5.5, 10.5, dx_cliff) * smooth(32.0, 39.0, y)
    # Narrow footpath dirt strip (subtle turf thinning, not bright grey shingle line)
    path_offset = 19.0 + 4.5 * math.sin(z * 0.045)
    if abs(dx_cliff - path_offset) < 1.15 and turf > 0.3:
        turf = max(0.72, turf * 0.78)

    # Shingle (R): beach & shallow seabed
    shingle = max(0.0, 1.0 - rock - turf)
    # Brighten/damp transition factor in A (used by ground shader wetness/height blend weight)
    total = max(1e-5, shingle + turf + rock)
    return (shingle / total, turf / total, rock / total, 0.94 if y < 0.8 else 0.98)


# ---------------------------------------------------------------- Track A: Shared Normandy Chalk Cliff Kit

def _add_deformed_strata_block(
    mesh: Mesh,
    cx: float,
    cz: float,
    base_y: float,
    width: float,
    depth: float,
    height: float,
    rng: random.Random,
    *,
    notch_depth: float = 0.0,
    crown_turf: bool = False,
    lod: int = 0,
    seed: float = 0.0,
    uv_scale: float = 0.10,
    wet_cut_y: float = 2.6,
    taper_top: float = 0.88,
    point_top: bool = False,
):
    """Build a sculpted sedimentary chalk rock block with horizontal flint-band ledges, vertical joints and wave-cut notch.

    Constructed as a continuous closed parametric loft (zero primitive boxes, zero axis-aligned walls).
    """
    nx = 28 if lod == 0 else 10
    ny = 28 if lod == 0 else 8
    n_ring = nx * 2
    rings = []
    ring_heights = []
    ring_mats = []

    yaw = rng.uniform(-0.18, 0.18)
    cy, sy = math.cos(yaw), math.sin(yaw)

    for iy in range(ny + 1):
        t = iy / ny
        y_rel = t * height
        # Broad irregular bedding jogs (avoid uniform accordion sin rings!)
        strata = (
            0.032 * n3(0.4, y_rel * 0.22, seed, 1.0, seed)
            + 0.020 * n3(2.1, y_rel * 0.55, seed * 0.7, 1.0, seed + 3.2)
            + 0.012 * math.sin(y_rel * 0.42 + seed * 1.9)
        )
        # Taper softly toward top shoulder (or sharp jagged needle for sea stack)
        if point_top:
            # Irregular stepped taper matching Normandy Aiguille silhouette (Design A/B)
            step_t = 0.08 * n3(0.2, y_rel * 0.28, seed, 1.0, seed + 1.1)
            scale_xz = max(0.09, lerp(1.0, 0.14, t ** 1.18) + step_t * (1.0 - t * 0.4))
        else:
            scale_xz = lerp(1.0, taper_top, smooth(0.60, 1.0, t))
        # Subtle wave-cut notch indent near base (t < 0.16)
        notch = 0.0
        if notch_depth > 0.0:
            notch = notch_depth * math.exp(-((t - 0.072) / 0.058) ** 2)

        row = []
        y_avg = 0.0
        for ir in range(n_ring):
            ang = math.tau * ir / n_ring
            ca, sa = math.cos(ang), math.sin(ang)
            # Natural jointed cliff profile (slightly broader faces with crisp corner fractures)
            p_exp = 0.62 if not point_top else 0.72
            lx = math.copysign(abs(ca) ** p_exp, ca) * width * 0.5 * scale_xz
            lz = math.copysign(abs(sa) ** p_exp, sa) * depth * 0.5 * scale_xz
            # Skew needle slightly toward landward/upper peak like Etretat Aiguille
            if point_top:
                lx += 1.45 * (t ** 1.3)
                lz -= 0.7 * (t ** 1.1)

            # Vertical joint fissures
            joint = 0.0
            j1 = math.sin(ang * 4.0 + seed * 1.3 + 0.5 * t)
            j2 = math.sin(ang * 9.0 - seed * 0.7)
            if j1 > 0.65:
                joint -= 0.48 * (j1 - 0.65) * (width * 0.14)
            if j2 > 0.72:
                joint -= 0.30 * (j2 - 0.72) * (width * 0.11)

            # Face displacement: natural macro rock mass + subtle vertical fracture + non-uniform strata
            wx0 = lx * cy + lz * sy
            wz0 = -lx * sy + lz * cy
            disp = (
                strata * min(width, depth) * 0.55
                + 0.72 * n3(wx0, y_rel * 0.6, wz0, 0.13, seed)
                + 0.34 * n3(wx0, y_rel, wz0, 0.34, seed + 5.7)
                + joint
                - notch
            )
            r_len = max(1e-4, math.hypot(lx, lz))
            if notch_depth > 0.0 and lx > 0:
                disp += notch * 0.85
            lx += (lx / r_len) * disp
            lz += (lz / r_len) * disp

            wx = cx + lx * cy + lz * sy
            wz = cz - lx * sy + lz * cy
            wy = base_y + y_rel
            if iy == ny:
                wy += 0.85 * n2(wx, wz, 0.14, seed + 3.1)
                if point_top:
                    wy += 1.8 * (1.0 - abs(ca) * 0.4)
            row.append(mesh.vertex((wx, wy, wz)))
            y_avg += wy
        rings.append(row)
        ring_heights.append(y_rel)
        y_avg /= n_ring
        # Side walls stay ChalkCliff all the way to the top shoulder (eliminates "green bucket" vertical bands!)
        if y_avg <= wet_cut_y:
            ring_mats.append("ChalkWetBase")
        else:
            ring_mats.append("ChalkCliff")

    # Side quads: outward winding after Mesh.export's axis conversion
    for iy in range(ny):
        a = rings[iy]
        b = rings[iy + 1]
        v0 = ring_heights[iy] * uv_scale
        v1 = ring_heights[iy + 1] * uv_scale
        mat = ring_mats[iy]
        perim_total = (width + depth) * 2.0
        for ir in range(n_ring):
            nir = (ir + 1) % n_ring
            u0 = (ir / n_ring) * perim_total * uv_scale
            u1 = ((ir + 1) / n_ring) * perim_total * uv_scale
            mesh.face((a[ir], b[ir], b[nir], a[nir]), mat,
                      uv=[(u0, v0), (u0, v1), (u1, v1), (u1, v0)], shaded=(lod == 0 and mat == "ChalkTurf"))

    # Top cap (outward +Y normal after export reversal -> (c, ni, i))
    top_ring = rings[-1]
    top_mat = "ChalkTurf" if crown_turf else "ChalkCliff"
    top_h = base_y + height + (1.4 if point_top else 0.55)
    top_cx = cx + (1.45 if point_top else 0.0) * math.cos(yaw)
    top_cz = cz - (1.45 if point_top else 0.0) * math.sin(yaw)
    ci = mesh.vertex((top_cx, top_h, top_cz))
    for ir in range(n_ring):
        nir = (ir + 1) % n_ring
        p0 = mesh.points[top_ring[ir]]
        p1 = mesh.points[top_ring[nir]]
        uv = [(top_cx * uv_scale, top_cz * uv_scale), (p1[0] * uv_scale, p1[2] * uv_scale), (p0[0] * uv_scale, p0[2] * uv_scale)]
        mesh.face((ci, top_ring[nir], top_ring[ir]), top_mat, uv=uv, shaded=(top_mat == "ChalkTurf"))

    # Bottom cap (outward -Y -> (c, i, ni))
    bot_ring = rings[0]
    bc = mesh.vertex((cx, base_y, cz))
    for ir in range(n_ring):
        nir = (ir + 1) % n_ring
        mesh.face((bc, bot_ring[ir], bot_ring[nir]), "ChalkWetBase", shaded=False)


def build_kit_buttress_wall(lod: int) -> Mesh:
    """Tall sculpted chalk cliff buttress wall (~18 m wide x 11 m deep x 38 m tall) with wave-cut notch and turf crown."""
    rng = random.Random(4101)
    mesh = Mesh()
    # Two interlocked asymmetric vertical lobes so the wall reads as natural jointed chalk, never a flat slab
    _add_deformed_strata_block(
        mesh, -2.2, -3.2, 0.0, 11.8, 12.2, 37.5, rng,
        notch_depth=1.55, crown_turf=True, lod=lod, seed=1.7, wet_cut_y=2.9, taper_top=0.86
    )
    _add_deformed_strata_block(
        mesh, 1.4, 3.6, 0.0, 10.6, 11.6, 35.8, rng,
        notch_depth=1.25, crown_turf=True, lod=lod, seed=4.3, wet_cut_y=2.9, taper_top=0.88
    )
    return mesh


def build_kit_sea_arch(lod: int) -> Mesh:
    """Monumental Normandy chalk sea arch (~38 m wide X x 15 m thick Z x 36 m tall Y).

    Unified natural Etretat silhouette (Design A/B): cliff plateau extends seamlessly across the arch top
    (no twin castle towers), outer sea leg leans gently inward with a deep irregular wave-carved arch opening.
    """
    rng = random.Random(4202)
    mesh = Mesh()
    # Continuous piers sitting slightly BELOW the smooth continuous arch bridge top (no protruding towers)
    _add_deformed_strata_block(
        mesh, -12.8, 0.0, 0.0, 9.8, 12.6, 28.5, rng,
        notch_depth=1.45, crown_turf=False, lod=lod, seed=2.4, wet_cut_y=2.8, taper_top=0.82
    )
    _add_deformed_strata_block(
        mesh, 12.8, 0.0, 0.0, 12.4, 14.8, 32.5, rng,
        notch_depth=1.05, crown_turf=False, lod=lod, seed=6.1, wet_cut_y=2.8, taper_top=0.88
    )

    # Thick continuous arched cliff bridge spanning cleanly INTO both piers (no vertical slit gaps!)
    nu = 32 if lod == 0 else 12
    nv = 22 if lod == 0 else 8
    uv_scale = 0.10
    rings = []
    ring_u = []

    for iu in range(nu + 1):
        tu = iu / nu
        x = lerp(-15.5, 16.5, tu)
        # Continuous gently sloping cliff top (lower on seaward tip -X, higher joining cliff +X)
        y_top = lerp(31.8, 36.8, smooth(0.0, 1.0, tu)) + 0.65 * n2(x, 0.0, 0.09, 4.1)
        # Smooth natural wave-carved arch soffit bridging continuously between pier tops
        arch_s = math.sin(tu * math.pi)
        y_bot = lerp(16.0, 23.2, arch_s ** 0.72) + 0.90 * n2(x, 2.0, 0.17, 7.2)
        # Slight overlap deeper than piers near ends, tapering subtly at arch crown
        half_z = lerp(7.4, 5.4, arch_s)

        cy_mid = 0.5 * (y_top + y_bot)
        hy = max(2.2, 0.5 * (y_top - y_bot))

        row = []
        for iv in range(nv):
            ang = math.tau * iv / nv
            ca, sa = math.cos(ang), math.sin(ang)
            p_y = 0.55 if sa > 0 else 0.72
            p_z = 0.56
            ly = math.copysign(abs(sa) ** p_y, sa) * hy
            lz = math.copysign(abs(ca) ** p_z, ca) * half_z
            wy = cy_mid + ly
            disp_z = 0.68 * n3(x, wy * 0.6, lz, 0.14, 9.2) + 0.30 * n3(x, wy, lz, 0.36, 3.1)
            disp_y = 0.48 * n3(x, wy, lz, 0.18, 5.5)
            if sa > 0.65:
                disp_y *= 0.40
            wz = lz + math.copysign(disp_z, lz if abs(lz) > 0.1 else 1.0) * 0.72
            wy += disp_y
            row.append(mesh.vertex((x, wy, wz)))
        rings.append(row)
        ring_u.append(x * uv_scale)

    for iu in range(nu):
        a = rings[iu]
        b = rings[iu + 1]
        u0, u1 = ring_u[iu], ring_u[iu + 1]
        for iv in range(nv):
            niv = (iv + 1) % nv
            ang_mid = math.tau * (iv + 0.5) / nv
            y_mid = 0.25 * (mesh.points[a[iv]][1] + mesh.points[a[niv]][1] + mesh.points[b[niv]][1] + mesh.points[b[iv]][1])
            # Apply ChalkTurf ONLY on upward-facing plateau top faces (sin > 0.88), never vertical side drapes!
            if math.sin(ang_mid) > 0.88 and y_mid > 29.5:
                mat = "ChalkTurf"
            elif y_mid < 2.2:
                mat = "ChalkWetBase"
            else:
                mat = "ChalkCliff"
            v0 = mesh.points[a[iv]][1] * uv_scale
            v1 = mesh.points[a[niv]][1] * uv_scale
            mesh.face((a[iv], a[niv], b[niv], b[iv]), mat,
                      uv=[(u0, v0), (u0, v1), (u1, v1), (u1, v0)], shaded=(mat == "ChalkTurf"))

    # End caps sealed into outer slopes
    for end_idx, flip in ((0, True), (-1, False)):
        ring = rings[end_idx]
        x_end = mesh.points[ring[0]][0]
        y_avg = sum(mesh.points[i][1] for i in ring) / len(ring)
        ci = mesh.vertex((x_end, y_avg, 0.0))
        for iv in range(nv):
            niv = (iv + 1) % nv
            tri = (ci, ring[niv], ring[iv]) if flip else (ci, ring[iv], ring[niv])
            mesh.face(tri, "ChalkCliff", shaded=False)

    return mesh


def build_kit_sea_stack(lod: int) -> Mesh:
    """Slender pointed Normandy chalk sea stack / needle (~11 m wide x 29 m tall)."""
    rng = random.Random(4303)
    mesh = Mesh()
    _add_deformed_strata_block(
        mesh, 0.0, 0.0, 0.0, 10.6, 8.8, 29.0, rng,
        notch_depth=1.15, crown_turf=False, lod=lod, seed=8.3, wet_cut_y=2.9, point_top=True
    )
    return mesh


def _add_angular_chalk_boulder(mesh: Mesh, center, rx, ry, rz, yaw, pitch, roll, rng: random.Random, lod: int):
    """Sharp angular cleaved chalk boulder (Design C: flat cleavage faces, sharp edges, no round sponges)."""
    n_u = 10 if lod == 0 else 6
    n_v = 7 if lod == 0 else 4
    cy, sy = math.cos(yaw), math.sin(yaw)
    cp, sp = math.cos(pitch), math.sin(pitch)
    cr, sr = math.cos(roll), math.sin(roll)

    # Random cleavage planes to slice the ellipsoid into crisp flat fractured chalk faces (Design C)
    planes = []
    for _ in range(rng.randint(6, 9)):
        pa = rng.uniform(0, math.tau)
        pb = rng.uniform(-0.85, 0.95)
        nx = math.cos(pa) * math.cos(pb)
        ny = math.sin(pb)
        nz = math.sin(pa) * math.cos(pb)
        d = rng.uniform(0.46, 0.78)
        planes.append((nx, ny, nz, d))

    def xform(lx, ly, lz):
        # Hard cleavage flattening so fallen chalk reads as broken angular slabs, not rounded blobs
        for nx, ny, nz, d in planes:
            dot = lx * nx + ly * ny + lz * nz
            if dot > d:
                excess = dot - d
                lx -= nx * excess * 0.99
                ly -= ny * excess * 0.99
                lz -= nz * excess * 0.99
        sx, sy_v, sz = lx * rx, ly * ry, lz * rz
        # Rotate
        x1 = sx * cr - sy_v * sr
        y1 = sx * sr + sy_v * cr
        y2 = y1 * cp - sz * sp
        z2 = y1 * sp + sz * cp
        x3 = x1 * cy + z2 * sy
        z3 = -x1 * sy + z2 * cy
        return (center[0] + x3, center[1] + y2, center[2] + z3)

    rings = []
    for iv in range(1, n_v):
        phi = math.pi * iv / n_v - math.pi * 0.5
        cp_v, sp_v = math.cos(phi), math.sin(phi)
        row = []
        for iu in range(n_u):
            theta = math.tau * iu / n_u
            lx = cp_v * math.cos(theta)
            ly = sp_v
            lz = cp_v * math.sin(theta)
            jit = 1.0 + 0.08 * n3(lx * 3.1, ly * 3.1, lz * 3.1, 1.4, yaw + pitch)
            row.append(mesh.vertex(xform(lx * jit, ly * jit, lz * jit)))
        rings.append(row)

    bot = mesh.vertex(xform(0.0, -1.0, 0.0))
    top = mesh.vertex(xform(0.0, 1.0, 0.0))

    for iu in range(n_u):
        niu = (iu + 1) % n_u
        mesh.face((bot, rings[0][iu], rings[0][niu]), "ChalkTalus", shaded=False)
        mesh.face((top, rings[-1][niu], rings[-1][iu]), "ChalkTalus", shaded=False)
    for ir in range(len(rings) - 1):
        a, b = rings[ir], rings[ir + 1]
        for iu in range(n_u):
            niu = (iu + 1) % n_u
            mesh.face((a[iu], b[iu], b[niu], a[niu]), "ChalkTalus", shaded=False)


def build_kit_talus_cluster(lod: int) -> Mesh:
    """Fan-shaped angular fallen chalk boulder pile (~9.5 m wide x 6.5 m deep x 4.4 m tall)."""
    rng = random.Random(4404)
    mesh = Mesh()
    # 3 large hero cleaved blocks at back/middle + smaller angular fragments fanning toward beach
    specs = [
        (0.0, 1.45, 0.8, 2.2, 1.95, 1.75),
        (-2.3, 1.05, 0.2, 1.75, 1.45, 1.55),
        (2.4, 1.25, 0.5, 1.85, 1.65, 1.45),
        (-0.8, 2.35, 1.6, 1.55, 1.40, 1.35),
        (1.2, 0.72, -1.2, 1.25, 0.95, 1.10),
        (-1.6, 0.58, -1.6, 1.15, 0.82, 0.95),
        (0.2, 0.48, -2.2, 0.95, 0.68, 0.85),
        (-3.2, 0.52, -0.8, 1.05, 0.72, 0.88),
        (3.4, 0.55, -0.5, 1.10, 0.78, 0.92),
        (-2.6, 0.36, -2.5, 0.72, 0.52, 0.65),
        (2.1, 0.38, -2.4, 0.78, 0.54, 0.70),
        (0.4, 0.95, 2.3, 1.35, 1.10, 1.15),
    ]
    if lod == 1:
        specs = specs[:7]
    for cx, cy, cz, rx, ry, rz in specs:
        # Ground bottom slightly below Y=0 so fan embeds cleanly in shingle beach
        _add_angular_chalk_boulder(
            mesh, (cx, max(0.05, cy - 0.18), cz), rx, ry, rz,
            rng.uniform(0, math.tau), rng.uniform(-0.45, 0.45), rng.uniform(-0.45, 0.45), rng, lod
        )
    return mesh


def build_kit_turf_crown_ledge(lod: int) -> Mesh:
    """Rounded green coastal turf shoulder hanging over a stratified chalk lip (~14 m x 7 m x 7 m)."""
    rng = random.Random(4505)
    mesh = Mesh()
    _add_deformed_strata_block(
        mesh, 0.0, 0.0, 0.0, 13.8, 7.6, 6.8, rng,
        notch_depth=0.0, crown_turf=True, lod=lod, seed=11.4, wet_cut_y=-5.0, taper_top=0.92
    )
    return mesh


def build_shared_kit():
    KIT_DIR.mkdir(parents=True, exist_ok=True)
    items = [
        ("buttress_wall", build_kit_buttress_wall, "Tall Normandy chalk cliff buttress with horizontal flint strata, wave-cut notch and turf crown."),
        ("sea_arch", build_kit_sea_arch, "Monumental natural chalk sea arch penetrating along Z axis (~15 m wide x 19 m tall opening)."),
        ("sea_stack", build_kit_sea_stack, "Slender pointed Normandy chalk sea stack / needle rising from sea level."),
        ("talus_cluster", build_kit_talus_cluster, "Fan-shaped pile of angular cleaved white chalk boulders."),
        ("turf_crown_ledge", build_kit_turf_crown_ledge, "Rounded coastal turf shoulder over a stratified chalk cliff lip."),
    ]
    manifest_entries = []
    for slug, builder, notes in items:
        for lod in (0, 1):
            stem = f"{KIT_CATALOG}__{slug}_lod{lod}"
            tris = builder(lod).export(KIT_DIR, stem)
            fbx_path = KIT_DIR / f"{stem}.fbx"
            manifest_entries.append({
                "fbx": f"NAT/{KIT_CATALOG}/{stem}.fbx",
                "fbxSha256": sha256_file(fbx_path),
                "triangles": tris,
                "source": "VastCore procedural Normandy chalk cliff kit + derived CC0 PBR (normandy_chalk_cliff / coastal_cliff_01)",
                "notes": notes,
            })
    write_json(KIT_DIR / "model-source.json", {"models": manifest_entries})
    print(f"Built Track A kit {KIT_CATALOG} ({len(items)} variants x 2 LODs) in {KIT_DIR}", flush=True)


# ---------------------------------------------------------------- Track C: Terrain, Far Headlands & Water

def build_coast_terrain() -> Mesh:
    """Continuous terrain spanning 420 m (X) x 480 m (Z) — zero mid-air cutoffs."""
    # Higher density across beach & cliff foot (-35..+55 X, -30..+175 Z)
    xs = sorted(set(
        [round(x, 2) for x in _frange(-210, -40, 12)] +
        [round(x, 2) for x in _frange(-40, 52, 1.5)] +
        [round(x, 2) for x in _frange(52, 210, 10)]
    ))
    zs = sorted(set(
        [round(z, 2) for z in _frange(-120, -25, 10)] +
        [round(z, 2) for z in _frange(-25, 165, 1.8)] +
        [round(z, 2) for z in _frange(165, 360, 12)]
    ))
    m = Mesh()
    w = len(xs)
    for z in zs:
        for x in xs:
            y = coast_height(x, z)
            m.vertex((x, y, z))
            m.paint.append(coast_paint(x, z, y))
    for r in range(len(zs) - 1):
        for c in range(w - 1):
            a = r * w + c
            # Explicit UV projection: steep cliff quads use (z, y) so horizontal flint strata never stretch!
            face_idx = (a, a + w, a + w + 1, a + 1)
            ys = [m.points[i][1] for i in face_idx]
            is_steep = (max(ys) - min(ys)) > 0.85
            if is_steep:
                uv = [(m.points[i][2] * 0.10, m.points[i][1] * 0.10) for i in face_idx]
            else:
                uv = [(m.points[i][0] * 0.10, m.points[i][2] * 0.10) for i in face_idx]
            m.face(face_idx, "Ground", uv=uv, shaded=True)
    return m


def build_far_headlands() -> Mesh:
    """Continuous receding Normandy white chalk headlands (Z = 200..1350 m) for atmospheric horizon layers."""
    m = Mesh()
    xs = [round(x, 2) for x in _frange(-220, 420, 16)]
    zs = [round(z, 2) for z in _frange(200, 1350, 22)]
    w = len(xs)
    for z in zs:
        # Three staggered chalk promontories jutting further seaward (-X) so they frame cleanly behind the arch!
        prom1 = 105.0 * math.exp(-((z - 360.0) / 85.0) ** 2)
        prom2 = 148.0 * math.exp(-((z - 670.0) / 115.0) ** 2)
        prom3 = 185.0 * math.exp(-((z - 1060.0) / 155.0) ** 2)
        head_x = 85.0 - (prom1 + prom2 + prom3) + 0.04 * (z - 200.0)
        for x in xs:
            dx = x - head_x
            if dx < -22.0:
                y = -6.0
                paint = (0.0, 0.0, 1.0, 0.95)
            else:
                t = smooth(-4.0, 16.0, dx)
                plateau = 40.0 + 6.5 * n2(x, z, 0.006, 2.2) + 8.0 * smooth(20.0, 220.0, dx)
                y = lerp(-4.0, plateau, t)
                turf = smooth(13.0, 28.0, dx)
                paint = (0.0, turf, 1.0 - turf, 0.96)
            m.vertex((x, y, z))
            m.paint.append(paint)
    for r in range(len(zs) - 1):
        for c in range(w - 1):
            a = r * w + c
            face_idx = (a, a + w, a + w + 1, a + 1)
            ys = [m.points[i][1] for i in face_idx]
            if (max(ys) - min(ys)) > 2.0:
                uv = [(m.points[i][2] * 0.04, m.points[i][1] * 0.04) for i in face_idx]
            else:
                uv = [(m.points[i][0] * 0.04, m.points[i][2] * 0.04) for i in face_idx]
            m.face(face_idx, "Ground", uv=uv, shaded=True)
    return m


def _frange(start: float, end: float, step: float):
    n = max(1, math.ceil((end - start) / step))
    return [lerp(start, end, i / n) for i in range(n + 1)]


def write_rgba_png(path: Path, size: int, pixel_fn):
    def chunk(name: bytes, body: bytes) -> bytes:
        return struct.pack(">I", len(body)) + name + body + struct.pack(">I", zlib.crc32(name + body))

    data = bytearray()
    for row in reversed(range(size)):
        data.append(0)
        v = row / (size - 1)
        for col in range(size):
            u = col / (size - 1)
            data.extend(pixel_fn(u, v))
    raw = b"\x89PNG\r\n\x1a\n"
    raw += chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
    raw += chunk(b"IDAT", zlib.compress(bytes(data), 6))
    raw += chunk(b"IEND", b"")
    path.write_bytes(raw)


def pixel8(v: float) -> int:
    return max(0, min(255, round(v * 255.0)))


def surface_slot(slot, tint="#FFFFFF", color="", normal="", roughness="", tile=1.0,
                 smoothness=0.14, strength=0.82, metallic=0.0, opacity=1.0):
    return dict(slot=slot, tint=tint, color=color, normal=normal, roughness=roughness,
                tile=tile, smoothness=smoothness, normalStrength=strength, metallic=metallic, opacity=opacity)


def chalk_materials():
    # Mesh UVs are already scaled to 10 m per repeat (*0.10), so tile=1.0 gives exact 10 m world repeat!
    return [
        surface_slot("ChalkCliff", "#E8E4DA",
                     f"{CHALK_TEX_PREFIX}_diff_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_nor_gl_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_rough_2k.jpg",
                     tile=1.0, smoothness=0.10, strength=0.98),
        surface_slot("ChalkWetBase", "#7A7E70",
                     f"{WET_BASE_ROCK}_Color.jpg",
                     f"{WET_BASE_ROCK}_NormalGL.jpg",
                     f"{WET_BASE_ROCK}_Roughness.png",
                     tile=1.0, smoothness=0.44, strength=0.88),
        surface_slot("ChalkTurf", "#8E9960",
                     f"{TURF}_Color.jpg",
                     f"{TURF}_NormalGL.jpg",
                     f"{TURF}_Roughness.jpg",
                     tile=1.0, smoothness=0.05, strength=0.72),
        surface_slot("ChalkTalus", "#DCD7CB",
                     f"{CHALK_TEX_PREFIX}_diff_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_nor_gl_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_rough_2k.jpg",
                     tile=1.2, smoothness=0.08, strength=0.92),
    ]


def part_entry(name, role, asset, *, lod1="", position=(0, 0, 0), yaw=0.0, scale=1.0, scale_xyz=None,
               materials=(), source=ORIGINAL, ground_layers=None, coast_water=None, lod0_height=None,
               detail_normal=0.0, detail_metres=0.8, detail_fade=22.0):
    x, y, z = position
    p = dict(name=name, role=role, asset=asset, lod1=lod1,
             x=round(x, 4), y=round(y, 4), z=round(z, 4),
             yaw=round(yaw, 2), scale=round(scale, 4),
             materials=list(materials), source=source)
    if scale_xyz is not None:
        p["scaleXYZ"] = [round(v, 4) for v in scale_xyz]
    if ground_layers:
        p["groundLayers"] = ground_layers
        p["keepGroundSlots"] = []
    if coast_water:
        p["coastWater"] = coast_water
    if lod0_height is not None:
        p["lod0ScreenHeight"] = lod0_height
    if detail_normal > 0.0:
        p["detailNormalStrength"] = detail_normal
        p["detailNormalMetres"] = detail_metres
        p["detailNormalFade"] = detail_fade
    return p


def build_package(folder: Path, rebuild_kit: bool = False):
    if rebuild_kit or not (KIT_DIR / f"{KIT_CATALOG}__sea_arch_lod0.fbx").is_file():
        build_shared_kit()

    rng = random.Random(2026)
    folder.mkdir(parents=True, exist_ok=True)
    build_coast_terrain().export(folder, "ChalkCoastTerrain")
    build_far_headlands().export(folder, "FarChalkHeadlands")

    # Sea plane (1600 m span -> horizon) + accurate Shore_Mask.png (extent 560 m matching bay coordinates)
    water_mesh = Mesh()
    half = 800.0
    water_mesh.face(
        tuple(water_mesh.vertex((x, 0.0, z)) for x, z in ((-half, -half), (-half, half), (half, half), (half, -half))),
        "Water",
    )
    water_mesh.export(folder, "WaterSurface")

    extent = 560.0

    def shore_pixel(u: float, v: float):
        # RegionCoastWater samples grid = positionOS.xz / extent + 0.5 -> x = (u - 0.5)*extent, z = (v - 0.5)*extent
        x = (u - 0.5) * extent
        z = (v - 0.5) * extent
        d = 0.0 - coast_height(x, z)
        # Slightly higher wave exposure near arch headland & sea stack, calmer in bay
        bay_shelter = math.exp(-((z - 38.0) / 34.0) ** 2)
        exposure = lerp(0.52, 0.24, bay_shelter)
        return (
            pixel8(max(0.0, d) / 12.75),
            pixel8(exposure),
            pixel8(0.18),
            pixel8(smooth(-0.08, 0.02, d)),
        )

    write_rgba_png(folder / "Shore_Mask.png", 512, shore_pixel)

    ground_layers = [
        # Mesh UVs are *0.10 (10 m = 1.0 UV). Adjust tiles accordingly:
        # R: Normandy blue-grey / ivory rounded flint shingle (Design D, ~2.2 m repeat -> tile=4.5)
        surface_slot("FlintShingle", "#E8EBF0",
                     f"{SHINGLE_TEX_PREFIX}_diff_2k.jpg",
                     f"{SHINGLE_TEX_PREFIX}_nor_gl_2k.jpg",
                     f"{SHINGLE_TEX_PREFIX}_rough_2k.jpg",
                     tile=4.5, smoothness=0.22, strength=0.95),
        # G: Coastal green turf (roughness >= 0.93 per TD-027, ~4.0 m repeat -> tile=2.5)
        surface_slot("CoastalTurf", "#8E9960",
                     f"{TURF}_Color.jpg",
                     f"{TURF}_NormalGL.jpg",
                     f"{TURF}_Roughness.jpg",
                     tile=2.5, smoothness=0.05, strength=0.75),
        # B: White chalk rock with flint strata (10 m repeat -> tile=1.0)
        surface_slot("ChalkBedrock", "#EAE5DA",
                     f"{CHALK_TEX_PREFIX}_diff_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_nor_gl_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_rough_2k.jpg",
                     tile=1.0, smoothness=0.08, strength=0.98),
    ]
    far_layers = [
        surface_slot("FarShingle", "#B8C0C8",
                     f"{SHINGLE_TEX_PREFIX}_diff_2k.jpg",
                     f"{SHINGLE_TEX_PREFIX}_nor_gl_2k.jpg",
                     f"{SHINGLE_TEX_PREFIX}_rough_2k.jpg",
                     tile=1.5, smoothness=0.10, strength=0.55),
        surface_slot("FarTurf", "#7E8E58",
                     f"{TURF}_Color.jpg",
                     f"{TURF}_NormalGL.jpg",
                     f"{TURF}_Roughness.jpg",
                     tile=1.2, smoothness=0.05, strength=0.55),
        surface_slot("FarChalk", "#D2CEC4",
                     f"{CHALK_TEX_PREFIX}_diff_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_nor_gl_2k.jpg",
                     f"{CHALK_TEX_PREFIX}_rough_2k.jpg",
                     tile=0.9, smoothness=0.08, strength=0.78),
    ]

    parts = [
        part_entry("Continuous Normandy shingle beach, chalk cliff base and green plateau", "terrain",
                   "ChalkCoastTerrain.fbx", ground_layers=ground_layers),
        part_entry("Receding white chalk headlands horizon", "context",
                   "FarChalkHeadlands.fbx", ground_layers=far_layers,
                   source=ORIGINAL + " (continuous 3D distant chalk headlands, no photo backdrop)"),
        part_entry("English Channel coastal sea surface", "water", "WaterSurface.fbx",
                   materials=[surface_slot("Water", "#3F7A82", smoothness=0.92, opacity=0.84)],
                   coast_water=dict(shore="Shore_Mask.png", extent=extent, pool=False)),
    ]

    cmats = chalk_materials()
    kit_base = f"{NAT_MOD}/{KIT_CATALOG}/{KIT_CATALOG}"

    # 1. Hero sea arch (Z = 84 m, X = -2 m — opening runs along Z axis so ground camera frames offshore stack!)
    parts.append(part_entry(
        "Hero Normandy chalk sea arch", "landmark",
        f"{kit_base}__sea_arch_lod0.fbx", lod1=f"{kit_base}__sea_arch_lod1.fbx",
        position=(-2.0, -1.6, 84.0), yaw=-8.0, scale_xyz=[1.06, 1.04, 1.0],
        materials=cmats, source=f"Track A {KIT_CATALOG} sea_arch", lod0_height=0.06,
        detail_normal=0.45, detail_metres=1.4, detail_fade=36.0,
    ))

    # 2. Hero offshore sea stack / needle framed inside arch opening from ground view!
    # Check ray: ground eye (-13, 2.3, -10) -> arch center (-2, 10, 84) -> at z=124, x=+2.68
    parts.append(part_entry(
        "Offshore chalk sea stack needle", "landmark",
        f"{kit_base}__sea_stack_lod0.fbx", lod1=f"{kit_base}__sea_stack_lod1.fbx",
        position=(2.6, -1.8, 124.0), yaw=22.0, scale_xyz=[0.95, 1.02, 0.92],
        materials=cmats, source=f"Track A {KIT_CATALOG} sea_stack", lod0_height=0.05,
        detail_normal=0.40, detail_metres=1.4, detail_fade=36.0,
    ))

    # 3. Tightly overlapping chalk cliff buttresses seamlessly embedded into the cliff terrain
    # (no separated green-capped cylindrical towers; top reaches cleanly up into the continuous turf plateau!)
    buttress_zs = [-16, -5, 6, 17, 28, 39, 50, 61, 72]
    for i, bz in enumerate(buttress_zs):
        bx = cliff_base_x(bz) + 6.4 + rng.uniform(-0.8, 0.8)
        sy = rng.uniform(1.06, 1.18)
        sx = rng.uniform(1.04, 1.18)
        yaw = rng.uniform(-10, 10) + (-10 if bz > 52 else 0)
        parts.append(part_entry(
            f"Cove chalk cliff buttress {i + 1}", "landmark",
            f"{kit_base}__buttress_wall_lod0.fbx", lod1=f"{kit_base}__buttress_wall_lod1.fbx",
            position=(bx, -1.6, bz), yaw=yaw, scale_xyz=[sx, sy, 1.16],
            materials=cmats, source=f"Track A {KIT_CATALOG} buttress_wall", lod0_height=0.05,
            detail_normal=0.55, detail_metres=1.2, detail_fade=36.0,
        ))
    # Buttresses continuing northeast behind the sea arch/stack bay
    for i, bz in enumerate([108, 126, 144, 162, 180]):
        bx = cliff_base_x(bz) + 6.5 + rng.uniform(-1.0, 1.0)
        parts.append(part_entry(
            f"Northeast headland buttress {i + 1}", "context",
            f"{kit_base}__buttress_wall_lod0.fbx", lod1=f"{kit_base}__buttress_wall_lod1.fbx",
            position=(bx, -1.6, bz), yaw=rng.uniform(-16, 6), scale_xyz=[1.12, rng.uniform(1.04, 1.16), 1.18],
            materials=cmats, source=f"Track A {KIT_CATALOG} buttress_wall", lod0_height=0.04,
        ))

    # 4. (Removed protruding box-like turf_crown_ledge parts — cliff-top plateau + grassScatter now provide natural continuous turf!)

    # 5. Substantial fan-shaped angular fallen chalk talus piles grounded firmly into shingle beach (Design A, B, C)
    talus_sites = [
        # Foreground right hero fan pile (prominent in Design A, B, C)
        (cliff_base_x(21.0) - 2.6, 21.0, 18.0, 1.55),
        (cliff_base_x(25.0) - 1.2, 25.0, 145.0, 1.40),
        (cliff_base_x(18.5) - 3.8, 18.5, 82.0, 1.05),
        (cliff_base_x(29.0) - 2.0, 29.0, 224.0, 1.22),
        # Midground cove base & near arch land pier
        (cliff_base_x(42.0) - 2.0, 42.0, 62.0, 1.18),
        (cliff_base_x(58.0) - 2.2, 58.0, -34.0, 1.15),
        (cliff_base_x(7.0) - 3.0, 7.0, 112.0, 0.98),
        (10.2, 76.0, 48.0, 1.08),
    ]
    for i, (tx, tz, tyaw, tsc) in enumerate(talus_sites):
        ty = coast_height(tx, tz) - 0.34
        parts.append(part_entry(
            f"Chalk talus cluster {i + 1}", "cluster",
            f"{kit_base}__talus_cluster_lod0.fbx", lod1=f"{kit_base}__talus_cluster_lod1.fbx",
            position=(tx, ty, tz), yaw=tyaw, scale=tsc,
            materials=cmats, source=f"Track A {KIT_CATALOG} talus_cluster", lod0_height=0.06,
            detail_normal=0.45, detail_metres=0.8, detail_fade=24.0,
        ))

    # 6. Reuse existing CC0 scan waterline rocks & pebbles (Tier 1 DS-015, no anisotropic stretch > 1.25x)
    coast_rock_mat = [surface_slot("DS011_Baked_coast_rocks_05", "#7B8284",
                                   f"{NAT_TEX}/coast_rocks_05/coast_rocks_05_diff_2k.jpg",
                                   f"{NAT_TEX}/coast_rocks_05/coast_rocks_05_nor_gl_2k.jpg",
                                   f"{NAT_TEX}/coast_rocks_05/coast_rocks_05_rough_2k.jpg",
                                   tile=1.0, smoothness=0.46, strength=0.88)]
    pebble_mat = [surface_slot("DS011_Baked_ganges_river_pebbles", "#DCE0E5",
                               f"{SHINGLE_TEX_PREFIX}_diff_2k.jpg",
                               f"{SHINGLE_TEX_PREFIX}_nor_gl_2k.jpg",
                               f"{SHINGLE_TEX_PREFIX}_rough_2k.jpg",
                               tile=1.0, smoothness=0.22, strength=0.92)]
    boulder_chalk_mat = [surface_slot("DS011_Baked_boulder_01", "#CFCAC0",
                                      f"{CHALK_TEX_PREFIX}_diff_2k.jpg",
                                      f"{CHALK_TEX_PREFIX}_nor_gl_2k.jpg",
                                      f"{CHALK_TEX_PREFIX}_rough_2k.jpg",
                                      tile=1.0, smoothness=0.10, strength=0.88)]

    # Waterline dark wet wave-cut rocks near cove & arch foot
    wet_rocks = [
        (shore_x(56.0) - 2.2, 56.0, 42.0, 1.15),
        (shore_x(66.0) - 1.8, 66.0, 128.0, 1.25),
        (shore_x(74.0) - 3.0, 74.0, 215.0, 1.32),
        (-11.2, 82.0, 75.0, 1.18),
        (shore_x(18.0) - 0.8, 18.0, 165.0, 0.82),
    ]
    for i, (rx, rz, ryaw, rsc) in enumerate(wet_rocks):
        ry = min(0.10, coast_height(rx, rz)) - 0.22
        stem = f"{NAT_MOD}/nat_scan_coast_rock/nat_scan_coast_rock__wave_cut_shore_rock"
        parts.append(part_entry(
            f"Waterline shore rock {i + 1}", "cluster",
            f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
            position=(rx, ry, rz), yaw=ryaw, scale=rsc,
            materials=coast_rock_mat, source=SCAN_SRC, lod0_height=0.06,
        ))

    # Near-camera flint shingle pebble patches embedded deeper (-0.15 m) so edges blend cleanly without hovering shadows (Design D)
    for i, (px, pz, pyaw, psc) in enumerate([
        (-5.2, -3.5, 18.0, 1.12), (-2.0, 1.8, 72.0, 1.18), (2.4, 5.2, 134.0, 1.16),
        (-4.0, 9.6, 205.0, 1.18), (0.8, 14.0, 45.0, 1.12), (4.6, 17.8, 112.0, 1.15),
        (-6.8, 2.2, 265.0, 1.08), (-1.4, -1.8, 88.0, 1.12), (6.4, 12.2, 152.0, 1.14),
    ]):
        py = coast_height(px, pz) - 0.16
        stem = f"{NAT_MOD}/nat_river_pebble_patch/nat_river_pebble_patch__waterline_cobbles"
        parts.append(part_entry(
            f"Foreground shingle patch {i + 1}", "cover",
            f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
            position=(px, py, pz), yaw=pyaw, scale=psc,
            materials=pebble_mat, source=SCAN_SRC, lod0_height=0.05,
        ))

    # Scattered angular chalk fragments bridging talus piles into the shingle beach (Design C)
    for i, (bx, bz, byaw, bsc) in enumerate([
        (cliff_base_x(20.0) - 5.4, 20.0, 35.0, 0.92),
        (cliff_base_x(24.0) - 4.8, 24.0, 148.0, 1.08),
        (cliff_base_x(16.0) - 4.2, 16.0, 212.0, 0.85),
        (cliff_base_x(31.0) - 4.6, 31.0, 82.0, 0.95),
        (cliff_base_x(22.0) - 6.8, 22.0, 118.0, 0.68),
        (cliff_base_x(27.0) - 5.8, 27.0, 264.0, 0.78),
    ]):
        by = coast_height(bx, bz) - 0.16
        stem = f"{NAT_MOD}/nat_scan_boulder/nat_scan_boulder__angular_rock_slab"
        parts.append(part_entry(
            f"Scattered chalk slab {i + 1}", "cluster",
            f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
            position=(bx, by, bz), yaw=byaw, scale=bsc,
            materials=boulder_chalk_mat, source=SCAN_SRC, lod0_height=0.06,
        ))

    # Hardy coastal grass tufts & low shrubs at talus edge & cliff top slump (Design C & D)
    shrub_mat = [
        dict(
            slot="DS011_Baked_searsia_lucida",
            color=f"{NAT_TEX}/searsia_lucida/searsia_lucida_Color.jpg",
            normal=f"{NAT_TEX}/searsia_lucida/searsia_lucida_NormalGL.jpg",
            roughness=f"{NAT_TEX}/searsia_lucida/searsia_lucida_arm.png",
            packed=True, tile=1.0, smoothness=0.10, normalStrength=0.72,
        ),
        dict(
            slot="DS011_Baked_searsia_lucida_cutout",
            color=f"{NAT_TEX}/searsia_lucida/searsia_lucida_cutout_Color.png",
            normal=f"{NAT_TEX}/searsia_lucida/searsia_lucida_NormalGL.jpg",
            roughness=f"{NAT_TEX}/searsia_lucida/searsia_lucida_arm.png",
            packed=True, cutoff=0.5, tile=1.0, smoothness=0.08, normalStrength=0.68,
        ),
    ]
    grass_tuft_mat = [
        surface_slot("mat_grass_lushblade", "#7E8E52", smoothness=0.08, strength=0.6),
        surface_slot("mat_grass_seededochre", "#A9A46E", smoothness=0.08, strength=0.6),
    ]
    for i, (gx, gz, gsc) in enumerate([
        (cliff_base_x(25.0) - 0.3, 25.0, 0.78),
        (cliff_base_x(27.5) + 0.1, 27.5, 0.85),
        (cliff_base_x(22.8) - 0.6, 22.8, 0.66),
        (cliff_base_x(30.2) - 0.4, 30.2, 0.72),
    ]):
        gy = coast_height(gx, gz) + 0.25
        stem = f"{NAT_MOD}/nat_grass_tussock/nat_grass_tussock__lush_meadow_clump"
        parts.append(part_entry(
            f"Talus edge coastal grass {i + 1}", "cover",
            f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
            position=(gx, gy, gz), yaw=rng.uniform(0, 360), scale=gsc,
            materials=grass_tuft_mat, source=SCAN_SRC, lod0_height=0.05,
        ))
    # Shrubs tucked on the slumped bench behind the foreground talus pile (Design C)
    for i, (sx_p, sz_p, ssc) in enumerate([
        (cliff_base_x(27.0) + 1.4, 27.0, 1.05),
        (cliff_base_x(32.0) + 1.2, 32.0, 0.92),
    ]):
        sy_p = coast_height(sx_p, sz_p) - 0.15
        stem = f"{NAT_MOD}/nat_coastal_shrub/nat_coastal_shrub__low_searsia"
        parts.append(part_entry(
            f"Cliff slump coastal shrub {i + 1}", "cover",
            f"{stem}_lod0.fbx", lod1=f"{stem}_lod1.fbx",
            position=(sx_p, sy_p, sz_p), yaw=rng.uniform(0, 360), scale=ssc,
            materials=shrub_mat, source=SCAN_SRC, lod0_height=0.05,
        ))

    # DBuffer Decals (DS-016 T8-DECAL): vertical ochre/damp rain streaks along hero cliff base
    decals = [
        dict(
            name="Hero cliff vertical rain streak 1",
            baseMap=f"{DEC_TEX}/wall_rain_streaks/wall_rain_streaks_Color.png",
            normalMap=f"{DEC_TEX}/wall_rain_streaks/wall_rain_streaks_NormalGL.png",
            position=[cliff_base_x(22.0) + 0.3, 12.5, 22.0],
            size=[6.5, 18.0, 4.5],
            yaw=-90.0,
            pitch=0.0,
            opacity=0.32,
            source="Track A DBuffer decal (wall_rain_streaks) reused for vertical chalk weathering",
        ),
        dict(
            name="Hero cliff vertical rain streak 2",
            baseMap=f"{DEC_TEX}/wall_rain_streaks/wall_rain_streaks_Color.png",
            normalMap=f"{DEC_TEX}/wall_rain_streaks/wall_rain_streaks_NormalGL.png",
            position=[cliff_base_x(38.0) + 0.3, 14.0, 38.0],
            size=[7.5, 20.0, 4.5],
            yaw=-90.0,
            pitch=0.0,
            opacity=0.28,
            source="Track A DBuffer decal (wall_rain_streaks) reused for vertical chalk weathering",
        ),
    ]

    # Cliff-top meadow grass scatter (Design B) — matches FBX material slot name "Ground"
    grass_scatter = [
        dict(
            name="Cliff-top coastal meadow",
            area=[38, -20, 115, -20, 138, 145, 52, 145],
            avoid=[],
            slots=["Ground"],
            spacing=1.8,
            nearSpacing=1.1,
            nearReach=35,
            height=[0.22, 0.48],
            coverage=[0.50, 0.80],
            minNormalY=0.72,
            routeClearance=0.5,
            routeFeather=0.8,
            patchContrast=0.45,
            accent=0.16,
            tint="#7B8D4B",
            seed=2026,
            source="RegionGrasslandCover via RegionPackageGrassScatter on chalk cliff-top plateau",
        )
    ]

    # 5 viewpoints matching Design A..D + walk30m progression
    ground_eye = (-14.8, max(2.25, coast_height(-14.8, -12.0) + 1.8), -12.0)
    walk30_eye = (-6.2, max(2.15, coast_height(-6.2, 20.0) + 1.7), 20.0)
    cliff_eye = (cliff_base_x(21.0) - 16.0, max(2.4, coast_height(cliff_base_x(21.0) - 16.0, 13.0) + 1.7), 13.0)
    beach_eye = (shore_x(0.0) + 1.6, max(1.45, coast_height(shore_x(0.0) + 1.6, -4.0) + 1.3), -4.0)
    overview_eye = (-74.0, 68.0, -40.0)

    views = [
        dict(id="ground", eye=[round(v, 3) for v in ground_eye], look=[2.5, 13.5, 78.0], fov=54),
        dict(id="walk30m", eye=[round(v, 3) for v in walk30_eye], look=[2.0, 14.0, 86.0], fov=52),
        dict(id="cliffClose", eye=[round(v, 3) for v in cliff_eye], look=[cliff_base_x(23.0) + 0.5, 10.5, 24.0], fov=56),
        dict(id="beachClose", eye=[round(v, 3) for v in beach_eye], look=[shore_x(24.0) + 5.0, 2.2, 28.0], fov=52),
        dict(id="overview", eye=[round(v, 3) for v in overview_eye], look=[14.0, 12.0, 64.0], fov=50),
    ]

    walk_pts = [{"values": [round(shore_x(z) + 5.5, 3), 0, round(z, 3)]} for z in _frange(-10, 48, 4)]

    layout = dict(
        label="ノルマンディー白亜海食崖・海岸線（NormandyChalkCoast / Nano Banana 複数図案実験）",
        reference=TARGET_REF,
        views=views,
        walk=walk_pts,
        parts=parts,
        farClip=2200,
        atmosphere=dict(
            sunIntensity=2.25,
            # Raking sunlight from south-southwest (+X/+Z, shallow grazing angle on west cliff face!)
            # Carves crisp relief across flint strata, vertical cracks, and fallen talus facets.
            sunAzimuth=26,
            ambientIntensity=0.68,
            contrast=1.10,
            skyIntensity=1.22,
            horizonSharpness=3.2,
            cloudBase=1350,
            cloudTop=3400,
            cloudBrightness=1.22,
            cloudRelief=1.55,
            cloudCover=0.52,
            cloudShadow=0.10,
            cloudSeed=73,
            fogDensity=0.00058,
            fogFalloffMeters=340,
            zenith=[0.30, 0.56, 0.90],
            fog=[0.74, 0.84, 0.93],
        ),
        decals=decals,
        grassScatter=grass_scatter,
    )
    write_json(folder / "layout.json", layout)

    # Local model-source.json & texture-source.json
    local_models = {}
    for item in parts:
        if item["asset"].startswith("Assets/"):
            continue
        for fn in (item["asset"], item.get("lod1", "")):
            if fn:
                local_models.setdefault(item["source"], []).append(fn)
    write_json(folder / "model-source.json", {
        "models": [
            {"files": sorted(set(files)), "origin": "original", "author": "VastCore", "license": "project", "notes": src}
            for src, files in local_models.items()
        ]
    })
    write_json(folder / "texture-source.json", {
        "sets": [
            dict(
                files=["Shore_Mask.png"],
                origin="original",
                author="VastCore",
                license="project",
                source=ORIGINAL,
                tileMetres=0,
                notes="Linear lookup data for RegionCoastWater. R=depth/12.75, G=exposure, B=sediment, A=water mask."
            )
        ]
    })
    print(f"Wrote NormandyChalkCoast layout.json ({len(parts)} parts, {len(decals)} decals) to {folder}", flush=True)


def main():
    raw_argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--textures-only", action="store_true", help="Generate PBR textures (requires PIL + numpy)")
    parser.add_argument("--kit-only", action="store_true", help="Build only Track A shared chalk cliff kit (Blender)")
    parser.add_argument("--rebuild-kit", action="store_true", help="Force rebuild Track A kit before package")
    parser.add_argument("--output", type=Path, help="Package output folder (Track C)")
    args = parser.parse_args(raw_argv)

    if args.textures_only:
        generate_textures()
        return
    if args.kit_only:
        build_shared_kit()
        return
    if not args.output:
        parser.error("--output is required unless --textures-only or --kit-only is set")
    build_package(args.output, rebuild_kit=args.rebuild_kit)


if __name__ == "__main__":
    main()
