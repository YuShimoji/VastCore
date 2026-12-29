"""Judge character sheets at the size the game really shows them (the player is seen from behind, about 170 px tall).

    uv run --no-project --with pillow --with numpy python tools/character_pipeline/review.py split <cutout.png> --out <dir>
    uv run --no-project --with pillow --with numpy python tools/character_pipeline/review.py ingame --out <dir> <back.png> [<back.png> ...]

split  : separates the figures of a transparent turnaround sheet, left to right (front, side, back).
ingame : pastes a back view into a real walking screenshot in place of the box avatar, and reports how well
         it stands out: the CIE Lab distance between the figure and the ground around it (higher is easier to find).
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

# Walking capture used as the test bench, and where the current avatar stands in it (measured on the picture).
BENCH = Path("D:/AI-Runs/VastCore/VCL-005/A-walk.png")
AVATAR = {"x": 800, "top": 466, "feet": 640, "erase": (758, 458, 842, 646), "patch": (-150, 6)}
VIEWS = ("front", "side", "back")


def figures(alpha: np.ndarray, min_share: float = 0.12) -> list[tuple[int, int]]:
    """Column spans that hold a figure; thin links (a ribbon, a staff tip) between figures are cut at the emptiest column."""
    filled = (alpha > 60).sum(axis=0)
    spans, start = [], None
    for x, count in enumerate([*filled, 0]):
        if count > 2 and start is None:
            start = x
        elif count <= 2 and start is not None:
            spans.append((start, x))
            start = None
    total = filled.sum()
    return [s for s in spans if filled[s[0]:s[1]].sum() > total * min_share]


def split(args) -> None:
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    for path in map(Path, args.images):
        image = Image.open(path).convert("RGBA")
        alpha = np.asarray(image)[..., 3]
        spans = figures(alpha)
        names = VIEWS if len(spans) == 3 else tuple(f"figure{i}" for i in range(len(spans)))
        for (x0, x1), name in zip(spans, names):
            piece = image.crop((x0, 0, x1, image.height))
            piece = piece.crop(piece.getchannel("A").point(lambda a: 255 if a > 40 else 0).getbbox())
            piece.save(out / f"{path.stem}-{name}.png")
        print(path.name, len(spans), "figures", [x1 - x0 for x0, x1 in spans])


def lab(rgb: np.ndarray) -> np.ndarray:
    c = rgb.astype(np.float64) / 255
    c = np.where(c > 0.04045, ((c + 0.055) / 1.055) ** 2.4, c / 12.92)
    xyz = c @ np.array([[0.4124, 0.2126, 0.0193], [0.3576, 0.7152, 0.1192], [0.1805, 0.0722, 0.9505]]) / np.array([0.9505, 1.0, 1.089])
    f = np.where(xyz > 0.008856, np.cbrt(xyz), 7.787 * xyz + 16 / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], axis=-1)


def empty_bench() -> Image.Image:
    """The capture without the box avatar: covered with grass from the same row band, so the ground keeps its scale."""
    bench = Image.open(BENCH).convert("RGB")
    x0, y0, x1, y1 = AVATAR["erase"]
    dx, dy = AVATAR["patch"]
    patch = bench.crop((x0 + dx, y0 + dy, x1 + dx, y1 + dy))
    mask = Image.new("L", patch.size, 0)
    mask.paste(255, (7, 7, patch.width - 7, patch.height - 7))
    bench.paste(patch, (x0, y0), mask.filter(ImageFilter.GaussianBlur(5)))
    return bench


def place(bench: Image.Image, figure: Image.Image) -> tuple[Image.Image, dict]:
    height = AVATAR["feet"] - AVATAR["top"]
    size = (max(1, round(figure.width * height / figure.height)), height)
    # Premultiplied resize keeps the white paper around the cutout from leaking into the edge.
    small = figure.convert("RGBa").resize(size, Image.LANCZOS).convert("RGBA")
    # Rough light match: key from the upper left as in the capture, ground tint towards the feet.
    px = np.asarray(small).astype(np.float64)
    ramp = np.linspace(1.0, 0.80, height)[:, None, None]
    px[..., :3] = np.clip(px[..., :3] * ramp * np.array([1.0, 0.985, 0.93]), 0, 255)
    small = Image.fromarray(px.astype(np.uint8), "RGBA")
    x, y = AVATAR["x"] - size[0] // 2, AVATAR["top"]
    scene = bench.copy()
    scene.paste(small, (x, y), small)
    # Grass in front of the feet
    feet = bench.crop((x, y + height - 12, x + size[0], y + height))
    fade = Image.linear_gradient("L").resize((size[0], 12))
    scene.paste(feet, (x, y + height - 12), fade)

    solid = np.asarray(small)[..., 3] > 128
    body = lab(np.asarray(small)[..., :3])[solid]
    ring = np.asarray(bench.crop((x - 60, y - 10, x + size[0] + 60, y + height + 10)))
    ground = lab(ring).reshape(-1, 3)
    ground_mean = ground.mean(axis=0)
    distance = np.linalg.norm(body - ground_mean, axis=1)
    return scene, {"meanDeltaE": round(float(distance.mean()), 1),
                   "shareCloseToGround": round(float((distance < 20).mean()), 2),
                   "groundLab": [round(float(v), 1) for v in ground_mean]}


def ingame(args) -> None:
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    bench = empty_bench()
    report = {}
    for path in map(Path, args.images):
        scene, score = place(bench, Image.open(path))
        scene.save(out / f"{path.stem}.jpg", quality=90)
        report[path.stem] = score
        print(path.stem, score)
    # The current box avatar, measured the same way on the untouched capture.
    original = np.asarray(Image.open(BENCH).convert("RGB"))[470:640, 770:830]
    ground_mean = lab(np.asarray(bench.crop((710, 456, 890, 650)))).reshape(-1, 3).mean(axis=0)
    distance = np.linalg.norm(lab(original).reshape(-1, 3) - ground_mean, axis=1)
    report["current-box"] = {"meanDeltaE": round(float(distance.mean()), 1), "shareCloseToGround": round(float((distance < 20).mean()), 2)}
    (out / "ingame.json").write_text(json.dumps(report, ensure_ascii=False, indent=1), encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    for name in ("split", "ingame"):
        p = sub.add_parser(name)
        p.add_argument("images", nargs="+")
        p.add_argument("--out", required=True)
    args = parser.parse_args()
    {"split": split, "ingame": ingame}[args.command](args)


if __name__ == "__main__":
    main()
