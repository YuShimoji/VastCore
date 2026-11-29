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
    public static partial class RegionEnvironmentPackageMenu
    {
        private const string Root = "Assets/Art/EnvironmentPackages/";
        private const string Menu = "Vastcore/Region Map/Environment Packages/";
        private const string UrbanResidential = "UrbanSuburbanResidential";
        private const string UrbanResidentialLabel = "Urban Suburban Residential";
        private const string RuralCoastal = "RuralCoastal/";
        private const string RuralCoastalMenu = "Rural Coastal/";
        private const string Terrain = "terrain";
        private const string PreviewRoot = "Environment Package Preview";
        private static readonly string[] Roles = { Terrain, "water", "context", "cover", "cluster", "landmark" };

        [Serializable]
        private sealed class Layout
        {
            public string label = "";
            public string reference = "";
            public View[] views = Array.Empty<View>();
            public Part[] parts = Array.Empty<Part>();
            public Vector3[] WalkPoints => walk.Select(point => Point(point.values)).ToArray();
            public RoutePoint[] walk = Array.Empty<RoutePoint>();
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
            public float x = 0f, y = 0f, z = 0f, yaw = 0f, scale = 1f;
            public float lod0ScreenHeight = 0.10f;
            public float rockTextureMetres = 0f;
            public MaterialSlot[] materials = Array.Empty<MaterialSlot>();
            public MaterialSlot[] groundLayers;
            public string[] keepGroundSlots = Array.Empty<string>();
            public string[] foliageSlots = Array.Empty<string>();
            public CoastWaterSlot coastWater;
            public string source = "";
        }

        [Serializable]
        private sealed class CoastWaterSlot
        {
            public string shore = "";
            public float extent = 0f;
            public bool pool = false;
        }

        [Serializable]
        private sealed class MaterialSlot
        {
            public string slot = "";
            public string color = "", normal = "", roughness = "", tint = "";
            public float smoothness = 0.2f, metallic = 0f, tile = 1f, cutoff = 0f, opacity = 1f, normalStrength = 1f;
            public bool packed = false;
        }

        [MenuItem(Menu + UrbanResidentialLabel)]
        public static void OpenUrbanSuburbanResidential() => Open(UrbanResidential);

        [MenuItem(Menu + "River Gravel Bar")]
        public static void OpenRiverGravelBar() => Open("RiverGravelBar");

        [MenuItem(Menu + "Woodland Deadwood")]
        public static void OpenWoodlandDeadwood() => Open("WoodlandDeadwood");

        [MenuItem(Menu + "Road Drainage")]
        public static void OpenRoadDrainage() => Open("RoadDrainage");

        [MenuItem(Menu + RuralCoastalMenu + "Wetland")]
        public static void OpenWetland() => Open(RuralCoastal + "Wetland");

        [MenuItem(Menu + RuralCoastalMenu + "Cliff Talus")]
        public static void OpenCliffTalus() => Open(RuralCoastal + "CliffTalus");

        [MenuItem(Menu + RuralCoastalMenu + "Fields and Banks")]
        public static void OpenFieldsAndBanks() => Open(RuralCoastal + "FieldsAndBanks");

        [MenuItem(Menu + RuralCoastalMenu + "Harbor Quay")]
        public static void OpenHarborQuay() => Open(RuralCoastal + "HarborQuay");

        [MenuItem(Menu + "Rebuild Selected Package Prefab")]
        public static void RebuildSelected()
        {
            string path = AssetDatabase.GetAssetPath(Selection.activeObject);
            string folder = (AssetDatabase.IsValidFolder(path) ? path : Path.GetDirectoryName(path))?.Replace('\\', '/');
            if (folder == null || !folder.StartsWith(Root, StringComparison.Ordinal) ||
                !File.Exists(folder + "/layout.json"))
            {
                Debug.LogWarning("Select an environment package folder or its layout.json before rebuilding.");
                return;
            }
            Selection.activeObject = Rebuild(folder.Substring(Root.Length));
        }

        private static Layout ReadLayout(string id)
        {
            string path = Root + id + "/layout.json";
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if (!asset) throw new FileNotFoundException("Missing environment layout", path);
            var layout = JsonUtility.FromJson<Layout>(asset.text);
            if (layout == null || string.IsNullOrWhiteSpace(layout.label) || string.IsNullOrWhiteSpace(layout.reference) ||
                layout.views == null || !layout.views.Any(v => v.id == "ground") ||
                !layout.views.Any(v => v.id == "overview") || layout.views.Any(v => string.IsNullOrWhiteSpace(v.id)) ||
                layout.views.Select(v => v.id).Distinct(StringComparer.Ordinal).Count() != layout.views.Length ||
                layout.walk == null || layout.walk.Length < 2 ||
                layout.parts == null || !layout.parts.Any(p => p.role == Terrain))
                throw new InvalidDataException("Layout needs a label, reference, unique views including ground and overview, a walk and terrain: " + path);
            foreach (Part part in layout.parts)
            {
                if (string.IsNullOrWhiteSpace(part.name) || string.IsNullOrWhiteSpace(part.asset) ||
                    string.IsNullOrWhiteSpace(part.source) || !Roles.Contains(part.role))
                    throw new InvalidDataException("Invalid part (name, role, asset or source): " + part.name + " in " + path);
            }
            return layout;
        }

        private static GameObject Rebuild(string id)
        {
            Layout layout = ReadLayout(id);
            string folder = Root + id;
            if (!AssetDatabase.IsValidFolder(folder + "/Materials"))
                AssetDatabase.CreateFolder(folder, "Materials");
            var materials = new Dictionary<string, Material>(StringComparer.Ordinal);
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
                        AddPart(group.transform, part, folder, materials);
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

        private static void AddPart(Transform parent, Part part, string folder, Dictionary<string, Material> materials)
        {
            var instance = new GameObject(part.name);
            instance.transform.SetParent(parent, false);
            instance.transform.SetLocalPositionAndRotation(new Vector3(part.x, part.y, part.z), Quaternion.Euler(0f, part.yaw, 0f));
            instance.transform.localScale = Vector3.one * (part.scale > 0f ? part.scale : 1f);
            Material ground = part.groundLayers is { Length: > 0 }
                ? PackageGroundMaterial(folder, part.groundLayers, materials)
                : null;
            Material water = part.role == "water" && part.coastWater != null
                ? PackageCoastWater(folder, part.coastWater)
                : null;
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
            if (part.role == Terrain)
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
                            slots[i] = PackageMaterial(folder, slot, materials, foliage, part.rockTextureMetres);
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

        private static Material PackageCoastWater(string folder, CoastWaterSlot slot)
        {
            string shorePath = AssetPath(folder, slot.shore);
            var shore = AssetDatabase.LoadAssetAtPath<Texture2D>(shorePath);
            var shader = Resources.Load<Shader>("RegionMap3D/RegionCoastWater");
            if (!shore || !shader || !(slot.extent > 0f))
                throw new InvalidDataException("Coastal water requires a shore texture and a positive extent: " + shorePath);

            string key = Hash128.Compute(JsonUtility.ToJson(slot)).ToString().Substring(0, 10);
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

        private static Material PackageGroundMaterial(string folder, MaterialSlot[] layers, Dictionary<string, Material> materials)
        {
            if (layers.Length != 3)
                throw new InvalidDataException("Terrain paint requires three layers in vertex RGB order.");
            string key = string.Join("|", layers.Select(layer => JsonUtility.ToJson(layer)));
            if (materials.TryGetValue(key, out Material cached)) return cached;
            string path = folder + "/Materials/Ground-" + Hash128.Compute(key).ToString().Substring(0, 10) + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                var shader = Shader.Find("Vastcore/EnvironmentPackageGround");
                if (!shader) throw new InvalidOperationException("Environment ground shader is missing.");
                material = new Material(shader) { name = "Ground", enableInstancing = true };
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
                }
                AssetDatabase.CreateAsset(material, path);
            }
            materials.Add(key, material);
            return material;
        }

        private static Material PackageMaterial(string folder, MaterialSlot slot, Dictionary<string, Material> materials,
            bool foliage = false, float rockTextureMetres = 0f)
        {
            string key = JsonUtility.ToJson(slot);
            if (foliage) key += ":foliage";
            if (rockTextureMetres > 0f) key += FormattableString.Invariant($":rock:{rockTextureMetres:R}");
            if (materials.TryGetValue(key, out Material existing)) return existing;
            string name = new string(slot.slot.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray()).Trim('_');
            if (name.Length == 0) name = "Surface";
            string path = folder + "/Materials/" + name + "-" + Hash128.Compute(key).ToString().Substring(0, 10) + ".mat";
            var saved = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (saved)
            {
                materials.Add(key, saved);
                return saved;
            }

            bool transparent = slot.opacity > 0f && slot.opacity < 1f;
            bool cutout = slot.cutoff > 0f;
            string shaderName = foliage ? "Vastcore/RegionPlants"
                : transparent || cutout ? "Universal Render Pipeline/Lit" : "Vastcore/RegionProp";
            Shader shader = Shader.Find(shaderName);
            if (!shader) throw new InvalidOperationException("Environment package material shader is missing.");
            var material = new Material(shader) { name = name, enableInstancing = true };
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
            else if (transparent || cutout)
            {
                material.SetFloat("_Metallic", slot.metallic);
                material.SetTextureScale("_BaseMap", Vector2.one * tile);
                material.SetFloat("_Smoothness", slot.smoothness);
                material.SetFloat("_BumpScale", normalStrength);
                Bind("_BumpMap", slot.normal);
                if (!string.IsNullOrEmpty(slot.normal)) material.EnableKeyword("_NORMALMAP");
                material.SetFloat("_Cull", (float)CullMode.Off);
                if (cutout)
                {
                    material.SetFloat("_AlphaClip", 1f);
                    material.SetFloat("_Cutoff", slot.cutoff);
                    material.EnableKeyword("_ALPHATEST_ON");
                    material.SetOverrideTag("RenderType", "TransparentCutout");
                    material.renderQueue = (int)RenderQueue.AlphaTest;
                }
                if (transparent)
                {
                    material.SetFloat("_Surface", 1f);
                    material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    material.SetFloat("_ZWrite", 0f);
                    material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    material.SetOverrideTag("RenderType", "Transparent");
                    material.SetShaderPassEnabled("ShadowCaster", false);
                    material.renderQueue = (int)RenderQueue.Transparent;
                }
            }
            else
            {
                material.SetFloat("_Metallic", slot.metallic);
                material.SetFloat("_UvScale", tile);
                material.SetFloat("_Roughness", 1f - slot.smoothness);
                material.SetFloat("_NormalStrength", normalStrength);
                if (rockTextureMetres > 0f)
                    material.SetVector("_PropPhoto", new Vector4(rockTextureMetres, 0f, 0f, 0f));
                Bind("_NormalMap", slot.normal);
                if (!string.IsNullOrEmpty(slot.roughness))
                {
                    Bind("_RoughnessMap", slot.roughness);
                    material.SetFloat("_UseRoughnessMap", 1f);
                    material.SetFloat("_PackedSurface", slot.packed ? 1f : 0f);
                }
            }
            AssetDatabase.CreateAsset(material, path);
            materials.Add(key, material);
            return material;

            void Bind(string property, string texture)
            {
                if (string.IsNullOrEmpty(texture)) return;
                string texturePath = AssetPath(folder, texture);
                var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                if (!asset) throw new FileNotFoundException("Missing texture for " + name, texturePath);
                material.SetTexture(property, asset);
            }
        }

        private static void Open(string id)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Layout layout = ReadLayout(id);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(id));
            if (!prefab) throw new FileNotFoundException("Rebuild the selected package prefab first", PrefabPath(id));
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var sample = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            sample.name = PreviewRoot;
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.nearClipPlane = 0.07f;
            bool residential = id == UrbanResidential;
            camera.farClipPlane = residential ? 390f : 210f;
            var sun = new GameObject("Package Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadowBias = 0.08f;
            sun.shadowNormalBias = 0.22f;
            RegionAtmosphere air = RegionAtmosphere.Create(RegionAtmosphere.Preset.ClearAfternoon);
            air.SunAltitudeDegrees = 38f;
            air.SunIntensity = residential ? 2.05f : 2.35f;
            air.AmbientIntensity = residential ? 1.16f : 1.1f;
            air.BloomIntensity = 0f;
            air.VignetteIntensity = 0f;
            air.FogDensity = residential ? 0.00185f : 0.001f;
            if (residential)
            {
                air.Zenith = new Color(0.42f, 0.59f, 0.77f);
                air.Fog = new Color(0.66f, 0.74f, 0.83f);
                air.FogFalloffMeters = 48f;
                air.Contrast = 6f;
                air.Saturation = -2f;
            }
            air.PrepareSun();
            air.Apply(camera, sun, 0f, asset => asset.hideFlags &= ~HideFlags.DontSave);
            if (residential) SetPreviewSun(sun, 38);
            MeshCollider[] ground = sample.transform.Find(Terrain).GetComponentsInChildren<MeshCollider>();
            camera.gameObject.AddComponent<RegionParkWalk>().Configure(GroundRoute(layout.WalkPoints, ground));
            SetView(camera, layout.views.First(v => v.id == "ground"));
            SceneView.lastActiveSceneView?.AlignViewToObject(camera.transform);
            Debug.Log("[Environment Packages] " + layout.label + " — Play: W/S walk, A/D look, Space walks automatically, Home resets.");
        }

        private static Vector3[] GroundRoute(Vector3[] anchors, MeshCollider[] ground)
        {
            Physics.SyncTransforms();
            var route = new List<Vector3> { GroundPoint(ground, anchors[0]) };
            for (int i = 1; i < anchors.Length; i++)
            {
                int samples = Mathf.CeilToInt(Vector3.Distance(anchors[i - 1], anchors[i]) / 0.35f);
                for (int j = 1; j <= samples; j++)
                    route.Add(GroundPoint(ground, Vector3.Lerp(anchors[i - 1], anchors[i], j / (float)samples)));
            }
            if (route.Count < 2) throw new InvalidDataException("Walking route needs distinct points.");
            return route.ToArray();
        }

        private static Vector3 GroundPoint(MeshCollider[] ground, Vector3 point)
        {
            var ray = new Ray(point + 30f * Vector3.up, Vector3.down);
            float highest = float.NegativeInfinity;
            foreach (MeshCollider collider in ground)
                if (collider.Raycast(ray, out RaycastHit hit, 60f)) highest = Mathf.Max(highest, hit.point.y);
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
    }
}
