"""VIM-003: pose a held-out plate from a few corner landmarks when SIFT finds no features (plain concrete).

    python holdout_pose.py --asset <dir> --plate check --marks <landmarks json {"name":[x,y]}> --out <views.json>

Only the camera (focal, rotation, position) is fitted; the building's dimensions come from solution.json and stay fixed, so the
picture is still an unused view of the model. Writes a views.json entry usable by export.py --views.
"""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np
from scipy.optimize import least_squares

from solve import Recipe, look_at, project, rodrigues

p = argparse.ArgumentParser()
p.add_argument("--asset", type=Path, required=True)
p.add_argument("--plate", required=True)
p.add_argument("--marks", type=Path, required=True)
p.add_argument("--out", type=Path, required=True)
p.add_argument("--height", type=float, default=1.7)
p.add_argument("--eye", default="0,-110,1.7")
p.add_argument("--target", default="38,0,10")
a = p.parse_args()
recipe = Recipe(json.loads((a.asset / "recipe.json").read_text("utf-8")))
sol = json.loads((a.asset / "solution.json").read_text("utf-8"))
pts = recipe.points(np.array([sol["params"][n] for n in recipe.names]))
marks = {k: v for k, v in json.loads(a.marks.read_text("utf-8"))[a.plate].items() if k in pts}
img = cv2.imread(str(a.asset / "plates" / f"{a.plate}.jpg")); size = img.shape[1::-1]
names = list(marks)
X = np.array([pts[n] for n in names]); uv = np.array([marks[n][:2] for n in names])
best = None
for f0 in (700, 1000, 1400):
    x0 = look_at([float(v) for v in a.eye.split(",")], [float(v) for v in a.target.split(",")], f0)
    def residual(c):  # landmarks + the photographer's eye height (1.7 m, as the plate prompt says)
        R_, t_ = rodrigues(c[1:4]), c[4:7]
        return np.r_[((project(c, X, size) - uv) / 3.0).ravel(), ((-R_.T @ t_)[2] - a.height) / 0.4]
    r = least_squares(residual, x0, loss="soft_l1")
    if best is None or r.cost < best.cost:
        best = r
c = best.x
res = np.linalg.norm(project(c, X, size) - uv, axis=1)
R, t = rodrigues(c[1:4]), c[4:7]
cam = {"R": R.tolist(), "t": t.tolist(), "eye": (-R.T @ t).tolist(), "focalPx": float(np.exp(c[0])), "size": list(size)}
view = {"name": f"plate_{a.plate}_unused", "camera": cam, "size": list(size), "alpha": True}
a.out.write_text(json.dumps([view], indent=1), "utf-8")
print("focal", round(cam["focalPx"]), "eye", np.round(cam["eye"], 1), "landmark residual px", dict(zip(names, np.round(res, 1))), "rms", round(float(np.sqrt((res ** 2).mean())), 1))
