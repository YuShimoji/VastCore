// VIM-003 (2) D1 Flowing Ribbon Cultural Pavilion Unity verification harness:
// Uses VastCore/KitWallPBR (concrete soffit & roof), brushed aluminum panel fascia (BaseColor + MaskMap),
// dark aluminum mullions, and VastCore/KitArchGlass (sloped-safe WindowFrame + Fresnel + Box-Projected
// ReflectionProbe + Unified Interior Mapping across LOD0/1/2).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class PlateRibbonCheck
{
    const string Root = "Assets/_PlateCheck/ribbon/";
    const string ModelName = "d1_ribbon";
    const string KitPrefix = "modern_hall_kit_v2";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    struct Shot
    {
        public string Name;
        public string LightSet;
        public int Lod;
        public Vector3 Pos;   // Blender Z-up coords (converted via Axes)
        public Vector3 Tgt;   // Blender Z-up coords
        public float FovY;
        public int W, H;
    }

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
        Shader glassShader = Shader.Find("VastCore/KitArchGlass");
        if (wallShader == null) throw new Exception("Shader not found: VastCore/KitWallPBR");
        if (glassShader == null) throw new Exception("Shader not found: VastCore/KitArchGlass");

        // Architectural pale-grey concrete (soffits, piers) using D1-specific neutral concrete base + stochastic micro-detail
        var concrete = new Material(wallShader) { name = "Concrete" };
        concrete.SetTexture("_BaseMap", Tex(ModelName + "_Concrete_BaseColor", true));
        concrete.SetTexture("_BumpMap", Tex(KitPrefix + "_Wall_Normal", false, true));
        concrete.SetTexture("_MaskMap", Tex(ModelName + "_Concrete_MaskMap", false));
        concrete.SetTexture("_DetailAlbedoMap", Tex(KitPrefix + "_Detail_Color", false));
        concrete.SetTexture("_DetailNormalMap", Tex(KitPrefix + "_Detail_Normal", false, true));
        concrete.SetTexture("_DetailMaskMap", Tex(KitPrefix + "_Detail_MaskMap", false));
        concrete.SetVector("_DetailTileM", new Vector4(1.4f, 0.7f, 0.35f, 0.85f));
        concrete.SetFloat("_DetailAlbedoStrength", 0.28f);
        concrete.SetFloat("_DetailNormalStrength", 0.40f);
        concrete.SetFloat("_WallNormalScale", 0.22f);
        concrete.SetColor("_BaseColorTint", new Color(1.04f, 1.03f, 1.01f, 1f));
        concrete.SetFloat("_WeatheringStrength", 0.30f);
        concrete.SetFloat("_UseStochastic", 1.0f);
        concrete.SetFloat("_BuildingHeight", 23.0f);
        concrete.SetVector("_SillHeights", new Vector4(6.0f, 14.0f, 23.0f, 0.0f));
        concrete.SetVector("_PortalBoundsX", new Vector4(-22.0f, 22.0f, -24.0f, 11.0f));

        // Roof deck (clean pale architectural concrete)
        var roof = new Material(concrete) { name = "Roof" };
        roof.SetColor("_BaseColorTint", new Color(1.02f, 1.02f, 1.00f, 1f));
        roof.SetFloat("_WeatheringStrength", 0.22f);

        // Brushed white aluminum fascia panels with vertical seams
        var aluminum = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Aluminum" };
        aluminum.SetColor("_BaseColor", new Color(0.96f, 0.97f, 0.98f, 1f));
        aluminum.SetTexture("_BaseMap", Tex(ModelName + "_Aluminum_BaseColor", true));
        Texture aluMask = Tex(ModelName + "_Aluminum_MaskMap", false);
        aluminum.SetTexture("_MetallicGlossMap", aluMask);
        aluminum.EnableKeyword("_METALLICSPECGLOSSMAP");
        aluminum.SetFloat("_SmoothnessTextureChannel", 0f);
        aluminum.SetFloat("_Smoothness", 0.74f);
        aluminum.SetFloat("_Metallic", 0.46f);
        aluminum.SetTexture("_OcclusionMap", aluMask);
        aluminum.EnableKeyword("_OCCLUSIONMAP");

        // Dark charcoal aluminum mullions
        var mullion = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Mullion" };
        mullion.SetColor("_BaseColor", new Color(0.08f, 0.09f, 0.105f, 1f));
        mullion.SetFloat("_Metallic", 0.78f);
        mullion.SetFloat("_Smoothness", 0.62f);

        // Solar-control architectural glass + unified Interior Mapping across LOD0/1/2
        var glass = new Material(glassShader) { name = "Glass" };
        glass.SetColor("_GlassTint", new Color(0.085f, 0.135f, 0.175f, 1f));
        glass.SetColor("_ReflectTint", new Color(1.06f, 1.12f, 1.22f, 1f));
        glass.SetFloat("_F0", 0.30f);
        glass.SetFloat("_FresnelMax", 0.96f);
        glass.SetFloat("_FresnelPower", 3.0f);
        glass.SetFloat("_InteriorDepth", 1.85f);
        glass.SetFloat("_InteriorBrightness", 1.28f);
        glass.SetFloat("_LampStrength", 0.85f);

        // Plaza stone tiles
        var plaza = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Plaza" };
        plaza.SetColor("_BaseColor", new Color(1.06f, 1.03f, 0.98f, 1f));
        plaza.SetTexture("_BaseMap", Tex(KitPrefix + "_Plaza_BaseColor", true));
        Texture plazaMask = Tex(KitPrefix + "_Plaza_MaskMap", false);
        plaza.SetTexture("_MetallicGlossMap", plazaMask);
        plaza.EnableKeyword("_METALLICSPECGLOSSMAP");
        plaza.SetFloat("_Smoothness", 0.22f);
        plaza.SetTexture("_OcclusionMap", plazaMask);
        plaza.EnableKeyword("_OCCLUSIONMAP");
        plaza.SetTextureScale("_BaseMap", Vector2.one * (600f / 2.4f));

        var mats = new Dictionary<string, Material>
        {
            ["Concrete"] = concrete,
            ["Roof"] = roof,
            ["Aluminum"] = aluminum,
            ["Mullion"] = mullion,
            ["Glass"] = glass,
            ["Plaza"] = plaza,
        };

        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.transform.localScale = Vector3.one * 60f;
        ground.GetComponent<Renderer>().sharedMaterial = plaza;
        ground.isStatic = true;

        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;

        var levels = LoadLods(mats);

        // Box-projected reflection probes surrounding front & rear of the curved pavilion
        ReflectionProbe probeF = MakeProbe("front", Axes(0, -34, 15), new Vector3(170f, 70f, 120f));
        ReflectionProbe probeB = MakeProbe("rear", Axes(0, 34, 15), new Vector3(170f, 70f, 120f));
        foreach (var r in levels.SelectMany(l => l))
        {
            r.probeAnchor = probeF.transform;
            r.reflectionProbeUsage = ReflectionProbeUsage.Simple;
        }

        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.nearClipPlane = 0.2f;
        camera.farClipPlane = 3000f;
        camera.allowHDR = true;

        var shotList = new[]
        {
            new Shot { Name = "hero",   LightSet = "day",  Lod = 0, Pos = new Vector3(-42, -98, 7.5f),  Tgt = new Vector3(2, -2, 10.0f),  FovY = 42f, W = 1280, H = 960 },
            new Shot { Name = "aerial", LightSet = "day",  Lod = 0, Pos = new Vector3(-52, -82, 46f),   Tgt = new Vector3(0, 0, 6f),      FovY = 42f, W = 1280, H = 960 },
            new Shot { Name = "rear",   LightSet = "day",  Lod = 0, Pos = new Vector3(52, 86, 7.5f),    Tgt = new Vector3(-2, 0, 10.0f),  FovY = 42f, W = 1280, H = 960 },
            new Shot { Name = "left",   LightSet = "day",  Lod = 0, Pos = new Vector3(-92, -38, 7.5f),  Tgt = new Vector3(-4, 0, 9.5f),   FovY = 42f, W = 1280, H = 960 },
            new Shot { Name = "close",  LightSet = "day",  Lod = 0, Pos = new Vector3(-16, -52, 4.2f),  Tgt = new Vector3(12, -16, 10.0f),FovY = 38f, W = 1280, H = 960 },
            new Shot { Name = "hero",   LightSet = "day",  Lod = 1, Pos = new Vector3(-42, -98, 7.5f),  Tgt = new Vector3(2, -2, 10.0f),  FovY = 42f, W = 1280, H = 960 },
            new Shot { Name = "hero",   LightSet = "day",  Lod = 2, Pos = new Vector3(-42, -98, 7.5f),  Tgt = new Vector3(2, -2, 10.0f),  FovY = 42f, W = 1280, H = 960 },
            new Shot { Name = "hero",   LightSet = "dusk", Lod = 0, Pos = new Vector3(-42, -98, 7.5f),  Tgt = new Vector3(2, -2, 10.0f),  FovY = 42f, W = 1280, H = 960 },
            new Shot { Name = "close",  LightSet = "dusk", Lod = 0, Pos = new Vector3(-16, -52, 4.2f),  Tgt = new Vector3(12, -16, 10.0f),FovY = 38f, W = 1280, H = 960 },
        };

        string curSet = "";
        var shotNames = new List<string>();
        var redFlags = new List<string>();

        foreach (var s in shotList)
        {
            camera.fieldOfView = s.FovY;
            Vector3 uPos = Axes(s.Pos.x, s.Pos.y, s.Pos.z);
            Vector3 uTgt = Axes(s.Tgt.x, s.Tgt.y, s.Tgt.z);
            camera.transform.SetPositionAndRotation(uPos, Quaternion.LookRotation((uTgt - uPos).normalized, Vector3.up));

            if (curSet != s.LightSet)
            {
                curSet = s.LightSet;
                ApplyLight(curSet, sun);
                glass.SetFloat("_IsDusk", curSet == "dusk" ? 1.0f : 0.0f);
                DynamicGI.UpdateEnvironment();
                ShowLod(levels, 0);
                foreach (var probe in new[] { probeF, probeB })
                {
                    string pfile = Root + "probe_" + probe.name + "_" + curSet + ".exr";
                    if (!Lightmapping.BakeReflectionProbe(probe, pfile))
                        throw new Exception("probe bake failed: " + pfile);
                    Texture baked = AssetDatabase.LoadAssetAtPath<Texture>(pfile);
                    if (baked == null) { AssetDatabase.ImportAsset(pfile); baked = AssetDatabase.LoadAssetAtPath<Texture>(pfile); }
                    probe.customBakedTexture = baked;
                }
                // Warmup discard shot after light/probe switch
                Shoot(camera, s.W, s.H, Path.Combine(output, "warmup_" + curSet + ".png"));
            }

            ShowLod(levels, s.Lod);
            // Switch probe anchor for rear shot
            var anchor = (s.Name == "rear") ? probeB.transform : probeF.transform;
            foreach (var r in levels[s.Lod]) r.probeAnchor = anchor;

            string fname = s.Name + "_" + s.LightSet + "_lod" + s.Lod;
            float redPct = Shoot(camera, s.W, s.H, Path.Combine(output, fname + ".png"));
            shotNames.Add("\"" + fname + "\"");
            if (redPct > 0.05f) redFlags.Add("\"" + fname + "\":" + redPct.ToString("F4", Inv));
        }

        // Collect triangle & material counts per LOD
        var lodStats = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            int tris = levels[i].Sum(r => r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3);
            int submeshes = levels[i].Sum(r => r.sharedMaterials.Length);
            lodStats.Add("{\"lod\":" + i + ",\"tris\":" + tris + ",\"materials\":" + submeshes + "}");
        }

        return "{\"ok\":true,\"model\":\"" + ModelName + "\",\"lods\":[" + string.Join(",", lodStats)
            + "],\"shots\":[" + string.Join(",", shotNames) + "],\"redFlags\":{" + string.Join(",", redFlags) + "}}";
    }

    static List<MeshRenderer>[] LoadLods(Dictionary<string, Material> mats)
    {
        string fbxPath = Root + ModelName + ".fbx";
        var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (importer != null)
        {
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.SaveAndReimport();
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (prefab == null) throw new Exception("FBX not found: " + fbxPath);
        var inst = UnityEngine.Object.Instantiate(prefab);
        // Remove auto-generated LODGroup so manual LOD0/1/2 comparison shots are never culled by distance
        foreach (var lg in inst.GetComponentsInChildren<LODGroup>(true))
            UnityEngine.Object.DestroyImmediate(lg);
        var levels = new[] { new List<MeshRenderer>(), new List<MeshRenderer>(), new List<MeshRenderer>() };

        foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true))
        {
            var srcMats = r.sharedMaterials;
            var dstMats = new Material[srcMats.Length];
            for (int i = 0; i < srcMats.Length; i++)
            {
                string nm = srcMats[i] != null ? srcMats[i].name : "";
                string key = mats.Keys.FirstOrDefault(k => nm.StartsWith(k, StringComparison.OrdinalIgnoreCase)) ?? "Concrete";
                dstMats[i] = mats[key];
            }
            r.sharedMaterials = dstMats;
            int lv = r.name.EndsWith("LOD2") ? 2 : r.name.EndsWith("LOD1") ? 1 : 0;
            levels[lv].Add(r);
        }
        return levels;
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
        p.farClipPlane = 1200f;
        return p;
    }

    static void ApplyLight(string set, Light sun)
    {
        bool dusk = set == "dusk";
        var sky = new Material(Shader.Find("Skybox/Panoramic"));
        sky.SetTexture("_MainTex", Tex("sky_" + set, true, false, true));
        sky.SetFloat("_Exposure", dusk ? 0.98f : 1.22f);
        RenderSettings.skybox = sky;
        RenderSettings.ambientSkyColor = dusk ? new Color(0.28f, 0.30f, 0.42f) : new Color(0.72f, 0.77f, 0.84f);
        RenderSettings.ambientEquatorColor = dusk ? new Color(0.32f, 0.25f, 0.24f) : new Color(0.62f, 0.64f, 0.66f);
        RenderSettings.ambientGroundColor = dusk ? new Color(0.14f, 0.13f, 0.13f) : new Color(0.38f, 0.37f, 0.35f);

        sun.color = dusk ? new Color(1.0f, 0.62f, 0.36f) : new Color(0.98f, 0.97f, 0.95f);
        sun.intensity = dusk ? 1.55f : 1.75f;
        sun.shadowStrength = dusk ? 0.78f : 0.52f;
        sun.transform.rotation = dusk ? Quaternion.Euler(14f, 128f, 0f) : Quaternion.Euler(46f, 145f, 0f);
    }

    static Texture Tex(string stem, bool srgb, bool normal = false, bool hdr = false)
    {
        string path = Root + stem + (hdr ? ".hdr" : ".png");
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
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf);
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

    // Blender Z-up (x, y, z) -> Unity Y-up (-x, z, -y) matching FBX export axis_forward="-Z", axis_up="Y"
    static Vector3 Axes(float x, float y, float z) => new Vector3(-x, z, -y);
}
