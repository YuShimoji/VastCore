using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.Water
{
    /// <summary>Owns the meshes and materials for one local coast. Call Render with a shared water clock.</summary>
    public sealed class CoastalWaterRenderer : IDisposable
    {
        private const int SprayQuads = 2450;
        private const int BarrierDropletCandidates = 3700;
        public const int MaximumSwashObstacles = 8;
        private static readonly int WaveId = Shader.PropertyToID("_Wave");
        private static readonly int MotionId = Shader.PropertyToID("_Motion");
        private static readonly int BankId = Shader.PropertyToID("_Bank");
        private static readonly int ShoreId = Shader.PropertyToID("_Shore");
        private static readonly int DeepId = Shader.PropertyToID("_DeepWater");
        private static readonly int ShallowId = Shader.PropertyToID("_ShallowWater");
        private static readonly int BedTintId = Shader.PropertyToID("_BedTint");
        private static readonly int AbsorptionId = Shader.PropertyToID("_Absorption");
        private static readonly int RoughnessId = Shader.PropertyToID("_WaterRoughness");
        private static readonly int RippleId = Shader.PropertyToID("_RippleNormal");
        private static readonly int FoamMaskId = Shader.PropertyToID("_FoamMask");
        private static readonly int BreakingId = Shader.PropertyToID("_Breaking");
        private static readonly int FilmFoamId = Shader.PropertyToID("_FilmFoam");
        private static readonly int WetHoldId = Shader.PropertyToID("_WetHold");
        private static readonly int SwashShapeId = Shader.PropertyToID("_SwashShape");
        private static readonly int SwashObstaclesId = Shader.PropertyToID("_SwashObstacles");
        private static readonly int TimeId = Shader.PropertyToID("_WaterTime");

        private readonly GameObject root;
        private readonly GameObject contacts;
        private readonly Mesh surfaceMesh;
        private readonly Mesh contactsMesh;
        private readonly Material waterMaterial;
        private readonly Material contactMaterial;
        private readonly Material receivingSurface;
        private bool disposed;

        public CoastalWaterRenderer(Transform parent, Shoreline shore, Shader surface, Shader contact)
            : this(parent, shore, surface, contact, null)
        {
        }

        public CoastalWaterRenderer(Transform parent, Shoreline shore, Shader surface, Shader contact, Material receivingSurface,
            IReadOnlyList<SwashObstacle> swashObstacles = null, bool sceneRefraction = false)
        {
            if (shore == null || shore.EndZ <= shore.StartZ) throw new ArgumentException("Shoreline needs a positive length.", nameof(shore));
            if (!surface || !contact) throw new ArgumentException("Assign both VastCore water shaders.");

            this.receivingSurface = receivingSurface;
            root = new GameObject("Water");
            root.transform.SetParent(parent, false);
            waterMaterial = new Material(surface) { name = "Sea surface (instance)" };
            if (sceneRefraction)
            {
                // The camera's opaque colour and depth copies must precede water, and shoreline spray must follow it.
                waterMaterial.renderQueue = (int)RenderQueue.Transparent - 100;
                waterMaterial.EnableKeyword("COASTAL_SCENE_REFRACTION");
            }
            contactMaterial = new Material(contact) { name = "Shore contact (instance)" };
            if (shore.Bank == BankType.Barrier) contactMaterial.EnableKeyword("COASTAL_BARRIER");

            surfaceMesh = MakeSurface(shore, Alongshore(shore, 0.85f));
            contactsMesh = MakeContacts(shore, Alongshore(shore, 0.43f));
            AddMesh(root.transform, "Sea surface", surfaceMesh, waterMaterial);
            contacts = AddMesh(root.transform, "Breaker, wave runup and spray", contactsMesh, contactMaterial);

            Vector4 bank = new Vector4(shore.Bank == BankType.Barrier ? 1f : 0f, Mathf.Max(0.012f, shore.BeachSlope),
                Mathf.Max(0.1f, shore.CrestHeight), shore.ReceivingHeight);
            Vector4 section = new Vector4(shore.SeaLevel, Mathf.Max(0.1f, shore.BarrierWidth),
                Mathf.Max(0.5f, shore.ReceivingWidth), shore.SafeBreakerDistance);
            waterMaterial.SetVector(BankId, bank);
            waterMaterial.SetVector(ShoreId, section);
            waterMaterial.SetColor(BedTintId, shore.BedTint);
            contactMaterial.SetVector(BankId, bank);
            contactMaterial.SetVector(ShoreId, section);
            contactMaterial.SetFloat(FilmFoamId, Mathf.Clamp01(shore.FilmFoam));
            int obstacleCount = shore.Bank == BankType.Beach ? Mathf.Min(swashObstacles?.Count ?? 0, MaximumSwashObstacles) : 0;
            contactMaterial.SetVector(SwashShapeId, new Vector4(obstacleCount, Mathf.Clamp01(shore.SwashDeflection), 0f, 0f));
            if (obstacleCount > 0)
            {
                var footprints = new Vector4[MaximumSwashObstacles];
                for (int i = 0; i < obstacleCount; i++)
                {
                    SwashObstacle stone = swashObstacles[i];
                    footprints[i] = new Vector4(stone.Centre.x, stone.Centre.y,
                        Mathf.Max(0.04f, stone.Radii.x), Mathf.Max(0.04f, stone.Radii.y));
                }
                contactMaterial.SetVectorArray(SwashObstaclesId, footprints);
            }
            if (receivingSurface)
            {
                receivingSurface.SetVector(BankId, bank);
                receivingSurface.SetVector(ShoreId, section);
                receivingSurface.SetFloat(WetHoldId, Mathf.Clamp(shore.WetHoldSeconds, 0f, 12f));
            }
        }

        public void Render(SeaState state, float seconds, bool flat = false)
        {
            if (disposed) throw new ObjectDisposedException(nameof(CoastalWaterRenderer));
            if (!state) throw new ArgumentNullException(nameof(state));

            float amplitude = flat ? 0f : state.SafeAmplitude;
            Vector2 direction = state.Direction;
            Vector4 wave = new Vector4(amplitude, state.WaveNumber, 2f * Mathf.PI / state.SafePeriod,
                flat ? 0f : Mathf.Clamp(state.Steepness, 0f, 0.85f));
            Vector4 motion = new Vector4(direction.x, direction.y, flat ? 0f : Mathf.Clamp01(state.Chop),
                flat ? 0f : Mathf.Clamp01(state.Foam));
            Apply(waterMaterial, state, wave, motion, seconds);
            Apply(contactMaterial, state, wave, motion, seconds);
            Vector3 absorption = Vector3.Max(Vector3.one * 0.001f, state.Absorption);
            waterMaterial.SetVector(AbsorptionId, new Vector4(absorption.x, absorption.y, absorption.z,
                Mathf.Clamp01(state.Turbidity)));
            waterMaterial.SetFloat(RoughnessId, Mathf.Clamp(state.Roughness, 0.02f, 0.4f));
            contactMaterial.SetVector(BreakingId, new Vector4(Mathf.Clamp01(state.BreakerCurl), Mathf.Clamp01(state.Spray), 0f, 0f));
            if (receivingSurface) ApplyClock(receivingSurface, wave, motion, seconds);
            bool showContacts = amplitude > 0.001f;
            if (contacts.activeSelf != showContacts) contacts.SetActive(showContacts);
        }

        private static void Apply(Material material, SeaState state, Vector4 wave, Vector4 motion, float seconds)
        {
            ApplyClock(material, wave, motion, seconds);
            material.SetColor(DeepId, state.DeepWater);
            material.SetColor(ShallowId, state.ShallowWater);
            material.SetTexture(RippleId, state.RippleNormal);
            material.SetTexture(FoamMaskId, state.FoamMask);
        }

        private static void ApplyClock(Material material, Vector4 wave, Vector4 motion, float seconds)
        {
            material.SetVector(WaveId, wave);
            material.SetVector(MotionId, motion);
            material.SetFloat(TimeId, seconds);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (root) root.SetActive(false);
            Release(root);
            Release(surfaceMesh);
            Release(contactsMesh);
            Release(waterMaterial);
            Release(contactMaterial);
        }

        private static void Release(UnityEngine.Object item)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(item);
            else UnityEngine.Object.DestroyImmediate(item);
        }

        private static GameObject AddMesh(Transform parent, string name, Mesh mesh, Material material)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return obj;
        }

        private static float[] Alongshore(Shoreline shore, float nearSpacing)
        {
            var samples = new List<float> { shore.StartZ };
            float z = shore.StartZ;
            while (z < shore.EndZ)
            {
                float step = z < 105f ? nearSpacing : z < 240f ? 2f : 6f;
                z = Mathf.Min(z + step, shore.EndZ);
                samples.Add(z);
            }
            return samples.ToArray();
        }

        private static Mesh MakeSurface(Shoreline shore, float[] along)
        {
            var offsets = new List<float> { -2350f };
            float d = offsets[0];
            while (d < 0f)
            {
                float step = d < -280f ? 35f : d < -100f ? 6f : d < -25f ? 1.4f : 0.48f;
                d = Mathf.Min(0f, d + step);
                offsets.Add(d);
            }

            var vertices = new List<Vector3>(along.Length * offsets.Count);
            var uv = new List<Vector2>(vertices.Capacity);
            var triangles = new List<int>((along.Length - 1) * (offsets.Count - 1) * 6);
            foreach (float z in along)
            {
                foreach (float distance in offsets)
                {
                    vertices.Add(new Vector3(shore.X(distance, z), shore.SeaLevel, z));
                    uv.Add(new Vector2(distance, z));
                }
            }
            AddGrid(triangles, 0, offsets.Count, along.Length);
            return CreateMesh("Sea surface", vertices, uv, null, triangles, 16f);
        }

        private static Mesh MakeContacts(Shoreline shore, float[] along)
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var parts = new List<Vector4>();
            var triangles = new List<int>();
            bool barrier = shore.Bank == BankType.Barrier;
            float sprayEnd = Mathf.Min(shore.EndZ, shore.StartZ + 205f);
            if (barrier)
                AddSpray(shore, sprayEnd, true, vertices, uv, parts, triangles);
            AddContactStrip(shore, along, 11, 0, vertices, uv, parts, triangles);
            if (barrier)
                AddContactStrip(shore, along, 13, 3, vertices, uv, parts, triangles);
            AddContactStrip(shore, along, 17, 1, vertices, uv, parts, triangles);
            if (barrier)
                AddImpactSheets(shore, sprayEnd, vertices, uv, parts, triangles);
            AddSpray(shore, sprayEnd, barrier ? false : null, vertices, uv, parts, triangles);

            return CreateMesh("Shore contact", vertices, uv, parts, triangles, Mathf.Max(28f, shore.ReceivingWidth * 2f));
        }

        private static void AddSpray(Shoreline shore, float end, bool? mistPass,
            List<Vector3> vertices, List<Vector2> uv, List<Vector4> parts, List<int> triangles)
        {
            var random = new System.Random(17273);
            int count = mistPass == false ? BarrierDropletCandidates : SprayQuads;
            float mode = mistPass == true ? 2.25f : 2f;
            for (int i = 0; i < count; i++)
            {
                float r = (float)random.NextDouble();
                float z = Mathf.Lerp(shore.StartZ, end, r);
                float seedA = (float)random.NextDouble();
                float seedB = (float)random.NextDouble();
                float seedC = (float)random.NextDouble();
                bool mist = seedC > 0.63f;
                if (mistPass.HasValue && mistPass.Value != mist) continue;
                int start = vertices.Count;
                for (int j = 0; j < 4; j++)
                {
                    vertices.Add(new Vector3(shore.X(0f, z), shore.SeaLevel, z));
                    uv.Add(new Vector2(j % 2, j / 2));
                    parts.Add(new Vector4(mode, seedA, seedB, seedC));
                }
                AddGrid(triangles, start, 2, 2);
            }
        }

        // Each sheet has its own vertices so a tear never stretches triangles across the open gap.
        private static void AddImpactSheets(Shoreline shore, float end, List<Vector3> vertices,
            List<Vector2> uv, List<Vector4> parts, List<int> triangles)
        {
            const int lengths = 12;
            const int widths = 7;
            var random = new System.Random(26339);
            float edge = shore.StartZ;
            while (edge < end)
            {
                float spacing = Mathf.Lerp(1.5f, 3.0f, (float)random.NextDouble());
                float centre = Mathf.Min(end, edge + spacing * Mathf.Lerp(0.37f, 0.63f, (float)random.NextDouble()));
                float radius = spacing * Mathf.Lerp(0.22f, 0.55f, (float)random.NextDouble());
                float seed = (float)random.NextDouble();
                var anchor = new Vector4(4f, shore.X(0f, centre), centre, seed);
                int start = vertices.Count;
                for (int row = 0; row < widths; row++)
                {
                    float across = row / (float)(widths - 1);
                    float z = Mathf.Clamp(centre + (2f * across - 1f) * radius, shore.StartZ, end);
                    var position = new Vector3(shore.X(0f, z), shore.SeaLevel, z);
                    for (int column = 0; column < lengths; column++)
                    {
                        vertices.Add(position);
                        uv.Add(new Vector2(column / (float)(lengths - 1), across));
                        parts.Add(anchor);
                    }
                }
                AddGrid(triangles, start, lengths, widths);
                edge += spacing;
            }
        }

        private static void AddContactStrip(Shoreline shore, float[] along, int columns, int mode,
            List<Vector3> vertices, List<Vector2> uv, List<Vector4> parts, List<int> triangles)
        {
            int start = vertices.Count;
            foreach (float z in along)
            {
                for (int i = 0; i < columns; i++)
                {
                    vertices.Add(new Vector3(shore.X(0f, z), shore.SeaLevel, z));
                    uv.Add(new Vector2(i / (float)(columns - 1), z));
                    parts.Add(new Vector4(mode, 0f, 0f, 0f));
                }
            }
            AddGrid(triangles, start, columns, along.Length);
        }

        private static void AddGrid(List<int> triangles, int start, int columns, int rows)
        {
            for (int row = 0; row < rows - 1; row++)
            for (int column = 0; column < columns - 1; column++)
            {
                int a = start + row * columns + column;
                int b = a + columns;
                triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
                triangles.Add(a + 1); triangles.Add(b); triangles.Add(b + 1);
            }
        }

        private static Mesh CreateMesh(string name, List<Vector3> vertices, List<Vector2> uv,
            List<Vector4> parts, List<int> triangles, float boundsPadding)
        {
            var mesh = new Mesh { name = name };
            if (vertices.Count > ushort.MaxValue) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            if (parts != null) mesh.SetUVs(1, parts);
            mesh.SetTriangles(triangles, 0);
            Bounds bounds = mesh.bounds;
            bounds.Expand(boundsPadding);
            mesh.bounds = bounds;
            return mesh;
        }
    }
}
