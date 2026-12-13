// Copy to Assets/HumanShortcut/Editor only in the leased verification project.
// -batchmode -executeMethod HumanShortcut.Capture -quit, SHORTCUT_OUTPUT set to a fresh folder.
using System;
using System.IO;

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static UnityEngine.Mathf;
using Object = UnityEngine.Object;

public static class HumanShortcut
{
    const int Size = 2048;
    const float Span = 24;
    static string output;
    static float Noise(float x, float z) => PerlinNoise(x + 52.6f, z + 31.4f) - .5f;
    static float Center(float z) => -2.45f * Clamp01(1 - z / 6) + .22f * Sin(z * 1.07f);
    static float Contact(float x, float z)
    {
        float d = Abs(x - Center(z) + .13f * Noise(x * 4, z * 3));
        float width = .54f + .28f * Noise(.8f,z*.73f) + .09f * Noise(x*3,z*4);
        return Clamp01(1.22f - d / width + .31f * Noise(x, z) + .28f * Noise(x * 18, z * 18))
            * Clamp01((6.26f-z)*5);
    }

    readonly struct Trace
    {
        public readonly float soil, wear, pressure, road, height;
        public Trace(float x, float z, int mode)
        {
            var c = Contact(x, z);
            wear = (mode & 4) == 0 ? 0 : c * Clamp01(1 - Abs(z) * 2);
            road = Clamp01(.5f + 85 * (-z - .035f * Noise(x * 9, z * 8)
                - wear * (.045f + .095f * Noise(x * 16, z * 10))));
            pressure = (mode & 1) == 0 ? 0 : c;
            soil = (mode & 2) == 0 ? 0 : Clamp01((c - .58f + .48f * Noise(x * 3, z * 2)
                + .2f * Noise(x * 53, z * 49)) * 2.75f);
            height = Lerp(.033f * Noise(x * 2, z * 2) - .014f * pressure,
                .043f - .034f * wear, road);
        }
    }

    static TerrainLayer Layer(string id, float meters, Color tint)
    {
        Texture2D Read(string suffix)
        {
            var file = $"Assets/Resources/MapGenerator/Textures/{id}_1K-JPG/{id}_1K-JPG_{suffix}.jpg";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(file);
            if (!tex) throw new FileNotFoundException(file);
            return tex;
        }
        // Decode source maps as linear data, including asphalt imported as Default.
        Texture2D Raw(string suffix)
        {
            var path = AssetDatabase.GetAssetPath(Read(suffix));
            var texture = new Texture2D(2,2,TextureFormat.RGBA32,true,true);
            if (!texture.LoadImage(File.ReadAllBytes(path))) throw new InvalidDataException(path);
            texture.anisoLevel = 8;
            return texture;
        }
        var roughness = Raw("Roughness");
        var pixels = roughness.GetPixels32();
        var displacement = Raw("Displacement").GetPixels32();
        var ao = id == "Asphalt010" ? null : Raw("AmbientOcclusion").GetPixels32();
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(0,ao == null ? (byte)255 : ao[i].r,displacement[i].r,(byte)(255-pixels[i].r));
        var mask = new Texture2D(roughness.width,roughness.height,TextureFormat.RGBA32,true,true);
        mask.SetPixels32(pixels);
        mask.Apply(true,true);
        return new TerrainLayer {
            diffuseTexture = Read("Color"), normalMapTexture = Raw("NormalGL"), normalScale = .65f,
            maskMapTexture = mask, tileSize = Vector2.one * meters, diffuseRemapMax = tint
        };
    }

    // Same terrain pipeline as RegionRoadEnvironment. One deterministic population per mask.
    static GameObject Build(int mode, TerrainLayer[] layers)
    {
        var data = new TerrainData { heightmapResolution = 1025, alphamapResolution = Size,
            size = new Vector3(Span,1,Span), terrainLayers = layers };
        var heights = new float[1025,1025];
        for (int j = 0; j <= 1024; j++)
        for (int i = 0; i <= 1024; i++)
            heights[j,i] = .5f + new Trace(Span*i/1024-12,Span*j/1024-4,mode).height;
        data.SetHeights(0,0,heights);
        var weights = new float[Size,Size,4];
        for (int j = 0; j < Size; j++)
        for (int i = 0; i < Size; i++)
        {
            float x = Span*i/(Size-1)-12, z = Span*j/(Size-1)-4;
            var t = new Trace(x,z,mode);
            float stain = mode == 8 ? Clamp01(1.4f - (x+2)*(x+2) - (z-.4f)*(z-.4f) + Noise(x*3,z*3)) : 0;
            weights[j,i,0] = (1-t.road)*(1-t.soil)*(1-stain);
            weights[j,i,1] = (1-t.road)*t.soil;
            weights[j,i,2] = t.road;
            weights[j,i,3] = stain*(1-t.road);
        }
        data.SetAlphamaps(0,0,weights);
        var root = Terrain.CreateTerrainGameObject(data);
        root.transform.position = new Vector3(-12,-.5f,-4);
        var terrain = root.GetComponent<Terrain>();
        terrain.materialTemplate = new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit"));
        terrain.heightmapPixelError = 1;
        terrain.basemapDistance = 80;
        terrain.drawInstanced = true;
        terrain.Flush();
        var tuft = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Art/Models/NAT/nat_grass_tussock/nat_grass_tussock__trailside_short_tuft_lod0.fbx");
        var rng = new System.Random(1729);
        float R() => (float)rng.NextDouble();
        var leaves = new Material[6];
        for (int i = 0; i < leaves.Length; i++)
        {
            var leaf = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            leaf.SetFloat("_Cull",0);
            leaf.SetFloat("_Smoothness",.13f);
            leaf.SetColor("_BaseColor",Color.Lerp(new Color(.32f,.39f,.15f),new Color(.62f,.58f,.31f),i/5f));
            leaf.enableInstancing = true;
            leaves[i] = leaf;
        }
        for (int i = 0; i < 7700; i++)
        {
            float x = R()*18-9, z = R()*7.5f+.045f;
            var t = new Trace(x,z,mode);
            float chance = R(), scale = (.16f + R()*.26f) * (1 + .64f*Noise(x*.8f,z*.8f));
            float yaw = R()*360, tone = R();
            if (chance < t.soil || chance < .13f + .48f*Noise(x*3,z*3)) continue;
            if (z > 5.95f && Abs(x) < 1.03f) continue;
            if (z > 6.78f && x > -2.8f && x < 6.35f) continue;
            scale *= 1 - .58f*t.soil;
            tone = Clamp01(.68f*tone + .14f + .49f*Noise(x*.7f,z*.7f));
            var plant = Object.Instantiate(tuft,root.transform);
            plant.transform.position = new Vector3(x,t.height-.008f,z);
            plant.transform.rotation = Quaternion.Euler(0,yaw,0) * plant.transform.rotation;
            var group = new GameObject("Pressure");
            group.transform.SetParent(root.transform);
            group.transform.position = plant.transform.position;
            plant.transform.SetParent(group.transform,true);
            group.transform.localScale = scale * new Vector3(1,1-.68f*t.pressure,1);
            group.transform.rotation = Quaternion.Euler(7*t.pressure,0,-3*t.pressure);
            foreach (var mr in plant.GetComponentsInChildren<MeshRenderer>())
            {
                var mats = mr.sharedMaterials;
                for (int k = 0; k < mats.Length; k++) mats[k] = leaves[Min(5,FloorToInt(tone*6))];
                mr.sharedMaterials = mats;
            }
        }
        return root;
    }
    static void PlaceHouse()
    {
        var house = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Resources/RegionMap3D/Houses/house_2s_90x90_gable.prefab"));
        var child = house.transform.Find("house_2s_90x90_gable_LOD0");
        var mesh = child.GetComponent<MeshFilter>().sharedMesh;
        int slot = Array.FindIndex(child.GetComponent<Renderer>().sharedMaterials, m => m.name == "house_door");
        var door = mesh.GetSubMesh(slot).bounds;
        Vector3 center = child.TransformPoint(door.center);
        Debug.Log($"Shortcut door {center}, bounds {door}");
        house.transform.rotation = Quaternion.Euler(0,center.z > 0 ? 180 : 0,0);
        center = child.TransformPoint(door.center);
        house.transform.position = new Vector3(-center.x,0,6.9f-center.z);
        // Extend the facade beyond the crop without adding a second entrance on axis.
        foreach (int sign in new[]{-1,1})
            Object.Instantiate(house,house.transform.position + new Vector3(sign*9.5f,0,1.25f),Quaternion.identity);
    }

    public static void Capture()
    {
        output = Environment.GetEnvironmentVariable("SHORTCUT_OUTPUT");
        Directory.CreateDirectory(output);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        PlaceHouse();
        var cam = new GameObject("Review").AddComponent<Camera>();
        cam.fieldOfView = 53;
        cam.allowHDR = true;
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        var volume = new GameObject("Tone").AddComponent<Volume>();
        volume.isGlobal = true;
        volume.profile.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);
        var sun = new GameObject("Key").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.72f,.79f,.88f);
        RenderSettings.ambientEquatorColor = new Color(.55f,.56f,.54f);
        RenderSettings.ambientGroundColor = new Color(.38f,.35f,.29f);
        var sources = new[]{Layer("Grass005",3.15f,new Color(.63f,.55f,.49f)), Layer("Ground009",2.1f,Color.white),
            Layer("Asphalt010",2.6f,Color.white), Layer("Grass005",3.15f,new Color(.26f,.2f,.15f))};
        var rt = new RenderTexture(1600,900,24);
        cam.targetTexture = rt;
        var frame = new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        void Shot(string name, Vector3 eye, Vector3 target, bool late)
        {
            sun.transform.rotation = Quaternion.Euler(late ? 18 : 47,late ? -62 : 37,0);
            sun.color = late ? new Color(1,.79f,.59f) : new Color(1,.96f,.9f);
            sun.intensity = late ? 2.2f : 1.7f;
            cam.transform.position = eye;
            cam.transform.LookAt(target);
            cam.Render();
            RenderTexture.active = rt;
            frame.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
            frame.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(output,name+".png"),frame.EncodeToPNG());
        }
        foreach (int mode in new[]{7,6,5,3,8,0,1,2,4})
        {
            var obj = Build(mode,sources);
            Shot($"m{mode}-front",new Vector3(-2.9f,1.62f,-2.35f),new Vector3(-1.05f,.22f,3.25f),false);
            Shot($"m{mode}-side",new Vector3(1.8f,2.4f,-1.35f),new Vector3(-1.15f,.23f,2.85f),false);
            Shot($"m{mode}-late",new Vector3(-2.9f,1.62f,-2.35f),new Vector3(-1.05f,.22f,3.25f),true);
            Shot($"m{mode}-edge",new Vector3(-1.85f,.58f,-.88f),new Vector3(-2.25f,0,.25f),true);
            if (mode == 7 && Environment.GetEnvironmentVariable("SHORTCUT_MOVIE") == "1")
                for (int i = 0; i < 96; i++)
                {
                    float z = -2.35f + i * .072f;
                    Shot($"walk{i:D3}",new Vector3(Center(z),1.62f,z),new Vector3(Center(z+3),.55f,z+3),false);
                }
            var data = obj.GetComponent<Terrain>().terrainData;
            Object.DestroyImmediate(obj);
            Object.DestroyImmediate(data);
        }
        Debug.Log("Shortcut capture complete");
    }
}
