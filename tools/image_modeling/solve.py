"""Joint solve of block dimensions and cameras from generated plates (after Debevec's Facade, 1996).

Unknowns are few: the recipe's named dimensions plus one pinhole camera per plate. Evidence is
 - landmarks: named model points marked on one plate (landmarks.py or by hand), and
 - plane transfers: feature matches that must agree through a wall plane of the model.
A plate that contradicts the block model shows up as residual instead of bending the shape.

    python solve.py --asset <dir>        # reads recipe.json, landmarks.json, plates/ ; writes solution.json

World: metres, Z up. recipe.json "points" and "faces" are expressions over "params". A hole is a ring of point names or
{"at": ["{s}", 0, "{z}"], "arch": {"left", "right", "foot", "spring", "crown"}}.
"""
from __future__ import annotations

import argparse
import itertools
import json
import time
from pathlib import Path

import cv2
import numpy as np
from scipy.optimize import least_squares


class Recipe:
    def __init__(self, data: dict):
        self.data = data
        for name, face in data.get("faces", {}).items():  # arches are written as five numbers, not as points
            for i, hole in enumerate(face.get("holes", [])):
                if isinstance(hole, dict):
                    ring = []
                    for k, (s, z) in enumerate(self._arch(**hole["arch"])):
                        key = f"{name}_h{i}_{k}"
                        data["points"][key] = [axis.format(s=s, z=z) for axis in map(str, hole["at"])]
                        ring.append(key)
                    face["holes"][i] = ring
        self.names = [k for k, v in data["params"].items() if not v.get("fixed")]
        self.init = np.array([data["params"][k]["value"] for k in self.names], float)
        self.fixed = {k: v["value"] for k, v in data["params"].items() if v.get("fixed")}
        self._code = {k: compile("(" + ",".join(map(str, v)) + ",)", k, "eval") for k, v in data["points"].items()}

    @staticmethod
    def _arch(left, right, foot, spring, crown, steps=16):
        """(horizontal, height) expressions around an arched opening, anticlockwise from the left foot."""
        out = [(f"({left})", f"({foot})"), (f"({right})", f"({foot})")]
        for k in range(steps + 1):
            a = np.pi * k / steps
            out.append((f"((({left})+({right}))/2+(({right})-({left}))/2*{np.cos(a):.6f})", f"(({spring})+(({crown})-({spring}))*{np.sin(a):.6f})"))
        return out

    def env(self, x) -> dict:
        return {**self.fixed, **dict(zip(self.names, x))}

    def points(self, x) -> dict[str, np.ndarray]:
        env = self.env(x)
        return {k: np.array(eval(c, {"__builtins__": {}}, env), float) for k, c in self._code.items()}

    def faces(self) -> dict:
        return self.data["faces"]


def rodrigues(r):
    return cv2.Rodrigues(np.asarray(r, float).reshape(3, 1))[0]


def project(cam, X, size):
    f, R, t = np.exp(cam[0]), rodrigues(cam[1:4]), cam[4:7]
    Y = X @ R.T + t
    z = np.where(Y[:, 2] > 1e-3, Y[:, 2], 1e-3)
    return np.c_[f * Y[:, 0] / z + size[0] / 2, f * Y[:, 1] / z + size[1] / 2]


def to_plane(cam, uv, origin, normal, size):
    """Intersect pixel rays with a world plane."""
    f, R, t = np.exp(cam[0]), rodrigues(cam[1:4]), cam[4:7]
    d = np.c_[(uv - np.array(size) / 2) / f, np.ones(len(uv))] @ R
    c = -R.T @ t
    denom = d @ normal
    denom = np.where(np.abs(denom) < 1e-9, 1e-9, denom)
    return c + d * (((origin - c) @ normal) / denom)[:, None]


def plane(face, pts):
    a, b, c = (pts[n] for n in face["points"][:3])
    n = np.cross(b - a, c - a)
    return a, n / np.linalg.norm(n)


def look_at(eye, target, f):
    z = np.subtract(target, eye).astype(float); z /= np.linalg.norm(z)
    x = np.cross(z, [0, 0, 1.0]); x /= np.linalg.norm(x)
    R = np.stack([x, np.cross(z, x), z])
    return np.r_[np.log(f), cv2.Rodrigues(R)[0].ravel(), -R @ np.asarray(eye, float)]


def inside(face, pts, cam, uv, size):
    poly = project(cam, np.array([pts[n] for n in face["points"]]), size).astype(np.float32)
    return np.array([cv2.pointPolygonTest(poly, (float(u), float(v)), False) >= 0 for u, v in uv], bool)


class Solver:
    def __init__(self, folder: Path):
        self.dir = Path(folder)
        self.recipe = Recipe(json.loads((self.dir / "recipe.json").read_text("utf-8")))
        self.marks = json.loads((self.dir / "landmarks.json").read_text("utf-8"))
        self.plates = {}
        for name in self.recipe.data["plates"]:
            image = cv2.imread(str(self.dir / "plates" / f"{name}.jpg"))
            self.plates[name] = {"image": image, "size": image.shape[1::-1]}
        self.seeds = self.recipe.data["startCameras"]  # one landmarked plate per side of the object
        self.links = []

    def _sift(self):
        sift = cv2.SIFT_create(4000, contrastThreshold=0.015)
        for p in self.plates.values():
            k, d = sift.detectAndCompute(cv2.cvtColor(p["image"], cv2.COLOR_BGR2GRAY), None)
            p["kp"], p["des"] = np.float64([q.pt for q in k]), d

    def _match(self, a, b, ratio=0.85):
        m = cv2.BFMatcher().knnMatch(self.plates[a]["des"], self.plates[b]["des"], k=2)
        good = [x for x, y in m if x.distance < ratio * y.distance]
        best = {}
        for g in good:  # one-to-one
            if g.trainIdx not in best or g.distance < best[g.trainIdx].distance:
                best[g.trainIdx] = g
        g = list(best.values())
        return self.plates[a]["kp"][[x.queryIdx for x in g]], self.plates[b]["kp"][[x.trainIdx for x in g]]

    # --- residuals -------------------------------------------------------------------------------
    def _landmark_res(self, dims, cams):
        pts, out, tags = self.recipe.points(dims), [], []
        for plate, marks in self.marks.items():
            if plate not in cams:
                continue
            names = [n for n in marks if n in pts]
            uv = project(cams[plate], np.array([pts[n] for n in names]), self.plates[plate]["size"])
            for n, q in zip(names, uv):
                m = marks[n]
                out.append((q - m[:2]) / (m[2] if len(m) > 2 else 3.0))
                tags.append((plate, n, float(np.hypot(*(q - m[:2])))))
        return np.array(out).ravel(), tags

    def _transfer(self, link, pts, cams):
        a, b, face, ua, ub = link
        o, n = plane(self.recipe.faces()[face], pts)
        return project(cams[b], to_plane(cams[a], ua, o, n, self.plates[a]["size"]), self.plates[b]["size"]) - ub

    def _unpack(self, x, order):
        nd = len(self.recipe.names)
        return x[:nd], {n: x[nd + 7 * i: nd + 7 * i + 7] for i, n in enumerate(order)}

    def _fit(self, dims, cams, transfer_sigma=1.0, nfev=25):
        order, nd = list(cams), len(dims)
        x0 = np.r_[dims, *[cams[n] for n in order]]
        col = {n: nd + 7 * i for i, n in enumerate(order)}
        f0 = np.log(np.median([np.exp(c[0]) for c in cams.values()]))
        lens = self.recipe.data.get("lensFocal")  # focal length / image width, e.g. 35/36 for a 35 mm lens
        links = [l for l in self.links if l[0] in cams and l[1] in cams]
        weight = 1 / (1.5 * transfer_sigma)
        prior_w = 1 / (0.6 * np.abs(self.recipe.init) + 0.3)  # weak prior, metres

        def fun(x):
            d, c = self._unpack(x, order)
            pts = self.recipe.points(d)
            res = [self._landmark_res(d, c)[0]] + [self._transfer(l, pts, c).ravel() * weight for l in links]
            res += [(d - self.recipe.init) * prior_w, np.array([(v[0] - f0) / 0.05 for v in c.values()])]
            if lens:  # the lens named in the plate prompts, as a weak prior
                res.append(np.array([(v[0] - np.log(lens * self.plates[n]["size"][0])) / 0.05 for n, v in c.items()]))
            return np.concatenate(res)

        def jac(x, h=1e-6):
            """Finite differences by block: a camera moves only its own rows, a dimension only its walls."""
            d, c = self._unpack(x, order)
            pts = self.recipe.points(d)
            shifted = []
            for i in range(nd):
                e = d.copy(); e[i] += h
                shifted.append((e, self.recipe.points(e)))
            rows = []
            base = self._landmark_res(d, c)[0]
            J = np.zeros((len(base), len(x)))
            for i, (e, _) in enumerate(shifted):
                J[:, i] = (self._landmark_res(e, c)[0] - base) / h
            for n in order:
                if n in self.marks:
                    for k in range(7):
                        q = dict(c); q[n] = c[n].copy(); q[n][k] += h
                        J[:, col[n] + k] = (self._landmark_res(d, q)[0] - base) / h
            rows.append(J)
            for l in links:
                base = self._transfer(l, pts, c).ravel()
                J = np.zeros((len(base), len(x)))
                ref = np.r_[plane(self.recipe.faces()[l[2]], pts)]
                for i, (_, p) in enumerate(shifted):
                    if np.abs(np.r_[plane(self.recipe.faces()[l[2]], p)] - ref).max() > 1e-10:
                        J[:, i] = (self._transfer(l, p, c).ravel() - base) / h
                for n in l[:2]:
                    for k in range(7):
                        q = dict(c); q[n] = c[n].copy(); q[n][k] += h
                        J[:, col[n] + k] = (self._transfer(l, pts, q).ravel() - base) / h
                rows.append(J * weight)
            J = np.zeros((nd, len(x))); J[:, :nd] = np.diag(prior_w); rows.append(J)
            for s in (0.05, 0.05) if lens else (0.05,):
                J = np.zeros((len(order), len(x)))
                for i, n in enumerate(order):
                    J[i, col[n]] = 1 / s
                rows.append(J)
            return np.vstack(rows)

        sol = least_squares(fun, x0, jac=jac, loss="soft_l1", x_scale="jac", max_nfev=nfev, ftol=1e-5, xtol=1e-6)
        d, c = self._unpack(sol.x, order)
        cov = np.linalg.pinv(sol.jac.T @ sol.jac)
        return d, c, np.sqrt(np.diag(cov))[: len(d)]

    # --- pipeline --------------------------------------------------------------------------------
    def run(self) -> dict:
        t0 = time.perf_counter()
        self._sift()
        dims = self.recipe.init.copy()
        cams = {}
        for name, seed in self.seeds.items():
            focal = seed.get("focal", self.recipe.data.get("lensFocal", 1.0)) * self.plates[name]["size"][0]
            cam = look_at(seed["eye"], seed["target"], focal)
            if cams:  # later sides start from the dimensions already found
                cam = self._pose_from_marks(name, dims, focal, cam)
            cams[name] = cam
            dims, cams, _ = self._fit(dims, cams)
        for name in [n for n in self.plates if n not in cams]:
            cam = self._resect(name, dims, cams)
            if cam is None:
                print(f"{name}: no pose (plate rejected)")
                continue
            cams[name] = cam
        print(f"poses {time.perf_counter() - t0:.1f} s", flush=True)
        for limit in (25, 10, 5, 4):
            self._link(dims, cams, limit)
            dims, cams, std = self._fit(dims, cams)
            print(f"links<{limit}px {sum(len(l[3]) for l in self.links)} pts, {time.perf_counter() - t0:.1f} s", flush=True)
        kept = self.links
        self._link(dims, cams, 25)  # looser set, only to report how each plate behaves on each wall
        self._wide, self.links = self.links, kept
        return self._report(dims, cams, std)

    def _pose_from_marks(self, name, dims, focal, guess):
        pts, marks = self.recipe.points(dims), self.marks[name]
        X = np.array([pts[n] for n in marks]); U = np.array([m[:2] for m in marks.values()], float)
        w, h = self.plates[name]["size"]
        K = np.array([[focal, 0, w / 2], [0, focal, h / 2], [0, 0, 1]])
        ok, r, t = cv2.solvePnP(X, U, K, None, guess[1:4].copy().reshape(3, 1), guess[4:7].copy().reshape(3, 1), True, cv2.SOLVEPNP_ITERATIVE)
        return np.r_[np.log(focal), r.ravel(), t.ravel()] if ok else guess

    def _resect(self, name, dims, cams):
        """Pose from matches to already solved plates, lifted to 3D through the wall planes."""
        pts, X, U, found = self.recipe.points(dims), [], [], {}
        for other, cam in cams.items():
            ua, ub = self._match(other, name)
            for face in self.recipe.data["solveFaces"]:
                f = self.recipe.faces()[face]
                o, n = plane(f, pts)
                c = -rodrigues(cam[1:4]).T @ cam[4:7]
                if (c - o) @ n <= 0:
                    continue
                keep = inside(f, pts, cam, ua, self.plates[other]["size"])
                found.setdefault(face, []).append((to_plane(cam, ua[keep], o, n, self.plates[other]["size"]), ub[keep]))
        for face, parts in found.items():  # one wall is one homography: drop what does not follow it before asking for a pose
            x, u = np.vstack([q[0] for q in parts]), np.vstack([q[1] for q in parts])
            if len(x) < 12:
                continue
            o, n = plane(self.recipe.faces()[face], pts)
            s = np.cross([0, 0, 1.0], n) if abs(n[2]) < 0.9 else np.array([1.0, 0, 0])
            flat = np.c_[(x - o) @ s, (x - o) @ np.cross(n, s)]
            H, good = cv2.findHomography(flat, u, cv2.USAC_MAGSAC, 8.0, maxIters=20000)
            if H is not None and good.sum() >= 12:
                X.append(x[good.ravel() > 0]); U.append(u[good.ravel() > 0])
        if not X:
            return None
        X, U, best = np.vstack(X), np.vstack(U), None
        w, h = self.plates[name]["size"]
        for f in np.exp(np.linspace(np.log(0.7 * w), np.log(1.3 * w), 5)):
            K = np.array([[f, 0, w / 2], [0, f, h / 2], [0, 0, 1]])
            ok, r, t, inl = cv2.solvePnPRansac(X, U, K, None, iterationsCount=1000, reprojectionError=12, flags=cv2.SOLVEPNP_AP3P)
            if not ok or inl is None or len(inl) < 12:
                continue
            r, t = cv2.solvePnPRefineLM(X[inl[:, 0]], U[inl[:, 0]], K, None, r, t)
            cam = np.r_[np.log(f), r.ravel(), t.ravel()]
            score = (np.hypot(*(project(cam, X, (w, h)) - U).T) < 12).sum()  # after refinement: a flipped plane pose falls apart here
            if best is None or score > best[0]:
                best = (score, cam)
        return best[1] if best and best[0] >= 12 else None

    def _link(self, dims, cams, limit):
        pts, self.links = self.recipe.points(dims), []
        for a, b in itertools.combinations(cams, 2):
            if (a, b) not in getattr(self, "_cache", {}):
                self._cache = {**getattr(self, "_cache", {}), (a, b): self._match(a, b)}
            ua, ub = self._cache[a, b]
            for face in self.recipe.data["solveFaces"]:
                f = self.recipe.faces()[face]
                o, n = plane(f, pts)
                if any((-rodrigues(c[1:4]).T @ c[4:7] - o) @ n <= 0 for c in (cams[a], cams[b])):
                    continue
                keep = inside(f, pts, cams[a], ua, self.plates[a]["size"]) & inside(f, pts, cams[b], ub, self.plates[b]["size"])
                if keep.sum() < 4:
                    continue
                link = (a, b, face, ua[keep], ub[keep])
                good = np.hypot(*self._transfer(link, pts, cams).T) < limit
                if good.sum() > 60:  # a wall seen by two plates is one homography: 60 spread points say it all
                    pick = np.flatnonzero(good)
                    good[:] = False
                    good[pick[np.linspace(0, len(pick) - 1, 60).astype(int)]] = True
                if good.sum() >= 4:
                    self.links.append((a, b, face, ua[keep][good], ub[keep][good]))

    def _report(self, dims, cams, std) -> dict:
        pts = self.recipe.points(dims)
        _, tags = self._landmark_res(dims, cams)
        plates = {}
        for name, cam in cams.items():
            R = rodrigues(cam[1:4])
            err = [np.hypot(*self._transfer(l, pts, cams).T) for l in self.links if name in l[:2]]
            err = np.concatenate(err) if err else np.array([])
            faces = {}
            for face in self.recipe.data["solveFaces"]:
                e = [np.hypot(*self._transfer(l, pts, cams).T) for l in self._wide if name in l[:2] and l[2] == face]
                if e and sum(map(len, e)) >= 10:
                    e = np.concatenate(e)
                    faces[face] = {"matches": len(e), "within4px": round(float((e < 4).mean()), 3), "medianPx": round(float(np.median(e)), 2)}
            plates[name] = {
                "focalPx": round(float(np.exp(cam[0])), 2), "size": list(self.plates[name]["size"]),
                "R": R.tolist(), "t": cam[4:7].tolist(), "eye": np.round(-R.T @ cam[4:7], 3).tolist(),
                "transfers": int(len(err)), "transferMedianPx": round(float(np.median(err)), 2) if len(err) else None, "faces": faces,
            }
        return {
            "params": {**self.recipe.fixed, **{n: round(float(v), 4) for n, v in zip(self.recipe.names, dims)}},
            "paramStd": {n: round(float(s), 4) for n, s in zip(self.recipe.names, std)},
            "plates": plates, "rejected": [n for n in self.plates if n not in cams],
            "landmarkPx": {f"{p}:{n}": round(e, 1) for p, n, e in tags},
            "landmarkRmsPx": round(float(np.sqrt(np.mean([e * e for *_, e in tags]))), 2),
        }

    def overlay(self, solution: dict, out: Path):
        x = np.array([solution["params"][n] for n in self.recipe.names])
        pts, tiles = self.recipe.points(x), []
        for name, p in solution["plates"].items():
            image = self.plates[name]["image"].copy()
            cam = np.r_[np.log(p["focalPx"]), cv2.Rodrigues(np.array(p["R"]))[0].ravel(), p["t"]]
            for k, face in enumerate(self.recipe.faces().values()):
                for ring in [face["points"], *face.get("holes", [])]:
                    uv = project(cam, np.array([pts[n] for n in ring]), p["size"])
                    cv2.polylines(image, [np.int32(uv * 8)], True, [(0, 0, 255), (0, 200, 0), (255, 60, 0), (0, 200, 255)][k % 4], 2, cv2.LINE_AA, 3)
            cv2.putText(image, name, (12, 34), 0, 1, (0, 0, 255), 2)
            tiles.append(image)
        while len(tiles) % 3:
            tiles.append(np.zeros_like(tiles[0]))
        cv2.imwrite(str(out), np.vstack([np.hstack(tiles[i:i + 3]) for i in range(0, len(tiles), 3)]), [cv2.IMWRITE_JPEG_QUALITY, 88])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--asset", type=Path, required=True)
    args = parser.parse_args()
    solver = Solver(args.asset)
    result = solver.run()
    (args.asset / "solution.json").write_text(json.dumps(result, ensure_ascii=False, indent=1), "utf-8")
    solver.overlay(result, args.asset / "solution.jpg")
    print(json.dumps({k: v for k, v in result.items() if k != "plates"}, ensure_ascii=False, indent=1))
    for n, p in result["plates"].items():
        print(n, "f", p["focalPx"], "eye", p["eye"], "transfers", p["transfers"], "median", p["transferMedianPx"], json.dumps(p["faces"]))
