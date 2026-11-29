"""Copy the stage 9 house textures (ambientCG CC0, 1K JPG) into Assets/Art/Houses/Textures and derive two.

python -I scripts/derive-house-textures.py <house-textures dir>

<dir> holds one folder per ambientCG asset as unpacked from its 1K-JPG zip
(Bricks105, RoofingTiles013A, CorrugatedSteel005, Plaster001).

Derived:
- RoofingTiles013A_Terracotta_Color.jpg: the charcoal flat tile's own light and shadow (luminance relative to its
  mean) on a fired-clay colour, so the town's red tile roofs keep the photo's tile joints and wear.
- CorrugatedSteel005_Paint_Color.jpg: the galvanised sheet desaturated and lifted to a light neutral grey, so the
  Unity material colour paints it (pre-painted steel roofing colours).
"""
import os
import shutil
import sys

import numpy as np
from PIL import Image

SRC = sys.argv[1]
DST = os.path.join(os.path.dirname(__file__), "..", "Assets", "Art", "Houses", "Textures")
os.makedirs(DST, exist_ok=True)

for asset in ("Bricks105", "RoofingTiles013A", "CorrugatedSteel005", "Plaster001"):
    for kind in ("Color", "NormalGL"):
        if asset == "CorrugatedSteel005" and kind == "Color":
            continue  # only the painted derivative is used
        name = f"{asset}_1K-JPG_{kind}.jpg"
        shutil.copyfile(os.path.join(SRC, asset, name), os.path.join(DST, name))


def lum(a):
    return a[..., 0] * 0.2126 + a[..., 1] * 0.7152 + a[..., 2] * 0.0722


tile = np.asarray(Image.open(os.path.join(SRC, "RoofingTiles013A", "RoofingTiles013A_1K-JPG_Color.jpg")).convert("RGB")).astype(np.float64) / 255.0
rel = lum(tile) / lum(tile).mean()
clay = np.array([0.66, 0.36, 0.25])
out = np.clip(clay[None, None, :] * rel[..., None] ** 1.15, 0, 1)
Image.fromarray((out * 255 + 0.5).astype(np.uint8)).save(os.path.join(DST, "RoofingTiles013A_Terracotta_Color.jpg"), quality=92)

steel = np.asarray(Image.open(os.path.join(SRC, "CorrugatedSteel005", "CorrugatedSteel005_1K-JPG_Color.jpg")).convert("RGB")).astype(np.float64) / 255.0
grey = lum(steel)
grey = 0.86 * (grey / grey.mean()) ** 0.8
out = np.clip(np.repeat(grey[..., None], 3, axis=2), 0, 1)
Image.fromarray((out * 255 + 0.5).astype(np.uint8)).save(os.path.join(DST, "CorrugatedSteel005_Paint_Color.jpg"), quality=92)
print("wrote", sorted(os.listdir(DST)))
