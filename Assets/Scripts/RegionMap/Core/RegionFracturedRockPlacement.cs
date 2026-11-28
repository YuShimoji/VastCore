using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    internal readonly struct RegionFracturedRockPlacement
    {
        internal readonly float East, Height, South, Width, Yaw;
        private const double Spacing = 13.0;

        private RegionFracturedRockPlacement(float east, float height, float south, float width, float yaw)
        {
            East = east;
            Height = height;
            South = south;
            Width = width;
            Yaw = yaw;
        }

        internal static RegionFracturedRockPlacement[] Build(RegionChunkData chunk)
        {
            if (chunk.Id.Ring != RegionChunkRing.Near || chunk.PrimaryBiome != RegionBiome.Desert)
                return Array.Empty<RegionFracturedRockPlacement>();

            RegionData terrain = chunk.TerrainData;
            int n = terrain.Resolution;
            double endEast = chunk.MinEastM + chunk.SizeMeters;
            double endSouth = chunk.MinSouthM + chunk.SizeMeters;
            uint seed = unchecked((uint)terrain.Spec.Seed * 2654435761u + 1877u);
            var rocks = new List<RegionFracturedRockPlacement>();

            for (int z = (int)Math.Floor(chunk.MinSouthM / Spacing); z * Spacing < endSouth; z++)
            for (int x = (int)Math.Floor(chunk.MinEastM / Spacing); x * Spacing < endEast; x++)
            {
                double east = (x + .15 + .7 * RegionNoise.Hash01(x, z, seed)) * Spacing;
                double south = (z + .15 + .7 * RegionNoise.Hash01(x, z, seed + 1)) * Spacing;
                if (east < chunk.MinEastM || east >= endEast || south < chunk.MinSouthM || south >= endSouth)
                    continue;

                int ix = Math.Min(n - 1, (int)((east - chunk.MinEastM) / chunk.CellMeters + .5));
                int iz = Math.Min(n - 1, (int)((south - chunk.MinSouthM) / chunk.CellMeters + .5));
                int cell = ix + iz * n;
                if (terrain.Biome[cell] != RegionBiome.Desert || terrain.Height[cell] <= 1f ||
                    terrain.LakeDepth[cell] > 0f || (terrain.WaterCoverage?[cell] ?? 0f) > .03f ||
                    (terrain.StructureCoverage?[cell] ?? 0f) > .04f)
                    continue;

                float slope = chunk.SlopeAt(east, south);
                if (slope < .055f || slope > .57f) continue;

                float patch = RegionNoise.Fbm((float)(east / 105.0), (float)(south / 105.0), 2, seed + 4);
                float density = .55f * RegionNoise.Smooth(-.24f, .34f, patch);
                if (RegionNoise.Hash01(x, z, seed + 2) >= density) continue;

                float width = 1.45f + 1.55f * RegionNoise.Hash01(x, z, seed + 3);
                float yaw = 360f * RegionNoise.Hash01(x, z, seed + 5);
                rocks.Add(new RegionFracturedRockPlacement((float)(east - chunk.MinEastM), chunk.HeightAt(east, south),
                    (float)(south - chunk.MinSouthM), width, yaw));
            }

            // Keep this representation on established clusters of the same model.
            return rocks.Count >= 24 ? rocks.ToArray() : Array.Empty<RegionFracturedRockPlacement>();
        }
    }
}
