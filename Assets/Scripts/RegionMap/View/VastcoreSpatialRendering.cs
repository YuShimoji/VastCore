using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// DS-016 共通 3D 空間レンダリング基盤のランタイム初期化と天候濡れ（Wetness / Puddle）グローバル制御。
    /// QualitySettings.asset のローカル未コミット状態を壊さずに Texture Mipmap Streaming を有効化する。
    /// </summary>
    public static class VastcoreSpatialRendering
    {
        private static readonly int s_weatherWetnessId = Shader.PropertyToID("_VastcoreWeatherWetness");
        private static readonly int s_weatherParamsId = Shader.PropertyToID("_VastcoreWeatherParams");

        public const float DefaultStreamingBudgetMb = 768f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void InitializeRuntimeDefaults()
        {
            EnableTextureMipmapStreaming(DefaultStreamingBudgetMb);
            ClearWeatherWetness();
        }

        /// <summary>
        /// T16-STREAMING: 2K PBR・Trim Sheet 拡充時の VRAM 膨張を防ぐため Mipmap Streaming を有効化する。
        /// </summary>
        public static void EnableTextureMipmapStreaming(float memoryBudgetMb = DefaultStreamingBudgetMb)
        {
            if (memoryBudgetMb > 128f && QualitySettings.streamingMipmapsMemoryBudget < memoryBudgetMb)
                QualitySettings.streamingMipmapsMemoryBudget = memoryBudgetMb;
            QualitySettings.streamingMipmapsAddAllCameras = true;
            if (!QualitySettings.streamingMipmapsActive)
                QualitySettings.streamingMipmapsActive = true;
        }

        /// <summary>
        /// T9-WEATHERING: 全対応シェーダー（都市・地面・洞窟・構造物）へ雨天・湿潤パラメータを一括配信する。
        /// </summary>
        public static void SetWeatherWetness(
            float surfaceWetness,
            float puddleLevel = 0f,
            float wallRainStreaks = 0f,
            float rainIntensity = 0f,
            float weatherTimeSeconds = 0f)
        {
            Shader.SetGlobalVector(s_weatherWetnessId, new Vector4(
                Mathf.Clamp01(surfaceWetness),
                Mathf.Clamp01(puddleLevel),
                Mathf.Clamp01(wallRainStreaks),
                weatherTimeSeconds));
            Shader.SetGlobalVector(s_weatherParamsId, new Vector4(
                Mathf.Clamp01(rainIntensity), 0f, 0f, 0f));
        }

        public static void ClearWeatherWetness()
        {
            Shader.SetGlobalVector(s_weatherWetnessId, Vector4.zero);
            Shader.SetGlobalVector(s_weatherParamsId, Vector4.zero);
        }
    }
}
