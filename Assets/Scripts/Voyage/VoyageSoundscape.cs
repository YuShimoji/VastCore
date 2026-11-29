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
        private readonly List<string> _keyScratch = new List<string>();
        private RegionBiome _biome = RegionBiome.Grassland;
        private float _biomeTimer;
        private float _cityNear;
        private string _groupShown;
        private float _groupHold;
        private float _stepPhase;
        private bool _hadFoot;
        private bool _wasDiving;
        private GameObject _vehicleHost;
        private VoyageLoop _vehicleLoop;
        private float _vehicleFadeOut;
        private VoyageLoop _droneLoop;
        private Vector3 _lastDronePos;
        private bool _hadDronePos;

        private static readonly (float Dx, float Dy, float Weight)[] SampleKernel =
        {
            (0f, 0f, 0.34f),
            (1.4f, 0f, 0.165f),
            (-1.4f, 0f, 0.165f),
            (0f, 1.4f, 0.165f),
            (0f, -1.4f, 0.165f),
        };

        /// <summary>船内のラジオで選んだ曲（null は場面の曲）。"off" は無音。</summary>
        public string RadioOverride;

        public VoyageSoundscape(VoyageAudio audio)
        {
            _audio = audio;
        }

        private static bool IsEnclosedRoom(ShipRoom room)
        {
            return room == ShipRoom.Bridge || room == ShipRoom.Galley || room == ShipRoom.Quarters || room == ShipRoom.Shower || room == ShipRoom.Storage;
        }

        public void Tick(SoundPlace place, ShipRoom room, RegionExplorer explorer)
        {
            _weights.Clear();
            switch (place)
            {
                case SoundPlace.Title:
                    _audio.SetMusic("music_title", "music_ship");
                    _audio.SetReverb(VoyageReverbKind.OpenAir);
                    _weights["amb_wind_high"] = 0.7f;
                    _weights["amb_ship_engine"] = 0.14f;
                    break;
                case SoundPlace.Ship:
                    ShipMusic();
                    ShipAmbience(room);
                    _audio.SetReverb(IsEnclosedRoom(room) ? VoyageReverbKind.ShipInterior : VoyageReverbKind.OpenAir);
                    break;
                case SoundPlace.Map:
                    // 地図は艦橋の端末で見ている。船の中の音のまま、音楽だけを地図の曲にする
                    if (string.IsNullOrEmpty(RadioOverride)) _audio.SetMusic("music_map", "music_ship");
                    else ShipMusic();
                    ShipAmbience(ShipRoom.Bridge);
                    _weights["amb_terminal_hum"] = 0.35f;
                    _audio.SetReverb(VoyageReverbKind.ShipInterior);
                    break;
                case SoundPlace.Ground:
                case SoundPlace.Drone:
                    GroundSound(place, explorer);
                    break;
                default:
                    _audio.SetMusic();
                    _audio.SetReverb(VoyageReverbKind.OpenAir);
                    break;
            }
            _audio.SetAmbience(_weights);
            if (place != SoundPlace.Ground) StopVehicle(true);
            if (place != SoundPlace.Ground && place != SoundPlace.Drone) StopDrone();
            if (place != SoundPlace.Ground)
            {
                _hadFoot = false;
                _wasDiving = false;
            }
        }

        private void ShipMusic()
        {
            if (RadioOverride == "off") _audio.SetMusic();
            else if (!string.IsNullOrEmpty(RadioOverride)) _audio.SetMusic(RadioOverride, "music_ship");
            else _audio.SetMusic("music_ship", "music_map");
        }

        private void ShipAmbience(ShipRoom room)
        {
            bool enclosed = IsEnclosedRoom(room);
            _weights["amb_ship_roomtone"] = enclosed ? 0.78f : room == ShipRoom.Hangar ? 0.45f : 0.16f;
            // 3D プロペラ音源（左右ナセル各 1 本）との 3 重鳴りを避け、2D 機関音は室内ハミングのみ控えめに残す
            _weights["amb_ship_engine"] = enclosed ? 0.16f : 0.04f;
            _weights["amb_energy_hum"] = room == ShipRoom.Bridge || room == ShipRoom.Storage ? 0.35f : 0.1f;
            float wind;
            switch (room)
            {
                case ShipRoom.Deck: wind = 0.95f; break;
                case ShipRoom.Hangar: wind = 0.45f; break;
                case ShipRoom.Corridor: wind = 0.28f; break;
                default: wind = 0.12f; break;
            }
            _weights["amb_wind_high"] = wind;
        }

        // ---- 地上 ----

        private void GroundSound(SoundPlace place, RegionExplorer explorer)
        {
            RegionWorldSession session = explorer != null ? explorer.WorldSession : null;
            RegionData region = explorer != null ? explorer.Region : null;
            if (session == null || region == null || session.Streamer == null || session.Streamer.Coordinates == null)
            {
                _audio.SetMusic("music_ground", "music_map");
                _audio.SetReverb(RegionHost.InsideCave ? VoyageReverbKind.Cave : VoyageReverbKind.OpenAir);
                _weights["amb_wind_plains"] = 0.35f;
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

            float sunElev = RenderSettings.sun != null ? -RenderSettings.sun.transform.forward.y : 0.55f;
            float dayWeight = Mathf.InverseLerp(-0.04f, 0.24f, sunElev);
            float nightWeight = Mathf.InverseLerp(0.20f, -0.06f, sunElev);

            for (int i = 0; i < SampleKernel.Length; i++)
            {
                float sx = Mathf.Clamp(mapX + SampleKernel[i].Dx, 0f, RegionData.MapUnits);
                float sy = Mathf.Clamp(mapY + SampleKernel[i].Dy, 0f, RegionData.MapUnits);
                BiomeAmbience(region.BiomeAtMap(sx, sy), SampleKernel[i].Weight, dayWeight, nightWeight, _weights);
            }
            if (_cityNear > 0.01f) AddWeight(_weights, "amb_city_distant", _cityNear * 0.7f);

            float groundHeight = session.Streamer.SampleGroundHeight(east, south);
            float agl = Mathf.Max(0f, height - groundHeight);
            float highFactor = Mathf.InverseLerp(25f, 220f, agl);
            if (highFactor > 0.01f)
            {
                ScaleAllBeds(1f - highFactor * 0.65f, "amb_wind_high");
                AddWeight(_weights, "amb_wind_high", highFactor * 0.75f);
            }

            bool divingNow = session.DiveController != null && session.DiveController.IsTransitioning;
            if (divingNow && !session.DiveController.IsAscending)
            {
                if (!_wasDiving)
                {
                    string rushCue = _audio.FirstAvailable("sfx_dive_wind_rush", "amb_wind_high");
                    _audio.Play(rushCue, AudioBus.Effects, 0.75f, 0.04f, 1.0f);
                }
                AddWeight(_weights, "amb_wind_high", 0.85f);
            }
            _wasDiving = divingNow;

            if (RegionHost.InsideCave)
            {
                _audio.SetReverb(VoyageReverbKind.Cave);
                ScaleAllBeds(0.10f, null);
                _weights["amb_ship_roomtone"] = 0.48f;
                _weights["amb_wind_high"] = 0.14f;
                UpdateDrone(session, false);
                StopVehicle(false);
                RegionLocomotionManager caveLoco = session.Locomotion;
                if (caveLoco != null && caveLoco.IsEnabled)
                    UpdateFootsteps(caveLoco.Foot, east, south);
                return;
            }
            _audio.SetReverb(VoyageReverbKind.OpenAir);

            if (place == SoundPlace.Drone)
            {
                AddWeight(_weights, "amb_wind_high", 0.75f);
                ScaleAllBeds(0.45f, "amb_wind_high");
                UpdateDrone(session, true);
                return;
            }

            UpdateDrone(session, session.Drone != null && session.Drone.IsActive);
            RegionLocomotionManager loco = session.Locomotion;
            if (loco == null || !loco.IsEnabled)
            {
                StopVehicle(false);
                return;
            }
            if (loco.Mode == LocomotionMode.Vehicle)
            {
                _hadFoot = false;
                UpdateVehicle(loco);
                return;
            }
            StopVehicle(false);
            UpdateFootsteps(loco.Foot, east, south);
        }

        private void ScaleAllBeds(float scale, string preserveCue)
        {
            _keyScratch.Clear();
            foreach (string key in _weights.Keys) _keyScratch.Add(key);
            for (int i = 0; i < _keyScratch.Count; i++)
            {
                string key = _keyScratch[i];
                if (key != preserveCue) _weights[key] *= scale;
            }
        }

        private static void AddWeight(Dictionary<string, float> w, string cue, float amount)
        {
            if (amount <= 0.001f) return;
            w.TryGetValue(cue, out float cur);
            w[cue] = Mathf.Clamp01(cur + amount);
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

        private static void BiomeAmbience(RegionBiome biome, float share, float dayWeight, float nightWeight, Dictionary<string, float> w)
        {
            switch (biome)
            {
                case RegionBiome.Forest:
                case RegionBiome.Taiga:
                    AddWeight(w, "amb_forest", 0.9f * share);
                    AddWeight(w, "amb_birds_day", 0.4f * share * dayWeight);
                    AddWeight(w, "amb_crickets", 0.35f * share * nightWeight);
                    AddWeight(w, "amb_wind_plains", 0.2f * share);
                    break;
                case RegionBiome.Rainforest:
                    AddWeight(w, "amb_rainforest", 0.9f * share);
                    AddWeight(w, "amb_forest", 0.45f * share);
                    break;
                case RegionBiome.Desert:
                    AddWeight(w, "amb_wind_desert", 0.9f * share);
                    break;
                case RegionBiome.Ocean:
                case RegionBiome.Coast:
                    AddWeight(w, "amb_shore_waves", 0.95f * share);
                    AddWeight(w, "amb_wind_plains", 0.35f * share);
                    break;
                case RegionBiome.River:
                case RegionBiome.Lake:
                    AddWeight(w, "amb_stream", 0.85f * share);
                    AddWeight(w, "amb_birds_day", 0.4f * share * dayWeight);
                    AddWeight(w, "amb_crickets", 0.35f * share * nightWeight);
                    AddWeight(w, "amb_wind_plains", 0.25f * share);
                    break;
                case RegionBiome.Snow:
                case RegionBiome.Tundra:
                    AddWeight(w, "amb_snow_wind", 0.9f * share);
                    AddWeight(w, "amb_wind_high", 0.3f * share);
                    break;
                case RegionBiome.Rock:
                    AddWeight(w, "amb_wind_high", 0.6f * share);
                    AddWeight(w, "amb_wind_plains", 0.35f * share);
                    break;
                case RegionBiome.Savanna:
                    AddWeight(w, "amb_wind_plains", 0.8f * share);
                    AddWeight(w, "amb_wind_desert", 0.25f * share);
                    AddWeight(w, "amb_crickets", (0.35f + 0.45f * nightWeight) * share);
                    AddWeight(w, "amb_birds_day", 0.25f * share * dayWeight);
                    break;
                default:
                    AddWeight(w, "amb_wind_plains", 0.75f * share);
                    AddWeight(w, "amb_birds_day", 0.5f * share * dayWeight);
                    AddWeight(w, "amb_crickets", (0.15f + 0.65f * nightWeight) * share);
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

        private void UpdateFootsteps(RegionFootController foot, double east, double south)
        {
            if (foot == null) return;
            Vector3 position = foot.Root.position;
            if (!_hadFoot)
            {
                _hadFoot = true;
                _stepPhase = 0.5f;
                return;
            }
            float speed = foot.HorizontalSpeed;
            if (!foot.IsGrounded || speed < 0.5f)
            {
                // 止まった・飛んだ直後の着地次歩はすぐ鳴らす
                _stepPhase = Mathf.Max(_stepPhase, 0.72f);
                return;
            }
            float rate = 1.7f + Mathf.Sqrt(speed) * 0.32f;
            _stepPhase += rate * Time.deltaTime;
            if (_stepPhase < 1f) return;
            _stepPhase -= 1f;

            string cue = RegionHost.InsideCave
                ? "foot_stone"
                : (foot.IsWading
                    ? "foot_water"
                    : (_cityNear > 0.75f && foot.CurrentGround == RegionGround.Walk ? "foot_concrete" : GroundFootCue(_biome, foot.CurrentGround)));
            string chosen = _audio.FirstAvailable(cue, cue == "foot_leaves" ? "foot_grass" : "foot_stone", "foot_grass");
            float loud = Mathf.Lerp(0.42f, 0.82f, Mathf.InverseLerp(2f, 14f, speed));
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
            _vehicleFadeOut = 0.45f;
            Transform buggy = loco.Buggy.Root;
            _vehicleHost.transform.position = buggy.position;
            float speed = loco.Buggy.SpeedMps;
            float maxSpeed = Mathf.Max(10f, loco.Buggy.MaxSpeedMps);
            float throttle = loco.Buggy.NormalizedThrottle;
            _vehicleLoop.Level = Mathf.Clamp(0.55f + speed / maxSpeed * 0.35f + throttle * 0.15f, 0.5f, 1f);
            _vehicleLoop.Pitch = Mathf.Lerp(0.72f, 1.55f, Mathf.InverseLerp(0f, maxSpeed, speed)) + throttle * 0.12f;
        }

        private void StopVehicle(bool immediate)
        {
            if (_vehicleHost == null) return;
            if (immediate || _vehicleLoop == null || _vehicleFadeOut <= 0f)
            {
                Object.Destroy(_vehicleHost);
                _vehicleHost = null;
                _vehicleLoop = null;
                _vehicleFadeOut = 0f;
                return;
            }
            _vehicleLoop.Level = 0f;
            _vehicleFadeOut -= Time.unscaledDeltaTime;
        }

        private void UpdateDrone(RegionWorldSession session, bool active)
        {
            if (!active || session.Drone == null)
            {
                StopDrone();
                return;
            }
            Transform anchor = session.Drone.SoundAnchor != null ? session.Drone.SoundAnchor : session.Drone.transform;
            if (_droneLoop == null)
            {
                _droneLoop = VoyageLoop.Attach(anchor.gameObject, "sfx_drone_prop_loop", AudioBus.Effects, 0.58f, 45f);
                _lastDronePos = anchor.position;
                _hadDronePos = true;
            }
            _droneLoop.Level = 1f;
            float dt = Time.deltaTime;
            if (_hadDronePos && dt > 0.001f)
            {
                Vector3 v = (anchor.position - _lastDronePos) / dt;
                float hSpeed = new Vector2(v.x, v.z).magnitude;
                float climb = Mathf.Clamp(v.y, -15f, 15f) / 15f;
                float targetPitch = Mathf.Lerp(0.88f, 1.24f, Mathf.Clamp01(hSpeed / 36f)) + climb * 0.08f;
                _droneLoop.Pitch = Mathf.Lerp(_droneLoop.Pitch, Mathf.Clamp(targetPitch, 0.8f, 1.35f), 1f - Mathf.Exp(-dt * 5f));
            }
            _lastDronePos = anchor.position;
            _hadDronePos = true;
        }

        private void StopDrone()
        {
            if (_droneLoop != null) Object.Destroy(_droneLoop);
            _droneLoop = null;
            _hadDronePos = false;
        }
    }
}
