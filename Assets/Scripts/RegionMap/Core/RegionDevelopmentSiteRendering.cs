using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 1 画素が 3 m より細かい窓で、街区の中を敷地・建物・屋根・樹木・車・路面の線まで描く。
    /// 配置（RegionDevelopment）は街区と 90 m 級の建物の枠までしか持たないので、その枠の中身を
    /// 世界座標のハッシュから毎回同じ形に展開する。窓の位置や大きさを変えても同じ場所に同じ物が出る。
    /// 色と一緒に物の高さを書き込み、最後に太陽の向きへ辿って影を落とす。
    /// </summary>
    internal sealed partial class RegionDevelopmentSiteRendering
    {
        internal const float MaxCellMeters = 3f;

        // 太陽へ向かう水平の向き（従来の落ち影のずれ +17, +21 m と同じ向き）と、高度 38 度の正接
        private const float SunX = -0.629f;
        private const float SunY = -0.777f;
        private const float SunTan = 0.78f;

        // 街区の縁から街路の歩道の外の縁までの隙間（街路の用地 20.1 m と、車道＋歩道の幅の差）
        private const float Verge = 1.6f;

        private enum Surface { Plain, Asphalt, Paving, Grass, Dirt, FlatRoof, GableRoof, HipRoof, RibbedRoof }

        private struct Frame
        {
            public float Ox, Oy, Cos, Sin;
        }

        private struct Road
        {
            public RegionPosition A, B;
            public float Width;
            public bool Highway;
            /// <summary>街路（RegionDevelopment.Streets）。立体の街路を置く近景では塗らない。</summary>
            public bool Street;
        }

        private static readonly float[] FlatRoofColors =
        {
            176, 176, 172,   142, 144, 148,   204, 202, 196,   116, 113, 110,   152, 138, 124,   188, 190, 196,
        };

        // 豪州の住宅の屋根：素焼き瓦（赤・濃い赤・サーモン）と、塗装鋼板（濃灰・灰・白に近い灰・茶灰）
        private static readonly float[] HouseRoofColors =
        {
            152, 84, 62,   120, 68, 52,   164, 108, 80,   78, 82, 86,   132, 136, 138,   188, 186, 178,   104, 100, 92,   150, 84, 62,
        };

        // 店の屋根（上から見える平らな鋼板・防水の面）と、正面の煉瓦・塗り壁の色に寄せた明るい面
        private static readonly float[] ShopRoofColors =
        {
            168, 168, 164,   196, 194, 188,   140, 140, 138,   120, 116, 110,   176, 150, 128,   150, 96, 78,   210, 206, 196,
        };

        private static readonly float[] ShedRoofColors =
        {
            190, 194, 198,   152, 162, 174,   174, 152, 130,   212, 212, 206,   120, 140, 132,
        };

        private static readonly float[] CarColors =
        {
            226, 226, 224,   42, 44, 48,   164, 166, 170,   150, 44, 38,   52, 72, 122,   112, 114, 116,   196, 188, 160,
        };

        private readonly int _n;
        private readonly int _pad;
        private readonly int _m;
        private readonly float _cell;
        private readonly float _ox;
        private readonly float _oy;
        private readonly uint _seed;
        private readonly float[] _r;
        private readonly float[] _g;
        private readonly float[] _b;
        private readonly float[] _a;
        private readonly float[] _h;
        // 舗装・屋根など、草が生えない面の割合（色と同じく不透明度を掛けた値）
        private readonly float[] _k;
        private readonly List<Road> _roads;
        // 拡大した地形の水面の割合（川・湖）。木を水の上に立てないために見る。無ければ null
        private readonly float[] _water;
        // この写しが描く行の範囲（両端を含む）。全体を持つ写しは 0 〜 _m - 1
        private readonly int _rowMin;
        private readonly int _rowMax;
        private float _maxHeight;
        // 集めるだけの写し（Collect）では、画素へ描かずに配置を記録する。持ち分は中心がこの範囲にある物
        private List<RegionTownSolid> _solids;
        private List<RegionTownTree> _trees;
        private List<RegionTownParkedCar> _parkedCars;
        private List<RegionStreetFrontage> _streetFrontages;
        private bool _skipParkedCarPaint;
        private bool _skipStreetPaint;
        // 中層棟（Midrise）が出している間だけ立てる。近景の中層棟の部品（View の RegionMidrise）が選ぶ印
        private bool _apartment;
        // 目抜き通りの店（MainStreetBlock）が出している間だけ立てる。正面（通りの側）の向き（東・南の単位ベクトル）を添える
        private bool _shop;
        private float _shopFrontX, _shopFrontY;
        private float _ownMinX, _ownMinY, _ownMaxX, _ownMaxY;

        // 1 本のスレッドが続けて描く行の数。帯が細いほどスレッドの手すきが減るが、物を並べる計算は帯ごとにやり直す
        private const int BandRows = 32;

        /// <summary>
        /// 同じバッファの rowMin〜rowMax 行だけを描く写し。行の帯ごとに別スレッドで描く。
        /// 1 つの画素へ重ねる物と順番は帯に分けても変わらないので、結果は 1 本で描いた時と一致する。
        /// </summary>
        private RegionDevelopmentSiteRendering(RegionDevelopmentSiteRendering whole, int rowMin, int rowMax)
        {
            _n = whole._n;
            _pad = whole._pad;
            _m = whole._m;
            _cell = whole._cell;
            _ox = whole._ox;
            _oy = whole._oy;
            _seed = whole._seed;
            _r = whole._r;
            _g = whole._g;
            _b = whole._b;
            _a = whole._a;
            _h = whole._h;
            _k = whole._k;
            _roads = whole._roads;
            _water = whole._water;
            _skipParkedCarPaint = whole._skipParkedCarPaint;
            _skipStreetPaint = whole._skipStreetPaint;
            _rowMin = rowMin;
            _rowMax = rowMax;
        }

        private RegionDevelopmentSiteRendering(RegionData data, bool allocate = true)
        {
            _roads = new List<Road>();
            _water = data.WaterCoverage;
            _n = data.Resolution;
            _cell = data.CellMeters;
            // 窓の外の建物が窓の中へ落とす影のために、外側へ余白を取る
            _pad = Math.Min(192, (int)Math.Ceiling(150f / _cell));
            _m = _n + _pad * 2;
            _rowMin = 0;
            _rowMax = _m - 1;
            _ox = data.DevelopmentOrigin.X - _pad * _cell;
            _oy = data.DevelopmentOrigin.Y - _pad * _cell;
            _seed = unchecked((uint)data.Spec.Seed * 747796405u + 2891336453u);
            int count = allocate ? _m * _m : 0;
            _r = new float[count];
            _g = new float[count];
            _b = new float[count];
            _a = new float[count];
            _h = new float[count];
            _k = new float[count];
        }

        /// <summary>街区・街路・幹線を描いた RGBA（色は不透明度を掛けた値）。従来の層の上に重ねる。</summary>
        internal static byte[] Draw(RegionData data)
        {
            return Draw(data, null);
        }

        /// <summary>hard があれば、画素ごとの「草が生えない面の割合」（0〜255）も書く。</summary>
        internal static byte[] Draw(RegionData data, byte[] hard, bool skipParkedCarPaint = false, bool skipStreetPaint = false)
        {
            RegionDevelopment plan = data.Development;
            var site = new RegionDevelopmentSiteRendering(data)
            {
                _skipParkedCarPaint = skipParkedCarPaint,
                _skipStreetPaint = skipStreetPaint,
            };
            site.CollectRoads(plan);
            // 街の外の窓（近くに街区も道も無い）は何も描かない
            if (site._roads.Count == 0 && !site.AnyBlockNear(plan)) return new byte[site._n * site._n * 4];
            List<RegionDevelopmentFeature> activeBlocks = site.CollectActiveBlocks(plan);
            // 行の帯に分けて並列に描く（街区 → 道路の順は帯の中で保つ）
            int bands = (site._m + BandRows - 1) / BandRows;
            var tops = new float[bands];
            Parallel.For(0, bands, band =>
            {
                var part = new RegionDevelopmentSiteRendering(site, band * BandRows, Math.Min(site._m, (band + 1) * BandRows) - 1);
                part.DrawBlocks(plan, activeBlocks);
                part.DrawRoads();
                tops[band] = part._maxHeight;
            });
            foreach (float top in tops) site._maxHeight = Math.Max(site._maxHeight, top);
            return site.Resolve(site.CastShadows(), hard);
        }

        /// <summary>
        /// 描く時と同じ展開で、建物・樹木・駐車車両を集める。画素へは描かない。
        /// 中心が [minX, maxX) × [minY, maxY)（東・南の m）にある物だけを入れるので、隣の窓と重複しない。
        /// </summary>
        internal static void Collect(RegionData data, float minX, float minY, float maxX, float maxY,
            List<RegionTownSolid> solids, List<RegionTownTree> trees, List<RegionTownParkedCar> parkedCars = null,
            List<RegionTownProp> streetProps = null, RegionStreetPropRules streetPropRules = null)
        {
            RegionDevelopment plan = data.Development;
            if (plan == null) return;
            var site = new RegionDevelopmentSiteRendering(data, false)
            {
                _solids = solids,
                _trees = trees,
                _parkedCars = parkedCars,
                _ownMinX = minX, _ownMinY = minY, _ownMaxX = maxX, _ownMaxY = maxY,
            };
            // 並木も 3D に立てる（地図には描いてあるのに、1巡目は街区の中の木だけを集めていた）
            site.CollectRoads(plan);
            foreach (Road road in site._roads)
                if (!road.Highway) site.StreetTrees(road);
            // 段9 P3：街路の小物（規則は View が street-props.json から渡す）
            if (streetProps != null && streetPropRules != null) site.StreetProps(plan, streetPropRules, streetProps);
            if (!site.AnyBlockNear(plan)) return;
            site.DrawBlocks(plan);
        }

        private bool Owns(float x, float y)
        {
            return x >= _ownMinX && x < _ownMaxX && y >= _ownMinY && y < _ownMaxY;
        }

        internal static RegionStreetEntrances CollectStreetEntrances(RegionData data, RegionStreetNetwork network,
            float minX, float minY, float maxX, float maxY)
        {
            // 縁石の切り口と敷地端が別チャンクでも、両方から同じ車寄せを見つける。
            const float margin = 18f;
            RegionDevelopment plan = data.Development;
            var site = new RegionDevelopmentSiteRendering(data, false)
            {
                _streetFrontages = new List<RegionStreetFrontage>(),
                _ownMinX = minX - margin, _ownMinY = minY - margin,
                _ownMaxX = maxX + margin, _ownMaxY = maxY + margin,
            };
            foreach (RegionDevelopmentFeature block in plan.Features)
            {
                if (block.Kind != RegionDevelopmentFeatureKind.Block || block.Use != RegionBlockUse.Houses) continue;
                float reach = (block.LengthMeters + block.WidthMeters) * 0.5f;
                if (block.Center.X + reach < site._ownMinX || block.Center.X - reach >= site._ownMaxX ||
                    block.Center.Y + reach < site._ownMinY || block.Center.Y - reach >= site._ownMaxY) continue;
                site.DrawBlock(plan, block);
            }
            if (site._streetFrontages.Count == 0) return null;

            site._trees = new List<RegionTownTree>();
            site.CollectRoads(plan);
            foreach (Road road in site._roads)
                if (!road.Highway) site.StreetTrees(road);
            return RegionStreetEntrances.Build(network, site._streetFrontages, site._trees);
        }

        // ---- 街区 ----

        private bool AnyBlockNear(RegionDevelopment plan)
        {
            foreach (RegionDevelopmentFeature feature in plan.Features)
                if (feature.Kind == RegionDevelopmentFeatureKind.Block && Near(feature.Center, 440f)) return true;
            return false;
        }

        private List<RegionDevelopmentFeature> CollectActiveBlocks(RegionDevelopment plan)
        {
            var list = new List<RegionDevelopmentFeature>();
            foreach (RegionDevelopmentFeature feature in plan.Features)
                if (feature.Kind == RegionDevelopmentFeatureKind.Block &&
                    Near(feature.Center, feature.LengthMeters * 0.5f + feature.WidthMeters * 0.5f + 12f))
                    list.Add(feature);
            return list;
        }

        private void DrawBlocks(RegionDevelopment plan, IReadOnlyList<RegionDevelopmentFeature> blocks = null)
        {
            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++) DrawBlock(plan, blocks[i]);
                return;
            }
            foreach (RegionDevelopmentFeature feature in plan.Features)
                if (feature.Kind == RegionDevelopmentFeatureKind.Block) DrawBlock(plan, feature);
        }

        /// <summary>街区を用途ごとに展開する（段9 の4巡目：豪州・北米の地方都市の型）。</summary>
        private void DrawBlock(RegionDevelopment plan, RegionDevelopmentFeature block)
        {
            float hl = block.LengthMeters * 0.5f;
            float hw = block.WidthMeters * 0.5f;
            // 受け持ちの行に掛からない街区は展開しない（樹冠のはみ出しは 10 m 以内）
            if (!Near(block.Center, hl + hw + 12f)) return;
            Frame f = MakeFrame(block.Center, block.Angle);
            uint key = RegionNoise.Hash((int)Math.Round(block.Center.X), (int)Math.Round(block.Center.Y), _seed);
            switch (block.Use)
            {
                case RegionBlockUse.MainStreet: MainStreetBlock(plan, block, f, hl, hw, key); break;
                case RegionBlockUse.Shops: ShopsBlock(f, hl, hw, key); break;
                case RegionBlockUse.BigBox: BigBoxBlock(f, hl, hw, key); break;
                case RegionBlockUse.Industrial: IndustrialBlock(f, hl, hw, key); break;
                case RegionBlockUse.Park: ParkBlock(f, hl, hw, key); break;
                case RegionBlockUse.School: SchoolBlock(f, hl, hw, key); break;
                case RegionBlockUse.Woodland: WoodlandBlock(f, hl, hw, key); break;
                default: HousesBlock(f, hl, hw, key, Era(plan, block.Center)); break;
            }
        }

        /// <summary>
        /// 住宅地の年代（0 = 中心に近い古い住宅地、1 = 外縁の新しい住宅地）。中心からの距離に、約 800 m の近隣ごとの揺らぎを足す。
        /// 古い住宅地は瓦屋根と大きな庭木、新しい住宅地は鋼板屋根の大きめの家で木が少ない。遠景で町に濃淡が出る。
        /// </summary>
        private float Era(RegionDevelopment plan, RegionPosition center)
        {
            float toPrimary = center.DistanceTo(plan.PrimaryCity) / RegionDevelopmentBuilder.PrimaryRadius;
            float toSecondary = center.DistanceTo(plan.SecondaryCity) / RegionDevelopmentBuilder.SecondaryRadius;
            float wobble = RegionNoise.Hash01((int)Math.Floor(center.X / 805f), (int)Math.Floor(center.Y / 805f), _seed + 61u) - 0.5f;
            return RegionNoise.Clamp01(Math.Min(toPrimary, toSecondary) * 1.15f - 0.1f + wobble * 0.55f);
        }

        /// <summary>
        /// 住宅の街区：宅地を 2 列、背中合わせに並べる。宅地の間口は 15〜21 m、奥行きは街区の半分（約 40 m）。
        /// 家は平屋が多い（寄棟 7 割）。裏庭に庭木・物置・プールを置く。
        /// </summary>
        private void HousesBlock(Frame f, float hl, float hw, uint key, float era)
        {
            if (_streetFrontages == null)
            {
                Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Grass, 112f, 116f, 74f, 0f);
                Fence(f, -hl, 0f, hl, 0f);
            }
            for (int half = 0; half < 2; half++)
            {
                float q0 = half == 0 ? -hw : 0f, q1 = half == 0 ? 0f : hw;
                float u = -hl;
                for (int k = 0; u < hl - 8f; k++)
                {
                    uint lot = key + (uint)(half * 977 + k) * 2654435761u;
                    float w = 15f + 6f * Unit(lot, 1);
                    if (hl - (u + w) < 12f) w = hl - u;
                    if (k > 0 && _streetFrontages == null) Fence(f, u, q0, u, q1);
                    HouseLot(f, u, q0, u + w, q1, half == 0, lot, era);
                    u += w;
                }
            }
        }

        private void HouseLot(Frame f, float p0, float q0, float p1, float q1, bool faceLow, uint lot, float era)
        {
            float frontage = p1 - p0, depth = q1 - q0;
            // 芝の色は宅地ごとに少し変える（乾いた庭・水をやった庭）
            float dry = Unit(lot, 20);
            if (_streetFrontages == null)
                Rect(f, p0 + 0.4f, q0 + 0.4f, p1 - 0.4f, q1 - 0.4f, Surface.Grass, 104f + 26f * dry, 118f + 6f * dry, 66f + 12f * dry, 0f);
            if (Unit(lot, 2) < 0.04f)
            {
                if (_streetFrontages == null) Trees(f, p0, q0, p1, q1, 3, lot + 3u, 3.5f, 2.5f, 4f);
                return;
            }

            float w = Math.Min(frontage - 4.6f, 10.5f + 5.5f * Unit(lot, 3) + 2.5f * era);
            float d = Math.Min(depth - 17f, 11f + 6f * Unit(lot, 4) + 3f * era);
            if (w < 6f || d < 6f) return;
            float setback = 6f + 3f * Unit(lot, 5);
            bool left = Unit(lot, 6) < 0.5f;
            float hu = left ? p0 + 1.2f : p1 - 1.2f - w;
            float hv = faceLow ? q0 + setback : q1 - setback - d;

            // 家の脇の車寄せと車
            float du = left ? p1 - 3.9f : p0 + 0.9f;
            const float driveWidth = 3f;
            if (_streetFrontages != null)
            {
                ToWorld(f, du + driveWidth * 0.5f, faceLow ? q0 : q1, out float x, out float y);
                float sign = faceLow ? 1f : -1f;
                if (Owns(x, y)) _streetFrontages.Add(new RegionStreetFrontage(x, y, -f.Sin * sign, f.Cos * sign, driveWidth));
                return;
            }
            Rect(f, du, faceLow ? q0 : hv + d - 7f, du + driveWidth, faceLow ? hv + 7f : q1, Surface.Paving, 152f, 150f, 144f, 0f);
            if (Unit(lot, 12) < 0.6f)
            {
                ToWorld(f, du + 1.5f, faceLow ? q0 + 4f : q1 - 4f, out float cx, out float cy);
                Car(cx, cy, f.Cos, f.Sin, true, lot + 13u);
            }

            // 古い住宅地は瓦（前の 3 色と最後の 1 色）、新しい住宅地は鋼板（間の 4 色）が多い
            bool metal = Unit(lot, 28) < 0.2f + 0.65f * era;
            int tone = (int)(Unit(lot, 7) * 3.99f);
            int index = metal ? 3 + tone : (tone == 3 ? 7 : tone);
            float r = HouseRoofColors[index * 3], g = HouseRoofColors[index * 3 + 1], b = HouseRoofColors[index * 3 + 2];
            Surface roof = Unit(lot, 8) < 0.7f ? Surface.HipRoof : Surface.GableRoof;
            float height = Unit(lot, 9) < 0.12f ? 7.6f + 1.2f * Unit(lot, 10) : 4.8f + 1.1f * Unit(lot, 10);
            Rect(f, hu, hv, hu + w, hv + d, roof, r, g, b, height);
            // 裏へ伸びる棟（L 字の家）
            if (Unit(lot, 11) < 0.5f)
            {
                float ww = w * (0.45f + 0.15f * Unit(lot, 14));
                float wu = Unit(lot, 15) < 0.5f ? hu : hu + w - ww;
                float wd = 4f + 3f * Unit(lot, 16);
                float wv0 = faceLow ? hv + d : hv - wd;
                Rect(f, wu, wv0, wu + ww, wv0 + wd, roof, r, g, b, height - 0.6f);
            }

            // 裏庭：プール・物置・大きな木
            float y0 = faceLow ? hv + d + 7f : q0 + 0.8f;
            float y1 = faceLow ? q1 - 0.8f : hv - 7f;
            if (y1 - y0 > 8f && Unit(lot, 17) < 0.14f)
            {
                float pu = p0 + 2f + (frontage - 10f) * Unit(lot, 18);
                float pv = y0 + (y1 - y0 - 5f) * 0.5f;
                Rect(f, pu - 0.8f, pv - 0.8f, pu + 8.8f, pv + 5.8f, Surface.Paving, 176f, 172f, 162f, 0f);
                Rect(f, pu, pv, pu + 8f, pv + 4f, Surface.Plain, 66f, 152f, 182f, 0f);
            }
            if (y1 - y0 > 5f && Unit(lot, 21) < 0.45f)
            {
                float gu = Unit(lot, 22) < 0.5f ? p0 + 1f : p1 - 4.2f;
                float gv = faceLow ? y1 - 3.6f : y0;
                Rect(f, gu, gv, gu + 3.2f, gv + 3.6f, Surface.FlatRoof, 150f, 154f, 150f, 2.4f);
            }
            if (y1 - y0 > 4f)
                Trees(f, p0, y0 - 3f, p1, y1, (int)(Unit(lot, 23) * (2.9f - 1.9f * era)), lot + 15u, 3f + 1.6f * (1f - era), 2.2f, 2f * (1f - era));
            if (Unit(lot, 24) < 0.45f - 0.25f * era)
            {
                // 前庭の木：道の側の角
                ToWorld(f, left ? p1 - 6.5f : p0 + 6.5f, faceLow ? q0 + 2.5f : q1 - 2.5f, out float fx, out float fy);
                Tree(fx, fy, 2.8f + 1.8f * Unit(lot, 25), 6f + 4f * Unit(lot, 26), lot + 27u);
            }
        }

        /// <summary>
        /// 目抜き通りの街区：通りの側に、間口 7〜20 m の店を切れ目なく並べる（1〜3 階、平らな屋根）。
        /// 裏は荷さばきの路地と駐車場、ときどきスーパーの大きな棟。
        /// </summary>
        private void MainStreetBlock(RegionDevelopment plan, RegionDevelopmentFeature block, Frame f, float hl, float hw, uint key)
        {
            // 目抜き通りは町の中心を通る。通りの側を v の負の側にそろえる（180 度回す）
            RegionPosition town = block.Center.DistanceTo(plan.PrimaryCity) < block.Center.DistanceTo(plan.SecondaryCity)
                ? plan.PrimaryCity : plan.SecondaryCity;
            ToLocal(f, town.X, town.Y, out _, out float toward);
            if (toward > 0f) f = Turned(Turned(f));

            Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Paving, 158f, 156f, 149f, 0f);
            // 目抜き通りの歩道（車道 20 m ＋ 歩道）は街区の縁から 3 m 入るので、店はその奥から建てる
            float front = -hw + 3.2f;
            float back = front;
            float u = -hl;
            // 通りは枠の v の負の側（枠の v 軸は東・南で (-Sin, Cos)）
            _shop = true;
            _shopFrontX = f.Sin;
            _shopFrontY = -f.Cos;
            for (int k = 0; u < hl - 5f; k++)
            {
                uint shop = key + (uint)k * 7919u;
                float w = 7f + 13f * Unit(shop, 1);
                if (hl - (u + w) < 7f) w = hl - u;
                if (Unit(shop, 2) < 0.08f)
                {
                    // 裏へ抜ける細い通路
                    u += 4f;
                    continue;
                }
                float depth = 20f + 18f * Unit(shop, 3);
                float roll = Unit(shop, 4);
                float height = roll < 0.6f ? 5f + 1.2f * Unit(shop, 5) : (roll < 0.9f ? 8.2f + 1f * Unit(shop, 5) : 11.4f + 1f * Unit(shop, 5));
                Pick(ShopRoofColors, shop, 6, out float r, out float g, out float b);
                Rect(f, u, front, u + w, front + depth, Surface.FlatRoof, r, g, b, height);
                RoofUnits(f, u, front, u + w, front + depth, height, shop + 7u);
                back = Math.Max(back, front + depth);
                u += w;
            }
            _shop = false;

            // 裏：路地（6 m）・駐車場・スーパー
            float lane = back + 1f;
            Rect(f, -hl, lane, hl, lane + 6f, Surface.Asphalt, 84f, 85f, 86f, 0f);
            float rear = lane + 6f;
            if (hw - rear < 14f) return;
            if (Unit(key, 30) < 0.35f && 2f * hl > 90f)
            {
                float sw = 50f + 30f * Unit(key, 31);
                float su = -hl + 4f + (2f * hl - sw - 8f) * Unit(key, 32);
                Parking(f, -hl + 2f, rear + 1f, hl - 2f, hw - 1f, key + 33u);
                Shed(f, su, rear + 2f, su + sw, hw - 3f, key + 34u);
            }
            else
            {
                Parking(f, -hl + 2f, rear + 1f, hl - 2f, hw - 1f, key + 35u);
                Trees(f, -hl + 2f, hw - 6f, hl - 2f, hw - 0.5f, 7, key + 36u, 3f, 2f, 3f);
            }
        }

        /// <summary>中心の周りの街区：両側の通りに沿って店と事務所、真ん中に駐車場。ときどき中層の集合住宅。</summary>
        private void ShopsBlock(Frame f, float hl, float hw, uint key)
        {
            if (Unit(key, 1) < 0.25f)
            {
                Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Grass, 96f, 116f, 66f, 0f);
                Trees(f, -hl, -hw, hl, hw, 16, key + 13u, 3.2f, 2.6f, 3f);
                Midrise(f, -hl + 8f, -hw + 6f, hl - 8f, hw - 6f, 0.5f, key);
                return;
            }
            Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Paving, 156f, 154f, 147f, 0f);
            Row(f, -hl + 2f, -hw + 1.5f, hl - 2f, -hw + 21f, 0.62f, key + 41u);
            Row(f, -hl + 2f, hw - 21f, hl - 2f, hw - 1.5f, 0.62f, key + 43u);
            Parking(f, -hl + 2f, -hw + 23f, hl - 2f, hw - 23f, key + 45u);
        }

        /// <summary>大型店：街区の奥に大きな棟、手前を駐車場。縁に木を並べる。</summary>
        private void BigBoxBlock(Frame f, float hl, float hw, uint key)
        {
            Parking(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, key + 3u);
            float sw = Math.Min(2f * hl - 10f, 80f + 60f * Unit(key, 1));
            float sd = Math.Min(2f * hw - 16f, 48f + 22f * Unit(key, 2));
            float su = -hl + 5f + (2f * hl - 10f - sw) * Unit(key, 4);
            bool far = Unit(key, 5) < 0.5f;
            float sv = far ? hw - 4f - sd : -hw + 4f;
            Shed(f, su, sv, su + sw, sv + sd, key);
            Trees(f, -hl, far ? -hw : hw - 4f, hl, far ? -hw + 4f : hw, 10, key + 7u, 3f, 2f, 3f);
        }

        /// <summary>工場・倉庫：敷地を 2〜4 に割り、それぞれに棟と作業場。</summary>
        private void IndustrialBlock(Frame f, float hl, float hw, uint key)
        {
            Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Dirt, 150f, 140f, 118f, 0f);
            int parts = 2 + (int)(Unit(key, 1) * 2.99f);
            float pw = 2f * hl / parts;
            for (int k = 0; k < parts; k++)
            {
                uint yard = key + (uint)k * 3301u;
                float u0 = -hl + k * pw, u1 = u0 + pw;
                Rect(f, u0 + 1f, -hw + 1f, u1 - 1f, hw - 1f, Surface.Paving, 146f, 144f, 138f, 0f);
                if (k > 0) Fence(f, u0, -hw, u0, hw);
                float sd = (2f * hw - 8f) * (0.5f + 0.35f * Unit(yard, 2));
                float sv = Unit(yard, 3) < 0.5f ? -hw + 3f : hw - 3f - sd;
                Shed(f, u0 + 4f, sv, u1 - 4f, sv + sd, yard);
                float lot = sv < 0f ? sv + sd + 3f : -hw + 3f;
                float lotEnd = sv < 0f ? hw - 2f : sv - 3f;
                if (lotEnd - lot > 17f) Parking(f, u0 + 3f, lot, u1 - 3f, lotEnd, yard + 5u);
            }
        }

        /// <summary>公園：楕円の運動場（豪州の oval）と周りの並木、更衣棟と小さな駐車場。</summary>
        private void ParkBlock(Frame f, float hl, float hw, uint key)
        {
            Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Grass, 96f, 126f, 68f, 0f);
            if (hw > 60f)
            {
                float ovalW = Math.Min(2f * hw - 44f, 128f);
                float ovalL = Math.Min(2f * hl - 26f, 158f);
                float reach = Math.Max(0f, (ovalL - ovalW) * 0.5f);
                ToWorld(f, -reach, 0f, out float ax, out float ay);
                ToWorld(f, reach, 0f, out float bx, out float by);
                Capsule(ax, ay, bx, by, ovalW + 2f, 226f, 228f, 222f, 0.9f, 0f, false, 0f);
                Capsule(ax, ay, bx, by, ovalW, 112f, 148f, 70f, 1f, 0f, true, 0f);
                // 中央の打席（土の帯）
                Rect(f, -10f, -1.6f, 10f, 1.6f, Surface.Dirt, 176f, 160f, 120f, 0f);
                // 更衣棟と駐車場
                Rect(f, -14f, hw - 15f, 14f, hw - 5f, Surface.HipRoof, 140f, 142f, 138f, 4.6f);
                Parking(f, 20f, hw - 22f, Math.Min(hl - 4f, 70f), hw - 3f, key + 5u);
                PerimeterTrees(f, hl, hw, key + 9u, 0.7f);
            }
            else
            {
                // 小さな公園：小道と木立
                ToWorld(f, -hl + 4f, -hw + 4f, out float ax, out float ay);
                ToWorld(f, hl - 4f, hw - 4f, out float bx, out float by);
                Capsule(ax, ay, bx, by, 2.4f, 178f, 166f, 138f, 0.85f, 0f);
                Trees(f, -hl, -hw, hl, hw, (int)(hl * hw / 60f), key + 31u, 4f, 3f, 5f);
            }
        }

        /// <summary>学校：平屋の校舎を片側に、反対側に運動場とコート。</summary>
        private void SchoolBlock(Frame f, float hl, float hw, uint key)
        {
            Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Grass, 104f, 124f, 72f, 0f);
            bool merged = hw > 60f;
            float split = merged ? 0f : hw - 2f;
            // 校舎：3〜5 棟の長い平屋を、駐車場の奥に 2 列ずつ並べる
            int wings = 3 + (int)(Unit(key, 1) * 2.99f);
            for (int k = 0; k < wings; k++)
            {
                uint wing = key + (uint)k * 1597u;
                float len = 30f + 30f * Unit(wing, 1);
                float u0 = k % 2 == 0 ? -hl + 6f : hl - 6f - len;
                float v0 = -hw + 19f + (k / 2) * 17f;
                if (v0 + 11f > split - 2f) break;
                Pick(HouseRoofColors, wing, 2, out float r, out float g, out float b);
                Rect(f, u0, v0, u0 + len, v0 + 11f, Unit(wing, 3) < 0.5f ? Surface.HipRoof : Surface.GableRoof, r, g, b, 4.8f);
            }
            Parking(f, -hl + 3f, -hw + 2f, -hl + 3f + Math.Min(60f, hl), -hw + 16f, key + 3u);
            // 運動場・コート
            if (merged)
            {
                Rect(f, -hl + 10f, split + 6f, hl - 46f, hw - 8f, Surface.Grass, 116f, 146f, 72f, 0f);
                for (int c = 0; c < 2; c++)
                    Rect(f, hl - 40f, split + 8f + c * 22f, hl - 10f, split + 26f + c * 22f, Surface.Plain, 72f, 118f, 96f, 0f);
            }
            PerimeterTrees(f, hl, hw, key + 11u, 0.45f);
        }

        /// <summary>水辺の林の帯：乾いた草の上に大きな木（川沿いのユーカリの林に寄せる）。</summary>
        private void WoodlandBlock(Frame f, float hl, float hw, uint key)
        {
            Rect(f, -hl - Verge, -hw - Verge, hl + Verge, hw + Verge, Surface.Grass, 128f, 124f, 82f, 0f);
            Trees(f, -hl - 6f, -hw - 6f, hl + 6f, hw + 6f, (int)(hl * hw / 42f), key + 3u, 4.5f, 4f, 7f);
        }

        /// <summary>敷地の縁に沿って、間を少し空けながら大きな木を並べる。</summary>
        private void PerimeterTrees(Frame f, float hl, float hw, uint key, float chance)
        {
            int index = 0;
            for (int side = 0; side < 4; side++)
            {
                bool alongU = side < 2;
                float length = alongU ? 2f * hl - 8f : 2f * hw - 8f;
                for (float s = 0f; s <= length; s += 11f, index++)
                {
                    uint tree = key + (uint)index * 613u;
                    if (Unit(tree, 1) > chance) continue;
                    float a = (alongU ? -hl : -hw) + 4f + s;
                    float b = (side % 2 == 0 ? -1f : 1f) * ((alongU ? hw : hl) - 4.5f);
                    ToWorld(f, alongU ? a : b, alongU ? b : a, out float x, out float y);
                    Tree(x, y, 4f + 2.6f * Unit(tree, 2), 10f + 7f * Unit(tree, 3), tree);
                }
            }
        }

        /// <summary>帯の長い辺に沿って、間を空けながら低い建物を並べる。</summary>
        private void Row(Frame f, float u0, float v0, float u1, float v1, float mix, uint key)
        {
            if (v1 - v0 > u1 - u0)
            {
                f = Turned(f);
                float t = u0; u0 = v0; v0 = -u1; u1 = v1; v1 = -t;
            }
            float room = v1 - v0;
            if (room < 11f || u1 - u0 < 14f) return;
            float u = u0;
            for (int k = 0; u + 12f <= u1; k++)
            {
                uint building = key + (uint)k * 4099u;
                float w = Math.Min(u1 - u, 14f + 22f * Unit(building, 1));
                if (u1 - (u + w) < 12f) w = u1 - u;
                if (Unit(building, 2) < 0.84f)
                {
                    float depth = Math.Min(room, 11f + 12f * Unit(building, 3));
                    float b0 = Unit(building, 4) < 0.5f ? v0 : v1 - depth;
                    Pick(FlatRoofColors, building, 5, out float r, out float g, out float b);
                    float height = 7f + 26f * Unit(building, 6) * (1.2f - mix);
                    Rect(f, u, b0, u + w, b0 + depth, Surface.FlatRoof, r, g, b, height);
                    RoofUnits(f, u, b0, u + w, b0 + depth, height, building + 7u);
                }
                u += w + 3f + 4f * Unit(building, 8);
            }
        }

        /// <summary>
        /// 板状の中層棟。階は 3 m で、中心の側ほど高い（外側の住宅地では 3〜5 階）。
        /// 長い棟は切れ目を入れて分ける（1巡目は 14〜36 m の切れ目の無い板が住宅地に立ち、縮尺が合わなかった）。
        /// </summary>
        private void Midrise(Frame f, float u0, float v0, float u1, float v1, float mix, uint key)
        {
            float inner = 1f - RegionNoise.Clamp01((mix - 0.34f) / 0.34f);
            float d = v1 - v0;
            int bars = Math.Max(1, Math.Min(3, (int)((d + 12f) / 32f)));
            float depth = Math.Min(16f, d / bars - 2f);
            float pitch = bars > 1 ? (d - depth) / (bars - 1) : 0f;
            _apartment = true;
            for (int k = 0; k < bars; k++)
            {
                float b0 = bars > 1 ? v0 + pitch * k : v0 + (d - depth) * 0.5f;
                uint barKey = key + (uint)k * 101u;
                Pick(FlatRoofColors, barKey, 4, out float r, out float g, out float b);
                int storeys = 3 + (int)(Unit(barKey, 5) * (2.99f + 5f * inner));
                float height = storeys * 3f + 1.2f;
                bool split = u1 - u0 > 46f && Unit(barKey, 6) < 0.85f;
                if (split)
                {
                    float cut = u0 + (u1 - u0) * (0.4f + 0.2f * Unit(barKey, 7));
                    Rect(f, u0, b0, cut - 4.5f, b0 + depth, Surface.FlatRoof, r, g, b, height);
                    RoofUnits(f, u0, b0, cut - 4.5f, b0 + depth, height, barKey + 8u);
                    Rect(f, cut + 4.5f, b0, u1, b0 + depth, Surface.FlatRoof, r, g, b, height - 3f);
                    RoofUnits(f, cut + 4.5f, b0, u1, b0 + depth, height - 3f, barKey + 9u);
                }
                else
                {
                    Rect(f, u0, b0, u1, b0 + depth, Surface.FlatRoof, r, g, b, height);
                    RoofUnits(f, u0, b0, u1, b0 + depth, height, barKey + 8u);
                }
            }
            _apartment = false;
        }

        private void Fence(Frame f, float ua, float va, float ub, float vb)
        {
            ToWorld(f, ua, va, out float ax, out float ay);
            ToWorld(f, ub, vb, out float bx, out float by);
            Capsule(ax, ay, bx, by, 0.5f, 70f, 84f, 58f, 0.55f, 0f, false, 0f);
        }

        private void Shed(Frame f, float u0, float v0, float u1, float v1, uint key)
        {
            Pick(ShedRoofColors, key, 4, out float r, out float g, out float b);
            float height = 9f + 4f * Unit(key, 5);
            Rect(f, u0, v0, u1, v1, Surface.RibbedRoof, r, g, b, height);
            // 明かり取りの列
            for (float v = v0 + 9f; v < v1 - 8f; v += 13f)
            for (float u = u0 + 8f; u < u1 - 9f; u += 11f)
                Rect(f, u, v, u + 3.2f, v + 1.3f, Surface.Plain, 222f, 230f, 234f, height + 0.2f);
            RoofUnits(f, u0, v0, u1, v1, height, key + 6u);
        }

        /// <summary>平らな屋根の上の設備（空調機・塔屋）。</summary>
        private void RoofUnits(Frame f, float u0, float v0, float u1, float v1, float height, uint key)
        {
            float w = u1 - u0 - 6f;
            float d = v1 - v0 - 6f;
            if (w < 4f || d < 4f) return;
            int count = Math.Max(2, Math.Min(16, (int)(w * d / 260f)));
            for (int k = 0; k < count; k++)
            {
                uint unit = key + (uint)k * 7919u;
                float sw = 1.6f + 3.6f * Unit(unit, 1);
                float sd = 1.6f + 2.8f * Unit(unit, 2);
                float su = u0 + 3f + (w - sw) * Unit(unit, 3);
                float sv = v0 + 3f + (d - sd) * Unit(unit, 4);
                float tone = Unit(unit, 5);
                float c = tone < 0.4f ? 98f : (tone < 0.75f ? 206f : 134f);
                Rect(f, su, sv, su + sw, sv + sd, Surface.Plain, c, c + 1f, c + 3f, height + 1.6f + 2.4f * Unit(unit, 6));
            }
        }

        private void Parking(Frame f, float u0, float v0, float u1, float v1, uint key)
        {
            Rect(f, u0, v0, u1, v1, Surface.Asphalt, 70f, 72f, 75f, 0f);
            float occupancy = 0.25f + 0.55f * Unit(key, 20);
            // 車室 5 m・通路 6.5 m・車室 5 m を 1 組として、v の向きに並べる
            for (float v = v0 + 2f; v + 16.5f <= v1 - 1f; v += 16.5f)
            for (int side = 0; side < 2; side++)
            {
                float s0 = side == 0 ? v : v + 11.5f;
                int index = 0;
                for (float u = u0 + 2.5f; u + 2.6f <= u1 - 2f; u += 2.6f, index++)
                {
                    ToWorld(f, u, s0, out float ax, out float ay);
                    ToWorld(f, u, s0 + 5f, out float bx, out float by);
                    Capsule(ax, ay, bx, by, 0.26f, 214f, 214f, 208f, 0.8f, 0f);
                    uint stall = key + (uint)(index * 131 + side * 17) + (uint)(int)(v - v0) * 977u;
                    if (Unit(stall, 1) > occupancy) continue;
                    ToWorld(f, u + 1.3f, s0 + 2.5f, out float cx, out float cy);
                    Car(cx, cy, f.Cos, f.Sin, true, stall);
                }
            }
        }

        // ---- 道路 ----

        private void CollectRoads(RegionDevelopment plan)
        {
            foreach (var street in plan.Streets)
                AddRoad(street.Start, street.End, street.Width, false, true);
            for (int i = 1; i < plan.Highway.Count; i++)
                AddRoad(plan.Highway[i - 1], plan.Highway[i], 38f, true);
            for (int i = 1; i < plan.AirportAccess.Count; i++)
                AddRoad(plan.AirportAccess[i - 1], plan.AirportAccess[i], 20f, false);
        }

        private void AddRoad(RegionPosition a, RegionPosition b, float width, bool highway, bool street = false)
        {
            float margin = 60f;
            float size = _m * _cell;
            if (Math.Max(a.X, b.X) < _ox - margin || Math.Min(a.X, b.X) > _ox + size + margin ||
                Math.Max(a.Y, b.Y) < _oy - margin || Math.Min(a.Y, b.Y) > _oy + size + margin) return;
            _roads.Add(new Road { A = a, B = b, Width = width, Highway = highway, Street = street });
        }

        private void DrawRoads()
        {
            // この帯の縦範囲から十分に離れた道は描く物が無いのでスキップする
            var bandRoads = new List<Road>(_roads.Count);
            float bandMinY = _oy + _rowMin * _cell - 60f;
            float bandMaxY = _oy + (_rowMax + 1) * _cell + 60f;
            foreach (Road road in _roads)
                if (Math.Max(road.A.Y, road.B.Y) >= bandMinY && Math.Min(road.A.Y, road.B.Y) <= bandMaxY)
                    bandRoads.Add(road);
            if (bandRoads.Count == 0) return;

            // 路肩・歩道 → 路面 → 線 → 車と並木 の順に、全部の道で 1 段ずつ描く（交差点で下の段が上に出ない）
            // 幹線は街区の上を通るので、両脇を草の法面で覆ってから路肩を敷く
            // 立体の街路を置く近景では街路の面・線・車を塗らない（並木は残す）。2 m の画素でにじんだ歩道の色が、
            // 立体の歩道の外に淡い帯として出ていた（2026-12-09）
            var painted = new List<Road>(bandRoads.Count);
            foreach (Road road in bandRoads)
                if (!(_skipStreetPaint && road.Street)) painted.Add(road);
            foreach (Road road in painted)
                if (road.Highway) Capsule(road.A.X, road.A.Y, road.B.X, road.B.Y, road.Width + 36f, 104f, 110f, 70f, 1f, 0f, true, 0f);
            foreach (Road road in painted)
            {
                if (road.Highway) Capsule(road.A.X, road.A.Y, road.B.X, road.B.Y, road.Width + 7f, 124f, 124f, 114f, 1f, 0f);
                else Capsule(road.A.X, road.A.Y, road.B.X, road.B.Y, road.Width + 6f, 156f, 154f, 147f, 1f, 0f);
            }
            foreach (Road road in painted)
                Capsule(road.A.X, road.A.Y, road.B.X, road.B.Y, road.Width, 74f, 76f, 79f, 1f, 0f, true);
            foreach (Road road in painted) Markings(road);
            foreach (Road road in painted) Traffic(road);
            foreach (Road road in bandRoads)
                if (!road.Highway) StreetTrees(road);
        }

        private void Markings(Road road)
        {
            float dx = road.B.X - road.A.X, dy = road.B.Y - road.A.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 1f) return;
            float ux = dx / length, uy = dy / length;
            float nx = -uy, ny = ux;
            if (road.Highway)
            {
                // 中央の分離帯、両端の実線、片側 3 本の破線
                Capsule(road.A.X, road.A.Y, road.B.X, road.B.Y, 1.6f, 150f, 150f, 144f, 1f, 0f);
                for (int side = -1; side <= 1; side += 2)
                {
                    float edge = side * (road.Width * 0.5f - 1.6f);
                    Capsule(road.A.X + nx * edge, road.A.Y + ny * edge, road.B.X + nx * edge, road.B.Y + ny * edge, 0.3f, 222f, 222f, 216f, 0.8f, 0f);
                    for (int lane = 1; lane <= 3; lane++)
                        Dashes(road, ux, uy, nx, ny, length, side * (1.6f + lane * 3.7f), 6f, 12f);
                }
            }
            else if (road.Width > 20f)
            {
                Capsule(road.A.X, road.A.Y, road.B.X, road.B.Y, 0.5f, 204f, 176f, 70f, 0.85f, 0f);
                Dashes(road, ux, uy, nx, ny, length, road.Width * 0.25f, 4f, 9f);
                Dashes(road, ux, uy, nx, ny, length, -road.Width * 0.25f, 4f, 9f);
            }
            else
            {
                Dashes(road, ux, uy, nx, ny, length, 0f, 3f, 9f);
            }
        }

        private void Dashes(Road road, float ux, float uy, float nx, float ny, float length, float offset, float dash, float period)
        {
            float ox = road.A.X + nx * offset, oy = road.A.Y + ny * offset;
            for (float s = 2f; s + dash < length; s += period)
            {
                float ax = ox + ux * s, ay = oy + uy * s;
                if (!InBuffer(ax, ay, 12f)) continue;
                Capsule(ax, ay, ax + ux * dash, ay + uy * dash, 0.3f, 222f, 222f, 216f, 0.8f, 0f);
            }
        }

        private void Traffic(Road road)
        {
            float dx = road.B.X - road.A.X, dy = road.B.Y - road.A.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 20f) return;
            float ux = dx / length, uy = dy / length;
            uint key = RegionNoise.Hash((int)road.A.X, (int)road.A.Y, _seed + 71u) ^ RegionNoise.Hash((int)road.B.X, (int)road.B.Y, _seed + 73u);
            int lanes = road.Highway ? 3 : 1;
            for (int side = -1; side <= 1; side += 2)
            for (int lane = 0; lane < lanes; lane++)
            {
                float offset = road.Highway ? side * (3.4f + lane * 3.7f) : side * road.Width * 0.24f;
                uint laneKey = key + (uint)(side + 2) * 31u + (uint)lane * 57u;
                float s = 6f + 40f * Unit(laneKey, 0);
                for (int k = 1; s < length - 6f; k++)
                {
                    float cx = road.A.X + ux * s - uy * offset;
                    float cy = road.A.Y + uy * s + ux * offset;
                    if (InBuffer(cx, cy, 6f)) Car(cx, cy, ux, uy, false, laneKey + (uint)k * 193u);
                    s += (road.Highway ? 18f : 14f) + (road.Highway ? 90f : 70f) * Unit(laneKey, k);
                }
            }
        }

        private void StreetTrees(Road road)
        {
            float dx = road.B.X - road.A.X, dy = road.B.Y - road.A.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 20f) return;
            float ux = dx / length, uy = dy / length;
            uint key = RegionNoise.Hash((int)road.A.X, (int)road.A.Y, _seed + 83u) ^ RegionNoise.Hash((int)road.B.X, (int)road.B.Y, _seed + 89u);
            for (int side = -1; side <= 1; side += 2)
            {
                // 区画道路は歩道の外の芝の帯に 18 m おき、集散路・目抜き通りは 12 m おき
                bool local = road.Width < 12f;
                float offset = side * (road.Width * 0.5f + (local ? 4.5f : 7.5f));
                float spacing = local ? 18f : 12f;
                int index = 0;
                for (float s = 9f; s < length - 9f; s += spacing, index++)
                {
                    uint tree = key + (uint)(index * 2 + side + 1) * 613u;
                    if (Unit(tree, 1) < (local ? 0.4f : 0.22f)) continue;
                    float cx = road.A.X + ux * (s + 3f * Unit(tree, 2)) - uy * offset;
                    float cy = road.A.Y + uy * (s + 3f * Unit(tree, 2)) + ux * offset;
                    if (!InBuffer(cx, cy, 8f) || OnRoad(cx, cy, 4.5f)) continue;
                    Tree(cx, cy, 3.2f + 2f * Unit(tree, 3), 7f + 6f * Unit(tree, 4), tree);
                }
            }
        }

        private bool OnRoad(float x, float y, float clearance)
        {
            foreach (Road road in _roads)
            {
                float dx = road.B.X - road.A.X, dy = road.B.Y - road.A.Y;
                float t = RegionNoise.Clamp01(((x - road.A.X) * dx + (y - road.A.Y) * dy) / Math.Max(1f, dx * dx + dy * dy));
                float px = x - road.A.X - dx * t, py = y - road.A.Y - dy * t;
                float limit = road.Width * 0.5f + clearance;
                if (px * px + py * py < limit * limit) return true;
            }
            return false;
        }

        // ---- 小さな物 ----

        /// <param name="tall">木の高さに足す m（裏庭の大木・水辺の林は高い）。</param>
        private void Trees(Frame f, float u0, float v0, float u1, float v1, int count, uint key, float radius, float spread, float tall = 0f)
        {
            if (u1 - u0 < 6f || v1 - v0 < 6f) return;
            for (int k = 0; k < count; k++)
            {
                uint tree = key + (uint)k * 3571u;
                ToWorld(f, u0 + 2.5f + (u1 - u0 - 5f) * Unit(tree, 1), v0 + 2.5f + (v1 - v0 - 5f) * Unit(tree, 2), out float x, out float y);
                Tree(x, y, radius + spread * Unit(tree, 3), 4.5f + 7f * Unit(tree, 4) + tall, tree);
            }
        }

        private void Tree(float wx, float wy, float radius, float height, uint key)
        {
            // 川沿いの林でも、川の水面の上には木を立てない
            if (_water != null && Wet(wx, wy, radius * 0.6f)) return;
            if (_trees != null)
            {
                if (Owns(wx, wy)) _trees.Add(new RegionTownTree { X = wx, Y = wy, Radius = radius, Height = height, Key = key });
                return;
            }
            int x0 = PixelFloor(wx - radius - _cell, _ox), x1 = PixelCeil(wx + radius + _cell, _ox);
            int y0 = RowFloor(wy - radius - _cell), y1 = RowCeil(wy + radius + _cell);
            float phase = Unit(key, 5) * 6.2832f;
            float tone = Unit(key, 6);
            float r = 46f + 26f * tone, g = 80f + 26f * tone, b = 38f + 16f * tone;
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = _ox + (x + 0.5f) * _cell - wx;
                float dy = _oy + (y + 0.5f) * _cell - wy;
                float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                // 樹冠の縁を少し波打たせる
                float edge = radius * (0.86f + 0.14f * (float)Math.Sin(Math.Atan2(dy, dx) * 5f + phase));
                float coverage = RegionNoise.Clamp01(0.5f + (edge - distance) / _cell);
                if (coverage <= 0f) continue;
                // 太陽の側を明るく、葉のかたまりごとに明暗を付ける
                float lit = (dx * SunX + dy * SunY) / radius;
                float clump = RegionNoise.Hash01((int)Math.Floor((wx + dx) * 0.9f), (int)Math.Floor((wy + dy) * 0.9f), key) - 0.5f;
                float shade = 0.92f + 0.24f * lit + 0.3f * clump;
                Put(x, y, r * shade, g * shade, b * shade, coverage, height, 0f);
            }
        }

        private void Car(float wx, float wy, float alongX, float alongY, bool acrossFrame, uint key)
        {
            // acrossFrame: 駐車場では車室の向き（枠の v）に沿って停める
            Frame f;
            f.Ox = wx;
            f.Oy = wy;
            f.Cos = acrossFrame ? -alongY : alongX;
            f.Sin = acrossFrame ? alongX : alongY;
            if (_solids != null)
            {
                if (acrossFrame && _parkedCars != null && Owns(wx, wy))
                    _parkedCars.Add(new RegionTownParkedCar { X = wx, Y = wy, Cos = f.Cos, Sin = f.Sin, Key = key });
                return;
            }
            if (acrossFrame && _skipParkedCarPaint) return;
            Pick(CarColors, key, 2, out float r, out float g, out float b);
            Rect(f, -2.2f, -0.95f, 2.2f, 0.95f, Surface.Plain, r, g, b, 1.4f);
            Rect(f, -1.1f, -0.78f, 0.9f, 0.78f, Surface.Plain, 36f, 41f, 50f, 1.5f);
        }

        // ---- 描画の基本 ----

        private void Rect(Frame f, float u0, float v0, float u1, float v1, Surface surface, float r, float g, float b, float height)
        {
            if (u1 - u0 < 0.05f || v1 - v0 < 0.05f) return;
            if (_solids != null)
            {
                // 屋根の付いた面だけが建物（車・屋上の設備・明かり取りは入れない）
                if (surface < Surface.FlatRoof || height < 2f) return;
                ToWorld(f, (u0 + u1) * 0.5f, (v0 + v1) * 0.5f, out float wx, out float wy);
                if (!Owns(wx, wy)) return;
                bool longU = u1 - u0 >= v1 - v0;
                // 長い辺を U にそろえる（棟は U に沿う）
                _solids.Add(new RegionTownSolid
                {
                    X = wx, Y = wy,
                    HalfU = (longU ? u1 - u0 : v1 - v0) * 0.5f,
                    HalfV = (longU ? v1 - v0 : u1 - u0) * 0.5f,
                    Cos = longU ? f.Cos : -f.Sin,
                    Sin = longU ? f.Sin : f.Cos,
                    Height = height,
                    Apartment = _apartment,
                    Shop = _shop,
                    FrontX = _shop ? _shopFrontX : 0f,
                    FrontY = _shop ? _shopFrontY : 0f,
                    Roof = surface == Surface.GableRoof ? RegionTownRoof.Gable
                        : surface == Surface.HipRoof ? RegionTownRoof.Hip
                        : surface == Surface.RibbedRoof ? RegionTownRoof.Ribbed : RegionTownRoof.Flat,
                    R = ToByte(r), G = ToByte(g), B = ToByte(b),
                });
                return;
            }
            ToWorld(f, u0, v0, out float ax, out float ay);
            ToWorld(f, u1, v0, out float bx, out float by);
            ToWorld(f, u1, v1, out float cx, out float cy);
            ToWorld(f, u0, v1, out float dx, out float dy);
            int x0 = PixelFloor(Math.Min(Math.Min(ax, bx), Math.Min(cx, dx)), _ox);
            int x1 = PixelCeil(Math.Max(Math.Max(ax, bx), Math.Max(cx, dx)), _ox);
            int y0 = RowFloor(Math.Min(Math.Min(ay, by), Math.Min(cy, dy)));
            int y1 = RowCeil(Math.Max(Math.Max(ay, by), Math.Max(cy, dy)));
            if (x0 > x1 || y0 > y1) return;

            // 枠の座標での太陽の向き（屋根の面の明暗に使う）
            float sunU = SunX * f.Cos + SunY * f.Sin;
            float sunV = SunY * f.Cos - SunX * f.Sin;
            float uc = (u0 + u1) * 0.5f, vc = (v0 + v1) * 0.5f;
            bool alongU = u1 - u0 >= v1 - v0;
            // 4 つの標本は、枠の座標で画素の中心から最大 0.354 セルしか離れない。中心が縁からそれより遠ければ、
            // 標本を取らなくても「全部入る」「全部外れる」が決まる（0.05 m は、大きな座標の丸めの分の余裕）
            float rim = 0.36f * _cell + 0.05f;
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float wx = _ox + (x + 0.5f) * _cell;
                float wy = _oy + (y + 0.5f) * _cell;
                ToLocal(f, wx, wy, out float u, out float v);
                if (u < u0 - rim || u > u1 + rim || v < v0 - rim || v > v1 + rim) continue;
                int hits = 4;
                if (u < u0 + rim || u > u1 - rim || v < v0 + rim || v > v1 - rim)
                {
                    hits = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        ToLocal(f, _ox + (x + 0.25f + 0.5f * (s & 1)) * _cell, _oy + (y + 0.25f + 0.5f * (s >> 1)) * _cell, out float su, out float sv);
                        if (su >= u0 && su <= u1 && sv >= v0 && sv <= v1) hits++;
                    }
                    if (hits == 0) continue;
                }

                float grain = RegionNoise.Hash01((int)Math.Floor(wx * 1.7f), (int)Math.Floor(wy * 1.7f), _seed + 5u) - 0.5f;
                float mul = 1f, add = 0f;
                switch (surface)
                {
                    case Surface.Plain:
                        add = grain * 6f;
                        break;
                    case Surface.Asphalt:
                        add = grain * 9f + RegionNoise.Fbm(wx * 0.05f, wy * 0.05f, 2, _seed + 7u) * 7f;
                        break;
                    case Surface.Paving:
                        add = grain * 7f + RegionNoise.Fbm(wx * 0.04f, wy * 0.04f, 2, _seed + 9u) * 5f;
                        break;
                    case Surface.Grass:
                        mul = 1f + 0.17f * RegionNoise.Fbm(wx * 0.035f, wy * 0.035f, 3, _seed + 11u);
                        add = grain * 14f;
                        break;
                    case Surface.Dirt:
                        mul = 1f + 0.14f * RegionNoise.Fbm(wx * 0.05f, wy * 0.05f, 3, _seed + 13u);
                        add = grain * 10f;
                        break;
                    case Surface.FlatRoof:
                    {
                        mul = 1f + 0.05f * RegionNoise.Fbm(wx * 0.08f, wy * 0.08f, 2, _seed + 15u);
                        add = grain * 5f;
                        // 縁の立ち上がりは明るく、太陽の側の縁の内側には立ち上がりの影が落ちる
                        float edgeU = Math.Min(u - u0, u1 - u), edgeV = Math.Min(v - v0, v1 - v);
                        if (Math.Min(edgeU, edgeV) < 0.7f) mul *= 1.1f;
                        else
                        {
                            float nearU = u - u0 < u1 - u ? -sunU : sunU;
                            float nearV = v - v0 < v1 - v ? -sunV : sunV;
                            if ((edgeU < 2.1f && nearU > 0.2f) || (edgeV < 2.1f && nearV > 0.2f)) mul *= 0.74f;
                        }
                        break;
                    }
                    case Surface.GableRoof:
                    {
                        float side = alongU ? v - vc : u - uc;
                        float lit = (side > 0f ? 1f : -1f) * (alongU ? sunV : sunU);
                        mul = 1f + 0.24f * lit;
                        if (Math.Abs(side) < 0.32f) mul *= 0.84f;
                        add = grain * 8f;
                        break;
                    }
                    case Surface.HipRoof:
                    {
                        float edgeU = Math.Min(u - u0, u1 - u), edgeV = Math.Min(v - v0, v1 - v);
                        float lit = edgeV <= edgeU ? (v > vc ? sunV : -sunV) : (u > uc ? sunU : -sunU);
                        mul = 1f + 0.24f * lit;
                        if (Math.Abs(edgeU - edgeV) < 0.3f) mul *= 0.87f;
                        add = grain * 8f;
                        break;
                    }
                    case Surface.RibbedRoof:
                        mul = 1f + 0.045f * (float)Math.Sin((alongU ? u : v) * 2.6f);
                        add = grain * 4f;
                        break;
                }
                Put(x, y, r * mul + add, g * mul + add, b * mul + add, hits * 0.25f, height, surface == Surface.Grass ? 0f : 1f);
            }
        }

        private void Capsule(float ax, float ay, float bx, float by, float width, float r, float g, float b, float opacity, float height, bool textured = false, float hard = 1f)
        {
            if (_solids != null) return;
            float radius = width * 0.5f;
            float dx = bx - ax, dy = by - ay;
            float lengthSquared = dx * dx + dy * dy;
            int x0 = PixelFloor(Math.Min(ax, bx) - radius - _cell, _ox), x1 = PixelCeil(Math.Max(ax, bx) + radius + _cell, _ox);
            int y0 = RowFloor(Math.Min(ay, by) - radius - _cell), y1 = RowCeil(Math.Max(ay, by) + radius + _cell);
            // 斜めの長い線は、行ごとに線の近くの列だけを見る（線から radius + 0.5 セルより遠い画素は何も描かない）
            float span = Math.Abs(dy) > 0.001f ? (radius + _cell) * (float)Math.Sqrt(lengthSquared) / Math.Abs(dy) + _cell : float.MaxValue;
            for (int y = y0; y <= y1; y++)
            {
                int rowX0 = x0, rowX1 = x1;
                if (span < (x1 - x0) * _cell)
                {
                    float onLine = ax + (_oy + (y + 0.5f) * _cell - ay) * dx / dy;
                    rowX0 = Math.Max(x0, PixelFloor(onLine - span, _ox));
                    rowX1 = Math.Min(x1, PixelCeil(onLine + span, _ox));
                }
                for (int x = rowX0; x <= rowX1; x++)
                {
                    float wx = _ox + (x + 0.5f) * _cell, wy = _oy + (y + 0.5f) * _cell;
                    float px = wx - ax, py = wy - ay;
                    float t = RegionNoise.Clamp01((px * dx + py * dy) / Math.Max(0.01f, lengthSquared));
                    float qx = px - t * dx, qy = py - t * dy;
                    // 画素より細い線は、幅に応じた薄さで写す
                    float coverage = RegionNoise.Clamp01(Math.Min(width / _cell, 0.5f + (radius - (float)Math.Sqrt(qx * qx + qy * qy)) / _cell));
                    if (coverage <= 0f) continue;
                    float add = 0f;
                    if (textured)
                        add = (RegionNoise.Hash01((int)Math.Floor(wx * 1.7f), (int)Math.Floor(wy * 1.7f), _seed + 5u) - 0.5f) * 9f
                            + RegionNoise.Fbm(wx * 0.05f, wy * 0.05f, 2, _seed + 7u) * 7f;
                    Put(x, y, r + add, g + add, b + add, coverage * opacity, height, hard);
                }
            }
        }

        private void Put(int x, int y, float r, float g, float b, float alpha, float height, float hard)
        {
            int i = x + y * _m;
            float keep = 1f - alpha;
            _r[i] = _r[i] * keep + r * alpha;
            _g[i] = _g[i] * keep + g * alpha;
            _b[i] = _b[i] * keep + b * alpha;
            _a[i] = _a[i] * keep + alpha;
            _k[i] = _k[i] * keep + hard * alpha;
            if (alpha < 0.5f) return;
            _h[i] = height;
            if (height > _maxHeight) _maxHeight = height;
        }

        /// <summary>各画素から太陽の向きへ辿り、より高い物に遮られていれば影にする。</summary>
        private bool[] CastShadows()
        {
            var shadow = new bool[_m * _m];
            float rise = _cell * SunTan;
            int limit = (int)Math.Ceiling(_maxHeight / rise);
            if (limit < 1) return shadow;
            float top = _maxHeight;

            // 16 画素角の升ごとの、いちばん高い物。辿った先の升に今の光線より高い物が無ければ、升を出る所まで飛ばす。
            // 光線は進むほど高くなるので、飛ばした画素が遮ることは無い（1 画素ずつ辿った時と同じ結果になる）
            const int Tile = 16;
            int tiles = (_m + Tile - 1) / Tile;
            var tileTop = new float[tiles * tiles];
            Parallel.For(0, tiles, ty =>
            {
                for (int tx = 0; tx < tiles; tx++)
                {
                    float highest = 0f;
                    int yEnd = Math.Min(_m, (ty + 1) * Tile), xEnd = Math.Min(_m, (tx + 1) * Tile);
                    for (int y = ty * Tile; y < yEnd; y++)
                    for (int x = tx * Tile; x < xEnd; x++)
                        if (_h[x + y * _m] > highest) highest = _h[x + y * _m];
                    tileTop[tx + ty * tiles] = highest;
                }
            });

            Parallel.For(0, _m, y =>
            {
                for (int x = 0; x < _m; x++)
                {
                    float own = _h[x + y * _m];
                    int k = 1;
                    while (k <= limit)
                    {
                        float clearance = own + k * rise + 0.25f;
                        if (clearance > top) break;
                        int sx = (int)(x + 0.5f + SunX * k);
                        int sy = (int)(y + 0.5f + SunY * k);
                        if (sx < 0 || sy < 0 || sx >= _m || sy >= _m) break;
                        int tx = sx / Tile, ty = sy / Tile;
                        if (tileTop[tx + ty * tiles] <= clearance)
                        {
                            // 太陽は北西（SunX・SunY とも負）なので、升を西か北の辺から出る。出る手前の歩数まで飛ばす
                            float exitX = (x + 0.5f - tx * Tile) / -SunX;
                            float exitY = (y + 0.5f - ty * Tile) / -SunY;
                            int next = (int)Math.Floor(Math.Min(exitX, exitY) - 0.01f) + 1;
                            k = next > k ? next : k + 1;
                            continue;
                        }
                        if (_h[sx + sy * _m] > clearance)
                        {
                            shadow[x + y * _m] = true;
                            break;
                        }
                        k++;
                    }
                }
            });
            return shadow;
        }

        private byte[] Resolve(bool[] shadow, byte[] hard)
        {
            // 影は、青みのある暗い色を 0.52 の濃さで重ねる
            Parallel.For(0, _m, y =>
            {
                for (int x = 0; x < _m; x++)
                {
                    int i = x + y * _m;
                    if (!shadow[i]) continue;
                    const float s = 0.52f;
                    _r[i] = _r[i] * (1f - s) + 10f * s;
                    _g[i] = _g[i] * (1f - s) + 14f * s;
                    _b[i] = _b[i] * (1f - s) + 24f * s;
                    _a[i] = _a[i] * (1f - s) + s;
                }
            });

            // 航空写真の柔らかさに寄せて、隣の画素と少し混ぜる
            var pixels = new byte[_n * _n * 4];
            Parallel.For(0, _n, y =>
            {
                for (int x = 0; x < _n; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f, k = 0f;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        float weight = (dx == 0 ? 0.64f : 0.18f) * (dy == 0 ? 0.64f : 0.18f);
                        int i = x + _pad + dx + (y + _pad + dy) * _m;
                        r += _r[i] * weight;
                        g += _g[i] * weight;
                        b += _b[i] * weight;
                        a += _a[i] * weight;
                        k += _k[i] * weight;
                    }
                    int p = (x + y * _n) * 4;
                    pixels[p] = ToByte(r);
                    pixels[p + 1] = ToByte(g);
                    pixels[p + 2] = ToByte(b);
                    pixels[p + 3] = ToByte(a * 255f);
                    if (hard != null) hard[x + y * _n] = ToByte(k * 255f);
                }
            });
            return pixels;
        }

        // ---- 座標 ----

        private static Frame MakeFrame(RegionPosition center, float angle)
        {
            Frame f;
            f.Ox = center.X;
            f.Oy = center.Y;
            f.Cos = (float)Math.Cos(angle);
            f.Sin = (float)Math.Sin(angle);
            return f;
        }

        /// <summary>90 度回した枠。元の (u, v) は新しい枠の (v, -u) になる。</summary>
        private static Frame Turned(Frame f)
        {
            Frame turned;
            turned.Ox = f.Ox;
            turned.Oy = f.Oy;
            turned.Cos = -f.Sin;
            turned.Sin = f.Cos;
            return turned;
        }

        private static void ToWorld(Frame f, float u, float v, out float x, out float y)
        {
            x = f.Ox + u * f.Cos - v * f.Sin;
            y = f.Oy + u * f.Sin + v * f.Cos;
        }

        private static void ToLocal(Frame f, float x, float y, out float u, out float v)
        {
            float dx = x - f.Ox, dy = y - f.Oy;
            u = dx * f.Cos + dy * f.Sin;
            v = dy * f.Cos - dx * f.Sin;
        }

        private bool Wet(float x, float y, float reach)
        {
            for (int s = 0; s < 5; s++)
            {
                float px = x + (s == 1 ? reach : s == 2 ? -reach : 0f);
                float py = y + (s == 3 ? reach : s == 4 ? -reach : 0f);
                int cx = (int)Math.Floor((px - _ox) / _cell) - _pad;
                int cy = (int)Math.Floor((py - _oy) / _cell) - _pad;
                if (cx < 0 || cy < 0 || cx >= _n || cy >= _n) continue;
                if (_water[cx + cy * _n] > 0.3f) return true;
            }
            return false;
        }

        private bool Near(RegionPosition point, float margin)
        {
            return InBuffer(point.X, point.Y, margin);
        }

        /// <summary>この写しが描く範囲（横はバッファ全体、縦は受け持ちの行）から margin 以内か。</summary>
        private bool InBuffer(float x, float y, float margin)
        {
            return x > _ox - margin && x < _ox + _m * _cell + margin
                && y > _oy + _rowMin * _cell - margin && y < _oy + (_rowMax + 1) * _cell + margin;
        }

        private int PixelFloor(float position, float origin)
        {
            return Math.Max(0, (int)Math.Floor((position - origin) / _cell));
        }

        private int PixelCeil(float position, float origin)
        {
            return Math.Min(_m - 1, (int)Math.Ceiling((position - origin) / _cell));
        }

        private int RowFloor(float y)
        {
            return Math.Max(_rowMin, (int)Math.Floor((y - _oy) / _cell));
        }

        private int RowCeil(float y)
        {
            return Math.Min(_rowMax, (int)Math.Ceiling((y - _oy) / _cell));
        }

        private static float Unit(uint key, int channel)
        {
            return RegionNoise.Hash01(channel, 0, key);
        }

        private static void Pick(float[] palette, uint key, int channel, out float r, out float g, out float b)
        {
            int index = (int)(Unit(key, channel) * (palette.Length / 3)) * 3;
            r = palette[index];
            g = palette[index + 1];
            b = palette[index + 2];
        }

        private static byte ToByte(float value)
        {
            return (byte)(value <= 0f ? 0f : (value >= 255f ? 255f : value + 0.5f));
        }
    }
}
