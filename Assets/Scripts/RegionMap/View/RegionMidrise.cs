using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 段9-2 の方向2（豪州の地方都市）の中層棟（2〜8 階・平屋根・化粧煉瓦の板状の集合住宅）の基準部品を、近景の街の建物として立てる。
    /// 部品は Blender の中層棟の寸法の段の変種（階数 2〜8 × 奥行き × 長さ。70 個）で、Editor の RegionMidriseAssets が
    /// Resources/RegionMap3D/Midrise/ へプレハブにする。地図の板（RegionDevelopmentSiteRendering.Midrise）の箱に
    /// 階数が同じで最も近い変種を選び、長さと奥行きだけを地図に合わせて縮尺する（高さは縮尺しない）。
    /// 外壁の煉瓦の色・屋上の色・バルコニーの腰壁の色は棟ごとに差し替える。
    /// </summary>
    public static class RegionMidrise
    {
        public const string ResourceFolder = "RegionMap3D/Midrise";
        public const string WallSlot = "house_wall";
        public const string RoofSlot = "house_roof";
        public const string InfillSlot = "house_glass_blind";

        public readonly struct Placement
        {
            public readonly Vector3 Root;
            public readonly float Yaw, Width, Depth;
            public readonly int Storeys;
            public readonly Color32 Roof;
            public readonly uint Key;
            /// <summary>目抜き通りの店（RegionShops が立てる）。Width は間口、Depth は奥行き、Yaw は部品の正面（+Z）を通りへ向ける。</summary>
            public readonly bool Shop;

            public Placement(Vector3 root, float yaw, float width, float depth, int storeys, Color32 roof, uint key, bool shop = false)
            {
                Root = root;
                Yaw = yaw;
                Width = width;
                Depth = depth;
                Storeys = storeys;
                Roof = roof;
                Key = key;
                Shop = shop;
            }
        }

        private sealed class Variant
        {
            public GameObject Prefab;
            public int Storeys;
            public float Width, Depth;
        }

        private static readonly List<Variant> s_variants = new List<Variant>();
        private static Material s_wall, s_roof, s_infill;
        private static readonly Dictionary<int, Material> s_tinted = new Dictionary<int, Material>();

        /// <summary>部品が読めたか。読めた時だけ Core が近景の中層棟（2 階から読めた変種の最高階まで）を箱から外す。</summary>
        public static bool Ready => s_variants.Count > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
        {
            s_variants.Clear();
            s_tinted.Clear();
            foreach (GameObject prefab in Resources.LoadAll<GameObject>(ResourceFolder))
            {
                // 名前は midrise_<階>s_<奥行き×10>x<長さ×10>
                string[] parts = prefab.name.Split('_');
                if (parts.Length != 3 || !parts[0].Equals("midrise", StringComparison.Ordinal)) continue;
                string[] size = parts[2].Split('x');
                if (size.Length != 2 || !int.TryParse(size[0], out int depth) || !int.TryParse(size[1], out int width)) continue;
                if (parts[1].Length < 2 || parts[1][parts[1].Length - 1] != 's' || !int.TryParse(parts[1].Substring(0, parts[1].Length - 1), out int storeys)) continue;
                s_variants.Add(new Variant { Prefab = prefab, Storeys = storeys, Width = width / 10f, Depth = depth / 10f });
            }
            s_wall = Resources.Load<Material>(ResourceFolder + "/Materials/midrise_wall");
            s_roof = Resources.Load<Material>(ResourceFolder + "/Materials/midrise_roof");
            s_infill = Resources.Load<Material>(ResourceFolder + "/Materials/midrise_infill");
            if (s_wall == null || s_roof == null || s_infill == null) s_variants.Clear();
            int maxStoreys = 0;
            foreach (Variant v in s_variants) maxStoreys = Math.Max(maxStoreys, v.Storeys);
            RegionTownSolids.MidriseMaxStoreys = maxStoreys;
            RegionTownSolids.SeparateMidrise = Ready;
        }

        /// <summary>Core の中層棟（東・南の m）を、チャンクの左上を原点にした Unity の置き場所へ。ワーカーのスレッドで呼んでよい。</summary>
        internal static List<Placement> Build(RegionTownHouse[] blocks, double minEastM, double minSouthM)
        {
            if (blocks == null || blocks.Length == 0) return null;
            var list = new List<Placement>(blocks.Length);
            foreach (RegionTownHouse h in blocks)
            {
                if (h.Shop)
                {
                    list.Add(RegionShops.Place(h, minEastM, minSouthM));
                    continue;
                }
                var root = new Vector3((float)(h.X - minEastM), h.Floor, -(float)(h.Y - minSouthM));
                // U（東・南の (Cos, Sin)）は Unity で (Cos, 0, -Sin)。Y 軸まわりの角度 yaw で +X をそこへ向ける
                float yaw = Mathf.Atan2(h.Sin, h.Cos) * Mathf.Rad2Deg;
                uint key = unchecked((uint)Mathf.FloorToInt(h.X * 3.1f) * 73856093u ^ (uint)Mathf.FloorToInt(h.Y * 2.7f) * 19349663u);
                // バルコニーの面（部品の -Z）は地図からは決まらないので、棟ごとに半分を反対向きにする
                if (RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 6173u) < 0.5f) yaw += 180f;
                int storeys = Mathf.RoundToInt((h.Height - 1.2f) / 3f);
                list.Add(new Placement(root, yaw, h.HalfU * 2f, h.HalfV * 2f, storeys, new Color32(h.R, h.G, h.B, 255), key));
            }
            return list;
        }

        /// <summary>中層棟を立てる予約をする（近い棟から、街路樹と同じフレームあたりの時間の上限の内で）。</summary>
        internal static void Attach(Transform parent, List<Placement> placements)
        {
            if ((!Ready && !RegionShops.Ready) || placements == null || placements.Count == 0) return;
            var holder = new GameObject("Midrise");
            holder.transform.SetParent(parent, false);
            holder.AddComponent<Spawner>().Pending = new List<Placement>(placements);
            var footprints = holder.AddComponent<RegionObstacleFootprints>();
            foreach (Placement p in placements)
                footprints.Add(p.Root, Quaternion.Euler(0f, p.Yaw, 0f), p.Width, p.Depth);
        }

        private static Variant Pick(in Placement p)
        {
            Variant best = null;
            float bestCost = float.MaxValue;
            foreach (Variant v in s_variants)
            {
                if (v.Storeys != p.Storeys) continue;
                float cost = Mathf.Abs(Mathf.Log(p.Width / v.Width)) + Mathf.Abs(Mathf.Log(p.Depth / v.Depth));
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = v;
                }
            }
            return best;
        }

        private static void Spawn(Transform parent, in Placement p)
        {
            if (p.Shop)
            {
                RegionShops.Spawn(parent, p);
                return;
            }
            Variant v = Pick(p);
            if (v == null) return;
            GameObject block = Object.Instantiate(v.Prefab, parent, false);
            block.hideFlags = HideFlags.DontSave;
            block.transform.localPosition = p.Root;
            block.transform.localRotation = Quaternion.Euler(0f, p.Yaw, 0f);
            // 縮尺は長さと奥行きだけ。階の高さ（3 m）は変えない
            block.transform.localScale = new Vector3(p.Width / v.Width, 1f, p.Depth / v.Depth);
            Material wall = WallFor(p.Key), roof = RoofFor(p.Roof), infill = InfillFor(p.Key);
            foreach (MeshRenderer renderer in block.GetComponentsInChildren<MeshRenderer>())
            {
                Material[] mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == s_wall) mats[i] = wall;
                    else if (mats[i] == s_roof) mats[i] = roof;
                    else if (mats[i] == s_infill) mats[i] = infill;
                }
                renderer.sharedMaterials = mats;
            }
            float height = p.Storeys * 3f + 1.2f;
            BoxCollider col = block.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, height * 0.5f, 0f);
            col.size = new Vector3(v.Width * 0.97f, height, v.Depth * 0.97f);
        }

        // 外壁の化粧煉瓦（豪州の中層集合住宅の写真から）：淡いクリーム・サーモン・赤・赤茶・濃い茶。
        // 材質の画像の平均は (185, 148, 107)。色は表示の値（0〜255）の目標を平均で割った倍率にする
        private static readonly Color[] BrickTints =
        {
            Tint(214f, 190f, 148f), // クリーム・黄土
            Tint(190f, 125f, 100f), // サーモン
            Tint(165f, 80f, 62f),   // 赤
            Tint(130f, 72f, 52f),   // 赤茶
            Tint(82f, 56f, 44f),    // 濃い茶
        };
        // 棟ごとの選ばれ方（BrickTints の順の累積）：クリーム 2 割、サーモン 1.5 割、赤 2 割、赤茶 3 割、濃い茶 1.5 割
        private static readonly float[] BrickCumulative = { 0.2f, 0.35f, 0.55f, 0.85f, 1f };

        // バルコニーの腰壁・盲窓の面：くすんだ緑・青灰・クリーム（表示の色）
        private static readonly Color[] InfillTints =
        {
            new Color(0.36f, 0.45f, 0.37f), new Color(0.46f, 0.53f, 0.59f), new Color(0.82f, 0.78f, 0.68f),
        };

        private static Color Tint(float r, float g, float b) => new Color(r / 185f, g / 148f, b / 107f);

        private static Material WallFor(uint key)
        {
            float pick = RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 6151u);
            int tone = BrickCumulative.Length - 1;
            for (int i = 0; i < BrickCumulative.Length; i++)
            {
                if (pick < BrickCumulative[i])
                {
                    tone = i;
                    break;
                }
            }
            return Tinted(s_wall, tone, BrickTints[tone]);
        }

        private static Material InfillFor(uint key)
        {
            int tone = (int)(RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 6163u) * 2.999f);
            return Tinted(s_infill, 10 + tone, InfillTints[tone]);
        }

        /// <summary>
        /// 屋上：地図の屋根の色（真上の写真の明るさ）を、灰のコンクリート・防水膜の材質の画像の平均 (215, 211, 208) で割った倍率。
        /// 箱と同じく 0.86 倍に落とす。
        /// </summary>
        private static Material RoofFor(Color32 c)
        {
            int id = 100 + (c.r >> 2) * 4096 + (c.g >> 2) * 64 + (c.b >> 2);
            return Tinted(s_roof, id, new Color(0.86f * c.r / 215f, 0.86f * c.g / 211f, 0.86f * c.b / 208f));
        }

        private static Material Tinted(Material source, int id, Color tint)
        {
            // 同じ id でも元の材質が違えば別の材質（壁と腰壁の id は重ならないように振ってある）
            if (s_tinted.TryGetValue(id, out Material m)) return m;
            m = new Material(source) { name = source.name + " " + id, hideFlags = HideFlags.DontSave };
            m.SetColor("_BaseColor", tint);
            s_tinted[id] = m;
            return m;
        }

        private sealed class Spawner : MonoBehaviour
        {
            public List<Placement> Pending;
            private bool _sorted;

            private void Update()
            {
                if (Pending == null || Pending.Count == 0)
                {
                    Destroy(this);
                    return;
                }
                if (!_sorted)
                {
                    // 遠い棟を先頭に並べ、末尾（近い棟）から取り出す
                    Camera cam = Camera.main;
                    Vector3 eye = cam != null ? transform.InverseTransformPoint(cam.transform.position) : Vector3.zero;
                    Pending.Sort((a, b) => (b.Root - eye).sqrMagnitude.CompareTo((a.Root - eye).sqrMagnitude));
                    _sorted = true;
                }
                while (Pending.Count > 0 && RegionStreetTrees.WithinBudget())
                {
                    int last = Pending.Count - 1;
                    Spawn(transform, Pending[last]);
                    Pending.RemoveAt(last);
                }
            }
        }
    }
}
