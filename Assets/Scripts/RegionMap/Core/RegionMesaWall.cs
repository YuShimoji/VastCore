using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 台地の崖の壁の網（方式 A、2026-12-12 本人選択）。
    /// 高さ場の壁は、隣の格子点との間で 48〜86 m 落ちる細長い三角形 1 枚で、途中に頂点が無い。そのため、列ごとに面の向きが変わって
    /// 全高を通る縦の帯になり、崩落跡の色や凹みも上下 2 点の間で薄まっていた。
    /// ここでは、急な三角形を全体共通の高さ（BandMeters ごと）で水平に切り、壁に縦の頂点を足す。切り口の点は辺ごとに共有するので、
    /// 隣の三角形との間に隙間はできない。足した頂点だけを動かす（上端と下端の格子点は動かさないので、平らな地面とはそのままつながる）：
    /// ・ならした高さ場の等高線へ寄せて、格子の階段を消す
    /// ・層ごとの張り出しとへこみ、岩肌の起伏
    /// ・崩落跡（ScarSites）：角張った輪郭の内側を奥へ押し込み、新しい面の印（Scar）を付ける
    /// </summary>
    public static class RegionMesaWall
    {
        /// <summary>壁を切る高さの間隔（m）。</summary>
        public const float BandMeters = 0.75f;

        /// <summary>この高さより大きく上下にまたがる三角形を壁として切る（m）。</summary>
        public const float MinSpanMeters = 4f;

        /// <summary>崩落跡 1 つの値の数（ScarSites の並び）。</summary>
        public const int SiteStride = 8;

        // ScarSites の並び：格子の位置 X・Z（窓の格子単位、壁の足もと）、台地の内向き X・Z（単位長さ）、崩落跡の中心の高さ（m）、幅、高さ、深さ（m）
        public const int SiteX = 0, SiteZ = 1, SiteInX = 2, SiteInZ = 3, SiteY = 4, SiteWidth = 5, SiteHeight = 6, SiteDepth = 7;

        /// <summary>
        /// 崩落跡の場所を選ぶ（台地を入れた 1 m 前後の格子の窓だけ）。40 m の升目ごとに約 4 割、高さ 25 m 以上の壁の縁に置く。
        /// 中心は帽子の岩の中ほどから上、幅 8〜18 m・高さ 10〜28 m・深さ 1.5〜3.5 m。互いに 24 m 以上離す。
        /// </summary>
        public static float[] ScarSites(RegionData data, double worldX, double worldZ, uint seed)
        {
            if (data?.Caprock == null || data.Height == null) return null;
            int n = data.Resolution;
            float cell = data.CellMeters;
            float[] h = data.Height;
            const float lattice = 40f;
            var sites = new List<float>();
            int lx0 = (int)Math.Floor(worldX / lattice), lz0 = (int)Math.Floor(worldZ / lattice);
            int lx1 = (int)Math.Floor((worldX + (n - 1) * cell) / lattice), lz1 = (int)Math.Floor((worldZ + (n - 1) * cell) / lattice);
            for (int lz = lz0; lz <= lz1; lz++)
            {
                for (int lx = lx0; lx <= lx1; lx++)
                {
                    if (RegionNoise.Hash01(lx, lz, seed) >= 0.4f) continue;
                    // 升目の中の狙う点に最も近い、壁の縁のセル
                    double aimX = (lx + 0.15 + 0.7 * RegionNoise.Hash01(lx, lz, seed + 1u)) * lattice;
                    double aimZ = (lz + 0.15 + 0.7 * RegionNoise.Hash01(lx, lz, seed + 2u)) * lattice;
                    int ax = (int)Math.Round((aimX - worldX) / cell), az = (int)Math.Round((aimZ - worldZ) / cell);
                    int reach = (int)(lattice * 0.5f / cell);
                    int best = -1;
                    float bestDistance = float.MaxValue, bestDrop = 0f;
                    for (int y = Math.Max(3, az - reach); y <= Math.Min(n - 4, az + reach); y++)
                    {
                        for (int x = Math.Max(3, ax - reach); x <= Math.Min(n - 4, ax + reach); x++)
                        {
                            int i = x + y * n;
                            if (data.Caprock[i] == 0) continue;
                            float low = Math.Min(Math.Min(h[i - 1], h[i + 1]), Math.Min(h[i - n], h[i + n]));
                            float drop = h[i] - low;
                            if (drop < 25f) continue;
                            float d = (x - ax) * (x - ax) + (y - az) * (y - az);
                            if (d < bestDistance) { bestDistance = d; best = i; bestDrop = drop; }
                        }
                    }
                    if (best < 0) continue;
                    int bx = best % n, bz = best / n;
                    if (!Inward(h, n, bx, bz, out float inX, out float inZ)) continue;
                    float top = h[best], bottom = top - bestDrop;
                    bool near = false;
                    for (int s = 0; s < sites.Count; s += SiteStride)
                    {
                        float dx = (sites[s] - bx) * cell, dz = (sites[s + 1] - bz) * cell;
                        if (dx * dx + dz * dz < 24f * 24f) { near = true; break; }
                    }
                    if (near) continue;
                    float height = Math.Min(0.55f * bestDrop, 10f + 18f * RegionNoise.Hash01(lx, lz, seed + 3u));
                    float centre = bottom + bestDrop * (0.5f + 0.25f * RegionNoise.Hash01(lx, lz, seed + 4u));
                    centre = Math.Min(centre, top - 0.5f * height - 3f);
                    centre = Math.Max(centre, bottom + 0.5f * height + 3f);
                    sites.Add(bx); sites.Add(bz); sites.Add(inX); sites.Add(inZ); sites.Add(centre);
                    sites.Add(8f + 10f * RegionNoise.Hash01(lx, lz, seed + 5u));
                    sites.Add(height);
                    sites.Add(1.5f + 2f * RegionNoise.Hash01(lx, lz, seed + 6u));
                }
            }
            return sites.Count > 0 ? sites.ToArray() : null;
        }

        /// <summary>5×5 の Sobel で、台地の内向き（高い方）の水平の向きを取る。</summary>
        private static bool Inward(float[] h, int n, int x, int z, out float ix, out float iz)
        {
            float gx = 0f, gz = 0f;
            for (int dj = -2; dj <= 2; dj++)
                for (int di = -2; di <= 2; di++)
                {
                    int xx = Math.Min(n - 1, Math.Max(0, x + di)), zz = Math.Min(n - 1, Math.Max(0, z + dj));
                    float v = h[xx + zz * n];
                    gx += Smooth5[dj + 2] * Slope5[di + 2] * v;
                    gz += Smooth5[di + 2] * Slope5[dj + 2] * v;
                }
            float length = (float)Math.Sqrt(gx * gx + gz * gz);
            ix = length > 1e-6f ? gx / length : 0f;
            iz = length > 1e-6f ? gz / length : 0f;
            return length > 1e-6f;
        }

        private static readonly float[] Smooth5 = { 1f, 4f, 6f, 4f, 1f };
        private static readonly float[] Slope5 = { -1f, -2f, 0f, 2f, 1f };

        /// <summary>
        /// 見た目の地形の部品（格子の頂点が先頭 n×n、三角形が格子のセル順）の壁を切って作り直す。
        /// 元の急な三角形は面積 0 にして同じ位置に残し（格子のセル順の読み出し TryGridHeight を崩さない）、切った三角形を後ろに足す。
        /// 足した頂点の格子の読み先は GridIndex、崩落跡の印は Scar に入る。
        /// </summary>
        public static void Apply(RegionLookPart part, RegionData data, float minX, float minZ, float cell)
        {
            if (part == null || data?.Caprock == null || data.MesaContactHeight == null) return;
            int n = data.Resolution;
            int gridCount = n * n;
            float[] p = part.Positions;
            int[] indices = part.Indices;

            // ならした高さ（[1 2 1] を 2 回）。足した頂点を、この面の等高線へ寄せる
            var smooth = new float[gridCount];
            for (int v = 0; v < gridCount; v++) smooth[v] = p[v * 3 + 1];
            for (int pass = 0; pass < 2; pass++) smooth = Blur(smooth, n);

            var px = new List<float>(); var py = new List<float>(); var pz = new List<float>();
            var from = new List<int>(); var to = new List<int>(); var along = new List<float>();
            var lookup = new Dictionary<long, int>();
            var added = new List<int>();
            int baseCount = part.VertexCount;

            int EdgePoint(int a, int b, int level)
            {
                if (a > b) { int s = a; a = b; b = s; }
                long key = ((long)a * baseCount + b) * 8192L + (level & 8191);
                if (lookup.TryGetValue(key, out int index)) return index;
                float ya = p[a * 3 + 1], yb = p[b * 3 + 1];
                float t = (level * BandMeters - ya) / (yb - ya);
                index = baseCount + px.Count;
                px.Add(p[a * 3] + t * (p[b * 3] - p[a * 3]));
                py.Add(level * BandMeters);
                pz.Add(p[a * 3 + 2] + t * (p[b * 3 + 2] - p[a * 3 + 2]));
                from.Add(a); to.Add(b); along.Add(t);
                lookup.Add(key, index);
                return index;
            }

            // 切るかは辺ごとに決める（隣の三角形と同じ答えになるので、隙間も T 字の継ぎ目もできない）
            bool Cut(int a, int b) => Math.Abs(p[a * 3 + 1] - p[b * 3 + 1]) > MinSpanMeters && (data.Caprock[a] != 0 || data.Caprock[b] != 0);

            void Chain(List<int> chain, int a, int b)
            {
                if (!Cut(a, b)) return;
                float ya = p[a * 3 + 1], yb = p[b * 3 + 1];
                float lo = Math.Min(ya, yb), hi = Math.Max(ya, yb);
                int first = (int)Math.Floor(lo / BandMeters) + 1, last = (int)Math.Ceiling(hi / BandMeters) - 1;
                if (first * BandMeters - lo < 0.02f) first++;
                if (hi - last * BandMeters < 0.02f) last--;
                if (ya <= yb) for (int level = first; level <= last; level++) chain.Add(EdgePoint(a, b, level));
                else for (int level = last; level >= first; level--) chain.Add(EdgePoint(a, b, level));
            }

            float Y(int v) => v < baseCount ? p[v * 3 + 1] : py[v - baseCount];

            var left = new List<int>(128);
            var right = new List<int>(128);
            for (int tri = 0; tri < indices.Length; tri += 3)
            {
                int a = indices[tri], b = indices[tri + 1], c = indices[tri + 2];
                if (a >= gridCount || b >= gridCount || c >= gridCount || a == b) continue;
                if (!Cut(a, b) && !Cut(b, c) && !Cut(c, a)) continue;

                // 低い順 v0 ≤ v1 ≤ v2（同じ高さは番号順）。元の回り方と同じ向きか
                int v0 = a, v1 = b, v2 = c;
                if (Lower(v1, v0, p)) { int s = v0; v0 = v1; v1 = s; }
                if (Lower(v2, v1, p)) { int s = v1; v1 = v2; v2 = s; }
                if (Lower(v1, v0, p)) { int s = v0; v0 = v1; v1 = s; }
                bool same = SameTurn(a, b, c, v0, v1, v2);

                // 左の列は長い辺 v0→v2、右の列は v0→v1→v2。どちらも下から上へ並ぶので、低い方から綴じ合わせる
                left.Clear(); right.Clear();
                left.Add(v0); Chain(left, v0, v2); left.Add(v2);
                right.Add(v0); Chain(right, v0, v1); right.Add(v1); Chain(right, v1, v2); right.Add(v2);
                int i = 0, j = 0;
                while (i < left.Count - 1 || j < right.Count - 1)
                {
                    bool advanceRight = i == left.Count - 1 || (j < right.Count - 1 && Y(right[j + 1]) <= Y(left[i + 1]));
                    int t0, t1, t2;
                    if (advanceRight) { t0 = right[j]; t1 = right[j + 1]; t2 = left[i]; j++; }
                    else { t0 = right[j]; t1 = left[i + 1]; t2 = left[i]; i++; }
                    if (t0 == t1 || t1 == t2 || t2 == t0) continue;
                    if (same) { added.Add(t0); added.Add(t1); added.Add(t2); }
                    else { added.Add(t0); added.Add(t2); added.Add(t1); }
                }
                // 元の三角形は面積 0 にする（セル順の並びは保つ）
                indices[tri] = a; indices[tri + 1] = a; indices[tri + 2] = a;
            }
            if (px.Count == 0) return;

            int count = baseCount + px.Count;
            int extra = px.Count;
            var positions = new float[count * 3];
            Array.Copy(p, positions, p.Length);
            var gridIndex = new int[count];
            for (int v = 0; v < baseCount; v++) gridIndex[v] = v < gridCount ? v : 0;
            var scar = new float[count];
            float[] sites = data.MesaScarSites;
            uint seed = unchecked((uint)data.Spec.Seed * 2654435761u + 4111u);
            Parallel.For(0, extra, e =>
            {
                int a = from[e], b = to[e];
                float t = along[e];
                float x = px[e], y = py[e], z = pz[e];
                int grid = t < 0.5f ? a : b;
                gridIndex[baseCount + e] = grid;
                // 上端・下端の格子点の近くでは動かさない（2 m で動きを満たす）
                float ya = p[a * 3 + 1], yb = p[b * 3 + 1];
                float fade = RegionNoise.Smooth(0f, 2f, Math.Abs(y - ya)) * RegionNoise.Smooth(0f, 2f, Math.Abs(yb - y));
                float lx = (x - minX) / cell, lz = (z - minZ) / cell;
                // 窓の縁の 4 セルでは動かさない（外側の地形との継ぎ目を開けない）
                fade *= RegionNoise.Smooth(0f, 4f, Math.Min(Math.Min(lx, lz), Math.Min(n - 1 - lx, n - 1 - lz)));
                Gradient(smooth, n, lx, lz, cell, out float hs, out float gx, out float gz);
                float slope = (float)Math.Sqrt(gx * gx + gz * gz);
                float inX = 0f, inZ = 0f, move = 0f;
                if (slope > 0.5f)
                {
                    inX = gx / slope; inZ = gz / slope;
                    // ならした面の高さ y の位置へ（台地の内向きが正）
                    move = Math.Max(-1.2f * cell, Math.Min(1.2f * cell, (y - hs) / slope));
                    // 層ごとの張り出し（正で外へ出る）
                    float contact = data.MesaContactHeight[grid];
                    move -= Relief(x, y, z, y - contact, inX, inZ, seed);
                    move *= fade;
                }
                float scarAmount = 0f;
                if (sites != null && slope > 0.5f)
                {
                    float push = Carve(sites, minX, minZ, cell, x + inX * move, y, z + inZ * move, inX, inZ, out scarAmount);
                    move += push * fade;
                    scarAmount *= fade;
                }
                positions[(baseCount + e) * 3] = x + inX * move;
                positions[(baseCount + e) * 3 + 1] = y;
                positions[(baseCount + e) * 3 + 2] = z + inZ * move;
                scar[baseCount + e] = scarAmount;
            });

            int[] merged = new int[indices.Length + added.Count];
            Array.Copy(indices, merged, indices.Length);
            added.CopyTo(merged, indices.Length);

            // 面の向き：足した頂点だけ、切った三角形の面の向きを面積で足して作る（格子の頂点は元の向きのまま）
            var normals = new float[count * 3];
            Array.Copy(part.Normals, normals, part.Normals.Length);
            var sum = new float[extra * 3];
            for (int k = indices.Length; k < merged.Length; k += 3)
            {
                int a = merged[k], b = merged[k + 1], c = merged[k + 2];
                float ux = positions[b * 3] - positions[a * 3], uy = positions[b * 3 + 1] - positions[a * 3 + 1], uz = positions[b * 3 + 2] - positions[a * 3 + 2];
                float wx = positions[c * 3] - positions[a * 3], wy = positions[c * 3 + 1] - positions[a * 3 + 1], wz = positions[c * 3 + 2] - positions[a * 3 + 2];
                // 格子の三角形の回り方は下向きの外積になる（RegionLookScene.TerrainPart）ので、逆にして外向きにする
                float nx = -(uy * wz - uz * wy), ny = -(uz * wx - ux * wz), nz = -(ux * wy - uy * wx);
                foreach (int v in new[] { a, b, c })
                {
                    if (v < baseCount) continue;
                    int s = (v - baseCount) * 3;
                    sum[s] += nx; sum[s + 1] += ny; sum[s + 2] += nz;
                }
            }
            for (int e = 0; e < extra; e++)
            {
                float x = sum[e * 3], y = sum[e * 3 + 1], z = sum[e * 3 + 2];
                float length = (float)Math.Sqrt(x * x + y * y + z * z);
                if (length < 1e-9f) { x = 0f; y = 1f; z = 0f; length = 1f; }
                normals[(baseCount + e) * 3] = x / length;
                normals[(baseCount + e) * 3 + 1] = y / length;
                normals[(baseCount + e) * 3 + 2] = z / length;
            }

            part.Positions = positions;
            part.Normals = normals;
            part.Indices = merged;
            part.GridIndex = gridIndex;
            part.Scar = scar;
            part.Uv = Extend(part.Uv, 2, baseCount, from, to, along);
            part.Sun = Extend(part.Sun, 1, baseCount, from, to, along);
            part.Sky = Extend(part.Sky, 1, baseCount, from, to, along);
            part.Rock = Extend(part.Rock, 1, baseCount, from, to, along);
            if (part.Rock != null) for (int v = baseCount; v < count; v++) part.Rock[v] = 1f;
            part.Tint = Extend(part.Tint, 1, baseCount, from, to, along);
        }

        private static bool Lower(int u, int v, float[] p)
        {
            float yu = p[u * 3 + 1], yv = p[v * 3 + 1];
            return yu < yv || (yu == yv && u < v);
        }

        /// <summary>(v0, v1, v2) が (a, b, c) と同じ回り方の並べ替えか（偶置換か）。</summary>
        private static bool SameTurn(int a, int b, int c, int v0, int v1, int v2)
        {
            return (v0 == a && v1 == b && v2 == c) || (v0 == b && v1 == c && v2 == a) || (v0 == c && v1 == a && v2 == b);
        }

        /// <summary>
        /// 層ごとの張り出し（m、正で外へ）。above は帽子の岩の下の境界からの高さ。硬い層（Kayenta の 46〜64 m）は 1〜3 m の層が
        /// 交互に出入りし、Wingate（0〜46 m）と Navajo（64 m〜）は浅い。境界の下の軟らかい層はへこむ。
        /// 起伏は向きを持たない 2 面の fbm（縦に伸びた模様にしない）。
        /// </summary>
        private static float Relief(float x, float y, float z, float above, float inX, float inZ, uint seed)
        {
            float wobble = 0.6f * RegionNoise.Fbm(x / 23f, z / 23f, 2, seed + 7u);
            float bedCoord = (above + wobble) / 2.1f;
            int bed = (int)Math.Floor(bedCoord);
            float inside = bedCoord - bed;
            float hard = RegionNoise.Hash01(bed, 17, seed + 11u) - 0.5f;
            float nextHard = RegionNoise.Hash01(bed + 1, 17, seed + 11u) - 0.5f;
            // 層の境で 0.35 層ぶん（約 0.7 m）かけて移る（角が立ちすぎない段）
            float step = hard + (nextHard - hard) * RegionNoise.Smooth(0.82f, 1f, inside);
            float strength = above < 0f ? 0f : above < 46f ? 0.45f : above < 64f ? 1.1f : 0.35f;
            float relief = step * strength;
            if (above < 0f) relief -= 0.7f * RegionNoise.Smooth(-1f, -6f, above);
            float wx = Math.Abs(inZ), wz = Math.Abs(inX);
            float rough = wx * RegionNoise.Fbm(x / 8.5f, y / 6f, 3, seed + 13u) + wz * RegionNoise.Fbm(z / 8.5f, y / 6f, 3, seed + 17u);
            float fine = wx * RegionNoise.Fbm(x / 2.8f, y / 2.2f, 2, seed + 19u) + wz * RegionNoise.Fbm(z / 2.8f, y / 2.2f, 2, seed + 23u);
            return relief + 0.55f * rough + 0.18f * fine;
        }

        /// <summary>
        /// 崩落跡の押し込み（m、正で奥へ）と印（0〜1）。輪郭は崩落跡の面の上で、上端は層理に沿う水平、横は 3 m ごとに段の付いた割れ目、
        /// 下端は段々。内側は 2 枚の傾いた割れ面のうち浅い方まで押し込み、縁の 0.5 m で立ち上がる。
        /// </summary>
        private static float Carve(float[] sites, float minX, float minZ, float cell, float x, float y, float z, float inX, float inZ, out float mark)
        {
            mark = 0f;
            float push = 0f;
            for (int s = 0; s < sites.Length; s += SiteStride)
            {
                float cx = minX + sites[s + SiteX] * cell, cz = minZ + sites[s + SiteZ] * cell;
                float nx = sites[s + SiteInX], nz = sites[s + SiteInZ];
                float dx = x - cx, dz = z - cz;
                float depthIn = dx * nx + dz * nz;
                if (depthIn < -8f || depthIn > 8f) continue;
                if (nx * inX + nz * inZ < 0.3f) continue;
                float u = dx * -nz + dz * nx;
                float v = y - sites[s + SiteY];
                float halfW = 0.5f * sites[s + SiteWidth], halfH = 0.5f * sites[s + SiteHeight];
                if (Math.Abs(u) > halfW + 4f || Math.Abs(v) > halfH + 4f) continue;
                int row = (int)Math.Floor(v / 3f);
                uint key = unchecked((uint)(s * 31 + 7));
                float side = halfW * (0.72f + 0.28f * RegionNoise.Hash01(row, u > 0f ? 1 : 0, key));
                int column = (int)Math.Floor(u / 2.5f);
                float bottom = -halfH * (0.6f + 0.4f * RegionNoise.Hash01(column, 3, key));
                float edge = Math.Min(Math.Min(side - Math.Abs(u), halfH - v), v - bottom);
                if (edge <= 0f) continue;
                float rise = RegionNoise.Smooth(0f, 0.5f, edge);
                float depth = sites[s + SiteDepth];
                float plane = Math.Min(depth * (0.75f + 0.25f * u / halfW), depth * (0.85f - 0.2f * v / halfH));
                float here = rise * Math.Max(0.6f, plane);
                if (here > push) { push = here; mark = RegionNoise.Smooth(0f, 0.3f, edge); }
            }
            return push;
        }

        /// <summary>ならした高さの双一次の値と、水平の傾き（m/m）。</summary>
        private static void Gradient(float[] h, int n, float lx, float lz, float cell, out float value, out float gx, out float gz)
        {
            value = Sample(h, n, lx, lz);
            gx = (Sample(h, n, lx + 0.5f, lz) - Sample(h, n, lx - 0.5f, lz)) / cell;
            gz = (Sample(h, n, lx, lz + 0.5f) - Sample(h, n, lx, lz - 0.5f)) / cell;
        }

        private static float Sample(float[] values, int n, float x, float y)
        {
            x = Math.Max(0f, Math.Min(n - 1.001f, x));
            y = Math.Max(0f, Math.Min(n - 1.001f, y));
            int ix = (int)x, iy = (int)y;
            float fx = x - ix, fy = y - iy;
            int i = ix + iy * n;
            float top = values[i] + (values[i + 1] - values[i]) * fx;
            float bottom = values[i + n] + (values[i + n + 1] - values[i + n]) * fx;
            return top + (bottom - top) * fy;
        }

        private static float[] Blur(float[] values, int n)
        {
            var across = new float[values.Length];
            var result = new float[values.Length];
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int l = Math.Max(0, x - 1), r = Math.Min(n - 1, x + 1);
                    across[x + y * n] = 0.25f * values[l + y * n] + 0.5f * values[x + y * n] + 0.25f * values[r + y * n];
                }
            });
            Parallel.For(0, n, y =>
            {
                int u = Math.Max(0, y - 1), d = Math.Min(n - 1, y + 1);
                for (int x = 0; x < n; x++)
                    result[x + y * n] = 0.25f * across[x + u * n] + 0.5f * across[x + y * n] + 0.25f * across[x + d * n];
            });
            return result;
        }

        private static float[] Extend(float[] values, int width, int baseCount, List<int> from, List<int> to, List<float> along)
        {
            if (values == null) return null;
            var result = new float[(baseCount + from.Count) * width];
            Array.Copy(values, result, Math.Min(values.Length, baseCount * width));
            for (int e = 0; e < from.Count; e++)
                for (int k = 0; k < width; k++)
                {
                    float a = values[from[e] * width + k], b = values[to[e] * width + k];
                    result[(baseCount + e) * width + k] = a + (b - a) * along[e];
                }
            return result;
        }
    }
}
