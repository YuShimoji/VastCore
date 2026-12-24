using System;
using System.Collections.Generic;
using NUnit.Framework;
using Vastcore.RegionMap;
using static Vastcore.RegionMap.RegionForestCompetition;

namespace Vastcore.Tests.EditMode
{
    public class RegionForestCompetitionTests
    {
        private static List<Candidate> Forest(uint seed, float age)
        {
            var trees = new List<Candidate>();
            for (int z = -40; z < 40; z++)
            for (int x = -40; x < 40; x++)
            {
                trees.Add(Candidate.Grow(x + RegionNoise.Hash01(x, z, seed),
                    z + RegionNoise.Hash01(x, z, seed + 1), RegionNoise.Hash(x, z, seed + 2),
                    age, RegionNoise.Hash01(x, z, seed + 3), 4, 0.4, 5));
            }
            return trees;
        }

        [Test]
        public void SizeThenRankThenPositionSelectsOneEvenAcrossCells()
        {
            var pool = new[]
            {
                new Candidate(-0.1, 0, SizeClass.Sapling, 0, 1, 0.1, 1),
                new Candidate(3.8, 0, SizeClass.Canopy, 10, 4, 0.3, 4),
                new Candidate(5, 0, SizeClass.Canopy, 5, 4, 0.3, 4),
                new Candidate(4, 0, SizeClass.Canopy, 5, 4, 0.3, 4)
            };
            CollectionAssert.AreEqual(new[] { Outcome.Removed, Outcome.Removed, Outcome.Removed, Outcome.Live },
                Resolve(pool, 0));
        }

        [Test]
        public void TrunksCanRequireMoreSpaceThanConfiguredSpacing()
        {
            var pool = new[]
            {
                new Candidate(-1, 0, SizeClass.Canopy, 1, 0.1, 1, 1),
                new Candidate(0.9, 0, SizeClass.Canopy, 2, 0.1, 1, 1),
                new Candidate(-3, 0, SizeClass.Canopy, 3, 0.1, 1, 1)
            };
            CollectionAssert.AreEqual(new[] { Outcome.Live, Outcome.Removed, Outcome.Live }, Resolve(pool, 0));
        }

        [Test]
        public void FourIndependentChunksMatchWholeForestIncludingLightAcrossBothAxes()
        {
            var all = Forest(38, 0.8f);
            var expected = Resolve(all, 0.4f);
            double pad = PaddingM(4, 0.4, 5);
            for (int z = -20; z <= 0; z += 20)
            for (int x = -20; x <= 0; x += 20)
            {
                var local = all.FindAll(c => c.East >= x - pad && c.East < x + 20 + pad &&
                    c.South >= z - pad && c.South < z + 20 + pad);
                local.Reverse();
                var actual = Resolve(local, 0.4f);
                int checkedCount = 0;
                for (int i = 0; i < all.Count; i++)
                {
                    var c = all[i];
                    if (c.East < x || c.East >= x + 20 || c.South < z || c.South >= z + 20) continue;
                    int j = local.FindIndex(t => t.East == c.East && t.South == c.South);
                    Assert.AreEqual(expected[i], actual[j]);
                    checkedCount++;
                }
                Assert.AreEqual(400, checkedCount);
                for (int k = 0; k < 20; k++)
                {
                    double e = x == 0 ? 0.01 : -0.01, s = z == 0 ? 0.01 : -0.01;
                    Assert.AreEqual(FloorLight(e, z + k, all, expected), FloorLight(e, z + k, local, actual));
                    Assert.AreEqual(FloorLight(x + k, s, all, expected), FloorLight(x + k, s, local, actual));
                }
            }
        }

        [TestCase(8)]
        [TestCase(38)]
        [TestCase(39)]
        [TestCase(49)]
        public void OlderStandsHaveFewerLargerLiveTreesAndNoOverlappingTrunks(int seed)
        {
            int previousCount = int.MaxValue;
            double previousMean = 0;
            foreach (float age in new[] { 0f, 0.5f, 1f })
            {
                var pool = Forest((uint)seed, age);
                var results = Resolve(pool, 0.3f);
                var live = new List<Candidate>();
                double sum = 0;
                for (int i = 0; i < pool.Count; i++)
                {
                    if (results[i] != Outcome.Live) continue;
                    var c = pool[i];
                    foreach (var other in live)
                    {
                        double x = c.East - other.East, z = c.South - other.South;
                        double r = c.TrunkRadiusM + other.TrunkRadiusM;
                        if (x * x + z * z < r * r) Assert.Fail("Overlapping live trunks");
                    }
                    live.Add(c);
                    sum += c.TrunkRadiusM;
                }
                Assert.Greater(live.Count, 0);
                double mean = sum / live.Count;
                TestContext.WriteLine($"seed={seed} age={age} live={live.Count} meanRadius={mean:F4}");
                Assert.Less(live.Count, previousCount);
                Assert.Greater(mean, previousMean);
                previousCount = live.Count;
                previousMean = mean;
            }
        }

        [Test]
        public void OnlyLiveCanopyShadesTheFloor()
        {
            var pool = new[]
            {
                new Candidate(0, 0, SizeClass.Canopy, 1, 4, 0.2, 2),
                new Candidate(3, 0, SizeClass.Canopy, 2, 4, 0.2, 5),
                new Candidate(8, 0, SizeClass.Subcanopy, 3, 2, 0.1, 3)
            };
            var results = Resolve(pool, 1);
            Assert.AreEqual(0, FloorLight(0, 0, pool, results));
            Assert.AreEqual(0.25f, FloorLight(1, 0, pool, results));
            Assert.AreEqual(1, FloorLight(3, 0, pool, results));
            Assert.AreEqual(1, FloorLight(8, 0, pool, results));
        }

        [Test]
        public void DeadwoodFractionOnlyMarksLostCanopyAndDoesNotChangeSurvivors()
        {
            var pool = Forest(49, 1);
            var none = Resolve(pool, 0);
            var some = Resolve(pool, 0.25f);
            var full = Resolve(pool, 1);
            int lost = 0, marked = 0;
            var kinds = new HashSet<Outcome>();
            for (int i = 0; i < pool.Count; i++)
            {
                if (none[i] == Outcome.Live)
                {
                    Assert.AreEqual(Outcome.Live, some[i]);
                    Assert.AreEqual(Outcome.Live, full[i]);
                    continue;
                }
                lost++;
                Assert.AreEqual(Outcome.Removed, none[i]);
                kinds.Add(full[i]);
                if (some[i] == Outcome.Removed) continue;
                Assert.AreEqual(full[i], some[i]);
                marked++;
            }
            CollectionAssert.AreEquivalent(new[] { Outcome.Snag, Outcome.Fallen, Outcome.Stump }, kinds);
            Assert.That((double)marked / lost, Is.InRange(0.22, 0.28));
        }
    }
}
