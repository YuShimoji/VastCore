using System;
using System.Collections.Generic;
using System.Globalization;

namespace Vastcore.RegionMap.TerrainEditor
{
    /// <summary>VTE-003: 個体配置の衝突判定と代案座標の解決結果。</summary>
    public sealed class TerrainEditPlacementResolution
    {
        public bool Accepted = true;
        public string ConflictReason = "";
        public double FinalEastM;
        public double FinalSouthM;
        public float FinalHeightM;
        public float GroundHeightM;
        public float AppliedEmbedM;
        public bool UsedFallbackPosition;
    }

    /// <summary>VTE-003: 複合スタンプ（設計図）の 1 構成要素。絶対座標ではなく相対オフセットと接地条件を持つ。</summary>
    public sealed class TerrainEditCompoundStampItem
    {
        public string EntityKind = "rock";
        public string CatalogId = "rock_talus_medium";
        public double OffsetEastM;
        public double OffsetSouthM;
        public float YawOffsetDeg;
        public float Scale = 1f;
        public float MinSoilM;
        public float MaxSlope = 1.2f;
        public float EmbedDepthM = 0.12f;
        /// <summary>GroundRockCatalog のように埋設済み寸法を持つモデルは二重に引かない。</summary>
        public bool EmbedAlreadyApplied;
    }

    /// <summary>VTE-003: 地形追従条件を持つ再利用可能な複合スタンプ（崖・岩場・森林・河岸など）。</summary>
    public sealed class TerrainEditCompoundStamp
    {
        public string StampId = "";
        public string Label = "";
        public bool AlignDownhill;
        public double RadiusM = 12.0;
        public List<TerrainEditCompoundStampItem> Items = new List<TerrainEditCompoundStampItem>();
    }

    /// <summary>VTE-003: 支持面の土厚・湿り・露出・編集マスクから再計算された群落個体 1 件。</summary>
    public struct TerrainEditScatterPoint
    {
        public string RuleId;
        public float PreviewWeight;
        public bool OwnsCollider;
        public string StableId;
        public string SpeciesId;
        public string LayerRole;
        public double EastM;
        public double SouthM;
        public float HeightM;
        public float Scale;
        public float YawDeg;
    }

    /// <summary>
    /// VTE-003: 主岩・人工物の個別操作、固定・除外、群落の密度・混合・消去、
    /// VGS-012 準拠の崖下岩屑粒度勾配（根元に小粒・遠くに大粒）、および複合スタンプ再適用を提供する。
    /// </summary>
    public static class TerrainEditObjectAndVegetation
    {
        /// <summary>
        /// 指定座標に個体を配置する際の支持面・埋設・保護域・既存固定物との衝突を解決する。
        /// 固定位置が保護域とぶつかれば、衝突理由と最も近い有効な代案座標を返す。
        /// </summary>
        public static TerrainEditPlacementResolution ResolvePlacement(
            TerrainEditSession session,
            double eastM,
            double southM,
            float embedDepthM,
            bool embedAlreadyApplied,
            double minClearanceM = 1.2)
        {
            if (session == null) throw new ArgumentNullException("session");
            var res = new TerrainEditPlacementResolution
            {
                FinalEastM = eastM,
                FinalSouthM = southM,
            };

            string conflict = CheckConflict(session, eastM, southM, minClearanceM);
            if (!string.IsNullOrEmpty(conflict))
            {
                res.Accepted = false;
                res.ConflictReason = conflict;
                // 保護域の半径も考慮し、周囲 8 方向×多段階半径で最も近い有効な代案座標を探す
                double maxProtRadius = 0.0;
                var zones = session.Document.ProtectionZones;
                for (int i = 0; i < zones.Count; i++)
                {
                    if (zones[i].ContainsHorizontal(eastM, southM) && zones[i].RadiusM > maxProtRadius)
                        maxProtRadius = zones[i].RadiusM;
                }
                double[] radii =
                {
                    Math.Max(2.0, minClearanceM * 2.0),
                    Math.Max(5.0, minClearanceM * 4.5),
                    maxProtRadius + Math.Max(1.5, minClearanceM),
                    maxProtRadius + Math.Max(4.0, minClearanceM * 3.0),
                };
                for (int r = 0; r < radii.Length; r++)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        double ang = k * (Math.PI / 4.0);
                        double ce = eastM + Math.Cos(ang) * radii[r];
                        double cs = southM + Math.Sin(ang) * radii[r];
                        if (string.IsNullOrEmpty(CheckConflict(session, ce, cs, minClearanceM)))
                        {
                            res.FinalEastM = ce;
                            res.FinalSouthM = cs;
                            res.UsedFallbackPosition = true;
                            break;
                        }
                    }
                    if (res.UsedFallbackPosition) break;
                }
            }

            TerrainEditSample ground = session.SampleAt(res.FinalEastM, res.FinalSouthM);
            res.GroundHeightM = ground.HeightM;
            res.AppliedEmbedM = embedAlreadyApplied ? 0f : Math.Max(0f, embedDepthM);
            res.FinalHeightM = ground.HeightM - res.AppliedEmbedM;
            return res;
        }

        private static string CheckConflict(TerrainEditSession session, double eastM, double southM, double minClearanceM)
        {
            var zones = session.Document.ProtectionZones;
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].ContainsHorizontal(eastM, southM))
                    return "ProtectionZone:" + zones[i].ProtectionId;
            }
            var entities = session.ResolveEntities();
            double sq = minClearanceM * minClearanceM;
            for (int i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e.Excluded) continue;
                double dx = e.EastM - eastM;
                double dz = e.SouthM - southM;
                if (dx * dx + dz * dz < sq)
                    return "EntityOverlap:" + e.StableId;
            }
            return "";
        }

        /// <summary>
        /// 複合スタンプを指定地点へ地形追従で適用し、生成された ObjectPlace コマンド一覧を返す。
        /// 絶対座標の丸写しや支持面なしの配置を拒否し、既存固定物・保護域を避けて配置する。
        /// </summary>
        public static List<TerrainEditCommand> ApplyCompoundStamp(
            TerrainEditSession session,
            TerrainEditCompoundStamp stamp,
            double anchorEastM,
            double anchorSouthM,
            float yawDeg,
            string author,
            string commandPrefix, RegionPropCatalog catalog = null)
        {
            if (session == null) throw new ArgumentNullException("session");
            if (stamp == null) throw new ArgumentNullException("stamp");
            var committed = new List<TerrainEditCommand>();
            if (stamp.AlignDownhill)
            {
                double dx = session.SampleAt(anchorEastM-2, anchorSouthM).HeightM - session.SampleAt(anchorEastM+2, anchorSouthM).HeightM;
                double dz = session.SampleAt(anchorEastM, anchorSouthM-2).HeightM - session.SampleAt(anchorEastM, anchorSouthM+2).HeightM;
                if (dx*dx + dz*dz < 1e-6) return committed;
                // Local +S follows the slope, +E follows strike.
                yawDeg = (float)(Math.Atan2(-dx, dz) * 180 / Math.PI);
            }
            var pending = new List<TerrainEditCommand>();
            double rad = yawDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            for (int i = 0; i < stamp.Items.Count; i++)
            {
                TerrainEditCompoundStampItem item = stamp.Items[i];
                double rx = item.OffsetEastM * cos - item.OffsetSouthM * sin;
                double rz = item.OffsetEastM * sin + item.OffsetSouthM * cos;
                double worldE = anchorEastM + rx;
                double worldS = anchorSouthM + rz;

                TerrainEditSample s = session.SampleAt(worldE, worldS);
                if (s.SoilM < item.MinSoilM || !(s.HeightM > 0) || !(item.Scale > 0)) return committed;
                float slope = EstimateSlope(session, worldE, worldS, 2.0);
                if (slope > item.MaxSlope) return committed;
                float yaw = yawDeg + item.YawOffsetDeg;
                if (catalog != null)
                {
                    if (!catalog.TryGetProp(item.CatalogId, out var prop)) return committed;
                    var pose = RegionPropPlacementSolver.ResolveSingle(prop, (uint)session.Document.Header.WorldSeed,
                        i, (float)worldE, s.HeightM, (float)worldS, (float)(Math.Atan(slope)*180/Math.PI),
                        scaleOverride: item.Scale, yawOverride: yaw);
                    yaw = pose.YawDeg;
                }
                foreach (var previous in pending)
                {
                    double de = previous.Bounds.CenterEastM - worldE, ds = previous.Bounds.CenterSouthM - worldS;
                    if (de*de + ds*ds < 1) return committed;
                }

                TerrainEditPlacementResolution resolved = ResolvePlacement(
                    session, worldE, worldS, item.EmbedDepthM, item.EmbedAlreadyApplied, 1.0);
                if (!resolved.Accepted) return committed;

                string stableId = TerrainEditDeterministicId.FormatStableEntityId(
                    session.Document.Header.WorldSeed, item.EntityKind, item.CatalogId,
                    resolved.FinalEastM, resolved.FinalSouthM, (uint)(i + 1));

                var cmd = new TerrainEditCommand
                {
                    CommandId = commandPrefix + "-" + stamp.StampId + "-" + i.ToString(CultureInfo.InvariantCulture),
                    Author = author ?? "human",
                    Layer = TerrainEditLayer.Object,
                    Kind = TerrainEditOperationKind.ObjectPlace,
                    Face = TerrainEditSurfaceFace.Ground,
                    RandomSeed = (uint)(i + 1),
                    TargetStableId = stableId,
                    TargetParentRevision = session.BaseWorldFingerprint,
                    Tag = "stamp:" + stamp.StampId,
                    Bounds = TerrainEditBounds.FromCircle(resolved.FinalEastM, resolved.FinalSouthM, 2.0),
                    Parameters = new Dictionary<string, double>(StringComparer.Ordinal)
                    {
                        { "eastM", resolved.FinalEastM },
                        { "southM", resolved.FinalSouthM },
                        { "heightM", resolved.FinalHeightM },
                        { "yawDeg", yaw },
                        { "followGround", 1 },
                        { "groundOffsetM", -resolved.AppliedEmbedM },
                        { "scale", item.Scale },
                        { "locked", 0.0 },
                        { "offsetE", item.OffsetEastM }, { "offsetS", item.OffsetSouthM },
                        { "relativeYaw", item.YawOffsetDeg }, { "minSoil", item.MinSoilM },
                        { "maxSlope", item.MaxSlope }, { "alignDownhill", stamp.AlignDownhill ? 1 : 0 },
                    },
                    StringParameters = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        { "groupId", commandPrefix },
                        { "entityKind", item.EntityKind },
                        { "catalogId", item.CatalogId },
                    },
                };
                pending.Add(cmd);
            }
            return session.CommitGroup(pending, out _) ? pending : committed;
        }

        /// <summary>
        /// 決定論的な世界座標格子で群落（植生または崖下岩屑）を再計算する。
        /// 境界越え・散布順入替で結果が不変、固定物・削除済み例外・保護域を尊重し、同一位置の二重散布を防ぐ。
        /// </summary>
        public static List<TerrainEditScatterPoint> EvaluateDeterministicScatter(
            TerrainEditSession session,
            TerrainEditBounds bounds,
            double spacingM,
            string layerRole,
            string[] speciesMix,
            double cliffFootEastM = double.NaN,
            double cliffFootSouthM = double.NaN, double fadeM = 2, bool preview = false,
            double density = 1, string ruleId = "")
        {
            if (session == null) throw new ArgumentNullException("session");
            double step = Math.Max(1.0, spacingM);
            var mixtures = new List<(TerrainEditCommand command, string[] species)>();
            foreach (var cmd in session.Document.Commands)
            {
                if (!cmd.Enabled || cmd.Kind != TerrainEditOperationKind.VegetationBrush ||
                    cmd.RuleId != ruleId || cmd.GetStringParam("layerRole","") != layerRole) continue;
                var species = cmd.GetStringParam("speciesMix","").Split(new[]{','}, StringSplitOptions.RemoveEmptyEntries);
                if (species.Length > 0) mixtures.Add((cmd,species));
            }
            var results = new List<TerrainEditScatterPoint>();
            var entities = session.ResolveEntities();
            var excludedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < entities.Count; i++)
            {
                excludedIds.Add(entities[i].StableId);
            }
            foreach (var cmd in session.Document.Commands)
            {
                if (cmd.Enabled && cmd.Kind == TerrainEditOperationKind.ObjectDelete)
                    excludedIds.Add(cmd.TargetStableId);
            }

            int minIx = (int)Math.Floor(bounds.MinEastM / step);
            int maxIx = (int)Math.Floor(bounds.MaxEastM / step);
            int minIz = (int)Math.Floor(bounds.MinSouthM / step);
            int maxIz = (int)Math.Floor(bounds.MaxSouthM / step);
            string[] pool = (speciesMix != null && speciesMix.Length > 0) ? speciesMix : new[] { "meadow_grass_a" };
            int seed = session.Document.Header.WorldSeed;

            for (int iz = minIz; iz <= maxIz; iz++)
            for (int ix = minIx; ix <= maxIx; ix++)
            {
                ulong h = TerrainEditDeterministicId.Hash64(
                    seed.ToString(CultureInfo.InvariantCulture) + "|" + ruleId + "|" + layerRole + "|" + ix + "|" + iz);
                double jx = ((h & 0xFFFFUL) / 65535.0) * 0.7 + 0.15;
                double jz = (((h >> 16) & 0xFFFFUL) / 65535.0) * 0.7 + 0.15;
                double e = (ix + jx) * step;
                double s = (iz + jz) * step;
                if (!bounds.Contains(e, s) || e >= bounds.MaxEastM || s >= bounds.MaxSouthM) continue;
                if (session.Document.ProtectionZones.Exists(zone => zone.ContainsHorizontal(e, s))) continue;

                TerrainEditSample sample = session.SampleAt(e, s);
                bool isTalus = string.Equals(layerRole, "talus", StringComparison.OrdinalIgnoreCase);

                double prob;
                float scale;
                if (isTalus)
                {
                    // VGS-012: 崖下は根元に小粒、遠くに大粒（岩屑厚と距離で決定）
                    if (sample.DebrisM < 0.08f) continue;
                    prob = Math.Min(1.0, sample.DebrisM * 1.4);
                    double distFromFoot = !double.IsNaN(cliffFootEastM)
                        ? Math.Sqrt((e - cliffFootEastM) * (e - cliffFootEastM) + (s - cliffFootSouthM) * (s - cliffFootSouthM))
                        : 4.0;
                    // 根元(0m)で 0.35m 級、20m先で 1.6m 級へ単調増加
                    scale = (float)Math.Max(0.25, Math.Min(2.2, 0.35 + distFromFoot * 0.065));
                }
                else
                {
                    // 植生は土厚・湿り・露岩率・VegetationDensityMultiplier に従う
                    if (sample.SoilM < 0.05f || sample.Exposure > 0.75f) continue;
                    prob = Math.Max(0.0, Math.Min(1.0, (sample.SoilM / 0.8) * (0.4 + 0.6 * sample.Wetness) * sample.VegetationDensityMultiplier));
                    scale = (float)(0.75 + (((h >> 32) & 0xFFUL) / 255.0) * 0.55);
                }

                var localPool = pool;
                foreach (var brush in mixtures)
                {
                    double weight = TerrainEditSession.ComputeFalloffWeight(e,s,brush.command.Bounds);
                    if (weight <= 0) continue;
                    prob *= 1 + weight*(brush.command.GetParam("densityMultiplier",1)-1);
                    if (((h >> 32) & 0xff)/256.0 < weight) localPool = brush.species;
                }
                double roll = ((h >> 40) & 0xFFFFUL) / 65535.0;
                if (roll >= Math.Min(1, prob * density)) continue;

                string species = localPool[(int)((h >> 56) % (ulong)localPool.Length)];
                string stableId = TerrainEditDeterministicId.FormatStableEntityId(seed, layerRole, ruleId, e, s, (uint)(h & 0xFFFFFFFFUL));
                if (excludedIds.Contains(stableId)) continue;

                // 既存のアクティブ個体との二重配置・重複を防止
                bool overlapsExisting = false;
                for (int k = 0; k < entities.Count; k++)
                {
                    if (entities[k].Excluded) continue;
                    double dx = entities[k].EastM - e;
                    double dz = entities[k].SouthM - s;
                    if (dx * dx + dz * dz < 0.64)
                    {
                        overlapsExisting = true;
                        break;
                    }
                }
                if (overlapsExisting) continue;

                double edge = Math.Min(Math.Min(e - bounds.MinEastM, bounds.MaxEastM - e),
                    Math.Min(s - bounds.MinSouthM, bounds.MaxSouthM - s));
                double u = fadeM > 0 ? Math.Min(1, edge / fadeM) : 1;
                results.Add(new TerrainEditScatterPoint
                {
                    StableId = stableId,
                    PreviewWeight = (float)(u*u*(3 - 2*u)),
                    OwnsCollider = !preview,
                    RuleId = ruleId,
                    SpeciesId = species,
                    LayerRole = layerRole,
                    EastM = e,
                    SouthM = s,
                    HeightM = sample.HeightM,
                    Scale = scale,
                    YawDeg = (float)(((h >> 24) & 0xFFUL) / 255.0 * 360.0),
                });
            }
            return results;
        }

        public static TerrainEditCompoundStamp ReadStamp(TerrainEditSession session, string group)
        {
            var stamp = new TerrainEditCompoundStamp();
            foreach (var cmd in session.Document.Commands)
            {
                if (!cmd.Enabled || cmd.Kind != TerrainEditOperationKind.ObjectPlace ||
                    !cmd.Tag.StartsWith("stamp:", StringComparison.Ordinal) ||
                    cmd.GetStringParam("groupId", "") != group) continue;
                stamp.StampId = cmd.Tag.Substring(6);
                stamp.AlignDownhill = cmd.GetParam("alignDownhill", 0) > 0;
                stamp.Items.Add(new TerrainEditCompoundStampItem
                {
                    CatalogId = cmd.GetStringParam("catalogId", ""), EntityKind = cmd.GetStringParam("entityKind", ""),
                    OffsetEastM = cmd.GetParam("offsetE", 0), OffsetSouthM = cmd.GetParam("offsetS", 0),
                    YawOffsetDeg = (float)cmd.GetParam("relativeYaw", 0), Scale = (float)cmd.GetParam("scale", 1),
                    MinSoilM = (float)cmd.GetParam("minSoil", 0), MaxSlope = (float)cmd.GetParam("maxSlope", 1.2),
                    EmbedDepthM = -(float)cmd.GetParam("groundOffsetM", 0)
                });
            }
            return stamp;
        }

        // Snap a local socket to an explicit world-space connection, retaining ground contact.
        public static bool SnapToSocket(TerrainEditSession session, string id, string operation, string author,
            double localEast, double localSouth, double targetEast, double targetSouth, float yawDeg, out string conflict)
        {
            var e = session.ResolveEntities().Find(v => v.StableId == id && !v.Excluded);
            if (e == null) { conflict = "Missing socket owner"; return false; }
            double a = yawDeg*Math.PI/180;
            double x = targetEast - e.Scale*(Math.Cos(a)*localEast-Math.Sin(a)*localSouth);
            double z = targetSouth - e.Scale*(Math.Sin(a)*localEast+Math.Cos(a)*localSouth);
            return TransformSelection(session,new[]{id},operation,author,x-e.EastM,z-e.SouthM,yawDeg-e.YawDeg,1,false,out conflict);
        }

        // Pivot is the first selected object. Only explicit duplication may copy a locked object.
        public static bool TransformSelection(TerrainEditSession session, IList<string> ids, string operation,
            string author, double east, double south, float yaw, float scale, bool duplicate, out string conflict)
        {
            conflict = "Missing selection or invalid scale";
            if (ids == null || ids.Count == 0 || !(scale > 0)) return false;
            var selected = new HashSet<string>(ids, StringComparer.Ordinal);
            var all = session.ResolveEntities();
            var pivot = all.Find(e => e.StableId == ids[0] && !e.Excluded);
            if (pivot == null || selected.Count != ids.Count) return false;
            var edits = new List<TerrainEditCommand>();
            double cos = Math.Cos(yaw*Math.PI/180)*scale, sin = Math.Sin(yaw*Math.PI/180)*scale;
            foreach (string id in ids)
            {
                var e = all.Find(v => v.StableId == id && !v.Excluded);
                if (e == null || (e.Locked && !duplicate)) { conflict = "Missing or fixed: " + id; return false; }
                double dx = e.EastM - pivot.EastM, dz = e.SouthM - pivot.SouthM;
                double x = pivot.EastM + east + cos*dx - sin*dz, z = pivot.SouthM + south + sin*dx + cos*dz;
                bool Near(double a, double b) => (a-x)*(a-x)+(b-z)*(b-z) < 1;
                if (session.Document.ProtectionZones.Exists(p => p.ContainsHorizontal(x,z)) ||
                    all.Exists(v => !v.Excluded && (duplicate || !selected.Contains(v.StableId)) && Near(v.EastM,v.SouthM)) ||
                    edits.Exists(c => Near(c.GetParam("eastM",0),c.GetParam("southM",0))))
                { conflict = "Occupied: " + id; return false; }
                var surface = session.SampleAt(x,z);
                if (!(surface.HeightM > 0)) { conflict = "Unsupported: " + id; return false; }
                float offset = e.HeightM - session.SampleAt(e.EastM,e.SouthM).HeightM;
                edits.Add(new TerrainEditCommand
                {
                    CommandId = operation + "/" + id, Author = author, Layer = TerrainEditLayer.Object,
                    Kind = duplicate ? TerrainEditOperationKind.ObjectPlace : TerrainEditOperationKind.ObjectTransform,
                    TargetStableId = duplicate ? operation + "/" + id : id, TargetParentRevision = session.BaseWorldFingerprint,
                    Tag = operation, Face = surface.SurfaceFace,
                    Bounds = new TerrainEditBounds(Math.Min(x,e.EastM)-1, Math.Max(x,e.EastM)+1,
                        Math.Min(z,e.SouthM)-1, Math.Max(z,e.SouthM)+1),
                    Parameters = { ["eastM"]=x, ["southM"]=z, ["heightM"]=surface.HeightM+offset,
                        ["followGround"]=1, ["groundOffsetM"]=offset, ["scale"]=e.Scale*scale, ["yawDeg"]=e.YawDeg+yaw,
                        ["deltaEastM"]=x-e.EastM, ["deltaSouthM"]=z-e.SouthM, ["deltaYawDeg"]=yaw, ["scaleFactor"]=scale },
                    StringParameters = { ["entityKind"]=e.EntityKind, ["catalogId"]=e.CatalogId, ["groupId"]=operation }
                });
            }
            return session.CommitGroup(edits, out conflict);
        }

        private static float EstimateSlope(TerrainEditSession session, double eastM, double southM, double stepM)
        {
            float hxp = session.SampleAt(eastM + stepM, southM).HeightM;
            float hxm = session.SampleAt(eastM - stepM, southM).HeightM;
            float hzp = session.SampleAt(eastM, southM + stepM).HeightM;
            float hzm = session.SampleAt(eastM, southM - stepM).HeightM;
            double gx = (hxp - hxm) / (2.0 * stepM);
            double gz = (hzp - hzm) / (2.0 * stepM);
            return (float)Math.Sqrt(gx * gx + gz * gz);
        }
    }
}
