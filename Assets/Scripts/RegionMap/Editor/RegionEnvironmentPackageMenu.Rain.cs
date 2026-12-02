using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionEnvironmentPackageMenu
    {
        private const string RainPackage = "UrbanSuburbanResidential";
        private const string RainMenu = Menu + "Open Residential Rain Pilot";
        private const string RainPlayKey = "Vastcore.ResidentialRain.ReviewPlay";
        private const string RainReviewMode = "Vastcore.ResidentialRain.ReviewMode";
        private const string RainAudio = "Assets/WeatherMaker/Prefab/Sound/Weather/WeatherMakerRainHeavy.ogg";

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
            // '/' in the part name is literal, so find the child by its exact name.
            Transform cottage = sample.transform.Find("context").Cast<Transform>()
                .Single(child => child.name == "WeatherboardCottage / 20.2m");
            var (room, door, porchRoof) = PrepareRainCottage(cottage);
            // The street layout was authored for exterior viewing. Clear its overlapping shrubs from the entrance wall.
            foreach (Transform planting in sample.transform.Find("cluster"))
            {
                if (!planting.name.StartsWith("Lower planting ", StringComparison.Ordinal)) continue;
                Vector3 local = cottage.InverseTransformPoint(planting.position);
                if (Mathf.Abs(local.x) < 4.9f && local.z > -4.55f && local.z < -3.6f)
                    planting.position += cottage.TransformVector(Vector3.back * .85f);
            }
            MeshCollider[] ground = sample.transform.Find(Terrain).GetComponentsInChildren<MeshCollider>();
            var route = camera.GetComponent<RegionParkWalk>();
            Vector3[] layoutRoute = ReadLayout(RainPackage).WalkPoints;
            Vector3 entry = shelter.TransformPoint(new Vector3(0f, 0f, -3.55f));
            Vector3 inside = shelter.TransformPoint(new Vector3(.3f, 0f, .35f));
            Vector3 turn = shelter.TransformPoint(new Vector3(-.6f, 0f, .6f));
            Vector3 exit = shelter.TransformPoint(new Vector3(-.55f, 0f, -3.55f));
            Vector3 porch = cottage.TransformPoint(new Vector3(.04f, .29f, -5.25f));
            var walkPoints = new List<Vector3>
            {
                new Vector3(-5.18f, 0f, 2.64f), new Vector3(-4.92f, 0f, 4.2f),
                layoutRoute[2], layoutRoute[3], layoutRoute[4],
                new Vector3(-7.65f, 0f, entry.z), entry, inside, turn, exit,
                new Vector3(-12.6f, 0f, 25f), new Vector3(-10.6f, 0f, 23.5f),
                new Vector3(porch.x + .65f, 0f, porch.z)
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
            Vector3[] interiorRoute =
            {
                new Vector3(.04f, .14f, -5.64f), new Vector3(.04f, .29f, -5.26f),
                new Vector3(.04f, .313f, -4.30f), new Vector3(.04f, .306f, -3.74f),
                new Vector3(.10f, .306f, -2.12f), new Vector3(.45f, .306f, -.2f),
                new Vector3(1.45f, .306f, .3f), new Vector3(2.35f, .306f, -.65f),
                new Vector3(1.54f, .306f, -2.47f), new Vector3(.04f, .306f, -3.74f),
                new Vector3(.04f, .313f, -4.30f), new Vector3(.04f, .29f, -5.26f),
                new Vector3(.04f, .14f, -5.64f)
            };
            sampledRoute.AddRange(interiorRoute.Select(cottage.TransformPoint));
            sampledRoute.Add(GroundPoint(ground, new Vector3(porch.x + .68f, 0f, porch.z - .25f)));
            sampledRoute.Add(GroundPoint(ground, new Vector3(-8.0f, 0f, 21.0f)));
            sampledRoute.Add(GroundPoint(ground, new Vector3(-6.25f, 0f, 23f)));
            sampledRoute.Add(GroundPoint(ground, new Vector3(-4.94f, 0f, 24.29f)));
            sampledRoute.Add(GroundPoint(ground, new Vector3(-4.96f, 0f, 25.87f)));
            route.Configure(sampledRoute.ToArray(), tangentReach: 1.65f, downSlope: .24f);
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(RainAudio);
            if (clip) camera.gameObject.AddComponent<AudioListener>();
            RegionResidentialRain rain = sample.AddComponent<RegionResidentialRain>();
            // Sample the gutter depressions in the existing street mesh. Positions are the layout's world XZ coordinates.
            rain.Configure(camera, shelter, RenderSettings.sun, ground, new[]
            {
                new Vector3(-3.75f, 0f, 4.5f), new Vector3(-4.10f, 0f, 12.7f),
                new Vector3(-4.48f, 0f, 19.4f), new Vector3(-5.14f, 0f, 27.1f)
            }, room, door, porchRoof, clip);
        }

        private static (BoxCollider room, Transform door, BoxCollider porch) PrepareRainCottage(Transform cottage)
        {
            foreach (Transform child in cottage) child.gameObject.SetActive(false);
            cottage.GetComponent<LODGroup>().enabled = false;
            string folder = Root + RainPackage + "/";
            var materials = AssetDatabase.FindAssets("t:Material", new[] { folder + "Materials" })
                .Select(guid => AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)))
                .ToLookup(material => material.name.Split('-')[0]);
            AddModel("RainPilotCottage", cottage);
            var hinge = new GameObject("Cottage front door").transform;
            hinge.SetParent(cottage, false);
            hinge.localPosition = new Vector3(-.43f, 0f, -3.985f);
            AddModel("RainPilotCottageDoor", hinge);
            var room = MakeCover("Cottage rain volume", new Vector3(0f, 1.6f, .015f),
                new Vector3(9.1f, 2.71f, 8.01f));
            var porch = MakeCover("Porch rain cover", new Vector3(.19f, 2.64f, -4.89f),
                new Vector3(3.26f, .16f, 1.72f));
            return (room, hinge, porch);

            void AddModel(string name, Transform parent)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(folder + name + ".fbx");
                if (!asset) throw new FileNotFoundException("Missing rain pilot cottage model", name);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
                foreach (var renderer in model.GetComponentsInChildren<Renderer>())
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(slot => materials[slot.name].First()).ToArray();
            }

            BoxCollider MakeCover(string name, Vector3 center, Vector3 size)
            {
                var volume = new GameObject(name).AddComponent<BoxCollider>();
                volume.transform.SetParent(cottage, false);
                volume.center = center;
                volume.size = size;
                volume.isTrigger = true;
                return volume;
            }
        }

        public static void ReviewResidentialRainFromCommandLine()
        {
            try
            {
                RegionTerrainViewMenu.UseBuildQuality();
                ShaderUtil.allowAsyncCompilation = false;
                if (!EditorApplication.ExecuteMenuItem(RainMenu) || !Camera.main ||
                    !GameObject.Find(PreviewRoot) || !GameObject.Find(PreviewRoot).GetComponent<RegionResidentialRain>())
                    throw new InvalidOperationException("The residential rain menu did not open the pilot.");
                string output = OutputFolder(RainPackage);
                Directory.CreateDirectory(output);
                SessionState.SetString(RainPlayKey, output);
                SessionState.SetString(RainReviewMode, RegionMapMenu.Argument("-rainReviewMode", "capture"));
                EditorApplication.EnterPlaymode();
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
            string mode = SessionState.GetString(RainReviewMode, "capture");
            SessionState.EraseString(RainPlayKey);
            SessionState.EraseString(RainReviewMode);
            try
            {
                new ResidentialRainReview(output, mode == "gpu").Begin();
            }
            catch (Exception error)
            {
                Finish(error);
            }
        }

        private sealed class ResidentialRainReview
        {
            private const int Fps = 24, Width = 960, Height = 540;
            private readonly Camera camera = Camera.main;
            private readonly RegionResidentialRain rain = GameObject.Find(PreviewRoot).GetComponent<RegionResidentialRain>();
            private readonly string output, frames;
            private readonly bool profile;
            private readonly Stopwatch timer = Stopwatch.StartNew();
            private readonly List<string> measurements = new List<string> { "phase,cpu_camera_submit_ms,gpu_camera_ms" };
            private readonly List<string> stations = new List<string> { "phase,second,x,y,z,rain_mm_h,wetness,pooled,exposure,door_closed,live_drops" };
            private RegionParkWalk walk;
            private RenderTexture target;
            private Texture2D image;
            private BinaryWriter audio;
            private CommandBuffer gpuCommands;
            private CustomSampler gpuSampler;
            private Recorder gpuRecorder;
            private RenderPipeline.StandardRequest renderRequest;
            private bool recordingAudio;
            private bool submitting;
            private int channels, frame, phase, hold, lastFrame = -1;
            private double previousSubmitMs;
            private float coveredSince;

            public ResidentialRainReview(string directory, bool gpu)
            {
                output = directory;
                profile = gpu;
                frames = Path.Combine(output, "frames");
            }

            public void Begin()
            {
                walk = camera.GetComponent<RegionParkWalk>();
                Time.captureFramerate = Fps;
                target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                target.Create();
                if (profile)
                {
                    if (!SystemInfo.supportsGpuRecorder)
                        throw new InvalidOperationException("The active Unity graphics device does not support the GPU Recorder.");
                    Profiler.enabled = true;
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, true);
                    gpuCommands = new CommandBuffer { name = "Residential rain GPU probe" };
                    gpuSampler = CustomSampler.Create("Residential rain camera render", true);
                    gpuRecorder = gpuSampler.GetRecorder();
                    gpuRecorder.enabled = true;
                    renderRequest = new RenderPipeline.StandardRequest { destination = target };
                    camera.aspect = (float)Width / Height;
                    RenderPipelineManager.beginCameraRendering += BeginCamera;
                    RenderPipelineManager.endCameraRendering += EndCamera;
                }
                else
                {
                    Directory.CreateDirectory(frames);
                    image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                    if (rain.HasRainAudio && AudioSettings.speakerMode == AudioSpeakerMode.Stereo && AudioRenderer.Start())
                    {
                        recordingAudio = true;
                        channels = 2;
                        audio = new BinaryWriter(File.Create(Path.Combine(output, "audio.f32le")));
                    }
                }
                EditorApplication.LockReloadAssemblies();
                EditorApplication.update += Update;
            }

            private void Update()
            {
                try
                {
                    if (timer.Elapsed.TotalMinutes > 6) throw new TimeoutException("Residential Play Mode review elapsed at phase " + phase);
                    EditorApplication.QueuePlayerLoopUpdate();
                    if (Time.frameCount == lastFrame) return;
                    lastFrame = Time.frameCount;
                    frame++;
                    hold++;
                    string still = null;
                    switch (phase)
                    {
                        case 0 when hold >= Fps * 3:
                            still = Mark("clear-outdoors");
                            rain.Target = RegionResidentialRain.Weather.HeavyRain;
                            Next();
                            break;
                        case 1 when hold >= Fps * 6:
                            if (rain.Rate < 48f || rain.Pooled < .6f || rain.DropCount < 50)
                                throw new InvalidOperationException("Heavy rain failed to establish at the outdoor station.");
                            still = Mark("heavy-outdoors");
                            walk.StartWalking();
                            Next();
                            break;
                        case 2:
                            coveredSince = rain.CurrentExposure == RegionResidentialRain.Exposure.UnderRoof
                                ? coveredSince + Time.deltaTime : 0f;
                            if (coveredSince >= .6f)
                            {
                                walk.PauseWalking();
                                Next();
                            }
                            break;
                        case 3 when hold >= Fps * 3:
                            still = Mark("heavy-carport");
                            walk.StartWalking();
                            Next();
                            break;
                        case 4 when rain.CurrentExposure == RegionResidentialRain.Exposure.Indoors && rain.DoorClosed:
                            walk.PauseWalking();
                            Next();
                            break;
                        case 5 when hold >= Fps * 4:
                            still = Mark("heavy-closed-room");
                            walk.StartWalking();
                            Next();
                            break;
                        case 6 when walk.Progress >= 1f:
                            if (rain.CurrentExposure != RegionResidentialRain.Exposure.Outdoors)
                                throw new InvalidOperationException("The route did not finish outdoors.");
                            Next();
                            break;
                        case 7 when hold >= Fps * 3:
                            still = Mark("heavy-back-outdoors");
                            rain.Target = RegionResidentialRain.Weather.AfterRain;
                            Next();
                            break;
                        case 8 when hold >= Fps * 8:
                            if (rain.Rate >= .05f || rain.Wetness < .7f)
                                throw new InvalidOperationException("Rain did not stop with a wet surface remaining.");
                            still = Mark("after-rain");
                            Next();
                            break;
                    }
                    if (profile)
                        Measure();
                    else
                        Capture(still);
                    if (phase == 9) End(null);
                }
                catch (Exception error)
                {
                    End(error);
                }
            }

            private void Next()
            {
                phase++;
                hold = 0;
            }

            private string Mark(string label)
            {
                Vector3 position = camera.transform.position;
                stations.Add(FormattableString.Invariant($"{label},{frame / (float)Fps:F2},{position.x:F2},{position.y:F2},{position.z:F2},{rain.Rate:F3},{rain.Wetness:F3},{rain.Pooled:F3},{rain.CurrentExposure},{rain.DoorClosed},{rain.DropCount}"));
                return label;
            }

            private void Measure()
            {
                string label = phase switch
                {
                    0 when hold > Fps => "clear-outdoors",
                    1 when hold > Fps * 3 => "heavy-outdoors",
                    3 when hold > Fps => "heavy-carport",
                    5 when hold > Fps => "heavy-closed-room",
                    7 when hold > Fps => "heavy-back-outdoors",
                    8 when hold > Fps * 6 => "after-rain",
                    _ => null
                };
                long nanoseconds = gpuRecorder.gpuElapsedNanoseconds;
                if (label != null && gpuRecorder.gpuSampleBlockCount == 1 && nanoseconds > 0)
                    measurements.Add(FormattableString.Invariant($"{label},{previousSubmitMs:F4},{nanoseconds / 1000000d:F4}"));

                long started = Stopwatch.GetTimestamp();
                submitting = true;
                try { RenderPipeline.SubmitRenderRequest(camera, renderRequest); }
                finally { submitting = false; }
                previousSubmitMs = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
            }

            private void BeginCamera(ScriptableRenderContext context, Camera active)
            {
                if (!submitting || active != camera) return;
                gpuCommands.Clear();
                gpuCommands.BeginSample(gpuSampler);
                context.ExecuteCommandBuffer(gpuCommands);
            }

            private void EndCamera(ScriptableRenderContext context, Camera active)
            {
                if (!submitting || active != camera) return;
                gpuCommands.Clear();
                gpuCommands.EndSample(gpuSampler);
                context.ExecuteCommandBuffer(gpuCommands);
                context.Submit();
            }

            private void Capture(string still)
            {
                RenderTexture previous = RenderTexture.active;
                try
                {
                    camera.targetTexture = target;
                    camera.Render();
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                    byte[] png = image.EncodeToPNG();
                    File.WriteAllBytes(Path.Combine(frames, frame.ToString("D5") + ".png"), png);
                    if (still != null) File.WriteAllBytes(Path.Combine(output, still + ".png"), png);
                }
                finally
                {
                    RenderTexture.active = previous;
                    camera.targetTexture = null;
                }

                if (!recordingAudio) return;
                int samples = AudioRenderer.GetSampleCountForCaptureFrame() * channels;
                if (samples <= 0) return;
                using var buffer = new NativeArray<float>(samples, Allocator.Temp);
                if (!AudioRenderer.Render(buffer)) throw new InvalidOperationException("Unity AudioRenderer failed.");
                foreach (float sample in buffer) audio.Write(sample);
            }

            private void End(Exception error)
            {
                EditorApplication.update -= Update;
                EditorApplication.UnlockReloadAssemblies();
                if (recordingAudio)
                {
                    AudioRenderer.Stop();
                    audio.Dispose();
                    File.WriteAllText(Path.Combine(output, "audio-format.txt"), $"{AudioSettings.outputSampleRate},{channels}");
                }
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(target);
                if (image) UnityEngine.Object.DestroyImmediate(image);
                Time.captureFramerate = 0;
                File.WriteAllLines(Path.Combine(output, profile ? "gpu-stations.csv" : "stations.csv"), stations);
                if (profile)
                {
                    RenderPipelineManager.beginCameraRendering -= BeginCamera;
                    RenderPipelineManager.endCameraRendering -= EndCamera;
                    gpuRecorder.enabled = false;
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, false);
                    Profiler.enabled = false;
                    gpuCommands.Dispose();
                    File.WriteAllLines(Path.Combine(output, "frame-timings.csv"), measurements);
                    File.WriteAllText(Path.Combine(output, "gpu-context.txt"),
                        $"{SystemInfo.graphicsDeviceType} / {SystemInfo.graphicsDeviceName}\nCamera target {Width}x{Height}, MSAA 4\nGPU Recorder camera samples={measurements.Count - 1}\nCPU time is elapsed camera submission; no screenshot readback or audio capture.");
                    if (error == null && measurements.Count <= 1)
                        error = new InvalidOperationException("The GPU Recorder returned no single-camera timings.");
                }
                Finish(error);
            }
        }
    }
}
