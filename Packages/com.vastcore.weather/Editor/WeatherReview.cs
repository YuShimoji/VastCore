using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Vastcore.Weather.Editor
{
    public static class WeatherReview
    {
        private const string EnvironmentMenu = "Vastcore/Weather/Open Environment Sample";
        private const string PlayOutput = "Vastcore.Weather.ValleyPlayOutput";
        private const string PlayDeadline = "Vastcore.Weather.ValleyPlayDeadline";
        private const string PlayExitCode = "Vastcore.Weather.ValleyPlayExitCode";

        [MenuItem(EnvironmentMenu)]
        public static void OpenEnvironmentSample()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            WeatherEnvironmentSample sample = CreateScene();
            Selection.activeGameObject = sample.gameObject;
            SceneView view = SceneView.lastActiveSceneView;
            if (view)
                view.AlignViewToObject(sample.transform);
        }

        [MenuItem("Vastcore/Weather/Open Cumulonimbus Sample")]
        public static void OpenCumulonimbusSample()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            WeatherEnvironmentSample sample = CreateScene();
            sample.Open(WeatherSampleSite.CumulonimbusAcrossSea, 17);
            Selection.activeGameObject = sample.gameObject;
            SceneView view = SceneView.lastActiveSceneView;
            if (view)
                view.AlignViewToObject(sample.transform);
        }

        [MenuItem("Vastcore/Weather/Save Current Preset")]
        public static void SaveCurrentPreset()
        {
            var sample = UnityEngine.Object.FindFirstObjectByType<WeatherEnvironmentSample>();
            if (!sample)
                return;
            string path = EditorUtility.SaveFilePanelInProject("Save Weather Preset", sample.Site.ToString(), "asset",
                "Choose a folder for the editable weather preset.");
            if (string.IsNullOrEmpty(path))
                return;

            WeatherPreset profile = WeatherSamplePresets.Create(sample.Site);
            profile.hideFlags = HideFlags.None;
            AssetDatabase.CreateAsset(profile, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = profile;
        }

        [MenuItem("Vastcore/Weather/Save Current Preset", true)]
        private static bool CanSaveCurrentPreset() =>
            !EditorApplication.isPlaying && UnityEngine.Object.FindFirstObjectByType<WeatherEnvironmentSample>();

        private static WeatherEnvironmentSample CreateScene(bool detailedStreet = true, bool detailedValley = true)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var viewer = new GameObject("Weather Environment Sample", typeof(Camera), typeof(Skybox));
            viewer.SetActive(false);
            viewer.tag = "MainCamera";
            viewer.GetComponent<Camera>().GetUniversalAdditionalCameraData().requiresDepthTexture = true;
            var sample = viewer.AddComponent<WeatherEnvironmentSample>();
            if (detailedStreet)
                sample.SetStreetAssets(LoadStreetAssets());
            if (detailedValley)
                sample.SetValleyAssets(LoadValleyAssets());
            viewer.SetActive(true);
            return sample;
        }

        private static WeatherStreetAssets LoadStreetAssets()
        {
            const string maps = "Assets/Resources/MapGenerator/Textures/";
            const string prefabs = "Assets/Art/ModernCity/Prefabs/";
            Texture2D Map(string set, string kind)
            {
                string name = set + "_1K-JPG";
                return AssetDatabase.LoadAssetAtPath<Texture2D>(maps + name + "/" + name + "_" + kind + ".jpg");
            }
            GameObject Prefab(string name) => AssetDatabase.LoadAssetAtPath<GameObject>(prefabs + name + ".prefab");
            return new WeatherStreetAssets
            {
                AsphaltColor = Map("Asphalt010", "Color"),
                AsphaltNormal = Map("Asphalt010", "NormalGL"),
                AsphaltRoughness = Map("Asphalt010", "Roughness"),
                PavingColor = Map("PavingStones073", "Color"),
                PavingNormal = Map("PavingStones073", "NormalGL"),
                PavingRoughness = Map("PavingStones073", "Roughness"),
                CornerCafe = Prefab("Assembled/Corner cafe"),
                BrickShops = Prefab("Assembled/Brick shops"),
                CornerOffices = Prefab("Assembled/Corner offices"),
                Drain = Prefab("Props/Storm drain"),
                StreetLamp = Prefab("Props/Street lamp")
            };
        }

        private static WeatherValleyAssets LoadValleyAssets()
        {
            const string forest = "Assets/Resources/RegionMap3D/Woodland/forest_floor_";
            const string granite = "Assets/Art/Textures/NAT/mossy_granite_outcrop/mossy_granite_outcrop_";
            Texture2D Map(string set, string channel) => AssetDatabase.LoadAssetAtPath<Texture2D>(set + channel + "_1k.jpg");
            return new WeatherValleyAssets
            {
                ForestColor = Map(forest, "diff"),
                ForestNormal = Map(forest, "nor_gl"),
                ForestRoughness = Map(forest, "rough"),
                RockColor = Map(granite, "diff"),
                RockNormal = Map(granite, "nor_gl"),
                RockRoughness = Map(granite, "rough")
            };
        }

        public static void CaptureStreetComparisonFromCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            string output = Argument(args, "-weatherOut");
            if (string.IsNullOrWhiteSpace(output))
                throw new ArgumentException("Specify -weatherOut with the street comparison directory.");
            bool draft = Array.IndexOf(args, "-weatherDraft") >= 0;
            int width = draft ? 1088 : 1600;
            int height = draft ? 612 : 900;
            RequireShaders();
            Directory.CreateDirectory(output);

            var report = new StringBuilder();
            report.AppendLine(Application.unityVersion + " / " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);
            report.AppendLine(width + " x " + height + " / median of seven camera renders with synchronous pixel readback, ms");
            var poses = new StringBuilder().AppendLine("Version\tView\tPosition\tRotation\tVertical FOV\tNear\tFar");
            foreach (bool detailed in new[] { false, true })
            {
                string look = detailed ? "after" : "before";
                string folder = Path.Combine(output, look);
                Directory.CreateDirectory(folder);
                WeatherEnvironmentSample sample = CreateScene(detailed, false);
                if (sample.HasDetailedStreet != detailed)
                    throw new InvalidOperationException("The detailed sample requires the Modern City prefabs and both pavement material sets.");
                sample.ShowControls = false;
                var timer = Stopwatch.StartNew();
                sample.Open(WeatherSampleSite.StreetThunderstorm, 17);
                timer.Stop();
                report.AppendLine(look + " setup=" + Format(timer.Elapsed.TotalMilliseconds) + " ms");
                report.AppendLine("View\tClear\tRain\tPassed\tRain with reflection disabled\tRain with reflection cached");
                bool reflect = true;
                bool forceRefresh = true;
                using var frame = new Capture(sample.SampleCamera, width, height,
                    () => sample.PrepareStreetReflection(reflect, forceRefresh));
                foreach (int view in new[] { 2, 0, 1 })
                {
                    var camera = sample.SampleCamera;
                    sample.PlaceView(view);
                    poses.AppendLine(string.Join("\t", look, view.ToString(CultureInfo.InvariantCulture),
                        camera.transform.position.ToString("F5"), camera.transform.rotation.ToString("F6"),
                        Format(camera.fieldOfView), Format(camera.nearClipPlane), Format(camera.farClipPlane)));
                    report.Append(view);
                    foreach (string phase in new[] { "clear", "rain", "passed" })
                    {
                        sample.SetFrame(phase == "passed" ? 77f : 42f, phase == "clear");
                        frame.Save(Path.Combine(folder, $"view{view}-{phase}.png"));
                        if (detailed && view == 2 && phase != "clear" && !sample.HasPuddleReflection)
                            throw new InvalidOperationException("The low camera did not receive a puddle reflection.");
                        report.Append('\t').Append(draft ? "-" : Format(frame.MedianRenderMilliseconds()));
                    }
                    if (detailed && view == 2)
                    {
                        reflect = false;
                        sample.SetFrame(42f, false);
                        frame.Save(Path.Combine(folder, "view2-rain-sky-only.png"));
                        report.Append('\t').Append(draft ? "-" : Format(frame.MedianRenderMilliseconds()));
                        reflect = true;
                        if (!draft)
                        {
                            forceRefresh = false;
                            report.Append('\t').Append(Format(frame.MedianRenderMilliseconds()));
                            forceRefresh = true;
                        }
                        WeatherRainCell rain = sample.Field.Preset.Rain;
                        float extinction = rain.CurtainExtinctionPerKilometer;
                        rain.CurtainExtinctionPerKilometer = 0f;
                        sample.SetFrame(42f, false);
                        frame.Save(Path.Combine(folder, "view2-rain-no-curtain.png"));
                        rain.CurtainExtinctionPerKilometer = extinction;
                        sample.SetFrame(42f, true);
                        CaptureForm(frame, Path.Combine(folder, "view2-form.png"));
                    }
                    report.AppendLine();
                }
            }
            File.WriteAllText(Path.Combine(output, "camera-poses.tsv"), poses.ToString());
            File.WriteAllText(Path.Combine(output, "capture-timing.tsv"), report.ToString());
        }

        public static void CaptureValleyComparisonFromCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            string output = Argument(args, "-weatherOut");
            if (string.IsNullOrWhiteSpace(output))
                throw new ArgumentException("Specify -weatherOut with the valley comparison directory.");
            bool refinement = Array.IndexOf(args, "-weatherRefinement") >= 0;
            RequireShaders();
            Directory.CreateDirectory(output);
            var performance = new StringBuilder()
                .AppendLine(Application.unityVersion + " / " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName)
                .AppendLine("1600 x 900 / median of seven camera renders with synchronous pixel readback, ms")
                .AppendLine("Version\tView\tSetup\tClear\tFog");
            var poses = new StringBuilder().AppendLine("Version\tView\tPosition\tRotation\tVertical FOV\tNear\tFar");
            var sections = new StringBuilder().AppendLine("Version\tSection Z (m)\tX (m)\tElevation (m)");
            var landmarks = new StringBuilder().AppendLine("Nominal Z offset (m)\tDistance (m)\tCrown pixel X\tCrown pixel Y\tTrunk pixel X\tTrunk pixel Y");
            var groveGeometry = new StringBuilder().AppendLine("Version\tVertices\tTriangles");
            var baselineCameras = new string[3];
            string[] versions = refinement ? new[] { "before", "after", "reduced-grove" } : new[] { "before", "after" };
            foreach (string version in versions)
            {
                bool before = version == "before";
                bool reduced = version == "reduced-grove";
                bool legacy = before && !refinement;
                string folder = Path.Combine(output, version);
                Directory.CreateDirectory(folder);
                WeatherEnvironmentSample sample = CreateScene(false, !legacy);
                sample.UseLegacyValley = legacy;
                if (refinement)
                    sample.ValleyFinish = before ? WeatherValleyFinish.Previous :
                        reduced ? WeatherValleyFinish.ReducedGrove : WeatherValleyFinish.Current;
                sample.ShowControls = false;
                var clock = Stopwatch.StartNew();
                sample.Open(WeatherSampleSite.MountainValleyFog, 17);
                clock.Stop();
                if (sample.HasDetailedValley == legacy)
                    throw new InvalidOperationException("The valley comparison did not open the requested terrain.");
                Camera camera = sample.SampleCamera;
                using var frame = new Capture(camera, 1600, 900, null);
                if (refinement && !before)
                {
                    Mesh grove = GameObject.Find(WeatherValleyScene.GroveName).GetComponent<MeshFilter>().sharedMesh;
                    groveGeometry.AppendLine(version + "\t" + grove.vertexCount + "\t" + (grove.GetIndexCount(0) / 3));
                }
                for (int view = 0; view < (reduced ? 1 : 3); view++)
                {
                    sample.PlaceView(view);
                    string cameraState = string.Join("\t", view.ToString(CultureInfo.InvariantCulture),
                        camera.transform.position.ToString("F5"), camera.transform.rotation.ToString("F6"),
                        Format(camera.fieldOfView), Format(camera.nearClipPlane), Format(camera.farClipPlane));
                    if (before)
                        baselineCameras[view] = cameraState;
                    else if (baselineCameras[view] != cameraState)
                        throw new InvalidOperationException("The valley comparison cameras differ for view " + view + ".");
                    poses.AppendLine(version + "\t" + cameraState);
                    sample.SetFrame(sample.FeaturedTime, true);
                    frame.Save(Path.Combine(folder, $"view{view}-clear.png"));
                    double clearTime = frame.MedianRenderMilliseconds();
                    CaptureForm(frame, Path.Combine(folder, $"view{view}-form.png"));
                    if (refinement && !before && !reduced && view == 0)
                    {
                        MeshRenderer rock = GameObject.Find(WeatherValleyScene.BedrockName).GetComponent<MeshRenderer>();
                        rock.enabled = false;
                        frame.Save(Path.Combine(folder, "view0-no-bedrock.png"));
                        rock.enabled = true;
                    }
                    sample.SetFrame(sample.FeaturedTime, false);
                    Material mist = refinement
                        ? GameObject.Find("Weather Volume 1").GetComponent<MeshRenderer>().sharedMaterial : null;
                    if (mist && before)
                        mist.SetFloat("_ValleyFilaments", 0f);
                    frame.Save(Path.Combine(folder, $"view{view}-fog.png"));
                    if (!before && view == 1)
                    {
                        foreach (int offset in new[] { 28, 96, 220, 420, 690 })
                        {
                            MeshRenderer marker = GameObject.Find("Valley landmark " + offset).GetComponent<MeshRenderer>();
                            Bounds bound = marker.bounds;
                            Vector3 center = bound.center;
                            Vector3 crown = camera.WorldToViewportPoint(new Vector3(center.x, bound.min.y + bound.size.y * 0.73f, center.z));
                            Vector3 trunk = camera.WorldToViewportPoint(new Vector3(center.x, bound.min.y + bound.size.y * 0.19f, center.z));
                            landmarks.AppendLine(string.Join("\t", offset.ToString(CultureInfo.InvariantCulture),
                                Format(Vector3.Distance(camera.transform.position, center)),
                                Format(crown.x * 1600f), Format((1f - crown.y) * 900f),
                                Format(trunk.x * 1600f), Format((1f - trunk.y) * 900f)));
                        }
                    }
                    double fogTime = frame.MedianRenderMilliseconds();
                    if (mist && !before && !reduced && view == 0)
                    {
                        mist.SetFloat("_ValleyFilaments", 0f);
                        frame.Save(Path.Combine(folder, "view0-no-filaments.png"));
                        mist.SetFloat("_ValleyFilaments", 1f);
                        sample.SetFrame(36f, false);
                        frame.Save(Path.Combine(folder, "view0-fog-36s.png"));
                    }
                    performance.AppendLine(string.Join("\t", version, view.ToString(CultureInfo.InvariantCulture),
                        Format(clock.Elapsed.TotalMilliseconds), Format(clearTime), Format(fogTime)));
                }
                if (reduced)
                    continue;
                foreach (int north in new[] { 3160, 5200, 7900 })
                for (int east = -7000; east <= 7000; east += 100)
                    sections.AppendLine(string.Join("\t", version, north.ToString(CultureInfo.InvariantCulture),
                        east.ToString(CultureInfo.InvariantCulture), Format(sample.ValleyElevationAt(east, north))));
            }
            File.WriteAllText(Path.Combine(output, "camera-poses.tsv"), poses.ToString());
            File.WriteAllText(Path.Combine(output, "elevation-sections.tsv"), sections.ToString());
            File.WriteAllText(Path.Combine(output, "landmarks.tsv"), landmarks.ToString());
            File.WriteAllText(Path.Combine(output, "capture-timing.tsv"), performance.ToString());
            if (refinement)
                File.WriteAllText(Path.Combine(output, "grove-geometry.tsv"), groveGeometry.ToString());
        }

        public static void VerifyValleyPlayFromCommandLine()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Run this test in a batch Editor without -quit.");
            string output = Argument(Environment.GetCommandLineArgs(), "-weatherOut");
            if (string.IsNullOrWhiteSpace(output))
                throw new ArgumentException("Specify -weatherOut for the Play checks.");
            RequireShaders();
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(output);
            if (!EditorApplication.ExecuteMenuItem(EnvironmentMenu) ||
                !UnityEngine.Object.FindFirstObjectByType<WeatherEnvironmentSample>())
                throw new InvalidOperationException("The registered menu did not open the weather sample.");

            SessionState.SetString(PlayOutput, output);
            SessionState.SetFloat(PlayDeadline, (float)EditorApplication.timeSinceStartup + 120f);
            SessionState.SetInt(PlayExitCode, -1);
            ResumeValleyPlay();
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        private static void ResumeValleyPlay()
        {
            if (!Application.isBatchMode || string.IsNullOrEmpty(SessionState.GetString(PlayOutput, "")))
                return;
            EditorApplication.update -= CheckValleyInPlay;
            EditorApplication.update += CheckValleyInPlay;
        }

        private static void CheckValleyInPlay()
        {
            try
            {
                int exitCode = SessionState.GetInt(PlayExitCode, -1);
                if (exitCode >= 0)
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode)
                        FinishValleyCheck(exitCode);
                    return;
                }
                if (EditorApplication.timeSinceStartup >= SessionState.GetFloat(PlayDeadline, 0f))
                    throw new TimeoutException("The weather sample did not reach a rendered Play frame.");
                if (!EditorApplication.isPlaying || Time.frameCount < 2)
                    return;
                EditorApplication.update -= CheckValleyInPlay;
                WeatherEnvironmentSample sample = UnityEngine.Object.FindFirstObjectByType<WeatherEnvironmentSample>();
                if (!sample || sample.Site != WeatherSampleSite.StreetThunderstorm)
                    throw new InvalidOperationException("The registered menu did not keep the street sample through Play startup.");

                string output = SessionState.GetString(PlayOutput, "");
                var result = new StringBuilder().AppendLine(EnvironmentMenu)
                    .AppendLine("Play frame " + Time.frameCount + " / " + Application.unityVersion + " / " + SystemInfo.graphicsDeviceType);
                CheckStreet(sample);
                using (var frame = new Capture(sample.SampleCamera, 1600, 900, () => sample.PrepareStreetReflection()))
                {
                    sample.SetFrame(42f, false);
                    frame.Save(Path.Combine(output, "street-rain.png"));
                    sample.SetFrame(77f, false);
                    frame.Save(Path.Combine(output, "street-after-rain.png"));
                    string streetLook = sample.HasDetailedStreet ? "detailed street" : "package fallback";
                    result.AppendLine($"Street thunderstorm ({streetLook}): localized rain at 42 s, standing water at 77 s.");

                    foreach (WeatherValleyFinish finish in new[] { WeatherValleyFinish.Previous, WeatherValleyFinish.Current })
                    {
                        string version = finish == WeatherValleyFinish.Previous ? "before" : "after";
                        sample.ValleyFinish = finish;
                        sample.Open(WeatherSampleSite.MountainValleyFog, 17);
                        if (!sample.HasDetailedValley || sample.Field.Preset.Volumes.Length != 1 ||
                            sample.Field.Preset.Volumes[0].Shape != WeatherShape.StratifiedFog)
                            throw new InvalidOperationException("The sample did not open the stratified valley fog.");
                        if (finish == WeatherValleyFinish.Previous)
                            GameObject.Find("Weather Volume 1").GetComponent<MeshRenderer>().sharedMaterial.SetFloat("_ValleyFilaments", 0f);
                        for (int view = 0; view < 3; view++)
                        {
                            sample.PlaceView(view);
                            frame.Save(Path.Combine(output, $"{version}-view{view}-fog.png"));
                        }
                        sample.PlaceView(1);
                        sample.SetFrame(12f, true);
                        if (sample.Field.Preset.Volumes.Length != 0)
                            throw new InvalidOperationException("The clear comparison still has a fog volume.");
                        frame.Save(Path.Combine(output, $"{version}-view1-clear.png"));
                        result.AppendLine($"{version}: valley views 1, 2, 3; view 2 clear; seed 17; 12 s.");
                    }

                    sample.Open(WeatherSampleSite.CumulonimbusAcrossSea, 17);
                    if (Array.Find(sample.Field.Preset.Volumes, volume => volume.Shape == WeatherShape.Tower || volume.Shape == WeatherShape.CumulonimbusSuper) == null)
                        throw new InvalidOperationException("The sea storm lost its convective tower.");
                    frame.Save(Path.Combine(output, "sea-storm.png"));
                    sample.Open(WeatherSampleSite.MountainValleyFog, 17);
                    sample.SetFrame(36f, false);
                    frame.Save(Path.Combine(output, "after-view0-36s-return.png"));
                    result.AppendLine("Sea storm: tower present; switched back to valley fog and rendered at 36 s.");
                }
                File.WriteAllText(Path.Combine(output, "play-checks.txt"), result.ToString());
                FinishValleyCheck(0);
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogException(exception);
                FinishValleyCheck(1);
            }
        }

        private static void FinishValleyCheck(int exitCode)
        {
            EditorApplication.update -= CheckValleyInPlay;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                SessionState.SetInt(PlayExitCode, exitCode);
                ResumeValleyPlay();
                EditorApplication.isPlaying = false;
                return;
            }
            SessionState.EraseString(PlayOutput);
            EditorApplication.Exit(exitCode);
        }

        private static void CaptureForm(Capture frame, string path)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var renderers = System.Array.FindAll(Resources.FindObjectsOfTypeAll<MeshRenderer>(),
                renderer => renderer.gameObject.scene == scene && renderer.gameObject.activeInHierarchy);
            var originals = new Material[renderers.Length][];
            var clay = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            clay.SetColor("_BaseColor", new Color(0.65f, 0.65f, 0.65f));
            clay.SetFloat("_Smoothness", 0.08f);
            try
            {
                for (int index = 0; index < renderers.Length; index++)
                {
                    MeshRenderer renderer = renderers[index];
                    Material[] slots = renderer.sharedMaterials;
                    originals[index] = slots;
                    var substitute = new Material[slots.Length];
                    Array.Fill(substitute, clay);
                    renderer.sharedMaterials = substitute;
                }
                frame.Save(path);
            }
            finally
            {
                for (int index = 0; index < renderers.Length; index++)
                {
                    if (originals[index] != null)
                        renderers[index].sharedMaterials = originals[index];
                }
                UnityEngine.Object.DestroyImmediate(clay);
            }
        }

        public static void CaptureFromCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            string output = Argument(args, "-weatherOut");
            if (string.IsNullOrWhiteSpace(output))
                throw new ArgumentException("Specify -weatherOut with the capture directory.");
            Directory.CreateDirectory(output);
            bool draft = Array.IndexOf(args, "-weatherDraft") >= 0;
            string filter = Argument(args, "-weatherSite");
            string seedValue = Argument(args, "-weatherSeed");
            int seed = seedValue == null ? 17 : int.Parse(seedValue, CultureInfo.InvariantCulture);
            var sample = CreateScene();
            sample.ShowControls = false;
            RequireShaders();

            int width = draft ? 1088 : 1600;
            int height = draft ? 612 : 900;
            var report = new StringBuilder();
            report.AppendLine(SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);
            report.AppendLine(width + " x " + height + " / median milliseconds for Camera.Render plus synchronous pixel readback");
            report.AppendLine("Preset\tSetup ms\tClear render ms\tWeather render ms");
            int captured = 0;
            using (var frame = new Capture(sample.SampleCamera, width, height, () => sample.PrepareStreetReflection()))
            {
                foreach (WeatherSampleSite site in Enum.GetValues(typeof(WeatherSampleSite)))
                {
                    if (filter != null && !site.ToString().Equals(filter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    captured++;
                    var watch = Stopwatch.StartNew();
                    sample.Open(site, seed);
                    watch.Stop();
                    double setup = watch.Elapsed.TotalMilliseconds;
                    string stem = Path.Combine(output, site.ToString());
                    if (site == WeatherSampleSite.StreetThunderstorm)
                        CheckStreet(sample);

                    sample.SetFrame(sample.FeaturedTime, true);
                    frame.Save(stem + "-clear.png");
                    double baseline = draft ? 0 : frame.MedianRenderMilliseconds();
                    sample.SetFrame(sample.FeaturedTime, false);
                    frame.Save(stem + "-weather.png");
                    double withWeather = draft ? 0 : frame.MedianRenderMilliseconds();
                    sample.PlaceView(1);
                    frame.Save(stem + "-alternate.png");
                    sample.PlaceView(2);
                    frame.Save(stem + "-detail.png");
                    if (site == WeatherSampleSite.StreetThunderstorm)
                    {
                        sample.SetFrame(17f, false);
                        frame.Save(stem + "-arriving.png");
                        sample.SetFrame(77f, false);
                        frame.Save(stem + "-passed.png");
                        sample.PlaceView(1);
                        sample.SetFrame(40.31f, false);
                        frame.Save(stem + "-lightning.png");
                    }
                    if (site == WeatherSampleSite.MorningGlory || site == WeatherSampleSite.GreatPlainsSupercell ||
                        site == WeatherSampleSite.RidgeCloudBands || site == WeatherSampleSite.CumulonimbusAcrossSea ||
                        site == WeatherSampleSite.CumulonimbusBeyondRidge)
                    {
                        sample.PlaceView(0);
                        sample.SetFrame(104f, false);
                        frame.Save(stem + "-later.png");
                    }

                    report.AppendLine(string.Join("\t", site.ToString(), Format(setup),
                        draft ? "-" : Format(baseline), draft ? "-" : Format(withWeather)));
                }
            }
            if (captured == 0)
                throw new ArgumentException("Unknown weather sample: " + filter);
            File.WriteAllText(Path.Combine(output, "capture-timing.tsv"), report.ToString());
        }

        public static void CaptureCumulonimbusComparisonFromCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            string output = Argument(args, "-weatherOut");
            if (string.IsNullOrWhiteSpace(output))
                throw new ArgumentException("Specify -weatherOut with the cumulonimbus comparison directory.");
            Directory.CreateDirectory(output);
            RequireShaders();

            var sample = CreateScene(false, false);
            sample.ShowControls = false;
            const int width = 1600;
            const int height = 900;
            var report = new StringBuilder();
            report.AppendLine(Application.unityVersion + " / " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);
            report.AppendLine(width + " x " + height + " / median milliseconds for Camera.Render plus synchronous pixel readback");
            report.AppendLine("Preset\tSetup ms\tClear render ms\tWeather render ms");

            WeatherSampleSite[] sites =
            {
                WeatherSampleSite.CumulonimbusAcrossSea,
                WeatherSampleSite.CumulonimbusBeyondRidge,
                WeatherSampleSite.GreatPlainsSupercell,
                WeatherSampleSite.MorningGlory,
                WeatherSampleSite.RidgeCloudBands
            };

            using (var frame = new Capture(sample.SampleCamera, width, height, null))
            {
                foreach (WeatherSampleSite site in sites)
                {
                    var watch = Stopwatch.StartNew();
                    sample.Open(site, 17);
                    watch.Stop();
                    double setup = watch.Elapsed.TotalMilliseconds;
                    string stem = Path.Combine(output, site.ToString());

                    sample.SetFrame(sample.FeaturedTime, true);
                    frame.Save(stem + "-clear.png");
                    double baseline = frame.MedianRenderMilliseconds();

                    sample.SetFrame(sample.FeaturedTime, false);
                    frame.Save(stem + "-weather.png");
                    double withWeather = frame.MedianRenderMilliseconds();

                    sample.PlaceView(1);
                    frame.Save(stem + "-alternate.png");
                    sample.PlaceView(2);
                    frame.Save(stem + "-detail.png");

                    if (site == WeatherSampleSite.CumulonimbusAcrossSea)
                    {
                        sample.PlaceView(0);
                        float[] motionTimes = { 0f, 12f, 24f, 36f, 48f, 60f, 72f };
                        foreach (float t in motionTimes)
                        {
                            sample.SetFrame(t, false);
                            frame.Save(Path.Combine(output, $"motion-{t:00}s.png"));
                        }

                        sample.SetFrame(12f, false);
                        sample.SetSunOverride(30f, 112f, WeatherSamplePresets.Tone(0x1F569E), WeatherSamplePresets.Tone(0x92B5D1), WeatherSamplePresets.Tone(0xFFF0D4));
                        frame.Save(Path.Combine(output, "sun-day34.png"));

                        sample.SetSunOverride(58f, 95f, WeatherSamplePresets.Tone(0x1B529C), WeatherSamplePresets.Tone(0x98BDDA), WeatherSamplePresets.Tone(0xFFF9EC));
                        frame.Save(Path.Combine(output, "sun-noon.png"));

                        sample.SetSunOverride(10f, 118f, WeatherSamplePresets.Tone(0x1E3A63), WeatherSamplePresets.Tone(0xC98D6A), WeatherSamplePresets.Tone(0xFFB478));
                        frame.Save(Path.Combine(output, "sun-golden.png"));

                        sample.SetSunOverride(16f, 195f, WeatherSamplePresets.Tone(0x193D6B), WeatherSamplePresets.Tone(0x92AFC7), WeatherSamplePresets.Tone(0xFFE0B4));
                        frame.Save(Path.Combine(output, "sun-backlit.png"));
                    }

                    report.AppendLine(string.Join("\t", site.ToString(), Format(setup), Format(baseline), Format(withWeather)));
                }
            }

            File.WriteAllText(Path.Combine(output, "capture-timing.tsv"), report.ToString());
        }

        private static void RequireShaders()
        {
            foreach (string resource in new[] { "Volume", "Precipitation", "Puddle", "SampleSurface", "SampleSky", "StreetPaving" })
            {
                Shader shader = Resources.Load<Shader>("VastcoreWeather/" + resource);
                if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("Weather shader is missing or invalid: " + resource);
            }
            if (!Resources.Load<ComputeShader>("VastcoreWeather/WeatherCloudNoise"))
                throw new InvalidOperationException("Weather compute shader is missing: WeatherCloudNoise");
        }

        private static void CheckStreet(WeatherEnvironmentSample sample)
        {
            Vector3 curb = new Vector3(-4f, 0f, -27f);
            sample.SetFrame(2f, false);
            if (sample.Field.RainAt(curb) > 0f || sample.Field.WetnessAt(curb) > 0f)
                throw new InvalidOperationException("The curb is wet before the cell arrives.");
            sample.SetFrame(42f, false);
            if (sample.Field.RainAt(curb) < 0.8f || sample.Field.WetnessAt(curb) < 0.8f ||
                sample.Field.RainAt(curb + Vector3.right * 350f) > 0f)
                throw new InvalidOperationException("The street's rainfall should be strong and localized.");
            sample.SetFrame(77f, false);
            if (sample.Field.RainAt(curb) > 0f || sample.Field.WetnessAt(curb) < 0.2f)
                throw new InvalidOperationException("Standing water should persist after the rain passes.");
            sample.Field.enabled = false;
            if (sample.Field.RainAt(curb) != 0f || sample.Field.WetnessAt(curb) != 0f)
                throw new InvalidOperationException("A disabled weather field should stop driving puddles.");
            sample.Field.enabled = true;
        }

        private static string Argument(string[] args, string key)
        {
            int index = Array.IndexOf(args, key);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        private static string Format(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

        private sealed class Capture : IDisposable
        {
            private readonly Camera camera;
            private readonly RenderTexture target;
            private readonly Texture2D image;
            private readonly RenderTexture previous;
            private readonly Action prepareFrame;

            public Capture(Camera camera, int width, int height, Action prepareFrame)
            {
                this.camera = camera;
                this.prepareFrame = prepareFrame;
                previous = camera.targetTexture;
                target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                target.Create();
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                camera.targetTexture = target;
                camera.aspect = width / (float)height;
            }

            public void Save(string path)
            {
                Render(new Rect(0, 0, target.width, target.height));
                File.WriteAllBytes(path, image.EncodeToPNG());
            }

            public double MedianRenderMilliseconds()
            {
                var sample = new double[7];
                var pixel = new Rect(target.width / 2, target.height / 2, 1, 1);
                Render(pixel);
                Render(pixel);
                for (int index = 0; index < sample.Length; index++)
                {
                    var watch = Stopwatch.StartNew();
                    Render(pixel);
                    sample[index] = watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(sample);
                return sample[sample.Length / 2];
            }

            private void Render(Rect readback)
            {
                prepareFrame?.Invoke();
                camera.Render();
                RenderTexture previousTarget = RenderTexture.active;
                RenderTexture.active = target;
                try
                {
                    image.ReadPixels(readback, 0, 0, false);
                }
                finally
                {
                    RenderTexture.active = previousTarget;
                }
            }

            public void Dispose()
            {
                camera.targetTexture = previous;
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
