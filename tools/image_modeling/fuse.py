"""Fuse solved walls, silhouettes and relief into one closed mesh with an atlas and LODs.

Every chart is a slab: a plane (or cylinder), a thickness, a silhouette and a relief picture. The solid is the
union of the slabs as one signed distance field, so crumbled tops, openings and wall junctions need no booleans.
Vertex normals come from the field without relief and the normal map carries all relief: every LOD shades alike.

    python fuse.py --asset <dir> [--voxel 0.035] [--lods 40000,12000,3000]

recipe.json "charts".<name>: "thickness", optional "relief" (metres between joint and stone, default 0.032).
Output: model/<id>_{BaseColor,Normal,Mask}.png, model/<id>.npz (LOD arrays for export.py), model/fuse.json
"""
from __future__ import annotations

import argparse
import itertools
import json
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import cv2
import fast_simplification
import numpy as np
from scipy import ndimage, sparse
from skimage.measure import marching_cubes

from charts import Asset
from surface import fill_key

MAP = 100  # px per metre of the silhouette and relief fields used for geometry


class Slab:
    def __init__(self, asset: Asset, name: str):
        self.name, self.chart = name, asset.chart(name)
        raw = self.chart["raw"]
        self.T = asset.value(raw["thickness"])
        sheet = cv2.imread(str(asset.dir / "surface" / f"{name}_albedo.png"), cv2.IMREAD_UNCHANGED)
        self.albedo, self.alpha = sheet[..., :3], sheet[..., 3].astype(np.float32) / 255
        self.ppm = sheet.shape[1] / self.chart["w"]
        gray = cv2.imread(str(asset.dir / "surface" / f"{name}_height.png"), 0)
        size = self.alpha.shape[::-1]
        gray = cv2.resize(gray, size, interpolation=cv2.INTER_CUBIC)
        gray = fill_key(cv2.merge([gray] * 3), self.alpha)[..., 0].astype(np.float32)
        inside = gray[self.alpha > 0.5]
        lo, mid, hi = np.percentile(inside, (5, 50, 95))
        h = (gray - mid) / max(hi - lo, 1) * float(raw.get("relief", 0.032))
        broad = cv2.resize(cv2.GaussianBlur(cv2.resize(h, None, fx=1 / 8, fy=1 / 8, interpolation=cv2.INTER_AREA), (0, 0), 0.15 * self.ppm), size)
        self.height = np.clip(h - 0.7 * broad, -3 * float(raw.get("relief", 0.032)), 3 * float(raw.get("relief", 0.032)))  # broad brightness drift is lighting, not shape
        L = cv2.cvtColor(self.albedo, cv2.COLOR_BGR2GRAY).astype(np.float32)
        fine = cv2.GaussianBlur(L, (0, 0), 0.6) - cv2.GaussianBlur(L, (0, 0), 0.018 * self.ppm)
        self.detail = self.height + np.clip(fine, -40, 40) * float(raw.get("grain", 3e-5))
        # fields for geometry, padded by half a metre so the lower edge closes
        k = MAP / self.ppm
        small = cv2.resize(self.alpha, None, fx=k, fy=k, interpolation=cv2.INTER_AREA)
        self.pad = MAP // 2
        solid = cv2.copyMakeBorder((small > 0.5).astype(np.uint8), *[self.pad] * 4, cv2.BORDER_CONSTANT, value=0)
        d = cv2.distanceTransform(1 - solid, cv2.DIST_L2, 5) - cv2.distanceTransform(solid, cv2.DIST_L2, 5)
        self.d = cv2.GaussianBlur(d / MAP, (0, 0), 1.2)
        soft = cv2.GaussianBlur(self.d, (0, 0), 3)
        self.gu, self.gv = np.gradient(soft, axis=1) * MAP, -np.gradient(soft, axis=0) * MAP
        r = cv2.resize(cv2.GaussianBlur(self.height, (0, 0), 0.02 * self.ppm), small.shape[::-1], interpolation=cv2.INTER_AREA)
        self.r = cv2.copyMakeBorder(r, *[self.pad] * 4, cv2.BORDER_REPLICATE)

    def locate(self, P):
        q = P - self.chart["origin"]
        return q @ self.chart["u"], q @ self.chart["v"], q @ self.chart["n"]

    def normal(self, P):
        return self.chart["n"]

    def sample(self, field, u, v, outside):
        x, y = u * MAP + self.pad - 0.5, (self.chart["h"] - v) * MAP + self.pad - 0.5
        return ndimage.map_coordinates(field, [y, x], order=1, mode="constant", cval=outside)

    def sdf(self, P, relief=True):
        u, v, w = self.locate(P)
        d = self.sample(self.d, u, v, 0.6)
        r = self.sample(self.r, u, v, 0.0) if relief else 0.0
        return np.maximum(np.maximum(w - r, -(w + self.T) - 0.7 * r), d)


def field(slabs, lo, shape, voxel, relief):
    out = np.full(shape, 9.0, np.float32)
    y, z = np.meshgrid(lo[1] + np.arange(shape[1]) * voxel, lo[2] + np.arange(shape[2]) * voxel, indexing="ij")
    for i in range(shape[0]):  # one sheet at a time keeps memory flat
        P = np.stack([np.full_like(y, lo[0] + i * voxel), y, z], -1).reshape(-1, 3)
        for s in slabs:
            out[i] = np.minimum(out[i], s.sdf(P, relief).reshape(y.shape))
    return out


def largest(verts, faces, share=0.02):
    n = len(verts)
    graph = sparse.coo_matrix((np.ones(len(faces) * 2), (np.r_[faces[:, 0], faces[:, 1]], np.r_[faces[:, 1], faces[:, 2]])), (n, n))
    count, label = sparse.csgraph.connected_components(graph, directed=False)
    size = np.bincount(label[faces[:, 0]], minlength=count)
    faces = faces[(size >= share * size.max())[label[faces[:, 0]]]]
    used, inverse = np.unique(faces, return_inverse=True)
    return verts[used], inverse.reshape(-1, 3)


def pack(slabs, size, gutter=10):
    """Shelf-pack the used part of every sheet; returns placements and one common scale."""
    boxes = {}
    for s in slabs:
        ys, xs = np.nonzero(s.alpha > 0.3)
        boxes[s.name] = (max(0, xs.min() - 4), max(0, ys.min() - 4), min(s.alpha.shape[1], xs.max() + 5), min(s.alpha.shape[0], ys.max() + 5))
    best = None
    for order in itertools.permutations(slabs):
        for shelves in ([1] * len(order), [2] * (len(order) // 2) + [1] * (len(order) % 2), [len(order)], [3] * (len(order) // 3) + ([len(order) % 3] if len(order) % 3 else [])):
            at, y, width, place = 0, 0.0, 0.0, {}
            for k in shelves:
                x, tall = 0.0, 0.0
                for s in order[at:at + k]:
                    b = boxes[s.name]
                    w, h = (b[2] - b[0]) / s.ppm, (b[3] - b[1]) / s.ppm
                    place[s.name] = (x, y, w, h); x += w + 0.06; tall = max(tall, h)
                at += k; y += tall + 0.06; width = max(width, x)
            side = max(width, y)
            if best is None or side < best[0]:
                best = (side, place)
    ppm = (size - 2 * gutter) / best[0]
    return ppm, {n: (gutter + x * ppm, gutter + y * ppm, boxes[n]) for n, (x, y, _, _) in best[1].items()}


def bake(slabs, size):
    ppm, places = pack(slabs, size)
    sheet = {"BaseColor": np.zeros((size, size, 3), np.float32), "Normal": np.zeros((size, size, 3), np.float32), "Mask": np.zeros((size, size, 4), np.float32)}
    cover = np.zeros((size, size), np.uint8)
    for s in slabs:
        x, y, b = places[s.name]
        k = ppm / s.ppm
        M = np.float32([[1 / k, 0, b[0] - x / k], [0, 1 / k, b[1] - y / k]])
        pick = np.zeros((size, size), np.uint8)
        cv2.rectangle(pick, (int(x) - 6, int(y) - 6), (int(x + (b[2] - b[0]) * k) + 6, int(y + (b[3] - b[1]) * k) + 6), 1, -1)
        pre = (lambda a: cv2.GaussianBlur(a, (0, 0), 0.45 / k)) if k < 0.9 else (lambda a: a)
        warp = lambda a: cv2.warpAffine(pre(a.astype(np.float32)), M, (size, size), flags=cv2.INTER_LINEAR | cv2.WARP_INVERSE_MAP, borderMode=cv2.BORDER_REPLICATE)
        h = warp(s.detail)
        dx, dy = cv2.Sobel(h, cv2.CV_32F, 1, 0, scale=1 / 8) * ppm, -cv2.Sobel(h, cv2.CV_32F, 0, 1, scale=1 / 8) * ppm
        n = np.dstack([-dx, -dy, np.ones_like(dx)])
        n /= np.linalg.norm(n, axis=2, keepdims=True)
        cavity = sum(np.clip((cv2.GaussianBlur(h, (0, 0), r * ppm) - h) / (1.6 * r), 0, 1) for r in (0.02, 0.06)) / 2
        lum = cv2.cvtColor(warp(s.albedo) / 255, cv2.COLOR_BGR2GRAY)
        smooth = np.clip(0.16 + 0.10 * (lum - 0.35), 0.05, 0.3)
        m = pick > 0
        sheet["BaseColor"][m] = warp(s.albedo)[m]
        sheet["Normal"][m] = ((n[..., ::-1] * 0.5 + 0.5) * 255)[m]
        # URP MaskMap: R metallic, G occlusion, B detail mask, A smoothness (stored BGRA here)
        sheet["Mask"][m] = np.dstack([np.zeros_like(h), 255 * np.clip(1 - 1.2 * cavity, 0.35, 1), np.zeros_like(h), 255 * smooth])[m]
        cover[m] = 1
    out = {k: np.clip(v, 0, 255).astype(np.uint8) for k, v in sheet.items()}
    out["Normal"][cover == 0] = (255, 128, 128)
    out["BaseColor"][cover == 0] = np.median(out["BaseColor"][cover == 1][::997], 0)
    return ppm, places, out


def unwrap(slabs, verts, faces, normals, ppm, places, size):
    """Per-triangle slab choice, then chart coordinates. Reveals, sills and tops unfold the neighbouring face."""
    tri = verts[faces]
    centre = tri.mean(1)
    fn = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    fn /= np.linalg.norm(fn, axis=1, keepdims=True) + 1e-12
    facing = np.stack([np.abs(np.sum(fn * s.normal(centre), -1)) for s in slabs])
    cost = np.stack([np.abs(s.sdf(centre)) for s in slabs]) + 0.06 * (1 - facing)
    owner = cost.argmin(0)
    key = np.zeros((len(faces), 3), np.int64)
    uv, nrm = np.zeros((len(faces), 3, 2)), np.zeros((len(faces), 3, 3))
    for i, s in enumerate(slabs):
        mine = np.flatnonzero(owner == i)
        if not len(mine):
            continue
        u, v, w = s.locate(verts[faces[mine]].reshape(-1, 3))
        edge = np.repeat(facing[i, mine] < 0.55, 3)
        # front to back in one direction: decimated reveals only have vertices on their two rims
        depth = np.where(edge, np.clip(-w, 0, s.T), 0)
        gu, gv = s.sample(s.gu, u, v, 0), s.sample(s.gv, u, v, 0)
        length = np.hypot(gu, gv) + 1e-6
        best = np.zeros_like(depth)
        for f in (0.25, 0.5, 0.75, 1.0):  # go as deep as the masonry behind the edge allows
            ok = s.sample(s.d, u - gu / length * depth * f, v - gv / length * depth * f, 1) < -0.4 * depth * f
            best = np.where(ok & (best >= (f - 0.25) * depth - 1e-9), f * depth, best)
        u, v = u - gu / length * best, v - gv / length * best
        x, y, b = places[s.name]
        px = x + (u * s.ppm - b[0]) * ppm / s.ppm
        py = y + ((s.chart["h"] - v) * s.ppm - b[1]) * ppm / s.ppm
        uv[mine] = np.stack([px / size, 1 - py / size], -1).reshape(-1, 3, 2)
        flat_n = np.sign(np.sum(fn[mine] * s.normal(centre[mine]), -1))[:, None, None] * np.broadcast_to(s.normal(verts[faces[mine]].reshape(-1, 3)), (len(mine) * 3, 3)).reshape(-1, 3, 3)
        soft_n = normals[faces[mine]]
        out_of = np.sum(soft_n * np.abs(flat_n) * np.sign(flat_n), -1, keepdims=True) * flat_n
        e = edge.reshape(-1, 3)[..., None]
        nrm[mine] = np.where(e, soft_n - 0.7 * out_of, 0.85 * flat_n + 0.15 * soft_n)  # walls stay flat, corners stay corners
        key[mine] = (faces[mine] * len(slabs) + i) * 2 + (edge.reshape(-1, 3))
    _, first, index = np.unique(key.ravel(), return_index=True, return_inverse=True)
    flat = faces.ravel()[first]
    nrm = np.stack([np.bincount(index.ravel(), nrm[..., i].ravel(), len(first)) for i in range(3)], -1)
    nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-9
    return {"verts": verts[flat].astype(np.float32), "normals": nrm.astype(np.float32),
            "uv": uv.reshape(-1, 2)[first].astype(np.float32), "faces": index.reshape(-1, 3).astype(np.int32)}


def run(folder: Path, voxel: float, lods: list[int], size: int) -> dict:
    asset = Asset(folder)
    out = asset.dir / "model"
    out.mkdir(exist_ok=True)
    ident = asset.recipe.data["id"]
    pool = ThreadPoolExecutor(4)
    slabs = list(pool.map(lambda n: Slab(asset, n), asset.recipe.data["charts"]))
    corners = np.vstack([[s.chart["origin"] + a * s.chart["w"] * s.chart["u"] + b * s.chart["h"] * s.chart["v"] - c * s.T * s.chart["n"]
                          for a in (0, 1) for b in (0, 1) for c in (0, 1)] for s in slabs])
    lo, hi = corners.min(0) - 0.12, corners.max(0) + 0.12
    shape = tuple(int(v) for v in np.ceil((hi - lo) / voxel) + 1)
    solid, bare = pool.map(lambda relief: field(slabs, lo, shape, voxel, relief), (True, False))
    verts, faces, _, _ = marching_cubes(solid, 0.0, spacing=(voxel,) * 3)
    verts, faces = largest(verts, faces[:, ::-1])
    if np.einsum("ij,ij->i", np.cross(verts[faces[:, 0]], verts[faces[:, 1]]), verts[faces[:, 2]]).sum() < 0:
        faces = faces[:, ::-1]
    base = ndimage.gaussian_filter(bare, 0.8)
    grad = [g.astype(np.float32) for g in np.gradient(base)]
    ppm, places, sheets = bake(slabs, size)
    writes = [pool.submit(cv2.imwrite, str(out / f"{ident}_{name}.png"), image) for name, image in sheets.items()]
    pack_, report = {}, {"voxel": voxel, "grid": shape, "sourceTriangles": len(faces), "atlas": size, "atlasPxPerM": round(ppm, 1), "lods": []}
    v = f = None
    for level, target in enumerate(lods):
        v, f = verts, faces
        if len(faces) > target:
            v, f = fast_simplification.simplify(verts.astype(np.float32), faces.astype(np.int32), target_count=target, agg=5)
        n = np.stack([ndimage.map_coordinates(g, (v / voxel).T, order=1, mode="nearest") for g in grad], -1)
        n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-9
        mesh = unwrap(slabs, v + lo, f, n, ppm, places, size)
        pack_.update({f"{k}{level}": a for k, a in mesh.items()})
        report["lods"].append({"triangles": len(f), "vertices": len(mesh["verts"])})
    assert all(w.result() for w in writes)
    np.savez_compressed(out / f"{ident}.npz", levels=len(lods), **pack_)
    report["boundsM"] = [np.round(verts.min(0) + lo, 3).tolist(), np.round(verts.max(0) + lo, 3).tolist()]
    (out / "fuse.json").write_text(json.dumps(report, indent=1), "utf-8")
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--asset", type=Path, required=True)
    parser.add_argument("--voxel", type=float, default=0.035)
    parser.add_argument("--lods", default="40000,12000,3000")
    parser.add_argument("--atlas", type=int, default=4096)
    args = parser.parse_args()
    print(json.dumps(run(args.asset, args.voxel, [int(v) for v in args.lods.split(",")], args.atlas)))
