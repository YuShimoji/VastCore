using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Vastcore.Voyage
{
    /// <summary>画面全体の暗転（時間が止まっていても進む）。</summary>
    public sealed class ScreenFader
    {
        private readonly Image _image;
        private float _from, _to, _time, _length;
        private Action _done;

        public ScreenFader(Transform canvas)
        {
            _image = VoyageUi.Panel(canvas, "Fader", Color.black);
            VoyageUi.Stretch(_image.rectTransform);
            _image.raycastTarget = false;
        }

        public float Alpha { get { return _image.color.a; } }
        public bool Busy { get { return _done != null || _time < _length; } }

        public void Set(float alpha)
        {
            _from = _to = alpha;
            _time = _length = 0f;
            _done = null;
            _image.color = new Color(0f, 0f, 0f, alpha);
            _image.enabled = alpha > 0.001f;
        }

        public void FadeTo(float alpha, float seconds, Action done = null)
        {
            _from = _image.color.a;
            _to = alpha;
            _time = 0f;
            _length = Mathf.Max(0.001f, seconds);
            _done = done;
            _image.enabled = true;
        }

        public void Tick(float dt)
        {
            if (_time < _length)
            {
                _time += dt;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_time / _length));
                _image.color = new Color(0f, 0f, 0f, Mathf.Lerp(_from, _to, t));
                if (_time >= _length)
                {
                    _image.enabled = _to > 0.001f;
                    Action done = _done;
                    _done = null;
                    if (done != null) done();
                }
            }
        }
    }

    /// <summary>
    /// 画面類（タイトル・一時停止・設定・確認・会話・船内の案内）。中身の操作は VoyageFlow が決め、ここは並べて描く。
    /// </summary>
    public sealed class VoyageScreens
    {
        private readonly Transform _root;
        public Canvas Hud { get; private set; }
        public Canvas Talk { get; private set; }
        public Canvas Menus { get; private set; }
        public Canvas Top { get; private set; }
        public ScreenFader Fader { get; private set; }

        // 船内の案内
        private Image _reticle;
        private RectTransform _promptRow;
        private VoyageUi.KeyCap _promptKey;
        private Image _promptIcon;
        private Text _prompt;
        private string _promptIconId;
        private bool _promptPadButton;
        private bool _hudOn;
        private Text _room;
        private Image _roomIcon;
        private float _roomAlpha;
        private float _lastRoomAlpha = -1f;
        private Text _toast;
        private float _toastUntil;
        private float _lastToastAlpha = -1f;
        private RectTransform _hints;
        private string _hintsSignature;

        // 会話
        private RectTransform _talkBox;
        private Image _talkBadge;
        private string _talkBadgeId;
        private Text _talkSpeaker;
        private Text _talkText;
        private Text _talkMore;
        private RectTransform _choiceRoot;
        private UiMenu _choicePoolMenu;
        public UiMenu Choices { get; private set; }

        // タイトル
        private RectTransform _title;
        private Text _titleWord;
        private Text _titlePress;
        private RectTransform _titleMenuRoot;
        private Text _titleInfo;
        public UiMenu TitleMenu { get; private set; }

        // 一時停止・設定・確認
        private RectTransform _pause;
        private Text _pauseHeading;
        private RectTransform _pauseMenuRoot;
        public UiMenu PauseMenu { get; private set; }
        private RectTransform _settings;
        private RectTransform _settingsMenuRoot;
        private Text _settingsHint;
        public UiMenu SettingsMenu { get; private set; }
        private RectTransform _confirm;
        private Text _confirmText;
        private RectTransform _confirmMenuRoot;
        public UiMenu ConfirmMenu { get; private set; }

        // 地図の上
        private RectTransform _shipMarker;
        private RectTransform _leaveButton;
        private Text _leaveLabel;
        private Image _leaveBack;
        private bool _leaveHovered;

        public VoyageScreens(Transform root)
        {
            _root = root;
            Hud = VoyageUi.CreateCanvas(root, "Voyage HUD", 60);
            Talk = VoyageUi.CreateCanvas(root, "Voyage Talk", 70);
            Menus = VoyageUi.CreateCanvas(root, "Voyage Menus", 80);
            Top = VoyageUi.CreateCanvas(root, "Voyage Fader", 100);
            Fader = new ScreenFader(Top.transform);
            BuildHud();
            BuildTalk();
            BuildTitle();
            BuildPause();
            BuildSettings();
            BuildConfirm();
            ShowTitle(false);
            ShowPause(false);
            ShowSettings(false);
            ShowConfirm(false);
            ShowTalk(false);
            ShowShipHud(false);
        }

        // ---- 船内の案内 ----

        private void BuildHud()
        {
            Transform t = Hud.transform;
            _reticle = VoyageUi.Panel(t, "Reticle", new Color(1f, 1f, 1f, 0.75f));
            VoyageUi.Place(_reticle.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(5f, 5f));
            // 調べる時の案内：［キー］［行動の印］ 行動　対象（画面の中央の少し下に横一列）
            _promptRow = VoyageUi.Rect(t, "Prompt");
            VoyageUi.Place(_promptRow, new Vector2(0.5f, 0.5f), new Vector2(0f, -62f), new Vector2(10f, 44f));
            _promptKey = VoyageUi.Key(_promptRow, "E", 40f, VoyageUi.TextColor);
            _promptKey.Back.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.6f);
            _promptIcon = VoyageUi.Icon(_promptRow, "Icon", "inspect", VoyageUi.AccentColor);
            _promptIcon.rectTransform.sizeDelta = new Vector2(34f, 34f);
            _promptIcon.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.6f);
            _prompt = VoyageUi.Label(_promptRow, "Text", "", 26, VoyageUi.TextColor, TextAnchor.MiddleLeft);
            _prompt.horizontalOverflow = HorizontalWrapMode.Overflow;
            _prompt.rectTransform.sizeDelta = new Vector2(10f, 44f);
            var shadow = _prompt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            _promptRow.gameObject.SetActive(false);

            _roomIcon = VoyageUi.Icon(t, "Room Icon", null, VoyageUi.AccentColor);
            VoyageUi.Place(_roomIcon.rectTransform, new Vector2(0f, 1f), new Vector2(46f, -42f), new Vector2(38f, 38f));
            _roomIcon.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.6f);
            _room = VoyageUi.Label(t, "Room", "", 30, VoyageUi.TextColor, TextAnchor.UpperLeft, VoyageUi.Body);
            VoyageUi.Place(_room.rectTransform, new Vector2(0f, 1f), new Vector2(96f, -40f), new Vector2(600f, 50f));
            _room.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.7f);
            _toast = VoyageUi.Label(t, "Toast", "", 24, VoyageUi.AccentColor, TextAnchor.UpperCenter);
            VoyageUi.Place(_toast.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -60f), new Vector2(1200f, 60f));
            _toast.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            _hints = VoyageUi.Rect(t, "Hints");
            VoyageUi.Place(_hints, new Vector2(0f, 0f), new Vector2(40f, 30f), new Vector2(1400f, 34f));
        }

        public void ShowShipHud(bool on)
        {
            _hudOn = on;
            _reticle.enabled = on;
            _promptRow.gameObject.SetActive(on && !string.IsNullOrEmpty(_prompt.text));
            _room.enabled = on;
            _roomIcon.enabled = on && _roomIcon.sprite != null;
            _hints.gameObject.SetActive(on);
        }

        public void SetPrompt(string text)
        {
            SetPrompt(null, null, text);
        }

        /// <summary>調べる時の案内。key はキーの名前（「E」、パッドなら「X」）、icon は行動の印の名前。</summary>
        public void SetPrompt(string key, string icon, string text, bool padButton = false)
        {
            bool on = !string.IsNullOrEmpty(text);
            _reticle.color = on ? VoyageUi.AccentColor : new Color(1f, 1f, 1f, 0.55f);
            _reticle.rectTransform.sizeDelta = on ? new Vector2(9f, 9f) : new Vector2(5f, 5f);
            if (!on)
            {
                _prompt.text = "";
                _promptRow.gameObject.SetActive(false);
                return;
            }
            if (_prompt.text == text && _promptKey.Label.text == (key ?? "") && _promptIconId == (icon ?? "") && _promptPadButton == padButton && _promptRow.gameObject.activeSelf == _hudOn) return;
            _promptIconId = icon ?? "";
            _promptPadButton = padButton;
            _promptRow.gameObject.SetActive(_hudOn);
            bool hasKey = !string.IsNullOrEmpty(key);
            _promptKey.Rect.gameObject.SetActive(hasKey);
            if (hasKey) _promptKey.Set(key, padButton);
            _promptIcon.sprite = VoyageUi.Art(icon);
            _promptIcon.enabled = _promptIcon.sprite != null;
            _prompt.text = text;
            _prompt.font.RequestCharactersInTexture(text, _prompt.fontSize);
            float textWidth = _prompt.preferredWidth;
            _prompt.rectTransform.sizeDelta = new Vector2(textWidth, 44f);
            var items = new List<RectTransform>();
            var widths = new List<float>();
            var gaps = new List<float>();
            if (hasKey) { items.Add(_promptKey.Rect); widths.Add(_promptKey.Width); gaps.Add(14f); }
            if (_promptIcon.enabled) { items.Add(_promptIcon.rectTransform); widths.Add(34f); gaps.Add(10f); }
            items.Add(_prompt.rectTransform);
            widths.Add(textWidth);
            VoyageUi.LayoutRow(_promptRow, items, widths, gaps, true);
        }

        /// <summary>画面の左下の操作の一覧。（キー, 何をするか）の組を並べる。pad ならパッドのボタンの形。</summary>
        public void SetHints(IList<KeyValuePair<string, string>> pairs, bool pad)
        {
            var sig = new System.Text.StringBuilder(pad ? "p" : "k");
            foreach (KeyValuePair<string, string> p in pairs) sig.Append('|').Append(p.Key).Append(':').Append(p.Value);
            if (sig.ToString() == _hintsSignature) return;
            _hintsSignature = sig.ToString();
            for (int i = _hints.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(_hints.GetChild(i).gameObject);
            var color = new Color(1f, 1f, 1f, 0.72f);
            var items = new List<RectTransform>();
            var widths = new List<float>();
            var gaps = new List<float>();
            foreach (KeyValuePair<string, string> p in pairs)
            {
                bool round = pad && p.Key.Length == 1;
                VoyageUi.KeyCap key = VoyageUi.Key(_hints, p.Key, 30f, color, round);
                items.Add(key.Rect);
                widths.Add(key.Width);
                gaps.Add(9f);
                Text label = VoyageUi.Label(_hints, "Hint", p.Value, 19, color, TextAnchor.MiddleLeft);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.7f);
                float w = label.preferredWidth;
                label.rectTransform.sizeDelta = new Vector2(w, 34f);
                items.Add(label.rectTransform);
                widths.Add(w);
                gaps.Add(28f);
            }
            VoyageUi.LayoutRow(_hints, items, widths, gaps, false);
        }

        public void ShowRoom(string name, string icon)
        {
            _room.text = name;
            _roomIcon.sprite = VoyageUi.Art(icon);
            _roomIcon.enabled = _hudOn && _roomIcon.sprite != null;
            _room.rectTransform.anchoredPosition = new Vector2(_roomIcon.sprite != null ? 96f : 48f, -40f);
            _roomAlpha = 3.2f;
        }

        public void Toast(string text, float seconds = 3f)
        {
            _toast.text = text;
            _toastUntil = Time.unscaledTime + seconds;
        }

        public void Tick(float dt)
        {
            Fader.Tick(dt);
            _roomAlpha = Mathf.Max(0f, _roomAlpha - dt);
            float roomAlpha = Mathf.Clamp01(_roomAlpha);
            if (Mathf.Abs(roomAlpha - _lastRoomAlpha) > 0.002f)
            {
                _lastRoomAlpha = roomAlpha;
                _room.color = new Color(1f, 1f, 1f, roomAlpha * 0.9f);
                Color accent = VoyageUi.AccentColor;
                _roomIcon.color = new Color(accent.r, accent.g, accent.b, roomAlpha);
            }
            float toast = Mathf.Clamp01((_toastUntil - Time.unscaledTime) / 0.5f);
            if (Mathf.Abs(toast - _lastToastAlpha) > 0.002f)
            {
                _lastToastAlpha = toast;
                _toast.color = new Color(VoyageUi.AccentColor.r, VoyageUi.AccentColor.g, VoyageUi.AccentColor.b, toast);
            }
        }

        // ---- 会話 ----

        private void BuildTalk()
        {
            Transform t = Talk.transform;
            _talkBox = VoyageUi.Rect(t, "Talk Box");
            VoyageUi.Place(_talkBox, new Vector2(0.5f, 0f), new Vector2(0f, 56f), new Vector2(1240f, 230f));
            Image back = VoyageUi.Panel(_talkBox, "Back", VoyageUi.PanelColor);
            VoyageUi.Stretch(back.rectTransform);
            VoyageUi.Frame(_talkBox, VoyageUi.LineColor);
            Image accent = VoyageUi.Panel(_talkBox, "Accent", VoyageUi.AccentColor);
            VoyageUi.Place(accent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(6f, 230f));
            _talkBadge = VoyageUi.Icon(_talkBox, "Badge", null, Color.white);
            VoyageUi.Place(_talkBadge.rectTransform, new Vector2(0f, 0.5f), new Vector2(34f, 0f), new Vector2(150f, 150f));
            _talkSpeaker = VoyageUi.Label(_talkBox, "Speaker", "", 24, VoyageUi.AccentColor, TextAnchor.UpperLeft);
            VoyageUi.Place(_talkSpeaker.rectTransform, new Vector2(0f, 1f), new Vector2(40f, -22f), new Vector2(800f, 36f));
            _talkText = VoyageUi.Label(_talkBox, "Text", "", 30, VoyageUi.TextColor, TextAnchor.UpperLeft);
            VoyageUi.Place(_talkText.rectTransform, new Vector2(0f, 1f), new Vector2(40f, -66f), new Vector2(1160f, 150f));
            _talkText.lineSpacing = 1.15f;
            _talkMore = VoyageUi.Label(_talkBox, "More", "▼", 22, VoyageUi.AccentColor, TextAnchor.LowerRight);
            VoyageUi.Place(_talkMore.rectTransform, new Vector2(1f, 0f), new Vector2(-28f, 18f), new Vector2(60f, 30f));

            _choiceRoot = VoyageUi.Rect(t, "Choices");
            Image cb = VoyageUi.Panel(_choiceRoot, "Back", VoyageUi.PanelColor);
            VoyageUi.Stretch(cb.rectTransform, -10f);
            VoyageUi.Frame(_choiceRoot, VoyageUi.LineColor);
        }

        public void ShowTalk(bool on)
        {
            _talkBox.gameObject.SetActive(on);
            if (!on) _choiceRoot.gameObject.SetActive(false);
        }

        /// <summary>会話の箱の文。badge は話し相手の顔の画像の名前（台本の id）。</summary>
        public void SetTalk(string speaker, string visibleText, bool showMore, string badge = null)
        {
            if (badge != _talkBadgeId)
            {
                _talkBadgeId = badge;
                _talkBadge.sprite = VoyageUi.Art(string.IsNullOrEmpty(badge) ? null : "badge_" + badge);
                _talkBadge.enabled = _talkBadge.sprite != null;
                float x = _talkBadge.enabled ? 212f : 40f;
                _talkSpeaker.rectTransform.anchoredPosition = new Vector2(x, -22f);
                _talkText.rectTransform.anchoredPosition = new Vector2(x, -66f);
                _talkText.rectTransform.sizeDelta = new Vector2(1200f - x, 150f);
            }
            _talkSpeaker.text = speaker;
            _talkText.text = visibleText;
            _talkMore.enabled = showMore && Mathf.Repeat(Time.unscaledTime, 0.9f) < 0.6f;
        }

        /// <summary>選択肢を並べ直す（会話の箱の右上に出す）。行オブジェクトを再利用する。</summary>
        public UiMenu SetChoices(IList<string> labels, Action<int> choose)
        {
            if (labels == null || labels.Count == 0)
            {
                _choiceRoot.gameObject.SetActive(false);
                Choices = null;
                return null;
            }
            const float width = 560f;
            float height = labels.Count * UiMenu.RowHeight;
            VoyageUi.Place(_choiceRoot, new Vector2(0.5f, 0f), new Vector2(620f - width * 0.5f - 20f, 56f + 230f + 24f), new Vector2(width, height));
            _choiceRoot.pivot = new Vector2(0.5f, 0f);
            if (_choicePoolMenu == null) _choicePoolMenu = new UiMenu(_choiceRoot, width);
            _choicePoolMenu.SetPooledButtons(labels, choose);
            _choiceRoot.gameObject.SetActive(true);
            Choices = _choicePoolMenu;
            return _choicePoolMenu;
        }

        public void HideChoices()
        {
            _choiceRoot.gameObject.SetActive(false);
            Choices = null;
        }

        // ---- タイトル ----

        private void BuildTitle()
        {
            _title = VoyageUi.Rect(Menus.transform, "Title");
            VoyageUi.Stretch(_title);
            // 左側を少し暗くして文字を読みやすく
            Image shade = VoyageUi.FadePanel(_title, "Shade", new Color(0.02f, 0.03f, 0.05f, 0.62f));
            VoyageUi.Place(shade.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(1100f, 1080f));
            _titleWord = VoyageUi.Label(_title, "Word", "VASTCORE", 112, VoyageUi.TextColor, TextAnchor.UpperLeft, VoyageUi.Display);
            VoyageUi.Place(_titleWord.rectTransform, new Vector2(0f, 1f), new Vector2(110f, -170f), new Vector2(900f, 160f));
            _titleWord.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.45f);
            Image rule = VoyageUi.Panel(_title, "Rule", VoyageUi.AccentColor);
            VoyageUi.Place(rule.rectTransform, new Vector2(0f, 1f), new Vector2(116f, -318f), new Vector2(120f, 4f));
            // ロゴの画像（コンテナの刷り込みの文字と隅金具）があれば文字の代わりに出す
            Image logo = VoyageUi.Icon(_title, "Logo", "logo", VoyageUi.TextColor);
            if (logo.sprite != null)
            {
                const float height = 214f;
                float width = height * logo.sprite.rect.width / logo.sprite.rect.height;
                VoyageUi.Place(logo.rectTransform, new Vector2(0f, 1f), new Vector2(92f, -112f), new Vector2(width, height));
                var logoShadow = logo.gameObject.AddComponent<Shadow>();
                logoShadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
                logoShadow.effectDistance = new Vector2(2f, -2f);
                _titleWord.enabled = false;
                rule.rectTransform.anchoredPosition = new Vector2(116f, -356f);
            }
            _titlePress = VoyageUi.Label(_title, "Press", "", 24, new Color(1f, 1f, 1f, 0.8f), TextAnchor.MiddleLeft);
            VoyageUi.Place(_titlePress.rectTransform, new Vector2(0f, 0f), new Vector2(116f, 180f), new Vector2(800f, 40f));
            _titleMenuRoot = VoyageUi.Rect(_title, "Menu");
            VoyageUi.Place(_titleMenuRoot, new Vector2(0f, 0f), new Vector2(100f, 150f), new Vector2(520f, 4 * UiMenu.RowHeight));
            _titleMenuRoot.pivot = new Vector2(0f, 0f);
            _titleInfo = VoyageUi.Label(_title, "Info", "", 20, VoyageUi.MutedColor, TextAnchor.UpperLeft);
            VoyageUi.Place(_titleInfo.rectTransform, new Vector2(0f, 0f), new Vector2(124f, 112f), new Vector2(700f, 30f));
            Text foot = VoyageUi.Label(_title, "Foot", "↑↓ 選ぶ　Enter 決定　Esc 戻る", 18, new Color(1f, 1f, 1f, 0.5f), TextAnchor.LowerRight);
            VoyageUi.Place(foot.rectTransform, new Vector2(1f, 0f), new Vector2(-48f, 32f), new Vector2(700f, 30f));
        }

        public UiMenu BuildTitleMenu(bool canContinue, Action cont, Action fresh, Action settings, Action quit, string info)
        {
            ClearItems(_titleMenuRoot);
            var menu = new UiMenu(_titleMenuRoot, 520f);
            if (canContinue) menu.AddButton("つづきから", cont);
            menu.AddButton("はじめから", fresh);
            menu.AddButton("設定", settings);
            menu.AddButton("終了", quit);
            _titleMenuRoot.sizeDelta = new Vector2(520f, menu.Height);
            _titleInfo.text = info ?? "";
            TitleMenu = menu;
            return menu;
        }

        public void ShowTitle(bool on)
        {
            _title.gameObject.SetActive(on);
        }

        /// <summary>タイトルの段階（0 = 最初の「押してください」、1 = メニュー）。</summary>
        public void SetTitleStage(int stage, float alpha)
        {
            _titlePress.enabled = stage == 0;
            string press = VoyageInput.UsingGamepad ? "Ⓐ ボタンを押してください" : "キーを押してください";
            if (_titlePress.text != press)
            {
                _titlePress.font.RequestCharactersInTexture(press, _titlePress.fontSize);
                _titlePress.text = press;
            }
            _titlePress.color = new Color(1f, 1f, 1f, 0.45f + 0.35f * Mathf.Sin(Time.unscaledTime * 2.4f));
            _titleMenuRoot.gameObject.SetActive(stage == 1);
            _titleInfo.enabled = stage == 1;
            CanvasGroup g = _title.GetComponent<CanvasGroup>();
            if (g == null) g = _title.gameObject.AddComponent<CanvasGroup>();
            g.alpha = alpha;
        }

        // ---- 一時停止 ----

        private RectTransform Modal(string name, float width, out Text heading)
        {
            RectTransform root = VoyageUi.Rect(Menus.transform, name);
            VoyageUi.Stretch(root);
            Image dim = VoyageUi.Panel(root, "Dim", new Color(0f, 0f, 0f, 0.5f));
            VoyageUi.Stretch(dim.rectTransform);
            heading = VoyageUi.Label(root, "Heading", "", 44, VoyageUi.TextColor, TextAnchor.UpperLeft, VoyageUi.Display);
            VoyageUi.Place(heading.rectTransform, new Vector2(0.5f, 1f), new Vector2(-width * 0.5f + 20f, -120f), new Vector2(width, 70f));
            heading.rectTransform.pivot = new Vector2(0f, 1f);
            return root;
        }

        private void BuildPause()
        {
            _pause = Modal("Pause", 560f, out _pauseHeading);
            _pauseHeading.text = "一時停止";
            _pauseMenuRoot = VoyageUi.Rect(_pause, "Menu");
            Image back = VoyageUi.Panel(_pauseMenuRoot, "Back", VoyageUi.PanelColor);
            VoyageUi.Stretch(back.rectTransform, -16f);
            VoyageUi.Frame(_pauseMenuRoot, VoyageUi.LineColor);
        }

        public UiMenu BuildPauseMenu(IList<KeyValuePair<string, Action>> items)
        {
            ClearItems(_pauseMenuRoot);
            var menu = new UiMenu(_pauseMenuRoot, 560f);
            foreach (KeyValuePair<string, Action> item in items) menu.AddButton(item.Key, item.Value);
            VoyageUi.Place(_pauseMenuRoot, new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(560f, menu.Height));
            _pauseMenuRoot.pivot = new Vector2(0.5f, 0.5f);
            _pauseHeading.rectTransform.anchoredPosition = new Vector2(-280f, -(540f - menu.Height * 0.5f - 110f));
            PauseMenu = menu;
            return menu;
        }

        public void ShowPause(bool on)
        {
            _pause.gameObject.SetActive(on);
        }

        // ---- 設定 ----

        private void BuildSettings()
        {
            Text heading;
            _settings = Modal("Settings", 900f, out heading);
            heading.text = "設定";
            heading.rectTransform.anchoredPosition = new Vector2(-450f, -18f);
            _settingsMenuRoot = VoyageUi.Rect(_settings, "Menu");
            Image back = VoyageUi.Panel(_settingsMenuRoot, "Back", VoyageUi.PanelColor);
            VoyageUi.Stretch(back.rectTransform, -16f);
            VoyageUi.Frame(_settingsMenuRoot, VoyageUi.LineColor);
            _settingsHint = VoyageUi.Label(_settings, "Hint", "", 20, VoyageUi.MutedColor, TextAnchor.UpperCenter);
            VoyageUi.Place(_settingsHint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 40f), new Vector2(1100f, 34f));
        }

        public UiMenu NewSettingsMenu()
        {
            ClearItems(_settingsMenuRoot);
            SettingsMenu = new UiMenu(_settingsMenuRoot, 900f);
            return SettingsMenu;
        }

        public void LayoutSettings()
        {
            VoyageUi.Place(_settingsMenuRoot, new Vector2(0.5f, 0.5f), new Vector2(0f, -10f), new Vector2(900f, SettingsMenu.Height));
            _settingsMenuRoot.pivot = new Vector2(0.5f, 0.5f);
        }

        public void SetSettingsHint(string text)
        {
            _settingsHint.text = text ?? "";
        }

        public void ShowSettings(bool on)
        {
            _settings.gameObject.SetActive(on);
        }

        // ---- 確認 ----

        private void BuildConfirm()
        {
            Text heading;
            _confirm = Modal("Confirm", 720f, out heading);
            heading.text = "";
            RectTransform box = VoyageUi.Rect(_confirm, "Box");
            VoyageUi.Place(box, new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(720f, 140f));
            Image back = VoyageUi.Panel(box, "Back", VoyageUi.PanelColor);
            VoyageUi.Stretch(back.rectTransform);
            VoyageUi.Frame(box, VoyageUi.LineColor);
            _confirmText = VoyageUi.Label(box, "Text", "", 26, VoyageUi.TextColor, TextAnchor.MiddleCenter);
            VoyageUi.Stretch(_confirmText.rectTransform, 24f);
            _confirmMenuRoot = VoyageUi.Rect(_confirm, "Menu");
            VoyageUi.Place(_confirmMenuRoot, new Vector2(0.5f, 0.5f), new Vector2(0f, -90f), new Vector2(360f, 2 * UiMenu.RowHeight));
        }

        public UiMenu BuildConfirm(string message, string yes, Action onYes, string no, Action onNo)
        {
            ClearItems(_confirmMenuRoot);
            _confirmText.text = message;
            var menu = new UiMenu(_confirmMenuRoot, 360f);
            menu.AddButton(no, onNo);
            menu.AddButton(yes, onYes);
            ConfirmMenu = menu;
            return menu;
        }

        public void ShowConfirm(bool on)
        {
            _confirm.gameObject.SetActive(on);
        }

        private static void ClearItems(RectTransform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                Transform c = root.GetChild(i);
                if (c.name.StartsWith("Item ")) UnityEngine.Object.Destroy(c.gameObject);
            }
        }

        // ---- 地図の上（船の印と「船内へ戻る」） ----

        /// <summary>地図の表示範囲の子に船の印を作る（地図と一緒に動く）。</summary>
        public void AttachMapOverlay(RectTransform mapView, Canvas overlayCanvas)
        {
            if (_shipMarker != null || mapView == null) return;
            _shipMarker = VoyageUi.Rect(mapView, "Voyage Ship Marker");
            _shipMarker.anchorMin = _shipMarker.anchorMax = new Vector2(0.5f, 0.5f);
            _shipMarker.sizeDelta = new Vector2(44f, 44f);
            Image ship = VoyageUi.Icon(_shipMarker, "Ship", "airship", VoyageUi.AccentColor);
            if (ship.sprite != null)
            {
                VoyageUi.Place(ship.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40f, 40f));
                var edge = ship.gameObject.AddComponent<Outline>();
                edge.effectColor = new Color(0f, 0f, 0f, 0.75f);
                edge.effectDistance = new Vector2(1.5f, -1.5f);
            }
            else
            {
                Image halo = VoyageUi.Panel(_shipMarker, "Halo", new Color(0f, 0f, 0f, 0.35f));
                VoyageUi.Place(halo.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(34f, 34f));
                halo.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                Image body = VoyageUi.Panel(_shipMarker, "Body", VoyageUi.AccentColor);
                VoyageUi.Place(body.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(20f, 20f));
                body.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                Image core = VoyageUi.Panel(_shipMarker, "Core", new Color32(40, 28, 8, 255));
                VoyageUi.Place(core.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(7f, 7f));
            }
            Text label = VoyageUi.Label(_shipMarker, "Label", "飛空艇", 18, VoyageUi.TextColor, TextAnchor.MiddleLeft);
            VoyageUi.Place(label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(26f, 0f), new Vector2(120f, 26f));
            label.rectTransform.pivot = new Vector2(0f, 0.5f);
            label.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            _leaveButton = VoyageUi.Rect(overlayCanvas.transform, "Leave Terminal");
            VoyageUi.Place(_leaveButton, new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(250f, 48f));
            _leaveBack = VoyageUi.Panel(_leaveButton, "Back", VoyageUi.PanelColor);
            VoyageUi.Stretch(_leaveBack.rectTransform);
            _leaveBack.raycastTarget = true;
            VoyageUi.Frame(_leaveButton, VoyageUi.LineColor);
            _leaveLabel = VoyageUi.Label(_leaveButton, "Label", "", 21, VoyageUi.TextColor, TextAnchor.MiddleCenter);
            VoyageUi.Stretch(_leaveLabel.rectTransform);
        }

        public void SetShipMarker(bool visible, Vector2 localPosition, float pulse)
        {
            if (_shipMarker == null) return;
            _shipMarker.gameObject.SetActive(visible);
            if (!visible) return;
            _shipMarker.SetAsLastSibling();
            _shipMarker.anchoredPosition = localPosition;
            float s = 1f + 0.08f * Mathf.Sin(pulse * 3f);
            _shipMarker.localScale = new Vector3(s, s, 1f);
        }

        /// <summary>「船内へ戻る」の札。クリックされたら true。</summary>
        public bool TickLeaveButton(bool visible, Action<UiSound> onSound = null)
        {
            if (_leaveButton == null) return false;
            _leaveButton.gameObject.SetActive(visible);
            if (!visible)
            {
                _leaveHovered = false;
                return false;
            }
            _leaveLabel.text = (VoyageInput.UsingGamepad ? "[Select]" : "[Tab]") + "  船内へ戻る";
            bool hover = RectTransformUtility.RectangleContainsScreenPoint(_leaveButton, VoyageUi.PointerScreen, null);
            if (hover && !_leaveHovered && onSound != null) onSound(UiSound.Move);
            _leaveHovered = hover;
            _leaveBack.color = hover ? new Color(0.25f, 0.2f, 0.12f, 0.9f) : VoyageUi.PanelColor;
            _leaveLabel.color = hover ? VoyageUi.AccentColor : VoyageUi.TextColor;
            if (hover && VoyageUi.Clicked)
            {
                if (onSound != null) onSound(UiSound.Confirm);
                return true;
            }
            return false;
        }
    }
}
