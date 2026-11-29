using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Vastcore.Voyage.Editor
{
    /// <summary>
    /// 遊びの入口のシーン（Assets/Scenes/Voyage.unity）を作り、ビルドの最初のシーンにする。
    /// 船の模型（ModernCity の小物・CNT の木箱と樽）と材質の型を VoyageBootstrap の欄へ入れる。
    /// </summary>
    public static class VoyageSceneMenu
    {
        public const string ScenePath = "Assets/Scenes/Voyage.unity";
        private const string ArtFolder = "Assets/Art/Voyage";
        private const string LitPath = ArtFolder + "/VoyageLit.mat";
        private const string SkyPath = ArtFolder + "/VoyageSky.mat";
        private static readonly string[] PropFolders = { "Assets/Art/ModernCity/Prefabs/Props", "Assets/Art/Models/CNT" };

        [MenuItem("Vastcore/Voyage/Create Or Update Voyage Scene")]
        public static void CreateOrUpdateScene()
        {
            EnsureScene();
            EditorSceneManager.OpenScene(ScenePath);
        }

        /// <summary>シーンが無ければ作り、あれば入口の欄を最新の模型の一覧で埋め直す。</summary>
        public static void EnsureScene()
        {
            if (!AssetDatabase.IsValidFolder(ArtFolder)) AssetDatabase.CreateFolder("Assets/Art", "Voyage");
            Material lit = EnsureLit();
            Material sky = EnsureSky();

            Scene scene;
            if (File.Exists(ScenePath)) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject("Voyage");
                go.AddComponent<VoyageBootstrap>();
            }
            VoyageBootstrap boot = UnityEngine.Object.FindFirstObjectByType<VoyageBootstrap>();
            if (boot == null) boot = new GameObject("Voyage").AddComponent<VoyageBootstrap>();
            boot.LitTemplate = lit;
            boot.Skybox = sky;
            boot.PlankAlbedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg");
            boot.PlankNormal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_nor_gl_2k.jpg");
            boot.ContainerAlbedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/shipping_container/shipping_container_diff_2k.jpg");
            boot.ContainerNormal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/shipping_container/shipping_container_nor_gl_2k.jpg");
            boot.CanvasAlbedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/field_canvas_burlap/field_canvas_burlap_diff_1k.jpg");
            boot.CanvasNormal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/field_canvas_burlap/field_canvas_burlap_nor_gl_1k.jpg");
            boot.IronAlbedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/forged_weathered_iron/forged_weathered_iron_diff_1k.jpg");
            boot.IronNormal = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/forged_weathered_iron/forged_weathered_iron_nor_gl_1k.jpg");
            boot.Props = CollectProps();
            EditorUtility.SetDirty(boot);
            RenderSettings.skybox = sky;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            PutFirstInBuild();
            AssetDatabase.SaveAssets();
            Debug.Log("[Voyage] シーンを用意しました: " + ScenePath + "（模型 " + boot.Props.Count + " 種）");
        }

        private static Material EnsureLit()
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(LitPath);
            if (m != null) return m;
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, LitPath);
            return m;
        }

        private static Material EnsureSky()
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(SkyPath);
            if (m == null)
            {
                m = new Material(Shader.Find("Skybox/Procedural"));
                AssetDatabase.CreateAsset(m, SkyPath);
            }
            // 午後の高空。地平は雲海の色に寄せる
            m.SetFloat("_SunDisk", 2f);
            m.SetFloat("_SunSize", 0.03f);
            m.SetFloat("_SunSizeConvergence", 6f);
            m.SetFloat("_AtmosphereThickness", 0.82f);
            m.SetColor("_SkyTint", new Color(0.48f, 0.55f, 0.66f));
            m.SetColor("_GroundColor", new Color(0.78f, 0.82f, 0.88f));
            m.SetFloat("_Exposure", 1.25f);
            EditorUtility.SetDirty(m);
            return m;
        }

        private static List<VoyageProp> CollectProps()
        {
            var props = new List<VoyageProp>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in PropFolders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (string guid in AssetDatabase.FindAssets("t:GameObject", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (!seen.Add(name)) continue;
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab != null) props.Add(new VoyageProp { Name = name, Prefab = prefab });
                }
            }
            return props.OrderBy(p => p.Name).ToList();
        }

        /// <summary>Voyage シーンをビルドの最初に置く（ほかのシーンの並びは変えない）。</summary>
        private static void PutFirstInBuild()
        {
            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Count > 0 && scenes[0].path == ScenePath) return;
            scenes.RemoveAll(s => s.path == ScenePath);
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }

    /// <summary>
    /// 遊びの流れを Editor で再生し、決まった場面を画像に残す確認用の入口。
    /// 起動例: Unity.exe -projectPath . -executeMethod Vastcore.Voyage.Editor.VoyageSmoke.RunFromCommandLine -voyageOut D:/AI-Runs/VastCore/voyage-shots
    /// 再生開始でスクリプトが読み込み直されるので、進み具合は SessionState に持つ。
    /// </summary>
    [InitializeOnLoad]
    public static class VoyageSmoke
    {
        private const string OutputKey = "Vastcore.Voyage.Smoke.Output";
        private const string StepKey = "Vastcore.Voyage.Smoke.Step";
        private const string QuitKey = "Vastcore.Voyage.Smoke.Quit";
        private static double _nextAt;
        private static double _startedAt;
        private static bool _locked;
        private static readonly System.Text.StringBuilder Log = new System.Text.StringBuilder();

        private const string ExitKey = "Vastcore.Voyage.Smoke.ExitPending";

        static VoyageSmoke()
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(OutputKey, ""))) EditorApplication.update += Tick;
            // 再生の終わりで領域が読み直されると delayCall が消えるので、終了の予約は SessionState に残して読み直しの後に実行する
            if (SessionState.GetBool(ExitKey, false)) EditorApplication.update += ExitWhenStopped;
        }

        private static void ExitWhenStopped()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            EditorApplication.update -= ExitWhenStopped;
            SessionState.EraseBool(ExitKey);
            EditorApplication.Exit(0);
        }

        [MenuItem("Vastcore/Voyage/Run Screen Capture")]
        public static void RunFromMenu()
        {
            Start(Path.GetFullPath("Temp/voyage-shots"), false);
        }

        public static void RunFromCommandLine()
        {
            string output = Argument("-voyageOut", "Temp/voyage-shots");
            Start(Path.GetFullPath(output), true);
        }

        private static void Start(string output, bool quit)
        {
            Directory.CreateDirectory(output);
            VoyageSceneMenu.EnsureScene();
            EditorSceneManager.OpenScene(VoyageSceneMenu.ScenePath);
            SessionState.SetString(OutputKey, output);
            SessionState.SetInt(StepKey, 0);
            SessionState.SetBool(QuitKey, quit);
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Voyage 1920x1080");
            EditorApplication.update += Tick;
            EditorApplication.isPlaying = true;
        }

        private static string Argument(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return fallback;
        }

        // 手順: (待つ秒数, 動作, 撮る名前)
        private static readonly (float wait, string action, string shot)[] Steps =
        {
            (4.0f, "", "01-title-press"),
            (0.5f, "title-menu", ""),
            (1.5f, "", "02-title-menu"),
            (0.2f, "new-game", ""),
            (4.6f, "", "03-quarters-wake"),
            (0.2f, "look:quarters-desk", ""),
            (1.2f, "", "04-quarters-desk"),
            (0.2f, "look:shower", ""),
            (1.2f, "", "05-shower"),
            (0.2f, "look:galley", ""),
            (1.5f, "", "06-galley-kitchen"),
            (0.2f, "look:mess", ""),
            (1.2f, "", "07-galley-mess"),
            (0.2f, "look:storage", ""),
            (1.2f, "", "08-storage"),
            (0.2f, "look:hangar", ""),
            (1.2f, "", "09-hangar"),
            (0.2f, "look:deck", ""),
            (1.2f, "", "10-deck"),
            (0.2f, "look:deck-bow", ""),
            (1.2f, "", "11-deck-bow"),
            (0.2f, "look:bridge", ""),
            (1.2f, "", "12-bridge"),
            (0.2f, "talk:cook", ""),
            (2.5f, "", "13-talk-cook"),
            (0.2f, "talk-next", ""),
            (2.5f, "", "14-talk-cook-choices"),
            (0.2f, "talk-end", ""),
            (0.2f, "pause", ""),
            (0.8f, "", "15-pause"),
            (0.2f, "settings", ""),
            (0.8f, "", "16-settings"),
            (0.2f, "close-all", ""),
            (0.2f, "terminal", ""),
            (6.0f, "", "17-terminal-map"),
            (0.2f, "dive", ""),
            (16.0f, "", "18-ground"),
            (0.2f, "ascend", ""),
            (8.0f, "", "19-map-return"),
            (0.2f, "leave", ""),
            (2.5f, "", "20-bridge-return"),
            (0.2f, "outside", ""),
            (1.5f, "", "21-exterior"),
        };

        private static void Tick()
        {
            string output = SessionState.GetString(OutputKey, "");
            if (string.IsNullOrEmpty(output))
            {
                EditorApplication.update -= Tick;
                return;
            }
            if (!EditorApplication.isPlaying) return;
            if (!_locked)
            {
                // 同じフォルダを使うほかの作業がコードや資産を変えても、撮影中は読み込み直さない
                // （読み直すと画面と音の管理が空になり、途中から絵が止まる）
                EditorApplication.LockReloadAssemblies();
                AssetDatabase.DisallowAutoRefresh();
                _locked = true;
            }
            double now = EditorApplication.timeSinceStartup;
            if (_startedAt <= 0) _startedAt = now;
            if (now - _startedAt > 300)
            {
                Finish(output, "時間切れ");
                return;
            }
            var flow = UnityEngine.Object.FindFirstObjectByType<VoyageFlow>();
            if (flow == null) return;
            if (now < _nextAt) return;
            int step = SessionState.GetInt(StepKey, 0);
            if (step >= Steps.Length)
            {
                Finish(output, "完了");
                return;
            }
            (float wait, string action, string shot) s = Steps[step];
            try
            {
                if (!string.IsNullOrEmpty(s.action))
                {
                    string result = flow.Automate(s.action);
                    Log.AppendLine(step + " " + s.action + " -> " + result);
                }
                if (!string.IsNullOrEmpty(s.shot))
                {
                    ScreenCapture.CaptureScreenshot(Path.Combine(output, s.shot + ".png"));
                    Log.AppendLine(step + " shot " + s.shot + " " + flow.Automate("state"));
                }
            }
            catch (Exception e)
            {
                Log.AppendLine(step + " 例外: " + e.GetType().Name + " " + e.Message);
                Finish(output, "例外で中止");
                return;
            }
            File.WriteAllText(Path.Combine(output, "log.txt"), Log.ToString());
            SessionState.SetInt(StepKey, step + 1);
            int nextStep = step + 1;
            _nextAt = now + (nextStep < Steps.Length ? Steps[nextStep].wait : 1.0);
        }

        private static void Finish(string output, string why)
        {
            Log.AppendLine("finish: " + why);
            File.WriteAllText(Path.Combine(output, "log.txt"), Log.ToString());
            EditorApplication.update -= Tick;
            SessionState.EraseString(OutputKey);
            if (_locked)
            {
                _locked = false;
                AssetDatabase.AllowAutoRefresh();
                EditorApplication.UnlockReloadAssemblies();
            }
            bool quit = SessionState.GetBool(QuitKey, false);
            if (quit)
            {
                SessionState.SetBool(ExitKey, true);
                EditorApplication.update += ExitWhenStopped;
            }
            EditorApplication.isPlaying = false;
        }
    }
}
