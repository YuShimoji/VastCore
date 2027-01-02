#if UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>徒歩の画面を、実際のキー入力で歩かせながら撮る（窓なしの確認用。CharacterWalkTrial が付ける）。</summary>
    public sealed class CharacterWalkShots : MonoBehaviour
    {
        public RegionWorldSession World;
        public string[] Ids;
        public string Output;
        public Action<string> Done;

        private Keyboard _keyboard;
        private Gamepad _pad;

        // コルーチンの例外は呼び元へ伝わらないので、ログから受けて撮影を失敗で終える
        private void OnEnable() { Application.logMessageReceived += OnLog; }
        private void OnDisable() { Application.logMessageReceived -= OnLog; }

        private void OnLog(string text, string stack, LogType type)
        {
            if (type == LogType.Exception && stack.Contains(nameof(CharacterWalkShots))) Finish("FAIL: " + text + "\n" + stack);
        }

        private IEnumerator Start()
        {
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _keyboard = InputSystem.AddDevice<Keyboard>("Character walk keys");
            _keyboard.MakeCurrent();
            var foot = World.Locomotion.Foot;
            string log = "";
            foreach (string id in Ids)
            {
                if (!foot.Dress(id)) { Finish("FAIL: " + id + " を着せられない\n" + log); yield break; }
                yield return Hold(1.2f);   // 前の体はこのコマの終わりに消えるので、待ってから新しい体を探す
                var rig = foot.GetComponentInChildren<CharacterRig>();
                Shoot(id + "-field-stand.png", null);
                var from = foot.transform.position;
                yield return Hold(1.1f, Key.W);
                Shoot(id + "-field-walk.png", null);
                float speed = foot.HorizontalSpeed;
                Shoot(id + "-field-side.png", foot.transform.position + foot.transform.right * 3.2f + Vector3.up * 1.1f);
                yield return Hold(0.12f, Key.W);
                Shoot(id + "-field-front.png", foot.transform.position + foot.transform.forward * 3.0f + foot.transform.right * 1.2f + Vector3.up * 1.2f);
                float moved = Vector3.Distance(from, foot.transform.position);
                // 足の裏が地面から離れたり埋まったりしていないか
                yield return Hold(0.8f);
                float sole = Mathf.Min(rig.Bone("FootL").position.y, rig.Bone("FootR").position.y) - foot.transform.position.y;
                float ground = Physics.Raycast(foot.transform.position + Vector3.up * 0.3f, Vector3.down, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y - foot.transform.position.y : float.NaN;
                yield return Hold(1.0f, Key.C);
                Shoot(id + "-field-crouch.png", foot.transform.position + foot.transform.right * 2.6f + foot.transform.forward * 1.2f + Vector3.up * 1.0f);
                yield return Hold(0.5f);
                yield return Clip(id);
                log += string.Format(CultureInfo.InvariantCulture, "{0}: 速さ {1:0.0} m/s、進んだ距離 {2:0.0} m、立った時の足首の高さ {3:0.000} m、地面の高さ {4:0.000} m\n", id, speed, moved, sole, ground);
                if (moved < 2f) { Finish("FAIL: " + id + " が歩いていない\n" + log); yield break; }
            }
            Finish("PASS\n" + log);
        }

        private IEnumerator Hold(float seconds, params Key[] keys)
        {
            for (float t = 0f; t < seconds; t += Mathf.Min(Time.deltaTime, 0.05f))
            {
                InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
                yield return null;
            }
        }

        /// <summary>歩きから走りへ移る 4 秒を、30 コマ毎秒の連番で撮る。体の斜め前から並んで進む。</summary>
        private IEnumerator Clip(string id)
        {
            Directory.CreateDirectory(Path.Combine(Output, id + "-clip"));
            _pad = InputSystem.AddDevice<Gamepad>("Character walk pad");
            _pad.MakeCurrent();
            Time.captureFramerate = 30;
            var foot = World.Locomotion.Foot.transform;
            for (int i = 0; i < 120; i++)
            {
                InputSystem.QueueStateEvent(_pad, new GamepadState { leftStick = new Vector2(0f, i < 72 ? 0.3f : 1f) });
                yield return null;
                Shoot(id + "-clip/" + i.ToString("000") + ".jpg", foot.position + foot.right * 2.5f + foot.forward * 1.9f + Vector3.up * 1.15f);
            }
            Time.captureFramerate = 0;
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            yield return null;
            InputSystem.RemoveDevice(_pad);
            _pad = null;
            _keyboard.MakeCurrent();
            yield return Hold(0.5f);
        }

        private void Finish(string result)
        {
            Time.captureFramerate = 0;
            StopAllCoroutines();
            if (_pad != null) InputSystem.RemoveDevice(_pad);
            _pad = null;
            if (_keyboard != null) InputSystem.RemoveDevice(_keyboard);
            _keyboard = null;
            Done(result);
        }

        /// <summary>at が無い時はゲームの画面そのもの、ある時はその場所から体を見る。</summary>
        private void Shoot(string name, Vector3? at)
        {
            var main = World.WorldCamera;
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var camera = main;
            if (at.HasValue)
            {
                camera = Instantiate(main.gameObject).GetComponent<Camera>();
                foreach (var behaviour in camera.GetComponents<MonoBehaviour>())
                    if (behaviour.GetType().Namespace != "UnityEngine.Rendering.Universal") behaviour.enabled = false;
                foreach (var listener in camera.GetComponents<AudioListener>()) listener.enabled = false;
                camera.fieldOfView = 40f;
                camera.transform.position = at.Value;
                camera.transform.LookAt(World.Locomotion.Foot.transform.position + Vector3.up * 0.85f);
            }
            var before = camera.targetTexture;
            camera.targetTexture = target;
            camera.Render();
            camera.targetTexture = before;
            var active = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            RenderTexture.active = active;
            File.WriteAllBytes(Path.Combine(Output, name), name.EndsWith(".jpg", StringComparison.Ordinal) ? image.EncodeToJPG(92) : image.EncodeToPNG());
            Destroy(image);
            if (camera != main) Destroy(camera.gameObject);
            target.Release();
            Destroy(target);
        }
    }
}
#endif
