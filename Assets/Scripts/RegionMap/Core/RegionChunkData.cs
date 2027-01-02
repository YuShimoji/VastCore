using System;
using System.Threading.Tasks;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Vastcore.Tests.EditMode")]
#endif

namespace Vastcore.RegionMap
{
    /// <summary>
    /// ランタイムストリーミング用の単一チャンクデータ（CPU 影ベイク省略・シームレス境界・エッジスカート付き）。
    /// 座標はチャンク北西角基準のローカルメートル座標（X 東、Y 上、Z 南）。UnityEngine 非依存。
    /// </summary>
    public sealed class RegionChunkData
    {
        public RegionChunkId Id;
        public RegionChunkRingSpec Spec;
        public double MinEastM;
        public double MinSouthM;
        public float SizeMeters;
        public float CellMeters;
        public int Resolution;

        public RegionData TerrainData;
        public RegionBiome PrimaryBiome;
        public RegionBiomeSurfaceProfile BiomeSurface;
        public RegionLookPart MeshPart;
        public byte[] AlbedoPixels;
        public int AlbedoSize;
        /// <summary>近景だけ：地図に描いた街の建物の箱と樹木の位置。街の無いチャンクは null。</summary>
        public RegionTownMesh Town;
        /// <summary>中景だけ：建物の箱を 512 m の区画ごとに分けたもの（近景のチャンクが来た区画は隠す）。</summary>
        public RegionTownMesh[] TownCells;
        /// <summary>湖と川の水面（頂点ごと）。水の無いチャンク、または水路を切った時は null。</summary>
        public RegionChunkWater Water;
        /// <summary>近景だけ：街路の車道・縁石・歩道・標示のメッシュ（チャンクの北西角からの m）。街路の無いチャンクは null。</summary>
        public RegionStreetMeshData Streets;
        /// <summary>VGS-026 地形D（既定OFF）：露出した硬い岩盤にのみ節理方向で生成する局所岩盤メッシュ。</summary>
        public RegionLocalRockMeshData LocalRockMesh;
        // 路面の上面の高さを HeightAt が返すため（車・建物の足元・接地。地形は車道の下 8 cm に下げてある）
        internal RegionStreetNetwork StreetNetwork;
        internal RegionStreetLevel StreetLevel;
        internal RegionStreetEntrances StreetEntrances;

        /// <summary>チャンク内の任意絶対座標における地面標高（m、海は 0）。</summary>
        public float HeightAt(double eastM, double southM)
        {
            if (TerrainData == null) return 0f;
            float x = (float)Math.Clamp(eastM - MinEastM, 0.0, SizeMeters);
            float z = (float)Math.Clamp(southM - MinSouthM, 0.0, SizeMeters);
            float gx = x / CellMeters;
            float gz = z / CellMeters;
            int i = Math.Min(Resolution - 2, (int)gx);
            int j = Math.Min(Resolution - 2, (int)gz);
            float ground = MeshPart != null && MeshPart.TryGridHeight(x, z, i + j * (Resolution - 1), out float height)
                ? height
                : Math.Max(0f, SampleBilinear(TerrainData.Height, Resolution, gx, gz));
            if (StreetNetwork != null && StreetNetwork.SurfaceAt((float)(MinEastM + x), (float)(MinSouthM + z),
                    StreetLevel.At(MinEastM + x, MinSouthM + z), StreetEntrances, out float surface) && surface > ground)
                return surface;
            return ground;
        }

        /// <summary>チャンク内の任意絶対座標における地表勾配（高さ/水平距離）。</summary>
        public float SlopeAt(double eastM, double southM)
        {
            if (TerrainData == null) return 0f;
            float step = Math.Max(1f, CellMeters);
            double left = Math.Max(MinEastM, eastM - step), right = Math.Min(MinEastM + SizeMeters, eastM + step);
            double north = Math.Max(MinSouthM, southM - step), south = Math.Min(MinSouthM + SizeMeters, southM + step);
            float dx = (HeightAt(right, southM) - HeightAt(left, southM)) / (float)(right - left);
            float dz = (HeightAt(eastM, south) - HeightAt(eastM, north)) / (float)(south - north);
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        public bool Contains(double eastM, double southM)
        {
            return eastM >= MinEastM && eastM <= MinEastM + SizeMeters &&
                   southM >= MinSouthM && southM <= MinSouthM + SizeMeters;
        }

        internal static float SampleBilinear(float[] values, int n, float x, float y)
        {
            if (x < 0f) x = 0f; else if (x > n - 1) x = n - 1;
            if (y < 0f) y = 0f; else if (y > n - 1) y = n - 1;
            int x0 = (int)x;
            int y0 = (int)y;
            if (x0 > n - 2) x0 = n - 2;
            if (y0 > n - 2) y0 = n - 2;
            float fx = x - x0;
            float fy = y - y0;
            int i = x0 + y0 * n;
            float top = values[i] + (values[i + 1] - values[i]) * fx;
            float bottom = values[i + n] + (values[i + n + 1] - values[i + n]) * fx;
            return top + (bottom - top) * fy;
        }
    }

    /// <summary>
    /// ランタイム向け高速チャンクビルダー。
    /// 重い CPU BakeSun / BakeSky と谷刻み（GullyPasses）を省略し、隣接チャンクとの共有辺で
    /// 同一ワールド座標サンプルを行うことでシーム（割れ）を防ぐ。
    /// </summary>
    public static class RegionChunkBuilder
    {
        /// <summary>
        /// 2D の拡大地図と同じ川筋と湖の水位で、川床・湖底を掘り、水面を持たせるか。
        /// 地域探索では <c>RegionChunkStreamer</c> が起動引数 <c>-regionWater</c> から決める。
        /// Unity での確認が済むまでは既定で切る（環境パッケージや他の撮影の地形を変えない）。
        /// </summary>
        public static bool WaterChannels;

        /// <summary>探索版の起伏の強さ（0 で既定のまま）。<c>RegionChunkStreamer</c> が起動引数 <c>-terrainRelief</c> から決める。</summary>
        internal static float ExtraRelief;
        // 探索版の起伏の重みと振幅（m）。値は Unity なしの起伏の道具で、K2 の帯の RMS と斜面の割合を見て決める。
        // 2026-12-20 山の見え方（本人の所見「山岳地帯など自然地形の風景がしょぼすぎる」）：上下に振れるこぶ（Fbm）は
        // こぶの間に水の抜けない窪みを作り卵ケースに見えるので、細部は侵食の筋（GullyM）と盛り上がりだけの小山（HillFineM の Hummock）、
        // 中くらいの丘（HillMesoM）は 70→40 m。品質の盤で窪み（drainage）0 地点・fine_detail は悪化なし、
        // 着地点の 54°（歩行の上限）超は最大 6.0%（s4 の森、前は 4.3%）、K2 の 1〜32 m 帯は町の外で 1.4 m 以上
        internal static float HillReliefFrom = 10f, HillReliefFull = 25f, HillReliefFadeFrom = 70f, HillReliefFadeTo = 120f;
        /// <summary>升ごとの値（流量・広い高低差）を読む位置の細かい歪め（粗い升の単位）と波長（m）。境を格子の直線にしない。</summary>
        internal static float AreaEdgeWarp = 1.2f, AreaEdgeWaveM = 150f;

        internal static void EdgeWarp(double worldX, double worldY, uint seed, out float ex, out float ey)
        {
            float ax = (float)(worldX / AreaEdgeWaveM), ay = (float)(worldY / AreaEdgeWaveM);
            ex = AreaEdgeWarp * RegionNoise.Fbm(ax, ay, 3, seed + 221u);
            ey = AreaEdgeWarp * RegionNoise.Fbm(ax + 17.3f, ay + 5.1f, 3, seed + 222u);
        }
        internal static float HillMesoM = 40f, HillFineM = 9.5f, MountainFineCut = 0.3f;
        /// <summary>半径約 5 km の高低差（m）がこの範囲で、平地にも探索版の起伏を入れ始める・入れ切る。</summary>
        internal static float BroadReliefFrom = 180f, BroadReliefFull = 300f;
        /// <summary>探索版の起伏を足さない所（町・空港・幹線の周り）。0〜1。null なら全部 1。</summary>
        internal static Func<double, double, float> ReliefMask;

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<float[], float[]> BroadReliefCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<float[], float[]>();

        /// <summary>
        /// 粗い格子の各マスの周り（±20 マス、約 5 km 四方）の最高と最低の差（海は 0 m とみなす）。格子ごとに一度だけ作る。
        /// </summary>
        internal static float[] BroadRelief(float[] h, int n)
        {
            return BroadReliefCache.GetValue(h, a => ComputeBroadRelief(a, n));
        }

        private static float[] ComputeBroadRelief(float[] h, int n)
        {
            const int r = 20;
            var rowMax = new float[n * n];
            var rowMin = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float hi = float.MinValue, lo = float.MaxValue;
                    for (int k = Math.Max(0, x - r); k <= Math.Min(n - 1, x + r); k++)
                    {
                        float v = Math.Max(0f, h[k + y * n]);
                        if (v > hi) hi = v;
                        if (v < lo) lo = v;
                    }
                    rowMax[x + y * n] = hi;
                    rowMin[x + y * n] = lo;
                }
            var result = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float hi = float.MinValue, lo = float.MaxValue;
                    for (int k = Math.Max(0, y - r); k <= Math.Min(n - 1, y + r); k++)
                    {
                        if (rowMax[x + k * n] > hi) hi = rowMax[x + k * n];
                        if (rowMin[x + k * n] < lo) lo = rowMin[x + k * n];
                    }
                    result[x + y * n] = hi - lo;
                }
            // 正方形の窓の最高・最低は四角い形の場になり、しきい値で切ると起伏の入る所の境が格子の直線になる
            // （品質の盤の terrain.texture.patch_lines・VCQ-001）。半径 6 マスの箱ぼかしを 2 回かけて丸める
            for (int pass = 0; pass < 2; pass++)
            {
                result = BoxBlur(result, n, 6, true);
                result = BoxBlur(result, n, 6, false);
            }
            return result;
        }

        private static float[] BoxBlur(float[] src, int n, int r, bool alongX)
        {
            var dst = new float[n * n];
            for (int a = 0; a < n; a++)
            {
                double sum = 0;
                int count = 0;
                for (int k = 0; k <= Math.Min(n - 1, r); k++)
                {
                    sum += alongX ? src[k + a * n] : src[a + k * n];
                    count++;
                }
                for (int b = 0; b < n; b++)
                {
                    if (alongX) dst[b + a * n] = (float)(sum / count); else dst[a + b * n] = (float)(sum / count);
                    int add = b + r + 1, drop = b - r;
                    if (add < n) { sum += alongX ? src[add + a * n] : src[a + add * n]; count++; }
                    if (drop >= 0) { sum -= alongX ? src[drop + a * n] : src[a + drop * n]; count--; }
                }
            }
            return dst;
        }

        private static float SampleBroadRelief(float[] coarseHeight, int coarse, float qx, float qy, double worldX, double worldY, uint seed)
        {
            EdgeWarp(worldX, worldY, seed, out float ex, out float ey);
            return SampleCoarseHeight(BroadRelief(coarseHeight, coarse), coarse, qx + ex, qy + ey);
        }

        /// <summary>
        /// 町（中心から半径＋800 m）・空港（4.3 km）・郊外の建物（1.5 km）・幹線と空港への道（250 m）の内で 0、
        /// そこから 600 m で 1 に戻る重み。座標は東・南のメートル。
        /// </summary>
        internal static Func<double, double, float> DevelopmentReliefMask(RegionDevelopment dev)
        {
            if (dev == null) return null;
            var discs = new System.Collections.Generic.List<(double X, double Y, double R)>
            {
                (dev.PrimaryCity.X, dev.PrimaryCity.Y, RegionDevelopmentBuilder.PrimaryRadius + 800.0),
                (dev.SecondaryCity.X, dev.SecondaryCity.Y, RegionDevelopmentBuilder.SecondaryRadius + 800.0),
                (dev.Airport.Center.X, dev.Airport.Center.Y, 4300.0),
                (dev.RuralBuildings.X, dev.RuralBuildings.Y, 1500.0),
            };
            var segments = new System.Collections.Generic.List<(double Ax, double Ay, double Bx, double By)>();
            foreach (var line in new[] { dev.Highway, dev.AirportAccess })
                for (int i = 0; i + 1 < line.Count; i++)
                    segments.Add((line[i].X, line[i].Y, line[i + 1].X, line[i + 1].Y));
            return (east, south) =>
            {
                double nearest = double.MaxValue;
                foreach (var d in discs)
                    nearest = Math.Min(nearest, Math.Sqrt((east - d.X) * (east - d.X) + (south - d.Y) * (south - d.Y)) - d.R);
                foreach (var g in segments)
                {
                    double vx = g.Bx - g.Ax, vy = g.By - g.Ay, len2 = vx * vx + vy * vy;
                    double t = len2 > 0 ? Math.Max(0, Math.Min(1, ((east - g.Ax) * vx + (south - g.Ay) * vy) / len2)) : 0;
                    double px = g.Ax + vx * t - east, py = g.Ay + vy * t - south;
                    nearest = Math.Min(nearest, Math.Sqrt(px * px + py * py) - 250.0);
                }
                return RegionNoise.Smooth(0f, 600f, (float)nearest);
            };
        }

        /// <summary>
        /// 共通地形・地質エディター（VTE-004）のアクティブ編集オーバーレイ。
        /// 既定は null（従来の生成とビット単位で完全一致）。
        /// </summary>
        public static TerrainEditor.TerrainEditSession ActiveEditSession;

        /// <summary>
        /// 近景のチャンクで、2D の地図と同じ街路を立体の道路（車道・縁石・側溝・歩道・標示）にし、その下の地形を道路の高さへ下げるか。
        /// 地域探索では <c>RegionChunkStreamer</c> が起動引数 <c>-regionStreets</c> から決める。Unity での確認が済むまでは既定で切る。
        /// </summary>
        public static bool StreetMeshes;

        /// <summary>道路の高さの格子をチャンクの外へ広げる幅（m）。縁の頂点と縁の外の法線用の標本も同じ値になる。</summary>
        private const float StreetLevelMargin = 48f;

        public static RegionChunkData Build(RegionData region, RegionChunkPlanner planner, RegionChunkId id,
            bool renderAlbedo = true)
        {
            if (region == null) throw new ArgumentNullException("region");
            if (planner == null) throw new ArgumentNullException("planner");

            RegionChunkRingSpec spec = planner.GetSpec(id.Ring);
            planner.ChunkBoundsMeters(id, out double minEastM, out double minSouthM, out float sizeMeters);
            int n = Math.Max(17, spec.Resolution);
            float cell = sizeMeters / (n - 1);

            RegionChunkRingSpec near = planner.GetSpec(RegionChunkRing.Near);
            int nearResolution = Math.Max(17, near.Resolution);
            float nearCell = near.ChunkMeters / (nearResolution - 1);
            Func<int, int, float> sampleOutside;
            RegionChunkWater water;
            Func<double, double, float, float> sampleDetailHeight;
            RegionData terrainData = id.Ring == RegionChunkRing.Far
                ? BuildFarData(region, minEastM, minSouthM, sizeMeters, n, nearCell, out sampleOutside, out water, out sampleDetailHeight)
                : BuildDetailData(region, minEastM, minSouthM, sizeMeters, n, cell, out sampleOutside, out water, out sampleDetailHeight);

            RegionStreetNetwork streets = null;
            RegionStreetLevel streetLevel = null;
            RegionStreetEntrances entrances = null;
            if (id.Ring == RegionChunkRing.Near && StreetMeshes && region.Development != null)
            {
                RegionStreetNetwork network = RegionStreetNetwork.For(region.Development);
                float reach = RegionStreetNetwork.FootpathWidth + RegionStreetNetwork.FlatBeyondFootpath +
                              RegionStreetNetwork.BlendBeyondFlat + 15f;
                if (network.AnyIn((float)minEastM - reach, (float)minSouthM - reach,
                        (float)(minEastM + sizeMeters) + reach, (float)(minSouthM + sizeMeters) + reach))
                {
                    streets = network;
                    entrances = RegionDevelopmentSiteRendering.CollectStreetEntrances(terrainData, streets,
                        (float)minEastM, (float)minSouthM, (float)(minEastM + sizeMeters), (float)(minSouthM + sizeMeters));
                    streetLevel = new RegionStreetLevel(minEastM - StreetLevelMargin, minSouthM - StreetLevelMargin,
                        minEastM + sizeMeters + StreetLevelMargin, minSouthM + sizeMeters + StreetLevelMargin,
                        RegionStreetLevel.Natural(region));
                    sampleOutside = FlattenUnderStreets(terrainData.Height, n, cell, minEastM, minSouthM,
                        streets, streetLevel, sampleOutside);
                }
            }

            double centerEastM = minEastM + sizeMeters * 0.5;
            double centerSouthM = minSouthM + sizeMeters * 0.5;
            double metersPerMapUnit = region.SizeKm * 1000.0 / RegionData.MapUnits;
            float centerMapX = (float)(centerEastM / metersPerMapUnit);
            float centerMapY = (float)(centerSouthM / metersPerMapUnit);
            RegionBiome biome = region.BiomeAtMap(centerMapX, centerMapY);
            if (!RegionBiomeSurface.IsLandBiome(biome))
                biome = RegionBiomeSurface.ResolvePrimaryBiome(terrainData, sizeMeters * 0.5f, sizeMeters * 0.5f, cell);
            RegionBiome surfaceBiome = RegionBiomeSurface.ChunkSurfaceBiome(terrainData, biome);

            RegionLookPart part = BuildMeshPart(id.ToString(), terrainData, cell, spec.SkirtDepthMeters, sampleOutside);

            byte[] albedo = null;
            int albedoSize = 0;
            bool drawParkedCarModels = id.Ring == RegionChunkRing.Near && RegionTownSolids.DrawParkedCarModels;
            if (renderAlbedo)
            {
                // アルファは自然の地面の割合。街の舗装・屋根の所で、地面の草の質感と草の被覆を抑える
                var plain = new RegionRenderOptions { CloudCover = 0f, Exaggeration = 0f, CastShadow = 0f,
                    GroundShareInAlpha = true, DevelopmentSiteDetail = true, SkipParkedCarPaint = drawParkedCarModels,
                    SkipStreetPaint = streets != null };
                (float, float, float)? groundPattern = null;
                Func<int, int, float> sampleGroundSlope = null;
                Func<int, int, float> sampleCoverSlope = null;
                // All rings use the same physical scale for grain and rock coverage.
                {
                    float SlopeAt(int x, int y, float step)
                    {
                        double east = minEastM + x * (double)cell;
                        double south = minSouthM + y * (double)cell;
                        float west, eastHeight, north, southHeight;
                        if (id.Ring == RegionChunkRing.Near)
                        {
                            int offset = (int)Math.Round(step / cell);
                            float Height(int xx, int yy) => Math.Max(0f, xx >= 0 && xx < n && yy >= 0 && yy < n
                                ? terrainData.Height[xx + yy * n] : sampleOutside(xx, yy));
                            west = Height(x - offset, y);
                            eastHeight = Height(x + offset, y);
                            north = Height(x, y - offset);
                            southHeight = Height(x, y + offset);
                        }
                        else
                        {
                            west = Math.Max(0f, sampleDetailHeight(east - step, south, nearCell));
                            eastHeight = Math.Max(0f, sampleDetailHeight(east + step, south, nearCell));
                            north = Math.Max(0f, sampleDetailHeight(east, south - step, nearCell));
                            southHeight = Math.Max(0f, sampleDetailHeight(east, south + step, nearCell));
                        }
                        float gx = (eastHeight - west) / (2f * step);
                        float gy = (southHeight - north) / (2f * step);
                        return (float)Math.Sqrt(gx * gx + gy * gy);
                    }

                    if (id.Ring != RegionChunkRing.Near)
                    {
                        groundPattern = (near.ChunkMeters, nearCell, RegionGenerator.RiverThreshold(nearResolution));
                        float[] known = terrainData.FarGroundSlope;
                        sampleGroundSlope = (x, y) =>
                        {
                            float saved = known != null ? known[x + y * n] : float.NaN;
                            return float.IsNaN(saved) ? SlopeAt(x, y, nearCell) : saved;
                        };
                    }

                    // Rock outcrops have a wider footprint than individual steep faces.
                    sampleCoverSlope = (x, y) => SlopeAt(x, y, nearCell * 4f);
                }
                albedo = RegionMapRenderer.Render(terrainData, plain, id.X * (n - 1), id.Z * (n - 1), sampleOutside,
                    groundPattern: groundPattern, sampleGroundSlope: sampleGroundSlope, sampleCoverSlope: sampleCoverSlope);
                terrainData.FarGroundSlope = null;
                albedoSize = terrainData.Resolution;
                CopyPavedShare(terrainData, albedo);
                if (streets != null) CoverUnderStreets(terrainData, n, cell, minEastM, minSouthM, streets, entrances);
            }

            var chunk = new RegionChunkData
            {
                Id = id,
                Spec = spec,
                MinEastM = minEastM,
                MinSouthM = minSouthM,
                SizeMeters = sizeMeters,
                CellMeters = cell,
                Resolution = n,
                TerrainData = terrainData,
                PrimaryBiome = biome,
                BiomeSurface = RegionBiomeSurface.ProfileFor(surfaceBiome),
                MeshPart = part,
                AlbedoPixels = albedo,
                AlbedoSize = albedoSize,
                Water = water,
            };
            // 地図の屋根と同じ場所へ建物を立てる。近景は建物と木、中景は建物だけ（遠景は地図の色だけ）
            chunk.StreetNetwork = streets;
            chunk.StreetLevel = streetLevel;
            chunk.StreetEntrances = entrances;
            if (id.Ring == RegionChunkRing.Near && region.Development != null)
                chunk.Town = RegionTownSolids.Build(chunk, drawParkedCarModels);
            else if (id.Ring == RegionChunkRing.Mid && region.Development != null)
                chunk.TownCells = RegionTownSolids.BuildCells(chunk);
            if (streets != null)
            {
                RegionStreetMeshData mesh = RegionStreetMesh.Build(streets, streetLevel, minEastM, minSouthM, sizeMeters, entrances);
                if (mesh != null && mesh.TriangleCount > 0) chunk.Streets = mesh;
            }
            if (LocalRockMesh && id.Ring == RegionChunkRing.Near)
                chunk.LocalRockMesh = RegionLocalRockMeshData.Build(region, chunk);
            return chunk;
        }

        /// <summary>
        /// 街路の下と脇の地形の頂点を道路の高さへ寄せる（<see cref="RegionStreetNetwork.GroundAt"/>）。
        /// 高さは世界座標だけで決まるので、隣のチャンクと共有する縁の頂点も同じ値になる。
        /// 縁の外の標本（法線用）にも同じ処理をかけた関数を返す。
        /// </summary>
        private static Func<int, int, float> FlattenUnderStreets(float[] height, int n, float cell,
            double minEastM, double minSouthM, RegionStreetNetwork streets, RegionStreetLevel level,
            Func<int, int, float> sampleOutside)
        {
            Parallel.For(0, n, y =>
            {
                double worldY = minSouthM + y * (double)cell;
                for (int x = 0; x < n; x++)
                {
                    double worldX = minEastM + x * (double)cell;
                    int idx = x + y * n;
                    if (streets.GroundAt((float)worldX, (float)worldY, level.At(worldX, worldY), height[idx], out float g))
                        height[idx] = g;
                }
            });
            return (x, y) =>
            {
                float h = sampleOutside(x, y);
                double worldX = minEastM + x * (double)cell;
                double worldY = minSouthM + y * (double)cell;
                return streets.GroundAt((float)worldX, (float)worldY, level.At(worldX, worldY), h, out float g) ? g : h;
            };
        }

        /// <summary>
        /// Ring 0 / Ring 1 用：広域 RegionData から決定論的に細部標高をサンプリングする。
        /// 頂点 (i, j) を正確に (minEastM + i * cell, minSouthM + j * cell) で評価するため、
        /// 隣接チャンクの共有辺は完全に同じ標高値になる。
        /// </summary>
        internal static RegionData BuildDetailData(RegionData region, double minEastM, double minSouthM,
            float sizeMeters, int n, float cell, out Func<int, int, float> sampleOutside, out RegionChunkWater waterOut,
            out Func<double, double, float, float> sampleDetailHeight, int haloOnly=0)
        {
            var data = NewWindow(region, minEastM, minSouthM, n, cell);
            data.WaterCoverage = new float[n * n];
            data.RetainedLakes = region.RetainedLakes;
            RegionDetailBuilder.WaterWindow window = WaterChannels
                ? RegionDetailBuilder.BuildWaterWindow(region, minEastM, minSouthM, sizeMeters, rivers: true)
                : null;
            if (window != null && window.Empty) window = null;
            RegionChunkWater surface = window != null && haloOnly==0 ? new RegionChunkWater(n) : null;

            int coarse = region.Resolution;
            float coarseCell = region.CellMeters;
            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);

            float[] coarseHeight = region.Height;
            float[] coarseLake = region.LakeDepth;
            byte[] coarseArea = region.Area;
            float riverThreshold = RegionGenerator.RiverThreshold(region);

            float[] height = data.Height;
            float[] water = data.WaterCoverage;
            float[] temp = data.Temperature;
            float[] moist = data.Moisture;
            float[] lake = data.LakeDepth;
            float[] flow = data.Flow;
            byte[] area = data.Area;
            RegionBiome[] biome = data.Biome;

            // Light and terrain color use the same central difference on both sides of a shared edge.
            float BedrockHeightAt(double worldX, double worldY)
            {
                WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);
                float baseH = SampleCoarseHeight(coarseHeight, coarse, qx, qy);
                return DetailHeight(baseH, coarseHeight, coarse, qx, qy, worldX, worldY, seed, coarseCell, region, applyEdit: false);
            }
            float HeightAt(double worldX, double worldY, float sampleCell)
            {
                WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);
                float baseH = SampleCoarseHeight(coarseHeight, coarse, qx, qy);
                float outside = DetailHeight(baseH, coarseHeight, coarse, qx, qy, worldX, worldY, seed, coarseCell, region);
                // 共有辺の外側の標高も同じ川床・湖底にする（法線と色がチャンクの境目で揃う）
                if (window != null)
                    RegionDetailBuilder.SampleWater(window, qx, qy, sampleCell, ref outside, out _, out _, out _, out _, out _);
                return outside;
            }
            sampleDetailHeight = HeightAt;
            sampleOutside = (x, y) => HeightAt(minEastM + x * (double)cell, minSouthM + y * (double)cell, cell);
            bool useState = (RegionSurfaceState.Enabled || MultilayerTerrain) && data.MesaContactHeight == null;
            float[] bedrockHeights = useState && (window != null || ActiveEditSession != null) ? new float[n * n] : height;
            float step = RegionSurfaceState.StencilStepMeters;
            float stepRatio = step / cell;
            int stepCells = (int)Math.Round(stepRatio);
            bool exactGridStep = Math.Abs(stepRatio - stepCells) < 1e-4f && stepCells >= 1;
            // The first halo vertex needs one inner row for the normal, or the
            // entire bedrock stencil when it reads exact grid samples (8 m).
            int skipStart = haloOnly + (useState && exactGridStep ? stepCells : 1);
            int skipEnd = n - skipStart;
            if (MidTerrain != null) MidTerrain.Warm(minEastM, minSouthM, sizeMeters);

            Parallel.For(0, n, y =>
            {
                double worldY = minSouthM + y * (double)cell;
                for (int x = 0; x < n; x++)
                {
                    if (haloOnly > 0 && x == skipStart && y >= skipStart && y < skipEnd)
                        x = skipEnd;
                    int idx = x + y * n;
                    double worldX = minEastM + x * (double)cell;
                    WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);

                    float baseH = SampleCoarseHeight(coarseHeight, coarse, qx, qy);

                    float nearLake = SampleCoarseBilinear(coarseLake, coarse, qx, qy);
                    SampleGroundClimate(region, worldX, worldY, seed, qx, qy, out float nearT, out float nearM, out float nearFlow);

                    int sx = ClampInt((int)Math.Floor(qx + 0.5f), 0, coarse - 1);
                    int sy = ClampInt((int)Math.Floor(qy + 0.5f), 0, coarse - 1);
                    int src = sx + sy * coarse;
                    area[idx] = coarseArea[src];

                    float h = DetailHeight(baseH, coarseHeight, coarse, qx, qy, worldX, worldY, seed, coarseCell, region);
                    if (bedrockHeights != height)
                        bedrockHeights[idx] = ActiveEditSession == null ? h : BedrockHeightAt(worldX,worldY);
                    if (window != null)
                    {
                        RegionWaterKind kind = RegionDetailBuilder.SampleWater(window, qx, qy, cell, ref h,
                            out float level, out float flowEast, out float flowSouth, out float rapid, out float cover);
                        if (kind == RegionWaterKind.Lake)
                        {
                            lake[idx] = Math.Max(0.05f, level - h);
                            water[idx] = 1f;
                        }
                        else if (cover > 0f)
                        {
                            water[idx] = cover;
                        }
                        if(surface!=null)
                        {
                            surface.Level[idx] = level;
                            surface.Kind[idx] = kind;
                            surface.FlowEast[idx] = flowEast;
                            surface.FlowSouth[idx] = flowSouth;
                            surface.Rapid[idx] = rapid;
                        }
                    }
                    else if (nearLake > 0.05f && baseH > 0f)
                    {
                        lake[idx] = nearLake;
                        water[idx] = 1f;
                    }
                    else if (nearFlow > riverThreshold && baseH > 0f)
                    {
                        water[idx] = Math.Min(1f, nearFlow / (riverThreshold * 3f));
                    }

                    height[idx] = h;
                    temp[idx] = nearT;
                    moist[idx] = nearM;
                    flow[idx] = nearFlow;
                }
            });

            int landCount = 0;
            float[] exposure = null, soil = null, debris = null, wetness = null;
            if (useState)
            {
                exposure = data.Exposure = new float[n * n];
                soil = data.Soil = new float[n * n];
                debris = data.Debris = new float[n * n];
                wetness = data.Wetness = new float[n * n];
            }
            float erosionStrength = region.Spec.ErosionStrength;
            long stateHeightCalls = 0;
            long stateLandVerts = 0;
            Func<double, double, float> bedrockAt = BedrockHeightAt;

            if (useState)
            {
                Parallel.For(0, n, y =>
                {
                    int rowLand = 0;
                    long rowCalls = 0;
                    double worldY = minSouthM + y * (double)cell;
                    for (int x = 0; x < n; x++)
                    {
                        int i = x + y * n;
                        if (haloOnly > 0 && x >= haloOnly && x < n - haloOnly && y >= haloOnly && y < n - haloOnly)
                            continue;
                        if (height[i] <= 0f) { biome[i] = RegionBiome.Ocean; continue; }
                        rowLand++;
                        if (lake[i] > 0f) { biome[i] = RegionBiome.Lake; continue; }
                        if (water[i] > 0.5f) { biome[i] = RegionBiome.River; continue; }

                        double worldX = minEastM + x * (double)cell;
                        float h0 = bedrockHeights[i];
                        float hL, hR, hU, hD;
                        if (exactGridStep)
                        {
                            hL = Math.Max(0f, x - stepCells >= 0 ? bedrockHeights[i - stepCells] : bedrockAt(minEastM + (x - stepCells) * (double)cell, worldY));
                            hR = Math.Max(0f, x + stepCells < n ? bedrockHeights[i + stepCells] : bedrockAt(minEastM + (x + stepCells) * (double)cell, worldY));
                            hU = Math.Max(0f, y - stepCells >= 0 ? bedrockHeights[i - stepCells * n] : bedrockAt(worldX, minSouthM + (y - stepCells) * (double)cell));
                            hD = Math.Max(0f, y + stepCells < n ? bedrockHeights[i + stepCells * n] : bedrockAt(worldX, minSouthM + (y + stepCells) * (double)cell));
                            if (x - stepCells < 0) rowCalls++;
                            if (x + stepCells >= n) rowCalls++;
                            if (y - stepCells < 0) rowCalls++;
                            if (y + stepCells >= n) rowCalls++;
                        }
                        else
                        {
                            hL = Math.Max(0f, bedrockAt(worldX - step, worldY));
                            hR = Math.Max(0f, bedrockAt(worldX + step, worldY));
                            hU = Math.Max(0f, bedrockAt(worldX, worldY - step));
                            hD = Math.Max(0f, bedrockAt(worldX, worldY + step));
                            rowCalls += 4;
                        }
                        float gx = (hR - hL) / (2f * step);
                        float gy = (hD - hU) / (2f * step);
                        float slope = (float)Math.Sqrt(gx * gx + gy * gy);
                        float concavity = (hL + hR + hU + hD - 4f * h0) / (step * step);

                        float upslopeSlope = slope;
                        if (slope > 0.25f)
                        {
                            float ux = gx / slope;
                            float uy = gy / slope;
                            float hUp = Math.Max(0f, bedrockAt(worldX + ux * RegionSurfaceState.UpslopeStepMeters,
                                worldY + uy * RegionSurfaceState.UpslopeStepMeters));
                            rowCalls++;
                            float diff = (hUp - h0) / RegionSurfaceState.UpslopeStepMeters;
                            if (diff > 0f) upslopeSlope = diff;
                        }

                        WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);
                        float erod = RegionSurfaceState.SampleErodibility(region, qx, qy);
                        RegionSurfaceState st;
                        if (MultilayerTerrain)
                        {
                            float rMask = ReliefMask != null ? ReliefMask(worldX, worldY) : 1f;
                            float cRamp = RegionNoise.Smooth(0f, 18f, h0);
                            RegionMultilayerTerrain.Synthesize(
                                h0, slope, concavity, upslopeSlope, 0f,
                                temp[i], moist[i], flow[i], riverThreshold,
                                erod, erosionStrength, rMask, cRamp,
                                worldX, worldY, seed, out st, out _);
                        }
                        else
                        {
                            st = RegionSurfaceState.EvaluateFromDerivatives(
                                h0, slope, concavity, upslopeSlope,
                                temp[i], moist[i], flow[i], riverThreshold,
                                erod, erosionStrength, worldX, worldY, seed);
                        }
                        TerrainEditor.TerrainEditSession editOverlay = ActiveEditSession;
                        if (editOverlay != null) editOverlay.ApplyOverlaySurface(worldX, worldY, ref st);
                        float qExp = RegionSurfaceState.QuantizeRock(st.Exposure);
                        exposure[i] = qExp;
                        soil[i] = st.Soil;
                        debris[i] = st.Debris;
                        wetness[i] = st.Wetness;
                        biome[i] = RegionGenerator.LandBiomeWithExposure(temp[i], moist[i], h0, qExp);
                    }
                    if (rowLand != 0)
                    {
                        System.Threading.Interlocked.Add(ref landCount, rowLand);
                        System.Threading.Interlocked.Add(ref stateLandVerts, rowLand);
                    }
                    if (rowCalls != 0) System.Threading.Interlocked.Add(ref stateHeightCalls, rowCalls);
                });
                if (stateLandVerts > 0)
                    System.Threading.Interlocked.Add(ref RegionSurfaceState.TotalDetailHeightCalls, stateHeightCalls);
                if (stateLandVerts > 0)
                    System.Threading.Interlocked.Add(ref RegionSurfaceState.TotalEvaluatedVertices, stateLandVerts);
            }
            else
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        int i = x + y * n;
                        if(haloOnly>0 && x>=haloOnly && x<n-haloOnly && y>=haloOnly && y<n-haloOnly)
                            continue;
                        if (height[i] <= 0f) { biome[i] = RegionBiome.Ocean; continue; }
                        landCount++;
                        if (lake[i] > 0f) { biome[i] = RegionBiome.Lake; continue; }
                        if (water[i] > 0.5f) { biome[i] = RegionBiome.River; continue; }
                        // 縁では隣のチャンクと同じ外側の標本で中心差分を取る（片側だけだと縁の画素の斜面が半分になり、
                        // 縁の線だけ生物群が変わって地面の質感に筋が出ていた。品質の盤の terrain.seam.near_albedo・VCQ-013）
                        float a0 = Math.Max(0f, x > 0 ? height[i - 1] : sampleOutside(x - 1, y));
                        float b0 = Math.Max(0f, x < n - 1 ? height[i + 1] : sampleOutside(x + 1, y));
                        float c0 = Math.Max(0f, y > 0 ? height[i - n] : sampleOutside(x, y - 1));
                        float d0 = Math.Max(0f, y < n - 1 ? height[i + n] : sampleOutside(x, y + 1));
                        float sgx = (b0 - a0) / (2f * cell), sgy = (d0 - c0) / (2f * cell);
                        float slope = (float)Math.Sqrt(sgx * sgx + sgy * sgy);
                        RegionBiome b = RegionGenerator.LandBiome(temp[i], moist[i], slope, height[i]);
                        TerrainEditor.TerrainEditSession editOverlay = ActiveEditSession;
                        if (editOverlay != null)
                        {
                            double wx = minEastM + x * cell;
                            double wy = minSouthM + y * cell;
                            if (editOverlay.TrySampleSurfaceAndVegetationMask(wx, wy, out float expDelta, out float soilDelta, out _, out _))
                            {
                                if (expDelta >= 0.35f) b = RegionBiome.Rock;
                                else if (b == RegionBiome.Rock && soilDelta >= 0.25f) b = RegionBiome.Grassland;
                            }
                        }
                        biome[i] = b;
                    }
                }
            }
            data.LandFraction = landCount / (float)(n * n);
            waterOut = Finish(surface);
            return data;
        }

        // Worker-only. Regenerate a narrow halo so clipping at a streaming boundary
        // cannot turn a small island into a different parcel on a second load.
        public static void PrepareFields(RegionData region, RegionChunkData chunk)
        {
            var local=chunk.TerrainData;
            if(chunk.Id.Ring!=RegionChunkRing.Near || chunk.CellMeters!=RegionFieldGrid.Step ||
                !region.Spec.ModernDevelopment || Array.IndexOf(local.Biome,RegionBiome.Grassland)<0) return;
            const int pad=RegionFieldGrid.Pad, step=RegionFieldGrid.Step;
            int n=chunk.Resolution, full=n+2*pad;
            int left=(int)chunk.MinEastM, top=(int)chunk.MinSouthM;
            var extended=BuildDetailData(region,left-pad*step,top-pad*step,(full-1)*step,full,step,out _,out _,out _,pad);
            bool Sample(int e,int s,out float height)
            {
                int x=(e-left)/step, y=(s-top)/step;
                bool inside=x>=0 && y>=0 && x<n && y<n;
                int i=inside?x+y*n:x+pad+(y+pad)*full;
                var data=inside?local:extended;
                height=data.Height[i];
                return RegionFieldGrid.Valid(data,i);
            }
            local.Fields=new RegionFieldGrid(region,left,top,n,Sample);
        }

        private static RegionChunkWater Finish(RegionChunkWater surface)
        {
            if (surface == null) return null;
            for (int i = 0; i < surface.Kind.Length; i++)
            {
                if (surface.Kind[i] == RegionWaterKind.None) continue;
                surface.Any = true;
                return surface;
            }
            return null;
        }

        /// <summary>
        /// 地図のアルファ（自然の地面の割合）から、街の舗装・屋根の割合を StructureCoverage へ写す。
        /// 描いた後に写すので地図の色は変わらず、頂点の草の質感・草の葉・植物・岩の配置がこの 1 つの値で止まる。
        /// </summary>
        private static void CopyPavedShare(RegionData data, byte[] albedo)
        {
            int count = data.Resolution * data.Resolution;
            float[] cover = data.StructureCoverage;
            for (int i = 0; i < count; i++)
            {
                int paved = 255 - albedo[i * 4 + 3];
                // 画素をぼかした縁の薄い値は拾わない（道の脇の草まで消さない）
                if (paved < 16) continue;
                if (cover == null) cover = data.StructureCoverage = new float[count];
                float share = paved / 255f;
                if (share > cover[i]) cover[i] = share;
            }
        }

        /// <summary>
        /// 立体の街路の下を StructureCoverage = 1 にする（草・植物・岩と地面の草の質感を止める）。2D の街路を塗らない近景で、
        /// 舗装の割合の代わりに街路の形から決める。
        /// 草の葉は最も近い頂点で判定する（0.12 を超えると生えない）ので、歩道の外の頂点の半対角（cell·√2/2）までは
        /// <see cref="StreetEdgeCover"/> にする。草の葉と植物は止まり、頂点の草の質感はほぼそのまま残る（淡い帯を作らない）。
        /// </summary>
        private static void CoverUnderStreets(RegionData data, int n, float cell, double minEastM, double minSouthM,
            RegionStreetNetwork streets, RegionStreetEntrances entrances)
        {
            float[] cover = data.StructureCoverage ?? (data.StructureCoverage = new float[n * n]);
            float margin = cell * 0.7072f;
            Parallel.For(0, n, y =>
            {
                float worldY = (float)(minSouthM + y * (double)cell);
                for (int x = 0; x < n; x++)
                {
                    float worldX = (float)(minEastM + x * (double)cell);
                    int i = x + y * n;
                    float value = streets.Covers(worldX, worldY, 0f, entrances) ? 1f
                        : streets.Covers(worldX, worldY, margin, entrances) ? StreetEdgeCover : 0f;
                    if (value > cover[i]) cover[i] = value;
                }
            });
        }

        /// <summary>歩道のすぐ外の頂点の値。草の葉の閾値 0.12 をわずかに超える。</summary>
        internal const float StreetEdgeCover = 0.13f;

        /// <summary>
        /// チャンクの窓。画素 (i, j) の中心が頂点 (minEastM + i * cell, minSouthM + j * cell) に来るよう、
        /// 1 画素を頂点間隔と同じ cell にし、街の座標の原点を半画素ずらす（隣のチャンクと街区・道路がつながる）。
        /// </summary>
        private static RegionData NewWindow(RegionData region, double minEastM, double minSouthM, int n, float cell)
        {
            RegionSpec windowSpec = region.Spec.Clone();
            windowSpec.Resolution = n;
            windowSpec.SizeKm = n * cell / 1000f;
            var data = new RegionData(windowSpec);
            data.MaxHeight = region.MaxHeight;
            data.Development = region.Development;
            data.DevelopmentOrigin = new RegionPosition((float)(minEastM - 0.5 * cell), (float)(minSouthM - 0.5 * cell));
            return data;
        }

        /// <summary>
        /// 着地点の判定用：その地点の粗い升の起伏（周りの升との差、m）と、町・空港・幹線の周りで探索版の起伏を抑える割合（1 で抑えない）。
        /// </summary>
        internal static void ReliefContext(RegionData region, double worldX, double worldY, out float localRelief, out float reliefMask)
        {
            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            WarpDetailPoint(worldX, worldY, region.CellMeters, seed, out float qx, out float qy);
            localRelief = CoarseReliefSmooth(region.Height, region.Resolution, qx, qy);
            reliefMask = ReliefMask != null ? ReliefMask(worldX, worldY) : 1f;
        }

        internal static void WarpDetailPoint(double worldX, double worldY, float coarseCell, uint seed,
            out float qx, out float qy)
        {
            float ax = (float)(worldX / 1100.0);
            float ay = (float)(worldY / 1100.0);
            qx = (float)(worldX / coarseCell - 0.5) +
                0.35f * RegionNoise.Fbm(ax + 31.7f, ay + 12.9f, 3, seed + 201u);
            qy = (float)(worldY / coarseCell - 0.5) +
                0.35f * RegionNoise.Fbm(ax + 7.3f, ay + 44.2f, 3, seed + 202u);
        }

        /// <summary>侵食の筋の深さ（m）・1 段目の間隔（m）。探索版（ExtraRelief）の時だけ刻む。</summary>
        internal static float GullyM = 8f, GullyWaveM = 90f, GullySlopeK = 0.5f, GullyFine2 = 0.6f, GullyFine3 = 0.3f, GullyStretch = 2f, GullyValleyFade = 0.01f;

        /// <summary>探索版で、全モード共通の等方な細かい起伏（46 m 波長）を侵食の筋に置き換える割合。</summary>
        internal static float GullyReplacesFine = 1f;

        private static float BroadShape(double worldX, double worldY, uint seed)
        {
            float broad = RegionNoise.Fbm((float)(worldX / 420.0), (float)(worldY / 420.0), 4, seed + 211u);
            float ridged = RegionNoise.Ridged((float)(worldX / 260.0), (float)(worldY / 260.0), 3, seed + 212u);
            return 0.65f * broad + 0.55f * (ridged - 0.45f);
        }

        private static float Meso(double worldX, double worldY, uint seed)
        {
            return RegionNoise.Fbm((float)(worldX / 260.0), (float)(worldY / 260.0), 2, seed + 215u);
        }

        /// <summary>
        /// 細かい起伏を、盛り上がる側だけの散らばった小山にする（0 以上）。上下に振れるこぶは間に水の抜けない
        /// 窪みを作るが、離れて散らばる盛り上がりは水が脇を回って抜ける（品質の盤 terrain.relief.drainage）。
        /// </summary>
        private static float Hummock(float n)
        {
            float v = n - HummockFrom;
            return v > 0f ? v * HummockGain : 0f;
        }

        internal static float HummockFrom = 0.15f, HummockGain = 1.6f;

        /// <summary>cos の値（-1〜1）を、谷底が V 字で尾根が丸い形（-1〜0.35 前後）にする。</summary>
        private static float Valley(float c)
        {
            float t = 0.5f * (1f - c); // 0（尾根）〜1（谷底）
            return 0.35f - 1.35f * (float)Math.Sqrt(t);
        }

        /// <summary>
        /// 斜面の下る向き (ux, uy) に沿って伸びる筋。ずらした格子の点ごとに、斜面と直角の向きに cos の波を置き、
        /// 距離のガウスで重み付けて混ぜる。値は -1〜1。
        /// </summary>
        private static float Gullies(double worldX, double worldY, float ux, float uy, float wave, uint seed)
        {
            double px = worldX / wave, py = worldY / wave;
            int ix = (int)Math.Floor(px), iy = (int)Math.Floor(py);
            double fx = px - ix, fy = py - iy;
            double sum = 0, weight = 0;
            // 重みのガウスを斜面の向きに GullyStretch 倍伸ばす。筋に沿って混ざり方が変わる速さが落ち、
            // 谷底が下りの途中で浅くなる（窪みになる）のを防ぐ
            double invStretch2 = 1.0 / (GullyStretch * GullyStretch);
            int reach = GullyStretch > 1.5f ? 2 : 1;
            for (int oy = -reach; oy <= reach + 1; oy++)
            for (int ox = -reach; ox <= reach + 1; ox++)
            {
                double jx = 0.5 * RegionNoise.Hash01(ix + ox, iy + oy, seed);
                double jy = 0.5 * RegionNoise.Hash01(ix + ox, iy + oy, seed + 7u);
                double dx = fx - ox - jx, dy = fy - oy - jy;
                double across = -dx * uy + dy * ux; // 斜面と直角の向きの位置
                double along = dx * ux + dy * uy;
                double w = Math.Exp(-2.0 * (across * across + along * along * invStretch2));
                sum += Math.Cos(across * 2.0 * Math.PI) * w;
                weight += w;
            }
            return (float)(sum / weight);
        }

        /// <summary>約 8 m 格子の中間層（試作、DS-017 6 節）。null（既定）で今までの地形のまま。地域ごとに作る。</summary>
        internal static RegionMidTerrain MidTerrain;

        /// <summary>案A（VGS-007）：勾配引き継ぎ型の多段侵食フィルター。既定は false（現行と完全一致）。</summary>
        internal static bool ErosionFilter;

        /// <summary>地形C（VGS-026）：多層地形（地層の走向・傾斜・褶曲・硬度差＋岩盤/崩積/表土の単一合成）。既定は false。</summary>
        internal static bool MultilayerTerrain;

        /// <summary>地形D（VGS-026）：露出した硬岩のみ節理方向で立体化する局所岩盤メッシュ。既定は false。</summary>
        internal static bool LocalRockMesh;

        /// <summary>VGS-026 単色陰影比較モード：材質・草・散布物を外し、地形とDの岩盤構造のみ中性無彩色で描画。既定は false。</summary>
        internal static bool MonochromeComparison;

        /// <summary>VGS-026 比較撮影入口から地形モードを明示切替・復帰するための公開ヘルパー。</summary>
        public static void SetComparisonMode(bool erosionFilter, bool multilayerTerrain, bool localRockMesh, bool monochromeComparison, float extraRelief = 1f)
        {
            ExtraRelief = extraRelief;
            MidTerrain = null;
            ErosionFilter = erosionFilter;
            MultilayerTerrain = multilayerTerrain;
            LocalRockMesh = localRockMesh;
            MonochromeComparison = monochromeComparison;
        }

        /// <summary>中間層が出発点にする形：広域の補間に、420 m・260 m の起伏だけを足したもの（細かい起伏と筋は入れない）。</summary>
        internal static float BaseShape(float[] coarseHeight, int coarse, float qx, float qy, double worldX, double worldY, uint seed)
        {
            float baseH = SampleCoarseHeight(coarseHeight, coarse, qx, qy);
            if (baseH <= 0f) return baseH;
            float amp = (0.8f + 0.24f * CoarseReliefSmooth(coarseHeight, coarse, qx, qy)) * RegionNoise.Smooth(0f, 18f, baseH);
            return Math.Max(0.1f, baseH + amp * BroadShape(worldX, worldY, seed));
        }

        /// <summary>
        /// 細部の標高。<paramref name="qx"/>・<paramref name="qy"/> は <see cref="WarpDetailPoint"/> の粗い格子上の位置。
        /// 起伏の強さは周りのマスから双三次で補間する（最寄りの1マスで取ると、マスの境で高さが最大 25 m 跳び、
        /// 山の斜面に黒い段の線として見えていた。2026-12-20 探索 v1 の K1）。
        /// </summary>
        internal static float DetailHeight(float baseH, float[] coarseHeight, int coarse, float qx, float qy,
            double worldX, double worldY, uint seed, float coarseCell, RegionData region = null, bool applyEdit = true)
        {
            if (baseH <= 0f) return baseH;
            // 中間層の試作（既定は null）。町・空港・幹線の周りは今の式のまま混ぜる
            RegionMidTerrain mid = MidTerrain;
            float midShare = mid == null ? 0f : ReliefMask != null ? ReliefMask(worldX, worldY) : 1f;
            float midHeight = midShare > 0f ? Math.Max(0.1f, mid.Height(worldX, worldY)) : 0f;
            if (midShare >= 1f) return midHeight;
            float localRelief = CoarseReliefSmooth(coarseHeight, coarse, qx, qy);
            float fine = RegionNoise.Fbm((float)(worldX / 46.0), (float)(worldY / 46.0), 2, seed + 213u);
            float coastRamp = RegionNoise.Smooth(0f, 18f, baseH);
            float amp = (0.8f + 0.24f * localRelief) * coastRamp;
            float fineAmp = (0.4f + 0.04f * localRelief) * coastRamp;
            if (ExtraRelief > 0f) fineAmp *= 1f - ExtraRelief * GullyReplacesFine;
            float height = baseH + amp * BroadShape(worldX, worldY, seed) + fineAmp * fine;
            float mlSlope = 0f, mlConcavity = 0f, mlUpslope = 0f, mlSediment = 0f;
            float reliefMaskVal = ReliefMask != null ? ReliefMask(worldX, worldY) : 1f;
            bool useErosion = ErosionFilter || MultilayerTerrain;
            // 探索版の起伏（-terrainRelief）。既定は 0 で変えない。
            // 山（隣の粗いマスとの差 localRelief が約 80 m 超）は既に起伏が足りていて急なので足さず、のっぺりした丘
            // （10〜70 m）に中くらい（約 260 m 波長）と細かい（約 28 m 波長）の凹凸を足す。山にも細かい凹凸は同じだけ足す。町の平地（約 10 m）は変えない。
            // 波長を長めに取り、斜面が歩ける角度（キャラクターの登れる 54° 未満）に収まるようにする（2026-12-20 探索 v1 の K2。
            // 前の版は山ほど強める式で、コラの塔で歩けなくなった）
            // 平地でも、半径 5 km に 300 m 前後の高低差がある所（山の麓・谷底）は足す。町・空港・幹線の周り（ReliefMask）は除く
            if (ExtraRelief > 0f)
            {
                float nearHills = RegionNoise.Smooth(BroadReliefFrom, BroadReliefFull,
                    SampleBroadRelief(coarseHeight, coarse, qx, qy, worldX, worldY, seed));
                float hillIn = ExtraRelief * coastRamp * Math.Max(RegionNoise.Smooth(HillReliefFrom, HillReliefFull, localRelief), nearHills);
                if (hillIn > 0f) hillIn *= reliefMaskVal;
                float mountain = RegionNoise.Smooth(HillReliefFadeFrom, HillReliefFadeTo, localRelief);
                float mesoAmp = hillIn * (1f - mountain) * HillMesoM;
                if (hillIn > 0f)
                {
                    float hummockScale = useErosion ? (1f - RegionNoise.Smooth(25f, 70f, localRelief)) : (1f - MountainFineCut * mountain);
                    height += mesoAmp * Meso(worldX, worldY, seed) +
                              hillIn * hummockScale * HillFineM * Hummock(RegionNoise.FbmTurned((float)(worldX / 28.0), (float)(worldY / 28.0), 1, seed + 216u));
                }
                // 侵食の筋：斜面を下る向きに伸びる谷を刻む（Clay John・runevision の erosion noise の考え方）。
                // こぶのノイズだけだと、こぶの間に水の抜けない窪みが散らばり卵ケースのように見える
                // （品質の盤 terrain.relief.drainage・VCQ-017。本人の所見「山岳地帯など自然地形の風景がしょぼすぎる」）。
                // 谷は斜面の向きに沿って一定なので、下流へつながったまま窪みを作らない。平らな所（斜面 3° 未満）には刻まない。
                float gullyIn = ExtraRelief * coastRamp * reliefMaskVal;
                if (gullyIn > 0f && GullyM > 0f)
                {
                    // 向きは前後 24 m の差で取る（細かい起伏で向きが回ると、筋が渦を巻く）
                    const double d = 24.0;
                    float cq = (float)(d / coarseCell);
                    float h0 = baseH + amp * BroadShape(worldX, worldY, seed) + mesoAmp * Meso(worldX, worldY, seed);
                    float hxp = SampleCoarseHeight(coarseHeight, coarse, qx + cq, qy) + amp * BroadShape(worldX + d, worldY, seed) + mesoAmp * Meso(worldX + d, worldY, seed);
                    float hxm = SampleCoarseHeight(coarseHeight, coarse, qx - cq, qy) + amp * BroadShape(worldX - d, worldY, seed) + mesoAmp * Meso(worldX - d, worldY, seed);
                    float hyp = SampleCoarseHeight(coarseHeight, coarse, qx, qy + cq) + amp * BroadShape(worldX, worldY + d, seed) + mesoAmp * Meso(worldX, worldY + d, seed);
                    float hym = SampleCoarseHeight(coarseHeight, coarse, qx, qy - cq) + amp * BroadShape(worldX, worldY - d, seed) + mesoAmp * Meso(worldX, worldY - d, seed);
                    float gx = (float)((hxp - hxm) / (2.0 * d)), gy = (float)((hyp - hym) / (2.0 * d));
                    // 谷底（くぼんだ所）は両側の筋がぶつかって窪みになるので、土砂が埋めたように筋を消す
                    float concave = (float)((hxp + hxm + hyp + hym - 4f * h0) / (d * d));
                    mlConcavity = concave;
                    gullyIn *= 1f - RegionNoise.Smooth(0f, GullyValleyFade, concave);
                    float slope = (float)Math.Sqrt(gx * gx + gy * gy);
                    mlSlope = slope;
                    mlUpslope = slope;
                    if (slope > 1e-4f)
                    {
                        if (useErosion)
                        {
                            RegionErosionFilter.Evaluate(worldX, worldY, gx, gy, seed, out float erosionDelta, out float sedM);
                            height += gullyIn * erosionDelta;
                            mlSediment = gullyIn * sedM;
                        }
                        else
                        {
                            float ux = gx / slope, uy = gy / slope;
                            // 筋の深さは、筋に沿って下る間に変わる量が斜面の下りより小さくなるよう斜面に比例させる
                            // （そうしないと谷底に水の抜けない窪みができる）。上限は GullyM
                            float wave2 = GullyWaveM * 0.42f, wave3 = GullyWaveM * 0.18f;
                            float a1 = Math.Min(GullyM, GullySlopeK * slope * GullyWaveM);
                            float a2 = Math.Min(GullyFine2 * GullyM, GullySlopeK * slope * wave2);
                            float a3 = Math.Min(GullyFine3 * GullyM, GullySlopeK * slope * wave3);
                            float g1 = Gullies(worldX, worldY, ux, uy, GullyWaveM, seed + 231u);
                            float g2 = Gullies(worldX, worldY, ux, uy, wave2, seed + 232u);
                            float g3 = a3 > 0.05f ? Gullies(worldX, worldY, ux, uy, wave3, seed + 233u) : 1f;
                            // 谷底を V 字に、尾根を丸く（cos の谷側を深く）
                            height += gullyIn * (a1 * Valley(g1) + a2 * Valley(g2) + a3 * Valley(g3));
                        }
                    }
                }
            }
            height = Math.Max(0.1f, height);
            if (MultilayerTerrain && region != null)
            {
                SampleGroundClimate(region, worldX, worldY, seed, qx, qy, out float mlTemp, out float mlMoist, out float mlFlow);
                float erod = RegionSurfaceState.SampleErodibility(region, qx, qy);
                float riverThresh = RegionGenerator.RiverThreshold(region);
                height = RegionMultilayerTerrain.Synthesize(
                    height, mlSlope, mlConcavity, mlUpslope, mlSediment,
                    mlTemp, mlMoist, mlFlow, riverThresh,
                    erod, region.Spec.ErosionStrength, reliefMaskVal, coastRamp,
                    worldX, worldY, seed, out _, out _);
            }
            float resolved = midShare > 0f ? height + (midHeight - height) * midShare : height;
            TerrainEditor.TerrainEditSession editSession = applyEdit ? ActiveEditSession : null;
            return editSession != null ? editSession.ApplyOverlayHeight(worldX, worldY, resolved) : resolved;
        }

        // 全距離で同じ位置を歪めて双三次で読む。流量の尖った値が格子状の緑の塊にならないようにする（VCQ-001）。
        private static void SampleGroundClimate(RegionData region, double worldX, double worldY, uint seed,
            float qx, float qy, out float temperature, out float moisture, out float flow)
        {
            EdgeWarp(worldX, worldY, seed, out float ex, out float ey);
            int n = region.Resolution;
            temperature = SampleCoarseHeight(region.Temperature, n, qx + ex, qy + ey);
            moisture = SampleCoarseHeight(region.Moisture, n, qx + ex, qy + ey);
            flow = Math.Max(0f, SampleCoarseHeight(region.Flow, n, qx + ex, qy + ey));
        }

        /// <summary>遠景の地形と、近景と同じ縮尺の地表色を作る。</summary>
        private static RegionData BuildFarData(RegionData region, double minEastM, double minSouthM,
            float sizeMeters, int n, float nearCell, out Func<int, int, float> sampleOutside, out RegionChunkWater waterOut,
            out Func<double, double, float, float> sampleDetailHeight)
        {
            float cell = sizeMeters / (n - 1);
            var data = NewWindow(region, minEastM, minSouthM, n, cell);

            int coarse = region.Resolution;
            float coarseCell = region.CellMeters;
            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            // 遠景も中景・近景と同じ起伏の式で高さを作る。補間だけだと、細かい輪との境で数十 m の差を
            // 遠景の1マスで埋める壁（切れ目に見える段）ができていた（2026-12-20 探索 v1 の所見）
            Func<double, double, float> heightAt = (worldX, worldY) =>
            {
                WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);
                return DetailHeight(SampleCoarseHeight(region.Height, coarse, qx, qy), region.Height, coarse, qx, qy, worldX, worldY, seed, coarseCell, region);
            };
            sampleOutside = (x, y) => heightAt(minEastM + x * (double)cell, minSouthM + y * (double)cell);
            sampleDetailHeight = (east, south, _) => heightAt(east, south);
            // 生物群を決める傾きは、近景と同じ歩幅・同じ川床と湖底の高さで取る
            float biomeStep = nearCell;
            // 川筋は近景の幅で地表色だけに反映し、遠景の地形と湖の水面は変えない。
            RegionDetailBuilder.WaterWindow window = WaterChannels
                ? RegionDetailBuilder.BuildWaterWindow(region, minEastM, minSouthM, sizeMeters, rivers: true)
                : null;
            float riverThreshold = RegionGenerator.RiverThreshold(region);
            data.WaterCoverage = new float[n * n];

            float GroundAt(double worldX, double worldY)
            {
                WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);
                float ground = DetailHeight(SampleCoarseHeight(region.Height, coarse, qx, qy), region.Height, coarse, qx, qy,
                    worldX, worldY, seed, coarseCell, region);
                if (window != null && !window.Empty)
                    RegionDetailBuilder.SampleWater(window, qx, qy, nearCell, ref ground, out _, out _, out _, out _, out _);
                return Math.Max(0f, ground);
            }

            float[] groundSlope = data.FarGroundSlope = new float[n * n];
            for (int i = 0; i < groundSlope.Length; i++) groundSlope[i] = float.NaN;
            bool useStateFar = RegionSurfaceState.Enabled;
            Func<double,double,float> materialHeight = heightAt;
            if (useStateFar && ActiveEditSession != null)
                materialHeight = new RegionDetailGroundSampler(region).UneditedHeightAt;
            if (useStateFar)
            {
                data.Exposure = new float[n * n];
                data.Soil = new float[n * n];
                data.Debris = new float[n * n];
                data.Wetness = new float[n * n];
            }
            if (MidTerrain != null) MidTerrain.Warm(minEastM, minSouthM, sizeMeters);
            Parallel.For(0, n, y =>
            {
                float gy = (float)((minSouthM + y * (double)cell) / coarseCell - 0.5);
                double worldY = minSouthM + y * (double)cell;
                for (int x = 0; x < n; x++)
                {
                    int idx = x + y * n;
                    float gx = (float)((minEastM + x * (double)cell) / coarseCell - 0.5);
                    double worldX = minEastM + x * (double)cell;
                    WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);
                    float baseH = SampleCoarseHeight(region.Height, coarse, qx, qy);
                    float h = DetailHeight(baseH, region.Height, coarse, qx, qy, worldX, worldY, seed, coarseCell, region);
                    data.Height[idx] = h;
                    float ground = h;
                    SampleGroundClimate(region, worldX, worldY, seed, qx, qy,
                        out data.Temperature[idx], out data.Moisture[idx], out data.Flow[idx]);
                    if (window != null && !window.Empty)
                    {
                        var kind = RegionDetailBuilder.SampleWater(window, qx, qy, nearCell, ref ground,
                            out float level, out _, out _, out _, out data.WaterCoverage[idx]);
                        if (kind == RegionWaterKind.Lake) data.LakeDepth[idx] = Math.Max(0.05f, level - ground);
                    }
                    else if (baseH > 0f)
                    {
                        float lake = SampleCoarseBilinear(region.LakeDepth, coarse, qx, qy);
                        if (lake > 0.05f) data.LakeDepth[idx] = lake;
                        else if (data.Flow[idx] > riverThreshold)
                            data.WaterCoverage[idx] = Math.Min(1f, data.Flow[idx] / (riverThreshold * 3f));
                    }
                    int sx = ClampInt((int)Math.Floor(gx + 0.5f), 0, coarse - 1);
                    int sy = ClampInt((int)Math.Floor(gy + 0.5f), 0, coarse - 1);
                    int src = sx + sy * coarse;
                    data.Area[idx] = region.Area[src];
                    if (useStateFar && h > 0f && data.LakeDepth[idx] <= 0f)
                    {
                        RegionSurfaceState st = RegionSurfaceState.EvaluateAt(region, worldX, worldY, materialHeight, out _);
                        TerrainEditor.TerrainEditSession editOverlay = ActiveEditSession;
                        if (editOverlay != null) editOverlay.ApplyOverlaySurface(worldX, worldY, ref st);
                        float qExp = RegionSurfaceState.QuantizeRock(st.Exposure);
                        data.Exposure[idx] = qExp;
                        data.Soil[idx] = st.Soil;
                        data.Debris[idx] = st.Debris;
                        data.Wetness[idx] = st.Wetness;
                        // Use the same pre-edit climate elevation as the detail rings.
                        float climateHeight = editOverlay == null ? h : materialHeight(worldX,worldY);
                        data.Biome[idx] = RegionGenerator.LandBiomeWithExposure(data.Temperature[idx], data.Moisture[idx], climateHeight, qExp);
                    }
                    else if (ground <= 0f) data.Biome[idx] = RegionBiome.Ocean;
                    else if (data.LakeDepth[idx] > 0f) data.Biome[idx] = RegionBiome.Lake;
                    else if (data.WaterCoverage[idx] > 0.5f) data.Biome[idx] = RegionBiome.River;
                    else
                    {
                        // 近景（BuildDetailData）と同じ判定。広域の升の生物群をそのまま使うと、約 250 m の四角で近景と食い違う
                        float gradX = (GroundAt(worldX + biomeStep, worldY) - GroundAt(worldX - biomeStep, worldY)) / (2f * biomeStep);
                        float gradY = (GroundAt(worldX, worldY + biomeStep) - GroundAt(worldX, worldY - biomeStep)) / (2f * biomeStep);
                        float slope = groundSlope[idx] = (float)Math.Sqrt(gradX * gradX + gradY * gradY);
                        data.Biome[idx] = RegionGenerator.LandBiome(data.Temperature[idx], data.Moisture[idx], slope, ground);
                    }
                }
            });

            // 遠景は湖だけ水面を持つ（地形は広域の補間のままで、湖底と水位の交わりが岸になる）
            waterOut = null;
            if (window != null && window.HasLakes)
            {
                var surface = new RegionChunkWater(n);
                for (int y = 0; y < n; y++)
                {
                    float gy = (float)((minSouthM + y * (double)cell) / coarseCell - 0.5);
                    for (int x = 0; x < n; x++)
                    {
                        float gx = (float)((minEastM + x * (double)cell) / coarseCell - 0.5);
                        int idx = x + y * n;
                        float level = RegionDetailBuilder.SampleLakeLevel(window, gx, gy, out bool inside);
                        surface.Level[idx] = level;
                        if (inside && data.Height[idx] > 0f) surface.Kind[idx] = RegionWaterKind.Lake;
                    }
                }
                waterOut = Finish(surface);
            }
            return data;
        }

        /// <summary>
        /// 高速メッシュ構築（CPU BakeSun/BakeSky を省略し、法線ベースの簡易空開け度と外周スカートを付与）。
        /// </summary>
        private static RegionLookPart BuildMeshPart(string name, RegionData data, float cell, float skirtDepth,
            Func<int, int, float> sampleOutside)
        {
            int n = data.Resolution;
            float[] height = data.Height;
            int gridVerts = n * n;
            bool hasSkirt = skirtDepth > 0f;
            int skirtVerts = hasSkirt ? 4 * n : 0;
            int totalVerts = gridVerts + skirtVerts;

            var positions = new float[totalVerts * 3];
            var normals = new float[totalVerts * 3];
            var uv = new float[totalVerts * 2];
            var sun = new float[totalVerts];
            var sky = new float[totalVerts];
            var rock = new float[totalVerts];
            var tint = new float[totalVerts];

            float invNMinus1 = 1f / (n - 1);

            Parallel.For(0, n, j =>
            {
                for (int i = 0; i < n; i++)
                {
                    int v = i + j * n;
                    float h = height[v] > 0f ? height[v] : 0f;
                    positions[v * 3] = i * cell;
                    positions[v * 3 + 1] = h;
                    positions[v * 3 + 2] = j * cell;

                    float hL = Math.Max(0f, i > 0 ? height[v - 1] : sampleOutside(-1, j));
                    float hR = Math.Max(0f, i < n - 1 ? height[v + 1] : sampleOutside(n, j));
                    float hU = Math.Max(0f, j > 0 ? height[v - n] : sampleOutside(i, -1));
                    float hD = Math.Max(0f, j < n - 1 ? height[v + n] : sampleOutside(i, n));
                    float slopeX = (hR - hL) / (2f * cell);
                    float slopeZ = (hD - hU) / (2f * cell);
                    float invLen = 1f / (float)Math.Sqrt(slopeX * slopeX + 1f + slopeZ * slopeZ);
                    float nx = -slopeX * invLen;
                    float ny = invLen;
                    float nz = -slopeZ * invLen;

                    normals[v * 3] = nx;
                    normals[v * 3 + 1] = ny;
                    normals[v * 3 + 2] = nz;
                    uv[v * 2] = i * invNMinus1;
                    uv[v * 2 + 1] = j * invNMinus1;

                    // CPU レイマーチング影を省略し、GPU 光源/影に委ねる（急斜面ほど岩肌・やや暗め）
                    sun[v] = 1f;
                    sky[v] = 0.72f + 0.28f * ny;
                    if (data.UsesVertexRock && data.Exposure != null)
                    {
                        rock[v] = data.Exposure[v];
                    }
                    else
                    {
                        float slopeMag = (float)Math.Sqrt(slopeX * slopeX + slopeZ * slopeZ);
                        rock[v] = data.RockWeight(v, RegionNoise.Smooth(0.45f, 1.05f, slopeMag));
                    }
                    tint[v] = 0.5f;
                }
            });

            int gridQuads = (n - 1) * (n - 1);
            int skirtQuads = hasSkirt ? 4 * (n - 1) : 0;
            var indices = new int[(gridQuads + skirtQuads) * 6];
            int t = 0;

            for (int j = 0; j < n - 1; j++)
            {
                for (int i = 0; i < n - 1; i++)
                {
                    int a = i + j * n;
                    int b = a + 1;
                    int c = a + n;
                    int d = c + 1;
                    if (Math.Abs(positions[a * 3 + 1] - positions[d * 3 + 1]) <= Math.Abs(positions[b * 3 + 1] - positions[c * 3 + 1]))
                    {
                        indices[t++] = a; indices[t++] = b; indices[t++] = d;
                        indices[t++] = a; indices[t++] = d; indices[t++] = c;
                    }
                    else
                    {
                        indices[t++] = a; indices[t++] = b; indices[t++] = c;
                        indices[t++] = b; indices[t++] = d; indices[t++] = c;
                    }
                }
            }

            if (hasSkirt)
            {
                int sv = gridVerts;
                // 4辺: North (j=0), South (j=n-1), West (i=0), East (i=n-1)
                AddSkirtEdge(positions, normals, uv, sun, sky, rock, tint, indices, ref sv, ref t,
                    n, skirtDepth, k => k, false);
                AddSkirtEdge(positions, normals, uv, sun, sky, rock, tint, indices, ref sv, ref t,
                    n, skirtDepth, k => k + (n - 1) * n, true);
                AddSkirtEdge(positions, normals, uv, sun, sky, rock, tint, indices, ref sv, ref t,
                    n, skirtDepth, k => k * n, true);
                AddSkirtEdge(positions, normals, uv, sun, sky, rock, tint, indices, ref sv, ref t,
                    n, skirtDepth, k => (n - 1) + k * n, false);
            }

            return new RegionLookPart
            {
                Name = name,
                Data = data,
                Positions = positions,
                Normals = normals,
                Uv = uv,
                Indices = indices,
                Sun = sun,
                Sky = sky,
                Rock = rock,
                Tint = tint,
            };
        }

        private static void AddSkirtEdge(float[] positions, float[] normals, float[] uv,
            float[] sun, float[] sky, float[] rock, float[] tint, int[] indices,
            ref int sv, ref int t, int n, float skirtDepth, Func<int, int> borderIndex, bool flipWinding)
        {
            int startSv = sv;
            for (int k = 0; k < n; k++)
            {
                int b = borderIndex(k);
                positions[sv * 3] = positions[b * 3];
                positions[sv * 3 + 1] = positions[b * 3 + 1] - skirtDepth;
                positions[sv * 3 + 2] = positions[b * 3 + 2];
                normals[sv * 3] = normals[b * 3];
                normals[sv * 3 + 1] = normals[b * 3 + 1];
                normals[sv * 3 + 2] = normals[b * 3 + 2];
                uv[sv * 2] = uv[b * 2];
                uv[sv * 2 + 1] = uv[b * 2 + 1];
                sun[sv] = sun[b];
                sky[sv] = sky[b];
                rock[sv] = rock[b];
                tint[sv] = tint[b];
                sv++;
            }

            for (int k = 0; k < n - 1; k++)
            {
                int b0 = borderIndex(k);
                int b1 = borderIndex(k + 1);
                int s0 = startSv + k;
                int s1 = startSv + k + 1;
                if (!flipWinding)
                {
                    indices[t++] = b0; indices[t++] = s0; indices[t++] = s1;
                    indices[t++] = b0; indices[t++] = s1; indices[t++] = b1;
                }
                else
                {
                    indices[t++] = b0; indices[t++] = s1; indices[t++] = s0;
                    indices[t++] = b0; indices[t++] = b1; indices[t++] = s1;
                }
            }
        }

        internal static float SampleCoarseBilinear(float[] values, int n, float x, float y)
        {
            if (x < 0f) x = 0f; else if (x > n - 1) x = n - 1;
            if (y < 0f) y = 0f; else if (y > n - 1) y = n - 1;
            int x0 = (int)x;
            int y0 = (int)y;
            if (x0 > n - 2) x0 = n - 2;
            if (y0 > n - 2) y0 = n - 2;
            float fx = x - x0;
            float fy = y - y0;
            int i = x0 + y0 * n;
            float top = values[i] + (values[i + 1] - values[i]) * fx;
            float bottom = values[i + n] + (values[i + n + 1] - values[i + n]) * fx;
            return top + (bottom - top) * fy;
        }

        /// <summary>
        /// 地面の高さの土台。粗い格子の値を Catmull-Rom の双三次で補間する（格子点の値はそのまま通り、傾きも連続）。
        /// 双線形だと傾きが格子の線で折れ、山肌に 250 m 間隔の直線の折れ目として見えていた（品質の盤の
        /// terrain.relief.grid_crease、VCQ-002）。行き過ぎは 1 次元ごとに区間の両端の値で止める。
        /// 地面の高さに使う所（近景・中景・遠景・植生・道）はすべてこれを使い、同じ場所で同じ高さにする。
        /// </summary>
        internal static float SampleCoarseHeight(float[] values, int n, float x, float y)
        {
            if (x < 0f) x = 0f; else if (x > n - 1) x = n - 1;
            if (y < 0f) y = 0f; else if (y > n - 1) y = n - 1;
            int x0 = Math.Min((int)x, n - 2);
            int y0 = Math.Min((int)y, n - 2);
            float fx = x - x0;
            float fy = y - y0;
            int xa = Math.Max(x0 - 1, 0), xb = x0, xc = x0 + 1, xd = Math.Min(x0 + 2, n - 1);
            float r0 = 0f, r1 = 0f, r2 = 0f, r3 = 0f;
            for (int j = 0; j < 4; j++)
            {
                int row = ClampInt(y0 - 1 + j, 0, n - 1) * n;
                float r = CatmullRomBounded(values[xa + row], values[xb + row], values[xc + row], values[xd + row], fx);
                if (j == 0) r0 = r; else if (j == 1) r1 = r; else if (j == 2) r2 = r; else r3 = r;
            }
            return CatmullRomBounded(r0, r1, r2, r3, fy);
        }

        /// <summary>
        /// 1 次元の Catmull-Rom を区間の両端（p1・p2）の間に止める。止める範囲は区間の両端だけで決まるので、
        /// 升をまたいでも値は連続する（周り 16 マスの範囲で止めると、升の境で範囲が入れ替わって最大 8.6 m 跳んだ。
        /// 2026-12-20 探索 v1 fix8 の K1）。新しい山頂・窪みも作らない。
        /// </summary>
        /// <summary>
        /// 単調な 3 次エルミート補間（Fritsch–Carlson）。各点の傾きは両隣だけで決まり、山・谷の点では 0、
        /// 割線の 3 倍までに抑えるので、区間の両端の値を超えず（行き過ぎない）、傾きも区間の境で連続する。
        /// 値を区間の範囲で切る方式は、切り始める所で斜面が折れ、粗い格子に沿った縦横の筋になっていた（2026-12-20）。
        /// </summary>
        private static float CatmullRomBounded(float p0, float p1, float p2, float p3, float t)
        {
            float d0 = p1 - p0, d1 = p2 - p1, d2 = p3 - p2;
            float m1 = MonotoneTangent(d0, d1), m2 = MonotoneTangent(d1, d2);
            float t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * p1 + (t3 - 2f * t2 + t) * m1 + (-2f * t3 + 3f * t2) * p2 + (t3 - t2) * m2;
        }

        private static float MonotoneTangent(float before, float after)
        {
            if (before * after <= 0f) return 0f;
            float m = 0.5f * (before + after);
            float limit = 3f * Math.Min(Math.Abs(before), Math.Abs(after));
            return m > limit ? limit : (m < -limit ? -limit : m);
        }

        private static float CatmullRom(float p0, float p1, float p2, float p3, float t)
        {
            return p1 + 0.5f * t * (p2 - p0 + t * (2f * p0 - 5f * p1 + 4f * p2 - p3 + t * (3f * (p1 - p2) + p3 - p0)));
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<float[], float[]> CoarseReliefCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<float[], float[]>();

        /// <summary>
        /// <see cref="CoarseRelief"/> を高さと同じ双三次で補間する（起伏の振幅に掛かるので、双線形だと振幅の傾きが
        /// 格子の線で折れ、ノイズ×振幅の折れ目になる）。各マスの値は格子ごとに一度だけ作る。
        /// </summary>
        internal static float CoarseReliefSmooth(float[] h, int n, float x, float y)
        {
            float[] relief = CoarseReliefCache.GetValue(h, a =>
            {
                var r = new float[n * n];
                for (int yy = 0; yy < n; yy++)
                for (int xx = 0; xx < n; xx++)
                    r[xx + yy * n] = CoarseRelief(a, n, xx, yy);
                return r;
            });
            return SampleCoarseHeight(relief, n, x, y);
        }

        internal static float CoarseRelief(float[] h, int n, int x, int y)
        {
            float here = h[x + y * n];
            if (here <= 0f) return 0f;
            float most = 0f;
            if (x > 0) most = Math.Max(most, Math.Abs(here - Math.Max(0f, h[x - 1 + y * n])));
            if (x < n - 1) most = Math.Max(most, Math.Abs(here - Math.Max(0f, h[x + 1 + y * n])));
            if (y > 0) most = Math.Max(most, Math.Abs(here - Math.Max(0f, h[x + (y - 1) * n])));
            if (y < n - 1) most = Math.Max(most, Math.Abs(here - Math.Max(0f, h[x + (y + 1) * n])));
            return most;
        }

        private static int ClampInt(int v, int min, int max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }
}
