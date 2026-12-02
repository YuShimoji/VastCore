using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>Grounded grass cover shared by the fixed look and the streamed ground camera.</summary>
    [ExecuteAlways]
    internal sealed class RegionGrasslandCover : MonoBehaviour
    {
        private const string ShaderResource = "RegionMap3D/RegionGrasslandCover";
        private const string TussockAtlas = "RegionMap3D/MeadowTussocks";
        private const int TileSize = 16;
        private const float MeadowRadius = 88f;
        private const float DetailRadius = 34f;
        private const float ShortGrassRadius = 17f;
        private const int DetailLayer = 1;
        private const int ShortGrassLayer = 2;
        // Short-grass blades that only close the sward where the near boards dissolve (shader: gone just past _SwardNear.y).
        private const float NearSwardBladeLayer = 2.25f;
        private const int DistantLayer = 3;
        private const int MeadowRibbonLayer = 4;
        private const float DistantRadius = 306f;
        private const float TussockDistantRadius = 468f;
        private const int ColonySpacing = 4;
        private const float UnderstoryProjection = 2.25f;
        private const float InclinedCrownProjection = 2.4f;
        private const float MeadowRibbon = 0.25f;
        private const float RouteEdgeLeaf = 0.375f;
        private const float CrownWithRibbons = 2.0625f;
        private const float MeadowSideProjection = 1.4375f;
        private const float MeadowBodyProjection = 1.46875f;
        private const float WideCurtainProjection = 1.60f;
        // RES-013 candidate B: real leaf geometry (Resources/RegionMap3D/Res013BladeGeometry). The kind sits inside the shader's wide-curtain
        // window (1.55-1.85), so it takes VertWideCurtain's vertex path and ShadeWideCurtain's lighting, and above 1.75 the fragment
        // draws a vertex-coloured leaf instead of sampling the board atlas. Its UV carries tone (x) and root-to-tip height share (y).
        private const float BladeGeometryProjection = 1.80f;
        private const string BladeGeometryResource = "RegionMap3D/Res013BladeGeometry";
        // RES-013 hybrid pilot (mainBakedMidPilot): one camera-facing cut-out card per near plant, drawn from a baked multi-direction atlas of the
        // same plant, in the wide-curtain window below the leaf kind (1.75). The vertex stage picks the azimuth / elevation cell and packs the
        // blend toward the next azimuth cell into crown.w (1.65 + 0.09 x blend); the fragment decodes it. Boards stay 1.60, leaves 1.80.
        private const float BakedMidProjection = 1.70f;
        private const string BakedMidAtlasResource = "RegionMap3D/Res013MidBakeAtlas";
        private const string BakedMidMetaResource = "RegionMap3D/Res013MidBake";
        private const float ColonyMaxHeight = 2f;
        private const float BaseWindAngle = -0.94f; // Flows toward screen-right in grassland-trail (+east, +south).
        // Streamed ground: main-thread time for turning finished tiles into meshes, and worker builds at once.
        private const float UploadBudgetMs = 1.5f;
        private const int MaxBuildsInFlight = 3;
        private static Texture2D s_farCanopyTexture;

        private sealed class Tile
        {
            public RegionLookPart Surface;
            public Mesh Mesh;
            public GameObject Object;
        }

        private sealed class FinishedTile
        {
            public Vector3Int Key;
            public RegionLookPart Part;
            public TileBuilder Geometry;
            public int Generation;
            public Exception Error;
        }

        [Serializable]
        private sealed class AtlasLayout
        {
            public Vector4[] frames = Array.Empty<Vector4>();
        }

        internal Camera Camera;
        /// <summary>カメラの範囲内でまだ作っていないタイル数（直近の Prepare 時点）。</summary>
        internal int MissingTiles { get; private set; }
        /// <summary>直近のフレームでタイル生成に使ったメインスレッドの時間（ms）。</summary>
        internal float LastBuildMs { get; private set; }
        private readonly System.Diagnostics.Stopwatch _buildWatch = new System.Diagnostics.Stopwatch();
        private RegionChunkStreamer _streamer;
        private RegionLookScene _look;
        private Material _material;
        private Vector4[] _tussockFrames;
        private bool _visible = true;
        private double _tileOriginEast = double.NaN, _tileOriginSouth = double.NaN;
        private RegionGrasslandStyle Style => _look?.Spec.GrasslandStyle ?? RegionGrasslandStyle.Colonies;
        private readonly Dictionary<Vector3Int, Tile> _tiles = new Dictionary<Vector3Int, Tile>();
        private readonly List<Vector3Int> _remove = new List<Vector3Int>();
        private readonly List<(Vector3Int Key, float Distance)> _pending = new List<(Vector3Int, float)>();
        private readonly TileBuilder _syncBuilder = new TileBuilder();
        private readonly ConcurrentBag<TileBuilder> _builders = new ConcurrentBag<TileBuilder>();
        private readonly ConcurrentQueue<FinishedTile> _finished = new ConcurrentQueue<FinishedTile>();
        private readonly HashSet<Vector3Int> _building = new HashSet<Vector3Int>();
        private int _generation;

        internal static RegionGrasslandCover AddTo(Transform parent, RegionLookScene look)
        {
            var cover = Create(parent);
            cover._look = look;
            return cover;
        }

        internal static RegionGrasslandCover AddTo(Transform parent, Camera camera, RegionChunkStreamer streamer)
        {
            var cover = Create(parent);
            cover.Camera = camera;
            cover._streamer = streamer;
            return cover;
        }

        private static RegionGrasslandCover Create(Transform parent)
        {
            var holder = new GameObject("Grassland Cover") { hideFlags = HideFlags.DontSave };
            holder.transform.SetParent(parent, false);
            return holder.AddComponent<RegionGrasslandCover>();
        }

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += Prepare;

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= Prepare;
            Clear();
            if (_material != null) Release(_material);
            _material = null;
        }

        internal void Clear()
        {
            foreach (Tile tile in _tiles.Values) Release(tile);
            _tiles.Clear();
            // Builds still running belong to the old ground; their results are dropped when they arrive.
            _generation++;
            _building.Clear();
            while (_finished.TryDequeue(out _)) { }
        }

        internal void SetVisible(bool visible)
        {
            _visible = visible;
            foreach (Tile tile in _tiles.Values)
                if (tile.Object != null) tile.Object.SetActive(visible);
        }

        internal void SetCoverageMask(bool enabled)
        {
            if (_material == null) return;
            if (enabled) _material.EnableKeyword("GRASSLAND_COVERAGE_MASK");
            else _material.DisableKeyword("GRASSLAND_COVERAGE_MASK");
        }

        internal (int tiles, long triangles) GeometryInView(Camera camera)
        {
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
            int tiles = 0;
            long triangles = 0;
            foreach (Tile tile in _tiles.Values)
            {
                if (tile.Object == null || !GeometryUtility.TestPlanesAABB(planes, tile.Object.GetComponent<MeshRenderer>().bounds))
                    continue;
                tiles++;
                triangles += tile.Mesh.GetIndexCount(0) / 3;
            }
            return (tiles, triangles);
        }

        private void Prepare(ScriptableRenderContext context, Camera camera)
        {
            if (!_visible) return;
            if (camera != Camera && !(_look != null && camera.cameraType == CameraType.SceneView)) return;
            if (_look == null && (_streamer == null || _streamer.Coordinates == null)) return;
            Vector3 eye = camera.transform.position;
            RegionWorldCoordinates coordinates = _streamer != null ? _streamer.Coordinates : null;
            double originEast = coordinates?.OriginEastM ?? _look.Outer.Data.DevelopmentOrigin.X;
            double originSouth = coordinates?.OriginSouthM ?? _look.Outer.Data.DevelopmentOrigin.Y;
            double east = originEast + eye.x, south = originSouth - eye.z;
            float ground = _look != null ? _look.HeightAt(eye.x, -eye.z) : _streamer.SampleGroundHeight(east, south);
            float above = Mathf.Max(0f, eye.y - ground);

            bool originChanged = originEast != _tileOriginEast || originSouth != _tileOriginSouth;
            _tileOriginEast = originEast;
            _tileOriginSouth = originSouth;
            _remove.Clear();
            foreach (var pair in _tiles)
            {
                Vector3Int key = pair.Key;
                Tile tile = pair.Value;
                float radius = Radius(key.z);
                if (Distance(key, east, south, above) >= radius * radius || Surface(key).Part != tile.Surface)
                {
                    _remove.Add(key);
                    Release(tile);
                }
                else if (originChanged && tile.Object != null)
                {
                    PlaceTile(tile.Object, key, originEast, originSouth);
                }
            }
            foreach (Vector3Int key in _remove) _tiles.Remove(key);
            RegionGrasslandStyle style = Style;
            bool canopy = HasCanopy(style);
            bool tussocks = UsesTussocks(style);
            int lastLayer = style == RegionGrasslandStyle.Colonies ? DistantLayer : canopy ? DistantLayer : ShortGrassLayer;
            LastBuildMs = 0f;
            MissingTiles = 0;
            if (above >= Radius(canopy ? DistantLayer : 0)) return;

            _pending.Clear();
            for (int layer = 0; layer <= lastLayer; layer++)
            {
                float radius = Radius(layer);
                int tileSize = TileMetres(layer);
                if (above >= radius) continue;
                for (int z = (int)Math.Floor((south - radius) / tileSize); z <= (int)Math.Floor((south + radius) / tileSize); z++)
                for (int x = (int)Math.Floor((east - radius) / tileSize); x <= (int)Math.Floor((east + radius) / tileSize); x++)
                {
                    var key = new Vector3Int(x, z, layer);
                    float distance = Distance(key, east, south, above);
                    // Tiles whose near chunk has not arrived yet wait without being counted as missing.
                    if (distance < radius * radius && !_tiles.ContainsKey(key) && Surface(key).Part != null)
                        _pending.Add((key, distance));
                }
            }
            _pending.Sort((a, b) =>
            {
                if (tussocks)
                {
                    // Fill the close cover first, then advance the medium and distant rings together.
                    float aProgress = a.Distance * (a.Key.z == DistantLayer ? 0.14f : 1f);
                    float bProgress = b.Distance * (b.Key.z == DistantLayer ? 0.14f : 1f);
                    return aProgress.CompareTo(bProgress);
                }
                int detailOrder = (a.Key.z == DistantLayer).CompareTo(b.Key.z == DistantLayer);
                return detailOrder != 0 ? detailOrder : a.Distance.CompareTo(b.Distance);
            });

            int built = 0;
            _buildWatch.Restart();
            if (tussocks && style != RegionGrasslandStyle.Colonies) LoadTussockFrames();
            if (_streamer != null)
            {
                // Streamed ground: the vertex lists are built on worker threads (nearest first) and the main
                // thread only turns finished lists into meshes, within a time budget.
                while (_buildWatch.Elapsed.TotalMilliseconds < UploadBudgetMs && _finished.TryDequeue(out FinishedTile done))
                {
                    if (done.Generation != _generation) continue;
                    _building.Remove(done.Key);
                    if (done.Error != null)
                    {
                        Debug.LogException(done.Error);
                        _builders.Add(done.Geometry);
                        continue;
                    }
                    float radius = Radius(done.Key.z);
                    if (!_tiles.ContainsKey(done.Key) && Distance(done.Key, east, south, above) < radius * radius &&
                        Surface(done.Key).Part == done.Part)
                    {
                        Tile tile = CreateTile(done.Part, done.Geometry);
                        _tiles.Add(done.Key, tile);
                        built++;
                        if (tile.Object != null) PlaceTile(tile.Object, done.Key, originEast, originSouth);
                    }
                    _builders.Add(done.Geometry);
                }
                foreach (var request in _pending)
                {
                    if (_building.Count >= MaxBuildsInFlight) break;
                    if (_building.Contains(request.Key) || _tiles.ContainsKey(request.Key)) continue;
                    StartBuild(request.Key, Surface(request.Key), style);
                }
            }
            else
            {
                foreach (var request in _pending)
                {
                    var surface = Surface(request.Key);
                    if (surface.Part == null) continue;
                    _syncBuilder.Reset(style, _tussockFrames, _look?.PropsSlice);
                    _syncBuilder.Build(request.Key, surface.Part, surface.East, surface.South, surface.Cell);
                    Tile tile = CreateTile(surface.Part, _syncBuilder);
                    _tiles.Add(request.Key, tile);
                    built++;
                    if (tile.Object != null) PlaceTile(tile.Object, request.Key, originEast, originSouth);
                }
            }
            LastBuildMs = (float)_buildWatch.Elapsed.TotalMilliseconds;
            MissingTiles = _pending.Count - built;
            if (_material != null && style == RegionGrasslandStyle.Colonies)
            {
                _material.SetVector("_GrasslandOrigin", new Vector4((float)originEast, (float)originSouth, 0f, 0f));
                var props = _look?.PropsSlice;
                if (props != null)
                    _material.SetVector("_GrasslandTrail", new Vector4((float)(originEast + props.CratesCenterX),
                        (float)(originSouth + props.CratesCenterZ), 1f, 0f));
            }
        }

        private void LoadTussockFrames()
        {
            if (_tussockFrames != null) return;
            TextAsset layout = Resources.Load<TextAsset>(TussockAtlas + "Layout");
            AtlasLayout atlas = layout != null ? JsonUtility.FromJson<AtlasLayout>(layout.text) : null;
            if (atlas?.frames == null || atlas.frames.Length != 12)
                throw new InvalidOperationException("MeadowTussocks の投影範囲には12面が必要です。");
            _tussockFrames = atlas.frames;
        }

        private void StartBuild(Vector3Int key, (RegionLookPart Part, double East, double South, float Cell) surface,
            RegionGrasslandStyle style)
        {
            if (!_builders.TryTake(out TileBuilder builder)) builder = new TileBuilder();
            builder.Reset(style, _tussockFrames, null);
            _building.Add(key);
            var done = new FinishedTile { Key = key, Part = surface.Part, Geometry = builder, Generation = _generation };
            ConcurrentQueue<FinishedTile> queue = _finished;
            Task.Run(() =>
            {
                try { builder.Build(key, surface.Part, surface.East, surface.South, surface.Cell); }
                catch (Exception error) { done.Error = error; }
                queue.Enqueue(done);
            });
        }

        private (RegionLookPart Part, double East, double South, float Cell) Surface(Vector3Int key)
        {
            int tileSize = TileMetres(key.z);
            double east = (key.x + 0.5) * tileSize;
            double south = (key.y + 0.5) * tileSize;
            if (_streamer != null)
            {
                RegionChunkData chunk = _streamer.NearChunkAt(east, south);
                return chunk != null ? (chunk.MeshPart, chunk.MinEastM, chunk.MinSouthM, chunk.CellMeters) : default;
            }

            RegionPosition origin = _look.Outer.Data.DevelopmentOrigin;
            if (east < origin.X + _look.InnerMinX || east >= origin.X + _look.InnerMaxX ||
                south < origin.Y + _look.InnerMinZ || south >= origin.Y + _look.InnerMaxZ) return default;
            return (_look.InnerTerrain, origin.X, origin.Y, _look.InnerCell);
        }

        private static int TileMetres(int layer) => layer == DistantLayer ? 64 : TileSize;

        private static bool UsesTussocks(RegionGrasslandStyle style) =>
            style is RegionGrasslandStyle.Tussocks or RegionGrasslandStyle.TussockGeometry or RegionGrasslandStyle.Colonies;

        internal static bool HasCanopy(RegionGrasslandStyle style) =>
            style == RegionGrasslandStyle.Continuous || UsesTussocks(style);

        private float Radius(int layer)
        {
            if (Style == RegionGrasslandStyle.Colonies)
                return layer switch
                {
                    ShortGrassLayer => 17f,
                    DetailLayer => 36f,
                    DistantLayer => 460f,
                    _ => 148f
                };
            if (UsesTussocks(Style))
                return layer switch
                {
                    ShortGrassLayer => 24f,
                    DetailLayer => 30f,
                    MeadowRibbonLayer => 44f,
                    DistantLayer => TussockDistantRadius,
                    _ => 177f
                };
            if (layer == DistantLayer) return DistantRadius;
            bool continuous = Style == RegionGrasslandStyle.Continuous;
            if (layer == ShortGrassLayer) return continuous ? 23f : ShortGrassRadius;
            if (layer == 1) return continuous ? 44f : DetailRadius;
            return continuous ? 128f : MeadowRadius;
        }

        private static float Distance(Vector3Int key, double east, double south, float above)
        {
            int tileSize = TileMetres(key.z);
            float x = Mathf.Max(0f, Mathf.Abs((float)((key.x + 0.5) * tileSize - east)) - tileSize * 0.5f);
            float z = Mathf.Max(0f, Mathf.Abs((float)((key.y + 0.5) * tileSize - south)) - tileSize * 0.5f);
            return x * x + z * z + above * above;
        }

        private static void PlaceTile(GameObject tile, Vector3Int key, double east, double south)
        {
            int tileSize = TileMetres(key.z);
            var offset = new Vector3((float)(key.x * (double)tileSize - east), 0f, (float)(south - key.y * (double)tileSize));
            if (tile.transform.localPosition != offset) tile.transform.localPosition = offset;
        }

        private Tile CreateTile(RegionLookPart part, TileBuilder g)
        {
            var tile = new Tile { Surface = part };
            if (g._indices.Count == 0) return tile;
            RegionGrasslandStyle style = g.Style;
            bool colonySurface = g.ColonySurface, colonyMiddle = g.ColonyMiddle;
            bool tussocks = UsesTussocks(style);
            if (!_material) _material = CreateMaterial(style);
            if (!_material) return tile;
            var mesh = new Mesh { name = colonySurface ? "Grassland canopy" : "Grassland blades", hideFlags = HideFlags.DontSave };
            if (g._vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(g._vertices);
            mesh.SetUVs(0, g._bladeData);
            if (tussocks) mesh.SetUVs(1, g._tussockData);
            mesh.SetColors(g._colors);
            mesh.SetTriangles(g._indices, 0);
            if (g._surfaceNormals.Count == g._vertices.Count && g._surfaceNormals.Count > 0)
                mesh.SetNormals(g._surfaceNormals);
            if (colonySurface)
            {
                // Leave upper headroom for the standing seed heads and elevated ridge silhouettes.
                Bounds bounds = mesh.bounds;
                float upperMargin = ColonyMaxHeight + 2.30f;
                bounds.SetMinMax(bounds.min - Vector3.up * ColonyMaxHeight, bounds.max + Vector3.up * upperMargin);
                mesh.bounds = bounds;
            }
            if (colonyMiddle || style == RegionGrasslandStyle.Colonies)
            {
                Bounds bounds = mesh.bounds;
                bounds.Expand(new Vector3(3.2f, 1.8f, 3.2f));
                mesh.bounds = bounds;
            }
            mesh.UploadMeshData(true);
            var go = new GameObject(colonySurface ? "Grass canopy" : "Grass blades") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            tile.Mesh = mesh;
            tile.Object = go;
            return tile;
        }

        internal static Material CreateMaterial(RegionGrasslandStyle style)
        {
            Shader shader = Resources.Load<Shader>(ShaderResource);
            if (!shader || !shader.isSupported) return null;
            bool colonies = style == RegionGrasslandStyle.Colonies;
            var material = new Material(shader) { name = "Meadow grass", hideFlags = HideFlags.DontSave };
            material.SetFloat("_GrasslandContinuous", HasCanopy(style) ? 1f : 0f);
            material.SetFloat("_GrasslandColonies", colonies ? 1f : 0f);
            material.SetVector("_MeadowLeafTint", Vector4.one);
            if (!UsesTussocks(style)) return material;
            string texturePath = colonies ? "RegionMap3D/MeadowClumps" : TussockAtlas;
            Texture2D atlas = Resources.Load<Texture2D>(texturePath);
            if (!atlas)
            {
                Destroy(material);
                throw new InvalidOperationException("Missing meadow atlas: " + texturePath);
            }
            material.SetTexture(colonies ? "_MeadowClumps" : "_MeadowTussocks", atlas);
            if (colonies) material.SetTexture("_MeadowFarCanopy", FarCanopyTexture());
            material.SetFloat("_GrasslandAlphaToMask", 1f);
            material.EnableKeyword("GRASSLAND_TUSSOCKS");
            material.renderQueue = (int)RenderQueue.AlphaTest;
            return material;
        }

        /// <summary>
        /// Marks a meadow material as drawing near-parallel sward boards (<see cref="MeadowCurtainMesh"/>): the boards thin out over their
        /// last part so no straight cut shows, and the near sward blades show only within about <paramref name="nearBlades"/> metres of
        /// the camera (0: none). The boards stay up to the eye. The accepted grassland's own material stays unmarked.
        /// </summary>
        internal static void UseSwardCurtains(Material material, float nearBlades)
        {
            material.SetFloat("_SwardCurtains", 1f);
            material.SetVector("_SwardNear", nearBlades > 0f ? new Vector4(nearBlades * .3f, nearBlades * .75f, 0f, 0f) : Vector4.zero);
        }

        /// <summary>One checked leaf-geometry template: vertices as x, y, z (multiples of the plant radius, height, radius) and tone.</summary>
        internal sealed class BladeTemplate
        {
            internal Vector4[] Vertices;
            internal int[] Triangles;
            /// <summary>Highest vertex y, to turn a vertex height into a root-to-tip share.</summary>
            internal float MaxY;
            internal int TriangleCount => Triangles.Length / 3;
        }

        /// <summary>The two templates of RES-013 candidate B: <see cref="Near"/> for the near tier, <see cref="Wide"/> for the 1 m tier.</summary>
        internal sealed class BladeGeometry
        {
            internal BladeTemplate Near, Wide;
        }

        [Serializable]
        internal sealed class BladeMeshJson
        {
            public float[] vertices;
            public int[] triangles;
        }

        [Serializable]
        internal sealed class BladeGeometryJson
        {
            public BladeMeshJson near;
            public BladeMeshJson wide;
        }

        /// <summary>
        /// The baked mid-distance atlas. Columns are equally spaced camera-to-plant azimuths in template coordinates.
        /// The three elevation rows are packed top to bottom and keep their individual UV and projected metre bounds.
        /// </summary>
        internal sealed class BakedMid
        {
            internal Texture2D Atlas;
            internal BakedMidJson Layout;
        }

        [Serializable]
        internal sealed class BakedMidJson
        {
            public int columns;
            public float referenceRadius;
            public float referenceHeight;
            public float halfWidth;
            public BakedMidRow[] rows;
        }

        [Serializable]
        internal sealed class BakedMidRow
        {
            public float elevation, uvBottom, uvTop, bottom, top;

            internal Vector4 Bounds => new Vector4(uvBottom, uvTop, bottom, top);
        }

        /// <summary>
        /// RES-013 hybrid: reads and checks Resources/RegionMap3D/Res013MidBake.json (a <see cref="BakedMidJson"/>) and the atlas
        /// Resources/RegionMap3D/Res013MidBakeAtlas. Throws on anything missing or out of range, so the pilot never draws a wrong or empty card.
        /// </summary>
        internal static BakedMid LoadBakedMid()
        {
            var meta = Resources.Load<TextAsset>(BakedMidMetaResource);
            var atlas = Resources.Load<Texture2D>(BakedMidAtlasResource);
            if (!meta || !atlas)
                throw new InvalidOperationException("Missing RES-013 baked mid atlas: Assets/Resources/" + BakedMidMetaResource + ".json and "
                    + BakedMidAtlasResource + " (mainBakedMidPilot needs both)");
            BakedMidJson json;
            try { json = JsonUtility.FromJson<BakedMidJson>(meta.text); }
            catch (Exception e) { throw new InvalidOperationException("RES-013 baked mid atlas json is not valid: " + e.Message); }
            string where = "RES-013 baked mid atlas: ";
            if (json == null || json.columns < 4 || json.columns > 16 || atlas.width % json.columns != 0
                || json.rows == null || json.rows.Length != 3 || !(json.referenceRadius > 0f && json.referenceRadius <= 1f)
                || !(json.referenceHeight > 0f && json.referenceHeight <= 1f) || !(json.halfWidth > 0f && json.halfWidth <= 1f))
                throw new InvalidOperationException(where + "expected three elevation rows and valid atlas and reference dimensions");
            float previousElevation = -1f;
            float previousRowBottom = 1f;
            foreach (BakedMidRow row in json.rows)
            {
                if (row == null || !(row.elevation > previousElevation && row.elevation < 90f)
                    || !(row.uvBottom >= 0f && row.uvBottom < row.uvTop && row.uvTop <= previousRowBottom)
                    || !(row.bottom >= -1f && row.bottom <= 0f && row.top > 0f && row.top <= 1f))
                    throw new InvalidOperationException(where + "invalid elevation or row bounds");
                previousElevation = row.elevation;
                previousRowBottom = row.uvBottom;
            }
            return new BakedMid { Atlas = atlas, Layout = json };
        }

        /// <summary>
        /// Marks a meadow material as drawing the baked mid cards: binds the atlas and its layout, and sets the camera distances (m) between
        /// which each plant hands over from its 32 leaves to its card. Each plant takes its own distance in [from, to] by its fixed hash
        /// (the plant's variety channel, the same on its leaves and its card), so the handover never lines up as a ring.
        /// </summary>
        internal static void UseBakedMid(Material material, BakedMid mid, float from, float to)
        {
            material.SetTexture("_MeadowMidBake", mid.Atlas);
            BakedMidJson layout = mid.Layout;
            material.SetVector("_MeadowMidAtlas", new Vector4(layout.columns, layout.referenceRadius, layout.referenceHeight, layout.halfWidth));
            material.SetVector("_MeadowMidElevations", new Vector4(layout.rows[0].elevation, layout.rows[1].elevation, layout.rows[2].elevation, 0f));
            material.SetVector("_MeadowMidRow0", layout.rows[0].Bounds);
            material.SetVector("_MeadowMidRow1", layout.rows[1].Bounds);
            material.SetVector("_MeadowMidRow2", layout.rows[2].Bounds);
            material.SetVector("_MeadowMid", new Vector4(1f, from, to, 0f));
        }

        // Bounds of a plausible template. They only catch a wrong unit or a broken export; the leaf shapes are the asset's.
        private const int BladeMaxTriangles = 6000;
        private const float BladeMaxExtent = 3f;
        private const float BladeMaxHeight = 2.5f;
        private const float BladeMinTone = 0.5f;
        private const float BladeMaxTone = 1.5f;

        /// <summary>
        /// RES-013 candidate B: reads and checks Resources/RegionMap3D/Res013BladeGeometry (a TextAsset of
        /// {"near":{"vertices":[x,y,z,tone,...],"triangles":[i,j,k,...]},"wide":{...}}). Throws on anything wrong, so a pilot never silently
        /// plants boards, flat cards or garbage: missing asset, short or ragged arrays, non-finite or out-of-range values, indices off the
        /// vertex list, degenerate triangles, a template with nothing at its base, or a surface made twice (same three points, either
        /// order, whether by shared or by separate vertices).
        /// </summary>
        internal static BladeGeometry LoadBladeGeometry()
        {
            var asset = Resources.Load<TextAsset>(BladeGeometryResource);
            if (!asset)
                throw new InvalidOperationException("Missing RES-013 blade geometry: Assets/Resources/" + BladeGeometryResource + ".json (mainBladeGeometryPilot needs it)");
            BladeGeometryJson json;
            try { json = JsonUtility.FromJson<BladeGeometryJson>(asset.text); }
            catch (Exception e) { throw new InvalidOperationException("RES-013 blade geometry is not valid JSON: " + e.Message); }
            if (json == null) throw new InvalidOperationException("RES-013 blade geometry is empty");
            return new BladeGeometry { Near = CheckBladeTemplate("near", json.near), Wide = CheckBladeTemplate("wide", json.wide) };
        }

        private static BladeTemplate CheckBladeTemplate(string name, BladeMeshJson mesh)
        {
            string where = "RES-013 blade geometry '" + name + "': ";
            if (mesh == null || mesh.vertices == null || mesh.triangles == null)
                throw new InvalidOperationException(where + "vertices and triangles are required");
            if (mesh.vertices.Length < 12 || mesh.vertices.Length % 4 != 0)
                throw new InvalidOperationException(where + "vertices must be x, y, z, tone for at least three points (" + mesh.vertices.Length + " floats)");
            if (mesh.triangles.Length < 3 || mesh.triangles.Length % 3 != 0 || mesh.triangles.Length / 3 > BladeMaxTriangles)
                throw new InvalidOperationException(where + "triangles must be a multiple of 3 indices, at most " + BladeMaxTriangles + " triangles (" + mesh.triangles.Length + " indices)");
            int count = mesh.vertices.Length / 4;
            var vertices = new Vector4[count];
            var keys = new long[count];
            float minY = float.MaxValue, maxY = 0f;
            for (int v = 0; v < count; v++)
            {
                float x = mesh.vertices[v * 4], y = mesh.vertices[v * 4 + 1], z = mesh.vertices[v * 4 + 2], tone = mesh.vertices[v * 4 + 3];
                if (float.IsNaN(x + y + z + tone) || float.IsInfinity(x + y + z + tone))
                    throw new InvalidOperationException(where + "vertex " + v + " is not finite");
                if (Mathf.Abs(x) > BladeMaxExtent || Mathf.Abs(z) > BladeMaxExtent || y < -0.02f || y > BladeMaxHeight)
                    throw new InvalidOperationException(where + "vertex " + v + " (" + x + ", " + y + ", " + z + ") is outside radius x" + BladeMaxExtent + ", height 0-x" + BladeMaxHeight);
                if (tone < BladeMinTone || tone > BladeMaxTone)
                    throw new InvalidOperationException(where + "vertex " + v + " tone " + tone + " is outside " + BladeMinTone + "-" + BladeMaxTone);
                vertices[v] = new Vector4(x, y, z, tone);
                // 1/4000 grid: two vertices at the same place share a key, so a second surface on separate vertices is still found.
                keys[v] = ((long)Mathf.RoundToInt(x * 4000f) & 0x1FFFFF) | (((long)Mathf.RoundToInt(y * 4000f) & 0x1FFFFF) << 21)
                    | (((long)Mathf.RoundToInt(z * 4000f) & 0x1FFFFF) << 42);
                minY = Mathf.Min(minY, y);
                maxY = Mathf.Max(maxY, y);
            }
            if (minY > 0.05f) throw new InvalidOperationException(where + "nothing stands at the base (lowest y " + minY + "); y is up from a base origin");
            if (maxY < 0.3f) throw new InvalidOperationException(where + "tallest y is " + maxY + "; y is a multiple of the plant height");
            var seen = new HashSet<(long, long, long)>();
            for (int t = 0; t < mesh.triangles.Length; t += 3)
            {
                int a = mesh.triangles[t], b = mesh.triangles[t + 1], c = mesh.triangles[t + 2];
                if (a < 0 || b < 0 || c < 0 || a >= count || b >= count || c >= count)
                    throw new InvalidOperationException(where + "triangle " + t / 3 + " indexes outside the " + count + " vertices");
                Vector3 pa = vertices[a], pb = vertices[b], pc = vertices[c];
                if (Vector3.Cross(pb - pa, pc - pa).sqrMagnitude < 1e-12f)
                    throw new InvalidOperationException(where + "triangle " + t / 3 + " has no area");
                long ka = keys[a], kb = keys[b], kc = keys[c];
                if (ka > kb) (ka, kb) = (kb, ka);
                if (kb > kc) (kb, kc) = (kc, kb);
                if (ka > kb) (ka, kb) = (kb, ka);
                if (!seen.Add((ka, kb, kc)))
                    throw new InvalidOperationException(where + "triangle " + t / 3 + " repeats a surface already built (a double-sided copy is not needed: the material draws both sides)");
            }
            return new BladeTemplate { Vertices = vertices, Triangles = mesh.triangles, MaxY = maxY };
        }

        /// <summary>
        /// Emits the shared meadow projections on terrain that supplies its own planting positions. The boards of one plant run along
        /// the wind within 14 degrees of each other, set apart across the wind and slid along it, so no two boards of a plant cross at
        /// its root. Boards turned 45-90 degrees against each other at one root read as plus and X shapes on short grass and seen from
        /// above (2026-12-01, the user's report of cross-shaped grass on AlpineRiverReach); a shared wind field does not remove that cross.
        /// </summary>
        internal sealed class MeadowCurtainMesh
        {
            private static readonly float[] Stagger = { .16f, -.13f, .05f };
            private static readonly float[] Breadth = { 1f, .93f, 1.04f };
            private static readonly float[] Rise = { 1f, .92f, .96f };

            private readonly TileBuilder _builder = new TileBuilder();

            /// <summary>
            /// One middle-distance plant: two (near ring: three) near-parallel boards along <paramref name="yaw"/>, which is the shared wind
            /// field plus a small per-plant jitter.
            /// </summary>
            internal void Plant(Vector3 foot, Vector3 groundNormal, Vector2 slope, Color32 color,
                float yaw, float width, float height, int variant, bool detail, int accentTile = 2)
            {
                var root = new Vector4(foot.x, foot.y, foot.z, detail ? DetailLayer : 0);
                // accentTile 2 は淡い枯れ草（白い穂先）を含む。本編の草原は既定の2のまま、環境パッケージは混入率で絞る。
                AddSward(foot, root, color, groundNormal, slope, yaw, width, height, detail ? 3 : 2, variant, accentTile, variant);
            }

            /// <summary>
            /// One near-field plant of the continuous meadow: three near-parallel boards (primary, pale accent, upright tile) along
            /// <paramref name="windAngle"/>, the shared wind field plus a small per-plant jitter. <paramref name="width"/> should be
            /// about 2.2-2.8x the planting spacing so the boards of neighbouring plants overlap into one sward.
            /// </summary>
            internal void PlantColony(Vector3 foot, Vector3 groundNormal, Vector2 slope, Color32 color,
                float windAngle, float width, float height, int primaryTile, int accentTile)
            {
                var root = new Vector4(foot.x, foot.y, foot.z, DetailLayer);
                AddSward(foot, root, color, groundNormal, slope, windAngle, width, height, 3, primaryTile, accentTile, 3);
            }

            private void AddSward(Vector3 foot, Vector4 root, Color32 color, Vector3 groundNormal, Vector2 slope, float angle,
                float width, float height, int boards, int tileA, int tileB, int tileC)
            {
                float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                // Boards stand apart across the wind so a plant covers most of the planting spacing (width is about 2.5 spacings,
                // and parallel boards on one line leave stripes of bare ground between rows), and each turns at most 14 degrees
                // and slides along the wind on its own, so rows of plants never line up into brick courses.
                float depth = width * (boards == 2 ? .26f : .16f);
                int hx = Mathf.RoundToInt(foot.x * 53f), hz = Mathf.RoundToInt(foot.z * 53f);
                for (int k = 0; k < boards; k++)
                {
                    float d = (k - (boards - 1) * .5f + (RegionNoise.Hash01(hx, hz, 7001u + (uint)k) - .5f) * .3f) * depth;
                    float s = (Stagger[k] + (RegionNoise.Hash01(hx, hz, 7101u + (uint)k) - .5f) * .4f) * width;
                    float turn = angle + (RegionNoise.Hash01(hx, hz, 7201u + (uint)k) - .5f) * .48f;
                    // Uneven heights keep the tops of neighbouring boards from forming one flat hedge line.
                    float rise = Rise[k] * Mathf.Lerp(.82f, 1.16f, RegionNoise.Hash01(hx, hz, 7301u + (uint)k));
                    float dx = cos * s - sin * d, dz = sin * s + cos * d;
                    var at = foot + new Vector3(dx, slope.x * dx + slope.y * dz, dz);
                    int tile = k == 0 ? tileA : k == 1 ? tileB : tileC;
                    _builder.AddWideCurtain(at, root, color, groundNormal, slope, angle, turn, width * Breadth[k], height * rise, .30f, tile);
                }
            }

            /// <summary>Curved 3D fine blades around a foot (the near-camera fuzz of the short meadow), leaning along the wind.</summary>
            internal void PlantAccentBlades(Vector3 foot, Vector3 groundNormal, Vector2 slope, float growth, float sun,
                float size, float windAngle, int ix, int iz, uint salt, float spacing, float heightScale, bool nearSwardOnly = false)
            {
                _builder.AddCloseAccentBlades(foot, groundNormal, slope, growth, sun, size, 0f, windAngle, ix, iz, salt, spacing, heightScale,
                    nearSwardOnly ? NearSwardBladeLayer : ShortGrassLayer);
            }

            /// <summary>
            /// RES-013 candidate B: one plant of leaf geometry (see <see cref="TileBuilder.AddBladeGeometry"/>). <paramref name="wideTier"/>
            /// picks the root layer 0 (the 1 m planting grid, drawn from the shader's wide band) rather than the near layer 1.
            /// Returns the triangles added.
            /// </summary>
            internal int PlantBladeGeometry(BladeTemplate template, Vector3 foot, Vector3 groundNormal, Vector2 slope, Color32 color,
                float windAngle, float yawSpread, float radius, float height, bool mirror, bool wideTier) =>
                _builder.AddBladeGeometry(template, foot, groundNormal, slope, color, windAngle, yawSpread, radius, height, mirror, wideTier);

            /// <summary>RES-013 hybrid: the baked mid card of one near plant (see <see cref="TileBuilder.AddBakedMidCard"/>). Two triangles.</summary>
            internal int PlantBakedMid(Vector3 foot, Vector3 groundNormal, Color32 color, float yaw, bool mirror, float radius, float height) =>
                _builder.AddBakedMidCard(foot, groundNormal, color, yaw, mirror, radius, height);

            internal void PlantRouteEdgeLeaves(Vector3 foot, Vector3 groundNormal, Vector2 slope, Color32 color,
                float yaw, float width, float height)
            {
                // The regular detail layer keeps these leaves through the near-sward blade transition.
                var root = new Vector4(foot.x, foot.y, foot.z, DetailLayer);
                int first = _builder._vertices.Count;
                _builder.AddFineLeaves(foot, root, color, slope, false, width, height, 24, yaw,
                    Mathf.RoundToInt(foot.x * 81f), Mathf.RoundToInt(foot.z * 81f), 25231u, routeEdge: true);
                for (int i = first; i < _builder._vertices.Count; i++)
                    _builder._surfaceNormals.Add(groundNormal);
            }

            internal Mesh ToMesh(string name)
            {
                if (_builder._indices.Count == 0) return null;
                var mesh = new Mesh { name = name, indexFormat = _builder._vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(_builder._vertices);
                mesh.SetNormals(_builder._surfaceNormals);
                mesh.SetColors(_builder._colors);
                mesh.SetUVs(0, _builder._bladeData);
                mesh.SetUVs(1, _builder._tussockData);
                mesh.SetTriangles(_builder._indices, 0);
                mesh.UploadMeshData(true);
                return mesh;
            }
        }

        private static bool HasGrassland(RegionData data, float gridX, float gridZ, float span)
        {
            int n = data.Resolution;
            int lastX = Mathf.Min(n - 1, Mathf.CeilToInt(gridX + span));
            int lastZ = Mathf.Min(n - 1, Mathf.CeilToInt(gridZ + span));
            int firstX = Mathf.Max(0, Mathf.FloorToInt(gridX));
            for (int z = Mathf.Max(0, Mathf.FloorToInt(gridZ)); z <= lastZ; z++)
            for (int x = firstX; x <= lastX; x++)
                if (data.Biome[x + z * n] == RegionBiome.Grassland) return true;
            return false;
        }

        /// <summary>
        /// Builds one tile's vertex lists without touching Unity objects, so streamed tiles can run on worker threads.
        /// The main thread turns the lists into a Mesh in <see cref="CreateTile"/>.
        /// </summary>
        private sealed class TileBuilder
        {
            internal readonly List<Vector3> _vertices = new List<Vector3>();
            internal readonly List<Vector3> _surfaceNormals = new List<Vector3>();
            internal readonly List<Vector4> _bladeData = new List<Vector4>();
            internal readonly List<Vector3> _tussockData = new List<Vector3>();
            internal readonly List<Color32> _colors = new List<Color32>();
            internal readonly List<int> _indices = new List<int>();
            internal RegionGrasslandStyle Style;
            internal bool ColonySurface, ColonyMiddle;
            private Vector4[] _tussockFrames;
            private RegionPropProofSlice _props;

            internal void Reset(RegionGrasslandStyle style, Vector4[] tussockFrames, RegionPropProofSlice props)
            {
                Style = style;
                _tussockFrames = tussockFrames;
                _props = props;
                ColonySurface = ColonyMiddle = false;
            }

            internal bool Build(Vector3Int key, RegionLookPart part, double originEast, double originSouth, float cell)
            {
                _vertices.Clear();
                _surfaceNormals.Clear();
                _bladeData.Clear();
                _tussockData.Clear();
                _colors.Clear();
                _indices.Clear();
                RegionData data = part.Data;
                int layer = key.z;
                int tileSize = TileMetres(layer);
                RegionGrasslandStyle style = Style;
                bool colonies = style == RegionGrasslandStyle.Colonies;
                bool tussocks = UsesTussocks(style);
                bool continuous = HasCanopy(style);
                bool overlap = continuous || style == RegionGrasslandStyle.Overlapping;
                bool shortGrass = layer == ShortGrassLayer;
                bool distant = layer == DistantLayer;
                bool colonySurface = colonies && distant;
                bool colonyMiddle = colonies && layer == 0;
                int count = distant ? 27 : shortGrass ? (overlap ? 73 : 80) : layer == 1 ? 44 : 20;
                if (tussocks)
                    count = layer switch { ShortGrassLayer => 62, 1 => 32, DistantLayer => colonySurface ? 21 : 25, _ => 17 };
                int blades = layer == 1 ? 7 : 3;
                if (continuous && shortGrass) blades = 4;
                if (style == RegionGrasslandStyle.Denser && layer != 0) blades += shortGrass ? 3 : 5;
                uint salt = unchecked((uint)data.Spec.Seed * 2654435761u + 6947u + (uint)layer * 1124u);
                float east = key.x * (float)tileSize, south = key.y * (float)tileSize;
                float localX = (float)(east - originEast), localZ = (float)(south - originSouth);
                float firstX = part.Positions[0], firstZ = part.Positions[2];
                if (!HasGrassland(data, (localX - firstX) / cell, (localZ - firstZ) / cell, tileSize / cell))
                    return false;
                int n = data.Resolution;
                var props = _props;
                float trailEast = (float)(originEast + (props?.CratesCenterX ?? 0f));
                float trailSouth = (float)(originSouth + (props?.CratesCenterZ ?? 0f));
                if (colonies)
                {
                    BuildColonies(part, layer, tileSize, east, south, localX, localZ, firstX, firstZ, cell, n, salt,
                        props, trailEast, trailSouth);
                    ColonySurface = colonySurface;
                    ColonyMiddle = false;
                    return _indices.Count != 0;
                }
                if (layer == MeadowRibbonLayer)
                {
                    // Nearby meadow ribbons share the roots of layer zero, without extending the dense detail ring.
                    Plant(17, unchecked(salt - MeadowRibbonLayer * 1124u), false, true);
                    ColonySurface = false;
                    ColonyMiddle = false;
                    return _indices.Count != 0;
                }

                if (colonySurface) BuildColonySurface(part, localX, localZ, cell, tileSize, props);
                if (colonyMiddle) Plant(14, salt + 37u, true);
                Plant(count, salt, false);

                ColonySurface = colonySurface;
                ColonyMiddle = colonyMiddle;
                return _indices.Count != 0;

                void BuildColonies(RegionLookPart lookPart, int targetLayer, int sizeM, float tileEast, float tileSouth,
                    float offX, float offZ, float originX, float originZ, float gridCell, int res, uint baseSalt,
                    RegionPropProofSlice sliceProps, float tEast, float tSouth)
                {
                    if (targetLayer == DistantLayer)
                    {
                        BuildColonySurface(lookPart, offX, offZ, gridCell, sizeM, sliceProps);
                        PlantColonyCurtains(22, baseSalt, targetLayer);
                        return;
                    }
                    if (targetLayer == ShortGrassLayer)
                    {
                        PlantColonyAccents(22, baseSalt);
                        return;
                    }
                    int gridCells = targetLayer == DetailLayer ? 21 : 11;
                    if (targetLayer == DistantLayer) gridCells = 18;
                    PlantColonyCurtains(gridCells, baseSalt, targetLayer);

                    void PlantColonyCurtains(int cells, uint plantSalt, int cLayer)
                    {
                        float spacing = (float)sizeM / cells;
                        for (int j = 0; j < cells; j++)
                        for (int i = 0; i < cells; i++)
                        {
                            int ix = key.x * cells + i, iz = key.y * cells + j;
                            float jScale = cLayer == DetailLayer ? 0.80f : 1.0f;
                            float jInset = 0.5f * (1f - jScale);
                            float x = (i + jInset + jScale * RegionNoise.Hash01(ix, iz, plantSalt)) * spacing;
                            float z = (j + jInset + jScale * RegionNoise.Hash01(ix, iz, plantSalt + 1)) * spacing;
                            float px = offX + x, pz = offZ + z;
                            float gx = (px - originX) / gridCell, gz = (pz - originZ) / gridCell;
                            if (gx < 0f || gz < 0f || gx >= res - 1 || gz >= res - 1) continue;
                            int v = Mathf.RoundToInt(gx) + Mathf.RoundToInt(gz) * res;
                            if (data.Biome[v] != RegionBiome.Grassland || data.Height[v] <= 0f || data.LakeDepth[v] > 0f ||
                                (data.WaterCoverage?[v] ?? 0f) > 0.24f || (data.StructureCoverage?[v] ?? 0f) > 0.12f)
                                continue;
                            float normalY = lookPart.Normals[3 * v + 1];
                            float moisture = Mathf.Clamp01((data.Moisture[v] - 0.14f) / 0.46f);
                            float growth = Growth(tileEast + x, tileSouth + z, moisture, RegionGrasslandStyle.Colonies);
                            float trail = sliceProps != null ? Trail(tileEast + x - tEast, tileSouth + z - tSouth) : 0f;
                            float shoulder = sliceProps != null ? TrailShoulder(tileEast + x - tEast, tileSouth + z - tSouth) : 0f;
                            if (cLayer == DetailLayer ? trail > 0.10f : (trail > 0.02f || shoulder > 0.35f)) continue;
                            float baseCover = cLayer == DistantLayer ? 0.94f : Mathf.Lerp(0.86f, 0.99f, growth);
                            float cover = baseCover * RegionNoise.Smooth(0.74f, 0.96f, normalY);
                            if (RegionNoise.Hash01(ix, iz, plantSalt + 2) >= cover) continue;
                            if (sliceProps != null && Mathf.Abs(tileEast + x - tEast) < 9f && Mathf.Abs(tileSouth + z - tSouth) < 7f &&
                                OnRock(sliceProps, px, pz)) continue;
                            if (!lookPart.TryGridHeight(px, pz, (int)gx + (int)gz * (res - 1), out float height)) continue;

                            float size = RegionNoise.Hash01(ix, iz, plantSalt + 3);
                            float variantPick = RegionNoise.Hash01(ix, iz, plantSalt + 8);
                            float windWave = Noise((tileEast + x) / 28f + 11f, (tileSouth + z) / 23f - 7f) - 0.5f;
                            float angleJitter = cLayer == DetailLayer ? 0.24f : (cLayer == 0 ? 0.56f : 0.46f);
                            float windAngle = BaseWindAngle + windWave * 0.42f + (RegionNoise.Hash01(ix, iz, plantSalt + 9) - 0.5f) * angleJitter;
                            var slope = new Vector2(-lookPart.Normals[3 * v], lookPart.Normals[3 * v + 2]) / normalY;
                            Vector3 groundNormal = new Vector3(lookPart.Normals[3 * v], normalY, -lookPart.Normals[3 * v + 2]);
                            var foot = new Vector3(x, height - 0.065f, -z);
                            var root = new Vector4(foot.x, foot.y, foot.z, cLayer);
                            var light = new Color32((byte)(255 * growth), (byte)(255 * size), (byte)(255 * lookPart.Sun[v]), (byte)(255 * moisture));
                            float trailScale = Mathf.Lerp(1f, 0.30f, shoulder);
                            float trailWidthScale = Mathf.Lerp(1f, 0.52f, shoulder);

                            if (cLayer == DetailLayer)
                            {
                                float w = Mathf.Lerp(1.65f, 2.18f, size) * trailWidthScale;
                                float h = Mathf.Lerp(0.56f, 0.92f, 0.55f * growth + 0.45f * size) * trailScale;
                                int primaryTile = (growth > 0.52f || variantPick > 0.58f) ? 1 : 0;
                                AddWideCurtain(foot, root, light, groundNormal, slope, windAngle, windAngle - 0.80f, w, h, 0.24f, primaryTile);
                                AddWideCurtain(foot, root, light, groundNormal, slope, windAngle, windAngle + 0.12f, w * 0.96f, h * 0.92f, 0.28f, 2);
                                AddWideCurtain(foot, root, light, groundNormal, slope, windAngle, windAngle + 0.82f, w * 1.04f, h * 0.95f, 0.44f, 3);
                            }
                            else if (cLayer == 0)
                            {
                                float w = Mathf.Lerp(2.90f, 3.85f, size) * trailWidthScale;
                                float h = Mathf.Lerp(0.54f, 0.88f, 0.55f * growth + 0.45f * size) * trailScale;
                                int tileA = variantPick > 0.52f ? 1 : 0;
                                AddWideCurtain(foot, root, light, groundNormal, slope, windAngle, windAngle - 0.48f, w, h, 0.58f, 3);
                                AddWideCurtain(foot, root, light, groundNormal, slope, windAngle, windAngle + 0.44f, w * 0.96f, h * 1.02f, 0.32f, tileA);
                            }
                            else
                            {
                                float w = Mathf.Lerp(6.20f, 8.40f, size);
                                float h = Mathf.Lerp(0.62f, 1.04f, 0.60f * growth + 0.40f * size);
                                int tileB = variantPick > 0.48f ? 1 : 0;
                                AddWideCurtain(foot, root, light, groundNormal, slope, windAngle, windAngle - 0.44f, w, h, 0.64f, 3);
                                AddWideCurtain(foot, root, light, groundNormal, slope, windAngle, windAngle + 0.40f, w * 0.94f, h * 1.04f, 0.36f, tileB);
                            }
                        }
                    }

                    void PlantColonyAccents(int cells, uint plantSalt)
                    {
                        float spacing = (float)sizeM / cells;
                        for (int j = 0; j < cells; j++)
                        for (int i = 0; i < cells; i++)
                        {
                            int ix = key.x * cells + i, iz = key.y * cells + j;
                            float x = (i + RegionNoise.Hash01(ix, iz, plantSalt)) * spacing;
                            float z = (j + RegionNoise.Hash01(ix, iz, plantSalt + 1)) * spacing;
                            float px = offX + x, pz = offZ + z;
                            float gx = (px - originX) / gridCell, gz = (pz - originZ) / gridCell;
                            if (gx < 0f || gz < 0f || gx >= res - 1 || gz >= res - 1) continue;
                            int v = Mathf.RoundToInt(gx) + Mathf.RoundToInt(gz) * res;
                            if (data.Biome[v] != RegionBiome.Grassland || data.Height[v] <= 0f || data.LakeDepth[v] > 0f ||
                                (data.WaterCoverage?[v] ?? 0f) > 0.24f || (data.StructureCoverage?[v] ?? 0f) > 0.12f)
                                continue;
                            float normalY = lookPart.Normals[3 * v + 1];
                            float moisture = Mathf.Clamp01((data.Moisture[v] - 0.14f) / 0.46f);
                            float growth = Growth(tileEast + x, tileSouth + z, moisture, RegionGrasslandStyle.Colonies);
                            float trail = sliceProps != null ? Trail(tileEast + x - tEast, tileSouth + z - tSouth) : 0f;
                            if (trail > 0.10f) continue;
                            float shoulder = sliceProps != null ? TrailShoulder(tileEast + x - tEast, tileSouth + z - tSouth) : 0f;
                            float cover = Mathf.Lerp(0.84f, 0.98f, growth) * RegionNoise.Smooth(0.75f, 0.96f, normalY);
                            if (RegionNoise.Hash01(ix, iz, plantSalt + 2) >= cover) continue;
                            if (sliceProps != null && Mathf.Abs(tileEast + x - tEast) < 9f && Mathf.Abs(tileSouth + z - tSouth) < 7f &&
                                OnRock(sliceProps, px, pz)) continue;
                            if (!lookPart.TryGridHeight(px, pz, (int)gx + (int)gz * (res - 1), out float height)) continue;

                            float size = RegionNoise.Hash01(ix, iz, plantSalt + 3);
                            float windWave = Noise((tileEast + x) / 28f + 11f, (tileSouth + z) / 23f - 7f) - 0.5f;
                            float windAngle = BaseWindAngle + windWave * 0.42f;
                            var slope = new Vector2(-lookPart.Normals[3 * v], lookPart.Normals[3 * v + 2]) / normalY;
                            Vector3 groundNormal = new Vector3(lookPart.Normals[3 * v], normalY, -lookPart.Normals[3 * v + 2]);
                            var foot = new Vector3(x, height - 0.045f, -z);
                            AddCloseAccentBlades(foot, groundNormal, slope, growth, lookPart.Sun[v], size, shoulder, windAngle, ix, iz, plantSalt, spacing);
                        }
                    }
                }

                void Plant(int cells, uint plantSalt, bool understory, bool volume = false)
                {
                    float spacing = (float)tileSize / cells;
                    bool grouped = (colonyMiddle || volume) && !understory;
                    // High crowns can cross their source cell. Draw each root only in the tile it lands in.
                    int border = grouped ? 1 : 0;
                    float jitter = grouped ? 2.15f : understory ? 0.5f : 1f;
                    float inset = (1f - jitter) * 0.5f;
                    for (int j = -border; j < cells + border; j++)
                    for (int i = -border; i < cells + border; i++)
                    {
                        int ix = key.x * cells + i, iz = key.y * cells + j;
                        float x = (i + inset + jitter * RegionNoise.Hash01(ix, iz, plantSalt)) * spacing;
                        float z = (j + inset + jitter * RegionNoise.Hash01(ix, iz, plantSalt + 1)) * spacing;
                        if (grouped && (x < 0f || z < 0f || x >= tileSize || z >= tileSize)) continue;
                        float px = localX + x, pz = localZ + z;
                        float gx = (px - firstX) / cell, gz = (pz - firstZ) / cell;
                        if (gx < 0f || gz < 0f || gx >= n - 1 || gz >= n - 1) continue;
                        int v = Mathf.RoundToInt(gx) + Mathf.RoundToInt(gz) * n;
                        if (data.Biome[v] != RegionBiome.Grassland || data.Height[v] <= 0f || data.LakeDepth[v] > 0f ||
                            (data.WaterCoverage?[v] ?? 0f) > 0.24f || (data.StructureCoverage?[v] ?? 0f) > 0.12f)
                            continue;
                        float normalY = part.Normals[3 * v + 1];
                        float moisture = Mathf.Clamp01((data.Moisture[v] - 0.14f) / 0.46f);
                        float growth = Growth(east + x, south + z, moisture, style);
                        float trail = props != null ? Trail(east + x - trailEast, south + z - trailSouth) : 0f;
                        float tuft = (colonyMiddle || volume) ? Noise((east + x) / 2.65f + 31f, (south + z) / 2.1f - 16f) : 0f;
                        float coverage = shortGrass && overlap ? Mathf.Lerp(0.90f, 0.995f, growth)
                            : Mathf.Lerp(shortGrass ? 0.76f : 0.47f, 0.98f, growth);
                        if (tussocks && !shortGrass) coverage = colonySurface ? 0.99f : Mathf.Lerp(0.69f, 0.995f, growth);
                        if (grouped) coverage *= Mathf.Lerp(0.32f, 0.83f, RegionNoise.Smooth(0.30f, 0.72f, tuft));
                        if (understory) coverage = 1f;
                        float cover = coverage * RegionNoise.Smooth(0.76f, 0.96f, normalY) * (1f - trail);
                        if (RegionNoise.Hash01(ix, iz, plantSalt + 2) >= cover) continue;
                        if (props != null && Mathf.Abs(east + x - trailEast) < 9f && Mathf.Abs(south + z - trailSouth) < 7f &&
                            OnRock(props, px, pz)) continue;
                        if (!part.TryGridHeight(px, pz, (int)gx + (int)gz * (n - 1), out float height)) continue;
                        float size = RegionNoise.Hash01(ix, iz, plantSalt + 3);
                        var foot = new Vector3(x, height - 0.025f, -z);
                        float tuftAngle = 6.2831853f * RegionNoise.Hash01(ix, iz, plantSalt + 9);
                        if (tussocks)
                        {
                            var slope = new Vector2(-part.Normals[3 * v], part.Normals[3 * v + 2]) / normalY;
                            if (understory)
                            {
                                // The visible alpha footprint covers a fraction of an atlas frame, so the frames overlap widely.
                                var light = new Color32((byte)(255 * growth), (byte)(255 * size), (byte)(255 * part.Sun[v]), (byte)(255 * moisture));
                                AddTussockTop(foot, new Vector4(foot.x, foot.y, foot.z, layer), light, layer, slope, 1, tuftAngle,
                                    Mathf.Lerp(3.50f, 4.05f, size), Mathf.Lerp(0.36f, 0.58f, 0.5f * growth + 0.5f * tuft), UnderstoryProjection);
                                continue;
                            }
                            bool bundleAtRoot = grouped && tuft > 0.37f && RegionNoise.Hash01(ix, iz, plantSalt + 13) > 0.18f;
                            if (volume)
                            {
                                if (bundleAtRoot)
                                    AddMeadowRibbons(foot, slope, growth, part.Sun[v], size, tuft, trail, tuftAngle, ix, iz, plantSalt);
                                continue;
                            }
                            if (!colonyMiddle) tuft = Noise((east + x) / 2.65f + 31f, (south + z) / 2.1f - 16f);
                            bool meshLeaves = layer == 1 || (style == RegionGrasslandStyle.TussockGeometry && shortGrass);
                            bool denseCrown = layer == 1 && style != RegionGrasslandStyle.TussockGeometry && tuft > 0.38f;
                            if (colonySurface)
                            {
                                float alongSlope = slope.sqrMagnitude > 0.015f ? Mathf.Atan2(slope.x, -slope.y) : -0.64f;
                                tuftAngle = alongSlope + (size - 0.5f) * 1.5f;
                            }
                            AddTussock(foot, slope, layer, growth, part.Sun[v], trail, size, tuft, tuftAngle,
                                RegionNoise.Hash01(ix, iz, plantSalt + 8), meshLeaves, denseCrown, ix, iz, plantSalt,
                                colonies && (layer == 0 || distant) ? moisture : 0f, colonySurface, bundleAtRoot);
                            if (colonySurface)
                            {
                                Vector3 normal = new Vector3(part.Normals[3 * v], normalY, -part.Normals[3 * v + 2]);
                                while (_surfaceNormals.Count < _vertices.Count) _surfaceNormals.Add(normal);
                            }
                            continue;
                        }
                        float bladeHeight = shortGrass ? Mathf.Lerp(0.085f, 0.18f, growth) : Mathf.Lerp(0.14f, 0.42f, growth);
                        if (distant) bladeHeight = Mathf.Lerp(0.18f, 0.72f, growth);
                        bladeHeight *= Mathf.Lerp(0.58f, 1.45f, size) * (1f - trail * 0.72f);
                        for (int b = 0; b < blades; b++)
                        {
                            uint bladeSalt = plantSalt + (uint)(11 + 7 * b);
                            float variation = RegionNoise.Hash01(ix, iz, bladeSalt);
                            float azimuth = 6.2831853f * RegionNoise.Hash01(ix, iz, bladeSalt + 1);
                            if (overlap) azimuth = tuftAngle + (b + 0.55f * variation) * (6.2831853f / blades);
                            float length = bladeHeight * Mathf.Lerp(0.60f, 1.36f, variation);
                            float width = distant ? Mathf.Lerp(0.28f, 0.68f, growth)
                                : shortGrass ? (continuous ? 0.032f : overlap ? 0.053f : 0.022f) : layer == 1 ? 0.019f : 0.066f;
                            float spread = distant ? 2.15f : shortGrass && overlap ? Mathf.Lerp(3.6f, 2.4f, growth)
                                : overlap ? 1.15f : 0.68f;
                            bool dry = layer == 1 && variation > 0.958f;
                            var along = new Vector3(Mathf.Cos(azimuth), 0f, Mathf.Sin(azimuth));
                            Vector3 offset = along * (spacing * (variation - 0.5f) * 0.86f);
                            offset.y = (-part.Normals[3 * v] * offset.x + part.Normals[3 * v + 2] * offset.z) / normalY;
                            AddBlade(foot + offset, along,
                                dry ? Mathf.Min(0.79f, 0.22f + length * 1.1f) : length, width * (dry ? 0.31f : 0.65f + 0.62f * variation),
                                growth, variation, part.Sun[v], layer, dry, spread);
                        }
                    }
                }
            }

            private void BuildColonySurface(RegionLookPart part, float localX, float localZ, float cell, int tileSize,
                RegionPropProofSlice props)
            {
                RegionData data = part.Data;
                int n = data.Resolution;
                int side = tileSize / ColonySpacing + 1;
                // The tiles share edge samples. Sample the actual triangles to keep the turf on the terrain.
                for (int j = 0; j < side; j++)
                for (int i = 0; i < side; i++)
                {
                    float x = i * ColonySpacing, z = j * ColonySpacing;
                    float px = localX + x, pz = localZ + z;
                    float gx = (px - part.Positions[0]) / cell, gz = (pz - part.Positions[2]) / cell;
                    var normal = Vector3.zero;
                    var surface = new Color32(0, 0, 0, 0);
                    float height = 0f;
                    if (gx >= 0f && gz >= 0f && gx <= n - 1 && gz <= n - 1)
                    {
                        int ix = Mathf.Min((int)gx, n - 2), iz = Mathf.Min((int)gz, n - 2);
                        if (part.TryGridHeight(px, pz, ix + iz * (n - 1), out height))
                        {
                            int v = Mathf.RoundToInt(gx) + Mathf.RoundToInt(gz) * n;
                            normal = new Vector3(part.Normals[3 * v], part.Normals[3 * v + 1], -part.Normals[3 * v + 2]);
                            float land = data.Biome[v] == RegionBiome.Grassland && data.Height[v] > 0f && data.LakeDepth[v] <= 0f &&
                                (data.WaterCoverage?[v] ?? 0f) <= 0.24f && (data.StructureCoverage?[v] ?? 0f) <= 0.12f
                                ? RegionNoise.Smooth(0.78f, 0.97f, normal.y) : 0f;
                            float moisture = Mathf.Clamp01((data.Moisture[v] - 0.14f) / 0.46f);
                            if (props != null && Mathf.Abs(px - props.CratesCenterX) < 9f &&
                                Mathf.Abs(pz - props.CratesCenterZ) < 7f && OnRock(props, px, pz)) land = 0f;
                            surface = new Color32((byte)(255 * moisture), (byte)(255 * land), (byte)(255 * part.Sun[v]), 0);
                        }
                    }
                    var root = new Vector4(x, height, -z, DistantLayer);
                    AddTussockVertex(new Vector3(x, height, -z), root, surface, new Vector3(0f, 0f, 3f));
                    _surfaceNormals.Add(normal);
                }

                for (int j = 0; j < side - 1; j++)
                for (int i = 0; i < side - 1; i++)
                {
                    int a = i + j * side;
                    AddColonyTriangle(a, a + 1, a + side);
                    AddColonyTriangle(a + 1, a + side + 1, a + side);
                }
            }

            private void AddColonyTriangle(int a, int b, int c)
            {
                if (_surfaceNormals[a].y <= 0f || _surfaceNormals[b].y <= 0f || _surfaceNormals[c].y <= 0f ||
                    (_colors[a].g == 0 && _colors[b].g == 0 && _colors[c].g == 0)) return;
                _indices.Add(a);
                _indices.Add(b);
                _indices.Add(c);
            }

            private void AddTussock(Vector3 foot, Vector2 slope, int layer, float growth, float sun, float trail,
                float size, float colony, float yaw, float variantPick, bool meshLeaves, bool denseCrown, int ix, int iz, uint salt,
                float moisture, bool colonySurface, bool bundleAtRoot)
            {
                bool low = layer == ShortGrassLayer;
                float crown = Mathf.Lerp(0.73f, 1.28f, size);
                float height = layer switch
                {
                    ShortGrassLayer => Mathf.Lerp(0.24f, 0.37f, growth),
                    1 => Mathf.Lerp(0.32f, 0.97f, RegionNoise.Smooth(0.27f, 0.73f, 0.44f * growth + 0.56f * colony)),
                    DistantLayer => Mathf.Lerp(0.48f, 1.69f, 0.62f * growth + 0.38f * colony),
                    _ => Mathf.Lerp(0.40f, 1.18f, 0.55f * growth + 0.45f * colony),
                };
                height *= crown * (1f - trail * 0.72f);
                float width = layer switch { ShortGrassLayer => 0.86f, 1 => 0.94f, DistantLayer => 3.48f, _ => 1.83f };
                if (colonySurface)
                {
                    height = Mathf.Lerp(0.70f, 0.87f, size);
                    width = 5.36f;
                }
                width *= Mathf.Lerp(0.87f, 1.15f, size) * (1f - trail * 0.72f);
                int variant = variantPick < 0.65f ? 1
                    : variantPick < 0.94f || low || layer == DistantLayer ? 0 : variantPick < 0.97f ? 2 : 3;
                var light = new Color32((byte)(255 * growth), (byte)(255 * size), (byte)(255 * sun), (byte)(255 * moisture));
                var root = new Vector4(foot.x, foot.y, foot.z, layer);
                if (meshLeaves)
                {
                    int leaves = low ? 18 : Mathf.RoundToInt(Mathf.Lerp(14f, 25f, colony));
                    AddFineLeaves(foot, root, light, slope, low, width, height, leaves - (denseCrown ? 5 : 0), yaw, ix, iz, salt);
                    if (!denseCrown) return;
                    // The dense scan supplies the inner foliage; the curved ribbons keep the outline three-dimensional.
                    variant = 2;
                    width *= 0.86f;
                    height *= 0.94f;
                }
                else if (colonySurface)
                {
                    // Two inclined crowns use the same four triangles as the old top fan.
                    AddInclinedCrown(foot, root, light, slope, 1, yaw + 0.35f * variantPick, 1.20f * width, 0.96f * height);
                    AddInclinedCrown(foot, root, light, slope, variant, yaw + Mathf.Lerp(1.04f, 1.61f, variantPick),
                        1.06f * width, 1.63f * height);
                }
                else AddTussockTop(foot, root, light, layer, slope, variant, yaw, width, height,
                    bundleAtRoot ? CrownWithRibbons : 2f);

                if (low) return;

                int sides = layer == DistantLayer ? 1 : 2;
                for (int face = 0; face < sides; face++)
                {
                    float angle = yaw + face * Mathf.PI * 0.5f;
                    float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                    var across = new Vector3(cos, slope.x * cos + slope.y * sin, sin) * (width * 0.5f);
                    var lean = new Vector3(-sin * 0.32f, 1f, cos * 0.32f) * height;
                    float sideProjection = bundleAtRoot && variant == 1 ? MeadowSideProjection : 1f;
                    Vector3 basePoint = foot - Vector3.up * (height * 0.115f);
                    Vector4 f = _tussockFrames[variant * 3 + face];
                    Vector3 left = basePoint + across * (2f * f.x - 1f);
                    Vector3 right = basePoint + across * (2f * f.z - 1f);
                    int first = _vertices.Count;
                    AddTussockVertex(left + lean * f.y, root, light, AtlasUv(face, variant, f.x, f.y, sideProjection));
                    AddTussockVertex(right + lean * f.y, root, light, AtlasUv(face, variant, f.z, f.y, sideProjection));
                    AddTussockVertex(left + lean * f.w, root, light, AtlasUv(face, variant, f.x, f.w, sideProjection));
                    AddTussockVertex(right + lean * f.w, root, light, AtlasUv(face, variant, f.z, f.w, sideProjection));
                    AddQuad(first);
                }
            }

            private void AddInclinedCrown(Vector3 foot, Vector4 root, Color32 light, Vector2 slope,
                int variant, float yaw, float width, float rise)
            {
                const int face = 2;
                Vector4 frame = _tussockFrames[variant * 3 + face];
                float cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw);
                var across = new Vector3(cos, slope.x * cos + slope.y * sin, sin) * (width * 0.5f);
                var along = new Vector3(-sin, slope.y * cos - slope.x * sin, cos) * (width * 0.47f);
                Vector3 left = foot + across * (2f * frame.x - 1f);
                Vector3 right = foot + across * (2f * frame.z - 1f);
                Vector3 lower = along * (2f * frame.y - 1f) + Vector3.up * (0.05f * rise);
                Vector3 upper = along * (2f * frame.w - 1f) + Vector3.up * rise;
                int first = _vertices.Count;
                AddTussockVertex(left + lower, root, light, AtlasUv(face, variant, frame.x, frame.y, InclinedCrownProjection));
                AddTussockVertex(right + lower, root, light, AtlasUv(face, variant, frame.z, frame.y, InclinedCrownProjection));
                AddTussockVertex(left + upper, root, light, AtlasUv(face, variant, frame.x, frame.w, InclinedCrownProjection));
                AddTussockVertex(right + upper, root, light, AtlasUv(face, variant, frame.z, frame.w, InclinedCrownProjection));
                AddQuad(first);
            }

            private void AddTussockTop(Vector3 foot, Vector4 root, Color32 light, int layer, Vector2 slope,
                int variant, float yaw, float width, float height, float projection = 2f)
            {
                const int face = 2;
                Vector4 f = _tussockFrames[variant * 3 + face];
                float cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw);
                var across = new Vector3(cos, slope.x * cos + slope.y * sin, sin) * (width * 0.5f);
                var length = new Vector3(-sin, slope.y * cos - slope.x * sin, cos) * (width * 0.47f);
                Vector3 center = foot + Vector3.up * (height * (layer == ShortGrassLayer ? 0.13f : 0.18f));
                Vector3 left = center + across * (2f * f.x - 1f);
                Vector3 right = center + across * (2f * f.z - 1f);
                Vector3 bottom = length * (2f * f.y - 1f);
                Vector3 top = length * (2f * f.w - 1f);
                int first = _vertices.Count;
                AddTussockVertex(left + bottom, root, light, AtlasUv(face, variant, f.x, f.y, projection));
                AddTussockVertex(right + bottom, root, light, AtlasUv(face, variant, f.z, f.y, projection));
                AddTussockVertex(right + top, root, light, AtlasUv(face, variant, f.z, f.w, projection));
                AddTussockVertex(left + top, root, light, AtlasUv(face, variant, f.x, f.w, projection));
                AddTussockVertex(center + Vector3.up * (height * 0.36f), root, light, AtlasUv(face, variant, 0.5f, 0.5f, projection));
                for (int edge = 0; edge < 4; edge++)
                {
                    _indices.Add(first + edge);
                    _indices.Add(first + 4);
                    _indices.Add(first + ((edge + 1) % 4));
                }
            }

            private static Vector3 AtlasUv(int face, int variant, float u, float v, float projection) =>
                new Vector3((face + u) * 0.25f, (3f - variant + v) * 0.25f, projection);

            private static Vector3 WideCurtainUv(int tileIndex, float u, float v, float projection)
            {
                int col = tileIndex & 1;
                int rowFromBottom = 1 - ((tileIndex >> 1) & 1);
                float su = (col + Mathf.Lerp(0.015f, 0.985f, u)) * 0.5f;
                float sv = (rowFromBottom + Mathf.Lerp(0.01f, 0.99f, v)) * 0.5f;
                return new Vector3(su, sv, projection);
            }

            internal void AddWideCurtain(Vector3 foot, Vector4 root, Color32 light, Vector3 groundNormal, Vector2 slope,
                float windAngle, float curtainAngle, float width, float height, float outwardTilt, int tileIndex)
            {
                float cos = Mathf.Cos(curtainAngle), sin = Mathf.Sin(curtainAngle);
                var across = new Vector3(cos, slope.x * cos + slope.y * sin, sin) * (width * 0.5f);
                var outward = new Vector3(-sin, slope.y * cos - slope.x * sin, cos);
                var windDir = new Vector3(Mathf.Cos(windAngle), 0f, Mathf.Sin(windAngle));
                int first = _vertices.Count;
                for (int row = 0; row < 3; row++)
                {
                    float t = row * 0.5f;
                    Vector3 center = foot + windDir * (0.20f * height * t * t) + outward * (outwardTilt * height * t * t)
                        + Vector3.up * (height * t);
                    AddTussockVertex(center - across, root, light, WideCurtainUv(tileIndex, 0f, t, WideCurtainProjection));
                    AddTussockVertex(center + across, root, light, WideCurtainUv(tileIndex, 1f, t, WideCurtainProjection));
                    _surfaceNormals.Add(groundNormal);
                    _surfaceNormals.Add(groundNormal);
                }
                AddQuad(first);
                AddQuad(first + 2);
            }

            /// <summary>
            /// RES-013 candidate B: one plant of real leaf geometry from a checked <see cref="BladeTemplate"/>, in place of its wide boards.
            /// Template x and z scale with <paramref name="radius"/>, y with <paramref name="height"/>. The plant turns about Y by the shared
            /// wind direction plus a bounded per-plant spread (so the leaves of neighbours do not repeat one azimuth, and the template's
            /// lean stays within the wind's family), and flips across its own axis for half of the plants. Each vertex sits on the
            /// ground plane of its own x, z (slope), is lit by the ground normal like the boards, and carries tone (UV x) and its
            /// height share (UV y) for the fragment. Returns the triangles added.
            /// </summary>
            internal int AddBladeGeometry(BladeTemplate template, Vector3 foot, Vector3 groundNormal, Vector2 slope, Color32 light,
                float windAngle, float yawSpread, float radius, float height, bool mirror, bool wideTier)
            {
                var root = new Vector4(foot.x, foot.y, foot.z, wideTier ? 0f : DetailLayer);
                float yaw = windAngle + yawSpread;
                float cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw);
                int first = _vertices.Count;
                Vector4[] source = template.Vertices;
                float invMax = 1f / Mathf.Max(0.0001f, template.MaxY);
                for (int v = 0; v < source.Length; v++)
                {
                    float lx = source[v].x * radius, lz = (mirror ? -source[v].z : source[v].z) * radius;
                    float x = cos * lx - sin * lz, z = sin * lx + cos * lz;
                    var position = new Vector3(foot.x + x, foot.y + slope.x * x + slope.y * z + source[v].y * height, foot.z + z);
                    AddTussockVertex(position, root, light,
                        new Vector3(source[v].w, Mathf.Clamp01(source[v].y * invMax), BladeGeometryProjection));
                    _surfaceNormals.Add(groundNormal);
                }
                int[] triangles = template.Triangles;
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    _indices.Add(first + triangles[t]);
                    // The mirror flips the handedness; swapping two corners keeps the winding of the asset.
                    _indices.Add(first + triangles[t + (mirror ? 2 : 1)]);
                    _indices.Add(first + triangles[t + (mirror ? 1 : 2)]);
                }
                return triangles.Length / 3;
            }

            /// <summary>
            /// RES-013 hybrid: one camera-facing card for a near plant, on the near layer. It carries only the corners: position = foot + (+-radius,
            /// +-height, 0) (the sign of x picks the side, the sign of y bottom or top, the magnitude is the plant's own scale), tussock.x the plant's
            /// yaw (wind + spread, as its leaves), tussock.y -1 when its leaves are mirrored (else 1), tussock.z BakedMidProjection.
            /// The vertex stage turns the card to the camera, scales it by the atlas cell and picks the cell. Returns the triangles added.
            /// </summary>
            internal int AddBakedMidCard(Vector3 foot, Vector3 groundNormal, Color32 light, float yaw, bool mirror, float radius, float height)
            {
                var root = new Vector4(foot.x, foot.y, foot.z, DetailLayer);
                int first = _vertices.Count;
                float side = mirror ? -1f : 1f;
                for (int corner = 0; corner < 4; corner++)
                {
                    float x = (corner % 2 == 0 ? -1f : 1f) * radius; // strip order for AddQuad: bottom-left, bottom-right, top-left, top-right
                    float y = (corner < 2 ? -1f : 1f) * height;
                    AddTussockVertex(foot + new Vector3(x, y, 0f), root, light, new Vector3(yaw, side, BakedMidProjection));
                    _surfaceNormals.Add(groundNormal);
                }
                AddQuad(first);
                return 2;
            }

            internal void AddCloseAccentBlades(Vector3 foot, Vector3 groundNormal, Vector2 slope, float growth, float sun,
                float size, float trail, float windAngle, int ix, int iz, uint salt, float spacing, float heightScale = 1f,
                float layer = ShortGrassLayer)
            {
                float trailScale = 1f - trail * 0.58f;
                var root = new Vector4(foot.x, foot.y, foot.z, layer);
                for (int b = 0; b < 6; b++)
                {
                    uint bs = salt + (uint)(29 + 11 * b);
                    float v0 = RegionNoise.Hash01(ix, iz, bs);
                    float v1 = RegionNoise.Hash01(ix, iz, bs + 1);
                    float v2 = RegionNoise.Hash01(ix, iz, bs + 2);
                    bool head = b == 5 && (growth > 0.35f || v0 > 0.45f);
                    float angle = windAngle + (v0 - 0.5f) * 1.10f;
                    float ca = Mathf.Cos(angle), sa = Mathf.Sin(angle);
                    var outward = new Vector3(ca, slope.x * ca + slope.y * sa, sa);
                    var side = new Vector3(-sa, 0f, ca) * (head ? 0.0045f : Mathf.Lerp(0.0055f, 0.0095f, v1));
                    float h = (head ? Mathf.Lerp(0.60f, 0.88f, v2) : Mathf.Lerp(0.32f, 0.66f, 0.5f * growth + 0.5f * v2))
                        * Mathf.Lerp(0.82f, 1.18f, size) * trailScale * heightScale;
                    float arch = h * Mathf.Lerp(0.35f, 0.62f, v1);
                    Vector3 offset = new Vector3((v1 - 0.5f) * spacing * 0.72f, 0f, (v2 - 0.5f) * spacing * 0.72f);
                    offset.y = slope.x * offset.x + slope.y * offset.z;
                    Vector3 start = foot + offset;
                    var col = new Color32((byte)(255 * growth), (byte)(255 * v0), (byte)(255 * sun), head ? (byte)255 : (byte)0);
                    int first = _vertices.Count;
                    for (int row = 0; row < 2; row++)
                    {
                        float t = row * 0.48f;
                        Vector3 p = start + outward * (arch * t * t) + Vector3.up * (h * t * (1.38f - 0.40f * t));
                        Vector3 e = side * (1f - 0.45f * t);
                        AddTussockVertex(p - e, root, col, Vector3.zero);
                        AddTussockVertex(p + e, root, col, Vector3.zero);
                        _surfaceNormals.Add(groundNormal);
                        _surfaceNormals.Add(groundNormal);
                    }
                    Vector3 tip = start + outward * arch + Vector3.up * (h * 0.94f);
                    AddTussockVertex(tip, root, col, Vector3.zero);
                    _surfaceNormals.Add(groundNormal);
                    AddQuad(first);
                    _indices.Add(first + 2);
                    _indices.Add(first + 4);
                    _indices.Add(first + 3);
                }
            }

            private void AddMeadowRibbons(Vector3 foot, Vector2 slope, float growth, float sun, float size, float tuft,
                float trail, float yaw, int ix, int iz, uint salt)
            {
                float width = 1.83f * Mathf.Lerp(0.87f, 1.15f, size) * (1f - trail * 0.72f);
                float height = Mathf.Lerp(0.46f, 1.08f, 0.55f * growth + 0.45f * tuft)
                    * Mathf.Lerp(0.73f, 1.28f, size) * (1f - trail * 0.72f);
                var root = new Vector4(foot.x, foot.y, foot.z, DetailLayer);
                var light = new Color32((byte)(255 * growth), (byte)(255 * size), (byte)(255 * sun), 0);
                AddFineLeaves(foot, root, light, slope, false, width, height, 22, yaw, ix, iz, salt, true);
                float flow = 0.61f + 1.28f * Noise(ix / 21f + 17f, iz / 17f - 26f) + 0.52f * (size - 0.5f);
                AddMeadowBody(foot, root, light, slope, width, height, flow, size);
            }

            // Three bent sections start in the same tuft and carry the dense leaves below the narrow tips.
            private void AddMeadowBody(Vector3 foot, Vector4 root, Color32 light, Vector2 slope,
                float width, float height, float yaw, float size)
            {
                for (int section = 0; section < 3; section++)
                {
                    float angle = yaw + section * (Mathf.PI * 0.64f);
                    float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
                    var across = new Vector3(cos, slope.x * cos + slope.y * sin, sin);
                    var outwards = new Vector3(-sin, slope.y * cos - slope.x * sin, cos);
                    float sectionHeight = height * (1.16f + 0.23f * size) * (section == 1 ? 1.13f : 0.90f);
                    float sectionWidth = width * (section == 2 ? 1.06f : 1.24f);
                    int first = _vertices.Count;
                    for (int row = 0; row < 3; row++)
                    {
                        float t = row * 0.5f;
                        float u = Mathf.Lerp(0.11f, 0.20f, t * t);
                        float v = Mathf.Lerp(0.118f, 0.746f, t);
                        float reach = width * (0.032f + 0.37f * t * t);
                        Vector3 middle = foot + outwards * reach + Vector3.up * (sectionHeight * t - 0.032f);
                        Vector3 edge = across * (sectionWidth * (0.49f - 0.14f * t * t));
                        float u0 = (section % 2 + u) * 0.5f;
                        float u1 = (section % 2 + 1f - u) * 0.5f;
                        float atlasV = ((size > 0.62f ? 0f : 1f) + v) * 0.5f;
                        AddTussockVertex(middle - edge, root, light, new Vector3(u0, atlasV, MeadowBodyProjection));
                        AddTussockVertex(middle + edge, root, light, new Vector3(u1, atlasV, MeadowBodyProjection));
                    }
                    AddQuad(first);
                    AddQuad(first + 2);
                }
            }

            internal void AddFineLeaves(Vector3 foot, Vector4 root, Color32 light, Vector2 slope, bool low,
                float width, float height, int leaves, float yaw, int ix, int iz, uint salt, bool meadow = false,
                bool routeEdge = false)
            {
                var rake = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw)) * (width * 0.16f);
                Vector3 projection = new Vector3(0, 0, routeEdge ? RouteEdgeLeaf : meadow ? MeadowRibbon : 0f);
                for (int blade = 0; blade < leaves; blade++)
                {
                    float len = RegionNoise.Hash01(ix, iz, salt + (uint)(21 + 8 * blade));
                    float jitter = RegionNoise.Hash01(ix, iz, salt + (uint)(22 + 8 * blade));
                    float angle = yaw + blade * 2.399963f + 0.57f * jitter;
                    var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    outward.y = slope.x * outward.x + slope.y * outward.z;
                    var side = new Vector3(-outward.z, 0f, outward.x) * Mathf.Lerp(0.0022f, 0.0062f, jitter);
                    float rise = height * Mathf.Lerp(0.26f, low ? 0.66f : 0.98f, len);
                    float spread = width * Mathf.Lerp(0.21f, 0.47f, 1f - len);
                    Vector3 start = foot + outward * (width * (0.020f + 0.073f * jitter));
                    Vector3 curve = outward * spread + rake * len;
                    if (routeEdge)
                    {
                        // Give the short leaves individual roots across the cell and a low canopy of leaning blades.
                        start += outward * (width * .22f * len);
                        side *= 1.3f;
                    }
                    if (meadow)
                    {
                        // Layers in the same clump share their root area, with open curves below tall sparse stems.
                        int tier = blade % 8;
                        bool stem = tier == 7;
                        rise *= tier < 4 ? 0.74f : stem ? 1.62f : 1.28f;
                        curve *= tier < 4 ? 1.21f : stem ? 0.34f : 0.83f;
                        start += outward * (0.04f + 0.09f * jitter);
                        // In the middle distance a ribbon represents a few closely overlapping fine leaves.
                        side *= stem ? 1.26f : Mathf.Lerp(1.82f, 2.22f, len);
                        light.a = stem ? (byte)182 : (byte)0;
                    }
                    light.g = (byte)Mathf.Lerp(68f, 236f, jitter);
                    int first = _vertices.Count;
                    int rows = meadow ? 2 : 3;
                    for (int row = 0; row < rows; row++)
                    {
                        float t = row * (meadow ? 0.48f : 0.34f);
                        Vector3 center = start + curve * (t * t) + Vector3.up * (rise * t * (1.93f - 0.94f * t));
                        Vector3 edge = side * (1f - 0.68f * t);
                        AddTussockVertex(center - edge, root, light, projection);
                        AddTussockVertex(center + edge, root, light, projection);
                    }
                    Vector3 tip = start + curve + Vector3.up * (rise * (low ? 0.76f : 0.89f));
                    AddTussockVertex(tip, root, light, projection);
                    AddQuad(first);
                    if (!meadow) AddQuad(first + 2);
                    int lastPair = first + 2 * (rows - 1);
                    _indices.Add(lastPair);
                    _indices.Add(lastPair + 2);
                    _indices.Add(lastPair + 1);
                }
            }

            private void AddTussockVertex(Vector3 position, Vector4 root, Color32 light, Vector3 atlas)
            {
                _vertices.Add(position);
                _bladeData.Add(root);
                _colors.Add(light);
                _tussockData.Add(atlas);
            }

            private void AddQuad(int first)
            {
                _indices.Add(first);
                _indices.Add(first + 2);
                _indices.Add(first + 1);
                _indices.Add(first + 1);
                _indices.Add(first + 2);
                _indices.Add(first + 3);
            }

            private void AddBlade(Vector3 root, Vector3 along, float height, float width,
                float growth, float variation, float sun, int layer, bool dry, float spread)
            {
                Vector3 side = new Vector3(along.z, 0f, -along.x) * (width * 0.5f);
                Vector3 lean = (along * (dry ? 0.15f : spread) + new Vector3(0.20f, 0f, 0.13f)) * height;
                bool basalLeaf = layer == ShortGrassLayer && spread > 1f;
                Vector3 tip = root + Vector3.up * (basalLeaf ? 0.71f * height : height) + lean;
                var color = new Color32((byte)(255 * growth), (byte)(255 * variation), (byte)(255 * sun), dry ? (byte)255 : (byte)0);
                var rootAndLayer = new Vector4(root.x, root.y, root.z, layer);
                int start = _vertices.Count;
                if ((layer == ShortGrassLayer && !basalLeaf) || layer == DistantLayer)
                {
                    _vertices.Add(root - side);
                    _vertices.Add(root + side);
                    _vertices.Add(tip);
                    for (int v = 0; v < 3; v++)
                    {
                        _colors.Add(color);
                        _bladeData.Add(rootAndLayer);
                        _indices.Add(start + v);
                    }
                    return;
                }

                Vector3 mid = root + Vector3.up * (height * (basalLeaf ? 1.05f : 0.61f)) + lean * 0.29f;
                _vertices.Add(root - side * 0.6f);
                _vertices.Add(root + side * 0.6f);
                _vertices.Add(mid - side);
                _vertices.Add(mid + side);
                _vertices.Add(tip);
                for (int v = 0; v < 5; v++)
                {
                    _colors.Add(color);
                    _bladeData.Add(rootAndLayer);
                }
                _indices.Add(start);
                _indices.Add(start + 2);
                _indices.Add(start + 1);
                _indices.Add(start + 1);
                _indices.Add(start + 2);
                _indices.Add(start + 3);
                _indices.Add(start + 2);
                _indices.Add(start + 4);
                _indices.Add(start + 3);

                if (!dry) return;
                // A slim seed head, above the green leaf layer.
                int head = _vertices.Count;
                _vertices.Add(tip - Vector3.up * 0.055f - side * 2.6f);
                _vertices.Add(tip - Vector3.up * 0.060f + side * 2.6f);
                _vertices.Add(tip + Vector3.up * 0.035f + lean * 0.14f);
                for (int v = 0; v < 3; v++)
                {
                    _colors.Add(color);
                    _bladeData.Add(rootAndLayer);
                    _indices.Add(head + v);
                }
            }
        }

        private static bool OnRock(RegionPropProofSlice props, float x, float z)
        {
            foreach (RegionPropInstance prop in props.Instances)
            {
                if (prop.PropId != "nat_grassland_outcrop" && prop.PropId != "nat_dry_root_log") continue;
                float dx = x - prop.X, dz = z - prop.Z;
                float r = Mathf.Min(prop.DimensionsX * prop.ScaleX, prop.DimensionsZ * prop.ScaleZ) * 0.43f;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        /// <summary>
        /// The meadow's shared wind field at a world position (m): the base flow direction plus a slow swell, exactly as the accepted
        /// grassland uses for every plant. Packages and the river bank turn their near-parallel boards (<see cref="MeadowCurtainMesh"/>) with
        /// the same field so all blades lean one way. Aligning the wind alone does not stop boards that share a root from crossing.
        /// </summary>
        internal static float MeadowWindAngle(float east, float south) =>
            BaseWindAngle + (Noise(east / 28f + 11f, south / 23f - 7f) - 0.5f) * 0.42f;

        // Match RegionGrasslandHabitat.hlsl so the meadow colour and the blades describe the same patches.
        private static float Growth(float x, float z, float moisture, RegionGrasslandStyle style)
        {
            float along = 0.8f * x + 0.6f * z, across = -0.6f * x + 0.8f * z;
            if (UsesTussocks(style))
            {
                float local = 0.63f * Noise(x / 51f + 8f, z / 37f - 4f)
                    + 0.37f * Noise(along / 12f + 17f, across / 7.4f - 9f);
                return RegionNoise.Smooth(0.18f, 0.80f, local * 0.74f + moisture * 0.26f);
            }
            if (style != RegionGrasslandStyle.Continuous)
            {
                float previous = 0.64f * Noise(x / 37f, z / 37f) + 0.36f * Noise(x / 8f + 17f, z / 8f - 9f);
                return RegionNoise.Smooth(0.16f, 0.83f, previous * 0.78f + moisture * 0.22f);
            }
            float patch = 0.57f * Noise(along / 62f, across / 29f) +
                0.43f * Noise(along / 15f + 17f, across / 5.5f - 9f);
            return RegionNoise.Smooth(0.23f, 0.76f, patch * 0.71f + moisture * 0.29f);
        }

        private static float Noise(float x, float z)
        {
            int a = Mathf.FloorToInt(x), b = Mathf.FloorToInt(z);
            float u = RegionNoise.Smooth(0f, 1f, x - a), v = RegionNoise.Smooth(0f, 1f, z - b);
            return Mathf.Lerp(Mathf.Lerp(RegionNoise.Hash01(a, b, 617u), RegionNoise.Hash01(a + 1, b, 617u), u),
                Mathf.Lerp(RegionNoise.Hash01(a, b + 1, 617u), RegionNoise.Hash01(a + 1, b + 1, 617u), u), v);
        }

        private static float Trail(float x, float z)
        {
            float crossTrack = Mathf.Abs(z - (2f - 0.48f * x + 0.65f * Mathf.Sin(x * 0.29f)));
            crossTrack += (Noise(x * 1.3f, z * 1.3f) - 0.5f) * 0.27f;
            return (1f - RegionNoise.Smooth(0.30f, 0.85f, crossTrack)) *
                (1f - RegionNoise.Smooth(14f, 25f, Mathf.Abs(x)));
        }

        private static float TrailShoulder(float x, float z)
        {
            float crossTrack = Mathf.Abs(z - (2f - 0.48f * x + 0.65f * Mathf.Sin(x * 0.29f)));
            crossTrack += (Noise(x * 1.3f, z * 1.3f) - 0.5f) * 0.27f;
            return (1f - RegionNoise.Smooth(0.65f, 2.25f, crossTrack)) *
                (1f - RegionNoise.Smooth(14f, 25f, Mathf.Abs(x)));
        }

        internal static Texture2D FarCanopyTexture()
        {
            if (s_farCanopyTexture == null)
            {
                s_farCanopyTexture = Resources.Load<Texture2D>("RegionMap3D/MeadowFarCanopy");
                if (s_farCanopyTexture == null)
                    throw new InvalidOperationException("The far meadow canopy texture MeadowFarCanopy is missing.");
            }
            return s_farCanopyTexture;
        }

        internal static void BindGround(Material material, float east, float south, RegionPropProofSlice props = null,
            RegionGrasslandStyle style = RegionGrasslandStyle.Colonies)
        {
            float canopy = style == RegionGrasslandStyle.Colonies ? 3f
                : UsesTussocks(style) ? 2f : style == RegionGrasslandStyle.Continuous ? 1f : 0f;
            material.SetVector("_GrasslandSurface", new Vector4(east, south, 1f, canopy));
            if (style == RegionGrasslandStyle.Colonies)
                material.SetTexture("_MeadowFarCanopy", FarCanopyTexture());
            if (props != null)
                material.SetVector("_GrasslandTrail", new Vector4(east + props.CratesCenterX, south + props.CratesCenterZ, 1f, 0f));
        }

        private static void Release(Tile tile)
        {
            if (tile.Object != null)
            {
                tile.Object.SetActive(false);
                Release(tile.Object);
            }
            if (tile.Mesh != null) Release(tile.Mesh);
        }

        private static void Release(UnityEngine.Object target)
        {
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }
}
