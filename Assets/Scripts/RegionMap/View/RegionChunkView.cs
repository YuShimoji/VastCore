using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Jobs;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>Instantiates streamed terrain, and joins the borders of its different mesh resolutions.</summary>
    public sealed class RegionChunkView
    {
        private static readonly ProfilerMarker CoverageMarker = new ProfilerMarker(ProfilerCategory.Scripts, "VastCore.Region.UpdateLod");
        internal struct Vertex
        {
            public Vector3 Position, Normal;
            public Color32 Color;
            public Vector2 Uv;
            public Vector4 Biome;
            public float Meadow;

            public static Vertex Lerp(Vertex a, Vertex b, float t)
            {
                return new Vertex
                {
                    Position = Vector3.LerpUnclamped(a.Position, b.Position, t),
                    Normal = Vector3.LerpUnclamped(a.Normal, b.Normal, t),
                    Color = Color32.LerpUnclamped(a.Color, b.Color, t),
                    Uv = Vector2.LerpUnclamped(a.Uv, b.Uv, t),
                    Biome = Vector4.LerpUnclamped(a.Biome, b.Biome, t),
                    Meadow = Mathf.LerpUnclamped(a.Meadow, b.Meadow, t),
                };
            }
        }

        internal sealed class PreparedChunk
        {
            public RegionChunkData Data;
            public IReadOnlyList<RegionPropInstance> GroundProps;
            public Vertex[] Vertices;
            public MeshChannels Channels;
            public byte[] Albedo;
            public RegionFracturedRockPlacement[] FracturedRocks;
            /// <summary>生態プロファイルの散布（ワーカーで作る。プロファイルが無い・バイオーム外なら null）。</summary>
            public RegionEcologyInstance[] Ecology;
            public string EcologyProfileId;
            public TownParts Town;
            public TownParts[] TownCells;
            /// <summary>湖と川の水面（ワーカーで作る。水の無いチャンク、または水面を描かない時は null）。</summary>
            public RegionWaterMesh Water;
            /// <summary>近景の街路（ワーカーで詰める。街路の無いチャンクは null）。</summary>
            public RegionStreetView.Parts Streets;
        }

        /// <summary>街：建物の箱（地図の屋根と同じ所）と、地図の樹冠の所の木（林と同じ共通部品）。ワーカーで詰める。</summary>
        internal sealed class TownParts
        {
            public List<RegionTownTrees.Tile> Trees;
            public List<RegionHouses.Placement> Houses;
            public List<RegionMidrise.Placement> Midrises;
            public List<RegionParkedCars.Placement> ParkedCars;
            public Vector3[] Positions, Normals;
            public Color32[] Colors;
            public Vector2[] Uv;
            public Vector4[] Surface;
            public int[] Indices;
            public double MinEastM, MinSouthM;
            public float SizeMeters;
        }

        internal sealed class MeshChannels
        {
            private readonly Vector3[] _positions, _normals;
            private readonly Vector2[] _uv, _meadow;
            private readonly Vector4[] _biome;
            private readonly Color32[] _colors;

            public MeshChannels(IList<Vertex> vertices)
            {
                int count = vertices.Count;
                _positions = new Vector3[count];
                _normals = new Vector3[count];
                _uv = new Vector2[count];
                _meadow = new Vector2[count];
                _biome = new Vector4[count];
                _colors = new Color32[count];
                for (int i = 0; i < count; i++)
                {
                    Vertex vertex = vertices[i];
                    _positions[i] = vertex.Position;
                    _normals[i] = vertex.Normal;
                    _uv[i] = vertex.Uv;
                    _biome[i] = vertex.Biome;
                    _meadow[i] = new Vector2(vertex.Meadow, 0f);
                    _colors[i] = vertex.Color;
                }
            }

            public void Apply(Mesh mesh)
            {
                // A smaller frontier can drop vertices referenced by the previous triangles.
                if (mesh.vertexCount > _positions.Length) mesh.Clear();
                mesh.SetVertices(_positions);
                mesh.SetNormals(_normals);
                mesh.SetUVs(0, _uv);
                mesh.SetUVs(2, _biome);
                mesh.SetUVs(3, _meadow);
                mesh.SetColors(_colors);
            }
        }

        private struct BakeCollider : IJob
        {
            public EntityId Mesh;
            public void Execute() => Physics.BakeMesh(Mesh, false);
        }

        public readonly RegionChunkData Data;
        public readonly GameObject Root;
        public readonly MeshFilter Filter;
        public readonly MeshRenderer Renderer;
        public MeshCollider Collider { get; private set; }

        internal readonly RegionFracturedRockPlacement[] FracturedRocks;
        internal readonly RegionEcologyInstance[] Ecology;
        internal readonly string EcologyProfileId;

        private readonly Mesh _mesh;
        /// <summary>描いている地形のメッシュ（探索の通し試験で輪の境の段差を数える）。</summary>
        internal Mesh SurfaceMesh { get { return _mesh; } }
        private readonly Texture2D _albedo;
        private readonly Texture2D _fields;
        private readonly Material _material;
        private readonly Vertex[] _sourceVertices;
        private JobHandle? _colliderBake;

        private readonly List<Mesh> _townMeshes = new List<Mesh>();
        private Mesh _streetMesh;
        private Mesh _localRockMesh;
        private Material _localRockMaterial;
        // 中景の区画ごとの建物。近景のチャンクがその区画を覆う間は隠す
        private readonly List<(GameObject Go, double CenterEast, double CenterSouth)> _townCells =
            new List<(GameObject, double, double)>();
        // 遠い輪の水面は 1 つ細かい輪のチャンクの区画ごと。細かい輪が来た区画は隠す（透ける水が重なって暗くならない）
        private readonly List<Mesh> _waterMeshes = new List<Mesh>();
        private readonly List<(GameObject Go, double CenterEast, double CenterSouth)> _waterCells =
            new List<(GameObject, double, double)>();
        private static Material s_townSolid;

        private readonly CoverageWork _coverage;
        private Task _coverageTask;
        private bool _coverageDirty;
        private bool _surfaceChanged;

        private RegionChunkView(PreparedChunk prepared, GameObject root, MeshFilter filter,
            MeshRenderer renderer, Mesh mesh, Texture2D albedo, Material material)
        {
            Data = prepared.Data;
            Root = root;
            Filter = filter;
            Renderer = renderer;
            _mesh = mesh;
            _albedo = albedo;
            if (Data.TerrainData.Fields is RegionFieldGrid fields)
            {
                int n=Data.Resolution;
                var weights=new Color32[n*n];
                for(int i=0;i<weights.Length;i++)
                {
                    var c=fields.Cells[i];
                    byte Mask(int k) => (byte)(c.Crop==k ? 255 : 0);
                    weights[i]=new Color32(Mask(1),Mask(2),Mask(3),(byte)(255*c.Track));
                }
                _fields=new Texture2D(n,n,TextureFormat.RGBA32,false,true)
                    { name="Cultivation",wrapMode=TextureWrapMode.Clamp };
                _fields.SetPixels32(weights);
                _fields.Apply(false,true);
                material.SetTexture("_FieldWeights",_fields);
                material.SetVector("_FieldWindow",new Vector4((float)Data.MinEastM,(float)Data.MinSouthM,
                    Data.SizeMeters,n));
            }
            _material = material;
            if (RegionChunkBuilder.MonochromeComparison)
            {
                FracturedRocks = Array.Empty<RegionFracturedRockPlacement>();
                Ecology = null;
                EcologyProfileId = null;
            }
            else
            {
                FracturedRocks = prepared.FracturedRocks;
                Ecology = prepared.Ecology;
                EcologyProfileId = prepared.EcologyProfileId;
            }
            if (Data.Id.Ring != RegionChunkRing.Near && (Data.Spec == null || !Data.Spec.HasCollider))
            {
                _sourceVertices = prepared.Vertices;
                _coverage = new CoverageWork(Data, _sourceVertices);
            }
        }

        /// <summary>
        /// Pack managed mesh and texture buffers before reaching Unity's main thread.
        /// waterCellMeters: 0 draws the chunk's water as one piece, a positive value splits it by the next finer ring's
        /// chunk size, and a negative value draws no water (environment packages bring their own).
        /// </summary>
        internal static PreparedChunk Prepare(RegionChunkData data, float waterCellMeters = -1f)
        {
            var vertices = new Vertex[data.MeshPart.VertexCount];
            for (int v = 0; v < vertices.Length; v++)
                vertices[v] = ReadVertex(data, v);
            return new PreparedChunk
            {
                Data = data,
                Vertices = vertices,
                Channels = new MeshChannels(vertices),
                FracturedRocks = RegionFracturedRockPlacement.Build(data),
                Albedo = data.AlbedoPixels != null && data.AlbedoSize > 0
                    ? RegionMapTexture.FlipRows(data.AlbedoPixels, data.AlbedoSize)
                    : null,
                Town = PrepareTown(data, data.Town, true),
                TownCells = data.TownCells != null ? Array.ConvertAll(data.TownCells, cell => PrepareTown(data, cell, false)) : null,
                Water = waterCellMeters >= 0f ? RegionWaterMesh.Build(data, waterCellMeters) : null,
                Streets = RegionStreetView.Prepare(data.Streets),
            };
        }

        private static TownParts PrepareTown(RegionChunkData chunk, RegionTownMesh town, bool near)
        {
            if (town == null) return null;
            int count = town.VertexCount;
            var parts = new TownParts
            {
                // 建物と同じく、チャンクの左上を原点にする（中景の区画もチャンクの子として置く）
                Trees = RegionTownTrees.Build(town.Trees, chunk.MinEastM, chunk.MinSouthM, near),
                Houses = RegionHouses.Build(town.Houses, chunk.MinEastM, chunk.MinSouthM),
                Midrises = RegionMidrise.Build(town.Midrises, chunk.MinEastM, chunk.MinSouthM),
                ParkedCars = RegionParkedCars.Build(town.ParkedCars, chunk),
                Positions = new Vector3[count],
                Normals = new Vector3[count],
                Colors = new Color32[count],
                Uv = new Vector2[count],
                Surface = new Vector4[count],
                Indices = town.Indices,
                MinEastM = town.MinEastM,
                MinSouthM = town.MinSouthM,
                SizeMeters = town.SizeMeters,
            };
            // チャンクの左上からの東・高さ・南を、Unity の座標（南を -Z）へ
            for (int v = 0; v < count; v++)
            {
                parts.Positions[v] = new Vector3(town.Positions[v * 3], town.Positions[v * 3 + 1], -town.Positions[v * 3 + 2]);
                parts.Normals[v] = new Vector3(town.Normals[v * 3], town.Normals[v * 3 + 1], -town.Normals[v * 3 + 2]);
                parts.Colors[v] = new Color32(town.Colors[v * 4], town.Colors[v * 4 + 1], town.Colors[v * 4 + 2], 255);
                parts.Uv[v] = new Vector2(town.Uv[v * 2], town.Uv[v * 2 + 1]);
                parts.Surface[v] = new Vector4(town.Surface[v * 4], town.Surface[v * 4 + 1], town.Surface[v * 4 + 2], town.Surface[v * 4 + 3]);
            }

            return parts;
        }

        public static RegionChunkView Create(Transform parent, RegionChunkData data, RegionWorldCoordinates coords)
            => Create(parent, Prepare(data), coords);

        internal static RegionChunkView Create(Transform parent, PreparedChunk prepared, RegionWorldCoordinates coords)
        {
            RegionChunkData data = prepared.Data;
            var go = new GameObject("Chunk " + data.Id);
            go.transform.SetParent(parent, false);
            coords.WorldToLocal(data.MinEastM, 0f, data.MinSouthM, out float lx, out float ly, out float lz);
            go.transform.localPosition = new Vector3(lx, ly, lz);

            Mesh mesh = CreateMesh(data, prepared.Channels);
            Texture2D albedo;
            if (prepared.Albedo != null)
            {
                albedo = new Texture2D(data.AlbedoSize, data.AlbedoSize, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                albedo.LoadRawTextureData(prepared.Albedo);
                albedo.Apply(false, true);
            }
            else
            {
                albedo = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                var c = new Color32(180, 175, 165, 255);
                albedo.SetPixels32(new[] { c, c, c, c });
                albedo.Apply(false, true);
            }
            albedo.name = "Chunk Albedo " + data.Id;
            albedo.hideFlags = HideFlags.DontSave;

            Shader shader = Resources.Load<Shader>(RegionTerrainView.ShaderResource);
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            var material = new Material(shader) { name = "Chunk Mat " + data.Id, hideFlags = HideFlags.DontSave };
            material.SetTexture("_BaseMap", albedo);
            RegionBiomeSurfaceProfile profile = data.BiomeSurface ?? RegionBiomeSurface.ProfileFor(data.PrimaryBiome);
            material.SetColor("_RockColor", new Color(profile.CliffR, profile.CliffG, profile.CliffB, 1f));
            material.SetFloat("_BandAmount", RegionLookScene.BandAmount);
            if (data.TerrainData?.UsesVertexRock == true)
                material.SetFloat("_SurfaceStateExposure", 1f);
            material.EnableKeyword("REGION_BIOME_SURFACE");
            // 地表の写真の質感は全部のチャンクが同じ組・同じ値で貼り、頂点の重みで混ぜる（チャンクの辺で質感を切り替えない。
            // 品質の盤 terrain.surface.layer_jump、DS-017 課題1）
            // 草原の地面の絵も同じ：全部のチャンクに渡し、頂点の草原の割合（TEXCOORD3）で混ぜる
            if (RegionBiomeSurface.ChunkBindsSurface(data))
            {
                RegionSurfaceMaterials.BindBiomeSurfaces(material, RegionBiomeSurface.BlendSurfaceProfile());
                RegionGrasslandCover.BindGround(material, data.MinEastM, data.MinSouthM);
            }

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            if (RegionChunkBuilder.MonochromeComparison)
            {
                Shader monoShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (monoShader != null)
                {
                    Release(material);
                    material = new Material(monoShader) { name = "Chunk Mono " + data.Id, hideFlags = HideFlags.DontSave };
                    material.SetColor("_BaseColor", new Color(0.72f, 0.72f, 0.72f, 1f));
                    material.SetFloat("_Smoothness", 0.08f);
                }
            }
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = data.Id.Ring == RegionChunkRing.Near
                ? ShadowCastingMode.On
                : ShadowCastingMode.Off;
            renderer.receiveShadows = true;

            var view = new RegionChunkView(prepared, go, filter, renderer, mesh, albedo, material);
            if (!RegionChunkBuilder.MonochromeComparison)
            {
                if (prepared.Town != null) view.AttachTown(prepared.Town, true);
                if (prepared.TownCells != null)
                    foreach (TownParts cell in prepared.TownCells) view.AttachTown(cell, false);
                if (prepared.Water != null) view.AttachWater(prepared.Water);
                if (prepared.Streets != null) view._streetMesh = RegionStreetView.Attach(go.transform, prepared.Streets, data.Id.ToString());
            }
            if (data.LocalRockMesh != null && data.LocalRockMesh.TriangleCount > 0)
                view.AttachLocalRockMesh(data.LocalRockMesh, profile);
            if (data.Spec != null && data.Spec.HasCollider)
            {
                JobHandle bake = new BakeCollider { Mesh = mesh.GetEntityId() }.Schedule();
                // 車と足は路面の上に乗る（地形は車道の下 8 cm に下げてある）
                if (view._streetMesh != null)
                    bake = JobHandle.CombineDependencies(bake, new BakeCollider { Mesh = view._streetMesh.GetEntityId() }.Schedule());
                if (view._localRockMesh != null)
                    bake = JobHandle.CombineDependencies(bake, new BakeCollider { Mesh = view._localRockMesh.GetEntityId() }.Schedule());
                view._colliderBake = bake;
            }
            return view;
        }

        private void AttachLocalRockMesh(RegionLocalRockMeshData rockData, RegionBiomeSurfaceProfile profile)
        {
            int vc = rockData.VertexCount;
            var verts = new Vector3[vc];
            var norms = new Vector3[vc];
            var uvs = new Vector2[vc];
            var cols = new Color32[vc];
            bool mono = RegionChunkBuilder.MonochromeComparison;
            for (int i = 0; i < vc; i++)
            {
                verts[i] = new Vector3(rockData.Positions[i * 3], rockData.Positions[i * 3 + 1], -rockData.Positions[i * 3 + 2]);
                norms[i] = new Vector3(rockData.Normals[i * 3], rockData.Normals[i * 3 + 1], -rockData.Normals[i * 3 + 2]);
                uvs[i] = new Vector2(rockData.Uv[i * 2], rockData.Uv[i * 2 + 1]);
                byte c = (byte)Mathf.Clamp(Mathf.RoundToInt((mono ? 0.62f : (0.55f + 0.35f * rockData.Tint[i])) * 255f), 0, 255);
                cols[i] = new Color32(c, c, c, 255);
            }
            var m = new Mesh { name = "LocalRockMesh " + Data.Id, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetColors(cols);
            m.SetTriangles(rockData.Indices, 0, true);
            m.RecalculateBounds();

            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(s) { name = "LocalRockMat " + Data.Id, hideFlags = HideFlags.DontSave };
            if (mono)
            {
                mat.SetColor("_BaseColor", new Color(0.50f, 0.50f, 0.52f, 1f));
                mat.SetFloat("_Smoothness", 0.08f);
            }
            else
            {
                mat.SetColor("_BaseColor", new Color(profile.CliffR * 0.92f, profile.CliffG * 0.92f, profile.CliffB * 0.92f, 1f));
                mat.SetFloat("_Smoothness", 0.14f);
            }

            var rockGo = new GameObject("LocalRockMesh");
            rockGo.transform.SetParent(Root.transform, false);
            var mf = rockGo.AddComponent<MeshFilter>();
            mf.sharedMesh = m;
            var mr = rockGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            if (Data.Spec != null && Data.Spec.HasCollider)
            {
                var mc = rockGo.AddComponent<MeshCollider>();
                mc.sharedMesh = m;
            }
            _localRockMesh = m;
            _localRockMaterial = mat;
        }

        /// <summary>
        /// 街の質感（ModernCity の CC0 の煉瓦・コンクリート・石灰岩）を持つ材質。Resources の材質があればそれを使う。
        /// </summary>
        internal static Material TownSolidMaterial()
        {
            if (s_townSolid != null) return s_townSolid;
            s_townSolid = Resources.Load<Material>("RegionMap3D/TownSolid");
            if (s_townSolid == null)
            {
                Shader solid = Resources.Load<Shader>("RegionMap3D/RegionTownSolid");
                if (solid == null || !solid.isSupported) solid = Shader.Find("Universal Render Pipeline/Simple Lit");
                s_townSolid = new Material(solid) { name = "Town Solid", hideFlags = HideFlags.DontSave };
            }
            return s_townSolid;
        }

        private void AttachTown(TownParts town, bool near)
        {
            if (town == null || (town.Indices.Length == 0 && (town.Trees == null || town.Trees.Count == 0) &&
                (town.Houses == null || town.Houses.Count == 0) && (town.Midrises == null || town.Midrises.Count == 0) &&
                (town.ParkedCars == null || town.ParkedCars.Count == 0))) return;
            var go = new GameObject(near ? "Town" : "Town cell");
            go.transform.SetParent(Root.transform, false);
            RegionTownTrees.Attach(go.transform, town.Trees, near, _townMeshes);
            RegionHouses.Attach(go.transform, town.Houses);
            RegionMidrise.Attach(go.transform, town.Midrises);
            RegionParkedCars.Attach(go.transform, town.ParkedCars);
            if (!near)
                _townCells.Add((go, town.MinEastM + town.SizeMeters * 0.5, town.MinSouthM + town.SizeMeters * 0.5));
            if (town.Indices.Length == 0) return;
            var mesh = new Mesh { name = "Town " + Data.Id, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(town.Positions);
            mesh.SetNormals(town.Normals);
            mesh.SetColors(town.Colors);
            mesh.SetUVs(0, town.Uv);
            mesh.SetUVs(1, town.Surface);
            mesh.SetTriangles(town.Indices, 0, true);
            _townMeshes.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = TownSolidMaterial();
            // 中景の建物は影を落とさない（影の距離の外で、数も多い）
            renderer.shadowCastingMode = near ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
        }

        private void AttachWater(RegionWaterMesh water)
        {
            Material material = RegionWaterView.ChunkMaterial();
            if (material == null) return;
            foreach (RegionWaterMesh.Cell cell in water.Cells)
            {
                int count = cell.VertexCount;
                var positions = new Vector3[count];
                var normals = new Vector3[count];
                var side = new Vector2[count];
                var flow = new Vector4[count];
                for (int v = 0; v < count; v++)
                {
                    positions[v] = new Vector3(cell.Positions[v * 3], cell.Positions[v * 3 + 1], -cell.Positions[v * 3 + 2]);
                    normals[v] = Vector3.up;
                    // 川の見本と同じ UV0（岸からの位置・早瀬）。UV1 は東・南の流れ、早瀬、種類
                    side[v] = new Vector2(0f, cell.Flow[v * 4 + 2]);
                    flow[v] = new Vector4(cell.Flow[v * 4], cell.Flow[v * 4 + 1], cell.Flow[v * 4 + 2], cell.Flow[v * 4 + 3]);
                }
                var mesh = new Mesh { name = "Water " + Data.Id, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
                mesh.SetVertices(positions);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, side);
                mesh.SetUVs(1, flow);
                mesh.SetTriangles(cell.Indices, 0, true);
                _waterMeshes.Add(mesh);
                var go = new GameObject("Water");
                go.transform.SetParent(Root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = true;
                _waterCells.Add((go, cell.MinEastM + cell.SizeMeters * 0.5, cell.MinSouthM + cell.SizeMeters * 0.5));
            }
        }

        /// <summary>1 つ細かい輪のチャンクが来た区画の水面を隠す（細かい輪の水面が同じ所を描く）。</summary>
        private void ShowWaterCells(List<RegionChunkData> finer)
        {
            foreach (var cell in _waterCells)
            {
                bool covered = false;
                foreach (RegionChunkData chunk in finer)
                    covered |= chunk.Id.Ring == Data.Id.Ring - 1 && chunk.Contains(cell.CenterEast, cell.CenterSouth);
                if (cell.Go.activeSelf == covered) cell.Go.SetActive(!covered);
            }
        }

        /// <summary>近景のチャンクが覆う区画の中景の建物を隠す（近景の建物と木が同じ所に立つ）。</summary>
        private void ShowTownCells(List<RegionChunkData> finer)
        {
            foreach (var cell in _townCells)
            {
                bool covered = false;
                foreach (RegionChunkData chunk in finer)
                    covered |= chunk.Id.Ring == RegionChunkRing.Near && chunk.Contains(cell.CenterEast, cell.CenterSouth);
                if (cell.Go.activeSelf == covered) cell.Go.SetActive(!covered);
            }
        }

        /// <summary>コライダーの焼き込みを待って付ける（環境パッケージは作ったその場で歩けるようにする）。</summary>
        internal void AttachColliderNow()
        {
            if (!_colliderBake.HasValue) return;
            _colliderBake.Value.Complete();
            AttachColliderWhenReady();
        }

        internal void AttachColliderWhenReady()
        {
            if (!_colliderBake.HasValue || !_colliderBake.Value.IsCompleted) return;
            _colliderBake.Value.Complete();
            _colliderBake = null;
            Collider = Root.AddComponent<MeshCollider>();
            Collider.sharedMesh = _mesh;
            if (_streetMesh != null)
            {
                Transform streets = Root.transform.Find("Streets");
                if (streets != null) streets.gameObject.AddComponent<MeshCollider>().sharedMesh = _streetMesh;
            }
        }

        public static Mesh BuildChunkMesh(RegionChunkData data) => CreateMesh(data, Prepare(data).Channels);

        private static Mesh CreateMesh(RegionChunkData data, MeshChannels channels)
        {
            var mesh = new Mesh { name = data.MeshPart.Name, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            channels.Apply(mesh);
            mesh.SetTriangles(data.MeshPart.Indices, 0, true);
            return mesh;
        }

        internal static Vertex ReadVertex(RegionChunkData chunk, int v)
        {
            RegionLookPart part = chunk.MeshPart;
            int n = chunk.Resolution;
            int source = v;
            if (v >= n * n)
            {
                int x = Mathf.Clamp(Mathf.RoundToInt(part.Uv[v * 2] * (n - 1)), 0, n - 1);
                int z = Mathf.Clamp(Mathf.RoundToInt(part.Uv[v * 2 + 1] * (n - 1)), 0, n - 1);
                source = x + z * n;
            }

            Vector4 biome = Vector4.zero;
            float meadow = 0f;
            if (part.Data != null)
            {
                RegionBiomeSurface.ComputeTerrainChannels(part.Data, source, part.Data.MesaContactHeight != null,
                    out float bx, out float by, out float bz, out float bw, out meadow);
                biome = new Vector4(bx, by, bz, bw);
            }

            return new Vertex
            {
                Position = new Vector3(part.Positions[v * 3], part.Positions[v * 3 + 1], -part.Positions[v * 3 + 2]),
                Normal = new Vector3(part.Normals[v * 3], part.Normals[v * 3 + 1], -part.Normals[v * 3 + 2]),
                Uv = new Vector2(part.Uv[v * 2], 1f - part.Uv[v * 2 + 1]),
                Color = new Color32(
                    (byte)(Mathf.Clamp01(part.Sky[v]) * 255f),
                    (byte)(Mathf.Clamp01(part.Sun[v]) * 255f),
                    part.Data?.UsesVertexRock == true
                        ? RegionSurfaceState.EncodeRockByte(part.Rock[v])
                        : (byte)((1f - Mathf.Clamp01(part.Rock[v])) * 255f),
                    (byte)(Mathf.Clamp01(part.Tint[v]) * 255f)),
                Biome = biome,
                Meadow = meadow,
            };
        }

        public void ApplyOriginShift(Vector3 localDelta)
        {
            if (Root != null) Root.transform.localPosition += localDelta;
        }

        internal bool TouchesOrOverlaps(RegionChunkView other)
        {
            return Data.MinEastM <= other.Data.MinEastM + other.Data.SizeMeters &&
                   Data.MinEastM + Data.SizeMeters >= other.Data.MinEastM &&
                   Data.MinSouthM <= other.Data.MinSouthM + other.Data.SizeMeters &&
                   Data.MinSouthM + Data.SizeMeters >= other.Data.MinSouthM;
        }

        /// <summary>
        /// Starts rebuilding this coarse chunk's surface around the finer chunks now loaded, on a worker thread.
        /// A request made while one is running is folded into a single rerun.
        /// </summary>
        internal bool CoveragePending => _coverageTask != null || _coverageDirty;

        internal void ScheduleTerrainCoverage(IEnumerable<RegionChunkView> loaded)
        {
            if (_coverage == null) return;
            if (_coverageTask != null)
            {
                _coverageDirty = true;
                return;
            }
            _coverage.Finer.Clear();
            foreach (RegionChunkView finer in loaded)
            {
                if (finer.Data.Id.Ring < Data.Id.Ring && TouchesOrOverlaps(finer))
                    _coverage.Finer.Add(finer.Data);
            }
            _coverage.SourceChanged = _surfaceChanged;
            _coverageTask = Task.Run(_coverage.Compute);
        }

        /// <summary>Uploads a finished surface. Returns true when a result was taken.</summary>
        internal bool ApplyTerrainCoverageWhenReady(IEnumerable<RegionChunkView> loaded)
        {
            if (_coverageTask == null || !_coverageTask.IsCompleted) return false;
            Task task = _coverageTask;
            _coverageTask = null;
            if (task.IsFaulted) Debug.LogException(task.Exception);
            else
            {
                using var coverageScope = CoverageMarker.Auto();
                ShowTownCells(_coverage.Finer);
                ShowWaterCells(_coverage.Finer);
                if (_coverage.Finer.Count == 0)
                {
                    if (_coverage.SourceChanged)
                    {
                        _coverage.Channels.Apply(_mesh);
                        _mesh.SetTriangles(Data.MeshPart.Indices, 0, true);
                        _surfaceChanged = false;
                    }
                    Renderer.enabled = true;
                }
                else
                {
                    Renderer.enabled = _coverage.Visible;
                    if (_coverage.Visible)
                    {
                        _coverage.Channels.Apply(_mesh);
                        _mesh.SetTriangles(_coverage.Indices, 0, true);
                        _surfaceChanged = true;
                    }
                }
                _coverage.Channels = null;
            }
            if (_coverageDirty)
            {
                _coverageDirty = false;
                ScheduleTerrainCoverage(loaded);
            }
            return true;
        }

        /// <summary>
        /// Rebuilds a coarse chunk's surface around the finer chunks that cover part of it. It reads only
        /// immutable chunk data, so it runs on a worker thread; the view uploads the result on the main thread.
        /// </summary>
        private sealed class CoverageWork
        {
            internal readonly List<RegionChunkData> Finer = new List<RegionChunkData>();
            internal bool SourceChanged;
            internal bool Visible;
            internal MeshChannels Channels;
            internal List<int> Indices => _surfaceIndices;

            private readonly RegionChunkData Data;
            private readonly Vertex[] _sourceVertices;
            private RegionChunkData[] _coveredCells;
            private readonly List<Vertex> _surfaceVertices = new List<Vertex>();
            private readonly List<int> _surfaceIndices = new List<int>();
            private readonly List<int> _cellBorder = new List<int>();

            internal CoverageWork(RegionChunkData data, Vertex[] sourceVertices)
            {
                Data = data;
                _sourceVertices = sourceVertices;
            }

            internal void Compute()
            {
                if (Finer.Count == 0)
                {
                    Visible = true;
                    Channels = SourceChanged ? new MeshChannels(_sourceVertices) : null;
                    return;
                }

                // Stable ordering gives the same height/attributes to a vertex shared by neighbouring coarse tiles.
                Finer.Sort(CompareFinerChunks);
                int n = Data.Resolution;
                int cells = n - 1;
                _coveredCells ??= new RegionChunkData[cells * cells];
                Array.Clear(_coveredCells, 0, _coveredCells.Length);
                _surfaceVertices.Clear();
                _surfaceVertices.AddRange(_sourceVertices);
                _surfaceIndices.Clear();

                foreach (RegionChunkData finer in Finer)
                {
                    int firstX = CellBoundary(finer.MinEastM - Data.MinEastM, cells);
                    int afterX = CellBoundary(finer.MinEastM + finer.SizeMeters - Data.MinEastM, cells);
                    int firstZ = CellBoundary(finer.MinSouthM - Data.MinSouthM, cells);
                    int afterZ = CellBoundary(finer.MinSouthM + finer.SizeMeters - Data.MinSouthM, cells);
                    for (int z = firstZ; z < afterZ; z++)
                        for (int x = firstX; x < afterX; x++)
                            _coveredCells[z * cells + x] = finer;

                    // Covered interior vertices are unused. Conform only the shared border vertices.
                    for (int x = firstX; x <= afterX; x++)
                    {
                        MatchVertex(finer, x + firstZ * n);
                        MatchVertex(finer, x + afterZ * n);
                    }
                    for (int z = firstZ + 1; z < afterZ; z++)
                    {
                        MatchVertex(finer, firstX + z * n);
                        MatchVertex(finer, afterX + z * n);
                    }
                }

                for (int z = 0; z < cells; z++)
                {
                    for (int x = 0; x < cells; x++)
                    {
                        int cell = x + z * cells;
                        if (_coveredCells[cell] != null) continue;
                        RegionChunkData north = FinerAtCell(x, z - 1, cells);
                        RegionChunkData east = FinerAtCell(x + 1, z, cells);
                        RegionChunkData south = FinerAtCell(x, z + 1, cells);
                        RegionChunkData west = FinerAtCell(x - 1, z, cells);
                        if (north == null && east == null && south == null && west == null)
                            AppendQuad(cell);
                        else
                            JoinQuad(x + z * n, n, north, east, south, west);
                    }
                }
                Visible = _surfaceIndices.Count != 0;
                if (!Visible) return;
                AppendExposedSkirts(cells);
                Channels = new MeshChannels(_surfaceVertices);
            }

            private static int CompareFinerChunks(RegionChunkData a, RegionChunkData b)
            {
                int ring = b.Id.Ring.CompareTo(a.Id.Ring);
                if (ring != 0) return ring;
                int x = a.Id.X.CompareTo(b.Id.X);
                return x != 0 ? x : a.Id.Z.CompareTo(b.Id.Z);
            }

            private void MatchVertex(RegionChunkData finer, int index)
            {
                Vector3 at = _sourceVertices[index].Position;
                double east = Data.MinEastM + at.x, south = Data.MinSouthM - at.z;
                if (east < finer.MinEastM - 0.002 || east > finer.MinEastM + finer.SizeMeters + 0.002 ||
                    south < finer.MinSouthM - 0.002 || south > finer.MinSouthM + finer.SizeMeters + 0.002)
                    return;
                _surfaceVertices[index] = VertexAt(finer, at.x, -at.z);
            }

            private RegionChunkData FinerAtCell(int x, int z, int cells)
            {
                if (x >= 0 && x < cells && z >= 0 && z < cells)
                    return _coveredCells[x + z * cells];

                double east = Data.MinEastM + (x + 0.5) * Data.CellMeters;
                double south = Data.MinSouthM + (z + 0.5) * Data.CellMeters;
                for (int i = Finer.Count - 1; i >= 0; i--)
                    if (Finer[i].Contains(east, south)) return Finer[i];
                return null;
            }

            private void JoinQuad(int a, int n, RegionChunkData north, RegionChunkData east,
                RegionChunkData south, RegionChunkData west)
            {
                int b = a + 1, c = a + n, d = c + 1;
                _cellBorder.Clear();
                AppendBorder(a, b, north);
                AppendBorder(b, d, east);
                AppendBorder(d, c, south);
                AppendBorder(c, a, west);

                int center = _surfaceVertices.Count;
                Vertex top = Vertex.Lerp(_surfaceVertices[a], _surfaceVertices[b], 0.5f);
                Vertex bottom = Vertex.Lerp(_surfaceVertices[c], _surfaceVertices[d], 0.5f);
                _surfaceVertices.Add(Vertex.Lerp(top, bottom, 0.5f));
                for (int i = 0; i < _cellBorder.Count; i++)
                {
                    _surfaceIndices.Add(center);
                    _surfaceIndices.Add(_cellBorder[i]);
                    _surfaceIndices.Add(_cellBorder[(i + 1) % _cellBorder.Count]);
                }
            }

            private void AppendBorder(int first, int last, RegionChunkData finer)
            {
                _cellBorder.Add(first);
                if (finer == null) return;
                Vector3 from = _sourceVertices[first].Position, to = _sourceVertices[last].Position;
                bool eastwardAxis = from.x != to.x;
                double start = eastwardAxis ? Data.MinEastM + from.x : Data.MinSouthM - from.z;
                double end = eastwardAxis ? Data.MinEastM + to.x : Data.MinSouthM - to.z;
                double fineStart = eastwardAxis ? finer.MinEastM : finer.MinSouthM;
                int low = Math.Max(1, (int)Math.Floor((Math.Min(start, end) - fineStart + 0.002) / finer.CellMeters) + 1);
                int high = Math.Min(finer.Resolution - 2, (int)Math.Ceiling((Math.Max(start, end) - fineStart - 0.002) / finer.CellMeters) - 1);
                int direction = start < end ? 1 : -1;
                for (int i = 0; i <= high - low; i++)
                {
                    double at = fineStart + (direction > 0 ? low + i : high - i) * (double)finer.CellMeters;
                    float t = (float)((at - start) / (end - start));
                    Vector3 position = Vector3.LerpUnclamped(from, to, t);
                    _cellBorder.Add(_surfaceVertices.Count);
                    _surfaceVertices.Add(VertexAt(finer, position.x, -position.z));
                }
            }

            private Vertex VertexAt(RegionChunkData finer, float x, float z)
            {
                double east = Data.MinEastM + x, south = Data.MinSouthM + z;
                float fx = Mathf.Clamp((float)((east - finer.MinEastM) / finer.CellMeters), 0, finer.Resolution - 1);
                float fz = Mathf.Clamp((float)((south - finer.MinSouthM) / finer.CellMeters), 0, finer.Resolution - 1);
                int ix = Math.Min((int)fx, finer.Resolution - 2), iz = Math.Min((int)fz, finer.Resolution - 2);
                int a = ix + iz * finer.Resolution;
                Vertex top = Vertex.Lerp(ReadVertex(finer, a), ReadVertex(finer, a + 1), fx - ix);
                Vertex bottom = Vertex.Lerp(ReadVertex(finer, a + finer.Resolution), ReadVertex(finer, a + finer.Resolution + 1), fx - ix);
                Vertex vertex = Vertex.Lerp(top, bottom, fz - iz);
                vertex.Position = new Vector3(x, finer.HeightAt(east, south), -z);
                vertex.Uv = new Vector2(x / Data.SizeMeters, 1f - z / Data.SizeMeters);
                return vertex;
            }

            private void AppendExposedSkirts(int cells)
            {
                if (Data.Spec.SkirtDepthMeters <= 0f) return;
                int skirt = cells * cells;
                for (int edge = 0; edge < cells; edge++)
                {
                    if (_coveredCells[edge] == null && FinerAtCell(edge, -1, cells) == null) AppendQuad(skirt + edge);
                    if (_coveredCells[(cells - 1) * cells + edge] == null && FinerAtCell(edge, cells, cells) == null)
                        AppendQuad(skirt + cells + edge);
                    if (_coveredCells[edge * cells] == null && FinerAtCell(-1, edge, cells) == null)
                        AppendQuad(skirt + 2 * cells + edge);
                    if (_coveredCells[edge * cells + cells - 1] == null && FinerAtCell(cells, edge, cells) == null)
                        AppendQuad(skirt + 3 * cells + edge);
                }
            }

            private int CellBoundary(double offset, int cells)
                => Mathf.Clamp(Mathf.RoundToInt((float)(offset / Data.SizeMeters * cells)), 0, cells);

            private void AppendQuad(int quad)
            {
                int[] indices = Data.MeshPart.Indices;
                int start = quad * 6;
                for (int index = start; index < start + 6; index++) _surfaceIndices.Add(indices[index]);
            }
        }

        public void Dispose()
        {
            if (_colliderBake.HasValue) _colliderBake.Value.Complete();
            if (Root != null)
            {
                Root.SetActive(false);
                Release(Root);
            }
            ReleaseAssets();
        }

        /// <summary>メッシュ・テクスチャ・材質だけを放す（GameObject は親と一緒に消える時）。</summary>
        internal void ReleaseAssets()
        {
            if (_mesh != null) Release(_mesh);
            if (_albedo != null) Release(_albedo);
            if (_fields != null) Release(_fields);
            if (_material != null) Release(_material);
            foreach (Mesh town in _townMeshes) Release(town);
            _townMeshes.Clear();
            foreach (Mesh water in _waterMeshes) Release(water);
            _waterMeshes.Clear();
            if (_streetMesh != null) Release(_streetMesh);
            _streetMesh = null;
            if (_localRockMesh != null) Release(_localRockMesh);
            _localRockMesh = null;
            if (_localRockMaterial != null) Release(_localRockMaterial);
            _localRockMaterial = null;
        }

        // 環境パッケージは Edit Mode でもチャンクを作って捨てる（Destroy は再生中だけ使える）
        private static void Release(UnityEngine.Object item)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(item);
            else UnityEngine.Object.DestroyImmediate(item);
        }
    }
}
