using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>地域座標と探索地図の時刻で、地上から見える雲を描く。</summary>
    public sealed class RegionSkyClouds : MonoBehaviour
    {
        private const int Side = RegionCloudFlow.GridCells + 1;
        private readonly Color[] _flow = new Color[Side * Side];
        private Texture2D _lowClouds;
        private Texture2D _highClouds;
        private Texture2D _lowFlow;
        private Texture2D _highFlow;
        private Material _sky;
        private Material _previousSky;
        private Vector4 _mapTransform;
        private Vector3 _towardSun;
        private Light _sun;
        private float _clearSunIntensity;
        private Vector3 _referenceGround;
        private float _time;
        private float _crossSeconds;

        public static RegionSkyClouds Create(Camera camera, RegionLookScene scene, RegionSpec region, float cover,
            float time, float crossSeconds)
        {
            Shader shader = Resources.Load<Shader>("RegionMap3D/RegionCloudSky");
            if (shader == null || !shader.isSupported)
                throw new System.InvalidOperationException("The RegionCloudSky shader is unavailable.");
            RegionClouds.BuildMapLayers(region, cover, out int size,
                out byte[] low, out byte[] high, out _);
            var clouds = camera.gameObject.AddComponent<RegionSkyClouds>();
            clouds._crossSeconds = crossSeconds;
            clouds._lowClouds = CloudTexture(low, size, "Low cloud coverage");
            clouds._highClouds = CloudTexture(high, size, "High cloud coverage");
            clouds._lowFlow = FlowTexture("Low cloud flow");
            clouds._highFlow = FlowTexture("High cloud flow");
            clouds._previousSky = RenderSettings.skybox;
            clouds._sky = new Material(shader) { name = "Region cloud sky", hideFlags = HideFlags.DontSave };
            clouds._sky.SetTexture("_LowClouds", clouds._lowClouds);
            clouds._sky.SetTexture("_HighClouds", clouds._highClouds);
            clouds._sky.SetTexture("_LowFlow", clouds._lowFlow);
            clouds._sky.SetTexture("_HighFlow", clouds._highFlow);
            float inverseMeters = 1f / (region.SizeKm * 1000f);
            clouds._mapTransform = new Vector4(
                scene.Outer.OriginMapX / RegionData.MapUnits,
                1f - scene.Outer.OriginMapY / RegionData.MapUnits,
                inverseMeters, -inverseMeters);
            clouds._sky.SetVector("_MapTransform", clouds._mapTransform);
            RegionLookScene.SunDirection(out float x, out float y, out float z);
            clouds._towardSun = new Vector3(x, y, z);
            clouds._sky.SetVector("_SunDirection", new Vector4(x, y, z, 0f));
            clouds.SetTime(time);
            RenderSettings.skybox = clouds._sky;
            camera.clearFlags = CameraClearFlags.Skybox;
            return clouds;
        }

        public void SetTime(float time)
        {
            _time = time;
            ApplyFlow(RegionCloudFlow.Low, _lowFlow);
            ApplyFlow(RegionCloudFlow.High, _highFlow);
            UpdateSun();
        }

        public void BindSun(Light sun, Vector3 ground)
        {
            _sun = sun;
            _clearSunIntensity = sun.intensity;
            _referenceGround = ground;
            UpdateSun();
        }

        private void UpdateSun()
        {
            if (_sun == null) return;
            // Sample toward the sun through the low cloud layer over the center of this local terrain window.
            float path = Mathf.Max(0f, 1820f - _referenceGround.y) / _towardSun.y;
            Vector3 p = _referenceGround + _towardSun * path;
            float u = _mapTransform.x + p.x * _mapTransform.z;
            float v = _mapTransform.y + p.z * _mapTransform.w;
            RegionCloudFlow.Sample(RegionCloudFlow.Low, u, v, _time, _crossSeconds,
                out float du, out float dv, out float fade);
            float coverage = _lowClouds.GetPixelBilinear(u - du, v - dv).a * fade;
            float attenuation = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.22f, 0.9f, coverage));
            _sun.intensity = _clearSunIntensity * Mathf.Lerp(1f, 0.64f, attenuation);
        }

        private void Update()
        {
            if (_sky != null && _crossSeconds > 0f)
                SetTime(_time + Time.deltaTime);
        }

        private void ApplyFlow(int layer, Texture2D texture)
        {
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    RegionCloudFlow.Sample(layer, x / (float)RegionCloudFlow.GridCells,
                        y / (float)RegionCloudFlow.GridCells, _time, _crossSeconds,
                        out float u, out float v, out float fade);
                    _flow[x + y * Side] = new Color(u, v, fade, 1f);
                }
            }
            texture.SetPixels(_flow);
            texture.Apply(false, false);
        }

        private static Texture2D CloudTexture(byte[] pixels, int size, string name)
        {
            Texture2D texture = RegionMapTexture.Create(pixels, size, true);
            texture.name = name;
            texture.hideFlags = HideFlags.DontSave;
            return texture;
        }

        private static Texture2D FlowTexture(string name)
        {
            return new Texture2D(Side, Side, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = name,
                hideFlags = HideFlags.DontSave,
            };
        }

        private void OnDestroy()
        {
            if (_sky != null && RenderSettings.skybox == _sky)
                RenderSettings.skybox = _previousSky;
            Release(_sky);
            Release(_lowClouds);
            Release(_highClouds);
            Release(_lowFlow);
            Release(_highFlow);
        }

        private static void Release(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
