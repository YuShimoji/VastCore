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
            if (On("surface")) VerifyMeadowMask(Path.Combine(dir, "..", "RegionBiomeSurface.hlsl"));
            foreach (string id in RegionBiomeEcologyProfile.DefaultProfileIds)
            {
                string file = dir == null ? null : Path.Combine(dir, id + ".json");
                if (file == null || !File.Exists(file)) continue;
                _worlds[id] = new RegionEcologyWorld(RegionBiomeEcologyProfile.Parse(File.ReadAllText(file)), region);
            }
        }

        // GPU を使わず、実際の HLSL の両端と分岐を読み、smoothstep の基準値と照合する。
        private static void VerifyMeadowMask(string file)
        {
            string shader = File.ReadAllText(file);
            var match = System.Text.RegularExpressions.Regex.Match(shader,
                @"half meadowMask\s*=\s*meadow\s*\?\s*smoothstep\(([\d.]+)h,\s*([\d.]+)h,\s*\(half\)biomeChannels\.x\)\s*:\s*0\.0h;");
            if (!match.Success || !shader.Contains("bool meadow = _GrasslandSurface.z > 0.5;"))
                throw new InvalidDataException("Check meadowMask against RegionBiomeSurface.hlsl");
            double low = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            double high = double.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            foreach (bool enabled in new[] { false, true })
            for (int i = 0; i <= 1000; i++)
            {
                float grass = i / 1000f;
                double t = Math.Clamp((grass - low) / (high - low), 0, 1);
                double expected = enabled ? t * t * (3 - 2 * t) : 0;
                if (Math.Abs(RegionBiomeSurface.MeadowMask(enabled, grass) - expected) > 1e-6)
                    throw new InvalidDataException($"meadowMask mismatch: enabled={enabled}, grass={grass}");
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

            if (On("surface"))
            {
                MeasureSurface(near, n, bn, cell, subject, where);
                MeasureSharedEdge(near, subject, where);
                MeasureFar(near, subject, where);
            }
            if (On("cover")) MeasureRock(near, subject, where);
            if (RegionSurfaceState.Enabled && (On("surface") || On("cover"))) MeasureSurfaceStateEdges(near, subject, where);
            if (On("sharp") && relief >= 200.0) MeasureSharpness(h, bn, cell, subject, where);
            if (On("cover") || On("scatter"))
            {
                var items = new List<(RegionEcologyInstance inst, RegionEcologyLayer layer, RegionEcologyWorld world)>();
                var profiles = new Dictionary<RegionChunkData, string>();
                foreach (var c in near)
                {
                    RegionBiome target = c.BiomeSurface != null ? c.BiomeSurface.Biome : c.PrimaryBiome;
                    string id = RegionBiomeEcologyProfile.ProfileIdFor(target) ?? RegionBiomeEcologyProfile.ProfileIdFor(c.PrimaryBiome);
                    profiles[c] = id;
                    if (id == null) continue;
                    if (!_worlds.TryGetValue(id, out var w)) throw new InvalidDataException("Missing ecology profile: " + id);
                    foreach (var inst in RegionEcologyScatter.ForChunk(c, w))
                        items.Add((inst, w.Profile.Layers[inst.Layer], w));
                }
                double x0 = near[0, 0].MinEastM, z0 = near[0, 0].MinSouthM;
                MeasureEdges(near, profiles, items, subject, where);
                if (On("cover") && relief >= 200.0) MeasureCover(h, bn, cell, x0, z0, items, subject, where);
                if (On("scatter")) MeasureScatter(items, x0, z0, (bn - 1) * cell, subject, where);
            }
        }

        // 通常格子が草原の境を含まない場合にも、広域の草原・森の境を等間隔に抽出。
        // 追加地点は地表だけで使い、通常地点とは origin で区別する。
        public void MeasureMeadowEdges()
        {
            if (!On("surface")) return;
            var candidates = new SortedSet<(int x, int z)>();
            int n = _region.Resolution;
            float size = _planner.GetSpec(RegionChunkRing.Near).ChunkMeters;
            for (int z = 1; z < n - 1; z++)
            for (int x = 1; x < n - 1; x++)
            {
                int i = x + z * n;
                if (_region.Biome[i] != RegionBiome.Grassland) continue;
                if (_region.Biome[i - 1] != RegionBiome.Forest && _region.Biome[i + 1] != RegionBiome.Forest &&
                    _region.Biome[i - n] != RegionBiome.Forest && _region.Biome[i + n] != RegionBiome.Forest) continue;
                int cx = (int)Math.Round((x + 0.5) * _region.CellMeters / size);
                int cz = (int)Math.Round((z + 0.5) * _region.CellMeters / size);
                if (cx > 0 && cz > 0 && (Math.Max(cx, cz) + 1) * size <= _region.Spec.SizeKm * 1000)
                    candidates.Add((cx, cz));
            }
            var all = new List<(int x, int z)>(candidates);
            int samples = Math.Min(16, all.Count);
            System.Threading.Tasks.Parallel.For(0, samples, k =>
            {
                var (cx, cz) = all[k * all.Count / samples];
                var near = new RegionChunkData[2, 2];
                for (int z = 0; z < 2; z++)
                for (int x = 0; x < 2; x++)
                    near[x, z] = RegionChunkBuilder.Build(_region, _planner, new RegionChunkId(RegionChunkRing.Near, cx + x - 1, cz + z - 1));
                string subject = _tag + "/meadow-" + cx + "-" + cz;
                int resolution = near[0, 0].Resolution;
                MeasureSharedEdge(near, subject, "origin=grass_forest");
                MeasureSurface(near, resolution, 2 * resolution - 1, near[0, 0].CellMeters, subject, "origin=grass_forest");
            });
        }

        private void MeasureSharedEdge(RegionChunkData[,] near, string subject, string where)
        {
            int last = near[0, 0].Resolution - 1;
            float[] left = new float[RegionBiomeSurface.SurfaceMaterialCount], right = new float[left.Length];
            double worst = 0;
            string at = "";
            int valid = 0;
            foreach (bool east in new[] { true, false })
            for (int k = 0; k < 2; k++)
            {
                var a = east ? near[0, k] : near[k, 0];
                var b = east ? near[1, k] : near[k, 1];
                for (int t = 0; t <= last; t++)
                {
                    int ax = east ? last : t, az = east ? t : last;
                    int bx = east ? 0 : t, bz = east ? t : 0;
                    if (Excluded(a.TerrainData, ax + az * a.Resolution) || Excluded(b.TerrainData, bx + bz * b.Resolution)) continue;
                    valid++;
                    RegionBiomeSurface.SurfaceWeightsAt(a, ax, az, left);
                    RegionBiomeSurface.SurfaceWeightsAt(b, bx, bz, right);
                    double diff = Math.Abs(left[3] - right[3]);
                    if (diff <= worst) continue;
                    worst = diff;
                    at = $";east_m={a.MinEastM + ax * a.CellMeters};south_m={a.MinSouthM + az * a.CellMeters};weights={left[3]}/{right[3]}";
                }
            }
            if (valid > 0) _sink.Add("surface.meadow_edge", subject, worst, "weight", where + at);
        }

        private void MeasureSurfaceStateEdges(RegionChunkData[,] near, string subject, string where)
        {
            int last = near[0, 0].Resolution - 1;
            double maxGap = 0.0;
            int maxBiomeMismatch = 0;
            foreach (bool east in new[] { true, false })
            for (int k = 0; k < 2; k++)
            {
                var a = east ? near[0, k] : near[k, 0];
                var b = east ? near[1, k] : near[k, 1];
                var da = a.TerrainData;
                var db = b.TerrainData;
                if (da.Exposure == null || db.Exposure == null) continue;
                for (int t = 0; t <= last; t++)
                {
                    int ax = east ? last : t, az = east ? t : last;
                    int bx = east ? 0 : t, bz = east ? t : 0;
                    int ai = ax + az * a.Resolution;
                    int bi = bx + bz * b.Resolution;
                    double gap = Math.Max(
                        Math.Max(Math.Abs(da.Exposure[ai] - db.Exposure[bi]), Math.Abs(da.Soil[ai] - db.Soil[bi])),
                        Math.Max(Math.Abs(da.Debris[ai] - db.Debris[bi]), Math.Abs(da.Wetness[ai] - db.Wetness[bi])));
                    if (gap > maxGap) maxGap = gap;
                    if (da.Biome[ai] != db.Biome[bi]) maxBiomeMismatch++;
                }
            }
            _sink.Add("surface_state.edge_gap", subject, maxGap, "value", where);
            _sink.Add("surface_state.edge_biome_mismatch", subject, maxBiomeMismatch, "vertices", where);
        }

        private static bool Excluded(RegionData d, int i) => RegionBiomeSurface.IsWaterVertex(d, i) ||
            (d.StructureCoverage != null && d.StructureCoverage[i] > 0.05f);

        private void MeasureEdges(RegionChunkData[,] near, Dictionary<RegionChunkData, string> profiles,
            List<(RegionEcologyInstance inst, RegionEcologyLayer layer, RegionEcologyWorld world)> items,
            string subject, string where)
        {
            int switches = 0;
            double worst = 0;
            foreach (bool east in new[] { true, false })
            for (int k = 0; k < 2; k++)
            {
                var a = east ? near[0, k] : near[k, 0];
                var b = east ? near[1, k] : near[k, 1];
                bool switched = profiles[a] != profiles[b];
                if (switched) switches++;
                string edge = subject + (east ? "/east" : "/south") + k;
                string detail = where + ";profiles=" + (profiles[a] ?? "none") + "/" + (profiles[b] ?? "none");
                _sink.Add("scatter.profile_switch", edge, switched ? 1 : 0, "flag", detail);
                var counts = new Dictionary<string, int[]>();
                foreach (var c in new[] { a, b })
                    if (profiles[c] != null)
                        foreach (var layer in _worlds[profiles[c]].Profile.Layers)
                            if (layer.Near) counts[layer.Id] = new int[2];
                foreach (var item in items)
                {
                    double x = item.inst.East - b.MinEastM, z = item.inst.South - b.MinSouthM;
                    double along = east ? z : x, across = east ? x : z;
                    if (along < 0 || along >= a.SizeMeters || across < -32 || across >= 32) continue;
                    counts[item.layer.Id][across < 0 ? 0 : 1]++;
                }
                foreach (var pair in counts)
                {
                    int left = pair.Value[0], right = pair.Value[1];
                    double delta = Math.Abs(left - right) * 10000.0 / (32 * a.SizeMeters);
                    _sink.Add("scatter.density_step", edge + "/" + pair.Key, delta, "instances/ha",
                        detail + ";counts=" + left + "/" + right);
                    // 少数の偶然の欠落は副指標だけに残す。
                    if (switched && Math.Max(left, right) >= 10)
                        worst = Math.Max(worst, Math.Abs(left - right) / (double)Math.Max(left, right));
                }
            }
            _sink.Add("scatter.profile_switch_share", subject, switches / 4.0, "share", where);
            _sink.Add("scatter.boundary_jump", subject, worst, "share", where);
        }

        private void MeasureFar(RegionChunkData[,] near, string subject, string where)
        {
            var chunks = new Dictionary<RegionChunkId, RegionChunkData>();
            int count = 0, different = 0;
            double delta = 0;
            foreach (var c in near)
            {
                var id = _planner.ChunkAt(RegionChunkRing.Far, c.MinEastM, c.MinSouthM);
                if (!chunks.TryGetValue(id, out var far))
                    chunks[id] = far = RegionChunkBuilder.Build(_region, _planner, id);
                // 近景1枚は遠景11升。右端・下端は隣のチャンクに含める。
                int cells = (int)Math.Round(c.SizeMeters / far.CellMeters);
                int x0 = (int)Math.Round((c.MinEastM - far.MinEastM) / far.CellMeters);
                int z0 = (int)Math.Round((c.MinSouthM - far.MinSouthM) / far.CellMeters);
                for (int z = 0; z < cells; z++)
                for (int x = 0; x < cells; x++)
                {
                    double u = x * (double)c.SizeMeters / cells, v = z * (double)c.SizeMeters / cells;
                    int i = (int)Math.Round(u / c.CellMeters) + (int)Math.Round(v / c.CellMeters) * c.Resolution;
                    int j = x0 + x + (z0 + z) * far.Resolution;
                    double e = c.MinEastM + u, s = c.MinSouthM + v;
                    if (!ChunkProbe.TryAlbedo(c, e, s, out var a) || !ChunkProbe.TryAlbedo(far, e, s, out var b)) continue;
                    if (c.TerrainData.Biome[i] != far.TerrainData.Biome[j]) different++;
                    delta += (Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b)) / 3.0;
                    count++;
                }
            }
            if (count == 0) throw new InvalidDataException("No paired far samples");
            _sink.Add("surface.far_biome_mismatch", subject, (double)different / count, "share", where);
            _sink.Add("surface.far_color_delta", subject, delta / count, "rgb", where);
        }

        private void MeasureRock(RegionChunkData[,] near, string subject, string where)
        {
            int total = 0, disagree = 0;
            var land = new int[4, 3];
            var exposed = new int[4, 3];
            foreach (var c in near)
            {
                var d = c.TerrainData;
                for (int z = 0; z < c.Resolution - 1; z++)
                for (int x = 0; x < c.Resolution - 1; x++)
                {
                    int i = x + z * c.Resolution;
                    if (RegionBiomeSurface.IsWaterVertex(d, i)) continue;
                    float ny = c.MeshPart.Normals[3 * i + 1];
                    float mesh = c.MeshPart.Rock[i];
                    // RegionChunkView の Color32 と RegionTerrain.shader の通常地形の合成。
                    float slopeRock = Math.Clamp((0.766f - ny) / (0.766f - 0.53f), 0f, 1f);
                    float shader = RegionSurfaceState.Enabled && d.Exposure != null && d.MesaContactHeight == null
                        ? 1f - RegionSurfaceState.EncodeRockByte(mesh) / 255f
                        : Math.Max(slopeRock, 1f - (byte)((1f - mesh) * 255f) / 255f);
                    bool visible = shader >= 0.5f;
                    if (d.SatelliteRock[i] is float satellite)
                    {
                        total++;
                        if ((d.Biome[i] == RegionBiome.Rock) != visible || (satellite >= 0.5f) != visible ||
                            (mesh >= 0.5f) != visible) disagree++;
                    }
                    // 岩に上書きされる前の気候を、傾きだけを0にして復元。
                    var climate = RegionGenerator.LandBiome(d.Temperature[i], d.Moisture[i], 0, d.Height[i]);
                    int row = climate switch
                    {
                        RegionBiome.Coast => 3,
                        RegionBiome.Desert or RegionBiome.Savanna => 2,
                        RegionBiome.Snow or RegionBiome.Taiga or RegionBiome.Tundra => 1,
                        _ => 0
                    };
                    int col = ny > Math.Cos(25 * Math.PI / 180) ? 0 : ny < Math.Cos(40 * Math.PI / 180) ? 2 : 1;
                    land[row, col]++;
                    if (visible) exposed[row, col]++;
                }
            }
            if (total > 0) _sink.Add("cover.rock_disagreement", subject, (double)disagree / total, "share", where + ";n=" + total);
            string[] climates = { "humid", "cold", "dry", "coast" }, slopes = { "lt25", "25to40", "gt40" };
            for (int r = 0; r < 4; r++)
            for (int s = 0; s < 3; s++)
            {
                string bin = subject + "/" + climates[r] + "/" + slopes[s];
                _sink.Add("cover.land_count", bin, land[r, s], "vertices", where);
                if (land[r, s] > 0)
                    _sink.Add("cover.exposure", bin, (double)exposed[r, s] / land[r, s], "share",
                        where + ";exposed=" + exposed[r, s] + ";n=" + land[r, s]);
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
            var water = new bool[bn * bn];
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                RegionChunkData c = Chunk(near, n, x, z, out int lx, out int lz);
                RegionBiomeSurface.SurfaceWeightsAt(c, lx, lz, tmp);
                Array.Copy(tmp, 0, w, (x + z * bn) * k, k);
                // 水と道・町（構造物の地面）とその際 1 頂点は外す（水際・道の縁の切り替わりは生物群の境ではない）
                RegionData td = c.TerrainData;
                int ti = lx + lz * n;
                water[x + z * bn] = Excluded(td, ti);
            }
            var nearWater = new bool[bn * bn];
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                bool any = false;
                for (int dz = -1; dz <= 1 && !any; dz++)
                for (int dx = -1; dx <= 1 && !any; dx++)
                {
                    int xx = x + dx, zz = z + dz;
                    if (xx >= 0 && zz >= 0 && xx < bn && zz < bn && water[xx + zz * bn]) any = true;
                }
                nearWater[x + z * bn] = any;
            }
            double maxJump = 0;
            string jumpAt = "";
            var widths = new List<double>();
            for (int z = 0; z < bn; z++)
            for (int x = 0; x < bn; x++)
            {
                foreach (var (nx, nz) in new[] { (x + 1, z), (x, z + 1) })
                {
                    if (nx >= bn || nz >= bn) continue;
                    if (nearWater[x + z * bn] || nearWater[nx + nz * bn]) continue;
                    int a = (x + z * bn) * k, b = (nx + nz * bn) * k;
                    double jump = 0;
                    int jm = 0;
                    for (int m = 0; m < k; m++)
                        if (Math.Abs(w[a + m] - w[b + m]) > jump) { jump = Math.Abs(w[a + m] - w[b + m]); jm = m; }
                    if (jump > maxJump)
                    {
                        maxJump = jump;
                        bool edge = (x < n) != (nx < n) || (z < n) != (nz < n) || x == n - 1 || z == n - 1;
                        RegionChunkData ca = Chunk(near, n, x, z, out int ax, out int az);
                        jumpAt = ";jump=m" + jm + (edge ? "/chunk_edge" : "") + "/h" + ca.TerrainData.Height[ax + az * n].ToString("F0");
                    }
                    if (Argmax(w, a, k) != Argmax(w, b, k))
                        widths.Add(0.8 / Math.Max(1e-6, jump / cell)); // 重みが 0.1→0.9 に変わる距離（この傾きのまま）
                }
            }
            _sink.Add("surface.layer_jump", subject, maxJump, "weight", where + jumpAt);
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
            // 実在の地形（swissALTI3D 2 m）と同じ物差しで比べる絶対値（1/m）：リギ 0.18〜0.29、マッターホルン 0.35〜1.3
            _sink.Add("relief.curvature_p99", subject, lap[(int)(0.99 * (lap.Count - 1))], "1/m", where);
            _sink.Add("relief.curvature_median", subject, med, "1/m", where);
        }

        private static float Slope(float[] h, int bn, int x, int z, float cell)
        {
            int i = x + z * bn;
            float gx = (h[i + 1] - h[i - 1]) / (2f * cell), gz = (h[i + bn] - h[i - bn]) / (2f * cell);
            return (float)Math.Sqrt(gx * gx + gz * gz);
        }

        // 物の足元の半径（m）。散布と同じ定義（RegionEcologyScatter.Footprint）
        private static double Footprint(RegionEcologyInstance inst, RegionEcologyLayer layer)
        {
            return RegionEcologyScatter.Footprint(layer, inst.Scale);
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
                bool hit = false, solid = RegionEcologyScatter.IsSolid(a.layer);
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
                        if (!RegionEcologyScatter.IsSolid(b.layer)) continue;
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

            // 局所の Clark–Evans（木・低木の層）：内側（外周 40 m を除く）の各点で、最近接距離 ÷ 局所の密度のランダム配置の期待値。
            // 局所の密度は 8 番目に近い点までの距離から（(k-1)/(π d_k²)）。群落のまだら（広い濃淡）は数えず、細かい山積みだけを見る。
            // 1 でランダム、格子は 2.15、山積みは 1 未満。層ごとの平均の最小を出す
            double minR = double.NaN;
            string minLayer = "";
            var byLayer = new Dictionary<string, List<(double e, double s)>>();
            foreach (var it in items)
            {
                if (!CanopyRoles.Contains(it.layer.Role)) continue;
                string key = it.world.Profile.Id + "/" + it.layer.Id;
                if (!byLayer.TryGetValue(key, out var l)) byLayer[key] = l = new List<(double, double)>();
                l.Add((it.inst.East, it.inst.South));
            }
            // 木・低木の数（陸 1 ha あたり）。散布の作り替えで密度が変わっていないかを見る
            int canopy = 0;
            foreach (var it in items) if (CanopyRoles.Contains(it.layer.Role)) canopy++;
            _sink.Add("scatter.canopy_per_ha", subject, canopy / (span * span / 10000.0), "count", where);
            const double edge = 40.0;
            const int kth = 8;
            foreach (var pair in byLayer)
            {
                var pts = pair.Value;
                var inner = new List<int>();
                for (int i = 0; i < pts.Count; i++)
                    if (pts[i].e > x0 + edge && pts[i].e < x0 + span - edge && pts[i].s > z0 + edge && pts[i].s < z0 + span - edge) inner.Add(i);
                if (inner.Count < 30) continue;
                double sum = 0;
                int used = 0;
                var d2 = new List<double>(pts.Count);
                foreach (int i in inner)
                {
                    d2.Clear();
                    for (int j = 0; j < pts.Count; j++)
                    {
                        if (j == i) continue;
                        double de = pts[i].e - pts[j].e, ds = pts[i].s - pts[j].s;
                        d2.Add(de * de + ds * ds);
                    }
                    if (d2.Count < kth) continue;
                    d2.Sort();
                    // 8 番目までの円が 2×2 の外に出る点は、外の点を数えられず密度を低く見るので使わない
                    double toEdge = Math.Min(Math.Min(pts[i].e - x0, x0 + span - pts[i].e), Math.Min(pts[i].s - z0, z0 + span - pts[i].s));
                    if (d2[kth - 1] > toEdge * toEdge) continue;
                    double rho = (kth - 1) / (Math.PI * d2[kth - 1]);
                    sum += Math.Sqrt(d2[0]) * 2.0 * Math.Sqrt(rho);
                    used++;
                }
                if (used < 20) continue;
                double r = sum / used;
                if (double.IsNaN(minR) || r < minR) { minR = r; minLayer = pair.Key; }
            }
            if (!double.IsNaN(minR)) _sink.Add("scatter.clark_evans", subject, minR, "ratio", where + ";layer=" + minLayer);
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
