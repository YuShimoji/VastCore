using System;

namespace Vastcore.RegionMap
{
    /// <summary>林の優占種。3D 散布・遠景向けで、2D 地図の描画には使わない。</summary>
    public enum RegionForestSpecies : byte
    {
        None = 0,
        Fir = 1,
        Beech = 2,
        Oak = 3,
    }

    /// <summary>
    /// 1 点の林の共通データ（SP-011 9節）。2D 地図は Canopy・ConiferMix・StandTone・ConiferLeaning だけを使い、
    /// Age・DominantSpecies・Clearing・EdgeDistanceM は 3D 散布・遠景向けの新規値。
    /// </summary>
    public struct RegionForestSample
    {
        /// <summary>被覆（0〜1）。</summary>
        public float Canopy;
        /// <summary>針葉樹の割合（0〜1）。</summary>
        public float ConiferMix;
        /// <summary>樹齢（0〜1、若い〜老齢）。2D 地図では不使用。</summary>
        public float Age;
        /// <summary>伐採地・林間ギャップの空き地度合い（0〜1）。</summary>
        public float Clearing;
        /// <summary>林縁からの距離（m）。林外は 0。</summary>
        public float EdgeDistanceM;
        /// <summary>優占種。2D 地図では不使用。</summary>
        public RegionForestSpecies DominantSpecies;
        /// <summary>林分ごとの色の調子（2D 地図用）。</summary>
        public float StandTone;
        /// <summary>針葉樹優位か（ConiferMix &gt; 0.5）。</summary>
        public bool ConiferLeaning;
    }

    /// <summary>
    /// 2D 地図・3D 散布・遠景が共有する林の計算（Core、View 非依存）。
    /// 乱数は seed と世界座標（m）だけから作る。
    /// </summary>
    public static class RegionForestStand
    {
        private const float CanopyVisibleThreshold = 0.02f;
        private const float MaxEdgeProbeM = 128f;
        private static readonly float[] EdgeProbeRadii = { 4f, 8f, 16f, 32f, 64f, 128f };
        private static readonly double[] DirX = { 1.0, 0.70710678, 0.0, -0.70710678, -1.0, -0.70710678, 0.0, 0.70710678 };
        private static readonly double[] DirY = { 0.0, 0.70710678, 1.0, 0.70710678, 0.0, -0.70710678, -1.0, -0.70710678 };

        /// <summary>
        /// 露岩削減の前までの中間結果。RegionLandCover が 2D 地図の演算順と計算量を保つために使う。
        /// </summary>
        internal struct CanopyBase
        {
            public float Canopy;
            public float Aspect;
            public float Dry;
            public float SubStand;
            public float Clearing;
            public double WarpX;
            public double WarpY;
        }

        /// <summary>
        /// 世界座標（m）と気候・地形・seed から林の共通データを返す。
        /// height は将来の標高依存拡張を見据え、RegionLandCover.Evaluate と同じ引数を受け取る。
        /// </summary>
        public static RegionForestSample Evaluate(float temperature, float moisture, float height, float slope,
            float gx, float gy, float valley, double worldX, double worldY, float pixel, uint seed)
        {
            float px = Math.Max(0.5f, pixel);
            CanopyBase baseStand = EvaluateCanopy(temperature, moisture, height, slope, gx, gy, valley, worldX, worldY, px, seed);
            float forest = baseStand.Canopy;
            EvaluateStand(in baseStand, temperature, forest, worldX, worldY, px, seed,
                out float coniferMix, out float standTone, out bool coniferLeaning);

            float edgeDist = 0f;
            float age = 0f;
            RegionForestSpecies species = RegionForestSpecies.None;
            if (forest > CanopyVisibleThreshold)
            {
                edgeDist = EstimateEdgeDistance(temperature, moisture, height, slope, gx, gy, valley,
                    worldX, worldY, px, seed, forest);
                float ageNoise = Noise(baseStand.WarpX + 2300.0, baseStand.WarpY - 1900.0, 620f, 3, seed + 111u, px);
                float patchAge = Noise(worldX, worldY, 140f, 2, seed + 112u, px);
                float edgeFactor = RegionNoise.Smooth(0f, 64f, edgeDist);
                float rawAge = 0.5f + 0.35f * ageNoise + 0.15f * patchAge;
                age = RegionNoise.Clamp01(rawAge * (0.45f + 0.55f * edgeFactor) * (1f - 0.55f * baseStand.Clearing));

                if (coniferMix >= 0.5f)
                {
                    species = RegionForestSpecies.Fir;
                }
                else
                {
                    float broadleafBias = Noise(baseStand.WarpX - 1700.0, baseStand.WarpY + 2900.0, 900f, 2, seed + 113u, px);
                    float beechScore = moisture - 0.015f * (temperature - 12f) + 0.25f * broadleafBias;
                    species = beechScore >= 0.52f ? RegionForestSpecies.Beech : RegionForestSpecies.Oak;
                }
            }

            return new RegionForestSample
            {
                Canopy = forest,
                ConiferMix = coniferMix,
                Age = age,
                Clearing = baseStand.Clearing,
                EdgeDistanceM = edgeDist,
                DominantSpecies = species,
                StandTone = standTone,
                ConiferLeaning = coniferLeaning,
            };
        }

        /// <summary>
        /// RegionLandCover.Evaluate から切り出した林分密度・伐採地・谷底の計算（露岩削減前）。
        /// </summary>
        internal static CanopyBase EvaluateCanopy(float temperature, float moisture, float height, float slope,
            float gx, float gy, float valley, double worldX, double worldY, float px, uint seed)
        {
            float t = temperature;
            float m = moisture;

            // 北向きの斜面（下り方向が北＝勾配の南成分が正）は湿って林が濃い。南向きは乾く
            float facing = slope > 1e-4f ? gy / slope : 0f;
            float aspect = facing * RegionNoise.Smooth(0.04f, 0.3f, slope);

            // ---- 林 ----
            float dry = 1f - RegionNoise.Smooth(0.2f, 0.5f, m);
            float treeLine = RegionNoise.Smooth(-1.5f, 5f, t);
            float forestClimate = RegionNoise.Smooth(0.34f, 0.64f, m + 0.12f * valley + 0.07f * aspect) * treeLine;
            // 林分の境は 2.4 km から 75 m までのフラクタル。座標をゆがめて、同じ大きさの丸い斑が並ばないようにする
            double warpX = worldX + 420.0 * Noise(worldX, worldY, 1600f, 2, seed + 14u, px);
            double warpY = worldY + 420.0 * Noise(worldX + 5100.0, worldY - 3700.0, 1600f, 2, seed + 15u, px);
            float stands = Noise(warpX, warpY, 2400f, 6, seed + 11u, px);
            float edge = 0.06f + 0.22f * RegionNoise.Smooth(25f, 250f, px);
            float forest = RegionNoise.Smooth(0.5f - edge, 0.5f + edge, forestClimate + stands * 0.38f);
            float subStand = 0f;
            float clearingFactor = 0f;
            // 伐採地・林の中の草地（まばらで不整形）と、280 m 規模の中林班・林間ギャップ
            // （以下、色に効かない所ではノイズを引かない。時間の予算のため）
            if (forest > 0f)
            {
                float clearing = Noise(warpY, warpX, 1100f, 6, seed + 13u, px);
                clearingFactor = RegionNoise.Smooth(0.42f, 0.5f + edge, clearing);
                forest *= 1f - 0.92f * clearingFactor;
                subStand = Noise(worldX, worldY, 280f, 2, seed + 18u, px);
                forest *= RegionNoise.Smooth(-0.58f, 0.22f, subStand + 0.18f * aspect);
                // 露出した南向き急斜面は疎になる
                forest *= 1f - 0.38f * RegionNoise.Smooth(0.22f, 0.55f, slope) * RegionNoise.Smooth(0.05f, -0.35f, aspect);
            }
            // 谷底の平らな所は草地（川沿いの林帯は下の湿地・河原と一緒に残る）
            float floor = RegionNoise.Smooth(0.45f, 0.95f, valley) * (1f - RegionNoise.Smooth(0.04f, 0.14f, slope));
            forest *= 1f - 0.75f * floor * RegionNoise.Smooth(-0.3f, 0.2f, stands);
            // 乾燥地の川・谷沿いに点在する河畔木
            if (dry > 0.1f && valley > 0.35f && t > 2f)
            {
                float ripNoise = Noise(worldX, worldY, 90f, 2, seed + 34u, px);
                float ripTrees = dry * RegionNoise.Smooth(0.35f, 0.85f, valley) * (1f - RegionNoise.Smooth(0.06f, 0.22f, slope))
                    * RegionNoise.Smooth(-0.15f, 0.45f, ripNoise) * 0.65f;
                if (ripTrees > 0f) forest = Math.Min(1f, forest + ripTrees);
            }
            forest *= 1f - RegionNoise.Smooth(1.0f, 1.6f, slope);

            return new CanopyBase
            {
                Canopy = forest,
                Aspect = aspect,
                Dry = dry,
                SubStand = subStand,
                Clearing = clearingFactor,
                WarpX = warpX,
                WarpY = warpY,
            };
        }

        /// <summary>
        /// 針葉樹の割合と林分の色の調子（露岩削減後の forest で呼ぶ）。
        /// </summary>
        internal static void EvaluateStand(in CanopyBase standBase, float temperature, float forest,
            double worldX, double worldY, float px, uint seed,
            out float coniferMix, out float standTone, out bool coniferLeaning)
        {
            coniferMix = temperature < 8f ? 1f : 0f;
            standTone = 1f;
            if (forest > CanopyVisibleThreshold)
            {
                float standType = Noise(standBase.WarpX, standBase.WarpY, 1300f, 2, seed + 16u, px);
                coniferMix = RegionNoise.Smooth(12f, 3f, temperature + standType * 5f + standBase.SubStand * 3.5f);
                standTone = 1f + 0.16f * Noise(standBase.WarpY, standBase.WarpX, 550f, 2, seed + 17u, px)
                    + (px < 85f ? 0.09f * RegionNoise.Gradient((float)(worldX / 170.0), (float)(worldY / 170.0), seed + 19u) : 0f);
            }
            coniferLeaning = coniferMix > 0.5f;
        }

        private static float EstimateEdgeDistance(float temperature, float moisture, float height, float slope,
            float gx, float gy, float valley, double worldX, double worldY, float px, uint seed, float centerCanopy)
        {
            float best = MaxEdgeProbeM;
            for (int d = 0; d < DirX.Length; d++)
            {
                double dx = DirX[d];
                double dy = DirY[d];
                float prevR = 0f;
                float prevC = centerCanopy;
                for (int ri = 0; ri < EdgeProbeRadii.Length; ri++)
                {
                    float r = EdgeProbeRadii[ri];
                    if (r >= best) break;
                    float c = EvaluateCanopy(temperature, moisture, height, slope, gx, gy, valley,
                        worldX + dx * r, worldY + dy * r, px, seed).Canopy;
                    if (c <= CanopyVisibleThreshold)
                    {
                        float denom = prevC - c;
                        float frac = denom > 1e-5f ? (prevC - CanopyVisibleThreshold) / denom : 0f;
                        float dist = prevR + (r - prevR) * RegionNoise.Clamp01(frac);
                        if (dist < best) best = dist;
                        break;
                    }
                    prevR = r;
                    prevC = c;
                }
            }
            return best;
        }

        /// <summary>
        /// 波長 wavelength（m）から始めて半分ずつ細かくする fBm（おおよそ -1〜1）。
        /// 画素の 2 倍より細かい波長は弱め、4 倍以上は全部入れる（粗い窓でちらつかない）。
        /// </summary>
        internal static float Noise(double worldX, double worldY, float wavelength, int octaves, uint seed, float pixel)
        {
            float sum = 0f;
            float total = 0f;
            float amplitude = 1f;
            float lambda = wavelength;
            for (int o = 0; o < octaves; o++)
            {
                float keep = RegionNoise.Smooth(pixel * 2f, pixel * 4f, lambda);
                if (keep > 0f)
                {
                    // 周期を超える大きな座標で精度が落ちないよう、波長で割ってから float にする
                    float nx = (float)(worldX / lambda);
                    float ny = (float)(worldY / lambda);
                    sum += RegionNoise.Gradient(nx + o * 17.31f, ny + o * 9.17f, seed + (uint)o * 101u) * amplitude * keep;
                }
                total += amplitude;
                amplitude *= 0.5f;
                lambda *= 0.5f;
            }
            return total > 0f ? sum / total * 1.6f : 0f;
        }
    }
}
