"""VIM-003 Minimal Verification 2: measure Greybox-First Nano Banana plates against exact Blender guide cameras
AND via kit_pose.py camera re-solve, comparing directly to baseline text-only plates.

    python greybox_measure.py --spec kit_modern_hall.json --gb <greybox_exp> --baseline-pose <kit>/pose.json --baseline-plates <modern_hall>/plates
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy.optimize import least_squares

from kit_pose import corners, quads, window
from solve import look_at, project, rodrigues


def main() -> None:
    p = argparse.ArgumentParser()
    p.add_argument("--spec", type=Path, required=True)
    p.add_argument("--gb", type=Path, required=True)
    p.add_argument("--baseline-pose", type=Path, required=True)
    p.add_argument("--baseline-plates", type=Path, required=True)
    p.add_argument("--marks", type=Path, required=True)
    a = p.parse_args()

    spec = json.loads(a.spec.read_text("utf-8"))
    design = spec["design"]
    layout = spec["layout"]
    guides = json.loads((a.gb / "guides/guide_corners.json").read_text("utf-8"))
    base_pose = json.loads(a.baseline_pose.read_text("utf-8"))
    gb_marks = json.loads(a.marks.read_text("utf-8"))

    names = [n for n in ("hero", "check", "aerial") if n in gb_marks and (a.gb / f"plates/gb_{n}.jpg").exists()]
    fixed_report = {}
    obs = {}
    sizes = {}
    overlays = []

    for n in names:
        img = cv2.imread(str(a.gb / f"plates/gb_{n}.jpg"))
        sz = img.shape[1::-1]
        sizes[n] = sz
        g = guides[n]
        m = gb_marks[n]
        sx, sy = sz[0] / g["camera"]["size"][0], sz[1] / g["camera"]["size"][1]

        # Scale guide corners if Nano Banana returned slightly different resolution of same aspect
        g_block = {k: np.array([pt[0] * sx, pt[1] * sy]) for k, pt in g["block"].items()}
        g_wins = {tuple(map(int, k.split(","))): np.array([[pt[0] * sx, pt[1] * sy] for pt in pts]) for k, pts in g["windows"].items()}

        # Detect dark window quads inside marked front face
        front = np.float32([m[k] for k in ("ot", "et", "e", "o")])
        q = quads(img, front)
        h = cv2.getPerspectiveTransform(front, np.float32([[0, 1], [1, 1], [1, 0], [0, 0]]))
        obs[n] = {}
        for c in q:
            u, w = cv2.perspectiveTransform(np.float32([[c.mean(0)]]), h)[0, 0]
            i = round((u * design["W"] - layout["x0"] - design["win"] / 2) / layout["pitch"])
            j = int(w * design["H"] > (layout["z0"] + layout["z1"] + design["win"]) / 2)
            if 0 <= i < spec["bays"] and w * design["H"] > design["Zc"]:
                obs[n][(i, j)] = c

        # Direct fixed-guide error (no camera cheating!)
        b_err = {k: float(np.linalg.norm(np.array(m[k]) - g_block[k])) for k in m if k in g_block}
        b_rms = float(np.sqrt(np.mean([v * v for v in b_err.values()])))
        w_errs = [np.linalg.norm(obs[n][k] - g_wins[k], axis=1) for k in obs[n] if k in g_wins]
        w_flat = np.concatenate(w_errs) if w_errs else np.array([0.0])
        w_rms_px = float(np.sqrt(np.mean(w_flat * w_flat)))
        R = np.array(g["camera"]["R"])
        t = np.array(g["camera"]["t"])
        depth = float((R @ np.array([design["W"] / 2, 0, design["H"] / 2]) + t)[2])
        w_rms_m = w_rms_px * depth / (g["camera"]["focalPx"] * sx)

        fixed_report[n] = {
            "size": list(sz),
            "guideSize": g["camera"]["size"],
            "windowsFound": len(obs[n]),
            "fixedGuideBlockRmsPx": round(b_rms, 2),
            "fixedGuideBlock": {k: round(v, 1) for k, v in b_err.items()},
            "fixedGuideWindowRmsPx": round(w_rms_px, 2),
            "fixedGuideWindowMaxPx": round(float(w_flat.max()), 1),
            "fixedGuideWindowRmsM": round(w_rms_m, 3),
        }

        ov = img.copy()
        # Cyan = exact Blender whitebox guide, Red = detected/marked Nano Banana geometry
        for pts in g_wins.values():
            cv2.polylines(ov, [np.int32(np.round(pts * 8))], True, (255, 255, 0), 2, cv2.LINE_AA, 3)
        for pts in obs[n].values():
            cv2.polylines(ov, [np.int32(np.round(pts * 8))], True, (0, 0, 255), 2, cv2.LINE_AA, 3)
        for k, pt in g_block.items():
            cv2.circle(ov, (int(round(pt[0])), int(round(pt[1]))), 6, (255, 255, 0), 2)
        for k, pt in m.items():
            cv2.drawMarker(ov, (int(round(pt[0])), int(round(pt[1]))), (0, 0, 255), cv2.MARKER_CROSS, 12, 2)
        ov_path = a.gb / f"overlay_gb_{n}.png"
        cv2.imwrite(str(ov_path), ov)
        overlays.append((n, ov_path))

    # Re-solve cameras identically to kit_pose.py ("design" and "free" modes)
    solve_report = {}
    for mode, free in (("design", []), ("free", ["xa", "x0", "pitch", "z0", "z1", "W", "D", "H", "Zc", "win"])):
        base = {**design, **layout}
        def unpack(x):
            return {**base, **dict(zip(free, x))}, {n: x[len(free) + 7 * k:][:7] for k, n in enumerate(names)}
        def errors(x):
            v, cam = unpack(x)
            C = corners(v)
            return {
                n: (
                    project(cam[n], np.array([C[k] for k in gb_marks[n]], float), sizes[n]) - np.array([gb_marks[n][k] for k in gb_marks[n]]),
                    project(cam[n], np.array([window(v, i, j) for i, j in obs[n]], float).reshape(-1, 3), sizes[n]) - np.array(list(obs[n].values())).reshape(-1, 2),
                )
                for n in names
            }
        def res(x):
            return np.concatenate([np.r_[c.ravel() / len(c) ** 0.5, w.ravel() / max(len(w), 1) ** 0.5] for c, w in errors(x).values()])
        start = [base[k] for k in free]
        for n in names:
            s = spec["start"][n]
            start = np.r_[start, look_at(s["eye"], s["target"], s["focal"])]
        r = least_squares(res, start, loss="soft_l1", f_scale=5, x_scale="jac", max_nfev=80)
        v, cam = unpack(r.x)
        rms = lambda e: round(float(np.sqrt((e ** 2).sum(1).mean())), 2)
        solve_report[mode] = {"layout": {k: round(float(v[k]), 3) for k in v}, "plates": {}}
        for n, (c, w) in errors(r.x).items():
            R, t = rodrigues(cam[n][1:4]), cam[n][4:7]
            depth = (R @ np.array([v["W"] / 2, 0, v["H"] / 2]) + t)[2]
            solve_report[mode]["plates"][n] = {
                "blockRmsPx": rms(c),
                "windowRmsPx": rms(w),
                "windowMaxPx": round(float(np.linalg.norm(w, axis=1).max()), 1),
                "windowRmsM": round(rms(w) * depth / float(np.exp(cam[n][0])), 3),
                "windows": len(obs[n]),
            }

    out = {
        "fixedGuideError": fixed_report,
        "greyboxSolve": solve_report,
        "baselineDesignSolve": {n: {k: base_pose["design"]["plates"][n][k] for k in ("blockRmsPx", "windowRmsPx", "windowMaxPx", "windowRmsM", "windows")} for n in names},
        "baselineFreeLayout": base_pose["free"]["layout"],
        "designTarget": {**design, **layout},
    }
    (a.gb / "greybox_measure.json").write_text(json.dumps(out, indent=1), "utf-8")
    print(json.dumps(out, indent=1))

    # Build side-by-side comparison sheet: whitebox guide | baseline text-only | greybox-guided | wireframe overlay
    font = ImageFont.truetype("C:/Windows/Fonts/meiryo.ttc", 20)
    size = (624, 416)
    im = Image.new("RGB", (size[0] * 4, size[1] * len(names)), (18, 18, 18))
    for row, n in enumerate(names):
        bf = base_pose["design"]["plates"][n]
        gf = solve_report["design"]["plates"][n]
        fg = fixed_report[n]
        cells = [
            (a.gb / f"guides/whitebox_{n}.png", f"白箱ガイド: {n}"),
            (a.baseline_plates / f"{n}.jpg", f"従来(テキスト): 窓{bf['windowRmsM']}m 外形{bf['blockRmsPx']}px"),
            (a.gb / f"plates/gb_{n}.jpg", f"Greybox生成: 窓{gf['windowRmsM']}m 外形{gf['blockRmsPx']}px"),
            (a.gb / f"overlay_gb_{n}.png", f"固定カメラ重畳: 水色=設計 赤=検出 (窓{fg['fixedGuideWindowRmsM']}m)"),
        ]
        for col, (fp, label) in enumerate(cells):
            at_xy = (col * size[0], row * size[1])
            im.paste(Image.open(fp).convert("RGB").resize(size, Image.LANCZOS), at_xy)
            d = ImageDraw.Draw(im)
            b = d.textbbox((at_xy[0] + 6, at_xy[1] + 4), label, font=font)
            d.rectangle((b[0] - 4, b[1] - 2, b[2] + 4, b[3] + 2), fill=(18, 18, 18))
            d.text((at_xy[0] + 6, at_xy[1] + 4), label, font=font, fill="white")
    im.save(a.gb / "compare_greybox.jpg", quality=90)


if __name__ == "__main__":
    main()
