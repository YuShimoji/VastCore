// VIM-003: the parts kit (kit_build.py) next to the one-piece model (export.py), same cameras, same sky and sun, glass with baked reflection probes.
// Not part of the game: copied to Assets/_PlateCheck/Editor/ of the shared copy, run in batch mode, taken out again (run_kit.sh).
// Assets/_PlateCheck/kit/ holds both models, the skies and shots.txt: name set(day|dusk) lod models(kit,now) width height focalPx eye(3) forward(3) up(3), Blender axes.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class PlateKitCheck
{
    const string Root = "Assets/_PlateCheck/kit/", Kit = "modern_hall_kit", Now = "modern_hall_slab";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run()
    {
        string output = Environment.GetEnvironmentVariable("PLATE_OUT");
        try { File.WriteAllText(Path.Combine(output, "report.json"), Check(output)); EditorApplication.Exit(0); }
        catch (Exception e) { Debug.LogException(e); File.WriteAllText(Path.Combine(output, "report.json"), "{\"error\":\"failed, see unity.log\"}"); EditorApplication.Exit(1); }
    }

    static string Check(string output)
    {
        ShaderUtil.allowAsyncCompilation = false;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        float[] detail = File.ReadAllText(Root + "detail.txt").Split(' ').Select(F).ToArray();
        var mats = new Dictionary<string, Material>
        {
            ["Wall"] = Lit("Wall", Color.white, 0.22f, 0f), ["Gravel"] = Lit("Gravel", Color.white, 0.05f, 0f), ["Bronze"] = Lit("Bronze", new Color(.060f, .043f, .031f), .62f, .75f),
            ["Coping"] = Lit("Coping", new Color(.42f, .41f, .39f), .55f, .6f), ["Room"] = Lit("Room", new Color(.20f, .19f, .175f), .15f, 0f), ["RoomFloor"] = Lit("RoomFloor", new Color(.08f, .075f, .07f), .4f, 0f),
            ["Lamp"] = Lit("Lamp", new Color(.8f, .7f, .55f), .3f, 0f), ["Glass"] = Glass("Glass", true), ["GlassFar"] = Glass("GlassFar", false), ["Plaza"] = Lit("Plaza", Color.white, .25f, 0f)
        };
        Material wall = mats["Wall"];
        wall.SetTexture("_BaseMap", Tex(Kit + "_Wall_BaseColor", true)); wall.SetTexture("_BumpMap", Tex(Kit + "_Wall_Normal", false, true)); wall.EnableKeyword("_NORMALMAP");
        wall.SetTexture("_DetailAlbedoMap", Tex(Kit + "_Detail_Color", false)); wall.SetTexture("_DetailNormalMap", Tex(Kit + "_Detail_Normal", false, true));
        wall.SetTextureScale("_DetailAlbedoMap", new Vector2(detail[0], detail[1])); wall.SetFloat("_DetailAlbedoMapScale", 1f); wall.SetFloat("_DetailNormalMapScale", .8f); wall.EnableKeyword("_DETAIL_MULX2");
        mats["Gravel"].SetTexture("_BaseMap", Tex(Kit + "_Gravel_BaseColor", true)); mats["Gravel"].SetTexture("_BumpMap", Tex(Kit + "_Gravel_Normal", false, true)); mats["Gravel"].EnableKeyword("_NORMALMAP"); mats["Gravel"].SetTextureScale("_BaseMap", Vector2.one * .4f);
        mats["Plaza"].SetTexture("_BaseMap", Tex(Kit + "_Plaza_BaseColor", true)); mats["Plaza"].SetTextureScale("_BaseMap", Vector2.one * (600f / 2.4f));
        mats["Lamp"].SetColor("_EmissionColor", new Color(1f, .86f, .66f) * 1.6f); mats["Lamp"].EnableKeyword("_EMISSION"); mats["Lamp"].globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        Material now = Lit("Now", Color.white, 1f, 0f);
        now.SetTexture("_BaseMap", Tex(Now + "_BaseColor", true)); now.SetTexture("_BumpMap", Tex(Now + "_Normal", false, true)); now.EnableKeyword("_NORMALMAP");
        Texture mask = Tex(Now + "_Mask", false); now.SetTexture("_MetallicGlossMap", mask); now.EnableKeyword("_METALLICSPECGLOSSMAP"); now.SetTexture("_OcclusionMap", mask); now.EnableKeyword("_OCCLUSIONMAP");

        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane); ground.transform.localScale = Vector3.one * 60; ground.GetComponent<Renderer>().sharedMaterial = mats["Plaza"]; Static(ground);
        var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; RenderSettings.sun = sun; RenderSettings.fog = false; RenderSettings.ambientMode = AmbientMode.Trilight;
        var models = new Dictionary<string, List<Renderer>[]> { ["kit"] = Load(Kit, mats, null), ["now"] = Load(Now, null, now) };
        ReflectionProbe front = Probe("front", Axes(36, -14, 14), Axes(36, -26, 13)), back = Probe("back", Axes(36, 38, 14), Axes(36, 50, 13));
        foreach (var r in models.Values.SelectMany(m => m).SelectMany(l => l)) r.probeAnchor = r.name.EndsWith("glassB") ? back.transform : front.transform;

        var camera = new GameObject("Camera").AddComponent<Camera>(); camera.clearFlags = CameraClearFlags.Skybox; camera.nearClipPlane = .1f; camera.farClipPlane = 3000f; camera.allowHDR = true;
        var entries = File.ReadAllLines(Root + "shots.txt")
            .Where(l => l.Trim().Length > 0)
            .Select(l => l.Split(' '))
            .SelectMany(p => p[3].Split(',').Select(which => (p, which)))
            .OrderBy(e => e.p[1], StringComparer.Ordinal)
            .ThenBy(e => e.which, StringComparer.Ordinal)
            .ToList();

        var shots = new List<string>();
        var redFlags = new List<string>();
        var diagEntries = new List<string>();
        string curSet = "", curLit = "";
        int probeBakes = 0;
        bool diagDone = false;

        foreach (var (p, which) in entries)
        {
            float[] v = p.Skip(4).Select(F).ToArray(); int w = (int)v[0], h = (int)v[1], lod = int.Parse(p[2]);
            camera.fieldOfView = 2f * Mathf.Atan(h / (2f * v[2])) * Mathf.Rad2Deg;
            camera.transform.SetPositionAndRotation(Axes(v[3], v[4], v[5]), Quaternion.LookRotation(Axes(v[6], v[7], v[8]), Axes(v[9], v[10], v[11])));
            if (curSet != p[1])
            {
                curSet = p[1];
                Light(curSet, sun);
            }
            if (curLit != p[1] + which)
            {
                curLit = p[1] + which;
                Show(models, which, 0);
                foreach (var probe in new[] { front, back })
                {
                    string file = Root + "probe_" + probe.name + "_" + curLit + ".exr";
                    if (!Lightmapping.BakeReflectionProbe(probe, file)) throw new Exception("probe not baked: " + file);
                    probeBakes++;
                    Texture baked = AssetDatabase.LoadAssetAtPath<Texture>(file);
                    if (baked == null) { AssetDatabase.ImportAsset(file); baked = AssetDatabase.LoadAssetAtPath<Texture>(file); }
                    if (baked == null) throw new Exception("probe missing " + file);
                    probe.customBakedTexture = baked;
                }
            }
            if (!diagDone && p[0] == "hero" && p[1] == "day" && lod == 0 && which == "kit")
            {
                diagDone = true;
                Show(models, which, lod);
                float r1 = Shoot(camera, w, h, Path.Combine(output, "diag_probe_1st.png"));
                float r2 = Shoot(camera, w, h, Path.Combine(output, "diag_probe_2nd.png"));
                diagEntries.Add("\"probe1stRedPct\":" + r1.ToString("F4", Inv));
                diagEntries.Add("\"probe2ndRedPct\":" + r2.ToString("F4", Inv));
                if (r1 > 0.05f || r2 > 0.05f)
                {
                    front.enabled = false; back.enabled = false;
                    float rNoProbe = Shoot(camera, w, h, Path.Combine(output, "diag_no_probe.png"));
                    diagEntries.Add("\"noProbeRedPct\":" + rNoProbe.ToString("F4", Inv));
                    front.enabled = true; back.enabled = true;
                    // Test DynamicGI.UpdateEnvironment() + re-render
                    DynamicGI.UpdateEnvironment();
                    float rAfterGI = Shoot(camera, w, h, Path.Combine(output, "diag_after_gi.png"));
                    diagEntries.Add("\"afterGiRedPct\":" + rAfterGI.ToString("F4", Inv));
                }
            }
            Show(models, which, lod); string name = p[0] + "_" + p[1] + "_lod" + lod + "_" + which;
            float redPct = Shoot(camera, w, h, Path.Combine(output, name + ".png"));
            shots.Add("\"" + name + "\"");
            if (redPct > 0.05f) redFlags.Add("\"" + name + "\":" + redPct.ToString("F4", Inv));
        }
        string levels = string.Join(",", models.Select(m => "\"" + m.Key + "\":[" + string.Join(",", m.Value.Select(l => "{\"triangles\":" + l.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3) + ",\"vertices\":" + l.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.vertexCount)
            + ",\"renderers\":" + l.Count + ",\"drawsPerPass\":" + l.Sum(r => r.GetComponent<MeshFilter>().sharedMesh.subMeshCount) + "}")) + "]"));
        Bounds b = models["kit"][0][0].bounds; foreach (var r in models["kit"][0]) b.Encapsulate(r.bounds);
        return "{\"pipeline\":\"" + GraphicsSettings.currentRenderPipeline.name + "\",\"kitSizeM\":\"" + b.size.ToString("F3", Inv) + "\",\"glassSupported\":" + (mats["Glass"].shader.isSupported ? "true" : "false")
            + ",\"probeBakes\":" + probeBakes + ",\"redDiag\":{" + string.Join(",", diagEntries) + "},\"redShots\":{" + string.Join(",", redFlags) + "},\"levels\":{" + levels + "},\"shots\":[" + string.Join(",", shots) + "]}";
    }

    static List<Renderer>[] Load(string id, Dictionary<string, Material> slots, Material single)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(Root + id + ".fbx"); importer.importNormals = ModelImporterNormals.Import; importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.materialImportMode = single != null ? ModelImporterMaterialImportMode.None : ModelImporterMaterialImportMode.ImportViaMaterialDescription; importer.importAnimation = importer.importCameras = importer.importLights = false; importer.SaveAndReimport();
        var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Root + id + ".fbx")); go.name = id;
        foreach (var g in go.GetComponentsInChildren<LODGroup>()) UnityEngine.Object.DestroyImmediate(g);
        var levels = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
        foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.sharedMaterials = single != null ? new[] { single } : r.sharedMaterials.Select(m => slots[m.name]).ToArray();
            levels[single != null ? r.name[r.name.Length - 1] - '0' : r.name[1] - '0'].Add(r); Static(r.gameObject);
        }
        return levels;
    }

    static void Show(Dictionary<string, List<Renderer>[]> models, string which, int lod)
    {
        foreach (var m in models) for (int i = 0; i < 3; i++) foreach (var r in m.Value[i]) r.enabled = m.Key == which && i == lod;
    }

    static void Light(string set, Light sun)
    {
        float[] v = File.ReadAllLines(Root + "light.txt").First(l => l.StartsWith(set + " ")).Split(' ').Skip(1).Select(F).ToArray(); // to-sun(3) intensity colour(3) sky(3) equator(3) ground(3)
        sun.transform.rotation = Quaternion.LookRotation(-Axes(v[0], v[1], v[2])); sun.intensity = v[3]; sun.color = Srgb(v, 4); sun.shadowStrength = set == "day" ? .7f : 1f;
        RenderSettings.ambientSkyColor = Srgb(v, 7); RenderSettings.ambientEquatorColor = Srgb(v, 10); RenderSettings.ambientGroundColor = Srgb(v, 13);
        string file = Root + "sky_" + set + ".hdr"; var importer = (TextureImporter)AssetImporter.GetAtPath(file); importer.mipmapEnabled = false; importer.wrapModeU = TextureWrapMode.Repeat; importer.wrapModeV = TextureWrapMode.Clamp; importer.maxTextureSize = 2048; importer.SaveAndReimport();
        var sky = new Material(Shader.Find("Skybox/Panoramic")); sky.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(file)); RenderSettings.skybox = sky;
    }

    static ReflectionProbe Probe(string name, Vector3 at, Vector3 centre)
    {
        var p = new GameObject(name).AddComponent<ReflectionProbe>(); p.transform.position = at; p.center = centre - at; p.size = new Vector3(120, 60, 64); p.mode = ReflectionProbeMode.Custom;
        p.resolution = 1024; p.hdr = true; p.nearClipPlane = .3f; p.farClipPlane = 2000f; p.clearFlags = ReflectionProbeClearFlags.Skybox; return p;
    }

    static Material Lit(string name, Color linear, float smooth, float metal)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name }; m.SetColor("_BaseColor", linear.gamma); m.SetFloat("_Smoothness", smooth); m.SetFloat("_Metallic", metal); return m;
    }

    static Material Glass(string name, bool clear)
    {   // solar-control glass: specular workflow, strong slightly blue mirror; the near one lets a dim room through,
        // while the opaque far glass raises its linear base colour to match the room contribution seen through LOD0.
        Color baseLinear = clear ? new Color(.010f, .016f, .022f, .66f) : new Color(.048f, .052f, .052f, 1f);
        Material m = Lit(name, baseLinear, .985f, 0f); Color c = m.GetColor("_BaseColor"); c.a = clear ? .66f : 1f; m.SetColor("_BaseColor", c);
        m.SetFloat("_WorkflowMode", 0f); m.EnableKeyword("_SPECULAR_SETUP"); m.SetColor("_SpecColor", new Color(.135f, .18f, .225f).gamma);
        if (!clear) return m;
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 1f); m.SetOverrideTag("RenderType", "Transparent"); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
        foreach (string k in new[] { "_SrcBlend", "_SrcBlendAlpha" }) m.SetFloat(k, (float)BlendMode.One); foreach (string k in new[] { "_DstBlend", "_DstBlendAlpha" }) m.SetFloat(k, (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f); m.renderQueue = (int)RenderQueue.Transparent; m.SetShaderPassEnabled("DepthOnly", false); m.SetShaderPassEnabled("ShadowCaster", false); return m;
    }

    static Texture2D Tex(string name, bool colour, bool normal = false)
    {
        string path = Root + name + ".png"; var i = (TextureImporter)AssetImporter.GetAtPath(path); i.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default; i.sRGBTexture = colour; i.maxTextureSize = 4096; i.anisoLevel = 8;
        i.textureCompression = TextureImporterCompression.CompressedHQ; i.SaveAndReimport(); return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void Static(GameObject g) => GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.ReflectionProbeStatic);
    static float F(string s) => float.Parse(s, Inv);
    static Color Srgb(float[] v, int i) => new Color(v[i], v[i + 1], v[i + 2]).gamma;
    static Vector3 Axes(float x, float y, float z) => new Vector3(-x, z, -y); // Blender (Z up) through FBX to Unity (Y up)

    static float Shoot(Camera camera, int w, int h, string path)
    {   // 2x2 supersampling, so edges do not depend on the project's anti-aliasing setting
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
