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
    public static class RegionSeaCoveReview
    {
        private const string OutputKey = "Vastcore.SeaCove.ReviewOutput";
        private static readonly int[] Daylight = { 60, 38, 20, 10 };
        private static double _deadline;
        private static RegionExplorer _explorer;
        private static int _stage;
        private static string _measurement;
        private static double _visitRequestedAt;
        private static float _savedTimeScale = 1f;
        private static RegionSeaCoveVisit _visit;

        static RegionSeaCoveReview()
        {
            if (SessionState.GetString(OutputKey, "").Length > 0) BeginReview();
        }

        [MenuItem("Vastcore/Region Map/Environment Packages/Sea Cliff Cove (Seed 9)")]
        public static void PlaySeed()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            OpenSeed();
        }

        public static void CaptureFromCommandLine()
        {
            string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/sea-cove"));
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
            explorer.FindProperty("_spec.Seed").intValue = SeedArgument();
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
                    throw new TimeoutException("Waiting for Sea Cove step " + _stage);
                if (!EditorApplication.isPlaying) return;
                if (_stage == 0)
                {
                    _explorer = Object.FindFirstObjectByType<RegionExplorer>();
                    if (!_explorer || !_explorer.IsReady) return;
                    _visitRequestedAt = EditorApplication.timeSinceStartup;
                    if (_explorer.Region.Spec.Seed != SeedArgument() || !GameObject.Find(RegionSeaCove.Label) || !_explorer.OpenSeaCove())
                        throw new InvalidOperationException("The sea cove is missing from the map menu of seed " + SeedArgument() + ".");
                    _stage = 1;
                    return;
                }
                if (_stage == 3)
                {
                    if (SceneManager.GetSceneByName(RegionSeaCove.Label).isLoaded) return;
                    if (!_explorer || !_explorer.IsReady || !_explorer.gameObject.activeInHierarchy ||
                        _explorer.Region.Spec.Seed != SeedArgument() || !GameObject.Find(RegionSeaCove.Label))
                        throw new InvalidOperationException("The regional map did not resume after the visit.");
                    Finish(output, "PASS: seed " + SeedArgument() + " map → sea cove → same map\n" + _measurement, 0);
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

                var visit = Object.FindFirstObjectByType<RegionSeaCoveVisit>();
                if (!visit) return;
                if (_explorer.gameObject.activeInHierarchy || SceneManager.GetActiveScene() != visit.gameObject.scene)
                    throw new InvalidOperationException("The cove view and the map are active together.");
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

        private static void TakeViews(RegionSeaCoveVisit visit, string output)
        {
            Camera camera = visit.View;
            bool quick = RegionMapMenu.Argument("-coveQuick", "false") == "true";
            double buildMs = (EditorApplication.timeSinceStartup - _visitRequestedAt) * 1000;
            var residentMeshes = visit.Package.GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh).Where(m => m).Distinct();
            long triangles = residentMeshes.Sum(mesh => Enumerable.Range(0, mesh.subMeshCount).Sum(i => (long)mesh.GetIndexCount(i) / 3));
            visit.Package.SetWaterTime(6.5f);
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
            if (worstError > .25f) throw new InvalidOperationException("The path floats above the terrain: " + worstError);
            _measurement = FormattableString.Invariant($"map=({visit.Map.x:F4},{visit.Map.y:F4}), path={visit.Walk.Length:F1} m, max route error={worstError:F3} m\nopen_ms={buildMs:F0}, unique_mesh_triangles={triangles}, renderer={SystemInfo.graphicsDeviceName}");

            Transform cove = visit.Package.transform;
            void Place((Vector3 Eye, Vector3 Look) view)
            {
                Vector3 eye = cove.TransformPoint(view.Eye), look = cove.TransformPoint(view.Look);
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye));
            }
            foreach (int light in quick ? new[] { 38 } : Daylight)
            {
                visit.SetSunAltitude(light);
                Place(RegionSeaCove.Overlook());
                RegionTerrainViewMenu.Capture(camera, output, $"overlook-{light}.png");
                Place(RegionSeaCove.Shoreline());
                RegionTerrainViewMenu.Capture(camera, output, $"shore-{light}.png");
            }
            visit.SetSunAltitude(38f);
            if (!quick)
            {
                Place(RegionSeaCove.Overlook());
                visit.Package.SetCoverVisible(false);
                RegionTerrainViewMenu.Capture(camera, output, "overlook-38-without-props.png");
                visit.Package.SetGroundColourVisible(false);
                RegionTerrainViewMenu.Capture(camera, output, "overlook-38-clay.png");
                visit.Package.SetGroundColourVisible(true);
                visit.Package.SetCoverVisible(true);
                visit.SetPostProcessing(false);
                RegionTerrainViewMenu.Capture(camera, output, "overlook-38-no-post.png");
                visit.SetPostProcessing(true);
                var water = cove.Find("Sea surface").gameObject;
                water.SetActive(false);
                try
                {
                    RegionGroundExposure.Append(output, "overlook-38", RegionGroundExposure.Measure(camera,
                        item => item.gameObject.name == "Cove terrain", new[] { 0f, 40f, 120f }));
                }
                finally { water.SetActive(true); }
            }
            foreach (float progress in new[] { 0f, .45f, .78f, 1f })
            {
                visit.Walk.ShowProgress(progress);
                RegionTerrainViewMenu.Capture(camera, output, FormattableString.Invariant($"walk-{progress * 100f:F0}.png"));
            }
            if (visit.Walk.Progress < .999f) throw new InvalidOperationException("The walking route cannot reach its end.");
            visit.Walk.ShowProgress(0f);
            if (quick) return;
            Vector3 high = cove.TransformPoint(new Vector3(-110f, 135f, -250f));
            camera.transform.SetPositionAndRotation(high, Quaternion.LookRotation(cove.TransformPoint(new Vector3(70f, 4f, -15f)) - high));
            RegionTerrainViewMenu.Capture(camera, output, "aerial-38.png");
        }

        private static int SeedArgument() =>
            int.Parse(RegionMapMenu.Argument("-regionSeed", RegionSeaCove.SampleSeed.ToString()), System.Globalization.CultureInfo.InvariantCulture);

        private static void Finish(string output, string result, int exitCode)
        {
            EditorApplication.update -= Tick;
            SessionState.EraseString(OutputKey);
            if (_stage == 2) Time.timeScale = _savedTimeScale;
            File.WriteAllText(Path.Combine(output, "cove-smoke.txt"), result);
            Debug.Log(result);
            EditorApplication.Exit(exitCode);
        }
    }
}
