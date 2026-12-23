using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    // VFR-003: measure the default scatter. Quality thresholds belong to VFR-007.
    public class RegionForestMetricsTests
    {
        const int Width = 256, Length = 512, Block = 32, Margin = 40;
        const uint Seed = 8;
        const float Moisture = .62f;

        // A straight grassland/forest boundary makes the area of every edge band identical.
        sealed class Ground : IRegionGroundSampler
        {
            public float HeightAt(double eastM, double southM) => 120f;

            public bool TrySample(double eastM, double southM, out RegionGroundSample sample)
            {
                sample = new RegionGroundSample
                {
                    Height = HeightAt(eastM, southM), Grass = .8f, Subsoil = .3f,
                    Moisture = eastM < 0 ? .3f : Moisture,
                    Biome = eastM < 0 ? RegionBiome.Grassland : RegionBiome.Forest
                };
                return true;
            }
        }

        [Test]
        public void ReportNearForestBaseline()
        {
            var profile = RegionBiomeEcologyProfile.Parse(Resources.Load<TextAsset>("RegionMap3D/Biomes/forest").text);
            var registry = RegionPropAssetRegistry.LoadFromResources();
            Assert.That(registry, Is.Not.Null);
            var catalog = RegionPropCatalog.Parse(registry.PlacementCatalogJson);
            var pools = RegionEcologyPools.Resolve(profile, catalog, (id, variant) =>
                registry.Models(RegionPropAssets.DomainOf(id), id).Any(m => m.Variant == variant ||
                    m.Variant.EndsWith("__" + variant, StringComparison.OrdinalIgnoreCase)));
            var near = RegionEcologyScatter.Build(new Ground(), profile, RegionChunkRing.Near,
                -Margin, -Margin, Width + Margin, Length + Margin, Seed);

            int groups = 0, trees = 0;
            var sizes = new int[3];
            var bands = new int[4];
            var all = new bool[Width, Length];
            var singles = new bool[Width, Length];
            foreach (var item in near)
            {
                if (profile.Layers[item.Layer].Role != "tree") continue;
                Assert.That(pools.TryPick(item.Layer, item.VariantHash, out var asset), Is.True);
                bool group = asset.Variant.EndsWith("far_fir_stand_9", StringComparison.Ordinal) ||
                             asset.Variant.EndsWith("far_fir_ridge_14", StringComparison.Ordinal);
                var dims = catalog.GetProp(asset.PropId).DimensionsFor(asset.Variant);
                MarkCrown(all, item, dims);
                if (!group) MarkCrown(singles, item, dims);

                // Outside centres only contribute overhanging crowns.
                if (item.East < 0 || item.East >= Width || item.South < 0 || item.South >= Length) continue;
                if (group) { groups++; continue; }
                trees++;
                float height = dims.Y * item.Scale;
                sizes[height < 10 ? 0 : height < 20 ? 1 : 2]++;
                if (item.East < 40) bands[(int)(item.East / 10)]++;
            }

            Assert.That(trees, Is.Positive, "No individual trees to measure");
            var (map, cover, error) = CompareBlocks(all);
            double singleCover = singles.Cast<bool>().Count(v => v) / (double)(Width * Length);
            string ratios = string.Join("/", sizes.Select(n => FormattableString.Invariant($"{(double)n / trees:F5}")));
            string edge = string.Join("/", bands.Select(n => FormattableString.Invariant($"{n * 10000.0 / (10 * Length):F3}")));
            TestContext.Out.WriteLine(FormattableString.Invariant(
                $"VFR-003 seed={Seed} block_mae={error:F5} map={map:F5} near_cover={cover:F5} single_cover={singleCover:F5} trees={trees} height_share_lt10_10to20_ge20={ratios} near_groups={groups} single_per_ha_10m_bands_0to40={edge}"));
        }

        // Rotated catalog footprints approximate crowns, not alpha-tested foliage.
        // Rasterize their union at 1 m; an equal-area circle would hide the long ridge footprint.
        static void MarkCrown(bool[,] mask, RegionEcologyInstance item, RegionPropDimensions dims)
        {
            double a = dims.X * item.Scale / 2, b = dims.Z * item.Scale / 2;
            double r = Math.Max(a, b);
            Assert.That(r, Is.LessThanOrEqualTo(Margin), "Increase sampling margin");
            double yaw = item.YawDeg * Math.PI / 180, c = Math.Cos(yaw), s = Math.Sin(yaw);
            for (int x = Math.Max(0, (int)Math.Floor(item.East - r)); x < Math.Min(Width, item.East + r); x++)
            for (int y = Math.Max(0, (int)Math.Floor(item.South - r)); y < Math.Min(Length, item.South + r); y++)
            {
                double dx = x + .5 - item.East, dy = y + .5 - item.South;
                double u = (dx * c + dy * s) / a, v = (dy * c - dx * s) / b;
                if (u * u + v * v <= 1) mask[x, y] = true;
            }
        }

        static (double map, double cover, double error) CompareBlocks(bool[,] mask)
        {
            // Use the internal map evaluator without exposing a new runtime API.
            var type = typeof(RegionEcologyScatter).Assembly.GetType("Vastcore.RegionMap.RegionLandCover", true);
            var evaluate = type.GetMethod("Evaluate", BindingFlags.Static | BindingFlags.NonPublic);
            var canopy = evaluate.ReturnType.GetField("Canopy");
            double map = 0, cover = 0, error = 0;
            int blocks = 0;
            for (int x = 0; x < Width; x += Block)
            for (int y = 0; y < Length; y += Block)
            {
                double expected = 0;
                for (int i = 2; i < Block; i += 4)
                for (int j = 2; j < Block; j += 4)
                {
                    var sample = evaluate.Invoke(null, new object[] { 12f, Moisture, 120f, 0f, 0f, 0f,
                        0f, (double)(x + i), (double)(y + j), 4f, Seed });
                    expected += (float)canopy.GetValue(sample);
                }
                expected /= Block * Block / 16;
                int hits = 0;
                for (int i = x; i < x + Block; i++)
                for (int j = y; j < y + Block; j++)
                    if (mask[i, j]) hits++;
                double actual = hits / (double)(Block * Block);
                map += expected;
                cover += actual;
                error += Math.Abs(expected - actual);
                blocks++;
            }
            return (map / blocks, cover / blocks, error / blocks);
        }
    }
}
