using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Vastcore.RegionMap.Characters;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 探索を再生し、地上へ降りて、キャラクターで歩ける所まで進める。エディタの「徒歩で試す」と、窓なしの撮影が使う。
    /// 撮影: Unity.exe -batchmode -projectPath . -executeMethod Vastcore.RegionMap.Editor.CharacterWalkTrial.RunFromCommandLine
    ///       -characterOut D:/out -characters surveyor,windreader,courier [-walkAt 地図x,地図y]
    /// </summary>
    [InitializeOnLoad]
    public static class CharacterWalkTrial
    {
        private const string PendingKey = "Vastcore.CharacterWalkTrial.Pending";
        private const string ShotsKey = "Vastcore.CharacterWalkTrial.Shots";
        private const string PlaceKey = "Vastcore.CharacterWalkTrial.Place";
        private const double TimeoutSeconds = 420.0;
        private static double _startedAt;
        private static int _settled;
        private static bool _shooting;

        static CharacterWalkTrial()
        {
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredEditMode) return;
                // 試した後の普通の再生は、元の体に戻す
                Environment.SetEnvironmentVariable(CharacterWalker.Variable, null);
                SessionState.EraseString(PendingKey);
            };
        }

        public static void Begin(string id)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("再生を止めてから試してください。");
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Environment.SetEnvironmentVariable(CharacterWalker.Variable, id);
            Enter("");
        }

        public static void RunFromCommandLine()
        {
            string output = Path.GetFullPath(RegionMapMenu.Argument("-characterOut", "artifacts/characters"));
            Directory.CreateDirectory(output);
            ShaderUtil.allowAsyncCompilation = false;
            EditorUtility.audioMasterMute = true;   // 窓なしの撮影では音を鳴らさない
            SessionState.SetString(ShotsKey, output);
            Enter(RegionMapMenu.Argument("-walkAt", ""));
        }

        private static void Enter(string place)
        {
            RegionMapMenu.EnsureExplorerScene();
            EditorSceneManager.OpenScene(RegionMapMenu.ExplorerScenePath);
            RegionExplorerSmoke.ApplyRegionArguments();
            SessionState.SetString(PlaceKey, place);
            SessionState.SetString(PendingKey, "dive");
            EditorApplication.isPlaying = true;
        }

        private static void Tick()
        {
            string pending = SessionState.GetString(PendingKey, "");
            if (pending.Length == 0 || !EditorApplication.isPlaying || _shooting) return;
            string output = SessionState.GetString(ShotsKey, "");
            if (_startedAt <= 0.0) _startedAt = EditorApplication.timeSinceStartup;
            if (EditorApplication.timeSinceStartup - _startedAt > TimeoutSeconds) { End(output, "FAIL: 地上へ降りるまでが時間内に終わらなかった（" + pending + "）"); return; }
            var explorer = Object.FindFirstObjectByType<RegionExplorer>();
            if (explorer == null || !explorer.IsReady) return;
            if (pending == "dive")
            {
                string[] at = SessionState.GetString(PlaceKey, "").Split(',');
                if (at.Length == 2) explorer.MoveCursor(float.Parse(at[0], CultureInfo.InvariantCulture), float.Parse(at[1], CultureInfo.InvariantCulture));
                if (!explorer.DiveToOpenWorldAtCursor()) return;
                SessionState.SetString(PendingKey, "land");
                return;
            }
            var world = explorer.WorldSession;
            if (world.Mode != RegionWorldMode.OpenWorld3D || world.Streamer.PendingBuildCount != 0) { _settled = 0; return; }
            if (output.Length == 0) { SessionState.EraseString(PendingKey); return; }
            if (_settled++ < 120) return;
            _shooting = true;
            var shots = new GameObject("Character walk shots").AddComponent<CharacterWalkShots>();
            shots.World = world;
            shots.Ids = RegionMapMenu.Argument("-characters", "surveyor,windreader,courier").Split(',');
            shots.Output = output;
            shots.Done = result => End(output, result);
        }

        private static void End(string output, string result)
        {
            SessionState.EraseString(PendingKey);
            SessionState.EraseString(ShotsKey);
            if (output.Length == 0) { Debug.LogError("[Character] " + result); return; }
            File.WriteAllText(Path.Combine(output, "field-result.txt"), result);
            Debug.Log("[Character] " + result);
            EditorApplication.Exit(result.StartsWith("PASS", StringComparison.Ordinal) ? 0 : 1);
        }
    }
}
