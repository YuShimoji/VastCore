using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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
        private static readonly string[] ReviewIds = { "RiverGravelBar", "WoodlandDeadwood", "RoadDrainage" };
        private static readonly string[] RuralCoastalIds =
        {
            RuralCoastal + "Wetland", RuralCoastal + "CliffTalus",
            RuralCoastal + "FieldsAndBanks", RuralCoastal + "HarborQuay"
        };
        private static readonly int[] Altitudes = { 60, 38, 20, 10 };
        private static readonly float[] CoverageEdges = { 0f, 12f, 85f };
        private static RegionParkWalk walker;
        private static MeshCollider[] walkingGround;
        private static float maxEyeError;
        private static bool capturedMidpoint;

        public static void ReviewFromCommandLine()
        {
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                RegionTerrainViewMenu.UseBuildQuality();
                string requested = RegionMapMenu.Argument("-environmentPackage", "all");
                string[] ids = requested switch
                {
                    "all" => ReviewIds,
                    "RuralCoastal" => RuralCoastalIds,
                    _ => new[] { requested },
                };
                bool quick = RegionMapMenu.Argument("-environmentQuickReview", "false") == "true";
                foreach (string id in ids)
                {
                    Rebuild(id);
                    CapturePackage(id, quick);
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

        private static void CapturePackage(string id, bool quick)
        {
            string folder = OutputFolder(id);
            Directory.CreateDirectory(folder);
            string coverage = Path.Combine(folder, "ground-exposure.csv");
            if (File.Exists(coverage)) File.Delete(coverage);
            var watch = Stopwatch.StartNew();
            OpenMenuFor(id);
            watch.Stop();
            Layout layout = ReadLayout(id);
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
            GameObject[] details = new[] { "cover", "cluster", "landmark" }
                .Select(role => package.transform.Find(role)?.gameObject).Where(o => o).ToArray();

            if (details.Length == 0) throw new InvalidOperationException("No environmental Props in " + id);
            foreach (View view in layout.views)
            {
                SetView(camera, view);
                foreach (int altitude in quick ? new[] { 38 } : Altitudes)
                {
                    sun.transform.rotation = Quaternion.Euler(altitude, -38f, 0f);
                    foreach (GameObject item in details) item.SetActive(false);
                    RegionTerrainViewMenu.Capture(camera, folder, $"{view.id}-{altitude}-without-props.png");
                    foreach (GameObject item in details) item.SetActive(true);
                    RegionTerrainViewMenu.Capture(camera, folder, $"{view.id}-{altitude}.png");
                    if (altitude != 38) continue;
                    if (water) water.gameObject.SetActive(false);
                    RegionGroundExposure.Append(folder, view.id,
                        RegionGroundExposure.Measure(camera, r => r.transform.IsChildOf(terrain), CoverageEdges));
                    if (water) water.gameObject.SetActive(true);
                }
            }
            SetView(camera, layout.views.First(v => v.id == "overview"));
            sun.transform.rotation = Quaternion.Euler(38f, -38f, 0f);
            foreach (GameObject item in details) item.SetActive(false);
            if (water) water.gameObject.SetActive(false);
            CaptureUntexturedTerrain(terrain, camera, folder);
            RegionTerrainViewMenu.Capture(camera, folder, "overview-38-ground-materials.png");
            foreach (GameObject item in details) item.SetActive(true);
            if (water) water.gameObject.SetActive(true);

            LODGroup[] groups = package.GetComponentsInChildren<LODGroup>();
            var lowerRenderers = new HashSet<Renderer>(groups.SelectMany(g => g.GetLODs().Skip(1).SelectMany(l => l.renderers)));
            long triangles = package.GetComponentsInChildren<MeshFilter>().Where(f => !lowerRenderers.Contains(f.GetComponent<Renderer>()))
                .Sum(f => TriangleCount(f.sharedMesh));
            string result = FormattableString.Invariant($"menu={MenuPathFor(id)}\nopenMs={watch.Elapsed.TotalMilliseconds:F1}\nparts={layout.parts.Length}\nlodGroups={groups.Length}\nlod0Triangles={triangles}");
            File.WriteAllText(Path.Combine(folder, "unity-metrics.txt"), result);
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
                    RegionTerrainViewMenu.Capture(walker.GetComponent<Camera>(), folder, "play-start.png");
                    walker.StartWalking();
                    Time.timeScale = 6f;
                }
                Vector3 feet = walker.transform.position - Vector3.up * RegionParkWalk.EyeHeight;
                maxEyeError = Mathf.Max(maxEyeError, Mathf.Abs(feet.y - GroundPoint(walkingGround, feet).y));
                if (!capturedMidpoint && walker.Progress >= 0.45f)
                {
                    capturedMidpoint = true;
                    RegionTerrainViewMenu.Capture(walker.GetComponent<Camera>(), folder, "play-mid.png");
                }
                if (walker.Progress < 1f) return;
                if (maxEyeError > 0.06f) throw new InvalidOperationException($"Route left ground by {maxEyeError:F3} m.");
                RegionTerrainViewMenu.Capture(walker.GetComponent<Camera>(), folder, "play-end.png");
                string result = FormattableString.Invariant($"menu={MenuPathFor(ids[index])}\nrouteMetres={walker.Length:F2}\nmaxEyeHeightErrorMetres={maxEyeError:F4}\nprogress={walker.Progress:F2}");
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

        private static void OpenMenuFor(string id)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string menu = MenuPathFor(id);
            if (!EditorApplication.ExecuteMenuItem(menu) || !Camera.main || !GameObject.Find(PreviewRoot) ||
                !Camera.main.TryGetComponent(out RegionParkWalk route) || route.Length < 1f)
                throw new InvalidOperationException("Could not open " + menu);
        }

        private static string MenuPathFor(string id) => Menu + (id switch
        {
            "RiverGravelBar" => "River Gravel Bar",
            "WoodlandDeadwood" => "Woodland Deadwood",
            "RoadDrainage" => "Road Drainage",
            "UrbanIndustrialYard" => "Urban Industrial Yard",
            RuralCoastal + "Wetland" => RuralCoastalMenu + "Wetland",
            RuralCoastal + "CliffTalus" => RuralCoastalMenu + "Cliff Talus",
            RuralCoastal + "FieldsAndBanks" => RuralCoastalMenu + "Fields and Banks",
            RuralCoastal + "HarborQuay" => RuralCoastalMenu + "Harbor Quay",
            _ => throw new ArgumentException("Unknown environment package: " + id),
        });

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
