"""Read the body curves of build_monument.py off one picture: fit the outline of a loft to the outline in the picture.

blender -b --factory-startup --python-exit-code 1 -P scripts/blender/fit_monument.py -- PICTURE START.json OUT.json

The picture shows the whole object on plain grey, seen from about --pitch degrees above with a long lens. START.json is a
recipe with the height, the kind of section (roundness, lobes) and the twist. One view cannot tell depth from width, see
the back or measure grooves: "depth" keeps its ratio to "width", lobes and twist stay close to START, and the reported
IoU is the agreement of the outline only.
"""
import argparse
import json
import math
import os
import sys

import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_monument import Monument  # noqa: E402

KNOTS = np.array([0, .06, .15, .3, .45, .6, .72, .83, .92, .97, 1])
ROWS = 140


def outline(path):
    """Left and right edge per row. Lit stone is warmer than the background, shaded stone is dark but not blue; the shadow
    on the ground is blue."""
    img = bpy.data.images.load(os.path.abspath(path))
    img.colorspace_settings.is_data = True
    w, h = img.size
    a = np.array(img.pixels[:]).reshape(h, w, img.channels)[..., :3]
    back = np.median(np.concatenate((a[:, :w//40], a[:, -w//40:]), 1), 1)[:, None]
    hue = lambda c: (c[..., 0] + .02) / (c[..., 2] + .02)  # noqa: E731
    tone, dark = hue(a) / hue(back), a.mean(2) / back.mean(2)
    mask = ((tone > 1.07) & (dark < 1.02)) | ((tone > .95) & (dark < .86))
    k = max(3, w // 200)  # close pinholes, then drop specks: runs of k pixels
    box = lambda m, ax: np.apply_along_axis(np.convolve, ax, m.astype(float), np.ones(k) / k, "same")  # noqa: E731
    mask = box(box(mask, 0), 1) > .5
    ys = np.flatnonzero(mask.sum(1) > w * .012)
    rows = np.linspace(ys[0] + 1, ys[-1] - 1, ROWS).round().astype(int)
    lr = np.array([(np.flatnonzero(mask[y])[[0, -1]]) if mask[y].any() else (np.nan, np.nan) for y in rows], float)
    pad = np.pad(lr, ((4, 4), (0, 0)), mode="edge")  # a solid has no single-row notches
    lr = np.nanmedian(np.stack([pad[i:i + ROWS] for i in range(9)]), 0)
    return rows / h, lr / h, w / h


def main():
    p = argparse.ArgumentParser()
    for n in ("picture", "start", "out"):
        p.add_argument(n)
    p.add_argument("--pitch", type=float, default=35)
    a = p.parse_args(sys.argv[sys.argv.index("--") + 1:])
    rows, target, aspect = outline(a.picture)
    with open(a.start, encoding="utf-8") as f:
        r = json.load(f)
    b, H, n = r["body"], r["heightM"], len(KNOTS)
    ratio = b["depth"][0][1] / b["width"][0][1]
    u, t = np.arange(96) / 96, np.unique(np.r_[np.linspace(0, 1, 60), KNOTS])
    twist0 = np.asarray(b.get("twistDeg", [[0, 0], [1, 0]]), float)

    def recipe(q):
        w = np.exp(q[:n]) * H
        body = dict(b, width=np.c_[KNOTS, w].tolist(), depth=np.c_[KNOTS, w * ratio].tolist())
        body["spine"] = [[0, 0, 0], [.35, q[n] * H, 0], [.7, q[n+1] * H, 0], [1, q[n+2] * H, 0]]
        body["twistDeg"] = np.c_[twist0[:, 0], q[n+3] * 90 + twist0[:, 1] * q[n+4]].tolist()
        if "lobes" in b:
            body["lobes"] = dict(b["lobes"], depth=[[k, d * q[n+5]] for k, d in b["lobes"]["depth"]])
        return dict(r, sinkM=0, body=body, stamps=[])

    def edges(q):
        s, x0, y0 = np.exp(q[-3]) / H, q[-2], q[-1]
        cp, sp = math.cos(q[-4]), math.sin(q[-4])
        P = Monument(recipe(q), ".").body(u, t)
        X, Y = x0 + s * P[..., 0], y0 + s * (P[..., 2] * cp + P[..., 1] * sp)
        out = np.full((ROWS, len(u)), np.nan)
        for i in range(len(u)):
            k = np.argsort(Y[:, i])
            out[:, i] = np.interp(rows, Y[k, i], X[k, i], np.nan, np.nan)
        few = np.isnan(out).all(1)
        out[few] = x0
        return np.c_[np.nanmin(out, 1), np.nanmax(out, 1)]

    guess = np.interp(KNOTS, [k for k, _ in b["width"]], [v for _, v in b["width"]])
    size = rows[-1] - rows[0]
    q = np.r_[np.log(guess / H), 0, 0, 0, 0, 1, 1, math.radians(a.pitch), math.log(size * .9), np.nanmean(target), rows[0] + size * .12]
    q0, pull = q.copy(), np.r_[np.full(n, .02), .02, .02, .02, .03, .03, .03, 1, 0, 0, 0]
    pull[n+3:n+6] = .05, 2, 2  # an outline barely shows grooves and twist: keep the values given in START

    def residual(q):
        slope = np.diff(np.exp(q[:n])) / np.diff(KNOTS)
        bend = np.diff(slope)[:-2] * .06  # prefer even curves where the picture does not decide; the tip is free
        d = np.nan_to_num(edges(q) - target).ravel()
        d = np.sign(d) * np.sqrt(2 * .01 * (np.sqrt(.01**2 + d*d) - .01))  # wrong rows pull no harder than near ones
        return np.r_[d, (q - q0) * pull * .1, bend]

    e, lam = residual(q), 1e-3
    for _ in range(45):
        J = np.array([(residual(q + d) - e) / .004 for d in np.eye(len(q)) * .004]).T
        for _ in range(6):
            step = np.linalg.solve(J.T @ J + lam * np.diag(np.diag(J.T @ J) + 1e-9), -J.T @ e)
            new = residual(q + np.clip(step, -.3, .3))
            if new @ new < e @ e:
                gain = 1 - (new @ new) / (e @ e)
                q, e, lam = q + np.clip(step, -.3, .3), new, lam / 4
                break
            lam *= 5
        else:
            break
        if gain < 1e-4:
            break
    got = edges(q)
    both = np.clip(np.minimum(got[:, 1], target[:, 1]) - np.maximum(got[:, 0], target[:, 0]), 0, None).sum()
    iou = both / ((got[:, 1] - got[:, 0]).sum() + (target[:, 1] - target[:, 0]).sum() - both)
    done = dict(recipe(q), sinkM=r.get("sinkM", 0), stamps=r.get("stamps", []))
    done["fit"] = dict(picture=os.path.basename(a.picture), pitchDeg=round(math.degrees(q[-4]), 1), outlineIoU=round(float(iou), 4),
                       meanEdgeErrorM=round(float(np.nanmean(abs(got - target)) / np.exp(q[-3]) * H), 2),
                       metresPerPictureHeight=round(float(H / np.exp(q[-3])), 1))
    with open(a.out, "w", encoding="utf-8") as f:
        json.dump(json.loads(json.dumps(done), parse_float=lambda v: round(float(v), 4)), f, indent=1)
    print("FIT", r["id"], json.dumps(done["fit"]))


if __name__ == "__main__":
    main()
