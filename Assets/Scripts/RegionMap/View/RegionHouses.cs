using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 段9-2 の方向2（豪州の地方都市）の戸建ての基準部品を、近景の街の家として立てる。
    /// 部品は Blender の scripts/blender/build_house.py が作る寸法の段の変種（平屋・2階、寄棟・切妻）で、
    /// Editor の RegionHouseAssets が Resources/RegionMap3D/Houses/ へプレハブにする。
    /// 地図の家の箱（RegionTownSolids）に最も近い変種を選び、間口と奥行きを地図に合わせて縮尺する。
    /// 壁（煉瓦・塗り壁）と屋根（瓦・鋼板）の材質は家ごとに差し替える（屋根の色は地図の屋根の色）。
    /// </summary>
    public static class RegionHouses
    {
        public const string ResourceFolder = "RegionMap3D/Houses";
        public const string WallSlot = "house_wall";
        public const string RoofSlot = "house_roof";

        public readonly struct Placement
        {
            public readonly Vector3 Root;
            public readonly float Yaw, Width, Depth;
            public readonly bool TwoStorey, Gable;
            public readonly Color32 Roof;
            public readonly uint Key;
            public readonly bool Shed;

            public Placement(Vector3 root, float yaw, float width, float depth, bool twoStorey, bool gable, Color32 roof, uint key, bool shed = false)
            {
                Root = root;
                Yaw = yaw;
                Width = width;
                Depth = depth;
                TwoStorey = twoStorey;
                Gable = gable;
                Roof = roof;
                Key = key;
                Shed = shed;
            }
        }

        // ---- 裏庭の物置：Blender Phase 01 の小屋（LOD0 8,890 三角形・LOD1 516）を地図の箱（3.2×3.6×2.4 m）の代わりに立てる ----
        public const string ShedFolder = "RegionMap3D/Sheds";
        public const string ShedPrefab = "shed_cabin_lod";
        public const string ShedObjectName = "Shed cabin";
        private static GameObject s_shed;

        /// <summary>lod（既定：小屋の LODGroup）か box（起動引数 -shedMode box：従来の地図の箱。負荷の比較用）。</summary>
        public static string ShedMode { get; private set; } = "lod";

        /// <summary>立てた小屋の数（計測が出そろいを待つ）。</summary>
        public static int ShedsSpawned { get; private set; }

        private static void LoadShed()
        {
            ShedsSpawned = 0;
            s_shed = null;
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-shedMode");
            ShedMode = at >= 0 && at + 1 < args.Length && args[at + 1] == "box" ? "box" : "lod";
            if (ShedMode == "lod")
            {
                s_shed = Resources.Load<GameObject>(ShedFolder + "/" + ShedPrefab);
                if (s_shed == null) ShedMode = "box";
            }
            RegionTownSolids.SeparateSheds = s_shed != null;
        }

        private static void SpawnShed(Transform parent, in Placement p)
        {
            GameObject shed = Object.Instantiate(s_shed, parent, false);
            shed.name = ShedObjectName;
            shed.hideFlags = HideFlags.DontSave;
            shed.transform.localPosition = p.Root;
            // 棟は小屋の x（長い辺）。地図の箱の U（長い辺）へ向け、戸の向きは置き場所から決める（実寸のまま、縮尺しない）
            float flip = (p.Key & 1u) == 0u ? 0f : 180f;
            shed.transform.localRotation = Quaternion.Euler(0f, p.Yaw + flip, 0f);
            ShedsSpawned++;
        }

        private sealed class Variant
        {
            public GameObject Prefab;
            public float Width, Depth;
            public bool TwoStorey, Gable;
        }

        private static readonly List<Variant> s_variants = new List<Variant>();
        private static Material s_wall, s_roof, s_brick, s_render, s_clay, s_charcoal, s_metal;
        private static readonly Dictionary<int, Material> s_tinted = new Dictionary<int, Material>();

        /// <summary>部品が読めたか。読めた時だけ Core が近景の家を箱から外す。</summary>
        public static bool Ready => s_variants.Count > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
        {
            s_variants.Clear();
            s_tinted.Clear();
            foreach (GameObject prefab in Resources.LoadAll<GameObject>(ResourceFolder))
            {
                // 名前は house_<階>s_<奥行き×10>x<間口×10>_<hip|gable>
                string[] parts = prefab.name.Split('_');
                if (parts.Length != 4 || !parts[0].Equals("house", StringComparison.Ordinal)) continue;
                string[] size = parts[2].Split('x');
                if (size.Length != 2 || !int.TryParse(size[0], out int depth) || !int.TryParse(size[1], out int width)) continue;
                s_variants.Add(new Variant
                {
                    Prefab = prefab,
                    Width = width / 10f,
                    Depth = depth / 10f,
                    TwoStorey = parts[1] == "2s",
                    Gable = parts[3] == "gable",
                });
            }
            s_wall = Resources.Load<Material>(ResourceFolder + "/Materials/" + WallSlot);
            s_roof = Resources.Load<Material>(ResourceFolder + "/Materials/" + RoofSlot);
            s_brick = Resources.Load<Material>(ResourceFolder + "/Materials/house_wall_brick");
            s_render = Resources.Load<Material>(ResourceFolder + "/Materials/house_wall_render");
            s_clay = Resources.Load<Material>(ResourceFolder + "/Materials/house_roof_clay");
            s_charcoal = Resources.Load<Material>(ResourceFolder + "/Materials/house_roof_charcoal");
            s_metal = Resources.Load<Material>(ResourceFolder + "/Materials/house_roof_metal");
            if (s_wall == null || s_roof == null || s_brick == null || s_render == null || s_clay == null || s_charcoal == null || s_metal == null)
                s_variants.Clear();
            RegionTownSolids.SeparateHouses = Ready;
            LoadShed();
        }

        /// <summary>Core の家（東・南の m）を、チャンクの左上を原点にした Unity の置き場所へ。ワーカーのスレッドで呼んでよい。</summary>
        internal static List<Placement> Build(RegionTownHouse[] houses, double minEastM, double minSouthM)
        {
            if (houses == null || houses.Length == 0) return null;
            var list = new List<Placement>(houses.Length);
            foreach (RegionTownHouse h in houses)
            {
                var root = new Vector3((float)(h.X - minEastM), h.Floor, -(float)(h.Y - minSouthM));
                // U（東・南の (Cos, Sin)）は Unity で (Cos, 0, -Sin)。Y 軸まわりの角度 yaw で +X をそこへ向ける
                float yaw = Mathf.Atan2(h.Sin, h.Cos) * Mathf.Rad2Deg;
                uint key = unchecked((uint)Mathf.FloorToInt(h.X * 3.1f) * 73856093u ^ (uint)Mathf.FloorToInt(h.Y * 2.7f) * 19349663u);
                list.Add(new Placement(root, yaw, h.HalfU * 2f, h.HalfV * 2f, h.Height > 7f, h.Gable, new Color32(h.R, h.G, h.B, 255), key, h.Shed));
            }
            return list;
        }

        /// <summary>家を立てる予約をする（近い家から、街路樹と同じフレームあたりの時間の上限の内で）。</summary>
        internal static void Attach(Transform parent, List<Placement> placements)
        {
            if ((!Ready && s_shed == null) || placements == null || placements.Count == 0) return;
            var holder = new GameObject("Houses");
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
                if (v.TwoStorey != p.TwoStorey || v.Gable != p.Gable) continue;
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
            if (p.Shed)
            {
                if (s_shed != null) SpawnShed(parent, p);
                return;
            }
            Variant v = Pick(p);
            if (v == null) return;
            GameObject house = Object.Instantiate(v.Prefab, parent, false);
            house.hideFlags = HideFlags.DontSave;
            house.transform.localPosition = p.Root;
            house.transform.localRotation = Quaternion.Euler(0f, p.Yaw, 0f);
            house.transform.localScale = new Vector3(p.Width / v.Width, 1f, p.Depth / v.Depth);
            Material wall = WallFor(p.Key), roof = RoofFor(p.Roof);
            foreach (MeshRenderer renderer in house.GetComponentsInChildren<MeshRenderer>())
            {
                Material[] mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == s_wall) mats[i] = wall;
                    else if (mats[i] == s_roof) mats[i] = roof;
                }
                renderer.sharedMaterials = mats;
            }
            BoxCollider col = house.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, p.TwoStorey ? 3.1f : 1.75f, 0f);
            col.size = new Vector3(v.Width * 0.92f, p.TwoStorey ? 6.2f : 3.5f, v.Depth * 0.92f);
        }

        // 外壁：煉瓦（素地・赤・茶）が 6 割、塗り壁（白・クリーム・灰褐色）が 4 割
        private static readonly Color[] BrickTints = { new Color(1f, 1f, 1f), new Color(1f, 0.8f, 0.72f), new Color(0.8f, 0.68f, 0.6f) };
        private static readonly Color[] RenderTints = { new Color(0.97f, 0.96f, 0.93f), new Color(0.97f, 0.9f, 0.77f), new Color(0.82f, 0.8f, 0.75f) };

        private static Material WallFor(uint key)
        {
            float pick = RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 6151u);
            bool brick = pick < 0.6f;
            int tone = (int)(RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 6157u) * 2.999f);
            return Tinted(brick ? s_brick : s_render, (brick ? 0 : 3) + tone, (brick ? BrickTints : RenderTints)[tone]);
        }

        /// <summary>
        /// 屋根：地図の屋根の色が赤なら素焼き瓦、いちばん暗い灰なら炭色の平瓦、他は塗装鋼板。
        /// 材質の色は地図の色を画像の平均の色で割った倍率。地図の色は真上の写真の明るさなので、箱と同じく 0.86 倍に落とす。
        /// </summary>
        private static Material RoofFor(Color32 c)
        {
            int id = 100 + (c.r >> 2) * 4096 + (c.g >> 2) * 64 + (c.b >> 2);
            if (c.r > c.g + 30)
                return Tinted(s_clay, id, new Color(0.86f * c.r / 168f, 0.86f * c.g / 92f, 0.86f * c.b / 64f));
            if (c.r < 90 && c.g < 90)
                return Tinted(s_charcoal, id, new Color(0.86f * c.r / 50f, 0.86f * c.g / 49f, 0.86f * c.b / 53f));
            return Tinted(s_metal, id, new Color(0.86f * c.r / 219f, 0.86f * c.g / 219f, 0.86f * c.b / 219f));
        }

        private static Material Tinted(Material source, int id, Color tint)
        {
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
                    // 遠い家を先頭に並べ、末尾（近い家）から取り出す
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
