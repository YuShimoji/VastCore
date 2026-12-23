using System;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    /// <summary>
    /// VFR-005: RegionForestStand 切り出し後の 2D 地図バイト一致と決定性・値域の検証。
    /// </summary>
    public class RegionForestStandTests
    {
        private static string Sha256Hex(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }
        }

        // Unity (Mono) baseline SHA-256 recorded against pre-extraction HEAD (RegionLandCover.cs) via MonoBleedingEdge.
        // CoreCLR (.NET 6) differs in libm transcendental rounding, but also matches pre- vs post-extraction identically.
        [TestCase(8, "ba6569e5bfd4cfeab7762ece898c2de3f12364b0570d5a8194a89de4a06b870c", "7d5fd8bc0079b918dea420f33a26ba40c1d116e684d6c55a8b8d7426e5298d60")]
        [TestCase(38, "5c6bcf7a8f86446cf7969d4dfbfc077ace2cb9284947c841dbf8b35ea0dcd3af", "98d158b1c4ae394d78e6b1cbdfbc6c85783ab11f8348c2dec990db38dec853a5")]
        [TestCase(39, "f1f3970cc0209f93f684f172ee60461ab7c8692216dc300d9c16320a6301437d", "73f57fa21907d0fc7938f5e67b246307b79a9d911f71233bfe728a178dd24961")]
        [TestCase(49, "0d5fc47efa6aaecfbc02084f3afd4a154e0956b922876c254e2bff6eb73ba125", "6ff477f9170a15b025975eade1c87b543b689e64d41c32fc904ef3e68f4a5cf5")]
        public void Map2D_MatchesPreExtractionHashes(int seed, string expectedOverviewSha, string expectedDetailSha)
        {
            var spec = new RegionSpec { Seed = seed, Resolution = 256, ErosionIterations = 24, SiteCount = 12 };
            var data = RegionGenerator.Generate(spec);
            var opts = new RegionRenderOptions { Style = RegionMapStyle.Satellite, LandCover = true, CloudCover = 0f };
            byte[] overview = RegionMapRenderer.Render(data, opts);
            Assert.AreEqual(expectedOverviewSha, Sha256Hex(overview), $"overview sha256 mismatch for seed {seed}");

            // Detail window with cell = 3m <= RegionLandCover.CrownPixelMeters (4.2m) so crowns are painted.
            var dSpec = spec.Clone();
            dSpec.Resolution = 128;
            dSpec.SizeKm = 0.384f;
            var dData = new RegionData(dSpec);
            for (int y = 0; y < 128; y++)
            {
                for (int x = 0; x < 128; x++)
                {
                    int i = x + y * 128;
                    dData.Height[i] = 120f + 18f * (float)Math.Sin(x * 0.09) + 12f * (float)Math.Cos(y * 0.07);
                    dData.Temperature[i] = 11f + (y - 64) * 0.04f;
                    dData.Moisture[i] = 0.62f + (x - 64) * 0.002f;
                    dData.Flow[i] = (x > 55 && x < 72) ? 200f : 10f;
                    dData.LakeDepth[i] = 0f;
                }
            }
            FieldInfo originField = typeof(RegionData).GetField("DevelopmentOrigin", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(originField);
            originField.SetValue(dData, new RegionPosition(25000f, 30000f));
            byte[] detail = RegionMapRenderer.Render(dData, opts);
            Assert.AreEqual(expectedDetailSha, Sha256Hex(detail), $"detail sha256 mismatch for seed {seed}");
        }

        [TestCase(8)]
        [TestCase(38)]
        [TestCase(39)]
        [TestCase(49)]
        public void Evaluate_IsDeterministicForSameCoordinateAndSeed(int seed)
        {
            uint renderSeed = unchecked((uint)seed * 362437u + 521288629u);
            double[] coords = { 1234.5, 25600.25, 110800.75, 202500.0 };
            int anyDiffAcrossSeeds = 0;
            uint otherSeed = unchecked((uint)(seed + 1) * 362437u + 521288629u);

            foreach (double wx in coords)
            {
                foreach (double wy in coords)
                {
                    RegionForestSample a = RegionForestStand.Evaluate(11.5f, 0.65f, 180f, 0.18f, 0.12f, 0.13f, 0.25f, wx, wy, 4f, renderSeed);
                    RegionForestSample b = RegionForestStand.Evaluate(11.5f, 0.65f, 180f, 0.18f, 0.12f, 0.13f, 0.25f, wx, wy, 4f, renderSeed);
                    Assert.AreEqual(a.Canopy, b.Canopy);
                    Assert.AreEqual(a.ConiferMix, b.ConiferMix);
                    Assert.AreEqual(a.Age, b.Age);
                    Assert.AreEqual(a.Clearing, b.Clearing);
                    Assert.AreEqual(a.EdgeDistanceM, b.EdgeDistanceM);
                    Assert.AreEqual(a.DominantSpecies, b.DominantSpecies);
                    Assert.AreEqual(a.StandTone, b.StandTone);
                    Assert.AreEqual(a.ConiferLeaning, b.ConiferLeaning);

                    RegionForestSample c = RegionForestStand.Evaluate(11.5f, 0.65f, 180f, 0.18f, 0.12f, 0.13f, 0.25f, wx, wy, 4f, otherSeed);
                    if (a.Canopy != c.Canopy || a.Age != c.Age || a.ConiferMix != c.ConiferMix)
                        anyDiffAcrossSeeds++;
                }
            }

            Assert.Greater(anyDiffAcrossSeeds, 0, "Expected different seed to produce different stand samples");
        }

        [Test]
        public void Evaluate_ReturnsValidRangesAndExpectedForestFields()
        {
            int[] seeds = { 8, 38, 39, 49 };
            int forestCount = 0;
            int nonForestCount = 0;
            bool sawFir = false, sawBeech = false, sawOak = false;
            float minAge = 1f, maxAge = 0f;

            foreach (int seed in seeds)
            {
                uint renderSeed = unchecked((uint)seed * 362437u + 521288629u);
                for (int y = 0; y < 20; y++)
                {
                    for (int x = 0; x < 20; x++)
                    {
                        double wx = 10000.0 + x * 450.0;
                        double wy = 20000.0 + y * 450.0;
                        float temp = 4f + (y % 5) * 3.5f;
                        float moist = 0.2f + (x % 5) * 0.18f;
                        RegionForestSample s = RegionForestStand.Evaluate(temp, moist, 150f, 0.1f, 0.05f, 0.08f, 0.1f, wx, wy, 4f, renderSeed);

                        Assert.IsFalse(float.IsNaN(s.Canopy) || float.IsInfinity(s.Canopy));
                        Assert.IsFalse(float.IsNaN(s.ConiferMix) || float.IsInfinity(s.ConiferMix));
                        Assert.IsFalse(float.IsNaN(s.Age) || float.IsInfinity(s.Age));
                        Assert.IsFalse(float.IsNaN(s.Clearing) || float.IsInfinity(s.Clearing));
                        Assert.IsFalse(float.IsNaN(s.EdgeDistanceM) || float.IsInfinity(s.EdgeDistanceM));
                        Assert.That(s.Canopy, Is.InRange(0f, 1f));
                        Assert.That(s.ConiferMix, Is.InRange(0f, 1f));
                        Assert.That(s.Age, Is.InRange(0f, 1f));
                        Assert.That(s.Clearing, Is.InRange(0f, 1f));
                        Assert.That(s.EdgeDistanceM, Is.GreaterThanOrEqualTo(0f));

                        if (s.Canopy <= 0.02f)
                        {
                            nonForestCount++;
                            Assert.AreEqual(0f, s.EdgeDistanceM);
                            Assert.AreEqual(0f, s.Age);
                            Assert.AreEqual(RegionForestSpecies.None, s.DominantSpecies);
                        }
                        else
                        {
                            forestCount++;
                            Assert.Greater(s.EdgeDistanceM, 0f);
                            Assert.AreNotEqual(RegionForestSpecies.None, s.DominantSpecies);
                            if (s.Age < minAge) minAge = s.Age;
                            if (s.Age > maxAge) maxAge = s.Age;
                            if (s.DominantSpecies == RegionForestSpecies.Fir) sawFir = true;
                            else if (s.DominantSpecies == RegionForestSpecies.Beech) sawBeech = true;
                            else if (s.DominantSpecies == RegionForestSpecies.Oak) sawOak = true;
                        }
                    }
                }
            }

            Assert.Greater(forestCount, 0);
            Assert.Greater(nonForestCount, 0);
            Assert.IsTrue(sawFir, "Expected Fir dominant stands");
            Assert.IsTrue(sawBeech, "Expected Beech dominant stands");
            Assert.IsTrue(sawOak, "Expected Oak dominant stands");
            Assert.Greater(maxAge - minAge, 0.1f, "Expected age variation across stands");
        }
    }
}
