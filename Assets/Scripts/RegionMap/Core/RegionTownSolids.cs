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
    }

    /// <summary>地面の地図に描いた樹木 1 本（東・南の m）。</summary>
    public struct RegionTownTree
    {
        public float X, Y, Radius, Height;
        public uint Key;
    }

    /// <summary>
    /// 近景のチャンクに立てる街の建物の頂点（チャンクの左上からの東・高さ・南、m）と、樹木の位置。
    /// 頂点の色は地図と同じ表示の色（0〜255）。三角形は Unity の座標（南を -Z）へ写した時に外が表になる順。
    /// </summary>
    public sealed class RegionTownMesh
    {
        public float[] Positions;
        public float[] Normals;
        public byte[] Colors;
        public int[] Indices;
        public RegionTownTree[] Trees;
        public int BuildingCount;

        public int VertexCount => Positions != null ? Positions.Length / 3 : 0;
    }

    /// <summary>
    /// 2D の街区の展開（RegionDevelopmentSiteRendering）から、近景のチャンクに建物の箱と屋根を作る。
    /// 地図の屋根の色と同じ場所・同じ形に立つので、上から見た 2D の地図と 3D がずれない。
    /// </summary>
    internal static class RegionTownSolids
    {
        // 壁の色（表示の色）。戸建ては明るい外壁、平屋根の建物はコンクリートと煉瓦、倉庫は金属の板
        private static readonly byte[] HouseWalls = { 226, 222, 210,  214, 206, 190,  236, 234, 228,  196, 188, 172,  220, 212, 198,  184, 180, 174 };
        private static readonly byte[] BlockWalls = { 182, 180, 174,  164, 160, 152,  198, 192, 180,  150, 120, 104,  140, 142, 146,  206, 202, 194 };
        private static readonly byte[] ShedWalls = { 176, 180, 182,  158, 164, 168,  196, 192, 180,  138, 146, 142 };

        internal static RegionTownMesh Build(RegionChunkData chunk)
        {
            RegionData data = chunk.TerrainData;
            if (data == null || data.Development == null) return null;
            var solids = new List<RegionTownSolid>();
            var trees = new List<RegionTownTree>();
            float minX = (float)chunk.MinEastM, minY = (float)chunk.MinSouthM;
            RegionDevelopmentSiteRendering.Collect(data, minX, minY, minX + chunk.SizeMeters, minY + chunk.SizeMeters, solids, trees);
            if (solids.Count == 0 && trees.Count == 0) return null;

            var mesh = new Builder(chunk);
            foreach (RegionTownSolid solid in solids) mesh.Add(solid);
            for (int i = 0; i < trees.Count; i++)
            {
                RegionTownTree tree = trees[i];
                if (chunk.TerrainData.LakeDepth[chunk.TerrainData.Index(
                    Math.Min(chunk.Resolution - 1, (int)((tree.X - chunk.MinEastM) / chunk.CellMeters + 0.5)),
                    Math.Min(chunk.Resolution - 1, (int)((tree.Y - chunk.MinSouthM) / chunk.CellMeters + 0.5)))] > 0f)
                    trees[i] = default;
            }
            trees.RemoveAll(t => t.Height <= 0f);
            foreach (RegionTownTree tree in trees) mesh.AddTree(tree);
            return new RegionTownMesh
            {
                Positions = mesh.Positions.ToArray(),
                Normals = mesh.Normals.ToArray(),
                Colors = mesh.Colors.ToArray(),
                Indices = mesh.Indices.ToArray(),
                Trees = trees.ToArray(),
                BuildingCount = solids.Count,
            };
        }

        private sealed class Builder
        {
            internal readonly List<float> Positions = new List<float>();
            internal readonly List<float> Normals = new List<float>();
            internal readonly List<byte> Colors = new List<byte>();
            internal readonly List<int> Indices = new List<int>();
            private readonly RegionChunkData _chunk;

            internal Builder(RegionChunkData chunk) { _chunk = chunk; }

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

                float eave, ridge;
                byte[] walls;
                switch (s.Roof)
                {
                    case RegionTownRoof.Gable:
                    case RegionTownRoof.Hip:
                        eave = high + s.Height * 0.58f;
                        ridge = high + s.Height;
                        walls = HouseWalls;
                        break;
                    case RegionTownRoof.Ribbed:
                        eave = high + s.Height - 1.3f;
                        ridge = high + s.Height;
                        walls = ShedWalls;
                        break;
                    default:
                        eave = ridge = high + s.Height;
                        walls = BlockWalls;
                        break;
                }
                int pick = (int)(tone * (walls.Length / 3)) % (walls.Length / 3);
                byte wr = (byte)(walls[pick * 3] * 0.8f), wg = (byte)(walls[pick * 3 + 1] * 0.8f), wb = (byte)(walls[pick * 3 + 2] * 0.8f);

                // 壁：足もとは少し暗く（地面との接し方）
                for (int k = 0; k < 4; k++)
                {
                    int n = (k + 1) & 3;
                    Wall(cx[k], cy[k], cx[n], cy[n], low, eave, s.X, s.Y, wr, wg, wb);
                }

                // 地図の屋根の色は真上の写真の明るさ。斜めから日を受ける 3D の面では少し落とす
                byte rr = (byte)(s.R * 0.86f), rg = (byte)(s.G * 0.86f), rb = (byte)(s.B * 0.86f);
                switch (s.Roof)
                {
                    case RegionTownRoof.Flat:
                        Quad(P(cx[0], eave, cy[0]), P(cx[1], eave, cy[1]), P(cx[2], eave, cy[2]), P(cx[3], eave, cy[3]),
                            new Vec(0f, 1f, 0f), rr, rg, rb, 1f, 1f);
                        break;
                    case RegionTownRoof.Gable:
                    case RegionTownRoof.Ribbed:
                    {
                        // 棟は U に沿う。両側の斜面と、短い辺の三角の妻壁
                        Vec r0 = P(s.X - s.HalfU * ax, ridge, s.Y - s.HalfU * ay);
                        Vec r1 = P(s.X + s.HalfU * ax, ridge, s.Y + s.HalfU * ay);
                        Vec e0 = P(cx[0], eave, cy[0]), e1 = P(cx[1], eave, cy[1]), e2 = P(cx[2], eave, cy[2]), e3 = P(cx[3], eave, cy[3]);
                        Quad(e0, e1, r1, r0, Outward(e0, e1, r1, s.X, s.Y, -1f), rr, rg, rb, 1f, 1f);
                        Quad(e2, e3, r0, r1, Outward(e2, e3, r0, s.X, s.Y, -1f), rr, rg, rb, 1f, 1f);
                        Tri(e3, e0, r0, Outward(e3, e0, r0, s.X, s.Y, 0f), wr, wg, wb);
                        Tri(e1, e2, r1, Outward(e1, e2, r1, s.X, s.Y, 0f), wr, wg, wb);
                        break;
                    }
                    case RegionTownRoof.Hip:
                    {
                        // 寄棟：棟は両端から短い辺の半分だけ内へ
                        float inset = Math.Min(s.HalfV, s.HalfU * 0.9f);
                        float reach = s.HalfU - inset;
                        Vec r0 = P(s.X - reach * ax, ridge, s.Y - reach * ay);
                        Vec r1 = P(s.X + reach * ax, ridge, s.Y + reach * ay);
                        Vec e0 = P(cx[0], eave, cy[0]), e1 = P(cx[1], eave, cy[1]), e2 = P(cx[2], eave, cy[2]), e3 = P(cx[3], eave, cy[3]);
                        Quad(e0, e1, r1, r0, Outward(e0, e1, r1, s.X, s.Y, -1f), rr, rg, rb, 1f, 1f);
                        Quad(e2, e3, r0, r1, Outward(e2, e3, r0, s.X, s.Y, -1f), rr, rg, rb, 1f, 1f);
                        Tri(e3, e0, r0, Outward(e3, e0, r0, s.X, s.Y, -1f), rr, rg, rb);
                        Tri(e1, e2, r1, Outward(e1, e2, r1, s.X, s.Y, -1f), rr, rg, rb);
                        break;
                    }
                }
            }

            /// <summary>
            /// 街路樹・庭木：細い幹と、でこぼこの丸い樹冠。樹冠の横の半径は地図の樹冠と同じ。
            /// 林の木の型（葉のカード）は上から 100 m 離れると細く透けるので、街では塊の形にする。
            /// </summary>
            internal void AddTree(RegionTownTree t)
            {
                const int Rings = 5, Sides = 9;
                float ground = _chunk.HeightAt(t.X, t.Y) - 0.15f;
                float radius = t.Radius;
                float tall = Math.Min(radius * 0.95f, t.Height * 0.42f);
                float centerY = ground + t.Height - tall;
                uint key = t.Key;
                float tone = RegionNoise.Hash01((int)(key & 0xffff), (int)(key >> 16), 77u);
                float lr = 52f + 24f * tone, lg = 84f + 24f * tone, lb = 40f + 14f * tone;

                // 幹（四角柱）
                float trunk = Math.Max(0.12f, radius * 0.07f);
                var tx = new float[4];
                var ty = new float[4];
                for (int k = 0; k < 4; k++)
                {
                    double a = k * Math.PI * 0.5 + 0.4;
                    tx[k] = t.X + trunk * (float)Math.Cos(a);
                    ty[k] = t.Y + trunk * (float)Math.Sin(a);
                }
                for (int k = 0; k < 4; k++)
                {
                    int n = (k + 1) & 3;
                    Wall(tx[k], ty[k], tx[n], ty[n], ground, centerY, t.X, t.Y, 86, 70, 54);
                }

                // 樹冠：緯度の輪 Rings 本と両極。頂点ごとに半径を揺らし、上ほど明るく下ほど暗い
                Vec Point(int ring, int side, out Vec normal)
                {
                    double polar = Math.PI * (ring + 1) / (Rings + 1);
                    double azimuth = 2.0 * Math.PI * side / Sides + ring * 0.37;
                    float lump = 0.84f + 0.3f * RegionNoise.Hash01(ring * 31 + side, (int)(key & 0xfff), key + 9u);
                    float sx = (float)(Math.Sin(polar) * Math.Cos(azimuth));
                    float sz = (float)(Math.Sin(polar) * Math.Sin(azimuth));
                    float sy = (float)Math.Cos(polar);
                    normal = new Vec(sx, sy, sz).Normalized();
                    return P(t.X + sx * radius * lump, centerY + sy * tall * lump, t.Y + sz * radius * lump);
                }
                int start = Positions.Count / 3;
                for (int ring = 0; ring < Rings; ring++)
                for (int side = 0; side < Sides; side++)
                {
                    Vec p = Point(ring, side, out Vec n);
                    float up = 1f - (ring + 1f) / (Rings + 1f);
                    float shade = 0.68f + 0.5f * up + 0.16f * (RegionNoise.Hash01(ring, side, key + 3u) - 0.5f);
                    Vertex(p, n, (byte)Math.Min(255f, lr * shade), (byte)Math.Min(255f, lg * shade), (byte)Math.Min(255f, lb * shade), 1f);
                }
                int top = Positions.Count / 3;
                Vertex(P(t.X, centerY + tall, t.Y), new Vec(0f, 1f, 0f), (byte)Math.Min(255f, lr * 1.2f), (byte)Math.Min(255f, lg * 1.2f), (byte)Math.Min(255f, lb * 1.2f), 1f);
                int bottom = Positions.Count / 3;
                Vertex(P(t.X, centerY - tall * 0.8f, t.Y), new Vec(0f, -1f, 0f), (byte)(lr * 0.6f), (byte)(lg * 0.6f), (byte)(lb * 0.6f), 1f);
                for (int side = 0; side < Sides; side++)
                {
                    int next = (side + 1) % Sides;
                    CrownFace(top, start + side, start + next);
                    CrownFace(bottom, start + (Rings - 1) * Sides + next, start + (Rings - 1) * Sides + side);
                    for (int ring = 0; ring < Rings - 1; ring++)
                    {
                        int a = start + ring * Sides + side, b = start + ring * Sides + next;
                        int c = start + (ring + 1) * Sides + side, d = start + (ring + 1) * Sides + next;
                        CrownFace(a, c, b);
                        CrownFace(b, c, d);
                    }
                }
            }

            /// <summary>樹冠の三角形。外向きは三角形の中心から幹の軸へ向かう向きの逆で決める。</summary>
            private void CrownFace(int i0, int i1, int i2)
            {
                Vec a = At(i0), b = At(i1), c = At(i2);
                Vec n = Cross(Sub(b, a), Sub(c, a));
                Vec m = new Vec((a.X + b.X + c.X) / 3f, (a.Y + b.Y + c.Y) / 3f, (a.Z + b.Z + c.Z) / 3f);
                Vec o = new Vec(Normals[i0 * 3] + Normals[i1 * 3] + Normals[i2 * 3],
                    Normals[i0 * 3 + 1] + Normals[i1 * 3 + 1] + Normals[i2 * 3 + 1],
                    Normals[i0 * 3 + 2] + Normals[i1 * 3 + 2] + Normals[i2 * 3 + 2]);
                bool inward = n.X * o.X + n.Y * o.Y + n.Z * o.Z < 0f;
                Indices.Add(i0);
                Indices.Add(inward ? i1 : i2);
                Indices.Add(inward ? i2 : i1);
            }

            private Vec At(int i) => new Vec(Positions[i * 3], Positions[i * 3 + 1], Positions[i * 3 + 2]);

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
                // 北東から南西へ少し色を振ると、同じ色の箱が平らに見えない（光の向きは影で決まる）
                Quad(a, bb, c, d, normal, r, g, b, 0.74f, 1f);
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

            private void Quad(Vec a, Vec b, Vec c, Vec d, Vec normal, byte r, byte g, byte bl, float bottomShade, float topShade)
            {
                int start = Positions.Count / 3;
                Vertex(a, normal, r, g, bl, bottomShade);
                Vertex(b, normal, r, g, bl, bottomShade);
                Vertex(c, normal, r, g, bl, topShade);
                Vertex(d, normal, r, g, bl, topShade);
                Face(start, start + 1, start + 2, a, b, c, normal);
                Face(start, start + 2, start + 3, a, c, d, normal);
            }

            private void Tri(Vec a, Vec b, Vec c, Vec normal, byte r, byte g, byte bl)
            {
                int start = Positions.Count / 3;
                Vertex(a, normal, r, g, bl, 1f);
                Vertex(b, normal, r, g, bl, 1f);
                Vertex(c, normal, r, g, bl, 1f);
                Face(start, start + 1, start + 2, a, b, c, normal);
            }

            private void Vertex(Vec p, Vec n, byte r, byte g, byte b, float shade)
            {
                Positions.Add(p.X); Positions.Add(p.Y); Positions.Add(p.Z);
                Normals.Add(n.X); Normals.Add(n.Y); Normals.Add(n.Z);
                Colors.Add((byte)(r * shade)); Colors.Add((byte)(g * shade)); Colors.Add((byte)(b * shade)); Colors.Add(255);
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
