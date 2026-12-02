using System;
using System.Collections.Generic;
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
                    new Vector3(-1.22f, 1.64f, 2.3f), new Vector3(-13f, 16f, 15.25f),
                    new Vector3(-8.55f, 1.35f, 5.05f) },
                new[] { new Vector3(-18.65f, 1.53f, 12.67f), bucket.transform.position + Vector3.up * .20f,
                    new Vector3(0f, 0f, -1.7f), new Vector3(-12.4f, .25f, 10.4f),
                    new Vector3(-7.65f, .14f, 7.05f) });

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

        public static void SurveyResidentialRunoffFromCommandLine()
        {
            try
            {
                GameObject sample = OpenHydrologyForReview();
                string folder = OutputFolder("ResidentialHydrology");
                Directory.CreateDirectory(folder);
                Collider[] ground = sample.transform.Find(Terrain).GetComponentsInChildren<Collider>();
                Collider[] obstacles = sample.GetComponentsInChildren<Collider>()
                    .Where(collider => !collider.isTrigger && !ground.Contains(collider)).ToArray();
                Physics.SyncTransforms();
                Survey("ground-survey.csv", .125f, -240, 16, 0, 416);
                Survey("receiver-survey.csv", .025f, -400, -152, 100, 528);
                Finish(null);

                void Survey(string file, float spacing, int minX, int maxX, int minZ, int maxZ)
                {
                    using var csv = new StreamWriter(Path.Combine(folder, file));
                    csv.WriteLine("x_m,z_m,ground_y_m,ground_collider,obstacle");
                    for (int z = minZ; z <= maxZ; z++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        var ray = new Ray(new Vector3(x * spacing, 12f, z * spacing), Vector3.down);
                        float height = float.NegativeInfinity;
                        string surface = "", obstruction = "";
                        foreach (Collider collider in ground)
                            if (collider.Raycast(ray, out RaycastHit hit, 24f) && hit.point.y > height)
                            {
                                height = hit.point.y;
                                surface = collider.name;
                            }
                        foreach (Collider collider in obstacles)
                            if (collider.Raycast(ray, out RaycastHit hit, 24f) && hit.point.y > height + .002f)
                            {
                                obstruction = collider.name;
                                break;
                            }
                        csv.WriteLine(FormattableString.Invariant($"{ray.origin.x:F3},{ray.origin.z:F3},{height:F6},\"{surface}\",\"{obstruction}\""));
                    }
                }
            }
            catch (Exception error) { Finish(error); }
        }

        private static GameObject OpenHydrologyForReview()
        {
            RegionTerrainViewMenu.UseBuildQuality();
            ShaderUtil.allowAsyncCompilation = false;
            if (!EditorApplication.ExecuteMenuItem(HydrologyMenu))
                throw new InvalidOperationException("The residential hydrology menu did not open the pilot.");
            GameObject sample = GameObject.Find(PreviewRoot);
            if (!sample || !sample.GetComponentInChildren<RegionResidentialHydrology>())
                throw new InvalidOperationException("The residential hydrology pilot is missing its water component.");
            return sample;
        }

        public static void ReviewResidentialHydrologyFromCommandLine() => StartHydrologyReview(false);

        public static void ReviewResidentialRunoffFromCommandLine() => StartHydrologyReview(true);

        private static void StartHydrologyReview(bool runoff)
        {
            try
            {
                OpenHydrologyForReview();
                string folder = OutputFolder("ResidentialHydrology");
                Directory.CreateDirectory(folder);
                SessionState.SetString(HydrologyReviewKey, folder);
                SessionState.SetBool(HydrologyReviewKey + ".runoff", runoff);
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
            bool runoff = SessionState.GetBool(HydrologyReviewKey + ".runoff", false);
            SessionState.EraseBool(HydrologyReviewKey + ".runoff");
            try { new HydrologyReview(folder, runoff).Begin(); }
            catch (Exception error) { Finish(error); }
        }

        private sealed class HydrologyReview
        {
            private const int Fps = 15, Width = 960, Height = 540;
            private static readonly (int second, string label)[] Stills =
            {
                (1, "clear"), (8, "first-puddle"), (17, "partial"), (29, "overflow"), (35, "residual"),
                (40, "draining"), (47, "empty")
            };
            private static readonly string[] Stations = { "tank", "bucket", "road" };
            private static readonly (int second, string label)[] RunoffStills =
            {
                (1, "dry"), (12, "release"), (16, "arrival"), (22, "full"), (24, "residual"), (31, "drying")
            };
            private static readonly (int view, string name)[] RunoffStations =
                { (1, "tap"), (4, "route"), (5, "receiver") };
            private readonly string folder;
            private readonly bool runoff;
            private readonly Camera eye = Camera.main;
            private readonly RegionResidentialRain rain = GameObject.Find(PreviewRoot).GetComponent<RegionResidentialRain>();
            private readonly RegionResidentialHydrology water = GameObject.Find(PreviewRoot).GetComponentInChildren<RegionResidentialHydrology>();
            private readonly Stopwatch watch = Stopwatch.StartNew();
            private RenderTexture target;
            private Texture2D image;
            private StreamWriter csv;
            private int frame, lastFrame = -1;
            private double partialBucket, firstArea, fullArea, residualArea;
            private double peakRunoff, residualRunoff, maxRunoffError;
            private bool encounteredShelter, encounteredRoom;

            public HydrologyReview(string folder, bool runoff)
            {
                this.folder = folder;
                this.runoff = runoff;
            }

            public void Begin()
            {
                foreach (string name in runoff ? RunoffStations.Select(view => view.name) : Stations)
                    Directory.CreateDirectory(Path.Combine(folder, name));
                csv = new StreamWriter(Path.Combine(folder, "water-balance.csv"));
                const string suffix = ",{0}_L,{0}_in_L_s,{0}_out_L_s,{0}_spill_L_s,{0}_total_in_L,{0}_total_out_L,{0}_total_spill_L,{0}_error_L";
                csv.WriteLine("frame,screen_s,water_s,water_speed,rain_mm_h,drain,tank_depth_m,bucket_depth_m,road_water_y_m,road_area_m2" +
                    string.Format(suffix, "tank") + string.Format(suffix, "bucket") + string.Format(suffix, "road") +
                    (runoff ? ",tap_input_L,film_L,receiver_L,arrived_L,infiltrated_L,off_plot_L,runoff_error_L,receiver_y_m,receiver_area_m2" : ""));
                Time.captureFramerate = Fps;
                target = new RenderTexture(runoff ? Width : 720, runoff ? Height : 404, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                target.Create();
                image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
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
                    if (runoff)
                    {
                        CheckRunoff();
                        return;
                    }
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

            private void CheckRunoff()
            {
                ResidentialTapRunoff route = water.TapRunoff ?? throw new InvalidOperationException("No tap runoff route was initialized.");
                maxRunoffError = Math.Max(maxRunoffError, Math.Abs(route.BalanceError));
                if (maxRunoffError > .00001d || Math.Abs(route.Input - water.Tank.Outflow) > .00001d ||
                    new[] { water.Tank, water.Bucket, water.Pond, route.Receiver }.Any(store => Math.Abs(store.BalanceError) > .00001d))
                    throw new InvalidOperationException($"Residential runoff balance error: {route.BalanceError:E8} L.");

                switch (frame)
                {
                    case 1:
                        var points = route.CopyRoute();
                        File.WriteAllLines(Path.Combine(folder, "tap-route.csv"), new[] { "x_m,y_m,z_m" }.Concat(points.Select(point =>
                            FormattableString.Invariant($"{point.x:F6},{point.y:F6},{point.z:F6}"))));
                        CheckRouteAgainstProps(points);
                        break;
                    case 2 * Fps:
                        if (route.Input != 0 || route.Area != 0 || water.Tank.Litres != 0)
                            throw new InvalidOperationException("The plot must start dry.");
                        water.TestSpeed = 120;
                        rain.Target = RegionResidentialRain.Weather.HeavyRain;
                        break;
                    case 56: rain.Target = RegionResidentialRain.Weather.AfterRain; break;
                    case 10 * Fps: water.TestSpeed = 1; break;
                    case 11 * Fps:
                        if (rain.Rate >= .05f || water.Tank.Litres <= route.Receiver.Capacity)
                            throw new InvalidOperationException($"Runoff requires a prefilled tank and expired rain. Tank {water.Tank.Litres:F2} L; rain {rain.Rate:F4} mm/h.");
                        water.Draining = true;
                        water.TestSpeed = 12;
                        break;
                    case 12 * Fps:
                        if (route.StoredFilm <= 0 || route.Area != 0)
                            throw new InvalidOperationException("The route must hold water before the first visible ponding.");
                        break;
                    case 17 * Fps:
                        if (route.Area <= 0 || route.Receiver.Input <= 0)
                            throw new InvalidOperationException("Tap discharge did not reach the receiving depression.");
                        water.TestSpeed = 60;
                        break;
                    case 22 * Fps:
                        peakRunoff = route.Receiver.Litres;
                        if (Math.Abs(peakRunoff - route.Receiver.Capacity) > .00001d || route.Exported <= 0)
                            throw new InvalidOperationException($"Plot pool did not reach spill level. Retained {peakRunoff:F3} / {route.Receiver.Capacity:F3} L; outside {route.Exported:F3} L.");
                        water.Draining = false;
                        water.TestSpeed = 12;
                        break;
                    case 24 * Fps:
                        residualRunoff = route.Receiver.Litres;
                        if (residualRunoff <= 0 || route.Area <= 0 || water.Tank.OutflowRate != 0)
                            throw new InvalidOperationException("The receiving depression must remain visible after closing the tap.");
                        water.TestSpeed = 60;
                        break;
                    case 27 * Fps: water.TestSpeed = 1200; break;
                    case 32 * Fps:
                        if (route.Receiver.Litres > .001d || route.StoredFilm > .001d || route.Infiltrated <= 0)
                            throw new InvalidOperationException("The runoff must recede after closing the tap.");
                        break;
                }

                RecordWater();
                if (frame < 33 * Fps)
                {
                    string label = RunoffStills.FirstOrDefault(still => still.second * Fps == frame).label;
                    foreach (var view in RunoffStations) Capture(view.view, view.name, label);
                    return;
                }
                File.WriteAllLines(Path.Combine(folder, "play-mode.txt"), new[]
                {
                    $"Unity {Application.unityVersion}; {SystemInfo.graphicsDeviceName}; {SystemInfo.graphicsDeviceType}; Play Mode {Application.isPlaying}",
                    FormattableString.Invariant($"Tap landing {route.Landing:F5}; route {route.Length:F4} m; maximum sampled rise {route.MaxRise:F6} m"),
                    FormattableString.Invariant($"Plot bottom {route.Bottom:F5}; spill {route.Spill:F6} m; peak {peakRunoff:F6} L; residual {residualRunoff:F6} L"),
                    FormattableString.Invariant($"Tap {route.Input:F8} L; arrived {route.Receiver.Input:F8} L; infiltrated {route.Infiltrated:F8} L; off plot {route.Exported:F8} L; maximum balance error {maxRunoffError:E8} L"),
                    "Dry start, separation from rainfall, delayed arrival, receiving depression, spill, residual water and recession: PASS"
                });
                End(null);
            }

            private void CheckRouteAgainstProps(Vector3[] points)
            {
                Transform sample = GameObject.Find(PreviewRoot).transform;
                Transform tank = water.transform.Find("Rainwater tank");
                IEnumerable<Transform> fence = sample.Find("cluster").Cast<Transform>().Where(part =>
                    part.name.StartsWith("Front boundary ", StringComparison.Ordinal) && part.position.z > 5f && part.position.z < 16f);
                var colliders = new List<(MeshCollider collider, string part, bool tank)>();
                try
                {
                    foreach (Transform part in fence.Append(tank))
                    foreach (Renderer renderer in part.GetComponent<LODGroup>().GetLODs()[0].renderers)
                    {
                        if (!renderer.TryGetComponent(out MeshFilter filter) || !filter.sharedMesh) continue;
                        MeshCollider collider = renderer.gameObject.AddComponent<MeshCollider>();
                        colliders.Add((collider, part.name, part == tank));
                        collider.sharedMesh = filter.sharedMesh;
                    }
                    if (!colliders.Any(item => item.tank) || !colliders.Any(item => !item.tank))
                        throw new InvalidOperationException("The tank slab or fence meshes were missing from the runoff obstruction check.");
                    Physics.SyncTransforms();
                    for (int i = 0; i < points.Length; i++)
                    {
                        Vector3 point = points[i];
                        Vector3 tangent = points[Math.Min(i + 1, points.Length - 1)] - points[Math.Max(0, i - 1)];
                        Vector3 side = Vector3.Cross(Vector3.up, tangent).normalized * .095f;
                        foreach (var (collider, part, isTank) in colliders)
                        for (int edge = -1; edge <= 1; edge++)
                        {
                            float height = isTank ? .20f : 2f;
                            var ray = new Ray(point + edge * side + Vector3.up * height, Vector3.down);
                            // The falling jet is checked on its centreline. Its ground film widens downhill.
                            if (i == 0 && edge != 0 && isTank) continue;
                            if (collider.Raycast(ray, out RaycastHit _, height - .002f))
                                throw new InvalidOperationException($"The tap runoff crosses {part} at {point:F4}.");
                        }
                    }
                    File.WriteAllLines(Path.Combine(folder, "route-obstructions.txt"), new[]
                    {
                        $"Centre and sides of {points.Length} terrain samples checked against {colliders.Count} LOD0 tank and fence mesh colliders.",
                        "Tank slab and fence at the Z = 11 m opening: clear. Temporary survey colliders removed."
                    });
                }
                finally
                {
                    foreach (var item in colliders) UnityEngine.Object.DestroyImmediate(item.collider);
                }
            }

            private void RecordWater()
            {
                csv.Write(FormattableString.Invariant($"{frame},{frame / (float)Fps:F3},{water.ElapsedSeconds:F3},{water.TestSpeed},{rain.Rate:F5},{water.Draining},{water.TankWaterDepth:F6},{water.BucketWaterDepth:F6},{water.PondElevation:F6},{water.PondArea:F6}"));
                foreach (var store in new[] { water.Tank, water.Bucket, water.Pond })
                    csv.Write(FormattableString.Invariant($",{store.Litres:F8},{store.InflowRate:F8},{store.OutflowRate:F8},{store.OverflowRate:F8},{store.Input:F8},{store.Outflow:F8},{store.Overflow:F8},{store.BalanceError:E8}"));
                if (runoff)
                {
                    ResidentialTapRunoff route = water.TapRunoff;
                    csv.Write(FormattableString.Invariant($",{route.Input:F8},{route.StoredFilm:F8},{route.Receiver.Litres:F8},{route.Receiver.Input:F8},{route.Infiltrated:F8},{route.Exported:F8},{route.BalanceError:E8},{route.WaterY:F6},{route.Area:F6}"));
                }
                csv.WriteLine();
            }

            private void CaptureStations()
            {
                string label = Stills.FirstOrDefault(still => still.second * Fps == frame).label;
                for (int i = 0; i < Stations.Length; i++)
                    Capture(i + 1, Stations[i], label);
                // Alternate the actual weather eye between the collection and road stations for their rain emitters.
                water.ShowStation(frame % (4 * Fps) < 3 * Fps ? 1 : 3);
            }

            private void Capture(int view, string name, string label)
            {
                water.ShowStation(view);
                RenderTexture previous = RenderTexture.active;
                try
                {
                    eye.targetTexture = target;
                    eye.Render();
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                    byte[] bytes = image.EncodeToJPG(92);
                    File.WriteAllBytes(Path.Combine(folder, name, $"{frame:D5}.jpg"), bytes);
                    if (label != null) File.WriteAllBytes(Path.Combine(folder, name + "-" + label + ".jpg"), bytes);
                }
                finally
                {
                    RenderTexture.active = previous;
                    eye.targetTexture = null;
                }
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
