using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    public enum RegionWaterKind : byte
    {
        None = 0,
        Lake = 1,
        River = 2,
    }

    /// <summary>
    /// チャンクの頂点ごとの水（湖と川）。海はチャンクに持たせず、全域の海面が受け持つ。
    /// Level は水面の標高（m）。水が届かない頂点は NaN。流れは東・南向きの速さ（m/s）。
    /// </summary>
    public sealed class RegionChunkWater
    {
        public int Resolution;
        public float[] Level;
        public RegionWaterKind[] Kind;
        public float[] FlowEast;
        public float[] FlowSouth;
        /// <summary>早瀬の度合い 0〜1（川筋の勾配から）。湖は 0。</summary>
        public float[] Rapid;
        public bool Any;

        internal RegionChunkWater(int n)
        {
            Resolution = n;
            Level = new float[n * n];
            for (int i = 0; i < Level.Length; i++) Level[i] = float.NaN;
            Kind = new RegionWaterKind[n * n];
            FlowEast = new float[n * n];
            FlowSouth = new float[n * n];
            Rapid = new float[n * n];
        }
    }

    /// <summary>
    /// 3D のチャンクへ、2D の拡大地図と同じ川筋（広域の流れ先へ向かう曲線）と湖の水位を写す。
    /// 川は川床を掘って岸を水面へつなぎ、湖は水位から湖底を下げる。値は世界座標と広域データだけで決まるので、
    /// 隣のチャンクと共有する辺で同じになる。
    /// </summary>
    public static partial class RegionDetailBuilder
    {
        /// <summary>早瀬とみなす川筋の勾配（高さ / 水平距離）の下限と上限。</summary>
        private const float RapidSlopeLow = 0.004f;
        private const float RapidSlopeHigh = 0.04f;

        internal sealed class WaterWindow
        {
            internal int Cx0, Cy0, W, H;
            internal float CoarseCell;
            internal List<RiverPiece> Pieces;
            internal List<int>[] Bins;
            internal float[] LakeLevel;
            internal float[] LakeBank;

            internal bool HasRivers => Pieces != null && Pieces.Count > 0;
            internal bool HasLakes => LakeBank != null;
            internal bool Empty => !HasRivers && !HasLakes;
        }

        /// <summary>チャンク（とその外周 1 セル）を覆う広域セルの窓に、川筋と湖の水位を用意する。</summary>
        internal static WaterWindow BuildWaterWindow(RegionData region, double minEastM, double minSouthM, float sizeMeters,
            bool rivers)
        {
            int coarse = region.Resolution;
            float coarseCell = region.CellMeters;
            int cx0 = (int)Math.Floor(minEastM / coarseCell - 0.5) - Margin;
            int cy0 = (int)Math.Floor(minSouthM / coarseCell - 0.5) - Margin;
            int w = (int)Math.Ceiling((minEastM + sizeMeters) / coarseCell - 0.5) + Margin - cx0 + 1;
            int h = (int)Math.Ceiling((minSouthM + sizeMeters) / coarseCell - 0.5) + Margin - cy0 + 1;
            var window = new WaterWindow { Cx0 = cx0, Cy0 = cy0, W = w, H = h, CoarseCell = coarseCell };

            int count = w * h;
            float[] lakeLevel = null;
            bool[] lakeKnown = null;
            var source = new int[count];
            for (int y = 0; y < h; y++)
            {
                int ry = ClampInt(cy0 + y, 0, coarse - 1);
                for (int x = 0; x < w; x++)
                {
                    int rx = ClampInt(cx0 + x, 0, coarse - 1);
                    int r = rx + ry * coarse;
                    int i = x + y * w;
                    source[i] = r;
                    if (region.LakeDepth[r] > 0f && region.Height[r] > 0f)
                    {
                        if (lakeLevel == null)
                        {
                            lakeLevel = new float[count];
                            lakeKnown = new bool[count];
                        }
                        lakeLevel[i] = region.Height[r] + region.LakeDepth[r];
                        lakeKnown[i] = true;
                    }
                }
            }
            if (lakeLevel != null)
            {
                SpreadKnown(lakeLevel, lakeKnown, w, h);
                var bank = new float[count];
                for (int i = 0; i < count; i++)
                {
                    int r = source[i];
                    bank[i] = region.LakeDepth[r] > 0f && region.Height[r] > 0f
                        ? region.LakeDepth[r]
                        : -Math.Max(0.1f, Math.Abs(region.Height[r] - lakeLevel[i]));
                }
                window.LakeLevel = lakeLevel;
                window.LakeBank = bank;
            }

            if (rivers)
            {
                window.Pieces = BuildRiverPieces(region, cx0, cy0, w, h, RegionGenerator.RiverThreshold(region), coarseCell);
                window.Bins = BinRiverPieces(window.Pieces, w, h, coarseCell);
            }
            return window;
        }

        /// <summary>
        /// 1 点の水。qx・qy は広域の格子での位置（セルの中心が整数）。height は地形の標高で、川床と湖底の分だけ書き換える。
        /// 戻り値は水の種類。level は水面（水が届かない所は NaN）、cover は頂点が水に覆われる割合。
        /// </summary>
        internal static RegionWaterKind SampleWater(WaterWindow window, float qx, float qy, float cell, ref float height,
            out float level, out float flowEast, out float flowSouth, out float rapid, out float cover)
        {
            level = float.NaN;
            flowEast = 0f;
            flowSouth = 0f;
            rapid = 0f;
            cover = 0f;
            if (window == null || height <= 0f) return RegionWaterKind.None;
            float rx = qx - window.Cx0;
            float ry = qy - window.Cy0;
            RegionWaterKind kind = RegionWaterKind.None;

            if (window.HasRivers && NearestRiverPiece(window, rx, ry, out float riverLevel, out float edge, out float width,
                    out float dirX, out float dirY, out float slope))
            {
                float bank = Math.Max(14f, 2.2f * width);
                if (edge < bank)
                {
                    if (riverLevel < 0.3f) riverLevel = 0.3f;
                    float depth = Math.Min(2.5f, 0.5f + 0.03f * width);
                    if (edge <= 0f)
                    {
                        // 岸から川の中ほどへ、水面の高さから川床へ下げる（岸に段を作らない）
                        float inner = RegionNoise.Smooth(0f, Math.Max(1f, Math.Min(width * 0.5f, 4f)), -edge);
                        height = Math.Max(0.1f, riverLevel - depth * inner);
                    }
                    else
                    {
                        float k = RegionNoise.Smooth(0f, bank, edge);
                        float lip = riverLevel + 0.4f * RegionNoise.Smooth(0f, 3f, edge);
                        height = lip + (height - lip) * k;
                    }
                    // 岸の外 1 セルまでは水面を延ばす（地形の下へ潜って水際が切れない）
                    if (edge < cell)
                    {
                        level = riverLevel;
                        rapid = RegionNoise.Smooth(RapidSlopeLow, RapidSlopeHigh, slope);
                        float speed = 0.35f + 1.65f * rapid;
                        flowEast = dirX * speed;
                        flowSouth = dirY * speed;
                        kind = edge <= 0f ? RegionWaterKind.River : RegionWaterKind.None;
                    }
                    float c = 0.5f - edge / cell;
                    if (c > 0f) cover = Math.Min(1f, c) * Clamp(width / (1.1f * cell), 0.3f, 0.92f);
                }
            }

            if (window.HasLakes)
            {
                float lakeLevel = Bilinear(window.LakeLevel, window.W, window.H, rx, ry);
                float depth = Bilinear(window.LakeBank, window.W, window.H, rx, ry);
                if (depth > 0f)
                {
                    height = Math.Max(0.1f, lakeLevel - depth);
                    level = lakeLevel;
                    flowEast = flowSouth = rapid = 0f;
                    cover = 1f;
                    kind = RegionWaterKind.Lake;
                }
                else if (float.IsNaN(level) && depth > -3f)
                {
                    // 湖岸のすぐ外：水面だけ延ばし、地形はそのまま
                    level = lakeLevel;
                }
            }
            return kind;
        }

        /// <summary>
        /// 湖だけ（遠景用）。地形は広域の補間のまま触らない。
        /// </summary>
        internal static float SampleLakeLevel(WaterWindow window, float qx, float qy, out bool inside)
        {
            inside = false;
            if (window == null || !window.HasLakes) return float.NaN;
            float rx = qx - window.Cx0;
            float ry = qy - window.Cy0;
            float depth = Bilinear(window.LakeBank, window.W, window.H, rx, ry);
            if (depth <= -0.5f) return float.NaN;
            inside = depth > 0f;
            return Bilinear(window.LakeLevel, window.W, window.H, rx, ry);
        }

        private static bool NearestRiverPiece(WaterWindow window, float qx, float qy, out float level, out float edge,
            out float width, out float dirX, out float dirY, out float slope)
        {
            level = 0f;
            edge = float.MaxValue;
            width = 0f;
            dirX = 0f;
            dirY = 0f;
            slope = 0f;
            int bx = (int)Math.Floor(qx + 0.5f);
            int by = (int)Math.Floor(qy + 0.5f);
            if (bx < 0 || by < 0 || bx >= window.W || by >= window.H) return false;
            List<int> bin = window.Bins[bx + by * window.W];
            if (bin == null) return false;
            float coarseCell = window.CoarseCell;
            for (int b = 0; b < bin.Count; b++)
            {
                RiverPiece piece = window.Pieces[bin[b]];
                float dx = piece.Bx - piece.Ax;
                float dy = piece.By - piece.Ay;
                float length = dx * dx + dy * dy;
                float t = length > 1e-8f ? ((qx - piece.Ax) * dx + (qy - piece.Ay) * dy) / length : 0f;
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                float ox = qx - (piece.Ax + dx * t);
                float oy = qy - (piece.Ay + dy * t);
                float pieceWidth = piece.Wa + (piece.Wb - piece.Wa) * t;
                float distance = (float)Math.Sqrt(ox * ox + oy * oy) * coarseCell - pieceWidth * 0.5f;
                if (distance < edge)
                {
                    edge = distance;
                    width = pieceWidth;
                    level = piece.Za + (piece.Zb - piece.Za) * t;
                    float span = (float)Math.Sqrt(length);
                    if (span > 1e-4f)
                    {
                        dirX = dx / span;
                        dirY = dy / span;
                        slope = Math.Abs(piece.Za - piece.Zb) / (span * coarseCell);
                    }
                }
            }
            return edge < float.MaxValue;
        }
    }

    /// <summary>
    /// チャンクの水面のメッシュ（UnityEngine 非依存）。座標はチャンク北西角からの m（東・上・南）。
    /// 遠い輪のチャンクは、1 つ細かい輪のチャンクの区画ごとに分ける（細かい輪が来た区画は隠す）。
    /// </summary>
    public sealed class RegionWaterMesh
    {
        public sealed class Cell
        {
            public double MinEastM, MinSouthM;
            public float SizeMeters;
            public float[] Positions;
            /// <summary>頂点ごとに 東向きの流れ・南向きの流れ・早瀬・種類（1 湖、2 川、0 岸の延長）。</summary>
            public float[] Flow;
            public int[] Indices;
            public int VertexCount => Positions.Length / 3;
        }

        public readonly List<Cell> Cells = new List<Cell>();

        /// <summary>湖の内側をまとめる区画のセル数（平らな水面なので大きな四角 1 枚でよい）。</summary>
        private const int LakeBlock = 8;

        public static RegionWaterMesh Build(RegionChunkData chunk, float cellMeters)
        {
            RegionChunkWater water = chunk?.Water;
            if (water == null || !water.Any) return null;
            int n = water.Resolution;
            float step = chunk.CellMeters;
            int split = cellMeters > 0f ? Math.Max(1, (int)Math.Round(chunk.SizeMeters / cellMeters)) : 1;
            int cellsPerSplit = (n - 1 + split - 1) / split;
            float[] level = FilledLevels(water, n);

            var mesh = new RegionWaterMesh();
            var map = new int[n * n];
            var merged = new bool[(n - 1) * (n - 1)];
            for (int sz = 0; sz < split; sz++)
            {
                for (int sx = 0; sx < split; sx++)
                {
                    int x0 = sx * cellsPerSplit, x1 = Math.Min(n - 1, x0 + cellsPerSplit);
                    int z0 = sz * cellsPerSplit, z1 = Math.Min(n - 1, z0 + cellsPerSplit);
                    if (x0 >= x1 || z0 >= z1) continue;
                    for (int i = 0; i < map.Length; i++) map[i] = -1;
                    var positions = new List<float>();
                    var flow = new List<float>();
                    var indices = new List<int>();
                    for (int bz = z0; bz + LakeBlock <= z1; bz += LakeBlock)
                    {
                        for (int bx = x0; bx + LakeBlock <= x1; bx += LakeBlock)
                        {
                            if (!AllLake(water, n, bx, bz)) continue;
                            int a = bx + bz * n, b = a + LakeBlock, c = a + LakeBlock * n, d = c + LakeBlock;
                            int va = Vertex(a, n, step, level, water, map, positions, flow);
                            int vb = Vertex(b, n, step, level, water, map, positions, flow);
                            int vc = Vertex(c, n, step, level, water, map, positions, flow);
                            int vd = Vertex(d, n, step, level, water, map, positions, flow);
                            indices.Add(va); indices.Add(vb); indices.Add(vc);
                            indices.Add(vb); indices.Add(vd); indices.Add(vc);
                            for (int z = bz; z < bz + LakeBlock; z++)
                                for (int x = bx; x < bx + LakeBlock; x++)
                                    merged[x + z * (n - 1)] = true;
                        }
                    }
                    for (int z = z0; z < z1; z++)
                    {
                        for (int x = x0; x < x1; x++)
                        {
                            if (merged[x + z * (n - 1)]) continue;
                            int a = x + z * n, b = a + 1, c = a + n, d = c + 1;
                            if (water.Kind[a] == RegionWaterKind.None && water.Kind[b] == RegionWaterKind.None &&
                                water.Kind[c] == RegionWaterKind.None && water.Kind[d] == RegionWaterKind.None) continue;
                            if (float.IsNaN(level[a]) || float.IsNaN(level[b]) || float.IsNaN(level[c]) || float.IsNaN(level[d]))
                                continue;
                            int va = Vertex(a, n, step, level, water, map, positions, flow);
                            int vb = Vertex(b, n, step, level, water, map, positions, flow);
                            int vc = Vertex(c, n, step, level, water, map, positions, flow);
                            int vd = Vertex(d, n, step, level, water, map, positions, flow);
                            // Unity の Z は南の逆。上から見て時計回り（表）になる順
                            indices.Add(va); indices.Add(vb); indices.Add(vc);
                            indices.Add(vb); indices.Add(vd); indices.Add(vc);
                        }
                    }
                    if (indices.Count == 0) continue;
                    mesh.Cells.Add(new Cell
                    {
                        MinEastM = chunk.MinEastM + x0 * step,
                        MinSouthM = chunk.MinSouthM + z0 * step,
                        SizeMeters = Math.Max(x1 - x0, z1 - z0) * step,
                        Positions = positions.ToArray(),
                        Flow = flow.ToArray(),
                        Indices = indices.ToArray(),
                    });
                }
            }
            return mesh.Cells.Count > 0 ? mesh : null;
        }

        private static bool AllLake(RegionChunkWater water, int n, int x0, int z0)
        {
            float first = water.Level[x0 + z0 * n];
            for (int z = z0; z <= z0 + LakeBlock; z++)
            {
                for (int x = x0; x <= x0 + LakeBlock; x++)
                {
                    int i = x + z * n;
                    if (water.Kind[i] != RegionWaterKind.Lake || water.Level[i] != first) return false;
                }
            }
            return true;
        }

        private static int Vertex(int index, int n, float step, float[] level, RegionChunkWater water, int[] map,
            List<float> positions, List<float> flow)
        {
            if (map[index] >= 0) return map[index];
            int v = positions.Count / 3;
            map[index] = v;
            positions.Add(index % n * step);
            positions.Add(level[index]);
            positions.Add(index / n * step);
            flow.Add(water.FlowEast[index]);
            flow.Add(water.FlowSouth[index]);
            flow.Add(water.Rapid[index]);
            flow.Add((float)water.Kind[index]);
            return v;
        }

        /// <summary>水の無い頂点の水面を、隣の水面の平均で 1 回だけ埋める（水際のセルの外側の角）。</summary>
        internal static float[] FilledLevels(RegionChunkWater water, int n)
        {
            var level = (float[])water.Level.Clone();
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = x + z * n;
                    if (!float.IsNaN(water.Level[i])) continue;
                    float sum = 0f;
                    int found = 0;
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= n || nz >= n) continue;
                            float l = water.Level[nx + nz * n];
                            if (float.IsNaN(l) || water.Kind[nx + nz * n] == RegionWaterKind.None) continue;
                            sum += l;
                            found++;
                        }
                    }
                    if (found > 0) level[i] = sum / found;
                }
            }
            return level;
        }
    }
}
