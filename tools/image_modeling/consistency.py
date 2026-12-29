"""Can these plates be photographs of one rigid object? Classical epipolar check, no learned model.

Learned reconstructors (VGGT, DUSt3R...) return dense geometry even for unrelated images
(arXiv 2605.18754), so they cannot be the judge. This uses SIFT + fundamental matrix per pair and
COLMAP incremental mapping over the set. A failed registration counts as zero support, not as missing.

    python consistency.py --images <dir or files...> --out report.json
"""
from __future__ import annotations

import argparse
import itertools
import json
import shutil
import tempfile
from pathlib import Path

import cv2
import numpy as np


def _sift(path: Path):
    grey = cv2.imread(str(path), cv2.IMREAD_GRAYSCALE)
    return cv2.SIFT_create(5000, contrastThreshold=0.02).detectAndCompute(grey, None)


def pair_report(a, b) -> dict:
    (ka, da), (kb, db) = a, b
    matcher = cv2.BFMatcher(cv2.NORM_L2)
    good = [m for m, n in matcher.knnMatch(da, db, k=2) if m.distance < 0.8 * n.distance]
    row = {"matches": len(good), "inliers": 0, "inlierRatio": 0.0, "medianPx": None}
    if len(good) < 12:
        return row
    pa = np.float64([ka[m.queryIdx].pt for m in good])
    pb = np.float64([kb[m.trainIdx].pt for m in good])
    F, mask = cv2.findFundamentalMat(pa, pb, cv2.USAC_MAGSAC, 1.5, 0.999, 20000)
    if F is None or F.shape != (3, 3):
        return row
    keep = mask.ravel().astype(bool)
    ha, hb = (np.c_[p, np.ones(len(p))] for p in (pa, pb))
    lb, la = ha @ F.T, hb @ F
    alg = np.abs((hb * lb).sum(1))
    dist = 0.5 * alg * (1 / np.hypot(*lb[:, :2].T) + 1 / np.hypot(*la[:, :2].T))
    row.update(inliers=int(keep.sum()), inlierRatio=round(float(keep.mean()), 3),
               medianPx=round(float(np.median(dist[keep])), 2), medianAllPx=round(float(np.median(dist)), 2))
    return row


def colmap_report(paths: list[Path]) -> dict:
    import pycolmap
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
        tmp = Path(tmp)
        (tmp / "images").mkdir()
        for p in paths:
            shutil.copyfile(p, tmp / "images" / p.name)
        db = tmp / "db.db"
        options = pycolmap.FeatureExtractionOptions()
        options.sift.max_num_features = 4000
        pycolmap.extract_features(db, tmp / "images", camera_mode=pycolmap.CameraMode.SINGLE, extraction_options=options)
        pycolmap.match_exhaustive(db)
        (tmp / "sparse").mkdir()
        models = pycolmap.incremental_mapping(db, tmp / "images", tmp / "sparse")
        if not models:
            return {"registered": 0, "of": len(paths), "points": 0}
        best = max(models.values(), key=lambda m: m.num_reg_images())
        tracks = [len(p.track.elements) for p in best.points3D.values()]
        return {
            "registered": best.num_reg_images(), "of": len(paths), "points": len(best.points3D),
            "pointsIn3PlusViews": int(sum(t >= 3 for t in tracks)),
            "reprojectionPx": round(best.compute_mean_reprojection_error(), 2),
            "images": sorted(i.name for i in best.images.values() if i.has_pose),
        }


def analyse(paths: list[Path], pairs_too: bool = True, colmap: bool = True) -> dict:
    if not pairs_too:
        return {"images": [p.name for p in paths], "colmap": colmap_report(paths)}
    feats = {p: _sift(p) for p in paths}
    pairs = {f"{a.stem}|{b.stem}": pair_report(feats[a], feats[b]) for a, b in itertools.combinations(paths, 2)}
    report = {"images": [p.name for p in paths], "pairs": pairs}
    if colmap:
        report["colmap"] = colmap_report(paths)
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--images", type=Path, nargs="+", required=True)
    parser.add_argument("--out", type=Path)
    parser.add_argument("--only", choices=("pairs", "colmap"), help="run one half (they are independent)")
    args = parser.parse_args()
    files = [f for p in args.images for f in (sorted(p.glob("*.jpg")) + sorted(p.glob("*.png")) if p.is_dir() else [p])]
    result = analyse(files, args.only != "colmap", args.only != "pairs")
    text = json.dumps(result, ensure_ascii=False, indent=1)
    if args.out:
        args.out.write_text(text, "utf-8")
    print(text)
