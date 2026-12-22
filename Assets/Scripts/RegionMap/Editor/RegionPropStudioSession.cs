using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Vastcore.RegionMap.Editor
{
    public sealed class RegionPropStudioSession
    {
        const string Recipes = "Assets/Art/PropRecipes";
        const string Biomes = "Assets/Resources/RegionMap3D/Biomes";
        public sealed class Item
        {
            public string Id, Label, Status, Path;
            public RegionPropDefinition Prop;
            public bool Editable => Prop != null && Allowed(Prop);
        }

        public readonly List<Item> Items = new();
        public readonly string[] BiomeIds = Directory.GetFiles(Biomes, "*.json").Select(Path.GetFileNameWithoutExtension)
            .OrderBy(s => s == "grassland" ? "" : s).ToArray();
        public readonly RegionPropCatalog Catalog;
        readonly string catalogText;
        public Item Selected { get; private set; }
        public RegionPropRecipe Recipe { get; private set; }
        JObject fields;
        public bool IsRange(string group, string key) => fields?[group]?[key] is JArray;
        public RegionBiomeEcologyProfile Profile { get; private set; }
        public RegionPropStudioDocument Shape { get; private set; }
        public RegionPropStudioDocument Scatter { get; private set; }
        public int BiomeIndex { get; private set; }
        public int LayerIndex { get; private set; }
        public RegionEcologyLayer Layer => LayerIndex < 0 ? null : Profile.Layers[LayerIndex];
        public bool Dirty => Shape?.Dirty == true || Scatter?.Dirty == true;
        public bool CanBake => Selected.Editable && Recipe != null && Recipe.Family != "grass" &&
            Recipe.Variants == Selected.Prop.MeshVariants.Length && Recipe.Lods.Count == 3;
        public static bool Allowed(RegionPropDefinition prop) =>
            prop.Lifecycle == "candidate" || prop.Lifecycle == "accepted";

        public RegionPropStudioSession()
        {
            catalogText = File.ReadAllText(RegionPropCatalog.DefaultRelativePath);
            Catalog = RegionPropCatalog.Parse(catalogText);
            var root = JObject.Parse(catalogText);
            foreach (string path in Directory.GetFiles(Recipes, "*.json").OrderBy(p => p))
            {
                var info = JObject.Parse(File.ReadAllText(path));
                var prop = Catalog.GetProp((string)info["catalogId"]);
                Add(prop, (string)info["id"], path.Replace('\\', '/'));
            }
            foreach (var prop in Catalog.Props)
                if (!Items.Any(i => i.Prop == prop)) Add(prop, prop.Id, null);
            foreach (var entry in root["legacyLedger"]?["assets"] ?? new JArray())
                Items.Add(new Item { Id = (string)entry["id"], Label = (string)entry["nameJa"], Status = "旧式" });
            foreach (var row in root["worldMatrix"]?["rows"] ?? new JArray())
                if (!Catalog.TryGetProp((string)row["catalogId"] ?? "", out _))
                    Items.Add(new Item { Id = (string)row["id"], Label = (string)row["nameJa"], Status = "未作成" });
            Select(Items.Find(i => i.Id == "meadow_round_broadleaf") ?? Items.First());
        }

        void Add(RegionPropDefinition prop, string id, string path)
        {
            Items.Add(new Item { Id = id, Prop = prop, Path = path, Label = prop.NameJa,
                Status = !Allowed(prop) ? "旧式" : prop.Lifecycle == "accepted" ? "採択" : "候補" });
        }

        public void Select(Item item, int biome = 0)
        {
            if (Dirty) throw new InvalidOperationException("保存または元に戻してから切り替えてください。");
            RegionPropStudioDocument shape = null, scatter = null;
            RegionPropRecipe recipe = null;
            RegionBiomeEcologyProfile profile = null;
            int index = -1;
            if (item.Editable)
            {
                if (item.Path != null)
                {
                    shape = new RegionPropStudioDocument(item.Path, json =>
                    {
                        var parsed = RegionPropRecipe.Parse(json, Catalog, true);
                        if (parsed.CatalogId != item.Prop.Id || parsed.Id != item.Id || !Allowed(item.Prop))
                            throw new InvalidDataException("レシピの種類または使用状態が変わりました。");
                        ValidateShape(parsed);
                    });
                    recipe = RegionPropRecipe.Parse(shape.Text, Catalog, true);
                }
                scatter = new RegionPropStudioDocument($"{Biomes}/{BiomeIds[biome]}.json", json =>
                {
                    var parsed = RegionBiomeEcologyProfile.Parse(json);
                    if (parsed.Layers.Count != JObject.Parse(json)["layers"]?.Count())
                        throw new FormatException("散布層を特定できません。");
                });
                profile = RegionBiomeEcologyProfile.Parse(scatter.Text);
                if (Catalog.Filter(biomeTag: profile.BiomeTag).Contains(item.Prop))
                    index = profile.Layers.FindIndex(l => l.Role.Equals(item.Prop.EcologyRole, StringComparison.OrdinalIgnoreCase));
            }
            Selected = item;
            Shape = shape;
            Recipe = recipe;
            fields = shape == null ? null : JObject.Parse(shape.Text);
            Scatter = scatter;
            Profile = profile;
            BiomeIndex = biome;
            LayerIndex = index;
        }

        // Match the input checks of build_recipe_tree.py and RegionOrchardGrass.Grass.
        static void ValidateShape(RegionPropRecipe recipe)
        {
            bool grass = recipe.Family == "grass";
            var p = recipe.ParameterRanges;
            foreach (var pair in p)
            {
                var (lo, hi) = pair.Value;
                bool invalid = pair.Key switch
                {
                    "trim" or "deadRatio" or "dryRatio" or "panicleRatio" => lo < 0 || hi > 1,
                    "upTropism" or "branchAngleDeg" => false,
                    "stems" => lo < 1,
                    "tillers" => lo <= .5,
                    "spreadM" when grass => lo < 0,
                    "bend" => lo < 0,
                    _ => lo <= 0
                };
                if (invalid || hi > float.MaxValue || lo < -float.MaxValue)
                    throw new FormatException(pair.Key + " の値を確認してください。");
            }
            if (p.TryGetValue("crownBaseM", out var crown) && crown.Max >= p["heightM"].Min)
                throw new FormatException("樹冠の下端は樹高の最小値より低くしてください。");
            if (p.TryGetValue("leafAmount", out var leaves) && p.TryGetValue("deadRatio", out var dead)
                && leaves.Min * (1 - dead.Max) < 6)
                throw new FormatException("生きた葉が6枚以上必要です。");
        }

        public void SetShape(string group, string key, object value)
        {
            if (Shape == null || !Selected.Editable || (group != "params" && group != "deform"))
                throw new InvalidOperationException();
            if (value is double[] pair && pair.Length == 2 && fields[group]?[key] is JArray old &&
                ((double)old[0] == pair[0] || (double)old[1] == pair[1]))
            {
                int changed = (double)old[0] == pair[0] ? 1 : 0;
                Shape.Set(pair[changed], group, key, changed);
            }
            else Shape.Set(value, group, key);
            fields = JObject.Parse(Shape.Text);
            Recipe = RegionPropRecipe.Parse(Shape.Text, Catalog, true);
        }

        public IEnumerable<RegionPropDefinition> Candidates() => Catalog.Filter(biomeTag: Profile.BiomeTag)
            .Where(p => Allowed(p) && p.EcologyRole.Equals(Layer.Role, StringComparison.OrdinalIgnoreCase)
                && p.MeshVariants.Length > 0);

        public void SetDensity(double value)
        {
            if (!(value >= 0 && value <= 1) || Layer == null) throw new ArgumentOutOfRangeException();
            Scatter.Set(value, "layers", LayerIndex, "density");
            Profile = RegionBiomeEcologyProfile.Parse(Scatter.Text);
        }

        public void SetWeight(string id, double weight)
        {
            if (!Candidates().Any(p => p.Id == id) || weight < 0 || double.IsInfinity(weight) || double.IsNaN(weight))
                throw new ArgumentException("種または重みを確認してください。");
            var mix = Layer.Mix;
            int index = mix.FindIndex(m => m.CatalogId == id);
            var row = new { catalogId = id, weight };
            if (index >= 0) Scatter.Set(weight, "layers", LayerIndex, "mix", index, "weight");
            else if (mix.Count == 0) Scatter.Set(new[] { row }, "layers", LayerIndex, "mix");
            else Scatter.Set(row, "layers", LayerIndex, "mix", mix.Count);
            Profile = RegionBiomeEcologyProfile.Parse(Scatter.Text);
        }

        public void ClearMix()
        {
            var rows = JObject.Parse(Scatter.Text)["layers"][LayerIndex]["mix"];
            if (rows != null && rows.Children<JObject>().Any(row =>
                row.Properties().Any(p => p.Name != "catalogId" && p.Name != "weight")))
                throw new InvalidOperationException("追加の欄があるため混合指定を削除できません。重みを調整してください。");
            Scatter.Set(Array.Empty<object>(), "layers", LayerIndex, "mix");
            Profile = RegionBiomeEcologyProfile.Parse(Scatter.Text);
        }

        public void CheckCatalog()
        {
            if (File.ReadAllText(RegionPropCatalog.DefaultRelativePath) != catalogText)
                throw new IOException("カタログが変わりました。再読込してください。");
        }

        public Action Save()
        {
            CheckCatalog();
            if (!Selected.Editable || !Dirty) throw new InvalidOperationException();
            return RegionPropStudioDocument.Save(Shape == null ? new[] { Scatter } : new[] { Shape, Scatter });
        }

        public void Discard()
        {
            Shape?.Reset();
            Scatter?.Reset();
            Select(Selected, BiomeIndex);
        }
    }
}
