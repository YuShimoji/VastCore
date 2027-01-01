using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 試作（既定オフ、DS-017 6 節・VCQ-033）。広域の 250 m 格子と近景の 2 m の間に置く、約 8 m 格子の地形。
    /// 地点ごとのノイズでなく、区画の中で水の流れを引いて谷を刻むので、谷と尾根が続く。
    /// 区画は約 8 km。隣と重なる帯で滑らかに混ぜるので、どの区画から読んでも同じ場所は同じ高さになる。
    /// 使うのは <see cref="RegionChunkBuilder.DetailHeight"/> だけで、近景・中景・遠景・植生が同じ値を読む。
    /// </summary>
    internal sealed class RegionMidTerrain
    {
        internal const float Cell = 8f;
        private const int Core = 1024;   // 区画の幅（升）
        private const int Blend = 64;    // 隣と混ぜる帯の半分（升）
        private const int Discard = 64;  // 区画の縁の影響を捨てる幅（升）
        private const int Pad = Blend + Discard;
        private const int N = Core + 2 * Pad;

        /// <summary>1 回あたりの削りの強さ（集水 1 ha の升）。大きいほど谷が深く、尾根が立つ。</summary>
        internal static float Incision = 0.25f;
        /// <summary>集水面積の指数。</summary>
        internal static float AreaPower = 0.45f;
        /// <summary>流れ先への傾きの上限（高さ / 水平距離）。</summary>
        internal static float Talus = 1.4f;
        /// <summary>斜面のならし（1 回あたり）。</summary>
        internal static float Diffusion = 0.05f;
        internal static float Passes = 12f;
        /// <summary>広域の高さへ戻すときの、ぼかしの半径（升）。これより大きい形は広域のまま残る。</summary>
        internal static float AnchorCells = 24f;
        /// <summary>流れを合流させるきっかけの凹凸（m）。</summary>
        internal static float Rough = 0.5f;

        /// <summary>流れ先のゆらぎ（FlowRouter.Jitter）。</summary>
        internal static float FlowJitter = 0.6f;
        /// <summary>流れを引き直す間隔（回）。引き直しがいちばん重い。</summary>
        internal static float RouteEvery = 3f;
        /// <summary>最後のならしの回数。升 1 つ分の粒を消す。</summary>
        internal static float FinalSmooth = 0f;
        /// <summary>2 m へ広げる補間。0 = B スプライン（丸い）、1 = Catmull-Rom（格子の値を通る）。間の値は混ぜる。</summary>
        internal static float Sharp = 1f;
        /// <summary>案B（VGS-007）：1 以上で多方向配分（MFD）と地質別の安息角上限を使う。既定は 0（旧 D8）。</summary>
        internal static float MultiFlow = 0f;
        /// <summary>MFD の勾配指数（大きいほど急な隣へ集中。2.0 は二乗の高速経路）。</summary>
        internal static float MfdPower = 2.0f;
        /// <summary>軟らかい岩での傾き上限（54°超を抑えるため、硬い岩の Talus と地質で補間する）。</summary>
        internal static float SoftTalus = 0.85f;

        private readonly RegionData _region;
        private readonly uint _seed;
        private readonly ConcurrentDictionary<long, Lazy<float[]>> _tiles = new ConcurrentDictionary<long, Lazy<float[]>>();
        internal long BuildMilliseconds;
        internal int TileCount => _tiles.Count;

        internal RegionMidTerrain(RegionData region)
        {
            _region = region ?? throw new ArgumentNullException(nameof(region));
            _seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
        }

        /// <summary>並列のチャンク生成より前に、指定範囲が触れる全区画（境界帯含む）を直列に用意してスレッドプール枯渇を防ぐ。</summary>
        internal void Warm(double minEastM, double minSouthM, double sizeMeters)
        {
            double margin = Blend * (double)Cell + 64.0;
            int tx0 = (int)Math.Floor((minEastM - margin) / (Core * Cell));
            int tx1 = (int)Math.Floor((minEastM + sizeMeters + margin) / (Core * Cell));
            int ty0 = (int)Math.Floor((minSouthM - margin) / (Core * Cell));
            int ty1 = (int)Math.Floor((minSouthM + sizeMeters + margin) / (Core * Cell));
            for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
                _tiles.GetOrAdd(((long)tx << 32) ^ (uint)ty,
                    _ => new Lazy<float[]>(() => Build(tx, ty), LazyThreadSafetyMode.ExecutionAndPublication)).Value.GetHashCode();
        }

        internal float Height(double worldX, double worldY)
        {
            double gx = worldX / Cell, gy = worldY / Cell;
            int tx = (int)Math.Floor(gx / Core), ty = (int)Math.Floor(gy / Core);
            double lx = gx - (double)tx * Core, ly = gy - (double)ty * Core;
            // 区画の辺の両側 Blend 升で、重みの和が 1 になるように隣と混ぜる
            int nx = lx < Blend ? -1 : lx > Core - Blend ? 1 : 0;
            int ny = ly < Blend ? -1 : ly > Core - Blend ? 1 : 0;
            float wx = nx == 0 ? 0f : OtherShare(nx < 0 ? lx : Core - lx);
            float wy = ny == 0 ? 0f : OtherShare(ny < 0 ? ly : Core - ly);
            float h = (1f - wx) * (1f - wy) * Sample(tx, ty, lx, ly);
            if (wx > 0f) h += wx * (1f - wy) * Sample(tx + nx, ty, lx - nx * Core, ly);
            if (wy > 0f) h += (1f - wx) * wy * Sample(tx, ty + ny, lx, ly - ny * Core);
            if (wx > 0f && wy > 0f) h += wx * wy * Sample(tx + nx, ty + ny, lx - nx * Core, ly - ny * Core);
            return h;
        }

        /// <summary>
        /// 確認用：この地点に近い南北の辺で、混ぜる前の 2 区画の高さの差（帯の中央の線、中央値と 95%）。
        /// 混ぜるので段にはならないが、大きいと帯の中で谷がずれて埋まる。
        /// </summary>
        internal void EdgeDisagreement(double worldX, double worldY, out float p50, out float p95)
        {
            double gx = worldX / Cell, gy = worldY / Cell;
            int tx = (int)Math.Floor(gx / Core + 0.5), ty = (int)Math.Floor(gy / Core);
            var gap = new float[Core - 2 * Blend];
            for (int k = 0; k < gap.Length; k++)
                gap[k] = Math.Abs(Sample(tx - 1, ty, Core, k + Blend) - Sample(tx, ty, 0, k + Blend));
            Array.Sort(gap);
            p50 = gap[gap.Length / 2];
            p95 = gap[(int)(gap.Length * 0.95)];
        }

        /// <summary>辺から内側へ d 升の所での、隣の区画の重み（辺で 0.5、Blend で 0）。</summary>
        private static float OtherShare(double d)
        {
            return 1f - RegionNoise.Smooth(-Blend, Blend, (float)d);
        }

        private float Sample(int tx, int ty, double lx, double ly)
        {
            float[] tile = _tiles.GetOrAdd(((long)tx << 32) ^ (uint)ty,
                _ => new Lazy<float[]>(() => Build(tx, ty), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
            return Cubic(tile, (float)(lx + Pad), (float)(ly + Pad));
        }

        private float[] Build(int tx, int ty)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            const int count = N * N;
            double x0 = ((double)tx * Core - Pad) * Cell, y0 = ((double)ty * Core - Pad) * Cell;
            int coarse = _region.Resolution;
            float coarseCell = _region.CellMeters;
            var start = new float[count];
            var h = new float[count];
            var land = new bool[count];
            var fixedCell = new bool[count];
            bool useMfd = MultiFlow > 0.5f;
            float[] localTalus = useMfd ? new float[count] : null;
            float baseErosion = _region.Spec.ErosionStrength > 1e-4f ? _region.Spec.ErosionStrength : 1f;
            Parallel.For(0, N, y =>
            {
                double wy = y0 + y * (double)Cell;
                for (int x = 0; x < N; x++)
                {
                    double wx = x0 + x * (double)Cell;
                    int i = x + y * N;
                    RegionChunkBuilder.WarpDetailPoint(wx, wy, coarseCell, _seed, out float qx, out float qy);
                    float v = RegionChunkBuilder.BaseShape(_region.Height, coarse, qx, qy, wx, wy, _seed);
                    start[i] = v;
                    land[i] = v > 0f;
                    // 湖底は動かさない（水位は広域が持つ）
                    fixedCell[i] = !land[i] || RegionChunkBuilder.SampleCoarseBilinear(_region.LakeDepth, coarse, qx, qy) > 0.05f;
                    h[i] = fixedCell[i] ? v : v + Rough * RegionNoise.Hash01((int)Math.Round(wx / Cell), (int)Math.Round(wy / Cell), _seed + 241u);
                    if (localTalus != null)
                    {
                        float erod = RegionSurfaceState.SampleErodibility(_region, qx, qy);
                        float hard = 1f - RegionNoise.Smooth(0.75f, 1.30f, erod / baseErosion);
                        localTalus[i] = SoftTalus + (Talus - SoftTalus) * hard;
                    }
                }
            });

            float[] rain = Inflow(x0, y0, h, land);
            var router = new FlowRouter(N) { Jitter = FlowJitter, JitterSeed = unchecked(_seed + 242u + (uint)tx * 7349u + (uint)ty * 9151u) };
            var area = new float[count];
            var work = new float[count];
            var strength = new float[count];
            const float hectares = Cell * Cell / 10000f;
            int passes = Math.Max(1, (int)Passes);
            for (int pass = 0; pass < passes; pass++)
            {
                if (pass % Math.Max(1, (int)RouteEvery) == 0)
                {
                    router.Route(h, land);
                    if (useMfd) AccumulateMfd(router, rain, land, area);
                    else router.Accumulate(rain, land, area);
                    Parallel.For(0, count, i => strength[i] = Incision * (float)Math.Pow(area[i] * hectares, AreaPower));
                }
                // 下流から順に解くので、1 回の削りを大きくしても発散しない（広域の EvolveGrid と同じ）
                if (useMfd)
                {
                    InciseMfd(router, h, land, fixedCell, strength, localTalus);
                }
                else
                {
                    for (int o = 0; o < router.Count; o++)
                    {
                        int i = router.Order[o];
                        int r = router.Receiver[i];
                        if (r < 0 || fixedCell[i]) continue;
                        float down = land[r] ? h[r] : 0f;
                        if (h[i] <= down) { h[i] = down + 0.01f; continue; }
                        int step = Math.Abs(r - i);
                        float distance = step == 1 || step == N ? Cell : Cell * 1.4142135f;
                        float f = strength[i] * (Cell / distance);
                        float next = (h[i] + f * down) / (1f + f);
                        if (next - down > Talus * distance) next = down + Talus * distance;
                        h[i] = next;
                    }
                }
                // 削った分だけ全体が沈むので、大きな形を広域の高さへ戻す（隆起の代わり。谷は低く、尾根は高いまま）
                Parallel.For(0, count, i => work[i] = fixedCell[i] ? 0f : start[i] - h[i]);
                Blur(work, (int)AnchorCells);
                Parallel.For(0, count, i => { if (!fixedCell[i]) h[i] = Math.Max(0.1f, h[i] + work[i]); });
                if (Diffusion > 0f) Diffuse(h, work, fixedCell, Diffusion);
            }
            for (int k = 0; k < (int)FinalSmooth; k++) Diffuse(h, work, fixedCell, 0.15f);
            // 残った窪みは水面まで埋める（湖は除く）
            router.Route(h, land);
            for (int i = 0; i < count; i++) if (!fixedCell[i] && router.Filled[i] > h[i]) h[i] = router.Filled[i];
            Interlocked.Add(ref BuildMilliseconds, clock.ElapsedMilliseconds);
            return h;
        }

        private static readonly int[] MfdDx = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] MfdDy = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly float[] MfdDist = { Cell, Cell * 1.4142135f, Cell, Cell * 1.4142135f, Cell, Cell * 1.4142135f, Cell, Cell * 1.4142135f };
        private static readonly float[] MfdContour = { 0.5f, 0.3535534f, 0.5f, 0.3535534f, 0.5f, 0.3535534f, 0.5f, 0.3535534f };

        /// <summary>多方向配分（Freeman/Holmgren MFD）：窪地埋め済み水面 Filled の全下流隣へ勾配の MfdPower 乗で配分する。</summary>
        private static void AccumulateMfd(FlowRouter router, float[] rain, bool[] land, float[] area)
        {
            Array.Clear(area, 0, area.Length);
            for (int o = 0; o < router.Count; o++)
            {
                int i = router.Order[o];
                area[i] = rain != null ? rain[i] : 1f;
            }
            float[] filled = router.Filled;
            float p = Math.Max(0.5f, MfdPower);
            float[] w = new float[8];
            int[] nb = new int[8];
            for (int o = router.Count - 1; o >= 0; o--)
            {
                int i = router.Order[o];
                int cx = i % N, cy = i / N;
                float fi = filled[i];
                float sumW = 0f;
                int cnt = 0;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + MfdDx[k], ny = cy + MfdDy[k];
                    if (nx < 0 || ny < 0 || nx >= N || ny >= N) continue;
                    int j = nx + ny * N;
                    float fj = land[j] ? filled[j] : 0f;
                    float drop = fi - fj;
                    if (drop <= 0f) continue;
                    float slope = drop / MfdDist[k];
                    float wk = MfdContour[k] * (Math.Abs(p - 2f) < 1e-3f ? slope * slope : (float)Math.Pow(slope, p));
                    w[cnt] = wk;
                    nb[cnt] = j;
                    sumW += wk;
                    cnt++;
                }
                if (sumW > 0f)
                {
                    float inv = area[i] / sumW;
                    for (int m = 0; m < cnt; m++)
                    {
                        int j = nb[m];
                        if (land[j]) area[j] += w[m] * inv;
                    }
                }
                else
                {
                    int r = router.Receiver[i];
                    if (r >= 0 && land[r]) area[r] += area[i];
                }
            }
        }

        /// <summary>多方向配分による侵食ステップ：複数下流隣の重み付き平均高さへ向けて削り、8方向線と斜め点線を抑える。</summary>
        private static void InciseMfd(FlowRouter router, float[] h, bool[] land, bool[] fixedCell, float[] strength, float[] localTalus)
        {
            float p = Math.Max(0.5f, MfdPower);
            for (int o = 0; o < router.Count; o++)
            {
                int i = router.Order[o];
                if (fixedCell[i]) continue;
                int cx = i % N, cy = i / N;
                float hi = h[i];
                float sumW = 0f, sumDown = 0f, sumDist = 0f;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + MfdDx[k], ny = cy + MfdDy[k];
                    if (nx < 0 || ny < 0 || nx >= N || ny >= N) continue;
                    int j = nx + ny * N;
                    float hj = land[j] ? h[j] : 0f;
                    float drop = hi - hj;
                    if (drop <= 0f) continue;
                    float dist = MfdDist[k];
                    float slope = drop / dist;
                    float wk = MfdContour[k] * (Math.Abs(p - 2f) < 1e-3f ? slope * slope : (float)Math.Pow(slope, p));
                    sumW += wk;
                    sumDown += wk * hj;
                    sumDist += wk * dist;
                }
                float down, distance;
                if (sumW > 0f)
                {
                    down = sumDown / sumW;
                    distance = sumDist / sumW;
                }
                else
                {
                    int r = router.Receiver[i];
                    if (r < 0) continue;
                    down = land[r] ? h[r] : 0f;
                    if (hi <= down) { h[i] = down + 0.01f; continue; }
                    int step = Math.Abs(r - i);
                    distance = step == 1 || step == N ? Cell : Cell * 1.4142135f;
                }
                float f = strength[i] * (Cell / distance);
                float next = (hi + f * down) / (1f + f);
                float talus = localTalus[i];
                if (next - down > talus * distance) next = down + talus * distance;
                h[i] = next;
            }
        }

        /// <summary>
        /// 升ごとの雨（1）に、区画の外から広域の川が運び込む水を足す。これが無いと、大きな川が区画の縁で
        /// 小川から始まり、隣の区画と谷の深さが合わない。
        /// </summary>
        private float[] Inflow(double x0, double y0, float[] h, bool[] land)
        {
            var rain = new float[N * N];
            for (int i = 0; i < rain.Length; i++) rain[i] = 1f;
            int[] down = _region.Downstream;
            if (down == null) return rain;
            int coarse = _region.Resolution;
            float cc = _region.CellMeters, ratio = cc * cc / (Cell * Cell);
            int cx0 = Math.Max(0, (int)(x0 / cc) - 2), cx1 = Math.Min(coarse - 1, (int)((x0 + N * Cell) / cc) + 2);
            int cy0 = Math.Max(0, (int)(y0 / cc) - 2), cy1 = Math.Min(coarse - 1, (int)((y0 + N * Cell) / cc) + 2);
            for (int cy = cy0; cy <= cy1; cy++)
            for (int cx = cx0; cx <= cx1; cx++)
            {
                int r = cx + cy * coarse, d = down[r];
                if (d < 0) continue;
                if (Inside(cx, cy, x0, y0, cc, out _, out _) || !Inside(d % coarse, d / coarse, x0, y0, cc, out int fx, out int fy)) continue;
                int best = -1, reach = (int)(cc / Cell * 0.5f);
                for (int y = Math.Max(1, fy - reach); y <= Math.Min(N - 2, fy + reach); y++)
                for (int x = Math.Max(1, fx - reach); x <= Math.Min(N - 2, fx + reach); x++)
                {
                    int i = x + y * N;
                    if (land[i] && (best < 0 || h[i] < h[best])) best = i;
                }
                if (best >= 0) rain[best] += _region.Flow[r] * ratio;
            }
            return rain;
        }

        private static bool Inside(int cx, int cy, double x0, double y0, float cc, out int fx, out int fy)
        {
            fx = (int)Math.Floor(((cx + 0.5) * cc - x0) / Cell);
            fy = (int)Math.Floor(((cy + 0.5) * cc - y0) / Cell);
            return fx >= 0 && fy >= 0 && fx < N && fy < N;
        }

        private static void Diffuse(float[] h, float[] previous, bool[] fixedCell, float amount)
        {
            Array.Copy(h, previous, h.Length);
            Parallel.For(1, N - 1, y =>
            {
                for (int x = 1; x < N - 1; x++)
                {
                    int i = x + y * N;
                    if (fixedCell[i]) continue;
                    h[i] = Math.Max(0.1f, previous[i] + amount *
                        (Math.Max(0f, previous[i - 1]) + Math.Max(0f, previous[i + 1]) + Math.Max(0f, previous[i - N]) + Math.Max(0f, previous[i + N]) - 4f * previous[i]));
                }
            });
        }

        /// <summary>箱ぼかしを縦横 2 回ずつ（ほぼガウス）。縁は端の値を延ばす。</summary>
        private static void Blur(float[] a, int r)
        {
            if (r <= 0) return;
            for (int pass = 0; pass < 4; pass++)
            {
                bool rows = (pass & 1) == 0;
                Parallel.For(0, N, () => new float[N], (line, _, tmp) =>
                {
                    int origin = rows ? line * N : line, step = rows ? 1 : N;
                    double sum = 0;
                    for (int k = -r; k <= r; k++) sum += a[origin + Math.Clamp(k, 0, N - 1) * step];
                    for (int k = 0; k < N; k++)
                    {
                        tmp[k] = (float)(sum / (2 * r + 1));
                        sum += a[origin + Math.Min(N - 1, k + r + 1) * step] - a[origin + Math.Max(0, k - r) * step];
                    }
                    for (int k = 0; k < N; k++) a[origin + k * step] = tmp[k];
                    return tmp;
                }, _ => { });
            }
        }

        /// <summary>8 m の升から 2 m へ広げる 3 次の補間。傾きは升の線で折れない。</summary>
        private static float Cubic(float[] a, float x, float y)
        {
            int ix = (int)x, iy = (int)y;
            float fx = x - ix, fy = y - iy, sum = 0f;
            for (int j = 0; j < 4; j++)
            {
                int row = (iy - 1 + j) * N + ix - 1;
                sum += Weight(j, fy) * (Weight(0, fx) * a[row] + Weight(1, fx) * a[row + 1] + Weight(2, fx) * a[row + 2] + Weight(3, fx) * a[row + 3]);
            }
            return sum;
        }

        private static float Weight(int k, float t)
        {
            float t2 = t * t, t3 = t2 * t, u = 1f - t;
            float spline, exact;
            if (k == 0) { spline = u * u * u / 6f; exact = 0.5f * (-t3 + 2f * t2 - t); }
            else if (k == 1) { spline = (3f * t3 - 6f * t2 + 4f) / 6f; exact = 0.5f * (3f * t3 - 5f * t2 + 2f); }
            else if (k == 2) { spline = (3f * u * u * u - 6f * u * u + 4f) / 6f; exact = 0.5f * (-3f * t3 + 4f * t2 + t); }
            else { spline = t3 / 6f; exact = 0.5f * (t3 - t2); }
            return spline + (exact - spline) * Sharp;
        }
    }
}
