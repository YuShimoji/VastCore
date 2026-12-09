using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    internal enum RegionTownRoof : byte { Flat, Gable, Hip, Ribbed }

    /// <summary>地面の地図に描いた建物 1 棟（東・南の m）。U が長い辺で、棟は U に沿う。</summary>
    internal struct RegionTownSolid
    {
        public float X, Y;
        public float HalfU, HalfV;
        public float Cos, Sin;
        public float Height;
        public RegionTownRoof Roof;
        public byte R, G, B;
        /// <summary>板状の中層棟（RegionDevelopmentSiteRendering.Midrise）が出した箱。</summary>
        public bool Apartment;
        /// <summary>目抜き通りの店（RegionDevelopmentSiteRendering.MainStreetBlock）が出した箱。</summary>
        public bool Shop;
        /// <summary>店の正面（通りの側）へ向く単位ベクトル（東・南）。Shop の時だけ。</summary>
        public float FrontX, FrontY;
    }

    /// <summary>地面の地図に描いた樹木 1 本（東・南の m）。Ground は幹の根元の地面の高さ（3D のチャンクで埋める）。</summary>
    public struct RegionTownTree
    {
        public float X, Y, Radius, Height;
        public uint Key;
        public float Ground;
    }

    /// <summary>地図の車室・車寄せから集めた駐車車両（東・南の m、車の長手方向）。</summary>
    public struct RegionTownParkedCar
    {
        public float X, Y, Cos, Sin;
        public uint Key;
    }

    /// <summary>
    /// 近景の戸建て 1 棟（東・南の m）。家の部品（View の RegionHouses）が立つ時は、建物の箱のメッシュから外してここへ出す。
    /// U が長い辺で棟は U に沿う。Floor は角と中心の地面の最も高い所（床の高さ）、Low は最も低い所。R・G・B は地図の屋根の色。
    /// </summary>
    public struct RegionTownHouse
    {
        public float X, Y;
        public float HalfU, HalfV;
        public float Cos, Sin;
        public float Height;
        public bool Gable;
        public float Floor, Low;
        public byte R, G, B;
        /// <summary>裏庭の物置（<see cref="RegionTownSolids.SeparateSheds"/> の時）。View は家ではなく小屋の部品を立てる。</summary>
        public bool Shed;
        /// <summary>
        /// 目抜き通りの店（<see cref="RegionTownSolids.SeparateShops"/> の時）。中層棟と同じ <see cref="RegionTownMesh.Midrises"/> で渡し、
        /// View（RegionMidrise）が店の部品（RegionShops）へ回す。FrontX・FrontY は正面（通りの側）の向き（東・南の単位ベクトル）。
        /// </summary>
        public bool Shop;
        public float FrontX, FrontY;
    }

    /// <summary>
    /// 街のメッシュの面の種類（頂点の Surface.x）。シェーダー（RegionTownSolid）が質感と窓をこれで選ぶ。
    /// 壁と屋根の質感は ModernCity の CC0 の画像（煉瓦・コンクリート・石灰岩）。
    /// </summary>
    public enum RegionTownSurface : byte
    {
        Foliage = 0, HousePlaster = 1, HouseBrick = 2, BlockConcrete = 3, BlockBrick = 4, BlockLimestone = 5,
        ShedMetal = 6, PitchedRoof = 7, FlatRoof = 8, RibbedRoof = 9,
    }

    /// <summary>壁の窓の並べ方（頂点の Surface.z）。</summary>
    public enum RegionTownWindows : byte { None = 0, Punched = 1, Ribbon = 2, House = 3 }

    /// <summary>
    /// チャンクに立てる街の建物の頂点（チャンクの左上からの東・高さ・南、m）と、樹木の位置。
    /// 頂点の色は地図と同じ表示の色（0〜255）。三角形は Unity の座標（南を -Z）へ写した時に外が表になる順。
    /// Uv は面の上の m（壁は横＝壁の中心から、縦＝床から。屋根は軒から）。
    /// Surface は頂点ごとに（面の種類、床から軒までの高さ、窓の並べ方、壁の長さ）。
    /// </summary>
    public sealed class RegionTownMesh
    {
        public float[] Positions;
        public float[] Normals;
        public byte[] Colors;
        public float[] Uv;
        public float[] Surface;
        public int[] Indices;
        public RegionTownTree[] Trees;
        public RegionTownParkedCar[] ParkedCars;
        /// <summary>近景だけ：街路の小物（段9 P3、<see cref="RegionTownSolids.StreetPropRules"/> がある時）。</summary>
        public RegionTownProp[] StreetProps;
        /// <summary>近景だけ：箱から外した戸建て（<see cref="RegionTownSolids.SeparateHouses"/> の時）。</summary>
        public RegionTownHouse[] Houses;
        /// <summary>
        /// 近景だけ：箱から外した中層棟（2 階から部品の最高階まで、<see cref="RegionTownSolids.SeparateMidrise"/> の時）と、
        /// 目抜き通りの店（<see cref="RegionTownHouse.Shop"/>、<see cref="RegionTownSolids.SeparateShops"/> の時）。形は戸建てと同じ。Height は軒（パラペット）の高さ。
        /// </summary>
        public RegionTownHouse[] Midrises;
        public int BuildingCount;
        /// <summary>中景だけ：この区画（近景のチャンクと同じ 512 m）の範囲。近景が来たら隠す。</summary>
        public double MinEastM, MinSouthM;
        public float SizeMeters;

        public int VertexCount => Positions != null ? Positions.Length / 3 : 0;
    }

    /// <summary>
    /// 2D の街区の展開（RegionDevelopmentSiteRendering）から、チャンクに建物の箱と屋根を作る。
    /// 地図の屋根の色と同じ場所・同じ形に立つので、上から見た 2D の地図と 3D がずれない。
    /// 近景はチャンク 1 つ、中景は近景のチャンクと同じ 512 m の区画ごとに分けて作る。
    /// 木はここでは位置・大きさ・地面の高さだけを集め、形は林と同じ共通部品（View の RegionTownTrees）が作る。
    /// </summary>
    internal static class RegionTownSolids
    {
        // 壁の色（表示の色）。戸建ては明るい外壁、平屋根の建物はコンクリートと石、倉庫は金属の板
        private static readonly byte[] HouseWalls = { 226, 222, 210,  214, 206, 190,  236, 234, 228,  196, 188, 172,  220, 212, 198,  184, 180, 174 };
        private static readonly byte[] BlockWalls = { 182, 180, 174,  164, 160, 152,  198, 192, 180,  172, 168, 160,  140, 142, 146,  206, 202, 194 };
        private static readonly byte[] ShedWalls = { 176, 180, 182,  158, 164, 168,  196, 192, 180,  138, 146, 142 };

        /// <summary>中景の区画の大きさ（近景のチャンクと同じ）。中景のチャンク 1536 m を 3×3 に分ける。</summary>
        internal const float CellMeters = 512f;

        /// <summary>
        /// 近景の戸建て（寄棟・切妻で高さ 10 m 未満）を箱のメッシュに入れず <see cref="RegionTownMesh.Houses"/> へ出す。
        /// View が家の部品を読めた時に、チャンクを作り始める前にメインスレッドで立てる（中景は箱のまま）。
        /// </summary>
        internal static volatile bool SeparateHouses;

        /// <summary>
        /// 近景の中層棟（平屋根の板状で、2 階から <see cref="MidriseMaxStoreys"/> 階まで）を箱のメッシュに入れず
        /// <see cref="RegionTownMesh.Midrises"/> へ出す。View（RegionMidrise）が部品を読めた時だけ立つ。
        /// 部品の最高階より高い板と中景は箱のまま。
        /// </summary>
        internal static volatile bool SeparateMidrise;

        /// <summary>
        /// 中層棟の部品がある最高の階数（RegionMidrise.Load が、読めた変種の最高階にする。読めていない時は 0）。
        /// 地図の板がこれより高ければ部品に無い階数なので箱のまま残す。
        /// </summary>
        internal static volatile int MidriseMaxStoreys = 0;

        /// <summary>
        /// 近景の裏庭の物置（地図の 3.2×3.6×2.4 m の平屋根の箱）を箱のメッシュに入れず、<see cref="RegionTownMesh.Houses"/> へ
        /// <see cref="RegionTownHouse.Shed"/> 付きで出す。View（RegionHouses）が小屋の部品を読めた時だけ立つ。中景は箱のまま。
        /// </summary>
        internal static volatile bool SeparateSheds;
        internal static volatile bool DrawParkedCarModels;

        /// <summary>
        /// 近景の目抜き通りの店（1〜<see cref="ShopMaxStoreys"/> 階の平屋根）を箱のメッシュに入れず、<see cref="RegionTownMesh.Midrises"/> へ
        /// <see cref="RegionTownHouse.Shop"/> 付きで出す。View（RegionShops）が部品を読めた時だけ立つ。中景は箱のまま。
        /// </summary>
        internal static volatile bool SeparateShops;

        /// <summary>
        /// 近景の街路の小物の置き方（段9 P3）。View（RegionTownProps）が部品と street-props.json を読めた時だけ入れる。null の時は集めない。
        /// </summary>
        internal static volatile RegionStreetPropRules StreetPropRules;

        /// <summary>店の部品がある最高の階数（RegionShops.Load が決める。読めていない時は 0）。</summary>
        internal static volatile int ShopMaxStoreys = 0;

        /// <summary>
        /// 地図の店の高さ（RegionDevelopmentSiteRendering.MainStreetBlock の 5〜6.2 / 8.2〜9.2 / 11.4〜12.4 m の 3 段）から階数。
        /// </summary>
        internal static int ShopStoreys(float height) => height < 7f ? 1 : (height < 10.5f ? 2 : 3);

        internal static RegionTownMesh Build(RegionChunkData chunk, bool drawParkedCarModels)
        {
            RegionData data = chunk.TerrainData;
            if (data == null || data.Development == null) return null;
            var solids = new List<RegionTownSolid>();
            var trees = new List<RegionTownTree>();
            var cars = drawParkedCarModels ? new List<RegionTownParkedCar>() : null;
            RegionStreetPropRules propRules = StreetPropRules;
            var props = propRules != null ? new List<RegionTownProp>() : null;
            float minX = (float)chunk.MinEastM, minY = (float)chunk.MinSouthM;
            RegionDevelopmentSiteRendering.Collect(data, minX, minY, minX + chunk.SizeMeters, minY + chunk.SizeMeters, solids, trees, cars,
                props, propRules);
            if (solids.Count == 0 && trees.Count == 0 && (cars == null || cars.Count == 0) && (props == null || props.Count == 0)) return null;

            var mesh = new Builder(chunk);
            var houses = new List<RegionTownHouse>();
            var midrises = new List<RegionTownHouse>();
            bool separate = SeparateHouses, separateMidrise = SeparateMidrise, sheds = SeparateSheds, shops = SeparateShops;
            foreach (RegionTownSolid solid in solids)
            {
                if (shops && IsShop(solid))
                {
                    RegionTownHouse shop = House(chunk, solid);
                    shop.Shop = true;
                    shop.FrontX = solid.FrontX;
                    shop.FrontY = solid.FrontY;
                    midrises.Add(shop);
                }
                else if (separate && IsHouse(solid)) houses.Add(House(chunk, solid));
                else if (sheds && IsShed(solid))
                {
                    RegionTownHouse shed = House(chunk, solid);
                    shed.Shed = true;
                    houses.Add(shed);
                }
                else if (separateMidrise && IsMidrise(solid)) midrises.Add(House(chunk, solid));
                else mesh.Add(solid);
            }
            RegionTownMesh town = mesh.ToMesh(Grounded(chunk, trees), solids.Count);
            town.Houses = houses.ToArray();
            town.Midrises = midrises.ToArray();
            town.ParkedCars = cars?.ToArray();
            town.StreetProps = props?.ToArray();
            town.MinEastM = chunk.MinEastM;
            town.MinSouthM = chunk.MinSouthM;
            town.SizeMeters = chunk.SizeMeters;
            return town;
        }

        /// <summary>
        /// 中景：建物を 512 m の区画ごとのメッシュにし、区画の木を添える。中景の地面の地図は 1 画素 12 m で木の点が均されて消えるので、
        /// 木も 3D で立てる。近景のチャンクがその区画に来た時、見た目の側でその区画だけを隠す。
        /// </summary>
        internal static RegionTownMesh[] BuildCells(RegionChunkData chunk)
        {
            RegionData data = chunk.TerrainData;
            if (data == null || data.Development == null) return null;
            var solids = new List<RegionTownSolid>();
            var trees = new List<RegionTownTree>();
            float minX = (float)chunk.MinEastM, minY = (float)chunk.MinSouthM;
            RegionDevelopmentSiteRendering.Collect(data, minX, minY, minX + chunk.SizeMeters, minY + chunk.SizeMeters, solids, trees);
            if (solids.Count == 0 && trees.Count == 0) return null;

            int across = Math.Max(1, (int)Math.Round(chunk.SizeMeters / CellMeters));
            var builders = new Builder[across * across];
            var counts = new int[across * across];
            var cellTrees = new List<RegionTownTree>[across * across];
            int CellOf(float x, float y)
            {
                int cx = Math.Max(0, Math.Min(across - 1, (int)((x - chunk.MinEastM) / CellMeters)));
                int cz = Math.Max(0, Math.Min(across - 1, (int)((y - chunk.MinSouthM) / CellMeters)));
                return cx + cz * across;
            }
            foreach (RegionTownSolid solid in solids)
            {
                int cell = CellOf(solid.X, solid.Y);
                builders[cell] ??= new Builder(chunk);
                builders[cell].Add(solid);
                counts[cell]++;
            }
            foreach (RegionTownTree tree in Grounded(chunk, trees))
            {
                int cell = CellOf(tree.X, tree.Y);
                builders[cell] ??= new Builder(chunk);
                (cellTrees[cell] ??= new List<RegionTownTree>()).Add(tree);
            }
            var cells = new List<RegionTownMesh>();
            for (int cell = 0; cell < builders.Length; cell++)
            {
                if (builders[cell] == null) continue;
                RegionTownTree[] own = cellTrees[cell] != null ? cellTrees[cell].ToArray() : Array.Empty<RegionTownTree>();
                RegionTownMesh town = builders[cell].ToMesh(own, counts[cell]);
                town.MinEastM = chunk.MinEastM + (cell % across) * CellMeters;
                town.MinSouthM = chunk.MinSouthM + (cell / across) * CellMeters;
                town.SizeMeters = CellMeters;
                cells.Add(town);
            }
            return cells.ToArray();
        }

        private static bool IsHouse(RegionTownSolid s) =>
            (s.Roof == RegionTownRoof.Hip || s.Roof == RegionTownRoof.Gable) && s.Height < 10f;

        /// <summary>裏庭の物置：平屋根で高さ 3 m 未満・各辺 4 m 以下（地図で物置だけがこの大きさ。屋上の設備は建物に入らない）。</summary>
        private static bool IsShed(RegionTownSolid s) =>
            !s.Apartment && s.Roof == RegionTownRoof.Flat && s.Height < 3f && s.HalfU <= 2f && s.HalfV <= 2f;

        /// <summary>中層棟の部品の対象：板状（Midrise が出した平屋根）で 2 階から部品の最高階（<see cref="MidriseMaxStoreys"/>）まで（高さ = 階数 × 3 + 1.2 m）。</summary>
        private static bool IsMidrise(RegionTownSolid s)
        {
            if (!s.Apartment || s.Roof != RegionTownRoof.Flat) return false;
            int storeys = (int)Math.Round((s.Height - 1.2f) / 3f);
            return storeys >= 2 && storeys <= MidriseMaxStoreys;
        }

        /// <summary>目抜き通りの店の部品の対象：MainStreetBlock が出した平屋根の店で、部品のある階数まで。</summary>
        private static bool IsShop(RegionTownSolid s) =>
            s.Shop && s.Roof == RegionTownRoof.Flat && (s.FrontX != 0f || s.FrontY != 0f) && ShopStoreys(s.Height) <= ShopMaxStoreys;

        /// <summary>箱と同じ床の決め方（角と中心の地面の最も高い所）で戸建てを出す。</summary>
        private static RegionTownHouse House(RegionChunkData chunk, RegionTownSolid s)
        {
            float low = chunk.HeightAt(s.X, s.Y), high = low;
            for (int k = 0; k < 4; k++)
            {
                float su = (k == 1 || k == 2) ? 1f : -1f;
                float sv = k >= 2 ? 1f : -1f;
                float g = chunk.HeightAt(s.X + su * s.HalfU * s.Cos - sv * s.HalfV * s.Sin, s.Y + su * s.HalfU * s.Sin + sv * s.HalfV * s.Cos);
                low = Math.Min(low, g);
                high = Math.Max(high, g);
            }
            return new RegionTownHouse
            {
                X = s.X, Y = s.Y, HalfU = s.HalfU, HalfV = s.HalfV, Cos = s.Cos, Sin = s.Sin, Height = s.Height,
                Gable = s.Roof == RegionTownRoof.Gable, Floor = high, Low = low, R = s.R, G = s.G, B = s.B,
            };
        }

        /// <summary>湖の上の木を除き、残りに根元の地面の高さを付ける。木の形は View の共通部品（RegionTownTrees）が作る。</summary>
        private static RegionTownTree[] Grounded(RegionChunkData chunk, List<RegionTownTree> trees)
        {
            var kept = new List<RegionTownTree>(trees.Count);
            foreach (RegionTownTree tree in trees)
            {
                if (OnLake(chunk, tree)) continue;
                RegionTownTree t = tree;
                t.Ground = chunk.HeightAt(t.X, t.Y);
                kept.Add(t);
            }
            return kept.ToArray();
        }

        private static bool OnLake(RegionChunkData chunk, RegionTownTree tree)
        {
            return chunk.TerrainData.LakeDepth[chunk.TerrainData.Index(
                Math.Max(0, Math.Min(chunk.Resolution - 1, (int)((tree.X - chunk.MinEastM) / chunk.CellMeters + 0.5))),
                Math.Max(0, Math.Min(chunk.Resolution - 1, (int)((tree.Y - chunk.MinSouthM) / chunk.CellMeters + 0.5))))] > 0f;
        }

        private sealed class Builder
        {
            internal readonly List<float> Positions = new List<float>();
            internal readonly List<float> Normals = new List<float>();
            internal readonly List<byte> Colors = new List<byte>();
            internal readonly List<float> Uv = new List<float>();
            internal readonly List<float> Surface = new List<float>();
            internal readonly List<int> Indices = new List<int>();
            private readonly RegionChunkData _chunk;

            // 次に出す頂点の面の情報
            private RegionTownSurface _kind;
            private RegionTownWindows _windows;
            private float _floor, _top, _len;

            internal Builder(RegionChunkData chunk) { _chunk = chunk; }

            internal RegionTownMesh ToMesh(RegionTownTree[] trees, int buildings) => new RegionTownMesh
            {
                Positions = Positions.ToArray(),
                Normals = Normals.ToArray(),
                Colors = Colors.ToArray(),
                Uv = Uv.ToArray(),
                Surface = Surface.ToArray(),
                Indices = Indices.ToArray(),
                Trees = trees,
                BuildingCount = buildings,
            };

            internal void Add(RegionTownSolid s)
            {
                // 角の地面の高さ。斜面では低い角から壁を立て、高い角に合わせて軒をそろえる
                float ax = s.Cos, ay = s.Sin, bx = -s.Sin, by = s.Cos;
                var cx = new float[4];
                var cy = new float[4];
                float low = float.MaxValue, high = float.MinValue;
                for (int k = 0; k < 4; k++)
                {
                    float su = (k == 1 || k == 2) ? 1f : -1f;
                    float sv = k >= 2 ? 1f : -1f;
                    cx[k] = s.X + su * s.HalfU * ax + sv * s.HalfV * bx;
                    cy[k] = s.Y + su * s.HalfU * ay + sv * s.HalfV * by;
                    float g = _chunk.HeightAt(cx[k], cy[k]);
                    if (g < low) low = g;
                    if (g > high) high = g;
                }
                float center = _chunk.HeightAt(s.X, s.Y);
                low = Math.Min(low, center) - 0.6f;
                high = Math.Max(high, center);
                uint key = unchecked((uint)(int)Math.Floor(s.X * 3.1f) * 73856093u ^ (uint)(int)Math.Floor(s.Y * 2.7f) * 19349663u);
                float tone = RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 4021u);
                float pickMaterial = RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 4027u);

                float eave, ridge;
                byte[] walls;
                RegionTownSurface wallKind;
                RegionTownWindows windows;
                switch (s.Roof)
                {
                    case RegionTownRoof.Gable:
                    case RegionTownRoof.Hip:
                        eave = high + s.Height * 0.58f;
                        ridge = high + s.Height;
                        walls = HouseWalls;
                        wallKind = pickMaterial < 0.28f ? RegionTownSurface.HouseBrick : RegionTownSurface.HousePlaster;
                        windows = RegionTownWindows.House;
                        break;
                    case RegionTownRoof.Ribbed:
                        eave = high + s.Height - 1.3f;
                        ridge = high + s.Height;
                        walls = ShedWalls;
                        wallKind = RegionTownSurface.ShedMetal;
                        windows = RegionTownWindows.None;
                        break;
                    default:
                        eave = ridge = high + s.Height;
                        walls = BlockWalls;
                        // 物置（低い平屋根）は窓なし。高い建物ほどガラスの帯（事務所）が多い
                        if (s.Height < 4f)
                        {
                            wallKind = RegionTownSurface.BlockConcrete;
                            windows = RegionTownWindows.None;
                        }
                        else
                        {
                            wallKind = pickMaterial < 0.3f ? RegionTownSurface.BlockBrick
                                : pickMaterial < 0.62f ? RegionTownSurface.BlockLimestone : RegionTownSurface.BlockConcrete;
                            bool office = s.Height > 30f ? tone < 0.75f : tone < 0.25f;
                            windows = office && wallKind != RegionTownSurface.BlockBrick ? RegionTownWindows.Ribbon : RegionTownWindows.Punched;
                        }
                        break;
                }
                int pick = (int)(tone * (walls.Length / 3)) % (walls.Length / 3);
                byte wr = (byte)(walls[pick * 3] * 0.8f), wg = (byte)(walls[pick * 3 + 1] * 0.8f), wb = (byte)(walls[pick * 3 + 2] * 0.8f);
                if (wallKind == RegionTownSurface.HouseBrick || wallKind == RegionTownSurface.BlockBrick)
                {
                    // 煉瓦は画像の色を使う。頂点の色は明るさの揺らぎだけ
                    byte v = (byte)(178f + 30f * tone);
                    wr = wg = wb = v;
                }

                // 壁：足もとは少し暗く（地面との接し方）
                _kind = wallKind;
                _windows = windows;
                _floor = high;
                _top = eave - high;
                for (int k = 0; k < 4; k++)
                {
                    int n = (k + 1) & 3;
                    Wall(cx[k], cy[k], cx[n], cy[n], low, eave, s.X, s.Y, wr, wg, wb);
                }

                // 地図の屋根の色は真上の写真の明るさ。斜めから日を受ける 3D の面では少し落とす
                byte rr = (byte)(s.R * 0.86f), rg = (byte)(s.G * 0.86f), rb = (byte)(s.B * 0.86f);
                Vec e0 = P(cx[0], eave, cy[0]), e1 = P(cx[1], eave, cy[1]), e2 = P(cx[2], eave, cy[2]), e3 = P(cx[3], eave, cy[3]);
                switch (s.Roof)
                {
                    case RegionTownRoof.Flat:
                        Set(RegionTownSurface.FlatRoof);
                        QuadUv(e0, e1, e2, e3, new Vec(0f, 1f, 0f), rr, rg, rb, 1f, 1f,
                            e0.X, e0.Z, e1.X, e1.Z, e2.X, e2.Z, e3.X, e3.Z);
                        break;
                    case RegionTownRoof.Gable:
                    case RegionTownRoof.Ribbed:
                    {
                        // 棟は U に沿う。両側の斜面と、短い辺の三角の妻壁
                        Vec r0 = P(s.X - s.HalfU * ax, ridge, s.Y - s.HalfU * ay);
                        Vec r1 = P(s.X + s.HalfU * ax, ridge, s.Y + s.HalfU * ay);
                        Set(s.Roof == RegionTownRoof.Ribbed ? RegionTownSurface.RibbedRoof : RegionTownSurface.PitchedRoof);
                        Slope(e0, e1, r1, r0, e0, ax, ay, bx, by, eave, Outward(e0, e1, r1, s.X, s.Y, -1f), rr, rg, rb);
                        Slope(e2, e3, r0, r1, e2, ax, ay, bx, by, eave, Outward(e2, e3, r0, s.X, s.Y, -1f), rr, rg, rb);
                        _kind = wallKind;
                        _windows = RegionTownWindows.None;
                        _top = ridge - high;
                        _len = s.HalfV * 2f;
                        GableEnd(e3, e0, r0, bx, by, Outward(e3, e0, r0, s.X, s.Y, 0f), wr, wg, wb);
                        GableEnd(e1, e2, r1, bx, by, Outward(e1, e2, r1, s.X, s.Y, 0f), wr, wg, wb);
                        break;
                    }
                    case RegionTownRoof.Hip:
                    {
                        // 寄棟：棟は両端から短い辺の半分だけ内へ
                        float inset = Math.Min(s.HalfV, s.HalfU * 0.9f);
                        float reach = s.HalfU - inset;
                        Vec r0 = P(s.X - reach * ax, ridge, s.Y - reach * ay);
                        Vec r1 = P(s.X + reach * ax, ridge, s.Y + reach * ay);
                        Set(RegionTownSurface.PitchedRoof);
                        Slope(e0, e1, r1, r0, e0, ax, ay, bx, by, eave, Outward(e0, e1, r1, s.X, s.Y, -1f), rr, rg, rb);
                        Slope(e2, e3, r0, r1, e2, ax, ay, bx, by, eave, Outward(e2, e3, r0, s.X, s.Y, -1f), rr, rg, rb);
                        HipEnd(e3, e0, r0, e0, bx, by, ax, ay, eave, Outward(e3, e0, r0, s.X, s.Y, -1f), rr, rg, rb);
                        HipEnd(e1, e2, r1, e1, bx, by, ax, ay, eave, Outward(e1, e2, r1, s.X, s.Y, -1f), rr, rg, rb);
                        break;
                    }
                }
            }

            private void Set(RegionTownSurface kind)
            {
                _kind = kind;
                _windows = RegionTownWindows.None;
                _top = 0f;
                _len = 0f;
            }

            /// <summary>屋根の斜面。横は棟に沿う m、縦は軒から斜面に沿う m。</summary>
            private void Slope(Vec a, Vec b, Vec c, Vec d, Vec eaveCorner, float ax, float ay, float bx, float by, float eave,
                Vec normal, byte r, byte g, byte bl)
            {
                float S(Vec p) => (p.X - eaveCorner.X) * ax + (p.Z - eaveCorner.Z) * ay;
                float T(Vec p)
                {
                    float across = (p.X - eaveCorner.X) * bx + (p.Z - eaveCorner.Z) * by;
                    float rise = p.Y - eave;
                    return (float)Math.Sqrt(across * across + rise * rise);
                }
                QuadUv(a, b, c, d, normal, r, g, bl, 1f, 1f, S(a), T(a), S(b), T(b), S(c), T(c), S(d), T(d));
            }

            /// <summary>寄棟の端の三角。横は短い辺に沿う m、縦は軒から斜面に沿う m。</summary>
            private void HipEnd(Vec a, Vec b, Vec c, Vec eaveCorner, float alongX, float alongY, float acrossX, float acrossY, float eave,
                Vec normal, byte r, byte g, byte bl)
            {
                float S(Vec p) => (p.X - eaveCorner.X) * alongX + (p.Z - eaveCorner.Z) * alongY;
                float T(Vec p)
                {
                    float across = (p.X - eaveCorner.X) * acrossX + (p.Z - eaveCorner.Z) * acrossY;
                    float rise = p.Y - eave;
                    return (float)Math.Sqrt(across * across + rise * rise);
                }
                TriUv(a, b, c, normal, r, g, bl, S(a), T(a), S(b), T(b), S(c), T(c));
            }

            /// <summary>切妻の三角の妻壁。壁と同じ質感で、横は壁の中心から、縦は床から。</summary>
            private void GableEnd(Vec a, Vec b, Vec c, float alongX, float alongY, Vec normal, byte r, byte g, byte bl)
            {
                float mx = (a.X + b.X) * 0.5f, mz = (a.Z + b.Z) * 0.5f;
                float S(Vec p) => (p.X - mx) * alongX + (p.Z - mz) * alongY;
                TriUv(a, b, c, normal, r, g, bl, S(a), a.Y - _floor, S(b), b.Y - _floor, S(c), c.Y - _floor);
            }

            private void Wall(float x0, float y0, float x1, float y1, float bottom, float top, float cx, float cy,
                byte r, byte g, byte b)
            {
                Vec a = P(x0, bottom, y0), bb = P(x1, bottom, y1), c = P(x1, top, y1), d = P(x0, top, y0);
                float dx = x1 - x0, dy = y1 - y0;
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len < 0.01f) return;
                // 中心から外へ向く水平の法線
                var normal = new Vec(dy / len, 0f, -dx / len);
                float mx = (x0 + x1) * 0.5f - cx, my = (y0 + y1) * 0.5f - cy;
                if (normal.X * mx + normal.Z * my < 0f) normal = new Vec(-normal.X, 0f, -normal.Z);
                // 横は壁の中心から（窓の列を壁の中央にそろえる）、縦は床から
                _len = len;
                float half = len * 0.5f;
                QuadUv(a, bb, c, d, normal, r, g, b, 0.74f, 1f,
                    -half, bottom - _floor, half, bottom - _floor, half, top - _floor, -half, top - _floor);
            }

            private Vec P(float east, float height, float south)
            {
                return new Vec((float)(east - _chunk.MinEastM), height, (float)(south - _chunk.MinSouthM));
            }

            /// <summary>面の法線を、建物の中心から外へ向くよう決める。upBias は屋根を上向きにそろえる時に -1。</summary>
            private Vec Outward(Vec a, Vec b, Vec c, float cx, float cy, float upBias)
            {
                Vec n = Cross(Sub(b, a), Sub(c, a)).Normalized();
                float mx = (a.X + b.X + c.X) / 3f - (float)(cx - _chunk.MinEastM);
                float mz = (a.Z + b.Z + c.Z) / 3f - (float)(cy - _chunk.MinSouthM);
                float outward = n.X * mx + n.Z * mz;
                if (upBias < 0f ? n.Y < 0f : outward < 0f) n = new Vec(-n.X, -n.Y, -n.Z);
                return n;
            }

            private void QuadUv(Vec a, Vec b, Vec c, Vec d, Vec normal, byte r, byte g, byte bl, float bottomShade, float topShade,
                float sa, float ta, float sb, float tb, float sc, float tc, float sd, float td)
            {
                int start = Positions.Count / 3;
                Vertex(a, normal, r, g, bl, bottomShade, sa, ta);
                Vertex(b, normal, r, g, bl, bottomShade, sb, tb);
                Vertex(c, normal, r, g, bl, topShade, sc, tc);
                Vertex(d, normal, r, g, bl, topShade, sd, td);
                Face(start, start + 1, start + 2, a, b, c, normal);
                Face(start, start + 2, start + 3, a, c, d, normal);
            }

            private void TriUv(Vec a, Vec b, Vec c, Vec normal, byte r, byte g, byte bl,
                float sa, float ta, float sb, float tb, float sc, float tc)
            {
                int start = Positions.Count / 3;
                Vertex(a, normal, r, g, bl, 1f, sa, ta);
                Vertex(b, normal, r, g, bl, 1f, sb, tb);
                Vertex(c, normal, r, g, bl, 1f, sc, tc);
                Face(start, start + 1, start + 2, a, b, c, normal);
            }

            private void Vertex(Vec p, Vec n, byte r, byte g, byte b, float shade, float s, float t)
            {
                Positions.Add(p.X); Positions.Add(p.Y); Positions.Add(p.Z);
                Normals.Add(n.X); Normals.Add(n.Y); Normals.Add(n.Z);
                Colors.Add((byte)(r * shade)); Colors.Add((byte)(g * shade)); Colors.Add((byte)(b * shade)); Colors.Add(255);
                Uv.Add(s); Uv.Add(t);
                Surface.Add((float)_kind); Surface.Add(_top); Surface.Add((float)_windows); Surface.Add(_len);
            }

            /// <summary>
            /// 南を -Z へ写すと向きが鏡写しになる。ここ（南が +Z）で外積が内を向く順にすれば、Unity では外が表になる。
            /// </summary>
            private void Face(int i0, int i1, int i2, Vec a, Vec b, Vec c, Vec normal)
            {
                Vec n = Cross(Sub(b, a), Sub(c, a));
                bool inward = n.X * normal.X + n.Y * normal.Y + n.Z * normal.Z < 0f;
                Indices.Add(i0);
                Indices.Add(inward ? i1 : i2);
                Indices.Add(inward ? i2 : i1);
            }
        }

        private readonly struct Vec
        {
            public readonly float X, Y, Z;
            public Vec(float x, float y, float z) { X = x; Y = y; Z = z; }
            public Vec Normalized()
            {
                float l = (float)Math.Sqrt(X * X + Y * Y + Z * Z);
                return l > 1e-6f ? new Vec(X / l, Y / l, Z / l) : new Vec(0f, 1f, 0f);
            }
        }

        private static Vec Sub(Vec a, Vec b) => new Vec(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        private static Vec Cross(Vec a, Vec b) =>
            new Vec(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }
}
