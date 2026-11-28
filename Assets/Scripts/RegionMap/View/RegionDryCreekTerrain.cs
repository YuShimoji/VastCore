using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    // Metres in the sample's local coordinates. The same cross sections drive the
    // ground mesh, exposed sediment, placement and the walking line.
    public sealed class RegionDryCreekTerrain
    {
        public const float Start = 4f;
        public const float End = 50f;
        private const float Left = -30f;
        private const float Right = 30f;
        private const float Near = -12f;
        private const float Far = 82f;
        private const float CellSize = 0.25f;
        private readonly float phase;

        public RegionDryCreekTerrain(int seed)
        {
            Seed = seed;
            phase = (float)new System.Random(seed).NextDouble() * 5f - 2.5f;
        }

        public int Seed { get; }

        public float Channel(float z)
        {
            float s = z + phase;
            return 0.9f + 2.7f * Mathf.Sin((s - 5f) * 0.143f) + 0.62f * Mathf.Sin(s * 0.23f);
        }

        public float Path(float z) => Channel(z) - 3.2f - 0.38f * Mathf.Sin(z * 0.18f + phase);

        public float PathHalfWidth(float z) => 0.86f + 0.13f * Mathf.Sin(z * 0.22f - phase);

        public float Bend(float z) => Mathf.Clamp((Channel(z + 1f) + Channel(z - 1f) - 2f * Channel(z)) / 0.065f, -1f, 1f);

        public float BarCenter(float z) => Channel(z) + 0.82f * Bend(z);

        private float Level(float z) => 0.019f * z + 0.11f * Mathf.Sin(z * 0.25f + phase);

        public float Height(float x, float z)
        {
            float cross = x - Channel(z);
            float distance = Mathf.Abs(cross);
            float flank = Mathf.Sign(cross);
            float inside = flank * Bend(z);
            float roughEdge = Noise(x * 1.1f, z * 0.64f) * 0.22f + Noise(x * 0.35f, z * 0.28f) * 0.32f;
            float bank = distance + roughEdge;
            float rise = Smooth(0.65f + 0.27f * inside, 1.85f + 0.51f * inside, bank);
            float upperRim = Smooth(1.30f, 2.40f + 0.30f * inside, bank);
            float shelf = (cross < 0f ? 0.44f : 0.50f) * rise +
                          (cross < 0f ? 0.015f : 0.18f + 0.12f * Mathf.Sin(z * 0.31f)) * upperRim;
            float bar = (1f - Smooth(0.22f, 1.15f, Mathf.Abs(x - BarCenter(z)))) * Mathf.Abs(Bend(z));
            float hill = Mathf.Min(1.60f, Mathf.Max(0f, distance - 2.8f) * 0.087f);
            float micro = Noise(x * 2.8f, z * 2.4f) * (0.019f + 0.057f * rise);
            float hollow = Noise(x * 0.37f, z * 0.29f);
            float ground = Level(z) - 0.32f + shelf + 0.13f * bar + hill + micro +
                           (0.06f + 0.25f * upperRim) * hollow + 3.1f * Smooth(51f, 77f, z);
            float footway = (1f - Smooth(PathHalfWidth(z) * 0.75f, PathHalfWidth(z) + 0.42f, Mathf.Abs(x - Path(z)))) *
                            (1f - Smooth(End, End + 8f, z));
            return Mathf.Lerp(ground, Level(z) + 0.14f + micro * 0.22f, footway);
        }

        private Color SurfaceWeights(float x, float z, float height)
        {
            float cross = Mathf.Abs(x - Channel(z));
            float endFade = 1f - Smooth(End + 2f, End + 15f, z);
            float width = PathHalfWidth(z) + 0.46f * Noise(x * 1.1f, z * 0.71f);
            float path = (1f - Smooth(width * 0.48f, width + 0.47f, Mathf.Abs(x - Path(z)))) * endFade;
            float margin = cross + 0.55f * Noise(x * 0.81f, z * 0.65f);
            float deposit = 1f - Smooth(0.92f, 2.1f, margin);
            // Bank soil and leaf litter follow the actual elevation. On the
            // sheltered shoulders they interrupt the sand above the low bed.
            float heightAboveBed = height - Level(z) + 0.21f * Noise(x * 0.85f, z * 0.91f);
            float exposed = 1f - Smooth(-0.13f, 0.30f, heightAboveBed);
            float bed = (1f - path) * deposit * Mathf.Lerp(0.14f, 1f, exposed) * endFade;
            float bend = Mathf.Abs(Bend(z));
            float band = (1f - Smooth(0.35f, 1.18f, Mathf.Abs(x - BarCenter(z)) + 0.27f * Noise(x * 1.8f, z * 1.4f))) * bend;
            float gravel = Mathf.Lerp(0.13f, 0.78f, band);
            float talus = bed * Smooth(0.74f, 1.34f, cross) * Smooth(0.06f, 0.37f, Noise(x * 0.9f, z * 0.53f)) * 0.60f;
            return new Color(path, (bed - talus) * (1f - gravel), (bed - talus) * gravel, talus);
        }

        public Vector3[] Route()
        {
            int steps = Mathf.RoundToInt((End - Start) / CellSize);
            var points = new Vector3[steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                float z = Mathf.Lerp(Start, End, i / (float)steps);
                float x = Path(z);
                points[i] = new Vector3(x, Height(x, z), z);
            }
            return points;
        }

        public Mesh BuildMesh()
        {
            // Preserve the shallow bank and tread at 25 cm. Beyond the view's
            // centre, widen the intervals in X where there is only rising woodland.
            var columns = new List<float>();
            for (float x = Left; x < -10f; x += 1.25f) columns.Add(x);
            for (float x = -10f; x < 10f; x += CellSize) columns.Add(x);
            for (float x = 10f; x <= Right; x += 1.25f) columns.Add(x);
            int width = columns.Count;
            int rows = Mathf.RoundToInt((Far - Near) / CellSize) + 1;
            var positions = new Vector3[width * rows];
            var colors = new Color[positions.Length];
            var indices = new int[(width - 1) * (rows - 1) * 6];
            int cursor = 0;
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < width; col++)
            {
                float x = columns[col];
                float z = Near + row * CellSize;
                int at = row * width + col;
                float height = Height(x, z);
                positions[at] = new Vector3(x, height, z);
                colors[at] = SurfaceWeights(x, z, height);
                if (row == rows - 1 || col == width - 1) continue;
                indices[cursor++] = at;
                indices[cursor++] = at + width;
                indices[cursor++] = at + 1;
                indices[cursor++] = at + 1;
                indices[cursor++] = at + width;
                indices[cursor++] = at + width + 1;
            }
            var mesh = new Mesh { name = "Dry Creek channel, banks and path", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = positions;
            mesh.colors = colors;
            mesh.triangles = indices;
            mesh.RecalculateNormals();
            return mesh;
        }

        private float Noise(float x, float z) => Mathf.PerlinNoise(x + 50.6f + Seed * 0.41f, z + 43.7f - Seed * 0.28f) * 2f - 1f;

        private static float Smooth(float low, float high, float value)
        {
            float t = Mathf.InverseLerp(low, high, value);
            return t * t * (3f - 2f * t);
        }
    }
}
