using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Vastcore.Weather
{
    internal static class WeatherCloudNoise
    {
        private const int ShapeSize = 128;
        private const int DetailSize = 32;

        private static RenderTexture shapeRt;
        private static RenderTexture detailRt;
        private static Texture3D fallbackShape;
        private static Texture3D fallbackDetail;
        private static bool initialized;
        private static bool usingCompute;

        static WeatherCloudNoise()
        {
            Application.quitting += Release;
#if UNITY_EDITOR
            AssemblyReloadEvents.beforeAssemblyReload += Release;
            EditorApplication.quitting += Release;
#endif
        }

        public static Texture ShapeTexture
        {
            get
            {
                EnsureReady();
                return usingCompute ? (Texture)shapeRt : fallbackShape;
            }
        }

        public static Texture DetailTexture
        {
            get
            {
                EnsureReady();
                return usingCompute ? (Texture)detailRt : fallbackDetail;
            }
        }

        public static bool IsReady =>
            initialized &&
            ((usingCompute && shapeRt && detailRt && shapeRt.IsCreated() && detailRt.IsCreated()) ||
             (!usingCompute && fallbackShape && fallbackDetail));

        public static void EnsureReady()
        {
            if (IsReady)
                return;

            Release();
            var shader = Resources.Load<ComputeShader>("VastcoreWeather/WeatherCloudNoise");
            if (shader && SystemInfo.supportsComputeShaders && SystemInfo.supports3DRenderTextures)
            {
                shapeRt = CreateVolumeRT("WeatherCloudShape3D", ShapeSize);
                detailRt = CreateVolumeRT("WeatherCloudDetail3D", DetailSize);
                if (shapeRt && detailRt)
                {
                    int shapeKernel = shader.FindKernel("GenerateShape");
                    int detailKernel = shader.FindKernel("GenerateDetail");
                    shader.SetTexture(shapeKernel, "_ShapeResult", shapeRt);
                    shader.Dispatch(shapeKernel, ShapeSize / 8, ShapeSize / 8, ShapeSize / 8);

                    shader.SetTexture(detailKernel, "_DetailResult", detailRt);
                    shader.Dispatch(detailKernel, DetailSize / 8, DetailSize / 8, DetailSize / 8);

                    usingCompute = true;
                    initialized = true;
                    return;
                }
            }

            CreateFallbackTextures();
            usingCompute = false;
            initialized = true;
        }

        public static void Release()
        {
            if (shapeRt)
            {
                shapeRt.Release();
                WeatherField.Dispose(shapeRt);
                shapeRt = null;
            }
            if (detailRt)
            {
                detailRt.Release();
                WeatherField.Dispose(detailRt);
                detailRt = null;
            }
            if (fallbackShape)
            {
                WeatherField.Dispose(fallbackShape);
                fallbackShape = null;
            }
            if (fallbackDetail)
            {
                WeatherField.Dispose(fallbackDetail);
                fallbackDetail = null;
            }
            initialized = false;
            usingCompute = false;
        }

        private static RenderTexture CreateVolumeRT(string label, int size)
        {
            var rt = new RenderTexture(size, size, 0, GraphicsFormat.R8G8B8A8_UNorm)
            {
                name = label,
                dimension = TextureDimension.Tex3D,
                volumeDepth = size,
                enableRandomWrite = true,
                useMipMap = false,
                autoGenerateMips = false,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            rt.Create();
            return rt;
        }

        private static void CreateFallbackTextures()
        {
            const int sSize = 32;
            const int dSize = 16;
            fallbackShape = new Texture3D(sSize, sSize, sSize, TextureFormat.RGBA32, false)
            {
                name = "WeatherCloudShapeFallback",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var sPixels = new Color32[sSize * sSize * sSize];
            for (int z = 0; z < sSize; z++)
            for (int y = 0; y < sSize; y++)
            for (int x = 0; x < sSize; x++)
            {
                float fx = x / (float)sSize;
                float fy = y / (float)sSize;
                float fz = z / (float)sSize;
                float p = 0.5f + 0.5f * Mathf.Sin(fx * Mathf.PI * 2f) * Mathf.Cos(fy * Mathf.PI * 2f) * Mathf.Sin(fz * Mathf.PI * 2f);
                float w0 = FallbackWorley(fx, fy, fz, 4);
                float w1 = FallbackWorley(fx, fy, fz, 8);
                byte r = (byte)(Mathf.Clamp01(Mathf.Lerp(p, w0, 0.55f)) * 255f);
                byte g = (byte)(w0 * 255f);
                byte b = (byte)(w1 * 255f);
                byte a = (byte)(FallbackWorley(fx, fy, fz, 12) * 255f);
                sPixels[(z * sSize + y) * sSize + x] = new Color32(r, g, b, a);
            }
            fallbackShape.SetPixels32(sPixels);
            fallbackShape.Apply(false, true);

            fallbackDetail = new Texture3D(dSize, dSize, dSize, TextureFormat.RGBA32, false)
            {
                name = "WeatherCloudDetailFallback",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var dPixels = new Color32[dSize * dSize * dSize];
            for (int z = 0; z < dSize; z++)
            for (int y = 0; y < dSize; y++)
            for (int x = 0; x < dSize; x++)
            {
                float fx = x / (float)dSize;
                float fy = y / (float)dSize;
                float fz = z / (float)dSize;
                byte a = (byte)(FallbackWorley(fx, fy, fz, 4) * 255f);
                byte b = (byte)(FallbackWorley(fx + 0.37f, fy + 0.71f, fz + 0.19f, 6) * 255f);
                dPixels[(z * dSize + y) * dSize + x] = new Color32(a, b, 128, 128);
            }
            fallbackDetail.SetPixels32(dPixels);
            fallbackDetail.Apply(false, true);
        }

        private static float FallbackWorley(float x, float y, float z, int period)
        {
            float sx = x * period;
            float sy = y * period;
            float sz = z * period;
            int ix = Mathf.FloorToInt(sx);
            int iy = Mathf.FloorToInt(sy);
            int iz = Mathf.FloorToInt(sz);
            float fx = sx - ix;
            float fy = sy - iy;
            float fz = sz - iz;
            float best = 4f;
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = ((ix + dx) % period + period) % period;
                int cy = ((iy + dy) % period + period) % period;
                int cz = ((iz + dz) % period + period) % period;
                int h = cx * 73856093 ^ cy * 19349663 ^ cz * 83492791;
                float px = dx + ((h & 255) / 255f) - fx;
                float py = dy + (((h >> 8) & 255) / 255f) - fy;
                float pz = dz + (((h >> 16) & 255) / 255f) - fz;
                best = Mathf.Min(best, px * px + py * py + pz * pz);
            }
            return Mathf.Clamp01(1f - Mathf.Sqrt(best));
        }
    }
}
