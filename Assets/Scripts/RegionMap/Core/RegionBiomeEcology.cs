using System;
using System.Collections.Generic;
using System.Globalization;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 地形チャンネル（0..1 か勾配）への台形の応答。min 以下と max 以上で 0、fullMin〜fullMax で 1。
    /// JSON では [min, fullMin, fullMax, max]。省略時は常に 1。
    /// </summary>
    public readonly struct RegionEcologyResponse
    {
        public readonly float Min, FullMin, FullMax, Max;
        public readonly bool Active;

        public RegionEcologyResponse(float min, float fullMin, float fullMax, float max)
        {
            Min = min;
            FullMin = fullMin;
            FullMax = fullMax;
            Max = max;
            Active = true;
        }

        public float Evaluate(float v)
        {
            if (!Active) return 1f;
            if (v <= Min || v >= Max) return 0f;
            if (v < FullMin) return (v - Min) / Math.Max(1e-6f, FullMin - Min);
            if (v > FullMax) return (Max - v) / Math.Max(1e-6f, Max - FullMax);
            return 1f;
        }
    }

    /// <summary>草タイル（`RegionGrasslandCover`）が読む草の層の値。散布関数は使わない。</summary>
    public sealed class RegionEcologyGrass
    {
        public float HeightScale = 1f;
        public float Coverage = 1f;
        public float PatchContrast = 1f;
    }

    /// <summary>
    /// 散布の1層。役割とバイオームのタグで候補を決め、mix があれば種ごとに重みを付ける。
    /// 位置は種と格子だけで決まり、アセットの数が増えても動かない（増えるのは変種の数）。
    /// </summary>
    public sealed class RegionEcologyLayer
    {
        internal RegionEcologyLayer CopyForEdit() => (RegionEcologyLayer)MemberwiseClone();
        public string Id = "";
        /// <summary>カタログの `ecologyRole` と照合する役割名（tussock / shrub / outcrop / tree など）。</summary>
        public string Role = "";
        public float SpacingM = 8f;
        public float Density = 0.5f;
        public readonly List<(string CatalogId, double Weight)> Mix = new();
        public bool Near = true;
        public bool Mid;
        public RegionEcologyResponse Grass, Moisture, Slope, Height;
        public float PatchScaleM = 120f;
        /// <summary>0 で一様、1 で群落の濃淡が強い。</summary>
        public float PatchContrast = 0.5f;
        public int ClusterMin = 1;
        public int ClusterMax = 1;
        public float ClusterRadiusM;
        /// <summary>この層の個体の周りで、下の層を置かない半径。</summary>
        public float KeepOutM;
        /// <summary>バイオーム境で、判定位置をこの距離までずらして密度を漸減させる（漸移帯）。</summary>
        public float EcotoneM = 12f;
        public float CapTileM = 32f;
        /// <summary>CapTileM 四方あたりの親個体の上限。アセットが増えても変えない。</summary>
        public int CapPerTile = 8;
        public float ScaleMin = 1f;
        public float ScaleMax = 1f;
        public float MaxTiltDeg;
        /// <summary>
        /// 0 より大きければ、近景の草の株がこの半径（m）に無い隙間にだけ群れの中心を置く。草より低い草花が埋もれないため。
        /// </summary>
        public float GapM;
        /// <summary>描く距離（m）。アセットが増えても負荷がこの距離の中に収まる。</summary>
        public float DrawM = 120f;
        /// <summary>この距離から先は LOD1 で描く（m）。</summary>
        public float Lod1M = 30f;
    }

    /// <summary>
    /// バイオームの生態プロファイル。環境パッケージとゲーム内のチャンクの両方がこの1つを読む。
    /// 正本は `Assets/Resources/RegionMap3D/Biomes/&lt;id&gt;.json`。UnityEngine 非依存。
    /// </summary>
    public sealed class RegionBiomeEcologyProfile
    {
        public static readonly string[] DefaultProfileIds = { "grassland", "alpine", "forest", "coast", "taiga", "desert" };

        public string Id = "";
        public string BiomeTag = "";
        public RegionBiome[] Biomes = Array.Empty<RegionBiome>();
        public uint Seed;
        public RegionEcologyGrass Grass = new RegionEcologyGrass();
        /// <summary>上の層ほど先に置かれ、下の層を排除する。</summary>
        public readonly List<RegionEcologyLayer> Layers = new List<RegionEcologyLayer>();

        /// <summary>バイオームに対応する既定のプロファイル ID を返す（該当なしは null）。</summary>
        public static string ProfileIdFor(RegionBiome biome)
        {
            switch (biome)
            {
                case RegionBiome.Grassland:
                    return "grassland";
                case RegionBiome.Rock:
                case RegionBiome.Tundra:
                case RegionBiome.Snow:
                    return "alpine";
                case RegionBiome.Forest:
                case RegionBiome.Rainforest:
                    return "forest";
                case RegionBiome.Coast:
                    return "coast";
                case RegionBiome.Taiga:
                    return "taiga";
                case RegionBiome.Desert:
                    return "desert";
                default:
                    return null;
            }
        }

        public bool Covers(RegionBiome biome)
        {
            for (int i = 0; i < Biomes.Length; i++)
                if (Biomes[i] == biome) return true;
            return false;
        }

        public bool AnyLayerIn(RegionChunkRing ring)
        {
            for (int i = 0; i < Layers.Count; i++)
                if (InRing(Layers[i], ring)) return true;
            return false;
        }

        public static bool InRing(RegionEcologyLayer layer, RegionChunkRing ring)
        {
            return ring == RegionChunkRing.Near ? layer.Near : ring == RegionChunkRing.Mid && layer.Mid;
        }

        public static RegionBiomeEcologyProfile Parse(string json)
        {
            Dictionary<string, object> root = RegionJson.ParseObject(json);
            var profile = new RegionBiomeEcologyProfile
            {
                Id = Str(root, "id"),
                BiomeTag = Str(root, "biomeTag"),
                Seed = (uint)Num(root, "seed", 0f),
            };

            if (root.TryGetValue("biomes", out object biomesValue) && biomesValue is List<object> biomeList)
            {
                var biomes = new List<RegionBiome>();
                foreach (object b in biomeList)
                {
                    if (b is string name && Enum.TryParse(name, true, out RegionBiome biome))
                        biomes.Add(biome);
                    else
                        throw new FormatException("生態プロファイルの biomes に不明な値があります: " + b);
                }
                profile.Biomes = biomes.ToArray();
            }

            if (root.TryGetValue("grass", out object grassValue) && grassValue is Dictionary<string, object> grass)
            {
                profile.Grass.HeightScale = Num(grass, "heightScale", 1f);
                profile.Grass.Coverage = Num(grass, "coverage", 1f);
                profile.Grass.PatchContrast = Num(grass, "patchContrast", 1f);
            }

            if (root.TryGetValue("layers", out object layersValue) && layersValue is List<object> layers)
            {
                foreach (object item in layers)
                {
                    if (!(item is Dictionary<string, object> l)) continue;
                    var layer = new RegionEcologyLayer
                    {
                        Id = Str(l, "id"),
                        Role = Str(l, "role"),
                        SpacingM = Math.Max(0.5f, Num(l, "spacingM", 8f)),
                        Density = RegionNoise.Clamp01(Num(l, "density", 0.5f)),
                        PatchScaleM = Math.Max(1f, Num(l, "patchScaleM", 120f)),
                        PatchContrast = RegionNoise.Clamp01(Num(l, "patchContrast", 0.5f)),
                        ClusterRadiusM = Math.Max(0f, Num(l, "clusterRadiusM", 0f)),
                        KeepOutM = Math.Max(0f, Num(l, "keepOutM", 0f)),
                        EcotoneM = Math.Max(0f, Num(l, "ecotoneM", 12f)),
                        CapTileM = Math.Max(4f, Num(l, "capTileM", 32f)),
                        CapPerTile = Math.Max(0, (int)Num(l, "capPerTile", 8f)),
                        MaxTiltDeg = Math.Max(0f, Num(l, "maxTiltDeg", 0f)),
                        GapM = Math.Max(0f, Num(l, "gapM", 0f)),
                        DrawM = Math.Max(1f, Num(l, "drawM", 120f)),
                        Lod1M = Math.Max(0f, Num(l, "lod1M", 30f)),
                    };
                    if (l.TryGetValue("mix", out object mix))
                    {
                        if (!(mix is List<object> entries)) throw new FormatException("mix は配列です。");
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        double total = 0;
                        foreach (object entry in entries)
                        {
                            if (!(entry is Dictionary<string, object> row)) throw new FormatException("mix の要素はオブジェクトです。");
                            string id = Str(row, "catalogId");
                            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id) ||
                                !row.TryGetValue("weight", out var raw) || !(raw is double weight) ||
                                weight < 0 || double.IsNaN(weight) || double.IsInfinity(total + weight))
                                throw new FormatException(layer.Id + ": mix の ID または重みが不正です。");
                            total += weight;
                            layer.Mix.Add((id, weight));
                        }
                        if (entries.Count > 0 && total <= 0) throw new FormatException("mix の重みの合計は正にしてください。");
                    }
                    Pair(l, "cluster", 1f, 1f, out float cMin, out float cMax);
                    layer.ClusterMin = Math.Max(1, (int)cMin);
                    layer.ClusterMax = Math.Max(layer.ClusterMin, (int)cMax);
                    Pair(l, "scale", 1f, 1f, out layer.ScaleMin, out layer.ScaleMax);
                    if (l.TryGetValue("rings", out object rings) && rings is List<object> ringList)
                    {
                        layer.Near = false;
                        foreach (object r in ringList)
                        {
                            string ring = r as string;
                            if (string.Equals(ring, "near", StringComparison.OrdinalIgnoreCase)) layer.Near = true;
                            else if (string.Equals(ring, "mid", StringComparison.OrdinalIgnoreCase)) layer.Mid = true;
                        }
                    }
                    if (l.TryGetValue("response", out object resp) && resp is Dictionary<string, object> response)
                    {
                        layer.Grass = Response(response, "grass");
                        layer.Moisture = Response(response, "moisture");
                        layer.Slope = Response(response, "slope");
                        layer.Height = Response(response, "height");
                    }
                    if (string.IsNullOrEmpty(layer.Id) || string.IsNullOrEmpty(layer.Role))
                        throw new FormatException("生態プロファイルの層には id と role が必要です。");
                    profile.Layers.Add(layer);
                }
            }
            return profile;
        }

        private static RegionEcologyResponse Response(Dictionary<string, object> o, string key)
        {
            if (!o.TryGetValue(key, out object value) || !(value is List<object> list)) return default;
            if (list.Count != 4)
                throw new FormatException("応答 " + key + " は [min, fullMin, fullMax, max] の4値です。");
            return new RegionEcologyResponse(F(list[0]), F(list[1]), F(list[2]), F(list[3]));
        }

        private static void Pair(Dictionary<string, object> o, string key, float defMin, float defMax, out float min, out float max)
        {
            min = defMin;
            max = defMax;
            if (!o.TryGetValue(key, out object value) || !(value is List<object> list) || list.Count != 2) return;
            min = F(list[0]);
            max = Math.Max(min, F(list[1]));
        }

        private static string Str(Dictionary<string, object> o, string key)
        {
            return o.TryGetValue(key, out object v) && v is string s ? s : "";
        }

        private static float Num(Dictionary<string, object> o, string key, float fallback)
        {
            return o.TryGetValue(key, out object v) && v is double d ? (float)d : fallback;
        }

        private static float F(object v)
        {
            if (v is double d) return (float)d;
            throw new FormatException("数値が必要です: " + Convert.ToString(v, CultureInfo.InvariantCulture));
        }
    }

    /// <summary>層ごとのアセットの充足段。アセットが入るとこの段が上がる。</summary>
    public enum RegionEcologyFill
    {
        /// <summary>アセット無し。層は置き場所だけ決まり、描かれない。</summary>
        Empty = 0,
        /// <summary>1原型の1変種。</summary>
        Single = 1,
        /// <summary>変種が2つ以上（反復が減る）。</summary>
        Varied = 2,
        /// <summary>変種が2つ以上で、全て LOD1 を持つ。</summary>
        VariedWithLod = 3,
    }

    /// <summary>層に割り当てたアセット（カタログ ID と変種名）。</summary>
    public readonly struct RegionEcologyAsset
    {
        public readonly string PropId;
        public readonly string Variant;

        public RegionEcologyAsset(string propId, string variant)
        {
            PropId = propId;
            Variant = variant;
        }

        public override string ToString() { return PropId + "/" + Variant; }
    }

    /// <summary>
    /// 層ごとのアセットのプール。カタログの `biomeTags` と `ecologyRole` で選び、実在するモデルだけに絞る。
    /// 並びは ID と変種名の序数順で、追加しても既存の個体の位置は変わらない（変種の割当だけが変わる）。
    /// </summary>
    public sealed class RegionEcologyPools
    {
        public readonly RegionEcologyAsset[][] ByLayer;
        public readonly RegionEcologyFill[] Fill;

        private RegionEcologyPools(RegionEcologyAsset[][] byLayer, RegionEcologyFill[] fill)
        {
            ByLayer = byLayer;
            Fill = fill;
        }

        /// <param name="hasModel">(propId, variant) のモデルがあるか。null なら全変種を有りとみなす。</param>
        /// <param name="hasLod">(propId, variant) が LOD1 を持つか。null なら LOD は数えない。</param>
        public static RegionEcologyPools Resolve(RegionBiomeEcologyProfile profile, RegionPropCatalog catalog,
            Func<string, string, bool> hasModel = null, Func<string, string, bool> hasLod = null)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            int count = profile.Layers.Count;
            var byLayer = new RegionEcologyAsset[count][];
            var fill = new RegionEcologyFill[count];
            List<RegionPropDefinition> candidates = catalog != null
                ? catalog.Filter(biomeTag: profile.BiomeTag)
                : new List<RegionPropDefinition>();

            for (int li = 0; li < count; li++)
            {
                string role = profile.Layers[li].Role;
                var assets = new List<RegionEcologyAsset>();
                foreach (RegionPropDefinition prop in candidates)
                {
                    if (!string.Equals(prop.EcologyRole, role, StringComparison.OrdinalIgnoreCase)) continue;
                    if (profile.Layers[li].Mix.Count > 0 &&
                        (prop.Lifecycle == "legacy" || prop.Lifecycle == "retired" ||
                         !profile.Layers[li].Mix.Exists(m => m.CatalogId == prop.Id && m.Weight > 0))) continue;
                    foreach (string variant in prop.MeshVariants)
                        if (hasModel == null || hasModel(prop.Id, variant))
                            assets.Add(new RegionEcologyAsset(prop.Id, variant));
                }
                assets.Sort((a, b) =>
                {
                    int c = string.CompareOrdinal(a.PropId, b.PropId);
                    return c != 0 ? c : string.CompareOrdinal(a.Variant, b.Variant);
                });
                byLayer[li] = WeightedPool(profile.Layers[li], assets);

                if (assets.Count == 0) fill[li] = RegionEcologyFill.Empty;
                else if (assets.Count == 1) fill[li] = RegionEcologyFill.Single;
                else
                {
                    bool allLod = hasLod != null;
                    for (int a = 0; allLod && a < assets.Count; a++)
                        allLod = hasLod(assets[a].PropId, assets[a].Variant);
                    fill[li] = allLod ? RegionEcologyFill.VariedWithLod : RegionEcologyFill.Varied;
                }
            }
            return new RegionEcologyPools(byLayer, fill);
        }

        // Attach also indexes ByLayer directly with hash % Length. Keep both paths identical.
        // Find the smallest whole number of copies per variant for common ratios.
        // For finer ratios round at 1024 slots, retaining every positive variant.
        private static RegionEcologyAsset[] WeightedPool(RegionEcologyLayer layer, List<RegionEcologyAsset> assets)
        {
            if (layer.Mix.Count == 0 || assets.Count < 2) return assets.ToArray();
            var counts = new Dictionary<string, int>();
            foreach (var asset in assets)
            {
                counts.TryGetValue(asset.PropId, out int count);
                counts[asset.PropId] = count + 1;
            }
            var shares = new Dictionary<string, double>();
            double total = 0;
            foreach (var item in layer.Mix)
                if (counts.TryGetValue(item.CatalogId, out int count))
                {
                    shares[item.CatalogId] = item.Weight / count;
                    total += item.Weight;
                }
            if (shares.Count < 2) return assets.ToArray();
            int slots = assets.Count;
            for (; slots < 1024; slots++)
            {
                bool exact = true;
                foreach (double share in shares.Values)
                {
                    double n = share / total * slots;
                    if (n < .5 || Math.Abs(n - Math.Round(n)) > 1e-8) { exact = false; break; }
                }
                if (exact) break;
            }
            var result = new List<RegionEcologyAsset>(slots);
            foreach (var asset in assets)
            {
                int copies = Math.Max(1, (int)Math.Round(shares[asset.PropId] / total * slots));
                for (int i = 0; i < copies; i++) result.Add(asset);
            }
            return result.ToArray();
        }

        /// <summary>個体の変種の割当。プールが空なら false。</summary>
        public bool TryPick(int layer, uint variantHash, out RegionEcologyAsset asset)
        {
            RegionEcologyAsset[] pool = layer >= 0 && layer < ByLayer.Length ? ByLayer[layer] : null;
            if (pool == null || pool.Length == 0)
            {
                asset = default;
                return false;
            }
            asset = pool[(int)(variantHash % (uint)pool.Length)];
            return true;
        }
    }
}
