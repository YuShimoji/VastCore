using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Vastcore.RegionMap
{
    /// <summary>Draws the streamed sandstone split-cleft deposits for the ground camera.</summary>
    internal sealed class RegionFracturedRocks : MonoBehaviour
    {
        internal const float ImpostorPixels = 14.4f;
        private const int BatchSize = 500;
        private static readonly ProfilerMarker DrawMarker = new ProfilerMarker("VastCore.Region.FracturedRocks");
        private static readonly int[] BoxTriangles =
        {
            0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6,
            0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3,
            0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5
        };

        private readonly struct Rock
        {
            internal readonly Vector3 Center;
            internal readonly float Width, Radius;
            internal readonly Matrix4x4 Geometry, Billboard;

            internal Rock(RegionFracturedRockPlacement placement, Bounds bounds)
            {
                float extent = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                float scale = placement.Width / extent;
                Center = new Vector3(placement.East,
                    placement.Height + bounds.extents.y * scale - placement.Width * .10f, -placement.South);
                Width = placement.Width;
                Radius = bounds.extents.magnitude * scale * 1.08f;
                Quaternion yaw = Quaternion.Euler(0f, placement.Yaw, 0f);
                Geometry = Matrix4x4.TRS(Center - yaw * (bounds.center * scale), yaw, Vector3.one * scale);
                Billboard = Matrix4x4.TRS(Center, yaw, Vector3.one * Radius);
            }
        }

        private sealed class Batch
        {
            internal Rock[] Rocks;
            internal MeshCollider Obstacle;
            internal Mesh Collision;
        }

        private readonly Dictionary<RegionChunkView, Batch> _batches = new Dictionary<RegionChunkView, Batch>();
        private readonly List<Matrix4x4> _meshes = new List<Matrix4x4>(512);
        private readonly List<Matrix4x4> _cards = new List<Matrix4x4>(512);
        private readonly Plane[] _frustum = new Plane[6];
        private Camera _camera;
        private Func<bool> _onGround;
        private RegionFracturedRockAsset _asset;
        private bool _assetLoaded, _canRenderImpostor;

        internal static RegionFracturedRocks Bind(Transform parent, Camera camera, Func<bool> onGround)
        {
            var renderer = parent.gameObject.AddComponent<RegionFracturedRocks>();
            renderer._camera = camera;
            renderer._onGround = onGround;
            return renderer;
        }

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += Prepare;
        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= Prepare;
        private void OnDestroy() => Clear();

        internal void Attach(RegionChunkView chunk, RegionWorldCoordinates coords)
        {
            var placements = chunk.FracturedRocks;
            if (placements.Length == 0) return;
            if (!_assetLoaded)
            {
                _asset = Resources.Load<RegionFracturedRockAsset>(RegionFracturedRockAsset.Resource);
                _assetLoaded = true;
                _canRenderImpostor = _asset && _asset.Quad && _asset.Impostor && _asset.Impostor.shader.isSupported &&
                    SystemInfo.supports2DArrayTextures && SystemInfo.SupportsTextureFormat(TextureFormat.BC7);
            }
            if (!_asset || !_asset.Lod1 || !_asset.Rock) return;

            var rocks = new List<Rock>(placements.Length);
            Bounds bounds = _asset.Lod1.bounds;
            foreach (var placement in placements)
                if (coords.ContainsWorld(chunk.Data.MinEastM + placement.East, chunk.Data.MinSouthM + placement.South))
                    rocks.Add(new Rock(placement, bounds));
            if (rocks.Count == 0) return;

            var holder = new GameObject("Fractured rock colliders");
            holder.transform.SetParent(chunk.Root.transform, false);
            var obstacle = holder.AddComponent<MeshCollider>();
            Mesh collision = BuildCollision(rocks, bounds);
            obstacle.sharedMesh = collision;
            _batches.Add(chunk, new Batch { Rocks = rocks.ToArray(), Obstacle = obstacle, Collision = collision });
        }

        internal void Detach(RegionChunkView chunk)
        {
            if (!_batches.TryGetValue(chunk, out Batch batch)) return;
            Release(batch);
            _batches.Remove(chunk);
        }

        internal void Clear()
        {
            foreach (var batch in _batches.Values) Release(batch);
            _batches.Clear();
        }

        private static void Release(Batch batch)
        {
            if (batch.Obstacle)
            {
                batch.Obstacle.enabled = false;
                Destroy(batch.Obstacle.gameObject);
            }
            Destroy(batch.Collision);
        }

        private static Mesh BuildCollision(List<Rock> rocks, Bounds bounds)
        {
            var vertices = new Vector3[rocks.Count * 8];
            var indices = new int[rocks.Count * BoxTriangles.Length];
            Vector3 extents = bounds.extents * .78f;
            for (int r = 0; r < rocks.Count; r++)
            {
                int first = r * 8;
                Matrix4x4 pose = rocks[r].Geometry;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = bounds.center + new Vector3((i & 1) == 0 ? -extents.x : extents.x,
                        (i & 2) == 0 ? -extents.y : extents.y, (i & 4) == 0 ? -extents.z : extents.z);
                    vertices[first + i] = pose.MultiplyPoint3x4(corner);
                }
                for (int i = 0; i < BoxTriangles.Length; i++)
                    indices[r * BoxTriangles.Length + i] = first + BoxTriangles[i];
            }
            var mesh = new Mesh { name = "Fractured rock collision" };
            mesh.SetVertices(vertices);
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            return mesh;
        }

        internal static bool UseImpostor(float width, float focalPixels, float depth, float radius, float shadowDistance)
            => depth > shadowDistance + radius && width * focalPixels < ImpostorPixels * depth;

        private void Prepare(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera || _batches.Count == 0) return;
            using var scope = DrawMarker.Auto();
            _meshes.Clear();
            _cards.Clear();
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float shadowDistance = pipeline != null ? Mathf.Min(pipeline.shadowDistance, camera.farClipPlane) : 0f;
            bool instanced = SystemInfo.supportsInstancing;
            bool canUseCards = _canRenderImpostor && instanced && pipeline != null && _onGround() && !camera.orthographic;
            Transform eye = camera.transform;
            Vector3 position = eye.position, forward = eye.forward;
            float focalPixels = Mathf.Abs(camera.projectionMatrix.m11) * camera.pixelHeight * .5f;
            GeometryUtility.CalculateFrustumPlanes(camera, _frustum);

            foreach (var pair in _batches)
            {
                Vector3 chunkOrigin = pair.Key.Root.transform.position;
                foreach (var rock in pair.Value.Rocks)
                {
                    Vector3 center = chunkOrigin + rock.Center;
                    Vector3 offset = center - position;
                    float depth = Vector3.Dot(offset, forward);
                    float casterReach = shadowDistance + rock.Radius;
                    // Keep off-screen meshes that can still cast into the camera's view.
                    if (offset.sqrMagnitude > casterReach * casterReach &&
                        !GeometryUtility.TestPlanesAABB(_frustum, new Bounds(center, Vector3.one * (2f * rock.Radius)))) continue;
                    if (canUseCards && UseImpostor(rock.Width, focalPixels, depth, rock.Radius, shadowDistance))
                        _cards.Add(Translated(rock.Billboard, chunkOrigin));
                    else
                        _meshes.Add(Translated(rock.Geometry, chunkOrigin));
                }
            }

            Draw(camera, _asset.Lod1, _asset.Rock, _meshes, ShadowCastingMode.On, instanced);
            if (_cards.Count != 0) Draw(camera, _asset.Quad, _asset.Impostor, _cards, ShadowCastingMode.Off, instanced);
        }

        private static Matrix4x4 Translated(Matrix4x4 matrix, Vector3 origin)
        {
            matrix.m03 += origin.x;
            matrix.m13 += origin.y;
            matrix.m23 += origin.z;
            return matrix;
        }

        private static void Draw(Camera camera, Mesh mesh, Material material, List<Matrix4x4> matrices,
            ShadowCastingMode shadows, bool instanced)
        {
            var settings = new RenderParams(material)
            {
                camera = camera,
                shadowCastingMode = shadows,
                receiveShadows = shadows == ShadowCastingMode.On,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off
            };

            if (instanced)
            {
                for (int start = 0; start < matrices.Count; start += BatchSize)
                    Graphics.RenderMeshInstanced(settings, mesh, 0, matrices, Math.Min(BatchSize, matrices.Count - start), start);
            }
            else
            {
                foreach (Matrix4x4 matrix in matrices)
                    Graphics.RenderMesh(settings, mesh, 0, matrix);
            }
        }
    }
}
