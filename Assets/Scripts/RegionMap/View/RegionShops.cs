using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 段9-2 の方向2（豪州の地方都市）の目抜き通りの店（1〜3 階・平屋根・パラペット・歩道の上の庇）の基準部品を、近景の街の建物として立てる。
    /// 部品は Blender の店の寸法の段の変種（様式 3 × 階数 3 × 奥行き 2 × 間口 4。72 個、scripts/blender/build_shop.py）で、
    /// Editor の RegionShopAssets が Resources/RegionMap3D/Shops/ へプレハブにする。地図の店（RegionDevelopmentSiteRendering.MainStreetBlock）の箱に
    /// 階数が同じで間口と奥行きが最も近い寸法を選び、その寸法の様式を区画ごとに選んで、間口と奥行きだけを地図に合わせて縮尺する（高さは縮尺しない）。
    /// 正面（部品の +Z。Blender の -Y が FBX の取込で +Z になる）は地図が記録した通りの側へ向ける。外壁の煉瓦・塗り壁・看板・庇・屋上の色は店ごとに差し替える。
    /// Core の店は中層棟と同じ一覧（RegionTownMesh.Midrises）で届き、RegionMidrise の予約と立て方の順を共にする。
    /// </summary>
    public static class RegionShops
    {
        public const string ResourceFolder = "RegionMap3D/Shops";
        public const string WallSlot = "house_wall";
        public const string RenderSlot = "shop_render";
        public const string RoofSlot = "house_roof";
        public const string AwningSlot = "shop_awning";
        public const string SignSlot = "shop_sign";

        private sealed class Variant
        {
            public GameObject Prefab;
            public string Style;
            public int Storeys;
            public float Width, Depth;
        }

        private static readonly List<Variant> s_variants = new List<Variant>();
        private static Material s_wall, s_render, s_roof, s_awning, s_sign;
        private static readonly Dictionary<int, Material> s_tinted = new Dictionary<int, Material>();

        /// <summary>部品が読めたか。読めた時だけ Core が近景の店（1 階から読めた変種の最高階まで）を箱から外す。</summary>
        public static bool Ready => s_variants.Count > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
        {
            s_variants.Clear();
            s_tinted.Clear();
            foreach (GameObject prefab in Resources.LoadAll<GameObject>(ResourceFolder))
            {
                // 名前は shop_<様式>_<階>s_<奥行き×10>x<間口×10>
                string[] parts = prefab.name.Split('_');
                if (parts.Length != 4 || !parts[0].Equals("shop", StringComparison.Ordinal)) continue;
                string[] size = parts[3].Split('x');
                if (size.Length != 2 || !int.TryParse(size[0], out int depth) || !int.TryParse(size[1], out int width)) continue;
                if (parts[2].Length < 2 || parts[2][parts[2].Length - 1] != 's' || !int.TryParse(parts[2].Substring(0, parts[2].Length - 1), out int storeys)) continue;
                s_variants.Add(new Variant { Prefab = prefab, Style = parts[1], Storeys = storeys, Width = width / 10f, Depth = depth / 10f });
            }
            s_wall = Resources.Load<Material>(ResourceFolder + "/Materials/shop_wall");
            s_render = Resources.Load<Material>(ResourceFolder + "/Materials/shop_render");
            s_roof = Resources.Load<Material>(ResourceFolder + "/Materials/shop_roof");
            s_awning = Resources.Load<Material>(ResourceFolder + "/Materials/shop_awning");
            s_sign = Resources.Load<Material>(ResourceFolder + "/Materials/shop_sign");
            if (s_wall == null || s_render == null || s_roof == null || s_awning == null || s_sign == null) s_variants.Clear();
            int maxStoreys = 0;
            foreach (Variant v in s_variants) maxStoreys = Math.Max(maxStoreys, v.Storeys);
            RegionTownSolids.ShopMaxStoreys = maxStoreys;
            RegionTownSolids.SeparateShops = Ready;
        }

        /// <summary>Core の店（東・南の m）を、チャンクの左上を原点にした Unity の置き場所へ。ワーカーのスレッドで呼んでよい。</summary>
        internal static RegionMidrise.Placement Place(RegionTownHouse h, double minEastM, double minSouthM)
        {
            var root = new Vector3((float)(h.X - minEastM), h.Floor, -(float)(h.Y - minSouthM));
            // 部品の正面 +Z を Y 軸まわりに yaw 回すと、東・南で (sin yaw, -cos yaw) を向く（Unity の z は北）。これを地図の正面へ合わせる
            float yaw = Mathf.Atan2(h.FrontX, -h.FrontY) * Mathf.Rad2Deg;
            // 正面が箱の長い辺 U に沿えば、奥行きが U・間口が V。そうでなければ逆
            bool frontAlongU = Mathf.Abs(h.FrontX * h.Cos + h.FrontY * h.Sin) > 0.7f;
            float width = frontAlongU ? h.HalfV * 2f : h.HalfU * 2f;
            float depth = frontAlongU ? h.HalfU * 2f : h.HalfV * 2f;
            uint key = unchecked((uint)Mathf.FloorToInt(h.X * 3.1f) * 73856093u ^ (uint)Mathf.FloorToInt(h.Y * 2.7f) * 19349663u);
            return new RegionMidrise.Placement(root, yaw, width, depth, RegionTownSolids.ShopStoreys(h.Height),
                new Color32(h.R, h.G, h.B, 255), key, shop: true);
        }

        private static Variant Pick(in RegionMidrise.Placement p)
        {
            // 階数が同じ変種のうち、間口と奥行きの比が最も近い寸法を選び、その寸法の様式から区画ごとに 1 つ
            float bestCost = float.MaxValue;
            float bestW = 0f, bestD = 0f;
            foreach (Variant v in s_variants)
            {
                if (v.Storeys != p.Storeys) continue;
                float cost = Mathf.Abs(Mathf.Log(p.Width / v.Width)) + Mathf.Abs(Mathf.Log(p.Depth / v.Depth));
                if (cost < bestCost - 1e-4f)
                {
                    bestCost = cost;
                    bestW = v.Width;
                    bestD = v.Depth;
                }
            }
            if (bestCost == float.MaxValue) return null;
            var same = new List<Variant>(3);
            foreach (Variant v in s_variants)
                if (v.Storeys == p.Storeys && Mathf.Approximately(v.Width, bestW) && Mathf.Approximately(v.Depth, bestD)) same.Add(v);
            // 様式の割合：煉瓦 4 割、塗り壁 3.5 割、現代 2.5 割（Wagga Wagga・Albury の目抜き通りの写真の見た目から）
            float pick = RegionNoise.Hash01((int)(p.Key & 0xffff), (int)(p.Key >> 16), 7121u);
            string style = pick < 0.4f ? "brick" : (pick < 0.75f ? "render" : "modern");
            foreach (Variant v in same)
                if (v.Style == style) return v;
            return same.Count > 0 ? same[0] : null;
        }

        internal static void Spawn(Transform parent, in RegionMidrise.Placement p)
        {
            Variant v = Pick(p);
            if (v == null) return;
            GameObject shop = Object.Instantiate(v.Prefab, parent, false);
            shop.hideFlags = HideFlags.DontSave;
            shop.transform.localPosition = p.Root;
            shop.transform.localRotation = Quaternion.Euler(0f, p.Yaw, 0f);
            // 縮尺は間口と奥行きだけ。階の高さは変えない
            shop.transform.localScale = new Vector3(p.Width / v.Width, 1f, p.Depth / v.Depth);
            Material wall = WallFor(p.Key), render = RenderFor(p.Key), roof = RoofFor(p.Roof), awning = AwningFor(p.Key), sign = SignFor(p.Key);
            foreach (MeshRenderer renderer in shop.GetComponentsInChildren<MeshRenderer>())
            {
                Material[] mats = renderer.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == s_wall) mats[i] = wall;
                    else if (mats[i] == s_render) mats[i] = render;
                    else if (mats[i] == s_roof) mats[i] = roof;
                    else if (mats[i] == s_awning) mats[i] = awning;
                    else if (mats[i] == s_sign) mats[i] = sign;
                }
                renderer.sharedMaterials = mats;
            }
            float height = p.Storeys == 1 ? 5.6f : (p.Storeys == 2 ? 8.7f : 11.9f);
            BoxCollider col = shop.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, height * 0.5f, 0f);
            col.size = new Vector3(v.Width * 0.98f, height, v.Depth * 0.98f);
        }

        // 化粧煉瓦（中層棟と同じ材質の画像の平均 (185, 148, 107) で割った倍率）：赤・赤茶・サーモン・淡い黄土・濃い茶
        private static readonly Color[] BrickTints =
        {
            Tint(176f, 92f, 68f), Tint(140f, 78f, 56f), Tint(196f, 130f, 98f), Tint(208f, 182f, 140f), Tint(96f, 62f, 48f),
        };
        private static readonly float[] BrickCumulative = { 0.3f, 0.55f, 0.75f, 0.9f, 1f };

        // 塗り壁（Plaster001 の平均を 1 とした倍率）：クリーム・白・淡い黄・淡い灰緑・桃・淡い灰
        private static readonly Color[] RenderTints =
        {
            new Color(0.96f, 0.9f, 0.78f), new Color(0.98f, 0.97f, 0.94f), new Color(0.98f, 0.92f, 0.7f),
            new Color(0.8f, 0.86f, 0.78f), new Color(0.96f, 0.82f, 0.76f), new Color(0.82f, 0.82f, 0.8f),
        };

        // 看板・庇の縁の塗り色（地方の商店の書き文字の地の色）：深緑・えんじ・紺・黒・クリーム・煉瓦赤・青緑・黄土。日向で原色に見えないよう彩度を抑える
        private static readonly Color[] SignTints =
        {
            new Color(0.09f, 0.26f, 0.17f), new Color(0.42f, 0.08f, 0.1f), new Color(0.08f, 0.14f, 0.32f), new Color(0.06f, 0.06f, 0.07f),
            new Color(0.88f, 0.84f, 0.72f), new Color(0.48f, 0.13f, 0.11f), new Color(0.1f, 0.32f, 0.34f), new Color(0.6f, 0.43f, 0.16f),
        };

        // 庇の波板：亜鉛めっきの灰（多い）・白・赤・深緑
        private static readonly Color[] AwningTints =
        {
            new Color(0.62f, 0.65f, 0.68f), new Color(0.72f, 0.74f, 0.76f), new Color(0.92f, 0.92f, 0.9f), new Color(0.56f, 0.18f, 0.14f), new Color(0.2f, 0.34f, 0.26f),
        };
        private static readonly float[] AwningCumulative = { 0.4f, 0.65f, 0.8f, 0.9f, 1f };

        private static Color Tint(float r, float g, float b) => new Color(r / 185f, g / 148f, b / 107f);

        private static float Hash(uint key, uint salt) => RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), salt);

        private static int Choose(float[] cumulative, float pick)
        {
            for (int i = 0; i < cumulative.Length; i++)
                if (pick < cumulative[i]) return i;
            return cumulative.Length - 1;
        }

        private static Material WallFor(uint key)
        {
            int tone = Choose(BrickCumulative, Hash(key, 7127u));
            return Tinted(s_wall, tone, BrickTints[tone]);
        }

        private static Material RenderFor(uint key)
        {
            int tone = Mathf.Min(RenderTints.Length - 1, (int)(Hash(key, 7129u) * RenderTints.Length));
            return Tinted(s_render, 20 + tone, RenderTints[tone]);
        }

        private static Material SignFor(uint key)
        {
            int tone = Mathf.Min(SignTints.Length - 1, (int)(Hash(key, 7151u) * SignTints.Length));
            return Tinted(s_sign, 40 + tone, SignTints[tone]);
        }

        private static Material AwningFor(uint key)
        {
            int tone = Choose(AwningCumulative, Hash(key, 7159u));
            return Tinted(s_awning, 60 + tone, AwningTints[tone]);
        }

        /// <summary>屋上：地図の屋根の色を、屋上の材質の画像の平均 (215, 211, 208) で割った倍率（中層棟と同じ 0.86 倍）。</summary>
        private static Material RoofFor(Color32 c)
        {
            int id = 100 + (c.r >> 2) * 4096 + (c.g >> 2) * 64 + (c.b >> 2);
            return Tinted(s_roof, id, new Color(0.86f * c.r / 215f, 0.86f * c.g / 211f, 0.86f * c.b / 208f));
        }

        private static Material Tinted(Material source, int id, Color tint)
        {
            // 元の材質ごとに id の範囲を分けてある（壁 0〜、塗り壁 20〜、看板 40〜、庇 60〜、屋上 100〜）
            if (s_tinted.TryGetValue(id, out Material m)) return m;
            m = new Material(source) { name = source.name + " " + id, hideFlags = HideFlags.DontSave };
            m.SetColor("_BaseColor", tint);
            s_tinted[id] = m;
            return m;
        }
    }
}
