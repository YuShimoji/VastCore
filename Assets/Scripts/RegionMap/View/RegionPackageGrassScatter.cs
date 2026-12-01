using System;
using System.Collections.Generic;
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
    /// One <c>grassScatter</c> entry of an environment package's layout.json. The grass is the grassland package's
    /// accepted meadow (RegionGrasslandCover: wide curtains combed in one shared wind direction, overlapping into a continuous sward,
    /// with curved fine blades near a visitor). Nothing is planted as small randomly turned cards.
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
        /// <summary>Curtain height range (m) and the share of candidate points that grow, from sparse to lush patches.</summary>
        public float[] height = { 0.22f, 0.54f };
        public float[] coverage = { 0.42f, 0.95f };
        public float minNormalY = 0.7f;
        /// <summary>Metres kept clear on each side of the walking route.</summary>
        public float routeClearance = 0.75f;
        /// <summary>Share (0-1) of wide curtains that carry the pale dry-grass tile. It reads as a white fan head when every plant has it.</summary>
        public float accent = 0.12f;
        /// <summary>Leaf tint (#RRGGBB, multiplies the meadow atlas). Empty: the atlas colour.</summary>
        public string tint = "";
        public int seed = 1;
        public string source = "";

        public Vector2 Height => height is { Length: 2 } ? new Vector2(height[0], height[1]) : new Vector2(0.22f, 0.54f);
        public Vector2 Coverage => coverage is { Length: 2 } ? new Vector2(coverage[0], coverage[1]) : new Vector2(0.42f, 0.95f);

        public RegionPackagePolygon Area => new RegionPackagePolygon { points = area ?? Array.Empty<float>() };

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
            if (accent < 0f || accent > 1f)
                throw new ArgumentException("grassScatter " + name + ": accent is a share within 0-1 in " + where);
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
            if (!ground || scatters == null || scatters.Length == 0) return;
            MeshCollider[] colliders = ground.GetComponentsInChildren<MeshCollider>();
            if (colliders.Length == 0) return;
            Physics.SyncTransforms();
            Material shared = RegionGrasslandCover.CreateMaterial(RegionGrasslandStyle.Colonies);
            if (!shared) throw new InvalidOperationException("The meadow grass shader is required for grassScatter.");
            _owned.Add(shared);
            foreach (RegionPackageGrassSettings entry in scatters)
                Plant(entry, colliders, shared);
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
        }

        private void Plant(RegionPackageGrassSettings entry, MeshCollider[] colliders, Material shared)
        {
            Material material = shared;
            if (!string.IsNullOrEmpty(entry.tint) && ColorUtility.TryParseHtmlString(entry.tint, out Color tint))
            {
                material = new Material(shared) { name = "Meadow grass " + entry.name, hideFlags = HideFlags.DontSave };
                material.SetVector("_MeadowLeafTint", new Vector4(tint.r, tint.g, tint.b, 1f));
                _owned.Add(material);
            }

            RegionPackagePolygon area = entry.Area;
            Rect bounds = area.points.Length >= 6 ? area.Bounds() : LocalBounds(colliders);
            float top = colliders.Max(c => c.bounds.max.y) + 5f;
            float depth = top - colliders.Min(c => c.bounds.min.y) + 10f;
            var tiles = new Dictionary<Vector2Int, RegionGrasslandCover.MeadowCurtainMesh>();
            var nearTiles = new Dictionary<Vector2Int, RegionGrasslandCover.MeadowCurtainMesh>();
            Vector2 heightRange = entry.Height, coverage = entry.Coverage;
            uint salt = 4211u + (uint)entry.seed * 7919u;

            // Wide curtains over the whole area.
            int columns = Mathf.CeilToInt(bounds.width / entry.spacing), rows = Mathf.CeilToInt(bounds.height / entry.spacing);
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
            {
                float x = bounds.xMin + (i + RegionNoise.Hash01(i, j, salt)) * entry.spacing;
                float z = bounds.yMin + (j + RegionNoise.Hash01(i, j, salt + 1)) * entry.spacing;
                float growth = Mathf.PerlinNoise(x * .22f + 15f + entry.seed, z * .15f + 1f);
                float keep = Mathf.Lerp(coverage.x, coverage.y, Ramp(.3f, .62f, growth));
                if (RegionNoise.Hash01(i, j, salt + 2) > keep || !Allowed(entry, area, x, z)) continue;
                if (!Ground(colliders, entry, x, z, top, depth, out Vector3 foot, out Vector3 normal)) continue;
                float variety = RegionNoise.Hash01(i, j, salt + 3);
                float height = Mathf.Lerp(heightRange.x, heightRange.y, growth);
                // Every curtain leans with the meadow's shared wind field (a small per-plant jitter only), as the accepted meadow does:
                // random turns cross neighbouring boards into the plus and cross shapes that read as cut-out cards.
                float wind = WindAt(x, z, entry.seed) + (RegionNoise.Hash01(i, j, salt + 4) - .5f) * .56f;
                Curtains(tiles, foot).Plant(foot - Vector3.up * (.25f * height), normal, Slope(normal), Tint(growth, variety),
                    wind, entry.spacing * Mathf.Lerp(1.25f, 1.91f, variety), height,
                    variety > .81f ? 3 : 0, false, RegionNoise.Hash01(i, j, salt + 5) < entry.accent ? 2 : 0);
                Planted++;
            }

            // Near a visitor: the grassland's continuous colonies (RegionGrasslandCover BuildColonies, detail ring). Each plant is a fan of
            // three wide curtains about 2.2-2.8 times the planting spacing across, all leaning with the shared wind field, so neighbours
            // overlap into one sward with no bare ground between them and no crossed boards. Curved 3D fine blades fuzz the edge close to the visitor.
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
                    if (RegionNoise.Hash01(i, j, salt + 13) > keep || !Allowed(entry, area, x, z)) continue;
                    if (!Ground(colliders, entry, x, z, top, depth, out Vector3 foot, out Vector3 normal)) continue;
                    NearColony(Curtains(nearTiles, foot), foot, normal, growth, RegionNoise.Hash01(i, j, salt + 14),
                        RegionNoise.Hash01(i, j, salt + 15), reach, entry, heightRange, spacing, i, j, salt, WindAt(x, z, entry.seed));
                    Planted++;
                }
            }

            foreach (var (key, mesh) in tiles.Select(p => (p.Key, p.Value)))
                AddTile(mesh.ToMesh($"{entry.name} curtains {key.x},{key.y}"), material);
            foreach (var (key, mesh) in nearTiles.Select(p => (p.Key, p.Value)))
                AddTile(mesh.ToMesh($"{entry.name} near {key.x},{key.y}"), material);
        }

        private bool Allowed(RegionPackageGrassSettings entry, RegionPackagePolygon area, float x, float z)
        {
            if (area.points.Length >= 6 && !area.Contains(x, z)) return false;
            if (entry.avoid != null)
                foreach (RegionPackagePolygon polygon in entry.avoid)
                    if (polygon != null && polygon.Contains(x, z)) return false;
            return entry.routeClearance <= 0f || route.Length < 2 || RouteDistance(x, z) >= entry.routeClearance;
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

        // One near-field plant, as RegionGrasslandCover builds the detail ring: three wide curtains sharing one wind direction.
        private static void NearColony(RegionGrasslandCover.MeadowCurtainMesh colonies, Vector3 ground, Vector3 normal,
            float growth, float size, float variant, float reach, RegionPackageGrassSettings entry, Vector2 heightRange, float spacing,
            int ix, int iz, uint salt, float wind)
        {
            float patch = Mathf.Lerp(.9f, 1.12f, Mathf.PerlinNoise(ground.x * .73f + 41f, ground.z * .69f + 3f));
            float height = Mathf.Lerp(heightRange.x, heightRange.y, .55f * growth + .45f * size) * patch;
            float far = Ramp(8f, entry.nearReach, reach);
            float width = spacing * Mathf.Lerp(2.2f, 2.8f, size) * Mathf.Lerp(1f, 1.2f, far);
            Vector2 slope = Slope(normal);
            Color32 tint = Tint(growth, size);
            float jitter = (RegionNoise.Hash01(ix, iz, salt + 16) - .5f) * .24f;
            Vector3 foot = ground - Vector3.up * (.065f * height);
            // The pale dry-grass tile only in the accent share (a spread of pale heads, not every plant).
            int accentTile = Mathf.Repeat(variant * 7.31f + size * 3.7f, 1f) < entry.accent ? 2 : 0;
            int primaryTile = growth > .52f || variant > .58f ? 1 : 0;
            colonies.PlantColony(foot, normal, slope, tint, wind + jitter, width, height, primaryTile, accentTile);
            // Within the visitor's close range, curved 3D fine blades fuzz the sward instead of adding more crossing cards.
            if (reach < 16f && RegionNoise.Hash01(ix, iz, salt + 17) < Mathf.Lerp(.55f, .12f, Ramp(3f, 16f, reach)))
                colonies.PlantAccentBlades(foot, normal, slope, growth, 1f, size, wind, ix, iz, salt + 18, spacing,
                    Mathf.Clamp(height / .74f, .1f, 1.6f));
        }

        // The meadow's shared wind field at a package position (the seed only shifts which swell a package gets).
        private static float WindAt(float x, float z, int seed) =>
            RegionGrasslandCover.MeadowWindAngle(x + seed * 13.7f, z - seed * 5.3f);

        // Channels: growth, variety, blade mix, moisture (the grassland package's meadow).
        private static Color32 Tint(float growth, float variety) => new Color32((byte)(255 * growth), (byte)(255 * variety), 249, 46);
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
