using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Vastcore.RegionMap.TerrainEditor
{
    /// <summary>
    /// 編集前の基準世界を読み取る非破壊アダプタ。元地形配列を一切変更しない。
    /// </summary>
    public interface ITerrainEditWorldAdapter
    {
        int WorldSeed { get; }
        float RegionSizeKm { get; }
        string GeneratorVersion { get; }
        string BaseWorldFingerprint { get; }
        TerrainEditSample SampleBaseAt(double eastM, double southM);
    }

    /// <summary>
    /// 既存の RegionData / RegionChunkBuilder / RegionSurfaceState から任意の世界座標（倍精度m）の基準地表を読むアダプタ。
    /// チャンク読込順・Floating Origin に依存しない純関数として振る舞う。
    /// </summary>
    public sealed class RegionTerrainEditWorldAdapter : ITerrainEditWorldAdapter
    {
        // Editor callbacks scope the legacy region sampler settings, including failed imports.
        public sealed class EditorSampling : IDisposable
        {
            private readonly float _relief=RegionChunkBuilder.ExtraRelief;
            private readonly Func<double,double,float> _mask=RegionChunkBuilder.ReliefMask;
            public EditorSampling(RegionData region,float relief)
            {
                if(!(relief>=0 && relief<=3)) throw new ArgumentOutOfRangeException(nameof(relief));
                RegionChunkBuilder.ReliefMask=relief>0 && region!=null ?
                    RegionChunkBuilder.DevelopmentReliefMask(region.Development) : null;
                RegionChunkBuilder.ExtraRelief=relief;
            }
            public void Dispose()
            {
                RegionChunkBuilder.ExtraRelief=_relief;
                RegionChunkBuilder.ReliefMask=_mask;
            }
        }
        private readonly RegionData _region;
        private readonly RegionDetailGroundSampler _sampler;
        private readonly string _fingerprint;

        public int WorldSeed => _region.Spec.Seed;
        public int Resolution => _region.Resolution;
        public bool Modern => _region.Spec.ModernDevelopment;
        public float Relief { get; } = RegionChunkBuilder.ExtraRelief;
        public float RegionSizeKm => _region.SizeKm;
        public string GeneratorVersion => "RegionGenerator/v1+RegionSurfaceState/v1";
        public string BaseWorldFingerprint => _fingerprint;

        public RegionTerrainEditWorldAdapter(RegionData region)
        {
            _region = region ?? throw new ArgumentNullException("region");
            _sampler = new RegionDetailGroundSampler(region, 2f);
            _fingerprint = ComputeFingerprint(region, _sampler);
        }

        private static string ComputeFingerprint(RegionData region, RegionDetailGroundSampler sampler)
        {
            var sb = new StringBuilder();
            sb.Append("seed=").Append(region.Spec.Seed.ToString(CultureInfo.InvariantCulture));
            sb.Append("|res=").Append(region.Resolution.ToString(CultureInfo.InvariantCulture));
            sb.Append("|km=").Append(region.SizeKm.ToString("F2", CultureInfo.InvariantCulture));
            // 決定論的な代表5点（Seed 49 X30.2 Y77.5 付近を含む）の基準標高を織り込む
            double[,] probes =
            {
                { 77200.0, 198400.0 },
                { 77312.0, 198400.0 },
                { 77392.0, 198400.0 },
                { 79020.0, 201216.0 },
                { 128000.0, 128000.0 },
            };
            for (int i = 0; i < probes.GetLength(0); i++)
            {
                double e = Math.Min(region.SizeKm * 1000.0 - 1.0, probes[i, 0]);
                double s = Math.Min(region.SizeKm * 1000.0 - 1.0, probes[i, 1]);
                float h = sampler.UneditedHeightAt(e, s);
                sb.Append('|').Append(Math.Round(h, 3).ToString("F3", CultureInfo.InvariantCulture));
            }
            return "world_" + TerrainEditDeterministicId.Hash64(sb.ToString()).ToString("x16", CultureInfo.InvariantCulture);
        }

        // Trace existing drainage only. Never rewrite the regional water graph.
        internal bool CrossesWatershed(TerrainEditBounds b)
        {
            var next = _region.Downstream;
            if (next == null) return false;
            int n = _region.Resolution;
            int Cell(double v) => Math.Max(0, Math.Min(n-1,(int)Math.Floor(v/_region.CellMeters)));
            int outlet = -1;
            for (int z=Cell(b.MinSouthM-b.MarginM); z<=Cell(b.MaxSouthM+b.MarginM); z++)
            for (int x=Cell(b.MinEastM-b.MarginM); x<=Cell(b.MaxEastM+b.MarginM); x++)
            {
                int i=z*n+x;
                if (_region.Height[i]<=0) continue;
                for (int k=0; k<next.Length && next[i]>=0 && next[i]!=i && _region.Height[next[i]]>0; k++)
                    i=next[i];
                if (outlet>=0 && outlet!=i) return true;
                outlet=i;
            }
            return false;
        }

        internal RegionDetailGroundSampler Ground => _sampler;
        internal bool IsWater(double x, double z)
        {
            int n=_region.Resolution;
            uint seed=unchecked((uint)_region.Spec.Seed*1597334677u+3812015801u);
            RegionChunkBuilder.WarpDetailPoint(x,z,_region.CellMeters,seed,out float u,out float v);
            return RegionChunkBuilder.SampleCoarseHeight(_region.Height,n,u,v)<=0 ||
                RegionChunkBuilder.SampleCoarseBilinear(_region.LakeDepth,n,u,v)>0.05f ||
                RegionChunkBuilder.SampleCoarseBilinear(_region.Flow,n,u,v)>RegionGenerator.RiverThreshold(_region);
        }

        public TerrainEditSample SampleBaseAt(double eastM, double southM)
        {
            RegionSurfaceState state = RegionSurfaceState.EvaluateAt(
                _region, eastM, southM, _sampler.UneditedHeightAt, out _);
            float h = _sampler.UneditedHeightAt(eastM, southM);
            return new TerrainEditSample
            {
                EastM = eastM,
                SouthM = southM,
                IsWater = IsWater(eastM,southM),
                BaseHeightM = h,
                HeightM = h,
                BedrockM = state.Bedrock,
                SoilM = state.Soil,
                DebrisM = state.Debris,
                Exposure = state.Exposure,
                Wetness = state.Wetness,
                Lithology = state.Lithology,
                VegetationDensityMultiplier = 1f,
                SurfaceFace = TerrainEditSurfaceFace.Ground,
                LastCommandId = "",
            };
        }
    }

    /// <summary>任意の世界座標 1 点における編集後（または基準）の地表評価結果。</summary>
    public struct TerrainEditSample
    {
        public double EastM;
        public double SouthM;
        public bool IsWater;
        public float BaseHeightM;
        public float HeightM;
        public float BedrockM;
        public float SoilM;
        public float DebrisM;
        public float Exposure;
        public float Wetness;
        public RegionLithologyWeights Lithology;
        public float VegetationDensityMultiplier;
        public TerrainEditSurfaceFace SurfaceFace;
        public string LastCommandId;

        public float HeightDeltaM => HeightM - BaseHeightM;
    }

    /// <summary>指定線分に沿った断面評価結果。</summary>
    public sealed class TerrainEditCrossSection
    {
        public double StartEastM;
        public double StartSouthM;
        public double EndEastM;
        public double EndSouthM;
        public int Revision;
        public List<TerrainEditSample> Samples = new List<TerrainEditSample>();
    }

    /// <summary>観測結果（指定範囲の現在地表と個体・保護域スナップショット）。</summary>
    public sealed class TerrainEditObservation
    {
        public string DocumentId = "";
        public int Revision;
        public string BaseWorldFingerprint = "";
        public TerrainEditBounds Bounds;
        public List<TerrainEditSample> Samples = new List<TerrainEditSample>();
        public List<TerrainEditStableEntity> Entities = new List<TerrainEditStableEntity>();
        public List<TerrainEditProtectionZone> ProtectionZones = new List<TerrainEditProtectionZone>();
        public List<RegionChunkId> AffectedChunks = new List<RegionChunkId>();
    }

    /// <summary>仮適用・確定時の検査レポート。</summary>
    public sealed class TerrainEditInspectionReport
    {
        public bool Passed = true;
        public bool DuplicateCommandBlocked;
        public bool ParentVersionMismatch;
        public bool StaleAsyncRejected;
        public int OutOfBoundsChanges;
        public bool CrossesWatershed;
        public int LockedEntityDisplacements;
        public int ProtectionViolations;
        public TerrainEditBounds DirtyBounds;
        public List<RegionChunkId> AffectedChunks = new List<RegionChunkId>();
        public List<string> Messages = new List<string>();

        public void AddFailure(string message)
        {
            Passed = false;
            Messages.Add(message);
        }
    }

    /// <summary>仮適用（Preview）の結果。確定前のセッション状態は変更しない。</summary>
    public sealed class TerrainEditPreviewResult
    {
        public TerrainEditCommand Command;
        public List<TerrainEditCommand> Members;
        public TerrainEditInspectionReport Inspection;
        public float MaxHeightDeltaM;
        public float MaxSoilDeltaM;
        public float MaxExposureDelta;
        public float MaxVegetationDelta;
    }

    /// <summary>非同期計算の結果が最新世代と一致するかを判定するトークン。</summary>
    public struct TerrainEditAsyncToken
    {
        public string DocumentId;
        public int ExpectedRevision;
        public string WorldFingerprint;
        internal Guid LoadId;
        internal long Request;
    }

    /// <summary>
    /// 人間UIとAIエージェントが共通で呼び出す編集セッション。
    /// 観測 → 仮適用 → 検査 → 確定 → 部分取消/再実行 → 保存再読込 を統一経路で提供する。
    /// </summary>
    public sealed class TerrainEditSession
    {
        private readonly ITerrainEditWorldAdapter _world;
        private TerrainEditDocument _doc;
        private readonly Dictionary<string, int> _commandIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Guid _loadId = Guid.NewGuid();
        private long _lastRequest;

        public TerrainEditDocument Document => _doc;
        public int Revision => _doc.Revision;
        public string BaseWorldFingerprint => _world.BaseWorldFingerprint;

        public TerrainEditSession(ITerrainEditWorldAdapter world, TerrainEditDocument document = null)
        {
            _world = world ?? throw new ArgumentNullException("world");
            if (document == null)
            {
                _doc = new TerrainEditDocument
                {
                    DocumentId = "vte_" + world.WorldSeed.ToString(CultureInfo.InvariantCulture),
                    Header = new TerrainEditVersionHeader
                    {
                        WorldSeed = world.WorldSeed,
                        Resolution = (world as RegionTerrainEditWorldAdapter)?.Resolution ?? 0,
                        Modern = (world as RegionTerrainEditWorldAdapter)?.Modern ?? false,
                        Relief = (world as RegionTerrainEditWorldAdapter)?.Relief ?? -1,
                        RegionSizeKm = world.RegionSizeKm,
                        GeneratorVersion = world.GeneratorVersion,
                        ParentRevision = world.BaseWorldFingerprint,
                        BaseWorldFingerprint = world.BaseWorldFingerprint,
                    },
                    Revision = 0,
                };
            }
            else
            {
                ValidateDocumentHeader(document, world);
                _doc = document.Clone();
                RebuildIndices();
            }
            RestoreHistory();
        }

        private void RestoreHistory()
        {
            if (_doc.UndoHistory == null && _doc.RedoHistory == null)
            {
                _doc.UndoHistory = new List<List<string>>();
                _doc.RedoHistory = new List<List<string>>();
                foreach (var c in _doc.Commands)
                    if (c.Enabled) _doc.UndoHistory.Add(new List<string> { c.CommandId });
                return;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Check(List<List<string>> groups, bool enabled)
            {
                if (groups == null) throw new FormatException("Incomplete edit history.");
                foreach (var group in groups)
                foreach (var id in group)
                    if (!_commandIndexById.TryGetValue(id, out int i) ||
                        _doc.Commands[i].Enabled != enabled || !seen.Add(id))
                        throw new FormatException("Invalid history entry: " + id);
            }
            Check(_doc.UndoHistory, true);
            Check(_doc.RedoHistory, false);
            foreach (var c in _doc.Commands)
                if (c.Enabled && !seen.Contains(c.CommandId))
                    throw new FormatException("Missing history entry: " + c.CommandId);
        }

        private static void ValidateDocumentHeader(TerrainEditDocument doc, ITerrainEditWorldAdapter world)
        {
            if (doc.Header == null)
                throw new InvalidOperationException("TerrainEditDocument.Header is required.");
            var supported = new TerrainEditVersionHeader();
            if (doc.Header.SchemaVersion != TerrainEditVersionHeader.CurrentSchemaVersion ||
                doc.Header.ConfigVersion != supported.ConfigVersion ||
                doc.Header.AssetVersion != supported.AssetVersion ||
                doc.Header.GeneratorVersion != world.GeneratorVersion ||
                doc.Header.RegionSizeKm != world.RegionSizeKm)
                throw new InvalidOperationException("Incompatible terrain edit schema, config, assets, generator or region size.");
            if (world is RegionTerrainEditWorldAdapter actual &&
                (actual.Modern!=doc.Header.Modern || actual.Resolution!=doc.Header.Resolution || actual.Relief!=doc.Header.Relief))
                throw new InvalidOperationException("ParentVersionMismatch: resolution, modern or relief differs");
            if (doc.Header.WorldSeed != world.WorldSeed)
                throw new InvalidOperationException("ParentVersionMismatch: WorldSeed differs (" + doc.Header.WorldSeed + " vs " + world.WorldSeed + ").");
            if (string.IsNullOrWhiteSpace(doc.Header.BaseWorldFingerprint) ||
                !string.Equals(doc.Header.BaseWorldFingerprint, world.BaseWorldFingerprint, StringComparison.Ordinal))
                throw new InvalidOperationException("ParentVersionMismatch: BaseWorldFingerprint differs.");
        }

        private void RebuildIndices()
        {
            _commandIndexById.Clear();
            for (int i = 0; i < _doc.Commands.Count; i++)
            {
                string id = _doc.Commands[i].CommandId;
                if (string.IsNullOrWhiteSpace(id) || _commandIndexById.ContainsKey(id))
                    throw new FormatException("Missing or duplicate command ID: " + id);
                _commandIndexById.Add(id, i);
            }
        }

        public void AddProtectionZone(TerrainEditProtectionZone zone)
        {
            if (zone == null) throw new ArgumentNullException("zone");
            for (int i = 0; i < _doc.ProtectionZones.Count; i++)
            {
                if (string.Equals(_doc.ProtectionZones[i].ProtectionId, zone.ProtectionId, StringComparison.Ordinal))
                    return;
            }
            _doc.ProtectionZones.Add(zone.Clone());
            _doc.Revision++;
        }

        public void RegisterBaseEntity(TerrainEditStableEntity entity)
        {
            if (entity == null) throw new ArgumentNullException("entity");
            if (string.IsNullOrEmpty(entity.StableId))
                entity.StableId = TerrainEditDeterministicId.FormatStableEntityId(
                    _world.WorldSeed, entity.EntityKind, entity.CatalogId, entity.EastM, entity.SouthM);
            for (int i = 0; i < _doc.BaseEntities.Count; i++)
            {
                if (string.Equals(_doc.BaseEntities[i].StableId, entity.StableId, StringComparison.Ordinal))
                    return;
            }
            _doc.BaseEntities.Add(entity.Clone());
        }

        /// <summary>現在の有効コマンドを反映した個体一覧を返す（固定・削除の例外を含む）。</summary>
        private TerrainEditCommand PopulationOrigin(string id) =>
            _doc.Commands.Find(c=>c.TargetStableId==id && c.GetStringParam("sourceSpecies")!="");

        public List<TerrainEditStableEntity> ResolveEntities(TerrainEditCommand previewExtra = null)
        {
            var map = new Dictionary<string, TerrainEditStableEntity>(StringComparer.Ordinal);
            var order = new List<string>();
            var follow = new Dictionary<string, float>(StringComparer.Ordinal);
            for (int i = 0; i < _doc.BaseEntities.Count; i++)
            {
                var e = _doc.BaseEntities[i].Clone();
                map[e.StableId] = e;
                order.Add(e.StableId);
            }

            void ApplyEntityCommand(TerrainEditCommand cmd)
            {
                if (cmd == null || !cmd.Enabled) return;
                // A disabled operation still identifies the generator's base pose in older documents.
                if(!string.IsNullOrEmpty(cmd.TargetStableId) && !map.ContainsKey(cmd.TargetStableId) &&
                   (cmd.Kind==TerrainEditOperationKind.ObjectLock || cmd.Kind==TerrainEditOperationKind.ObjectTransform ||
                    cmd.Kind==TerrainEditOperationKind.ObjectDelete))
                {
                    var origin=cmd.GetStringParam("sourceSpecies")!="" ? cmd : PopulationOrigin(cmd.TargetStableId);
                    if(origin!=null)
                    {
                        var original=new TerrainEditStableEntity { RuleBased=false, StableId=cmd.TargetStableId, CatalogId=origin.GetStringParam("sourceSpecies"),
                            EntityKind=origin.GetStringParam("sourceLayer"), EastM=origin.GetParam("sourceEast",0),
                            SouthM=origin.GetParam("sourceSouth",0), HeightM=(float)origin.GetParam("sourceHeight",0),
                            YawDeg=(float)origin.GetParam("sourceYaw",0), Scale=(float)origin.GetParam("sourceScale",1) };
                        map.Add(original.StableId,original);
                        order.Add(original.StableId);
                    }
                }
                switch (cmd.Kind)
                {
                    case TerrainEditOperationKind.ObjectPlace:
                    {
                        string id = !string.IsNullOrEmpty(cmd.TargetStableId)
                            ? cmd.TargetStableId
                            : TerrainEditDeterministicId.FormatStableEntityId(
                                _world.WorldSeed,
                                cmd.GetStringParam("entityKind", "rock"),
                                cmd.GetStringParam("catalogId", "generic"),
                                cmd.Bounds.CenterEastM,
                                cmd.Bounds.CenterSouthM,
                                cmd.RandomSeed);
                        if (map.TryGetValue(id, out var existing) && existing.Locked) return;
                        var placed = new TerrainEditStableEntity
                        {
                            StableId = id,
                            EntityKind = cmd.GetStringParam("entityKind", "rock"),
                            CatalogId = cmd.GetStringParam("catalogId", "generic"),
                            EastM = cmd.GetParam("eastM", cmd.Bounds.CenterEastM),
                            SouthM = cmd.GetParam("southM", cmd.Bounds.CenterSouthM),
                            HeightM = (float)cmd.GetParam("heightM", _world.SampleBaseAt(cmd.Bounds.CenterEastM, cmd.Bounds.CenterSouthM).HeightM),
                            YawDeg = (float)cmd.GetParam("yawDeg", 0.0),
                            PitchDeg = (float)cmd.GetParam("pitchDeg", 0.0),
                            RollDeg = (float)cmd.GetParam("rollDeg", 0.0),
                            Scale = (float)cmd.GetParam("scale", 1.0),
                            Face = cmd.Face,
                            Locked = cmd.GetParam("locked", 0.0) > 0.5,
                            Excluded = false,
                            RuleBased = false,
                            SourceCommandId = cmd.CommandId,
                        };
                        if (!map.ContainsKey(id)) order.Add(id);
                        map[id] = placed;
                        follow.Remove(id);
                        if (!placed.Locked && cmd.GetParam("followGround", 0) > 0)
                            follow[id] = (float)cmd.GetParam("groundOffsetM", 0);
                        break;
                    }
                    case TerrainEditOperationKind.ObjectTransform:
                    {
                        if (!string.IsNullOrEmpty(cmd.TargetStableId) && map.TryGetValue(cmd.TargetStableId, out var e))
                        {
                            if (e.Locked) return;
                            e.EastM += cmd.GetParam("deltaEastM", 0.0);
                            e.SouthM += cmd.GetParam("deltaSouthM", 0.0);
                            e.HeightM += (float)cmd.GetParam("deltaHeightM", 0.0);
                            e.PitchDeg += (float)cmd.GetParam("deltaPitchDeg",0);
                            e.RollDeg += (float)cmd.GetParam("deltaRollDeg",0);
                            e.YawDeg += (float)cmd.GetParam("deltaYawDeg", 0.0);
                            e.Scale *= (float)cmd.GetParam("scaleFactor", 1.0);
                            if (cmd.GetParam("followGround", 0) > 0) follow[e.StableId] = (float)cmd.GetParam("groundOffsetM", 0);
                            if (follow.ContainsKey(e.StableId)) follow[e.StableId] += (float)cmd.GetParam("deltaHeightM", 0);
                            e.CatalogId = cmd.GetStringParam("catalogId", e.CatalogId);
                            e.SourceCommandId = cmd.CommandId;
                        }
                        break;
                    }
                    case TerrainEditOperationKind.ObjectLock:
                    {
                        if (!string.IsNullOrEmpty(cmd.TargetStableId) && map.TryGetValue(cmd.TargetStableId, out var e))
                        {
                            e.Locked = cmd.GetParam("locked", 1.0) > 0.5;
                            if (e.Locked && follow.Remove(e.StableId))
                                e.HeightM = (float)cmd.GetParam("fixedHeightM", e.HeightM);
                            if (!e.Locked && cmd.GetParam("followGround", 0) > 0)
                                follow[e.StableId] = (float)cmd.GetParam("groundOffsetM", 0);
                            e.SourceCommandId = cmd.CommandId;
                        }
                        break;
                    }
                    case TerrainEditOperationKind.ObjectDelete:
                    {
                        if (!string.IsNullOrEmpty(cmd.TargetStableId) && map.TryGetValue(cmd.TargetStableId, out var e))
                        {
                            if (e.Locked) return;
                            e.Excluded = true;
                            e.SourceCommandId = cmd.CommandId;
                        }
                        break;
                    }
                }
            }

            for (int i = 0; i < _doc.Commands.Count; i++)
                ApplyEntityCommand(_doc.Commands[i]);
            if (previewExtra != null)
                ApplyEntityCommand(previewExtra);

            var list = new List<TerrainEditStableEntity>(order.Count);
            for (int i = 0; i < order.Count; i++)
            {
                var e = map[order[i]];
                if (follow.TryGetValue(e.StableId, out float offset))
                    e.HeightM = SampleAt(e.EastM, e.SouthM, previewExtra).HeightM + offset;
                list.Add(e);
            }
            return list;
        }

        /// <summary>任意の世界座標（倍精度m）を非破壊で評価する。編集0件なら基準と完全一致。</summary>
        public TerrainEditSample SampleAt(double eastM, double southM, TerrainEditCommand previewExtra = null)
        {
            TerrainEditSample sample = _world.SampleBaseAt(eastM, southM);
            ApplyOverlayToSample(ref sample, previewExtra);
            return sample;
        }

        /// <summary>
        /// RegionChunkBuilder.DetailHeight から再帰なしで呼ぶための高速標高オーバーレイ。
        /// 編集範囲外は O(N) 境界チェックのみで即座に baseHeightM を返す。
        /// </summary>
        public float ApplyOverlayHeight(double eastM, double southM, float baseHeightM)
        {
            if (_doc.Commands.Count == 0) return baseHeightM;
            bool anyHit = false;
            for (int i = 0; i < _doc.Commands.Count; i++)
            {
                TerrainEditCommand c = _doc.Commands[i];
                if (c.Enabled && c.Bounds.ContainsExpanded(eastM, southM)) { anyHit = true; break; }
            }
            if (!anyHit) return baseHeightM;

            var sample = _world.SampleBaseAt(eastM, southM);
            sample.BaseHeightM = sample.HeightM = baseHeightM;
            ApplyOverlayToSample(ref sample, null);
            return Math.Max(0.1f, sample.HeightM);
        }

        /// <summary>既存の RegionSurfaceState に編集オーバーレイ（土厚・岩屑・露出・地質）を非破壊反映する。</summary>
        public void ApplyOverlaySurface(double eastM, double southM, ref RegionSurfaceState state)
        {
            if (_doc.Commands.Count == 0) return;
            var sample = new TerrainEditSample
            {
                EastM = eastM,
                SouthM = southM,
                BaseHeightM = state.Bedrock,
                HeightM = state.Bedrock,
                BedrockM = state.Bedrock,
                SoilM = state.Soil,
                DebrisM = state.Debris,
                Exposure = state.Exposure,
                Wetness = state.Wetness,
                Lithology = state.Lithology,
                VegetationDensityMultiplier = 1f,
                SurfaceFace = TerrainEditSurfaceFace.Ground,
                LastCommandId = "",
            };
            ApplyOverlayToSample(ref sample, null);
            state.Bedrock = sample.BedrockM;
            state.Soil = sample.SoilM;
            state.Debris = sample.DebrisM;
            state.Exposure = sample.Exposure;
            state.Wetness = sample.Wetness;
            state.Lithology = sample.Lithology;
        }

        /// <summary>
        /// 指定世界座標における植生密度倍率（既定 1.0）と岩盤露出の上書き有無を軽量に返す。
        /// 編集範囲外は境界チェックのみで即座に (vegMul=1, forceRock=false, touched=false) を返す。
        /// </summary>
        public bool TrySampleSurfaceAndVegetationMask(
            double eastM, double southM,
            out float exposureDelta, out float soilDelta, out float debrisDelta, out float vegetationDensityMul)
        {
            exposureDelta = 0f;
            soilDelta = 0f;
            debrisDelta = 0f;
            vegetationDensityMul = 1f;
            if (_doc.Commands.Count == 0) return false;

            bool anyHit = false;
            for (int i = 0; i < _doc.Commands.Count; i++)
            {
                TerrainEditCommand c = _doc.Commands[i];
                if (c.Enabled && c.Bounds.ContainsExpanded(eastM, southM)) { anyHit = true; break; }
            }
            if (!anyHit) return false;

            var original = _world.SampleBaseAt(eastM, southM);
            var sample = original;
            ApplyOverlayToSample(ref sample, null);
            exposureDelta = sample.Exposure - original.Exposure;
            soilDelta = sample.SoilM - original.SoilM;
            debrisDelta = sample.DebrisM - original.DebrisM;
            vegetationDensityMul = RegionNoise.Clamp01(sample.VegetationDensityMultiplier);
            return true;
        }

        /// <summary>指定世界座標における植生密度倍率のみを返す（範囲外は 1.0f）。</summary>
        public float SampleVegetationDensityMultiplier(double eastM, double southM)
        {
            if (TrySampleSurfaceAndVegetationMask(eastM, southM, out float expDelta, out _, out _, out float vegMul))
            {
                // 岩棚などで強く露岩した箇所は植生密度も自動で下げる
                if (expDelta >= 0.35f)
                    return 0f;
                return RegionNoise.Clamp01(vegMul);
            }
            return 1f;
        }

        internal RegionTerrainEditWorldAdapter RegionAdapter => _world as RegionTerrainEditWorldAdapter;
        internal TerrainEditSample BaseSample(double east, double south) => _world.SampleBaseAt(east,south);

        private void ApplyOverlayToSample(ref TerrainEditSample sample, TerrainEditCommand previewExtra)
        {
            for (int i = 0; i < _doc.Commands.Count; i++)
            {
                TerrainEditCommand cmd = _doc.Commands[i];
                if (!cmd.Enabled) continue;
                ApplySurfaceCommand(ref sample, cmd, i);
            }
            if (previewExtra != null && previewExtra.Enabled)
                ApplySurfaceCommand(ref sample, previewExtra, _doc.Commands.Count);
        }

        private void ApplySurfaceCommand(ref TerrainEditSample sample, TerrainEditCommand cmd, int index,
            Dictionary<(double,double,int),float> cache = null)
        {
            if (!cmd.Bounds.ContainsExpanded(sample.EastM, sample.SouthM))
                return;

            if (IsReserved(sample.EastM,sample.SouthM)) return;
            // 保護域チェック：AllowVegetationOnly 以外の保護域では地形・地質変更を遮断する
            for (int i = 0; i < _doc.ProtectionZones.Count; i++)
            {
                TerrainEditProtectionZone z = _doc.ProtectionZones[i];
                if (!z.ContainsHorizontal(sample.EastM, sample.SouthM)) continue;
                if (z.AllowVegetationOnly && cmd.Layer == TerrainEditLayer.Vegetation) continue;
                return;
            }

            double weight = ComputeFalloffWeight(sample.EastM, sample.SouthM, cmd.Bounds);
            if (weight <= 0.0) return;

            switch (cmd.Kind)
            {
                case TerrainEditOperationKind.Sculpt:
                case TerrainEditOperationKind.GeologicalLedge:
                {
                    float? neighbor = null;
                    if (cmd.Kind == TerrainEditOperationKind.Sculpt &&
                        string.Equals(cmd.GetStringParam("sculptMode",""),"smooth",StringComparison.OrdinalIgnoreCase))
                    {
                        if (cache == null) cache = new Dictionary<(double,double,int),float>();
                        float Prior(double x,double z)
                        {
                            if (cache.TryGetValue((x,z,index),out float previous)) return previous;
                            var nearby = BaseSample(x,z);
                            for (int i=0; i<index; i++)
                                if (_doc.Commands[i].Enabled) ApplySurfaceCommand(ref nearby,_doc.Commands[i],i,cache);
                            return cache[(x,z,index)] = nearby.HeightM;
                        }
                        double e=sample.EastM, s=sample.SouthM;
                        neighbor = (Prior(e-2,s)+Prior(e+2,s)+Prior(e,s-2)+Prior(e,s+2))*0.25f;
                    }
                    TerrainEditGeologyAndDig.ApplyExtendedSurface(ref sample, cmd, weight, neighbor);
                    break;
                }
                case TerrainEditOperationKind.SoilDebris:
                {
                    float soilDelta = (float)(cmd.GetParam("soilDeltaM", 0.0) * weight);
                    float debrisDelta = (float)(cmd.GetParam("debrisDeltaM", 0.0) * weight);
                    sample.SoilM = Math.Max(0f, Math.Min(RegionSurfaceState.MaxSoilMeters, sample.SoilM + soilDelta));
                    sample.DebrisM = Math.Max(0f, Math.Min(RegionSurfaceState.MaxDebrisMeters, sample.DebrisM + debrisDelta));
                    sample.HeightM += debrisDelta * 0.5f + soilDelta * 0.5f;
                    sample.Wetness = RegionNoise.Clamp01(sample.Wetness + soilDelta*0.15f + debrisDelta*0.06f);
                    sample.Exposure = RegionNoise.Clamp01(sample.Exposure - (soilDelta + debrisDelta) * 0.4f);
                    sample.LastCommandId = cmd.CommandId;
                    break;
                }
                case TerrainEditOperationKind.VegetationBrush:
                case TerrainEditOperationKind.VegetationMask:
                {
                    if (cmd.GetStringParam("populationLayer")!="" || cmd.GetStringParam("speciesMix", "").Length != 0) break; // scoped to one population
                    float targetMul = (float)cmd.GetParam("densityMultiplier", 1.0);
                    sample.VegetationDensityMultiplier = sample.VegetationDensityMultiplier + (targetMul - sample.VegetationDensityMultiplier) * (float)weight;
                    sample.LastCommandId = cmd.CommandId;
                    break;
                }
            }
        }

        internal static double ComputeFalloffWeight(double eastM, double southM, TerrainEditBounds bounds)
        {
            double cx = bounds.CenterEastM;
            double cz = bounds.CenterSouthM;
            double rx = Math.Max(1e-6, 0.5 * bounds.WidthM + bounds.MarginM);
            double rz = Math.Max(1e-6, 0.5 * bounds.DepthM + bounds.MarginM);
            double nx = (eastM - cx) / rx;
            double nz = (southM - cz) / rz;
            double d = Math.Sqrt(nx * nx + nz * nz);
            if (d >= 1.0) return 0.0;
            // 滑らかな cosine / smoothstep 減衰。境界で厳密に 0（範囲外の変化 0 を保証）
            double t = 1.0 - d;
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>1. 観測（Observe）: 指定範囲の現在地表・個体・保護域・影響チャンクを返す。</summary>
        public TerrainEditObservation Observe(TerrainEditBounds bounds, double sampleStepM = 8.0)
        {
            double step = Math.Max(1.0, sampleStepM);
            var obs = new TerrainEditObservation
            {
                DocumentId = _doc.DocumentId,
                Revision = _doc.Revision,
                BaseWorldFingerprint = _world.BaseWorldFingerprint,
                Bounds = bounds,
                AffectedChunks = bounds.GetAffectedChunks(),
            };
            for (double z = bounds.MinSouthM; z <= bounds.MaxSouthM + 1e-6; z += step)
            for (double x = bounds.MinEastM; x <= bounds.MaxEastM + 1e-6; x += step)
                obs.Samples.Add(SampleAt(x, z));

            List<TerrainEditStableEntity> entities = ResolveEntities();
            for (int i = 0; i < entities.Count; i++)
            {
                if (bounds.ContainsExpanded(entities[i].EastM, entities[i].SouthM))
                    obs.Entities.Add(entities[i]);
            }
            for (int i = 0; i < _doc.ProtectionZones.Count; i++)
            {
                if (_doc.ProtectionZones[i].Intersects(bounds))
                    obs.ProtectionZones.Add(_doc.ProtectionZones[i].Clone());
            }
            return obs;
        }

        /// <summary>指定線分に沿った断面をサンプリングする（例: Seed 49 東77200〜77392m・南198400m）。</summary>
        public TerrainEditCrossSection SampleCrossSection(
            double startEastM, double startSouthM, double endEastM, double endSouthM, int sampleCount)
        {
            int count = Math.Max(2, sampleCount);
            var section = new TerrainEditCrossSection
            {
                StartEastM = startEastM,
                StartSouthM = startSouthM,
                EndEastM = endEastM,
                EndSouthM = endSouthM,
                Revision = _doc.Revision,
            };
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / (count - 1);
                double e = startEastM + (endEastM - startEastM) * t;
                double s = startSouthM + (endSouthM - startSouthM) * t;
                section.Samples.Add(SampleAt(e, s));
            }
            return section;
        }

        /// <summary>3. 検査（Inspect）: 親版一致・二重適用・保護域/固定物侵害・範囲外変化を検証する。</summary>
        public bool IsReserved(double east,double south)
        {
            foreach(var c in _doc.Commands)
            {
                if (!c.Enabled || c.Kind!=TerrainEditOperationKind.ProtectionZone) continue;
                double dx=c.Bounds.CenterEastM-east,dz=c.Bounds.CenterSouthM-south,r=c.GetParam("radiusM",0);
                if(dx*dx+dz*dz<=r*r) return true;
            }
            return false;
        }

        public TerrainEditInspectionReport Inspect(TerrainEditCommand candidate)
        {
            var report = new TerrainEditInspectionReport();
            if (candidate == null)
            {
                report.AddFailure("Command is null.");
                return report;
            }
            if (string.IsNullOrWhiteSpace(candidate.CommandId))
            {
                report.AddFailure("CommandId is required.");
                return report;
            }

            if (candidate.ExpectedRevision < -1 || candidate.RuleRevision < 0 ||
                (string.IsNullOrWhiteSpace(candidate.RuleId) != (candidate.RuleRevision == 0)))
            {
                report.AddFailure("Invalid edit or rule revision.");
                return report;
            }
            if (candidate.Kind == TerrainEditOperationKind.CompoundStamp ||
                (candidate.Kind == TerrainEditOperationKind.ProtectionZone && candidate.GetParam("radiusM",0)<=0) ||
                candidate.Kind == TerrainEditOperationKind.DigVolume ||
                !Enum.IsDefined(typeof(TerrainEditOperationKind), candidate.Kind))
            {
                report.AddFailure("Unsupported direct command: " + candidate.Kind);
                return report;
            }
            if (candidate.Kind==TerrainEditOperationKind.ProtectionZone &&
                Math.Abs(candidate.GetParam("radiusM",0)*2-Math.Min(candidate.Bounds.WidthM,candidate.Bounds.DepthM))>1e-5)
            {
                report.AddFailure("Reservation radius must match bounds");
                return report;
            }
            string mode = candidate.GetStringParam("ledgeMode", "coupled");
            if (candidate.Kind == TerrainEditOperationKind.GeologicalLedge &&
                mode != "coupled" && mode != "shape" && mode != "exposure")
            {
                report.AddFailure("Unknown ledgeMode: " + mode);
                return report;
            }
            var read = candidate.Bounds;
            double extent = _world.RegionSizeKm * 1000.0;
            if (!(read.MinEastM >= 0 && read.MinSouthM >= 0 && read.MaxEastM <= extent &&
                  read.MaxSouthM <= extent && read.MaxEastM >= read.MinEastM &&
                  read.MaxSouthM >= read.MinSouthM && read.MarginM >= 0 &&
                  candidate.ReadMarginM >= 0 && read.MarginM + candidate.ReadMarginM <= extent))
            {
                report.AddFailure("Invalid terrain bounds.");
                return report;
            }
            report.DirtyBounds = read.Expanded();
            // v1 の marginM は筆の減衰域。参照だけの余白は筆に加えない。
            read.MarginM += candidate.ReadMarginM;
            report.AffectedChunks = read.GetAffectedChunks();
            if (_world is RegionTerrainEditWorldAdapter adapter &&
                (candidate.Kind == TerrainEditOperationKind.Sculpt || candidate.Kind == TerrainEditOperationKind.GeologicalLedge ||
                 candidate.Kind == TerrainEditOperationKind.SoilDebris) && adapter.CrossesWatershed(candidate.Bounds))
            {
                report.CrossesWatershed = true;
                report.Messages.Add("Watershed crossing: discard preview or undo " + candidate.CommandId);
            }
            if (candidate.ExpectedRevision >= 0 && candidate.ExpectedRevision != Revision)
            {
                report.ParentVersionMismatch = true;
                report.AddFailure("Stale edit revision: " + candidate.ExpectedRevision + " != " + Revision);
            }

            // 親版・世界フィンガープリント一致検査
            if (!string.IsNullOrEmpty(candidate.TargetParentRevision) &&
                !string.Equals(candidate.TargetParentRevision, _doc.Header.ParentRevision, StringComparison.Ordinal) &&
                !string.Equals(candidate.TargetParentRevision, _world.BaseWorldFingerprint, StringComparison.Ordinal))
            {
                report.ParentVersionMismatch = true;
                report.AddFailure("ParentVersionMismatch: command target revision does not match active world/parent.");
            }

            // 同一操作の再送検査（冪等性：二重適用 0）
            if (_commandIndexById.ContainsKey(candidate.CommandId))
            {
                report.DuplicateCommandBlocked = true;
                var original = _doc.Commands[_commandIndexById[candidate.CommandId]];
                var normalized = candidate.Clone();
                normalized.Sequence = original.Sequence;
                normalized.Enabled = original.Enabled;
                bool same = TerrainEditJson.SerializeCommand(original) == TerrainEditJson.SerializeCommand(normalized);
                report.AddFailure((same ? "DuplicateCommandBlocked: " : "CommandIdConflict: ") + candidate.CommandId);
            }

            // 固定物の移動・削除侵害検査
            List<TerrainEditStableEntity> beforeEntities = ResolveEntities();
            if ((candidate.Kind == TerrainEditOperationKind.ObjectTransform ||
                 candidate.Kind == TerrainEditOperationKind.ObjectDelete ||
                 candidate.Kind == TerrainEditOperationKind.ObjectPlace) &&
                !string.IsNullOrEmpty(candidate.TargetStableId))
            {
                for (int i = 0; i < beforeEntities.Count; i++)
                {
                    if (string.Equals(beforeEntities[i].StableId, candidate.TargetStableId, StringComparison.Ordinal) &&
                        beforeEntities[i].Locked)
                    {
                        report.LockedEntityDisplacements++;
                        report.AddFailure("LockedEntityProtection: cannot mutate locked entity " + candidate.TargetStableId);
                    }
                }
            }

            // 保護域の侵害検査（オブジェクト配置・削除が保護域の中心内に入る場合）
            if (candidate.Kind == TerrainEditOperationKind.ObjectPlace || candidate.Kind == TerrainEditOperationKind.ObjectDelete)
            {
                double e = candidate.GetParam("eastM", candidate.Bounds.CenterEastM);
                double s = candidate.GetParam("southM", candidate.Bounds.CenterSouthM);
                for (int i = 0; i < _doc.ProtectionZones.Count; i++)
                {
                    if (_doc.ProtectionZones[i].ContainsHorizontal(e, s))
                    {
                        report.ProtectionViolations++;
                        report.AddFailure("ProtectionZoneViolation: " + _doc.ProtectionZones[i].ProtectionId);
                    }
                }
            }

            // 範囲外の変化が 0 であることを周囲 8 点のガードプローブで検証
            TerrainEditBounds ext = candidate.Bounds.Expanded();
            double pad = 2.0;
            double[,] outsideProbes =
            {
                { ext.MinEastM - pad, ext.CenterSouthM },
                { ext.MaxEastM + pad, ext.CenterSouthM },
                { ext.CenterEastM, ext.MinSouthM - pad },
                { ext.CenterEastM, ext.MaxSouthM + pad },
                { ext.MinEastM - pad, ext.MinSouthM - pad },
                { ext.MinEastM - pad, ext.MaxSouthM + pad },
                { ext.MaxEastM + pad, ext.MinSouthM - pad },
                { ext.MaxEastM + pad, ext.MaxSouthM + pad },
            };
            for (int i = 0; i < outsideProbes.GetLength(0); i++)
            {
                double pe = outsideProbes[i, 0];
                double ps = outsideProbes[i, 1];
                TerrainEditSample before = SampleAt(pe, ps);
                TerrainEditSample after = SampleAt(pe, ps, candidate);
                if (Math.Abs(after.HeightM - before.HeightM) > 1e-5f ||
                    Math.Abs(after.SoilM - before.SoilM) > 1e-5f ||
                    Math.Abs(after.DebrisM - before.DebrisM) > 1e-5f ||
                    Math.Abs(after.Exposure - before.Exposure) > 1e-5f ||
                    Math.Abs(after.VegetationDensityMultiplier - before.VegetationDensityMultiplier) > 1e-5f)
                {
                    report.OutOfBoundsChanges++;
                    report.AddFailure("OutOfBoundsChange detected at (" + pe.ToString("F2", CultureInfo.InvariantCulture) + "," + ps.ToString("F2", CultureInfo.InvariantCulture) + ")");
                }
            }

            return report;
        }

        /// <summary>2. 仮適用（Preview）: コミット済み状態を変更せずに影響量と検査結果を返す。</summary>
        public TerrainEditPreviewResult Preview(TerrainEditCommand candidate)
        {
            TerrainEditInspectionReport report = Inspect(candidate);
            var preview = new TerrainEditPreviewResult
            {
                Command = candidate != null ? candidate.Clone() : null,
                Inspection = report,
            };
            if (!report.Passed) return preview;
            preview.Command.ExpectedRevision = Revision;

            TerrainEditBounds ext = candidate.Bounds.Expanded();
            double stepX = Math.Max(1.0, ext.WidthM / 8.0);
            double stepZ = Math.Max(1.0, ext.DepthM / 8.0);
            for (double z = ext.MinSouthM; z <= ext.MaxSouthM + 1e-6; z += stepZ)
            for (double x = ext.MinEastM; x <= ext.MaxEastM + 1e-6; x += stepX)
            {
                TerrainEditSample before = SampleAt(x, z);
                TerrainEditSample after = SampleAt(x, z, candidate);
                preview.MaxHeightDeltaM = Math.Max(preview.MaxHeightDeltaM, Math.Abs(after.HeightM - before.HeightM));
                preview.MaxSoilDeltaM = Math.Max(preview.MaxSoilDeltaM, Math.Abs(after.SoilM - before.SoilM));
                preview.MaxExposureDelta = Math.Max(preview.MaxExposureDelta, Math.Abs(after.Exposure - before.Exposure));
                preview.MaxVegetationDelta = Math.Max(preview.MaxVegetationDelta, Math.Abs(after.VegetationDensityMultiplier - before.VegetationDensityMultiplier));
            }
            return preview;
        }

        /// <summary>4. 確定（Commit）: 検査を通過したコマンドのみ履歴に追加し改訂番号を進める。</summary>
        public bool Commit(TerrainEditCommand candidate, out TerrainEditInspectionReport report)
        {
            if (candidate != null && candidate.Kind == TerrainEditOperationKind.ObjectLock &&
                candidate.GetParam("locked", 1) > 0 && !candidate.Parameters.ContainsKey("fixedHeightM"))
            {
                var target = ResolveEntities().Find(e => e.StableId == candidate.TargetStableId);
                if (target != null)
                {
                    candidate = candidate.Clone();
                    candidate.Parameters["fixedHeightM"] = target.HeightM;
                }
            }
            report = Inspect(candidate);
            if (!report.Passed) return false;

            TerrainEditCommand stored = candidate.Clone();
            stored.Sequence = _doc.Commands.Count + 1;
            stored.Enabled = true;
            int idx = _doc.Commands.Count;
            _doc.Commands.Add(stored);
            _commandIndexById[stored.CommandId] = idx;
            _doc.UndoHistory.Add(new List<string> { stored.CommandId });
            _doc.RedoHistory.Clear();
            _doc.Revision++;
            return true;
        }

        // Stage against a copy. A failed member must leave both history stacks untouched.
        public bool CommitGroup(IReadOnlyList<TerrainEditCommand> members, out string conflict)
        {
            conflict = "Empty selection";
            if (members == null || members.Count == 0) return false;
            var trial = ImportJson(_world, ExportJson());
            var ids = new List<string>();
            foreach (var member in members)
            {
                if (member.ExpectedRevision >= 0 && member.ExpectedRevision != Revision)
                {
                    conflict = "Stale selection";
                    return false;
                }
                var cmd = member.Clone();
                cmd.ExpectedRevision = trial.Revision;
                if (!trial.Commit(cmd, out var report))
                {
                    conflict = string.Join(", ", report.Messages);
                    return false;
                }
                ids.Add(cmd.CommandId);
            }
            var undo = trial.Document.UndoHistory;
            undo.RemoveRange(undo.Count - ids.Count, ids.Count);
            undo.Add(ids);
            _doc = trial.Document;
            RebuildIndices();
            conflict = "";
            return true;
        }

        /// <summary>直近の確定操作を 1 グループ取り消す。</summary>
        public bool HistoryTouches(bool redo,ISet<TerrainEditLayer> layers)
        {
            var groups=redo?_doc.RedoHistory:_doc.UndoHistory;
            if(groups.Count==0) return false;
            foreach(var id in groups[groups.Count-1])
                if(layers.Contains(_doc.Commands[_commandIndexById[id]].Layer)) return true;
            return false;
        }

        public bool Undo()
        {
            return MoveHistory(_doc.UndoHistory, _doc.RedoHistory, false);
        }

        public bool Redo()
        {
            return MoveHistory(_doc.RedoHistory, _doc.UndoHistory, true);
        }

        private bool MoveHistory(List<List<string>> from, List<List<string>> to, bool enabled)
        {
            if (from.Count == 0) return false;
            var group = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            foreach (string id in group) _doc.Commands[_commandIndexById[id]].Enabled = enabled;
            to.Add(group);
            _doc.Revision++;
            return true;
        }

        public bool UndoCommand(string id)
        {
            return !string.IsNullOrWhiteSpace(id) && UndoByFilter(commandId: id) == 1;
        }

        public int UndoByFilter(TerrainEditLayer? layer = null, string author = null, string tag = null,
                                string commandId = null)
        {
            var ids = new List<string>();
            foreach (var c in _doc.Commands)
            {
                if (!c.Enabled || (commandId != null && c.CommandId != commandId)) continue;
                if (layer.HasValue && c.Layer != layer.Value) continue;
                if (!string.IsNullOrEmpty(author) && !string.Equals(c.Author, author, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(tag) && c.Tag != tag) continue;
                ids.Add(c.CommandId);
                c.Enabled = false;
            }
            if (ids.Count == 0) return 0;
            var disabled = new HashSet<string>(ids, StringComparer.Ordinal);
            foreach (var group in _doc.UndoHistory) group.RemoveAll(disabled.Contains);
            _doc.UndoHistory.RemoveAll(group => group.Count == 0);
            _doc.RedoHistory.Add(ids);
            _doc.Revision++;
            return ids.Count;
        }

        /// <summary>非同期評価の開始トークンを発行する。</summary>
        public TerrainEditAsyncToken BeginAsyncEvaluation()
        {
            return new TerrainEditAsyncToken
            {
                DocumentId = _doc.DocumentId,
                ExpectedRevision = _doc.Revision,
                LoadId = _loadId,
                Request = System.Threading.Interlocked.Increment(ref _lastRequest),
                WorldFingerprint = _world.BaseWorldFingerprint,
            };
        }

        /// <summary>非同期評価の結果を受理できるか判定する。世代または世界が古ければ false（旧版混入 0）。</summary>
        public bool TryAcceptAsyncResult(TerrainEditAsyncToken token, out string rejectReason)
        {
            if (!string.Equals(token.DocumentId, _doc.DocumentId, StringComparison.Ordinal))
            {
                rejectReason = "DocumentId mismatch";
                return false;
            }
            if (!string.Equals(token.WorldFingerprint, _world.BaseWorldFingerprint, StringComparison.Ordinal))
            {
                rejectReason = "WorldFingerprint mismatch";
                return false;
            }
            if (token.ExpectedRevision != _doc.Revision)
            {
                rejectReason = "StaleRevision (" + token.ExpectedRevision + " != " + _doc.Revision + ")";
                return false;
            }
            if (token.LoadId != _loadId || token.Request != System.Threading.Interlocked.Read(ref _lastRequest))
            {
                rejectReason = "Superseded evaluation or previous load";
                return false;
            }
            rejectReason = "";
            return true;
        }

        public RegionEcologyInstance[] FilterPopulation(RegionEcologyInstance[] generated,RegionBiomeEcologyProfile profile)
        {
            if(generated==null || generated.Length==0) return generated;
            var placed=ResolveEntities();
            var deleted=new HashSet<string>();
            foreach(var cmd in _doc.Commands)
                if(cmd.Enabled && cmd.Kind==TerrainEditOperationKind.ObjectDelete) deleted.Add(cmd.TargetStableId);
            return Array.FindAll(generated,p=>
            {
                var layer=profile.Layers[p.Layer];
                var id=TerrainEditDeterministicId.FormatStableEntityId(_world.WorldSeed,layer.Id,
                    profile.Id,p.ParentCellX,p.ParentCellZ,p.VariantHash);
                if(deleted.Contains(id) || TerrainEditObjectAndVegetation.Reserved(this,p.East,p.South)) return false;
                double r=Math.Max(0.8,RegionEcologyScatter.Footprint(layer,p.Scale));
                return !placed.Exists(v=>!v.Excluded && (v.StableId==id ||
                    Math.Pow(v.EastM-p.East,2)+Math.Pow(v.SouthM-p.South,2)<r*r));
            });
        }

        public static void ApplyRule(RegionEcologyLayer layer,TerrainEditCommand cmd)
        {
            float Read(string key,float min,float max)
            {
                double value=cmd.GetParam(key,double.NaN);
                if(!(value>=min && value<=max)) throw new InvalidOperationException("Invalid population parameter "+key);
                return (float)value;
            }
            layer.Density=Read("density",0,1);
            layer.SpacingM=Read("spacingM",1,128);
            layer.ClusterRadiusM=Read("clusterRadiusM",0,128);
            layer.KeepOutM=Read("keepOutM",0,128);
        }

        public Func<string,RegionBiomeEcologyProfile> LoadPopulationProfile;
        public List<TerrainEditScatterPoint> Survey(TerrainEditBounds area,string biome,string layer,RegionPropCatalog catalog)
        {
            if(Array.IndexOf(RegionBiomeEcologyProfile.DefaultProfileIds,biome)<0 || area.WidthM>2048 || area.DepthM>2048)
                throw new InvalidOperationException("Invalid survey area or biome");
            var profile=LoadPopulationProfile?.Invoke(biome);
            if(profile==null || !profile.Layers.Exists(l=>l.Id==layer)) throw new InvalidOperationException("Unknown population");
            return TerrainEditObjectAndVegetation.FromEcology(this,area,profile,catalog,layer,profile.Id);
        }

        public static TerrainEditStableEntity ToEntity(TerrainEditScatterPoint p) =>
            new TerrainEditStableEntity { StableId=p.StableId, CatalogId=p.SpeciesId, EntityKind=p.LayerRole,
                EastM=p.EastM, SouthM=p.SouthM, HeightM=p.HeightM, Scale=p.Scale, YawDeg=p.YawDeg };

        // Both interactive input and the command-line bridge pass through this gate.
        public TerrainEditPreviewResult Prepare(TerrainEditCommand source,RegionPropCatalog catalog)
        {
            if(source==null) throw new ArgumentNullException(nameof(source));
            var cmd=source.Clone();
            var kind=cmd.Kind;
            cmd.StringParameters.Remove("sourceSpecies");
            if(cmd.GetStringParam("populationLayer")!="")
            {
                if(kind!=TerrainEditOperationKind.VegetationMask ||
                    Array.IndexOf(RegionBiomeEcologyProfile.DefaultProfileIds,cmd.RuleId)<0 ||
                    LoadPopulationProfile?.Invoke(cmd.RuleId)?.Layers.Exists(l=>l.Id==cmd.GetStringParam("populationLayer"))!=true)
                    throw new InvalidOperationException("Unknown population rule");
                ApplyRule(new RegionEcologyLayer(),cmd);
            }
            if(cmd.ExpectedRevision>=0 && cmd.ExpectedRevision!=Revision) throw new InvalidOperationException("Stale edit revision");
            if(!string.IsNullOrEmpty(cmd.TargetParentRevision) && cmd.TargetParentRevision!=BaseWorldFingerprint)
                throw new InvalidOperationException("World mismatch");
            double x0=cmd.GetParam("pickEastM",cmd.GetParam("startEastM",cmd.Bounds.CenterEastM));
            double z0=cmd.GetParam("pickSouthM",cmd.GetParam("startSouthM",cmd.Bounds.CenterSouthM));
            if(!cmd.Bounds.Contains(x0,z0) || !(x0>=0 && z0>=0 && x0<_world.RegionSizeKm*1000 && z0<_world.RegionSizeKm*1000))
                throw new InvalidOperationException("Pick outside edit bounds");
            var sample=SampleAt(x0,z0);
            string support=FormattableString.Invariant($"terrain/{Math.Floor(x0/2)}/{Math.Floor(z0/2)}/{sample.SurfaceFace}");
            if(cmd.GetStringParam("supportId",support)!=support) throw new InvalidOperationException("Support surface changed");
            cmd.StringParameters["supportId"]=support;
            if(kind==TerrainEditOperationKind.CompoundStamp)
            {
                if(cmd.Layer!=TerrainEditLayer.Object || cmd.ExpectedRevision!=Revision || cmd.TargetParentRevision!=BaseWorldFingerprint ||
                    string.IsNullOrWhiteSpace(cmd.CommandId)) throw new InvalidOperationException("Unversioned stamp");
                var stamp=new TerrainEditCompoundStamp{StampId="selection",AlignDownhill=cmd.GetParam("alignDownhill",0)>0};
                var sourceIds=cmd.GetStringParam("members","").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
                var all=ResolveEntities();
                double pivotX=0,pivotZ=0;
                foreach(var sourceId in sourceIds)
                {
                    var entity=all.Find(e=>!e.Excluded && e.StableId==sourceId);
                    if(entity==null) throw new InvalidOperationException("Missing member: "+sourceId);
                    if(stamp.Items.Count==0) {pivotX=entity.EastM;pivotZ=entity.SouthM;}
                    stamp.Items.Add(new TerrainEditCompoundStampItem {CatalogId=entity.CatalogId,EntityKind=entity.EntityKind,
                        OffsetEastM=entity.EastM-pivotX,OffsetSouthM=entity.SouthM-pivotZ,
                        Scale=entity.Scale,YawOffsetDeg=entity.YawDeg,EmbedDepthM=0});
                }
                if(stamp.Items.Count==0) throw new InvalidOperationException("Empty stamp");
                var scratch=ImportJson(_world,ExportJson());
                var members=TerrainEditObjectAndVegetation.ApplyCompoundStamp(scratch,stamp,x0,z0,0,cmd.Author,cmd.CommandId,catalog);
                if(members.Count==0) throw new InvalidOperationException(stamp.LastPlacement.Describe());
                var report=new TerrainEditInspectionReport();
                foreach(var member in members)
                {
                    member.RuleId=cmd.RuleId;
                    foreach(var chunk in member.Bounds.GetAffectedChunks())
                        if(!report.AffectedChunks.Contains(chunk)) report.AffectedChunks.Add(chunk);
                }
                return new TerrainEditPreviewResult{Command=cmd,Inspection=report,Members=members};
            }
            bool place=kind==TerrainEditOperationKind.ObjectPlace;
            bool move=kind==TerrainEditOperationKind.ObjectTransform;
            bool selection=move || kind==TerrainEditOperationKind.ObjectLock || kind==TerrainEditOperationKind.ObjectDelete;
            var expected=place || selection ? TerrainEditLayer.Object :
                kind==TerrainEditOperationKind.ProtectionZone ? TerrainEditLayer.Protection :
                kind==TerrainEditOperationKind.GeologicalLedge ? TerrainEditLayer.Geology :
                kind==TerrainEditOperationKind.SoilDebris ? TerrainEditLayer.Sediment :
                kind==TerrainEditOperationKind.VegetationBrush || kind==TerrainEditOperationKind.VegetationMask ?
                    TerrainEditLayer.Vegetation : TerrainEditLayer.Terrain;
            if(cmd.Layer!=expected) throw new InvalidOperationException("Tool and layer disagree");
            if(string.IsNullOrEmpty(cmd.TargetParentRevision)) cmd.TargetParentRevision=BaseWorldFingerprint;
            if (place || selection)
            {
                var entities=ResolveEntities();
                var old=entities.Find(e=>e.StableId==cmd.TargetStableId && !e.Excluded);
                if(selection && old!=null && PopulationOrigin(old.StableId) is TerrainEditCommand origin)
                {
                    foreach(string key in new[]{"sourceBiome","sourceLayer","sourceSpecies"})
                        cmd.StringParameters[key]=origin.GetStringParam(key);
                    foreach(string key in new[]{"sourceEast","sourceSouth","sourceHeight","sourceYaw","sourceScale"})
                        cmd.Parameters[key]=origin.GetParam(key,0);
                    cmd.RuleId=origin.RuleId;
                    cmd.RuleRevision=origin.RuleRevision;
                }
                if(selection && old==null && LoadPopulationProfile!=null && !entities.Exists(e=>e.StableId==cmd.TargetStableId))
                {
                    string biome=cmd.GetStringParam("sourceBiome",string.IsNullOrEmpty(cmd.RuleId)?"grassland":cmd.RuleId);
                    string layer=cmd.GetStringParam("sourceLayer","tree");
                    var point=Survey(cmd.Bounds.Expanded(),biome,layer,catalog).Find(p=>p.StableId==cmd.TargetStableId);
                    if(!string.IsNullOrEmpty(point.StableId) && cmd.Bounds.Contains(point.EastM,point.SouthM))
                    {
                        old=ToEntity(point);
                        cmd.RuleId=biome;cmd.RuleRevision=Math.Max(1,cmd.RuleRevision);
                        cmd.StringParameters["sourceBiome"]=biome;
                        cmd.StringParameters["sourceLayer"]=layer;
                        cmd.StringParameters["sourceSpecies"]=point.SpeciesId;
                        cmd.Parameters["sourceEast"]=point.EastM;
                        cmd.Parameters["sourceSouth"]=point.SouthM;
                        cmd.Parameters["sourceHeight"]=point.HeightM;
                        cmd.Parameters["sourceYaw"]=point.YawDeg;
                        cmd.Parameters["sourceScale"]=point.Scale;
                        if(kind==TerrainEditOperationKind.ObjectDelete)
                        { cmd.Parameters["eastM"]=point.EastM;cmd.Parameters["southM"]=point.SouthM; }
                    }
                }
                if(selection && old==null) throw new InvalidOperationException("Missing selection");
                string id=cmd.GetStringParam("catalogId",old?.CatalogId ?? "");
                if(place || move)
                {
                    if(catalog==null || !catalog.TryGetProp(id,out var prop)) throw new InvalidOperationException("Unknown catalog ID: "+id);
                    cmd.StringParameters["domain"]=prop.Domain;
                    cmd.StringParameters["catalogId"]=id;
                    double x=place ? cmd.GetParam("eastM",cmd.Bounds.CenterEastM) : old.EastM+cmd.GetParam("deltaEastM",0);
                    double z=place ? cmd.GetParam("southM",cmd.Bounds.CenterSouthM) : old.SouthM+cmd.GetParam("deltaSouthM",0);
                    if (!cmd.Bounds.Contains(x,z) || (move && !cmd.Bounds.Contains(old.EastM,old.SouthM)))
                        throw new InvalidOperationException("Object outside change bounds");
                    if (place)
                    {
                        var resolved=TerrainEditObjectAndVegetation.ResolvePlacement(this,x,z,0,true);
                        if(!resolved.Accepted) throw new InvalidOperationException(resolved.Describe());
                        if(string.IsNullOrEmpty(cmd.TargetStableId)) cmd.TargetStableId="placed/"+cmd.CommandId;
                        if(entities.Exists(e=>e.StableId==cmd.TargetStableId)) throw new InvalidOperationException("ID already used");
                        cmd.Parameters["heightM"]=resolved.FinalHeightM;
                        cmd.Parameters["followGround"]=cmd.GetParam("locked",0)>0 ? 0 : 1;
                    }
                    else if (SampleAt(x,z).IsWater || TerrainEditObjectAndVegetation.Reserved(this,x,z) ||
                        entities.Exists(e=>e.StableId!=old.StableId && !e.Excluded && Math.Pow(e.EastM-x,2)+Math.Pow(e.SouthM-z,2)<1))
                        throw new InvalidOperationException("Occupied or unsupported target");
                }
            }
            return Preview(cmd);
        }

        public bool Confirm(TerrainEditPreviewResult plan,out TerrainEditInspectionReport report)
        {
            report=new TerrainEditInspectionReport();
            if(plan?.Command==null || plan.Inspection==null || !plan.Inspection.Passed ||
               plan.Command.ExpectedRevision!=Revision || plan.Command.TargetParentRevision!=BaseWorldFingerprint)
            {
                report.AddFailure("Stale or invalid proposal");
                return false;
            }
            if(plan.Members==null) return Commit(plan.Command,out report);
            if(CommitGroup(plan.Members,out var reason)) return true;
            report.AddFailure(reason);
            return false;
        }

        public string ExportJson()
        {
            return TerrainEditJson.SerializeDocument(_doc);
        }

        public static TerrainEditSession ImportJson(ITerrainEditWorldAdapter world, string json)
        {
            TerrainEditDocument doc = TerrainEditJson.DeserializeDocument(json);
            return new TerrainEditSession(world, doc);
        }
    }
}
