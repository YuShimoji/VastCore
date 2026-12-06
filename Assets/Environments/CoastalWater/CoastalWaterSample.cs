using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using Vastcore.Water;

namespace Vastcore.CoastalWater
{
    [RequireComponent(typeof(Camera))]
    public sealed class CoastalWaterSample : MonoBehaviour
    {
        [Serializable]
        public sealed class Site
        {
            public string Name = "Shingle beach";
            public Shoreline Shore = new Shoreline();
            [Min(0f)] public float Headlands = 1f;
            [Tooltip("Seed for relief, the dry shoreline, and rock and vegetation placement.")]
            public int LandscapeSeed = 2183;
            public float CameraZ;
            public float FocusZ = 17f;
            public int DefaultSea;
        }

        [Serializable]
        public sealed class LandscapeLook
        {
            public Texture2D RockAlbedo;
            public Texture2D RockNormal;
            public Texture2D RockRoughness;
            public Texture2D GravelAlbedo;
            public Texture2D GravelNormal;
            public Texture2D LeafAlbedo;
            public GameObject[] Outcrops;
            public GameObject ShortGrass;
            public GameObject LooseGravel;
            public GameObject ShoreShelf;
            public GameObject RoadVerge;
        }

        public Shader OceanShader;
        public Shader ShoreShader;
        public Shader SkyShader;
        public Shader GroundShader;
        public Texture2D Sand;
        public Texture2D Asphalt;
        public Texture2D Stone;
        public Texture2D Turf;
        public LandscapeLook Landscape = new LandscapeLook();
        public SeaState[] SeaStates;
        public Site[] Sites;
        [Min(0)] public int StartSite;
        public bool ShowControls = true;

        private Camera sampleCamera;
        private Skybox sky;
        private Material skyMaterial;
        private CoastalGround ground;
        private CoastalWaterRenderer water;
        private int siteIndex;
        private int seaIndex;
        private int viewIndex;
        private float time;
        private bool flat;
        private bool paused;
        private bool controlsOpen;

        private void OnEnable()
        {
            if (Application.isPlaying) OpenSite(StartSite);
        }

        private void OnDisable()
        {
            ClearEnvironment();
            if (sky) sky.material = null;
            if (skyMaterial)
            {
                if (Application.isPlaying) Destroy(skyMaterial);
                else DestroyImmediate(skyMaterial);
            }
            skyMaterial = null;
        }

        public void OpenSite(int index, float? crestOverride = null)
        {
            if (Sites == null || Sites.Length == 0 || SeaStates == null || SeaStates.Length == 0) return;
            if (!sampleCamera) sampleCamera = GetComponent<Camera>();
            var cameraData = sampleCamera.GetUniversalAdditionalCameraData();
            cameraData.requiresColorTexture = true;
            cameraData.requiresDepthTexture = true;
            if (!sky && !TryGetComponent(out sky)) sky = gameObject.AddComponent<Skybox>();
            if (!skyMaterial && SkyShader) skyMaterial = new Material(SkyShader);
            sky.material = skyMaterial;

            ClearEnvironment();
            siteIndex = Mathf.Clamp(index, 0, Sites.Length - 1);
            Site site = Sites[siteIndex];
            Shoreline shore = site.Shore;
            float crest = shore.CrestHeight;
            try
            {
                if (crestOverride.HasValue) shore.CrestHeight = crestOverride.Value;
                ground = new CoastalGround(gameObject.scene, site, this);
                water = new CoastalWaterRenderer(ground.Transform, shore, OceanShader, ShoreShader,
                    ground.ReceivingSurface, ground.SwashObstacles, sceneRefraction: true);
            }
            finally
            {
                shore.CrestHeight = crest;
            }

            seaIndex = Mathf.Clamp(site.DefaultSea, 0, SeaStates.Length - 1);
            PlaceCamera(0);
            SetFrame(seaIndex, 0f, false);
        }

        public void SetFrame(int profile, float seconds, bool flatWater)
        {
            seaIndex = Mathf.Clamp(profile, 0, SeaStates.Length - 1);
            time = seconds;
            flat = flatWater;
            water?.Render(SeaStates[seaIndex], time, flat);
        }

        public void PlaceCamera(int view)
        {
            Site site = Sites[siteIndex];
            Shoreline shore = site.Shore;
            bool road = shore.Bank == BankType.Barrier;
            viewIndex = (view + 3) % 3;
            float z = site.CameraZ;
            float across = road ? 4.6f : 5.4f;
            float height = shore.ReceivingY(across) + 1.68f;
            float targetZ = z + 33f;
            float targetX = road ? 1.6f : -7.2f;
            float targetY = shore.SeaLevel + (road ? 1.72f : 0.18f);
            if (viewIndex == 1)
            {
                across = road ? 10.4f : 12.2f;
                height = shore.SeaLevel + 6.4f;
                z += 6.0f;
                targetZ += 10.0f;
                targetX = -6.2f;
            }
            if (viewIndex == 2)
            {
                across = 32f;
                height = shore.SeaLevel + 16.8f;
                z -= 3.0f;
                targetZ += 54.0f;
                targetX = -22.0f;
            }

            Vector3 position = new Vector3(shore.X(across, z), height, z);
            Vector3 look = new Vector3(shore.X(targetX, targetZ), targetY, targetZ);
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(look - position));
            if (sampleCamera) sampleCamera.fieldOfView = viewIndex == 2 ? 48f : 52f;
        }

        private void Update()
        {
            if (water == null) return;
            Keyboard key = Keyboard.current;
            if (key != null)
            {
                if (ShowControls && key.f1Key.wasPressedThisFrame) controlsOpen = !controlsOpen;
                if (key.digit1Key.wasPressedThisFrame) OpenSite(0);
                if (key.digit2Key.wasPressedThisFrame) OpenSite(1);
                if (key.digit3Key.wasPressedThisFrame) OpenSite(2);
                if (key.nKey.wasPressedThisFrame) OpenSite((siteIndex + 1) % Sites.Length);
                if (key.tabKey.wasPressedThisFrame) seaIndex = (seaIndex + 1) % SeaStates.Length;
                if (key.cKey.wasPressedThisFrame) PlaceCamera(viewIndex + 1);
                if (key.bKey.wasPressedThisFrame) flat = !flat;
                if (key.spaceKey.wasPressedThisFrame) paused = !paused;
                if (key.homeKey.wasPressedThisFrame) PlaceCamera(0);
                if (viewIndex == 0) Walk(key);
            }
            if (!paused) time += Time.deltaTime;
            SetFrame(seaIndex, time, flat);
        }

        private void Walk(Keyboard key)
        {
            float side = (key.dKey.isPressed ? 1f : 0f) - (key.aKey.isPressed ? 1f : 0f);
            float ahead = (key.wKey.isPressed ? 1f : 0f) - (key.sKey.isPressed ? 1f : 0f);
            float turn = (key.eKey.isPressed ? 1f : 0f) - (key.qKey.isPressed ? 1f : 0f);
            if (turn != 0f) transform.rotation = Quaternion.AngleAxis(turn * 64f * Time.deltaTime, Vector3.up) * transform.rotation;
            if (side == 0f && ahead == 0f) return;
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 movement = Vector3.ClampMagnitude(forward * ahead + Vector3.Cross(Vector3.up, forward) * side, 1f);
            Shoreline shore = Sites[siteIndex].Shore;
            float speed = key.leftShiftKey.isPressed || key.rightShiftKey.isPressed ? 4.6f : 2.3f;
            Vector3 position = transform.position + movement * (speed * Time.deltaTime);
            position.z = Mathf.Clamp(position.z, shore.StartZ + 2f, shore.EndZ - 2f);
            float minimum = shore.Bank == BankType.Barrier ? shore.BarrierWidth + 0.4f : 0.6f;
            float maximum = Mathf.Max(minimum, shore.ReceivingWidth - 0.4f);
            float distance = Mathf.Clamp(position.x - shore.X(0f, position.z), minimum, maximum);
            position.x = shore.X(distance, position.z);
            position.y = ground.Elevation(distance, position.z) + 1.68f;
            transform.position = position;
        }

        private void OnGUI()
        {
            if (!ShowControls || water == null) return;
            string view = viewIndex == 0 ? "Eye level" : viewIndex == 1 ? "Mid" : "Far";
            string title = $"{Sites[siteIndex].Name}   |   {SeaStates[seaIndex].name}   |   {view}";
            if (flat) title += "   |   Flat water";
            if (paused) title += "   |   Paused";
            float width = Mathf.Min(controlsOpen ? 330 : 156, Screen.width - 24);
            var rect = new Rect(Screen.width - width - 12, 12, width, controlsOpen ? 178 : 34);
            GUILayout.BeginArea(rect, GUI.skin.box);
            if (GUILayout.Button(controlsOpen ? "F1 Hide controls" : "F1 Controls")) controlsOpen = !controlsOpen;
            if (controlsOpen)
            {
                GUILayout.Label(title);
                GUILayout.Label("1–3 / N Coast   Tab Sea state   B Flat water\nC Camera   Space Pause waves\nAt eye level: WASD Walk   Q/E Look   Shift Sprint");
                if (GUILayout.Button("Return to eye level (Home)")) PlaceCamera(0);
                if (GUILayout.Button(paused ? "Resume waves" : "Pause waves")) paused = !paused;
            }
            GUILayout.EndArea();
        }

        private void ClearEnvironment()
        {
            water?.Dispose();
            ground?.Dispose();
            water = null;
            ground = null;
        }
    }
}
