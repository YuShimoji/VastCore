using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    internal static class RegionMesaLightingReview
    {
        private const string GroundDetail = "REGION_GROUND_DETAIL";

        public static void ApplyToScene(RegionTerrainView.LookResult look, Camera camera)
        {
            ApplyDaylight();
            float centerX = look.Scene.CenterX;
            float centerZ = look.Scene.CenterZ;
            camera.GetComponent<RegionSkyClouds>().BindSun(RenderSettings.sun,
                new Vector3(centerX, look.Scene.HeightAt(centerX, centerZ), centerZ));
            foreach (Material material in ConfigureGroundMaterials(look)) material.EnableKeyword(GroundDetail);

            var profile = Resources.Load<VolumeProfile>("RegionMap3D/MesaDaylight");
            if (profile == null) throw new InvalidOperationException("The MesaDaylight Volume Profile is unavailable.");
            var volumeObject = new GameObject("Mesa Daylight");
            volumeObject.transform.SetParent(look.Root.transform, false);
            var volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = profile;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.dithering = true;
            cameraData.volumeLayerMask = 1 << volumeObject.layer;
        }

        public static void Capture(RegionTerrainView.LookResult look, Camera camera, string output)
        {
            var template = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            if (template == null) throw new InvalidOperationException("The PC URP asset is unavailable.");
            var original = QualitySettings.renderPipeline;
            var pipeline = Object.Instantiate(template);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var volume = new GameObject("Mesa review volume").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = profile;
            profile.Add<Tonemapping>().mode.Override(TonemappingMode.Neutral);
            var grade = profile.Add<ColorAdjustments>();
            grade.postExposure.Override(0.12f);
            grade.contrast.Override(-2f);
            grade.saturation.Override(-3f);
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.volumeLayerMask = 1 << volume.gameObject.layer;
            Material[] ground = ConfigureGroundMaterials(look);
            try
            {
                QualitySettings.renderPipeline = pipeline;
                ApplyDaylight();
                string proof = Path.Combine(output, "materials");
                Directory.CreateDirectory(proof);
                cameraData.renderPostProcessing = false;
                CaptureAlcove(look, camera, proof, "shadow-no-grade.png");

                cameraData.renderPostProcessing = true;
                pipeline.colorGradingMode = ColorGradingMode.LowDynamicRange;
                CaptureAlcove(look, camera, proof, "shadow-ldr-grade.png");

                pipeline.colorGradingMode = ColorGradingMode.HighDynamicRange;
                pipeline.hdrColorBufferPrecision = HDRColorBufferPrecision._64Bits;
                cameraData.dithering = true;
                CaptureAlcove(look, camera, proof, "shadow-hdr-grade.png");
                CaptureGround(look, camera, proof, "ground-procedural.png");

                foreach (Material material in ground) material.EnableKeyword(GroundDetail);
                CaptureGround(look, camera, proof, "ground-photogrammetry.png");
                CaptureAlcove(look, camera, proof, "shadow-photogrammetry.png");
                RegionTerrainView.PlaceLook(camera.transform, look.Scene, look.Scene.Spec.Far);
                camera.fieldOfView = look.Scene.Spec.Far.FovDegrees;
                RegionTerrainViewMenu.Capture(camera, proof, "daylight-far.png", hdrTarget: true);
            }
            finally
            {
                foreach (Material material in ground) material.DisableKeyword(GroundDetail);
                cameraData.renderPostProcessing = false;
                QualitySettings.renderPipeline = original;
                Object.DestroyImmediate(volume.gameObject);
                foreach (VolumeComponent component in profile.components)
                    Object.DestroyImmediate(component);
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(pipeline);
            }
        }

        public static void Measure(RegionTerrainView.LookResult look, Camera camera, string output)
        {
            const int samples = 21;
            var timings = new double[samples];
            var target = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var probe = new Texture2D(1, 1, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            using var report = new StreamWriter(Path.Combine(output, "render-times.csv"));
            report.WriteLine("view,quality,pipeline,resolution,device,samples,p50_ms,p95_ms");
            try
            {
                camera.targetTexture = target;
                foreach (RegionLookViewpoint viewpoint in look.Scene.Spec.Viewpoints())
                {
                    RegionTerrainView.PlaceLook(camera.transform, look.Scene, viewpoint);
                    camera.fieldOfView = viewpoint.FovDegrees;
                    for (int i = -3; i < samples; i++)
                    {
                        long before = System.Diagnostics.Stopwatch.GetTimestamp();
                        camera.Render();
                        RenderTexture.active = target;
                        // A synchronous readback includes work sent to the GPU for this view.
                        probe.ReadPixels(new Rect(800, 450, 1, 1), 0, 0, false);
                        long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - before;
                        if (i >= 0) timings[i] = elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    }
                    Array.Sort(timings);
                    string quality = QualitySettings.names[QualitySettings.GetQualityLevel()];
                    string pipeline = GraphicsSettings.currentRenderPipeline.name;
                    string device = SystemInfo.graphicsDeviceName.Replace("\"", "\"\"");
                    report.WriteLine(FormattableString.Invariant(
                        $"{viewpoint.Name},{quality},{pipeline},1600x900,\"{device}\",{samples},{timings[samples / 2]:F2},{timings[(int)Math.Ceiling(samples * 0.95) - 1]:F2}"));
                }
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(probe);
            }
        }

        private static void ApplyDaylight()
        {
            Light light = RenderSettings.sun;
            light.intensity = 1.16f;
            light.color = new Color(1f, 0.96f, 0.89f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.70f, 0.82f);
            RenderSettings.ambientEquatorColor = new Color(0.53f, 0.49f, 0.47f);
            RenderSettings.ambientGroundColor = new Color(0.43f, 0.37f, 0.32f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.00022f;
            RenderSettings.fogColor = new Color(0.72f, 0.78f, 0.82f);
        }

        private static Material[] ConfigureGroundMaterials(RegionTerrainView.LookResult look)
        {
            Material[] materials = look.Root.GetComponentsInChildren<MeshRenderer>()
                .Select(renderer => renderer.sharedMaterial)
                .Where(material => material != null && material.IsKeywordEnabled("REGION_SANDSTONE")
                    && material.GetFloat("_LooseRock") < 0.5f)
                .Distinct()
                .ToArray();
            if (materials.Length == 0) return materials;
            var sources = new[]
            {
                (Prefix: "_Sand", Id: "Ground054_1K-JPG"),
                (Prefix: "_Gravel", Id: "Ground081_1K-JPG"),
            };
            foreach (var source in sources)
            {
                string folder = "MapGenerator/Textures/" + source.Id + "/" + source.Id;
                Texture2D albedo = LoadTexture(folder + "_Color");
                Texture2D normal = LoadTexture(folder + "_NormalGL");
                Texture2D roughness = LoadTexture(folder + "_Roughness");
                foreach (Material material in materials)
                {
                    material.SetTexture(source.Prefix + "Albedo", albedo);
                    material.SetTexture(source.Prefix + "Normal", normal);
                    material.SetTexture(source.Prefix + "Roughness", roughness);
                }
            }
            return materials;
        }

        private static Texture2D LoadTexture(string path)
        {
            var texture = Resources.Load<Texture2D>(path);
            if (texture == null) throw new InvalidOperationException("Ground texture is unavailable: " + path);
            return texture;
        }

        private static void CaptureGround(RegionTerrainView.LookResult look, Camera camera, string output, string name)
        {
            RegionTerrainView.PlaceLook(camera.transform, look.Scene, look.Scene.Spec.Near);
            camera.fieldOfView = look.Scene.Spec.Near.FovDegrees;
            RegionTerrainViewMenu.Capture(camera, output, name, hdrTarget: true);
        }

        private static void CaptureAlcove(RegionTerrainView.LookResult look, Camera camera, string output, string name)
        {
            if (look.Alcove == null) return;
            look.Alcove.Place(camera.transform, false, 0.57f, true);
            camera.fieldOfView = 67f;
            RegionTerrainViewMenu.Capture(camera, output, name, hdrTarget: true);
        }
    }
}
