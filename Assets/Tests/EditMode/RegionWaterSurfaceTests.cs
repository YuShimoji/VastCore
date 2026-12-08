using System;
using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    /// <summary>
    /// 地域探索のチャンクに載る湖と川の水面（RegionChunkWater / RegionWaterMesh）。seed 9 の湖岸と川の地点で、
    /// 水位・河床・チャンクの継ぎ目・面の向きを確かめる。画面に出た見え方は対象外。
    /// </summary>
    public class RegionWaterSurfaceTests
    {
        // seed 9 の湖（地図 70.56, 61.47）と川（地図 60.99, 68.41）。東・南の m。
        private const double LakeEast = 180625, LakeSouth = 157375;
        private const double RiverEast = 156125, RiverSouth = 175125;

        private static RegionData _region;
        private static RegionData Region()
        {
            if (_region == null) _region = RegionGenerator.Generate(new RegionSpec { Seed = 9 });
            return _region;
        }

        private static RegionChunkData Build(double east, double south, RegionChunkRing ring, bool water = true, int dx = 0)
        {
            var planner = new RegionChunkPlanner();
            RegionChunkId id = planner.ChunkAt(ring, east, south);
            bool before = RegionChunkBuilder.WaterChannels;
            RegionChunkBuilder.WaterChannels = water;
            try { return RegionChunkBuilder.Build(Region(), planner, new RegionChunkId(ring, id.X + dx, id.Z), false); }
            finally { RegionChunkBuilder.WaterChannels = before; }
        }

        [Test]
        public void Lake_LevelIsFlat_AndTheBedStaysBelowIt()
        {
            RegionChunkData chunk = Build(LakeEast, LakeSouth, RegionChunkRing.Near);
            RegionChunkWater water = chunk.Water;
            Assert.IsNotNull(water);
            float min = float.MaxValue, max = float.MinValue;
            int count = 0;
            for (int i = 0; i < water.Kind.Length; i++)
            {
                if (water.Kind[i] != RegionWaterKind.Lake) continue;
                count++;
                min = Math.Min(min, water.Level[i]);
                max = Math.Max(max, water.Level[i]);
                Assert.LessOrEqual(chunk.TerrainData.Height[i], water.Level[i], "湖底が水面より上");
            }
            Assert.Greater(count, 1000, "湖の地点に湖の水面が無い");
            Assert.Less(max - min, 0.01f, "湖の水位が平らでない");
        }

        [Test]
        public void River_BedNeverRisesAboveTheWater_AndFlowHasADirection()
        {
            RegionChunkData chunk = Build(RiverEast, RiverSouth, RegionChunkRing.Near);
            RegionChunkWater water = chunk.Water;
            Assert.IsNotNull(water);
            int count = 0;
            for (int i = 0; i < water.Kind.Length; i++)
            {
                if (water.Kind[i] != RegionWaterKind.River) continue;
                count++;
                Assert.LessOrEqual(chunk.TerrainData.Height[i], water.Level[i] + 0.01f, "河床が水面より上");
                float speed = (float)Math.Sqrt(water.FlowEast[i] * water.FlowEast[i] + water.FlowSouth[i] * water.FlowSouth[i]);
                Assert.Greater(speed, 0.1f, "川の流れの向きが無い");
                Assert.That(water.Rapid[i], Is.InRange(0f, 1f));
            }
            Assert.Greater(count, 200, "川の地点に川の水面が無い");
        }

        [Test]
        public void NeighbouringChunks_ShareHeightAndWaterLevelOnTheSeam()
        {
            foreach (var (east, south) in new[] { (LakeEast, LakeSouth), (RiverEast, RiverSouth) })
            {
                RegionChunkData left = Build(east, south, RegionChunkRing.Near);
                RegionChunkData right = Build(east, south, RegionChunkRing.Near, dx: 1);
                int m = left.Resolution;
                for (int z = 0; z < m; z++)
                {
                    int a = (m - 1) + z * m, b = z * m;
                    Assert.AreEqual(left.TerrainData.Height[a], right.TerrainData.Height[b], 0.001f, "継ぎ目の高さが合わない");
                    if (left.Water == null || right.Water == null) continue;
                    float la = left.Water.Level[a], lb = right.Water.Level[b];
                    if (float.IsNaN(la) || float.IsNaN(lb)) continue;
                    Assert.AreEqual(la, lb, 0.001f, "継ぎ目の水位が合わない");
                }
            }
        }

        [Test]
        public void WaterMesh_FacesUpInUnitySpace_AndLakeBlocksAreMerged()
        {
            RegionChunkData chunk = Build(LakeEast, LakeSouth, RegionChunkRing.Near);
            RegionWaterMesh mesh = RegionWaterMesh.Build(chunk, 0f);
            Assert.IsNotNull(mesh);
            int triangles = 0;
            foreach (RegionWaterMesh.Cell cell in mesh.Cells)
            {
                float[] p = cell.Positions;
                for (int t = 0; t < cell.Indices.Length; t += 3)
                {
                    // Unity は z = -南。面の向き cross(b - a, c - a) が上（+y）なら上から見える
                    int a = cell.Indices[t] * 3, b = cell.Indices[t + 1] * 3, c = cell.Indices[t + 2] * 3;
                    float abx = p[b] - p[a], abz = -(p[b + 2] - p[a + 2]);
                    float acx = p[c] - p[a], acz = -(p[c + 2] - p[a + 2]);
                    float ny = abz * acx - abx * acz;
                    Assert.Greater(ny, 0f, "水面の三角形が下を向いている");
                }
                triangles += cell.Indices.Length / 3;
            }
            int full = (chunk.Resolution - 1) * (chunk.Resolution - 1) * 2;
            Assert.Less(triangles, full / 4, "湖の内側がまとめられていない");
        }

        [Test]
        public void WaterOff_BuildsNoSurface()
        {
            Assert.IsNull(Build(LakeEast, LakeSouth, RegionChunkRing.Near, water: false).Water);
        }
    }
}
