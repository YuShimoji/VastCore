using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// The meadow's shared fields in world metres. The grass cards (RegionGrasslandCover), the near blades and
    /// RegionMeadowBlade.shader read the same values, so a clump is tall and leans the same way in every layer.
    /// The noise matches GrasslandNoise in RegionGrasslandHabitat.hlsl (same hash, seed 617, cubic interpolation).
    /// </summary>
    public static class RegionMeadowField
    {
        public const uint NoiseSeed = 617u;

        public static float Noise(float x, float z)
        {
            int a = (int)Math.Floor(x), b = (int)Math.Floor(z);
            float u = RegionNoise.Smooth(0f, 1f, x - a), v = RegionNoise.Smooth(0f, 1f, z - b);
            float near = RegionNoise.Lerp(RegionNoise.Hash01(a, b, NoiseSeed), RegionNoise.Hash01(a + 1, b, NoiseSeed), u);
            float far = RegionNoise.Lerp(RegionNoise.Hash01(a, b + 1, NoiseSeed), RegionNoise.Hash01(a + 1, b + 1, NoiseSeed), u);
            return RegionNoise.Lerp(near, far, v);
        }

        /// <summary>Clumps a few metres across: 0 low (ankle-high), 1 tall (knee-high).</summary>
        public static float ClumpHeight(float x, float z)
        {
            float n = 0.65f * Noise(x / 3.6f + 41f, z / 3.1f - 23f) + 0.35f * Noise(x / 1.4f - 5f, z / 1.7f + 13f);
            return RegionNoise.Smooth(0.22f, 0.78f, n);
        }

        /// <summary>The clump's own lean in radians, mostly within about +-0.5, added to the wind direction.</summary>
        public static float ClumpLean(float x, float z) => (Noise(x / 5.2f - 19f, z / 4.6f + 7f) - 0.5f) * 2.2f;

        /// <summary>Grazed or trodden openings where the short turf shows: 0 in the sward, up to 1 in the middle of an opening.</summary>
        public static float Opening(float x, float z)
        {
            float n = 0.7f * Noise(x / 6.5f + 3f, z / 5.8f + 29f) + 0.3f * Noise(x / 2.2f - 37f, z / 2.4f + 2f);
            return RegionNoise.Smooth(0.60f, 0.74f, n);
        }
    }

    /// <summary>
    /// One square patch of near grass blades, drawn many times around the eye (stage 2: real blades in place of the near
    /// cards). The mesh holds only each blade's root and traits; RegionMeadowBlade.shader raises the blade in world space,
    /// so its height, lean and colour follow the world fields (<see cref="RegionMeadowField"/>) and not the patch, and
    /// repeated patches do not show as a pattern. Blades are stored in random order, so any prefix is an even thinning:
    /// a farther patch draws only the first part of the index buffer (<see cref="IndexCountFor"/>).
    /// </summary>
    public sealed class RegionMeadowPatch
    {
        /// <summary>Two vertices at each of three heights and one at the tip.</summary>
        public const int VerticesPerBlade = 7;
        /// <summary>Five triangles: two for each of the lower two segments, one for the tip.</summary>
        public const int IndicesPerBlade = 15;
        /// <summary>Heights along the blade (0 root, 1 tip) of the three vertex pairs; the tip vertex is at 1.</summary>
        public static readonly float[] RowHeights = { 0f, 0.38f, 0.74f };

        public float PatchMetres { get; }
        public int BladeCount { get; }
        /// <summary>Per vertex x, y, z in patch metres (centred on the patch, y = 0 at the root).</summary>
        public float[] Roots { get; }
        /// <summary>Per vertex (side -1..1 across the blade, rise 0..1 along it): UV0.</summary>
        public float[] Shape { get; }
        /// <summary>Per vertex (height factor, width factor, facing in radians, tint 0..1): UV1, the same for a blade's vertices.</summary>
        public float[] Traits { get; }
        public int[] Indices { get; }

        private RegionMeadowPatch(float patchMetres, int bladeCount)
        {
            PatchMetres = patchMetres;
            BladeCount = bladeCount;
            Roots = new float[bladeCount * VerticesPerBlade * 3];
            Shape = new float[bladeCount * VerticesPerBlade * 2];
            Traits = new float[bladeCount * VerticesPerBlade * 4];
            Indices = new int[bladeCount * IndicesPerBlade];
        }

        /// <summary>Index count that draws the first <paramref name="fraction"/> of the blades (an even thinning).</summary>
        public int IndexCountFor(float fraction)
        {
            int blades = (int)Math.Round(BladeCount * RegionNoise.Clamp01(fraction));
            return Math.Max(1, blades) * IndicesPerBlade;
        }

        /// <summary>
        /// Blades on a jittered grid whose cells are shuffled, so the roots are even at any prefix. Blades lean on each other in
        /// tufts: a third of the roots are pulled toward a tuft centre a few decimetres away.
        /// </summary>
        public static RegionMeadowPatch Build(int bladeCount, float patchMetres, uint seed)
        {
            if (bladeCount <= 0) throw new ArgumentOutOfRangeException(nameof(bladeCount));
            if (patchMetres <= 0f) throw new ArgumentOutOfRangeException(nameof(patchMetres));
            var patch = new RegionMeadowPatch(patchMetres, bladeCount);
            int side = (int)Math.Ceiling(Math.Sqrt(bladeCount));
            int cells = side * side;
            var order = new int[cells];
            for (int i = 0; i < cells; i++) order[i] = i;
            for (int i = cells - 1; i > 0; i--)
            {
                int j = (int)(RegionNoise.Hash01(i, 11, seed) * (i + 1));
                (order[i], order[j]) = (order[j], order[i]);
            }

            float cell = patchMetres / side;
            float half = 0.5f * patchMetres;
            const int tufts = 9;
            for (int b = 0; b < bladeCount; b++)
            {
                int c = order[b];
                float x = ((c % side) + RegionNoise.Hash01(b, 1, seed)) * cell - half;
                float z = ((c / side) + RegionNoise.Hash01(b, 2, seed)) * cell - half;
                if (RegionNoise.Hash01(b, 3, seed) < 0.34f)
                {
                    int t = (int)(RegionNoise.Hash01(b, 4, seed) * tufts);
                    float tx = (RegionNoise.Hash01(t, 5, seed) - 0.5f) * patchMetres;
                    float tz = (RegionNoise.Hash01(t, 6, seed) - 0.5f) * patchMetres;
                    float pull = 0.55f * RegionNoise.Hash01(b, 7, seed);
                    x = RegionNoise.Lerp(x, tx, pull);
                    z = RegionNoise.Lerp(z, tz, pull);
                }

                float r = RegionNoise.Hash01(b, 8, seed);
                float height = 0.55f + 0.60f * r * r * (3f - 2f * r);
                float width = 0.6f + 0.7f * RegionNoise.Hash01(b, 9, seed);
                float facing = (float)(RegionNoise.Hash01(b, 10, seed) * Math.PI * 2.0);
                float tint = RegionNoise.Hash01(b, 12, seed);

                int v0 = b * VerticesPerBlade;
                for (int k = 0; k < VerticesPerBlade; k++)
                {
                    int v = v0 + k;
                    patch.Roots[3 * v] = x;
                    patch.Roots[3 * v + 1] = 0f;
                    patch.Roots[3 * v + 2] = z;
                    bool tip = k == VerticesPerBlade - 1;
                    patch.Shape[2 * v] = tip ? 0f : (k % 2 == 0 ? -1f : 1f);
                    patch.Shape[2 * v + 1] = tip ? 1f : RowHeights[k / 2];
                    patch.Traits[4 * v] = height;
                    patch.Traits[4 * v + 1] = width;
                    patch.Traits[4 * v + 2] = facing;
                    patch.Traits[4 * v + 3] = tint;
                }

                // Rows (a0 a1) (b0 b1) (c0 c1) and the tip d.
                int a0 = v0, a1 = v0 + 1, b0 = v0 + 2, b1 = v0 + 3, c0 = v0 + 4, c1 = v0 + 5, d = v0 + 6;
                int i0 = b * IndicesPerBlade;
                int[] tri = { a0, b0, a1, a1, b0, b1, b0, c0, b1, b1, c0, c1, c0, d, c1 };
                Array.Copy(tri, 0, patch.Indices, i0, IndicesPerBlade);
            }
            return patch;
        }
    }

    /// <summary>A patch cell of a grass tile: centre in metres east and south of the tile corner, and its quarter turn (0..3).</summary>
    public readonly struct RegionMeadowCell
    {
        public RegionMeadowCell(float x, float z, int quarter)
        {
            X = x;
            Z = z;
            Quarter = quarter;
        }

        public float X { get; }
        public float Z { get; }
        public int Quarter { get; }
    }

    /// <summary>
    /// World-fixed patch cells. A grass tile lists its cells once when it is built (with the same masks as its boards); each
    /// frame the drawer keeps the cells near the eye with <see cref="Level"/>. The grid is fixed in the world, so cells do not
    /// swim as the eye moves, and the turn of each cell is the same whichever tile lists it.
    /// </summary>
    public static class RegionMeadowCells
    {
        public const uint TurnSeed = 0x5EEDu;

        /// <summary>
        /// Adds the cells whose centre lies in the tile [tileEast, tileEast + tileMetres) x [tileSouth, tileSouth + tileMetres)
        /// (world metres east and south), with centres relative to the tile corner.
        /// </summary>
        public static void ForTile(float tileEast, float tileSouth, float tileMetres, float patchMetres, List<RegionMeadowCell> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (patchMetres <= 0f) throw new ArgumentOutOfRangeException(nameof(patchMetres));
            int x0 = (int)Math.Ceiling(tileEast / patchMetres - 0.5f), x1 = (int)Math.Ceiling((tileEast + tileMetres) / patchMetres - 0.5f);
            int z0 = (int)Math.Ceiling(tileSouth / patchMetres - 0.5f), z1 = (int)Math.Ceiling((tileSouth + tileMetres) / patchMetres - 0.5f);
            for (int iz = z0; iz < z1; iz++)
            for (int ix = x0; ix < x1; ix++)
            {
                float cx = (ix + 0.5f) * patchMetres, cz = (iz + 0.5f) * patchMetres;
                output.Add(new RegionMeadowCell(cx - tileEast, cz - tileSouth, (int)(RegionNoise.Hash(ix, iz, TurnSeed) & 3u)));
            }
        }

        /// <summary>-1 beyond <paramref name="radius"/> (not drawn), 1 thinned beyond <paramref name="fullRadius"/>, else 0 (all blades).</summary>
        public static int Level(float distance, float fullRadius, float radius) =>
            distance > radius ? -1 : distance > fullRadius ? 1 : 0;
    }
}
