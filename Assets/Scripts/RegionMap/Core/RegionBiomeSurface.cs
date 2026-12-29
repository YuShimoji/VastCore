using System;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// バイオーム別の 3D 地形表面・崖色・植生色調・Props 環境順応（GroundColor / MossMask / TopDust）の純粋データ定義。
    /// RegionMapPreview（.NET 9 コンソール）からもコンパイルされるため UnityEngine には依存しない。
    /// </summary>
    public sealed class RegionBiomeSurfaceProfile
    {
        public RegionBiome Biome;
        public bool UsesSandstonePipeline;

        public float CliffR = 0.77f, CliffG = 0.45f, CliffB = 0.30f;
        public float GroundSkirtR = 0.72f, GroundSkirtG = 0.56f, GroundSkirtB = 0.40f;
        public float MossR = 0.22f, MossG = 0.34f, MossB = 0.14f;
        public float PlantTintR = 1f, PlantTintG = 1f, PlantTintB = 1f;

        public float TopDustScale = 1f;
        public float MossMaskScale = 0f;

        public float DetailStrength = 1f;
        public float GroundPhotoColor = 0.56f;
        public float GroundPatchStrength;
        public float NormalStrength = 1f;
        public float DefaultRoughness = 0.88f;
        public float SpecularStrength = 0.12f;

        public bool GroundUsesLoam;
        public float GroundTileMetres = 2.6f;

        public float SubsoilTileMetres = 2.2f;

        public float CliffTileMetres = 2.4f;
    }

    /// <summary>
    /// RegionBiome に応じた 3D 表面プロファイル解決と、頂点ごとのバイオーム表面チャンネル計算。
    /// </summary>
    public static class RegionBiomeSurface
    {

        public static RegionBiomeSurfaceProfile ProfileFor(RegionBiome biome)
        {
            switch (biome)
            {
                case RegionBiome.Grassland:
                    return new RegionBiomeSurfaceProfile
                    {
                        Biome = RegionBiome.Grassland,
                        UsesSandstonePipeline = false,
                        CliffR = 0.42f, CliffG = 0.43f, CliffB = 0.39f,
                        GroundSkirtR = 0.34f, GroundSkirtG = 0.41f, GroundSkirtB = 0.24f,
                        MossR = 0.22f, MossG = 0.34f, MossB = 0.14f,
                        PlantTintR = 0.58f, PlantTintG = 0.80f, PlantTintB = 0.56f,
                        TopDustScale = 0.08f,
                        MossMaskScale = 1.0f,
                        DetailStrength = 1f,
                        GroundPhotoColor = 0.9f,
                        GroundPatchStrength = 0.65f,
                        NormalStrength = 1.15f,
                        DefaultRoughness = 0.88f,
                        SpecularStrength = 0.12f,
                        GroundTileMetres = 2.4f,
                        SubsoilTileMetres = 2.2f,
                        CliffTileMetres = 2.8f,
                    };
                case RegionBiome.Forest:
                case RegionBiome.Rainforest:
                    return new RegionBiomeSurfaceProfile
                    {
                        Biome = biome,
                        UsesSandstonePipeline = false,
                        CliffR = 0.36f, CliffG = 0.38f, CliffB = 0.34f,
                        GroundSkirtR = biome == RegionBiome.Rainforest ? 0.19f : 0.24f,
                        GroundSkirtG = biome == RegionBiome.Rainforest ? 0.31f : 0.33f,
                        GroundSkirtB = biome == RegionBiome.Rainforest ? 0.17f : 0.19f,
                        MossR = 0.18f, MossG = 0.33f, MossB = 0.13f,
                        PlantTintR = 0.66f, PlantTintG = 0.96f, PlantTintB = 0.64f,
                        TopDustScale = 0.0f,
                        MossMaskScale = biome == RegionBiome.Rainforest ? 1.35f : 1.2f,
                        DetailStrength = 0.85f,
                        NormalStrength = 1.1f,
                        DefaultRoughness = 0.86f,
                        SpecularStrength = 0.14f,
                        GroundTileMetres = 2.4f,
                        SubsoilTileMetres = 2.0f,
                        CliffTileMetres = 2.8f,
                    };
                case RegionBiome.Savanna:
                    return new RegionBiomeSurfaceProfile
                    {
                        Biome = RegionBiome.Savanna,
                        UsesSandstonePipeline = false,
                        CliffR = 0.58f, CliffG = 0.46f, CliffB = 0.35f,
                        GroundSkirtR = 0.48f, GroundSkirtG = 0.44f, GroundSkirtB = 0.27f,
                        MossR = 0.28f, MossG = 0.35f, MossB = 0.16f,
                        PlantTintR = 0.96f, PlantTintG = 0.92f, PlantTintB = 0.72f,
                        TopDustScale = 0.45f,
                        MossMaskScale = 0.10f,
                        DetailStrength = 0.78f,
                        NormalStrength = 1.0f,
                        DefaultRoughness = 0.90f,
                        SpecularStrength = 0.10f,
                        GroundTileMetres = 2.6f,
                        SubsoilTileMetres = 2.2f,
                        CliffTileMetres = 2.8f,
                    };
                case RegionBiome.Taiga:
                case RegionBiome.Tundra:
                    return new RegionBiomeSurfaceProfile
                    {
                        Biome = biome,
                        UsesSandstonePipeline = false,
                        CliffR = 0.45f, CliffG = 0.46f, CliffB = 0.47f,
                        GroundSkirtR = biome == RegionBiome.Taiga ? 0.27f : 0.42f,
                        GroundSkirtG = biome == RegionBiome.Taiga ? 0.33f : 0.40f,
                        GroundSkirtB = biome == RegionBiome.Taiga ? 0.24f : 0.33f,
                        MossR = 0.24f, MossG = 0.34f, MossB = 0.18f,
                        PlantTintR = biome == RegionBiome.Taiga ? 0.66f : 0.80f,
                        PlantTintG = biome == RegionBiome.Taiga ? 0.86f : 0.82f,
                        PlantTintB = biome == RegionBiome.Taiga ? 0.66f : 0.68f,
                        TopDustScale = biome == RegionBiome.Taiga ? 0.04f : 0.12f,
                        MossMaskScale = biome == RegionBiome.Taiga ? 0.90f : 0.35f,
                        DetailStrength = 0.72f,
                        NormalStrength = 0.95f,
                        DefaultRoughness = 0.90f,
                        SpecularStrength = 0.10f,
                        GroundTileMetres = 2.5f,
                        SubsoilTileMetres = 2.2f,
                        CliffTileMetres = 2.8f,
                    };
                case RegionBiome.Coast:
                case RegionBiome.Rock:
                case RegionBiome.Snow:
                    return new RegionBiomeSurfaceProfile
                    {
                        Biome = biome,
                        UsesSandstonePipeline = false,
                        CliffR = biome == RegionBiome.Snow ? 0.72f : (biome == RegionBiome.Coast ? 0.56f : 0.45f),
                        CliffG = biome == RegionBiome.Snow ? 0.75f : (biome == RegionBiome.Coast ? 0.52f : 0.44f),
                        CliffB = biome == RegionBiome.Snow ? 0.80f : (biome == RegionBiome.Coast ? 0.46f : 0.41f),
                        GroundSkirtR = biome == RegionBiome.Snow ? 0.82f : (biome == RegionBiome.Coast ? 0.62f : 0.45f),
                        GroundSkirtG = biome == RegionBiome.Snow ? 0.84f : (biome == RegionBiome.Coast ? 0.56f : 0.44f),
                        GroundSkirtB = biome == RegionBiome.Snow ? 0.88f : (biome == RegionBiome.Coast ? 0.44f : 0.41f),
                        MossR = 0.24f, MossG = 0.34f, MossB = 0.16f,
                        PlantTintR = 0.82f, PlantTintG = 0.95f, PlantTintB = 0.74f,
                        TopDustScale = biome == RegionBiome.Snow ? 0f : 0.22f,
                        MossMaskScale = biome == RegionBiome.Coast ? 0.15f : 0.20f,
                        GroundUsesLoam = true,
                        DetailStrength = biome == RegionBiome.Snow ? 0.35f : 0.65f,
                        NormalStrength = 0.9f,
                        DefaultRoughness = 0.92f,
                        SpecularStrength = 0.08f,
                        GroundTileMetres = 2.4f,
                        SubsoilTileMetres = 2.2f,
                        CliffTileMetres = 2.8f,
                    };
                default:
                    return new RegionBiomeSurfaceProfile
                    {
                        Biome = RegionBiome.Desert,
                        UsesSandstonePipeline = true,
                        CliffR = RegionLookScene.RockRed,
                        CliffG = RegionLookScene.RockGreen,
                        CliffB = RegionLookScene.RockBlue,
                        // Props の砂塵・足元のなじみ（V7）の色。T5 の写真素材の後の灰褐色の礫に合わせる（2026-11-30、DS-011 8.1節。
                        // 前の値 (0.72,0.56,0.40) では瓦礫の欠片の上面が地面より淡いクリーム色に浮いた）
                        GroundSkirtR = 0.65f,
                        GroundSkirtG = 0.49f,
                        GroundSkirtB = 0.36f,
                        PlantTintR = 1f,
                        PlantTintG = 1f,
                        PlantTintB = 1f,
                        TopDustScale = 1f,
                        MossMaskScale = 0f,
                        DetailStrength = 0f,
                        NormalStrength = 0f,
                        DefaultRoughness = 0.92f,
                        SpecularStrength = 0.18f,
                    };
            }
        }

        /// <summary>
        /// 拡大地形の頂点ごとのバイオーム表面チャンネル（TEXCOORD2）を計算する。
        /// x: 草地度合い (0..1), y: 湿り気 (0..1), z: ローム/土露出度合い (0..1), w: バイオーム表面適用重み (0..1)
        /// </summary>
        public static void ComputeTerrainChannels(RegionData data, int i, bool hasSandstone,
            out float grass, out float moisture, out float subsoil, out float weight)
        {
            ComputeTerrainChannels(data, i, hasSandstone, out grass, out moisture, out subsoil, out weight, out _);
        }

        /// <summary>meadow は草原である割合（0..1、TEXCOORD3）。草原の地面の絵と草の葉をこの割合で混ぜる。</summary>
        public static void ComputeTerrainChannels(RegionData data, int i, bool hasSandstone,
            out float grass, out float moisture, out float subsoil, out float weight, out float meadow)
        {
            if (data == null || data.Height == null || i < 0 || i >= data.Height.Length)
            {
                grass = moisture = subsoil = weight = meadow = 0f;
                return;
            }

            float h = data.Height[i];
            float water = data.WaterCoverage != null ? data.WaterCoverage[i] : 0f;
            bool flooded = h <= 0f || (data.LakeDepth != null && data.LakeDepth[i] > 0f) || water >= 0.85f;
            if (flooded)
            {
                grass = moisture = subsoil = weight = meadow = 0f;
                return;
            }

            RegionBiome biome = data.Biome != null && i < data.Biome.Length ? data.Biome[i] : RegionBiome.Desert;
            float dryLand = hasSandstone
                ? (1f - RegionNoise.Clamp01(water)) * RegionNoise.Smooth(0.42f, 0.30f, data.Moisture[i])
                : 0f;

            moisture = RegionNoise.Clamp01((data.Moisture[i] - 0.14f) / 0.46f);
            BlendedSurface(data.Temperature[i], data.Moisture[i], h, hasSandstone, out float veg, out float blendedBase, out meadow);
            float wetFade = 1f - RegionNoise.Clamp01(water);
            float structure = data.StructureCoverage != null ? data.StructureCoverage[i] : 0f;
            float nonUrban = 1f - RegionNoise.Clamp01(structure);

            grass = veg * nonUrban;
            subsoil = RegionNoise.Clamp01(1f - grass * 0.85f);

            // 砂岩表面が支配的な乾いた場所では 0 にして、既存の砂岩描画と 100% 互換を保つ
            float baseWeight = biome == RegionBiome.Ocean || biome == RegionBiome.Lake || biome == RegionBiome.River
                ? 0f
                : blendedBase;

            // 雪の所は焼いた色（雪）のまま。地図の雪（RegionMapRenderer.SatelliteLand）と同じ気温の幅で薄める
            float snow = 1f - RegionNoise.Smooth(-4.5f, 1.5f, data.Temperature[i]);
            weight = baseWeight * wetFade * nonUrban * (1f - dryLand) * (1f - snow);
        }

        // 生物群の判定の入力（気温 ℃・湿り・高さ m）を少しずつずらす 9 組。境の手前と奥の両方を数えて平均する
        private static readonly float[] BlendDt = { 0f, -2.4f, 2.4f, -1.2f, 1.2f, -2.0f, 2.0f, -0.6f, 0.6f };
        private static readonly float[] BlendDm = { 0f, 0.03f, -0.03f, -0.07f, 0.07f, 0.05f, -0.05f, 0.09f, -0.09f };
        private static readonly float[] BlendDh = { 0f, 3f, -3f, -6f, 6f, 1.5f, -1.5f, 4.5f, -4.5f };
        // 海岸と内陸の境（高さ）は、9 組のそれぞれの中でも ±3 m で連続に混ぜる。急な海岸では隣の頂点まで 3 m 以上上がり、
        // 段々のままだと一度に 3 組が切り替わる
        private const float CoastBlend = 3f;

        /// <summary>
        /// 植生の量（0..1）と写真の質感の基の重みを、生物群の境で 1 頂点で跳ばずに漸移させた値。判定の入力を少しずつ
        /// ずらした 9 組の生物群の値の平均（境の帯は気温 ±2.4 ℃・湿り ±0.09 の幅）。世界の値だけで決まり、チャンクに
        /// 依らない（品質の盤 terrain.surface.layer_jump、DS-017 課題1）。傾きは入れない：近景の 2〜8 m の傾きは侵食の筋で
        /// 細かく揺れ、岩の生物群が 1 頂点ずつ切り替わる。急な所の岩はシェーダーの面の傾きと頂点の岩の量（崖の質感）で連続に出す。
        /// </summary>
        public static void BlendedSurface(float temperature, float moisture, float height, bool hasSandstone,
            out float vegetation, out float baseWeight, out float meadow)
        {
            float veg = 0f, weight = 0f, grassland = 0f;
            for (int k = 0; k < BlendDt.Length; k++)
            {
                float t = temperature + BlendDt[k], m = moisture + BlendDm[k];
                float inland = RegionNoise.Clamp01((height + BlendDh[k] - RegionGenerator.CoastHeight) / (2f * CoastBlend) + 0.5f);
                if (inland > 0f) Add(RegionGenerator.LandBiome(t, m, 0f, float.MaxValue), inland);
                if (inland < 1f) Add(RegionGenerator.LandBiome(t, m, 0f, 0f), 1f - inland);
            }

            void Add(RegionBiome b, float share)
            {
                veg += share * BiomeVegetationFactor(b, moisture, temperature);
                if (b == RegionBiome.Grassland) grassland += share;
                // 砂岩の描き方の所は 0（今の砂岩の描画と同じ）、砂漠は 0.65
                bool sandstoneOwned = hasSandstone && (b == RegionBiome.Desert || b == RegionBiome.Rock);
                weight += share * (sandstoneOwned || b == RegionBiome.Snow ? 0f : (b == RegionBiome.Desert && !hasSandstone ? 0.65f : 1f));
            }
            vegetation = veg / BlendDt.Length;
            baseWeight = weight / BlendDt.Length;
            meadow = grassland / BlendDt.Length;
        }

        /// <summary>
        /// 草の葉を植える割合。地面の草原の絵と同じ「草原である割合」で、水の中は 0。岩の生物群かどうかは呼び出し側で見る。
        /// </summary>
        public static float MeadowShareAt(RegionData data, int i)
        {
            if (data.Height[i] <= 0f || (data.LakeDepth != null && data.LakeDepth[i] > 0f) || !IsLandBiome(data.Biome[i])) return 0f;
            BlendedSurface(data.Temperature[i], data.Moisture[i], data.Height[i], data.MesaContactHeight != null, out _, out _, out float meadow);
            return meadow;
        }

        /// <summary>
        /// チャンクが地表の写真の質感（芝・土・崖）を貼るか。全部のチャンクが同じ組と同じ値（<see cref="BlendSurfaceProfile"/>）で
        /// 貼り、頂点ごとの重み（<see cref="ComputeTerrainChannels"/>）で混ぜる（チャンクの辺で切り替えない）。砂岩の描き方の所は
        /// 頂点の重みが 0 なので今の砂岩の描画のまま。
        /// </summary>
        public static bool ChunkBindsSurface(RegionChunkData chunk)
        {
            return chunk != null && chunk.TerrainData != null;
        }

        /// <summary>
        /// 写真の質感を貼るチャンクが共通に使う値。草原の値のうち、写真の色を混ぜる割合だけ 0.3 に下げる：色は地図の焼いた色
        /// （気候で連続に変わる）を主にし、写真は粒と明暗を足す。草原の 0.9 のままだと森も凍土も同じ芝の緑になる。
        /// </summary>
        public static RegionBiomeSurfaceProfile BlendSurfaceProfile()
        {
            RegionBiomeSurfaceProfile profile = ProfileFor(RegionBiome.Grassland);
            profile.GroundPhotoColor = 0.3f;
            return profile;
        }

        internal static float BiomeVegetationFactor(RegionBiome biome, float moisture, float temperature)
        {
            switch (biome)
            {
                case RegionBiome.Grassland:
                    return 0.72f + 0.28f * RegionNoise.Smooth(0.18f, 0.45f, moisture);
                case RegionBiome.Forest:
                case RegionBiome.Rainforest:
                    return 0.85f + 0.15f * RegionNoise.Smooth(0.35f, 0.75f, moisture);
                case RegionBiome.Savanna:
                    return 0.42f + 0.30f * RegionNoise.Smooth(0.18f, 0.45f, moisture);
                case RegionBiome.Taiga:
                    return 0.58f + 0.25f * RegionNoise.Smooth(0.25f, 0.60f, moisture);
                case RegionBiome.Tundra:
                    return 0.28f + 0.22f * RegionNoise.Smooth(0.20f, 0.50f, moisture);
                case RegionBiome.Coast:
                    return temperature > 6f ? 0.35f * RegionNoise.Smooth(0.15f, 0.45f, moisture) : 0.18f;
                case RegionBiome.Rock:
                case RegionBiome.Snow:
                case RegionBiome.Desert:
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// 拡大地形の中心付近から代表バイオーム（陸があれば陸を優先）を判定する。
        /// </summary>
        public static RegionBiome ResolvePrimaryBiome(RegionData data, float localCenterX, float localCenterZ, float cellMeters)
        {
            if (data == null || data.Biome == null || data.Biome.Length == 0) return RegionBiome.Desert;
            int n = data.Resolution;
            int cx = ClampInt((int)Math.Round(localCenterX / Math.Max(0.01f, cellMeters)), 0, n - 1);
            int cz = ClampInt((int)Math.Round(localCenterZ / Math.Max(0.01f, cellMeters)), 0, n - 1);
            RegionBiome centerBiome = data.Biome[cx + cz * n];
            if (data.MesaContactHeight != null && (centerBiome == RegionBiome.Desert || centerBiome == RegionBiome.Rock) && data.Moisture[cx + cz * n] < 0.34f)
                return RegionBiome.Desert;
            if (IsLandBiome(centerBiome)) return centerBiome;

            // 中心が川・湖・海のときは周囲半径から代表の陸バイオームを拾う
            var counts = new int[16];
            int radius = Math.Max(4, n / 32);
            int bestBiome = (int)centerBiome;
            int bestCount = 0;
            for (int dz = -radius; dz <= radius; dz += 2)
            {
                int z = cz + dz;
                if (z < 0 || z >= n) continue;
                for (int dx = -radius; dx <= radius; dx += 2)
                {
                    int x = cx + dx;
                    if (x < 0 || x >= n) continue;
                    RegionBiome b = data.Biome[x + z * n];
                    if (!IsLandBiome(b)) continue;
                    int idx = (int)b;
                    counts[idx]++;
                    if (counts[idx] > bestCount)
                    {
                        bestCount = counts[idx];
                        bestBiome = idx;
                    }
                }
            }
            return (RegionBiome)bestBiome;
        }

        /// <summary>
        /// 原点 <paramref name="metres"/> での地面の写真の位相（絵の周期で割った余り、0〜1）。世界座標は 20 万 m に届き、
        /// 32 ビットのまま縮尺を掛けると写真が 1.6 cm の升目になるので、余りだけを倍精度で出してシェーダーへ渡す。
        /// </summary>
        public static float PhotoPhase(double metres, double repeatsPerMetre)
        {
            double turns = metres * repeatsPerMetre;
            return (float)(turns - Math.Floor(turns));
        }

        /// <summary>
        /// ストリーミングのチャンクが地表の素材に使うバイオーム。草原が少しでも入るチャンクは草原の地表を持ち、
        /// 草の被覆は頂点ごとの草地度合いで混ぜる。中心の1点で決めると、隣のチャンクとの境に直線の継ぎ目が出る。
        /// </summary>
        public static RegionBiome ChunkSurfaceBiome(RegionData data, RegionBiome primary)
        {
            if (primary == RegionBiome.Grassland || data == null || data.Biome == null) return primary;
            int grassland = 0;
            for (int i = 0; i < data.Biome.Length; i++)
                if (data.Biome[i] == RegionBiome.Grassland) grassland++;
            return grassland * 100 >= data.Biome.Length ? RegionBiome.Grassland : primary;
        }

        // RegionBiomeSurface.hlsl の meadowMask。BindGround はチャンクの生物群に依らず有効で、混ぜる量は頂点の草原の割合だけで決まる。
        internal static float MeadowMask(bool enabled, float meadow) =>
            enabled ? RegionNoise.Clamp01(meadow) : 0f;

        /// <summary>地表の素材の種類の数（重みの配列の長さ）。</summary>
        public const int SurfaceMaterialCount = 16;

        /// <summary>
        /// チャンクの頂点 (vx, vz) で、生物群によって変わる地表の素材の重み（合計 1）。0 芝・1 土・2 焼いた色だけ・3 草原の絵。
        /// シェーダー（RegionBiomeSurface.hlsl）と同じく、写真の質感の重みは頂点の weight、芝と土は草地の量で分ける。
        /// 傾きで出る崖（岩）は生物群に依らないので含めない。品質の盤の surface.layer_jump・transition_width はこの値で
        /// 測る（DS-017 課題1）。
        /// </summary>
        public static void SurfaceWeightsAt(RegionChunkData chunk, int vx, int vz, float[] weights)
        {
            Array.Clear(weights, 0, weights.Length);
            int i = vx + vz * chunk.Resolution;
            float textured = 0f, grass = 0f, meadowShare = 0f;
            if (ChunkBindsSurface(chunk) && chunk.TerrainData != null)
                ComputeTerrainChannels(chunk.TerrainData, i, chunk.TerrainData.MesaContactHeight != null,
                    out grass, out _, out _, out textured, out meadowShare);
            float meadow = MeadowMask(ChunkBindsSurface(chunk), meadowShare);
            weights[3] = textured * meadow;
            weights[0] = textured * (1f - meadow) * grass;
            weights[1] = textured * (1f - meadow) * (1f - grass);
            weights[2] = 1f - textured;
        }

        /// <summary>頂点が水（海・湖・川）か。水際の切り替わりは自然なので、境の測定から外す。</summary>
        public static bool IsWaterVertex(RegionData data, int i)
        {
            return data.Height[i] <= 0f || (data.LakeDepth != null && data.LakeDepth[i] > 0f) ||
                   (data.WaterCoverage != null && data.WaterCoverage[i] >= 0.5f);
        }

        public static bool IsLandBiome(RegionBiome biome)
        {
            return biome != RegionBiome.Ocean && biome != RegionBiome.River && biome != RegionBiome.Lake;
        }

        private static int ClampInt(int v, int low, int high)
        {
            return v < low ? low : (v > high ? high : v);
        }
    }
}
