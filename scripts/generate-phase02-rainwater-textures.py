"""Reproduce the two Phase 02 rainwater maps from the delivered texture_maps.py.

Requires NumPy and Pillow. Write to a scratch directory for provenance checks.
"""

import argparse
from pathlib import Path

import numpy as np
from PIL import Image


def generate_map(base_rgb, channel_gain, grain, seed):
    size = 512
    y, x = np.mgrid[:size, :size] / size
    rng = np.random.default_rng(seed)
    variation = np.zeros((size, size))
    for frequency, amplitude in ((2, 4), (5, 3), (14, 2.5), (42, 2), (102, 1.0)):
        for _ in range(10):
            a, b = rng.integers(-frequency, frequency + 1, 2)
            phase = rng.uniform(0, np.pi * 2)
            variation += amplitude * np.cos(2 * np.pi * (a * x + b * y) + phase) * 0.39
    variation += rng.normal(0, grain, variation.shape)
    pixels = np.clip(np.array(base_rgb) + variation[:, :, None] * np.array(channel_gain), 0, 255)
    return Image.fromarray(pixels.astype(np.uint8))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output_directory", type=Path, help="Existing directory with no destination PNGs")
    output = parser.parse_args().output_directory

    # Seeds 4141 and 4142 are the original palette indices after zinc (4140).
    maps = (
        ("paint.png", (221, 218, 201), (0.7, 0.8, 0.6), 0.6, 4141),
        ("poly.png", (86, 104, 72), (0.8, 0.8, 1), 0.4, 4142),
    )
    for name, base_rgb, channel_gain, grain, seed in maps:
        with (output / name).open("xb") as destination:
            generate_map(base_rgb, channel_gain, grain, seed).save(destination, format="PNG", optimize=True)


if __name__ == "__main__":
    main()
