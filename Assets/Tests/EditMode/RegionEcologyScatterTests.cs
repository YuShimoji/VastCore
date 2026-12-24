using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    /// <summary>
    /// 生態プロファイルの散布（ゲーム内のチャンクと環境パッケージの共通の関数）の性質を確かめる。
    /// 地面は合成の関数で、地域の生成を待たない。
    /// </summary>
    [TestFixture]
    public class RegionEcologyScatterTests
    {
        /// <summary>東西 0〜600 m は草原、それより東は森。なだらかな起伏。</summary>
        private sealed class SyntheticGround : IRegionGroundSampler
        {
            public bool TrySample(double eastM, double southM, out RegionGroundSample sample)
            {
                sample = new RegionGroundSample
                {
                    Height = HeightAt(eastM, southM),
                    Slope = .05f + .04f * (float)Math.Sin(eastM / 37.0) * (float)Math.Cos(southM / 53.0),
                    Grass = .8f,
                    Moisture = .5f,
                    Subsoil = .3f,
                    Biome = eastM < 600.0 ? RegionBiome.Grassland : RegionBiome.Forest,
                };
                return true;
            }

            public float HeightAt(double eastM, double southM)
            {
                return 120f + 3f * (float)Math.Sin(eastM / 90.0) + 2f * (float)Math.Cos(southM / 70.0);
            }
        }

        private const string Profile = @"{
  ""id"": ""test"", ""biomeTag"": ""grassland"", ""biomes"": [""Grassland""], ""seed"": 5,
  ""layers"": [
    { ""id"": ""tree"", ""role"": ""tree"", ""rings"": [""near"", ""mid""], ""spacingM"": 20, ""density"": 0.6,
      ""cluster"": [1, 3], ""clusterRadiusM"": 6, ""keepOutM"": 4, ""ecotoneM"": 10, ""capTileM"": 64, ""capPerTile"": 3 },
    { ""id"": ""shrub"", ""role"": ""shrub"", ""spacingM"": 6, ""density"": 0.5,
      ""cluster"": [1, 2], ""clusterRadiusM"": 2, ""keepOutM"": 1.5, ""ecotoneM"": 6, ""capTileM"": 32, ""capPerTile"": 10 },
    { ""id"": ""tussock"", ""role"": ""tussock"", ""spacingM"": 3, ""density"": 0.7,
      ""ecotoneM"": 4, ""capTileM"": 32, ""capPerTile"": 40, ""response"": { ""grass"": [0.3, 0.6, 1.0, 1.01] } }
  ]
}";

        private static readonly SyntheticGround Ground = new SyntheticGround();

        private static RegionEcologyInstance[] Build(RegionBiomeEcologyProfile p, double minE, double minS, double maxE, double maxS,
            RegionChunkRing ring = RegionChunkRing.Near)
        {
            return RegionEcologyScatter.Build(Ground, p, ring, minE, minS, maxE, maxS, 8u);
        }

        private static List<string> Keys(IEnumerable<RegionEcologyInstance> instances)
        {
            var keys = new List<string>();
            foreach (RegionEcologyInstance i in instances)
                keys.Add(i.Layer + ":" + i.East.ToString("R", CultureInfo.InvariantCulture) + ":" +
                         i.South.ToString("R", CultureInfo.InvariantCulture) + ":" + i.VariantHash);
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        [Test]
        public void SameSeed_GivesIdenticalInstances()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile);
            RegionEcologyInstance[] a = Build(p, 0, 0, 256, 256);
            RegionEcologyInstance[] b = Build(p, 0, 0, 256, 256);
            Assert.That(a.Length, Is.GreaterThan(100));
            CollectionAssert.AreEqual(Keys(a), Keys(b));
        }

        [Test]
        public void AdjacentRects_EqualTheirUnion_EvenWhenNotTileAligned()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile);
            RegionEcologyInstance[] whole = Build(p, 0, 0, 300, 300);
            var parts = new List<RegionEcologyInstance>();
            parts.AddRange(Build(p, 0, 0, 137.25, 300));
            parts.AddRange(Build(p, 137.25, 0, 300, 171.5));
            parts.AddRange(Build(p, 137.25, 171.5, 300, 300));
            CollectionAssert.AreEqual(Keys(whole), Keys(parts));
        }

        [Test]
        public void ParentsPerCapTile_StayWithinCap()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile.Replace(@"""cluster"": [1, 3]", @"""cluster"": [1, 1]"));
            RegionEcologyLayer tree = p.Layers[0];
            var perTile = new Dictionary<long, int>();
            foreach (RegionEcologyInstance i in Build(p, 0, 0, 512, 512))
            {
                if (i.Layer != 0) continue;
                long key = ((long)Math.Floor(i.East / tree.CapTileM) << 32) ^ (uint)Math.Floor(i.South / tree.CapTileM);
                perTile.TryGetValue(key, out int n);
                perTile[key] = n + 1;
            }
            Assert.That(perTile.Count, Is.GreaterThan(0));
            foreach (int n in perTile.Values) Assert.That(n, Is.LessThanOrEqualTo(tree.CapPerTile));
        }

        [Test]
        public void LowerLayers_AreKeptOutOfUpperLayerDiscs()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile);
            RegionEcologyInstance[] all = Build(p, 0, 0, 400, 400);
            int checkedPairs = 0;
            foreach (RegionEcologyInstance upper in all)
            {
                float r = p.Layers[upper.Layer].KeepOutM;
                if (r <= 0f) continue;
                foreach (RegionEcologyInstance lower in all)
                {
                    if (lower.Layer <= upper.Layer) continue;
                    double de = lower.East - upper.East, ds = lower.South - upper.South;
                    Assert.That(de * de + ds * ds, Is.GreaterThanOrEqualTo(r * r), "層 " + lower.Layer + " が層 " + upper.Layer + " の排除円の中にある");
                    checkedPairs++;
                }
            }
            Assert.That(checkedPairs, Is.GreaterThan(0));
        }

        [Test]
        public void OutsideTheBiome_NothingBeyondTheEcotone()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile);
            RegionEcologyInstance[] all = Build(p, 500, 0, 800, 300);
            double reach = 0;
            foreach (RegionEcologyLayer l in p.Layers) reach = Math.Max(reach, l.EcotoneM + l.ClusterRadiusM + 6.0);
            bool any = false;
            foreach (RegionEcologyInstance i in all)
            {
                any |= i.East < 600.0;
                Assert.That(i.East, Is.LessThan(600.0 + reach));
            }
            Assert.IsTrue(any, "草原側には個体がある");
        }

        [Test]
        public void MidRing_OnlyHasMidLayers()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile);
            RegionEcologyInstance[] mid = Build(p, 0, 0, 512, 512, RegionChunkRing.Mid);
            Assert.That(mid.Length, Is.GreaterThan(0));
            foreach (RegionEcologyInstance i in mid) Assert.That(i.Layer, Is.EqualTo(0));
        }

        [Test]
        public void AddingAnAsset_RaisesFill_WithoutMovingAnyInstance()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile);
            var catalog = new RegionPropCatalog();
            catalog.Props.Add(new RegionPropDefinition
            {
                Id = "nat_test_shrub", BiomeTags = new[] { "grassland" }, EcologyRole = "shrub",
                MeshVariants = new[] { "low", "tall" },
            });
            catalog.Props.Add(new RegionPropDefinition
            {
                Id = "nat_test_cactus", BiomeTags = new[] { "desert" }, EcologyRole = "shrub", MeshVariants = new[] { "a" },
            });

            RegionEcologyPools one = RegionEcologyPools.Resolve(p, catalog, (id, v) => v == "low");
            RegionEcologyPools two = RegionEcologyPools.Resolve(p, catalog, (id, v) => true, (id, v) => true);
            Assert.That(one.Fill[0], Is.EqualTo(RegionEcologyFill.Empty));
            Assert.That(one.Fill[1], Is.EqualTo(RegionEcologyFill.Single));
            Assert.That(two.Fill[1], Is.EqualTo(RegionEcologyFill.VariedWithLod));
            Assert.That(two.ByLayer[1].Length, Is.EqualTo(2), "砂漠のタグの原型は草原のプールに入らない");

            // 位置はプールを入力に取らない：同じ Build の結果の変種の割当だけが変わる
            RegionEcologyInstance[] instances = Build(p, 0, 0, 200, 200);
            int changed = 0;
            foreach (RegionEcologyInstance i in instances)
            {
                if (i.Layer != 1) continue;
                Assert.IsTrue(one.TryPick(1, i.VariantHash, out RegionEcologyAsset a));
                Assert.IsTrue(two.TryPick(1, i.VariantHash, out RegionEcologyAsset b));
                if (a.Variant != b.Variant) changed++;
            }
            Assert.That(changed, Is.GreaterThan(0), "変種が増えると割当が分かれる");
            Assert.IsFalse(one.TryPick(0, 1u, out _), "空のプールは描かない");
        }

        [Test]
        public void GrasslandProfile_InResources_Parses()
        {
            string path = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "Resources", "RegionMap3D", "Biomes", "grassland.json");
            Assume.That(File.Exists(path), "プロジェクトの直下で実行する");
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(File.ReadAllText(path));
            Assert.That(p.Id, Is.EqualTo("grassland"));
            Assert.IsTrue(p.Covers(RegionBiome.Grassland));
            Assert.That(p.Grass.Coverage, Is.GreaterThan(0f));
            Assert.That(p.Layers.Count, Is.GreaterThanOrEqualTo(4));
            var roles = new HashSet<string>();
            foreach (RegionEcologyLayer l in p.Layers) Assert.IsTrue(roles.Add(l.Role), "役割の重複: " + l.Role);
        }

        [Test]
        public void MeadowPlants_ResolveAndLeaveExistingPositionsAlone()
        {
            var profile = RegionBiomeEcologyProfile.Parse(File.ReadAllText(
                "Assets/Resources/RegionMap3D/Biomes/grassland.json"));
            var catalog = RegionPropCatalog.LoadDefault();
            int flowers = profile.Layers.FindIndex(l => l.Role == "forb");
            int shrubs = profile.Layers.FindIndex(l => l.Role == "shrub");
            Assert.That(flowers, Is.GreaterThanOrEqualTo(0));
            Assert.That(shrubs, Is.GreaterThanOrEqualTo(0));
            var layer = profile.Layers[flowers];
            Assert.IsTrue(layer.Near && !layer.Mid);
            Assert.That(layer.DrawM, Is.LessThanOrEqualTo(45));
            Assert.That(layer.ClusterMin, Is.GreaterThan(1));
            Assert.That(layer.CapPerTile, Is.Positive);
            var pools = RegionEcologyPools.Resolve(profile, catalog);
            foreach (var entry in new[] { ("nat_meadow_forb", flowers, 6), ("nat_meadow_leafy_shrub", shrubs, 4) })
            {
                var prop = catalog.GetProp(entry.Item1);
                Assert.AreEqual("candidate", prop.Lifecycle);
                var variants = new HashSet<string>();
                foreach (var asset in pools.ByLayer[entry.Item2])
                    if (asset.PropId == prop.Id) variants.Add(asset.Variant);
                Assert.AreEqual(entry.Item3, variants.Count);
                CollectionAssert.AreEquivalent(prop.MeshVariants, variants);
                foreach (string variant in variants)
                {
                    Assert.IsTrue(prop.VariantDimensionsM.ContainsKey(variant));
                    var d = prop.DimensionsFor(variant);
                    Assert.IsTrue(d.X > 0 && d.Y > 0 && d.Z > 0);
                }
            }

            var near = Build(profile, 0, 0, 256, 256);
            CollectionAssert.AreEqual(Keys(near), Keys(Build(profile, 0, 0, 256, 256)));
            var counts = new Dictionary<(int, int), int>();
            foreach (var plant in near)
            {
                if (plant.Layer != flowers) continue;
                var tile = ((int)Math.Floor(plant.East / layer.CapTileM), (int)Math.Floor(plant.South / layer.CapTileM));
                counts.TryGetValue(tile, out int count);
                counts[tile] = count + 1;
                Assert.LessOrEqual(counts[tile], layer.CapPerTile * layer.ClusterMax);
            }
            Assert.IsNotEmpty(counts);
            profile.Layers.RemoveAt(flowers);
            CollectionAssert.AreEqual(Keys(Build(profile, 0, 0, 256, 256)), Keys(Array.FindAll(near, i => i.Layer != flowers)));
        }

        [Test]
        public void MeadowFlowers_StandInGapsWhereNoGrassIsRooted()
        {
            var profile = RegionBiomeEcologyProfile.Parse(File.ReadAllText(
                "Assets/Resources/RegionMap3D/Biomes/grassland.json"));
            int flowers = profile.Layers.FindIndex(l => l.Role == "forb");
            var layer = profile.Layers[flowers];
            Assert.That(layer.GapM, Is.GreaterThan(layer.ClusterRadiusM));
            var plants = Array.FindAll(Build(profile, 0, 0, 128, 128), i => i.Layer == flowers);
            Assert.That(plants.Length, Is.GreaterThan(40));
            foreach (var plant in plants)
            {
                // 打ち切りの無い素朴な数え方で、株が近くに無いことを確かめる
                Ground.TrySample(plant.East, plant.South, out var g);
                float wet = .14f + .46f * g.Moisture;
                for (int z = (int)Math.Floor(plant.South) - 1; z <= (int)Math.Floor(plant.South) + 1; z++)
                for (int x = (int)Math.Floor(plant.East) - 1; x <= (int)Math.Floor(plant.East) + 1; x++)
                {
                    float cell = RegionMeadow.Cover(x + .5f, z + .5f, wet, g.Slope, 8u);
                    for (int j = 0; j < RegionMeadow.RootsPerCell; j++)
                    {
                        uint key = RegionMeadow.RootKey(8u, j);
                        float e = x + RegionMeadow.RootU(x, z, key), s = z + RegionMeadow.RootV(x, z, key), bias = RegionMeadow.RootBias(x, z, key);
                        if (!RegionMeadow.StandsInCell(bias, cell) ||
                            !RegionMeadow.StandsAt(bias, RegionMeadow.Cover(e, s, wet, g.Slope, 8u))) continue;
                        double d = Math.Sqrt((e - plant.East) * (e - plant.East) + (s - plant.South) * (s - plant.South));
                        Assert.That(d, Is.GreaterThan(layer.GapM - layer.ClusterRadiusM - .01), "草の株の中に草花がある");
                    }
                }
            }

            // 4 つに切っても同じ配置（隙間へ動かしても升の外へ出ない）
            var parts = new List<RegionEcologyInstance>();
            for (int i = 0; i < 4; i++)
                parts.AddRange(Build(profile, 64 * (i % 2), 64 * (i / 2), 64 * (i % 2) + 64, 64 * (i / 2) + 64));
            CollectionAssert.AreEquivalent(Keys(plants), Keys(parts.FindAll(i => i.Layer == flowers)));
        }

        [Test]
        public void MidChunk_FromRegionChunkBuilder_ScattersOnlyMidLayersDeterministically()
        {
            RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(Profile);
            var region = RegionGenerator.Generate(new RegionSpec { Seed = 8, Resolution = 256 });
            var planner = new RegionChunkPlanner();
            var world = new RegionEcologyWorld(p, region);

            // Seed 8 草原付近（X37.55, Y57.86）を含む Mid チャンク
            var coords = RegionWorldCoordinates.ForRegion(region);
            coords.MapToWorldMeters(37.55f, 57.86f, out double eastM, out double southM);
            RegionChunkId midId = planner.ChunkAt(RegionChunkRing.Mid, eastM, southM);
            RegionChunkData midChunk = RegionChunkBuilder.Build(region, planner, midId, renderAlbedo: true);

            RegionEcologyInstance[] first = RegionEcologyScatter.ForChunk(midChunk, world);
            RegionEcologyInstance[] second = RegionEcologyScatter.ForChunk(midChunk, world);
            Assert.That(first.Length, Is.GreaterThan(0));
            CollectionAssert.AreEqual(Keys(first), Keys(second));
            foreach (RegionEcologyInstance inst in first)
                Assert.IsTrue(RegionBiomeEcologyProfile.InRing(p.Layers[inst.Layer], RegionChunkRing.Mid));
        }

        private sealed class FlatWoodland : IRegionGroundSampler
        {
            public RegionBiome Biome;
            public float HeightAt(double eastM, double southM) => 120f;
            public bool TrySample(double eastM, double southM, out RegionGroundSample sample)
            {
                sample = new RegionGroundSample { Biome = Biome, Height = 120f, Moisture = .5f };
                return true;
            }
        }

        [Test]
        public void FlatWoodlands_HaveFourDistinctRolesWithinDrawDistance()
        {
            var catalog = RegionPropCatalog.LoadDefault();
            foreach (var biome in new[] { RegionBiome.Taiga, RegionBiome.Forest })
            {
                string id = RegionBiomeEcologyProfile.ProfileIdFor(biome);
                var profile = RegionBiomeEcologyProfile.Parse(File.ReadAllText(
                    $"Assets/Resources/RegionMap3D/Biomes/{id}.json"));
                var pools = RegionEcologyPools.Resolve(profile, catalog);
                var roles = new HashSet<string>();
                foreach (var item in RegionEcologyScatter.Build(new FlatWoodland { Biome = biome },
                    profile, RegionChunkRing.Near, 0, 0, 600, 600, 9u))
                {
                    var layer = profile.Layers[item.Layer];
                    double dx = item.East - 300, dz = item.South - 300;
                    double reach = Math.Min(300, layer.DrawM);
                    if (dx * dx + dz * dz > reach * reach || !pools.TryPick(item.Layer, item.VariantHash, out var asset)) continue;
                    if (layer.Role == "deadwood") Assert.AreEqual("nat_dry_root_log", asset.PropId);
                    roles.Add(layer.Role);
                }
                CollectionAssert.IsSubsetOf(new[] { "tree", "shrub", "deadwood", "pebbles" }, roles, id);
            }
        }

        [Test]
        public void AllBiomeProfiles_InResources_ParseAndResolveCatalogPools()
        {
            string biomesDir = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "Resources", "RegionMap3D", "Biomes");
            string catalogPath = Path.Combine(Directory.GetCurrentDirectory(), "docs", "02_design", "environment-props-catalog.json");
            Assume.That(Directory.Exists(biomesDir) && File.Exists(catalogPath), "プロジェクトの直下で実行する");

            RegionPropCatalog catalog = RegionPropCatalog.LoadFromFile(catalogPath);
            var expectedBiomes = new Dictionary<string, RegionBiome>
            {
                { "grassland", RegionBiome.Grassland },
                { "alpine", RegionBiome.Rock },
                { "forest", RegionBiome.Forest },
                { "coast", RegionBiome.Coast },
                { "taiga", RegionBiome.Taiga },
                { "desert", RegionBiome.Desert },
            };

            foreach (string id in RegionBiomeEcologyProfile.DefaultProfileIds)
            {
                string path = Path.Combine(biomesDir, id + ".json");
                Assert.IsTrue(File.Exists(path), "プロファイル不在: " + path);
                RegionBiomeEcologyProfile p = RegionBiomeEcologyProfile.Parse(File.ReadAllText(path));
                Assert.That(p.Id, Is.EqualTo(id));
                Assert.IsTrue(p.Covers(expectedBiomes[id]), id + " が " + expectedBiomes[id] + " を含まない");
                Assert.That(RegionBiomeEcologyProfile.ProfileIdFor(expectedBiomes[id]), Is.EqualTo(id));

                var roles = new HashSet<string>();
                foreach (RegionEcologyLayer l in p.Layers) Assert.IsTrue(roles.Add(l.Role), id + " の役割重複: " + l.Role);

                RegionEcologyPools pools = RegionEcologyPools.Resolve(p, catalog);
                int resolvedLayers = 0;
                for (int i = 0; i < pools.Fill.Length; i++)
                    if (p.Layers[i].Near && pools.Fill[i] != RegionEcologyFill.Empty) resolvedLayers++;
                // 層を宣言しても部品のタグが無いと空の層になる（2026-12-20 探索 v1 の K4：taiga は木だけ、forest は低木だけだった）
                Assert.That(resolvedLayers, Is.GreaterThanOrEqualTo(4), id + " の近景で使える役割が 4 未満");

                // 決定性チェック: 同じプロファイル・地面で 2 回同じ配置になる
                var synthetic = new SyntheticGround();
                RegionEcologyInstance[] a = Build(p, 0, 0, 128, 128);
                RegionEcologyInstance[] b = Build(p, 0, 0, 128, 128);
                CollectionAssert.AreEqual(Keys(a), Keys(b));
                Assert.IsNotNull(synthetic);
            }
        }

        [TestCase("forest_beech_sapling", "tree")]
        [TestCase("forest_hazel", "shrub")]
        public void ForestUnderstory_RegistersThreeCandidateVariantsOutsideDefaultPool(string id, string role)
        {
            var catalog = RegionPropCatalog.LoadDefault();
            var recipe = RegionPropRecipe.Parse(File.ReadAllText(
                Path.Combine("Assets", "Art", "PropRecipes", id + ".json")), catalog);
            var prop = catalog.GetProp("nat_" + id);
            Assert.AreEqual(prop.Id, recipe.CatalogId);
            Assert.AreEqual("candidate", prop.Lifecycle);
            Assert.AreEqual(role, prop.EcologyRole);
            CollectionAssert.Contains(prop.BiomeTags, "forest");
            Assert.AreEqual(3, recipe.Variants);
            Assert.AreEqual(3, recipe.Lods.Count);
            CollectionAssert.AreEqual(new[] { prop.Id + "__interior", prop.Id + "__gap", prop.Id + "__edge" },
                prop.MeshVariants);
            var profile = RegionBiomeEcologyProfile.Parse(File.ReadAllText(
                Path.Combine("Assets", "Resources", "RegionMap3D", "Biomes", "forest.json")));
            var pool = RegionEcologyPools.Resolve(profile, catalog).ByLayer[profile.Layers.FindIndex(l => l.Role == role)];
            Assert.IsFalse(Array.Exists(pool, asset => asset.PropId == prop.Id));
            if (role == "shrub")
                CollectionAssert.AreEqual(new[] { "nat_meadow_shrub__leafy_hedge_shrub", "nat_meadow_shrub__windswept_low_bush" },
                    Array.ConvertAll(pool, asset => asset.Variant));
        }

        [Test]
        public void ForestDefaultProfile_ExcludesForestV2CandidateTreesAndKeepsPreVFR008Pool()
        {
            string forestPath = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "Resources", "RegionMap3D", "Biomes", "forest.json");
            Assume.That(File.Exists(forestPath), "プロジェクトの直下で実行する");
            RegionBiomeEcologyProfile profile = RegionBiomeEcologyProfile.Parse(File.ReadAllText(forestPath));
            Assert.IsTrue(profile.Covers(RegionBiome.Forest));
            Assert.IsTrue(profile.Covers(RegionBiome.Rainforest));
            Assert.AreEqual("forest", RegionBiomeEcologyProfile.ProfileIdFor(RegionBiome.Forest));
            Assert.AreEqual("forest", RegionBiomeEcologyProfile.ProfileIdFor(RegionBiome.Rainforest));

            RegionPropCatalog catalog = RegionPropCatalog.LoadDefault();
            string[] vfr008Ids =
            {
                "nat_forest_beech_young", "nat_forest_beech_mature", "nat_forest_beech_old",
                "nat_forest_oak_young", "nat_forest_oak_mature", "nat_forest_oak_old",
            };
            foreach (string id in vfr008Ids)
            {
                RegionPropDefinition prop = catalog.GetProp(id);
                Assert.AreEqual("candidate", prop.Lifecycle, id);
                Assert.AreEqual("tree", prop.EcologyRole, id);
                CollectionAssert.Contains(prop.BiomeTags, "forest", id);
                string modelDir = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "Art", "Models", "NAT", id);
                foreach (string variant in prop.MeshVariants)
                    for (int lod = 0; lod < 3; lod++)
                        Assert.IsTrue(File.Exists(Path.Combine(modelDir, variant + "_lod" + lod + ".fbx")),
                            id + "/" + variant + "_lod" + lod + ".fbx");
            }

            int treeLayer = profile.Layers.FindIndex(l => l.Role == "tree");
            Assert.That(treeLayer, Is.GreaterThanOrEqualTo(0));
            RegionEcologyPools pools = RegionEcologyPools.Resolve(profile, catalog);
            string[] expectedPool =
            {
                "nat_alpine_conifer/nat_alpine_conifer__far_fir_ridge_14",
                "nat_alpine_conifer/nat_alpine_conifer__far_fir_stand_9",
                "nat_alpine_conifer/nat_alpine_conifer__fir_b",
                "nat_alpine_conifer/nat_alpine_conifer__fir_c",
                "nat_alpine_conifer/nat_alpine_conifer__mature_fir_a",
                "nat_riparian_fir/nat_riparian_fir__alpine_fir",
            };
            var actualPool = Array.ConvertAll(pools.ByLayer[treeLayer], a => a.ToString());
            CollectionAssert.AreEqual(expectedPool, actualPool);
            for (uint h = 0; h < 64u; h++)
            {
                Assert.IsTrue(pools.TryPick(treeLayer, h, out RegionEcologyAsset picked));
                CollectionAssert.DoesNotContain(vfr008Ids, picked.PropId);
            }
        }
    }
}
