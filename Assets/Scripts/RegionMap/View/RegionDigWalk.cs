using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 掘れる地形の試作（VGS-025）を歩いて掘る操作。左ボタンを押している間、見ている所を球で削る。
    /// <see cref="RegionDigPrototype"/> と同じ GameObject に付け、再生すると動く。地域探索の操作とは別の物。
    /// </summary>
    [RequireComponent(typeof(RegionDigPrototype))]
    public sealed class RegionDigWalk : MonoBehaviour
    {
        private const float EyeHeight = 1.59f, Speed = 4f, JumpSpeed = 5.6f, Gravity = 18f;
        /// <summary>掘れる距離（m）と、続けて掘る間隔（秒）。</summary>
        public const float Reach = 4.5f, Interval = 0.16f;
        public const float MinRadius = 0.6f, MaxRadius = 1.6f;

        /// <summary>1 回に削る球の半径（m）。</summary>
        public float Radius = 1.1f;
        /// <summary>true の間、マウスとキーを読まない（自動の測定が動かす）。</summary>
        public bool Automatic;

        public RegionDigPrototype Prototype { get; private set; }
        public Vector3 Feet => _walker.transform.position;
        public bool Ready => _walker;
        /// <summary>掘った回数。</summary>
        public int Digs { get; private set; }

        private CharacterController _walker;
        private Transform _eye;
        private Vector3 _start, _facing;
        private float _pitch, _fall, _nextDig;
        private GUIStyle _hint;

        private void Start()
        {
            Prototype = GetComponent<RegionDigPrototype>();
            float[] from = Prototype.Sample.Approach, to = Prototype.Sample.Mouth;
            _start = Prototype.ToScene(from[0], from[1], from[2]);
            if (Physics.Raycast(_start + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 20f)) _start.y = hit.point.y;
            _start.y += 0.06f;
            _facing = Vector3.ProjectOnPlane(Prototype.ToScene(to[0], to[1], to[2]) - _start, Vector3.up).normalized;

            var body = new GameObject("Dig walker") { hideFlags = HideFlags.DontSave };
            body.transform.SetParent(transform, false);
            // 真下を掘る光線と、足元を調べる光線が、自分の体に当たらないようにする（Ignore Raycast の層）
            body.layer = 2;
            _walker = body.AddComponent<CharacterController>();
            _walker.height = 1.72f;
            _walker.radius = 0.30f;
            _walker.center = Vector3.up * 0.86f;
            _walker.stepOffset = 0.45f;
            _walker.slopeLimit = 55f;
            _walker.skinWidth = 0.035f;
            _eye = Prototype.Eye.transform;
            _eye.SetParent(body.transform, false);
            _eye.localPosition = Vector3.up * EyeHeight;
            Prototype.Eye.fieldOfView = 68f;
            Prototype.Eye.nearClipPlane = 0.055f;
            Return();
        }

        /// <summary>最初の場所へ戻る。</summary>
        public void Return()
        {
            _walker.enabled = false;
            _walker.transform.SetPositionAndRotation(_start, Quaternion.LookRotation(_facing));
            _pitch = _fall = 0f;
            _eye.localRotation = Quaternion.identity;
            _walker.enabled = true;
            Physics.SyncTransforms();
        }

        private void Update()
        {
            if (Automatic) return;
            float dt = Time.deltaTime, yaw = 0f, tilt = 0f;
            if (Input.GetMouseButton(1))
            {
                yaw = Input.GetAxisRaw("Mouse X") * 2.6f;
                tilt = -Input.GetAxisRaw("Mouse Y") * 2.6f;
            }
            if (Input.GetKey(KeyCode.LeftArrow)) yaw -= 95f * dt;
            if (Input.GetKey(KeyCode.RightArrow)) yaw += 95f * dt;
            if (Input.GetKey(KeyCode.UpArrow)) tilt -= 70f * dt;
            if (Input.GetKey(KeyCode.DownArrow)) tilt += 70f * dt;
            _walker.transform.Rotate(0f, yaw, 0f);
            _pitch = Mathf.Clamp(_pitch + tilt, -85f, 85f);
            _eye.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            Radius = Mathf.Clamp(Radius + Input.mouseScrollDelta.y * 0.1f, MinRadius, MaxRadius);
            float x = (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0);
            float z = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0);
            Walk(_walker.transform.TransformDirection(new Vector3(x, 0f, z)), dt, Input.GetKeyDown(KeyCode.Space));
            if (Input.GetMouseButton(0)) DigAhead();
            if (Input.GetKeyDown(KeyCode.R)) Return();
        }

        public void Walk(Vector3 direction, float dt, bool jump = false)
        {
            // 重いフレームの後でも、1 回の移動で面を飛び越えない
            dt = Mathf.Min(dt, 0.05f);
            if (_walker.isGrounded) _fall = jump ? JumpSpeed : -2f;
            else _fall = Mathf.Max(-20f, _fall - Gravity * dt);
            CollisionFlags hit = _walker.Move((Vector3.ClampMagnitude(direction, 1f) * Speed + Vector3.up * _fall) * dt);
            if ((hit & CollisionFlags.Above) != 0 && _fall > 0f) _fall = 0f;
        }

        /// <summary>指定した場所を見る（自動の測定用）。</summary>
        public void LookAt(Vector3 target)
        {
            Vector3 to = target - _eye.position;
            Vector3 flat = Vector3.ProjectOnPlane(to, Vector3.up);
            if (flat.sqrMagnitude > 1e-4f) _walker.transform.rotation = Quaternion.LookRotation(flat);
            _pitch = Mathf.Clamp(-Mathf.Atan2(to.y, flat.magnitude) * Mathf.Rad2Deg, -85f, 85f);
            _eye.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
        }

        /// <summary>見ている所を掘る。間隔が空いていない・届かない・掘れる範囲の外なら何もしない。</summary>
        public bool DigAhead()
        {
            if (Time.time < _nextDig) return false;
            if (!Physics.Raycast(_eye.position, _eye.forward, out RaycastHit hit, Reach)) return false;
            if (!hit.collider.GetComponentInParent<RegionDigSite>()) return false;
            _nextDig = Time.time + Interval;
            Vector3 at = Prototype.ToVolume(hit.point + _eye.forward * (Radius * 0.35f));
            Prototype.Site.Dig(RegionDigEdit.Sphere(at.x, at.y, at.z, Radius, 0.12f));
            Digs++;
            return true;
        }

        private void OnGUI()
        {
            if (Automatic) return;
            if (_hint == null) _hint = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontSize = 15 };
            GUI.Box(new Rect((Screen.width - 720f) / 2f, Screen.height - 43f, 720f, 31f),
                $"左ボタン  掘る（ホイールで大きさ {Radius:F1} m）   WASD  移動   右ドラッグ / 矢印  視点   Space  跳ぶ   R  戻る", _hint);
            GUI.Box(new Rect(Screen.width / 2f - 3f, Screen.height / 2f - 3f, 6f, 6f), GUIContent.none);
        }
    }
}
