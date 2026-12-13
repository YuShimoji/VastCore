using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionWeatherResponseReview
    {
        private static string F(float value) => value.ToString("0.0000", CultureInfo.InvariantCulture);

        private readonly struct Gust
        {
            public readonly Vector2 Direction;
            public readonly Vector2 Origin;
            public readonly float Speed;
            public const float TravelSpeed = 4.8f;
            public const float Start = 1f;
            private const float Rise = .65f;
            private const float Hold = 2.65f;
            private const float Fall = .9f;

            public Gust(Vector2 direction, Vector2 origin, float speed)
            {
                Direction = direction.normalized;
                Origin = origin;
                Speed = speed;
            }

            public float LocalTime(Vector2 position, float seconds) =>
                seconds - Start - Vector2.Dot(position - Origin, Direction) / TravelSpeed;

            public (float input, float grass, float wave) At(Vector2 position, float seconds)
            {
                float t = LocalTime(position, seconds);
                float envelope = Mathf.Clamp01(t / Rise) * Mathf.Clamp01((Rise + Hold + Fall - t) / Fall);
                return (Speed * envelope, Speed * Response(t, .22f), Speed * Response(t, .93f));
            }

            private static float Response(float t, float tau)
            {
                float result = Ramp(0f, 0f, 1f / Rise, Mathf.Clamp(t, 0f, Rise), tau);
                result = Ramp(result, 1f, 0f, Mathf.Clamp(t - Rise, 0f, Hold), tau);
                result = Ramp(result, 1f, -1f / Fall, Mathf.Clamp(t - Rise - Hold, 0f, Fall), tau);
                return result * Mathf.Exp(-Mathf.Max(0f, t - Rise - Hold - Fall) / tau);
            }

            private static float Ramp(float initial, float inputAtStart, float slope, float seconds, float tau) =>
                inputAtStart + slope * (seconds - tau) +
                (initial - inputAtStart + slope * tau) * Mathf.Exp(-seconds / tau);
        }

        private sealed class RainDrops : IDisposable
        {
            private const int Count = 1050;
            private readonly GameObject node = new GameObject("Local rain trajectories") { hideFlags = HideFlags.DontSave };
            private readonly Mesh mesh = new Mesh { name = "Rain trajectories - seed 713", hideFlags = HideFlags.HideAndDontSave };
            private readonly Material material;
            private readonly Vector4[] starts = new Vector4[Count];
            private readonly Vector3[] vertices = new Vector3[Count * 4];
            private readonly Vector2[] coordinates = new Vector2[Count * 4];
            private readonly int[] indices = new int[Count * 6];

            public RainDrops(Shader shader)
            {
                var random = new System.Random(713);
                for (int i = 0; i < Count; i++)
                    starts[i] = new Vector4(-29f + Next() * 31f, Next() * 9f, 15f + Next() * 28f, .12f + Next() * .15f);
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                material.SetFloat("_ResponseKind", 3f);
                material.SetFloat("_ResponseCull", (float)CullMode.Off);
                mesh.MarkDynamic();
                node.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = node.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                float Next() => (float)random.NextDouble();
            }

            public void Apply(Camera eye, Transform roof, Vector2 wind, float seconds, float rate, bool intercepted)
            {
                node.SetActive(rate > 0f);
                if (rate <= 0f) return;
                Vector3 velocity = new Vector3(wind.x, -16f, wind.y);
                int vertex = 0, index = 0;
                foreach (Vector4 start in starts)
                {
                    float y = Mathf.Repeat(start.y + velocity.y * seconds, 9f);
                    float age = (9f - y) / -velocity.y;
                    var head = new Vector3(start.x + velocity.x * age, y, start.z + velocity.z * age);
                    if (intercepted && RoofBlocks(roof, head, -velocity)) continue;
                    Vector3 tail = head - velocity.normalized * start.w;
                    Vector3 ray = head - eye.transform.position;
                    float width = Mathf.Clamp(ray.magnitude * .00047f, .0012f, .0075f);
                    Vector3 side = Vector3.Cross(ray, velocity).normalized * width;
                    vertices[vertex] = head - side;
                    vertices[vertex + 1] = head + side;
                    vertices[vertex + 2] = tail - side;
                    vertices[vertex + 3] = tail + side;
                    coordinates[vertex] = Vector2.zero;
                    coordinates[vertex + 1] = Vector2.right;
                    coordinates[vertex + 2] = Vector2.up;
                    coordinates[vertex + 3] = Vector2.one;
                    indices[index++] = vertex;
                    indices[index++] = vertex + 1;
                    indices[index++] = vertex + 2;
                    indices[index++] = vertex + 2;
                    indices[index++] = vertex + 1;
                    indices[index++] = vertex + 3;
                    vertex += 4;
                }
                mesh.Clear(keepVertexLayout: true);
                mesh.SetVertices(vertices, 0, vertex);
                mesh.SetUVs(0, coordinates, 0, vertex);
                mesh.SetTriangles(indices, 0, index, 0);
                material.SetVector("_ResponseClock", new Vector4(seconds, 0f, rate, 0f));
            }

            public void Dispose()
            {
                UnityEngine.Object.DestroyImmediate(node);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // Same local roof plane and extents as the residential rain particle interception.
        private static bool RoofBlocks(Transform roof, Vector3 point, Vector3 backAlongDrop)
        {
            Vector3 local = roof.InverseTransformPoint(point);
            Vector3 path = roof.InverseTransformVector(backAlongDrop);
            const float roofSlope = .0475f;
            float crossing = (2.74f + roofSlope * local.z - local.y) / (path.y - roofSlope * path.z);
            Vector3 roofHit = local + path * crossing;
            return crossing > 0f && Mathf.Abs(roofHit.x) < 1.97f && Mathf.Abs(roofHit.z) < 3.15f;
        }

        private sealed class WetGrid : IDisposable
        {
            private const float Tick = .5f;
            private const float FilmDisplayMillimetres = 1.10f;
            private const float SoilCapacityMillimetres = 2.1f;
            private const float SoilDisplayMillimetres = 1.7f;
            private readonly Rect bounds;
            private readonly int size;
            private readonly Cell[] cells;
            private readonly float[] film, moisture, arrivals;
            private readonly Color32[] pixels;
            public readonly Texture2D Texture;

            private enum Surface { Paving, BareSoil, Planted }

            private struct Cell
            {
                public bool Valid;
                public Surface Ground;
                public float Elevation, Exposure, Gradient;
                public int Downhill;
            }

            public WetGrid(Rect bounds, int size, MeshCollider[] ground, Transform roof, Vector2 rainWind)
            {
                this.bounds = bounds;
                this.size = size;
                cells = new Cell[size * size];
                film = new float[cells.Length];
                moisture = new float[cells.Length];
                arrivals = new float[cells.Length];
                pixels = new Color32[cells.Length];
                Texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                {
                    name = "Weather review surface water, wet soil and local exposure",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                Physics.SyncTransforms();
                var paint = new Dictionary<Mesh, GroundPaint>();
                for (int index = 0; index < cells.Length; index++)
                {
                    Vector2 p = Position(index);
                    Vector3 point = new Vector3(p.x, 20f, p.y);
                    if (!GroundRay(ground, point, out RaycastHit hit)) continue;
                    cells[index] = new Cell
                    {
                        Valid = true,
                        Ground = SurfaceAt(hit, paint),
                        Elevation = hit.point.y,
                        Exposure = ExposedFraction(roof, hit.point, rainWind),
                        Downhill = -1
                    };
                }
                for (int index = 0; index < cells.Length; index++)
                    FindDrain(index);
            }

            public Vector4 Mapping => new Vector4(bounds.xMin, bounds.yMin, 1f / bounds.width, 1f / bounds.height);

            private Vector2 Position(int index) =>
                new Vector2(bounds.x + (index % size + .5f) * bounds.width / size,
                    bounds.y + (index / size + .5f) * bounds.height / size);

            private static bool GroundRay(MeshCollider[] ground, Vector3 point, out RaycastHit highest)
            {
                float distance = 50f;
                highest = default;
                var ray = new Ray(point, Vector3.down);
                foreach (MeshCollider mesh in ground)
                {
                    if (!mesh.Raycast(ray, out RaycastHit hit, distance)) continue;
                    distance = hit.distance;
                    highest = hit;
                }
                return highest.collider;
            }

            private static Surface SurfaceAt(RaycastHit hit, Dictionary<Mesh, GroundPaint> paint)
            {
                for (Transform item = hit.collider.transform; item; item = item.parent)
                    if (item.name.StartsWith("Asphalt, kerbs", StringComparison.Ordinal)) return Surface.Paving;

                var mesh = ((MeshCollider)hit.collider).sharedMesh;
                if (!mesh || !mesh.HasVertexAttribute(VertexAttribute.Color)) return Surface.Planted;
                if (!paint.TryGetValue(mesh, out GroundPaint painted))
                {
                    painted = new GroundPaint(mesh);
                    paint.Add(mesh, painted);
                }
                return painted.IsSoilDominant(hit) ? Surface.BareSoil : Surface.Planted;
            }

            private sealed class GroundPaint
            {
                private readonly Color[] colours;
                private readonly int[] triangles;

                public GroundPaint(Mesh mesh)
                {
                    using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
                    var data = snapshot[0];
                    using var paint = new NativeArray<Color>(data.vertexCount, Allocator.Temp);
                    data.GetColors(paint);
                    colours = paint.ToArray();
                    var flattened = new List<int>();
                    for (int i = 0; i < data.subMeshCount; i++)
                    {
                        using var indices = new NativeArray<int>(data.GetSubMesh(i).indexCount, Allocator.Temp);
                        data.GetIndices(indices, i, true);
                        flattened.AddRange(indices.ToArray());
                    }
                    triangles = flattened.ToArray();
                }

                public bool IsSoilDominant(RaycastHit hit)
                {
                    int offset = hit.triangleIndex * 3;
                    if (offset < 0 || offset + 2 >= triangles.Length) return false;
                    Vector3 barycentric = hit.barycentricCoordinate;
                    // These residential meshes pack loam, turf and mulch in vertex RGB order.
                    Color mixed = colours[triangles[offset]] * barycentric.x +
                        colours[triangles[offset + 1]] * barycentric.y + colours[triangles[offset + 2]] * barycentric.z;
                    return mixed.r >= .65f && mixed.r > 2f * (mixed.g + mixed.b);
                }
            }

            // Sample a small spread of fall directions, because a wind-driven boundary has a penumbra.
            private static float ExposedFraction(Transform roof, Vector3 point, Vector2 wind)
            {
                float exposed = 0f;
                for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    var path = new Vector3(-wind.x + i * .62f, 16f, -wind.y + j * .62f);
                    if (!RoofBlocks(roof, point, path)) exposed += 1f / 9f;
                }
                return Mathf.Clamp01(exposed);
            }

            private void FindDrain(int index)
            {
                ref Cell cell = ref cells[index];
                if (!cell.Valid) return;
                int x = index % size;
                int z = index / size;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    int nz = z + dz;
                    if ((dx == 0 && dz == 0) || nx < 0 || nx >= size || nz < 0 || nz >= size) continue;
                    int next = nz * size + nx;
                    if (!cells[next].Valid) continue;
                    float metres = new Vector2(dx * bounds.width / size, dz * bounds.height / size).magnitude;
                    float grade = (cell.Elevation - cells[next].Elevation) / metres;
                    if (grade <= cell.Gradient + .001f) continue;
                    cell.Gradient = grade;
                    cell.Downhill = next;
                }
            }

            public void Reset()
            {
                Array.Clear(film, 0, film.Length);
                Array.Clear(moisture, 0, moisture.Length);
            }

            public void Advance(float seconds, float rainMmPerHour, bool useRoof = true, bool routeRunoff = true)
            {
                for (float left = seconds; left > 0f; left -= Tick)
                {
                    float dt = Mathf.Min(left, Tick);
                    Array.Clear(arrivals, 0, arrivals.Length);
                    for (int i = 0; i < cells.Length; i++)
                    {
                        Cell cell = cells[i];
                        if (!cell.Valid) continue;
                        film[i] += rainMmPerHour * dt / 3600f * (useRoof ? cell.Exposure : 1f);
                        bool porous = cell.Ground != Surface.Paving;
                        if (porous)
                        {
                            float remaining = Mathf.Clamp01(1f - moisture[i] / SoilCapacityMillimetres);
                            float infiltrated = Mathf.Min(film[i], Mathf.Min(SoilCapacityMillimetres - moisture[i], .038f * dt * remaining));
                            film[i] -= infiltrated;
                            moisture[i] = Mathf.Max(0f, moisture[i] + infiltrated - .00062f * dt);
                        }
                        // Preserve a small depression film. Only excess travels down the measured ground.
                        if (routeRunoff && cell.Downhill >= 0)
                        {
                            float fraction = 1f - Mathf.Exp(-cell.Gradient * .79f * dt);
                            float moved = Mathf.Max(0f, film[i] - (porous ? .095f : .13f)) * fraction;
                            film[i] -= moved;
                            arrivals[cell.Downhill] += moved;
                        }
                        film[i] = Mathf.Max(0f, film[i] - (.00118f + .00104f * cell.Exposure) * dt);
                    }
                    for (int i = 0; i < cells.Length; i++) film[i] += arrivals[i];
                }
            }

            public void Upload(bool intercepted)
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    Cell cell = cells[i];
                    float sheet = Mathf.Clamp01(film[i] / FilmDisplayMillimetres);
                    float absorbed = Mathf.Clamp01(moisture[i] / SoilDisplayMillimetres);
                    pixels[i] = new Color32(Byte(sheet), Byte(absorbed), Byte(intercepted ? cell.Exposure : 1f),
                        cell.Valid ? (byte)255 : (byte)0);
                }
                Texture.SetPixels32(pixels);
                Texture.Apply(false, false);
            }

            private static byte Byte(float value) => (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(value));

            public void Report(StringBuilder result, string state)
            {
                // Average the inner core of each class. Keep the mixed roof edge out of these probes.
                for (int group = 0; group < 4; group++)
                {
                    Surface material = (group & 1) != 0 ? Surface.BareSoil : Surface.Paving;
                    bool cover = (group & 2) != 0;
                    int count = 0;
                    float surface = 0f, absorbed = 0f;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        Cell cell = cells[i];
                        if (!cell.Valid || cell.Ground != material || (cover ? cell.Exposure > .05f : cell.Exposure < .95f)) continue;
                        surface += film[i];
                        absorbed += moisture[i];
                        count++;
                    }
                    result.AppendLine(string.Join("\t", state, cover ? "roof" : "open", material == Surface.BareSoil ? "soil" : "paving",
                        count.ToString(CultureInfo.InvariantCulture), count > 0 ? F(surface / count) : "", count > 0 ? F(absorbed / count) : ""));
                }
            }

            public void SaveMap(string path) => File.WriteAllBytes(path, Texture.EncodeToPNG());
            public void Dispose() => UnityEngine.Object.DestroyImmediate(Texture);
        }
    }
}
