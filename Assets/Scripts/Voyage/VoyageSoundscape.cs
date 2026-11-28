using System.Collections.Generic;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Voyage
{
    /// <summary>今どこにいるか（音楽と環境音を決める材料）。</summary>
    public enum SoundPlace
    {
        Silent,
        Title,
        Ship,
        Map,
        Ground,
        Drone,
    }

    /// <summary>船内の部屋（環境音の重みを変える）。</summary>
    public enum ShipRoom
    {
        None,
        Bridge,
        Galley,
        Quarters,
        Shower,
        Storage,
        Hangar,
        Deck,
        Corridor,
    }

    /// <summary>
    /// 場面に合わせて音楽と環境音を選び、地上では足元の生態系と都市までの距離で重みを変える。
    /// 足音・バギー・ドローンの音もここで鳴らす（地上の部品は Vastcore.RegionMap の側にあり、音を持たないため）。
    /// </summary>
    public sealed class VoyageSoundscape
    {
        private readonly VoyageAudio _audio;
        private readonly Dictionary<string, float> _weights = new Dictionary<string, float>();
        private RegionBiome _biome = RegionBiome.Grassland;
        private float _biomeTimer;
        private float _cityNear;
        private string _groupShown;
        private float _groupHold;
        private float _stepPhase;
        private Vector3 _lastFoot;
        private bool _hadFoot;
        private GameObject _vehicleHost;
        private VoyageLoop _vehicleLoop;
        private VoyageLoop _droneLoop;

        /// <summary>船内のラジオで選んだ曲（null は場面の曲）。"off" は無音。</summary>
        public string RadioOverride;

        public VoyageSoundscape(VoyageAudio audio)
        {
            _audio = audio;
        }

        public void Tick(SoundPlace place, ShipRoom room, RegionExplorer explorer)
        {
            _weights.Clear();
            switch (place)
            {
                case SoundPlace.Title:
                    _audio.SetMusic("music_title", "music_ship");
                    _weights["amb_wind_high"] = 0.7f;
                    _weights["amb_ship_engine"] = 0.25f;
                    break;
                case SoundPlace.Ship:
                    ShipMusic();
                    ShipAmbience(room);
                    break;
                case SoundPlace.Map:
                    // 地図は艦橋の端末で見ている。船の中の音のまま、音楽だけを地図の曲にする
                    if (string.IsNullOrEmpty(RadioOverride)) _audio.SetMusic("music_map", "music_ship");
                    else ShipMusic();
                    ShipAmbience(ShipRoom.Bridge);
                    _weights["amb_terminal_hum"] = 0.35f;
                    break;
                case SoundPlace.Ground:
                case SoundPlace.Drone:
                    GroundSound(place, explorer);
                    break;
                default:
                    _audio.SetMusic();
                    break;
            }
            _audio.SetAmbience(_weights);
            if (place != SoundPlace.Ground) StopVehicle();
            if (place != SoundPlace.Ground && place != SoundPlace.Drone) StopDrone();
            if (place != SoundPlace.Ground) _hadFoot = false;
        }

        private void ShipMusic()
        {
            if (RadioOverride == "off") _audio.SetMusic();
            else if (!string.IsNullOrEmpty(RadioOverride)) _audio.SetMusic(RadioOverride, "music_ship");
            else _audio.SetMusic("music_ship", "music_map");
        }

        private void ShipAmbience(ShipRoom room)
        {
            _weights["amb_ship_roomtone"] = 0.8f;
            _weights["amb_ship_engine"] = room == ShipRoom.Hangar ? 0.75f : 0.4f;
            _weights["amb_energy_hum"] = room == ShipRoom.Bridge || room == ShipRoom.Storage ? 0.35f : 0.12f;
            float wind;
            switch (room)
            {
                case ShipRoom.Deck: wind = 0.95f; break;
                case ShipRoom.Hangar: wind = 0.45f; break;
                case ShipRoom.Corridor: wind = 0.3f; break;
                default: wind = 0.14f; break;
            }
            _weights["amb_wind_high"] = wind;
            if (room == ShipRoom.Deck) _weights["amb_ship_engine"] = 0.6f;
        }

        // ---- 地上 ----

        private void GroundSound(SoundPlace place, RegionExplorer explorer)
        {
            RegionWorldSession session = explorer != null ? explorer.WorldSession : null;
            RegionData region = explorer != null ? explorer.Region : null;
            if (session == null || region == null || session.Streamer == null || session.Streamer.Coordinates == null)
            {
                _audio.SetMusic("music_ground", "music_map");
                return;
            }

            Transform listener = place == SoundPlace.Drone && session.Drone != null && session.Drone.CameraRig != null
                ? session.Drone.CameraRig.DroneCamera.transform
                : (session.Locomotion != null && session.Locomotion.IsEnabled ? session.Locomotion.ActiveAgent.Root : session.WorldCamera.transform);
            Vector3 p = listener.position;
            double east, south;
            float height;
            session.Streamer.Coordinates.LocalToWorld(p.x, p.y, p.z, out east, out height, out south);
            float mapX, mapY;
            session.Streamer.Coordinates.WorldMetersToMap(east, south, out mapX, out mapY);

            _biomeTimer -= Time.unscaledDeltaTime;
            if (_biomeTimer <= 0f)
            {
                _biomeTimer = 0.5f;
                _biome = region.BiomeAtMap(Mathf.Clamp(mapX, 0f, RegionData.MapUnits), Mathf.Clamp(mapY, 0f, RegionData.MapUnits));
                _cityNear = CityNearness(region, mapX, mapY);
            }

            // 音楽は生態系のまとまりで選ぶ。境目を行き来しても曲が揺れないよう、8 秒続いてから替える
            string group = MusicGroup(_biome);
            if (group != _groupShown)
            {
                _groupHold += Time.unscaledDeltaTime;
                if (_groupShown == null || _groupHold > 8f)
                {
                    _groupShown = group;
                    _groupHold = 0f;
                }
            }
            else
            {
                _groupHold = 0f;
            }
            _audio.SetMusic("music_" + _groupShown, "music_ground", "music_map");

            BiomeAmbience(_biome, _weights);
            if (_cityNear > 0.01f) _weights["amb_city_distant"] = _cityNear * 0.7f;

            if (place == SoundPlace.Drone)
            {
                _weights["amb_wind_high"] = 0.75f;
                ScaleBiomeBeds(0.45f);
                UpdateDrone(session, true);
                return;
            }

            UpdateDrone(session, session.Drone != null && session.Drone.IsActive);
            RegionLocomotionManager loco = session.Locomotion;
            if (loco == null || !loco.IsEnabled) return;
            if (loco.Mode == LocomotionMode.Vehicle)
            {
                _hadFoot = false;
                UpdateVehicle(loco);
                return;
            }
            StopVehicle();
            UpdateFootsteps(session, loco.Foot.Root, loco.Foot.Velocity, east, south);
        }

        private void ScaleBiomeBeds(float scale)
        {
            var keys = new List<string>(_weights.Keys);
            for (int i = 0; i < keys.Count; i++)
                if (keys[i] != "amb_wind_high") _weights[keys[i]] *= scale;
        }

        private static float CityNearness(RegionData region, float mapX, float mapY)
        {
            if (region.Development == null) return 0f;
            float a = Vector2.Distance(new Vector2(mapX, mapY), new Vector2(region.Development.PrimaryCity.X, region.Development.PrimaryCity.Y));
            float b = Vector2.Distance(new Vector2(mapX, mapY), new Vector2(region.Development.SecondaryCity.X, region.Development.SecondaryCity.Y));
            // 地図の単位で 3 以内は街の音がはっきり、12 より遠いと聞こえない
            float d = Mathf.Min(a, b * 1.3f);
            return Mathf.Clamp01(1f - Mathf.InverseLerp(3f, 12f, d));
        }

        public static string MusicGroup(RegionBiome biome)
        {
            switch (biome)
            {
                case RegionBiome.Forest:
                case RegionBiome.Rainforest:
                case RegionBiome.Taiga:
                    return "forest";
                case RegionBiome.Desert:
                    return "desert";
                case RegionBiome.Ocean:
                case RegionBiome.Coast:
                case RegionBiome.Lake:
                case RegionBiome.River:
                    return "coast";
                case RegionBiome.Snow:
                case RegionBiome.Tundra:
                    return "snow";
                case RegionBiome.Rock:
                    return "highland";
                default:
                    return "plains";
            }
        }

        private static void BiomeAmbience(RegionBiome biome, Dictionary<string, float> w)
        {
            switch (biome)
            {
                case RegionBiome.Forest:
                case RegionBiome.Taiga:
                    w["amb_forest"] = 0.9f;
                    w["amb_birds_day"] = 0.35f;
                    w["amb_wind_plains"] = 0.2f;
                    break;
                case RegionBiome.Rainforest:
                    w["amb_rainforest"] = 0.9f;
                    w["amb_forest"] = 0.45f;
                    break;
                case RegionBiome.Desert:
                    w["amb_wind_desert"] = 0.9f;
                    break;
                case RegionBiome.Ocean:
                case RegionBiome.Coast:
                    w["amb_shore_waves"] = 0.95f;
                    w["amb_wind_plains"] = 0.35f;
                    break;
                case RegionBiome.River:
                case RegionBiome.Lake:
                    w["amb_stream"] = 0.8f;
                    w["amb_birds_day"] = 0.4f;
                    w["amb_wind_plains"] = 0.3f;
                    break;
                case RegionBiome.Snow:
                case RegionBiome.Tundra:
                    w["amb_snow_wind"] = 0.9f;
                    w["amb_wind_high"] = 0.3f;
                    break;
                case RegionBiome.Rock:
                    w["amb_wind_high"] = 0.6f;
                    w["amb_wind_plains"] = 0.35f;
                    break;
                default:
                    w["amb_wind_plains"] = 0.75f;
                    w["amb_birds_day"] = 0.45f;
                    w["amb_crickets"] = 0.25f;
                    break;
            }
        }

        /// <summary>足元の音（生態系と地面の種類から決める）。</summary>
        public static string GroundFootCue(RegionBiome biome, RegionGround ground)
        {
            if (ground == RegionGround.Steep || ground == RegionGround.Scramble || ground == RegionGround.Cliff) return "foot_gravel";
            if (ground == RegionGround.Ford) return "foot_water";
            switch (biome)
            {
                case RegionBiome.Desert:
                case RegionBiome.Coast:
                case RegionBiome.Ocean:
                    return "foot_sand";
                case RegionBiome.Snow:
                case RegionBiome.Tundra:
                    return "foot_snow";
                case RegionBiome.Rock:
                    return "foot_stone";
                case RegionBiome.Forest:
                case RegionBiome.Taiga:
                case RegionBiome.Rainforest:
                    return "foot_leaves";
                default:
                    return "foot_grass";
            }
        }

        private void UpdateFootsteps(RegionWorldSession session, Transform foot, Vector3 velocity, double east, double south)
        {
            Vector3 position = foot.position;
            if (!_hadFoot)
            {
                _hadFoot = true;
                _lastFoot = position;
                _stepPhase = 0.5f;
                return;
            }
            _lastFoot = position;
            var flat = new Vector3(velocity.x, 0f, velocity.z);
            float speed = flat.magnitude;
            if (speed < 0.6f || Mathf.Abs(velocity.y) > 4f)
            {
                // 止まった後の最初の一歩はすぐ鳴らす
                _stepPhase = Mathf.Max(_stepPhase, 0.7f);
                return;
            }
            // 歩幅の数え方: 速いほど回数は増えるが、速さに比例はしない（走っても足の回転は 1.5 倍程度）
            float rate = 1.7f + Mathf.Sqrt(speed) * 0.32f;
            _stepPhase += rate * Time.deltaTime;
            if (_stepPhase < 1f) return;
            _stepPhase -= 1f;
            RegionGround ground = session.Streamer.SampleGroundType(east, south);
            string cue = GroundFootCue(_biome, ground);
            string chosen = _audio.FirstAvailable(cue, cue == "foot_leaves" ? "foot_grass" : "foot_stone", "foot_grass");
            float loud = Mathf.Lerp(0.45f, 0.8f, Mathf.InverseLerp(2f, 14f, speed));
            _audio.PlayAt(chosen, AudioBus.Effects, position, loud, 0.08f, 25f);
        }

        // ---- 乗り物とドローン ----

        private void UpdateVehicle(RegionLocomotionManager loco)
        {
            if (_vehicleLoop == null)
            {
                _vehicleHost = new GameObject("Buggy Engine Sound");
                _vehicleLoop = VoyageLoop.Attach(_vehicleHost, "sfx_buggy_engine_loop", AudioBus.Effects, 0.75f, 60f);
            }
            Transform buggy = loco.Buggy.Root;
            _vehicleHost.transform.position = buggy.position;
            float speed = loco.Buggy.Velocity.magnitude;
            _vehicleLoop.Level = 1f;
            _vehicleLoop.Pitch = Mathf.Lerp(0.75f, 1.45f, Mathf.InverseLerp(0f, 26f, speed));
        }

        private void StopVehicle()
        {
            if (_vehicleHost != null) Object.Destroy(_vehicleHost);
            _vehicleHost = null;
            _vehicleLoop = null;
        }

        private void UpdateDrone(RegionWorldSession session, bool active)
        {
            if (!active || session.Drone == null)
            {
                StopDrone();
                return;
            }
            if (_droneLoop == null)
            {
                _droneLoop = VoyageLoop.Attach(session.Drone.gameObject, "sfx_drone_prop_loop", AudioBus.Effects, 0.6f, 45f);
            }
            _droneLoop.Level = 1f;
        }

        private void StopDrone()
        {
            if (_droneLoop != null) Object.Destroy(_droneLoop);
            _droneLoop = null;
        }
    }
}
