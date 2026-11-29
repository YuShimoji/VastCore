using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// DS-016 Phase S1/S2: URP DecalRendererFeature（DBuffer）の冪等セットアップと、
    /// 共通 3D シェーダー群のコンパイル検査および晴天/雨天レンダリング比較検証エントリ。
    /// </summary>
    public static class VastcoreSpatialSetupMenu
    {
        private const string PcRendererPath = "Assets/Settings/PC_Renderer.asset";

        [MenuItem("Vastcore/Region Map/Ensure Spatial Tech Renderer Features (DS-016)")]
        public static void EnsureDecalRendererFeatureMenu()
        {
            bool changed = EnsureDecalRendererFeature();
            Debug.Log("[DS-016] PC_Renderer DecalRendererFeature (DBuffer) checked. Modified=" + changed);
        }

        public static bool EnsureDecalRendererFeature()
        {
            UnityEngine.Object rendererAsset = AssetDatabase.LoadMainAssetAtPath(PcRendererPath);
            if (rendererAsset == null)
                throw new InvalidOperationException("Missing URP renderer asset: " + PcRendererPath);

            Type decalType = Type.GetType("UnityEngine.Rendering.Universal.DecalRendererFeature, Unity.RenderPipelines.Universal.Runtime");
            if (decalType == null)
                throw new InvalidOperationException("DecalRendererFeature type not found in URP.");

            var so = new SerializedObject(rendererAsset);
            SerializedProperty featuresProp = so.FindProperty("m_RendererFeatures");
            if (featuresProp == null || !featuresProp.isArray)
                throw new InvalidOperationException("PC_Renderer m_RendererFeatures property missing.");

            ScriptableObject decalFeature = null;
            for (int i = 0; i < featuresProp.arraySize; i++)
            {
                UnityEngine.Object elem = featuresProp.GetArrayElementAtIndex(i).objectReferenceValue;
                if (elem != null && elem.GetType() == decalType)
                {
                    decalFeature = elem as ScriptableObject;
                    break;
                }
            }

            bool modified = false;
            if (decalFeature == null)
            {
                decalFeature = ScriptableObject.CreateInstance(decalType);
                decalFeature.name = "DecalRendererFeature";
                AssetDatabase.AddObjectToAsset(decalFeature, rendererAsset);

                int idx = featuresProp.arraySize;
                featuresProp.InsertArrayElementAtIndex(idx);
                featuresProp.GetArrayElementAtIndex(idx).objectReferenceValue = decalFeature;
                so.ApplyModifiedPropertiesWithoutUndo();
                modified = true;
            }

            var decalSo = new SerializedObject(decalFeature);
            SerializedProperty activeProp = decalSo.FindProperty("m_Active");
            if (activeProp != null && !activeProp.boolValue)
            {
                activeProp.boolValue = true;
                modified = true;
            }
            SerializedProperty techProp = decalSo.FindProperty("m_Settings.technique");
            // DecalTechniqueOption.DBuffer == 1
            if (techProp != null && techProp.intValue != 1)
            {
                techProp.intValue = 1;
                modified = true;
            }
            SerializedProperty surfDataProp = decalSo.FindProperty("m_Settings.dBufferSettings.surfaceData");
            // DecalSurfaceData.AlbedoNormalMAOS == 2
            if (surfDataProp != null && surfDataProp.intValue != 2)
            {
                surfDataProp.intValue = 2;
                modified = true;
            }
            SerializedProperty drawDistProp = decalSo.FindProperty("m_Settings.maxDrawDistance");
            if (drawDistProp != null && Math.Abs(drawDistProp.floatValue - 500f) > 0.1f)
            {
                drawDistProp.floatValue = 500f;
                modified = true;
            }

            if (modified)
            {
                decalSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(decalFeature);
                EditorUtility.SetDirty(rendererAsset);
                AssetDatabase.SaveAssets();
            }

            return modified;
        }

        public static void VerifyAndCaptureFromCommandLine()
        {
            string outDir = GetArg("-spatialOut") ?? @"D:\AI-Runs\VastCore\spatial-tech-s1-s2";
            Directory.CreateDirectory(outDir);

            bool decalAdded = EnsureDecalRendererFeature();
            VastcoreSpatialRendering.EnableTextureMipmapStreaming();

            string[] shaderNames =
            {
                "RegionMap3D/RegionTownSolid",
                "Vastcore/EnvironmentPackageGround",
                "Vastcore/RegionProp",
                "Vastcore/RegionTerrain"
            };

            var reportLines = new List<string>
            {
                "decalFeatureModified=" + decalAdded,
                "streamingMipmapsActive=" + QualitySettings.streamingMipmapsActive,
                "streamingMipmapsBudgetMB=" + QualitySettings.streamingMipmapsMemoryBudget
            };

            foreach (string sName in shaderNames)
            {
                Shader sh = Shader.Find(sName);
                if (sh == null)
                    throw new InvalidOperationException("Shader not found: " + sName);
                if (ShaderUtil.ShaderHasError(sh))
                {
                    ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(sh);
                    var errs = new List<string>();
                    foreach (ShaderMessage m in msgs)
                        errs.Add($"{m.severity} line {m.line}: {m.message}");
                    throw new InvalidOperationException($"Shader compile error in {sName}:\n" + string.Join("\n", errs));
                }
                reportLines.Add($"shader[{sName}]=OK (supported={sh.isSupported})");
            }

            CaptureDryVsWetProof(outDir, reportLines);
            File.WriteAllLines(Path.Combine(outDir, "verification-summary.txt"), reportLines);
            Debug.Log("[DS-016] Spatial tech verification & capture succeeded: " + outDir);
        }

        private static void CaptureDryVsWetProof(string outDir, List<string> reportLines)
        {
            var prevScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                var sunGo = new GameObject("Sun");
                var sun = sunGo.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.color = new Color(1.0f, 0.96f, 0.89f);
                sun.intensity = 1.6f;
                sun.shadows = LightShadows.Soft;
                sunGo.transform.rotation = Quaternion.Euler(32f, -42f, 0f);

                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.46f, 0.56f, 0.72f);
                RenderSettings.ambientEquatorColor = new Color(0.38f, 0.42f, 0.48f);
                RenderSettings.ambientGroundColor = new Color(0.18f, 0.16f, 0.14f);
                Shader.SetGlobalVector("_RegionFogColor", new Vector4(0.48f, 0.58f, 0.72f, 1f));
                Shader.SetGlobalVector("_RegionFogSunColor", new Vector4(0.75f, 0.72f, 0.66f, 4f));
                Shader.SetGlobalVector("_RegionSkyZenith", new Vector4(0.22f, 0.36f, 0.62f, 1f));
                Shader.SetGlobalVector("_RegionBounceColor", new Vector4(0.18f, 0.16f, 0.14f, 1f));
                Shader.SetGlobalVector("_RegionShadowTint", new Vector4(0.75f, 0.82f, 0.94f, 1f));

                // 3層 Height Blend テスト地面
                var groundGo = new GameObject("Ground");
                var groundMf = groundGo.AddComponent<MeshFilter>();
                var groundMr = groundGo.AddComponent<MeshRenderer>();
                groundMf.sharedMesh = BuildPaintedGroundMesh(28f, 48);
                var groundMat = new Material(Shader.Find("Vastcore/EnvironmentPackageGround"));
                Texture2D soilCol = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/NAT/grassland_loam_soil/Ground009_1K-JPG_Color.jpg") ?? Texture2D.grayTexture;
                Texture2D soilNrm = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/NAT/grassland_loam_soil/Ground009_1K-JPG_NormalGL.jpg") ?? Texture2D.normalTexture;
                Texture2D grassCol = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG_Color.jpg") ?? Texture2D.grayTexture;
                Texture2D grassNrm = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/NAT/grassland_meadow_turf/Grass005_1K-JPG_NormalGL.jpg") ?? Texture2D.normalTexture;
                Texture2D aggCol = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/ModernCity/Textures/Portable/PavingStones073_Color.jpg") ?? Texture2D.grayTexture;
                Texture2D aggNrm = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/ModernCity/Textures/Storefront/Concrete034_1K-JPG_NormalGL.jpg") ?? Texture2D.normalTexture;
                groundMat.SetTexture("_Colour0", soilCol); groundMat.SetTexture("_Normal0", soilNrm);
                groundMat.SetTexture("_Colour1", grassCol); groundMat.SetTexture("_Normal1", grassNrm);
                groundMat.SetTexture("_Colour2", aggCol); groundMat.SetTexture("_Normal2", aggNrm);
                groundMat.SetVector("_Layer0", new Vector4(0.55f, 0.85f, 0.18f, 1f));
                groundMat.SetVector("_Layer1", new Vector4(0.65f, 0.75f, 0.22f, 1f));
                groundMat.SetVector("_Layer2", new Vector4(0.50f, 0.95f, 0.32f, 1f));
                groundMr.sharedMaterial = groundMat;

                // RegionTownSolid テスト中層棟（煉瓦棟＋コンクリート棟＋Interior Mapping 窓＋波板屋根）
                var bldgGo = new GameObject("Buildings");
                var bldgMf = bldgGo.AddComponent<MeshFilter>();
                var bldgMr = bldgGo.AddComponent<MeshRenderer>();
                bldgMf.sharedMesh = BuildFacadeTestMesh();
                Material townMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/RegionMap3D/TownSolid.mat")
                    ?? new Material(Shader.Find("RegionMap3D/RegionTownSolid"));
                bldgMr.sharedMaterial = townMat;

                var camGo = new GameObject("Camera");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.56f, 0.68f, 0.82f, 1f);
                cam.fieldOfView = 46f;
                camGo.transform.position = new Vector3(-7.5f, 3.2f, -11.5f);
                camGo.transform.LookAt(new Vector3(1.2f, 4.2f, 2.0f));

                VastcoreSpatialRendering.ClearWeatherWetness();
                Color32[] dryPixels = RenderToPng(cam, 1600, 900, Path.Combine(outDir, "proof-dry-clear.png"));
                AssertNoMagentaErrorPixels(dryPixels, "proof-dry-clear.png");

                sun.intensity = 0.72f;
                sun.color = new Color(0.76f, 0.82f, 0.90f);
                cam.backgroundColor = new Color(0.36f, 0.41f, 0.47f, 1f);
                VastcoreSpatialRendering.SetWeatherWetness(0.88f, 0.82f, 0.75f, 0.85f, 3.1f);
                Color32[] wetPixels = RenderToPng(cam, 1600, 900, Path.Combine(outDir, "proof-wet-rain.png"));
                AssertNoMagentaErrorPixels(wetPixels, "proof-wet-rain.png");
                VastcoreSpatialRendering.ClearWeatherWetness();

                int changed = 0;
                for (int i = 0; i < dryPixels.Length; i++)
                {
                    int diff = Math.Abs(dryPixels[i].r - wetPixels[i].r)
                             + Math.Abs(dryPixels[i].g - wetPixels[i].g)
                             + Math.Abs(dryPixels[i].b - wetPixels[i].b);
                    if (diff > 12) changed++;
                }
                double ratio = (double)changed / dryPixels.Length;
                reportLines.Add(FormattableString.Invariant($"dryVsWetPixelChangeRatio={ratio:F4}"));
            }
            finally
            {
                VastcoreSpatialRendering.ClearWeatherWetness();
            }
        }

        private static void AssertNoMagentaErrorPixels(Color32[] pixels, string label)
        {
            int magenta = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].r >= 250 && pixels[i].g <= 5 && pixels[i].b >= 250)
                    magenta++;
            }
            if (magenta > pixels.Length / 500)
                throw new InvalidOperationException($"Detected {magenta} error-shader magenta pixels in {label}.");
        }

        private static Color32[] RenderToPng(Camera cam, int width, int height, string path)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture prev = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                return tex.GetPixels32();
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = prev;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static Mesh BuildPaintedGroundMesh(float size, int subdiv)
        {
            int vCount = (subdiv + 1) * (subdiv + 1);
            var verts = new Vector3[vCount];
            var norms = new Vector3[vCount];
            var cols = new Color[vCount];
            var tris = new List<int>(subdiv * subdiv * 6);
            float half = size * 0.5f;
            for (int z = 0; z <= subdiv; z++)
            for (int x = 0; x <= subdiv; x++)
            {
                int idx = z * (subdiv + 1) + x;
                float fx = (float)x / subdiv, fz = (float)z / subdiv;
                float wx = (fx - 0.5f) * size, wz = (fz - 0.35f) * size;
                verts[idx] = new Vector3(wx, 0f, wz);
                norms[idx] = Vector3.up;
                float road = Mathf.Clamp01(1.1f - Mathf.Abs(wx + 1.5f) * 0.28f);
                float grass = Mathf.Clamp01((wx - 1.5f) * 0.25f + 0.35f) * (1f - road);
                float soil = Mathf.Max(0f, 1f - road - grass);
                cols[idx] = new Color(soil, grass, road, 0.92f);
            }
            for (int z = 0; z < subdiv; z++)
            for (int x = 0; x < subdiv; x++)
            {
                int a = z * (subdiv + 1) + x, b = a + 1, c = a + subdiv + 1, d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
            var m = new Mesh { name = "ProofGround" };
            m.vertices = verts; m.normals = norms; m.colors = cols; m.SetTriangles(tris, 0);
            return m;
        }

        private static Mesh BuildFacadeTestMesh()
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var uvs = new List<Vector2>();
            var surf = new List<Vector4>();
            var tris = new List<int>();

            void AddWall(Vector3 origin, Vector3 right, float len, float height, int kind, int winPattern, Color tint)
            {
                Vector3 up = Vector3.up;
                Vector3 normal = Vector3.Cross(up, right).normalized;
                int baseIdx = verts.Count;
                verts.Add(origin);
                verts.Add(origin + right * len);
                verts.Add(origin + right * len + up * height);
                verts.Add(origin + up * height);
                float halfLen = len * 0.5f;
                uvs.Add(new Vector2(-halfLen, 0f));
                uvs.Add(new Vector2(halfLen, 0f));
                uvs.Add(new Vector2(halfLen, height));
                uvs.Add(new Vector2(-halfLen, height));
                for (int i = 0; i < 4; i++)
                {
                    norms.Add(normal);
                    cols.Add(tint);
                    surf.Add(new Vector4(kind, height, winPattern, len));
                }
                tris.Add(baseIdx); tris.Add(baseIdx + 3); tris.Add(baseIdx + 2);
                tris.Add(baseIdx); tris.Add(baseIdx + 2); tris.Add(baseIdx + 1);
            }

            // 左棟：煉瓦中層棟（4階・Punched 窓・Interior Mapping）
            AddWall(new Vector3(-6f, 0f, 2f), Vector3.right, 10f, 12.6f, 4, 1, new Color(0.72f, 0.68f, 0.65f, 1f));
            AddWall(new Vector3(-6f, 0f, 10f), Vector3.back, 8f, 12.6f, 4, 1, new Color(0.70f, 0.66f, 0.63f, 1f));
            // 右棟：コンクリート事務所棟（3階・Ribbon 窓・Interior Mapping）
            AddWall(new Vector3(4.5f, 0f, 1.2f), Vector3.right, 9f, 9.6f, 3, 2, new Color(0.76f, 0.77f, 0.78f, 1f));
            AddWall(new Vector3(4.5f, 0f, 8.2f), Vector3.back, 7f, 9.6f, 3, 1, new Color(0.74f, 0.75f, 0.76f, 1f));

            var m = new Mesh { name = "ProofFacades" };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetColors(cols);
            m.SetUVs(0, uvs);
            m.SetUVs(1, surf);
            m.SetTriangles(tris, 0);
            return m;
        }

        private static string GetArg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }
    }
}
