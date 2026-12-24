using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Vastcore.RegionMap;
using Vastcore.RegionMap.Editor;

namespace Vastcore.Tests.EditMode
{
    public class RegionPropStudioTests
    {
        const string A = "nat_meadow_broadleaf", B = "nat_meadow_wind_broadleaf";
        const string Profile = @"{""biomeTag"":""grassland"",""layers"":[
          {""id"":""tree"",""role"":""tree"",""density"":0.25,""future"":{""density"":2.00e-2}},
          {""id"":""shrub"",""role"":""shrub"",""density"":0.25}]}";
        const string Mixed = @"""mix"":[{""catalogId"":""nat_meadow_broadleaf"",""weight"":1},
            {""catalogId"":""nat_meadow_wind_broadleaf"",""extra"":""} \"" [,"",""weight"":3}],";
        static string WithMix(string mix) => Profile.Replace(@"""id"":""tree""", mix + @"""id"":""tree""");
        RegionPropCatalog catalog;
        string folder;

        [OneTimeSetUp]
        public void Load() => catalog = RegionPropCatalog.LoadDefault();

        [SetUp]
        public void Create()
        {
            folder = Path.Combine(Path.GetTempPath(), "PropStudio-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void Clean() => Directory.Delete(folder, true);

        RegionPropStudioDocument Document(string name, string json, Action<string> check)
        {
            var path = Path.Combine(folder, name + ".json");
            File.WriteAllText(path, json, new UTF8Encoding(true));
            return new RegionPropStudioDocument(path, check);
        }

        [Test]
        public void SaveAndUndoBothFilesPreserveBytesOutsideEdits()
        {
            var recipe = @"{""schemaVersion"":1,""id"":""tree"",""family"":""tree"",""catalogId"":""nat_meadow_broadleaf"",
                ""seed"":1,""variants"":4,""params"":{""heightM"":[5,8]},""lods"":[{""maxM"":50}],
                ""deform"":{""lean"":[0, 0.15]},""sources"":[""example""]}"
                .Insert(1, "\r\n  \"future\": [9.000e+2, \"\\u0041\"],");
            var biome = WithMix(Mixed);
            var a = Document("tree", recipe, s => RegionPropRecipe.Parse(s, catalog, true));
            var b = Document("biome", biome, s => RegionBiomeEcologyProfile.Parse(s));
            var first = File.ReadAllBytes(a.Path);
            var second = File.ReadAllBytes(b.Path);
            a.Set(new[] { 0.1, 0.6 }, "deform", "lean");
            b.Set(.8, "layers", 0, "density");
            b.Set(2.5, "layers", 0, "mix", 1, "weight");
            var undo = RegionPropStudioDocument.Save(a, b);
            Assert.AreEqual(recipe.Replace("[0, 0.15]", "[0.1,0.6]"), File.ReadAllText(a.Path));
            Assert.AreEqual(biome.Replace("0.25,\"future\"", "0.8,\"future\"").Replace("\"weight\":3", "\"weight\":2.5"),
                File.ReadAllText(b.Path));
            Assert.IsFalse(a.Dirty || b.Dirty);
            undo();
            CollectionAssert.AreEqual(first, File.ReadAllBytes(a.Path));
            CollectionAssert.AreEqual(second, File.ReadAllBytes(b.Path));
        }

        [Test]
        public void ExternalEditsBlockBothSaveAndUndo()
        {
            var a = Document("a", Profile, s => RegionBiomeEcologyProfile.Parse(s));
            var b = Document("b", Profile, s => RegionBiomeEcologyProfile.Parse(s));
            a.Set(.4, "layers", 0, "density");
            b.Set(.5, "layers", 1, "density");
            File.AppendAllText(b.Path, " ");
            Assert.Throws<IOException>(() => RegionPropStudioDocument.Save(a, b));
            Assert.AreEqual(Profile, File.ReadAllText(a.Path));
            var undo = RegionPropStudioDocument.Save(a);
            File.AppendAllText(a.Path, " ");
            Assert.Throws<IOException>(() => undo());
            Assert.AreEqual(a.Saved + " ", File.ReadAllText(a.Path));
        }

        [Test]
        public void AddAbsentDeformAndMixWithoutReserializingSiblings()
        {
            var state = new RegionPropStudioSession();
            state.Select(state.Items.Single(i => i.Id == "grass_meadow"));
            state.SetShape("deform", "lean", .5);
            Assert.AreEqual(.5, state.Recipe.Resolve(0).Amount("lean"));
            Assert.IsFalse(state.CanBake);
            var b = Document("biome", Profile, s => RegionBiomeEcologyProfile.Parse(s));
            b.Set(new[] { new { catalogId = A, weight = 1 } }, "layers", 0, "mix");
            b.Set(new { catalogId = B, weight = 2 }, "layers", 0, "mix", 1);
            var profile = RegionBiomeEcologyProfile.Parse(b.Text);
            Assert.AreEqual(2, profile.Layers[0].Mix.Count);
            Assert.AreEqual(B, profile.Layers[0].Mix[1].CatalogId);
            Assert.IsEmpty(profile.Layers[1].Mix);
            StringAssert.Contains("2.00e-2", b.Text);
        }

        [Test]
        public void TreeDraftEditsOnlyOneRangeEndpointAndTheSelectedLayer()
        {
            var state = new RegionPropStudioSession();
            Assert.AreEqual(A, state.Recipe.CatalogId);
            Assert.IsTrue(state.CanBake);
            var shape = state.Shape.Text;
            var biome = state.Scatter.Text;
            var height = state.Recipe.ParameterRanges["heightM"];
            state.SetShape("params", "heightM", new[] { height.Min, height.Max + .25 });
            var prefix = Regex.Match(shape, "\\\"heightM\\\"\\s*:\\s*\\[[^,]+,\\s*").Value;
            Assert.IsNotEmpty(prefix);
            StringAssert.Contains(prefix, state.Shape.Text);
            Assert.AreEqual(height.Max + .25, state.Recipe.ParameterRanges["heightM"].Max);
            state.SetShape("deform", "lean", new[] { .15, .15 });
            Assert.IsTrue(state.IsRange("deform", "lean"));
            state.SetDensity(.37);
            state.SetWeight(A, 2);
            state.SetWeight(B, 3);
            Assert.AreEqual("tree", state.Layer.Id);
            Assert.AreEqual(.37f, state.Layer.Density);
            Assert.AreEqual(2, state.Layer.Mix.Count);
            Assert.Throws<ArgumentException>(() => state.SetWeight("nat_meadow_thicket", 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => state.SetDensity(1.5));
            Assert.Throws<InvalidOperationException>(() => state.Select(state.Items.First()));
            state.ClearMix();
            Assert.IsEmpty(state.Layer.Mix);
            state.Discard();
            Assert.AreEqual(shape, state.Shape.Text);
            Assert.AreEqual(biome, state.Scatter.Text);
            Assert.IsFalse(state.Dirty);
        }

        [Test]
        public void EveryRecipeHonoursClassLimitAndRejectsReversedRange()
        {
            var state = new RegionPropStudioSession();
            foreach (var item in state.Items.Where(i => i.Path != null && i.Editable))
            {
                state.Select(item);
                foreach (string key in RegionPropRecipe.DeformationOrder)
                {
                    var max = state.Catalog.DeformLimit(item.Prop.DeformClass, key);
                    state.SetShape("deform", key, max);
                    string valid = state.Shape.Text;
                    Assert.Throws<FormatException>(() => state.SetShape("deform", key, max + 1e-8));
                    Assert.Throws<FormatException>(() => state.SetShape("deform", key, new[] { .1, .01 }));
                    Assert.AreEqual(valid, state.Shape.Text);
                }
                state.Discard();
            }
        }

        [Test]
        public void LegacyAndRetiredCannotEditOrBake()
        {
            foreach (var lifecycle in new[] { "legacy", "retired" })
            {
                var state = new RegionPropStudioSession();
                state.Selected.Prop.Lifecycle = lifecycle;
                state.Select(state.Selected);
                Assert.IsFalse(state.CanBake);
                Assert.IsNull(state.Shape);
                Assert.IsNull(state.Scatter);
                Assert.Throws<InvalidOperationException>(() => state.SetShape("deform", "lean", .1));
                Assert.Throws<InvalidOperationException>(() => state.Save());
            }
        }

        [Test]
        public void MixWeightsSpeciesIndependentlyOfAvailableVariantCounts()
        {
            var profile = RegionBiomeEcologyProfile.Parse(WithMix(Mixed));
            var pools = RegionEcologyPools.Resolve(profile, catalog, (id, v) => id != A || v.EndsWith("__0"));
            var pool = pools.ByLayer[0];
            Assert.IsNotEmpty(pool);
            Assert.AreEqual(pool.Length / 4, pool.Count(a => a.PropId == A));
            Assert.AreEqual(3 * pool.Length / 4, pool.Count(a => a.PropId == B));
            Assert.AreEqual(catalog.GetProp(B).MeshVariants.Length, pool.Where(a => a.PropId == B).Select(a => a.Variant).Distinct().Count());
            for (uint hash = 0; hash < 128; hash++)
            {
                Assert.IsTrue(pools.TryPick(0, hash, out var asset));
                Assert.AreEqual(pool[hash % pool.Length], asset);
            }
            var missing = RegionEcologyPools.Resolve(profile, catalog, (id, v) => id == B);
            Assert.IsTrue(missing.ByLayer[0].All(a => a.PropId == B));
            Assert.Throws<FormatException>(() => RegionBiomeEcologyProfile.Parse(WithMix(Mixed.Replace(":3}", ":-1}"))));
            Assert.Throws<FormatException>(() => RegionBiomeEcologyProfile.Parse(WithMix(Mixed.Replace(B, A))));
        }

        sealed class Flat : IRegionGroundSampler
        {
            public bool TrySample(double x, double y, out RegionGroundSample sample)
            {
                sample = new RegionGroundSample { Biome = RegionBiome.Grassland, Grass = 1, Moisture = .6f };
                return true;
            }
            public float HeightAt(double x, double y) => 0;
        }

        [Test]
        public void SavedTreeDensityControlsScatterWithAllEightRegisteredVariants()
        {
            var studio = new RegionPropStudioSession();
            int tree = studio.LayerIndex;
            Assert.AreEqual("tree", studio.Layer.Id);
            Assert.AreEqual(8, studio.Recipe.Variants);
            var biome = Document("grassland", studio.Scatter.Text, s => RegionBiomeEcologyProfile.Parse(s));
            RegionBiomeEcologyProfile SaveDensity(double density)
            {
                studio.SetDensity(density);
                biome.Set(density, "layers", tree, "density");
                RegionPropStudioDocument.Save(biome);
                string saved = File.ReadAllText(biome.Path);
                Assert.AreEqual(studio.Scatter.Text, saved);
                return RegionBiomeEcologyProfile.Parse(saved);
            }
            RegionEcologyInstance[] Trees(RegionBiomeEcologyProfile profile) =>
                RegionEcologyScatter.Build(new Flat(), profile, RegionChunkRing.Near, 0, 0, 256, 256, 49u)
                    .Where(i => i.Layer == tree).ToArray();

            Assert.IsEmpty(Trees(SaveDensity(0)));
            var enabled = SaveDensity(1);
            var trees = Trees(enabled);
            Assert.IsNotEmpty(trees);
            IRegionPropAssetSource source = UnityEngine.Resources.Load<RegionPropAssetRegistry>(
                RegionPropAssetRegistry.ResourcePath);
            var pools = RegionEcologyPools.Resolve(enabled, catalog, (id, variant) =>
                source.Models(RegionPropAssets.DomainOf(id), id).Any(m =>
                    m.Variant == variant && m.Lod0 && m.Lod1 && m.Lod2));
            var variants = pools.ByLayer[tree].Where(a => a.PropId == A).Select(a => a.Variant).Distinct();
            CollectionAssert.AreEquivalent(studio.Selected.Prop.MeshVariants, variants);
            Assert.IsTrue(trees.Any(t => pools.TryPick(tree, t.VariantHash, out var asset) && asset.PropId == A));
        }

        [Test]
        public void AbsentMixUsesOriginalSortedModuloAndPlacementDoesNotDependOnMix()
        {
            var original = RegionBiomeEcologyProfile.Parse(Profile);
            var pool = RegionEcologyPools.Resolve(original, catalog);
            var expected = catalog.Filter(biomeTag: "grassland").Where(p => p.EcologyRole == "tree")
                .OrderBy(p => p.Id, StringComparer.Ordinal)
                .SelectMany(p => p.MeshVariants.OrderBy(v => v, StringComparer.Ordinal)
                    .Select(v => new RegionEcologyAsset(p.Id, v))).ToArray();
            CollectionAssert.AreEqual(expected, pool.ByLayer[0]);
            RegionEcologyInstance[] Build(RegionBiomeEcologyProfile p) =>
                RegionEcologyScatter.Build(new Flat(), p, RegionChunkRing.Near, 0, 0, 128, 128, 9u);
            var instances = Build(original);
            Assert.IsTrue(instances.Any(i => i.Layer == 0));
            foreach (var i in instances.Where(i => i.Layer == 0))
            {
                Assert.IsTrue(pool.TryPick(0, i.VariantHash, out var asset));
                Assert.AreEqual(expected[i.VariantHash % expected.Length], asset);
            }
            CollectionAssert.AreEqual(instances, Build(RegionBiomeEcologyProfile.Parse(WithMix(Mixed))));
        }
    }
}
