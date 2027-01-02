using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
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
            ReverseLookup, Reserve, Move, Replace, Delete, Lock, Unlock, Stamp,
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
        private string _catalogId = "nat_stratified_slab";
        private RegionPropCatalog _catalog;
        private List<TerrainEditScatterPoint> _trees;
        private TerrainEditSession _treeSession;
        private long _treeRevision;
        private string _treeDetails;
        private RegionEcologyLayer _treeLayer;
        private TerrainEditBounds _survey;
        private bool TreesCurrent => _trees!=null && _session!=null && _session==_treeSession && _session.Revision==_treeRevision;

        private int _biomeIndex, _layerIndex=1;
        private RegionBiomeEcologyProfile _profile;
        private string _populationId;
        private float _density, _spacing, _radius, _clearance;

        private static RegionBiomeEcologyProfile LoadProfile(string id) =>
            RegionBiomeEcologyProfile.Parse(Resources.Load<TextAsset>("RegionMap3D/Biomes/"+id).text);

        private void PreviewRule()
        {
            var command=new TerrainEditCommand { CommandId="ui-rule-"+(_session.Document.Commands.Count+1),
                Author=_author, TargetParentRevision=_session.BaseWorldFingerprint, ExpectedRevision=_session.Revision,
                Layer=TerrainEditLayer.Vegetation, Kind=TerrainEditOperationKind.VegetationMask,
                RuleId=_profile.Id, RuleRevision=_session.Revision+1,
                Bounds=TerrainEditBounds.FromCircle(_focusEastM,_focusSouthM,_brushRadiusM) };
            command.StringParameters["populationLayer"]=_treeLayer.Id;
            command.Parameters["density"]=_density;
            command.Parameters["spacingM"]=_spacing;
            command.Parameters["clusterRadiusM"]=_radius;
            command.Parameters["keepOutM"]=_clearance;
            Stage(command);
        }

        private void SurveyTrees()
        {
            EnsureSession();
            using var sampling=new RegionTerrainEditWorldAdapter.EditorSampling(_region,_relief);
            _session.LoadPopulationProfile=LoadProfile;
            _profile=LoadProfile(RegionBiomeEcologyProfile.DefaultProfileIds[_biomeIndex]);
            _treeLayer=_profile.Layers[_layerIndex];
            _survey=new TerrainEditBounds(_focusEastM-512,_focusEastM+512,_focusSouthM-512,_focusSouthM+512);
            _trees=_session.Survey(_survey,_profile.Id,_treeLayer.Id,_catalog);
            _populationId=null;
            _treeSession=_session;
            _treeRevision=_session.Revision;
            _treeDetails="";
            SceneView.RepaintAll();
        }

        private void SelectTree(TerrainEditScatterPoint point)
        {
            _pending=null;
            _target=point.StableId;
            _rule=point.RuleId;
            _focusEastM=point.EastM;
            _focusSouthM=point.SouthM;
            _toolMode=ToolMode.VegetationBrush;
            var count=_trees.FindAll(t=>t.ParentCellX==point.ParentCellX && t.ParentCellZ==point.ParentCellZ).Count;
            _populationId=point.StableId;
            var l=LoadProfile(point.RuleId).Layers.Find(x=>x.Id==point.LayerRole);
            foreach(var cmd in _session.Document.Commands)
                if(cmd.Enabled && cmd.Kind==TerrainEditOperationKind.VegetationMask && cmd.RuleId==point.RuleId && cmd.GetStringParam("populationLayer")==l.Id &&
                    cmd.Bounds.Contains(point.EastM,point.SouthM))
                    TerrainEditSession.ApplyRule(l,cmd);
            _density=l.Density;_spacing=l.SpacingM;_radius=l.ClusterRadiusM;_clearance=l.KeepOutM;
            _treeDetails=$"{point.SpeciesId} → 親セル ({point.ParentCellX}, {point.ParentCellZ}) 範囲内 {count} 本 → {_rule}/{l.Id}\n"+
                $"密度 {l.Density}　間隔 {l.SpacingM}m　群落半径 {l.ClusterRadiusM}m　離隔 {l.KeepOutM}m\n"+
                "下の規則編集は選択層の矩形内のみ。通常ブラシは円内の全植生に作用します。";
            Repaint();
        }
        private string[] _names;
        private int _asset;
        private TerrainEditPreviewResult _pending;
        private string _target="", _rule="", _mode="coupled", _support="";
        private float _relief=1;
        private bool _modern=true;
        private int _resolution=1024;
        private readonly HashSet<TerrainEditLayer> _locked=new HashSet<TerrainEditLayer>();
        private readonly HashSet<TerrainEditLayer> _hidden=new HashSet<TerrainEditLayer>();
        private TerrainEditLayer _layer;
        private bool _line, _downhill;
        private string _members="";
        private double _endEast=77332,_endSouth=198400;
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
            var spec = new RegionSpec { Seed = _seed, Resolution=_resolution, ModernDevelopment=_modern, NameStyle = RegionNameStyle.Systematic };
            _region = RegionGenerator.Generate(spec);
            using var sampling=new RegionTerrainEditWorldAdapter.EditorSampling(_region,_relief);
            _pending=null;
            _world = new RegionTerrainEditWorldAdapter(_region);
            _session = new TerrainEditSession(_world);
            RefreshDiagnostics();
            _statusMessage = "初期化完了: Seed " + _seed + " (" + _world.BaseWorldFingerprint + ")";
        }

        private void RefreshDiagnostics()
        {
            if (_session == null) return;
            if(_pending!=null && _pending.Command.ExpectedRevision!=_session.Revision) _pending=null;
            var viewBounds = TerrainEditBounds.FromCircle(_focusEastM, _focusSouthM, 48.0);
            _cachedHeatmap = _heatmapMode == HeatmapMode.None
                ? new List<TerrainEditHeatmapCell>()
                : TerrainEditDiagnostics.BuildHeatmap(_session, viewBounds, 6.0);
            _cachedIssues = TerrainEditDiagnostics.InspectIssues(_session, viewBounds);
            SceneView.RepaintAll();
        }

        private void OnGUI()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("探索を停止して編集に戻ります。",MessageType.Info);
                return;
            }
            using var sampling=new RegionTerrainEditWorldAdapter.EditorSampling(_region,_relief);
            if(_catalog==null)
            {
                _catalog=RegionPropCatalog.LoadDefault(Application.dataPath);
                _names=_catalog.Props.ConvertAll(p=>p.NameJa+"  /  "+p.Id).ToArray();
                _asset=Math.Max(0,_catalog.Props.FindIndex(p=>p.Id==_catalogId));
            }
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.LabelField("VastCore 共通地形・地質・植生エディター (VTE-004/005)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(_statusMessage, MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                using(new EditorGUI.DisabledScope(_session!=null))
                {
                    _seed = EditorGUILayout.IntField("Seed", _seed);
                    _relief=EditorGUILayout.Slider("起伏",_relief,0,3);
                }
                if (GUILayout.Button(_session==null?"編集を開始":"編集を閉じる",GUILayout.Width(92)))
                {
                    if(_session==null) EnsureSession();
                    else if(EditorUtility.DisplayDialog("編集を閉じる","未保存の変更は失われます。","閉じる","戻る"))
                    { _session=null; _pending=null; _region=null; }
                    GUIUtility.ExitGUI();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _focusEastM = EditorGUILayout.DoubleField("Focus East (m)", _focusEastM);
                _focusSouthM = EditorGUILayout.DoubleField("Focus South (m)", _focusSouthM);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("対象と操作　Shift＋クリックで仮置き", EditorStyles.boldLabel);
            _toolMode = (ToolMode)EditorGUILayout.EnumPopup("ツール", _toolMode);
            _target=EditorGUILayout.TextField("対象ID",_target);
            _rule=EditorGUILayout.TextField("群落・規則ID",_rule);
            if(_toolMode==ToolMode.Stamp)
            {
                _members=EditorGUILayout.TextField("原型の個体ID列",_members);
                if(GUILayout.Button("選択中の個体を追加") && _target.Length>0)
                    _members+=(_members.Length==0?"":",")+_target;
                _downhill=EditorGUILayout.Toggle("下り方向に沿わせる",_downhill);
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                _layer=(TerrainEditLayer)EditorGUILayout.EnumPopup(_layer);
                if(GUILayout.Toggle(_locked.Contains(_layer),"編集ロック")) _locked.Add(_layer); else _locked.Remove(_layer);
                if(GUILayout.Toggle(!_hidden.Contains(_layer),"地図に表示")) _hidden.Remove(_layer); else _hidden.Add(_layer);
            }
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
                    var modes=new[]{"coupled","shape","exposure"};
                    _mode=modes[GUILayout.Toolbar(Array.IndexOf(modes,_mode),new[]{"連動","形だけ","露出だけ"})];
                    _line=EditorGUILayout.Toggle("線に沿う",_line);
                    if(_line)
                    {
                        _endEast=EditorGUILayout.DoubleField("終点 東(m)",_endEast);
                        _endSouth=EditorGUILayout.DoubleField("終点 南(m)",_endSouth);
                    }
                    _strikeDeg = EditorGUILayout.Slider("地層走向 (deg)", _strikeDeg, -180f, 180f);
                    _dipDeg = EditorGUILayout.Slider("地層傾斜 (deg)", _dipDeg, -35f, 35f);
                    _exposureBoost = EditorGUILayout.Slider("露岩ブースト", _exposureBoost, 0f, 1f);
                    break;
                case ToolMode.SoilDebris:
                    _soilDeltaM = EditorGUILayout.Slider("表土変化 (m)", _soilDeltaM, -2f, 2f);
                    _debrisDeltaM = EditorGUILayout.Slider("岩屑変化 (m)", _debrisDeltaM, -2f, 3f);
                    break;
                case ToolMode.ObjectPlace:
                case ToolMode.Replace:
                    _asset=EditorGUILayout.Popup("部品",_asset,_names);
                    _catalogId=_catalog.Props[_asset].Id;
                    _lockPlacedEntity = EditorGUILayout.Toggle("配置時に固定 (Locked)", _lockPlacedEntity);
                    break;
                case ToolMode.VegetationBrush:
                    _vegetationDensityMul = EditorGUILayout.Slider("植生密度倍率", _vegetationDensityMul, 0f, 2f);
                    break;
            }

            var ids=RegionBiomeEcologyProfile.DefaultProfileIds;
            int biomeIndex=EditorGUILayout.Popup("バイオーム",_biomeIndex,ids);
            if(_profile==null || biomeIndex!=_biomeIndex)
            {
                if(biomeIndex!=_biomeIndex) _layerIndex=0;
                _biomeIndex=biomeIndex;_profile=LoadProfile(ids[_biomeIndex]);_trees=null;
            }
            int layerIndex=EditorGUILayout.Popup("散布層",_layerIndex,_profile.Layers.ConvertAll(l=>l.Id).ToArray());
            if(_layerIndex!=layerIndex) { _layerIndex=layerIndex;_trees=null; }
            if(GUILayout.Button("周辺1024mの個体を検索・更新")) SurveyTrees();
            if(TreesCurrent)
            {
                EditorGUILayout.HelpBox($"Scene の緑点を選択（{_trees.Count} 本）\n"+_treeDetails,MessageType.Info);
                if(_populationId!=null && _populationId==_target)
                {
                    _density=EditorGUILayout.Slider("規則の密度",_density,0,1);
                    _spacing=EditorGUILayout.Slider("間隔 (m)",_spacing,1,128);
                    _radius=EditorGUILayout.Slider("群落半径 (m)",_radius,0,128);
                    _clearance=EditorGUILayout.Slider("離隔 (m)",_clearance,0,128);
                    if(GUILayout.Button($"選択層の規則をプレビュー（一辺 {_brushRadiusM*2:F1}m）")) PreviewRule();
                }
                if(GUILayout.Button("個体の表示を閉じる")) { _trees=null; SceneView.RepaintAll(); }
            }
            if (GUILayout.Button("この地点を Scene ビューで見る"))
            {
                EnsureSession();
                var scene=SceneView.lastActiveSceneView;
                if(scene!=null) scene.LookAt(WorldToScene(_focusEastM,_session.SampleAt(_focusEastM,_focusSouthM).HeightM,_focusSouthM),
                    Quaternion.Euler(55,20,0),85);
            }
            if (GUILayout.Button("指定地点で変更をプレビュー"))
            {
                EnsureSession();
                ExecuteToolAt(_focusEastM, _focusSouthM);
            }

            EditorGUILayout.Space(6);
            if(_pending!=null)
            {
                var p=_pending;
                EditorGUILayout.HelpBox($"{p.Command.CommandId}   {p.Inspection.AffectedChunks.Count}区画   高さ最大差 {p.MaxHeightDeltaM:F2} m\n"+
                    string.Join("\n",p.Inspection.Messages),MessageType.Info);
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("確定")) CommitPending();
                    if(GUILayout.Button("破棄")) { _pending=null; SceneView.RepaintAll(); }
                }
            }
            EditorGUILayout.LabelField("履歴・部分取消・保存/再読込", EditorStyles.boldLabel);
            if(_session!=null) foreach(var c in _session.Document.Commands)
            {
                if(!c.Enabled || _hidden.Contains(c.Layer)) continue;
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(GUILayout.Button(c.CommandId+"  "+c.Kind))
                    {
                        _target=c.TargetStableId; _rule=c.RuleId;
                        _focusEastM=c.Bounds.CenterEastM; _focusSouthM=c.Bounds.CenterSouthM;
                        _aiCommandJson=TerrainEditJson.SerializeCommand(c); RefreshDiagnostics();
                    }
                    using(new EditorGUI.DisabledScope(_locked.Contains(c.Layer)))
                        if(GUILayout.Button("取消",GUILayout.Width(58))) { _session.UndoCommand(c.CommandId); _pending=null; RefreshDiagnostics(); }
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Undo")) ChangeHistory(false);
                if (GUILayout.Button("Redo")) ChangeHistory(true);
                if (GUILayout.Button("AIの植生変更のみ取消") && !_locked.Contains(TerrainEditLayer.Vegetation))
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
            if (GUILayout.Button("JSON を検査してプレビュー"))
            {
                EnsureSession();
                try
                {
                    TerrainEditCommand cmd = TerrainEditJson.DeserializeCommand(_aiCommandJson);
                    if(cmd.ExpectedRevision<0 || string.IsNullOrEmpty(cmd.TargetParentRevision)) throw new InvalidOperationException("親版と編集版を指定してください");
                    Stage(cmd);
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

            _pending=null;
            string cmdId = "ui-" + _toolMode.ToString().ToLowerInvariant() + "-" + (_session.Document.Commands.Count + 1);
            var cmd = new TerrainEditCommand
            {
                CommandId = cmdId, RuleId=_rule, RuleRevision=string.IsNullOrWhiteSpace(_rule)?0:1, ExpectedRevision=_session.Revision,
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
                    cmd.StringParameters["ledgeMode"]=_mode;
                    if(_line)
                    {
                        double r=_brushRadiusM;
                        cmd.Bounds=new TerrainEditBounds(Math.Min(eastM,_endEast)-r,Math.Max(eastM,_endEast)+r,
                            Math.Min(southM,_endSouth)-r,Math.Max(southM,_endSouth)+r,_brushMarginM);
                        cmd.Parameters["startEastM"]=eastM;cmd.Parameters["startSouthM"]=southM;
                        cmd.Parameters["endEastM"]=_endEast;cmd.Parameters["endSouthM"]=_endSouth;
                        cmd.Parameters["halfWidthM"]=r;
                    }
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
                    var res = TerrainEditObjectAndVegetation.ResolvePlacement(_session, eastM, southM, 0, true);
                    if(!res.Accepted) { _statusMessage=res.Describe(); return; }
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
                case ToolMode.Stamp:
                    cmd.Layer=TerrainEditLayer.Object;cmd.Kind=TerrainEditOperationKind.CompoundStamp;
                    cmd.Parameters["alignDownhill"]=_downhill?1:0;cmd.StringParameters["members"]=_members;
                    break;
                case ToolMode.Reserve:
                    cmd.Layer=TerrainEditLayer.Protection;cmd.Kind=TerrainEditOperationKind.ProtectionZone;
                    cmd.Parameters["radiusM"]=_brushRadiusM;
                    break;
                default:
                    var selected=_session.ResolveEntities().Find(v=>v.StableId==_target && !v.Excluded);
                    if(selected==null && TreesCurrent && _populationId==_target)
                    {
                        var point=_trees.Find(p=>p.StableId==_target);
                        if(point.StableId!=null)
                        {
                            selected=TerrainEditSession.ToEntity(point);
                            cmd.StringParameters["sourceBiome"]=point.RuleId;
                            cmd.StringParameters["sourceLayer"]=point.LayerRole;
                        }
                    }
                    if(selected==null) { _statusMessage="履歴か地図で個体を選んでください";return; }
                    cmd.TargetStableId=_target;
                    cmd.Layer=TerrainEditLayer.Object;
                    cmd.Bounds=TerrainEditBounds.FromCircle(selected.EastM,selected.SouthM,2);
                    cmd.Kind=TerrainEditOperationKind.ObjectTransform;
                    if(_toolMode==ToolMode.Move)
                    {
                        cmd.Parameters["deltaEastM"]=eastM-selected.EastM;
                        cmd.Parameters["deltaSouthM"]=southM-selected.SouthM;
                        cmd.Parameters["followGround"]=1;
                        cmd.Bounds=new TerrainEditBounds(selected.EastM,eastM,selected.SouthM,southM,2);
                    }
                    else if(_toolMode==ToolMode.Replace) cmd.StringParameters["catalogId"]=_catalogId;
                    else if(_toolMode==ToolMode.Delete) cmd.Kind=TerrainEditOperationKind.ObjectDelete;
                    else { cmd.Kind=TerrainEditOperationKind.ObjectLock; cmd.Parameters["locked"]=_toolMode==ToolMode.Lock?1:0; }
                    break;
            }

            if(_support.Length>0 && _toolMode!=ToolMode.Replace && _toolMode!=ToolMode.Delete &&
                _toolMode!=ToolMode.Lock && _toolMode!=ToolMode.Unlock)
            {
                cmd.StringParameters["supportId"]=_support;
                cmd.Parameters["pickEastM"]=eastM;cmd.Parameters["pickSouthM"]=southM;
            }
            Stage(cmd);
        }

        private void ChangeHistory(bool redo)
        {
            EnsureSession();
            if(_session.HistoryTouches(redo,_locked))
            { _statusMessage="対象層をロック中です";return; }
            if(redo) _session.Redo(); else _session.Undo();
            _pending=null;
            RefreshDiagnostics();
        }

        private void Stage(TerrainEditCommand cmd)
        {
            _pending=null;
            try
            {
                if(_locked.Contains(cmd.Layer)) throw new InvalidOperationException("編集中の層はロックされています");
                _session.LoadPopulationProfile=LoadProfile;
                var p=_session.Prepare(cmd,_catalog);
                if(!p.Inspection.Passed) throw new InvalidOperationException(string.Join(", ",p.Inspection.Messages));
                _pending=p;
                _aiCommandJson=TerrainEditJson.SerializeCommand(p.Command);
                _statusMessage="仮案  "+cmd.Kind+"   "+cmd.RuleId;
            }
            catch(Exception ex) { _statusMessage=ex.Message; }
            Repaint(); SceneView.RepaintAll();
        }

        private void CommitPending()
        {
            var c=_pending.Command;
            if(_locked.Contains(c.Layer)) { _statusMessage="ロック中"; return; }
            if(_session.Confirm(_pending,out var report)) { _statusMessage="確定 "+c.CommandId;_target=c.TargetStableId; }
            else _statusMessage=string.Join(", ",report.Messages);
            _pending=null;
            RefreshDiagnostics();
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
                RestoreDocument(path);
            }
            catch (Exception ex)
            {
                _statusMessage = "読込拒否（親版不一致など）: " + ex.Message;
            }
        }

        private void RestoreDocument(string path)
        {
            string json=File.ReadAllText(path);
            var doc=TerrainEditJson.DeserializeDocument(json);
            var h=doc.Header;
            if(h.Resolution>4096 || h.Resolution<0) throw new InvalidDataException("解像度が範囲外です");
            var region=h.Resolution>0 ? RegionGenerator.Generate(new RegionSpec{ Seed=h.WorldSeed,Resolution=h.Resolution,
                ModernDevelopment=h.Modern,NameStyle=RegionNameStyle.Systematic }) : _region;
            float relief=h.Resolution>0?h.Relief:_relief;
            using var sampling=new RegionTerrainEditWorldAdapter.EditorSampling(region,relief);
            var world=new RegionTerrainEditWorldAdapter(region);
            var restored=new TerrainEditSession(world,doc);
            _locked.Clear();_hidden.Clear();_members="";
            _session=restored;_world=world;_region=region;_seed=world.WorldSeed;_resolution=world.Resolution;
            _modern=world.Modern;_relief=relief;_pending=null;_target="";_support="";
            _statusMessage = "再読込完了: Rev=" + _session.Revision + " (" + _session.Document.Commands.Count + " cmds)";
            RefreshDiagnostics();
        }

        private void OnSceneGUI(SceneView sceneView)
        {
            if (_session == null || EditorApplication.isPlayingOrWillChangePlaymode) return;
            using var sampling=new RegionTerrainEditWorldAdapter.EditorSampling(_region,_relief);
            Event e = Event.current;

            if(!_hidden.Contains(TerrainEditLayer.Terrain) && e.type==EventType.Repaint)
            {
                Handles.color=new Color(0.65f,0.87f,0.78f,0.6f);
                for(int j=-8;j<=8;j++)
                {
                    var line=new Vector3[17];
                    for(int i=-8;i<=8;i++)
                    {
                        double x=_focusEastM+i*5,z=_focusSouthM+j*5;
                        line[i+8]=WorldToScene(x,_session.SampleAt(x,z).HeightM,z);
                    }
                    Handles.DrawPolyLine(line);
                }
            }

            // ヒートマップ可視化
            if (!_hidden.Contains(TerrainEditLayer.Diagnostic) && _heatmapMode != HeatmapMode.None && _cachedHeatmap.Count > 0)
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
            for (int i = 0; i < zones.Count && !_hidden.Contains(TerrainEditLayer.Protection); i++)
            {
                var z = zones[i];
                float h = _session.SampleAt(z.CenterEastM, z.CenterSouthM).HeightM;
                Handles.color = new Color(0.1f, 0.85f, 1f, 0.85f);
                Handles.DrawWireDisc(WorldToScene(z.CenterEastM, h + 0.2f, z.CenterSouthM), Vector3.up, (float)z.RadiusM);
            }

            foreach(var c in _session.Document.Commands)
            {
                if(!c.Enabled || _hidden.Contains(c.Layer) || c.Kind!=TerrainEditOperationKind.ProtectionZone) continue;
                double x=c.Bounds.CenterEastM,z=c.Bounds.CenterSouthM;
                Handles.color=Color.cyan;
                Handles.DrawWireDisc(WorldToScene(x,_session.SampleAt(x,z).HeightM,z),Vector3.up,(float)c.GetParam("radiusM",0));
            }
            if(TreesCurrent && !_hidden.Contains(TerrainEditLayer.Vegetation))
            {
                var selected=_trees.FindIndex(t=>t.StableId==_target);
                Handles.color=Color.green;
                Handles.DrawWireCube(WorldToScene(_survey.CenterEastM,_session.SampleAt(_survey.CenterEastM,_survey.CenterSouthM).HeightM,
                    _survey.CenterSouthM),new Vector3(1024,0.1f,1024));
                foreach(var tree in _trees)
                {
                    bool group=selected>=0 && tree.ParentCellX==_trees[selected].ParentCellX && tree.ParentCellZ==_trees[selected].ParentCellZ;
                    Handles.color=tree.StableId==_target?Color.yellow:group?Color.cyan:Color.green;
                    var pos=WorldToScene(tree.EastM,tree.HeightM,tree.SouthM);
                    if(Handles.Button(pos,Quaternion.identity,1,1.2f,Handles.SphereHandleCap)) SelectTree(tree);
                }
            }
            if(!_hidden.Contains(TerrainEditLayer.Object))
                foreach(var entity in _session.ResolveEntities())
                {
                    if(entity.Excluded) continue;
                    var pos=WorldToScene(entity.EastM,entity.HeightM,entity.SouthM);
                    Handles.color=entity.Locked?Color.yellow:Color.white;
                    if(Handles.Button(pos,Quaternion.identity,0.7f,1,Handles.SphereHandleCap))
                    {
                        _target=entity.StableId;_focusEastM=entity.EastM;_focusSouthM=entity.SouthM;
                        var source=_session.Document.Commands.Find(c=>c.CommandId==entity.SourceCommandId);
                        _rule=source?.RuleId??"";Repaint();
                    }
                }
            if(_pending!=null && !_hidden.Contains(_pending.Command.Layer))
            {
                if(_pending.Members!=null)
                    foreach(var part in _pending.Members)
                        Handles.DrawWireDisc(WorldToScene(part.Bounds.CenterEastM,(float)part.GetParam("heightM",0),
                            part.Bounds.CenterSouthM),Vector3.up,1);
                var b=_pending.Command.Bounds;
                var center=WorldToScene(b.CenterEastM,_session.SampleAt(b.CenterEastM,b.CenterSouthM).HeightM,b.CenterSouthM);
                Handles.color=Color.yellow;
                Handles.DrawWireCube(center,new Vector3((float)b.WidthM,0.2f,(float)b.DepthM));
                Handles.DrawWireCube(center,new Vector3((float)(b.WidthM+2*b.MarginM),0.1f,(float)(b.DepthM+2*b.MarginM)));
                for(int i=0;i<=24;i++)
                {
                    double x=b.MinEastM+b.WidthM*i/24;
                    var a=_session.SampleAt(x,b.CenterSouthM);
                    var f=_session.SampleAt(x,b.CenterSouthM,_pending.Command);
                    Handles.DrawLine(WorldToScene(x,a.HeightM,b.CenterSouthM),WorldToScene(x,f.HeightM,b.CenterSouthM));
                }
            }
            HandleSceneInput(e,HandleUtility.GUIPointToWorldRay);
        }

        private bool HandleSceneInput(Event e,Func<Vector2,Ray> project)
        {
            // A batch Event outside OnGUI has no active IMGUI container and reports Ignore.
            var type=Application.isBatchMode && e.type==EventType.Ignore ? e.rawType : e.type;
            if(type!=EventType.MouseDown || e.button!=0 || !e.shift || e.alt || !StageRay(project(e.mousePosition))) return false;
            e.Use();
            return true;
        }

        private bool StageRay(Ray ray)
        {
            var d=ray.direction;
            if(!TerrainEditGeologyAndDig.TryPickSurface(_session,_originEastM+ray.origin.x,
                _originSouthM-ray.origin.z,ray.origin.y,new System.Numerics.Vector3(d.x,d.y,-d.z),2500,out var hit))
            {
                _pending=null; _statusMessage="支持面が見つかりません"; Repaint();return false;
            }
            _focusEastM=hit.EastM;_focusSouthM=hit.SouthM;_support=hit.SupportId;
            ExecuteToolAt(hit.EastM,hit.SouthM);
            _support="";
            return true;
        }

        // Batch validation uses the production event handler and a camera outside the visible desktop.
        public static void VerifyEditing()
        {
            if(!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
            string path=Environment.GetEnvironmentVariable("VTE_VERIFY_DIR");
            if(string.IsNullOrEmpty(path)) throw new InvalidOperationException("Missing VTE_VERIFY_DIR");
            Directory.CreateDirectory(path);
            var hub=GetWindow<RegionWorkHubWindow>();
            hub.CreateGUI();
            var button=hub.rootVisualElement.Query<ToolbarButton>().ToList().Find(b=>b.text=="地形・地質エディター");
            using(var submit=NavigationSubmitEvent.GetPooled())
            {
                submit.target=button;
                button.SendEvent(submit);
            }
            var windows=Resources.FindObjectsOfTypeAll<RegionTerrainEditorWindow>();
            if(windows.Length!=1) throw new InvalidOperationException("Work Hub navigation failed");
            var editor=windows[0];
            var cameraObject=new GameObject("Editor input camera");
            var root=new GameObject("Near tile verification");
            try
            {
                editor._heatmapMode=HeatmapMode.None;
                editor._catalog=RegionPropCatalog.LoadDefault(Application.dataPath);
                editor.EnsureSession();
                using var sampling=new RegionTerrainEditWorldAdapter.EditorSampling(editor._region,editor._relief);
                var camera=cameraObject.AddComponent<Camera>();
                camera.enabled=false;
                camera.pixelRect=new Rect(0,0,800,600);
                camera.transform.rotation=Quaternion.Euler(90,0,0);
                camera.transform.position=new Vector3(1,120,0);
                var compare=new TerrainEditSession(editor._world);
                var log=new List<string>();
                var planner=new RegionChunkPlanner();
                var slot=planner.ChunkAt(RegionChunkRing.Near,77313,198400);
                var data=RegionChunkBuilder.Build(editor._region,planner,slot,renderAlbedo:false);
                void CheckModel(int count)
                {
                    while(root.transform.childCount>0) DestroyImmediate(root.transform.GetChild(0).gameObject);
                    RegionChunkStreamer.AttachEdits(root.transform,data,editor._session);
                    var renderers=root.GetComponentsInChildren<Renderer>();
                    var colliders=root.GetComponentsInChildren<Collider>();
                    if(root.transform.childCount!=count || (count>0 && (renderers.Length==0 || colliders.Length==0)) ||
                        (count==0 && (renderers.Length!=0 || colliders.Length!=0))) throw new InvalidOperationException("Model or collider mismatch");
                    log.Add($"children={count},renderers={renderers.Length},colliders={colliders.Length}");
                }
                foreach(var mode in new[]{ToolMode.Sculpt,ToolMode.GeologicalLedge,ToolMode.ObjectPlace,ToolMode.VegetationBrush,
                                          ToolMode.Unlock,ToolMode.Replace,ToolMode.Delete})
                {
                    editor._toolMode=mode;
                    if(mode==ToolMode.Replace) editor._catalogId="nat_grassland_outcrop";
                    if(mode==ToolMode.Unlock || mode==ToolMode.Replace || mode==ToolMode.Delete)
                        editor._target=editor._session.ResolveEntities()[0].StableId;
                    var evt=new Event {type=EventType.MouseDown,button=0,modifiers=EventModifiers.Shift,mousePosition=new Vector2(400,300)};
                    Debug.Log($"VTE event {evt.type} / {evt.rawType} button={evt.button} shift={evt.shift} alt={evt.alt} {evt.modifiers}");
                    bool handled=editor.HandleSceneInput(evt,p=>camera.ScreenPointToRay(p));
                    if(!handled || editor._pending==null) throw new InvalidOperationException(mode+" "+evt.type+" "+evt.rawType+" "+evt.modifiers+" "+editor._statusMessage);
                    var json=editor._aiCommandJson;
                    var fromJson=compare.Prepare(TerrainEditJson.DeserializeCommand(json),editor._catalog);
                    if(!compare.Confirm(fromJson,out var report)) throw new InvalidOperationException(string.Join(", ",report.Messages));
                    editor.CommitPending();
                    if(editor._session.ExportJson()!=compare.ExportJson()) throw new InvalidOperationException("Diverged "+mode);
                    editor.ChangeHistory(false);editor.ChangeHistory(true);
                    compare.Undo();compare.Redo();
                    if(editor._session.ExportJson()!=compare.ExportJson()) throw new InvalidOperationException("History diverged "+mode);
                    editor._session=TerrainEditSession.ImportJson(editor._world,compare.ExportJson());
                    compare=TerrainEditSession.ImportJson(editor._world,editor._session.ExportJson());
                    File.WriteAllText(Path.Combine(path,mode+".json"),json);
                    log.Add(mode+" revision="+compare.Revision);
                    if(mode==ToolMode.ObjectPlace || mode==ToolMode.Replace) CheckModel(1);
                    if(mode==ToolMode.Delete) CheckModel(0);
                }
                File.WriteAllText(Path.Combine(path,"document.json"),editor._session.ExportJson());
                var args=Environment.GetCommandLineArgs();
                int argument=Array.IndexOf(args,"-terrainEdit");
                if(argument>=0)
                {
                    editor.RestoreDocument(args[argument+1]);
                    var restored=editor._session;
                    var undone=restored.Document.Commands.Find(c=>c.Kind==TerrainEditOperationKind.VegetationBrush && !c.Enabled);
                    if(undone==null) throw new InvalidOperationException("Expected CLI vegetation undo");
                    var streamerObject=new GameObject("MapEditor replay check");
                    try
                    {
                        var streamer=streamerObject.AddComponent<RegionChunkStreamer>();
                        streamer.Initialize(editor._region,null);
                        var playback=RegionChunkBuilder.ActiveEditSession;
                        if(playback==null || playback.ExportJson()!=restored.ExportJson()) throw new InvalidOperationException("Player import differs");
                        var focus=restored.Document.Commands[0].Bounds;
                        double x=focus.CenterEastM,z=focus.CenterSouthM;
                        var edited=playback.SampleAt(x,z);
                        if(Math.Abs(edited.HeightDeltaM)<0.1) throw new InvalidOperationException("No terrain overlay");
                        log.Add($"CLI to editor and streamer revision={playback.Revision},heightDelta={edited.HeightDeltaM}");
                        streamer.ClearAll();
                        var original=new RegionDetailGroundSampler(editor._region).HeightAt(x,z);
                        if(Math.Abs(original-edited.BaseHeightM)>0.001f) throw new InvalidOperationException("Base height not restored");
                        log.Add($"base height error={Math.Abs(original-edited.BaseHeightM)}");
                    }
                    finally { DestroyImmediate(streamerObject); }
                    if(RegionChunkBuilder.ActiveEditSession!=null) throw new InvalidOperationException("Leaked player override");
                    editor.ChangeHistory(true);
                    if(!undone.Enabled) throw new InvalidOperationException("Could not continue CLI undo");
                    log.Add($"restored base session, editor redo revision={restored.Revision}");
                    File.WriteAllText(Path.Combine(path,"resumed.json"),restored.ExportJson());
                }
                editor._focusEastM=77312;editor._focusSouthM=198400;
                editor.SurveyTrees();
                var tree=editor._trees[0];
                editor.SelectTree(tree);
                editor.ExecuteToolAt(tree.EastM,tree.SouthM);
                if(editor._target!=tree.StableId || editor._pending==null || editor._pending.Command.RuleId!=tree.RuleId ||
                   editor._pending.Command.RuleRevision!=1 || string.IsNullOrEmpty(tree.RuleId))
                    throw new InvalidOperationException("Population rule lookup failed");
                log.Add($"Work Hub navigation OK, trees={editor._trees.Count} {tree.StableId} {editor._treeDetails}");
                File.WriteAllLines(Path.Combine(path,"ids.txt"),editor._trees.ConvertAll(t=>t.StableId));
                editor._density=0;
                editor.PreviewRule();
                if(editor._pending==null) throw new InvalidOperationException(editor._statusMessage);
                File.WriteAllText(Path.Combine(path,"rule.json"),editor._aiCommandJson);
                editor.CommitPending();
                editor.SurveyTrees();
                if(editor._trees.Exists(t=>t.StableId==tree.StableId)) throw new InvalidOperationException("Rule ignored");
                editor.ChangeHistory(false);
                editor.SurveyTrees();
                if(editor._trees.Count!=97) throw new InvalidOperationException("Population undo failed");
                editor.SelectTree(editor._trees.Find(t=>t.StableId==tree.StableId));
                editor._toolMode=ToolMode.Delete;
                editor.ExecuteToolAt(tree.EastM,tree.SouthM);
                if(editor._pending==null) throw new InvalidOperationException(editor._statusMessage);
                File.WriteAllText(Path.Combine(path,"population-delete.json"),editor._aiCommandJson);
                editor.CommitPending();
                editor.SurveyTrees();
                if(editor._trees.Exists(t=>t.StableId==tree.StableId)) throw new InvalidOperationException("Delete ignored");
                log.Add($"rule off, undo, delete → {editor._trees.Count}");
                File.WriteAllText(Path.Combine(path,"deleted.json"),editor._session.ExportJson());
                var population=RegionEcologyScatter.Build(new RegionEcologyWorld(editor._profile,editor._region).Ground,
                    editor._profile,RegionChunkRing.Near,tree.EastM-2,tree.SouthM-2,tree.EastM+2,tree.SouthM+2,(uint)editor._seed);
                var generatedTree=Array.FindAll(population,t=>editor._profile.Layers[t.Layer].Id==tree.LayerRole &&
                    Math.Abs(t.East-tree.EastM)<0.01 && Math.Abs(t.South-tree.SouthM)<0.01);
                if(generatedTree.Length!=1) throw new InvalidOperationException("Expected one generated tree");
                data=RegionChunkBuilder.Build(editor._region,planner,planner.ChunkAt(RegionChunkRing.Near,tree.EastM,tree.SouthM),renderAlbedo:false);
                void CheckOverride(string label,int generated,int attached)
                {
                    int remaining=editor._session.FilterPopulation(generatedTree,editor._profile).Length;
                    if(remaining!=generated) throw new InvalidOperationException("Wrong population count: "+label);
                    log.Add($"{label}: generated={remaining}, attached={attached}");
                    CheckModel(attached);
                    if(attached==0) return;
                    var e=editor._session.ResolveEntities().Find(v=>v.StableId==tree.StableId);
                    var child=root.transform.GetChild(0);
                    if(child.name!=tree.StableId || Math.Abs(child.localPosition.x-(e.EastM-data.MinEastM))>0.001)
                        throw new InvalidOperationException("Wrong override transform");
                }
                CheckOverride("deleted",0,0);
                editor.ChangeHistory(false);
                CheckOverride("regenerated",1,0);
                foreach(var operation in new[]{ToolMode.Lock,ToolMode.Replace})
                {
                    editor.SurveyTrees();
                    editor.SelectTree(editor._trees.Find(t=>t.StableId==tree.StableId));
                    editor._toolMode=ToolMode.Move;
                    editor.ExecuteToolAt(tree.EastM+1,tree.SouthM);
                    if(editor._pending==null) throw new InvalidOperationException(editor._statusMessage);
                    string move=editor._pending.Command.CommandId;
                    editor.CommitPending();
                    CheckOverride("moved",0,1);
                    editor._toolMode=operation;
                    editor._catalogId="nat_grassland_outcrop";
                    editor.ExecuteToolAt(tree.EastM+1,tree.SouthM);
                    if(editor._pending==null) throw new InvalidOperationException(editor._statusMessage);
                    string later=editor._pending.Command.CommandId;
                    editor.CommitPending();
                    CheckOverride(operation.ToString(),0,1);
                    if(!editor._session.UndoCommand(move)) throw new InvalidOperationException("Move undo failed");
                    CheckOverride(operation+" after undo move",0,1);
                    if(!editor._session.UndoCommand(later)) throw new InvalidOperationException("Override undo failed");
                    CheckOverride("restored",1,0);
                }
                File.WriteAllLines(Path.Combine(path,"verified.txt"),log);
                Debug.Log("VTE-004 verified "+string.Join(", ",log));
            }
            finally
            {
                DestroyImmediate(root);DestroyImmediate(cameraObject);editor.Close();hub.Close();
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
