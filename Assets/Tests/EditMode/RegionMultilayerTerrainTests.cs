using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.RegionMap.Tests
{
    /// <summary>
    /// VGS-026 地形C（多層地形）および地形D（局所節理岩盤メッシュ）の CPU 決定論・512 m 共有辺・無効化復帰・埋設検証。
    /// </summary>
    public sealed class RegionMultilayerTerrainTests
    {
        [Test]
        public void MultilayerAndLocalRock_AreDeterministic_AndZeroSeamOn512mBorder_AndRevertWhenOff()
        {
            bool prevErosion = RegionChunkBuilder.ErosionFilter;
            bool prevMulti = RegionChunkBuilder.MultilayerTerrain;
            bool prevRock = RegionChunkBuilder.LocalRockMesh;
            bool prevState = RegionSurfaceState.Enabled;
            float prevRelief = RegionChunkBuilder.ExtraRelief;
            try
            {
                var spec = new RegionSpec { Seed = 49, Resolution = 256, ModernDevelopment = true };
                RegionData region = RegionGenerator.Generate(spec);
                var planner = new RegionChunkPlanner();
                RegionChunkBuilder.ExtraRelief = 1f;

                // 1. 既定 OFF の基準高さ
                RegionChunkBuilder.ErosionFilter = false;
                RegionChunkBuilder.MultilayerTerrain = false;
                RegionChunkBuilder.LocalRockMesh = false;
                RegionSurfaceState.Enabled = false;
                RegionChunkId idA = planner.ChunkAt(RegionChunkRing.Near, 77312.0, 198400.0);
                RegionChunkData baseChunk = RegionChunkBuilder.Build(region, planner, idA, renderAlbedo: false);
                Assert.IsNull(baseChunk.LocalRockMesh, "既定OFFでは局所岩盤メッシュを生成しない");

                // 2. 地形D（C + 局所岩盤メッシュ）を有効化して2回生成し、完全一致を確認
                RegionChunkBuilder.ErosionFilter = true;
                RegionChunkBuilder.MultilayerTerrain = true;
                RegionChunkBuilder.LocalRockMesh = true;
                RegionSurfaceState.Enabled = true;

                RegionChunkData run1 = RegionChunkBuilder.Build(region, planner, idA, renderAlbedo: false);
                RegionChunkData run2 = RegionChunkBuilder.Build(region, planner, idA, renderAlbedo: false);

                Assert.AreEqual(run1.TerrainData.Height.Length, run2.TerrainData.Height.Length);
                for (int i = 0; i < run1.TerrainData.Height.Length; i++)
                {
                    Assert.AreEqual(run1.TerrainData.Height[i], run2.TerrainData.Height[i], "同条件再生成の高さが完全一致すること");
                    Assert.AreEqual(run1.TerrainData.Soil[i], run2.TerrainData.Soil[i], "同条件再生成の表土厚が完全一致すること");
                    Assert.AreEqual(run1.TerrainData.Debris[i], run2.TerrainData.Debris[i], "同条件再生成の崩積厚が完全一致すること");
                    Assert.AreEqual(run1.TerrainData.Exposure[i], run2.TerrainData.Exposure[i], "同条件再生成の露出が完全一致すること");
                }

                // 3. 512 m 共有辺（隣接チャンク）の高さ一致（境界差 <= 0.001 m）
                var idEast = new RegionChunkId(RegionChunkRing.Near, idA.X + 1, idA.Z);
                RegionChunkData eastChunk = RegionChunkBuilder.Build(region, planner, idEast, renderAlbedo: false);
                int n = run1.Resolution;
                float maxSeam = 0f;
                for (int y = 0; y < n; y++)
                {
                    float hLeft = run1.TerrainData.Height[(n - 1) + y * n];
                    float hRight = eastChunk.TerrainData.Height[0 + y * n];
                    float diff = System.Math.Abs(hLeft - hRight);
                    if (diff > maxSeam) maxSeam = diff;
                }
                Assert.LessOrEqual(maxSeam, 0.001f, "512 m 共有辺の高さ差が 1 mm 以下であること");

                // 4. 局所岩盤メッシュが生成された場合、全ブロックの埋設深さが >= 1.0 m で同条件一致
                if (run1.LocalRockMesh != null)
                {
                    Assert.IsNotNull(run2.LocalRockMesh);
                    Assert.AreEqual(run1.LocalRockMesh.BlockCount, run2.LocalRockMesh.BlockCount);
                    Assert.AreEqual(run1.LocalRockMesh.TriangleCount, run2.LocalRockMesh.TriangleCount);
                    Assert.GreaterOrEqual(run1.LocalRockMesh.MinEmbedDepthMeters, 1.0f, "局所岩盤メッシュの埋設深さ >= 1.0 m");
                }

                // 5. 無効化復帰（OFF に戻すと既定と完全一致）
                RegionChunkBuilder.ErosionFilter = false;
                RegionChunkBuilder.MultilayerTerrain = false;
                RegionChunkBuilder.LocalRockMesh = false;
                RegionSurfaceState.Enabled = false;
                RegionChunkData reverted = RegionChunkBuilder.Build(region, planner, idA, renderAlbedo: false);
                Assert.IsNull(reverted.LocalRockMesh);
                for (int i = 0; i < baseChunk.TerrainData.Height.Length; i++)
                    Assert.AreEqual(baseChunk.TerrainData.Height[i], reverted.TerrainData.Height[i], "無効化復帰で既定高さへ完全一致すること");
            }
            finally
            {
                RegionChunkBuilder.ErosionFilter = prevErosion;
                RegionChunkBuilder.MultilayerTerrain = prevMulti;
                RegionChunkBuilder.LocalRockMesh = prevRock;
                RegionSurfaceState.Enabled = prevState;
                RegionChunkBuilder.ExtraRelief = prevRelief;
            }
        }
    }
}
