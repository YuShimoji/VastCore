"""VIM-002: contact sheet + numbers for lighting_study.py output.

    python lighting_sheet.py --asset <VIM-001 folder> --view check --dir <lighting_study out> --sheet <set>

Numbers are taken inside the object's own silhouette (alpha of the geometry render, eroded away from the edge), so the sky and grass do not count.
  meanRGB      mean colour of the wall; exposure / colour temperature
  lowpassErr   mean |blurred luminance render - blurred luminance reference| / 255; light direction and gradient, not stone texture
  exposureMatchedErr  same after scaling the render to the reference's mean wall brightness (direction/gradient of light only)
  stdRatio     contrast of the stone texture, render / reference (1 = same)
"""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np

p = argparse.ArgumentParser()
p.add_argument("--asset", type=Path, required=True)
p.add_argument("--view", default="check")
p.add_argument("--dir", type=Path, required=True)
p.add_argument("--set", default="light")
p.add_argument("--cols", type=int, default=3)
p.add_argument("--clip", default="", help="x0,y0,x1,y1 crop in plate pixels")
a = p.parse_args()
ident = json.loads((a.asset / "recipe.json").read_text("utf-8"))["id"]
ref = cv2.imread(str(a.asset / "plates" / f"{a.view}.jpg"))
alpha = cv2.imread(str(a.dir.parent / "geometry" / f"{ident}_{a.view}__G_alpha.png"), cv2.IMREAD_UNCHANGED)[..., 3]
solid = (alpha > 127).astype(np.uint8)
inner = cv2.erode(solid, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (41, 41))).astype(bool)
lum = lambda im: cv2.cvtColor(im, cv2.COLOR_BGR2GRAY).astype(np.float32)
low = lambda im: cv2.GaussianBlur(lum(im), (0, 0), 25)
files = sorted(a.dir.glob(f"{ident}_{a.view}__*.png"))
rows, tiles = {}, []
font = cv2.FONT_HERSHEY_SIMPLEX
def label(im, text):
    im = im.copy()
    cv2.rectangle(im, (0, 0), (im.shape[1], 34), (0, 0, 0), -1)
    cv2.putText(im, text, (8, 25), font, 0.7, (255, 255, 255), 2, cv2.LINE_AA)
    return im
def crop(im):
    if not a.clip:
        return im
    x0, y0, x1, y1 = (int(v) for v in a.clip.split(","))
    return im[y0:y1, x0:x1]
rm = ref[inner].mean(0)
tiles.append(label(crop(ref), "REFERENCE (plate)"))
for f in files:
    im = cv2.imread(str(f), cv2.IMREAD_COLOR)
    if im is None or im.shape != ref.shape:
        continue
    case = f.stem.split("__")[1]
    m = im[inner].mean(0)
    err = float(np.abs(low(im) - low(ref))[inner].mean() / 255)
    std = float(lum(im)[inner].std() / lum(ref)[inner].std())
    gain = lum(ref)[inner].mean() / lum(im)[inner].mean()  # the exposure that would match the mean wall brightness
    errN = float(np.abs(low(im) * gain - low(ref))[inner].mean() / 255)
    rows[case] = {"meanRGB": [round(float(v)) for v in m[::-1]], "lowpassErr": round(err, 4), "exposureMatchedErr": round(errN, 4), "exposureStopsToMatch": round(float(np.log2(gain)), 2), "stdRatio": round(std, 2),
                  "blueOverRed": round(float(m[0] / m[2]), 3)}
    tiles.append(label(crop(im), f"{case}  RGB{rows[case]['meanRGB']}  err {err:.3f}"))
rows["_reference"] = {"meanRGB": [round(float(v)) for v in rm[::-1]]}
h, w = tiles[0].shape[:2]
while len(tiles) % a.cols:
    tiles.append(np.zeros_like(tiles[0]))
grid = np.vstack([np.hstack(tiles[i:i + a.cols]) for i in range(0, len(tiles), a.cols)])
scale = 2400 / grid.shape[1]
cv2.imwrite(str(a.dir / f"{ident}_{a.view}_sheet{('_crop' if a.clip else '')}.jpg"), cv2.resize(grid, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA), [cv2.IMWRITE_JPEG_QUALITY, 90])
(a.dir / f"{ident}_{a.view}_numbers{('_crop' if a.clip else '')}.json").write_text(json.dumps(rows, indent=1), "utf-8")
print(json.dumps(rows, indent=0))
