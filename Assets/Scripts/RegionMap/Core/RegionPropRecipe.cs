using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace Vastcore.RegionMap
{
    /// <summary>DS-011 §10.2. Resolve once per variant, before selecting an LOD.</summary>
    public sealed class RegionPropRecipe
    {
        private static readonly Dictionary<string, string[]> Parameters = new Dictionary<string, string[]>
        {
            ["tree"] = "heightM trunkRadiusM crownBaseM crownShape crownWidthM branchAngleDeg branchDensity upTropism leafSizeM leafAmount deadRatio".Split(' '),
            ["shrub"] = "heightM spreadM stems branchDensity leafSizeM leafAmount trim deadRatio".Split(' '),
            ["grass"] = "heightM tillers bladeWidthM bend panicleRatio dryRatio spreadM".Split(' ')
        };
        private static readonly string[] Shapes = { "round", "oval", "cone", "flat", "wind" };
        private static readonly string[] Operations = "taper twist bend lean wind sag noise wear groundFit".Split(' ');

        public string Id { get; private set; }
        public string Family { get; private set; }
        public string CatalogId { get; private set; }
        public int Seed { get; private set; }
        public int Variants { get; private set; }
        public string CrownShape { get; private set; }
        public IReadOnlyList<string> Sources { get; private set; }
        public IReadOnlyList<(double MaxM, double LeafKeep, double LeafScale)> Lods { get; private set; }

        private readonly Dictionary<string, (double Min, double Max)> _parameters = new();
        private readonly Dictionary<string, (double Min, double Max)> _deform = new();
        public IReadOnlyDictionary<string, (double Min, double Max)> ParameterRanges => _parameters;
        public IReadOnlyDictionary<string, (double Min, double Max)> DeformationRanges => _deform;
        public static IReadOnlyList<string> DeformationOrder { get; } = Array.AsReadOnly(Operations);
        public static IReadOnlyList<string> CrownShapes { get; } = Array.AsReadOnly(Shapes);
        private RegionPropRecipe() { }

        public static RegionPropRecipe Load(string path, RegionPropCatalog catalog) =>
            Parse(File.ReadAllText(path), catalog);

        public static RegionPropRecipe Parse(string json, RegionPropCatalog catalog) =>
            Parse(json, catalog, false);

        // Studio can preserve additional metadata without admitting unknown shape or deform arguments.
        public static RegionPropRecipe Parse(string json, RegionPropCatalog catalog, bool preserveMetadata)
        {
            var root = RegionJson.ParseObject(json);
            if (!preserveMetadata)
                CheckKeys(root, "schemaVersion", "id", "family", "catalogId", "seed", "variants", "params", "deform", "lods", "sources");
            if (Integer(root, "schemaVersion") != 1) throw new FormatException("Unsupported schemaVersion");
            var recipe = new RegionPropRecipe
            {
                Id = Required<string>(root, "id"),
                Family = Required<string>(root, "family"),
                CatalogId = Required<string>(root, "catalogId"),
                Seed = Integer(root, "seed"),
                Variants = Integer(root, "variants")
            };
            if (recipe.Variants < 1) throw new FormatException("Invalid variants");
            if (!Parameters.TryGetValue(recipe.Family, out var keys)) throw new FormatException("Unknown family: " + recipe.Family);
            if (!catalog.TryGetProp(recipe.CatalogId, out var prop)) throw new FormatException("Unknown catalogId: " + recipe.CatalogId);

            var parameters = Required<JsonObject>(root, "params");
            CheckKeys(parameters, keys);
            foreach (var pair in parameters)
            {
                if (pair.Key == "crownShape")
                {
                    recipe.CrownShape = Required<string>(parameters, pair.Key);
                    if (Array.IndexOf(Shapes, recipe.CrownShape) < 0) throw new FormatException("Invalid crownShape");
                }
                else recipe._parameters.Add(pair.Key, Range(pair.Value, pair.Key));
            }
            if (root.ContainsKey("deform"))
            {
                var deform = Required<JsonObject>(root, "deform");
                CheckKeys(deform, Operations);
                foreach (var pair in deform)
                {
                    var range = Range(pair.Value, pair.Key);
                    if (range.Min < 0 || range.Max > catalog.DeformLimit(prop.DeformClass, pair.Key))
                        throw new FormatException("Out of bounds: " + prop.DeformClass + "." + pair.Key);
                    recipe._deform.Add(pair.Key, range);
                }
            }

            var sources = new List<string>();
            foreach (var item in Required<List<object>>(root, "sources"))
            {
                if (!(item is string source) || string.IsNullOrWhiteSpace(source)) throw new FormatException("Invalid source");
                sources.Add(source);
            }
            if (sources.Count == 0) throw new FormatException("Empty sources");
            recipe.Sources = sources.AsReadOnly();

            var lods = new List<(double MaxM, double LeafKeep, double LeafScale)>();
            foreach (var item in Required<List<object>>(root, "lods"))
            {
                if (!(item is JsonObject lod)) throw new FormatException("Invalid LOD");
                if (!preserveMetadata) CheckKeys(lod, "maxM", "leafKeep", "leafScale");
                double distance = Number(Required<double>(lod, "maxM"), "maxM");
                double keep = lod.TryGetValue("leafKeep", out var k) ? Number(k, "leafKeep") : 1;
                if (keep <= 0 || keep > 1 || distance <= (lods.Count == 0 ? 0 : lods[lods.Count - 1].MaxM))
                    throw new FormatException("Invalid leafKeep or maxM");
                double scale = lod.TryGetValue("leafScale", out var s) ? Number(s, "leafScale") : 1 / Math.Sqrt(keep);
                if (scale <= 0) throw new FormatException("Invalid leafScale");
                lods.Add((distance, keep, scale));
            }
            if (lods.Count == 0) throw new FormatException("Empty lods");
            recipe.Lods = lods.AsReadOnly();
            return recipe;
        }

        private static void CheckKeys(JsonObject obj, params string[] allowed)
        {
            foreach (string key in obj.Keys)
                if (Array.IndexOf(allowed, key) < 0) throw new FormatException("Unknown key: " + key);
        }

        private static T Required<T>(JsonObject obj, string key)
        {
            if (!obj.TryGetValue(key, out var raw) || !(raw is T value) ||
                (raw is string str && string.IsNullOrWhiteSpace(str))) throw new FormatException("Missing or invalid " + key);
            return value;
        }

        private static int Integer(JsonObject obj, string key)
        {
            double n = Required<double>(obj, key);
            if (n < int.MinValue || n > int.MaxValue || n != Math.Truncate(n)) throw new FormatException("Invalid " + key);
            return (int)n;
        }

        private static double Number(object raw, string key)
        {
            if (!(raw is double n) || double.IsInfinity(n) || double.IsNaN(n)) throw new FormatException("Invalid " + key);
            return n;
        }

        private static (double Min, double Max) Range(object raw, string key)
        {
            if (raw is List<object> pair)
            {
                if (pair.Count != 2) throw new FormatException("Invalid range: " + key);
                double min = Number(pair[0], key), max = Number(pair[1], key);
                if (min > max) throw new FormatException("Reversed range: " + key);
                return (min, max);
            }
            double value = Number(raw, key);
            return (value, value);
        }

        // FNV-1a 32: signed seed and zero-based variant as LE32, then UTF-8 without terminator.
        public static uint Hash(int seed, int variant, string name)
        {
            uint h = 2166136261u;
            void Mix(byte b) => h = unchecked((h ^ b) * 16777619u);
            for (int i = 0; i < 32; i += 8) Mix(unchecked((byte)(seed >> i)));
            for (int i = 0; i < 32; i += 8) Mix(unchecked((byte)(variant >> i)));
            foreach (byte b in Encoding.UTF8.GetBytes(name)) Mix(b);
            return h;
        }

        public Variant Resolve(int index)
        {
            if (index < 0 || index >= Variants) throw new ArgumentOutOfRangeException(nameof(index));
            return new Variant(this, index);
        }

        public sealed class Variant
        {
            public IReadOnlyDictionary<string, double> Parameters { get; }
            public string CrownShape { get; }
            private readonly Dictionary<string, double> _amounts;
            internal readonly uint NoiseHash;

            internal Variant(RegionPropRecipe recipe, int index)
            {
                Dictionary<string, double> Sample(Dictionary<string, (double Min, double Max)> ranges)
                {
                    var values = new Dictionary<string, double>();
                    foreach (var pair in ranges)
                    {
                        double u = Hash(recipe.Seed, index, pair.Key) / 4294967296.0;
                        var (min, max) = pair.Value;
                        values.Add(pair.Key, min + (max - min) * u);
                    }
                    return values;
                }
                Parameters = Sample(recipe._parameters);
                CrownShape = recipe.CrownShape;
                _amounts = Sample(recipe._deform);
                NoiseHash = Hash(recipe.Seed, index, "noisePhase");
            }

            public double Amount(string name) => _amounts.TryGetValue(name, out double value) ? value : 0;
        }
    }
}
