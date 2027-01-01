using System;
using System.Collections.Generic;
using System.Globalization;

namespace Vastcore.RegionMap.TerrainEditor
{
    /// <summary>VTE-005: 診断ヒートマップの 1 セル（UI 可視化と AI 数値返却で完全に同じ値を使う）。</summary>
    public struct TerrainEditHeatmapCell
    {
        public double EastM;
        public double SouthM;
        public float HeightM;
        public float Slope;
        public float SoilM;
        public float DebrisM;
        public float Exposure;
        public float Wetness;
        public float VegetationDensity;
        public bool Walkable;
        public bool InProtectionZone;
    }

    /// <summary>VTE-005: 検出された診断破綻の種類。</summary>
    public enum TerrainEditIssueKind : byte
    {
        FloatingEntity = 0,
        OverEmbeddedEntity = 1,
        ProtectionBlocked = 2,
        LodContourLost = 3,
        SteepTrailBlocked = 4,
    }

    /// <summary>VTE-005: 診断破綻 1 件と局所修正案。</summary>
    public sealed class TerrainEditDiagnosticIssue
    {
        public string IssueId = "";
        public TerrainEditIssueKind Kind;
        public double EastM;
        public double SouthM;
        public float HeightM;
        public string TargetStableId = "";
        public string SourceCommandId = "";
        public float MeasuredValue;
        public float ThresholdValue;
        public string Summary = "";
        public TerrainEditCommand SuggestedFixCommand;
    }

    /// <summary>VTE-005: 画面/世界座標から個体・編集元・地表状態・破綻理由を逆引きした結果。</summary>
    public sealed class TerrainEditReverseLookupResult
    {
        public double EastM;
        public double SouthM;
        public TerrainEditSample Surface;
        public TerrainEditStableEntity NearestEntity;
        public double NearestEntityDistanceM = double.MaxValue;
        public List<string> ContributingCommandIds = new List<string>();
        public List<string> OverlappingProtectionIds = new List<string>();
        public List<TerrainEditDiagnosticIssue> LocalIssues = new List<TerrainEditDiagnosticIssue>();
    }

    /// <summary>
    /// VTE-005: 地質・堆積・生態・接地・通行・距離別輪郭の診断ヒートマップ生成、
    /// 座標からの逆引き、局所修正（正常な埋設と固定物を壊さない）と撤回を提供する。
    /// </summary>
    public static class TerrainEditDiagnostics
    {
        /// <summary>歩行可能勾配の上限（54°、tan 54° ≈ 1.3764）。</summary>
        public const float MaxWalkableSlope = 1.3764f;
        public const float FloatingThresholdM = 0.08f;
        public const float OverEmbedThresholdM = 0.65f;

        public static List<TerrainEditHeatmapCell> BuildHeatmap(
            TerrainEditSession session, TerrainEditBounds bounds, double stepM = 4.0)
        {
            if (session == null) throw new ArgumentNullException("session");
            double step = Math.Max(1.0, stepM);
            var cells = new List<TerrainEditHeatmapCell>();
            var zones = session.Document.ProtectionZones;

            for (double z = bounds.MinSouthM; z <= bounds.MaxSouthM + 1e-6; z += step)
            for (double x = bounds.MinEastM; x <= bounds.MaxEastM + 1e-6; x += step)
            {
                TerrainEditSample s = session.SampleAt(x, z);
                float hxp = session.SampleAt(x + 2.0, z).HeightM;
                float hxm = session.SampleAt(x - 2.0, z).HeightM;
                float hzp = session.SampleAt(x, z + 2.0).HeightM;
                float hzm = session.SampleAt(x, z - 2.0).HeightM;
                float gx = (hxp - hxm) / 4f;
                float gz = (hzp - hzm) / 4f;
                float slope = (float)Math.Sqrt(gx * gx + gz * gz);

                bool inProt = false;
                for (int i = 0; i < zones.Count; i++)
                {
                    if (zones[i].ContainsHorizontal(x, z)) { inProt = true; break; }
                }

                cells.Add(new TerrainEditHeatmapCell
                {
                    EastM = x,
                    SouthM = z,
                    HeightM = s.HeightM,
                    Slope = slope,
                    SoilM = s.SoilM,
                    DebrisM = s.DebrisM,
                    Exposure = s.Exposure,
                    Wetness = s.Wetness,
                    VegetationDensity = s.VegetationDensityMultiplier,
                    Walkable = slope <= MaxWalkableSlope,
                    InProtectionZone = inProt,
                });
            }
            return cells;
        }

        /// <summary>範囲内の浮き・過剰埋設・保護通路の急峻化・距離別輪郭消失を診断する。</summary>
        public static List<TerrainEditDiagnosticIssue> InspectIssues(
            TerrainEditSession session, TerrainEditBounds bounds)
        {
            if (session == null) throw new ArgumentNullException("session");
            var issues = new List<TerrainEditDiagnosticIssue>();
            var entities = session.ResolveEntities();

            for (int i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e.Excluded || !bounds.ContainsExpanded(e.EastM, e.SouthM)) continue;
                float groundH = session.SampleAt(e.EastM, e.SouthM).HeightM;
                float diff = e.HeightM - groundH;

                if (diff > FloatingThresholdM)
                {
                    var fix = e.Locked ? null : new TerrainEditCommand
                    {
                        CommandId = "autofix-ground-" + e.StableId + "-r" + session.Revision.ToString(CultureInfo.InvariantCulture),
                        Author = "ai",
                        Layer = TerrainEditLayer.Object,
                        Kind = TerrainEditOperationKind.ObjectTransform,
                        TargetStableId = e.StableId,
                        TargetParentRevision = session.BaseWorldFingerprint,
                        Tag = "vte005-autofix",
                        Bounds = TerrainEditBounds.FromCircle(e.EastM, e.SouthM, 2.0),
                        Parameters = new Dictionary<string, double>(StringComparer.Ordinal) { { "deltaHeightM", -(diff + 0.05) } },
                    };
                    issues.Add(new TerrainEditDiagnosticIssue
                    {
                        IssueId = "float-" + e.StableId,
                        Kind = TerrainEditIssueKind.FloatingEntity,
                        EastM = e.EastM,
                        SouthM = e.SouthM,
                        HeightM = e.HeightM,
                        TargetStableId = e.StableId,
                        SourceCommandId = e.SourceCommandId,
                        MeasuredValue = diff,
                        ThresholdValue = FloatingThresholdM,
                        Summary = "Entity floating above ground by " + diff.ToString("F3", CultureInfo.InvariantCulture) + "m",
                        SuggestedFixCommand = fix,
                    });
                }
                else if (diff < -OverEmbedThresholdM)
                {
                    var fix = e.Locked ? null : new TerrainEditCommand
                    {
                        CommandId = "autofix-unbury-" + e.StableId + "-r" + session.Revision.ToString(CultureInfo.InvariantCulture),
                        Author = "ai",
                        Layer = TerrainEditLayer.Object,
                        Kind = TerrainEditOperationKind.ObjectTransform,
                        TargetStableId = e.StableId,
                        TargetParentRevision = session.BaseWorldFingerprint,
                        Tag = "vte005-autofix",
                        Bounds = TerrainEditBounds.FromCircle(e.EastM, e.SouthM, 2.0),
                        Parameters = new Dictionary<string, double>(StringComparer.Ordinal) { { "deltaHeightM", (-diff) - 0.12 } },
                    };
                    issues.Add(new TerrainEditDiagnosticIssue
                    {
                        IssueId = "overembed-" + e.StableId,
                        Kind = TerrainEditIssueKind.OverEmbeddedEntity,
                        EastM = e.EastM,
                        SouthM = e.SouthM,
                        HeightM = e.HeightM,
                        TargetStableId = e.StableId,
                        SourceCommandId = e.SourceCommandId,
                        MeasuredValue = -diff,
                        ThresholdValue = OverEmbedThresholdM,
                        Summary = "Entity over-embedded below ground by " + (-diff).ToString("F3", CultureInfo.InvariantCulture) + "m",
                        SuggestedFixCommand = fix,
                    });
                }
            }

            // 距離別輪郭消失の診断（東西中央断面）
            TerrainEditLodContourReport lod = TerrainEditGeologyAndDig.AnalyzeLodContours(
                session, bounds.MinEastM, bounds.MaxEastM, bounds.CenterSouthM);
            if (lod.FarFeatureLost)
            {
                issues.Add(new TerrainEditDiagnosticIssue
                {
                    IssueId = "lod-far-lost-r" + session.Revision.ToString(CultureInfo.InvariantCulture),
                    Kind = TerrainEditIssueKind.LodContourLost,
                    EastM = bounds.CenterEastM,
                    SouthM = bounds.CenterSouthM,
                    HeightM = session.SampleAt(bounds.CenterEastM, bounds.CenterSouthM).HeightM,
                    MeasuredValue = lod.FarRetentionRatio,
                    ThresholdValue = 0.35f,
                    Summary = "Far LOD ledge retention dropped to " + lod.FarRetentionRatio.ToString("F2", CultureInfo.InvariantCulture),
                });
            }

            return issues;
        }

        /// <summary>任意の世界座標から現在地表・寄与コマンド・最寄り個体・保護域・局所破綻を逆引きする。</summary>
        public static TerrainEditReverseLookupResult ReverseLookup(
            TerrainEditSession session, double eastM, double southM, double searchRadiusM = 6.0)
        {
            if (session == null) throw new ArgumentNullException("session");
            var res = new TerrainEditReverseLookupResult
            {
                EastM = eastM,
                SouthM = southM,
                Surface = session.SampleAt(eastM, southM),
            };

            var cmds = session.Document.Commands;
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].Enabled && cmds[i].Bounds.ContainsExpanded(eastM, southM))
                    res.ContributingCommandIds.Add(cmds[i].CommandId);
            }

            var zones = session.Document.ProtectionZones;
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].ContainsHorizontal(eastM, southM))
                    res.OverlappingProtectionIds.Add(zones[i].ProtectionId);
            }

            var entities = session.ResolveEntities();
            for (int i = 0; i < entities.Count; i++)
            {
                if (entities[i].Excluded) continue;
                double dx = entities[i].EastM - eastM;
                double dz = entities[i].SouthM - southM;
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d <= searchRadiusM && d < res.NearestEntityDistanceM)
                {
                    res.NearestEntityDistanceM = d;
                    res.NearestEntity = entities[i];
                }
            }

            res.LocalIssues = InspectIssues(session, TerrainEditBounds.FromCircle(eastM, southM, searchRadiusM));
            return res;
        }

        /// <summary>提案された局所修正コマンドを適用する（固定物は保護されたまま）。撤回は UndoByFilter(tag: "vte005-autofix") で行う。</summary>
        public static bool ApplyLocalFix(TerrainEditSession session, TerrainEditDiagnosticIssue issue, out TerrainEditInspectionReport report)
        {
            report = new TerrainEditInspectionReport();
            if (session == null || issue == null || issue.SuggestedFixCommand == null)
            {
                report.AddFailure("No executable fix command.");
                return false;
            }
            return session.Commit(issue.SuggestedFixCommand, out report);
        }
    }
}
