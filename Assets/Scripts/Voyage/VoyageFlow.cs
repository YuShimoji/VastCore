using System;
using System.Collections.Generic;
using NarrativeGen;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Voyage
{
    /// <summary>
    /// 遊びの流れ: タイトル → 船内を歩く → 艦橋の航路端末 → 地図 → 地点へ降下 → 地上（M で地図へ）→ 端末を離れて船内。
    /// 一時停止・設定・会話は上に重ねる。地図の画面（RegionExplorer）より先に入力を読むため、実行順を早くする
    /// （発見カードが開いている時の Esc は、地図の側がカードを閉じるのに使う）。
    /// </summary>
    [DefaultExecutionOrder(-150)]
    public sealed class VoyageFlow : MonoBehaviour
    {
        private enum Stage
        {
            Boot,
            Title,
            ToShip,
            Ship,
            ToTerminal,
            Terminal,
            World,
            Leaving,
        }

        private enum Overlay
        {
            None,
            Pause,
            Settings,
            Confirm,
            Talk,
        }

        private const float AutosaveSeconds = 120f;

        private VoyageSettings _settings;
        private VoyageSave _save;
        private VoyageAudio _audio;
        private VoyageSoundscape _scape;
        private VoyageEnvironment _env;
        private VoyageScreens _ui;
        private RegionExplorer _explorer;
        private Airship _ship;
        private ShipPlayer _player;
        private Camera _cinema;
        private readonly List<ShipRobot> _robots = new List<ShipRobot>();

        private Stage _stage = Stage.Boot;
        private readonly Stack<Overlay> _overlays = new Stack<Overlay>();
        private Overlay _settingsReturn;
        private int _titleStage;
        private float _titleAngle;
        private float _titleAlpha;
        private Pose _moveFrom;
        private Pose _moveTo;
        private float _moveTime;
        private float _moveLength;
        private Action _moveDone;
        private bool _moving;
        private RegionWorldMode _lastMode = RegionWorldMode.Overview2D;
        private bool _buggyPending;
        private bool _droneConfigured;
        private bool _restorePending;
        private ShipRoom _room = ShipRoom.None;
        private float _autosaveTimer;
        private Vector2 _shipMap;
        private Vector2 _diveTarget;
        private float _pulse;
        private float _quitDelay = -1f;

        // 会話
        private DialogueRunner _dialogue;
        private ShipRobot _talkTo;
        private string _talkLine;
        private float _typed;
        private int _lastShownChars = -1;
        private string _lastTalkShown = "";
        private bool _choicesShown;
        private float _choicesOpenedAt;
        private float _nextBeepAt;
        private bool _talkFlagsChanged;
        private ShipInteractable _promptFocus;
        private string _promptLabel;

        // 船内の小さな演出
        private bool _showerOn;
        private VoyageLoop _showerLoop;
        private float _cookUntil;
        private float _kettleAt = -1f;
        private bool _zoomed;
        private readonly List<string> _radio = new List<string>();
        private int _radioIndex;

        public void Init(VoyageSettings settings, VoyageSave save, VoyageAudio audio, VoyageEnvironment env, VoyageScreens ui,
            RegionExplorer explorer, Airship ship, ShipPlayer player, Camera cinema)
        {
            _settings = settings;
            _save = save;
            _audio = audio;
            _scape = new VoyageSoundscape(audio);
            _env = env;
            _ui = ui;
            _explorer = explorer;
            _ship = ship;
            _player = player;
            _cinema = cinema;
            _dialogue = new DialogueRunner(HasFlag, SetFlag, RunAction, Substitute);

            _explorer.RegionReady += HandleRegionReady;
            RegionHost.OnMapSound += HandleMapSound;
            RegionHost.OnWorldSoundEvent += HandleWorldSoundEvent;
            RegionHost.OnWorldDiscoveryToast += HandleWorldDiscoveryToast;
            _audio.ListenerTarget = ListenerTransform;
            WireShip();
            _ui.AttachMapOverlay(_explorer.MapViewRect, _ui.Hud);
            _shipMap = new Vector2(_save.ShipMapX, _save.ShipMapY);
            RegionHost.HasShipMapPosition = true;
            RegionHost.ShipMapX = _shipMap.x;
            RegionHost.ShipMapY = _shipMap.y;
            EnterTitle(true);
        }

        public void AddRobot(ShipRobot robot)
        {
            _robots.Add(robot);
            ShipInteractable it = robot.Interactable;
            if (it == null) return;
            it.Available = () => _overlays.Count == 0;
            it.Interact = () => BeginTalk(robot);
        }

        private bool InGame
        {
            get { return _stage == Stage.Ship || _stage == Stage.ToTerminal || _stage == Stage.Terminal || _stage == Stage.World || _stage == Stage.Leaving; }
        }

        private RegionWorldSession World { get { return _explorer != null ? _explorer.WorldSession : null; } }

        // ---- 毎フレーム ----

        private void Update()
        {
            // 再生中にコードを読み直すと、画面と音の管理（保存されない型）が空になる。続けずに止める
            if (_ui == null)
            {
                enabled = false;
                return;
            }
            float dt = Time.unscaledDeltaTime;
            VoyageInput.Tick();
            _ui.Tick(dt);
            _pulse += dt;
            if (_quitDelay >= 0f)
            {
                _quitDelay -= dt;
                if (_quitDelay < 0f) QuitNow();
            }
            if (InGame && _overlays.Count == 0) _save.PlaySeconds += dt;
            TickMove(dt);

            if (_overlays.Count > 0) TickOverlay(dt);
            else
            {
                switch (_stage)
                {
                    case Stage.Title: TickTitle(dt); break;
                    case Stage.Ship: TickShip(dt); break;
                    case Stage.Terminal: TickTerminal(); break;
                    case Stage.World: TickWorld(); break;
                }
            }
            if (_stage == Stage.Title || _stage == Stage.ToShip) OrbitTitle(dt);
            WatchWorldMode();
            TickPresentation(dt);
            ApplyCursorAndBlocking();
            TickSound();
            UpdateMapOverlay(dt);
        }

        private void ApplyCursorAndBlocking()
        {
            bool overlay = _overlays.Count > 0;
            bool locked = false;
            if (!overlay)
            {
                if (_stage == Stage.Ship) locked = true;
                else if (_stage == Stage.World && World != null && World.Mode == RegionWorldMode.OpenWorld3D && _settings.GroundMouseLook) locked = true;
            }
            CursorLockMode want = locked ? CursorLockMode.Locked : CursorLockMode.None;
            if (Cursor.lockState != want) Cursor.lockState = want;
            Cursor.visible = !locked;
            RegionHost.InputBlocked = overlay || !(_stage == Stage.Terminal || _stage == Stage.World);
            RegionHost.MouseLook = _settings.GroundMouseLook && locked;
            _player.ControlEnabled = _stage == Stage.Ship && !overlay && !_moving;
            float timeScale = overlay && _overlays.Peek() != Overlay.Talk ? 0f : 1f;
            if (!Mathf.Approximately(Time.timeScale, timeScale)) Time.timeScale = timeScale;
            _audio.Muffled = overlay && _overlays.Peek() != Overlay.Talk;
            _audio.MusicLevel = overlay ? (_overlays.Peek() == Overlay.Talk ? 0.7f : 0.55f) : 1f;
        }

        private Transform ListenerTransform()
        {
            switch (_stage)
            {
                case Stage.Ship:
                    return _player.View.transform;
                case Stage.World:
                {
                    RegionWorldSession w = World;
                    if (w == null) return _cinema.transform;
                    if (w.Mode == RegionWorldMode.DroneRecon3D && w.Drone != null) return w.Drone.CameraRig.DroneCamera.transform;
                    return w.WorldCamera.transform;
                }
                default:
                    return _cinema.transform;
            }
        }

        private void TickSound()
        {
            SoundPlace place;
            switch (_stage)
            {
                case Stage.Title:
                case Stage.ToShip:
                    place = _stage == Stage.Title ? SoundPlace.Title : SoundPlace.Ship;
                    break;
                case Stage.Ship:
                case Stage.ToTerminal:
                case Stage.Leaving:
                    place = SoundPlace.Ship;
                    break;
                case Stage.Terminal:
                    place = SoundPlace.Map;
                    break;
                case Stage.World:
                    place = World != null && World.Mode == RegionWorldMode.DroneRecon3D ? SoundPlace.Drone : SoundPlace.Ground;
                    break;
                default:
                    place = SoundPlace.Silent;
                    break;
            }
            ShipRoom room = _stage == Stage.Ship || _stage == Stage.ToTerminal ? _room : ShipRoom.Bridge;
            _scape.Tick(place, room, _explorer);
        }

        // ---- タイトル ----

        private void EnterTitle(bool boot)
        {
            _stage = Stage.Title;
            _titleStage = 0;
            _titleAlpha = boot ? 0f : 1f;
            _overlays.Clear();
            _explorer.Suspended = true;
            _ship.gameObject.SetActive(true);
            _player.gameObject.SetActive(false);
            _player.View.enabled = false;
            _cinema.enabled = true;
            _env.EnterShip();
            _ui.ShowShipHud(false);
            _ui.ShowTalk(false);
            _ui.ShowTitle(true);
            BuildTitleMenu();
            _ui.Fader.Set(1f);
            _ui.Fader.FadeTo(0f, boot ? 2.4f : 1.2f);
        }

        private void BuildTitleMenu()
        {
            bool canContinue = VoyageSave.Exists;
            string info = "";
            if (canContinue)
            {
                VoyageSave saved = VoyageSave.Load();
                if (saved != null)
                {
                    TimeSpan play = TimeSpan.FromSeconds(saved.PlaySeconds);
                    info = "前回の記録  " + saved.SavedAt + "　　発見 " + saved.Discovered.Count + " か所　　" + (int)play.TotalHours + " 時間 " + play.Minutes + " 分";
                }
            }
            UiMenu menu = _ui.BuildTitleMenu(canContinue, ContinueGame, NewGameAsk, () => OpenSettings(Overlay.None), AskQuit, info);
            menu.Sound += _audio.Ui;
        }

        private void TickTitle(float dt)
        {
            _titleAlpha = Mathf.MoveTowards(_titleAlpha, 1f, dt * 0.8f);
            if (_titleStage == 0)
            {
                _ui.SetTitleStage(0, _titleAlpha);
                if (_titleAlpha > 0.4f && VoyageInput.AnyPressed)
                {
                    _titleStage = 1;
                    _audio.Ui(UiSound.Open);
                }
                return;
            }
            _ui.SetTitleStage(1, _titleAlpha);
            if (VoyageInput.Cancel)
            {
                _titleStage = 0;
                _audio.Ui(UiSound.Back);
                return;
            }
            _ui.TitleMenu.Tick(_ui.Menus);
            _ui.TitleMenu.Refresh();
        }

        private void OrbitTitle(float dt)
        {
            if (_stage != Stage.Title) return;
            _titleAngle += dt * 2.2f;
            _cinema.transform.SetPositionAndRotation(TitlePose().position, TitlePose().rotation);
            _cinema.fieldOfView = 50f;
        }

        private Pose TitlePose()
        {
            Vector3 focus = _ship.transform.TransformPoint(_ship.TitleFocus + Vector3.up * 3f);
            float a = (_titleAngle + 210f) * Mathf.Deg2Rad;
            Vector3 pos = focus + new Vector3(Mathf.Sin(a) * 46f, 8.5f + Mathf.Sin(_titleAngle * 0.05f) * 1.5f, Mathf.Cos(a) * 46f);
            // 船を画面の右寄りに置く（左に題字）
            Quaternion look = Quaternion.LookRotation(focus - pos) * Quaternion.Euler(0f, -12f, 0f);
            return new Pose(pos, look);
        }

        private void ContinueGame()
        {
            VoyageSave saved = VoyageSave.Load();
            if (saved != null) _save = saved;
            _restorePending = true;
            if (_explorer.IsReady) HandleRegionReady();
            StartVoyage(_save.HasShipPose);
        }

        private void NewGameAsk()
        {
            if (!VoyageSave.Exists)
            {
                NewGame();
                return;
            }
            UiMenu menu = _ui.BuildConfirm("新しく始めると、今のセーブを上書きします。", "はじめから", () =>
            {
                CloseOverlay();
                NewGame();
            }, "やめる", CloseOverlay);
            menu.Sound += _audio.Ui;
            OpenOverlay(Overlay.Confirm);
        }

        private void NewGame()
        {
            int seed = _save.Seed;
            _save = new VoyageSave { Seed = seed };
            _shipMap = new Vector2(_save.ShipMapX, _save.ShipMapY);
            _restorePending = true;
            if (_explorer.IsReady) HandleRegionReady();
            StartVoyage(false);
            _save.Write();
        }

        /// <summary>タイトルから船内へ寄って、歩ける状態にする。</summary>
        private void StartVoyage(bool usePose)
        {
            _stage = Stage.ToShip;
            _ui.ShowTitle(false);
            _audio.Play(_audio.FirstAvailable("ui_start", "ui_confirm"), AudioBus.Interface, 0.8f);
            _player.gameObject.SetActive(true);
            if (usePose)
                _player.Teleport(_ship.transform.TransformPoint(new Vector3(_save.PlayerX, _save.PlayerY, _save.PlayerZ)), _save.PlayerYaw);
            else
                _player.Teleport(_ship.transform.TransformPoint(_ship.SpawnPoint), _ship.SpawnYaw);
            _player.View.enabled = false;
            _cinema.enabled = true;
            ApplyLoiterFlag();
            Pose eye = _player.EyePose;
            BeginMove(new Pose(_cinema.transform.position, _cinema.transform.rotation), eye, 3.4f, () =>
            {
                _cinema.enabled = false;
                _player.View.enabled = true;
                _stage = Stage.Ship;
                _room = ShipRoom.None;
                _autosaveTimer = AutosaveSeconds;
                ShowShipHints();
            }, curve: true);
        }

        // ---- 船内 ----

        private void WireShip()
        {
            _ship.Terminal.Interact = EnterTerminal;
            _ship.Terminal.Available = () => _overlays.Count == 0;
            _ship.Bed.Interact = () =>
            {
                _audio.PlayAt(_audio.FirstAvailable("sfx_cloth", "sfx_metal_creak"), AudioBus.Effects, _ship.Bed.transform.position, 0.8f);
                _ui.Fader.FadeTo(0.85f, 0.5f, () => _ui.Fader.FadeTo(0f, 0.8f));
                Autosave();
                _ui.Toast("少し休んだ。記録を残した（セーブ）");
            };
            _ship.Radio.Interact = NextRadio;
            _ship.Shower.Interact = ToggleShower;
            _showerLoop = VoyageLoop.Attach(_ship.Shower.gameObject, "sfx_shower_loop", AudioBus.Effects, 0.8f, 10f);
            _showerLoop.Level = 0f;
            _ship.Buggy.Interact = () =>
            {
                _ui.Toast(_save.BuggyWithNextDive ? "整備済み。次の降下で一緒に降ろす予定だ。" : "整備ロボに頼めば、次の降下でバギーを降ろしてくれる。", 4f);
            };
            _ship.Telescope.Interact = () =>
            {
                _zoomed = !_zoomed;
                _player.ZoomFov = _zoomed ? 22f : 0f;
                _ui.Toast(_zoomed ? "雲の切れ間の下に、地面がかすかに見える。（もう一度で戻る）" : "", 3f);
            };
            _ship.Kettle.Interact = () => RunAction("kettle");
        }

        private void TickShip(float dt)
        {
            if (VoyageInput.Pause)
            {
                OpenPause();
                return;
            }
            if (_zoomed && VoyageInput.Move.sqrMagnitude > 0.1f)
            {
                _zoomed = false;
                _player.ZoomFov = 0f;
            }
            ShipInteractable focus = _player.Focused;
            if (focus != null)
            {
                bool pad = VoyageInput.UsingGamepad;
                if (!ReferenceEquals(_promptFocus, focus))
                {
                    _promptFocus = focus;
                    _promptLabel = focus.Verb + "　" + focus.Title;
                }
                _ui.SetPrompt(pad ? "X" : "E", focus.Icon, _promptLabel, pad);
                if (VoyageInput.Interact && focus.Interact != null)
                {
                    focus.Interact();
                    return;
                }
            }
            else
            {
                _promptFocus = null;
                _ui.SetPrompt(null);
            }

            ShipRoom room = _ship.RoomAt(_player.transform.position + Vector3.up * 0.9f);
            if (room != _room)
            {
                _room = room;
                _ui.ShowRoom(RoomName(room), RoomIcon(room));
            }
            _env.UpdateShipRoomLighting(_room, dt);
            _autosaveTimer -= dt;
            if (_autosaveTimer <= 0f)
            {
                _autosaveTimer = AutosaveSeconds;
                Autosave();
            }
        }

        private void ShowShipHints()
        {
            _ui.ShowShipHud(true);
            _ui.SetHints(VoyageInput.UsingGamepad ? PadHints : KeyHints, VoyageInput.UsingGamepad);
        }

        private static readonly KeyValuePair<string, string>[] KeyHints =
        {
            new KeyValuePair<string, string>("WASD", "移動"),
            new KeyValuePair<string, string>("Shift", "走る"),
            new KeyValuePair<string, string>("マウス", "見回す"),
            new KeyValuePair<string, string>("E", "調べる・話す"),
            new KeyValuePair<string, string>("Esc", "メニュー"),
        };

        private static readonly KeyValuePair<string, string>[] PadHints =
        {
            new KeyValuePair<string, string>("左スティック", "移動"),
            new KeyValuePair<string, string>("右スティック", "見回す"),
            new KeyValuePair<string, string>("X", "調べる・話す"),
            new KeyValuePair<string, string>("Start", "メニュー"),
        };

        /// <summary>部屋の名前の横に出す印（Resources/Voyage/UI の画像の名前）。</summary>
        private static string RoomIcon(ShipRoom room)
        {
            switch (room)
            {
                case ShipRoom.Bridge: return "room_bridge";
                case ShipRoom.Galley: return "room_galley";
                case ShipRoom.Quarters: return "room_quarters";
                case ShipRoom.Shower: return "room_shower";
                case ShipRoom.Storage: return "room_storage";
                case ShipRoom.Hangar: return "room_hangar";
                case ShipRoom.Deck: return "room_deck";
                default: return null;
            }
        }

        private static string RoomName(ShipRoom room)
        {
            switch (room)
            {
                case ShipRoom.Bridge: return "艦橋";
                case ShipRoom.Galley: return "厨房・食堂";
                case ShipRoom.Quarters: return "居住区";
                case ShipRoom.Shower: return "シャワー室";
                case ShipRoom.Storage: return "倉庫・資材室";
                case ShipRoom.Hangar: return "格納庫";
                case ShipRoom.Deck: return "展望デッキ";
                default: return "";
            }
        }

        // ---- 端末と地図 ----

        private void EnterTerminal()
        {
            if (_stage != Stage.Ship) return;
            _stage = Stage.ToTerminal;
            _ui.SetPrompt(null);
            _ui.ShowShipHud(false);
            _audio.PlayAt(_audio.FirstAvailable("sfx_terminal_boot", "ui_open"), AudioBus.Effects, _ship.Terminal.transform.position + Vector3.up, 0.8f);
            RefreshTerminalScreen();
            _cinema.transform.SetPositionAndRotation(_player.View.transform.position, _player.View.transform.rotation);
            _cinema.fieldOfView = _player.View.fieldOfView;
            _cinema.enabled = true;
            _player.View.enabled = false;
            Pose to = new Pose(_ship.TerminalView.position, _ship.TerminalView.rotation);
            BeginMove(new Pose(_cinema.transform.position, _cinema.transform.rotation), to, 0.9f, () =>
            {
                _ui.Fader.FadeTo(1f, 0.3f, () =>
                {
                    _ship.gameObject.SetActive(false);
                    _player.gameObject.SetActive(false);
                    _cinema.enabled = false;
                    _env.LeaveShip();
                    _explorer.Suspended = false;
                    _stage = Stage.Terminal;
                    _ui.Fader.FadeTo(0f, 0.45f);
                    if (!_explorer.IsReady) _ui.Toast("地図を生成しています…", 4f);
                });
            });
        }

        private void TickTerminal()
        {
            if (World != null && World.Mode != RegionWorldMode.Overview2D) return;
            bool leave = _ui.TickLeaveButton(true, _audio.Ui) || VoyageInput.LeaveTerminal;
            if (VoyageInput.Pause && !_explorer.HasOpenCard)
            {
                OpenPause();
                return;
            }
            if (leave) LeaveTerminal();
        }

        private void LeaveTerminal(Action after = null)
        {
            if (_stage != Stage.Terminal) return;
            _stage = Stage.Leaving;
            _audio.Ui(UiSound.Close);
            _ui.Fader.FadeTo(1f, 0.35f, () =>
            {
                _explorer.Suspended = true;
                _env.EnterShip();
                _ship.gameObject.SetActive(true);
                _player.gameObject.SetActive(true);
                // 端末の前に立って、少し引いた所から
                Vector3 stand = _ship.transform.TransformPoint(_ship.BridgeSpawn);
                _player.Teleport(stand, _ship.transform.eulerAngles.y + _ship.BridgeYaw, 8f);
                _player.View.enabled = true;
                _cinema.enabled = false;
                _stage = Stage.Ship;
                _room = ShipRoom.None;
                ShowShipHints();
                RefreshTerminalScreen();
                Autosave();
                _ui.Fader.FadeTo(0f, 0.5f);
                if (after != null) after();
            });
        }

        private void TickWorld()
        {
            if (VoyageInput.Pause)
            {
                OpenPause();
                return;
            }
            RegionWorldSession w = World;
            if (w == null) return;
            if (_buggyPending && w.Mode == RegionWorldMode.OpenWorld3D && w.Locomotion != null && w.Locomotion.IsEnabled)
            {
                _buggyPending = false;
                if (w.Locomotion.SummonBuggyNearby())
                {
                    _save.BuggyWithNextDive = false;
                    _save.Flags.Remove("buggy_next");
                    _ui.Toast("整備ロボがバギーを降ろしてくれた。F で乗る", 5f);
                }
            }
            if (w.Drone != null && w.Drone.IsActive && !_droneConfigured)
            {
                _droneConfigured = true;
                ApplyLoiterFlag();
            }
            else if (w.Drone != null && !w.Drone.IsActive) _droneConfigured = false;
        }

        /// <summary>地図の画面が降下・上昇した時に、こちらの段階を合わせる。</summary>
        private void WatchWorldMode()
        {
            RegionWorldSession w = World;
            if (w == null) return;
            RegionWorldMode mode = w.Mode;
            if (mode == _lastMode) return;
            RegionWorldMode was = _lastMode;
            _lastMode = mode;
            if (_stage != Stage.Terminal && _stage != Stage.World) return;
            if (was == RegionWorldMode.Overview2D && mode != RegionWorldMode.Overview2D)
            {
                _stage = Stage.World;
                _diveTarget = _explorer.CursorMapPosition;
                _buggyPending = _save.BuggyWithNextDive;
                _audio.Play(_audio.FirstAvailable("sfx_dive_wind_rush", "amb_wind_high"), AudioBus.Effects, 0.75f, 0.02f);
            }
            else if (mode == RegionWorldMode.Overview2D)
            {
                _stage = Stage.Terminal;
                _buggyPending = false;
                _audio.Play(_audio.FirstAvailable("sfx_ascend_whoosh", "sfx_dive_wind_rush"), AudioBus.Effects, 0.5f, 0.02f);
            }
        }

        private void UpdateMapOverlay(float dt)
        {
            bool mapVisible = (_stage == Stage.Terminal || _stage == Stage.World) && _explorer.IsReady;
            if (_stage == Stage.World)
            {
                // 船は降下した地点の上へ向かう（見た目だけ）
                _shipMap = Vector2.MoveTowards(_shipMap, _diveTarget, dt * 6f);
                _save.ShipMapX = _shipMap.x;
                _save.ShipMapY = _shipMap.y;
                RegionHost.HasShipMapPosition = true;
                RegionHost.ShipMapX = _shipMap.x;
                RegionHost.ShipMapY = _shipMap.y;
            }
            bool overview = World == null || World.Mode == RegionWorldMode.Overview2D || World.Mode == RegionWorldMode.Diving || World.Mode == RegionWorldMode.Ascending;
            if (mapVisible && overview) _ui.SetShipMarker(true, _explorer.MapToViewLocal(_shipMap), _pulse);
            else _ui.SetShipMarker(false, Vector2.zero, 0f);
            if (_stage != Stage.Terminal) _ui.TickLeaveButton(false);
        }

        private void RefreshTerminalScreen()
        {
            Texture2D map = _explorer.MapTexture;
            if (map == null || _ship.TerminalScreen == null) return;
            Material m = _ship.TerminalScreen.material;
            m.SetTexture("_BaseMap", map);
            m.SetTexture("_EmissionMap", map);
            m.SetColor("_BaseColor", new Color(0.35f, 0.35f, 0.35f));
            m.SetColor("_EmissionColor", new Color(0.9f, 0.85f, 0.75f));
            m.SetTextureScale("_BaseMap", Vector2.one);
            m.EnableKeyword("_EMISSION");
            _env.SetGroundTexture(map);
        }

        private void HandleRegionReady()
        {
            RefreshTerminalScreen();
            if (_restorePending && _explorer.IsReady)
            {
                _restorePending = false;
                _explorer.RestoreDiscoveries(_save.Discovered, _save.DiscoveredDungeons, _save.ExpeditionDaysLeft);
            }
        }

        // ---- 一時停止・設定 ----

        private void OpenOverlay(Overlay overlay)
        {
            _overlays.Push(overlay);
            ShowOverlays();
        }

        private void CloseOverlay()
        {
            if (_overlays.Count == 0) return;
            Overlay closing = _overlays.Pop();
            if (closing == Overlay.Settings)
            {
                _settings.Save();
                _settings.Apply();
            }
            _audio.Ui(UiSound.Close);
            ShowOverlays();
        }

        private void ShowOverlays()
        {
            Overlay top = _overlays.Count > 0 ? _overlays.Peek() : Overlay.None;
            _ui.ShowPause(top == Overlay.Pause);
            _ui.ShowSettings(top == Overlay.Settings);
            _ui.ShowConfirm(top == Overlay.Confirm);
            _ui.ShowTalk(top == Overlay.Talk);
            bool shipHud = _stage == Stage.Ship && top == Overlay.None;
            _ui.ShowShipHud(shipHud);
            if (_stage == Stage.Title) _ui.ShowTitle(top == Overlay.None);
        }

        private void OpenPause()
        {
            var items = new List<KeyValuePair<string, Action>>();
            items.Add(new KeyValuePair<string, Action>("再開", CloseOverlay));
            items.Add(new KeyValuePair<string, Action>("設定", () => OpenSettings(Overlay.Pause)));
            if (_stage == Stage.Terminal)
                items.Add(new KeyValuePair<string, Action>("船内へ戻る", () =>
                {
                    CloseOverlay();
                    LeaveTerminal();
                }));
            if (_stage == Stage.World)
            {
                items.Add(new KeyValuePair<string, Action>("地図へ戻る", () =>
                {
                    CloseOverlay();
                    if (World != null) World.AscendToOverview2D();
                }));
                items.Add(new KeyValuePair<string, Action>("飛空艇へ戻る", () =>
                {
                    CloseOverlay();
                    if (World != null) World.ReturnToOverviewImmediate();
                    _stage = Stage.Terminal;
                    LeaveTerminal();
                }));
            }
            if (_stage == Stage.Ship || _stage == Stage.Terminal)
                items.Add(new KeyValuePair<string, Action>("タイトルへ戻る", AskTitle));
            items.Add(new KeyValuePair<string, Action>("ゲームを終了", AskQuit));
            UiMenu menu = _ui.BuildPauseMenu(items);
            menu.Sound += _audio.Ui;
            _audio.Ui(UiSound.Open);
            OpenOverlay(Overlay.Pause);
        }

        private void AskTitle()
        {
            UiMenu menu = _ui.BuildConfirm("記録してタイトルへ戻ります。", "戻る", () =>
            {
                _overlays.Clear();
                ShowOverlays();
                Autosave();
                _stage = Stage.Leaving;
                _ui.Fader.FadeTo(1f, 0.5f, () =>
                {
                    _explorer.Suspended = true;
                    _ui.TickLeaveButton(false);
                    _ui.SetShipMarker(false, Vector2.zero, 0f);
                    EnterTitle(false);
                });
            }, "やめる", CloseOverlay);
            menu.Sound += _audio.Ui;
            OpenOverlay(Overlay.Confirm);
        }

        private void AskQuit()
        {
            string message = InGame ? "記録してゲームを終了します。" : "ゲームを終了します。";
            UiMenu menu = _ui.BuildConfirm(message, "終了する", () =>
            {
                if (InGame) Autosave();
                _ui.Fader.FadeTo(1f, 0.4f);
                _quitDelay = 0.45f;
            }, "やめる", CloseOverlay);
            menu.Sound += _audio.Ui;
            OpenOverlay(Overlay.Confirm);
        }

        private static void QuitNow()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OpenSettings(Overlay returnTo)
        {
            _settingsReturn = returnTo;
            UiMenu m = _ui.NewSettingsMenu();
            VoyageSettings s = _settings;
            Func<float, string> pct = v => Mathf.RoundToInt(v * 100f).ToString();
            m.AddSlider("全体の音量", () => s.MasterVolume, v => s.MasterVolume = v, () => pct(s.MasterVolume));
            m.AddSlider("音楽", () => s.MusicVolume, v => s.MusicVolume = v, () => pct(s.MusicVolume));
            m.AddSlider("環境音", () => s.AmbienceVolume, v => s.AmbienceVolume = v, () => pct(s.AmbienceVolume));
            m.AddSlider("効果音", () => s.EffectsVolume, v => s.EffectsVolume = v, () => pct(s.EffectsVolume));
            m.AddSlider("画面の音", () => s.InterfaceVolume, v => s.InterfaceVolume = v, () => pct(s.InterfaceVolume));
            m.AddSlider("ロボットの声", () => s.VoiceVolume, v => s.VoiceVolume = v, () => pct(s.VoiceVolume));
            m.AddSlider("視点の感度", () => Mathf.InverseLerp(0.2f, 3f, s.LookSensitivity), v => s.LookSensitivity = Mathf.Lerp(0.2f, 3f, v), () => s.LookSensitivity.ToString("0.0"));
            m.AddChoice("上下の反転", () => s.InvertY ? "する" : "しない", d => s.InvertY = !s.InvertY);
            m.AddSlider("視野角（船内）", () => Mathf.InverseLerp(55f, 100f, s.FieldOfView), v => s.FieldOfView = Mathf.Round(Mathf.Lerp(55f, 100f, v)), () => s.FieldOfView.ToString("0"));
            m.AddChoice("地上の視点", () => s.GroundMouseLook ? "マウスで回す" : "右ドラッグで回す", d => s.GroundMouseLook = !s.GroundMouseLook);
            m.AddChoice("歩く時の揺れ", () => s.HeadBob ? "あり" : "なし", d => s.HeadBob = !s.HeadBob);
            m.AddChoice("文字の速さ", () => new[] { "遅い", "普通", "速い", "すぐ全部" }[Mathf.Clamp(s.TextSpeed, 0, 3)], d => s.TextSpeed = (s.TextSpeed + d + 4) % 4);
            m.AddChoice("画面", () => s.Fullscreen ? "全画面" : "ウィンドウ", d =>
            {
                s.Fullscreen = !s.Fullscreen;
                s.Apply();
            });
            m.AddChoice("垂直同期", () => s.VSync ? "オン" : "オフ", d =>
            {
                s.VSync = !s.VSync;
                s.Apply();
            });
            m.AddChoice("画質", () => QualityName(s), d =>
            {
                int count = QualitySettings.names.Length;
                int current = s.QualityLevel >= 0 ? s.QualityLevel : QualitySettings.GetQualityLevel();
                s.QualityLevel = (current + d + count) % count;
                s.Apply();
            });
            m.AddButton("戻る", CloseOverlay);
            m.Sound += _audio.Ui;
            _ui.LayoutSettings();
            OpenOverlay(Overlay.Settings);
        }

        private static string QualityName(VoyageSettings s)
        {
            int level = s.QualityLevel >= 0 ? s.QualityLevel : QualitySettings.GetQualityLevel();
            string[] names = QualitySettings.names;
            if (level < 0 || level >= names.Length) return "-";
            switch (names[level])
            {
                case "PC": return "高";
                case "Mobile": return "軽量";
                default: return names[level];
            }
        }

        private void TickOverlay(float dt)
        {
            Overlay top = _overlays.Peek();
            switch (top)
            {
                case Overlay.Pause:
                    if (VoyageInput.Cancel || VoyageInput.Pause)
                    {
                        CloseOverlay();
                        return;
                    }
                    _ui.PauseMenu.Tick(_ui.Menus);
                    if (_overlays.Count > 0 && _overlays.Peek() == Overlay.Pause) _ui.PauseMenu.Refresh();
                    break;
                case Overlay.Settings:
                    if (VoyageInput.Cancel || VoyageInput.Pause)
                    {
                        CloseOverlay();
                        return;
                    }
                    _ui.SettingsMenu.Tick(_ui.Menus);
                    _ui.SettingsMenu.Refresh();
                    _ui.SetSettingsHint(VoyageInput.UsingGamepad ? "↑↓ 選ぶ　←→ 変える　B 戻る" : "↑↓ 選ぶ　←→ 変える　マウスで棒をつかむ　Esc 戻る");
                    break;
                case Overlay.Confirm:
                    if (VoyageInput.Cancel || VoyageInput.Pause)
                    {
                        CloseOverlay();
                        return;
                    }
                    _ui.ConfirmMenu.Tick(_ui.Menus);
                    if (_overlays.Count > 0 && _overlays.Peek() == Overlay.Confirm) _ui.ConfirmMenu.Refresh();
                    break;
                case Overlay.Talk:
                    TickTalk(dt);
                    break;
            }
        }

        // ---- 会話 ----

        private void BeginTalk(ShipRobot robot)
        {
            DialogueFile file = DialogueRunner.Load(robot.DialogueId);
            if (file == null || !_dialogue.Begin(file, robot.Title))
            {
                _ui.Toast(robot.Title + "は作業に集中している。");
                return;
            }
            _talkTo = robot;
            robot.Talking = true;
            _player.ZeroVelocity();
            _player.SetLookTarget(robot.transform);
            _talkLine = _dialogue.Line;
            _typed = 0f;
            _lastShownChars = -1;
            _lastTalkShown = "";
            _choicesShown = false;
            _talkFlagsChanged = false;
            _promptFocus = null;
            _ui.SetPrompt(null);
            _audio.Play(_audio.FirstAvailable("voice_" + robot.DialogueId, "voice_robot", "ui_open"), AudioBus.Voice, 0.7f);
            OpenOverlay(Overlay.Talk);
        }

        private void BeginDynamicNarrative(string narrativeId, ShipRobot robot)
        {
            string id = string.IsNullOrEmpty(narrativeId) ? "survey" : narrativeId;
            TextAsset asset = Resources.Load<TextAsset>("Voyage/Narrative/" + id);
            var discoveredIds = new List<int>(_save.Discovered);
            if (_explorer.IsReady && _explorer.Session != null)
            {
                foreach (RegionSite site in _explorer.Session.Discovered)
                    if (!discoveredIds.Contains(site.Id)) discoveredIds.Add(site.Id);
            }
            var ctx = new VoyageNarrativeContext
            {
                Seed = _save.Seed,
                Region = _explorer.IsReady ? _explorer.Region : null,
                DiscoveredSiteIds = discoveredIds,
                Flags = _save.Flags
            };
            StoryPremise builtPremise;
            NarrativeModel model = VoyageNarrativeSession.CreateModelFromJsonOrRegion(
                asset != null ? asset.text : null,
                ctx,
                out builtPremise);
            string fallbackSpeaker = robot != null ? robot.Title : "案内ドローン";
            var runtime = new VoyageNarrativeRuntime(model, _save.Flags, SetFlag, Substitute, fallbackSpeaker);
            if (!_dialogue.BeginNarrative(runtime, fallbackSpeaker))
            {
                _ui.Toast("観測記録を読み込めませんでした。");
                return;
            }
            _talkTo = robot;
            if (robot != null)
            {
                robot.Talking = true;
                _player.ZeroVelocity();
                _player.SetLookTarget(robot.transform);
            }
            _talkLine = _dialogue.Line;
            _typed = 0f;
            _lastShownChars = -1;
            _lastTalkShown = "";
            _choicesShown = false;
            _ui.HideChoices();
            _promptFocus = null;
            _ui.SetPrompt(null);
            if (_overlays.Count == 0 || _overlays.Peek() != Overlay.Talk)
                OpenOverlay(Overlay.Talk);
        }

        private void EndTalk()
        {
            if (_talkTo != null) _talkTo.Talking = false;
            _talkTo = null;
            _player.ClearLookTarget();
            _ui.HideChoices();
            _dialogue.End();
            if (_overlays.Count > 0 && _overlays.Peek() == Overlay.Talk) _overlays.Pop();
            if (_talkFlagsChanged)
            {
                _talkFlagsChanged = false;
                Autosave();
            }
            ShowOverlays();
        }

        private void TickTalk(float dt)
        {
            if (_dialogue.Finished)
            {
                EndTalk();
                return;
            }
            if (!ReferenceEquals(_talkLine, _dialogue.Line))
            {
                _talkLine = _dialogue.Line;
                _typed = 0f;
                _lastShownChars = -1;
                _lastTalkShown = "";
                _choicesShown = false;
                _ui.HideChoices();
            }
            string line = _talkLine ?? "";
            int before = Mathf.Min(line.Length, (int)_typed);
            _typed += _settings.CharactersPerSecond * dt;
            int shown = Mathf.Min(line.Length, (int)_typed);
            if (shown > before) Beep(line, before, shown);
            if (shown != _lastShownChars)
            {
                _lastShownChars = shown;
                _lastTalkShown = shown == line.Length ? line : line.Substring(0, shown);
            }
            bool complete = shown >= line.Length;
            bool choicesNow = complete && (_dialogue.ChoicesFollowLine || _dialogue.AtChoices);
            _ui.SetTalk(_dialogue.Speaker, _lastTalkShown, complete && !choicesNow, _talkTo != null ? _talkTo.DialogueId : null);

            if (choicesNow)
            {
                if (!_choicesShown)
                {
                    _choicesShown = true;
                    _choicesOpenedAt = Time.unscaledTime;
                    var labels = new List<string>();
                    for (int i = 0; i < _dialogue.ChoiceCount; i++) labels.Add(_dialogue.ChoiceText(i));
                    UiMenu menu = _ui.SetChoices(labels, index =>
                    {
                        _ui.HideChoices();
                        _dialogue.Choose(index);
                        _talkLine = null;
                    });
                    if (menu != null)
                    {
                        menu.Sound -= _audio.Ui;
                        menu.Sound += _audio.Ui;
                    }
                }
                if (VoyageInput.Cancel)
                {
                    _audio.Ui(UiSound.Back);
                    EndTalk();
                    return;
                }
                if (_ui.Choices != null)
                {
                    _ui.Choices.Tick(_ui.Talk);
                    if (_ui.Choices != null && VoyageInput.Interact && Time.unscaledTime - _choicesOpenedAt > 0.15f)
                    {
                        UiMenuItem item = _ui.Choices.FocusedItem;
                        if (item != null && item.Submit != null)
                        {
                            _audio.Ui(UiSound.Confirm);
                            item.Submit();
                            return;
                        }
                    }
                    if (_ui.Choices != null) _ui.Choices.Refresh();
                }
                return;
            }

            bool next = VoyageInput.Submit || VoyageInput.Interact || VoyageUi.Clicked;
            if (VoyageInput.Cancel)
            {
                if (!complete)
                {
                    _typed = line.Length;
                    return;
                }
                _audio.Ui(UiSound.Back);
                EndTalk();
                return;
            }
            if (!next) return;
            if (!complete)
            {
                _typed = line.Length;
                return;
            }
            _audio.Ui(UiSound.Move);
            _dialogue.Advance();
        }

        private void Beep(string line, int from, int to)
        {
            if (Time.unscaledTime < _nextBeepAt) return;
            for (int i = from; i < to; i++)
            {
                char c = line[i];
                if (char.IsWhiteSpace(c) || "、。！？…・「」（）".IndexOf(c) >= 0) continue;
                if ((i & 1) != 0) continue;
                string id = _talkTo != null ? _talkTo.DialogueId : "robot";
                string cue = _audio.FirstAvailable("voice_" + id, "voice_robot");
                float pitch = id == "inventory" ? 0.09f : id == "cook" ? 0.06f : 0.05f;
                _nextBeepAt = Time.unscaledTime + 0.065f;
                _audio.Play(cue, AudioBus.Voice, 0.45f, pitch, 0.06f);
                return;
            }
        }

        private bool HasFlag(string flag)
        {
            return _save.HasFlag(flag);
        }

        private void SetFlag(string flag)
        {
            _save.SetFlag(flag);
            if (_talkTo != null) _talkFlagsChanged = true;
        }

        private string Substitute(string text)
        {
            if (text.IndexOf('{') < 0) return text;
            ExplorationSession session = _explorer.IsReady ? _explorer.Session : null;
            int found = session != null ? session.Discovered.Count : _save.Discovered.Count;
            int total = session != null ? session.TotalSites : 0;
            return text.Replace("{discovered}", found.ToString())
                .Replace("{total}", total.ToString())
                .Replace("{remaining}", Mathf.Max(0, total - found).ToString())
                .Replace("{buggy}", _save.BuggyWithNextDive ? "次の降下で一緒に降ろす予定" : "格納庫で待機中")
                .Replace("{loiter}", _save.HasFlag("loiter_figure8") ? "8 の字" : "周回")
                .Replace("{music}", _scape.RadioOverride ?? "場面に合わせた曲");
        }

        /// <summary>会話から既存の機能を動かす命令。</summary>
        private void RunAction(string actions)
        {
            if (string.IsNullOrEmpty(actions)) return;
            foreach (string raw in actions.Split(';'))
            {
                string a = raw.Trim();
                if (a.Length == 0) continue;
                string arg = "";
                int colon = a.IndexOf(':');
                string verb = colon >= 0 ? a.Substring(0, colon) : a;
                if (colon >= 0) arg = a.Substring(colon + 1);
                switch (verb)
                {
                    case "map_clouds": _explorer.NextCloudOpacity(); break;
                    case "map_area": _explorer.NextAreaDisplay(); break;
                    case "map_style": _explorer.NextStyle(); RefreshTerminalScreen(); break;
                    case "buggy":
                        _save.BuggyWithNextDive = arg == "on";
                        if (_save.BuggyWithNextDive) _save.SetFlag("buggy_next");
                        else _save.Flags.Remove("buggy_next");
                        break;
                    case "loiter":
                        if (arg == "figure8") _save.SetFlag("loiter_figure8");
                        else _save.Flags.Remove("loiter_figure8");
                        ApplyLoiterFlag();
                        break;
                    case "save":
                        Autosave();
                        break;
                    case "flag":
                        _save.SetFlag(arg);
                        if (_talkTo != null) _talkFlagsChanged = true;
                        break;
                    case "music":
                        _scape.RadioOverride = arg == "auto" ? null : arg;
                        break;
                    case "cook":
                        _cookUntil = Time.time + 9f;
                        if (arg == "soup")
                        {
                            _audio.PlayAt(_audio.FirstAvailable("sfx_metal_pot", "sfx_plates"), AudioBus.Effects, _ship.StoveSteam.transform.position, 0.72f);
                            _save.SetFlag("cooked_soup");
                            _ui.Toast("あたたかいスープを温め始めた。", 2.8f);
                        }
                        else if (arg == "stirfry")
                        {
                            _audio.PlayAt(_audio.FirstAvailable("sfx_kitchen_chop"), AudioBus.Effects, _ship.StoveSteam.transform.position, 0.78f);
                            _save.SetFlag("cooked_stirfry");
                            _ui.Toast("香ばしい炒め物を作り始めた。", 2.8f);
                        }
                        else
                        {
                            _audio.PlayAt(_audio.FirstAvailable("sfx_kitchen_chop"), AudioBus.Effects, _ship.StoveSteam.transform.position, 0.7f);
                        }
                        if (_talkTo != null) _talkFlagsChanged = true;
                        break;
                    case "narrative":
                        BeginDynamicNarrative(arg, _talkTo);
                        break;
                    case "kettle":
                        if (_kettleAt < 0f)
                        {
                            _kettleAt = Time.time + 7f;
                            _audio.PlayAt(_audio.FirstAvailable("sfx_metal_pot", "sfx_plates"), AudioBus.Effects, _ship.Kettle.transform.position, 0.7f);
                            _ui.Toast("やかんを火にかけた。");
                        }
                        break;
                }
            }
        }

        private void ApplyLoiterFlag()
        {
            RegionWorldSession w = World;
            if (w == null || w.Drone == null) return;
            if (_save.HasFlag("loiter_figure8")) w.Drone.SetIdleBehavior(new FigureEightLoiterBehavior());
            else w.Drone.SetIdleBehavior(new OrbitLoiterBehavior());
        }

        // ---- 船内の演出 ----

        private void NextRadio()
        {
            if (_radio.Count == 0)
            {
                _radio.Add(null);
                foreach (string cue in new[] { "music_ship", "music_map", "music_title", "music_plains", "music_forest", "music_desert", "music_coast", "music_snow", "music_highland" })
                    if (_audio.Has(cue)) _radio.Add(cue);
                _radio.Add("off");
            }
            _radioIndex = (_radioIndex + 1) % _radio.Count;
            string pick = _radio[_radioIndex];
            _scape.RadioOverride = pick;
            _audio.PlayAt(_audio.FirstAvailable("sfx_radio_tune", "ui_adjust"), AudioBus.Effects, _ship.Radio.transform.position, 0.7f);
            _ui.Toast("ラジオ: " + RadioName(pick));
        }

        private static string RadioName(string cue)
        {
            switch (cue)
            {
                case null: return "場面に合わせる";
                case "off": return "止める";
                case "music_ship": return "船内の曲";
                case "music_map": return "航路の曲";
                case "music_title": return "雲海の曲";
                case "music_plains": return "草原の曲";
                case "music_forest": return "森の曲";
                case "music_desert": return "砂漠の曲";
                case "music_coast": return "海辺の曲";
                case "music_snow": return "雪原の曲";
                case "music_highland": return "高地の曲";
                default: return cue;
            }
        }

        private void ToggleShower()
        {
            _showerOn = !_showerOn;
            if (_showerOn) _ship.ShowerWater.Play();
            else _ship.ShowerWater.Stop();
            _showerLoop.Level = _showerOn ? 1f : 0f;
            _audio.PlayAt(_audio.FirstAvailable("sfx_valve", "sfx_metal_click"), AudioBus.Effects, _ship.Shower.transform.position, 0.7f);
        }

        private void TickPresentation(float dt)
        {
            if (_ship == null || !_ship.gameObject.activeInHierarchy) return;
            if (_ship.StoveSteam != null)
            {
                var emission = _ship.StoveSteam.emission;
                emission.rateOverTime = Time.time < _cookUntil ? 40f : 12f;
            }
            if (_kettleAt >= 0f && Time.time >= _kettleAt)
            {
                _kettleAt = -1f;
                _audio.PlayAt(_audio.FirstAvailable("sfx_kettle"), AudioBus.Effects, _ship.Kettle.transform.position, 0.8f);
                _ui.Toast("お湯が沸いた。", 2.5f);
                _cookUntil = Time.time + 4f;
            }
        }

        // ---- カメラの移動 ----

        private void BeginMove(Pose from, Pose to, float seconds, Action done, bool curve = false)
        {
            _moveFrom = from;
            _moveTo = to;
            _moveTime = 0f;
            _moveLength = seconds;
            _moveDone = done;
            _moving = true;
            _moveCurve = curve;
        }

        private bool _moveCurve;

        private void TickMove(float dt)
        {
            if (!_moving) return;
            _moveTime += dt;
            float t = Mathf.Clamp01(_moveTime / _moveLength);
            float e = t * t * (3f - 2f * t);
            Vector3 p;
            if (_moveCurve)
            {
                // 上から回り込んで甲板へ降りる
                Vector3 mid = Vector3.Lerp(_moveFrom.position, _moveTo.position, 0.5f) + Vector3.up * 14f;
                float u = 1f - e;
                p = u * u * _moveFrom.position + 2f * u * e * mid + e * e * _moveTo.position;
                _cinema.fieldOfView = Mathf.Lerp(50f, _player.View.fieldOfView, e);
            }
            else p = Vector3.Lerp(_moveFrom.position, _moveTo.position, e);
            Quaternion r = Quaternion.Slerp(_moveFrom.rotation, _moveTo.rotation, _moveCurve ? Mathf.Pow(e, 1.6f) : e);
            _cinema.transform.SetPositionAndRotation(p, r);
            if (t >= 1f)
            {
                _moving = false;
                Action done = _moveDone;
                _moveDone = null;
                if (done != null) done();
            }
        }

        // ---- 確認用の自動操作（エディタの撮影手順 VoyageSmoke が呼ぶ） ----

        private static readonly Dictionary<string, Vector4> Spots = new Dictionary<string, Vector4>
        {
            // x, y, z（船の座標）, 向き
            { "quarters-desk", new Vector4(-1.7f, 0f, -1.2f, 308f) },
            { "shower", new Vector4(-2.3f, 0f, 2.3f, 8f) },
            { "galley", new Vector4(0f, 0f, 1.2f, 0f) },
            { "mess", new Vector4(-0.6f, 0f, 0.8f, 158f) },
            { "storage", new Vector4(2.2f, 0f, 5.2f, 180f) },
            { "hangar", new Vector4(-0.3f, 0f, -6.6f, 194f) },
            { "deck", new Vector4(2.9f, 2.94f, -5.4f, 330f) },
            { "deck-bow", new Vector4(0f, 2.94f, 8.0f, 0f) },
            { "bridge", new Vector4(0f, 0f, 7.0f, 0f) },
        };

        /// <summary>決まった操作をして、結果を短い文で返す（人の操作の代わり。遊びの中では使わない）。</summary>
        public string Automate(string command)
        {
            string verb = command, arg = "";
            int colon = command.IndexOf(':');
            if (colon >= 0)
            {
                verb = command.Substring(0, colon);
                arg = command.Substring(colon + 1);
            }
            switch (verb)
            {
                case "title-menu":
                    _titleStage = 1;
                    _titleAlpha = 1f;
                    return "ok";
                case "new-game":
                    VoyageSave.FileName = "voyage-save-smoke.json";
                    NewGame();
                    return "ok";
                case "look":
                {
                    Vector4 spot;
                    if (!Spots.TryGetValue(arg, out spot)) return "no spot";
                    _player.Teleport(_ship.transform.TransformPoint(new Vector3(spot.x, spot.y, spot.z)), spot.w, 6f);
                    return "ok " + RoomName(_ship.RoomAt(_player.transform.position + Vector3.up * 0.9f));
                }
                case "talk":
                    foreach (ShipRobot r in _robots)
                        if (r.DialogueId == arg)
                        {
                            // ロボットの前（船の中心線の側）に立って向き合ってから話しかける
                            Vector3 local = _ship.transform.InverseTransformPoint(r.transform.position);
                            Vector3 stand = new Vector3(local.x * 0.35f, 0f, local.z);
                            if (Mathf.Abs(local.x) < 0.9f) stand.z -= 1.9f;
                            Vector3 to = local - stand;
                            float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                            _player.Teleport(_ship.transform.TransformPoint(stand), _ship.transform.eulerAngles.y + yaw, 4f);
                            BeginTalk(r);
                            return "ok";
                        }
                    return "no robot";
                case "talk-next":
                    // 選択肢が出るところまで進める
                    for (int i = 0; i < 8 && !_dialogue.Finished && !_dialogue.AtChoices && !_dialogue.ChoicesFollowLine; i++)
                        _dialogue.Advance();
                    _typed = 100000f;
                    return _dialogue.Finished ? "finished" : _dialogue.AtChoices || _dialogue.ChoicesFollowLine ? "choices" : "line";
                case "talk-end":
                    EndTalk();
                    return "ok";
                case "talk-narrative":
                    BeginDynamicNarrative(arg, null);
                    return _dialogue.IsNarrativeDynamic ? "ok" : "failed";
                case "pause":
                    OpenPause();
                    return "ok";
                case "settings":
                    OpenSettings(Overlay.Pause);
                    return "ok";
                case "close-all":
                    while (_overlays.Count > 0) CloseOverlay();
                    return "ok";
                case "terminal":
                    EnterTerminal();
                    return _stage.ToString();
                case "dive":
                {
                    if (!_explorer.IsReady) return "not ready";
                    Vector2 land = FindLand();
                    _explorer.MoveCursor(land.x, land.y);
                    return _explorer.DiveToOpenWorldAtCursor() ? "diving to " + land : "rejected";
                }
                case "ascend":
                    if (World != null) World.AscendToOverview2D();
                    return "ok";
                case "leave":
                    LeaveTerminal();
                    return "ok";
                case "outside":
                    _ui.ShowShipHud(false);
                    _cinema.enabled = true;
                    _player.View.enabled = false;
                    _stage = Stage.ToShip;
                    Vector3 eye = _ship.transform.TransformPoint(new Vector3(16f, 7f, 20f));
                    Vector3 at = _ship.transform.TransformPoint(new Vector3(0f, 4f, -1f));
                    _cinema.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye));
                    _cinema.fieldOfView = 50f;
                    return "ok";
                case "state":
                    return _stage + " overlay=" + (_overlays.Count > 0 ? _overlays.Peek().ToString() : "none") + " mode=" + (World != null ? World.Mode.ToString() : "-") + " room=" + _room;
                default:
                    return "unknown";
            }
        }

        /// <summary>地図の中央に近い、草原か疎林の地点（降下の確認用）。</summary>
        private Vector2 FindLand()
        {
            RegionData region = _explorer.Region;
            Vector2 best = new Vector2(50f, 50f);
            float bestD = float.MaxValue;
            for (float y = 10f; y <= 90f; y += 2.5f)
                for (float x = 10f; x <= 90f; x += 2.5f)
                {
                    RegionBiome b = region.BiomeAtMap(x, y);
                    if (b != RegionBiome.Grassland && b != RegionBiome.Savanna) continue;
                    float d = (x - 50f) * (x - 50f) + (y - 50f) * (y - 50f);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = new Vector2(x, y);
                    }
                }
            return best;
        }

        // ---- 記録 ----

        private void Autosave()
        {
            if (_explorer.IsReady && _explorer.Session != null)
            {
                _save.Discovered = _explorer.Session.SaveDiscoveredIds();
                _save.DiscoveredDungeons = _explorer.Session.SaveDiscoveredDungeonIds();
            }
            if (_explorer.IsReady && _explorer.Expedition != null)
            {
                _save.ExpeditionDaysLeft = _explorer.Expedition.DaysLeft;
            }
            _save.ShipMapX = _shipMap.x;
            _save.ShipMapY = _shipMap.y;
            if (_player.gameObject.activeInHierarchy && _stage == Stage.Ship)
            {
                Vector3 local = _ship.transform.InverseTransformPoint(_player.transform.position);
                _save.PlayerX = local.x;
                _save.PlayerY = local.y;
                _save.PlayerZ = local.z;
                _save.PlayerYaw = _player.Yaw - _ship.transform.eulerAngles.y;
                _save.HasShipPose = true;
            }
            _save.Write();
            _ui.Toast("記録しました", 2f);
        }

        private void OnApplicationQuit()
        {
            if (InGame) Autosave();
            Time.timeScale = 1f;
            RegionHost.InputBlocked = false;
        }

        private void HandleMapSound(RegionSoundCue cue, float pan)
        {
            string chosen;
            float vol = 0.65f;
            float pitch = 0.03f;
            float cooldown = 0f;
            switch (cue)
            {
                case RegionSoundCue.CursorMove:
                    chosen = _audio.FirstAvailable("ui_move", "ui_adjust");
                    vol = 0.42f;
                    cooldown = 0.045f;
                    break;
                case RegionSoundCue.SearchStart:
                    chosen = _audio.FirstAvailable("sfx_terminal_boot", "ui_open");
                    vol = 0.68f;
                    cooldown = 0.12f;
                    break;
                case RegionSoundCue.SignalNone:
                    chosen = _audio.FirstAvailable("ui_back", "ui_close");
                    vol = 0.5f;
                    break;
                case RegionSoundCue.SignalFaint:
                    chosen = _audio.FirstAvailable("ui_adjust", "ui_move");
                    vol = 0.58f;
                    break;
                case RegionSoundCue.SignalStrong:
                    chosen = _audio.FirstAvailable("ui_confirm", "ui_open");
                    vol = 0.72f;
                    break;
                case RegionSoundCue.Found:
                case RegionSoundCue.CampMade:
                case RegionSoundCue.ExpeditionComplete:
                    chosen = _audio.FirstAvailable("ui_open", "ui_confirm");
                    vol = 0.85f;
                    break;
                case RegionSoundCue.CardOpen:
                case RegionSoundCue.ClueRead:
                    chosen = _audio.FirstAvailable("ui_open", "ui_confirm");
                    vol = 0.65f;
                    break;
                case RegionSoundCue.CardClose:
                    chosen = _audio.FirstAvailable("ui_close", "ui_back");
                    vol = 0.6f;
                    break;
                case RegionSoundCue.Refused:
                case RegionSoundCue.ExpeditionEnd:
                    chosen = _audio.FirstAvailable("ui_back", "ui_close");
                    vol = 0.68f;
                    break;
                case RegionSoundCue.Toggle:
                case RegionSoundCue.NextRegion:
                    chosen = _audio.FirstAvailable("sfx_radio_tune", "ui_adjust");
                    vol = 0.62f;
                    break;
                case RegionSoundCue.RegionReady:
                case RegionSoundCue.DetailReady:
                    chosen = _audio.FirstAvailable("sfx_terminal_boot", "ui_confirm");
                    vol = 0.52f;
                    cooldown = 0.25f;
                    break;
                default:
                    chosen = _audio.FirstAvailable("ui_move");
                    break;
            }
            AudioSource src = _audio.Play(chosen, AudioBus.Interface, vol, pitch, cooldown);
            if (src != null && Mathf.Abs(pan) > 0.01f)
                src.panStereo = Mathf.Clamp(pan, -0.7f, 0.7f);
        }

        private void HandleWorldSoundEvent(string eventKey, Vector3 position, float intensity)
        {
            if (string.IsNullOrEmpty(eventKey)) return;
            float scale = Mathf.Clamp(intensity, 0.25f, 1.25f);
            switch (eventKey)
            {
                case "foot_jump":
                    _audio.PlayAt(_audio.FirstAvailable("sfx_cloth", "foot_grass"), AudioBus.Effects, position, 0.55f * scale, 0.07f, 22f, 0.12f);
                    break;
                case "foot_land":
                    _audio.PlayAt(_audio.FirstAvailable("foot_gravel", "foot_stone", "foot_grass"), AudioBus.Effects, position, 0.78f * scale, 0.06f, 26f, 0.1f);
                    break;
                case "buggy_mount":
                case "buggy_dismount":
                    _audio.PlayAt(_audio.FirstAvailable("sfx_metal_click", "sfx_hatch_slide"), AudioBus.Effects, position, 0.72f * scale, 0.04f, 28f, 0.15f);
                    break;
                case "buggy_impact":
                    _audio.PlayAt(_audio.FirstAvailable("sfx_metal_creak", "sfx_metal_click"), AudioBus.Effects, position, 0.8f * scale, 0.08f, 36f, 0.18f);
                    break;
                case "dive_land":
                    _audio.PlayAt(_audio.FirstAvailable("sfx_cloth", "foot_gravel"), AudioBus.Effects, position, 0.75f * scale, 0.05f, 32f, 0.3f);
                    break;
                case "drone_scan":
                    _audio.PlayAt(_audio.FirstAvailable("sfx_terminal_boot", "ui_open"), AudioBus.Effects, position, 0.78f * scale, 0.02f, 40f, 0.35f);
                    break;
                case "cave_enter":
                case "cave_exit":
                    _audio.PlayAt(_audio.FirstAvailable("sfx_hatch_slide", "foot_stone"), AudioBus.Effects, position, 0.75f * scale, 0.04f, 30f, 0.25f);
                    break;
            }
        }

        private void HandleWorldDiscoveryToast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            _ui.Toast(message, 3.2f);
            _audio.Play(_audio.FirstAvailable("ui_open", "ui_confirm"), AudioBus.Interface, 0.72f, 0.02f, 0.2f);
        }

        private void OnDestroy()
        {
            if (_explorer != null) _explorer.RegionReady -= HandleRegionReady;
            RegionHost.OnMapSound -= HandleMapSound;
            RegionHost.OnWorldSoundEvent -= HandleWorldSoundEvent;
            RegionHost.OnWorldDiscoveryToast -= HandleWorldDiscoveryToast;
            Time.timeScale = 1f;
            RegionHost.InputBlocked = false;
            RegionHost.EscapeReturnsToMap = true;
            RegionHost.MouseLook = false;
            RegionHost.InsideCave = false;
            RegionHost.CurrentDungeonName = null;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
