using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Vastcore.RegionMap.Editor
{
    [InitializeOnLoad]
    public static class RegionAlpineRiverVignetteReview
    {
        public const string MenuPath = "Vastcore/Region Map/Environment Packages/Alpine River (30 m Review)";
        private const string Assets = "Assets/Art/EnvironmentPackages/AlpineRiverVignette/";
        private const string Pending = "Vastcore.AlpineRiverVignette.Pending";
        private const string Output = "Vastcore.AlpineRiverVignette.Output";
        private const string InitialQuality = "Vastcore.AlpineRiverVignette.Quality";
        private static RegionAlpineRiverVignette _stage;
        private static string _buildEvidence;

        static RegionAlpineRiverVignetteReview()
        {
            EditorApplication.playModeStateChanged += OnPlayState;
        }

        [MenuItem(MenuPath)]
        public static void OpenReview()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SessionState.EraseString(Output);
            EnterPreview();
        }

        public static void CaptureFromCommandLine()
        {
            string folder = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/alpine-vignette"));
            Directory.CreateDirectory(folder);
            SessionState.SetString(Output, folder);
            ShaderUtil.allowAsyncCompilation = false;
            EnterPreview();
        }

        private static void EnterPreview()
        {
            SessionState.SetInt(InitialQuality, QualitySettings.GetQualityLevel());
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(Pending, true);
            EditorApplication.isPlaying = true;
        }

        private static void OnPlayState(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                int originalQuality = SessionState.GetInt(InitialQuality, -1);
                if (originalQuality >= 0 && originalQuality != QualitySettings.GetQualityLevel())
                    QualitySettings.SetQualityLevel(originalQuality, true);
                SessionState.EraseInt(InitialQuality);
                SessionState.EraseBool(Pending);
                return;
            }
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
            SessionState.EraseBool(Pending);
            string folder = SessionState.GetString(Output, "");
            try
            {
                RegionTerrainViewMenu.UseBuildQuality();
                var watch = Stopwatch.StartNew();
                _stage = RegionAlpineRiverVignette.Create(LoadSampleAsset);
                watch.Stop();
                var geometry = _stage.GetComponentsInChildren<MeshFilter>()
                    .Where(x => x.sharedMesh && x.TryGetComponent<MeshRenderer>(out _)).ToArray();
                long DrawnTriangles(MeshFilter filter) =>
                    Enumerable.Range(0, filter.sharedMesh.subMeshCount).Sum(i => (long)filter.sharedMesh.GetIndexCount(i) / 3);
                _buildEvidence = FormattableString.Invariant(
                    $"menu = {MenuPath}\nplane = standalone Play Mode, {SceneLabel()}\nbuild_ms={watch.Elapsed.TotalMilliseconds:F1}\nrendered_mesh_instances={geometry.Length}; placed_mesh_triangles={geometry.Sum(DrawnTriangles)}\nrenderer={SystemInfo.graphicsDeviceName}");
                if (folder.Length > 0) EditorApplication.delayCall += Capture;
                else EditorApplication.ExecuteMenuItem("Window/General/Game");
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                if (folder.Length > 0) Finish(folder, error.ToString(), 1);
                else EditorApplication.isPlaying = false;
            }
        }

        private static string SceneLabel() =>
            "fixed 1.65 m eye view, 42 deg vertical FOV, sun altitude 38 deg";

        private static UnityEngine.Object LoadSampleAsset(string key, Type type)
        {
            if (type == typeof(GameObject)) return AssetDatabase.LoadAssetAtPath(Assets + key + ".fbx", type);
            if (type == typeof(Shader)) return AssetDatabase.LoadAssetAtPath(Assets + key + ".shader", type);
            var image = AssetDatabase.LoadAssetAtPath(Assets + key + ".jpg", type);
            return image ? image : AssetDatabase.LoadAssetAtPath(Assets + key + ".png", type);
        }

        private static void Capture()
        {
            string folder = SessionState.GetString(Output, "");
            try
            {
                if (!EditorApplication.isPlaying || !_stage || !(_stage.View && _stage.View.isActiveAndEnabled))
                    throw new InvalidOperationException("The fixed alpine camera is absent from the normal preview.");
                _stage.ShowEyeView();
                _stage.FreezeWater(4.25f);
                TakePicture(folder, "ground-38.png");
                bool full = RegionMapMenu.Argument("-alpineVignetteQuick", "false") != "true";
                if (full)
                {
                    _stage.ShowReflection(false);
                    RegionTerrainViewMenu.Capture(_stage.View, folder, "ground-38-without-reflection.png");
                    _stage.ShowReflection(true);
                    _stage.PostProcessing = false;
                    RegionTerrainViewMenu.Capture(_stage.View, folder, "ground-38-without-post.png");
                    _stage.PostProcessing = true;

                    _stage.ShowCover(false);
                    TakePicture(folder, "ground-38-without-props.png");
                    _stage.ShowMaterial(false);
                    _stage.Water.enabled = false;
                    RegionTerrainViewMenu.Capture(_stage.View, folder, "ground-38-clay.png");
                    _stage.ShowMaterial(true);
                    _stage.ShowCover(true);

                    try
                    {
                        RegionGroundExposure.Append(folder, "ground-38",
                            RegionGroundExposure.Measure(_stage.View, renderer => renderer == _stage.Ground, new[] { 0f, 10f, 30f }));
                    }
                    finally { _stage.Water.enabled = true; }

                    _stage.ShowShoreDetail();
                    TakePicture(folder, "shore-38.png");
                    _stage.ShowOverview();
                    TakePicture(folder, "overview-38.png");
                    _stage.ShowGrassDetail();
                    TakePicture(folder, "grass-38.png");
                    _stage.ShowHeroRockDetail();
                    TakePicture(folder, "hero-rock-38.png");
                }
                Finish(folder, "PASS: Alpine River (30 m Review) → Play Mode → fixed camera → frames\n"
                    + _buildEvidence + "\nHDR=" + _stage.View.allowHDR
                    + "; depth and opaque textures required; bank reflection rendered.", 0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(folder, error.ToString(), 1);
            }
        }

        private static void TakePicture(string folder, string file)
        {
            if (!_stage.RefreshReflection()) throw new InvalidOperationException("The URP bank reflection request was rejected.");
            RegionTerrainViewMenu.Capture(_stage.View, folder, file);
        }

        private static void Finish(string folder, string message, int status)
        {
            SessionState.EraseString(Output);
            File.WriteAllText(Path.Combine(folder, "vignette-smoke.txt"), message + "\n");
            Debug.Log(message);
            EditorApplication.Exit(status);
        }
    }
}
