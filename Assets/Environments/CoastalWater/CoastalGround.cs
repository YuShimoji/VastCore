using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Vastcore.Water;

namespace Vastcore.CoastalWater
{
    internal sealed class CoastalGround : IDisposable
    {
        private readonly GameObject root;
        private readonly Shoreline shore;
        private readonly float headlands;
        private readonly int landscapeSeed;
        private readonly float noiseOffset;
        private readonly float landscapeStart;
        private readonly bool barrier;
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private static readonly int TextureId = Shader.PropertyToID("_Surface");
        private static readonly int TurfId = Shader.PropertyToID("_Turf");
        private static readonly int KindId = Shader.PropertyToID("_Kind");
        private static readonly int ScaleId = Shader.PropertyToID("_Scale");
        private static readonly int BedId = Shader.PropertyToID("_CrossSection");

        internal Transform Transform => root.transform;
        internal Material ReceivingSurface { get; }
        internal IReadOnlyList<SwashObstacle> SwashObstacles { get; }

        internal CoastalGround(Scene scene, CoastalWaterSample.Site site, CoastalWaterSample sample)
        {
            shore = site.Shore;
            headlands = site.Headlands;
            landscapeSeed = site.LandscapeSeed;
            noiseOffset = (landscapeSeed % 8191) * 0.071f;
            barrier = shore.Bank == BankType.Barrier;
            landscapeStart = barrier ? shore.BarrierWidth + shore.ReceivingWidth : Mathf.Max(12f, shore.ReceivingWidth);
            root = new GameObject("Coastal environment");
            SceneManager.MoveGameObjectToScene(root, scene);

            Material land = MaterialFor(sample.GroundShader, sample.Sand, sample.Turf, 0, 2.1f);
            Material paving = MaterialFor(sample.GroundShader, sample.Asphalt, sample.Turf, 1, 2.2f);
            Material wall = MaterialFor(sample.GroundShader, sample.Stone, sample.Turf, 2, 2.5f);
            Material rocks = MaterialFor(sample.GroundShader, sample.Stone, sample.Turf, 3, 1.7f);
            CoastalWaterSample.LandscapeLook look = sample.Landscape;
            if (look != null)
            {
                ApplyLandscapeTextures(land, look);
                ApplyLandscapeTextures(rocks, look);
            }
            ReceivingSurface = barrier ? paving : land;
            if (barrier)
            {
                MakeStrip("Seawall", wall, new Vector2[]
                {
                    new Vector2(0f, shore.SeaLevel - 5.2f),
                    new Vector2(0f, shore.SeaLevel + shore.CrestHeight - 0.12f),
                    new Vector2(0.11f, shore.SeaLevel + shore.CrestHeight),
                    new Vector2(shore.BarrierWidth - 0.08f, shore.SeaLevel + shore.CrestHeight),
                    new Vector2(shore.BarrierWidth, shore.SeaLevel + shore.CrestHeight - 0.10f),
                    new Vector2(shore.BarrierWidth, shore.ReceivingY(0f))
                });
                MakeStrip("Asphalt and lane paint", paving, new Vector2[]
                {
                    new Vector2(shore.BarrierWidth, shore.ReceivingY(0f)),
                    new Vector2(landscapeStart, shore.ReceivingY(0f))
                });
            }

            var distances = new List<float> { barrier ? landscapeStart : -11f };
            if (barrier)
            {
                distances.Add(landscapeStart + 0.35f);
                distances.Add(landscapeStart + 0.85f);
                distances.Add(landscapeStart + 1.45f);
                distances.Add(landscapeStart + 2.35f);
            }
            while (distances[distances.Count - 1] < 360f)
            {
                float d = distances[distances.Count - 1];
                distances.Add(d + (d < 24f ? 1.3f : d < 95f ? 3.8f : 8.5f));
            }
            var section = new Vector2[distances.Count];
            for (int i = 0; i < section.Length; i++) section[i].x = distances[i];
            MakeStrip("Beach and headlands", land, section, terrain: true);
            SwashObstacles = MakeRocks(rocks, site.CameraZ);
            if (look != null) PlaceLandscape(sample, look, rocks, site.CameraZ);
        }

        public void Dispose()
        {
            if (root)
            {
                root.SetActive(false);
                Release(root);
            }
            foreach (UnityEngine.Object item in owned) Release(item);
            owned.Clear();
        }

        private static void Release(UnityEngine.Object item)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(item);
            else UnityEngine.Object.DestroyImmediate(item);
        }

        private Material MaterialFor(Shader shader, Texture2D source, Texture2D turf, int kind, float scale)
        {
            var material = new Material(shader);
            if (source) material.SetTexture(TextureId, source);
            if (turf) material.SetTexture(TurfId, turf);
            material.SetFloat(KindId, kind);
            material.SetFloat(ScaleId, scale);
            material.SetVector(BedId, new Vector4(shore.SeaLevel, shore.BarrierWidth, shore.ReceivingWidth,
                barrier ? 1f : 0f));
            material.SetVector("_Landscape", new Vector4(noiseOffset, landscapeStart, 0f, 0f));
            owned.Add(material);
            return material;
        }

        private static void ApplyLandscapeTextures(Material material, CoastalWaterSample.LandscapeLook look)
        {
            if (look.RockAlbedo) material.SetTexture("_Rock", look.RockAlbedo);
            if (look.RockNormal) material.SetTexture("_RockNormal", look.RockNormal);
            if (look.RockRoughness) material.SetTexture("_RockRoughness", look.RockRoughness);
            if (look.GravelAlbedo) material.SetTexture("_Gravel", look.GravelAlbedo);
            if (look.GravelNormal) material.SetTexture("_GravelNormal", look.GravelNormal);
            Vector4 landscape = material.GetVector("_Landscape");
            landscape.z = look.RockAlbedo ? 1f : 0f;
            landscape.w = look.GravelAlbedo ? 1f : 0f;
            material.SetVector("_Landscape", landscape);
        }

        internal float Elevation(float d, float z)
        {
            if (!barrier && d <= landscapeStart) return shore.ReceivingY(d);
            float inland = Mathf.Max(0f, d - landscapeStart);
            float join = shore.ReceivingY(landscapeStart);
            float spur = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.31f, 0.68f,
                Mathf.PerlinNoise(noiseOffset + d * 0.037f, 3.7f + z * 0.023f)));
            float drainage = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.42f, 0.12f,
                Mathf.PerlinNoise(noiseOffset + 6f + d * 0.012f, z * 0.037f + d * 0.023f)));
            float foot = (barrier ? 2f : 5f) + 4.5f * Mathf.PerlinNoise(noiseOffset + 8f, z * 0.045f);
            float cut = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(foot, foot + 2.4f, inland));
            float bench = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(foot + 2.5f, foot + 10f, inland));
            float bluff = (cut * 0.73f + bench * 0.27f)
                * Mathf.Lerp(0.5f, barrier ? 7.7f : 5.7f, spur) * (1f - drainage * 0.65f);
            float berm = barrier ? 0f : Mathf.Sin(Mathf.Clamp01(inland / (7.2f + spur * 3f)) * Mathf.PI)
                * Mathf.Lerp(0.28f, 0.83f, spur);
            float mountain = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(13f, 125f, inland));
            float ridge = Mathf.PerlinNoise(noiseOffset + 20f + d * 0.014f, -8f + z * 0.013f - d * 0.008f);
            float peak = Mathf.PerlinNoise(noiseOffset + 33f + d * 0.009f, -7f + z * 0.0045f);
            float relief = (12f + peak * 42f + ridge * 29f) * headlands - drainage * 14f;
            float micro = (Mathf.PerlinNoise(noiseOffset + d * 0.64f, z * 0.53f) - 0.5f)
                * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 5f, inland)) * (0.26f + spur * 0.57f);
            return join + berm + bluff + mountain * relief + micro;
        }

        private void MakeStrip(string name, Material material, Vector2[] section, bool terrain = false)
        {
            var vertices = new List<Vector3>();
            var data = new List<Vector2>();
            var indices = new List<int>();
            float z = shore.StartZ;
            int rows = 0;
            while (true)
            {
                foreach (Vector2 point in section)
                {
                    float y = terrain ? Elevation(point.x, z) : point.y;
                    vertices.Add(new Vector3(shore.X(point.x, z), y, z));
                    data.Add(new Vector2(point.x, z));
                }
                rows++;
                if (z >= shore.EndZ) break;
                z = Mathf.Min(shore.EndZ, z + (z < 100f ? 1.2f : z < 240f ? 2.5f : 5f));
            }
            for (int r = 0; r < rows - 1; r++)
            for (int c = 0; c < section.Length - 1; c++)
            {
                int start = r * section.Length + c;
                int next = start + section.Length;
                indices.Add(start); indices.Add(next); indices.Add(start + 1);
                indices.Add(start + 1); indices.Add(next); indices.Add(next + 1);
            }
            AddMesh(name, material, vertices, data, indices);
        }

        private void PlaceLandscape(CoastalWaterSample sample, CoastalWaterSample.LandscapeLook look,
            Material rock, float cameraZ)
        {
            var props = new GameObject("Coastal rocks and vegetation").transform;
            props.SetParent(root.transform, false);
            var random = new System.Random(landscapeSeed);
            var vergeRandom = new System.Random(unchecked(landscapeSeed * 13 + 19));
            var shelfRandom = new System.Random(unchecked(landscapeSeed * 31 + 43));
            Material grass = MaterialFor(sample.GroundShader, look.LeafAlbedo, null, 4, 1f);
            grass.SetFloat("_Cull", (float)CullMode.Off);
            Material gravel = MaterialFor(sample.GroundShader, sample.Stone, null, 5, 0.8f);
            ApplyLandscapeTextures(gravel, look);
            float startZ = Mathf.Max(shore.StartZ + 6f, cameraZ - 14f);
            float endZ = Mathf.Min(shore.EndZ - 9f, cameraZ + 238f);
            float nextShelfZ = cameraZ + 34f;

            for (float z = startZ + 5f; z < endZ; z += Range(random, 13f, 23f))
            {
                float shape = Mathf.PerlinNoise(noiseOffset + 15f, z * 0.043f);
                float toe = (barrier ? 2f : 5f) + 4.5f * Mathf.PerlinNoise(noiseOffset + 8f, z * 0.045f);
                if (look.Outcrops != null && look.Outcrops.Length > 0 && shape > 0.42f)
                {
                    int count = shape > 0.55f ? 3 : 2;
                    for (int i = 0; i < count; i++)
                    {
                        float pieceZ = z + i * Range(random, 1.7f, 3.2f);
                        float depth = landscapeStart + toe - 0.65f + i * Range(random, 0.53f, 1.46f);
                        float length = Range(random, 3.8f, 7.7f);
                        Vector3 size = new Vector3(length * Range(random, 0.54f, 0.79f),
                            length * Range(random, 0.22f, 0.35f), length);
                        Place(look.Outcrops[random.Next(look.Outcrops.Length)], rock, props,
                            depth, pieceZ, size, Range(random, -26f, 30f), size.y * 0.33f, seatOnSlope: true);
                    }
                }

                if (look.ShoreShelf && z >= nextShelfZ && z < cameraZ + 142f && shape > 0.44f)
                {
                    // Keep the beach's runup clear and sink the road shelves into the wall toe.
                    float depth = barrier ? -1.95f - shape * 0.20f : -8.6f - 4f * shape;
                    float scale = Range(shelfRandom, 0.84f, 1.11f);
                    float bed = barrier ? shore.SeaLevel - 0.72f : Elevation(depth, z);
                    Place(look.ShoreShelf, null, props, depth, z, new Vector3(4.86f, 1.34f, 9.25f) * scale,
                        Range(shelfRandom, -16f, 17f), 0f, supportY: bed);
                    nextShelfZ = z + Range(shelfRandom, 35f, 62f);
                }
            }

            for (float z = startZ + 2f; z < endZ; z += Range(random, 3.5f, 7.8f))
            {
                float cover = Mathf.PerlinNoise(noiseOffset + 41f, z * 0.14f);
                if (cover < 0.37f) continue;
                float edge = landscapeStart + (barrier ? 0.55f : 3.2f);
                float verge = edge + Range(vergeRandom, barrier ? 0.37f : 0.11f, barrier ? 0.82f : 1.28f);
                GameObject gravelPatch = barrier && look.RoadVerge ? look.RoadVerge : look.LooseGravel;
                if (gravelPatch)
                {
                    float length = Range(vergeRandom, 0.90f, 1.94f);
                    float height = barrier && look.RoadVerge ? Range(vergeRandom, 0.18f, 0.29f) : Range(vergeRandom, 0.055f, 0.105f);
                    Place(gravelPatch, gravelPatch == look.RoadVerge ? null : gravel, props,
                        verge, z, new Vector3(Range(vergeRandom, 0.46f, 0.85f), height, length),
                        Range(vergeRandom, -16f, 16f), 0.031f);
                }
                if (!look.ShortGrass) continue;
                int blades = z < cameraZ + 58f && cover > 0.48f ? 4 : 1;
                for (int i = 0; i < blades; i++)
                {
                    float height = Range(random, 0.14f, 0.39f) * (barrier ? 1f : 1.19f);
                    float depth = edge + Range(random, 0.26f, barrier ? 3.5f : 9.4f);
                    Place(look.ShortGrass, grass, props, depth, z + Range(random, -1.7f, 1.7f),
                        new Vector3(height * 1.76f, height, height * 1.57f), Range(random, 0f, 360f), 0.023f);
                }
            }
        }

        private void Place(GameObject source, Material material, Transform parent, float d, float z,
            Vector3 size, float yaw, float sink, bool seatOnSlope = false, float? supportY = null)
        {
            if (!source || z < shore.StartZ || z > shore.EndZ) return;
            var item = UnityEngine.Object.Instantiate(source, parent, false);
            Transform placement = item.transform;
            placement.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            placement.localScale = Vector3.one;
            Renderer[] renderers = item.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
            {
                Release(item);
                return;
            }

            Bounds bounds = renderers[0].bounds;
            foreach (Renderer renderer in renderers)
            {
                bounds.Encapsulate(renderer.bounds);
                if (material) renderer.sharedMaterial = material;
                if (material && !seatOnSlope) renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            Vector3 scale = new Vector3(size.x / Mathf.Max(0.001f, bounds.size.x),
                size.y / Mathf.Max(0.001f, bounds.size.y), size.z / Mathf.Max(0.001f, bounds.size.z));
            float following = Mathf.Atan2(shore.X(d, z + 1f) - shore.X(d, z - 1f), 2f) * Mathf.Rad2Deg;
            Quaternion rotation = Quaternion.Euler(0f, yaw + following, 0f);
            Vector3 foot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            float bed = supportY ?? Elevation(d, z);
            if (seatOnSlope)
            {
                float radius = size.x * 0.48f;
                float lowEdge = Mathf.Min(Elevation(d - radius, z), Elevation(d + radius, z));
                bed -= Mathf.Clamp(bed - lowEdge, 0f, size.y * 0.36f);
            }
            Vector3 destination = new Vector3(shore.X(d, z), bed - sink, z);
            placement.localScale = scale;
            placement.SetLocalPositionAndRotation(destination - rotation * Vector3.Scale(foot, scale), rotation);
        }

        private static float Range(System.Random random, float min, float max) =>
            Mathf.Lerp(min, max, (float)random.NextDouble());

        private IReadOnlyList<SwashObstacle> MakeRocks(Material material, float cameraZ)
        {
            if (barrier) return Array.Empty<SwashObstacle>();
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var indices = new List<int>();
            var random = new System.Random(1827);
            var obstacles = new List<SwashObstacle>();
            for (int i = 0; i < 860; i++)
            {
                float z = Mathf.Lerp(Mathf.Max(shore.StartZ, -24f), Mathf.Min(shore.EndZ, 134f), (float)random.NextDouble());
                float reach = (float)random.NextDouble();
                float d = Mathf.Lerp(1.2f, 27f, Mathf.Pow(reach, 1.55f));
                float size = Mathf.Lerp(0.029f, 0.73f, Mathf.Pow((float)random.NextDouble(), 4.6f));
                float flatten = Mathf.Lerp(0.17f, 0.65f, (float)random.NextDouble());
                float yaw = (float)random.NextDouble() * Mathf.PI * 2f;
                // Preserve the contact pebbles and their footprints. Group inland props separately.
                if (d > Mathf.Max(landscapeStart + 1.5f, shore.ReceivingWidth + size)) continue;
                float height = Elevation(d, z);
                Vector3 center = new Vector3(shore.X(d, z), height - size * 0.047f, z);
                AddRock(center, d, size, flatten, yaw, vertices, uv, indices);
                if (size > 0.16f && d - size < shore.ReceivingWidth && z > cameraZ + 2f && z < cameraZ + 44f)
                    obstacles.Add(new SwashObstacle(new Vector2(d, z), new Vector2(size * 1.04f, size * 0.80f)));
            }
            AddMesh("Shingle and shore rocks", material, vertices, uv, indices);
            obstacles.Sort((a, b) => (b.Radii.x / (b.Centre.y - cameraZ)).CompareTo(a.Radii.x / (a.Centre.y - cameraZ)));
            if (obstacles.Count > CoastalWaterRenderer.MaximumSwashObstacles)
                obstacles.RemoveRange(CoastalWaterRenderer.MaximumSwashObstacles,
                    obstacles.Count - CoastalWaterRenderer.MaximumSwashObstacles);
            return obstacles;
        }

        private static void AddRock(Vector3 center, float d, float size, float flatten, float yaw,
            List<Vector3> vertices, List<Vector2> uv, List<int> indices)
        {
            const int sides = 7;
            int start = vertices.Count;
            vertices.Add(center + new Vector3(size * 0.08f, size * flatten, -size * 0.16f));
            uv.Add(new Vector2(d, center.z));
            for (int ring = 0; ring < 2; ring++)
            for (int side = 0; side < sides; side++)
            {
                float a = side * (2f * Mathf.PI / sides) + yaw + ring * 0.18f;
                float radius = size * (0.73f + Mathf.Sin(a * 3f + yaw) * 0.17f + ring * 0.29f);
                float y = size * (ring == 0 ? flatten * (0.71f + 0.22f * Mathf.Sin(a * 2f)) : -0.06f);
                vertices.Add(center + new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius * 0.76f));
                uv.Add(new Vector2(d, center.z));
            }
            for (int i = 0; i < sides; i++)
            {
                int a = start + 1 + i;
                int b = start + 1 + (i + 1) % sides;
                indices.Add(start); indices.Add(b); indices.Add(a);
                indices.Add(a); indices.Add(b); indices.Add(a + sides);
                indices.Add(b); indices.Add(b + sides); indices.Add(a + sides);
            }
        }

        private void AddMesh(string name, Material material, List<Vector3> vertices, List<Vector2> values, List<int> indices)
        {
            var mesh = new Mesh { name = name };
            if (vertices.Count > ushort.MaxValue) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, values);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            var item = new GameObject(name);
            item.transform.SetParent(root.transform, false);
            item.AddComponent<MeshFilter>().sharedMesh = mesh;
            item.AddComponent<MeshRenderer>().sharedMaterial = material;
            owned.Add(mesh);
        }
    }
}
