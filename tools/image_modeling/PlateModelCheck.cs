// Loads the models made by tools/image_modeling into Unity and looks at them through the solved plate cameras.
// Not part of the game: copy it next to the models (Assets/_PlateCheck/Editor/), run it in batch mode, take the folder out again.
//   Unity -batchmode -projectPath <copy> -executeMethod PlateModelCheck.Run -quit    (PLATE_OUT = folder for report.json and pictures)
// Folder per model: Assets/_PlateCheck/<id>/ with <id>.fbx, <id>_BaseColor|Normal|Mask.png and cameras.txt
// (one line per view: name width height focalPx eye(3) forward(3) up(3), Blender axes, metres).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class PlateModelCheck
{
    const string Root = "Assets/_PlateCheck";

    public static void Run()
    {
        string output = Environment.GetEnvironmentVariable("PLATE_OUT");
        var lines = new List<string>();
        bool ok = true;
        foreach (string folder in AssetDatabase.GetSubFolders(Root).Where(f => !f.EndsWith("/Editor")))
        {
            try { lines.Add(Check(folder, output)); }
            catch (Exception e) { ok = false; lines.Add("{\"id\":\"" + Path.GetFileName(folder) + "\",\"error\":\"" + e.Message.Replace("\"", "'").Replace("\\", "/") + "\"}"); Debug.LogException(e); }
        }
        File.WriteAllText(Path.Combine(output, "report.json"), "[\n" + string.Join(",\n", lines) + "\n]\n", new UTF8Encoding(false));
        EditorApplication.Exit(ok ? 0 : 1);
    }

    static string Check(string folder, string output)
    {
        string id = Path.GetFileName(folder), stem = folder + "/" + id;
        Texture2D colour = Texture(stem + "_BaseColor.png", TextureImporterType.Default, true);
        Texture2D normal = Texture(stem + "_Normal.png", TextureImporterType.NormalMap, false);
        Texture2D mask = Texture(stem + "_Mask.png", TextureImporterType.Default, false);
        var importer = (ModelImporter)AssetImporter.GetAtPath(stem + ".fbx");
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.importAnimation = importer.importCameras = importer.importLights = false;
        importer.SaveAndReimport();

        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetTexture("_BaseMap", colour);
        material.SetTexture("_BumpMap", normal); material.EnableKeyword("_NORMALMAP");
        material.SetTexture("_MetallicGlossMap", mask); material.EnableKeyword("_METALLICSPECGLOSSMAP");
        material.SetTexture("_OcclusionMap", mask); material.EnableKeyword("_OCCLUSIONMAP");
        material.SetFloat("_Smoothness", 1f);
        AssetDatabase.CreateAsset(material, stem + ".mat");

        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.55f, 0.57f, 0.6f);
        RenderSettings.fog = false;
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.1f; sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.LookRotation(Axes(0.45f, 0.75f, -0.75f));

        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(stem + ".fbx"));
        var renderers = model.GetComponentsInChildren<MeshRenderer>();
        foreach (var r in renderers) r.sharedMaterial = material;
        var group = model.GetComponentInChildren<LODGroup>();
        var levels = renderers.OrderBy(r => r.name).Select(r =>
        {
            Mesh m = r.GetComponent<MeshFilter>().sharedMesh;
            return "{\"name\":\"" + r.name + "\",\"triangles\":" + m.triangles.Length / 3 + ",\"uv\":" + Flag(m.uv.Length == m.vertexCount) + ",\"tangents\":" + Flag(m.tangents.Length == m.vertexCount) + "}";
        }).ToArray();
        Bounds box = renderers[0].bounds;
        foreach (var r in renderers.Skip(1)) box.Encapsulate(r.bounds);
        if (group != null) group.ForceLOD(0);

        var camera = new GameObject("Camera").AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.magenta;
        camera.nearClipPlane = 0.1f; camera.farClipPlane = 3000f;
        var shots = new List<string>();
        foreach (string line in File.ReadAllLines(stem.Substring(0, stem.Length - id.Length) + "cameras.txt").Where(l => l.Trim().Length > 0))
        {
            string[] p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            float[] v = p.Skip(1).Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            int w = (int)v[0], h = (int)v[1];
            camera.fieldOfView = 2f * Mathf.Atan(h / (2f * v[2])) * Mathf.Rad2Deg;
            camera.transform.SetPositionAndRotation(Axes(v[3], v[4], v[5]), Quaternion.LookRotation(Axes(v[6], v[7], v[8]), Axes(v[9], v[10], v[11])));
            Shoot(camera, w, h, Path.Combine(output, id + "_" + p[0] + ".png"));
            shots.Add("\"" + p[0] + "\"");
        }
        return "{\"id\":\"" + id + "\",\"sizeM\":[" + N(box.size.x) + "," + N(box.size.y) + "," + N(box.size.z) + "],\"minM\":[" + N(box.min.x) + "," + N(box.min.y) + "," + N(box.min.z) + "],\"lodGroup\":" + (group == null ? 0 : group.lodCount)
            + ",\"shader\":\"" + material.shader.name + "\",\"shaderSupported\":" + Flag(material.shader.isSupported) + ",\"texture\":[" + colour.width + "," + colour.height + "],\"levels\":[" + string.Join(",", levels) + "],\"views\":[" + string.Join(",", shots) + "]}";
    }

    // Blender (Z up, right-handed) through FBX to Unity (Y up, left-handed)
    static Vector3 Axes(float x, float y, float z) => new Vector3(-x, z, -y);
    static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    static string Flag(bool b) => b ? "true" : "false";

    static Texture2D Texture(string path, TextureImporterType type, bool colour)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = type;
        importer.sRGBTexture = colour;
        importer.maxTextureSize = 4096;
        importer.anisoLevel = 8;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static void Shoot(Camera camera, int w, int h, string path)
    {
        var target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
        camera.aspect = (float)w / h;
        var request = new RenderPipeline.StandardRequest { destination = target };
        RenderPipeline.SubmitRenderRequest(camera, request);
        var before = RenderTexture.active;
        RenderTexture.active = target;
        var picture = new Texture2D(w, h, TextureFormat.RGB24, false);
        picture.ReadPixels(new Rect(0, 0, w, h), 0, 0); picture.Apply();
        RenderTexture.active = before;
        File.WriteAllBytes(path, picture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(picture);
        target.Release();
    }
}
