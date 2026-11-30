using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Vastcore.RegionMap
{
    /// <summary>Fixed eye-level alpine sample built in its own preview scene.</summary>
    public sealed partial class RegionAlpineRiverVignette : MonoBehaviour
    {
        private const string MapResources = "RegionMap3D/";
        private const string Assets = MapResources + "AlpineRiverVignette/";
        private const float NearEdge = -4f;
        private const float FarEdge = 30f;
        private const float WaterSlope = .0035f;

        // Distance up the valley, left bank, right bank, and path centre in metres.
        private static readonly (float Z, float Left, float Right, float Trail)[] Stations =
        {
            (NearEdge, 1.15f, 17.8f, -1.3f), (0f, .62f, 16.8f, -1.15f),
            (3f, -.35f, 16.2f, -1.85f), (6f, -1.05f, 15.3f, -2.83f),
            (10f, -2.15f, 13.4f, -4.44f), (14f, -4.48f, 11.2f, -6.27f),
            (18f, -5.52f, 9.8f, -7.31f), (22f, -5.58f, 7.9f, -7.47f),
            (26f, -4.21f, 5.94f, -6.72f), (FarEdge, -2.80f, 4.4f, -5.66f)
        };

        private readonly List<UnityEngine.Object> _generated = new List<UnityEngine.Object>();
        private readonly List<(MeshRenderer Renderer, Material Surface)> _cliffMeshes =
            new List<(MeshRenderer, Material)>();
        private GameObject _cover;
        private Material _terrain;
        private Material _water;
        private Material _clay;
        private RegionAlpineRiverReflection _reflection;
        private Func<string, Type, UnityEngine.Object> _loadSampleAsset;
        private Vector3 _eye;
        private Quaternion _eyeDirection;

        public Camera View { get; private set; }
        public MeshRenderer Ground { get; private set; }
        public MeshRenderer Water { get; private set; }
        public bool PostProcessing
        {
            get => View.GetUniversalAdditionalCameraData().renderPostProcessing;
            set => View.GetUniversalAdditionalCameraData().renderPostProcessing = value;
        }

        public static RegionAlpineRiverVignette Create(Func<string, Type, UnityEngine.Object> loadSampleAsset)
        {
            var stage = new GameObject("Alpine River — 30 m review").AddComponent<RegionAlpineRiverVignette>();
            stage._loadSampleAsset = loadSampleAsset ?? throw new ArgumentNullException(nameof(loadSampleAsset));
            stage.Build();
            return stage;
        }

        private void Build()
        {
            _cover = Child(transform, "Grass, rocks and conifers").gameObject;
            BuildLighting();
            BuildBackdrop();
            BuildGround();
            BuildWater();
            BuildCliff();
            BuildShore(WaterlineRockMaterial("WaterlineBoulder", 1f));
            BuildGrass();
            BuildTrees();
        }

        private void BuildLighting()
        {
            View = Child(transform, "Eye-level camera").gameObject.AddComponent<Camera>();
            View.gameObject.tag = "MainCamera";
            View.fieldOfView = 42f;
            View.nearClipPlane = .07f;
            View.farClipPlane = 260f;
            View.aspect = 16f / 9f;
            _eye = new Vector3(0f, SurfaceHeight(0f, 0f) + 1.65f, 0f);
            _eyeDirection = Quaternion.Euler(4f, 0f, 0f);
            ShowEyeView();

            var sun = Child(transform, "Afternoon sun").gameObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            var atmosphere = RegionAtmosphere.Create(RegionAtmosphere.Preset.ClearAfternoon);
            atmosphere.SunAltitudeDegrees = 38f;
            atmosphere.SunIntensity = 2.45f;
            atmosphere.SunColor = new Color(1f, .96f, .87f);
            atmosphere.PostExposure = .48f;
            atmosphere.VignetteIntensity = .02f;
            atmosphere.BloomIntensity = .10f;
            atmosphere.FogDensity = .0007f;
            atmosphere.PrepareSun();
            atmosphere.Apply(View, sun, 0f, asset => _generated.Add(asset)).transform.SetParent(transform, false);
            sun.transform.rotation = Quaternion.Euler(38f, 65f, 0f);
            var cameraData = View.GetUniversalAdditionalCameraData();
            cameraData.requiresDepthTexture = true;
            cameraData.requiresColorTexture = true;
        }

        private void BuildBackdrop()
        {
            const float distance = 135f;
            float halfHeight = distance * Mathf.Tan(21f * Mathf.Deg2Rad) * 1.105f;
            float halfWidth = halfHeight * 16f / 9f;
            Mesh background = Own(new Mesh { name = "Distant alpine valley matte" });
            // Raise the forested foot of the matte behind the reach while keeping the high skyline fixed.
            var bands = new[] { (0f, 0f), (.49f, .26f), (.61f, .43f), (.78f, .78f), (1f, 1f) };
            var corners = new Vector3[bands.Length * 2];
            var uv = new Vector2[corners.Length];
            var faces = new List<int>();
            for (int row = 0; row < bands.Length; row++)
            {
                var (v, sourceV) = bands[row];
                float y = (2f * v - 1f) * halfHeight;
                int left = 2 * row;
                corners[left] = new Vector3(-halfWidth, y, 0f);
                corners[left + 1] = new Vector3(halfWidth, y, 0f);
                uv[left] = new Vector2(0f, sourceV);
                uv[left + 1] = new Vector2(1f, sourceV);
                if (row > 0) faces.AddRange(new[] { left - 2, left, left - 1, left - 1, left, left + 1 });
            }
            background.vertices = corners;
            background.uv = uv;
            background.SetTriangles(faces, 0);
            background.RecalculateBounds();
            var sky = Own(new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "Distant valley photograph" });
            sky.SetTexture("_BaseMap", Require<Texture2D>(Assets + "AlpineDistantValley_Color"));
            sky.SetColor("_BaseColor", new Color(1.19f, 1.19f, 1.19f));
            sky.SetFloat("_Cull", (int)CullMode.Off);
            MeshRenderer backdrop = Draw(transform, "Backdrop beyond 30 metres", background, sky, false);
            backdrop.transform.SetPositionAndRotation(_eye + _eyeDirection * (Vector3.forward * distance), _eyeDirection);
        }

        private void BuildGround()
        {
            _terrain = Own(new Material(Require<Shader>(MapResources + "RegionAlpineGround"))
            {
                name = "Dry meadow, gravel path and riverbed"
            });
            _terrain.SetFloat("_VignetteTerrain", 1f);
            _terrain.SetTexture("_MeadowFarCanopy", RegionGrasslandCover.FarCanopyTexture());
            const string meadow = "MapGenerator/Textures/Grass005_1K-JPG/Grass005_1K-JPG_";
            SetLayer(_terrain, "Grass", meadow, "Color", "NormalGL", "Roughness", "AmbientOcclusion", "Displacement");
            SetLayer(_terrain, "Gravel", Assets + "Riverbed_", "Color", "NormalGL", "Roughness", "AmbientOcclusion", "Displacement");
            const string rock = MapResources + "Surfaces/Mudstone/dark_rock_02_";
            SetLayer(_terrain, "Rock", rock, "diff_1k", "nor_gl_1k", "rough_1k", "ao_1k", "disp_1k");

            const int columns = 206, rows = 181;
            var vertices = new Vector3[columns * rows];
            var moisture = new Vector2[vertices.Length];
            var paint = new Color[vertices.Length];
            for (int row = 0; row < rows; row++)
            {
                float z = Mathf.Lerp(NearEdge, FarEdge, row / (rows - 1f));
                var section = Section(z);
                for (int col = 0; col < columns; col++)
                {
                    float x = Mathf.Lerp(-18.4f, 21.5f, col / (columns - 1f));
                    int at = row * columns + col;
                    float y = SurfaceHeight(x, z, section);
                    vertices[at] = new Vector3(x, y, z);
                    float shore = Mathf.Max(section.Left - x, x - section.Right);
                    moisture[at] = new Vector2(1f - Ramp(-.14f, .59f, shore), 0f);
                    float ripple = Noise(x, z, 3.25f);
                    float path = 1f - Ramp(.43f, .76f, Mathf.Abs(x - section.Trail) + .25f * (ripple - .5f));
                    float gravel = Mathf.Max(path * Mathf.Lerp(.46f, .77f, ripple), 1f - Ramp(-.075f, .38f, shore));
                    float rightBank = x - section.Right;
                    float rockCover = Ramp(.3f, 2.2f, rightBank) * Mathf.Lerp(.42f, .82f, ripple);
                    // Continue the cliff material into its exposed foot at the waterline.
                    float cliffFoot = Ramp(-.28f, .28f, rightBank) * (1f - Ramp(.72f, 1.58f, rightBank))
                        * Ramp(10f, 13.7f, z) * (1f - Ramp(28.2f, 30f, z));
                    rockCover = Mathf.Max(rockCover, .93f * cliffFoot);
                    gravel *= 1f - .83f * cliffFoot;
                    paint[at] = new Color((1f - gravel) * (1f - rockCover), gravel, rockCover, 0f);
                }
            }
            Mesh surface = Own(Grid("Continuous bank and riverbed", vertices, moisture, columns, rows));
            surface.colors = paint;
            Ground = Draw(transform, "Alpine vignette ground", surface, _terrain, true);
        }

        private void BuildWater()
        {
            _water = Own(new Material(Require<Shader>(MapResources + "RegionAlpineWater")) { name = "Vignette water and riffles" });
            _water.SetFloat("_VignetteWater", 1f);
            _water.SetTexture("_RiffleFoam", Require<Texture2D>(Assets + "Riffle_Opacity"));
            const int columns = 109, rows = 206;
            var vertices = new Vector3[columns * rows];
            var flow = new Vector2[vertices.Length];
            for (int row = 0; row < rows; row++)
            {
                float z = Mathf.Lerp(NearEdge, FarEdge, row / (rows - 1f));
                var section = Section(z);
                for (int col = 0; col < columns; col++)
                {
                    float u = col / (columns - 1f);
                    float x = Mathf.Lerp(section.Left - .15f, section.Right + .18f, u);
                    float activity = Riffle(x, z, u);
                    float crest = activity * (.093f * Mathf.Sin(z * 5.8f + x * 2.9f) + .036f * Mathf.Sin(z * 8.1f - x * 3.0f));
                    int at = row * columns + col;
                    vertices[at] = new Vector3(x, WaterLevel(z) + crest, z);
                    flow[at] = new Vector2(2f * u - 1f, activity);
                }
            }
            Mesh surface = Own(Grid("Pool and connected riffle surfaces", vertices, flow, columns, rows));
            Water = Draw(transform, "Alpine vignette flowing water", surface, _water, false);
            _reflection = new RegionAlpineRiverReflection(Water, _water, Vector3.zero, new Vector3(0f, 1f, -WaterSlope).normalized);
        }

        private static float Riffle(float x, float z, float across)
        {
            // Angled breaks in the bed first deflect flow from the cliff into the centre.
            float upstream = z + .87f * x;
            float wave = Mathf.Max(
                Mathf.Exp(-Mathf.Pow((upstream - 25.80f) / 1.60f, 2f)),
                .96f * Mathf.Exp(-Mathf.Pow((upstream - 29.4f) / 1.37f, 2f)));
            float channel = Ramp(.17f, .43f, across) * (1f - Ramp(.89f, 1.04f, across));
            return Mathf.Clamp01(wave * channel * Mathf.Lerp(.75f, 1.22f, Noise(x, z, .64f)));
        }

        private static float WaterLevel(float z) => WaterSlope * z;

        private static (float Left, float Right, float Trail) Section(float z)
        {
            for (int next = 1; next < Stations.Length; next++)
            {
                var b = Stations[next];
                if (z > b.Z) continue;
                var a = Stations[next - 1];
                float t = Mathf.InverseLerp(a.Z, b.Z, z);
                float curve = Mathf.Lerp(t, t * t * (3f - 2f * t), .28f);
                return (Mathf.Lerp(a.Left, b.Left, curve), Mathf.Lerp(a.Right, b.Right, curve),
                    Mathf.Lerp(a.Trail, b.Trail, curve));
            }
            var last = Stations[Stations.Length - 1];
            return (last.Left, last.Right, last.Trail);
        }

        private static float SurfaceHeight(float x, float z) => SurfaceHeight(x, z, Section(z));

        private static float SurfaceHeight(float x, float z, (float Left, float Right, float Trail) section)
        {
            float fromLeft = x - section.Left;
            float fromRight = section.Right - x;
            float water = WaterLevel(z);
            float detail = (Noise(x, z, 2.23f) - .5f) * .064f;
            if (fromLeft >= 0f && fromRight >= 0f)
            {
                float deep = Mathf.Min(.09f * fromLeft + .85f * Ramp(2.8f, 8.2f, fromLeft),
                    .22f * fromRight + .78f * Ramp(.8f, 4.9f, fromRight));
                float riffle = Riffle(x, z, fromLeft / (section.Right - section.Left));
                return water - .022f - deep * (1f - .72f * riffle) + detail;
            }

            float margin = Mathf.Max(-fromLeft, -fromRight);
            float roll = (Noise(x, z, .275f) - .46f) * Ramp(0f, 3.1f, margin);
            float shoulder = -.022f + .20f * Ramp(0f, 1.1f, margin);
            if (fromLeft < 0f)
            {
                float slope = .22f * margin + .15f * Mathf.Max(0f, margin - 3.4f);
                float pathRut = .047f * (1f - Ramp(.36f, .79f, Mathf.Abs(x - section.Trail)));
                return water + shoulder + slope + roll * .63f + detail - pathRut;
            }
            // The bank is cut back behind the scanned ledges so their waterline and faces stay exposed.
            float cut = Ramp(8f, 14f, z) * (1f - Ramp(4.8f, 8.7f, margin));
            float bankRise = margin * Mathf.Lerp(.48f, .115f, cut);
            return water + shoulder + bankRise + roll * .41f + detail;
        }

        private static Mesh Grid(string label, Vector3[] vertices, Vector2[] uv, int columns, int rows)
        {
            var faces = new int[6 * (columns - 1) * (rows - 1)];
            int index = 0;
            for (int row = 0; row < rows - 1; row++)
            for (int col = 0; col < columns - 1; col++)
            {
                int a = row * columns + col;
                int b = a + columns;
                faces[index++] = a;
                faces[index++] = b;
                faces[index++] = a + 1;
                faces[index++] = a + 1;
                faces[index++] = b;
                faces[index++] = b + 1;
            }
            var mesh = new Mesh { name = label, vertices = vertices, uv = uv, triangles = faces };
            mesh.RecalculateNormals();
            return mesh;
        }

        private void SetLayer(Material material, string layer, string root,
            string color, string normal, string roughness, string ao, string height)
        {
            material.SetTexture("_" + layer + "Color", Require<Texture2D>(root + color));
            material.SetTexture("_" + layer + "Normal", Require<Texture2D>(root + normal));
            material.SetTexture("_" + layer + "Roughness", Require<Texture2D>(root + roughness));
            material.SetTexture("_" + layer + "AO", Require<Texture2D>(root + ao));
            material.SetTexture("_" + layer + "Height", Require<Texture2D>(root + height));
        }

        private T Require<T>(string path) where T : UnityEngine.Object
        {
            T asset = path.StartsWith(Assets, StringComparison.Ordinal)
                ? _loadSampleAsset(path.Substring(Assets.Length), typeof(T)) as T
                : Resources.Load<T>(path);
            if (!asset) throw new InvalidOperationException("Missing alpine vignette asset: " + path);
            return asset;
        }

        private T Own<T>(T asset) where T : UnityEngine.Object
        {
            _generated.Add(asset);
            return asset;
        }

        private static Transform Child(Transform parent, string label)
        {
            var node = new GameObject(label);
            node.transform.SetParent(parent, false);
            return node.transform;
        }

        private static MeshRenderer Draw(Transform parent, string label, Mesh mesh, Material material, bool shadows)
        {
            GameObject node = Child(parent, label).gameObject;
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return renderer;
        }

        private static float Noise(float x, float z, float scale) => Mathf.PerlinNoise(17.2f + x * scale, 26.7f + z * scale);
        private static float Ramp(float a, float b, float value) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, value));

        public void ShowEyeView() => View.transform.SetPositionAndRotation(_eye, _eyeDirection);

        public void ShowGrassDetail()
        {
            // Keep the accepted eye position and turn toward both shoulders of the path.
            View.fieldOfView = 30f;
            View.transform.SetPositionAndRotation(_eye, Quaternion.Euler(18f, -27f, 0f));
        }

        public void ShowShoreDetail()
        {
            var eye = new Vector3(-1.28f, 1.49f, 2.1f);
            View.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(new Vector3(.32f, .26f, 6.65f) - eye));
        }

        public void ShowHeroRockDetail()
        {
            var eye = new Vector3(.92f, 1.62f, 2.80f);
            View.fieldOfView = 36f;
            View.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(new Vector3(-.76f, .43f, 6.42f) - eye));
        }

        public void ShowOverview()
        {
            var eye = new Vector3(-7f, 24f, -5f);
            View.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(new Vector3(0f, 0f, 16.5f) - eye));
        }

        public void ShowCover(bool visible) => _cover.SetActive(visible);
        public void FreezeWater(float time) => _water.SetFloat("_FixedTime", time);
        public void ShowReflection(bool visible) => _reflection.Show(visible);
        public bool RefreshReflection() => _reflection.Refresh(View, View.aspect, true);

        public void ShowMaterial(bool visible)
        {
            _terrain.SetFloat("_Clay", visible ? 0f : 1f);
            foreach (var cliff in _cliffMeshes) cliff.Renderer.sharedMaterial = visible ? cliff.Surface : _clay;
        }

        private void Start() => _reflection.Refresh(View, View.aspect, false);

        private void OnDestroy()
        {
            _reflection?.Dispose();
            foreach (UnityEngine.Object asset in _generated)
                if (asset) Destroy(asset);
        }
    }
}
