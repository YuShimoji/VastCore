using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Vastcore.Voyage
{
    /// <summary>
    /// タイトル・メニュー・会話の画面部品。色と字は地図の画面（RegionExplorer）とそろえる
    /// （半透明の暗い面・橙の強調・Yu Gothic UI）。寸法は高さ 1080 を基準にした Canvas の単位。
    /// </summary>
    public static class VoyageUi
    {
        public static readonly Color PanelColor = new Color(10f / 255f, 13f / 255f, 18f / 255f, 0.78f);
        public static readonly Color PanelSoft = new Color(10f / 255f, 13f / 255f, 18f / 255f, 0.56f);
        public static readonly Color LineColor = new Color(1f, 1f, 1f, 0.18f);
        public static readonly Color TextColor = new Color32(240, 238, 232, 255);
        public static readonly Color MutedColor = new Color32(176, 184, 192, 255);
        public static readonly Color AccentColor = new Color32(232, 170, 70, 255);
        public static readonly Color AccentText = new Color32(40, 28, 8, 255);
        public static readonly Color FocusFill = new Color(232f / 255f, 170f / 255f, 70f / 255f, 0.16f);

        private static Font _body;
        private static Font _display;

        public static Font Body
        {
            get
            {
                if (_body == null) _body = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS Gothic", "Arial" }, 28);
                return _body;
            }
        }

        /// <summary>見出しと数字の書体（幅のそろった字）。</summary>
        public static Font Display
        {
            get
            {
                if (_display == null) _display = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Segoe UI Light", "Segoe UI", "Arial" }, 64);
                return _display;
            }
        }

        public static Canvas CreateCanvas(Transform parent, string name, int order)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            return canvas;
        }

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static Image Panel(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Sprite _fadeRight;

        /// <summary>左が濃く右へ向かって消える帯（タイトルの文字の下に敷く）。</summary>
        public static Image FadePanel(Transform parent, string name, Color color)
        {
            if (_fadeRight == null)
            {
                var tex = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Voyage Fade" };
                for (int x = 0; x < 256; x++)
                {
                    float t = x / 255f;
                    float a = 1f - t * t * (3f - 2f * t);
                    tex.SetPixel(x, 0, new Color(1f, 1f, 1f, a));
                }
                tex.Apply();
                _fadeRight = Sprite.Create(tex, new Rect(0, 0, 256, 1), new Vector2(0.5f, 0.5f));
            }
            Image image = Panel(parent, name, color);
            image.sprite = _fadeRight;
            return image;
        }

        private static readonly Dictionary<string, Sprite> Arts = new Dictionary<string, Sprite>();

        /// <summary>Resources/Voyage/UI の画像（線画は白で、Image の色で塗る）。無ければ null。</summary>
        public static Sprite Art(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Sprite s;
            if (!Arts.TryGetValue(name, out s))
            {
                s = Resources.Load<Sprite>("Voyage/UI/" + name);
                Arts[name] = s;
            }
            return s;
        }

        /// <summary>画像の印。画像が無ければ隠れたままになる。</summary>
        public static Image Icon(Transform parent, string name, string art, Color color)
        {
            Image image = Panel(parent, name, color);
            image.sprite = Art(art);
            image.preserveAspect = true;
            image.enabled = image.sprite != null;
            return image;
        }

        /// <summary>キーの形の札（E・Esc・Shift など）。パッドの面のボタンは丸。幅は字の長さで決まる。</summary>
        public sealed class KeyCap
        {
            public RectTransform Rect;
            public Image Back;
            public Text Label;
            public float Height;
            public float Width;

            public void Set(string label, bool round)
            {
                Sprite s = Art(round ? "padbutton" : "keycap");
                Back.sprite = s;
                Back.type = round || s == null ? Image.Type.Simple : Image.Type.Sliced;
                // 64 四方の画像を札の高さに合わせて縮める（縁と下の厚みが高さに比例する）
                Back.pixelsPerUnitMultiplier = s != null ? s.rect.height / Height : 1f;
                Back.enabled = s != null;
                bool latin = true;
                foreach (char c in label) if (c > 0x7f) { latin = false; break; }
                Label.font = latin ? Display : Body;
                int size = Mathf.RoundToInt(Height * (latin ? 0.5f : 0.44f));
                Label.fontSize = size;
                Label.text = s != null ? label : "[" + label + "]";
                Label.font.RequestCharactersInTexture(Label.text, size);
                float textWidth = Label.preferredWidth;
                Width = s == null ? textWidth : round ? Height : Mathf.Max(Height, textWidth + Height * 0.62f);
                Rect.sizeDelta = new Vector2(Width, Height);
            }
        }

        public static KeyCap Key(Transform parent, string label, float height, Color color, bool round = false)
        {
            var cap = new KeyCap { Height = height };
            cap.Rect = Rect(parent, "Key");
            cap.Back = Panel(cap.Rect, "Back", color);
            Stretch(cap.Back.rectTransform);
            cap.Label = Label(cap.Rect, "Label", "", 16, color, TextAnchor.MiddleCenter);
            Stretch(cap.Label.rectTransform);
            // 下の縁が厚いので、字は少し上へ
            cap.Label.rectTransform.offsetMin = new Vector2(0f, height * 0.12f);
            cap.Label.horizontalOverflow = HorizontalWrapMode.Overflow;
            cap.Set(label, round);
            return cap;
        }

        /// <summary>左から右へ並べる（子は左端・縦中央を基準に置く）。並べた幅を返す。</summary>
        public static float LayoutRow(RectTransform row, IList<RectTransform> items, IList<float> widths, IList<float> gaps, bool center)
        {
            float total = 0f;
            for (int i = 0; i < items.Count; i++) total += widths[i] + (i < gaps.Count ? gaps[i] : 0f);
            float x = center ? -total * 0.5f : 0f;
            Vector2 anchor = center ? new Vector2(0.5f, 0.5f) : new Vector2(0f, 0.5f);
            for (int i = 0; i < items.Count; i++)
            {
                RectTransform r = items[i];
                r.anchorMin = r.anchorMax = anchor;
                r.pivot = new Vector2(0f, 0.5f);
                r.anchoredPosition = new Vector2(x, 0f);
                x += widths[i] + (i < gaps.Count ? gaps[i] : 0f);
            }
            return total;
        }

        public static Text Label(Transform parent, string name, string text, int size, Color color, TextAnchor anchor, Font font = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font != null ? font : Body;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = anchor;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            // OS のフォントから作る字形は、最初の描画の前に用意しておく（無いと最初の数秒、文字が出ないことがある）
            if (!string.IsNullOrEmpty(text)) t.font.RequestCharactersInTexture(text, size);
            return t;
        }

        public static void Stretch(RectTransform rect, float inset = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }

        /// <summary>anchor（0〜1）を基準に、pivot と同じ点へ位置と大きさを置く。</summary>
        public static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        /// <summary>細い枠線（上下左右の 1 単位の線）。</summary>
        public static void Frame(RectTransform rect, Color color)
        {
            Edge(rect, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -1f), Vector2.zero, color);
            Edge(rect, "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 1f), color);
            Edge(rect, "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(1f, 0f), color);
            Edge(rect, "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-1f, 0f), Vector2.zero, color);
        }

        private static void Edge(RectTransform parent, string name, Vector2 min, Vector2 max, Vector2 offMin, Vector2 offMax, Color color)
        {
            Image image = Panel(parent, name, color);
            RectTransform r = image.rectTransform;
            r.anchorMin = min;
            r.anchorMax = max;
            r.offsetMin = offMin;
            r.offsetMax = offMax;
        }

        /// <summary>マウスの位置（Canvas の画面座標）。</summary>
        public static Vector2 PointerScreen
        {
            get
            {
                Mouse m = Mouse.current;
                return m != null ? m.position.ReadValue() : new Vector2(-9999f, -9999f);
            }
        }

        public static bool PointerMoved
        {
            get
            {
                Mouse m = Mouse.current;
                return m != null && m.delta.ReadValue().sqrMagnitude > 0.5f;
            }
        }

        public static bool Clicked
        {
            get
            {
                Mouse m = Mouse.current;
                return m != null && m.leftButton.wasPressedThisFrame;
            }
        }

        public static bool Held
        {
            get
            {
                Mouse m = Mouse.current;
                return m != null && m.leftButton.isPressed;
            }
        }
    }

    /// <summary>メニューの 1 行（決定する行・左右で値を変える行）。</summary>
    public sealed class UiMenuItem
    {
        public RectTransform Rect;
        public Image Back;
        public Image Marker;
        public Text Label;
        public Text Value;
        public RectTransform Bar;
        public Image BarFill;
        public Action Submit;
        /// <summary>左右の操作（-1 / +1）。null なら左右では変わらない。</summary>
        public Action<int> Adjust;
        /// <summary>棒の位置（0〜1）で値を決める（音量などの棒の行）。</summary>
        public Action<float> SetFraction;
        public Func<float> Fraction;
        public Func<string> ValueText;
        public string Hint;
    }

    /// <summary>
    /// 上下で選び、決定・左右で値を変えるメニュー。EventSystem の選択は使わず、自分で焦点を持つ
    /// （地図の画面が EventSystem の選択を毎フレーム外すため）。マウスは行に重ねると焦点が移り、クリックで決定する。
    /// </summary>
    public sealed class UiMenu
    {
        public const float RowHeight = 54f;

        private readonly RectTransform _root;
        private readonly float _width;
        private readonly List<UiMenuItem> _items = new List<UiMenuItem>();
        private readonly List<UiMenuItem> _pool = new List<UiMenuItem>();
        private int _focus;
        private UiMenuItem _dragging;

        /// <summary>焦点が移った・決定した・値を変えた時（音を鳴らす側が受ける）。</summary>
        public event Action<UiSound> Sound;

        public UiMenu(RectTransform root, float width)
        {
            _root = root;
            _width = width;
        }

        public RectTransform Root { get { return _root; } }
        public int Count { get { return _items.Count; } }
        public int Focus { get { return _focus; } set { SetFocus(value, false); } }
        public UiMenuItem FocusedItem { get { return _items.Count > 0 ? _items[_focus] : null; } }

        /// <summary>既存の行オブジェクトを再利用してボタン一覧を組み立て直す。</summary>
        public void SetPooledButtons(IList<string> labels, Action<int> onChoose)
        {
            _items.Clear();
            _dragging = null;
            _focus = 0;
            int count = labels != null ? labels.Count : 0;
            for (int i = 0; i < count; i++)
            {
                UiMenuItem item;
                if (i < _pool.Count)
                {
                    item = _pool[i];
                    item.Rect.gameObject.SetActive(true);
                    VoyageUi.Place(item.Rect, new Vector2(0f, 1f), new Vector2(0f, -i * RowHeight), new Vector2(_width, RowHeight - 4f));
                    item.Label.text = labels[i];
                }
                else
                {
                    item = CreateRow(labels[i]);
                    _pool.Add(item);
                    continue;
                }
                _items.Add(item);
            }
            for (int i = 0; i < count; i++)
            {
                int index = i;
                _items[i].Submit = () => onChoose(index);
                _items[i].Hint = null;
            }
            for (int i = count; i < _pool.Count; i++)
                _pool[i].Rect.gameObject.SetActive(false);
        }

        public UiMenuItem AddButton(string label, Action submit, string hint = null)
        {
            UiMenuItem item = CreateRow(label);
            item.Submit = submit;
            item.Hint = hint;
            return item;
        }

        public UiMenuItem AddChoice(string label, Func<string> value, Action<int> adjust, string hint = null)
        {
            UiMenuItem item = CreateRow(label);
            item.Adjust = adjust;
            item.ValueText = value;
            item.Submit = () => adjust(1);
            item.Hint = hint;
            item.Value = VoyageUi.Label(item.Rect, "Value", "", 22, VoyageUi.TextColor, TextAnchor.MiddleRight);
            VoyageUi.Place(item.Value.rectTransform, new Vector2(1f, 0.5f), new Vector2(-44f, 0f), new Vector2(300f, RowHeight));
            AddArrows(item);
            return item;
        }

        public UiMenuItem AddSlider(string label, Func<float> fraction, Action<float> set, Func<string> value, string hint = null)
        {
            UiMenuItem item = CreateRow(label);
            item.Fraction = fraction;
            item.SetFraction = set;
            item.ValueText = value;
            item.Adjust = d => set(Mathf.Clamp01(fraction() + d * 0.05f));
            item.Hint = hint;
            RectTransform bar = VoyageUi.Rect(item.Rect, "Bar");
            VoyageUi.Place(bar, new Vector2(1f, 0.5f), new Vector2(-110f, 0f), new Vector2(260f, 6f));
            Image track = VoyageUi.Panel(bar, "Track", new Color(1f, 1f, 1f, 0.18f));
            VoyageUi.Stretch(track.rectTransform);
            item.BarFill = VoyageUi.Panel(bar, "Fill", VoyageUi.AccentColor);
            RectTransform fill = item.BarFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0.5f, 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
            item.Bar = bar;
            item.Value = VoyageUi.Label(item.Rect, "Value", "", 20, VoyageUi.TextColor, TextAnchor.MiddleRight, VoyageUi.Display);
            VoyageUi.Place(item.Value.rectTransform, new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(80f, RowHeight));
            return item;
        }

        private UiMenuItem CreateRow(string label)
        {
            var item = new UiMenuItem();
            item.Rect = VoyageUi.Rect(_root, "Item " + label);
            VoyageUi.Place(item.Rect, new Vector2(0f, 1f), new Vector2(0f, -_items.Count * RowHeight), new Vector2(_width, RowHeight - 4f));
            item.Back = VoyageUi.Panel(item.Rect, "Back", Color.clear);
            VoyageUi.Stretch(item.Back.rectTransform);
            item.Marker = VoyageUi.Panel(item.Rect, "Marker", VoyageUi.AccentColor);
            VoyageUi.Place(item.Marker.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(4f, RowHeight - 18f));
            item.Label = VoyageUi.Label(item.Rect, "Label", label, 24, VoyageUi.TextColor, TextAnchor.MiddleLeft);
            VoyageUi.Place(item.Label.rectTransform, new Vector2(0f, 0.5f), new Vector2(24f, 0f), new Vector2(_width - 48f, RowHeight));
            _items.Add(item);
            return item;
        }

        private static void AddArrows(UiMenuItem item)
        {
            Text left = VoyageUi.Label(item.Rect, "Left", "‹", 30, VoyageUi.MutedColor, TextAnchor.MiddleCenter);
            VoyageUi.Place(left.rectTransform, new Vector2(1f, 0.5f), new Vector2(-350f, 2f), new Vector2(30f, RowHeight));
            Text right = VoyageUi.Label(item.Rect, "Right", "›", 30, VoyageUi.MutedColor, TextAnchor.MiddleCenter);
            VoyageUi.Place(right.rectTransform, new Vector2(1f, 0.5f), new Vector2(-14f, 2f), new Vector2(30f, RowHeight));
        }

        public float Height { get { return _items.Count * RowHeight; } }

        public void SetFocus(int index, bool sound)
        {
            if (_items.Count == 0) return;
            index = Mathf.Clamp(index, 0, _items.Count - 1);
            if (index != _focus && sound && Sound != null) Sound(UiSound.Move);
            _focus = index;
        }

        /// <summary>入力を読み、焦点と値を更新する。メニューが見えている間、毎フレーム呼ぶ。</summary>
        public void Tick(Canvas canvas)
        {
            if (_items.Count == 0) return;
            int v = VoyageInput.NavVertical;
            if (v != 0) SetFocus((_focus - v + _items.Count) % _items.Count, true);

            Camera eventCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 pointer = VoyageUi.PointerScreen;
            bool cursorFree = Cursor.lockState != CursorLockMode.Locked;
            int hovered = -1;
            if (cursorFree)
            {
                for (int i = 0; i < _items.Count; i++)
                    if (RectTransformUtility.RectangleContainsScreenPoint(_items[i].Rect, pointer, eventCamera)) hovered = i;
                if (hovered >= 0 && VoyageUi.PointerMoved) SetFocus(hovered, true);
            }

            UiMenuItem item = _items[_focus];
            int h = VoyageInput.NavHorizontal;
            if (h != 0 && item.Adjust != null)
            {
                item.Adjust(h);
                if (Sound != null) Sound(UiSound.Adjust);
            }

            if (cursorFree && VoyageUi.Clicked && hovered >= 0)
            {
                UiMenuItem clicked = _items[hovered];
                SetFocus(hovered, false);
                if (clicked.SetFraction != null && clicked.Bar != null)
                {
                    _dragging = clicked;
                }
                else if (clicked.Adjust != null && clicked.ValueText != null)
                {
                    Vector2 local;
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(clicked.Rect, pointer, eventCamera, out local);
                    // 値の行は、右半分のクリックで次・左半分で前へ
                    clicked.Adjust(local.x > clicked.Rect.rect.center.x ? 1 : -1);
                    if (Sound != null) Sound(UiSound.Adjust);
                }
                else if (clicked.Submit != null)
                {
                    if (Sound != null) Sound(UiSound.Confirm);
                    clicked.Submit();
                    return;
                }
            }
            if (_dragging != null)
            {
                if (!VoyageUi.Held)
                {
                    _dragging = null;
                    if (Sound != null) Sound(UiSound.Adjust);
                }
                else
                {
                    Vector2 local;
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(_dragging.Bar, pointer, eventCamera, out local);
                    Rect r = _dragging.Bar.rect;
                    _dragging.SetFraction(Mathf.Clamp01((local.x - r.xMin) / Mathf.Max(1f, r.width)));
                }
            }

            if (VoyageInput.Submit && item.Submit != null)
            {
                if (Sound != null) Sound(item.Adjust != null ? UiSound.Adjust : UiSound.Confirm);
                item.Submit();
            }
        }

        /// <summary>焦点の見た目と値の文字を描き直す。</summary>
        public void Refresh()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                UiMenuItem item = _items[i];
                bool focused = i == _focus;
                item.Back.color = focused ? VoyageUi.FocusFill : Color.clear;
                item.Marker.enabled = focused;
                item.Label.color = focused ? VoyageUi.AccentColor : VoyageUi.TextColor;
                if (item.Value != null && item.ValueText != null) item.Value.text = item.ValueText();
                if (item.BarFill != null && item.Fraction != null)
                    item.BarFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(item.Fraction()), 1f);
            }
        }
    }

    public enum UiSound
    {
        Move,
        Confirm,
        Back,
        Adjust,
        Open,
        Close,
    }
}
