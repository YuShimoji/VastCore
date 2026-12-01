#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 裏庭の物置の計測（開発版の Player だけ）：Player を -measureShed &lt;出力&gt; で起動すると、seed 9 の街（地図 59.30,68.41）へ
    /// ダイブして着地し、裏庭の物置 1 棟の周りの決まった視点を撮り、同じ視点の描画時間（GPU の完了まで）・描画呼び出し・三角形を記録して終了する。
    /// -shedMode box（従来の箱）と既定（小屋の LOD）で同じ視点を比べる。視点の基準の物置は、最初の実行が target.json に残し、
    /// 以後は -shedTarget でそれを渡す（box の時は小屋が無いので必須）。撮影の前に、画面のカメラで小屋の周りを 1 周した毎フレームの時間（spinMs）も取る。
    /// 決まった視点の時間（passes）の 1 周目は、それまでの撮影の並びによって箱でも小屋でも 1 方位だけ 25〜35 ms になることがある（2026-12-01 の切り分け）。
    /// 初めて見る方向の引っかかりは spinMs で見る。
    /// </summary>
    internal sealed class RegionShedBenchmark : MonoBehaviour
    {
        [Serializable] private sealed class Target
        {
            public double east, south;
            public float floor, yaw;
            public int shedsInScene;
        }

        [Serializable] private sealed class Readings
        {
            public string mode, gpu, api, pipeline, quality, unity, cpu;
            public int width = 1600, height = 900, repeats = 3, warmup = 8;
            public float lodBias, fieldOfView;
            public Target target;
            public int shedsSpawned;
            public List<Pass> passes = new List<Pass>();
            public List<Probe> probes = new List<Probe>();
            public List<string> notes = new List<string>();
            public double[] spinMs;
        }

        [Serializable] private sealed class Pass
        {
            public string view;
            public int repeat;
            public double[] ms;
            public long[] draws, batches, setPass, triangles;
        }

        [Serializable] private sealed class Probe
        {
            public float metres;
            public int lodAuto;
            public int differenceLod0Lod1;
        }

        private struct View
        {
            public string Name;
            public float Azimuth, Distance, Eye, LookHeight;
            public View(string name, float azimuth, float distance, float eye, float lookHeight)
            { Name = name; Azimuth = azimuth; Distance = distance; Eye = eye; LookHeight = lookHeight; }
        }

        // 小屋の中心からの方位（度、小屋の向きからの相対）・水平距離 m・目の高さ m（床から）・見る高さ m
        private static readonly View[] Views =
        {
            new View("near-a", 35f, 6.5f, 1.65f, 1.4f),
            new View("near-b", 215f, 6.5f, 1.65f, 1.4f),
            new View("walk-a", 20f, 14f, 1.65f, 1.6f),
            new View("walk-b", 160f, 14f, 1.65f, 1.6f),
            new View("aerial", 30f, 26f, 32f, 0f),
            new View("far", 30f, 95f, 30f, 0f),
            new View("context", 120f, 60f, 45f, 0f),
        };

        private string _output;
        private RenderTexture _target, _fence;
        private Texture2D _image;
        private Camera _camera;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartRequestedRun()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-measureShed");
            if (index < 0 || index + 1 >= args.Length) return;
            // 窓が前面に無くても止まらない（止まると着地待ちの時計だけが進み、撮影の途中で放置される）
            Application.runInBackground = true;
            var host = new GameObject("Shed benchmark");
            DontDestroyOnLoad(host);
            host.AddComponent<RegionShedBenchmark>()._output = args[index + 1];
        }

        private static string Arg(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
        }

        private IEnumerator Start()
        {
            using var run = Measure();
            int exitCode = 0;
            while (true)
            {
                object step;
                try
                {
                    if (!run.MoveNext()) break;
                    step = run.Current;
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                    File.AppendAllText(Path.Combine(_output, "error.txt"), error + "\n");
                    exitCode = 1;
                    break;
                }
                yield return step;
            }
            Application.Quit(exitCode);
        }

        private IEnumerator<object> Measure()
        {
            Directory.CreateDirectory(_output);
            var map = FindFirstObjectByType<RegionExplorer>();
            if (!map) throw new InvalidOperationException("The Player did not start in regional exploration");
            float deadline = Time.realtimeSinceStartup + 240f;
            while (!map.IsReady)
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("The region did not generate");
                yield return null;
            }
            string[] look = Arg("-shedLook", "59.30,68.41").Split(',');
            map.MoveCursor(float.Parse(look[0], CultureInfo.InvariantCulture), float.Parse(look[1], CultureInfo.InvariantCulture));
            while (!map.DiveToOpenWorldAtCursor())
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("The dive did not start");
                yield return null;
            }
            RegionWorldSession world = map.WorldSession;
            deadline = Time.realtimeSinceStartup + 180f;
            while (world.Mode != RegionWorldMode.OpenWorld3D)
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("The dive did not land");
                yield return null;
            }
            // チャンク・草・家と小屋が出そろうまで（着地から 10 秒以上、かつ同じ数が 4 秒続くまで）
            float landed = Time.realtimeSinceStartup;
            float stableSince = landed;
            int lastSheds = -1, lastHouses = -1;
            while (true)
            {
                RegionChunkStreamer s = world.Streamer;
                int houses = CountNamed("Houses");
                bool busy = s.PendingBuildCount > 0 || s.GrassMissingTiles > 0 || RegionHouses.ShedsSpawned != lastSheds || houses != lastHouses;
                if (busy) { stableSince = Time.realtimeSinceStartup; lastSheds = RegionHouses.ShedsSpawned; lastHouses = houses; }
                if (Time.realtimeSinceStartup - stableSince > 4f && Time.realtimeSinceStartup - landed > 10f) break;
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("The town did not settle");
                yield return null;
            }
            File.WriteAllText(Path.Combine(_output, "settle.txt"), string.Format(CultureInfo.InvariantCulture,
                "mode {0}; settled {1:0.0} s after landing; house holders {2}; house children {3}; sheds {4}; camera {5}; cursor {6}\n",
                RegionHouses.ShedMode, Time.realtimeSinceStartup - landed, CountNamed("Houses"), CountHouseChildren(), RegionHouses.ShedsSpawned,
                world.WorldCamera.transform.position, map.CursorMapPosition));
            ScreenCapture.CaptureScreenshot(Path.Combine(_output, "landing-view.png"));
            yield return null;

            RegionWorldCoordinates coords = world.Streamer.Coordinates;
            var report = new Readings
            {
                mode = RegionHouses.ShedMode, gpu = SystemInfo.graphicsDeviceName, api = SystemInfo.graphicsDeviceType.ToString(),
                pipeline = GraphicsSettings.currentRenderPipeline?.name, unity = Application.unityVersion,
                quality = QualitySettings.names[QualitySettings.GetQualityLevel()], lodBias = QualitySettings.lodBias,
                cpu = SystemInfo.processorType, shedsSpawned = RegionHouses.ShedsSpawned
            };
            report.target = PickTarget(world, coords, report);
            File.WriteAllText(Path.Combine(_output, "target.json"), JsonUtility.ToJson(report.target, true));

            // 計測用のカメラ：地上のカメラの設定を写し、地上のカメラは止める（描くのは計測のカメラだけ）
            Camera source = world.WorldCamera;
            _camera = new GameObject("Shed benchmark camera").AddComponent<Camera>();
            _camera.CopyFrom(source);
            _camera.enabled = false;
            var srcData = source.GetUniversalAdditionalCameraData();
            var data = _camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = srcData.renderPostProcessing;
            data.antialiasing = srcData.antialiasing;
            data.renderShadows = srcData.renderShadows;
            data.SetRenderer(0);
            report.fieldOfView = _camera.fieldOfView;
            source.enabled = false;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            SetSize(report.width, report.height);
            _fence = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGB32);
            _fence.Create();

            Vector3 center = Local(coords, report.target);
            LODGroup group = FindTargetLod(center);
            if (group == null) report.notes.Add("no LODGroup at the target (mode " + report.mode + ")");

            // 着地直後の見回し：撮影の前に、画面のカメラで小屋の周り（歩く高さ・14 m）を 6 秒で 1 周し、毎フレームの時間を記録する
            View w = Views.First(v => v.Name.StartsWith("walk"));
            var spin = new List<double>();
            Place(center, report.target.yaw, w);
            _camera.enabled = true;
            yield return null;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 6f)
            {
                Place(center, report.target.yaw, new View("spin", w.Azimuth + (Time.realtimeSinceStartup - t0) / 6f * 360f, w.Distance, w.Eye, w.LookHeight));
                yield return null;
                spin.Add(Time.unscaledDeltaTime * 1000d);
            }
            _camera.enabled = false;
            report.spinMs = spin.ToArray();

            // 撮影：各視点（lod では LOD を自動・0・1 で）
            foreach (View v in Views)
            {
                Place(center, report.target.yaw, v);
                Capture(report.mode + "-" + v.Name);
                if (group != null && (v.Name.StartsWith("walk") || v.Name == "far" || v.Name == "aerial"))
                {
                    group.ForceLOD(0); Capture(report.mode + "-" + v.Name + "-force0");
                    group.ForceLOD(1); Capture(report.mode + "-" + v.Name + "-force1");
                    group.ForceLOD(-1);
                }
                yield return null;
            }

            // LOD の切り替え：歩く高さで 8〜120 m を下がりながら、LOD0 と LOD1 の画素差と自動の選択を記録（lod の時）
            if (group != null)
            {
                foreach (float d in new[] { 8f, 15f, 25f, 35f, 45f, 55f, 65f, 80f, 100f, 120f })
                {
                    Place(center, report.target.yaw, new View("probe", 30f, d, 1.65f, 1.4f));
                    group.ForceLOD(0); Color32[] high = Capture(d <= 15f || d == 55f || d == 65f ? report.mode + $"-probe-{d:0}m-lod0" : null);
                    group.ForceLOD(1); Color32[] low = Capture(d <= 15f || d == 55f || d == 65f ? report.mode + $"-probe-{d:0}m-lod1" : null);
                    group.ForceLOD(-1);
                    Capture(null);
                    report.probes.Add(new Probe { metres = d, lodAuto = ActiveLod(group), differenceLod0Lod1 = Difference(high, low) });
                    yield return null;
                }
                // 切り替えの前後（約 58 m）：歩く高さでは家と街路樹に隠れるので、樹冠より上（目の高さ 24 m）から
                // 自動・LOD0・LOD1 を撮る。水平 46 m・58 m は小屋の中心まで約 52 m・63 m
                foreach (float d in new[] { 46f, 58f })
                {
                    Place(center, report.target.yaw, new View("switch", 30f, d, 24f, 1.4f));
                    Capture(report.mode + $"-switch-{d:0}m-auto");
                    group.ForceLOD(0); Capture(report.mode + $"-switch-{d:0}m-lod0");
                    group.ForceLOD(1); Capture(report.mode + $"-switch-{d:0}m-lod1");
                    group.ForceLOD(-1);
                    report.notes.Add($"switch view {d:0} m: automatic LOD {ActiveLod(group)}");
                    yield return null;
                }
            }

            // 描画時間：視点ごとに 12 方位を 1 周（ウォームアップ 8 回）、3 回繰り返す
            using var draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 1);
            using var batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count", 1);
            using var setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count", 1);
            using var triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count", 1);
            string[] timed = { "walk", "aerial", "far" };
            for (int repeat = 0; repeat < report.repeats; repeat++)
            foreach (string name in timed)
            {
                View basis = Views.First(v => v.Name.StartsWith(name));
                var pass = new Pass { view = name, repeat = repeat, ms = new double[12], draws = new long[12], batches = new long[12],
                    setPass = new long[12], triangles = new long[12] };
                for (int i = -report.warmup; i < 12; i++)
                {
                    int k = Math.Max(0, i);
                    Place(center, report.target.yaw, new View(name, basis.Azimuth + k * 30f, basis.Distance, basis.Eye, basis.LookHeight));
                    long start = Stopwatch.GetTimestamp();
                    Render();
                    Graphics.Blit(_target, _fence);
                    var readback = AsyncGPUReadback.Request(_fence);
                    readback.WaitForCompletion();
                    if (readback.hasError) throw new InvalidOperationException("GPU readback failed");
                    double time = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                    yield return null;
                    if (i < 0) continue;
                    pass.ms[k] = time;
                    pass.draws[k] = draws.Valid ? draws.LastValue : -1;
                    pass.batches[k] = batches.Valid ? batches.LastValue : -1;
                    pass.setPass[k] = setPass.Valid ? setPass.LastValue : -1;
                    pass.triangles[k] = triangles.Valid ? triangles.LastValue : -1;
                }
                report.passes.Add(pass);
            }
            File.WriteAllText(Path.Combine(_output, "shed-results.json"), JsonUtility.ToJson(report, true));
        }

        private Target PickTarget(RegionWorldSession world, RegionWorldCoordinates coords, Readings report)
        {
            string given = Arg("-shedTarget", "");
            GameObject[] sheds = Sheds().Select(t => t.gameObject).ToArray();
            if (given.Length > 0)
            {
                Target t = JsonUtility.FromJson<Target>(File.ReadAllText(given));
                t.shedsInScene = sheds.Length;
                return t;
            }
            if (sheds.Length == 0) throw new InvalidOperationException("No shed in the scene; pass -shedTarget for the box mode");
            Vector3 eye = world.WorldCamera.transform.position;
            int pick = int.Parse(Arg("-shedPick", "0"), CultureInfo.InvariantCulture);
            GameObject chosen = sheds.OrderBy(s => (s.transform.position - eye).sqrMagnitude).ElementAt(Math.Min(pick, sheds.Length - 1));
            Vector3 p = chosen.transform.position;
            coords.LocalToWorld(p.x, p.y, p.z, out double east, out float floor, out double south);
            report.notes.Add($"picked shed {pick} of {sheds.Length}, {Vector3.Distance(p, eye):0.0} m from the landing camera");
            return new Target { east = east, south = south, floor = floor, yaw = chosen.transform.eulerAngles.y, shedsInScene = sheds.Length };
        }

        // 家と小屋は HideFlags.DontSave なので FindObjectsByType に出ない。置き場（Houses）の子から探す
        private static IEnumerable<Transform> Sheds() =>
            FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t => t.name == "Houses")
                .SelectMany(h => h.Cast<Transform>()).Where(t => t.name == RegionHouses.ShedObjectName);

        private static int CountNamed(string name) =>
            FindObjectsByType<Transform>(FindObjectsSortMode.None).Count(t => t.name == name);

        private static int CountHouseChildren() =>
            FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t => t.name == "Houses").Sum(t => t.childCount);

        private static Vector3 Local(RegionWorldCoordinates coords, Target t)
        {
            coords.WorldToLocal(t.east, t.floor, t.south, out float x, out float y, out float z);
            return new Vector3(x, y, z);
        }

        private static LODGroup FindTargetLod(Vector3 center)
        {
            LODGroup best = null;
            float bestDistance = 1.5f;
            foreach (Transform s in Sheds())
            {
                LODGroup g = s.GetComponent<LODGroup>();
                if (g == null) continue;
                float d = Vector3.Distance(g.transform.position, center);
                if (d < bestDistance) { bestDistance = d; best = g; }
            }
            return best;
        }

        private void Place(Vector3 center, float yaw, View v)
        {
            float a = (yaw + v.Azimuth) * Mathf.Deg2Rad;
            var eye = new Vector3(center.x + Mathf.Sin(a) * v.Distance, center.y + v.Eye, center.z + Mathf.Cos(a) * v.Distance);
            _camera.transform.position = eye;
            _camera.transform.rotation = Quaternion.LookRotation(center + Vector3.up * v.LookHeight - eye, Vector3.up);
        }

        private int ActiveLod(LODGroup group)
        {
            LOD[] lods = group.GetLODs();
            float size = group.size * Mathf.Max(Mathf.Abs(group.transform.lossyScale.x), Mathf.Abs(group.transform.lossyScale.y), Mathf.Abs(group.transform.lossyScale.z));
            float distance = Vector3.Distance(_camera.transform.position, group.transform.TransformPoint(group.localReferencePoint));
            float height = size / (2f * distance * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad)) * QualitySettings.lodBias;
            for (int i = 0; i < lods.Length; i++) if (height >= lods[i].screenRelativeTransitionHeight) return i;
            return -1;
        }

        private void SetSize(int width, int height)
        {
            _target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            if (!_target.Create()) throw new InvalidOperationException("Could not create the shed target");
            _image = new Texture2D(width, height, TextureFormat.RGB24, false);
        }

        private void Render()
        {
            var request = new RenderPipeline.StandardRequest { destination = _target };
            RenderPipeline.SubmitRenderRequest(_camera, request);
        }

        private Color32[] Capture(string file)
        {
            Render();
            RenderTexture last = RenderTexture.active;
            RenderTexture.active = _target;
            _image.ReadPixels(new Rect(0, 0, _target.width, _target.height), 0, 0, false);
            RenderTexture.active = last;
            if (file != null) File.WriteAllBytes(Path.Combine(_output, file + ".png"), _image.EncodeToPNG());
            return _image.GetPixels32();
        }

        private static int Difference(Color32[] a, Color32[] b)
        {
            int count = 0;
            for (int i = 0; i < a.Length; i++)
                if (Mathf.Abs(a[i].r - b[i].r) > 8 || Mathf.Abs(a[i].g - b[i].g) > 8 || Mathf.Abs(a[i].b - b[i].b) > 8) count++;
            return count;
        }
    }
}
#endif

