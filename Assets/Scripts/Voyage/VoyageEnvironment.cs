using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.Voyage
{
    /// <summary>
    /// 船の外の景色（空・太陽・霧・雲海・雲の切れ間の地面）と、船にいる間の描画の設定。
    /// 地図と地上へ移る時は、起動した時の設定へ戻す（地上は RegionWorldSession が自分の空を作る）。
    /// </summary>
    public sealed class VoyageEnvironment : MonoBehaviour
    {
        private struct Snapshot
        {
            public Material Skybox;
            public bool Fog;
            public FogMode FogMode;
            public Color FogColor;
            public float FogDensity, FogStart, FogEnd;
            public AmbientMode AmbientMode;
            public Color AmbientSky, AmbientEquator, AmbientGround, AmbientLight;
            public float AmbientIntensity;
            public Light Sun;
        }

        private static readonly Color Horizon = new Color(0.8f, 0.84f, 0.9f);
        private Snapshot _boot;
        private bool _captured;
        private Material _skybox;
        private Light _sun;
        private Material _cloudLow;
        private Material _cloudHigh;
        private Material _ground;
        private GameObject _outside;

        public Light Sun { get { return _sun; } }

        public static VoyageEnvironment Create(Transform parent, Material skybox)
        {
            var go = new GameObject("Voyage Environment");
            go.transform.SetParent(parent, false);
            var env = go.AddComponent<VoyageEnvironment>();
            env._skybox = skybox;
            env.Build();
            return env;
        }

        private void Build()
        {
            var sunGo = new GameObject("Voyage Sun");
            sunGo.transform.SetParent(transform, false);
            sunGo.transform.rotation = Quaternion.Euler(26f, -38f, 0f);
            _sun = sunGo.AddComponent<Light>();
            _sun.type = LightType.Directional;
            _sun.color = new Color(1f, 0.9f, 0.78f);
            _sun.intensity = 1.3f;
            _sun.shadows = LightShadows.Soft;
            _sun.shadowStrength = 0.92f;
            _sun.enabled = false;

            _outside = new GameObject("Outside");
            _outside.transform.SetParent(transform, false);
            Shader clouds = Resources.Load<Shader>("Voyage/CloudSea");
            Shader ground = Resources.Load<Shader>("Voyage/HazyGround");
            Vector3 sunDir = -sunGo.transform.forward;
            if (clouds != null)
            {
                _cloudLow = new Material(clouds);
                _cloudLow.SetVector("_SunDir", sunDir);
                _cloudLow.SetColor("_Horizon", Horizon);
                Plane("Cloud Sea", -170f, 26000f, _cloudLow);
                _cloudHigh = new Material(clouds);
                _cloudHigh.SetFloat("_Coverage", 0.34f);
                _cloudHigh.SetFloat("_Scale", 0.0016f);
                _cloudHigh.SetVector("_Speed", new Vector4(3f, 0f, -22f, 0f));
                _cloudHigh.SetFloat("_Opacity", 0.55f);
                _cloudHigh.SetFloat("_Seed", 37f);
                _cloudHigh.SetVector("_SunDir", sunDir);
                _cloudHigh.SetColor("_Horizon", Horizon);
                _cloudHigh.SetFloat("_FadeStart", 1800f);
                _cloudHigh.SetFloat("_FadeEnd", 9000f);
                _cloudHigh.renderQueue = 2950;
                Plane("Cloud Wisps", -70f, 20000f, _cloudHigh);
            }
            if (ground != null)
            {
                _ground = new Material(ground);
                _ground.SetColor("_Haze", new Color(0.6f, 0.68f, 0.78f));
                Plane("Ground Below", -1400f, 40000f, _ground);
            }
        }

        private void Plane(string name, float y, float size, Material material)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(_outside.transform, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            var mesh = new Mesh { name = name };
            float h = size * 0.5f;
            mesh.vertices = new[] { new Vector3(-h, 0f, -h), new Vector3(h, 0f, -h), new Vector3(h, 0f, h), new Vector3(-h, 0f, h) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(size, 10f, size));
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>雲の切れ間に見せる地面の絵（地域の地図）。</summary>
        public void SetGroundTexture(Texture2D map)
        {
            if (_ground != null && map != null) _ground.SetTexture("_BaseMap", map);
        }

        /// <summary>起動時（地図の画面が作った後）の描画の設定を覚える。</summary>
        public void CaptureBoot()
        {
            _boot = new Snapshot
            {
                Skybox = RenderSettings.skybox,
                Fog = RenderSettings.fog,
                FogMode = RenderSettings.fogMode,
                FogColor = RenderSettings.fogColor,
                FogDensity = RenderSettings.fogDensity,
                FogStart = RenderSettings.fogStartDistance,
                FogEnd = RenderSettings.fogEndDistance,
                AmbientMode = RenderSettings.ambientMode,
                AmbientSky = RenderSettings.ambientSkyColor,
                AmbientEquator = RenderSettings.ambientEquatorColor,
                AmbientGround = RenderSettings.ambientGroundColor,
                AmbientLight = RenderSettings.ambientLight,
                AmbientIntensity = RenderSettings.ambientIntensity,
                Sun = RenderSettings.sun,
            };
            _captured = true;
        }

        private float _shipAmbientBlend = 1f;
        public ShipRoom CurrentRoom { get; private set; } = ShipRoom.Deck;

        /// <summary>船と景色を見せる（タイトル・船内）。</summary>
        public void EnterShip()
        {
            _outside.SetActive(true);
            _sun.enabled = true;
            if (_skybox != null) RenderSettings.skybox = _skybox;
            RenderSettings.sun = _sun;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Horizon;
            RenderSettings.fogStartDistance = 900f;
            RenderSettings.fogEndDistance = 14000f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.42f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.3f, 0.3f, 0.32f);
            RenderSettings.ambientGroundColor = new Color(0.16f, 0.15f, 0.14f);
            RenderSettings.ambientIntensity = 1f;
            _shipAmbientBlend = 1f;
            CurrentRoom = ShipRoom.Deck;
        }

        /// <summary>屋内・格納庫・甲板に応じて外気・空の回り込みを抑え、実測の室内光へ滑らかに寄せる。</summary>
        public void UpdateShipRoomLighting(ShipRoom room, float dt)
        {
            CurrentRoom = room;
            float target = 0.42f;
            switch (room)
            {
                case ShipRoom.Deck:
                    target = 1.0f;
                    break;
                case ShipRoom.Hangar:
                    target = 0.78f;
                    break;
                case ShipRoom.Corridor:
                    target = 0.55f;
                    break;
            }
            float rate = dt > 0f ? 1f - Mathf.Exp(-dt * 4.5f) : 1f;
            _shipAmbientBlend = Mathf.Lerp(_shipAmbientBlend, target, rate);
            float indoor = 1f - Mathf.Clamp01((_shipAmbientBlend - 0.42f) / 0.58f);
            RenderSettings.ambientIntensity = _shipAmbientBlend;
            RenderSettings.ambientSkyColor = Color.Lerp(new Color(0.36f, 0.42f, 0.52f), new Color(0.28f, 0.25f, 0.22f), indoor * 0.85f);
            RenderSettings.ambientEquatorColor = Color.Lerp(new Color(0.3f, 0.3f, 0.32f), new Color(0.24f, 0.21f, 0.18f), indoor * 0.75f);
            RenderSettings.ambientGroundColor = Color.Lerp(new Color(0.16f, 0.15f, 0.14f), new Color(0.11f, 0.09f, 0.08f), indoor * 0.8f);
            RenderSettings.fogStartDistance = Mathf.Lerp(900f, 1800f, indoor);
        }

        /// <summary>地図と地上へ移る（起動時の設定へ戻す）。</summary>
        public void LeaveShip()
        {
            _outside.SetActive(false);
            _sun.enabled = false;
            if (!_captured) return;
            RenderSettings.skybox = _boot.Skybox;
            RenderSettings.sun = _boot.Sun;
            RenderSettings.fog = _boot.Fog;
            RenderSettings.fogMode = _boot.FogMode;
            RenderSettings.fogColor = _boot.FogColor;
            RenderSettings.fogDensity = _boot.FogDensity;
            RenderSettings.fogStartDistance = _boot.FogStart;
            RenderSettings.fogEndDistance = _boot.FogEnd;
            RenderSettings.ambientMode = _boot.AmbientMode;
            RenderSettings.ambientSkyColor = _boot.AmbientSky;
            RenderSettings.ambientEquatorColor = _boot.AmbientEquator;
            RenderSettings.ambientGroundColor = _boot.AmbientGround;
            RenderSettings.ambientLight = _boot.AmbientLight;
            RenderSettings.ambientIntensity = _boot.AmbientIntensity;
        }
    }
}
