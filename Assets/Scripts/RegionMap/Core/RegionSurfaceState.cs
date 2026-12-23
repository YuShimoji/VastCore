using System;

namespace Vastcore.RegionMap
{
    /// <summary>露出率の目標（DS-017 7.3）で使う気候区分。</summary>
    public enum RegionSurfaceClimate : byte
    {
        Humid = 0,
        Cold = 1,
        Dry = 2,
        Coast = 3,
    }

    /// <summary>地質3種の重み（合計 1）。塊状・層状・崩れやすい。</summary>
    public struct RegionLithologyWeights
    {
        public float Massive;
        public float Layered;
        public float Friable;
    }

    /// <summary>
    /// 形・絵・岩・土砂・植生が共通で読む地表の状態（DS-017 7.2）。
    /// 世界座標だけから決まる純関数で返し、チャンク・読み込み順・LOD で値が変わらない。
    /// UnityEngine に依存しない。
    /// </summary>
    public struct RegionSurfaceState
    {
        /// <summary>地表の状態を使う切り替え。既定は切（従来の測定値・見た目と完全一致）。</summary>
        public static bool Enabled;

        /// <summary>計測用：BuildDetailData での DetailHeight 呼び出し回数と評価頂点数。</summary>
        public static long TotalDetailHeightCalls;
        public static long TotalEvaluatedVertices;

        public static void ResetCallCounters()
        {
            TotalDetailHeightCalls = 0;
            TotalEvaluatedVertices = 0;
        }

        /// <summary>露出を岩とみなす境目（4か所の岩判定で共通）。</summary>
        public const float RockThreshold = 0.5f;

        /// <summary>凹凸と傾きの差分を取る固定の世界距離（m）。チャンク解像度に依らず同じ値にする。</summary>
        public const float StencilStepMeters = 8f;

        /// <summary>上流の露岩を調べる距離（m）。</summary>
        public const float UpslopeStepMeters = 16f;

        /// <summary>土の厚さの上限（m、DS-017 7.2）。</summary>
        public const float MaxSoilMeters = 2f;

        /// <summary>崩れた土砂の厚さの上限（m、DS-017 7.2）。</summary>
        public const float MaxDebrisMeters = 6f;

        /// <summary>
        /// 気候ごとの土の厚さの上限（m）。並びは <see cref="RegionSurfaceClimate"/>
        /// （湿潤・寒冷・乾燥・海岸）。既定は DS-017 7.3 の露出率目標に寄せる仮の値。
        /// </summary>
        public static readonly float[] SoilMaxMetersByClimate =
        {
            1.60f, // Humid: 草原・森・雨林
            0.90f, // Cold: タイガ・ツンドラ・高山
            0.28f, // Dry: サバンナ・砂漠
            0.32f, // Coast: 海岸
        };

        // 調整用の静的パラメータ（QualityProbe の --set Surface.<名>=<値> で再ビルドなしに測れる）。
        public static float SoilMaxHumid = 1.60f;
        public static float SoilMaxCold = 0.90f;
        public static float SoilMaxDry = 0.28f;
        public static float SoilMaxCoast = 0.32f;

        /// <summary>傾きによる土の減り始め・減り切り（tan、高さ/水平距離）。</summary>
        public static float SoilThinStart = 0.28f;
        public static float SoilThinEnd = 0.85f;

        /// <summary>急斜面で最低限残る土の割合（気候の上限に対する比）。</summary>
        public static float SoilResidualHumid = 0.06f;
        public static float SoilResidualCold = 0.05f;
        public static float SoilResidualDry = 0.01f;
        public static float SoilResidualCoast = 0.00f;

        /// <summary>凹凸（ラプラシアン 1/m）が土の厚さに効く強さ。谷で厚く、尾根で薄い。</summary>
        public static float ConcavitySoilGain = 14f;

        /// <summary>土砂の供給と溜まりの強さ（m）。安息角は <see cref="RegionSediment.ReposeTan"/>（約36°）前後。</summary>
        public static float DebrisScale = 0.55f;
        public static float DebrisReposeStart = 0.48f;
        public static float DebrisReposeEnd = 0.78f;

        /// <summary>Soil + Debris が 0.15 m 未満で露出 1 へ寄る遷移帯（DS-017 7.2）。</summary>
        public static float ExposureFullMeters = 0.06f;
        public static float ExposureZeroMeters = 0.24f;

        /// <summary>露出の境をまだらにする低周波ノイズの振幅（m）と波長（m）。</summary>
        public static float MottleMeters = 0.12f;
        public static float MottleWaveMeters = 110f;

        /// <summary>地質の補正量（m）。硬い岩は露出しやすく、崩れやすい岩は土砂が残りやすい。</summary>
        public static float LithologyOffsetMeters = 0.04f;

        /// <summary>岩盤の高さ（m）。VGS-006 では高さを変えず、既存の地形高さをそのまま入れる。</summary>
        public float Bedrock;

        /// <summary>土の厚さ（0〜2 m）。</summary>
        public float Soil;

        /// <summary>崩れた土砂の厚さ（0〜6 m）。</summary>
        public float Debris;

        /// <summary>露出（0〜1）。0.5 以上を岩として扱う。</summary>
        public float Exposure;

        /// <summary>湿り（0〜1）。流量・凹み・気候の湿りから決める。</summary>
        public float Wetness;

        /// <summary>地質3種の重み（合計 1）。</summary>
        public RegionLithologyWeights Lithology;

        /// <summary>気候区分。</summary>
        public RegionSurfaceClimate Climate;

        /// <summary>気温・湿り気・高さから気候区分を決める（DS-017 7.3 と測定の区分に合わせる）。</summary>
        public static RegionSurfaceClimate ClassifyClimate(float temperature, float moisture, float height)
        {
            if (temperature < -3f) return RegionSurfaceClimate.Cold;
            if (height < 10f) return RegionSurfaceClimate.Coast;
            if (temperature < 9f) return RegionSurfaceClimate.Cold;
            if (temperature < 20f) return moisture < 0.2f ? RegionSurfaceClimate.Dry : RegionSurfaceClimate.Humid;
            return moisture < 0.45f ? RegionSurfaceClimate.Dry : RegionSurfaceClimate.Humid;
        }

        /// <summary>気候ごとの土の厚さの上限（m）。</summary>
        public static float SoilMaxFor(RegionSurfaceClimate climate)
        {
            switch (climate)
            {
                case RegionSurfaceClimate.Humid: return SoilMaxHumid;
                case RegionSurfaceClimate.Cold: return SoilMaxCold;
                case RegionSurfaceClimate.Dry: return SoilMaxDry;
                case RegionSurfaceClimate.Coast: return SoilMaxCoast;
                default: return SoilMaxMetersByClimate[(int)climate];
            }
        }

        private static float SoilResidualFor(RegionSurfaceClimate climate)
        {
            switch (climate)
            {
                case RegionSurfaceClimate.Humid: return SoilResidualHumid;
                case RegionSurfaceClimate.Cold: return SoilResidualCold;
                case RegionSurfaceClimate.Dry: return SoilResidualDry;
                case RegionSurfaceClimate.Coast: return SoilResidualCoast;
                default: return 0.08f;
            }
        }

        /// <summary>
        /// BuildBase の侵食のしやすさ（小さいほど硬い）と低周波ノイズから、地質3種の重み（合計 1）を返す。
        /// </summary>
        public static RegionLithologyWeights ComputeLithology(float erodibility, float erosionStrength,
            double worldX, double worldY, uint seed)
        {
            float baseStrength = erosionStrength > 1e-4f ? erosionStrength : 1f;
            float rel = erodibility / baseStrength;
            // BuildBase は spec.ErosionStrength * (0.55 + 0.9 * rock)（rock ≈ 0..1）
            float friable = RegionNoise.Smooth(0.95f, 1.32f, rel);
            float hard = 1f - friable;
            float band = 0.5f + 0.5f * RegionNoise.Fbm(
                (float)(worldX / 3200.0) + 13.7f,
                (float)(worldY / 3200.0) + 29.3f,
                3, seed + 701u);
            float layeredShare = RegionNoise.Smooth(0.32f, 0.68f, band);
            return new RegionLithologyWeights
            {
                Massive = hard * (1f - layeredShare),
                Layered = hard * layeredShare,
                Friable = friable,
            };
        }

        /// <summary>広域 RegionData の erodibility を世界座標（粗い格子座標 qx, qy）で補間して読む。</summary>
        public static float SampleErodibility(RegionData region, float qx, float qy)
        {
            if (region == null || region.Erodibility == null || region.Erodibility.Length == 0)
                return region != null && region.Spec != null ? region.Spec.ErosionStrength : 1f;
            return RegionChunkBuilder.SampleCoarseBilinear(region.Erodibility, region.Resolution, qx, qy);
        }

        /// <summary>
        /// 既に求めた高さ・傾き・凹凸・上流傾きから地表の状態を計算する純関数。
        /// </summary>
        public static RegionSurfaceState EvaluateFromDerivatives(
            float bedrock, float slope, float concavity, float upslopeSlope,
            float temperature, float moisture, float flow, float riverThreshold,
            float erodibility, float erosionStrength,
            double worldX, double worldY, uint seed)
        {
            RegionSurfaceClimate climate = ClassifyClimate(temperature, moisture, bedrock);
            RegionLithologyWeights lith = ComputeLithology(erodibility, erosionStrength, worldX, worldY, seed);

            // 土の厚さ：気候上限 × 傾きによる減り × 凹凸（谷で厚く、尾根で薄い）
            float soilMax = SoilMaxFor(climate);
            float residual = SoilResidualFor(climate);
            float slopeKeep = 1f - RegionNoise.Smooth(SoilThinStart, SoilThinEnd, slope);
            float slopeFactor = residual + (1f - residual) * slopeKeep;
            float concavityFactor = 1f + ConcavitySoilGain * concavity;
            if (concavityFactor < 0.2f) concavityFactor = 0.2f;
            else if (concavityFactor > 1.6f) concavityFactor = 1.6f;
            float soil = soilMax * slopeFactor * concavityFactor;
            if (soil < 0f) soil = 0f;
            else if (soil > MaxSoilMeters) soil = MaxSoilMeters;

            // 崩れた土砂：上の露岩からの供給を、安息角（約 35〜36°）までの凹みへ溜める
            float reposeHold = 1f - RegionNoise.Smooth(DebrisReposeStart, DebrisReposeEnd, slope);
            float hollow = RegionNoise.Smooth(-0.02f, 0.06f, concavity);
            float upSupply = RegionNoise.Smooth(0.45f, 0.90f, upslopeSlope);
            float friableSupply = lith.Friable * 0.35f;
            float debris = (upSupply * (0.30f + 0.70f * hollow) + friableSupply * hollow) * reposeHold * DebrisScale;
            if (debris < 0f) debris = 0f;
            else if (debris > MaxDebrisMeters) debris = MaxDebrisMeters;

            // 露出：Soil + Debris が 0.15 m 未満で 1 へ寄る。境は低周波ノイズと地質でまだらにする
            float mottle = RegionNoise.FbmTurned(
                (float)(worldX / MottleWaveMeters) + 19.3f,
                (float)(worldY / MottleWaveMeters) + 7.1f,
                3, seed + 713u);
            float lithOffset = -LithologyOffsetMeters * (lith.Massive + 0.5f * lith.Layered - lith.Friable);
            float effectiveCover = soil + debris + mottle * MottleMeters + lithOffset;
            float exposure = 1f - RegionNoise.Smooth(ExposureFullMeters, ExposureZeroMeters, effectiveCover);

            // 湿り：流量・凹み・気候の湿り
            float safeRiver = riverThreshold > 1e-4f ? riverThreshold : 1f;
            float flowWet = RegionNoise.Smooth(safeRiver * 0.02f, safeRiver * 0.8f, flow);
            float hollowWet = RegionNoise.Smooth(-0.02f, 0.08f, concavity);
            float climateWet = RegionNoise.Clamp01((moisture - 0.14f) / 0.46f);
            float wetness = RegionNoise.Clamp01(climateWet * 0.65f + flowWet * 0.25f + hollowWet * 0.20f);

            return new RegionSurfaceState
            {
                Bedrock = bedrock,
                Soil = soil,
                Debris = debris,
                Exposure = exposure,
                Wetness = wetness,
                Lithology = lith,
                Climate = climate,
            };
        }

        /// <summary>
        /// 世界座標だけで地表の状態を評価する。凹凸と上流の傾きは <paramref name="heightAt"/> の差分で読む。
        /// </summary>
        public static RegionSurfaceState EvaluateAt(
            RegionData region, double worldX, double worldY,
            Func<double, double, float> heightAt, out int heightCalls)
        {
            int calls = 0;
            float Sample(double wx, double wy)
            {
                calls++;
                float value = heightAt(wx, wy);
                return value > 0f ? value : 0f;
            }

            float d = StencilStepMeters;
            float h0 = Sample(worldX, worldY);
            float hxp = Sample(worldX + d, worldY);
            float hxm = Sample(worldX - d, worldY);
            float hyp = Sample(worldX, worldY + d);
            float hym = Sample(worldX, worldY - d);

            float gx = (hxp - hxm) / (2f * d);
            float gy = (hyp - hym) / (2f * d);
            float slope = (float)Math.Sqrt(gx * gx + gy * gy);
            float concavity = (hxp + hxm + hyp + hym - 4f * h0) / (d * d);

            float upslopeSlope = slope;
            if (slope > 0.25f)
            {
                float ux = gx / slope;
                float uy = gy / slope;
                float hUp = Sample(worldX + ux * UpslopeStepMeters, worldY + uy * UpslopeStepMeters);
                float diff = (hUp - h0) / UpslopeStepMeters;
                if (diff > 0f) upslopeSlope = diff;
            }

            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            RegionChunkBuilder.WarpDetailPoint(worldX, worldY, region.CellMeters, seed, out float qx, out float qy);
            RegionChunkBuilder.EdgeWarp(worldX, worldY, seed, out float ex, out float ey);
            float t = RegionChunkBuilder.SampleCoarseHeight(region.Temperature, region.Resolution, qx + ex, qy + ey);
            float m = RegionChunkBuilder.SampleCoarseHeight(region.Moisture, region.Resolution, qx + ex, qy + ey);
            float flow = Math.Max(0f, RegionChunkBuilder.SampleCoarseHeight(region.Flow, region.Resolution, qx + ex, qy + ey));
            float erodibility = SampleErodibility(region, qx, qy);

            heightCalls = calls;
            return EvaluateFromDerivatives(
                h0, slope, concavity, upslopeSlope,
                t, m, flow, RegionGenerator.RiverThreshold(region),
                erodibility, region.Spec.ErosionStrength,
                worldX, worldY, seed);
        }

        /// <summary>砂岩の地域の既存配列を同じ値の名前で読むための窓口（描画の経路は変えない）。</summary>
        public static RegionSurfaceState FromSandstone(RegionData data, int i)
        {
            float height = data.Height[i];
            float talus = data.Talus != null ? data.Talus[i] : 0f;
            float scree = data.Scree != null ? data.Scree[i] : 0f;
            float deposit = data.Deposit != null ? data.Deposit[i] : 0f;
            float caprock = data.Caprock != null && data.Caprock[i] != 0 ? 1f : 0f;
            float debris = RegionNoise.Clamp01(Math.Max(talus, Math.Max(scree, deposit))) * MaxDebrisMeters;
            float exposure = caprock > 0f ? 1f : RegionNoise.Clamp01(1f - talus * 0.7f - deposit * 0.5f);
            float moisture = data.Moisture != null ? data.Moisture[i] : 0f;
            return new RegionSurfaceState
            {
                Bedrock = height,
                Soil = 0f,
                Debris = debris,
                Exposure = exposure,
                Wetness = RegionNoise.Clamp01((moisture - 0.14f) / 0.46f),
                Lithology = new RegionLithologyWeights { Layered = 1f },
                Climate = ClassifyClimate(data.Temperature != null ? data.Temperature[i] : 20f, moisture, height),
            };
        }

        /// <summary>
        /// 露出を頂点カラー B チャンネル（1/255 刻み）に揃えた値にする。
        /// 4か所の岩判定（生物群・衛星色・メッシュ・シェーダー）で 0.5 の境を完全に一致させる。
        /// </summary>
        public static float QuantizeRock(float exposure)
        {
            float clamped = RegionNoise.Clamp01(exposure);
            int k = (int)Math.Floor(clamped * 255f + 0.5f);
            if (k < 0) k = 0;
            else if (k > 255) k = 255;
            return k / 255f;
        }

        /// <summary>頂点カラー B チャンネルへ詰める値（1 - 岩の度合い）。QuantizeRock と往復で一致する。</summary>
        public static byte EncodeRockByte(float rock)
        {
            float clamped = RegionNoise.Clamp01(rock);
            int k = (int)Math.Floor(clamped * 255f + 0.5f);
            if (k < 0) k = 0;
            else if (k > 255) k = 255;
            return (byte)(255 - k);
        }

        /// <summary>露出の値が岩かどうか。</summary>
        public static bool IsRock(float exposure)
        {
            return exposure >= RockThreshold;
        }
    }
}
