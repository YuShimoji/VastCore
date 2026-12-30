using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 探索シーンを通常の Editor で再生し、決まった操作をして Game ビューを画像に残す確認用の入口。
    /// 起動例: Unity.exe -projectPath . -executeMethod Vastcore.RegionMap.Editor.RegionExplorerSmoke.RunFromCommandLine -regionOut artifacts/region-map
    /// 再生開始でスクリプトが読み込み直されるので、進み具合は SessionState に持つ。
    /// </summary>
    [InitializeOnLoad]
    public static class RegionExplorerSmoke
    {
        private const string OutputKey = "Vastcore.RegionMap.Smoke.Output";
        private const string StepKey = "Vastcore.RegionMap.Smoke.Step";
        // 撮る手順の種類。空なら通常の手順、DevelopmentMode なら現代試作の街の拡大
        private const string ModeKey = "Vastcore.RegionMap.Smoke.Mode";
        private const string DevelopmentMode = "development";
        private const string GrasslandGroundMode = "grassland-ground";
        private const string DroneLookMode = "drone-look";
        // 地図の指定地点へダイブし、着地して読み込みが落ち着いた地上を撮る（-groundLook x,y。地点は DroneLookKey に持つ）。
        // 地表の見え方の小さな確認（段1、DS-017「テストの効率」）に使う
        private const string GroundLookMode = "ground-look";
        private const string DroneLookKey = "Vastcore.RegionMap.Smoke.DroneLook";
        private const int FramesBetweenSteps = 45;
        private const double TimeoutSeconds = 240.0;

        private static int _wait;
        private const int MotionWaitFrames = 600;
        private static int _motionWait;
        private static double _startedAt;
        private static double _readyAt;
        // 連続撮影（-regionClip 秒数）。開始直後の画面を 1 秒に ClipFps 枚ずつ clip/ へ残す
        private const string ClipKey = "Vastcore.RegionMap.ExplorerSmoke.Clip";
        private const double ClipFps = 10.0;
        private static double _clipUntil;
        private static double _clipNext;
        private static int _clipFrame;
        private static Vector2 _driftAtReady;
        // 細部の地形（RegionDetailLayer）ができて見えるまで待つ。拡大してから見えるまでの秒数を記録する
        private const double DetailTimeoutSeconds = 240.0;
        private static bool _awaitDetail;
        private static double _detailStartedAt;
        private static double _detailDeadline;
        private static string _detailLabel;
        // 細部を作っている間の、更新と更新の最長の間隔（画面が止まっていないかの目安）
        private static double _lastTickAt;
        private static double _longestGap;
        private static double _idleLongestGap;
        private static readonly System.Text.StringBuilder DetailLog = new System.Text.StringBuilder();
        // 草原へのダイブ（grassland-ground）で、降下から着地後までのフレーム時間と草の出そろいを記録する
        private const float LandingRecordAfterGrass = 2f;
        private const float LandingRecordLimit = 30f;
        private const float LandingFrameLimitMs = 33f;
        private static readonly System.Text.StringBuilder LandingLog = new System.Text.StringBuilder();
        private static readonly System.Collections.Generic.List<(float At, float Ms, float Loop)> LandingFrames =
            new System.Collections.Generic.List<(float, float, float)>();
        // Editor の再描画を除いたゲーム側の時間（PlayerLoop）と GC の停止時間。フレーム時間は Editor の処理でも揺れる
        private static Unity.Profiling.ProfilerRecorder _playerLoop, _gcCollect;
        private static float _landingHold;
        private static bool _landingRecording;
        private static int _landingFrame;
        private static float _landingStart, _landedAt, _streamSettledAt;
        private static int _ecologyMax;

        static RegionExplorerSmoke()
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(OutputKey, ""))) EditorApplication.update += Tick;
        }

        public static void RunFromCommandLine()
        {
            string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map"));
            Directory.CreateDirectory(output);
            RegionMapMenu.EnsureExplorerScene();
            EditorSceneManager.OpenScene(RegionMapMenu.ExplorerScenePath);
            bool grassland = RegionMapMenu.Argument("-grasslandGround", "false") == "true";
            // 現代試作を指定した時は、街を写真の縮尺まで拡大して撮る短い手順に替える（DevelopmentStep）
            bool development = ApplyRegionArguments();
            // ドローンを地図の指定地点へ派遣し、到着して旋回する上空の画面を撮る（-droneLook x,y）
            string droneLook = RegionMapMenu.Argument("-droneLook", "");
            string groundLook = RegionMapMenu.Argument("-groundLook", "");
            SessionState.SetString(DroneLookKey, groundLook.Length > 0 ? groundLook : droneLook);
            SessionState.SetString(ModeKey, groundLook.Length > 0 ? GroundLookMode
                : droneLook.Length > 0 ? DroneLookMode
                : grassland ? GrasslandGroundMode : development ? DevelopmentMode : "");
            if (grassland) RegionTerrainViewMenu.UseBuildQuality();
            SessionState.SetString(OutputKey, output);
            SessionState.SetInt(StepKey, 0);
            SessionState.SetFloat(ClipKey, float.Parse(RegionMapMenu.Argument("-regionClip", "0"), System.Globalization.CultureInfo.InvariantCulture));
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            // Game ビューの枠の大きさに関係なく、基準の画面サイズで描かせて撮る
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "RegionExplorer 1920x1080");
            EditorApplication.update += Tick;
            EditorApplication.isPlaying = true;
        }

        /// <summary>
        /// 探索シーンを開き、Game ビューを広げて再生を始める。自動の操作も終了もしない（人が触って確かめる時の入口）。
        /// 起動例: Unity.exe -projectPath . -executeMethod Vastcore.RegionMap.Editor.RegionExplorerSmoke.PlayFromCommandLine
        /// </summary>
        public static void PlayFromCommandLine()
        {
            RegionMapMenu.EnsureExplorerScene();
            EditorSceneManager.OpenScene(RegionMapMenu.ExplorerScenePath);
            ApplyRegionArguments();
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            System.Type gameView = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (gameView != null) EditorWindow.GetWindow(gameView).maximized = true;
            EditorApplication.isPlaying = true;
        }

        /// <summary>
        /// コマンドラインの -regionSeed と -regionModern を、開いた探索シーンの RegionExplorer へ入れる。
        /// シーンは保存しない（値は再生へ持ち越される）。指定が無ければ何も変えない。現代試作を指定した時は true。
        /// </summary>
        internal static bool ApplyRegionArguments()
        {
            string seed = RegionMapMenu.Argument("-regionSeed", "");
            bool modern = bool.Parse(RegionMapMenu.Argument("-regionModern", "false"));
            if (seed.Length == 0 && !modern) return false;
            RegionExplorer explorer = Object.FindFirstObjectByType<RegionExplorer>();
            if (explorer == null) return false;
            var serialized = new SerializedObject(explorer);
            if (seed.Length > 0) serialized.FindProperty("_spec.Seed").intValue = int.Parse(seed);
            serialized.FindProperty("_spec.ModernDevelopment").boolValue = modern;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return modern;
        }

        // 現代試作の街を撮る場所（RegionDevelopment.Views の地点と、そこから東・南へのずれ m）と拡大率。
        // ×64 は記号の層（1 セル 約 4.9 m）、×128 から写真の縮尺の細部（3 m 以下）
        private static readonly (string View, float EastMeters, float SouthMeters, string Label)[] DevelopmentShots =
        {
            ("city-1", 0f, 0f, "city-1"),
            ("city-1", 3200f, 0f, "city-1-east"),
            ("city-2", 2800f, 0f, "city-2-east"),
            ("airport", 0f, 0f, "airport"),
        };

        private static readonly float[] DevelopmentZooms = { 64f, 128f, 256f, 512f };

        /// <summary>現代試作の街を拡大して撮る手順の 1 歩。終わった（Finish を呼んだ）時は false。</summary>
        private static bool DevelopmentStep(RegionExplorer explorer, int step, string output)
        {
            RegionData data = explorer.Region;
            if (data.Development == null)
            {
                Finish(output, "FAIL: seed " + data.Spec.Seed + " では都市・幹線・空港を配置できなかった", 1);
                return false;
            }
            if (step == 0)
            {
                Capture(output, "development-0-region.png");
                return true;
            }

            int shot = (step - 1) / 2;
            int total = DevelopmentShots.Length * DevelopmentZooms.Length;
            if (shot >= total)
            {
                File.WriteAllText(Path.Combine(output, "explorer-detail-result.txt"), DetailLog.ToString());
                Finish(output, string.Format("PASS: 現代試作 seed {0} の {1} か所を ×{2:0}〜×{3:0} で撮った、画面 {4}x{5}",
                    data.Spec.Seed, DevelopmentShots.Length, DevelopmentZooms[0], DevelopmentZooms[DevelopmentZooms.Length - 1], Screen.width, Screen.height), 0);
                return false;
            }

            (string view, float east, float south, string label) = DevelopmentShots[shot / DevelopmentZooms.Length];
            float zoom = DevelopmentZooms[shot % DevelopmentZooms.Length];
            if ((step - 1) % 2 == 0)
            {
                foreach ((string name, RegionPosition center) in data.Development.Views())
                {
                    if (name != view) continue;
                    float metersPerMapUnit = data.KmPerMapUnit * 1000f;
                    explorer.SetView(zoom, (center.X + east) / metersPerMapUnit, (center.Y + south) / metersPerMapUnit);
                }
                _detailLabel = label + " ×" + zoom.ToString("0");
                _detailStartedAt = EditorApplication.timeSinceStartup;
                // 窓 1 つは 10〜20 秒でできる。出ない時に 16 場面ぶん待ち続けないよう、通常の手順より短く切る
                _detailDeadline = _detailStartedAt + 120.0;
                _awaitDetail = true;
            }
            else
            {
                Capture(output, string.Format("development-{0}-x{1:0}.png", label, zoom));
            }
            return true;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            double tickAt = EditorApplication.timeSinceStartup;
            if (_awaitDetail && _lastTickAt > 0.0) _longestGap = System.Math.Max(_longestGap, tickAt - _lastTickAt);
            else if (!_awaitDetail && _lastTickAt > 0.0 && _readyAt > 0.0) _idleLongestGap = System.Math.Max(_idleLongestGap, tickAt - _lastTickAt);
            _lastTickAt = tickAt;
            if (_startedAt <= 0.0)
            {
                _startedAt = EditorApplication.timeSinceStartup;
                _firstStartedAt = _startedAt;
            }
            string output = SessionState.GetString(OutputKey, "");
            int step = SessionState.GetInt(StepKey, 0);

            RegionExplorer explorer = Object.FindFirstObjectByType<RegionExplorer>();
            if (explorer == null || !explorer.IsReady)
            {
                if (EditorApplication.timeSinceStartup - _startedAt > TimeoutSeconds) Finish(output, "FAIL: 地域の生成が時間内に終わらなかった", 1);
                return;
            }

            if (_readyAt <= 0.0)
            {
                _readyAt = EditorApplication.timeSinceStartup;
                _driftAtReady = explorer.CloudDrift;
                Debug.Log(string.Format("[RegionMap] 再生を始めてから地図が出るまで {0:0.0} 秒", _readyAt - _startedAt));
                Debug.Log("[RegionMap] 差し替えた絵: " + (string.IsNullOrEmpty(explorer.CustomSkin) ? "なし（既定の絵）" : explorer.CustomSkin));
                Debug.Log("[RegionMap] 差し替えた音: " + (string.IsNullOrEmpty(explorer.CustomSound) ? "なし（仮の音）" : explorer.CustomSound));
                WriteSoundFiles(output);
            }

            if (_landingRecording) RecordLandingFrame(explorer.WorldSession);

            if (_wait > 0)
            {
                _wait--;
                return;
            }

            // 動き（SP-021 軸 E）が落ち着いてから次の操作と撮影をする。入力は動きを待たないが、撮る画面は終わりの姿にそろえる
            // 音（軸 F）の予約も、鳴り終わるまで待つ（動きと同じ時計で鳴る）
            if ((explorer.MotionBusy || explorer.SoundPending) && _motionWait < MotionWaitFrames)
            {
                _motionWait++;
                return;
            }
            if (_motionWait >= MotionWaitFrames) Debug.Log("[RegionMap] 動きが " + MotionWaitFrames + " フレームで落ち着かなかった（手順 " + step + "）");
            _motionWait = 0;

            if (SessionState.GetString(ModeKey, "") == GrasslandGroundMode)
            {
                GrasslandGroundStep(explorer, step, output);
                return;
            }
            if (SessionState.GetString(ModeKey, "") == DroneLookMode)
            {
                DroneLookStep(explorer, step, output);
                return;
            }
            if (SessionState.GetString(ModeKey, "") == GroundLookMode)
            {
                GroundLookStep(explorer, step, output);
                return;
            }

            if (_awaitDetail)
            {
                RegionDetailLayer layer = explorer.Detail;
                bool done = layer.Phase == RegionDetailPhase.Ready && layer.Alpha >= 1f;
                double now = EditorApplication.timeSinceStartup;
                if (layer.Phase == RegionDetailPhase.Failed) Finish(output, "FAIL: 細部の作成に失敗した（" + layer.Failure + "）", 1);
                if (!done)
                {
                    if (now > _detailDeadline)
                    {
                        RegionDetail shown = layer.Current;
                        Finish(output, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "FAIL: 細部が時間内に出なかった（{0}。層の状態 {1}、濃さ {2:0.00}、作成 {3} 回、作成中 {4:0.0} 秒、拡大 ×{5:0.##}、出ている窓 {6}）",
                            _detailLabel, layer.Phase, layer.Alpha, layer.BuildCount, layer.BuildSeconds, explorer.Zoom,
                            shown != null ? shown.Data.SizeKm.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " km" : "なし"), 1);
                    }
                    return;
                }
                _awaitDetail = false;
                RegionDetail d = layer.Current;
                string line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}: 窓 {1:0.#} km・{2:0.0} m/セル、拡大してから見えるまで {3:0.0} 秒（作成 {4} ms、描画 {5} ms）、海陸の一致 {6:P1}、川の一致 {7:P0}、標高の差の平均 {8:0.0} m、待つ間の更新の最長間隔 {9:0} ms",
                    _detailLabel, d.Data.SizeKm, d.Data.CellMeters, now - _detailStartedAt, layer.LastBuildMs, layer.LastRenderMs,
                    d.CoastAgreement, d.RiverAgreement, d.MeanHeightDifference, _longestGap * 1000.0);
                _longestGap = 0.0;
                Debug.Log("[RegionMap] 細部 " + line);
                DetailLog.Append(line).Append('\n');
            }

            if (_clipUntil > 0.0)
            {
                double now = EditorApplication.timeSinceStartup;
                if (now >= _clipNext)
                {
                    _clipFrame++;
                    Capture(output, string.Format("clip/f-{0:0000}.png", _clipFrame));
                    _clipNext += 1.0 / ClipFps;
                }
                if (now < _clipUntil) return;
                _clipUntil = 0.0;
                Debug.Log("[RegionMap] 連続撮影 " + _clipFrame + " 枚");
            }

            if (SessionState.GetString(ModeKey, "") == DevelopmentMode)
            {
                if (!DevelopmentStep(explorer, step, output)) return;
                SessionState.SetInt(StepKey, step + 1);
                _wait = FramesBetweenSteps;
                return;
            }

            RegionSite target = explorer.Region.Sites.Count > 0 ? explorer.Region.Sites[0] : null;
            // 細部の確認は、まだ発見していない 2 つ目の地点の上で行う（拡大した表示でのサーチと発見を確かめるため）
            RegionSite second = explorer.Region.Sites.Count > 1 ? explorer.Region.Sites[1] : target;
            switch (step)
            {
                case 0:
                    Capture(output, "explorer-1-start.png");
                    // 音の既定は「なし」（2026-11-25、本人が「既定で切る」と決めた）。開いた直後から次のサーチまで鳴らないことを数で見る
                    _openPlayedBefore = TotalPlayed(explorer.Sounds);
                    SoundLine("開いた直後: 入 " + explorer.SoundEnabled + "、ボタン「音：" + explorer.SoundLevelText + "」、ここまでに鳴らした数 " + _openPlayedBefore);
                    float clipSeconds = SessionState.GetFloat(ClipKey, 0f);
                    if (clipSeconds > 0f)
                    {
                        Directory.CreateDirectory(Path.Combine(output, "clip"));
                        _clipFrame = 0;
                        _clipNext = EditorApplication.timeSinceStartup + 0.5;
                        _clipUntil = _clipNext + clipSeconds;
                    }
                    break;
                case 1:
                    if (target != null)
                    {
                        explorer.MoveCursor(target.MapX + 6f, target.MapY);
                        SearchResult near = explorer.SearchAtCursor();
                        Debug.Log("[RegionMap] 6 離れた位置のサーチ: " + near.Signal);
                    }
                    Capture(output, "explorer-2-signal.png");
                    break;
                case 2:
                    {
                        // 開いた直後のサーチ（手順 1）で鳴らした数を記録し、ボタンで音を入れる（なし → 大 → 中）。この後の場面は音を入れて測る
                        _openPlayed = TotalPlayed(explorer.Sounds) - _openPlayedBefore;
                        _openSilentOk = _openPlayedBefore == 0 && _openPlayed == 0 && !explorer.SoundEnabled;
                        SoundLine("開いた直後のサーチで鳴らした数 " + _openPlayed + "（0 が正しい）、鳴らさなかった予約 " + TotalSilenced(explorer.Sounds));
                        explorer.NextSoundLevel();
                        SoundLine("ボタンで音を入れた: 入 " + explorer.SoundEnabled + "、音量 " + explorer.SoundVolume.ToString("0.0") + "、ボタン「音：" + explorer.SoundLevelText + "」");
                        explorer.NextSoundLevel();
                        SoundLine("次の段: 入 " + explorer.SoundEnabled + "、音量 " + explorer.SoundVolume.ToString("0.0") + "、ボタン「音：" + explorer.SoundLevelText + "」");
                    }
                    if (target != null)
                    {
                        explorer.MoveCursor(target.MapX, target.MapY);
                        SearchResult found = explorer.SearchAtCursor();
                        Debug.Log("[RegionMap] 地点の位置のサーチ: " + found.Signal + " / " + (found.Site != null ? found.Site.Name : "なし"));
                    }
                    Capture(output, "explorer-3-found.png");
                    break;
                case 3:
                    explorer.ShowWholeRegion();
                    break;
                case 4:
                    Capture(output, "explorer-6-whole.png");
                    break;
                case 5:
                    // 地名を「名前と境界」にして、全体表示のまま撮る
                    explorer.NextAreaDisplay();
                    break;
                case 6:
                    Capture(output, "explorer-7-areas.png");
                    break;
                case 7:
                    // 地名を「名前」へ戻す（名前と境界 → なし → 名前）
                    explorer.NextAreaDisplay();
                    explorer.NextAreaDisplay();
                    explorer.ShowFullWidth();
                    explorer.NextCloudOpacity();
                    break;
                case 8:
                    Capture(output, "explorer-4-clouds-thin.png");
                    break;
                case 9:
                    explorer.NextStyle();
                    break;
                case 10:
                    Capture(output, "explorer-5-atlas.png");
                    break;
                case 11:
                    explorer.NextStyle();
                    break;
                case 12:
                    explorer.NextStyle();
                    break;
                case 13:
                    // 細部の確認の準備: 地点の上へ拡大 ×10。まず細部を切った広域の絵を撮る（比べる材料）
                    if (second != null)
                    {
                        explorer.Detail.Enabled = false;
                        explorer.MoveCursor(second.MapX, second.MapY);
                        explorer.SetView(10f, second.MapX, second.MapY);
                    }
                    break;
                case 14:
                    Capture(output, "detail-0-broad-x10.png");
                    break;
                case 15:
                    explorer.Detail.Enabled = true;
                    _detailLabel = "×10";
                    _detailStartedAt = EditorApplication.timeSinceStartup;
                    break;
                case 16:
                    // 細部を作っている最中の画面（広域の絵のまま、札に作成中と出る）
                    Capture(output, "detail-1-building-x10.png");
                    _awaitDetail = true;
                    _detailDeadline = EditorApplication.timeSinceStartup + DetailTimeoutSeconds;
                    break;
                case 17:
                    Capture(output, "detail-2-ready-x10.png");
                    break;
                case 18:
                    // 拡大した表示でも、サーチと発見が同じように働く
                    if (second != null)
                    {
                        explorer.MoveCursor(second.MapX + 1.0f, second.MapY);
                        SearchResult near2 = explorer.SearchAtCursor();
                        Debug.Log("[RegionMap] 細部 ×10 で 1 離れた位置のサーチ: " + near2.Signal);
                        Debug.Log("[RegionMap] 細部 ×10 で発見した地点: " + (near2.Site != null ? near2.Site.Name : "なし"));
                    }
                    break;
                case 19:
                    Capture(output, "detail-3-found-x10.png");
                    break;
                case 20:
                    if (second != null) explorer.SetView(40f, second.MapX, second.MapY);
                    _detailLabel = "×40";
                    _detailStartedAt = EditorApplication.timeSinceStartup;
                    break;
                case 21:
                    Capture(output, "detail-4-building-x40.png");
                    _awaitDetail = true;
                    _detailDeadline = EditorApplication.timeSinceStartup + DetailTimeoutSeconds;
                    break;
                case 22:
                    Capture(output, "detail-5-ready-x40.png");
                    break;
                case 23:
                    if (second != null) explorer.SetView(64f, second.MapX, second.MapY);
                    _detailLabel = "×64";
                    _detailStartedAt = EditorApplication.timeSinceStartup;
                    break;
                case 24:
                    Capture(output, "detail-6-building-x64.png");
                    _awaitDetail = true;
                    _detailDeadline = EditorApplication.timeSinceStartup + DetailTimeoutSeconds;
                    break;
                case 25:
                    Capture(output, "detail-7-ready-x64.png");
                    break;
                case 26:
                    // 描き方を替えると、細部も同じ描き方に描き直される
                    explorer.NextStyle();
                    _detailLabel = "×64 地図帳";
                    _detailStartedAt = EditorApplication.timeSinceStartup;
                    _awaitDetail = true;
                    _detailDeadline = EditorApplication.timeSinceStartup + DetailTimeoutSeconds;
                    break;
                case 27:
                    Capture(output, "detail-8-atlas-x64.png");
                    break;
                case 28:
                    // 縮めると広域へ戻る
                    explorer.SetView(2f, 50f, 50f);
                    break;
                case 29:
                    Capture(output, "detail-9-back-x2.png");
                    Debug.Log("[RegionMap] 縮めた後の細部: " + explorer.Detail.Phase + "、濃さ " + explorer.Detail.Alpha.ToString("0.00"));
                    break;
                case 30:
                    // 縮めてすぐ同じ場所を同じ拡大率へ戻すと、残っている窓がそのまま出る（作り直さない）
                    explorer.SetView(64f, second.MapX, second.MapY);
                    break;
                case 31:
                    Capture(output, "detail-10-again-x64.png");
                    Debug.Log("[RegionMap] 縮めて拡大し直した後の細部: " + explorer.Detail.Phase + "、作成 " + explorer.Detail.BuildCount + " 回");
                    // 窓の外へ動かすと、見える範囲が窓から出る分だけ作り直す
                    explorer.SetView(64f, second.MapX + 1.6f, second.MapY);
                    _detailLabel = "×64 動かした後";
                    _detailStartedAt = EditorApplication.timeSinceStartup;
                    break;
                case 32:
                    Capture(output, "detail-11-panned-building-x64.png");
                    _awaitDetail = true;
                    _detailDeadline = EditorApplication.timeSinceStartup + DetailTimeoutSeconds;
                    break;
                case 33:
                    Capture(output, "detail-12-panned-ready-x64.png");
                    break;
                case 34:
                    // 名前の確認の準備: 描き方を衛星写真へ戻す（地図帳 → 立体 → 衛星写真）
                    explorer.NextStyle();
                    break;
                case 35:
                    explorer.NextStyle();
                    break;
                case 36:
                    // 名前が 2 つ以上ある地点（土地の名と、古い呼び名や記号名）を発見して、カードの別名と由来を撮る
                    RegionSite named = NamedSite(explorer);
                    if (named != null)
                    {
                        explorer.SetView(1f, named.MapX, named.MapY);
                        explorer.MoveCursor(named.MapX, named.MapY);
                        SearchResult foundNamed = explorer.SearchAtCursor();
                        Debug.Log("[RegionMap] 名前が複数ある地点のサーチ: " + foundNamed.Signal + " / " + named.Name + "（名前 " + named.Names.Count + " つ）");
                    }
                    else
                    {
                        Debug.Log("[RegionMap] 名前が複数ある未発見の地点は無い");
                    }
                    break;
                case 37:
                    Capture(output, "explorer-8-named.png");
                    break;
                case 38:
                    // 遠征の規則（SP-021 軸 H）：同じ地域ではじめからやり直し、始めの画面を撮る
                    explorer.SetRules(SearchRules.Expedition);
                    explorer.RestartExpedition();
                    explorer.ShowFullWidth();
                    ExpeditionLine("始め: 野営地 " + explorer.Expedition.StartCamp.Name + "、残り " + explorer.Expedition.DaysLeft + " 日、読める手掛かり " + explorer.Expedition.OpenClues().Count + " 件");
                    break;
                case 39:
                    Capture(output, "expedition-1-start.png");
                    break;
                case 40:
                    {
                        // 読める手掛かりの地点から東へ 5 ずらした所でサーチする（強い反応と方角）
                        RegionClue clue = explorer.Expedition.OpenClues()[0];
                        explorer.MoveCursor(clue.Site.MapX + 5f, clue.Site.MapY);
                        SearchResult near = explorer.SearchAtCursor();
                        ExpeditionLine("手掛かり「" + clue.Title + "」の東 5 でサーチ: " + near.Signal + "・" + RegionCompass.Label(explorer.LastDirection) + "、残り " + explorer.Expedition.DaysLeft + " 日");
                    }
                    break;
                case 41:
                    Capture(output, "expedition-2-direction.png");
                    break;
                case 42:
                    {
                        RegionClue clue = explorer.Expedition.OpenClues()[0];
                        bool read = explorer.ReadClue(clue);
                        ExpeditionLine("手掛かり「" + clue.Title + "」を詳しく読む: " + read + "「" + clue.DetailLine + "」、残り " + explorer.Expedition.DaysLeft + " 日");
                    }
                    break;
                case 43:
                    Capture(output, "expedition-3-clue-read.png");
                    break;
                case 44:
                    {
                        RegionClue clue = explorer.Expedition.OpenClues()[0];
                        explorer.MoveCursor(clue.Site.MapX + 0.8f, clue.Site.MapY);
                        SearchResult found = explorer.SearchAtCursor();
                        ExpeditionLine("その地点でサーチ: " + found.Signal + "、拠点 " + explorer.Expedition.Camps.Count + "、残り " + explorer.Expedition.DaysLeft + " 日、読める手掛かり " + explorer.Expedition.OpenClues().Count + " 件");
                    }
                    break;
                case 45:
                    Capture(output, "expedition-4-found-camp.png");
                    break;
                case 46:
                    {
                        // 拠点から遠い所へカーソルだけ動かす（日数の内訳と、拠点からの線）
                        ExpeditionCamp start = explorer.Expedition.StartCamp;
                        explorer.MoveCursor(Mathf.Clamp(start.MapX + 30f, 5f, 95f), Mathf.Clamp(start.MapY - 22f, 5f, 95f));
                        ExpeditionCost cost = explorer.Expedition.CostAt(explorer.CursorMapPosition.x, explorer.CursorMapPosition.y);
                        ExpeditionLine("遠い所の日数: " + cost.Total + " 日（拠点「" + cost.Camp.Name + "」から " + explorer.Expedition.Km(cost.CampDistance) + " km）");
                    }
                    break;
                case 47:
                    Capture(output, "expedition-5-cost-far.png");
                    break;
                case 48:
                    {
                        // 日数が尽きるまでサーチする。足りない時は出発の野営地へ戻ってサーチする
                        RegionExpedition ex = explorer.Expedition;
                        for (int k = 0; k < 60 && !ex.IsOver; k++)
                        {
                            int before = ex.DaysLeft;
                            explorer.SearchAtCursor();
                            if (ex.DaysLeft == before && !ex.IsOver) explorer.MoveCursor(ex.StartCamp.MapX + 1f, ex.StartCamp.MapY);
                        }
                        ExpeditionLine("使い切り: 終わり " + ex.IsOver + "、発見 " + explorer.Session.Discovered.Count + "、サーチ " + explorer.Session.SearchCount + " 回、使った日数 " + ex.DaysUsed + "、残り " + ex.DaysLeft);
                    }
                    break;
                case 49:
                    Capture(output, "expedition-6-end.png");
                    break;
                case 50:
                    // 前の規則（反応だけ）へ戻せる
                    explorer.SetRules(SearchRules.Signal);
                    if (target != null)
                    {
                        explorer.MoveCursor(target.MapX + 6f, target.MapY);
                        ExpeditionLine("前の規則で 6 離れた位置のサーチ: " + explorer.SearchAtCursor().Signal + "、規則 " + explorer.Rules);
                    }
                    break;
                case 51:
                    Capture(output, "expedition-7-signal-rules.png");
                    break;
                case 52:
                    // 画面の保存はフレームの終わりに行われるので、規則を戻すのは撮った次の段にする
                    explorer.SetRules(SearchRules.Expedition);
                    File.WriteAllText(Path.Combine(output, "expedition-result.txt"), ExpeditionLog.ToString());
                    // この後で別の地域へ移ると数え直しになるので、結果の行に出す数はここで控える
                    _summary = string.Format("発見 {0} / {1}、サーチ {2} 回", explorer.Session.Discovered.Count, explorer.Session.TotalSites, explorer.Session.SearchCount);
                    NamingLog.Length = 0;
                    NamingLine(explorer);
                    break;
                case 53:
                case 56:
                    // 名前の出し方：土地の経緯と音の質感は地域ごとに 1 つ。別の地域を 2 つ続けて作り、全体表示で撮る
                    explorer.NextRegion();
                    _startedAt = EditorApplication.timeSinceStartup;
                    break;
                case 54:
                case 57:
                    explorer.ShowWholeRegion();
                    NamingLine(explorer);
                    break;
                case 55:
                    Capture(output, "naming-1-next-region.png");
                    break;
                case 58:
                    Capture(output, "naming-2-next-region.png");
                    break;
                case 59:
                    File.WriteAllText(Path.Combine(output, "naming-result.txt"), NamingLog.ToString());
                    break;
                case 60:
                    {
                        // 音（SP-021 軸 F）：新しい地域の 1 つ目の地点を見つけ、Esc と同じ入口でカードを閉じる
                        explorer.ShowFullWidth();
                        RegionSite first = explorer.Region.Sites[0];
                        explorer.MoveCursor(first.MapX, first.MapY);
                        SoundLine("地点の位置でサーチ: " + explorer.SearchAtCursor().Signal);
                    }
                    break;
                case 61:
                    explorer.CloseCard();
                    break;
                case 62:
                    // 一覧の行から開く（カードの開く音）
                    explorer.OpenDiscovered(explorer.Region.Sites[0]);
                    break;
                case 63:
                    {
                        // 反応なしの位置（拠点から近く、どの未発見の地点からも反応が届かない所）でサーチする
                        RegionExpedition ex = explorer.Expedition;
                        Vector2 quiet = new Vector2(-1f, -1f);
                        for (float y = 4f; y <= 96f && quiet.x < 0f; y += 2f)
                        for (float x = 4f; x <= 96f && quiet.x < 0f; x += 2f)
                            if (explorer.Session.Sense(x, y).Signal == SearchSignal.None && explorer.Region.HeightAtMap(x, y) > 0f
                                && ex.CostAt(x, y).Total <= ex.DaysLeft) quiet = new Vector2(x, y);
                        if (quiet.x >= 0f)
                        {
                            explorer.MoveCursor(quiet.x, quiet.y);
                            SoundLine("反応の届かない位置 (" + quiet.x + ", " + quiet.y + ") でサーチ: " + explorer.SearchAtCursor().Signal);
                        }
                        else SoundLine("反応の届かない位置が見つからなかった");
                    }
                    break;
                case 64:
                    {
                        // 「音」ボタンを「なし」まで押し、その間のサーチで鳴らないことを数で見る
                        int guard = 0;
                        while (explorer.SoundEnabled && guard++ < 4) explorer.NextSoundLevel();
                        int before = TotalPlayed(explorer.Sounds);
                        explorer.MoveCursor(explorer.Region.Sites[0].MapX + 30f, explorer.Region.Sites[0].MapY);
                        explorer.SearchAtCursor();
                        _mutedPlayedBefore = before;
                        SoundLine("音なし: 入 " + explorer.SoundEnabled + "、音量 " + explorer.SoundVolume.ToString("0.0"));
                    }
                    break;
                case 65:
                    {
                        int after = TotalPlayed(explorer.Sounds);
                        SoundLine("音なしの間に鳴らした数 " + (after - _mutedPlayedBefore) + "（0 が正しい）");
                        // 「大」→「中」へ戻す（なし → 大 → 中）
                        explorer.NextSoundLevel();
                        SoundLine("次の段: 入 " + explorer.SoundEnabled + "、音量 " + explorer.SoundVolume.ToString("0.0"));
                        explorer.NextSoundLevel();
                        SoundLine("次の段: 入 " + explorer.SoundEnabled + "、音量 " + explorer.SoundVolume.ToString("0.0"));
                        _mutedSilentOk = after == _mutedPlayedBefore;
                    }
                    break;
                case 66:
                    WriteSoundResult(output, explorer);
                    break;
                default:
                    Vector2 drift = explorer.CloudDrift - _driftAtReady;
                    DetailLog.Append("作っていない間の更新の最長間隔 ").Append((_idleLongestGap * 1000.0).ToString("0")).Append(" ms").Append('\n');
                    Debug.Log("[RegionMap] 作っていない間の更新の最長間隔 " + (_idleLongestGap * 1000.0).ToString("0") + " ms");
                    File.WriteAllText(Path.Combine(output, "explorer-detail-result.txt"), DetailLog.ToString());
                    Finish(output, string.Format("PASS: {0}、画面 {1}x{2}、地図が出るまで {3:0.0} 秒、雲は {4:0.0} 秒で東へ {5:0.0000}・南へ {6:0.0000}（地図の幅を 1 として）、" + _soundSummary,
                        _summary, Screen.width, Screen.height,
                        _readyAt - _firstStartedAt, EditorApplication.timeSinceStartup - _readyAt, drift.x, -drift.y), 0);
                    return;
            }
            SessionState.SetInt(StepKey, step + 1);
            _wait = FramesBetweenSteps;
        }

        /// <summary>まだ発見していない地点のうち、名前がいちばん多い物（2 つ以上ある時だけ）。</summary>
        private static RegionSite NamedSite(RegionExplorer explorer)
        {
            RegionSite best = null;
            foreach (RegionSite site in explorer.Region.Sites)
            {
                if (site.Names.Count < 2 || explorer.Session.IsDiscovered(site)) continue;
                if (best == null || site.Names.Count > best.Names.Count) best = site;
            }
            return best;
        }

        private static readonly System.Text.StringBuilder ExpeditionLog = new System.Text.StringBuilder();
        private static readonly System.Text.StringBuilder NamingLog = new System.Text.StringBuilder();
        private static string _summary = "";

        /// <summary>再生を始めた時刻。_startedAt は別の地域を作るたびに取り直す（生成の待ち時間の上限に使う）ので、分けて持つ。</summary>
        private static double _firstStartedAt;

        /// <summary>今の地域の、経緯・音の質感・地域の名・最初のエリアと峰の名を 1 行にして残す。</summary>
        private static void NamingLine(RegionExplorer explorer)
        {
            RegionData data = explorer.Region;
            RegionFeature region = data.Features.Find(f => f.Kind == RegionFeatureKind.Region);
            RegionFeature peak = data.Features.Find(f => f.Kind == RegionFeatureKind.Peak);
            string line = "seed " + data.Spec.Seed + ": 経緯 " + (data.Naming != null ? data.Naming.History : "（規則から付けた名前でない）")
                + "、ことばの音 " + (data.Naming != null ? data.Naming.Sound : "-")
                + "、地域の名 " + (region != null ? region.Name : "-")
                + "、エリア 1 " + (data.Areas.Count > 0 ? data.Areas[0].Name : "-")
                + "、峰 1 " + (peak != null ? peak.Name : "-");
            Debug.Log("[RegionMap] 名前の出し方 " + line);
            NamingLog.Append(line).Append('\n');
        }

        private static readonly System.Text.StringBuilder SoundLog = new System.Text.StringBuilder();
        private static string _soundSummary = "";
        private static int _mutedPlayedBefore;
        private static bool _mutedSilentOk;
        private static int _openPlayedBefore;
        private static int _openPlayed;
        private static bool _openSilentOk;
        private static bool _soundFilesWritten;

        private static void SoundLine(string line)
        {
            Debug.Log("[RegionMap] 音 " + line);
            SoundLog.Append(line).Append('\n');
        }

        private static int TotalPlayed(RegionSoundPlayer sounds)
        {
            int total = 0;
            foreach (RegionSoundSpec spec in RegionSound.All) total += sounds.PlayedCount(spec.Cue);
            return total;
        }

        private static int TotalSilenced(RegionSoundPlayer sounds)
        {
            int total = 0;
            foreach (RegionSoundSpec spec in RegionSound.All) total += sounds.SilencedCount(spec.Cue);
            return total;
        }

        /// <summary>仮の音を WAV にして sound/ へ書く（確認ページで聞くため。鳴らす音と同じ合成）。</summary>
        private static void WriteSoundFiles(string output)
        {
            if (_soundFilesWritten) return;
            _soundFilesWritten = true;
            string folder = Path.Combine(output, "sound");
            Directory.CreateDirectory(folder);
            foreach (RegionSoundSpec spec in RegionSound.All)
                File.WriteAllBytes(Path.Combine(folder, spec.FileName + ".wav"), RegionSound.ToWav(RegionSound.Render(spec.Cue)));
        }

        /// <summary>場面ごとに、鳴らした回数・再生が進んだのを見た回数・音を切っていて鳴らさなかった回数と、鳴らした順の記録を書く。</summary>
        private static void WriteSoundResult(string output, RegionExplorer explorer)
        {
            RegionSoundPlayer sounds = explorer.Sounds;
            var text = new System.Text.StringBuilder();
            text.Append("場面\t鳴らした\t再生が進んだ\t音なしで鳴らさず\t音の名前\t差し替え\n");
            int heard = 0;
            int confirmedCues = 0;
            foreach (RegionSoundSpec spec in RegionSound.All)
            {
                int played = sounds.PlayedCount(spec.Cue);
                int confirmed = sounds.ConfirmedCount(spec.Cue);
                if (played > 0) heard++;
                if (confirmed > 0) confirmedCues++;
                AudioClip clip = sounds.Clip(spec.Cue);
                text.Append(spec.FileName).Append('\t').Append(played).Append('\t').Append(confirmed).Append('\t').Append(sounds.SilencedCount(spec.Cue))
                    .Append('\t').Append(clip != null ? clip.name : "-").Append('\t').Append(sounds.IsCustom(spec.Cue) ? "あり" : "なし").Append('\n');
            }
            text.Append("\n鳴らした順（時刻は動きの時計の秒。最新 ").Append(sounds.Records.Count).Append(" 件）\n");
            foreach (RegionSoundRecord record in sounds.Records)
                text.Append(record.Time.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append('\t').Append(record.Cue)
                    .Append("\t音量 ").Append(record.Volume.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("\t左右 ").Append(record.Pan.ToString("+0.00;-0.00;0", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(record.Confirmed ? "\t再生が進んだ" : "\t再生を見ていない").Append('\n');
            text.Append('\n').Append(SoundLog);
            File.WriteAllText(Path.Combine(output, "sound-result.txt"), text.ToString());
            _soundSummary = "音は既定の「なし」で開いた直後のサーチまで " + (_openSilentOk ? "鳴らさなかった" : "鳴った（" + _openPlayed + " 回）")
                + "、ボタンで入れた後に " + RegionSound.All.Count + " 場面のうち " + heard + " 場面で鳴らし、" + confirmedCues + " 場面で再生が進んだのを見た、音なしの間は " + (_mutedSilentOk ? "鳴らさなかった" : "鳴った");
            Debug.Log("[RegionMap] " + _soundSummary);
        }

        private static void ExpeditionLine(string line)
        {
            Debug.Log("[RegionMap] 遠征 " + line);
            ExpeditionLog.Append(line).Append('\n');
        }

        private static void GrasslandGroundStep(RegionExplorer explorer, int step, string output)
        {
            RegionWorldSession world = explorer.WorldSession;
            if (EditorApplication.timeSinceStartup - _readyAt > 75.0)
            {
                Finish(output, "FAIL: 草原の撮影と地図への復帰が時間内に終わらなかった（手順 " + step + "）", 1);
                return;
            }
            switch (step)
            {
                case 0:
                    string[] point = RegionMapMenu.Argument("-lookCenter", "37.55,57.86").Split(',');
                    if (point.Length != 2 ||
                        !float.TryParse(point[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) ||
                        !float.TryParse(point[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y) ||
                        explorer.Region.BiomeAtMap(x, y) != RegionBiome.Grassland)
                    {
                        Finish(output, "FAIL: 地図の指定地点が草原ではない", 1);
                        return;
                    }
                    explorer.MoveCursor(x, y);
                    if (!explorer.DiveToOpenWorldAtCursor())
                    {
                        Finish(output, "FAIL: 草原へダイブを開始できなかった", 1);
                        return;
                    }
                    LandingLog.Clear();
                    LandingLog.AppendLine("frame,seconds,frame_ms,player_loop_ms,gc_ms,mode,above_m,stream_ms,grass_ms,grass_missing,chunks_pending");
                    LandingFrames.Clear();
                    _landingStart = Time.realtimeSinceStartup;
                    _landedAt = _streamSettledAt = -1f;
                    _landingFrame = Time.frameCount;
                    _ecologyMax = 0;
                    _landingRecording = true;
                    _playerLoop = Unity.Profiling.ProfilerRecorder.StartNew(new Unity.Profiling.ProfilerCategory("Any"), "PlayerLoop");
                    _gcCollect = Unity.Profiling.ProfilerRecorder.StartNew(new Unity.Profiling.ProfilerCategory("Any"), "GC.Collect");
                    break;
                case 1:
                    if (_landingRecording) return;
                    bool legacy = world.Streamer.UsesLegacyBoards;
                    double? grassSeconds = legacy
                        ? _streamSettledAt - _landedAt
                        : world.Streamer.FirstGrassSeconds;
                    WriteLandingResult(output, legacy, grassSeconds);
                    bool grassShown = legacy
                        ? world.Streamer.transform.Find("Grassland Cover")?.childCount > 0
                        : _landedAt >= 0f && grassSeconds > 0;
                    if (!grassShown)
                    {
                        Finish(output, "FAIL: 着地後に草のメッシュが出なかった", 1);
                        return;
                    }
                    break;
                case 2:
                    WriteGroundCamera(output, world);
                    Capture(output, "grassland-ground.png");
                    break;
                case 3:
                    if (!File.Exists(Path.Combine(output, "grassland-ground.png"))) return;
                    world.AscendToOverview2D();
                    break;
                case 4:
                    if (world.Mode != RegionWorldMode.Overview2D) return;
                    Capture(output, "grassland-return.png");
                    break;
                case 5:
                    if (!File.Exists(Path.Combine(output, "grassland-return.png"))) return;
                    Finish(output, "PASS: 地域探索から草原にダイブし、草のメッシュと地上を撮影して地図に復帰", 0);
                    return;
            }
            SessionState.SetInt(StepKey, step + 1);
        }

        /// <summary>
        /// 地上の撮影の姿勢を、着地点（-lookCenter の地図座標、その地面の高さ）を原点にした座標で書く。環境パッケージの
        /// layout.json の views と同じ形で、ecology のパッケージを同じ姿勢で撮るのに使う。
        /// </summary>
        private static void WriteGroundCamera(string output, RegionWorldSession world)
        {
            Camera camera = world.WorldCamera;
            RegionChunkStreamer streamer = world.Streamer;
            if (camera == null || streamer.Coordinates == null) return;
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            string[] point = RegionMapMenu.Argument("-lookCenter", "37.55,57.86").Split(',');
            streamer.Coordinates.MapToWorldMeters(float.Parse(point[0], invariant), float.Parse(point[1], invariant),
                out double east, out double south);
            float ground = streamer.SampleGroundHeight(east, south);
            Vector3 offset = new Vector3((float)(streamer.Coordinates.OriginEastM - east), -ground, (float)(south - streamer.Coordinates.OriginSouthM));
            Vector3 eye = camera.transform.position + offset;
            Vector3 look = eye + camera.transform.forward * 10f;
            File.WriteAllText(Path.Combine(output, "grassland-ground-camera.json"), string.Format(invariant,
                "{{\"id\": \"ground\", \"eye\": [{0:0.###}, {1:0.###}, {2:0.###}], \"look\": [{3:0.###}, {4:0.###}, {5:0.###}], \"fov\": {6:0.#}}}",
                eye.x, eye.y, eye.z, look.x, look.y, look.z, camera.fieldOfView));
        }

        private static void RecordLandingFrame(RegionWorldSession world)
        {
            if (world == null || Time.frameCount == _landingFrame) return;
            _landingFrame = Time.frameCount;
            float at = Time.realtimeSinceStartup - _landingStart;
            float ms = Time.unscaledDeltaTime * 1000f;
            RegionChunkStreamer streamer = world.Streamer;
            bool ground = world.Mode == RegionWorldMode.OpenWorld3D;
            float above = float.NaN;
            if (world.WorldCamera != null && streamer.Coordinates != null)
            {
                Vector3 eye = world.WorldCamera.transform.position;
                above = eye.y - streamer.SampleGroundHeight(streamer.Coordinates.OriginEastM + eye.x, streamer.Coordinates.OriginSouthM - eye.z);
            }
            int missing = streamer.GrassMissingTiles;
            int chunks = streamer.PendingBuildCount;
            // LastValue is the previous frame, the one whose duration unscaledDeltaTime reports.
            float loop = _playerLoop.Valid ? _playerLoop.LastValue * 1e-6f : float.NaN;
            float gc = _gcCollect.Valid ? _gcCollect.LastValue * 1e-6f : float.NaN;
            LandingFrames.Add((at, ms, loop));
            if (_landedAt >= 0f) _ecologyMax = Mathf.Max(_ecologyMax, streamer.EcologyDrawnInstances);
            LandingLog.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0},{1:0.000},{2:0.00},{3:0.00},{4:0.00},{5},{6:0.0},{7:0.00},{8:0.00},{9},{10}",
                Time.frameCount, at, ms, loop, gc, world.Mode, above, streamer.LastStreamMs, streamer.GrassBuildMs, missing, chunks));
            if (ground && _landedAt < 0f)
            {
                _landedAt = at;
                _landingHold = world.DiveController != null ? world.DiveController.LastLandingHoldSeconds : 0f;
            }
            // チャンクの準備完了だけでは立体草を描いた証拠にならない。
            if (_landedAt >= 0f && _streamSettledAt < 0f && missing == 0 && chunks == 0 && at - _landedAt > 0.1f &&
                (streamer.UsesLegacyBoards || streamer.FirstGrassSeconds > 0)) _streamSettledAt = at;
            bool settled = _streamSettledAt >= 0f && at - _streamSettledAt >= LandingRecordAfterGrass && at - _landedAt >= 4f;
            if (settled || at >= LandingRecordLimit)
            {
                _landingRecording = false;
                _playerLoop.Dispose();
                _gcCollect.Dispose();
            }
        }

        private static void WriteLandingResult(string output, bool legacy, double? grassSeconds)
        {
            File.WriteAllText(Path.Combine(output, "landing-frames.csv"), LandingLog.ToString());
            string Range(float from, float to, bool loop = false)
            {
                var ms = new System.Collections.Generic.List<float>();
                foreach (var f in LandingFrames)
                    if (f.At >= from && f.At < to && !float.IsNaN(loop ? f.Loop : f.Ms)) ms.Add(loop ? f.Loop : f.Ms);
                if (ms.Count == 0) return "なし";
                ms.Sort();
                int over33 = ms.FindAll(m => m > 33.4f).Count;
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} フレーム・中央 {1:0.0} ms・p95 {2:0.0} ms・最大 {3:0.0} ms・33 ms 超 {4}",
                    ms.Count, ms[ms.Count / 2], ms[Mathf.Min(ms.Count - 1, (int)(ms.Count * 0.95f))], ms[ms.Count - 1], over33);
            }
            float landed = _landedAt >= 0f ? _landedAt : LandingRecordLimit;
            string summary = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "着地の計測: 着地 {0:0.00} 秒。降下中 {1}。着地後2秒 {2}。着地後2〜6秒 {3}。PlayerLoop は降下中 {5}、着地後2秒 {6}。{7}まで着地から {4}",
                landed, Range(0f, landed), Range(landed, landed + 2f), Range(landed + 2f, landed + 6f),
                grassSeconds > 0 ? grassSeconds.Value.ToString(legacy ? "0.00" : "G9", System.Globalization.CultureInfo.InvariantCulture) + " 秒" : "記録時間内に未計測",
                Range(0f, landed, true), Range(landed, landed + 2f, true), legacy ? "草が出そろう" : "立体草の初回描画要求");
            // 合格の線（本人選択 2026-11-29、DS-015 §3.4）: 着地後2秒の最長フレームが 33 ms 以下、草は着地から2秒以内
            float longest = 0f;
            foreach (var f in LandingFrames)
                if (f.At >= landed && f.At < landed + 2f) longest = Mathf.Max(longest, f.Ms);
            bool grassInTime = _landedAt >= 0f && grassSeconds > 0 && grassSeconds <= 2.0;
            bool pass = _landedAt >= 0f && longest <= LandingFrameLimitMs && grassInTime;
            summary += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "。合格の線（着地後2秒の最長 {0:0} ms 以下・草2秒以内）: {1}（最長 {2:0.0} ms・草 {3}）",
                LandingFrameLimitMs, pass ? "達成" : "未達", longest, grassInTime ? "間に合う" : "間に合わない");
            summary += string.Format(System.Globalization.CultureInfo.InvariantCulture, "。着地の前にチャンクの生成を待った時間 {0:0.00} 秒", _landingHold);
            summary += string.Format(System.Globalization.CultureInfo.InvariantCulture, "。生態の層が着地後に描いた個体（1 フレームの最大）{0}", _ecologyMax);
            File.WriteAllText(Path.Combine(output, "landing-summary.txt"), summary);
            Debug.Log("[RegionMap] " + summary);
        }

        private static void DroneLookStep(RegionExplorer explorer, int step, string output)
        {
            RegionWorldSession world = explorer.WorldSession;
            if (EditorApplication.timeSinceStartup - _readyAt > 180.0)
            {
                Finish(output, "FAIL: ドローンの到着と上空の撮影が時間内に終わらなかった（手順 " + step + "）", 1);
                return;
            }
            switch (step)
            {
                case 0:
                    string[] point = SessionState.GetString(DroneLookKey, "").Split(',');
                    if (point.Length != 2 ||
                        !float.TryParse(point[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) ||
                        !float.TryParse(point[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y))
                    {
                        Finish(output, "FAIL: -droneLook の地点を読めない（x,y の地図座標で書く）", 1);
                        return;
                    }
                    explorer.MoveCursor(x, y);
                    if (!explorer.DispatchDroneAtCursor(true))
                    {
                        Finish(output, "FAIL: ドローンを派遣できなかった", 1);
                        return;
                    }
                    break;
                case 1:
                    if (world.Mode != RegionWorldMode.DroneRecon3D ||
                        world.Drone.Autopilot.Telemetry.State != DroneFlightState.ArrivedLoitering ||
                        world.Streamer.PendingBuildCount != 0) return;
                    _wait = 120;
                    break;
                case 2:
                case 4:
                    Capture(output, step == 2 ? "drone-look-1.png" : "drone-look-2.png");
                    Debug.Log(string.Format("[RegionMap] ドローン上空 {0}: チャンク {1} 枚、生成待ち {2}",
                        step == 2 ? 1 : 2, world.Streamer.LoadedChunkCount, world.Streamer.PendingBuildCount));
                    break;
                case 3:
                    if (!File.Exists(Path.Combine(output, "drone-look-1.png"))) return;
                    // 旋回で向きが変わってから 2 枚目を撮る
                    _wait = 300;
                    break;
                case 5:
                    if (!File.Exists(Path.Combine(output, "drone-look-2.png"))) return;
                    Finish(output, "PASS: ドローンを派遣し、到着して旋回する上空を2枚撮影", 0);
                    return;
            }
            SessionState.SetInt(StepKey, step + 1);
        }

        private static void GroundLookStep(RegionExplorer explorer, int step, string output)
        {
            RegionWorldSession world = explorer.WorldSession;
            if (EditorApplication.timeSinceStartup - _readyAt > 180.0)
            {
                Finish(output, "FAIL: 着地と地上の撮影が時間内に終わらなかった（手順 " + step + "）", 1);
                return;
            }
            switch (step)
            {
                case 0:
                    string[] point = SessionState.GetString(DroneLookKey, "").Split(',');
                    if (point.Length != 2 ||
                        !float.TryParse(point[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) ||
                        !float.TryParse(point[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y))
                    {
                        Finish(output, "FAIL: -groundLook の地点を読めない（x,y の地図座標で書く）", 1);
                        return;
                    }
                    explorer.MoveCursor(x, y);
                    if (!explorer.DiveToOpenWorldAtCursor())
                    {
                        Finish(output, "FAIL: 地点へダイブを開始できなかった", 1);
                        return;
                    }
                    break;
                case 1:
                    if (world.Mode != RegionWorldMode.OpenWorld3D || world.Streamer.PendingBuildCount != 0) return;
                    _wait = 180;
                    break;
                case 2:
                    Capture(output, "ground-look.png");
                    Debug.Log(string.Format("[RegionMap] 地上 {0}: チャンク {1} 枚、生成待ち {2}",
                        SessionState.GetString(DroneLookKey, ""), world.Streamer.LoadedChunkCount, world.Streamer.PendingBuildCount));
                    break;
                case 3:
                    if (!File.Exists(Path.Combine(output, "ground-look.png"))) return;
                    Finish(output, "PASS: 地点へダイブし、着地した地上を撮影", 0);
                    return;
            }
            SessionState.SetInt(StepKey, step + 1);
        }

        private static void Capture(string output, string name)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(output, name));
        }

        private static void Finish(string output, string result, int exitCode)
        {
            EditorApplication.update -= Tick;
            SessionState.EraseString(OutputKey);
            SessionState.EraseInt(StepKey);
            SessionState.EraseString(ModeKey);
            SessionState.EraseString(DroneLookKey);
            SessionState.EraseFloat(ClipKey);
            File.WriteAllText(Path.Combine(output, "explorer-smoke-result.txt"), result);
            Debug.Log("[RegionMap] " + result);
            EditorApplication.Exit(exitCode);
        }
    }
}
