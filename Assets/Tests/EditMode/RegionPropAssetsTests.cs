using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    /// <summary>DS-011 の実アセットの差し替え口（RegionPropAssets）の選び方。</summary>
    public class RegionPropAssetsTests
    {
        /// <summary>散布は根のノードの変換を捨てて頂点だけを描く。その経路で実寸になり、立っていること。</summary>
        [Test]
        public void ScatteredModels_AreLifeSizeInRootSpace()
        {
            var registry = Resources.Load<RegionPropAssetRegistry>("RegionMap3D/RegionPropAssetRegistry");
            var wrong = new List<string>();
            int measured = 0;
            foreach (RegionPropDefinition prop in RegionPropCatalog.LoadDefault().Props)
            {
                if (string.IsNullOrEmpty(prop.EcologyRole)) continue;
                var models = ((IRegionPropAssetSource)registry).Models(RegionPropAssets.DomainOf(prop.Id), prop.Id);
                if (models == null) continue;
                foreach (RegionPropModel model in models)
                foreach (GameObject lod in new[] { model.Lod0, model.Lod1, model.Lod2 })
                {
                    if (lod == null) continue;
                    float low = float.MaxValue, high = float.MinValue;
                    foreach (MeshFilter filter in lod.GetComponentsInChildren<MeshFilter>(true))
                    {
                        Matrix4x4 local = lod.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                        Bounds b = filter.sharedMesh.bounds;
                        for (int i = 0; i < 8; i++)
                        {
                            float y = local.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents,
                                new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))).y;
                            low = Mathf.Min(low, y);
                            high = Mathf.Max(high, y);
                        }
                    }
                    measured++;
                    float ratio = (high - low) / prop.DimensionsFor(model.Variant).Y;
                    if (!(ratio > .25f && ratio < 4f)) wrong.Add(lod.name + " " + (high - low).ToString("0.000") + " m");
                }
            }
            Assert.Greater(measured, 90);
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }

        /// <summary>描画は材質を名前から選び直す。表に無い焼き込み素材は黙って岩の絵になるため、モデル自身の絵と切り抜きに一致させる。</summary>
        [Test]
        public void ScatteredModels_KeepTheirOwnBakedTexture()
        {
            var registry = Resources.Load<RegionPropAssetRegistry>("RegionMap3D/RegionPropAssetRegistry");
            var wrong = new SortedSet<string>();
            int checkedMaterials = 0;
            foreach (RegionPropDefinition prop in RegionPropCatalog.LoadDefault().Props)
            {
                if (string.IsNullOrEmpty(prop.EcologyRole)) continue;
                var models = ((IRegionPropAssetSource)registry).Models(RegionPropAssets.DomainOf(prop.Id), prop.Id);
                if (models == null) continue;
                foreach (RegionPropModel model in models)
                foreach (GameObject lod in new[] { model.Lod0, model.Lod1, model.Lod2 })
                {
                    if (lod == null) continue;
                    foreach (MeshRenderer renderer in lod.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (Material material in renderer.sharedMaterials)
                    {
                        if (material == null || !material.name.StartsWith("DS011_Baked_")) continue;
                        checkedMaterials++;
                        RegionPropSurface surface = RegionPropAssets.SurfaceFor(material.name);
                        // モデルが絵を持たない素材は、表に載っているか（粗さをまとめた画像が付くか）で確かめる
                        if (!surface.PackedSurface) { wrong.Add(prop.Id + " " + material.name + ": " + surface.ColorPath); continue; }
                        string own = material.HasProperty("_BaseMap") ? UnityEditor.AssetDatabase.GetAssetPath(material.GetTexture("_BaseMap")) : "";
                        if (string.IsNullOrEmpty(own)) continue;
                        foreach (string map in new[] { surface.ColorPath, surface.NormalPath, surface.RoughnessPath })
                            if (((IRegionPropAssetSource)registry).Texture(map) == null) wrong.Add(prop.Id + " " + material.name + ": not in registry " + map);
                        if (surface.ColorPath != own) wrong.Add(prop.Id + " " + material.name + ": " + surface.ColorPath);
                        else if (material.IsKeywordEnabled("_ALPHATEST_ON") && surface.AlphaCutoff <= 0f)
                            wrong.Add(prop.Id + " " + material.name + ": no cutout");
                    }
                }
            }
            // 既知の不具合（VFR-002、2026-12-23）：モデルが絵を持たず、前の検査が見落としていた岩3種。直したら行を消す
            var known = new[]
            {
                "nat_scan_boulder DS011_Baked_boulder_01", "nat_scan_boulder DS011_Baked_namaqualand_boulder_04",
                "nat_scan_boulder DS011_Baked_rock_moss_set_02"
            };
            foreach (string item in known)
                Assert.AreEqual(1, wrong.RemoveWhere(w => w.StartsWith(item + ":")), item + " は直っている。一覧から消す");
            Assert.Greater(checkedMaterials, 0);
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }

        [Test]
        public void GroupModelFiles_PairsLodsAndKeepsSingleFiles()
        {
            List<RegionPropModelFiles> groups = RegionPropAssets.GroupModelFiles(new[]
            {
                "x/str_ruin_pillar__intact_column_lod1.fbx",
                "x/str_ruin_pillar__intact_column_lod0.fbx",
                "x/wall-intact.fbx",
                "x/only_lod1_lod1.fbx"
            });
            Assert.AreEqual(2, groups.Count, "LOD0 の無い組は使わない");
            Assert.AreEqual("str_ruin_pillar__intact_column", groups[0].Variant);
            Assert.AreEqual("x/str_ruin_pillar__intact_column_lod0.fbx", groups[0].Lod0);
            Assert.AreEqual("x/str_ruin_pillar__intact_column_lod1.fbx", groups[0].Lod1);
            Assert.AreEqual("", groups[0].Lod2);
            Assert.AreEqual("wall-intact", groups[1].Variant);
            Assert.AreEqual("", groups[1].Lod1);
        }

        [Test]
        public void GroupModelFiles_Lod2BelongsToTheSameVariant()
        {
            var groups = RegionPropAssets.GroupModelFiles(new[] {
                "a_LOD2.fbx", "b_lod2.fbx", "a_lod0.fbx", "a_lod1.fbx", "c_lod20.fbx"
            });
            Assert.AreEqual(2, groups.Count);
            Assert.AreEqual("a", groups[0].Variant);
            Assert.AreEqual("a_LOD2.fbx", groups[0].Lod2);
            Assert.AreEqual("c_lod20", groups[1].Variant);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void RuntimeRegistry_PropViewPreservesNearAndCullThresholds(int count)
        {
            var previous = RegionPropAssets.Source;
            var registry = ScriptableObject.CreateInstance<RegionPropAssetRegistry>();
            var root = new GameObject("lod_test");
            try
            {
                GameObject Template()
                {
                    var template = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    template.transform.SetParent(root.transform, false);
                    return template;
                }
                var variant = new RegionPropAssetRegistry.VariantEntry {
                    Variant = "tree_a", Lod0 = Template(), Lod1 = Template(), Lod2 = count == 3 ? Template() : null
                };
                const string id = "nat_meadow_broadleaf";
                registry.Catalogs.Add(new RegionPropAssetRegistry.CatalogEntry {
                    Domain = "NAT", CatalogId = id, Variants = { variant }
                });
                RegionPropAssets.Source = registry;
                Assert.AreSame(variant.Lod2, registry.Models("NAT", id)[0].Lod2);
                var slice = new RegionPropProofSlice { UseRealAssets = true };
                slice.Instances.Add(new RegionPropInstance { PropId = id, MeshVariant = variant.Variant });
                var view = RegionPropView.AddTo(root.transform, slice);
                var levels = view.RealRoot.GetComponentInChildren<LODGroup>(true).GetLODs();
                Assert.AreEqual(count, levels.Length);
                Assert.AreEqual(0.10f, levels[0].screenRelativeTransitionHeight);
                Assert.AreEqual(0.012f, levels[count - 1].screenRelativeTransitionHeight);
                for (int i = 0; i < count; i++)
                {
                    Assert.AreEqual("LOD" + i, levels[i].renderers[0].name);
                    if (i > 0) Assert.Less(levels[i].screenRelativeTransitionHeight, levels[i-1].screenRelativeTransitionHeight);
                }
            }
            finally
            {
                RegionPropAssets.Source = previous;
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(registry);
            }
        }

        [Test]
        public void PickVariant_MatchesDamageStateToVariantName()
        {
            string[] pillars =
            {
                "str_ruin_pillar__broken_mid_diagonal", "str_ruin_pillar__fallen_drum_segment",
                "str_ruin_pillar__intact_column", "str_ruin_pillar__stump_base_only"
            };
            Assert.AreEqual(1, RegionPropAssets.PickVariant(new RegionPropInstance { PropId = "str_ruin_pillar", DamageState = "fallen_drum" }, pillars));
            Assert.AreEqual(0, RegionPropAssets.PickVariant(new RegionPropInstance { PropId = "str_ruin_pillar", DamageState = "broken_mid" }, pillars));
            string[] markers = { "marker-damaged", "marker-intact" };
            Assert.AreEqual(1, RegionPropAssets.PickVariant(new RegionPropInstance { PropId = "set_trail_signpost", DamageState = "pristine" }, markers));
            Assert.AreEqual(0, RegionPropAssets.PickVariant(new RegionPropInstance { PropId = "set_trail_signpost", DamageState = "broken_board" }, markers));
        }

        [Test]
        public void PickVariant_CrateUsesNamedMeshUnlessDamageSelectsAnother()
        {
            string[] crates = { "broken_slat_open", "slat_open_1m" };
            var inst = new RegionPropInstance
            {
                PropId = "cnt_wood_crate",
                DamageState = "worn_chipped",
                ConstructionVariant = "slat_open",
                MeshVariant = "slat_open_1m",
                ClusterIndex = 1,
                MemberIndex = 1,
            };
            Assert.AreEqual(1, RegionPropAssets.PickVariant(inst, crates));
            inst.DamageState = "broken_slat_open";
            Assert.AreEqual(0, RegionPropAssets.PickVariant(inst, crates));
        }

        [Test]
        public void PickVariant_ShowcaseKeepsLidOpenEvenWithBrokenSlatDamage()
        {
            var inst = new RegionPropInstance
            {
                PropId = "cnt_wood_crate",
                Role = "ShowcaseRow",
                MeshVariant = "lid_open_1m",
                DamageState = "broken_slat_open",
            };
            Assert.AreEqual(1, RegionPropAssets.PickVariant(inst, new[] { "broken_slat_open", "lid_open_1m" }));
        }

        [Test]
        public void SurfaceFor_RegistersCanvasAndPackedMapsForRuntime()
        {
            RegionPropSurface cloth = RegionPropAssets.SurfaceFor("Mat_Fabric_BleachedCanvas (Instance)");
            RegionPropSurface drum = RegionPropAssets.SurfaceFor("DS011_Baked_barrel_03");
            Assert.That(cloth.ColorPath, Does.StartWith(RegionPropAssets.ClothSet));
            Assert.That(cloth.PackedSurface, Is.False);
            Assert.That(drum.PackedSurface, Is.True);
            Assert.That(drum.RoughnessPath, Does.EndWith("barrel_03_arm_1k.jpg"));
            IReadOnlyList<string> textures = RegionPropAssets.AllSharedTexturePaths();
            CollectionAssert.IsSubsetOf(new[] { cloth.ColorPath, cloth.NormalPath, cloth.RoughnessPath,
                drum.ColorPath, drum.NormalPath, drum.RoughnessPath }, textures);
        }

        [Test]
        public void PickVariant_NeighbouringClusterMembersGetDifferentVariants()
        {
            string[] rubble = { "rubble_cone_a", "rubble_cone_b", "rubble_low_radial", "rubble_split_mound" };
            var seen = new HashSet<int>();
            for (int member = 0; member < 4; member++)
            {
                var inst = new RegionPropInstance { PropId = "rub_stone_rubble_pile", ClusterIndex = 10, MemberIndex = member, DamageState = "scattered" };
                int pick = RegionPropAssets.PickVariant(inst, rubble);
                Assert.That(pick, Is.InRange(0, 3));
                seen.Add(pick);
            }
            Assert.AreEqual(4, seen.Count, "同じ群れの4つが4種に分かれる");
            var again = new RegionPropInstance { PropId = "rub_stone_rubble_pile", ClusterIndex = 10, MemberIndex = 2, DamageState = "scattered" };
            Assert.AreEqual(RegionPropAssets.PickVariant(again, rubble), RegionPropAssets.PickVariant(again, rubble), "決定的");
            Assert.AreEqual(-1, RegionPropAssets.PickVariant(again, new string[0]));
        }

        [Test]
        public void SurfaceFor_RecipeTreesUseTheirOwnBarkAndCutOutLeaves()
        {
            RegionPropSurface leaves = RegionPropAssets.SurfaceFor("plane_tree_leaves");
            RegionPropSurface bark = RegionPropAssets.SurfaceFor("broadleaf_bark");
            Assert.AreEqual(RegionPropAssets.PlaneLeavesColor, leaves.ColorPath);
            Assert.Greater(leaves.AlphaCutoff, 0f, "葉のカードは透明部分を抜く");
            Assert.AreEqual(RegionPropAssets.BroadleafBarkColor, bark.ColorPath);
            Assert.AreEqual(0f, bark.AlphaCutoff);
            CollectionAssert.IsSubsetOf(new[] { leaves.ColorPath, bark.ColorPath, bark.NormalPath },
                RegionPropAssets.AllSharedTexturePaths());
        }

        [Test]
        public void SurfaceFor_MapsGameProjectsMaterialNames()
        {
            Assert.AreEqual(RegionPropAssets.WoodSet + "raw_plank_wall_diff_2k.jpg", RegionPropAssets.SurfaceFor("wood-light").ColorPath);
            Assert.AreEqual(RegionPropAssets.WoodSet + "raw_plank_wall_rough_2k.jpg", RegionPropAssets.SurfaceFor("P0_Charred_Wood").RoughnessPath);
            Assert.Less(RegionPropAssets.SurfaceFor("P0_Charred_Wood").Value, 0.5f);
            RegionPropSurface pale = RegionPropAssets.SurfaceFor("Sandstone_PBR_Pale (Instance)");
            RegionPropSurface deep = RegionPropAssets.SurfaceFor("Sandstone_PBR_Deep");
            Assert.AreEqual(RegionPropAssets.StoneSet + "worn_rock_natural_01_diff_2k.jpg", pale.ColorPath);
            Assert.AreEqual("", pale.RoughnessPath, "worn_rock_natural_01 は粗さの画像が無い");
            Assert.Greater(pale.Value, deep.Value);
            // 砂岩の写真の平均に倍率を掛けると、地形の転がる岩の色（r/g 2.14・b/g 0.51）に画面での補正を掛けた色になる
            Color matched = RegionPropAssets.StoneTextureMean * pale.Match;
            Color target = RegionPropAssets.LooseRockMean * RegionPropAssets.StoneRenderCalibration;
            Assert.AreEqual(target.r / target.g, matched.r / matched.g, 1e-3f);
            Assert.AreEqual(target.b / target.g, matched.b / matched.g, 1e-3f);
            Assert.Greater(matched.r / matched.g, 2f, "黄白の写真（r/g 1.44）を赤い砂岩へ寄せる");
            Assert.AreEqual(Color.white, RegionPropAssets.SurfaceFor("wood-light").Match, "木は写真の色のまま");
            Color sand = RegionPropAssets.SandTextureMean * RegionPropAssets.SurfaceFor("Dryland_Skirt_PBR").Match;
            Assert.AreEqual(RegionPropAssets.SoilMean.r / RegionPropAssets.SoilMean.g, sand.r / sand.g, 1e-3f, "裾の砂は地形の土の色");
            Assert.AreEqual(Color.white, RegionPropAssets.SurfaceFor("P0_Ash").Match, "灰は暖かさで灰色にする");
            Assert.AreEqual(RegionPropAssets.SandColor, RegionPropAssets.SurfaceFor("Dryland_Skirt_PBR").ColorPath);
            Assert.AreEqual(RegionPropAssets.SandColor, RegionPropAssets.SurfaceFor("P0_Fine_Sand").ColorPath);
            Assert.AreEqual(RegionPropAssets.StoneSet + "worn_rock_natural_01_diff_2k.jpg", RegionPropAssets.SurfaceFor("sandstone-dark").ColorPath);
            RegionPropSurface iron = RegionPropAssets.SurfaceFor("iron");
            Assert.AreEqual(RegionPropAssets.IronSet + "forged_weathered_iron_diff_1k.jpg", iron.ColorPath);
            Assert.AreEqual(RegionPropAssets.IronSet + "forged_weathered_iron_nor_gl_1k.jpg", iron.NormalPath);
            Assert.Greater(iron.Metallic, 0.5f);
        }

        [Test]
        public void DesertGroundColor_IsTheGravelAfterT5NotTheOldCream()
        {
            // V7 の砂塵の色。前の既定 (0.72,0.56,0.40) では瓦礫の欠片の上面が地面より淡く浮いた（DS-011 8.1節）
            Color desert = RegionPropAssets.GroundColorFor(RegionBiome.Desert);
            Assert.Less(desert.r, 0.70f);
            Assert.Less(desert.g, 0.53f);
            Assert.Greater(desert.r / desert.g, 1.25f, "赤みのある灰褐色");
        }

        [Test]
        public void ResolveTilt_LeansTowardTheDownhillSideInUnity()
        {
            RegionPropCatalog catalog = RegionPropCatalog.LoadDefault();
            RegionPropDefinition rubble = catalog.GetProp("rub_stone_rubble_pile");
            var v1 = rubble.VariationRules.V1_Transform;
            float[,] downhill = { { 0f, 1f }, { 1f, 0f }, { 0f, -1f }, { -0.6f, 0.8f } };
            for (int d = 0; d < downhill.GetLength(0); d++)
            for (float yaw = 0f; yaw < 360f; yaw += 45f)
            {
                float dx = downhill[d, 0], dz = downhill[d, 1];
                RegionPropPlacementSolver.ResolveTilt(rubble, v1, 16f, dx, dz, yaw, 28f, 0.5f, 0.5f, 1f, out float pitch, out float roll);
                Vector3 up = Quaternion.Euler(pitch, yaw, -roll) * Vector3.up;
                // Core の下り (dx, dz) は Unity で (dx, 0, -dz)
                float lean = Vector3.Dot(up, new Vector3(dx, 0f, -dz));
                Assert.AreEqual(Mathf.Sin(16f * 0.7f * Mathf.Deg2Rad), lean, 0.02f, "下りへ傾く d=" + d + " yaw=" + yaw);
            }
        }

        [Test]
        public void FitScale_MatchesCatalogFootprintAndKeepsAspect()
        {
            var inst = new RegionPropInstance { DimensionsX = 2f, DimensionsZ = 1f, ScaleX = 1.2f, ScaleY = 0.9f, ScaleZ = 1.2f };
            Vector3 s = RegionPropAssets.FitScale(inst, new Vector3(1.2f, 3f, 0.6f));
            Assert.AreEqual(2f, s.x, 1e-4f, "横の大きい方 2×1.2 を 1.2 へ合わせる");
            Assert.AreEqual(2f * 0.9f / 1.2f, s.y, 1e-4f);
            var core = new RegionPropInstance { PropId = "rub_stone_rubble_pile", Role = "CorePile", DimensionsX = 3f, DimensionsZ = 3f, ScaleX = 1.1f, ScaleY = 1.1f, ScaleZ = 1.1f };
            Assert.AreEqual(1.1f, RegionPropAssets.FitScale(core, new Vector3(2f, 0.4f, 2f)).x, 1e-4f, "群れ全体のモデルは作った大きさのまま");
            Assert.IsFalse(RegionPropAssets.CoveredByClusterModel(core));
            Assert.IsTrue(RegionPropAssets.CoveredByClusterModel(new RegionPropInstance { PropId = "rub_stone_rubble_pile", Role = "MicroScatter" }));
            Assert.IsFalse(RegionPropAssets.CoveredByClusterModel(new RegionPropInstance { PropId = "nat_stratified_slab", Role = "MicroScatter" }));
            Assert.AreEqual("NAT", RegionPropAssets.DomainOf("nat_stratified_slab"));
            Assert.AreEqual("", RegionPropAssets.DomainOf(""));
        }

        [Test]
        public void FitScale_PreservesTheUtilityPoleCrossarmAtCatalogHeight()
        {
            var inst = new RegionPropInstance
            {
                PropId = "str_utility_pole",
                DimensionsX = .5f,
                DimensionsY = 8f,
                DimensionsZ = .5f,
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f,
            };
            Vector3 scale = RegionPropAssets.FitScale(inst, new Vector3(1.55f, 6.2f, .4f));
            Assert.That(scale.y * 6.2f, Is.EqualTo(8f).Within(1e-4f));
            Assert.That(scale.x * 1.55f, Is.EqualTo(2f).Within(1e-4f));
        }

        [Test]
        public void BakedRegistry_HasModelsForEveryCatalogDefinition()
        {
            RegionPropAssetRegistry registry = RegionPropAssetRegistry.LoadFromResources();
            Assert.NotNull(registry);
            RegionPropCatalog catalog = RegionPropCatalog.Parse(registry.PlacementCatalogJson);
            Assert.AreEqual(RegionPropCatalog.LoadDefault().Props.Count, catalog.Props.Count, "カタログを変えたら Rebuild DS-011 Runtime Prop Registry を実行する");
            foreach (RegionPropDefinition definition in catalog.Props)
                Assert.That(registry.Models(definition.Domain, definition.Id), Is.Not.Empty, definition.Id);
        }

        [Test]
        public void SurfaceFor_MapsGrasslandMaterialsAndSampleSliceIncludes19Variants()
        {
            Assert.AreEqual(RegionPropAssets.GraniteSet + "mossy_granite_outcrop_diff_1k.jpg", RegionPropAssets.SurfaceFor("Mat_Granite_Mossy").ColorPath);
            RegionPropSurface exposedRock = RegionPropAssets.SurfaceFor("Mat_Granite_ShadedBase", weatherGrassland: true);
            Assert.AreEqual(RegionPropAssets.LichenRockSet + "lichen_rock_diff_1k.jpg", exposedRock.ColorPath);
            Assert.Greater(exposedRock.StoneTileMetres, 0f);
            Assert.AreEqual(1f, RegionPropAssets.SurfaceFor("Mat_Fence_RoughTimber", weatherGrassland: true).TimberMapping);
            Assert.AreEqual(2f, RegionPropAssets.SurfaceFor("Mat_Wood_EndGrain", weatherGrassland: true).TimberMapping);
            Assert.AreEqual(0f, RegionPropAssets.SurfaceFor("Mat_Fence_RoughTimber").TimberMapping);
            Assert.AreEqual(RegionPropAssets.MeadowTurfSet + "Grass005_1K-JPG_Color.jpg", RegionPropAssets.SurfaceFor("Mat_Meadow_Turf").ColorPath);
            Assert.AreEqual(RegionPropAssets.MeadowLoamSet + "Ground009_1K-JPG_Color.jpg", RegionPropAssets.SurfaceFor("Mat_Meadow_Loam").ColorPath);
            Assert.AreEqual(RegionPropAssets.MeadowFoliageSet + "meadow_foliage_blade_diff_1k.jpg", RegionPropAssets.SurfaceFor("Mat_Grass_LushBlade").ColorPath);
            Assert.Greater(RegionPropAssets.SurfaceFor("Mat_Grass_SeededOchre").Warmth, 0.5f);
            Assert.Less(RegionPropAssets.SurfaceFor("Mat_Bark_ShrubLog").Value, 0.7f);
            Assert.Greater(RegionPropAssets.SurfaceFor("Mat_Rope_Lashing").Warmth, 0.2f);

            RegionData region = RegionGenerator.Generate(new RegionSpec { Seed = 8, Resolution = 256 });
            RegionLookSpec spec = RegionLookSpec.CreateGrasslandSample();
            spec.Resolution = 128;
            spec.OuterKm = 1.5f;
            spec.InnerKm = 0.5f;
            RegionLookScene scene = RegionLookScene.Build(region, spec);
            Assert.AreEqual(RegionBiome.Grassland, scene.PrimaryBiome);
            Assert.NotNull(scene.PropsSlice);
            Assert.IsTrue(scene.PropsSlice.UseGrasslandVariants);
            Assert.IsTrue(scene.PropsSlice.HasGroundColor);
            var variants = new HashSet<string>();
            bool anyMoss = false;
            foreach (RegionPropInstance inst in scene.PropsSlice.Instances)
            {
                variants.Add(inst.MeshVariant);
                if (inst.MossMask > 0.2f) anyMoss = true;
                Assert.LessOrEqual(inst.TopDust, 0.1f);
            }
            Assert.AreEqual(19, variants.Count);
            Assert.IsTrue(anyMoss, "草原サンプル Props に MossMask が設定されること");
        }

        [Test]
        public void FilterModelsForBiome_SeparatesDesertAndGrasslandVariants()
        {
            var signModels = new[]
            {
                new RegionPropModel { Variant = "marker-intact" },
                new RegionPropModel { Variant = "marker-damaged" },
                new RegionPropModel { Variant = "set_trail_signpost__meadow_wood_post" },
                new RegionPropModel { Variant = "set_trail_signpost__mossy_stone_cairn" },
            };
            IReadOnlyList<RegionPropModel> desertSigns = RegionPropAssets.FilterModelsForBiome("set_trail_signpost", signModels, RegionBiome.Desert, false);
            Assert.AreEqual(2, desertSigns.Count);
            foreach (RegionPropModel m in desertSigns) Assert.IsTrue(m.Variant.StartsWith("marker-"));

            IReadOnlyList<RegionPropModel> grassSigns = RegionPropAssets.FilterModelsForBiome("set_trail_signpost", signModels, RegionBiome.Grassland, true);
            Assert.AreEqual(2, grassSigns.Count);
            foreach (RegionPropModel m in grassSigns) Assert.IsFalse(m.Variant.StartsWith("marker-"));

            var fenceModels = new[]
            {
                new RegionPropModel { Variant = "str_wooden_fence__post_end_cairn" },
                new RegionPropModel { Variant = "str_wooden_fence__rail_2bar_intact" },
                new RegionPropModel { Variant = "str_wooden_fence__rail_3bar_pasture" },
                new RegionPropModel { Variant = "str_wooden_fence__sagging_weathered_span" },
            };
            Assert.AreEqual(0, RegionPropAssets.FilterModelsForBiome("str_wooden_fence", fenceModels, RegionBiome.Desert, false).Count);
            Assert.AreEqual(4, RegionPropAssets.FilterModelsForBiome("str_wooden_fence", fenceModels, RegionBiome.Grassland, true).Count);
        }

        [Test]
        public void BiomeOvergrowth_SwitchesTopDustAndMossMaskByBiome()
        {
            RegionPropCatalog catalog = RegionPropCatalog.LoadDefault();
            RegionPropDefinition log = catalog.GetProp("nat_dry_root_log");
            RegionPropInstance desertLog = RegionPropPlacementSolver.ResolveSingle(log, 101u, 1, 0f, 0f, 0f, 5f, 0f, 1f, biome: RegionBiome.Desert);
            RegionPropInstance grassLog = RegionPropPlacementSolver.ResolveSingle(log, 101u, 1, 0f, 0f, 0f, 5f, 0f, 1f, biome: RegionBiome.Grassland);

            Assert.AreEqual(0f, desertLog.MossMask, 1e-5f);
            Assert.Greater(desertLog.TopDust, 0.15f);
            Assert.Greater(grassLog.MossMask, 0.0f);
            Assert.Less(grassLog.TopDust, desertLog.TopDust * 0.2f);
        }

        [Test]
        public void RuntimeRegistry_ServesModelsAndTexturesWithoutAssetDatabase()
        {
            RegionPropAssetRegistry registry = ScriptableObject.CreateInstance<RegionPropAssetRegistry>();
            var lod0 = new GameObject("mock_lod0");
            var lod1 = new GameObject("mock_lod1");
            var tex = new Texture2D(2, 2);
            try
            {
                registry.Catalogs.Add(new RegionPropAssetRegistry.CatalogEntry
                {
                    Domain = "NAT",
                    CatalogId = "nat_stratified_slab",
                    Variants =
                    {
                        new RegionPropAssetRegistry.VariantEntry
                        {
                            Variant = "slab_a",
                            Lod0 = lod0,
                            Lod1 = lod1
                        }
                    }
                });
                registry.Textures.Add(new RegionPropAssetRegistry.TextureEntry
                {
                    AssetPath = RegionPropAssets.StoneSet + "worn_rock_natural_01_diff_2k.jpg",
                    Texture = tex
                });

                IReadOnlyList<RegionPropModel> models = registry.Models("nat", "nat_stratified_slab");
                Assert.AreEqual(1, models.Count);
                Assert.AreEqual("slab_a", models[0].Variant);
                Assert.AreSame(lod0, models[0].Lod0);
                Assert.AreSame(lod1, models[0].Lod1);
                Assert.AreEqual(0, registry.Models("NAT", "unknown_prop").Count);

                Assert.AreSame(tex, registry.Texture((RegionPropAssets.StoneSet + "worn_rock_natural_01_diff_2k.jpg").Replace('/', '\\')));
                Assert.IsNull(registry.Texture("Assets/Art/Textures/missing.jpg"));
            }
            finally
            {
                Object.DestroyImmediate(lod0);
                Object.DestroyImmediate(lod1);
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(registry);
            }
        }

        [Test]
        public void ResolveSource_AndSharedTexturePaths_CoverAllSurfaceMappings()
        {
            IRegionPropAssetSource previous = RegionPropAssets.Source;
            RegionPropAssetRegistry mock = ScriptableObject.CreateInstance<RegionPropAssetRegistry>();
            try
            {
                RegionPropAssets.Source = mock;
                Assert.AreSame(mock, RegionPropAssets.ResolveSource());

                var shared = new HashSet<string>(RegionPropAssets.AllSharedTexturePaths());
                var samples = new[]
                {
                    RegionPropAssets.SurfaceFor("wood-light"),
                    RegionPropAssets.SurfaceFor("Sandstone_PBR_Pale"),
                    RegionPropAssets.SurfaceFor("Mat_Granite_Mossy"),
                    RegionPropAssets.SurfaceFor("Mat_Granite_ShadedBase", weatherGrassland: true),
                    RegionPropAssets.SurfaceFor("Mat_Meadow_Turf"),
                    RegionPropAssets.SurfaceFor("Mat_Meadow_Loam"),
                    RegionPropAssets.SurfaceFor("Mat_Grass_LushBlade"),
                    RegionPropAssets.SurfaceFor("P0_Fine_Sand")
                };
                foreach (RegionPropSurface s in samples)
                {
                    if (!string.IsNullOrEmpty(s.ColorPath)) Assert.IsTrue(shared.Contains(s.ColorPath), "Missing color: " + s.ColorPath);
                    if (!string.IsNullOrEmpty(s.NormalPath)) Assert.IsTrue(shared.Contains(s.NormalPath), "Missing normal: " + s.NormalPath);
                    if (!string.IsNullOrEmpty(s.RoughnessPath)) Assert.IsTrue(shared.Contains(s.RoughnessPath), "Missing rough: " + s.RoughnessPath);
                }
            }
            finally
            {
                RegionPropAssets.Source = previous;
                Object.DestroyImmediate(mock);
            }
        }
    }
}
