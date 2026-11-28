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
    }
}
