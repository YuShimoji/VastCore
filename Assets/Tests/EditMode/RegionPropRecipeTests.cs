using System;
using System.Numerics;
using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    public class RegionPropRecipeTests
    {
        private const string Tree = @"{
            ""schemaVersion"":1, ""id"":""sample"", ""family"":""tree"", ""catalogId"":""nat_alpine_conifer"",
            ""seed"":1200, ""variants"":4, ""params"":{""heightM"":[6,9],""crownShape"":""cone""},
            ""deform"":{OPS}, ""lods"":[{""maxM"":60},{""maxM"":250,""leafKeep"":0.3,""leafScale"":1.8}],
            ""sources"":[""https://example.org/tree""]}";
        private const string Ops = @"""noise"":0.1,""wind"":0.1,""lean"":[0,0.15],""sag"":0.2,""bend"":0.4,""twist"":0.3,""taper"":0.2";
        private static readonly string Grass = Tree.Replace("nat_alpine_conifer", "nat_grass_tussock")
            .Replace(@"""tree""", @"""grass""").Replace(@"""crownShape"":""cone""", @"""tillers"":6");
        private static readonly Vector3 Size = new Vector3(4, 8, 2);
        private RegionPropCatalog _catalog;

        [OneTimeSetUp]
        public void LoadCatalog() => _catalog = RegionPropCatalog.LoadDefault();

        private RegionPropRecipe Read(string operations, string template = Tree) =>
            RegionPropRecipe.Parse(template.Replace("OPS", operations), _catalog);

        private static RegionPropDeform Field(RegionPropRecipe.Variant variant) =>
            new RegionPropDeform(variant, Vector3.Zero, Size);

        [Test]
        public void SameSeedAndVariant_ReproduceValuesPositionsAndNormals()
        {
            var first = Read(Ops);
            var a = first.Resolve(2);
            var b = Read(Ops).Resolve(2);
            Assert.AreEqual(a.Parameters["heightM"], b.Parameters["heightM"]);
            Assert.AreNotEqual(a.Parameters["heightM"], first.Resolve(1).Parameters["heightM"]);
            Assert.AreEqual("cone", a.CrownShape);
            Assert.AreEqual(1.8, first.Lods[1].LeafScale);
            var p = new[] { new Vector3(1, 4, 0) };
            var q = (Vector3[])p.Clone();
            var n = new[] { Vector3.UnitX };
            var m = (Vector3[])n.Clone();
            Field(a).Apply(p, n);
            Field(b).Apply(q, m);
            CollectionAssert.AreEqual(p, q);
            CollectionAssert.AreEqual(n, m);
            Assert.AreNotEqual(Vector3.UnitX, n[0]);
            Assert.That(n[0].Length(), Is.EqualTo(1).Within(1e-6));
        }

        [Test]
        public void AddingArguments_DoesNotShiftOtherSamples()
        {
            var a = Read(Ops);
            var b = Read(@"""groundFit"":[0,0.3]," + Ops,
                Tree.Replace(@"""heightM""", @"""leafSizeM"":[0.1,0.2],""heightM"""));
            for (int i = 0; i < a.Variants; i++)
            {
                Assert.AreEqual(a.Resolve(i).Parameters["heightM"], b.Resolve(i).Parameters["heightM"]);
                Assert.AreEqual(a.Resolve(i).Amount("lean"), b.Resolve(i).Amount("lean"));
            }
        }

        [Test]
        public void ZeroAmounts_PreserveEveryBitIncludingUnnormalisedNormals()
        {
            var p = new[] { new Vector3(-0f, 3.12345f, -2) };
            var n = new[] { new Vector3(0, -0f, 4) };
            var before = (p[0], n[0]);
            Field(Read(@"""taper"":0,""wind"":[0,0],""wear"":0").Resolve(0)).Apply(p, n);
            Assert.AreEqual(before, (p[0], n[0]));
            CollectionAssert.AreEqual(BitConverter.GetBytes(before.Item1.X), BitConverter.GetBytes(p[0].X));
            CollectionAssert.AreEqual(BitConverter.GetBytes(before.Item2.Y), BitConverter.GetBytes(n[0].Y));
        }

        [Test]
        public void RejectsOutOfClassRangesUnknownKeysAndInvalidRecipesAtLoad()
        {
            foreach (var ops in new[] { @"""lean"":[0,0.600000001]", @"""wear"":0.01", @"""wind"":-0.1",
                @"""twist"":[0.2,0.1]", @"""stretch"":0", @"""wind"":""0.1""" })
                Assert.Throws<FormatException>(() => Read(ops), ops);
            foreach (var invalid in new[] { Tree.Replace("heightM", "tillers"), Tree.Replace("[6,9]", "[9,6]"),
                Tree.Replace("cone", "unknown"), Tree.Replace("https://example.org/tree", ""),
                Tree.Replace(@"""sources"":[""https://example.org/tree""]", @"""sources"":[]"),
                Tree.Substring(0, Tree.LastIndexOf(',')) + "}" })
                Assert.Throws<FormatException>(() => Read("", invalid), invalid);
        }

        [Test]
        public void TwoLods_InterpolatedOutlineStaysWithinOnePercentOfHeight()
        {
            var field = Field(Read(Ops).Resolve(2));
            Vector3[] Edge(int segments, int side)
            {
                var points = new Vector3[segments + 1];
                var normals = new Vector3[points.Length];
                for (int i = 0; i <= segments; i++)
                {
                    points[i] = new Vector3(side, Size.Y * i / segments, 0);
                    normals[i] = Vector3.UnitX * side;
                }
                field.Apply(points, normals);
                return points;
            }
            foreach (int side in new[] { -1, 1 })
            {
                var fine = Edge(64, side);
                var coarse = Edge(16, side);
                Assert.Greater(Math.Abs(fine[64].X - side), 0.5);
                for (int i = 0; i <= 64; i++)
                {
                    int j = Math.Min(i / 4, 15);
                    var sample = Vector3.Lerp(coarse[j], coarse[j + 1], (i - 4 * j) / 4f);
                    Assert.LessOrEqual(Vector3.Distance(fine[i], sample), Size.Y * 0.01f);
                }
            }
        }

        [Test]
        public void OldCatalog_DefaultsToCandidateAndNoDeformation()
        {
            var old = RegionPropCatalog.Parse(@"{""props"":[{""id"":""old""}]}").GetProp("old");
            Assert.AreEqual("candidate", old.Lifecycle);
            Assert.AreEqual("none", old.DeformClass);
            var current = _catalog.GetProp("nat_alpine_conifer");
            Assert.AreEqual("tree", current.DeformClass);
            Assert.AreEqual("accepted", current.Lifecycle);
        }

        [Test]
        public void PortableVector_Seed1200_Variant2_YUpMetres()
        {
            var v = Read(Ops).Resolve(2);
            Assert.AreEqual(2711472203u, RegionPropRecipe.Hash(1200, 2, "heightM"));
            Assert.AreEqual(1611355111u, RegionPropRecipe.Hash(1200, 2, "lean"));
            Assert.AreEqual(823635170u, RegionPropRecipe.Hash(1200, 2, "noisePhase"));
            Assert.That(v.Parameters["heightM"], Is.EqualTo(7.893941454822198).Within(1e-12));
            Assert.That(v.Amount("lean"), Is.EqualTo(0.056275927147362376).Within(1e-12));
            var p = new[] { new Vector3(0.5f, 6, -0.25f) };
            Field(v).Apply(p, new[] { Vector3.UnitX });
            Assert.Less(Vector3.Distance(p[0], new Vector3(1.3397639f, 5.7609875f, -0.3798669f)), 1e-6f);
        }

        private RegionPropDeform RockNoise(int variant) =>
            Field(Read(@"""noise"":0.6", Tree.Replace("nat_alpine_conifer", "nat_stratified_slab")).Resolve(variant));

        [Test]
        public void Noise_VectorLengthIsBoundedAtCornersAndInsideCells()
        {
            const float limit = 0.08f * 0.6f * 8;
            var samples = new Vector3[17 * 17 * 17];
            int index = 0;
            for (int x = -8; x <= 8; x++)
            for (int y = 0; y <= 16; y++)
            for (int z = -8; z <= 8; z++)
                samples[index++] = new Vector3(x, y, z) * 0.5f;
            for (int variant = 0; variant < 4; variant++)
            {
                var points = (Vector3[])samples.Clone();
                RockNoise(variant).Apply(points, new Vector3[points.Length]);
                float max = 0;
                for (int i = 0; i < points.Length; i++)
                    max = Math.Max(max, Vector3.Distance(points[i], samples[i]));
                Assert.LessOrEqual(max, limit);
            }
        }

        [Test]
        public void Noise_DisplacementsSpanThreeAxesAndIgnoreVertexOrder()
        {
            var field = RockNoise(2);
            var p = new[] { Vector3.Zero, new Vector3(1, 3, -1), new Vector3(-2, 6, 1) };
            var q = new[] { p[2], p[0], p[1] };
            var original = (Vector3[])p.Clone();
            field.Apply(p, new Vector3[3]);
            field.Apply(q, new Vector3[3]);
            CollectionAssert.AreEqual(new[] { p[2], p[0], p[1] }, q);
            // A nonzero scalar triple product excludes a shared direction or plane.
            float volume = Vector3.Dot(p[0] - original[0],
                Vector3.Cross(p[1] - original[1], p[2] - original[2]));
            Assert.Greater(Math.Abs(volume), 1e-6f);
            var other = new[] { original[0] };
            RockNoise(1).Apply(other, new Vector3[1]);
            Assert.AreNotEqual(p[0], other[0]);
        }

        [Test]
        public void Noise_PositionSlopeAndNormalAreContinuousAcrossGridFaces()
        {
            var field = RockNoise(2);
            const float step = 1f / 1024;
            var normal = Vector3.Normalize(new Vector3(1, 2, 3));
            foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            foreach (int face in new[] { -4, -2, -1, 0, 1, 2, 4 })
            {
                // With L=8, cell widths are 4, 2 and 1. Keep the other coordinates off-grid.
                var centre = new Vector3(-0.375f, 1.25f, 0.625f);
                centre += axis * (face - Vector3.Dot(centre, axis));
                var p = new[] { centre - axis * step, centre, centre + axis * step };
                var n = new[] { normal, normal, normal };
                field.Apply(p, n);
                Assert.Less(Vector3.Distance(p[0], p[2]), 3 * step);
                var left = (p[1] - p[0]) / step;
                var right = (p[2] - p[1]) / step;
                Assert.Less(Vector3.Distance(left, right), 0.002f);
                Assert.Less(Vector3.Distance(n[0], n[2]), 0.002f);
            }
        }

        [Test]
        public void WindNormalsFollowLocalSlope()
        {
            var p = new[] { new Vector3(0, 4, 0) };
            var n = new[] { Vector3.UnitX };
            Field(Read(@"""wind"":1").Resolve(0)).Apply(p, n);
            Assert.That(p[0].X, Is.EqualTo(0.7).Within(1e-6));
            Assert.Less(Vector3.Distance(n[0], Vector3.Normalize(new Vector3(1, -0.35f, 0))), 1e-5f);
        }

        [Test]
        public void GrassTipUsesArcAndMidspanUsesHorizontalWidth()
        {
            var p = new[] { new Vector3(0, 8, 0) };
            var n = new[] { Vector3.UnitY };
            Field(Read(@"""bend"":1", Grass).Resolve(0)).Apply(p, n);
            double radius = 8 / (Math.PI / 4);
            Assert.That(p[0].X, Is.EqualTo(radius * (1 - Math.Sqrt(0.5))).Within(1e-6));
            Assert.That(p[0].Y, Is.EqualTo(radius * Math.Sqrt(0.5)).Within(1e-6));
            Assert.Less(Vector3.Distance(n[0], Vector3.Normalize(new Vector3(1, 1, 0))), 1e-5f);

            p = new[] { new Vector3(0, 4, 0), new Vector3(2, 4, 0) };
            Field(Read(@"""sag"":0.5", Grass).Resolve(0)).Apply(p, new[] { Vector3.UnitY, Vector3.UnitY });
            Assert.That(p[0].Y, Is.EqualTo(3.7).Within(1e-6));
            Assert.AreEqual(4, p[1].Y);
        }

        [Test]
        public void WearInsetsCornersAndGroundFitFadesByThirtyPercent()
        {
            var rock = Tree.Replace("nat_alpine_conifer", "nat_stratified_slab");
            var corner = new Vector3(2, 8, 1);
            var p = new[] { corner, Vector3.Zero };
            Field(Read(@"""wear"":1", rock).Resolve(0)).Apply(p, new[] { Vector3.UnitX, Vector3.UnitY });
            Assert.That(Vector3.Distance(p[0], corner), Is.EqualTo(0.12).Within(1e-6));
            Assert.AreEqual(Vector3.Zero, p[1]);
            var field = new RegionPropDeform(Read(@"""groundFit"":1", Grass).Resolve(0),
                Vector3.Zero, Size, new Vector3(0.5f, 0, 1));
            p = new[] { Vector3.UnitX, new Vector3(1, 1.2f, 0), new Vector3(1, 2.4f, 0) };
            field.Apply(p, new[] { Vector3.UnitY, Vector3.UnitY, Vector3.UnitY });
            Assert.AreEqual(1.5f, p[0].Y);
            Assert.That(p[1].Y, Is.EqualTo(1.95).Within(1e-6));
            Assert.AreEqual(2.4f, p[2].Y);
        }
    }
}
