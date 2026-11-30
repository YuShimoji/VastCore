using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Vastcore.RegionMap
{
    /// <summary>Opens the authored reach at its map destination, then restores the same map on return.</summary>
    public sealed class RegionAlpineRiverVisit : MonoBehaviour
    {
        private static readonly string[] AtmosphereGlobals =
        {
            "_RegionFogColor", "_RegionFogSunColor", "_RegionFogParams", "_RegionBounceColor",
            "_RegionShadowTint", "_RegionSkyZenith", "_RegionEnvParams"
        };
        private Scene _map;
        private GameObject[] _mapRoots;
        private Vector4[] _previousAtmosphere;
        private Light _sun;
        private bool _returning;
        public RegionAlpineRiver Package { get; private set; }
        public RegionParkWalk Walk { get; private set; }
        public Camera View { get; private set; }
        public Vector2 Map { get; private set; }
        public bool ShowControls { get; set; } = true;
        public bool PostProcessing
        {
            get => View.GetUniversalAdditionalCameraData().renderPostProcessing;
            set => View.GetUniversalAdditionalCameraData().renderPostProcessing = value;
        }

        internal static RegionCloudSkySpec CloudSpec(RegionData region, Vector2 map, float cover, float time, float crossSeconds) =>
            new RegionCloudSkySpec
            {
                RegionSeed = region.Spec.Seed, Cover = Mathf.Min(.42f, cover), Time = time, CrossSeconds = crossSeconds,
                MapCloudSize = (region.Resolution + 1) / 2, OriginMapX = map.x, OriginMapY = map.y,
                MetersPerMapUnit = region.KmPerMapUnit * 1000f,
                MinX = -12000f, MinZ = -12000f, Size = 24000f, Resolution = 128,
            };

        internal static RegionAlpineRiverVisit Open(RegionData region, Vector2 map, RegionAlpineRiver prefab,
            RegionCloudSkySpec cloud, (float[] Low, float[] High) density, float opacity)
        {
            Scene mapScene = SceneManager.GetActiveScene();
            GameObject[] visible = Array.FindAll(mapScene.GetRootGameObjects(), item => item.activeSelf);
            var previous = Array.ConvertAll(AtmosphereGlobals, Shader.GetGlobalVector);
            Scene valley = SceneManager.CreateScene(RegionAlpineRiver.Label);
            SceneManager.SetActiveScene(valley);
            float oldSun = RegionVolumePatch.SunAltitudeDegrees;
            try
            {
                float altitude = region.HeightAtMap(map.x, map.y);
                var package = Instantiate(prefab, new Vector3(0f, altitude, 0f), Upstream(region, map));
                package.Build(region.Spec.Seed);
                var camera = new GameObject("Alpine river camera").AddComponent<Camera>();
                camera.fieldOfView = 53f;
                camera.nearClipPlane = .10f;
                camera.farClipPlane = 5100f;
                var data = camera.GetUniversalAdditionalCameraData();
                data.requiresDepthTexture = true;
                data.requiresColorTexture = true;

                var atmosphere = RegionAtmosphere.Create(RegionAtmosphere.Preset.ClearAfternoon);
                atmosphere.SunAltitudeDegrees = 38f;
                atmosphere.FogDensity = .00024f;
                atmosphere.Fog = new Color(.48f, .63f, .80f);
                atmosphere.Zenith = new Color(.41f, .61f, .84f);
                atmosphere.PostExposure = 1.06f;
                atmosphere.Contrast = 10f;
                atmosphere.Saturation = -3f;
                atmosphere.VignetteIntensity = .075f;
                atmosphere.PrepareSun();
                var sun = new GameObject("Alpine valley sun").AddComponent<Light>();
                sun.type = LightType.Directional;
                atmosphere.Apply(camera, sun, altitude, value => package.Own(value));
                sun.transform.rotation = package.transform.rotation * RegionTerrainView.SunRotation(38f);
                if (RenderSettings.skybox) RenderSettings.skybox.SetFloat("_HorizonSharpness", 7.2f);
                SetClouds(package, cloud, density, opacity, altitude);

                var visit = camera.gameObject.AddComponent<RegionAlpineRiverVisit>();
                visit._map = mapScene;
                visit._mapRoots = visible;
                visit._previousAtmosphere = previous;
                visit._sun = sun;
                visit.Map = map;
                visit.Package = package;
                visit.View = camera;
                visit.Walk = camera.gameObject.AddComponent<RegionParkWalk>();
                visit.Walk.Configure(package.WalkPoints(), 12f);
                foreach (GameObject item in visible) item.SetActive(false);
                return visit;
            }
            catch
            {
                SceneManager.SetActiveScene(mapScene);
                RestoreAtmosphere(previous);
                SceneManager.UnloadSceneAsync(valley);
                throw;
            }
            finally
            {
                RegionVolumePatch.SunAltitudeDegrees = oldSun;
            }
        }

        public void SetSunAltitude(float degrees) =>
            _sun.transform.rotation = Package.transform.rotation * RegionTerrainView.SunRotation(degrees);

        public bool RefreshBankReflection(float aspect) => Package.RefreshBankReflection(View, aspect, true);

        public void SetBankReflectionVisible(bool visible) => Package.SetBankReflectionVisible(visible);

        private static Quaternion Upstream(RegionData data, Vector2 map)
        {
            int cell = data.CellFromMap(map.x, map.y);
            int downstream = data.Downstream[cell];
            var upstream = new Vector3(map.x - data.MapXFromCell(downstream), 0f, data.MapYFromCell(downstream) - map.y);
            return upstream.sqrMagnitude > 0.000001f ? Quaternion.LookRotation(upstream) : Quaternion.identity;
        }

        private static void SetClouds(RegionAlpineRiver package, RegionCloudSkySpec cloud,
            (float[] Low, float[] High) density, float opacity, float altitude)
        {
            if (density.Low == null || !RenderSettings.skybox) return;
            var texture = package.Own(new Texture2D(cloud.Resolution, cloud.Resolution, TextureFormat.RGBAHalf, true, true)
            {
                name = "Alpine river cloud density", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
            });
            var pixels = new Color[density.Low.Length];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(density.Low[i] * opacity * .54f, density.High[i] * opacity * .54f, 0f, 1f);
            texture.SetPixels(pixels);
            texture.Apply(true, true);
            Material sky = RenderSettings.skybox;
            sky.SetTexture("_RegionCloudMap", texture);
            sky.SetVector("_RegionCloudTransform", new Vector4(cloud.MinX, cloud.MinZ, 1f / cloud.Size, 1f));
            sky.SetVector("_RegionCloudView", new Vector4(altitude + 1300f, altitude + 2320f, altitude + 8300f, 38000f));
        }

        private void Update()
        {
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true) ReturnToMap();
        }

        private void LateUpdate()
        {
            if (!_returning) Package.RefreshBankReflection(View, View.aspect, false);
        }

        private void OnGUI()
        {
            if (ShowControls && !_returning)
                GUI.Label(new Rect(16f, 10f, 720f, 26f), "W / S   Walk     A / D   Look     Space   Auto-walk     Home   Start     Esc   Map");
        }

        public void ReturnToMap()
        {
            if (_returning || !_map.IsValid() || !_map.isLoaded) return;
            _returning = true;
            View.enabled = false;
            SceneManager.SetActiveScene(_map);
            RestoreAtmosphere(_previousAtmosphere);
            foreach (GameObject item in _mapRoots) if (item) item.SetActive(true);
            SceneManager.UnloadSceneAsync(gameObject.scene);
        }

        private static void RestoreAtmosphere(Vector4[] previous)
        {
            for (int i = 0; i < AtmosphereGlobals.Length; i++) Shader.SetGlobalVector(AtmosphereGlobals[i], previous[i]);
        }
    }
}
