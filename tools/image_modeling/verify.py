"""Does the finished model look like the plates, including plates that never shaped it?

Hold-out plates (recipe "holdout") get a camera from their matches while every dimension stays frozen. Then the model is
rendered through each camera and compared with the plate:
 - outline: overlap (IoU) of the model's silhouette with the object cut out of the plate,
 - slide:   how far local patches of the render sit from the same patch in the plate; no patch is dropped,
 - chance:  the same number against the mirrored plate, i.e. what unrelated pictures would give.

    python verify.py --asset <dir> --blender <blender.exe>      # verify.json, render/plate_*.png
"""
from __future__ import annotations

import argparse
import json
import subprocess
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import cv2
import numpy as np
from scipy.optimize import least_squares

from charts import registration
from solve import Solver, rodrigues


def pose_holdouts(folder: Path, names: list[str]) -> dict:
    solver = Solver(folder)
    solution = json.loads((folder / "solution.json").read_text("utf-8"))
    dims = np.array([solution["params"][n] for n in solver.recipe.names])
    cams = {n: np.r_[np.log(p["focalPx"]), cv2.Rodrigues(np.array(p["R"]))[0].ravel(), p["t"]] for n, p in solution["plates"].items()}
    out = {}
    for n in names:
        image = cv2.imread(str(folder / "plates" / f"{n}.jpg"))
        solver.plates[n] = {"image": image, "size": image.shape[1::-1]}
    solver._sift()
    pts = solver.recipe.points(dims)
    for n in names:
        cam = solver._resect(n, dims, cams)
        if cam is None:
            out[n] = None
            continue
        size = solver.plates[n]["size"]
        near = np.log(0.972 * size[0])  # one wall alone cannot tell a long lens from a far camera: keep the lens the prompt asked for
        low, high = np.full(7, -np.inf), np.full(7, np.inf)
        low[0], high[0] = near - 0.15, near + 0.15
        for limit in (25, 10, 6):
            links = []
            for other in cams:
                solver._link(dims, {other: cams[other], n: cam}, limit)
                links += solver.links
            def fun(x):
                return np.concatenate([*[solver._transfer(l, pts, {l[0]: cams[l[0]], n: x}).ravel() / 1.5 for l in links], [(x[0] - near) / 0.05]])
            cam = least_squares(fun, np.clip(cam, low + 1e-6, high - 1e-6), bounds=(low, high), loss="soft_l1", x_scale="jac", max_nfev=60).x
        R = rodrigues(cam[1:4])
        out[n] = {"focalPx": float(np.exp(cam[0])), "size": list(size), "R": R.tolist(), "t": cam[4:7].tolist(), "eye": np.round(-R.T @ cam[4:7], 3).tolist(),
                  "transfers": int(sum(len(l[3]) for l in links))}
    solution["holdout"] = out
    (folder / "solution.json").write_text(json.dumps(solution, ensure_ascii=False, indent=1), "utf-8")
    return out


def compare(folder: Path, name: str, ground: float) -> dict:
    plate = cv2.imread(str(folder / "plates" / f"{name}.jpg"))
    render = cv2.imread(str(folder / "render" / f"plate_{name}.png"), cv2.IMREAD_UNCHANGED)
    alpha = render[..., 3]
    solid = (alpha > 127).astype(np.uint8)
    # cut the object out of the plate: only a band around the predicted outline is undecided
    band = lambda px: cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * px + 1, 2 * px + 1))
    label = np.full(solid.shape, cv2.GC_PR_FGD, np.uint8)
    label[solid == 0] = cv2.GC_PR_BGD
    label[cv2.dilate(solid, band(45)) == 0] = cv2.GC_BGD
    label[cv2.erode(solid, band(45)) == 1] = cv2.GC_FGD
    cv2.grabCut(plate, label, None, np.zeros((1, 65)), np.zeros((1, 65)), 4, cv2.GC_INIT_WITH_MASK)
    cut = np.isin(label, (cv2.GC_FGD, cv2.GC_PR_FGD))
    rows = slice(0, int(ground))  # below the ground line the grass hides the wall: not comparable
    a, b = solid[rows].astype(bool), cut[rows]
    flat = np.where(alpha[..., None] > 127, render[..., :3], 0).astype(np.uint8)
    def slides(picture):
        r = registration(flat, picture, 64, -1.0)["rows"]
        keep = [solid[int(y) - 32:int(y) + 32, int(x) - 32:int(x) + 32].mean() > 0.98 for x, y in r[:, :2]]
        r = r[np.array(keep, bool)]
        d = np.hypot(r[:, 2], r[:, 3])
        return {"patches": len(d), "medianPx": round(float(np.median(d)), 1), "p90Px": round(float(np.percentile(d, 90)), 1), "within6px": round(float((d <= 6).mean()), 3)}
    return {"outlineIoU": round(float((a & b).sum() / (a | b).sum()), 4), "slide": slides(plate), "chance": slides(plate[:, ::-1])}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--asset", type=Path, required=True)
    parser.add_argument("--blender", required=True)
    args = parser.parse_args()
    folder = args.asset.resolve()
    recipe = json.loads((folder / "recipe.json").read_text("utf-8"))
    held = pose_holdouts(folder, recipe.get("holdout", []))
    solution = json.loads((folder / "solution.json").read_text("utf-8"))
    cameras = {**solution["plates"], **{n: c for n, c in held.items() if c}}
    subprocess.run([args.blender, "-b", "--factory-startup", "-P", str(Path(__file__).with_name("export.py")), "--", "--asset", str(folder),
                    "--plates", ",".join(cameras), "--no-fbx"], check=True, capture_output=True)
    solver = Solver(folder)
    pts = solver.recipe.points(np.array([solution["params"][n] for n in solver.recipe.names]))
    feet = np.array([p for p in pts.values() if abs(p[2]) < 0.2])
    def job(n):
        c = cameras[n]
        Y = feet @ np.array(c["R"]).T + c["t"]
        return n, {"holdout": n in held, **compare(folder, n, (c["focalPx"] * Y[:, 1] / Y[:, 2]).min() + c["size"][1] / 2 - 8)}
    with ThreadPoolExecutor(4) as pool:
        result = dict(pool.map(job, cameras))
    result.update({n: {"holdout": True, "rejected": "no pose"} for n, c in held.items() if not c})
    (folder / "verify.json").write_text(json.dumps(result, indent=1), "utf-8")
    for n, r in result.items():
        print(n, json.dumps(r))
