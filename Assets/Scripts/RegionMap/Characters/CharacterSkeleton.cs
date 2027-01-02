using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap.Characters
{
    public struct CharacterBone
    {
        public string Name;
        public int Parent;
        public Vector3 Position;
        public Vector3 End;
        /// <summary>端へ近づくほど重みを分ける相手（末端は -1）</summary>
        public int Next;
    }

    /// <summary>全キャラクター共通の骨組み。基準は身長 1.6 m、腕は体の横から 35 度開いた姿勢。骨の向きは全て世界の軸にそろえる。</summary>
    public sealed class CharacterSkeleton
    {
        public const float BaseHeight = 1.6f;
        public const float ArmOpenDegrees = 35f;
        private const float HipHeight = 0.79f;

        public readonly List<CharacterBone> Bones = new List<CharacterBone>();
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>();
        /// <summary>基準寸法から実寸への倍率</summary>
        public readonly float Scale;
        public readonly CharacterBody Body;

        public CharacterSkeleton(CharacterBody body)
        {
            Body = body;
            float legs = Mathf.Clamp(body.legs, 0.8f, 1.25f);
            float rise = HipHeight * (legs - 1f);
            Scale = body.height / (BaseHeight + rise);
            Vector3 Up(float x, float y, float z) { return new Vector3(x, y + rise, z); }

            Add("Hips", null, Up(0, 0.80f, 0), Up(0, 0.93f, 0));
            Add("Spine", "Hips", Up(0, 0.93f, 0), Up(0, 1.07f, 0));
            Add("Chest", "Spine", Up(0, 1.07f, 0), Up(0, 1.30f, -0.012f));
            Add("Neck", "Chest", Up(0, 1.30f, -0.012f), Up(0, 1.37f, 0));
            Add("Head", "Neck", Up(0, 1.37f, 0), Up(0, 1.59f, 0));
            float shoulder = 0.128f * body.shoulders;
            float a = ArmOpenDegrees * Mathf.Deg2Rad;
            foreach (float s in new[] { -1f, 1f })
            {
                string side = s < 0 ? "L" : "R";
                var down = new Vector3(s * Mathf.Sin(a), -Mathf.Cos(a), 0);
                var p = Up(s * shoulder, 1.268f, -0.008f);
                var elbow = p + down * 0.225f;
                var wrist = elbow + down * 0.215f;
                Add("UpperArm" + side, "Chest", p, elbow);
                Add("LowerArm" + side, "UpperArm" + side, elbow, wrist);
                Add("Hand" + side, "LowerArm" + side, wrist, wrist + down * 0.15f);
                var hip = Up(s * 0.082f, HipHeight, 0);
                var knee = new Vector3(s * 0.088f, 0.43f * legs, 0.006f);
                var ankle = new Vector3(s * 0.092f, 0.085f, -0.012f);
                Add("UpperLeg" + side, "Hips", hip, knee);
                Add("LowerLeg" + side, "UpperLeg" + side, knee, ankle);
                Add("Foot" + side, "LowerLeg" + side, ankle, new Vector3(s * 0.102f, 0.03f, 0.105f));
                Add("Toe" + side, "Foot" + side, new Vector3(s * 0.102f, 0.03f, 0.105f), new Vector3(s * 0.106f, 0.025f, 0.165f));
            }
            Link("Hips", "Spine"); Link("Spine", "Chest"); Link("Chest", "Neck"); Link("Neck", "Head");
            foreach (string side in new[] { "L", "R" })
            {
                Link("UpperArm" + side, "LowerArm" + side); Link("LowerArm" + side, "Hand" + side);
                Link("UpperLeg" + side, "LowerLeg" + side); Link("LowerLeg" + side, "Foot" + side); Link("Foot" + side, "Toe" + side);
            }
        }

        private void Add(string name, string parent, Vector3 position, Vector3 end)
        {
            _index[name] = Bones.Count;
            Bones.Add(new CharacterBone { Name = name, Parent = parent == null ? -1 : _index[parent], Position = position, End = end, Next = -1 });
        }

        private void Link(string name, string next)
        {
            var bone = Bones[_index[name]];
            bone.Next = _index[next];
            Bones[_index[name]] = bone;
        }

        public int Index(string name)
        {
            if (!_index.TryGetValue(name, out int i)) throw new KeyNotFoundException("骨 " + name + " が無い");
            return i;
        }

        public int AddSway(string name, int parent, Vector3 position)
        {
            int i = Bones.Count;
            Bones.Add(new CharacterBone { Name = name, Parent = parent, Position = position, End = position, Next = -1 });
            return i;
        }

        /// <summary>骨ごとの太さの倍率。頭は頭の大きさ、手足は手足の太さ。</summary>
        public float Thickness(string bone)
        {
            if (bone == "Head") return Body.head;
            if (bone.StartsWith("Upper", System.StringComparison.Ordinal) || bone.StartsWith("Lower", System.StringComparison.Ordinal)) return Body.limbs;
            return 1f;
        }
    }
}
