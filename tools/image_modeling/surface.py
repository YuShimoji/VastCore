"""Wall surfaces: solved plates -> clean orthographic masters -> high-resolution albedo + silhouette.

For every chart of the recipe
 1. guide   the best plate is resampled onto the chart (metric, distorted where it was oblique),
 2. master  the generator restores it: sharp masonry, everything else flat green,
 3. height  the master is translated into a relief picture,
 4. tiles   overlapping crops of the master are redrawn at higher resolution,
 5. sheet   tiles are measured against the master, pulled back where they slid, and merged.
Each redraw is only accepted with its measured slide; the geometry never comes from the redraw's look.

    python surface.py --asset <dir> [--stage masters|tiles|sheets] [--charts a,b]

recipe.json "surface": {"subject": "...", "material": "...", "ppm": 260, "tile": [4.4, 2.9]}
Output: surface/<chart>_albedo.png (alpha = silhouette), surface/surface.json (measurements).
"""
from __future__ import annotations

import argparse
import json
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import cv2
import numpy as np
from scipy.interpolate import RBFInterpolator
from scipy.ndimage import median_filter

from charts import Asset, align, registration
from plates import ASPECTS, generate_many

GREEN = (0, 255, 0)
MASTER = (
    "Restore this rectified photograph of {subject} into a clean, sharp, orthographic elevation photograph. "
    "Keep the picture framing, and keep every stone, joint, lintel, opening and stain at exactly the same pixel position, size and colour as in the input. "
    "Replace everything that is not the front face of {subject} with one flat uniform pure green (#00FF00): the sky, the grass and ground, other parts behind or beside it, "
    "and the whole inside of every opening (the side faces of door and window jambs are not part of the front face: cover them with green too; flat green cut-outs with crisp edges). "
    "Continue the masonry straight down to the bottom edge of the picture where grass hid it. Even flat lighting, no shadows, no text."
)
TILE = (
    "A high-resolution, tripod-shot close-up photograph of {subject}, taken square-on. Use the input picture as the exact layout: every stone, joint, crack and stain stays at exactly "
    "the same pixel position, outline, size and colour; do not add, remove, merge or move stones, do not zoom, do not change the framing. "
    "The input is soft; resolve it into what a real camera would record: {material}. Natural photographic softness and low contrast, no sharpening halos, no dark outlines, "
    "no scaly or cellular pattern. Flat green (#00FF00) areas stay flat green with the same outline. Even overcast light, no cast shadows, no text."
)
HEIGHT = (
    "Convert this orthographic photograph of {subject} into its displacement map (height map) for 3D rendering: a pure grayscale image with exactly the same framing, "
    "every stone, brick and joint at exactly the same pixel position and outline. White = surface standing proud, mid grey = average wall plane, dark = recessed joints and gaps. "
    "Brightness encodes only geometric height, never the colour, stain, lichen or shading of the photograph. Each stone has its own overall height, rounded edges and gently uneven face. "
    "Flat green areas become pure black. Smooth 3D-scan quality, no text."
)


def ratio(name: str) -> float:
    a, b = name.split(":")
    return int(a) / int(b)


def nearest_aspect(w: float, h: float) -> str:
    return min(ASPECTS, key=lambda a: abs(np.log(ratio(a) / (w / h))))


def green_mask(image: np.ndarray) -> np.ndarray:
    """1 where the picture shows the object, 0 on the green key (soft edge)."""
    f = image.astype(np.float32)
    key = f[..., 1] - np.maximum(f[..., 0], f[..., 2])
    return np.clip((110 - key) / 60, 0, 1)


def fill_key(image: np.ndarray, mask: np.ndarray, rim: int = 5) -> np.ndarray:
    """Replace keyed pixels, and a rim whose colour the key has tinted, by the nearest clean object colour."""
    solid = cv2.erode((mask > 0.98).astype(np.uint8), np.ones((rim, rim), np.uint8))
    if solid.min() == 1 or solid.max() == 0:
        return image
    _, label = cv2.distanceTransformWithLabels(1 - solid, cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
    index = np.zeros(label.max() + 1, np.int64)
    flat = np.flatnonzero(solid)
    index[label.ravel()[flat]] = flat
    return image.reshape(-1, 3)[index[label.ravel()]].reshape(image.shape)


class Surface:
    def __init__(self, folder: Path):
        self.asset = Asset(folder)
        self.cfg = self.asset.recipe.data["surface"]
        self.dir = self.asset.dir / "surface"
        self.dir.mkdir(exist_ok=True)
        self.charts = [n for n, c in self.asset.recipe.data["charts"].items() if not c.get("sheetOf")]

    def subject(self, name):
        return self.asset.recipe.data["charts"][name].get("subject", self.cfg["subject"])

    # --- 1-3: masters, heights ---------------------------------------------------------------------------
    def guide(self, name: str) -> dict:
        chart = self.asset.chart(name)
        plate = chart["raw"].get("plate") or self.asset.rank(chart)[0][0]
        aspect = nearest_aspect(chart["w"], chart["h"])
        r, ppm = ratio(aspect), 1200 / max(chart["w"], chart["h"])
        image, density = self.asset.rectify(chart, plate, ppm)
        H, W = image.shape[:2]
        TW, TH = max(W, round(H * r)), max(H, round(W / r))
        x, y = (TW - W) // 2, TH - H
        padded = cv2.copyMakeBorder(image, y, 0, x, TW - W - x, cv2.BORDER_CONSTANT, value=GREEN)
        cv2.imwrite(str(self.dir / f"{name}_guide.png"), padded)
        return {"plate": plate, "aspect": aspect, "ppm": ppm, "x": x, "y": y, "size": [W, H], "frame": [TW, TH],
                "plateDensityPxPerM": round(float(np.median(density[density > 0])), 1)}

    def masters(self, names, parallel=4) -> dict:
        info = {n: self.guide(n) for n in names}
        takes = lambda n: self.asset.recipe.data["charts"][n].get("takes", 1)
        jobs = [dict(name=f"{n}_master{'_' + str(k) if k else ''}", refs=[self.dir / f"{n}_guide.png"], aspect=info[n]["aspect"],
                     prompt=MASTER.format(subject=self.subject(n)) + (f" (take {k + 1})" if k else "")) for n in names for k in range(takes(n))]
        generate_many(self.dir, jobs, parallel)
        for n in names:
            g = info[n]
            guide = cv2.imread(str(self.dir / f"{n}_guide.png"))
            shots = [cv2.imread(str(self.dir / f"{n}_master{'_' + str(k) if k else ''}.jpg")) for k in range(takes(n))]
            solid = [float(green_mask(a).mean()) for a in shots]  # leftovers (jambs, farther walls) only ever add masonry
            raw, g["take"], g["solidShare"] = shots[int(np.argmin(solid))], int(np.argmin(solid)), [round(v, 4) for v in solid]
            g["masterPxPerM"] = round(raw.shape[1] / g["frame"][0] * g["ppm"], 1)
            master = cv2.resize(raw, tuple(g["frame"]), interpolation=cv2.INTER_CUBIC)
            r = registration(guide, master)
            g["masterVsPlate"] = {k: v for k, v in r.items() if k != "rows"}
            x, y, (W, H) = g["x"], g["y"], g["size"]
            master, g["squared"] = self.square(n, master[y:y + H, x:x + W], g["ppm"])
            cv2.imwrite(str(self.dir / f"{n}_master.png"), master)
        return info

    def square(self, name, image, ppm):
        """Remove the keystone left by one plate's own perspective: the two corner lines go back to their solved
        positions, row by row. Then keep only the wall itself and carry the masonry down below ground."""
        chart, raw = self.asset.chart(name), self.asset.recipe.data["charts"][name]
        H, W = image.shape[:2]
        note = {}
        if "edges" in raw:
            want = [self.asset.value(e) * ppm for e in raw["edges"]]
            z0, z1 = (self.asset.value(e) for e in raw["edgeRange"])
            solid = green_mask(image) > 0.5
            rows = np.arange(max(0, round((chart["h"] - z1) * ppm)), min(H, round((chart["h"] - z0) * ppm)))
            rows = rows[solid[rows].any(1)]
            first, last = solid[rows].argmax(1), W - 1 - solid[rows][:, ::-1].argmax(1)
            lines = []
            for k, (x, target) in enumerate(((first, want[0]), (last, want[1]))):
                if np.median(x) < 3 or np.median(x) > W - 4:  # the wall ran out of the picture: nothing to square
                    lines.append(np.full(H, target)); continue
                keep = np.ones(len(x), bool)
                for _ in range(4):
                    a, b = np.polyfit(rows[keep], x[keep], 1)
                    e = np.abs(a * rows + b - x)
                    keep = e < max(3, 2 * np.median(e))
                lines.append(a * np.arange(H) + b)
                note["left" if k == 0 else "right"] = {"offsetM": round(float(np.median(lines[-1][rows] - target) / ppm), 3), "leanM": round(float((lines[-1][rows[0]] - lines[-1][rows[-1]]) / ppm), 3)}
            gx, gy = np.meshgrid(np.arange(W, dtype=np.float32), np.arange(H, dtype=np.float32))
            l, r = (np.float32(v)[:, None] for v in lines)
            image = cv2.remap(image, l + (gx - want[0]) * (r - l) / (want[1] - want[0]), gy, cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE)
            pad = 0.03 * ppm
            image[:, : max(0, round(want[0] - pad))] = GREEN
            image[:, round(want[1] + pad):] = GREEN
        face = self.asset.recipe.faces().get(raw.get("face", name))
        if face:  # the solved outline decides; the redraw only adds the crumble along it
            to_px = lambda ring: np.array([[(self.asset.points[n] - chart["origin"]) @ chart["u"] * ppm,
                                            (chart["h"] - (self.asset.points[n] - chart["origin"]) @ chart["v"]) * ppm] for n in ring])
            outline = to_px(face["points"])
            low = outline[:, 1].max()
            image, note["openings"] = self.snap(image, outline, [to_px(r) for r in face.get("holes", [])], low, ppm, raw.get("snapLimit", 0.4))
            keep = np.zeros((H, W), np.uint8)
            cv2.fillPoly(keep, [np.int32(outline.round())], 1)
            m = 2 * round(raw.get("crumble", 0.12) * ppm) + 1
            keep = cv2.dilate(keep, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (m, m)))
            keep[int(low) - 2:] = keep[int(low) - 3]
            image[keep == 0] = GREEN
            inner = np.zeros((H, W), np.uint8)  # a hole the model does not know is a hollow the redraw took for an opening
            cv2.fillPoly(inner, [np.int32(outline.round())], 1)
            for ring in face.get("holes", []):
                cv2.fillPoly(inner, [np.int32(to_px(ring).round())], 0)
            inner = cv2.erode(inner, np.ones((m, m), np.uint8), borderValue=0)
            count, label, stats, _ = cv2.connectedComponentsWithStats((green_mask(image) < 0.9).astype(np.uint8))
            stray = [i for i in range(1, count) if (inner[label == i].mean() > 0.95 and stats[i, 4] < 1.0 * ppm ** 2)]
            if stray:
                spot = cv2.dilate(np.isin(label, stray).astype(np.uint8), np.ones((7, 7), np.uint8))
                image = cv2.inpaint(image, spot, 5, cv2.INPAINT_TELEA)
                note["filledHollows"] = len(stray)
        solid = green_mask(image) > 0.5
        ground = round((chart["h"] - self.asset.value(raw.get("groundRow", "0.6"))) * ppm)  # a row safely inside the wall
        broken = [y for y in range(ground, H) if (solid[y] & solid[ground]).sum() < 0.9 * solid[ground].sum()]
        if broken:  # masonry stops above the chart's lower edge: mirror it down so the wall can sit in uneven ground
            y0 = broken[0] - max(2, round(0.012 * H))  # above the ragged foot
            for y in range(y0, H):
                image[y] = image[max(0, 2 * y0 - y - 1)]
            note["mirroredBelowRow"] = int(y0)
        return image, note

    @staticmethod
    def snap(image, outline, holes, low, ppm, limit=0.4):
        """Pull drawn openings onto their solved rectangles with one smooth warp; the wall outline stays put."""
        H, W = image.shape[:2]
        solid = green_mask(image) > 0.5
        ring = np.vstack([np.linspace(a, b, max(2, int(np.hypot(*(b - a)) / (0.6 * ppm))), endpoint=False) for a, b in zip(outline, np.roll(outline, -1, 0))])
        ring = ring[ring[:, 1] < low - 0.1 * ppm]  # the lower edge is open ground: nothing to hold there but the corners
        ring = np.vstack([ring, [[outline[:, 0].min(), H], [outline[:, 0].max(), H]]])
        source, target, notes = [ring], [ring], []
        count, label = cv2.connectedComponents((~solid).astype(np.uint8))
        for hole in holes:
            x0, y0, x1, y1 = *hole.min(0), *hole.max(0)
            open_below = y1 > low - 0.12 * ppm
            inside = label[int(y0):int(min(y1, H)), int(x0):int(x1)]
            ids = np.bincount(inside[inside > 0], minlength=count)
            if ids.max() < 0.3 * inside.size:
                notes.append({"missing": True}); continue
            blob = label == ids.argmax()
            blob[:, :max(0, int(x0 - limit * ppm))] = blob[:, int(x1 + limit * ppm):] = False
            blob[:max(0, int(y0 - limit * ppm))] = blob[int(min(H, y1 + limit * ppm)):] = False
            if len(hole) != 4:  # arches: look for the drawn edge along the outline's own normals
                s_, t_ = Surface._ring_edges(blob, hole, H, open_below, limit * ppm)
                source.append(s_); target.append(t_)
                notes.append({"movedM": round(float(np.median(np.hypot(*(s_ - t_).T))) / ppm, 3), "p90M": round(float(np.percentile(np.hypot(*(s_ - t_).T), 90)) / ppm, 3)})
                continue
            rows = np.arange(int(y0 + 0.2 * (y1 - y0)), int(y0 + 0.8 * (y1 - y0)))
            cols = np.arange(int(x0 + 0.3 * (x1 - x0)), int(x0 + 0.7 * (x1 - x0)))
            r, c = blob[rows], blob[:, cols]
            if not r.any(1).all() or not c.any(0).all():
                notes.append({"missing": True}); continue
            fx0, fx1 = np.median(r.argmax(1)), np.median(W - r[:, ::-1].argmax(1))
            fy0 = np.median(c.argmax(0))
            y1 = H if open_below else y1
            fy1 = H if open_below else np.median(H - c[::-1].argmax(0))
            t = np.linspace(0, 1, 5)
            box = lambda a, b, u, v: np.vstack([np.c_[a + (u - a) * t, np.full(5, b)], np.c_[a + (u - a) * t, np.full(5, v)], np.c_[np.full(5, a), b + (v - b) * t], np.c_[np.full(5, u), b + (v - b) * t]])
            source.append(box(fx0, fy0, fx1, fy1)); target.append(box(x0, y0, x1, y1))
            notes.append({"movedM": [round(float(v / ppm), 3) for v in (x0 - fx0, x1 - fx1, fy0 - y0, 0 if open_below else fy1 - y1)]})
        if len(source) == 1:
            return image, notes
        s, t = np.vstack(source), np.vstack(target)
        _, first = np.unique(t.round(1), axis=0, return_index=True)
        warp = RBFInterpolator(t[first] / ppm, (s - t)[first], kernel="linear", smoothing=0.002)
        gx, gy = np.meshgrid(np.arange(0, W + 8, 8.0), np.arange(0, H + 8, 8.0))
        field = warp(np.c_[gx.ravel(), gy.ravel()] / ppm).reshape(*gx.shape, 2).astype(np.float32)
        M = np.float32([[8, 0, 0], [0, 8, 0]])
        fx, fy = (cv2.warpAffine(field[..., i], M, (W, H), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE) for i in (0, 1))
        mx, my = np.meshgrid(np.arange(W, dtype=np.float32), np.arange(H, dtype=np.float32))
        return cv2.remap(image, mx + fx, my + fy, cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE), notes

    @staticmethod
    def _ring_edges(blob, hole, H, open_below, reach):
        ring = hole.copy()
        if open_below:
            ring[:2, 1] = H  # feet of an opening that stands on the ground
        points, normals = [], []
        for a, b in list(zip(ring, np.roll(ring, -1, 0)))[1:]:  # the foot line itself is not an edge
            n = max(1, int(np.hypot(*(b - a)) / 8))
            q = a + (b - a) * ((np.arange(n) + 0.5) / n)[:, None]
            d = (b - a) / (np.hypot(*(b - a)) + 1e-9)
            points.append(q); normals.append(np.repeat([[-d[1], d[0]]], n, 0))
        points, normals = np.vstack(points), np.vstack(normals)
        centre = np.array([hole[:, 0].mean(), hole[:, 1].mean()])
        normals *= np.sign(np.sum((points - centre) * normals, 1))[:, None]
        steps = np.arange(-reach, reach + 1)
        xy = points[:, None] + normals[:, None] * steps[None, :, None]
        ix, iy = np.clip(xy[..., 0].round().astype(int), 0, blob.shape[1] - 1), np.clip(xy[..., 1].round().astype(int), 0, blob.shape[0] - 1)
        hit = blob[iy, ix]
        shift = np.array([steps[np.flatnonzero(h)[-1]] if h.any() else np.nan for h in hit], float)
        keep = ~np.isnan(shift)
        shift[~keep] = np.interp(np.flatnonzero(~keep), np.flatnonzero(keep), shift[keep])
        shift = median_filter(shift, 9, mode="nearest")
        return points + normals * shift[:, None], points

    def heights(self, names, parallel=4):
        """Relief: the generator translates the master into a height picture (stone by stone, stains ignored)."""
        for n in names:  # the squared master in a padded frame of a supported aspect
            m = cv2.imread(str(self.dir / f"{n}_master.png"))
            H, W = m.shape[:2]
            r = ratio(nearest_aspect(W, H))
            m = cv2.copyMakeBorder(m, max(H, round(W / r)) - H, 0, 0, max(W, round(H * r)) - W, cv2.BORDER_CONSTANT, value=GREEN)
            cv2.imwrite(str(self.dir / f"{n}_height_in.png"), m)
        generate_many(self.dir, [dict(name=f"{n}_height", refs=[self.dir / f"{n}_height_in.png"], prompt=HEIGHT.format(subject=self.subject(n)),
                                      aspect=nearest_aspect(*cv2.imread(str(self.dir / f"{n}_height_in.png")).shape[1::-1])) for n in names], parallel)
        out = {}
        for n in names:
            frame, m = cv2.imread(str(self.dir / f"{n}_height_in.png")), cv2.imread(str(self.dir / f"{n}_master.png"))
            h = cv2.cvtColor(cv2.resize(cv2.imread(str(self.dir / f"{n}_height.jpg")), frame.shape[1::-1], interpolation=cv2.INTER_CUBIC), cv2.COLOR_BGR2GRAY)
            edges = lambda a: cv2.cvtColor(np.uint8(np.clip(cv2.morphologyEx(a, cv2.MORPH_GRADIENT, np.ones((3, 3), np.uint8)) * 2.0, 0, 255)), cv2.COLOR_GRAY2BGR)
            r = registration(edges(cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)), edges(h), min_ncc=0.2)  # compare outlines, not brightness
            H, W = m.shape[:2]
            cv2.imwrite(str(self.dir / f"{n}_height.png"), h[-H:, :W])
            out[n] = {k: v for k, v in r.items() if k != "rows"}
        return out

    # --- 4: tiles --------------------------------------------------------------------------------
    def layout(self, name: str) -> list[dict]:
        chart, (tw, th) = self.asset.chart(name), self.cfg["tile"]
        nx, ny = (max(1, int(np.ceil((s - t) / (t * 0.86) - 1e-6)) + 1) for s, t in ((chart["w"], tw), (chart["h"], th)))
        xs = np.linspace(0, max(0, chart["w"] - tw), nx) if chart["w"] > tw else [(chart["w"] - tw) / 2]
        ys = np.linspace(0, max(0, chart["h"] - th), ny) if chart["h"] > th else [(chart["h"] - th) / 2]
        return [{"name": f"{name}_t{j}{i}", "x": float(x), "y": float(y)} for j, y in enumerate(ys) for i, x in enumerate(xs)]

    def tiles(self, names, parallel=5):
        tw, th = self.cfg["tile"]
        aspect, jobs = nearest_aspect(tw, th), []
        W, H = 1248, round(1248 / ratio(aspect))
        for n in names:
            master = cv2.imread(str(self.dir / f"{n}_master.png"))
            ppm = master.shape[1] / self.asset.chart(n)["w"]
            for t in self.layout(n):
                M = np.float32([[ppm * tw / W, 0, t["x"] * ppm], [0, ppm * tw / W, t["y"] * ppm]])
                crop = cv2.warpAffine(master, M, (W, H), flags=cv2.INTER_CUBIC | cv2.WARP_INVERSE_MAP, borderMode=cv2.BORDER_CONSTANT, borderValue=GREEN)
                if green_mask(crop).mean() < 0.06:
                    continue
                # the generator draws compression noise as if it were crystals, so take the noise out first
                calm = cv2.bilateralFilter(cv2.resize(crop, None, fx=0.3, fy=0.3, interpolation=cv2.INTER_AREA), 5, 18, 3)
                crop = cv2.resize(calm, (W, H), interpolation=cv2.INTER_CUBIC)
                f = self.dir / f"{t['name']}_in.png"
                cv2.imwrite(str(f), crop)
                jobs.append(dict(name=t["name"], refs=[f], aspect=aspect, prompt=TILE.format(subject=self.subject(n), material=self.cfg["material"])))
        return generate_many(self.dir, jobs, parallel)


def build_sheet(folder: str, name: str) -> tuple[str, dict]:
    """5: merge the tiles of one chart. Runs in its own process."""
    s = Surface(Path(folder))
    chart, ppm, (tw, th) = s.asset.chart(name), s.cfg["ppm"], s.cfg["tile"]
    master = cv2.imread(str(s.dir / f"{name}_master.png"))
    W, H = round(chart["w"] * ppm), round(chart["h"] * ppm)
    base = cv2.resize(master, (W, H), interpolation=cv2.INTER_CUBIC)
    mask = cv2.GaussianBlur(green_mask(base), (0, 0), ppm * 0.006)
    colour = fill_key(base, mask, 2 * round(0.03 * ppm) + 5).astype(np.float32)
    total, weight, report = np.zeros((H, W, 3), np.float32), np.zeros((H, W), np.float32), {}
    TW, TH = round(tw * ppm), round(th * ppm)
    bx = np.minimum(np.arange(TW), np.arange(TW)[::-1]) / (0.13 * TW)
    by = np.minimum(np.arange(TH), np.arange(TH)[::-1]) / (0.13 * TH)
    feather = np.clip(np.minimum(bx[None], by[:, None]), 0.001, 1).astype(np.float32)
    for t in s.layout(name):
        f = s.dir / f"{t['name']}.jpg"
        if not f.exists():
            continue
        image = cv2.resize(cv2.imread(str(f)), (TW, TH), interpolation=cv2.INTER_AREA)
        fixed = cv2.resize(cv2.imread(str(s.dir / f"{t['name']}_in.png")), (TW, TH), interpolation=cv2.INTER_AREA)
        before = registration(fixed, image)
        image = align(fixed, image, before)
        after = registration(fixed, image)
        report[t["name"]] = {"before": {k: v for k, v in before.items() if k != "rows"}, "after": {k: v for k, v in after.items() if k != "rows"}}
        if (after["medianNcc"] or 0) < 0.45 or after["matchedRatio"] < 0.4:
            report[t["name"]]["rejected"] = True  # the redraw invented another wall; the master stays
            continue
        image = fill_key(image, green_mask(image), 13).astype(np.float32)
        x, y = round(t["x"] * ppm), round(t["y"] * ppm)
        x0, y0, x1, y1 = max(0, x), max(0, y), min(W, x + TW), min(H, y + TH)
        part, w = image[y0 - y:y1 - y, x0 - x:x1 - x], feather[y0 - y:y1 - y, x0 - x:x1 - x]
        low = lambda a: cv2.GaussianBlur(a, (0, 0), ppm * 0.12)
        part = part - low(part) + low(colour[y0:y1, x0:x1])  # broad colour comes from one master, detail from the tile
        w = w ** 3  # narrow cross-fade: two redraws are never averaged over a wide band
        total[y0:y1, x0:x1] += part * w[..., None]
        weight[y0:y1, x0:x1] += w
    sheet = np.where(weight[..., None] > 1e-6, total / np.maximum(weight, 1e-6)[..., None], colour)
    out = np.dstack([np.clip(sheet, 0, 255), mask * 255]).astype(np.uint8)
    cv2.imwrite(str(s.dir / f"{name}_albedo.png"), out)
    return name, {"pxPerM": ppm, "size": [W, H], "tiles": report}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--asset", type=Path, required=True)
    parser.add_argument("--stage", choices=("masters", "heights", "tiles", "sheets"))
    parser.add_argument("--charts")
    args = parser.parse_args()
    surface = Surface(args.asset)
    names = args.charts.split(",") if args.charts else surface.charts
    ledger = surface.dir / "surface.json"
    book = json.loads(ledger.read_text("utf-8")) if ledger.exists() else {}
    if args.stage in (None, "masters"):
        for n, info in surface.masters(names).items():
            book.setdefault(n, {})["master"] = info
            print(n, json.dumps(info))
    if args.stage in (None, "heights"):
        for n, info in surface.heights(names).items():
            book.setdefault(n, {})["height"] = info
            print(n, json.dumps(info))
    if args.stage in (None, "tiles"):
        surface.tiles(names)
    if args.stage in (None, "sheets"):
        with ProcessPoolExecutor(4) as pool:
            for n, info in pool.map(build_sheet, [str(args.asset)] * len(names), names):
                book.setdefault(n, {})["sheet"] = info
                for k, v in info["tiles"].items():
                    print(k, "REJECTED" if v.get("rejected") else "ok", v["before"]["medianShiftPx"], "->", v["after"]["medianShiftPx"], "ncc", v["after"]["medianNcc"], "matched", v["after"]["matchedRatio"])
    ledger.write_text(json.dumps(book, ensure_ascii=False, indent=1), "utf-8")
