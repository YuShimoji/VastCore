using System;
using System.IO;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 3D 表示（3D 化の試作）の入口。メニュー「Vastcore/Region Map」から開くと、新しいシーンに地形を並べる（シーンは保存しない前提）。
    /// ・砂岩の台地の場面（見え方の想定 docs/02_design/REGION_TERRAIN_LOOK_SPEC.md と見比べる。視点は遠景・中景・近景の 3 つで固定）
    /// ・崖と洞窟（局所の体積の試作）
    /// コマンドライン（-executeMethod）からは、決まった 3 つの視点を画像に残す。
    /// </summary>
    public static class RegionTerrainViewMenu
    {
        [MenuItem("Vastcore/Region Map/Open 3D Mesa Look (far, mid, near)")]
        public static void OpenLook()
        {
            if (EditorApplication.isPlaying)
            {
                OpenLookFromExplorer();
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                EditorUtility.DisplayProgressBar("Region Map", "地域と、砂岩の台地の場面を作っています…", 0.3f);
                var lookSpec = new RegionLookSpec();
                RegionTerrainView.LookResult look = CreateLookScene(new RegionSpec { Seed = 9 },
                    lookSpec, out Camera camera);
                RegionTerrainView.PlaceLook(camera.transform, look.Scene, lookSpec.Mid);
                camera.fieldOfView = lookSpec.Mid.FovDegrees;
                SceneView view = SceneView.lastActiveSceneView;
                if (view != null) view.AlignViewToObject(camera.transform);
                Selection.activeGameObject = look.Root;
                Debug.Log("[RegionMap] 3D: " + DescribeLook(look) + "。視点は「Region Terrain Look/Viewpoints」の far・mid・near と、適地がある場合は alcove-mid・alcove-near・alcove-shelf");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static void OpenLookFromExplorer()
        {
            var explorer = UnityEngine.Object.FindFirstObjectByType<RegionExplorer>();
            if (explorer == null || !explorer.TryGetCloudSceneInput(out RegionData region,
                out Vector2 position, out float cover, out float time, out float crossSeconds))
            {
                Debug.LogWarning("[RegionMap] 地図を生成してから、3D で見る地点を選んでください。");
                return;
            }

            Scene previous = SceneManager.GetActiveScene();
            Scene map = explorer.gameObject.scene;
            Scene preview = SceneManager.CreateScene("Region Mesa Look");
            SceneManager.SetActiveScene(preview);
            try
            {
                EditorUtility.DisplayProgressBar("Region Map", "選んだ地点と雲を地上で描いています…", 0.5f);
                var spec = new RegionLookSpec { CenterMapX = position.x, CenterMapY = position.y };
                RegionTerrainView.LookResult look = CreateLookStage(region, spec, cover, time, crossSeconds,
                    out Camera camera, out _, true);
                float x = look.Scene.CenterX;
                float z = look.Scene.CenterZ;
                camera.transform.SetPositionAndRotation(new Vector3(x, look.Scene.HeightAt(x, z) + 1.7f, z),
                    Quaternion.LookRotation(new Vector3(0f, 0.25f, -1f)));
                camera.fieldOfView = 60f;
                foreach (GameObject root in map.GetRootGameObjects())
                    root.SetActive(false);
                Selection.activeGameObject = look.Root;
                Debug.Log(FormattableString.Invariant(
                    $"[RegionMap] 探索の雲を引継ぎ: seed {region.Spec.Seed}, X {position.x:F4}, Y {position.y:F4}, t {time:F3}s, cover {cover:F3}"));
            }
            catch
            {
                SceneManager.SetActiveScene(previous);
                SceneManager.UnloadSceneAsync(preview);
                throw;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        [MenuItem("Vastcore/Region Map/Open 3D Cliff And Cave Prototype")]
        public static void OpenPrototype()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                EditorUtility.DisplayProgressBar("Region Map", "地域と、崖・洞窟の地形を作っています…", 0.3f);
                RegionTerrainView.Result result = CreateScene(new RegionSpec { Seed = 9 }, new RegionTerrainViewSpec(), out Camera camera);
                RegionTerrainView.Place(camera.transform, result, 20f, 7f, 150f);
                SceneView view = SceneView.lastActiveSceneView;
                if (view != null) view.LookAt(result.Focus, camera.transform.rotation, 60f);
                Selection.activeGameObject = result.Root;
                Debug.Log("[RegionMap] 3D: " + Describe(result));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        /// <summary>新しいシーンに、地形・太陽・カメラを置く。</summary>
        public static RegionTerrainView.Result CreateScene(RegionSpec regionSpec, RegionTerrainViewSpec viewSpec, out Camera camera)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RegionData region = RegionGenerator.Generate(regionSpec);
            RegionTerrainView.Result result = RegionTerrainView.Build(region, viewSpec);
            camera = CreateStage(5000f);
            return result;
        }

        /// <summary>新しいシーンに、砂岩の台地の場面・太陽・カメラを置く。</summary>
        public static RegionTerrainView.LookResult CreateLookScene(RegionSpec regionSpec, RegionLookSpec lookSpec, out Camera camera)
        {
            return CreateLookScene(regionSpec, lookSpec, out camera, out _, out _);
        }

        private static RegionTerrainView.LookResult CreateLookScene(RegionSpec regionSpec, RegionLookSpec lookSpec,
            out Camera camera, out RegionData region, out RegionSkyClouds clouds,
            bool applyDaylight = true)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            region = RegionGenerator.Generate(regionSpec);
            return CreateLookStage(region, lookSpec, RegionClouds.DefaultCover, 0f, RegionCloudFlow.DefaultCrossSeconds,
                out camera, out clouds, applyDaylight);
        }

        private static RegionTerrainView.LookResult CreateLookStage(RegionData region, RegionLookSpec lookSpec,
            float cover, float time, float crossSeconds, out Camera camera, out RegionSkyClouds clouds, bool applyDaylight)
        {
            RegionTerrainView.LookResult look = RegionTerrainView.BuildLook(region, lookSpec);
            // 外側の地形の対角線（6 km 四方で約 8.5 km）が収まる距離まで描く
            camera = CreateStage(lookSpec.OuterKm * 1000f * 1.5f + 1000f);
            clouds = RegionSkyClouds.Create(camera, look.Scene, region.Spec, cover, time, crossSeconds);
            if (applyDaylight) RegionMesaLightingReview.ApplyToScene(look, camera);
            return look;
        }

        /// <summary>太陽・空からの光・カメラ（光と空気は仮の値。見え方の想定の次の区切りで決める）。</summary>
        private static Camera CreateStage(float farClip)
        {
            Camera camera;
            var sun = new GameObject("Sun");
            Light light = sun.AddComponent<Light>();
            RenderSettings.sun = light;
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.97f, 0.92f);
            light.intensity = 1.1f;
            light.shadows = LightShadows.Soft;
            sun.transform.rotation = RegionTerrainView.SunRotation();

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.62f, 0.72f);
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.44f, 0.46f);
            RenderSettings.ambientGroundColor = new Color(0.22f, 0.21f, 0.19f);
            RenderSettings.fog = false;

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 40f;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = farClip;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.55f, 0.68f, 0.86f);
            return camera;
        }

        /// <summary>
        /// コマンドライン用。砂岩の台地の場面を、決まった 3 つの視点（遠景・中景・近景）で撮り、
        /// look-far.png・look-mid.png・look-near.png を -regionOut のフォルダへ書き出して終了する。毎回同じ 3 枚になる。
        /// 指定: -regionSeed 9 -regionOut 出力先のフォルダ（画面を使うので -nographics は付けない）
        /// </summary>
        public static void CaptureFromCommandLine()
        {
            int exitCode = 0;
            int initialQuality = QualitySettings.GetQualityLevel();
            try
            {
                string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/3d-look"));
                Directory.CreateDirectory(output);
                // 最初の 1 枚が、コンパイル待ちの仮の色で写らないようにする
                ShaderUtil.allowAsyncCompilation = false;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                string quality = RegionMapMenu.Argument("-lookQuality", "");
                if (quality.Length > 0)
                {
                    int index = Array.IndexOf(QualitySettings.names, quality);
                    if (index < 0) throw new ArgumentException("Unknown quality level: " + quality);
                    QualitySettings.SetQualityLevel(index);
                }
                var regionSpec = new RegionSpec { Seed = int.Parse(RegionMapMenu.Argument("-regionSeed", "9")) };
                var spec = new RegionLookSpec();
                string center = RegionMapMenu.Argument("-lookCenter", "");
                if (center.Length > 0)
                {
                    string[] xy = center.Split(',');
                    if (xy.Length != 2) throw new ArgumentException("-lookCenter X,Y");
                    spec.CenterMapX = float.Parse(xy[0], CultureInfo.InvariantCulture);
                    spec.CenterMapY = float.Parse(xy[1], CultureInfo.InvariantCulture);
                }
                bool materialReview = RegionMapMenu.Argument("-materialReview", "false") == "true";
                RegionTerrainView.LookResult look = CreateLookScene(regionSpec, spec, out Camera camera,
                    out RegionData region, out RegionSkyClouds clouds, applyDaylight: !materialReview);
                Debug.Log("[RegionMap] 3D: " + DescribeLook(look) + " 作成 " + watch.ElapsedMilliseconds + "ms");
                // 作った直後の最初の 1 枚は、地面の画像が貼られる前の白い地面で写る（2026-11-25 に、最初と最後に同じ視点を撮って確かめた）。
                // 捨てコマを 1 枚描いてから撮る
                RegionTerrainView.PlaceLook(camera.transform, look.Scene, look.Scene.Spec.Far);
                Capture(camera, null, null);
                if (look.Alcove != null && RegionMapMenu.Argument("-alcoveReview", "false") == "true")
                    CaptureAlcoveComparison(camera, look, output);
                CaptureLookViews(camera, look, output);
                if (RegionMapMenu.Argument("-cloudReview", "false") == "true")
                    CaptureCloudReview(camera, look, region, clouds, output);
                if (materialReview)
                    RegionMesaLightingReview.Capture(look, camera, output);
                if (RegionMapMenu.Argument("-lookBenchmark", "false") == "true")
                    RegionMesaLightingReview.Measure(look, camera, output);
                if (look.Alcove == null) DescribeNearestCap(look.Scene);
            }
            catch (Exception exception)
            {
                Debug.LogError("[RegionMap] 3D の撮影に失敗: " + exception);
                exitCode = 1;
            }
            finally
            {
                if (QualitySettings.GetQualityLevel() != initialQuality)
                    QualitySettings.SetQualityLevel(initialQuality);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// コマンドライン用。崖と洞窟（局所の体積の試作）の、崖の正面・近く・引いた所の 3 枚を -regionOut のフォルダへ書き出して終了する。
        /// 指定: -regionSeed 9 -regionOut 出力先のフォルダ（画面を使うので -nographics は付けない）
        /// </summary>
        public static void CaptureCaveFromCommandLine()
        {
            int exitCode = 0;
            try
            {
                string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/3d-unity"));
                Directory.CreateDirectory(output);
                // 最初の 1 枚が、コンパイル待ちの仮の色で写らないようにする
                ShaderUtil.allowAsyncCompilation = false;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var regionSpec = new RegionSpec { Seed = int.Parse(RegionMapMenu.Argument("-regionSeed", "9")) };
                RegionTerrainView.Result result = CreateScene(regionSpec, new RegionTerrainViewSpec(), out Camera camera);
                Debug.Log("[RegionMap] 3D: " + Describe(result) + " 作成 " + watch.ElapsedMilliseconds + "ms");
                Shot(camera, result, output, "unity-front.png", 20f, 7f, 150f);
                Shot(camera, result, output, "unity-near.png", -25f, 3f, 50f);
                Shot(camera, result, output, "unity-wide.png", 40f, 18f, 420f);
            }
            catch (Exception exception)
            {
                Debug.LogError("[RegionMap] 3D の撮影に失敗: " + exception);
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }

        private static void CaptureLookViews(Camera camera, RegionTerrainView.LookResult look, string output)
        {
            Directory.CreateDirectory(output);
            foreach (RegionLookViewpoint viewpoint in look.Scene.Spec.Viewpoints())
            {
                RegionTerrainView.PlaceLook(camera.transform, look.Scene, viewpoint);
                camera.fieldOfView = viewpoint.FovDegrees;
                Capture(camera, output, "look-" + viewpoint.Name + ".png");
            }
            if (look.Alcove == null) return;
            foreach (bool mid in new[] { true, false })
            {
                look.Alcove.Place(camera.transform, mid, 0.57f, true);
                camera.fieldOfView = mid ? 48f : 67f;
                Capture(camera, output, mid ? "alcove-mid.png" : "alcove-near.png");
            }
        }

        private static void CaptureCloudReview(Camera camera, RegionTerrainView.LookResult look,
            RegionData region, RegionSkyClouds clouds, string output)
        {
            // 3D の内外の地形窓より広い範囲を切り出し、雲の並びと晴れ間を見る。
            const float surveyHeight = 22000f;
            const float middleOfLowLayer = 1975f;
            float surveySpan = 1000f * float.Parse(RegionMapMenu.Argument("-cloudReviewSpanKm", "48"), CultureInfo.InvariantCulture);
            int firstTime = int.Parse(RegionMapMenu.Argument("-cloudReviewTime", "36"), CultureInfo.InvariantCulture);
            float bearing = float.Parse(RegionMapMenu.Argument("-cloudReviewBearing", "30"),
                CultureInfo.InvariantCulture) * Mathf.Deg2Rad;
            Vector2? source = ParseLandmark(RegionMapMenu.Argument("-cloudLandmark", ""));
            using StreamWriter landmarks = source.HasValue ? new StreamWriter(Path.Combine(output, "landmark.csv")) : null;
            landmarks?.WriteLine("seconds,map_x,map_y,atlas_u,atlas_v,ground_u,ground_v,ground_in_front");
            int visibleLayers = camera.cullingMask;
            Vector3 direction = new Vector3(Mathf.Sin(bearing), 0.43f, -Mathf.Cos(bearing));
            try
            {
                foreach (int seconds in new[] { firstTime, firstTime + 6 })
                {
                    clouds.SetTime(seconds);
                    RegionTerrainView.PlaceLook(camera.transform, look.Scene, look.Scene.Spec.Mid);
                    camera.aspect = 1600f / 900f;
                    camera.fieldOfView = source.HasValue ? 54f : 66f;
                    if (source.HasValue)
                    {
                        Vector2 map = LocateCloudLandmark(source.Value, seconds);
                        Vector2 delta = (map - new Vector2(look.Scene.Spec.CenterMapX, look.Scene.Spec.CenterMapY))
                            * (region.SizeKm * 1000f / RegionData.MapUnits);
                        var world = new Vector3(look.Scene.CenterX + delta.x, middleOfLowLayer, look.Scene.CenterZ + delta.y);
                        if (seconds == firstTime) direction = world - camera.transform.position;
                        camera.transform.rotation = Quaternion.LookRotation(direction);
                        Vector3 ground = camera.WorldToViewportPoint(world);
                        landmarks.WriteLine(FormattableString.Invariant(
                            $"{seconds},{map.x:F5},{map.y:F5},{0.5f + delta.x / surveySpan:F5},{0.5f - delta.y / surveySpan:F5},{ground.x:F5},{ground.y:F5},{ground.z > 0f}"));
                    }
                    camera.transform.rotation = Quaternion.LookRotation(direction);
                    Capture(camera, output, "cloud-ground-" + seconds + ".png");

                    camera.cullingMask = 0;
                    camera.transform.position = new Vector3(look.Scene.CenterX, surveyHeight, look.Scene.CenterZ);
                    camera.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.back);
                    camera.aspect = 1f;
                    float distanceToLayer = surveyHeight - middleOfLowLayer;
                    camera.fieldOfView = 2f * Mathf.Atan(surveySpan / (2f * distanceToLayer)) * Mathf.Rad2Deg;
                    // 地上から上を向いたときは東が右。真下を向いたときは北を上にすると東が左になる。
                    Capture(camera, output, "cloud-overhead-" + seconds + ".png", 900, 900, flipX: true);
                    camera.cullingMask = visibleLayers;
                    CaptureCloudMap(region, look.Scene.Spec, seconds, surveySpan, output);
                }
            }
            finally
            {
                camera.cullingMask = visibleLayers;
                camera.ResetAspect();
                clouds.SetTime(0f);
            }
        }

        private static Vector2? ParseLandmark(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            string[] xy = value.Split(',');
            if (xy.Length != 2) throw new ArgumentException("-cloudLandmark X,Y");
            return new Vector2(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture));
        }

        private static Vector2 LocateCloudLandmark(Vector2 source, float time)
        {
            // Invert the same triangle interpolation used when the sky reads its weather map.
            source = new Vector2(source.x / RegionData.MapUnits, 1f - source.y / RegionData.MapUnits);
            Vector2 uv = source;
            int cells = RegionCloudFlow.GridCells;
            for (int iteration = 0; iteration < 12; iteration++)
            {
                Vector2 grid = uv * cells;
                float x = Mathf.Min(cells - 1, Mathf.Floor(grid.x));
                float y = Mathf.Min(cells - 1, Mathf.Floor(grid.y));
                float a = grid.x - x;
                float b = grid.y - y;
                Vector2 drift = a + b <= 1f
                    ? ReadCloudFlow(x, y, cells, time) * (1f - a - b)
                        + ReadCloudFlow(x + 1, y, cells, time) * a + ReadCloudFlow(x, y + 1, cells, time) * b
                    : ReadCloudFlow(x + 1, y + 1, cells, time) * (a + b - 1f)
                        + ReadCloudFlow(x + 1, y, cells, time) * (1f - b) + ReadCloudFlow(x, y + 1, cells, time) * (1f - a);
                uv = source + drift;
                uv.x = Mathf.Repeat(uv.x, 1f);
                uv.y = Mathf.Repeat(uv.y, 1f);
            }
            return new Vector2(uv.x, 1f - uv.y) * RegionData.MapUnits;
        }

        private static Vector2 ReadCloudFlow(float gridX, float gridY, int cells, float time)
        {
            RegionCloudFlow.Sample(RegionCloudFlow.Low, gridX / cells, gridY / cells, time,
                RegionCloudFlow.DefaultCrossSeconds, out float x, out float y, out _);
            return new Vector2(x, y);
        }

        private static void CaptureCloudMap(RegionData region, RegionLookSpec look, float time, float span,
            string output)
        {
            int sourceSize = region.Resolution;
            byte[] groundPixels = RegionMapRenderer.Render(region, new RegionRenderOptions { CloudCover = 0f });
            RegionClouds.BuildMapLayers(region.Spec, RegionClouds.DefaultCover, out int cloudSize,
                out byte[] lowPixels, out byte[] highPixels, out byte[] shadowPixels);
            Texture2D ground = RegionMapTexture.Create(groundPixels, sourceSize);
            Texture2D low = RegionMapTexture.Create(lowPixels, cloudSize, true);
            Texture2D high = RegionMapTexture.Create(highPixels, cloudSize, true);
            Texture2D shadow = RegionMapTexture.Create(shadowPixels, cloudSize, true);
            var panel = new GameObject("Cloud map capture", typeof(RectTransform), typeof(Canvas));
            var mapCamera = new GameObject("Cloud map camera").AddComponent<Camera>();
            try
            {
                mapCamera.orthographic = true;
                mapCamera.orthographicSize = 0.5f;
                mapCamera.clearFlags = CameraClearFlags.SolidColor;
                mapCamera.backgroundColor = new Color(0.25f, 0.28f, 0.33f);
                mapCamera.cullingMask = 1 << 5;
                mapCamera.transform.position = new Vector3(0f, 0f, -2f);
                panel.layer = 5;
                var canvas = panel.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                var panelRect = (RectTransform)panel.transform;
                panelRect.sizeDelta = new Vector2(sourceSize, sourceSize);
                float fraction = span / (region.SizeKm * 1000f);
                panelRect.localScale = Vector3.one / (sourceSize * fraction);
                panelRect.position = new Vector3(
                    (0.5f - look.CenterMapX / RegionData.MapUnits) / fraction,
                    (look.CenterMapY / RegionData.MapUnits - 0.5f) / fraction, 0f);
                var map = AddCloudMapGraphic<UnityEngine.UI.RawImage>(panel.transform);
                map.texture = ground;
                var shadows = AddCloudMapGraphic<RegionCloudLayer>(panel.transform);
                shadows.Texture = shadow;
                shadows.SetFlow(RegionCloudFlow.Low, time, RegionCloudFlow.DefaultCrossSeconds,
                    new Vector2(RegionClouds.ShadowOffset, -RegionClouds.ShadowOffset), 1f);
                var lowClouds = AddCloudMapGraphic<RegionCloudLayer>(panel.transform);
                lowClouds.Texture = low;
                lowClouds.SetFlow(RegionCloudFlow.Low, time, RegionCloudFlow.DefaultCrossSeconds, Vector2.zero, 1f);
                var highClouds = AddCloudMapGraphic<RegionCloudLayer>(panel.transform);
                highClouds.Texture = high;
                highClouds.SetFlow(RegionCloudFlow.High, time, RegionCloudFlow.DefaultCrossSeconds, Vector2.zero, 1f);
                Canvas.ForceUpdateCanvases();
                Capture(mapCamera, output, "cloud-map-" + time.ToString("0", CultureInfo.InvariantCulture) + ".png", 900, 900);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(panel);
                UnityEngine.Object.DestroyImmediate(mapCamera.gameObject);
                UnityEngine.Object.DestroyImmediate(ground);
                UnityEngine.Object.DestroyImmediate(low);
                UnityEngine.Object.DestroyImmediate(high);
                UnityEngine.Object.DestroyImmediate(shadow);
            }
        }

        private static T AddCloudMapGraphic<T>(Transform panel) where T : UnityEngine.UI.Graphic
        {
            var item = new GameObject(typeof(T).Name, typeof(RectTransform)) { layer = panel.gameObject.layer };
            var rect = (RectTransform)item.transform;
            rect.SetParent(panel, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return item.AddComponent<T>();
        }

        private static void CaptureAlcoveComparison(Camera camera, RegionTerrainView.LookResult look, string output)
        {
            var alcove = look.Alcove;
            var vegetation = look.Root.transform.Find("Vegetation");
            alcove.Show(false, false);
            CaptureLookViews(camera, look, Path.Combine(output, "original"));
            if (vegetation) vegetation.gameObject.SetActive(false);
            CaptureLookViews(camera, look, Path.Combine(output, "before"));
            alcove.Show(true, false);
            CaptureLookViews(camera, look, Path.Combine(output, "shape"));
            alcove.Show(true, true);
            if (vegetation) vegetation.gameObject.SetActive(true);
            string walk = Path.Combine(output, "walk");
            Directory.CreateDirectory(walk);
            camera.fieldOfView = 67f;
            for (int frame = 0; frame <= 32; frame++)
            {
                alcove.Place(camera.transform, false, frame / 32f);
                Capture(camera, walk, frame.ToString("D3") + ".png", 960, 540);
            }
        }

        private static void DescribeNearestCap(RegionLookScene scene)
        {
            var data = scene.Outer.Data;
            int nearest = -1;
            float distance = float.MaxValue;
            if (data.Caprock == null) return;
            int n = data.Resolution;
            // A lone cap cell can be an isolated pinnacle. Look for a broad
            // remnant (roughly 140 m across) before suggesting a new window.
            const int radius = 12;
            for (int z = radius; z < n - radius; z += 4)
            for (int x = radius; x < n - radius; x += 4)
            {
                int i = x + z * n;
                if (data.Caprock[i] == 0) continue;
                float dx = (x + 0.5f) * scene.OuterCell - scene.CenterX;
                float dz = (z + 0.5f) * scene.OuterCell - scene.CenterZ;
                float d = dx * dx + dz * dz;
                if (d >= distance) continue;
                int coverage = 0;
                for (int j = -radius; j <= radius; j += 2)
                for (int k = -radius; k <= radius; k += 2)
                    coverage += data.Caprock[i + k + j * n];
                if (coverage < 140) continue;
                nearest = i;
                distance = d;
            }
            if (nearest < 0) return;
            float mapCell = scene.Outer.SizeMap / data.Resolution;
            Debug.Log("[RegionMap] broad outer cap X" + (scene.Outer.OriginMapX + (nearest % data.Resolution + 0.5f) * mapCell).ToString("F5", CultureInfo.InvariantCulture)
                + " Y" + (scene.Outer.OriginMapY + (nearest / data.Resolution + 0.5f) * mapCell).ToString("F5", CultureInfo.InvariantCulture));
        }

        private static string DescribeLook(RegionTerrainView.LookResult look)
        {
            RegionLookScene scene = look.Scene;
            string shader = RegionTerrainView.ShaderResource + (Resources.Load<Shader>(RegionTerrainView.ShaderResource) != null ? "" : "（見つからず、URP の Lit で代用）");
            int rocks = scene.InnerRocks != null ? scene.InnerRocks.Rocks.Length + scene.OuterRocks.Rocks.Length : 0;
            return "砂岩の台地の場面 中心 X" + scene.Spec.CenterMapX.ToString("F2") + " Y" + scene.Spec.CenterMapY.ToString("F2")
                + " / 内側 " + scene.Inner.Data.SizeKm.ToString("F2") + " km（1 セル " + scene.InnerCell.ToString("F2") + " m）外側 " + scene.Outer.Data.SizeKm.ToString("F1") + " km"
                + " / 広域の地図との標高の差の平均 内側 " + scene.Inner.MeanHeightDifference.ToString("F1") + " m 外側 " + scene.Outer.MeanHeightDifference.ToString("F1") + " m"
                + " / 岩 " + rocks + " 個 / 草株・低木・針葉樹・谷筋の広葉樹 " + string.Join("/", look.PlantCounts) + " / シェーダー " + shader
                + (look.Alcove == null ? " / アルコーブ適地なし" : " / アルコーブ 内側 X" + look.Alcove.Site.Volume.FocusX.ToString("F1")
                + " Z" + look.Alcove.Site.Volume.FocusZ.ToString("F1") + " m 床 " + look.Alcove.Site.Floor.ToString("F1")
                + " m 天井頂点率 " + look.Alcove.Patch.DownFacingShare.ToString("P2") + " しみ出し " + look.Alcove.SeepPlants
                + " 株 崩落岩 " + look.Alcove.FallenBlocks + " 個");
        }

        private static string Describe(RegionTerrainView.Result result)
        {
            string shader = RegionTerrainView.ShaderResource + (Resources.Load<Shader>(RegionTerrainView.ShaderResource) != null ? "" : "（見つからず、URP の Lit で代用）");
            if (result.Patch == null) return "体積で作る崖が見つからなかった（地形だけを並べた）。シェーダー " + shader;
            return result.Volume.Note + " / 体積の頂点 " + result.Patch.VertexCount + " 三角形 " + result.Patch.TriangleCount
                + " / シェーダー " + shader;
        }

        private static void Shot(Camera camera, RegionTerrainView.Result result, string output, string name, float yawOffset, float pitch, float distance)
        {
            RegionTerrainView.Place(camera.transform, result, yawOffset, pitch, distance);
            Capture(camera, output, name);
        }

        /// <summary>カメラの絵を 1600×900 で描き、output のフォルダへ name で書き出す。name が null なら、描くだけで書き出さない。</summary>
        internal static void Capture(Camera camera, string output, string name, int width = 1600, int height = 900,
            bool flipX = false, bool hdrTarget = false)
        {
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            RenderTexture hdr = hdrTarget ? new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf) : null;
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                camera.targetTexture = hdr != null ? hdr : target;
                camera.Render();
                if (hdr != null) Graphics.Blit(hdr, target);
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                if (flipX)
                {
                    Color32[] pixels = image.GetPixels32();
                    for (int y = 0; y < height; y++)
                        Array.Reverse(pixels, y * width, width);
                    image.SetPixels32(pixels);
                }
                image.Apply();
                if (name == null) return;
                string path = Path.Combine(output, name);
                File.WriteAllBytes(path, image.EncodeToPNG());
                Debug.Log("[RegionMap] 3D の絵 → " + path);
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                target.Release();
                if (hdr != null)
                {
                    hdr.Release();
                    UnityEngine.Object.DestroyImmediate(hdr);
                }
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
