using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 葉束キット（scripts/blender/foliage_kit.py が Assets/Art/FoliageKits/*.json から作る木・低木・シダ）を、
    /// 散布の配置を変えずに描く。どのカタログの物をどのキットで描くかは Resources の foliage-kit.json が持つ。
    /// 既定で使う。起動引数 -foliageKit false で旧モデルに戻して比べられる。
    /// </summary>
    public static class RegionFoliageKit
    {
        public const string Folder = "RegionMap3D/FoliageKit/";
        internal const string ShaderName = "Vastcore/RegionFoliage";

        /// <summary>何本もの木を1個のモデルにした変種。キットでは1本ずつに分け、それぞれの地面に立てる。</summary>
        [Serializable]
        internal sealed class Clump
        {
            public string variant;
            public int count;
            public float lengthM;
            public float widthM;
        }

        [Serializable]
        internal sealed class Bind
        {
            public string catalogId;
            public string[] kits;
            /// <summary>置き換える物の配置の倍率に掛ける。</summary>
            public float scale = 1f;
            public Clump[] clumps;
        }

        [Serializable]
        internal sealed class Kit
        {
            public string id;
            public int variants;
            public float wind = 0.05f;
            public float translucency = 0.6f;
            /// <summary>LOD1 と LOD2 に替える距離（m）。層の距離の代わりに使う。</summary>
            public float lod1M = 45f;
            public float lod2M = 150f;
            /// <summary>樹皮の色の倍率（線形）。樹皮の絵は全種で1枚を共用する。</summary>
            public Color bark = Color.white;
        }

        [Serializable]
        internal sealed class Table
        {
            public Bind[] binds;
            public Kit[] kits;
        }

        private static readonly Dictionary<string, Material> s_materials = new Dictionary<string, Material>(StringComparer.Ordinal);
        private static Table s_table;

        internal static bool Enabled { get; set; } = Requested();

        internal static Table Load()
        {
            if (s_table != null) return s_table;
            var text = Resources.Load<TextAsset>(Folder + "foliage-kit");
            return s_table = text != null ? JsonUtility.FromJson<Table>(text.text) : new Table { binds = Array.Empty<Bind>(), kits = Array.Empty<Kit>() };
        }

        /// <summary>
        /// カタログの1変種を描くキットのモデル。対応が無ければ false。index は散布プールの中の番号で、種と変種を順に割り当てる。
        /// </summary>
        internal static bool TryResolve(string catalogId, int index, GameObject[] lods, out Kit kit, out float scale)
        {
            kit = null;
            scale = 1f;
            if (!Enabled) return false;
            Table table = Load();
            Bind bind = Array.Find(table.binds, b => b.catalogId == catalogId);
            if (bind == null || bind.kits == null || bind.kits.Length == 0) return false;
            string id = bind.kits[index % bind.kits.Length];
            Kit found = Array.Find(table.kits, k => k.id == id);
            if (found == null || found.variants < 1) return false;
            int variant = index / bind.kits.Length % found.variants;
            for (int level = 0; level < lods.Length; level++)
                lods[level] = Resources.Load<GameObject>($"{Folder}{id}/{id}__{variant}_lod{level}");
            if (lods[0] == null) return false;
            kit = found;
            scale = bind.scale > 0f ? bind.scale : 1f;
            return true;
        }

        internal static Clump ClumpFor(string catalogId, string variant)
        {
            if (!Enabled) return null;
            Bind bind = Array.Find(Load().binds, b => b.catalogId == catalogId);
            return bind?.clumps == null ? null : Array.Find(bind.clumps, c => c.variant == variant && c.count > 1);
        }

        /// <summary>群れの i 本目の位置（中心からの差 m）・向き・大きさ。同じ個体なら毎回同じになる。</summary>
        internal static void ClumpMember(Clump clump, uint hash, int i, out float along, out float across, out float yawDeg, out float scale)
        {
            float r = Mathf.Sqrt((i + 0.35f) / clump.count), a = i * 2.39996f + (hash & 1023) * 0.00614f;
            uint h = (hash + (uint)i * 2654435761u) * 2246822519u;
            h ^= h >> 13;
            float u = (h & 1023) / 1023f, v = (h >> 10 & 1023) / 1023f, w = (h >> 20 & 1023) / 1023f;
            along = (r * Mathf.Cos(a) + (u - 0.5f) * 0.22f) * clump.lengthM * 0.5f;
            across = (r * Mathf.Sin(a) + (v - 0.5f) * 0.22f) * clump.widthM * 0.5f;
            yawDeg = w * 360f;
            scale = Mathf.Lerp(0.62f, 1.12f, Mathf.Sqrt(u * v + 0.2f));
        }

        /// <summary>葉束か樹皮の材質。樹皮は prop と同じシェーダーの写しに、上下に繰り返せる絵を入れる。</summary>
        internal static Material MaterialFor(Kit kit, string sourceName, Color ground, Material prop)
        {
            bool leaf = sourceName != null && sourceName.IndexOf("_spray", StringComparison.Ordinal) >= 0;
            string key = (leaf ? "leaf " : "bark ") + kit.id + ColorUtility.ToHtmlStringRGB(ground);
            if (s_materials.TryGetValue(key, out Material material) && material != null) return material;
            if (!leaf)
            {
                if (prop == null) return null;
                material = new Material(prop) { name = "FoliageKitBark_" + kit.id, hideFlags = HideFlags.HideAndDontSave, enableInstancing = true };
                material.SetTexture("_BaseMap", Resources.Load<Texture2D>("RegionMap3D/Woodland/bark_brown_02_diff_1k"));
                material.SetTexture("_NormalMap", Resources.Load<Texture2D>("RegionMap3D/Woodland/bark_brown_02_nor_gl_1k"));
                material.SetTexture("_RoughnessMap", Resources.Load<Texture2D>("RegionMap3D/Woodland/bark_brown_02_rough_1k"));
                material.SetFloat("_UseRoughnessMap", 1f);
                material.SetVector("_BaseColor", kit.bark);
                return s_materials[key] = material;
            }
            Shader shader = Shader.Find(ShaderName);
            if (shader == null) shader = Resources.Load<Shader>("RegionMap3D/RegionFoliage");
            if (shader == null) return null;
            material = new Material(shader)
            {
                name = "FoliageKit_" + kit.id,
                hideFlags = HideFlags.HideAndDontSave,
                enableInstancing = true
            };
            material.SetTexture("_BaseMap", Resources.Load<Texture2D>($"{Folder}{kit.id}/{kit.id}_spray_rgba"));
            material.SetTexture("_SurfaceMap", Resources.Load<Texture2D>($"{Folder}{kit.id}/{kit.id}_spray_nao"));
            material.SetVector("_GroundColor", ground);
            material.SetFloat("_Wind", kit.wind);
            material.SetFloat("_Translucency", kit.translucency);
            s_materials[key] = material;
            return material;
        }

        private static bool Requested()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-foliageKit") return args[i + 1] != "false";
            return true;
        }
    }
}
