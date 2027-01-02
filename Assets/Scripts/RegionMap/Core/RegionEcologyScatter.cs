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
        public int ParentCellX, ParentCellZ;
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
        private readonly TerrainEditor.TerrainEditSession _local;
        private readonly bool _hasSurfaceEdits;
        internal RegionDetailGroundSampler ForSession(TerrainEditor.TerrainEditSession edit) =>
            new RegionDetailGroundSampler(_region,_slopeStep,edit);

        private RegionDetailGroundSampler(RegionData region,float step,TerrainEditor.TerrainEditSession edit)
            : this(region,step)
        {
            _local=edit;
            _hasSurfaceEdits=edit.Document.Commands.Exists(c=>c.Enabled &&
                (c.Kind==TerrainEditor.TerrainEditOperationKind.GeologicalLedge ||
                 c.Kind==TerrainEditor.TerrainEditOperationKind.Sculpt ||
                 c.Kind==TerrainEditor.TerrainEditOperationKind.SoilDebris));
        }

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

        internal float UneditedHeightAt(double eastM, double southM)
        {
            RegionChunkBuilder.WarpDetailPoint(eastM, southM, _coarseCell, _seed, out float qx, out float qy);
            return Math.Max(0f, Height(qx, qy, eastM, southM, applyEdit: false));
        }

        public float HeightAt(double eastM, double southM)
        {
            RegionChunkBuilder.WarpDetailPoint(eastM, southM, _coarseCell, _seed, out float qx, out float qy);
            return Math.Max(0f, Height(qx, qy, eastM, southM));
        }

        private float Height(float qx, float qy, double eastM, double southM, bool applyEdit = true)
        {
            float baseH = RegionChunkBuilder.SampleCoarseHeight(_region.Height, _coarse, qx, qy);
            bool local = _local != null;
            float h = RegionChunkBuilder.DetailHeight(baseH, _region.Height, _coarse, qx, qy, eastM, southM, _seed, _coarseCell,
                local || !applyEdit || RegionChunkBuilder.ActiveEditSession != null ? _region : null, applyEdit && !local);
            return applyEdit && _hasSurfaceEdits ? _local.ApplyOverlayHeight(eastM,southM,h) : h;
        }

        public bool TrySample(double eastM, double southM, out RegionGroundSample sample)
        {
            sample = default;
            RegionChunkBuilder.WarpDetailPoint(eastM, southM, _coarseCell, _seed, out float qx, out float qy);
            float baseH = RegionChunkBuilder.SampleCoarseHeight(_region.Height, _coarse, qx, qy);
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

            TerrainEditor.TerrainEditSession editOverlay = _local ?? RegionChunkBuilder.ActiveEditSession;
            if ((_local == null || _hasSurfaceEdits) && editOverlay != null &&
                editOverlay.TrySampleSurfaceAndVegetationMask(eastM, southM, out float expDelta, out float soilDelta, out _, out float vegMul))
            {
                if (expDelta >= 0.35f)
                {
                    biome = RegionBiome.Rock;
                    grass = 0f; // Match the exposed-rock biome and harvest exclusion.
                }
                else if (biome == RegionBiome.Rock && soilDelta >= 0.25f)
                {
                    biome = RegionBiome.Grassland;
                    grass = RegionBiomeSurface.BiomeVegetationFactor(biome, m, t);
                }
                // Local density is applied once to stable candidates after the ecology pass.
                grass = RegionNoise.Clamp01(grass * (_local==null ? vegMul : 1));
            }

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
    /// <item>上の層の個体の KeepOutM の内側には、下の層を置かない。固い物（<see cref="RegionEcologyScatter.IsSolid"/>）どうしは
    /// 足元の半径の和の内側に置かない。境の外の上の層も数えるため、層ごとに余白を広げて計算する。</item>
    /// <item>同じ層の中は、候補の順位で間引く硬い円（Matérn II、半径が変わるポアソン円盤の局所版）：固い物は半径を
    /// 0.45 × 間隔 ÷ √(その位置の目標の密度) とし、内側により小さい順位の候補があれば置かない。間引きで減る分、候補は
    /// 目標の約 2.8 倍を出す。近くの候補だけで決まるので矩形の切り方に依らない（DS-017 課題4）。</item>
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

    /// <summary>
    /// 近景の草の株が立つ位置。草を植える側（RegionHarvestView）と、株の隙間に草花を置く散布が同じ計算を使う。
    /// 位置は座標と地域の種だけで決まる。
    /// </summary>
    public static class RegionMeadow
    {
        /// <summary>1 m 四方あたりの株の候補。</summary>
        public const int RootsPerCell = 18;

        /// <summary>草むらの濃さ（0..1、2 m 前後の濃淡）。</summary>
        public static float Cover(float east, float south, float wet, float slope, uint seed)
        {
            float islands = RegionNoise.Fbm(east * .43f, south * .43f, 3, seed + 501);
            float gaps = RegionNoise.Fbm(east * 1.63f, south * 1.63f, 2, seed + 92);
            return RegionNoise.Clamp01(.48f + 1.22f * islands + .66f * gaps + .5f * (wet - .44f) - .4f * slope);
        }

        public static uint RootKey(uint seed, int j) => seed + (uint)j * 2729;
        public static float RootU(int x, int z, uint key) => RegionNoise.Hash01(x, z, key);
        public static float RootV(int x, int z, uint key) => RegionNoise.Hash01(x, z, key + 1);
        public static float RootBias(int x, int z, uint key) => RegionNoise.Hash01(x, z, key + 9);

        /// <summary>升の中央の濃さで残る株か。</summary>
        public static bool StandsInCell(float bias, float cellCover) => bias <= .58f + .42f * cellCover;

        /// <summary>株の位置の濃さで残る株か。bias が <see cref="AlwaysStands"/> 以下なら濃さに依らず立つ。</summary>
        public static bool StandsAt(float bias, float cover) => !(cover < .05f && bias > AlwaysStands);

        private const float AlwaysStands = .26f;

        /// <summary>
        /// 一番近い株までの距離（m、上限 1）。atMost 以下と分かった時点で打ち切り、atMost 以下の値を返す。
        /// </summary>
        public static double GapAt(double east, double south, float wet, float slope, uint seed, double atMost = 0.0)
        {
            double best = 1.0;
            int x0 = (int)Math.Floor(east), z0 = (int)Math.Floor(south);
            for (int c = 0; c < 9; c++)
            {
                // 自分の升から見る（打ち切りが早い）
                int x = x0 + (c + 1) % 3 - 1, z = z0 + (c / 3 + 1) % 3 - 1;
                float cell = -1f;
                for (int j = 0; j < RootsPerCell; j++)
                {
                    uint key = RootKey(seed, j);
                    double e = x + (double)RootU(x, z, key), de = e - east;
                    if (Math.Abs(de) >= best) continue;
                    double s = z + (double)RootV(x, z, key), ds = s - south;
                    double d = Math.Sqrt(de * de + ds * ds);
                    if (d >= best) continue;
                    float bias = RootBias(x, z, key);
                    if (bias > AlwaysStands)
                    {
                        if (cell < 0f) cell = Cover(x + .5f, z + .5f, wet, slope, seed);
                        if (!StandsInCell(bias, cell) || !StandsAt(bias, Cover((float)e, (float)s, wet, slope, seed))) continue;
                    }
                    best = d;
                    if (best <= atMost) return best;
                }
            }
            return best;
        }
    }

    public static class RegionEcologyScatter
    {
        /// <summary>GapM の層が、升の中で隙間を探す位置の数。</summary>
        private const int GapTries = 40;

        /// <summary>
        /// ストリーミングのチャンク1つ分。位置の判定は地域の細部関数（隣のチャンクと同じ値）、高さはチャンクのメッシュ、
        /// 舗装・水の除外はチャンクの格子で行う（街の舗装は地図の色から作るため、地域の関数には無い）。
        /// </summary>
        public static RegionEcologyInstance[] ForChunk(RegionChunkData chunk, RegionEcologyWorld world, TerrainEditor.TerrainEditSession edits=null)
        {
            if (chunk == null || world == null || chunk.TerrainData == null) return Array.Empty<RegionEcologyInstance>();
            RegionBiomeEcologyProfile profile = world.Profile;
            RegionChunkRing ring = chunk.Id.Ring;
            if (!profile.AnyLayerIn(ring)) return Array.Empty<RegionEcologyInstance>();
            RegionBiome surface = chunk.BiomeSurface != null ? chunk.BiomeSurface.Biome : chunk.PrimaryBiome;
            if (!profile.Covers(surface) && !profile.Covers(chunk.PrimaryBiome)) return Array.Empty<RegionEcologyInstance>();

            RegionEcologyInstance[] all = Build(world.Ground, profile, ring, chunk.MinEastM, chunk.MinSouthM,
                chunk.MinEastM + chunk.SizeMeters, chunk.MinSouthM + chunk.SizeMeters, world.Seed, edits);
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

        /// <summary>固い物（幹・枝張り・岩）。足元どうしを重ねない。草株・小石は重なってよい。</summary>
        public static bool IsSolid(RegionEcologyLayer layer)
        {
            switch (layer.Role)
            {
                case "tree": case "shrub": case "outcrop": case "deadwood": case "drift": case "boulder": return true;
                default: return false;
            }
        }

        /// <summary>足元の半径（m）：排除半径の半分、無い層は間隔の 1/4。大きさの倍率を掛ける。品質の盤の scatter.overlap もこの値で測る。</summary>
        public static double Footprint(RegionEcologyLayer layer, float scale)
        {
            double r = layer.KeepOutM > 0f ? 0.5 * layer.KeepOutM : 0.25 * layer.SpacingM;
            return r * Math.Max(0.1f, scale);
        }

        /// <summary>
        /// 同じ層の個体どうしの最小距離（m）。固い物は足元が重ならず、間隔の 0.4 倍は空ける（林の木は競合で間が開く）。
        /// 草株・小石など地面を覆う物は 0（重なってよく、間引かない）。
        /// </summary>
        public static double SelfSpacing(RegionEcologyLayer layer)
        {
            if (!IsSolid(layer)) return 0.0;
            double fp = Footprint(layer, Math.Max(layer.ScaleMin, layer.ScaleMax));
            return Math.Max(2.0 * fp, 0.4 * layer.SpacingM);
        }

        /// <summary>固い物の硬い円の半径の上限（m）。疎らな所でも間隔の 3 倍まで。</summary>
        public static double MaxSelfSpacing(RegionEcologyLayer layer)
        {
            return IsSolid(layer) ? Math.Max(SelfSpacing(layer), 3.0 * layer.SpacingM) : SelfSpacing(layer);
        }

        /// <summary>硬い円で減る分を補う候補の倍率（半径 0.45/√ρ の Matérn II と升ごとの上限で、作り替え前の木・低木の数に戻る値。2026-12-20 測定）。</summary>
        private const float CandidateBoost = 2.8f;

        /// <summary>上の層 upper の個体が、下の層 lower の候補を退ける最大の距離（m）。</summary>
        private static double ExclusionReach(RegionEcologyLayer upper, RegionEcologyLayer lower)
        {
            double r = upper.KeepOutM;
            if (IsSolid(upper) && IsSolid(lower))
                r = Math.Max(r, Footprint(upper, Math.Max(upper.ScaleMin, upper.ScaleMax)) + Footprint(lower, Math.Max(lower.ScaleMin, lower.ScaleMax)));
            return r;
        }

        private struct Candidate
        {
            public double East, South, Radius;
            public float Scale;
            public int Ix, Iz;
            public uint Seed, Rank;
        }

        private static long BucketKey(double e, double s, double size)
        {
            return ((long)(int)Math.Floor(e / size) << 32) ^ (uint)(int)Math.Floor(s / size);
        }

        // 候補 i と、2 つの半径の大きい方より近い候補のうちに、順位の小さい（同じなら位置の小さい）ものがあるか
        private static bool Dominated(List<Candidate> pool, Dictionary<long, List<int>> buckets, double bucket, int i)
        {
            Candidate a = pool[i];
            int bx = (int)Math.Floor(a.East / bucket), bz = (int)Math.Floor(a.South / bucket);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!buckets.TryGetValue(((long)(bx + dx) << 32) ^ (uint)(bz + dz), out var list)) continue;
                foreach (int k in list)
                {
                    if (k == i) continue;
                    Candidate b = pool[k];
                    double de = a.East - b.East, ds = a.South - b.South;
                    double r = Math.Max(a.Radius, b.Radius);
                    if (de * de + ds * ds >= r * r) continue;
                    if (b.Rank < a.Rank || (b.Rank == a.Rank && (b.South < a.South || (b.South == a.South && b.East < a.East)))) return true;
                }
            }
            return false;
        }

        private struct Parent
        {
            public double East, South;
            /// <summary>この位置の目標の密度（間隔の升あたりの個体数、密度×まだら×適性）。</summary>
            public float Target;
            public uint Rank;
            public int Ix, Iz;
        }

        public static RegionEcologyInstance[] Build(IRegionGroundSampler ground, RegionBiomeEcologyProfile profile,
            RegionChunkRing ring, double minEast, double minSouth, double maxEast, double maxSouth, uint worldSeed,
            TerrainEditor.TerrainEditSession edits=null)
        {
            var output=BuildLayers(ground,profile,ring,minEast,minSouth,maxEast,maxSouth,worldSeed,profile.Layers);
            if(edits==null) return output;
            // Recompute using the same world grid. Only the targeted layer inside the rectangle changes.
            foreach(var cmd in edits.Document.Commands)
            {
                if(!cmd.Enabled || cmd.Kind!=TerrainEditor.TerrainEditOperationKind.VegetationMask ||
                    cmd.RuleId!=profile.Id || cmd.GetStringParam("populationLayer","")=="") continue;
                var b=cmd.Bounds;
                if(b.MaxEastM<minEast || b.MinEastM>maxEast || b.MaxSouthM<minSouth || b.MinSouthM>maxSouth) continue;
                int index=profile.Layers.FindIndex(l=>l.Id==cmd.GetStringParam("populationLayer",""));
                if(index<0) continue;
                var layers=new List<RegionEcologyLayer>(profile.Layers);
                layers[index]=layers[index].CopyForEdit();
                TerrainEditor.TerrainEditSession.ApplyRule(layers[index],cmd);
                var revised=BuildLayers(ground,profile,ring,Math.Max(minEast,b.MinEastM),Math.Max(minSouth,b.MinSouthM),
                    Math.Min(maxEast,b.MaxEastM),Math.Min(maxSouth,b.MaxSouthM),worldSeed,layers);
                bool Inside(RegionEcologyInstance p)=>p.Layer==index && p.East>=b.MinEastM && p.East<b.MaxEastM &&
                    p.South>=b.MinSouthM && p.South<b.MaxSouthM;
                var merged=new List<RegionEcologyInstance>();
                foreach(var p in output) if(!Inside(p)) merged.Add(p);
                foreach(var p in revised) if(Inside(p)) merged.Add(p);
                output=merged.ToArray();
            }
            return output;
        }

        private static RegionEcologyInstance[] BuildLayers(IRegionGroundSampler ground, RegionBiomeEcologyProfile profile,
            RegionChunkRing ring, double minEast, double minSouth, double maxEast, double maxSouth, uint worldSeed,
            List<RegionEcologyLayer> layers)
        {
            if (ground == null) throw new ArgumentNullException("ground");
            if (profile == null) throw new ArgumentNullException("profile");
            int last = -1;
            for (int i = 0; i < layers.Count; i++)
                if (RegionBiomeEcologyProfile.InRing(layers[i], ring)) last = i;
            if (last < 0) return Array.Empty<RegionEcologyInstance>();

            // 層 k を求める範囲の余白：下の層 j の候補の範囲（j の余白＋j の硬い円）に、k が j を排除する距離を足したもの
            var margin = new double[last + 1];
            for (int k = last - 1; k >= 0; k--)
                for (int j = k + 1; j <= last; j++)
                    margin[k] = Math.Max(margin[k], margin[j] + layers[j].CapTileM + MaxSelfSpacing(layers[j]) + ExclusionReach(layers[k], layers[j]));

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
                double self = SelfSpacing(layer), selfMax = MaxSelfSpacing(layer);
                bool solid = IsSolid(layer);
                // 上限の升ごとに数えるため、求める範囲を升の境にそろえて広げる。候補はさらに硬い円の半径だけ広く取る
                // （境の外の候補も間引きの相手になる）
                double tile = Math.Max(1.0, layer.CapTileM);
                double tMinE = Math.Floor(reqMinE / tile) * tile, tMinS = Math.Floor(reqMinS / tile) * tile;
                double tMaxE = (Math.Floor(reqMaxE / tile) + 1) * tile, tMaxS = (Math.Floor(reqMaxS / tile) + 1) * tile;
                double poolMinE = tMinE - selfMax, poolMinS = tMinS - selfMax, poolMaxE = tMaxE + selfMax, poolMaxS = tMaxS + selfMax;
                var pool = new List<Candidate>();

                foreach (Parent parent in Parents(ground, profile, layer, layerSeed, worldSeed,
                             poolMinE - layer.ClusterRadiusM, poolMinS - layer.ClusterRadiusM,
                             poolMaxE + layer.ClusterRadiusM, poolMaxS + layer.ClusterRadiusM))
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
                        if (east < poolMinE || east >= poolMaxE || south < poolMinS || south >= poolMaxS) continue;
                        float target = parent.Target;
                        if (c > 0)
                        {
                            float suit = Suitability(ground, profile, layer, east, south, parent.Ix + c * 31, parent.Iz, layerSeed);
                            if (RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 2u) >= suit) continue;
                        }
                        float scale = RegionNoise.Lerp(layer.ScaleMin, layer.ScaleMax, RegionNoise.Hash01(parent.Ix, parent.Iz, childSeed + 4u));
                        if (exclusion.Blocks(east, south, solid, Footprint(layer, scale))) continue;
                        double hardCore = solid
                            ? Math.Min(selfMax, Math.Max(self, 0.45 * layer.SpacingM / Math.Sqrt(Math.Max(1e-4f, target))))
                            : self;
                        pool.Add(new Candidate { East = east, South = south, Scale = scale, Ix = parent.Ix, Iz = parent.Iz, Radius = hardCore,
                            Seed = childSeed, Rank = RegionNoise.Hash(parent.Ix, parent.Iz, childSeed + 8u) });
                    }
                }

                // 硬い円で間引く：半径 self の内側に順位の小さい候補があれば置かない
                var buckets = new Dictionary<long, List<int>>();
                double bucket = Math.Max(0.5, solid ? selfMax : self);
                for (int i = 0; i < pool.Count; i++)
                {
                    long key = BucketKey(pool[i].East, pool[i].South, bucket);
                    if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>();
                    list.Add(i);
                }
                // 間引いた後、上限の升ごとに順位の小さい順に、親の上限 × 群れの最大の数まで（作り替え前に取り得た数。
                // アセットが増えても描く数が変わらない）
                int finalCap = layer.CapPerTile * Math.Max(1, layer.ClusterMax);
                var kept = new Dictionary<long, List<int>>();
                for (int i = 0; i < pool.Count; i++)
                {
                    Candidate cand = pool[i];
                    if (cand.East < tMinE || cand.East >= tMaxE || cand.South < tMinS || cand.South >= tMaxS) continue;
                    if (self > 0.0 && Dominated(pool, buckets, bucket, i)) continue;
                    long key = BucketKey(cand.East, cand.South, tile);
                    if (!kept.TryGetValue(key, out var list)) kept[key] = list = new List<int>();
                    list.Add(i);
                }
                foreach (List<int> list in kept.Values)
                {
                    if (list.Count > finalCap)
                    {
                        list.Sort((x, y) => pool[x].Rank != pool[y].Rank ? pool[x].Rank.CompareTo(pool[y].Rank)
                            : (pool[x].South != pool[y].South ? pool[x].South.CompareTo(pool[y].South) : pool[x].East.CompareTo(pool[y].East)));
                        list.RemoveRange(finalCap, list.Count - finalCap);
                    }
                    foreach (int i in list)
                    {
                        Candidate cand = pool[i];
                        if (cand.East < reqMinE || cand.East >= reqMaxE || cand.South < reqMinS || cand.South >= reqMaxS) continue;
                        float tiltU = RegionNoise.Hash01(cand.Ix, cand.Iz, cand.Seed + 5u);
                        instances.Add(new RegionEcologyInstance
                        {
                            Layer = j,
                            East = cand.East,
                            South = cand.South,
                            Height = ground.HeightAt(cand.East, cand.South),
                            YawDeg = 360f * RegionNoise.Hash01(cand.Ix, cand.Iz, cand.Seed + 3u),
                            Scale = cand.Scale,
                            TiltDeg = layer.MaxTiltDeg * tiltU * tiltU,
                            TiltAzimuthDeg = 360f * RegionNoise.Hash01(cand.Ix, cand.Iz, cand.Seed + 6u),
                            ParentCellX = cand.Ix, ParentCellZ = cand.Iz,
                            VariantHash = RegionNoise.Hash(cand.Ix, cand.Iz, cand.Seed + 7u),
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
            RegionEcologyLayer layer, uint seed, uint worldSeed, double minE, double minS, double maxE, double maxS)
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
                    double east = (ix + RegionNoise.Hash01(ix, iz, seed)) * spacing;
                    double south = (iz + RegionNoise.Hash01(ix, iz, seed + 1u)) * spacing;
                    float u = RegionNoise.Hash01(ix, iz, seed + 2u);
                    if (layer.GapM > 0f)
                    {
                        if (u >= layer.Density * PatchFactor(layer, east, south, seed)) continue;
                        // 同じ升の中の隙間へ動かす。重い順に後回しにする：濃さ（隙間は薄い所に多い）→ 株までの距離 → 地形の高さ。
                        // ここでは平らな草原の値で比べ、選んだ1点だけ下で確かめ直す
                        bool found = false;
                        for (int k = 0; k < GapTries && !found; k++)
                        {
                            uint trySeed = unchecked(seed + 1009u * (uint)k);
                            east = (ix + RegionNoise.Hash01(ix, iz, trySeed)) * spacing;
                            south = (iz + RegionNoise.Hash01(ix, iz, trySeed + 1u)) * spacing;
                            found = RegionMeadow.Cover((float)east, (float)south, .45f, 0f, worldSeed) < .1f &&
                                RegionMeadow.GapAt(east, south, .45f, 0f, worldSeed, layer.GapM) > layer.GapM;
                        }
                        if (!found) continue;
                    }
                    if (Math.Floor(east / tile) != tx || Math.Floor(south / tile) != tz) continue;

                    float upper = layer.Density * PatchFactor(layer, east, south, seed);
                    // 固い物は硬い円で減る分、候補を多めに出す（u の判定に倍率を掛ける）
                    float boost = RegionEcologyScatter.IsSolid(layer) ? CandidateBoost : 1f;
                    if (u >= upper * boost) continue;
                    float suit = Suitability(ground, profile, layer, east, south, ix, iz, seed);
                    if (u >= upper * suit * boost) continue;
                    // 立つ所の湿りと傾きで確かめ直す（Moisture は 0.14〜0.60 を 0..1 に広げた値なので戻す）
                    if (layer.GapM > 0f && (!ground.TrySample(east, south, out RegionGroundSample at) ||
                        RegionMeadow.GapAt(east, south, .14f + .46f * at.Moisture, at.Slope, worldSeed, layer.GapM) <= layer.GapM)) continue;
                    // 目標の密度には群れの平均の数を掛ける（群れの子も硬い円で間引くので、親子で目標に届くよう半径を決める）
                    float meanCluster = 0.5f * (Math.Max(1, layer.ClusterMin) + Math.Max(1, layer.ClusterMax));
                    accepted.Add(new Parent { East = east, South = south, Ix = ix, Iz = iz, Target = upper * suit * meanCluster,
                        Rank = RegionNoise.Hash(ix, iz, seed + 3u) });
                }
                // 候補の上限は倍率の分だけ広げる（間引いた後にもう一度、元の上限で切る）
                int cap = RegionEcologyScatter.IsSolid(layer) ? (int)Math.Ceiling(layer.CapPerTile * CandidateBoost) : layer.CapPerTile;
                if (accepted.Count > cap)
                {
                    accepted.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank)
                        : (a.Iz != b.Iz ? a.Iz.CompareTo(b.Iz) : a.Ix.CompareTo(b.Ix)));
                    accepted.RemoveRange(cap, accepted.Count - cap);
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
            // 生物群はずらした位置で見て境を点描にし、傾き・高さ・湿り・草地の規則は立つ位置で見る（規則の外に立たない）
            if (!ground.TrySample(east, south, out RegionGroundSample s)) return 0f;
            if (profile.Biomes.Length > 0)
            {
                RegionBiome biome = s.Biome;
                if ((se != east || ss != south) && ground.TrySample(se, ss, out RegionGroundSample shifted)) biome = shifted.Biome;
                if (!profile.Covers(biome)) return 0f;
            }
            return layer.Grass.Evaluate(s.Grass) * layer.Moisture.Evaluate(s.Moisture) *
                   layer.Slope.Evaluate(s.Slope) * layer.Height.Evaluate(s.Height);
        }

        /// <summary>上の層の個体の排除円を引く格子。</summary>
        private sealed class ExclusionIndex
        {
            private readonly Dictionary<long, List<(double e, double s, double keep, double fp)>> _cells;
            private readonly double _cell;
            private static readonly ExclusionIndex None = new ExclusionIndex(null, 1.0);

            private ExclusionIndex(Dictionary<long, List<(double, double, double, double)>> cells, double cell)
            {
                _cells = cells;
                _cell = cell;
            }

            public static ExclusionIndex Build(List<RegionEcologyLayer> layers, List<RegionEcologyInstance>[] perLayer, int below)
            {
                // 上の層の個体は、KeepOutM（全部の下の層に）と、固い物なら足元の半径（固い下の層に、足元の和で）を持つ
                double cell = 0.0;
                for (int k = 0; k < below; k++)
                    if (perLayer[k] != null) cell = Math.Max(cell, ExclusionReach(layers[k], layers[below]));
                if (cell <= 0.0) return None;
                var cells = new Dictionary<long, List<(double, double, double, double)>>();
                for (int k = 0; k < below; k++)
                {
                    if (perLayer[k] == null) continue;
                    double keep = layers[k].KeepOutM;
                    bool solid = IsSolid(layers[k]);
                    if (keep <= 0.0 && !solid) continue;
                    foreach (RegionEcologyInstance inst in perLayer[k])
                    {
                        long key = Key((int)Math.Floor(inst.East / cell), (int)Math.Floor(inst.South / cell));
                        if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<(double, double, double, double)>();
                        list.Add((inst.East, inst.South, keep, solid ? Footprint(layers[k], inst.Scale) : -1.0));
                    }
                }
                return new ExclusionIndex(cells, cell);
            }

            /// <param name="solid">候補が固い物か。固い物どうしは足元の和の内側を退ける</param>
            /// <param name="footprint">候補の足元の半径（m）</param>
            public bool Blocks(double east, double south, bool solid, double footprint)
            {
                if (_cells == null) return false;
                // セルの一辺は最大の排除の距離なので、周囲1セルまで見れば足りる
                int cx = (int)Math.Floor(east / _cell), cz = (int)Math.Floor(south / _cell);
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_cells.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        double de = east - list[i].e, ds = south - list[i].s;
                        double r = list[i].keep;
                        if (solid && list[i].fp >= 0.0) r = Math.Max(r, list[i].fp + footprint);
                        if (de * de + ds * ds < r * r) return true;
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
