using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Vastcore.RegionMap
{
    /// <summary>Opens the sea cove at its map destination, then restores the same map on return.</summary>
    public sealed class RegionSeaCoveVisit : MonoBehaviour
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
        public RegionSeaCove Package { get; private set; }
        public RegionParkWalk Walk { get; private set; }
        public Camera View { get; private set; }
        public Vector2 Map { get; private set; }
        public bool ShowControls { get; set; } = true;

        internal static RegionCloudSkySpec CloudSpec(RegionData region, Vector2 map, float cover, float time, float crossSeconds) =>
            new RegionCloudSkySpec
            {
                RegionSeed = region.Spec.Seed, Cover = Mathf.Min(.36f, cover), Time = time, CrossSeconds = crossSeconds,
                MapCloudSize = (region.Resolution + 1) / 2, OriginMapX = map.x, OriginMapY = map.y,
                MetersPerMapUnit = region.KmPerMapUnit * 1000f,
                MinX = -12000f, MinZ = -12000f, Size = 24000f, Resolution = 128,
            };

        internal static RegionSeaCoveVisit Open(RegionData region, Vector2 map, Vector2 seaward, RegionSeaCove prefab,
            RegionCloudSkySpec cloud, (float[] Low, float[] High) density, float opacity)
        {
            Scene mapScene = SceneManager.GetActiveScene();
            GameObject[] visible = Array.FindAll(mapScene.GetRootGameObjects(), item => item.activeSelf);
            var previous = Array.ConvertAll(AtmosphereGlobals, Shader.GetGlobalVector);
            Scene valley = SceneManager.CreateScene(RegionSeaCove.Label);
            SceneManager.SetActiveScene(valley);
            float oldSun = RegionVolumePatch.SunAltitudeDegrees;
            try
            {
                const float altitude = 0f;
                // Local +z is inland; the map's y axis points south, world z points north.
                var inland = new Vector3(-seaward.x, 0f, seaward.y);
                var package = Instantiate(prefab, Vector3.zero, Quaternion.LookRotation(inland.sqrMagnitude > 1e-6f ? inland : Vector3.forward));
                package.Build(region.Spec.Seed);
                var camera = new GameObject("Sea cove camera").AddComponent<Camera>();
                camera.fieldOfView = 55f;
                camera.nearClipPlane = .10f;
                camera.farClipPlane = 9000f;
                var data = camera.GetUniversalAdditionalCameraData();
                data.requiresDepthTexture = true;
                data.requiresColorTexture = true;

                var atmosphere = RegionAtmosphere.Create(RegionAtmosphere.Preset.ClearAfternoon);
                atmosphere.SunAltitudeDegrees = 38f;
                atmosphere.FogDensity = .00016f;
                atmosphere.Fog = new Color(.62f, .74f, .86f);
                atmosphere.Zenith = new Color(.56f, .71f, .88f);
                atmosphere.PostExposure = .05f;
                atmosphere.Contrast = 14f;
                atmosphere.Saturation = -3f;
                atmosphere.VignetteIntensity = .075f;
                atmosphere.PrepareSun();
                var sun = new GameObject("Sea cove sun").AddComponent<Light>();
                sun.type = LightType.Directional;
                atmosphere.Apply(camera, sun, altitude, value => package.Own(value));
                sun.transform.rotation = package.transform.rotation * SunRotation(38f);
                if (RenderSettings.skybox) RenderSettings.skybox.SetFloat("_HorizonSharpness", 7.2f);
                SetClouds(package, cloud, density, opacity, altitude);

                var visit = camera.gameObject.AddComponent<RegionSeaCoveVisit>();
                visit._map = mapScene;
                visit._mapRoots = visible;
                visit._previousAtmosphere = previous;
                visit._sun = sun;
                visit.Map = map;
                visit.Package = package;
                visit.View = camera;
                visit.Walk = camera.gameObject.AddComponent<RegionParkWalk>();
                visit.Walk.Configure(package.WalkPoints(), 18f);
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

        /// <summary>Review aid: render the cove with or without the URP post stack (tonemapping, grading, vignette).</summary>
        public void SetPostProcessing(bool on) => View.GetUniversalAdditionalCameraData().renderPostProcessing = on;

        public void SetSunAltitude(float degrees) =>
            _sun.transform.rotation = Package.transform.rotation * SunRotation(degrees);

        // Afternoon sun over the sea ahead and to the right of both viewpoints: it rakes across the cave wall
        // at about 60 degrees, so the bedding and joints cast shadows instead of being flattened by front light.
        private static Quaternion SunRotation(float degrees) => Quaternion.Euler(degrees, -29f, 0f);

        private static void SetClouds(RegionSeaCove package, RegionCloudSkySpec cloud,
            (float[] Low, float[] High) density, float opacity, float altitude)
        {
            if (density.Low == null || !RenderSettings.skybox) return;
            var texture = package.Own(new Texture2D(cloud.Resolution, cloud.Resolution, TextureFormat.RGBAHalf, true, true)
            {
                name = "Sea cove cloud density", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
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
