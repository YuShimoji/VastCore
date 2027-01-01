using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Vastcore.RegionMap.Quality
{
    /// <summary>
    /// 品質の自動検査の地形の測定（docs/quality/README.md）。
    /// Player と同じ生成（RegionGenerator・RegionChunkBuilder）で、地域全体から層別に選んだ地点を測る。
    /// 見せ場として作り込んだ地点だけでなく、地域のどこでも同じ質かを見るため、地点は格子から自動で選ぶ。
    /// 出力は measurements.json（共通の形。合否は scripts/quality/judge.py が基準の台帳で付ける）。
    ///
    /// 使い方:
    ///   dotnet run -c Release --project tools/QualityProbe -- --seed 9 --modern --water --streets --grid 6 --out D:/AI-Runs/VastCore/quality/run1
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var spec = new RegionSpec { NameStyle = RegionNameStyle.Systematic };
            string outDir = "artifacts/quality-probe/out";
            int grid = 6;
            bool sites = true;
            string commit = "";
            HashSet<string> only = null;
            bool mid = false;
            bool parcels = false;
            bool fieldHalo = false;
            bool vte001Verify = false;
            string action=null, document=null, command=null, targetId=null;
            bool sections = false;
            string at = null;
            for (int a = 0; a < args.Length; a++)
            {
                string value = a + 1 < args.Length ? args[a + 1] : null;
                switch (args[a])
                {
                    case "--seed": spec.Seed = int.Parse(value); a++; break;
                    case "--res": spec.Resolution = int.Parse(value); a++; break;
                    case "--modern": spec.ModernDevelopment = true; break;
                    case "--water": RegionChunkBuilder.WaterChannels = true; break;
                    case "--streets": RegionChunkBuilder.StreetMeshes = true; break;
                    // 探索版の起伏（Player の -terrainRelief と同じ。町・空港・幹線の周りは足さない）
                    case "--relief": RegionChunkBuilder.ExtraRelief = float.Parse(value, CultureInfo.InvariantCulture); a++; break;
                    // 地表の状態（DS-017 7.2、VGS-006）を有効にする
                    case "--surface-state": RegionSurfaceState.Enabled = true; break;
                    // 案A（VGS-007）：勾配引き継ぎ型の多段侵食フィルター
                    case "--erosion-filter": RegionChunkBuilder.ErosionFilter = true; break;
                    // 地形C（VGS-026）：多層地形（B + 地層走向傾斜褶曲・硬度差 + 岩盤/崩積/表土の単一合成）
                    case "--multilayer":
                        RegionChunkBuilder.ErosionFilter = true;
                        RegionChunkBuilder.MultilayerTerrain = true;
                        RegionSurfaceState.Enabled = true;
                        break;
                    // 地形D（VGS-026）：C + 露出硬岩のみの局所節理岩盤メッシュ
                    case "--local-rock-mesh":
                        RegionChunkBuilder.ErosionFilter = true;
                        RegionChunkBuilder.MultilayerTerrain = true;
                        RegionChunkBuilder.LocalRockMesh = true;
                        RegionSurfaceState.Enabled = true;
                        break;
                    // VGS-007 断面・傾斜分布・縮小消失（2m->8m->16m）の出力
                    case "--sections": sections = true; break;
                    case "--set":
                        {
                            // 地形の式の調整用：--set GullyM=14 で RegionChunkBuilder の static な float を上書きする
                            string[] kv = value.Split('=');
                            // 中間層の値は --set Mid.Incision=0.4、地表の状態の値は --set Surface.SoilMaxHumid=1.5、案Aは --set Erosion.Wave1=96
                            Type owner = kv[0].StartsWith("Mid.", StringComparison.Ordinal) ? typeof(RegionMidTerrain)
                                : kv[0].StartsWith("Surface.", StringComparison.Ordinal) ? typeof(RegionSurfaceState)
                                : kv[0].StartsWith("Erosion.", StringComparison.Ordinal) ? typeof(RegionErosionFilter)
                                : kv[0].StartsWith("Multilayer.", StringComparison.Ordinal) ? typeof(RegionMultilayerTerrain)
                                : kv[0].StartsWith("LocalRock.", StringComparison.Ordinal) ? typeof(RegionLocalRockMeshData)
                                : typeof(RegionChunkBuilder);
                            string name = owner == typeof(RegionMidTerrain) ? kv[0].Substring(4)
                                : owner == typeof(RegionSurfaceState) ? kv[0].Substring(8)
                                : owner == typeof(RegionErosionFilter) ? kv[0].Substring(8)
                                : owner == typeof(RegionMultilayerTerrain) ? kv[0].Substring(11)
                                : owner == typeof(RegionLocalRockMeshData) ? kv[0].Substring(10)
                                : kv[0];
                            var field = owner.GetField(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                            if (field == null || field.IsLiteral || field.FieldType != typeof(float)) throw new ArgumentException("--set: " + owner.Name + " に float の " + kv[0] + " が無い");
                            field.SetValue(null, float.Parse(kv[1], CultureInfo.InvariantCulture));
                            a++; break;
                        }
                    // 中間層の試作（DS-017 6 節）
                    case "--mid": mid = true; break;
                    case "--parcels": parcels = true; break;
                    case "--field-halo": fieldHalo = true; break;
                    case "--vte-action": action=value; a++; break;
                    case "--vte-document": document=value; a++; break;
                    case "--vte-command": command=value; a++; break;
                    case "--vte-id": targetId=value; a++; break;
                    case "--vte001-verify": vte001Verify = true; break;
                    // 決まった地点だけを測る（地図座標）：--at "16.57,28.10;84.62,27.91"。同じ場所の前後を数十秒で比べる
                    case "--at": at = value; a++; break;
                    case "--mountain": spec.MountainAmount = float.Parse(value, CultureInfo.InvariantCulture); a++; break;
                    case "--uplift": spec.UpliftMeters = float.Parse(value, CultureInfo.InvariantCulture); a++; break;
                    case "--grid": grid = int.Parse(value); a++; break;
                    case "--no-sites": sites = false; break;
                    case "--out": outDir = value; a++; break;
                    case "--commit": commit = value; a++; break;
                    // 地形の被覆（DS-017）の組だけ測る：--only surface,sharp,cover,scatter。地域全体と継ぎ目は測らない
                    case "--only":
                        only = new HashSet<string>(value.Split(','));
                        foreach (string g in only)
                            if (Array.IndexOf(SurfaceCoverProbe.Groups, g) < 0) throw new ArgumentException("--only: 組は " + string.Join(",", SurfaceCoverProbe.Groups));
                        a++; break;
                    default:
                        Console.Error.WriteLine("unknown argument: " + args[a]);
                        return 2;
                }
            }

            if (parcels && (string.IsNullOrWhiteSpace(at) || only != null || mid))
                throw new ArgumentException("--parcels requires --at and cannot be combined with --only or --mid");
            if (action!=null && document!=null)
            {
                var h=TerrainEditor.TerrainEditJson.DeserializeDocument(File.ReadAllText(document)).Header;
                if(h.Resolution<=0 || h.Resolution>4096 || !(h.Relief>=0 && h.Relief<=3) ||
                    string.IsNullOrWhiteSpace(h.BaseWorldFingerprint))
                    throw new InvalidDataException("Invalid world settings or missing fingerprint");
                if((Array.IndexOf(args,"--seed")>=0 && spec.Seed!=h.WorldSeed) ||
                   (Array.IndexOf(args,"--res")>=0 && spec.Resolution!=h.Resolution) ||
                   (Array.IndexOf(args,"--modern")>=0 && !h.Modern) ||
                   (Array.IndexOf(args,"--relief")>=0 && RegionChunkBuilder.ExtraRelief!=h.Relief))
                    throw new InvalidDataException("Explicit world settings conflict with terrain edit document");
                spec.Resolution=h.Resolution; spec.ModernDevelopment=h.Modern; spec.Seed=h.WorldSeed;
                RegionChunkBuilder.ExtraRelief=h.Relief;
            }
            RegionSurfaceState.ResetCallCounters();
            Directory.CreateDirectory(outDir);
            var clock = Stopwatch.StartNew();
            Console.WriteLine($"generate seed {spec.Seed} res {spec.Resolution} modern {spec.ModernDevelopment}");
            RegionData region = RegionGenerator.Generate(spec);
            if (RegionChunkBuilder.ExtraRelief > 0f)
                RegionChunkBuilder.ReliefMask = RegionChunkBuilder.DevelopmentReliefMask(region.Development);
            Console.WriteLine($"  {clock.Elapsed.TotalSeconds:F1}s");

            if(action!=null) return TerrainEditorProbe.RunEdit(region,outDir,action,document,command,targetId);
            if (fieldHalo)
            {
                FieldParcelProbe.CheckHalo(region);
                return 0;
            }
            if (vte001Verify)
            {
                return TerrainEditorProbe.VerifyVte001(region, outDir);
            }
            if (mid) RegionChunkBuilder.MidTerrain = new RegionMidTerrain(region);

            var sink = new MeasurementSink();
            string tag = "seed" + spec.Seed;

            var points = at != null ? SamplePoints.At(region, at) : SamplePoints.Pick(region, grid, sites);
            if (parcels)
            {
                foreach (SamplePoint p in points) FieldParcelProbe.Write(region, p, outDir);
                return 0;
            }
            var cover = new SurfaceCoverProbe(region, tag, sink, only);
            if (only != null)
            {
                Console.WriteLine($"  only {string.Join(",", only)}: {points.Count} sample points");
                System.Threading.Tasks.Parallel.ForEach(points, p => cover.MeasureAlone(p));
                goto write;
            }

            // 1. 地域全体（規模と適用範囲）
            bool[] mountain = RegionScaleProbe.Measure(region, tag, sink, outDir);
            Console.WriteLine($"  region measured {clock.Elapsed.TotalSeconds:F1}s");

            // 2. 地点（継ぎ目と起伏）。格子の各升から陸の点を1つ、加えて地点（遺構など）すべて
            Console.WriteLine($"  {points.Count} sample points");
            var chunkProbe = new ChunkProbe(region, tag, sink, outDir) { Cover = cover };
            foreach (var p in points)
            {
                chunkProbe.Measure(p, mountain[p.Cell]);
                if (sections) WriteSectionAndStats(region, p, tag, sink, outDir);
                Console.WriteLine($"  {p.Label} {clock.Elapsed.TotalSeconds:F1}s");
            }
            chunkProbe.WriteEvidence();

            write:
            if (at == null) cover.MeasureMeadowEdges();

            if (mid)
                foreach (var p in points)
                {
                    RegionChunkBuilder.MidTerrain.EdgeDisagreement(p.EastM, p.SouthM, out float p50, out float p95);
                    sink.Add("mid.tile_disagreement_p50_m", tag + "/" + p.Label, p50, "m");
                    sink.Add("mid.tile_disagreement_p95_m", tag + "/" + p.Label, p95, "m");
                }
            if (mid) Console.WriteLine($"  mid terrain: {RegionChunkBuilder.MidTerrain.TileCount} tiles, {RegionChunkBuilder.MidTerrain.BuildMilliseconds} ms (sum)");
            if (RegionSurfaceState.Enabled)
            {
                double perVert = RegionSurfaceState.TotalEvaluatedVertices > 0
                    ? RegionSurfaceState.TotalDetailHeightCalls / (double)RegionSurfaceState.TotalEvaluatedVertices
                    : 0.0;
                sink.Add("surface_state.detail_height_calls_per_vertex", tag, perVert, "calls/vertex");
                if (points.Count > 0)
                {
                    uint stateSeed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
                    float coarseCell = region.CellMeters;
                    int coarse = region.Resolution;
                    float HeightSample(double wx, double wy)
                    {
                        RegionChunkBuilder.WarpDetailPoint(wx, wy, coarseCell, stateSeed, out float qx, out float qy);
                        float baseH = RegionChunkBuilder.SampleCoarseHeight(region.Height, coarse, qx, qy);
                        return RegionChunkBuilder.DetailHeight(baseH, region.Height, coarse, qx, qy, wx, wy, stateSeed, coarseCell);
                    }
                    RegionSurfaceState.EvaluateAt(region, points[0].EastM, points[0].SouthM, HeightSample, out int standaloneCalls);
                    sink.Add("surface_state.standalone_height_calls", tag, standaloneCalls, "calls/point");
                    Console.WriteLine($"  surface state: {RegionSurfaceState.TotalDetailHeightCalls} DetailHeight calls / {RegionSurfaceState.TotalEvaluatedVertices} verts ({perVert:F3}/vert), standalone {standaloneCalls} calls/point");
                }
            }
            var run = new Dictionary<string, string>
            {
                ["seed"] = spec.Seed.ToString(CultureInfo.InvariantCulture),
                ["resolution"] = spec.Resolution.ToString(CultureInfo.InvariantCulture),
                ["modern"] = spec.ModernDevelopment ? "true" : "false",
                ["water"] = RegionChunkBuilder.WaterChannels ? "true" : "false",
                ["streets"] = RegionChunkBuilder.StreetMeshes ? "true" : "false",
                ["surface_state"] = RegionSurfaceState.Enabled ? "true" : "false",
                ["erosion_filter"] = RegionChunkBuilder.ErosionFilter ? "true" : "false",
                ["mid"] = mid ? "true" : "false",
                ["mid_multiflow"] = RegionMidTerrain.MultiFlow.ToString("0.##", CultureInfo.InvariantCulture),
                ["grid"] = grid.ToString(CultureInfo.InvariantCulture),
                ["only"] = only == null ? "" : string.Join(",", only),
                ["samples"] = points.Count.ToString(CultureInfo.InvariantCulture),
                ["commit"] = commit,
                ["seconds"] = clock.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture),
            };
            string file = Path.Combine(outDir, "measurements.json");
            sink.Write(file, "vastcore.terrain", "1", run);
            Console.WriteLine("wrote " + file);
            return 0;
        }

        private static void WriteSectionAndStats(RegionData region, SamplePoint p, string tag, MeasurementSink sink, string outDir)
        {
            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            float coarseCell = region.CellMeters;
            int coarse = region.Resolution;
            float HeightAt(double wx, double wy)
            {
                RegionChunkBuilder.WarpDetailPoint(wx, wy, coarseCell, seed, out float qx, out float qy);
                float baseH = RegionChunkBuilder.SampleCoarseHeight(region.Height, coarse, qx, qy);
                return Math.Max(0f, RegionChunkBuilder.DetailHeight(baseH, region.Height, coarse, qx, qy, wx, wy, seed, coarseCell, region));
            }

            // P2: 1チャンク単独の生成時間（ms）を計測
            var planner = new RegionChunkPlanner();
            var chunkId = planner.ChunkAt(RegionChunkRing.Near, p.EastM, p.SouthM);
            var swChunk = Stopwatch.StartNew();
            RegionChunkData builtChunk = RegionChunkBuilder.Build(region, planner, chunkId, renderAlbedo: true);
            swChunk.Stop();
            double chunkMs = swChunk.Elapsed.TotalMilliseconds;
            sink.Add("terrain.chunk_build_ms", tag + "/" + p.Label, chunkMs, "ms");
            if (builtChunk.LocalRockMesh != null)
            {
                sink.Add("local_rock.block_count", tag + "/" + p.Label, builtChunk.LocalRockMesh.BlockCount, "count");
                sink.Add("local_rock.triangle_count", tag + "/" + p.Label, builtChunk.LocalRockMesh.TriangleCount, "count");
                sink.Add("local_rock.min_embed_m", tag + "/" + p.Label, builtChunk.LocalRockMesh.MinEmbedDepthMeters, "m");
                sink.Add("local_rock.overhang_share", tag + "/" + p.Label, builtChunk.LocalRockMesh.OverhangTriangleShare, "share");
            }
            if (builtChunk.TerrainData?.Soil != null && builtChunk.TerrainData?.Exposure != null)
            {
                float[] sArr = builtChunk.TerrainData.Soil, dArr = builtChunk.TerrainData.Debris, eArr = builtChunk.TerrainData.Exposure;
                double sSum = 0, dSum = 0, eSum = 0; int expCnt = 0;
                for (int k = 0; k < sArr.Length; k++)
                {
                    sSum += sArr[k]; dSum += dArr[k]; eSum += eArr[k];
                    if (eArr[k] >= RegionSurfaceState.RockThreshold) expCnt++;
                }
                sink.Add("multilayer.soil_mean_m", tag + "/" + p.Label, sSum / sArr.Length, "m");
                sink.Add("multilayer.debris_mean_m", tag + "/" + p.Label, dSum / dArr.Length, "m");
                sink.Add("multilayer.exposure_mean", tag + "/" + p.Label, eSum / eArr.Length, "share");
                sink.Add("multilayer.exposed_share", tag + "/" + p.Label, expCnt / (double)eArr.Length, "share");
            }

            // P6: 東西・南北の各 ±120 m 断面（2 m 刻み。Seed 49 の EW 77200..77392・NS 198384..198512 を完全に包含）
            var sb = new StringBuilder();
            sb.AppendLine("axis,offset_m,east_m,south_m,height_m,slope_deg,soil_m,debris_m,exposure,strata_riser");
            foreach (bool eastAxis in new[] { true, false })
            {
                string axis = eastAxis ? "EW" : "NS";
                for (int d = -120; d <= 120; d += 2)
                {
                    double ex = eastAxis ? p.EastM + d : p.EastM;
                    double sy = eastAxis ? p.SouthM : p.SouthM + d;
                    float h = HeightAt(ex, sy);
                    float gx = (HeightAt(ex + 2.0, sy) - HeightAt(ex - 2.0, sy)) / 4f;
                    float gy = (HeightAt(ex, sy + 2.0) - HeightAt(ex, sy - 2.0)) / 4f;
                    float sl = (float)Math.Sqrt(gx * gx + gy * gy);
                    double deg = Math.Atan(sl) * 180.0 / Math.PI;
                    float soilM = 0f, debrisM = 0f, expV = 0f, riserV = 0f;
                    if (RegionChunkBuilder.MultilayerTerrain || RegionSurfaceState.Enabled)
                    {
                        RegionChunkBuilder.WarpDetailPoint(ex, sy, coarseCell, seed, out float qx, out float qy);
                        float erod = RegionSurfaceState.SampleErodibility(region, qx, qy);
                        float conc = (HeightAt(ex + 8.0, sy) + HeightAt(ex - 8.0, sy) + HeightAt(ex, sy + 8.0) + HeightAt(ex, sy - 8.0) - 4f * h) / 64f;
                        float rMask = RegionChunkBuilder.ReliefMask != null ? RegionChunkBuilder.ReliefMask(ex, sy) : 1f;
                        float cRamp = RegionNoise.Smooth(0f, 18f, h);
                        RegionMultilayerTerrain.Synthesize(
                            h, sl, conc, sl, 0f,
                            RegionChunkBuilder.SampleCoarseHeight(region.Temperature, coarse, qx, qy),
                            RegionChunkBuilder.SampleCoarseHeight(region.Moisture, coarse, qx, qy),
                            Math.Max(0f, RegionChunkBuilder.SampleCoarseHeight(region.Flow, coarse, qx, qy)),
                            RegionGenerator.RiverThreshold(region), erod, region.Spec.ErosionStrength,
                            rMask, cRamp, ex, sy, seed, out RegionSurfaceState st, out RegionMultilayerGeology geo);
                        soilM = st.Soil; debrisM = st.Debris; expV = st.Exposure; riserV = geo.StrataRiser;
                    }
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:F1},{3:F1},{4:F3},{5:F2},{6:F3},{7:F3},{8:F3},{9:F3}",
                        axis, d, ex, sy, h, deg, soilM, debrisM, expV, riserV));
                }
            }
            File.WriteAllText(Path.Combine(outDir, "section-" + p.Label + ".csv"), sb.ToString(), new UTF8Encoding(false));

            // P5: 1 km 四方（512x512, 2 m 格子）で傾斜分布・流路連続・2m->8m->16m 形状別消失を計測
            const int n = 512;
            const float cell = 2f;
            var g2 = new float[n * n];
            double x0 = p.EastM - 512.0, y0 = p.SouthM - 512.0;
            if (RegionChunkBuilder.MidTerrain != null) RegionChunkBuilder.MidTerrain.Warm(x0, y0, n * cell);
            System.Threading.Tasks.Parallel.For(0, n, y =>
            {
                double wy = y0 + y * cell;
                for (int x = 0; x < n; x++) g2[x + y * n] = HeightAt(x0 + x * cell, wy);
            });
            (double maxDeg, double[] binShare) MeasureSlopeStats(float[] arr, int size, float c)
            {
                int[] b = new int[6]; // 0-15, 15-25, 25-35, 35-45, 45-54, >54
                double ms = 0.0;
                int lnd = 0;
                for (int y = 1; y < size - 1; y++)
                for (int x = 1; x < size - 1; x++)
                {
                    int i = x + y * size;
                    if (arr[i] <= 0f) continue;
                    lnd++;
                    double gx = (arr[i + 1] - arr[i - 1]) / (2.0 * c);
                    double gy = (arr[i + size] - arr[i - size]) / (2.0 * c);
                    double deg = Math.Atan(Math.Sqrt(gx * gx + gy * gy)) * 180.0 / Math.PI;
                    if (deg > ms) ms = deg;
                    int bi = deg < 15 ? 0 : deg < 25 ? 1 : deg < 35 ? 2 : deg < 45 ? 3 : deg < 54 ? 4 : 5;
                    b[bi]++;
                }
                double[] sh = new double[6];
                if (lnd > 0) for (int k = 0; k < 6; k++) sh[k] = b[k] / (double)lnd;
                return (ms, sh);
            }
            var slope2 = MeasureSlopeStats(g2, n, cell);
            // P5: 2 m・8 m 両格子で同一の物理半径（8 m / 16 m）の箱差 RMS を測る（10〜30 m 帯）
            double BandRmsPhysical(float[] arr, int size, float c, double innerM, double outerM)
            {
                int r1 = Math.Max(1, (int)Math.Round(innerM / c));
                int r2 = Math.Max(r1 + 1, (int)Math.Round(outerM / c));
                if (2 * r2 + 1 >= size) return 0.0;
                var integral = new double[(size + 1) * (size + 1)];
                for (int y = 0; y < size; y++)
                {
                    double row = 0.0;
                    for (int x = 0; x < size; x++)
                    {
                        row += arr[x + y * size];
                        integral[(x + 1) + (y + 1) * (size + 1)] = integral[(x + 1) + y * (size + 1)] + row;
                    }
                }
                double BoxMean(int cx, int cy, int r)
                {
                    int x0 = cx - r, y0 = cy - r, x1 = cx + r + 1, y1 = cy + r + 1, w = size + 1;
                    return (integral[x1 + y1 * w] - integral[x0 + y1 * w] - integral[x1 + y0 * w] + integral[x0 + y0 * w]) / ((2 * r + 1) * (2 * r + 1));
                }
                double sumSq = 0.0;
                int count = 0;
                for (int y = r2; y < size - r2; y++)
                for (int x = r2; x < size - r2; x++)
                {
                    double d = BoxMean(x, y, r1) - BoxMean(x, y, r2);
                    sumSq += d * d;
                    count++;
                }
                return count > 0 ? Math.Sqrt(sumSq / count) : 0.0;
            }
            (double lapP99, double ridgeP95, double valleyP95, double steep35, double ledge, double band1030) MeasureGridFeatures(float[] arr, int size, float c)
            {
                var laps = new List<float>(size * size);
                var ridges = new List<float>(size * size / 2);
                var valleys = new List<float>(size * size / 2);
                var slopes = new float[size * size];
                int cnt = 0, st35 = 0, ledgeCnt = 0;
                double tan35 = Math.Tan(35.0 * Math.PI / 180.0);
                double tan30 = Math.Tan(30.0 * Math.PI / 180.0);
                double tan15 = Math.Tan(15.0 * Math.PI / 180.0);
                for (int y = 1; y < size - 1; y++)
                for (int x = 1; x < size - 1; x++)
                {
                    int i = x + y * size;
                    if (arr[i] <= 0f) continue;
                    double gx = (arr[i + 1] - arr[i - 1]) / (2.0 * c);
                    double gy = (arr[i + size] - arr[i - size]) / (2.0 * c);
                    slopes[i] = (float)Math.Sqrt(gx * gx + gy * gy);
                }
                for (int y = 1; y < size - 1; y++)
                for (int x = 1; x < size - 1; x++)
                {
                    int i = x + y * size;
                    if (arr[i] <= 0f) continue;
                    cnt++;
                    float lap = (arr[i - 1] + arr[i + 1] + arr[i - size] + arr[i + size] - 4f * arr[i]) / (c * c);
                    laps.Add(Math.Abs(lap));
                    if (lap < 0f) ridges.Add(-lap); else if (lap > 0f) valleys.Add(lap);
                    float s = slopes[i];
                    if (s > tan35) st35++;
                    // 岩棚遷移：急な立上り(>30°)に隣接して緩い棚(<15°)が接するセル
                    if (s > tan30 && (slopes[i - 1] < tan15 || slopes[i + 1] < tan15 || slopes[i - size] < tan15 || slopes[i + size] < tan15))
                        ledgeCnt++;
                }
                laps.Sort(); ridges.Sort(); valleys.Sort();
                double lp = laps.Count > 0 ? laps[(int)(0.99 * (laps.Count - 1))] : 0.0;
                double rp = ridges.Count > 0 ? ridges[(int)(0.95 * (ridges.Count - 1))] : 0.0;
                double vp = valleys.Count > 0 ? valleys[(int)(0.95 * (valleys.Count - 1))] : 0.0;
                double s35 = cnt > 0 ? st35 / (double)cnt : 0.0;
                double lg = cnt > 0 ? ledgeCnt / (double)cnt : 0.0;
                double band = BandRmsPhysical(arr, size, c, 8.0, 16.0);
                return (lp, rp, vp, s35, lg, band);
            }
            // 流路連続：2 m 格子上で32 m間隔の始点から最急降下（D8）で流路を追跡し、境界到達率と最大連続長（m）を実測
            void TraceStreams(float[] arr, int size, float c, out double outletShare, out double maxLenM)
            {
                int[] dx = { 1, 1, 0, -1, -1, -1, 0, 1 };
                int[] dy = { 0, 1, 1, 1, 0, -1, -1, -1 };
                double[] dd = { c, c * 1.4142135, c, c * 1.4142135, c, c * 1.4142135, c, c * 1.4142135 };
                int totalPaths = 0, reached = 0;
                maxLenM = 0.0;
                for (int sy = 16; sy < size - 16; sy += 16)
                for (int sx = 16; sx < size - 16; sx += 16)
                {
                    if (arr[sx + sy * size] <= 0f) continue;
                    totalPaths++;
                    int cx = sx, cy = sy;
                    double len = 0.0;
                    bool hitEdge = false;
                    for (int step = 0; step < 2000; step++)
                    {
                        if (cx <= 1 || cy <= 1 || cx >= size - 2 || cy >= size - 2 || arr[cx + cy * size] <= 0f) { hitEdge = true; break; }
                        float hCur = arr[cx + cy * size];
                        int bestK = -1;
                        double bestSlope = 0.0;
                        for (int k = 0; k < 8; k++)
                        {
                            int nx = cx + dx[k], ny = cy + dy[k];
                            double drop = hCur - arr[nx + ny * size];
                            if (drop <= 0.0) continue;
                            double sl = drop / dd[k];
                            if (sl > bestSlope) { bestSlope = sl; bestK = k; }
                        }
                        if (bestK < 0) break;
                        cx += dx[bestK];
                        cy += dy[bestK];
                        len += dd[bestK];
                    }
                    if (hitEdge) reached++;
                    if (len > maxLenM) maxLenM = len;
                }
                outletShare = totalPaths > 0 ? reached / (double)totalPaths : 0.0;
            }
            float[] Downsample(float[] src, int size, int factor)
            {
                int dn = size / factor;
                var dst = new float[dn * dn];
                for (int y = 0; y < dn; y++)
                for (int x = 0; x < dn; x++)
                {
                    float sum = 0f;
                    for (int dy = 0; dy < factor; dy++)
                    for (int dx = 0; dx < factor; dx++)
                        sum += src[(x * factor + dx) + (y * factor + dy) * size];
                    dst[x + y * dn] = sum / (factor * factor);
                }
                return dst;
            }
            bool isMidNative8m = RegionChunkBuilder.MidTerrain != null;
            float[] g8, g16;
            if (isMidNative8m)
            {
                // P5: 案Bは原格子8mを直接サンプリングし（補間2mを経由しない）、その2×2平均で16mを作る
                int n8 = n / 4; // 128 (1024 m)
                g8 = new float[n8 * n8];
                double nx0 = Math.Floor(x0 / 8.0) * 8.0;
                double ny0 = Math.Floor(y0 / 8.0) * 8.0;
                RegionChunkBuilder.MidTerrain.Warm(nx0, ny0, n8 * 8.0);
                System.Threading.Tasks.Parallel.For(0, n8, y =>
                {
                    double wy = ny0 + y * 8.0;
                    for (int x = 0; x < n8; x++) g8[x + y * n8] = HeightAt(nx0 + x * 8.0, wy);
                });
                g16 = Downsample(g8, n8, 2);
            }
            else
            {
                g8 = Downsample(g2, n, 4);
                g16 = Downsample(g2, n, 8);
            }
            var slope8 = MeasureSlopeStats(g8, n / 4, 8f);
            double maxSlopeNative = isMidNative8m ? slope8.maxDeg : slope2.maxDeg;
            double[] binsNative = isMidNative8m ? slope8.binShare : slope2.binShare;
            var f2 = MeasureGridFeatures(g2, n, 2f);
            var f8 = MeasureGridFeatures(g8, n / 4, 8f);
            var f16 = MeasureGridFeatures(g16, n / 8, 16f);
            double band1632_2m = BandRmsPhysical(g2, n, 2f, 16.0, 32.0);
            double band1632_8m = BandRmsPhysical(g8, n / 4, 8f, 16.0, 32.0);
            double band1632_16m = BandRmsPhysical(g16, n / 8, 16f, 16.0, 32.0);
            TraceStreams(g2, n, 2f, out double streamOutlet, out double streamMaxLenM);
            double nativeCell = isMidNative8m ? 8.0 : 2.0;
            string OptLoss(double baseVal, double dsVal) => baseVal > 1e-6 ? (1.0 - dsVal / baseVal).ToString("0.0000", CultureInfo.InvariantCulture) : "null";
            string OptRatio(double baseVal, double dsVal) => baseVal > 1e-6 ? (dsVal / baseVal).ToString("0.0000", CultureInfo.InvariantCulture) : "null";
            string json = string.Format(CultureInfo.InvariantCulture,
                "{{\n  \"label\": \"{0}\",\n  \"east_m\": {1:F1}, \"south_m\": {2:F1},\n  \"native_cell_m\": {3:F1},\n  \"chunk_build_ms\": {4:F2},\n  \"max_slope_deg\": {5:F2}, \"max_slope_deg_interp2m\": {48:F2}, \"max_slope_deg_8m\": {49:F2},\n  \"stream_outlet_share\": {6:F4}, \"stream_max_len_m\": {7:F1},\n  \"slope_bins_share\": [{8:F4}, {9:F4}, {10:F4}, {11:F4}, {12:F4}, {13:F4}],\n  \"slope_bins_share_interp2m\": [{50:F4}, {51:F4}, {52:F4}, {53:F4}, {54:F4}, {55:F4}],\n  \"lap_p99_2m\": {14:F4}, \"lap_p99_8m\": {15:F4}, \"lap_p99_16m\": {16:F4},\n  \"retention_8m_vs_2m\": {17}, \"retention_16m_vs_2m\": {18}, \"retention_16m_vs_8m\": {38},\n  \"ridge_p95_2m\": {19:F4}, \"ridge_p95_8m\": {20:F4}, \"ridge_p95_16m\": {21:F4}, \"ridge_loss_8m\": {22}, \"ridge_loss_16m_vs_8m\": {39},\n  \"valley_p95_2m\": {23:F4}, \"valley_p95_8m\": {24:F4}, \"valley_p95_16m\": {25:F4}, \"valley_loss_8m\": {26}, \"valley_loss_16m_vs_8m\": {40},\n  \"steep35_2m\": {27:F4}, \"steep35_8m\": {28:F4}, \"steep35_16m\": {29:F4}, \"steep35_loss_8m\": {30}, \"steep35_loss_16m_vs_8m\": {41},\n  \"ledge_2m\": {31:F4}, \"ledge_8m\": {32:F4}, \"ledge_16m\": {33:F4}, \"ledge_loss_8m\": {34}, \"ledge_loss_16m_vs_8m\": {42},\n  \"band_10_30m_rms_2m\": {35:F4}, \"band_10_30m_rms_8m\": {36:F4}, \"band_10_30m_loss_8m\": {37},\n  \"band_16_32m_rms_2m\": {46:F4}, \"band_16_32m_loss_8m_vs_2m\": {47},\n  \"band_16_32m_rms_8m\": {43:F4}, \"band_16_32m_rms_16m\": {44:F4}, \"band_16_32m_loss_16m_vs_8m\": {45}\n}}\n",
                p.Label, p.EastM, p.SouthM, nativeCell, chunkMs, maxSlopeNative, streamOutlet, streamMaxLenM,
                binsNative[0], binsNative[1], binsNative[2], binsNative[3], binsNative[4], binsNative[5],
                f2.lapP99, f8.lapP99, f16.lapP99,
                OptRatio(f2.lapP99, f8.lapP99), OptRatio(f2.lapP99, f16.lapP99),
                f2.ridgeP95, f8.ridgeP95, f16.ridgeP95, OptLoss(f2.ridgeP95, f8.ridgeP95),
                f2.valleyP95, f8.valleyP95, f16.valleyP95, OptLoss(f2.valleyP95, f8.valleyP95),
                f2.steep35, f8.steep35, f16.steep35, OptLoss(f2.steep35, f8.steep35),
                f2.ledge, f8.ledge, f16.ledge, OptLoss(f2.ledge, f8.ledge),
                f2.band1030, f8.band1030, OptLoss(f2.band1030, f8.band1030),
                OptRatio(f8.lapP99, f16.lapP99), OptLoss(f8.ridgeP95, f16.ridgeP95),
                OptLoss(f8.valleyP95, f16.valleyP95), OptLoss(f8.steep35, f16.steep35),
                OptLoss(f8.ledge, f16.ledge),
                band1632_8m, band1632_16m, OptLoss(band1632_8m, band1632_16m),
                band1632_2m, OptLoss(band1632_2m, band1632_8m),
                slope2.maxDeg, slope8.maxDeg,
                slope2.binShare[0], slope2.binShare[1], slope2.binShare[2],
                slope2.binShare[3], slope2.binShare[4], slope2.binShare[5]);
            File.WriteAllText(Path.Combine(outDir, "slope-downsample-" + p.Label + ".json"), json, new UTF8Encoding(false));
        }
    }

    /// <summary>測定値1件。合否は付けない（judge.py が基準の台帳で付ける）。</summary>
    internal sealed class Measurement
    {
        public string Metric;
        public string Subject;
        public double Value;
        public string Unit;
        public string Where;
        public string Evidence;
    }

    internal sealed class MeasurementSink
    {
        private readonly List<Measurement> _items = new List<Measurement>();

        public void Add(string metric, string subject, double value, string unit, string where = null, string evidence = null)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return;
            lock (_items) _items.Add(new Measurement { Metric = metric, Subject = subject, Value = value, Unit = unit, Where = where, Evidence = evidence });
        }

        public void Write(string file, string probe, string version, Dictionary<string, string> run)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"kit\": \"quality-kit/1\",\n");
            sb.Append("  \"probe\": ").Append(Json(probe)).Append(",\n");
            sb.Append("  \"probe_version\": ").Append(Json(version)).Append(",\n");
            sb.Append("  \"measured_at\": ").Append(Json(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))).Append(",\n");
            sb.Append("  \"run\": {");
            bool first = true;
            foreach (var kv in run)
            {
                sb.Append(first ? "\n" : ",\n").Append("    ").Append(Json(kv.Key)).Append(": ").Append(Json(kv.Value));
                first = false;
            }
            sb.Append("\n  },\n  \"measurements\": [");
            for (int i = 0; i < _items.Count; i++)
            {
                var m = _items[i];
                sb.Append(i == 0 ? "\n" : ",\n").Append("    {\"metric\": ").Append(Json(m.Metric))
                    .Append(", \"subject\": ").Append(Json(m.Subject))
                    .Append(", \"value\": ").Append(m.Value.ToString("0.######", CultureInfo.InvariantCulture))
                    .Append(", \"unit\": ").Append(Json(m.Unit));
                if (m.Where != null) sb.Append(", \"where\": ").Append(Json(m.Where));
                if (m.Evidence != null) sb.Append(", \"evidence\": ").Append(Json(m.Evidence));
                sb.Append("}");
            }
            sb.Append("\n  ]\n}\n");
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
        }

        private static string Json(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
