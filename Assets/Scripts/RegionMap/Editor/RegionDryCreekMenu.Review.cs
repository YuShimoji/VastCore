using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionDryCreekMenu
    {
        private const string PlayOutput = "Vastcore.DryCreek.PlayOutput";
        private const string PlayDeadline = "Vastcore.DryCreek.PlayDeadline";
        private static RegionParkWalk playWalker;
        private static bool sawBend;
        private static float largestEyeError;

        public static void CaptureFromCommandLine()
        {
            int exitCode = 0;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                RegionTerrainViewMenu.UseBuildQuality();
                string output = Output();
                int[] seeds = RegionMapMenu.Argument("-dryCreekSeeds", "8,9").Split(',')
                    .Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
                int[] sunAngles = RegionMapMenu.Argument("-dryCreekAngles", "60,38,20,10").Split(',')
                    .Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
                foreach (int seed in seeds)
                {
                    string site = Path.Combine(output, "seed-" + seed);
                    if (RegionMapMenu.Argument("-dryCreekUniform", "false") == "true")
                        CaptureSite(Build(seed, grouped: false), site, sunAngles, uniform: true);
                    CaptureSite(Build(seed, grouped: true), site, sunAngles, uniform: false);
                }
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogException(error);
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }

        private static void CaptureSite(Stage stage, string site, int[] sunAngles, bool uniform)
        {
            string suffix = uniform ? "-uniform" : "";
            string cameraPose = "";
            string overheadPose = "";
            foreach (int altitude in sunAngles)
            {
                string directory = Path.Combine(site, "sun-" + altitude);
                Directory.CreateDirectory(directory);
                SetSun(stage, altitude);
                AimFromPath(stage);
                cameraPose = Pose(stage.Camera);
                Capture(stage, directory, "walk" + suffix);
                AimOverhead(stage);
                overheadPose = Pose(stage.Camera);
                Capture(stage, directory, "overhead" + suffix);
                if (altitude != 38 || uniform) continue;

                foreach (bool overhead in new[] { false, true })
                {
                    if (overhead) AimOverhead(stage); else AimFromPath(stage);
                    string view = overhead ? "overhead" : "walk";
                    stage.Cover.KeepDetailUntil(32f);
                    Capture(stage, directory, view + "-distant-material");
                    stage.Cover.KeepDetailUntil(float.PositiveInfinity);
                    stage.Cover.Root.SetActive(false);
                    Capture(stage, directory, view + "-without-ground-props");
                    stage.Trees.SetActive(false);
                    Capture(stage, directory, view + "-pbr");
                    stage.Ground.SetFloat("_Relief", 0f);
                    Capture(stage, directory, view + "-albedo");
                    stage.Ground.SetFloat("_Relief", 1f);
                    stage.Ground.SetFloat("_Clay", 1f);
                    Capture(stage, directory, view + "-clay");
                    stage.Ground.SetFloat("_Clay", 0f);
                    stage.Trees.SetActive(true);
                    stage.Cover.Root.SetActive(true);
                }
                AimFromPath(stage);
                File.WriteAllText(Path.Combine(site, "editor-timing.tsv"), MeasureEditor(stage));
            }

            Physics.SyncTransforms();
            float routeError = 0f;
            float maximumGrade = 0f;
            Vector3[] path = stage.Terrain.Route();
            for (int i = 0; i < path.Length; i++)
            {
                routeError = Mathf.Max(routeError, Mathf.Abs(HeightDifference(stage.Collider, path[i])));
                if (i == 0) continue;
                Vector3 step = path[i] - path[i - 1];
                maximumGrade = Mathf.Max(maximumGrade, Mathf.Abs(step.y) / new Vector2(step.x, step.z).magnitude);
            }
            var stats = new[]
            {
                "seed=" + stage.Terrain.Seed,
                "mode=" + (uniform ? "uniform" : "grouped"),
                "walk=" + cameraPose, "overhead=" + overheadPose,
                "buildMs=" + stage.BuildMs, "terrainTriangles=" + stage.Collider.sharedMesh.GetIndexCount(0) / 3,
                "trianglesLod0=" + CountTriangles(stage), "groundPropCounts=" + stage.Cover.Counts,
                "groundPropModels=" + stage.Cover.Models,
                "treeCount=" + stage.Trees.transform.childCount, "fernCount=" + stage.Ferns, "graphics=" + SystemInfo.graphicsDeviceName,
                "graphicsApi=" + SystemInfo.graphicsDeviceType,
                "routeMaxHeightErrorMetres=" + routeError.ToString("F4", CultureInfo.InvariantCulture),
                "routeMaximumGrade=" + maximumGrade.ToString("F4", CultureInfo.InvariantCulture),
                stage.Cover.Contact ?? "Cobble contact record unavailable",
            };
            File.WriteAllLines(Path.Combine(site, "scene" + suffix + ".txt"), stats);
        }

        private static string MeasureEditor(Stage stage)
        {
            var target = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var sync = new Texture2D(1, 1, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            stage.Camera.targetTexture = target;
            try
            {
                return "mode\tmedianEditorRenderAndReadbackMs\n" +
                    Measure("full") + Measure("distant-material", limit: 32f) + Measure("without-ground-props", visible: false);
            }
            finally
            {
                stage.Cover.KeepDetailUntil(float.PositiveInfinity);
                stage.Cover.Root.SetActive(true);
                stage.Camera.targetTexture = null;
                RenderTexture.active = previous;
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(sync);
            }

            string Measure(string name, float limit = float.PositiveInfinity, bool visible = true)
            {
                stage.Cover.KeepDetailUntil(limit);
                stage.Cover.Root.SetActive(visible);
                var times = new double[11];
                for (int i = -4; i < times.Length; i++)
                {
                    var watch = Stopwatch.StartNew();
                    stage.Camera.Render();
                    RenderTexture.active = target;
                    sync.ReadPixels(new Rect(800, 450, 1, 1), 0, 0, false);
                    if (i >= 0) times[i] = watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(times);
                return FormattableString.Invariant($"{name}\t{times[times.Length / 2]:F3}\n");
            }
        }

        private static long CountTriangles(Stage stage)
        {
            long triangles = 0;
            foreach (MeshFilter filter in stage.Collider.transform.parent.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.name.StartsWith("Far", StringComparison.Ordinal) || filter.name == "LOD1" ||
                    !filter.sharedMesh) continue;
                bool lowLod = false;
                for (Transform ancestor = filter.transform.parent; ancestor; ancestor = ancestor.parent)
                    if (ancestor.name == "LOD1") { lowLod = true; break; }
                if (lowLod) continue;
                Mesh mesh = filter.sharedMesh;
                for (int part = 0; part < mesh.subMeshCount; part++) triangles += mesh.GetIndexCount(part) / 3;
            }
            return triangles;
        }

        private static void AimFromPath(Stage stage)
        {
            const float z = 7f;
            var ground = stage.Terrain;
            float x = ground.Path(z) + 0.14f;
            // Camera survey from the first comparison. Keep the eye and aim fixed
            // when the channel floor or the path profile changes in later trials.
            if (ground.Seed == 8 || ground.Seed == 9)
            {
                bool first = ground.Seed == 8;
                stage.Camera.transform.SetPositionAndRotation(new Vector3(x, first ? 1.855f : 2.019f, z),
                    Quaternion.Euler(first ? 9.854f : 10.508f, first ? 13.681f : 21.734f, 0f));
                return;
            }
            float focus = ground.Channel(z + 10f) - 0.42f;
            stage.Camera.transform.position = new Vector3(x, ground.Height(x, z) + RegionParkWalk.EyeHeight, z);
            stage.Camera.transform.LookAt(new Vector3(focus, ground.Height(focus, z + 10f) + 0.18f, z + 10f));
        }

        private static void AimOverhead(Stage stage)
        {
            stage.Camera.transform.SetPositionAndRotation(new Vector3(0.7f, 28f, 18.5f), Quaternion.Euler(75f, 15f, 0f));
        }

        private static string Pose(Camera camera) => FormattableString.Invariant(
            $"{camera.transform.position:F3}, rotation={camera.transform.rotation.eulerAngles:F3}, FOV={camera.fieldOfView:F1}");

        private static void Capture(Stage stage, string directory, string name) =>
            RegionTerrainViewMenu.Capture(stage.Camera, directory, name + ".png");

        public static void VerifyPlayFromCommandLine()
        {
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                RegionTerrainViewMenu.UseBuildQuality();
                string output = Output();
                Directory.CreateDirectory(output);
                if (!EditorApplication.ExecuteMenuItem(MenuPath) || !Object.FindFirstObjectByType<RegionParkWalk>())
                    throw new InvalidOperationException("The Dry Creek menu did not open a sample with a walking camera.");
                SessionState.SetString(PlayOutput, output);
                SessionState.SetFloat(PlayDeadline, (float)EditorApplication.timeSinceStartup + 120f);
                ResumePlayCheck();
                EditorApplication.isPlaying = true;
            }
            catch (Exception error)
            {
                FinishPlay(error);
            }
        }

        [InitializeOnLoadMethod]
        private static void ResumePlayCheck()
        {
            if (string.IsNullOrEmpty(SessionState.GetString(PlayOutput, ""))) return;
            EditorApplication.update -= CheckPlay;
            EditorApplication.update += CheckPlay;
        }

        private static void CheckPlay()
        {
            try
            {
                if (EditorApplication.timeSinceStartup > SessionState.GetFloat(PlayDeadline, 0f))
                    throw new TimeoutException("Dry Creek Play did not complete the walking route.");
                if (!EditorApplication.isPlaying || Time.frameCount < 2) return;
                string output = SessionState.GetString(PlayOutput, "");
                var collider = GameObject.Find(GroundName)?.GetComponent<MeshCollider>();
                if (!collider || !collider.sharedMesh) throw new InvalidOperationException("The terrain did not survive entering Play.");
                if (!playWalker)
                {
                    playWalker = Object.FindFirstObjectByType<RegionParkWalk>();
                    var deposits = GameObject.Find("Sorted cobble deposits");
                    var deadwood = GameObject.Find("Bank deadwood");
                    if (!playWalker || playWalker.Length < 45f || !HasMeshes(deposits) || !HasMeshes(deadwood) || !HasMeshes(GameObject.Find("Forest edge")))
                        throw new InvalidOperationException("The Play scene is missing the route, deposits or forest edge.");
                    RegionTerrainViewMenu.Capture(playWalker.GetComponent<Camera>(), output, "play-start.png");
                    playWalker.StartWalking();
                    Time.timeScale = 6f;
                }
                largestEyeError = Mathf.Max(largestEyeError,
                    Mathf.Abs(HeightDifference(collider, playWalker.transform.position - Vector3.up * RegionParkWalk.EyeHeight)));
                if (!sawBend && playWalker.Progress >= 0.38f)
                {
                    sawBend = true;
                    RegionTerrainViewMenu.Capture(playWalker.GetComponent<Camera>(), output, "play-bend.png");
                }
                if (playWalker.Progress < 1f) return;
                if (largestEyeError > 0.05f) throw new InvalidOperationException("The walking camera left the tread support.");
                RegionTerrainViewMenu.Capture(playWalker.GetComponent<Camera>(), output, "play-end.png");
                string result = FormattableString.Invariant(
                    $"Menu={MenuPath}\nseed={Argument("-regionSeed", 8)}\nrouteMetres={playWalker.Length:F2}\nmaxEyeHeightErrorMetres={largestEyeError:F4}\nprogress={playWalker.Progress:F2}");
                File.WriteAllText(Path.Combine(output, "play-result.txt"), result);
                UnityEngine.Debug.Log("[Dry Creek] " + result);
                FinishPlay(null);
            }
            catch (Exception error)
            {
                FinishPlay(error);
            }
        }

        private static float HeightDifference(MeshCollider ground, Vector3 point)
        {
            if (!ground.Raycast(new Ray(point + Vector3.up * 1.5f, Vector3.down), out RaycastHit hit, 3f))
                throw new InvalidOperationException("No tread support at " + point);
            return point.y - hit.point.y;
        }

        private static bool HasMeshes(GameObject root) => root && root.GetComponentsInChildren<MeshFilter>().Any(part => part.sharedMesh);

        private static void FinishPlay(Exception error)
        {
            SessionState.EraseString(PlayOutput);
            SessionState.EraseFloat(PlayDeadline);
            EditorApplication.update -= CheckPlay;
            Time.timeScale = 1f;
            if (error != null) UnityEngine.Debug.LogException(error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }

        private static string Output() => Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/woodland-dry-creek"));
    }
}
