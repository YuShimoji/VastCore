using System;
using UnityEngine;

namespace Vastcore.RegionMap
{
    // Connected river cross-sections surveyed against the package's ground colliders.
    internal sealed class RiverCrossSections : IDisposable
    {
        internal const float StageStep = .04f;
        internal const int StageCount = 23;
        internal const float MaximumRise = StageStep * (StageCount - 1);
        internal const float Downstream = -6f;
        internal const float ReachLength = 24f;
        private const float RowStep = .5f;
        private const float FirstRow = Downstream - ReachLength;
        private const int RowCount = 241;
        private const float SampleStep = .20f;
        private const float ScanMargin = 9f;

        private readonly double[,] volumes = new double[3, StageCount];
        private readonly double[,] areas = new double[3, StageCount];
        internal Texture2D Banks { get; }
        internal Vector4 Grid => new Vector4(FirstRow, RowStep, RowCount, 1f / StageStep);
        internal float[] BaseElevation { get; } = new float[3];

        // Rows are (left X, right X, authored water Y, world Z) in ascending Z.
        internal RiverCrossSections(Vector4[] strip, MeshCollider[] ground)
        {
            if (strip.Length < 2 || ground.Length == 0 || strip[0].w > FirstRow ||
                strip[strip.Length - 1].w < FirstRow + (RowCount - 1) * RowStep)
                throw new ArgumentException("The surveyed reach must have terrain and a continuous authored water strip.");

            var pixels = new Color[RowCount * StageCount];
            int segment = 0;
            int[] sectionSamples = new int[3];
            for (int row = 0; row < RowCount; row++)
            {
                float z = FirstRow + row * RowStep;
                while (strip[segment + 1].w < z) segment++;
                Vector4 a = strip[segment], b = strip[segment + 1];
                Vector4 surface = Vector4.Lerp(a, b, Mathf.InverseLerp(a.w, b.w, z));
                float centre = (surface.x + surface.y) * .5f;
                int halfSamples = Mathf.CeilToInt((surface.y - centre + ScanMargin) / SampleStep);
                var bed = new float[halfSamples * 2 + 1];
                for (int i = 0; i < bed.Length; i++)
                    bed[i] = GroundHeight(ground, centre + (i - halfSamples) * SampleStep, z);

                int section = 2 - Mathf.FloorToInt((z - Downstream) / ReachLength);
                bool inSurveyedReach = section >= 0 && section < 3;
                if (inSurveyedReach)
                {
                    sectionSamples[section]++;
                    if (Mathf.Abs(z - Centre(section)) < RowStep * .25f)
                        BaseElevation[section] = surface.z;
                }

                for (int step = 0; step < StageCount; step++)
                {
                    float surfaceY = surface.z + step * StageStep;
                    if (bed[halfSamples] >= surfaceY)
                        throw new InvalidOperationException($"Water centre is dry at Z={z:F2}, Y={surfaceY:F2} (bed {bed[halfSamples]:F2}).");

                    // Scan outward from the thalweg. The first dry or unsurveyed point blocks further expansion.
                    (float left, double leftArea) = Bank(-1);
                    (float right, double rightArea) = Bank(1);
                    pixels[step * RowCount + row] = new Color(left, right, surface.x, surface.y);
                    if (!inSurveyedReach) continue;
                    volumes[section, step] += (leftArea + rightArea) * RowStep;
                    areas[section, step] += (right - left) * RowStep;

                    (float edge, double crossArea) Bank(int direction)
                    {
                        double area = 0;
                        int last = halfSamples;
                        for (int i = last + direction; i >= 0 && i < bed.Length; i += direction)
                        {
                            float depth = surfaceY - bed[last];
                            if (bed[i] >= surfaceY)
                            {
                                float fraction = float.IsPositiveInfinity(bed[i]) ? 0f :
                                    depth / (bed[i] - bed[last]);
                                area += .5d * depth * fraction * SampleStep;
                                return (centre + (last - halfSamples + direction * fraction) * SampleStep, area);
                            }
                            area += .5d * (depth + surfaceY - bed[i]) * SampleStep;
                            last = i;
                        }
                        return (centre + (last - halfSamples) * SampleStep, area);
                    }
                }
            }

            for (int i = 0; i < sectionSamples.Length; i++)
            {
                if (sectionSamples[i] * RowStep != ReachLength || volumes[i, 0] <= 0)
                    throw new InvalidOperationException("The river survey has an incomplete reach.");
            }
            if (BaseElevation[0] <= BaseElevation[2])
                throw new InvalidOperationException("The river survey does not fall toward downstream.");

            Banks = new Texture2D(RowCount, StageCount, TextureFormat.RGBAFloat, false, true)
            {
                name = "River connected bank limits",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Banks.SetPixels(pixels);
            Banks.Apply(false, true);
        }

        internal static float Centre(int section) => Downstream + (2.5f - section) * ReachLength;

        private static float GroundHeight(MeshCollider[] ground, float x, float z)
        {
            float height = float.PositiveInfinity;
            Ray ray = new Ray(new Vector3(x, 90f, z), Vector3.down);
            foreach (MeshCollider collider in ground)
            {
                if (collider.Raycast(ray, out RaycastHit hit, 140f))
                    height = float.IsPositiveInfinity(height) ? hit.point.y : Mathf.Max(height, hit.point.y);
            }
            return height;
        }

        internal double BaseVolume(int section) => volumes[section, 0];

        internal (float Rise, double Area) Waterline(int section, double excess)
        {
            double volume = volumes[section, 0] + excess;
            for (int i = 1; i < StageCount; i++)
            {
                if (volume > volumes[section, i]) continue;
                double fraction = (volume - volumes[section, i - 1]) /
                    (volumes[section, i] - volumes[section, i - 1]);
                double area = areas[section, i - 1] + fraction * (areas[section, i] - areas[section, i - 1]);
                return ((i - 1 + (float)fraction) * StageStep, area);
            }

            double lastArea = areas[section, StageCount - 1];
            return (MaximumRise + (float)((volume - volumes[section, StageCount - 1]) / lastArea), lastArea);
        }

        public void Dispose() => UnityEngine.Object.Destroy(Banks);
    }
}
