using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 段9-2 の基準部品（写実の街路樹、Poly Haven CC0 の jacaranda_tree を Blender で LOD0〜2 にしたもの）を、
    /// URP の材質と LODGroup 付きのプレハブにして Resources へ置く。実行時は <see cref="RegionStreetTrees"/> が読む。
    /// </summary>
    public static class RegionStreetTreeAssets
    {
        private const string Art = "Assets/Art/StreetTrees/Jacaranda/";
        private const string Fbx = Art + "street_tree_jacaranda.fbx";
        private const string Materials = Art + "Materials/";
        private const string PrefabPath = "Assets/Resources/" + RegionStreetTrees.ResourcePath + ".prefab";

        // 高さ 11 m の木が画面の高さに占める割合（LOD0 は約 25 m まで、LOD1 は約 150 m まで、LOD2 は約 800 m まで）
        private static readonly float[] ScreenHeights = { 0.35f, 0.06f, 0.012f };

        // 板の絵（Blender で無照明に焼いたもの）は元の葉の色の約 0.7 倍なので、近景の葉の色落としと揃える
        private static readonly Color CardTint = new Color(0.95f, 0.97f, 0.9f);

        // 葉を切るアルファの値。板（LOD1・2）は焼いた葉の縁が半透明なので低めにし、上空から見て樹冠が透けないようにする
        // （2026-11-30、3地点の比較で中景の木が想定図の約半分の面積だった）
        private const float LeafCutoff = 0.45f;
        private const float CardCutoff = 0.35f;

        [MenuItem("Vastcore/Region Map/Stage 9 Base Parts/Rebuild Street Tree (Jacaranda)")]
        public static void Rebuild()
        {
            ConfigureTextures();
            Material bark = Lit("street_tree_bark", "jacaranda_tree_trunk_diff_1k.jpg", "jacaranda_tree_trunk_nor_gl_1k.jpg", false);
            Material branch = Lit("street_tree_branch", "jacaranda_tree_branches_diff_1k.jpg", null, false);
            Material leaves = Lit("street_tree_leaves", "jacaranda_tree_leaves_rgba_1k.png", null, true, new Color(0.74f, 0.77f, 0.68f));
            Material cards1 = Lit("street_tree_cards_lod1", "street_tree_jacaranda_LOD1_leafcards.png", null, true, CardTint);
            Material cards2 = Lit("street_tree_cards_lod2", "street_tree_jacaranda_LOD2_leafcards.png", null, true, CardTint);

            var importer = (ModelImporter)AssetImporter.GetAtPath(Fbx) ?? throw new InvalidOperationException(Fbx + " is not imported.");
            importer.globalScale = 1f;
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.isReadable = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.importNormals = ModelImporterNormals.Import; // 葉は樹冠の外向きの法線（Blender で設定）
            Remap(importer, "bark", bark);
            Remap(importer, "branch", branch);
            Remap(importer, "leaf_src", leaves);
            Remap(importer, "street_tree_jacaranda_LOD1_leafcards", cards1);
            Remap(importer, "street_tree_jacaranda_LOD2_leafcards", cards2);
            importer.SaveAndReimport();

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx) ?? throw new InvalidOperationException(Fbx);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(model);
            try
            {
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                root.name = "StreetTreeJacaranda";
                var lods = new LOD[3];
                for (int i = 0; i < 3; i++)
                {
                    Transform part = Find(root.transform, "_LOD" + i) ?? throw new InvalidOperationException("LOD" + i + " missing in " + Fbx);
                    var renderer = part.GetComponent<MeshRenderer>();
                    renderer.shadowCastingMode = i == 2 ? ShadowCastingMode.Off : ShadowCastingMode.On;
                    renderer.receiveShadows = true;
                    lods[i] = new LOD(ScreenHeights[i], new Renderer[] { renderer });
                }
                LODGroup group = root.GetComponent<LODGroup>() ?? root.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.CrossFade;
                group.animateCrossFading = true;
                group.SetLODs(lods);
                group.RecalculateBounds();
                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[RegionStreetTreeAssets] Rebuilt " + PrefabPath);
        }

        /// <summary>バッチ: Unity.exe -batchmode -executeMethod Vastcore.RegionMap.Editor.RegionStreetTreeAssets.RebuildFromCommandLine</summary>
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
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Art.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var ti = (TextureImporter)AssetImporter.GetAtPath(path);
                bool normal = path.Contains("_nor_gl");
                bool alpha = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = !normal;
                ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                ti.alphaIsTransparency = alpha;
                ti.mipmapEnabled = true;
                ti.mipMapsPreserveCoverage = alpha; // 遠くで葉が痩せないように
                ti.alphaTestReferenceValue = path.Contains("_leafcards") ? CardCutoff : LeafCutoff;
                ti.maxTextureSize = 1024;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
            }
        }

        private static Material Lit(string name, string colour, string normal, bool cutout, Color? tint = null)
        {
            Directory.CreateDirectory(Materials);
            string path = Materials + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? throw new InvalidOperationException("URP Lit");
            if (material == null)
            {
                material = new Material(lit);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = lit;
            material.enableInstancing = true;
            material.SetTexture("_BaseMap", Load(Art + colour));
            // 葉は日向で白く飛ばないように、色を少し落とし、鏡面と環境の映り込みを切る（板が斜めのとき Fresnel で白く光った）
            material.SetColor("_BaseColor", tint ?? Color.white);
            material.SetFloat("_Smoothness", cutout ? 0.04f : 0.12f);
            material.SetFloat("_SpecularHighlights", cutout ? 0f : 1f);
            material.SetFloat("_EnvironmentReflections", cutout ? 0f : 1f);
            SetKeyword(material, "_SPECULARHIGHLIGHTS_OFF", cutout);
            SetKeyword(material, "_ENVIRONMENTREFLECTIONS_OFF", cutout);
            if (normal != null)
            {
                material.SetTexture("_BumpMap", Load(Art + normal));
                material.EnableKeyword("_NORMALMAP");
            }
            if (cutout)
            {
                material.SetFloat("_Cull", (float)CullMode.Off);
                material.SetFloat("_AlphaClip", 1f);
                material.SetFloat("_Cutoff", colour.Contains("_leafcards") ? CardCutoff : LeafCutoff);
                material.EnableKeyword("_ALPHATEST_ON");
                material.SetOverrideTag("RenderType", "TransparentCutout");
                material.renderQueue = (int)RenderQueue.AlphaTest;
                material.doubleSidedGI = true;
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void SetKeyword(Material material, string keyword, bool on)
        {
            if (on) material.EnableKeyword(keyword);
            else material.DisableKeyword(keyword);
        }

        private static void Remap(ModelImporter importer, string sourceName, Material material) =>
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), sourceName), material);

        private static Texture2D Load(string path) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? throw new InvalidOperationException(path + " is not imported.");

        private static Transform Find(Transform root, string suffix)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t != root && t.name.EndsWith(suffix, StringComparison.Ordinal)) return t;
            return null;
        }
    }
}
