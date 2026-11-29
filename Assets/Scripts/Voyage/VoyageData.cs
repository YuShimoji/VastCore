using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Voyage
{
    /// <summary>設定（音量・視点・画面・文字）。persistentDataPath の settings.json に保存する。</summary>
    [Serializable]
    public sealed class VoyageSettings
    {
        public float MasterVolume = 0.85f;
        public float MusicVolume = 0.6f;
        public float AmbienceVolume = 0.8f;
        public float EffectsVolume = 0.85f;
        public float InterfaceVolume = 0.7f;
        public float VoiceVolume = 0.7f;
        public float LookSensitivity = 1f;
        public bool InvertY;
        public float FieldOfView = 72f;
        /// <summary>地上の視点をマウスで常に回すか（false は右ドラッグ）。</summary>
        public bool GroundMouseLook = true;
        public bool HeadBob = true;
        public bool Fullscreen = true;
        public bool VSync = true;
        public int QualityLevel = -1;
        /// <summary>会話の文字の速さ（0 遅い・1 普通・2 速い・3 すぐ全部）。</summary>
        public int TextSpeed = 1;

        public static string FilePath
        {
            get { return Path.Combine(Application.persistentDataPath, "settings.json"); }
        }

        public static VoyageSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var loaded = JsonUtility.FromJson<VoyageSettings>(File.ReadAllText(FilePath));
                    if (loaded != null) return loaded;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Voyage] 設定を読めませんでした。既定値を使います: " + e.Message);
            }
            return new VoyageSettings();
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Voyage] 設定を保存できませんでした: " + e.Message);
            }
        }

        /// <summary>画面・視点の設定を Unity と地上側へ反映する（音量は VoyageAudio が毎フレーム読む）。</summary>
        public void Apply()
        {
            RegionHost.LookSensitivity = LookSensitivity;
            RegionHost.InvertLookY = InvertY;
            RegionHost.MouseLook = GroundMouseLook;
            RegionHost.FieldOfView = FieldOfView;
            QualitySettings.vSyncCount = VSync ? 1 : 0;
            if (QualityLevel >= 0 && QualityLevel < QualitySettings.names.Length && QualitySettings.GetQualityLevel() != QualityLevel)
                QualitySettings.SetQualityLevel(QualityLevel, true);
            if (!Application.isEditor)
            {
                FullScreenMode mode = Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
                if (Screen.fullScreenMode != mode) Screen.fullScreenMode = mode;
            }
        }

        public float CharactersPerSecond
        {
            get
            {
                switch (TextSpeed)
                {
                    case 0: return 22f;
                    case 2: return 75f;
                    case 3: return 10000f;
                    default: return 42f;
                }
            }
        }
    }

    /// <summary>セーブ（地域の seed・発見済みの地点・地図の上の船の位置・船内の位置・会話の既読）。</summary>
    [Serializable]
    public sealed class VoyageSave
    {
        public int Version = 1;
        public int Seed = 7;
        public List<int> Discovered = new List<int>();
        public List<int> DiscoveredDungeons = new List<int>();
        public int ExpeditionDaysLeft = -1;
        public float ShipMapX = 50f;
        public float ShipMapY = 50f;
        public bool HasShipPose;
        public float PlayerX, PlayerY, PlayerZ, PlayerYaw;
        public List<string> Flags = new List<string>();
        public float PlaySeconds;
        public string SavedAt;
        /// <summary>次の降下でバギーを近くに降ろす（整備ロボとの会話で決める）。</summary>
        public bool BuggyWithNextDive;

        /// <summary>セーブのファイル名。確認用の自動操作は別の名前にして、遊んでいる記録を上書きしない。</summary>
        public static string FileName = "voyage-save.json";

        public static string FilePath
        {
            get { return Path.Combine(Application.persistentDataPath, FileName); }
        }

        public static bool Exists
        {
            get { return File.Exists(FilePath); }
        }

        public static VoyageSave Load()
        {
            try
            {
                if (File.Exists(FilePath)) return JsonUtility.FromJson<VoyageSave>(File.ReadAllText(FilePath));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Voyage] セーブを読めませんでした: " + e.Message);
            }
            return null;
        }

        public void Write()
        {
            try
            {
                SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(this, true));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Voyage] セーブできませんでした: " + e.Message);
            }
        }

        public bool HasFlag(string flag)
        {
            return Flags.Contains(flag);
        }

        public void SetFlag(string flag)
        {
            if (!string.IsNullOrEmpty(flag) && !Flags.Contains(flag)) Flags.Add(flag);
        }
    }
}
