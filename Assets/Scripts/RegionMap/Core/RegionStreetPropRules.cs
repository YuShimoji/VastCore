using System;
using System.Collections.Generic;
using System.Globalization;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 街路の小物 1 つ（東・南の m）。Cos・Sin は小物から車道へ向かう単位ベクトル（東・南）。
    /// Kind は <see cref="RegionStreetPropRules.Rules"/> の番号、Heavy は汚れの重い材質を使うか。
    /// </summary>
    public struct RegionTownProp
    {
        public float X, Y, Cos, Sin;
        public uint Key;
        public ushort Kind;
        public bool Heavy;
    }

    /// <summary>街路の種別（車道の幅で分ける。RegionDevelopment の区画道路 10 m・集散路 14 m・目抜き通り 20 m）。</summary>
    [Flags]
    public enum RegionStreetClass : byte { None = 0, Local = 1, Collector = 2, Main = 4 }

    public enum RegionStreetPropMode : byte
    {
        /// <summary>街路に沿って一定の間隔で置く。</summary>
        Spaced,
        /// <summary>交差点の角（交わる街路の歩道の先）に置く。</summary>
        Junction,
    }

    public enum RegionStreetPropSides : byte { Both, One, Stagger }

    /// <summary>1 種類の置き方。値は street-props.json（段9 P3）から読む。</summary>
    public sealed class RegionStreetPropRule
    {
        /// <summary>prefab の名前の頭（`kind_form` の kind）。</summary>
        public string Kind = "";
        public RegionStreetClass Streets = RegionStreetClass.Local | RegionStreetClass.Collector | RegionStreetClass.Main;
        /// <summary>通りの向こうではなく背後の街区の用途（ビット = 1 &lt;&lt; RegionBlockUse）。0 は問わない。</summary>
        public uint Frontage;
        public RegionStreetPropMode Mode = RegionStreetPropMode.Spaced;
        public RegionStreetPropSides Sides = RegionStreetPropSides.Both;
        /// <summary>間隔（m）と、線の始まりからの最初の位置（m）。</summary>
        public float Spacing = 30f, Phase;
        /// <summary>位置のずれの幅（m、間隔の向き）。</summary>
        public float Jitter;
        /// <summary>車道の縁（縁石）から歩道側への距離（m）。</summary>
        public float Offset = 0.6f;
        /// <summary>候補の点に置く確率と、汚れの重い材質の割合。</summary>
        public float Chance = 1f, Heavy = 0.3f;
        /// <summary>交差する街路の歩道の外から何 m 空けるか（Spaced）／角からどれだけ離すか（Junction）。</summary>
        public float Clearance = 1.5f;
    }

    /// <summary>
    /// 段9 P3：街路の小物の置き方（Resources/RegionMap3D/StreetProps/street-props.json）。
    /// 種類を足す時は JSON に 1 件と prefab（`kind_form`）を足すだけで、C# は変えない。
    /// </summary>
    public sealed class RegionStreetPropRules
    {
        public RegionStreetPropRule[] Rules = Array.Empty<RegionStreetPropRule>();

        public static RegionStreetPropRules Parse(string json)
        {
            Dictionary<string, object> root = RegionJson.ParseObject(json);
            var rules = new List<RegionStreetPropRule>();
            if (root.TryGetValue("kinds", out object listObject) && listObject is List<object> list)
            {
                foreach (object item in list)
                {
                    if (!(item is Dictionary<string, object> d)) continue;
                    var rule = new RegionStreetPropRule { Kind = Text(d, "kind") };
                    if (string.IsNullOrEmpty(rule.Kind)) throw new FormatException("street-props.json: kind がない項目がある");
                    if (d.TryGetValue("streets", out object streets) && streets is List<object> streetList)
                    {
                        rule.Streets = RegionStreetClass.None;
                        foreach (object s in streetList) rule.Streets |= ParseEnum<RegionStreetClass>(s, rule.Kind);
                    }
                    if (d.TryGetValue("frontage", out object frontage) && frontage is List<object> frontageList)
                        foreach (object f in frontageList) rule.Frontage |= 1u << (int)ParseEnum<RegionBlockUse>(f, rule.Kind);
                    if (d.ContainsKey("mode")) rule.Mode = ParseEnum<RegionStreetPropMode>(d["mode"], rule.Kind);
                    if (d.ContainsKey("sides")) rule.Sides = ParseEnum<RegionStreetPropSides>(d["sides"], rule.Kind);
                    rule.Spacing = Number(d, "spacing", rule.Spacing);
                    rule.Phase = Number(d, "phase", rule.Phase);
                    rule.Jitter = Number(d, "jitter", rule.Jitter);
                    rule.Offset = Number(d, "offset", rule.Offset);
                    rule.Chance = Number(d, "chance", rule.Chance);
                    rule.Heavy = Number(d, "heavy", rule.Heavy);
                    rule.Clearance = Number(d, "clearance", rule.Clearance);
                    if (rule.Mode == RegionStreetPropMode.Spaced && rule.Spacing < 2f)
                        throw new FormatException($"street-props.json: {rule.Kind} の spacing が 2 m 未満");
                    rules.Add(rule);
                }
            }
            if (rules.Count > ushort.MaxValue) throw new FormatException("street-props.json: 種類が多すぎる");
            return new RegionStreetPropRules { Rules = rules.ToArray() };
        }

        internal static RegionStreetClass ClassOf(float width)
        {
            return width >= 18f ? RegionStreetClass.Main : width >= 12f ? RegionStreetClass.Collector : RegionStreetClass.Local;
        }

        private static string Text(Dictionary<string, object> d, string key)
        {
            return d.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

        private static float Number(Dictionary<string, object> d, string key, float fallback)
        {
            return d.TryGetValue(key, out object v) && v is double n ? (float)n : fallback;
        }

        private static T ParseEnum<T>(object value, string kind) where T : struct
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (Enum.TryParse(text, true, out T result)) return result;
            throw new FormatException($"street-props.json: {kind} の値 {text} を {typeof(T).Name} として読めない");
        }
    }
}
