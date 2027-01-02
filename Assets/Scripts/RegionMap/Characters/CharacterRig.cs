using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>組み上がった1体。歩行などの姿勢と、髪・布の揺れを毎コマ計算する。</summary>
    public sealed class CharacterRig : MonoBehaviour
    {
        private struct Joint
        {
            public Transform Bone;
            public Vector3 LocalEnd;     // 次の関節の、この骨から見た位置（基準の姿勢）
            public Quaternion Rest;
            public Vector3 Tail, Previous;
            public CharacterSway Settings;
        }

        private const float Carry = 0.93f;

        private struct Capsule { public Transform A, B; public float Radius; }

        public SkinnedMeshRenderer Renderer { get; private set; }
        public int TriangleCount { get { return Renderer.sharedMesh.triangles.Length / 3; } }
        /// <summary>腕の振りの大きさ（部品が決める）</summary>
        public float ArmSwing { get; internal set; } = 1f;
        public int SwayBoneCount { get { return _joints.Length; } }
        private readonly Dictionary<string, Transform> _bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private Joint[] _joints = Array.Empty<Joint>();
        private Capsule[] _capsules = Array.Empty<Capsule>();
        private UnityEngine.Object[] _owned = Array.Empty<UnityEngine.Object>();
        private Vector3 _hipsRest, _lastRoot;
        private float _phase, _time, _air, _crouch, _run, _move;
        private bool _settled;

        internal void Bind(CharacterSkeleton skeleton, Transform[] bones, List<CharacterChain> chains, SkinnedMeshRenderer renderer, UnityEngine.Object[] owned)
        {
            Renderer = renderer;
            _owned = owned;
            for (int i = 0; i < bones.Length; i++) _bones[skeleton.Bones[i].Name] = bones[i];
            _hipsRest = _bones["Hips"].localPosition;
            var joints = new List<Joint>();
            foreach (var chain in chains)
                for (int j = 0; j < chain.Bones.Length - 1; j++)
                {
                    var bone = bones[chain.Bones[j]];
                    var end = bones[chain.Bones[j + 1]].localPosition;
                    joints.Add(new Joint { Bone = bone, LocalEnd = end, Rest = bone.localRotation, Settings = chain.Settings });
                }
            _joints = joints.ToArray();
            Capsule Make(string a, string b, float radius) { return new Capsule { A = _bones[a], B = _bones[b], Radius = radius }; }
            _capsules = new[]
            {
                Make("Hips", "Spine", 0.100f), Make("Spine", "Chest", 0.095f), Make("Chest", "Neck", 0.095f),
                Make("UpperLegL", "LowerLegL", 0.072f), Make("UpperLegR", "LowerLegR", 0.072f),
                Make("LowerLegL", "FootL", 0.055f), Make("LowerLegR", "FootR", 0.055f),
                Make("UpperArmL", "LowerArmL", 0.050f), Make("UpperArmR", "LowerArmR", 0.050f),
                Make("LowerArmL", "HandL", 0.042f), Make("LowerArmR", "HandR", 0.042f)
            };
            Pose(0f, 0f, true, false);
            Settle();
        }

        private void OnDestroy()
        {
            foreach (var item in _owned) CharacterBuilder.Release(item);
        }

        public Transform Bone(string name) { return _bones[name]; }

        /// <summary>歩幅に合わせて周期を進める。速さは m/s。</summary>
        public void Advance(float dt, float speed, bool grounded, bool crouching)
        {
            if (dt <= 0f) return;
            Pose(dt, speed, grounded, crouching);
            Swing(dt);
        }

        /// <summary>場所を飛ばした後などに、揺れを今の姿勢へ合わせ直す。</summary>
        public void Settle()
        {
            for (int i = 0; i < _joints.Length; i++)
            {
                _joints[i].Bone.localRotation = _joints[i].Rest;
                _joints[i].Tail = _joints[i].Previous = _joints[i].Bone.TransformPoint(_joints[i].LocalEnd);
            }
            _lastRoot = transform.position;
            _settled = true;
        }

        private void Turn(string bone, float x, float y = 0f, float z = 0f) { _bones[bone].localRotation = Quaternion.Euler(x, y, z); }

        private void Pose(float dt, float speed, bool grounded, bool crouching)
        {
            _time += dt;
            float ease = 1f - Mathf.Exp(-dt * 10f);
            _move = Mathf.Lerp(_move, Mathf.InverseLerp(0.05f, 1.2f, speed), ease);
            _run = Mathf.Lerp(_run, Mathf.InverseLerp(2.0f, 6.5f, speed), ease);
            _crouch = Mathf.Lerp(_crouch, crouching ? 1f : 0f, ease);
            _air = Mathf.Lerp(_air, grounded ? 0f : 1f, 1f - Mathf.Exp(-dt * 12f));
            // 1 周期（左右 1 歩ずつ）で進む距離。歩きは 1.35 m、走りは速さに応じて伸びる
            float stride = Mathf.Lerp(1.35f, Mathf.Lerp(3.2f, 5.0f, Mathf.InverseLerp(7f, 14f, speed)), _run);
            if (grounded) _phase = Mathf.Repeat(_phase + speed * dt / stride, 1f);
            float breath = Mathf.Sin(_time * 1.7f);
            float still = 1f - _move;

            foreach (int s in new[] { -1, 1 })
            {
                string side = s < 0 ? "L" : "R";
                float p = _phase * 2f * Mathf.PI + (s < 0 ? 0f : Mathf.PI);
                // 前へ振る（負が前）。膝は、足が後ろから前へ戻る間に大きく曲がる
                float swing = Mathf.Sin(p), lift = Mathf.Max(0f, Mathf.Cos(p - 0.35f));
                float hip = _move * Mathf.Lerp(-swing * 25f - 3f, -swing * 44f - 12f, _run);
                float knee = _move * Mathf.Lerp(6f + 52f * lift * lift, 18f + 88f * lift * lift, _run) + 2f * still;
                float airHip = s < 0 ? -42f : -8f, airKnee = s < 0 ? 62f : 34f;
                hip = Mathf.Lerp(hip, airHip, _air) - 52f * _crouch * (1f - 0.35f * _move);
                knee = Mathf.Lerp(knee, airKnee, _air) + 88f * _crouch * (1f - 0.35f * _move);
                float toe = _move * Mathf.Max(0f, -swing) * Mathf.Lerp(20f, 34f, _run) * (1f - _air);
                Turn("UpperLeg" + side, hip, 0f, s * -0.6f);
                Turn("LowerLeg" + side, knee);
                Turn("Foot" + side, -(hip + knee) * Mathf.Lerp(0.85f, 0.45f, _run * _move) + toe + 18f * _air);
                Turn("Toe" + side, -0.7f * toe);

                // 腕は脚と逆。歩きでは下げ、走りでは肘を曲げる
                float arm = _move * swing * Mathf.Lerp(20f, 40f, _run) * ArmSwing;
                float close = Mathf.Lerp(CharacterSkeleton.ArmOpenDegrees - 14f, CharacterSkeleton.ArmOpenDegrees - 17f, _run) - 26f * _air + 0.6f * breath * still;
                _bones["UpperArm" + side].localRotation = Quaternion.Euler(arm - 4f * _move, 0f, 0f) * Quaternion.Euler(0f, 0f, -s * close);
                float elbow = 8f + _move * Mathf.Lerp(10f + 8f * Mathf.Max(0f, -swing), 72f + 14f * -swing, _run) * ArmSwing + 20f * _air;
                // 肘は体の前へ曲げる。上腕の向きに直角な横軸で回す
                var axis = Quaternion.Euler(0f, 0f, s * CharacterSkeleton.ArmOpenDegrees) * Vector3.right;
                _bones["LowerArm" + side].localRotation = Quaternion.AngleAxis(-elbow, axis);
                Turn("Hand" + side, 0f, 0f, 0f);
            }

            float step = Mathf.Cos(_phase * 4f * Mathf.PI);
            float bob = _move * Mathf.Lerp(0.012f, 0.042f, _run) * -step - _move * Mathf.Lerp(0.012f, 0.03f, _run);
            var hips = _bones["Hips"];
            hips.localPosition = _hipsRest + new Vector3(0f, bob * (1f - _air) - 0.20f * _crouch * (1f - 0.3f * _move), 0f);
            float sway = Mathf.Sin(_phase * 2f * Mathf.PI) * _move;
            float lean = _move * Mathf.Lerp(2.5f, 11f, _run) + 14f * _crouch;
            Turn("Hips", 0.35f * lean, -5f * sway * (1f + _run), 1.6f * sway);
            Turn("Spine", 0.40f * lean, 4f * sway * (1f + _run), -1.4f * sway);
            Turn("Chest", 0.25f * lean + 0.7f * breath * still, 5f * sway * (1f + _run), -0.6f * sway);
            Turn("Neck", -0.45f * lean, -2f * sway, 0f);
            Turn("Head", -0.45f * lean + 0.5f * breath * still, -2f * sway * (1f + _run), 0f);
        }

        private void Swing(float dt)
        {
            if (_joints.Length == 0) return;
            var jump = transform.position - _lastRoot;
            if (!_settled) { Settle(); return; }
            // 原点の移動や瞬間移動は、揺れとして数えない
            // 普段の移動も大半は一緒に運ぶ。全部を遅れにすると、走る速さだけで布が真横まで流れる
            var carried = jump.sqrMagnitude > 4f ? jump : jump * Carry;
            for (int i = 0; i < _joints.Length; i++) { _joints[i].Tail += carried; _joints[i].Previous += carried; }
            _lastRoot = transform.position;
            float scale = transform.lossyScale.y;
            // コマ数が違っても同じ揺れにするため、1/60 秒の倍数で進める
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt * 60f), 1, 3);
            float h = Mathf.Min(dt / steps, 1f / 30f);
            float rate = h * 60f;
            for (int step = 0; step < steps; step++)
                for (int i = 0; i < _joints.Length; i++)
                {
                    var joint = _joints[i];
                    var bone = joint.Bone;
                    bone.localRotation = joint.Rest;
                    var origin = bone.position;
                    var rest = bone.TransformPoint(joint.LocalEnd);
                    float length = Vector3.Distance(origin, rest);
                    if (length < 1e-5f) continue;
                    var velocity = (joint.Tail - joint.Previous) * Mathf.Pow(1f - joint.Settings.drag, rate);
                    var next = joint.Tail + velocity + (rest - joint.Tail) * Mathf.Clamp01(joint.Settings.stiffness * rate)
                        + Vector3.down * (joint.Settings.gravity * h * h * 9.8f * scale);
                    next = Limit(origin, rest, next, length);
                    foreach (var capsule in _capsules)
                    {
                        Vector3 a = capsule.A.position, b = capsule.B.position, d = b - a;
                        float t = Mathf.Clamp01(Vector3.Dot(next - a, d) / Mathf.Max(1e-8f, d.sqrMagnitude));
                        var away = next - (a + d * t);
                        float need = (capsule.Radius + joint.Settings.radius) * scale;
                        if (away.sqrMagnitude < need * need && away.sqrMagnitude > 1e-10f) next = a + d * t + away.normalized * need;
                    }
                    next = origin + (next - origin).normalized * length;
                    joint.Previous = joint.Tail;
                    joint.Tail = next;
                    bone.rotation = Quaternion.FromToRotation(rest - origin, next - origin) * bone.rotation;
                    _joints[i] = joint;
                }
        }

        private static Vector3 Limit(Vector3 origin, Vector3 rest, Vector3 next, float length)
        {
            var from = (rest - origin).normalized;
            var to = (next - origin).normalized;
            return origin + Vector3.RotateTowards(from, to, 65f * Mathf.Deg2Rad, 0f) * length;
        }
    }
}
