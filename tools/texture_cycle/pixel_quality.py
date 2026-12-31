"""Offline pixel quality checks (TQ101-TQ105) mirroring TextureQuality.cs (DS-012 §4.2).

Runs without Unity using Pillow + NumPy. Row order is flipped vertically to match
Unity's Texture2D.GetPixels() bottom-to-top coordinate convention so TQ105 (GL/DX curl)
matches Unity identically.

Usage:
    python tools/texture_cycle/pixel_quality.py <path> [--tiling | --no-tiling] [--json]
"""
from __future__ import annotations

import argparse
import json
import math
import re
import sys
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Iterable

import numpy as np
from PIL import Image

SEAM_LIMIT = 1.6
CLIP_LIMIT = 0.01
ALBEDO_LOW = 30.0
ALBEDO_HIGH = 243.0
LIGHTING_LIMIT = 0.12
CONVENTION_MARGIN = 1.25

KIND_PATTERNS: list[tuple[str, tuple[str, ...], tuple[str, ...]]] = [
    ("normaldx", ("normaldx",), ("nor_dx", "normal_dx")),
    ("normal", ("normalgl", "normal", "nor", "norgl"), ()),
    ("height", ("displacement", "disp", "height", "bump"), ()),
    ("roughness", ("roughness", "rough"), ()),
    ("occlusion", ("ambientocclusion", "ao", "occlusion"), ()),
    ("arm", ("arm",), ()),
    ("metallic", ("metallic", "metalness", "metal"), ()),
    ("mask", ("opacity", "alpha", "mask"), ()),
    ("emission", ("emission", "emissive"), ()),
    ("color", ("color", "colour", "diff", "diffuse", "albedo", "basecolor", "col"), ()),
]


@dataclass
class PixelFinding:
    code: str
    severity: str
    path: str
    message: str


@dataclass
class PixelMetrics:
    path: str
    kind: str
    width: int
    height: int
    seam_ratio: float | None = None
    clipped_fraction: float | None = None
    p1: float | None = None
    p99: float | None = None
    lighting_cv: float | None = None
    normal_convention: str | None = None
    normal_curl_ratio: float | None = None


def infer_kind(path: Path) -> str:
    stem = path.stem.lower()
    tokens = [t for t in re.split(r"[^a-z0-9]+", stem) if t]
    for name, tok_list, contains_list in KIND_PATTERNS:
        if any(sub in stem for sub in contains_list):
            return name
        if any(t in tok_list for t in tokens):
            return name
    return "unknown"


def _downsample_if_large(arr: np.ndarray, max_dim: int = 1024) -> np.ndarray:
    h, w = arr.shape[:2]
    if max(h, w) <= max_dim:
        return arr
    factor = int(math.ceil(max(h, w) / max_dim))
    nh = (h // factor) * factor
    nw = (w // factor) * factor
    trimmed = arr[:nh, :nw]
    if arr.ndim == 2:
        return trimmed.reshape(nh // factor, factor, nw // factor, factor).mean(axis=(1, 3))
    return trimmed.reshape(nh // factor, factor, nw // factor, factor, arr.shape[2]).mean(axis=(1, 3))


def _percentile_sorted(values: np.ndarray, q: float) -> float:
    s = np.sort(values)
    idx = min(len(s) - 1, max(0, int(math.ceil(q * len(s))) - 1))
    return float(s[idx])


def seam_ratio(lum: np.ndarray) -> float:
    h, w = lum.shape
    if w < 4 or h < 4:
        return 1.0
    cols = np.abs(lum[:, 1:] - lum[:, :-1]).sum(axis=0)
    wrap_x = float(np.abs(lum[:, 0] - lum[:, -1]).sum())
    ratio_x = wrap_x / max(1e-9, _percentile_sorted(cols, 0.99))

    rows = np.abs(lum[1:, :] - lum[:-1, :]).sum(axis=1)
    wrap_y = float(np.abs(lum[0, :] - lum[-1, :]).sum())
    ratio_y = wrap_y / max(1e-9, _percentile_sorted(rows, 0.99))
    return max(ratio_x, ratio_y)


def clipped_fraction(lum: np.ndarray) -> float:
    if lum.size == 0:
        return 0.0
    clipped = np.count_nonzero((lum <= 1.0 / 255.0) | (lum >= 254.0 / 255.0))
    return float(clipped) / float(lum.size)


def hist_percentile(lum: np.ndarray, q: float) -> float:
    if lum.size == 0:
        return 0.0
    bins = np.clip(np.rint(lum * 255.0).astype(np.int32), 0, 255)
    hist = np.bincount(bins.ravel(), minlength=256)
    target = int(math.ceil(q * lum.size))
    csum = np.cumsum(hist)
    idx = int(np.searchsorted(csum, target, side="left"))
    return float(min(255, idx))


def lighting_variation(lum: np.ndarray, blocks: int = 8) -> float:
    h, w = lum.shape
    if w < blocks or h < blocks:
        return 0.0
    ys = (np.arange(h) * blocks) // h
    xs = (np.arange(w) * blocks) // w
    block_ids = ys[:, None] * blocks + xs[None, :]
    sums = np.bincount(block_ids.ravel(), weights=lum.ravel(), minlength=blocks * blocks)
    counts = np.bincount(block_ids.ravel(), minlength=blocks * blocks)
    means = sums / np.maximum(1, counts)
    mean = float(means.mean())
    if mean <= 1e-6:
        return 0.0
    return float(np.sqrt(np.mean((means - mean) ** 2)) / mean)


def normal_convention(rgb_unity: np.ndarray) -> tuple[str, float]:
    h, w, _ = rgb_unity.shape
    if w < 8 or h < 8:
        return "unknown", 1.0
    nx = rgb_unity[:, :, 0] * 2.0 - 1.0
    ny = rgb_unity[:, :, 1] * 2.0 - 1.0
    nz = np.maximum(0.05, rgb_unity[:, :, 2] * 2.0 - 1.0)
    gx = -nx / nz
    gy = -ny / nz

    dgy_dx = (np.roll(gy, -1, axis=1) - np.roll(gy, 1, axis=1)) * 0.5
    dgx_dy = (np.roll(gx, -1, axis=0) - np.roll(gx, 1, axis=0)) * 0.5
    curl_gl = float(np.abs(dgy_dx - dgx_dy).sum())
    curl_dx = float(np.abs(-dgy_dx - dgx_dy).sum())
    ratio = curl_gl / max(1e-9, curl_dx)
    if ratio * CONVENTION_MARGIN < 1.0:
        return "gl", ratio
    if ratio > CONVENTION_MARGIN:
        return "dx", ratio
    return "unknown", ratio


def check_image(path: Path, kind: str | None = None, tiling: bool = True) -> tuple[PixelMetrics, list[PixelFinding]]:
    img = Image.open(path).convert("RGB")
    w, h = img.size
    rgb = np.asarray(img, dtype=np.float32) / 255.0
    # Flip vertically to match Unity Texture2D.GetPixels() (row 0 = bottom)
    rgb_unity = np.flipud(rgb)
    rgb_ds = _downsample_if_large(rgb_unity, 1024)

    resolved_kind = kind or infer_kind(path)
    is_normal = resolved_kind in ("normal", "normaldx")
    lum = rgb_ds[:, :, 1] if is_normal else (
        0.2126 * rgb_ds[:, :, 0] + 0.7152 * rgb_ds[:, :, 1] + 0.0722 * rgb_ds[:, :, 2]
    )

    metrics = PixelMetrics(path=str(path).replace("\\", "/"), kind=resolved_kind, width=w, height=h)
    findings: list[PixelFinding] = []

    if tiling:
        sr = seam_ratio(lum)
        metrics.seam_ratio = round(sr, 4)
        if sr > SEAM_LIMIT:
            findings.append(PixelFinding(
                "TQ101", "warning", metrics.path,
                f"Seam ratio {sr:.2f} exceeds {SEAM_LIMIT:.1f} (visible tiling seam)",
            ))

    if resolved_kind == "color":
        cf = clipped_fraction(lum)
        p1 = hist_percentile(lum, 0.01)
        p99 = hist_percentile(lum, 0.99)
        lv = lighting_variation(lum)
        metrics.clipped_fraction = round(cf, 5)
        metrics.p1 = p1
        metrics.p99 = p99
        metrics.lighting_cv = round(lv, 4)
        if cf > CLIP_LIMIT:
            findings.append(PixelFinding(
                "TQ102", "warning", metrics.path,
                f"Clipped pixels {cf * 100:.1f}% exceeds {CLIP_LIMIT * 100:.0f}%",
            ))
        if p1 < ALBEDO_LOW or p99 > ALBEDO_HIGH:
            findings.append(PixelFinding(
                "TQ103", "warning", metrics.path,
                f"Albedo p1..p99 is sRGB {p1:.0f}..{p99:.0f} (expected {ALBEDO_LOW:.0f}..{ALBEDO_HIGH:.0f})",
            ))
        if lv > LIGHTING_LIMIT:
            findings.append(PixelFinding(
                "TQ104", "warning", metrics.path,
                f"Lighting variation CV {lv * 100:.1f}% exceeds {LIGHTING_LIMIT * 100:.0f}%",
            ))

    if is_normal:
        conv, ratio = normal_convention(rgb_ds)
        metrics.normal_convention = conv
        metrics.normal_curl_ratio = round(ratio, 4)
        expected = "dx" if resolved_kind == "normaldx" else "gl"
        if conv != "unknown" and conv != expected:
            findings.append(PixelFinding(
                "TQ105", "error", metrics.path,
                f"Normal convention mismatch: expected {expected.upper()}, measured {conv.upper()} (ratio {ratio:.2f})",
            ))

    return metrics, findings


def iter_images(target: Path) -> Iterable[Path]:
    exts = {".png", ".jpg", ".jpeg", ".tga", ".bmp", ".tif", ".tiff"}
    if target.is_file():
        yield target
        return
    for p in sorted(target.rglob("*")):
        if p.is_file() and p.suffix.lower() in exts:
            yield p


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target", type=Path, help="Image file or directory")
    parser.add_argument("--kind", default=None, help="Override texture kind (color/normal/normaldx/...)")
    parser.add_argument("--no-tiling", action="store_true", help="Skip TQ101 seam check")
    parser.add_argument("--json", action="store_true", help="Output JSON")
    parser.add_argument("--strict", action="store_true", help="Exit 1 on warnings as well as errors")
    args = parser.parse_args(argv)

    all_metrics = []
    all_findings = []
    for img_path in iter_images(args.target):
        m, fs = check_image(img_path, kind=args.kind, tiling=not args.no_tiling)
        all_metrics.append(asdict(m))
        all_findings.extend(asdict(f) for f in fs)

    if args.json:
        print(json.dumps({"metrics": all_metrics, "findings": all_findings}, ensure_ascii=False, indent=2))
    else:
        for m in all_metrics:
            parts = [f"{m['path']} [{m['kind']} {m['width']}x{m['height']}]"]
            if m["seam_ratio"] is not None:
                parts.append(f"seam={m['seam_ratio']:.2f}")
            if m["p1"] is not None:
                parts.append(f"p1..p99={m['p1']:.0f}..{m['p99']:.0f}")
            if m["lighting_cv"] is not None:
                parts.append(f"cv={m['lighting_cv']*100:.1f}%")
            if m["normal_convention"] is not None:
                parts.append(f"norm={m['normal_convention']}({m['normal_curl_ratio']:.2f})")
            print("  " + " | ".join(parts))
        for f in all_findings:
            print(f"  [{f['severity'].upper()}] {f['code']} {f['path']}: {f['message']}")

    has_error = any(f["severity"] == "error" for f in all_findings)
    has_warn = any(f["severity"] == "warning" for f in all_findings)
    return 1 if (has_error or (args.strict and has_warn)) else 0


if __name__ == "__main__":
    raise SystemExit(main())
