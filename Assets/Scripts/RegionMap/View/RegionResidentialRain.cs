using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Vastcore.Weather;

namespace Vastcore.RegionMap
{
    public sealed class RegionResidentialRain : MonoBehaviour
    {
        private const float RoofHeight = 2.74f;
        private const float RoofSlope = 0.0475f;
        private static readonly int TintId = Shader.PropertyToID("_BaseColor");
        private static readonly int RoughnessId = Shader.PropertyToID("_Roughness");
        private static readonly int FilmId = Shader.PropertyToID("_Film");
        private static readonly int FogParamsId = Shader.PropertyToID("_RegionFogParams");
        private static readonly int FogColorId = Shader.PropertyToID("_RegionFogColor");
        private static readonly int ZenithId = Shader.PropertyToID("_ZenithColor");
        private static readonly int GlowId = Shader.PropertyToID("_SunGlowStrength");
        private static readonly int CloudLookId = Shader.PropertyToID("_RegionCloudLook");
        private static readonly float[] Rates = { 0f, 1f, 5f, 50f, 0f };
        private const string WetnessGlobal = "_VastcoreWeatherWetness";
        private const string WeatherParamsGlobal = "_VastcoreWeatherParams";

        public enum Weather { Clear, LightRain, Rain, HeavyRain, AfterRain }
        public enum Exposure { Outdoors, UnderRoof, Indoors }

        [SerializeField] private Camera eye;
        [SerializeField] private Transform shelter;
        [SerializeField] private Transform door;
        [SerializeField] private BoxCollider room;
        [SerializeField] private BoxCollider porchRoof;
        [SerializeField] private AudioClip rainLoop;
        [SerializeField] private Light sun;
        [SerializeField] private MeshCollider[] ground;
        [SerializeField] private Vector3[] puddles;
        [SerializeField] private Vector2 windMetresPerSecond = new Vector2(1.35f, 0.48f);

        private readonly List<WetMaterial> surfaces = new List<WetMaterial>();
        private readonly List<Impact> impacts = new List<Impact>(1200);
        private readonly List<(Renderer renderer, Material[] original)> roofMaterials = new List<(Renderer, Material[])>();
        private readonly Dictionary<Material, Material> twoSidedRoofs = new Dictionary<Material, Material>();
        private MaterialPropertyBlock filmBlock;
        private System.Random random;
        private ParticleSystem rain, splash;
        private Material rainMaterial, filmMaterial;
        private Texture2D dropMask;
        private Renderer[] films;
        private WeatherField distantRain;
        private WeatherPreset weatherProfile;
        private AudioSource rainAudio;
        private AudioLowPassFilter muffle;
        private Material sky;
        private Vector4 baseFog, baseFogColor, baseWetness, baseWeatherParams;
        private Vector4 baseZenith, baseCloudLook;
        private float baseSun, baseGlow;
        private float clock, rate, wetness, pooled, emitCarry, nextSurfaceUpdate;
        private float doorAngle, enclosure;
        private Vector3 previousEye;
        private bool initialized;

        public Weather Target { get; set; }
        public float Rate => rate;
        public float Wetness => wetness;
        public float Pooled => pooled;
        public int DropCount => rain ? rain.particleCount : 0;
        public Exposure CurrentExposure { get; private set; }
        public bool Sheltered => CurrentExposure != Exposure.Outdoors;
        public bool DoorClosed => doorAngle < 2f;
        public bool HasRainAudio => rainLoop;
        public bool FastDrying { get; set; }
        public Vector2 Wind { get => windMetresPerSecond; set => windMetresPerSecond = value; }

        public void Configure(Camera camera, Transform roof, Light light, MeshCollider[] terrain, Vector3[] filmCentres,
            BoxCollider cottageRoom, Transform frontDoor, BoxCollider porchCover, AudioClip loop)
        {
            eye = camera;
            shelter = roof;
            sun = light;
            ground = terrain;
            puddles = filmCentres;
            room = cottageRoom;
            door = frontDoor;
            porchRoof = porchCover;
            rainLoop = loop;
        }

        private void Start()
        {
            if (eye) Initialize();
        }

        public void Initialize(int seed = 713)
        {
            if (initialized) return;
            initialized = true;
            random = new System.Random(seed);
            filmBlock = new MaterialPropertyBlock();
            previousEye = eye.transform.position;
            baseFog = Shader.GetGlobalVector(FogParamsId);
            baseFogColor = Shader.GetGlobalVector(FogColorId);
            baseWetness = Shader.GetGlobalVector(WetnessGlobal);
            baseWeatherParams = Shader.GetGlobalVector(WeatherParamsGlobal);
            baseSun = sun.intensity;
            sky = RenderSettings.skybox;
            if (sky && sky.HasProperty(ZenithId))
            {
                baseZenith = sky.GetVector(ZenithId);
                baseCloudLook = sky.GetVector(CloudLookId);
                baseGlow = sky.GetFloat(GlowId);
            }
            else sky = null;

            // Use the shared weather renderer for the distant curtain. Pavilion-aware particles own the near field.
            weatherProfile = ScriptableObject.CreateInstance<WeatherPreset>();
            weatherProfile.Rain.CenterAtGroundMeters = new Vector3(0f, 0f, 26f);
            weatherProfile.Rain.RadiusMeters = new Vector2(190f, 240f);
            weatherProfile.Rain.CloudBaseMeters = 260f;
            weatherProfile.Rain.FadeInSeconds = 0f;
            weatherProfile.Rain.CurtainExtinctionPerKilometer = 1.1f;
            var weatherObject = new GameObject("Residential rain curtain");
            weatherObject.transform.SetParent(transform, false);
            distantRain = weatherObject.AddComponent<WeatherField>();
            distantRain.Configure(weatherProfile, null, sun, seed);

            rainMaterial = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            dropMask = CreateDropMask();
            rainMaterial.SetTexture("_BaseMap", dropMask);
            rainMaterial.SetFloat("_Surface", 1f);
            rainMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            rainMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            rainMaterial.SetFloat("_ZWrite", 0f);
            rainMaterial.SetOverrideTag("RenderType", "Transparent");
            rainMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            rainMaterial.renderQueue = (int)RenderQueue.Transparent + 10;
            rain = CreateParticles("Rain streaks", 1800, ParticleSystemRenderMode.Stretch, 3.6f);
            splash = CreateParticles("Rain impacts", 500, ParticleSystemRenderMode.Billboard, 0f);
            if (Application.isPlaying && rainLoop)
            {
                var bed = new GameObject("Residential rain audio");
                bed.transform.SetParent(transform, false);
                rainAudio = bed.AddComponent<AudioSource>();
                muffle = bed.AddComponent<AudioLowPassFilter>();
                rainAudio.clip = rainLoop;
                rainAudio.loop = true;
                rainAudio.volume = 0f;
                rainAudio.Play();
            }
            MakeRoofVisibleFromBelow();
            films = new Renderer[puddles.Length];
            filmMaterial = new Material(Shader.Find("Vastcore/Residential Rain Film"));
            for (int i = 0; i < puddles.Length; i++)
            {
                var patch = GameObject.CreatePrimitive(PrimitiveType.Quad);
                patch.name = "Gutter water film";
                patch.transform.SetParent(transform, false);
                Physics.Raycast(puddles[i] + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 6f);
                if (hit.collider)
                {
                    patch.transform.position = hit.point + hit.normal * 0.016f;
                    patch.transform.rotation = Quaternion.LookRotation(-hit.normal, Vector3.forward);
                }
                else patch.SetActive(false);
                patch.transform.localScale = new Vector3(0.46f, 2.9f, 1f);
                Collider collider = patch.GetComponent<Collider>();
                collider.enabled = false;
                films[i] = patch.GetComponent<Renderer>();
                films[i].sharedMaterial = filmMaterial;
                films[i].shadowCastingMode = ShadowCastingMode.Off;
                films[i].enabled = false;
            }

            foreach (Renderer renderer in GetComponentsInChildren<MeshRenderer>())
            {
                Material[] materials = renderer.sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material material = materials[slot];
                    if (!material || !material.HasProperty(TintId)) continue;
                    string profile = material.name.Split('-')[0];
                    if (!TryProfile(profile, out Vector2 response)) continue;
                    Vector3 center = renderer.bounds.center;
                    if (RoofAbove(center)) continue;
                    var original = new MaterialPropertyBlock();
                    var changed = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(original, slot);
                    renderer.GetPropertyBlock(changed, slot);
                    bool hasRoughness = material.HasProperty(RoughnessId);
                    surfaces.Add(new WetMaterial(renderer, slot, material.GetColor(TintId),
                        hasRoughness ? material.GetFloat(RoughnessId) : 0f, response, original, changed));
                }
            }
        }

        private void MakeRoofVisibleFromBelow()
        {
            foreach (Renderer renderer in shelter.GetComponentsInChildren<MeshRenderer>())
            {
                Material[] original = renderer.sharedMaterials;
                Material[] changed = null;
                for (int slot = 0; slot < original.Length; slot++)
                {
                    Material roof = original[slot];
                    if (!roof || !roof.name.StartsWith("RoofSteel-", StringComparison.Ordinal) || !roof.HasProperty("_Cull")) continue;
                    if (!twoSidedRoofs.TryGetValue(roof, out Material replacement))
                    {
                        replacement = new Material(roof) { name = roof.name };
                        replacement.SetFloat("_Cull", (float)CullMode.Off);
                        twoSidedRoofs.Add(roof, replacement);
                    }
                    changed ??= (Material[])original.Clone();
                    changed[slot] = replacement;
                }
                if (changed == null) continue;
                roofMaterials.Add((renderer, original));
                renderer.sharedMaterials = changed;
            }
        }

        private static Texture2D CreateDropMask()
        {
            const int size = 16;
            var mask = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float across = Mathf.Abs(x / (size - 1f) * 2f - 1f);
                float along = Mathf.Sin(y / (size - 1f) * Mathf.PI);
                byte alpha = (byte)(Mathf.Clamp01((1f - across) * along) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
            mask.SetPixels32(pixels);
            mask.Apply(false, true);
            return mask;
        }

        private static bool TryProfile(string name, out Vector2 response)
        {
            response = name switch
            {
                "Asphalt" or "Gutter" => new Vector2(.33f, .54f),
                "Drive" or "Walk" or "Kerb" or "Porch" or "ParkWalk" => new Vector2(.21f, .36f),
                "Brick" or "WarmBrick" or "RoofSlate" => new Vector2(.24f, .18f),
                "DarkWood" or "Cedar" or "Siding" => new Vector2(.18f, .19f),
                "Iron" or "RoofSteel" or "Trim" => new Vector2(.06f, .13f),
                "Glass" or "GlassLit" => new Vector2(.025f, .09f),
                _ => Vector2.zero
            };
            return response != Vector2.zero;
        }

        private ParticleSystem CreateParticles(string label, int maximum, ParticleSystemRenderMode mode, float stretch)
        {
            var child = new GameObject(label);
            child.transform.SetParent(transform, false);
            var particles = child.AddComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maximum;
            main.gravityModifier = mode == ParticleSystemRenderMode.Billboard ? 0.6f : 0f;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            var emission = particles.emission;
            emission.enabled = false;
            var shape = particles.shape;
            shape.enabled = false;
            var renderer = child.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = rainMaterial;
            renderer.renderMode = mode;
            renderer.lengthScale = stretch;
            renderer.velocityScale = 0.011f;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            particles.Play();
            return particles;
        }

        private void LateUpdate()
        {
            if (!initialized) return;
            Keyboard keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.digit1Key.wasPressedThisFrame) Target = Weather.Clear;
                if (keys.digit2Key.wasPressedThisFrame) Target = Weather.LightRain;
                if (keys.digit3Key.wasPressedThisFrame) Target = Weather.Rain;
                if (keys.digit4Key.wasPressedThisFrame) Target = Weather.HeavyRain;
                if (keys.digit5Key.wasPressedThisFrame) Target = Weather.AfterRain;
                if (keys.tKey.wasPressedThisFrame) FastDrying = !FastDrying;
            }
            Advance(Mathf.Min(Time.deltaTime, 0.05f));
        }

        public void Advance(float seconds, bool manualParticles = false)
        {
            if (!initialized || seconds <= 0f) return;
            clock += seconds;
            float targetRate = Rates[(int)Target];
            rate = Mathf.Lerp(rate, targetRate, 1f - Mathf.Exp(-1.35f * seconds));
            float intensity = rate < .05f ? 0f : Mathf.Pow(rate / 50f, .43f);
            Vector3 position = eye.transform.position;
            UpdateExposure(position, seconds, intensity);
            float dry = FastDrying ? 10f : 1f;
            wetness = Mathf.Clamp01(wetness + (intensity * .27f - .008f * dry * (1f - intensity)) * seconds);
            pooled = Mathf.Clamp01(pooled + (Mathf.Max(0f, intensity - .23f) * .21f - .015f * dry * (1f - intensity)) * seconds);
            if (clock >= nextSurfaceUpdate)
            {
                UpdateSurfaces(intensity);
                nextSurfaceUpdate = clock + .08f;
            }
            if (manualParticles)
            {
                distantRain.SetFrame(clock);
                rain.Simulate(seconds, false, false, false);
                splash.Simulate(seconds, false, false, false);
            }

            for (int i = impacts.Count - 1; i >= 0; i--)
            {
                Impact impact = impacts[i];
                if (clock < impact.Time) continue;
                for (int j = 0; j < 2; j++)
                    Emit(splash, impact.Position, new Vector3(Range(-.7f, .7f), Range(.45f, 1.1f), Range(-.7f, .7f)),
                        .14f, Range(.018f, .035f), .34f);
                impacts[i] = impacts[impacts.Count - 1];
                impacts.RemoveAt(impacts.Count - 1);
            }

            if ((position - previousEye).sqrMagnitude > 30f * 30f)
            {
                rain.Clear(false);
                splash.Clear(false);
                impacts.Clear();
            }
            previousEye = position;
            emitCarry += seconds * intensity * 1060f;
            int drops = Mathf.Min(70, (int)emitCarry);
            emitCarry -= drops;
            Vector3 forward = Vector3.ProjectOnPlane(eye.transform.forward, Vector3.up).normalized;
            Vector3 rainVelocity = new Vector3(Wind.x, -16f, Wind.y);
            for (int i = 0; i < drops; i++)
            {
                bool near = random.NextDouble() < .57;
                float radius = near ? 8f : 24f;
                Vector2 location = new Vector2(Range(-1f, 1f), Range(-1f, 1f)) * radius;
                Vector3 start = position + forward * (near ? 2.2f : 12f)
                    + new Vector3(location.x, Range(8f, 13f), location.y);
                AddDrop(start, rainVelocity, near);
            }
        }

        private void AddDrop(Vector3 start, Vector3 velocity, bool near)
        {
            Vector3 direction = velocity.normalized;
            const float reach = 27f;
            float travel = reach;
            foreach (MeshCollider collider in ground)
            {
                if (collider && collider.Raycast(new Ray(start, direction), out RaycastHit hit, travel))
                    travel = hit.distance;
            }
            Vector3 localStart = shelter.InverseTransformPoint(start);
            Vector3 localDirection = shelter.InverseTransformVector(direction);
            float roofTravel = (RoofHeight + RoofSlope * localStart.z - localStart.y)
                / (localDirection.y - RoofSlope * localDirection.z);
            bool hitsRoof = roofTravel > 0f && roofTravel < travel && InsideRoof(localStart + localDirection * roofTravel);
            if (hitsRoof) travel = roofTravel;
            var ray = new Ray(start, direction);
            if (room && room.Raycast(ray, out RaycastHit roomHit, travel))
            {
                travel = roomHit.distance;
                hitsRoof = true;
            }
            if (porchRoof && porchRoof.Raycast(ray, out RaycastHit porchHit, travel))
            {
                travel = porchHit.distance;
                hitsRoof = true;
            }
            float life = travel / velocity.magnitude;
            Emit(rain, start, velocity, life, near ? Range(.015f, .025f) : Range(.019f, .034f), near ? .52f : .33f);
            if (near && !hitsRoof && travel < reach && random.NextDouble() < .4)
                impacts.Add(new Impact(clock + life, start + direction * travel + Vector3.up * .025f));
        }

        private static void Emit(ParticleSystem system, Vector3 position, Vector3 velocity, float life, float size, float alpha)
        {
            system.Emit(new ParticleSystem.EmitParams
            {
                position = position, velocity = velocity, startLifetime = life, startSize = size,
                startColor = new Color(.74f, .85f, .94f, alpha)
            }, 1);
        }

        private void UpdateSurfaces(float intensity)
        {
            VastcoreSpatialRendering.SetWeatherWetness(wetness * .52f, 0f, wetness * intensity, intensity, clock);
            weatherProfile.Rain.Intensity = intensity < .015f ? 0f : intensity;
            weatherProfile.Rain.WindMetersPerSecond = Wind;
            sun.intensity = baseSun * Mathf.Lerp(1f, .27f, intensity);
            Vector4 fog = baseFog;
            fog.x += intensity * .0038f;
            Shader.SetGlobalVector(FogParamsId, fog);
            Shader.SetGlobalVector(FogColorId, Vector4.Lerp(baseFogColor, new Vector4(.46f, .51f, .57f, 1f), intensity * .53f));
            if (sky)
            {
                sky.SetVector(ZenithId, Vector4.Lerp(baseZenith, new Vector4(.22f, .26f, .31f, 1f), intensity));
                sky.SetVector(CloudLookId, Vector4.Lerp(baseCloudLook, new Vector4(.55f, .54f, 0f, 0f), intensity));
                sky.SetFloat(GlowId, Mathf.Lerp(baseGlow, baseGlow * .18f, intensity));
            }
            foreach (WetMaterial surface in surfaces)
            {
                if (!surface.Renderer) continue;
                if (wetness <= .001f)
                {
                    surface.Renderer.SetPropertyBlock(surface.Original, surface.Slot);
                    continue;
                }
                Color color = surface.Tint;
                float darken = 1f - wetness * surface.Response.x;
                color.r *= darken;
                color.g *= darken;
                color.b *= darken;
                surface.Changed.SetColor(TintId, color);
                if (surface.Roughness > 0f)
                    surface.Changed.SetFloat(RoughnessId, Mathf.Max(.12f, surface.Roughness * (1f - wetness * surface.Response.y)));
                surface.Renderer.SetPropertyBlock(surface.Changed, surface.Slot);
            }
            filmBlock.SetVector(FilmId, new Vector4(pooled, intensity, clock, 0f));
            foreach (Renderer film in films)
            {
                film.enabled = pooled > .025f;
                if (film.enabled) film.SetPropertyBlock(filmBlock);
            }
        }

        private bool RoofAbove(Vector3 location)
        {
            Vector3 local = shelter.InverseTransformPoint(location);
            if (local.y < RoofHeight + RoofSlope * local.z && InsideRoof(local)) return true;
            if (!porchRoof) return false;
            Vector3 porchLocal = porchRoof.transform.InverseTransformPoint(location) - porchRoof.center;
            return porchLocal.y < 0f && Mathf.Abs(porchLocal.x) < porchRoof.size.x * .5f &&
                Mathf.Abs(porchLocal.z) < porchRoof.size.z * .5f;
        }

        private void UpdateExposure(Vector3 position, float seconds, float intensity)
        {
            bool indoors = false;
            if (room)
            {
                Vector3 local = room.transform.InverseTransformPoint(position) - room.center;
                Vector3 half = room.size * .5f;
                indoors = Mathf.Abs(local.x) < half.x && Mathf.Abs(local.y) < half.y && Mathf.Abs(local.z) < half.z;
                Vector3 approach = door.parent.InverseTransformPoint(position) - door.localPosition;
                bool atDoor = Mathf.Abs(approach.z) < 1.12f && Mathf.Abs(approach.x - .46f) < .83f;
                doorAngle = Mathf.MoveTowards(doorAngle, atDoor ? 105f : 0f, 300f * seconds);
                door.localRotation = Quaternion.Euler(0f, -doorAngle, 0f);
            }

            CurrentExposure = indoors ? Exposure.Indoors : RoofAbove(position) ? Exposure.UnderRoof : Exposure.Outdoors;
            if (!rainAudio) return;
            float target = indoors ? Mathf.Lerp(1f, .65f, doorAngle / 105f)
                : CurrentExposure == Exposure.UnderRoof ? .43f : 0f;
            enclosure = Mathf.Lerp(enclosure, target, 1f - Mathf.Exp(-5f * seconds));
            rainAudio.volume = intensity * .68f * Mathf.Lerp(1f, .37f, enclosure);
            muffle.cutoffFrequency = Mathf.Lerp(13000f, 560f, Mathf.Sqrt(enclosure));
        }

        private static bool InsideRoof(Vector3 local) => Mathf.Abs(local.x) < 1.97f && Mathf.Abs(local.z) < 3.15f;
        private float Range(float minimum, float maximum) => Mathf.Lerp(minimum, maximum, (float)random.NextDouble());

        private void OnGUI()
        {
            if (!Application.isPlaying || !initialized) return;
            GUI.Label(new Rect(14, 12, 740, 28), $"1 Clear   2 Light Rain   3 Rain   4 Heavy Rain   5 After Rain   T Fast Dry   |   {Target} / {rate:0.0} mm/h");
        }

        private void OnDestroy()
        {
            if (!initialized) return;
            foreach (WetMaterial surface in surfaces)
                if (surface.Renderer) surface.Renderer.SetPropertyBlock(surface.Original, surface.Slot);
            Shader.SetGlobalVector(FogParamsId, baseFog);
            Shader.SetGlobalVector(FogColorId, baseFogColor);
            Shader.SetGlobalVector(WetnessGlobal, baseWetness);
            Shader.SetGlobalVector(WeatherParamsGlobal, baseWeatherParams);
            if (sun) sun.intensity = baseSun;
            if (sky)
            {
                sky.SetVector(ZenithId, baseZenith);
                sky.SetVector(CloudLookId, baseCloudLook);
                sky.SetFloat(GlowId, baseGlow);
            }
            foreach (var entry in roofMaterials)
                if (entry.renderer) entry.renderer.sharedMaterials = entry.original;
            foreach (Material roof in twoSidedRoofs.Values) Release(roof);
            Release(rainMaterial);
            Release(filmMaterial);
            Release(dropMask);
            Release(weatherProfile);
        }

        private static void Release(UnityEngine.Object resource)
        {
            if (!resource) return;
            if (Application.isPlaying) Destroy(resource);
            else DestroyImmediate(resource);
        }

        private readonly struct Impact
        {
            public readonly float Time;
            public readonly Vector3 Position;
            public Impact(float time, Vector3 position) { Time = time; Position = position; }
        }

        private readonly struct WetMaterial
        {
            public readonly Renderer Renderer;
            public readonly int Slot;
            public readonly Color Tint;
            public readonly float Roughness;
            public readonly Vector2 Response;
            public readonly MaterialPropertyBlock Original, Changed;

            public WetMaterial(Renderer renderer, int slot, Color tint, float roughness, Vector2 response,
                MaterialPropertyBlock original, MaterialPropertyBlock changed)
            {
                Renderer = renderer;
                Slot = slot;
                Tint = tint;
                Roughness = roughness;
                Response = response;
                Original = original;
                Changed = changed;
            }
        }
    }
}
