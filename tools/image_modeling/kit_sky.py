"""Overcast day and broken-cloud evening as equirectangular HDR skies, for reflections (both Blender and Unity). python kit_sky.py <spec.json> <out dir>"""
import json
import sys

import cv2
import numpy as np

spec = json.loads(open(sys.argv[1], encoding="utf-8").read()); h, w = 1024, 2048
lat = (.5 - (np.arange(h) + .5) / h) * np.pi; lon = (np.arange(w) + .5) / w * 2 * np.pi - np.pi; lo, la = np.meshgrid(lon, lat)
d = np.dstack([-np.cos(la) * np.cos(lo), np.cos(la) * np.sin(lo), np.sin(la)])  # Blender's equirectangular convention, -X at the left edge
up = np.clip(d[..., 2], .06, 1); u, v = d[..., 0] / (up + .12), d[..., 1] / (up + .12)
rng = np.random.default_rng(11); n = np.zeros((h, w), np.float32); amp = 1
for o in range(7):  # flat cloud deck seen in perspective
    g = cv2.GaussianBlur(np.tile(rng.normal(0, 1, (64, 64)).astype(np.float32), (3, 3)), (0, 0), 1.0)[64:128, 64:128]; s = 3.2 * 2 ** o
    n += amp * cv2.remap(g, ((u * s + 7 * o) % 64).astype(np.float32), ((v * s * 1.7 + 5 * o) % 64).astype(np.float32), cv2.INTER_LINEAR, borderMode=cv2.BORDER_WRAP); amp *= .55
n = (n - n.mean()) / n.std() * np.clip((d[..., 2] - .03) / .16, 0, 1); e = np.clip(d[..., 2:3], 0, 1); hz = np.exp(-e * 6)
day = np.array([.80, .85, .92]) * (1 + .16 * n[..., None] * (1 - .6 * hz)) * (.88 + .12 * hz)
s = np.array(spec["light"]["dusk"]["to"]); s = s / np.linalg.norm(s); c = np.clip(d @ s, 0, 1)[..., None]; k = 1 / (1 + np.exp(-(n[..., None] - .1) * 2.6))
clear = np.array([.10, .17, .34]) * (1 - hz) + np.array([.62, .36, .22]) * hz * (.45 + .55 * c); cloud = np.array([.20, .17, .22]) * (1 - .4 * hz) + np.array([1.5, .62, .27]) * c ** 3 * .9 + np.array([.35, .16, .10]) * hz
dusk = clear * (1 - k) + cloud * k + np.array([6, 2.6, .9]) * c ** 90
for name, x in (("day", day), ("dusk", dusk)):
    cv2.imwrite(f"{sys.argv[2]}/sky_{name}.hdr", np.where(d[..., 2:3] > -.01, x, x[h // 2 - 4:h // 2 - 3] * .5)[..., ::-1].astype(np.float32))
