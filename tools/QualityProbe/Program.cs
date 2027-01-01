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
                    case "--set":
                        {
                            // 地形の式の調整用：--set GullyM=14 で RegionChunkBuilder の static な float を上書きする
                            string[] kv = value.Split('=');
                            // 中間層の値は --set Mid.Incision=0.4、地表の状態の値は --set Surface.SoilMaxHumid=1.5
                            Type owner = kv[0].StartsWith("Mid.", StringComparison.Ordinal) ? typeof(RegionMidTerrain)
                                : kv[0].StartsWith("Surface.", StringComparison.Ordinal) ? typeof(RegionSurfaceState)
                                : typeof(RegionChunkBuilder);
                            string name = owner == typeof(RegionMidTerrain) ? kv[0].Substring(4)
                                : owner == typeof(RegionSurfaceState) ? kv[0].Substring(8)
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
            RegionSurfaceState.ResetCallCounters();
            Directory.CreateDirectory(outDir);
            var clock = Stopwatch.StartNew();
            Console.WriteLine($"generate seed {spec.Seed} res {spec.Resolution} modern {spec.ModernDevelopment}");
            RegionData region = RegionGenerator.Generate(spec);
            if (RegionChunkBuilder.ExtraRelief > 0f)
                RegionChunkBuilder.ReliefMask = RegionChunkBuilder.DevelopmentReliefMask(region.Development);
            Console.WriteLine($"  {clock.Elapsed.TotalSeconds:F1}s");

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
                ["mid"] = mid ? "true" : "false",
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
