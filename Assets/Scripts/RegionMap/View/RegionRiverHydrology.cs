using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Vastcore.Weather;

namespace Vastcore.RegionMap
{
    public sealed class RegionRiverHydrology : MonoBehaviour
    {
        private const double BaseFlow = 2.0d; // m³/s entering the upstream boundary in dry weather
        private const double StepSeconds = .25d;
        private const double RunoffCoefficient = .34d;
        private const double RunoffDelay = 34d;
        private const double BackgroundTurbidity = .025d;
        private static readonly double[] Catchment = { 520000d, 80000d, 70000d }; // land only, m²
        private static readonly double[] Residence = { 62d, 60d, 59d };
        private static readonly int[] Speeds = { 1, 12, 30 };
        private static readonly float[] RainRates = { 0f, 5f, 50f };
        private static readonly int BanksId = Shader.PropertyToID("_RiverBanks");
        private static readonly int GridId = Shader.PropertyToID("_RiverBankGrid");
        private static readonly int RiseId = Shader.PropertyToID("_RiverRise");
        private static readonly int FlowId = Shader.PropertyToID("_RiverFlowPhase");
        private static readonly int TurbidityId = Shader.PropertyToID("_RiverTurbidity");
        private static readonly int RapidsId = Shader.PropertyToID("_RiverRapids");
        private static readonly int WetnessId = Shader.PropertyToID("_VastcoreWeatherWetness");
        private static readonly int WeatherId = Shader.PropertyToID("_VastcoreWeatherParams");

        [SerializeField] private MeshRenderer water;
        [SerializeField] private MeshCollider[] ground;
        [SerializeField] private Vector4[] strip;
        [SerializeField] private Light sun;
        [SerializeField] private Camera observer;

        public enum Rain { Clear, Rainfall, Heavy }
        public readonly struct Reach
        {
            public readonly double Volume, Inflow, DirectRain, Outflow, Velocity, Turbidity, Area;
            public readonly float BaseElevation, Rise;

            internal Reach(double volume, double inflow, double direct, double outflow, double velocity,
                double turbidity, double area, float baseElevation, float rise)
            {
                Volume = volume;
                Inflow = inflow;
                DirectRain = direct;
                Outflow = outflow;
                Velocity = velocity;
                Turbidity = turbidity;
                Area = area;
                BaseElevation = baseElevation;
                Rise = rise;
            }
        }

        private readonly Reach[] reaches = new Reach[3];
        private readonly double[] landStorage = new double[3];
        private readonly double[] excess = new double[3];
        private readonly double[] sediment = new double[3];
        private readonly double[] discharge = new double[3];
        private readonly double[] concentration = new double[3];
        private RiverCrossSections geometry;
        private MaterialPropertyBlock block, originalBlock;
        private RegionWaterBankReflection reflection;
        private WeatherPreset weather;
        private WeatherField rainField;
        private float originalSun, visualClock, wetness;
        private Vector4 originalWetness, originalWeather, phase, rise, reflectionRise;
        private double simulatedTime, carry, baseStorage;
        private int speedIndex;

        public Rain Target { get; set; }
        public bool AutoAdvance { get; set; } = true;
        public bool ShowControls { get; set; } = true;
        public bool Ready => geometry != null;
        public float RainRate { get; private set; }
        public float Wetness => wetness;
        public double Seconds => simulatedTime;
        public double Input { get; private set; }
        public double Export { get; private set; }
        public double RunoffPending => landStorage[0] + landStorage[1] + landStorage[2];
        public double StoredRiver => excess[0] + excess[1] + excess[2] + baseStorage;
        public double BalanceError => baseStorage + Input - Export - StoredRiver - RunoffPending;
        public float MaximumSurveyedRise => RiverCrossSections.MaximumRise;
        public float ReachCentre(int section) => RiverCrossSections.Centre(section);
        public Reach Section(int index) => reaches[index];

        public void Configure(MeshRenderer surface, MeshCollider[] terrain, Vector4[] authoredStrip, Light daylight, Camera view)
        {
            water = surface;
            ground = terrain;
            strip = authoredStrip;
            sun = daylight;
            observer = view;
        }

        private void Start()
        {
            Physics.SyncTransforms();
            geometry = new RiverCrossSections(strip, ground);
            for (int i = 0; i < reaches.Length; i++)
            {
                double volume = geometry.BaseVolume(i);
                baseStorage += volume;
                sediment[i] = volume * BackgroundTurbidity;
                var line = geometry.Waterline(i, 0);
                reaches[i] = new Reach(volume, BaseFlow, 0d, BaseFlow, BaseFlow * RiverCrossSections.ReachLength / volume,
                    BackgroundTurbidity, line.Area, geometry.BaseElevation[i], 0f);
            }

            originalBlock = new MaterialPropertyBlock();
            block = new MaterialPropertyBlock();
            water.GetPropertyBlock(originalBlock);
            Bounds bounds = water.localBounds;
            bounds.Expand(22f);
            water.localBounds = bounds;
            reflection = water.GetComponentInParent<RegionWaterBankReflection>();
            if (reflection) reflection.SetStageOffset(RiseAt);
            originalSun = sun.intensity;
            originalWetness = Shader.GetGlobalVector(WetnessId);
            originalWeather = Shader.GetGlobalVector(WeatherId);
            weather = ScriptableObject.CreateInstance<WeatherPreset>();
            weather.Rain.CenterAtGroundMeters = new Vector3(0f, 0f, 30f);
            weather.Rain.RadiusMeters = new Vector2(165f, 220f);
            weather.Rain.CloudBaseMeters = 105f;
            weather.Rain.FadeInSeconds = 0f;
            weather.Rain.CurtainExtinctionPerKilometer = 2.4f;
            weather.Rain.Intensity = 0f;
            var rainObject = new GameObject("River rainfall");
            rainObject.transform.SetParent(transform, false);
            rainField = rainObject.AddComponent<WeatherField>();
            rainField.Configure(weather, observer, sun, 223, false);
            Draw(0f);
        }

        private void Update()
        {
            if (!Ready || !AutoAdvance) return;
            Keyboard keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.digit1Key.wasPressedThisFrame) Target = Rain.Clear;
                if (keys.digit2Key.wasPressedThisFrame) Target = Rain.Rainfall;
                if (keys.digit3Key.wasPressedThisFrame) Target = Rain.Heavy;
                if (keys.hKey.wasPressedThisFrame) speedIndex = (speedIndex + 1) % Speeds.Length;
                if (keys.f8Key.wasPressedThisFrame) ShowControls = !ShowControls;
            }
            Advance(Mathf.Min(Time.deltaTime, .1f), Speeds[speedIndex]);
        }

        public void Advance(float realSeconds, int multiplier)
        {
            if (!Ready || realSeconds <= 0f || multiplier < 1) return;
            visualClock += realSeconds;
            float targetRate = RainRates[(int)Target];
            RainRate = Mathf.Lerp(RainRate, targetRate, 1f - Mathf.Exp(-2.1f * realSeconds));
            if (targetRate == 0f && RainRate < .05f) RainRate = 0f;
            float intensity = Mathf.Sqrt(RainRate / 50f);
            float deposit = Mathf.Max(intensity * .9f, rise.magnitude * .34f);
            wetness = Mathf.Max(deposit, wetness * Mathf.Exp(-realSeconds / 26f));
            weather.Rain.Intensity = intensity;
            sun.intensity = originalSun * Mathf.Lerp(1f, .57f, intensity);
            VastcoreSpatialRendering.SetWeatherWetness(wetness * .48f, 0f, wetness * intensity, intensity, visualClock);
            rainField.SetFrame(visualClock);

            carry += realSeconds * multiplier;
            while (carry >= StepSeconds)
            {
                Simulate();
                carry -= StepSeconds;
            }
            Draw(realSeconds);
        }

        private void Simulate()
        {
            // Snapshot all upstream fluxes so the order of the loop cannot move water through multiple reaches in one step.
            for (int i = 0; i < reaches.Length; i++)
            {
                discharge[i] = BaseFlow + excess[i] / Residence[i];
                concentration[i] = sediment[i] / reaches[i].Volume;
            }

            double rainMetresPerSecond = RainRate / 3600000d;
            for (int i = 0; i < reaches.Length; i++)
            {
                Reach before = reaches[i];
                double landInput = rainMetresPerSecond * Catchment[i] * RunoffCoefficient;
                double runoff = landStorage[i] / RunoffDelay;
                landStorage[i] += (landInput - runoff) * StepSeconds;
                double upstream = i == 0 ? BaseFlow : discharge[i - 1];
                double upConcentration = i == 0 ? BackgroundTurbidity : concentration[i - 1];
                double direct = rainMetresPerSecond * before.Area;
                double input = upstream + runoff;

                excess[i] += (input + direct - discharge[i]) * StepSeconds;
                sediment[i] += (upstream * upConcentration + runoff * .42d - discharge[i] * concentration[i]) * StepSeconds;
                double volume = geometry.BaseVolume(i) + excess[i];
                var line = geometry.Waterline(i, excess[i]);
                double outflow = BaseFlow + excess[i] / Residence[i];
                reaches[i] = new Reach(volume, input, direct, discharge[i],
                    outflow * RiverCrossSections.ReachLength / volume, sediment[i] / volume, line.Area,
                    geometry.BaseElevation[i], line.Rise);

                Input += (landInput + direct) * StepSeconds;
            }
            Input += BaseFlow * StepSeconds;
            Export += discharge[2] * StepSeconds;
            simulatedTime += StepSeconds;
        }

        private void Draw(float seconds)
        {
            var turbidity = Vector4.zero;
            var rapids = Vector4.zero;
            float maxRise = RiverCrossSections.MaximumRise;
            for (int i = 0; i < reaches.Length; i++)
            {
                Reach reach = reaches[i];
                rise[i] = Mathf.Clamp(reach.Rise, 0f, maxRise);
                double baseVelocity = BaseFlow * RiverCrossSections.ReachLength / geometry.BaseVolume(i);
                float additionalSpeed = Mathf.Max(0f, (float)(reach.Velocity - baseVelocity));
                phase[i] += (additionalSpeed * 2.2f) * seconds;
                rapids[i] = Mathf.Clamp01(additionalSpeed * 2f);
                turbidity[i] = Mathf.Clamp01((float)((reach.Turbidity - BackgroundTurbidity) / .24d));
            }

            if (reflection && (rise - reflectionRise).sqrMagnitude > .0004f)
            {
                reflectionRise = rise;
                reflection.SetStageOffset(RiseAt);
            }

            water.GetPropertyBlock(block);
            block.SetTexture(BanksId, geometry.Banks);
            block.SetVector(GridId, geometry.Grid);
            block.SetVector(RiseId, rise);
            block.SetVector(FlowId, phase);
            block.SetVector(TurbidityId, turbidity);
            block.SetVector(RapidsId, rapids);
            water.SetPropertyBlock(block);
        }

        // This interpolation is also used by the water shader. It blends between gauges and ties back
        // into the original surface at the ends of the local pilot.
        private float RiseAt(float z)
        {
            float u = Mathf.Clamp((z - RiverCrossSections.Centre(2)) / RiverCrossSections.ReachLength, 0f, 2f);
            float riseAtZ = u < 1f ? Mathf.SmoothStep(reflectionRise.z, reflectionRise.y, u) :
                Mathf.SmoothStep(reflectionRise.y, reflectionRise.x, u - 1f);
            return riseAtZ * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-30f, -6f, z)) *
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(90f, 66f, z));
        }

        private void OnDestroy()
        {
            if (!Ready) return;
            if (reflection) reflection.SetStageOffset(null);
            if (water)
            {
                water.ResetLocalBounds();
                water.SetPropertyBlock(originalBlock);
            }
            if (sun) sun.intensity = originalSun;
            Shader.SetGlobalVector(WetnessId, originalWetness);
            Shader.SetGlobalVector(WeatherId, originalWeather);
            if (weather) Destroy(weather);
            geometry.Dispose();
        }

        private void OnGUI()
        {
            if (!Ready || !ShowControls) return;
            GUILayout.BeginArea(new Rect(12f, 12f, 350f, 150f), GUI.skin.box);
            GUILayout.Label($"Rain {RainRate:F1} mm/h    Hydrology ×{Speeds[speedIndex]}");
            GUILayout.Label($"Upstream  +{reaches[0].Rise:F2} m    {reaches[0].Outflow:F2} m³/s");
            GUILayout.Label($"Midstream  +{reaches[1].Rise:F2} m    {reaches[1].Outflow:F2} m³/s");
            GUILayout.Label($"Downstream  +{reaches[2].Rise:F2} m    {reaches[2].Outflow:F2} m³/s");
            GUILayout.Label("1 Stop rain   2 Rain   3 Heavy rain   H Time   F8 Hide");
            GUILayout.EndArea();
        }
    }
}
