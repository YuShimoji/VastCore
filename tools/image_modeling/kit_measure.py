"""Window corners in the Unity pictures of the kit and of the present model: against the plate (px) and against a regular grid (cm). Also the comparison sheets.

    python kit_measure.py <spec.json> <kit dir> <modern_hall dir>
"""
import json
import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont

from kit_pose import corners, quads

spec, kit, now = json.loads(Path(sys.argv[1]).read_text("utf-8")), Path(sys.argv[2]), Path(sys.argv[3]); shots = kit / "unity/out"
pose = json.loads((kit / "pose.json").read_text("utf-8")); old = json.loads((now / "solution.json").read_text("utf-8")); q = old["params"]
models = {"kit": ("hero_day_lod0_kit", pose["design"]["plates"]["hero"]["camera"], {**spec["design"], **spec["layout"]}),
          "now": ("heroNowCam_day_lod0_now", old["plates"]["hero"], {"W": q["W"], "D": q["D"], "H": q["zt"], "S": q["S"], "Zc": q["zc"], "xa": q["xa"]})}
seen = {tuple(map(int, k.split(","))): np.array(c) for k, c in pose["observedWindows"]["hero"].items()}; report = {}
for name, (file, cam, v) in models.items():
    img = cv2.imread(str(shots / f"{file}.png")); R, t, f = np.array(cam["R"]), np.array(cam["t"]), cam["focalPx"]; c = np.array(cam["size"]) / 2
    H = np.array([[f, 0, c[0]], [0, f, c[1]], [0, 0, 1]]) @ np.c_[R[:, 0], R[:, 2], t]  # wall plane y=0: (x, z, 1) -> pixel
    at = lambda M, p: cv2.perspectiveTransform(np.float64(p).reshape(-1, 1, 2), M).reshape(-1, 2)
    C = corners({**v, "xa": v["xa"]}); hull = at(H, [(C[k][0], C[k][2]) for k in ("ot", "et", "e", "o")]); found = quads(img, hull)
    match = {}  # nearest plate window
    for w in found:
        k = min(seen, key=lambda k: np.linalg.norm(seen[k].mean(0) - w.mean(0)))
        if np.linalg.norm(seen[k].mean(0) - w.mean(0)) < 40:
            match[k] = w
    px = np.array([np.linalg.norm(match[k] - seen[k], axis=1) for k in match]).ravel()
    # regular grid x = a + p i + s (right), z = z_j + s (top), fitted to the corners in metres on the wall
    rows, rhs = [], []
    for (i, j), w in match.items():
        for (x, z), (r, u) in zip(at(np.linalg.inv(H), w), ((0, 1), (1, 1), (1, 0), (0, 0))):
            rows += [[1, i, r, 0, 0], [0, 0, u, j == 0, j == 1]]; rhs += [x, z]
    sol, *_ = np.linalg.lstsq(np.float64(rows), np.float64(rhs), rcond=None); e = np.linalg.norm((np.float64(rows) @ sol - rhs).reshape(-1, 2), axis=1)
    missing = sorted(f"{i},{j}" for (i, j) in seen if (i, j) not in match)
    report[name] = {"windowsFound": len(match), "windowsExpected": len(seen), "missingWindows": missing, "againstPlatePx": {"rms": round(float((px ** 2).mean() ** .5), 1), "max": round(float(px.max()), 1)}, "againstRegularGridCm": {"rms": round(float((e ** 2).mean() ** .5 * 100), 1), "max": round(float(e.max() * 100), 1)}, "grid": dict(zip(("x0", "pitch", "win", "z0", "z1"), np.round(sol, 2).tolist()))}
    # Overlay image: red=plate observed, green=Unity detected, cyan=fitted regular grid, yellow=missing plate window
    ov = img.copy()
    cv2.polylines(ov, [np.int32(np.round(hull * 8))], True, (180, 180, 180), 1, cv2.LINE_AA, 3)
    for (i, j), c_obs in seen.items():
        color = (0, 0, 255) if (i, j) in match else (0, 220, 255)
        cv2.polylines(ov, [np.int32(np.round(c_obs * 8))], True, color, 2, cv2.LINE_AA, 3)
        if (i, j) in match:
            cv2.polylines(ov, [np.int32(np.round(match[(i, j)] * 8))], True, (0, 255, 0), 2, cv2.LINE_AA, 3)
            x0, pitch, win, z0, z1 = sol
            z = z0 if j == 0 else z1
            g_pts = at(H, [(x0 + pitch * i, z + win), (x0 + pitch * i + win, z + win), (x0 + pitch * i + win, z), (x0 + pitch * i, z)])
            cv2.polylines(ov, [np.int32(np.round(g_pts * 8))], True, (255, 255, 0), 1, cv2.LINE_AA, 3)
    cv2.imwrite(str(kit / f"measure_overlay_{name}.png"), ov)
print(json.dumps(report, indent=1)); (kit / "measure.json").write_text(json.dumps(report, indent=1), "utf-8")
font = ImageFont.truetype("C:/Windows/Fonts/meiryo.ttc", 22)
def sheet(path, cells, across=2, size=(936, 624)):
    im = Image.new("RGB", (size[0] * across, size[1] * -(-len(cells) // across)))
    for n, (file, text) in enumerate(cells):
        at = (n % across * size[0], n // across * size[1]); im.paste(Image.open(file).convert("RGB").resize(size, Image.LANCZOS), at); d = ImageDraw.Draw(im); b = d.textbbox((at[0] + 8, at[1] + 6), text, font=font); d.rectangle((b[0] - 6, b[1] - 4, b[2] + 6, b[3] + 4), fill=(20, 20, 20)); d.text((at[0] + 8, at[1] + 6), text, font=font, fill="white")
    im.save(path, quality=88)
U = lambda n: shots / f"{n}.png"; pair = lambda s, t, l=0: [(U(f"{s}_lod{l}_now"), "現在版：" + t), (U(f"{s}_lod{l}_kit"), "部品式：" + t)]
sheet(kit / "compare_day.jpg", [*pair("hero_day", "図の視点・昼"), *pair("near_day", "窓の近景・昼"), *pair("close_day", "見上げ・昼"), *pair("wall_day", "壁から2 m"), *pair("aerial_day", "俯瞰")])
sheet(kit / "compare_dusk.jpg", [*pair("hero_dusk", "図の視点・夕方"), *pair("near_dusk", "窓の近景・夕方"), *pair("close_dusk", "見上げ・夕方")])
sheet(kit / "compare_plate.jpg", [(now / "plates/hero.jpg", "図"), (U("hero_day_lod0_kit"), "部品式（Unity）"), (now / "plates/check.jpg", "図（正面寄り）"), (U("check_day_lod0_kit"), "部品式（Unity）"), (now / "plates/aerial.jpg", "図（俯瞰）"), (U("aerial_day_lod0_kit"), "部品式（Unity）")])
sheet(kit / "compare_lod.jpg", [(U("hero_day_lod0_kit"), "LOD0"), (U("hero_day_lod1_kit"), "LOD1（同じ視点）"), (U("hero_day_lod2_kit"), "LOD2（同じ視点）"), (U("roof_day_lod0_kit"), "屋根"), (U("far2_day_lod0_kit"), "2倍の距離 LOD0"), (U("far2_day_lod1_kit"), "2倍の距離 LOD1"), (U("far5_day_lod0_kit"), "5倍の距離 LOD0"), (U("far5_day_lod2_kit"), "5倍の距離 LOD2")])
sheet(kit / "measure_overlay.jpg", [(kit / "measure_overlay_now.png", f"現在版 重畳 (検出 {report['now']['windowsFound']}/{report['now']['windowsExpected']}, 赤=図 緑=Unity 水色=規則格子)"), (kit / "measure_overlay_kit.png", f"部品式 重畳 (検出 {report['kit']['windowsFound']}/{report['kit']['windowsExpected']}, 赤=図 緑=Unity 水色=規則格子)")])
