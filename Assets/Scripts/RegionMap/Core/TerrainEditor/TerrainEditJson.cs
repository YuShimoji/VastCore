using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Vastcore.RegionMap.TerrainEditor
{
    /// <summary>
    /// UnityEngine / Newtonsoft.Json に依存しない共通編集ドキュメント・コマンドの JSON 往復シリアライザ。
    /// 既存の RegionJson パーサーを再利用し、UI と AI エージェントの JSON インターフェースを共用する。
    /// </summary>
    public static class TerrainEditJson
    {
        public static string SerializeDocument(TerrainEditDocument doc)
        {
            if (doc == null) throw new ArgumentNullException("doc");
            var sb = new StringBuilder(2048);
            sb.Append('{');
            WriteProp(sb, "documentId", doc.DocumentId ?? "", true);
            WriteProp(sb, "revision", doc.Revision, false);
            sb.Append(",\"header\":");
            WriteHeader(sb, doc.Header ?? new TerrainEditVersionHeader());

            sb.Append(",\"protectionZones\":[");
            if (doc.ProtectionZones != null)
            {
                for (int i = 0; i < doc.ProtectionZones.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteProtectionZone(sb, doc.ProtectionZones[i]);
                }
            }
            sb.Append(']');

            sb.Append(",\"baseEntities\":[");
            if (doc.BaseEntities != null)
            {
                for (int i = 0; i < doc.BaseEntities.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteEntity(sb, doc.BaseEntities[i]);
                }
            }
            sb.Append(']');

            sb.Append(",\"commands\":[");
            if (doc.Commands != null)
            {
                for (int i = 0; i < doc.Commands.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteCommand(sb, doc.Commands[i]);
                }
            }
            sb.Append(']');
            WriteHistory(sb, "undoHistory", doc.UndoHistory);
            WriteHistory(sb, "redoHistory", doc.RedoHistory);
            sb.Append('}');
            return sb.ToString();
        }

        private static void WriteHistory(StringBuilder sb, string key, List<List<string>> groups)
        {
            if (groups == null) return;
            sb.Append(',');
            WriteEscapedString(sb, key);
            sb.Append(":[");
            for (int i = 0; i < groups.Count; i++)
            {
                if (i != 0) sb.Append(',');
                sb.Append('[');
                for (int j = 0; j < groups[i].Count; j++)
                {
                    if (j != 0) sb.Append(',');
                    WriteEscapedString(sb, groups[i][j]);
                }
                sb.Append(']');
            }
            sb.Append(']');
        }

        private static List<List<string>> ReadHistory(Dictionary<string, object> root, string key)
        {
            if (!root.ContainsKey(key)) return null;
            var groups = GetArray(root, key) ?? throw new FormatException(key);
            var result = new List<List<string>>();
            foreach (object group in groups)
            {
                if (!(group is List<object> ids) || ids.Count == 0) throw new FormatException(key);
                result.Add(ids.ConvertAll(id => id as string ?? throw new FormatException(key)));
            }
            return result;
        }

        public static string SerializeCommand(TerrainEditCommand cmd)
        {
            if (cmd == null) throw new ArgumentNullException("cmd");
            var sb = new StringBuilder(512);
            WriteCommand(sb, cmd);
            return sb.ToString();
        }

        public static TerrainEditDocument DeserializeDocument(string json)
        {
            Dictionary<string, object> root = RegionJson.ParseObject(json);
            if (root.ContainsKey("schema") || GetArray(root, "commands") == null)
                throw new FormatException("Expected a terrain edit document.");
            var doc = new TerrainEditDocument
            {
                DocumentId = GetString(root, "documentId", ""),
                Revision = GetInt(root, "revision", 0),
                Header = ReadHeader(GetObject(root, "header") ?? throw new FormatException("Missing header")),
                UndoHistory = ReadHistory(root, "undoHistory"),
                RedoHistory = ReadHistory(root, "redoHistory"),
            };

            List<object> zones = GetArray(root, "protectionZones");
            if (zones != null)
            {
                for (int i = 0; i < zones.Count; i++)
                {
                    if (zones[i] is Dictionary<string, object> zo)
                        doc.ProtectionZones.Add(ReadProtectionZone(zo));
                }
            }

            List<object> entities = GetArray(root, "baseEntities");
            if (entities != null)
            {
                for (int i = 0; i < entities.Count; i++)
                {
                    if (entities[i] is Dictionary<string, object> eo)
                        doc.BaseEntities.Add(ReadEntity(eo));
                }
            }

            List<object> commands = GetArray(root, "commands");
            if (commands != null)
            {
                for (int i = 0; i < commands.Count; i++)
                {
                    if (!(commands[i] is Dictionary<string, object> co))
                        throw new FormatException("Invalid command at " + i);
                    doc.Commands.Add(ReadCommand(co));
                }
            }
            return doc;
        }

        public static TerrainEditCommand DeserializeCommand(string json)
        {
            return ReadCommand(RegionJson.ParseObject(json));
        }

        private static void WriteHeader(StringBuilder sb, TerrainEditVersionHeader h)
        {
            sb.Append('{');
            WriteProp(sb, "schemaVersion", h.SchemaVersion ?? TerrainEditVersionHeader.CurrentSchemaVersion, true);
            WriteProp(sb, "generatorVersion", h.GeneratorVersion ?? "", false);
            WriteProp(sb, "configVersion", h.ConfigVersion ?? "", false);
            WriteProp(sb, "assetVersion", h.AssetVersion ?? "", false);
            WriteProp(sb, "worldSeed", h.WorldSeed, false);
            if (h.Resolution > 0)
            {
                WriteProp(sb,"resolution",h.Resolution,false);
                WriteProp(sb,"modern",h.Modern,false);
                WriteProp(sb,"relief",h.Relief,false);
            }
            WriteProp(sb, "regionSizeKm", (double)h.RegionSizeKm, false);
            WriteProp(sb, "parentRevision", h.ParentRevision ?? "", false);
            WriteProp(sb, "baseWorldFingerprint", h.BaseWorldFingerprint ?? "", false);
            sb.Append('}');
        }

        private static TerrainEditVersionHeader ReadHeader(Dictionary<string, object> obj)
        {
            if (obj == null) return new TerrainEditVersionHeader();
            return new TerrainEditVersionHeader
            {
                SchemaVersion = GetString(obj, "schemaVersion", TerrainEditVersionHeader.CurrentSchemaVersion),
                GeneratorVersion = GetString(obj, "generatorVersion", ""),
                ConfigVersion = GetString(obj, "configVersion", ""),
                AssetVersion = GetString(obj, "assetVersion", ""),
                WorldSeed = GetInt(obj, "worldSeed", 0),
                Resolution = GetInt(obj,"resolution",0),
                Modern = GetBool(obj,"modern",false),
                Relief = (float)GetDouble(obj,"relief",-1),
                RegionSizeKm = (float)GetDouble(obj, "regionSizeKm", 256.0),
                ParentRevision = GetString(obj, "parentRevision", ""),
                BaseWorldFingerprint = GetString(obj, "baseWorldFingerprint", ""),
            };
        }

        private static void WriteProtectionZone(StringBuilder sb, TerrainEditProtectionZone z)
        {
            sb.Append('{');
            WriteProp(sb, "protectionId", z.ProtectionId ?? "", true);
            WriteProp(sb, "label", z.Label ?? "", false);
            WriteProp(sb, "kind", z.Kind.ToString(), false);
            WriteProp(sb, "centerEastM", z.CenterEastM, false);
            WriteProp(sb, "centerSouthM", z.CenterSouthM, false);
            WriteProp(sb, "radiusM", z.RadiusM, false);
            WriteProp(sb, "heightMinM", (double)z.HeightMinM, false);
            WriteProp(sb, "heightMaxM", (double)z.HeightMaxM, false);
            WriteProp(sb, "allowVegetationOnly", z.AllowVegetationOnly, false);
            WriteProp(sb, "immutable", z.Immutable, false);
            sb.Append('}');
        }

        private static TerrainEditProtectionZone ReadProtectionZone(Dictionary<string, object> obj)
        {
            return new TerrainEditProtectionZone
            {
                ProtectionId = GetString(obj, "protectionId", ""),
                Label = GetString(obj, "label", ""),
                Kind = ParseEnum(GetString(obj, "kind", "AnchorRock"), TerrainEditProtectionKind.AnchorRock),
                CenterEastM = GetDouble(obj, "centerEastM", 0.0),
                CenterSouthM = GetDouble(obj, "centerSouthM", 0.0),
                RadiusM = GetDouble(obj, "radiusM", 4.0),
                HeightMinM = (float)GetDouble(obj, "heightMinM", -1000.0),
                HeightMaxM = (float)GetDouble(obj, "heightMaxM", 10000.0),
                AllowVegetationOnly = GetBool(obj, "allowVegetationOnly", false),
                Immutable = GetBool(obj, "immutable", true),
            };
        }

        private static void WriteEntity(StringBuilder sb, TerrainEditStableEntity e)
        {
            sb.Append('{');
            WriteProp(sb, "stableId", e.StableId ?? "", true);
            WriteProp(sb, "entityKind", e.EntityKind ?? "", false);
            WriteProp(sb, "catalogId", e.CatalogId ?? "", false);
            WriteProp(sb, "eastM", e.EastM, false);
            WriteProp(sb, "heightM", (double)e.HeightM, false);
            WriteProp(sb, "southM", e.SouthM, false);
            WriteProp(sb, "yawDeg", (double)e.YawDeg, false);
            WriteProp(sb, "pitchDeg", (double)e.PitchDeg, false);
            WriteProp(sb, "rollDeg", (double)e.RollDeg, false);
            WriteProp(sb, "scale", (double)e.Scale, false);
            WriteProp(sb, "face", e.Face.ToString(), false);
            WriteProp(sb, "locked", e.Locked, false);
            WriteProp(sb, "excluded", e.Excluded, false);
            WriteProp(sb, "ruleBased", e.RuleBased, false);
            WriteProp(sb, "sourceCommandId", e.SourceCommandId ?? "", false);
            sb.Append('}');
        }

        private static TerrainEditStableEntity ReadEntity(Dictionary<string, object> obj)
        {
            return new TerrainEditStableEntity
            {
                StableId = GetString(obj, "stableId", ""),
                EntityKind = GetString(obj, "entityKind", ""),
                CatalogId = GetString(obj, "catalogId", ""),
                EastM = GetDouble(obj, "eastM", 0.0),
                HeightM = (float)GetDouble(obj, "heightM", 0.0),
                SouthM = GetDouble(obj, "southM", 0.0),
                YawDeg = (float)GetDouble(obj, "yawDeg", 0.0),
                PitchDeg = (float)GetDouble(obj, "pitchDeg", 0.0),
                RollDeg = (float)GetDouble(obj, "rollDeg", 0.0),
                Scale = (float)GetDouble(obj, "scale", 1.0),
                Face = ParseEnum(GetString(obj, "face", "Ground"), TerrainEditSurfaceFace.Ground),
                Locked = GetBool(obj, "locked", false),
                Excluded = GetBool(obj, "excluded", false),
                RuleBased = GetBool(obj, "ruleBased", true),
                SourceCommandId = GetString(obj, "sourceCommandId", ""),
            };
        }

        private static void WriteCommand(StringBuilder sb, TerrainEditCommand c)
        {
            sb.Append('{');
            WriteProp(sb, "commandId", c.CommandId ?? "", true);
            WriteProp(sb, "sequence", c.Sequence, false);
            WriteProp(sb, "author", c.Author ?? "human", false);
            WriteProp(sb, "layer", c.Layer.ToString(), false);
            WriteProp(sb, "kind", c.Kind.ToString(), false);
            WriteProp(sb, "face", c.Face.ToString(), false);
            WriteProp(sb, "randomSeed", (long)c.RandomSeed, false);
            WriteProp(sb, "targetStableId", c.TargetStableId ?? "", false);
            WriteProp(sb, "targetParentRevision", c.TargetParentRevision ?? "", false);
            if (c.ExpectedRevision >= 0) WriteProp(sb, "expectedRevision", c.ExpectedRevision, false);
            if (c.ReadMarginM != 0) WriteProp(sb, "readMarginM", c.ReadMarginM, false);
            if (!string.IsNullOrEmpty(c.RuleId) || c.RuleRevision != 0)
            {
                WriteProp(sb, "ruleId", c.RuleId, false);
                WriteProp(sb, "ruleRevision", c.RuleRevision, false);
            }
            WriteProp(sb, "enabled", c.Enabled, false);
            WriteProp(sb, "tag", c.Tag ?? "", false);

            sb.Append(",\"bounds\":{");
            WriteProp(sb, "minEastM", c.Bounds.MinEastM, true);
            WriteProp(sb, "maxEastM", c.Bounds.MaxEastM, false);
            WriteProp(sb, "minSouthM", c.Bounds.MinSouthM, false);
            WriteProp(sb, "maxSouthM", c.Bounds.MaxSouthM, false);
            WriteProp(sb, "marginM", c.Bounds.MarginM, false);
            sb.Append('}');

            sb.Append(",\"parameters\":{");
            if (c.Parameters != null)
            {
                var keys = new List<string>(c.Parameters.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                    WriteProp(sb, keys[i], c.Parameters[keys[i]], i == 0);
            }
            sb.Append('}');

            sb.Append(",\"stringParameters\":{");
            if (c.StringParameters != null)
            {
                var keys = new List<string>(c.StringParameters.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                    WriteProp(sb, keys[i], c.StringParameters[keys[i]] ?? "", i == 0);
            }
            sb.Append("}}");
        }

        private static TerrainEditCommand ReadCommand(Dictionary<string, object> obj)
        {
            if (obj.ContainsKey("schema") || GetObject(obj, "bounds") == null ||
                string.IsNullOrWhiteSpace(GetString(obj, "kind", "")))
                throw new FormatException("Expected a terrain command with kind and bounds.");
            if (obj.TryGetValue("expectedRevision", out object rev) &&
                (!(rev is double n) || n < 0 || n > int.MaxValue || n != Math.Truncate(n)))
                throw new FormatException("Invalid expectedRevision");
            var cmd = new TerrainEditCommand
            {
                CommandId = GetString(obj, "commandId", ""),
                Sequence = GetInt(obj, "sequence", 0),
                Author = GetString(obj, "author", "human"),
                Layer = ParseEnum(GetString(obj, "layer", "Terrain"), TerrainEditLayer.Terrain),
                Kind = ParseEnum(GetString(obj, "kind", "Sculpt"), TerrainEditOperationKind.Sculpt),
                Face = ParseEnum(GetString(obj, "face", "Ground"), TerrainEditSurfaceFace.Ground),
                RandomSeed = (uint)Math.Max(0.0, GetDouble(obj, "randomSeed", 1.0)),
                TargetStableId = GetString(obj, "targetStableId", ""),
                TargetParentRevision = GetString(obj, "targetParentRevision", ""),
                ExpectedRevision = GetInt(obj, "expectedRevision", -1),
                RuleId = GetString(obj, "ruleId", ""),
                RuleRevision = GetInt(obj, "ruleRevision", 0),
                ReadMarginM = GetDouble(obj, "readMarginM", 0),
                Enabled = GetBool(obj, "enabled", true),
                Tag = GetString(obj, "tag", ""),
            };

            Dictionary<string, object> b = GetObject(obj, "bounds");
            if (b != null)
            {
                cmd.Bounds = new TerrainEditBounds(
                    GetDouble(b, "minEastM", 0.0),
                    GetDouble(b, "maxEastM", 0.0),
                    GetDouble(b, "minSouthM", 0.0),
                    GetDouble(b, "maxSouthM", 0.0),
                    GetDouble(b, "marginM", 0.0));
            }

            Dictionary<string, object> p = GetObject(obj, "parameters");
            if (p != null)
            {
                foreach (var kv in p)
                {
                    if (kv.Value is double d) cmd.Parameters[kv.Key] = d;
                }
            }

            Dictionary<string, object> sp = GetObject(obj, "stringParameters");
            if (sp != null)
            {
                foreach (var kv in sp)
                {
                    if (kv.Value is string s) cmd.StringParameters[kv.Key] = s;
                }
            }
            return cmd;
        }

        private static void WriteProp(StringBuilder sb, string key, string value, bool first)
        {
            if (!first) sb.Append(',');
            WriteEscapedString(sb, key);
            sb.Append(':');
            WriteEscapedString(sb, value ?? "");
        }

        private static void WriteProp(StringBuilder sb, string key, int value, bool first)
        {
            if (!first) sb.Append(',');
            WriteEscapedString(sb, key);
            sb.Append(':');
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteProp(StringBuilder sb, string key, long value, bool first)
        {
            if (!first) sb.Append(',');
            WriteEscapedString(sb, key);
            sb.Append(':');
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteProp(StringBuilder sb, string key, double value, bool first)
        {
            if (!first) sb.Append(',');
            WriteEscapedString(sb, key);
            sb.Append(':');
            if (double.IsNaN(value) || double.IsInfinity(value)) sb.Append('0');
            else sb.Append(value.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteProp(StringBuilder sb, string key, bool value, bool first)
        {
            if (!first) sb.Append(',');
            WriteEscapedString(sb, key);
            sb.Append(value ? ":true" : ":false");
        }

        private static void WriteEscapedString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private static string GetString(Dictionary<string, object> obj, string key, string fallback)
        {
            return obj != null && obj.TryGetValue(key, out object v) && v is string s ? s : fallback;
        }

        private static int GetInt(Dictionary<string, object> obj, string key, int fallback)
        {
            if (obj != null && obj.TryGetValue(key, out object v) && v is double d) return (int)Math.Round(d);
            return fallback;
        }

        private static double GetDouble(Dictionary<string, object> obj, string key, double fallback)
        {
            if (obj != null && obj.TryGetValue(key, out object v) && v is double d) return d;
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> obj, string key, bool fallback)
        {
            if (obj != null && obj.TryGetValue(key, out object v) && v is bool b) return b;
            return fallback;
        }

        private static Dictionary<string, object> GetObject(Dictionary<string, object> obj, string key)
        {
            return obj != null && obj.TryGetValue(key, out object v) ? v as Dictionary<string, object> : null;
        }

        private static List<object> GetArray(Dictionary<string, object> obj, string key)
        {
            return obj != null && obj.TryGetValue(key, out object v) ? v as List<object> : null;
        }

        private static T ParseEnum<T>(string text, T fallback) where T : struct
        {
            if (Enum.TryParse<T>(text, true, out T parsed) && Enum.IsDefined(typeof(T), parsed)
                && string.Equals(text, parsed.ToString(), StringComparison.OrdinalIgnoreCase)) return parsed;
            throw new FormatException("Unknown " + typeof(T).Name + ": " + text);
        }
    }
}
