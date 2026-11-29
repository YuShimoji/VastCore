using System.Collections.Generic;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Voyage
{
    /// <summary>
    /// 遊びの入口（Voyage シーンに 1 つだけ置く）。組み立ての順序に意味がある:
    /// 1) 音を聞く AudioListener を先に作る（地図の画面は、聞き手が無い時だけ自分に付ける）。
    /// 2) 地図の画面を作る（カメラが無い時だけ自分のカメラを作るので、船のカメラより先）。
    /// 3) 船・一人称・ロボット・画面を作り、流れ（VoyageFlow）へ渡す。
    /// 模型と材質の型は、シーンを作るエディタのメニューがこの部品の欄へ入れる。
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class VoyageBootstrap : MonoBehaviour
    {
        [Tooltip("URP Lit の材質（船の材質の型）")]
        public Material LitTemplate;
        [Tooltip("船の空（Skybox/Procedural の材質）")]
        public Material Skybox;
        public Texture2D PlankAlbedo;
        public Texture2D PlankNormal;
        public Texture2D ContainerAlbedo;
        public Texture2D ContainerNormal;
        public Texture2D CanvasAlbedo;
        public Texture2D CanvasNormal;
        public Texture2D IronAlbedo;
        public Texture2D IronNormal;
        public List<VoyageProp> Props = new List<VoyageProp>();

        private void Awake()
        {
            VoyageSettings settings = VoyageSettings.Load();
            settings.Apply();
            VoyageSave save = VoyageSave.Load() ?? new VoyageSave();
            RegionHost.HostedByVoyage = true;
            RegionHost.ExternalAudioActive = true;
            RegionHost.EscapeReturnsToMap = false;
            RegionHost.InputBlocked = true;

            VoyageAudio audio = VoyageAudio.Create(transform, settings);

            var explorerGo = new GameObject("Region Explorer");
            RegionExplorer explorer = explorerGo.AddComponent<RegionExplorer>();
            explorer.SetSeed(save.Seed);
            // 地図の画面がコードで作る仮の効果音は使わない（音は VoyageAudio が鳴らす）
            explorer.SoundEnabled = false;
            explorer.Suspended = true;

            VoyageEnvironment env = VoyageEnvironment.Create(transform, Skybox);
            env.CaptureBoot();

            var materials = new ShipMaterials(
                LitTemplate,
                PlankAlbedo,
                PlankNormal,
                ContainerAlbedo,
                ContainerNormal,
                CanvasAlbedo,
                CanvasNormal,
                IronAlbedo,
                IronNormal);
            Airship ship = AirshipBuilder.Build(transform, materials, Props);
            ShipPlayer player = ShipPlayer.Create(transform, settings);
            player.Teleport(ship.transform.TransformPoint(ship.SpawnPoint), ship.SpawnYaw);

            var cinemaGo = new GameObject("Voyage Cinematic Camera");
            cinemaGo.transform.SetParent(transform, false);
            Camera cinema = cinemaGo.AddComponent<Camera>();
            cinema.nearClipPlane = 0.05f;
            cinema.farClipPlane = 15000f;
            cinema.fieldOfView = 50f;
            cinema.depth = 3f;
            var urp = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cinema);
            if (urp != null) urp.renderPostProcessing = true;
            player.View.farClipPlane = 15000f;

            var screens = new VoyageScreens(transform);
            var flow = gameObject.AddComponent<VoyageFlow>();
            flow.Init(settings, save, audio, env, screens, explorer, ship, player, cinema);

            Transform who = player.transform;
            flow.AddRobot(ShipRobot.Create(ship, materials, RobotKind.Guide, "guide", "案内ドローン", "guide", who));
            flow.AddRobot(ShipRobot.Create(ship, materials, RobotKind.Mechanic, "mechanic", "整備ロボ", "mechanic", who));
            flow.AddRobot(ShipRobot.Create(ship, materials, RobotKind.Inventory, "inventory", "在庫ロボ", "inventory", who));
            flow.AddRobot(ShipRobot.Create(ship, materials, RobotKind.Cook, "cook", "調理ロボ", "cook", who));
        }
    }
}
