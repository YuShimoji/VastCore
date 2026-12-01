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
    /// 段9-2 の方向2の中層棟（2〜8 階・平屋根・化粧煉瓦の板状の集合住宅）の基準部品（LOD0 / LOD1 の FBX）を、
    /// URP の材質と変種ごとの LODGroup 付きプレハブにして Resources へ置く。
    /// 実行時は <see cref="RegionMidrise"/> が読み、棟ごとに壁・屋上・腰壁の材質を差し替える。
    /// 戸建ての材質（窓・ドア・縁・コンクリート）は RegionHouseAssets が作る Houses/Materials を使う。
    /// </summary>
    public static class RegionMidriseAssets
    {
        private const string Art = "Assets/Art/Houses/Midrise/";
        private const string Lod0 = Art + "midrise_kit_LOD0.fbx";
        private const string Lod1 = Art + "midrise_kit_LOD1.fbx";
        private const string Tex = "Assets/Art/Houses/Textures/";
        private const string Out = "Assets/Resources/" + RegionMidrise.ResourceFolder + "/";
        private const string Mats = Out + "Materials/";
        private const string HouseMats = "Assets/Resources/RegionMap3D/Houses/Materials/";

        // LOD0 を切る距離（ゲームのカメラから）。長さ 40〜154 m の棟が、約 150 m まで詳細を保ち、その先で簡略に替わる。
        // LODGroup の画面の高さの割合 h は「部品の最大寸法 size が、距離 d で画面の高さに占める割合 × lodBias」。
        //   h = size × lodBias / (2 × tan(FOV / 2) × d)   （d = LOD0 を切る距離）
        // 戸建て（約 15 m）の固定値 0.12 では、長さ 154 m の棟の LOD0 が約 2.2 km まで残る。
        private const float Lod0EndMetres = 150f;
        private const float ProjectLodBias = 2f; // ProjectSettings の品質 PC の lodBias
        private const float GameFovDegrees = 60f;
        // LODGroup は画面の高さの割合を 1 までしか持てない。長さ 110 m 以上の棟は h が 1 を越えるので、
        // 上限（0.95）に切り、LODGroup の size（最大寸法）を同じ比で小さくして、切る距離を 150 m に保つ。
        private const float MaxScreenHeight = 0.95f;
        // LOD1 は戸建てと同じく近景のチャンクの外まで（事実上、切らない）
        private const float Lod1ScreenHeight = 0.002f;

        [MenuItem("Vastcore/Region Map/Stage 9 Base Parts/Rebuild Midrise (Direction 2)")]
        public static void Rebuild()
        {
            Directory.CreateDirectory(Mats);
            Material brick = Lit("midrise_wall", "Bricks105_1K-JPG_Color.jpg", "Bricks105_1K-JPG_NormalGL.jpg", new Vector2(2.4f, 1.2f), 0.12f, Color.white);
            // 平屋根の屋上と笠木：灰のコンクリート・防水膜。実行時に地図の屋根の色へ寄せる
            Material roof = Lit("midrise_roof", "Plaster001_1K-JPG_Color.jpg", "Plaster001_1K-JPG_NormalGL.jpg", new Vector2(2f, 2f), 0.06f, new Color(0.7f, 0.7f, 0.69f));
            Material infill = Plain("midrise_infill", new Color(0.46f, 0.53f, 0.59f), 0.3f);
            var byName = new Dictionary<string, Material>
            {
                [RegionMidrise.WallSlot] = brick,
                [RegionMidrise.RoofSlot] = roof,
                [RegionMidrise.InfillSlot] = infill,
                ["house_trim"] = House("house_trim"),
                ["house_glass"] = House("house_glass"),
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
                    if (b.size.z > b.size.x + 1f)
                        Debug.LogWarning("[RegionMidriseAssets] " + entry.Key + " long side is on z (" + b.size + "); RegionMidrise expects the long side on x.");
                    string path = Out + entry.Key + ".prefab";
                    GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
                    LODGroup back = saved.GetComponent<LODGroup>();
                    float end0 = back.size * ProjectLodBias / (back.GetLODs()[0].screenRelativeTransitionHeight * 2f * Mathf.Tan(GameFovDegrees * 0.5f * Mathf.Deg2Rad));
                    Debug.Log("[RegionMidriseAssets] " + entry.Key + " size " + size.ToString("F1") + " m, LOD0 threshold " + h0.ToString("F3")
                        + " (stored " + back.GetLODs()[0].screenRelativeTransitionHeight.ToString("F3") + ", group size " + back.size.ToString("F1")
                        + "), LOD0 ends at " + end0.ToString("F0") + " m, bounds " + b.size);
                    produced.Add(path);
                    made++;
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
            // 今の FBX から作られなくなったプレハブだけを消す
            foreach (string existing in Directory.GetFiles(Out, "midrise_*.prefab"))
            {
                string assetPath = existing.Replace('\\', '/');
                if (!produced.Contains(assetPath)) AssetDatabase.DeleteAsset(assetPath);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[RegionMidriseAssets] Rebuilt " + made + " midrise prefabs in " + Out + " (triangles total LOD0 " + lod0Triangles + ", LOD1 " + lod1Triangles + ")");
        }

        /// <summary>バッチ: Unity.exe -batchmode -executeMethod Vastcore.RegionMap.Editor.RegionMidriseAssets.RebuildFromCommandLine</summary>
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
