"""VCQ-027 pre-photo fallback only. Run with requests and rasterio installed.

python tools/dem/fetch_swissalti3d.py D:/AI-Runs/VastCore/dem

The two 16 km squares are not evidence of 15 km coverage from a camera.
Keep the original tiles and explicitly report absent tiles and masked pixels.
"""

import argparse
import hashlib
import json
from concurrent.futures import ThreadPoolExecutor
from contextlib import nullcontext
from pathlib import Path
from tempfile import TemporaryDirectory

import numpy as np
import rasterio
import requests
from rasterio.warp import transform_bounds


ITEMS = "https://data.geo.admin.ch/api/stac/v0.9/collections/ch.swisstopo.swissalti3d/items"
CENTERS = {"rigi": (2679500, 1212200), "matterhorn": (2617550, 1091600)}
MODE = "summit-16km"


def catalog(bounds, keys):
    bbox = transform_bounds(2056, 4326, *bounds)
    url = ITEMS + "?bbox=" + ",".join(map(str, bbox)) + "&limit=100"
    latest = {}
    while url:
        response = requests.get(url, timeout=45)
        response.raise_for_status()
        page = response.json()
        for item in page["features"]:
            _, year, key = item["id"].split("_")
            if key not in keys or int(year) <= latest.get(key, {}).get("year", 0):
                continue
            file = item["id"] + "_2_2056_5728.tif"
            asset = item["assets"][file]
            digest = asset["checksum:multihash"].lower()
            if not digest.startswith("1220") or len(digest) != 68:
                raise ValueError(f"Expected SHA-256 for {file}")
            latest[key] = dict(year=int(year), file=file, url=asset["href"], sha256=digest[4:])
        url = next((link["href"] for link in page["links"] if link["rel"] == "next"), None)
    if not latest:
        raise ValueError("Empty STAC response")
    return latest


def check_tile(path, key, asset):
    if hashlib.sha256(path.read_bytes()).hexdigest() != asset["sha256"]:
        raise ValueError(f"Checksum mismatch: {path}")
    east, north = (int(v) * 1000 for v in key.split("-"))
    with rasterio.open(path) as src:
        expected = rasterio.transform.from_origin(east, north + 1000, 2, 2)
        if src.crs.to_epsg() != 2056 or src.transform != expected or src.shape != (500, 500):
            raise ValueError(f"Wrong LV95 grid: {path}")
        heights = src.read(1, masked=True)
        if not np.isfinite(heights.compressed()).all():
            raise ValueError(f"Invalid heights: {path}")
        asset.update(E0=east, N0=north + 1000, nodata_cells=heights.size - int(heights.count()),
                     bytes=path.stat().st_size)


def prepare(root, scratch, name, center):
    folder = root / name
    index = folder / "index.json"
    if index.exists() and json.loads(index.read_text(encoding="utf-8")).get("mode") != MODE:
        raise ValueError(f"Refusing to replace a different DEM index: {index}")
    e, n = center
    bounds = (e - 8000, n - 8000, e + 8000, n + 8000)
    west, south, east, north = bounds
    keys = {f"{x}-{y}" for x in range(west // 1000, (east - 1) // 1000 + 1)
            for y in range(south // 1000, (north - 1) // 1000 + 1)}
    tiles = catalog(bounds, keys)

    def fetch(key):
        asset = tiles[key]
        path = folder / asset["file"]
        if not path.exists():
            path = scratch / asset["file"]
            if not path.exists():
                response = requests.get(asset["url"], timeout=60)
                response.raise_for_status()
                path.write_bytes(response.content)
        check_tile(path, key, asset)

    with ThreadPoolExecutor(6) as pool:
        list(pool.map(fetch, tiles))
    return dict(mode=MODE, source="swissALTI3D © swisstopo", stac=ITEMS, epsg=2056,
                requested_bounds_wsen_m=bounds, E0=west, N0=north, cell_m=2,
                width=8000, height=8000, missing_tiles=sorted(keys - tiles.keys()), tiles=tiles)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--cache", type=Path, help="Existing scratch directory with reusable downloads")
    args = parser.parse_args()
    with (nullcontext(args.cache) if args.cache else TemporaryDirectory()) as temp:
        scratch = Path(temp)
        indexes = {name: prepare(args.root, scratch, name, center)
                   for name, center in CENTERS.items()}
        total = sum(t["bytes"] for idx in indexes.values() for t in idx["tiles"].values())
        if total > 600_000_000:
            raise ValueError("Over 600 MB, downsample distant tiles before publishing")
        for name, idx in indexes.items():
            folder = args.root / name
            folder.mkdir(parents=True, exist_ok=True)
            for tile in idx["tiles"].values():
                dest = folder / tile["file"]
                if not dest.exists():
                    dest.write_bytes((scratch / tile["file"]).read_bytes())
            index = folder / "index.json"
            pending = index.with_suffix(".json.tmp")
            pending.write_text(json.dumps(idx, ensure_ascii=False, indent=2, sort_keys=True),
                               encoding="utf-8")
            pending.replace(index)
            print(name, len(idx["tiles"]), "tiles,", len(idx["missing_tiles"]), "missing")
        print(total, "bytes")


if __name__ == "__main__":
    main()
