using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// Measures how much bare ground a camera actually sees (DS-015 3.3). The ground surfaces are
    /// drawn twice with an unlit marker that encodes distance: once with every plant and prop in
    /// front of them, once alone. A pixel that matches in both renders is exposed ground. Steep faces
    /// (cliffs, rock walls) are left out. Packages can identify their own ground renderers.
    /// </summary>
    public static class RegionGroundExposure
    {
        private const string MarkerResource = "RegionMap3D/RegionGroundExposureMarker";
        public static readonly float[] DefaultEdges = { 0f, 10f, 30f, 60f, 150f, 400f };

        // Ground shaders: the terrain look and the package grounds built on it.
        private static readonly HashSet<string> GroundShaders = new HashSet<string>
        {
            "Vastcore/RegionTerrain", "Vastcore/RegionDryCreekGround", "Vastcore/RegionMap/Road Margin",
        };

        public readonly struct Band
        {
            public readonly float Min, Max;
            public readonly int Ground, Exposed;
            public float Exposure => Ground == 0 ? 0f : Exposed / (float)Ground;
            public float Coverage => 1f - Exposure;

            internal Band(float min, float max, int ground, int exposed)
            {
                Min = min;
                Max = max;
                Ground = ground;
                Exposed = exposed;
            }
        }

        public static bool IsGround(Renderer renderer)
        {
            Material material = renderer.sharedMaterial;
            return material != null && material.shader != null && GroundShaders.Contains(material.shader.name);
        }

        public static Band[] Measure(Camera camera, float[] edges = null, int width = 800, int height = 450) =>
            Measure(camera, IsGround, edges, width, height);

        public static Band[] Measure(Camera camera, Func<Renderer, bool> selectGround, float[] edges,
            int width = 800, int height = 450)
        {
            edges ??= DefaultEdges;
            Shader shader = Resources.Load<Shader>(MarkerResource);
            if (shader == null || !shader.isSupported) throw new InvalidOperationException("Ground exposure marker shader is missing.");
            var marker = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var ground = new List<(Renderer Renderer, Material[] Materials)>();
            var others = new List<Renderer>();
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            bool post = data != null && data.renderPostProcessing;
            bool fog = RenderSettings.fog;
            RenderTexture previous = camera.targetTexture;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { antiAliasing = 1 };
            // Streamed covers (grassland tiles) build their meshes just before a camera renders.
            // Render once first so every tile of this view exists before the renderers are listed.
            Render(camera, target);
            // Include objects hidden from the hierarchy: generated tiles often carry hide flags.
            foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (!r.gameObject.scene.IsValid() || !r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) continue;
                if (selectGround(r)) ground.Add((r, r.sharedMaterials));
                else others.Add(r);
            }
            try
            {
                if (data != null) data.renderPostProcessing = false;
                RenderSettings.fog = false;
                foreach (var g in ground)
                {
                    var markers = new Material[g.Materials.Length];
                    for (int i = 0; i < markers.Length; i++) markers[i] = marker;
                    g.Renderer.sharedMaterials = markers;
                }
                Color32[] scene = Render(camera, target);
                foreach (Renderer r in others) r.forceRenderingOff = true;
                Color32[] alone = Render(camera, target);

                int bands = edges.Length - 1;
                var groundCount = new int[bands];
                var exposedCount = new int[bands];
                for (int i = 0; i < alone.Length; i++)
                {
                    Color32 a = alone[i];
                    if (a.a != 255 || a.b != 255) continue; // sky, steep faces
                    float metres = 4f * (a.r + a.g / 255f);
                    int band = -1;
                    for (int b = 0; b < bands; b++)
                        if (metres >= edges[b] && metres < edges[b + 1]) band = b;
                    if (band < 0) continue;
                    groundCount[band]++;
                    Color32 s = scene[i];
                    if (s.r == a.r && s.g == a.g && s.b == a.b) exposedCount[band]++;
                }
                var result = new Band[bands];
                for (int b = 0; b < bands; b++) result[b] = new Band(edges[b], edges[b + 1], groundCount[b], exposedCount[b]);
                return result;
            }
            finally
            {
                foreach (Renderer r in others) if (r) r.forceRenderingOff = false;
                foreach (var g in ground) if (g.Renderer) g.Renderer.sharedMaterials = g.Materials;
                if (data != null) data.renderPostProcessing = post;
                RenderSettings.fog = fog;
                camera.targetTexture = previous;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(marker);
            }
        }

        /// <summary>Appends one row per band to ground-exposure.csv in the folder.</summary>
        public static void Append(string folder, string view, Band[] bands)
        {
            string path = Path.Combine(folder, "ground-exposure.csv");
            var text = new StringBuilder();
            if (!File.Exists(path)) text.AppendLine("view,min_m,max_m,ground_px,exposed_px,coverage");
            foreach (Band b in bands)
            {
                if (b.Ground == 0) continue;
                text.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5:F3}",
                    view, b.Min, b.Max, b.Ground, b.Exposed, b.Coverage));
            }
            File.AppendAllText(path, text.ToString());
        }

        private static Color32[] Render(Camera camera, RenderTexture target)
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture active = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            image.Apply();
            RenderTexture.active = active;
            Color32[] pixels = image.GetPixels32();
            UnityEngine.Object.DestroyImmediate(image);
            return pixels;
        }
    }
}
