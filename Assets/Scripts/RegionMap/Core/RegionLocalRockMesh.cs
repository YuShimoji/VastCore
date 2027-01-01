using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// VGS-026 地形D：露出した硬い岩盤にのみ節理方向で割った岩棚・岩壁・小庇を立体化する局所岩盤メッシュ。
    /// - 全域体積化・単なる岩の増量・座標ごとの個別調整は行わない。
    /// - <see cref="RegionMultilayerTerrain.EvaluateGeology"/> の走向・傾斜・共役節理角と
    ///   <see cref="RegionChunkData"/> の露出・傾斜・構造物マスクから決定論的に生成する。
    /// - 全ブロックを地形面の下へ十分埋設（<see cref="EmbedDepthMeters"/> 以上）し、浮きや底面の隙間を防ぐ。
    /// - UnityEngine に依存しない純配列データ。描画と当たり（MeshCollider）は <see cref="RegionChunkView"/> が付与する。
    /// </summary>
    public sealed class RegionLocalRockMeshData
    {
        public float[] Positions;
        public float[] Normals;
        public float[] Uv;
        public float[] Tint;
        public int[] Indices;

        public int BlockCount;
        public int OutcropClusterCount;
        public float MinEmbedDepthMeters;
        public float OverhangTriangleShare;

        public int VertexCount => Positions != null ? Positions.Length / 3 : 0;
        public int TriangleCount => Indices != null ? Indices.Length / 3 : 0;

        /// <summary>露岩とみなす露出下限（RegionSurfaceState.RockThreshold と整合）。</summary>
        public static float MinExposure = 0.48f;

        /// <summary>局所岩盤を出すための最小地層立ち上がり度または最小傾斜（tan）。</summary>
        public static float MinStrataRiser = 0.16f;
        public static float MinSlopeTan = 0.42f;

        /// <summary>岩盤ブロックの地形面下への埋設深さ（m）。浮き・貫通隙間を防ぐ。</summary>
        public static float EmbedDepthMeters = 1.15f;

        /// <summary>露頭探索の水平グリッド間隔（m）。</summary>
        public static double ClusterSpacingMeters = 10.0;

        /// <summary>
        /// 近景チャンク内の露出岩盤から局所節理岩盤メッシュを構築する。
        /// 露岩が無い・保護域（町・道路・水面）の場合は null を返す。
        /// </summary>
        public static RegionLocalRockMeshData Build(RegionData region, RegionChunkData chunk)
        {
            if (region == null || chunk == null || chunk.TerrainData == null) return null;
            if (chunk.Id.Ring != RegionChunkRing.Near) return null;

            RegionData local = chunk.TerrainData;
            int n = local.Resolution;
            float cell = local.CellMeters;
            float[] height = local.Height;
            float[] exposure = local.Exposure;
            if (height == null || exposure == null) return null;

            float[] water = local.WaterCoverage;
            float[] lake = local.LakeDepth;
            float[] structure = local.StructureCoverage;
            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            float coarseCell = region.CellMeters;
            float erosionStrength = region.Spec.ErosionStrength;

            double minE = chunk.MinEastM;
            double minS = chunk.MinSouthM;
            double maxE = minE + chunk.SizeMeters;
            double maxS = minS + chunk.SizeMeters;
            double spacing = ClusterSpacingMeters;

            // チャンク境界のすぐ内側から開始し、隣接チャンクと世界座標グリッドを共有する
            int gx0 = (int)Math.Floor(minE / spacing);
            int gx1 = (int)Math.Floor((maxE - 0.001) / spacing);
            int gz0 = (int)Math.Floor(minS / spacing);
            int gz1 = (int)Math.Floor((maxS - 0.001) / spacing);

            var pos = new List<float>(4096);
            var nrm = new List<float>(4096);
            var uvs = new List<float>(2048);
            var tnt = new List<float>(1024);
            var idx = new List<int>(6144);

            int clusters = 0;
            int blocks = 0;
            float minEmbed = float.PositiveInfinity;
            int overhangTris = 0;
            int totalTris = 0;

            for (int gz = gz0; gz <= gz1; gz++)
            for (int gx = gx0; gx <= gx1; gx++)
            {
                double wx = (gx + 0.18 + 0.64 * RegionNoise.Hash01(gx, gz, seed + 901u)) * spacing;
                double wz = (gz + 0.18 + 0.64 * RegionNoise.Hash01(gx, gz, seed + 902u)) * spacing;
                if (wx < minE + 2.0 || wx >= maxE - 2.0 || wz < minS + 2.0 || wz >= maxS - 2.0)
                    continue;

                int ix = (int)((wx - minE) / cell + 0.5);
                int iz = (int)((wz - minS) / cell + 0.5);
                if (ix < 2 || ix >= n - 2 || iz < 2 || iz >= n - 2) continue;
                int ci = ix + iz * n;

                float h0 = height[ci];
                if (h0 <= 1.0f) continue;
                if (lake != null && lake[ci] > 0f) continue;
                if (water != null && water[ci] > 0.02f) continue;
                if (structure != null && structure[ci] > 0.03f) continue;

                float exp = exposure[ci];
                if (exp < MinExposure) continue;

                // 局所傾斜と凹凸
                float hL = height[ci - 1], hR = height[ci + 1];
                float hU = height[ci - n], hD = height[ci + n];
                float slopeX = (hR - hL) / (2f * cell);
                float slopeZ = (hD - hU) / (2f * cell);
                float slope = (float)Math.Sqrt(slopeX * slopeX + slopeZ * slopeZ);
                float concavity = (hL + hR + hU + hD - 4f * h0) / (cell * cell);

                RegionChunkBuilder.WarpDetailPoint(wx, wz, coarseCell, seed, out float qx, out float qy);
                float erod = RegionSurfaceState.SampleErodibility(region, qx, qy);
                RegionLithologyWeights lith = RegionSurfaceState.ComputeLithology(erod, erosionStrength, wx, wz, seed);
                if (lith.Friable > 0.72f) continue; // 脆い岩には硬岩ブロックを立てない

                float reliefMask = RegionChunkBuilder.ReliefMask != null ? RegionChunkBuilder.ReliefMask(wx, wz) : 1f;
                if (reliefMask < 0.5f) continue;
                float coastRamp = RegionNoise.Smooth(0f, 18f, h0);
                RegionMultilayerGeology geo = RegionMultilayerTerrain.EvaluateGeology(
                    h0, slope, concavity, reliefMask, coastRamp, lith, wx, wz, seed);

                if (geo.StrataRiser < MinStrataRiser && slope < MinSlopeTan)
                    continue;

                clusters++;

                // 走向方向（岩棚が横に伸びる向き）と下り斜面方向
                float strikeX = (float)Math.Cos(geo.StrikeAngleRad);
                float strikeZ = (float)Math.Sin(geo.StrikeAngleRad);
                float downX, downZ;
                if (slope > 0.05f)
                {
                    downX = -slopeX / slope;
                    downZ = -slopeZ / slope;
                }
                else
                {
                    downX = -strikeZ;
                    downZ = strikeX;
                }

                // 節理方向に沿って 2〜3 枚の段階的な岩盤スラブへ分割
                int slabs = 2 + (RegionNoise.Hash01(gx, gz, seed + 903u) > 0.45f ? 1 : 0);
                float clusterScale = 0.75f + 0.65f * RegionNoise.Hash01(gx, gz, seed + 904u);
                float ledgeStrength = Math.Max(geo.StrataRiser, RegionNoise.Smooth(0.35f, 0.85f, slope));

                for (int s = 0; s < slabs; s++)
                {
                    uint bSeed = seed + 920u + (uint)s * 37u;
                    float along = (s - (slabs - 1) * 0.5f) * (2.6f * clusterScale)
                        + (RegionNoise.Hash01(gx, gz, bSeed + 1u) - 0.5f) * 1.1f;
                    float across = (RegionNoise.Hash01(gx, gz, bSeed + 2u) - 0.5f) * 1.4f;
                    double bx = wx + strikeX * along + downX * across;
                    double bz = wz + strikeZ * along + downZ * across;
                    if (bx < minE + 1.5 || bx >= maxE - 1.5 || bz < minS + 1.5 || bz >= maxS - 1.5)
                        continue;

                    float groundH = chunk.HeightAt(bx, bz);
                    if (groundH <= 1.0f) continue;

                    // 走向方向に長く、節理で断ち切られた角ばった岩棚ブロック寸法
                    float halfLen = (1.5f + 1.6f * RegionNoise.Hash01(gx, gz, bSeed + 3u)) * clusterScale;
                    float halfDepth = (0.95f + 0.95f * RegionNoise.Hash01(gx, gz, bSeed + 4u)) * clusterScale;
                    float riseH = (0.45f + 0.95f * ledgeStrength) * (0.75f + 0.50f * RegionNoise.Hash01(gx, gz, bSeed + 5u));
                    // 上面のわずかな庇（張り出し）：硬い層理面ほど明瞭だが歩行を壊さない 0.15〜0.42 m
                    float overhang = (0.14f + 0.28f * geo.StrataHardness) * RegionNoise.Smooth(0.20f, 0.70f, ledgeStrength);
                    float jointSkew = (float)Math.Tan(geo.JointAngleRad - geo.StrikeAngleRad - Math.PI * 0.5) * 0.35f;
                    if (jointSkew < -0.35f) jointSkew = -0.35f;
                    else if (jointSkew > 0.35f) jointSkew = 0.35f;

                    float embed = EmbedDepthMeters + halfDepth * Math.Min(0.85f, slope) * 0.65f;
                    if (embed < minEmbed) minEmbed = embed;

                    float localX = (float)(bx - minE);
                    float localZ = (float)(bz - minS);
                    float tint = 0.30f + 0.45f * RegionNoise.Hash01(gx, gz, bSeed + 6u);

                    AppendJointedSlab(
                        pos, nrm, uvs, tnt, idx,
                        localX, groundH, localZ,
                        strikeX, strikeZ, downX, downZ,
                        halfLen, halfDepth, riseH, embed, overhang, jointSkew, geo.DipAngleRad,
                        tint, bSeed, gx, gz,
                        ref overhangTris, ref totalTris);
                    blocks++;
                }
            }

            if (blocks == 0) return null;

            return new RegionLocalRockMeshData
            {
                Positions = pos.ToArray(),
                Normals = nrm.ToArray(),
                Uv = uvs.ToArray(),
                Tint = tnt.ToArray(),
                Indices = idx.ToArray(),
                BlockCount = blocks,
                OutcropClusterCount = clusters,
                MinEmbedDepthMeters = float.IsInfinity(minEmbed) ? 0f : minEmbed,
                OverhangTriangleShare = totalTris > 0 ? overhangTris / (float)totalTris : 0f,
            };
        }

        /// <summary>
        /// 節理面（走向・傾斜・共役節理）で切り出した角ばった岩盤ブロック（フラット法線・上面傾斜・下流側小庇・底面埋設）を追加する。
        /// 座標系は RegionChunkData と同じく X=East, Y=Up, Z=South。
        /// </summary>
        private static void AppendJointedSlab(
            List<float> pos, List<float> nrm, List<float> uvs, List<float> tnt, List<int> idx,
            float cx, float groundY, float cz,
            float sx, float sz, float dx, float dz,
            float halfLen, float halfDepth, float riseH, float embed, float overhang, float jointSkew, float dipRad,
            float tint, uint seed, int gx, int gz,
            ref int overhangTris, ref int totalTris)
        {
            // 直交基底 u (走向) と v (斜面下り方向、u に直交化)
            float uDotD = sx * dx + sz * dz;
            float vx = dx - sx * uDotD;
            float vz = dz - sz * uDotD;
            float vLen = (float)Math.Sqrt(vx * vx + vz * vz);
            if (vLen < 1e-4f) { vx = -sz; vz = sx; }
            else { vx /= vLen; vz /= vLen; }
            // 右手系（X=East, Y=Up, Z=South で外向き法線が一貫するよう向きを揃える）
            if (sx * vz - sz * vx < 0f) { sx = -sx; sz = -sz; }

            float dipTilt = (float)Math.Tan(dipRad) * 0.45f;
            float topY = groundY + riseH;
            float botY = groundY - embed;

            // 上面4頂点（下流側 +v に overhang 分張り出し、共役節理で側面を斜めに切る）
            // v0: (-u, -v), v1: (+u, -v), v2: (+u, +v), v3: (-u, +v)
            float j0 = -halfLen - jointSkew * halfDepth;
            float j1 = halfLen - jointSkew * halfDepth;
            float j2 = halfLen + jointSkew * halfDepth;
            float j3 = -halfLen + jointSkew * halfDepth;

            // わずかな非対称の面取り（自然な割れ目の稜角）
            float hVar0 = (RegionNoise.Hash01(gx, gz, seed + 11u) - 0.5f) * 0.16f * riseH;
            float hVar1 = (RegionNoise.Hash01(gx, gz, seed + 12u) - 0.5f) * 0.16f * riseH;

            float[] tx = new float[4], ty = new float[4], tz = new float[4];
            float[] bx = new float[4], by = new float[4], bz = new float[4];

            float[] tu = { j0, j1, j2, j3 };
            float[] tv = { -halfDepth, -halfDepth, halfDepth + overhang, halfDepth + overhang };
            float[] bu = { j0 * 0.96f, j1 * 0.96f, j2 * 0.94f, j3 * 0.94f };
            float[] bv = { -halfDepth * 1.04f, -halfDepth * 1.04f, halfDepth - overhang * 0.35f, halfDepth - overhang * 0.35f };
            float[] tyOff = { hVar0 + dipTilt * halfDepth, hVar1 + dipTilt * halfDepth, hVar1 - dipTilt * halfDepth, hVar0 - dipTilt * halfDepth };

            for (int k = 0; k < 4; k++)
            {
                tx[k] = cx + sx * tu[k] + vx * tv[k];
                ty[k] = topY + tyOff[k];
                tz[k] = cz + sz * tu[k] + vz * tv[k];

                bx[k] = cx + sx * bu[k] + vx * bv[k];
                by[k] = botY;
                bz[k] = cz + sz * bu[k] + vz * bv[k];
            }

            // 上面（+Y 向き）
            AddQuad(pos, nrm, uvs, tnt, idx,
                tx[0], ty[0], tz[0], tx[1], ty[1], tz[1], tx[2], ty[2], tz[2], tx[3], ty[3], tz[3],
                tint, ref overhangTris, ref totalTris);
            // 4つの側面（下流面 2-3 は overhang により下向き法線成分を持つ庇面になる）
            AddQuad(pos, nrm, uvs, tnt, idx,
                bx[0], by[0], bz[0], bx[1], by[1], bz[1], tx[1], ty[1], tz[1], tx[0], ty[0], tz[0],
                tint * 0.92f, ref overhangTris, ref totalTris);
            AddQuad(pos, nrm, uvs, tnt, idx,
                bx[1], by[1], bz[1], bx[2], by[2], bz[2], tx[2], ty[2], tz[2], tx[1], ty[1], tz[1],
                tint * 0.88f, ref overhangTris, ref totalTris);
            AddQuad(pos, nrm, uvs, tnt, idx,
                bx[2], by[2], bz[2], bx[3], by[3], bz[3], tx[3], ty[3], tz[3], tx[2], ty[2], tz[2],
                tint * 0.84f, ref overhangTris, ref totalTris);
            AddQuad(pos, nrm, uvs, tnt, idx,
                bx[3], by[3], bz[3], bx[0], by[0], bz[0], tx[0], ty[0], tz[0], tx[3], ty[3], tz[3],
                tint * 0.90f, ref overhangTris, ref totalTris);
        }

        private static void AddQuad(
            List<float> pos, List<float> nrm, List<float> uvs, List<float> tnt, List<int> idx,
            float x0, float y0, float z0,
            float x1, float y1, float z1,
            float x2, float y2, float z2,
            float x3, float y3, float z3,
            float tint, ref int overhangTris, ref int totalTris)
        {
            // Unity 座標 (x, y, -z) での外向き法線計算
            float ax = x1 - x0, ay = y1 - y0, az = -(z1 - z0);
            float bx = x2 - x0, by = y2 - y0, bz = -(z2 - z0);
            float nx = ay * bz - az * by;
            float ny = az * bx - ax * bz;
            float nz = ax * by - ay * bx;
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6f) return;
            nx /= len; ny /= len; nz /= len;
            // Core 座標 (X=East, Y=Up, Z=South) で保持（View で Z を反転して Unity へ渡す）
            float cnz = -nz;

            int v0 = pos.Count / 3;
            pos.Add(x0); pos.Add(y0); pos.Add(z0);
            pos.Add(x1); pos.Add(y1); pos.Add(z1);
            pos.Add(x2); pos.Add(y2); pos.Add(z2);
            pos.Add(x3); pos.Add(y3); pos.Add(z3);

            for (int i = 0; i < 4; i++)
            {
                nrm.Add(nx); nrm.Add(ny); nrm.Add(cnz);
                tnt.Add(tint);
            }
            uvs.Add(0f); uvs.Add(0f);
            uvs.Add(1f); uvs.Add(0f);
            uvs.Add(1f); uvs.Add(1f);
            uvs.Add(0f); uvs.Add(1f);

            idx.Add(v0); idx.Add(v0 + 1); idx.Add(v0 + 2);
            idx.Add(v0); idx.Add(v0 + 2); idx.Add(v0 + 3);
            totalTris += 2;
            if (ny < -0.05f) overhangTris += 2;
        }
    }
}
