using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    [InitializeOnLoad]
    public static class RegionAlpineRiverReview
    {
        private const string OutputKey = "Vastcore.AlpineRiver.ReviewOutput";
        private static readonly int[] Daylight = { 60, 38, 20, 10 };
        private static double _deadline;
        private static RegionExplorer _explorer;
        private static int _stage;
        private static string _measurement;
        private static double _visitRequestedAt;
        private static float _savedTimeScale = 1f;
        private static RegionAlpineRiverVisit _visit;

        static RegionAlpineRiverReview()
        {
            if (SessionState.GetString(OutputKey, "").Length > 0) BeginReview();
        }

        [MenuItem("Vastcore/Region Map/Environment Packages/Alpine River (Seed 9)")]
        public static void PlaySeed()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            OpenSeed();
        }

        public static void CaptureFromCommandLine()
        {
            string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/alpine-river"));
            Directory.CreateDirectory(output);
            SessionState.SetString(OutputKey, output);
            ShaderUtil.allowAsyncCompilation = false;
            RegionTerrainViewMenu.UseBuildQuality();
            BeginReview();
            OpenSeed();
        }

        private static void OpenSeed()
        {
            EditorSceneManager.OpenScene(RegionMapMenu.ExplorerScenePath);
            var explorer = new SerializedObject(Object.FindFirstObjectByType<RegionExplorer>());
            explorer.FindProperty("_spec.Seed").intValue = RegionAlpineRiver.SampleSeed;
            explorer.ApplyModifiedPropertiesWithoutUndo();
            EditorApplication.isPlaying = true;
        }

        private static void BeginReview()
        {
            _deadline = EditorApplication.timeSinceStartup + 185;
            _stage = 0;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            string output = SessionState.GetString(OutputKey, "");
            try
            {
                if (EditorApplication.timeSinceStartup > _deadline)
                    throw new TimeoutException("Waiting for Alpine River step " + _stage);
                if (!EditorApplication.isPlaying) return;
                if (_stage == 0)
                {
                    _explorer = Object.FindFirstObjectByType<RegionExplorer>();
                    if (!_explorer || !_explorer.IsReady) return;
                    _visitRequestedAt = EditorApplication.timeSinceStartup;
                    if (_explorer.Region.Spec.Seed != RegionAlpineRiver.SampleSeed || !GameObject.Find(RegionAlpineRiver.Label) || !_explorer.OpenAlpineRiver())
                        throw new InvalidOperationException("The alpine reach is missing from the Seed 9 map menu.");
                    _stage = 1;
                    return;
                }
                if (_stage == 3)
                {
                    if (SceneManager.GetSceneByName(RegionAlpineRiver.Label).isLoaded) return;
                    if (!_explorer || !_explorer.IsReady || !_explorer.gameObject.activeInHierarchy ||
                        _explorer.Region.Spec.Seed != RegionAlpineRiver.SampleSeed || !GameObject.Find(RegionAlpineRiver.Label))
                        throw new InvalidOperationException("The regional map did not resume after the visit.");
                    Finish(output, "PASS: Seed 9 map → alpine reach → same map\n" + _measurement, 0);
                    return;
                }
                if (_stage == 2)
                {
                    if (_visit.Walk.Progress < .999f) return;
                    _measurement += "\nAuto-walk reached the route end through Play Mode updates.";
                    Time.timeScale = _savedTimeScale;
                    _visit.ReturnToMap();
                    _stage = 3;
                    return;
                }

                var visit = Object.FindFirstObjectByType<RegionAlpineRiverVisit>();
                if (!visit) return;
                if (_explorer.gameObject.activeInHierarchy || SceneManager.GetActiveScene() != visit.gameObject.scene)
                    throw new InvalidOperationException("The alpine view and the map are active together.");
                TakeViews(visit, output);
                _visit = visit;
                _savedTimeScale = Time.timeScale;
                Time.timeScale = 16f;
                visit.Walk.ShowProgress(0f);
                visit.Walk.StartWalking();
                _stage = 2;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(output, error.ToString(), 1);
            }
        }

        private static void TakeViews(RegionAlpineRiverVisit visit, string output)
        {
            Camera camera = visit.View;
            bool quick = RegionMapMenu.Argument("-alpineQuick", "false") == "true";
            double buildMs = (EditorApplication.timeSinceStartup - _visitRequestedAt) * 1000;
            var residentMeshes = visit.Package.GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh).Where(m => m).Distinct();
            long triangles = residentMeshes.Sum(mesh => Enumerable.Range(0, mesh.subMeshCount).Sum(i => (long)mesh.GetIndexCount(i) / 3));
            visit.Package.SetWaterTime(4.25f);
            visit.ShowControls = false;
            Vector3[] route = visit.Package.WalkPoints();
            float worstError = 0f;
            Physics.SyncTransforms();
            foreach (Vector3 point in route)
            {
                var ray = new Ray(point + 2f * Vector3.up, Vector3.down);
                if (!Physics.Raycast(ray, out RaycastHit hit, 4f) || !hit.collider.transform.IsChildOf(visit.Package.transform))
                    throw new InvalidOperationException("The footpath has a gap near " + point);
                worstError = Mathf.Max(worstError, Mathf.Abs(hit.point.y - point.y));
            }
            if (worstError > .20f) throw new InvalidOperationException("The path floats above the terrain.");
            _measurement = FormattableString.Invariant($"map=({visit.Map.x:F4},{visit.Map.y:F4}), altitude={visit.Package.transform.position.y:F1} m, path={visit.Walk.Length:F1} m, max route error={worstError:F3} m\nopen_ms={buildMs:F0}, unique_mesh_triangles={triangles}, renderer={SystemInfo.graphicsDeviceName}");
            visit.Walk.ShowProgress(0f);
            foreach (int light in quick ? new[] { 38 } : Daylight)
            {
                visit.SetSunAltitude(light);
                Capture(visit, output, $"ground-{light}.png");
                if (light == 38)
                {
                    visit.SetBankReflectionVisible(false);
                    try { RegionTerrainViewMenu.Capture(camera, output, "ground-38-sky-only.png"); }
                    finally { visit.SetBankReflectionVisible(true); }
                }
                if (light == 38 && !quick)
                {
                    bool post = visit.PostProcessing;
                    visit.PostProcessing = false;
                    try { RegionTerrainViewMenu.Capture(camera, output, "ground-38-without-post.png"); }
                    finally { visit.PostProcessing = post; }
                    visit.Package.SetCoverVisible(false);
                    Capture(visit, output, "ground-38-without-props.png");
                    visit.Package.SetGroundColourVisible(false);
                    Capture(visit, output, "ground-38-clay.png");
                    visit.Package.SetGroundColourVisible(true);
                    visit.Package.SetCoverVisible(true);
                    var water = visit.Package.transform.Find("River surface").gameObject;
                    water.SetActive(false);
                    try
                    {
                        RegionGroundExposure.Append(output, "ground-38", RegionGroundExposure.Measure(camera,
                            item => item.gameObject.name == "Alpine valley terrain", new[] { 0f, 30f, 85f }));
                    }
                    finally { water.SetActive(true); }
                }
            }
            visit.SetSunAltitude(38f);
            visit.Walk.ShowProgress(.39f);
            Capture(visit, output, "riffle-38.png");
            visit.Walk.ShowProgress(1f);
            if (visit.Walk.Progress < .999f) throw new InvalidOperationException("The walking route cannot reach its end.");
            if (quick) return;

            foreach (int light in Daylight)
            {
                visit.SetSunAltitude(light);
                Transform valley = visit.Package.transform;
                Vector3 eye = valley.TransformPoint(new Vector3(-33f, 38f, -39f));
                Vector3 look = valley.TransformPoint(new Vector3(2f, 17f, 94f));
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
                Capture(visit, output, $"overview-{light}.png");
            }
        }

        private static void Capture(RegionAlpineRiverVisit visit, string output, string name)
        {
            if (!visit.RefreshBankReflection(16f / 9f))
                throw new InvalidOperationException("The URP camera could not render the alpine bank reflection.");
            RegionTerrainViewMenu.Capture(visit.View, output, name);
        }

        private static void Finish(string output, string result, int exitCode)
        {
            EditorApplication.update -= Tick;
            SessionState.EraseString(OutputKey);
            if (_stage == 2) Time.timeScale = _savedTimeScale;
            File.WriteAllText(Path.Combine(output, "alpine-smoke.txt"), result);
            Debug.Log(result);
            EditorApplication.Exit(exitCode);
        }
    }
}
