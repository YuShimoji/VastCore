using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>散布の判定に使う地面の値（1点）。</summary>
    public struct RegionGroundSample
    {
        public float Height;
        /// <summary>勾配（高さ / 水平距離）。</summary>
        public float Slope;
        public float Grass;
        public float Moisture;
        public float Subsoil;
        public RegionBiome Biome;
    }

    /// <summary>
    /// 散布関数が地面を読む口。ゲーム内は地域データの細部関数、環境パッケージは切り出した地形で実装する。
    /// 同じ世界座標に同じ値を返すこと（チャンクの境で散布がずれないため）。
    /// </summary>
    public interface IRegionGroundSampler
    {
        /// <summary>水・海・舗装など置けない所は false。</summary>
        bool TrySample(double eastM, double southM, out RegionGroundSample sample);
        float HeightAt(double eastM, double southM);
    }

    /// <summary>散布した1個体。位置は世界座標（m）。アセットは <see cref="RegionEcologyPools.TryPick"/> で選ぶ。</summary>
    public struct RegionEcologyInstance
    {
        public int Layer;
        public double East;
        public double South;
        public float Height;
        public float YawDeg;
        public float Scale;
        public float TiltDeg;
        public float TiltAzimuthDeg;
        public uint VariantHash;
    }

    /// <summary>
    /// 地域データ（広域）から、ストリーミングのチャンクと同じ細部の関数で任意の世界座標の地面を返す。
    /// チャンクの格子点では <see cref="RegionChunkBuilder"/> の値と一致し、格子の間は同じ関数の値になる。
    /// </summary>
    public sealed class RegionDetailGroundSampler : IRegionGroundSampler
    {
        private readonly RegionData _region;
        private readonly int _coarse;
        private readonly float _coarseCell;
        private readonly uint _seed;
        private readonly float _riverThreshold;
        private readonly float _slopeStep;

        /// <param name="slopeStepM">勾配を測る差分の間隔（近景のチャンクの格子 2 m に合わせる）。</param>
        public RegionDetailGroundSampler(RegionData region, float slopeStepM = 2f)
        {
            _region = region ?? throw new ArgumentNullException("region");
            _coarse = region.Resolution;
            _coarseCell = region.CellMeters;
            _seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            _riverThreshold = RegionGenerator.RiverThreshold(region);
            _slopeStep = Math.Max(0.5f, slopeStepM);
        }

        public float HeightAt(double eastM, double southM)
        {
            RegionChunkBuilder.WarpDetailPoint(eastM, southM, _coarseCell, _seed, out float qx, out float qy);
            return Math.Max(0f, Height(qx, qy, eastM, southM));
        }

        private float Height(float qx, float qy, double eastM, double southM)
        {
            int sx = Clamp((int)Math.Floor(qx + 0.5f), 0, _coarse - 1);
            int sy = Clamp((int)Math.Floor(qy + 0.5f), 0, _coarse - 1);
            float baseH = RegionChunkBuilder.SampleCoarseBilinear(_region.Height, _coarse, qx, qy);
            return RegionChunkBuilder.DetailHeight(baseH, _region.Height, _coarse, sx, sy, eastM, southM, _seed);
        }

        public bool TrySample(double eastM, double southM, out RegionGroundSample sample)
        {
            sample = default;
            RegionChunkBuilder.WarpDetailPoint(eastM, southM, _coarseCell, _seed, out float qx, out float qy);
            float baseH = RegionChunkBuilder.SampleCoarseBilinear(_region.Height, _coarse, qx, qy);
            if (baseH <= 0f) return false;
            if (RegionChunkBuilder.SampleCoarseBilinear(_region.LakeDepth, _coarse, qx, qy) > 0.05f) return false;
            float flow = RegionChunkBuilder.SampleCoarseBilinear(_region.Flow, _coarse, qx, qy);
            if (flow > _riverThreshold) return false;

            float height = Height(qx, qy, eastM, southM);
            if (height <= 1f) return false;
            float east = HeightAt(eastM + _slopeStep, southM);
            float south = HeightAt(eastM, southM + _slopeStep);
            float gx = (east - height) / _slopeStep;
            float gz = (south - height) / _slopeStep;
            float slope = (float)Math.Sqrt(gx * gx + gz * gz);

            float t = RegionChunkBuilder.SampleCoarseBilinear(_region.Temperature, _coarse, qx, qy);
            float m = RegionChunkBuilder.SampleCoarseBilinear(_region.Moisture, _coarse, qx, qy);
            RegionBiome biome = RegionGenerator.LandBiome(t, m, slope, height);
            float grass = RegionBiomeSurface.BiomeVegetationFactor(biome, m, t);

            sample.Height = height;
            sample.Slope = slope;
            sample.Biome = biome;
            sample.Grass = grass;
            sample.Moisture = RegionNoise.Clamp01((m - 0.14f) / 0.46f);
            sample.Subsoil = RegionNoise.Clamp01(1f - grass * 0.85f);
            return true;
        }

        private static int Clamp(int v, int low, int high)
        {
            return v < low ? low : (v > high ? high : v);
        }
    }

    /// <summary>
    /// バイオームの生態プロファイルから、矩形の中の個体を決める（ゲーム内のチャンクと環境パッケージで共通）。
    /// <list type="bullet">
    /// <item>位置は世界の格子と種だけで決まる。隣り合う2つの矩形の結果は、合わせた矩形の結果と一致する。</item>
    /// <item>上限は世界の格子（CapTileM 四方）ごとで、矩形の切り方に依らない。</item>
    /// <item>上の層の個体の KeepOutM の内側には、下の層を置かない。境の外の上の層も数えるため、層ごとに余白を広げて計算する。</item>
    /// <item>アセットの数は位置に影響しない（<see cref="RegionEcologyInstance.VariantHash"/> で後から選ぶ）。</item>
    /// </list>
    /// </summary>
    /// <summary>地域1つ分の散布の入力（プロファイル・地面・種）。ストリーミングのワーカーから共有して読む（不変）。</summary>
    public sealed class RegionEcologyWorld
    {
        public readonly RegionBiomeEcologyProfile Profile;
        public readonly IRegionGroundSampler Ground;
        public readonly uint Seed;

        public RegionEcologyWorld(RegionBiomeEcologyProfile profile, RegionData region)
        {
            Profile = profile ?? throw new ArgumentNullException("profile");
            if (region == null) throw new ArgumentNullException("region");
            Ground = new RegionDetailGroundSampler(region);
            Seed = (uint)region.Spec.Seed;
        }
    }

    public static class RegionEcologyScatter
    {
        /// <summary>
        /// ストリーミングのチャンク1つ分。位置の判定は地域の細部関数（隣のチャンクと同じ値）、高さはチャンクのメッシュ、
        /// 舗装・水の除外はチャンクの格子で行う（街の舗装は地図の色から作るため、地域の関数には無い）。
        /// </summary>
        public static RegionEcologyInstance[] ForChunk(RegionChunkData chunk, RegionEcologyWorld world)
        {
            if (chunk == null || world == null || chunk.TerrainData == null) return Array.Empty<RegionEcologyInstance>();
            RegionBiomeEcologyProfile profile = world.Profile;
            RegionChunkRing ring = chunk.Id.Ring;
            if (!profile.AnyLayerIn(ring)) return Array.Empty<RegionEcologyInstance>();
            RegionBiome surface = chunk.BiomeSurface != null ? chunk.BiomeSurface.Biome : chunk.PrimaryBiome;
            if (!profile.Covers(surface) && !profile.Covers(chunk.PrimaryBiome)) return Array.Empty<RegionEcologyInstance>();

            RegionEcologyInstance[] all = Build(world.Ground, profile, ring, chunk.MinEastM, chunk.MinSouthM,
                chunk.MinEastM + chunk.SizeMeters, chunk.MinSouthM + chunk.SizeMeters, world.Seed);
            RegionData data = chunk.TerrainData;
            int n = chunk.Resolution;
            var kept = new List<RegionEcologyInstance>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                RegionEcologyInstance inst = all[i];
                int ix = Math.Min(n - 1, Math.Max(0, (int)((inst.East - chunk.MinEastM) / chunk.CellMeters + .5)));
                int iz = Math.Min(n - 1, Math.Max(0, (int)((inst.South - chunk.MinSouthM) / chunk.CellMeters + .5)));
                int cell = ix + iz * n;
                if ((data.StructureCoverage?[cell] ?? 0f) > .04f || (data.WaterCoverage?[cell] ?? 0f) > .03f ||
                    (data.LakeDepth != null && data.LakeDepth[cell] > 0f))
                    continue;
                inst.Height = chunk.HeightAt(inst.East, inst.South);
                kept.Add(inst);
            }
            return kept.ToArray();
        }

        private struct Parent
        {
            public double East, South;
            public uint Rank;
            public int Ix, Iz;
        }

        public static RegionEcologyInstance[] Build(IRegionGroundSampler ground, RegionBiomeEcologyProfile profile,
            RegionChunkRing ring, double minEast, double minSouth, double maxEast, double maxSouth, uint worldSeed)
        {
            if (ground == null) throw new ArgumentNullException("ground");
            if (profile == null) throw new ArgumentNullException("profile");
            List<RegionEcologyLayer> layers = profile.Layers;
            int last = -1;
            for (int i = 0; i < layers.Count; i++)
                if (RegionBiomeEcologyProfile.InRing(layers[i], ring)) last = i;
            if (last < 0) return Array.Empty<RegionEcologyInstance>();

            // 層 j を求める範囲の余白：下の層の範囲に、層 j の排除半径を足したもの
            var margin = new double[last + 1];
            for (int j = last - 1; j >= 0; j--)
                margin[j] = margin[j + 1] + layers[j].KeepOutM;

            uint seed = unchecked(worldSeed * 2246822519u ^ profile.Seed * 3266489917u ^ 0x5bd1e995u);
            var perLayer = new List<RegionEcologyInstance>[last + 1];
            var output = new List<RegionEcologyInstance>();

            for (int j = 0; j <= last; j++)
            {
                RegionEcologyLayer layer = layers[j];
                double m = margin[j];
                double reqMinE = minEast - m, reqMinS = minSouth - m, reqMaxE = maxEast + m, reqMaxS = maxSouth + m;
                uint layerSeed = unchecked(seed + (uint)(j + 1) * 0x9E3779B9u);
                var instances = new List<RegionEcologyInstance>();
                ExclusionIndex exclusion = ExclusionIndex.Build(layers, perLayer, j);

                foreach (Parent parent in Parents(ground, profile, layer, layerSeed,
                             reqMinE - layer.ClusterRadiusM, reqMinS - layer.ClusterRadiusM,
                             reqMaxE + layer.ClusterRadiusM, reqMaxS + layer.ClusterRadiusM))
                {
                    int count = layer.ClusterMin + (int)(RegionNoise.Hash01(parent.Ix, parent.Iz, layerSeed + 17u) *
                        (layer.ClusterMax - layer.ClusterMin + 1));
                    if (count > layer.ClusterMax) count = layer.ClusterMax;
                    for (int c = 0; c < count; c++)
                    {
                        uint childSeed = unchecked(layerSeed + 101u + (uint)c * 7919u);
                        double east = parent.East, south = parent.South;
                        if (c > 0)
                        {
                            double angle = 2.0 * Math.PI * RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed);
                            double radius = layer.ClusterRadiusM * Math.Sqrt(RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 1u));
                            east += Math.Cos(angle) * radius;
                            south += Math.Sin(angle) * radius;
                        }
                        if (east < reqMinE || east >= reqMaxE || south < reqMinS || south >= reqMaxS) continue;
                        if (c > 0)
                        {
                            float suit = Suitability(ground, profile, layer, east, south, parent.Ix + c * 31, parent.Iz, layerSeed);
                            if (RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 2u) >= suit) continue;
                        }
                        if (exclusion.Blocks(east, south)) continue;

                        float tiltU = RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 5u);
                        instances.Add(new RegionEcologyInstance
                        {
                            Layer = j,
                            East = east,
                            South = south,
                            Height = ground.HeightAt(east, south),
                            YawDeg = 360f * RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 3u),
                            Scale = RegionNoise.Lerp(layer.ScaleMin, layer.ScaleMax, RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 4u)),
                            TiltDeg = layer.MaxTiltDeg * tiltU * tiltU,
                            TiltAzimuthDeg = 360f * RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 6u),
                            VariantHash = RegionNoise.Hash(parent.Ix, parent.Iz, childSeed + 7u),
                        });
                    }
                }
                perLayer[j] = instances;

                if (!RegionBiomeEcologyProfile.InRing(layer, ring)) continue;
                for (int i = 0; i < instances.Count; i++)
                {
                    RegionEcologyInstance inst = instances[i];
                    if (inst.East >= minEast && inst.East < maxEast && inst.South >= minSouth && inst.South < maxSouth)
                        output.Add(inst);
                }
            }
            return output.ToArray();
        }

        /// <summary>
        /// 範囲に掛かる上限の格子ごとに、受理された候補を順位の小さい順に CapPerTile まで返す。
        /// 上限は排除の前に掛ける（格子の中の結果が、上の層の計算範囲に依らないため）。
        /// </summary>
        private static IEnumerable<Parent> Parents(IRegionGroundSampler ground, RegionBiomeEcologyProfile profile,
            RegionEcologyLayer layer, uint seed, double minE, double minS, double maxE, double maxS)
        {
            if (layer.CapPerTile <= 0) yield break;
            double tile = layer.CapTileM;
            double spacing = layer.SpacingM;
            int tx0 = (int)Math.Floor(minE / tile), tx1 = (int)Math.Floor(maxE / tile);
            int tz0 = (int)Math.Floor(minS / tile), tz1 = (int)Math.Floor(maxS / tile);
            var accepted = new List<Parent>();

            for (int tz = tz0; tz <= tz1; tz++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                accepted.Clear();
                double tMinE = tx * tile, tMinS = tz * tile;
                int cx0 = (int)Math.Floor(tMinE / spacing) - 1, cx1 = (int)Math.Floor((tMinE + tile) / spacing);
                int cz0 = (int)Math.Floor(tMinS / spacing) - 1, cz1 = (int)Math.Floor((tMinS + tile) / spacing);
                for (int iz = cz0; iz <= cz1; iz++)
                for (int ix = cx0; ix <= cx1; ix++)
                {
                    double east = (ix + .1 + .8 * RegionNoise.Hash01(ix, iz, seed)) * spacing;
                    double south = (iz + .1 + .8 * RegionNoise.Hash01(ix, iz, seed + 1u)) * spacing;
                    if (Math.Floor(east / tile) != tx || Math.Floor(south / tile) != tz) continue;

                    float u = RegionNoise.Hash01(ix, iz, seed + 2u);
                    float upper = layer.Density * PatchFactor(layer, east, south, seed);
                    if (u >= upper) continue;
                    float suit = Suitability(ground, profile, layer, east, south, ix, iz, seed);
                    if (u >= upper * suit) continue;
                    accepted.Add(new Parent { East = east, South = south, Ix = ix, Iz = iz, Rank = RegionNoise.Hash(ix, iz, seed + 3u) });
                }
                if (accepted.Count > layer.CapPerTile)
                {
                    accepted.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank)
                        : (a.Iz != b.Iz ? a.Iz.CompareTo(b.Iz) : a.Ix.CompareTo(b.Ix)));
                    accepted.RemoveRange(layer.CapPerTile, accepted.Count - layer.CapPerTile);
                }
                for (int i = 0; i < accepted.Count; i++)
                {
                    Parent p = accepted[i];
                    if (p.East >= minE && p.East < maxE && p.South >= minS && p.South < maxS)
                        yield return p;
                }
            }
        }

        private static float PatchFactor(RegionEcologyLayer layer, double east, double south, uint seed)
        {
            if (layer.PatchContrast <= 0f) return 1f;
            float patch = RegionNoise.Fbm((float)(east / layer.PatchScaleM), (float)(south / layer.PatchScaleM), 2, seed + 11u);
            return RegionNoise.Lerp(1f, RegionNoise.Smooth(-.35f, .35f, patch), layer.PatchContrast);
        }

        /// <summary>地面の適性（0..1）。バイオーム境では判定の位置を EcotoneM までずらし、境を点描の漸移にする。</summary>
        private static float Suitability(IRegionGroundSampler ground, RegionBiomeEcologyProfile profile, RegionEcologyLayer layer,
            double east, double south, int ix, int iz, uint seed)
        {
            double se = east, ss = south;
            if (layer.EcotoneM > 0f)
            {
                double a = 2.0 * Math.PI * RegionNoise.Hash01(ix, iz, seed + 21u);
                double r = layer.EcotoneM * RegionNoise.Hash01(ix, iz, seed + 22u);
                se += Math.Cos(a) * r;
                ss += Math.Sin(a) * r;
            }
            if (!ground.TrySample(se, ss, out RegionGroundSample s)) return 0f;
            if (profile.Biomes.Length > 0 && !profile.Covers(s.Biome)) return 0f;
            return layer.Grass.Evaluate(s.Grass) * layer.Moisture.Evaluate(s.Moisture) *
                   layer.Slope.Evaluate(s.Slope) * layer.Height.Evaluate(s.Height);
        }

        /// <summary>上の層の個体の排除円を引く格子。</summary>
        private sealed class ExclusionIndex
        {
            private readonly Dictionary<long, List<(double e, double s, double r2)>> _cells;
            private readonly double _cell;
            private static readonly ExclusionIndex None = new ExclusionIndex(null, 1.0);

            private ExclusionIndex(Dictionary<long, List<(double, double, double)>> cells, double cell)
            {
                _cells = cells;
                _cell = cell;
            }

            public static ExclusionIndex Build(List<RegionEcologyLayer> layers, List<RegionEcologyInstance>[] perLayer, int below)
            {
                double cell = 0.0;
                for (int k = 0; k < below; k++) cell = Math.Max(cell, layers[k].KeepOutM);
                if (cell <= 0.0) return None;
                var cells = new Dictionary<long, List<(double, double, double)>>();
                for (int k = 0; k < below; k++)
                {
                    double r = layers[k].KeepOutM;
                    if (r <= 0.0 || perLayer[k] == null) continue;
                    foreach (RegionEcologyInstance inst in perLayer[k])
                    {
                        long key = Key((int)Math.Floor(inst.East / cell), (int)Math.Floor(inst.South / cell));
                        if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<(double, double, double)>();
                        list.Add((inst.East, inst.South, r * r));
                    }
                }
                return new ExclusionIndex(cells, cell);
            }

            public bool Blocks(double east, double south)
            {
                if (_cells == null) return false;
                // セルの一辺は最大の排除半径なので、周囲1セルまで見れば足りる
                int cx = (int)Math.Floor(east / _cell), cz = (int)Math.Floor(south / _cell);
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_cells.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        double de = east - list[i].e, ds = south - list[i].s;
                        if (de * de + ds * ds < list[i].r2) return true;
                    }
                }
                return false;
            }

            private static long Key(int x, int z)
            {
                return ((long)x << 32) ^ (uint)z;
            }
        }
    }
}
