"""RegionPropRecipe.Hash and RegionPropDeform in Y-up metres, vectorized over vertices."""
import math
import struct

import numpy as np


def recipe_hash(seed, index, name):
    h = 2166136261
    for byte in struct.pack("<ii", seed, index) + name.encode("utf8"):
        h = ((h ^ byte) * 16777619) & 0xffffffff
    return h


def resolve(values, seed, index):
    def sample(name, value):
        if not isinstance(value, list):
            return value
        lo, hi = value
        return lo + (hi - lo) * (recipe_hash(seed, index, name) / 4294967296)
    return {k: sample(k, v) for k, v in values.items()}


def word(h, value):
    v = np.asarray(value).astype(np.uint32)
    for shift in (0, 8, 16, 24):
        h = np.multiply(h ^ ((v >> shift) & 255), 16777619, dtype=np.uint32)
    return h


def noise(h, xyz):
    cell = np.floor(xyz).astype(np.int32)
    t = xyz - cell
    fade = t**3 * (t * (6*t - 15) + 10)

    def interpolate(prefix, axis):
        if axis == 3:
            return prefix.astype(float) / 2147483648.0 - 1
        a = interpolate(word(prefix, cell[axis]), axis + 1)
        b = interpolate(word(prefix, cell[axis] + 1), axis + 1)
        return a + (b - a) * fade[axis]
    return interpolate(h, 0)


class Field:
    def __init__(self, amounts, phase, size, root=(0, 0, 0), plane=(0, 0, 0)):
        self.amounts = amounts
        self.phase = phase
        self.size = np.asarray(size, dtype=np.float32).astype(float)
        self.root = np.asarray(root, dtype=np.float32).astype(float)
        self.plane = plane

    def map(self, points):
        def amount(key):
            return self.amounts.get(key, 0)
        x, y, z = points.T
        w, h, d = self.size
        t = y / h
        scale = 1 - 0.6 * amount("taper") * t
        x, z = x * scale, z * scale
        angle = math.pi / 2 * amount("twist") * t
        c, s = np.cos(angle), np.sin(angle)
        x, z = c*x + s*z, -s*x + c*z
        bend = math.pi / 4 * amount("bend")
        if bend:
            a, r = bend * t, h / bend
            x, y = 2*r*np.sin(a/2)**2 + x*np.cos(a), (r-x)*np.sin(a)
        lean = math.radians(25) * amount("lean")
        c, s = math.cos(lean), math.sin(lean)
        x, y = c*x + s*y, c*y - s*x
        x += 0.35 * amount("wind") * h * t*t
        span = max(w, d)
        if span and amount("sag"):
            u = 2 * (x if w >= d else z) / span
            y -= 0.15 * amount("sag") * span * np.maximum(0, 1-u*u)
        if amount("noise"):
            length = max(h, span)
            xyz = np.array([x, y, z]) / length
            for axis, coord in enumerate((x, y, z)):
                seed = word(self.phase, axis)
                value = sum((4 >> i) * noise(word(seed, i), xyz * (2 << i)) for i in range(3))
                coord += 0.08 * amount("noise") * length / math.sqrt(3) * value / 7
        if amount("wear") and min(w, d) > 0:
            abc = np.array([2*x/w, 2*y/h-1, 2*z/d])
            corners = np.prod(np.minimum(1, np.abs(abc)), axis=0)
            inset = 0.06 * amount("wear") * min(self.size) * corners / math.sqrt(3)
            x, y, z = np.array([x, y, z]) - np.sign(abc) * inset
        a, b, c = self.plane
        y += amount("groundFit") * np.clip(1-t/0.3, 0, 1) * (t*h + a*x + b*z + c - y)
        return np.column_stack((x, y, z))

    def apply(self, positions, normals):
        if not any(self.amounts.values()):
            return positions, normals
        p = positions.astype(np.float32) - self.root
        # Centred differences and cofactor columns preserve split normals.
        dx, dy, dz = [(self.map(p + e) - self.map(p - e)).astype(np.float32)
                      for e in np.eye(3) * self.size[1] * 1e-5]
        n = normals.astype(np.float32)
        mapped = (n[:, :1]*np.cross(dy, dz) + n[:, 1:2]*np.cross(dz, dx) + n[:, 2:]*np.cross(dx, dy))
        length = np.linalg.norm(mapped, axis=1, keepdims=True)
        np.divide(mapped, length, out=n, where=length > 0)
        return (self.map(p) + self.root).astype(np.float32), n


def check_portable_vector():
    # RegionPropRecipeTests.PortableVector_Seed1200_Variant2_YUpMetres
    hashes = [recipe_hash(1200, 2, k) for k in ("heightM", "lean", "noisePhase")]
    values = resolve(dict(heightM=[6, 9], lean=[0, 0.15], noise=0.1, wind=0.1,
                          sag=0.2, bend=0.4, twist=0.3, taper=0.2), 1200, 2)
    field = Field(values, hashes[2], (4, 8, 2))
    p, n = field.apply(np.array([[0.5, 6, -0.25]]), np.array([[1, 0, 0]]))
    if (hashes != [2711472203, 1611355111, 823635170]
            or abs(values["heightM"] - 7.893941454822198) > 1e-12
            or abs(values["lean"] - 0.056275927147362376) > 1e-12
            or not np.linalg.norm(p[0] - [1.3397639, 5.7609875, -0.3798669]) < 1e-6
            or not abs(np.linalg.norm(n[0]) - 1) < 1e-6):
        raise ValueError(f"C# vector mismatch: {hashes}, {values}, {p}, {n}")
    print("C# seed=1200 variant=2", hashes, p[0])
