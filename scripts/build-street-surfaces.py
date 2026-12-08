"""Build the stage 9 street surfaces (P1): the street prop atlas and the street wear decals.

    python scripts/build-street-surfaces.py --repo . --work D:/AI-Runs/VastCore/stage9-street-props-p1p2/surfaces [--only atlas|decals]

Everything is procedural (numpy periodic noise, Pillow for text), no photo input; license "project".

Atlas (Assets/Art/Textures/STR/street_props_atlas/, 2048 x 2048, 512 px/m, Color / NormalGL / Roughness /
AmbientOcclusion / Metallic): horizontal trim strips that repeat along U (4 m per 0..1 U), so a prop maps U along
its length and keeps V inside one strip. Strips top to bottom (image rows -> UV V):

    paint_rustbrown  rows    0- 256  V 0.875-1.000  0.50 m  powder-coated steel, rust-brown (Goulburn lamp poles)
    paint_green      rows  256- 512  V 0.750-0.875  0.50 m  powder-coated steel, council green (bins, bench frames)
    galvanized       rows  512- 768  V 0.625-0.750  0.50 m  hot-dip galvanized steel with spangle and white rust
    timber_pole      rows  768-1280  V 0.375-0.625  1.00 m  weathered treated timber pole, grain along U, checks
    concrete         rows 1280-1536  V 0.250-0.375  0.50 m  precast concrete with exposed aggregate and pores
    hdpe             rows 1536-1664  V 0.1875-0.250 0.25 m  moulded HDPE (wheelie bins), stipple and scuffs
    rubber           rows 1664-1792  V 0.125-0.1875 0.25 m  recycled rubber (wheel stops, tyres)
    rust             rows 1792-2048  V 0.000-0.125  0.50 m  corroded bare steel (wear exposure)

The full 4 m x 4 m periodic tile of every strip is also written to --work/<strip>_<Map>.jpg for the prop bakes
(scripts/blender/build_street_props.py), so the props and the atlas share the same surfaces.

Decals (Assets/Art/Textures/DEC/street_wear/): URP DBuffer decal maps per decal, Color (alpha = Opacity) /
Opacity / NormalGL / Roughness / AmbientOcclusion, at least 512 px/m. Made at the real aspect ratio and resampled
to a power of two (texture-rules.json `art` forbids NPOT), so the projector size keeps features at true scale.
"""

import argparse
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

sys.path.insert(0, str(Path(__file__).resolve().parent))
from street_texture_lib import (blobs, blur, cavity_ao, colour_field, ensure_folder_metas, fbm, lerp,  # noqa: E402
                                normal_from_height, pct, pot, resize, save, smooth, srgb, voronoi, write_json,
                                write_meta)

PPM = 512  # pixels per metre
N = 2048  # periodic tile, 4 m
GENERATOR = "scripts/build-street-surfaces.py"
DATE = "2026-12-09"


# ================================================================ atlas materials
# each returns dict(color (h,w,3) sRGB 0..1, height metres, rough 0..1, metal 0..1)


def paint(rng, base, chips=0.02, fade=0.05):
    s = (N, N)
    peel = fbm(s, rng, 6, 1.5) * 0.00009
    mott = 1.0 + blobs(s, rng, 380) * fade + fbm(s, rng, 120, 3) * 0.02
    col = colour_field(s, base, mott)
    chalk = smooth(0.6, 2.2, blobs(s, rng, 260))  # sun-faded patches go paler and greyer
    col = lerp(col, np.clip(col * 1.12 + 0.05, 0, 1), chalk * 0.45)
    gate = blobs(s, rng, 220)
    n = blobs(s, rng, 9) + 0.55 * blobs(s, rng, 3) + 0.9 * gate
    thr = pct(n, 100.0 - chips * 100.0)
    chip = n > thr
    core = n > thr + 0.35
    primer, rust = srgb((118, 114, 106)), srgb((92, 60, 42))
    col = np.where(chip[..., None], primer, col)
    col = np.where(core[..., None], rust * (0.85 + 0.3 * smooth(-1, 1, blobs(s, rng, 4)))[..., None], col)
    height = peel - chip * 0.00018 - core * 0.00006
    rough = 0.40 + fbm(s, rng, 200, 4) * 0.04 + chalk * 0.12
    rough = np.where(chip, 0.72, rough)
    rough = np.where(core, 0.86, rough)
    return dict(color=col, height=height, rough=rough, metal=np.zeros(s, np.float32))


def galvanized(rng):
    s = (N, N)
    _, edge, cid = voronoi(s, rng, 9)
    cell = 0.95 + cid * 0.1
    mott = 1.0 + blobs(s, rng, 300) * 0.05 + fbm(s, rng, 80, 2) * 0.02
    streak = blobs(s, rng, 40, aniso=(0.08, 1.0))  # dull run-down streaks along the member
    col = colour_field(s, (150, 154, 156), cell * mott * (1.0 + streak * 0.035))
    white = smooth(2.0, 2.9, blobs(s, rng, 30) + 0.5 * blobs(s, rng, 6)) * smooth(0.0, 1.5, blobs(s, rng, 200))
    dark = smooth(0.3, 2.0, blobs(s, rng, 180) + streak * 0.4)  # dull grey weathering
    col = lerp(col, srgb((118, 120, 118)), dark * 0.45)
    col = lerp(col, srgb((186, 186, 180)), white * 0.7)
    height = cid * 0.00002 - np.exp(-edge / 0.8) * 0.00002 + white * 0.00008
    rough = 0.34 + cid * 0.18 + dark * 0.12
    rough = lerp(rough, 0.82, white)
    metal = lerp(np.full(s, 1.0, np.float32), 0.25, white)
    return dict(color=col, height=height, rough=rough, metal=metal)


def timber_pole(rng):
    s = (N, N)
    an = (0.06, 1.0)  # features ~16x longer along U (the pole's length)
    grain = fbm(s, rng, 260, 1.5, beta=1.1, aniso=an)
    fibre = blobs(s, rng, 2.5, aniso=(0.04, 1.0))
    chk_n = blobs(s, rng, 5, aniso=(0.025, 1.0))
    gate = smooth(0.0, 1.6, blobs(s, rng, 160, aniso=(0.15, 1.0)))
    check = smooth(0.10, 0.0, np.abs(chk_n)) * gate
    bleach = smooth(0.2, 1.8, blobs(s, rng, 300, aniso=(0.3, 1.0)))
    tone = 0.92 + grain * 0.10 + fibre * 0.05
    col = colour_field(s, (104, 90, 76), tone)
    col = lerp(col, srgb((140, 134, 124)) * tone[..., None], bleach * 0.55)
    col = lerp(col, srgb((44, 36, 30)), check * 0.9)
    height = grain * 0.0006 + fibre * 0.00015 - check * 0.006
    rough = 0.82 + fibre * 0.03 + bleach * 0.05 - check * 0.05
    return dict(color=col, height=height, rough=rough, metal=np.zeros(s, np.float32))


def concrete(rng):
    s = (N, N)
    mott = 1.0 + blobs(s, rng, 160) * 0.05 + fbm(s, rng, 60, 2) * 0.04
    col = colour_field(s, (170, 167, 160), mott)
    d1, _, cid = voronoi(s, rng, 7)
    rad = 1.2 + cid * 2.0 + blobs(s, rng, 1.5) * 0.9
    stone = smooth(rad, rad - 0.9, d1) * (cid > 0.6) * smooth(-0.5, 1.0, blobs(s, rng, 90))
    tint = np.stack([0.95 + cid * 0.18, 0.93 + cid * 0.15, 0.9 + cid * 0.12], -1)
    col = lerp(col, np.clip(srgb((184, 180, 172)) * tint * 0.95, 0, 1), stone * 0.45)
    pore_n = blobs(s, rng, 1.6)
    pores = smooth(2.4, 3.2, pore_n)
    col = lerp(col, srgb((92, 90, 86)), pores * 0.8)
    height = stone * 0.0005 + fbm(s, rng, 100, 2) * 0.0003 - pores * 0.0012
    rough = 0.9 + fbm(s, rng, 50, 2) * 0.03 - stone * 0.08
    return dict(color=col, height=height, rough=rough, metal=np.zeros(s, np.float32))


def hdpe(rng):
    s = (N, N)
    stip = blobs(s, rng, 1.6)
    mott = 1.0 + blobs(s, rng, 200) * 0.05
    col = colour_field(s, (42, 74, 54), mott + stip * 0.02)
    # scuffs: thin bright scratches in several directions
    scuff = np.zeros(s, np.float32)
    for ang in (0.0, 0.7, -0.5, 1.4):
        c, sn = math.cos(ang), math.sin(ang)
        a = (0.05 * abs(c) + abs(sn), 0.05 * abs(sn) + abs(c))
        line = blobs(s, rng, 2.0, aniso=a)
        scuff = np.maximum(scuff, smooth(0.08, 0.0, np.abs(line)) * smooth(1.2, 2.4, blobs(s, rng, 90)))
    film = smooth(0.4, 2.0, blobs(s, rng, 140))
    col = lerp(col, srgb((96, 112, 98)), scuff * 0.55)
    col = lerp(col, srgb((70, 72, 60)), film * 0.35)
    height = stip * 0.00004 - scuff * 0.00005
    rough = 0.6 + stip * 0.03 + scuff * 0.2 + film * 0.1
    return dict(color=col, height=height, rough=rough, metal=np.zeros(s, np.float32))


def rubber(rng):
    s = (N, N)
    _, edge, cid = voronoi(s, rng, 4)
    gran = 0.8 + cid * 0.45
    col = colour_field(s, (36, 35, 34), gran * (1.0 + blobs(s, rng, 150) * 0.05))
    dust = smooth(0.6, 2.2, blobs(s, rng, 120))
    col = lerp(col, srgb((92, 86, 78)), dust * 0.3)
    height = cid * 0.0002 - np.exp(-edge / 0.7) * 0.00015
    rough = 0.9 + cid * 0.05 - 0.02
    return dict(color=col, height=height, rough=rough, metal=np.zeros(s, np.float32))


def rust(rng):
    s = (N, N)
    a = fbm(s, rng, 160, 1.5, beta=0.85)
    b = blobs(s, rng, 5) + 0.5 * blobs(s, rng, 1.5)
    col = lerp(np.broadcast_to(srgb((78, 44, 30)), s + (3,)).copy(), srgb((138, 76, 42)), smooth(-1.2, 1.4, a)[..., None])
    col = lerp(col, srgb((164, 100, 56)), smooth(1.4, 2.6, b) * 0.5)
    pits = smooth(2.0, 2.8, blobs(s, rng, 2.5))
    col = lerp(col, srgb((40, 24, 18)), pits * 0.7)
    flake = fbm(s, rng, 60, 2)
    height = flake * 0.0007 - pits * 0.0008
    rough = 0.86 + flake * 0.04
    return dict(color=col, height=height, rough=rough, metal=np.zeros(s, np.float32))


STRIPS = [  # name, rows (px), builder
    ("paint_rustbrown", 256, lambda r: paint(r, (128, 74, 50), chips=0.012)),
    ("paint_green", 256, lambda r: paint(r, (40, 66, 50), chips=0.008)),
    ("galvanized", 256, galvanized),
    ("timber_pole", 512, timber_pole),
    ("concrete", 256, concrete),
    ("hdpe", 128, hdpe),
    ("rubber", 128, rubber),
    ("rust", 256, rust),
]


def build_atlas(repo, work):
    out_dir = repo / "Assets/Art/Textures/STR/street_props_atlas"
    out_dir.mkdir(parents=True, exist_ok=True)
    maps = {k: np.zeros((N, N, 3) if k in ("Color", "NormalGL") else (N, N), np.float32)
            for k in ("Color", "NormalGL", "Roughness", "AmbientOcclusion", "Metallic")}
    y = 0
    layout = []
    for i, (name, rows, fn) in enumerate(STRIPS):
        rng = np.random.default_rng(9100 + i)
        m = fn(rng)
        nrm = normal_from_height(m["height"], PPM)
        ao = cavity_ao(m["height"], 6, 0.0012 if name != "timber_pole" else 0.004)
        rough = np.clip(m["rough"], 0.04, 1.0)
        tile = {"Color": m["color"], "NormalGL": nrm, "Roughness": rough, "AmbientOcclusion": ao, "Metallic": m["metal"]}
        for k, v in tile.items():
            save(work / f"{name}_{k}.jpg", v, quality=95)
            maps[k][y:y + rows] = v[:rows]
        layout.append({"strip": name, "rowsPx": [y, y + rows], "v": [round(1 - (y + rows) / N, 5), round(1 - y / N, 5)],
                       "heightMetres": rows / PPM})
        print(f"  strip {name}: rows {y}-{y + rows}", flush=True)
        y += rows
    assert y == N
    files = []
    for k, v in maps.items():
        p = save(out_dir / f"street_props_atlas_{k}.jpg", v, quality=93)
        files.append(p.name)
    write_json(work / "atlas-layout.json", {"pxPerMetre": PPM, "uMetres": N / PPM, "strips": layout})
    write_json(out_dir / "texture-source.json", {"sets": [{
        "files": files, "origin": "generated", "generator": GENERATOR, "license": "project", "retrieved": DATE,
        "tileMetres": N / PPM,
        "notes": "Stage 9 street prop atlas (P1). 2048 x 2048 at 512 px/m; horizontal trim strips that repeat along U "
                 "(U 0..1 = 4 m). Strips top to bottom with V ranges: " + "; ".join(
                     f"{s['strip']} V {s['v'][0]}-{s['v'][1]} ({s['heightMetres']} m)" for s in layout)
                 + ". Procedural numpy periodic noise, no photo input. Metallic is 1 on galvanized only. The same "
                   "surfaces drive the street prop bakes (scripts/blender/build_street_props.py)."}]})
    return out_dir


# ================================================================ decals


def window(h, w, margin=0.08):
    """Soft fade to zero at the image border so no decal shows its rectangle."""
    yy = np.linspace(0, 1, h)[:, None]
    xx = np.linspace(0, 1, w)[None, :]
    e = np.minimum(np.minimum(xx, 1 - xx), np.minimum(yy, 1 - yy))
    return smooth(0.0, margin, e).astype(np.float32)


def decal_out(name, size_m, color, alpha, height_m, rough, ao=None, ppm=PPM):
    """Finish a decal made at the real aspect: maps dict resampled to a power of two."""
    h, w = alpha.shape
    if ao is None:
        ao = np.clip(1.0 - np.maximum(blur(height_m, 4) - height_m, 0) / 0.0015, 0.6, 1.0)
    nrm = normal_from_height(height_m, ppm, periodic=False)
    tw, th = pot(w), pot(h)
    # keep an integer aspect ratio between the sides
    while max(tw, th) / min(tw, th) != round(max(tw, th) / min(tw, th)):
        if tw > th:
            th *= 2
        else:
            tw *= 2
    premul = np.concatenate([color * alpha[..., None], alpha[..., None]], -1)
    pm = resize(premul, (tw, th))
    a = pm[..., 3]
    rgb = np.where(a[..., None] > 1e-3, pm[..., :3] / np.maximum(a[..., None], 1e-3), resize(color, (tw, th)))
    out = {
        "Color": np.concatenate([np.clip(rgb, 0, 1), a[..., None]], -1),
        "Opacity": a,
        "NormalGL": resize(nrm, (tw, th), normal=True),
        "Roughness": resize(np.clip(rough, 0, 1), (tw, th)),
        "AmbientOcclusion": resize(ao, (tw, th)),
    }
    return {"name": name, "size_m": size_m, "px": (tw, th), "maps": out}


def grid(size_m, ppm=PPM):
    w, h = int(round(size_m[0] * ppm)), int(round(size_m[1] * ppm))
    return h, w


def dec_crack_hairline(rng):
    """Shrinkage crack network: Voronoi cell borders (polygonal, like real slab cracks), jagged by a fine warp,
    broken up so only some borders crack."""
    size = (2.0, 1.0)
    s = grid(size)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    wx = blobs(s, rng, 6) * 2.2 + blobs(s, rng, 40) * 6
    wy = blobs(s, rng, 6) * 2.2 + blobs(s, rng, 40) * 6
    _, edge, _ = voronoi(s, rng, 190)
    ix = np.clip((xx + wx).astype(np.int32), 0, s[1] - 1)
    iy = np.clip((yy + wy).astype(np.int32), 0, s[0] - 1)
    e = edge[iy, ix]
    width = 0.8 + smooth(-1, 1.5, blobs(s, rng, 50)) * 1.6
    line = smooth(width, 0.0, e)
    keep = smooth(-0.3, 0.6, blobs(s, rng, 140))
    crack = np.clip(line * keep * (0.75 + 0.25 * smooth(-1, 1, blobs(s, rng, 3))), 0, 1)
    halo = np.clip(blur(crack, 4) * 2.5, 0, 1)
    alpha = np.clip(crack * 0.95 + halo * 0.3, 0, 1) * window(*s)
    color = lerp(colour_field(s, (96, 90, 82), np.ones(s, np.float32)), srgb((30, 27, 24)), crack)
    height = -crack * 0.004 - halo * 0.0003
    rough = 0.92 - crack * 0.05 + np.zeros(s, np.float32)
    return decal_out("sidewalk_crack_hairline", size, color, alpha, height, rough)


def dec_kerb_spall(rng):
    size = (1.0, 0.5)
    s = grid(size)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    r = np.sqrt(((xx - s[1] * 0.5) / (s[1] * 0.32)) ** 2 + ((yy - s[0] * 0.55) / (s[0] * 0.38)) ** 2)
    edge_noise = blobs(s, rng, 18) * 0.18 + blobs(s, rng, 5) * 0.06
    spall = smooth(1.0, 0.92, r + edge_noise)
    d1, _, cid = voronoi(s, rng, 7)
    stone = smooth(2.6, 1.6, d1) * (cid > 0.35) * spall
    depth = spall * (0.012 + blobs(s, rng, 30) * 0.003)
    col = colour_field(s, (182, 178, 168), 1.0 + blobs(s, rng, 20) * 0.05)
    col = lerp(col, srgb((150, 140, 125)) * (0.85 + cid[..., None] * 0.3), stone * 0.85)
    rim = smooth(0.0, 1.0, spall) * smooth(1.0, 0.0, spall) * 4.0
    dirt = smooth(0.0, 0.5, spall) * smooth(0.3, 1.8, blobs(s, rng, 25))
    col = lerp(col, srgb((96, 88, 76)), np.clip(dirt * 0.5 + rim * 0.2, 0, 1))
    crack_n = blobs(s, rng, 30)
    cracks = smooth(0.03, 0.0, np.abs(crack_n)) * smooth(1.6, 0.9, r)
    col = lerp(col, srgb((40, 36, 32)), cracks)
    alpha = np.clip(spall + cracks * 0.9, 0, 1) * window(*s)
    height = -depth + stone * 0.0015 * spall - cracks * 0.002
    rough = 0.93 + np.zeros(s, np.float32)
    return decal_out("kerb_spall_chip", size, col, alpha, height, rough)


def dec_oil_bay(rng):
    size = (1.6, 1.6)
    s = grid(size)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    acc = np.zeros(s, np.float32)
    for _ in range(9):
        cx, cy = rng.normal(0.5, 0.12) * s[1], rng.normal(0.45, 0.15) * s[0]
        rr = rng.uniform(0.04, 0.16) * s[1]
        d = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2) / rr
        acc = np.maximum(acc, smooth(1.0, 0.3, d + blobs(s, rng, 25) * 0.25) * rng.uniform(0.45, 0.9))
    wide = smooth(1.0, 0.1, np.sqrt(((xx - s[1] * 0.5) / (s[1] * 0.42)) ** 2 + ((yy - s[0] * 0.48) / (s[0] * 0.4)) ** 2)
                  + blobs(s, rng, 60) * 0.2) * 0.35
    alpha = np.clip(np.maximum(acc, wide) * (0.85 + 0.15 * blobs(s, rng, 4)), 0, 1) * window(*s)
    ring = smooth(0.25, 0.4, acc) * smooth(0.65, 0.4, acc)
    color = lerp(colour_field(s, (46, 42, 38), np.ones(s, np.float32)), srgb((22, 20, 19)), smooth(0.3, 0.8, acc))
    color = lerp(color, srgb((30, 26, 24)), ring * 0.5)
    height = acc * 0.0002
    rough = 0.82 - smooth(0.2, 0.9, acc) * 0.45 + np.zeros(s, np.float32)
    return decal_out("oil_stain_parking_bay", size, color, alpha, height, rough)


def dec_rust_bleed(rng):
    size = (0.4, 1.2)
    s = grid(size, 640)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    src_y = s[0] * 0.08
    streak = blobs(s, rng, 4, aniso=(1.0, 0.04))  # long vertical
    width = smooth(0.0, 1.0, (yy - src_y) / (s[0] * 0.9))
    spread = s[1] * (0.12 + 0.3 * width)
    core = smooth(1.0, 0.0, np.abs(xx - s[1] * 0.5) / spread)
    fall = smooth(1.0, 0.0, (yy - src_y) / (s[0] * (0.65 + 0.25 * smooth(-1, 1, blobs(s, rng, 30, aniso=(1, 0.05))))))
    head = smooth(1.0, 0.0, np.sqrt(((xx - s[1] * 0.5) / (s[1] * 0.16)) ** 2 + ((yy - src_y) / (s[0] * 0.035)) ** 2))
    amount = np.clip(core * fall * (0.55 + 0.45 * smooth(-0.6, 1.2, streak)) + head, 0, 1) * (yy > src_y * 0.6)
    alpha = np.clip(amount * 0.9, 0, 1) * window(*s, margin=0.05)
    color = lerp(colour_field(s, (164, 96, 52), np.ones(s, np.float32)), srgb((98, 50, 28)), smooth(0.4, 1.0, amount))
    height = amount * 0.00005
    rough = 0.85 + np.zeros(s, np.float32)
    return decal_out("rust_bleed_streak", size, color, alpha, height, rough, ppm=640)


def dec_sill_drip(rng):
    """Soft grey-brown run-off below a sill: a faint wash with a few wide, fading tracks (not hairlines)."""
    size = (1.2, 1.2)
    s = grid(size, 640)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    v = yy / s[0]  # 0 at the sill (top row), 1 at the bottom
    band = smooth(0.07, 0.015, v) * 0.55
    tracks = np.zeros(s, np.float32)
    for _ in range(9):
        cx = rng.uniform(0.08, 0.92) * s[1]
        wpx = rng.uniform(18, 60)  # 3-9 cm wide
        length = rng.uniform(0.35, 0.95) * s[0]
        wob = blobs(s, rng, 140, aniso=(1.0, 0.2)) * 8
        t = np.abs(xx + wob - cx) / (wpx * (1.0 + 0.6 * v))
        tracks = np.maximum(tracks, smooth(1.0, 0.0, t) * smooth(length, length * 0.25, yy) * rng.uniform(0.35, 0.7))
    wash = smooth(0.85, 0.0, v) * smooth(-0.8, 1.6, blobs(s, rng, 120, aniso=(1.0, 0.3))) * 0.35
    streak = 0.75 + 0.25 * smooth(-1.0, 1.0, blobs(s, rng, 10, aniso=(1.0, 0.08)))  # fine vertical grain
    amount = np.clip(np.maximum(np.maximum(band, tracks), wash) * streak, 0, 1)
    alpha = amount * 0.6 * window(*s, margin=0.05)
    color = lerp(colour_field(s, (118, 110, 96), np.ones(s, np.float32)), srgb((74, 70, 60)), smooth(0.3, 0.9, amount))
    height = amount * 0.00002
    rough = 0.88 + np.zeros(s, np.float32)
    return decal_out("sill_drip_streaks", size, color, alpha, height, rough, ppm=640)


def dec_rust_patch(rng):
    size = (0.5, 0.5)
    s = grid(size, 1024)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    r = np.sqrt(((xx - s[1] / 2) / (s[1] * 0.36)) ** 2 + ((yy - s[0] / 2) / (s[0] * 0.3)) ** 2)
    r = r + blobs(s, rng, 40) * 0.25 + blobs(s, rng, 9) * 0.08
    core = smooth(0.85, 0.55, r)
    ring = smooth(1.05, 0.85, r) * (1 - core)
    blister = smooth(1.2, 2.2, blobs(s, rng, 6)) * ring
    rc = rust(np.random.default_rng(7))  # reuse the rust surface at 2048 then crop
    rcol = rc["color"][:s[0], :s[1]]
    color = lerp(colour_field(s, (120, 70, 44), np.ones(s, np.float32)), rcol, core)
    color = lerp(color, srgb((150, 120, 96)), blister * 0.6)
    run = smooth(1.0, 0.0, np.abs(xx - s[1] / 2) / (s[1] * 0.18)) * smooth(0.5, 0.95, yy / s[0]) * 0.4
    alpha = np.clip(core + ring * 0.55 + blister * 0.4 + run * (1 - core), 0, 1) * window(*s)
    height = core * rc["height"][:s[0], :s[1]] * 0.6 + blister * 0.0005 + ring * 0.0002
    rough = lerp(np.full(s, 0.55, np.float32), 0.88, core)
    return decal_out("rust_patch_steel", size, color, alpha, height, rough, ppm=1024)


def _font(size, bold=True, face=None):
    names = [face] if face else []
    names += ["impact.ttf", "arialbd.ttf", "bahnschrift.ttf"] if bold else ["arial.ttf"]
    for n in names:
        try:
            return ImageFont.truetype("C:/Windows/Fonts/" + n, size)
        except OSError:
            continue
    return ImageFont.load_default()


def _poster_art(w, h, rng, palette, lines):
    im = Image.new("RGB", (w, h), palette[0])
    d = ImageDraw.Draw(im)
    # large background shapes
    for _ in range(3):
        x0, y0 = rng.integers(-w // 3, w), rng.integers(-h // 4, h)
        rr = int(rng.integers(w // 5, w // 2))
        d.ellipse([x0, y0, x0 + rr * 2, y0 + rr * 2], fill=palette[int(rng.integers(1, len(palette)))])
    y = int(h * 0.08)
    for text, rel, face, colour in lines:
        f = _font(max(10, int(h * rel)), face=face)
        tw = d.textlength(text, font=f)
        d.text(((w - tw) / 2, y), text, font=f, fill=colour)
        y += int(h * rel * 1.25)
    return np.asarray(im, np.float32) / 255.0


def dec_poster_fresh(rng):
    size = (0.42, 0.594)
    s = grid(size, 1100)
    h, w = s
    art = _poster_art(w, h, rng, [(232, 214, 176), (204, 72, 44), (30, 70, 96), (240, 180, 60)],
                      [("LIVE MUSIC", 0.11, "impact.ttf", (24, 24, 30)),
                       ("THE DUSTY ROADS", 0.065, "bahnschrift.ttf", (250, 245, 235)),
                       ("+ RED GUM DRIVE", 0.05, "bahnschrift.ttf", (250, 245, 235)),
                       ("SAT 14 DEC", 0.09, "impact.ttf", (204, 72, 44)),
                       ("TOWN HALL  8PM", 0.055, "arialbd.ttf", (24, 24, 30)),
                       ("TICKETS AT THE DOOR", 0.04, "arialbd.ttf", (24, 24, 30))])
    wrinkle = fbm(s, rng, 120, 2, aniso=(1.0, 0.6)) * 0.0006 + smooth(1.6, 2.6, blobs(s, rng, 25)) * 0.0012
    fade = smooth(-0.5, 2.0, blobs(s, rng, 140)) * 0.25
    art = lerp(art, np.clip(art * 0.85 + 0.18, 0, 1), fade)
    dirt = smooth(0.3, 1.0, np.linspace(0, 1, h))[:, None] * 0.15
    art = art * (1 - dirt[..., None]) + srgb((110, 100, 84)) * dirt[..., None]
    edge = window(h, w, margin=0.006)
    tear = smooth(1.8, 2.5, blobs(s, rng, 14)) * (1 - window(h, w, margin=0.08))
    alpha = np.clip(edge - tear, 0, 1)
    height = wrinkle + 0.0003
    rough = 0.78 + np.zeros(s, np.float32)
    return decal_out("poster_gig_fresh", size, art, alpha, height, rough, ppm=1100)


def dec_poster_torn(rng):
    size = (0.6, 0.9)
    s = grid(size, 860)
    h, w = s
    layers = []
    pals = [[(226, 210, 160), (60, 110, 150), (230, 230, 220)], [(240, 240, 235), (200, 40, 50), (20, 20, 20)],
            [(250, 200, 70), (30, 30, 30), (230, 90, 40)]]
    texts = [[("SALE", 0.16, "impact.ttf", (200, 40, 50)), ("MARKET DAY", 0.07, "arialbd.ttf", (20, 20, 20))],
             [("ROOM FOR RENT", 0.07, "arialbd.ttf", (20, 20, 20)), ("PH 0400 000 000", 0.05, "arial.ttf", (20, 20, 20))],
             [("RODEO", 0.15, "impact.ttf", (30, 30, 30)), ("SHOWGROUND", 0.06, "bahnschrift.ttf", (30, 30, 30))]]
    for p, t in zip(pals, texts):
        layers.append(_poster_art(w, h, rng, p, t))
    col = np.broadcast_to(srgb((214, 206, 188)), (h, w, 3)).copy()  # paper backing and glue
    alpha = np.zeros((h, w), np.float32)
    height = np.zeros((h, w), np.float32)
    for i, art in enumerate(layers):
        field = blobs(s, rng, 110) + blobs(s, rng, 14) * 0.18 + blobs(s, rng, 3) * 0.05
        keep = smooth(0.0, 0.04, field - (0.1 + i * 0.45))  # crisp torn edge
        offset = (int(rng.integers(-w // 8, w // 8)), int(rng.integers(-h // 10, h // 10)))
        art = np.roll(art, offset, (1, 0))
        col = lerp(col, art, keep)
        height += keep * 0.00025
        alpha = np.maximum(alpha, keep)
    backing = smooth(0.0, 0.05, blobs(s, rng, 60) + blobs(s, rng, 10) * 0.15 + 0.7)
    col = lerp(col, srgb((214, 206, 188)) * (0.85 + 0.15 * blobs(s, rng, 6))[..., None], (backing - alpha).clip(0, 1) * 0.9)
    alpha = np.maximum(alpha, backing * 0.9)
    glue = smooth(1.2, 2.4, blobs(s, rng, 20)) * 0.4
    col = lerp(col, srgb((150, 138, 110)), glue * 0.5)
    shape = smooth(0.0, 0.15, blobs(s, rng, 60) * 0.2 + window(h, w, margin=0.2) - 0.1)
    alpha = np.clip(alpha * shape, 0, 1)
    height = height + fbm(s, rng, 80, 2) * 0.0003
    rough = 0.8 + np.zeros(s, np.float32)
    return decal_out("poster_torn_layers", size, col, alpha, height, rough, ppm=860)


def dec_sticker_cluster(rng):
    size = (0.25, 0.5)
    s = grid(size, 1024)
    h, w = s
    im = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    words = ["SKATE", "NO", "RAD", "OK", "VOTE", "LOCAL", "SURF", "77", "ZAP", "BMX"]
    cols = [(230, 50, 40), (250, 210, 40), (30, 120, 200), (245, 245, 240), (20, 20, 20), (40, 170, 90), (240, 120, 30)]
    for i in range(9):
        cw, ch = int(rng.integers(w // 3, int(w * 0.75))), int(rng.integers(h // 16, h // 8))
        x, y = int(rng.integers(0, w - cw)), int(rng.integers(0, h - ch))
        bg = cols[int(rng.integers(len(cols)))]
        fg = cols[int(rng.integers(len(cols)))]
        if fg == bg:
            fg = (20, 20, 20) if bg != (20, 20, 20) else (245, 245, 240)
        if rng.random() < 0.3:
            d.ellipse([x, y, x + ch, y + ch], fill=bg + (255,))
            cw = ch
        else:
            d.rounded_rectangle([x, y, x + cw, y + ch], radius=int(ch * 0.15), fill=bg + (255,))
        word = words[int(rng.integers(len(words)))]
        f = _font(max(8, int(ch * 0.6)))
        tw = d.textlength(word, font=f)
        d.text((x + (cw - tw) / 2, y + ch * 0.12), word, font=f, fill=fg + (255,))
    arr = np.asarray(im, np.float32) / 255.0
    scrape = smooth(1.0, 1.8, blobs(s, rng, 6) + blobs(s, rng, 25) * 0.6)
    residue = scrape * arr[..., 3]
    col = lerp(arr[..., :3], srgb((228, 224, 214)), residue * 0.9)  # scraped stickers leave white paper
    alpha = np.clip(arr[..., 3] * (1 - residue * 0.35), 0, 1)
    fade = smooth(-1, 2, blobs(s, rng, 30)) * 0.3
    col = lerp(col, np.clip(col * 0.8 + 0.2, 0, 1), fade)
    height = arr[..., 3] * 0.00012
    rough = 0.5 + residue * 0.35
    return decal_out("sticker_cluster_pole", size, col, alpha, height, rough, ppm=1024)


def dec_gum_spots(rng):
    size = (1.0, 1.0)
    s = grid(size)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    acc = np.zeros(s, np.float32)
    tone = np.zeros(s, np.float32)
    for _ in range(34):
        cx, cy = rng.uniform(0.08, 0.92) * s[1], rng.uniform(0.08, 0.92) * s[0]
        rr = rng.uniform(4, 13)
        d = np.sqrt((xx - cx) ** 2 + ((yy - cy) * rng.uniform(0.8, 1.25)) ** 2) / rr
        spot = smooth(1.0, 0.75, d)
        acc = np.maximum(acc, spot)
        tone = np.where(spot > 0.5, rng.uniform(0.0, 1.0), tone)
    col = lerp(np.broadcast_to(srgb((44, 44, 46)), s + (3,)).copy(), srgb((108, 104, 98)), tone * 0.8)
    col = col * (0.9 + 0.1 * blobs(s, rng, 2))[..., None]
    alpha = acc * 0.92 * window(*s)
    height = acc * 0.0012
    rough = 0.62 + tone * 0.2
    return decal_out("gum_spots_footpath", size, col, alpha, height, rough)


def dec_base_grime(rng):
    """Soil splash at a wall foot: a soft band fading upward with fine speckles near the ground."""
    size = (1.0, 0.5)
    s = grid(size)
    yy, xx = np.mgrid[0:s[0], 0:s[1]].astype(np.float32)
    up = 1.0 - yy / s[0]  # 0 at the ground (bottom row), 1 at the top
    edge = 0.45 + 0.08 * blobs(s, rng, 120) + 0.03 * blobs(s, rng, 20)
    band = smooth(edge, 0.0, up) ** 1.5
    speck = smooth(1.8, 2.6, blobs(s, rng, 1.6)) * smooth(0.6, 0.05, up)
    amount = np.clip(band * (0.75 + 0.25 * blobs(s, rng, 30)) + speck * 0.6, 0, 1)
    col = lerp(colour_field(s, (126, 112, 90), np.ones(s, np.float32)), srgb((86, 74, 58)), smooth(0.3, 1.0, amount))
    alpha = amount * 0.65 * window(s[0], s[1], margin=0.04)
    height = amount * 0.0001
    rough = 0.9 + np.zeros(s, np.float32)
    return decal_out("base_grime_splash", size, col, alpha, height, rough)


def dec_utility_spray(rng):
    size = (1.2, 1.2)
    s = grid(size, 640)
    h, w = s
    im = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    marks = [((250, 210, 30), "G"), ((40, 90, 220), "W"), ((230, 50, 40), "E")]
    for i, (c, letter) in enumerate(marks):
        y = int(h * (0.22 + i * 0.27))
        x0 = int(w * rng.uniform(0.08, 0.2))
        x1 = int(w * rng.uniform(0.7, 0.9))
        lw = int(w * 0.018)
        d.line([(x0, y), (x1, y)], fill=c + (255,), width=lw)
        d.polygon([(x1, y - lw * 2.5), (x1 + lw * 4, y), (x1, y + lw * 2.5)], fill=c + (255,))
        f = _font(int(h * 0.09), face="arialbd.ttf")
        d.text((x0, y - int(h * 0.12)), letter, font=f, fill=c + (255,))
    im = im.filter(ImageFilter.GaussianBlur(2.2))
    arr = np.asarray(im, np.float32) / 255.0
    over = smooth(2.6, 3.4, blobs(s, rng, 1.5)) * np.clip(blur(arr[..., 3], 12) * 2.0, 0, 1)
    wear = smooth(0.6, 2.0, blobs(s, rng, 10) + blobs(s, rng, 50) * 0.7)
    a = np.clip(np.maximum(arr[..., 3], over * 0.8) * (1 - wear * 0.7), 0, 1)
    col = arr[..., :3] / np.maximum(arr[..., 3:4], 1e-3)
    col = np.where(arr[..., 3:4] > 0.02, col, srgb((240, 200, 40)))
    alpha = a * window(*s)
    height = a * 0.00002
    rough = 0.7 + np.zeros(s, np.float32)
    return decal_out("utility_locate_spray", size, np.clip(col, 0, 1), alpha, height, rough, ppm=640)


DECALS = [dec_crack_hairline, dec_kerb_spall, dec_oil_bay, dec_rust_bleed, dec_sill_drip, dec_rust_patch,
          dec_poster_fresh, dec_poster_torn, dec_sticker_cluster, dec_gum_spots, dec_base_grime, dec_utility_spray]


def build_decals(repo, work):
    out_dir = repo / "Assets/Art/Textures/DEC/street_wear"
    out_dir.mkdir(parents=True, exist_ok=True)
    sets = []
    report = []
    for i, fn in enumerate(DECALS):
        d = fn(np.random.default_rng(9300 + i))
        files = []
        for k, v in d["maps"].items():
            p = save(out_dir / f"{d['name']}_{k}.png", v)
            files.append(p.name)
        density = round(min(d["px"][0] / d["size_m"][0], d["px"][1] / d["size_m"][1]))
        sets.append({"files": files, "origin": "generated", "generator": GENERATOR, "license": "project",
                     "retrieved": DATE, "tileMetres": 0,
                     "notes": f"URP DBuffer decal, {d['size_m'][0]} x {d['size_m'][1]} m projector, "
                              f"{d['px'][0]} x {d['px'][1]} px (>= {density} px/m). Color alpha = Opacity. "
                              "Procedural numpy/Pillow, no photo input; poster and sticker words are invented."})
        report.append({"name": d["name"], "sizeMetres": d["size_m"], "px": d["px"], "pxPerMetreMin": density})
        print(f"  decal {d['name']}: {d['px']} ({density} px/m)", flush=True)
    write_json(out_dir / "texture-source.json", {"sets": sets})
    write_json(work / "decals.json", report)
    return out_dir


# ================================================================ sign faces (inputs to the prop bakes, not repo assets)
# Faces of the street signs, banners, shop signs, number plates and bin labels. All words are invented or
# generic road-rule wording; no real business, brand or council names. Written to --work/signs/<name>.png at
# about 1100 px/m; the prop bake maps them onto the sign plates.

GREEN_AU, RED_AU, BLUE_AU = (0, 112, 60), (200, 30, 40), (20, 50, 110)


def _canvas(w_mm, h_mm, bg, ppm=1100):
    w, h = int(w_mm / 1000 * ppm), int(h_mm / 1000 * ppm)
    im = Image.new("RGB", (w, h), bg)
    return im, ImageDraw.Draw(im), w, h


def _ctext(d, w, y, text, size, colour, face="arialbd.ttf", x=None):
    f = _font(size, face=face)
    tw = d.textlength(text, font=f)
    d.text(((w - tw) / 2 if x is None else x, y), text, font=f, fill=colour)
    return tw


def _border(d, w, h, colour, width, radius):
    d.rounded_rectangle([width // 2, width // 2, w - width // 2, h - width // 2], radius=radius, outline=colour, width=width)


def _arrow(d, x0, x1, y, colour, t):
    d.line([(x0 + t * 2, y), (x1 - t * 2, y)], fill=colour, width=t)
    for xa, sgn in ((x0, 1), (x1, -1)):
        d.polygon([(xa, y), (xa + sgn * t * 3, y - t * 2), (xa + sgn * t * 3, y + t * 2)], fill=colour)


def sign_faces(work):
    out = work / "signs"
    out.mkdir(parents=True, exist_ok=True)
    faces = {}

    im, d, w, h = _canvas(450, 600, (246, 246, 242))
    _border(d, w, h, GREEN_AU, 10, 28)
    _ctext(d, w, int(h * 0.05), "2P", int(h * 0.34), GREEN_AU, "arialbd.ttf")
    _ctext(d, w, int(h * 0.42), "TICKET", int(h * 0.08), GREEN_AU)
    _ctext(d, w, int(h * 0.55), "8.30AM-6PM", int(h * 0.07), GREEN_AU)
    _ctext(d, w, int(h * 0.64), "MON-FRI", int(h * 0.07), GREEN_AU)
    _ctext(d, w, int(h * 0.74), "8.30AM-12.30PM SAT", int(h * 0.055), GREEN_AU)
    _arrow(d, int(w * 0.12), int(w * 0.88), int(h * 0.9), GREEN_AU, 12)
    faces["au_2p_ticket"] = im

    im, d, w, h = _canvas(450, 600, (246, 246, 242))
    _border(d, w, h, RED_AU, 10, 28)
    _ctext(d, w, int(h * 0.05), "NO", int(h * 0.11), RED_AU)
    _ctext(d, w, int(h * 0.17), "STOPPING", int(h * 0.1), RED_AU)
    cx, cy, r = w // 2, int(h * 0.58), int(w * 0.3)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], outline=RED_AU, width=22)
    _ctext(d, w, cy - int(r * 0.75), "S", int(r * 1.35), (20, 20, 20))
    d.line([(cx - r * 0.7, cy + r * 0.7), (cx + r * 0.7, cy - r * 0.7)], fill=RED_AU, width=22)
    _arrow(d, int(w * 0.12), int(w * 0.88), int(h * 0.93), RED_AU, 10)
    faces["au_no_stopping"] = im

    im, d, w, h = _canvas(450, 600, (246, 246, 242))
    _border(d, w, h, RED_AU, 10, 28)
    _ctext(d, w, int(h * 0.05), "ALCOHOL", int(h * 0.1), RED_AU)
    _ctext(d, w, int(h * 0.16), "FREE ZONE", int(h * 0.1), RED_AU)
    cx, cy, r = w // 2, int(h * 0.54), int(w * 0.22)
    d.rounded_rectangle([cx - r * 0.25, cy - r * 0.9, cx + r * 0.25, cy + r * 0.9], radius=10, fill=(20, 20, 20))
    d.rectangle([cx - r * 0.1, cy - r * 1.2, cx + r * 0.1, cy - r * 0.8], fill=(20, 20, 20))
    d.ellipse([cx - r * 1.25, cy - r * 1.25, cx + r * 1.25, cy + r * 1.25], outline=RED_AU, width=16)
    d.line([(cx - r * 0.9, cy + r * 0.9), (cx + r * 0.9, cy - r * 0.9)], fill=RED_AU, width=16)
    _ctext(d, w, int(h * 0.76), "24 HOURS", int(h * 0.065), (20, 20, 20))
    _ctext(d, w, int(h * 0.86), "TOWN COUNCIL", int(h * 0.05), (20, 20, 20), "arial.ttf")
    faces["au_alcohol_free"] = im

    im, d, w, h = _canvas(600, 750, (246, 246, 242))
    _border(d, w, h, (20, 20, 20), 12, 30)
    _ctext(d, w, int(h * 0.08), "SPEED", int(h * 0.14), (20, 20, 20), "bahnschrift.ttf")
    _ctext(d, w, int(h * 0.25), "LIMIT", int(h * 0.14), (20, 20, 20), "bahnschrift.ttf")
    _ctext(d, w, int(h * 0.44), "35", int(h * 0.42), (20, 20, 20), "bahnschrift.ttf")
    faces["us_speed_35"] = im

    for name, text, bg, fg in (("au_blade_wattle", "WATTLE ST", BLUE_AU, (250, 250, 250)),
                               ("au_blade_railway", "RAILWAY PDE", BLUE_AU, (250, 250, 250)),
                               ("us_blade_main", "N MAIN ST", (0, 110, 70), (250, 250, 250)),
                               ("us_blade_3rd", "E 3RD AVE", (0, 110, 70), (250, 250, 250))):
        im, d, w, h = _canvas(900, 180, bg)
        _border(d, w, h, fg, 6, 14)
        _ctext(d, w, int(h * 0.14), text, int(h * 0.62), fg, "arialbd.ttf")
        faces[name] = im

    im, d, w, h = _canvas(600, 1800, (40, 90, 140))
    for i, c in enumerate([(240, 190, 60), (220, 90, 70), (250, 240, 220)]):
        rr = int(w * (0.5 - i * 0.12))
        d.ellipse([w // 2 - rr, int(h * 0.64) - rr, w // 2 + rr, int(h * 0.64) + rr], fill=c)
    _ctext(d, w, int(h * 0.06), "SPRING", int(w * 0.2), (250, 245, 230), "impact.ttf")
    _ctext(d, w, int(h * 0.15), "FESTIVAL", int(w * 0.17), (250, 245, 230), "impact.ttf")
    _ctext(d, w, int(h * 0.27), "OCT 12-20", int(w * 0.12), (240, 190, 60), "arialbd.ttf")
    _ctext(d, w, int(h * 0.88), "MAIN STREET", int(w * 0.1), (250, 245, 230), "arialbd.ttf")
    faces["banner_festival"] = im

    im, d, w, h = _canvas(600, 1800, (150, 30, 40))
    d.rectangle([0, int(h * 0.55), w, h], fill=(245, 236, 214))
    _ctext(d, w, int(h * 0.08), "SHOP", int(w * 0.26), (245, 236, 214), "impact.ttf")
    _ctext(d, w, int(h * 0.24), "LOCAL", int(w * 0.24), (245, 236, 214), "impact.ttf")
    _ctext(d, w, int(h * 0.62), "SUPPORT", int(w * 0.11), (150, 30, 40), "arialbd.ttf")
    _ctext(d, w, int(h * 0.7), "YOUR", int(w * 0.11), (150, 30, 40), "arialbd.ttf")
    _ctext(d, w, int(h * 0.78), "MAIN ST", int(w * 0.13), (150, 30, 40), "arialbd.ttf")
    faces["banner_shoplocal"] = im

    for name, text, sub, bg, fg in (("fascia_bakery", "HILLSIDE BAKERY", "FRESH BREAD DAILY", (245, 236, 214), (120, 50, 30)),
                                    ("fascia_news", "MAIN ST NEWSAGENCY", "LOTTO  MAGAZINES  CARDS", (20, 60, 120), (250, 250, 250)),
                                    ("fascia_hair", "STUDIO NINE", "HAIR & BEAUTY", (20, 20, 22), (236, 200, 120))):
        im, d, w, h = _canvas(4000, 600, bg, ppm=600)
        _ctext(d, w, int(h * 0.1), text, int(h * 0.52), fg, "bahnschrift.ttf")
        _ctext(d, w, int(h * 0.68), sub, int(h * 0.2), fg, "arialbd.ttf")
        faces[name] = im

    for name, text, bg, fg in (("hang_cafe", "CAFE", (30, 30, 32), (240, 220, 170)),
                               ("hang_books", "BOOKS", (90, 30, 30), (245, 236, 214))):
        im, d, w, h = _canvas(1200, 400, bg)
        _border(d, w, h, fg, 10, 30)
        _ctext(d, w, int(h * 0.14), text, int(h * 0.62), fg, "georgiab.ttf")
        faces[name] = im

    im, d, w, h = _canvas(600, 1200, (250, 250, 250))
    _border(d, w, h, (0, 140, 70), 14, 40)
    cx, cy, a = w // 2, int(h * 0.3), int(w * 0.16)
    d.rectangle([cx - a, cy - a * 3, cx + a, cy + a * 3], fill=(0, 160, 80))
    d.rectangle([cx - a * 3, cy - a, cx + a * 3, cy + a], fill=(0, 160, 80))
    _ctext(d, w, int(h * 0.6), "CHEMIST", int(w * 0.2), (0, 110, 60))
    _ctext(d, w, int(h * 0.78), "OPEN 7 DAYS", int(w * 0.09), (40, 40, 40))
    faces["blade_chemist"] = im

    im, d, w, h = _canvas(372, 134, (252, 224, 60), ppm=1600)
    _border(d, w, h, (20, 20, 20), 6, 12)
    _ctext(d, w, int(h * 0.2), "CVZ·41K", int(h * 0.5), (20, 20, 20), "arialbd.ttf")
    faces["plate_au_yellow"] = im
    im, d, w, h = _canvas(372, 134, (246, 246, 242), ppm=1600)
    _border(d, w, h, (20, 20, 20), 6, 12)
    _ctext(d, w, int(h * 0.2), "DJ·73·PR", int(h * 0.5), (20, 20, 20), "arialbd.ttf")
    faces["plate_au_white"] = im

    im, d, w, h = _canvas(400, 200, (42, 74, 54))
    _ctext(d, w, int(h * 0.1), "GENERAL", int(h * 0.32), (240, 240, 235))
    _ctext(d, w, int(h * 0.52), "WASTE", int(h * 0.32), (240, 240, 235))
    faces["label_general_waste"] = im
    im, d, w, h = _canvas(400, 200, (42, 74, 54))
    _ctext(d, w, int(h * 0.12), "LITTER", int(h * 0.42), (240, 240, 235))
    _ctext(d, w, int(h * 0.64), "KEEP OUR TOWN CLEAN", int(h * 0.13), (240, 240, 235), "arial.ttf")
    faces["label_litter"] = im

    sizes = {}
    for name, im in faces.items():
        im.save(out / f"{name}.png")
        sizes[name] = im.size
    write_json(out / "faces.json", sizes)
    print(f"  {len(faces)} sign faces", flush=True)


def metas(repo, folder, clamp):
    ensure_folder_metas(repo, folder)
    for p in sorted(folder.iterdir()):
        if p.suffix == ".meta":
            continue
        write_meta(repo, p, clamp=clamp)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--repo", type=Path, default=Path("."))
    ap.add_argument("--work", type=Path, required=True)
    ap.add_argument("--only", choices=["atlas", "decals", "signs"])
    a = ap.parse_args()
    repo = a.repo.resolve()
    a.work.mkdir(parents=True, exist_ok=True)
    if a.only in (None, "atlas"):
        print("atlas", flush=True)
        metas(repo, build_atlas(repo, a.work), clamp=False)
    if a.only in (None, "decals"):
        print("decals", flush=True)
        metas(repo, build_decals(repo, a.work), clamp=True)
    if a.only in (None, "signs"):
        print("signs", flush=True)
        sign_faces(a.work)


if __name__ == "__main__":
    main()
