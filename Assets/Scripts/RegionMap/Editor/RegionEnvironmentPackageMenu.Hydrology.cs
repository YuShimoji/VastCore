using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionEnvironmentPackageMenu
    {
        private const string HydrologyMenu = Menu + "Open Residential Dynamic Hydrology Pilot";
        private const string HydrologyFolder = Root + "UrbanSuburbanResidentialHydrology/";
        private const string HydrologyReviewKey = "Vastcore.ResidentialHydrology.Review";

        [MenuItem(HydrologyMenu, false, 5)]
        public static void OpenResidentialHydrologyPilot()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            GameObject previous = GameObject.Find(PreviewRoot);
            OpenResidentialRainPilot();
            var sample = GameObject.Find(PreviewRoot);
            if (!sample || sample == previous || !sample.TryGetComponent(out RegionResidentialRain rain)) return;

            var ground = sample.transform.Find(Terrain).GetComponentsInChildren<MeshCollider>();
            var hardware = new GameObject("Residential rainwater collection").transform;
            hardware.SetParent(sample.transform, false);
            var tank = AttachHardware("Rainwater tank", "rain_tank", "rain_tank_lod1",
                new Vector3(-18.67f, .552373f, 13.01f), 15f);
            var pipe = AttachHardware("Downpipe to tank connector", "rainwater_connector_LOD0", "rainwater_connector_LOD1",
                new Vector3(-19.01730f, 2.26f, 11.735f), 0f);
            // The accepted pair uses one LOD reference to keep both sides of the connection together.
            pipe.size = tank.size;
            pipe.localReferencePoint = pipe.transform.InverseTransformPoint(tank.transform.TransformPoint(tank.localReferencePoint));
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/ModernCity/Prefabs/Props/Mop bucket.prefab");
            var bucket = (GameObject)PrefabUtility.InstantiatePrefab(asset, hardware);
            bucket.transform.position = GroundPoint(ground, new Vector3(-19.79f, 0f, 13.85f));

            var system = hardware.gameObject.AddComponent<RegionResidentialHydrology>();
            system.Configure(rain, Camera.main, ground, bucket.transform,
                new Vector3(-19.12515f, 1.55677f, 12.43182f),
                new Vector3(-18.672f, .899f, 13.754f),
                new[] { new Vector3(-21.75f, 2.95f, 14.06f), bucket.transform.position + new Vector3(-.42f, .91f, .77f),
                    new Vector3(-1.22f, 1.64f, 2.3f) },
                new[] { new Vector3(-18.65f, 1.53f, 12.67f), bucket.transform.position + Vector3.up * .20f,
                    new Vector3(0f, 0f, -1.7f) });

            LODGroup AttachHardware(string label, string near, string far, Vector3 position, float yaw)
            {
                var root = new GameObject(label);
                root.transform.SetParent(hardware, false);
                root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
                var group = root.AddComponent<LODGroup>();
                var materials = AssetDatabase.FindAssets("t:Material", new[] { HydrologyFolder + "Materials" })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)))
                    .ToDictionary(material => material.name.Split('-')[0], StringComparer.OrdinalIgnoreCase);
                group.SetLODs(new[] { new LOD(.12f, AddModel(near)), new LOD(.012f, AddModel(far)) });
                group.RecalculateBounds();
                return group;

                Renderer[] AddModel(string name)
                {
                    var model = AssetDatabase.LoadAssetAtPath<GameObject>(HydrologyFolder + name + ".fbx");
                    if (!model) throw new FileNotFoundException("Missing residential rainwater model", name);
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
                    Renderer[] renderers = instance.GetComponentsInChildren<Renderer>();
                    foreach (Renderer renderer in renderers)
                        renderer.sharedMaterials = renderer.sharedMaterials.Select(slot => materials[slot.name]).ToArray();
                    return renderers;
                }
            }
        }

        public static void ReviewResidentialHydrologyFromCommandLine()
        {
            try
            {
                RegionTerrainViewMenu.UseBuildQuality();
                ShaderUtil.allowAsyncCompilation = false;
                if (!EditorApplication.ExecuteMenuItem(HydrologyMenu) ||
                    !GameObject.Find(PreviewRoot).GetComponentInChildren<RegionResidentialHydrology>())
                    throw new InvalidOperationException("The residential hydrology menu did not open the pilot.");
                string folder = OutputFolder("ResidentialHydrology");
                Directory.CreateDirectory(folder);
                SessionState.SetString(HydrologyReviewKey, folder);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Finish(error); }
        }

        [InitializeOnLoadMethod]
        private static void RegisterHydrologyReview() => EditorApplication.playModeStateChanged += BeginHydrologyReview;

        private static void BeginHydrologyReview(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            string folder = SessionState.GetString(HydrologyReviewKey, "");
            if (string.IsNullOrEmpty(folder)) return;
            SessionState.EraseString(HydrologyReviewKey);
            try { new HydrologyReview(folder).Begin(); }
            catch (Exception error) { Finish(error); }
        }

        private sealed class HydrologyReview
        {
            private const int Fps = 15, Width = 720, Height = 404;
            private static readonly (int second, string label)[] Stills =
            {
                (1, "clear"), (8, "first-puddle"), (17, "partial"), (29, "overflow"), (35, "residual"),
                (40, "draining"), (47, "empty")
            };
            private static readonly string[] Stations = { "tank", "bucket", "road" };
            private readonly string folder;
            private readonly Camera eye = Camera.main;
            private readonly RegionResidentialRain rain = GameObject.Find(PreviewRoot).GetComponent<RegionResidentialRain>();
            private readonly RegionResidentialHydrology water = GameObject.Find(PreviewRoot).GetComponentInChildren<RegionResidentialHydrology>();
            private readonly Stopwatch watch = Stopwatch.StartNew();
            private RenderTexture target;
            private Texture2D image;
            private StreamWriter csv;
            private int frame, lastFrame = -1;
            private double partialBucket, firstArea, fullArea, residualArea;
            private bool encounteredShelter, encounteredRoom;

            public HydrologyReview(string folder) => this.folder = folder;

            public void Begin()
            {
                foreach (string name in Stations) Directory.CreateDirectory(Path.Combine(folder, name));
                csv = new StreamWriter(Path.Combine(folder, "water-balance.csv"));
                const string suffix = ",{0}_L,{0}_in_L_s,{0}_out_L_s,{0}_spill_L_s,{0}_total_in_L,{0}_total_out_L,{0}_total_spill_L,{0}_error_L";
                csv.WriteLine("frame,screen_s,water_s,water_speed,rain_mm_h,drain,tank_depth_m,bucket_depth_m,road_water_y_m,road_area_m2" +
                    string.Format(suffix, "tank") + string.Format(suffix, "bucket") + string.Format(suffix, "road"));
                Time.captureFramerate = Fps;
                target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                target.Create();
                image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                EditorApplication.LockReloadAssemblies();
                EditorApplication.update += Update;
            }

            private void Update()
            {
                try
                {
                    if (watch.Elapsed.TotalMinutes > 9) throw new TimeoutException($"Hydrology capture stopped at frame {frame}.");
                    EditorApplication.QueuePlayerLoopUpdate();
                    if (Time.frameCount == lastFrame || Time.frameCount < 2) return;
                    lastFrame = Time.frameCount;
                    if (water.Pond == null) throw new InvalidOperationException("No road depression was initialized.");
                    frame++;
                    switch (frame)
                    {
                        case 2 * Fps:
                            if (water.Tank.Litres != 0 || water.Bucket.Litres != 0 || water.Pond.Litres != 0)
                                throw new InvalidOperationException("Dry start admitted water.");
                            water.TestSpeed = 60;
                            rain.Target = RegionResidentialRain.Weather.HeavyRain;
                            break;
                        case 8 * Fps: firstArea = water.PondArea; break;
                        case 9 * Fps: water.TestSpeed = 1200; break;
                        case 17 * Fps: partialBucket = water.Bucket.Litres; break;
                        case 29 * Fps:
                            fullArea = water.PondArea;
                            if (water.Tank.OverflowRate <= 0 || water.Bucket.OverflowRate <= 0)
                                throw new InvalidOperationException("Tank and bucket must overflow during heavy rain.");
                            MeasureCamera();
                            break;
                        case 30 * Fps:
                            rain.Target = RegionResidentialRain.Weather.AfterRain;
                            water.TestSpeed = 60;
                            break;
                        case 35 * Fps: residualArea = water.PondArea; break;
                        case 36 * Fps:
                            water.Draining = true;
                            water.TestSpeed = 120;
                            break;
                        case 41 * Fps: water.TestSpeed = 1200; break;
                        case 47 * Fps:
                            if (!(partialBucket > 0 && partialBucket < water.Bucket.Capacity) ||
                                !(firstArea > 0 && fullArea > firstArea && residualArea > 0) ||
                                water.Tank.Litres > .001 || water.Bucket.Litres > .001 || water.Pond.Litres > .001 ||
                                new[] { water.Tank, water.Bucket, water.Pond }.Any(store => Math.Abs(store.BalanceError) > .00001d))
                                throw new InvalidOperationException($"Hydrology acceptance failed. First, full and residual road areas: {firstArea}, {fullArea}, {residualArea}; remaining litres: {water.Tank.Litres}, {water.Bucket.Litres}, {water.Pond.Litres}.");
                            break;
                    }
                    RecordWater();
                    if (frame < 48 * Fps) CaptureStations();
                    else CheckRainWalk();
                }
                catch (Exception error) { End(error); }
            }

            private void RecordWater()
            {
                csv.Write(FormattableString.Invariant($"{frame},{frame / (float)Fps:F3},{water.ElapsedSeconds:F3},{water.TestSpeed},{rain.Rate:F5},{water.Draining},{water.TankWaterDepth:F6},{water.BucketWaterDepth:F6},{water.PondElevation:F6},{water.PondArea:F6}"));
                foreach (var store in new[] { water.Tank, water.Bucket, water.Pond })
                    csv.Write(FormattableString.Invariant($",{store.Litres:F8},{store.InflowRate:F8},{store.OutflowRate:F8},{store.OverflowRate:F8},{store.Input:F8},{store.Outflow:F8},{store.Overflow:F8},{store.BalanceError:E8}"));
                csv.WriteLine();
            }

            private void CaptureStations()
            {
                string label = Stills.FirstOrDefault(still => still.second * Fps == frame).label;
                for (int i = 0; i < Stations.Length; i++)
                {
                    water.ShowStation(i + 1);
                    var previous = RenderTexture.active;
                    try
                    {
                        eye.targetTexture = target;
                        eye.Render();
                        RenderTexture.active = target;
                        image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                        byte[] bytes = image.EncodeToJPG(92);
                        File.WriteAllBytes(Path.Combine(folder, Stations[i], $"{frame:D5}.jpg"), bytes);
                        if (label != null) File.WriteAllBytes(Path.Combine(folder, Stations[i] + "-" + label + ".jpg"), bytes);
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        eye.targetTexture = null;
                    }
                }
                // Alternate the actual weather eye between the collection and road stations for their rain emitters.
                water.ShowStation(frame % (4 * Fps) < 3 * Fps ? 1 : 3);
            }

            private void MeasureCamera()
            {
                using var result = new StreamWriter(Path.Combine(folder, "camera-render-cpu.csv"));
                result.WriteLine("station,iteration,hydrology_renderers,camera_render_wall_ms");
                try
                {
                    eye.targetTexture = target;
                    for (int station = 1; station <= Stations.Length; station++)
                    {
                        water.ShowStation(station);
                        eye.Render();
                        for (int i = 0; i < 12; i++)
                        for (int j = 0; j < 2; j++)
                        {
                            bool enabled = (i + j) % 2 == 0;
                            water.SetWaterVisible(enabled);
                            long started = Stopwatch.GetTimestamp();
                            eye.Render();
                            double duration = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                            result.WriteLine(FormattableString.Invariant($"{Stations[station - 1]},{i},{enabled},{duration:F6}"));
                        }
                    }
                }
                finally
                {
                    water.SetWaterVisible(true);
                    eye.targetTexture = null;
                }
            }

            private void CheckRainWalk()
            {
                if (frame == 48 * Fps)
                {
                    if (water.Tank.Outflow <= 0 || water.Bucket.Outflow <= 0 || water.Pond.Outflow <= 0 ||
                        rain.Rate >= .05f || rain.Wetness < .5f)
                        throw new InvalidOperationException("Rain did not end with residual wetness and drainage.");
                    water.ShowStation(0);
                    water.TestSpeed = 1;
                    rain.Target = RegionResidentialRain.Weather.HeavyRain;
                    eye.GetComponent<RegionParkWalk>().StartWalking();
                }
                encounteredShelter |= rain.CurrentExposure == RegionResidentialRain.Exposure.UnderRoof;
                encounteredRoom |= rain.CurrentExposure == RegionResidentialRain.Exposure.Indoors && rain.DoorClosed;
                if (eye.GetComponent<RegionParkWalk>().Progress < 1f) return;
                if (!encounteredShelter || !encounteredRoom || rain.CurrentExposure != RegionResidentialRain.Exposure.Outdoors ||
                    !rain.HasRainAudio || rain.DropCount < 20)
                    throw new InvalidOperationException("Mission 01 walk or rain audio/particles regressed.");
                File.WriteAllLines(Path.Combine(folder, "play-mode.txt"), new[]
                {
                    $"Unity {Application.unityVersion}; {SystemInfo.graphicsDeviceName}; {SystemInfo.graphicsDeviceType}; Play Mode {Application.isPlaying}",
                    FormattableString.Invariant($"Road bottom {water.PondBottom:F4}; spill {water.PondSpill:F6} m; capacity {water.Pond.Capacity:F4} L"),
                    "Dry start, partial fill, overflow, residual, drain to zero, water balance, carport, closed room, outdoor return: PASS",
                    $"Rain audio clip loaded: {rain.HasRainAudio}"
                });
                End(null);
            }

            private void End(Exception error)
            {
                EditorApplication.update -= Update;
                EditorApplication.UnlockReloadAssemblies();
                Time.captureFramerate = 0;
                csv.Dispose();
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(target);
                Finish(error);
            }
        }
    }
}
