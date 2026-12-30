using System;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// レシピから作った乗り物（Assets/Art/Vehicles）の見た目。車体・車輪・腕・ばね・回転翼の部品を持ち、
    /// 物理側の車輪の位置に合わせて腕とばねを伸縮させる。力の計算はしない。
    /// </summary>
    public sealed class RegionVehicleRig : MonoBehaviour
    {
        /// <summary>前の見た目（基本図形の組み合わせ）へ戻す起動引数。見比べる時に使う。</summary>
        public const string PrimitiveArgument = "-primitiveVehicles";
        /// <summary>撮り比べの間だけ、起動引数と同じ働きをする。</summary>
        public static bool ForcePrimitives;
        /// <summary>乗れる車の車種。起動引数 -buggyModel hauler_buggy で、荷箱付きの運搬型に替える。</summary>
        public static string BuggyModel
        {
            get
            {
                string[] args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "-buggyModel");
                return at >= 0 && at + 1 < args.Length ? args[at + 1] : "expedition_buggy";
            }
        }
        private const string Folder = "RegionMap3D/Vehicles/";
        private const float HubInset = 0.17f;

        public Transform[] Wheels = Array.Empty<Transform>();
        public Transform[] Hubs = Array.Empty<Transform>();
        public Transform[] Arms = Array.Empty<Transform>();
        public Transform[] Shocks = Array.Empty<Transform>();
        public Transform[] Rotors = Array.Empty<Transform>();
        public Transform DriverSeat;
        public Vector2 ArmPivot;
        public Vector2 ShockTop;
        public float Ground;
        /// <summary>土の付く量。車種ごとにレシピの dust で決める。</summary>
        public float Dust;
        public Color Paint = Color.white, Frame = Color.white, Accent = Color.white;

        private static readonly int PaintId = Shader.PropertyToID("_Paint"), FrameId = Shader.PropertyToID("_Frame"),
            AccentId = Shader.PropertyToID("_Accent"), BaseId = Shader.PropertyToID("_VehicleBase"),
            UpId = Shader.PropertyToID("_VehicleUp"), BrakeId = Shader.PropertyToID("_BrakeGlow"),
            DustColorId = Shader.PropertyToID("_DustColor"), DustId = Shader.PropertyToID("_Dust");
        private Material _material;

        /// <summary>置けた時は部品の組、素材が無い時と前の見た目を指定した時は null（呼ぶ側が基本図形で組む）。</summary>
        public static RegionVehicleRig Create(string id, Transform parent)
        {
            if (ForcePrimitives || Array.IndexOf(Environment.GetCommandLineArgs(), PrimitiveArgument) >= 0) return null;
            var prefab = Resources.Load<RegionVehicleRig>(Folder + id);
            if (!prefab) return null;
            RegionVehicleRig rig = Instantiate(prefab, parent, false);
            rig.name = id;
            return rig;
        }

        private void Awake()
        {
            // 色と埃の高さは1台ごと。1台の部品は同じ材質を共有する
            foreach (MeshRenderer part in GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!_material)
                {
                    _material = new Material(part.sharedMaterial) { hideFlags = HideFlags.DontSave };
                    _material.SetColor(PaintId, Paint);
                    _material.SetColor(FrameId, Frame);
                    _material.SetColor(AccentId, Accent);
                    _material.SetFloat(DustId, Dust);
                }
                part.sharedMaterial = _material;
            }
        }

        private void OnDestroy()
        {
            if (_material) Destroy(_material);
        }

        /// <summary>物理側の車軸（位置と操舵）と回転の節へ、見た目の車輪をつなぐ。並びは前左・前右・後左・後右。</summary>
        internal void AttachWheel(int index, Transform hub, Transform spin)
        {
            Hubs[index].SetParent(hub, false);
            Hubs[index].localPosition = Vector3.zero;
            Wheels[index].SetParent(spin, false);
            Wheels[index].localPosition = Vector3.zero;
        }

        internal void SetBrake(bool braking)
        {
            if (_material) _material.SetFloat(BrakeId, braking ? 2.6f : 0.15f);
        }

        /// <summary>埃の色を、足元の地面の色（表示色）にそろえる。</summary>
        internal void SetDustColor(Vector4 display)
        {
            if (_material) _material.SetVector(DustColorId, display);
        }

        private void LateUpdate()
        {
            for (int i = 0; i < Arms.Length; i++)
            {
                Vector3 hub = transform.InverseTransformPoint(Hubs[i].position);
                float side = Mathf.Sign(hub.x);
                var pivot = new Vector3(side * ArmPivot.x, ArmPivot.y, hub.z);
                Vector3 inner = hub - new Vector3(side * HubInset, 0f, 0f);
                Stretch(Arms[i], pivot, inner);
                Stretch(Shocks[i], new Vector3(side * ShockTop.x, ShockTop.y, hub.z), Vector3.Lerp(pivot, inner, 0.62f) + Vector3.up * 0.03f);
            }
            if (!_material) return;
            Vector3 foot = transform.TransformPoint(0f, Ground, 0f);
            _material.SetVector(BaseId, new Vector4(foot.x, foot.y, foot.z, 1f));
            _material.SetVector(UpId, transform.up);
        }

        private static void Stretch(Transform part, Vector3 from, Vector3 to)
        {
            Vector3 along = to - from;
            part.SetLocalPositionAndRotation(from, Quaternion.LookRotation(along, Vector3.up));
            part.localScale = new Vector3(1f, 1f, along.magnitude);
        }
    }
}
