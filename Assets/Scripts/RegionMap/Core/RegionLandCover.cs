using System;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 2D の鳥瞰図の土地被覆（2026-12-09 案A）。RegionRenderOptions.LandCover が true の時だけ RegionMapRenderer が使う。
    /// 気温・湿り気・傾斜・斜面の向き・谷の湿りと、地域全体の座標（m）で引くノイズから、林分・伐採地・草地・低木・裸地・
    /// 露岩・崖錐・湿地・河原・砂丘・高山の草地を決め、真上から見た色にする。
    /// ノイズは画素より細かい波長を弱めるので（エイリアスを出さない）、広域（250 m/画素）では林と草地の大きなまだら、
    /// 拡大するほど林縁・伐採地・露岩の形が出る。1 画素が 6.5 m 以下では、林の樹冠を 1 本ずつ影つきで描く。
    /// 色の基準は Assets/Art/Textures/NAT の写真材質（Poly Haven・ambientCG、CC0）の平均色を、
    /// 真上から見た時の陰りの分だけ暗くした値（2026-12-09 に 128² へ縮めて測った）。
    /// </summary>
    internal static class RegionLandCover
    {
        /// <summary>この細かさ（m/画素）以下で樹冠を 1 本ずつ描く。</summary>
        internal const float CrownPixelMeters = 4.2f;

        private const float TreeSpacing = 6.2f;
        private const float MaxTreeHeight = 20f;

        /// <summary>林床の色の明るさ（照明の前）。樹冠の明るさを、林床に掛かった照明の比にそろえる。</summary>
        private const float UnderstoryLuminance = 44.8f;

        /// <summary>樹冠の描画を省く判定に使う、林の密度の粗い格子の 1 辺（画素）。影の届く距離より広い。</summary>
        internal static int SkipBlock(float pixel)
        {
            return Math.Max(4, (int)Math.Ceiling((MaxTreeHeight * 1.05f + 6f) / pixel));
        }

        /// <summary>block×block 画素ごとの林の密度の最大。</summary>
        internal static float[] BlockMax(float[] canopy, int n, int block, out int blocks)
        {
            blocks = (n + block - 1) / block;
            var max = new float[blocks * blocks];
            for (int y = 0; y < n; y++)
            {
                int row = (y / block) * blocks;
                for (int x = 0; x < n; x++)
                {
                    float v = canopy[x + y * n];
                    int k = row + x / block;
                    if (v > max[k]) max[k] = v;
                }
            }
            return max;
        }

        /// <summary>その画素の周り（3×3 の粗い格子）に林が無ければ樹冠も影も無い。</summary>
        internal static bool NearCanopy(float[] max, int blocks, int block, int x, int y)
        {
            int bx = x / block, by = y / block;
            for (int dy = -1; dy <= 1; dy++)
            {
                int yy = by + dy;
                if (yy < 0 || yy >= blocks) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = bx + dx;
                    if (xx < 0 || xx >= blocks) continue;
                    if (max[xx + yy * blocks] > 0.02f) return true;
                }
            }
            return false;
        }

        // 色（真上から）。出所の材質は右のコメント
        private static readonly Rgb Conifer = new Rgb(52f, 68f, 38f);       // fir_tree_01 cards 67,80,41 の陰り
        private static readonly Rgb Broadleaf = new Rgb(64f, 90f, 42f);     // meadow_foliage_blade・Grass005 の濃い側
        private static readonly Rgb Understory = new Rgb(40f, 50f, 30f);    // 樹冠の間の林床（影）
        private static readonly Rgb Meadow = new Rgb(104f, 124f, 60f);      // Grass005 101,132,44 を少し灰へ
        private static readonly Rgb DryGrass = new Rgb(178f, 162f, 112f);   // 乾いた草（searsia 115,106,81 を明るく）
        private static readonly Rgb Soil = new Rgb(138f, 124f, 100f);       // Ground009 111,102,84 の明るい側
        private static readonly Rgb WarmRock = new Rgb(134f, 126f, 112f);   // rock_face_02 117,102,68・namaqualand_cliff
        private static readonly Rgb ColdRock = new Rgb(132f, 132f, 126f);   // mossy_granite_outcrop 127,129,122
        private static readonly Rgb Scree = new Rgb(160f, 148f, 128f);      // dry_river_pebbles 123,104,81 の明るい側
        private static readonly Rgb Gravel = new Rgb(154f, 145f, 128f);     // 河原の礫
        private static readonly Rgb Wetland = new Rgb(70f, 88f, 54f);       // 湿地の草とよどみ
        private static readonly Rgb Alpine = new Rgb(118f, 116f, 88f);      // 高山の草地と地衣（lichen_rock 68,57,46 混じり）
        private static readonly Rgb Sand = new Rgb(212f, 196f, 156f);
        private static readonly Rgb DryScrub = new Rgb(94f, 98f, 66f);      // 乾燥灌木
        private static readonly Rgb RedSoil = new Rgb(158f, 118f, 84f);     // 赤土・風化砂岩土
        private static readonly Rgb AlkaliFlat = new Rgb(192f, 182f, 152f); // 淡色礫原・乾燥平地
        private static readonly Rgb Riparian = new Rgb(66f, 94f, 46f);      // 乾燥地の河畔植生

        /// <summary>1 画素の土地被覆。canopy は林の密度（0〜1。樹冠の描画が使う）。</summary>
        internal struct Sample
        {
            public float R, G, B;
            public float Canopy;
            public float ConiferMix;
            public float StandTone;
            public bool ConiferLeaning;
        }

        /// <summary>
        /// worldX・worldY は画素の中心の地域全体の座標（m）。slope は高さ/水平距離、gx・gy は標高の勾配（東・南向き）。
        /// valley は谷の湿り（0〜1）。pixel は 1 画素の大きさ（m）。
        /// </summary>
        internal static Sample Evaluate(float temperature, float moisture, float height, float slope, float gx, float gy,
            float valley, double worldX, double worldY, float pixel, uint seed)
        {
            float t = temperature;
            float m = moisture;
            float px = Math.Max(0.5f, pixel);

            // 北向きの斜面（下り方向が北＝勾配の南成分が正）は湿って林が濃い。南向きは乾く
            float facing = slope > 1e-4f ? gy / slope : 0f;
            float aspect = facing * RegionNoise.Smooth(0.04f, 0.3f, slope);

            // ---- 林 ----
            float dry = 1f - RegionNoise.Smooth(0.2f, 0.5f, m);
            float treeLine = RegionNoise.Smooth(-1.5f, 5f, t);
            float forestClimate = RegionNoise.Smooth(0.34f, 0.64f, m + 0.12f * valley + 0.07f * aspect) * treeLine;
            // 林分の境は 2.4 km から 75 m までのフラクタル。座標をゆがめて、同じ大きさの丸い斑が並ばないようにする
            double warpX = worldX + 420.0 * Noise(worldX, worldY, 1600f, 2, seed + 14u, px);
            double warpY = worldY + 420.0 * Noise(worldX + 5100.0, worldY - 3700.0, 1600f, 2, seed + 15u, px);
            float stands = Noise(warpX, warpY, 2400f, 6, seed + 11u, px);
            float edge = 0.06f + 0.22f * RegionNoise.Smooth(25f, 250f, px);
            float forest = RegionNoise.Smooth(0.5f - edge, 0.5f + edge, forestClimate + stands * 0.38f);
            float subStand = 0f;
            // 伐採地・林の中の草地（まばらで不整形）と、280 m 規模の中林班・林間ギャップ
            // （以下、色に効かない所ではノイズを引かない。時間の予算のため）
            if (forest > 0f)
            {
                float clearing = Noise(warpY, warpX, 1100f, 6, seed + 13u, px);
                forest *= 1f - 0.92f * RegionNoise.Smooth(0.42f, 0.5f + edge, clearing);
                subStand = Noise(worldX, worldY, 280f, 2, seed + 18u, px);
                forest *= RegionNoise.Smooth(-0.58f, 0.22f, subStand + 0.18f * aspect);
                // 露出した南向き急斜面は疎になる
                forest *= 1f - 0.38f * RegionNoise.Smooth(0.22f, 0.55f, slope) * RegionNoise.Smooth(0.05f, -0.35f, aspect);
            }
            // 谷底の平らな所は草地（川沿いの林帯は下の湿地・河原と一緒に残る）
            float floor = RegionNoise.Smooth(0.45f, 0.95f, valley) * (1f - RegionNoise.Smooth(0.04f, 0.14f, slope));
            forest *= 1f - 0.75f * floor * RegionNoise.Smooth(-0.3f, 0.2f, stands);
            // 乾燥地の川・谷沿いに点在する河畔木
            if (dry > 0.1f && valley > 0.35f && t > 2f)
            {
                float ripNoise = Noise(worldX, worldY, 90f, 2, seed + 34u, px);
                float ripTrees = dry * RegionNoise.Smooth(0.35f, 0.85f, valley) * (1f - RegionNoise.Smooth(0.06f, 0.22f, slope))
                    * RegionNoise.Smooth(-0.15f, 0.45f, ripNoise) * 0.65f;
                if (ripTrees > 0f) forest = Math.Min(1f, forest + ripTrees);
            }
            forest *= 1f - RegionNoise.Smooth(1.0f, 1.6f, slope);

            // ---- 露岩・崖錐 ----
            float cold = 1f - RegionNoise.Smooth(-2f, 4f, t);
            // 傾斜 0.5 以下では通常露岩にならないが、乾燥地の丘陵肩・急斜面では 0.22 超で露岩を出す
            float outcrop = (slope > 0.5f || (dry > 0.15f && slope > 0.22f)) ? Noise(worldX, worldY, 110f, 3, seed + 21u, px) : 0f;
            float rockRaw = RegionNoise.Smooth(0.85f, 1.4f, slope) + 0.45f * RegionNoise.Smooth(0.45f, 0.8f, slope) * cold
                + (outcrop - 0.25f) * 0.8f * RegionNoise.Smooth(0.5f, 0.9f, slope)
                + 0.42f * dry * RegionNoise.Smooth(0.24f, 0.58f, slope) * RegionNoise.Smooth(-0.15f, 0.35f, outcrop);
            float rock = RegionNoise.Smooth(0.35f, 0.65f, rockRaw);
            // 川の溝の急な岸は岩にしない（岩にすると川が灰色の帯に見える）
            rock *= 1f - RegionNoise.Smooth(0.35f, 0.75f, valley);
            forest *= 1f - rock;

            // ---- 地面（林が覆い切る所では見えないので作らない） ----
            Rgb ground = Meadow;
            if (forest < 0.999f) ground = Ground(t, m, slope, valley, aspect, cold, dry, rock, forest, worldX, worldY, px, seed);

            // ---- 林の色 ----
            bool coniferLeaning = t < 8f;
            float coniferMix = coniferLeaning ? 1f : 0f;
            float standTone = 1f;
            Rgb canopy = Understory;
            if (forest > 0.02f)
            {
                float standType = Noise(warpX, warpY, 1300f, 2, seed + 16u, px);
                coniferMix = RegionNoise.Smooth(12f, 3f, t + standType * 5f + subStand * 3.5f);
                standTone = 1f + 0.16f * Noise(warpY, warpX, 550f, 2, seed + 17u, px)
                    + (px < 85f ? 0.09f * RegionNoise.Gradient((float)(worldX / 170.0), (float)(worldY / 170.0), seed + 19u) : 0f);
                canopy = CanopyColor(coniferMix, standTone, worldX, worldY, px, seed);
            }

            Rgb color = Mix(ground, canopy, forest);

            // ---- 岩 ----
            if (rock > 0f)
            {
                Rgb rockColor = Mix(WarmRock, ColdRock, RegionNoise.Smooth(14f, 2f, t));
                float crack = Noise(worldX, worldY, 9f, 2, seed + 71u, px);
                float rk = 1f + 0.12f * outcrop + 0.1f * crack;
                rockColor = rockColor.Scale(rk);
                color = Toward(color, rockColor, rock);
            }

            // ---- 雪（今までの描き方と同じ気温の範囲） ----
            if (t < 5f)
            {
                float snowNoise = Noise(worldX, worldY, 300f, 3, seed + 81u, px);
                float snow = 1f - RegionNoise.Smooth(-4.5f, 1.5f, t + snowNoise * 1.6f);
                snow *= 1f - RegionNoise.Smooth(0.6f, 1.2f, slope) * 0.6f;
                color = Toward(color, new Rgb(240f, 243f, 248f), snow);
                forest *= 1f - snow;
            }

            // 暖かい海岸の砂浜（今までと同じ）
            if (height < 8f)
            {
                float beach = (1f - height / 8f) * RegionNoise.Smooth(6f, 16f, t) * 0.55f;
                color = Toward(color, Sand, beach);
            }

            return new Sample
            {
                R = color.R, G = color.G, B = color.B,
                Canopy = forest,
                ConiferMix = coniferMix,
                StandTone = standTone,
                ConiferLeaning = coniferMix > 0.5f,
            };
        }

        /// <summary>林の無い所の地面：草地・低木・裸地・高山の草地・崖錐・砂丘・湿地・河原。</summary>
        private static Rgb Ground(float t, float m, float slope, float valley, float aspect, float cold, float dry, float rock,
            float forest, double worldX, double worldY, float px, uint seed)
        {
            float grassWet = RegionNoise.Smooth(0.2f, 0.62f, m + 0.1f * valley + 0.05f * aspect);
            Rgb ground = Mix(DryGrass, Meadow, grassWet);
            float patch = Noise(worldX, worldY, 420f, 3, seed + 41u, px);
            float bare = RegionNoise.Smooth(0.15f, 0.55f, patch * 0.6f + dry * 0.5f + 0.2f * RegionNoise.Smooth(0.15f, 0.4f, slope) - 0.25f);
            ground = Toward(ground, Soil, bare * 0.55f);
            float alpine = cold * (1f - RegionNoise.Smooth(-4f, -1f, t) * 0.2f);
            ground = Toward(ground, Alpine, alpine * 0.8f);
            // 低木の点（湿り気が中くらいの所）。点は 30 m 前後の斑で、画素が粗いと平均の色になる
            float shrubField = Noise(worldX, worldY, 32f, 2, seed + 42u, px);
            float shrubs = RegionNoise.Smooth(0.25f, 0.55f, m) * (1f - forest) * (1f - alpine) * RegionNoise.Smooth(0.1f, 0.5f, shrubField);
            ground = Toward(ground, Broadleaf, shrubs * 0.35f);
            // 乾燥地の地質・灌木パッチ（赤土・淡色礫原・乾燥灌木）と河畔緑帯
            if (dry > 0.05f)
            {
                float geology = Noise(worldX, worldY, 850f, 3, seed + 45u, px);
                float soilPatch = Noise(worldX, worldY, 220f, 2, seed + 46u, px);
                float redMask = dry * RegionNoise.Smooth(-0.05f, 0.45f, geology) * RegionNoise.Smooth(-0.1f, 0.4f, soilPatch);
                ground = Toward(ground, RedSoil, redMask * 0.75f);
                float flatDry = 1f - RegionNoise.Smooth(0.02f, 0.09f, slope);
                float alkali = dry * flatDry * RegionNoise.Smooth(0.05f, 0.45f, -geology) * RegionNoise.Smooth(0.05f, 0.45f, -soilPatch);
                ground = Toward(ground, AlkaliFlat, alkali * 0.72f);
                float scrubMacro = Noise(worldX, worldY, 150f, 3, seed + 47u, px);
                float scrubMask = dry * RegionNoise.Smooth(-0.1f, 0.35f, scrubMacro + 0.25f * aspect) * RegionNoise.Smooth(-0.05f, 0.45f, shrubField);
                ground = Toward(ground, DryScrub, scrubMask * 0.65f);
            }
            if (dry > 0.1f && valley > 0.22f)
            {
                float ripBand = dry * RegionNoise.Smooth(0.22f, 0.68f, valley) * (1f - RegionNoise.Smooth(0.05f, 0.18f, slope));
                ground = Toward(ground, Riparian, ripBand * 0.65f);
            }
            // 草地の細かなむら
            float fine = Noise(worldX, worldY, 18f, 2, seed + 43u, px);
            float tone = 1f + 0.06f * fine + 0.05f * Noise(worldX, worldY, 90f, 2, seed + 44u, px);
            ground = ground.Scale(tone);

            // 崖錐（急な斜面の岩くず。川の溝の岸は除外し、乾燥地はより緩い斜面から出す）
            float screeStart = 0.40f - 0.14f * dry;
            float screeSlope = RegionNoise.Smooth(screeStart, screeStart + 0.30f, slope) * (1f - rock)
                * (1f - RegionNoise.Smooth(0.40f, 0.80f, valley));
            if (screeSlope > 0f)
            {
                float screeNoise = Noise(worldX, worldY, 70f, 3, seed + 22u, px);
                float scree = screeSlope * RegionNoise.Clamp01(0.35f + cold + 0.6f * dry) * RegionNoise.Smooth(-0.2f, 0.25f, screeNoise);
                ground = Toward(ground, Scree, scree * 0.75f);
            }
            // 砂丘
            float desert = RegionNoise.Smooth(14f, 22f, t) * (1f - RegionNoise.Smooth(0.1f, 0.28f, m));
            if (desert > 0f)
            {
                // 風下へ並ぶ砂丘の筋（波長 160 m、向きは地域で固定）。画素が粗いと筋は消え、砂の色だけ残る
                double along = worldX * 0.8 + worldY * 0.6;
                double warp = Noise(worldX, worldY, 600f, 2, seed + 51u, px) * 90.0;
                float ripple = (float)Math.Sin((along + warp) / 160.0 * Math.PI * 2.0);
                float visible = RegionNoise.Smooth(160f, 40f, px);
                ground = Toward(ground, Sand.Scale(1f + 0.08f * ripple * visible), desert);
            }
            // 低地の水辺：湿地と河原
            float flat = 1f - RegionNoise.Smooth(0.01f, 0.06f, slope);
            float wetBase = flat * RegionNoise.Smooth(0.35f, 0.9f, valley) * RegionNoise.Smooth(0.42f, 0.65f, m) * RegionNoise.Smooth(2f, 8f, t);
            if (wetBase > 0f)
            {
                float wetPatch = Noise(worldX, worldY, 160f, 3, seed + 31u, px);
                ground = Toward(ground, Wetland, wetBase * RegionNoise.Smooth(-0.15f, 0.25f, wetPatch) * 0.85f);
            }
            float barBase = RegionNoise.Smooth(0.8f, 0.98f, valley) * (1f - RegionNoise.Smooth(0.03f, 0.1f, slope))
                * (1f - RegionNoise.Smooth(20f, 60f, px));
            if (barBase > 0f)
            {
                float barNoise = Noise(worldX, worldY, 55f, 3, seed + 32u, px);
                // 河原は川沿いに点々と（続くと川が舗装の帯に見える）
                ground = Toward(ground, Gravel, barBase * RegionNoise.Smooth(0.24f, 0.54f, barNoise) * 0.50f);
            }
            return ground;
        }

        /// <summary>林の色：針葉・広葉の混ざりと林齢の明暗を林分ごとに変え、樹冠の塊の模様を付ける。</summary>
        private static Rgb CanopyColor(float coniferMix, float standTone, double worldX, double worldY, float px, uint seed)
        {
            Rgb canopy = Mix(Broadleaf, Conifer, coniferMix).Scale(standTone);
            // 樹冠の塊と隙間の明暗の模様。樹冠を 1 本ずつ描くほど細かいと薄れる（樹冠の明るさは地面から取るので模様が残る）
            float clumpWeight = RegionNoise.Smooth(1.8f, CrownPixelMeters, px);
            if (clumpWeight > 0f)
            {
                float clump = Noise(worldX, worldY, 14f, 2, seed + 61u, px) * 0.5f + Noise(worldX, worldY, 48f, 2, seed + 62u, px) * 0.5f;
                canopy = canopy.Scale(1f + 0.22f * clump * clumpWeight);
            }
            // 樹冠は後で描く。ここは林床（樹冠の間の影）
            if (px <= CrownPixelMeters) canopy = Mix(canopy, Understory, 0.7f);
            return canopy;
        }

        /// <summary>窓の中に立つ木の表（候補の格子 1 つに 0〜1 本）。Radius が 0 の所は木が無い。</summary>
        internal sealed class Trees
        {
            internal const float MaxRadius = 5.4f;
            internal double OriginX, OriginY;
            internal int C0, R0, Cols, Rows;
            internal float ShadowPerHeight, Reach;
            internal bool Conifer;
            internal float[] X, Y, Radius, Height, Tone, ConiferMix, StandTone;
        }

        /// <summary>
        /// 木を植える（窓ごとに 1 回）。候補は地域全体の座標で TreeSpacing 間隔の格子に揺らして置き、その場所の林の密度の
        /// 確率で立てる（窓を変えても同じ木）。originX・originY は窓の左上の地域全体の座標（m）。
        /// </summary>
        internal static Trees Plant(float[] canopy, float[] coniferMix, float[] standTone, int n, float pixel,
            double originX, double originY, bool conifer, float sunAltitude, uint seed)
        {
            float shadowPerHeight = 1f / (float)Math.Tan(Math.Max(10f, sunAltitude) * Math.PI / 180.0) * 0.70710678f;
            int c0 = (int)Math.Floor(originX / TreeSpacing) - 1;
            int r0 = (int)Math.Floor(originY / TreeSpacing) - 1;
            int cols = (int)Math.Floor((originX + n * pixel) / TreeSpacing) + 2 - c0;
            int rows = (int)Math.Floor((originY + n * pixel) / TreeSpacing) + 2 - r0;
            var trees = new Trees
            {
                OriginX = originX, OriginY = originY, C0 = c0, R0 = r0, Cols = cols, Rows = rows, Conifer = conifer,
                ShadowPerHeight = shadowPerHeight,
                Reach = Trees.MaxRadius + MaxTreeHeight * shadowPerHeight + 0.5f,
                X = new float[cols * rows], Y = new float[cols * rows], Radius = new float[cols * rows],
                Height = new float[cols * rows], Tone = new float[cols * rows],
                ConiferMix = new float[cols * rows], StandTone = new float[cols * rows],
            };
            System.Threading.Tasks.Parallel.For(0, rows, j =>
            {
                int cy = r0 + j;
                for (int i = 0; i < cols; i++)
                {
                    int cx = c0 + i;
                    uint key = RegionNoise.Hash(cx, cy, seed + 91u);
                    double tx = (cx + 0.15 + 0.7 * Unit(key, 1)) * TreeSpacing;
                    double ty = (cy + 0.15 + 0.7 * Unit(key, 2)) * TreeSpacing;
                    int ix = (int)Math.Floor((tx - originX) / pixel);
                    int iy = (int)Math.Floor((ty - originY) / pixel);
                    if (ix < 0 || iy < 0 || ix >= n || iy >= n) continue;
                    int idx = ix + iy * n;
                    float density = canopy[idx];
                    if (density <= 0.02f) continue;
                    // 55 m 規模の群落のむらで大木群・若木群・小さな林冠ギャップを作る
                    float grove = RegionNoise.Gradient((float)(tx / 55.0), (float)(ty / 55.0), seed + 92u);
                    float chance = (float)Math.Pow(density, 0.8) * (0.90f + 0.12f * grove);
                    if (Unit(key, 3) >= chance) continue;
                    float cMix = coniferMix != null ? coniferMix[idx] : (conifer ? 1f : 0f);
                    float sTone = standTone != null ? standTone[idx] : 1f;
                    float baseR = 2.6f - 0.7f * cMix;
                    float varR = 2.6f - 0.6f * cMix;
                    float groveScale = 0.84f + 0.34f * RegionNoise.Clamp01(grove * 0.5f + 0.5f);
                    float radius = Math.Min(Trees.MaxRadius, Math.Max(1.9f, (baseR + varR * Unit(key, 4)) * groveScale));
                    int k = i + j * cols;
                    trees.Radius[k] = radius;
                    trees.Height[k] = Math.Min(MaxTreeHeight, radius * (3.2f + 1.4f * cMix) * (0.8f + 0.4f * Unit(key, 5)));
                    trees.X[k] = (float)(tx - originX);
                    trees.Y[k] = (float)(ty - originY);
                    trees.Tone[k] = Unit(key, 6);
                    trees.ConiferMix[k] = cMix;
                    trees.StandTone[k] = sTone;
                }
            });
            return trees;
        }

        /// <summary>
        /// 樹冠の重ね描き（1 画素 CrownPixelMeters 以下の時）。canopy は Evaluate の林の密度を画素ごとに並べた物、trees は Plant の結果。
        /// 北西の太陽で、樹冠の明暗と南東へ落ちる影を付ける。r・g・b は照明を掛けた後の色。
        /// </summary>
        internal static void Crowns(Trees trees, float[] canopy, float[] coniferMix, float[] standTone, int n, float pixel, int x, int y,
            ref float r, ref float g, ref float b)
        {
            // 窓の左上からの位置（m）。木の位置も同じ基準で持つ
            float wx = (x + 0.5f) * pixel;
            float wy = (y + 0.5f) * pixel;
            float shadowPerHeight = trees.ShadowPerHeight;
            // 影は南東へだけ伸びるので、北西側だけ遠くまで探す
            int c0 = Math.Max(0, (int)Math.Floor((trees.OriginX + wx - trees.Reach) / TreeSpacing) - trees.C0);
            int c1 = Math.Min(trees.Cols - 1, (int)Math.Floor((trees.OriginX + wx + Trees.MaxRadius) / TreeSpacing) - trees.C0);
            int r0 = Math.Max(0, (int)Math.Floor((trees.OriginY + wy - trees.Reach) / TreeSpacing) - trees.R0);
            int r1 = Math.Min(trees.Rows - 1, (int)Math.Floor((trees.OriginY + wy + Trees.MaxRadius) / TreeSpacing) - trees.R0);

            float bestTop = -1f;
            float crownLight = 0f;
            float crownShade = 0f;
            float bestConifer = trees.Conifer ? 1f : 0f;
            float bestTone = 1f;
            float shade = 1f;
            for (int cy = r0; cy <= r1; cy++)
            {
                int row = cy * trees.Cols;
                for (int cx = c0; cx <= c1; cx++)
                {
                    int k = row + cx;
                    float radius = trees.Radius[k];
                    if (radius <= 0f) continue;
                    float heightM = trees.Height[k];
                    float dx = wx - trees.X[k];
                    float dy = wy - trees.Y[k];
                    float d2 = dx * dx + dy * dy;
                    if (d2 < radius * radius)
                    {
                        // いちばん高い木の樹冠が見える。明るさは北西の側ほど強い（球に近い樹冠）
                        if (heightM > bestTop)
                        {
                            bestTop = heightM;
                            float dist = (float)Math.Sqrt(d2) / radius;
                            float toward = -(dx + dy) / (radius * 1.41421356f);
                            crownLight = 0.82f + 0.32f * toward + 0.12f * (1f - dist);
                            crownShade = trees.Tone[k];
                            bestConifer = trees.ConiferMix[k];
                            bestTone = trees.StandTone[k];
                        }
                    }
                    else
                    {
                        // 影：樹冠を南東へずらした円（少し長い）
                        float off = heightM * shadowPerHeight;
                        float sx = dx - off;
                        float sy = dy - off;
                        float sr = radius * 1.05f;
                        if (sx * sx + sy * sy < sr * sr) shade = Math.Min(shade, 0.5f);
                    }
                }
            }

            // 樹冠の色：針葉樹 (48,68,38) 〜 広葉樹 (78,108,46) を林分と個体で連続補間
            int idx = x + y * n;
            float pxConifer = coniferMix != null ? coniferMix[idx] : (trees.Conifer ? 1f : 0f);
            float pxTone = standTone != null ? standTone[idx] : 1f;
            // 照明はすでに掛かった地面の明るさに比例させる（日陰の斜面の木は暗い）
            float lum = (r * 0.3f + g * 0.59f + b * 0.11f) / UnderstoryLuminance;
            if (lum < 0.45f) lum = 0.45f;
            if (lum > 1.25f) lum = 1.25f;
            // 1 本が 1〜2 画素になる粗さでは、点で拾うと砂嵐になる。平均の色へ寄せて明暗の幅を絞る
            float avgCr = (78f + (48f - 78f) * pxConifer) * pxTone;
            float avgCg = (108f + (68f - 108f) * pxConifer) * pxTone;
            float avgCb = (46f + (38f - 46f) * pxConifer) * pxTone;
            float cover = canopy[idx] * 0.8f;
            float avgR = avgCr * 0.9f * lum * cover + r * (1f - cover);
            float avgG = avgCg * 0.9f * lum * cover + g * (1f - cover);
            float avgB = avgCb * 0.9f * lum * cover + b * (1f - cover);
            float contrast = 0.45f + 0.55f * RegionNoise.Smooth(CrownPixelMeters, 1.8f, pixel);

            if (bestTop > 0f)
            {
                float cr = 78f + (48f - 78f) * bestConifer;
                float cg = 108f + (68f - 108f) * bestConifer;
                float cb = 46f + (38f - 46f) * bestConifer;
                float vary = 0.84f + 0.32f * crownShade;
                float k = crownLight * vary * bestTone * lum;
                r = cr * k;
                g = cg * k;
                b = cb * k;
            }
            else if (shade < 1f)
            {
                r *= shade;
                g *= shade;
                b *= shade * 1.05f;
            }
            r = avgR + (r - avgR) * contrast;
            g = avgG + (g - avgG) * contrast;
            b = avgB + (b - avgB) * contrast;
        }

        /// <summary>
        /// 波長 wavelength（m）から始めて半分ずつ細かくする fBm（おおよそ -1〜1）。
        /// 画素の 2 倍より細かい波長は弱め、4 倍以上は全部入れる（粗い窓でちらつかない）。
        /// </summary>
        private static float Noise(double worldX, double worldY, float wavelength, int octaves, uint seed, float pixel)
        {
            float sum = 0f;
            float total = 0f;
            float amplitude = 1f;
            float lambda = wavelength;
            for (int o = 0; o < octaves; o++)
            {
                float keep = RegionNoise.Smooth(pixel * 2f, pixel * 4f, lambda);
                if (keep > 0f)
                {
                    // 周期を超える大きな座標で精度が落ちないよう、波長で割ってから float にする
                    float nx = (float)(worldX / lambda);
                    float ny = (float)(worldY / lambda);
                    sum += RegionNoise.Gradient(nx + o * 17.31f, ny + o * 9.17f, seed + (uint)o * 101u) * amplitude * keep;
                }
                total += amplitude;
                amplitude *= 0.5f;
                lambda *= 0.5f;
            }
            return total > 0f ? sum / total * 1.6f : 0f;
        }

        private static float Unit(uint key, int salt)
        {
            uint h = key ^ (uint)salt * 0x9E3779B9u;
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        private readonly struct Rgb
        {
            public readonly float R, G, B;

            public Rgb(float r, float g, float b)
            {
                R = r;
                G = g;
                B = b;
            }

            public Rgb Scale(float k)
            {
                return new Rgb(R * k, G * k, B * k);
            }
        }

        private static Rgb Mix(Rgb a, Rgb b, float t)
        {
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return new Rgb(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        }

        private static Rgb Toward(Rgb color, Rgb target, float t)
        {
            if (t <= 0f) return color;
            return Mix(color, target, t);
        }
    }
}