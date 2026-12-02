using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    // One sampled depression in the residential ground mesh. All elevations are world Y in metres.
    internal sealed class ResidentialDepression
    {
        private const int CurveSteps = 64;
        private readonly List<(Vector3 a, Vector3 b, Vector3 c)> triangles = new();
        private readonly double[] volumes = new double[CurveSteps + 1];
        private readonly Vector3[] polygon = new Vector3[4];
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector2> depths = new();
        private readonly List<int> indices = new();

        public Vector3 Bottom { get; }
        public float SpillElevation { get; }
        public double CapacityLitres => volumes[CurveSteps];
        public double FullArea { get; }

        public ResidentialDepression(MeshCollider[] surfaces, Rect patch, Rect seedArea, float spacing, bool requireContinuousGround = true)
        {
            int width = Mathf.CeilToInt(patch.width / spacing) + 1;
            int length = Mathf.CeilToInt(patch.height / spacing) + 1;
            var points = new Vector3[width * length];
            var connected = new bool[points.Length];
            var queue = new Queue<int>();
            int seed = -1;
            float highest = float.NegativeInfinity;
            for (int z = 0; z < length; z++)
            for (int x = 0; x < width; x++)
            {
                int index = z * width + x;
                var point = new Vector3(patch.xMin + x * spacing, 0f, patch.yMin + z * spacing);
                if (!TrySampleGround(surfaces, ref point))
                {
                    if (requireContinuousGround) throw new InvalidOperationException($"Residential sample missed the ground at {point}.");
                    // An uncovered mesh seam cannot carry water or support a water triangle.
                    points[index] = new Vector3(point.x, float.PositiveInfinity, point.z);
                    continue;
                }
                points[index] = point;
                float height = points[index].y;
                highest = Mathf.Max(highest, height);
                if (seedArea.Contains(new Vector2(point.x, point.z)) && (seed < 0 || height < points[seed].y))
                    seed = index;
            }

            if (seed < 0) throw new InvalidOperationException("Residential depression sample contains no seed points.");
            Bottom = points[seed];
            // Find the lowest level at which this low point connects to the sample boundary.
            float lower = Bottom.y, upper = highest;
            for (int i = 0; i < 19; i++)
            {
                float middle = (lower + upper) * .5f;
                if (ReachesBoundary(middle)) upper = middle;
                else lower = middle;
            }
            SpillElevation = lower;
            if (SpillElevation - Bottom.y < .002f)
                throw new InvalidOperationException($"Residential low point {Bottom} drains at {SpillElevation:F4} m.");
            ReachesBoundary(SpillElevation);

            for (int z = 0; z < length - 1; z++)
            for (int x = 0; x < width - 1; x++)
            {
                int a = z * width + x;
                int b = a + width;
                AddTriangle(a, b, a + 1);
                AddTriangle(a + 1, b, b + 1);
            }

            for (int i = 1; i <= CurveSteps; i++)
                volumes[i] = Measure(LevelAt(i), false).litres;
            FullArea = Measure(SpillElevation, false).area;

            void AddTriangle(int a, int b, int c)
            {
                if ((connected[a] || connected[b] || connected[c]) && !float.IsPositiveInfinity(points[a].y) &&
                    !float.IsPositiveInfinity(points[b].y) && !float.IsPositiveInfinity(points[c].y))
                    triangles.Add((points[a], points[b], points[c]));
            }

            bool ReachesBoundary(float elevation)
            {
                Array.Clear(connected, 0, connected.Length);
                queue.Clear();
                connected[seed] = true;
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    int index = queue.Dequeue();
                    int x = index % width, z = index / width;
                    if (x == 0 || x == width - 1 || z == 0 || z == length - 1) return true;
                    Visit(index - 1);
                    Visit(index + 1);
                    Visit(index - width);
                    Visit(index + width);
                    Visit(index - width + 1);
                    Visit(index + width - 1);
                }
                return false;

                void Visit(int index)
                {
                    if (connected[index] || points[index].y > elevation) return;
                    connected[index] = true;
                    queue.Enqueue(index);
                }
            }
        }

        internal static Vector3 SampleGround(MeshCollider[] surfaces, Vector3 point)
        {
            if (!TrySampleGround(surfaces, ref point))
                throw new InvalidOperationException($"Residential sample missed the ground at {point}.");
            return point;
        }

        private static bool TrySampleGround(MeshCollider[] surfaces, ref Vector3 point)
        {
            var ray = new Ray(new Vector3(point.x, 12f, point.z), Vector3.down);
            float height = float.NegativeInfinity;
            foreach (MeshCollider surface in surfaces)
                if (surface.Raycast(ray, out RaycastHit hit, 24f)) height = Mathf.Max(height, hit.point.y);
            if (float.IsNegativeInfinity(height)) return false;
            point.y = height;
            return true;
        }

        private float LevelAt(int step) => Mathf.Lerp(Bottom.y, SpillElevation, step / (float)CurveSteps);

        public float WaterElevation(double litres)
        {
            if (litres <= 0) return Bottom.y;
            int step = Array.BinarySearch(volumes, Math.Min(litres, CapacityLitres));
            if (step >= 0) return LevelAt(step);
            int upper = ~step;
            double fraction = (litres - volumes[upper - 1]) / (volumes[upper] - volumes[upper - 1]);
            return Mathf.Lerp(LevelAt(upper - 1), LevelAt(upper), (float)fraction);
        }

        public double Draw(Mesh mesh, float elevation)
        {
            vertices.Clear();
            depths.Clear();
            indices.Clear();
            double area = Measure(elevation, true).area;
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, depths);
            mesh.SetTriangles(indices, 0);
            return area;
        }

        private (double litres, double area) Measure(float level, bool emit)
        {
            double litres = 0, wetArea = 0;
            foreach (var (a, b, c) in triangles)
            {
                int count = 0;
                Clip(a, b);
                Clip(b, c);
                Clip(c, a);
                if (count < 3) continue;
                int first = vertices.Count;
                for (int i = 1; i < count - 1; i++)
                {
                    Vector3 edgeA = polygon[i] - polygon[0], edgeB = polygon[i + 1] - polygon[0];
                    double area = Math.Abs(edgeA.x * edgeB.z - edgeB.x * edgeA.z) * .5;
                    wetArea += area;
                    double depth = (3d * level - polygon[0].y - polygon[i].y - polygon[i + 1].y) / 3d;
                    litres += area * depth * 1000d;
                    if (!emit) continue;
                    indices.Add(first);
                    indices.Add(first + i);
                    indices.Add(first + i + 1);
                }
                if (!emit) continue;
                for (int i = 0; i < count; i++)
                {
                    vertices.Add(new Vector3(polygon[i].x, level + .0005f, polygon[i].z));
                    depths.Add(new Vector2(Mathf.Max(0f, level - polygon[i].y), 0f));
                }

                void Clip(Vector3 from, Vector3 to)
                {
                    bool fromWet = from.y < level, toWet = to.y < level;
                    if (fromWet) polygon[count++] = from;
                    if (fromWet != toWet) polygon[count++] = Vector3.Lerp(from, to, (level - from.y) / (to.y - from.y));
                }
            }
            return (litres, wetArea);
        }
    }
}
