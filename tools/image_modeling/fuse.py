"""Fuse solved walls, silhouettes and relief into one closed mesh with an atlas and LODs.

Every chart is a slab: a plane (or cylinder), a thickness, a silhouette and a relief picture. The solid is the
union of the slabs as one signed distance field, so crumbled tops, openings and wall junctions need no booleans.
Vertex normals come from the field without relief and the normal map carries all relief: every LOD shades alike.

    python fuse.py --asset <dir> [--voxel 0.035] [--lods 40000,12000,3000]

recipe.json "charts".<name>: "thickness"; optional "relief" (metres between joint and stone, default 0.032),
"sheetOf" (reuse another chart's picture), "reveal" ([u0, v0, u1, v1], a plain patch of the wall for deep openings).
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
from scipy.spatial import cKDTree
from skimage.measure import marching_cubes

from charts import Asset
from surface import fill_key

MAP = 100  # px per metre of the silhouette and relief fields used for geometry


class Slab:
    def __init__(self, asset: Asset, name: str):
        self.name, self.chart = name, asset.chart(name)
        sheet_name = self.sheet = self.chart["raw"].get("sheetOf", name)
        raw = self.chart["raw"]
        self.T = asset.value(raw["thickness"])
        sheet = cv2.imread(str(asset.dir / "surface" / f"{sheet_name}_albedo.png"), cv2.IMREAD_UNCHANGED)
        self.albedo, self.alpha = sheet[..., :3], sheet[..., 3].astype(np.float32) / 255
        self.ppm = sheet.shape[1] / self.chart["w"]
        gray = cv2.imread(str(asset.dir / "surface" / f"{sheet_name}_height.png"), 0)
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

        self.reveal = self._reveal(asset, raw["reveal"], raw) if "reveal" in raw else None

    def _reveal(self, asset, spec, raw, margin=4.0):
        """Deep reveals, soffits and tops: a plain patch of this wall, courses running into the depth,
        addressed by (depth, length along the outline). It repeats along the outline."""
        x0, y0, x1, y1 = (asset.value(e) for e in spec)
        k, h = self.ppm, self.chart["h"]
        rows, cols = slice(round((h - y1) * k), round((h - y0) * k)), slice(round(x0 * k), round(x1 * k))
        n, m = rows.stop - rows.start, round(margin * k)
        blend = round(0.5 * k)
        def tile(a):  # periodic in height: the last strip fades into what lies above the first
            a = a.astype(np.float32); body = a[rows, cols].copy()
            t = np.linspace(0, 1, blend, dtype=np.float32).reshape(-1, *[1] * (a.ndim - 1))
            body[-blend:] = body[-blend:] * (1 - t) + a[rows.start - blend:rows.start, cols] * t
            return np.pad(body, [(m, m)] + [(0, 0)] * (a.ndim - 1), mode="wrap")
        ring = []
        solid = (cv2.copyMakeBorder((self.alpha > 0.5).astype(np.uint8), 2, 2, 2, 2, cv2.BORDER_CONSTANT, value=0))
        for c in cv2.findContours(solid, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)[0]:
            if len(c) < 2 * k:
                continue
            c = ndimage.gaussian_filter1d(c[:, 0].astype(float) - 2, 0.12 * k, axis=0, mode="wrap")
            step = np.hypot(*(np.roll(c, -1, 0) - c).T) / k
            ring.append(np.c_[c[:, 0] / k, h - c[:, 1] / k, np.r_[0, np.cumsum(step)[:-1]], np.full(len(c), step.sum())])
        ring = np.vstack(ring)
        return {"albedo": tile(self.albedo), "detail": tile(self.detail), "length": n / k, "margin": margin, "width": x1 - x0,
                "tree": cKDTree(ring[:, :2]), "ring": ring}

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


def drop_folded(verts, faces):
    """Weld equal positions and drop triangles without area, plus pairs that lie back to back."""
    _, first, same = np.unique(np.round(verts, 5), axis=0, return_index=True, return_inverse=True)
    f = same.reshape(-1)[faces]
    f = f[(f[:, 0] != f[:, 1]) & (f[:, 1] != f[:, 2]) & (f[:, 0] != f[:, 2])]
    _, group, count = np.unique(np.sort(f, 1), axis=0, return_inverse=True, return_counts=True)
    return verts[first], f[count[group.reshape(-1)] == 1]


class Sheet:
    """What goes into the atlas: one picture, its relief, the part of it that is used."""
    def __init__(self, name, albedo, detail, ppm, box):
        self.name, self.albedo, self.detail, self.ppm, self.box = name, albedo, detail, ppm, box


def sheets_of(slabs):
    out = {}
    for s in slabs:
        if s.sheet not in out:
            ys, xs = np.nonzero(s.alpha > 0.3)
            H, W = s.alpha.shape
            out[s.sheet] = Sheet(s.sheet, s.albedo, s.detail, s.ppm, (max(0, xs.min() - 4), max(0, ys.min() - 4), min(W, xs.max() + 5), min(H, ys.max() + 5)))
        if s.reveal:
            r = s.reveal
            out[s.name + ":reveal"] = Sheet(s.name + ":reveal", r["albedo"], r["detail"], s.ppm, (0, 0, r["detail"].shape[1], r["detail"].shape[0]))
    return list(out.values())


def pack(sheets, size, gutter=10):
    """Shelf-pack every sheet; returns placements and one common scale."""
    best = None
    for order in itertools.permutations(sheets):
        for cuts in range(2 ** (len(order) - 1)):  # every way to break the row into shelves
            x = y = tall = width = 0.0
            place = {}
            for i, s in enumerate(order):
                w, h = (s.box[2] - s.box[0]) / s.ppm, (s.box[3] - s.box[1]) / s.ppm
                if i and cuts >> (i - 1) & 1:
                    y += tall + 0.06; x = tall = 0.0
                place[s.name] = (x, y); x += w + 0.06; tall = max(tall, h); width = max(width, x)
            side = max(width, y + tall)
            if best is None or side < best[0]:
                best = (side, place)
    ppm = (size - 2 * gutter) / best[0]
    boxes = {s.name: s.box for s in sheets}
    return ppm, {n: (gutter + x * ppm, gutter + y * ppm, boxes[n]) for n, (x, y) in best[1].items()}


def bake(slabs, size):
    sources = sheets_of(slabs)
    ppm, places = pack(sources, size)
    sheet = {"BaseColor": np.zeros((size, size, 3), np.float32), "Normal": np.zeros((size, size, 3), np.float32), "Mask": np.zeros((size, size, 4), np.float32)}
    cover = np.zeros((size, size), np.uint8)
    for s in sources:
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
        x, y, b = places[s.sheet]
        px = x + (u * s.ppm - b[0]) * ppm / s.ppm
        py = y + ((s.chart["h"] - v) * s.ppm - b[1]) * ppm / s.ppm
        turn = np.zeros(len(u), np.int64)
        if s.reveal:
            r, u0, v0 = s.reveal, *s.locate(verts[faces[mine]].reshape(-1, 3))[:2]
            hit = r["ring"][r["tree"].query(np.c_[u0, v0])[1]]
            along, loop = hit[:, 2].reshape(-1, 3), hit[:, 3].reshape(-1, 3)
            along += np.round((along[:, :1] - along) / loop) * loop  # a triangle never spans the seam of a closed outline
            tile = np.floor(along.mean(1) / r["length"])
            row = np.clip(along - tile[:, None] * r["length"] + r["margin"], 0, r["length"] + 2 * r["margin"]).ravel()
            x, y, _ = places[s.name + ":reveal"]
            deep = np.clip(-w, 0, s.T) * min(1.0, r["width"] / s.T)
            px, py = np.where(edge, x + deep * ppm, px), np.where(edge, y + (r["length"] + 2 * r["margin"] - row) * ppm, py)
            turn = np.where(edge, np.repeat(tile, 3) % 64, 0).astype(np.int64)
        uv[mine] = np.stack([px / size, 1 - py / size], -1).reshape(-1, 3, 2)
        flat_n = np.sign(np.sum(fn[mine] * s.normal(centre[mine]), -1))[:, None, None] * np.broadcast_to(s.normal(verts[faces[mine]].reshape(-1, 3)), (len(mine) * 3, 3)).reshape(-1, 3, 3)
        soft_n = normals[faces[mine]]
        out_of = np.sum(soft_n * np.abs(flat_n) * np.sign(flat_n), -1, keepdims=True) * flat_n
        e = edge.reshape(-1, 3)[..., None]
        nrm[mine] = np.where(e, soft_n - 0.7 * out_of, 0.85 * flat_n + 0.15 * soft_n)  # walls stay flat, corners stay corners
        key[mine] = ((faces[mine] * len(slabs) + i) * 2 + edge.reshape(-1, 3)) * 64 + turn.reshape(-1, 3)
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
    for level, target in enumerate(lods):
        for step in (1, 2, 3, 4):  # if edge collapse stalls on the rough skin, start again from a coarser field
            if step == 1:
                v, f = verts, faces
            else:
                v, f, _, _ = marching_cubes(ndimage.gaussian_filter(solid, step / 3)[::step, ::step, ::step], 0.0, spacing=(voxel * step,) * 3)
                v, f = largest(v, f[:, ::-1])
                f = f if np.einsum("ij,ij->i", np.cross(v[f[:, 0]], v[f[:, 1]]), v[f[:, 2]]).sum() > 0 else f[:, ::-1]
            if len(f) > target:
                for goal in (target, round(1.2 * target)):  # collapse leaves folded slivers; they count but show nothing
                    kept = drop_folded(*fast_simplification.simplify(v.astype(np.float32), f.astype(np.int32), target_count=goal, agg=6))
                    if len(kept[1]) > 0.95 * target:
                        break
                v, f = kept
            if len(f) < 1.15 * target:
                break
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
