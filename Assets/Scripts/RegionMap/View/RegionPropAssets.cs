using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>実モデルの1変種。LOD1・LOD2 は任意。</summary>
    public sealed class RegionPropModel
    {
        public string Variant = "";
        public GameObject Lod0;
        public GameObject Lod1;
        public GameObject Lod2;
    }

    /// <summary>実モデルのファイルの組（ファイル名だけ。読み込みは IRegionPropAssetSource）。</summary>
    public sealed class RegionPropModelFiles
    {
        public string Variant = "";
        public string Lod0 = "";
        public string Lod1 = "";
        public string Lod2 = "";
    }

    /// <summary>
    /// 実アセットの読み出し口（DS-011 の差し替え口）。Editor では RegionPropAssetDatabase が
    /// <c>Assets/Art/Models/&lt;ドメイン&gt;/&lt;カタログ ID&gt;/</c> の Unity が取り込めるモデル（FBX・OBJ など）と
    /// <c>Assets/Art/Textures/</c> の画像を返す。
    /// </summary>
    public interface IRegionPropAssetSource
    {
        /// <summary>そのカタログ ID の変種。無ければ空（プレースホルダのまま描く）。</summary>
        IReadOnlyList<RegionPropModel> Models(string domain, string catalogId);

        /// <summary>プロジェクトの中の画像（<c>Assets/</c> からのパス）。無ければ null。</summary>
        Texture2D Texture(string assetPath);
    }

    /// <summary>元のモデルの材質の名前から決める、共有の材質（写真素材の組と色の調子）。</summary>
    public sealed class RegionPropSurface
    {
        public string Key = "";
        public string ColorPath = "";
        public string NormalPath = "";
        public string RoughnessPath = "";
        /// <summary>写真素材の無い材質の色（線形）。</summary>
        public Color Linear = Color.white;
        /// <summary>写真の色に掛けるチャンネルごとの倍率（線形）。地形の色へ寄せる時に使う。</summary>
        public Color Match = Color.white;
        /// <summary>写真の色に掛ける明るさと暖かさ（-1〜1）。</summary>
        public float Value = 1f;
        public float Warmth;
        public float Roughness = 0.85f;
        public float Metallic;
        /// <summary>RoughnessPath の RGB が AO・粗さ・金属度の順に格納された材質。</summary>
        public bool PackedSurface;
        public float StoneTileMetres;
        public float TimberMapping;
        /// <summary>0 より大きい時は、絵の透明部分を抜いて両面を描く（枝葉のカード）。</summary>
        public float AlphaCutoff;
    }

    /// <summary>
    /// 実アセットの選び方。どの変種を置くかと、元の材質をどの共有の材質へ読み替えるかを、Unity の物を作らずに決める（EditMode で試す）。
    /// </summary>
    public static class RegionPropAssets
    {
        /// <summary>Editor または実行時レジストリが登録する読み出し口。null の間は実アセットを使わない。</summary>
        public static IRegionPropAssetSource Source;

        /// <summary>Source が未登録なら Resources 焼き込み済みの RegionPropAssetRegistry を補完解決する。</summary>
        public static IRegionPropAssetSource ResolveSource()
        {
            if (Source != null) return Source;
            RegionPropAssetRegistry loaded = RegionPropAssetRegistry.LoadFromResources();
            if (loaded != null) Source = loaded;
            return Source;
        }

        /// <summary>SurfaceFor が参照する全共有テクスチャの Assets 相対パス一覧（単一正本）。</summary>
        public static IReadOnlyList<string> AllSharedTexturePaths()
        {
            var paths = new List<string>
            {
                WoodSet + "raw_plank_wall_diff_2k.jpg",
                WoodSet + "raw_plank_wall_nor_gl_2k.jpg",
                WoodSet + "raw_plank_wall_rough_2k.jpg",
                StoneSet + "worn_rock_natural_01_diff_2k.jpg",
                StoneSet + "worn_rock_natural_01_nor_gl_2k.jpg",
                GraniteSet + "mossy_granite_outcrop_diff_1k.jpg",
                GraniteSet + "mossy_granite_outcrop_nor_gl_1k.jpg",
                GraniteSet + "mossy_granite_outcrop_rough_1k.jpg",
                LichenRockSet + "lichen_rock_diff_1k.jpg",
                LichenRockSet + "lichen_rock_nor_gl_1k.jpg",
                LichenRockSet + "lichen_rock_rough_1k.jpg",
                MeadowTurfSet + "Grass005_1K-JPG_Color.jpg",
                MeadowTurfSet + "Grass005_1K-JPG_NormalGL.jpg",
                MeadowTurfSet + "Grass005_1K-JPG_Roughness.jpg",
                MeadowLoamSet + "Ground009_1K-JPG_Color.jpg",
                MeadowLoamSet + "Ground009_1K-JPG_NormalGL.jpg",
                MeadowLoamSet + "Ground009_1K-JPG_Roughness.jpg",
                MeadowFoliageSet + "meadow_foliage_blade_diff_1k.jpg",
                MeadowFoliageSet + "meadow_foliage_blade_nor_gl_1k.jpg",
                MeadowFoliageSet + "meadow_foliage_blade_rough_1k.jpg",
                SandColor,
                ClothSet + "field_canvas_burlap_diff_1k.jpg",
                ClothSet + "field_canvas_burlap_nor_gl_1k.jpg",
                ClothSet + "field_canvas_burlap_rough_1k.jpg",
                IronSet + "forged_weathered_iron_diff_1k.jpg",
                IronSet + "forged_weathered_iron_nor_gl_1k.jpg",
                IronSet + "forged_weathered_iron_rough_1k.jpg",
                ConcreteSet + "Concrete034_1K-JPG_Color.jpg",
                ConcreteSet + "Concrete034_1K-JPG_NormalGL.jpg",
                BroadleafBarkColor,
                BroadleafBarkNormal,
                PlaneLeavesColor
            };
            var baked = new List<RegionPropSurface>();
            foreach (KeyValuePair<string, string> item in BakedDomains) baked.Add(BakedSurface(item.Key, item.Value));
            foreach (string asset in BakedNature.Keys) baked.Add(NatureSurface(asset));
            foreach (RegionPropSurface surface in baked)
            {
                paths.Add(surface.ColorPath);
                paths.Add(surface.NormalPath);
                paths.Add(surface.RoughnessPath);
            }
            return paths;
        }

        // レシピの木・低木（scripts/blender/build_recipe_tree.py）が使う、街路樹と共通の絵
        public const string BroadleafBarkColor = "Assets/Art/StreetTrees/Jacaranda/jacaranda_tree_trunk_diff_1k.jpg";
        public const string BroadleafBarkNormal = "Assets/Art/StreetTrees/Jacaranda/jacaranda_tree_trunk_nor_gl_1k.jpg";
        public const string PlaneLeavesColor = "Assets/Art/StreetTrees/Plane/plane_tree_leaves_rgba_1k.png";

        public const string ModelsRoot = "Assets/Art/Models";
        public const string WoodSet = "Assets/Art/Textures/CNT/weathered_pine_timber/";
        public const string StoneSet = "Assets/Art/Textures/RUB/sandstone_rubble_weathered/";
        public const string GraniteSet = "Assets/Art/Textures/NAT/mossy_granite_outcrop/";
        public const string LichenRockSet = "Assets/Art/Textures/NAT/weathered_lichen_rock/";
        public const string MeadowTurfSet = "Assets/Art/Textures/NAT/grassland_meadow_turf/";
        public const string MeadowLoamSet = "Assets/Art/Textures/NAT/grassland_loam_soil/";
        public const string MeadowFoliageSet = "Assets/Art/Textures/NAT/meadow_foliage_blade/";
        public const string ClothSet = "Assets/Art/Textures/CNT/field_canvas_burlap/";
        public const string IronSet = "Assets/Art/Textures/CNT/forged_weathered_iron/";
        private const string ConcreteSet = "Assets/Art/ModernCity/Textures/Storefront/";
        private const string BakedPrefix = "ds011_baked_";
        private static readonly Dictionary<string, string> BakedDomains = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "barrel_03", "CNT" },
            { "concrete_road_barrier_02", "STR" },
            { "lantern_01", "SET" },
            { "painted_wooden_table", "SET" },
            { "portable_generator", "MAC" },
            { "shipping_container", "CNT" },
            { "scaffold_frame", "STR" },
            { "wooden_power_pole", "STR" },
            { "pipe_valve", "MAC" },
            { "pipe_valve_handle", "MAC" },
            { "antenna_relay", "MAC" },
            { "ore_cart_rail", "MAC" },
            { "solar_array", "MAC" },
            { "dandelion_01", "NAT" },
            { "celandine_01", "NAT" },
            { "shrub_02", "NAT" },
            { "fern_02", "NAT" },
            { "moss_01", "NAT" },
            { "tree_stump_01", "NAT" },
            { "dead_tree_trunk", "NAT" },
            { "dry_branches_medium_01", "NAT" },
            { "bark_debris_01", "NAT" },
            { "root_cluster_01", "NAT" }
        };
        private static readonly HashSet<string> BakedCutoutNat = new HashSet<string>(StringComparer.Ordinal)
        {
            "dandelion_01", "celandine_01", "shrub_02", "fern_02", "moss_01"
        };
        private const string NatureTextures = "Assets/Art/Textures/NAT/";
        private const string AlpineFirTextures = "Assets/Resources/RegionMap3D/AlpineFir/";
        /// <summary>
        /// 画像の名前や置き場所がそろっていない自然物。値は色・法線・粗さの画像と、葉を切り抜くか。
        /// ここに無い `DS011_Baked_*` は名前の部分一致へ落ち、別の岩や板材の絵になる。
        /// </summary>
        private static readonly Dictionary<string, (string color, string normal, string arm, bool cutout)> BakedNature =
            new Dictionary<string, (string color, string normal, string arm, bool cutout)>(StringComparer.Ordinal)
        {
            { "fir_tree_01_bark", (NatureTextures + "fir_tree_01/fir_tree_01_bark_diff_2k.jpg",
                NatureTextures + "fir_tree_01/fir_tree_01_bark_nor_gl_2k.jpg", NatureTextures + "fir_tree_01/fir_tree_01_bark_arm_2k.jpg", false) },
            { "fir_tree_01_cards", (NatureTextures + "fir_tree_01/fir_tree_01_cards_Color.png",
                NatureTextures + "fir_tree_01/fir_tree_01_cards_NormalGL.png", NatureTextures + "fir_tree_01/fir_tree_01_cards_arm.png", true) },
            { "fir_sapling_medium_branches", (AlpineFirTextures + "FirBranches_Color.jpg", AlpineFirTextures + "FirBranches_NormalGL.jpg",
                NatureTextures + "fir_sapling_medium/fir_sapling_medium_branches_arm.png", false) },
            { "fir_sapling_medium_twigs", (AlpineFirTextures + "FirTwigs_Color.png", AlpineFirTextures + "FirTwigs_NormalGL.jpg",
                NatureTextures + "fir_sapling_medium/fir_sapling_medium_twigs_arm.png", true) },
            { "searsia_lucida", (NatureTextures + "searsia_lucida/searsia_lucida_Color.jpg",
                NatureTextures + "searsia_lucida/searsia_lucida_NormalGL.jpg", NatureTextures + "searsia_lucida/searsia_lucida_arm.png", false) },
            { "searsia_lucida_cutout", (NatureTextures + "searsia_lucida/searsia_lucida_cutout_Color.png",
                NatureTextures + "searsia_lucida/searsia_lucida_NormalGL.jpg", NatureTextures + "searsia_lucida/searsia_lucida_arm.png", true) },
            { "dry_river_pebbles", (NatureTextures + "dry_river_pebbles/dry_river_pebbles_Color.jpg",
                NatureTextures + "dry_river_pebbles/dry_river_pebbles_NormalGL.jpg", NatureTextures + "dry_river_pebbles/dry_river_pebbles_arm.png", false) },
            { "ganges_river_pebbles", (NatureTextures + "ganges_river_pebbles/ganges_river_pebbles_Color.jpg",
                NatureTextures + "ganges_river_pebbles/ganges_river_pebbles_NormalGL.jpg", NatureTextures + "ganges_river_pebbles/ganges_river_pebbles_arm.png", false) },
            { "rock_moss_set_01", (NatureTextures + "rock_moss_set_01/rock_moss_set_01_diff_2k.jpg",
                NatureTextures + "rock_moss_set_01/rock_moss_set_01_nor_gl_2k.jpg", NatureTextures + "rock_moss_set_01/rock_moss_set_01_arm_2k.jpg", false) },
            { "rock_moss_set_02", (NatureTextures + "rock_moss_set_02/rock_moss_set_02_diff_2k.jpg",
                NatureTextures + "rock_moss_set_02/rock_moss_set_02_nor_gl_2k.jpg", NatureTextures + "rock_moss_set_02/rock_moss_set_02_arm_2k.jpg", false) },
            { "boulder_01", (NatureTextures + "boulder_01/boulder_01_diff_2k.jpg",
                NatureTextures + "boulder_01/boulder_01_nor_gl_2k.jpg", NatureTextures + "boulder_01/boulder_01_arm_2k.jpg", false) },
            { "namaqualand_boulder_04", (NatureTextures + "namaqualand_boulder_04/namaqualand_boulder_04_diff_2k.jpg",
                NatureTextures + "namaqualand_boulder_04/namaqualand_boulder_04_nor_gl_2k.jpg", NatureTextures + "namaqualand_boulder_04/namaqualand_boulder_04_arm_2k.jpg", false) },
            // 花崗岩は苔岩と同じ形・UV で、色だけを塗り替えたもの
            { "rock_moss_set_01_granite", (NatureTextures + "rock_moss_set_01_granite/rock_moss_set_01_granite_diff_2k.jpg",
                NatureTextures + "rock_moss_set_01/rock_moss_set_01_nor_gl_2k.jpg", NatureTextures + "rock_moss_set_01/rock_moss_set_01_arm_2k.jpg", false) }
        };
        // 砂は既にある ambientCG Ground054 の色だけを使う（MapGenerator の法線は取り込みの設定が legacy のままなので使わない）
        public const string SandColor = "Assets/Resources/MapGenerator/Textures/Ground054_1K-JPG/Ground054_1K-JPG_Color.jpg";

        /// <summary>
        /// `worn_rock_natural_01_diff_2k` の画素の平均（線形、2048² 全部）。黄白で r/g 1.44。
        /// </summary>
        public static readonly Color StoneTextureMean = new Color(0.3968f, 0.2761f, 0.1449f, 1f);

        /// <summary>
        /// 地形の転がる岩の色の平均（線形、r/g 2.14）。`RegionSandstone.hlsl` の block の式
        /// （(0.56,0.37,0.28)〜(0.85,0.62,0.44) × 鉱物 0.79〜1.22 × むら 0.74〜1.10、sRGB）を一様な乱数で平均して線形にした値。
        /// 本人の選択（2026-11-27「赤い砂岩に合わせる」）で、砂岩の Props の写真の平均をこの色へ寄せる。
        /// </summary>
        public static readonly Color LooseRockMean = new Color(0.4051f, 0.1889f, 0.0957f, 1f);

        /// <summary>Ground054 の色の画素の平均（線形、r/g 1.29）と、地形の土の色の平均（`RegionSandstone.hlsl` の soil の式、線形、r/g 1.73）。</summary>
        public static readonly Color SandTextureMean = new Color(0.3331f, 0.2588f, 0.1562f, 1f);
        public static readonly Color SoilMean = new Color(0.4798f, 0.2779f, 0.1370f, 1f);

        /// <summary>瓦礫の裾の砂（Dryland_Skirt・Fine_Sand）に掛ける倍率。Ground054 の黄色い砂を地形の土の色へそろえる。</summary>
        public static Color SandMatch => new Color(SoilMean.r / SandTextureMean.r, SoilMean.g / SandTextureMean.g, SoilMean.b / SandTextureMean.b, 1f);

        /// <summary>
        /// 画面での補正（線形）。平均の色をそろえただけでは、砂塵・足元のなじみ（V7）と材質の変種で Props の岩が地形の岩より黄色く残った。
        /// 瓦礫の視点（seed 9・8）で、同じ絵の地形の岩と Props の岩の画素の平均の比（チャンネルごと、4 通りの平均）を掛ける（DS-011 8.1節）。
        /// </summary>
        public static readonly Color StoneRenderCalibration = new Color(0.950f, 0.771f, 0.731f, 1f);

        /// <summary>砂岩の写真に掛けるチャンネルごとの倍率（線形）。写真の模様は残し、平均の色だけを地形の岩にそろえる。</summary>
        public static Color StoneMatch => new Color(
            LooseRockMean.r / StoneTextureMean.r * StoneRenderCalibration.r,
            LooseRockMean.g / StoneTextureMean.g * StoneRenderCalibration.g,
            LooseRockMean.b / StoneTextureMean.b * StoneRenderCalibration.b, 1f);

        /// <summary>草原（DS-012 サンプル）専用のモデル変種・ファミリか判定する（砂岩シーンへの混入防止用）。</summary>
        public static bool IsGrasslandVariant(string propId, string variant)
        {
            if (propId == "nat_grass_tussock" || propId == "nat_grassland_outcrop" ||
                propId == "nat_meadow_shrub" || propId == "nat_meadow_turf_skirt")
                return true;
            if (string.IsNullOrEmpty(variant)) return false;
            string v = variant.ToLowerInvariant();
            return v.Contains("mossy_") || v.Contains("meadow_") || v.Contains("trail_gravel_patch") ||
                   v.Contains("post_end_cairn") || v.Contains("rail_2bar_intact") ||
                   v.Contains("rail_3bar_pasture") || v.Contains("sagging_weathered_span") ||
                   v.Contains("lush_meadow_clump") || v.Contains("seeded_tall_grass") ||
                   v.Contains("trailside_short_tuft") || v.Contains("moss_capped_boulder") ||
                   v.Contains("rounded_granite_shelf") || v.Contains("split_fieldstone_cluster") ||
                   v.Contains("leafy_hedge_shrub") || v.Contains("windswept_low_bush") ||
                   v.Contains("turf_mound_ring") || v.Contains("worn_trail_verge");
        }

        /// <summary>バイオームに応じて配置候補のモデル変種を明示分離する。</summary>
        public static IReadOnlyList<RegionPropModel> FilterModelsForBiome(
            string propId, IReadOnlyList<RegionPropModel> models, RegionBiome biome, bool allowGrasslandVariants)
        {
            if (models == null || models.Count == 0) return Array.Empty<RegionPropModel>();
            var filtered = new List<RegionPropModel>(models.Count);
            if (!allowGrasslandVariants || biome == RegionBiome.Desert)
            {
                for (int i = 0; i < models.Count; i++)
                {
                    if (!IsGrasslandVariant(propId, models[i].Variant))
                        filtered.Add(models[i]);
                }
                return filtered;
            }

            // 草原・湿潤バイオーム側: 草原専用バリアントがあれば優先し、砂岩専用（marker- / sandstone）は除外する
            for (int i = 0; i < models.Count; i++)
            {
                string v = models[i].Variant ?? "";
                if (IsGrasslandVariant(propId, v))
                    filtered.Add(models[i]);
            }
            if (filtered.Count > 0) return filtered;

            for (int i = 0; i < models.Count; i++)
            {
                string v = (models[i].Variant ?? "").ToLowerInvariant();
                if (!v.Contains("sandstone") && !v.StartsWith("marker-", StringComparison.Ordinal))
                    filtered.Add(models[i]);
            }
            return filtered;
        }

        /// <summary>バイオーム別の地面なじませ色（display sRGB）。</summary>
        public static Color GroundColorFor(RegionBiome biome)
        {
            RegionBiomeSurfaceProfile profile = RegionBiomeSurface.ProfileFor(biome);
            return new Color(profile.GroundSkirtR, profile.GroundSkirtG, profile.GroundSkirtB, 1f);
        }

        /// <summary>バイオーム別の苔色（display sRGB）。</summary>
        public static Color MossColorFor(RegionBiome biome)
        {
            RegionBiomeSurfaceProfile profile = RegionBiomeSurface.ProfileFor(biome);
            return new Color(profile.MossR, profile.MossG, profile.MossB, 1f);
        }

        /// <summary>変種名がモデルに無かった回数（黙って消さずに近い変種へ戻した回数）。</summary>
        public static int VariantFallbacks;

        /// <summary>
        /// 変種名に合うモデル。完全一致、次に「原型ID__変種名」の一致。どちらも無ければ番号で選んだ別の変種へ戻し、
        /// <see cref="VariantFallbacks"/> を数える（以前は配置ごと消えていた）。モデルが1つも無ければ null。
        /// </summary>
        public static RegionPropModel MatchVariant(IReadOnlyList<RegionPropModel> models, string variant, int memberIndex)
        {
            if (models == null || models.Count == 0) return null;
            if (!string.IsNullOrEmpty(variant))
            {
                for (int i = 0; i < models.Count; i++)
                    if (models[i].Variant == variant) return models[i];
                string suffix = "__" + variant;
                for (int i = 0; i < models.Count; i++)
                    if (models[i].Variant != null && models[i].Variant.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return models[i];
            }
            VariantFallbacks++;
            return models[(memberIndex & int.MaxValue) % models.Count];
        }

        /// <summary>カタログ ID の頭（nat_・rub_ …）をドメインのフォルダの名前（NAT・RUB …）にする。</summary>
        public static string DomainOf(string catalogId)
        {
            if (string.IsNullOrEmpty(catalogId)) return "";
            int cut = catalogId.IndexOf('_');
            return (cut > 0 ? catalogId.Substring(0, cut) : catalogId).ToUpperInvariant();
        }

        /// <summary>
        /// ファイル名（拡張子つき・なしどちらでも）を変種ごとにまとめる。末尾の _lod0〜_lod2 は同じ変種の LOD、
        /// 末尾に lod の無いファイルは LOD0 だけの変種。並びは変種の名前の順。
        /// </summary>
        public static List<RegionPropModelFiles> GroupModelFiles(IEnumerable<string> fileNames)
        {
            var byVariant = new SortedDictionary<string, RegionPropModelFiles>(StringComparer.Ordinal);
            foreach (string file in fileNames)
            {
                if (string.IsNullOrEmpty(file)) continue;
                string name = System.IO.Path.GetFileNameWithoutExtension(file);
                string lower = name.ToLowerInvariant();
                int lod = 0;
                string variant = name;
                if (lower.EndsWith("_lod0", StringComparison.Ordinal) || lower.EndsWith("_lod1", StringComparison.Ordinal)
                    || lower.EndsWith("_lod2", StringComparison.Ordinal))
                {
                    lod = lower[lower.Length - 1] - '0';
                    variant = name.Substring(0, name.Length - 5);
                }
                if (!byVariant.TryGetValue(variant, out RegionPropModelFiles entry))
                {
                    entry = new RegionPropModelFiles { Variant = variant };
                    byVariant[variant] = entry;
                }
                if (lod == 0) entry.Lod0 = file;
                else if (lod == 1) entry.Lod1 = file;
                else entry.Lod2 = file;
            }
            var result = new List<RegionPropModelFiles>();
            foreach (RegionPropModelFiles entry in byVariant.Values)
                if (entry.Lod0.Length > 0) result.Add(entry);
            return result;
        }

        /// <summary>
        /// 置く変種の番号。損傷・組み方・形の値（intact・broken_mid・fallen_drum など）が変種の名前に含まれればその中から、
        /// 含まれなければ全部から選ぶ。同じ群れ（ClusterIndex）の中では MemberIndex が隣の物どうしで別の変種になる
        /// （瓦礫を2つ以上並べても同じ物に見えないように）。
        /// </summary>
        public static int PickVariant(RegionPropInstance inst, IReadOnlyList<string> variants)
        {
            if (variants == null || variants.Count == 0) return -1;
            var candidates = new List<int>();
            foreach (string token in MatchTokens(inst))
            {
                for (int i = 0; i < variants.Count; i++)
                    if (variants[i].IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0 && !candidates.Contains(i))
                        candidates.Add(i);
                if (candidates.Count > 0) break;
            }
            if (candidates.Count == 0)
                for (int i = 0; i < variants.Count; i++) candidates.Add(i);
            uint h = RegionNoise.Hash(inst.ClusterIndex, StableHash(inst.PropId), 4127u);
            int start = (int)(h % (uint)candidates.Count);
            return candidates[(start + Math.Max(0, inst.MemberIndex) + Math.Max(0, inst.StackLayer)) % candidates.Count];
        }

        private static IEnumerable<string> MatchTokens(RegionPropInstance inst)
        {
            // 木箱の見本列と横倒しの樽は、損傷の部分一致より指定の形を優先する。
            bool meshFirst = inst.Role == "CampShowcase"
                || inst.PropId == "cnt_wood_crate" && inst.Role == "ShowcaseRow"
                || inst.PropId == "cnt_wood_barrel" && inst.ConstructionVariant == "tipped_sideways";
            string[] direct = meshFirst
                ? new[] { inst.MeshVariant, inst.DamageState, inst.ConstructionVariant }
                : inst.PropId == "cnt_wood_crate"
                ? new[] { inst.DamageState, inst.MeshVariant, inst.ConstructionVariant }
                : new[] { inst.DamageState, inst.ConstructionVariant, inst.MeshVariant };
            foreach (string value in direct)
                if (!string.IsNullOrEmpty(value) && value != "default") yield return value;
            string damage = (inst.DamageState ?? "").ToLowerInvariant();
            if (damage.StartsWith("collapsed", StringComparison.Ordinal) || damage.StartsWith("ruined", StringComparison.Ordinal))
                yield return "collapsed";
            if (damage.Length > 0 && damage != "pristine" && damage != "intact")
                yield return "damaged";
            if (damage == "pristine" || damage == "worn_chipped" || damage == "worn")
                yield return "intact";
        }

        private static int StableHash(string s)
        {
            unchecked
            {
                int h = (int)2166136261;
                if (s != null)
                    foreach (char c in s) h = (h ^ c) * 16777619;
                return h;
            }
        }

        /// <summary>
        /// 元のモデルの材質の名前（GameProjects の GLB の材質名。wood・Sandstone_PBR_Pale・P0_Fine_Sand など）から共有の材質を決める。
        /// 色の調子は名前の Pale・Warm・Deep・Dark などで変える。
        /// </summary>
        public static RegionPropSurface SurfaceFor(string sourceMaterialName, bool weatherGrassland = false)
        {
            string raw = sourceMaterialName ?? "";
            int instanceSuffix = raw.IndexOf(" (Instance)", StringComparison.Ordinal);
            if (instanceSuffix >= 0) raw = raw.Substring(0, instanceSuffix);
            string n = raw.ToLowerInvariant();
            var s = new RegionPropSurface { Key = n };
            if (n.StartsWith(BakedPrefix, StringComparison.Ordinal))
            {
                string asset = n.Substring(BakedPrefix.Length);
                if (BakedDomains.TryGetValue(asset, out string domain))
                    return BakedSurface(asset, domain);
                if (BakedNature.ContainsKey(asset)) return NatureSurface(asset);
            }
            if (n == "plane_tree_leaves")
            {
                s.ColorPath = PlaneLeavesColor;
                s.AlphaCutoff = 0.45f;
                s.Roughness = 0.72f;
                return s;
            }
            if (n == "broadleaf_bark")
            {
                s.ColorPath = BroadleafBarkColor;
                s.NormalPath = BroadleafBarkNormal;
                s.Roughness = 0.92f;
                return s;
            }
            if (n == "survey_concrete" || n == "concrete_fracture")
            {
                s.ColorPath = ConcreteSet + "Concrete034_1K-JPG_Color.jpg";
                s.NormalPath = ConcreteSet + "Concrete034_1K-JPG_NormalGL.jpg";
                s.Roughness = 0.89f;
                if (n == "concrete_fracture") s.Value = .78f;
                return s;
            }
            if (n == "solar_cell")
            {
                s.Linear = new Color(.019f, .037f, .075f, 1f);
                s.Roughness = .24f;
                s.Metallic = .25f;
                return s;
            }
            if (n == "survey_bronze" || n == "survey_bronze_stamp" || n == "mat_metal_agedcopper")
            {
                s.Linear = n == "survey_bronze_stamp"
                    ? new Color(0.079f, 0.043f, 0.022f, 1f)
                    : new Color(0.39f, 0.232f, 0.092f, 1f);
                s.Metallic = 0.62f;
                s.Roughness = 0.48f;
                return s;
            }
            if (n.Contains("fabric") || n.Contains("canvas") || n.Contains("burlap") ||
                n.Contains("rope") || n.Contains("lashing"))
            {
                s.ColorPath = ClothSet + "field_canvas_burlap_diff_1k.jpg";
                s.NormalPath = ClothSet + "field_canvas_burlap_nor_gl_1k.jpg";
                s.RoughnessPath = ClothSet + "field_canvas_burlap_rough_1k.jpg";
                s.Linear = new Color(0.41f, 0.30f, 0.17f, 1f);
                s.Value = n.Contains("bleached") ? 1.34f : n.Contains("rope") ? 0.85f : 1.0f;
                s.Warmth = n.Contains("bleached") ? -0.5f : 0.3f;
                s.Roughness = 0.94f;
                return s;
            }
            if (n.Contains("iron") || n.Contains("metal") || n.StartsWith("steel_", StringComparison.Ordinal))
            {
                s.Key = n.StartsWith("steel_", StringComparison.Ordinal) ? n : "iron";
                s.Linear = new Color(0.103f, 0.086f, 0.071f, 1f);
                s.ColorPath = IronSet + "forged_weathered_iron_diff_1k.jpg";
                s.NormalPath = IronSet + "forged_weathered_iron_nor_gl_1k.jpg";
                s.RoughnessPath = IronSet + "forged_weathered_iron_rough_1k.jpg";
                s.Metallic = 0.72f;
                s.Roughness = 0.58f;
                if (n == "steel_zinc") { s.Value = 1.7f; s.Warmth = -.65f; }
                if (n == "steel_rusted") { s.Value = .90f; s.Warmth = .8f; s.Metallic = .42f; }
                return s;
            }
            if (n.Contains("pigment") || n.Contains("paint"))
            {
                s.Key = "pigment";
                s.Linear = new Color(0.16f, 0.079f, 0.033f, 1f);
                s.Roughness = 0.83f;
                return s;
            }
            if (n.Contains("wood") || n.Contains("plank") || n.Contains("timber") || n.Contains("bark"))
            {
                s.ColorPath = WoodSet + "raw_plank_wall_diff_2k.jpg";
                s.NormalPath = WoodSet + "raw_plank_wall_nor_gl_2k.jpg";
                s.RoughnessPath = WoodSet + "raw_plank_wall_rough_2k.jpg";
                if (n.Contains("charred")) s.Value = 0.36f;
                else if (n.Contains("bark")) { s.Value = 0.62f; s.Warmth = 0.1f; s.Roughness = 0.92f; }
                else if (n.Contains("bleached") || n.Contains("drift")) { s.Value = 1.22f; s.Warmth = -0.6f; }
                else if (n.Contains("light")) s.Value = 1.12f;
                else if (n.Contains("split")) s.Value = 1.05f;
                else if (n.Contains("end")) { s.Value = 0.88f; s.Warmth = 0.2f; }
                if (weatherGrassland && (n.Contains("timber") || n.Contains("wood")) && !n.Contains("bark"))
                {
                    s.TimberMapping = n.Contains("end") ? 2f : 1f;
                    s.Value *= 0.86f;
                    s.Warmth = -0.35f;
                    s.Roughness = 0.86f;
                }
                return s;
            }
            if (n.Contains("granite"))
            {
                s.ColorPath = GraniteSet + "mossy_granite_outcrop_diff_1k.jpg";
                s.NormalPath = GraniteSet + "mossy_granite_outcrop_nor_gl_1k.jpg";
                s.RoughnessPath = GraniteSet + "mossy_granite_outcrop_rough_1k.jpg";
                s.Roughness = 0.85f;
                if (n.Contains("pale") || n.Contains("limestone")) { s.Value = 1.16f; s.Warmth = 0.15f; }
                else if (n.Contains("shaded")) { s.Value = 0.78f; s.Warmth = -0.15f; }
                else if (n.Contains("mossy")) { s.Value = 0.98f; s.Warmth = -0.10f; }
                if (weatherGrassland)
                {
                    s.ColorPath = LichenRockSet + "lichen_rock_diff_1k.jpg";
                    s.NormalPath = LichenRockSet + "lichen_rock_nor_gl_1k.jpg";
                    s.RoughnessPath = LichenRockSet + "lichen_rock_rough_1k.jpg";
                    s.StoneTileMetres = 1.35f;
                    s.Value *= 2.10f;
                    s.Warmth = -0.15f;
                }
                return s;
            }
            if (n.Contains("turf"))
            {
                s.ColorPath = MeadowTurfSet + "Grass005_1K-JPG_Color.jpg";
                s.NormalPath = MeadowTurfSet + "Grass005_1K-JPG_NormalGL.jpg";
                s.RoughnessPath = MeadowTurfSet + "Grass005_1K-JPG_Roughness.jpg";
                s.Roughness = 0.90f;
                return s;
            }
            if (n.Contains("loam"))
            {
                s.ColorPath = MeadowLoamSet + "Ground009_1K-JPG_Color.jpg";
                s.NormalPath = MeadowLoamSet + "Ground009_1K-JPG_NormalGL.jpg";
                s.RoughnessPath = MeadowLoamSet + "Ground009_1K-JPG_Roughness.jpg";
                s.Roughness = 0.95f;
                return s;
            }
            if (n.Contains("grass") || n.Contains("foliage") || n.Contains("shrub") || n.Contains("leaf"))
            {
                s.ColorPath = MeadowFoliageSet + "meadow_foliage_blade_diff_1k.jpg";
                s.NormalPath = MeadowFoliageSet + "meadow_foliage_blade_nor_gl_1k.jpg";
                s.RoughnessPath = MeadowFoliageSet + "meadow_foliage_blade_rough_1k.jpg";
                s.Roughness = 0.68f;
                if (n.Contains("seeded") || n.Contains("ochre")) { s.Value = 1.14f; s.Warmth = 0.85f; }
                else if (n.Contains("shrub") || n.Contains("leaf")) { s.Value = 0.86f; s.Warmth = -0.15f; }
                else { s.Value = 1.02f; s.Warmth = -0.05f; }
                return s;
            }
            if ((n.Contains("sand") && !n.Contains("sandstone")) || n.Contains("skirt") || n.Contains("ash"))
            {
                s.ColorPath = SandColor;
                s.Roughness = 0.95f;
                if (n.Contains("ash")) { s.Value = 0.55f; s.Warmth = -0.8f; }
                else s.Match = SandMatch;
                return s;
            }
            // 残りは砂岩（sandstone・Sandstone_PBR_*・P0_Sandstone*・P0_Monolith_Stone・P0_Charred_Stone）
            s.ColorPath = StoneSet + "worn_rock_natural_01_diff_2k.jpg";
            s.NormalPath = StoneSet + "worn_rock_natural_01_nor_gl_2k.jpg";
            s.Match = StoneMatch;
            s.Roughness = 0.88f;
            if (n.Contains("charred")) s.Value = 0.42f;
            else if (n.Contains("pale")) { s.Value = 1.14f; s.Warmth = -0.2f; }
            else if (n.Contains("light")) s.Value = 1.10f;
            else if (n.Contains("warm")) { s.Value = 1.0f; s.Warmth = 0.6f; }
            else if (n.Contains("deep")) { s.Value = 0.80f; s.Warmth = 0.3f; }
            else if (n.Contains("dark")) s.Value = 0.74f;
            else if (n.Contains("monolith")) { s.Value = 0.9f; s.Warmth = -0.5f; }
            return s;
        }

        private static RegionPropSurface NatureSurface(string asset)
        {
            (string color, string normal, string arm, bool cutout) maps = BakedNature[asset];
            return new RegionPropSurface
            {
                Key = BakedPrefix + asset,
                ColorPath = maps.color,
                NormalPath = maps.normal,
                RoughnessPath = maps.arm,
                PackedSurface = true,
                AlphaCutoff = maps.cutout ? 0.5f : 0f
            };
        }

        private static RegionPropSurface BakedSurface(string asset, string domain)
        {
            string map = $"Assets/Art/Textures/{domain}/{asset}/{asset}";
            if (domain == "NAT") // asset_kit_batch.py の meadow-plants / forest-floor の出力名
            {
                bool cutout = BakedCutoutNat.Contains(asset);
                return new RegionPropSurface
                {
                    Key = BakedPrefix + asset,
                    ColorPath = map + (cutout ? "_Color.png" : "_Color.jpg"),
                    NormalPath = map + "_NormalGL.jpg",
                    RoughnessPath = map + "_arm.png",
                    PackedSurface = true,
                    AlphaCutoff = cutout ? 0.5f : 0f
                };
            }
            string resolution = asset == "shipping_container" ? "2k" : "1k";
            return new RegionPropSurface
            {
                Key = BakedPrefix + asset,
                ColorPath = $"{map}_diff_{resolution}.jpg",
                NormalPath = $"{map}_nor_gl_{resolution}.jpg",
                RoughnessPath = $"{map}_arm_{resolution}.jpg",
                PackedSurface = true
            };
        }

        /// <summary>
        /// モデル1つが群れ全体（大きな塊・中くらいの欠片・細かな破片の3層）を持つ Props。GameProjects の瓦礫の GLB は
        /// 1ファイルが1配置（clusterRole CorePile、50 前後の部品）なので、配置の CorePile にだけ置き、中と細かい層の個体はモデルが受け持つ。
        /// </summary>
        public static bool IsClusterModel(string catalogId)
        {
            return catalogId == "rub_stone_rubble_pile" || catalogId == "rub_masonry_blocks";
        }

        /// <summary>群れ全体のモデルの時、この個体は CorePile のモデルが受け持つので置かない。</summary>
        public static bool CoveredByClusterModel(RegionPropInstance inst)
        {
            return IsClusterModel(inst.PropId) && inst.Role != "CorePile";
        }

        /// <summary>
        /// 実モデルを置く時の倍率。モデルの横の大きい方の幅を、カタログの寸法×個体の倍率の横の大きい方へ合わせ（配置の計算と同じ大きさにする）、
        /// 個体の縦横比（V1 の不均一な倍率）は残す。
        /// </summary>
        public static Vector3 FitScale(RegionPropInstance inst, Vector3 modelSize)
        {
            // Crossarms may extend beyond the catalogue's ground footprint. Fit the shaft by its height.
            if (inst.PropId == "str_utility_pole" && modelSize.y > 1e-4f)
                return Vector3.one * (inst.DimensionsY * inst.ScaleY / modelSize.y);
            // 群れ全体のモデルは作った大きさのまま（個体の倍率の平均だけ掛ける）。CorePile の寸法は塊1つの大きさなので合わせない
            if (IsClusterModel(inst.PropId))
            {
                float mean = (inst.ScaleX + inst.ScaleY + inst.ScaleZ) / 3f;
                return new Vector3(mean, mean, mean);
            }
            float targetXZ = Math.Max(inst.DimensionsX * inst.ScaleX, inst.DimensionsZ * inst.ScaleZ);
            float modelXZ = Math.Max(modelSize.x, modelSize.z);
            float s = modelXZ > 1e-4f && targetXZ > 1e-4f ? Mathf.Clamp(targetXZ / modelXZ, 0.05f, 8f) : 1f;
            float meanXZ = Math.Max(1e-4f, 0.5f * (inst.ScaleX + inst.ScaleZ));
            return new Vector3(s * inst.ScaleX / meanXZ, s * inst.ScaleY / meanXZ, s * inst.ScaleZ / meanXZ);
        }
    }
}
