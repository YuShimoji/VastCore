using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionDryCreekMenu
    {
        private const string MenuPath = "Vastcore/Region Map/Woodland Samples/Dry Creek and Footpath";
        private const string GroundName = "Dry Creek terrain";
        private const string Art = "Assets/Art/WoodlandDryCreek/";
        private const string Tree = Art + "tree_small_02";
        private const string Fern = Art + "fern_02";

        private sealed class Stage
        {
            public RegionDryCreekTerrain Terrain;
            public MeshCollider Collider;
            public RegionDryCreekCover Cover;
            public GameObject Trees;
            public Camera Camera;
            public Light Sun;
            public Material Ground;
            public long BuildMs;
            public int Ferns;
        }

        [MenuItem(MenuPath)]
        public static void Open()
        {
            if (EditorApplication.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            int seed = Argument("-regionSeed", 8);
            Stage scene = Build(seed, grouped: true);
            SetSun(scene, Argument("-dryCreekSun", 38));
            SceneView.lastActiveSceneView?.AlignViewToObject(scene.Camera.transform);
            UnityEngine.Debug.Log(FormattableString.Invariant(
                $"[Dry Creek] seed={seed}, build={scene.BuildMs} ms. Play and focus Game: Space walks, W/S moves, A/D looks, Home restarts."));
        }

        private static Stage Build(int seed, bool grouped)
        {
            var watch = Stopwatch.StartNew();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var terrain = new RegionDryCreekTerrain(seed);
            var root = new GameObject("Dry Creek and Footpath");
            var ground = new GameObject(GroundName);
            ground.transform.SetParent(root.transform, false);
            Mesh mesh = terrain.BuildMesh();
            ground.AddComponent<MeshFilter>().sharedMesh = mesh;
            Material surface = CreateGround();
            ground.AddComponent<MeshRenderer>().sharedMaterial = surface;
            var collider = ground.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;

            GameObject trees = BuildTrees(root.transform, terrain);
            var cover = new RegionDryCreekCover(root.transform, terrain, grouped);
            int ferns = AddFernStands(cover, terrain);
            MatchDepositMaterials(cover);
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 48f;
            camera.nearClipPlane = 0.07f;
            camera.farClipPlane = 145f;
            camera.gameObject.AddComponent<RegionParkWalk>().Configure(terrain.Route());
            var sun = new GameObject("Dry Creek sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadowBias = 0.08f;
            sun.shadowNormalBias = 0.22f;
            var air = RegionAtmosphere.Create(RegionAtmosphere.Preset.ClearAfternoon);
            air.SunIntensity = 2.1f;
            air.AmbientIntensity = 1.14f;
            air.BounceIntensity = 0.22f;
            air.FogDensity = 0.0022f;
            air.Contrast = 1f;
            air.Saturation = -5f;
            air.VignetteIntensity = 0f;
            air.BloomIntensity = 0f;
            air.Apply(camera, sun, 0f, KeepInScene);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.0022f;
            RenderSettings.fogColor = new Color(0.60f, 0.65f, 0.64f);
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true)) KeepInScene(child.gameObject);
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true)) KeepInScene(filter.sharedMesh);
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials) KeepInScene(material);

            return new Stage
            {
                Terrain = terrain, Ground = surface, Collider = collider, Trees = trees, Cover = cover,
                Camera = camera, Sun = sun, BuildMs = watch.ElapsedMilliseconds, Ferns = ferns,
            };
        }

        private static void KeepInScene(Object asset)
        {
            if (asset && !EditorUtility.IsPersistent(asset)) asset.hideFlags &= ~HideFlags.DontSave;
        }

        private static Material CreateGround()
        {
            const string path = "RegionMap3D/";
            var material = new Material(Require(Resources.Load<Shader>(path + "RegionDryCreekGround"), "Dry Creek ground shader"));
            Bind("Litter", path + "Woodland/forest_floor_diff_1k", path + "Woodland/forest_floor_nor_gl_1k",
                path + "Woodland/forest_floor_rough_1k");
            foreach (string role in new[] { "Sand", "Wash", "Talus" })
            {
                string surface = path + "Surfaces/" + role + "/surface-";
                Bind(role, surface + "detail", surface + "normal", surface + "hra");
            }
            return material;

            void Bind(string role, string color, string normal, string rough)
            {
                material.SetTexture("_" + role + "Color", Require(Resources.Load<Texture2D>(color), color));
                material.SetTexture("_" + role + "Normal", Require(Resources.Load<Texture2D>(normal), normal));
                material.SetTexture("_" + role + "Rough", Require(Resources.Load<Texture2D>(rough), rough));
            }
        }

        private static GameObject BuildTrees(Transform parent, RegionDryCreekTerrain ground)
        {
            var model = Require(AssetDatabase.LoadAssetAtPath<GameObject>(Tree + ".fbx"), "Tree Small 02 FBX");
            var bark = LitMaterial(Tree + "_diff_1k.jpg", Tree + "_nor_gl_1k.jpg", new Color(0.89f, 0.86f, 0.82f));
            var branches = LitMaterial(Tree + "_branch_diff_1k.jpg", null, new Color(0.74f, 0.72f, 0.68f));
            var foliage = LitMaterial(Tree + "_leaves_diff_1k.jpg", null, new Color(0.78f, 0.79f, 0.67f));
            foliage.SetFloat("_Cull", (float)CullMode.Off);
            var forest = new GameObject("Forest edge");
            forest.transform.SetParent(parent, false);
            var rng = new System.Random(ground.Seed * 251 + 677);

            Plant(ground.Path(6.5f) - 2.65f, 6.5f, 1.66f);
            Plant(ground.Channel(9.5f) + 4.5f, 9.5f, 1.71f);
            Plant(ground.Channel(17.3f) + 3.7f, 17.3f, 1.52f);
            for (float row = -5f; row < 77f; row += 7.1f)
            for (int side = -1; side <= 1; side += 2)
            for (int column = 0; column < 3; column++)
            {
                float z = row + Range(rng, -3.1f, 3.1f);
                float offset = 3.85f + column * 8.8f + Range(rng, -0.6f, 2.7f);
                float x = side < 0 ? ground.Path(z) - offset : ground.Channel(z) + offset;
                if (column == 0 && z > 4f && z < 19f || column == 2 && Range(rng, 0f, 1f) < 0.37f) continue;
                Plant(x, z, Range(rng, 1.34f, 2.33f));
            }
            for (int column = 0; column < 5; column++)
                Plant(-8f + column * 4.15f + Range(rng, -1.1f, 1.1f), Range(rng, 65f, 78f), Range(rng, 1.32f, 2.02f));
            return forest;

            void Plant(float x, float z, float scale)
            {
                var tree = new GameObject("Broadleaf tree");
                tree.transform.SetParent(forest.transform, false);
                tree.transform.localPosition = new Vector3(x, ground.Height(x, z) - 0.075f, z);
                tree.transform.localRotation = Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f);
                tree.transform.localScale = new Vector3(scale * Range(rng, 0.72f, 1.06f), scale, scale);
                GameObject instance = Object.Instantiate(model, tree.transform, false);
                var parts = instance.GetComponentsInChildren<MeshRenderer>().ToDictionary(part => part.name);
                var lod = tree.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.27f, Parts("")), new LOD(0.018f, Parts("Far")) });
                lod.RecalculateBounds();

                Renderer[] Parts(string prefix) => new Renderer[]
                {
                    Part(prefix + "Bark", bark), Part(prefix + "Branches", branches), Part(prefix + "Leaves", foliage),
                };

                MeshRenderer Part(string name, Material material)
                {
                    if (!parts.TryGetValue(name, out MeshRenderer part))
                        throw new InvalidOperationException("The Tree Small 02 FBX is missing its " + name + " mesh.");
                    part.sharedMaterial = material;
                    return part;
                }
            }
        }

        private static int AddFernStands(RegionDryCreekCover cover, RegionDryCreekTerrain ground)
        {
            var model = Require(AssetDatabase.LoadAssetAtPath<GameObject>(Fern + "_1k.fbx"), "Fern 02 FBX");
            MeshFilter[] variants = model.GetComponentsInChildren<MeshFilter>().Where(part => part.sharedMesh).ToArray();
            if (variants.Length == 0) throw new InvalidOperationException("Fern 02 has no imported mesh.");
            var leaf = LitMaterial(Fern + "_diff_1k.png", Fern + "_nor_gl_1k.jpg", new Color(0.74f, 0.77f, 0.62f));
            leaf.SetFloat("_Cull", (float)CullMode.Off);
            leaf.SetFloat("_Cutoff", 0.43f);
            leaf.SetFloat("_AlphaClip", 1f);
            leaf.EnableKeyword("_ALPHATEST_ON");
            leaf.SetOverrideTag("RenderType", "TransparentCutout");
            leaf.renderQueue = (int)RenderQueue.AlphaTest;

            var rng = new System.Random(ground.Seed * 661 + 293);
            var sites = new[] { 10.7f, 13.9f, 16.8f, 19.8f, 24f, 28f, 32f, 39.7f, 45f, 49.5f, 55f };
            int count = 0;
            for (int i = 0; i < sites.Length; i++)
            {
                int plants = 2 + i % 3;
                var stand = new GameObject("Fern stand");
                stand.transform.SetParent(cover.Root.transform, false);
                cover.AddToDetailComparison(stand, sites[i]);
                for (int plant = 0; plant < plants; plant++)
                {
                    float z = sites[i] + Range(rng, -0.95f, 0.95f);
                    float x = i % 4 == 0 ? ground.Path(z) - ground.PathHalfWidth(z) - Range(rng, 0.40f, 1.05f) :
                        ground.Channel(z) + Range(rng, 1.88f, 3.45f);
                    MeshFilter source = variants[rng.Next(variants.Length)];
                    Mesh mesh = source.sharedMesh;
                    Bounds bounds = ImportBounds(source);
                    var shrub = new GameObject("Grounded fern");
                    shrub.transform.SetParent(stand.transform, false);
                    float scale = Range(rng, 0.26f, 0.47f) / Mathf.Max(0.001f, bounds.size.y);
                    Quaternion spin = Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f);
                    Vector3 root = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                    shrub.transform.SetLocalPositionAndRotation(new Vector3(x, ground.Height(x, z) - 0.034f, z) - spin * (root * scale), spin);
                    shrub.transform.localScale = Vector3.one * scale;
                    var leaves = new GameObject("Fern fronds");
                    leaves.transform.SetParent(shrub.transform, false);
                    leaves.transform.SetLocalPositionAndRotation(source.transform.position, source.transform.rotation);
                    leaves.transform.localScale = source.transform.lossyScale;
                    leaves.AddComponent<MeshFilter>().sharedMesh = mesh;
                    leaves.AddComponent<MeshRenderer>().sharedMaterial = leaf;
                    count++;
                }
            }
            return count;
        }

        private static Bounds ImportBounds(MeshFilter source)
        {
            Bounds local = source.sharedMesh.bounds;
            var bounds = new Bounds(source.transform.TransformPoint(local.center), Vector3.zero);
            foreach (float x in new[] { local.min.x, local.max.x })
            foreach (float y in new[] { local.min.y, local.max.y })
            foreach (float z in new[] { local.min.z, local.max.z })
                bounds.Encapsulate(source.transform.TransformPoint(new Vector3(x, y, z)));
            return bounds;
        }

        private static void MatchDepositMaterials(RegionDryCreekCover cover)
        {
            Texture2D bark = LoadTexture(Tree + "_diff_1k.jpg");
            Texture2D barkNormal = LoadTexture(Tree + "_nor_gl_1k.jpg");
            var woods = cover.Root.transform.Find("Bank deadwood");
            foreach (Material material in woods.GetComponentsInChildren<MeshRenderer>(true)
                .SelectMany(renderer => renderer.sharedMaterials).Distinct())
            {
                if (!material.name.Contains("bark")) continue;
                material.SetTexture("_BaseMap", bark);
                material.SetTexture("_NormalMap", barkNormal);
                material.SetTextureScale("_BaseMap", new Vector2(0.69f, 0.64f));
                material.SetColor("_BaseColor", new Color(0.91f, 0.90f, 0.86f));
                material.SetFloat("_Roughness", 0.94f);
                material.SetFloat("_UseRoughnessMap", 0f);
            }

            var gravels = cover.Root.transform.Find("Sorted cobble deposits");
            foreach (Material material in gravels.GetComponentsInChildren<MeshRenderer>(true)
                .SelectMany(renderer => renderer.sharedMaterials).Distinct())
            {
                Color sand = material.GetColor("_BaseColor");
                material.SetColor("_BaseColor", sand * new Color(0.83f, 0.91f, 1.04f, 1f));
            }
        }

        private static Material LitMaterial(string color, string normal, Color tint)
        {
            var material = new Material(Require(Shader.Find("Universal Render Pipeline/Lit"), "URP Lit")) { enableInstancing = true };
            material.SetColor("_BaseColor", tint);
            material.SetTexture("_BaseMap", LoadTexture(color));
            material.SetFloat("_Smoothness", 0.15f);
            if (normal != null)
            {
                material.SetTexture("_BumpMap", LoadTexture(normal));
                material.EnableKeyword("_NORMALMAP");
            }
            return material;
        }

        private static Texture2D LoadTexture(string path) => Require(AssetDatabase.LoadAssetAtPath<Texture2D>(path), path);

        private static void SetSun(Stage scene, int altitude) => scene.Sun.transform.rotation = Quaternion.Euler(altitude, 42f, 0f);

        private static int Argument(string flag, int fallback) => int.Parse(RegionMapMenu.Argument(flag,
            fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

        private static T Require<T>(T asset, string description) where T : Object => asset ? asset :
            throw new InvalidOperationException("Dry Creek requires " + description + ".");

        private static float Range(System.Random rng, float min, float max) => Mathf.Lerp(min, max, (float)rng.NextDouble());
    }
}
