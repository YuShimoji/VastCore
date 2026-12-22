using System;
using System.Numerics;

namespace Vastcore.RegionMap
{
    /// <summary>DS-011 §10.3. One bake field per variant. Reuse the undeformed
    /// bottom centre, full XYZ dimensions and local plane y = ax + bz + c for every LOD.</summary>
    public sealed class RegionPropDeform
    {
        private readonly Vector3 _root, _size, _plane;
        private readonly double _taper, _twist, _bend, _lean, _wind, _sag, _noise, _wear, _ground;
        private readonly uint _noiseHash;
        public bool IsIdentity { get; }

        public RegionPropDeform(RegionPropRecipe.Variant variant, Vector3 root, Vector3 size, Vector3 plane = default)
        {
            if (!(size.X >= 0 && size.Y > 0 && size.Z >= 0) || float.IsInfinity(size.X + size.Y + size.Z))
                throw new ArgumentOutOfRangeException(nameof(size));
            _root = root;
            _size = size;
            _plane = plane;
            _taper = 0.6 * variant.Amount("taper");
            _twist = Math.PI / 2 * variant.Amount("twist");
            _bend = Math.PI / 4 * variant.Amount("bend");
            _lean = Math.PI * 25 / 180 * variant.Amount("lean");
            _wind = 0.35 * variant.Amount("wind");
            _sag = 0.15 * variant.Amount("sag");
            _noise = 0.08 * variant.Amount("noise");
            _wear = 0.06 * variant.Amount("wear");
            _ground = variant.Amount("groundFit");
            _noiseHash = variant.NoiseHash;
            IsIdentity = _taper + _twist + _bend + _lean + _wind + _sag + _noise + _wear + _ground == 0;
        }

        // In place on bake buffers only. Supplied normals retain hard edges and UV seams.
        public void Apply(Vector3[] positions, Vector3[] normals)
        {
            if (positions.Length != normals.Length) throw new ArgumentException("One normal per position required");
            if (IsIdentity) return;
            for (int i = 0; i < positions.Length; i++)
            {
                var p = positions[i];
                double x = (double)p.X - _root.X, y = (double)p.Y - _root.Y, z = (double)p.Z - _root.Z;
                var q = Map(x, y, z);
                positions[i] = new Vector3((float)(q.X + _root.X), (float)(q.Y + _root.Y), (float)(q.Z + _root.Z));

                // Cofactor(J) * n from centred local differences. The common (2e)^2 cancels.
                double e = _size.Y * 1e-5;
                Vector3 dx = Delta(Map(x + e, y, z), Map(x - e, y, z));
                Vector3 dy = Delta(Map(x, y + e, z), Map(x, y - e, z));
                Vector3 dz = Delta(Map(x, y, z + e), Map(x, y, z - e));
                var n = normals[i];
                var mapped = n.X * Vector3.Cross(dy, dz) + n.Y * Vector3.Cross(dz, dx) + n.Z * Vector3.Cross(dx, dy);
                if (mapped.LengthSquared() > 0) normals[i] = Vector3.Normalize(mapped);
            }
        }

        private static Vector3 Delta((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
            new Vector3((float)(a.X - b.X), (float)(a.Y - b.Y), (float)(a.Z - b.Z));

        private static double Clamp(double x) => Math.Max(0, Math.Min(1, x));

        // Continue the recipe's FNV-1a stream with signed little-endian 32-bit words.
        private static uint AppendWord(uint hash, int value)
        {
            unchecked
            {
                for (int i = 0; i < 32; i += 8)
                    hash = (hash ^ (byte)(value >> i)) * 16777619u;
                return hash;
            }
        }

        // Zero slope on both faces of each cell, including cells below zero.
        private static double Fade(double t) => t * t * t * (t * (6 * t - 15) + 10);
        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        private static double ValueNoise(uint hash, double x, double y, double z)
        {
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y), k = (int)Math.Floor(z);
            double u = Fade(x - i), v = Fade(y - j), w = Fade(z - k);

            double AlongZ(uint xy)
            {
                double lo = AppendWord(xy, k) / 2147483648.0 - 1;
                double hi = AppendWord(xy, k + 1) / 2147483648.0 - 1;
                return Lerp(lo, hi, w);
            }
            double AlongY(uint hx) => Lerp(AlongZ(AppendWord(hx, j)), AlongZ(AppendWord(hx, j + 1)), v);
            return Lerp(AlongY(AppendWord(hash, i)), AlongY(AppendWord(hash, i + 1)), u);
        }

        private double NoiseAxis(int axis, double x, double y, double z)
        {
            uint hash = AppendWord(_noiseHash, axis);
            double sum = 0;
            for (int octave = 0; octave < 3; octave++)
            {
                int frequency = 2 << octave;
                sum += (4 >> octave) * ValueNoise(AppendWord(hash, octave),
                    frequency * x, frequency * y, frequency * z);
            }
            return sum / 7;
        }

        private (double X, double Y, double Z) Map(double x, double y, double z)
        {
            double w = _size.X, h = _size.Y, d = _size.Z;
            double t = y / h;
            double scale = 1 - _taper * t;
            x *= scale;
            z *= scale;

            double c = Math.Cos(_twist * t), s = Math.Sin(_twist * t);
            (x, z) = (c * x + s * z, -s * x + c * z);

            // Circular arc towards +X. Half-angle form avoids cancellation for small bends.
            if (_bend > 0)
            {
                double angle = _bend * t;
                double half = Math.Sin(angle / 2);
                double radius = h / _bend;
                (x, y) = (2 * radius * half * half + x * Math.Cos(angle), (radius - x) * Math.Sin(angle));
            }

            c = Math.Cos(_lean);
            s = Math.Sin(_lean);
            (x, y) = (x * c + y * s, y * c - x * s);
            x += _wind * h * t * t;

            double span = Math.Max(w, d);
            if (_sag > 0 && span > 0)
            {
                double u = 2 * (w >= d ? x : z) / span;
                y -= _sag * span * Math.Max(0, 1 - u * u);
            }

            if (_noise > 0)
            {
                double length = Math.Max(h, span);
                double nx = x / length, ny = y / length, nz = z / length;
                // Each component is a convex average in [-1,1]. Bound the vector without clipping.
                double amplitude = _noise * length / Math.Sqrt(3);
                x += amplitude * NoiseAxis(0, nx, ny, nz);
                y += amplitude * NoiseAxis(1, nx, ny, nz);
                z += amplitude * NoiseAxis(2, nx, ny, nz);
            }

            if (_wear > 0 && w > 0 && d > 0)
            {
                double a = 2 * x / w, b = 2 * y / h - 1, f = 2 * z / d;
                double corners = Clamp(Math.Abs(a)) * Clamp(Math.Abs(b)) * Clamp(Math.Abs(f));
                double inset = _wear * Math.Min(h, Math.Min(w, d)) * corners / Math.Sqrt(3);
                x -= Math.Sign(a) * inset;
                y -= Math.Sign(b) * inset;
                z -= Math.Sign(f) * inset;
            }

            // At full strength even a previously tilted or sagging base lands on the plane.
            y += _ground * Clamp(1 - t / 0.3) * (t * h + _plane.X * x + _plane.Y * z + _plane.Z - y);
            return (x, y, z);
        }
    }
}
