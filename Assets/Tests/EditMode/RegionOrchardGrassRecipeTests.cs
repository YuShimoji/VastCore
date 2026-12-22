using System.Collections.Generic;
using System.IO;
using System.Reflection;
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

        static readonly System.Type View=typeof(RegionOrchardGrass).Assembly.GetType(
            "Vastcore.RegionMap.RegionHarvestView",true);
        const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Static;
        static int Limit(string name) => (int)View.GetField(name,Static).GetRawConstantValue();

        [Test]
        public void MeadowBoundariesHaveOneOwnerBeforeThinning()
        {
            var level=(System.Func<float,float,int>)View.GetMethod("Level",Static)
                .CreateDelegate(typeof(System.Func<float,float,int>));
            foreach(float t in new[]{0f,.25f,.51f,.99999f})
            {
                for(int i=0;i<=1500;i++)
                {
                    float d=i*.1f;
                    int actual=level(d,t);
                    int owners=(actual==0 ? 1 : 0)+(actual==1 || actual==2 ? 1 : 0)+(actual==3 ? 1 : 0);
                    Assert.AreEqual(d<150 ? 1 : 0,owners);
                    Assert.AreEqual(d<=18,actual==0);
                    Assert.AreEqual(d>=60 && d<150,actual==3);
                }
                float boundary=18+4*t;
                Assert.AreEqual(t==0 ? 0 : 1,level(boundary-.00001f,t));
                Assert.AreEqual(2,level(boundary+.00001f,t));
                Assert.AreEqual(-1,level(150,t));
                Assert.AreEqual(-1,level(151,t));
            }
        }

        [Test]
        public void MeadowRootsAndSeedsMatchTheOriginalGrid()
        {
            var type=View.GetNestedType("MeadowRoot",BindingFlags.NonPublic);
            var seed=View.GetMethod("MeadowSeed",Static);
            for(int x=508;x<=516;x++)
            for(int j=0;j<2;j++)
            {
                const int z=1227;
                const uint salt=8101;
                uint key=salt+(uint)j*2729;
                var args=new object[]{x,z,j,salt};
                var a=System.Activator.CreateInstance(type,args);
                var b=System.Activator.CreateInstance(type,args);
                Assert.AreEqual(a,b);
                Assert.AreEqual(key,type.GetField("Key").GetValue(b));
                Assert.AreEqual(x+(double)RegionNoise.Hash01(x,z,key),x+(double)(float)type.GetField("U").GetValue(b));
                Assert.AreEqual(z+(double)RegionNoise.Hash01(x,z,key+1),z+(double)(float)type.GetField("V").GetValue(b));
                int variant=(int)(RegionNoise.Hash01(x,z,key+3)*4);
                Assert.AreEqual((uint)(8+variant*13),seed.Invoke(null,new[]{type.GetProperty("Variant").GetValue(b)}));
            }
        }

        [Test]
        public void MovingThroughHandoffKeepsPivotAndVariantAndRepeatsPose()
        {
            var plant=View.GetNestedType("Plant",BindingFlags.NonPublic);
            var pose=View.GetNestedType("MeadowCache",BindingFlags.NonPublic).GetMethod("TryPose",Static);
            var input=System.Activator.CreateInstance(plant);
            void Set(string name,object value) => plant.GetField(name).SetValue(input,value);
            Set("East",512.25d);
            Set("South",1024.75d);
            Set("Height",9.993f);
            Set("CellHeight",10f);
            Set("Rotation",Quaternion.identity);
            Set("Variant",2);
            Set("Transition",.5f);
            Set("End",147f);
            Set("Scale",1f);
            Set("Spread",.6f);
            object At(float distance)
            {
                var args=new object[]{input,512d,1024d,new Vector3(.25f-distance,10,-.75f),null};
                return (bool)pose.Invoke(null,args) ? args[4] : null;
            }
            Assert.IsNull(At(18));
            foreach(float distance in new[]{18.001f,19.999f,20,20.001f,59.999f,60,146.99f})
            {
                var item=At(distance);
                Assert.NotNull(item);
                Assert.AreEqual(item,At(distance));
                int group=(int)item.GetType().GetField("Group").GetValue(item);
                Assert.AreEqual(distance<20 ? 2 : distance<60 ? 6 : 10,group);
                var matrix=(Matrix4x4)item.GetType().GetField("Matrix").GetValue(item);
                Assert.AreEqual(new Vector3(.25f,9.993f,-.75f),matrix.MultiplyPoint3x4(Vector3.zero));
                // Same size as the near plant at the seam: no bare ring at 18 m.
                if(distance<22) Assert.AreEqual(1,matrix.lossyScale.y,1e-4f);
            }
            Assert.IsNull(At(147));
            Set("End",150f);
            Assert.IsNull(At(150));
            Assert.IsNull(At(151));
        }

        [TestCase("Middle",8,72)]
        [TestCase("Middle",8,352)]
        [TestCase("Far",4,36)]
        [TestCase("Turf",4,36)]
        public void MeadowBudgetsKeepNearestRegardlessOfVisitOrder(string band,int groups,int cost)
        {
            var heap=View.GetNestedType("Nearest",BindingFlags.NonPublic);
            var item=View.GetNestedType("Instance",BindingFlags.NonPublic);
            int cap=Limit(band+"Limit"),budget=Limit(band+"Triangles"),batch=Limit("BatchSize");
            Assert.LessOrEqual((cap-1)/batch+groups,Limit(band+"Calls"));
            var add=heap.GetMethod("Add");
            var distance=item.GetField("Distance");
            var candidate=System.Activator.CreateInstance(item);
            item.GetField("Triangles").SetValue(candidate,cost);
            foreach(bool reverse in new[]{false,true})
            {
                var queue=System.Activator.CreateInstance(heap,new object[]{cap});
                for(int i=0;i<cap+51;i++)
                {
                    distance.SetValue(candidate,(float)(reverse ? cap+50-i : i));
                    add.Invoke(queue,new[]{candidate});
                }
                Assert.AreEqual(cap,heap.GetField("Count").GetValue(queue));
                int reduced=System.Math.Min(budget,cap*cost-3*cost);
                heap.GetMethod("Trim").Invoke(queue,new object[]{reduced});
                int count=(int)heap.GetField("Count").GetValue(queue);
                Assert.AreEqual(reduced/cost,count);
                Assert.AreEqual(count*cost,heap.GetField("Triangles").GetValue(queue));
                var items=(System.Array)heap.GetField("Items").GetValue(queue);
                var kept=new HashSet<float>();
                for(int i=0;i<count;i++) kept.Add((float)distance.GetValue(items.GetValue(i)));
                for(int i=0;i<count;i++) Assert.IsTrue(kept.Contains(i));
            }
        }

        [Test]
        public void PlayerPaniclesMatchRecipeAndClumpsHaveVolume()
        {
            var recipe=Read("grass_meadow");
            for(int variant=0;variant<4;variant++)
            {
                uint seed=(uint)(8+13*variant);
                var authored=RegionOrchardGrass.BuildUnderstory(seed,false,true,recipe,variant,true);
                var player=RegionOrchardGrass.BuildMeadowPanicleLod(seed);
                var clump=RegionOrchardGrass.BuildMeadowClump(seed);
                try
                {
                    Assert.AreEqual(Digest(authored),Digest(player));
                    Assert.LessOrEqual(player.triangles.Length/3,72);
                    Assert.AreEqual(36,clump.triangles.Length/3);
                    var points=clump.vertices;
                    var size=Size(points);
                    Assert.Greater(size.x,.3f);
                    Assert.Greater(size.z,.3f);
                    Assert.GreaterOrEqual(size.y*.4f,.25f);
                    Assert.LessOrEqual(size.y*.82f,.91f);
                    var normal=Vector3.Cross(points[1]-points[0],points[2]-points[0]).normalized;
                    Assert.IsTrue(System.Array.Exists(points,p=>Mathf.Abs(Vector3.Dot(normal,p-points[0]))>.1f));
                }
                finally
                {
                    Object.DestroyImmediate(authored);
                    Object.DestroyImmediate(player);
                    Object.DestroyImmediate(clump);
                }
            }
        }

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
