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
        [SerializeField] private Vector3 entry;

        private CharacterController capsule;
        private Transform grip, seatEye;
        private Vector3 heldPosition, beforeSeat;
        private Quaternion heldRotation, beforeSeatLook;
        private Transform heldParent;
        private float yaw, pitch, verticalSpeed, blockedUntil;
        private GUIStyle promptStyle;

        public RegionBuildingInteractable Held { get; private set; }
        public RegionBuildingInteractable Seated { get; private set; }

        public void Configure(Vector3 feet) => entry = feet;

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
            PlaceAt(entry, transform.rotation);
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
            if (!Application.isBatchMode && keys?.escapeKey.wasPressedThisFrame == true) UnlockCursor();
            if (!Application.isBatchMode && mouse?.leftButton.wasPressedThisFrame == true) LockCursor();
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
                Vector3 step = Quaternion.Euler(0f, yaw, 0f) * new Vector3(move.x * Speed, verticalSpeed, move.y * Speed);
                capsule.Move(step * Time.deltaTime);
            }
            UpdateEye();
            if ((keys?.eKey.wasPressedThisFrame == true || pad?.buttonWest.wasPressedThisFrame == true) &&
                (LookTarget() || Seated) && !TryInteract())
                blockedUntil = Time.unscaledTime + 1.5f;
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

        private void OnGUI()
        {
            if (Application.isBatchMode) return;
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
        }
    }
}
