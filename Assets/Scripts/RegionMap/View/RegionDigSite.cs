using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 近景のチャンクの一部を、掘れる体積（<see cref="RegionDigVolume"/>）に差し替えて描く。1 か所の試作（VGS-025）。
    /// 掘っていない所は、元のチャンクの頂点の値と同じシェーダーで描くので、見た目は変わらない。
    /// 掘ると、触れた区画の形を別のスレッドで作り、絵と当たり判定を差し替える。
    /// 当たり判定は、新しい物の焼き込みが終わるまで古い物を残す（足元が抜けない）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RegionDigSite : MonoBehaviour
    {
        /// <summary>掘った 1 回分（待っていた分はまとめて 1 回）の時間。</summary>
        public struct Timing
        {
            public int Edits, Bricks, Triangles;
            /// <summary>別のスレッドで、削って形を作った時間（ms）。</summary>
            public double WorkerMs;
            /// <summary>描画のスレッドで、メッシュを差し替えた時間（ms）。</summary>
            public double UploadMs;
            /// <summary>描画のスレッドで、当たり判定を差し替えた時間（ms）。</summary>
            public double ColliderMs;
            /// <summary>掘ってから、絵が変わるまでと、当たり判定が変わるまで（ms）。</summary>
            public double SeenMs, SolidMs;
        }

        private sealed class Brick
        {
            public GameObject Root;
            public MeshFilter Filter;
            public MeshCollider Collider;
            public Mesh Mesh;
        }

        private sealed class Built
        {
            public int Index;
            public Vector3[] Positions, Normals;
            public Vector2[] Uv, Meadow;
            public Vector4[] Dig, Biome, Ground;
            public Color32[] Colors;
            public int[] Indices;
        }

        private sealed class Batch
        {
            public readonly List<int> Dirty = new List<int>();
            public Built[] Bricks;
            public byte[] Mask;
            public Timing Timing;
            public long Asked;
            public Mesh[] Meshes;
        }

        private const int MaskSize = 256;
        private static readonly int MaskId = Shader.PropertyToID("_RegionDigMask");
        private static readonly int MaskRectId = Shader.PropertyToID("_RegionDigMaskRect");

        public RegionDigVolume Volume { get; private set; }
        /// <summary>終わった掘りの時間。古い順。</summary>
        public readonly List<Timing> Timings = new List<Timing>();
        /// <summary>絵を差し替えた回数と、当たり判定を差し替えた回数（フレーム時間の測定で、差し替えたフレームを見分ける）。</summary>
        public int Shown { get; private set; }
        public int Solid => Timings.Count;
        public bool Busy => _work != null || _bake != null || _waiting.Count > 0;

        private RegionChunkView _chunk;
        private RegionChunkView.Vertex[] _nodes;
        private int _nodesPerSide;
        private float[] _soil;
        private Material _material;
        private Brick[] _bricks;
        private Texture2D _mask;
        private readonly List<RegionDigEdit> _waiting = new List<RegionDigEdit>();
        private long _askedAt;
        private Task<Batch> _work;
        private Batch _baking;
        private Task _bake;

        /// <param name="soilMeters">チャンクの北西の角からの位置（東・南、m）の土の厚さ（m）。</param>
        internal static RegionDigSite Create(RegionChunkView chunk, RegionDigVolumeSpec spec, Func<float, float, float> soilMeters)
        {
            var go = new GameObject("Dig site") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(chunk.Root.transform, false);
            var site = go.AddComponent<RegionDigSite>();
            site.Build(chunk, spec, soilMeters);
            return site;
        }

        /// <summary>掘る。形は次の描画までに別のスレッドで作り、できた所で差し替える。</summary>
        public void Dig(RegionDigEdit edit)
        {
            if (_waiting.Count == 0) _askedAt = Stopwatch.GetTimestamp();
            _waiting.Add(edit);
            StartWork();
        }

        /// <summary>待っている分を全部、この場で終わらせる（場面の用意と撮影）。</summary>
        public void Finish()
        {
            while (Busy)
            {
                _work?.Wait();
                _bake?.Wait();
                Step();
            }
        }

        private void Build(RegionChunkView chunk, RegionDigVolumeSpec spec, Func<float, float, float> soilMeters)
        {
            _chunk = chunk;
            RegionChunkData data = chunk.Data;
            float cell = data.CellMeters;
            Volume = new RegionDigVolume(spec, (x, z) => data.HeightAt(data.MinEastM + x, data.MinSouthM + z));

            // 周りと同じ色・生物群の値を、元の升目の点で先に読んでおく
            int fromX = Mathf.RoundToInt(spec.MinX / cell), fromZ = Mathf.RoundToInt(spec.MinZ / cell);
            _nodesPerSide = Mathf.RoundToInt(spec.SizeMeters / cell) + 1;
            _nodes = new RegionChunkView.Vertex[_nodesPerSide * _nodesPerSide];
            _soil = new float[_nodes.Length];
            for (int z = 0; z < _nodesPerSide; z++)
            for (int x = 0; x < _nodesPerSide; x++)
            {
                _nodes[x + z * _nodesPerSide] = RegionChunkView.ReadVertex(data, fromX + x + (fromZ + z) * data.Resolution);
                // 表面に岩が出ている所は、下にも土が無い（岩の地面の下に土の壁が出ない）
                float rock = 1f - _nodes[x + z * _nodesPerSide].Color.b / 255f;
                _soil[x + z * _nodesPerSide] = soilMeters((fromX + x) * cell, (fromZ + z) * cell) * (1f - Mathf.SmoothStep(0f, 1f, rock * 1.6f));
            }

            CutHole(chunk, spec);
            _material = new Material(chunk.Renderer.sharedMaterial) { name = "Dig site", hideFlags = HideFlags.DontSave };
            _material.EnableKeyword("REGION_DIG_SURFACE");
            _mask = new Texture2D(MaskSize, MaskSize, TextureFormat.R8, false, true)
                { name = "Dig mask", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };

            _bricks = new Brick[Volume.BrickCount];
            var batch = new Batch();
            for (int i = 0; i < _bricks.Length; i++) batch.Dirty.Add(i);
            BuildBatch(batch);
            Show(batch);
            BakeAll(batch);
            Solidify(batch);
            Physics.SyncTransforms();
        }

        /// <summary>元のチャンクの、差し替える範囲の三角形を抜く。</summary>
        private static void CutHole(RegionChunkView chunk, RegionDigVolumeSpec spec)
        {
            Mesh mesh = chunk.SurfaceMesh;
            Vector3[] p = mesh.vertices;
            int[] all = mesh.triangles;
            var kept = new List<int>(all.Length);
            const float slack = 0.01f;
            float x0 = spec.MinX - slack, x1 = spec.MinX + spec.SizeMeters + slack;
            float z0 = spec.MinZ - slack, z1 = spec.MinZ + spec.SizeMeters + slack;
            bool Inside(Vector3 v) => v.x > x0 && v.x < x1 && -v.z > z0 && -v.z < z1;
            for (int t = 0; t < all.Length; t += 3)
            {
                if (Inside(p[all[t]]) && Inside(p[all[t + 1]]) && Inside(p[all[t + 2]])) continue;
                kept.Add(all[t]);
                kept.Add(all[t + 1]);
                kept.Add(all[t + 2]);
            }
            mesh.SetTriangles(kept, 0, true);
            if (!chunk.Collider) return;
            chunk.Collider.sharedMesh = null;
            chunk.Collider.sharedMesh = mesh;
        }

        private void Update() => Step();

        private void Step()
        {
            if (_work != null && _work.IsCompleted)
            {
                Task<Batch> done = _work;
                _work = null;
                Batch batch = done.GetAwaiter().GetResult();
                if (batch.Bricks != null)
                {
                    long from = Stopwatch.GetTimestamp();
                    Show(batch);
                    Shown++;
                    batch.Timing.UploadMs = Ms(from);
                    batch.Timing.SeenMs = Ms(batch.Asked);
                    _baking = batch;
                    _bake = StartBake(batch);
                }
            }
            if (_bake != null && _bake.IsCompleted)
            {
                _bake.GetAwaiter().GetResult();
                _bake = null;
                Batch batch = _baking;
                _baking = null;
                long from = Stopwatch.GetTimestamp();
                Solidify(batch);
                batch.Timing.ColliderMs = Ms(from);
                batch.Timing.SolidMs = Ms(batch.Asked);
                Timings.Add(batch.Timing);
            }
            StartWork();
        }

        private void StartWork()
        {
            // 前の分の当たり判定ができるまで次を始めない（絵と当たり判定が 2 回分ずれない）
            if (_work != null || _bake != null || _waiting.Count == 0) return;
            RegionDigEdit[] edits = _waiting.ToArray();
            _waiting.Clear();
            var batch = new Batch { Asked = _askedAt };
            _work = Task.Run(() =>
            {
                long from = Stopwatch.GetTimestamp();
                foreach (RegionDigEdit edit in edits) Volume.Apply(edit, batch.Dirty);
                if (batch.Dirty.Count == 0) return batch;
                BuildBatch(batch);
                batch.Timing.Edits = edits.Length;
                batch.Timing.WorkerMs = Ms(from);
                return batch;
            });
        }

        private void BuildBatch(Batch batch)
        {
            var built = new Built[batch.Dirty.Count];
            Parallel.For(0, built.Length, i => built[i] = Pack(batch.Dirty[i], Volume.BuildBrick(batch.Dirty[i])));
            batch.Bricks = built;
            batch.Timing.Bricks = built.Length;
            foreach (Built brick in built)
                if (brick.Indices != null) batch.Timing.Triangles += brick.Indices.Length / 3;

            var mask = new byte[MaskSize * MaskSize];
            float step = Volume.Spec.SizeMeters / MaskSize;
            Parallel.For(0, MaskSize, z =>
            {
                for (int x = 0; x < MaskSize; x++)
                {
                    float left = Volume.GroundLeft(Volume.Spec.MinX + (x + 0.5f) * step, Volume.Spec.MinZ + (z + 0.5f) * step);
                    mask[x + z * MaskSize] = (byte)(Mathf.Clamp01(0.5f + 0.5f * left) * 255f);
                }
            });
            batch.Mask = mask;
        }

        private Built Pack(int index, RegionDigBrick brick)
        {
            var built = new Built { Index = index };
            if (brick == null) return built;
            int count = brick.VertexCount;
            built.Positions = new Vector3[count];
            built.Normals = new Vector3[count];
            built.Uv = new Vector2[count];
            built.Meadow = new Vector2[count];
            built.Dig = new Vector4[count];
            built.Biome = new Vector4[count];
            built.Ground = new Vector4[count];
            built.Colors = new Color32[count];
            // 位置の Z は南が正から北が正へ反転するので、三角形の回り順も入れ替える（そのままだと裏向きになり、絵も当たり判定も抜ける）
            built.Indices = new int[brick.Indices.Length];
            for (int t = 0; t < built.Indices.Length; t += 3)
            {
                built.Indices[t] = brick.Indices[t];
                built.Indices[t + 1] = brick.Indices[t + 2];
                built.Indices[t + 2] = brick.Indices[t + 1];
            }
            float cell = _chunk.Data.CellMeters, size = _chunk.Data.SizeMeters;
            for (int v = 0; v < count; v++)
            {
                float x = brick.Positions[v * 3], y = brick.Positions[v * 3 + 1], z = brick.Positions[v * 3 + 2];
                float fx = Mathf.Clamp((x - Volume.Spec.MinX) / cell, 0f, _nodesPerSide - 1.001f);
                float fz = Mathf.Clamp((z - Volume.Spec.MinZ) / cell, 0f, _nodesPerSide - 1.001f);
                int ix = (int)fx, iz = (int)fz, at = ix + iz * _nodesPerSide;
                fx -= ix;
                fz -= iz;
                RegionChunkView.Vertex ground = RegionChunkView.Vertex.Lerp(
                    RegionChunkView.Vertex.Lerp(_nodes[at], _nodes[at + 1], fx),
                    RegionChunkView.Vertex.Lerp(_nodes[at + _nodesPerSide], _nodes[at + _nodesPerSide + 1], fx), fz);
                float soil = Mathf.Lerp(Mathf.Lerp(_soil[at], _soil[at + 1], fx),
                    Mathf.Lerp(_soil[at + _nodesPerSide], _soil[at + _nodesPerSide + 1], fx), fz);
                var own = new Vector3(brick.Normals[v * 3], brick.Normals[v * 3 + 1], -brick.Normals[v * 3 + 2]);
                built.Positions[v] = new Vector3(x, y, -z);
                // 草の側は周りのチャンクと同じ法線と明るさで描く。両方を渡し、縁の線での切り替えは画素ごとにシェーダーで行う
                built.Normals[v] = own;
                Vector3 up = ground.Normal.normalized;
                built.Ground[v] = new Vector4(up.x, up.y, up.z, Mathf.Clamp01(brick.Sky[v]));
                built.Uv[v] = new Vector2(x / size, 1f - z / size);
                built.Meadow[v] = new Vector2(ground.Meadow, 0f);
                built.Biome[v] = ground.Biome;
                built.Dig[v] = new Vector4(brick.Cut[v], brick.Depth[v], soil, 0f);
                built.Colors[v] = ground.Color;
            }
            return built;
        }

        private void Show(Batch batch)
        {
            batch.Meshes = new Mesh[batch.Bricks.Length];
            for (int i = 0; i < batch.Bricks.Length; i++)
            {
                Built built = batch.Bricks[i];
                Brick brick = _bricks[built.Index];
                if (built.Indices == null)
                {
                    if (brick != null) brick.Filter.sharedMesh = null;
                    continue;
                }
                if (brick == null)
                {
                    var go = new GameObject("Brick " + built.Index) { hideFlags = HideFlags.DontSave };
                    go.transform.SetParent(transform, false);
                    brick = _bricks[built.Index] = new Brick { Root = go, Filter = go.AddComponent<MeshFilter>(), Collider = go.AddComponent<MeshCollider>() };
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = _material;
                    renderer.shadowCastingMode = ShadowCastingMode.On;
                    renderer.receiveShadows = true;
                }
                var mesh = new Mesh { name = "Dig brick", hideFlags = HideFlags.DontSave };
                if (built.Positions.Length > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(built.Positions);
                mesh.SetNormals(built.Normals);
                mesh.SetColors(built.Colors);
                mesh.SetUVs(0, built.Uv);
                mesh.SetUVs(1, built.Dig);
                mesh.SetUVs(2, built.Biome);
                mesh.SetUVs(3, built.Meadow);
                mesh.SetUVs(4, built.Ground);
                mesh.SetTriangles(built.Indices, 0, true);
                brick.Filter.sharedMesh = mesh;
                batch.Meshes[i] = mesh;
            }
            _mask.SetPixelData(batch.Mask, 0);
            _mask.Apply(false, false);
            Vector3 corner = transform.TransformPoint(new Vector3(Volume.Spec.MinX, 0f, -Volume.Spec.MinZ));
            Shader.SetGlobalTexture(MaskId, _mask);
            Shader.SetGlobalVector(MaskRectId, new Vector4(corner.x, corner.z, 1f / Volume.Spec.SizeMeters, 1f));
        }

        private static EntityId[] Ids(Batch batch)
        {
            var ids = new List<EntityId>(batch.Meshes.Length);
            foreach (Mesh mesh in batch.Meshes)
                if (mesh) ids.Add(mesh.GetEntityId());
            return ids.ToArray();
        }

        private static Task StartBake(Batch batch)
        {
            EntityId[] ids = Ids(batch);
            return Task.Run(() => Parallel.For(0, ids.Length, i => Physics.BakeMesh(ids[i], false)));
        }

        private static void BakeAll(Batch batch)
        {
            foreach (EntityId id in Ids(batch)) Physics.BakeMesh(id, false);
        }

        private void Solidify(Batch batch)
        {
            for (int i = 0; i < batch.Bricks.Length; i++)
            {
                Brick brick = _bricks[batch.Bricks[i].Index];
                if (brick == null) continue;
                Mesh old = brick.Mesh;
                brick.Mesh = batch.Meshes[i];
                brick.Collider.sharedMesh = brick.Mesh;
                if (old) Release(old);
            }
        }

        private void OnDestroy()
        {
            try
            {
                _work?.Wait();
                _bake?.Wait();
            }
            catch (AggregateException error)
            {
                UnityEngine.Debug.LogException(error);
            }
            Shader.SetGlobalVector(MaskRectId, Vector4.zero);
            if (_bricks != null)
                foreach (Brick brick in _bricks)
                {
                    if (brick == null) continue;
                    if (brick.Filter && brick.Filter.sharedMesh && brick.Filter.sharedMesh != brick.Mesh) Release(brick.Filter.sharedMesh);
                    if (brick.Mesh) Release(brick.Mesh);
                }
            if (_material) Release(_material);
            if (_mask) Release(_mask);
        }

        private static double Ms(long from) => (Stopwatch.GetTimestamp() - from) * 1000.0 / Stopwatch.Frequency;

        private static void Release(UnityEngine.Object target)
        {
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }
}
