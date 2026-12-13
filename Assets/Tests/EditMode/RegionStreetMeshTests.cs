using System;
using System.Collections.Generic;
using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    /// <summary>
    /// 街路の立体の道路（R1）：断面の幅、交差点の板の閉じ、道路の高さの継ぎ目、地形の下げ方。
    /// 十字路（幅 10 m の 2 本が中心で交わる）と平らな地面（標高 10 m）で確かめる。
    /// </summary>
    [TestFixture]
    public class RegionStreetMeshTests
    {
        private const float Ground = 10f;
        private const float Half = 5f;
        private const double Origin = 1024.0; // チャンクの北西角
        private const float Size = 512f;
        private const float Cx = 1280f, Cy = 1280f; // 十字路の中心（チャンクの中央）

        private static RegionStreetNetwork Cross()
        {
            var streets = new List<(RegionPosition, RegionPosition, float)>
            {
                (new RegionPosition(Cx - 150f, Cy), new RegionPosition(Cx + 150f, Cy), 2f * Half),
                (new RegionPosition(Cx, Cy - 150f), new RegionPosition(Cx, Cy + 150f), 2f * Half),
            };
            return RegionStreetNetwork.Build(streets);
        }

        private static RegionStreetLevel Flat() =>
            new RegionStreetLevel(Origin - 48, Origin - 48, Origin + Size + 48, Origin + Size + 48, (x, y) => Ground);

        [Test]
        public void Cross_HasOneJunctionAndFourSpans()
        {
            RegionStreetNetwork net = Cross();
            Assert.AreEqual(5, net.NodeCount, "中心と 4 つの行き止まり");
            Assert.AreEqual(4, net.SpanCount);
            Assert.AreEqual(1, net.JunctionCount, "交差点の板は中心だけ");
        }

        [Test]
        public void Mesh_HasAllSurfacesAndStaysNearRoadLevel()
        {
            RegionStreetMeshData mesh = RegionStreetMesh.Build(Cross(), Flat(), Origin, Origin, Size);
            Assert.IsNotNull(mesh);
            Assert.Greater(mesh.TriangleCount, 0);
            foreach (RegionStreetSurface s in Enum.GetValues(typeof(RegionStreetSurface)))
                Assert.Greater(mesh.Indices[(int)s].Length, 0, "面 " + s);
            for (int v = 0; v < mesh.Positions.Length / 3; v++)
            {
                float h = mesh.Positions[v * 3 + 1];
                Assert.That(h, Is.InRange(Ground - 0.2f, Ground + 0.25f), "頂点 " + v + " の高さ");
            }
        }

        [Test]
        public void Section_CarriagewayAndFootpathHaveSpecifiedWidths()
        {
            RegionStreetMeshData mesh = RegionStreetMesh.Build(Cross(), Flat(), Origin, Origin, Size);
            // 東の腕の中ほど（交差点と端から離れた所）の頂点の、中心線からの横の距離
            float asphalt = LateralExtent(mesh, RegionStreetSurface.Asphalt);
            float footpath = LateralExtent(mesh, RegionStreetSurface.Footpath);
            float concrete = LateralExtent(mesh, RegionStreetSurface.Concrete);
            Assert.AreEqual(Half, asphalt, 0.02f, "車道の舗装は縁石の線まで（側溝のコンクリートはその外側 0.45 m の上に重ねる）");
            Assert.AreEqual(Half + RegionStreetNetwork.FootpathWidth, footpath, 0.02f, "歩道の外の縁");
            Assert.Less(concrete, Half + 0.2f, "縁石は縁石の線のすぐ外まで");

            // 縁石の上面は路面から 0.15 m 高い
            float kerbTop = float.MinValue, crown = float.MinValue;
            ForEachVertex(mesh, RegionStreetSurface.Footpath, (x, y, h) => { if (Math.Abs(y) < Half + 1f) kerbTop = Math.Max(kerbTop, h); });
            ForEachVertex(mesh, RegionStreetSurface.Asphalt, (x, y, h) => crown = Math.Max(crown, h));
            Assert.AreEqual(Ground + RegionStreetNetwork.KerbHeight, kerbTop, 0.03f);
            Assert.AreEqual(Ground + RegionStreetNetwork.CrossFall * Half, crown, 0.03f, "中央が高い横断勾配");
        }

        [Test]
        public void JunctionPlate_CoversTheCarriagewayWithoutHoles()
        {
            RegionStreetMeshData mesh = RegionStreetMesh.Build(Cross(), Flat(), Origin, Origin, Size);
            int[] asphalt = mesh.Indices[(int)RegionStreetSurface.Asphalt];
            int holes = 0, samples = 0;
            for (float a = -40f; a <= 40f; a += 0.75f)
            for (float b = -(Half - 0.6f); b <= Half - 0.6f; b += 0.75f)
            {
                samples += 2;
                if (!Covered(mesh, asphalt, Cx + a, Cy + b)) holes++;
                if (!Covered(mesh, asphalt, Cx + b, Cy + a)) holes++;
            }
            Assert.AreEqual(0, holes, "車道の標本 " + samples + " 点のうち舗装の無い所");
        }

        [Test]
        public void StreetLevel_IsTheSameFromNeighbouringWindows()
        {
            // 隣り合うチャンクが別々に作る道路の高さの格子が、共有する縁で 1 cm 未満で一致する
            Func<double, double, float> hills = (x, y) => (float)(40.0 + 12.0 * Math.Sin(x / 97.0) + 7.0 * Math.Cos(y / 61.0));
            var west = new RegionStreetLevel(Origin - 48, Origin - 48, Origin + Size + 48, Origin + Size + 48, hills);
            var east = new RegionStreetLevel(Origin + Size - 48, Origin - 48, Origin + 2 * Size + 48, Origin + Size + 48, hills);
            float worst = 0f;
            for (double y = Origin; y <= Origin + Size; y += 1.7)
                worst = Math.Max(worst, Math.Abs(west.At(Origin + Size, y) - east.At(Origin + Size, y)));
            Assert.Less(worst, 0.01f);
        }

        [Test]
        public void GroundAt_SinksUnderRoadAndBlendsBackOutside()
        {
            RegionStreetNetwork net = Cross();
            const float level = 20f, natural = 23f;
            Assert.IsTrue(net.GroundAt(Cx + 60f, Cy, level, natural, out float under));
            Assert.AreEqual(level - 0.08f, under, 1e-4f, "車道の下は路面より下");
            Assert.IsTrue(net.GroundAt(Cx + 60f, Cy + Half + 2.5f, level, natural, out float path));
            Assert.AreEqual(level + 0.1f, path, 1e-4f, "歩道の下は歩道の面より下");
            float far = Half + RegionStreetNetwork.FootpathWidth + RegionStreetNetwork.FlatBeyondFootpath + RegionStreetNetwork.BlendBeyondFlat + 1f;
            Assert.IsFalse(net.GroundAt(Cx + 60f, Cy + far, level, natural, out float outside));
            Assert.AreEqual(natural, outside);
            Assert.IsTrue(net.GroundAt(Cx + 60f, Cy + far - 4f, level, natural, out float blend));
            Assert.That(blend, Is.InRange(level + 0.1f, natural), "すり付けは歩道の面と自然の高さの間");
        }

        [Test]
        public void SurfaceAt_FollowsCrownKerbAndFootpath()
        {
            RegionStreetNetwork net = Cross();
            const float level = 20f;
            Assert.IsTrue(net.SurfaceAt(Cx + 60f, Cy, level, out float centre));
            Assert.AreEqual(level + RegionStreetNetwork.CrossFall * Half, centre, 0.005f, "車道の中央");
            Assert.IsTrue(net.SurfaceAt(Cx + 60f, Cy + Half + 1.5f, level, out float path));
            Assert.AreEqual(level + RegionStreetNetwork.KerbHeight, path, 0.02f, "歩道");
            Assert.IsTrue(net.SurfaceAt(Cx + 2f, Cy + 2f, level, out float plate), "交差点の板の中");
            Assert.AreEqual(level, plate, 0.12f);
            Assert.IsFalse(net.SurfaceAt(Cx + 60f, Cy + Half + RegionStreetNetwork.FootpathWidth + 1f, level, out _), "歩道の外");
        }

        [Test]
        public void Covers_StopsAtFootpathEdgePlusMarginAndAtDeadEnds()
        {
            RegionStreetNetwork net = Cross();
            float edge = Half + RegionStreetNetwork.FootpathWidth;
            Assert.IsTrue(net.Covers(Cx + 60f, Cy + edge - 0.1f, 0f), "歩道の内側");
            Assert.IsFalse(net.Covers(Cx + 60f, Cy + edge + 0.5f, 0f), "歩道の外");
            Assert.IsTrue(net.Covers(Cx + 60f, Cy + edge + 0.5f, 1.4f), "余白の内");
            Assert.IsFalse(net.Covers(Cx + 60f, Cy + edge + 1.6f, 1.4f), "余白の外");
            Assert.IsTrue(net.Covers(Cx + Half + 2f, Cy + Half + 2f, 0f), "交差点の隅の歩道");
            Assert.IsFalse(net.Covers(Cx + 150f + 3f, Cy, 0f), "行き止まりの先");
        }

        [Test]
        public void ResidentialEntrance_KeepsWalkingBandAndMatchesAtTheChunkEdge()
        {
            RegionData region = RegionGenerator.Generate(new RegionSpec { Seed = 9, ModernDevelopment = true });
            var planner = new RegionChunkPlanner();
            bool before = RegionChunkBuilder.StreetMeshes;
            try
            {
                RegionChunkBuilder.StreetMeshes = true;
                // この車寄せは敷地境界が北側、縁石が南側のチャンクにある。
                var north = RegionChunkBuilder.Build(region, planner, new RegionChunkId(RegionChunkRing.Near, 296, 341), false);
                var south = RegionChunkBuilder.Build(region, planner, new RegionChunkId(RegionChunkRing.Near, 296, 342), false);
                Assert.That(north.Streets, Is.Not.Null);
                Assert.That(south.Streets, Is.Not.Null);
                double east = 151837.03, southEdge = 175104;
                Assert.That(north.HeightAt(east, southEdge), Is.EqualTo(south.HeightAt(east, southEdge)).Within(0.004f));

                const double kerbX = 151837.03 - 0.082 * 5.05, kerbY = 175103.79 + 0.997 * 5.05;
                float Height(double along, double outward) => south.HeightAt(
                    kerbX + along * 0.997 + outward * 0.082,
                    kerbY + along * 0.082 - outward * 0.997);
                // 道路に縦断勾配があるため、それぞれ直近の側溝を基準に測る。
                float FromGutter(double along, double outward) => Height(along, outward) - Height(along, -0.25);
                Assert.That(FromGutter(2.9, 0.16) - FromGutter(0, 0.16), Is.InRange(0.09f, 0.15f), "車道側に切下げがある");
                Assert.That(FromGutter(0, 2) - FromGutter(2.9, 2), Is.EqualTo(0f).Within(0.02f), "敷地側の歩行帯は連続する");
            }
            finally
            {
                RegionChunkBuilder.StreetMeshes = before;
            }
        }

        // 東の腕の中ほど（x が中心から 50〜120 m）の頂点の、中心線からの横の距離の最大
        private static float LateralExtent(RegionStreetMeshData mesh, RegionStreetSurface surface)
        {
            float max = 0f;
            ForEachVertex(mesh, surface, (x, y, h) => max = Math.Max(max, Math.Abs(y)));
            return max;
        }

        private static void ForEachVertex(RegionStreetMeshData mesh, RegionStreetSurface surface, Action<float, float, float> visit)
        {
            foreach (int v in mesh.Indices[(int)surface])
            {
                float x = (float)(Origin + mesh.Positions[v * 3]) - Cx;
                float y = (float)(Origin + mesh.Positions[v * 3 + 2]) - Cy;
                if (x < 50f || x > 120f || Math.Abs(y) > 20f) continue;
                visit(x, y, mesh.Positions[v * 3 + 1]);
            }
        }

        private static bool Covered(RegionStreetMeshData mesh, int[] indices, float wx, float wy)
        {
            float px = (float)(wx - Origin), py = (float)(wy - Origin);
            float[] p = mesh.Positions;
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                int a = indices[t] * 3, b = indices[t + 1] * 3, c = indices[t + 2] * 3;
                float d1 = Side(px, py, p[a], p[a + 2], p[b], p[b + 2]);
                float d2 = Side(px, py, p[b], p[b + 2], p[c], p[c + 2]);
                float d3 = Side(px, py, p[c], p[c + 2], p[a], p[a + 2]);
                bool neg = d1 < -1e-5f || d2 < -1e-5f || d3 < -1e-5f;
                bool pos = d1 > 1e-5f || d2 > 1e-5f || d3 > 1e-5f;
                if (!(neg && pos)) return true;
            }
            return false;
        }

        private static float Side(float px, float py, float ax, float ay, float bx, float by) =>
            (px - bx) * (ay - by) - (ax - bx) * (py - by);
    }
}
