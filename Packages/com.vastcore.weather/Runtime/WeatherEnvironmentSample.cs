using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Vastcore.Weather.Editor")]

namespace Vastcore.Weather
{
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Camera), typeof(Skybox))]
    public sealed class WeatherEnvironmentSample : MonoBehaviour
    {
        [SerializeField] private WeatherSampleSite site;
        [SerializeField] private int seed = 17;
        [SerializeField] private bool showControls = true;
        [SerializeField] private WeatherStreetAssets streetAssets;
        [SerializeField] private WeatherValleyAssets valleyAssets;

        private GameObject world;
        private WeatherField field;
        private WeatherPreset preset;
        private WeatherPreset clear;
        private Light sun;
        private WeatherSampleGeometry geometry;
        private WeatherStreetScene street;
        private WeatherValleyScene valley;
        private Material sky;
        private Material previousSky;
        private Volume postVolume;
        private VolumeProfile postProfile;
        private ColorAdjustments colorAdjust;
        private SplitToning splitToning;
        private Bloom bloom;
        private Tonemapping tonemapping;
        private float seconds;
        private bool clearSky;
        private bool playing;
        private bool dramaticGrade = true;
        private float playbackSpeed = 1f;
        private int sunMode;
        private WeatherSampleSite builtSite;
        private int builtSeed;

        private static readonly string[] SiteNames =
        {
            "Street thunderstorm", "Mountain valley fog", "Storm across the sea", "Storm beyond the ridge",
            "Morning Glory", "Ridge cloud bands", "Great Plains supercell"
        };

        public Camera SampleCamera => GetComponent<Camera>();
        public WeatherField Field => field;
        public WeatherSampleSite Site => site;
        public int Seed => seed;
        public int ViewIndex { get; private set; }
        public float FeaturedTime => site == WeatherSampleSite.StreetThunderstorm ? 42f : 12f;
        public bool ShowControls { get => showControls; set => showControls = value; }
        public bool HasDetailedStreet => street != null;
        public bool HasPuddleReflection => street != null && street.ReflectionAvailable;
        public bool HasDetailedValley => valley != null;
        public bool UseLegacyValley { get; set; }
        internal WeatherValleyFinish ValleyFinish { get; set; }

        private static bool IsDramaticCloudSite(WeatherSampleSite targetSite) =>
            targetSite != WeatherSampleSite.StreetThunderstorm && targetSite != WeatherSampleSite.MountainValleyFog;

        public float ValleyElevationAt(float x, float z)
        {
            if (site != WeatherSampleSite.MountainValleyFog || geometry == null)
                throw new InvalidOperationException("Open the mountain valley sample before measuring its elevation.");
            return valley?.HeightAt(x, z) ?? geometry.MountainHeight(x, z);
        }

        public void SetStreetAssets(WeatherStreetAssets assets) => streetAssets = assets;
        public void SetValleyAssets(WeatherValleyAssets assets) => valleyAssets = assets;

        public void PrepareStreetReflection(bool enabled = true, bool forceRefresh = false) =>
            street?.RenderReflection(SampleCamera, enabled, forceRefresh);

        private void OnEnable()
        {
            previousSky = GetComponent<Skybox>().material;
            Open(site, seed);
        }

        private void OnDisable()
        {
            GetComponent<Skybox>().material = previousSky;
            Release();
        }

        public void Open(WeatherSampleSite requestedSite, int variationSeed)
        {
            if (world)
                world.SetActive(false);
            Release();
            site = requestedSite;
            seed = variationSeed;
            builtSite = site;
            builtSeed = seed;
            clearSky = false;
            playing = Application.IsPlaying(gameObject);
            sunMode = 0;
            world = new GameObject("Weather Environment") { hideFlags = HideFlags.DontSave };
            SceneManager.MoveGameObjectToScene(world, gameObject.scene);

            bool detailedValley = site == WeatherSampleSite.MountainValleyFog && !UseLegacyValley;
            bool dramaticSite = IsDramaticCloudSite(site);
            preset = WeatherSamplePresets.Create(site, UseLegacyValley);
            clear = ScriptableObject.CreateInstance<WeatherPreset>();
            clear.hideFlags = HideFlags.DontSave;
            clear.name = "Clear";
            var light = new GameObject("Daylight", typeof(Light)) { hideFlags = HideFlags.DontSave };
            light.transform.SetParent(world.transform, false);
            sun = light.GetComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.None;
            bool detailedStreet = site == WeatherSampleSite.StreetThunderstorm && streetAssets != null && streetAssets.Available;

            sky = WeatherField.NewMaterial("SampleSky");
            Color zenith;
            Color haze = preset.AerialHaze;
            Color sunlight;
            float altitude;
            float azimuth = 47f;
            float cirrus = 0f;
            switch (site)
            {
                case WeatherSampleSite.StreetThunderstorm:
                    zenith = Tone(0x344760);
                    sunlight = Tone(0xBBC2CB);
                    altitude = 26f;
                    break;
                case WeatherSampleSite.MountainValleyFog:
                    zenith = Tone(0x4C78AB);
                    sunlight = Tone(0xFFC797);
                    altitude = 11f;
                    break;
                case WeatherSampleSite.MorningGlory:
                case WeatherSampleSite.RidgeCloudBands:
                    zenith = Tone(0x224F91);
                    sunlight = Tone(0xFFC48C);
                    altitude = site == WeatherSampleSite.MorningGlory ? 7f : 11f;
                    cirrus = 0.34f;
                    break;
                case WeatherSampleSite.GreatPlainsSupercell:
                    zenith = Tone(0x294866);
                    sunlight = Tone(0xEED9AC);
                    altitude = 21f;
                    azimuth = 104f;
                    cirrus = 0.28f;
                    break;
                case WeatherSampleSite.CumulonimbusAcrossSea:
                case WeatherSampleSite.CumulonimbusBeyondRidge:
                    zenith = Tone(0x1F569E);
                    sunlight = Tone(0xFFF0D4);
                    altitude = 30f;
                    azimuth = 112f;
                    cirrus = 0.42f;
                    break;
                default:
                    zenith = Tone(0x3E79B2);
                    sunlight = Tone(0xFFF3D6);
                    altitude = 42f;
                    break;
            }
            if (detailedStreet)
            {
                zenith = Tone(0x72838C);
                haze = Tone(0xA1ACAD);
                sunlight = Tone(0xF0ECDD);
                sun.intensity = 1.08f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.58f;
                preset.AerialHaze = haze;
                preset.Rain.CurtainColor = Tone(0x89969A);
                preset.Rain.CurtainExtinctionPerKilometer = 1.85f;
                preset.Rain.DropVisibility = 0.62f;
            }
            if (detailedValley)
            {
                zenith = Tone(0x83A1BF);
                sunlight = Tone(0xFFE5BE);
            }
            sun.transform.rotation = Quaternion.Euler(altitude, azimuth, 0f);
            sun.color = sunlight;
            Vector3 toSun = -sun.transform.forward;
            sky.SetColor("_Zenith", zenith);
            sky.SetColor("_Horizon", haze);
            sky.SetColor("_Sun", sunlight);
            sky.SetVector("_SunDirection", toSun);
            sky.SetFloat("_CirrusStrength", cirrus);
            GetComponent<Skybox>().material = sky;

            Camera camera = SampleCamera;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = 0.17f;
            camera.farClipPlane = 135000f;
            camera.fieldOfView = 47f;
            ConfigurePostProcessing(camera, dramaticSite);

            var fieldObject = new GameObject("Weather Field") { hideFlags = HideFlags.DontSave };
            if (detailedStreet)
                fieldObject.layer = 2; // Isolate weather particles from the sample's reflection camera.
            fieldObject.transform.SetParent(world.transform, false);
            field = fieldObject.AddComponent<WeatherField>();
            field.UseHdrContrast = dramaticSite && dramaticGrade;
            field.Configure(preset, camera, sun, seed, false);
            if (detailedStreet)
                street = new WeatherStreetScene(world.transform, field, streetAssets, haze, seed);
            else
            {
                geometry = new WeatherSampleGeometry(world.transform, field, haze, sunlight, toSun, preset.HazePerKilometer, seed);
                if (detailedValley)
                    valley = new WeatherValleyScene(geometry, valleyAssets, seed, ValleyFinish);
                else
                    geometry.Build(site);
            }
            PlaceView(0);
            SetFrame(FeaturedTime, false);
        }

        private void ConfigurePostProcessing(Camera camera, bool dramaticSite)
        {
            UniversalAdditionalCameraData cameraData = camera.GetUniversalAdditionalCameraData();
            bool activeGrade = dramaticSite && dramaticGrade;
            camera.allowHDR = activeGrade;
            cameraData.renderPostProcessing = activeGrade;

            if (!dramaticSite)
                return;

            var volumeObj = new GameObject("Weather Post Volume") { hideFlags = HideFlags.DontSave };
            volumeObj.transform.SetParent(world.transform, false);
            postVolume = volumeObj.AddComponent<Volume>();
            postVolume.isGlobal = true;
            postVolume.priority = 100f;

            postProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            postProfile.hideFlags = HideFlags.DontSave;

            tonemapping = postProfile.Add<Tonemapping>(true);
            tonemapping.mode.Override(TonemappingMode.ACES);

            colorAdjust = postProfile.Add<ColorAdjustments>(true);
            colorAdjust.postExposure.Override(0.42f);
            colorAdjust.contrast.Override(18f);
            colorAdjust.saturation.Override(10f);

            splitToning = postProfile.Add<SplitToning>(true);
            splitToning.shadows.Override(new Color(0.45f, 0.49f, 0.56f));
            splitToning.highlights.Override(new Color(0.55f, 0.52f, 0.46f));
            splitToning.balance.Override(-10f);

            bloom = postProfile.Add<Bloom>(true);
            bloom.threshold.Override(1.05f);
            bloom.intensity.Override(0.26f);
            bloom.scatter.Override(0.68f);
            bloom.highQualityFiltering.Override(true);

            Vignette vignette = postProfile.Add<Vignette>(true);
            vignette.intensity.Override(0.16f);
            vignette.smoothness.Override(0.45f);

            postVolume.sharedProfile = postProfile;
            postVolume.enabled = activeGrade;
        }

        private void ApplyGradeState()
        {
            bool dramaticSite = IsDramaticCloudSite(site);
            bool activeGrade = dramaticSite && dramaticGrade;
            Camera camera = SampleCamera;
            camera.allowHDR = activeGrade;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = activeGrade;
            if (postVolume)
                postVolume.enabled = activeGrade;
            if (field)
            {
                field.UseHdrContrast = activeGrade;
                field.SetFrame(seconds);
            }
        }

        public void PlaceView(int index)
        {
            ViewIndex = Mathf.Clamp(index, 0, 2);
            Vector3 eye;
            Vector3 target;
            float fov = 47f;
            switch (site)
            {
                case WeatherSampleSite.StreetThunderstorm:
                    eye = ViewIndex == 0 ? new Vector3(-4.65f, 1.60f, -34f)
                        : ViewIndex == 1 ? new Vector3(-127f, 50f, -168f) : new Vector3(-4.4f, 0.87f, -30.8f);
                    target = ViewIndex == 0 ? new Vector3(1.7f, 4.45f, 80f)
                        : ViewIndex == 1 ? new Vector3(43f, 42f, 320f) : new Vector3(-4f, -0.95f, -20f);
                    fov = ViewIndex == 2 ? 55f : 53f;
                    break;
                case WeatherSampleSite.MountainValleyFog:
                case WeatherSampleSite.CumulonimbusBeyondRidge:
                case WeatherSampleSite.RidgeCloudBands:
                    eye = ViewIndex == 0 ? new Vector3(-2410f, 212f, -2110f)
                        : ViewIndex == 1 ? new Vector3(-350f, 2.2f, -1080f) : new Vector3(3260f, 160f, 680f);
                    if (site == WeatherSampleSite.MountainValleyFog && ViewIndex == 1)
                        eye.z = 3160f;
                    eye.y += geometry.MountainHeight(eye.x, eye.z);
                    target = site == WeatherSampleSite.MountainValleyFog
                        ? new Vector3(ViewIndex == 2 ? -1900f : 500f, 285f, 7170f)
                        : new Vector3(160f, site == WeatherSampleSite.RidgeCloudBands ? 2050f : 2590f, 11200f);
                    fov = site == WeatherSampleSite.MountainValleyFog ? 49f : 44f;
                    break;
                case WeatherSampleSite.CumulonimbusAcrossSea:
                case WeatherSampleSite.MorningGlory:
                    eye = ViewIndex == 0 ? new Vector3(-950f, 21f, -340f)
                        : ViewIndex == 1 ? new Vector3(1550f, 31f, -90f) : new Vector3(-3300f, 95f, -860f);
                    eye.y += Mathf.Max(0f, geometry.CoastHeight(eye.x, eye.z));
                    target = site == WeatherSampleSite.CumulonimbusAcrossSea
                        ? new Vector3(1700f, 3880f, 30300f)
                        : new Vector3(ViewIndex == 2 ? 9300f : 3960f, 320f, 6160f);
                    if (site == WeatherSampleSite.MorningGlory && ViewIndex == 1)
                        target = new Vector3(1810f, 565f, 7400f);
                    fov = site == WeatherSampleSite.MorningGlory ? 42f : 37f;
                    break;
                default:
                    eye = ViewIndex == 0 ? new Vector3(-10f, 2.15f, -254f)
                        : ViewIndex == 1 ? new Vector3(1980f, 173f, 540f) : new Vector3(-800f, 73f, 2420f);
                    eye.y += geometry.PlainHeight(eye.x, eye.z);
                    target = new Vector3(-270f, 2950f, 21500f);
                    fov = 42f;
                    break;
            }
            SampleCamera.fieldOfView = fov;
            transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
            if (field)
                field.SetFrame(seconds);
        }

        public void SetSunOverride(float altitudeDegrees, float azimuthDegrees, Color zenith, Color horizon, Color sunlight)
        {
            if (!sun || !sky || preset == null)
                return;

            sun.transform.rotation = Quaternion.Euler(altitudeDegrees, azimuthDegrees, 0f);
            sun.color = sunlight;
            Vector3 toSun = -sun.transform.forward;
            preset.AerialHaze = horizon;
            sky.SetColor("_Zenith", zenith);
            sky.SetColor("_Horizon", horizon);
            sky.SetColor("_Sun", sunlight);
            sky.SetVector("_SunDirection", toSun);
            geometry?.UpdateSun(horizon, sunlight, toSun);
            if (splitToning != null && bloom != null)
            {
                bool golden = altitudeDegrees <= 14f;
                splitToning.shadows.Override(golden ? new Color(0.37f, 0.42f, 0.56f) : new Color(0.39f, 0.45f, 0.57f));
                splitToning.highlights.Override(golden ? new Color(0.62f, 0.51f, 0.40f) : new Color(0.57f, 0.53f, 0.46f));
                bloom.intensity.Override(golden ? 0.34f : 0.28f);
            }
            if (field)
                field.SetFrame(seconds);
        }

        public void SetFrame(float time, bool clearConditions)
        {
            clearSky = clearConditions;
            seconds = Mathf.Clamp(time, 0f, 110f);
            WeatherPreset active = clearConditions ? clear : preset;
            if (field.Preset != active)
                field.Configure(active, SampleCamera, sun, seed, false);
            field.SetFrame(seconds);
            geometry?.UpdateWetness();
            street?.RefreshWeather();
        }

        private void Update()
        {
            if (world && (site != builtSite || seed != builtSeed))
                Open(site, seed);
            else if (playing && Application.IsPlaying(gameObject))
                SetFrame(Mathf.Repeat(seconds + Time.deltaTime * playbackSpeed, 110f), clearSky);
        }

        private void LateUpdate()
        {
            if (Application.IsPlaying(gameObject))
                PrepareStreetReflection();
        }

        private void OnGUI()
        {
            if (!showControls || !Application.IsPlaying(gameObject) || !field)
                return;

            bool dramaticSite = IsDramaticCloudSite(site);
            GUILayout.BeginArea(new Rect(12f, 12f, Mathf.Max(240f, Mathf.Min(330f, Screen.width - 24f)), dramaticSite ? 226f : 198f), GUI.skin.box);
            GUILayout.Label(SiteNames[(int)site]);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Previous site"))
                ChangeSite(-1);
            if (GUILayout.Button("Next site"))
                ChangeSite(1);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("View " + (ViewIndex + 1)))
                PlaceView((ViewIndex + 1) % 3);
            if (GUILayout.Button(clearSky ? "Show weather" : "Show clear"))
                SetFrame(seconds, !clearSky);
            if (GUILayout.Button("Seed " + seed))
                Open(site, seed + 1);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(playing ? "Pause" : "Play time", GUILayout.Width(82f)))
                playing = !playing;
            GUILayout.Label(seconds.ToString("0.0") + " s", GUILayout.Width(55f));
            float next = GUILayout.HorizontalSlider(seconds, 0f, 110f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            string speedLabel = "Speed " + playbackSpeed.ToString("0") + "x";
            if (GUILayout.Button(speedLabel))
                playbackSpeed = playbackSpeed < 3f ? 4f : (playbackSpeed < 10f ? 12f : 1f);
            string[] sunNames = { "Sun: 3/4 Day", "Sun: Noon", "Sun: Golden", "Sun: Backlit" };
            if (GUILayout.Button(sunNames[sunMode]))
            {
                sunMode = (sunMode + 1) % sunNames.Length;
                ApplySunPreset(sunMode);
            }
            GUILayout.EndHorizontal();
            if (dramaticSite)
            {
                if (GUILayout.Button(dramaticGrade ? "Grade: Dramatic HDR (ACES)" : "Grade: Natural Linear"))
                {
                    dramaticGrade = !dramaticGrade;
                    ApplyGradeState();
                }
            }
            if (!Mathf.Approximately(next, seconds))
            {
                playing = false;
                SetFrame(next, clearSky);
            }
            GUILayout.EndArea();
        }

        private void ApplySunPreset(int mode)
        {
            switch (mode)
            {
                case 1:
                    SetSunOverride(58f, 95f, Tone(0x1B529C), Tone(0x98BDDA), Tone(0xFFF9EC));
                    break;
                case 2:
                    SetSunOverride(10f, 118f, Tone(0x1E3A63), Tone(0xC98D6A), Tone(0xFFB478));
                    break;
                case 3:
                    SetSunOverride(16f, 195f, Tone(0x193D6B), Tone(0x92AFC7), Tone(0xFFE0B4));
                    break;
                default:
                    SetSunOverride(30f, 112f, Tone(0x1F569E), Tone(0x92B5D1), Tone(0xFFF0D4));
                    break;
            }
        }

        private void ChangeSite(int delta) =>
            Open((WeatherSampleSite)(((int)site + delta + SiteNames.Length) % SiteNames.Length), seed);

        private void Release()
        {
            geometry?.Dispose();
            street?.Dispose();
            WeatherField.Dispose(postProfile);
            WeatherField.Dispose(world);
            WeatherField.Dispose(preset);
            WeatherField.Dispose(clear);
            WeatherField.Dispose(sky);
            postVolume = null;
            postProfile = null;
            colorAdjust = null;
            splitToning = null;
            bloom = null;
            tonemapping = null;
            geometry = null;
            street = null;
            valley = null;
            world = null;
        }

        private static Color Tone(int rgb) => WeatherSamplePresets.Tone(rgb);
    }
}
