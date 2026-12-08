using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 段9-2 の方向2の目抜き通りの店（1〜3 階・パラペット・歩道の上の庇）の基準部品（LOD0 / LOD1 の FBX、scripts/blender/build_shop.py）を、
    /// URP の材質と変種ごとの LODGroup 付きプレハブにして Resources へ置く。
    /// 実行時は <see cref="RegionShops"/> が読み、店ごとに煉瓦・塗り壁・看板・庇・屋上の材質を差し替える。
    /// 窓・ドア・縁・コンクリートは RegionHouseAssets が作る Houses/Materials を使う。
    /// </summary>
    public static class RegionShopAssets
    {
        private const string Art = "Assets/Art/Houses/Shops/";
        private const string Lod0 = Art + "shop_kit_LOD0.fbx";
        private const string Lod1 = Art + "shop_kit_LOD1.fbx";
        private const string Tex = "Assets/Art/Houses/Textures/";
        private const string Out = "Assets/Resources/" + RegionShops.ResourceFolder + "/";
        private const string Mats = Out + "Materials/";
        private const string HouseMats = "Assets/Resources/RegionMap3D/Houses/Materials/";

        // LOD0 を切る距離（ゲームのカメラから）。間口 7〜20 m の店は約 120 m まで店先と庇の柱を保つ。
        // h = size × lodBias / (2 × tan(FOV / 2) × d)（RegionMidriseAssets と同じ）
        private const float Lod0EndMetres = 120f;
        private const float ProjectLodBias = 2f;
        private const float GameFovDegrees = 60f;
        private const float MaxScreenHeight = 0.95f;
        private const float Lod1ScreenHeight = 0.002f;

        [MenuItem("Vastcore/Region Map/Stage 9 Base Parts/Rebuild Main Street Shops (Direction 2)")]
        public static void Rebuild()
        {
            Directory.CreateDirectory(Mats);
            Material brick = Lit("shop_wall", "Bricks105_1K-JPG_Color.jpg", "Bricks105_1K-JPG_NormalGL.jpg", new Vector2(2.4f, 1.2f), 0.12f, Color.white);
            Material render = Lit("shop_render", "Plaster001_1K-JPG_Color.jpg", "Plaster001_1K-JPG_NormalGL.jpg", new Vector2(2f, 2f), 0.1f, new Color(0.96f, 0.9f, 0.78f));
            // 平屋根の屋上：灰の防水面。実行時に地図の屋根の色へ寄せる
            Material roof = Lit("shop_roof", "Plaster001_1K-JPG_Color.jpg", "Plaster001_1K-JPG_NormalGL.jpg", new Vector2(2f, 2f), 0.06f, new Color(0.7f, 0.7f, 0.69f));
            // 庇の波板（亜鉛めっき・塗装）。リブは面の縦（UV の v）方向に流れる
            Material awning = Lit("shop_awning", "CorrugatedSteel005_Paint_Color.jpg", "CorrugatedSteel005_1K-JPG_NormalGL.jpg", new Vector2(0.9f, 0.9f), 0.45f, new Color(0.62f, 0.65f, 0.68f));
            awning.SetFloat("_Metallic", 0.35f);
            Material sign = Plain("shop_sign", new Color(0.09f, 0.26f, 0.17f), 0.35f);
            // 店先のガラス：空を映す滑らかな面に、点いた店内の暖色を薄く足す
            Material display = Plain("shop_display", new Color(0.1f, 0.11f, 0.12f), 0.93f);
            display.EnableKeyword("_EMISSION");
            display.SetColor("_EmissionColor", new Color(0.3f, 0.25f, 0.18f)); // 店内の明かり：日中でも黒い穴に見えない
            display.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(display);
            var byName = new Dictionary<string, Material>
            {
                [RegionShops.WallSlot] = brick,
                [RegionShops.RenderSlot] = render,
                [RegionShops.RoofSlot] = roof,
                [RegionShops.AwningSlot] = awning,
                [RegionShops.SignSlot] = sign,
                ["shop_display"] = display,
                ["house_trim"] = House("house_trim"),
                ["house_glass"] = House("house_glass"),
                ["house_glass_blind"] = House("house_glass_blind"),
                ["house_door"] = House("house_door"),
                ["house_concrete"] = House("house_concrete"),
            };
            AssetDatabase.SaveAssets();

            Import(Lod0, byName);
            Import(Lod1, byName);

            var lods = new Dictionary<string, Transform[]>();
            Collect(Lod0, 0, lods);
            Collect(Lod1, 1, lods);
            // 既存のプレハブは消さずに同じパスへ上書きする（消すと GUID が変わり、参照が切れる）
            int made = 0;
            var produced = new HashSet<string>();
            long lod0Triangles = 0, lod1Triangles = 0;
            foreach (KeyValuePair<string, Transform[]> entry in lods)
            {
                if (entry.Value[0] == null || entry.Value[1] == null) throw new InvalidOperationException("LOD pair missing for " + entry.Key);
                var root = new GameObject(entry.Key);
                try
                {
                    var renderers = new Renderer[2];
                    for (int i = 0; i < 2; i++)
                    {
                        Transform src = entry.Value[i];
                        var part = new GameObject(src.name);
                        part.transform.SetParent(root.transform, false);
                        // FBX の子の回転（軸の変換）をそのまま持つ。床は y = 0（基礎は y < 0 に垂れる）
                        part.transform.localRotation = src.localRotation;
                        part.transform.localScale = src.localScale;
                        Mesh mesh = src.GetComponent<MeshFilter>().sharedMesh;
                        part.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var renderer = part.AddComponent<MeshRenderer>();
                        renderer.sharedMaterials = src.GetComponent<MeshRenderer>().sharedMaterials;
                        renderer.shadowCastingMode = ShadowCastingMode.On;
                        renderer.receiveShadows = true;
                        renderers[i] = renderer;
                        long tris = 0;
                        for (int s = 0; s < mesh.subMeshCount; s++) tris += mesh.GetIndexCount(s) / 3;
                        if (i == 0) lod0Triangles += tris; else lod1Triangles += tris;
                    }
                    Bounds b = renderers[0].bounds;
                    float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                    float h0 = size * ProjectLodBias / (2f * Mathf.Tan(GameFovDegrees * 0.5f * Mathf.Deg2Rad) * Lod0EndMetres);
                    float groupSize = h0 > MaxScreenHeight ? size * MaxScreenHeight / h0 : size;
                    float stored0 = Mathf.Min(h0, MaxScreenHeight);
                    var group = root.AddComponent<LODGroup>();
                    group.fadeMode = LODFadeMode.CrossFade;
                    group.animateCrossFading = true;
                    group.SetLODs(new[] { new LOD(stored0, new[] { renderers[0] }), new LOD(Lod1ScreenHeight, new[] { renderers[1] }) });
                    group.RecalculateBounds();
                    if (groupSize < size - 0.01f) group.size = groupSize;
                    string path = Out + entry.Key + ".prefab";
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    produced.Add(path);
                    made++;
                    // 正面（+Z）が通りの側：部品の z の正の端は庇の先（間口の中心から奥行きの半分 + 2.9 m）
                    if (made == 1)
                        Debug.Log("[RegionShopAssets] " + entry.Key + " bounds " + b.center + " / " + b.size + " (front is +Z; the verandah reaches z = depth / 2 + 2.9)");
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
            // 今の FBX から作られなくなったプレハブだけを消す
            foreach (string existing in Directory.GetFiles(Out, "shop_*.prefab"))
            {
                string assetPath = existing.Replace('\\', '/');
                if (!produced.Contains(assetPath)) AssetDatabase.DeleteAsset(assetPath);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[RegionShopAssets] Rebuilt " + made + " shop prefabs in " + Out + " (triangles total LOD0 " + lod0Triangles + ", LOD1 " + lod1Triangles + ")");
        }

        /// <summary>バッチ: Unity.exe -batchmode -executeMethod Vastcore.RegionMap.Editor.RegionShopAssets.RebuildFromCommandLine</summary>
        public static void RebuildFromCommandLine()
        {
            try
            {
                Rebuild();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        private static void Import(string fbx, Dictionary<string, Material> byName)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx) ?? throw new InvalidOperationException(fbx + " is not imported.");
            importer.globalScale = 1f;
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.isReadable = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            foreach (KeyValuePair<string, Material> slot in byName)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot.Key), slot.Value);
            importer.SaveAndReimport();
        }

        private static void Collect(string fbx, int level, Dictionary<string, Transform[]> lods)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx) ?? throw new InvalidOperationException(fbx);
            string tag = "_LOD" + level;
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.EndsWith(tag, StringComparison.Ordinal) || t.GetComponent<MeshRenderer>() == null) continue;
                string id = t.name.Substring(0, t.name.Length - tag.Length);
                if (!lods.TryGetValue(id, out Transform[] pair)) lods[id] = pair = new Transform[2];
                pair[level] = t;
            }
        }

        private static Material House(string name) =>
            AssetDatabase.LoadAssetAtPath<Material>(HouseMats + name + ".mat")
            ?? throw new InvalidOperationException(HouseMats + name + ".mat is missing; run RegionHouseAssets first.");

        private static Material Asset(string name)
        {
            string path = Mats + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? throw new InvalidOperationException("URP Lit");
            if (material == null)
            {
                material = new Material(lit);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = lit;
            material.enableInstancing = true;
            return material;
        }

        /// <summary>UV は面の上の m。タイルの実寸（m）で繰り返す。</summary>
        private static Material Lit(string name, string colour, string normal, Vector2 tileMetres, float smoothness, Color tint)
        {
            Material material = Asset(name);
            material.SetTexture("_BaseMap", Load(Tex + colour));
            material.SetTextureScale("_BaseMap", new Vector2(1f / tileMetres.x, 1f / tileMetres.y));
            material.SetColor("_BaseColor", tint);
            material.SetTexture("_BumpMap", Load(Tex + normal));
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material Plain(string name, Color colour, float smoothness)
        {
            Material material = Asset(name);
            material.SetTexture("_BaseMap", null);
            material.SetColor("_BaseColor", colour);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Texture2D Load(string path) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? throw new InvalidOperationException(path + " is not imported.");
    }
}
