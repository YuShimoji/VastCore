using UnityEngine;

namespace Vastcore.Voyage
{
    /// <summary>
    /// 船内を一人称で歩く。歩く 2.6 m/s・走る 4.5 m/s、目の高さ 1.62 m。
    /// 足元の床の種類で足音を変え、正面 2.4 m までの「調べられる物」を見つける。
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class ShipPlayer : MonoBehaviour
    {
        public const float EyeHeight = 1.62f;
        public float WalkSpeed = 2.6f;
        public float RunSpeed = 4.5f;

        private CharacterController _body;
        private Camera _camera;
        private Transform _head;
        private float _yaw;
        private float _pitch;
        private float _fall;
        private Vector3 _velocity;
        private float _bobPhase;
        private float _bobAmount;
        private float _stepPhase;
        private VoyageSettings _settings;

        /// <summary>false の間は動かない（端末・会話・メニュー）。</summary>
        public bool ControlEnabled = true;
        /// <summary>0 より大きい間は、この画角へ寄せる（望遠鏡をのぞく時）。</summary>
        public float ZoomFov;
        /// <summary>正面にある調べられる物（無ければ null）。</summary>
        public ShipInteractable Focused { get; private set; }
        public Camera View { get { return _camera; } }
        public float Yaw { get { return _yaw; } }
        public float Pitch { get { return _pitch; } }

        public static ShipPlayer Create(Transform parent, VoyageSettings settings)
        {
            var go = new GameObject("Ship Player");
            go.transform.SetParent(parent, false);
            var body = go.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.radius = 0.28f;
            body.center = new Vector3(0f, 0.9f, 0f);
            body.stepOffset = 0.32f;
            body.slopeLimit = 50f;
            body.skinWidth = 0.03f;
            body.minMoveDistance = 0f;
            var player = go.AddComponent<ShipPlayer>();
            player._settings = settings;
            return player;
        }

        private void Awake()
        {
            _body = GetComponent<CharacterController>();
            var head = new GameObject("Head");
            head.transform.SetParent(transform, false);
            head.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
            _head = head.transform;
            var camGo = new GameObject("Ship View Camera");
            camGo.transform.SetParent(_head, false);
            _camera = camGo.AddComponent<Camera>();
            _camera.nearClipPlane = 0.04f;
            _camera.farClipPlane = 9000f;
            _camera.fieldOfView = 72f;
            _camera.depth = 2f;
            var urp = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(_camera);
            if (urp != null)
            {
                urp.renderPostProcessing = true;
                urp.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            }
        }

        public VoyageSettings Settings
        {
            set { _settings = value; }
        }

        public void Teleport(Vector3 worldPosition, float yaw, float pitch = 0f)
        {
            bool was = _body.enabled;
            _body.enabled = false;
            transform.position = worldPosition;
            _body.enabled = was;
            _yaw = yaw;
            _pitch = pitch;
            _fall = 0f;
            _velocity = Vector3.zero;
            ApplyView(0f);
        }

        /// <summary>視点の向きを外から合わせる（タイトルから船内へ寄る時の到着点）。</summary>
        public Pose EyePose
        {
            get
            {
                Quaternion q = Quaternion.Euler(_pitch, _yaw, 0f);
                return new Pose(transform.position + Vector3.up * EyeHeight, q);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            VoyageSettings s = _settings ?? new VoyageSettings();
            float fov = ZoomFov > 0f ? ZoomFov : s.FieldOfView;
            _camera.fieldOfView = Mathf.Lerp(_camera.fieldOfView, fov, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 8f));
            if (dt <= 0f) return;

            Vector2 move = Vector2.zero;
            bool run = false;
            if (ControlEnabled)
            {
                Vector2 look = VoyageInput.LookDegrees(dt) * Mathf.Max(0.1f, s.LookSensitivity);
                _yaw += look.x;
                _pitch = Mathf.Clamp(_pitch - look.y * (s.InvertY ? -1f : 1f), -84f, 84f);
                move = VoyageInput.Move;
                run = VoyageInput.Sprint;
            }

            Quaternion yawRot = Quaternion.Euler(0f, _yaw, 0f);
            Vector3 wish = yawRot * new Vector3(move.x, 0f, move.y);
            float speed = run ? RunSpeed : WalkSpeed;
            Vector3 target = wish * speed;
            // 加速と減速（滑りすぎず、止まる時は早め）
            float accel = target.sqrMagnitude > _velocity.sqrMagnitude ? 10f : 14f;
            _velocity = Vector3.MoveTowards(_velocity, target, accel * dt);
            if (_body.isGrounded) _fall = -1f;
            else _fall -= 18f * dt;
            CollisionFlags flags = _body.Move((_velocity + Vector3.up * _fall) * dt);
            if ((flags & CollisionFlags.Sides) != 0)
            {
                Vector3 actual = _body.velocity;
                actual.y = 0f;
                _velocity = Vector3.ClampMagnitude(_velocity, actual.magnitude + 0.5f);
            }

            float horizontal = new Vector3(_body.velocity.x, 0f, _body.velocity.z).magnitude;
            Footsteps(horizontal, dt);
            ApplyView(horizontal);
            FindFocus();
        }

        private void ApplyView(float horizontalSpeed)
        {
            VoyageSettings s = _settings ?? new VoyageSettings();
            float targetBob = s.HeadBob && _body.isGrounded ? Mathf.Clamp01(horizontalSpeed / RunSpeed) : 0f;
            _bobAmount = Mathf.Lerp(_bobAmount, targetBob, 1f - Mathf.Exp(-Time.deltaTime * 6f));
            float y = Mathf.Sin(_bobPhase * Mathf.PI * 2f) * 0.032f * _bobAmount;
            float x = Mathf.Cos(_bobPhase * Mathf.PI) * 0.018f * _bobAmount;
            _head.localPosition = new Vector3(x, EyeHeight + y, 0f);
            _head.rotation = Quaternion.Euler(_pitch, _yaw, Mathf.Cos(_bobPhase * Mathf.PI) * 0.35f * _bobAmount);
        }

        private void Footsteps(float speed, float dt)
        {
            if (!_body.isGrounded || speed < 0.4f)
            {
                _stepPhase = Mathf.Max(_stepPhase, 0.6f);
                return;
            }
            // 1 歩 = 頭の上下の半周期
            float rate = Mathf.Lerp(1.7f, 2.5f, Mathf.InverseLerp(WalkSpeed * 0.5f, RunSpeed, speed));
            _bobPhase += rate * 0.5f * dt;
            if (_bobPhase > 2f) _bobPhase -= 2f;
            _stepPhase += rate * dt;
            if (_stepPhase < 1f) return;
            _stepPhase -= 1f;
            VoyageAudio audio = VoyageAudio.Instance;
            if (audio == null) return;
            string cue = SurfaceCue(SurfaceUnder());
            float loud = Mathf.Lerp(0.42f, 0.72f, Mathf.InverseLerp(1f, RunSpeed, speed));
            audio.PlayAt(cue, AudioBus.Effects, transform.position + Vector3.up * 0.05f, loud, 0.07f, 18f);
        }

        private ShipSurfaceKind SurfaceUnder()
        {
            RaycastHit hit;
            if (Physics.Raycast(transform.position + Vector3.up * 0.3f, Vector3.down, out hit, 0.8f, ~0, QueryTriggerInteraction.Ignore))
            {
                ShipSurface surface = hit.collider.GetComponent<ShipSurface>();
                if (surface != null) return surface.Kind;
            }
            return ShipSurfaceKind.Metal;
        }

        public static string SurfaceCue(ShipSurfaceKind kind)
        {
            VoyageAudio audio = VoyageAudio.Instance;
            switch (kind)
            {
                case ShipSurfaceKind.Wood: return audio != null ? audio.FirstAvailable("foot_wood", "foot_metal") : "foot_wood";
                case ShipSurfaceKind.Rug: return audio != null ? audio.FirstAvailable("foot_carpet", "foot_wood") : "foot_carpet";
                case ShipSurfaceKind.Tile: return audio != null ? audio.FirstAvailable("foot_tile", "foot_concrete") : "foot_tile";
                case ShipSurfaceKind.Grating: return audio != null ? audio.FirstAvailable("foot_grating", "foot_metal", "foot_concrete") : "foot_grating";
                default: return audio != null ? audio.FirstAvailable("foot_metal", "foot_concrete") : "foot_metal";
            }
        }

        private void FindFocus()
        {
            Focused = null;
            if (!ControlEnabled) return;
            Ray ray = new Ray(_camera.transform.position, _camera.transform.forward);
            RaycastHit[] hits = Physics.SphereCastAll(ray, 0.08f, 3.2f, ~0, QueryTriggerInteraction.Collide);
            float best = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider.transform.IsChildOf(transform)) continue;
                ShipInteractable it = hit.collider.GetComponentInParent<ShipInteractable>();
                float d = hit.distance;
                if (it == null)
                {
                    // 壁など調べられない物が手前にあれば、その奥は見ない
                    if (!hit.collider.isTrigger && d < best) best = d;
                    continue;
                }
            }
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                ShipInteractable it = hit.collider.GetComponentInParent<ShipInteractable>();
                if (it == null || hit.distance > it.Reach || hit.distance > best + 0.05f) continue;
                if (it.Available != null && !it.Available()) continue;
                if (Focused == null || hit.distance < best)
                {
                    Focused = it;
                    best = hit.distance;
                }
            }
        }
    }
}
