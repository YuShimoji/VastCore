using System;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 案A（VGS-007・DS-017 7.5）：点ごとの多段侵食フィルター（既定オフ）。
    /// 各段の斜面勾配を次段へ引き継ぐことで、主谷の側壁に枝分かれした支谷を刻み、
    /// 尾根と谷底へ曲率を集める。コンパクト台窓により近景・中景ともチャンク境界差 0 m を保つ。
    /// 外部コードは写さず、考え方から独自実装している。
    /// </summary>
    internal static class RegionErosionFilter
    {
        /// <summary>1段目の波長（m）。</summary>
        internal static float Wave1 = 110f;
        /// <summary>次段の波長比。</summary>
        internal static float Lacunarity = 0.45f;
        /// <summary>1段目の最大振幅（m）。</summary>
        internal static float Amplitude = 8.5f;
        /// <summary>次段の振幅比。</summary>
        internal static float Gain = 0.48f;
        /// <summary>斜面に比例する振幅上限係数（谷底が逆勾配になって窪みになるのを防ぐ）。</summary>
        internal static float SlopeK = 0.42f;
        /// <summary>斜面下り方向への窓の伸び率。</summary>
        internal static float Stretch = 1.8f;
        /// <summary>前段の解析勾配を次段の流下方向へ引き継ぐ強さ（枝分かれの強さ）。</summary>
        internal static float BranchGain = 1.25f;
        /// <summary>ゼロ等値線に沿う V 字谷・尖り尾根の丸み（小さいほど稜と谷底に曲率が集中する）。</summary>
        internal static float CreaseEps = 0.04f;
        /// <summary>ブレンド後波形の正規化ゲイン（平均化で縮んだ振幅を [-1,1] へ戻す）。</summary>
        internal static float FieldGain = 1.8f;
        /// <summary>土砂厚さ出力の係数（VGS-006 連携用）。</summary>
        internal static float SedimentGain = 0.40f;

        /// <summary>
        /// 3段の侵食フィルターを評価し、高さ変化（m）と推定土砂厚さ（m）を返す。
        /// </summary>
        internal static void Evaluate(
            double worldX, double worldY, float baseGx, float baseGy, uint seed,
            out float heightDelta, out float sedimentMeters)
        {
            float gx = baseGx;
            float gy = baseGy;
            float wave = Wave1;
            float maxAmp = Amplitude;
            float sumHeight = 0f;
            float carveDepth = 0f;
            float eps = Math.Max(0.002f, CreaseEps);

            for (int octave = 0; octave < 3; octave++)
            {
                float slope = (float)Math.Sqrt(gx * gx + gy * gy);
                if (slope <= 1e-4f) break;

                float ux = gx / slope;
                float uy = gy / slope;
                float amp = Math.Min(maxAmp, SlopeK * slope * wave);
                if (amp < 0.03f) break;

                EvaluateOctave(worldX, worldY, ux, uy, wave, seed + 251u + (uint)octave * 17u,
                    out float raw, out float dRawAcross);

                // ブレンド後の滑らかな場 u のゼロ等値線（u=0）を鋭い V 字谷にし、
                // 側壁を直線的な面に保つことで曲率を谷底と尾根へ集中させる
                float u = raw * FieldGain;
                float sValley = (float)Math.Sqrt(u * u + eps);
                // valleyProfile は 0（谷底）〜約 1（尾根）。尾根側も軽く尖らせる
                float vNorm = sValley / (1f + sValley); // [0, 1)
                float dVNormDu = (u / sValley) / ((1f + sValley) * (1f + sValley));

                // 尾根の頂（vNorm が大きい側）も折り返して尖らせる（三角断面に近い）
                float shaped = 2f * vNorm - 1f; // 約 -1（谷底）〜 +1（尾根）
                float dShapedDu = 2f * dVNormDu;

                sumHeight += amp * shaped;
                if (shaped < 0f) carveDepth += -shaped * amp;

                // 解析勾配を次段へ引き継ぎ、主谷の側壁に支谷を枝分かれさせる
                float dWorld = (amp * dShapedDu * FieldGain * dRawAcross / wave) * BranchGain;
                gx += dWorld * (-uy);
                gy += dWorld * ux;

                wave *= Lacunarity;
                maxAmp *= Gain;
            }

            heightDelta = sumHeight;

            // 土砂厚さ：削り込み量 × 緩斜面ほど堆積しやすい重み（安息角付近で0へ落ちる）
            float baseSlope = (float)Math.Sqrt(baseGx * baseGx + baseGy * baseGy);
            float retain = 1f - RegionNoise.Smooth(0.45f, 0.85f, baseSlope);
            sedimentMeters = Math.Min(RegionSurfaceState.MaxDebrisMeters, carveDepth * SedimentGain * retain);
        }

        private static void EvaluateOctave(
            double worldX, double worldY, float ux, float uy, float wave, uint seed,
            out float value, out float dValueAcross)
        {
            double px = worldX / wave;
            double py = worldY / wave;
            // 最近傍整数を中心に [-3, +3] を走査し、半径 R=2.2 のコンパクト台窓で縁の重みを厳密に 0 にする
            // これによりチャンク共有辺での浮動小数点誤差による段差（seam.mid.height_gap_m）が 0.0000 m になる
            int ix = (int)Math.Floor(px + 0.5);
            int iy = (int)Math.Floor(py + 0.5);
            double fx = px - ix;
            double fy = py - iy;

            double invStretch2 = 1.0 / (Stretch * Stretch);
            const double radius2 = 2.2 * 2.2;
            const double twoPi = 2.0 * Math.PI;

            double sumVal = 0.0;
            double sumDeriv = 0.0;
            double sumW = 0.0;

            for (int oy = -3; oy <= 3; oy++)
            for (int ox = -3; ox <= 3; ox++)
            {
                double jx = 0.5 * (RegionNoise.Hash01(ix + ox, iy + oy, seed) - 0.5);
                double jy = 0.5 * (RegionNoise.Hash01(ix + ox, iy + oy, seed + 7u) - 0.5);
                double dx = fx - ox - jx;
                double dy = fy - oy - jy;

                double r2 = dx * dx + dy * dy;
                if (r2 >= radius2) continue;
                double tc = 1.0 - r2 / radius2;
                double cutoff = tc * tc * tc;

                double across = -dx * uy + dy * ux;
                double along = dx * ux + dy * uy;
                double w = cutoff * Math.Exp(-1.6 * (across * across + along * along * invStretch2));

                double phi = across * twoPi;
                double s = Math.Sin(phi);
                double c = Math.Cos(phi);

                sumVal += s * w;
                sumDeriv += c * twoPi * w;
                sumW += w;
            }

            double invW = sumW > 1e-12 ? 1.0 / sumW : 0.0;
            value = (float)(sumVal * invW);
            dValueAcross = (float)(sumDeriv * invW);
        }
    }
}
