using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 掘れる地形の試作（VGS-025）を再生して歩く入口と、自動の測定。再生開始でスクリプトが読み込み直されるので、出力先は SessionState に持つ。
    /// </summary>
    [InitializeOnLoad]
    public static class RegionDigWalkSmoke
    {
        private const string OutputKey = "Vastcore.RegionMap.DigWalkSmoke.Output";
        private const double TimeoutSeconds = 420.0;
        private static double _startedAt;

        static RegionDigWalkSmoke()
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(OutputKey, ""))) EditorApplication.update += Tick;
        }

        [MenuItem("Vastcore/Region Map/Play Dig Prototype (VGS-025)")]
        public static void Play()
        {
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            RegionDigMenu.Create().gameObject.AddComponent<RegionDigWalk>();
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            EditorApplication.isPlaying = true;
        }

        /// <summary>コマンドライン用。自動で歩いて掘り、dig-walk.csv・dig-walk-frames.csv・play-*.png を -regionOut へ書いて終了する。-batchmode は付けない。</summary>
        public static void RunFromCommandLine()
        {
            string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/dig-walk"));
            Directory.CreateDirectory(output);
            RegionTerrainViewMenu.UseBuildQuality();
            RegionDigMenu.Create().gameObject.AddComponent<RegionDigWalk>();
            SessionState.SetString(OutputKey, output);
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "RegionDig 1920x1080");
            EditorApplication.update += Tick;
            EditorApplication.isPlaying = true;
        }

        private static void Tick()
        {
            if (_startedAt <= 0.0) _startedAt = EditorApplication.timeSinceStartup;
            if (EditorApplication.timeSinceStartup - _startedAt > TimeoutSeconds) End(new TimeoutException("The dig walk did not finish."));
            if (!EditorApplication.isPlaying || Time.frameCount < 4) return;
            var walk = UnityEngine.Object.FindFirstObjectByType<RegionDigWalk>();
            if (!walk || walk.GetComponent<RegionDigWalkCheck>()) return;
            string output = SessionState.GetString(OutputKey, "");
            ShaderUtil.allowAsyncCompilation = false;
            var check = walk.gameObject.AddComponent<RegionDigWalkCheck>();
            check.Output = output;
            check.Shot = name => RegionTerrainViewMenu.Capture(walk.Prototype.Eye, output, name + ".png");
            check.Finished = End;
        }

        private static void End(Exception error)
        {
            EditorApplication.update -= Tick;
            SessionState.EraseString(OutputKey);
            if (error != null) Debug.LogException(error);
            EditorApplication.Exit(error == null ? 0 : 1);
        }
    }
}
