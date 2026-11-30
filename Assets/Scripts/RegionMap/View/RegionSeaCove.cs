using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// A sea-cliff cove: bedded limestone cliffs with sea caves and a tidal notch, two stacks, a headland arch,
    /// a shingle beach and clear shallows over wave-cut ledges. Local metres: +x along the coast, +z inland,
    /// sea level at y = 0. Broken-rock parts sculpted in Blender (scripts/blender/build_sea_cove_rocks.py) form the
    /// cliff face, the stacks and the arch; a procedural wall mesh stands a few metres behind them for collision
    /// and for the coast beyond.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RegionSeaCove : MonoBehaviour
    {
        public const string Label = "海食崖の入り江";
        public const string Resource = "RegionMap3D/SeaCliffCove";
        public const int SampleSeed = 9;

        private const string Surfaces = "RegionMap3D/Surfaces/";
        private const string Parts = "RegionMap3D/SeaCove/";
        // The cliff parts stand along this stretch of coast; the procedural wall steps back behind them.
        private const float PartsFrom = -30f, PartsTo = 320f, Setback = 3.5f, PartWidth = 26f, CaveRadius = 6.3f;
        private const string Meadow = "MapGenerator/Textures/Grass005_1K-JPG/Grass005_1K-JPG_";
        private const float BeachTop = 2.3f;
        private const float CaveLimit = 10f;
        private const float CapDepth = CaveLimit + 5f;
        private const float Lean = .085f;

        private static readonly Vector4[] Caves =
        {
            // x, half width, height, depth
            new Vector4(58f, 7.2f, 8.6f, 9.2f),
            new Vector4(89f, 5.8f, 6.8f, 8.1f),
        };

        private static readonly Vector4[] Stacks =
        {
            // x, z, radius, height: the broad stack in the bay and the tall one off the headland
            new Vector4(70f, -19f, 12.5f, 19f),
            new Vector4(117f, -89f, 7.6f, 27f),
        };

        // Part name and the radius it was sculpted at, in the order of Stacks.
        private static readonly (string Name, float Radius)[] StackParts = { ("CoveStackBroad", 12f), ("CoveStackTall", 7.2f) };

        private static readonly Vector2[] RouteKeys =
        {
            new Vector2(-118f, 62f), new Vector2(-98f, 40f), new Vector2(-88f, 18f), new Vector2(-80f, 2f),
            new Vector2(-62f, -10f), new Vector2(-32f, -15f), new Vector2(-2f, -18f), new Vector2(26f, -14f),
        };

        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private GameObject _land, _cover, _stones;
        private Material _ground, _water;
        private Vector3[] _route;
        private readonly List<Vector3> _ledges = new List<Vector3>();
        private readonly List<(Vector3 Point, Vector3 Normal)> _crowns = new List<(Vector3, Vector3)>();
        private readonly List<Vector2> _stands = new List<Vector2>();
        private const float NearReach = 30f;

        /// <summary>Finds a coastal cell below high ground that faces open sea. Any seed can hold a cove.</summary>
        public static bool TryFindCove(RegionData region, out Vector2 map, out Vector2 seaward)
        {
            map = default;
            seaward = Vector2.down;
            if (region == null) return false;
            int n = region.Resolution;
            int radius = Mathf.Clamp(Mathf.RoundToInt(1300f / region.CellMeters), 2, n / 12);
            float river = region.Downstream != null ? RegionGenerator.RiverThreshold(region) * .6f : float.PositiveInfinity;
            float best = float.NegativeInfinity;
            int site = -1;
            Vector2 bestSea = Vector2.zero;
            for (int y = radius; y < n - radius; y++)
            for (int x = radius; x < n - radius; x++)
            {
                int i = x + y * n;
                float h = region.Height[i];
                if (h <= 0f || h > 70f || (region.Flow != null && region.Flow[i] >= river)) continue;
                RegionBiome biome = region.Biome[i];
                if (biome == RegionBiome.Desert || biome == RegionBiome.Snow || biome == RegionBiome.Tundra || biome == RegionBiome.Lake) continue;
                bool shore = false;
                for (int dy = -1; dy <= 1 && !shore; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (region.Biome[i + dx + dy * n] == RegionBiome.Ocean) { shore = true; break; }
                if (!shore) continue;

                float relief = 0f;
                int sea = 0, total = 0;
                var towardSea = Vector2.zero;
                for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx * dx + dy * dy > radius * radius) continue;
                    int near = i + dx + dy * n;
                    total++;
                    if (region.Biome[near] == RegionBiome.Ocean)
                    {
                        sea++;
                        towardSea += new Vector2(dx, dy);
                    }
                    else relief = Mathf.Max(relief, region.Height[near] - h);
                }
                float open = sea / (float)total;
                if (relief < 70f || open < .22f || open > .62f || towardSea.sqrMagnitude < 1f) continue;
                // A straight, high coast reads best; cap the relief so a mountain wall does not dominate.
                float score = Mathf.Min(relief, 360f) - Mathf.Abs(open - .42f) * 520f - Mathf.Abs(h - 18f) * 1.6f;
                if (score <= best) continue;
                best = score;
                site = i;
                bestSea = towardSea.normalized;
            }
            if (site < 0) return false;
            map = new Vector2(region.MapXFromCell(site), region.MapYFromCell(site));
            seaward = bestSea;
            return true;
        }

        private void Start() => Build(SampleSeed);

        public void Build(int seed)
        {
            if (_land) return;
            var source = RegionPropAssetRegistry.LoadFromResources();
            if (!source) throw new InvalidOperationException("The sea cove needs the shared natural prop registry.");
            _ground = Own(new Material(ShaderFor("RegionCoveGround")) { name = "Cove grass, sand, limestone and shingle" });
            SetSurface(_ground, "Grass", Meadow + "Color", Meadow + "NormalGL", Meadow + "Roughness", Meadow + "AmbientOcclusion", Meadow + "Displacement");
            const string sand = Surfaces + "Sand/Ground054_1K-JPG_";
            SetSurface(_ground, "Sand", sand + "Color", sand + "NormalGL", sand + "Roughness", sand + "AmbientOcclusion", sand + "Displacement");
            const string rock = Surfaces + "Cliff/rock_boulder_cracked_";
            SetSurface(_ground, "Rock", rock + "diff_1k", rock + "nor_gl_1k", rock + "rough_1k", rock + "ao_1k", rock + "disp_1k");
            const string shingle = Surfaces + "Wash/Ground007_1K-JPG_";
            SetSurface(_ground, "Shingle", shingle + "Color", shingle + "NormalGL", shingle + "Roughness", shingle + "AmbientOcclusion", shingle + "Displacement");
            _ground.SetTexture("_MeadowFarCanopy", RegionGrasslandCover.FarCanopyTexture());
            _ground.SetFloat("_SeaLevel", transform.position.y);
            _water = Own(new Material(ShaderFor("RegionCoveWater")) { name = "Clear cove shallows and open sea" });

            _route = BuildRoute();
            _land = Group(transform, "Cliffs, beach and sea floor").gameObject;
            var ground = TerrainMesh();
            AddMesh(_land.transform, "Cove terrain", ground, _ground, true).gameObject.AddComponent<MeshCollider>().sharedMesh = ground;
            var wall = CliffMesh();
            AddMesh(_land.transform, "Limestone cliff", wall, _ground, true).gameObject.AddComponent<MeshCollider>().sharedMesh = wall;
            BuildRockParts(Group(_land.transform, "Broken limestone cliff, stacks and arch"), new Random(seed ^ 5113));
            AddMesh(transform, "Sea surface", SeaMesh(), _water, false);
            _stones = Group(transform, "Fallen blocks and cobbles").gameObject;
            BuildStones(source, new Random(seed));
            _cover = Group(transform, "Clifftop grass and ledge tufts").gameObject;
            BuildCover(new Random(seed ^ 77291), wall);
        }

        public Vector3[] WalkPoints()
        {
            var points = new Vector3[_route.Length];
            for (int i = 0; i < points.Length; i++) points[i] = transform.TransformPoint(_route[i]);
            return points;
        }

        /// <summary>Review viewpoints in local metres: eye then target.</summary>
        /// <remarks>
        /// Standing in the turf 14 m back from the rim on the west side of the bay, looking along the cliff to the
        /// arch and the stacks. Further forward the eye looks straight down on the grass, where the crossed meadow
        /// cards show as stars, and stands over the broken-rock parts' crowns; the beach is left to the shore view.
        /// </remarks>
        public static (Vector3 Eye, Vector3 Look) Overlook() => OverlookAt(-22f, 14f, 12f, 100f);

        /// <summary>A standing eye <paramref name="inland"/> metres back from the coastline at <paramref name="x"/>.</summary>
        public static (Vector3 Eye, Vector3 Look) OverlookAt(float x, float inland, float pitch, float heading)
        {
            float z = Coast(x) + inland;
            var eye = new Vector3(x, Surface(x, z) + 1.7f, z);
            Vector3 view = Quaternion.Euler(pitch, heading, 0f) * Vector3.forward;
            return (eye, eye + view * 100f);
        }

        public static (Vector3 Eye, Vector3 Look) Shoreline()
        {
            // Low on the beach below the caves, with the arch showing between the cliff and the big stack.
            float x = 10f;
            float z = Coast(x) - 18f;
            var eye = new Vector3(x, Surface(x, z) + 1.62f, z);
            return (eye, eye + Quaternion.Euler(3f, 90f + 12f, 0f) * Vector3.forward * 100f);
        }

        public void SetCoverVisible(bool visible)
        {
            _cover.SetActive(visible);
            _stones.SetActive(visible);
        }

        public void SetGroundColourVisible(bool visible) => _ground.SetFloat("_Clay", visible ? 0f : 1f);

        public void SetWaterTime(float seconds)
        {
            _water.SetFloat("_FixedTime", seconds);
            _ground.SetFloat("_FixedTime", seconds);
        }

        // ---------- Shape ----------

        internal static float Coast(float x) =>
            58f * Bell(x - 35f, 72f) - 47f * Bell(x - 190f, 47f) + 2.2f * Mathf.Sin(x * .031f) + 1.1f * Mathf.Sin(x * .083f + 1f);

        private static float CoastSlope(float x) => (Coast(x + .25f) - Coast(x - .25f)) * 2f;

        private static float Distance(float x, float z)
        {
            float slope = CoastSlope(x);
            return (z - Coast(x)) / Mathf.Sqrt(1f + slope * slope);
        }

        private static float CliffMask(float x) => Ramp(-70f, -15f, x);
        private static float Beachiness(float x) => Ramp(-112f, -84f, x) * (1f - Ramp(72f, 100f, x));

        private static float Rim(float x)
        {
            float cliff = 28f + 4.5f * Mathf.Sin(x * .013f + .7f) + 2.2f * Mathf.Sin(x * .041f) - 5f * Bell(x - 190f, 60f);
            return Mathf.Lerp(BeachTop, cliff, CliffMask(x));
        }

        private static float Plateau(float x, float d)
        {
            float mask = CliffMask(x);
            float slope = Mathf.Lerp(.36f, .2f, mask);
            float rise = slope * d * (1f - .5f * Ramp(45f, 170f, d));
            float lip = -1.4f * mask * (1f - Ramp(0f, 5.5f, d));
            float roll = (Mathf.PerlinNoise(x * .011f + 3f, d * .012f + 8f) - .5f) * 18f * Ramp(25f, 220f, d)
                + Ridge(x, d, 260f, 700f, 900f, 520f, 150f) + Ridge(x, d, -620f, 860f, 760f, 620f, 120f);
            float grain = (Mathf.PerlinNoise(x * .13f + 11f, d * .15f + 2f) - .5f) * .55f * Ramp(1f, 6f, d);
            return Rim(x) + rise + lip + roll + grain;
        }

        private static float Ridge(float x, float d, float cx, float cd, float rx, float rd, float h)
        {
            float dx = (x - cx) / rx, dd = (d - cd) / rd;
            float r = Mathf.Sqrt(dx * dx + dd * dd);
            return r >= 1f ? 0f : h * Mathf.Pow(1f - r, 1.6f);
        }

        /// <summary>Sea floor and beach; continues flat under the cliff so caves keep their floor.</summary>
        private static float Floor(float x, float z, float d)
        {
            float t = Mathf.Max(0f, -d);
            float beach = BeachTop - .03f * Mathf.Min(t, 6f) - .115f * Mathf.Clamp(t - 6f, 0f, 32f) - .03f * Mathf.Max(0f, t - 38f);
            float rocky = -.75f - .045f * t + .25f * Mathf.Sin(x * .09f);
            float y = Mathf.Lerp(rocky, beach, Beachiness(x));
            y -= .075f * Mathf.Max(0f, -z - 110f) * (1f - .55f * Ramp(260f, 900f, -z));
            // Shelves stay a metre or more under the surface, so they read through clear water instead of breaking it.
            y = Mathf.Lerp(y, Mathf.Max(y, -1.05f - .9f * Mathf.PerlinNoise(x * .21f, z * .19f)), LedgeMask(x, z, t));
            y = Mathf.Max(y, Mathf.Lerp(y, -.7f, Platform(x, z)));
            y += (Mathf.PerlinNoise(x * .37f + 4f, z * .33f + 9f) - .5f) * .16f;
            return y;
        }

        /// <summary>0..1 strength of the elongated wave-cut ledges under the shallows.</summary>
        private static float Ledges(float x, float z)
        {
            float warp = Mathf.PerlinNoise(x * .024f + 31f, z * .024f + 7f);
            float bands = Mathf.Sin((x * .36f + z * .93f) * .23f + warp * 5.5f);
            float patch = Mathf.PerlinNoise(x * .041f + z * .017f + 5f, z * .052f - x * .008f);
            return Ramp(.48f, .66f, patch) * Ramp(-.35f, .55f, bands);
        }

        private static float LedgeMask(float x, float z, float t) =>
            Ledges(x, z) * Ramp(20f, 34f, t) * (1f - Ramp(95f, 125f, t)) * Ramp(-40f, -10f, x) * (1f - Ramp(170f, 200f, x));

        /// <summary>Wave-cut platform around the stacks and the arch foot.</summary>
        private static float Platform(float x, float z)
        {
            float best = 0f;
            foreach (Vector4 s in Stacks)
            {
                float r = Vector2.Distance(new Vector2(x, z), new Vector2(s.x, s.y)) - s.z;
                best = Mathf.Max(best, 1f - Ramp(1.5f, 9f + s.z * .35f, r));
            }
            Vector3 foot = ArchFootB();
            float arch = Vector2.Distance(new Vector2(x, z), new Vector2(foot.x, foot.z)) - 6f;
            return Mathf.Max(best, 1f - Ramp(1f, 9f, arch));
        }

        /// <summary>The walkable top surface: cap and plateau inland, beach and sea floor seaward.</summary>
        internal static float Surface(float x, float z)
        {
            float d = Distance(x, z);
            return d >= 0f ? Plateau(x, d) : Floor(x, z, d);
        }

        private static float Recess(float x, float y, float foot, float top)
        {
            float tall = top - foot;
            float wall = Ramp(1f, 7f, tall);
            float recess = -Lean * (top - y) * wall;
            // Buttresses and shallow bays a few tens of metres across, so the face is not one flat curtain.
            recess += (Mathf.PerlinNoise(x * .043f + 1.3f, y * .021f + 6.2f) - .5f) * 6.5f;
            // Thick beds cut by vertical joints that run through several beds. Each block steps in or out, and the
            // step is spread over a chamfer wider than one vertex row so the edges do not turn into spikes.
            float bedPhase = BedPhase(x, y);
            float jointPhase = JointPhase(x, y);
            int bed = Mathf.FloorToInt(bedPhase), joint = Mathf.FloorToInt(jointPhase);
            float fb = bedPhase - bed, fj = jointPhase - joint;
            float sj = Ramp(.88f, 1f, fj), sb = Ramp(.84f, 1f, fb);
            float lower = Mathf.Lerp(Hash(bed * 73 + joint * 911), Hash(bed * 73 + (joint + 1) * 911), sj);
            float upper = Mathf.Lerp(Hash((bed + 1) * 73 + joint * 911), Hash((bed + 1) * 73 + (joint + 1) * 911), sj);
            recess += (Mathf.Lerp(lower, upper, sb) - .5f) * 2.4f;
            recess += .85f * JointGroove(x, y);
            recess += .4f * (1f - Ramp(0f, .12f, Mathf.Min(fb, 1f - fb)));
            recess += (Mathf.PerlinNoise(x * .21f + 2f, y * .23f + 5f) - .5f) * .5f;
            float sea = Ramp(.9f, -.6f, foot);
            recess += 1.7f * Bell(y - .95f, 1.25f) * sea;
            recess += .7f * Bell(y - foot - .7f, 1.1f) * (1f - sea);
            foreach (Vector4 c in Caves)
            {
                float u = (x - c.x) / c.y, v = Mathf.Max(0f, y - foot + .4f) / c.z;
                float inside = 1f - u * u - v * v;
                if (inside > 0f) recess += c.w * Mathf.Pow(inside, .42f);
            }
            recess *= wall;
            recess *= 1f - Ramp(top - 1.6f, top, y);
            return Mathf.Min(recess, CaveLimit);
        }

        /// <summary>1 inside a vertical joint groove of the bedded face, 0 on the block faces.</summary>
        private static float JointGroove(float x, float y)
        {
            float jointPhase = JointPhase(x, y);
            int joint = Mathf.FloorToInt(jointPhase + .5f);
            float fj = jointPhase - Mathf.Floor(jointPhase);
            // Not every joint opens into a cleft; some blocks meet along a closed seam.
            float open = Ramp(.25f, .45f, Hash(joint * 389 + 17));
            return open * (1f - Ramp(0f, .08f, Mathf.Min(fj, 1f - fj)));
        }

        // Uneven spacing: beds from about 1.6 to 3.8 m thick, joints from about 3 to 9 m apart.
        private static float BedPhase(float x, float y) =>
            y / 2.6f + Mathf.PerlinNoise(x * .021f + 4f, 1.7f) * 1.2f + Mathf.PerlinNoise(y * .09f + 2.2f, x * .004f) * 1.8f;

        private static float JointPhase(float x, float y) =>
            x / 5.4f + Mathf.PerlinNoise(x * .013f + 9f, y * .016f + 3.1f) * 1.5f + Mathf.PerlinNoise(x * .07f + 5.5f, y * .012f) * 2.2f;

        private static float WallSetback(float x) => Setback * Ramp(PartsFrom - 2f, PartsFrom + 8f, x) * (1f - Ramp(PartsTo - 8f, PartsTo + 2f, x));

        private static float CaveShade(float x, float y, float foot)
        {
            float shade = 0f;
            foreach (Vector4 c in Caves)
            {
                float u = (x - c.x) / c.y, v = Mathf.Max(0f, y - foot + .4f) / c.z;
                shade = Mathf.Max(shade, 1f - u * u - v * v);
            }
            return Mathf.Clamp01(shade * 1.6f);
        }

        // ---------- Meshes ----------

        private static List<float> Axis(float min, float max, float coreMin, float coreMax, float step, float growth, float limit)
        {
            var axis = new List<float>();
            for (float v = min; v < max;)
            {
                axis.Add(v);
                float outside = Mathf.Max(coreMin - v, v - coreMax, 0f);
                v += Mathf.Clamp(step + outside * growth, step, limit);
            }
            axis.Add(max);
            return axis;
        }

        private Mesh TerrainMesh()
        {
            List<float> xs = Axis(-3200f, 3400f, -150f, 260f, .9f, .045f, 90f);
            List<float> zs = Axis(-3600f, 3200f, -170f, 95f, .9f, .045f, 90f);
            int columns = xs.Count, rows = zs.Count;
            var vertices = new Vector3[columns * rows];
            var colours = new Color[vertices.Length];
            var uv = new Vector2[vertices.Length];
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
            {
                float x = xs[i], z = zs[j];
                float d = Distance(x, z);
                float under = Floor(x, z, d), over = d > 0f ? Plateau(x, d) : under;
                // Under the cliff wall the floor runs on below its cap; beyond the wall the slope is continuous.
                bool walled = x > -405f && x < 625f;
                float h = Mathf.Lerp(under, over, walled ? Ramp(CaveLimit + .8f, CaveLimit + 2f, d) : Ramp(-.5f, 1.5f, d));
                vertices[j * columns + i] = new Vector3(x, h, z);
            }
            Mesh mesh = Grid("Cove terrain", vertices, columns, rows);
            Vector3[] normals = mesh.normals;
            for (int k = 0; k < vertices.Length; k++)
            {
                Vector3 p = vertices[k];
                colours[k] = PaintGround(p.x, p.z, p.y, normals[k], out Vector2 wetAlgae);
                uv[k] = wetAlgae;
            }
            mesh.colors = colours;
            mesh.uv = uv;
            mesh.uv2 = new Vector2[vertices.Length];
            return mesh;
        }

        private Color PaintGround(float x, float z, float h, Vector3 normal, out Vector2 wetAlgae)
        {
            float d = Distance(x, z);
            float noise = Mathf.PerlinNoise(x * .17f + 5f, z * .15f + 36f);
            if (x < -405f || x > 625f) d = d > 0f ? d + CaveLimit + 1.2f : d;
            float steep = 1f - Ramp(.55f, .82f, normal.y);
            if (d > CaveLimit + 1.2f)
            {
                float trail = 1f - Ramp(.45f, 1.05f + noise * .5f, TrailDistance(x, z));
                float bare = Mathf.Max(steep, Ramp(.62f, .86f, noise) * .35f);
                wetAlgae = Vector2.zero;
                return new Color((1f - trail) * (1f - bare), trail * .72f, bare * (1f - trail) + trail * .28f, 0f);
            }
            float rockShelf = Mathf.Max(Platform(x, z), LedgeMask(x, z, -d));
            rockShelf = Mathf.Max(rockShelf, (1f - Beachiness(x)) * (1f - Ramp(-.5f, -2.5f, h)) * .85f);
            rockShelf = Mathf.Max(rockShelf, steep);
            float shingle = Ramp(1.05f, 1.6f, h + (noise - .5f) * 1.3f) * Beachiness(x);
            // The swash zone is dark and wet; above it a damp band ends at a ragged tide line, then the sand dries pale.
            float tide = .62f + (noise - .5f) * .55f;
            float wet = Mathf.Max((1f - Ramp(.1f, .45f, h)) * .85f, (1f - Ramp(tide, tide + .3f, h)) * .45f);
            float algae = rockShelf * (1f - Ramp(-.1f, .45f, h)) * Ramp(.25f, .55f, noise + .2f);
            wetAlgae = new Vector2(wet, algae);
            float sand = 1f - shingle;
            return new Color(0f, sand * (1f - rockShelf), rockShelf, shingle * (1f - rockShelf));
        }

        private Mesh CliffMesh()
        {
            var xs = new List<float>();
            for (float x = -420f; x < 640f;)
            {
                xs.Add(x);
                float slope = CoastSlope(x);
                float outside = Mathf.Max(-150f - x, x - 250f, 0f);
                float step = Mathf.Clamp(.48f + outside * .03f, .48f, 7f);
                x += step / Mathf.Sqrt(1f + slope * slope);
            }
            float[] cap = { 0f, .35f, .9f, 1.8f, 3.2f, 5.2f, 7.8f, 10.8f, 13f, CapDepth };
            const int wallRows = 96;
            int columns = xs.Count, rows = wallRows + cap.Length - 1;
            var vertices = new Vector3[columns * rows];
            var paint = new Color[vertices.Length];
            var wetAlgae = new Vector2[vertices.Length];
            var shade = new Vector2[vertices.Length];
            for (int i = 0; i < columns; i++)
            {
                float x = xs[i];
                float slope = CoastSlope(x);
                float len = Mathf.Sqrt(1f + slope * slope);
                var inland = new Vector2(-slope / len, 1f / len);
                var line = new Vector2(x, Coast(x));
                float foot = Floor(x, line.y, 0f);
                float top = Plateau(x, 0f);
                float bottom = foot - 2.6f;
                for (int j = 0; j < wallRows; j++)
                {
                    float y = Mathf.Lerp(bottom, top, j / (float)(wallRows - 1));
                    float r = Recess(x, y, foot, top);
                    Vector2 at = line + inland * (r + WallSetback(x));
                    int k = j * columns + i;
                    vertices[k] = new Vector3(at.x, y, at.y);
                    shade[k] = new Vector2(CaveShade(x, y, foot) * Ramp(1f, 4f, r), JointGroove(x, y) * Ramp(1f, 7f, top - foot));
                    wetAlgae[k] = new Vector2(1f - Ramp(.4f, 1.6f, y), 1f - Ramp(.3f, 1.35f, y));
                }
                // The cap starts behind the top row of the wall, which buttresses and the setback push inland by up
                // to several metres, so the turf never folds back over the face.
                float topDepth = Mathf.Max(0f, Recess(x, top, foot, top) + WallSetback(x));
                for (int c = 1; c < cap.Length; c++)
                {
                    float depth = Mathf.Max(cap[c], topDepth + .12f * c);
                    Vector2 at = line + inland * depth;
                    int k = (wallRows - 1 + c) * columns + i;
                    float fade = 1f - c / (float)(cap.Length - 1);
                    // Height from where the vertex really stands, so the cap meets the plateau that plants and walkers use.
                    vertices[k] = new Vector3(at.x, Plateau(at.x, depth) + .035f * fade, at.y);
                }
            }
            Mesh mesh = Grid("Bedded limestone cliff", vertices, columns, rows);
            Vector3[] normals = mesh.normals;
            for (int k = 0; k < vertices.Length; k++)
            {
                int row = k / columns;
                Vector3 p = vertices[k];
                float ledge = Ramp(.48f, .72f, normals[k].y) * Ramp(4f, 7f, p.y);
                float lichen = Mathf.PerlinNoise(p.x * .09f + p.y * .05f, p.z * .09f + 3f);
                if (row >= wallRows - 1)
                {
                    // Turf runs over the rounded lip, as on the reference cliffs; only a broken fringe shows bare stone.
                    float edge = 1f - Ramp(0f, .45f, cap[Mathf.Min(row - wallRows + 1, cap.Length - 1)]);
                    float fringe = Ramp(.35f, .7f, lichen);
                    float grass = (1f - edge * .5f * fringe) * Ramp(.12f, .4f, normals[k].y);
                    paint[k] = new Color(grass, 0f, 1f - grass, 0f);
                }
                else
                {
                    // Below the lip the turf hangs a metre or so down the face before the stone takes over.
                    float overhang = Ramp(-.6f - 1.4f * Mathf.PerlinNoise(p.x * .21f, 7f), 0f, p.y - vertices[(wallRows - 1) * columns + k % columns].y);
                    float grass = Mathf.Clamp01(ledge * Ramp(.35f, .6f, lichen) * 1.3f + overhang * .9f);
                    paint[k] = new Color(grass, 0f, 1f - grass, 0f);
                }
            }
            mesh.colors = paint;
            mesh.uv = wetAlgae;
            mesh.uv2 = shade;
            return mesh;
        }

        // The span runs seaward, across the line of sight from the overlook, so the opening reads from the cove.
        private static Vector3 ArchFootA() { float x = 183f; return new Vector3(x, -3.5f, Coast(x) + 3f); }
        private static Vector3 ArchFootB() => ArchFootA() + new Vector3(-12f, 0f, -33f);

        // ---------- Broken-rock parts ----------

        /// <summary>
        /// Lines the coast with cliff parts, one cave part at each cave, then sets the two stacks and the arch.
        /// Plain parts fill the gaps between the caves and overlap their neighbours by a few metres; each is
        /// stretched to reach the clifftop, nudged in or out and turned a few degrees, and half are mirrored.
        /// </summary>
        private void BuildRockParts(Transform parent, Random random)
        {
            RockPart[] cliffs = { RockPart.Load("CoveCliffA"), RockPart.Load("CoveCliffB"), RockPart.Load("CoveCliffC") };
            RockPart cave = RockPart.Load("CoveCliffCave");
            var slots = new List<(float X, float Width, int Cave)>();
            float from = PartsFrom;
            for (int c = 0; c <= Caves.Length; c++)
            {
                float half = c < Caves.Length ? PartWidth * .5f * Caves[c].y / CaveRadius : 0f;
                float to = c < Caves.Length ? Caves[c].x - half : PartsTo;
                float length = to - from;
                int count = Mathf.Max(1, Mathf.RoundToInt(length / 18f));
                for (int k = 0; k < count; k++) slots.Add((from + (k + .5f) * length / count, length / count + 6f, -1));
                if (c == Caves.Length) break;
                slots.Add((Caves[c].x, half * 2f, c));
                from = Caves[c].x + half;
            }

            var batch = new RockBatch();
            int chunk = 0;
            for (int s = 0; s < slots.Count; s++)
            {
                (float x, float width, int caveIndex) = slots[s];
                bool isCave = caveIndex >= 0;
                float slope = CoastSlope(x), len = Mathf.Sqrt(1f + slope * slope);
                var inland = new Vector3(-slope / len, 0f, 1f / len);
                RockPart part = isCave ? cave : cliffs[Mathf.FloorToInt(Hash(s * 31 + 7) * cliffs.Length) % cliffs.Length];
                float foot = Floor(x, Coast(x), 0f);
                float top = Plateau(x, 0f) + Range(random, .5f, 1.4f);
                float depth = isCave ? 0f : Range(random, -1.2f, 1f);
                float yaw = isCave ? 0f : Range(random, -7f, 7f);
                float mirror = isCave || Hash(s * 53 + 2) < .5f ? 1f : -1f;
                var scale = new Vector3(mirror * width * len / PartWidth, (top - foot) / part.Top, isCave ? 1f : Range(random, .9f, 1.15f));
                Vector3 position = new Vector3(x, foot, Coast(x)) + inland * depth;
                AddPart(batch, part, position, Quaternion.LookRotation(inland) * Quaternion.Euler(0f, yaw, 0f), scale, foot, isCave);
                if (batch.Count > 180000 || s == slots.Count - 1)
                    batch.Flush(this, parent, "Broken cliff " + chunk++, _ground, BeachTop + 7f);
            }

            for (int i = 0; i < Stacks.Length; i++)
            {
                Vector4 spec = Stacks[i];
                RockPart part = RockPart.Load(StackParts[i].Name);
                float wide = spec.z / StackParts[i].Radius;
                AddPart(batch, part, new Vector3(spec.x, 0f, spec.y), Quaternion.Euler(0f, Range(random, 0f, 360f), 0f),
                    new Vector3(wide, spec.w / part.Top, wide), 0f, false);
                batch.Flush(this, parent, "Sea stack " + i, _ground, float.NegativeInfinity);
            }

            // The arch springs from the headland and runs seaward, so its opening faces the cove.
            Vector3 a = ArchFootA(), b = ArchFootB();
            Vector3 along = new Vector3(b.x - a.x, 0f, b.z - a.z).normalized;
            AddPart(batch, RockPart.Load("CoveArch"), new Vector3(a.x, 0f, a.z) - along * 2f, Quaternion.LookRotation(-along), Vector3.one, 0f, false);
            batch.Flush(this, parent, "Headland arch", _ground, float.NegativeInfinity);
        }

        /// <summary>
        /// Places one part and bakes what the ground shader reads: turf on the crown and on broad ledges, wet weed
        /// at the waterline, shade inside a cave, and the part's own joint and bedding marks.
        /// </summary>
        private void AddPart(RockBatch batch, RockPart part, Vector3 position, Quaternion rotation, Vector3 scale, float foot, bool cave)
        {
            Matrix4x4 place = Matrix4x4.TRS(position, rotation, scale);
            Matrix4x4 normalPlace = place.inverse.transpose;
            float top = position.y + part.Top * scale.y;
            int start = batch.Vertices.Count;
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                Vector3 local = part.Vertices[i];
                Vector3 p = place.MultiplyPoint3x4(local);
                Vector3 n = normalPlace.MultiplyVector(part.Normals[i]).normalized;
                float lichen = Mathf.PerlinNoise(p.x * .09f + p.y * .05f, p.z * .09f + 3f);
                // The sculpted crown is uneven by a couple of metres, so turf covers every upward face of its top band.
                float crown = Ramp(.3f, .6f, n.y) * Ramp(top - 6f, top - 2.5f, p.y);
                float ledge = Ramp(.62f, .85f, n.y) * Ramp(foot + 5f, foot + 8f, p.y) * Ramp(.42f, .62f, lichen);
                // Turf drapes over the rounded lip in broken tongues instead of stopping at a pale stone kerb.
                float drape = Ramp(.2f, .5f, n.y) * Ramp(top - 2.4f, top - .7f, p.y) * Ramp(.28f, .55f, lichen);
                float grass = Mathf.Clamp01(Mathf.Max(Mathf.Max(crown, ledge), drape * .9f));
                float shade = cave ? Ramp(1f, 5f, local.z) * (1f - Ramp(8f, 10.5f, local.y)) * (1f - Ramp(5.6f, 7.4f, Mathf.Abs(local.x))) : 0f;
                Color mark = part.Marks[i];
                batch.Vertices.Add(p);
                batch.Normals.Add(n);
                batch.Paint.Add(new Color(grass, 0f, 1f - grass, 0f));
                batch.WetAlgae.Add(new Vector2(1f - Ramp(.4f, 1.6f, p.y), 1f - Ramp(.3f, 1.35f, p.y)));
                batch.Shade.Add(new Vector2(shade, Mathf.Max(mark.r, mark.g * .55f)));
                if (i % 5 == 0 && ledge > .5f && crown < .2f) _ledges.Add(p);
                if (i % 2 == 0 && crown > .7f) _crowns.Add((p, n));
            }
            // A mirrored placement turns the faces inside out unless the winding is turned with it.
            bool flip = place.determinant * part.Handedness < 0f;
            int[] triangles = part.Triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                batch.Triangles.Add(start + triangles[i]);
                batch.Triangles.Add(start + triangles[flip ? i + 2 : i + 1]);
                batch.Triangles.Add(start + triangles[flip ? i + 1 : i + 2]);
            }
        }

        /// <summary>A sculpted part, turned so its open face looks down -z with its foot at y = 0.</summary>
        private sealed class RockPart
        {
            public Vector3[] Vertices, Normals;
            public Color[] Marks;
            public int[] Triangles;
            public float Top, Handedness;

            public static RockPart Load(string name)
            {
                var model = Resources.Load<GameObject>(Parts + name);
                MeshFilter filter = model ? model.GetComponentInChildren<MeshFilter>() : null;
                Mesh mesh = filter ? filter.sharedMesh : null;
                if (!mesh || !mesh.isReadable) throw new InvalidOperationException("The sea cove rock part is missing or not readable: " + name);
                Matrix4x4 node = model.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Vector3[] vertices = mesh.vertices, normals = mesh.normals;
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i] = node.MultiplyPoint3x4(vertices[i]);
                    normals[i] = node.inverse.transpose.MultiplyVector(normals[i]).normalized;
                }
                // Find the open face from the side normals rather than trusting the exporter's axis conversion:
                // the back of a part is left open, so the side normals sum to the direction it faces.
                var face = Vector3.zero;
                foreach (Vector3 n in normals) if (Mathf.Abs(n.y) < .5f) face += new Vector3(n.x, 0f, n.z);
                Quaternion turn = Quaternion.AngleAxis(Vector3.SignedAngle(face, Vector3.back, Vector3.up), Vector3.up);
                float top = float.MinValue;
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i] = turn * vertices[i];
                    normals[i] = turn * normals[i];
                    top = Mathf.Max(top, vertices[i].y);
                }
                Color[] marks = mesh.colors;
                if (marks.Length != vertices.Length) marks = new Color[vertices.Length];
                return new RockPart
                {
                    Vertices = vertices, Normals = normals, Marks = marks, Triangles = mesh.triangles, Top = top,
                    Handedness = node.determinant < 0f ? -1f : 1f,
                };
            }
        }

        /// <summary>
        /// Several placed parts gathered into one mesh. Only the band a walker on the beach can reach gets a
        /// collider; the procedural wall behind the parts stops anything above it.
        /// </summary>
        private sealed class RockBatch
        {
            public readonly List<Vector3> Vertices = new List<Vector3>(), Normals = new List<Vector3>();
            public readonly List<Color> Paint = new List<Color>();
            public readonly List<Vector2> WetAlgae = new List<Vector2>(), Shade = new List<Vector2>();
            public readonly List<int> Triangles = new List<int>();

            public int Count => Triangles.Count / 3;

            public void Flush(RegionSeaCove cove, Transform parent, string name, Material material, float solidBelow)
            {
                if (Triangles.Count == 0) return;
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(Vertices);
                mesh.SetNormals(Normals);
                mesh.SetColors(Paint);
                mesh.SetUVs(0, WetAlgae);
                mesh.SetUVs(1, Shade);
                mesh.SetTriangles(Triangles, 0);
                mesh.RecalculateBounds();
                MeshRenderer renderer = cove.AddMesh(parent, name, mesh, material, true);
                var solid = new List<int>();
                for (int i = 0; i < Triangles.Count; i += 3)
                    if (Vertices[Triangles[i]].y < solidBelow || Vertices[Triangles[i + 1]].y < solidBelow || Vertices[Triangles[i + 2]].y < solidBelow)
                    {
                        solid.Add(Triangles[i]);
                        solid.Add(Triangles[i + 1]);
                        solid.Add(Triangles[i + 2]);
                    }
                if (solid.Count > 0)
                {
                    var shell = new Mesh { name = name + " foot", indexFormat = IndexFormat.UInt32 };
                    shell.SetVertices(Vertices);
                    shell.SetTriangles(solid, 0);
                    renderer.gameObject.AddComponent<MeshCollider>().sharedMesh = cove.Own(shell);
                }
                Vertices.Clear(); Normals.Clear(); Paint.Clear(); WetAlgae.Clear(); Shade.Clear(); Triangles.Clear();
            }
        }

        private static Mesh SeaMesh()
        {
            List<float> xs = Axis(-6000f, 6000f, -200f, 300f, 6f, .08f, 600f);
            List<float> zs = Axis(-7000f, 260f, -260f, 120f, 6f, .08f, 600f);
            var vertices = new Vector3[xs.Count * zs.Count];
            for (int j = 0; j < zs.Count; j++)
            for (int i = 0; i < xs.Count; i++)
                vertices[j * xs.Count + i] = new Vector3(xs[i], 0f, zs[j]);
            return Grid("Sea plane", vertices, xs.Count, zs.Count);
        }

        private static Mesh Grid(string name, Vector3[] vertices, int columns, int rows)
        {
            var triangles = new int[(columns - 1) * (rows - 1) * 6];
            int next = 0;
            for (int j = 0; j < rows - 1; j++)
            for (int i = 0; i < columns - 1; i++)
            {
                int at = j * columns + i;
                triangles[next++] = at;
                triangles[next++] = at + columns;
                triangles[next++] = at + 1;
                triangles[next++] = at + 1;
                triangles[next++] = at + columns;
                triangles[next++] = at + columns + 1;
            }
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void Flip(Mesh mesh)
        {
            int[] triangles = mesh.triangles;
            for (int i = 0; i < triangles.Length; i += 3) (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
        }

        // ---------- Route ----------

        private static Vector3[] BuildRoute()
        {
            var points = new List<Vector3>();
            for (int k = 0; k < RouteKeys.Length - 1; k++)
            {
                Vector2 p0 = Key(k - 1), p1 = Key(k), p2 = Key(k + 1), p3 = Key(k + 2);
                float length = Vector2.Distance(p1, p2);
                int steps = Mathf.Max(2, Mathf.CeilToInt(length));
                for (int s = 0; s < steps; s++)
                {
                    Vector2 q = CatmullRom(p0, p1, p2, p3, s / (float)steps);
                    points.Add(new Vector3(q.x, Surface(q.x, q.y), q.y));
                }
            }
            Vector2 last = Key(RouteKeys.Length - 1);
            points.Add(new Vector3(last.x, Surface(last.x, last.y), last.y));
            return points.ToArray();
        }

        private static Vector2 Key(int k)
        {
            Vector2 key = RouteKeys[Mathf.Clamp(k, 0, RouteKeys.Length - 1)];
            return new Vector2(key.x, Coast(key.x) + key.y);
        }

        private static Vector2 CatmullRom(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return .5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * t2 + (3f * b - a - 3f * c + d) * t3);
        }

        private float TrailDistance(float x, float z)
        {
            if (x < -125f || x > -55f || z < Coast(x) - 5f || z > Coast(x) + 90f) return float.MaxValue;
            float best = float.MaxValue;
            for (int i = 0; i < _route.Length; i += 2)
            {
                float dx = _route[i].x - x, dz = _route[i].z - z;
                best = Mathf.Min(best, dx * dx + dz * dz);
            }
            return Mathf.Sqrt(best);
        }

        // ---------- Props and plants ----------

        private void BuildStones(IRegionPropAssetSource source, Random random)
        {
            var rock = Own(new Material(_ground) { name = "Fallen limestone" });
            rock.SetFloat("_RockObject", 1f);
            var damp = Own(new Material(rock) { name = "Wet limestone with weed" });
            damp.SetFloat("_ObjectWetness", .82f);
            damp.SetFloat("_ObjectAlgae", .55f);
            var dark = Own(new Material(rock) { name = "Dark rounded cobbles" });
            dark.SetFloat("_ObjectDark", 1f);
            var boulders = source.Models("NAT", "nat_grassland_outcrop");
            var ledges = source.Models("NAT", "nat_stratified_slab");
            if (boulders.Count == 0 || ledges.Count == 0)
                throw new InvalidOperationException("Shared boulders and ledges must be present in the prop registry.");

            // Fallen blocks along the cliff foot, thinning away from the beach.
            for (int i = 0; i < 70; i++)
            {
                float x = Range(random, 0f, 240f);
                float d = -Range(random, 2.5f, 13f) * Range(random, .35f, 1f);
                float z = Coast(x) + d;
                if (Distance(x, z) > -1.5f || NearRoute(x, z, 2.2f)) continue;
                float size = Range(random, .8f, 3.6f) * (Beachiness(x) > .5f ? .8f : 1.2f);
                float h = Surface(x, z);
                PlaceStone(i % 3 == 0 ? ledges[i % ledges.Count] : boulders[i % boulders.Count], h < .5f ? damp : rock,
                    x, z, new Vector3(size, size * Range(random, .45f, .8f), size * Range(random, .65f, .95f)), Range(random, 0f, 360f), .22f);
            }
            // Rounded dark cobbles heaped in a storm band along the upper beach, as in the reference photographs,
            // with a scatter below it towards the swash.
            var cobbleMesh = new CobbleBuilder();
            for (int i = 0; i < 4200; i++)
            {
                float x = Range(random, -75f, 90f);
                float t = Range(random, 1.5f, 24f);
                float z = Coast(x) - t;
                if (NearRoute(x, z, 1.1f) || Distance(x, z) > -1.4f) continue;
                float h = Surface(x, z);
                float group = Mathf.PerlinNoise(x * .09f + 4f, t * .21f + 1f);
                float band = Mathf.Max(Bell(h - (1.5f + (group - .5f) * .6f), .5f), .14f * Ramp(.3f, .9f, h)) * Beachiness(x);
                if (random.NextDouble() > band * Ramp(.28f, .58f, group) * 1.4f) continue;
                float size = Range(random, .18f, .58f) * Range(random, .7f, 1.25f) * Mathf.Lerp(.75f, 1.15f, Ramp(.5f, 1.8f, h));
                cobbleMesh.Add(random, new Vector3(x, h, z), new Vector3(size, size * Range(random, .42f, .62f), size * Range(random, .7f, .95f)), Range(random, 0f, 360f));
            }
            AddMesh(_stones.transform, "Dark beach cobbles", cobbleMesh.ToMesh(), dark, true);
            // Scattered stones in the swash and rocks breaking the surface over the ledges.
            for (int i = 0; i < 30; i++)
            {
                float x = Range(random, -40f, 170f);
                float z = Coast(x) - Range(random, 18f, 70f);
                float h = Surface(x, z);
                if (h > .3f || h < -1.3f) continue;
                float size = Range(random, .7f, 2.6f);
                PlaceStone(i % 2 == 0 ? ledges[0] : boulders[i % boulders.Count], damp, x, z,
                    new Vector3(size, size * Range(random, .35f, .6f), size * .8f), Range(random, 0f, 360f), .3f);
            }
            // Blocks fallen from the stacks and the arch, heaped round their feet and breaking the surface.
            var feet = new List<(Vector2 Centre, float Radius, int Count)>();
            foreach (Vector4 stack in Stacks) feet.Add((new Vector2(stack.x, stack.y), stack.z, 22));
            foreach (Vector3 foot in new[] { ArchFootA(), ArchFootB() }) feet.Add((new Vector2(foot.x, foot.z), 5.5f, 12));
            int n = 0;
            foreach ((Vector2 centre, float radius, int count) in feet)
            for (int i = 0; i < count; i++, n++)
            {
                float angle = Range(random, 0f, Mathf.PI * 2f);
                float reach = Range(random, .8f, 1.45f) * Range(random, .8f, 1f);
                float x = centre.x + Mathf.Cos(angle) * radius * reach, z = centre.y + Mathf.Sin(angle) * radius * reach;
                if (NearRoute(x, z, 1.5f)) continue;
                float size = Range(random, .9f, 3.4f) * Mathf.Lerp(1.15f, .55f, Ramp(.9f, 1.4f, reach));
                PlaceStone(n % 3 == 0 ? ledges[n % ledges.Count] : boulders[n % boulders.Count], damp, x, z,
                    new Vector3(size, size * Range(random, .45f, .75f), size * Range(random, .7f, .95f)), Range(random, 0f, 360f), .18f);
            }
        }

        /// <summary>Flattened, slightly lumpy ellipsoids merged into one mesh: wave-rounded flint and basalt cobbles.</summary>
        private sealed class CobbleBuilder
        {
            private const int Around = 14, Up = 8;
            private readonly List<Vector3> _vertices = new List<Vector3>();
            private readonly List<Vector3> _normals = new List<Vector3>();
            private readonly List<int> _triangles = new List<int>();

            public void Add(Random random, Vector3 ground, Vector3 size, float yaw)
            {
                Quaternion turn = Quaternion.Euler(Range(random, -8f, 8f), yaw, Range(random, -8f, 8f));
                Vector3 centre = ground + Vector3.up * size.y * .32f;
                float seed = Range(random, 0f, 100f);
                int start = _vertices.Count;
                for (int j = 0; j <= Up; j++)
                for (int i = 0; i <= Around; i++)
                {
                    float v = j / (float)Up * Mathf.PI, u = i / (float)Around * Mathf.PI * 2f;
                    var unit = new Vector3(Mathf.Sin(v) * Mathf.Cos(u), -Mathf.Cos(v), Mathf.Sin(v) * Mathf.Sin(u));
                    float lump = 1f + (Mathf.PerlinNoise(unit.x * 1.3f + seed, unit.z * 1.3f + unit.y) - .5f) * .22f;
                    var local = Vector3.Scale(unit, size * .5f) * lump;
                    _vertices.Add(centre + turn * local);
                    _normals.Add(turn * new Vector3(unit.x / size.x, unit.y / size.y, unit.z / size.z).normalized);
                }
                for (int j = 0; j < Up; j++)
                for (int i = 0; i < Around; i++)
                {
                    int a = start + j * (Around + 1) + i, b = a + Around + 1;
                    _triangles.Add(a); _triangles.Add(b); _triangles.Add(a + 1);
                    _triangles.Add(a + 1); _triangles.Add(b); _triangles.Add(b + 1);
                }
            }

            public Mesh ToMesh()
            {
                var mesh = new Mesh { name = "Dark beach cobbles", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(_vertices);
                mesh.SetNormals(_normals);
                mesh.SetTriangles(_triangles, 0);
                mesh.SetUVs(0, new Vector2[_vertices.Count]);
                mesh.SetUVs(1, new Vector2[_vertices.Count]);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        private static bool NearRoute(float x, float z, float metres)
        {
            for (int k = 0; k < RouteKeys.Length - 1; k++)
            {
                Vector2 a = Key(k), b = Key(k + 1);
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(new Vector2(x, z) - a, ab) / ab.sqrMagnitude);
                if (Vector2.Distance(a + ab * t, new Vector2(x, z)) < metres) return true;
            }
            return false;
        }

        private void PlaceStone(RegionPropModel model, Material material, float x, float z, Vector3 size, float yaw, float burial)
        {
            Transform root = Group(_stones.transform, model.Variant);
            root.SetLocalPositionAndRotation(new Vector3(x, Surface(x, z) - size.y * burial, z), Quaternion.Euler(0f, yaw, 0f));
            Transform body = Group(root, "Rock geometry");
            Renderer[] near = StoneLod(model.Lod0, body, material);
            var bounds = new Bounds();
            bool first = true;
            foreach (Renderer renderer in near)
            {
                Bounds local = renderer.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y,
                        (i & 4) == 0 ? local.min.z : local.max.z);
                    corner = body.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                    if (first) { bounds = new Bounds(corner, Vector3.zero); first = false; }
                    bounds.Encapsulate(corner);
                }
            }
            body.localScale = new Vector3(size.x / Mathf.Max(.01f, bounds.size.x), size.y / Mathf.Max(.01f, bounds.size.y), size.z / Mathf.Max(.01f, bounds.size.z));
            body.localPosition = -Vector3.Scale(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), body.localScale);
            if (!model.Lod1) return;
            var group = root.gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(.06f, near), new LOD(.006f, StoneLod(model.Lod1, body, material)) });
            group.RecalculateBounds();
        }

        private static Renderer[] StoneLod(GameObject model, Transform parent, Material stone)
        {
            var renderers = Instantiate(model, parent, false).GetComponentsInChildren<Renderer>();
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = stone;
                renderer.sharedMaterials = materials;
            }
            return renderers;
        }

        private void BuildCover(Random random, Mesh wall)
        {
            Material foliage = Own(RegionWoodlandView.CreatePlantMaterial("Coastal grass and thrift"));
            foliage.shader = ShaderFor("RegionWoodland");
            foliage.SetFloat("_ParkFoliage", 1f);
            var grasses = Forms(RegionWoodlandForm.Grass, true, RegionWoodlandPreset.NaturePark);
            var shrubs = Forms(RegionWoodlandForm.Shrub, true, RegionWoodlandPreset.NaturePark);

            // Low gorse-like shrubs scattered over the headland.
            var bushes = new RegionWoodlandGeometry();
            for (int i = 0; i < 820; i++)
            {
                float x = Range(random, -170f, 246f);
                float d = Range(random, 6f, 95f) * Range(random, .25f, 1f);
                float z = Coast(x) + d;
                if (d < 6f || NearRoute(x, z, .9f) || Mathf.PerlinNoise(x * .38f + 26f, z * .31f + 8f) < .5f) continue;
                bushes.Append(shrubs[i % shrubs.Length], new Vector3(x, Surface(x, z) - .03f, z), Range(random, .3f, .9f), Range(random, 0f, 360f));
            }
            if (bushes.TriangleCount > 0)
                AddMesh(_cover.transform, "Clifftop shrubs", bushes.ToMesh("Clifftop shrubs"), foliage, true);

            // The grassland package's meadow: near a visitor, ground-level atlas clumps topped by fine leaves;
            // beyond about 20 m its crossed curtains. Wind off the sea keeps the grass short near the rim.
            Material shared = RegionGrasslandCover.CreateMaterial(RegionGrasslandStyle.Colonies);
            if (!shared) throw new InvalidOperationException("The meadow grass shader is required for the clifftop.");
            Material meadow = Own(shared);
            meadow.SetVector("_MeadowLeafTint", new Vector4(.86f, .95f, .66f, 1f));
            Transform sward = Group(_cover.transform, "Clifftop meadow");
            NearField(0f, 0f);
            BuildNearMeadow(sward, meadow);
            const float spacing = 1.01f, far = 70f;
            for (float start = -170f; start < 270f; start += 30f)
            {
                var curtains = new RegionGrasslandCover.MeadowCurtainMesh();
                int columns = Mathf.CeilToInt(30f / spacing), rows = Mathf.CeilToInt(far / spacing);
                for (int j = 0; j < rows; j++)
                for (int i = 0; i < columns; i++)
                {
                    int row = Mathf.RoundToInt(start) * 211 + j;
                    const uint salt = 4211u;
                    float x = start + (i + RegionNoise.Hash01(i, row, salt)) * spacing;
                    float d = (j + RegionNoise.Hash01(i, row, salt + 1)) * spacing;
                    float z = Coast(x) + d;
                    // The parts' own crowns carry the turf above the broken cliff.
                    if (x > PartsFrom - 3f && x < PartsTo + 3f && d < 12f) continue;
                    float growth = Mathf.PerlinNoise(x * .22f + 15f, z * .15f + 1f);
                    float coverage = Mathf.Lerp(.42f, .95f, Ramp(.3f, .62f, growth));
                    if (RegionNoise.Hash01(i, row, salt + 2) > coverage || NearRoute(x, z, .75f)) continue;
                    Vector3 normal = SurfaceNormal(x, z);
                    if (normal.y < .7f) continue;
                    float variety = RegionNoise.Hash01(i, row, salt + 3);
                    float height = Mathf.Lerp(.22f, .54f, growth) * Mathf.Lerp(.55f, 1f, Ramp(0f, 22f, d));
                    PlantMeadow(curtains, new Vector3(x, Surface(x, z), z), normal, growth, variety,
                        RegionNoise.Hash01(i, row, salt + 4), spacing, height, false);
                }
                Mesh mesh = curtains.ToMesh("Clifftop meadow " + start);
                if (mesh) AddMesh(sward, mesh.name, mesh, meadow, false);
            }
            var crowns = new RegionGrasslandCover.MeadowCurtainMesh();
            for (int k = 0; k < _crowns.Count; k++)
            {
                (Vector3 point, Vector3 normal) = _crowns[k];
                float growth = Mathf.PerlinNoise(point.x * .22f + 15f, point.z * .15f + 1f);
                float variety = Hash(k * 97 + 13);
                float near = NearField(point.x, point.z);
                // Near a visitor the crowns get the same detail clumps as the ground, beyond them the curtains.
                if (near >= NearReach && k % 2 == 1) continue;
                if (near < NearReach)
                {
                    if (Hash(k * 29 + 3) < Mathf.Lerp(.95f, .4f, Ramp(8f, NearReach, near)))
                        PlantNearClump(crowns, point, normal, growth, variety, Hash(k * 61 + 5), near, .8f);
                }
                else PlantMeadow(crowns, point, normal, growth, variety, Hash(k * 61 + 5), .8f, Mathf.Lerp(.18f, .4f, growth), false);
            }
            Mesh crownMesh = crowns.ToMesh("Turf on the cliff and stack crowns");
            if (crownMesh) AddMesh(sward, crownMesh.name, crownMesh, meadow, false);

            // Tufts on the ledges of the parts and of the wall beyond them.
            var ledges = new RegionWoodlandGeometry();
            Vector3[] points = wall.vertices;
            Vector3[] normals = wall.normals;
            for (int k = 0; k < points.Length; k += 3)
            {
                if (normals[k].y < .55f || points[k].y < 5f || points[k].x < -40f || points[k].x > 260f) continue;
                if (points[k].x > PartsFrom - 4f && points[k].x < PartsTo + 4f) continue;
                if (Distance(points[k].x, points[k].z) > .2f) continue;
                if (random.NextDouble() > .38) continue;
                float height = Range(random, .15f, .48f);
                ledges.Append(grasses[k % grasses.Length], points[k] - Vector3.up * .03f, height, height * 1.3f, Range(random, 0f, 360f));
            }
            for (int k = 0; k < _ledges.Count; k++)
            {
                if (random.NextDouble() > .55) continue;
                float height = Range(random, .15f, .48f);
                ledges.Append(grasses[k % grasses.Length], _ledges[k] - Vector3.up * .04f, height, height * 1.3f, Range(random, 0f, 360f));
            }
            if (ledges.TriangleCount > 0)
                AddMesh(_cover.transform, "Ledge and stack tufts", ledges.ToMesh("Ledge and stack tufts"), foliage, false);
        }

        /// <summary>
        /// The grassland's near-field sward where a visitor stands or looks from: the overlook and the clifftop
        /// part of the footpath. The shader fades this detail layer out at 25 to 35 m from the camera, where the
        /// crossed curtains and the ground's canopy texture take over, so it is planted only within that reach.
        /// </summary>
        private void BuildNearMeadow(Transform parent, Material meadow)
        {
            const float spacing = .23f;
            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (Vector2 s in _stands) { minX = Mathf.Min(minX, s.x); maxX = Mathf.Max(maxX, s.x); }
            for (float start = minX - NearReach; start < maxX + NearReach; start += 20f)
            {
                var clumps = new RegionGrasslandCover.MeadowCurtainMesh();
                int columns = Mathf.CeilToInt(20f / spacing), rows = Mathf.CeilToInt(100f / spacing);
                for (int j = 0; j < rows; j++)
                for (int i = 0; i < columns; i++)
                {
                    int row = Mathf.RoundToInt(start) * 977 + j;
                    const uint salt = 7351u;
                    float x = start + (i + RegionNoise.Hash01(i, row, salt)) * spacing;
                    float d = .15f + (j + RegionNoise.Hash01(i, row, salt + 1)) * spacing;
                    float z = Coast(x) + d;
                    float near = NearField(x, z);
                    if (near > NearReach) continue;
                    float growth = Mathf.PerlinNoise(x * .22f + 15f, z * .15f + 1f);
                    float keep = Mathf.Lerp(.97f, .38f, Ramp(8f, NearReach, near)) * Mathf.Lerp(.82f, 1f, Ramp(.3f, .6f, growth));
                    if (RegionNoise.Hash01(i, row, salt + 2) > keep || NearRoute(x, z, .55f)) continue;
                    Vector3 normal = SurfaceNormal(x, z);
                    if (normal.y < .6f) continue;
                    PlantNearClump(clumps, new Vector3(x, Surface(x, z), z), normal, growth, RegionNoise.Hash01(i, row, salt + 3),
                        RegionNoise.Hash01(i, row, salt + 4), near, Mathf.Lerp(.62f, 1f, Ramp(0f, 9f, d)));
                }
                Mesh mesh = clumps.ToMesh("Near clifftop sward " + start);
                if (mesh) AddMesh(parent, mesh.name, mesh, meadow, false);
            }
        }

        /// <summary>
        /// One near-field clump: narrow crossed atlas cards at ground level, topped by a few upright fine leaves.
        /// Narrow, relatively tall cards keep the clump reading as grass when it is seen from above at the rim.
        /// </summary>
        private static void PlantNearClump(RegionGrasslandCover.MeadowCurtainMesh clumps, Vector3 ground, Vector3 normal,
            float growth, float variety, float turn, float near, float shelter)
        {
            float yaw = .75f + (turn - .5f) * 2.75f;
            // Patches a metre or two across grow taller or shorter, so the clumps do not read as planted rows.
            float patch = Mathf.Lerp(.68f, 1.3f, Mathf.PerlinNoise(ground.x * .73f + 41f, ground.z * .69f + 3f));
            float height = Mathf.Lerp(.22f, .44f, growth * .63f + variety * .37f) * shelter * patch;
            float width = Mathf.Lerp(.3f, .44f, variety) * Mathf.Lerp(.85f, 1.12f, patch - .68f) * Mathf.Lerp(.9f, 1.25f, Ramp(8f, NearReach, near));
            var slope = new Vector2(-normal.x, -normal.z) / Mathf.Max(.2f, normal.y);
            var tint = new Color32((byte)(255 * growth), (byte)(255 * variety), 249, 46);
            var foot = ground - Vector3.up * (.075f * height);
            clumps.Plant(foot, normal, slope, tint, yaw, width, height * .88f, variety > .6f ? 0 : 1, true);
            if (variety > .45f && near < 16f)
                clumps.PlantFineLeaves(foot, normal, slope, tint, yaw, width * .8f, height * 1.3f, 9);
        }

        /// <summary>Where a visitor stands or looks from: the overlook and the clifftop part of the footpath.</summary>
        private float NearField(float x, float z)
        {
            if (_stands.Count == 0)
            {
                Vector3 eye = Overlook().Eye;
                _stands.Add(new Vector2(eye.x, eye.z));
                for (int i = 0; i < _route.Length; i += 3)
                    if (Distance(_route[i].x, _route[i].z) > .5f) _stands.Add(new Vector2(_route[i].x, _route[i].z));
            }
            float best = float.MaxValue;
            foreach (Vector2 s in _stands) best = Mathf.Min(best, (s.x - x) * (s.x - x) + (s.y - z) * (s.y - z));
            return Mathf.Sqrt(best);
        }

        private static void PlantMeadow(RegionGrasslandCover.MeadowCurtainMesh curtains, Vector3 ground, Vector3 normal,
            float growth, float variety, float turn, float spacing, float height, bool detail)
        {
            var slope = new Vector2(-normal.x, -normal.z) / Mathf.Max(.2f, normal.y);
            float width = spacing * Mathf.Lerp(1.25f, 1.91f, variety);
            float yaw = .75f + (turn - .5f) * 2.75f;
            // Channels: growth, variety, blade mix, moisture. The clifftop is a dry, wind-cut sward.
            var tint = new Color32((byte)(255 * growth), (byte)(255 * variety), 249, 46);
            curtains.Plant(ground - Vector3.up * (.25f * height), normal, slope, tint, yaw, width, height, variety > .81f ? 3 : 0, detail);
        }

        private static Vector3 SurfaceNormal(float x, float z)
        {
            const float step = .4f;
            return new Vector3(Surface(x - step, z) - Surface(x + step, z), step * 2f, Surface(x, z - step) - Surface(x, z + step)).normalized;
        }

        private static RegionWoodlandGeometry[] Forms(RegionWoodlandForm form, bool detailed, RegionWoodlandPreset preset = RegionWoodlandPreset.Forest)
        {
            var forms = new RegionWoodlandGeometry[5];
            for (int i = 0; i < forms.Length; i++) forms[i] = RegionWoodlandGeometry.Plant(form, i, detailed, detailed, preset);
            return forms;
        }

        // ---------- Utilities ----------

        private static float Ramp(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        private static float Bell(float x, float radius) { float t = x / radius; return Mathf.Exp(-t * t); }
        private static float Range(Random random, float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());

        private static float Hash(int n)
        {
            unchecked
            {
                uint h = (uint)n * 747796405u + 2891336453u;
                h = ((h >> (int)((h >> 28) + 4u)) ^ h) * 277803737u;
                return ((h >> 22) ^ h) / 4294967295f;
            }
        }

        private static Transform Group(Transform parent, string name)
        {
            var group = new GameObject(name);
            group.transform.SetParent(parent, false);
            return group.transform;
        }

        private MeshRenderer AddMesh(Transform parent, string name, Mesh mesh, Material material, bool cast)
        {
            GameObject node = Group(parent, name).gameObject;
            node.AddComponent<MeshFilter>().sharedMesh = Own(mesh);
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = cast ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return renderer;
        }

        private static Shader ShaderFor(string name)
        {
            var shader = Resources.Load<Shader>("RegionMap3D/" + name);
            if (!shader || !shader.isSupported) throw new InvalidOperationException("The sea cove needs " + name + ".");
            return shader;
        }

        private static void SetSurface(Material material, string layer, string color, string normal, string roughness, string ao, string height)
        {
            string[] paths = { color, normal, roughness, ao, height };
            string[] slots = { "Color", "Normal", "Roughness", "AO", "Height" };
            for (int i = 0; i < paths.Length; i++)
            {
                var texture = Resources.Load<Texture2D>(paths[i]);
                if (!texture) throw new InvalidOperationException("The sea cove texture is missing: " + paths[i]);
                material.SetTexture("_" + layer + slots[i], texture);
            }
        }

        internal T Own<T>(T asset) where T : UnityEngine.Object
        {
            asset.hideFlags = HideFlags.DontSave;
            _assets.Add(asset);
            return asset;
        }

        private void OnDestroy()
        {
            foreach (UnityEngine.Object asset in _assets) if (asset) Destroy(asset);
            _assets.Clear();
        }
    }
}
