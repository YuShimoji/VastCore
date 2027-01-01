using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Vastcore.RegionMap.TerrainEditor
{
    /// <summary>共通編集コマンドが作用する論理層。部分取消（例：植生層だけ取消）の単位になる。</summary>
    public enum TerrainEditLayer : byte
    {
        Terrain = 0,
        Geology = 1,
        Sediment = 2,
        Object = 3,
        Vegetation = 4,
        Protection = 5,
        Diagnostic = 6,
    }

    /// <summary>人とAIが共通で発行する編集操作の種類。</summary>
    public enum TerrainEditOperationKind : byte
    {
        Sculpt = 0,
        GeologicalLedge = 1,
        SoilDebris = 2,
        DigVolume = 3,
        ObjectPlace = 4,
        ObjectTransform = 5,
        ObjectLock = 6,
        ObjectDelete = 7,
        VegetationBrush = 8,
        VegetationMask = 9,
        CompoundStamp = 10,
        ProtectionZone = 11,
    }

    /// <summary>操作対象および評価結果の面区分。高さ場・岩盤・張り出し・壁・天井を区別する。</summary>
    public enum TerrainEditSurfaceFace : byte
    {
        Ground = 0,
        Bedrock = 1,
        Overhang = 2,
        Wall = 3,
        Ceiling = 4,
    }

    /// <summary>保護域の種別。主岩・登り道・見通し・人工物・水系を保護する。</summary>
    public enum TerrainEditProtectionKind : byte
    {
        AnchorRock = 0,
        Trail = 1,
        Sightline = 2,
        Structure = 3,
        Water = 4,
        Custom = 5,
    }

    /// <summary>
    /// 編集ドキュメントの版情報。生成器・設定・素材の版と親版を明示し、別世界・旧版への誤適用を防ぐ。
    /// </summary>
    public sealed class TerrainEditVersionHeader
    {
        public const string CurrentSchemaVersion = "vastcore-terrain-edit/1";

        public string SchemaVersion = CurrentSchemaVersion;
        public string GeneratorVersion = "RegionGenerator/v1";
        public string ConfigVersion = "DS-017/v1";
        public string AssetVersion = "PropCatalog/v1";
        public int WorldSeed;
        public int Resolution;
        public bool Modern;
        public float Relief = -1;
        public float RegionSizeKm = 256f;
        public string ParentRevision = "";
        public string BaseWorldFingerprint = "";

        public TerrainEditVersionHeader Clone()
        {
            return new TerrainEditVersionHeader
            {
                SchemaVersion = SchemaVersion ?? CurrentSchemaVersion,
                GeneratorVersion = GeneratorVersion ?? "",
                ConfigVersion = ConfigVersion ?? "",
                AssetVersion = AssetVersion ?? "",
                WorldSeed = WorldSeed, Resolution = Resolution, Modern = Modern, Relief = Relief,
                RegionSizeKm = RegionSizeKm,
                ParentRevision = ParentRevision ?? "",
                BaseWorldFingerprint = BaseWorldFingerprint ?? "",
            };
        }
    }

    /// <summary>
    /// 倍精度の世界座標（東m・南m）による編集影響範囲。512 m チャンク境界を正確に判定する。
    /// </summary>
    public struct TerrainEditBounds
    {
        public double MinEastM;
        public double MaxEastM;
        public double MinSouthM;
        public double MaxSouthM;
        public double MarginM;

        public TerrainEditBounds(double minEastM, double maxEastM, double minSouthM, double maxSouthM, double marginM = 0.0)
        {
            MinEastM = minEastM <= maxEastM ? minEastM : maxEastM;
            MaxEastM = minEastM <= maxEastM ? maxEastM : minEastM;
            MinSouthM = minSouthM <= maxSouthM ? minSouthM : maxSouthM;
            MaxSouthM = minSouthM <= maxSouthM ? maxSouthM : minSouthM;
            MarginM = marginM > 0.0 ? marginM : 0.0;
        }

        public static TerrainEditBounds FromCircle(double centerEastM, double centerSouthM, double radiusM, double marginM = 0.0)
        {
            double r = radiusM > 0.0 ? radiusM : 0.0;
            return new TerrainEditBounds(centerEastM - r, centerEastM + r, centerSouthM - r, centerSouthM + r, marginM);
        }

        public double CenterEastM => 0.5 * (MinEastM + MaxEastM);
        public double CenterSouthM => 0.5 * (MinSouthM + MaxSouthM);
        public double WidthM => MaxEastM - MinEastM;
        public double DepthM => MaxSouthM - MinSouthM;

        public TerrainEditBounds Expanded()
        {
            return new TerrainEditBounds(
                MinEastM - MarginM,
                MaxEastM + MarginM,
                MinSouthM - MarginM,
                MaxSouthM + MarginM,
                0.0);
        }

        public bool Contains(double eastM, double southM)
        {
            return eastM >= MinEastM && eastM <= MaxEastM &&
                   southM >= MinSouthM && southM <= MaxSouthM;
        }

        public bool ContainsExpanded(double eastM, double southM)
        {
            return eastM >= MinEastM - MarginM && eastM <= MaxEastM + MarginM &&
                   southM >= MinSouthM - MarginM && southM <= MaxSouthM + MarginM;
        }

        public bool Intersects(TerrainEditBounds other)
        {
            return !(MaxEastM < other.MinEastM || MinEastM > other.MaxEastM ||
                     MaxSouthM < other.MinSouthM || MinSouthM > other.MaxSouthM);
        }

        public TerrainEditBounds Union(TerrainEditBounds other)
        {
            return new TerrainEditBounds(
                Math.Min(MinEastM, other.MinEastM),
                Math.Max(MaxEastM, other.MaxEastM),
                Math.Min(MinSouthM, other.MinSouthM),
                Math.Max(MaxSouthM, other.MaxSouthM),
                Math.Max(MarginM, other.MarginM));
        }

        /// <summary>この範囲（マージン含む）が交差する近景 512 m チャンク一覧を決定論的な順で返す。</summary>
        public List<RegionChunkId> GetAffectedChunks(double chunkMeters = 512.0, RegionChunkRing ring = RegionChunkRing.Near)
        {
            var result = new List<RegionChunkId>();
            if (chunkMeters <= 0.0) return result;
            TerrainEditBounds ext = Expanded();
            int minX = (int)Math.Floor(ext.MinEastM / chunkMeters);
            int maxX = (int)Math.Floor(ext.MaxEastM / chunkMeters);
            int minZ = (int)Math.Floor(ext.MinSouthM / chunkMeters);
            int maxZ = (int)Math.Floor(ext.MaxSouthM / chunkMeters);
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
                result.Add(new RegionChunkId(ring, x, z));
            return result;
        }
    }

    /// <summary>主岩・登り道・見通し・人工物・水系などの保護域。</summary>
    public sealed class TerrainEditProtectionZone
    {
        public string ProtectionId = "";
        public string Label = "";
        public TerrainEditProtectionKind Kind = TerrainEditProtectionKind.AnchorRock;
        public double CenterEastM;
        public double CenterSouthM;
        public double RadiusM = 4.0;
        public float HeightMinM = -1000f;
        public float HeightMaxM = 10000f;
        /// <summary>true の場合、植生層のみ編集を許可し、地形・地質・オブジェクト変更を禁止する。</summary>
        public bool AllowVegetationOnly;
        /// <summary>true の場合、削除や移動を禁止する。</summary>
        public bool Immutable = true;

        public bool ContainsHorizontal(double eastM, double southM)
        {
            double dx = eastM - CenterEastM;
            double dz = southM - CenterSouthM;
            return dx * dx + dz * dz <= RadiusM * RadiusM;
        }

        public bool Intersects(TerrainEditBounds bounds)
        {
            double cx = Math.Max(bounds.MinEastM, Math.Min(CenterEastM, bounds.MaxEastM));
            double cz = Math.Max(bounds.MinSouthM, Math.Min(CenterSouthM, bounds.MaxSouthM));
            double dx = CenterEastM - cx;
            double dz = CenterSouthM - cz;
            return dx * dx + dz * dz <= RadiusM * RadiusM;
        }

        public TerrainEditProtectionZone Clone()
        {
            return new TerrainEditProtectionZone
            {
                ProtectionId = ProtectionId ?? "",
                Label = Label ?? "",
                Kind = Kind,
                CenterEastM = CenterEastM,
                CenterSouthM = CenterSouthM,
                RadiusM = RadiusM,
                HeightMinM = HeightMinM,
                HeightMaxM = HeightMaxM,
                AllowVegetationOnly = AllowVegetationOnly,
                Immutable = Immutable,
            };
        }
    }

    /// <summary>
    /// 安定IDで追跡される個体（主岩・人工物・植生など）。VAD-001 の個体キーと互換の決定的IDを持つ。
    /// 再現可能な規則由来の個体と、固定・削除・手置きなどの例外を明確に区別する。
    /// </summary>
    public sealed class TerrainEditStableEntity
    {
        public string StableId = "";
        public string EntityKind = "rock";
        public string CatalogId = "";
        public double EastM;
        public float HeightM;
        public double SouthM;
        public float YawDeg;
        public float PitchDeg;
        public float RollDeg;
        public float Scale = 1f;
        public TerrainEditSurfaceFace Face = TerrainEditSurfaceFace.Ground;
        public bool Locked;
        public bool Excluded;
        public bool RuleBased = true;
        public string SourceCommandId = "";

        public TerrainEditStableEntity Clone()
        {
            return new TerrainEditStableEntity
            {
                StableId = StableId ?? "",
                EntityKind = EntityKind ?? "",
                CatalogId = CatalogId ?? "",
                EastM = EastM,
                HeightM = HeightM,
                SouthM = SouthM,
                YawDeg = YawDeg,
                PitchDeg = PitchDeg,
                RollDeg = RollDeg,
                Scale = Scale,
                Face = Face,
                Locked = Locked,
                Excluded = Excluded,
                RuleBased = RuleBased,
                SourceCommandId = SourceCommandId ?? "",
            };
        }
    }

    /// <summary>
    /// 人間UIとAIエージェントの双方が発行する共通編集コマンド 1 件。
    /// 同一 CommandId の再送は冪等（二重適用しない）。
    /// </summary>
    public sealed class TerrainEditCommand
    {
        public string CommandId = "";
        public int Sequence;
        /// <summary>発行者種別（"human" / "ai" / "system" など）。</summary>
        public string Author = "human";
        public TerrainEditLayer Layer = TerrainEditLayer.Terrain;
        public TerrainEditOperationKind Kind = TerrainEditOperationKind.Sculpt;
        public TerrainEditSurfaceFace Face = TerrainEditSurfaceFace.Ground;
        public uint RandomSeed = 1u;
        public TerrainEditBounds Bounds;
        public string TargetStableId = "";
        public string TargetParentRevision = "";
        // -1 は旧形式の操作。新しい仮案には観測時点の編集版を付ける。
        public int ExpectedRevision = -1;
        public string RuleId = "";
        public int RuleRevision;
        public double ReadMarginM;
        public bool Enabled = true;
        public string Tag = "";
        public Dictionary<string, double> Parameters = new Dictionary<string, double>(StringComparer.Ordinal);
        public Dictionary<string, string> StringParameters = new Dictionary<string, string>(StringComparer.Ordinal);

        public double GetParam(string key, double defaultValue = 0.0)
        {
            if (Parameters != null && Parameters.TryGetValue(key, out double v)) return v;
            return defaultValue;
        }

        public string GetStringParam(string key, string defaultValue = "")
        {
            if (StringParameters != null && StringParameters.TryGetValue(key, out string v)) return v ?? defaultValue;
            return defaultValue;
        }

        public TerrainEditCommand Clone()
        {
            var copy = new TerrainEditCommand
            {
                CommandId = CommandId ?? "",
                Sequence = Sequence,
                Author = Author ?? "human",
                Layer = Layer,
                Kind = Kind,
                Face = Face,
                RandomSeed = RandomSeed,
                Bounds = Bounds,
                TargetStableId = TargetStableId ?? "",
                TargetParentRevision = TargetParentRevision ?? "",
                ExpectedRevision = ExpectedRevision,
                RuleId = RuleId ?? "",
                RuleRevision = RuleRevision,
                ReadMarginM = ReadMarginM,
                Enabled = Enabled,
                Tag = Tag ?? "",
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal),
                StringParameters = new Dictionary<string, string>(StringComparer.Ordinal),
            };
            if (Parameters != null)
            {
                foreach (var kv in Parameters) copy.Parameters[kv.Key] = kv.Value;
            }
            if (StringParameters != null)
            {
                foreach (var kv in StringParameters) copy.StringParameters[kv.Key] = kv.Value;
            }
            return copy;
        }
    }

    /// <summary>決定論的な安定IDとハッシュ（FNV-1a 64bit）を生成するヘルパ。</summary>
    public static class TerrainEditDeterministicId
    {
        public static ulong Hash64(string text)
        {
            ulong hash = 14695981039346656037UL;
            if (string.IsNullOrEmpty(text)) return hash;
            for (int i = 0; i < text.Length; i++)
            {
                hash ^= text[i];
                hash *= 1099511628211UL;
            }
            return hash;
        }

        public static string FormatStableEntityId(int worldSeed, string entityKind, string catalogId, double eastM, double southM, uint variantHash = 0u)
        {
            string canonical = string.Format(
                CultureInfo.InvariantCulture,
                "s{0}|{1}|{2}|{3:F3}|{4:F3}|{5}",
                worldSeed,
                entityKind ?? "entity",
                catalogId ?? "",
                Math.Round(eastM, 3),
                Math.Round(southM, 3),
                variantHash);
            return "vte_" + Hash64(canonical).ToString("x16", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 非破壊の地形編集ドキュメント。元地形への直書きを避け、版・保護域・例外個体・コマンド列を保持する。
    /// </summary>
    public sealed class TerrainEditDocument
    {
        public string DocumentId = "vte-doc-default";
        public TerrainEditVersionHeader Header = new TerrainEditVersionHeader();
        public List<TerrainEditProtectionZone> ProtectionZones = new List<TerrainEditProtectionZone>();
        public List<TerrainEditStableEntity> BaseEntities = new List<TerrainEditStableEntity>();
        public List<TerrainEditCommand> Commands = new List<TerrainEditCommand>();
        public int Revision;

        // 保存時の順序は下から上。旧形式は有効な命令から Undo を復元する。
        internal List<List<string>> UndoHistory;
        internal List<List<string>> RedoHistory;

        public TerrainEditDocument Clone()
        {
            var copy = new TerrainEditDocument
            {
                DocumentId = DocumentId ?? "",
                Header = Header != null ? Header.Clone() : new TerrainEditVersionHeader(),
                Revision = Revision,
                UndoHistory = UndoHistory?.ConvertAll(g => new List<string>(g)),
                RedoHistory = RedoHistory?.ConvertAll(g => new List<string>(g)),
            };
            if (ProtectionZones != null)
            {
                for (int i = 0; i < ProtectionZones.Count; i++)
                    copy.ProtectionZones.Add(ProtectionZones[i].Clone());
            }
            if (BaseEntities != null)
            {
                for (int i = 0; i < BaseEntities.Count; i++)
                    copy.BaseEntities.Add(BaseEntities[i].Clone());
            }
            if (Commands != null)
            {
                for (int i = 0; i < Commands.Count; i++)
                    copy.Commands.Add(Commands[i].Clone());
            }
            return copy;
        }
    }
}
