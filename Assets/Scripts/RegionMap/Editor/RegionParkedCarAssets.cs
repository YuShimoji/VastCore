using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    internal static class RegionParkedCarAssets
    {
        private const string Model = "parked_hatchback";
        private const string Models = "Assets/Art/Models/SET/set_parked_hatchback/";
        private const string Textures = "Assets/Art/Textures/SET/parked_hatchback/";
        private const string Prefabs = "Assets/Resources/RegionMap3D/ParkedCars/";

        [MenuItem("Vastcore/Region Map/Rebuild Parked Hatchback")]
        private static void Rebuild()
        {
            Directory.CreateDirectory(Prefabs);
            AssetDatabase.Refresh();
            Material material = CreateMaterial();
            var root = new GameObject(Model);
            try
            {
                var lods = new LOD[3];
                float[] heights = { 0.60f, 0.28f, 0.105f };
                for (int i = 0; i < lods.Length; i++)
                {
                    string path = Models + Model + $"_lod{i}.fbx";
                    var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                    if (!importer) throw new InvalidDataException(path);
                    if (!importer.bakeAxisConversion || importer.materialImportMode != ModelImporterMaterialImportMode.None)
                    {
                        importer.bakeAxisConversion = true;
                        importer.materialImportMode = ModelImporterMaterialImportMode.None;
                        importer.SaveAndReimport();
                    }
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    Mesh mesh = asset ? asset.GetComponentInChildren<MeshFilter>()?.sharedMesh : null;
                    if (!mesh || mesh.subMeshCount != 1) throw new InvalidDataException(path);
                    Vector3 size = mesh.bounds.size;
                    if (Mathf.Abs(size.x - 2.03f) > 0.05f || Mathf.Abs(size.y - 1.47f) > 0.05f ||
                        Mathf.Abs(size.z - 4.10f) > 0.05f || Mathf.Abs(mesh.bounds.min.y) > 0.02f)
                        throw new InvalidDataException($"{path}: unexpected dimensions {size:F3} or ground {mesh.bounds.min.y:F3}");

                    var child = new GameObject($"LOD{i}");
                    child.transform.SetParent(root.transform, false);
                    child.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = child.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = i < 2 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    lods[i] = new LOD(heights[i], new Renderer[] { renderer });
                    Debug.Log($"[ParkedCars] LOD{i}: {mesh.GetIndexCount(0) / 3} triangles, {size:F3} m, ground {mesh.bounds.min.y:F3} m");
                }
                var group = root.AddComponent<LODGroup>();
                group.SetLODs(lods);
                group.RecalculateBounds();
                var body = root.AddComponent<BoxCollider>();
                body.center = new Vector3(0f, 0.52f, 0f);
                body.size = new Vector3(1.79f, 0.82f, 4.04f);
                var cabin = root.AddComponent<BoxCollider>();
                cabin.center = new Vector3(0f, 1.10f, -0.42f);
                cabin.size = new Vector3(1.41f, 0.69f, 2.10f);
                if (!PrefabUtility.SaveAsPrefabAsset(root, Prefabs + Model + ".prefab"))
                    throw new IOException("Unable to save the parked hatchback prefab");
                AssetDatabase.SaveAssets();
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static Material CreateMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var color = AssetDatabase.LoadAssetAtPath<Texture2D>(Textures + Model + "_Color.png");
            var metallic = AssetDatabase.LoadAssetAtPath<Texture2D>(Textures + Model + "_Metallic.png");
            if (!shader || !color || !metallic) throw new InvalidDataException("Missing hatchback shader or material textures");
            string path = Prefabs + Model + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetTexture("_BaseMap", color);
            material.SetTexture("_MetallicGlossMap", metallic);
            material.SetFloat("_Smoothness", 1f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        public static void BuildReviewPlayerFromCommandLine()
        {
            try
            {
                Rebuild();
                RegionTerrainViewMenu.UseBuildQuality();
                RegionFootpathBuild.BuildWindowsPlayer("artifacts/region-map/parked-car", BuildOptions.Development);
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
