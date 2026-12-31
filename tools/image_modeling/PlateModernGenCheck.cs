// VIM-003 (3) Parametric Modern Architecture Catalog Unity verification harness:
// Loads all generated models from shots_manifest.txt and shoots Day Hero, Day Close, Dusk Hero, LOD1, LOD2
// for every building under unified URP Forward+ shaders (KitWallPBR + sloped-safe KitArchGlass).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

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
        Shader glassShader = Shader.Find("VastCore/KitArchGlass");
        if (wallShader == null) throw new Exception("Shader not found: VastCore/KitWallPBR");
        if (glassShader == null) throw new Exception("Shader not found: VastCore/KitArchGlass");

        var concrete = new Material(wallShader) { name = "Concrete" };
        concrete.SetTexture("_BaseMap", Tex("modern_Concrete_BaseColor", true));
        concrete.SetTexture("_BumpMap", Tex(KitPrefix + "_Wall_Normal", false, true));
        concrete.SetTexture("_MaskMap", Tex("modern_Concrete_MaskMap", false));
        concrete.SetTexture("_DetailAlbedoMap", Tex(KitPrefix + "_Detail_Color", false));
        concrete.SetTexture("_DetailNormalMap", Tex(KitPrefix + "_Detail_Normal", false, true));
        concrete.SetTexture("_DetailMaskMap", Tex(KitPrefix + "_Detail_MaskMap", false));
        concrete.SetVector("_DetailTileM", new Vector4(1.4f, 0.7f, 0.35f, 0.85f));
        concrete.SetFloat("_DetailAlbedoStrength", 0.25f);
        concrete.SetFloat("_DetailNormalStrength", 0.35f);
        concrete.SetFloat("_WallNormalScale", 0.14f);
        concrete.SetColor("_BaseColorTint", new Color(1.02f, 1.01f, 0.99f, 1f));
        concrete.SetFloat("_WeatheringStrength", 0.25f);
        concrete.SetFloat("_UseStochastic", 1.0f);
        concrete.SetFloat("_BuildingHeight", 28.0f);
        concrete.SetVector("_SillHeights", new Vector4(6.0f, 14.0f, 28.0f, 0.0f));
        concrete.SetVector("_PortalBoundsX", new Vector4(-22.0f, 22.0f, -24.0f, 11.0f));

        // Roof deck: minimal normal scale so overhead views stay clean without concrete grid artifacts
        var roof = new Material(concrete) { name = "Roof" };
        roof.SetFloat("_WallNormalScale", 0.04f);
        roof.SetFloat("_DetailNormalStrength", 0.18f);
        roof.SetColor("_BaseColorTint", new Color(0.96f, 0.95f, 0.93f, 1f));
        roof.SetFloat("_WeatheringStrength", 0.18f);

        var aluminum = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Aluminum" };
        aluminum.SetColor("_BaseColor", new Color(0.95f, 0.96f, 0.98f, 1f));
        aluminum.SetTexture("_BaseMap", Tex("modern_Aluminum_BaseColor", true));
        Texture aluMask = Tex("modern_Aluminum_MaskMap", false);
        aluminum.SetTexture("_MetallicGlossMap", aluMask);
        aluminum.EnableKeyword("_METALLICSPECGLOSSMAP");
        aluminum.SetFloat("_SmoothnessTextureChannel", 0f);
        aluminum.SetFloat("_Smoothness", 0.74f);
        aluminum.SetFloat("_Metallic", 0.46f);
        aluminum.SetTexture("_OcclusionMap", aluMask);
        aluminum.EnableKeyword("_OCCLUSIONMAP");

        var mullion = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Mullion" };
        mullion.SetColor("_BaseColor", new Color(0.08f, 0.09f, 0.105f, 1f));
        mullion.SetFloat("_Metallic", 0.78f);
        mullion.SetFloat("_Smoothness", 0.62f);

        var glass = new Material(glassShader) { name = "Glass" };
        glass.SetColor("_GlassTint", new Color(0.085f, 0.135f, 0.175f, 1f));
        glass.SetColor("_ReflectTint", new Color(1.04f, 1.10f, 1.20f, 1f));
        glass.SetFloat("_F0", 0.30f);
        glass.SetFloat("_FresnelMax", 0.96f);
        glass.SetFloat("_FresnelPower", 3.0f);
        glass.SetFloat("_InteriorDepth", 1.85f);
        glass.SetFloat("_InteriorBrightness", 1.25f);
        glass.SetFloat("_LampStrength", 0.85f);

        var plaza = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Plaza" };
        plaza.SetColor("_BaseColor", new Color(1.04f, 1.01f, 0.96f, 1f));
        plaza.SetTexture("_BaseMap", Tex(KitPrefix + "_Plaza_BaseColor", true));
        Texture plazaMask = Tex(KitPrefix + "_Plaza_MaskMap", false);
        plaza.SetTexture("_MetallicGlossMap", plazaMask);
        plaza.EnableKeyword("_METALLICSPECGLOSSMAP");
        plaza.SetFloat("_Smoothness", 0.22f);
        plaza.SetTexture("_OcclusionMap", plazaMask);
        plaza.EnableKeyword("_OCCLUSIONMAP");
        plaza.SetTextureScale("_BaseMap", Vector2.one * (600f / 2.4f));

        var timber = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Timber" };
        timber.SetColor("_BaseColor", Color.white);
        timber.SetTexture("_BaseMap", Tex("modern_Timber_BaseColor", true));
        Texture timMask = Tex("modern_Timber_MaskMap", false);
        timber.SetTexture("_MetallicGlossMap", timMask);
        timber.EnableKeyword("_METALLICSPECGLOSSMAP");
        timber.SetFloat("_Smoothness", 0.36f);
        timber.SetFloat("_Metallic", 0.08f);
        timber.SetTexture("_OcclusionMap", timMask);
        timber.EnableKeyword("_OCCLUSIONMAP");

        var foliage = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Foliage" };
        foliage.SetColor("_BaseColor", Color.white);
        foliage.SetTexture("_BaseMap", Tex("modern_Foliage_BaseColor", true));
        Texture folMask = Tex("modern_Foliage_MaskMap", false);
        foliage.SetTexture("_MetallicGlossMap", folMask);
        foliage.EnableKeyword("_METALLICSPECGLOSSMAP");
        foliage.SetFloat("_Smoothness", 0.16f);
        foliage.SetFloat("_Metallic", 0.0f);
        foliage.SetTexture("_OcclusionMap", folMask);
        foliage.EnableKeyword("_OCCLUSIONMAP");

        var mats = new Dictionary<string, Material>
        {
            ["Concrete"] = concrete,
            ["Roof"] = roof,
            ["Aluminum"] = aluminum,
            ["Mullion"] = mullion,
            ["Glass"] = glass,
            ["Plaza"] = plaza,
            ["Timber"] = timber,
            ["Foliage"] = foliage,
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

        var probe = MakeProbe("main", Axes(0, -45, 22), new Vector3(240f, 140f, 180f));
        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.nearClipPlane = 0.2f;
        camera.farClipPlane = 3000f;
        camera.allowHDR = true;

        // Read model list: id hx hy hz tx ty tz cx cy cz ctx cty ctz
        var lines = File.ReadAllLines(Root + "models_list.txt")
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Split(' '))
            .ToList();

        // Bake day & dusk probes once against clean plaza + sky
        var bakedProbes = new Dictionary<string, Texture>();
        foreach (var lset in new[] { "day", "dusk" })
        {
            ApplyLight(lset, sun);
            DynamicGI.UpdateEnvironment();
            string pfile = Root + "probe_" + lset + ".exr";
            if (!Lightmapping.BakeReflectionProbe(probe, pfile)) throw new Exception("probe bake failed: " + pfile);
            Texture baked = AssetDatabase.LoadAssetAtPath<Texture>(pfile);
            if (baked == null) { AssetDatabase.ImportAsset(pfile); baked = AssetDatabase.LoadAssetAtPath<Texture>(pfile); }
            bakedProbes[lset] = baked;
        }

        var modelReports = new List<string>();
        var redFlags = new List<string>();
        string curSet = "";

        foreach (var parts in lines)
        {
            string id = parts[0];
            float[] v = parts.Skip(1).Select(s => float.Parse(s, Inv)).ToArray();
            Vector3 heroPos = Axes(v[0], v[1], v[2]);
            Vector3 heroTgt = Axes(v[3], v[4], v[5]);
            Vector3 closePos = Axes(v[6], v[7], v[8]);
            Vector3 closeTgt = Axes(v[9], v[10], v[11]);

            var (inst, levels) = LoadLods(id, mats, probe.transform);

            var shots = new[]
            {
                ("hero_day_lod0",  "day",  0, heroPos,  heroTgt,  42f),
                ("close_day_lod0", "day",  0, closePos, closeTgt, 38f),
                ("hero_day_lod1",  "day",  1, heroPos,  heroTgt,  42f),
                ("hero_day_lod2",  "day",  2, heroPos,  heroTgt,  42f),
                ("hero_dusk_lod0", "dusk", 0, heroPos,  heroTgt,  42f),
            };

            foreach (var (sname, lset, lod, pos, tgt, fov) in shots)
            {
                camera.fieldOfView = fov;
                camera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation((tgt - pos).normalized, Vector3.up));
                if (curSet != lset)
                {
                    curSet = lset;
                    ApplyLight(curSet, sun);
                    glass.SetFloat("_IsDusk", curSet == "dusk" ? 1.0f : 0.0f);
                    probe.customBakedTexture = bakedProbes[curSet];
                    DynamicGI.UpdateEnvironment();
                    ShowLod(levels, 0);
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
            modelReports.Add("{\"id\":\"" + id + "\",\"lods\":[" + string.Join(",", lodsJson) + "]}");
            UnityEngine.Object.DestroyImmediate(inst);
        }

        return "{\"ok\":true,\"models\":[" + string.Join(",", modelReports)
            + "],\"redFlags\":{" + string.Join(",", redFlags) + "}}";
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
        sky.SetFloat("_Exposure", dusk ? 0.98f : 1.12f);
        RenderSettings.skybox = sky;
        RenderSettings.ambientSkyColor = dusk ? new Color(0.28f, 0.30f, 0.42f) : new Color(0.70f, 0.75f, 0.82f);
        RenderSettings.ambientEquatorColor = dusk ? new Color(0.32f, 0.25f, 0.24f) : new Color(0.60f, 0.62f, 0.64f);
        RenderSettings.ambientGroundColor = dusk ? new Color(0.14f, 0.13f, 0.13f) : new Color(0.36f, 0.35f, 0.33f);
        sun.color = dusk ? new Color(1.0f, 0.62f, 0.36f) : new Color(0.98f, 0.97f, 0.95f);
        sun.intensity = dusk ? 1.55f : 1.65f;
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

    static Vector3 Axes(float x, float y, float z) => new Vector3(-x, z, -y);
}
