using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Vastcore.RegionMap.Preview;

namespace Vastcore.RegionMap.Quality
{
    internal struct SamplePoint
    {
        public string Label;
        public double EastM;
        public double SouthM;
        public string Origin; // grid | site
        public bool SummitSite;
        public int Cell;
        public RegionBiome Biome;
    }

    /// <summary>
    /// 測る地点を選ぶ。見せ場（人が選んだ地点）に偏らないよう、地図を grid×grid の升に分け、
    /// 各升の中から seed で決まる陸の点を1つ選ぶ。地点（遺構など）は全部足す。
    /// </summary>
    internal static class SamplePoints
    {
        public static List<SamplePoint> Pick(RegionData region, int grid, bool includeSites)
        {
            var list = new List<SamplePoint>();
            double world = region.Spec.SizeKm * 1000.0;
            double mPerUnit = world / RegionData.MapUnits;
            var rng = new Random(region.Spec.Seed * 7919 + 17);
            for (int gy = 0; gy < grid; gy++)
            for (int gx = 0; gx < grid; gx++)
            {
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    double mx = (gx + rng.NextDouble()) / grid * RegionData.MapUnits;
                    double my = (gy + rng.NextDouble()) / grid * RegionData.MapUnits;
                    if (!IsLand(region, mx, my)) continue;
                    list.Add(Make(region, mx, my, mPerUnit, "grid"));
                    break;
                }
            }
            if (includeSites)
            {
                foreach (var site in region.Sites)
                {
                    if (!IsLand(region, site.MapX, site.MapY)) continue;
                    var point = Make(region, site.MapX, site.MapY, mPerUnit, "site");
                    point.SummitSite = site.Kind == RegionSiteKind.Monolith;
                    list.Add(point);
                }
            }
            return list;
        }

        /// <summary>地図座標の並び "x,y;x,y" をそのまま地点にする。</summary>
        public static List<SamplePoint> At(RegionData region, string text)
        {
            var list = new List<SamplePoint>();
            double mPerUnit = region.Spec.SizeKm * 1000.0 / RegionData.MapUnits;
            foreach (string item in text.Split(';'))
            {
                string[] xy = item.Split(',');
                list.Add(Make(region, double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture), mPerUnit, "grid"));
            }
            return list;
        }

        private static SamplePoint Make(RegionData region, double mx, double my, double mPerUnit, string origin)
        {
            int cell = region.CellFromMap((float)mx, (float)my);
            return new SamplePoint
            {
                Label = string.Format(CultureInfo.InvariantCulture, "X{0:F2}Y{1:F2}", mx, my),
                EastM = mx * mPerUnit,
                SouthM = my * mPerUnit,
                Origin = origin,
                Cell = cell,
                Biome = region.Biome[cell],
            };
        }

        internal static bool IsLand(RegionData region, double mx, double my)
        {
            int n = region.Resolution;
            int x = Math.Clamp((int)(mx / RegionData.MapUnits * n), 0, n - 1);
            int y = Math.Clamp((int)(my / RegionData.MapUnits * n), 0, n - 1);
            RegionBiome b = region.Biome[x + y * n];
            return region.Height[x + y * n] > 1f && b != RegionBiome.Ocean && b != RegionBiome.Lake && b != RegionBiome.River;
        }
    }

    /// <summary>
    /// 地域全体の規模と適用範囲。
    /// 規模は現実の山地の定義（Kapos et al. 2000, UNEP-WCMC の山地の6区分。半径7 km の標高差 300 m など）と比べられる量で出す。
    /// </summary>
    internal static class RegionScaleProbe
    {
        public static bool[] Measure(RegionData region, string tag, MeasurementSink sink, string outDir)
        {
            int n = region.Resolution;
            float cell = region.CellMeters;
            float[] h = region.Height;
            var land = new bool[n * n];
            var heights = new List<float>();
            for (int i = 0; i < h.Length; i++)
            {
                RegionBiome b = region.Biome[i];
                land[i] = h[i] > 0f && b != RegionBiome.Ocean && b != RegionBiome.Lake && b != RegionBiome.River;
                if (land[i]) heights.Add(h[i]);
            }
            heights.Sort();
            sink.Add("scale.region.land_share", tag, heights.Count / (double)h.Length, "share");
            var mountain = new bool[h.Length];
            if (heights.Count == 0) return mountain;
            sink.Add("scale.region.land_height_p50_m", tag, Percentile(heights, 0.50), "m");
            sink.Add("scale.region.land_height_p99_m", tag, Percentile(heights, 0.99), "m");
            sink.Add("scale.region.max_height_m", tag, heights[heights.Count - 1], "m");

            // 半径 7 km の標高差（正方形の窓で近似）
            int w = Math.Max(1, (int)Math.Round(7000.0 / cell));
            float[] ler = LocalRange(h, n, w);
            var lerLand = new List<float>();
            var slope = new float[n * n];
            int kaposLand = 0, mtnBiome = 0, mtnBiomeKapos = 0, tundraBiome = 0, tundraBiomeKapos = 0;
            var biomeCells = new Dictionary<RegionBiome, int>();
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = x + y * n;
                if (!land[i]) continue;
                lerLand.Add(ler[i]);
                float gx = (h[Math.Min(n - 1, x + 1) + y * n] - h[Math.Max(0, x - 1) + y * n]) / (2f * cell);
                float gy = (h[x + Math.Min(n - 1, y + 1) * n] - h[x + Math.Max(0, y - 1) * n]) / (2f * cell);
                float deg = (float)(Math.Atan(Math.Sqrt(gx * gx + gy * gy)) * 180.0 / Math.PI);
                slope[i] = deg;
                bool kapos = IsKaposMountain(h[i], deg, ler[i]);
                mountain[i] = kapos;
                if (kapos) kaposLand++;
                RegionBiome b = region.Biome[i];
                biomeCells[b] = biomeCells.TryGetValue(b, out int c) ? c + 1 : 1;
                if (IsMountainBiome(b))
                {
                    mtnBiome++;
                    if (kapos) mtnBiomeKapos++;
                }
                else if (b == RegionBiome.Tundra)
                {
                    tundraBiome++;
                    if (kapos) tundraBiomeKapos++;
                }
            }
            lerLand.Sort();
            sink.Add("scale.region.relief7km_p50_m", tag, Percentile(lerLand, 0.50), "m");
            sink.Add("scale.region.relief7km_p95_m", tag, Percentile(lerLand, 0.95), "m");
            sink.Add("scale.region.relief7km_max_m", tag, lerLand[lerLand.Count - 1], "m");
            sink.Add("scale.region.kapos_mountain_share", tag, kaposLand / (double)heights.Count, "share",
                where: "Kapos et al. 2000 の山地の定義を満たす陸の割合");
            if (mtnBiome > 0)
                sink.Add("scale.mountain_biome.kapos_share", tag, mtnBiomeKapos / (double)mtnBiome, "share",
                    where: "岩・雪のバイオームのうち、現実の山地の起伏を持つ割合（" + mtnBiome + " 升）。緯度由来の低平ツンドラは除く");
            if (tundraBiome > 0)
                sink.Add("scale.tundra_biome.kapos_share", tag, tundraBiomeKapos / (double)tundraBiome, "share",
                    where: "参考値: ツンドラのうち現実の山地の起伏を持つ割合（" + tundraBiome + " 升）");

            // 適用範囲：陸の面積のうち、各バイオームが占める割合と、3D の生態の層（RegionBiomeEcology）が付く割合
            int withEcology = 0;
            foreach (var kv in biomeCells)
            {
                sink.Add("coverage.biome_share." + kv.Key.ToString().ToLowerInvariant(), tag, kv.Value / (double)heights.Count, "share");
                if (RegionBiomeEcologyProfile.ProfileIdFor(kv.Key) != null) withEcology += kv.Value;
            }
            sink.Add("coverage.ecology_profile_share", tag, withEcology / (double)heights.Count, "share",
                where: "陸の面積のうち、バイオームに3Dの生態の層（植生・岩の散布）の定義がある割合");

            WriteReliefMap(Path.Combine(outDir, "region-relief7km.png"), region, ler, land);
            return mountain;
        }

        // ツンドラは TemperatureNorth=-3℃ のため低平な北岸平野（標高中央値 187〜247 m）を広く含むので山地判定から除く。
        // 本人回答 VCQ-007（01MAHA296JS2DHHP7357R4029N）で既定 UpliftMeters=150 m 維持・低平ツンドラ除外の方針。
        internal static bool IsMountainBiome(RegionBiome b)
        {
            return b == RegionBiome.Rock || b == RegionBiome.Snow;
        }

        /// <summary>Kapos et al. (2000) の山地の区分（標高・傾斜・半径7 km の標高差）。</summary>
        internal static bool IsKaposMountain(float elevation, float slopeDeg, float ler7km)
        {
            if (elevation >= 2500f) return true;
            if (elevation >= 1500f && slopeDeg >= 2f) return true;
            if (elevation >= 1000f && (slopeDeg >= 5f || ler7km > 300f)) return true;
            if (elevation >= 300f && ler7km > 300f) return true;
            return false;
        }

        internal static float[] LocalRange(float[] h, int n, int w)
        {
            var rowMax = new float[n * n];
            var rowMin = new float[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float mx = float.MinValue, mn = float.MaxValue;
                for (int k = Math.Max(0, x - w); k <= Math.Min(n - 1, x + w); k++)
                {
                    float v = Math.Max(0f, h[k + y * n]);
                    if (v > mx) mx = v;
                    if (v < mn) mn = v;
                }
                rowMax[x + y * n] = mx;
                rowMin[x + y * n] = mn;
            }
            var range = new float[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float mx = float.MinValue, mn = float.MaxValue;
                for (int k = Math.Max(0, y - w); k <= Math.Min(n - 1, y + w); k++)
                {
                    if (rowMax[x + k * n] > mx) mx = rowMax[x + k * n];
                    if (rowMin[x + k * n] < mn) mn = rowMin[x + k * n];
                }
                range[x + y * n] = mx - mn;
            }
            return range;
        }

        internal static double Percentile(List<float> sorted, double q)
        {
            if (sorted.Count == 0) return double.NaN;
            int i = Math.Clamp((int)Math.Round(q * (sorted.Count - 1)), 0, sorted.Count - 1);
            return sorted[i];
        }

        // 半径7 km の標高差を色で（300 m 未満は灰、300〜1000 m は緑〜黄、1000 m 以上は赤）。海は紺
        private static void WriteReliefMap(string file, RegionData region, float[] ler, bool[] land)
        {
            int n = region.Resolution;
            var px = new byte[n * n * 4];
            for (int i = 0; i < n * n; i++)
            {
                byte r, g, b;
                if (!land[i]) { r = 20; g = 30; b = 70; }
                else if (ler[i] < 300f) { byte v = (byte)(90 + Math.Min(120f, ler[i] / 300f * 120f)); r = v; g = v; b = v; }
                else
                {
                    float t = Math.Min(1f, (ler[i] - 300f) / 1200f);
                    r = (byte)(60 + 195 * t); g = (byte)(200 - 150 * t); b = 40;
                }
                px[4 * i] = r; px[4 * i + 1] = g; px[4 * i + 2] = b; px[4 * i + 3] = 255;
            }
            PngWriter.Write(file, px, n, n);
        }
    }

    /// <summary>
    /// チャンクの継ぎ目と起伏。地点ごとに近景 2×2 と、それを囲む中景を Player と同じ RegionChunkBuilder で作って測る。
    /// </summary>
    internal sealed class ChunkProbe
    {
        private readonly RegionData _region;
        private readonly string _tag;
        private readonly MeasurementSink _sink;
        private readonly string _outDir;
        private readonly RegionChunkPlanner _planner = new RegionChunkPlanner();
        private readonly StringBuilder _csv = new StringBuilder();
        private readonly double _world;
        /// <summary>地形の被覆（DS-017）の測定。近景 2×2 を共有して測る。</summary>
        internal SurfaceCoverProbe Cover;

        // 自己アフィンな地形（Hurst 指数 H）なら、帯の RMS は波長の H 乗に比例する。
        // 自然の地形の H は概ね 0.5〜0.9（なめらかな側の 0.8 を基準にする）。帯の中心は 18.4 m と 130.5 m。
        internal const double ReferenceHurst = 0.8;
        internal static readonly double ExpectedFineToCoarse = Math.Pow(18.4 / 130.5, ReferenceHurst);

        public ChunkProbe(RegionData region, string tag, MeasurementSink sink, string outDir)
        {
            _region = region;
            _tag = tag;
            _sink = sink;
            _outDir = outDir;
            _world = region.Spec.SizeKm * 1000.0;
            Directory.CreateDirectory(Path.Combine(outDir, "samples"));
            _csv.AppendLine("label,origin,biome,near_height_gap_m,near_normal_gap_deg,near_albedo_jump,near_mid_step_p95_m,near_mid_step_max_m,near_mid_color_delta,mid_height_gap_m,mid_albedo_jump,block_relief_m,fine_rms_m,fine_detail_index,visible_relief_m,near_albedo_step,grid_crease_ratio,near_albedo_line,mid_albedo_line,inner_line_ratio,inner_lines");
        }

        public void Measure(SamplePoint p, bool kaposMountain)
        {
            string subject = _tag + "/" + p.Label;
            string where = "biome=" + p.Biome.ToString().ToLowerInvariant() + ";origin=" + p.Origin;
            RegionChunkSpecs(out var nearSpec, out var midSpec);
            int maxNear = (int)Math.Ceiling(_world / nearSpec.ChunkMeters) - 2;
            int cx = Math.Clamp((int)Math.Floor(p.EastM / nearSpec.ChunkMeters), 0, maxNear);
            int cz = Math.Clamp((int)Math.Floor(p.SouthM / nearSpec.ChunkMeters), 0, maxNear);
            var near = new RegionChunkData[2, 2];
            for (int dz = 0; dz < 2; dz++)
            for (int dx = 0; dx < 2; dx++)
                near[dx, dz] = RegionChunkBuilder.Build(_region, _planner, new RegionChunkId(RegionChunkRing.Near, cx + dx, cz + dz));

            bool town = false;
            foreach (var c in near) town |= c.Town != null || c.Streets != null;
            where += ";town=" + (town ? "1" : "0");
            Cover?.Measure(p, near, subject, where);

            // 近景どうしの継ぎ目（4本の辺）
            var edge = new EdgeStats();
            CompareEdge(near[0, 0], near[1, 0], true, edge);
            CompareEdge(near[0, 1], near[1, 1], true, edge);
            CompareEdge(near[0, 0], near[0, 1], false, edge);
            CompareEdge(near[1, 0], near[1, 1], false, edge);

            // 近景と中景の境（近景 2×2 の外周を 4 m おきに）
            var mids = new Dictionary<RegionChunkId, RegionChunkData>();
            double x0 = near[0, 0].MinEastM, z0 = near[0, 0].MinSouthM;
            double span = 2 * nearSpec.ChunkMeters;
            var steps = new List<float>();
            double colorSum = 0;
            int colorCount = 0;
            for (double t = 0; t <= span; t += 4.0)
            {
                foreach (var (ex, ez) in new[] { (x0 + t, z0), (x0 + t, z0 + span), (x0, z0 + t), (x0 + span, z0 + t) })
                {
                    RegionChunkData nearChunk = NearAt(near, ex, ez, nearSpec.ChunkMeters, x0, z0);
                    RegionChunkId midId = ClampedId(RegionChunkRing.Mid, ex, ez, midSpec.ChunkMeters);
                    if (!mids.TryGetValue(midId, out RegionChunkData mid))
                        mids[midId] = mid = RegionChunkBuilder.Build(_region, _planner, midId);
                    float hn = nearChunk.HeightAt(ex, ez);
                    float hm = mid.HeightAt(ex, ez);
                    // 実行時は中景の近景に覆われた区画を切り抜き、境の辺に近景の頂点を足して縫う
                    // （RegionChunkView.CoverageWork の MatchVertex・AppendBorder）。中景の格子線が近景の外周に
                    // 重なる所はそこで縫われて近景と同じ高さになる。重ならない所（格子がずれた配置）だけ生の差が残る。
                    bool southEdge = ez == z0 || ez == z0 + span;
                    if (OnMidGridLine(mid, southEdge ? ez - mid.MinSouthM : ex - mid.MinEastM)) hm = hn;
                    if (hn <= 0f && hm <= 0f) continue;
                    steps.Add(Math.Abs(hn - hm));
                    if (TryAlbedo(nearChunk, ex, ez, out var cn) && TryAlbedo(mid, ex, ez, out var cm))
                    {
                        colorSum += (Math.Abs(cn.r - cm.r) + Math.Abs(cn.g - cm.g) + Math.Abs(cn.b - cm.b)) / 3.0;
                        colorCount++;
                    }
                }
            }
            steps.Sort();

            // 中景どうしの継ぎ目（地点を含む中景と東隣・南隣）
            var midEdge = new EdgeStats();
            RegionChunkId m0 = ClampedId(RegionChunkRing.Mid, p.EastM, p.SouthM, midSpec.ChunkMeters);
            int maxMid = (int)Math.Ceiling(_world / midSpec.ChunkMeters) - 2;
            m0 = new RegionChunkId(RegionChunkRing.Mid, Math.Min(m0.X, maxMid), Math.Min(m0.Z, maxMid));
            RegionChunkData midA = GetMid(mids, m0);
            CompareEdge(midA, GetMid(mids, new RegionChunkId(RegionChunkRing.Mid, m0.X + 1, m0.Z)), true, midEdge);
            CompareEdge(midA, GetMid(mids, new RegionChunkId(RegionChunkRing.Mid, m0.X, m0.Z + 1)), false, midEdge);

            // 起伏（近景 2×2 をつないだ高さで、細かい帯と粗い帯の RMS の比）
            int n = near[0, 0].Resolution;
            int bn = 2 * n - 1;
            float[] block = new float[bn * bn];
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                RegionChunkData c = near[x < n ? 0 : 1, z < n ? 0 : 1];
                int lx = x < n ? x : x - (n - 1);
                int lz = z < n ? z : z - (n - 1);
                block[x + z * bn] = Math.Max(0f, c.TerrainData.Height[lx + lz * n]);
            }
            float cell = near[0, 0].CellMeters;
            Relief(block, bn, cell, out double blockRelief, out double fineRms, out double coarseRms);
            double detailIndex = coarseRms > 0.5 ? (fineRms / coarseRms) / ExpectedFineToCoarse : double.NaN;
            double visible = VisibleRelief(p.EastM, p.SouthM, 3840.0);
            double nearEdgeLine = double.NaN, innerLine = double.NaN, midEdgeLine = double.NaN;
            int innerLines = 0;
            if (near[0, 0].AlbedoPixels != null && near[0, 0].AlbedoSize == n)
            {
                int edgeIndex = n - 2; // 列 l は l と l+1 の間。チャンクの辺は n-1 なので、その両隣 n-2・n-1
                float[] lum = Luminance(near, 2, 2, n);
                LineRatios(lum, bn, bn, (col, l) => l == edgeIndex || l == edgeIndex + 1, out nearEdgeLine, out innerLine, out innerLines);
            }
            RegionChunkData midB = GetMid(mids, new RegionChunkId(RegionChunkRing.Mid, m0.X + 1, m0.Z));
            int mn = midA.Resolution;
            if (midA.AlbedoPixels != null && midB.AlbedoPixels != null && midA.AlbedoSize == mn && midB.AlbedoSize == mn)
            {
                var pair = new RegionChunkData[2, 1];
                pair[0, 0] = midA;
                pair[1, 0] = midB;
                float[] lum = Luminance(pair, 2, 1, mn);
                LineRatios(lum, 2 * (mn - 1) + 1, mn, (col, l) => col && (l == mn - 2 || l == mn - 1), out midEdgeLine, out _, out _);
            }
            double crease = GridCrease(block, bn, cell, near[0, 0].MinEastM, near[0, 0].MinSouthM, _region.CellMeters, _region.Spec.Seed);

            _sink.Add("seam.near.height_gap_m", subject, edge.MaxHeightGap, "m", where);
            if (edge.NormalCount > 0) _sink.Add("seam.near.normal_gap_deg", subject, edge.MaxNormalGap, "deg", where);
            if (edge.AlbedoCount > 0)
            {
                _sink.Add("seam.near.albedo_step", subject, edge.MaxAlbedoStep, "rgb", where);
            }
            if (steps.Count > 0)
            {
                _sink.Add("seam.near_mid.step_p95_m", subject, steps[(int)(0.95 * (steps.Count - 1))], "m", where);
                _sink.Add("seam.near_mid.step_max_m", subject, steps[steps.Count - 1], "m", where);
            }
            if (colorCount > 0) _sink.Add("seam.near_mid.color_delta", subject, colorSum / colorCount, "rgb", where);
            _sink.Add("seam.mid.height_gap_m", subject, midEdge.MaxHeightGap, "m", where);
            string ev = "samples/" + p.Label + "-albedo.png";
            if (!double.IsNaN(nearEdgeLine)) _sink.Add("seam.near.albedo_line", subject, nearEdgeLine, "ratio", where, ev);
            if (!double.IsNaN(midEdgeLine)) _sink.Add("seam.mid.albedo_line", subject, midEdgeLine, "ratio", where);
            if (!double.IsNaN(innerLine))
            {
                _sink.Add("texture.straight_line_ratio", subject, innerLine, "ratio", where, ev);
                _sink.Add("texture.straight_line_count", subject, innerLines, "lines", where, ev);
            }
            _sink.Add("relief.block_relief_m", subject, blockRelief, "m", where);
            _sink.Add("relief.fine_rms_m", subject, fineRms, "m", where);
            // 平地は比べない（粗い帯の起伏が 3 m 未満は対象外）
            if (coarseRms >= 3.0) _sink.Add("relief.fine_detail_index", subject, detailIndex, "ratio", where, "samples/" + p.Label + "-shade.png");
            _sink.Add("scale.visible_relief_m", subject, visible, "m", where);
            Horizon(p.EastM, p.SouthM, out double horizonP50, out double horizonMax);
            // 判定対象は角度を見る前に地形と地点種別で決める。除外地点も測定値は残す。
            string viewpoint = p.SummitSite ? "summit" :
                p.Biome == RegionBiome.Tundra && !kaposMountain ? "low_tundra" : "ground";
            _sink.Add("scale.horizon_angle_p50_deg", subject, horizonP50, "deg", where + ";viewpoint=" + viewpoint);
            _sink.Add("scale.horizon_angle_max_deg", subject, horizonMax, "deg", where);
            if (coarseRms >= 3.0) _sink.Add("relief.grid_crease_ratio", subject, crease, "ratio", where, "samples/" + p.Label + "-shade.png");
            if (blockRelief >= 200.0)
            {
                // 山肌の水の抜けない窪み：侵食された山は谷がつながり、雨はどこからでも外へ抜ける。
                // ノイズを重ねただけの山はこぶの間に閉じた窪みが散らばる（卵ケース状）。深さ 1 m 以上の窪みの面積の割合。
                _sink.Add("relief.closed_basin_share", subject, ClosedBasinShare(block, bn, 1.0f), "share", where, "samples/" + p.Label + "-shade.png");
                if (near[0, 0].AlbedoPixels != null && near[0, 0].AlbedoSize == n)
                {
                    double vr = VegetationSlopeRatio(near, n, block, bn, cell);
                    if (!double.IsNaN(vr)) _sink.Add("texture.vegetation_steep_ratio", subject, vr, "ratio", where, "samples/" + p.Label + "-albedo.png");
                }
            }
            SlopeShares(block, bn, cell, out double steepShare, out double slopeP99, out double walkBlockShare);
            if (blockRelief >= 200.0)
            {
                _sink.Add("relief.steep_share", subject, steepShare, "share", where + ";block_relief_m=" + blockRelief.ToString("F0", CultureInfo.InvariantCulture));
                _sink.Add("relief.slope_p99_deg", subject, slopeP99, "deg", where);
                // キャラクターの登れない 54° 超の割合（DS-017 課題2 の守り。段丘の蹴上げで増えすぎないかを見る）
                _sink.Add("relief.over54_share", subject, walkBlockShare, "share", where);
            }

            _csv.AppendLine(string.Join(",", p.Label, p.Origin, p.Biome.ToString().ToLowerInvariant(),
                F(edge.MaxHeightGap), F(edge.MaxNormalGap), F(edge.MaxAlbedoJump),
                F(steps.Count > 0 ? steps[(int)(0.95 * (steps.Count - 1))] : double.NaN), F(steps.Count > 0 ? steps[steps.Count - 1] : double.NaN),
                F(colorCount > 0 ? colorSum / colorCount : double.NaN), F(midEdge.MaxHeightGap), F(midEdge.MaxAlbedoJump),
                F(blockRelief), F(fineRms), F(detailIndex), F(visible), F(edge.MaxAlbedoStep), F(coarseRms >= 3.0 ? crease : double.NaN), F(nearEdgeLine), F(midEdgeLine), F(innerLine), innerLines.ToString(CultureInfo.InvariantCulture)));

            WriteSampleImages(p.Label, near, n, block, bn, cell);
        }

        public void WriteEvidence()
        {
            File.WriteAllText(Path.Combine(_outDir, "samples.csv"), _csv.ToString(), new UTF8Encoding(false));
        }

        private static string F(double v)
        {
            return double.IsNaN(v) ? "" : v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private void RegionChunkSpecs(out RegionChunkRingSpec near, out RegionChunkRingSpec mid)
        {
            near = _planner.GetSpec(RegionChunkRing.Near);
            mid = _planner.GetSpec(RegionChunkRing.Mid);
        }

        private RegionChunkId ClampedId(RegionChunkRing ring, double e, double s, float size)
        {
            int max = (int)Math.Ceiling(_world / size) - 1;
            return new RegionChunkId(ring, Math.Clamp((int)Math.Floor(e / size), 0, max), Math.Clamp((int)Math.Floor(s / size), 0, max));
        }

        private RegionChunkData GetMid(Dictionary<RegionChunkId, RegionChunkData> mids, RegionChunkId id)
        {
            if (!mids.TryGetValue(id, out RegionChunkData c)) mids[id] = c = RegionChunkBuilder.Build(_region, _planner, id);
            return c;
        }

        private static RegionChunkData NearAt(RegionChunkData[,] near, double e, double s, float size, double x0, double z0)
        {
            int ix = Math.Clamp((int)Math.Floor((e - x0) / size), 0, 1);
            int iz = Math.Clamp((int)Math.Floor((s - z0) / size), 0, 1);
            return near[ix, iz];
        }

        private sealed class EdgeStats
        {
            public double MaxHeightGap;
            public double MaxNormalGap;
            public int NormalCount;
            public double MaxAlbedoJump;
            public double MaxAlbedoStep;
            public int AlbedoCount;
        }

        /// <summary>a の東（eastward=true）または南の辺と、b の西または北の辺を比べる。</summary>
        private static void CompareEdge(RegionChunkData a, RegionChunkData b, bool eastward, EdgeStats stats)
        {
            int n = a.Resolution;
            if (b.Resolution != n) return;
            float[] ha = a.TerrainData.Height, hb = b.TerrainData.Height;
            bool normals = a.MeshPart != null && b.MeshPart != null && a.MeshPart.GridIndex == null && b.MeshPart.GridIndex == null
                           && a.MeshPart.Normals != null && b.MeshPart.Normals != null;
            bool albedo = a.AlbedoPixels != null && b.AlbedoPixels != null && a.AlbedoSize == n && b.AlbedoSize == n;
            for (int k = 0; k < n; k++)
            {
                int ia = eastward ? (n - 1) + k * n : k + (n - 1) * n;
                int ib = eastward ? 0 + k * n : k + 0 * n;
                float ya = Math.Max(0f, ha[ia]), yb = Math.Max(0f, hb[ib]);
                if (ya <= 0f && yb <= 0f) continue;
                stats.MaxHeightGap = Math.Max(stats.MaxHeightGap, Math.Abs(ya - yb));
                if (normals)
                {
                    float[] na = a.MeshPart.Normals, nb = b.MeshPart.Normals;
                    double dot = na[3 * ia] * nb[3 * ib] + na[3 * ia + 1] * nb[3 * ib + 1] + na[3 * ia + 2] * nb[3 * ib + 2];
                    double deg = Math.Acos(Math.Clamp(dot, -1.0, 1.0)) * 180.0 / Math.PI;
                    stats.MaxNormalGap = Math.Max(stats.MaxNormalGap, deg);
                    stats.NormalCount++;
                }
            }
            if (albedo) AlbedoStrips(a, b, eastward, stats);
        }

        /// <summary>
        /// 辺をまたぐ地面の色の段差。辺に沿って 64 m ごとに、辺の両側 8 画素の帯の平均色を比べ、
        /// 同じ側の内側の帯どうしの差（8〜16 画素）で割る。画素ごとの細かい模様に埋もれない、帯の明るさ・色味のずれを見る。
        /// </summary>
        private static void AlbedoStrips(RegionChunkData a, RegionChunkData b, bool eastward, EdgeStats stats)
        {
            int n = a.Resolution;
            const int strip = 8, seg = 32;
            var ratios = new List<double>();
            double absSum = 0;
            int absCount = 0;
            for (int s0 = 0; s0 + seg <= n; s0 += seg)
            {
                double[] ea = StripMean(a.AlbedoPixels, n, eastward, true, 1, strip, s0, seg);
                double[] ia = StripMean(a.AlbedoPixels, n, eastward, true, 1 + strip, strip, s0, seg);
                double[] eb = StripMean(b.AlbedoPixels, n, eastward, false, 1, strip, s0, seg);
                double[] ib = StripMean(b.AlbedoPixels, n, eastward, false, 1 + strip, strip, s0, seg);
                double edgeDelta = Delta(ea, eb);
                double interior = 0.5 * (Delta(ea, ia) + Delta(eb, ib));
                ratios.Add(edgeDelta / Math.Max(0.75, interior));
                absSum += edgeDelta;
                absCount++;
            }
            if (ratios.Count == 0) return;
            ratios.Sort();
            double median = ratios[ratios.Count / 2];
            stats.MaxAlbedoJump = Math.Max(stats.MaxAlbedoJump, median);
            stats.MaxAlbedoStep = Math.Max(stats.MaxAlbedoStep, absSum / absCount);
            stats.AlbedoCount++;
        }

        // 辺から offset 画素内側（a は辺の手前側、b は辺の向こう側）、幅 width 画素、辺に沿って [s0, s0+len) の帯の平均 RGB
        private static double[] StripMean(byte[] px, int n, bool eastward, bool isA, int offset, int width, int s0, int len)
        {
            double r = 0, g = 0, bl = 0;
            int count = 0;
            for (int k = s0; k < s0 + len; k++)
            for (int w = 0; w < width; w++)
            {
                int across = isA ? (n - 1 - offset - w) : (offset + w);
                int i = eastward ? across + k * n : k + across * n;
                r += px[4 * i]; g += px[4 * i + 1]; bl += px[4 * i + 2];
                count++;
            }
            return new[] { r / count, g / count, bl / count };
        }

        private static double Delta(double[] p, double[] q)
        {
            return (Math.Abs(p[0] - q[0]) + Math.Abs(p[1] - q[1]) + Math.Abs(p[2] - q[2])) / 3.0;
        }

        private static double ColorDiff(byte[] pa, int ia, byte[] pb, int ib)
        {
            return (Math.Abs(pa[4 * ia] - pb[4 * ib]) + Math.Abs(pa[4 * ia + 1] - pb[4 * ib + 1]) + Math.Abs(pa[4 * ia + 2] - pb[4 * ib + 2])) / 3.0;
        }

        internal static bool TryAlbedo(RegionChunkData c, double e, double s, out (int r, int g, int b) color)
        {
            color = default;
            if (c.AlbedoPixels == null || c.AlbedoSize <= 1) return false;
            int n = c.AlbedoSize;
            int x = Math.Clamp((int)Math.Round((e - c.MinEastM) / c.SizeMeters * (n - 1)), 0, n - 1);
            int z = Math.Clamp((int)Math.Round((s - c.MinSouthM) / c.SizeMeters * (n - 1)), 0, n - 1);
            int i = 4 * (x + z * n);
            color = (c.AlbedoPixels[i], c.AlbedoPixels[i + 1], c.AlbedoPixels[i + 2]);
            return true;
        }

        /// <summary>
        /// 高さの格子の起伏。細かい帯（箱の幅 10 m と 34 m の差）と粗い帯（66 m と 258 m の差）の RMS を、
        /// 箱が端で切れない中央だけで測る。
        /// </summary>
        internal static void Relief(float[] h, int n, float cell, out double relief, out double fineRms, out double coarseRms)
        {
            float mn = float.MaxValue, mx = float.MinValue;
            foreach (float v in h) { if (v < mn) mn = v; if (v > mx) mx = v; }
            relief = mx - mn;
            var integral = new double[(n + 1) * (n + 1)];
            for (int y = 0; y < n; y++)
            {
                double row = 0;
                for (int x = 0; x < n; x++)
                {
                    row += h[x + y * n];
                    integral[(x + 1) + (y + 1) * (n + 1)] = integral[(x + 1) + y * (n + 1)] + row;
                }
            }
            int r1 = Math.Max(1, (int)Math.Round(5.0 / cell)), r2 = Math.Max(r1 + 1, (int)Math.Round(17.0 / cell));
            int r3 = Math.Max(r2 + 1, (int)Math.Round(33.0 / cell)), r4 = Math.Max(r3 + 1, (int)Math.Round(129.0 / cell));
            int margin = r4;
            double sf = 0, sc = 0;
            int count = 0;
            for (int y = margin; y < n - margin; y++)
            for (int x = margin; x < n - margin; x++)
            {
                double f = Box(integral, n, x, y, r1) - Box(integral, n, x, y, r2);
                double c = Box(integral, n, x, y, r3) - Box(integral, n, x, y, r4);
                sf += f * f;
                sc += c * c;
                count++;
            }
            fineRms = count > 0 ? Math.Sqrt(sf / count) : double.NaN;
            coarseRms = count > 0 ? Math.Sqrt(sc / count) : double.NaN;
        }

        /// <summary>
        /// 地域の高さの格子（250 m）の線に沿った折れ目の強さ。近景の高さは粗い格子の双一次補間が土台なので、
        /// 格子の線の上に曲率が集まると、山肌に直線の折れ目（切れ目のような筋）が見える。
        /// 格子の線から 1 セル（2 m）以内の曲率の平均 ÷ 線から 20 m 以上離れた所の曲率の平均。自然の地形なら 1 前後。
        /// </summary>
        internal static double GridCrease(float[] h, int n, float cell, double minEast, double minSouth, float coarseCell, int regionSeed)
        {
            // 近景の高さと同じ歪め方（RegionChunkBuilder.WarpDetailPoint）で、粗い格子の節（qx・qy が整数）の線からの距離を測る
            uint seed = unchecked((uint)regionSeed * 1597334677u + 3812015801u);
            double onSum = 0, offSum = 0;
            int onCount = 0, offCount = 0;
            for (int z = 1; z < n - 1; z++)
            for (int x = 1; x < n - 1; x++)
            {
                int i = x + z * n;
                double lap = Math.Abs(h[i - 1] + h[i + 1] + h[i - n] + h[i + n] - 4 * h[i]) / (cell * cell);
                RegionChunkBuilder.WarpDetailPoint(minEast + x * (double)cell, minSouth + z * (double)cell, coarseCell, seed,
                    out float qx, out float qy);
                double fx = qx - Math.Floor(qx), fz = qy - Math.Floor(qy);
                double d = Math.Min(Math.Min(fx, 1 - fx), Math.Min(fz, 1 - fz)) * coarseCell;
                if (d <= cell) { onSum += lap; onCount++; }
                else if (d >= 20.0) { offSum += lap; offCount++; }
            }
            if (onCount == 0 || offCount == 0 || offSum <= 0) return double.NaN;
            return (onSum / onCount) / (offSum / offCount);
        }

        /// <summary>2 m の格子で、傾斜 35 度を超える面の割合と、傾斜の 99 パーセンタイル（度）。崖・岩場が地形にあるかの目安。</summary>
        internal static void SlopeShares(float[] h, int n, float cell, out double steepShare, out double p99, out double over54Share)
        {
            var slopes = new List<float>((n - 2) * (n - 2));
            int steep = 0, over54 = 0;
            for (int z = 1; z < n - 1; z++)
            for (int x = 1; x < n - 1; x++)
            {
                int i = x + z * n;
                double gx = (h[i + 1] - h[i - 1]) / (2 * cell), gz = (h[i + n] - h[i - n]) / (2 * cell);
                float deg = (float)(Math.Atan(Math.Sqrt(gx * gx + gz * gz)) * 180.0 / Math.PI);
                slopes.Add(deg);
                if (deg > 35f) steep++;
                if (deg > 54f) over54++;
            }
            steepShare = slopes.Count > 0 ? steep / (double)slopes.Count : double.NaN;
            over54Share = slopes.Count > 0 ? over54 / (double)slopes.Count : double.NaN;
            slopes.Sort();
            p99 = slopes.Count > 0 ? slopes[(int)(0.99 * (slopes.Count - 1))] : double.NaN;
        }

        /// <summary>
        /// 地面の色の直線の切れ目。輝度の隣の列との差の絶対値を、列ごとに 128 画素の区間で平均し（s）、
        /// 同じ区間の左右 3〜16 列の s の中央値で割る。模様が辺で切れる・色が段になると、その列だけ s が跳ねる。
        /// 自然な模様なら 1 前後。列（縦の線）と行（横の線）の両方を見る。
        /// </summary>
        internal static void LineRatios(float[] lum, int w, int h, Func<bool, int, bool> isEdgeLine,
            out double edgeMax, out double otherMax, out int otherLines)
        {
            edgeMax = 0; otherMax = 0; otherLines = 0;
            const int seg = 128, reach = 16;
            foreach (bool columns in new[] { true, false })
            {
                int lines = columns ? w - 1 : h - 1;
                int along = columns ? h : w;
                int segs = along / seg;
                if (segs == 0) continue;
                var sv = new double[lines * segs];
                for (int l = 0; l < lines; l++)
                for (int k = 0; k < segs; k++)
                {
                    double sum = 0;
                    int valid = 0;
                    for (int t = k * seg; t < (k + 1) * seg; t++)
                    {
                        int a = columns ? l + t * w : t + l * w;
                        int b = columns ? (l + 1) + t * w : t + (l + 1) * w;
                        if (float.IsNaN(lum[a]) || float.IsNaN(lum[b])) continue; // 水と岸（Luminance が NaN にした画素）は数えない
                        sum += Math.Abs(lum[b] - lum[a]);
                        valid++;
                    }
                    sv[l * segs + k] = valid >= seg / 2 ? sum / valid : double.NaN;
                }
                var nb = new List<double>(2 * reach);
                for (int l = reach; l < lines - reach; l++)
                {
                    bool edge = isEdgeLine(columns, l);
                    bool lineFlag = false;
                    for (int k = 0; k < segs; k++)
                    {
                        if (double.IsNaN(sv[l * segs + k])) continue;
                        nb.Clear();
                        for (int d = 3; d <= reach; d++)
                        {
                            if (!double.IsNaN(sv[(l - d) * segs + k])) nb.Add(sv[(l - d) * segs + k]);
                            if (!double.IsNaN(sv[(l + d) * segs + k])) nb.Add(sv[(l + d) * segs + k]);
                        }
                        if (nb.Count < reach) continue;
                        nb.Sort();
                        double baseLine = Math.Max(0.25, nb[nb.Count / 2]);
                        double ratio = sv[l * segs + k] / baseLine;
                        if (edge) edgeMax = Math.Max(edgeMax, ratio);
                        else
                        {
                            otherMax = Math.Max(otherMax, ratio);
                            if (ratio > 1.8) lineFlag = true;
                        }
                    }
                    if (lineFlag) otherLines++;
                }
            }
        }

        /// <summary>深さ minDepth 以上の閉じた窪みの面積の割合（外周から水を満たす priority-flood）。高さ 0 以下（水）は数えない。</summary>
        internal static double ClosedBasinShare(float[] h, int n, float minDepth)
        {
            var filled = new float[h.Length];
            var done = new bool[h.Length];
            var queue = new PriorityQueue<int, float>();
            for (int i = 0; i < n; i++)
            {
                foreach (int k in new[] { i, i + (n - 1) * n, i * n, (n - 1) + i * n })
                {
                    if (done[k]) continue;
                    done[k] = true; filled[k] = h[k]; queue.Enqueue(k, h[k]);
                }
            }
            while (queue.TryDequeue(out int k, out float level))
            {
                int x = k % n, z = k / n;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, zz = z + dz;
                    if ((dx == 0 && dz == 0) || xx < 0 || zz < 0 || xx >= n || zz >= n) continue;
                    int j = xx + zz * n;
                    if (done[j]) continue;
                    done[j] = true;
                    filled[j] = Math.Max(h[j], level);
                    queue.Enqueue(j, filled[j]);
                }
            }
            int land = 0, basin = 0;
            for (int i = 0; i < h.Length; i++)
            {
                if (h[i] <= 0f) continue;
                land++;
                if (filled[i] - h[i] >= minDepth) basin++;
            }
            return land > 0 ? basin / (double)land : 0.0;
        }

        /// <summary>
        /// 急な斜面（35°超）の植生の割合 ÷ 緩い斜面（20°未満）の植生の割合。植生は緑が赤・青の平均より 12 以上強い画素。
        /// 実際の山は急な所ほど岩が出て植生が減る（1 よりかなり小さい）。斜面と関係なく斑点を塗ると 1 前後になる。
        /// どちらかが 5% 未満、または緩い側の植生が 5% 未満なら比べない。
        /// </summary>
        internal static double VegetationSlopeRatio(RegionChunkData[,] near, int n, float[] block, int bn, float cell)
        {
            double t35 = Math.Tan(35 * Math.PI / 180), t20 = Math.Tan(20 * Math.PI / 180);
            int steep = 0, steepVeg = 0, gentle = 0, gentleVeg = 0;
            for (int z = 1; z < bn - 1; z++)
            for (int x = 1; x < bn - 1; x++)
            {
                int i = x + z * bn;
                if (block[i] <= 0f) continue;
                double gx = (block[i + 1] - block[i - 1]) / (2 * cell), gz = (block[i + bn] - block[i - bn]) / (2 * cell);
                double g = Math.Sqrt(gx * gx + gz * gz);
                RegionChunkData c = near[x < n ? 0 : 1, z < n ? 0 : 1];
                int lx = x < n ? x : x - (n - 1), lz = z < n ? z : z - (n - 1);
                int k = 4 * (lx + lz * n);
                bool veg = c.AlbedoPixels[k + 1] - 0.5 * (c.AlbedoPixels[k] + c.AlbedoPixels[k + 2]) > 12;
                if (g > t35) { steep++; if (veg) steepVeg++; }
                else if (g < t20) { gentle++; if (veg) gentleVeg++; }
            }
            int all = (bn - 2) * (bn - 2);
            if (steep < all * 0.05 || gentle < all * 0.05 || gentleVeg < gentle * 0.05) return double.NaN;
            return (steepVeg / (double)steep) / (gentleVeg / (double)gentle);
        }

        internal static float[] Luminance(RegionChunkData[,] chunks, int cols, int rows, int n)
        {
            int w = cols * (n - 1) + 1, h = rows * (n - 1) + 1;
            var lum = new float[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                RegionChunkData c = chunks[Math.Min(cols - 1, x / (n - 1)), Math.Min(rows - 1, z / (n - 1))];
                int lx = x - Math.Min(cols - 1, x / (n - 1)) * (n - 1);
                int lz = z - Math.Min(rows - 1, z / (n - 1)) * (n - 1);
                int i = 4 * (lx + lz * n);
                lum[x + z * w] = 0.299f * c.AlbedoPixels[i] + 0.587f * c.AlbedoPixels[i + 1] + 0.114f * c.AlbedoPixels[i + 2];
            }
            // 川・湖・海とその岸（3 画素）は地面の模様の線ではないので NaN にして、線の検査から外す
            // （まっすぐな川の区間が「四角い継ぎはぎの直線」として最悪値になっていた。2026-12-20 VCQ-001）
            var water = new bool[w * h];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                RegionChunkData c = chunks[Math.Min(cols - 1, x / (n - 1)), Math.Min(rows - 1, z / (n - 1))];
                int lx = x - Math.Min(cols - 1, x / (n - 1)) * (n - 1);
                int lz = z - Math.Min(rows - 1, z / (n - 1)) * (n - 1);
                int j = lx + lz * n;
                RegionData d = c.TerrainData;
                if (d.Height[j] <= 0f || d.LakeDepth[j] > 0f || (d.WaterCoverage != null && d.WaterCoverage[j] > 0.02f))
                    water[x + z * w] = true;
            }
            const int bank = 3;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!water[x + z * w]) continue;
                for (int dz = -bank; dz <= bank; dz++)
                for (int dx = -bank; dx <= bank; dx++)
                {
                    int xx = x + dx, zz = z + dz;
                    if (xx >= 0 && xx < w && zz >= 0 && zz < h) lum[xx + zz * w] = float.NaN;
                }
            }
            return lum;
        }

        private static double Box(double[] integral, int n, int x, int y, int r)
        {
            int x0 = x - r, y0 = y - r, x1 = x + r + 1, y1 = y + r + 1;
            int w = n + 1;
            double sum = integral[x1 + y1 * w] - integral[x0 + y1 * w] - integral[x1 + y0 * w] + integral[x0 + y0 * w];
            return sum / ((2 * r + 1) * (2 * r + 1));
        }

        /// <summary>地点のまわり（中景の 5×5 とほぼ同じ 7.7 km 四方）で見える標高差。地域の高さの格子から測る。</summary>
        private double VisibleRelief(double e, double s, double half)
        {
            int n = _region.Resolution;
            double cell = _world / n;
            int x0 = Math.Clamp((int)((e - half) / cell), 0, n - 1), x1 = Math.Clamp((int)((e + half) / cell), 0, n - 1);
            int y0 = Math.Clamp((int)((s - half) / cell), 0, n - 1), y1 = Math.Clamp((int)((s + half) / cell), 0, n - 1);
            float mn = float.MaxValue, mx = float.MinValue;
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float v = Math.Max(0f, _region.Height[x + y * n]);
                if (v < mn) mn = v;
                if (v > mx) mx = v;
            }
            return mx - mn;
        }

        /// <summary>
        /// 地点の地上（目の高さ 1.7 m）から 72 方位を 20 km まで見て、地平線の見上げ角（地球の丸みを引く）。
        /// 周りの山がどれだけ大きく見えるかの量。方位の中央値と最大。
        /// </summary>
        private void Horizon(double e, double s, out double p50, out double max)
        {
            int n = _region.Resolution;
            double cell = _world / n;
            const double R = 6371000.0;
            double eye = Math.Max(0f, SampleRegion(e, s, n, cell)) + 1.7;
            var angles = new List<double>(72);
            for (int k = 0; k < 72; k++)
            {
                double az = k * Math.PI * 2 / 72;
                double dx = Math.Cos(az), dz = Math.Sin(az);
                double best = -90;
                for (double d = 100; d <= 20000; d += 50)
                {
                    double x = e + dx * d, z = s + dz * d;
                    if (x < 0 || z < 0 || x >= _world || z >= _world) break;
                    double h = Math.Max(0f, SampleRegion(x, z, n, cell)) - d * d / (2 * R);
                    double ang = Math.Atan2(h - eye, d) * 180.0 / Math.PI;
                    if (ang > best) best = ang;
                }
                angles.Add(best);
            }
            angles.Sort();
            p50 = angles[angles.Count / 2];
            max = angles[angles.Count - 1];
        }

        /// <summary>中景の中の位置（m）が中景の格子線の上か（1 cm 以内）。</summary>
        private static bool OnMidGridLine(RegionChunkData mid, double offsetM)
        {
            double k = offsetM / mid.CellMeters;
            return Math.Abs(k - Math.Round(k)) * mid.CellMeters < 0.01;
        }

        private float SampleRegion(double e, double s, int n, double cell)
        {
            return RegionChunkBuilder.SampleCoarseHeight(_region.Height, n, (float)(e / cell - 0.5), (float)(s / cell - 0.5));
        }

        // 証拠：近景 2×2 の地面の色と、北西の光の陰影（1画素 = 2 m）
        private void WriteSampleImages(string label, RegionChunkData[,] near, int n, float[] block, int bn, float cell)
        {
            string dir = Path.Combine(_outDir, "samples");
            if (near[0, 0].AlbedoPixels != null && near[0, 0].AlbedoSize == n)
            {
                var px = new byte[bn * bn * 4];
                for (int z = 0; z < bn; z++)
                for (int x = 0; x < bn; x++)
                {
                    RegionChunkData c = near[x < n ? 0 : 1, z < n ? 0 : 1];
                    int lx = x < n ? x : x - (n - 1);
                    int lz = z < n ? z : z - (n - 1);
                    int si = 4 * (lx + lz * n), di = 4 * (x + z * bn);
                    px[di] = c.AlbedoPixels[si]; px[di + 1] = c.AlbedoPixels[si + 1]; px[di + 2] = c.AlbedoPixels[si + 2]; px[di + 3] = 255;
                }
                PngWriter.Write(Path.Combine(dir, label + "-albedo.png"), px, bn, bn);
            }
            var shade = new byte[bn * bn * 4];
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                float hl = block[Math.Max(0, x - 1) + z * bn], hr = block[Math.Min(bn - 1, x + 1) + z * bn];
                float hu = block[x + Math.Max(0, z - 1) * bn], hd = block[x + Math.Min(bn - 1, z + 1) * bn];
                double sx = (hr - hl) / (2 * cell), sz = (hd - hu) / (2 * cell);
                double nx = -sx, ny = 1, nz = -sz, len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                double lit = Math.Max(0, (nx * -0.5 + ny * 0.7 + nz * -0.5) / (len * Math.Sqrt(0.99)));
                byte v = (byte)Math.Clamp(30 + 225 * lit, 0, 255);
                int i = 4 * (x + z * bn);
                shade[i] = v; shade[i + 1] = v; shade[i + 2] = v; shade[i + 3] = 255;
            }
            PngWriter.Write(Path.Combine(dir, label + "-shade.png"), shade, bn, bn);
        }
    }
}
