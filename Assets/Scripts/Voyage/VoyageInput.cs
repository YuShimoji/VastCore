using UnityEngine;
using UnityEngine.InputSystem;

namespace Vastcore.Voyage
{
    /// <summary>
    /// タイトル・船内・メニュー・会話で使う入力。キーボード・マウスとゲームパッドを同じ名前で読む。
    /// 地図と地上の入力は Vastcore.RegionMap の側が読む（ここでは重ねて読まない）。
    /// </summary>
    public static class VoyageInput
    {
        private const float RepeatDelay = 0.38f;
        private const float RepeatRate = 0.09f;

        private static int _frame = -1;
        private static Vector2Int _navHeld;
        private static float _navTimer;
        private static Vector2Int _navThisFrame;

        /// <summary>最後に使われた機器がゲームパッドか（案内の文字を切り替える）。</summary>
        public static bool UsingGamepad { get; private set; }

        /// <summary>1 フレームに 1 回、最初に呼ぶ（項目の移動の押しっぱなしの繰り返しを数える）。</summary>
        public static void Tick()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            Keyboard k = Keyboard.current;
            Gamepad g = Gamepad.current;
            Mouse m = Mouse.current;
            if (g != null && (g.wasUpdatedThisFrame && (g.leftStick.ReadValue().sqrMagnitude > 0.2f || g.buttonSouth.isPressed || g.dpad.ReadValue().sqrMagnitude > 0f || g.startButton.isPressed || g.rightStick.ReadValue().sqrMagnitude > 0.2f)))
                UsingGamepad = true;
            if ((k != null && k.anyKey.isPressed) || (m != null && (m.delta.ReadValue().sqrMagnitude > 4f || m.leftButton.isPressed)))
                UsingGamepad = false;

            Vector2Int dir = Vector2Int.zero;
            if (k != null)
            {
                if (k.upArrowKey.isPressed || k.wKey.isPressed) dir.y += 1;
                if (k.downArrowKey.isPressed || k.sKey.isPressed) dir.y -= 1;
                if (k.leftArrowKey.isPressed || k.aKey.isPressed) dir.x -= 1;
                if (k.rightArrowKey.isPressed || k.dKey.isPressed) dir.x += 1;
            }
            if (g != null)
            {
                Vector2 stick = g.leftStick.ReadValue();
                Vector2 pad = g.dpad.ReadValue();
                Vector2 v = pad.sqrMagnitude > 0f ? pad : stick;
                if (v.y > 0.55f) dir.y = 1;
                else if (v.y < -0.55f) dir.y = -1;
                if (v.x > 0.55f) dir.x = 1;
                else if (v.x < -0.55f) dir.x = -1;
            }
            _navThisFrame = Vector2Int.zero;
            if (dir != _navHeld)
            {
                _navHeld = dir;
                _navThisFrame = dir;
                _navTimer = RepeatDelay;
            }
            else if (dir != Vector2Int.zero)
            {
                _navTimer -= Time.unscaledDeltaTime;
                if (_navTimer <= 0f)
                {
                    _navThisFrame = dir;
                    _navTimer = RepeatRate;
                }
            }
        }

        /// <summary>メニューの上下（上 = +1）。押した時と、押しっぱなしの繰り返しで 1 回ずつ。</summary>
        public static int NavVertical { get { Tick(); return _navThisFrame.y; } }

        /// <summary>メニューの左右（右 = +1）。</summary>
        public static int NavHorizontal { get { Tick(); return _navThisFrame.x; } }

        public static bool Submit
        {
            get
            {
                Keyboard k = Keyboard.current;
                Gamepad g = Gamepad.current;
                return (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame || k.spaceKey.wasPressedThisFrame))
                       || (g != null && g.buttonSouth.wasPressedThisFrame);
            }
        }

        public static bool Cancel
        {
            get
            {
                Keyboard k = Keyboard.current;
                Gamepad g = Gamepad.current;
                return (k != null && (k.escapeKey.wasPressedThisFrame || k.backspaceKey.wasPressedThisFrame))
                       || (g != null && g.buttonEast.wasPressedThisFrame);
            }
        }

        /// <summary>一時停止（Esc・ゲームパッドの Start）。</summary>
        public static bool Pause
        {
            get
            {
                Keyboard k = Keyboard.current;
                Gamepad g = Gamepad.current;
                return (k != null && k.escapeKey.wasPressedThisFrame) || (g != null && g.startButton.wasPressedThisFrame);
            }
        }

        /// <summary>端末を離れる（Backspace・Tab・ゲームパッドの Select）。</summary>
        public static bool LeaveTerminal
        {
            get
            {
                Keyboard k = Keyboard.current;
                Gamepad g = Gamepad.current;
                return (k != null && (k.backspaceKey.wasPressedThisFrame || k.tabKey.wasPressedThisFrame)) || (g != null && g.selectButton.wasPressedThisFrame);
            }
        }

        /// <summary>船内で調べる・話す（E・左クリック・ゲームパッドの西ボタン）。</summary>
        public static bool Interact
        {
            get
            {
                Keyboard k = Keyboard.current;
                Gamepad g = Gamepad.current;
                Mouse m = Mouse.current;
                return (k != null && (k.eKey.wasPressedThisFrame || k.fKey.wasPressedThisFrame))
                       || (m != null && Cursor.lockState == CursorLockMode.Locked && m.leftButton.wasPressedThisFrame)
                       || (g != null && (g.buttonWest.wasPressedThisFrame || g.buttonSouth.wasPressedThisFrame));
            }
        }

        public static bool Sprint
        {
            get
            {
                Keyboard k = Keyboard.current;
                Gamepad g = Gamepad.current;
                return (k != null && k.leftShiftKey.isPressed) || (g != null && g.leftStickButton.isPressed);
            }
        }

        /// <summary>歩く向き（x = 右、y = 前）。</summary>
        public static Vector2 Move
        {
            get
            {
                Vector2 v = Vector2.zero;
                Keyboard k = Keyboard.current;
                if (k != null)
                {
                    if (k.wKey.isPressed || k.upArrowKey.isPressed) v.y += 1f;
                    if (k.sKey.isPressed || k.downArrowKey.isPressed) v.y -= 1f;
                    if (k.dKey.isPressed || k.rightArrowKey.isPressed) v.x += 1f;
                    if (k.aKey.isPressed || k.leftArrowKey.isPressed) v.x -= 1f;
                }
                Gamepad g = Gamepad.current;
                if (g != null)
                {
                    Vector2 s = g.leftStick.ReadValue();
                    if (s.sqrMagnitude > v.sqrMagnitude) v = s;
                }
                return Vector2.ClampMagnitude(v, 1f);
            }
        }

        /// <summary>視点の回転量（度）。マウスの動きと右スティック。感度と反転は呼ぶ側で掛ける。</summary>
        public static Vector2 LookDegrees(float dt)
        {
            Vector2 v = Vector2.zero;
            Mouse m = Mouse.current;
            if (m != null && Cursor.lockState == CursorLockMode.Locked) v += m.delta.ReadValue() * 0.09f;
            Gamepad g = Gamepad.current;
            if (g != null) v += g.rightStick.ReadValue() * 150f * dt;
            return v;
        }

        /// <summary>任意のキー・ボタンが押されたか（タイトルの最初の画面）。</summary>
        public static bool AnyPressed
        {
            get
            {
                Keyboard k = Keyboard.current;
                Gamepad g = Gamepad.current;
                Mouse m = Mouse.current;
                return (k != null && k.anyKey.wasPressedThisFrame) || (m != null && m.leftButton.wasPressedThisFrame)
                       || (g != null && (g.buttonSouth.wasPressedThisFrame || g.startButton.wasPressedThisFrame));
            }
        }
    }
}
