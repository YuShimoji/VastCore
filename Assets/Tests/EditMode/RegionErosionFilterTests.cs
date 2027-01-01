using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    public class RegionErosionFilterTests
    {
        [Test]
        public void ErosionFilter_IsDeterministic_ZeroSeam_AndOutputsSediment()
        {
            var spec = new RegionSpec { Seed = 49, Resolution = 128, ErosionIterations = 8, SiteCount = 4 };
            RegionData region = RegionGenerator.Generate(spec);
            var planner = new RegionChunkPlanner();
            bool prevFilter = RegionChunkBuilder.ErosionFilter;
            float prevRelief = RegionChunkBuilder.ExtraRelief;
            try
            {
                RegionChunkBuilder.ExtraRelief = 1f;
                RegionChunkBuilder.ErosionFilter = true;

                RegionChunkData a = RegionChunkBuilder.Build(region, planner, new RegionChunkId(RegionChunkRing.Near, 10, 10), renderAlbedo: false);
                RegionChunkData b = RegionChunkBuilder.Build(region, planner, new RegionChunkId(RegionChunkRing.Near, 11, 10), renderAlbedo: false);
                int n = a.Resolution;
                for (int z = 0; z < n; z++)
                {
                    float ha = a.TerrainData.Height[(n - 1) + z * n];
                    float hb = b.TerrainData.Height[0 + z * n];
                    Assert.AreEqual(ha, hb, 1e-4f, $"Near seam mismatch at row {z}");
                }

                RegionErosionFilter.Evaluate(77312.0, 198400.0, 0.35f, -0.15f, 49u, out float d1, out float s1);
                RegionErosionFilter.Evaluate(77312.0, 198400.0, 0.35f, -0.15f, 49u, out float d2, out float s2);
                Assert.AreEqual(d1, d2, 1e-6f);
                Assert.AreEqual(s1, s2, 1e-6f);
                Assert.GreaterOrEqual(s1, 0f);
                Assert.LessOrEqual(s1, RegionSurfaceState.MaxDebrisMeters);
            }
            finally
            {
                RegionChunkBuilder.ErosionFilter = prevFilter;
                RegionChunkBuilder.ExtraRelief = prevRelief;
            }
        }
    }
}
