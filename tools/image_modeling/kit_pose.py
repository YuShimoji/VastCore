"""VIM-003 parts kit: solve the plate cameras for a building whose design dimensions are GIVEN, and say how far the pictures disagree with them.

    python kit_pose.py --asset <modern_hall> --spec kit_modern_hall.json --out <kit>

Evidence: block corners (hand-marked in the spec) and the four corners of every window, found as dark quads in the picture.
Fixed: everything the plate prompt states. Solved: one camera per plate, plus, in mode "layout", the numbers the prompt leaves open (spec "open");
mode "design" uses the rule chosen from that solve (spec "layout") and is the one the kit is built with.
Writes pose.json: cameras, layout, and per plate the pixel error of block corners and window corners, for the design size and for a fit
in which the size is free as well (what the pictures would like the building to be).
"""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np
from scipy.optimize import least_squares

from solve import look_at, project, rodrigues


def quads(img, hull):
    """Corners (tl, tr, br, bl) of the dark window openings inside the front-face polygon."""
    g = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
    face = np.zeros_like(g); cv2.fillPoly(face, [np.int32(hull)], 255)
    wall = np.median(g[face > 0])
    dark = ((g < wall * 0.76) & (face > 0)).astype(np.uint8) * 255
    dark = cv2.morphologyEx(dark, cv2.MORPH_CLOSE, np.ones((3, 3), np.uint8))
    cv2.drawContours(dark, cv2.findContours(dark, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)[0], -1, 255, -1)  # bright glass inside a dark frame
    dark = cv2.morphologyEx(dark, cv2.MORPH_OPEN, np.ones((7, 7), np.uint8))  # joints and tie holes go
    out = []
    for c in cv2.findContours(dark, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)[0]:
        if cv2.contourArea(c) < 200:
            continue
        h = cv2.convexHull(c); q = None
        for e in np.linspace(0.02, 0.12, 21):
            a = cv2.approxPolyDP(h, e * cv2.arcLength(h, True), True)
            if len(a) == 4:
                q = a[:, 0].astype(float); break
        if q is None or cv2.contourArea(c) < 0.85 * cv2.contourArea(np.float32(q)):
            continue
        # refine each side as a line through its contour points, then intersect
        p = c[:, 0].astype(float); lines = []
        for i in range(4):
            a, b = q[i], q[(i + 1) % 4]; d = (b - a) / np.linalg.norm(b - a); n = np.array([-d[1], d[0]]); s = (p - a) @ d; L = np.linalg.norm(b - a)
            m = (np.abs((p - a) @ n) < 3) & (s > 0.15 * L) & (s < 0.85 * L)
            if m.sum() < 4:
                break
            x, y, x0, y0 = cv2.fitLine(p[m].astype(np.float32), cv2.DIST_HUBER, 0, .01, .01).ravel(); mid = q.mean(0); nn = np.array([-y, x]); nn *= np.sign((np.array([x0, y0]) - mid) @ nn)
            lines.append(np.cross([x0 + nn[0] * .5, y0 + nn[1] * .5, 1], [x0 + nn[0] * .5 + x, y0 + nn[1] * .5 + y, 1]))
        if len(lines) < 4 or any(abs(np.cross(lines[i - 1], lines[i])[2]) < .05 for i in range(4)):
            continue
        r = [np.cross(lines[i - 1], lines[i]) for i in range(4)]; q = np.array([v[:2] / v[2] for v in r])
        o = q[np.argsort(q[:, 0])]; l, rr = o[:2], o[2:]; l = l[np.argsort(l[:, 1])]; rr = rr[np.argsort(rr[:, 1])]
        out.append(np.array([l[0], rr[0], rr[1], l[1]]))
    return out


def corners(v):
    W, D, H, S, Zc, xa = (v[k] for k in ("W", "D", "H", "S", "Zc", "xa"))
    return dict(o=(0, 0, 0), ot=(0, 0, H), e=(W, 0, 0), et=(W, 0, H), b=(0, D, 0), bt=(0, D, H), p_bl=(xa, 0, 0), p_br=(xa + S, 0, 0), p_tr=(xa + S, 0, Zc), p_tl=(xa, 0, Zc))


def window(v, i, j):
    x, z = v["x0"] + v["pitch"] * i, v[f"z{j}"]
    return [(x, 0, z + v["win"]), (x + v["win"], 0, z + v["win"]), (x + v["win"], 0, z), (x, 0, z)]


def main():
    p = argparse.ArgumentParser(); [p.add_argument(f"--{k}", type=Path, required=True) for k in ("asset", "spec", "out")]; a = p.parse_args()
    spec = json.loads(a.spec.read_text("utf-8")); design, open_, marks = spec["design"], spec["open"], spec["marks"]; a.out.mkdir(parents=True, exist_ok=True)
    seen, sizes, obs = {}, {}, {}
    for n, m in marks.items():
        img = cv2.imread(str(a.asset / "plates" / f"{n}.jpg")); sizes[n] = img.shape[1::-1]
        front = np.float32([m[k] for k in ("ot", "et", "e", "o")]); q = quads(img, front)
        h = cv2.getPerspectiveTransform(front, np.float32([[0, 1], [1, 1], [1, 0], [0, 0]]))
        obs[n] = {}
        for c in q:  # which bay and row: position in the rectified face
            u, w = cv2.perspectiveTransform(np.float32([[c.mean(0)]]), h)[0, 0]
            i = round((u * design["W"] - open_["x0"] - design["win"] / 2) / open_["pitch"]); j = int(w * design["H"] > (open_["z0"] + open_["z1"] + design["win"]) / 2)
            if 0 <= i < spec["bays"] and w * design["H"] > design["Zc"]:
                obs[n][(i, j)] = c
        for (i, j), c in obs[n].items():
            cv2.polylines(img, [np.int32(np.round(c * 8))], True, (0, 0, 255), 1, cv2.LINE_AA, 3)
        seen[n] = img; print(n, "windows found", len(obs[n]))
    result = {}
    for mode, free in (("design", []), ("layout", list(open_)), ("free", list(open_) + ["W", "D", "H", "Zc", "win"])):  # S stays fixed: it is the scale
        base = {**design, **(spec['layout'] if mode == 'design' else open_)}; names = list(marks)
        def unpack(x):
            return {**base, **dict(zip(free, x))}, {n: x[len(free) + 7 * k:][:7] for k, n in enumerate(names)}
        def errors(x):
            v, cam = unpack(x); C = corners(v)
            return {n: (project(cam[n], np.array([C[k] for k in marks[n]], float), sizes[n]) - np.array([marks[n][k] for k in marks[n]]),
                        project(cam[n], np.array([window(v, i, j) for i, j in obs[n]], float).reshape(-1, 3), sizes[n]) - np.array(list(obs[n].values())).reshape(-1, 2)) for n in names}
        def res(x):
            # block outline and window grid weigh the same, whatever their number of points
            return np.concatenate([np.r_[c.ravel() / len(c) ** .5, w.ravel() / max(len(w), 1) ** .5] for c, w in errors(x).values()])
        start = [base[k] for k in free]
        for n in names:
            s = spec["start"][n]; start = np.r_[start, look_at(s["eye"], s["target"], s["focal"])]
        r = least_squares(res, start, loss="soft_l1", f_scale=5, x_scale="jac", max_nfev=80); v, cam = unpack(r.x)
        rms = lambda e: round(float(np.sqrt((e ** 2).sum(1).mean())), 2)
        out = result[mode] = {"layout": {k: round(float(v[k]), 3) for k in v}, "plates": {}}
        for n, (c, w) in errors(r.x).items():
            R, t = rodrigues(cam[n][1:4]), cam[n][4:7]; eye = -R.T @ t; H = np.linalg.norm(w, axis=1)
            depth = (R @ np.array([v["W"] / 2, 0, v["H"] / 2]) + t)[2]
            out["plates"][n] = {"camera": {"R": R.tolist(), "t": t.tolist(), "eye": eye.tolist(), "focalPx": float(np.exp(cam[n][0])), "size": list(sizes[n])},
                                "blockRmsPx": rms(c), "block": {k: round(float(np.linalg.norm(q)), 1) for k, q in zip(marks[n], c)},
                                "windowRmsPx": rms(w), "windowMaxPx": round(float(H.max()), 1), "windowRmsM": round(rms(w) * depth / float(np.exp(cam[n][0])), 3), "windows": len(obs[n])}
        print(mode, out["layout"]); [print("  ", n, "focal", round(q["camera"]["focalPx"]), "eye", np.round(q["camera"]["eye"], 1), "block", q["blockRmsPx"], q["block"], "windows", q["windowRmsPx"], "max", q["windowMaxPx"], "=", q["windowRmsM"], "m") for n, q in out["plates"].items()]
        if mode == "design":
            for n, img in seen.items():
                for i, j in obs[n]:
                    cv2.polylines(img, [np.int32(np.round(project(cam[n], np.array(window(v, i, j), float), sizes[n]) * 8))], True, (255, 160, 0), 1, cv2.LINE_AA, 3)
                C = np.array([corners(v)[k] for k in marks[n]], float)
                for q in project(cam[n], C, sizes[n]):
                    cv2.drawMarker(img, tuple(int(k) for k in q), (255, 160, 0), cv2.MARKER_CROSS, 12, 1)
                cv2.imwrite(str(a.out / f"pose_{n}.jpg"), img)
    result["observedWindows"] = {n: {f"{i},{j}": np.round(c, 2).tolist() for (i, j), c in o.items()} for n, o in obs.items()}
    (a.out / "pose.json").write_text(json.dumps(result, indent=1), "utf-8")


if __name__ == "__main__":
    main()
