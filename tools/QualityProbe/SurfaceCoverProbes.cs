using System;
using System.Collections.Generic;
using System.IO;

namespace Vastcore.RegionMap.Quality
{
    /// <summary>
    /// 地形の被覆の設計（docs/02_design/TERRAIN_SURFACE_COVER_DESIGN.md、DS-017）の 4 課題の測定。
    /// 地点ごとに近景 2×2（約 1 km 四方、頂点 2 m）を Player と同じ RegionChunkBuilder・RegionEcologyScatter で作って測る。
    /// 組：surface（生物群の境の素材の混ぜ方）・sharp（斜面の鋭さ）・cover（斜面の被覆）・scatter（植生の散布）。
    /// </summary>
    internal sealed class SurfaceCoverProbe
    {
        public static readonly string[] Groups = { "surface", "sharp", "cover", "scatter" };

        // 斜面を覆う物の役割（露岩・小石・岩屑）。植生は scatter で見る
        private static readonly HashSet<string> CoverRoles = new HashSet<string> { "outcrop", "pebbles", "talus", "scree", "boulder" };
        // 重なると破綻が見える固い物（幹・枝張り・岩）。草株・小石は重なってよい
        private static readonly HashSet<string> SolidRoles = new HashSet<string> { "tree", "shrub", "outcrop", "deadwood", "drift", "boulder" };
        // 互いに場所を取り合う植生（自然の林は最近接距離がランダムより広がる）
        private static readonly HashSet<string> CanopyRoles = new HashSet<string> { "tree", "shrub" };

        private readonly RegionData _region;
        private readonly string _tag;
        private readonly MeasurementSink _sink;
        private readonly HashSet<string> _only;
        private readonly Dictionary<string, RegionEcologyWorld> _worlds = new Dictionary<string, RegionEcologyWorld>();
        private readonly RegionChunkPlanner _planner = new RegionChunkPlanner();

        public SurfaceCoverProbe(RegionData region, string tag, MeasurementSink sink, HashSet<string> only)
        {
            _region = region;
            _tag = tag;
            _sink = sink;
            _only = only;
            string dir = FindBiomeProfiles();
            foreach (string id in RegionBiomeEcologyProfile.DefaultProfileIds)
            {
                string file = dir == null ? null : Path.Combine(dir, id + ".json");
                if (file == null || !File.Exists(file)) continue;
                _worlds[id] = new RegionEcologyWorld(RegionBiomeEcologyProfile.Parse(File.ReadAllText(file)), region);
            }
        }

        private bool On(string group) => _only == null || _only.Contains(group);

        /// <summary>--only の時：継ぎ目の測定をせず、近景 2×2 だけ作る。</summary>
        public void MeasureAlone(SamplePoint p)
        {
            double world = _region.Spec.SizeKm * 1000.0;
            RegionChunkRingSpec nearSpec = null;
            foreach (var r in RegionChunkPlanner.CreateDefaultRings()) if (r.Ring == RegionChunkRing.Near) nearSpec = r;
            int maxNear = (int)Math.Ceiling(world / nearSpec.ChunkMeters) - 2;
            int cx = Math.Clamp((int)Math.Floor(p.EastM / nearSpec.ChunkMeters), 0, maxNear);
            int cz = Math.Clamp((int)Math.Floor(p.SouthM / nearSpec.ChunkMeters), 0, maxNear);
            var near = new RegionChunkData[2, 2];
            for (int dz = 0; dz < 2; dz++)
            for (int dx = 0; dx < 2; dx++)
                near[dx, dz] = RegionChunkBuilder.Build(_region, _planner, new RegionChunkId(RegionChunkRing.Near, cx + dx, cz + dz));
            bool town = false;
            foreach (var c in near) town |= c.Town != null || c.Streets != null;
            Measure(p, near, _tag + "/" + p.Label,
                "biome=" + p.Biome.ToString().ToLowerInvariant() + ";origin=" + p.Origin + ";town=" + (town ? "1" : "0"));
        }

        public void Measure(SamplePoint p, RegionChunkData[,] near, string subject, string where)
        {
            int n = near[0, 0].Resolution;
            int bn = 2 * n - 1;
            float cell = near[0, 0].CellMeters;
            var h = new float[bn * bn];
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                RegionChunkData c = Chunk(near, n, x, z, out int lx, out int lz);
                h[x + z * bn] = c.TerrainData.Height[lx + lz * n];
            }
            double relief = BlockRelief(h);

            if (On("surface")) MeasureSurface(near, n, bn, cell, subject, where);
            if (On("sharp") && relief >= 200.0) MeasureSharpness(h, bn, cell, subject, where);
            if (On("cover") || On("scatter"))
            {
                var items = new List<(RegionEcologyInstance inst, RegionEcologyLayer layer, RegionEcologyWorld world)>();
                foreach (var c in near)
                {
                    RegionBiome target = c.BiomeSurface != null ? c.BiomeSurface.Biome : c.PrimaryBiome;
                    string id = RegionBiomeEcologyProfile.ProfileIdFor(target) ?? RegionBiomeEcologyProfile.ProfileIdFor(c.PrimaryBiome);
                    if (id == null || !_worlds.TryGetValue(id, out var w)) continue;
                    foreach (var inst in RegionEcologyScatter.ForChunk(c, w))
                        items.Add((inst, w.Profile.Layers[inst.Layer], w));
                }
                double x0 = near[0, 0].MinEastM, z0 = near[0, 0].MinSouthM;
                if (On("cover") && relief >= 200.0) MeasureCover(h, bn, cell, x0, z0, items, subject, where);
                if (On("scatter")) MeasureScatter(items, x0, z0, (bn - 1) * cell, subject, where);
            }
        }

        private static RegionChunkData Chunk(RegionChunkData[,] near, int n, int x, int z, out int lx, out int lz)
        {
            lx = x < n ? x : x - (n - 1);
            lz = z < n ? z : z - (n - 1);
            return near[x < n ? 0 : 1, z < n ? 0 : 1];
        }

        private static double BlockRelief(float[] h)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (float v in h) { if (v <= 0f) continue; lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
            return hi > lo ? hi - lo : 0.0;
        }

        // 1. 生物群の境：隣り合う頂点の素材の重みの差の最大（チャンクの辺をまたぐ組も）と、主の素材が変わる所の推移の幅
        private void MeasureSurface(RegionChunkData[,] near, int n, int bn, float cell, string subject, string where)
        {
            int k = RegionBiomeSurface.SurfaceMaterialCount;
            var w = new float[bn * bn * k];
            var tmp = new float[k];
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                RegionChunkData c = Chunk(near, n, x, z, out int lx, out int lz);
                RegionBiomeSurface.SurfaceWeightsAt(c, lx, lz, tmp);
                Array.Copy(tmp, 0, w, (x + z * bn) * k, k);
            }
            double maxJump = 0;
            var widths = new List<double>();
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                foreach (var (nx, nz) in new[] { (x + 1, z), (x, z + 1) })
                {
                    if (nx >= bn || nz >= bn) continue;
                    int a = (x + z * bn) * k, b = (nx + nz * bn) * k;
                    double jump = 0;
                    for (int m = 0; m < k; m++) jump = Math.Max(jump, Math.Abs(w[a + m] - w[b + m]));
                    maxJump = Math.Max(maxJump, jump);
                    if (Argmax(w, a, k) != Argmax(w, b, k))
                        widths.Add(0.8 / Math.Max(1e-6, jump / cell)); // 重みが 0.1→0.9 に変わる距離（この傾きのまま）
                }
            }
            _sink.Add("surface.layer_jump", subject, maxJump, "weight", where);
            if (widths.Count > 0)
            {
                widths.Sort();
                _sink.Add("surface.transition_width_m", subject, widths[(int)(0.1 * (widths.Count - 1))], "m", where);
            }
        }

        private static int Argmax(float[] w, int a, int k)
        {
            int best = 0;
            for (int m = 1; m < k; m++) if (w[a + m] > w[a + best]) best = m;
            return best;
        }

        private static float Laplacian(float[] h, int bn, int x, int z, float cell)
        {
            int i = x + z * bn;
            return (h[i - 1] + h[i + 1] + h[i - bn] + h[i + bn] - 4f * h[i]) / (cell * cell);
        }

        private static bool Land5(float[] h, int bn, int x, int z)
        {
            int i = x + z * bn;
            return h[i] > 0f && h[i - 1] > 0f && h[i + 1] > 0f && h[i - bn] > 0f && h[i + bn] > 0f;
        }

        // 2. 斜面の鋭さ：8 m の格子（2 m を 4×4 で平均、足元の細かいこぶを除く）の曲率（ラプラシアン）の絶対値の
        // 99 パーセンタイル ÷ 中央値。ノイズを重ねただけの面は正規分布に近く約 3.8、尖った稜・岩の段は曲がりが
        // 稜線と段の縁に集まり裾が重く大きくなる
        private void MeasureSharpness(float[] h, int bn, float cell, string subject, string where)
        {
            int f = 4, cn = (bn - 1) / f;
            var c = new float[cn * cn];
            for (int z = 0; z < cn; z++)
            for (int x = 0; x < cn; x++)
            {
                float sum = 0f; bool water = false;
                for (int dz = 0; dz < f; dz++)
                for (int dx = 0; dx < f; dx++)
                {
                    float v = h[(x * f + dx) + (z * f + dz) * bn];
                    if (v <= 0f) water = true;
                    sum += v;
                }
                c[x + z * cn] = water ? 0f : sum / (f * f);
            }
            var lap = new List<float>();
            for (int z = 1; z < cn - 1; z++)
            for (int x = 1; x < cn - 1; x++)
                if (Land5(c, cn, x, z)) lap.Add(Math.Abs(Laplacian(c, cn, x, z, cell * f)));
            if (lap.Count < 2000) return;
            lap.Sort();
            double med = lap[lap.Count / 2];
            if (med <= 1e-6) return;
            _sink.Add("relief.curvature_tail", subject, lap[(int)(0.99 * (lap.Count - 1))] / med, "ratio", where);
        }

        private static float Slope(float[] h, int bn, int x, int z, float cell)
        {
            int i = x + z * bn;
            float gx = (h[i + 1] - h[i - 1]) / (2f * cell), gz = (h[i + bn] - h[i - bn]) / (2f * cell);
            return (float)Math.Sqrt(gx * gx + gz * gz);
        }

        // 物の足元の半径（m）：排除半径の半分、無い層は間隔の 1/4。大きさの倍率を掛ける
        private static double Footprint(RegionEcologyInstance inst, RegionEcologyLayer layer)
        {
            double r = layer.KeepOutM > 0f ? 0.5 * layer.KeepOutM : 0.25 * layer.SpacingM;
            return r * Math.Max(0.1f, inst.Scale);
        }

        // 3. 斜面の被覆：傾き 30° 超の陸のうち、被覆の物の足元に入らない割合と、崖下（凹）と稜（凸）の被覆の比
        private void MeasureCover(float[] h, int bn, float cell, double x0, double z0,
            List<(RegionEcologyInstance inst, RegionEcologyLayer layer, RegionEcologyWorld world)> items, string subject, string where)
        {
            var covered = new bool[bn * bn];
            foreach (var it in items)
            {
                if (!CoverRoles.Contains(it.layer.Role)) continue;
                double r = Footprint(it.inst, it.layer);
                int cx = (int)Math.Round((it.inst.East - x0) / cell), cz = (int)Math.Round((it.inst.South - z0) / cell);
                int rr = (int)Math.Ceiling(r / cell);
                for (int dz = -rr; dz <= rr; dz++)
                for (int dx = -rr; dx <= rr; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= bn || z >= bn) continue;
                    if ((dx * dx + dz * dz) * cell * cell <= r * r) covered[x + z * bn] = true;
                }
            }
            double tan30 = Math.Tan(30 * Math.PI / 180), tan20 = Math.Tan(20 * Math.PI / 180);
            int steep = 0, bare = 0, concave = 0, concaveCov = 0, convex = 0, convexCov = 0;
            for (int z = 1; z < bn - 1; z++)
            for (int x = 1; x < bn - 1; x++)
            {
                if (!Land5(h, bn, x, z)) continue;
                float s = Slope(h, bn, x, z, cell);
                bool cov = covered[x + z * bn];
                if (s > tan30) { steep++; if (!cov) bare++; }
                if (s > tan20)
                {
                    float l = Laplacian(h, bn, x, z, cell);
                    if (l > 0.02f) { concave++; if (cov) concaveCov++; }
                    else if (l < -0.02f) { convex++; if (cov) convexCov++; }
                }
            }
            if (steep >= 500) _sink.Add("cover.bare_slope_share", subject, bare / (double)steep, "share", where);
            if (concave >= 200 && convex >= 200)
            {
                double fc = concaveCov / (double)concave, fv = convexCov / (double)convex;
                _sink.Add("cover.foot_vs_face", subject, fv > 0 ? fc / fv : (fc > 0 ? 10.0 : 0.0), "ratio", where);
            }
        }

        // 4. 植生の散布：足元が重なる個体の割合、層ごとの最近接距離の Clark–Evans 指数の最大、規則を破る個体の割合
        private void MeasureScatter(List<(RegionEcologyInstance inst, RegionEcologyLayer layer, RegionEcologyWorld world)> items,
            double x0, double z0, double span, string subject, string where)
        {
            if (items.Count < 30) return;
            const double bucket = 8.0;
            var grid = new Dictionary<long, List<int>>();
            for (int i = 0; i < items.Count; i++)
            {
                long key = Key(items[i].inst.East, items[i].inst.South, bucket);
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
                list.Add(i);
            }
            int overlapped = 0, breach = 0, solidCount = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i];
                double ra = Footprint(a.inst, a.layer);
                bool hit = false, solid = SolidRoles.Contains(a.layer.Role);
                if (solid) solidCount++;
                int bx = (int)Math.Floor(a.inst.East / bucket), bz = (int)Math.Floor(a.inst.South / bucket);
                for (int dz = -1; dz <= 1 && !hit && solid; dz++)
                for (int dx = -1; dx <= 1 && !hit; dx++)
                {
                    if (!grid.TryGetValue(((long)(bx + dx) << 32) ^ (uint)(bz + dz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (j == i) continue;
                        var b = items[j];
                        if (!SolidRoles.Contains(b.layer.Role)) continue;
                        double de = a.inst.East - b.inst.East, ds = a.inst.South - b.inst.South;
                        double rs = ra + Footprint(b.inst, b.layer);
                        if (de * de + ds * ds < rs * rs) { hit = true; break; }
                    }
                }
                if (hit) overlapped++;
                if (a.world.Ground.TrySample(a.inst.East, a.inst.South, out RegionGroundSample g))
                {
                    var L = a.layer;
                    if (L.Slope.Evaluate(g.Slope) <= 0f || L.Height.Evaluate(g.Height) <= 0f ||
                        L.Moisture.Evaluate(g.Moisture) <= 0f || L.Grass.Evaluate(g.Grass) <= 0f)
                        breach++;
                }
                else breach++; // 水・川の上
            }
            if (solidCount >= 20) _sink.Add("scatter.overlap_share", subject, overlapped / (double)solidCount, "share", where);
            _sink.Add("scatter.rule_breach_share", subject, breach / (double)items.Count, "share", where);

            // Clark–Evans（木・低木の層）：内側（外周 40 m を除く）の点の最近接距離の平均 ÷ 同じ密度のランダム配置の期待値 0.5/√ρ。
            // 1 でランダム、格子は 2.15、山積み（群れの重なり）は 1 より小さい。層ごとの最小を出す
            double minR = double.NaN;
            var byLayer = new Dictionary<string, List<(double e, double s)>>();
            foreach (var it in items)
            {
                if (!CanopyRoles.Contains(it.layer.Role)) continue;
                string key = it.world.Profile.Id + "/" + it.layer.Id;
                if (!byLayer.TryGetValue(key, out var l)) byLayer[key] = l = new List<(double, double)>();
                l.Add((it.inst.East, it.inst.South));
            }
            const double edge = 40.0;
            double innerArea = (span - 2 * edge) * (span - 2 * edge);
            foreach (var pts in byLayer.Values)
            {
                var inner = new List<int>();
                for (int i = 0; i < pts.Count; i++)
                    if (pts[i].e > x0 + edge && pts[i].e < x0 + span - edge && pts[i].s > z0 + edge && pts[i].s < z0 + span - edge) inner.Add(i);
                if (inner.Count < 30) continue;
                double cellSize = Math.Max(4.0, Math.Sqrt(innerArea / inner.Count));
                var g2 = new Dictionary<long, List<int>>();
                for (int i = 0; i < pts.Count; i++)
                {
                    long key = Key(pts[i].e, pts[i].s, cellSize);
                    if (!g2.TryGetValue(key, out var list)) g2[key] = list = new List<int>();
                    list.Add(i);
                }
                double sum = 0;
                foreach (int i in inner)
                {
                    double best = double.MaxValue;
                    int bx = (int)Math.Floor(pts[i].e / cellSize), bz = (int)Math.Floor(pts[i].s / cellSize);
                    for (int ring = 1; ring <= 4 && best == double.MaxValue; ring++)
                    for (int dz = -ring; dz <= ring; dz++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (!g2.TryGetValue(((long)(bx + dx) << 32) ^ (uint)(bz + dz), out var list)) continue;
                        foreach (int j in list)
                        {
                            if (j == i) continue;
                            double de = pts[i].e - pts[j].e, ds = pts[i].s - pts[j].s;
                            best = Math.Min(best, de * de + ds * ds);
                        }
                    }
                    if (best < double.MaxValue) sum += Math.Sqrt(best);
                }
                double r = (sum / inner.Count) / (0.5 / Math.Sqrt(inner.Count / innerArea));
                minR = double.IsNaN(minR) ? r : Math.Min(minR, r);
            }
            if (!double.IsNaN(minR)) _sink.Add("scatter.clark_evans", subject, minR, "ratio", where);
        }

        private static long Key(double e, double s, double size)
        {
            return ((long)(int)Math.Floor(e / size) << 32) ^ (uint)(int)Math.Floor(s / size);
        }

        private static string FindBiomeProfiles()
        {
            string d = Directory.GetCurrentDirectory();
            for (int i = 0; i < 6 && d != null; i++, d = Path.GetDirectoryName(d))
            {
                string c = Path.Combine(d, "Assets", "Resources", "RegionMap3D", "Biomes");
                if (Directory.Exists(c)) return c;
            }
            return null;
        }
    }
}
