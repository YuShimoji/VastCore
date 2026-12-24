using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 探索 v1 の通し試験（docs/haiku/EXPLORATION_PLAN.md の順3）。Windows Player を
    /// <c>-explorationSmoke &lt;出力先&gt;</c> で起動すると、地図→サーチ→降下→徒歩・バギー・ドローン→チャンク越え→帰還を
    /// 地点を替えて回し、結果を results.md・results.json に書いて終了する（0 通過・1 探索を止める不具合あり・2 試験できず）。
    /// 地上の操作は仮想ゲームパッドの入力で行い、本人の操作と同じ入口（徒歩・乗車・ドローン・地図へ戻る）を通す。
    /// 引数が無い時は何もしない。
    /// </summary>
    internal sealed class RegionExplorationSmoke : MonoBehaviour
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private sealed class Check
        {
            public int Round;
            public string Step, Result, Detail;
            public bool Blocking;
        }

        private sealed class Phase
        {
            public string Name;
            public double Seconds, MaxFrameMs;
            public int Frames, Hitches;
        }

        private string _output;
        private int _rounds = 3;
        private readonly List<Check> _checks = new List<Check>();
        private readonly List<Phase> _phases = new List<Phase>();
        private readonly List<string> _logErrors = new List<string>();
        private Phase _phase;
        private double _phaseStart;
        private Gamepad _pad;
        private Vector2 _stick;
        private float _trigger;
        private GamepadButton? _press;
        private bool _sprint;
        private RegionExplorer _map;
        private int _round;
        private float _minClearance = float.MaxValue;
        private int _groundBreaks;
        private RegionChunkId _lastChunk;
        private bool _hasChunk;
        private int _chunkCrossings;
        private string _lastRejection = "";
        private int _survey;
        private bool _buggyOnePress = true;
        private int _buggyTried;

        private sealed class Landing
        {
            public string Label, Place, Biome;
            public float SiteDistance = -1f;
            public RegionExplorationMeasure.Seams Seams;
            public RegionExplorationMeasure.Relief Relief;
            public RegionExplorationMeasure.Scale Scale;
            public RegionExplorationMeasure.Objects Objects;
            public float DiveMaxMs;
            public double? GrassSeconds;
            public string DiveSpikes;
            /// <summary>着地点の計画（近景・中景・遠景の輪）に無いのに読み込まれているチャンクと、ドローンの状態。</summary>
            public string Stale;
        }

        private readonly List<Landing> _landings = new List<Landing>();
        private readonly List<(string Site, bool Landed, float Distance, string Detail)> _sunken = new List<(string, bool, float, string)>();
        private bool _diveTrack;
        private double _diveStart;
        private float _diveMax;
        private int _diveLoaded, _diveGc;
        private readonly List<string> _diveSpikes = new List<string>();
        private bool _listening;

        // The launcher checks this method name to reject older, audible Players.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void MuteExplorationSmokeBeforeSceneLoad()
        {
            if (!string.IsNullOrEmpty(Argument("-explorationSmoke", "")))
                AudioListener.volume = 0f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartRequestedRun()
        {
            string output = Argument("-explorationSmoke", "");
            if (string.IsNullOrEmpty(output)) return;
            Application.runInBackground = true;
            var host = new GameObject("Exploration smoke");
            DontDestroyOnLoad(host);
            var smoke = host.AddComponent<RegionExplorationSmoke>();
            smoke._output = Path.GetFullPath(output);
            if (int.TryParse(Argument("-explorationRounds", "3"), NumberStyles.Integer, Invariant, out int rounds))
                smoke._rounds = Mathf.Clamp(rounds, 0, 9);
            if (int.TryParse(Argument("-explorationSurvey", "0"), NumberStyles.Integer, Invariant, out int survey))
                smoke._survey = Mathf.Clamp(survey, 0, 24);
        }

        private static string Argument(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
        }

        private System.Collections.IEnumerator Start()
        {
            Directory.CreateDirectory(_output);
            if(Argument("-harvestRoute","")=="ground")
                RegionHarvestView.SetReview(RegionHarvestView.Treatment.Original);
            Application.logMessageReceived += OnLog;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _pad = InputSystem.AddDevice<Gamepad>("ExplorationSmokePad");
            _pad.MakeCurrent();
            int status = 0;
            using (IEnumerator<object> run = Run())
            {
                while (true)
                {
                    object instruction;
                    try
                    {
                        if (!run.MoveNext()) break;
                        instruction = run.Current;
                    }
                    catch (Exception e)
                    {
                        Add("試験", "止まった", e.GetType().Name + ": " + e.Message, true);
                        Debug.LogException(e);
                        status = 2;
                        break;
                    }
                    yield return instruction;
                }
            }
            EndPhase();
            bool fieldRun=Argument("-harvestRoute","")!="";
            if (status == 0 && (_checks.Any(c => c.Blocking) || (!fieldRun && Criteria().Any(c => c.Pass == false)))) status = 1;
            Application.logMessageReceived -= OnLog;
            RegionGraphicsStateWarmup.SaveTrace();
            if(fieldRun)
                File.WriteAllText(Path.Combine(_output,"route-status.txt"),status.ToString(Invariant));
            else WriteResults(status);
            if (_pad != null) InputSystem.RemoveDevice(_pad);
            Application.Quit(status);
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
            if (_logErrors.Count < 40) _logErrors.Add("[" + _round + "] " + type + ": " + FirstLine(message));
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int nl = text.IndexOf('\n');
            return nl >= 0 ? text.Substring(0, nl) : text;
        }

        // ---- 仮想ゲームパッド ----

        private void Update()
        {
            if (_pad == null) return;
            var state = new GamepadState { leftStick = _stick, rightTrigger = Mathf.Max(0f, _trigger), leftTrigger = Mathf.Max(0f, -_trigger) };
            if (_sprint) state = state.WithButton(GamepadButton.LeftStick);
            if (_press.HasValue)
            {
                state = state.WithButton(_press.Value);
                _press = null;
            }
            InputSystem.QueueStateEvent(_pad, state);
            if (_phase != null)
            {
                float ms = Time.unscaledDeltaTime * 1000f;
                _phase.Frames++;
                _phase.MaxFrameMs = Math.Max(_phase.MaxFrameMs, ms);
                if (ms > 100f) _phase.Hitches++;
            }
            WatchGround();
            if (_diveTrack)
            {
                float ms = Time.unscaledDeltaTime * 1000f;
                _diveMax = Math.Max(_diveMax, ms);
                RegionWorldSession ws = _map != null ? _map.WorldSession : null;
                int loaded = ws != null && ws.Streamer != null ? ws.Streamer.LoadedChunkCount : 0;
                int gc = GC.CollectionCount(0);
                if (ms > 50f && _diveSpikes.Count < 12)
                    _diveSpikes.Add(string.Format(Invariant, "{0:0.00}s {1:0}ms {2} 読込+{3}{4}", Time.realtimeSinceStartupAsDouble - _diveStart, ms,
                        ws != null ? ws.Mode.ToString() : "?", loaded - _diveLoaded, gc != _diveGc ? " GC" : ""));
                _diveLoaded = loaded;
                _diveGc = gc;
            }
        }

        private void BeginDiveTrack()
        {
            _diveStart = Time.realtimeSinceStartupAsDouble;
            _diveMax = 0f;
            _diveSpikes.Clear();
            _diveTrack = true;
        }

        /// <summary>着地のあと2秒の重さまで記録し、チャンク・切れ目・起伏・規模・物の種類を数え、地上を撮る。</summary>
        private IEnumerable<object> AfterLanding(RegionWorldSession world, string label, Vector2 map, RegionSite site)
        {
            RegionChunkStreamer streamer = world.Streamer;
            double start = Time.realtimeSinceStartupAsDouble;
            double? boardsSeconds = null;
            void ObserveBoards()
            {
                if (!boardsSeconds.HasValue && streamer.BoardsReady)
                {
                    double seconds = Time.realtimeSinceStartupAsDouble - start;
                    if (seconds > 0) boardsSeconds = seconds;
                }
            }
            while (Time.realtimeSinceStartupAsDouble < start + 2.0)
            {
                yield return null;
                ObserveBoards();
            }
            _diveTrack = false;
            foreach (object step in CheckChunks(world, "着地後"))
            {
                yield return step;
                ObserveBoards();
            }
            if (world.Mode != RegionWorldMode.OpenWorld3D) yield break;
            double? grassSeconds = streamer.UsesLegacyBoards ? boardsSeconds : streamer.Harvest?.FirstGrassSeconds;
            Debug.Log(FormattableString.Invariant($"[Landing] {label} grass {GrassTime(grassSeconds)} s"));
            Vector3 p = world.Locomotion.ActiveAgent.Root.position;
            streamer.Coordinates.LocalToWorld(p.x, p.y, p.z, out double east, out _, out double south);
            var landing = new Landing
            {
                Label = label,
                Place = site != null ? site.Name : string.Format(Invariant, "({0:0.0},{1:0.0})", map.x, map.y),
                Biome = _map.Region.BiomeAtMap(map.x, map.y).ToString(),
                Seams = RegionExplorationMeasure.CountSeams(streamer),
                Relief = RegionExplorationMeasure.MeasureRelief(streamer, east, south),
                Scale = RegionExplorationMeasure.MeasureScale(streamer, world.WorldCamera, east, south),
                Objects = RegionExplorationMeasure.CountObjects(streamer, p, 300f),
                DiveMaxMs = _diveMax,
                GrassSeconds = grassSeconds,
                DiveSpikes = string.Join("・", _diveSpikes),
            };
            RegionExplorationMeasure.CountFormulaJumps(streamer, east, south, 1500f, landing.Seams);
            {
                var plan = new HashSet<RegionChunkId>(streamer.Planner.PlanRequiredChunks(east, south, streamer.Coordinates.WorldSizeMeters));
                List<RegionChunkId> stale = streamer.LoadedViews.Select(v => v.Data.Id).Where(id => !plan.Contains(id)).ToList();
                string drone = world.Drone != null && world.Drone.IsActive
                    ? string.Format(Invariant, "ドローン出ている（着地点から {0:0} m）", Math.Sqrt(Math.Pow(world.Drone.Autopilot.Telemetry.EastM - east, 2) + Math.Pow(world.Drone.Autopilot.Telemetry.SouthM - south, 2)))
                    : "ドローンなし";
                landing.Stale = stale.Count + " 個" + (stale.Count > 0 ? "（" + string.Join(" ", stale.Take(8)) + (stale.Count > 8 ? " ほか" : "") + "）" : "") + "・" + drone;
            }
            if (site != null)
            {
                streamer.Coordinates.MapToWorldMeters(site.MapX, site.MapY, out double se, out double ss);
                landing.SiteDistance = (float)Math.Sqrt((se - east) * (se - east) + (ss - south) * (ss - south));
            }
            _landings.Add(landing);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_output, label + "-ground.png"));
            for (int i = 0; i < 4; i++) yield return null;
        }

        private void Release()
        {
            _stick = Vector2.zero;
            _trigger = 0f;
            _sprint = false;
        }

        /// <summary>ボタンを1フレームだけ押して離す（押した次のフレームで wasPressedThisFrame になる）。</summary>
        private IEnumerable<object> Press(GamepadButton button)
        {
            _press = button;
            yield return null;
            yield return null;
            yield return null;
        }

        // ---- 計測 ----

        private void BeginPhase(string name)
        {
            EndPhase();
            _phase = new Phase { Name = "[" + _round + "] " + name };
            _phaseStart = Time.realtimeSinceStartupAsDouble;
        }

        private void EndPhase()
        {
            if (_phase == null) return;
            _phase.Seconds = Time.realtimeSinceStartupAsDouble - _phaseStart;
            _phases.Add(_phase);
            _phase = null;
        }

        private void Add(string step, string result, string detail, bool blocking)
        {
            _checks.Add(new Check { Round = _round, Step = step, Result = result, Detail = detail, Blocking = blocking });
            Debug.Log("[ExplorationSmoke] " + _round + " " + step + ": " + result + (string.IsNullOrEmpty(detail) ? "" : "（" + detail + "）"));
        }

        /// <summary>地上にいる間、体が地面の下へ抜けていないかと、乗っているチャンクの境越えを毎フレーム見る。</summary>
        private void WatchGround()
        {
            RegionWorldSession world = _map != null ? _map.WorldSession : null;
            if (world == null || world.Mode != RegionWorldMode.OpenWorld3D || world.Streamer == null) return;
            RegionChunkStreamer streamer = world.Streamer;
            if (streamer.Coordinates == null || streamer.Planner == null || RegionHost.InsideCave) return;
            Vector3 p = world.Locomotion.ActiveAgent.Root.position;
            streamer.Coordinates.LocalToWorld(p.x, p.y, p.z, out double east, out _, out double south);
            RegionChunkId id = streamer.Planner.ChunkWithinWorld(RegionChunkRing.Near, east, south, streamer.Coordinates.WorldSizeMeters);
            if (_hasChunk && id != _lastChunk) _chunkCrossings++;
            _lastChunk = id;
            _hasChunk = true;
            if (!streamer.IsTargetNearReady(east, south)) return;
            float clearance = p.y - streamer.SampleGroundHeight(east, south);
            _minClearance = Mathf.Min(_minClearance, clearance);
            if (clearance < -2.5f) _groundBreaks++;
        }

        private delegate bool Condition();

        /// <summary>条件が満たされるまで待つ。時間切れなら false。</summary>
        private IEnumerable<object> Wait(Condition done, float seconds, bool[] ok)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            ok[0] = false;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (done())
                {
                    ok[0] = true;
                    yield break;
                }
                yield return null;
            }
            ok[0] = done();
        }

        // ---- 一巡 ----

        private IEnumerator<object> Run()
        {
            double launched = Time.realtimeSinceStartupAsDouble;
            bool[] ok = { false };
            yield return null;
            _map = FindFirstObjectByType<RegionExplorer>();
            if (_map == null) throw new InvalidOperationException("RegionExplorer がシーンに無い");
            BeginPhase("起動から鳥瞰図");
            foreach (object step in Wait(() => _map.IsReady, 300f, ok)) yield return step;
            EndPhase();
            if (!ok[0]) throw new TimeoutException("鳥瞰図が300秒で出ない");
            RegionData region = _map.Region;
            Add("鳥瞰図", "出た", string.Format(Invariant, "seed {0}・現代 {1}・{2:0.0} 秒・地点 {3}・規則 {4}",
                region.Spec.Seed, region.Spec.ModernDevelopment, Time.realtimeSinceStartupAsDouble - launched, region.Sites.Count, _map.Rules), false);
            ReportUnlandableSites(region);

            var visited = new List<RegionSite>();
            var landings = new List<Vector2>();
            for (_round = 1; _round <= _rounds; _round++)
            {
                bool arbitrary = _round % 3 == 0;
                RegionSite site = arbitrary ? null : PickSite(region, landings);
                Vector2 target;
                if (site != null) target = new Vector2(site.MapX, site.MapY);
                else if (!PickLand(region, landings, out target))
                {
                    Add("地点選び", "見つからない", "降りられる地点が無い", true);
                    break;
                }

                // 地図：サーチ
                BeginPhase("サーチ");
                _map.MoveCursor(target.x, target.y);
                yield return null;
                int daysBefore = _map.Expedition != null ? _map.Expedition.DaysLeft : -1;
                // 地図（鳥瞰図）も撮る（本人の所見「自動生成のマップに切れ目」が地図の側かを見分ける）
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_output, "r" + _round + "-map.png"));
                for (int i = 0; i < 3; i++) yield return null;
                SearchResult search = _map.SearchAtCursor();
                yield return null;
                if (site != null)
                {
                    bool found = search.Signal == SearchSignal.Found && _map.Session.IsDiscovered(site);
                    Add("サーチ", found ? "発見" : search.Signal.ToString(), string.Format(Invariant, "「{0}」({1:0.0},{2:0.0}) 日数 {3}→{4}",
                        site.Name, site.MapX, site.MapY, daysBefore, _map.Expedition != null ? _map.Expedition.DaysLeft : -1), !found);
                    if (found) visited.Add(site);
                }
                else
                {
                    Add("サーチ", search.Signal.ToString(), string.Format(Invariant, "任意の地点 ({0:0.0},{1:0.0})", target.x, target.y), false);
                    _map.CloseCard();
                    _map.MoveCursor(target.x, target.y);
                }
                EndPhase();

                // 降下
                BeginPhase("降下");
                double diveStart = Time.realtimeSinceStartupAsDouble;
                BeginDiveTrack();
                bool started = site != null && _map.Session.IsDiscovered(site) ? _map.DiveToFocusedOrCursor() : _map.DiveToOpenWorldAtCursor();
                if (!started)
                {
                    Add("降下", "始まらない", "降りる入口が拒んだ", true);
                    EndPhase();
                    landings.Add(target);
                    continue;
                }
                RegionWorldSession world = _map.WorldSession;
                if (!_listening && world.Locomotion != null)
                {
                    world.Locomotion.OperationRejected += message => _lastRejection = message;
                    _listening = true;
                }
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.OpenWorld3D, 90f, ok)) yield return step;
                EndPhase();
                landings.Add(target);
                if (!ok[0])
                {
                    Add("降下", "時間切れ", "90 秒で地上に着かない（状態 " + world.Mode + "）", true);
                    world.AscendToOverview2D();
                    foreach (object step in Wait(() => world.Mode == RegionWorldMode.Overview2D, 30f, ok)) yield return step;
                    continue;
                }
                Add("降下", "着地", string.Format(Invariant, "{0:0.0} 秒・着地の待ち {1:0.00} 秒",
                    Time.realtimeSinceStartupAsDouble - diveStart, world.DiveController.LastLandingHoldSeconds), false);
                _minClearance = float.MaxValue;
                _groundBreaks = 0;
                _chunkCrossings = 0;
                _hasChunk = false;
                bool trace=Array.IndexOf(Environment.GetCommandLineArgs(),"-harvestTrace")>=0;
                if(trace) ScreenCapture.CaptureScreenshot(Path.Combine(_output,"r"+_round+"-arrival.png"));
                foreach (object step in AfterLanding(world, "r" + _round, target, site)) yield return step;
                string route=Argument("-harvestRoute","");
                if(route!="")
                {
                    foreach(object step in FieldRoute(world,site,route)) yield return step;
                    yield break;
                }

                // 徒歩
                Vector3 heading = PickHeading(world.Streamer, world.Locomotion.ActiveAgent.Root.position);
                BeginPhase("徒歩");
                Vector2 walkFrom = Absolute(world, world.Locomotion.ActiveAgent.Root.position);
                bool crossed=false;
                double walkEnd = Time.realtimeSinceStartupAsDouble + 12.0;
                _sprint = true;
                while (Time.realtimeSinceStartupAsDouble < walkEnd && world.Mode == RegionWorldMode.OpenWorld3D)
                {
                    _stick = StickToward(world.WorldCamera.transform, heading);
                    if(trace && !crossed)
                    {
                        var position=Absolute(world,world.Locomotion.ActiveAgent.Root.position);
                        float distance=Vector2.Distance(position,walkFrom);
                        if(distance>=30f)
                        {
                            crossed=true;
                            Debug.Log($"[Harvest] {walkFrom:F2} -> {position:F2}, {distance:F2} m, heading {heading:F2}");
                            var trial=world.Streamer.Harvest;
                            if(trial) Debug.Log($"[Harvest] prior frame {trial.SubmittedInstances} instances, {trial.SubmittedTriangles} triangles");
                            ScreenCapture.CaptureScreenshot(Path.Combine(_output,"r"+_round+"-30m.png"));
                        }
                    }
                    yield return null;
                }
                Release();
                float walked = Vector2.Distance(Absolute(world, world.Locomotion.ActiveAgent.Root.position), walkFrom);
                EndPhase();
                Add("徒歩", walked > 30f ? "歩けた" : "進まない", string.Format(Invariant, "12 秒で {0:0} m", walked), walked <= 30f);

                // バギー
                BeginPhase("バギー");
                _buggyTried++;
                _lastRejection = "";
                foreach (object step in Press(GamepadButton.DpadDown)) yield return step;
                foreach (object step in Press(GamepadButton.West)) yield return step;
                foreach (object step in Wait(() => world.Locomotion.Mode == LocomotionMode.Vehicle, 3f, ok)) yield return step;
                if (!ok[0] && world.Locomotion.Buggy.IsSpawned)
                {
                    // 呼んだ車が乗れる距離（6 m）より遠くに出た時は、人と同じように歩いて近づいてから乗る
                    float away = Vector3.Distance(world.Locomotion.Foot.Root.position, world.Locomotion.Buggy.Root.position);
                    double walkTo = Time.realtimeSinceStartupAsDouble + 15.0;
                    while (Time.realtimeSinceStartupAsDouble < walkTo && world.Mode == RegionWorldMode.OpenWorld3D &&
                           Vector3.Distance(world.Locomotion.Foot.Root.position, world.Locomotion.Buggy.Root.position) > 4f)
                    {
                        Vector3 to = Vector3.ProjectOnPlane(world.Locomotion.Buggy.Root.position - world.Locomotion.Foot.Root.position, Vector3.up).normalized;
                        _stick = StickToward(world.WorldCamera.transform, to);
                        yield return null;
                    }
                    Release();
                    float left = Vector3.Distance(world.Locomotion.Foot.Root.position, world.Locomotion.Buggy.Root.position);
                    foreach (object step in Press(GamepadButton.West)) yield return step;
                    foreach (object step in Wait(() => world.Locomotion.Mode == LocomotionMode.Vehicle, 3f, ok)) yield return step;
                    _buggyOnePress = false;
                    Add("バギーの呼び出し", "遠くに出た", string.Format(Invariant, "車まで {0:0.0} m（乗れる距離 {1:0} m）。歩いて {2:0.0} m まで寄った・足元 {3}",
                        away, world.Locomotion.MountRangeMeters, left, GroundHere(world)), false);
                }
                if (!ok[0])
                {
                    Add("バギー", "乗れない", "呼び出し＋乗車で乗車状態にならない。拒否:「" + _lastRejection + "」・足元 " + GroundHere(world), true);
                }
                else
                {
                    Vector2 driveFrom = Absolute(world, world.Locomotion.ActiveAgent.Root.position);
                    int crossingsBefore = _chunkCrossings;
                    double driveEnd = Time.realtimeSinceStartupAsDouble + 40.0;
                    float driveDistance = 0f;
                    while (Time.realtimeSinceStartupAsDouble < driveEnd && world.Mode == RegionWorldMode.OpenWorld3D)
                    {
                        Transform buggy = world.Locomotion.Buggy.Root;
                        Vector3 fwd = Vector3.ProjectOnPlane(buggy.forward, Vector3.up).normalized;
                        float angle = Vector3.SignedAngle(fwd, heading, Vector3.up);
                        _stick = new Vector2(Mathf.Clamp(angle / 35f, -1f, 1f), 0f);
                        _trigger = 1f;
                        driveDistance = Vector2.Distance(Absolute(world, buggy.position), driveFrom);
                        if (_chunkCrossings > crossingsBefore && driveDistance > 150f) break;
                        yield return null;
                    }
                    Release();
                    _trigger = -1f;
                    yield return null;
                    double stopEnd = Time.realtimeSinceStartupAsDouble + 4.0;
                    while (Time.realtimeSinceStartupAsDouble < stopEnd && world.Locomotion.Buggy.SpeedMps > 1f) yield return null;
                    _trigger = 0f;
                    Add("バギー", driveDistance > 100f ? "走れた" : "進まない", string.Format(Invariant, "{0:0} m・境越え {1}", driveDistance, _chunkCrossings - crossingsBefore), driveDistance <= 100f);
                    foreach (object step in Press(GamepadButton.West)) yield return step;
                    foreach (object step in Wait(() => world.Locomotion.Mode == LocomotionMode.OnFoot, 3f, ok)) yield return step;
                    if (!ok[0])
                    {
                        // 降車できない場所なら少し進めてからもう一度
                        _trigger = 0.6f;
                        for (int i = 0; i < 60; i++) yield return null;
                        _trigger = -1f;
                        for (int i = 0; i < 60; i++) yield return null;
                        _trigger = 0f;
                        foreach (object step in Press(GamepadButton.West)) yield return step;
                        foreach (object step in Wait(() => world.Locomotion.Mode == LocomotionMode.OnFoot, 3f, ok)) yield return step;
                    }
                    Add("降車", ok[0] ? "降りた" : "降りられない", ok[0] ? "" : "拒否:「" + _lastRejection + "」", !ok[0]);
                }
                EndPhase();
                Add("チャンクの境", _chunkCrossings > 0 ? "越えた" : "越えていない", _chunkCrossings + " 回", false);
                foreach (object step in CheckChunks(world, "移動後")) yield return step;

                // ドローン
                BeginPhase("ドローン");
                foreach (object step in Press(GamepadButton.North)) yield return step;
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.DroneRecon3D, 30f, ok)) yield return step;
                if (!ok[0])
                {
                    Add("ドローン", "上がらない", "30 秒でドローンの画面にならない（状態 " + world.Mode + "）", true);
                }
                else
                {
                    _stick = new Vector2(0f, 1f);
                    for (double end = Time.realtimeSinceStartupAsDouble + 4.0; Time.realtimeSinceStartupAsDouble < end;) yield return null;
                    Release();
                    Add("ドローン", "飛んだ", "", false);
                    foreach (object step in Press(GamepadButton.North)) yield return step;
                    foreach (object step in Wait(() => world.Mode == RegionWorldMode.OpenWorld3D, 45f, ok)) yield return step;
                    Add("ドローンから地上", ok[0] ? "降りた" : "降りられない", ok[0] ? "" : "45 秒で地上に戻らない（状態 " + world.Mode + "）", !ok[0]);
                    if (ok[0]) foreach (object step in CheckChunks(world, "ドローンから降りた後")) yield return step;
                }
                EndPhase();
                Add("地面", _groundBreaks == 0 ? "抜けなし" : "抜けた", string.Format(Invariant, "地面からの最小の高さ {0:0.00} m・抜けたフレーム {1}",
                    _minClearance == float.MaxValue ? float.NaN : _minClearance, _groundBreaks), _groundBreaks > 0);

                // 帰還
                BeginPhase("帰還");
                double ascendStart = Time.realtimeSinceStartupAsDouble;
                if (world.Mode == RegionWorldMode.DroneRecon3D || world.Mode == RegionWorldMode.OpenWorld3D)
                    foreach (object step in Press(GamepadButton.East)) yield return step;
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.Overview2D, 30f, ok)) yield return step;
                EndPhase();
                Add("帰還", ok[0] ? "地図に戻った" : "戻らない", string.Format(Invariant, "{0:0.0} 秒", Time.realtimeSinceStartupAsDouble - ascendStart), !ok[0]);
                if (!ok[0]) break;
                yield return null;

                // 発見済みが残っているか・保存して戻せるか
                int kept = visited.Count(s => _map.Session.IsDiscovered(s));
                Add("発見済み", kept == visited.Count ? "残る" : "消えた", kept + "/" + visited.Count, kept != visited.Count);
                List<int> ids = _map.Session.SaveDiscoveredIds();
                List<int> dungeons = _map.Session.SaveDiscoveredDungeonIds();
                int days = _map.Expedition != null ? _map.Expedition.DaysLeft : -1;
                bool restored = _map.RestoreDiscoveries(ids, dungeons, days);
                bool same = restored && _map.Session.SaveDiscoveredIds().SequenceEqual(ids) &&
                            (_map.Expedition == null || _map.Expedition.DaysLeft == days);
                Add("保存と復元", same ? "一致" : "不一致", ids.Count + " 地点・洞窟 " + dungeons.Count + "・日数 " + days, !same);
            }
            _round = 0;
            foreach (object step in SunkenSites(region)) yield return step;
            foreach (object step in Survey(region, landings)) yield return step;
            _round = 0;
        }

        /// <summary>水の下の地点（沈んだ遺構など）を発見済みにし、カードから降りて、地点から何 m の所に立てるかを見る。</summary>
        private IEnumerable<object> SunkenSites(RegionData region)
        {
            bool[] ok = { false };
            RegionWorldSession world = _map.WorldSession;
            foreach (RegionSite site in region.Sites.Where(s => !Landable(region, s.MapX, s.MapY)).Take(3).ToList())
            {
                _round++;
                _map.DiscoverFromWorld(site, null);
                _map.OpenDiscovered(site);
                yield return null;
                BeginDiveTrack();
                if (!_map.DiveToFocusedOrCursor())
                {
                    _diveTrack = false;
                    _sunken.Add((site.Name, false, -1f, "降下を拒んだ"));
                    Add("水の下の地点", "降りられない", site.Name, false);
                    _map.CloseCard();
                    continue;
                }
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.OpenWorld3D, 90f, ok)) yield return step;
                if (!ok[0])
                {
                    _diveTrack = false;
                    _sunken.Add((site.Name, false, -1f, "90 秒で着かない"));
                    world.AscendToOverview2D();
                    foreach (object step in Wait(() => world.Mode == RegionWorldMode.Overview2D, 30f, ok)) yield return step;
                    continue;
                }
                foreach (object step in AfterLanding(world, "w" + _round, new Vector2(site.MapX, site.MapY), site)) yield return step;
                float distance = _landings.Count > 0 ? _landings[_landings.Count - 1].SiteDistance : -1f;
                _sunken.Add((site.Name, true, distance, ""));
                Add("水の下の地点", "降りた", string.Format(Invariant, "{0}・地点から {1:0} m", site.Name, distance), false);
                foreach (object step in Press(GamepadButton.East)) yield return step;
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.Overview2D, 30f, ok)) yield return step;
            }
        }

        /// <summary>地図の上に散らした任意の地点（生物群を順に替える）へ降りて数えるだけの巡。地上とドローンから撮る。</summary>
        private IEnumerable<object> Survey(RegionData region, List<Vector2> used)
        {
            if (_survey <= 0) yield break;
            bool[] ok = { false };
            RegionWorldSession world = _map.WorldSession;
            var byBiome = new Dictionary<RegionBiome, List<Vector2>>();
            for (float y = 6f; y <= 94f; y += 2.75f)
                for (float x = 6f; x <= 94f; x += 2.75f)
                {
                    if (!Landable(region, x, y)) continue;
                    RegionBiome b = region.BiomeAtMap(x, y);
                    if (!byBiome.TryGetValue(b, out List<Vector2> list)) byBiome[b] = list = new List<Vector2>();
                    list.Add(new Vector2(x, y));
                }
            var random = new System.Random(region.Spec.Seed * 131 + 7);
            var picks = new List<Vector2>();
            var biomes = byBiome.Keys.OrderBy(b => b).ToList();
            for (int guard = 0; picks.Count < _survey && guard < 400; guard++)
            {
                List<Vector2> list = byBiome[biomes[guard % biomes.Count]];
                Vector2 c = list[random.Next(list.Count)];
                if (picks.Concat(used).Any(q => Vector2.Distance(q, c) < 8f)) continue;
                picks.Add(c);
            }
            foreach (Vector2 c in picks)
            {
                _round++;
                _map.CloseCard();
                _map.MoveCursor(c.x, c.y);
                yield return null;
                BeginDiveTrack();
                if (!_map.DiveToOpenWorldAtCursor())
                {
                    _diveTrack = false;
                    Add("調査の降下", "拒んだ", string.Format(Invariant, "({0:0.0},{1:0.0}) {2}", c.x, c.y, region.BiomeAtMap(c.x, c.y)), false);
                    continue;
                }
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.OpenWorld3D, 90f, ok)) yield return step;
                if (!ok[0])
                {
                    _diveTrack = false;
                    Add("調査の降下", "時間切れ", world.Mode.ToString(), true);
                    world.AscendToOverview2D();
                    foreach (object step in Wait(() => world.Mode == RegionWorldMode.Overview2D, 30f, ok)) yield return step;
                    continue;
                }
                foreach (object step in AfterLanding(world, "s" + _round, c, null)) yield return step;
                foreach (object step in Press(GamepadButton.North)) yield return step;
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.DroneRecon3D, 30f, ok)) yield return step;
                if (ok[0])
                {
                    for (double end = Time.realtimeSinceStartupAsDouble + 3.0; Time.realtimeSinceStartupAsDouble < end;) yield return null;
                    ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_output, "s" + _round + "-drone.png"));
                    for (int i = 0; i < 4; i++) yield return null;
                }
                foreach (object step in Press(GamepadButton.East)) yield return step;
                foreach (object step in Wait(() => world.Mode == RegionWorldMode.Overview2D, 30f, ok)) yield return step;
                if (!ok[0]) Add("調査の帰還", "戻らない", world.Mode.ToString(), true);
            }
        }

        /// <summary>読み込みが落ち着くのを待ち、足元の 3×3 の近景チャンクの欠けと、同じチャンクの重複を数える。</summary>
        private IEnumerable<object> CheckChunks(RegionWorldSession world, string when)
        {
            RegionChunkStreamer streamer = world.Streamer;
            bool[] ok = { false };
            double start = Time.realtimeSinceStartupAsDouble;
            foreach (object step in Wait(() => streamer.PendingBuildCount == 0, 30f, ok)) yield return step;
            double settle = Time.realtimeSinceStartupAsDouble - start;
            if (world.Mode != RegionWorldMode.OpenWorld3D) yield break;
            Vector3 p = world.Locomotion.ActiveAgent.Root.position;
            streamer.Coordinates.LocalToWorld(p.x, p.y, p.z, out double east, out _, out double south);
            float size = streamer.Planner.GetSpec(RegionChunkRing.Near).ChunkMeters;
            int missing = 0, inside = 0;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    double e = east + dx * size, s = south + dz * size;
                    if (!streamer.Coordinates.ContainsWorld(e, s)) continue;
                    inside++;
                    if (!streamer.IsTargetNearReady(e, s)) missing++;
                }
            int duplicates = 0;
            Transform root = streamer.transform.Find("Streamed Chunks");
            if (root != null)
            {
                var names = new Dictionary<string, int>();
                foreach (Transform child in root)
                {
                    if (!child.gameObject.activeInHierarchy || !child.name.StartsWith("Chunk ", StringComparison.Ordinal)) continue;
                    names.TryGetValue(child.name, out int n);
                    names[child.name] = n + 1;
                }
                duplicates = names.Values.Count(n => n > 1);
            }
            bool bad = missing > 0 || duplicates > 0;
            Add("チャンク（" + when + "）", bad ? "欠け・重複あり" : "揃う", string.Format(Invariant,
                "近景 {0}/{1}・重複 {2}・読み込み {3}・待ち {4:0.0} 秒{5}", inside - missing, inside, duplicates, streamer.LoadedChunkCount, settle,
                ok[0] ? "" : "（30 秒で読み込みが終わらない）"), bad);
        }

        // ---- 地点と向きの選び方 ----

        /// <summary>降りられない地点（海・湖・低地）を数える。サーチで見つけても降りられない。</summary>
        private void ReportUnlandableSites(RegionData region)
        {
            var names = new List<string>();
            foreach (RegionSite s in region.Sites)
                if (!Landable(region, s.MapX, s.MapY)) names.Add(s.Name);
            Add("地点の降下可否", names.Count == 0 ? "全地点に降りられる" : names.Count + " 地点は降りられない",
                string.Join("・", names.Take(8)), false);
        }

        private static bool Landable(RegionData region, float x, float y)
        {
            return region.HeightAtMap(x, y) > 0.2f && region.LakeDepth[region.CellFromMap(x, y)] <= 0f;
        }

        /// <summary>まだ見つけていない、降りられる地点のうち、遠征の日数が最も少なく済み、前に降りた所から 4 以上離れた所。</summary>
        private RegionSite PickSite(RegionData region, List<Vector2> landings)
        {
            RegionSite best = null;
            int bestCost = int.MaxValue;
            foreach (RegionSite s in region.Sites)
            {
                if (_map.Session.IsDiscovered(s) || !Landable(region, s.MapX, s.MapY)) continue;
                var at = new Vector2(s.MapX, s.MapY);
                if (landings.Any(l => Vector2.Distance(l, at) < 4f)) continue;
                int cost = _map.Expedition != null ? _map.Expedition.CostAt(s.MapX, s.MapY).Total : 0;
                if (_map.Expedition != null && cost > _map.Expedition.DaysLeft) continue;
                if (cost < bestCost)
                {
                    best = s;
                    bestCost = cost;
                }
            }
            return best;
        }

        /// <summary>決まった並びで、陸・湖でない・崖でない任意の地点を探す（地点の印とは関係なく）。</summary>
        private static bool PickLand(RegionData region, List<Vector2> landings, out Vector2 point)
        {
            var random = new System.Random(region.Spec.Seed * 7919 + landings.Count);
            for (int i = 0; i < 400; i++)
            {
                point = new Vector2(10f + (float)random.NextDouble() * 80f, 10f + (float)random.NextDouble() * 80f);
                if (!Landable(region, point.x, point.y)) continue;
                Vector2 p = point;
                if (landings.Any(l => Vector2.Distance(l, p) < 4f)) continue;
                RegionBiome biome = region.BiomeAtMap(point.x, point.y);
                if (biome == RegionBiome.Snow || biome == RegionBiome.Rock) continue;
                return true;
            }
            point = default;
            return false;
        }

        /// <summary>着地点から16方位を見て、立てる地面が最も長く続く向き（徒歩とバギーで進む向き）。</summary>
        private static Vector3 PickHeading(RegionChunkStreamer streamer, Vector3 local)
        {
            streamer.Coordinates.LocalToWorld(local.x, local.y, local.z, out double east, out _, out double south);
            Vector3 best = Vector3.forward;
            float bestRun = -1f;
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI / 8f;
                // ローカル座標の +x は東、+z は北（南の逆）
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                float run = 0f;
                for (float d = 20f; d <= 800f; d += 20f)
                {
                    double e = east + dir.x * d, s = south - dir.z * d;
                    if (!RegionLocomotionMath.CanStand(streamer.SampleGroundType(e, s))) break;
                    run = d;
                }
                if (run > bestRun)
                {
                    bestRun = run;
                    best = dir;
                }
            }
            return best;
        }

        /// <summary>今いる所の通行区分（バギーを呼べない時の手掛かり）。</summary>
        private static string GroundHere(RegionWorldSession world)
        {
            Vector3 p = world.Locomotion.ActiveAgent.Root.position;
            world.Streamer.Coordinates.LocalToWorld(p.x, p.y, p.z, out double east, out _, out double south);
            var kinds = new Dictionary<RegionGround, int>();
            for (int dz = -6; dz <= 6; dz++)
                for (int dx = -6; dx <= 6; dx++)
                {
                    if (dx * dx + dz * dz > 36) continue;
                    RegionGround g = world.Streamer.SampleGroundType(east + dx * 5.0, south + dz * 5.0);
                    kinds.TryGetValue(g, out int n);
                    kinds[g] = n + 1;
                }
            return string.Join("・", kinds.OrderByDescending(k => k.Value).Select(k => k.Key + " " + k.Value));
        }

        private static string GrassTime(double? seconds) =>
            seconds > 0 ? seconds.Value.ToString("G9", Invariant) : "unmeasured";

        // Optional evidence path. Keep the normal smoke run and performance runs
        // free of screenshots, turnarounds and camera changes introduced here.
        IEnumerable<object> FieldRoute(RegionWorldSession world,RegionSite site,string route)
        {
            var camera=world.WorldCamera;
            var follow=camera.GetComponent<RegionOpenWorldCamera>();
            Vector2 Position()=>Absolute(world,world.Locomotion.ActiveAgent.Root.position);
            Vector2 start=Position();
            var log=new List<string>{"shot,east,south,offsetM,cameraEast,cameraSouth,cameraHeight,yaw,pitch,fov,chunkX,chunkZ,instances,triangles"};
            string csv=Path.Combine(_output,"route.csv");
            void Shot(string label)
            {
                var t=camera.transform;
                Vector2 p=Position(),c=Absolute(world,t.position);
                var id=world.Streamer.Planner.ChunkAt(RegionChunkRing.Near,p.x,p.y);
                var plants=world.Streamer.Harvest;
                log.Add(FormattableString.Invariant($"{label},{p.x:F3},{p.y:F3},{Vector2.Distance(start,p):F3},{c.x:F3},{c.y:F3},{t.position.y:F3},{t.eulerAngles.y:F2},{t.eulerAngles.x:F2},{camera.fieldOfView:F2},{id.X},{id.Z},{plants?.SubmittedInstances??0},{plants?.SubmittedTriangles??0}"));
                File.WriteAllLines(csv,log);
                ScreenCapture.CaptureScreenshot(Path.Combine(_output,label+".png"));
            }
            IEnumerable<object> Travel(string name,Vector2 axis,float[] marks,bool back)
            {
                double deadline=Time.realtimeSinceStartupAsDouble+38;
                _sprint=true;
                for(int m=0;m<marks.Length;m++)
                {
                    float at=marks[m];
                    while(true)
                    {
                        if(world.Mode!=RegionWorldMode.OpenWorld3D || Time.realtimeSinceStartupAsDouble>deadline)
                            throw new InvalidOperationException("Incomplete route "+name+" "+at);
                        Vector2 delta=Position()-start;
                        float progress=Vector2.Dot(delta,axis);
                        if(back ? progress<=at+.12f : progress>=at-.035f) break;
                        Vector2 direction=(axis*(back?-1:1)+(axis*progress-delta)*.75f).normalized;
                        _stick=StickToward(camera.transform,new Vector3(direction.x,0,-direction.y));
                        yield return null;
                    }
                    Shot(name+at.ToString("0",Invariant));
                    yield return null;
                }
                Release();
                for(int i=0;i<5;i++) yield return null;
            }
            Vector2 north=Vector2.down;
            float[] outward={10,20,30},inward={20,10,0};
            IEnumerable<object> Compare(string prefix)
            {
                // Stationary comparisons exclude recovery of the running FOV and wind.
                double settle=Time.realtimeSinceStartupAsDouble+2.15;
                while(Time.realtimeSinceStartupAsDouble<settle) yield return null;
                foreach(var mask in new[]{RegionHarvestView.Treatment.Original,RegionHarvestView.Treatment.Detail,
                    RegionHarvestView.Treatment.Density,RegionHarvestView.Treatment.Height,
                    RegionHarvestView.Treatment.Canopy,RegionHarvestView.Treatment.All})
                {
                    RegionHarvestView.SetReview(mask,true);
                    for(int i=0;i<3;i++) yield return null;
                    Shot(prefix+mask);
                    yield return null;
                }
                RegionHarvestView.SetReview(RegionHarvestView.Treatment.All);
            }
            Shot("out0");
            yield return null;
            bool study=route=="angles" || route=="masks";
            if(study)
            {
                // The two ordinary stops may contain no roots at the nearest
                // and most distant thresholds. Probe them on a separate pass.
                foreach(var step in Travel("ridge",north,new[]{12f},false)) yield return step;
                foreach(var step in Compare("far")) yield return step;
                foreach(var step in Travel("out",north,new[]{20f,30f},false)) yield return step;
                foreach(var step in Compare("front")) yield return step;
                float distance=follow.Distance, pitch=follow.PitchDegrees;
                follow.Distance=2.5f;
                follow.PitchDegrees=10;
                foreach(var step in Compare("near")) yield return step;
                follow.Distance=distance;
                follow.PitchDegrees=pitch;
            }
            else foreach(var step in Travel("out",north,outward,false)) yield return step;
            foreach(var step in Travel("back",north,inward,true)) yield return step;
            if(route=="full" || study || route=="ground")
            {
                if(world.Streamer.Region.Spec.Seed==38)
                {
                    // Keep the camera looking across the same rows while returning.
                    follow.YawDegrees=-17;
                    var axis=new Vector2(-.29237f,-.95630f);
                    for(int i=0;i<6;i++) yield return null;
                    foreach(var step in Travel("angle",axis,new float[]{10,20,30,40,46},false)) yield return step;
                    if(study) foreach(var step in Compare("slant")) yield return step;
                    foreach(var step in Travel("return",axis,new float[]{40,30,20,10,0},true)) yield return step;
                    follow.YawDegrees=0;
                }
                if(route=="full" && world.Streamer.Region.Spec.Seed==49)
                {
                    // Only this recording route uses waypoints. The direct bearing
                    // passes through a rock wall. Walk around it via the valley.
                    IEnumerable<object> WalkTo(Vector2 target,string label=null)
                    {
                        var heading=(target-Position()).normalized;
                        double until=Time.realtimeSinceStartupAsDouble+32;
                        while(Vector2.Dot(target-Position(),heading)>.1f)
                        {
                            if(world.Mode!=RegionWorldMode.OpenWorld3D || Time.realtimeSinceStartupAsDouble>until)
                                throw new InvalidOperationException($"Blocked at {Position()} towards {target}");
                            var direction=(target-Position()).normalized;
                            _stick=StickToward(camera.transform,new Vector3(direction.x,0,-direction.y));
                            yield return null;
                        }
                        if(label!=null) Shot(label);
                        yield return null;
                    }
                    _sprint=true;
                    foreach(var point in new[]{new Vector2(0,-26),new Vector2(-10,-42),new Vector2(-16,-68),
                        new Vector2(-44,-72),new Vector2(-58,-64),new Vector2(-64,-46)})
                        foreach(var step in WalkTo(start+point)) yield return step;
                    follow.YawDegrees=-90;
                    var edge=new Vector2(Mathf.Floor(start.x/512)*512,start.y-46);
                    var before=world.Streamer.Planner.ChunkAt(RegionChunkRing.Near,start.x,start.y);
                    foreach(int m in new[]{-6,-2,2,6})
                        foreach(var step in WalkTo(edge-Vector2.right*m,"edge"+m)) yield return step;
                    var after=world.Streamer.Planner.ChunkAt(RegionChunkRing.Near,Position().x,Position().y);
                    if(before.Equals(after)) throw new InvalidOperationException("No chunk crossing");
                    foreach(int m in new[]{2,-2,-6})
                        foreach(var step in WalkTo(edge-Vector2.right*m,"edgeReturn"+m)) yield return step;
                    if(!before.Equals(world.Streamer.Planner.ChunkAt(RegionChunkRing.Near,Position().x,Position().y)))
                        throw new InvalidOperationException("No return crossing");
                    Release();
                    follow.YawDegrees=0;
                }
                if(route=="full")
                {
                    if(site==null) throw new InvalidOperationException("No discovered site to revisit");
                    bool[] ok={false};
                    world.AscendToOverview2D();
                    foreach(var s in Wait(()=>world.Mode==RegionWorldMode.Overview2D,45f,ok)) yield return s;
                    if(!ok[0]) throw new InvalidOperationException("No map on return");
                    _map.OpenDiscovered(site);
                    yield return null;
                    if(!_map.DiveToFocusedOrCursor()) throw new InvalidOperationException("Dive rejected");
                    foreach(var s in Wait(()=>world.Mode==RegionWorldMode.OpenWorld3D,90f,ok)) yield return s;
                    if(!ok[0]) throw new InvalidOperationException("Repeat landing timeout");
                    Shot("repeat");
                    if(Vector2.Distance(start,Position())>.5f) throw new InvalidOperationException("Repeat landing drift");
                }
            }
            for(int i=0;i<8;i++) yield return null;
            Debug.Log("[FieldRoute] Complete "+log.Count);
        }

        private static Vector2 StickToward(Transform camera, Vector3 heading)
        {
            Vector3 fwd = Vector3.ProjectOnPlane(camera.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(camera.right, Vector3.up).normalized;
            return new Vector2(Vector3.Dot(heading, right), Vector3.Dot(heading, fwd)).normalized;
        }

        /// <summary>原点の移動（Floating Origin）をまたいでも比べられる絶対座標（東・南 m）。</summary>
        private static Vector2 Absolute(RegionWorldSession world, Vector3 local)
        {
            world.Streamer.Coordinates.LocalToWorld(local.x, local.y, local.z, out double east, out _, out double south);
            return new Vector2((float)east, (float)south);
        }

        // ---- 結果 ----

        private sealed class Criterion
        {
            public string Id, Name, Line, Value;
            public bool? Pass;
        }

        /// <summary>
        /// 探索 v1 の完了条件のうち、2026-12-20 本人の所見から足した8つ（K1〜K8）。線は仮で、
        /// docs/haiku/EXPLORATION_PLAN.md の表が正本。対象の着地が無い条件は「対象なし」。
        /// </summary>
        private List<Criterion> Criteria()
        {
            var list = new List<Criterion>();
            void C(string id, string name, string line, string value, bool? pass) =>
                list.Add(new Criterion { Id = id, Name = name, Line = line, Value = value, Pass = pass });
            List<Landing> all = _landings;
            bool any = all.Count > 0;

            int nearBreaks = all.Sum(l => l.Seams.NearEdgeBreaks), ringSteps = all.Sum(l => l.Seams.RingSteps);
            int gaps = all.Sum(l => l.Seams.Gaps), overlaps = all.Sum(l => l.Seams.Overlaps);
            int jumps = all.Sum(l => l.Seams.FormulaJumps);
            C("K1", "切れ目", "地形の式の跳び（半径1.5 km、1 mm 未満で 0.3 m 超）0、描いている地面のチャンクの縁の両側（2 cm）の段（0.5 m 超）・隙間・重なりがどれも 0（近景の縁の食い違い 0.05 m 超も 0）",
                string.Format(Invariant, "式の跳び {7}（最大 {8:0.0} m）・段 {0}（外が上に最大 {1:0.0} m・下に最大 {2:0.0} m）・隙間 {3}・重なり {4}・近景の縁 {5}（縁の点 {6}）",
                    ringSteps, any ? all.Max(l => l.Seams.RingAboveMax) : 0f, any ? all.Max(l => l.Seams.RingBelowMax) : 0f,
                    gaps, overlaps, nearBreaks, all.Sum(l => l.Seams.RingVertices), jumps, any ? all.Max(l => l.Seams.FormulaJumpMax) : 0f),
                any ? jumps == 0 && nearBreaks == 0 && ringSteps == 0 && gaps == 0 && overlaps == 0 : (bool?)null);

            // 町・空港・幹線の周り（探索版の起伏を足さない所）は数えない。32〜512 m 帯は山（粗い升の起伏 70 m 以上）だけで見る。
            // 緩い丘・低地のこの帯は 260 m の丘の項が作るが、強めると丘の間に水の抜けない窪みが戻る（品質の盤 terrain.relief.drainage）ので、
            // 丘は弱めたまま低地を判定から外す（2026-12-20、線 15 m は仮の値で担当が決めた）
            var hills = all.Where(l => l.Relief.LocalRelief5Km >= 300f && l.Relief.TownFree >= 0.99f).ToList();
            var peaks = hills.Where(l => l.Relief.CoarseRelief >= RegionChunkBuilder.HillReliefFadeFrom).ToList();
            C("K2", "起伏の細かさ", "半径5 kmの高低差300 m以上で町の外の着地で、1〜32 mの起伏 RMS ≥ 1.0 m、うち山（粗い升の起伏70 m以上）で 32〜512 m ≥ 15 m（仮）",
                hills.Count == 0 ? "対象の着地なし" : string.Format(Invariant, "{0} 着地・1〜32 m 最小 {1:0.00} m・山 {2} 着地の 32〜512 m 最小 {3:0.0} m",
                    hills.Count, hills.Min(l => l.Relief.FineRms), peaks.Count, peaks.Count > 0 ? peaks.Min(l => l.Relief.MesoRms) : 0f),
                hills.Count == 0 ? (bool?)null : hills.All(l => l.Relief.FineRms >= 1f) && peaks.All(l => l.Relief.MesoRms >= 15f));

            C("K3", "見える範囲の規模", "地形が全方向に20 km以上読み込まれ、描く距離も20 km以上（仮）",
                any ? string.Format(Invariant, "読み込みの最短方向 {0:0.0} km・描く距離 {1:0} km・20 km 以内の最高 +{2:0} m",
                    all.Min(l => l.Scale.LoadedMinKm), all.Min(l => l.Scale.FarClipKm), all.Max(l => l.Scale.PeakAboveM)) : "着地なし",
                any ? all.All(l => l.Scale.LoadedMinKm >= 20f && l.Scale.FarClipKm >= 20f) : (bool?)null);

            int Kinds(Landing l) => l.Objects.KindCount;
            Landing poorest = any ? all.OrderBy(Kinds).First() : null;
            C("K4", "作り込みの普遍化", "どの着地でも半径300 mに4種類以上の物（描いている部品はチャンク直下とその下の役割ごと、生態の層は層の役割ごとに、層の描く距離の内で数える）（仮）",
                any ? string.Format(Invariant, "{0} 着地・最少 {1} 種（{2} {3}）", all.Count, Kinds(poorest), poorest.Label, poorest.Biome) : "着地なし",
                any ? all.All(l => Kinds(l) >= 4) : (bool?)null);

            int placeholders = all.Sum(l => l.Objects.Placeholders.Values.Sum());
            C("K5", "差し替えが要るモデル", "着地点の半径300 mに Unity 標準の形（箱・球・カプセル・円柱・板）のままの物 0",
                string.Format(Invariant, "{0} 個・{1} 種（一覧は下）", placeholders, all.SelectMany(l => l.Objects.Placeholders.Keys).Distinct().Count()),
                any ? placeholders == 0 : (bool?)null);

            C("K6", "水の下の地点", "見つけた地点はすべて降りられ、水の下の地点はいちばん近い岸（地点から2 km以内）に立てる",
                _sunken.Count == 0 ? "水の下の地点なし" : string.Join("・", _sunken.Select(w => w.Site + (w.Landed ? string.Format(Invariant, " {0:0} m", w.Distance) : " " + w.Detail))),
                _sunken.Count == 0 ? (bool?)null : _sunken.All(w => w.Landed && w.Distance <= 2000f));

            C("K7", "バギーの呼び出し", "乗車ボタン1回で乗れる（呼んだ車まで歩かない）",
                _buggyTried == 0 ? "試していない" : _buggyOnePress ? _buggyTried + " 着地とも1回で乗れた" : "歩いて寄った着地あり",
                _buggyTried == 0 ? (bool?)null : _buggyOnePress);

            C("K8", "降下直後のカクつき", "降下の開始から着地後2秒まで、100 msを超えるフレーム0（厳密計測の33 msは別）",
                any ? string.Format(Invariant, "最長 {0:0} ms（{1}）", all.Max(l => l.DiveMaxMs), all.OrderByDescending(l => l.DiveMaxMs).First().Label) : "着地なし",
                any ? all.All(l => l.DiveMaxMs <= 100f) : (bool?)null);
            return list;
        }

        private void WriteResults(int status)
        {
            var md = new StringBuilder();
            md.AppendLine("# 探索 v1 の通し試験");
            md.AppendLine();
            md.AppendLine(string.Format(Invariant, "- 終了 {0}（0 通過・1 探索を止める不具合あり・2 試験できず）", status));
            md.AppendLine("- 日時 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", Invariant) + "・引数 " + string.Join(" ", Environment.GetCommandLineArgs().Skip(1)));
            md.AppendLine(RegionGraphicsStateWarmup.WarmedStates >= 0
                ? string.Format(Invariant, "- 描画状態の温め {0} 状態・{1:0} ms（{2}）", RegionGraphicsStateWarmup.WarmedStates, RegionGraphicsStateWarmup.WarmupMs, RegionGraphicsStateWarmup.Note)
                : "- 描画状態の温め " + RegionGraphicsStateWarmup.Note);
            md.AppendLine();
            md.AppendLine("## 完了条件（所見から足した K1〜K8）");
            md.AppendLine();
            md.AppendLine("| ID | 条件 | 線 | 値 | 合否 |");
            md.AppendLine("|---|---|---|---|---|");
            foreach (Criterion c in Criteria())
                md.AppendLine("| " + c.Id + " | " + c.Name + " | " + Cell(c.Line) + " | " + Cell(c.Value) + " | " + (c.Pass == null ? "対象なし" : c.Pass.Value ? "合格" : "**不合格**") + " |");
            md.AppendLine();
            md.AppendLine("## 着地ごとの値");
            md.AppendLine();
            md.AppendLine("| 着地 | 地点 | 生物群 | 式の跳び/近景の縁/段/隙間/重なり | 起伏 1〜32 m / 32〜512 m / 5 km | 読み込み最短 km | 物の種類 | 仮の形 | 降下の最長 ms | 地点まで m |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
            foreach (Landing l in _landings)
                md.AppendLine(string.Format(Invariant, "| {0} | {1} | {2} | {3}/{4} | {5:0.00} / {6:0.0} / {7:0} | {8:0.0} | {9} | {10} | {11:0}{12} | {13} |",
                    l.Label, Cell(l.Place), l.Biome, l.Seams.FormulaJumps + "/" + l.Seams.NearEdgeBreaks, l.Seams.RingSteps + "/" + l.Seams.Gaps + "/" + l.Seams.Overlaps, l.Relief.FineRms, l.Relief.MesoRms, l.Relief.LocalRelief5Km,
                    l.Scale.LoadedMinKm, l.Objects.KindCount,
                    l.Objects.Placeholders.Values.Sum(), l.DiveMaxMs, string.IsNullOrEmpty(l.DiveSpikes) ? "" : "（" + Cell(l.DiveSpikes) + "）",
                    l.SiteDistance >= 0f ? l.SiteDistance.ToString("0", Invariant) : ""));
            md.AppendLine();
            md.AppendLine("隙間と段の内訳（内側の輪→外側の点を含むチャンク）: " + Cell(string.Join("・", _landings.SelectMany(l => l.Seams.GapKinds)
                .GroupBy(k => k.Key).Select(g => g.Key + " " + g.Sum(k => k.Value)))));
            md.AppendLine();
            md.AppendLine("段の例: " + Cell(string.Join("・", _landings.SelectMany(l => l.Seams.Examples.Select(e => l.Label + " " + e)).Take(12))));
            md.AppendLine();
            md.AppendLine("隙間の例: " + Cell(string.Join("・", _landings.SelectMany(l => l.Seams.GapExamples.Select(e => l.Label + " " + e)).Take(16))));
            md.AppendLine();
            md.AppendLine("着地点の計画の外で読み込まれているチャンク（着地の2秒後）: " + Cell(string.Join("・", _landings.Select(l => l.Label + " " + l.Stale))));
            md.AppendLine();
            md.AppendLine("## 差し替えが要るモデル（Unity 標準の形のまま、着地点の半径300 m）");
            md.AppendLine();
            md.AppendLine("| 物（親/子） | 個数の合計 | 出た着地 |");
            md.AppendLine("|---|---|---|");
            foreach (string key in _landings.SelectMany(l => l.Objects.Placeholders.Keys).Distinct().OrderBy(k => k, StringComparer.Ordinal))
                md.AppendLine("| " + Cell(key) + " | " + _landings.Sum(l => l.Objects.Placeholders.TryGetValue(key, out int n) ? n : 0) + " | " +
                    string.Join(" ", _landings.Where(l => l.Objects.Placeholders.ContainsKey(key)).Select(l => l.Label)) + " |");
            md.AppendLine();
            md.AppendLine("## 物の種類（着地点の半径300 m に出た着地の数）");
            md.AppendLine();
            md.AppendLine("| 種類 | 着地の数 | 描画の数の合計 |");
            md.AppendLine("|---|---|---|");
            foreach (string key in _landings.SelectMany(l => l.Objects.Kinds.Keys).Distinct().OrderBy(k => k, StringComparer.Ordinal))
                md.AppendLine("| " + Cell(key) + " | " + _landings.Count(l => l.Objects.Kinds.ContainsKey(key)) + " | " + _landings.Sum(l => l.Objects.Kinds.TryGetValue(key, out int n) ? n : 0) + " |");
            foreach (string role in _landings.SelectMany(l => l.Objects.EcologyRoles.Keys).Distinct().OrderBy(k => k, StringComparer.Ordinal))
                md.AppendLine("| （生態の層）" + Cell(role) + " | " + _landings.Count(l => l.Objects.EcologyRoles.ContainsKey(role)) + " | " +
                    _landings.Sum(l => l.Objects.EcologyRoles.TryGetValue(role, out int n) ? n : 0) + " |");
            md.AppendLine(string.Format(Invariant, "| （参考）生態の層の描画・画面全体 | {0} | {1} |", _landings.Count(l => l.Objects.Ecology > 0), _landings.Sum(l => l.Objects.Ecology)));
            md.AppendLine(string.Format(Invariant, "| （旧板草のタイル） | {0} | {1} |", _landings.Count(l => l.Objects.GrassTiles > 0), _landings.Sum(l => l.Objects.GrassTiles)));
            md.AppendLine();
            md.AppendLine("着地から草の初回描画要求まで（秒、旧板草有効時はタイル準備完了まで） " +
                string.Join("・", _landings.Select(l => l.Label + " " + GrassTime(l.GrassSeconds))));
            md.AppendLine();
            md.AppendLine("## 手順");
            md.AppendLine();
            md.AppendLine("| 巡 | 手順 | 結果 | 止める | 詳細 |");
            md.AppendLine("|---|---|---|---|---|");
            foreach (Check c in _checks)
                md.AppendLine("| " + (c.Round == 0 ? "-" : c.Round.ToString(Invariant)) + " | " + c.Step + " | " + c.Result + " | " + (c.Blocking ? "**止める**" : "") + " | " + Cell(c.Detail) + " |");
            md.AppendLine();
            md.AppendLine("| 区間 | 秒 | フレーム | 最長フレーム ms | 100 ms 超 |");
            md.AppendLine("|---|---|---|---|---|");
            foreach (Phase p in _phases)
                md.AppendLine(string.Format(Invariant, "| {0} | {1:0.0} | {2} | {3:0} | {4} |", p.Name, p.Seconds, p.Frames, p.MaxFrameMs, p.Hitches));
            if (_logErrors.Count > 0)
            {
                md.AppendLine();
                md.AppendLine("エラーのログ（先頭40件）：");
                md.AppendLine();
                foreach (string e in _logErrors) md.AppendLine("- " + Cell(e));
            }
            File.WriteAllText(Path.Combine(_output, "results.md"), md.ToString(), new UTF8Encoding(false));

            var json = new StringBuilder();
            json.Append("{\"status\":").Append(status).Append(",\"criteria\":[").Append(string.Join(",", Criteria().Select(c => "{\"id\":" + Quote(c.Id) + ",\"value\":" + Quote(c.Value) + ",\"pass\":" + (c.Pass == null ? "null" : c.Pass.Value ? "true" : "false") + "}"))).Append("],\"checks\":[");
            for (int i = 0; i < _checks.Count; i++)
            {
                Check c = _checks[i];
                if (i > 0) json.Append(',');
                json.Append("{\"round\":").Append(c.Round).Append(",\"step\":").Append(Quote(c.Step)).Append(",\"result\":").Append(Quote(c.Result))
                    .Append(",\"blocking\":").Append(c.Blocking ? "true" : "false").Append(",\"detail\":").Append(Quote(c.Detail)).Append('}');
            }
            json.Append("],\"phases\":[");
            for (int i = 0; i < _phases.Count; i++)
            {
                Phase p = _phases[i];
                if (i > 0) json.Append(',');
                json.Append(string.Format(Invariant, "{{\"name\":{0},\"seconds\":{1:0.000},\"frames\":{2},\"max_frame_ms\":{3:0.0},\"hitches\":{4}}}",
                    Quote(p.Name), p.Seconds, p.Frames, p.MaxFrameMs, p.Hitches));
            }
            json.Append("],\"log_errors\":[").Append(string.Join(",", _logErrors.Select(Quote))).Append("]}");
            File.WriteAllText(Path.Combine(_output, "results.json"), json.ToString(), new UTF8Encoding(false));
        }

        private static string Cell(string text)
        {
            return (text ?? "").Replace("|", "／").Replace("\n", " ");
        }

        private static string Quote(string text)
        {
            var b = new StringBuilder("\"");
            foreach (char ch in text ?? "")
            {
                if (ch == '"' || ch == '\\') b.Append('\\').Append(ch);
                else if (ch < ' ') b.Append(string.Format(Invariant, "\\u{0:x4}", (int)ch));
                else b.Append(ch);
            }
            return b.Append('"').ToString();
        }
    }
}
