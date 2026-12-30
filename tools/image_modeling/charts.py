"""Orthographic charts: every wall gets one flat, metric image that all later stages share.

A chart is a rectangle in the world (origin, u to the right, v up, both unit vectors) seen from outside.
Plates are resampled onto charts through the solved cameras; the plate is chosen per wall, by sampling
density and by how well it agreed with the model on that wall, never by blending disagreeing plates.
"""
from __future__ import annotations

import json
from pathlib import Path

import cv2
import numpy as np

from solve import Recipe, project


class Asset:
    def __init__(self, folder: Path):
        self.dir = Path(folder)
        self.recipe = Recipe(json.loads((self.dir / "recipe.json").read_text("utf-8")))
        self.solution = json.loads((self.dir / "solution.json").read_text("utf-8"))
        self.env = self.solution["params"]
        self.points = {k: np.array(eval(c, {"__builtins__": {}}, self.env), float) for k, c in self.recipe._code.items()}

    def value(self, expr) -> float:
        return float(eval(str(expr), {"__builtins__": {}}, self.env))

    def camera(self, plate: str):
        p = self.solution["plates"][plate]
        return np.r_[np.log(p["focalPx"]), cv2.Rodrigues(np.array(p["R"]))[0].ravel(), p["t"]], p["size"], np.array(p["eye"])

    def chart(self, name: str) -> dict:
        c = self.recipe.data["charts"][name]
        u, v = np.array(c["u"], float), np.array(c.get("v", [0, 0, 1]), float)
        return {"name": name, "origin": np.array([self.value(e) for e in c["origin"]]), "u": u, "v": v,
                "n": np.cross(u, v), "w": self.value(c["width"]), "h": self.value(c["height"]), "raw": c}

    def grid(self, chart: dict, ppm: float) -> np.ndarray:
        """World position of every chart pixel; row 0 is the top."""
        W, H = round(chart["w"] * ppm), round(chart["h"] * ppm)
        x, y = (np.arange(W) + 0.5) / ppm, chart["h"] - (np.arange(H) + 0.5) / ppm
        return chart["origin"] + x[None, :, None] * chart["u"] + y[:, None, None] * chart["v"]

    def rectify(self, chart: dict, plate: str, ppm: float):
        """(image, density in plate pixels per metre) of one plate resampled onto the chart."""
        if chart["raw"].get("quad", {}).get("plate") == plate:
            return self._rectify_quad(chart, plate, ppm)
        cam, size, eye = self.camera(plate)
        P = self.grid(chart, ppm)
        uv = project(cam, P.reshape(-1, 3), size).reshape(*P.shape[:2], 2).astype(np.float32)
        image = cv2.imread(str(self.dir / "plates" / f"{plate}.jpg"))
        out = cv2.remap(image, uv[..., 0], uv[..., 1], cv2.INTER_CUBIC, borderMode=cv2.BORDER_CONSTANT)
        du, dv = np.gradient(uv, axis=1), np.gradient(uv, axis=0)
        area = np.abs(du[..., 0] * dv[..., 1] - du[..., 1] * dv[..., 0])
        facing = ((eye - P) @ chart["n"]) > 0
        ok = facing & (uv[..., 0] > 0) & (uv[..., 0] < size[0] - 1) & (uv[..., 1] > 0) & (uv[..., 1] < size[1] - 1)
        return out, np.sqrt(area) * ppm * ok

    def _rectify_quad(self, chart, plate, ppm):
        """Texture-only plate: its proportions contradict the solved dimensions, so it had no say in them.
        Its wall corners are laid straight onto the model's corners."""
        names = chart["raw"]["quad"]["points"]
        marks = json.loads((self.dir / "landmarks.json").read_text("utf-8"))[plate]
        d = np.array([self.points[n] for n in names]) - chart["origin"]
        dst = np.float32(np.c_[d @ chart["u"], chart["h"] - d @ chart["v"]] * ppm)
        H = cv2.getPerspectiveTransform(np.float32([marks[n][:2] for n in names]), dst)
        size = (round(chart["w"] * ppm), round(chart["h"] * ppm))
        image = cv2.imread(str(self.dir / "plates" / f"{plate}.jpg"))
        side = np.sqrt(cv2.contourArea(np.float32([marks[n][:2] for n in names])) / cv2.contourArea(dst / np.float32(ppm)))
        return cv2.warpPerspective(image, H, size, flags=cv2.INTER_CUBIC), np.full(size[::-1], side)

    def rank(self, chart: dict, ppm: float = 40) -> list[tuple[str, float]]:
        rows = []
        for plate in self.solution["plates"]:
            if plate in chart["raw"].get("exclude", []):
                continue
            _, d = self.rectify(chart, plate, ppm)
            rows.append((plate, round(float(np.median(d)), 1)))
        return sorted(rows, key=lambda r: -r[1])


def registration(fixed: np.ndarray, moving: np.ndarray, cell: int = 48, min_ncc: float = 0.35) -> dict:
    """How far has the content of `moving` slid against `fixed`? Local NCC on a grid of patches.

    Returns per-cell shifts (px, moving minus fixed) and a summary. Both images must have one size.
    """
    def prep(a):
        g = cv2.cvtColor(a, cv2.COLOR_BGR2GRAY).astype(np.float32) if a.ndim == 3 else a.astype(np.float32)
        return cv2.GaussianBlur(g, (0, 0), 1.2) - cv2.GaussianBlur(g, (0, 0), 9)
    a, b = prep(fixed), prep(moving)
    H, W = a.shape
    r, reach = cell // 2, cell // 2
    rows = []
    for y in range(r + reach, H - r - reach, cell):
        for x in range(r + reach, W - r - reach, cell):
            t = a[y - r:y + r, x - r:x + r]
            if t.std() < 2.0:
                continue
            s = cv2.matchTemplate(b[y - r - reach:y + r + reach, x - r - reach:x + r + reach], t, cv2.TM_CCOEFF_NORMED)
            _, score, _, (mx, my) = cv2.minMaxLoc(s)
            rows.append((x, y, mx - reach, my - reach, score))
    rows = np.array(rows) if rows else np.zeros((0, 5))
    good = rows[rows[:, 4] > min_ncc]
    shift = np.hypot(good[:, 2], good[:, 3])
    return {"cells": len(rows), "matched": len(good), "matchedRatio": round(len(good) / max(1, len(rows)), 3),
            "medianShiftPx": round(float(np.median(shift)), 2) if len(good) else None,
            "p90ShiftPx": round(float(np.percentile(shift, 90)), 2) if len(good) else None,
            "medianNcc": round(float(np.median(good[:, 4])), 3) if len(good) else None, "rows": good}


def align(fixed: np.ndarray, moving: np.ndarray, report: dict, max_shift: float = 14.0) -> np.ndarray:
    """Warp `moving` onto `fixed` with a smooth field fitted to the trusted shifts."""
    rows = report["rows"]
    rows = rows[np.hypot(rows[:, 2], rows[:, 3]) <= max_shift]
    H, W = fixed.shape[:2]
    if len(rows) < 6:
        return moving
    gx, gy = np.meshgrid(np.arange(0, W, 16), np.arange(0, H, 16))
    d2 = (gx[..., None] - rows[:, 0]) ** 2 + (gy[..., None] - rows[:, 1]) ** 2
    w = np.exp(-d2 / (2 * 70.0 ** 2)) * rows[:, 4] ** 2
    base = np.median(rows[:, 2:4], 0)
    k = 0.05
    field = [(w @ rows[:, i] + k * base[i - 2]) / (w.sum(-1) + k) for i in (2, 3)]
    fx, fy = (cv2.resize(f.astype(np.float32), (W, H), interpolation=cv2.INTER_CUBIC) for f in field)
    mx, my = np.meshgrid(np.arange(W, dtype=np.float32), np.arange(H, dtype=np.float32))
    return cv2.remap(moving, mx + fx, my + fy, cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE)
