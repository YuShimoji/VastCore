using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Vastcore.RegionMap
{
    /// <summary>地域の一部を拡大して作り直すための入力。</summary>
    [Serializable]
    public sealed class RegionDetailSpec
    {
        /// <summary>窓の中心（地域の地図座標 0〜100）。窓が地域からはみ出す時は内側へ寄せる。</summary>
        public float CenterMapX = 50f;
        public float CenterMapY = 50f;

        /// <summary>窓の一辺（km）。</summary>
        public float SizeKm = 8f;

        /// <summary>窓の一辺のセル数。</summary>
        public int Resolution = 1024;

        /// <summary>細かな起伏の強さ（1 が標準）。</summary>
        public float Roughness = 1f;

        /// <summary>細かい格子で谷を刻む回数（0 で刻まない）。</summary>
        public int GullyPasses = 5;

        /// <summary>
        /// 地層の段の強さ（3D 化の試作、段階 B）。0 で入れない（既定。今までの地形とバイト一致）。1 が標準。
        /// 入れると、広域で傾きのある場所の斜面に、崖の帯と棚ができる。海岸と川の位置は変わらない。
        /// 海食崖は出ない（広域の地形は岸のセルが低く、崖にする高さが無い）。
        /// </summary>
        public float Strata = 0f;

        /// <summary>地層 1 枚の厚さ（m）。崖の高さはこの 4〜6 割ほどで、崖を作る層は半分弱。</summary>
        public float StrataThickness = 120f;

        /// <summary>
        /// 砂岩の台地（3D 化、見え方の想定の第1区切り）。0 で入れない（既定。今までの地形とバイト一致）。1 が標準。
        /// 入れると、乾いていて平らな内陸に、平らな上面・縦の割れ目のある崖・岩屑の斜面・棚・次の崖の断面を持つ台地が立つ。
        /// 床（広域から引いた標高）・海岸・川は動かさず、その上に載せる。広域の地図より高くなる量は MeanHeightDifference に出る。
        /// </summary>
        public float Mesa = 0f;

        /// <summary>台地を置く乾きの条件を外す（どの気候でも置く。試験と比較のため）。</summary>
        public bool MesaAnyClimate = false;

        /// <summary>
        /// 土砂の場（RegionSediment）の強さ。0 で流さない（既定。今までの地形とバイト一致）。1 が標準。台地（Mesa）を入れた窓だけで効く。
        /// 入れると、崖の落ち口の下に岩屑の溝と錐、裾に扇状地ができ、地図 Deposit・Wear・SedimentFlow・Scree・Coarse を持つ。
        /// 帽子の岩・海・湖・川の水面は動かさず、台地を載せる前の標高より下は削らない。
        /// </summary>
        public float Sediment = 0f;

        /// <summary>土砂の場のうち、崖からの供給・岩屑の溝・崩れ（重力）の強さ。1 が中くらいで、既定は主役の 1.25（2026-11-27 の本人の選択: 重力の錐と分級が主）。</summary>
        public float SedimentGravity = 1.25f;

        /// <summary>土砂の場のうち、水による削りと運搬の強さ。1 が中くらいで、既定は従の 0.4（水の溝と扇状地は従）。</summary>
        public float SedimentWater = 0.4f;

        /// <summary>
        /// 2D の地図の拡大表示用（2026-12-09 案A）。false（既定）で今までの地形とバイト一致。3D のチャンク・岸の場面は使わない。
        /// true なら、内陸の標高を上限なしの 3 次補間で広げ（上限つきは広域のセルごとに平らな段を作り、250 m の格子が透ける）、
        /// 川筋を前後 2 セルの平均の位置で引き（8 方向の折れ線を消す）、湖岸を 3 次補間で滑らかにする。
        /// </summary>
        public bool SmoothRelief = false;

        public RegionDetailSpec Clone()
        {
            return (RegionDetailSpec)MemberwiseClone();
        }
    }

    /// <summary>
    /// 地域の一部を拡大した地形。Data は窓だけを収めた RegionData で、広域の地域と同じ描画（RegionMapRenderer）へ渡せる。
    /// </summary>
    public sealed class RegionDetail
    {
        public RegionData Region;
        public RegionData Data;
        public RegionDetailSpec Spec;

        /// <summary>窓の北西の角と一辺（地域の地図座標）。</summary>
        public float OriginMapX;
        public float OriginMapY;
        public float SizeMap;

        /// <summary>海か陸かが、広域の同じ場所のセルと一致したセルの割合（0〜1）。</summary>
        public float CoastAgreement;

        /// <summary>広域のセルの中心で比べた、陸の標高の差の平均（m）。</summary>
        public float MeanHeightDifference;

        /// <summary>窓の中を通る広域の川のセルのうち、拡大した地形でも水面が通ったものの割合（0〜1）。川が無ければ 1。</summary>
        public float RiverAgreement;

        public readonly List<RegionStructure> Structures = new List<RegionStructure>();

        /// <summary>地域の地図座標から、窓の中のセルの位置（小数）へ。</summary>
        public float LocalX(float mapX)
        {
            return (mapX - OriginMapX) / SizeMap * Data.Resolution;
        }

        public float LocalY(float mapY)
        {
            return (mapY - OriginMapY) / SizeMap * Data.Resolution;
        }

        public bool Contains(float mapX, float mapY)
        {
            return mapX >= OriginMapX && mapY >= OriginMapY && mapX < OriginMapX + SizeMap && mapY < OriginMapY + SizeMap;
        }
    }

    /// <summary>
    /// 広域の地域（1 セル 250 m 前後）の一部を、細かい格子で作り直す。広域の地図と食い違わないように、次の順で作る。
    /// 1. 海岸：陸を +1、海を -1 とした場をなめらかに補間し、その 0 の線を海岸にする（広域のセルの境と同じ位置に来る）。
    /// 2. 標高：広域の標高を、行き過ぎない 3 次補間で広げる。広域のセルの中心では広域の値に近い。
    /// 3. 細かな起伏：地域全体の座標（m）で引くノイズを足す。強さは、その場所の広域での高低差に比例させる。
    ///    窓の位置や大きさを変えても、同じ場所には同じ起伏が出る。
    /// 4. 川：広域で決まった流れ先（RegionData.Downstream）の経路を曲線でつなぎ、川床を掘って水面を置く。
    ///    窓の中だけで水を流し直すと、窓の外から来る水量が分からず位置がずれるので、そうしない。
    /// 5. 谷の刻み：最後に、細かい格子で斜面の水を集め、集まった所を少し削る。海岸と川の水面は動かさない。
    /// </summary>
    public static partial class RegionDetailBuilder
    {
        private const int Margin = 4;
        private const int RiverSteps = 6;
        private const int SmoothRiverSteps = 4;
        private const float SmallStreamRatio = 0.12f;

        // 地層の傾き（高さ / 水平距離。約 6 度）。傾けると、崖の帯が等高線に沿わず、斜面を斜めに横切る
        private const double StrataDip = 0.10;

        internal struct RiverPiece
        {
            public float Ax, Ay, Bx, By;
            public float Za, Zb;
            public float Wa, Wb;
        }

        public static RegionDetail Build(RegionData region, RegionDetailSpec spec)
        {
            return Build(region, spec, null);
        }

        // 水際が決まった時点で同期的に中間画像を作る。標高と流量はこの後も更新される。
        internal static RegionDetail Build(RegionData region, RegionDetailSpec spec, Action<RegionDetail> onSurface)
        {
            if (region == null) throw new ArgumentNullException("region");
            spec = spec != null ? spec.Clone() : new RegionDetailSpec();
            if (spec.SizeKm > region.SizeKm) spec.SizeKm = region.SizeKm;
            if (spec.SizeKm < 0.5f) spec.SizeKm = 0.5f;
            if (spec.Resolution < 64) spec.Resolution = 64;

            int coarse = region.Resolution;
            int res = spec.Resolution;
            float coarseCell = region.CellMeters;
            float sizeMap = spec.SizeKm / region.SizeKm * RegionData.MapUnits;
            float originX = Clamp(spec.CenterMapX - sizeMap * 0.5f, 0f, RegionData.MapUnits - sizeMap);
            float originY = Clamp(spec.CenterMapY - sizeMap * 0.5f, 0f, RegionData.MapUnits - sizeMap);

            RegionSpec windowSpec = region.Spec.Clone();
            windowSpec.Resolution = res;
            windowSpec.SizeKm = spec.SizeKm;
            var data = new RegionData(windowSpec);
            data.WaterCoverage = new float[res * res];
            data.MaxHeight = region.MaxHeight;
            data.Development = region.Development;
            float metersPerMapUnit = region.SizeKm * 1000f / RegionData.MapUnits;
            data.DevelopmentOrigin = new RegionPosition(originX * metersPerMapUnit, originY * metersPerMapUnit);
            float cell = data.CellMeters;

            var detail = new RegionDetail
            {
                Region = region,
                Data = data,
                Spec = spec,
                OriginMapX = originX,
                OriginMapY = originY,
                SizeMap = sizeMap,
            };

            // 窓にかかる広域のセルを、余白つきで切り出す（添字は cx0・cy0 からの相対）
            float toCoarse = coarse / RegionData.MapUnits;
            float gx0 = originX * toCoarse - 0.5f;
            float gy0 = originY * toCoarse - 0.5f;
            float step = sizeMap * toCoarse / res;
            int cx0 = (int)Math.Floor(gx0) - Margin;
            int cy0 = (int)Math.Floor(gy0) - Margin;
            int w = (int)Math.Ceiling(gx0 + step * res) + Margin - cx0 + 1;
            int h = (int)Math.Ceiling(gy0 + step * res) + Margin - cy0 + 1;
            int count = w * h;

            var sign = new float[count];
            var landHeight = new float[count];
            var seaDepth = new float[count];
            var ground = new float[count];
            var relief = new float[count];
            var temperature = new float[count];
            var moisture = new float[count];
            var isLand = new bool[count];
            var source = new int[count];
            // 湖は湖ごとに水面が違う。窓の中の湖の水面を周りのセルへ広げ、岸の位置を「水面からの高さ」で補間する
            float[] lakeLevel = region.RetainedLakes ? new float[count] : null;
            bool[] lakeKnown = region.RetainedLakes ? new bool[count] : null;
            bool anyLake = false;
            float riverThreshold = RegionGenerator.RiverThreshold(region);

            for (int y = 0; y < h; y++)
            {
                int ry = ClampInt(cy0 + y, 0, coarse - 1);
                for (int x = 0; x < w; x++)
                {
                    int rx = ClampInt(cx0 + x, 0, coarse - 1);
                    int r = rx + ry * coarse;
                    int i = x + y * w;
                    float value = region.Height[r];
                    source[i] = r;
                    isLand[i] = value > 0f;
                    sign[i] = value > 0f ? 1f : -1f;
                    landHeight[i] = value > 0f ? value : 0f;
                    seaDepth[i] = value > 0f ? 0f : -value;
                    ground[i] = value > 0f ? value : 0f;
                    if (lakeLevel != null && region.LakeDepth[r] > 0f)
                    {
                        lakeLevel[i] = value + region.LakeDepth[r];
                        lakeKnown[i] = true;
                        anyLake = true;
                    }
                    temperature[i] = region.Temperature[r];
                    moisture[i] = region.Moisture[r];
                }
            }
            float[] lakeBank = null;
            float[] lakeSign = null;
            if (anyLake)
            {
                SpreadKnown(lakeLevel, lakeKnown, w, h);
                lakeBank = new float[count];
                lakeSign = new float[count];
                for (int i = 0; i < count; i++)
                {
                    int r = source[i];
                    bool inLake = region.LakeDepth[r] > 0f;
                    lakeBank[i] = inLake ? region.LakeDepth[r] : -Math.Max(0.1f, Math.Abs(region.Height[r] - lakeLevel[i]));
                    lakeSign[i] = inLake ? 1f : -1f;
                }
            }
            // 海のセルへ岸の標高を、陸のセルへ岸の水深を広げておく（補間が海岸をまたいでも値が飛ばないように）
            Extend(landHeight, isLand, true, w, h);
            Extend(seaDepth, isLand, false, w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = x + y * w;
                    if (!isLand[i]) continue;
                    float here = ground[i];
                    float most = 0f;
                    if (x > 0) most = Math.Max(most, Math.Abs(here - ground[i - 1]));
                    if (x < w - 1) most = Math.Max(most, Math.Abs(here - ground[i + 1]));
                    if (y > 0) most = Math.Max(most, Math.Abs(here - ground[i - w]));
                    if (y < h - 1) most = Math.Max(most, Math.Abs(here - ground[i + w]));
                    relief[i] = most;
                }
            }

            bool smoothRelief = spec.SmoothRelief;
            float[] smoothLandHeight = smoothRelief ? SmoothRiverValleys(landHeight, isLand, region, source, w, h, riverThreshold) : landHeight;
            List<RiverPiece> pieces = BuildRiverPieces(region, cx0, cy0, w, h, riverThreshold, coarseCell, smoothRelief);
            List<int>[] bins = BinRiverPieces(pieces, w, h, coarseCell, smoothRelief);

            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            float[] height = data.Height;
            float[] water = data.WaterCoverage;
            float detailThreshold = RegionGenerator.RiverThreshold(data);
            float roughness = spec.Roughness;
            data.RetainedLakes = anyLake;

            // 地層の段（段階 B）。層は少し傾いていて、傾きの向きは地域ごとに seed で決まる
            float strataAmount = spec.Strata;
            float strataThickness = Math.Max(8f, spec.StrataThickness);
            float[] cliff = strataAmount > 0f ? new float[res * res] : null;
            data.Cliff = cliff;
            double dipAngle = RegionNoise.Hash01(3, 7, seed + 230u) * Math.PI * 2.0;
            double dipX = StrataDip * Math.Cos(dipAngle);
            double dipY = StrataDip * Math.Sin(dipAngle);

            Parallel.For(0, res, y =>
            {
                for (int x = 0; x < res; x++)
                {
                    int i = x + y * res;
                    // 広域の格子での位置（セルの中心が整数）と、地域全体での位置（m）
                    float gx = gx0 + (x + 0.5f) * step;
                    float gy = gy0 + (y + 0.5f) * step;
                    double worldX = (gx + 0.5) * coarseCell;
                    double worldY = (gy + 0.5) * coarseCell;

                    // 読む位置を少しずらす。海岸・尾根・川が、広域の升目の向きに揃わなくなる（ずれは最大で広域の 0.4 セルほど）
                    float ax = (float)(worldX / 1100.0);
                    float ay = (float)(worldY / 1100.0);
                    float qx = gx - cx0 + 0.42f * RegionNoise.Fbm(ax + 31.7f, ay + 12.9f, 3, seed + 201u)
                        + 0.09f * RegionNoise.Fbm(ax * 5.3f + 4.1f, ay * 5.3f + 9.6f, 2, seed + 203u);
                    float qy = gy - cy0 + 0.42f * RegionNoise.Fbm(ax + 7.3f, ay + 44.2f, 3, seed + 202u)
                        + 0.09f * RegionNoise.Fbm(ax * 5.3f + 21.5f, ay * 5.3f + 2.8f, 2, seed + 204u);

                    float coast = Cubic(sign, w, h, qx, qy, false);
                    if (coast > 1f) coast = 1f; else if (coast < -1f) coast = -1f;
                    // 海陸の符号が飽和した内陸・沖では、海岸線を揺らす重みがゼロ。
                    if (Math.Abs(coast) < 1f)
                        coast += 0.34f * RegionNoise.Fbm((float)(worldX / 300.0), (float)(worldY / 300.0), 5, seed + 205u)
                            * (1f - Math.Abs(coast));

                    float broad = RegionNoise.Fbm((float)(worldX / 420.0), (float)(worldY / 420.0), 5, seed + 211u);
                    float nearT = Bilinear(temperature, w, h, qx, qy);
                    float nearM = Bilinear(moisture, w, h, qx, qy);
                    float nearGround = Bilinear(ground, w, h, qx, qy);
                    float value;
                    float wet = 0f;

                    if (coast <= 0f)
                    {
                        float t = Math.Min(1f, -coast / 0.7f);
                        float ramp = 1f - (1f - t) * (1f - t);
                        float depth = Cubic(seaDepth, w, h, qx, qy, true) * ramp * (1f + 0.12f * broad);
                        value = -(depth > 0.2f ? depth : 0.2f);
                    }
                    else
                    {
                        float t = Math.Min(1f, coast / 0.7f);
                        float ramp = 1f - (1f - t) * (1f - t);
                        // 海岸の近く（3 次補間の 4×4 に海が入る所）だけ上限をかける。内陸で上限をかけると尾根と谷底がセルごとに平らになる
                        bool limitHeight = !smoothRelief || coast < 0.999f || NearSea(isLand, w, h, qx, qy);
                        float baseHeight = Cubic(smoothLandHeight, w, h, qx, qy, limitHeight);
                        if (!limitHeight && baseHeight < 0.15f) baseHeight = 0.15f;
                        float localRelief = Bilinear(relief, w, h, qx, qy);
                        float strata = cliff != null ? StrataStrength(strataAmount, localRelief / coarseCell, worldX, worldY, seed) : 0f;
                        float ridged = RegionNoise.Ridged((float)(worldX / 260.0), (float)(worldY / 260.0), 4, seed + 212u);
                        float fine = RegionNoise.Fbm((float)(worldX / 46.0), (float)(worldY / 46.0), 3, seed + 213u);
                        float amplitude = (1.0f + 0.30f * localRelief) * roughness;
                        float bumps = amplitude * (0.75f * broad + 0.7f * (ridged - 0.45f)) + (0.5f + 0.05f * localRelief) * roughness * fine;
                        if (strata > 0.01f)
                        {
                            float riser;
                            value = ApplyStrata(baseHeight + bumps, strata, strataThickness, worldX, worldY, dipX, dipY, seed, out riser) * ramp;
                            cliff[i] = riser * ramp;
                        }
                        else
                        {
                            value = (baseHeight + bumps) * ramp;
                        }
                        if (value < 0.15f) value = 0.15f;

                        // 川：いちばん近い川筋を探し、川床を掘って水面を置く
                        float level, edge, width;
                        if (NearestRiver(pieces, bins, w, h, qx, qy, coarseCell, out level, out edge, out width))
                        {
                            float bank = Math.Max(14f, 2.2f * width);
                            // 川岸の湿り。岸から離れるほど薄れ、細い沢ほど弱い
                            float damp = 1f - (edge > 0f ? edge : 0f) / (40f + 2.5f * width);
                            if (damp > 0f) wet = damp * damp * Math.Min(1f, width / 9f);
                            float span = smoothRelief
                                ? Math.Max(Math.Max(36f, 3.2f * width), Math.Min(coarseCell * 0.50f, Math.Abs(value - level) / 0.28f))
                                : bank;
                            if (edge < span)
                            {
                                if (level < 0.3f) level = 0.3f;
                                if (edge <= 0f)
                                {
                                    value = level - Math.Min(2.5f, 0.5f + 0.03f * width);
                                    if (value < 0.1f) value = 0.1f;
                                }
                                else if (smoothRelief)
                                {
                                    float k = RegionNoise.Smooth(0f, span, edge);
                                    value = level + 0.35f + (value - level - 0.35f) * k;
                                }
                                else
                                {
                                    float k = RegionNoise.Smooth(0f, bank, edge);
                                    value = level + 0.4f + (value - level - 0.4f) * k;
                                }
                            }
                            // 岸の線をまたぐセルは、覆われた割合だけ水にする。1 セルより細い沢は薄く写る
                            float cover = 0.5f - edge / cell;
                            if (cover > 0f)
                            {
                                if (cover > 1f) cover = 1f;
                                water[i] = cover * Clamp(width / (1.1f * cell), 0.3f, 0.92f);
                            }
                        }
                    }

                    if (coast > 0f && lakeBank != null)
                    {
                        if (smoothRelief)
                        {
                            // 符号場 (+1 湖 / -1 陸) の 3 次補間で岸の位置を決め、岸の付近だけゆらぎを足す（偽の水たまりと丸い段を防ぐ）
                            float lSign = Cubic(lakeSign, w, h, qx, qy, false);
                            if (lSign > 1f) lSign = 1f; else if (lSign < -1f) lSign = -1f;
                            if (lSign > -0.999f && lSign < 0.999f)
                            {
                                lSign += 0.28f * RegionNoise.Fbm((float)(worldX / 220.0), (float)(worldY / 220.0), 4, seed + 206u)
                                    * (1f - Math.Abs(lSign));
                            }
                            float lakeSurf = Bilinear(lakeLevel, w, h, qx, qy);
                            if (lSign > 0f)
                            {
                                float depth = Math.Max(0.25f * lSign, Cubic(lakeBank, w, h, qx, qy, true));
                                value = lakeSurf - depth;
                                data.LakeDepth[i] = depth;
                                water[i] = 1f;
                            }
                            else if (lSign > -0.45f)
                            {
                                float sk = RegionNoise.Smooth(0f, -0.45f, lSign);
                                if (water[i] <= 0.05f && value > lakeSurf)
                                    value = lakeSurf + 0.12f + (value - lakeSurf - 0.12f) * sk;
                                wet = Math.Max(wet, (1f - sk) * 0.65f);
                            }
                        }
                        else
                        {
                            float depth = Bilinear(lakeBank, w, h, qx, qy);
                            if (depth > 0f)
                            {
                                value = Bilinear(lakeLevel, w, h, qx, qy) - depth;
                                data.LakeDepth[i] = depth;
                                water[i] = 1f;
                            }
                        }
                    }
                    height[i] = value;
                    float groundNow = value > 0f ? value : 0f;
                    data.Temperature[i] = nearT - 6.5f * (groundNow - nearGround) / 1000f;
                    data.Moisture[i] = nearM;
                    // 流量は「谷底の湿り」の描画にだけ使う。広域の流量を補間すると升目の形が出るので、川岸からの距離で決める
                    data.Flow[i] = wet * detailThreshold;
                    int sx = ClampInt((int)Math.Floor(qx + 0.5f), 0, w - 1);
                    int sy = ClampInt((int)Math.Floor(qy + 0.5f), 0, h - 1);
                    data.Area[i] = region.Area[source[sx + sy * w]];
                }
            });

            onSurface?.Invoke(detail);
            if (spec.GullyPasses > 0) CarveGullies(data, spec.GullyPasses, seed);
            if (spec.Mesa > 0f)
            {
                // 土砂の場は、台地を載せる前の標高より下を削らない
                float[] beforeMesa = spec.Sediment > 0f ? (float[])height.Clone() : null;
                ApplyMesas(data, spec, new MesaInput
                {
                    Region = region, Sign = sign, LandHeight = landHeight, Ground = ground, Relief = relief, Moisture = moisture, Temperature = temperature,
                    W = w, H = h, Cx0 = cx0, Cy0 = cy0, Gx0 = gx0, Gy0 = gy0, Step = step, CoarseCell = coarseCell, Seed = seed,
                    Pieces = pieces, Bins = bins,
                });
                if (beforeMesa != null && data.Caprock != null)
                    RegionSediment.Apply(data, beforeMesa, spec.Sediment, spec.SedimentGravity, spec.SedimentWater, seed);
            }
            Classify(data);
            Measure(detail, gx0, gy0, step);
            return detail;
        }

        /// <summary>
        /// その場所に地層の段をどれだけ入れるか（0〜1）。広域で傾きのある場所にだけ入れ（平野と街には入れない）、
        /// さらに数 km〜十数 km の斑で、段のはっきりした山地（7 割ほど）となだらかな山地に分ける。
        /// slope は広域での傾き（高さ / 水平距離）。位置は地域全体の座標（m）なので、窓を変えても同じ場所は同じ値になる。
        /// </summary>
        private static float StrataStrength(float amount, float slope, double worldX, double worldY, uint seed)
        {
            float steep = RegionNoise.Smooth(0.05f, 0.20f, slope);
            if (steep <= 0f) return 0f;
            float province = RegionNoise.Smooth(-0.30f, 0.05f,
                RegionNoise.Fbm((float)(worldX / 11000.0) + 5.3f, (float)(worldY / 11000.0) + 8.1f, 3, seed + 231u));
            float strength = amount * steep * province;
            return strength > 1f ? 1f : strength;
        }

        /// <summary>
        /// 標高を、地層の段に沿って写し直す。層の座標 s = 標高 + 層の傾き + ゆらぎ を厚さで割り、崖を作る層では 1 枚の中を
        /// 「崖の下の斜面 → 崖（硬い層の露頭）→ 崖の上の棚」の形に置き換える。崖の分だけ、上下の斜面は元よりゆるくなる。
        /// s について順序を保つ写し方なので、谷と尾根のつながりは変わらず、層の境では元の標高と一致する。
        /// 崖を作る層は半分弱で（崖の間隔が不揃いになる）、同じ層の崖も横方向に途切れる（途切れた所が崖を越える通り道になる）。
        /// riser は、そのセルが崖の面にあたる度合い（0〜1）。
        /// </summary>
        private static float ApplyStrata(float value, float strength, float thickness, double worldX, double worldY,
            double dipX, double dipY, uint seed, out float riser)
        {
            float warp = 45f * RegionNoise.Fbm((float)(worldX / 2500.0), (float)(worldY / 2500.0), 3, seed + 232u)
                + 8f * RegionNoise.Fbm((float)(worldX / 300.0), (float)(worldY / 300.0), 2, seed + 233u)
                + 2.5f * RegionNoise.Fbm((float)(worldX / 60.0), (float)(worldY / 60.0), 2, seed + 236u);
            double q = (value + dipX * worldX + dipY * worldY + warp) / thickness;
            double layerFloor = Math.Floor(q);
            int layer = (int)layerFloor;
            float f = (float)(q - layerFloor);

            riser = 0f;
            float pick = RegionNoise.Hash01(layer, 0, seed + 234u);
            if (pick < 0.55f) return value;
            float hardness = 0.6f + 0.4f * (pick - 0.55f) / 0.45f;

            // 同じ層でも、崖がある区間と無い区間がある
            float present = RegionNoise.Smooth(-0.10f, 0.22f,
                RegionNoise.Fbm((float)(worldX / 1300.0) + layer * 13.7f, (float)(worldY / 1300.0) - layer * 7.1f, 2, seed + 235u));
            float weight = strength * hardness * present;
            if (weight <= 0.001f) return value;

            // 崖の位置（層の中の高さ）と崖の高さは層ごとに違う。崖が占める s の幅は狭く、そこで層の厚さの 4〜6 割を登る
            const float RiserSpan = 0.06f;
            float a = 0.30f + 0.35f * RegionNoise.Hash01(layer, 1, seed + 234u);
            float b = a + RiserSpan;
            float rise = 0.38f + 0.27f * RegionNoise.Hash01(layer, 2, seed + 234u);
            // 同じ崖でも、場所によって高さが 7 割〜13 割に変わる（壁のように一様な高さにしない）
            rise *= 1f + 0.6f * RegionNoise.Fbm((float)(worldX / 420.0) - layer * 3.3f, (float)(worldY / 420.0) + layer * 5.9f, 2, seed + 237u);
            if (rise < 0.2f) rise = 0.2f; else if (rise > 0.8f) rise = 0.8f;
            // 残りの高さを、崖の下の斜面と上の棚で分ける（棚は下の斜面の 6 割の傾き）
            float below = (1f - rise) / (a + 0.6f * (1f - b));
            float above = 0.6f * below;
            float g;
            if (f < a) g = f * below;
            else if (f < b) g = a * below + rise * (f - a) / RiserSpan;
            else g = 1f - (1f - f) * above;

            const float Fade = 0.02f;
            float inside = f < a ? 1f - (a - f) / Fade : (f > b ? 1f - (f - b) / Fade : 1f);
            riser = inside > 0f ? inside * weight : 0f;
            return value + weight * thickness * (g - f);
        }

        /// <summary>
        /// 斜面の水を細かい格子で集め、集まった所を少し削る。削るだけで盛らないので、海岸は動かない。
        /// 水面のあるセル（広域から引いた川）は高さを変えず、そこが周りの谷の出口になる。
        /// </summary>
        private static void CarveGullies(RegionData data, int passes, uint seed)
        {
            int n = data.Resolution;
            int count = n * n;
            float[] h = data.Height;
            float[] water = data.WaterCoverage;
            float[] cliff = data.Cliff;
            float cell = data.CellMeters;
            var land = new bool[count];
            for (int i = 0; i < count; i++) land[i] = h[i] > 0f;
            var router = new FlowRouter(n) { Jitter = 0.6f, JitterSeed = seed + 221u };
            var area = new float[count];
            // 1 セルの面積（ha）。集まる水の量を面積で数えるので、格子の細かさを変えても同じ場所が同じだけ削れる
            float cellHectares = cell * cell / 10000f;
            // 流れ先を決め直すのは 3 回に 1 回。その間は同じ流れ先のまま削る（流れ先の計算がいちばん重い）
            const int SweepsPerRoute = 3;
            // 集水量は経路を更新するまで一定。1 ha 未満のセルを毎回走査せず、
            // 下流からの順序を保って、削る可能性があるセルだけを残す。
            // Accumulate 後の Order は次の Route で再作成されるので、先頭に詰めて使う。
            int[] candidates = router.Order;
            int candidateCount = 0;

            for (int pass = 0; pass < passes; pass++)
            {
                if (pass % SweepsPerRoute == 0)
                {
                    router.Route(h, land);
                    router.Accumulate(null, land, area);
                    candidateCount = 0;
                    for (int o = 0; o < router.Count; o++)
                    {
                        int i = router.Order[o];
                        if (area[i] * cellHectares >= 1f && water[i] <= 0.05f && router.Receiver[i] >= 0)
                            candidates[candidateCount++] = i;
                    }
                    if (candidateCount == 0) break;
                }
                for (int o = 0; o < candidateCount; o++)
                {
                    int i = candidates[o];
                    int r = router.Receiver[i];
                    float downstream = land[r] ? h[r] : 0f;
                    if (h[i] <= downstream) continue;
                    int diff = r - i;
                    bool diagonal = diff == n + 1 || diff == n - 1 || diff == -n + 1 || diff == -n - 1;
                    float hectares = area[i] * cellHectares;
                    float f = 0.6f * (float)Math.Sqrt(hectares);
                    if (diagonal) f *= 0.70710678f;
                    if (f > 5f) f = 5f;
                    float next = (h[i] + f * downstream) / (1f + f);
                    // 1 回で削る深さに上限を置く（広域の谷の形を保つ）
                    float limit = 2f + 0.35f * (float)Math.Sqrt(hectares);
                    if (limit > 8f) limit = 8f;
                    if (h[i] - next > limit) next = h[i] - limit;
                    if (next < 0.1f) next = 0.1f;
                    h[i] = next;
                }
            }

            // 削った溝は 1 セル幅で壁が立つので、周りとならして谷の形にする。水面と海岸のセルは動かさない。
            // ならす幅をメートルで揃えるため、回数はセルが細かいほど増やす（1 セル 8 m で 2 回、2 m で 30 回）
            int smoothing = (int)Math.Round(2.0 * (7.8 / cell) * (7.8 / cell));
            if (smoothing < 1) smoothing = 1; else if (smoothing > 40) smoothing = 40;
            var previous = new float[count];
            Array.Copy(h, previous, count);
            float[] src = h;
            float[] dst = previous;
            for (int pass = 0; pass < smoothing; pass++)
            {
                float[] readBuf = src;
                float[] writeBuf = dst;
                Parallel.For(1, n - 1, y =>
                {
                    int rowStart = y * n;
                    writeBuf[rowStart] = readBuf[rowStart];
                    writeBuf[rowStart + n - 1] = readBuf[rowStart + n - 1];
                    for (int x = 1; x < n - 1; x++)
                    {
                        int i = x + rowStart;
                        float cur = readBuf[i];
                        if (!land[i] || water[i] > 0.05f)
                        {
                            writeBuf[i] = cur;
                            continue;
                        }
                        float a = readBuf[i - 1];
                        float b = readBuf[i + 1];
                        float c = readBuf[i - n];
                        float d = readBuf[i + n];
                        if (a <= 0f || b <= 0f || c <= 0f || d <= 0f)
                        {
                            writeBuf[i] = cur;
                            continue;
                        }
                        // 崖の面はならさない（地層の段を入れた時だけ。溝は崖に切れ込みとして残る）
                        float keep = cliff != null ? 1f - cliff[i] : 1f;
                        if (keep <= 0f)
                        {
                            writeBuf[i] = cur;
                            continue;
                        }
                        writeBuf[i] = cur + 0.2f * keep * (a + b + c + d - 4f * cur);
                    }
                });
                float[] tmp = src;
                src = dst;
                dst = tmp;
            }
            if (!ReferenceEquals(src, h))
                Array.Copy(src, h, count);

            // 谷底の湿り（描画で緑が濃くなる）に、窓の中で集まった水も数える。2,000 ha が広域の川の下限にあたる
            float threshold = RegionGenerator.RiverThreshold(data);
            for (int i = 0; i < count; i++)
            {
                if (!land[i]) continue;
                float local = area[i] * cellHectares / 2000f * threshold;
                if (local > data.Flow[i]) data.Flow[i] = local;
            }
        }

        private static void Classify(RegionData data)
        {
            int n = data.Resolution;
            float[] h = data.Height;
            float cell = data.CellMeters;
            int landCount = 0;
            Parallel.For(0, n, y =>
            {
                int rowLand = 0;
                int row = y * n;
                for (int x = 0; x < n; x++)
                {
                    int i = x + row;
                    if (h[i] <= 0f)
                    {
                        data.Biome[i] = RegionBiome.Ocean;
                        continue;
                    }
                    rowLand++;
                    if (data.LakeDepth[i] > 0f)
                    {
                        data.Biome[i] = RegionBiome.Lake;
                        continue;
                    }
                    if (data.WaterCoverage[i] > 0.5f)
                    {
                        data.Biome[i] = RegionBiome.River;
                        continue;
                    }
                    float slope = RegionGenerator.SlopeAt(h, n, x, y, cell);
                    data.Biome[i] = RegionGenerator.LandBiome(data.Temperature[i], data.Moisture[i], slope, h[i]);
                }
                if (rowLand != 0) Interlocked.Add(ref landCount, rowLand);
            });
            data.LandFraction = landCount / (float)(n * n);
        }

        /// <summary>広域の地図との一致を数える（海陸、標高、川）。</summary>
        private static void Measure(RegionDetail detail, float gx0, float gy0, float step)
        {
            RegionData region = detail.Region;
            RegionData data = detail.Data;
            int coarse = region.Resolution;
            int res = data.Resolution;
            float threshold = RegionGenerator.RiverThreshold(region);

            var rxTable = new int[res];
            for (int x = 0; x < res; x++)
                rxTable[x] = ClampInt((int)Math.Floor(gx0 + (x + 0.5f) * step + 0.5f), 0, coarse - 1);

            int same = 0;
            Parallel.For(0, res, y =>
            {
                int ry = ClampInt((int)Math.Floor(gy0 + (y + 0.5f) * step + 0.5f), 0, coarse - 1);
                int rowDetail = y * res;
                int rowCoarse = ry * coarse;
                int rowSame = 0;
                for (int x = 0; x < res; x++)
                {
                    if ((data.Height[x + rowDetail] > 0f) == (region.Height[rxTable[x] + rowCoarse] > 0f)) rowSame++;
                }
                if (rowSame != 0) Interlocked.Add(ref same, rowSame);
            });
            detail.CoastAgreement = same / (float)(res * res);

            double sum = 0.0;
            int samples = 0;
            int rivers = 0;
            int riversKept = 0;
            int reach = Math.Max(1, (int)Math.Ceiling(0.75f / step));
            int rx0 = (int)Math.Ceiling(gx0);
            int ry0 = (int)Math.Ceiling(gy0);
            for (int ry = ry0; ry <= (int)Math.Floor(gy0 + step * res) ; ry++)
            {
                for (int rx = rx0; rx <= (int)Math.Floor(gx0 + step * res); rx++)
                {
                    if (rx < 0 || ry < 0 || rx >= coarse || ry >= coarse) continue;
                    int r = rx + ry * coarse;
                    if (region.Height[r] <= 0f) continue;
                    int px = (int)((rx - gx0) / step);
                    int py = (int)((ry - gy0) / step);
                    if (px < 0 || py < 0 || px >= res || py >= res) continue;
                    bool river = region.Flow[r] > threshold;
                    if (!river)
                    {
                        float value = data.Height[px + py * res];
                        sum += Math.Abs((value > 0f ? value : 0f) - region.Height[r]);
                        samples++;
                        continue;
                    }
                    if (px < reach || py < reach || px >= res - reach || py >= res - reach) continue;
                    rivers++;
                    bool found = false;
                    for (int dy = -reach; dy <= reach && !found; dy++)
                    {
                        for (int dx = -reach; dx <= reach && !found; dx++)
                        {
                            found = data.WaterCoverage[px + dx + (py + dy) * res] > 0.05f;
                        }
                    }
                    if (found) riversKept++;
                }
            }
            detail.MeanHeightDifference = samples > 0 ? (float)(sum / samples) : 0f;
            detail.RiverAgreement = rivers > 0 ? riversKept / (float)rivers : 1f;
        }

        /// <summary>
        /// 広域の川のセルを、流れ先へ向かう曲線の短い線分にする。位置は切り出した格子の添字（セルの中心が整数）。
        /// 曲線は、上流の主なセル・自分・流れ先・その先の 4 点を通る Catmull-Rom。
        /// </summary>
        private static List<RiverPiece> BuildRiverPieces(RegionData region, int cx0, int cy0, int w, int h, float threshold, float coarseCell,
            bool smoothPath = false)
        {
            if (smoothPath) return BuildSmoothRiverPieces(region, cx0, cy0, w, h, threshold, coarseCell);
            var pieces = new List<RiverPiece>();
            int n = region.Resolution;
            int[] downstream = region.Downstream;
            if (downstream == null) return pieces;
            float[] flow = region.Flow;
            float[] height = region.Height;
            float least = threshold * SmallStreamRatio;

            for (int y = 0; y < h; y++)
            {
                int ry = cy0 + y;
                if (ry < 0 || ry >= n) continue;
                for (int x = 0; x < w; x++)
                {
                    int rx = cx0 + x;
                    if (rx < 0 || rx >= n) continue;
                    int i = rx + ry * n;
                    if (height[i] <= 0f || flow[i] <= least) continue;
                    int r = downstream[i];
                    if (r < 0) continue;

                    float p1x = x;
                    float p1y = y;
                    float p2x = r % n - cx0;
                    float p2y = r / n - cy0;
                    float p0x = p1x - (p2x - p1x);
                    float p0y = p1y - (p2y - p1y);
                    float best = least * 0.5f;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int jx = rx + dx;
                            int jy = ry + dy;
                            if (jx < 0 || jy < 0 || jx >= n || jy >= n) continue;
                            int j = jx + jy * n;
                            if (downstream[j] != i || height[j] <= 0f || flow[j] <= best) continue;
                            best = flow[j];
                            p0x = x + dx;
                            p0y = y + dy;
                        }
                    }
                    float p3x = p2x + (p2x - p1x);
                    float p3y = p2y + (p2y - p1y);
                    bool receiverLand = height[r] > 0f;
                    if (receiverLand && downstream[r] >= 0)
                    {
                        p3x = downstream[r] % n - cx0;
                        p3y = downstream[r] / n - cy0;
                    }

                    float z1 = height[i];
                    float z2 = receiverLand ? height[r] : 0f;
                    if (z2 > z1) z2 = z1;
                    float w1 = RiverWidth(flow[i] / threshold);
                    float w2 = receiverLand ? RiverWidth(flow[r] / threshold) : w1;
                    float lastX = p1x;
                    float lastY = p1y;
                    for (int s = 1; s <= RiverSteps; s++)
                    {
                        float t = s / (float)RiverSteps;
                        float t2 = t * t;
                        float t3 = t2 * t;
                        float nextX = 0.5f * (2f * p1x + (p2x - p0x) * t + (2f * p0x - 5f * p1x + 4f * p2x - p3x) * t2 + (3f * p1x - p0x - 3f * p2x + p3x) * t3);
                        float nextY = 0.5f * (2f * p1y + (p2y - p0y) * t + (2f * p0y - 5f * p1y + 4f * p2y - p3y) * t2 + (3f * p1y - p0y - 3f * p2y + p3y) * t3);
                        float t0 = (s - 1) / (float)RiverSteps;
                        pieces.Add(new RiverPiece
                        {
                            Ax = lastX, Ay = lastY, Bx = nextX, By = nextY,
                            Za = z1 + (z2 - z1) * t0, Zb = z1 + (z2 - z1) * t,
                            Wa = w1 + (w2 - w1) * t0, Wb = w1 + (w2 - w1) * t,
                        });
                        lastX = nextX;
                        lastY = nextY;
                    }
                }
            }
            return pieces;
        }

        /// <summary>
        /// 拡大表示用の川筋（SmoothRelief）。広域の流れ先は 8 方向にしか向かないので、セルの中心を結ぶと 45 度の折れ線になる。
        /// 各セルの位置を、本流に沿った前後 2 セルずつ（計 5 セル）の平均へ寄せてから曲線でつなぐ。
        /// 合流点と海に出る所は寄せる量を減らし、支流が本流から離れないようにする。
        /// </summary>
        private static List<RiverPiece> BuildSmoothRiverPieces(RegionData region, int cx0, int cy0, int w, int h, float threshold, float coarseCell)
        {
            var pieces = new List<RiverPiece>();
            int n = region.Resolution;
            int[] downstream = region.Downstream;
            if (downstream == null) return pieces;
            float[] flow = region.Flow;
            float[] height = region.Height;
            float least = threshold * SmallStreamRatio;

            // 窓の余白より 3 セル広く、本流の上流（流量が最大の流入元）を調べる
            int pad = 3;
            int ex0 = Math.Max(0, cx0 - pad), ey0 = Math.Max(0, cy0 - pad);
            int ex1 = Math.Min(n - 1, cx0 + w - 1 + pad), ey1 = Math.Min(n - 1, cy0 + h - 1 + pad);
            int ew = ex1 - ex0 + 1, eh = ey1 - ey0 + 1;
            var upstream = new int[ew * eh];
            for (int k = 0; k < upstream.Length; k++) upstream[k] = -1;
            var upstreamFlow = new float[ew * eh];
            for (int y = ey0; y <= ey1; y++)
            {
                for (int x = ex0; x <= ex1; x++)
                {
                    int i = x + y * n;
                    if (height[i] <= 0f || flow[i] <= least * 0.5f) continue;
                    int r = downstream[i];
                    if (r < 0) continue;
                    int rx = r % n, ry = r / n;
                    if (rx < ex0 || rx > ex1 || ry < ey0 || ry > ey1) continue;
                    int e = rx - ex0 + (ry - ey0) * ew;
                    if (flow[i] > upstreamFlow[e]) { upstreamFlow[e] = flow[i]; upstream[e] = i; }
                }
            }

            Func<int, int> up = i =>
            {
                int x = i % n, y = i / n;
                if (x < ex0 || x > ex1 || y < ey0 || y > ey1) return -1;
                return upstream[x - ex0 + (y - ey0) * ew];
            };
            Func<int, int> down = i => (i >= 0 && height[i] > 0f) ? downstream[i] : -1;

            // セル i の寄せた位置（窓の相対の広域セル座標）
            Action<int, float[]> smoothed = (i, outXY) =>
            {
                float sx = i % n, sy = i / n;
                int count = 1;
                // 合流点（本流以外の流入が太い）では寄せない
                bool confluence = false;
                int ix = i % n, iy = i / n;
                for (int dy = -1; dy <= 1 && !confluence; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int jx = ix + dx, jy = iy + dy;
                        if ((dx == 0 && dy == 0) || jx < 0 || jy < 0 || jx >= n || jy >= n) continue;
                        int j = jx + jy * n;
                        if (downstream[j] == i && j != up(i) && flow[j] > threshold * 0.5f) { confluence = true; break; }
                    }
                if (!confluence)
                {
                    int a = up(i), b = a >= 0 ? up(a) : -1;
                    int c = down(i), d = c >= 0 ? down(c) : -1;
                    int[] chain = { a, b, c, d };
                    for (int k = 0; k < 4; k++)
                    {
                        int j = chain[k];
                        if (j < 0 || height[j] <= 0f) continue;
                        sx += j % n; sy += j / n; count++;
                    }
                }
                outXY[0] = sx / count - cx0;
                outXY[1] = sy / count - cy0;
            };

            var q0 = new float[2];
            var q1 = new float[2];
            var q2 = new float[2];
            var q3 = new float[2];
            for (int y = 0; y < h; y++)
            {
                int ry = cy0 + y;
                if (ry < 0 || ry >= n) continue;
                for (int x = 0; x < w; x++)
                {
                    int rx = cx0 + x;
                    if (rx < 0 || rx >= n) continue;
                    int i = rx + ry * n;
                    if (height[i] <= 0f || flow[i] <= least) continue;
                    int r = downstream[i];
                    if (r < 0) continue;
                    bool receiverLand = height[r] > 0f;

                    smoothed(i, q1);
                    if (receiverLand) smoothed(r, q2);
                    else { q2[0] = r % n - cx0; q2[1] = r / n - cy0; }
                    int a = up(i);
                    if (a >= 0) smoothed(a, q0); else { q0[0] = 2f * q1[0] - q2[0]; q0[1] = 2f * q1[1] - q2[1]; }
                    int c = receiverLand ? downstream[r] : -1;
                    if (c >= 0 && height[c] > 0f) smoothed(c, q3); else { q3[0] = 2f * q2[0] - q1[0]; q3[1] = 2f * q2[1] - q1[1]; }

                    float z1 = height[i];
                    float z2 = receiverLand ? height[r] : 0f;
                    if (z2 > z1) z2 = z1;
                    float w1 = RiverWidth(flow[i] / threshold);
                    float w2 = receiverLand ? RiverWidth(flow[r] / threshold) : w1;
                    float lastX = q1[0];
                    float lastY = q1[1];
                    for (int s = 1; s <= SmoothRiverSteps; s++)
                    {
                        float t = s / (float)SmoothRiverSteps;
                        float t2 = t * t;
                        float t3 = t2 * t;
                        float nextX = 0.5f * (2f * q1[0] + (q2[0] - q0[0]) * t + (2f * q0[0] - 5f * q1[0] + 4f * q2[0] - q3[0]) * t2 + (3f * q1[0] - q0[0] - 3f * q2[0] + q3[0]) * t3);
                        float nextY = 0.5f * (2f * q1[1] + (q2[1] - q0[1]) * t + (2f * q0[1] - 5f * q1[1] + 4f * q2[1] - q3[1]) * t2 + (3f * q1[1] - q0[1] - 3f * q2[1] + q3[1]) * t3);
                        float t0 = (s - 1) / (float)SmoothRiverSteps;
                        pieces.Add(new RiverPiece
                        {
                            Ax = lastX, Ay = lastY, Bx = nextX, By = nextY,
                            Za = z1 + (z2 - z1) * t0, Zb = z1 + (z2 - z1) * t,
                            Wa = w1 + (w2 - w1) * t0, Wb = w1 + (w2 - w1) * t,
                        });
                        lastX = nextX;
                        lastY = nextY;
                    }
                }
            }
            return pieces;
        }

        /// <summary>3 次補間の 4×4 のセルに海が入るか（窓の相対の広域セル座標）。</summary>
        private static bool NearSea(bool[] isLand, int w, int h, float x, float y)
        {
            int x1 = (int)Math.Floor(x);
            int y1 = (int)Math.Floor(y);
            for (int dy = -1; dy <= 2; dy++)
            {
                int row = ClampInt(y1 + dy, 0, h - 1) * w;
                for (int dx = -1; dx <= 2; dx++)
                    if (!isLand[row + ClampInt(x1 + dx, 0, w - 1)]) return true;
            }
            return false;
        }

        /// <summary>
        /// 川の幅（m）。ratio は「広域の地図に川として描く下限」に対する流量の比。
        /// 下限ちょうどで 9 m、その 80 倍で 79 m。下限より少ない沢は 3〜9 m。
        /// </summary>
        private static float RiverWidth(float ratio)
        {
            if (ratio < 1f) return 9f * (float)Math.Sqrt(ratio);
            float k = (float)(Math.Log(ratio) / Math.Log(80.0));
            if (k > 1f) k = 1f;
            return 9f + 70f * (float)Math.Pow(k, 1.2);
        }

        /// <summary>
        /// SmoothRelief 用：広域の 8 方向折れ線川セルとその 4 近傍にある深い溝だけを 2 パス局所平滑化し、
        /// 滑らかな川筋との位置ずれによる二重の谷・岸壁を防ぐ。山体・尾根・海岸は変えない。
        /// </summary>
        private static float[] SmoothRiverValleys(float[] landHeight, bool[] isLand, RegionData region, int[] source,
            int w, int h, float riverThreshold)
        {
            int count = w * h;
            var mask = new bool[count];
            float least = riverThreshold * SmallStreamRatio;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int i = x + row;
                    if (!isLand[i]) continue;
                    int r = source[i];
                    if (region.Flow[r] <= least) continue;
                    mask[i] = true;
                    if (x > 0 && isLand[i - 1]) mask[i - 1] = true;
                    if (x < w - 1 && isLand[i + 1]) mask[i + 1] = true;
                    if (y > 0 && isLand[i - w]) mask[i - w] = true;
                    if (y < h - 1 && isLand[i + w]) mask[i + w] = true;
                }
            }

            var src = (float[])landHeight.Clone();
            var dst = new float[count];
            for (int pass = 0; pass < 2; pass++)
            {
                Array.Copy(src, dst, count);
                for (int y = 1; y < h - 1; y++)
                {
                    int row = y * w;
                    for (int x = 1; x < w - 1; x++)
                    {
                        int i = x + row;
                        if (!mask[i]) continue;
                        float sum = 0f;
                        int nLand = 0;
                        if (isLand[i - 1]) { sum += src[i - 1]; nLand++; }
                        if (isLand[i + 1]) { sum += src[i + 1]; nLand++; }
                        if (isLand[i - w]) { sum += src[i - w]; nLand++; }
                        if (isLand[i + w]) { sum += src[i + w]; nLand++; }
                        if (nLand > 0)
                            dst[i] = src[i] + 0.65f * (sum / nLand - src[i]);
                    }
                }
                float[] tmp = src;
                src = dst;
                dst = tmp;
            }
            return src;
        }

        private static float RiverReach(float width, float coarseCell, bool smoothRelief)
        {
            if (smoothRelief)
                return Math.Max(width * 0.5f + Math.Max(48f, 3.2f * width), coarseCell * 0.50f) / coarseCell + 0.05f;
            return (width * 0.5f + Math.Max(14f, 2.2f * width)) / coarseCell + 0.05f;
        }

        private static List<int>[] BinRiverPieces(List<RiverPiece> pieces, int w, int h, float coarseCell, bool smoothRelief = false)
        {
            var bins = new List<int>[w * h];
            for (int p = 0; p < pieces.Count; p++)
            {
                RiverPiece piece = pieces[p];
                float reach = RiverReach(Math.Max(piece.Wa, piece.Wb), coarseCell, smoothRelief);
                int x0 = ClampInt((int)Math.Floor(Math.Min(piece.Ax, piece.Bx) - reach + 0.5f), 0, w - 1);
                int x1 = ClampInt((int)Math.Floor(Math.Max(piece.Ax, piece.Bx) + reach + 0.5f), 0, w - 1);
                int y0 = ClampInt((int)Math.Floor(Math.Min(piece.Ay, piece.By) - reach + 0.5f), 0, h - 1);
                int y1 = ClampInt((int)Math.Floor(Math.Max(piece.Ay, piece.By) + reach + 0.5f), 0, h - 1);
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        int b = x + y * w;
                        if (bins[b] == null) bins[b] = new List<int>();
                        bins[b].Add(p);
                    }
                }
            }
            return bins;
        }

        /// <summary>
        /// いちばん近い川筋。level は水面の高さ（m）、edge は岸からの距離（m。川の中は負）、width は川幅（m）。
        /// </summary>
        private static bool NearestRiver(List<RiverPiece> pieces, List<int>[] bins, int w, int h, float qx, float qy, float coarseCell,
            out float level, out float edge, out float width)
        {
            level = 0f;
            edge = float.MaxValue;
            width = 0f;
            int bx = (int)Math.Floor(qx + 0.5f);
            int by = (int)Math.Floor(qy + 0.5f);
            if (bx < 0 || by < 0 || bx >= w || by >= h) return false;
            List<int> bin = bins[bx + by * w];
            if (bin == null) return false;
            for (int b = 0; b < bin.Count; b++)
            {
                RiverPiece piece = pieces[bin[b]];
                float dx = piece.Bx - piece.Ax;
                float dy = piece.By - piece.Ay;
                float length = dx * dx + dy * dy;
                float t = length > 1e-8f ? ((qx - piece.Ax) * dx + (qy - piece.Ay) * dy) / length : 0f;
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                float ox = qx - (piece.Ax + dx * t);
                float oy = qy - (piece.Ay + dy * t);
                float pieceWidth = piece.Wa + (piece.Wb - piece.Wa) * t;
                float distance = (float)Math.Sqrt(ox * ox + oy * oy) * coarseCell - pieceWidth * 0.5f;
                if (distance < edge)
                {
                    edge = distance;
                    width = pieceWidth;
                    level = piece.Za + (piece.Zb - piece.Za) * t;
                }
            }
            return edge < float.MaxValue;
        }

        /// <summary>known のセルの値を、全部のセルが埋まるまで隣の平均で広げる（窓の中の湖の水面を岸の外へ広げる用）。</summary>
        private static void SpreadKnown(float[] values, bool[] known, int w, int h)
        {
            int count = w * h;
            var next = new float[count];
            var nextKnown = new bool[count];
            for (bool changed = true; changed;)
            {
                changed = false;
                Array.Copy(values, next, count);
                Array.Copy(known, nextKnown, count);
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int i = x + y * w;
                        if (known[i]) continue;
                        float sum = 0f;
                        int found = 0;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx;
                                int ny = y + dy;
                                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                int j = nx + ny * w;
                                if (!known[j]) continue;
                                sum += values[j];
                                found++;
                            }
                        }
                        if (found == 0) continue;
                        next[i] = sum / found;
                        nextKnown[i] = true;
                        changed = true;
                    }
                }
                Array.Copy(next, values, count);
                Array.Copy(nextKnown, known, count);
            }
        }

        /// <summary>fill が true なら海のセルへ、false なら陸のセルへ、隣の値の平均を 2 回広げる。</summary>
        private static void Extend(float[] values, bool[] isLand, bool fillSea, int w, int h)
        {
            int count = w * h;
            var known = new bool[count];
            for (int i = 0; i < count; i++) known[i] = isLand[i] == fillSea;
            var next = new float[count];
            var nextKnown = new bool[count];
            for (int pass = 0; pass < 2; pass++)
            {
                Array.Copy(values, next, count);
                Array.Copy(known, nextKnown, count);
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int i = x + y * w;
                        if (known[i]) continue;
                        float sum = 0f;
                        int found = 0;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx;
                                int ny = y + dy;
                                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                int j = nx + ny * w;
                                if (!known[j]) continue;
                                sum += values[j];
                                found++;
                            }
                        }
                        if (found == 0) continue;
                        next[i] = sum / found;
                        nextKnown[i] = true;
                    }
                }
                Array.Copy(next, values, count);
                Array.Copy(nextKnown, known, count);
            }
        }

        /// <summary>
        /// Catmull-Rom の 3 次補間。limit が true なら、結果を真ん中の 4 点の最小〜最大に収める
        /// （海岸のような段差の近くで、補間が行き過ぎて凹みやこぶを作らないように）。
        /// </summary>
        private static float Cubic(float[] values, int w, int h, float x, float y, bool limit)
        {
            int x1 = (int)Math.Floor(x);
            int y1 = (int)Math.Floor(y);
            float fx = x - x1;
            float fy = y - y1;
            float wx0 = ((-0.5f * fx + 1f) * fx - 0.5f) * fx;
            float wx1 = (1.5f * fx - 2.5f) * fx * fx + 1f;
            float wx2 = ((-1.5f * fx + 2f) * fx + 0.5f) * fx;
            float wx3 = (0.5f * fx - 0.5f) * fx * fx;
            float wy0 = ((-0.5f * fy + 1f) * fy - 0.5f) * fy;
            float wy1 = (1.5f * fy - 2.5f) * fy * fy + 1f;
            float wy2 = ((-1.5f * fy + 2f) * fy + 0.5f) * fy;
            float wy3 = (0.5f * fy - 0.5f) * fy * fy;

            int xa = ClampInt(x1 - 1, 0, w - 1);
            int xb = ClampInt(x1, 0, w - 1);
            int xc = ClampInt(x1 + 1, 0, w - 1);
            int xd = ClampInt(x1 + 2, 0, w - 1);
            float result = 0f;
            for (int k = 0; k < 4; k++)
            {
                int row = ClampInt(y1 - 1 + k, 0, h - 1) * w;
                float line = values[row + xa] * wx0 + values[row + xb] * wx1 + values[row + xc] * wx2 + values[row + xd] * wx3;
                result += line * (k == 0 ? wy0 : (k == 1 ? wy1 : (k == 2 ? wy2 : wy3)));
            }
            if (!limit) return result;

            int ya = ClampInt(y1, 0, h - 1) * w;
            int yb = ClampInt(y1 + 1, 0, h - 1) * w;
            float a = values[ya + xb];
            float b = values[ya + xc];
            float c = values[yb + xb];
            float d = values[yb + xc];
            float low = Math.Min(Math.Min(a, b), Math.Min(c, d));
            float high = Math.Max(Math.Max(a, b), Math.Max(c, d));
            return result < low ? low : (result > high ? high : result);
        }

        private static float Bilinear(float[] values, int w, int h, float x, float y)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            float fx = x - x0;
            float fy = y - y0;
            int xa = ClampInt(x0, 0, w - 1);
            int xb = ClampInt(x0 + 1, 0, w - 1);
            int ya = ClampInt(y0, 0, h - 1) * w;
            int yb = ClampInt(y0 + 1, 0, h - 1) * w;
            float top = values[ya + xa] + (values[ya + xb] - values[ya + xa]) * fx;
            float bottom = values[yb + xa] + (values[yb + xb] - values[yb + xa]) * fx;
            return top + (bottom - top) * fy;
        }

        private static float Clamp(float v, float low, float high)
        {
            return v < low ? low : (v > high ? high : v);
        }

        private static int ClampInt(int v, int low, int high)
        {
            return v < low ? low : (v > high ? high : v);
        }
    }
}
