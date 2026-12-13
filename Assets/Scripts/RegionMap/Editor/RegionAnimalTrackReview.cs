using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionEnvironmentPackageMenu
    {
        // Component-only review in a disposable copy. Stage blank/relief.fbx from
        // scripts/animal_tracks.py as Assets/AnimalTrack-{name}.fbx. -regionOut
        // contains the corresponding PNGs. Nothing gets saved to the package.
        public static void CaptureAnimalTracks()
        {
            try
            {
                string dir = RegionMapMenu.Argument("-regionOut", "");
                ShaderUtil.allowAsyncCompilation = false;
                RegionTerrainViewMenu.UseBuildQuality();
                Open("RiverGravelBar");
                var camera = Camera.main;
                var sun = RenderSettings.sun;
                if (!camera || !sun) throw new InvalidOperationException("No package lighting");
                // Keep the coupon clear of the source meshes and their shadows.
                Vector3 origin = Vector3.up * 40;
                Texture2D Read(string id, bool linear = true)
                {
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                    if (!t.LoadImage(File.ReadAllBytes(Path.Combine(dir, id+".png"))))
                        throw new InvalidDataException(id);
                    t.anisoLevel = 8;
                    return t;
                }
                var normal = Read("normal");
                Material Pbr(string id)
                {
                    var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    m.SetTexture("_BaseMap", Read(id, false));
                    m.SetTexture("_BumpMap", normal);
                    var mask = Read(id+"Mask");
                    m.SetTexture("_MetallicGlossMap", mask);
                    m.SetTexture("_OcclusionMap", mask);
                    m.SetFloat("_Smoothness", 1);
                    m.EnableKeyword("_NORMALMAP");
                    m.EnableKeyword("_METALLICSPECGLOSSMAP");
                    m.EnableKeyword("_OCCLUSIONMAP");
                    return m;
                }
                var marked = Pbr("print");
                var clean = Pbr("blank");
                foreach (string mode in new[] { "relief", "surface", "none", "repeat" })
                {
                    string id = mode == "relief" || mode == "repeat" ? "relief" : "blank";
                    var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/AnimalTrack-"+id+".fbx");
                    var part = UnityEngine.Object.Instantiate(model,origin,Quaternion.identity);
                    var renderer = part.GetComponentInChildren<MeshRenderer>();
                    var bounds = renderer.bounds.size;
                    if (Mathf.Abs(bounds.x-3.2f)>.01f || Mathf.Abs(bounds.z-4.8f)>.01f || bounds.y>.08f)
                        throw new InvalidDataException("Coupon axes "+bounds);
                    renderer.sharedMaterial = mode == "none" ? clean : marked;
                    var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    float forward = Mathf.Sign(renderer.transform.TransformPoint(mesh.vertices[0]).z *
                                               (mesh.uv[0].y-.5f));
                    void Aim(Vector3 eye, Vector3 at, float fov)
                    {
                        eye.z *= forward;
                        at.z *= forward;
                        camera.transform.position = origin+eye;
                        camera.transform.rotation = Quaternion.LookRotation(at-eye,
                            eye.x == at.x && eye.z == at.z ? Vector3.forward*forward : Vector3.up);
                        camera.fieldOfView = fov;
                    }
                    void Shot(string view) => RegionTerrainViewMenu.Capture(camera,dir,mode+"-"+view+".png");
                    SetPreviewSun(sun,38,115);
                    Aim(new Vector3(0,.36f,-.35f),new Vector3(0,0,-.35f),29);
                    RegionTerrainViewMenu.Capture(camera,dir,null);
                    Shot("pad");
                    if (mode != "repeat")
                    {
                        Aim(new Vector3(0,1.65f,-2.12f),new Vector3(0,0,-.72f),48);
                        RegionTerrainViewMenu.Capture(camera,dir,mode+"-walk.png",900,1600);
                        Aim(new Vector3(0,3.5f,0),Vector3.zero,40);
                        camera.transform.Rotate(0,0,90,Space.Self);
                        Shot("line");
                        SetPreviewSun(sun,14,273);
                        Aim(new Vector3(.196f,.121f,-.525f),new Vector3(0,0,-.35f),24);
                        Shot("side");
                        Aim(new Vector3(-.09f,.52f,.39f),new Vector3(.06f,0,.82f),32);
                        Shot("fade");
                        if (mode == "relief")
                        {
                            SetPreviewSun(sun,38,115);
                            for (int i=0;i<60;i++)
                            {
                                float z = -1.52f+i*.039f;
                                Aim(new Vector3(.05f,1.55f,z-.62f),new Vector3(0,0,z),36);
                                RegionTerrainViewMenu.Capture(camera,dir,$"step-{i:D3}.png",960,540);
                            }
                        }
                    }
                    UnityEngine.Object.DestroyImmediate(part);
                }
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
