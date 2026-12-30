using UnityEngine;
using UnityEngine.InputSystem;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 3D ワールド上のドローン本体・オートパイロット・別カメラリグを統合制御するコンポーネント。
    /// IDroneIdleBehavior の差し替え口を持ち、Floating Origin に追従する。
    /// </summary>
    public sealed class DroneController : MonoBehaviour
    {
        public DroneAutopilot Autopilot { get; private set; }
        public DroneCameraRig CameraRig { get; private set; }
        public bool IsActive { get; private set; }
        public Transform SoundAnchor => _bodyVisual != null ? _bodyVisual : transform;

        private RegionChunkStreamer _streamer;
        private Transform _bodyVisual;
        private Transform[] _rotors;
        private int _idlePresetIndex;
        internal bool FlightPaused { get; set; }

        private void Awake()
        {
            Autopilot = new DroneAutopilot(new OrbitLoiterBehavior());
            CameraRig = gameObject.AddComponent<DroneCameraRig>();
            CameraRig.EnsureInitialized();
            BuildVisualProxy();
        }

        public void Bind(RegionChunkStreamer streamer)
        {
            _streamer = streamer;
        }

        public void Dispatch(double startEastM, double startSouthM, float startAltM,
            double targetEastM, double targetSouthM, DroneDisplayMode displayMode)
        {
            IsActive = true;
            FlightPaused = false;
            if (_bodyVisual != null) _bodyVisual.gameObject.SetActive(true);
            Autopilot.Dispatch(startEastM, startSouthM, startAltM, targetEastM, targetSouthM);
            CameraRig.ResetGimbal();
            CameraRig.SetDisplayMode(displayMode);
            SyncTransform(0f);
        }

        public void SetTarget(double targetEastM, double targetSouthM)
        {
            IsActive = true;
            if (_bodyVisual != null) _bodyVisual.gameObject.SetActive(true);
            Autopilot.SetTarget(targetEastM, targetSouthM);
        }

        public void ReturnHome(double homeEastM, double homeSouthM)
        {
            if (!IsActive) return;
            Autopilot.ReturnTo(homeEastM, homeSouthM);
        }

        public void SetDisplayMode(DroneDisplayMode mode)
        {
            CameraRig.SetDisplayMode(mode);
        }

        /// <summary>到着後アイドリング挙動を任意の IDroneIdleBehavior 実装へ差し替える。</summary>
        public void SetIdleBehavior(IDroneIdleBehavior behavior)
        {
            Autopilot.SetIdleBehavior(behavior);
        }

        /// <summary>組み込みアイドリング挙動（周回旋回 ⇄ 8の字巡回）を切り替える。</summary>
        public string CycleIdleBehavior()
        {
            if (Autopilot.Telemetry.State == DroneFlightState.ManualHover)
            {
                CameraRig.ManualGimbal = false;
                Autopilot.ResumeAutopilot();
                return Autopilot.IdleBehavior.DisplayName;
            }
            _idlePresetIndex = (_idlePresetIndex + 1) % 2;
            IDroneIdleBehavior next = _idlePresetIndex == 0
                ? (IDroneIdleBehavior)new OrbitLoiterBehavior()
                : new FigureEightLoiterBehavior();
            Autopilot.SetIdleBehavior(next);
            CameraRig.ManualGimbal = false;
            return next.DisplayName;
        }

        public void Deactivate()
        {
            IsActive = false;
            FlightPaused = false;
            CameraRig.SetDisplayMode(DroneDisplayMode.Hidden);
            if (_bodyVisual != null) _bodyVisual.gameObject.SetActive(false);
        }

        public void ApplyOriginShift(Vector3 localDelta)
        {
            if (_bodyVisual != null) _bodyVisual.position += localDelta;
            CameraRig.ApplyOriginShift(localDelta);
        }

        private void Update()
        {
            if (!IsActive || FlightPaused || _streamer == null || _streamer.Coordinates == null) return;
            float dt = Time.deltaTime;
            if (CameraRig.DisplayMode == DroneDisplayMode.FullScreen && !RegionHost.InputBlocked)
                HandleManualControl(dt);
            Autopilot.Step(dt, _streamer.SampleGroundHeight, _streamer.Coordinates.WorldSizeMeters);
            SyncTransform(dt);
        }

        private void HandleManualControl(float dt)
        {
            Keyboard kb = Keyboard.current;
            Gamepad gp = Gamepad.current;
            Vector2 keys = RegionGamepad.KeyboardMove(kb);
            Vector2 stick = gp != null ? gp.leftStick.ReadValue() : Vector2.zero;
            Vector2 move = keys.sqrMagnitude > 0.01f ? keys : stick;

            float up = 0f;
            if (kb?.spaceKey.isPressed == true || kb?.eKey.isPressed == true || Input.GetKey(KeyCode.Space)) up += 1f;
            if (kb?.cKey.isPressed == true || kb?.qKey.isPressed == true || kb?.leftCtrlKey.isPressed == true || Input.GetKey(KeyCode.C)) up -= 1f;
            if (gp != null)
            {
                float trig = RegionGamepad.TriggerAxis(gp);
                if (Mathf.Abs(trig) > 0.05f) up = trig;
            }

            float yawDelta = 0f;
            float pitchDelta = 0f;
            float zoomDelta = Input.mouseScrollDelta.y;
            float sens = Mathf.Max(0.2f, RegionHost.LookSensitivity);
            float inv = RegionHost.InvertLookY ? -1f : 1f;
            if (RegionHost.MouseLook || Input.GetMouseButton(1))
            {
                yawDelta += Input.GetAxis("Mouse X") * 2.4f * sens;
                pitchDelta -= Input.GetAxis("Mouse Y") * 2.0f * sens * inv;
            }
            if (gp != null)
            {
                Vector2 look = gp.rightStick.ReadValue();
                yawDelta += look.x * 95f * sens * dt;
                pitchDelta -= look.y * 75f * sens * inv * dt;
                if (gp.dpad.up.isPressed) zoomDelta += dt * 3f;
                if (gp.dpad.down.isPressed) zoomDelta -= dt * 3f;
            }

            bool boost = kb?.leftShiftKey.isPressed == true || Input.GetKey(KeyCode.LeftShift) || gp?.leftStickButton.isPressed == true;
            if (Mathf.Abs(move.x) > 0.02f || Mathf.Abs(move.y) > 0.02f || Mathf.Abs(up) > 0.02f)
            {
                if (!CameraRig.ManualGimbal)
                {
                    CameraRig.ManualGimbal = true;
                    CameraRig.AdjustGimbal(Autopilot.Telemetry.HeadingDeg, 0f, 0f);
                }
                Autopilot.ManualControl(move.y, move.x, up, yawDelta, boost);
                CameraRig.AdjustGimbal(yawDelta, pitchDelta, zoomDelta);
            }
            else if (Autopilot.Telemetry.State == DroneFlightState.ManualHover)
            {
                Autopilot.ManualControl(0f, 0f, 0f, yawDelta, boost);
                CameraRig.AdjustGimbal(yawDelta, pitchDelta, zoomDelta);
            }
            else if (Mathf.Abs(zoomDelta) > 0.01f)
            {
                CameraRig.AdjustGimbal(0f, 0f, zoomDelta);
            }
        }

        private void SyncTransform(float dt)
        {
            if (_streamer == null || _streamer.Coordinates == null) return;
            DroneTelemetry t = Autopilot.Telemetry;
            _streamer.Coordinates.WorldToLocal(t.EastM, t.AltitudeM, t.SouthM,
                out float lx, out float ly, out float lz);
            var localPos = new Vector3(lx, ly, lz);

            if (_bodyVisual != null)
            {
                _bodyVisual.position = localPos;
                _bodyVisual.rotation = Quaternion.Euler(t.PitchDeg, t.HeadingDeg, t.RollDeg);
                if (_rotors != null)
                {
                    float spin = dt * 1440f;
                    for (int i = 0; i < _rotors.Length; i++)
                        if (_rotors[i] != null) _rotors[i].Rotate(0f, spin, 0f, Space.Self);
                }
            }

            float lookHeight = dt > 0f ? Autopilot.GimbalLookHeightM : _streamer.SampleGroundHeight(Autopilot.TargetEastM, Autopilot.TargetSouthM) + 8f;
            _streamer.Coordinates.WorldToLocal(Autopilot.GimbalLookEastM, lookHeight, Autopilot.GimbalLookSouthM,
                out float lookX, out float lookY, out float lookZ);
            CameraRig.UpdateGimbal(localPos, new Vector3(lookX, lookY, lookZ), dt);
        }

        private void BuildVisualProxy()
        {
            var root = new GameObject("Drone Visual");
            root.transform.SetParent(transform, false);
            _bodyVisual = root.transform;

            RegionVehicleRig rig = RegionVehicleRig.Create("survey_drone", _bodyVisual);
            if (rig != null)
            {
                _rotors = rig.Rotors;
                _bodyVisual.gameObject.SetActive(false);
                return;
            }

            Material bodyMat = CreateSimpleMaterial(new Color(0.18f, 0.21f, 0.25f));
            Material accentMat = CreateSimpleMaterial(new Color(0.92f, 0.56f, 0.16f));
            Material lensMat = CreateSimpleMaterial(new Color(0.12f, 0.72f, 0.88f));

            var hull = GameObject.CreatePrimitive(PrimitiveType.Cube);
            hull.name = "Hull";
            Destroy(hull.GetComponent<Collider>());
            hull.transform.SetParent(_bodyVisual, false);
            hull.transform.localScale = new Vector3(0.56f, 0.24f, 1.38f);
            hull.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;

            var canopy = GameObject.CreatePrimitive(PrimitiveType.Cube);
            canopy.name = "Canopy";
            Destroy(canopy.GetComponent<Collider>());
            canopy.transform.SetParent(_bodyVisual, false);
            canopy.transform.localPosition = new Vector3(0f, 0.14f, 0.08f);
            canopy.transform.localScale = new Vector3(0.42f, 0.14f, 0.85f);
            canopy.GetComponent<MeshRenderer>().sharedMaterial = accentMat;

            var nose = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            nose.name = "Gimbal";
            Destroy(nose.GetComponent<Collider>());
            nose.transform.SetParent(_bodyVisual, false);
            nose.transform.localPosition = new Vector3(0f, -0.22f, 0.45f);
            nose.transform.localScale = new Vector3(0.32f, 0.30f, 0.32f);
            nose.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;

            var lens = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            lens.name = "Gimbal Lens";
            Destroy(lens.GetComponent<Collider>());
            lens.transform.SetParent(nose.transform, false);
            lens.transform.localPosition = new Vector3(0f, -0.1f, 0.48f);
            lens.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            lens.transform.localScale = new Vector3(0.52f, 0.24f, 0.52f);
            lens.GetComponent<MeshRenderer>().sharedMaterial = lensMat;

            // 着陸スキッド
            for (int side = -1; side <= 1; side += 2)
            {
                var skid = GameObject.CreatePrimitive(PrimitiveType.Cube);
                skid.name = "Skid";
                Destroy(skid.GetComponent<Collider>());
                skid.transform.SetParent(_bodyVisual, false);
                skid.transform.localPosition = new Vector3(side * 0.38f, -0.32f, 0f);
                skid.transform.localScale = new Vector3(0.06f, 0.06f, 1.15f);
                skid.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;
            }

            Vector3[] armPos =
            {
                new Vector3(0.92f, 0.08f, 0.85f),
                new Vector3(-0.92f, 0.08f, 0.85f),
                new Vector3(0.92f, 0.08f, -0.85f),
                new Vector3(-0.92f, 0.08f, -0.85f),
            };
            _rotors = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
                arm.name = "Arm " + i;
                Destroy(arm.GetComponent<Collider>());
                arm.transform.SetParent(_bodyVisual, false);
                Vector3 end = new Vector3(armPos[i].x, 0.02f, armPos[i].z);
                arm.transform.localPosition = end * 0.5f;
                arm.transform.localRotation = Quaternion.LookRotation(end.normalized, Vector3.up);
                arm.transform.localScale = new Vector3(0.08f, 0.06f, end.magnitude);
                arm.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;

                var hub = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                hub.name = "Motor " + i;
                Destroy(hub.GetComponent<Collider>());
                hub.transform.SetParent(_bodyVisual, false);
                hub.transform.localPosition = armPos[i] - Vector3.up * 0.05f;
                hub.transform.localScale = new Vector3(0.16f, 0.08f, 0.16f);
                hub.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;

                var rotor = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                rotor.name = "Rotor " + i;
                Destroy(rotor.GetComponent<Collider>());
                rotor.transform.SetParent(_bodyVisual, false);
                rotor.transform.localPosition = armPos[i];
                rotor.transform.localScale = new Vector3(0.82f, 0.022f, 0.82f);
                rotor.GetComponent<MeshRenderer>().sharedMaterial = accentMat;
                _rotors[i] = rotor.transform;
            }
            _bodyVisual.gameObject.SetActive(false);
        }

        private static Material CreateSimpleMaterial(Color color)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(s) { hideFlags = HideFlags.DontSave };
            m.color = color;
            return m;
        }
    }
}
