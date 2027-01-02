using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// Environment packages are folders under <see cref="Root"/> that hold a layout.json. The menu finds them; there is no
    /// per-package code. A package opens from the Package Browser, or by selecting its folder (or any file in it) and choosing
    /// Open Selected Package. layout.json also declares non-uniform part scale (scaleXYZ), DBuffer decals (decals) and the
    /// grassland package's meadow (grassScatter), and can adjust the preview's far clip and atmosphere.
    /// </summary>
    public static partial class RegionEnvironmentPackageMenu
    {
        private const string Root = "Assets/Art/EnvironmentPackages/";
        private const string Menu = "Vastcore/Region Map/Environment Packages/";
        private const string OpenSelectedMenu = Menu + "Open Selected Package";
        private const string AssetsMenu = "Assets/Vastcore/Open Environment Package";
        private const string PreviewMenu = Menu + "Preview/";
        private const string Terrain = "terrain";
        private const string Decals = "decals";
        private const string Grass = "grass";
        private const string Ecology = "ecology";
        private const string PreviewRoot = "Environment Package Preview";
        private const float MaxScaleRatio = 1.35f;
        private const float DefaultFarClip = 210f;
        private const float PreviewSunAltitude = 38f;
        private static readonly string[] Roles = { Terrain, "water", "context", "cover", "cluster", "landmark" };
        private static readonly int[] Altitudes = { 60, 38, 20, 10 };

        [Serializable]
        private sealed class Layout
        {
            public string label = "";
            public string reference = "";
            public View[] views = Array.Empty<View>();
            public Part[] parts = Array.Empty<Part>();
            public Vector3[] WalkPoints => walk.Select(point => Point(point.values)).ToArray();
            public RoutePoint[] walk = Array.Empty<RoutePoint>();
            public bool authoredWalk;
            public bool freeWalk;
            public bool saveFixtures;
            /// <summary>Preview camera far clip (m). 0: 210 m.</summary>
            public float farClip = 0f;
            public PackageAtmosphere atmosphere;
            public Downlight[] downlights = Array.Empty<Downlight>();
            public LocalReflectionProbe[] reflectionProbes = Array.Empty<LocalReflectionProbe>();
            public RegionPackageDecalSettings[] decals = Array.Empty<RegionPackageDecalSettings>();
            public RegionPackageGrassSettings[] grassScatter = Array.Empty<RegionPackageGrassSettings>();
            /// <summary>
            /// The ground and biome ecology layers made from the region generator (seed and map point), with the same functions
            /// as the game's chunks. With it the package needs no terrain part; leave mapX/mapY out to not use it.
            /// </summary>
            public RegionPackageEcologySettings ecology;
            public bool UsesEcology => ecology != null && ecology.Active;
        }

        [Serializable]
        private sealed class Downlight
        {
            public string name = "Downlight";
            public float[] at = Array.Empty<float>();
            public float kelvin = 3500f, intensity = 3f, range = 4f, angle = 96f;
        }

        [Serializable]
        private sealed class LocalReflectionProbe
        {
            public string name = "Reflection probe";
            public string cubemap = "";
            public float[] at = Array.Empty<float>(), center = Array.Empty<float>(), size = Array.Empty<float>();
        }

        /// <summary>
        /// Optional changes to the preview atmosphere (ClearAfternoon design values with a cloud layer and gentle cloud shadow).
        /// Leave a value out to keep the design value. Colours are linear RGB.
        /// </summary>
        [Serializable]
        private sealed class PackageAtmosphere
        {
            public float sunIntensity = float.NaN, ambientIntensity = float.NaN, bloomIntensity = float.NaN, vignetteIntensity = float.NaN;
            public float fogDensity = float.NaN, fogFalloffMeters = float.NaN, contrast = float.NaN, saturation = float.NaN;
            public float[] zenith = Array.Empty<float>(), fog = Array.Empty<float>();
            /// <summary>Cloud amount like the 2D map's cloud cover (0 clears the sky), cloud shadow strength 0-1, and the cloud pattern seed.</summary>
            public float cloudCover = float.NaN, cloudShadow = float.NaN;
            public int cloudSeed = 0;
            /// <summary>
            /// Heading (degrees, Unity yaw) the sunlight travels toward, as Quaternion.Euler(altitude, sunAzimuth, 0). Left out: the
            /// preview keeps its -38 (light toward north-north-west, the sun in the south-south-east). Turn it so the faces the
            /// reference photo shows lit face the sun, e.g. a cliff facing -X needs the light heading roughly +X (60 to 120).
            /// </summary>
            public float sunAzimuth = float.NaN;
            /// <summary>Multiplies the zenith and haze colours (RegionAtmosphere.SkyIntensity, 1 by default) to raise a dark upper sky.</summary>
            public float skyIntensity = float.NaN;
            /// <summary>How tightly the pale horizon band hugs the horizon (Region Sky, 1-12, 4.5 by default). Lower spreads it higher.</summary>
            public float horizonSharpness = float.NaN;
            /// <summary>
            /// Low cloud layer base and top above the package ground (m; 1500 and 2600 by default). A lower base and a taller top
            /// turn the thin layer into towering cumulus with sunlit tops over shaded bases.
            /// </summary>
            public float cloudBase = float.NaN, cloudTop = float.NaN;
            /// <summary>Brightness of the sunlit cloud tops and depth of their shaded bases (Region Sky, 1 and 1 by default).</summary>
            public float cloudBrightness = float.NaN, cloudRelief = float.NaN;
        }

        [Serializable]
        private sealed class RoutePoint
        {
            public float[] values = Array.Empty<float>();
        }

        [Serializable]
        private sealed class View
        {
            public string id = "";
            public float[] eye = Array.Empty<float>();
            public float[] look = Array.Empty<float>();
            public float fov = 55f;
        }

        [Serializable]
        private sealed class Part
        {
            public string name = "";
            public string role = "";
            public string asset = "";
            public string lod1 = "";
            public bool collidable;
            public float x = 0f, y = 0f, z = 0f, yaw = 0f, scale = 1f;
            /// <summary>Non-uniform scale [x, y, z]; replaces scale. Largest / smallest is at most 1.35 so scans keep their texel density and normals.</summary>
            public float[] scaleXYZ = Array.Empty<float>();
            public float lod0ScreenHeight = 0.10f;
            public float rockTextureMetres = 0f;
            /// <summary>
            /// Close-range detail normal for single-UV scan rocks and large cliff modules (0: off). The project's shared rock normal is
            /// composed in world space with a period of <see cref="detailNormalMetres"/> and fades out between 0.3x and 1x of <see cref="detailNormalFade"/> metres.
            /// </summary>
            public float detailNormalStrength = 0f;
            public float detailNormalMetres = 0.5f;
            public float detailNormalFade = 16f;
            public MaterialSlot[] materials = Array.Empty<MaterialSlot>();
            public SurfaceLighting[] surfaceLighting = Array.Empty<SurfaceLighting>();
            public string[] probeSlots = Array.Empty<string>();
            public MaterialSlot[] groundLayers;
            public string[] keepGroundSlots = Array.Empty<string>();
            public string[] foliageSlots = Array.Empty<string>();
            public CoastWaterSlot coastWater;
            public RiverWaterSlot riverWater;
            public string source = "";

            public Vector3 Scale => scaleXYZ is { Length: 3 }
                ? new Vector3(scaleXYZ[0], scaleXYZ[1], scaleXYZ[2])
                : Vector3.one * (scale > 0f ? scale : 1f);
        }

        [Serializable]
        private sealed class CoastWaterSlot
        {
            public string shore = "";
            public float extent = 0f;
            public bool pool = false;
        }

        [Serializable]
        private sealed class RiverWaterSlot
        {
            public bool enabled = false;
            public string foam = "";
            public bool clearShallows = true;
            public bool stillWater = false;
            /// <summary>
            /// 0-1: mirror the banks into the surface (RegionWaterBankReflection, a planar reflection at the fitted water plane, in
            /// the preview, the captures and the play walk). 0 keeps the sky-only reflection.
            /// </summary>
            public float reflectionStrength = 0f;

            /// <summary>Material key without the per-renderer reflection, so turning it on keeps the package's material file.</summary>
            public string MaterialKey() => (stillWater ? "stillWater|" : "riverWater|") + JsonUtility.ToJson(new RiverWaterMaterial
                { enabled = enabled, foam = foam, clearShallows = clearShallows });
        }

        [Serializable]
        private sealed class RiverWaterMaterial
        {
            public bool enabled;
            public string foam = "";
            public bool clearShallows;
        }

        [Serializable]
        private sealed class MaterialSlot
        {
            public string slot = "";
            public string color = "", normal = "", roughness = "", tint = "";
            public float smoothness = 0.2f, metallic = 0f, tile = 1f, cutoff = 0f, opacity = 1f, normalStrength = 1f;
            public bool packed = false;
        }

        [Serializable]
        private sealed class SurfaceLighting
        {
            public string slot = "";
            public float emission = 0f, reflection = 1f;
            public bool localLights, cullBackfaces;
        }

        // ---- Package discovery and the common entry points ----

        /// <summary>Every package id (its folder below <see cref="Root"/>), in ordinal order.</summary>
        internal static string[] PackageIds()
        {
            if (!Directory.Exists(Root)) return Array.Empty<string>();
            return Directory.GetFiles(Root, "layout.json", SearchOption.AllDirectories)
                .Select(file => Path.GetDirectoryName(file)?.Replace('\\', '/'))
                .Where(folder => folder != null && folder.Length > Root.Length)
                .Select(folder => folder.Substring(Root.Length))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>The package that holds the selected asset or folder, or null.</summary>
        private static string SelectedPackage()
        {
            string path = Selection.activeObject ? AssetDatabase.GetAssetPath(Selection.activeObject) : "";
            if (string.IsNullOrEmpty(path)) return null;
            string folder = (AssetDatabase.IsValidFolder(path) ? path : Path.GetDirectoryName(path))?.Replace('\\', '/');
            while (folder != null && folder.Length > Root.Length && folder.StartsWith(Root, StringComparison.Ordinal))
            {
                if (File.Exists(folder + "/layout.json")) return folder.Substring(Root.Length);
                folder = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            }
            return null;
        }

        [MenuItem(Menu + "Package Browser", false, 0)]
        public static void ShowBrowser() => EditorWindow.GetWindow<RegionEnvironmentPackageBrowser>("Environment Packages");

        [MenuItem(OpenSelectedMenu, false, 1)]
        [MenuItem(AssetsMenu, false, 1200)]
        public static void OpenSelected()
        {
            string id = SelectedPackage();
            if (id == null)
            {
                Debug.LogWarning("Select an environment package folder (or a file in it) under " + Root + " before opening it.");
                return;
            }
            Open(id);
        }

        [MenuItem(OpenSelectedMenu, true)]
        [MenuItem(AssetsMenu, true)]
        private static bool CanOpenSelected() => !EditorApplication.isPlayingOrWillChangePlaymode && SelectedPackage() != null;

        [MenuItem(Menu + "Rebuild Selected Package Prefab", false, 2)]
        public static void RebuildSelected()
        {
            string id = SelectedPackage();
            if (id == null)
            {
                Debug.LogWarning("Select an environment package folder or its layout.json before rebuilding.");
                return;
            }
            Selection.activeObject = Rebuild(id);
        }

        [MenuItem(Menu + "Rebuild All Package Prefabs", false, 3)]
        public static void RebuildAll()
        {
            foreach (string id in PackageIds())
                Rebuild(id);
            Debug.Log("[Environment Packages] Rebuilt " + PackageIds().Length + " package prefabs from layout.json.");
        }

        // ---- Preview controls for whichever package is open ----

        [MenuItem(PreviewMenu + "Next View", false, 100)]
        public static void NextView()
        {
            string id = OpenPackage();
            if (id == null || !Camera.main) return;
            View[] views = ReadLayout(id).views;
            Camera camera = Camera.main;
            int current = Array.FindIndex(views, v => Vector3.Distance(camera.transform.position, Point(v.eye)) < 0.01f);
            ShowView(camera, views[(current + 1) % views.Length]);
        }

        [MenuItem(PreviewMenu + "Walk", false, 101)]
        public static void WalkView()
        {
            string id = OpenPackage();
            if (id == null || !Camera.main) return;
            ShowView(Camera.main, ReadLayout(id).views.First(v => v.id == "ground"));
        }

        [MenuItem(PreviewMenu + "Sun 60 Degrees", false, 120)]
        private static void Sun60() => SetPreviewSunFromMenu(60);

        [MenuItem(PreviewMenu + "Sun 38 Degrees", false, 121)]
        private static void Sun38() => SetPreviewSunFromMenu(38);

        [MenuItem(PreviewMenu + "Sun 20 Degrees", false, 122)]
        private static void Sun20() => SetPreviewSunFromMenu(20);

        [MenuItem(PreviewMenu + "Sun 10 Degrees", false, 123)]
        private static void Sun10() => SetPreviewSunFromMenu(10);

        [MenuItem(PreviewMenu + "Next View", true)]
        [MenuItem(PreviewMenu + "Walk", true)]
        [MenuItem(PreviewMenu + "Sun 60 Degrees", true)]
        [MenuItem(PreviewMenu + "Sun 38 Degrees", true)]
        [MenuItem(PreviewMenu + "Sun 20 Degrees", true)]
        [MenuItem(PreviewMenu + "Sun 10 Degrees", true)]
        private static bool IsPreviewOpen() => OpenPackage() != null && Camera.main && RenderSettings.sun;

        /// <summary>The package shown in the open preview scene, or null.</summary>
        private static string OpenPackage()
        {
            GameObject sample = GameObject.Find(PreviewRoot);
            if (!sample) return null;
            string prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(sample);
            if (string.IsNullOrEmpty(prefab) || !prefab.StartsWith(Root, StringComparison.Ordinal)) return null;
            string folder = Path.GetDirectoryName(prefab)?.Replace('\\', '/');
            return folder != null && File.Exists(folder + "/layout.json") ? folder.Substring(Root.Length) : null;
        }

        private static void ShowView(Camera camera, View view)
        {
            if (camera.TryGetComponent(out RegionParkWalk walk)) walk.enabled = view.id == "ground";
            SetView(camera, view);
            SceneView.lastActiveSceneView?.AlignViewToObject(camera.transform);
        }

        private static void SetPreviewSunFromMenu(int altitude)
        {
            if (!IsPreviewOpen()) return;
            SetPreviewSun(RenderSettings.sun, altitude, SunAzimuth(ReadLayout(OpenPackage())));
            SceneView.RepaintAll();
            EditorApplication.QueuePlayerLoopUpdate();
        }

        private const float DefaultSunAzimuth = -38f;

        /// <summary>The layout's declared sun heading, or the preview's -38.</summary>
        private static float SunAzimuth(Layout layout)
        {
            float azimuth = layout?.atmosphere?.sunAzimuth ?? float.NaN;
            return float.IsNaN(azimuth) ? DefaultSunAzimuth : azimuth;
        }

        private static void SetPreviewSun(Light sun, float altitude, float azimuth) =>
            sun.transform.rotation = Quaternion.Euler(altitude, azimuth, 0f);

        // ---- layout.json ----

        private static Layout ReadLayout(string id)
        {
            string path = Root + id + "/layout.json";
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if (!asset) throw new FileNotFoundException("Missing environment layout", path);
            var layout = JsonUtility.FromJson<Layout>(asset.text);
            if (layout == null || string.IsNullOrWhiteSpace(layout.label) || string.IsNullOrWhiteSpace(layout.reference) ||
                layout.views == null || !layout.views.Any(v => v.id == "ground") || !layout.views.Any(v => v.id == "overview") ||
                layout.views.Any(v => string.IsNullOrWhiteSpace(v.id) || v.eye is not { Length: 3 } || v.look is not { Length: 3 }) ||
                layout.views.Select(v => v.id).Distinct(StringComparer.Ordinal).Count() != layout.views.Length ||
                layout.walk == null || layout.walk.Length < 2 ||
                layout.walk.Any(point => point?.values is not { Length: 3 } ||
                    point.values.Any(value => float.IsNaN(value) || float.IsInfinity(value))) ||
                layout.parts == null || !layout.UsesEcology && !layout.parts.Any(p => p.role == Terrain))
                throw new InvalidDataException(
                    "Layout needs a label, reference, unique views including ground and overview, a walk and terrain (a part or ecology): " + path);
            foreach (Part part in layout.parts)
            {
                if (string.IsNullOrWhiteSpace(part.name) || string.IsNullOrWhiteSpace(part.asset) ||
                    string.IsNullOrWhiteSpace(part.source) || !Roles.Contains(part.role))
                    throw new InvalidDataException("Invalid part (name, role, asset or source): " + part.name + " in " + path);
                if (part.riverWater != null && !(part.riverWater.reflectionStrength >= 0f && part.riverWater.reflectionStrength <= 1f))
                    throw new InvalidDataException("riverWater reflectionStrength is within 0-1: " + part.name + " in " + path);
                if (part.scaleXYZ is { Length: > 0 })
                {
                    if (part.scaleXYZ.Length != 3 || part.scaleXYZ.Any(s => !(s > 0f)))
                        throw new InvalidDataException("scaleXYZ is three positive numbers: " + part.name + " in " + path);
                    float ratio = part.scaleXYZ.Max() / part.scaleXYZ.Min();
                    if (ratio > MaxScaleRatio)
                        throw new InvalidDataException(FormattableString.Invariant(
                            $"scaleXYZ of {part.name} stretches {ratio:F2}x (at most {MaxScaleRatio:F2}x; assemble more modules instead) in {path}"));
                }
            }
            if (layout.farClip != 0f && (layout.farClip < 50f || layout.farClip > 5000f))
                throw new InvalidDataException("farClip is 0 (210 m) or 50-5000 m in " + path);
            var decals = layout.decals ?? Array.Empty<RegionPackageDecalSettings>();
            var grass = layout.grassScatter ?? Array.Empty<RegionPackageGrassSettings>();
            try
            {
                foreach (RegionPackageDecalSettings decal in decals) decal.Validate(path);
                foreach (RegionPackageGrassSettings entry in grass) entry.Validate(path);
                layout.ecology?.Validate(path);
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException(error.Message, error);
            }
            if (decals.Select(d => d.name).Distinct(StringComparer.Ordinal).Count() != decals.Length ||
                grass.Select(g => g.name).Distinct(StringComparer.Ordinal).Count() != grass.Length)
                throw new InvalidDataException("decals and grassScatter need unique names in " + path);
            PackageAtmosphere air = layout.atmosphere;
            if (air != null && (air.zenith is { Length: > 0 and not 3 } || air.fog is { Length: > 0 and not 3 }))
                throw new InvalidDataException("atmosphere zenith and fog are linear [r, g, b] in " + path);
            if (air != null)
            {
                if (!float.IsNaN(air.sunAzimuth) && !(Mathf.Abs(air.sunAzimuth) <= 360f))
                    throw new InvalidDataException("atmosphere sunAzimuth is degrees within -360 to 360 in " + path);
                if (!float.IsNaN(air.skyIntensity) && !(air.skyIntensity > 0f && air.skyIntensity <= 4f))
                    throw new InvalidDataException("atmosphere skyIntensity is within 0-4 in " + path);
                if (!float.IsNaN(air.horizonSharpness) && !(air.horizonSharpness >= 1f && air.horizonSharpness <= 12f))
                    throw new InvalidDataException("atmosphere horizonSharpness is within 1-12 in " + path);
                float cloudBase = float.IsNaN(air.cloudBase) ? 1500f : air.cloudBase;
                float cloudTop = float.IsNaN(air.cloudTop) ? 2600f : air.cloudTop;
                if (!(cloudBase >= 200f) || !(cloudTop >= cloudBase + 200f) || cloudTop > 12000f)
                    throw new InvalidDataException("atmosphere cloudBase is at least 200 m and cloudTop 200 m above it, at most 12000 m, in " + path);
                if (!float.IsNaN(air.cloudBrightness) && !(air.cloudBrightness > 0f && air.cloudBrightness <= 3f) ||
                    !float.IsNaN(air.cloudRelief) && !(air.cloudRelief >= 0f && air.cloudRelief <= 3f))
                    throw new InvalidDataException("atmosphere cloudBrightness is within 0-3 and cloudRelief 0-3 in " + path);
            }
            return layout;
        }

        // ---- Prefab ----

        private static GameObject Rebuild(string id)
        {
            Layout layout = ReadLayout(id);
            string folder = Root + id;
            if (!AssetDatabase.IsValidFolder(folder + "/Materials"))
                AssetDatabase.CreateFolder(folder, "Materials");
            var materials = new Dictionary<string, Material>(StringComparer.Ordinal);
            var terrainSlots = new List<RegionPackageGrassScatter.SlotNames>();
            Scene work = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject(layout.label);
                SceneManager.MoveGameObjectToScene(root, work);
                foreach (string role in Roles)
                {
                    Part[] parts = layout.parts.Where(p => p.role == role).ToArray();
                    if (parts.Length == 0) continue;
                    var group = new GameObject(role);
                    group.transform.SetParent(root.transform, false);
                    foreach (Part part in parts)
                        AddPart(group.transform, part, folder, materials, terrainSlots);
                }
                if (layout.downlights is { Length: > 0 })
                {
                    var group = new GameObject("Downlights");
                    group.transform.SetParent(root.transform, false);
                    foreach (Downlight settings in layout.downlights)
                    {
                        if (settings.at is not { Length: 3 } || settings.intensity <= 0f || settings.range <= 0f
                            || settings.angle <= 0f || settings.angle >= 180f || settings.kelvin < 1000f || settings.kelvin > 20000f)
                            throw new InvalidDataException("Invalid downlight " + settings.name + " in " + id);
                        var node = new GameObject(settings.name);
                        node.transform.SetParent(group.transform, false);
                        node.transform.SetLocalPositionAndRotation(Point(settings.at), Quaternion.Euler(90f, 0f, 0f));
                        var light = node.AddComponent<Light>();
                        light.type = LightType.Spot;
                        light.color = Mathf.CorrelatedColorTemperatureToRGB(settings.kelvin);
                        light.intensity = settings.intensity;
                        light.range = settings.range;
                        light.spotAngle = settings.angle;
                        light.innerSpotAngle = settings.angle * 0.65f;
                        light.shadows = LightShadows.None;
                    }
                }
                if (layout.decals is { Length: > 0 })
                {
                    var group = new GameObject(Decals);
                    group.transform.SetParent(root.transform, false);
                    foreach (RegionPackageDecalSettings decal in layout.decals)
                    {
                        var node = new GameObject(decal.name);
                        node.transform.SetParent(group.transform, false);
                        node.transform.SetLocalPositionAndRotation(decal.Position, decal.Rotation);
                        RegionPackageDecal.Place(node, DecalMaterial(folder, decal, materials), decal);
                    }
                }
                foreach (LocalReflectionProbe settings in layout.reflectionProbes ?? Array.Empty<LocalReflectionProbe>())
                {
                    if (settings.at is not { Length: 3 } || settings.center is not { Length: 3 } ||
                        settings.size is not { Length: 3 } || settings.size.Any(extent => !(extent > 0f)))
                        throw new InvalidDataException("Invalid reflection probe " + settings.name + " in " + id);
                    var cubemap = AssetDatabase.LoadAssetAtPath<Cubemap>(AssetPath(folder, settings.cubemap));
                    if (!cubemap) throw new FileNotFoundException("Missing cubemap for reflection probe " + settings.name,
                        AssetPath(folder, settings.cubemap));
                    var node = new GameObject(settings.name);
                    node.transform.SetParent(root.transform, false);
                    node.transform.localPosition = Point(settings.at);
                    var probe = node.AddComponent<ReflectionProbe>();
                    probe.center = Point(settings.center);
                    probe.size = Point(settings.size);
                    probe.mode = ReflectionProbeMode.Custom;
                    probe.customBakedTexture = cubemap;
                    probe.boxProjection = true;
                    probe.blendDistance = 1f;
                }
                if (layout.grassScatter is { Length: > 0 })
                {
                    var group = new GameObject(Grass);
                    group.transform.SetParent(root.transform, false);
                    Vector3[] stands = layout.WalkPoints.Concat(layout.views.Where(v => v.id != "overview").Select(v => Point(v.eye))).ToArray();
                    group.AddComponent<RegionPackageGrassScatter>().Configure(root.transform.Find(Terrain), stands, layout.WalkPoints,
                        layout.grassScatter, terrainSlots.ToArray());
                }
                if (layout.UsesEcology)
                {
                    // The ground goes in terrain (exposure and clay captures read it), the drawn layers in ecology (a detail role,
                    // switched off for the without-props captures).
                    Transform terrain = root.transform.Find(Terrain);
                    if (!terrain)
                    {
                        terrain = new GameObject(Terrain).transform;
                        terrain.SetParent(root.transform, false);
                    }
                    var layers = new GameObject(Ecology);
                    layers.transform.SetParent(root.transform, false);
                    terrain.gameObject.AddComponent<RegionPackageEcology>().Configure(layout.ecology, layers.transform);
                }
                string path = PrefabPath(id);
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                if (!prefab) throw new InvalidOperationException("Could not save environment prefab " + path);
                AssetDatabase.SaveAssets();
                return prefab;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(work);
            }
        }

        private static void AddPart(Transform parent, Part part, string folder, Dictionary<string, Material> materials,
            List<RegionPackageGrassScatter.SlotNames> terrainSlots)
        {
            var instance = new GameObject(part.name);
            instance.transform.SetParent(parent, false);
            instance.transform.SetLocalPositionAndRotation(new Vector3(part.x, part.y, part.z), Quaternion.Euler(0f, part.yaw, 0f));
            instance.transform.localScale = part.Scale;
            Material ground = part.groundLayers is { Length: > 0 }
                ? PackageGroundMaterial(folder, part.groundLayers, materials)
                : null;
            // JsonUtility fills absent water slots with empty instances, so only explicitly configured water slots count.
            Material water = null;
            if (part.role == "water")
            {
                if (!string.IsNullOrEmpty(part.coastWater?.shore))
                    water = PackageCoastWater(folder, part.coastWater);
                else if (part.riverWater is { enabled: true })
                    water = PackageRiverWater(folder, part.riverWater, materials);
            }
            GameObject near = AddModel(part.asset);
            if (!string.IsNullOrEmpty(part.lod1))
            {
                GameObject far = AddModel(part.lod1);
                var group = instance.AddComponent<LODGroup>();
                group.SetLODs(new[]
                {
                    new LOD(part.lod0ScreenHeight > 0f ? part.lod0ScreenHeight : 0.10f,
                        near.GetComponentsInChildren<Renderer>()),
                    new LOD(0.012f, far.GetComponentsInChildren<Renderer>())
                });
                group.RecalculateBounds();
            }
            // After the models are in place: the reflection fits its mirror plane to the water meshes.
            if (water && string.IsNullOrEmpty(part.coastWater?.shore) && part.riverWater is { enabled: true, reflectionStrength: > 0f })
                instance.AddComponent<RegionWaterBankReflection>().Configure(part.riverWater.reflectionStrength);
            if (part.role == Terrain || part.collidable)
            {
                foreach (MeshFilter filter in near.GetComponentsInChildren<MeshFilter>())
                {
                    if (filter.sharedMesh && !filter.TryGetComponent(out MeshCollider _))
                        filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
                }
            }

            GameObject AddModel(string file)
            {
                string path = AssetPath(folder, file);
                var template = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!template) throw new FileNotFoundException("Missing part " + part.name, path);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(template, instance.transform);
                foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] slots = renderer.sharedMaterials;
                    // grassScatter picks its ground by these names (e.g. TurfVerge) after the ground material replaces them.
                    if (part.role == Terrain)
                        terrainSlots.Add(new RegionPackageGrassScatter.SlotNames
                            { renderer = renderer, names = slots.Select(m => m ? m.name : "").ToArray() });
                    for (int i = 0; i < slots.Length; i++)
                    {
                        string name = slots[i] ? slots[i].name : "";
                        if (water)
                        {
                            slots[i] = water;
                            continue;
                        }
                        if (ground && !(part.keepGroundSlots?.Contains(name, StringComparer.OrdinalIgnoreCase) ?? false))
                        {
                            slots[i] = ground;
                            continue;
                        }
                        MaterialSlot slot = part.materials?.FirstOrDefault(s => s.slot.Equals(name, StringComparison.OrdinalIgnoreCase))
                            ?? part.materials?.FirstOrDefault(s => s.slot == "*");
                        if (slot != null)
                        {
                            bool foliage = part.foliageSlots?.Contains(name, StringComparer.OrdinalIgnoreCase) ?? false;
                            slots[i] = PackageMaterial(folder, slot, materials, foliage, part.rockTextureMetres,
                                new Vector3(part.detailNormalStrength, Mathf.Max(0.05f, part.detailNormalMetres), Mathf.Max(1f, part.detailNormalFade)),
                                part.surfaceLighting?.FirstOrDefault(lighting => string.Equals(lighting.slot, name,
                                    StringComparison.OrdinalIgnoreCase)),
                                part.probeSlots?.Contains(name, StringComparer.OrdinalIgnoreCase) ?? false);
                        }
                        else if (path.StartsWith(RegionPropAssets.ModelsRoot + "/", StringComparison.Ordinal))
                            slots[i] = PackageMaterial(folder, SharedSurface(name), materials);
                    }
                    renderer.sharedMaterials = slots;
                    if (part.role == "water") renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
                return model;
            }
        }

        private static MaterialSlot SharedSurface(string name)
        {
            RegionPropSurface surface = RegionPropAssets.SurfaceFor(name);
            Color color = string.IsNullOrEmpty(surface.ColorPath) ? surface.Linear.gamma : (surface.Match * surface.Value).gamma;
            return new MaterialSlot
            {
                slot = surface.Key, color = surface.ColorPath, normal = surface.NormalPath,
                roughness = surface.RoughnessPath, tint = "#" + ColorUtility.ToHtmlStringRGB(color),
                smoothness = 1f - surface.Roughness, metallic = surface.Metallic, packed = surface.PackedSurface
            };
        }

        // ---- Materials (generated next to the package; rebuilt from the layout every time) ----

        private static Material SavedOrNew(string path, Shader shader, string name, out bool created)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            created = !material;
            if (created) material = new Material(shader) { name = name, enableInstancing = true };
            else if (material.shader != shader) material.shader = shader;
            return material;
        }

        private static void Save(Material material, string path, bool created)
        {
            if (created) AssetDatabase.CreateAsset(material, path);
            else EditorUtility.SetDirty(material);
        }

        private static string Hash(string key) => Hash128.Compute(key).ToString().Substring(0, 10);

        private static Material PackageCoastWater(string folder, CoastWaterSlot slot)
        {
            string shorePath = AssetPath(folder, slot.shore);
            var shore = AssetDatabase.LoadAssetAtPath<Texture2D>(shorePath);
            var shader = Resources.Load<Shader>("RegionMap3D/RegionCoastWater");
            if (!shore || !shader || !(slot.extent > 0f))
                throw new InvalidDataException("Coastal water requires a shore texture and a positive extent: " + shorePath);

            string key = Hash(JsonUtility.ToJson(slot));
            string path = folder + "/Materials/CoastWater-" + key + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material) return material;

            material = new Material(shader) { name = "Coast Water" };
            material.SetTexture("_Shore", shore);
            material.SetFloat("_Extent", slot.extent);
            material.SetFloat("_CoveMode", slot.pool ? 2f : 1f);
            material.SetFloat("_CoveReflectionStrength", slot.pool ? 0.45f : 0.15f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static Material PackageRiverWater(string folder, RiverWaterSlot slot, Dictionary<string, Material> materials)
        {
            string key = slot.MaterialKey();
            if (materials.TryGetValue(key, out Material cached)) return cached;
            var shader = Resources.Load<Shader>("RegionMap3D/RegionAlpineWater");
            if (!shader) throw new InvalidOperationException("Alpine river water shader is missing.");
            Texture2D foam = null;
            if (!string.IsNullOrEmpty(slot.foam))
            {
                string foamPath = AssetPath(folder, slot.foam);
                foam = AssetDatabase.LoadAssetAtPath<Texture2D>(foamPath);
                if (!foam) throw new FileNotFoundException("Missing river foam texture", foamPath);
            }
            string path = folder + "/Materials/RiverWater-" + Hash(key) + ".mat";
            Material material = SavedOrNew(path, shader, "River Water", out bool created);
            material.SetTexture("_RiffleFoam", foam);
            material.SetFloat("_VignetteWater", slot.clearShallows ? 1f : 0f);
            material.SetFloat("_StillWater", slot.stillWater ? 1f : 0f);
            material.SetFloat("_BankReflectionStrength", 0f);
            material.SetFloat("_FixedTime", -1f);
            Save(material, path, created);
            materials.Add(key, material);
            return material;
        }

        // Companion data maps found next to a colour photo: ambientCG (X_Color -> X_Displacement, X_Roughness,
        // X_AmbientOcclusion) and Poly Haven (x_diff_1k -> x_disp_1k, x_rough_1k, x_ao_1k).
        private enum DataMap { Height, Roughness, Occlusion }

        private static readonly (string Colour, string Height, string Roughness, string Occlusion)[] MapNaming =
        {
            ("_Color", "_Displacement", "_Roughness", "_AmbientOcclusion"),
            ("_diff_", "_disp_", "_rough_", "_ao_"),
        };

        private static readonly string[] DataExtensions = { ".png", ".jpg", ".jpeg", ".exr", ".tif", ".tga" };

        private static Texture2D Companion(string colourPath, DataMap kind)
        {
            string folder = Path.GetDirectoryName(colourPath)?.Replace('\\', '/');
            string file = Path.GetFileNameWithoutExtension(colourPath);
            string extension = Path.GetExtension(colourPath);
            foreach (var naming in MapNaming)
            {
                int at = file.LastIndexOf(naming.Colour, StringComparison.Ordinal);
                if (at < 0) continue;
                string swap = kind switch
                {
                    DataMap.Height => naming.Height,
                    DataMap.Roughness => naming.Roughness,
                    _ => naming.Occlusion,
                };
                string stem = file.Substring(0, at) + swap + file.Substring(at + naming.Colour.Length);
                foreach (string candidate in new[] { extension }.Concat(DataExtensions).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/" + stem + candidate);
                    if (texture) return texture;
                }
            }
            return null;
        }

        private static float StoredAsSrgb(Texture texture)
        {
            if (!texture) return 0f;
            return AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) is TextureImporter { sRGBTexture: true } ? 1f : 0f;
        }

        private static Material PackageGroundMaterial(string folder, MaterialSlot[] layers, Dictionary<string, Material> materials)
        {
            if (layers.Length != 3)
                throw new InvalidDataException("Terrain paint requires three layers in vertex RGB order.");
            string key = string.Join("|", layers.Select(layer => JsonUtility.ToJson(layer)));
            if (materials.TryGetValue(key, out Material cached)) return cached;
            string path = folder + "/Materials/Ground-" + Hash(key) + ".mat";
            var shader = Shader.Find("Vastcore/EnvironmentPackageGround");
            if (!shader) throw new InvalidOperationException("Environment ground shader is missing.");
            Material material = SavedOrNew(path, shader, "Ground", out bool created);
            bool anyMaps = false;
            for (int i = 0; i < layers.Length; i++)
            {
                MaterialSlot layer = layers[i];
                string colourPath = AssetPath(folder, layer.color);
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(colourPath);
                var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetPath(folder, layer.normal));
                if (!texture || !normal || !ColorUtility.TryParseHtmlString(layer.tint, out Color tint))
                    throw new InvalidDataException("Invalid terrain colour, normal or tint: " + layer.slot);
                material.SetTexture("_Colour" + i, texture);
                material.SetTexture("_Normal" + i, normal);
                material.SetColor("_Tint" + i, tint);
                var importer = AssetImporter.GetAtPath(colourPath) as TextureImporter;
                float decodeColour = importer != null && !importer.sRGBTexture ? 1f : 0f;
                material.SetVector("_Layer" + i, new Vector4(layer.tile, layer.normalStrength, layer.smoothness, decodeColour));

                // The photo's own relief, roughness and AO drive the three-layer height blend when they sit next to it.
                Texture2D height = Companion(colourPath, DataMap.Height);
                Texture2D roughness = string.IsNullOrEmpty(layer.roughness)
                    ? Companion(colourPath, DataMap.Roughness)
                    : AssetDatabase.LoadAssetAtPath<Texture2D>(AssetPath(folder, layer.roughness));
                if (!string.IsNullOrEmpty(layer.roughness) && !roughness)
                    throw new FileNotFoundException("Missing terrain roughness for " + layer.slot, AssetPath(folder, layer.roughness));
                Texture2D occlusion = Companion(colourPath, DataMap.Occlusion);
                material.SetTexture("_Height" + i, height);
                material.SetTexture("_Rough" + i, roughness);
                material.SetTexture("_Occlusion" + i, occlusion);
                material.SetVector("_LayerMaps" + i, new Vector4(height ? 1f : 0f, roughness ? 1f : 0f, occlusion ? 1f : 0f, 0f));
                material.SetVector("_LayerSrgb" + i, new Vector4(StoredAsSrgb(height), StoredAsSrgb(roughness), StoredAsSrgb(occlusion), 0f));
                anyMaps |= height || roughness || occlusion;
            }
            if (anyMaps) material.EnableKeyword("_GROUND_LAYER_MAPS");
            else material.DisableKeyword("_GROUND_LAYER_MAPS");
            Save(material, path, created);
            materials.Add(key, material);
            return material;
        }

        private static Material DecalMaterial(string folder, RegionPackageDecalSettings decal, Dictionary<string, Material> materials)
        {
            string key = "decal|" + decal.baseMap + "|" + decal.normalMap + "|" + decal.normalBlend.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            if (materials.TryGetValue(key, out Material cached)) return cached;
            var shader = Shader.Find(RegionPackageDecal.ShaderName);
            if (!shader) throw new InvalidOperationException("The URP decal shader is missing: " + RegionPackageDecal.ShaderName);
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetPath(folder, decal.baseMap));
            if (!baseMap) throw new FileNotFoundException("Missing decal colour for " + decal.name, AssetPath(folder, decal.baseMap));
            Texture2D normalMap = null;
            if (!string.IsNullOrEmpty(decal.normalMap))
            {
                normalMap = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetPath(folder, decal.normalMap));
                if (!normalMap) throw new FileNotFoundException("Missing decal normal for " + decal.name, AssetPath(folder, decal.normalMap));
            }
            string name = "Decal_" + Path.GetFileNameWithoutExtension(decal.baseMap);
            string path = folder + "/Materials/" + name + "-" + Hash(key) + ".mat";
            Material material = SavedOrNew(path, shader, name, out bool created);
            RegionPackageDecal.Configure(material, baseMap, normalMap, decal.normalBlend);
            Save(material, path, created);
            materials.Add(key, material);
            return material;
        }

        /// <summary>The project's shared cracked-rock normal (GL, 1K, tiling), reused as the close-range detail layer.</summary>
        private const string SharedDetailNormal = "Assets/Resources/RegionMap3D/Surfaces/Cliff/rock_boulder_cracked_nor_gl_1k.jpg";

        private static Material PackageMaterial(string folder, MaterialSlot slot, Dictionary<string, Material> materials,
            bool foliage = false, float rockTextureMetres = 0f, Vector3 detailNormal = default,
            SurfaceLighting lighting = null, bool localReflection = false)
        {
            string key = JsonUtility.ToJson(slot);
            if (foliage) key += ":foliage";
            if (rockTextureMetres > 0f) key += FormattableString.Invariant($":rock:{rockTextureMetres:R}");
            // The detail normal composes in world space on UV-mapped surfaces; rock projection already does its own. Off adds nothing to the key,
            // so existing packages keep their material files.
            bool detail = !foliage && detailNormal.x > 0f && rockTextureMetres <= 0f;
            if (detail) key += FormattableString.Invariant($":detail:{detailNormal.x:R}:{detailNormal.y:R}:{detailNormal.z:R}");
            if (lighting != null && !foliage) key += ":lighting:" + JsonUtility.ToJson(lighting);
            if (localReflection) key += ":reflection-probe";
            if (materials.TryGetValue(key, out Material existing)) return existing;
            string name = new string(slot.slot.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray()).Trim('_');
            if (name.Length == 0) name = "Surface";
            string path = folder + "/Materials/" + name + "-" + Hash(key) + ".mat";

            bool transparent = slot.opacity > 0f && slot.opacity < 1f;
            bool cutout = slot.cutoff > 0f;
            // Cut-out and see-through surfaces stay on RegionProp too, so every surface gets the shared haze, sky light,
            // coloured AO, cloud shadow and DBuffer decals (plain URP/Lit misses all of them).
            Shader shader = Shader.Find(foliage ? "Vastcore/RegionPlants" : "Vastcore/RegionProp");
            if (!shader) throw new InvalidOperationException("Environment package material shader is missing.");
            Material material = SavedOrNew(path, shader, name, out bool created);
            material.shaderKeywords = Array.Empty<string>();
            material.renderQueue = -1;
            material.SetOverrideTag("RenderType", "");
            material.SetShaderPassEnabled("ShadowCaster", true);
            Color tint = Color.white;
            if (!string.IsNullOrEmpty(slot.tint) && !ColorUtility.TryParseHtmlString(slot.tint, out tint))
                throw new InvalidDataException("Invalid material tint " + slot.tint + " on " + name);
            tint.a = transparent ? slot.opacity : 1f;
            material.SetColor("_BaseColor", tint);
            float tile = slot.tile > 0f ? slot.tile : 1f;
            float normalStrength = slot.normalStrength > 0f ? slot.normalStrength : 1f;
            Bind("_BaseMap", slot.color);
            if (foliage)
            {
                material.SetFloat("_Cutoff", slot.cutoff);
                material.EnableKeyword("_ALPHATEST_ON");
            }
            else
            {
                if (localReflection) material.EnableKeyword("_REGION_LOCAL_REFLECTIONS");
                if (lighting != null)
                {
                    material.SetFloat("_EmissionStrength", lighting.emission);
                    material.SetFloat("_ReflectionStrength", lighting.reflection);
                    if (lighting.localLights) material.EnableKeyword("_REGION_LOCAL_LIGHTS");
                }
                material.SetFloat("_Metallic", slot.metallic);
                material.SetFloat("_Roughness", 1f - slot.smoothness);
                material.SetFloat("_NormalStrength", normalStrength);
                material.SetVector("_PropPhoto", rockTextureMetres > 0f ? new Vector4(rockTextureMetres, 0f, 0f, 0f) : Vector4.zero);
                Bind("_NormalMap", slot.normal);
                Bind("_RoughnessMap", slot.roughness);
                material.SetVector("_DetailNormal", detail
                    ? new Vector4(detailNormal.x, detailNormal.y, detailNormal.z * 0.3f, detailNormal.z)
                    : new Vector4(0f, 0.5f, 5f, 16f));
                Bind("_DetailNormalMap", detail ? SharedDetailNormal : "");
                material.SetFloat("_UseRoughnessMap", string.IsNullOrEmpty(slot.roughness) ? 0f : 1f);
                material.SetFloat("_PackedSurface", !string.IsNullOrEmpty(slot.roughness) && slot.packed ? 1f : 0f);
                bool twoSided = cutout || transparent;
                // The shadow and depth passes (borrowed from URP/Lit) read the alpha through _BaseMap's tiling, so cut-outs
                // tile there; solid surfaces keep the shader's own UV scale.
                material.SetTextureScale("_BaseMap", Vector2.one * (twoSided ? tile : 1f));
                material.SetFloat("_UvScale", twoSided ? 1f : tile);
                // A closed glass pane uses a single visible face while retaining its full collider.
                bool cullBackfaces = transparent && lighting?.cullBackfaces == true;
                material.SetFloat("_Cull", (float)(twoSided && !cullBackfaces ? CullMode.Off : CullMode.Back));
                material.SetFloat("_SrcBlend", (float)BlendMode.One);
                material.SetFloat("_DstBlend", (float)BlendMode.Zero);
                material.SetFloat("_ZWrite", 1f);
                if (cutout)
                {
                    material.SetFloat("_Cutoff", slot.cutoff);
                    material.EnableKeyword("_ALPHATEST_ON");
                    material.SetOverrideTag("RenderType", "TransparentCutout");
                    material.renderQueue = (int)RenderQueue.AlphaTest;
                }
                if (transparent)
                {
                    // RegionProp writes premultiplied colour, so reflections stay on glass and still water.
                    material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    material.SetFloat("_ZWrite", 0f);
                    material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    material.SetOverrideTag("RenderType", "Transparent");
                    material.SetShaderPassEnabled("ShadowCaster", false);
                    material.renderQueue = (int)RenderQueue.Transparent;
                }
            }
            Save(material, path, created);
            materials.Add(key, material);
            return material;

            void Bind(string property, string texture)
            {
                if (string.IsNullOrEmpty(texture))
                {
                    material.SetTexture(property, null);
                    return;
                }
                string texturePath = AssetPath(folder, texture);
                var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                if (!asset) throw new FileNotFoundException("Missing texture for " + name, texturePath);
                material.SetTexture(property, asset);
            }
        }

        // ---- Preview scene ----

        [MenuItem(Menu + "Open River Dynamic Hydrology Pilot")]
        public static void OpenRiverHydrologyPilot() => Open("AlpineRiverReach", true);

        internal static bool OpenWorkHubPreview(string id, bool riverHydrology) => Open(id, riverHydrology);

        private static bool Open(string id, bool riverHydrology = false)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            Layout layout = ReadLayout(id);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(id)) ?? Rebuild(id);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var sample = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            sample.name = PreviewRoot;
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.nearClipPlane = 0.07f;
            camera.farClipPlane = layout.farClip > 0f ? layout.farClip : DefaultFarClip;
            var sun = new GameObject("Package Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadowBias = 0.08f;
            sun.shadowNormalBias = 0.22f;
            RegionAtmosphere air = PreviewAtmosphere(layout.atmosphere, id, out RegionCloudSkySpec clouds);
            air.PrepareSun();
            Action<Object> keep = asset => asset.hideFlags &= ~HideFlags.DontSave;
            air.Apply(camera, sun, 0f, keep);
            // Without a declared heading the preview keeps the atmosphere's north-west sun until a Sun menu turns it.
            if (!float.IsNaN(layout.atmosphere?.sunAzimuth ?? float.NaN))
                SetPreviewSun(sun, PreviewSunAltitude, SunAzimuth(layout));
            if (clouds != null) RegionAtmosphere.ApplyCloudLayer(clouds, 1f, 0f, keep);
            ApplySkyShape(layout.atmosphere);
            Collider[] ground = WalkSurfaces(sample, layout.authoredWalk);
            Vector3[] route = GroundRoute(layout.WalkPoints, ground, layout.authoredWalk);
            var rail = camera.gameObject.AddComponent<RegionParkWalk>();
            rail.Configure(route);
            rail.enabled = !layout.freeWalk;
            SetView(camera, layout.views.First(v => v.id == "ground"));
            if (riverHydrology)
                AddRiverHydrology(sample, layout, sun, camera);
            if (layout.freeWalk)
            {
                var visitor = camera.gameObject.AddComponent<RegionBuildingWalk>();
                visitor.Configure(route[0]);
                if (layout.saveFixtures) visitor.ConfigureFixtureSave(sample.transform, id);
            }
            SceneView.lastActiveSceneView?.AlignViewToObject(camera.transform);
            string controls = layout.freeWalk ? "WASD/mouse, Shift sprint, E interact, F1 controls." :
                "W/S walk, A/D look, Shift sprint, Space auto-walk, Home reset, F1 controls.";
            Debug.Log("[Environment Packages] " + layout.label + " (" + id + ") — Play: " + controls + " " +
                      "Preview menu: Next View, Sun 60/38/20/10.");
            return true;
        }

        private static void AddRiverHydrology(GameObject sample, Layout layout, Light sun, Camera camera)
        {
            Part river = layout.parts.Single(part => part.role == "water" && part.riverWater is { enabled: true });
            Transform riverObject = sample.GetComponentsInChildren<Transform>()
                .Single(part => part.name == river.name);
            MeshFilter surface = riverObject.GetComponentsInChildren<MeshFilter>().Single();
            Mesh mesh = surface.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Vector2[] uv = mesh.uv;
            Vector4[] strip = vertices.Select((vertex, index) => (point: surface.transform.TransformPoint(vertex), side: uv[index].x))
                .Where(vertex => Mathf.Abs(vertex.side) > .99f)
                .GroupBy(vertex => Mathf.RoundToInt(vertex.point.z * 1000f))
                .Select(row =>
                {
                    float left = row.Min(vertex => vertex.point.x), right = row.Max(vertex => vertex.point.x);
                    Vector3 point = row.First().point;
                    if (right - left < 1f)
                        throw new InvalidOperationException($"Incomplete authored water strip at Z={point.z:F2}.");
                    return new Vector4(left, right, point.y, point.z);
                })
                .OrderBy(row => row.w).ToArray();
            MeshCollider[] ground = sample.transform.Find(Terrain).GetComponentsInChildren<MeshCollider>();
            sample.AddComponent<RegionRiverHydrology>().Configure(surface.GetComponent<MeshRenderer>(), ground, strip, sun, camera);
        }

        /// <summary>
        /// ClearAfternoon at its design balance (sun, sky light, bloom, vignette, ACES), with the region sky's distant cloud
        /// layer and a gentle drifting cloud shadow. Packages are a few hundred metres across, so the haze is denser than the
        /// region-scale preset to read depth at that scale.
        /// </summary>
        private static RegionAtmosphere PreviewAtmosphere(PackageAtmosphere overrides, string id, out RegionCloudSkySpec clouds)
        {
            RegionAtmosphere air = RegionAtmosphere.Create(RegionAtmosphere.Preset.ClearAfternoon);
            air.SunAltitudeDegrees = PreviewSunAltitude;
            air.FogDensity = 0.001f;
            air.CloudShadowStrength = 0.3f;
            int seed = StableSeed(id);
            air.CloudShadowOffsetMeters = new Vector2(seed % 977, seed / 977 % 977);
            float cover = 0.58f;
            if (overrides != null)
            {
                Override(ref air.SunIntensity, overrides.sunIntensity);
                Override(ref air.AmbientIntensity, overrides.ambientIntensity);
                Override(ref air.BloomIntensity, overrides.bloomIntensity);
                Override(ref air.VignetteIntensity, overrides.vignetteIntensity);
                Override(ref air.FogDensity, overrides.fogDensity);
                Override(ref air.FogFalloffMeters, overrides.fogFalloffMeters);
                Override(ref air.Contrast, overrides.contrast);
                Override(ref air.Saturation, overrides.saturation);
                Override(ref air.CloudShadowStrength, overrides.cloudShadow);
                Override(ref air.SkyIntensity, overrides.skyIntensity);
                Override(ref cover, overrides.cloudCover);
                // The layout writes linear values, RegionAtmosphere holds sRGB ones and converts them itself: without .gamma the
                // conversion ran twice and every authored sky sank to ultramarine.
                if (overrides.zenith is { Length: 3 }) air.Zenith = new Color(overrides.zenith[0], overrides.zenith[1], overrides.zenith[2]).gamma;
                if (overrides.fog is { Length: 3 }) air.Fog = new Color(overrides.fog[0], overrides.fog[1], overrides.fog[2]).gamma;
                if (overrides.cloudSeed > 0) seed = overrides.cloudSeed;
            }
            clouds = cover > 0f
                ? new RegionCloudSkySpec
                {
                    RegionSeed = seed, Cover = cover, Time = 0f, MapCloudSize = 0,
                    OriginMapX = RegionData.MapUnits * 0.5f, OriginMapY = RegionData.MapUnits * 0.5f, MetersPerMapUnit = 400f,
                    // As wide as the region views' cloud box: a 24 km box ended the clouds high in the sky, where the
                    // 12-step march of the thin layer showed its slices as horizontal stripes.
                    MinX = -80000f, MinZ = -80000f, Size = 160000f, Resolution = 512,
                }
                : null;
            return air;

            static void Override(ref float target, float value)
            {
                if (!float.IsNaN(value)) target = value;
            }
        }

        /// <summary>
        /// The layout's sky shape on the Region Sky material ApplyCloudLayer just set up. Every value left out keeps the
        /// material's own default, so packages without these keys render as before.
        /// </summary>
        private static void ApplySkyShape(PackageAtmosphere overrides)
        {
            Material sky = RenderSettings.skybox;
            if (overrides == null || !sky) return;
            if (!float.IsNaN(overrides.horizonSharpness) && sky.HasProperty("_HorizonSharpness"))
                sky.SetFloat("_HorizonSharpness", overrides.horizonSharpness);
            if (sky.HasProperty("_RegionCloudLook") && (!float.IsNaN(overrides.cloudBrightness) || !float.IsNaN(overrides.cloudRelief)))
                sky.SetVector("_RegionCloudLook", new Vector4(
                    float.IsNaN(overrides.cloudBrightness) ? 1f : overrides.cloudBrightness,
                    float.IsNaN(overrides.cloudRelief) ? 1f : overrides.cloudRelief, 0f, 0f));
            if ((!float.IsNaN(overrides.cloudBase) || !float.IsNaN(overrides.cloudTop)) && sky.HasProperty("_RegionCloudView"))
            {
                Vector4 view = sky.GetVector("_RegionCloudView");
                // The package ground is at 0 (ApplyCloudLayer's groundHeight); the high streaks stay above the taller layer.
                if (!float.IsNaN(overrides.cloudBase)) view.x = overrides.cloudBase;
                if (!float.IsNaN(overrides.cloudTop)) view.y = overrides.cloudTop;
                view.z = Mathf.Max(view.z, view.y + 1500f);
                sky.SetVector("_RegionCloudView", view);
            }
        }

        private static int StableSeed(string id)
        {
            unchecked
            {
                uint hash = 2166136261u;
                foreach (char ch in id) hash = (hash ^ ch) * 16777619u;
                return (int)(hash & 0x3fffffff) + 1;
            }
        }

        private static Collider[] WalkSurfaces(GameObject sample, bool authored) => authored
            ? sample.GetComponentsInChildren<Collider>().Where(collider => !collider.isTrigger).ToArray()
            : sample.transform.Find(Terrain).GetComponentsInChildren<MeshCollider>();

        private static Vector3[] GroundRoute(Vector3[] anchors, Collider[] ground, bool authored)
        {
            Physics.SyncTransforms();
            var route = new List<Vector3> { RoutePointAt(anchors[0]) };
            for (int i = 1; i < anchors.Length; i++)
            {
                int samples = Mathf.CeilToInt(Vector3.Distance(anchors[i - 1], anchors[i]) / (authored ? 0.24f : 0.35f));
                for (int j = 1; j <= samples; j++)
                    route.Add(RoutePointAt(Vector3.Lerp(anchors[i - 1], anchors[i], j / (float)samples)));
            }
            if (route.Count < 2) throw new InvalidDataException("Walking route needs distinct points.");
            return route.ToArray();

            Vector3 RoutePointAt(Vector3 point)
            {
                Vector3 surface = GroundPoint(ground, point, authored);
                return authored ? point : surface;
            }
        }

        private static Vector3 GroundPoint(Collider[] ground, Vector3 point, bool authored = false)
        {
            // A shallow probe keeps a route on the declared storey, including under a bridge.
            // The clearance spans one stair riser in either direction from the ramp centreline.
            float reach = authored ? 0.24f : 30f;
            var ray = new Ray(point + reach * Vector3.up, Vector3.down);
            float highest = float.NegativeInfinity;
            foreach (Collider collider in ground)
                if (collider.bounds.SqrDistance(point) <= reach * reach &&
                    collider.Raycast(ray, out RaycastHit hit, 2f * reach))
                    highest = Mathf.Max(highest, hit.point.y);
            if (float.IsNegativeInfinity(highest)) throw new InvalidDataException("No ground at walking point " + point);
            return new Vector3(point.x, highest, point.z);
        }

        private static void SetView(Camera camera, View view)
        {
            Vector3 eye = Point(view.eye);
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(Point(view.look) - eye));
            camera.fieldOfView = view.fov > 0f ? view.fov : 55f;
        }

        private static Vector3 Point(float[] value)
        {
            if (value == null || value.Length != 3) throw new InvalidDataException("Expected a three-coordinate point.");
            return new Vector3(value[0], value[1], value[2]);
        }

        private static string PrefabPath(string id) => Root + id + "/" + Path.GetFileName(id) + ".prefab";

        private static string AssetPath(string folder, string path) =>
            path.StartsWith("Assets/", StringComparison.Ordinal) ? path : folder + "/" + path;

        /// <summary>Label of a package for the browser; the error text when its layout cannot be read.</summary>
        internal static string Describe(string id, out bool valid)
        {
            try
            {
                Layout layout = ReadLayout(id);
                valid = true;
                int extras = (layout.decals?.Length ?? 0) + (layout.grassScatter?.Length ?? 0);
                return layout.label + FormattableString.Invariant($"  ({layout.parts.Length} parts, {layout.views.Length} views")
                    + (extras > 0 ? FormattableString.Invariant($", {layout.decals?.Length ?? 0} decals, {layout.grassScatter?.Length ?? 0} grass") : "") + ")";
            }
            catch (Exception error)
            {
                valid = false;
                return error.Message;
            }
        }

        internal static void OpenFromBrowser(string id, bool rebuild)
        {
            if (rebuild) Rebuild(id);
            Open(id);
        }

        internal static void SelectFolder(string id)
        {
            Object folder = AssetDatabase.LoadAssetAtPath<Object>(Root + id);
            Selection.activeObject = folder;
            EditorGUIUtility.PingObject(folder);
        }
    }

    /// <summary>Lists every environment package found under Assets/Art/EnvironmentPackages and opens one.</summary>
    internal sealed class RegionEnvironmentPackageBrowser : EditorWindow
    {
        private Vector2 _scroll;
        private (string Id, string Text, bool Valid)[] _rows;

        private void OnEnable() => Refresh();

        private void OnProjectChange() => Refresh();

        private void Refresh()
        {
            _rows = RegionEnvironmentPackageMenu.PackageIds()
                .Select(id => (id, RegionEnvironmentPackageMenu.Describe(id, out bool valid), valid))
                .ToArray();
            Repaint();
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(_rows.Length + " packages (layout.json)", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Refresh", EditorStyles.toolbarButton)) Refresh();
            }
            using var scroll = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = scroll.scrollPosition;
            foreach (var row in _rows)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUILayout.VerticalScope())
                    {
                        EditorGUILayout.LabelField(row.Id, EditorStyles.boldLabel);
                        var style = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
                        if (!row.Valid) style.normal.textColor = new Color(0.9f, 0.35f, 0.3f);
                        EditorGUILayout.LabelField(row.Text, style);
                    }
                    using (new EditorGUI.DisabledScope(!row.Valid || EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        if (GUILayout.Button("Open", GUILayout.Width(64))) RegionEnvironmentPackageMenu.OpenFromBrowser(row.Id, false);
                        if (GUILayout.Button("Rebuild + Open", GUILayout.Width(110))) RegionEnvironmentPackageMenu.OpenFromBrowser(row.Id, true);
                    }
                    if (GUILayout.Button("Select", GUILayout.Width(56))) RegionEnvironmentPackageMenu.SelectFolder(row.Id);
                }
                EditorGUILayout.Space(2f);
            }
        }
    }
}
