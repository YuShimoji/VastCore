using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 掘れる地形の試作で使う 1 か所（VGS-025）。草に覆われ、土が約 1.4 m ある、傾き約 0.4 の斜面。
    /// 広い世界の配置には使わない。座標はチャンクの北西の角からの m（X 東・Z 南）。
    /// </summary>
    public sealed class RegionDigSample
    {
        public const int Seed = 49;
        public const double EastM = 76904.0;
        public const double SouthM = 198256.0;

        public struct View
        {
            public string Name;
            public float EyeX, EyeY, EyeZ, TargetX, TargetY, TargetZ, Fov;
        }

        public RegionDigVolumeSpec Volume;
        /// <summary>見た目を確かめる穴：斜面へ入る横穴と、続けて掘った跡の縦穴。</summary>
        public readonly List<RegionDigEdit> Edits = new List<RegionDigEdit>();
        public readonly List<View> Views = new List<View>();
        /// <summary>歩いて入る道：横穴の前・入口・奥。</summary>
        public float[] Approach, Mouth, End;

        public static RegionDigSample Create(float centerX, float centerZ, float voxel, Func<float, float, float> height)
        {
            const float size = 48f, cell = 2f;
            var sample = new RegionDigSample
            {
                Volume = new RegionDigVolumeSpec
                {
                    MinX = (float)Math.Round((centerX - size * 0.5f) / cell) * cell,
                    MinZ = (float)Math.Round((centerZ - size * 0.5f) / cell) * cell,
                    SizeMeters = size, VoxelMeters = voxel, DepthMeters = 10f, BlendMeters = Math.Max(0.5f, voxel), Seed = Seed,
                },
            };
            float gx = height(centerX + 10f, centerZ) - height(centerX - 10f, centerZ);
            float gz = height(centerX, centerZ + 10f) - height(centerX, centerZ - 10f);
            float length = Math.Max(1e-4f, (float)Math.Sqrt(gx * gx + gz * gz));
            float ux = gx / length, uz = gz / length, sx = -uz, sz = ux; // 斜面の上の向きと、その横
            float[] At(float along, float up, float above)
            {
                float x = centerX + sx * along + ux * up, z = centerZ + sz * along + uz * up;
                return new[] { x, height(x, z) + above, z };
            }

            float[] mouth = At(0f, -6f, 1f), bend = At(0.5f, 4f, 0f), end = At(5f, 12f, 0f);
            float floor = mouth[1] - 1.1f;
            bend[1] = floor + 1.3f;
            end[1] = floor + 1.5f;
            void Tunnel(float[] a, float[] b, float radius, float y, float rough) => sample.Edits.Add(new RegionDigEdit
            {
                Ax = a[0], Ay = a[1], Az = a[2], Bx = b[0], By = b[1], Bz = b[2], Radius = radius, Roughness = rough, HasFloor = true, FloorY = y,
            });
            Tunnel(mouth, bend, 1.9f, floor, 0.16f);
            Tunnel(bend, end, 2.2f, floor + 0.1f, 0.2f);
            foreach (float[] dig in new[]
                { new[] { -8f, -5f, 0.2f, 1.5f }, new[] { -9.2f, -4.4f, 0.9f, 1.4f }, new[] { -8.4f, -3.6f, 1.4f, 1.5f }, new[] { -9.4f, -5.6f, 1.6f, 1.3f } })
            {
                float[] p = At(dig[0], dig[1], -dig[2]);
                sample.Edits.Add(RegionDigEdit.Sphere(p[0], p[1], p[2], dig[3], 0.12f));
            }

            void Look(string name, float[] eye, float[] target, float fov) => sample.Views.Add(new View
            {
                Name = name, EyeX = eye[0], EyeY = eye[1], EyeZ = eye[2], TargetX = target[0], TargetY = target[1], TargetZ = target[2], Fov = fov,
            });
            Look("wide", At(-7f, -14f, 3.2f), At(-3.5f, -3.5f, 0f), 55f);
            Look("mouth", At(1.5f, -12.5f, 1.7f), At(0.3f, -3f, 1f), 50f);
            Look("pit", At(-7f, -9f, 1.7f), At(-8.8f, -4.4f, -0.9f), 50f);
            Look("inside", new[] { end[0], floor + 1.8f, end[2] }, new[] { mouth[0], floor + 1.5f, mouth[2] }, 65f);
            Look("face", new[] { bend[0], floor + 1.7f, bend[2] }, new[] { mouth[0] + sx * 2.4f, floor + 1.5f, mouth[2] + sz * 2.4f }, 60f);
            sample.Approach = At(0f, -12f, 0f);
            sample.Mouth = new[] { mouth[0], floor, mouth[2] };
            sample.End = new[] { end[0], floor + 0.1f, end[2] };
            return sample;
        }
    }
}
