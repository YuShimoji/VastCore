namespace Vastcore.RegionMap
{
    /// <summary>
    /// 地図・地上の画面を、上位の層（タイトル・飛空艇・一時停止メニュー）から操作するための設定。
    /// 上位の層が無い時（探索シーンを単独で開いた時）は既定値のままで、今までと同じ操作になる。
    /// </summary>
    public static class RegionHost
    {
        /// <summary>true の間、地図・地上・ドローンの入力を読まない（一時停止メニューや会話を開いている時）。</summary>
        public static bool InputBlocked;

        /// <summary>false にすると、Esc で地図へ戻らない（上位の層が Esc を一時停止に使う）。M と ゲームパッドの東ボタンは残る。</summary>
        public static bool EscapeReturnsToMap = true;

        /// <summary>true にすると、地上の視点をマウスの動きで常に回す（カーソルは上位の層がロックする）。false は右ドラッグの時だけ。</summary>
        public static bool MouseLook;

        /// <summary>視点の感度の倍率（1 が既定）。</summary>
        public static float LookSensitivity = 1f;

        /// <summary>true にすると、視点の上下を反転する。</summary>
        public static bool InvertLookY;

        /// <summary>Voyage シェル（タイトル・船内・セーブ連携）配下で動いているか。</summary>
        public static bool HostedByVoyage;

        /// <summary>true の間、地図側の仮音声生成をスキップし、OnMapSound 経由で外部オーディオへ渡す。</summary>
        public static bool ExternalAudioActive;

        /// <summary>3D オープンワールドの基準視野角（VoyageSettings から同期）。</summary>
        public static float FieldOfView = 62f;

        /// <summary>プレイヤーが洞窟内部にいるか（環境音・リバーブ・霧の切替用）。</summary>
        public static bool InsideCave;

        /// <summary>現在進入中のダンジョン名（UI・サウンド連携用）。</summary>
        public static string CurrentDungeonName;

        /// <summary>飛空艇の地図座標（ファストトラベル登録用）。</summary>
        public static bool HasShipMapPosition;
        public static float ShipMapX = 50f;
        public static float ShipMapY = 50f;

        /// <summary>地図 UI 効果音を上位の VoyageAudio へ橋渡しするイベント。</summary>
        public static System.Action<RegionSoundCue, float> OnMapSound;

        /// <summary>3D 空間で地点・洞窟を発見した時の通知。</summary>
        public static System.Action<string> OnWorldDiscoveryToast;

        /// <summary>3D 空間でのジャンプ・着地・バギー衝突・潜水/浮上などを VoyageAudio へ通知する。</summary>
        public static System.Action<string, UnityEngine.Vector3, float> OnWorldSoundEvent;

        public static void RaiseMapSound(RegionSoundCue cue, float pan = 0f)
        {
            OnMapSound?.Invoke(cue, pan);
        }

        public static void RaiseWorldSound(string eventKey, UnityEngine.Vector3 position, float intensity = 1f)
        {
            OnWorldSoundEvent?.Invoke(eventKey, position, intensity);
        }
    }
}
