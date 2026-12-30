using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    /// <summary>葉束キットの対応表（foliage-kit.json）と、焼き出したモデル・絵・シェーダーの食い違いを見つける。</summary>
    public class RegionFoliageKitTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static object Table() => typeof(RegionFoliageKit).GetMethod("Load", Any).Invoke(null, null);

        private static T Get<T>(object o, string field) => (T)o.GetType().GetField(field, Any).GetValue(o);

        private static int Triangles(GameObject model)
        {
            long indices = 0;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
                for (int s = 0; s < filter.sharedMesh.subMeshCount; s++) indices += filter.sharedMesh.GetIndexCount(s);
            return (int)(indices / 3);
        }

        [Test]
        public void EveryBind_PointsToACatalogItemAndAKit()
        {
            var catalog = new HashSet<string>();
            foreach (RegionPropDefinition prop in RegionPropCatalog.LoadDefault().Props) catalog.Add(prop.Id);
            var kits = new HashSet<string>();
            foreach (object kit in Get<IEnumerable>(Table(), "kits")) kits.Add(Get<string>(kit, "id"));
            int binds = 0;
            foreach (object bind in Get<IEnumerable>(Table(), "binds"))
            {
                binds++;
                Assert.IsTrue(catalog.Contains(Get<string>(bind, "catalogId")), Get<string>(bind, "catalogId"));
                Assert.Greater(Get<float>(bind, "scale"), 0f);
                foreach (string kit in Get<string[]>(bind, "kits")) Assert.IsTrue(kits.Contains(kit), kit);
            }
            Assert.Greater(binds, 0);
        }

        [Test]
        public void EveryKitVariant_HasThreeLevelsThatGetCheaper_AndStandsOnTheGround()
        {
            foreach (object kit in Get<IEnumerable>(Table(), "kits"))
            {
                string id = Get<string>(kit, "id"), folder = RegionFoliageKit.Folder + id + "/" + id;
                Assert.Less(Get<float>(kit, "lod1M"), Get<float>(kit, "lod2M"), id);
                Assert.IsNotNull(Resources.Load<Texture2D>(folder + "_spray_rgba"), id);
                Assert.IsNotNull(Resources.Load<Texture2D>(folder + "_spray_nao"), id);
                for (int v = 0; v < Get<int>(kit, "variants"); v++)
                {
                    int before = int.MaxValue;
                    for (int level = 0; level < 3; level++)
                    {
                        string name = $"{folder}__{v}_lod{level}";
                        var model = Resources.Load<GameObject>(name);
                        Assert.IsNotNull(model, name);
                        int triangles = Triangles(model);
                        Assert.Less(triangles, before, name);
                        before = triangles;
                        var filter = model.GetComponentInChildren<MeshFilter>();
                        Bounds b = filter.sharedMesh.bounds;
                        Matrix4x4 local = model.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                        Vector3 size = local.MultiplyVector(b.size);
                        Assert.That(Mathf.Abs(size.y), Is.InRange(0.3f, 30f), name + " の高さ（m、Y が上）");
                        Assert.Less(local.MultiplyPoint3x4(b.min).y, 0.05f, name + " の足元");
                        Assert.IsTrue(filter.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color), name + " の頂点色");
                    }
                }
            }
        }

        [Test]
        public void EveryClump_NamesARegisteredModel()
        {
            RegionPropAssetRegistry registry = RegionPropAssetRegistry.LoadFromResources();
            RegionPropCatalog catalog = RegionPropCatalog.LoadDefault();
            int clumps = 0;
            foreach (object bind in Get<IEnumerable>(Table(), "binds"))
            {
                var list = Get<IEnumerable>(bind, "clumps");
                if (list == null) continue;
                string id = Get<string>(bind, "catalogId");
                Assert.IsTrue(catalog.TryGetProp(id, out RegionPropDefinition prop), id);
                var variants = new HashSet<string>();
                foreach (RegionPropModel model in registry.Models(prop.Domain, id)) variants.Add(model.Variant);
                foreach (object clump in list)
                {
                    clumps++;
                    // 名前が違うと黙って1本だけになるので、ここで止める
                    Assert.IsTrue(variants.Contains(Get<string>(clump, "variant")), Get<string>(clump, "variant") + " / " + string.Join(", ", variants));
                    Assert.Greater(Get<int>(clump, "count"), 1);
                }
            }
            Assert.Greater(clumps, 0);
        }

        [Test]
        public void Kits_AreOnByDefault()
        {
            Assert.IsTrue((bool)typeof(RegionFoliageKit).GetProperty("Enabled", Any).GetValue(null));
        }

        [Test]
        public void LeafShader_Compiles()
        {
            var shader = Resources.Load<Shader>("RegionMap3D/RegionFoliage");
            Assert.IsNotNull(shader);
            Assert.IsTrue(shader.isSupported);
        }
    }
}
