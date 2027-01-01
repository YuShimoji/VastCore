using System;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// VGS-026 地形C（多層地形）の地質・層理評価結果。
    /// 地形Cの高さ合成、地形Dの局所岩盤メッシュ（節理・走向・傾斜）、VTE 地形エディターで共用する。
    /// </summary>
    public struct RegionMultilayerGeology
    {
        /// <summary>硬い地層の露頭立ち上がり度（0〜1）。</summary>
        public float StrataRiser;

        /// <summary>その位置に交差している地層の相対硬度（0〜1）。</summary>
        public float StrataHardness;

        /// <summary>地層の硬度差による岩盤の凹凸変位（m）。</summary>
        public float BedrockDeltaMeters;

        /// <summary>硬い地層の交差による表土の局所薄化（0〜1、緩斜面での露頭を許す）。</summary>
        public float SoilThinning;

        /// <summary>地層の走向角（rad、世界座標 East-South 平面）。</summary>
        public float StrikeAngleRad;

        /// <summary>地層の傾斜角（rad）。</summary>
        public float DipAngleRad;

        /// <summary>共役節理の方向角（rad、走向と約75〜85°交差）。</summary>
        public float JointAngleRad;

        /// <summary>層番号（同一層の連続性・色分け判定用）。</summary>
        public int LayerIndex;
    }

    /// <summary>
    /// VGS-026 地形C：地域座標の地層（走向・傾斜・褶曲・硬度差）と表土・崩積の単一合成モデル。
    /// - 既定 OFF（<see cref="RegionChunkBuilder.MultilayerTerrain"/> が true のときのみ有効）。
    /// - 純関数（世界座標と seed のみ依存）のため、512 m 近中遠境界差 0 m・同条件完全再現。
    /// - <see cref="RegionDetailBuilder"/> の地層写像思想と <see cref="RegionSurfaceState"/> を再利用し、
    ///   岩盤高＋崩積厚＋表土厚を一度だけ合成する。
    /// - 厚い表土の緩斜面では丘の丸みを維持し、硬い層が薄い土と交差する箇所では 35° 以下でも局所露頭を許す。
    /// </summary>
    public static class RegionMultilayerTerrain
    {
        /// <summary>地層1枚の基本層厚（m）。</summary>
        public static float BedThicknessMeters = 5.5f;

        /// <summary>地層の岩盤段差の強さ（0〜1、過度な階段化を抑えつつ露岩に面と稜を出す）。</summary>
        public static float StrataStrength = 0.72f;

        /// <summary>硬い層の交差による表土薄化の強さ（0〜1）。</summary>
        public static float OutcropSoilThinGain = 0.96f;

        /// <summary>表土による岩盤の微細凹凸の平滑化（厚い土の丘を滑らかに保つ）。</summary>
        public static float ThickSoilSmoothScale = 0.65f;

        /// <summary>崩積（岩屑）の上流供給から合成高さへ足す係数。</summary>
        public static float DebrisHeightScale = 0.65f;

        /// <summary>表土厚を合成高さへ足す係数（厚い谷・緩斜面で丸みを保つ）。</summary>
        public static float SoilHeightScale = 0.55f;

        /// <summary>
        /// 地域座標の走向・傾斜・褶曲・硬度差を評価する純関数。
        /// 地形Cの岩盤形成・地形Dの節理岩盤メッシュ・VTE 地形エディターから共通参照できる。
        /// </summary>
        public static RegionMultilayerGeology EvaluateGeology(
            float baseHeight, float slope, float concavity, float reliefMask, float coastRamp,
            RegionLithologyWeights lith, double worldX, double worldY, uint seed)
        {
            var g = new RegionMultilayerGeology();
            if (baseHeight <= 0f || coastRamp <= 0.001f || reliefMask <= 0.001f)
                return g;

            // 数 km 規模の地質区画ごとに走向・傾斜が連続変化する
            float strikeNoise = RegionNoise.Fbm((float)(worldX / 6500.0) + 11.3f, (float)(worldY / 6500.0) + 27.9f, 2, seed + 811u);
            float strikeAngle = strikeNoise * (float)Math.PI;
            float dipNoise = RegionNoise.Fbm((float)(worldX / 5200.0) + 41.7f, (float)(worldY / 5200.0) + 19.1f, 2, seed + 812u);
            // 緩やかな傾斜（約 6°〜20°）を持たせ、丘陵斜面と地層が斜めに交差するようにする
            float dipSlope = 0.11f + 0.18f * RegionNoise.Clamp01(0.5f + 0.5f * dipNoise);
            float dipDir = strikeAngle + (float)(Math.PI * 0.5);
            double dipX = Math.Cos(dipDir) * dipSlope;
            double dipY = Math.Sin(dipDir) * dipSlope;

            // 共役節理角（走向から約 78°±7°）
            float jointJitter = 0.12f * RegionNoise.Fbm((float)(worldX / 1800.0) + 5.1f, (float)(worldY / 1800.0) + 9.7f, 2, seed + 813u);
            g.StrikeAngleRad = strikeAngle;
            g.DipAngleRad = (float)Math.Atan(dipSlope);
            g.JointAngleRad = strikeAngle + 1.36f + jointJitter;

            // RegionDetailBuilder.ApplyStrata と同型の多段褶曲ワープ
            float warp = 24f * RegionNoise.Fbm((float)(worldX / 2200.0) + 3.1f, (float)(worldY / 2200.0) + 7.7f, 3, seed + 821u)
                + 5.5f * RegionNoise.Fbm((float)(worldX / 280.0) + 14.3f, (float)(worldY / 280.0) + 21.9f, 2, seed + 822u)
                + 1.6f * RegionNoise.Fbm((float)(worldX / 58.0) + 29.1f, (float)(worldY / 58.0) + 4.3f, 2, seed + 823u);

            float thickness = Math.Max(3.0f, BedThicknessMeters * (0.85f + 0.35f * lith.Massive));
            double q = (baseHeight + dipX * worldX + dipY * worldY + warp) / thickness;
            double layerFloor = Math.Floor(q);
            int layer = (int)layerFloor;
            float f = (float)(q - layerFloor);
            g.LayerIndex = layer;

            // 全層を段にせず、約5割の硬い層だけを露頭候補にして丘全体の段々化（階段化）を防ぐ
            float pick = RegionNoise.Hash01(layer, 0, seed + 824u);
            if (pick < 0.48f)
                return g;

            float bedHardness = 0.60f + 0.40f * (pick - 0.48f) / 0.52f;
            float rockHardness = RegionNoise.Clamp01(0.45f + 0.55f * (lith.Massive + 0.9f * lith.Layered));
            float hardness = bedHardness * rockHardness;

            // 同じ硬い層も横方向に途切れさせ、連続した壁や均一な段丘にならないようにする
            float lateralPatch = RegionNoise.Fbm((float)(worldX / 240.0) + layer * 13.7f, (float)(worldY / 240.0) - layer * 7.1f, 2, seed + 825u);
            float present = RegionNoise.Smooth(-0.18f, 0.24f, lateralPatch);
            if (present <= 0.001f)
                return g;

            // 緩斜面でも凸肩・斜度がある場所では露頭を許すが、ほぼ平坦な谷底・平地では抑える
            float slopeGate = RegionNoise.Smooth(0.05f, 0.20f, slope);
            float steepBoost = RegionNoise.Smooth(0.55f, 0.80f, slope); // 35°超の既存岩棚条件と連続接続
            float convexShoulder = RegionNoise.Smooth(0.004f, -0.008f, concavity); // 凸部ほど露頭が出やすい
            float outcropChance = RegionNoise.Clamp01(slopeGate * (0.55f + 0.45f * convexShoulder) + 0.55f * steepBoost);

            float weight = StrataStrength * hardness * present * outcropChance * reliefMask * coastRamp;
            if (weight <= 0.001f)
                return g;

            // RegionDetailBuilder.ApplyStrata と同じ順序保存（単調増加）写像で窪みを生まずに崖面と棚を作る
            const float RiserSpan = 0.15f;
            float a = 0.30f + 0.32f * RegionNoise.Hash01(layer, 1, seed + 824u);
            float b = a + RiserSpan;
            float rise = 0.36f + 0.22f * RegionNoise.Hash01(layer, 2, seed + 824u);
            rise *= 0.75f + 0.50f * RegionNoise.Clamp01(0.5f + 0.5f * RegionNoise.Fbm(
                (float)(worldX / 180.0) - layer * 3.3f, (float)(worldY / 180.0) + layer * 5.9f, 2, seed + 827u));
            if (rise < 0.20f) rise = 0.20f;
            else if (rise > 0.64f) rise = 0.64f;

            float below = (1f - rise) / (a + 0.65f * (1f - b));
            float above = 0.65f * below;
            float mapped;
            if (f < a) mapped = f * below;
            else if (f < b) mapped = a * below + rise * (f - a) / RiserSpan;
            else mapped = 1f - (1f - f) * above;

            const float Fade = 0.06f;
            float inside = f < a ? 1f - (a - f) / Fade : (f > b ? 1f - (f - b) / Fade : 1f);
            float patchGate = RegionNoise.Smooth(0.12f, 0.45f, present * outcropChance);
            float riser = inside > 0f ? RegionNoise.Clamp01(inside) * patchGate : 0f;

            g.StrataRiser = riser;
            g.StrataHardness = hardness * present;
            g.BedrockDeltaMeters = weight * thickness * (mapped - f);
            // 硬い層が斜面と交差する帯では表土が薄くなり、35°以下でも局所露頭が現れる（厚い土の緩斜面は丸みを維持）
            g.SoilThinning = RegionNoise.Clamp01(riser * OutcropSoilThinGain);
            return g;
        }

        /// <summary>
        /// 地形Cの単一合成：岩盤高（侵食済み基準高＋地層変位）＋崩積厚＋表土厚を一度だけ合成し、
        /// 地表状態（<see cref="RegionSurfaceState"/>）と地質情報（<see cref="RegionMultilayerGeology"/>）を同時に返す。
        /// </summary>
        public static float Synthesize(
            float erodedBaseHeight, float slope, float concavity, float upslopeSlope,
            float erosionSedimentMeters,
            float temperature, float moisture, float flow, float riverThreshold,
            float erodibility, float erosionStrength,
            float reliefMask, float coastRamp,
            double worldX, double worldY, uint seed,
            out RegionSurfaceState surface, out RegionMultilayerGeology geology)
        {
            RegionLithologyWeights lith = RegionSurfaceState.ComputeLithology(erodibility, erosionStrength, worldX, worldY, seed);
            geology = EvaluateGeology(erodedBaseHeight, slope, concavity, reliefMask, coastRamp, lith, worldX, worldY, seed);

            // まず基準の表土・崩積を RegionSurfaceState で評価
            surface = RegionSurfaceState.EvaluateFromDerivatives(
                erodedBaseHeight, slope, concavity, upslopeSlope,
                temperature, moisture, flow, riverThreshold,
                erodibility, erosionStrength, worldX, worldY, seed);

            // 硬い地層の露頭帯で局所的に表土を薄くする（厚い土の緩斜面は土が残り、丸みを維持）
            float soilKeep = 1f - geology.SoilThinning;
            if (soilKeep < 0.02f) soilKeep = 0.02f;
            float soil = surface.Soil * soilKeep;

            // 厚い表土がある箇所では岩盤の小さな段差を表土が覆い隠し、丘の柔らかな丸みを保つ
            float soilBlanket = RegionNoise.Smooth(0.25f, 1.10f, soil);
            float bedrockDelta = geology.BedrockDeltaMeters * (1f - ThickSoilSmoothScale * soilBlanket);
            float bedrock = Math.Max(0.1f, erodedBaseHeight + bedrockDelta);

            // 崩積（岩屑）：VGS-007 案Aの土砂出力＋上流露頭からの供給を、安息角（約35°）以下の斜面下部へ連続堆積
            float reposeHold = 1f - RegionNoise.Smooth(RegionSurfaceState.DebrisReposeStart, RegionSurfaceState.DebrisReposeEnd, slope);
            float hollowOrFoot = RegionNoise.Smooth(-0.015f, 0.045f, concavity);
            float extraDebris = Math.Max(0f, erosionSedimentMeters) * 0.45f * reposeHold * (0.35f + 0.65f * hollowOrFoot);
            // 露頭の直下（急部から緩部への遷移）にも薄く崩積を繋ぐ
            float ledgeToe = RegionNoise.Smooth(0.20f, 0.55f, upslopeSlope) * reposeHold * (0.25f + 0.75f * hollowOrFoot) * 0.30f;
            float debris = surface.Debris + extraDebris + ledgeToe;
            if (debris > RegionSurfaceState.MaxDebrisMeters) debris = RegionSurfaceState.MaxDebrisMeters;

            // 露出を統一した Soil + Debris から再計算（絵・草・散布・VTE・地形Dが同じ露出を読む）
            float mottle = RegionNoise.FbmTurned(
                (float)(worldX / RegionSurfaceState.MottleWaveMeters) + 19.3f,
                (float)(worldY / RegionSurfaceState.MottleWaveMeters) + 7.1f,
                3, seed + 713u);
            float lithOffset = -RegionSurfaceState.LithologyOffsetMeters * (lith.Massive + 0.5f * lith.Layered - lith.Friable);
            // 硬い層の立ち上がり帯は露出を強め、露岩の稜角と材質・植生の境界を一致させる
            float strataExpBoost = -0.26f * geology.StrataRiser;
            float effectiveCover = soil + debris + mottle * RegionSurfaceState.MottleMeters + lithOffset + strataExpBoost;
            float exposure = 1f - RegionNoise.Smooth(RegionSurfaceState.ExposureFullMeters, RegionSurfaceState.ExposureZeroMeters, effectiveCover);

            surface.Bedrock = bedrock;
            surface.Soil = soil;
            surface.Debris = debris;
            surface.Exposure = exposure;

            // 岩盤高＋崩積厚＋表土厚を一度だけ合成（保護域・海岸では変位 0 に減衰）
            float synthMask = reliefMask * coastRamp;
            float finalHeight = bedrock + synthMask * (debris * DebrisHeightScale + soil * SoilHeightScale);
            return Math.Max(0.1f, finalHeight);
        }
    }
}
