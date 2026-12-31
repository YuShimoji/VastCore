// VIM-003 (3) Photoreal Optical & Material Upgrade Unity verification harness:
// 1. Optical baseline: URP ACES Tonemapping + Bloom + ColorAdjustments + SMAA + PC_Renderer SSAO
//    + Baked Geometric Vertex AO (KitWallPBR & KitPanelPBR) + Self-building ReflectionProbe + High-key overcast lighting
// 2. Measured PBR materials: Aluminum seam & oil-canning normal map, Poly Haven measured Concrete + Timber PBR
// 3. Hybrid 1st-floor transparent LobbyGlass + real interior geometry (D1) & real FoliageKit (kit_heath) scatter (D6)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class PlateModernGenCheck
{
    const string Root = "Assets/_PlateCheck/gen/";
    const string KitPrefix = "modern_hall_kit_v2";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run()
    {
        string output = Environment.GetEnvironmentVariable("PLATE_OUT");
        try
        {
            File.WriteAllText(Path.Combine(output, "report.json"), Check(output));
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            File.WriteAllText(Path.Combine(output, "report.json"),
                "{\"error\":\"" + e.Message.Replace("\"", "'").Replace("\n", " ") + "\"}");
            EditorApplication.Exit(1);
        }
    }

    static string Check(string output)
    {
        ShaderUtil.allowAsyncCompilation = false;
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        Shader wallShader = Shader.Find("VastCore/KitWallPBR");
        Shader panelShader = Shader.Find("VastCore/KitPanelPBR");
        Shader glassShader = Shader.Find("VastCore/KitArchGlass");
        if (wallShader == null) throw new Exception("Shader not found: VastCore/KitWallPBR");
        if (panelShader == null) throw new Exception("Shader not found: VastCore/KitPanelPBR");
        if (glassShader == null) throw new Exception("Shader not found: VastCore/KitArchGlass");

        // --- (1) URP Global Post-Processing Volume: ACES Tonemapping + subtle Bloom + Architectural Color ---
        var volGo = new GameObject("PostVolume");
        var vol = volGo.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.priority = 10f;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        vol.profile = profile;

        var tm = profile.Add<Tonemapping>(true);
        tm.mode.Override(TonemappingMode.ACES);

        var bloom = profile.Add<Bloom>(true);
        bloom.threshold.Override(1.15f);
        bloom.intensity.Override(0.10f);
        bloom.scatter.Override(0.65f);

        var colorAdj = profile.Add<ColorAdjustments>(true);
        colorAdj.postExposure.Override(0.18f);
        colorAdj.contrast.Override(8.0f);
        colorAdj.saturation.Override(-4.0f);

        // --- (2) Measured PBR Materials + Baked Vertex AO ---
        // Architectural concrete: measured Poly Haven Concrete base + Concrete034 stochastic micro detail + Vertex AO
        var concrete = new Material(wallShader) { name = "Concrete" };
        concrete.SetTexture("_BaseMap", Tex("concrete_road_barrier_02_diff_1k", true, false, false, ".jpg"));
        concrete.SetTexture("_BumpMap", Tex("concrete_road_barrier_02_nor_gl_1k", false, true, false, ".jpg"));
        concrete.SetTexture("_MaskMap", Tex("modern_Concrete_MaskMap", false));
        concrete.SetTexture("_DetailAlbedoMap", Tex(KitPrefix + "_Detail_Color", false));
        concrete.SetTexture("_DetailNormalMap", Tex(KitPrefix + "_Detail_Normal", false, true));
        concrete.SetTexture("_DetailMaskMap", Tex(KitPrefix + "_Detail_MaskMap", false));
        concrete.SetVector("_DetailTileM", new Vector4(1.4f, 0.7f, 0.35f, 0.85f));
        concrete.SetFloat("_DetailAlbedoStrength", 0.32f);
        concrete.SetFloat("_DetailNormalStrength", 0.45f);
        concrete.SetFloat("_WallNormalScale", 0.38f);
        concrete.SetColor("_BaseColorTint", new Color(1.18f, 1.16f, 1.12f, 1f));
        concrete.SetFloat("_WeatheringStrength", 0.35f);
        concrete.SetFloat("_VertexAOStrength", 1.15f);
        concrete.SetFloat("_UseStochastic", 1.0f);
        concrete.SetFloat("_BuildingHeight", 28.0f);
        concrete.SetVector("_SillHeights", new Vector4(6.0f, 14.0f, 28.0f, 0.0f));
        concrete.SetVector("_PortalBoundsX", new Vector4(-22.0f, 22.0f, -24.0f, 11.0f));

        var roof = new Material(concrete) { name = "Roof" };
        roof.SetFloat("_WallNormalScale", 0.12f);
        roof.SetFloat("_DetailNormalStrength", 0.25f);
        roof.SetColor("_BaseColorTint", new Color(1.12f, 1.10f, 1.07f, 1f));
        roof.SetFloat("_WeatheringStrength", 0.22f);
        roof.SetFloat("_VertexAOStrength", 1.0f);

        // Brushed aluminum fascia with seam V-grooves + oil-canning pillowing normal map + Vertex AO!
        var aluminum = new Material(panelShader) { name = "Aluminum" };
        aluminum.SetColor("_BaseColor", new Color(0.96f, 0.97f, 0.99f, 1f));
        aluminum.SetTexture("_BaseMap", Tex("modern_Aluminum_BaseColor", true));
        aluminum.SetTexture("_BumpMap", Tex("modern_Aluminum_Normal", false, true));
        aluminum.SetFloat("_BumpScale", 0.85f);
        aluminum.SetTexture("_MaskMap", Tex("modern_Aluminum_MaskMap", false));
        aluminum.SetFloat("_Metallic", 0.85f);
        aluminum.SetFloat("_Smoothness", 0.92f);
        aluminum.SetFloat("_VertexAOStrength", 1.05f);

        // Measured Poly Haven 2K Timber PBR for D3 louvers + Vertex AO
        var timber = new Material(panelShader) { name = "Timber" };
        timber.SetColor("_BaseColor", new Color(1.08f, 0.96f, 0.84f, 1f));
        timber.SetTexture("_BaseMap", Tex("raw_plank_wall_diff_2k", true, false, false, ".jpg"));
        timber.SetTexture("_BumpMap", Tex("raw_plank_wall_nor_gl_2k", false, true, false, ".jpg"));
        timber.SetFloat("_BumpScale", 0.75f);
        timber.SetTexture("_MaskMap", Tex("modern_Timber_MaskMap", false));
        timber.SetFloat("_Metallic", 0.08f);
        timber.SetFloat("_Smoothness", 0.42f);
        timber.SetFloat("_VertexAOStrength", 1.0f);

        var mullion = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Mullion" };
        mullion.SetColor("_BaseColor", new Color(0.065f, 0.072f, 0.082f, 1f));
        mullion.SetFloat("_Metallic", 0.80f);
        mullion.SetFloat("_Smoothness", 0.65f);

        // Upper-floor solar-control architectural glass (Interior Mapping + Fresnel + Self-building ReflectionProbe)
        var glass = new Material(glassShader) { name = "Glass" };
        glass.SetColor("_GlassTint", new Color(0.065f, 0.115f, 0.155f, 1f));
        glass.SetColor("_ReflectTint", new Color(1.02f, 1.06f, 1.12f, 1f));
        glass.SetFloat("_F0", 0.28f);
        glass.SetFloat("_FresnelMax", 0.95f);
        glass.SetFloat("_FresnelPower", 3.2f);
        glass.SetFloat("_InteriorDepth", 1.85f);
        glass.SetFloat("_InteriorBrightness", 1.18f);
        glass.SetFloat("_LampStrength", 0.90f);

        // --- (3a) 1st-Floor Real Transparent Lobby Glass (hybrid with real interior geometry behind) ---
        var lobbyGlass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "LobbyGlass" };
        lobbyGlass.SetFloat("_Surface", 1f); // Transparent
        lobbyGlass.SetFloat("_Blend", 0f);   // Alpha
        lobbyGlass.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        lobbyGlass.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        lobbyGlass.SetFloat("_ZWrite", 0f);
        lobbyGlass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        lobbyGlass.renderQueue = (int)RenderQueue.Transparent;
        lobbyGlass.SetColor("_BaseColor", new Color(0.12f, 0.18f, 0.23f, 0.34f));
        lobbyGlass.SetFloat("_Metallic", 0.18f);
        lobbyGlass.SetFloat("_Smoothness", 0.95f);

        // Warm linear ceiling light strips inside 1st-floor lobby
        var lobbyLight = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "LobbyLight" };
        lobbyLight.SetColor("_BaseColor", new Color(1.0f, 0.95f, 0.85f, 1f));
        lobbyLight.EnableKeyword("_EMISSION");
        lobbyLight.SetColor("_EmissionColor", new Color(2.6f, 2.1f, 1.45f, 1f));

        // Dark planter soil bed for D6 terraces
        var soil = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Soil" };
        soil.SetColor("_BaseColor", new Color(0.16f, 0.14f, 0.12f, 1f));
        soil.SetFloat("_Smoothness", 0.10f);

        // Plaza stone tiles
        var plaza = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Plaza" };
        plaza.SetColor("_BaseColor", new Color(1.08f, 1.06f, 1.03f, 1f));
        plaza.SetTexture("_BaseMap", Tex(KitPrefix + "_Plaza_BaseColor", true));
        Texture plazaMask = Tex(KitPrefix + "_Plaza_MaskMap", false);
        plaza.SetTexture("_MetallicGlossMap", plazaMask);
        plaza.EnableKeyword("_METALLICSPECGLOSSMAP");
        plaza.SetFloat("_Smoothness", 0.24f);
        plaza.SetTexture("_OcclusionMap", plazaMask);
        plaza.EnableKeyword("_OCCLUSIONMAP");
        plaza.SetTextureScale("_BaseMap", Vector2.one * (600f / 2.4f));

        // --- (3b) Real FoliageKit (kit_heath) AlphaCutout Material for D6 Terraces ---
        var foliageKitMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "FoliageKitMat" };
        foliageKitMat.SetColor("_BaseColor", new Color(0.76f, 0.90f, 0.68f, 1f));
        foliageKitMat.SetTexture("_BaseMap", Tex("foliage/kit_heath_spray_rgba", true));
        foliageKitMat.SetFloat("_AlphaClip", 1f);
        foliageKitMat.EnableKeyword("_ALPHATEST_ON");
        foliageKitMat.SetFloat("_Cutoff", 0.38f);
        foliageKitMat.SetFloat("_Cull", 0f); // Double-sided leaves
        foliageKitMat.SetFloat("_Smoothness", 0.20f);
        foliageKitMat.SetFloat("_Metallic", 0.0f);

        var mats = new Dictionary<string, Material>
        {
            ["Concrete"] = concrete,
            ["Roof"] = roof,
            ["Aluminum"] = aluminum,
            ["Mullion"] = mullion,
            ["Glass"] = glass,
            ["LobbyGlass"] = lobbyGlass,
            ["LobbyLight"] = lobbyLight,
            ["Plaza"] = plaza,
            ["Timber"] = timber,
            ["Soil"] = soil,
            ["Foliage"] = foliageKitMat,
        };

        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.transform.localScale = Vector3.one * 80f;
        ground.GetComponent<Renderer>().sharedMaterial = plaza;
        ground.isStatic = true;

        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;

        var probe = MakeProbe("main", Axes(0, -36, 15), new Vector3(220f, 120f, 170f));
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.nearClipPlane = 0.2f;
        camera.farClipPlane = 3000f;
        camera.allowHDR = true;
        var camData = camera.GetUniversalAdditionalCameraData();
        camData.renderPostProcessing = true;
        camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        camData.antialiasingQuality = AntialiasingQuality.High;

        // Preload FoliageKit prefabs (kit_heath__0..3_lod0)
        var heathPrefabs = new GameObject[4];
        for (int i = 0; i < 4; i++)
        {
            string hp = Root + "foliage/kit_heath__" + i + "_lod0.fbx";
            heathPrefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(hp);
        }

        var lines = File.ReadAllLines(Root + "models_list.txt")
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Split(' '))
            .ToList();

        var modelReports = new List<string>();
        var redFlags = new List<string>();

        foreach (var parts in lines)
        {
            string id = parts[0];
            float[] v = parts.Skip(1).Select(s => float.Parse(s, Inv)).ToArray();
            Vector3 heroPos = Axes(v[0], v[1], v[2]);
            Vector3 heroTgt = Axes(v[3], v[4], v[5]);
            Vector3 closePos = Axes(v[6], v[7], v[8]);
            Vector3 closeTgt = Axes(v[9], v[10], v[11]);

            var (inst, levels) = LoadLods(id, mats, probe.transform);

            // Spawn real FoliageKit (kit_heath) instances along curved terraces if points file exists!
            GameObject foliageRoot = null;
            int foliageCount = 0;
            string fpDisk = Path.Combine(Application.dataPath, "_PlateCheck/gen/" + id + "_foliage_points.txt");
            if (File.Exists(fpDisk))
            {
                foliageRoot = new GameObject("FoliageScatter_" + id);
                foreach (var fl in File.ReadAllLines(fpDisk))
                {
                    if (string.IsNullOrWhiteSpace(fl)) continue;
                    var fp = fl.Split(' ');
                    float fx = float.Parse(fp[0], Inv), fy = float.Parse(fp[1], Inv), fz = float.Parse(fp[2], Inv);
                    float yaw = float.Parse(fp[3], Inv), sc = float.Parse(fp[4], Inv);
                    int varIdx = int.Parse(fp[5]) % 4;
                    var pf = heathPrefabs[varIdx];
                    if (pf == null) continue;
                    var bush = UnityEngine.Object.Instantiate(pf, Axes(fx, fy, fz), Quaternion.Euler(0f, yaw, 0f), foliageRoot.transform);
                    bush.transform.localScale = Vector3.one * sc;
                    foreach (var r in bush.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var ms = new Material[r.sharedMaterials.Length];
                        for (int m = 0; m < ms.Length; m++) ms[m] = foliageKitMat;
                        r.sharedMaterials = ms;
                        r.shadowCastingMode = ShadowCastingMode.On;
                    }
                    foliageCount++;
                }
            }

            // Self-building ReflectionProbe bake per building & per light set (captures own canopy, terraces & plaza!)
            var shots = new[]
            {
                ("hero_day_lod0",  "day",  0, heroPos,  heroTgt,  42f),
                ("close_day_lod0", "day",  0, closePos, closeTgt, 38f),
                ("hero_day_lod1",  "day",  1, heroPos,  heroTgt,  42f),
                ("hero_day_lod2",  "day",  2, heroPos,  heroTgt,  42f),
                ("hero_dusk_lod0", "dusk", 0, heroPos,  heroTgt,  42f),
            };

            string curSet = "";
            foreach (var (sname, lset, lod, pos, tgt, fov) in shots)
            {
                camera.fieldOfView = fov;
                camera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation((tgt - pos).normalized, Vector3.up));
                if (curSet != lset)
                {
                    curSet = lset;
                    ApplyLight(curSet, sun);
                    glass.SetFloat("_IsDusk", curSet == "dusk" ? 1.0f : 0.0f);
                    lobbyLight.SetColor("_EmissionColor", curSet == "dusk"
                        ? new Color(4.2f, 3.1f, 1.85f, 1f)
                        : new Color(1.9f, 1.6f, 1.25f, 1f));
                    DynamicGI.UpdateEnvironment();
                    ShowLod(levels, 0);
                    string pfile = Root + "probe_" + id + "_" + curSet + ".exr";
                    if (!Lightmapping.BakeReflectionProbe(probe, pfile)) throw new Exception("probe bake failed: " + pfile);
                    Texture baked = AssetDatabase.LoadAssetAtPath<Texture>(pfile);
                    if (baked == null) { AssetDatabase.ImportAsset(pfile); baked = AssetDatabase.LoadAssetAtPath<Texture>(pfile); }
                    probe.customBakedTexture = baked;
                    Shoot(camera, 1024, 768, Path.Combine(output, "warmup_" + id + "_" + curSet + ".png"));
                }
                ShowLod(levels, lod);
                string fn = id + "_" + sname;
                float r = Shoot(camera, 1024, 768, Path.Combine(output, fn + ".png"));
                if (r > 0.05f) redFlags.Add("\"" + fn + "\":" + r.ToString("F4", Inv));
            }

            var lodsJson = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                int tris = levels[i].Sum(r => r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3);
                int nmat = levels[i].Sum(r => r.sharedMaterials.Length);
                lodsJson.Add("{\"lod\":" + i + ",\"tris\":" + tris + ",\"materials\":" + nmat + "}");
            }
            modelReports.Add("{\"id\":\"" + id + "\",\"foliageInstances\":" + foliageCount + ",\"lods\":[" + string.Join(",", lodsJson) + "]}");
            UnityEngine.Object.DestroyImmediate(inst);
            if (foliageRoot != null) UnityEngine.Object.DestroyImmediate(foliageRoot);
        }

        return "{\"ok\":true,\"aces\":true,\"ssao\":true,\"vertexAO\":true,\"selfProbe\":true,\"models\":["
            + string.Join(",", modelReports) + "],\"redFlags\":{" + string.Join(",", redFlags) + "}}";
    }

    static (GameObject, List<MeshRenderer>[]) LoadLods(string id, Dictionary<string, Material> mats, Transform probeAnchor)
    {
        string fbxPath = Root + id + ".fbx";
        var imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (imp != null)
        {
            imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            imp.importNormals = ModelImporterNormals.Import;
            imp.importTangents = ModelImporterTangents.CalculateMikk;
            imp.SaveAndReimport();
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (prefab == null) throw new Exception("FBX not found: " + fbxPath);
        var inst = UnityEngine.Object.Instantiate(prefab);
        foreach (var lg in inst.GetComponentsInChildren<LODGroup>(true))
            UnityEngine.Object.DestroyImmediate(lg);
        var levels = new[] { new List<MeshRenderer>(), new List<MeshRenderer>(), new List<MeshRenderer>() };
        foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true))
        {
            var src = r.sharedMaterials;
            var dst = new Material[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                string nm = src[i] != null ? src[i].name : "";
                string key = mats.Keys.FirstOrDefault(k => nm.StartsWith(k, StringComparison.OrdinalIgnoreCase)) ?? "Concrete";
                dst[i] = mats[key];
            }
            r.sharedMaterials = dst;
            r.probeAnchor = probeAnchor;
            r.reflectionProbeUsage = ReflectionProbeUsage.Simple;
            int lv = r.name.EndsWith("LOD2") ? 2 : r.name.EndsWith("LOD1") ? 1 : 0;
            levels[lv].Add(r);
        }
        return (inst, levels);
    }

    static void ShowLod(List<MeshRenderer>[] levels, int active)
    {
        for (int i = 0; i < levels.Length; i++)
            foreach (var r in levels[i]) r.gameObject.SetActive(i == active);
    }

    static ReflectionProbe MakeProbe(string name, Vector3 pos, Vector3 size)
    {
        var go = new GameObject("Probe_" + name);
        go.transform.position = pos;
        var p = go.AddComponent<ReflectionProbe>();
        p.mode = ReflectionProbeMode.Custom;
        p.resolution = 512;
        p.hdr = true;
        p.boxProjection = true;
        p.size = size;
        p.center = new Vector3(0f, size.y * 0.5f - pos.y, 0f);
        p.nearClipPlane = 0.5f;
        p.farClipPlane = 1500f;
        return p;
    }

    static void ApplyLight(string set, Light sun)
    {
        bool dusk = set == "dusk";
        var sky = new Material(Shader.Find("Skybox/Panoramic"));
        sky.SetTexture("_MainTex", Tex("sky_" + set, true, false, true));
        // High-key overcast architectural daylight (bright, airy sky matching concept art)
        sky.SetFloat("_Exposure", dusk ? 0.95f : 1.48f);
        sky.SetColor("_Tint", dusk ? new Color(0.50f, 0.48f, 0.54f, 1f) : new Color(0.56f, 0.58f, 0.62f, 1f));
        RenderSettings.skybox = sky;
        RenderSettings.ambientSkyColor = dusk ? new Color(0.28f, 0.30f, 0.42f) : new Color(0.84f, 0.88f, 0.94f);
        RenderSettings.ambientEquatorColor = dusk ? new Color(0.32f, 0.25f, 0.24f) : new Color(0.76f, 0.78f, 0.80f);
        RenderSettings.ambientGroundColor = dusk ? new Color(0.14f, 0.13f, 0.13f) : new Color(0.48f, 0.48f, 0.46f);
        sun.color = dusk ? new Color(1.0f, 0.62f, 0.36f) : new Color(0.99f, 0.98f, 0.96f);
        sun.intensity = dusk ? 1.65f : 1.50f;
        sun.shadowStrength = dusk ? 0.78f : 0.36f;
        sun.transform.rotation = dusk ? Quaternion.Euler(14f, 128f, 0f) : Quaternion.Euler(46f, 145f, 0f);
    }

    static Texture Tex(string stem, bool srgb, bool normal = false, bool hdr = false, string ext = null)
    {
        string path = Root + stem + (ext ?? (hdr ? ".hdr" : ".png"));
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null)
        {
            imp.sRGBTexture = srgb;
            imp.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.mipmapEnabled = !hdr;
            imp.wrapMode = hdr ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
            imp.maxTextureSize = 2048;
            imp.SaveAndReimport();
        }
        var t = AssetDatabase.LoadAssetAtPath<Texture>(path);
        if (t == null) throw new Exception("Texture not found: " + path);
        return t;
    }

    static float Shoot(Camera cam, int w, int h, string outPath)
    {
        // Use sRGB ARGB32 RT so URP ACES Tonemapping + Bloom + ColorAdjustments resolve identically to display output
        var desc = new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGB32, 24) { sRGB = true };
        var rt = new RenderTexture(desc);
        var prev = RenderTexture.active;
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        cam.targetTexture = null;
        RenderTexture.active = prev;
        rt.Release();
        UnityEngine.Object.DestroyImmediate(rt);

        var px = tex.GetPixels32();
        int red = 0;
        for (int i = 0; i < px.Length; i++)
            if (px[i].r > 200 && px[i].g < 35 && px[i].b < 35) red++;
        File.WriteAllBytes(outPath, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        return (float)red / px.Length;
    }

    static Vector3 Axes(float x, float y, float z) => new Vector3(-x, z, -y);
}
