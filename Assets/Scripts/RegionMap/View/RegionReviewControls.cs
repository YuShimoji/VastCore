using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Vastcore.RegionMap
{
    // Shared affordance for the different review controllers. Each advertises its own inputs and actions.
    internal sealed class RegionReviewControls
    {
        private GUIStyle panel, text, button;
        private Vector2 scroll;
        public bool IsOpen { get; private set; }
        public static bool Available => (Application.isEditor || Debug.isDebugBuild) && !Application.isBatchMode;
        public void Close() => IsOpen = false;

        public void HandleToggle(Keyboard keys, Action<bool> onToggle = null, bool escapeCloses = false)
        {
            if (!Available || keys == null) return;
            if (keys.f1Key.wasPressedThisFrame || (escapeCloses && IsOpen && keys.escapeKey.wasPressedThisFrame))
                Toggle(onToggle);
        }

        public void Draw(float top, string title, string help, string actionLabel, Action action,
            string secondaryLabel = null, Action secondary = null, Action<bool> onToggle = null)
        {
            if (!Available) return;
            if (panel == null)
            {
                Font font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo UI", "Hiragino Sans", "Noto Sans CJK JP", "Arial" }, 16);
                panel = new GUIStyle(GUI.skin.box) { padding = new RectOffset(10, 10, 8, 8) };
                text = new GUIStyle(GUI.skin.label) { font = font, fontSize = 15, wordWrap = true };
                button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 15 };
            }

            float width = Mathf.Min(IsOpen ? 340f : 156f, Screen.width - 24f);
            float left = Screen.width - width - 12f;
            if (!IsOpen)
            {
                if (GUI.Button(new Rect(left, top, width, 32), "F1  操作・デバッグ", button)) Toggle(onToggle);
                return;
            }

            float availableHeight = Mathf.Max(32, Screen.height - top - 12);
            float contentHeight = text.CalcHeight(new GUIContent(title + "\n" + help), width - 36f) + 66f;
            if (action != null) contentHeight += 33f;
            if (secondary != null) contentHeight += 33f;
            var rect = new Rect(left, top, width, Mathf.Min(availableHeight, contentHeight));
            if (Event.current.type == EventType.Repaint)
            {
                Color color = GUI.color;
                GUI.color = new Color(0.07f, 0.08f, 0.09f, 0.93f);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                GUI.color = color;
            }
            GUILayout.BeginArea(rect, panel);
            if (GUILayout.Button("F1  説明を閉じる", button, GUILayout.Height(28))) Toggle(onToggle);
            scroll = GUILayout.BeginScrollView(scroll, false, false);
            GUILayout.Label(title + "\n" + help, text);
            if (action != null && GUILayout.Button(actionLabel, button, GUILayout.Height(27))) action();
            if (secondary != null && GUILayout.Button(secondaryLabel, button, GUILayout.Height(27))) secondary();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void Toggle(Action<bool> onToggle)
        {
            IsOpen = !IsOpen;
            onToggle?.Invoke(IsOpen);
        }
    }
}
