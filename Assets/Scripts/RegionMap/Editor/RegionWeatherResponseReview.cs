using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>Weather-only comparisons in the existing package preview scenes.</summary>
    public static partial class RegionWeatherResponseReview
    {
        private const string PreviewRoot = "Environment Package Preview";
        private const string SunMenu = "Vastcore/Region Map/Environment Packages/Preview/Sun ";
        private const string GrassShader = "Vastcore/RegionGrasslandCover";
        private const string WaterShader = "Vastcore/RegionAlpineWater";
        private const float WetRainRate = 30f;
        private const float RainSeconds = 180f;
        private static readonly Vector2 RainWind = new Vector2(2.4f, .65f);

        public static void CaptureFromCommandLine()
        {
            string output = RegionMapMenu.Argument("-weatherOut", "");
            if (string.IsNullOrWhiteSpace(output))
                throw new ArgumentException("Set -weatherOut to a weather review output directory.");
            string target = RegionMapMenu.Argument("-weatherResponse", "all");
            if (target != "all" && target != "lake" && target != "river" && target != "rain")
                throw new ArgumentException("Use -weatherResponse all, lake, river or rain.");
            bool quick = RegionMapMenu.Argument("-weatherQuick", "false") == "true";
            bool movie = RegionMapMenu.Argument("-weatherFrames", "false") == "true";
            bool diagnostics = RegionMapMenu.Argument("-weatherDiagnostics", "false") == "true";
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.vastcore.weather/Editor/LocalResponse.shader");
            if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("The local response review shader is unavailable.");
            ShaderUtil.allowAsyncCompilation = false;
            RegionTerrainViewMenu.UseBuildQuality();
            Directory.CreateDirectory(output);
            if (target == "all" || target == "lake") CaptureWind(output, shader, true, quick, movie);
            if (target == "all" || target == "river") CaptureWind(output, shader, false, quick, movie);
            if (target == "all" || target == "rain") CaptureRain(output, shader, quick, movie, diagnostics);
        }

        private static GameObject Open(string package)
        {
            RegionEnvironmentPackageMenu.OpenFromBrowser(package, false);
            GameObject root = GameObject.Find(PreviewRoot);
            if (!root || !Camera.main || PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root)?.EndsWith(
                    "/" + package + ".prefab", StringComparison.Ordinal) != true)
                throw new InvalidOperationException("The package preview could not open " + package + ".");
            return root;
        }

        private static MeshRenderer[] WithShader(GameObject root, string name) =>
            root.GetComponentsInChildren<MeshRenderer>().Where(r => r.sharedMaterials.Any(m => m && m.shader.name == name)).ToArray();

        private static MeshRenderer AddOverlay(MeshRenderer source, Material material)
        {
            var part = new GameObject("Local weather response") { hideFlags = HideFlags.DontSave };
            part.transform.SetParent(source.transform, false);
            Mesh mesh = source.GetComponent<MeshFilter>().sharedMesh;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = Enumerable.Repeat(material, mesh.subMeshCount).ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            return renderer;
        }

        private static void CaptureWind(string root, Shader shader, bool lake, bool quick, bool movie)
        {
            string directory = Path.Combine(root, lake ? "lake" : "river");
            Directory.CreateDirectory(directory);
            GameObject package = Open(lake ? "LakesideRetreat" : "AlpineRiverReach");
            Camera camera = Camera.main;
            Vector3 stockEye = camera.transform.position;
            Quaternion stockRotation = camera.transform.rotation;
            float stockFov = camera.fieldOfView;
            MeshRenderer[] grass = WithShader(package, GrassShader);
            MeshRenderer[] water = WithShader(package, WaterShader);
            if (grass.Length == 0 || water.Length == 0 || !grass[0].sharedMaterials.Any(m => m && m.HasProperty("_GrasslandWind")))
                throw new InvalidOperationException($"The {package.name} preview has {grass.Length} wind-capable grass renderers and {water.Length} water renderers.");

            using var shot = new ReviewFrame(camera, quick);
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            MeshRenderer[] rippleLayers = water.Select(renderer => AddOverlay(renderer, material)).ToArray();
            var property = new MaterialPropertyBlock();
            var basis = new StringBuilder("view\tsun_deg\teye_x\teye_y\teye_z\tforward_x\tforward_y\tforward_z\tfov\n");
            var control = new StringBuilder("second\tpoint\tx_m\tz_m\tinput_m_s\tgrass_input_m_s\twave_input_m_s\n");
            var wind = lake
                ? new Gust(new Vector2(1f, .21f), new Vector2(8f, 16f), 2.4f)
                : new Gust(new Vector2(1f, .11f), new Vector2(-3.5f, 15f), 2.4f);
            var light = new[] { 38, 20, 60, 10 };
            try
            {
                for (int view = 0; view < 2; view++)
                {
                    if (view == 0)
                    {
                        if (lake) Place(camera, new Vector3(7.8f, 2.48f, 18.4f), new Vector3(25f, .75f, 28f), 53f);
                        else camera.transform.SetPositionAndRotation(stockEye, stockRotation);
                    }
                    else if (lake) Place(camera, new Vector3(6.55f, 2.86f, 6f), new Vector3(53f, .35f, 28f), 53f);
                    else Place(camera, new Vector3(-4.8f, 3.55f, 5.1f), new Vector3(12f, .40f, 33f), 50f);
                    if (view == 0 && !lake) camera.fieldOfView = stockFov;

                    for (int i = 0; i < (quick ? 1 : light.Length); i++)
                    {
                        string label = $"view{view + 1}-sun{light[i]}";
                        Sun(light[i]);
                        Record(basis, label, light[i], camera);
                        float active = lake ? 4.25f : 3.65f;
                        PrepareReflection(active);
                        Surface(active, 0f, false, stock: true);
                        shot.Save(Path.Combine(directory, label + "-stock.png"));
                        Surface(active, 0f, false);
                        shot.Save(Path.Combine(directory, label + "-calm.png"));
                        Surface(active, wind.Speed, false);
                        shot.Save(Path.Combine(directory, label + "-gust.png"));
                        if (i == 0 && view == 0)
                        {
                            Surface(active, 1.25f, false);
                            shot.Save(Path.Combine(directory, label + "-very-light.png"));
                            Surface(active, wind.Speed, true);
                            shot.Save(Path.Combine(directory, label + "-instant.png"));
                            Surface(active + 1.40f, 0f, false);
                            shot.Save(Path.Combine(directory, label + "-late-calm.png"));
                            Surface(active + 1.40f, wind.Speed, false);
                            shot.Save(Path.Combine(directory, label + "-late-gust.png"));
                        }
                    }
                }
                if (movie)
                {
                    if (lake) Place(camera, new Vector3(7.8f, 2.48f, 18.4f), new Vector3(25f, .75f, 28f), 53f);
                    else Place(camera, new Vector3(-4.8f, 3.55f, 5.1f), new Vector3(12f, .40f, 33f), 50f);
                    Sun(38);
                    Record(basis, "sequence", 38, camera);
                    PrepareReflection(0f);
                    string frames = Path.Combine(directory, "sequence");
                    Directory.CreateDirectory(frames);
                    const int fps = 10;
                    const int prerollSeconds = 4;
                    var times = new StringBuilder("frame\tplayback_second\twind_model_second\tbase_water_second\n");
                    for (int i = 0; i <= (10 + prerollSeconds) * fps; i++)
                    {
                        float elapsed = i / (float)fps;
                        float windTime = elapsed - prerollSeconds;
                        float baseTime = lake ? 3f : elapsed;
                        Surface(windTime, 0f, false, flowSeconds: baseTime);
                        shot.Save(Path.Combine(frames, $"calm-{i:D3}.jpg"));
                        Surface(windTime, wind.Speed, false, flowSeconds: baseTime);
                        shot.Save(Path.Combine(frames, $"gust-{i:D3}.jpg"));
                        times.AppendLine($"{i}\t{F(elapsed)}\t{F(windTime)}\t{F(baseTime)}");
                    }
                    File.WriteAllText(Path.Combine(directory, "movie-time.tsv"), times.ToString());
                }
                string layoutId = lake ? "LakesideRetreat" : "AlpineRiverReach";
                Vector2 probe = lake ? new Vector2(13f, 21f) : new Vector2(1f, 15f);
                int crossings = 0;
                float firstGrass = float.NaN, firstWave = float.NaN;
                for (int index = 0; index <= 100; index++)
                {
                    float seconds = index * .10f;
                    var response = wind.At(probe, seconds);
                    var downwind = wind.At(probe + wind.Direction * 6f, seconds);
                    Append("shared", probe, response);
                    Append("6m-downwind", probe + wind.Direction * 6f, downwind);
                    if (response.grass > .25f && float.IsNaN(firstGrass)) firstGrass = seconds;
                    if (response.wave > .25f && float.IsNaN(firstWave)) firstWave = seconds;
                    if (response.grass > downwind.grass + .35f) crossings++;

                    void Append(string mark, Vector2 point, (float input, float grass, float wave) entry) =>
                        control.AppendLine(string.Join("\t", F(seconds), mark, F(point.x), F(point.y), F(entry.input), F(entry.grass), F(entry.wave)));
                }
                if (crossings == 0 || !(firstWave > firstGrass))
                    throw new InvalidOperationException("The two weather responses reached the probe together or the gust did not travel.");
                File.WriteAllText(Path.Combine(directory, "camera.tsv"), basis.ToString());
                File.WriteAllText(Path.Combine(directory, "wind.tsv"), control.ToString());
                File.WriteAllLines(Path.Combine(directory, "grass-tiles.tsv"),
                    new[] { "tile\tx_m\tz_m\twidth_m\tlength_m" }.Concat(grass.Select(item => string.Join("\t", item.name,
                        F(item.bounds.center.x), F(item.bounds.center.z), F(item.bounds.size.x), F(item.bounds.size.z)))));
                File.WriteAllLines(Path.Combine(directory, "scene.txt"), new[] {
                    $"Existing package preview: {layoutId}. Grass renderers {grass.Length}; original water renderers {water.Length}.",
                    $"World XZ wind: {F(wind.Direction.x)}, {F(wind.Direction.y)}. Peak {F(wind.Speed)} m/s; comparison 1.25 m/s.",
                    $"Model crossing of 0.25 m/s at the control coordinate: grass {F(firstGrass)} s; added ripples {F(firstWave)} s.",
                    "The comparison holds the reflection from the calm view fixed. The model control is not a tracked blade or wave crest.",
                    lake ? "Base water phase fixed at 3 s in every view; shipped grass settings are also captured." :
                        "Base flow uses the same timestamp in calm and gust captures; the added wind does not feed the flow.",
                    "Grass receives the existing bend input at each renderer. The existing grass flutter clock is held fixed for the controlled pair."
                });
            }
            finally
            {
                foreach (MeshRenderer layer in rippleLayers) Object.DestroyImmediate(layer.gameObject);
                Object.DestroyImmediate(material);
            }

            void PrepareReflection(float time)
            {
                Surface(time, 0f, false);
                CopyReflection(camera, water[0], material);
            }

            void Surface(float time, float speed, bool instant, bool stock = false, float? flowSeconds = null)
            {
                foreach (MeshRenderer item in water)
                {
                    item.GetPropertyBlock(property);
                    property.SetFloat("_FixedTime", flowSeconds ?? (lake ? 3f : time));
                    item.SetPropertyBlock(property);
                }
                foreach (MeshRenderer item in grass)
                {
                    Vector3 centre = item.bounds.center;
                    var values = wind.At(new Vector2(centre.x, centre.z), time);
                    float bend = (instant ? values.input : values.grass) * (.76f * speed / wind.Speed);
                    item.GetPropertyBlock(property);
                    property.SetVector("_GrasslandWind", stock ? DefaultGrass(item) :
                        new Vector4(wind.Direction.x, wind.Direction.y, Mathf.Max(0f, bend), 0f));
                    item.SetPropertyBlock(property);
                }
                foreach (MeshRenderer overlay in rippleLayers) overlay.enabled = speed > 0f;
                material.SetFloat("_ResponseKind", instant ? 2f : 1f);
                material.SetVector("_ResponseGust", new Vector4(wind.Direction.x, wind.Direction.y, wind.Origin.x, wind.Origin.y));
                material.SetVector("_ResponseClock", new Vector4(time, speed, 0f, lake ? 1.58f : 1.46f));
            }
        }

        private static Vector4 DefaultGrass(Renderer renderer)
        {
            Vector4 wind = renderer.sharedMaterials.First(m => m && m.shader.name == GrassShader).GetVector("_GrasslandWind");
            wind.w = 0f;
            return wind;
        }

        private static void CopyReflection(Camera camera, Renderer water, Material overlay)
        {
            RegionWaterBankReflection.RefreshAll(camera, 16f / 9f);
            var properties = new MaterialPropertyBlock();
            water.GetPropertyBlock(properties);
            Texture texture = properties.GetTexture("_BankReflectionTex");
            bool reflected = texture && properties.GetFloat("_BankReflectionStrength") > 0f;
            overlay.SetFloat("_ResponseHasReflection", reflected ? 1f : 0f);
            if (!reflected) return;
            overlay.SetTexture("_ResponseReflection", texture);
            overlay.SetMatrix("_ResponseReflectionVP", properties.GetMatrix("_BankReflectionVP"));
            overlay.SetVector("_ResponseReflectionPlane", properties.GetVector("_BankReflectionPlane"));
        }

        private static void CaptureRain(string root, Shader shader, bool quick, bool movie, bool diagnostics)
        {
            string directory = Path.Combine(root, "rain");
            Directory.CreateDirectory(directory);
            GameObject package = Open("UrbanSuburbanResidential");
            Transform carport = package.transform.Find("context/Sheltered cottage driveway");
            MeshCollider[] terrain = package.transform.Find("terrain").GetComponentsInChildren<MeshCollider>();
            if (!carport || terrain.Length == 0)
                throw new InvalidOperationException("Missing the existing carport or its walkable surfaces.");
            Camera camera = Camera.main;
            using var shot = new ReviewFrame(camera, quick);
            using var grid = new WetGrid(new Rect(-23.4f, 19.0f, 17.7f, 14.1f), 98, terrain, carport, RainWind);
            using var drops = new RainDrops(shader);
            var result = new StringBuilder("state\texposure\tmaterial\tcells\tfilm_mm_mean\tabsorbed_mm_mean\n");
            var basis = new StringBuilder("view\tsun_deg\teye_x\teye_y\teye_z\tforward_x\tforward_y\tforward_z\tfov\n");
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.SetVector("_ResponseRect", grid.Mapping);
            material.SetTexture("_ResponseMap", grid.Texture);
            BlendWetGround();
            MeshRenderer[] wetGround = package.transform.Find("terrain").GetComponentsInChildren<MeshRenderer>()
                .Select(item => AddOverlay(item, material)).ToArray();

            try
            {
                for (int view = 0; view < 3; view++)
                {
                    RainCamera(view);
                    int[] light = view == 2 ? new[] { 60, 38 } : new[] { 38, 20, 60, 10 };
                    int lightCount = quick && view != 2 ? 1 : light.Length;
                    for (int i = 0; i < lightCount; i++)
                    {
                        Sun(light[i]);
                        string label = $"view{view + 1}-sun{light[i]}";
                        Record(basis, label, light[i], camera);
                        bool probes = view == 0 && i == 0;
                        grid.Reset();
                        Shot("dry", 0f, 0f);
                        grid.Advance(RainSeconds, WetRainRate);
                        Shot("rain", RainSeconds, WetRainRate);
                        grid.Advance(55f, 0f);
                        Shot("stopped", RainSeconds + 55f, 0f);
                        grid.Advance(300f, 0f);
                        Shot("drying", RainSeconds + 355f, 0f);
                        if (!probes) continue;
                        grid.Reset();
                        grid.Advance(RainSeconds, WetRainRate, useRoof: false);
                        Shot("no-interception", RainSeconds, WetRainRate, false);
                        grid.Reset();
                        grid.Advance(RainSeconds, WetRainRate, routeRunoff: false);
                        Shot("no-runoff", RainSeconds, WetRainRate);
                        if (diagnostics) DiagnoseGround(label);

                        void Shot(string state, float seconds, float rain, bool intercepted = true)
                        {
                            Upload(seconds, rain, intercepted);
                            drops.Apply(camera, carport, RainWind, seconds, rain, intercepted);
                            if (probes)
                            {
                                grid.Report(result, state);
                                grid.SaveMap(Path.Combine(directory, state + "-channels.png"));
                            }
                            shot.Save(Path.Combine(directory, label + "-" + state + ".png"));
                        }
                    }
                }
                if (movie)
                {
                    string frames = Path.Combine(directory, "sequence");
                    Directory.CreateDirectory(frames);
                    const int total = 101;
                    var times = new StringBuilder("frame\tseconds\train_mm_h\n");
                    foreach (int view in new[] { 0, 2 })
                    {
                        string clip = view == 0 ? "weather" : "detail";
                        int altitude = view == 0 ? 38 : 60;
                        RainCamera(view);
                        Sun(altitude);
                        Record(basis, "sequence-" + clip, altitude, camera);
                        grid.Reset();
                        float seconds = 0f;
                        for (int index = 0; index < total; index++)
                        {
                            float rain = index is >= 8 and < 53 ? WetRainRate : 0f;
                            if (index >= 8)
                            {
                                float dt = index < 53 ? 4f : 8f;
                                grid.Advance(dt, rain);
                                seconds += dt;
                            }
                            Upload(seconds, rain);
                            drops.Apply(camera, carport, RainWind, index / 10f, rain, true);
                            if (view == 0) times.AppendLine($"{index}\t{F(seconds)}\t{F(rain)}");
                            shot.Save(Path.Combine(frames, $"{clip}-{index:D3}.jpg"));
                        }
                    }
                    File.WriteAllText(Path.Combine(directory, "movie-time.tsv"), times.ToString());
                }
                File.WriteAllText(Path.Combine(directory, "camera.tsv"), basis.ToString());
                File.WriteAllText(Path.Combine(directory, "wetness.tsv"), result.ToString());
            }
            finally
            {
                foreach (MeshRenderer layer in wetGround) Object.DestroyImmediate(layer.gameObject);
                Object.DestroyImmediate(material);
            }

            void RainCamera(int view)
            {
                if (view == 0) Place(camera, carport.TransformPoint(new Vector3(.68f, 1.30f, 1.92f)),
                    carport.TransformPoint(new Vector3(-.70f, -.33f, -4.8f)), 59f);
                else if (view == 1) Place(camera, carport.TransformPoint(new Vector3(-4.4f, 2.45f, -2.9f)),
                    carport.TransformPoint(new Vector3(-.26f, -.19f, -.92f)), 52f);
                else Place(camera, new Vector3(-7.10f, 1.75f, 20.40f), new Vector3(-8.65f, .20f, 22.30f), 53f);
            }

            void DiagnoseGround(string label)
            {
                grid.Reset();
                grid.Advance(RainSeconds, WetRainRate);
                Upload(RainSeconds, 0f);
                drops.Apply(camera, carport, RainWind, RainSeconds, 0f, true);
                material.SetFloat("_ResponseSrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_ResponseDstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ResponseKind", 4f);
                shot.Save(Path.Combine(directory, label + "-ground-channels.png"));
                material.SetFloat("_ResponseKind", 5f);
                shot.Save(Path.Combine(directory, label + "-ground-solid.png"));
                material.SetFloat("_ResponseCull", (float)CullMode.Off);
                shot.Save(Path.Combine(directory, label + "-ground-two-sided.png"));
                material.SetFloat("_ResponseCull", (float)CullMode.Back);
                material.SetFloat("_ResponseZTest", (float)CompareFunction.Always);
                shot.Save(Path.Combine(directory, label + "-ground-no-depth.png"));
                material.SetFloat("_ResponseZTest", (float)CompareFunction.LessEqual);
                foreach (MeshRenderer layer in wetGround) layer.transform.position += Vector3.up * .012f;
                shot.Save(Path.Combine(directory, label + "-ground-raised.png"));
                foreach (MeshRenderer layer in wetGround) layer.transform.position -= Vector3.up * .012f;
                material.SetFloat("_ResponseKind", 0f);
                BlendWetGround();
            }

            void BlendWetGround()
            {
                material.SetFloat("_ResponseSrcBlend", (float)BlendMode.One);
                material.SetFloat("_ResponseDstBlend", (float)BlendMode.SrcAlpha);
            }

            void Upload(float seconds, float rain, bool intercepted = true)
            {
                grid.Upload(intercepted);
                material.SetVector("_ResponseClock", new Vector4(seconds, 0f, rain, 0f));
            }
        }

        private static void Sun(int altitude)
        {
            if (!EditorApplication.ExecuteMenuItem(SunMenu + altitude.ToString(CultureInfo.InvariantCulture) + " Degrees"))
                throw new InvalidOperationException("The existing preview sun menu did not run.");
        }

        private static void Place(Camera camera, Vector3 eye, Vector3 look, float fov)
        {
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye, Vector3.up));
            camera.fieldOfView = fov;
        }

        private static void Record(StringBuilder info, string label, int altitude, Camera camera)
        {
            Vector3 eye = camera.transform.position, direction = camera.transform.forward;
            info.AppendLine(string.Join("\t", label, altitude.ToString(CultureInfo.InvariantCulture),
                F(eye.x), F(eye.y), F(eye.z), F(direction.x), F(direction.y), F(direction.z), F(camera.fieldOfView)));
        }

        private sealed class ReviewFrame : IDisposable
        {
            private readonly Camera camera;
            private readonly RenderTexture texture;
            private readonly Texture2D pixels;

            public ReviewFrame(Camera camera, bool quick)
            {
                this.camera = camera;
                int width = quick ? 1280 : 1600;
                int height = quick ? 720 : 900;
                texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                texture.Create();
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                camera.aspect = 16f / 9f;
            }

            public void Save(string file)
            {
                RenderTexture old = RenderTexture.active, oldCamera = camera.targetTexture;
                try
                {
                    camera.targetTexture = texture;
                    camera.Render();
                    RenderTexture.active = texture;
                    pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0, false);
                    File.WriteAllBytes(file, file.EndsWith(".jpg", StringComparison.Ordinal) ? pixels.EncodeToJPG(94) : pixels.EncodeToPNG());
                }
                finally
                {
                    camera.targetTexture = oldCamera;
                    RenderTexture.active = old;
                }
            }

            public void Dispose()
            {
                texture.Release();
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(pixels);
            }
        }
    }
}
