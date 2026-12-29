using System;
using System.Collections.Generic;
using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    /// <summary>
    /// 掘れる体積（RegionDigVolume）の約束を確かめる。掘る前は元の地面そのもの、範囲の縁は高さ場の線の上、
    /// 掘った後も区画の継ぎ目に穴が無い、縁と底は抜けない、記録を重ね直すと同じ形になる。見た目は対象外。
    /// </summary>
    public class RegionDigVolumeTests
    {
        private const float Cell = 2f;

        // 2 m の升目ごとに三角形 2 枚の、曲がった斜面（近景のメッシュと同じ張り方）
        private static float Node(int i, int k) => 40f + 0.5f * k * Cell + 1.8f * (float)Math.Sin(i * 0.7) + 1.1f * (float)Math.Cos(k * 0.9 + i * 0.3);

        private static float Slope(float x, float z)
        {
            int i = (int)Math.Floor(x / Cell), k = (int)Math.Floor(z / Cell);
            float u = x / Cell - i, v = z / Cell - k;
            float a = Node(i, k), b = Node(i + 1, k), c = Node(i, k + 1), d = Node(i + 1, k + 1);
            return u + v <= 1f ? a + (b - a) * u + (c - a) * v : d + (c - d) * (1f - u) + (b - d) * (1f - v);
        }

        private static RegionDigVolume Volume(float voxel = 0.5f) => new RegionDigVolume(new RegionDigVolumeSpec
        {
            MinX = 16f, MinZ = 16f, SizeMeters = 32f, VoxelMeters = voxel, DepthMeters = 10f, BlendMeters = 0.6f, Seed = 5u,
        }, Slope);

        private static List<RegionDigBrick> All(RegionDigVolume volume)
        {
            var bricks = new List<RegionDigBrick>();
            for (int i = 0; i < volume.BrickCount; i++)
            {
                RegionDigBrick brick = volume.BuildBrick(i);
                if (brick != null) bricks.Add(brick);
            }
            return bricks;
        }

        private static void DigTunnel(RegionDigVolume volume, ICollection<int> dirty = null)
        {
            // 区画の境（x=32・z=32）をまたぐ横穴と、縦穴
            float y = Slope(31f, 26f);
            Assert.IsTrue(volume.Apply(new RegionDigEdit
            {
                Ax = 31f, Ay = y + 0.5f, Az = 25f, Bx = 34f, By = y + 1.5f, Bz = 41f, Radius = 2.2f, Roughness = 0.15f,
                HasFloor = true, FloorY = y - 0.9f,
            }, dirty));
            Assert.IsTrue(volume.Apply(RegionDigEdit.Sphere(22f, Slope(22f, 34f) - 0.5f, 34f, 2f, 0.15f), dirty));
        }

        [Test]
        public void Untouched_IsTheOriginalGround()
        {
            RegionDigVolume volume = Volume();
            int vertices = 0;
            foreach (RegionDigBrick brick in All(volume))
                for (int v = 0; v < brick.VertexCount; v++, vertices++)
                {
                    Assert.AreEqual(Slope(brick.Positions[v * 3], brick.Positions[v * 3 + 2]), brick.Positions[v * 3 + 1], 1e-4f);
                    Assert.AreEqual(0f, brick.Depth[v]);
                    Assert.AreEqual(1f, brick.Sky[v]);
                }
            Assert.Greater(vertices, 3000);
        }

        [Test]
        public void Surface_HasNoCracks_AndItsRimLiesOnTheHeightFieldEdge([Values(false, true)] bool dug, [Values(0.5f, 0.25f)] float voxel)
        {
            RegionDigVolume volume = Volume(voxel);
            if (dug) DigTunnel(volume);
            // 区画をまたいで同じ場所の頂点を 1 つとみなし、辺を数える。1 枚しか使わない辺は、範囲の縁だけのはず
            var edges = new Dictionary<(long, long), int>();
            var at = new Dictionary<long, (float X, float Y, float Z)>();
            foreach (RegionDigBrick brick in All(volume))
            {
                long Key(int v)
                {
                    float x = brick.Positions[v * 3], y = brick.Positions[v * 3 + 1], z = brick.Positions[v * 3 + 2];
                    long key = ((long)Math.Round(x * 4096f) << 42) ^ ((long)Math.Round(y * 4096f) << 21) ^ (long)Math.Round(z * 4096f);
                    at[key] = (x, y, z);
                    return key;
                }
                for (int t = 0; t < brick.Indices.Length; t += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        long a = Key(brick.Indices[t + e]), b = Key(brick.Indices[t + (e + 1) % 3]);
                        // 向きを付けて数える：閉じた面では、隣の三角形が同じ辺を逆向きに使う
                        edges.TryGetValue((a, b), out int forward);
                        edges[(a, b)] = forward + 1;
                        edges.TryGetValue((b, a), out int back);
                        edges[(b, a)] = back - 1;
                    }
            }
            float rim = 0f;
            foreach (KeyValuePair<(long, long), int> edge in edges)
            {
                if (edge.Value <= 0) continue;
                (float X, float Y, float Z) a = at[edge.Key.Item1], b = at[edge.Key.Item2];
                bool onRim = a.X == b.X && (a.X == volume.Spec.MinX || a.X == volume.MaxX) ||
                             a.Z == b.Z && (a.Z == volume.Spec.MinZ || a.Z == volume.MaxZ);
                Assert.IsTrue(onRim, $"open edge at {a} - {b}");
                Assert.AreEqual(Slope(a.X, a.Z), a.Y, 1e-4f);
                rim += Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z);
            }
            Assert.AreEqual(4f * volume.Spec.SizeMeters, rim, 0.6f);
        }

        [Test]
        public void Digging_OpensOverhangs_AndFacesPointOutward()
        {
            RegionDigVolume volume = Volume();
            DigTunnel(volume);
            int down = 0, wrong = 0, triangles = 0;
            float deepest = 0f, darkest = 1f;
            foreach (RegionDigBrick brick in All(volume))
            {
                float[] p = brick.Positions, n = brick.Normals;
                for (int v = 0; v < brick.VertexCount; v++)
                {
                    if (n[v * 3 + 1] < -0.5f) down++;
                    deepest = Math.Max(deepest, brick.Depth[v]);
                    darkest = Math.Min(darkest, brick.Sky[v]);
                }
                for (int t = 0; t < brick.Indices.Length; t += 3, triangles++)
                {
                    int a = brick.Indices[t] * 3, b = brick.Indices[t + 1] * 3, c = brick.Indices[t + 2] * 3;
                    float ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2];
                    float wx = p[c] - p[a], wy = p[c + 1] - p[a + 1], wz = p[c + 2] - p[a + 2];
                    float outward = (uy * wz - uz * wy) * (n[a] + n[b] + n[c]) + (uz * wx - ux * wz) * (n[a + 1] + n[b + 1] + n[c + 1])
                        + (ux * wy - uy * wx) * (n[a + 2] + n[b + 2] + n[c + 2]);
                    if (outward < 0f) wrong++;
                }
            }
            Assert.Greater(down, 40, "no ceiling");
            Assert.Greater(deepest, 5f);
            Assert.Less(darkest, 0.3f, "the end of the tunnel is not dark");
            Assert.Less(wrong, triangles / 500, "faces turned inward");
        }

        [Test]
        public void RimLine_IsSmoothBetweenTheCells()
        {
            // 平らな地面を球で掘ると、縁は円になる。草と土の境（Cut = 0）が 1 つの円に乗ること
            // （角の丸めで円は一様に少し小さくなる。ぎざぎざは半径のばらつきに出る）
            const float voxel = 0.25f, radius = 2.4f, above = 0.4f;
            var volume = new RegionDigVolume(new RegionDigVolumeSpec
                { MinX = 0f, MinZ = 0f, SizeMeters = 16f, VoxelMeters = voxel, DepthMeters = 6f, BlendMeters = 0.35f }, (x, z) => 20.07f);
            volume.Apply(RegionDigEdit.Sphere(8.11f, 20.07f + above, 7.93f, radius, 0f), null);
            float expected = (float)Math.Sqrt(radius * radius - above * above);
            var radii = new List<float>();
            foreach (RegionDigBrick brick in All(volume))
                for (int t = 0; t < brick.Indices.Length; t++)
                {
                    int a = brick.Indices[t], b = brick.Indices[t % 3 == 2 ? t - 2 : t + 1];
                    if (brick.Cut[a] >= 0f || brick.Cut[b] < 0f) continue;
                    float s = brick.Cut[a] / (brick.Cut[a] - brick.Cut[b]);
                    float x = brick.Positions[a * 3] + s * (brick.Positions[b * 3] - brick.Positions[a * 3]) - 8.11f;
                    float z = brick.Positions[a * 3 + 2] + s * (brick.Positions[b * 3 + 2] - brick.Positions[a * 3 + 2]) - 7.93f;
                    radii.Add((float)Math.Sqrt(x * x + z * z));
                }
            Assert.Greater(radii.Count, 40);
            float mean = 0f, worst = 0f;
            foreach (float value in radii) mean += value / radii.Count;
            foreach (float value in radii) worst = Math.Max(worst, Math.Abs(value - mean));
            TestContext.WriteLine($"rim radius {mean:F3} m (cut {expected:F3} m), off the circle by at most {worst:F3} m");
            Assert.AreEqual(expected, mean, 0.35f * volume.Spec.BlendMeters);
            Assert.Less(worst, 0.2f * voxel, "the rim wanders off its circle");
        }

        [Test]
        public void DirtyBricks_AreExactlyEnough()
        {
            RegionDigVolume volume = Volume();
            var before = new RegionDigBrick[volume.BrickCount];
            for (int i = 0; i < before.Length; i++) before[i] = volume.BuildBrick(i);
            var dirty = new List<int>();
            Assert.IsTrue(volume.Apply(RegionDigEdit.Sphere(22f, Slope(22f, 22f), 22f, 1.5f, 0.1f), dirty));
            Assert.Less(dirty.Count, volume.BrickCount);
            for (int i = 0; i < before.Length; i++)
            {
                if (dirty.Contains(i)) continue;
                RegionDigBrick after = volume.BuildBrick(i);
                Assert.AreEqual(before[i] == null, after == null);
                if (after != null) {
                    CollectionAssert.AreEqual(before[i].Positions, after.Positions, "brick " + i);
                    CollectionAssert.AreEqual(before[i].Cut, after.Cut, "rim distance of brick " + i);
                }
            }
        }

        [Test]
        public void WallsAndBottom_CannotBeDugThrough()
        {
            RegionDigVolume volume = Volume();
            for (int i = 0; i < 30; i++)
                volume.Apply(RegionDigEdit.Sphere(volume.Spec.MinX + 0.5f, Slope(17f, 30f) - i, 30f, 3f, 0.2f), null);
            float x = volume.Spec.MinX + 0.4f;
            for (float y = volume.MinY; y < Slope(x, 30f) - 0.3f; y += 0.5f) Assert.Greater(volume.Density(x, y, 30f), 0f, "side wall at " + y);
            Assert.Greater(volume.Density(20f, volume.MinY + 0.4f, 30f), 0f, "bottom");
            Assert.Less(volume.Density(19f, volume.MinY + 2.5f, 30f), 0f, "the pit did not get deep");
        }

        [Test]
        public void ReplayingTheRecord_GivesTheSameShape()
        {
            RegionDigVolume first = Volume(), second = Volume();
            DigTunnel(first);
            Assert.AreEqual(2, first.Edits.Count);
            foreach (RegionDigEdit edit in first.Edits) second.Apply(edit, null);
            for (int i = 0; i < first.BrickCount; i++)
            {
                RegionDigBrick a = first.BuildBrick(i), b = second.BuildBrick(i);
                Assert.AreEqual(a == null, b == null);
                if (a == null) continue;
                CollectionAssert.AreEqual(a.Positions, b.Positions);
                CollectionAssert.AreEqual(a.Indices, b.Indices);
            }
        }

        [Test]
        public void DiggingAir_ChangesNothing()
        {
            RegionDigVolume volume = Volume();
            var dirty = new List<int>();
            Assert.IsFalse(volume.Apply(RegionDigEdit.Sphere(30f, Slope(30f, 30f) + 6f, 30f, 1.5f, 0.1f), dirty));
            Assert.AreEqual(0, dirty.Count);
            Assert.AreEqual(0, volume.Edits.Count);
        }
    }
}
