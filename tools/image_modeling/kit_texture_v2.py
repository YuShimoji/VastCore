"""VIM-003 kit_v2 textures: concrete PBR maps (Albedo, NormalGL, MaskMap) calibrated with texture_cycle's DS-012 rules.

    python kit_texture_v2.py --asset <modern_hall> --spec kit_modern_hall.json --out <kit_v2>/model --detail <Storefront folder> --baseline-kit <kit>/model

Improvements over kit_texture.py:
- Ports concrete MaterialProfile calibration (rough 0.68..0.90, multi-scale cavity AO, height, OpenGL normal) from tools/texture_cycle/make_pbr.py.
- Generates URP MaskMap (R=Metallic, G=AO, B=Height, A=Smoothness) for Wall, Detail, Gravel, Plaza, and Trim Sheet (Bronze + Coping merged).
- Suppresses outlier dark patch on bottom-left panel cell of the 5x3 atlas so it doesn't clone across walls.
- Fixes TQ101 tiling seam defect on Gravel_Normal.png (periodic Sobel/central difference + seamless height).
- Copies sky_day.hdr / sky_dusk.hdr from baseline kit for 1:1 lighting comparison and emits texture_audit.json.
"""
from __future__ import annotations

import argparse
import json
import shutil
import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, sobel
from scipy.spatial import cKDTree

# DS-012 concrete profile from VastCore tools/texture_cycle/make_pbr.py
CONCRETE_ROUGH_MIN = 0.68
CONCRETE_ROUGH_MAX = 0.90
CONCRETE_AO_STRENGTH = 0.45
GRAVEL_ROUGH_MIN = 0.84
GRAVEL_ROUGH_MAX = 0.96
PLAZA_ROUGH_MIN = 0.58
PLAZA_ROUGH_MAX = 0.74


def lin(c: np.ndarray) -> np.ndarray:
    c = np.clip(c, 0.0, 1.0)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4).astype(np.float32)


def srgb(c: np.ndarray) -> np.ndarray:
    c = np.clip(c, 0.0, None)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * (c ** (1.0 / 2.4)) - 0.055).astype(np.float32)


def save_rgb_u8(path: Path, arr01: np.ndarray) -> None:
    u8 = np.clip(np.rint(arr01 * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(u8, mode="RGB").save(path, format="PNG")


def save_rgba_u8(path: Path, arr01: np.ndarray) -> None:
    u8 = np.clip(np.rint(arr01 * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(u8, mode="RGBA").save(path, format="PNG")


def estimate_height(albedo_lin: np.ndarray, tiling: bool) -> np.ndarray:
    """Multi-scale photometric height estimate (0..1, higher = raised relief)."""
    mode = "wrap" if tiling else "reflect"
    lum = 0.2126 * albedo_lin[:, :, 0] + 0.7152 * albedo_lin[:, :, 1] + 0.0722 * albedo_lin[:, :, 2]
    hp_fine = lum - gaussian_filter(lum, sigma=2.5, mode=mode)
    hp_mid = gaussian_filter(lum, sigma=2.5, mode=mode) - gaussian_filter(lum, sigma=12.0, mode=mode)
    hp_macro = gaussian_filter(lum, sigma=12.0, mode=mode) - gaussian_filter(lum, sigma=40.0, mode=mode)
    h = 0.45 * hp_fine + 0.38 * hp_mid + 0.17 * hp_macro
    p2, p98 = np.percentile(h, [2.0, 98.0])
    return np.clip((h - p2) / max(1e-5, float(p98 - p2)), 0.0, 1.0).astype(np.float32)


def estimate_ao(height: np.ndarray, strength: float, tiling: bool) -> np.ndarray:
    """Multi-scale cavity AO from height (crevices darker, flat/peaks ~1)."""
    mode = "wrap" if tiling else "reflect"
    bs = gaussian_filter(height, sigma=3.0, mode=mode)
    bm = gaussian_filter(height, sigma=10.0, mode=mode)
    bl = gaussian_filter(height, sigma=24.0, mode=mode)
    cavity = (
        np.maximum(0.0, bs - height) * 0.50
        + np.maximum(0.0, bm - height) * 0.35
        + np.maximum(0.0, bl - height) * 0.15
    )
    return np.clip(1.0 - np.clip(cavity * (3.2 * strength), 0.0, 0.72), 0.25, 1.0).astype(np.float32)


def estimate_roughness(height: np.ndarray, ao: np.ndarray, rmin: float, rmax: float, tiling: bool) -> np.ndarray:
    mode = "wrap" if tiling else "reflect"
    local_var = np.abs(height - gaussian_filter(height, sigma=3.0, mode=mode))
    v_norm = np.clip(local_var / max(1e-4, float(np.percentile(local_var, 95.0))), 0.0, 1.0)
    t = np.clip(0.50 * (1.0 - height) + 0.30 * (1.0 - ao) + 0.20 * v_norm, 0.0, 1.0)
    return np.clip(rmin + t * (rmax - rmin), 0.04, 0.99).astype(np.float32)


def normal_from_height_m(height_m: np.ndarray, px_per_m_x: float, px_per_m_y: float, wrap: bool = False) -> np.ndarray:
    """OpenGL (+Y up) tangent-space normal map in RGB [0..1] from height in metres.
    Uses periodic wrap strictly for tiling maps so TQ101 seam check passes."""
    if wrap:
        gx = (np.roll(height_m, -1, axis=1) - np.roll(height_m, 1, axis=1)) * 0.5 * px_per_m_x
        gy = (np.roll(height_m, 1, axis=0) - np.roll(height_m, -1, axis=0)) * 0.5 * px_per_m_y
    else:
        q = np.pad(height_m, 1, mode="edge")
        gx = (q[1:-1, 2:] - q[1:-1, :-2]) * 0.5 * px_per_m_x
        gy = (q[:-2, 1:-1] - q[2:, 1:-1]) * 0.5 * px_per_m_y
    n = np.dstack([-gx, -gy, np.ones_like(gx, dtype=np.float32)])
    n /= np.maximum(np.linalg.norm(n, axis=2, keepdims=True), 1e-6)
    return np.clip(n * 0.5 + 0.5, 0.0, 1.0).astype(np.float32)


def height_to_normal_gl_sobel(height: np.ndarray, strength: float, tiling: bool) -> np.ndarray:
    mode = "wrap" if tiling else "reflect"
    h_u = np.flipud(height)
    dx = sobel(h_u, axis=1, mode=mode) / 8.0
    dy = sobel(h_u, axis=0, mode=mode) / 8.0
    nx, ny, nz = -dx * strength, -dy * strength, np.ones_like(dx, dtype=np.float32)
    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    n_u = np.stack([nx * inv_len * 0.5 + 0.5, ny * inv_len * 0.5 + 0.5, nz * inv_len * 0.5 + 0.5], axis=-1)
    return np.clip(np.flipud(n_u), 0.0, 1.0).astype(np.float32)


def pack_mask_map(metallic: np.ndarray, ao: np.ndarray, height: np.ndarray, roughness: np.ndarray) -> np.ndarray:
    """URP MaskMap convention: R=Metallic, G=AO, B=Height, A=Smoothness (1-Roughness)."""
    return np.clip(np.dstack([metallic, ao, height, 1.0 - roughness]), 0.0, 1.0).astype(np.float32)


def seam_ratio_rgb(arr01: np.ndarray, is_normal: bool = False) -> float:
    lum = arr01[:, :, 1] if is_normal else (0.2126 * arr01[:, :, 0] + 0.7152 * arr01[:, :, 1] + 0.0722 * arr01[:, :, 2])
    def _p99(v: np.ndarray) -> float:
        s = np.sort(v)
        return float(s[min(len(s) - 1, max(0, int(np.ceil(0.99 * len(s))) - 1))])
    cols = np.abs(lum[:, 1:] - lum[:, :-1]).sum(axis=0)
    wx = float(np.abs(lum[:, 0] - lum[:, -1]).sum())
    rows = np.abs(lum[1:, :] - lum[:-1, :]).sum(axis=1)
    wy = float(np.abs(lum[0, :] - lum[-1, :]).sum())
    return max(wx / max(1e-9, _p99(cols)), wy / max(1e-9, _p99(rows)))


def normal_convention_gl_ratio(rgb01: np.ndarray) -> tuple[str, float]:
    ru = np.flipud(rgb01)
    nx = ru[:, :, 0] * 2.0 - 1.0
    ny = ru[:, :, 1] * 2.0 - 1.0
    nz = np.maximum(0.05, ru[:, :, 2] * 2.0 - 1.0)
    gx, gy = -nx / nz, -ny / nz
    dgy_dx = (np.roll(gy, -1, axis=1) - np.roll(gy, 1, axis=1)) * 0.5
    dgx_dy = (np.roll(gx, -1, axis=0) - np.roll(gx, 1, axis=0)) * 0.5
    c_gl = float(np.abs(dgy_dx - dgx_dy).sum())
    c_dx = float(np.abs(-dgy_dx - dgx_dy).sum())
    ratio = c_gl / max(1e-9, c_dx)
    if ratio * 1.25 < 1.0:
        return "gl", ratio
    if ratio > 1.25:
        return "dx", ratio
    return "unknown", ratio


def lighting_cv(srgb01: np.ndarray, blocks: int = 8) -> float:
    lum = 0.2126 * srgb01[:, :, 0] + 0.7152 * srgb01[:, :, 1] + 0.0722 * srgb01[:, :, 2]
    h, w = lum.shape
    ys = (np.arange(h) * blocks) // h
    xs = (np.arange(w) * blocks) // w
    ids = ys[:, None] * blocks + xs[None, :]
    means = np.bincount(ids.ravel(), weights=lum.ravel(), minlength=blocks * blocks) / np.maximum(
        1, np.bincount(ids.ravel(), minlength=blocks * blocks)
    )
    m = float(means.mean())
    return float(np.sqrt(np.mean((means - m) ** 2)) / max(m, 1e-6))


def main() -> None:
    p = argparse.ArgumentParser()
    for k in ("asset", "spec", "out", "detail", "baseline_kit"):
        p.add_argument(f"--{k.replace('_', '-')}", dest=k, type=Path, required=True)
    a = p.parse_args()

    spec = json.loads(a.spec.read_text("utf-8"))
    d, l, tx = spec["design"], spec["layout"], spec["texture"]
    ident = spec["id"] + "_v2"
    a.out.mkdir(parents=True, exist_ok=True)

    N = 2048
    cols, rj = tx["cols"], tx["rowJoints"]
    nc = len(cols) - 1
    z = [0, l["z0"] - spec["jointDrop"], l["z1"] - spec["jointDrop"], d["H"]]

    # OpenCV reads BGR; convert immediately to RGB float [0..1]
    src_bgr = cv2.imread(str(a.asset / "surface/end_albedo.png"))
    src_rgb = src_bgr[..., ::-1].astype(np.float32) / 255.0
    hero_bgr = cv2.imread(str(a.asset / "plates/hero.jpg"))[600:690, 300:640]
    hero_rgb_lin = lin(hero_bgr[..., ::-1].astype(np.float32) / 255.0).mean((0, 1))

    atlas = np.zeros((N, N, 3), np.float32)
    xs = np.round(np.linspace(0, N, nc + 1)).astype(int)
    ys = [int(round(N * (1 - h / d["H"]))) for h in z]
    yy = lambda row, x: np.interp(x, [70, 1476], rj[row])

    for c in range(nc):
        for r in range(3):  # 0 bottom, 1 middle, 2 top
            top, bot = 2 - r, 3 - r
            x0, x1 = cols[c], cols[c + 1]
            w, h = xs[c + 1] - xs[c], ys[r] - ys[r + 1]
            quad = np.float32([[x0, yy(top, x0)], [x1, yy(top, x1)], [x1, yy(bot, x1)], [x0, yy(bot, x0)]])
            warped = cv2.warpPerspective(
                src_rgb,
                cv2.getPerspectiveTransform(quad, np.float32([[0, 0], [w, 0], [w, h], [0, h]])),
                (w, h),
                flags=cv2.INTER_CUBIC,
                borderMode=cv2.BORDER_REPLICATE,
            )
            cell = lin(warped)
            low = gaussian_filter(cell, sigma=(130, 130, 0), mode="reflect")
            c_mean = np.maximum(cell.mean((0, 1)), 1e-4)
            cell *= np.clip((c_mean / np.maximum(low, 0.04)) ** 0.65, 0.65, 1.55) / c_mean
            atlas[ys[r + 1]:ys[r], xs[c]:xs[c + 1]] = cell

    # Suppress the distinctive dark spalled patch in cell (col=0, row=0) bottom-left of atlas
    # by replacing extreme local low-luminance outlier pixels with clean adjacent panel board texture.
    c0_slice = atlas[ys[1]:ys[0], xs[0]:xs[1]]
    ref_slice = atlas[ys[1]:ys[0], xs[2]:xs[3]]
    if c0_slice.shape == ref_slice.shape:
        ch, cw, _ = c0_slice.shape
        lum_c0 = 0.2126 * c0_slice[:, :, 0] + 0.7152 * c0_slice[:, :, 1] + 0.0722 * c0_slice[:, :, 2]
        med = float(np.median(lum_c0))
        low_c0 = gaussian_filter(lum_c0, sigma=18.0, mode="reflect")
        patch_mask = np.clip((med - low_c0 - 0.14) / 0.12, 0.0, 1.0)
        # Focus specifically on the bottom half where the repeating peeled patch sits
        v_mask = np.linspace(0.0, 1.0, ch, dtype=np.float32)[:, None]
        patch_mask *= np.clip((v_mask - 0.45) / 0.20, 0.0, 1.0)
        patch_mask = gaussian_filter(patch_mask, sigma=6.0, mode="reflect")[:, :, None]
        # Mirror horizontally so tie holes don't stack strangely
        atlas[ys[1]:ys[0], xs[0]:xs[1]] = c0_slice * (1.0 - patch_mask) + ref_slice[:, ::-1, :] * patch_mask

    # Crisp subtle unsharp mask on the 45 px/m source
    blur_s = gaussian_filter(atlas, sigma=(1.5, 1.5, 0), mode="reflect")
    atlas = np.clip(atlas + 0.65 * (atlas - blur_s), 0.16, 1.75)

    # Storey joint groove + vertical panel joint darkening (stored in joint_ao too!)
    joint_ao = np.ones((N, N), dtype=np.float32)
    for y_j in ys[1:3]:
        k = np.abs(np.arange(N) + 0.5 - y_j)
        groove = np.exp(-(k / 1.4) ** 2).astype(np.float32)
        atlas *= (1.0 - 0.52 * groove)[:, None, None]
        joint_ao *= (1.0 - 0.48 * groove)[:, None]
    for x_j in xs[1:-1]:
        k = np.abs(np.arange(N) + 0.5 - x_j)
        groove = np.exp(-(k / 1.1) ** 2).astype(np.float32)
        atlas *= (1.0 - 0.30 * groove)[None, :, None]
        joint_ao *= (1.0 - 0.34 * groove)[None, :]

    tone = hero_rgb_lin / max(float(hero_rgb_lin.mean()), 1e-4) * 0.36
    wall_srgb = np.clip(srgb(atlas * tone), 36.0 / 255.0, 232.0 / 255.0)
    save_rgb_u8(a.out / f"{ident}_Wall_BaseColor.png", wall_srgb)

    wall_lin = lin(wall_srgb)
    wall_height = estimate_height(wall_lin, tiling=False)
    wall_ao = np.clip(estimate_ao(wall_height, CONCRETE_AO_STRENGTH, tiling=False) * joint_ao, 0.25, 1.0)
    wall_rough = estimate_roughness(wall_height, wall_ao, CONCRETE_ROUGH_MIN, CONCRETE_ROUGH_MAX, tiling=False)
    # Slightly rougher in horizontal grooves / tie holes
    wall_rough = np.clip(wall_rough + (1.0 - joint_ao) * 0.14, 0.65, 0.95)
    # Height-based normal in metres (preserving exact joint & board relief)
    g = atlas.mean(2)
    hp = np.clip(g / np.maximum(gaussian_filter(g, sigma=25.0, mode="reflect"), 0.05) - 1.0, -0.5, 0.15)
    wall_norm = normal_from_height_m(gaussian_filter(hp, sigma=1.1, mode="reflect") * 0.024, N / (nc * spec["panel"]), N / d["H"], wrap=False)
    save_rgb_u8(a.out / f"{ident}_Wall_Normal.png", wall_norm)
    save_rgba_u8(a.out / f"{ident}_Wall_MaskMap.png", pack_mask_map(np.zeros_like(wall_ao), wall_ao, wall_height, wall_rough))

    # --- Detail Concrete034 (1.1 x 0.55 m seamless CC0 scan) with full DS-012 PBR MaskMap ---
    det_rgb = Image.open(a.detail / "Concrete034_1K-JPG_Color.jpg").convert("RGB")
    det_arr = np.asarray(det_rgb, dtype=np.float32) / 255.0
    det_lin = lin(det_arr)
    det_lum = 0.2126 * det_lin[:, :, 0] + 0.7152 * det_lin[:, :, 1] + 0.0722 * det_lin[:, :, 2]
    det_low = gaussian_filter(det_lum, sigma=56.0, mode="wrap")
    det_hp = np.clip(det_lum / np.maximum(det_low, 0.05), 0.68, 1.38)
    det_hp = 1.0 + (det_hp / float(det_hp.mean()) - 1.0) * 1.35  # slightly cleaner than 1.8 to avoid harsh blotchiness
    det_color_01 = np.clip(np.repeat((det_hp * 0.5)[:, :, None], 3, axis=2), 0.05, 0.95)
    save_rgb_u8(a.out / f"{ident}_Detail_Color.png", det_color_01)

    det_norm_src = np.asarray(Image.open(a.detail / "Concrete034_1K-JPG_NormalGL.jpg").convert("RGB"), dtype=np.float32) / 255.0
    save_rgb_u8(a.out / f"{ident}_Detail_Normal.png", det_norm_src)

    det_h = estimate_height(np.repeat(det_hp[:, :, None] * 0.5, 3, axis=2), tiling=True)
    det_ao = estimate_ao(det_h, CONCRETE_AO_STRENGTH, tiling=True)
    det_rough = estimate_roughness(det_h, det_ao, CONCRETE_ROUGH_MIN, CONCRETE_ROUGH_MAX, tiling=True)
    save_rgba_u8(a.out / f"{ident}_Detail_MaskMap.png", pack_mask_map(np.zeros_like(det_ao), det_ao, det_h, det_rough))

    # --- Trim Sheet (Bronze window frame + Roof Coping merged into 1 material slot: 512x512) ---
    T = 512
    rng = np.random.default_rng(17)
    trim_col = np.zeros((T, T, 3), dtype=np.float32)
    trim_met = np.zeros((T, T), dtype=np.float32)
    trim_ao = np.ones((T, T), dtype=np.float32)
    trim_h = np.full((T, T), 0.5, dtype=np.float32)
    trim_rgh = np.zeros((T, T), dtype=np.float32)
    # Brushed anisotropic streak noise
    streak_h = gaussian_filter(rng.normal(0.0, 1.0, (T, T)).astype(np.float32), sigma=(0.8, 14.0), mode="wrap")
    streak_h /= max(float(streak_h.std()), 1e-4)
    # Top image rows (UV v in [0.5, 1.0]): Dark Bronze anodized metal
    bronze_lin = np.array([0.056, 0.041, 0.030], dtype=np.float32)[None, None, :] * (1.0 + 0.06 * streak_h[:T // 2, :, None])
    trim_col[:T // 2] = np.clip(srgb(bronze_lin), 0.04, 0.90)
    trim_met[:T // 2] = 0.78
    trim_ao[:T // 2] = np.clip(0.95 + 0.05 * streak_h[:T // 2], 0.85, 1.0)
    trim_h[:T // 2] = np.clip(0.5 + 0.12 * streak_h[:T // 2], 0.0, 1.0)
    trim_rgh[:T // 2] = np.clip(0.38 + 0.05 * streak_h[:T // 2], 0.28, 0.50)
    # Bottom image rows (UV v in [0.0, 0.5]): Zinc/aluminum roof coping
    blotch = gaussian_filter(rng.normal(0.0, 1.0, (T // 2, T)).astype(np.float32), sigma=(12.0, 12.0), mode="wrap")
    blotch /= max(float(blotch.std()), 1e-4)
    coping_lin = np.array([0.40, 0.39, 0.37], dtype=np.float32)[None, None, :] * (1.0 + 0.05 * blotch[:, :, None] + 0.03 * streak_h[T // 2:, :, None])
    trim_col[T // 2:] = np.clip(srgb(coping_lin), 0.04, 0.90)
    trim_met[T // 2:] = 0.65
    trim_ao[T // 2:] = np.clip(0.93 + 0.06 * blotch, 0.80, 1.0)
    trim_h[T // 2:] = np.clip(0.5 + 0.10 * blotch, 0.0, 1.0)
    trim_rgh[T // 2:] = np.clip(0.45 + 0.06 * blotch, 0.32, 0.62)
    save_rgb_u8(a.out / f"{ident}_Trim_BaseColor.png", trim_col)
    save_rgba_u8(a.out / f"{ident}_Trim_MaskMap.png", pack_mask_map(trim_met, trim_ao, trim_h, trim_rgh))

    # --- Gravel (2.5 m tile) with strictly periodic normal (fixes baseline TQ101 2.17!) ---
    M = 1024
    rng_g = np.random.default_rng(3)
    k_g = 56
    pts = (np.stack(np.meshgrid(np.arange(k_g), np.arange(k_g)), -1).reshape(-1, 2) + rng_g.uniform(0.05, 0.95, (k_g * k_g, 2))) / k_g * M
    allp = np.concatenate([pts + [i * M, j * M] for i in (-1, 0, 1) for j in (-1, 0, 1)])
    gy, gx = np.mgrid[:M, :M]
    dist, idx = cKDTree(allp).query(np.c_[gx.ravel(), gy.ravel()], k=2, workers=4)
    edge = np.clip((dist[:, 1] - dist[:, 0]) / 7.0, 0.0, 1.0).reshape(M, M).astype(np.float32)
    own = idx[:, 0].reshape(M, M) % len(pts)
    shade = rng_g.normal(1.0, 0.22, len(pts)).astype(np.float32)[own] * (0.35 + 0.65 * (edge ** 0.7))
    hue = rng_g.uniform(-0.04, 0.04, len(pts)).astype(np.float32)[own]
    grav_lin = np.dstack([shade * (0.235 - hue * 0.5), shade * 0.255, shade * (0.275 + hue * 0.5)])
    grav_srgb = np.clip(srgb(grav_lin), 36.0 / 255.0, 224.0 / 255.0)
    save_rgb_u8(a.out / f"{ident}_Gravel_BaseColor.png", grav_srgb)

    grav_h_m = gaussian_filter(np.sqrt(np.clip(1.0 - (1.0 - edge) ** 2, 0.0, 1.0)), sigma=1.1, mode="wrap") * 0.012
    # Enforce exact periodic continuity on height before gradient
    grav_norm = normal_from_height_m(grav_h_m, M / 2.5, M / 2.5, wrap=True)
    # Apply light wrap-smoothing only on the exact 1 px border? No, pure wrap roll gradient IS strictly periodic!
    save_rgb_u8(a.out / f"{ident}_Gravel_Normal.png", grav_norm)
    grav_h01 = np.clip(grav_h_m / max(float(grav_h_m.max()), 1e-5), 0.0, 1.0)
    grav_ao = estimate_ao(grav_h01, 0.65, tiling=True)
    grav_rgh = estimate_roughness(grav_h01, grav_ao, GRAVEL_ROUGH_MIN, GRAVEL_ROUGH_MAX, tiling=True)
    save_rgba_u8(a.out / f"{ident}_Gravel_MaskMap.png", pack_mask_map(np.zeros_like(grav_ao), grav_ao, grav_h01, grav_rgh))

    # --- Plaza granite slabs (2.4 m tile) with subtle roughness variation ---
    P = 1024
    pv = np.full((P, P), 0.40, dtype=np.float32) + gaussian_filter(rng_g.normal(0.0, 1.0, (P, P)).astype(np.float32), sigma=1.2, mode="wrap") * 0.045
    plaza_ao = np.ones((P, P), dtype=np.float32)
    for r in range(4):
        for q in (0, 1):
            x = (q * 512 + (r % 2) * 256) % P
            f = 1.0 + float(rng_g.normal(0.0, 0.055))
            ix = np.arange(x, x + 512) % P
            pv[r * 256:(r + 1) * 256, ix] *= f
            pv[r * 256:(r + 1) * 256, ix[:4]] *= 0.55
            plaza_ao[r * 256:(r + 1) * 256, ix[:4]] = 0.48
        pv[r * 256:r * 256 + 4] *= 0.55
        plaza_ao[r * 256:r * 256 + 4] = 0.48
    plaza_srgb = np.clip(srgb(pv[..., None] * np.array([0.93, 0.99, 1.03], dtype=np.float32)), 36.0 / 255.0, 232.0 / 255.0)
    save_rgb_u8(a.out / f"{ident}_Plaza_BaseColor.png", plaza_srgb)
    plaza_h = np.clip((pv - pv.min()) / max(float(pv.max() - pv.min()), 1e-4), 0.0, 1.0)
    plaza_rgh = estimate_roughness(plaza_h, plaza_ao, PLAZA_ROUGH_MIN, PLAZA_ROUGH_MAX, tiling=True)
    save_rgba_u8(a.out / f"{ident}_Plaza_MaskMap.png", pack_mask_map(np.zeros_like(plaza_ao), plaza_ao, plaza_h, plaza_rgh))

    # Reuse exact sky HDRs from baseline kit for 1:1 fair lighting comparison
    for sky in ("sky_day.hdr", "sky_dusk.hdr"):
        shutil.copyfile(a.baseline_kit / sky, a.out / sky)

    # Inline TQ101-TQ105 audit
    audit = {
        "Wall_BaseColor": {"lighting_cv": round(lighting_cv(wall_srgb), 4), "p1": round(float(np.percentile(wall_srgb, 1) * 255), 1), "p99": round(float(np.percentile(wall_srgb, 99) * 255), 1)},
        "Wall_Normal": {"convention": normal_convention_gl_ratio(wall_norm)[0], "curl_ratio": round(normal_convention_gl_ratio(wall_norm)[1], 4)},
        "Detail_Color": {"seam_ratio": round(seam_ratio_rgb(det_color_01), 4), "lighting_cv": round(lighting_cv(det_color_01), 4)},
        "Detail_Normal": {"seam_ratio": round(seam_ratio_rgb(det_norm_src, True), 4), "convention": normal_convention_gl_ratio(det_norm_src)[0]},
        "Gravel_BaseColor": {"seam_ratio": round(seam_ratio_rgb(grav_srgb), 4), "lighting_cv": round(lighting_cv(grav_srgb), 4)},
        "Gravel_Normal": {"seam_ratio": round(seam_ratio_rgb(grav_norm, True), 4), "convention": normal_convention_gl_ratio(grav_norm)[0], "curl_ratio": round(normal_convention_gl_ratio(grav_norm)[1], 4)},
        "Plaza_BaseColor": {"seam_ratio": round(seam_ratio_rgb(plaza_srgb), 4)},
        "wallMaskRoughMean": round(float(wall_rough.mean()), 3),
        "wallMaskAoMin": round(float(wall_ao.min()), 3),
        "detailMaskRoughRange": [round(float(det_rough.min()), 3), round(float(det_rough.max()), 3)],
        "gravelSeamFixed": seam_ratio_rgb(grav_norm, True) <= 1.6,
    }
    (a.out / "texture_audit.json").write_text(json.dumps(audit, indent=1), "utf-8")
    print(json.dumps(audit, indent=1))


if __name__ == "__main__":
    main()
