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
    /// sea level at y = 0. The cliff is a wall mesh along the coastline, so caves and notches can cut under it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RegionSeaCove : MonoBehaviour
    {
        public const string Label = "海食崖の入り江";
        public const string Resource = "RegionMap3D/SeaCliffCove";
        public const int SampleSeed = 9;

        private const string Surfaces = "RegionMap3D/Surfaces/";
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
            // x, z, radius, height (w < 0 means a pointed stack)
            new Vector4(70f, -19f, 12.5f, 19f),
            new Vector4(117f, -89f, 7.6f, -27f),
            new Vector4(20f, -8f, 3.6f, 4.2f),
        };

        private static readonly Vector2[] RouteKeys =
        {
            new Vector2(-118f, 62f), new Vector2(-98f, 40f), new Vector2(-88f, 18f), new Vector2(-80f, 2f),
            new Vector2(-62f, -10f), new Vector2(-32f, -15f), new Vector2(-2f, -18f), new Vector2(26f, -14f),
        };

        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private GameObject _land, _cover, _stones;
        private Material _ground, _water;
        private Vector3[] _route;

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
            _ground.SetFloat("_SeaLevel", transform.position.y);
            _water = Own(new Material(ShaderFor("RegionCoveWater")) { name = "Clear cove shallows and open sea" });

            _route = BuildRoute();
            _land = Group(transform, "Cliffs, beach and sea floor").gameObject;
            var ground = TerrainMesh();
            AddMesh(_land.transform, "Cove terrain", ground, _ground, true).gameObject.AddComponent<MeshCollider>().sharedMesh = ground;
            var wall = CliffMesh();
            AddMesh(_land.transform, "Limestone cliff", wall, _ground, true).gameObject.AddComponent<MeshCollider>().sharedMesh = wall;
            var rocks = Group(_land.transform, "Sea stacks and arch");
            for (int i = 0; i < Stacks.Length; i++)
                AddMesh(rocks, "Sea stack " + i, StackMesh(Stacks[i], i), _ground, true);
            AddMesh(rocks, "Headland arch", ArchMesh(), _ground, true);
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
        /// From the clifftop on the west side of the bay, looking along the cave wall: the beach lies below,
        /// the stacks stand to the right and the arch closes the headland beyond, as in the target picture.
        /// </remarks>
        public static (Vector3 Eye, Vector3 Look) Overlook()
        {
            float x = -22f, z = Coast(x) + 3.2f;
            var eye = new Vector3(x, Surface(x, z) + 1.7f, z);
            Vector3 view = Quaternion.Euler(20f, 90f + 10f, 0f) * Vector3.forward;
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
            // Only the swash zone is dark and wet; the rest of the beach dries pale.
            float wet = (1f - Ramp(.1f, .5f, h)) * .85f;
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
                    Vector2 at = line + inland * r;
                    int k = j * columns + i;
                    vertices[k] = new Vector3(at.x, y, at.y);
                    shade[k] = new Vector2(CaveShade(x, y, foot) * Ramp(1f, 4f, r), JointGroove(x, y) * Ramp(1f, 7f, top - foot));
                    wetAlgae[k] = new Vector2(1f - Ramp(.4f, 1.6f, y), 1f - Ramp(.3f, 1.35f, y));
                }
                for (int c = 1; c < cap.Length; c++)
                {
                    Vector2 at = line + inland * cap[c];
                    int k = (wallRows - 1 + c) * columns + i;
                    float fade = 1f - c / (float)(cap.Length - 1);
                    vertices[k] = new Vector3(at.x, Plateau(x, cap[c]) + .035f * fade, at.y);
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
                    // Turf runs to the lip, as on the reference cliffs; only the last few decimetres show bare stone.
                    float edge = 1f - Ramp(0f, .45f, cap[Mathf.Min(row - wallRows + 1, cap.Length - 1)]);
                    float grass = (1f - edge * .6f) * Ramp(.35f, .6f, normals[k].y);
                    paint[k] = new Color(grass, 0f, 1f - grass, 0f);
                }
                else
                {
                    float grass = Mathf.Clamp01(ledge * Ramp(.35f, .6f, lichen) * 1.3f + Ramp(-3f, 0f, p.y - (vertices[(wallRows - 1) * columns + k % columns].y)) * .6f);
                    paint[k] = new Color(grass, 0f, 1f - grass, 0f);
                }
            }
            mesh.colors = paint;
            mesh.uv = wetAlgae;
            mesh.uv2 = shade;
            return mesh;
        }

        private Mesh StackMesh(Vector4 spec, int index)
        {
            bool pointed = spec.w < 0f;
            float height = Mathf.Abs(spec.w), radius = spec.z;
            const int segments = 72;
            var ys = new List<float>();
            for (float y = -4.5f; y < height; y += .4f) ys.Add(y);
            int body = ys.Count, domeRows = pointed ? 5 : 7;
            int columns = segments + 1, rows = body + domeRows;
            var vertices = new Vector3[columns * rows];
            var wetAlgae = new Vector2[vertices.Length];
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
            {
                float angle = i / (float)segments * Mathf.PI * 2f;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float y, r;
                Vector2 world = new Vector2(spec.x, spec.y) + dir * radius;
                if (j < body)
                {
                    y = ys[j];
                    float t = Mathf.Clamp01(y / height);
                    float taper = pointed ? 1f - .62f * Mathf.Pow(t, 1.35f) : 1f - .1f * t + .05f * Mathf.Sin(t * 5f);
                    float bedPhase = y / 2.8f + index * .37f;
                    int bed = Mathf.FloorToInt(bedPhase);
                    float around = angle * radius / 4.6f;
                    int joint = Mathf.FloorToInt(around);
                    float fj = around - joint, fb = bedPhase - bed;
                    float sj = Ramp(.78f, 1f, fj), sb = Ramp(.75f, 1f, fb);
                    float lower = Mathf.Lerp(Hash(bed * 131 + joint * 17 + index * 7), Hash(bed * 131 + (joint + 1) * 17 + index * 7), sj);
                    float upper = Mathf.Lerp(Hash((bed + 1) * 131 + joint * 17 + index * 7), Hash((bed + 1) * 131 + (joint + 1) * 17 + index * 7), sj);
                    float block = Mathf.Lerp(lower, upper, sb) - .5f;
                    float lump = (Mathf.PerlinNoise(world.x * .11f + y * .05f, world.y * .11f - y * .04f) - .5f) * .42f;
                    r = radius * taper * (1f + lump) + block * 1.35f - .3f * (1f - Ramp(0f, .12f, Mathf.Min(fb, 1f - fb)))
                        - .45f * (1f - Ramp(0f, .1f, Mathf.Min(fj, 1f - fj)));
                    r -= 1.15f * Bell(y - .9f, 1.15f) + .4f * Bell(y + .6f, 1.4f);
                    r = Mathf.Max(r, .6f);
                }
                else
                {
                    float u = (j - body + 1) / (float)domeRows;
                    float topRadius = radius * (pointed ? .38f : .9f);
                    float lump = (Mathf.PerlinNoise(world.x * .19f + 3f, world.y * .19f) - .5f) * .3f;
                    r = topRadius * (1f + lump) * Mathf.Cos(u * Mathf.PI * .5f);
                    y = height + (pointed ? 2.6f : 1.6f) * Mathf.Sin(u * Mathf.PI * .5f) + lump;
                }
                int k = j * columns + i;
                vertices[k] = new Vector3(spec.x + dir.x * r, y, spec.y + dir.y * r);
                wetAlgae[k] = new Vector2(1f - Ramp(.4f, 1.9f, y), 1f - Ramp(.2f, 1.45f, y));
            }
            Mesh mesh = Grid("Sea stack " + index, vertices, columns, rows);
            Vector3[] normals = mesh.normals;
            var paint = new Color[vertices.Length];
            for (int k = 0; k < vertices.Length; k++)
            {
                float top = Ramp(height - 3.5f, height - .5f, vertices[k].y) * Ramp(.35f, .65f, normals[k].y);
                float ledge = Ramp(.6f, .8f, normals[k].y) * Ramp(3f, 6f, vertices[k].y) * .8f;
                float grass = Mathf.Clamp01(Mathf.Max(top, ledge));
                paint[k] = new Color(grass, 0f, 1f - grass, 0f);
            }
            mesh.colors = paint;
            mesh.uv = wetAlgae;
            mesh.uv2 = new Vector2[vertices.Length];
            return mesh;
        }

        // The span runs seaward, across the line of sight from the overlook, so the opening reads from the cove.
        private static Vector3 ArchFootA() { float x = 183f; return new Vector3(x, -3.5f, Coast(x) + 3f); }
        private static Vector3 ArchFootB() => ArchFootA() + new Vector3(-12f, 0f, -33f);

        private Mesh ArchMesh()
        {
            Vector3 a = ArchFootA(), b = ArchFootB();
            Vector3 span = b - a;
            span.y = 0f;
            Vector3 along = span.normalized, side = Vector3.Cross(Vector3.up, along);
            const int steps = 110, ring = 40;
            const float apex = 23f;
            var vertices = new Vector3[(steps + 1) * (ring + 1)];
            var wetAlgae = new Vector2[vertices.Length];
            for (int j = 0; j <= ring; j++)
            for (int i = 0; i <= steps; i++)
            {
                float t = Mathf.Lerp(-.1f, 1.1f, i / (float)steps);
                // sin(pi) is a hair below zero in float; a fractional power of it would be NaN.
                float rise = Mathf.Max(0f, Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI));
                Vector3 centre = a + span * t + Vector3.up * (apex * Mathf.Pow(rise, .78f) - (t < 0f || t > 1f ? 6f * Mathf.Abs(t - Mathf.Clamp01(t)) * 10f : 0f));
                Vector3 tangent = (along * span.magnitude + Vector3.up * apex * Mathf.PI * Mathf.Cos(Mathf.Clamp01(t) * Mathf.PI) * .9f).normalized;
                Vector3 normal = Vector3.Cross(tangent, side).normalized;
                float phi = j / (float)ring * Mathf.PI * 2f;
                float thick = Mathf.Lerp(8.5f, 4.1f, Mathf.Pow(rise, 1.6f));
                float wide = Mathf.Lerp(9.5f, 6.8f, rise);
                Vector3 offset = side * Mathf.Cos(phi) * wide + normal * Mathf.Sin(phi) * thick;
                Vector3 p = centre + offset;
                float bedPhase = p.y / 2.2f;
                int bed = Mathf.FloorToInt(bedPhase);
                float block = Hash(bed * 37 + Mathf.FloorToInt(t * 9f) * 5 + 3) - .5f;
                float lump = (Mathf.PerlinNoise(p.x * .17f + p.y * .05f, p.z * .17f + p.y * .06f) - .5f) * .55f;
                p += offset.normalized * (block * 1.05f + lump * 2.2f - .5f * Ramp(.8f, .97f, bedPhase - bed));
                int k = j * (steps + 1) + i;
                vertices[k] = p;
                wetAlgae[k] = new Vector2(1f - Ramp(.4f, 1.9f, p.y), 1f - Ramp(.2f, 1.45f, p.y));
            }
            Mesh mesh = Grid("Headland arch", vertices, steps + 1, ring + 1);
            // Keep the surface facing outward whatever the sweep orientation.
            Vector3 n0 = mesh.normals[(ring / 4) * (steps + 1) + steps / 2];
            Vector3 c0 = a + span * .5f + Vector3.up * apex;
            if (Vector3.Dot(n0, vertices[(ring / 4) * (steps + 1) + steps / 2] - c0) < 0f) Flip(mesh);
            Vector3[] normals = mesh.normals;
            var paint = new Color[vertices.Length];
            for (int k = 0; k < vertices.Length; k++)
            {
                float grass = Ramp(.62f, .85f, normals[k].y) * Ramp(apex - 2f, apex + 3f, vertices[k].y);
                paint[k] = new Color(grass, 0f, 1f - grass, 0f);
            }
            mesh.colors = paint;
            mesh.uv = wetAlgae;
            mesh.uv2 = new Vector2[vertices.Length];
            return mesh;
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
            var cobbles = source.Models("NAT", "nat_pebble_cluster");
            if (boulders.Count == 0 || ledges.Count == 0 || cobbles.Count == 0)
                throw new InvalidOperationException("Shared boulders, ledges and cobbles must be present in the prop registry.");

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
            // Rounded dark cobbles gathered on the upper beach, as in the reference photographs.
            var cobbleMesh = new CobbleBuilder();
            for (int i = 0; i < 900; i++)
            {
                float x = Range(random, -60f, 80f);
                float t = Range(random, 2f, 17f) * Range(random, .45f, 1f);
                float group = Mathf.PerlinNoise(x * .09f + 4f, t * .21f + 1f);
                if (group < .44f) continue;
                float z = Coast(x) - t;
                if (NearRoute(x, z, 1.1f) || Distance(x, z) > -1.4f) continue;
                float size = Range(random, .22f, .62f) * Range(random, .7f, 1.25f);
                cobbleMesh.Add(random, new Vector3(x, Surface(x, z), z), new Vector3(size, size * Range(random, .42f, .62f), size * Range(random, .7f, .95f)), Range(random, 0f, 360f));
            }
            AddMesh(_stones.transform, "Dark beach cobbles", cobbleMesh.ToMesh(), dark, true);
            // A few loose pebble drifts between them.
            for (int i = 0; i < 40; i++)
            {
                float x = Range(random, -50f, 70f);
                float z = Coast(x) - Range(random, 3f, 13f);
                if (NearRoute(x, z, 1.3f) || Distance(x, z) > -1.6f) continue;
                float size = Range(random, .6f, 1.3f);
                PlaceStone(cobbles[i % cobbles.Count], dark, x, z, new Vector3(size, size * .4f, size * .85f), Range(random, 0f, 360f), .3f);
            }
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
            var shortGrass = Forms(RegionWoodlandForm.ShortGrass, true);
            var shrubs = Forms(RegionWoodlandForm.Shrub, true, RegionWoodlandPreset.NaturePark);

            // Clifftop sward: dense near the rim and the path, thinner on the far slopes.
            for (int section = 0; section < 8; section++)
            {
                var plants = new RegionWoodlandGeometry();
                float start = -170f + section * 52f;
                for (int i = 0; i < 4200; i++)
                {
                    float x = start + Range(random, 0f, 52f);
                    float d = Range(random, .6f, 95f) * Range(random, .25f, 1f);
                    float z = Coast(x) + d;
                    float trail = NearRoute(x, z, .7f) ? 0f : 1f;
                    if (trail == 0f) continue;
                    float clump = Mathf.PerlinNoise(x * .38f + 26f, z * .31f + 8f);
                    if (clump < .3f) continue;
                    float h = Plateau(x, d);
                    bool tall = clump > .62f || d < 2.5f;
                    float height = Range(random, .14f, tall ? .62f : .34f);
                    var forms = tall ? grasses : shortGrass;
                    plants.Append(forms[i % forms.Length], new Vector3(x, h - .02f, z), height, height * (tall ? 1.15f : 1.5f), Range(random, 0f, 360f));
                    if (i % 41 == 0 && d > 6f && clump > .5f)
                        plants.Append(shrubs[i % shrubs.Length], new Vector3(x, h - .03f, z), Range(random, .3f, .9f), Range(random, 0f, 360f));
                }
                if (plants.TriangleCount > 0)
                    AddMesh(_cover.transform, "Clifftop sward " + section, plants.ToMesh("Clifftop sward " + section), foliage, true);
            }

            // Tufts on cliff ledges and on stack tops.
            var ledges = new RegionWoodlandGeometry();
            Vector3[] points = wall.vertices;
            Vector3[] normals = wall.normals;
            for (int k = 0; k < points.Length; k += 3)
            {
                if (normals[k].y < .55f || points[k].y < 5f || points[k].x < -40f || points[k].x > 260f) continue;
                if (Distance(points[k].x, points[k].z) > .2f) continue;
                if (random.NextDouble() > .38) continue;
                float height = Range(random, .15f, .48f);
                ledges.Append(grasses[k % grasses.Length], points[k] - Vector3.up * .03f, height, height * 1.3f, Range(random, 0f, 360f));
            }
            foreach (Vector4 s in Stacks)
            {
                float top = Mathf.Abs(s.w);
                if (top < 8f) continue;
                for (int i = 0; i < (s.w < 0f ? 110 : 420); i++)
                {
                    float a = Range(random, 0f, Mathf.PI * 2f);
                    float r = Mathf.Sqrt(Range(random, 0f, 1f)) * s.z * (s.w < 0f ? .3f : .82f);
                    float x = s.x + Mathf.Cos(a) * r, z = s.y + Mathf.Sin(a) * r;
                    float cap = s.z * (s.w < 0f ? .38f : .9f);
                    float y = top + (s.w < 0f ? 2.6f : 1.6f) * Mathf.Sqrt(Mathf.Max(0f, 1f - r * r / (cap * cap))) - .05f;
                    float height = Range(random, .15f, .5f);
                    ledges.Append(grasses[i % grasses.Length], new Vector3(x, y, z), height, height * 1.2f, Range(random, 0f, 360f));
                }
            }
            if (ledges.TriangleCount > 0)
                AddMesh(_cover.transform, "Ledge and stack tufts", ledges.ToMesh("Ledge and stack tufts"), foliage, false);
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
