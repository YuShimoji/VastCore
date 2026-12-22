using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Vastcore.RegionMap;
using static Vastcore.Tests.EditMode.RegionOrchardGrassBaselineTests;

namespace Vastcore.Tests.EditMode
{
    public class RegionOrchardGrassRecipeTests
    {
        RegionPropCatalog catalog;
        static string PathFor(string id) => Path.Combine("Assets","Art","PropRecipes",id+".json");
        RegionPropRecipe Read(string id) => RegionPropRecipe.Load(PathFor(id),catalog);

        [OneTimeSetUp]
        public void LoadCatalog() => catalog = RegionPropCatalog.LoadDefault();

        static Mesh Build(uint seed, int form, RegionPropRecipe recipe, int variant = 0, bool far = false)
        {
            if (form == 0 || form == 4 || form == 5)
                return RegionOrchardGrass.BuildMeadow(seed,form != 4,form == 0,recipe,variant,far);
            return RegionOrchardGrass.BuildUnderstory(seed,form == 3 || form == 6,
                form == 2 || form == 6,recipe,variant,far);
        }

        [TestCase(8)]
        [TestCase(21)]
        [TestCase(34)]
        [TestCase(47)]
        public void DefaultMatchesOriginalStreams(int seed)
        {
            var recipe = Read("grass_meadow");
            for (int form = 0; form < 7; form++)
            {
                var original = Original((uint)seed,form);
                var current = Build((uint)seed,form,recipe);
                try { Assert.AreEqual(Digest(original),Digest(current),$"form={form}"); }
                finally { Object.DestroyImmediate(original); Object.DestroyImmediate(current); }
            }
        }

        static Vector3 Size(Vector3[] points)
        {
            var bounds = new Bounds(points[0],Vector3.zero);
            foreach (var p in points) bounds.Encapsulate(p);
            return bounds.size;
        }

        [TestCase("heightM","0.32")]
        [TestCase("tillers","32")]
        [TestCase("bladeWidthM","0.014")]
        [TestCase("bend","0.2")]
        [TestCase("panicleRatio","0.25")]
        [TestCase("dryRatio","0.5")]
        [TestCase("spreadM","0.4")]
        public void EachParameterChangesGeometry(string key, string value)
        {
            // Each partial recipe overrides just one field of the default habit.
            var recipe = RegionPropRecipe.Parse(@"{""schemaVersion"":1,""family"":""grass"",
                ""id"":""probe"",""catalogId"":""nat_grass_tussock"",""seed"":1700,""variants"":1,
                ""params"":{""" + key + @""":" + value + @"},""sources"":[""probe""],
                ""lods"":[{""maxM"":18}]}",catalog);
            foreach (int form in new[] { 0, 1, 2, 3 })
            {
                var original = Original(8,form);
                var edited = Build(8,form,recipe);
                try
                {
                    if (key == "tillers" || key == "panicleRatio" || (key == "dryRatio" && form == 0))
                        Assert.AreNotEqual(original.vertexCount,edited.vertexCount,$"{key} form={form}");
                    else
                        Assert.Greater((Size(original.vertices)-Size(edited.vertices)).magnitude,
                            .000001f,$"{key} form={form}");
                }
                finally { Object.DestroyImmediate(original); Object.DestroyImmediate(edited); }
            }
        }

        // Near understory uses the same UVs for leaves and seed heads. The
        // first flowering shoots each have six extra quads after the blade.
        static bool IsLeaf(int index, Vector2[] uv, int bladeVertices, int heads)
        {
            if (uv[index].x < 0) return false;
            if (heads == 0) return true;
            int stride = bladeVertices+24;
            return index >= stride*heads || index%stride < bladeVertices;
        }

        static double LeafArea(Mesh mesh, int bladeVertices, int heads)
        {
            var v = mesh.vertices;
            var uv = mesh.uv;
            var t = mesh.triangles;
            double area = 0;
            for (int i = 0; i < t.Length; i += 3)
            {
                if (!IsLeaf(t[i],uv,bladeVertices,heads)) continue;
                var p = v[t[i]];
                area += .5 * Vector3.Cross(v[t[i+1]]-p,v[t[i+2]]-p).magnitude;
            }
            return area;
        }

        static List<Vector3> Roots(Mesh mesh, int bladeVertices, int heads)
        {
            var v = mesh.vertices;
            var uv = mesh.uv;
            var roots = new List<Vector3>();
            if (bladeVertices == 0)
            {
                // Folded blades have an explicit keel at the first row.
                for (int i = 0; i < v.Length; i++)
                    if (uv[i].x == .5f && uv[i].y == 0) roots.Add(v[i]);
            }
            else
            {
                for (int i = 0; i < v.Length && uv[i].x >= 0; i += bladeVertices)
                {
                    roots.Add((v[i]+v[i+1])*.5f);
                    if (roots.Count <= heads) i += 24;
                }
            }
            return roots;
        }

        [Test]
        public void MixtureHasThreeDistinctHabits()
        {
            var meadow = Read("grass_meadow");
            var shortGrass = Read("grass_short");
            var tallGrass = Read("grass_tall");
            for (int i = 0; i < meadow.Variants; i++)
            {
                var a = shortGrass.Resolve(i).Parameters;
                var b = meadow.Resolve(i).Parameters;
                var c = tallGrass.Resolve(i).Parameters;
                Assert.Less(a["heightM"],b["heightM"]);
                Assert.Less(b["heightM"],c["heightM"]);
                Assert.Less(a["panicleRatio"],b["panicleRatio"]);
                Assert.Less(b["panicleRatio"],c["panicleRatio"]);
            }
        }

        [TestCase("grass_meadow")]
        [TestCase("grass_short")]
        [TestCase("grass_tall")]
        public void ReducedPlantsKeepRootsSilhouetteAndLeafArea(string id)
        {
            var recipe = Read(id);
            Assert.AreEqual(id,recipe.Id);
            Assert.AreEqual(18,recipe.Lods[0].MaxM);
            Assert.AreEqual(60,recipe.Lods[1].MaxM);
            for (int variant = 0; variant < recipe.Variants; variant++)
            for (int form = 0; form <= 4; form++)
            {
                uint seed = (uint)(8+13*variant);
                string label = $"{id} seed={seed} form={form}";
                var near = Build(seed,form,recipe,variant);
                var far = Build(seed,form,recipe,variant,true);
                try
                {
                    Assert.LessOrEqual(far.triangles.Length*4,near.triangles.Length,label);
                    var a = Size(near.vertices);
                    var b = Size(far.vertices);
                    for (int axis = 0; axis < 3; axis++)
                        Assert.That(b[axis]/a[axis],Is.InRange(.9f,1.1f),label+" axis="+axis);
                    int stride = form == 0 || form == 4 ? 0 : form == 3 ? 4 : 8;
                    int heads = 0;
                    if (stride > 0)
                    {
                        int tillers = Mathf.RoundToInt((float)recipe.Resolve(variant).Parameters["tillers"]);
                        int count = Mathf.RoundToInt((form == 3 ? 25 : form == 2 ? 76 : 104)*(tillers/54f));
                        heads = (near.vertexCount-count*stride)/24;
                        Assert.AreEqual(count*stride+heads*24,near.vertexCount,label);
                    }
                    double area = LeafArea(near,stride,heads);
                    Assert.Greater(area,0,label);
                    Assert.That(LeafArea(far,stride,0)/area,Is.InRange(.99,1.01),label);
                    var roots = Roots(near,stride,heads);
                    var kept = Roots(far,stride,0);
                    Assert.Greater(kept.Count,0,label);
                    Assert.Less(kept.Count,roots.Count,label);
                    foreach (var root in kept)
                        Assert.IsTrue(roots.Exists(p => (p-root).sqrMagnitude < 1e-12f),label);
                }
                finally { Object.DestroyImmediate(near); Object.DestroyImmediate(far); }
            }
        }
    }
}
