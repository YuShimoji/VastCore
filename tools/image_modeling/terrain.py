"""Landform from plates: one vertical orthophoto + its elevation picture, checked and scaled by oblique plates.

The elevation picture only gives an order of heights. Its scale (metres) and curve (gamma) are solved together
with the oblique cameras by analysis-by-synthesis: drape the orthophoto, render it through the current camera,
measure how far the drawing has slid against the plate, move camera and heights until it stops sliding.
Elevation pictures exaggerate: rocks become spikes, a smooth rim becomes jagged. So the picture is split into the
broad landform and fine relief; the relief's strength and a smooth height correction are solved from the slides too.
Plates listed under "holdout" get a camera but never influence the heights; their residual is the test.

    python terrain.py --asset <dir> --stage solve     # solution.json, solution.jpg, surface/ground_master.png
    python surface.py --asset <dir> --stage tiles     # then --stage sheets: sharper ground albedo
    python terrain.py --asset <dir> --stage build     # model/<id>.npz + textures + height.r32

recipe.json: {"id", "terrain": {"ortho", "elevation", "baseShare", "baseMetres", "heightGuess", "plates": {name: {"azimuth", "marks"?}},
"holdout": [...]}, "surface": {...}}. Marks are [plate_x, plate_y, ortho_x, ortho_y], all 0..1. World: X east, Y north, Z up.
"""
from __future__ import annotations

import argparse
import json
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import cv2
import numpy as np
from scipy.ndimage import map_coordinates
from scipy.optimize import least_squares

from solve import look_at, project, rodrigues

GRID = 1024
BEND = 17  # knots across the orthophoto for the smooth height correction


class Terrain:
    def __init__(self, folder: Path):
        self.dir = Path(folder)
        self.recipe = json.loads((self.dir / "recipe.json").read_text("utf-8"))
        self.cfg = self.recipe["terrain"]
        self.F = self.cfg["baseMetres"] / self.cfg["baseShare"]  # metres across the orthophoto
        self.ortho = cv2.resize(cv2.imread(str(self.dir / "plates" / f"{self.cfg['ortho']}.jpg")), (GRID, GRID), interpolation=cv2.INTER_AREA)
        e = cv2.imread(str(self.dir / "plates" / f"{self.cfg['elevation']}.jpg"), 0).astype(np.float32)
        e = cv2.GaussianBlur(cv2.resize(e, (GRID, GRID), interpolation=cv2.INTER_CUBIC), (0, 0), 1.6)
        rim = np.r_[e[:40].ravel(), e[-40:].ravel(), e[:, :40].ravel(), e[:, -40:].ravel()]
        base, top = np.percentile(rim, 75), np.percentile(e, 99.95)
        self.e = np.clip((e - base) / (top - base), 0, 1.05)
        self.broad = cv2.GaussianBlur(self.e, (0, 0), 0.02 * GRID)
        self.relief, self.bend = 1.0, np.zeros((BEND, BEND), np.float32)
        self.plates = {n: cv2.imread(str(self.dir / "plates" / f"{n}.jpg")) for n in self.cfg["plates"]}
        x = ((np.arange(GRID) + 0.5) / GRID - 0.5) * self.F
        self.X, self.Y = np.meshgrid(x, -x)

    def heights(self, scale, gamma):
        fine = self.broad + self.relief * (self.e - self.broad)
        line = np.linspace(0, BEND - 1, GRID, dtype=np.float32)
        bend = cv2.remap(self.bend, *np.meshgrid(line, line), cv2.INTER_LINEAR)
        return scale * np.power(np.maximum(fine, 0), gamma) + bend

    def world(self, u, v, scale, gamma):
        """Orthophoto position (0..1, y down) -> world point."""
        z = cv2.remap(self.heights(scale, gamma).astype(np.float32), np.float32(u * GRID - 0.5)[:, None], np.float32(v * GRID - 0.5)[:, None], cv2.INTER_LINEAR)[:, 0]
        return np.c_[(u - 0.5) * self.F, (0.5 - v) * self.F, z]

    def drape(self, cam, size, scale, gamma, shrink):
        """Render by depth-sorted points. Returns picture and, per pixel, the orthophoto cell it shows (-1 none)."""
        W, H = size[0] // shrink, size[1] // shrink
        z = self.heights(scale, gamma)
        P = np.c_[self.X.ravel(), self.Y.ravel(), z.ravel()]
        R, t = rodrigues(cam[1:4]), cam[4:7]
        depth = P @ R[2] + t[2]
        uv = project(cam, P, size) / shrink
        ok = (depth > 1) & (uv[:, 0] >= 0) & (uv[:, 0] < W - 1) & (uv[:, 1] >= 0) & (uv[:, 1] < H - 1)
        order = np.flatnonzero(ok)[np.argsort(-depth[ok])]
        cell = np.full((H, W), -1, np.int64)
        for dx, dy in ((1, 1), (0, 1), (1, 0), (0, 0)):
            cell[(uv[order, 1]).astype(int) + dy, (uv[order, 0]).astype(int) + dx] = order
        image = np.where(cell[..., None] >= 0, self.ortho.reshape(-1, 3)[np.maximum(cell, 0)], 0).astype(np.uint8)
        return image, cell

    def matches(self, name, cam, scale, gamma, shrink, cell_px, reach, mirrored=False):
        """Slides between the drape and the plate, from broad colour patterns (scoria against grass, dark rock):
        the generator repaints fine texture in every plate, so fine texture proves nothing here."""
        plate = self.plates[name]
        size = plate.shape[1::-1]
        image, cell = self.drape(cam, size, scale, gamma, shrink)
        small = cv2.resize(plate[:, ::-1] if mirrored else plate, image.shape[1::-1], interpolation=cv2.INTER_AREA)
        seen = (cell >= 0).astype(np.float32)
        def band(a):
            a = cv2.cvtColor(a, cv2.COLOR_BGR2LAB).astype(np.float32) * seen[..., None]
            wide = cv2.GaussianBlur(a, (0, 0), cell_px * 0.6) / np.maximum(cv2.GaussianBlur(seen, (0, 0), cell_px * 0.6), 1e-3)[..., None]
            return (cv2.GaussianBlur(a, (0, 0), 1.5) - wide * seen[..., None]) * np.float32([0.7, 1.6, 1.6])
        a, b = band(image), band(small)
        H, W = seen.shape
        r, rows = cell_px // 2, []
        for y in range(r + reach, H - r - reach, r):
            for x in range(r + reach, W - r - reach, r):
                if cell[y, x] < 0 or seen[y - r:y + r, x - r:x + r].mean() < 0.95:
                    continue
                patch = a[y - r:y + r, x - r:x + r]
                if patch.std() < 5:
                    continue  # plain grass
                score = cv2.matchTemplate(b[y - r - reach:y + r + reach, x - r - reach:x + r + reach], patch, cv2.TM_CCOEFF_NORMED)
                _, best, _, (mx, my) = cv2.minMaxLoc(score)
                rows.append((x, y, mx - reach, my - reach, best))
        rows = np.array(rows).reshape(-1, 5)
        c = cell[rows[:, 1].astype(int), rows[:, 0].astype(int)]
        uv = np.c_[(c % GRID + 0.5) / GRID, (c // GRID + 0.5) / GRID]
        return uv, (rows[:, :2] + rows[:, 2:4]) * shrink, rows[:, 4]

    def slide(self, name, cam, scale, gamma, mirrored=False):
        """Final check: every textured patch, no selection. Reach is +-64 px, so chance alone gives about 50."""
        uv, px, ncc = self.matches(name, cam, scale, gamma, 4, 40, 16, mirrored)
        size = self.plates[name].shape[1::-1]
        d = np.hypot(*(px - project(cam, self.world(uv[:, 0], uv[:, 1], scale, gamma), size)).T)
        return {"patches": len(d), "medianPx": round(float(np.median(d)), 1), "p90Px": round(float(np.percentile(d, 90)), 1), "medianNcc": round(float(np.median(ncc)), 3)}

    @staticmethod
    def consensus(cam, X, px, size, limit):
        """Grass looks alike everywhere: keep the slides that one rigid camera explains."""
        f = np.exp(cam[0])
        K = np.array([[f, 0, size[0] / 2], [0, f, size[1] / 2], [0, 0, 1]])
        ok, r, t, inl = cv2.solvePnPRansac(X, px.astype(float), K, None, iterationsCount=600, reprojectionError=limit, flags=cv2.SOLVEPNP_AP3P)
        if not ok or inl is None or len(inl) < max(12, 0.25 * len(X)) or -(rodrigues(r).T @ t.ravel())[2] < 20:
            return cam, np.ones(len(X), bool)
        keep = np.zeros(len(X), bool); keep[inl[:, 0]] = True
        return np.r_[cam[0], r.ravel(), t.ravel()], keep

    def refine(self, cams, scale, gamma, names, links, free_heights=True):
        """links: name -> (ortho uv, plate px, sigma)."""
        x0 = np.r_[np.log(scale), np.log(gamma), *[cams[n] for n in names]]
        f0 = {n: np.log(0.972 * self.plates[n].shape[1]) for n in names}

        def fun(x):
            s, g = (np.exp(x[0]), np.exp(x[1])) if free_heights else (scale, gamma)
            out = [[(x[0] - np.log(self.cfg["heightGuess"])) / 0.5, x[1] / 0.4]]
            for i, n in enumerate(names):
                cam = x[2 + 7 * i: 9 + 7 * i]
                uv, px, sigma = links[n]
                out.append(((project(cam, self.world(uv[:, 0], uv[:, 1], s, g), self.plates[n].shape[1::-1]) - px) / sigma[:, None]).ravel())
                eye_z = -(rodrigues(cam[1:4]).T @ cam[4:7])[2]
                out.append([(cam[0] - f0[n]) / 0.08, (eye_z - 0.6 * self.F) / (0.15 * self.F)])  # a drone, never a view from below
            return np.concatenate(out)
        sol = least_squares(fun, x0, loss="soft_l1", x_scale="jac", max_nfev=60)
        x = sol.x
        if free_heights:
            scale, gamma = float(np.exp(x[0])), float(np.exp(x[1]))
        return {**cams, **{n: x[2 + 7 * i: 9 + 7 * i] for i, n in enumerate(names)}}, scale, gamma

    def fit_shape(self, cams, scale, gamma, names):
        """Cameras found: now let the plates correct the elevation picture. Two views at least, or height is a guess."""
        def agreement(relief):
            self.relief = relief
            with ThreadPoolExecutor(3) as pool:
                rows = list(pool.map(lambda n: self.matches(n, cams[n], scale, gamma, 4, 32, 6), names))
            return float(np.mean(np.concatenate([r[2] for r in rows])))
        tried = {r: round(agreement(r), 4) for r in (0.0, 0.2, 0.4, 0.6, 0.8, 1.0)}
        self.relief = max(tried, key=tried.get)
        knots = np.arange(BEND * BEND).reshape(BEND, BEND)
        pairs = np.vstack([np.c_[knots[:, 1:].ravel(), knots[:, :-1].ravel()], np.c_[knots[1:].ravel(), knots[:-1].ravel()]])
        for shrink, cell_px, reach in ((4, 48, 14), (4, 40, 12), (4, 32, 10), (2, 48, 14), (2, 40, 12)):
            data = []
            for n in names:
                uv, px, ncc = self.matches(n, cams[n], scale, gamma, shrink, cell_px, reach)
                ok = ncc > 0.6
                uv, px, ncc = uv[ok], px[ok], ncc[ok]
                q = np.clip(uv * (BEND - 1), 0, BEND - 1.001); i = q.astype(int); a = q - i
                W = np.zeros((len(uv), BEND * BEND)); r = np.arange(len(uv))
                for dx, dy in ((0, 0), (1, 0), (0, 1), (1, 1)):
                    W[r, (i[:, 1] + dy) * BEND + i[:, 0] + dx] += np.abs(1 - dx - a[:, 0]) * np.abs(1 - dy - a[:, 1])
                X = self.world(uv[:, 0], uv[:, 1], scale, gamma)
                X[:, 2] -= W @ self.bend.ravel()
                data.append((n, X, W, px, 2.0 * shrink / ncc))
            K, base = BEND * BEND, [cams[n].copy() for n in names]
            tight = np.array([0.02, 0.01, 0.01, 0.01, 2, 2, 2])
            def fun(x):
                out = [x[:K] / 5.0, (x[pairs[:, 0]] - x[pairs[:, 1]]) / 1.5]
                for k, (n, X, W, px, sigma) in enumerate(data):
                    cam = x[K + 7 * k: K + 7 * k + 7]
                    P = X.copy(); P[:, 2] += W @ x[:K]
                    out += [((project(cam, P, self.plates[n].shape[1::-1]) - px) / sigma[:, None]).ravel(), (cam - base[k]) / tight]
                return np.concatenate(out)
            x = least_squares(fun, np.r_[self.bend.ravel(), *base], loss="soft_l1", x_scale="jac", max_nfev=8).x
            self.bend = x[:K].reshape(BEND, BEND).astype(np.float32)
            cams = {**cams, **{n: x[K + 7 * k: K + 7 * k + 7] for k, n in enumerate(names)}}
        return cams, tried

    def orbit(self, cam, azimuth):
        """Same camera walked around the centre; azimuth is where it stands, degrees clockwise from north."""
        R = rodrigues(cam[1:4]); eye = -R.T @ cam[4:7]
        reach = np.hypot(eye[0], eye[1])
        a = np.radians(azimuth)
        return look_at([reach * np.sin(a), reach * np.cos(a), eye[2]], [0, 0, 8], np.exp(cam[0]))

    def solve(self):
        scale, gamma = self.cfg["heightGuess"], 1.0
        cams, links, report = {}, {}, {}
        first = next(n for n, p in self.cfg["plates"].items() if "marks" in p)
        hold = set(self.cfg.get("holdout", []))
        order = [first] + [n for n in self.plates if n != first and n not in hold] + sorted(hold)
        shaped = None
        for name in order:
            if name in hold and shaped is None:  # shape is finished before a hold-out plate is looked at
                views = [n for n in cams]
                before = {n: self.slide(n, cams[n], scale, gamma) for n in views}
                cams, tried = self.fit_shape(cams, scale, gamma, views) if len(views) > 1 else (cams, {})
                shaped = {"relief": self.relief, "agreementByRelief": tried, "bendM": [round(float(self.bend.min()), 2), round(float(self.bend.max()), 2)], "slideBefore": before}
            free, size = name not in hold, self.plates[name].shape[1::-1]
            marks = np.array(self.cfg["plates"][name].get("marks", []), float).reshape(-1, 4)
            if name == first:
                a = np.radians(self.cfg["plates"][name]["azimuth"])
                cams[name] = look_at([1.3 * self.F * np.sin(a), 1.3 * self.F * np.cos(a), 0.95 * self.F], [0, 0, 8], 0.972 * size[0])
            else:
                cams[name] = self.orbit(cams[first], self.cfg["plates"][name]["azimuth"])
            fixed = (marks[:, 2:], marks[:, :2] * size, np.full(len(marks), 8.0))
            if len(marks) >= 4:
                links[name] = fixed
                cams, scale, gamma = self.refine(cams, scale, gamma, [name], links, free_heights=False)
            for shrink, cell_px, reach in ((8, 40, 14), (8, 32, 12), (4, 48, 20), (4, 40, 16), (4, 40, 12), (2, 64, 20), (2, 56, 16)):
                uv, px, ncc = self.matches(name, cams[name], scale, gamma, shrink, cell_px, reach)
                strong = ncc > 0.5
                uv, px, ncc = uv[strong], px[strong], ncc[strong]
                if len(uv) < 12:
                    continue
                cams[name], keep = self.consensus(cams[name], self.world(uv[:, 0], uv[:, 1], scale, gamma), px, size, max(8.0, 4.0 * shrink))
                uv, px, ncc = uv[keep], px[keep], ncc[keep]
                if shrink < 8:
                    fixed = (fixed[0][:0], fixed[1][:0], fixed[2][:0])  # hand marks only start the search
                links[name] = (np.vstack([uv, fixed[0]]), np.vstack([px, fixed[1]]), np.r_[2.0 * shrink / ncc, fixed[2]])
                group = [n for n in cams if n not in hold and n in links] if free else [name]
                cams, scale, gamma = self.refine(cams, scale, gamma, group, links, free_heights=free)
            report[name] = {"holdout": not free, "supporting": int(keep.sum()), "candidates": len(keep)}
        for name in order:
            report[name].update(slide=self.slide(name, cams[name], scale, gamma), chance=self.slide(name, cams[name], scale, gamma, True))
        return cams, scale, gamma, report, shaped


def solve_stage(t: Terrain):
    cams, scale, gamma, report, shaped = t.solve()
    plates, tiles = {}, []
    for n, cam in cams.items():
        R = rodrigues(cam[1:4]); size = t.plates[n].shape[1::-1]
        plates[n] = {"focalPx": float(np.exp(cam[0])), "size": list(size), "R": R.tolist(), "t": cam[4:7].tolist(), "eye": np.round(-R.T @ cam[4:7], 2).tolist(), **report[n]}
        image, _ = t.drape(cam, size, scale, gamma, 1)
        tiles.append(np.vstack([t.plates[n], image]))
    solution = {"params": {"F": t.F, "scale": scale, "gamma": gamma}, "shape": {**(shaped or {}), "bend": np.round(t.bend, 3).tolist()}, "plates": plates}
    (t.dir / "solution.json").write_text(json.dumps(solution, indent=1), "utf-8")
    cv2.imwrite(str(t.dir / "solution.jpg"), np.hstack(tiles), [cv2.IMWRITE_JPEG_QUALITY, 88])
    # hand the ground over to surface.py as one chart facing up
    t.recipe.update(params={"F": {"value": t.F, "fixed": True}}, points={}, faces={},
                    charts={"ground": {"origin": ["-F/2", "-F/2", 0], "u": [1, 0, 0], "v": [0, 1, 0], "width": "F", "height": "F"}})
    (t.dir / "recipe.json").write_text(json.dumps(t.recipe, indent=1), "utf-8")
    (t.dir / "surface").mkdir(exist_ok=True)
    cv2.imwrite(str(t.dir / "surface" / "ground_master.png"), cv2.imread(str(t.dir / "plates" / f"{t.cfg['ortho']}.jpg")))
    print(json.dumps({"params": solution["params"], "shape": shaped, "plates": {n: {k: p[k] for k in ("eye", "holdout", "supporting", "candidates", "slide", "chance")} for n, p in plates.items()}}, indent=1))


def build_stage(t: Terrain, size=4096):
    import fast_simplification
    solution = json.loads((t.dir / "solution.json").read_text("utf-8"))
    p, shape = solution["params"], solution.get("shape") or {}
    t.relief = shape.get("relief", 1.0)
    t.bend = np.float32(shape.get("bend", t.bend))
    ident, out = t.recipe["id"], t.dir / "model"
    out.mkdir(exist_ok=True)
    z = t.heights(p["scale"], p["gamma"]).astype(np.float32)
    f = np.minimum(np.minimum(np.arange(GRID), np.arange(GRID)[::-1]) / (0.05 * GRID), 1)
    z *= np.minimum(f[None], f[:, None])  # the sheet meets flat ground at its border
    z.astype("<f4").tofile(out / "height.r32")
    sheet = t.dir / "surface" / "ground_albedo.png"
    albedo = cv2.resize(cv2.imread(str(sheet if sheet.exists() else t.dir / "surface" / "ground_master.png")), (size, size), interpolation=cv2.INTER_CUBIC)
    L = cv2.cvtColor(albedo, cv2.COLOR_BGR2GRAY).astype(np.float32)
    px = size / t.F
    grain = np.clip(cv2.GaussianBlur(L, (0, 0), 1) - cv2.GaussianBlur(L, (0, 0), 0.6 * px), -40, 40) * 0.004
    big = cv2.resize(z, (size, size), interpolation=cv2.INTER_CUBIC)
    h = grain + big - cv2.GaussianBlur(big, (0, 0), 0.9 * px)  # the mesh carries the landform, the map what is finer
    dx, dy = cv2.Sobel(h, cv2.CV_32F, 1, 0, scale=1 / 8) * px, -cv2.Sobel(h, cv2.CV_32F, 0, 1, scale=1 / 8) * px
    n = np.dstack([-dx, -dy, np.ones_like(dx)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    small = cv2.resize(z, (512, 512), interpolation=cv2.INTER_AREA)
    ao = sum(np.clip((cv2.GaussianBlur(small, (0, 0), r) - small) / (r * t.F / 512 * 0.8), 0, 1) for r in (4, 12, 30)) / 3
    ao = cv2.resize(ao, (size, size))
    cv2.imwrite(str(out / f"{ident}_BaseColor.png"), albedo)
    cv2.imwrite(str(out / f"{ident}_Normal.png"), np.clip((n[..., ::-1] * 0.5 + 0.5) * 255, 0, 255).astype(np.uint8))
    cv2.imwrite(str(out / f"{ident}_Mask.png"), np.dstack([np.zeros_like(L), 255 * np.clip(1 - ao, 0.3, 1), np.zeros_like(L), np.full_like(L, 26)]).astype(np.uint8))
    gy, gx = np.gradient(cv2.GaussianBlur(z, (0, 0), 1.5), t.F / GRID)
    pack, report = {}, {"heightM": round(float(z.max()), 2), "widthM": round(t.F, 1), "slopeP95Deg": round(float(np.degrees(np.arctan(np.percentile(np.hypot(gx, gy)[z > 1], 95)))), 1), "albedoPxPerM": round(px, 1), "lods": []}
    for level, (m, target) in enumerate(((513, 120000), (257, 24000), (129, 5000))):  # collapse stalls when asked for too much at once
        line = np.linspace(0, GRID - 1, m, dtype=np.float32)
        mx, my = np.meshgrid(line, line)
        soft = cv2.GaussianBlur(z, (0, 0), max(0.6, 0.4 * GRID / m))
        v = np.stack([(mx + 0.5) / GRID * t.F - t.F / 2, t.F / 2 - (my + 0.5) / GRID * t.F, cv2.remap(soft, mx, my, cv2.INTER_LINEAR)], -1).reshape(-1, 3)
        i = np.arange(m * m).reshape(m, m)
        a, b, c, d = i[:-1, :-1].ravel(), i[:-1, 1:].ravel(), i[1:, :-1].ravel(), i[1:, 1:].ravel()
        faces = np.vstack([np.c_[a, c, b], np.c_[b, c, d]])
        vv, ff = fast_simplification.simplify(v.astype(np.float32), faces.astype(np.int32), target_count=target, agg=4)
        q = np.c_[(vv[:, 0] / t.F + 0.5) * GRID - 0.5, (0.5 - vv[:, 1] / t.F) * GRID - 0.5].astype(np.float32)
        s = lambda g: map_coordinates(g, [q[:, 1], q[:, 0]], order=1, mode="nearest")
        nn = np.c_[-s(gx), s(gy), np.ones(len(vv))]; nn /= np.linalg.norm(nn, axis=1, keepdims=True)
        pack.update({f"verts{level}": vv.astype(np.float32), f"normals{level}": nn.astype(np.float32), f"faces{level}": ff.astype(np.int32),
                     f"uv{level}": np.c_[vv[:, 0] / t.F + 0.5, vv[:, 1] / t.F + 0.5].astype(np.float32)})
        report["lods"].append({"triangles": len(ff), "vertices": len(vv)})
    np.savez_compressed(out / f"{ident}.npz", levels=3, **pack)
    (out / "fuse.json").write_text(json.dumps(report, indent=1), "utf-8")
    print(json.dumps(report))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--asset", type=Path, required=True)
    parser.add_argument("--stage", choices=("solve", "build"), required=True)
    args = parser.parse_args()
    (solve_stage if args.stage == "solve" else build_stage)(Terrain(args.asset))
