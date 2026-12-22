using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 実行時（Player ビルドを含む）に DS-011 実アセット（FBX・共有テクスチャ）を提供するレジストリ。
    /// Editor の <c>RegionPropAssetDatabase.RebuildRuntimeRegistry</c> で <c>Resources</c> へ焼き込む。
    /// </summary>
    public sealed class RegionPropAssetRegistry : ScriptableObject, IRegionPropAssetSource
    {
        public const string ResourcePath = "RegionMap3D/RegionPropAssetRegistry";
        public const string AssetPath = "Assets/Resources/RegionMap3D/RegionPropAssetRegistry.asset";

        [Serializable]
        public sealed class VariantEntry
        {
            public string Variant = "";
            public GameObject Lod0;
            public GameObject Lod1;
            public GameObject Lod2;
        }

        [Serializable]
        public sealed class CatalogEntry
        {
            public string Domain = "";
            public string CatalogId = "";
            public List<VariantEntry> Variants = new List<VariantEntry>();
        }

        [Serializable]
        public sealed class TextureEntry
        {
            public string AssetPath = "";
            public Texture2D Texture;
        }

        public List<CatalogEntry> Catalogs = new List<CatalogEntry>();
        public List<TextureEntry> Textures = new List<TextureEntry>();
        [HideInInspector] public string PlacementCatalogJson;

        [NonSerialized]
        private Dictionary<string, IReadOnlyList<RegionPropModel>> modelCache;

        [NonSerialized]
        private Dictionary<string, Texture2D> textureCache;
        [NonSerialized] private RegionPropCatalog placementCatalog;

        internal RegionPropCatalog PlacementCatalog
        {
            get
            {
                if (placementCatalog == null && !string.IsNullOrEmpty(PlacementCatalogJson))
                    placementCatalog = RegionPropCatalog.Parse(PlacementCatalogJson);
                return placementCatalog;
            }
        }

        public void InvalidateCache()
        {
            modelCache = null;
            textureCache = null;
            placementCatalog = null;
        }

        public IReadOnlyList<RegionPropModel> Models(string domain, string catalogId)
        {
            EnsureModelCache();
            string key = CatalogKey(domain, catalogId);
            return modelCache.TryGetValue(key, out IReadOnlyList<RegionPropModel> list)
                ? list
                : Array.Empty<RegionPropModel>();
        }

        public Texture2D Texture(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            EnsureTextureCache();
            string normalized = NormalizePath(assetPath);
            return textureCache.TryGetValue(normalized, out Texture2D tex) ? tex : null;
        }

        public static RegionPropAssetRegistry LoadFromResources()
        {
            return Resources.Load<RegionPropAssetRegistry>(ResourcePath);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterRuntimeSource()
        {
            if (RegionPropAssets.Source != null) return;
            RegionPropAssetRegistry loaded = LoadFromResources();
            if (loaded != null) RegionPropAssets.Source = loaded;
        }

        private void EnsureModelCache()
        {
            if (modelCache != null) return;
            modelCache = new Dictionary<string, IReadOnlyList<RegionPropModel>>(StringComparer.OrdinalIgnoreCase);
            if (Catalogs == null) return;
            for (int i = 0; i < Catalogs.Count; i++)
            {
                CatalogEntry entry = Catalogs[i];
                if (entry == null || string.IsNullOrEmpty(entry.CatalogId)) continue;
                var list = new List<RegionPropModel>();
                if (entry.Variants != null)
                {
                    for (int j = 0; j < entry.Variants.Count; j++)
                    {
                        VariantEntry v = entry.Variants[j];
                        if (v == null || v.Lod0 == null) continue;
                        list.Add(new RegionPropModel
                        {
                            Variant = v.Variant ?? "",
                            Lod0 = v.Lod0,
                            Lod1 = v.Lod1,
                            Lod2 = v.Lod2
                        });
                    }
                }
                modelCache[CatalogKey(entry.Domain, entry.CatalogId)] = list;
            }
        }

        private void EnsureTextureCache()
        {
            if (textureCache != null) return;
            textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            if (Textures == null) return;
            for (int i = 0; i < Textures.Count; i++)
            {
                TextureEntry entry = Textures[i];
                if (entry == null || string.IsNullOrEmpty(entry.AssetPath) || entry.Texture == null) continue;
                textureCache[NormalizePath(entry.AssetPath)] = entry.Texture;
            }
        }

        private static string CatalogKey(string domain, string catalogId)
        {
            return (domain ?? "").Trim() + "/" + (catalogId ?? "").Trim();
        }

        private static string NormalizePath(string assetPath)
        {
            return (assetPath ?? "").Replace('\\', '/').Trim();
        }
    }
}
