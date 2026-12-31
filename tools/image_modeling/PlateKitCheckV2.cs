// VIM-003 kit_v2 Unity verification harness:
// - Custom URP Forward+ shaders: VastCore/KitWallPBR (MaskMap + Stochastic Anti-Tiling + World-space Weathering)
//   and VastCore/KitArchGlass (Fresnel + Box-Projected ReflectionProbe + Tempered Glass Waviness + Unified Interior Mapping LOD0/1/2)
// - ReflectionProbe.boxProjection = true with plaza-grounded finite box bounds
// - DynamicGI.UpdateEnvironment() + warmup discard shot check on every light switch (day/dusk)
// - Logs probe settings, draw calls, tris, redPct (warmup + all shots), and shader support in report.json
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class PlateKitCheckV2
{
    const string Root = "Assets/_PlateCheck/kit/", Kit = "modern_hall_kit_v2";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run()
    {
        string output = Environment.GetEnvironmentVariable("PLATE_OUT");
        try { File.WriteAllText(Path.Combine(output, "report.json"), Check(output)); EditorApplication.Exit(0); }
        catch (Exception e) { Debug.LogException(e); File.WriteAllText(Path.Combine(output, "report.json"), "{\"error\":\"" + e.Message.Replace("\"", "'").Replace("\n", " ") + "\"}"); EditorApplication.Exit(1); }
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

        // Wall material (custom PBR + stochastic anti-tiling + macro weathering)
        var wall = new Material(wallShader) { name = "Wall" };
        wall.SetTexture("_BaseMap", Tex(Kit + "_Wall_BaseColor", true));
        wall.SetTexture("_BumpMap", Tex(Kit + "_Wall_Normal", false, true));
        wall.SetTexture("_MaskMap", Tex(Kit + "_Wall_MaskMap", false));
        wall.SetTexture("_DetailAlbedoMap", Tex(Kit + "_Detail_Color", false));
        wall.SetTexture("_DetailNormalMap", Tex(Kit + "_Detail_Normal", false, true));
        wall.SetTexture("_DetailMaskMap", Tex(Kit + "_Detail_MaskMap", false));
        wall.SetVector("_DetailTileM", new Vector4(1.1f, 0.55f, 0.27f, 0.85f));
        wall.SetFloat("_DetailAlbedoStrength", 0.45f);
        wall.SetFloat("_DetailNormalStrength", 0.65f);
        wall.SetFloat("_WallNormalScale", 0.72f);
        wall.SetFloat("_WeatheringStrength", 1.0f);
        wall.SetFloat("_UseStochastic", 1.0f);
        wall.SetFloat("_BuildingHeight", 26.0f);
        wall.SetVector("_SillHeights", new Vector4(11.0f, 18.3f, 26.0f, 0.0f));
        wall.SetVector("_PortalBoundsX", new Vector4(-52.0f, -20.0f, -24.0f, 9.0f));

        // Trim Sheet (Bronze + Coping merged -> 1 material slot!)
        var trim = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "MetalTrim" };
        trim.SetColor("_BaseColor", Color.white);
        trim.SetTexture("_BaseMap", Tex(Kit + "_Trim_BaseColor", true));
        Texture trimMask = Tex(Kit + "_Trim_MaskMap", false);
        trim.SetTexture("_MetallicGlossMap", trimMask);
        trim.EnableKeyword("_METALLICSPECGLOSSMAP");
        trim.SetFloat("_SmoothnessTextureChannel", 0f); // Alpha = Smoothness
        trim.SetFloat("_Smoothness", 1.0f);
        trim.SetFloat("_Metallic", 1.0f);
        trim.SetTexture("_OcclusionMap", trimMask);
        trim.EnableKeyword("_OCCLUSIONMAP");

        // Gravel (TQ101 seam fixed + MaskMap AO/Roughness)
        var gravel = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Gravel" };
        gravel.SetColor("_BaseColor", Color.white);
        gravel.SetTexture("_BaseMap", Tex(Kit + "_Gravel_BaseColor", true));
        gravel.SetTexture("_BumpMap", Tex(Kit + "_Gravel_Normal", false, true));
        gravel.EnableKeyword("_NORMALMAP");
        Texture gravMask = Tex(Kit + "_Gravel_MaskMap", false);
        gravel.SetTexture("_MetallicGlossMap", gravMask);
        gravel.EnableKeyword("_METALLICSPECGLOSSMAP");
        gravel.SetFloat("_Smoothness", 1.0f);
        gravel.SetTexture("_OcclusionMap", gravMask);
        gravel.EnableKeyword("_OCCLUSIONMAP");
        gravel.SetTextureScale("_BaseMap", Vector2.one * 0.4f);

        // Plaza granite slabs (flamed matte granite: warm neutral matching hero.jpg, avoids sky-blue sheen)
        var plaza = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Plaza" };
        plaza.SetColor("_BaseColor", new Color(1.04f, 1.00f, 0.94f));
        plaza.SetTexture("_BaseMap", Tex(Kit + "_Plaza_BaseColor", true));
        Texture plazaMask = Tex(Kit + "_Plaza_MaskMap", false);
        plaza.SetTexture("_MetallicGlossMap", plazaMask);
        plaza.EnableKeyword("_METALLICSPECGLOSSMAP");
        plaza.SetFloat("_Smoothness", 0.25f);
        plaza.SetTexture("_OcclusionMap", plazaMask);
        plaza.EnableKeyword("_OCCLUSIONMAP");
        plaza.SetTextureScale("_BaseMap", Vector2.one * (600f / 2.4f));

        // Unified Solar-Control Glass + Interior Mapping shader across ALL LODs
        var glass = new Material(glassShader) { name = "Glass" };

        var mats = new Dictionary<string, Material>
        {
            ["Wall"] = wall,
            ["MetalTrim"] = trim,
            ["Gravel"] = gravel,
            ["Glass"] = glass,
            ["Plaza"] = plaza,
        };

        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.transform.localScale = Vector3.one * 60f;
        ground.GetComponent<Renderer>().sharedMaterial = plaza;
        Static(ground);

        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;

        var levels = Load(Kit, mats);

        // Finite box-projected ReflectionProbes sitting over plaza floor (y = 0) and enclosing front/back glass!
        // Blender (x,y,z) -> Unity (-x, z, -y): building spans x=[-72,0], y=[0,26], z=[-24,0].
        // Front glass is at z ≈ -0.33 looking toward +Z; back glass is at z ≈ -23.67 looking toward -Z.
        ReflectionProbe front = Probe("front", Axes(36, -14, 13), Axes(36, -32, 26), new Vector3(136f, 52f, 68f));
        ReflectionProbe back = Probe("back", Axes(36, 38, 13), Axes(36, 56, 26), new Vector3(136f, 52f, 68f));
        foreach (var r in levels.SelectMany(l => l))
        {
            r.probeAnchor = r.name.EndsWith("glassB") ? back.transform : front.transform;
            r.reflectionProbeUsage = ReflectionProbeUsage.Simple;
        }

        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 3000f;
        camera.allowHDR = true;

        var entries = File.ReadAllLines(Root + "shots.txt")
            .Where(l => l.Trim().Length > 0)
            .Select(l => l.Split(' '))
            .OrderBy(p => p[1], StringComparer.Ordinal)
            .ToList();

        var shots = new List<string>();
        var redFlags = new List<string>();
        var warmupRed = new List<string>();
        string curSet = "";
        int probeBakes = 0;

        foreach (var p in entries)
        {
            float[] v = p.Skip(4).Select(F).ToArray();
            int w = (int)v[0], h = (int)v[1], lod = int.Parse(p[2]);
            string set = p[1];
            camera.fieldOfView = 2f * Mathf.Atan(h / (2f * v[2])) * Mathf.Rad2Deg;
            camera.transform.SetPositionAndRotation(Axes(v[3], v[4], v[5]), Quaternion.LookRotation(Axes(v[6], v[7], v[8]), Axes(v[9], v[10], v[11])));

            if (curSet != set)
            {
                curSet = set;
                Light(curSet, sun);
                glass.SetFloat("_IsDusk", curSet == "dusk" ? 1.0f : 0.0f);
                DynamicGI.UpdateEnvironment();
                Show(levels, 0);
                foreach (var probe in new[] { front, back })
                {
                    string file = Root + "probe_" + probe.name + "_" + curSet + ".exr";
                    if (!Lightmapping.BakeReflectionProbe(probe, file)) throw new Exception("probe not baked: " + file);
                    probeBakes++;
                    Texture baked = AssetDatabase.LoadAssetAtPath<Texture>(file);
                    if (baked == null) { AssetDatabase.ImportAsset(file); baked = AssetDatabase.LoadAssetAtPath<Texture>(file); }
                    if (baked == null) throw new Exception("probe missing " + file);
                    probe.customBakedTexture = baked;
                }
                // Warmup discard shot right after light & probe switch
                float rw = Shoot(camera, w, h, Path.Combine(output, "warmup_" + curSet + ".png"));
                warmupRed.Add("\"" + curSet + "\":" + rw.ToString("F4", Inv));
            }

            Show(levels, lod);
            string name = p[0] + "_" + set + "_lod" + lod + "_kit_v2";
            float redPct = Shoot(camera, w, h, Path.Combine(output, name + ".png"));
            shots.Add("\"" + name + "\"");
            if (redPct > 0.05f) redFlags.Add("\"" + name + "\":" + redPct.ToString("F4", Inv));
        }

        // Also shoot an A/B toggle comparison at 2 m wall distance with stochastic OFF vs ON (same light/camera!)
        var wallRow = entries.First(p => p[0] == "wall" && p[1] == "day" && p[2] == "0");
        float[] wv = wallRow.Skip(4).Select(F).ToArray();
        Light("day", sun);
        glass.SetFloat("_IsDusk", 0.0f);
        DynamicGI.UpdateEnvironment();
        camera.fieldOfView = 2f * Mathf.Atan(wv[1] / (2f * wv[2])) * Mathf.Rad2Deg;
        camera.transform.SetPositionAndRotation(Axes(wv[3], wv[4], wv[5]), Quaternion.LookRotation(Axes(wv[6], wv[7], wv[8]), Axes(wv[9], wv[10], wv[11])));
        Show(levels, 0);
        wall.SetFloat("_UseStochastic", 0.0f);
        wall.SetFloat("_WeatheringStrength", 0.0f);
        Shoot(camera, (int)wv[0], (int)wv[1], Path.Combine(output, "ab_wall_no_stochastic.png"));
        wall.SetFloat("_UseStochastic", 1.0f);
        wall.SetFloat("_WeatheringStrength", 1.0f);

        string lodJson = string.Join(",", levels.Select(l =>
            "{\"triangles\":" + l.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3)
            + ",\"vertices\":" + l.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.vertexCount)
            + ",\"renderers\":" + l.Count
            + ",\"drawsPerPass\":" + l.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.subMeshCount) + "}"));

        Bounds b = levels[0][0].bounds;
        foreach (var r in levels[0]) b.Encapsulate(r.bounds);

        return "{"
            + "\"pipeline\":\"" + GraphicsSettings.currentRenderPipeline.name + "\","
            + "\"kitSizeM\":\"" + b.size.ToString("F3", Inv) + "\","
            + "\"wallShaderSupported\":" + (wallShader.isSupported ? "true" : "false") + ","
            + "\"glassShaderSupported\":" + (glassShader.isSupported ? "true" : "false") + ","
            + "\"probeBoxProjection\":" + (front.boxProjection && back.boxProjection ? "true" : "false") + ","
            + "\"probeFrontBounds\":\"" + front.bounds.ToString("F2") + "\","
            + "\"probeBackBounds\":\"" + back.bounds.ToString("F2") + "\","
            + "\"probeBakes\":" + probeBakes + ","
            + "\"warmupRedPct\":{" + string.Join(",", warmupRed) + "},"
            + "\"redShots\":{" + string.Join(",", redFlags) + "},"
            + "\"levels\":[" + lodJson + "],"
            + "\"shots\":[" + string.Join(",", shots) + "]"
            + "}";
    }

    static List<Renderer>[] Load(string id, Dictionary<string, Material> slots)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(Root + id + ".fbx");
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        importer.importAnimation = importer.importCameras = importer.importLights = false;
        importer.SaveAndReimport();

        var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Root + id + ".fbx"));
        go.name = id;
        foreach (var g in go.GetComponentsInChildren<LODGroup>()) UnityEngine.Object.DestroyImmediate(g);
        var levels = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
        foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.sharedMaterials = r.sharedMaterials.Select(m => slots.ContainsKey(m.name) ? slots[m.name] : throw new Exception("Unknown material slot: " + m.name)).ToArray();
            levels[r.name[1] - '0'].Add(r);
            Static(r.gameObject);
        }
        return levels;
    }

    static void Show(List<Renderer>[] levels, int lod)
    {
        for (int i = 0; i < 3; i++)
            foreach (var r in levels[i])
                r.enabled = (i == lod);
    }

    static void Light(string set, Light sun)
    {
        float[] v = File.ReadAllLines(Root + "light.txt").First(l => l.StartsWith(set + " ")).Split(' ').Skip(1).Select(F).ToArray();
        sun.transform.rotation = Quaternion.LookRotation(-Axes(v[0], v[1], v[2]));
        sun.intensity = v[3];
        sun.color = Srgb(v, 4);
        sun.shadowStrength = set == "day" ? 0.7f : 1.0f;
        RenderSettings.ambientSkyColor = Srgb(v, 7);
        RenderSettings.ambientEquatorColor = Srgb(v, 10);
        RenderSettings.ambientGroundColor = Srgb(v, 13);
        string file = Root + "sky_" + set + ".hdr";
        var importer = (TextureImporter)AssetImporter.GetAtPath(file);
        importer.mipmapEnabled = false;
        importer.wrapModeU = TextureWrapMode.Repeat;
        importer.wrapModeV = TextureWrapMode.Clamp;
        importer.maxTextureSize = 2048;
        importer.SaveAndReimport();
        var sky = new Material(Shader.Find("Skybox/Panoramic"));
        sky.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(file));
        RenderSettings.skybox = sky;
    }

    static ReflectionProbe Probe(string name, Vector3 at, Vector3 centre, Vector3 size)
    {
        var p = new GameObject(name).AddComponent<ReflectionProbe>();
        p.transform.position = at;
        p.center = centre - at;
        p.size = size;
        p.boxProjection = true;
        p.mode = ReflectionProbeMode.Custom;
        p.resolution = 1024;
        p.hdr = true;
        p.nearClipPlane = 0.3f;
        p.farClipPlane = 2000f;
        p.clearFlags = ReflectionProbeClearFlags.Skybox;
        return p;
    }

    static Texture2D Tex(string name, bool colour, bool normal = false)
    {
        string path = Root + name + ".png";
        var i = (TextureImporter)AssetImporter.GetAtPath(path);
        i.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        i.sRGBTexture = colour;
        i.maxTextureSize = 4096;
        i.anisoLevel = 8;
        i.textureCompression = TextureImporterCompression.CompressedHQ;
        i.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void Static(GameObject g) => GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.ReflectionProbeStatic);
    static float F(string s) => float.Parse(s, Inv);
    static Color Srgb(float[] v, int i) => new Color(v[i], v[i + 1], v[i + 2]).gamma;
    static Vector3 Axes(float x, float y, float z) => new Vector3(-x, z, -y);

    static float Shoot(Camera camera, int w, int h, string path)
    {
        var before = RenderTexture.active;
        var big = new RenderTexture(w * 2, h * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var small = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        big.filterMode = FilterMode.Bilinear;
        Texture2D picture = null;
        try
        {
            camera.aspect = (float)w / h;
            RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = big });
            Graphics.Blit(big, small);
            RenderTexture.active = small;
            picture = new Texture2D(w, h, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            picture.Apply();
            File.WriteAllBytes(path, picture.EncodeToPNG());
            Color32[] px = picture.GetPixels32();
            int red = 0;
            for (int i = 0; i < px.Length; i++)
                if (px[i].r > 150 && px[i].r - px[i].g > 60 && px[i].r - px[i].b > 60) red++;
            return 100f * red / px.Length;
        }
        finally
        {
            RenderTexture.active = before;
            if (picture != null) UnityEngine.Object.DestroyImmediate(picture);
            big.Release();
            small.Release();
        }
    }
}
