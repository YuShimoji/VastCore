using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 1 回の「掘る」。太さの同じ線分（始点と終点が同じなら球）で地面を削る。座標は m で、X は東、Y は上、Z は南。
    /// 地形そのものは変えず、この記録を順に重ねると同じ穴が出る（保存と、あとの追加の土台）。
    /// </summary>
    [Serializable]
    public struct RegionDigEdit
    {
        public float Ax, Ay, Az;
        public float Bx, By, Bz;
        public float Radius;
        /// <summary>壁の凹凸の大きさ（m）。0 でなめらか。</summary>
        public float Roughness;
        /// <summary>true なら <see cref="FloorY"/> より下を削らない（歩ける平らな床）。</summary>
        public bool HasFloor;
        public float FloorY;

        public static RegionDigEdit Sphere(float x, float y, float z, float radius, float roughness)
        {
            return new RegionDigEdit { Ax = x, Ay = y, Az = z, Bx = x, By = y, Bz = z, Radius = radius, Roughness = roughness };
        }
    }

    /// <summary>掘れる範囲の置き方。範囲の縁は、周りの高さ場の升目の線に合わせる。</summary>
    public sealed class RegionDigVolumeSpec
    {
        public float MinX, MinZ;
        /// <summary>一辺（m）。<see cref="VoxelMeters"/> × <see cref="RegionDigVolume.BrickCells"/> の倍数。</summary>
        public float SizeMeters = 48f;
        public float VoxelMeters = 0.25f;
        /// <summary>範囲の中の一番低い地面から、下へ掘れる深さ（m）。</summary>
        public float DepthMeters = 10f;
        /// <summary>掘った面と元の地面の角を丸める幅（m）。升目より細い角を残さないので、縁がぎざぎざにならない。</summary>
        public float BlendMeters = 0.5f;
        public uint Seed = 1u;
    }

    /// <summary>1 区画（32³ 升）のメッシュ。UnityEngine に依存しない配列だけを持つ。</summary>
    public sealed class RegionDigBrick
    {
        public int Index;
        public float[] Positions, Normals;
        /// <summary>頂点ごとに、元の地面からの深さ（m）。元の地面のままの所は正確に 0。</summary>
        public float[] Depth;
        /// <summary>
        /// 頂点ごとの、掘った縁までの符号付きの距離（m）。元の地面の側が負、掘った面の側が正で、縁でちょうど 0。
        /// 草と土の境をこの 0 の線で描くと、升目より細かくなめらかに出る。穴から離れた所は -<see cref="RegionDigVolume.CutRange"/>。
        /// </summary>
        public float[] Cut;
        /// <summary>頂点ごとの空の開け具合（0〜1）。元の地面のままの所は 1。</summary>
        public float[] Sky;
        public int[] Indices;
        public int VertexCount => Positions.Length / 3;
        public int TriangleCount => Indices.Length / 3;
    }

    /// <summary>
    /// 高さ場の一部を置き換える、掘れる体積。密度は「元の地面までの近似の距離」（岩の中が正）で、掘った所だけ削る。
    /// 掘っていない所の頂点は元の地面の高さそのもの、範囲の縁の頂点は高さ場の三角形の辺の上に置くので、周りの地形と隙間なく続く。
    /// 掘ると、触れた区画だけを作り直せばよい（<see cref="Apply"/> が区画の番号を返す）。
    /// 縁から <see cref="WallMeters"/> 以内と底は削れない。
    /// </summary>
    public sealed class RegionDigVolume
    {
        public const int BrickCells = 32;
        /// <summary>範囲の縁と底に残す厚さ（m）。</summary>
        public const float WallMeters = 1.25f;
        public const float CutRange = 1f;
        private const float NoiseReach = 2.4f;
        private const float RangeMeters = 8f;
        private const float ToShort = 32767f / RangeMeters;
        private const float ToMeters = RangeMeters / 32767f;

        public readonly RegionDigVolumeSpec Spec;
        /// <summary>区画の数（東西と南北は同じ）。</summary>
        public readonly int BricksX, BricksY;
        public readonly float MinY;
        public float MaxX => Spec.MinX + Spec.SizeMeters;
        public float MaxZ => Spec.MinZ + Spec.SizeMeters;
        public int BrickCount => BricksX * BricksY * BricksX;
        public long DensityBytes => (long)(_density.Length + _cavity.Length) * sizeof(short);
        public IReadOnlyList<RegionDigEdit> Edits => _edits;

        private readonly Func<float, float, float> _height;
        private readonly float _v;
        // 範囲の外側へ 1 つずつ余分に取った格子。[0] が範囲の 1 升外
        private readonly int _nx, _ny;
        // 掘った空洞の壁までの距離（空洞の中が負）と、それを元の地面と合わせた密度
        private readonly short[] _cavity, _density;
        private readonly float[] _ground, _scale;
        private readonly List<RegionDigEdit> _edits = new List<RegionDigEdit>();

        /// <param name="height">周りの高さ場のメッシュの面の高さ。別のスレッドから呼ばれる。</param>
        public RegionDigVolume(RegionDigVolumeSpec spec, Func<float, float, float> height)
        {
            Spec = spec ?? throw new ArgumentNullException(nameof(spec));
            _height = height ?? throw new ArgumentNullException(nameof(height));
            _v = spec.VoxelMeters;
            float brick = _v * BrickCells;
            BricksX = (int)Math.Round(spec.SizeMeters / brick);
            if (BricksX < 1 || Math.Abs(BricksX * brick - spec.SizeMeters) > 1e-3f)
                throw new ArgumentException("SizeMeters must be a multiple of " + brick + " m.", nameof(spec));
            if (spec.BlendMeters < _v)
                throw new ArgumentException("BlendMeters must be at least one voxel.", nameof(spec));

            _nx = BricksX * BrickCells + 3;
            _ground = new float[_nx * _nx];
            _scale = new float[_nx * _nx];
            float low = float.MaxValue, high = float.MinValue;
            for (int k = 0; k < _nx; k++)
            for (int i = 0; i < _nx; i++)
            {
                float g = height(X(i), Z(k));
                _ground[i + _nx * k] = g;
                if (g < low) low = g;
                if (g > high) high = g;
            }
            for (int k = 0; k < _nx; k++)
            for (int i = 0; i < _nx; i++)
            {
                // 縦の差に斜面の傾きの余弦を掛けると、面までの距離に近づく（丸めの幅が斜面でも同じになる）
                int a = Math.Max(0, i - 2), b = Math.Min(_nx - 1, i + 2), c = Math.Max(0, k - 2), d = Math.Min(_nx - 1, k + 2);
                float gx = (_ground[b + _nx * k] - _ground[a + _nx * k]) / ((b - a) * _v);
                float gz = (_ground[i + _nx * d] - _ground[i + _nx * c]) / ((d - c) * _v);
                _scale[i + _nx * k] = 1f / (float)Math.Sqrt(1f + gx * gx + gz * gz);
            }
            MinY = (float)Math.Floor((low - spec.DepthMeters) / _v) * _v;
            BricksY = (int)Math.Ceiling((high + 2f * _v - MinY) / brick);
            _ny = BricksY * BrickCells + 3;
            _density = new short[_nx * _ny * _nx];
            _cavity = new short[_density.Length];
            Array.Fill(_cavity, short.MaxValue);
            for (int k = 0; k < _nx; k++)
            for (int j = 0; j < _ny; j++)
            for (int i = 0; i < _nx; i++)
                _density[At(i, j, k)] = Base(i, j, k);
        }

        /// <summary>
        /// 掘る。形の変わった区画の番号を <paramref name="dirty"/> へ足し（重複なし）、1 つでも変われば true を返す。
        /// </summary>
        public bool Apply(RegionDigEdit edit, ICollection<int> dirty)
        {
            float reach = CutRange + edit.Radius + NoiseReach * edit.Roughness + Spec.BlendMeters + _v;
            int i0 = Low(Math.Min(edit.Ax, edit.Bx) - reach, Spec.MinX), i1 = High(Math.Max(edit.Ax, edit.Bx) + reach, Spec.MinX, _nx);
            int j0 = Low(Math.Min(edit.Ay, edit.By) - reach, MinY), j1 = High(Math.Max(edit.Ay, edit.By) + reach, MinY, _ny);
            int k0 = Low(Math.Min(edit.Az, edit.Bz) - reach, Spec.MinZ), k1 = High(Math.Max(edit.Az, edit.Bz) + reach, Spec.MinZ, _nx);
            float blend = Spec.BlendMeters;
            bool changed = false;
            int ci0 = int.MaxValue, cj0 = int.MaxValue, ck0 = int.MaxValue, ci1 = -1, cj1 = -1, ck1 = -1;
            for (int k = k0; k <= k1; k++)
            {
                float z = Z(k);
                float wallZ = Math.Min(z - Spec.MinZ, MaxZ - z);
                for (int j = j0; j <= j1; j++)
                {
                    float y = Y(j);
                    for (int i = i0; i <= i1; i++)
                    {
                        float x = X(i);
                        int at = At(i, j, k);
                        float cavity = _cavity[at] * ToMeters;
                        float cut = Distance(edit, x, y, z);
                        if (cut >= cavity + blend * 0.5f || cut >= RangeMeters) continue;
                        float wall = WallMeters - Math.Min(Math.Min(x - Spec.MinX, MaxX - x), Math.Min(wallZ, y - MinY));
                        if (wall > cut) cut = wall;
                        // 掘り跡どうしの間の稜線も、元の地面との角も、升目より細く残さない
                        short merged = Quantize(SmoothMin(cavity, cut, blend * 0.5f));
                        if (merged >= _cavity[at]) continue;
                        _cavity[at] = merged;
                        float before = _density[at] * ToMeters;
                        float after = SmoothMin(Base(i, j, k) * ToMeters, merged * ToMeters, blend);
                        short value = Quantize(after);
                        // 縁までの距離は、面が変わらない所でも変わる
                        bool nearSurface = Math.Abs(before) < 2f * _v && merged < CutRange * ToShort;
                        if (value >= _density[at] && !nearSurface) continue;
                        // 面の近くが変わった時だけ、区画を作り直す
                        if (nearSurface || before > 0f && after < 2f * _v || before <= 0f && before > -2f * _v)
                        {
                            if (i < ci0) ci0 = i; if (i > ci1) ci1 = i;
                            if (j < cj0) cj0 = j; if (j > cj1) cj1 = j;
                            if (k < ck0) ck0 = k; if (k > ck1) ck1 = k;
                        }
                        if (value < _density[at]) _density[at] = value;
                        changed |= after < before - 0.001f && before > 0f;
                    }
                }
            }
            SmoothRim(i0, i1, j0, j1, k0, k1);
            if (!changed || ci1 < 0) return false;
            _edits.Add(edit);
            if (dirty == null) return true;
            // 区画は、縁の外へ 1 升と、向きを読む 2 つ先の格子まで見る
            int bx0 = Brick(ci0 - 3, BricksX), bx1 = Brick(ci1 + 2, BricksX);
            int by0 = Brick(cj0 - 3, BricksY), by1 = Brick(cj1 + 2, BricksY);
            int bz0 = Brick(ck0 - 3, BricksX), bz1 = Brick(ck1 + 2, BricksX);
            for (int bz = bz0; bz <= bz1; bz++)
            for (int by = by0; by <= by1; by++)
            for (int bx = bx0; bx <= bx1; bx++)
            {
                int index = bx + BricksX * (by + BricksY * bz);
                if (!dirty.Contains(index)) dirty.Add(index);
            }
            return true;
        }

        /// <summary>
        /// 縁の近くの密度を、隣の格子とならす。穴の天井が地面へ抜ける所は、升目より薄い三角の縁になり、輪郭が階段に見える。
        /// ならすと薄い先が丸く引っ込む。空洞から離れた所は、元の地面の値のまま変えない。
        /// </summary>
        private void SmoothRim(int i0, int i1, int j0, int j1, int k0, int k1)
        {
            i0 = Math.Max(1, i0); i1 = Math.Min(_nx - 2, i1);
            j0 = Math.Max(1, j0); j1 = Math.Min(_ny - 2, j1);
            k0 = Math.Max(1, k0); k1 = Math.Min(_nx - 2, k1);
            float reach = Spec.BlendMeters + _v;
            short near = Quantize(reach);
            System.Threading.Tasks.Parallel.For(k0, k1 + 1, k =>
            {
                for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int at = At(i, j, k);
                    if (_cavity[at] >= near || _cavity[at] <= -near || Math.Abs(Base(i, j, k) * ToMeters) >= reach) continue;
                    float sum = 0f;
                    for (int c = -1; c <= 1; c++)
                    for (int b = -1; b <= 1; b++)
                    for (int a = -1; a <= 1; a++)
                        sum += Raw(i + a, j + b, k + c) * ((2 - Math.Abs(a)) * (2 - Math.Abs(b)) * (2 - Math.Abs(c)));
                    _density[at] = Quantize(sum / 64f);
                }
            });
        }

        private float Raw(int i, int j, int k) =>
            SmoothMin(Base(i, j, k) * ToMeters, _cavity[At(i, j, k)] * ToMeters, Spec.BlendMeters);

        /// <summary>区画のメッシュを作る。面が無ければ null。<see cref="Apply"/> と同時に呼ばない。区画どうしは同時に呼べる。</summary>
        public RegionDigBrick BuildBrick(int index)
        {
            int bx = index % BricksX, by = index / BricksX % BricksY, bz = index / (BricksX * BricksY);
            // 升 c は格子 c と c+1 の間。範囲の外の 1 升（番号 0）から、区画の最後の升まで
            // （東と南の端の区画は、範囲の外の 1 升まで）
            bool lastX = bx == BricksX - 1, lastZ = bz == BricksX - 1;
            int mx = BrickCells + (lastX ? 2 : 1), mz = BrickCells + (lastZ ? 2 : 1);
            const int my = BrickCells + 1;
            int layer = mx * my;
            int oi = bx * BrickCells, oj = by * BrickCells, ok = bz * BrickCells;
            var cellVertex = new int[layer * mz];
            var positions = new List<float>(4096);
            var normals = new List<float>(4096);
            var depths = new List<float>(1400);
            var cuts = new List<float>(1400);
            var skies = new List<float>(1400);
            int sx = 1, sy = _nx, sz = _nx * _ny;
            var corner = new int[8];
            for (int k = 0; k < mz; k++)
            for (int j = 0; j < my; j++)
            {
                int at = At(oi, oj + j, ok + k);
                for (int i = 0; i < mx; i++, at++)
                {
                    int cell = i + mx * j + layer * k;
                    cellVertex[cell] = -1;
                    corner[0] = _density[at]; corner[1] = _density[at + sx];
                    corner[2] = _density[at + sy]; corner[3] = _density[at + sx + sy];
                    corner[4] = _density[at + sz]; corner[5] = _density[at + sx + sz];
                    corner[6] = _density[at + sy + sz]; corner[7] = _density[at + sx + sy + sz];
                    int solid = 0;
                    for (int c = 0; c < 8; c++) if (corner[c] > 0) solid++;
                    if (solid == 0 || solid == 8) continue;
                    cellVertex[cell] = positions.Count / 3;
                    AddVertex(corner, oi + i, oj + j, ok + k, positions, normals, depths, cuts, skies);
                }
            }
            if (positions.Count == 0) return null;

            float[] p = positions.ToArray(), n = normals.ToArray();
            var indices = new List<int>(p.Length * 2);
            for (int k = 0; k < mz - 1; k++)
            for (int j = 0; j < BrickCells; j++)
            for (int i = 0; i < mx - 1; i++)
            {
                // 格子 (oi+1+i, …) から正の向きへ出る 3 本の辺。面は辺を囲む 4 つの升の頂点で張る
                int at = At(oi + 1 + i, oj + 1 + j, ok + 1 + k);
                bool here = _density[at] > 0;
                int c = i + 1 + mx * (j + 1) + layer * (k + 1);
                // 縁の線の上から外へ出る辺は、範囲の外の面なので張らない
                if (i < BrickCells && here != _density[at + sx] > 0)
                    Quad(p, indices, here, cellVertex[c - mx - layer], cellVertex[c - layer], cellVertex[c], cellVertex[c - mx]);
                if (here != _density[at + sy] > 0)
                    Quad(p, indices, here, cellVertex[c - layer - 1], cellVertex[c - 1], cellVertex[c], cellVertex[c - layer]);
                if (k < BrickCells && here != _density[at + sz] > 0)
                    Quad(p, indices, here, cellVertex[c - 1 - mx], cellVertex[c - mx], cellVertex[c], cellVertex[c - 1]);
            }
            if (indices.Count == 0) return null;
            return new RegionDigBrick
            {
                Index = index, Positions = p, Normals = n, Depth = depths.ToArray(), Cut = cuts.ToArray(), Sky = skies.ToArray(), Indices = indices.ToArray(),
            };
        }

        /// <summary>元の地面までの深さ（m）を真上に測る。地面より上は負。</summary>
        public float DepthAt(float x, float y, float z) => _height(x, z) - y;

        /// <summary>面までの近似の距離（m）。岩の中が正、空気が負。±8 m で頭打ち。</summary>
        public float Density(float x, float y, float z) => Sample(_density, x, y, z);

        /// <summary>掘った空洞の壁までの距離（m）。空洞の中は負、掘っていない所は 8 m。</summary>
        public float Cavity(float x, float y, float z) => Sample(_cavity, x, y, z);

        private float Sample(short[] field, float x, float y, float z)
        {
            float fi = Clamp((x - Spec.MinX) / _v + 1f, 0f, _nx - 1.001f);
            float fj = Clamp((y - MinY) / _v + 1f, 0f, _ny - 1.001f);
            float fk = Clamp((z - Spec.MinZ) / _v + 1f, 0f, _nx - 1.001f);
            int i = (int)fi, j = (int)fj, k = (int)fk;
            float tx = fi - i, ty = fj - j, tz = fk - k;
            int at = At(i, j, k), sy = _nx, sz = _nx * _ny;
            float a = Mix(Mix(field[at], field[at + 1], tx), Mix(field[at + sy], field[at + sy + 1], tx), ty);
            float b = Mix(Mix(field[at + sz], field[at + sz + 1], tx), Mix(field[at + sz + sy], field[at + sz + sy + 1], tx), ty);
            return Mix(a, b, tz) * ToMeters;
        }

        /// <summary>真上から見た、元の地面の残り方。掘った縁までの距離（m）で、地面が無くなった所が負。草をどけるのに使う。</summary>
        public float GroundLeft(float x, float z) =>
            x > Spec.MinX && x < MaxX && z > Spec.MinZ && z < MaxZ ? Cavity(x, _height(x, z), z) : RangeMeters;

        private void AddVertex(int[] corner, int i, int j, int k, List<float> positions, List<float> normals, List<float> depths, List<float> cuts, List<float> skies)
        {
            float px = 0f, py = 0f, pz = 0f;
            int crossings = 0;
            for (int a = 0; a < 8; a++)
            for (int axis = 0; axis < 3; axis++)
            {
                int bit = 1 << axis;
                if ((a & bit) != 0) continue;
                int da = corner[a], db = corner[a | bit];
                if (da > 0 == db > 0) continue;
                float t = da / (float)(da - db);
                px += (a & 1) + (axis == 0 ? t : 0f);
                py += ((a >> 1) & 1) + (axis == 1 ? t : 0f);
                pz += ((a >> 2) & 1) + (axis == 2 ? t : 0f);
                crossings++;
            }
            float x = X(i) + px / crossings * _v, y = Y(j) + py / crossings * _v, z = Z(k) + pz / crossings * _v;
            bool untouched = true;
            for (int a = 0; a < 8 && untouched; a++)
                untouched = corner[a] == Base(i + (a & 1), j + ((a >> 1) & 1), k + ((a >> 2) & 1));

            float depth = 0f, sky = 1f, nx, ny, nz;
            if (untouched)
            {
                // 範囲の外の升は縁の線へ寄せる。縁の上では高さ場の辺の上に乗るので、隙間が出ない
                x = Clamp(x, Spec.MinX, MaxX);
                z = Clamp(z, Spec.MinZ, MaxZ);
                y = _height(x, z);
                nx = _height(x - _v, z) - _height(x + _v, z);
                ny = 2f * _v;
                nz = _height(x, z - _v) - _height(x, z + _v);
            }
            else
            {
                depth = Math.Max(0f, _height(x, z) - y);
                nx = Density(x - _v, y, z) - Density(x + _v, y, z);
                ny = Density(x, y - _v, z) - Density(x, y + _v, z);
                nz = Density(x, y, z - _v) - Density(x, y, z + _v);
            }
            float length = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (length < 1e-9f) { ny = 1f; length = 1f; }
            nx /= length; ny /= length; nz /= length;
            if (!untouched) sky = Openness(x + nx * _v, y + ny * _v, z + nz * _v);
            positions.Add(x); positions.Add(y); positions.Add(z);
            normals.Add(nx); normals.Add(ny); normals.Add(nz);
            depths.Add(depth);
            cuts.Add(Clamp(depth * _scale[Math.Min(i, _nx - 1) + _nx * Math.Min(k, _nx - 1)] - Sample(_cavity, x, y, z), -CutRange, RangeMeters));
            skies.Add(sky);
        }

        private static readonly float[] SkyRays =
        {
            0f, 1f, 0f, 0.34f,
            0.766f, 0.643f, 0f, 0.165f, -0.766f, 0.643f, 0f, 0.165f,
            0f, 0.643f, 0.766f, 0.165f, 0f, 0.643f, -0.766f, 0.165f,
        };

        /// <summary>真上と斜め 4 方向へ密度をたどり、ふさがれていない割合を返す。面までの距離を使うので、なめらかに変わる。</summary>
        private float Openness(float x, float y, float z)
        {
            float open = 0f;
            for (int r = 0; r < SkyRays.Length; r += 4)
            {
                float seen = 1f;
                for (float along = 0.6f; along < 13f && seen > 0.01f; along *= 1.6f)
                {
                    float air = -Density(x + SkyRays[r] * along, y + SkyRays[r + 1] * along, z + SkyRays[r + 2] * along);
                    seen = Math.Min(seen, Clamp(0.5f + air / (0.7f * along), 0f, 1f));
                }
                open += seen * SkyRays[r + 3];
            }
            return open;
        }

        private float Distance(in RegionDigEdit e, float x, float y, float z)
        {
            float dx = e.Bx - e.Ax, dy = e.By - e.Ay, dz = e.Bz - e.Az;
            float length = dx * dx + dy * dy + dz * dz;
            float t = length > 1e-6f ? Clamp(((x - e.Ax) * dx + (y - e.Ay) * dy + (z - e.Az) * dz) / length, 0f, 1f) : 0f;
            float ox = x - e.Ax - dx * t, oy = y - e.Ay - dy * t, oz = z - e.Az - dz * t;
            float distance = (float)Math.Sqrt(ox * ox + oy * oy + oz * oz) - e.Radius;
            if (e.Roughness > 0f && Math.Abs(distance) < NoiseReach * e.Roughness + Spec.BlendMeters + 2f * _v)
            {
                // 3 つの面のノイズの和を、3 次元の凹凸の代わりにする。波長は升目の 5 倍以上（細かい凹凸は絵で出す）
                float scale = 1f / Math.Max(1.7f, 5f * _v);
                distance += e.Roughness * 0.8f * (RegionNoise.Fbm(x * scale, y * scale, 2, Spec.Seed + 401u)
                    + RegionNoise.Fbm(y * scale + 17.3f, z * scale + 5.1f, 2, Spec.Seed + 402u)
                    + RegionNoise.Fbm(z * scale + 9.7f, x * scale + 31.9f, 2, Spec.Seed + 403u));
            }
            return e.HasFloor ? Math.Max(distance, e.FloorY - y) : distance;
        }

        private static void Quad(float[] p, List<int> indices, bool solidFirst, int a, int b, int c, int d)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            // 短い方の対角線で割る（角の所で折れ目が波打たない）
            bool ac = Apart(p, a, c) <= Apart(p, b, d);
            if (ac) { Face(p, indices, solidFirst, a, b, c); Face(p, indices, solidFirst, a, c, d); }
            else { Face(p, indices, solidFirst, a, b, d); Face(p, indices, solidFirst, b, c, d); }
        }

        /// <summary>外から見て反時計回り（X 東・Y 上・Z 南の座標で）。</summary>
        private static void Face(float[] p, List<int> indices, bool solidFirst, int a, int b, int c)
        {
            if (Apart(p, a, b) < 1e-10f || Apart(p, b, c) < 1e-10f || Apart(p, a, c) < 1e-10f) return;
            indices.Add(a);
            indices.Add(solidFirst ? b : c);
            indices.Add(solidFirst ? c : b);
        }

        private static float Apart(float[] p, int a, int b)
        {
            float x = p[a * 3] - p[b * 3], y = p[a * 3 + 1] - p[b * 3 + 1], z = p[a * 3 + 2] - p[b * 3 + 2];
            return x * x + y * y + z * z;
        }

        private short Base(int i, int j, int k)
        {
            int column = i + _nx * k;
            return Quantize((_ground[column] - Y(j)) * _scale[column]);
        }

        private float X(int i) => Spec.MinX + (i - 1) * _v;
        private float Y(int j) => MinY + (j - 1) * _v;
        private float Z(int k) => Spec.MinZ + (k - 1) * _v;
        private int At(int i, int j, int k) => i + _nx * (j + _ny * k);
        private int Low(float value, float min) => Math.Max(0, (int)Math.Floor((value - min) / _v) + 1);
        private int High(float value, float min, int count) => Math.Min(count - 1, (int)Math.Ceiling((value - min) / _v) + 1);
        private static int Brick(int sample, int count) => Math.Max(0, Math.Min(count - 1, sample < 0 ? 0 : sample / BrickCells));
        /// <summary>なめらかな最小値。差が width より大きい所は、小さい方の値のまま。</summary>
        private static float SmoothMin(float a, float b, float width)
        {
            float h = width - Math.Abs(a - b);
            return Math.Min(a, b) - (h > 0f ? h * h / (4f * width) : 0f);
        }
        private static short Quantize(float metres) => (short)Math.Round(Clamp(metres, -RangeMeters, RangeMeters) * ToShort);
        private static float Mix(float a, float b, float t) => a + (b - a) * t;
        private static float Clamp(float v, float low, float high) => v < low ? low : v > high ? high : v;
    }
}
