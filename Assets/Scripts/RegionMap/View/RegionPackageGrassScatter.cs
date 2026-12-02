using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>A polygon in the package's own XZ plane, written flat as x0, z0, x1, z1, ... (JsonUtility cannot read nested arrays).</summary>
    [Serializable]
    public sealed class RegionPackagePolygon
    {
        public float[] points = Array.Empty<float>();

        public bool Contains(float x, float z)
        {
            if (points == null || points.Length < 6) return false;
            int count = points.Length / 2;
            bool inside = false;
            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                float xi = points[i * 2], zi = points[i * 2 + 1], xj = points[j * 2], zj = points[j * 2 + 1];
                if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
            }
            return inside;
        }

        public Rect Bounds()
        {
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i + 1 < points.Length; i += 2)
            {
                minX = Mathf.Min(minX, points[i]); maxX = Mathf.Max(maxX, points[i]);
                minZ = Mathf.Min(minZ, points[i + 1]); maxZ = Mathf.Max(maxZ, points[i + 1]);
            }
            return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        }
    }

    /// <summary>
    /// One <c>grassScatter</c> entry of an environment package's layout.json. The grass uses the grassland package's meadow atlas
    /// as wide near-parallel boards (RegionGrasslandCover.MeadowCurtainMesh: the boards of a plant turn at most 14 degrees and never cross at its root, and neighbours
    /// turn only with one shared wind field), with curved 3D fine blades among the boards close to the camera.
    /// </summary>
    [Serializable]
    public sealed class RegionPackageGrassSettings
    {
        public string name = "";
        /// <summary>Where to plant (package XZ). Empty: the whole terrain.</summary>
        public float[] area = Array.Empty<float>();
        /// <summary>Areas to keep clear (yards, paving the slots filter cannot tell apart).</summary>
        public RegionPackagePolygon[] avoid = Array.Empty<RegionPackagePolygon>();
        /// <summary>Material names (prefixes) of the terrain the grass may stand on, e.g. "Ground" or "TurfVerge". Empty: any.</summary>
        public string[] slots = Array.Empty<string>();
        /// <summary>Metres between the wide curtains, and the least between near plants (raised to about the plant height, so short turf stays closed).</summary>
        public float spacing = 1.0f, nearSpacing = 0.28f;
        /// <summary>Near clumps grow within this distance of the walk and the ground view (0: curtains only).</summary>
        public float nearReach = 24f;
        /// <summary>
        /// Within this distance of the camera dense 3D fine blades stand among the boards (0: none). They are planted this far from
        /// the walk and the ground view and drawn only near the eye.
        /// </summary>
        public float nearBlades = 9f;
        /// <summary>Curtain height range (m) and the share of candidate points that grow, from sparse to lush patches.</summary>
        public float[] height = { 0.22f, 0.54f };
        public float[] coverage = { 0.42f, 0.95f };
        public float minNormalY = 0.7f;
        /// <summary>Metres kept clear on each side of the walking route.</summary>
        public float routeClearance = 0.75f;
        /// <summary>
        /// Metres over which the grass grows from short and sparse to its full height and cover at every edge of where it may
        /// stand: beyond <see cref="routeClearance"/> of the walk, and inside the edges of the allowed <see cref="slots"/> (a path
        /// painted in its own ground material), the avoid polygons, the area and slopes steeper than minNormalY. 0: hard edges,
        /// as before; about 1.2 m softens a worn path margin.
        /// </summary>
        public float routeFeather = 0f;
        /// <summary>Width (m) of the outer, route-facing part of routeFeather where short leaves take over from cards.</summary>
        public float routeEdgeLeaves = 0f;
        /// <summary>Share (0-1) of thin stems retained along the curtain base in the feathered margin.</summary>
        public float edgeRootBreakup = 0f;
        /// <summary>
        /// 0-1: how far broad patches (about 15-20 m) differ in height and cover, from a lush tall stand to a short thin one.
        /// 0 keeps the even meadow of the height and coverage ranges alone.
        /// </summary>
        public float patchContrast = 0f;
        /// <summary>Share (0-1) of wide curtains that carry the pale dry-grass tile. It reads as a white fan head when every plant has it.</summary>
        public float accent = 0.12f;
        /// <summary>
        /// RES-013 candidate B, comparison pilot (default off, so layouts without it plant exactly as before, with the shared shader
        /// path, textures and meshes unchanged). On: inside the slice of <see cref="mainCanopyZ"/> and <see cref="mainCanopyMargin"/> the main
        /// wide boards of both tiers (the 1 m planting grid and the near tier) are replaced by real leaf geometry read from
        /// Resources/RegionMap3D/Res013BladeGeometry (the build fails without a valid one). The slice, the plants chosen and their
        /// seeds, positions, heights, wind and tint are the same as candidate A's, so the same plant sites are replaced; the route-edge
        /// short leaves, the root breakup and the near accent blades are untouched, and boards stay outside the slice. The leaves go
        /// into the same tile meshes and draw batches as the boards.
        /// </summary>
        public bool mainBladeGeometryPilot = false;
        /// <summary>
        /// RES-013 hybrid pilot (default off; needs <see cref="mainBladeGeometryPilot"/>). Inside the same slice every near-tier plant that takes
        /// the 32 leaves also gets one camera-facing card baked from that same plant in many directions (Resources/RegionMap3D/Res013MidBake +
        /// Res013MidBakeAtlas; the build fails without a valid one). The leaves are drawn up to a per-plant distance between 5 and 9 m, the card
        /// from there on until the existing wide curtains take over across 20-32 m. The card goes into the same near tile mesh and draw batch.
        /// </summary>
        public bool mainBakedMidPilot = false;
        /// <summary>Package z range [from, to] (m) of the pilot slice. The AlpineRiverReach walk's first 20 m by default.</summary>
        public float[] mainCanopyZ = { -4f, 16f };
        /// <summary>The pilot covers plants whose route margin (distance from the walk less routeClearance) is within this many metres.</summary>
        public float mainCanopyMargin = 2.85f;
        /// <summary>Leaf tint (#RRGGBB, multiplies the meadow atlas). Empty: the atlas colour.</summary>
        public string tint = "";
        public int seed = 1;
        public string source = "";

        public Vector2 Height => height is { Length: 2 } ? new Vector2(height[0], height[1]) : new Vector2(0.22f, 0.54f);
        public Vector2 Coverage => coverage is { Length: 2 } ? new Vector2(coverage[0], coverage[1]) : new Vector2(0.42f, 0.95f);

        public RegionPackagePolygon Area => new RegionPackagePolygon { points = area ?? Array.Empty<float>() };

        public Vector2 MainCanopyZ => mainCanopyZ is { Length: 2 } ? new Vector2(mainCanopyZ[0], mainCanopyZ[1]) : new Vector2(-4f, 16f);

        /// <summary>Throws when the entry cannot be planted (bad polygon, ranges or spacing).</summary>
        public void Validate(string where)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("grassScatter needs a name in " + where);
            if (area is { Length: > 0 } && (area.Length < 6 || area.Length % 2 != 0))
                throw new ArgumentException("grassScatter " + name + ": area needs at least three x, z pairs in " + where);
            foreach (RegionPackagePolygon polygon in avoid ?? Array.Empty<RegionPackagePolygon>())
                if (polygon?.points == null || polygon.points.Length < 6 || polygon.points.Length % 2 != 0)
                    throw new ArgumentException("grassScatter " + name + ": each avoid polygon needs at least three x, z pairs in " + where);
            if (!(spacing >= 0.3f) || !(nearSpacing >= 0.12f))
                throw new ArgumentException("grassScatter " + name + ": spacing must be at least 0.3 m and nearSpacing 0.12 m in " + where);
            if (height is { Length: > 0 } && (height.Length != 2 || height[0] <= 0f || height[1] < height[0] || height[1] > 2f))
                throw new ArgumentException("grassScatter " + name + ": height is [low, high] metres within 0-2 in " + where);
            if (coverage is { Length: > 0 } && (coverage.Length != 2 || coverage[0] < 0f || coverage[1] > 1f || coverage[1] < coverage[0]))
                throw new ArgumentException("grassScatter " + name + ": coverage is [low, high] within 0-1 in " + where);
            if (mainBakedMidPilot && !mainBladeGeometryPilot)
                throw new ArgumentException("grassScatter " + name + ": mainBakedMidPilot needs mainBladeGeometryPilot in " + where);
            if (!(nearBlades >= 0f) || nearBlades > 30f)
                throw new ArgumentException("grassScatter " + name + ": nearBlades is metres within 0-30 in " + where);
            if (!(routeFeather >= 0f) || routeFeather > 3f)
                throw new ArgumentException("grassScatter " + name + ": routeFeather is metres within 0-3 in " + where);
            if (!(routeEdgeLeaves >= 0f && routeEdgeLeaves <= routeFeather))
                throw new ArgumentException("grassScatter " + name + ": routeEdgeLeaves is metres within routeFeather in " + where);
            if (!(edgeRootBreakup >= 0f && edgeRootBreakup <= 1f))
                throw new ArgumentException("grassScatter " + name + ": edgeRootBreakup is a share within 0-1 in " + where);
            if (!(patchContrast >= 0f) || patchContrast > 1f)
                throw new ArgumentException("grassScatter " + name + ": patchContrast is a share within 0-1 in " + where);
            if (accent < 0f || accent > 1f)
                throw new ArgumentException("grassScatter " + name + ": accent is a share within 0-1 in " + where);
            if (mainCanopyZ is { Length: > 0 } && (mainCanopyZ.Length != 2 || !(mainCanopyZ[1] > mainCanopyZ[0])))
                throw new ArgumentException("grassScatter " + name + ": mainCanopyZ is [from, to] with to above from in " + where);
            if (!(mainCanopyMargin >= 0f) || mainCanopyMargin > 10f)
                throw new ArgumentException("grassScatter " + name + ": mainCanopyMargin is metres within 0-10 in " + where);
            if (!string.IsNullOrEmpty(tint) && !ColorUtility.TryParseHtmlString(tint, out _))
                throw new ArgumentException("grassScatter " + name + ": tint is not a colour in " + where);
        }
    }

    /// <summary>
    /// Plants an environment package's <c>grassScatter</c> entries on its terrain colliders when enabled, in the editor and in play.
    /// Only the settings are saved in the package prefab; the meshes are built here and never saved, so the prefab stays small.
    /// </summary>
    [ExecuteAlways]
    public sealed class RegionPackageGrassScatter : MonoBehaviour
    {
        private const float TileMetres = 24f;
        private const int DetailVariantSplit = 60;
        // Main blade geometry pilot (candidate B): metres over which the slice edge hands over from leaves to boards (plants take either by a
        // stable hash, with the leaf share rising from 0 at the edge to 1: candidate A's rule, so the same plants are chosen), the most
        // triangles one entry's leaves may add (past it, plants keep their boards, never bare ground; set above the expected total so it
        // does not change the plant count), the spread of a plant's turn about the wind (radians, either side), and the runtime radius
        // and height each template is scaled by (the 1 m tier: half the curtain width and 0.8 of the plant height; the near tier: half
        // the colony width and 0.9 of its height, as candidate A sized its cards).
        private const float MainCanopyBlend = 1.2f;
        private const int MainBladeTriangleCap = 600000;
        private const float MainBladeYawSpread = 1.2f;
        private const float MainBladeWideHeight = .8f;
        private const float MainBladeNearHeight = .9f;
        // RES-013 hybrid: camera distances (m) between which each near plant hands over from its leaves to its baked card.
        private const float MainBakedMidFrom = 5f;
        private const float MainBakedMidTo = 9f;

        /// <summary>The terrain renderer's material slot names as authored in the model, before the package's ground material replaced them.</summary>
        [Serializable]
        public sealed class SlotNames
        {
            public Renderer renderer;
            public string[] names = Array.Empty<string>();
        }

        [SerializeField] private Transform ground;
        [SerializeField] private Vector3[] stands = Array.Empty<Vector3>();
        [SerializeField] private Vector3[] route = Array.Empty<Vector3>();
        [SerializeField] private RegionPackageGrassSettings[] scatters = Array.Empty<RegionPackageGrassSettings>();
        [SerializeField] private SlotNames[] originalSlots = Array.Empty<SlotNames>();

        private readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();

        /// <summary>Number of curtains and near clumps planted by the last build (for review metrics).</summary>
        public int Planted { get; private set; }
        public int RouteEdgeLeafPlants { get; private set; }
        /// <summary>Plants drawn as pilot leaf geometry instead of boards, and the triangles of that geometry (for review metrics).</summary>
        public int MainCanopyPilotPlants { get; private set; }
        public int MainCanopyPilotTriangles { get; private set; }
        /// <summary>Baked mid cards planted by the last build (RES-013 hybrid; one per near plant that took the 32 leaves).</summary>
        public int MainBakedMidCards { get; private set; }
        public double BuildMilliseconds { get; private set; }

        public void Configure(Transform terrain, Vector3[] standPoints, Vector3[] walkRoute, RegionPackageGrassSettings[] entries,
            SlotNames[] authoredSlots)
        {
            ground = terrain;
            stands = standPoints ?? Array.Empty<Vector3>();
            route = walkRoute ?? Array.Empty<Vector3>();
            scatters = entries ?? Array.Empty<RegionPackageGrassSettings>();
            originalSlots = authoredSlots ?? Array.Empty<SlotNames>();
        }

        // Built once per scene instance. Deactivating the package keeps the planted tiles (Unity does not allow destroying
        // children while their parent is being deactivated); re-enabling, or a script reload, adopts the tiles already there.
        private void OnEnable()
        {
            if (!gameObject.scene.IsValid()) return;
#if UNITY_EDITOR
            // A prefab being rebuilt in a preview scene keeps only the settings.
            if (UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(gameObject.scene)) return;
#endif
            if (!Adopt()) Build();
        }

        private void OnDestroy() => ReleaseOwned();

        /// <summary>Plants every entry again (call after moving the package or editing the settings, not from OnEnable).</summary>
        public void Rebuild()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                GameObject child = transform.GetChild(i).gameObject;
                if ((child.hideFlags & HideFlags.DontSave) != 0) Release(child);
            }
            ReleaseOwned();
            Build();
        }

        private void Build()
        {
            Planted = 0;
            RouteEdgeLeafPlants = 0;
            MainCanopyPilotPlants = 0;
            MainCanopyPilotTriangles = 0;
            MainBakedMidCards = 0;
            BuildMilliseconds = 0d;
            if (!ground || scatters == null || scatters.Length == 0) return;
            MeshCollider[] colliders = ground.GetComponentsInChildren<MeshCollider>();
            if (colliders.Length == 0) return;
            var timer = Stopwatch.StartNew();
            Physics.SyncTransforms();
            Material shared = RegionGrasslandCover.CreateMaterial(RegionGrasslandStyle.Colonies);
            if (!shared) throw new InvalidOperationException("The meadow grass shader is required for grassScatter.");
            _owned.Add(shared);
            foreach (RegionPackageGrassSettings entry in scatters)
                Plant(entry, colliders, shared);
            BuildMilliseconds = timer.Elapsed.TotalMilliseconds;
        }

        // Takes over tiles planted before a script reload or a deactivation, so they are released with this component.
        private bool Adopt()
        {
            bool found = false, collect = _owned.Count == 0;
            for (int i = 0; i < transform.childCount; i++)
            {
                GameObject child = transform.GetChild(i).gameObject;
                if ((child.hideFlags & HideFlags.DontSave) == 0) continue;
                found = true;
                if (!collect) continue;
                if (child.TryGetComponent(out MeshFilter filter) && filter.sharedMesh) _owned.Add(filter.sharedMesh);
                if (child.TryGetComponent(out MeshRenderer renderer) && renderer.sharedMaterial) _owned.Add(renderer.sharedMaterial);
            }
            return found;
        }

        private void ReleaseOwned()
        {
            foreach (UnityEngine.Object item in _owned.Distinct().ToArray()) Release(item);
            _owned.Clear();
            Planted = 0;
            RouteEdgeLeafPlants = 0;
            MainCanopyPilotPlants = 0;
            MainCanopyPilotTriangles = 0;
            MainBakedMidCards = 0;
        }

        private void Plant(RegionPackageGrassSettings entry, MeshCollider[] colliders, Material shared)
        {
            var material = new Material(shared) { name = "Meadow grass " + entry.name, hideFlags = HideFlags.DontSave };
            _owned.Add(material);
            if (!string.IsNullOrEmpty(entry.tint) && ColorUtility.TryParseHtmlString(entry.tint, out Color tint))
                material.SetVector("_MeadowLeafTint", new Vector4(tint.r, tint.g, tint.b, 1f));
            float bladeReach = entry.nearReach > 0f && stands.Length > 0 ? Mathf.Min(entry.nearBlades, entry.nearReach) : 0f;
            RegionGrasslandCover.UseSwardCurtains(material, bladeReach);
            bool rootBreakup = entry.routeFeather > 0f && entry.edgeRootBreakup > 0f;
            if (rootBreakup) material.EnableKeyword("SWARD_ROOT_STEMS");
            // Candidate B reads and checks its leaf templates before anything is planted; a bad asset throws here, not mid-scene.
            RegionGrasslandCover.BladeGeometry blades = entry.mainBladeGeometryPilot ? RegionGrasslandCover.LoadBladeGeometry() : null;
            // The hybrid's baked atlas is read and checked the same way, then bound to this entry's own material only.
            RegionGrasslandCover.BakedMid bakedMid = entry.mainBakedMidPilot ? RegionGrasslandCover.LoadBakedMid() : null;
            if (bakedMid != null) RegionGrasslandCover.UseBakedMid(material, bakedMid, MainBakedMidFrom, MainBakedMidTo);

            RegionPackagePolygon area = entry.Area;
            Rect bounds = area.points.Length >= 6 ? area.Bounds() : LocalBounds(colliders);
            float top = colliders.Max(c => c.bounds.max.y) + 5f;
            float depth = top - colliders.Min(c => c.bounds.min.y) + 10f;
            var tiles = new Dictionary<Vector2Int, RegionGrasslandCover.MeadowCurtainMesh>();
            var nearTiles = new Dictionary<Vector2Int, RegionGrasslandCover.MeadowCurtainMesh>();
            Vector2 heightRange = entry.Height, coverage = entry.Coverage;
            uint salt = 4211u + (uint)entry.seed * 7919u;
            EdgeField edges = entry.routeFeather > 0f ? EdgeField.Build(this, entry, area, bounds, colliders, top, depth) : null;
            int pilotTriangles = 0;

            // Wide curtains over the whole area.
            int columns = Mathf.CeilToInt(bounds.width / entry.spacing), rows = Mathf.CeilToInt(bounds.height / entry.spacing);
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
            {
                float x = bounds.xMin + (i + RegionNoise.Hash01(i, j, salt)) * entry.spacing;
                float z = bounds.yMin + (j + RegionNoise.Hash01(i, j, salt + 1)) * entry.spacing;
                float growth = Mathf.PerlinNoise(x * .22f + 15f + entry.seed, z * .15f + 1f);
                float keep = Mathf.Lerp(coverage.x, coverage.y, Ramp(.3f, .62f, growth));
                float margin = RouteMargin(entry, x, z);
                Vector3 shape = Shape(entry, edges, x, z, margin, out float leafShare);
                keep *= shape.y;
                if (RegionNoise.Hash01(i, j, salt + 2) > keep || margin < 0f || !InArea(entry, area, x, z)) continue;
                if (!Ground(colliders, entry, x, z, top, depth, out Vector3 foot, out Vector3 normal)) continue;
                float variety = RegionNoise.Hash01(i, j, salt + 3);
                float height = Mathf.Lerp(heightRange.x, heightRange.y, growth) * shape.x;
                // The boards of a plant run along the shared wind field within 14 degrees (a small per-plant jitter only). Boards turned against
                // each other read as plus and X shapes on short grass, whether they cross at one root or between random neighbours.
                float wind = WindAt(x, z, entry.seed) + (RegionNoise.Hash01(i, j, salt + 4) - .5f) * .56f;
                var tile = Curtains(tiles, foot);
                if (leafShare > 0f && RegionNoise.Hash01(i, j, salt + 6) < leafShare)
                    PlantRouteEdgeLeaves(tile, foot, normal, growth, variety, wind, entry.spacing, height, margin);
                else
                {
                    bool pilot = blades != null && InMainCanopyPilot(entry, x, z, margin, RegionNoise.Hash01(i, j, salt + 31),
                        pilotTriangles, blades.Wide.TriangleCount);
                    float width = entry.spacing * Mathf.Lerp(1.25f, 1.91f, variety);
                    if (pilot && bakedMid == null)
                        pilotTriangles += PlantBladeGeometry(tile, blades.Wide, foot - Vector3.up * .02f, normal, Tint(growth, variety, false, 0f),
                            wind, width * .5f, height * MainBladeWideHeight, true, i, j, salt + 9001u);
                    else
                        tile.Plant(foot - Vector3.up * (.25f * height), normal, Slope(normal), Tint(growth, variety, rootBreakup, shape.z),
                            wind, width, height, variety > .81f ? 3 : 0, false,
                            RegionNoise.Hash01(i, j, salt + 5) < entry.accent ? 2 : 0);
                    if (pilot) MainCanopyPilotPlants++;
                }
                Planted++;
            }

            // Near a visitor: three near-parallel boards per plant, about 2.2-2.8 times the planting spacing across and turned with the shared
            // wind field, so neighbours overlap into one sward. Curved 3D fine blades among the cards are planted near the walk and
            // the ground view and fade out with camera distance.
            if (entry.nearReach > 0f && stands.Length > 0)
            {
                float spacing = NearSpacing(entry, heightRange);
                Rect near = NearBounds(bounds, entry.nearReach);
                int nearColumns = Mathf.CeilToInt(near.width / spacing), nearRows = Mathf.CeilToInt(near.height / spacing);
                for (int j = 0; j < nearRows; j++)
                for (int i = 0; i < nearColumns; i++)
                {
                    float x = near.xMin + (i + RegionNoise.Hash01(i, j, salt + 11)) * spacing;
                    float z = near.yMin + (j + RegionNoise.Hash01(i, j, salt + 12)) * spacing;
                    float reach = Distance(stands, x, z);
                    if (reach > entry.nearReach) continue;
                    float growth = Mathf.PerlinNoise(x * .22f + 15f + entry.seed, z * .15f + 1f);
                    // Plants thin out only slightly with distance; the curtains widen instead, so the far edge stays closed.
                    float keep = Mathf.Lerp(.99f, .80f, Ramp(8f, entry.nearReach, reach)) * Mathf.Lerp(.9f, 1f, Ramp(.3f, .6f, growth));
                    float margin = RouteMargin(entry, x, z);
                    Vector3 shape = Shape(entry, edges, x, z, margin, out float leafShare);
                    keep *= shape.y;
                    if (RegionNoise.Hash01(i, j, salt + 13) > keep || margin < 0f || !InArea(entry, area, x, z)) continue;
                    if (!Ground(colliders, entry, x, z, top, depth, out Vector3 foot, out Vector3 normal)) continue;
                    float size = RegionNoise.Hash01(i, j, salt + 14);
                    float wind = WindAt(x, z, entry.seed);
                    var tile = Curtains(nearTiles, foot);
                    if (leafShare > 0f && RegionNoise.Hash01(i, j, salt + 19) < leafShare)
                        PlantRouteEdgeLeaves(tile, foot, normal, growth, size, wind, spacing,
                            Mathf.Lerp(heightRange.x, heightRange.y, .55f * growth + .45f * size) * shape.x, margin);
                    else
                    {
                        bool leaves = blades != null && InMainCanopyPilot(entry, x, z, margin, RegionNoise.Hash01(i, j, salt + 32),
                            pilotTriangles, blades.Near.TriangleCount);
                        int added = NearColony(tile, foot, normal, growth, size, RegionNoise.Hash01(i, j, salt + 15),
                            reach, entry, heightRange * shape.x, spacing, rootBreakup, shape.z, i, j, salt, wind,
                            leaves ? blades.Near : null, bakedMid);
                        pilotTriangles += added;
                        if (added > 0) MainCanopyPilotPlants++;
                        if (added > 0 && bakedMid != null) MainBakedMidCards++;
                    }
                    Planted++;
                }
            }

            MainCanopyPilotTriangles += pilotTriangles;
            foreach (var (key, mesh) in tiles.Select(p => (p.Key, p.Value)))
                AddTile(mesh.ToMesh($"{entry.name} curtains {key.x},{key.y}"), material);
            foreach (var (key, mesh) in nearTiles.Select(p => (p.Key, p.Value)))
                AddTile(mesh.ToMesh($"{entry.name} near {key.x},{key.y}"), material);
        }

        /// <summary>
        /// Height (x), cover (y) and root breakup (z). Root breakup affects only the feathered margin.
        /// </summary>
        private static Vector3 Shape(RegionPackageGrassSettings entry, EdgeField edges, float x, float z,
            float routeMargin, out float leafShare)
        {
            float height = 1f, cover = 1f, root = 0f;
            leafShare = 0f;
            if (entry.routeFeather > 0f)
            {
                // Metres inside the nearest edge: the walk's clearance, or the edge of the ground the grass may stand on.
                float inside = Mathf.Min(edges.Inside(x, z), routeMargin);
                float edge = Mathf.SmoothStep(0f, 1f, Ramp(0f, entry.routeFeather, inside));
                root = (1f - edge) * entry.edgeRootBreakup;
                // Only the band along the route participates, including where the painted trail edge sets the feather.
                // Thin the substitutions towards the meadow to avoid a hard edge between the two silhouettes.
                if (entry.routeEdgeLeaves > 0f && routeMargin < entry.routeFeather)
                    leafShare = 1f - Mathf.SmoothStep(0f, 1f, Ramp(entry.routeEdgeLeaves * .35f, entry.routeEdgeLeaves, inside));
                // Trampled margin: short, still closed turf at the edge (thinning it shows single boards), rising into the full sward.
                height *= Mathf.Lerp(.28f, 1f, edge);
                cover *= Mathf.Lerp(.65f, 1f, edge);
            }
            if (entry.patchContrast > 0f)
            {
                float patch = Mathf.PerlinNoise(x * .057f + 31.7f + entry.seed * 2.3f, z * .051f + 7.9f);
                float stand = Mathf.SmoothStep(0f, 1f, Ramp(.22f, .78f, patch));
                height *= Mathf.Lerp(1f, Mathf.Lerp(.52f, 1.45f, stand), entry.patchContrast);
                cover *= Mathf.Lerp(1f, Mathf.Lerp(.75f, 1.04f, stand), entry.patchContrast);
            }
            return new Vector3(height, cover, root);
        }

        private float RouteMargin(RegionPackageGrassSettings entry, float x, float z)
        {
            if (route.Length < 2 || (entry.routeClearance <= 0f && entry.routeFeather <= 0f)) return float.MaxValue;
            return RouteDistance(x, z) - Mathf.Max(0f, entry.routeClearance);
        }

        private void PlantRouteEdgeLeaves(RegionGrasslandCover.MeadowCurtainMesh tile, Vector3 ground, Vector3 normal,
            float growth, float variety, float wind, float spacing, float height, float routeMargin)
        {
            // Spread short leaves across the cell, leaving room for the leaf tips beside the walk.
            float width = Mathf.Min(spacing * 1.65f, Mathf.Max(0f, routeMargin - .01f));
            float rise = Mathf.Min(height * 1.18f, .18f);
            tile.PlantRouteEdgeLeaves(ground - Vector3.up * .009f, normal, Slope(normal), Tint(growth, variety, false, 0f),
                wind, width, rise);
            RouteEdgeLeafPlants++;
        }

        private static bool InArea(RegionPackageGrassSettings entry, RegionPackagePolygon area, float x, float z)
        {
            if (area.points.Length >= 6 && !area.Contains(x, z)) return false;
            if (entry.avoid != null)
                foreach (RegionPackagePolygon polygon in entry.avoid)
                    if (polygon != null && polygon.Contains(x, z)) return false;
            return true;
        }

        /// <summary>
        /// Distance (m) from each point to the nearest place the grass may not stand (outside the area, in an avoid polygon, off
        /// the allowed slots or too steep), on a grid of about a third of routeFeather (0.25-0.5 m), by a two-pass chamfer transform.
        /// </summary>
        private sealed class EdgeField
        {
            private Rect _rect;
            private float _cell;
            private int _width, _height;
            private float[] _distance;

            public static EdgeField Build(RegionPackageGrassScatter owner, RegionPackageGrassSettings entry, RegionPackagePolygon area,
                Rect bounds, MeshCollider[] colliders, float top, float depth)
            {
                float cell = Mathf.Clamp(entry.routeFeather / 3f, .25f, .5f);
                var field = new EdgeField
                {
                    _rect = bounds, _cell = cell,
                    _width = Mathf.Max(1, Mathf.CeilToInt(bounds.width / cell) + 1),
                    _height = Mathf.Max(1, Mathf.CeilToInt(bounds.height / cell) + 1),
                };
                const float far = 1e6f;
                var d = field._distance = new float[field._width * field._height];
                for (int j = 0; j < field._height; j++)
                for (int i = 0; i < field._width; i++)
                {
                    float x = bounds.xMin + i * cell, z = bounds.yMin + j * cell;
                    bool open = InArea(entry, area, x, z) && owner.Ground(colliders, entry, x, z, top, depth, out _, out _);
                    d[i + j * field._width] = open ? far : 0f;
                }
                float straight = cell, diagonal = cell * 1.41421356f;
                int w = field._width, h = field._height;
                for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int k = i + j * w;
                    if (i > 0) d[k] = Mathf.Min(d[k], d[k - 1] + straight);
                    if (j > 0)
                    {
                        d[k] = Mathf.Min(d[k], d[k - w] + straight);
                        if (i > 0) d[k] = Mathf.Min(d[k], d[k - w - 1] + diagonal);
                        if (i < w - 1) d[k] = Mathf.Min(d[k], d[k - w + 1] + diagonal);
                    }
                }
                for (int j = h - 1; j >= 0; j--)
                for (int i = w - 1; i >= 0; i--)
                {
                    int k = i + j * w;
                    if (i < w - 1) d[k] = Mathf.Min(d[k], d[k + 1] + straight);
                    if (j < h - 1)
                    {
                        d[k] = Mathf.Min(d[k], d[k + w] + straight);
                        if (i < w - 1) d[k] = Mathf.Min(d[k], d[k + w + 1] + diagonal);
                        if (i > 0) d[k] = Mathf.Min(d[k], d[k + w - 1] + diagonal);
                    }
                }
                return field;
            }

            /// <summary>Metres inside the nearest edge (0 at it); far from every edge, a large number.</summary>
            public float Inside(float x, float z)
            {
                int i = Mathf.Clamp(Mathf.RoundToInt((x - _rect.xMin) / _cell), 0, _width - 1);
                int j = Mathf.Clamp(Mathf.RoundToInt((z - _rect.yMin) / _cell), 0, _height - 1);
                // The grid edge is the boundary of a blocked cell; half a cell lies on its open side.
                return Mathf.Max(0f, _distance[i + j * _width] - _cell * .5f);
            }
        }

        // Casts down onto the terrain; returns the foot and normal in this component's space.
        private bool Ground(MeshCollider[] colliders, RegionPackageGrassSettings entry, float x, float z, float top, float depth,
            out Vector3 foot, out Vector3 normal)
        {
            foot = default;
            normal = default;
            Vector3 origin = transform.TransformPoint(new Vector3(x, 0f, z));
            var ray = new Ray(new Vector3(origin.x, top, origin.z), Vector3.down);
            RaycastHit best = default;
            MeshCollider bestCollider = null;
            float bestDistance = float.MaxValue;
            foreach (MeshCollider collider in colliders)
            {
                if (collider.Raycast(ray, out RaycastHit hit, depth) && hit.distance < bestDistance)
                {
                    best = hit;
                    bestCollider = collider;
                    bestDistance = hit.distance;
                }
            }
            if (!bestCollider) return false;
            Vector3 localNormal = transform.InverseTransformDirection(best.normal).normalized;
            if (localNormal.y < entry.minNormalY) return false;
            if (entry.slots is { Length: > 0 } && !SlotAllowed(bestCollider, best.triangleIndex, entry.slots)) return false;
            foot = transform.InverseTransformPoint(best.point);
            normal = localNormal;
            return true;
        }

        // The hit triangle's material slot, by the name it has in the model (Blender), or else by its current material.
        private bool SlotAllowed(MeshCollider collider, int triangle, string[] slots)
        {
            Mesh mesh = collider.sharedMesh;
            var renderer = collider.GetComponent<Renderer>();
            if (!mesh || !renderer || triangle < 0) return false;
            string[] names = originalSlots?.FirstOrDefault(s => s != null && s.renderer == renderer)?.names
                ?? renderer.sharedMaterials.Select(m => m ? m.name : "").ToArray();
            int index = triangle * 3;
            for (int s = 0; s < mesh.subMeshCount && s < names.Length; s++)
            {
                SubMeshDescriptor sub = mesh.GetSubMesh(s);
                if (index < sub.indexStart || index >= sub.indexStart + sub.indexCount) continue;
                return slots.Any(slot => names[s].StartsWith(slot, StringComparison.OrdinalIgnoreCase));
            }
            return false;
        }

        private RegionGrasslandCover.MeadowCurtainMesh Curtains(Dictionary<Vector2Int, RegionGrasslandCover.MeadowCurtainMesh> tiles, Vector3 foot)
        {
            var key = new Vector2Int(Mathf.FloorToInt(foot.x / TileMetres), Mathf.FloorToInt(foot.z / TileMetres));
            if (!tiles.TryGetValue(key, out RegionGrasslandCover.MeadowCurtainMesh mesh))
                tiles.Add(key, mesh = new RegionGrasslandCover.MeadowCurtainMesh());
            return mesh;
        }

        private void AddTile(Mesh mesh, Material material)
        {
            if (!mesh) return;
            mesh.hideFlags = HideFlags.DontSave;
            _owned.Add(mesh);
            var node = new GameObject(mesh.name) { hideFlags = HideFlags.DontSave | HideFlags.NotEditable };
            node.layer = gameObject.layer;
            node.transform.SetParent(transform, false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        // Metres between near plants. The accepted meadow plants roughly one plant per its own height, with curtains 2.2-2.8 times that wide.
        private static float NearSpacing(RegionPackageGrassSettings entry, Vector2 heightRange) =>
            Mathf.Max(entry.nearSpacing, .22f, (heightRange.x + heightRange.y) * .5f * .75f);

        // One near-field plant: three near-parallel wide boards along the wind, and close to the walk and the ground view dense 3D blades.
        // leafTemplate != null (main blade geometry pilot) swaps only the three boards for that leaf geometry; the accent blades and the
        // near sward passes below stay. Returns the pilot triangles added.
        private static int NearColony(RegionGrasslandCover.MeadowCurtainMesh colonies, Vector3 ground, Vector3 normal,
            float growth, float size, float variant, float reach, RegionPackageGrassSettings entry, Vector2 heightRange, float spacing,
            bool rootBreakup, float rootAmount, int ix, int iz, uint salt, float wind, RegionGrasslandCover.BladeTemplate leafTemplate = null,
            RegionGrasslandCover.BakedMid bakedMid = null)
        {
            float patch = Mathf.Lerp(.9f, 1.12f, Mathf.PerlinNoise(ground.x * .73f + 41f, ground.z * .69f + 3f));
            float height = Mathf.Lerp(heightRange.x, heightRange.y, .55f * growth + .45f * size) * patch;
            float far = Ramp(8f, entry.nearReach, reach);
            float width = spacing * Mathf.Lerp(2.2f, 2.8f, size) * Mathf.Lerp(1f, 1.2f, far);
            Vector2 slope = Slope(normal);
            Color32 tint = Tint(growth, size, rootBreakup, rootAmount);
            float jitter = (RegionNoise.Hash01(ix, iz, salt + 16) - .5f) * .5f;
            Vector3 foot = ground - Vector3.up * (.065f * height);
            // The pale dry-grass tile only in the accent share (a spread of pale heads, not every plant).
            int accentTile = Mathf.Repeat(variant * 7.31f + size * 3.7f, 1f) < entry.accent ? 2 : 0;
            int primaryTile = growth > .52f || variant > .58f ? 1 : 0;
            int pilotTriangles = 0;
            if (leafTemplate != null)
                pilotTriangles = PlantBladeGeometry(colonies, leafTemplate, ground - Vector3.up * .02f, normal, Tint(growth, size, false, 0f),
                    wind, width * .5f, height * MainBladeNearHeight, false, ix, iz, salt + 9002u, bakedMid != null);
            else
                colonies.PlantColony(foot, normal, slope, tint, wind + jitter, width, height, primaryTile, accentTile);
            // A few curved 3D fine blades fuzz the board tops.
            if (reach < 16f && RegionNoise.Hash01(ix, iz, salt + 17) < Mathf.Lerp(.55f, .12f, Ramp(3f, 16f, reach)))
                colonies.PlantAccentBlades(foot, normal, slope, growth, 1f, size, wind, ix, iz, salt + 18, spacing,
                    Mathf.Clamp(height / .74f, .1f, 1.6f));
            // Within nearBlades of the camera up to 18 more blades per plant (about 230 per square metre at 0.28 m spacing), as tall
            // as the boards, give the sward 3D depth at the feet. They are planted along the whole walk but drawn only near the eye
            // (shader). The boards stay: blades alone leave the turf bare, and dissolving the boards darkened the meadow by a third.
            float bladeReach = Mathf.Min(entry.nearBlades, entry.nearReach);
            if (reach < bladeReach)
            {
                int passes = reach < bladeReach * .7f ? 3 : 2;
                float scale = Mathf.Clamp(height / .52f, .1f, 1.8f);
                for (int pass = 0; pass < passes; pass++)
                    colonies.PlantAccentBlades(foot, normal, slope, growth, 1f, size, wind, ix, iz, salt + 18 + 97u * (uint)(pass + 1),
                        spacing, scale, nearSwardOnly: true);
            }
            return pilotTriangles;
        }

        /// <summary>
        /// One plant of main blade geometry: the template turned by the plant's wind plus a bounded stable spread, flipped for half of the
        /// plants, scaled by a small stable jitter on radius (+-8%) and height (+-6%). Every draw is a hash of the plant's grid cell, so
        /// it never changes the plants the placement rule chose. Returns the triangles added.
        /// </summary>
        private static int PlantBladeGeometry(RegionGrasslandCover.MeadowCurtainMesh tile, RegionGrasslandCover.BladeTemplate template,
            Vector3 foot, Vector3 normal, Color32 tint, float wind, float radius, float height, bool wideTier, int ix, int iz, uint salt,
            bool withBakedMid = false)
        {
            float spread = (RegionNoise.Hash01(ix, iz, salt + 1u) - .5f) * 2f * MainBladeYawSpread;
            bool mirror = RegionNoise.Hash01(ix, iz, salt + 2u) > .5f;
            float radiusJitter = Mathf.Lerp(.92f, 1.08f, RegionNoise.Hash01(ix, iz, salt + 3u));
            float heightJitter = Mathf.Lerp(.94f, 1.06f, RegionNoise.Hash01(ix, iz, salt + 4u));
            int triangles = tile.PlantBladeGeometry(template, foot, normal, Slope(normal), tint, wind, spread, radius * radiusJitter,
                height * heightJitter, mirror, wideTier);
            // RES-013 hybrid: the card of the same plant, with its leaves' yaw, mirror, radius and height (the same jitter draws), so the two
            // read as one plant on either side of the handover. Its triangles are not counted with the leaves (cap and metrics stay the leaves').
            if (withBakedMid)
                tile.PlantBakedMid(foot, normal, tint, wind + spread, mirror, radius * radiusJitter, height * heightJitter);
            return triangles;
        }

        /// <summary>
        /// Whether a plant of the main blade geometry pilot takes leaves: inside the slice (package z range and route margin), by a stable
        /// hash that rises from 0 at the slice edge to 1 over <see cref="MainCanopyBlend"/> metres, and while the entry's leaf triangles
        /// stay under <see cref="MainBladeTriangleCap"/>. The hashes and the slice are candidate A's, so the same plant sites are chosen.
        /// </summary>
        private static bool InMainCanopyPilot(RegionPackageGrassSettings entry, float x, float z, float margin, float pick,
            int triangles, int plantTriangles)
        {
            if (triangles + plantTriangles > MainBladeTriangleCap) return false;
            Vector2 range = entry.MainCanopyZ;
            float inside = Mathf.Min(Mathf.Min(z - range.x, range.y - z), entry.mainCanopyMargin - margin);
            return inside > 0f && pick < Mathf.SmoothStep(0f, 1f, Ramp(0f, MainCanopyBlend, inside));
        }

        // The meadow's shared wind field at a package position (the seed only shifts which swell a package gets).
        private static float WindAt(float x, float z, int seed) =>
            RegionGrasslandCover.MeadowWindAngle(x + seed * 13.7f, z - seed * 5.3f);

        // Margin stems use the spare per-card baked sun channel; the shader restores this package's constant sun value.
        private static Color32 Tint(float growth, float variety, bool rootBreakup, float rootAmount) =>
            new Color32((byte)(255 * growth), (byte)(255 * variety), rootBreakup ? (byte)(255 * rootAmount) : (byte)249, 46);
        private static Vector2 Slope(Vector3 normal) => new Vector2(-normal.x, -normal.z) / Mathf.Max(.2f, normal.y);
        private static float Ramp(float from, float to, float value) => Mathf.Clamp01((value - from) / (to - from));

        private static float Distance(Vector3[] points, float x, float z)
        {
            float best = float.MaxValue;
            foreach (Vector3 p in points) best = Mathf.Min(best, (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z));
            return Mathf.Sqrt(best);
        }

        private float RouteDistance(float x, float z)
        {
            var point = new Vector2(x, z);
            float best = float.MaxValue;
            for (int i = 1; i < route.Length; i++)
            {
                var a = new Vector2(route[i - 1].x, route[i - 1].z);
                var b = new Vector2(route[i].x, route[i].z);
                Vector2 ab = b - a;
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
                best = Mathf.Min(best, Vector2.Distance(point, a + ab * t));
            }
            return best;
        }

        private Rect NearBounds(Rect area, float reach)
        {
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (Vector3 s in stands)
            {
                minX = Mathf.Min(minX, s.x - reach); maxX = Mathf.Max(maxX, s.x + reach);
                minZ = Mathf.Min(minZ, s.z - reach); maxZ = Mathf.Max(maxZ, s.z + reach);
            }
            return Rect.MinMaxRect(Mathf.Max(minX, area.xMin), Mathf.Max(minZ, area.yMin), Mathf.Min(maxX, area.xMax), Mathf.Min(maxZ, area.yMax));
        }

        private Rect LocalBounds(MeshCollider[] colliders)
        {
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (MeshCollider collider in colliders)
            {
                Bounds b = collider.bounds;
                foreach (Vector3 corner in new[] { b.min, b.max, new Vector3(b.min.x, 0f, b.max.z), new Vector3(b.max.x, 0f, b.min.z) })
                {
                    Vector3 local = transform.InverseTransformPoint(corner);
                    minX = Mathf.Min(minX, local.x); maxX = Mathf.Max(maxX, local.x);
                    minZ = Mathf.Min(minZ, local.z); maxZ = Mathf.Max(maxZ, local.z);
                }
            }
            return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        }

        private static void Release(UnityEngine.Object target)
        {
            if (!target) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }
}
