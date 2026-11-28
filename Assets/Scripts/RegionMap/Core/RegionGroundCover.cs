using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// Ground-cover budget shared by environment packages. A package states the fraction of open
    /// ground that plants and props should hide from above, and this class turns that target into
    /// a placement rate, or measures what a finished layout actually covers.
    /// </summary>
    public static class RegionGroundCover
    {
        /// <summary>
        /// Projected radius of a plant, as a multiple of its height. Measured from the shapes in
        /// RegionWoodlandGeometry (fronds and leaves are built in unit height and scaled by height).
        /// </summary>
        public static float RadiusPerHeight(RegionWoodlandForm form) => form switch
        {
            RegionWoodlandForm.Conifer => 0.25f,
            RegionWoodlandForm.SpreadingTree => 0.33f,
            RegionWoodlandForm.TallBroadleaf => 0.30f,
            RegionWoodlandForm.Shrub => 0.55f,
            RegionWoodlandForm.Fern => 0.80f,
            RegionWoodlandForm.BroadleafHerb => 0.85f,
            RegionWoodlandForm.Grass => 0.45f,
            RegionWoodlandForm.ShortGrass => 1.30f,
            RegionWoodlandForm.FloorCover => 0.92f,
            _ => 0.5f,
        };

        /// <summary>
        /// Share of that disk the leaves actually hide when seen from above. Four sparse fern fronds
        /// hide about a sixth of their reach, so spacing derived from reach alone leaves bare soil.
        /// </summary>
        public static float Fill(RegionWoodlandForm form) => form switch
        {
            RegionWoodlandForm.Fern => 0.16f,
            RegionWoodlandForm.BroadleafHerb => 0.22f,
            RegionWoodlandForm.Grass => 0.30f,
            RegionWoodlandForm.Shrub => 0.70f,
            RegionWoodlandForm.ShortGrass => 0.55f,
            RegionWoodlandForm.FloorCover => 0.72f,
            _ => 0.6f,
        };

        /// <summary>Effective hidden area of one plant in square metres.</summary>
        public static float HiddenArea(RegionWoodlandForm form, float height)
        {
            float r = RadiusPerHeight(form) * height;
            return (float)Math.PI * r * r * Fill(form);
        }

        /// <summary>
        /// Plants per square metre that hide <paramref name="coverage"/> of the ground when placed
        /// independently (Poisson): coverage = 1 - exp(-rate * hiddenArea).
        /// </summary>
        public static float RateFor(float coverage, float hiddenArea)
        {
            if (hiddenArea <= 0f) return 0f;
            coverage = Math.Min(0.995f, Math.Max(0f, coverage));
            return (float)(-Math.Log(1.0 - coverage) / hiddenArea);
        }

        /// <summary>Grid spacing in metres for a one-plant-per-cell scatter that reaches the coverage.</summary>
        public static float SpacingFor(float coverage, float hiddenArea, float acceptance = 1f)
        {
            float rate = RateFor(coverage, hiddenArea) / Math.Max(0.01f, acceptance);
            return rate <= 0f ? float.PositiveInfinity : (float)(1.0 / Math.Sqrt(rate));
        }

        public readonly struct Band
        {
            public readonly float MinDistance, MaxDistance, Coverage, BareShare;
            public readonly int Samples;

            internal Band(float min, float max, float coverage, float bare, int samples)
            {
                MinDistance = min;
                MaxDistance = max;
                Coverage = coverage;
                BareShare = bare;
                Samples = samples;
            }
        }

        /// <summary>
        /// Measures the share of walkable ground the understory hides from above in distance bands
        /// around the trail origin. Cells on the trail itself are left out because they are meant to
        /// stay open. A cell counts as bare when less than a quarter of it is hidden.
        /// Canopy trees are left out on purpose: their shade does not hide the soil at eye level.
        /// </summary>
        public static Band[] Measure(RegionLookScene scene, RegionWoodlandLayout layout, float[] edges, float cell = 0.25f)
        {
            float extent = edges[edges.Length - 1];
            int n = (int)Math.Ceiling(2f * extent / cell);
            var hidden = new float[n * n];
            foreach (RegionWoodlandPlant plant in layout.Understory)
                Stamp(hidden, n, extent, cell, plant.East, plant.South, RadiusPerHeight(plant.Form) * plant.Height, Fill(plant.Form));

            int bands = edges.Length - 1;
            var sum = new double[bands];
            var bare = new int[bands];
            var count = new int[bands];
            for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                float east = -extent + (x + 0.5f) * cell, south = -extent + (z + 0.5f) * cell;
                float distance = (float)Math.Sqrt(east * east + south * south);
                int band = -1;
                for (int b = 0; b < bands; b++)
                    if (distance >= edges[b] && distance < edges[b + 1]) band = b;
                if (band < 0 || layout.TrailClearance(east, south) < 0.3f) continue;
                if (!layout.TryGround(scene, east, south, out _, out _)) continue;
                float h = hidden[x + z * n];
                sum[band] += h;
                if (h < 0.25f) bare[band]++;
                count[band]++;
            }
            var result = new Band[bands];
            for (int b = 0; b < bands; b++)
                result[b] = new Band(edges[b], edges[b + 1], count[b] == 0 ? 0f : (float)(sum[b] / count[b]),
                    count[b] == 0 ? 0f : bare[b] / (float)count[b], count[b]);
            return result;
        }

        // hidden[] holds 1 - prod(1 - fill) of the plants whose reach covers the cell.
        private static void Stamp(float[] hidden, int n, float extent, float cell, float east, float south, float radius, float fill)
        {
            if (radius <= 0f) return;
            int x0 = Math.Max(0, (int)((east - radius + extent) / cell));
            int x1 = Math.Min(n - 1, (int)((east + radius + extent) / cell));
            int z0 = Math.Max(0, (int)((south - radius + extent) / cell));
            int z1 = Math.Min(n - 1, (int)((south + radius + extent) / cell));
            float r2 = radius * radius;
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = -extent + (x + 0.5f) * cell - east, dz = -extent + (z + 0.5f) * cell - south;
                if (dx * dx + dz * dz > r2) continue;
                int i = x + z * n;
                // Stored as visible soil so overlapping plants multiply rather than add.
                float visible = 1f - hidden[i];
                hidden[i] = 1f - visible * (1f - fill);
            }
        }
    }
}
