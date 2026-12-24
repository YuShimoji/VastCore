using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>SP-011 §9.2. Resolve a world-space pool including the margin returned by PaddingM.
    /// Only emit results inside the requested half-open chunk. Keep the margin for light queries.</summary>
    public static class RegionForestCompetition
    {
        public enum SizeClass { Sapling, Subcanopy, Canopy }
        public enum Outcome { Live, Removed, Snag, Fallen, Stump }

        // A crown shading the chunk may itself lose to a tree another full spacing away.
        public static double PaddingM(double maxSpacingM, double maxTrunkRadiusM, double maxCrownRadiusM)
            => Math.Max(maxSpacingM, 2 * maxTrunkRadiusM) + maxCrownRadiusM;

        public readonly struct Candidate
        {
            public readonly double East, South, SpacingM, TrunkRadiusM, CrownRadiusM;
            public readonly SizeClass Size;
            public readonly uint Rank;

            public Candidate(double east, double south, SizeClass size, uint rank,
                double spacingM, double trunkRadiusM, double crownRadiusM)
            {
                if (!(spacingM > 0 && trunkRadiusM > 0 && crownRadiusM >= 0))
                    throw new ArgumentException("Spacing and trunk radius must be positive, crown radius nonnegative.");
                East = east;
                South = south;
                Size = size;
                Rank = rank;
                SpacingM = spacingM;
                TrunkRadiusM = trunkRadiusM;
                CrownRadiusM = crownRadiusM;
            }

            // Provisional growth curve. Keep a spread of sizes at the same stand age.
            // Use a separate world-cell hash for vigor so rank remains independent.
            public static Candidate Grow(double east, double south, uint rank, float age, float vigor,
                double matureSpacingM, double matureTrunkRadiusM, double matureCrownRadiusM)
            {
                double scale = 0.25 + 0.55 * Math.Clamp(age, 0f, 1f) + 0.20 * Math.Clamp(vigor, 0f, 1f);
                var size = scale < 0.45 ? SizeClass.Sapling : scale < 0.75 ? SizeClass.Subcanopy : SizeClass.Canopy;
                return new Candidate(east, south, size, rank,
                    matureSpacingM * scale, matureTrunkRadiusM * scale, matureCrownRadiusM * scale);
            }
        }

        private static bool Wins(Candidate b, Candidate a, int j, int i)
        {
            if (b.Size != a.Size) return b.Size > a.Size;
            if (b.Rank != a.Rank) return b.Rank < a.Rank;
            if (b.South != a.South) return b.South < a.South;
            if (b.East != a.East) return b.East < a.East;
            return j < i; // Identical world point and priority: keep only one.
        }

        // Like RegionEcologyScatter.Dominated, compare against the original pool, even
        // when a stronger neighbour loses elsewhere. This bounds the dependency radius.
        public static Outcome[] Resolve(IReadOnlyList<Candidate> pool, float deadwoodFraction)
        {
            var results = new Outcome[pool.Count];
            double width = 0;
            foreach (var c in pool)
                width = Math.Max(width, Math.Max(c.SpacingM, 2 * c.TrunkRadiusM));

            var buckets = new Dictionary<(int, int), List<int>>();
            (int, int) Cell(Candidate c) => ((int)Math.Floor(c.East / width), (int)Math.Floor(c.South / width));
            for (int i = 0; i < pool.Count; i++)
            {
                var cell = Cell(pool[i]);
                if (!buckets.TryGetValue(cell, out var indices))
                    buckets.Add(cell, indices = new List<int>());
                indices.Add(i);
            }

            for (int i = 0; i < pool.Count; i++)
            {
                var c = pool[i];
                results[i] = Dominated(i) ? Loss(c, deadwoodFraction) : Outcome.Live;
            }
            return results;

            bool Dominated(int i)
            {
                var a = pool[i];
                var (x, z) = Cell(a);
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!buckets.TryGetValue((x + dx, z + dz), out var indices)) continue;
                    foreach (int j in indices)
                    {
                        if (i == j) continue;
                        var b = pool[j];
                        double spacing = Math.Max(Math.Max(a.SpacingM, b.SpacingM), a.TrunkRadiusM + b.TrunkRadiusM);
                        double de = a.East - b.East, ds = a.South - b.South;
                        if (de * de + ds * ds >= spacing * spacing) continue;
                        if (Wins(b, a, j, i)) return true;
                    }
                }
                return false;
            }
        }

        private static Outcome Loss(Candidate c, float fraction)
        {
            if (c.Size != SizeClass.Canopy || RegionNoise.Hash01((int)c.Rank, 0, 71u) >= fraction)
                return Outcome.Removed;
            switch (RegionNoise.Hash((int)c.Rank, 0, 72u) % 3)
            {
                case 0: return Outcome.Snag;
                case 1: return Outcome.Fallen;
                default: return Outcome.Stump;
            }
        }

        /// <summary>Relative light at the forest floor. Use the darkest overlapping crown
        /// so the result is independent of pool traversal order.</summary>
        public static float FloorLight(double east, double south, IReadOnlyList<Candidate> pool,
            IReadOnlyList<Outcome> results)
        {
            double light = 1;
            for (int i = 0; i < pool.Count; i++)
            {
                var c = pool[i];
                if (results[i] != Outcome.Live || c.Size != SizeClass.Canopy || c.CrownRadiusM == 0) continue;
                double de = c.East - east, ds = c.South - south;
                light = Math.Min(light, (de * de + ds * ds) / (c.CrownRadiusM * c.CrownRadiusM));
            }
            return (float)light;
        }
    }
}
