"""VIM-003 parts kit: wall panel atlas from the window-free wall picture, near detail from the CC0 concrete, and a gravel tile.

    python kit_texture.py --asset <modern_hall> --spec kit_modern_hall.json --out <kit>/model --detail <Storefront texture folder>

Atlas: 5 panels across, 3 storeys (bottom, middle, top); each cell is cut out along the joints of the picture, straightened, and evened out,
so the smeared borders of the picture are never used and no crack or stain is cut at an arbitrary place.
"""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np

p = argparse.ArgumentParser(); [p.add_argument(f"--{k}", type=Path, required=True) for k in ("asset", "spec", "out", "detail")]; a = p.parse_args()
spec = json.loads(a.spec.read_text("utf-8")); d, l, tx = spec["design"], spec["layout"], spec["texture"]; ident = spec["id"]; a.out.mkdir(parents=True, exist_ok=True)
N = 2048; cols, rj = tx["cols"], tx["rowJoints"]; nc = len(cols) - 1
z = [0, l["z0"] - spec["jointDrop"], l["z1"] - spec["jointDrop"], d["H"]]
src = cv2.imread(str(a.asset / "surface/end_albedo.png")).astype(np.float32) / 255
lin = lambda c: np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4); srgb = lambda c: np.where(c <= .0031308, c * 12.92, 1.055 * np.clip(c, 0, None) ** (1 / 2.4) - .055)
hero = lin(cv2.imread(str(a.asset / "plates/hero.jpg"))[600:690, 300:640].astype(np.float32) / 255).mean((0, 1))
atlas = np.zeros((N, N, 3), np.float32); xs = np.round(np.linspace(0, N, nc + 1)).astype(int); ys = [int(round(N * (1 - h / d["H"]))) for h in z]  # image y of z
yy = lambda row, x: np.interp(x, [70, 1476], rj[row])
for c in range(nc):
    for r in range(3):  # 0 bottom
        top, bot = 2 - r, 3 - r; x0, x1 = cols[c], cols[c + 1]; w, h = xs[c + 1] - xs[c], ys[r] - ys[r + 1]
        quad = np.float32([[x0, yy(top, x0)], [x1, yy(top, x1)], [x1, yy(bot, x1)], [x0, yy(bot, x0)]])
        cell = lin(cv2.warpPerspective(src, cv2.getPerspectiveTransform(quad, np.float32([[0, 0], [w, 0], [w, h], [0, h]])), (w, h), flags=cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE)).astype(np.float32)
        low = cv2.GaussianBlur(cell, (0, 0), 130, borderType=cv2.BORDER_REFLECT)
        cell *= (cell.mean((0, 1)) / low) ** .6 / cell.mean((0, 1))
        atlas[ys[r + 1]:ys[r], xs[c]:xs[c + 1]] = cell
atlas = np.clip(atlas + .7 * (atlas - cv2.GaussianBlur(atlas, (0, 0), 1.6)), .15, 1.8)  # the picture is 45 px/m: give edges back
for y in ys[1:3]:  # storey joints: the straightened cut leaves half of the groove; draw it back, 2.5 cm
    k = np.abs(np.arange(N) + .5 - y); atlas *= (1 - .55 * np.exp(-(k / 1.3) ** 2))[:, None, None]
tone = hero / hero.mean() * .36
cv2.imwrite(str(a.out / f"{ident}_Wall_BaseColor.png"), np.uint8(np.clip(srgb(atlas * tone), 0, 1) * 255 + .5))


def normal(height, mx, my, wrap=False):
    """height in metres, pixels per metre in x and y -> OpenGL normal map"""
    b = "wrap" if wrap else "edge"; q = np.pad(height, 1, mode=b)
    gx, gy = (q[1:-1, 2:] - q[1:-1, :-2]) / 2 * mx, (q[:-2, 1:-1] - q[2:, 1:-1]) / 2 * my
    n = np.dstack([-gx, -gy, np.ones_like(gx)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    return np.uint8((n[..., ::-1] * .5 + .5) * 255 + .5)


g = atlas.mean(2); hp = np.clip(g / cv2.GaussianBlur(g, (0, 0), 25) - 1, -.5, .15)
cv2.imwrite(str(a.out / f"{ident}_Wall_Normal.png"), normal(cv2.GaussianBlur(hp, (0, 0), 1.2) * .022, N / (nc * spec["panel"]), N / d["H"]))
# near detail: grain of the CC0 concrete, mean 0.5 linear (URP multiplies by 2), normal as it is
c = cv2.imread(str(a.detail / "Concrete034_1K-JPG_Color.jpg")).astype(np.float32).mean(2) / 255; c = lin(c)
c = c / cv2.GaussianBlur(np.tile(c, (3, 3)), (0, 0), 60)[c.shape[0]:2 * c.shape[0], c.shape[1]:2 * c.shape[1]]; c = 1 + (c / c.mean() - 1) * 1.8
cv2.imwrite(str(a.out / f"{ident}_Detail_Color.png"), np.uint8(np.clip(c * .5, 0, 1) * 255 + .5))
cv2.imwrite(str(a.out / f"{ident}_Detail_Normal.png"), cv2.imread(str(a.detail / "Concrete034_1K-JPG_NormalGL.jpg")))
# gravel, 2.5 m tile: rounded stones 3-6 cm, wrapped nearest-cell pattern
M = 1024; rng = np.random.default_rng(3); k = 56; pts = (np.stack(np.meshgrid(np.arange(k), np.arange(k)), -1).reshape(-1, 2) + rng.uniform(.05, .95, (k * k, 2))) / k * M
from scipy.spatial import cKDTree
allp = np.concatenate([pts + [i * M, j * M] for i in (-1, 0, 1) for j in (-1, 0, 1)]); gy, gx = np.mgrid[:M, :M]
dist, idx = cKDTree(allp).query(np.c_[gx.ravel(), gy.ravel()], k=2, workers=4); edge = np.clip((dist[:, 1] - dist[:, 0]) / 7, 0, 1).reshape(M, M); own = idx[:, 0].reshape(M, M) % len(pts)
shade = rng.normal(1, .22, len(pts))[own] * (.35 + .65 * edge ** .7); hue = rng.uniform(-.04, .04, len(pts))[own]
grav = np.dstack([shade * (.235 - hue * .5), shade * .255, shade * (.275 + hue * .5)]); cv2.imwrite(str(a.out / f"{ident}_Gravel_BaseColor.png"), np.uint8(np.clip(srgb(grav), 0, 1) * 255 + .5))
cv2.imwrite(str(a.out / f"{ident}_Gravel_Normal.png"), normal(cv2.GaussianBlur(np.sqrt(1 - (1 - edge) ** 2), (0, 0), 1) * .012, M / 2.5, M / 2.5, True))
# plaza for the comparison scene: granite slabs 1.2 x 0.6 m, 2.4 m tile
P = 1024; pv = np.full((P, P), .40, np.float32) + cv2.GaussianBlur(rng.normal(0, 1, (P, P)).astype(np.float32), (0, 0), 1.2) * .05
for r in range(4):
    for q in (0, 1):
        x = (q * 512 + (r % 2) * 256) % P; f = 1 + rng.normal(0, .06); ix = np.arange(x, x + 512) % P; pv[r * 256:(r + 1) * 256, ix] *= f; pv[r * 256:(r + 1) * 256, ix[:4]] *= .5
    pv[r * 256:r * 256 + 4] *= .5
cv2.imwrite(str(a.out / f"{ident}_Plaza_BaseColor.png"), np.uint8(np.clip(srgb(pv[..., None] * np.array([.93, .99, 1.03])), 0, 1) * 255 + .5))
print("tone", tone[::-1], "cells", nc, "x 3")
