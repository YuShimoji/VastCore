using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    public sealed class RegionPropStudioWindow : EditorWindow
    {
        RegionPropStudioSession session;
        RegionPropStudioPreview preview;
        Action undo;
        string[] undoPaths;
        string undoLabel, message, search = "";
        Vector2 listScroll, editScroll;
        bool backlit, far, baked, stale, error, focusSearch, rendered;
        int lod, mode, variant, tab;
        static readonly string[] Tabs = { "形", "変形", "散布" };
        static readonly string[] Modes = { "1本", "群れ", "斜面" };
        static readonly string[] Levels = { "LOD0", "LOD1", "LOD2" };
        static GUILayoutOption Row => GUILayout.Height(25);

        [MenuItem("Vastcore/Region Map/Prop Studio")]
        public static void Open() => GetWindow<RegionPropStudioWindow>("Prop Studio").Show();

        void OnEnable()
        {
            minSize = new Vector2(980, 540);
            focusSearch = true;
            saveChangesMessage = "レシピ・散布に未保存の編集があります。";
            Try(Reload);
        }

        void OnDisable()
        {
            preview?.Dispose();
            preview = null;
            rendered = false;
        }

        void Reload()
        {
            string id = session?.Selected.Id;
            int biome = session?.BiomeIndex ?? 0;
            var next = new RegionPropStudioSession();
            var item = next.Items.Find(i => i.Id == id);
            if (item != null) next.Select(item, Math.Min(biome, next.BiomeIds.Length - 1));
            session = next;
            lod = Mathf.Clamp(lod, 0, (session.Recipe?.Lods.Count ?? 1) - 1);
            variant = Mathf.Clamp(variant, 0, (session.Recipe?.Variants ?? 1) - 1);
            stale = true;
            hasUnsavedChanges = false;
        }

        void Tell(string text, bool failed = false)
        {
            message = text;
            error = failed;
            Repaint();
        }

        void Try(Action action)
        {
            try { action(); }
            catch (ExitGUIException) { throw; }
            catch (Exception ex) { Tell(ex.Message, true); }
        }

        public override void SaveChanges()
        {
            if (session?.Dirty == true)
            {
                var paths = new[] { session.Shape, session.Scatter }.Where(d => d?.Dirty == true)
                    .Select(d => d.Path).ToArray();
                undo = session.Save();
                undoPaths = paths;
                undoLabel = session.Selected.Id + " / " + session.Profile.Id;
                foreach (var path in paths) AssetDatabase.ImportAsset(path);
                Tell("保存しました。散布は次回の読込で反映されます。");
            }
            base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            session?.Discard();
            stale = true;
            base.DiscardChanges();
        }

        void Restore()
        {
            if (session.Dirty) { DiscardChanges(); Tell("未保存の変更を取り消しました。"); return; }
            session.CheckCatalog();
            undo();
            undo = null;
            foreach (var path in undoPaths) AssetDatabase.ImportAsset(path);
            Reload();
            Tell("保存前の JSON に戻しました。焼き済みモデルを戻すには再度焼いてください。");
        }

        async void Bake()
        {
            try
            {
                Tell("Blender で生成・読戻し中…");
                await RegionPropStudioBake.Run(session);
                if (this) { stale = true; Tell("3段の LOD を取り込み、実行時の登録表を更新しました。"); }
            }
            catch (Exception ex) { if (this) Tell(ex.Message, true); else Debug.LogException(ex); }
        }

        void OnGUI()
        {
            if (session == null)
            {
                EditorGUILayout.HelpBox(message ?? "読込失敗", MessageType.Error);
                if (GUILayout.Button("再読込", Row)) Try(Reload);
                return;
            }
            using (new EditorGUI.DisabledScope(RegionPropStudioBake.Busy))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(246)))
                        Library();
                    using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                        Center();
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(332)))
                    {
                        float old = EditorGUIUtility.labelWidth;
                        try { EditorGUIUtility.labelWidth = 110; Inspector(); }
                        finally { EditorGUIUtility.labelWidth = old; }
                    }
                }
                hasUnsavedChanges = session.Dirty;
                Footer();
            }
        }

        void Library()
        {
            GUILayout.Label("種類   " + session.Items.Count, EditorStyles.boldLabel);
            GUI.SetNextControlName("PropSearch");
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, Row);
            if (focusSearch) { EditorGUI.FocusTextInControl("PropSearch"); focusSearch = false; }
            using var scroll = new EditorGUILayout.ScrollViewScope(listScroll);
            listScroll = scroll.scrollPosition;
            var style = new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleLeft };
            foreach (var item in session.Items)
            {
                string name = $"{item.Label}  {item.Id}";
                if (($"{item.Status} {name} {item.Prop?.Id}").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool active = session.Selected == item;
                string line = item.Path == null ? item.Label : item.Id;
                var content = new GUIContent($"[{item.Status}]  {line}", name);
                if (GUILayout.Toggle(active, content, style, Row, GUILayout.Width(216)) && !active)
                {
                    Try(() =>
                    {
                        session.Select(item, session.BiomeIndex);
                        lod = variant = 0;
                        editScroll = default;
                        stale = true;
                        GUI.FocusControl(null);
                        Tell("");
                    });
                    GUIUtility.ExitGUI();
                }
            }
        }

        void Center()
        {
            GUILayout.Label(session.Selected.Label, EditorStyles.boldLabel);
            GUILayout.Label(session.Selected.Id, EditorStyles.miniLabel);
            var recipe = session.Recipe;
            if (recipe == null)
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.HelpBox(session.Selected.Status == "旧式" ? "旧式は閲覧専用です。編集・焼きはできません。" :
                    "編集用レシピがありません。", MessageType.Info);
                GUILayout.FlexibleSpace();
                return;
            }
            EditorGUI.BeginChangeCheck();
            mode = GUILayout.Toolbar(mode, Modes, Row);
            using (new EditorGUILayout.HorizontalScope())
            {
                lod = GUILayout.Toolbar(lod, Levels.Take(Math.Min(3, recipe.Lods.Count)).ToArray(), Row);
                backlit = GUILayout.Toggle(backlit, "逆光", EditorStyles.miniButton, Row);
                far = GUILayout.Toggle(far, "30 m先", EditorStyles.miniButton, Row);
                if (recipe.Family != "grass") baked = GUILayout.Toggle(baked, "焼いた形", EditorStyles.miniButton, Row);
            }
            variant = GUILayout.Toolbar(variant, Enumerable.Range(1, recipe.Variants).Select(n => "変種 " + n).ToArray(), Row);
            if (EditorGUI.EndChangeCheck()) stale = true;
            var rect = GUILayoutUtility.GetRect(100, 100, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint)
            {
                if (stale)
                {
                    stale = false;
                    rendered = false;
                    Try(() =>
                    {
                        preview ??= new RegionPropStudioPreview();
                        preview.Render(session, lod, mode, backlit, far, variant, baked);
                        rendered = true;
                    });
                }
                if (rendered && preview?.Image) GUI.DrawTexture(rect, preview.Image, ScaleMode.ScaleToFit);
            }
            GUILayout.Label(rendered ? preview.Statistics : "", EditorStyles.boldLabel);
            GUILayout.Label(recipe.Family == "grass" ? "生成メッシュ  ·  草は2段 LOD" :
                baked ? "焼いたモデル  ·  焼くまで編集は反映されません" : "編集中の簡易骨格  ·  寸法は m", EditorStyles.miniLabel);
        }

        void Inspector()
        {
            int nextTab = GUILayout.Toolbar(tab, Tabs, Row);
            if (nextTab != tab) { tab = nextTab; editScroll = default; GUI.FocusControl(null); }
            using var scroll = new EditorGUILayout.ScrollViewScope(editScroll);
            editScroll = scroll.scrollPosition;
            if (!session.Selected.Editable) { GUILayout.Label("閲覧専用"); return; }
            if (tab == 2) { Scatter(); return; }
            if (session.Recipe == null) { GUILayout.Label("レシピなし"); return; }
            if (tab == 0) Shape(); else Deform();
        }

        static string Label(string key) => key switch
        {
            "heightM" => "高さ (m)", "trunkRadiusM" => "幹の半径 (m)", "crownBaseM" => "樹冠の下端 (m)",
            "crownWidthM" => "樹冠の幅 (m)", "branchAngleDeg" => "枝の角度 (°)", "branchDensity" => "枝の密度",
            "upTropism" => "上向きの強さ", "leafSizeM" => "葉の大きさ (m)", "leafAmount" => "葉の数",
            "deadRatio" => "枯れ率", "stems" => "茎の数", "trim" => "刈り込み", "spreadM" => "広がり (m)",
            "tillers" => "分げつ数", "bladeWidthM" => "葉幅 (m)", "panicleRatio" => "穂の割合",
            "dryRatio" => "乾燥率", "lean" => "傾き", "bend" => "曲げ", "wind" => "風", "sag" => "垂れ",
            "taper" => "先細り", "twist" => "ねじり", "noise" => "凹凸", "groundFit" => "接地", "wear" => "摩耗",
            _ => key
        };

        void Edit(string group, string key, object value)
        {
            Try(() => { session.SetShape(group, key, value); stale = true; Tell(""); });
        }

        void Shape()
        {
            var recipe = session.Recipe;
            GUILayout.Label("数値は Enter で反映   ·   範囲は最小 / 最大", EditorStyles.miniLabel);
            if (recipe.CrownShape != null)
            {
                var shapes = RegionPropRecipe.CrownShapes.ToArray();
                var next = EditorGUILayout.Popup("樹冠", Array.IndexOf(shapes, recipe.CrownShape), shapes, Row);
                if (next >= 0 && shapes[next] != recipe.CrownShape) Edit("params", "crownShape", shapes[next]);
            }
            foreach (var pair in recipe.ParameterRanges)
            {
                var (min, max) = pair.Value;
                bool range = session.IsRange("params", pair.Key);
                using var line = new EditorGUILayout.HorizontalScope();
                GUILayout.Label(new GUIContent(Label(pair.Key), pair.Key), GUILayout.Width(110), Row);
                EditorGUI.BeginChangeCheck();
                double a = EditorGUILayout.DelayedDoubleField(min, Row);
                double b = range ? EditorGUILayout.DelayedDoubleField(max, Row) : a;
                if (EditorGUI.EndChangeCheck())
                    Edit("params", pair.Key, range ? (object)new[] { a, b } : a);
            }
        }

        static double Amount(double current, double min, double max)
        {
            using var line = new EditorGUILayout.HorizontalScope();
            EditorGUI.BeginChangeCheck();
            float next = GUILayout.HorizontalSlider((float)current, (float)min, (float)max, Row);
            bool changed = EditorGUI.EndChangeCheck();
            GUILayout.Label(current.ToString("0.###"), GUILayout.Width(46), Row);
            if (!changed) return current;
            return Math.Min(max, Math.Max(min, Math.Round(next, 3)));
        }

        void Deform()
        {
            GUILayout.Label("スライダーの右端が種類ごとの上限です。", EditorStyles.miniLabel);
            foreach (var key in RegionPropRecipe.DeformationOrder)
            {
                double limit = session.Catalog.DeformLimit(session.Selected.Prop.DeformClass, key);
                if (limit == 0) continue;
                session.Recipe.DeformationRanges.TryGetValue(key, out var pair);
                bool range = session.IsRange("deform", key);
                GUILayout.Label($"{Label(key)}  ·  {key}    上限 {limit:0.###}" + (range ? "    最小 / 最大" : ""));
                double a = Amount(pair.Min, 0, limit);
                double b = range ? Amount(pair.Max, 0, limit) : a;
                if (a > b) { if (a != pair.Min) b = a; else a = b; }
                if (a != pair.Min || b != pair.Max)
                    Edit("deform", key, range ? (object)new[] { a, b } : a);
            }
        }

        void Scatter()
        {
            int index = EditorGUILayout.Popup("バイオーム", session.BiomeIndex, session.BiomeIds, Row);
            if (index != session.BiomeIndex) Try(() => session.Select(session.Selected, index));
            var layer = session.Layer;
            if (layer == null) { GUILayout.Label("この種類に対応する層がありません。"); return; }
            GUILayout.Label("層全体の密度  ·  " + layer.Id, EditorStyles.boldLabel);
            var density = Amount(layer.Density, 0, 1);
            if (density != layer.Density) Try(() => { session.SetDensity(density); Tell(""); });
            GUILayout.Space(8);
            GUILayout.Label("種の混合比  ·  相対的な重み", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(layer.Mix.Count == 0 ? "既定の選択です。重みを入れると指定した種だけを使います。" :
                "0 は散布しません。草の3レシピは同じ種として扱います。", MessageType.Info);
            foreach (var prop in session.Candidates())
            {
                using var line = new EditorGUILayout.HorizontalScope();
                GUILayout.Label(new GUIContent(prop.NameJa, prop.Id), GUILayout.Width(188), Row);
                double previous = layer.Mix.Find(m => m.CatalogId == prop.Id).Weight;
                double next = EditorGUILayout.DelayedDoubleField(previous, Row);
                if (next != previous) Try(() => { session.SetWeight(prop.Id, next); Tell(""); });
            }
            if (layer.Mix.Count > 0 && GUILayout.Button("混合指定を外し、既定の選択に戻す", Row)) Try(session.ClearMix);
        }

        void Footer()
        {
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, error ? MessageType.Error : MessageType.Info);
            if (session.Recipe != null)
                GUILayout.Label(session.Recipe.Family == "grass" ? "草は画面内で生成します。モデルへの割り当ては未定です。" :
                    session.CanBake ? "" : "レシピとカタログの変種の数が違うため焼けません。", EditorStyles.miniLabel);
            using var line = new EditorGUILayout.HorizontalScope(EditorStyles.helpBox);
            using (new EditorGUI.DisabledScope(session.Dirty))
                if (GUILayout.Button("再読込", Row)) Try(() => { Reload(); Tell(""); });
            using (new EditorGUI.DisabledScope(!session.Dirty && undo == null))
                if (GUILayout.Button(session.Dirty ? "編集を元に戻す" : "保存前に戻す  " + undoLabel, Row)) Try(Restore);
            GUILayout.FlexibleSpace();
            GUILayout.Label(session.Dirty ? "未保存" : "", Row);
            using (new EditorGUI.DisabledScope(!session.Dirty))
                if (GUILayout.Button("JSON を保存", Row, GUILayout.Width(120))) Try(SaveChanges);
            using (new EditorGUI.DisabledScope(session.Dirty || !session.CanBake))
                if (GUILayout.Button(RegionPropStudioBake.Busy ? "生成中…" : $"変種を{session.Recipe?.Variants ?? 8}個焼く",
                    Row, GUILayout.Width(140))) Bake();
        }

        // -executeMethod Vastcore.RegionMap.Editor.RegionPropStudioWindow.ExportPreview
        // -propStudioPng <file.png> [-propRecipe <id>] [-propLod 0..2] [-propMode 0..2] [-propBaked]
        public static void ExportPreview()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string key, string fallback)
            {
                int i = Array.IndexOf(args, key);
                return i >= 0 && i + 1 < args.Length ? args[i+1] : fallback;
            }
            string path = Arg("-propStudioPng", "");
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("-propStudioPng <file.png>");
            var state = new RegionPropStudioSession();
            state.Select(state.Items.Single(i => i.Id == Arg("-propRecipe", "meadow_round_broadleaf") && i.Path != null));
            using var view = new RegionPropStudioPreview();
            view.Render(state, int.Parse(Arg("-propLod", "0")), int.Parse(Arg("-propMode", "0")),
                args.Contains("-propBacklit"), args.Contains("-prop30m"), int.Parse(Arg("-propVariant", "0")),
                args.Contains("-propBaked"));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllBytes(path, view.Image.EncodeToPNG());
            Debug.Log(view.Statistics + "  " + path);
        }
    }
}
