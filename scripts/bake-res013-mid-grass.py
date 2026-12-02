"""Bake the RES-013 near grass template into the directional mid-distance atlas.

Run with Python, NumPy and Pillow:
    python scripts/bake-res013-mid-grass.py <output-directory>

The geometry comes from a versioned Resources asset. The
reference dimensions are metres; x/z in the geometry scale by radius and y by
height. Frame azimuth is the direction from the camera towards the plant.
"""

import argparse
import json
import math
from pathlib import Path

import numpy as np
from PIL import Image


RESOURCES = Path(__file__).resolve().parents[1] / "Assets/Resources/RegionMap3D"
RADIUS = 0.30
HEIGHT = 0.24
WINDOW = 0.90
ELEVATIONS = (8, 25, 50)
AZIMUTHS = tuple(range(0, 360, 45))
FRAME_WIDTH = 256
SUPERSAMPLE = 2


def view_axes(elevation, azimuth):
    elevation, azimuth = map(math.radians, (elevation, azimuth))
    right = np.array([-math.sin(azimuth), 0, math.cos(azimuth)])
    forward = np.array([
        math.cos(azimuth) * math.cos(elevation),
        -math.sin(elevation),
        math.sin(azimuth) * math.cos(elevation),
    ])
    return right, np.cross(right, forward), forward


def render_frame(vertices, indices, values, elevation, azimuth, bottom, width, height, pixel_size):
    right, up, forward = view_axes(elevation, azimuth)
    x = (vertices @ right + WINDOW * 0.5) / pixel_size
    y = (vertices @ up - bottom) / pixel_size
    depth = vertices @ forward
    depth_buffer = np.full((height, width), np.inf)
    sample = np.zeros((height, width, values.shape[1]), np.float32)
    for triangle in indices:
        a, b, c = triangle
        left = max(0, math.floor(x[triangle].min()))
        right_edge = min(width - 1, math.ceil(x[triangle].max()))
        low = max(0, math.floor(y[triangle].min()))
        high = min(height - 1, math.ceil(y[triangle].max()))
        if left > right_edge or low > high:
            continue
        determinant = (y[b] - y[c]) * (x[a] - x[c]) + (x[c] - x[b]) * (y[a] - y[c])
        if abs(determinant) < 1e-9:
            continue
        px, py = np.meshgrid(np.arange(left, right_edge + 1) + 0.5, np.arange(low, high + 1) + 0.5)
        weight_a = ((y[b] - y[c]) * (px - x[c]) + (x[c] - x[b]) * (py - y[c])) / determinant
        weight_b = ((y[c] - y[a]) * (px - x[c]) + (x[a] - x[c]) * (py - y[c])) / determinant
        weight_c = 1 - weight_a - weight_b
        region = np.s_[low:high + 1, left:right_edge + 1]
        sample_depth = weight_a * depth[a] + weight_b * depth[b] + weight_c * depth[c]
        visible = (weight_a >= -0.02) & (weight_b >= -0.02) & (weight_c >= -0.02)
        visible &= sample_depth < depth_buffer[region]
        depth_buffer[region][visible] = sample_depth[visible]
        interpolated = (weight_a[..., None] * values[a] + weight_b[..., None] * values[b]
                        + weight_c[..., None] * values[c])
        sample[region][visible] = interpolated[visible]
    return np.isfinite(depth_buffer[::-1]), sample[::-1]


def bleed_colour(rgb, alpha):
    filled = alpha > 0
    for _ in range(8):
        padded_rgb = np.pad(rgb * filled[..., None], ((1, 1), (1, 1), (0, 0)))
        padded_mask = np.pad(filled, 1)
        neighbours = (np.s_[:-2, 1:-1], np.s_[2:, 1:-1], np.s_[1:-1, :-2], np.s_[1:-1, 2:])
        count = sum(padded_mask[side].astype(np.uint8) for side in neighbours)
        border = ~filled & (count > 0)
        total = sum(padded_rgb[side] for side in neighbours)
        rgb[border] = total[border] / count[border, None]
        filled |= border
    return rgb


def bake(output):
    template = json.loads((RESOURCES / "Res013BladeGeometry.json").read_text(encoding="utf-8"))["near"]
    data = np.array(template["vertices"], dtype=np.float64).reshape(-1, 4)
    vertices = data[:, :3] * np.array([RADIUS, HEIGHT, RADIUS])
    indices = np.array(template["triangles"]).reshape(-1, 3)
    values = np.column_stack((data[:, 3], data[:, 1] / data[:, 1].max()))
    # Match the near blade albedo in ShadeWideCurtain before the shared lighting.
    display_colours = np.asarray(((0.18, 0.21, 0.10), (0.34, 0.37, 0.17), (0.45, 0.45, 0.22)))
    linear_colours = ((display_colours + 0.055) / 1.055) ** 2.4

    pixel_size = WINDOW / FRAME_WIDTH
    rows = []
    for elevation in ELEVATIONS:
        positions = np.concatenate([vertices @ view_axes(elevation, angle)[1] for angle in AZIMUTHS])
        first = math.floor((positions.min() - 0.02) / pixel_size)
        last = math.ceil((positions.max() + 0.02) / pixel_size)
        row_height = 4 * math.ceil((last - first) / 4)
        rows.append((elevation, (last - row_height) * pixel_size, row_height))

    atlas_width = FRAME_WIDTH * len(AZIMUTHS)
    atlas_height = 1 << (sum(row[2] for row in rows) - 1).bit_length()
    atlas = np.zeros((atlas_height, atlas_width, 4), np.uint8)
    metadata_rows = []
    y = 0
    for elevation, bottom, row_height in rows:
        for column, azimuth in enumerate(AZIMUTHS):
            mask, sample = render_frame(vertices, indices, values, elevation, azimuth, bottom,
                                        FRAME_WIDTH * SUPERSAMPLE, row_height * SUPERSAMPLE,
                                        pixel_size / SUPERSAMPLE)
            colour = np.stack([np.interp(sample[..., 1], (0, 0.45, 1), channel)
                               for channel in linear_colours.T], axis=-1)
            colour *= (sample[..., 0] * mask)[..., None]
            cells = (row_height, SUPERSAMPLE, FRAME_WIDTH, SUPERSAMPLE)
            alpha = mask.reshape(cells).mean(axis=(1, 3))
            total = colour.reshape((*cells, 3)).sum(axis=(1, 3))
            linear = total / np.maximum(alpha * SUPERSAMPLE ** 2, 1e-6)[..., None]
            rgb = np.where(linear <= 0.0031308, linear * 12.92, 1.055 * linear ** (1 / 2.4) - 0.055)
            tile = np.dstack((np.clip(bleed_colour(rgb, alpha), 0, 1), alpha))
            x = column * FRAME_WIDTH
            atlas[y:y + row_height, x:x + FRAME_WIDTH] = np.rint(tile * 255).astype(np.uint8)
        metadata_rows.append(dict(elevation=elevation,
                                  uvBottom=1 - (y + row_height) / atlas_height, uvTop=1 - y / atlas_height,
                                  bottom=round(bottom, 6), top=round(bottom + row_height * pixel_size, 6)))
        y += row_height

    output.mkdir(parents=True, exist_ok=True)
    image_name = "Res013MidBakeAtlas.png"
    Image.fromarray(atlas).save(output / image_name, optimize=True)
    metadata = dict(columns=len(AZIMUTHS), referenceRadius=RADIUS, referenceHeight=HEIGHT,
                    halfWidth=WINDOW * 0.5, rows=metadata_rows)
    (output / "Res013MidBake.json").write_text(
        json.dumps(metadata, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    bake(parser.parse_args().output)
