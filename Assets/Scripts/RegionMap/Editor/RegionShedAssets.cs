using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 裏庭の物置（段9-2）：Assets/Art/Models/SET/set_backyard_shed/ の小屋（Blender Phase 01 の cabin、LOD0・LOD1 の FBX）から、
    /// 材質名を RegionPropAssets.SurfaceFor（草原の風化の色調）で共有の PBR（Vastcore/RegionProp）へ読み替えた材質と、
    /// LODGroup のプレハブを Resources/RegionMap3D/Sheds/ へ作る。実行時は RegionHouses が地図の物置の箱の代わりに立てる。
    /// </summary>
    public static class RegionShedAssets
    {
        private const string Models = "Assets/Art/Models/SET/set_backyard_shed/";
        private const string Out = "Assets/Resources/" + RegionHouses.ShedFolder + "/";
        private const string Mats = Out + "Materials/";
        // 小屋（最大辺 約4 m）：LOD0 は画面の高さの 12% まで（縦の画角 62°・lodBias 2 で約 58 m。それより先は屋根の継ぎ目の差だけ）。
        // LOD1 は近景のチャンクの外まで
        internal static readonly float[] ScreenHeights = { 0.12f, 0.002f };

        // LOD1（58 m より先）は描画呼び出しを減らすため材質を 4 つにまとめ（破風・扉・内部→板、金具→亜鉛）、影を落とさない。
        // 街の物置は 895 棟あり、ほとんどが LOD1 で、材質 1 つが描画呼び出し 1 回（影の段ごとにもう 1 回）になる
        private static readonly Dictionary<string, string> FarMerge = new Dictionary<string, string>
        {
            { "timber_trim_end", "timber_weathered_siding" },
            { "paint_door", "timber_weathered_siding" },
            { "wood_charred_interior", "timber_weathered_siding" },
            { "iron_hardware", "steel_zinc" },
        };
        private const string FarMesh = Out + "shed_cabin_lod1_merged.asset";

        [MenuItem("Vastcore/Region Map/Stage 9 Base Parts/Rebuild Backyard Shed")]
        public static void Rebuild()
        {
            var materials = new Dictionary<string, Material>();
            Directory.CreateDirectory(Mats);
            GameObject lod0 = Model("cabin_lod0.fbx"), lod1 = Model("cabin_lod1.fbx");
            var report = new List<string>();

            Save(RegionHouses.ShedPrefab, root =>
            {
                Renderer[] near = Copy(lod0, root.transform, "LOD0", materials);
                Renderer[] far = Copy(lod1, root.transform, "LOD1", materials);
                MergeFar(far, materials);
                var group = root.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.None;
                group.SetLODs(new[] { new LOD(ScreenHeights[0], near), new LOD(ScreenHeights[1], far) });
                group.RecalculateBounds();
                report.Add("lod: LOD0 " + Describe(near) + " / LOD1 " + Describe(far) + " / LODGroup size " + group.size.ToString("0.000"));
            });
            foreach (KeyValuePair<string, Material> m in materials)
                report.Add("material " + m.Key + " -> key " + RegionPropAssets.SurfaceFor(m.Key).Key + ", map " + RegionPropAssets.SurfaceFor(m.Key).ColorPath);
            AssetDatabase.SaveAssets();
            foreach (string line in report) Debug.Log("[RegionShedAssets] " + line);
        }

        private static GameObject Model(string file) =>
            AssetDatabase.LoadAssetAtPath<GameObject>(Models + file) ?? throw new InvalidOperationException(Models + file + " is not imported.");

        private static void Save(string name, Action<GameObject> fill)
        {
            var root = new GameObject(name);
            try
            {
                fill(root);
                var col = root.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, 1.5f, 0f);
                col.size = new Vector3(3.9f, 3f, 3.2f);
                PrefabUtility.SaveAsPrefabAsset(root, Out + name + ".prefab");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>モデルの描画部品を、モデルの根からの変換を保ったままプレハブの子へ写す。</summary>
        private static Renderer[] Copy(GameObject model, Transform parent, string label, Dictionary<string, Material> materials)
        {
            var group = new GameObject(label);
            group.transform.SetParent(parent, false);
            var list = new List<Renderer>();
            Matrix4x4 toRoot = model.transform.worldToLocalMatrix;
            foreach (MeshRenderer src in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                Matrix4x4 m = toRoot * src.transform.localToWorldMatrix;
                var part = new GameObject(src.name);
                part.transform.SetParent(group.transform, false);
                part.transform.localPosition = m.GetColumn(3);
                part.transform.localRotation = m.rotation;
                part.transform.localScale = m.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = src.GetComponent<MeshFilter>().sharedMesh;
                var renderer = part.AddComponent<MeshRenderer>();
                Material[] slots = src.sharedMaterials;
                for (int i = 0; i < slots.Length; i++) slots[i] = Shared(slots[i] != null ? slots[i].name : "", materials);
                renderer.sharedMaterials = slots;
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
                list.Add(renderer);
            }
            return list.ToArray();
        }

        /// <summary>遠景版の描画部品（1 つ）のサブメッシュを、まとめた先の材質ごとに 1 つへ寄せ、影を切る。メッシュは FarMesh に保存する（GUID を保つ）。</summary>
        private static void MergeFar(Renderer[] far, Dictionary<string, Material> materials)
        {
            if (far.Length != 1) throw new InvalidOperationException("cabin_lod1.fbx should hold one joined mesh, found " + far.Length);
            Renderer renderer = far[0];
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            Mesh src = filter.sharedMesh;
            Material[] slots = renderer.sharedMaterials;
            var order = new List<Material>();
            var groups = new List<List<int>>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                Material target = slots[s];
                if (target != null && FarMerge.TryGetValue(target.name, out string into))
                    target = Shared(into, materials);
                int at = order.IndexOf(target);
                if (at < 0) { order.Add(target); groups.Add(new List<int>()); at = order.Count - 1; }
                groups[at].AddRange(src.GetTriangles(s));
            }
            Mesh merged = Object.Instantiate(src);
            merged.name = "shed_cabin_lod1_merged";
            merged.subMeshCount = order.Count;
            for (int i = 0; i < order.Count; i++) merged.SetTriangles(groups[i], i, false);
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(FarMesh);
            if (saved == null) AssetDatabase.CreateAsset(merged, FarMesh);
            else
            {
                EditorUtility.CopySerialized(merged, saved);
                Object.DestroyImmediate(merged);
                merged = saved;
            }
            filter.sharedMesh = merged;
            renderer.sharedMaterials = order.ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>RegionPropView.RealMaterial と同じ値の入れ方で、名前から共有の PBR の材質を作る（保存する）。</summary>
        private static Material Shared(string sourceName, Dictionary<string, Material> materials)
        {
            if (materials.TryGetValue(sourceName, out Material cached)) return cached;
            // 草原の風化の色調（木は明るさ ×0.86・冷たい側へ）を使う。木目を軸に沿わせる TimberMapping は描画ごとの
            // _PropTimberAxis が要るので使わず、UV のまま（_PropPhoto.y = 0）
            RegionPropSurface surface = RegionPropAssets.SurfaceFor(sourceName, weatherGrassland: true);
            Shader shader = Shader.Find("Vastcore/RegionProp") ?? throw new InvalidOperationException("Vastcore/RegionProp");
            string path = Mats + sourceName + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = sourceName };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.enableInstancing = true;
            Texture2D color = Tex(surface.ColorPath), normal = Tex(surface.NormalPath), rough = Tex(surface.RoughnessPath);
            Color tint = color != null ? surface.Value * surface.Match : surface.Linear;
            tint.a = 1f;
            if (color != null)
            {
                tint.r *= 1f + 0.05f * surface.Warmth;
                tint.b *= 1f - 0.07f * surface.Warmth;
            }
            mat.SetTexture("_BaseMap", color);
            mat.SetTexture("_NormalMap", normal);
            mat.SetTexture("_RoughnessMap", rough);
            mat.SetFloat("_UseRoughnessMap", rough != null ? 1f : 0f);
            mat.SetFloat("_PackedSurface", rough != null && surface.PackedSurface ? 1f : 0f);
            mat.SetColor("_BaseColor", QualitySettings.activeColorSpace == ColorSpace.Linear ? tint.gamma : tint);
            mat.SetFloat("_Roughness", surface.Roughness);
            mat.SetFloat("_Metallic", surface.Metallic);
            mat.SetVector("_PropPhoto", new Vector4(surface.StoneTileMetres, 0f, 0f, 0f));
            EditorUtility.SetDirty(mat);
            materials[sourceName] = mat;
            return mat;
        }

        private static Texture2D Tex(string path) => string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);

        private static string Describe(Renderer[] renderers)
        {
            int tris = 0, subs = 0;
            foreach (Renderer r in renderers)
            {
                Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
                subs += mesh.subMeshCount;
                for (int s = 0; s < mesh.subMeshCount; s++) tris += (int)mesh.GetIndexCount(s) / 3;
            }
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers) b.Encapsulate(r.bounds);
            return $"{renderers.Length} renderers, {subs} submeshes, {tris} tris, bounds center {b.center:F3} size {b.size:F3}";
        }

        /// <summary>バッチ: -executeMethod Vastcore.RegionMap.Editor.RegionShedAssets.RebuildFromCommandLine</summary>
        public static void RebuildFromCommandLine()
        {
            try
            {
                AssetDatabase.Refresh();
                Rebuild();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// バッチ: 小屋のプレハブを作り直し、探索シーンの開発版 Windows Player を -regionOut へビルドする（計測は Player の -measureShed）。
        /// </summary>
        public static void BuildPlayerFromCommandLine()
        {
            try
            {
                AssetDatabase.Refresh();
                Rebuild();
                RegionTerrainViewMenu.UseBuildQuality();
                string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/shed"));
                Directory.CreateDirectory(output);
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { RegionMapMenu.ExplorerScenePath },
                    locationPathName = Path.Combine(output, "VastCoreRegionExplorer.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.Development
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException("VastCore Player build: " + report.summary.result);
                Debug.Log($"[RegionShedAssets] Windows Player: {report.summary.totalSize} bytes, {report.summary.totalTime}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }
    }
}
