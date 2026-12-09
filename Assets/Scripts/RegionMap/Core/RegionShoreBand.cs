using System;
using System.Runtime.CompilerServices;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 湖と川の岸の「濡れの帯」を、チャンクの頂点ごとに求める（地表の第1段、2026-12-09）。
    /// 水の頂点は RegionChunkWater.Level が数で、陸の頂点は NaN。陸の頂点から <see cref="SearchCells"/> 格子以内の水の頂点を探し、
    /// 最も近いものまでの水平距離（m）と、その水面からの高さ（m）から、濡れ（0〜1）と岸への近さ（0〜1）を出す。
    /// 値は格子・標高・水位だけで決まるので、隣のチャンクと共有する辺でも同じになる（探す範囲がチャンクの外へ出る所を除く）。
    /// 海はチャンクに水位を持たないので対象外（海岸は RegionDuneBeach と海岸の地表が受け持つ）。
    /// </summary>
    public static class RegionShoreBand
    {
        /// <summary>水の頂点を探す半径（格子の数）。近景の約2 m 格子で約8 m。</summary>
        public const int SearchCells = 4;

        /// <summary>水平にこの距離（m）までは濡れが届く。</summary>
        public const float WetReachMeters = 6f;

        /// <summary>水面からこの高さ（m）まではしみ上がりで濡れきり、<see cref="DryHeightMeters"/> で乾く。</summary>
        public const float SoakHeightMeters = 0.12f;

        public const float DryHeightMeters = 1.1f;

        /// <summary>
        /// 頂点ごとの濡れ（x）と岸への近さ（y）。水の頂点は (1, 1)、近くに水が無い頂点は (0, 0)。
        /// height と water.Level は同じ n×n の並び（x + z * n）。
        /// </summary>
        public static void Compute(float[] height, RegionChunkWater water, int n, float cellMeters, float[] wet, float[] shore)
        {
            if (height == null) throw new ArgumentNullException(nameof(height));
            if (wet == null) throw new ArgumentNullException(nameof(wet));
            if (shore == null) throw new ArgumentNullException(nameof(shore));
            int count = n * n;
            if (height.Length < count || wet.Length < count || shore.Length < count)
                throw new ArgumentException("The arrays must hold n * n vertices.");

            Array.Clear(wet, 0, count);
            Array.Clear(shore, 0, count);
            if (water == null || !water.Any || water.Level == null || water.Resolution != n || cellMeters <= 0f) return;

            float[] level = water.Level;
            float reach = SearchCells * cellMeters;
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = x + z * n;
                    if (IsWater(height[i], level[i]))
                    {
                        wet[i] = 1f;
                        shore[i] = 1f;
                        continue;
                    }

                    float bestSq = float.MaxValue;
                    float bestLevel = float.NaN;
                    int z0 = Math.Max(0, z - SearchCells), z1 = Math.Min(n - 1, z + SearchCells);
                    int x0 = Math.Max(0, x - SearchCells), x1 = Math.Min(n - 1, x + SearchCells);
                    for (int qz = z0; qz <= z1; qz++)
                    {
                        int dz = qz - z;
                        for (int qx = x0; qx <= x1; qx++)
                        {
                            int j = qx + qz * n;
                            if (!IsWater(height[j], level[j])) continue;
                            int dx = qx - x;
                            float dSq = (dx * dx + dz * dz) * cellMeters * cellMeters;
                            // 同じ距離なら高い方の水面（岸の濡れを過小にしない）
                            if (dSq < bestSq || (dSq == bestSq && level[j] > bestLevel))
                            {
                                bestSq = dSq;
                                bestLevel = level[j];
                            }
                        }
                    }
                    if (float.IsNaN(bestLevel)) continue;

                    float distance = (float)Math.Sqrt(bestSq);
                    if (distance > reach) continue;
                    wet[i] = Wetness(distance, height[i] - bestLevel);
                    shore[i] = 1f - RegionNoise.Smooth(0f, reach, distance);
                }
            }
        }

        /// <summary>チャンクの頂点ごとの濡れ（Wet）と岸への近さ（Near）。</summary>
        public sealed class Values
        {
            public float[] Wet;
            public float[] Near;
        }

        private static readonly ConditionalWeakTable<RegionChunkData, Values> Cache = new ConditionalWeakTable<RegionChunkData, Values>();

        /// <summary>
        /// チャンクの濡れの帯を、最初に聞かれた時に1回だけ計算して持つ（チャンクが捨てられると一緒に消える）。
        /// 湖・川の無いチャンクは null。ワーカーから同時に呼んでよい。
        /// </summary>
        public static Values For(RegionChunkData chunk)
        {
            if (chunk == null || chunk.Water == null || !chunk.Water.Any || chunk.TerrainData?.Height == null) return null;
            return Cache.GetValue(chunk, c =>
            {
                int n = c.Resolution;
                var values = new Values { Wet = new float[n * n], Near = new float[n * n] };
                Compute(c.TerrainData.Height, c.Water, n, c.CellMeters, values.Wet, values.Near);
                return values;
            });
        }

        /// <summary>水の頂点か。水位があり、地面がその水面以下（2 cm の余裕）にある。</summary>
        public static bool IsWater(float height, float level) => !float.IsNaN(level) && height <= level + 0.02f;

        /// <summary>水面からの水平距離（m）と高さ（m）から、濡れ（0〜1）。岸の近くの低い所ほど濡れる。</summary>
        public static float Wetness(float distanceMeters, float aboveWaterMeters)
        {
            float near = 1f - RegionNoise.Smooth(0f, WetReachMeters, distanceMeters);
            float low = 1f - RegionNoise.Smooth(SoakHeightMeters, DryHeightMeters, aboveWaterMeters);
            return near * low;
        }
    }
}
