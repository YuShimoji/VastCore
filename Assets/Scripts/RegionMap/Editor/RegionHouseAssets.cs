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
    /// 段9-2 の方向2の戸建ての基準部品（scripts/blender/build_house.py の house_kit.fbx、ambientCG CC0 の
    /// 化粧煉瓦・瓦・波板・塗り壁）を、URP の材質と変種ごとの LODGroup 付きプレハブにして Resources へ置く。
    /// 実行時は <see cref="RegionHouses"/> が読み、家ごとに壁と屋根の材質を差し替える。
    /// </summary>
    public static class RegionHouseAssets
    {
        private const string Art = "Assets/Art/Houses/";
        private const string Fbx = Art + "house_kit.fbx";
        private const string Tex = Art + "Textures/";
        private const string Out = "Assets/Resources/" + RegionHouses.ResourceFolder + "/";
        private const string Mats = Out + "Materials/";

        // 家の大きさ（約 15 m）が画面の高さに占める割合：LOD0 は約 110 m まで、LOD1 は近景のチャンクの外まで
        private static readonly float[] ScreenHeights = { 0.12f, 0.002f };

        [MenuItem("Vastcore/Region Map/Stage 9 Base Parts/Rebuild Houses (Direction 2)")]
        public static void Rebuild()
        {
            ConfigureTextures();
            Directory.CreateDirectory(Mats);
            // 差し替えの元（プレハブに付く既定）と、実行時に色を付ける元の材質
            Material brick = Lit("house_wall_brick", "Bricks105_1K-JPG_Color.jpg", "Bricks105_1K-JPG_NormalGL.jpg", new Vector2(2.4f, 1.2f), 0.12f, Color.white);
            Lit("house_wall_render", "Plaster001_1K-JPG_Color.jpg", "Plaster001_1K-JPG_NormalGL.jpg", new Vector2(2f, 2f), 0.1f, Color.white);
            Material metal = Lit("house_roof_metal", "CorrugatedSteel005_Paint_Color.jpg", "CorrugatedSteel005_1K-JPG_NormalGL.jpg", new Vector2(0.9f, 0.9f), 0.42f, new Color(0.45f, 0.47f, 0.5f));
            Lit("house_roof_clay", "RoofingTiles013A_Terracotta_Color.jpg", "RoofingTiles013A_1K-JPG_NormalGL.jpg", new Vector2(3.6f, 3.6f), 0.18f, Color.white);
            Lit("house_roof_charcoal", "RoofingTiles013A_1K-JPG_Color.jpg", "RoofingTiles013A_1K-JPG_NormalGL.jpg", new Vector2(3.6f, 3.6f), 0.22f, Color.white);
            var byName = new Dictionary<string, Material>
            {
                [RegionHouses.WallSlot] = Copy(brick, RegionHouses.WallSlot),
                [RegionHouses.RoofSlot] = Copy(metal, RegionHouses.RoofSlot),
                ["house_trim"] = Plain("house_trim", new Color(0.86f, 0.85f, 0.81f), 0.45f),
                ["house_glass"] = Plain("house_glass", new Color(0.035f, 0.042f, 0.05f), 0.92f),
                ["house_glass_blind"] = Plain("house_glass_blind", new Color(0.74f, 0.7f, 0.62f), 0.3f),
                ["house_door"] = Plain("house_door", new Color(0.33f, 0.19f, 0.1f), 0.35f),
                ["house_concrete"] = Lit("house_concrete", "Plaster001_1K-JPG_Color.jpg", "Plaster001_1K-JPG_NormalGL.jpg", new Vector2(2f, 2f), 0.08f, new Color(0.66f, 0.65f, 0.62f)),
            };
            AssetDatabase.SaveAssets();

            var importer = (ModelImporter)AssetImporter.GetAtPath(Fbx) ?? throw new InvalidOperationException(Fbx + " is not imported.");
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

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx) ?? throw new InvalidOperationException(Fbx);
            var lods = new Dictionary<string, Transform[]>();
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            {
                int at = t.name.LastIndexOf("_LOD", StringComparison.Ordinal);
                if (at < 0 || t.GetComponent<MeshRenderer>() == null) continue;
                string id = t.name.Substring(0, at);
                if (!lods.TryGetValue(id, out Transform[] pair)) lods[id] = pair = new Transform[2];
                pair[t.name[at + 4] - '0'] = t;
            }
            foreach (string stale in Directory.GetFiles(Out, "house_*.prefab"))
                AssetDatabase.DeleteAsset(stale.Replace('\\', '/'));
            int made = 0;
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
                        // FBX の子の回転（軸の変換）をそのまま持つ。床は y = 0
                        part.transform.localRotation = src.localRotation;
                        part.transform.localScale = src.localScale;
                        part.AddComponent<MeshFilter>().sharedMesh = src.GetComponent<MeshFilter>().sharedMesh;
                        var renderer = part.AddComponent<MeshRenderer>();
                        renderer.sharedMaterials = src.GetComponent<MeshRenderer>().sharedMaterials;
                        renderer.shadowCastingMode = ShadowCastingMode.On;
                        renderer.receiveShadows = true;
                        renderers[i] = renderer;
                    }
                    var group = root.AddComponent<LODGroup>();
                    group.fadeMode = LODFadeMode.CrossFade;
                    group.animateCrossFading = true;
                    group.SetLODs(new[] { new LOD(ScreenHeights[0], new[] { renderers[0] }), new LOD(ScreenHeights[1], new[] { renderers[1] }) });
                    group.RecalculateBounds();
                    Bounds b = renderers[0].bounds;
                    // 正方形の変種は軒の出（0.55 m）と妻側の出（0.35 m）の差で z が少し長いので、1 m を越える時だけ知らせる
                    if (b.size.z > b.size.x + 1f)
                        Debug.LogWarning("[RegionHouseAssets] " + entry.Key + " long side is on z (" + b.size + "); RegionHouses expects the ridge on x.");
                    PrefabUtility.SaveAsPrefabAsset(root, Out + entry.Key + ".prefab");
                    made++;
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[RegionHouseAssets] Rebuilt " + made + " house prefabs in " + Out);
        }

        /// <summary>バッチ: Unity.exe -batchmode -executeMethod Vastcore.RegionMap.Editor.RegionHouseAssets.RebuildFromCommandLine</summary>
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

        private static void ConfigureTextures()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Tex.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var ti = (TextureImporter)AssetImporter.GetAtPath(path);
                bool normal = path.Contains("_NormalGL");
                ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = !normal;
                ti.alphaSource = TextureImporterAlphaSource.None;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 4; // 斜めに見る屋根と壁
                ti.maxTextureSize = 1024;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.SaveAndReimport();
            }
        }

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

        private static Material Copy(Material source, string name)
        {
            Material material = Asset(name);
            material.CopyPropertiesFromMaterial(source);
            material.shaderKeywords = source.shaderKeywords;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Texture2D Load(string path) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? throw new InvalidOperationException(path + " is not imported.");
    }
}
