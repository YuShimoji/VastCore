using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// DS-011 の実アセットの読み出し口（Editor）。<c>Assets/Art/Models/&lt;ドメイン&gt;/&lt;カタログ ID&gt;/</c> の、Unity が
    /// GameObject として取り込めたモデル（FBX・OBJ・取り込み手段のある GLB など）を変種と LOD にまとめて返す。
    /// GameObject として読めないファイル（取り込み手段の無い .glb など）は数えないので、その Props はプレースホルダのまま描かれる。
    /// </summary>
    [InitializeOnLoad]
    public sealed class RegionPropAssetDatabase : IRegionPropAssetSource
    {
        static RegionPropAssetDatabase()
        {
            RegionPropAssets.Source = new RegionPropAssetDatabase();
        }

        private readonly Dictionary<string, IReadOnlyList<RegionPropModel>> cache = new Dictionary<string, IReadOnlyList<RegionPropModel>>(StringComparer.Ordinal);

        public IReadOnlyList<RegionPropModel> Models(string domain, string catalogId)
        {
            string folder = RegionPropAssets.ModelsRoot + "/" + domain + "/" + catalogId;
            if (cache.TryGetValue(folder, out IReadOnlyList<RegionPropModel> hit) && AllAlive(hit)) return hit;
            var models = new List<RegionPropModel>();
            if (AssetDatabase.IsValidFolder(folder))
            {
                var loadable = new List<string>();
                foreach (string file in Directory.GetFiles(folder))
                {
                    if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = file.Replace('\\', '/');
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) loadable.Add(path);
                }
                foreach (RegionPropModelFiles files in RegionPropAssets.GroupModelFiles(loadable))
                {
                    models.Add(new RegionPropModel
                    {
                        Variant = files.Variant,
                        Lod0 = AssetDatabase.LoadAssetAtPath<GameObject>(files.Lod0),
                        Lod1 = files.Lod1.Length > 0 ? AssetDatabase.LoadAssetAtPath<GameObject>(files.Lod1) : null,
                        Lod2 = files.Lod2.Length > 0 ? AssetDatabase.LoadAssetAtPath<GameObject>(files.Lod2) : null
                    });
                }
            }
            cache[folder] = models;
            return models;
        }

        public Texture2D Texture(string assetPath)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static bool AllAlive(IReadOnlyList<RegionPropModel> models)
        {
            foreach (RegionPropModel model in models)
                if (model.Lod0 == null) return false;
            return true;
        }

        [MenuItem("Vastcore/Region Map/Rebuild DS-011 Runtime Prop Registry")]
        public static RegionPropAssetRegistry RebuildRuntimeRegistry()
        {
            var catalogs = new List<RegionPropAssetRegistry.CatalogEntry>();
            if (AssetDatabase.IsValidFolder(RegionPropAssets.ModelsRoot))
            {
                string[] domainDirs = Directory.GetDirectories(RegionPropAssets.ModelsRoot);
                Array.Sort(domainDirs, StringComparer.OrdinalIgnoreCase);
                foreach (string domainDir in domainDirs)
                {
                    string domain = Path.GetFileName(domainDir).ToUpperInvariant();
                    string[] catalogDirs = Directory.GetDirectories(domainDir);
                    Array.Sort(catalogDirs, StringComparer.OrdinalIgnoreCase);
                    foreach (string catalogDir in catalogDirs)
                    {
                        string catalogId = Path.GetFileName(catalogDir);
                        var loadable = new List<string>();
                        foreach (string file in Directory.GetFiles(catalogDir))
                        {
                            if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                            string path = file.Replace('\\', '/');
                            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) loadable.Add(path);
                        }
                        List<RegionPropModelFiles> grouped = RegionPropAssets.GroupModelFiles(loadable);
                        if (grouped.Count == 0) continue;

                        var entry = new RegionPropAssetRegistry.CatalogEntry
                        {
                            Domain = domain,
                            CatalogId = catalogId
                        };
                        foreach (RegionPropModelFiles files in grouped)
                        {
                            GameObject lod0 = AssetDatabase.LoadAssetAtPath<GameObject>(files.Lod0);
                            if (lod0 == null) continue;
                            GameObject lod1 = files.Lod1.Length > 0 ? AssetDatabase.LoadAssetAtPath<GameObject>(files.Lod1) : null;
                            entry.Variants.Add(new RegionPropAssetRegistry.VariantEntry
                            {
                                Variant = files.Variant,
                                Lod0 = lod0,
                                Lod1 = lod1,
                                Lod2 = files.Lod2.Length > 0 ? AssetDatabase.LoadAssetAtPath<GameObject>(files.Lod2) : null
                            });
                        }
                        if (entry.Variants.Count > 0) catalogs.Add(entry);
                    }
                }
            }

            var textures = new List<RegionPropAssetRegistry.TextureEntry>();
            foreach (string texPath in RegionPropAssets.AllSharedTexturePaths())
            {
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if (tex != null)
                {
                    textures.Add(new RegionPropAssetRegistry.TextureEntry
                    {
                        AssetPath = texPath,
                        Texture = tex
                    });
                }
            }

            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
                AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder("Assets/Resources/RegionMap3D"))
                AssetDatabase.CreateFolder("Assets/Resources", "RegionMap3D");

            RegionPropAssetRegistry registry = AssetDatabase.LoadAssetAtPath<RegionPropAssetRegistry>(RegionPropAssetRegistry.AssetPath);
            if (registry == null)
            {
                registry = ScriptableObject.CreateInstance<RegionPropAssetRegistry>();
                AssetDatabase.CreateAsset(registry, RegionPropAssetRegistry.AssetPath);
            }

            string catalogPath = RegionPropCatalog.FindDefaultCatalogPath(Path.GetDirectoryName(Application.dataPath));
            if (catalogPath == null)
                throw new FileNotFoundException("The DS-011 placement catalog is missing.", RegionPropCatalog.DefaultRelativePath);
            string placementJson = File.ReadAllText(catalogPath);
            RegionPropCatalog placement = RegionPropCatalog.Parse(placementJson);
            var unregistered = new List<string>();
            foreach (RegionPropAssetRegistry.CatalogEntry entry in catalogs)
                if (!placement.TryGetProp(entry.CatalogId, out _)) unregistered.Add(entry.Domain + "/" + entry.CatalogId);
            if (unregistered.Count > 0)
                Debug.LogWarning("[DS-011] Model folders missing from " + RegionPropCatalog.DefaultRelativePath +
                    " (in-game placement and ecology pools skip them): " + string.Join(", ", unregistered));
            registry.PlacementCatalogJson = placementJson;
            registry.Catalogs = catalogs;
            registry.Textures = textures;
            registry.InvalidateCache();
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssets();
            Debug.Log($"[DS-011] Rebuilt runtime prop registry: {catalogs.Count} catalogs, {textures.Count} textures -> {RegionPropAssetRegistry.AssetPath}");
            return registry;
        }

        public static void RebuildRuntimeRegistryFromCommandLine()
        {
            RebuildRuntimeRegistry();
        }
    }

    /// <summary>Player ビルド前に DS-011 実行時レジストリを最新化するビルドフック。</summary>
    public sealed class RegionPropRegistryBuildHook : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            RegionPropAssetDatabase.RebuildRuntimeRegistry();
        }
    }

    /// <summary>
    /// <c>Assets/Art/Models/</c> のモデルを初めて取り込む時の既定。カメラ・光・動き・当たり判定を取り込まず、接線を計算し（法線の画像のため）、
    /// 材質は名前だけを使う（RegionPropView が名前から共有の材質へ読み替える）。既にあるモデルの設定は変えない。
    /// </summary>
    public sealed class RegionPropModelImport : AssetPostprocessor
    {
        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(RegionPropAssets.ModelsRoot + "/", StringComparison.Ordinal)) return;
            var importer = (ModelImporter)assetImporter;
            if (!importer.importSettingsMissing) return;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.addCollider = false;
            // 地形へ部品ごとに接地する瓦礫だけは、配置時に底面の頂点を読む。
            importer.isReadable = assetPath == RegionPropAssets.ModelsRoot + "/RUB/rub_stone_rubble_pile/directional_cone.fbx";
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.useFileScale = true;
        }
    }
}
