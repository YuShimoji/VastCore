using UnityEngine;

namespace Vastcore.RegionMap
{
    [DisallowMultipleComponent]
    public sealed class RegionBuildingInteractable : MonoBehaviour
    {
        public enum Use { Open, PickUp, Place, Sit }

        [SerializeField] private Use use;
        [SerializeField] private string label = "";
        [SerializeField] private Transform anchor;
        [SerializeField] private Vector3 openOffset;
        [SerializeField] private Vector3 openRotation;

        private Vector3 closedPosition;
        private Quaternion closedRotation;
        private Collider[] colliders;
        private Collider[] heldColliders;
        private RegionBuildingInteractable support;
        private RegionBuildingInteractable occupant;
        private Transform initialParent;

        public string Label => string.IsNullOrWhiteSpace(label) ? gameObject.name : label;
        public bool IsOpen { get; private set; }
        public RegionBuildingInteractable Occupant => occupant;
        internal Use Action => use;
        internal RegionBuildingInteractable Support => support;
        private Transform Pose => anchor ? anchor : transform;

        private void Awake()
        {
            initialParent = transform.parent;
            closedPosition = Pose.localPosition;
            closedRotation = Pose.localRotation;
            colliders = Pose.GetComponentsInChildren<Collider>();
        }

        public string Prompt(RegionBuildingWalk visitor)
        {
            switch (use)
            {
                case Use.Open: return (IsOpen ? "閉める  " : "開ける  ") + Label;
                case Use.PickUp: return visitor.Held ? "手に持った物を先に置く" : "取る  " + Label;
                case Use.Place:
                    if (visitor.Held) return (occupant ? "使用中  " : "置く  ") + Label;
                    return occupant ? occupant.Prompt(visitor) : "置き場所  " + Label;
                case Use.Sit: return "座る  " + Label;
                default: return "";
            }
        }

        public bool TryUse(RegionBuildingWalk visitor)
        {
            switch (use)
            {
                case Use.Open: return Toggle(visitor);
                case Use.PickUp: return visitor.TryPickUp(this);
                case Use.Place: return occupant ? visitor.TryPickUp(occupant) : visitor.TryPlace(this);
                case Use.Sit: return visitor.TrySit(this, Pose);
                default: return false;
            }
        }

        private bool Toggle(RegionBuildingWalk visitor)
        {
            bool open = !IsOpen;
            SetOpenPose(open);
            Physics.SyncTransforms();
            foreach (Collider collider in colliders)
            {
                if (!collider || !collider.transform.IsChildOf(Pose) || !visitor.Obstructs(collider)) continue;
                SetOpenPose(IsOpen);
                Physics.SyncTransforms();
                return false;
            }
            IsOpen = open;
            return true;
        }

        private void SetOpenPose(bool open)
        {
            Pose.SetLocalPositionAndRotation(
                closedPosition + (open ? closedRotation * openOffset : Vector3.zero),
                closedRotation * (open ? Quaternion.Euler(openRotation) : Quaternion.identity));
        }

        internal void HoldAt(Transform grip)
        {
            if (support) support.occupant = null;
            support = null;
            var enabled = new System.Collections.Generic.List<Collider>();
            foreach (Collider collider in colliders)
            {
                if (!collider || !collider.enabled) continue;
                collider.enabled = false;
                enabled.Add(collider);
            }
            heldColliders = enabled.ToArray();
            transform.SetParent(grip, true);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
        }

        internal void ReleaseOnto(RegionBuildingInteractable surface)
        {
            if (support) support.occupant = null;
            support = surface;
            surface.occupant = this;
            transform.SetParent(surface.Pose, true);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            RestoreColliders();
        }

        internal void ReleaseAt(Transform parent, Vector3 position, Quaternion rotation)
        {
            transform.SetParent(parent, true);
            transform.SetLocalPositionAndRotation(position, rotation);
            RestoreColliders();
        }

        private void RestoreColliders()
        {
            if (heldColliders != null)
            {
                foreach (Collider collider in heldColliders)
                {
                    if (collider) collider.enabled = true;
                }
                heldColliders = null;
            }
            Physics.SyncTransforms();
        }

        internal void RestoreOpen(bool open)
        {
            SetOpenPose(open);
            IsOpen = open;
        }

        internal void RestoreInitialPlacement()
        {
            if (support) support.occupant = null;
            support = null;
            ReleaseAt(initialParent, closedPosition, closedRotation);
        }
    }
}
