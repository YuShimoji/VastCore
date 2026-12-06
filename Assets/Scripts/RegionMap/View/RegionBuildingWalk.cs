using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Vastcore.RegionMap
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class RegionBuildingWalk : MonoBehaviour
    {
        private const float Reach = 2.35f;
        private const float Speed = 2.6f;
        private const float SprintSpeed = 4.7f;
        [SerializeField] private Vector3 entry;
        [SerializeField] private Transform fixtures;
        [SerializeField] private string fixtureSaveKey;

        private CharacterController capsule;
        private Transform grip, seatEye;
        private Vector3 heldPosition, beforeSeat;
        private Quaternion heldRotation, beforeSeatLook, entryLook;
        private Transform heldParent;
        private float yaw, pitch, verticalSpeed, blockedUntil;
        private GUIStyle promptStyle;
        private Dictionary<string, RegionBuildingInteractable> fixtureIds;
        private string saveFeedback;
        private float saveFeedbackUntil;
        private readonly RegionReviewControls controls = new RegionReviewControls();
        private bool cursorWasLocked;

        public RegionBuildingInteractable Held { get; private set; }
        public RegionBuildingInteractable Seated { get; private set; }

        public void Configure(Vector3 feet) => entry = feet;

        public void ConfigureFixtureSave(Transform root, string packageId)
        {
            fixtures = root;
            fixtureSaveKey = "Vastcore.EnvironmentPackages.Fixtures.v1." + packageId;
        }

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            var walker = new GameObject("Building Walk Capsule");
            // A downward interaction ray can otherwise hit the player's own shoulder.
            walker.layer = LayerMask.NameToLayer("Ignore Raycast");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(walker, gameObject.scene);
            capsule = walker.AddComponent<CharacterController>();
            capsule.radius = 0.24f;
            capsule.height = 1.76f;
            capsule.center = 0.88f * Vector3.up;
            capsule.stepOffset = 0.2f;
            capsule.skinWidth = 0.027f;
            capsule.minMoveDistance = 0f;
            grip = new GameObject("Hand").transform;
            grip.SetParent(transform, false);
            grip.localPosition = new Vector3(0.24f, -0.23f, 0.55f);
            entryLook = transform.rotation;
            PlaceAt(entry, entryLook);
            if (fixtures) IndexFixtures();
            if (!Application.isBatchMode) LockCursor();
        }

        private void OnDisable()
        {
            if (!capsule && !grip) return;
            if (Held) Held.ReleaseAt(heldParent, heldPosition, heldRotation);
            Held = null;
            Seated = null;
            if (grip) Destroy(grip.gameObject);
            if (capsule) Destroy(capsule.gameObject);
            if (!Application.isBatchMode) UnlockCursor();
        }

        public void PlaceAt(Vector3 feet, Quaternion look)
        {
            if (!capsule || Seated) return;
            capsule.enabled = false;
            capsule.transform.position = feet;
            capsule.enabled = true;
            verticalSpeed = 0f;
            SetLook(look);
            UpdateEye();
            Physics.SyncTransforms();
        }

        public bool TryInteract()
        {
            if (Seated) return TryStand();
            if (!capsule) return false;
            RegionBuildingInteractable target = LookTarget();
            return target && target.TryUse(this);
        }

        private void Update()
        {
            Keyboard keys = Keyboard.current;
            Mouse mouse = Mouse.current;
            Gamepad pad = Gamepad.current;
            bool hadControlsOpen = controls.IsOpen;
            controls.HandleToggle(keys, OnControlsToggled, escapeCloses: true);
            if (hadControlsOpen || controls.IsOpen) return;
            if (!Application.isBatchMode && keys?.escapeKey.wasPressedThisFrame == true) UnlockCursor();
            if (!Application.isBatchMode && mouse?.leftButton.wasPressedThisFrame == true) LockCursor();
            if (keys?.homeKey.wasPressedThisFrame == true) ReturnToEntry();
            Vector2 look = (pad?.rightStick.ReadValue() ?? Vector2.zero) * (110f * Time.deltaTime);
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked) look += mouse.delta.ReadValue() * 0.12f;
            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -80f, 80f);
            if (!Seated)
            {
                Vector2 move = pad?.leftStick.ReadValue() ?? Vector2.zero;
                if (keys != null)
                {
                    move.x += (keys.dKey.isPressed ? 1f : 0f) - (keys.aKey.isPressed ? 1f : 0f);
                    move.y += (keys.wKey.isPressed ? 1f : 0f) - (keys.sKey.isPressed ? 1f : 0f);
                }
                move = Vector2.ClampMagnitude(move, 1f);
                if (capsule.isGrounded && verticalSpeed < 0f) verticalSpeed = -1f;
                verticalSpeed -= 13f * Time.deltaTime;
                bool sprint = keys?.leftShiftKey.isPressed == true || keys?.rightShiftKey.isPressed == true ||
                    pad?.leftStickButton.isPressed == true;
                float speed = sprint ? SprintSpeed : Speed;
                Vector3 step = Quaternion.Euler(0f, yaw, 0f) * new Vector3(move.x * speed, verticalSpeed, move.y * speed);
                capsule.Move(step * Time.deltaTime);
            }
            UpdateEye();
            if ((keys?.eKey.wasPressedThisFrame == true || pad?.buttonWest.wasPressedThisFrame == true) &&
                (LookTarget() || Seated) && !TryInteract())
                blockedUntil = Time.unscaledTime + 1.5f;
            if (fixtureIds == null || keys == null) return;
            if (keys.f5Key.wasPressedThisFrame) SaveFixtures();
            if (keys.f9Key.wasPressedThisFrame) LoadFixtures();
        }

        [Serializable]
        private sealed class FixtureSave
        {
            public List<FixtureState> states = new List<FixtureState>();
        }

        [Serializable]
        private sealed class FixtureState
        {
            public string name;
            public bool open;
            public string onSurface;
        }

        private void IndexFixtures()
        {
            var index = new Dictionary<string, RegionBuildingInteractable>(StringComparer.Ordinal);
            foreach (RegionBuildingInteractable fixture in fixtures.GetComponentsInChildren<RegionBuildingInteractable>())
            {
                if (fixture.Action == RegionBuildingInteractable.Use.Sit) continue;
                if (!index.TryAdd(fixture.name, fixture)) return;
            }
            if (index.Count > 0) fixtureIds = index;
        }

        private void SaveFixtures()
        {
            string json = CaptureFixtureState();
            if (json == null)
            {
                ShowSaveFeedback("手に持った物を先に置く");
                return;
            }
            PlayerPrefs.SetString(fixtureSaveKey, json);
            PlayerPrefs.Save();
            ShowSaveFeedback("設備の状態を保存しました");
        }

        private void LoadFixtures()
        {
            if (!PlayerPrefs.HasKey(fixtureSaveKey))
            {
                ShowSaveFeedback("保存した状態がありません");
                return;
            }
            ShowSaveFeedback(RestoreFixtureState(PlayerPrefs.GetString(fixtureSaveKey))
                ? "設備の状態を復元しました" : "復元できませんでした。手に持った物を置き、立ってからお試しください");
        }

        private string CaptureFixtureState()
        {
            if (Held || fixtureIds == null) return null;
            var save = new FixtureSave();
            foreach (RegionBuildingInteractable fixture in fixtureIds.Values)
            {
                if (fixture.Action == RegionBuildingInteractable.Use.Place) continue;
                save.states.Add(new FixtureState { name = fixture.name, open = fixture.IsOpen,
                    onSurface = fixture.Support ? fixture.Support.name : "" });
            }
            return JsonUtility.ToJson(save);
        }

        private bool RestoreFixtureState(string json)
        {
            if (Held || Seated || fixtureIds == null || string.IsNullOrEmpty(json)) return false;
            FixtureSave save;
            try { save = JsonUtility.FromJson<FixtureSave>(json); }
            catch (ArgumentException) { return false; }
            if (save?.states == null || save.states.Count == 0) return false;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var occupied = new HashSet<string>(StringComparer.Ordinal);
            foreach (FixtureState state in save.states)
            {
                if (state == null || string.IsNullOrEmpty(state.name) || !visited.Add(state.name) ||
                    !fixtureIds.TryGetValue(state.name, out var fixture) ||
                    fixture.Action == RegionBuildingInteractable.Use.Place) return false;
                if (!string.IsNullOrEmpty(state.onSurface) && (fixture.Action != RegionBuildingInteractable.Use.PickUp ||
                    !fixtureIds.TryGetValue(state.onSurface, out var surface) ||
                    surface.Action != RegionBuildingInteractable.Use.Place || !occupied.Add(state.onSurface))) return false;
            }
            // The entry is clear of the saved doors and drawers, even when they reopen.
            PlaceAt(entry, entryLook);
            foreach (RegionBuildingInteractable fixture in fixtureIds.Values)
            {
                if (fixture.Action == RegionBuildingInteractable.Use.PickUp) fixture.RestoreInitialPlacement();
                if (fixture.Action == RegionBuildingInteractable.Use.Open) fixture.RestoreOpen(false);
            }
            foreach (FixtureState state in save.states)
            {
                RegionBuildingInteractable fixture = fixtureIds[state.name];
                if (fixture.Action == RegionBuildingInteractable.Use.Open) fixture.RestoreOpen(state.open);
                if (!string.IsNullOrEmpty(state.onSurface)) fixture.ReleaseOnto(fixtureIds[state.onSurface]);
            }
            Physics.SyncTransforms();
            return true;
        }

        private void ShowSaveFeedback(string feedback)
        {
            saveFeedback = feedback;
            saveFeedbackUntil = Time.unscaledTime + 3f;
        }

        private void SetLook(Quaternion rotation)
        {
            yaw = rotation.eulerAngles.y;
            pitch = Mathf.DeltaAngle(0f, rotation.eulerAngles.x);
        }

        private void UpdateEye()
        {
            Vector3 eye = Seated && seatEye ? seatEye.position : capsule.transform.position + RegionParkWalk.EyeHeight * Vector3.up;
            transform.SetPositionAndRotation(eye, Quaternion.Euler(pitch, yaw, 0f));
        }

        private RegionBuildingInteractable LookTarget()
        {
            var ray = new Ray(transform.position, transform.forward);
            return Physics.Raycast(ray, out RaycastHit hit, Reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide)
                ? hit.collider.GetComponentInParent<RegionBuildingInteractable>() : null;
        }

        internal bool Obstructs(Collider obstacle)
        {
            if (!capsule.enabled || !obstacle.enabled || obstacle.isTrigger) return false;
            return obstacle.bounds.Intersects(capsule.bounds);
        }

        internal bool TryPickUp(RegionBuildingInteractable item)
        {
            if (Held) return false;
            HoldOrigin(item);
            item.HoldAt(grip);
            Held = item;
            return true;
        }

        private void HoldOrigin(RegionBuildingInteractable item)
        {
            heldParent = item.transform.parent;
            heldPosition = item.transform.localPosition;
            heldRotation = item.transform.localRotation;
        }

        internal bool TryPlace(RegionBuildingInteractable surface)
        {
            if (!Held) return false;
            Held.ReleaseOnto(surface);
            Held = null;
            return true;
        }

        internal bool TrySit(RegionBuildingInteractable seat, Transform eye)
        {
            if (Seated || eye == seat.transform) return false;
            beforeSeat = capsule.transform.position;
            beforeSeatLook = transform.rotation;
            capsule.enabled = false;
            seatEye = eye;
            Seated = seat;
            SetLook(eye.rotation);
            UpdateEye();
            return true;
        }

        private bool TryStand()
        {
            Vector3 low = beforeSeat + Vector3.up * (capsule.radius + 0.035f);
            Vector3 high = beforeSeat + Vector3.up * (capsule.height - capsule.radius);
            if (Physics.CheckCapsule(low, high, capsule.radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            Seated = null;
            PlaceAt(beforeSeat, beforeSeatLook);
            return true;
        }

        private static void LockCursor()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private static void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void ReturnToEntry()
        {
            if (Seated && !TryStand())
            {
                blockedUntil = Time.unscaledTime + 1.5f;
                return;
            }
            PlaceAt(entry, entryLook);
        }

        private void OnControlsToggled(bool open)
        {
            if (open)
            {
                cursorWasLocked = Cursor.lockState == CursorLockMode.Locked;
                UnlockCursor();
            }
            else if (cursorWasLocked) LockCursor();
        }

        private void OnGUI()
        {
            if (Application.isBatchMode || !capsule) return;
            promptStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 16 };
            float center = Screen.width * 0.5f;
            float height = Screen.height * 0.5f;
            GUI.Label(new Rect(center - 10f, height - 10f, 20f, 20f), "+", promptStyle);
            RegionBuildingInteractable target = Seated ? null : LookTarget();
            string info = Seated ? "立つ" : target ? target.Prompt(this) : "";
            if (Time.unscaledTime < blockedUntil) info = "ここでは操作できません";
            else if (!string.IsNullOrEmpty(info)) info = "[E] / [X]  " + info;
            if (Held) info += (info.Length == 0 ? "" : "    ") + "手に持つ  " + Held.Label;
            if (info.Length > 0)
            {
                GUI.Box(new Rect(center - 190f, height + 20f, 380f, 33f), "");
                GUI.Label(new Rect(center - 190f, height + 20f, 380f, 33f), info, promptStyle);
            }
            if (fixtureIds != null)
            {
                string hint = Time.unscaledTime < saveFeedbackUntil ? saveFeedback : "[F5] 設備を保存    [F9] 入口へ戻り復元";
                GUI.Label(new Rect(center - 270f, Screen.height - 42f, 540f, 24f), hint, promptStyle);
            }
            controls.Draw(12f, "建物の自由歩行", "WASD 移動  /  マウス 視点  /  Shift ダッシュ\nE 設備を操作  /  Esc カーソル解放\n左クリックで視点操作を再開\nパッドは左右スティック・左押込・西ボタン" +
                (fixtureIds == null ? "" : "\nF5 設備保存  /  F9 復元"), "入口へ戻る（Home）", ReturnToEntry,
                onToggle: OnControlsToggled);
        }
    }
}
