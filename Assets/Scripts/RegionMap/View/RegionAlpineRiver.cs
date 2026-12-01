using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Vastcore.RegionMap
{
    /// <summary>A reusable alpine reach, in metres relative to the valley floor.</summary>
    [DisallowMultipleComponent]
    public sealed class RegionAlpineRiver : MonoBehaviour
    {
        public const string Label = "高山の渓流";
        public const string Resource = "RegionMap3D/AlpineRiver";
        public const int SampleSeed = 9;

        private const string Surfaces = "RegionMap3D/Surfaces/";
        private const string Meadow = "MapGenerator/Textures/Grass005_1K-JPG/Grass005_1K-JPG_";
        private const string FirAssets = "RegionMap3D/AlpineFir/";
        private const string BoulderAssets = "RegionMap3D/AlpineRock/AlpineBoulders_";
        private const float RouteStart = -7f, RouteEnd = 124f;
        private readonly List<UnityEngine.Object> _assets = new List<UnityEngine.Object>();
        private readonly List<(Vector2 Point, float Radius)> _grassExclusions = new List<(Vector2, float)>();
        private GameObject _land, _cover, _stones;
        private Material _ground;
        private Material _water;
        private MeshRenderer _waterSurface;
        private RegionAlpineRiverReflection _bankReflection;

        public static bool TryFindReach(RegionData region, out Vector2 map)
        {
            map = default;
            if (region == null || region.Spec.Seed != SampleSeed || region.Downstream == null) return false;
            int n = region.Resolution;
            int radius = Mathf.Clamp(Mathf.RoundToInt(860f / region.CellMeters), 3, n / 10);
            float river = RegionGenerator.RiverThreshold(region);
            float best = float.NegativeInfinity;
            int reach = -1;
            for (int y = radius; y < n - radius; y++)
            for (int x = radius; x < n - radius; x++)
            {
                int i = x + y * n;
                float height = region.Height[i];
                if (height < 230f || region.Flow[i] < river || region.LakeDepth[i] > 0f) continue;
                int downstream = region.Downstream[i];
                if (downstream < 0 || !region.IsLand(downstream) || region.LakeDepth[downstream] > 0f) continue;
                float relief = 0f;
                int forest = 0;
                for (int dy = -radius; dy <= radius; dy += radius)
                for (int dx = -radius; dx <= radius; dx += radius)
                {
                    int nearby = i + dx + dy * n;
                    relief = Mathf.Max(relief, region.Height[nearby] - height);
                    if (region.Biome[nearby] == RegionBiome.Forest || region.Biome[nearby] == RegionBiome.Taiga) forest++;
                }
                if (relief < 100f || forest < 1) continue;
                // Prefer a wooded headwater below steep relief, with enough flow to read on the map.
                float score = Mathf.Min(relief, 500f) + forest * 24f
                    - Mathf.Abs(height - 1050f) * .17f - Mathf.Abs(Mathf.Log(region.Flow[i] / (2.8f * river))) * 27f;
                if (score <= best) continue;
                best = score;
                reach = i;
            }
            if (reach < 0) return false;
            map = new Vector2(region.MapXFromCell(reach), region.MapYFromCell(reach));
            return true;
        }

        private void Start() => Build(SampleSeed);

        public void Build(int seed)
        {
            if (_land) return;
            var source = RegionPropAssetRegistry.LoadFromResources();
            if (!source) throw new InvalidOperationException("The alpine reach needs the shared natural prop registry.");
            _ground = Own(new Material(ShaderFor("RegionAlpineGround")) { name = "Alpine grass, gravel, rock and snow" });
            SetSurface(_ground, "Grass", Meadow + "Color", Meadow + "NormalGL", Meadow + "Roughness", Meadow + "AmbientOcclusion", Meadow + "Displacement");
            _ground.SetTexture("_MeadowFarCanopy", RegionGrasslandCover.FarCanopyTexture());
            const string gravel = Surfaces + "Wash/Ground007_1K-JPG_";
            SetSurface(_ground, "Gravel", gravel + "Color", gravel + "NormalGL", gravel + "Roughness", gravel + "AmbientOcclusion", gravel + "Displacement");
            const string rock = Surfaces + "Mudstone/dark_rock_02_";
            SetSurface(_ground, "Rock", rock + "diff_1k", rock + "nor_gl_1k", rock + "rough_1k", rock + "ao_1k", rock + "disp_1k");
            _water = Own(new Material(ShaderFor("RegionAlpineWater")) { name = "Flowing shallows and riffles" });

            _land = Group(transform, "Valley slopes and riverbed").gameObject;
            var ground = TerrainMesh();
            AddMesh(_land.transform, "Alpine valley terrain", ground, _ground, true).gameObject.AddComponent<MeshCollider>().sharedMesh = ground;
            _waterSurface = AddMesh(transform, "River surface", RiverMesh(), _water, false);
            _stones = Group(transform, "Bank and riffle rocks").gameObject;
            BuildStones(source, new Random(seed));
            _cover = Group(transform, "Conifer stands and riparian plants").gameObject;
            BuildCover(new Random(seed ^ 50131));
        }

        public Vector3[] WalkPoints()
        {
            var route = new Vector3[Mathf.CeilToInt(RouteEnd - RouteStart) + 1];
            for (int i = 0; i < route.Length; i++)
            {
                float z = Mathf.Lerp(RouteStart, RouteEnd, i / (float)(route.Length - 1));
                float x = Trail(z);
                route[i] = transform.TransformPoint(new Vector3(x, Height(x, z), z));
            }
            return route;
        }

        public void SetCoverVisible(bool visible)
        {
            _cover.SetActive(visible);
            _stones.SetActive(visible);
        }

        public void SetGroundColourVisible(bool visible) => _ground.SetFloat("_Clay", visible ? 0f : 1f);
        public void SetWaterTime(float seconds) => _water.SetFloat("_FixedTime", seconds);

        internal bool RefreshBankReflection(Camera view, float aspect, bool force)
        {
            _bankReflection ??= new RegionAlpineRiverReflection(_waterSurface, _water, transform.position,
                transform.TransformDirection(new Vector3(0f, 1f, -.022f)).normalized);
            return _bankReflection.Refresh(view, aspect, force);
        }

        internal void SetBankReflectionVisible(bool visible) => _bankReflection?.Show(visible);

        private static float Center(float z) => -1.7f + 5.2f * Mathf.Sin(z * .025f) + 6.3f * Mathf.Sin(z * .012f + .15f);
        private static float Width(float z) => (4.0f + 4.0f * Bell(z - 20f, 32f) - 1.35f * Bell(z - 81f, 23f)
            - .75f * Bell(z - 125f, 21f) + .4f * Mathf.Sin(z * .094f)) * Mathf.Lerp(1f, .24f, Ramp(151f, 235f, z));
        private static float Trail(float z) => Center(z) - Width(z) - 2.65f - .69f * Mathf.Sin(.051f * z + .5f);
        private static float Water(float z) => .022f * z + .43f * Ramp(46f, 57f, z) + .49f * Ramp(95f, 104f, z);
        private static float Rapid(float z) => Mathf.Max(Bell(z - 52f, 6.5f), Mathf.Max(Bell(z - 98f, 7.3f), .55f * Bell(z - 131f, 13f)));
        private static float Ramp(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        private static float Bell(float x, float radius) { float t = x / radius; return Mathf.Exp(-t * t); }

        private static float Ridge(float x, float z, float cx, float cz, float rx, float rz, float h)
        {
            float dx = (x - cx) / rx, dz = (z - cz) / rz;
            float radius = Mathf.Sqrt(dx * dx + dz * dz);
            if (radius >= 1.28f) return 0f;
            float azimuth = Mathf.Atan2(dz, dx);
            float ribs = .10f * Mathf.Cos(7f * azimuth + cx * .014f) + .06f * Mathf.Cos(13f * azimuth + z * .006f);
            float slope = 1f - radius * (1f + ribs);
            return h * Mathf.Pow(Mathf.Max(0f, slope), 1.23f);
        }

        private static float Height(float x, float z)
        {
            float side = x - Center(z), width = Width(z);
            float bank = Mathf.Abs(side) - width;
            float grain = Mathf.PerlinNoise(x * .12f + 14.1f, z * .13f + 40.4f) - .5f;
            float stream = 1f - Ramp(153f, 233f, z);
            float bottom = 0f;
            if (bank < 0f)
            {
                float bed = 1f - Mathf.Pow(Mathf.Abs(side) / width, 2.5f);
                bottom = Water(z) - .045f - bed * (1.34f - .83f * Rapid(z)) + grain * bed * .27f;
                if (stream >= .999f) return bottom;
            }

            float margin = Mathf.Max(bank, 0f);
            float y = Water(z) + Mathf.Lerp(-.045f, .63f, Ramp(0f, 2.7f, margin));
            float roll = (Mathf.PerlinNoise(x * .026f + 4f, z * .025f + 11f) - .5f) * 3.1f + 1.4f;
            y += Ramp(1f, 14f, margin) * roll + grain * .18f * Ramp(0f, 1.8f, margin);

            if (side > 0f)
            {
                float gorge = 10.4f * Bell(z - 71f, 34f) + 7.0f * Bell(z - 128f, 27f);
                float notch = .52f * Mathf.Sin(z * .21f) + .34f * Mathf.Sin(z * .59f + .6f);
                float ledge = .69f * Ramp(.81f + notch, 4.6f + notch, margin) + .31f * Ramp(4.5f, 13f, margin);
                float ribs = Mathf.PerlinNoise(z * .17f + margin * .21f, margin * .43f + 3f);
                float joints = z * .18f - margin * .36f + .58f * ribs;
                float crack = 1f - Ramp(.035f, .21f, Mathf.Abs(joints - Mathf.Round(joints)));
                float face = Ramp(.7f, 2.1f, margin) * (1f - Ramp(5.4f, 10f, margin));
                y += gorge * (ledge + face * (.14f * (ribs - .5f) - .071f * crack));
            }
            else y += 1.8f * Ramp(9f, 27f, margin);
            y += (side > 0f ? 18f : 12f) * Ramp(4f, 175f, margin);

            float hills = Mathf.Max(Ridge(x, z, -179f, 224f, 238f, 280f, 62f), Ridge(x, z, 179f, 270f, 245f, 320f, 87f));
            hills = Mathf.Max(hills, Ridge(x, z, -390f, 497f, 470f, 570f, 179f));
            hills = Mathf.Max(hills, Ridge(x, z, 455f, 660f, 620f, 550f, 235f));
            hills = Mathf.Max(hills, Ridge(x, z, -100f, 840f, 660f, 750f, 187f));
            float peaks = Mathf.Max(Ridge(x, z, -495f, 1580f, 1140f, 1170f, 512f), Ridge(x, z, 565f, 1860f, 1320f, 1260f, 588f));
            peaks = Mathf.Max(peaks, Ridge(x, z, -846f, 1840f, 1410f, 1250f, 515f));
            peaks = Mathf.Max(peaks, Ridge(x, z, 855f, 2100f, 1360f, 1260f, 554f));
            peaks = Mathf.Max(peaks, Ridge(x, z, 60f, 2560f, 1700f, 1450f, 550f));
            float mass = Mathf.Max(hills * Mathf.Lerp(Ramp(4f, 99f, margin), 1f, 1f - stream), peaks);
            float fracture = (Mathf.PerlinNoise(x * .0102f + z * .0048f + 17f, z * .0078f) - .5f) * 1.85f
                + (Mathf.PerlinNoise(x * .030f + z * .014f, z * .020f + 5f) - .5f) * .56f;
            float slope = y + mass + fracture * Mathf.Min(33f, mass * .15f);
            if (bank >= 0f) return slope;
            float infill = Ramp(0f, .1f + (1f - stream) * width, -bank);
            return Mathf.Lerp(slope, bottom, stream * infill);
        }

        private static Color Paint(float x, float z, Vector3 normal, float h)
        {
            float noise = Mathf.PerlinNoise(x * .135f + 5f, z * .111f + 36f);
            float bare = (1f - Ramp(-.12f, .96f + noise * 1.24f, Mathf.Abs(x - Center(z)) - Width(z))) * (1f - Ramp(151f, 205f, z));
            float trail = (1f - Ramp(.16f, .54f + noise * 1.02f, Mathf.Abs(x - Trail(z)))) * (1f - Ramp(131f, 176f, z));
            float stone = Mathf.Max((1f - Ramp(.50f, .86f, normal.y)) * (.72f + .28f * noise), Ramp(66f, 370f, h));
            float meadowFlecks = Ramp(.56f, .81f, noise) * .30f;
            float gully = Mathf.PerlinNoise(x * .030f + z * .018f + 15f, z * .009f);
            float snow = Ramp(397f, 555f, h + (gully - .5f) * 133f) * Ramp(.34f, .83f, normal.y) * Ramp(.30f, .68f, gully);
            float gravel = Mathf.Clamp01(Mathf.Max(bare, Mathf.Max(trail * (.66f + noise * .32f), meadowFlecks)));
            return new Color((1f - gravel) * (1f - stone), gravel * (1f - stone), stone * (1f - snow), snow);
        }

        private Mesh TerrainMesh()
        {
            var lateral = new List<float>();
            for (float x = 0f; x < 3100f; x += Mathf.Clamp(x * .042f, .36f, 80f)) lateral.Add(x);
            int mid = lateral.Count - 1, columns = 2 * mid + 1;
            var rows = new List<float>();
            for (float z = -135f; z < 3300f; z += z < 152f ? .67f : Mathf.Clamp((z - 140f) * .034f, 1f, 19f)) rows.Add(z);
            var vertices = new Vector3[columns * rows.Count];
            var uv = new Vector2[vertices.Length];
            for (int j = 0; j < rows.Count; j++)
            {
                float z = rows[j];
                float shift = Center(z);
                for (int i = 0; i < columns; i++)
                {
                    float x = shift + Mathf.Sign(i - mid) * lateral[Mathf.Abs(i - mid)];
                    int at = j * columns + i;
                    float h = Height(x, z);
                    vertices[at] = new Vector3(x, h, z);
                    uv[at] = new Vector2((1f - Ramp(.12f, 1.5f, Mathf.Abs(x - shift) - Width(z))) * (1f - Ramp(153f, 220f, z)), 0f);
                }
            }
            Mesh mesh = Grid("Continuous valley and bed", vertices, uv, columns, rows.Count);
            var colours = new Color[vertices.Length];
            Vector3[] normals = mesh.normals;
            for (int i = 0; i < vertices.Length; i++)
                colours[i] = Paint(vertices[i].x, vertices[i].z, normals[i], vertices[i].y);
            mesh.colors = colours;
            return mesh;
        }

        private Mesh RiverMesh()
        {
            const int columns = 13, rows = 730;
            var vertices = new Vector3[columns * rows];
            var uv = new Vector2[vertices.Length];
            for (int j = 0; j < rows; j++)
            {
                float z = Mathf.Lerp(-133f, 365f, j / (float)(rows - 1));
                for (int i = 0; i < columns; i++)
                {
                    float side = Mathf.Lerp(-1f, 1f, i / (float)(columns - 1));
                    int at = j * columns + i;
                    vertices[at] = new Vector3(Center(z) + side * (Width(z) + .62f), Water(z), z);
                    uv[at] = new Vector2(side, Rapid(z));
                }
            }
            return Grid("Curving river water", vertices, uv, columns, rows);
        }

        private static Mesh Grid(string name, Vector3[] vertices, Vector2[] uv, int columns, int rows)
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
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32, vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            return mesh;
        }

        private void BuildStones(IRegionPropAssetSource source, Random random)
        {
            var rock = Own(new Material(_ground) { name = "Exposed fractured stone" });
            rock.SetFloat("_RockObject", 1f);
            var damp = Own(new Material(rock) { name = "Saturated runnel stones" });
            damp.SetFloat("_ObjectWetness", .79f);
            var ledges = source.Models("NAT", "nat_stratified_slab");
            var cobbles = source.Models("NAT", "nat_pebble_cluster");
            if (ledges.Count == 0 || cobbles.Count == 0)
                throw new InvalidOperationException("Shared ledges and cobbles must be present in the prop registry.");

            MeshFilter[] near = LoadBoulderMeshes("near");
            MeshFilter[] far = LoadBoulderMeshes("far");
            if (near.Length != far.Length || near.Length < 6)
                throw new InvalidOperationException("Alpine boulder models must provide matching near and far meshes.");
            for (int i = 0; i < near.Length; i++)
                if (near[i].name != far[i].name) throw new InvalidOperationException("Alpine boulder LOD names must match.");
            Material weathered = BoulderMaterial();
            var wetBoulder = Own(new Material(weathered) { name = "Wet boulder faces" });
            wetBoulder.SetColor("_BaseColor", new Color(.82f, .82f, .78f));
            wetBoulder.SetFloat("_Smoothness", .83f);

            PlaceBoulder(near[5], far[5], weathered, Center(2.4f) - Width(2.4f) - .54f, 2.4f, new Vector3(2.55f, 1.4f, 1.98f), -23f);
            PlaceBoulder(near[0], far[0], weathered, Center(-.3f) - Width(-.3f) - .60f, -.3f, new Vector3(1.82f, .83f, 1.39f), 37f);
            PlaceBoulder(near[3], far[3], wetBoulder, Center(4.3f) - Width(4.3f) + 1.17f, 4.3f, new Vector3(2.45f, 1.12f, 1.56f), -13f);
            for (int i = 0; i < 64; i++)
            {
                float z = Range(random, -24f, 239f);
                float sign = i % 2 == 0 ? -1f : 1f;
                float x = Center(z) + sign * (Width(z) + Range(random, -1.8f, 2f));
                if (Mathf.Abs(x - Trail(z)) < 1.45f) continue;
                float size = Range(random, .5f, 1.85f);
                int shape = i % near.Length;
                PlaceBoulder(near[shape], far[shape], Height(x, z) < Water(z) + .12f ? wetBoulder : weathered,
                    x, z, new Vector3(size, size * Range(random, .28f, .58f), size * .78f), Range(random, 0f, 360f));
            }
            for (int i = 0; i < 32; i++)
            {
                float z = 30f + 3.43f * i + Range(random, -2.5f, 2.5f);
                float margin = Range(random, -.30f, 1.35f);
                float x = Center(z) + Width(z) + margin;
                float size = Range(random, 1.6f, 4.2f);
                int shape = (i * 3 + 1) % near.Length;
                PlaceBoulder(near[shape], far[shape], margin < .4f ? wetBoulder : weathered, x, z,
                    new Vector3(size * .88f, size * Range(random, .40f, .61f), size), Range(random, -44f, 37f), .39f);
            }
            for (int i = 0; i < 75; i++)
            {
                float z = Range(random, -20f, 175f);
                float x = Center(z) + Range(random, -.98f, .98f) * Width(z);
                float size = Range(random, .62f, 2.2f);
                PlaceStone(cobbles[i % cobbles.Count], damp, x, z, new Vector3(size, size * .21f, size * .84f), Range(random, 0f, 360f));
            }
            for (int i = 0; i < 47; i++)
            {
                float z = Range(random, -7f, 97f);
                float x = Trail(z) + Range(random, -.95f, .93f);
                float size = Range(random, .20f, .63f);
                PlaceStone(cobbles[i % cobbles.Count], rock, x, z, new Vector3(size, size * .14f, size * .67f), Range(random, 0f, 360f));
            }
            foreach (float middle in new[] { 51f, 97f, 133f })
            for (int i = 0; i < 8; i++)
            {
                float z = middle + Range(random, -3.6f, 3.6f);
                float x = Center(z) + Width(z) * Range(random, -.84f, .85f);
                float size = Range(random, .75f, 2.5f);
                PlaceStone(ledges[0], damp, x, z, new Vector3(size, size * .56f, size * .62f), Range(random, -55f, 55f));
            }
        }

        private static MeshFilter[] LoadBoulderMeshes(string lod)
        {
            GameObject catalogue = Resources.Load<GameObject>(BoulderAssets + lod);
            if (!catalogue) throw new InvalidOperationException("Missing alpine boulder catalogue for LOD " + lod);
            MeshFilter[] meshes = catalogue.GetComponentsInChildren<MeshFilter>();
            Array.Sort(meshes, (a, b) => string.CompareOrdinal(a.name, b.name));
            return meshes;
        }

        private Material BoulderMaterial()
        {
            Texture2D albedo = Resources.Load<Texture2D>(BoulderAssets + "Color");
            Texture2D normal = Resources.Load<Texture2D>(BoulderAssets + "NormalGL");
            Texture2D mask = Resources.Load<Texture2D>(BoulderAssets + "mask");
            if (!albedo || !normal || !mask) throw new InvalidOperationException("Missing alpine boulder material maps.");
            var material = Own(new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Weathered alpine boulders" });
            material.SetTexture("_BaseMap", albedo);
            material.SetTexture("_BumpMap", normal);
            material.SetTexture("_MetallicGlossMap", mask);
            material.SetTexture("_OcclusionMap", mask);
            material.SetFloat("_Smoothness", .6f);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");
            return material;
        }

        private void PlaceBoulder(MeshFilter near, MeshFilter far, Material material, float x, float z,
            Vector3 size, float yaw, float burial = .18f)
        {
            ExcludeTallGrass(x, z, size);
            Transform root = Group(_stones.transform, near.name);
            root.SetLocalPositionAndRotation(new Vector3(x, Height(x, z) - size.y * burial, z), Quaternion.Euler(0, yaw, 0));
            Bounds bounds = near.sharedMesh.bounds;
            Transform body = Group(root, "Boulder geometry");
            body.localScale = new Vector3(size.x / bounds.size.x, size.y / bounds.size.y, size.z / bounds.size.z);
            body.localPosition = -Vector3.Scale(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), body.localScale);
            var group = root.gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[]
            {
                new LOD(.065f, new Renderer[] { AddMesh(body, "Near", near.sharedMesh, material, true, owned: false) }),
                new LOD(.006f, new Renderer[] { AddMesh(body, "Far", far.sharedMesh, material, true, owned: false) }),
            });
            group.RecalculateBounds();
        }

        private void PlaceStone(RegionPropModel model, Material material, float x, float z, Vector3 size, float yaw, float burial = .16f)
        {
            ExcludeTallGrass(x, z, size);
            Transform root = Group(_stones.transform, model.Variant);
            root.SetLocalPositionAndRotation(new Vector3(x, Height(x, z) - size.y * burial, z), Quaternion.Euler(0f, yaw, 0f));
            Transform body = Group(root, "Rock geometry");
            Renderer[] near = StoneLod(model.Lod0, body, material);
            var bounds = new Bounds();
            bool first = true;
            foreach (Renderer renderer in near)
            {
                Bounds local = renderer.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y,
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
            group.SetLODs(new[] { new LOD(.098f, near), new LOD(.009f, StoneLod(model.Lod1, body, material)) });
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

        private void BuildCover(Random random)
        {
            Material foliage = Own(RegionWoodlandView.CreatePlantMaterial("Alpine conifers and sedges"));
            foliage.shader = ShaderFor("RegionWoodland");
            foliage.SetFloat("_ParkFoliage", 1f);
            var fir = Resources.Load<GameObject>(FirAssets + "AlpineFir-near");
            if (!fir) throw new InvalidOperationException("The alpine reach needs the detailed fir model.");
            Material twigs = FirMaterial("Twigs", true);
            Material branches = FirMaterial("Branches", false);
            Transform closeFir = Group(_cover.transform, "Fir trees with needle geometry");
            var trees = Forms(RegionWoodlandForm.Conifer, false);
            var fullTrees = Forms(RegionWoodlandForm.Conifer, true);
            Mesh reducedFir = Own(trees[3].ToMesh("Fir crown and trunk LOD"));
            PlaceFir(closeFir, fir, twigs, branches, reducedFir, foliage, Trail(3f) - 9.8f, 3f, 10.2f, 76f);
            PlaceFir(closeFir, fir, twigs, branches, reducedFir, foliage, Trail(13f) - 6.1f, 13f, 11.4f, 124f);
            PlaceFir(closeFir, fir, twigs, branches, reducedFir, foliage, Center(22f) + Width(22f) + 8.9f, 22f, 10.9f, 243f);
            var shrubs = Forms(RegionWoodlandForm.Shrub, true, RegionWoodlandPreset.NaturePark);
            int highDetail = 3;
            for (int section = 0; section < 9; section++)
            {
                float start = -42f + section * 54f;
                bool near = section < 4;
                var stand = new RegionWoodlandGeometry();
                for (int i = 0; i < (near ? 395 : 202); i++)
                {
                    float z = start + Range(random, 0f, 54f);
                    float margin = Range(random, 8.8f, 64f + section * 38f);
                    float x = Center(z) + Width(z) + margin + 1.6f;
                    if (i % 2 != 0) x = Center(z) - Width(z) - margin - (near ? 9f : 0f);
                    float group = Mathf.PerlinNoise(x * .020f + 2f, z * .027f + 9f);
                    if (group < .46f || Height(x, z) > 325f) continue;
                    float size = Range(random, 6.4f, near ? 16.1f : 18f);
                    float yaw = Range(random, 0f, 360f);
                    if (z > -12f && z < 116f && margin < 32f && highDetail < 37)
                    {
                        PlaceFir(closeFir, fir, twigs, branches, reducedFir, foliage, x, z, size, yaw);
                        highDetail++;
                    }
                    else Plant(stand, section < 3 && margin < 95f ? fullTrees : trees, i, x, z, size, yaw);
                }
                if (stand.TriangleCount > 0)
                    AddMesh(_cover.transform, "Fir stands " + section, stand.ToMesh("Fir stands " + section), foliage, false);
                if (!near) continue;
                var plants = new RegionWoodlandGeometry();
                for (int i = 0; i < 1080; i++)
                {
                    float z = start + Range(random, 0f, 54f);
                    float margin = Range(random, .55f, 17f) * Range(random, .44f, 1f);
                    float x = Center(z) + (i % 3 == 0 ? 1f : -1f) * (Width(z) + margin);
                    if (Mathf.Abs(x - Trail(z)) < 1.85f || !GrassCanGrow(x, z, .84f)) continue;
                    float cluster = Mathf.PerlinNoise(x * .21f + 26f, z * .26f + 8f);
                    if (cluster < .62f || i % 4 != 0) continue;
                    Plant(plants, shrubs, i, x, z, Range(random, .43f, 1.42f), Range(random, 0f, 360f));
                }
                if (plants.TriangleCount > 0)
                    AddMesh(_cover.transform, "Riparian shrubs " + section, plants.ToMesh("Riparian shrubs " + section), foliage, true);
            }
            BuildBankMeadow();
        }

        private void ExcludeTallGrass(float x, float z, Vector3 size)
        {
            if (size.y < .34f || Height(x, z) < Water(z) - .12f) return;
            _grassExclusions.Add((new Vector2(x, z), Mathf.Min(size.x, size.z) * .41f));
        }

        private bool GrassCanGrow(float x, float z, float minNormalY)
        {
            if (BankNormal(x, z).y < minNormalY) return false;
            var point = new Vector2(x, z);
            foreach (var stone in _grassExclusions)
                if ((point - stone.Point).sqrMagnitude < stone.Radius * stone.Radius) return false;
            return true;
        }

        private static Vector3 BankNormal(float x, float z)
        {
            const float step = .34f;
            return new Vector3(Height(x - step, z) - Height(x + step, z), step * 2f,
                Height(x, z - step) - Height(x, z + step)).normalized;
        }

        private void BuildBankMeadow()
        {
            Material shared = RegionGrasslandCover.CreateMaterial(RegionGrasslandStyle.Colonies);
            if (!shared) throw new InvalidOperationException("The meadow grass shader is required for the riverbank.");
            Material material = Own(shared);
            material.SetVector("_MeadowLeafTint", new Vector4(.68f, .84f, .67f, 1f));
            RegionGrasslandCover.UseSwardCurtains(material, 0f);
            Transform meadow = Group(_cover.transform, "Bank meadow grass");
            const int section = 28;
            for (int band = 0; band < 2; band++)
            {
                bool detail = band == 0;
                float spacing = detail ? .49f : 1.01f;
                float breadth = detail ? 17f : 39f;
                for (int start = -18; start < (detail ? 157 : 206); start += section)
                {
                    var curtains = new RegionGrasslandCover.MeadowCurtainMesh();
                    for (int j = 0; j < section / spacing; j++)
                    for (int i = 0; i < breadth / spacing; i++)
                    for (int bank = -1; bank <= 1; bank += 2)
                    {
                        int row = start * 64 + j;
                        uint salt = (uint)(2251 + band * 310 + bank * 49);
                        float z = start + (j + RegionNoise.Hash01(i, row, salt)) * spacing;
                        float margin = .44f + (i + RegionNoise.Hash01(i, row, salt + 1)) * spacing;
                        float x = Center(z) + bank * (Width(z) + margin);
                        float growth = Mathf.PerlinNoise(x * .22f + 15f, z * .15f + 1f);
                        float trail = Mathf.Abs(x - Trail(z));
                        float shoulder = Ramp(.77f, 1.77f, trail);
                        float moisture = 1f - Ramp(1.25f, 12f, margin);
                        float coverage = Mathf.Lerp(.39f, .96f, Ramp(.30f, .62f, growth)) * Ramp(.2f, .66f, margin);
                        if (trail < .78f || RegionNoise.Hash01(i, row, salt + 2) > coverage * .93f || !GrassCanGrow(x, z, .77f)) continue;
                        Vector3 normal = BankNormal(x, z);
                        var slope = new Vector2(-normal.x, -normal.z) / normal.y;
                        float variety = RegionNoise.Hash01(i, row, salt + 3);
                        float height = Mathf.Lerp(.22f, .54f, growth * .64f + moisture * .36f) * Mathf.Lerp(.57f, 1f, shoulder);
                        float width = spacing * Mathf.Lerp(1.25f, 1.91f, variety) * Mathf.Lerp(.70f, 1f, shoulder);
                        // Near-parallel boards turned with the meadow's wind field: random turns cross neighbouring boards into X shapes.
                        float yaw = RegionGrasslandCover.MeadowWindAngle(x, z) + (RegionNoise.Hash01(i, row, salt + 4) - .5f) * .5f;
                        var tint = new Color32((byte)(255 * growth), (byte)(255 * variety), 249, (byte)(255 * moisture));
                        int variant = moisture > .45f ? 1 : variety > .81f ? 3 : 0;
                        curtains.Plant(new Vector3(x, Height(x, z) - .25f * height, z), normal, slope, tint, yaw, width, height, variant, detail);
                    }
                    Mesh mesh = curtains.ToMesh("Bank meadow " + start + (detail ? " near" : " middle"));
                    if (mesh) AddMesh(meadow, mesh.name, mesh, material, false);
                }
            }
        }

        private Material FirMaterial(string part, bool cutout)
        {
            var material = Own(new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Alpine Fir " + part });
            string prefix = FirAssets + "Fir" + part;
            Texture2D color = Resources.Load<Texture2D>(prefix + "_Color");
            Texture2D normal = Resources.Load<Texture2D>(prefix + "_NormalGL");
            Texture2D surface = Resources.Load<Texture2D>(prefix + "_mask");
            if (!color || !normal || !surface) throw new InvalidOperationException("The fir material maps are missing for " + part);
            material.SetTexture("_BaseMap", color);
            material.SetTexture("_BumpMap", normal);
            material.SetTexture("_MetallicGlossMap", surface);
            material.SetTexture("_OcclusionMap", surface);
            material.SetFloat("_Smoothness", .53f);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");
            if (cutout)
            {
                material.SetColor("_BaseColor", new Color(.61f, .71f, .54f, 1f));
                material.SetFloat("_Cull", (int)CullMode.Off);
                material.SetFloat("_AlphaClip", 1f);
                material.SetFloat("_Cutoff", .39f);
                material.EnableKeyword("_ALPHATEST_ON");
                material.SetOverrideTag("RenderType", "TransparentCutout");
                material.renderQueue = (int)RenderQueue.AlphaTest;
            }
            return material;
        }

        private static void PlaceFir(Transform parent, GameObject model, Material twigs, Material branches,
            Mesh reducedFir, Material foliage, float x, float z, float height, float yaw)
        {
            Transform root = Group(parent, "Fir");
            root.SetLocalPositionAndRotation(new Vector3(x, Height(x, z) - .04f, z), Quaternion.Euler(0f, yaw, 0f));
            var body = Instantiate(model, root, false);
            Renderer[] detailed = body.GetComponentsInChildren<Renderer>();
            float metres = 0f;
            foreach (Renderer renderer in detailed)
            {
                metres = Mathf.Max(metres, renderer.bounds.size.y);
                Material[] slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                    slots[i] = slots[i] && slots[i].name.IndexOf("twigs", StringComparison.OrdinalIgnoreCase) >= 0 ? twigs : branches;
                renderer.sharedMaterials = slots;
            }
            if (metres < .001f) throw new InvalidOperationException("The detailed fir has no renderable geometry.");
            body.transform.localScale *= height / metres;
            var simple = Group(root, "Distant needles");
            simple.localScale = Vector3.one * height;
            simple.gameObject.AddComponent<MeshFilter>().sharedMesh = reducedFir;
            var rendererFar = simple.gameObject.AddComponent<MeshRenderer>();
            rendererFar.sharedMaterial = foliage;
            rendererFar.shadowCastingMode = ShadowCastingMode.Off;
            var lod = root.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.17f, detailed), new LOD(.006f, new Renderer[] { rendererFar }) });
            lod.RecalculateBounds();
        }

        private static RegionWoodlandGeometry[] Forms(RegionWoodlandForm form, bool detailed, RegionWoodlandPreset preset = RegionWoodlandPreset.Forest)
        {
            var forms = new RegionWoodlandGeometry[5];
            for (int i = 0; i < forms.Length; i++) forms[i] = RegionWoodlandGeometry.Plant(form, i, detailed, detailed, preset);
            return forms;
        }

        private static void Plant(RegionWoodlandGeometry batch, RegionWoodlandGeometry[] forms, int i, float x, float z, float h, float yaw) =>
            batch.Append(forms[i % forms.Length], new Vector3(x, Height(x, z) - .025f, z), h, yaw);

        private static float Range(Random random, float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());

        private static Transform Group(Transform parent, string name)
        {
            var group = new GameObject(name);
            group.transform.SetParent(parent, false);
            return group.transform;
        }

        private MeshRenderer AddMesh(Transform parent, string name, Mesh mesh, Material material, bool cast, bool owned = true)
        {
            GameObject node = Group(parent, name).gameObject;
            node.AddComponent<MeshFilter>().sharedMesh = owned ? Own(mesh) : mesh;
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = cast ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return renderer;
        }

        private static Shader ShaderFor(string name)
        {
            var shader = Resources.Load<Shader>("RegionMap3D/" + name);
            if (!shader || !shader.isSupported) throw new InvalidOperationException("The alpine reach needs " + name + ".");
            return shader;
        }

        private static void SetSurface(Material material, string layer, string color, string normal, string roughness, string ao, string height)
        {
            material.SetTexture("_" + layer + "Color", Resources.Load<Texture2D>(color));
            material.SetTexture("_" + layer + "Normal", Resources.Load<Texture2D>(normal));
            material.SetTexture("_" + layer + "Roughness", Resources.Load<Texture2D>(roughness));
            material.SetTexture("_" + layer + "AO", Resources.Load<Texture2D>(ao));
            material.SetTexture("_" + layer + "Height", Resources.Load<Texture2D>(height));
        }

        internal T Own<T>(T asset) where T : UnityEngine.Object
        {
            asset.hideFlags = HideFlags.DontSave;
            _assets.Add(asset);
            return asset;
        }

        private void OnDestroy()
        {
            _bankReflection?.Dispose();
            foreach (UnityEngine.Object asset in _assets) if (asset) Destroy(asset);
            _assets.Clear();
        }
    }
}
