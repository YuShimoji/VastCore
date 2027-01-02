using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Vastcore.RegionMap
{
    /// <summary>徒歩・簡易ビークルを共通に扱う移動主体インターフェース。</summary>
    public interface ILocomotionAgent
    {
        Transform Root { get; }
        Vector3 Velocity { get; }
        float CameraDistance { get; }
        float CameraHeightOffset { get; }
        bool IsActive { get; }
        void SetActive(bool active);
        void Teleport(Vector3 localPos, float yawDegrees);
        void ApplyOriginShift(Vector3 localDelta);
    }

    /// <summary>
    /// オープンワールド徒歩移動コントローラ。
    /// 加減速・コヨーテタイム・ジャンプバッファ・しゃがみ・崖/水際スライド・関節付きキャラクター表現を備える。
    /// </summary>
    public sealed class RegionFootController : MonoBehaviour, ILocomotionAgent
    {
        public float WalkSpeed = 7.5f;
        public float SprintSpeed = 14f;
        public float CrouchSpeed = 4.2f;
        public float JumpSpeed = 8.2f;
        public float Gravity = 22f;

        public Transform Root { get { return transform; } }
        public Vector3 Velocity { get { return _velocity; } }
        public float CameraDistance { get { return _isCrouching ? 4.8f : 5.5f; } }
        public float CameraHeightOffset { get { return _isCrouching ? 1.25f : 1.72f; } }
        public bool IsActive { get; private set; }

        public bool IsGrounded { get; private set; }
        public bool IsSprinting { get; private set; }
        public bool IsCrouching { get { return _isCrouching; } }
        public bool IsWading { get; private set; }
        public bool JustJumped { get; private set; }
        public float JustLandedSpeed { get; private set; }
        public RegionGround CurrentGround { get; private set; } = RegionGround.Walk;
        public float HorizontalSpeed { get { return new Vector2(_velocity.x, _velocity.z).magnitude; } }

        private CharacterController _cc;
        private RegionChunkStreamer _streamer;
        private Transform _cameraTransform;
        private Vector3 _velocity;
        private GameObject _visual;
        private Transform _hips, _torso, _head, _armL, _armR, _legL, _legR;
        private float _coyoteTimer;
        private float _jumpBufferTimer;
        private bool _wasGrounded;
        private bool _isCrouching;
        private float _stridePhase;
        private Characters.CharacterRig _character;

        public void Initialize(RegionChunkStreamer streamer, Transform cameraTransform)
        {
            _streamer = streamer;
            _cameraTransform = cameraTransform;
            _cc = gameObject.AddComponent<CharacterController>();
            _cc.height = 1.8f;
            _cc.radius = 0.38f;
            _cc.center = new Vector3(0f, 0.9f, 0f);
            _cc.slopeLimit = 54f;
            _cc.stepOffset = 0.52f;

            BuildExplorerRig();
            Dress(Characters.CharacterWalker.Requested());
        }

        /// <summary>体を Resources/Characters/Recipes のキャラクターに替える。空なら元の体。組めない時は元の体に戻して false。</summary>
        public bool Dress(string characterId)
        {
            if (_character != null) Destroy(_character.gameObject);
            _character = Characters.CharacterWalker.Build(characterId, _visual.transform);
            // 当たり判定は地面から skinWidth だけ浮いて止まるので、足の裏が着くように下げる
            if (_character != null) _character.transform.localPosition = Vector3.down * _cc.skinWidth;
            _hips.gameObject.SetActive(_character == null);
            return _character != null || string.IsNullOrEmpty(characterId);
        }

        private void BuildExplorerRig()
        {
            _visual = new GameObject("Walker Body");
            _visual.transform.SetParent(transform, false);

            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material suitMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.86f, 0.48f, 0.18f) };
            Material darkMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.18f, 0.21f, 0.26f) };
            Material visorMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.18f, 0.78f, 0.92f) };
            Material packMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.32f, 0.36f, 0.39f) };

            _hips = new GameObject("Hips").transform;
            _hips.SetParent(_visual.transform, false);
            _hips.localPosition = new Vector3(0f, 0.92f, 0f);

            _torso = Part(_hips, "Torso", PrimitiveType.Cube, new Vector3(0f, 0.26f, 0f), new Vector3(0.46f, 0.56f, 0.28f), suitMat);
            Part(_torso, "Pack", PrimitiveType.Cube, new Vector3(0f, 0.04f, -0.22f), new Vector3(0.36f, 0.44f, 0.2f), packMat);
            Part(_torso, "PackBeacon", PrimitiveType.Sphere, new Vector3(0.12f, 0.2f, -0.32f), new Vector3(0.08f, 0.08f, 0.08f), visorMat);

            _head = Part(_torso, "Head", PrimitiveType.Sphere, new Vector3(0f, 0.44f, 0.02f), new Vector3(0.32f, 0.34f, 0.32f), suitMat);
            Part(_head, "Visor", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.13f), new Vector3(0.24f, 0.13f, 0.10f), visorMat);

            _armL = LimbPivot(_torso, "ArmL", new Vector3(-0.30f, 0.22f, 0f), new Vector3(0f, -0.24f, 0f), new Vector3(0.14f, 0.52f, 0.14f), darkMat);
            _armR = LimbPivot(_torso, "ArmR", new Vector3(0.30f, 0.22f, 0f), new Vector3(0f, -0.24f, 0f), new Vector3(0.14f, 0.52f, 0.14f), darkMat);
            _legL = LimbPivot(_hips, "LegL", new Vector3(-0.13f, 0f, 0f), new Vector3(0f, -0.44f, 0f), new Vector3(0.18f, 0.88f, 0.19f), darkMat);
            _legR = LimbPivot(_hips, "LegR", new Vector3(0.13f, 0f, 0f), new Vector3(0f, -0.44f, 0f), new Vector3(0.18f, 0.88f, 0.19f), darkMat);
        }

        private static Transform Part(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go.transform;
        }

        private static Transform LimbPivot(Transform parent, string name, Vector3 pivotPos, Vector3 meshOffset, Vector3 scale, Material mat)
        {
            var pivot = new GameObject(name).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = pivotPos;
            Part(pivot, name + "Mesh", PrimitiveType.Capsule, meshOffset, new Vector3(scale.x, scale.y * 0.5f, scale.z), mat);
            return pivot;
        }

        public void SetActive(bool active)
        {
            IsActive = active;
            if (_cc != null) _cc.enabled = active;
            if (_visual != null) _visual.SetActive(active);
            if (!active)
            {
                _velocity = Vector3.zero;
                IsSprinting = false;
                IsWading = false;
                JustJumped = false;
                JustLandedSpeed = 0f;
            }
        }

        public void Teleport(Vector3 localPos, float yawDegrees)
        {
            bool wasEnabled = _cc != null && _cc.enabled;
            if (_cc != null) _cc.enabled = false;
            transform.position = localPos;
            transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            _velocity = Vector3.zero;
            _coyoteTimer = 0f;
            _jumpBufferTimer = 0f;
            if (_cc != null) _cc.enabled = wasEnabled;
        }

        public void ApplyOriginShift(Vector3 localDelta)
        {
            bool wasEnabled = _cc != null && _cc.enabled;
            if (_cc != null) _cc.enabled = false;
            transform.position += localDelta;
            if (_cc != null) _cc.enabled = wasEnabled;
        }

        private void Update()
        {
            JustJumped = false;
            JustLandedSpeed = 0f;
            if (!IsActive || _cc == null || _streamer == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f || RegionHost.InputBlocked) return;

            Keyboard kb = Keyboard.current;
            Gamepad gp = Gamepad.current;
            Vector2 move;
            if (kb != null || gp != null)
            {
                Vector2 keys = RegionGamepad.KeyboardMove(kb);
                Vector2 stick = gp != null ? gp.leftStick.ReadValue() : Vector2.zero;
                move = keys.sqrMagnitude > 0.01f ? keys : stick;
            }
            else
            {
                move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            }

            Vector3 moveDir = Vector3.zero;
            if (_cameraTransform != null)
            {
                Vector3 fwd = _cameraTransform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 1e-4f) fwd.Normalize();
                Vector3 right = _cameraTransform.right;
                right.y = 0f;
                if (right.sqrMagnitude > 1e-4f) right.Normalize();
                moveDir = fwd * move.y + right * move.x;
            }
            else
            {
                moveDir = new Vector3(move.x, 0f, move.y);
            }
            if (moveDir.sqrMagnitude > 1f) moveDir.Normalize();

            bool crouchHeld = kb?.cKey.isPressed == true || kb?.leftCtrlKey.isPressed == true || Input.GetKey(KeyCode.C) || gp?.rightStickButton.isPressed == true;
            _isCrouching = crouchHeld;
            float targetH = _isCrouching ? 1.15f : 1.8f;
            _cc.height = Mathf.Lerp(_cc.height, targetH, Mathf.Min(1f, dt * 14f));
            _cc.center = new Vector3(0f, _cc.height * 0.5f, 0f);

            bool sprintHeld = kb?.leftShiftKey.isPressed == true || kb?.rightShiftKey.isPressed == true ||
                Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || gp?.leftStickButton.isPressed == true;
            IsSprinting = sprintHeld && !_isCrouching && moveDir.sqrMagnitude > 0.05f;
            float targetSpeed = _isCrouching ? CrouchSpeed : (IsSprinting ? SprintSpeed : WalkSpeed);
            Vector3 desiredHoriz = moveDir * targetSpeed;

            IsWading = false;
            if (!RegionHost.InsideCave && _streamer.Coordinates != null)
            {
                _streamer.Coordinates.LocalToWorld(transform.position.x, transform.position.y, transform.position.z,
                    out double curE, out _, out double curS);
                CurrentGround = _streamer.IsTargetNearReady(curE, curS) ? _streamer.SampleGroundType(curE, curS) : RegionGround.Walk;
                float curH = _streamer.SampleGroundHeight(curE, curS);
                if (CurrentGround == RegionGround.Ford || (curH <= 0.1f && curH >= -0.9f))
                    IsWading = true;

                if (desiredHoriz.sqrMagnitude > 0.01f)
                    desiredHoriz = SlideAlongHazards(moveDir, desiredHoriz);
            }
            else
            {
                CurrentGround = RegionGround.Walk;
            }

            // 接地・コヨーテタイム・ジャンプバッファ
            bool grounded = _cc.isGrounded;
            IsGrounded = grounded;
            if (grounded && !_wasGrounded && _velocity.y < -3.5f)
            {
                JustLandedSpeed = -_velocity.y;
                RegionHost.RaiseWorldSound("foot_land", transform.position, Mathf.Clamp01(JustLandedSpeed / 16f));
            }
            _wasGrounded = grounded;

            if (grounded)
            {
                _coyoteTimer = 0.12f;
                if (_velocity.y < 0f) _velocity.y = -2.2f;
            }
            else
            {
                _coyoteTimer = Mathf.Max(0f, _coyoteTimer - dt);
            }

            bool jumpDown = kb?.spaceKey.wasPressedThisFrame == true || Input.GetKeyDown(KeyCode.Space) || gp?.buttonSouth.wasPressedThisFrame == true;
            bool jumpHeld = kb?.spaceKey.isPressed == true || Input.GetKey(KeyCode.Space) || gp?.buttonSouth.isPressed == true;
            if (jumpDown) _jumpBufferTimer = 0.12f;
            else _jumpBufferTimer = Mathf.Max(0f, _jumpBufferTimer - dt);

            if (_jumpBufferTimer > 0f && _coyoteTimer > 0f)
            {
                _velocity.y = JumpSpeed;
                _jumpBufferTimer = 0f;
                _coyoteTimer = 0f;
                IsGrounded = false;
                JustJumped = true;
                RegionHost.RaiseWorldSound("foot_jump", transform.position, 1f);
            }
            else if (!jumpHeld && _velocity.y > 2.5f)
            {
                _velocity.y *= Mathf.Pow(0.25f, dt * 8f);
            }

            _velocity.y -= Gravity * dt;

            // 滑らかな加減速
            float accel = grounded ? (desiredHoriz.sqrMagnitude > 0.01f ? 45f : 52f) : 14f;
            Vector2 curVel = new Vector2(_velocity.x, _velocity.z);
            Vector2 targetVel = new Vector2(desiredHoriz.x, desiredHoriz.z);
            Vector2 nextVel = Vector2.MoveTowards(curVel, targetVel, accel * dt);
            _velocity.x = nextVel.x;
            _velocity.z = nextVel.y;

            if (nextVel.sqrMagnitude > 0.25f)
            {
                Quaternion targetRot = Quaternion.LookRotation(new Vector3(nextVel.x, 0f, nextVel.y).normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Min(1f, dt * 11f));
            }

            _cc.Move(_velocity * dt);
            UpdateExplorerAnimation(dt, nextVel.magnitude);

            // Collider 未ロードや隙間落ちの回復（洞窟内部は除外）
            if (!RegionHost.InsideCave && _streamer.Coordinates != null)
            {
                _streamer.Coordinates.LocalToWorld(transform.position.x, transform.position.y, transform.position.z,
                    out double we, out _, out double ws);
                float groundY = _streamer.SampleGroundHeight(we, ws);
                bool ready = _streamer.IsTargetNearReady(we, ws);
                if ((!ready && transform.position.y < groundY - 0.1f) || (ready && transform.position.y < groundY - 0.7f))
                {
                    _cc.enabled = false;
                    transform.position = new Vector3(transform.position.x, groundY + 0.08f, transform.position.z);
                    _cc.enabled = true;
                    if (_velocity.y < 0f) _velocity.y = 0f;
                }
            }
        }

        private Vector3 SlideAlongHazards(Vector3 moveDir, Vector3 desiredHoriz)
        {
            float fwdMult = SampleProbeMultiplier(moveDir);
            if (fwdMult > 0f) return desiredHoriz * fwdMult;

            // 前方が崖/深水なら左右38°を探って壁沿いに滑らせる（見えない壁フリーズ防止）
            Vector3 leftDir = Quaternion.Euler(0f, -38f, 0f) * moveDir;
            Vector3 rightDir = Quaternion.Euler(0f, 38f, 0f) * moveDir;
            float leftMult = SampleProbeMultiplier(leftDir);
            float rightMult = SampleProbeMultiplier(rightDir);
            if (leftMult > rightMult && leftMult > 0f)
                return leftDir * (desiredHoriz.magnitude * leftMult * 0.78f);
            if (rightMult > 0f)
                return rightDir * (desiredHoriz.magnitude * rightMult * 0.78f);
            return Vector3.zero;
        }

        private float SampleProbeMultiplier(Vector3 dir)
        {
            Vector3 probe = transform.position + dir * 1.35f;
            _streamer.Coordinates.LocalToWorld(probe.x, probe.y, probe.z, out double pe, out _, out double ps);
            if (!_streamer.IsTargetNearReady(pe, ps)) return 0.35f;
            RegionGround ground = _streamer.SampleGroundType(pe, ps);
            if (ground == RegionGround.Water)
            {
                float h = _streamer.SampleGroundHeight(pe, ps);
                if (h >= -0.85f) return 0.58f;
                return 0f;
            }
            return RegionLocomotionMath.SpeedMultiplier(ground, isVehicle: false);
        }

        private void UpdateExplorerAnimation(float dt, float horizSpeed)
        {
            if (_character != null)
            {
                _character.Advance(dt, horizSpeed, IsGrounded, _isCrouching);
                return;
            }
            if (_hips == null) return;
            float crouchOffset = _isCrouching ? -0.26f : 0f;
            if (horizSpeed > 0.3f && IsGrounded)
                _stridePhase += horizSpeed * dt * 1.45f;
            else
                _stridePhase = Mathf.Lerp(_stridePhase, Mathf.Round(_stridePhase / Mathf.PI) * Mathf.PI, Mathf.Min(1f, dt * 8f));

            float swing = IsGrounded ? Mathf.Sin(_stridePhase) * Mathf.Clamp01(horizSpeed / 8f) * 34f : 18f;
            float bob = IsGrounded ? Mathf.Abs(Mathf.Sin(_stridePhase)) * Mathf.Clamp01(horizSpeed / 10f) * 0.06f : 0f;
            _hips.localPosition = new Vector3(0f, 0.92f + crouchOffset + bob, 0f);
            _torso.localRotation = Quaternion.Euler(_isCrouching ? 16f : Mathf.Clamp(horizSpeed * 0.8f, 0f, 11f), 0f, 0f);
            _legL.localRotation = Quaternion.Euler(swing, 0f, 0f);
            _legR.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            _armL.localRotation = Quaternion.Euler(-swing * 0.8f, 0f, 0f);
            _armR.localRotation = Quaternion.Euler(swing * 0.8f, 0f, 0f);
        }
    }

    /// <summary>
    /// 4輪 Raycast サスペンション・バギー。
    /// 速度感応ステアリング・アンチロール・回転タイヤ・スマート復帰・オーディオ用テレメトリを備える。
    /// </summary>
    public sealed class RegionBuggyController : MonoBehaviour, ILocomotionAgent
    {
        public float MaxSpeedMps = 34f;
        public float MotorForce = 24000f;
        public float BrakeForce = 18000f;
        public float MaxSteerDegrees = 28f;
        public float SuspensionRestDist = 0.85f;
        public float SpringStrength = 28000f;
        public float SpringDamper = 3400f;
        public float TireGripFactor = 6.5f;
        public float AntiRollStiffness = 5500f;

        public Transform Root { get { return transform; } }
        public Vector3 Velocity { get { return _rb != null ? _rb.linearVelocity : Vector3.zero; } }
        public float CameraDistance { get { return 10.5f; } }
        public float CameraHeightOffset { get { return 2.8f; } }
        public bool IsActive { get; private set; }
        public bool IsSpawned { get { return gameObject.activeSelf; } }

        public float SpeedMps { get { return _rb != null ? Vector3.ProjectOnPlane(_rb.linearVelocity, Vector3.up).magnitude : 0f; } }
        public float NormalizedThrottle { get { return Mathf.Abs(_throttleInput); } }
        public bool IsBraking { get; private set; }
        public float GroundContactRatio { get; private set; }
        public RegionGround SurfaceGround { get; private set; } = RegionGround.Walk;

        private Rigidbody _rb;
        private RegionChunkStreamer _streamer;
        private Transform[] _wheelAnchors;
        private Transform[] _wheelVisuals;
        private Transform[] _wheelSpinPivots;
        private GameObject _driverVisual;
        private Material _brakeLightMat;
        private RegionVehicleRig _rig;
        private float _steerInput;
        private float _throttleInput;
        private bool _brakeInput;
        private Vector2 _keyboardAxes;
        private RegionWorldPoint? _recoveryPoint;
        private readonly float[] _wheelCompression = new float[4];

        public void Initialize(RegionChunkStreamer streamer)
        {
            _streamer = streamer;
            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.mass = 1150f;
            _rb.linearDamping = 0.16f;
            _rb.angularDamping = 1.6f;
            _rb.centerOfMass = new Vector3(0f, -0.38f, 0f);
            _rb.interpolation = RigidbodyInterpolation.Interpolate;

            var box = gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(2.1f, 0.85f, 3.8f);
            box.center = new Vector3(0f, 0.55f, 0f);

            BuildBuggyVisuals();
        }

        public void SetActive(bool active)
        {
            IsActive = active;
            if (_driverVisual != null) _driverVisual.SetActive(active);
            if (_rb != null)
            {
                if (active)
                {
                    _rb.isKinematic = false;
                    _rb.constraints = RigidbodyConstraints.None;
                }
                else
                {
                    _rb.constraints = RigidbodyConstraints.FreezePositionX | RigidbodyConstraints.FreezePositionZ | RigidbodyConstraints.FreezeRotationY;
                }
            }
            if (!active)
            {
                _throttleInput = 0f;
                _steerInput = 0f;
                _keyboardAxes = Vector2.zero;
                _brakeInput = true;
            }
        }

        public void Teleport(Vector3 localPos, float yawDegrees)
        {
            gameObject.SetActive(true);
            if (_rb != null) _rb.isKinematic = false;
            _rb.position = localPos + Vector3.up * 0.65f;
            _rb.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            transform.SetPositionAndRotation(_rb.position, _rb.rotation);
            _streamer.Coordinates.LocalToWorld(localPos.x, localPos.y, localPos.z, out double east, out _, out double south);
            _recoveryPoint = new RegionWorldPoint(east, localPos.y, south);
            if (_rig != null && _streamer.Region != null)
            {
                _streamer.Coordinates.WorldMetersToMap(east, south, out float mapX, out float mapY);
                _rig.SetDustColor(RegionPropAssets.GroundColorFor(_streamer.Region.BiomeAtMap(mapX, mapY)));
            }
        }

        public void ApplyOriginShift(Vector3 localDelta)
        {
            if (_rb != null)
            {
                Vector3 shiftedPosition = _rb.position + localDelta;
                _rb.position = shiftedPosition;
                transform.position = shiftedPosition;
            }
            else
                transform.position += localDelta;
        }

        private void Update()
        {
            if (!IsActive || RegionHost.InputBlocked) return;
            Keyboard keyboard = Keyboard.current;
            Gamepad gamepad = Gamepad.current;
            Vector2 keys = RegionGamepad.KeyboardMove(keyboard);
            float step = 3.6f * Time.deltaTime;
            _keyboardAxes.x = Mathf.MoveTowards(_keyboardAxes.x * keys.x < 0f ? 0f : _keyboardAxes.x, keys.x, step);
            _keyboardAxes.y = Mathf.MoveTowards(_keyboardAxes.y * keys.y < 0f ? 0f : _keyboardAxes.y, keys.y, step);
            float steer = gamepad == null ? (keyboard == null ? Input.GetAxis("Horizontal") : 0f) : gamepad.leftStick.ReadValue().x;
            float throttle = gamepad == null ? (keyboard == null ? Input.GetAxis("Vertical") : 0f) : RegionGamepad.TriggerAxis(gamepad);
            _steerInput = StrongerAxis(steer, _keyboardAxes.x);
            _throttleInput = StrongerAxis(throttle, _keyboardAxes.y);
            _brakeInput = Input.GetKey(KeyCode.Space) || keyboard?.spaceKey.isPressed == true || gamepad?.buttonSouth.isPressed == true;

            if (Input.GetKeyDown(KeyCode.R) || keyboard?.rKey.wasPressedThisFrame == true || gamepad?.dpad.down.wasPressedThisFrame == true)
                RecoverUpright();
        }

        private static float StrongerAxis(float mapped, float keyboard)
            => Mathf.Abs(mapped) >= Mathf.Abs(keyboard) ? mapped : keyboard;

        public void RecoverUpright()
        {
            if (_streamer == null || _streamer.Coordinates == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

            // 現在位置が立てる場所なら、その場で起こして +0.85m 持ち上げる
            _streamer.Coordinates.LocalToWorld(_rb.position.x, _rb.position.y, _rb.position.z, out double ce, out _, out double cs);
            if (_streamer.IsTargetNearReady(ce, cs) && RegionLocomotionMath.CanStand(_streamer.SampleGroundType(ce, cs)))
            {
                float curH = _streamer.SampleGroundHeight(ce, cs);
                Teleport(new Vector3(_rb.position.x, Mathf.Max(_rb.position.y, curH + 0.25f), _rb.position.z), yaw);
                return;
            }

            if (!_recoveryPoint.HasValue) return;
            RegionWorldPoint point = _recoveryPoint.Value;
            if (!_streamer.IsTargetNearReady(point.EastM, point.SouthM)) return;
            float height = _streamer.SampleGroundHeight(point.EastM, point.SouthM);
            _streamer.Coordinates.WorldToLocal(point.EastM, height, point.SouthM, out float x, out float y, out float z);
            Teleport(new Vector3(x, y, z), yaw);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!IsActive) return;
            float relSpeed = collision.relativeVelocity.magnitude;
            if (relSpeed > 4.5f)
                RegionHost.RaiseWorldSound("buggy_impact", transform.position, Mathf.Clamp01((relSpeed - 4f) / 18f));
        }

        private void FixedUpdate()
        {
            if (_rb == null || _streamer == null || _streamer.Coordinates == null || _wheelAnchors == null) return;
            if (!IsActive && _rb.linearVelocity.sqrMagnitude < 0.04f && _rb.angularVelocity.sqrMagnitude < 0.04f)
            {
                _rb.isKinematic = true;
                return;
            }
            if (_rb.isKinematic && IsActive) _rb.isKinematic = false;

            float groundMult = 1f;
            bool brake = _brakeInput || !IsActive;
            Vector3 position = _rb.position;
            _streamer.Coordinates.LocalToWorld(position.x, position.y, position.z, out double we, out _, out double ws);
            if (!_streamer.Coordinates.ContainsWorld(we, ws))
            {
                RecoverUpright();
                return;
            }
            RegionGround ground = _streamer.SampleGroundType(we, ws);
            SurfaceGround = ground;
            groundMult = RegionLocomotionMath.SpeedMultiplier(ground, isVehicle: true);
            float terrainY = _streamer.SampleGroundHeight(we, ws);
            bool loaded = _streamer.IsTargetNearReady(we, ws);
            if (loaded && (ground == RegionGround.Walk || ground == RegionGround.Steep) &&
                Vector3.Dot(transform.up, Vector3.up) > 0.65f && Mathf.Abs(position.y - terrainY) < 1.5f)
                _recoveryPoint = new RegionWorldPoint(we, terrainY, ws);

            Vector3 velocity = Vector3.ProjectOnPlane(_rb.linearVelocity, Vector3.up);
            float attemptSign = Mathf.Abs(_throttleInput) > 0.05f ? Mathf.Sign(_throttleInput) : 0f;
            Vector3 fwdFlat = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            Vector3 direction = velocity.sqrMagnitude > 1.2f ? velocity.normalized : fwdFlat * attemptSign;
            float deceleration = Mathf.Max(1f, BrakeForce / _rb.mass * 0.6f);
            float brakingDistance = 2.2f + velocity.sqrMagnitude / (2f * deceleration);

            // 崖や水際に踏み込んでも「後退/反対向き」なら自動ブレーキせず脱出を許す
            bool hazardAhead = direction.sqrMagnitude > 0.1f && MustBrakeForTerrain(position, direction, brakingDistance);
            if (groundMult <= 0f)
            {
                // 現在地が崖/水際でもスロットル操作中は脱出できるよう低速係数だけ残す
                groundMult = 0.45f;
            }
            brake |= !loaded || hazardAhead;
            IsBraking = brake && IsActive;
            if (_rig != null) _rig.SetBrake(IsBraking);
            if (_brakeLightMat != null)
                _brakeLightMat.SetColor("_EmissionColor", IsBraking ? new Color(1.4f, 0.15f, 0.12f) : new Color(0.25f, 0.03f, 0.03f));

            if (!loaded && position.y < terrainY + 0.1f)
            {
                _rb.position = new Vector3(_rb.position.x, terrainY + 0.35f, _rb.position.z);
                if (_rb.linearVelocity.y < 0f)
                    _rb.linearVelocity = new Vector3(_rb.linearVelocity.x, 0f, _rb.linearVelocity.z);
            }

            float speedFactor = Mathf.Clamp01(velocity.magnitude / Mathf.Max(1f, MaxSpeedMps));
            float steerAngle = _steerInput * Mathf.Lerp(MaxSteerDegrees, 11f, speedFactor);
            int groundedWheels = 0;

            for (int i = 0; i < 4; i++)
            {
                Transform anchor = _wheelAnchors[i];
                bool isFront = i < 2;
                if (isFront) anchor.localRotation = Quaternion.Euler(0f, steerAngle, 0f);

                Vector3 origin = anchor.position;
                Vector3 down = -transform.up;
                float rayDist = SuspensionRestDist + 0.45f;
                _wheelCompression[i] = 0f;

                if (Physics.Raycast(origin, down, out RaycastHit hit, rayDist))
                {
                    groundedWheels++;
                    Vector3 wheelVel = _rb.GetPointVelocity(origin);
                    float offset = SuspensionRestDist - hit.distance;
                    _wheelCompression[i] = Mathf.Clamp01(offset / SuspensionRestDist);
                    float velAlongSpring = Vector3.Dot(transform.up, wheelVel);
                    float springForce = Mathf.Max(0f, offset * SpringStrength - velAlongSpring * SpringDamper);
                    _rb.AddForceAtPosition(transform.up * springForce, origin);

                    Vector3 sideDir = anchor.right;
                    float sideVel = Vector3.Dot(sideDir, wheelVel);
                    float sideForce = -sideVel * TireGripFactor * (_rb.mass * 0.25f);
                    _rb.AddForceAtPosition(sideDir * sideForce, origin);

                    Vector3 fwdDir = anchor.forward;
                    float fwdSpeed = Vector3.Dot(fwdDir, wheelVel);
                    if (!brake && Mathf.Abs(_throttleInput) > 0.01f)
                    {
                        float effectiveMax = MaxSpeedMps * groundMult;
                        if (Mathf.Abs(fwdSpeed) < effectiveMax || Mathf.Sign(_throttleInput) != Mathf.Sign(fwdSpeed))
                        {
                            float drive = _throttleInput * (MotorForce * 0.25f) * groundMult;
                            _rb.AddForceAtPosition(fwdDir * drive, origin);
                        }
                    }
                    else if (brake)
                    {
                        float brakeForce = -Mathf.Clamp(fwdSpeed, -1f, 1f) * (BrakeForce * 0.25f);
                        _rb.AddForceAtPosition(fwdDir * brakeForce, origin);
                    }

                    if (_wheelVisuals[i] != null)
                        _wheelVisuals[i].localPosition = new Vector3(0f, -(hit.distance - 0.38f), 0f);
                    if (_wheelSpinPivots[i] != null)
                        _wheelSpinPivots[i].Rotate(fwdSpeed / 0.38f * Mathf.Rad2Deg * Time.fixedDeltaTime, 0f, 0f, Space.Self);
                }
                else if (_wheelVisuals[i] != null)
                {
                    _wheelVisuals[i].localPosition = new Vector3(0f, -(SuspensionRestDist - 0.38f), 0f);
                }
            }

            // 前後軸アンチロールバーで高速旋回時の横転を抑制
            ApplyAntiRoll(0, 1);
            ApplyAntiRoll(2, 3);
            GroundContactRatio = groundedWheels * 0.25f;
        }

        private void ApplyAntiRoll(int leftIdx, int rightIdx)
        {
            float force = (_wheelCompression[leftIdx] - _wheelCompression[rightIdx]) * AntiRollStiffness;
            if (Mathf.Abs(force) < 1f) return;
            _rb.AddForceAtPosition(-transform.up * force, _wheelAnchors[leftIdx].position);
            _rb.AddForceAtPosition(transform.up * force, _wheelAnchors[rightIdx].position);
        }

        private bool MustBrakeForTerrain(Vector3 position, Vector3 direction, float meters)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(meters / 4f));
            for (int step = 1; step <= steps; step++)
            {
                Vector3 probe = position + direction * (meters * step / steps);
                _streamer.Coordinates.LocalToWorld(probe.x, probe.y, probe.z, out double east, out _, out double south);
                if (!_streamer.IsTargetNearReady(east, south) || !RegionLocomotionMath.CanStand(_streamer.SampleGroundType(east, south)))
                    return true;
            }
            return false;
        }

        private void BuildBuggyVisuals()
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var bodyMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.84f, 0.36f, 0.14f) };
            var frameMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.16f, 0.18f, 0.21f) };
            var tireMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.10f, 0.10f, 0.11f) };
            var rimMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.58f, 0.60f, 0.62f) };
            var headMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(1f, 0.96f, 0.85f) };
            headMat.EnableKeyword("_EMISSION");
            headMat.SetColor("_EmissionColor", new Color(1.4f, 1.3f, 1.0f));
            _brakeLightMat = new Material(s) { hideFlags = HideFlags.DontSave, color = new Color(0.6f, 0.1f, 0.1f) };
            _brakeLightMat.EnableKeyword("_EMISSION");

            _rig = RegionVehicleRig.Create(RegionVehicleRig.BuggyModel, transform);
            if (_rig == null) BuildPrimitiveBody(bodyMat, frameMat, tireMat, headMat);
            BuildDriver(bodyMat, rimMat);
            BuildWheels(tireMat, rimMat);
        }

        /// <summary>モデルが無い時と、前の見た目を指定した時の車体。</summary>
        private void BuildPrimitiveBody(Material bodyMat, Material frameMat, Material tireMat, Material headMat)
        {
            AddPart("Chassis", PrimitiveType.Cube, new Vector3(0f, 0.50f, -0.05f), new Vector3(1.86f, 0.42f, 3.45f), Vector3.zero, bodyMat);
            AddPart("Nose Hood", PrimitiveType.Cube, new Vector3(0f, 0.56f, 1.28f), new Vector3(1.52f, 0.28f, 1.05f), new Vector3(12f, 0f, 0f), bodyMat);
            AddPart("Bumper", PrimitiveType.Cube, new Vector3(0f, 0.42f, 1.88f), new Vector3(1.78f, 0.20f, 0.24f), Vector3.zero, frameMat);
            AddPart("Roof Rack", PrimitiveType.Cube, new Vector3(0f, 1.48f, -0.30f), new Vector3(1.44f, 0.10f, 1.55f), Vector3.zero, frameMat);
            AddPart("Spare Tire", PrimitiveType.Cylinder, new Vector3(0f, 0.92f, -1.78f), new Vector3(0.72f, 0.22f, 0.72f), new Vector3(90f, 0f, 0f), tireMat);
            AddPart("Antenna", PrimitiveType.Cylinder, new Vector3(-0.62f, 1.95f, -1.4f), new Vector3(0.03f, 0.5f, 0.03f), Vector3.zero, frameMat);

            for (int side = -1; side <= 1; side += 2)
            {
                AddPart("PillarF" + side, PrimitiveType.Cube, new Vector3(side * 0.68f, 1.06f, 0.42f), new Vector3(0.08f, 0.84f, 0.08f), new Vector3(-16f, 0f, 0f), frameMat);
                AddPart("PillarR" + side, PrimitiveType.Cube, new Vector3(side * 0.68f, 1.06f, -1.04f), new Vector3(0.08f, 0.84f, 0.08f), new Vector3(8f, 0f, 0f), frameMat);
                AddPart("Headlight" + side, PrimitiveType.Cube, new Vector3(side * 0.56f, 0.54f, 1.82f), new Vector3(0.24f, 0.14f, 0.08f), Vector3.zero, headMat);
                AddPart("Taillight" + side, PrimitiveType.Cube, new Vector3(side * 0.64f, 0.62f, -1.76f), new Vector3(0.24f, 0.12f, 0.08f), Vector3.zero, _brakeLightMat);
            }
        }

        private void BuildDriver(Material bodyMat, Material rimMat)
        {
            _driverVisual = new GameObject("Seated Driver");
            _driverVisual.transform.SetParent(transform, false);
            // 新しい車体の座席は前の車体より低い
            if (_rig != null) _driverVisual.transform.localPosition = _rig.DriverSeat.localPosition + new Vector3(0.34f, -0.56f, 0.14f);
            var torso = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(torso.GetComponent<Collider>());
            torso.transform.SetParent(_driverVisual.transform, false);
            torso.transform.localPosition = new Vector3(-0.34f, 0.96f, -0.2f);
            torso.transform.localScale = new Vector3(0.38f, 0.44f, 0.24f);
            torso.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;
            var helm = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(helm.GetComponent<Collider>());
            helm.transform.SetParent(_driverVisual.transform, false);
            helm.transform.localPosition = new Vector3(-0.34f, 1.28f, -0.18f);
            helm.transform.localScale = new Vector3(0.28f, 0.28f, 0.28f);
            helm.GetComponent<MeshRenderer>().sharedMaterial = rimMat;
            _driverVisual.SetActive(false);
        }

        private void BuildWheels(Material tireMat, Material rimMat)
        {
            Vector3[] offsets =
            {
                new Vector3(-1.05f, 0.45f, 1.35f),
                new Vector3(1.05f, 0.45f, 1.35f),
                new Vector3(-1.05f, 0.45f, -1.35f),
                new Vector3(1.05f, 0.45f, -1.35f),
            };
            _wheelAnchors = new Transform[4];
            _wheelVisuals = new Transform[4];
            _wheelSpinPivots = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                var anchor = new GameObject("WheelAnchor " + i);
                anchor.transform.SetParent(transform, false);
                anchor.transform.localPosition = offsets[i];
                _wheelAnchors[i] = anchor.transform;

                var hub = new GameObject("WheelHub " + i);
                hub.transform.SetParent(anchor.transform, false);
                _wheelVisuals[i] = hub.transform;

                var spin = new GameObject("WheelSpin " + i);
                spin.transform.SetParent(hub.transform, false);
                _wheelSpinPivots[i] = spin.transform;
                if (_rig != null)
                {
                    _rig.AttachWheel(i, hub.transform, spin.transform);
                    continue;
                }

                var wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = "Tire " + i;
                Destroy(wheel.GetComponent<Collider>());
                wheel.transform.SetParent(spin.transform, false);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(0.76f, 0.24f, 0.76f);
                wheel.GetComponent<MeshRenderer>().sharedMaterial = tireMat;

                var rim = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rim.name = "Spoke " + i;
                Destroy(rim.GetComponent<Collider>());
                rim.transform.SetParent(spin.transform, false);
                rim.transform.localScale = new Vector3(0.50f, 0.42f, 0.14f);
                rim.GetComponent<MeshRenderer>().sharedMaterial = rimMat;
            }
        }

        private void AddPart(string partName, PrimitiveType type, Vector3 pos, Vector3 scale, Vector3 euler, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = partName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }
    }

    /// <summary>滑らかな距離追従・非対称地形貫通防止・速度連動視野角付き 3 人称追従カメラ。</summary>
    public sealed class RegionOpenWorldCamera : MonoBehaviour
    {
        public float YawDegrees;
        public float PitchDegrees = 18f;
        public float Distance = 6f;
        public float Sensitivity = 2.4f;
        public bool Active;

        private ILocomotionAgent _target;
        private Camera _cam;
        private float _smoothedTargetDist = 5.5f;
        private float _smoothedCollisionDist = 5.5f;
        private float _distVel;
        private float _smoothedHeight = 1.7f;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
        }

        public void SetTarget(ILocomotionAgent target, float? yaw = null, float? pitch = null)
        {
            _target = target;
            if (target != null) Distance = target.CameraDistance;
            if (yaw.HasValue) YawDegrees = yaw.Value;
            if (pitch.HasValue) PitchDegrees = Mathf.Clamp(pitch.Value, -15f, 75f);
        }

        private void LateUpdate()
        {
            if (!Active || _target == null || _target.Root == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            if (!RegionHost.InputBlocked)
            {
                float gain = Sensitivity * Mathf.Max(0.1f, RegionHost.LookSensitivity);
                float invert = RegionHost.InvertLookY ? -1f : 1f;
                if (RegionHost.MouseLook || Input.GetMouseButton(1))
                {
                    YawDegrees += Input.GetAxis("Mouse X") * gain * 2.5f;
                    PitchDegrees = Mathf.Clamp(PitchDegrees - Input.GetAxis("Mouse Y") * invert * gain * 2.0f, -10f, 78f);
                }
                Gamepad gamepad = Gamepad.current;
                if (gamepad != null)
                {
                    Vector2 look = gamepad.rightStick.ReadValue();
                    float degrees = gain * 60f * dt;
                    YawDegrees += look.x * degrees;
                    PitchDegrees = Mathf.Clamp(PitchDegrees - look.y * invert * degrees, -10f, 78f);
                }
                float scroll = Input.mouseScrollDelta.y;
                if (Mathf.Abs(scroll) > 0.01f)
                    Distance = Mathf.Clamp(Distance - scroll * 1.2f, 2.5f, 26f);
            }

            _smoothedTargetDist = Mathf.SmoothDamp(_smoothedTargetDist, Distance, ref _distVel, 0.14f, Mathf.Infinity, dt);
            _smoothedHeight = Mathf.Lerp(_smoothedHeight, _target.CameraHeightOffset, Mathf.Min(1f, dt * 10f));

            Vector3 pivot = _target.Root.position + Vector3.up * _smoothedHeight;
            Quaternion rot = Quaternion.Euler(PitchDegrees, YawDegrees, 0f);
            Vector3 dir = (rot * Vector3.back).normalized;

            float desiredDist = _smoothedTargetDist;
            if (Physics.SphereCast(pivot, 0.35f, dir, out RaycastHit hit, desiredDist,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                float clipped = Mathf.Max(0.8f, hit.distance - 0.25f);
                _smoothedCollisionDist = Mathf.Lerp(_smoothedCollisionDist, clipped, Mathf.Min(1f, dt * 18f));
            }
            else
            {
                _smoothedCollisionDist = Mathf.Lerp(_smoothedCollisionDist, desiredDist, Mathf.Min(1f, dt * 5.5f));
            }
            transform.SetPositionAndRotation(pivot + dir * _smoothedCollisionDist, rot);

            if (_cam != null)
            {
                float baseFov = Mathf.Clamp(RegionHost.FieldOfView > 30f ? RegionHost.FieldOfView : 62f, 50f, 100f);
                float speed = Vector3.ProjectOnPlane(_target.Velocity, Vector3.up).magnitude;
                float boost = _target is RegionBuggyController
                    ? Mathf.Clamp01(speed / 34f) * 8.5f
                    : Mathf.Clamp01((speed - 7.5f) / 6.5f) * 3.5f;
                _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, baseFov + boost, Mathf.Min(1f, dt * 6f));
            }
        }

        internal void SnapToTarget()
        {
            if (_target == null || _target.Root == null) return;
            _smoothedTargetDist = Distance;
            _smoothedCollisionDist = Distance;
            _smoothedHeight = _target.CameraHeightOffset;
            Pose pose = FollowPose(_target.Root.position, _target.CameraHeightOffset, Distance, YawDegrees, PitchDegrees);
            transform.SetPositionAndRotation(pose.position, pose.rotation);
        }

        internal static Pose FollowPose(Vector3 position, float height, float distance, float yaw, float pitch)
        {
            Vector3 pivot = position + Vector3.up * height;
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 offset = rot * new Vector3(0f, 0f, -distance);
            Vector3 desiredPos = pivot + offset;

            Vector3 dir = desiredPos - pivot;
            float dist = dir.magnitude;
            if (dist > 0.1f && Physics.SphereCast(pivot, 0.35f, dir / dist, out RaycastHit hit, dist,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                desiredPos = pivot + (dir / dist) * Mathf.Max(0.8f, hit.distance - 0.25f);
            }

            return new Pose(desiredPos, rot);
        }
    }

    /// <summary>徒歩（RegionFootController）と簡易ビークル（RegionBuggyController）の乗降・呼び出しを管理する。</summary>
    public sealed class RegionLocomotionManager : MonoBehaviour
    {
        public float MountRangeMeters = 6f;

        public LocomotionMode Mode { get; private set; } = LocomotionMode.OnFoot;
        public RegionFootController Foot { get; private set; }
        public RegionBuggyController Buggy { get; private set; }
        public ILocomotionAgent ActiveAgent { get { return Mode == LocomotionMode.Vehicle ? (ILocomotionAgent)Buggy : Foot; } }
        public bool IsEnabled { get; private set; }
        internal event System.Action<string> OperationRejected;

        private RegionChunkStreamer _streamer;
        private RegionOpenWorldCamera _followCamera;

        public void Initialize(RegionChunkStreamer streamer, RegionOpenWorldCamera followCamera)
        {
            _streamer = streamer;
            _followCamera = followCamera;

            var footGo = new GameObject("OpenWorld Walker");
            footGo.transform.SetParent(transform, false);
            Foot = footGo.AddComponent<RegionFootController>();
            Foot.Initialize(streamer, followCamera != null ? followCamera.transform : null);
            Foot.SetActive(false);

            var buggyGo = new GameObject("OpenWorld Buggy");
            buggyGo.transform.SetParent(transform, false);
            Buggy = buggyGo.AddComponent<RegionBuggyController>();
            Buggy.Initialize(streamer);
            Buggy.SetActive(false);
            buggyGo.SetActive(false);
        }

        public void EnterOpenWorld(Vector3 localPos, float yawDegrees)
        {
            IsEnabled = true;
            Mode = LocomotionMode.OnFoot;
            Foot.Teleport(localPos, yawDegrees);
            Foot.SetActive(true);
            Buggy.SetActive(false);
            if (_followCamera != null)
            {
                _followCamera.SetTarget(Foot, yawDegrees, 18f);
                _followCamera.SnapToTarget();
                _followCamera.Active = true;
            }
        }

        public void ExitOpenWorld()
        {
            IsEnabled = false;
            if (Foot != null) Foot.SetActive(false);
            if (Buggy != null) Buggy.SetActive(false);
            if (_followCamera != null) _followCamera.Active = false;
        }

        internal void ResetWorld()
        {
            ExitOpenWorld();
            Buggy.gameObject.SetActive(false);
            Mode = LocomotionMode.OnFoot;
        }

        public bool SummonBuggyNearby()
        {
            if (!IsEnabled || Mode != LocomotionMode.OnFoot || RegionHost.InsideCave || _streamer == null || _streamer.Coordinates == null) return false;
            Vector3 refPos = ActiveAgent.Root.position;
            _streamer.Coordinates.LocalToWorld(refPos.x, refPos.y, refPos.z,
                out double we, out _, out double ws);

            // 先に乗れる距離の内側を探し、無い時だけ 30 m まで広げる（崖寄りの所で 6 m の外に出て乗れなかった。2026-12-20 探索 v1）
            Func<double, double, RegionGround> parkable = ParkingGround(ActiveAgent.Root.eulerAngles.y);
            if (!RegionLocomotionMath.FindNearestStandable(we, ws, 4f, MountRangeMeters - 0.5f, 2f,
                    parkable, out double be, out double bs) &&
                !RegionLocomotionMath.FindNearestStandable(we, ws, 5f, 30f, 3f,
                    parkable, out be, out bs))
                return Reject("近くにバギーを呼び出せる地面がありません。");
            float gy = _streamer.SampleGroundHeight(be, bs);
            _streamer.Coordinates.WorldToLocal(be, gy, bs, out float lx, out float ly, out float lz);
            Buggy.Teleport(new Vector3(lx, ly, lz), ActiveAgent.Root.eulerAngles.y);
            _summonedFrom = refPos;
            _hasSummonedFrom = true;
            return true;
        }

        /// <summary>呼んだ場所から動いていなければ、乗れる距離の外に出た車にもそのまま乗れる。</summary>
        private Vector3 _summonedFrom;
        private bool _hasSummonedFrom;

        public bool ToggleMountVehicle()
        {
            if (!IsEnabled || RegionHost.InsideCave) return false;
            if (Mode == LocomotionMode.OnFoot)
            {
                // 呼んだ車には、呼んだ場所から動いていなければそのまま乗る（崖寄りの所では乗れる距離の外に
                // 出ることがあり、歩いて寄らせていた。2026-12-20 探索 v1 の所見「コラの塔のバギー位置」）
                if (!Buggy.IsSpawned && !SummonBuggyNearby()) return false;
                float dist = Vector3.Distance(Foot.Root.position, Buggy.Root.position);
                bool justSummoned = _hasSummonedFrom && Vector3.Distance(Foot.Root.position, _summonedFrom) < 3f;
                if (dist > MountRangeMeters && !justSummoned) return Reject("バギーに近づくと乗車できます。");
                _hasSummonedFrom = false;

                Foot.SetActive(false);
                Buggy.SetActive(true);
                Mode = LocomotionMode.Vehicle;
                if (_followCamera != null) _followCamera.SetTarget(Buggy);
                RegionHost.RaiseWorldSound("buggy_mount", Buggy.Root.position, 1f);
                return true;
            }
            else
            {
                Vector3 right = Vector3.ProjectOnPlane(Buggy.Root.right, Vector3.up).normalized;
                Vector3 fwd = Vector3.ProjectOnPlane(Buggy.Root.forward, Vector3.up).normalized;
                Vector3[] candidates =
                {
                    Buggy.Root.position - right * 2.4f,
                    Buggy.Root.position + right * 2.4f,
                    Buggy.Root.position - fwd * 3.1f,
                    Buggy.Root.position + fwd * 3.1f,
                    Buggy.Root.position + Vector3.up * 1.9f,
                };
                Vector3 dismount = Vector3.zero;
                bool found = false;
                for (int i = 0; i < candidates.Length; i++)
                {
                    if (TryStandingPosition(candidates[i], out dismount))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                    return Reject("降車できる地面がありません。少し移動してください。");
                Buggy.SetActive(false);
                Foot.Teleport(dismount, Buggy.Root.eulerAngles.y);
                Foot.SetActive(true);
                Mode = LocomotionMode.OnFoot;
                if (_followCamera != null) _followCamera.SetTarget(Foot);
                RegionHost.RaiseWorldSound("buggy_dismount", dismount, 1f);
                return true;
            }
        }

        private RegionGround LoadedGround(double east, double south)
        {
            return _streamer.IsTargetNearReady(east, south) ? _streamer.SampleGroundType(east, south) : RegionGround.Cliff;
        }

        // バギーの当たり箱（2.1×3.8 m）に、壁の厚みと車輪の張り出しの余裕を足した半分の大きさ
        private const float ParkHalfWidth = 1.35f;
        private const float ParkHalfLength = 2.2f;

        /// <summary>呼んだ車を置ける地面の判定。建物・駐車車両・障害物と重なる所は Cliff として返す。</summary>
        private Func<double, double, RegionGround> ParkingGround(float yawDegrees)
        {
            var footprints = new List<RegionObstacleFootprints>();
            var ground = new HashSet<Transform>();
            foreach (RegionChunkView view in _streamer.LoadedViews)
            {
                ground.Add(view.Root.transform);
                view.Root.GetComponentsInChildren(true, _footprintBuffer);
                footprints.AddRange(_footprintBuffer);
            }
            Quaternion rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 right = rotation * Vector3.right;
            return (east, south) =>
            {
                RegionGround type = LoadedGround(east, south);
                if (type != RegionGround.Walk && type != RegionGround.Steep) return type;
                _streamer.Coordinates.WorldToLocal(east, _streamer.SampleGroundHeight(east, south), south,
                    out float x, out float y, out float z);
                foreach (RegionObstacleFootprints holder in footprints)
                    if (holder.Overlaps(x, z, right, ParkHalfWidth, ParkHalfLength)) return RegionGround.Cliff;
                // 岩や大きな小物。箱の底を地面から浮かせ、地形と路面の当たりは数えない
                foreach (Collider hit in Physics.OverlapBox(new Vector3(x, y + 1.2f, z),
                             new Vector3(ParkHalfWidth, 0.85f, ParkHalfLength), rotation,
                             Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    Transform body = hit.transform;
                    if (Buggy != null && body.IsChildOf(Buggy.transform)) continue;
                    if (hit is MeshCollider && (ground.Contains(body) || (body.name == "Streets" && ground.Contains(body.parent)))) continue;
                    return RegionGround.Cliff;
                }
                return type;
            };
        }

        private readonly List<RegionObstacleFootprints> _footprintBuffer = new List<RegionObstacleFootprints>();

        private bool TryStandingPosition(Vector3 position, out Vector3 standing)
        {
            standing = position;
            _streamer.Coordinates.LocalToWorld(position.x, position.y, position.z, out double east, out _, out double south);
            if (!RegionLocomotionMath.CanStand(LoadedGround(east, south))) return false;
            standing.y = _streamer.SampleGroundHeight(east, south) + 0.15f;
            return !Physics.CheckCapsule(standing + Vector3.up * 0.5f, standing + Vector3.up * 1.4f, 0.35f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        private bool Reject(string message)
        {
            OperationRejected?.Invoke(message);
            return false;
        }

        public void ApplyOriginShift(Vector3 localDelta)
        {
            if (Foot != null) Foot.ApplyOriginShift(localDelta);
            _summonedFrom += localDelta;
            if (Buggy != null && Buggy.IsSpawned) Buggy.ApplyOriginShift(localDelta);
        }

        private void Update()
        {
            if (!IsEnabled || RegionHost.InputBlocked) return;
            Keyboard keyboard = Keyboard.current;
            Gamepad gamepad = Gamepad.current;
            if (Input.GetKeyDown(KeyCode.F) || keyboard?.fKey.wasPressedThisFrame == true || gamepad?.buttonWest.wasPressedThisFrame == true)
                ToggleMountVehicle();
            if (Mode == LocomotionMode.OnFoot &&
                (Input.GetKeyDown(KeyCode.B) || keyboard?.bKey.wasPressedThisFrame == true || gamepad?.dpad.down.wasPressedThisFrame == true))
                SummonBuggyNearby();
        }
    }
}
