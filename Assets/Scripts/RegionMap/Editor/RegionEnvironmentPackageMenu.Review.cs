using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionEnvironmentPackageMenu
    {
        private const string PlayQueueKey = "Vastcore.EnvironmentPackages.PlayQueue";
        private const string PlayIndexKey = "Vastcore.EnvironmentPackages.PlayIndex";
        private const string PlayReadyKey = "Vastcore.EnvironmentPackages.PlayReady";
        private const string PlayDeadlineKey = "Vastcore.EnvironmentPackages.PlayDeadline";
        private static readonly float[] CoverageEdges = { 0f, 12f, 85f };
        private static readonly string[] DetailRoles = { "cover", "cluster", "landmark", Grass };
        private static RegionParkWalk walker;
        private static MeshCollider[] walkingGround;
        private static float maxEyeError;
        private static bool capturedMidpoint;

        /// <summary>
        /// -environmentPackage: "all" (every package with a layout.json), an id (RoadDrainage, RuralCoastal/Wetland),
        /// an id prefix (RuralCoastal, Urban) or a comma-separated list of those.
        /// </summary>
        private static string[] RequestedPackages(string requested)
        {
            string[] all = PackageIds();
            if (requested == "all") return all;
            var ids = new List<string>();
            foreach (string item in requested.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0))
            {
                string[] match = all.Contains(item, StringComparer.Ordinal)
                    ? new[] { item }
                    : all.Where(id => id.StartsWith(item, StringComparison.Ordinal)).ToArray();
                if (match.Length == 0) throw new ArgumentException("Unknown environment package: " + item);
                ids.AddRange(match.Where(id => !ids.Contains(id)));
            }
            return ids.ToArray();
        }

        public static void ReviewFromCommandLine()
        {
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                RegionTerrainViewMenu.UseBuildQuality();
                string[] ids = RequestedPackages(RegionMapMenu.Argument("-environmentPackage", "all"));
                bool quick = RegionMapMenu.Argument("-environmentQuickReview", "false") == "true";
                Action<Layout> grassReview = GrassReviewSettings();
                foreach (string id in ids)
                {
                    var buildWatch = Stopwatch.StartNew();
                    Rebuild(id, grassReview);
                    buildWatch.Stop();
                    CapturePackage(id, quick, buildWatch.Elapsed.TotalMilliseconds);
                }
                if (quick)
                {
                    Finish(null);
                    return;
                }
                SessionState.SetString(PlayQueueKey, string.Join(",", ids));
                SessionState.SetInt(PlayIndexKey, 0);
                ResumePlayReview();
                BeginNextWalk(ids, 0);
            }
            catch (Exception error)
            {
                Finish(error);
            }
        }

        private static void CapturePackage(string id, bool quick, double prefabBuildMs)
        {
            string folder = OutputFolder(id);
            Directory.CreateDirectory(folder);
            string coverage = Path.Combine(folder, "ground-exposure.csv");
            if (File.Exists(coverage)) File.Delete(coverage);
            var watch = Stopwatch.StartNew();
            OpenMenuFor(id);
            watch.Stop();
            Layout layout = ReadLayout(id);
            float azimuth = SunAzimuth(layout);
            Camera camera = Camera.main;
            Light sun = RenderSettings.sun;
            GameObject package = GameObject.Find(PreviewRoot);
            Transform terrain = package.transform.Find(Terrain);
            Transform water = package.transform.Find("water");
            if (water)
            {
                var fixedPhase = new MaterialPropertyBlock();
                foreach (Renderer renderer in water.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.sharedMaterial || !renderer.sharedMaterial.HasProperty("_FixedTime")) continue;
                    renderer.GetPropertyBlock(fixedPhase);
                    fixedPhase.SetFloat("_FixedTime", 1.25f);
                    renderer.SetPropertyBlock(fixedPhase);
                }
            }
            GameObject[] details = DetailRoles
                .Select(role => package.transform.Find(role)?.gameObject).Where(o => o).ToArray();
            if (details.Length == 0) throw new InvalidOperationException("No environmental Props in " + id);
            var grass = package.GetComponentInChildren<RegionPackageGrassScatter>();
            int planted = grass ? grass.Planted : 0;
            if ((layout.grassScatter?.Length ?? 0) > 0 && planted == 0)
                throw new InvalidOperationException("grassScatter planted nothing in " + id);
            int decals = package.transform.Find(Decals)?.childCount ?? 0;
            if (decals != (layout.decals?.Length ?? 0)) throw new InvalidOperationException("Decals were not all placed in " + id);
            CheckPreviewMenus(camera, sun, layout, folder);
            // Warm up synchronous shader compilation and SRP Batcher CBuffers while all renderers are active.
            SetView(camera, layout.views[0]);
            SetPreviewSun(sun, quick ? 38 : Altitudes[0], azimuth);
            Shot(null);

            foreach (View view in layout.views)
            {
                SetView(camera, view);
                foreach (int altitude in quick ? new[] { 38 } : Altitudes)
                {
                    SetPreviewSun(sun, altitude, azimuth);
                    foreach (GameObject item in details) item.SetActive(false);
                    Shot($"{view.id}-{altitude}-without-props.png");
                    foreach (GameObject item in details) item.SetActive(true);
                    Shot($"{view.id}-{altitude}.png");
                    if (altitude != 38) continue;
                    if (water) water.gameObject.SetActive(false);
                    RegionGroundExposure.Append(folder, view.id,
                        RegionGroundExposure.Measure(camera, r => r.transform.IsChildOf(terrain), CoverageEdges));
                    if (water) water.gameObject.SetActive(true);
                }
            }
            SetView(camera, layout.views.First(v => v.id == "ground"));
            if (grass && RegionMapMenu.Argument("-environmentGrassReview", "false") == "true")
                CaptureGrassDetails(camera, sun, azimuth, grass, terrain, package.transform, folder, Shot);
            int reflected = RegionWaterBankReflection.RefreshAll(camera, 16f / 9f);
            // How far the ground view's water lies from its mirror plane (the shader fades the mirror out 0.06-0.4 m off it).
            RegionWaterBankReflection[] mirrors = package.GetComponentsInChildren<RegionWaterBankReflection>();
            float planeRms = mirrors.Length > 0 ? mirrors.Max(m => m.PlaneRms) : 0f;
            int planeSamples = mirrors.Sum(m => m.SampleCount);
            if (mirrors.Length > 0 && mirrors[0].Reflection) SaveReflection(mirrors[0].Reflection, Path.Combine(folder, "ground-bank-reflection.png"));
            SetView(camera, layout.views.First(v => v.id == "overview"));
            SetPreviewSun(sun, 38, azimuth);
            foreach (GameObject item in details) item.SetActive(false);
            if (water) water.gameObject.SetActive(false);
            CaptureUntexturedTerrain(terrain, camera, folder);
            Shot("overview-38-ground-materials.png");
            foreach (GameObject item in details) item.SetActive(true);
            if (water) water.gameObject.SetActive(true);

            LODGroup[] groups = package.GetComponentsInChildren<LODGroup>();
            var lowerRenderers = new HashSet<Renderer>(groups.SelectMany(g => g.GetLODs().Skip(1).SelectMany(l => l.renderers)));
            long triangles = package.GetComponentsInChildren<MeshFilter>().Where(f => !lowerRenderers.Contains(f.GetComponent<Renderer>()))
                .Sum(f => TriangleCount(f.sharedMesh));
            string result = FormattableString.Invariant(
                $"menu={OpenSelectedMenu}\npackage={id}\nprefabBuildMs={prefabBuildMs:F1}\nopenMs={watch.Elapsed.TotalMilliseconds:F1}\nparts={layout.parts.Length}\nviews={layout.views.Length}\ndecals={decals}\ngrassPlanted={planted}\ngrassBuildMs={(grass ? grass.BuildMilliseconds : 0):F1}\ngrassMeshCount={(grass ? grass.GetComponentsInChildren<MeshRenderer>().Length : 0)}\ngrassTriangles={(grass ? grass.GetComponentsInChildren<MeshFilter>().Sum(f => TriangleCount(f.sharedMesh)) : 0)}\nlodGroups={groups.Length}\nlod0Triangles={triangles}\nsunAzimuth={azimuth:F1}\nbankReflections={package.GetComponentsInChildren<RegionWaterBankReflection>().Length}\nbankReflectionsShown={reflected}\nbankReflectionPlaneRmsMetres={planeRms:F3}\nbankReflectionSamples={planeSamples}");
            if (grass)
                result += FormattableString.Invariant($"\nrouteEdgeLeafPlants={grass.RouteEdgeLeafPlants}");
            File.WriteAllText(Path.Combine(folder, "unity-metrics.txt"), result);

            // Bank reflections render for the capture camera at the capture's 16:9 before each shot.
            void Shot(string name)
            {
                RegionWaterBankReflection.RefreshAll(camera, 16f / 9f);
                RegionTerrainViewMenu.Capture(camera, folder, name);
            }
        }

        private static Action<Layout> GrassReviewSettings()
        {
            const string option = "-environmentGrassEdgeRootBreakup";
            string text = RegionMapMenu.Argument(option, "");
            if (text.Length == 0) return null;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !(value >= 0f && value <= 1f))
                throw new ArgumentException(option + " requires a number between 0 and 1.");
            return layout =>
            {
                foreach (RegionPackageGrassSettings entry in layout.grassScatter ?? Array.Empty<RegionPackageGrassSettings>())
                {
                    entry.edgeRootBreakup = value;
                    Debug.Log(FormattableString.Invariant(
                        $"[Environment Packages] {entry.name}: edgeRootBreakup={entry.edgeRootBreakup:F2}"));
                }
            };
        }

        private static Vector2? ReviewPair(string option)
        {
            string value = RegionMapMenu.Argument(option, "");
            if (value.Length == 0) return null;
            string[] parts = value.Split(',');
            if (parts.Length != 2
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                || !float.IsFinite(x) || !float.IsFinite(y))
                throw new ArgumentException(option + " requires two comma-separated finite numbers.");
            return new Vector2(x, y);
        }

        private static void CaptureGrassDetails(Camera camera, Light sun, float azimuth, RegionPackageGrassScatter grass,
            Transform terrain, Transform package, string folder, Action<string> shot)
        {
            Vector3 savedEye = camera.transform.position;
            Quaternion savedLook = camera.transform.rotation;
            float savedFov = camera.fieldOfView;
            Vector3 forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            MeshCollider[] colliders = terrain.GetComponentsInChildren<MeshCollider>();
            var settings = new List<string> { "view,eye_x,eye_y,eye_z,target_x,target_y,target_z,fov,sun_altitude,sun_azimuth" };
            Material[] grassMaterials = grass.GetComponentsInChildren<Renderer>().Select(r => r.sharedMaterial).Distinct().ToArray();
            GameObject[] otherGroups = package.Cast<Transform>().Where(t => t != terrain && t.gameObject.activeSelf)
                .Select(t => t.gameObject).ToArray();
            SetPreviewSun(sun, 38, azimuth);
            try
            {
                Vector2? patch = ReviewPair("-environmentGrassPatch");
                Vector3 sample = patch.HasValue ? new Vector3(patch.Value.x, 0f, patch.Value.y) : savedEye + forward * 6f;
                Vector3 routeEdge = GroundPoint(colliders, sample);
                PlaceFrame("grass-route", routeEdge, 5f, 1.5f, 52f);
                foreach (GameObject group in otherGroups) group.SetActive(false);
                shot("grass-route-terrain-only.png");
                foreach (GameObject group in otherGroups) group.SetActive(true);
                SetLayer(1);
                shot("grass-route-wide-curtain.png");
                SetLayer(2);
                shot("grass-route-near-blades.png");
                SetLayer(0);
                PlaceFrame("grass-root", routeEdge, 1.8f, .4f, 46f);
                SetLayer(1);
                shot("grass-root-wide-curtain.png");
                SetLayer(2);
                shot("grass-root-near-blades.png");
                SetLayer(0);
                grass.gameObject.SetActive(false);
                shot("grass-root-no-grass.png");
                grass.gameObject.SetActive(true);
                Vector2? slope = ReviewPair("-environmentGrassSlope");
                if (slope.HasValue)
                    PlaceFrame("grass-slope", GroundPoint(colliders, new Vector3(slope.Value.x, 0f, slope.Value.y)), 4f, 1.4f, 52f);
                PlaceFrame("grass-lod-7m", routeEdge, 7f, 1.5f, 52f);
                PlaceFrame("grass-lod-10m", routeEdge, 10f, 1.5f, 52f);
                File.WriteAllLines(Path.Combine(folder, "grass-views.csv"), settings);
            }
            finally
            {
                camera.transform.SetPositionAndRotation(savedEye, savedLook);
                camera.fieldOfView = savedFov;
                SetLayer(0);
                foreach (GameObject group in otherGroups) group.SetActive(true);
            }

            void SetLayer(float layer)
            {
                foreach (Material material in grassMaterials)
                {
                    material.SetFloat("_SwardReviewLayer", layer);
                    if (layer > 0f) material.EnableKeyword("SWARD_LAYER_REVIEW");
                    else material.DisableKeyword("SWARD_LAYER_REVIEW");
                }
            }

            void PlaceFrame(string name, Vector3 groundPoint, float distance, float height, float fov)
            {
                Vector3 eye = GroundPoint(colliders, groundPoint - forward * distance) + Vector3.up * height;
                Vector3 look = groundPoint + Vector3.up * .03f;
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
                camera.fieldOfView = fov;
                shot(name + ".png");
                settings.Add(FormattableString.Invariant(
                    $"{name},{eye.x:F3},{eye.y:F3},{eye.z:F3},{look.x:F3},{look.y:F3},{look.z:F3},{fov:F1},38,{azimuth:F1}"));
            }
        }

        // Runs the Preview menu entries on the open package: every view through Next View, then each sun altitude.
        private static void CheckPreviewMenus(Camera camera, Light sun, Layout layout, string folder)
        {
            var verified = new List<string>();
            foreach (View _ in layout.views)
            {
                if (!EditorApplication.ExecuteMenuItem(PreviewMenu + "Next View"))
                    throw new InvalidOperationException("Preview could not run Next View");
                View shown = layout.views.FirstOrDefault(v => Vector3.Distance(camera.transform.position, Point(v.eye)) < 0.01f);
                if (shown == null) throw new InvalidOperationException("Next View left the camera off every layout view");
                verified.Add("Next View -> " + shown.id);
            }
            if (verified.Distinct().Count() != layout.views.Length)
                throw new InvalidOperationException("Next View did not visit every view");
            foreach (int altitude in Altitudes)
            {
                string label = $"Sun {altitude} Degrees";
                if (!EditorApplication.ExecuteMenuItem(PreviewMenu + label) ||
                    Mathf.Abs(Mathf.Asin(-sun.transform.forward.y) * Mathf.Rad2Deg - altitude) > 0.1f)
                    throw new InvalidOperationException("Preview could not select " + label);
                verified.Add(label);
            }
            if (!EditorApplication.ExecuteMenuItem(PreviewMenu + "Walk") ||
                Vector3.Distance(camera.transform.position, Point(layout.views.First(v => v.id == "ground").eye)) > 0.01f)
                throw new InvalidOperationException("Preview could not return to the walk view");
            verified.Add("Walk");
            File.WriteAllLines(Path.Combine(folder, "preview-menu-result.txt"), verified);
        }

        // The reflected view as the water samples it (HDR clamped to 8 bits; linear, so it reads darker than the frame).
        private static void SaveReflection(RenderTexture reflection, string path)
        {
            var image = new Texture2D(reflection.width, reflection.height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = reflection;
                image.ReadPixels(new Rect(0, 0, reflection.width, reflection.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }

        private static void CaptureUntexturedTerrain(Transform terrain, Camera camera, string folder)
        {
            var clay = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            clay.SetColor("_BaseColor", new Color(0.63f, 0.60f, 0.54f));
            clay.SetFloat("_Smoothness", 0.14f);
            Renderer[] renderers = terrain.GetComponentsInChildren<Renderer>();
            Material[][] saved = renderers.Select(r => r.sharedMaterials).ToArray();
            try
            {
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].sharedMaterials = Enumerable.Repeat(clay, saved[i].Length).ToArray();
                RegionTerrainViewMenu.Capture(camera, folder, "overview-38-terrain-clay.png");
            }
            finally
            {
                for (int i = 0; i < renderers.Length; i++) renderers[i].sharedMaterials = saved[i];
                Object.DestroyImmediate(clay);
            }
        }

        [InitializeOnLoadMethod]
        private static void ResumePlayReview()
        {
            if (string.IsNullOrEmpty(SessionState.GetString(PlayQueueKey, ""))) return;
            EditorApplication.update -= CheckWalk;
            EditorApplication.update += CheckWalk;
        }

        private static void BeginNextWalk(string[] ids, int index)
        {
            if (index >= ids.Length)
            {
                Finish(null);
                return;
            }
            OpenMenuFor(ids[index]);
            SessionState.SetBool(PlayReadyKey, false);
            SessionState.SetFloat(PlayDeadlineKey, (float)EditorApplication.timeSinceStartup + 100f);
            EditorApplication.isPlaying = true;
        }

        private static void CheckWalk()
        {
            try
            {
                string[] ids = SessionState.GetString(PlayQueueKey, "").Split(',');
                int index = SessionState.GetInt(PlayIndexKey, 0);
                if (!EditorApplication.isPlaying && SessionState.GetBool(PlayReadyKey, false) &&
                    !EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    BeginNextWalk(ids, index);
                    return;
                }
                if (EditorApplication.timeSinceStartup > SessionState.GetFloat(PlayDeadlineKey, 0f))
                    throw new TimeoutException("Walking check timed out: " + ids[Mathf.Min(index, ids.Length - 1)]);
                if (!EditorApplication.isPlaying || Time.frameCount < 2 || SessionState.GetBool(PlayReadyKey, false)) return;
                string folder = OutputFolder(ids[index]);
                if (!walker)
                {
                    walker = Object.FindFirstObjectByType<RegionParkWalk>();
                    if (!walker || walker.Length < 1f) throw new InvalidOperationException("No playable package route.");
                    walkingGround = GameObject.Find(PreviewRoot).transform.Find(Terrain).GetComponentsInChildren<MeshCollider>();
                    maxEyeError = 0f;
                    capturedMidpoint = false;
                    bool grassReview = RegionMapMenu.Argument("-environmentGrassReview", "false") == "true";
                    CaptureWalk(folder, "play-start.png");
                    walker.StartWalking();
                    Time.timeScale = grassReview ? 1f : 6f;
                }
                Vector3 feet = walker.transform.position - Vector3.up * RegionParkWalk.EyeHeight;
                maxEyeError = Mathf.Max(maxEyeError, Mathf.Abs(feet.y - GroundPoint(walkingGround, feet).y));
                if (!capturedMidpoint && walker.Progress >= 0.45f)
                {
                    capturedMidpoint = true;
                    CaptureWalk(folder, "play-mid.png");
                }
                if (walker.Progress < 1f) return;
                if (maxEyeError > 0.06f) throw new InvalidOperationException($"Route left ground by {maxEyeError:F3} m.");
                CaptureWalk(folder, "play-end.png");
                string result = FormattableString.Invariant($"menu={OpenSelectedMenu}\npackage={ids[index]}\nrouteMetres={walker.Length:F2}\nmaxEyeHeightErrorMetres={maxEyeError:F4}\nprogress={walker.Progress:F2}");
                File.WriteAllText(Path.Combine(folder, "play-result.txt"), result);
                Debug.Log("[Environment Packages] " + result);
                walker = null;
                Time.timeScale = 1f;
                SessionState.SetInt(PlayIndexKey, index + 1);
                SessionState.SetBool(PlayReadyKey, true);
                EditorApplication.isPlaying = false;
            }
            catch (Exception error)
            {
                Finish(error);
            }
        }

        private static void CaptureWalk(string folder, string name)
        {
            Camera camera = walker.GetComponent<Camera>();
            RegionWaterBankReflection.RefreshAll(camera, 16f / 9f);
            RegionTerrainViewMenu.Capture(camera, folder, name);
        }

        // Opens a package the way a person does: select its layout.json, then the common Open Selected Package menu.
        private static void OpenMenuFor(string id)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + id + "/layout.json");
            if (!EditorApplication.ExecuteMenuItem(OpenSelectedMenu) || !Camera.main || !GameObject.Find(PreviewRoot) ||
                OpenPackage() != id || !Camera.main.TryGetComponent(out RegionParkWalk route) || route.Length < 1f)
                throw new InvalidOperationException("Could not open " + id + " from " + OpenSelectedMenu);
        }

        /// <summary>
        /// GPU time of the preview camera for each layout view (16 samples after 8 warm-up frames, D3D11 GPU Recorder).
        /// -environmentPackage selects the packages as in the review.
        /// </summary>
        public static void MeasureGpuFromCommandLine()
        {
            RegionTerrainViewMenu.UseBuildQuality();
            ShaderUtil.allowAsyncCompilation = false;
            IEnumerator run = MeasurePackageGpu(RequestedPackages(RegionMapMenu.Argument("-environmentPackage", "UrbanMainStreet")));
            EditorApplication.update += Tick;

            void Tick()
            {
                try
                {
                    if (run.MoveNext()) return;
                    EditorApplication.update -= Tick;
                    Finish(null);
                }
                catch (Exception error)
                {
                    EditorApplication.update -= Tick;
                    (run as IDisposable)?.Dispose();
                    Finish(error);
                }
            }
        }

        private static IEnumerator MeasurePackageGpu(string[] ids)
        {
            var target = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                hideFlags = HideFlags.HideAndDontSave,
            };
            target.Create();
            try
            {
                if (!SystemInfo.supportsGpuRecorder)
                    throw new InvalidOperationException("The active Unity Editor graphics device does not support the GPU Recorder.");
                Profiler.enabled = true;
                Profiler.SetAreaEnabled(ProfilerArea.GPU, true);
                using var commands = new CommandBuffer { name = "Environment package GPU probe" };
                var sampler = CustomSampler.Create("Environment package camera render", true);
                var recorder = sampler.GetRecorder();
                recorder.enabled = true;
                var request = new RenderPipeline.StandardRequest { destination = target };
                Camera active = null;
                bool submitting = false;
                RenderPipelineManager.beginCameraRendering += Begin;
                RenderPipelineManager.endCameraRendering += End;
                try
                {
                    foreach (string id in ids)
                    {
                        Action<Layout> grassReview = GrassReviewSettings();
                        if (grassReview != null) Rebuild(id, grassReview);
                        OpenMenuFor(id);
                        active = Camera.main;
                        active.aspect = (float)target.width / target.height;
                        var rows = new List<string> { "view,sample,gpu_ms,cpu_submit_ms,editor_draw_calls" };
                        Layout layout = ReadLayout(id);
                        if (RegionMapMenu.Argument("-environmentGrassReview", "false") == "true")
                            SetPreviewSun(RenderSettings.sun, 38, SunAzimuth(layout));
                        foreach (View view in layout.views)
                        {
                            SetView(active, view);
                            var samples = new List<double>(16);
                            for (int frame = 0; frame < 64 && samples.Count < 16; frame++)
                            {
                                submitting = true;
                                var cpuTimer = Stopwatch.StartNew();
                                try { RenderPipeline.SubmitRenderRequest(active, request); }
                                finally { submitting = false; }
                                cpuTimer.Stop();
                                yield return null;
                                long nanoseconds = recorder.gpuElapsedNanoseconds;
                                if (frame < 8 || recorder.gpuSampleBlockCount != 1 || nanoseconds <= 0) continue;
                                rows.Add(FormattableString.Invariant(
                                    $"{view.id},{samples.Count},{nanoseconds / 1000000.0:F4},{cpuTimer.Elapsed.TotalMilliseconds:F4},{UnityStats.drawCalls}"));
                                samples.Add(nanoseconds / 1000000.0);
                            }
                            if (samples.Count != 16)
                                throw new InvalidOperationException($"GPU Recorder produced {samples.Count}/16 single-camera samples for {id}/{view.id}.");
                            double median = samples.OrderBy(value => value).Skip(7).Take(2).Average();
                            Debug.Log(FormattableString.Invariant($"{id}/{view.id}: GPU median {median:F3} ms, 16 samples"));
                        }
                        string folder = OutputFolder(id);
                        Directory.CreateDirectory(folder);
                        File.WriteAllLines(Path.Combine(folder, "gpu-editor.csv"), rows);
                        File.WriteAllText(Path.Combine(folder, "gpu-device.txt"), SystemInfo.graphicsDeviceName + "\n" + SystemInfo.graphicsDeviceType);
                    }
                }
                finally
                {
                    RenderPipelineManager.beginCameraRendering -= Begin;
                    RenderPipelineManager.endCameraRendering -= End;
                    recorder.enabled = false;
                    Profiler.SetAreaEnabled(ProfilerArea.GPU, false);
                    Profiler.enabled = false;
                }

                void Begin(ScriptableRenderContext context, Camera camera)
                {
                    if (!submitting || camera != active) return;
                    commands.Clear();
                    commands.BeginSample(sampler);
                    context.ExecuteCommandBuffer(commands);
                }

                void End(ScriptableRenderContext context, Camera camera)
                {
                    if (!submitting || camera != active) return;
                    commands.Clear();
                    commands.EndSample(sampler);
                    context.ExecuteCommandBuffer(commands);
                    context.Submit();
                }
            }
            finally
            {
                if (target)
                {
                    target.Release();
                    Object.DestroyImmediate(target);
                }
            }
        }

        private static long TriangleCount(Mesh mesh)
        {
            if (!mesh) return 0;
            long count = 0;
            for (int i = 0; i < mesh.subMeshCount; i++) count += mesh.GetIndexCount(i) / 3;
            return count;
        }

        private static string OutputFolder(string id) => Path.Combine(Path.GetFullPath(
            RegionMapMenu.Argument("-regionOut", "artifacts/region-map/environment-packages")), id);

        private static void Finish(Exception error)
        {
            SessionState.EraseString(PlayQueueKey);
            SessionState.EraseInt(PlayIndexKey);
            SessionState.EraseBool(PlayReadyKey);
            SessionState.EraseFloat(PlayDeadlineKey);
            EditorApplication.update -= CheckWalk;
            Time.timeScale = 1f;
            if (error != null) Debug.LogException(error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
