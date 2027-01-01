using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using Vastcore.RegionMap.TerrainEditor;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// VTE-004 / VTE-005: 人間用 Scene ビュー編集UIと AI 向け JSON 往復を共通の TerrainEditSession で駆動する
    /// Planet Zoo / Cobra Engine スタイルの地形・地質・オブジェクト・植生・診断エディター。
    /// </summary>
    public sealed class RegionTerrainEditorWindow : EditorWindow
    {
        private enum ToolMode
        {
            Sculpt,
            GeologicalLedge,
            SoilDebris,
            ObjectPlace,
            VegetationBrush,
            ReverseLookup,
        }

        private enum HeatmapMode
        {
            None,
            Exposure,
            Soil,
            Debris,
            Wetness,
            Vegetation,
            Walkable,
        }

        private int _seed = 49;
        private double _focusEastM = 77312.0;
        private double _focusSouthM = 198400.0;
        private double _originEastM = 77312.0;
        private double _originSouthM = 198400.0;

        private ToolMode _toolMode = ToolMode.GeologicalLedge;
        private TerrainSculptMode _sculptMode = TerrainSculptMode.Raise;
        private HeatmapMode _heatmapMode = HeatmapMode.Exposure;

        private float _brushRadiusM = 14f;
        private float _brushMarginM = 4f;
        private float _deltaHeightM = 1.6f;
        private float _terraceStepM = 2.0f;
        private float _strikeDeg = 12f;
        private float _dipDeg = 8f;
        private float _soilDeltaM = -0.6f;
        private float _debrisDeltaM = 0.45f;
        private float _exposureBoost = 0.7f;
        private float _vegetationDensityMul = 0.25f;
        private string _catalogId = "rock_anchor_hero";
        private bool _lockPlacedEntity = true;
        private string _author = "human";

        private string _aiCommandJson = "";
        private string _statusMessage = "Seed 49 セッション未初期化。「セッション初期化」を押してください。";
        private Vector2 _scroll;

        private RegionData _region;
        private RegionTerrainEditWorldAdapter _world;
        private TerrainEditSession _session;
        private List<TerrainEditHeatmapCell> _cachedHeatmap = new List<TerrainEditHeatmapCell>();
        private List<TerrainEditDiagnosticIssue> _cachedIssues = new List<TerrainEditDiagnosticIssue>();
        private TerrainEditReverseLookupResult _lastLookup;

        [MenuItem("Vastcore/Region Map/Terrain & Geology Editor")]
        public static void OpenWindow()
        {
            var win = GetWindow<RegionTerrainEditorWindow>("VastCore Terrain Editor");
            win.minSize = new Vector2(420, 560);
            win.Show();
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
        }

        private void EnsureSession()
        {
            if (_session != null && _region != null && _region.Spec.Seed == _seed) return;
            var spec = new RegionSpec { Seed = _seed, NameStyle = RegionNameStyle.Systematic };
            _region = RegionGenerator.Generate(spec);
            _world = new RegionTerrainEditWorldAdapter(_region);
            _session = new TerrainEditSession(_world);
            RefreshDiagnostics();
            _statusMessage = "初期化完了: Seed " + _seed + " (" + _world.BaseWorldFingerprint + ")";
        }

        private void RefreshDiagnostics()
        {
            if (_session == null) return;
            var viewBounds = TerrainEditBounds.FromCircle(_focusEastM, _focusSouthM, 48.0);
            _cachedHeatmap = _heatmapMode == HeatmapMode.None
                ? new List<TerrainEditHeatmapCell>()
                : TerrainEditDiagnostics.BuildHeatmap(_session, viewBounds, 6.0);
            _cachedIssues = TerrainEditDiagnostics.InspectIssues(_session, viewBounds);
            SceneView.RepaintAll();
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.LabelField("VastCore 共通地形・地質・植生エディター (VTE-004/005)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(_statusMessage, MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                _seed = EditorGUILayout.IntField("World Seed", _seed);
                if (GUILayout.Button("セッション初期化", GUILayout.Width(130)))
                {
                    _session = null;
                    EnsureSession();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _focusEastM = EditorGUILayout.DoubleField("Focus East (m)", _focusEastM);
                _focusSouthM = EditorGUILayout.DoubleField("Focus South (m)", _focusSouthM);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("編集ツール（Scene ビューで Shift+クリック実行）", EditorStyles.boldLabel);
            _toolMode = (ToolMode)EditorGUILayout.EnumPopup("ツール", _toolMode);
            _author = EditorGUILayout.TextField("Author (human / ai)", _author);
            _brushRadiusM = EditorGUILayout.Slider("ブラシ半径 (m)", _brushRadiusM, 2f, 64f);
            _brushMarginM = EditorGUILayout.Slider("減衰マージン (m)", _brushMarginM, 0f, 16f);

            switch (_toolMode)
            {
                case ToolMode.Sculpt:
                    _sculptMode = (TerrainSculptMode)EditorGUILayout.EnumPopup("スカルプト種別", _sculptMode);
                    _deltaHeightM = EditorGUILayout.Slider("高さ変化 (m)", _deltaHeightM, -8f, 8f);
                    if (_sculptMode == TerrainSculptMode.Terrace)
                        _terraceStepM = EditorGUILayout.Slider("段丘ステップ (m)", _terraceStepM, 0.5f, 6f);
                    break;
                case ToolMode.GeologicalLedge:
                    _deltaHeightM = EditorGUILayout.Slider("岩棚高さ (m)", _deltaHeightM, 0.2f, 6f);
                    _strikeDeg = EditorGUILayout.Slider("地層走向 (deg)", _strikeDeg, -180f, 180f);
                    _dipDeg = EditorGUILayout.Slider("地層傾斜 (deg)", _dipDeg, -35f, 35f);
                    _exposureBoost = EditorGUILayout.Slider("露岩ブースト", _exposureBoost, 0f, 1f);
                    break;
                case ToolMode.SoilDebris:
                    _soilDeltaM = EditorGUILayout.Slider("表土変化 (m)", _soilDeltaM, -2f, 2f);
                    _debrisDeltaM = EditorGUILayout.Slider("岩屑変化 (m)", _debrisDeltaM, -2f, 3f);
                    break;
                case ToolMode.ObjectPlace:
                    _catalogId = EditorGUILayout.TextField("Catalog ID", _catalogId);
                    _lockPlacedEntity = EditorGUILayout.Toggle("配置時に固定 (Locked)", _lockPlacedEntity);
                    break;
                case ToolMode.VegetationBrush:
                    _vegetationDensityMul = EditorGUILayout.Slider("植生密度倍率", _vegetationDensityMul, 0f, 2f);
                    break;
            }

            if (GUILayout.Button("Focus 座標へ 1 命令を実行（仮適用→検査→確定）"))
            {
                EnsureSession();
                ExecuteToolAt(_focusEastM, _focusSouthM);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("履歴・部分取消・保存/再読込", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Undo")) { EnsureSession(); _session.Undo(); RefreshDiagnostics(); }
                if (GUILayout.Button("Redo")) { EnsureSession(); _session.Redo(); RefreshDiagnostics(); }
                if (GUILayout.Button("AIの植生変更のみ取消"))
                {
                    EnsureSession();
                    int n = _session.UndoByFilter(TerrainEditLayer.Vegetation, "ai", null);
                    _statusMessage = "AI 植生層を " + n + " 件取り消しました。Rev=" + _session.Revision;
                    RefreshDiagnostics();
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("JSON 保存...")) SaveDocumentDialog();
                if (GUILayout.Button("JSON 読込...")) LoadDocumentDialog();
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("AI 向け JSON コマンド直接適用", EditorStyles.boldLabel);
            _aiCommandJson = EditorGUILayout.TextArea(_aiCommandJson, GUILayout.Height(72));
            if (GUILayout.Button("JSON コマンドを検査・確定"))
            {
                EnsureSession();
                try
                {
                    TerrainEditCommand cmd = TerrainEditJson.DeserializeCommand(_aiCommandJson);
                    bool ok = _session.Commit(cmd, out TerrainEditInspectionReport report);
                    _statusMessage = ok
                        ? "JSON コマンド確定: " + cmd.CommandId + " (Rev=" + _session.Revision + ")"
                        : "JSON コマンド拒否: " + string.Join("; ", report.Messages);
                    RefreshDiagnostics();
                }
                catch (Exception ex)
                {
                    _statusMessage = "JSON 解析エラー: " + ex.Message;
                }
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("診断ヒートマップ・自動修正 (VTE-005)", EditorStyles.boldLabel);
            var nextHm = (HeatmapMode)EditorGUILayout.EnumPopup("ヒートマップ表示", _heatmapMode);
            if (nextHm != _heatmapMode)
            {
                _heatmapMode = nextHm;
                RefreshDiagnostics();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("診断を再計算")) { EnsureSession(); RefreshDiagnostics(); }
                if (GUILayout.Button("検出された接地破綻を局所修正"))
                {
                    EnsureSession();
                    int fixedCount = 0;
                    for (int i = 0; i < _cachedIssues.Count; i++)
                    {
                        if (TerrainEditDiagnostics.ApplyLocalFix(_session, _cachedIssues[i], out _))
                            fixedCount++;
                    }
                    _statusMessage = "局所修正を " + fixedCount + " 件適用しました。";
                    RefreshDiagnostics();
                }
                if (GUILayout.Button("局所修正を撤回"))
                {
                    EnsureSession();
                    int undone = _session.UndoByFilter(null, "ai", "vte005-autofix");
                    _statusMessage = "局所修正を " + undone + " 件撤回しました。";
                    RefreshDiagnostics();
                }
            }

            if (_cachedIssues.Count > 0)
            {
                EditorGUILayout.LabelField("検出された問題 (" + _cachedIssues.Count + " 件):");
                for (int i = 0; i < _cachedIssues.Count; i++)
                    EditorGUILayout.LabelField("• [" + _cachedIssues[i].Kind + "] " + _cachedIssues[i].Summary);
            }
            if (_lastLookup != null)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField(string.Format(
                    CultureInfo.InvariantCulture,
                    "逆引き ({0:F1}, {1:F1}): H={2:F2}m Soil={3:F2}m Debris={4:F2}m Exp={5:F2} Cmds={6}",
                    _lastLookup.EastM, _lastLookup.SouthM, _lastLookup.Surface.HeightM,
                    _lastLookup.Surface.SoilM, _lastLookup.Surface.DebrisM, _lastLookup.Surface.Exposure,
                    _lastLookup.ContributingCommandIds.Count));
            }

            EditorGUILayout.EndScrollView();
        }

        private void ExecuteToolAt(double eastM, double southM)
        {
            if (_toolMode == ToolMode.ReverseLookup)
            {
                _lastLookup = TerrainEditDiagnostics.ReverseLookup(_session, eastM, southM);
                _statusMessage = "逆引き完了: 寄与コマンド " + _lastLookup.ContributingCommandIds.Count + " 件";
                Repaint();
                return;
            }

            string cmdId = "ui-" + _toolMode.ToString().ToLowerInvariant() + "-" + (_session.Document.Commands.Count + 1);
            var cmd = new TerrainEditCommand
            {
                CommandId = cmdId,
                Author = string.IsNullOrWhiteSpace(_author) ? "human" : _author.Trim(),
                TargetParentRevision = _session.BaseWorldFingerprint,
                Bounds = TerrainEditBounds.FromCircle(eastM, southM, _brushRadiusM, _brushMarginM),
            };

            switch (_toolMode)
            {
                case ToolMode.Sculpt:
                    cmd.Layer = TerrainEditLayer.Terrain;
                    cmd.Kind = TerrainEditOperationKind.Sculpt;
                    cmd.StringParameters["sculptMode"] = _sculptMode.ToString().ToLowerInvariant();
                    cmd.Parameters["deltaHeightM"] = _deltaHeightM;
                    cmd.Parameters["terraceStepM"] = _terraceStepM;
                    break;
                case ToolMode.GeologicalLedge:
                    cmd.Layer = TerrainEditLayer.Geology;
                    cmd.Kind = TerrainEditOperationKind.GeologicalLedge;
                    cmd.Face = TerrainEditSurfaceFace.Bedrock;
                    cmd.Parameters["ledgeHeightM"] = _deltaHeightM;
                    cmd.Parameters["strikeDeg"] = _strikeDeg;
                    cmd.Parameters["dipDeg"] = _dipDeg;
                    cmd.Parameters["exposureBoost"] = _exposureBoost;
                    cmd.Parameters["soilStripM"] = Math.Abs(_soilDeltaM);
                    break;
                case ToolMode.SoilDebris:
                    cmd.Layer = TerrainEditLayer.Sediment;
                    cmd.Kind = TerrainEditOperationKind.SoilDebris;
                    cmd.Parameters["soilDeltaM"] = _soilDeltaM;
                    cmd.Parameters["debrisDeltaM"] = _debrisDeltaM;
                    break;
                case ToolMode.ObjectPlace:
                    var res = TerrainEditObjectAndVegetation.ResolvePlacement(_session, eastM, southM, 0.12f, false);
                    cmd.Layer = TerrainEditLayer.Object;
                    cmd.Kind = TerrainEditOperationKind.ObjectPlace;
                    cmd.Parameters["eastM"] = res.FinalEastM;
                    cmd.Parameters["southM"] = res.FinalSouthM;
                    cmd.Parameters["heightM"] = res.FinalHeightM;
                    cmd.Parameters["locked"] = _lockPlacedEntity ? 1.0 : 0.0;
                    cmd.StringParameters["catalogId"] = _catalogId;
                    cmd.StringParameters["entityKind"] = "rock";
                    break;
                case ToolMode.VegetationBrush:
                    cmd.Layer = TerrainEditLayer.Vegetation;
                    cmd.Kind = TerrainEditOperationKind.VegetationBrush;
                    cmd.Parameters["densityMultiplier"] = _vegetationDensityMul;
                    break;
            }

            TerrainEditPreviewResult preview = _session.Preview(cmd);
            if (!preview.Inspection.Passed)
            {
                _statusMessage = "検査失敗: " + string.Join("; ", preview.Inspection.Messages);
                return;
            }

            _session.Commit(cmd, out _);
            _statusMessage = "確定: " + cmd.CommandId + " (Rev=" + _session.Revision + ", MaxΔH=" + preview.MaxHeightDeltaM.ToString("F2", CultureInfo.InvariantCulture) + "m)";
            RefreshDiagnostics();
            Repaint();
        }

        private void SaveDocumentDialog()
        {
            EnsureSession();
            string path = EditorUtility.SaveFilePanel("編集ドキュメントを JSON 保存", "", "vte_document.json", "json");
            if (string.IsNullOrEmpty(path)) return;
            File.WriteAllText(path, _session.ExportJson());
            _statusMessage = "保存完了: " + path;
        }

        private void LoadDocumentDialog()
        {
            EnsureSession();
            string path = EditorUtility.OpenFilePanel("編集ドキュメント JSON を読込", "", "json");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                _session = TerrainEditSession.ImportJson(_world, File.ReadAllText(path));
                _statusMessage = "再読込完了: Rev=" + _session.Revision + " (" + _session.Document.Commands.Count + " cmds)";
                RefreshDiagnostics();
            }
            catch (Exception ex)
            {
                _statusMessage = "読込拒否（親版不一致など）: " + ex.Message;
            }
        }

        private void OnSceneGUI(SceneView sceneView)
        {
            if (_session == null) return;
            Event e = Event.current;

            // ヒートマップ可視化
            if (_heatmapMode != HeatmapMode.None && _cachedHeatmap.Count > 0)
            {
                for (int i = 0; i < _cachedHeatmap.Count; i++)
                {
                    var c = _cachedHeatmap[i];
                    Handles.color = HeatmapColor(c, _heatmapMode);
                    Vector3 pos = WorldToScene(c.EastM, c.HeightM + 0.35f, c.SouthM);
                    Handles.CubeHandleCap(0, pos, Quaternion.identity, 1.4f, EventType.Repaint);
                }
            }

            // 保護域の描画
            var zones = _session.Document.ProtectionZones;
            for (int i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                float h = _session.SampleAt(z.CenterEastM, z.CenterSouthM).HeightM;
                Handles.color = new Color(0.1f, 0.85f, 1f, 0.85f);
                Handles.DrawWireDisc(WorldToScene(z.CenterEastM, h + 0.2f, z.CenterSouthM), Vector3.up, (float)z.RadiusM);
            }

            // Shift + 左クリックで Scene ビューから直接編集コマンドを発行
            if (e.type == EventType.MouseDown && e.button == 0 && e.shift && !e.alt)
            {
                Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                if (Mathf.Abs(ray.direction.y) > 1e-4f)
                {
                    float baseH = _session.SampleAt(_focusEastM, _focusSouthM).HeightM;
                    float t = (baseH - ray.origin.y) / ray.direction.y;
                    if (t > 0f)
                    {
                        Vector3 hit = ray.origin + ray.direction * t;
                        double eastM = _originEastM + hit.x;
                        double southM = _originSouthM - hit.z;
                        _focusEastM = eastM;
                        _focusSouthM = southM;
                        ExecuteToolAt(eastM, southM);
                        e.Use();
                    }
                }
            }
        }

        private Vector3 WorldToScene(double eastM, float heightM, double southM)
        {
            return new Vector3((float)(eastM - _originEastM), heightM, -(float)(southM - _originSouthM));
        }

        private static Color HeatmapColor(TerrainEditHeatmapCell c, HeatmapMode mode)
        {
            switch (mode)
            {
                case HeatmapMode.Exposure: return Color.Lerp(new Color(0.2f, 0.6f, 0.2f, 0.55f), new Color(0.85f, 0.35f, 0.15f, 0.8f), c.Exposure);
                case HeatmapMode.Soil: return Color.Lerp(new Color(0.75f, 0.2f, 0.15f, 0.6f), new Color(0.35f, 0.22f, 0.1f, 0.8f), Mathf.Clamp01(c.SoilM / 1.6f));
                case HeatmapMode.Debris: return Color.Lerp(new Color(0.2f, 0.2f, 0.25f, 0.35f), new Color(0.95f, 0.7f, 0.15f, 0.85f), Mathf.Clamp01(c.DebrisM / 2.0f));
                case HeatmapMode.Wetness: return Color.Lerp(new Color(0.85f, 0.75f, 0.4f, 0.5f), new Color(0.1f, 0.45f, 0.95f, 0.85f), c.Wetness);
                case HeatmapMode.Vegetation: return Color.Lerp(new Color(0.6f, 0.2f, 0.2f, 0.5f), new Color(0.15f, 0.85f, 0.25f, 0.85f), Mathf.Clamp01(c.VegetationDensity));
                case HeatmapMode.Walkable: return c.Walkable ? new Color(0.15f, 0.85f, 0.35f, 0.5f) : new Color(0.95f, 0.15f, 0.15f, 0.85f);
                default: return Color.white;
            }
        }
    }
}
