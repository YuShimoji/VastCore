using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionEnvironmentPackageMenu
    {
        private const string RainPackage = "UrbanSuburbanResidential";
        private const string RainMenu = Menu + "Open Residential Rain Pilot";
        private const string RainPlayKey = "Vastcore.ResidentialRain.ReviewPlay";

        [MenuItem(RainMenu, false, 4)]
        public static void OpenResidentialRainPilot()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Open(RainPackage);
            if (OpenPackage() != RainPackage || !Camera.main) return;
            GameObject sample = GameObject.Find(PreviewRoot);
            if (sample.GetComponent<RegionResidentialRain>()) return;
            Camera camera = Camera.main;
            Transform shelter = sample.transform.Find("context/Sheltered cottage driveway");
            if (!shelter) throw new InvalidOperationException("The residential package's carport is missing.");
            MeshCollider[] ground = sample.transform.Find(Terrain).GetComponentsInChildren<MeshCollider>();
            var route = camera.GetComponent<RegionParkWalk>();
            Vector3[] layoutRoute = ReadLayout(RainPackage).WalkPoints;
            Vector3 entry = shelter.TransformPoint(new Vector3(0f, 0f, -3.55f));
            Vector3 inside = shelter.TransformPoint(new Vector3(.3f, 0f, .35f));
            Vector3 turn = shelter.TransformPoint(new Vector3(-.6f, 0f, .6f));
            Vector3 exit = shelter.TransformPoint(new Vector3(-.55f, 0f, -3.55f));
            var walkPoints = new List<Vector3>
            {
                layoutRoute[0], layoutRoute[1], layoutRoute[2], layoutRoute[3], layoutRoute[4],
                new Vector3(-7.65f, 0f, entry.z), entry, inside, turn, exit,
                new Vector3(-7.82f, 0f, exit.z), layoutRoute[5], layoutRoute[6]
            };
            Physics.SyncTransforms();
            var sampledRoute = new List<Vector3> { GroundPoint(ground, walkPoints[0]) };
            for (int i = 1; i < walkPoints.Count; i++)
            {
                Vector3 start = walkPoints[i - 1];
                Vector3 end = walkPoints[i];
                int steps = Mathf.CeilToInt(Vector3.Distance(start, end) / .35f);
                for (int step = 1; step <= steps; step++)
                    sampledRoute.Add(GroundPoint(ground, Vector3.Lerp(start, end, step / (float)steps)));
            }
            route.Configure(sampledRoute.ToArray());
            RegionResidentialRain rain = sample.AddComponent<RegionResidentialRain>();
            // Sample the gutter depressions in the existing street mesh. Positions are the layout's world XZ coordinates.
            rain.Configure(camera, shelter, RenderSettings.sun, ground, new[]
            {
                new Vector3(-3.75f, 0f, 4.5f), new Vector3(-4.10f, 0f, 12.7f),
                new Vector3(-4.48f, 0f, 19.4f), new Vector3(-5.14f, 0f, 27.1f)
            });
        }

        public static void ReviewResidentialRainFromCommandLine()
        {
            try
            {
                RegionTerrainViewMenu.UseBuildQuality();
                ShaderUtil.allowAsyncCompilation = false;
                if (!EditorApplication.ExecuteMenuItem(RainMenu)) throw new InvalidOperationException("Rain pilot menu is missing.");
                GameObject sample = GameObject.Find(PreviewRoot);
                var rain = sample.GetComponent<RegionResidentialRain>();
                Camera camera = Camera.main;
                RegionParkWalk walk = camera.GetComponent<RegionParkWalk>();
                View groundView = ReadLayout(RainPackage).views.First(view => view.id == "ground");
                SetPreviewSun(RenderSettings.sun, 38, SunAzimuth(ReadLayout(RainPackage)));
                SetView(camera, groundView);

                string output = OutputFolder(RainPackage);
                string frames = Path.Combine(output, "rain-frames");
                Directory.CreateDirectory(output);
                bool record = RegionMapMenu.Argument("-rainFrames", "false") == "true";
                if (record) Directory.CreateDirectory(frames);
                const int fps = 15;
                const int duration = 49;
                const float frameStep = 1f / fps;
                bool entered = false, left = false;
                float peakWet = 0f, peakPooled = 0f;
                int peakDrops = 0;
                double baseline = Measure();
                double wet = double.NaN;
                var readings = new List<string> { "second,target,mm_h,wetness,pooled,sheltered,drops" };

                rain.Initialize();
                for (int frame = 0; frame < fps * duration; frame++)
                {
                    float second = frame * frameStep;
                    if (frame == 3 * fps) rain.Target = RegionResidentialRain.Weather.LightRain;
                    if (frame == 7 * fps) rain.Target = RegionResidentialRain.Weather.Rain;
                    if (frame == 12 * fps) rain.Target = RegionResidentialRain.Weather.HeavyRain;
                    if (frame == 30 * fps) rain.Target = RegionResidentialRain.Weather.AfterRain;
                    if (frame == 34 * fps) rain.FastDrying = true;
                    if (second >= 13f && second <= 32f) walk.ShowProgress(Mathf.InverseLerp(13f, 32f, second));

                    rain.Advance(frameStep, manualParticles: true);
                    if (rain.Sheltered && !entered)
                    {
                        entered = true;
                        Save("heavy-under-roof.png");
                    }
                    if (!rain.Sheltered && entered && !left)
                    {
                        left = true;
                        Save("heavy-back-outside.png");
                    }

                    peakWet = Mathf.Max(peakWet, rain.Wetness);
                    peakPooled = Mathf.Max(peakPooled, rain.Pooled);
                    peakDrops = Mathf.Max(peakDrops, rain.DropCount);
                    if (frame % fps == 0)
                        readings.Add(FormattableString.Invariant($"{second:F0},{rain.Target},{rain.Rate:F3},{rain.Wetness:F3},{rain.Pooled:F3},{rain.Sheltered},{rain.DropCount}"));

                    if (frame == 0) Save("clear.png");
                    if (frame == 6 * fps) Save("light-rain.png");
                    if (frame == 11 * fps) Save("rain.png");
                    if (frame == 13 * fps - 1)
                    {
                        Save("heavy-ground.png");
                        wet = Measure();
                        Vector3 position = camera.transform.position;
                        Quaternion rotation = camera.transform.rotation;
                        Vector3 at = new Vector3(-4.65f, 0.63f, 3.9f);
                        camera.transform.SetPositionAndRotation(at, Quaternion.LookRotation(new Vector3(-3.76f, .02f, 4.5f) - at));
                        Save("heavy-gutter.png");
                        camera.transform.SetPositionAndRotation(position, rotation);
                    }
                    if (frame == 33 * fps) Save("after-rain.png");
                    if (frame == 48 * fps) Save("dry-again.png");
                    if (record) RegionTerrainViewMenu.Capture(camera, frames, frame.ToString("D4") + ".png", 960, 540);
                }

                File.WriteAllLines(Path.Combine(output, "weather.csv"), readings);
                File.WriteAllText(Path.Combine(output, "rain-performance.txt"), FormattableString.Invariant(
                    $"{SystemInfo.graphicsDeviceType} / {SystemInfo.graphicsDeviceName}\n1600x900: median camera render and synchronous readback, eight samples\nClear: {baseline:F2} ms\nHeavy Rain: {wet:F2} ms\nPeak live drops: {peakDrops}\n"));
                if (!entered || !left || peakDrops == 0 || peakPooled < .3f || peakWet < .6f || rain.Wetness > .015f)
                    throw new InvalidOperationException("Rain review did not exercise drops, shelter, pooling and drying.");
                if (RegionMapMenu.Argument("-rainPlayReview", "false") != "true")
                {
                    Finish(null);
                    return;
                }
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                OpenResidentialRainPilot();
                SessionState.SetString(RainPlayKey, output);
                EditorApplication.EnterPlaymode();

                void Save(string name) => RegionTerrainViewMenu.Capture(camera, output, name);

                double Measure()
                {
                    var times = new double[8];
                    RegionTerrainViewMenu.Capture(camera, null, null);
                    for (int i = 0; i < times.Length; i++)
                    {
                        long started = Stopwatch.GetTimestamp();
                        RegionTerrainViewMenu.Capture(camera, null, null);
                        times[i] = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                    }
                    Array.Sort(times);
                    return (times[3] + times[4]) * .5;
                }
            }
            catch (Exception error)
            {
                Finish(error);
            }
        }

        [InitializeOnLoadMethod]
        private static void RegisterRainPlayReview() => EditorApplication.playModeStateChanged += RainPlayModeChanged;

        private static void RainPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            string output = SessionState.GetString(RainPlayKey, string.Empty);
            if (string.IsNullOrEmpty(output)) return;
            SessionState.EraseString(RainPlayKey);
            GameObject preview = GameObject.Find(PreviewRoot);
            var camera = Camera.main;
            if (!preview || !camera || !preview.TryGetComponent(out RegionResidentialRain rain))
            {
                Finish(new InvalidOperationException("Residential Rain Pilot was missing after entering Play Mode."));
                return;
            }
            var walk = camera.GetComponent<RegionParkWalk>();
            var timer = Stopwatch.StartNew();
            rain.Target = RegionResidentialRain.Weather.HeavyRain;
            walk.StartWalking();
            EditorApplication.update += CheckPlay;

            void CheckPlay()
            {
                try
                {
                    if (walk.Progress > .025f && rain.Rate > 20f && rain.DropCount > 50)
                    {
                        EditorApplication.update -= CheckPlay;
                        RegionTerrainViewMenu.Capture(camera, output, "play-rain.png");
                        File.WriteAllText(Path.Combine(output, "play-result.txt"), FormattableString.Invariant(
                            $"Menu={RainMenu}\nWalk progress={walk.Progress:F3}\nRain={rain.Rate:F2} mm/h\nLive drops={rain.DropCount}\n"));
                        Finish(null);
                    }
                    else if (timer.Elapsed.TotalSeconds > 45)
                    {
                        throw new InvalidOperationException("Play Mode did not start the residential walk and rain.");
                    }
                }
                catch (Exception error)
                {
                    EditorApplication.update -= CheckPlay;
                    Finish(error);
                }
            }
        }
    }
}
