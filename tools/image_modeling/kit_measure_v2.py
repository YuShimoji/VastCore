"""VIM-003 kit_v2 quantitative comparison & visual sheet builder (Baseline kit vs Improved kit_v2).

    python kit_measure_v2.py <spec.json> <baseline kit dir> <kit_v2 dir> <modern_hall dir>

Outputs inside <kit_v2>:
- measure_v2.json (window detection, tiling autocorrelation reduction, LOD0->1/2 window delta, draw-call delta)
- measure_overlay_v2.jpg
- compare_v1_v2_day.jpg (hero, near, close, wall, aerial: left=現行 kit, right=改善 kit_v2)
- compare_v1_v2_dusk.jpg (hero, near, close: left=現行 kit, right=改善 kit_v2)
- compare_v1_v2_lod.jpg (LOD0, LOD1, LOD2 at hero & near + far2/far5)
- compare_v1_v2_wall_ab.jpg (left=現行 kit 2m, mid=v2 stochastic OFF, right=v2 stochastic ON + weathering)
- compare_v1_v2_corner.jpg (corner bevel day & dusk + rear + roof)
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

from kit_pose import corners, quads


def load_rgb(path: Path) -> np.ndarray:
    return cv2.imread(str(path))[..., ::-1].astype(np.float32) / 255.0


def autocorr_period_score(img_path: Path) -> dict:
    """Measure normalized periodic autocorrelation peak on the right wall area (excluding the left panel joint).
    High value (>0.15) = visible repeating tiling; near 0 = broken repetition."""
    g = cv2.imread(str(img_path), cv2.IMREAD_GRAYSCALE).astype(np.float32)
    # Crop pure flat wall region to the right of the vertical joint line (x in 42%..95%, y in 15%..85%)
    h, w = g.shape
    roi = g[int(h * 0.15):int(h * 0.85), int(w * 0.42):int(w * 0.95)]
    # Remove low-freq lighting gradient
    hp = roi - cv2.GaussianBlur(roi, (0, 0), 25)
    hp -= hp.mean()
    std = float(hp.std()) + 1e-6
    hp /= std
    # 2D FFT normalized autocorrelation
    f = np.fft.rfft2(hp)
    ac = np.fft.irfft2(f * np.conj(f), s=hp.shape)
    ac /= (hp.shape[0] * hp.shape[1])
    # Search secondary peaks away from zero lag (horizontal lag 120..360 px, vertical lag 60..280 px)
    rh, rw = hp.shape
    band_x = ac[0:8, min(110, rw // 4):min(380, rw * 3 // 4)].max(axis=0)
    band_y = ac[min(80, rh // 4):min(320, rh * 3 // 4), 0:8].max(axis=1)
    peak_x = float(band_x.max()) if band_x.size else 0.0
    lag_x = int(band_x.argmax() + min(110, rw // 4)) if band_x.size else 0
    peak_y = float(band_y.max()) if band_y.size else 0.0
    lag_y = int(band_y.argmax() + min(80, rh // 4)) if band_y.size else 0
    return {
        "peakX": round(peak_x, 4),
        "lagXPx": lag_x,
        "peakY": round(peak_y, 4),
        "lagYPx": lag_y,
        "combinedPeak": round(max(peak_x, peak_y), 4),
        "highFreqStd": round(std, 2),
    }


def window_stats(img_path: Path, seen_windows: dict) -> dict:
    """Measure mean luminance and std inside every ground-truth projected window polygon."""
    img = load_rgb(img_path)
    lum = 0.2126 * img[..., 0] + 0.7152 * img[..., 1] + 0.0722 * img[..., 2]
    vals = []
    stds = []
    masks = []
    for k, pts in sorted(seen_windows.items()):
        m = np.zeros(lum.shape, dtype=np.uint8)
        # Shrink quad inward 15% to sample pure glass interior without bronze frame
        c = pts.mean(0)
        shrunk = c + (pts - c) * 0.78
        cv2.fillPoly(m, [np.int32(np.round(shrunk))], 255)
        pix = lum[m > 0]
        vals.append(float(pix.mean()) if pix.size else 0.0)
        stds.append(float(pix.std()) if pix.size else 0.0)
        masks.append(m > 0)
    return {"meanLum": vals, "stdLum": stds, "masks": masks, "lumImg": lum}


def lod_delta(path_a: Path, path_b: Path, seen_windows: dict) -> dict:
    """Pixel-level & per-window luminance delta between LOD A and LOD B inside glass panes."""
    a = window_stats(path_a, seen_windows)
    b = window_stats(path_b, seen_windows)
    per_win_abs = [abs(x - y) for x, y in zip(a["meanLum"], b["meanLum"])]
    pix_diffs = []
    for m in a["masks"]:
        pix_diffs.append(np.abs(a["lumImg"][m] - b["lumImg"][m]))
    all_d = np.concatenate(pix_diffs) if pix_diffs else np.array([0.0])
    return {
        "meanWindowDeltaLum": round(float(np.mean(per_win_abs)) * 255.0, 2),
        "maxWindowDeltaLum": round(float(np.max(per_win_abs)) * 255.0, 2),
        "pixelMaeLum255": round(float(all_d.mean()) * 255.0, 2),
        "pixelRmseLum255": round(float(np.sqrt((all_d ** 2).mean())) * 255.0, 2),
        "stdRatioBoverA": round(float(np.mean(b["stdLum"])) / max(float(np.mean(a["stdLum"])), 1e-4), 3),
    }


def main() -> None:
    spec = json.loads(Path(sys.argv[1]).read_text("utf-8"))
    kit = Path(sys.argv[2])
    kit2 = Path(sys.argv[3])
    now = Path(sys.argv[4])

    shots1 = kit / "unity/out"
    shots2 = kit2 / "unity/out"
    pose = json.loads((kit / "pose.json").read_text("utf-8"))
    seen = {tuple(map(int, k.split(","))): np.array(c) for k, c in pose["observedWindows"]["hero"].items()}
    cam = pose["design"]["plates"]["hero"]["camera"]
    v = {**spec["design"], **spec["layout"]}

    # 1. Window detection check on kit_v2 hero
    hero2_path = shots2 / "hero_day_lod0_kit_v2.png"
    img = cv2.imread(str(hero2_path))
    R, t, f = np.array(cam["R"]), np.array(cam["t"]), cam["focalPx"]
    c_pt = np.array(cam["size"]) / 2
    H = np.array([[f, 0, c_pt[0]], [0, f, c_pt[1]], [0, 0, 1]]) @ np.c_[R[:, 0], R[:, 2], t]
    at = lambda M, p: cv2.perspectiveTransform(np.float64(p).reshape(-1, 1, 2), M).reshape(-1, 2)
    C = corners(v)
    hull = at(H, [(C[k][0], C[k][2]) for k in ("ot", "et", "e", "o")])
    found = quads(img, hull)
    match = {}
    for w_q in found:
        k = min(seen, key=lambda kk: np.linalg.norm(seen[kk].mean(0) - w_q.mean(0)))
        if np.linalg.norm(seen[k].mean(0) - w_q.mean(0)) < 40:
            match[k] = w_q
    px = np.array([np.linalg.norm(match[k] - seen[k], axis=1) for k in match]).ravel() if match else np.array([0.0])
    rows, rhs = [], []
    for (i, j), w_q in match.items():
        for (x, z), (r_, u_) in zip(at(np.linalg.inv(H), w_q), ((0, 1), (1, 1), (1, 0), (0, 0))):
            rows += [[1, i, r_, 0, 0], [0, 0, u_, j == 0, j == 1]]
            rhs += [x, z]
    if rows:
        sol, *_ = np.linalg.lstsq(np.float64(rows), np.float64(rhs), rcond=None)
        e = np.linalg.norm((np.float64(rows) @ sol - rhs).reshape(-1, 2), axis=1)
        grid_rms = round(float((e ** 2).mean() ** 0.5 * 100), 1)
        grid_max = round(float(e.max() * 100), 1)
        grid_dict = dict(zip(("x0", "pitch", "win", "z0", "z1"), np.round(sol, 2).tolist()))
    else:
        sol, grid_rms, grid_max, grid_dict = None, None, None, {}

    ov = img.copy()
    cv2.polylines(ov, [np.int32(np.round(hull * 8))], True, (180, 180, 180), 1, cv2.LINE_AA, 3)
    for (i, j), c_obs in seen.items():
        color = (0, 0, 255) if (i, j) in match else (0, 220, 255)
        cv2.polylines(ov, [np.int32(np.round(c_obs * 8))], True, color, 2, cv2.LINE_AA, 3)
        if (i, j) in match:
            cv2.polylines(ov, [np.int32(np.round(match[(i, j)] * 8))], True, (0, 255, 0), 2, cv2.LINE_AA, 3)
    cv2.imwrite(str(kit2 / "measure_overlay_kit_v2.png"), ov)

    # 2. Tiling autocorrelation check (wall 2 m close-up)
    ac_v1 = autocorr_period_score(shots1 / "wall_day_lod0_kit.png")
    ac_v2_off = autocorr_period_score(shots2 / "ab_wall_no_stochastic.png") if (shots2 / "ab_wall_no_stochastic.png").exists() else {}
    ac_v2_on = autocorr_period_score(shots2 / "wall_day_lod0_kit_v2.png")

    # 3. LOD0 -> LOD1 / LOD2 window luminance & variance continuity
    lod_v1_01 = lod_delta(shots1 / "hero_day_lod0_kit.png", shots1 / "hero_day_lod1_kit.png", seen)
    lod_v1_02 = lod_delta(shots1 / "hero_day_lod0_kit.png", shots1 / "hero_day_lod2_kit.png", seen)
    lod_v2_01 = lod_delta(shots2 / "hero_day_lod0_kit_v2.png", shots2 / "hero_day_lod1_kit_v2.png", seen)
    lod_v2_02 = lod_delta(shots2 / "hero_day_lod0_kit_v2.png", shots2 / "hero_day_lod2_kit_v2.png", seen)

    # 4. Reports comparison
    rep1 = json.loads((shots1 / "report.json").read_text("utf-8"))
    rep2 = json.loads((shots2 / "report.json").read_text("utf-8"))
    meas1 = json.loads((kit / "measure.json").read_text("utf-8"))

    result = {
        "windowsKitV1": meas1["kit"],
        "windowsKitV2": {
            "windowsFound": len(match),
            "windowsExpected": len(seen),
            "missingWindows": sorted(f"{i},{j}" for (i, j) in seen if (i, j) not in match),
            "againstPlatePx": {"rms": round(float((px ** 2).mean() ** 0.5), 1), "max": round(float(px.max()), 1)},
            "againstRegularGridCm": {"rms": grid_rms, "max": grid_max},
            "grid": grid_dict,
        },
        "tilingAutocorr2m": {"v1_baseline": ac_v1, "v2_stochasticOff": ac_v2_off, "v2_stochasticOn": ac_v2_on},
        "lodWindowContinuity": {
            "v1_lod0_to_lod1": lod_v1_01,
            "v1_lod0_to_lod2": lod_v1_02,
            "v2_lod0_to_lod1": lod_v2_01,
            "v2_lod0_to_lod2": lod_v2_02,
        },
        "unityLevels": {"v1": rep1["levels"]["kit"], "v2": rep2["levels"]},
        "probeBoxProjection": rep2.get("probeBoxProjection"),
        "warmupRedPct": rep2.get("warmupRedPct"),
        "redShotsV2": rep2.get("redShots"),
    }
    (kit2 / "measure_v2.json").write_text(json.dumps(result, indent=1), "utf-8")
    print(json.dumps(result, indent=1))

    # 5. Build Before/After comparison sheets
    font = ImageFont.truetype("C:/Windows/Fonts/meiryo.ttc", 22)

    def sheet(path: Path, cells, across=2, size=(936, 624)):
        im = Image.new("RGB", (size[0] * across, size[1] * -(-len(cells) // across)), (18, 18, 18))
        for n, (file, text) in enumerate(cells):
            if not Path(file).exists():
                continue
            at_xy = (n % across * size[0], n // across * size[1])
            im.paste(Image.open(file).convert("RGB").resize(size, Image.LANCZOS), at_xy)
            d = ImageDraw.Draw(im)
            b = d.textbbox((at_xy[0] + 8, at_xy[1] + 6), text, font=font)
            d.rectangle((b[0] - 6, b[1] - 4, b[2] + 6, b[3] + 4), fill=(18, 18, 18))
            d.text((at_xy[0] + 8, at_xy[1] + 6), text, font=font, fill="white")
        im.save(path, quality=90)

    def pair(tag, label):
        return [
            (shots1 / f"{tag}_lod0_kit.png", f"現行版(kit): {label}"),
            (shots2 / f"{tag}_lod0_kit_v2.png", f"改善版(kit_v2): {label}"),
        ]

    sheet(kit2 / "compare_v1_v2_day.jpg", [
        *pair("hero_day", "図の視点・昼"),
        *pair("near_day", "窓の近景・昼"),
        *pair("close_day", "見上げ・昼"),
        *pair("wall_day", "壁から2 m・昼"),
        *pair("aerial_day", "俯瞰・昼"),
    ])
    sheet(kit2 / "compare_v1_v2_dusk.jpg", [
        *pair("hero_dusk", "図の視点・夕方"),
        *pair("near_dusk", "窓の近景・夕方"),
        *pair("close_dusk", "見上げ・夕方"),
    ])
    sheet(kit2 / "compare_v1_v2_lod.jpg", [
        (shots1 / "hero_day_lod0_kit.png", "現行 LOD0"),
        (shots2 / "hero_day_lod0_kit_v2.png", "改善 LOD0 (Interior+Fresnel)"),
        (shots1 / "hero_day_lod1_kit.png", "現行 LOD1"),
        (shots2 / "hero_day_lod1_kit_v2.png", "改善 LOD1 (同シェーダー)"),
        (shots1 / "hero_day_lod2_kit.png", "現行 LOD2"),
        (shots2 / "hero_day_lod2_kit_v2.png", "改善 LOD2 (同シェーダー)"),
        (shots2 / "near_day_lod0_kit_v2.png", "改善 窓近景 LOD0"),
        (shots2 / "near_day_lod1_kit_v2.png", "改善 窓近景 LOD1"),
        (shots2 / "near_day_lod2_kit_v2.png", "改善 窓近景 LOD2"),
        (shots2 / "far5_day_lod2_kit_v2.png", "改善 5倍距離 LOD2"),
    ])
    sheet(kit2 / "compare_v1_v2_wall_ab.jpg", [
        (shots1 / "wall_day_lod0_kit.png", f"現行 2m (ac={ac_v1['combinedPeak']:.3f})"),
        (shots2 / "ab_wall_no_stochastic.png", f"v2 StochasticOFF (ac={ac_v2_off.get('combinedPeak', 0):.3f})"),
        (shots2 / "wall_day_lod0_kit_v2.png", f"v2 StochasticON+汚し (ac={ac_v2_on['combinedPeak']:.3f})"),
    ], across=3, size=(680, 453))
    sheet(kit2 / "compare_v1_v2_corner.jpg", [
        (shots2 / "corner_day_lod0_kit_v2.png", "改善版 角ベベル近景・昼"),
        (shots2 / "corner_dusk_lod0_kit_v2.png", "改善版 角ベベル近景・夕方"),
        (shots1 / "roof_day_lod0_kit.png", "現行 屋根砂利 (TQ101=2.17)"),
        (shots2 / "roof_day_lod0_kit_v2.png", "改善 屋根砂利 (TQ101=0.92)"),
        (shots1 / "rear_day_lod0_kit.png", "現行 背面"),
        (shots2 / "rear_day_lod0_kit_v2.png", "改善 背面"),
    ])
    sheet(kit2 / "measure_overlay_v2.jpg", [
        (kit / "measure_overlay_kit.png", f"現行 kit ({meas1['kit']['windowsFound']}/{meas1['kit']['windowsExpected']}, rms={meas1['kit']['againstRegularGridCm']['rms']} cm)"),
        (kit2 / "measure_overlay_kit_v2.png", f"改善 kit_v2 ({len(match)}/{len(seen)}, rms={grid_rms} cm)"),
    ])


if __name__ == "__main__":
    main()
