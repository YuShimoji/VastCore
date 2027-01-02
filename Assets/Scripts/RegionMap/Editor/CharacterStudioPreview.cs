using System;
using UnityEditor;
using UnityEngine;
using Vastcore.RegionMap.Characters;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>キャラクターを、ゲームと同じ形・同じシェーダーで編集画面の中に描く。</summary>
    internal sealed class CharacterStudioPreview : IDisposable
    {
        private readonly PreviewRenderUtility _view = new PreviewRenderUtility();
        private readonly GameObject _stage;
        private readonly Mesh _disc;
        private readonly Material _discMaterial;
        public CharacterRig Rig { get; private set; }

        public CharacterStudioPreview()
        {
            _stage = new GameObject("Character stage") { hideFlags = HideFlags.HideAndDontSave };
            _view.AddSingleGO(_stage);
            _view.camera.fieldOfView = 28f;
            _view.camera.nearClipPlane = 0.05f;
            _view.camera.farClipPlane = 60f;
            _view.camera.clearFlags = CameraClearFlags.SolidColor;
            _view.camera.backgroundColor = new Color(0.80f, 0.83f, 0.85f);
            _view.ambientColor = new Color(0.36f, 0.37f, 0.40f);
            _disc = Disc();
            _discMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.HideAndDontSave };
            _discMaterial.SetColor("_BaseColor", new Color(0.66f, 0.70f, 0.72f));
        }

        public void Dispose()
        {
            Clear();
            Object.DestroyImmediate(_stage);
            Object.DestroyImmediate(_disc);
            Object.DestroyImmediate(_discMaterial);
            _view.Cleanup();
        }

        private void Clear()
        {
            if (Rig != null) Object.DestroyImmediate(Rig.gameObject);
            Rig = null;
        }

        /// <summary>組み直す。失敗した時は前の姿を残す。</summary>
        public void Show(CharacterLibrary library, CharacterRecipe recipe)
        {
            var next = CharacterBuilder.Build(library, recipe, _stage.transform);
            Clear();
            Rig = next;
            // 1 コマの間に姿勢を変えて何度も描くので、描くたびに骨の変形を計算し直す
            Rig.Renderer.forceMatrixRecalculationPerRender = true;
        }

        private static Mesh Disc()
        {
            const int n = 48;
            var points = new Vector3[n + 1];
            var triangles = new int[n * 3];
            for (int i = 0; i < n; i++)
            {
                float a = i * 2f * Mathf.PI / n;
                points[i + 1] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.55f;
                triangles[3 * i] = 0; triangles[3 * i + 1] = (i + 1) % n + 1; triangles[3 * i + 2] = i + 1;
            }
            return new Mesh { hideFlags = HideFlags.HideAndDontSave, vertices = points, triangles = triangles };
        }

        /// <summary>ゲームと同じように、体を前へ進めながら動かす（布の流れ方をそろえる）。</summary>
        public void Advance(float dt, float speed, bool grounded, bool crouch)
        {
            Rig.transform.position += Vector3.forward * (speed * dt);
            if (Rig.transform.position.z > 200f) Rig.transform.position -= Vector3.forward * 200f;
            Rig.Advance(dt, speed, grounded, crouch);
        }

        /// <summary>yaw 0 で正面、90 でキャラクターの左から見る（設定画の横向きと同じ）。</summary>
        public Texture Draw(Rect rect, float yaw, float pitch, float distance, float focusHeight)
        {
            _view.BeginPreview(rect, GUIStyle.none);
            Render(yaw, pitch, distance, focusHeight);
            return _view.EndPreview();
        }

        public Texture2D Shoot(int width, int height, float yaw, float pitch, float distance, float focusHeight)
        {
            _view.BeginStaticPreview(new Rect(0, 0, width, height));
            Render(yaw, pitch, distance, focusHeight);
            return _view.EndStaticPreview();
        }

        private void Render(float yaw, float pitch, float distance, float focusHeight)
        {
            var camera = _view.camera;
            camera.transform.rotation = Quaternion.Euler(pitch, yaw + 180f, 0f);
            var origin = Rig != null ? Rig.transform.position : Vector3.zero;
            camera.transform.position = origin + Vector3.up * focusHeight - camera.transform.forward * distance;
            _view.lights[0].intensity = 0.95f;
            _view.lights[0].color = new Color(1f, 0.97f, 0.92f);
            // 光はカメラの左上から当て、どの向きから見ても影の付き方をそろえる
            _view.lights[0].transform.rotation = Quaternion.Euler(38f, yaw + 180f + 32f, 0f);
            _view.lights[1].intensity = 0f;
            _view.DrawMesh(_disc, Matrix4x4.Translate(origin), _discMaterial, 0);
            // 縦長の枠でも画角を広げさせない
            _view.Render(true, false);
        }
    }
}
