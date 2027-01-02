using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Vastcore.RegionMap.Characters;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>共通の体と部品から、キャラクターを組み立てて保存する画面。</summary>
    public sealed class CharacterStudioWindow : EditorWindow
    {
        private CharacterStudioSession _session;
        private CharacterStudioPreview _preview;
        private bool _stale, _failed, _naming, _focusName;
        private string _message, _newId = "", _newLabel = "", _selected;
        private Vector2 _listScroll, _editScroll;
        private int _tab, _motion, _view;
        private float _yaw = -28f, _pitch = 6f, _distance = 3.9f, _focus = 0.82f;
        private double _lastDraw;
        private Texture2D _reference;
        private string _referencePath;

        private static readonly string[] Tabs = { "部品", "色", "体型" };
        private static readonly string[] Motions = { "立つ", "歩く", "走る", "しゃがむ" };
        private static readonly string[] Views = { "斜め", "前", "横", "後ろ", "顔" };
        private static readonly float[] Speeds = { 0f, 1.35f, 7.5f, 0f };
        // 明るい背景の上に書くので、編集画面の配色によらず暗い字にする
        private static GUIStyle _hint;
        private static GUIStyle Hint { get { return _hint ?? (_hint = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = new Color(0.16f, 0.18f, 0.22f) }, hover = { textColor = new Color(0.16f, 0.18f, 0.22f) } }); } }
        private static GUILayoutOption Row { get { return GUILayout.Height(24f); } }

        [MenuItem("Vastcore/Region Map/Character Studio")]
        public static void Open() { GetWindow<CharacterStudioWindow>("Character Studio").Show(); }

        private void OnEnable()
        {
            minSize = new Vector2(940f, 560f);
            saveChangesMessage = "キャラクターに未保存の変更があります。";
            Try(() => { _session = new CharacterStudioSession(); if (_selected != null && _session.Library.Recipes.ContainsKey(_selected)) _session.Select(_selected); Changed(); });
            EditorApplication.update += Animate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= Animate;
            _preview?.Dispose();
            _preview = null;
            if (_reference != null) DestroyImmediate(_reference);
            _referencePath = null;
        }

        private void Animate() { if (_preview != null) Repaint(); }

        private void Changed()
        {
            _stale = true;
            _selected = _session.IsNew ? _selected : _session.Current?.id;
            hasUnsavedChanges = _session.Dirty;
        }

        private void Tell(string text, bool failed = false) { _message = text; _failed = failed; Repaint(); }

        private void Try(Action action)
        {
            try { action(); }
            catch (ExitGUIException) { throw; }
            catch (Exception ex) { Tell(ex.Message, true); }
        }

        public override void SaveChanges()
        {
            string path = _session.Save();
            AssetDatabase.ImportAsset(path);
            Changed();
            Tell(path + " に保存しました。");
            base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            _session.Discard();
            Changed();
            base.DiscardChanges();
        }

        /// <summary>別のキャラクターへ移る前に、未保存の変更をどうするか聞く。</summary>
        private bool Leave()
        {
            if (!_session.Dirty) return true;
            int answer = EditorUtility.DisplayDialogComplex("未保存の変更", _session.Current.label + " の変更を保存しますか。", "保存", "やめる", "破棄");
            if (answer == 1) return false;
            if (answer == 0) SaveChanges(); else DiscardChanges();
            return true;
        }

        private void OnGUI()
        {
            if (_session?.Current == null)
            {
                EditorGUILayout.HelpBox(_message ?? "キャラクターがありません。", MessageType.Error);
                if (GUILayout.Button("再読込", Row)) Try(() => { _session = new CharacterStudioSession(); Changed(); });
                return;
            }
            if (Event.current.type == EventType.MouseUp) _session.EndGroup();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(190f))) List();
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true))) Center();
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(330f))) Inspector();
            }
            Footer();
        }

        private void List()
        {
            GUILayout.Label("キャラクター", EditorStyles.boldLabel);
            using (var scroll = new EditorGUILayout.ScrollViewScope(_listScroll))
            {
                _listScroll = scroll.scrollPosition;
                foreach (var recipe in _session.Library.Recipes.Values.ToArray())
                {
                    bool on = !_session.IsNew && recipe.id == _session.Current.id;
                    string text = on ? _session.Current.label + (_session.Dirty ? " *" : "") : recipe.label;
                    if (GUILayout.Toggle(on, text, "Button", GUILayout.Height(30f)) && !on)
                        Try(() => { if (Leave()) { _session.Select(recipe.id); Changed(); } });
                }
                if (_session.IsNew) GUILayout.Toggle(true, _session.Current.label + " *", "Button", GUILayout.Height(30f));
            }
            if (!_naming)
            {
                if (GUILayout.Button("複製して新規", Row))
                {
                    _naming = _focusName = true;
                    _newId = _session.Current.id + "_2";
                    _newLabel = _session.Current.label + " 2";
                }
                return;
            }
            GUILayout.Label("表示名");
            GUI.SetNextControlName("name");
            _newLabel = EditorGUILayout.TextField(_newLabel);
            GUILayout.Label("id（ファイル名）");
            _newId = EditorGUILayout.TextField(_newId);
            if (_focusName) { EditorGUI.FocusTextInControl("name"); _focusName = false; }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("作る", Row)) Try(() => { _session.Duplicate(_newId, _newLabel); _naming = false; Changed(); Tell("保存するとファイルができます。"); });
                if (GUILayout.Button("やめる", Row)) _naming = false;
            }
        }

        private void Center()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                _motion = GUILayout.Toolbar(_motion, Motions, EditorStyles.toolbarButton);
                GUILayout.FlexibleSpace();
                int view = GUILayout.Toolbar(_view, Views, EditorStyles.toolbarButton);
                if (view != _view) { _view = view; Aim(); }
                if (GUILayout.Button("設定画", EditorStyles.toolbarButton)) Try(PickReference);
                using (new EditorGUI.DisabledScope(_reference == null))
                    if (GUILayout.Button("×", EditorStyles.toolbarButton)) { DestroyImmediate(_reference); _reference = null; _referencePath = null; }
            }
            var rect = GUILayoutUtility.GetRect(200f, 4000f, 200f, 4000f);
            var side = Rect.zero;
            if (_reference != null)
            {
                side = new Rect(rect.xMax - rect.width * 0.5f, rect.y, rect.width * 0.5f, rect.height);
                rect.width -= side.width;
            }
            Handle(rect);
            if (Event.current.type != EventType.Repaint) return;
            Render(rect);
            if (_reference != null) GUI.DrawTexture(side, _reference, ScaleMode.ScaleToFit);
        }

        private void PickReference()
        {
            string path = EditorUtility.OpenFilePanel("見比べる設定画", _referencePath == null ? "" : Path.GetDirectoryName(_referencePath), "png,jpg,jpeg");
            if (path.Length == 0) return;
            var image = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
            if (!image.LoadImage(File.ReadAllBytes(path))) { DestroyImmediate(image); throw new IOException(path + " を画像として読めません。"); }
            if (_reference != null) DestroyImmediate(_reference);
            _reference = image;
            _referencePath = path;
        }

        private void Aim()
        {
            bool face = _view == 4;
            _yaw = _view == 0 ? -28f : _view == 2 ? 90f : _view == 3 ? 180f : 0f;
            _pitch = _view == 0 ? 6f : 2f;
            _distance = face ? 1.05f : 3.9f;
            _focus = face ? 1.42f : 0.82f;
        }

        private void Handle(Rect rect)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when rect.Contains(e.mousePosition): GUIUtility.hotControl = id; e.Use(); break;
                case EventType.MouseUp when GUIUtility.hotControl == id: GUIUtility.hotControl = 0; e.Use(); break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if (e.button == 0) { _yaw += e.delta.x * 0.5f; _pitch = Mathf.Clamp(_pitch + e.delta.y * 0.4f, -20f, 70f); }
                    else _focus = Mathf.Clamp(_focus + e.delta.y * 0.0012f * _distance, 0f, 1.8f);
                    e.Use();
                    break;
                case EventType.ScrollWheel when rect.Contains(e.mousePosition):
                    _distance = Mathf.Clamp(_distance * (1f + e.delta.y * 0.04f), 0.6f, 8f);
                    e.Use();
                    break;
            }
        }

        private void Render(Rect rect)
        {
            if (rect.width < 8f || rect.height < 8f) return;
            if (_stale)
            {
                _stale = false;
                Try(() => { _preview = _preview ?? new CharacterStudioPreview(); _preview.Show(_session.Library, _session.Current); });
            }
            if (_preview?.Rig == null) return;
            double now = EditorApplication.timeSinceStartup;
            _preview.Advance(Mathf.Clamp((float)(now - _lastDraw), 0f, 0.05f), Speeds[_motion], true, _motion == 3);
            _lastDraw = now;
            GUI.DrawTexture(rect, _preview.Draw(rect, _yaw, _pitch, _distance, _focus), ScaleMode.StretchToFill, false);
            GUI.Label(new Rect(rect.x + 8f, rect.yMax - 22f, rect.width, 20f),
                string.Format("左ドラッグ 回す・右ドラッグ 上下・ホイール 寄る　三角形 {0:N0}・揺れる関節 {1}", _preview.Rig.TriangleCount, _preview.Rig.SwayBoneCount), Hint);
        }

        private void Inspector()
        {
            _tab = GUILayout.Toolbar(_tab, Tabs, Row);
            float label = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 104f;
            try
            {
                using (var scroll = new EditorGUILayout.ScrollViewScope(_editScroll))
                {
                    _editScroll = scroll.scrollPosition;
                    if (_tab == 0) Parts(); else if (_tab == 1) Colors(); else Body();
                }
            }
            finally { EditorGUIUtility.labelWidth = label; }
        }

        private void Edit(Action<CharacterRecipe> change, object group = null) { Try(() => { if (_session.Edit(change, group)) Changed(); }); }

        private void Parts()
        {
            var recipe = _session.Current;
            Text("表示名", recipe.label, v => Edit(r => r.label = v, "label"));
            for (int i = 0; i < CharacterLibrary.Slots.Length; i++)
            {
                string slot = CharacterLibrary.Slots[i];
                var choices = _session.Library.Parts.Values.Where(p => p.slot == slot).ToArray();
                recipe.parts.TryGetValue(slot, out var use);
                string[] names = new[] { "なし" }.Concat(choices.Select(p => p.label)).ToArray();
                int now = use == null ? 0 : Array.FindIndex(choices, p => p.id == use.part) + 1;
                EditorGUILayout.Space(4f);
                int next = EditorGUILayout.Popup(CharacterLibrary.SlotLabels[i], now, names);
                if (next != now)
                    Edit(r =>
                    {
                        // 色の上書きは前の部品の色の名前なので、部品と一緒に外す
                        foreach (string key in r.colors.Keys.Where(k => k.StartsWith(slot + ".", StringComparison.Ordinal)).ToArray()) r.colors.Remove(key);
                        if (next == 0) r.parts.Remove(slot);
                        else r.parts[slot] = new CharacterPartUse { part = choices[next - 1].id };
                    });
                if (use == null || next != now) continue;
                Slide("　幅", use.width, 0.8f, 1.3f, v => Edit(r => r.parts[slot].width = v, slot + ".width"));
                Slide("　丈", use.length, 0.7f, 1.3f, v => Edit(r => r.parts[slot].length = v, slot + ".length"));
            }
        }

        private void Colors()
        {
            foreach (var (slot, _, part) in Resolved())
            {
                EditorGUILayout.Space(4f);
                GUILayout.Label(slot == "body" ? "体" : part.label, EditorStyles.boldLabel);
                foreach (var color in part.colors)
                {
                    string key = slot + "." + color.key;
                    var now = CharacterLibrary.ColorOf(_session.Current, slot, part, color.key);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var next = EditorGUILayout.ColorField(new GUIContent(color.label), now, true, false, false);
                        if (next != now) Edit(r => r.colors[key] = CharacterColors.Write(next), key);
                        using (new EditorGUI.DisabledScope(!_session.Current.colors.ContainsKey(key)))
                            if (GUILayout.Button("既定", GUILayout.Width(44f))) Edit(r => r.colors.Remove(key));
                    }
                }
            }
        }

        private IEnumerable<(string, CharacterPartUse, CharacterPart)> Resolved()
        {
            try { return _session.Library.Resolve(_session.Current).ToArray(); }
            catch (Exception ex) { Tell(ex.Message, true); return Array.Empty<(string, CharacterPartUse, CharacterPart)>(); }
        }

        private void Body()
        {
            var body = _session.Current.body;
            Slide("身長 m", body.height, 1.2f, 2.0f, v => Edit(r => r.body.height = v, "height"));
            Slide("頭の大きさ", body.head, 0.85f, 1.25f, v => Edit(r => r.body.head = v, "head"));
            Slide("脚の長さ", body.legs, 0.9f, 1.15f, v => Edit(r => r.body.legs = v, "legs"));
            Slide("肩幅", body.shoulders, 0.85f, 1.25f, v => Edit(r => r.body.shoulders = v, "shoulders"));
            Slide("手足の太さ", body.limbs, 0.8f, 1.3f, v => Edit(r => r.body.limbs = v, "limbs"));
            EditorGUILayout.Space(6f);
            if (GUILayout.Button("標準の体型に戻す", Row)) Edit(r => r.body = new CharacterBody());
        }

        private static void Slide(string label, float value, float min, float max, Action<float> set)
        {
            EditorGUI.BeginChangeCheck();
            float next = EditorGUILayout.Slider(label, value, min, max);
            if (EditorGUI.EndChangeCheck()) set(Mathf.Round(next * 100f) / 100f);
        }

        private static void Text(string label, string value, Action<string> set)
        {
            EditorGUI.BeginChangeCheck();
            string next = EditorGUILayout.TextField(label, value);
            if (EditorGUI.EndChangeCheck()) set(next);
        }

        private void Footer()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                using (new EditorGUI.DisabledScope(!_session.CanUndo))
                    if (GUILayout.Button("元に戻す", Row, GUILayout.Width(86f))) { GUI.FocusControl(null); _session.Undo(); Changed(); }
                using (new EditorGUI.DisabledScope(!_session.Dirty))
                {
                    if (GUILayout.Button("変更を破棄", Row, GUILayout.Width(96f))) Try(() => { GUI.FocusControl(null); DiscardChanges(); Tell("保存した内容に戻しました。"); });
                    if (GUILayout.Button("保存", Row, GUILayout.Width(86f))) Try(SaveChanges);
                }
                var style = new GUIStyle(EditorStyles.label) { wordWrap = true };
                if (_failed) style.normal.textColor = new Color(0.85f, 0.25f, 0.2f);
                GUILayout.Label(_message ?? "", style, GUILayout.ExpandWidth(true));
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button("徒歩で試す", Row, GUILayout.Width(110f)))
                        Try(() => { if (_session.Dirty) SaveChanges(); CharacterWalkTrial.Begin(_session.Current.id); GUIUtility.ExitGUI(); });
            }
        }
    }
}
