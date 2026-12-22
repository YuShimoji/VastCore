using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using V = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    // A studio-only skeletal study. Triangle budgets always use the imported FBX
    // (or the actual generated grass mesh), never this proxy.
    internal sealed class RegionPropStudioPreview : IDisposable
    {
        readonly PreviewRenderUtility renderer = new();
        readonly Material material = new(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
        public Texture2D Image { get; private set; }
        public string Statistics { get; private set; }

        public void Dispose()
        {
            if (Image) Object.DestroyImmediate(Image);
            Object.DestroyImmediate(material);
            renderer.Cleanup();
        }

        static Mesh Skeleton(RegionPropRecipe.Variant v, float keep, float scale)
        {
            float P(string key, float fallback = 0) => v.Parameters.TryGetValue(key, out var n) ? (float)n : fallback;
            float height = P("heightM"), crown = P("crownBaseM", .06f * height);
            float radius = .5f * P("crownWidthM", P("spreadM"));
            float trunk = P("trunkRadiusM", height * .025f);
            var points = new List<Vector3>();
            var indices = new List<int>();
            var colors = new List<Color>();
            var bark = new Color(.22f, .126f, .06f);
            void Rod(Vector3 a, Vector3 b, float width, float tip, Color color)
            {
                var axis = (b - a).normalized;
                var u = Vector3.Cross(axis, Mathf.Abs(axis.y) > .9f ? Vector3.forward : Vector3.up).normalized;
                var w = Vector3.Cross(u, axis);
                int start = points.Count;
                for (int i = 0; i < 6; i++)
                {
                    float angle = Mathf.PI * i / 3;
                    var n = u * Mathf.Cos(angle) + w * Mathf.Sin(angle);
                    points.Add(a + n * width);
                    points.Add(b + n * tip);
                    colors.Add(color); colors.Add(color);
                    int j = start + 2 * i, k = start + 2 * ((i + 1) % 6);
                    indices.AddRange(new[] { j, j+1, k, k, j+1, k+1 });
                }
            }
            bool shrub = v.Parameters.ContainsKey("stems");
            if (!shrub)
            {
                for (int i = 0; i < 10; i++)
                    Rod(Vector3.up * (height * i / 10), Vector3.up * (height * (i+1) / 10),
                        trunk * (1 - i * .09f), trunk * (1 - (i+1) * .09f), bark);
            }
            int branches = Mathf.Clamp(Mathf.RoundToInt(shrub ? P("stems") : 30 * P("branchDensity")), 2, 100);
            int leaves = Mathf.Clamp(Mathf.RoundToInt(P("leafAmount") * (1 - P("deadRatio")) * keep / branches), 1, 160);
            for (int i = 0; i < branches; i++)
            {
                float t = (i + .5f) / branches;
                float angle = i * 2.39996f;
                var dir = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                float envelope = v.CrownShape switch
                {
                    "cone" => 1 - t, "flat" => .95f, "oval" => Mathf.Sin(t * Mathf.PI),
                    _ => Mathf.Sqrt(4 * t * (1 - t))
                };
                var start = Vector3.up * (shrub ? 0 : Mathf.Lerp(crown, height, t * .88f));
                float reach = radius * envelope;
                float rise = shrub ? height * Mathf.Lerp(.55f + .35f * P("trim"), 1, t)
                    : reach * (Mathf.Cos(P("branchAngleDeg") * Mathf.Deg2Rad) + P("upTropism"));
                var end = start + dir * reach + Vector3.up * Mathf.Min(height - start.y, rise);
                if (v.CrownShape == "wind") end.x += radius * t * .5f;
                Rod(start, end, trunk * (shrub ? 1 : .32f), trunk * .06f, bark);
                for (int j = 0; j < leaves; j++)
                {
                    float a = (j + 1) * 2.39996f;
                    var radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a * .7f), Mathf.Sin(a));
                    var p = Vector3.Lerp(start, end, .65f + .35f * Mathf.Repeat(j * .618f, 1));
                    float size = P("leafSizeM") * scale;
                    var q = p + radial * (radius * .22f + size * .45f);
                    Rod(p, q, size * .12f, size * .4f, Color.Lerp(new Color(.045f,.12f,.035f),
                        new Color(.32f,.46f,.09f), .5f + .5f * radial.y));
                }
            }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(points); mesh.SetColors(colors); mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        static Mesh Plant(RegionPropRecipe recipe, int index, int lod, bool backlit, float slope)
        {
            var variant = recipe.Resolve(index);
            bool grass = recipe.Family == "grass";
            var level = recipe.Lods[lod];
            if (grass && variant.Parameters.TryGetValue("tillers", out double tillers) && tillers > 1000)
                throw new InvalidOperationException("画面内の生成負荷が高いため、分げつ数が1000を超える株のプレビューを省略しました。");
            uint seed = unchecked((uint)(recipe.Seed + index));
            Mesh mesh;
            if (!grass) mesh = Skeleton(variant, (float)level.LeafKeep, (float)level.LeafScale);
            else if (recipe.Id == "grass_meadow")
                mesh = RegionOrchardGrass.BuildMeadow(seed, true, false, recipe, index, lod > 0);
            else mesh = RegionOrchardGrass.BuildUnderstory(seed, recipe.Id == "grass_short",
                recipe.Id == "grass_tall", recipe, index, lod > 0);
            try
            {
                float h = (float)variant.Parameters["heightM"];
                float width = (float)(variant.Parameters.TryGetValue("crownWidthM", out var w) ? w : variant.Parameters["spreadM"]);
                var field = new RegionPropDeform(variant, V.Zero, new V(width, h, width), new V(grass ? slope : -slope, 0, 0));
                var p = mesh.vertices;
                var normals = mesh.normals;
                var colors = mesh.colors;
                if (!field.IsIdentity)
                {
                    var xyz = Array.ConvertAll(p, a => new V(a.x, a.y, a.z));
                    var ns = Array.ConvertAll(normals, a => new V(a.x, a.y, a.z));
                    field.Apply(xyz, ns);
                    p = Array.ConvertAll(xyz, a => new Vector3(a.X, a.Y, a.Z));
                    normals = Array.ConvertAll(ns, a => new Vector3(a.X, a.Y, a.Z));
                }
                // Imported woody FBX faces the opposite X direction in Unity.
                var light = new Vector3(-.6f, .7f, backlit ? 1 : -1).normalized;
                for (int i = 0; i < p.Length; i++)
                {
                    if (!grass) { p[i].x *= -1; normals[i].x *= -1; }
                    float diffuse = Mathf.Max(0, Vector3.Dot(normals[i], light));
                    colors[i] *= backlit ? .28f + .65f * diffuse : .72f + .85f * diffuse;
                    colors[i].a = 1;
                }
                mesh.vertices = p;
                mesh.colors = colors;
                mesh.RecalculateBounds();
                return mesh;
            }
            catch { Object.DestroyImmediate(mesh); throw; }
        }

        static GameObject BakedModel(RegionPropDefinition prop, int index, int lod) =>
            AssetDatabase.LoadAssetAtPath<GameObject>(
                $"{RegionPropAssets.ModelsRoot}/{prop.Domain}/{prop.Id}/{prop.MeshVariants[index]}_lod{lod}.fbx");

        // The imported model with the same materials the dive uses.
        static Part[] Baked(RegionPropDefinition prop, int index, int lod)
        {
            var model = BakedModel(prop, index, lod);
            if (!model) throw new InvalidOperationException("この変種はまだ焼いていません。");
            var parts = new List<Part>();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                var sources = filter.GetComponent<MeshRenderer>().sharedMaterials;
                for (int i = 0; i < filter.sharedMesh.subMeshCount; i++)
                    parts.Add(new Part(filter.sharedMesh, i, filter.transform.localToWorldMatrix,
                        RegionPropView.InstancedMaterial(RegionPropAssets.ResolveSource(), RegionBiome.Grassland,
                            sources[Math.Min(i, sources.Length - 1)])));
            }
            return parts.ToArray();
        }

        readonly struct Part
        {
            public readonly Mesh Mesh; public readonly int Sub; public readonly Matrix4x4 Pose; public readonly Material Material;
            public Part(Mesh mesh, int sub, Matrix4x4 pose, Material material)
            { Mesh = mesh; Sub = sub; Pose = pose; Material = material; }
        }

        static Bounds BoundsOf(Part[] parts)
        {
            var bounds = new Bounds();
            for (int i = 0; i < parts.Length; i++)
            {
                var b = GeometryUtility.CalculateBounds(new[] { parts[i].Mesh.bounds.min, parts[i].Mesh.bounds.max }, parts[i].Pose);
                if (i == 0) bounds = b; else bounds.Encapsulate(b);
            }
            return bounds;
        }

        static long Triangles(Mesh mesh)
        {
            long count = 0;
            for (int i = 0; i < mesh.subMeshCount; i++) count += mesh.GetIndexCount(i) / 3;
            return count;
        }

        static string Stats(RegionPropStudioSession session, Mesh mesh, int lod, int index)
        {
            var prop = session.Selected.Prop;
            string count;
            if (session.Recipe.Family == "grass") count = $"生成 {Triangles(mesh):N0}";
            else
            {
                var model = BakedModel(prop, index, lod);
                count = model ? $"焼き済み {model.GetComponentsInChildren<MeshFilter>(true).Sum(f => Triangles(f.sharedMesh)):N0}"
                    : "未焼き";
            }
            string budget = "未設定";
            if (session.Catalog.TechnicalStandards.LodPolicy.TryGetValue(prop.LodTier, out var policy) &&
                lod < policy.LodRatios.Length)
                budget = $"{policy.Lod0TrisMin * policy.LodRatios[lod]:N0}–{policy.Lod0TrisMax * policy.LodRatios[lod]:N0}";
            return $"LOD{lod}    {count} 三角形 / 予算 {budget}（1本）";
        }

        static Mesh Ground(float radius, float slope, float spacing, int count, Func<int, Vector3> offset, bool backlit)
        {
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            var surface = backlit ? new Color(.28f, .25f, .15f) : new Color(.38f, .42f, .31f);
            void Disc(Vector3 center, float size, Color tint, float lift)
            {
                int first = vertices.Count;
                vertices.Add(center + Vector3.up * lift);
                colors.Add(tint);
                for (int i = 0; i < 48; i++)
                {
                    float angle = 2 * Mathf.PI * i / 48;
                    float x = size * Mathf.Cos(angle);
                    vertices.Add(center + new Vector3(x, x * slope + lift, size * Mathf.Sin(angle)));
                    colors.Add(surface);
                    triangles.AddRange(new[] { first, first + 1 + i, first + 1 + (i + 1) % 48 });
                }
            }
            Disc(Vector3.zero, radius, surface, 0);
            for (int i = 0; i < count; i++)
                Disc(offset(i), spacing * .54f, Color.Lerp(surface, Color.black, .65f), spacing * .002f);
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }

        public void Render(RegionPropStudioSession session, int lod, int mode, bool backlit, bool far, int index, bool baked = false)
        {
            var recipe = session.Recipe;
            if (recipe == null || lod < 0 || lod >= recipe.Lods.Count || mode < 0 || mode > 2 ||
                index < 0 || index >= recipe.Variants) throw new ArgumentException("レシピ・LOD・表示方法・変種番号を確認してください。");
            baked &= recipe.Family != "grass";
            var meshes = new List<Mesh>();
            var plants = new List<Part[]>();
            float slope = mode == 2 ? .28f : 0;
            try
            {
                int count = mode == 0 ? 1 : 5;
                for (int i = 0; i < Math.Min(count, recipe.Variants); i++)
                {
                    int number = (index + i) % recipe.Variants;
                    if (baked) { plants.Add(Baked(session.Selected.Prop, number, lod)); continue; }
                    meshes.Add(Plant(recipe, number, lod, backlit, slope));
                    plants.Add(new[] { new Part(meshes[i], 0, Matrix4x4.identity, material) });
                }
                Statistics = Stats(session, plants[0][0].Mesh, lod, index);
                var bounds = BoundsOf(plants[0]);
                float spacing = Mathf.Max(bounds.size.x, bounds.size.y * .42f) * .76f;
                Vector3 Offset(int i)
                {
                    int step = (i+1)/2 * (i%2 == 0 ? 1 : -1);
                    return new Vector3(step * spacing, step * spacing * slope, i % 3 * spacing * .53f);
                }
                for (int i = 1; i < count; i++)
                {
                    var b = BoundsOf(plants[i % plants.Count]);
                    b.center += Offset(i);
                    bounds.Encapsulate(b);
                }
                float distance = far ? 30 : Mathf.Max(.1f, bounds.extents.magnitude * 2.65f);
                var ground = Ground(distance * 1.6f, slope, spacing, count, Offset, backlit);
                meshes.Add(ground);
                var camera = renderer.camera;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = backlit ? new Color(.99f,.85f,.63f) : new Color(.71f,.8f,.83f);
                camera.fieldOfView = 50;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = distance * 3 + bounds.size.magnitude + 10;
                camera.transform.rotation = Quaternion.Euler(6, 0, 0);
                camera.transform.position = bounds.center - camera.transform.forward * distance;
                material.SetInt("_ZWrite", 1);
                material.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
                material.SetInt("_Cull", 0);
                renderer.lights[0].intensity = backlit ? 1.1f : 1.5f;
                renderer.lights[0].transform.rotation = Quaternion.LookRotation(-new Vector3(-.6f, .7f, backlit ? 1 : -1));
                renderer.ambientColor = new Color(.42f, .46f, .5f);
                renderer.BeginStaticPreview(new Rect(0, 0, 900, 720));
                Texture2D next = null;
                try
                {
                    try
                    {
                        renderer.DrawMesh(ground, Vector3.zero, Quaternion.identity, material, 0);
                        for (int i = 0; i < count; i++)
                            foreach (var part in plants[i % plants.Count])
                                renderer.DrawMesh(part.Mesh, Matrix4x4.Translate(Offset(i)) * part.Pose, part.Material, part.Sub);
                        renderer.Render(true);
                    }
                    finally { next = renderer.EndStaticPreview(); }
                }
                catch { if (next) Object.DestroyImmediate(next); throw; }
                if (Image) Object.DestroyImmediate(Image);
                Image = next;
            }
            finally { foreach (var mesh in meshes) Object.DestroyImmediate(mesh); }
        }
    }
}
