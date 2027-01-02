using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>骨の番号と重みの小さな集まり。</summary>
    internal sealed class CharacterWeights
    {
        public readonly List<(int bone, float weight)> Items = new List<(int, float)>(6);

        public void Add(int bone, float weight)
        {
            if (weight <= 1e-4f) return;
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].bone == bone) { Items[i] = (bone, Items[i].weight + weight); return; }
            Items.Add((bone, weight));
        }

        public void Add(CharacterWeights other, float weight)
        {
            foreach (var item in other.Items) Add(item.bone, item.weight * weight);
        }

        public int Dominant()
        {
            int best = 0;
            for (int i = 1; i < Items.Count; i++) if (Items[i].weight > Items[best].weight) best = i;
            return Items[best].bone;
        }

        public BoneWeight ToBoneWeight()
        {
            Items.Sort((p, q) => q.weight.CompareTo(p.weight));
            float sum = 0f;
            for (int i = 0; i < Items.Count && i < 4; i++) sum += Items[i].weight;
            var w = new BoneWeight();
            if (Items.Count > 0) { w.boneIndex0 = Items[0].bone; w.weight0 = Items[0].weight / sum; }
            if (Items.Count > 1) { w.boneIndex1 = Items[1].bone; w.weight1 = Items[1].weight / sum; }
            if (Items.Count > 2) { w.boneIndex2 = Items[2].bone; w.weight2 = Items[2].weight / sum; }
            if (Items.Count > 3) { w.boneIndex3 = Items[3].bone; w.weight3 = Items[3].weight / sum; }
            return w;
        }
    }

    internal sealed class CharacterChain
    {
        public int[] Bones;
        public CharacterSway Settings;
    }

    /// <summary>断面の連なり1つを、角度 a（度）と長さの割合 v で引ける面にしたもの。</summary>
    internal sealed class CharacterSurface
    {
        private struct Sample
        {
            public Vector3 C, U, F;
            public float Rx, Zf, Zb, N, Length, SideWeight;
            public int SideL, SideR;
            public CharacterWeights Weights;
        }

        public readonly CharacterShape Shape;
        public readonly bool Mirrored;
        public readonly float ArcFrom, ArcTo;
        public readonly bool Closed;
        public float Length { get; private set; }
        public float Girth { get; private set; }
        /// <summary>付け先。あれば重みは付け先の 1 点と同じ（結び目や金具）</summary>
        public CharacterSurface Host;
        private readonly Sample[] _samples;
        private int[][] _sway;
        private readonly CharacterHem[] _hem, _start;
        private readonly bool _hemMirror, _startMirror;

        public CharacterSurface(CharacterShape shape, CharacterSkeleton skeleton, CharacterPartUse use, Vector3 pivot, bool mirrored)
        {
            if (shape.rings.Length < 2) throw new FormatException("形 " + shape.id + " の断面が 2 つより少ない");
            Shape = shape;
            Mirrored = mirrored;
            Closed = shape.arc == null || shape.arc.Length < 2;
            ArcFrom = Closed ? -180f : shape.arc[0];
            ArcTo = Closed ? 180f : shape.arc[1];
            _hem = Sorted(shape.hem, out _hemMirror);
            _start = Sorted(shape.start, out _startMirror);
            _samples = Resample(shape, skeleton, use, pivot);
            Heights(_hem, skeleton);
            Heights(_start, skeleton);
        }

        private static CharacterHem[] Sorted(CharacterHem[] table, out bool mirror)
        {
            mirror = true;
            if (table == null || table.Length == 0) return null;
            var copy = Array.ConvertAll(table, row => new CharacterHem { a = row.a, v = row.v, h = row.h });
            Array.Sort(copy, (p, q) => p.a.CompareTo(q.a));
            mirror = copy[0].a >= 0f;
            return copy;
        }

        /// <summary>高さで書いた裾を、長さの割合に直す。</summary>
        private void Heights(CharacterHem[] table, CharacterSkeleton skeleton)
        {
            if (table == null) return;
            var head = skeleton.Bones[skeleton.Index("Head")].Position;
            float rise = head.y - 1.37f;
            bool onHead = Shape.rings[0].b == "Head";
            foreach (var row in table)
            {
                if (row.h == null) continue;
                float y = onHead ? head.y + (row.h.Value - 1.37f) * skeleton.Body.head : row.h.Value + rise;
                float best = float.MaxValue;
                for (int i = 0; i <= 200; i++)
                {
                    float gap = Mathf.Abs(At(i / 200f).C.y - y);
                    if (gap < best) { best = gap; row.v = i / 200f; }
                }
            }
        }

        private static float Lookup(CharacterHem[] table, bool mirror, float a, float otherwise)
        {
            if (table == null) return otherwise;
            if (mirror) a = Mathf.Abs(a);
            if (a <= table[0].a) return table[0].v;
            for (int i = 1; i < table.Length; i++)
            {
                if (a > table[i].a) continue;
                float t = Mathf.InverseLerp(table[i - 1].a, table[i].a, a);
                return Mathf.Lerp(table[i - 1].v, table[i].v, t * t * (3f - 2f * t));
            }
            return table[table.Length - 1].v;
        }

        public float StartAt(float a) { return Lookup(_start, _startMirror, a, 0f); }

        public float HemAt(float a)
        {
            float v = Lookup(_hem, _hemMirror, a, 1f);
            var zig = Shape.zig;
            if (zig != null && InArc(zig.arc, a))
            {
                float p = Mathf.Repeat((a + zig.phase) * zig.n / 360f, 1f);
                v -= zig.depth * Mathf.Abs(2f * p - 1f);
            }
            return v;
        }

        private static bool InArc(float[] arc, float a) { return arc == null || arc.Length < 2 || (a >= arc[0] && a <= arc[1]); }

        private Vector3 Flip(Vector3 p) { return Mirrored ? new Vector3(-p.x, p.y, p.z) : p; }

        private string Side(string bone)
        {
            return Mirrored && bone.EndsWith("R", StringComparison.Ordinal) ? bone.Substring(0, bone.Length - 1) + "L" : bone;
        }

        private static bool IsLimb(string bone)
        {
            return bone.EndsWith("R", StringComparison.Ordinal) || bone.EndsWith("L", StringComparison.Ordinal);
        }

        private Sample[] Resample(CharacterShape shape, CharacterSkeleton skeleton, CharacterPartUse use, Vector3 pivot)
        {
            int count = shape.rings.Length;
            var knots = new Sample[count];
            for (int i = 0; i < count; i++)
            {
                var ring = shape.rings[i];
                // 形は右側で組み立て、最後に反転する。骨の位置も右のものを使う。
                var bone = skeleton.Bones[skeleton.Index(ring.b)];
                float k = skeleton.Thickness(ring.b);
                float head = ring.b == "Head" ? k : 1f;
                var offset = new Vector3(ring.x, ring.y, ring.z) * head;
                float radius = k * (use != null ? use.width : 1f);
                float zf = ring.zf > 0f ? ring.zf : ring.rx;
                var c = bone.Position + (bone.End - bone.Position) * ring.t * head + offset;
                if (use != null)
                {
                    if (IsLimb(ring.b)) { if (i > 0) c = knots[0].C + (c - knots[0].C) * use.length; }
                    else c.y = pivot.y + (c.y - pivot.y) * use.length;
                }
                knots[i] = new Sample
                {
                    C = c, Rx = ring.rx * radius, Zf = zf * radius, Zb = (ring.zb > 0f ? ring.zb : zf) * radius, N = Mathf.Max(1f, ring.n),
                    SideWeight = ring.sw, SideL = -1, SideR = -1, Weights = WeightsOf(ring, skeleton, shape.rigid, ring.t + Along(bone, offset))
                };
                if (!string.IsNullOrEmpty(ring.side))
                {
                    knots[i].SideR = skeleton.Index(ring.side + "R");
                    knots[i].SideL = skeleton.Index(ring.side + "L");
                }
            }
            // 横の骨を書いていない断面は、書いてある隣の骨を引き継ぐ（重み 0 からつながる）
            for (int i = 1; i < count; i++) if (knots[i].SideR < 0) { knots[i].SideR = knots[i - 1].SideR; knots[i].SideL = knots[i - 1].SideL; }
            for (int i = count - 2; i >= 0; i--) if (knots[i].SideR < 0) { knots[i].SideR = knots[i + 1].SideR; knots[i].SideL = knots[i + 1].SideL; }

            int sub = Mathf.Max(1, shape.sub);
            var samples = new Sample[(count - 1) * sub + 1];
            for (int s = 0; s < samples.Length; s++)
            {
                int i = Mathf.Min(s / sub, count - 2);
                float t = (s - i * sub) / (float)sub;
                Sample p0 = knots[Mathf.Max(0, i - 1)], p1 = knots[i], p2 = knots[i + 1], p3 = knots[Mathf.Min(count - 1, i + 2)];
                var weights = new CharacterWeights();
                weights.Add(p1.Weights, 1f - t);
                weights.Add(p2.Weights, t);
                samples[s] = new Sample
                {
                    C = new Vector3(Cubic(p0.C.x, p1.C.x, p2.C.x, p3.C.x, t), Cubic(p0.C.y, p1.C.y, p2.C.y, p3.C.y, t), Cubic(p0.C.z, p1.C.z, p2.C.z, p3.C.z, t)),
                    Rx = Mathf.Max(1e-4f, Cubic(p0.Rx, p1.Rx, p2.Rx, p3.Rx, t)),
                    Zf = Mathf.Max(1e-4f, Cubic(p0.Zf, p1.Zf, p2.Zf, p3.Zf, t)),
                    Zb = Mathf.Max(1e-4f, Cubic(p0.Zb, p1.Zb, p2.Zb, p3.Zb, t)),
                    N = Mathf.Lerp(p1.N, p2.N, t), SideWeight = Mathf.Lerp(p1.SideWeight, p2.SideWeight, t),
                    SideL = p1.SideL >= 0 ? p1.SideL : p2.SideL, SideR = p1.SideR >= 0 ? p1.SideR : p2.SideR, Weights = weights
                };
            }

            var reference = shape.face == "up" ? Vector3.up : shape.face == "side" ? Vector3.right : Vector3.forward;
            float length = 0f, girth = 0f;
            for (int s = 0; s < samples.Length; s++)
            {
                float t = s / (float)(samples.Length - 1) * (count - 1);
                int i = Mathf.Min((int)t, count - 2);
                float pitch = Mathf.Lerp(shape.rings[i].pitch, shape.rings[i + 1].pitch, t - i);
                if (shape.flat)
                {
                    var tilt = Quaternion.Euler(pitch, 0f, 0f);
                    samples[s].U = Vector3.right;
                    samples[s].F = tilt * Vector3.forward;
                }
                else
                {
                    var tangent = (samples[Mathf.Min(samples.Length - 1, s + 1)].C - samples[Mathf.Max(0, s - 1)].C).normalized;
                    if (tangent.sqrMagnitude < 0.5f) tangent = Vector3.down;
                    var f = reference - tangent * Vector3.Dot(tangent, reference);
                    if (f.sqrMagnitude < 1e-4f) f = Vector3.up - tangent * tangent.y;
                    samples[s].F = f.normalized;
                    samples[s].U = Vector3.Cross(samples[s].F, tangent).normalized;
                }
                if (s > 0)
                {
                    // 面に沿った長さ。中心の移動と半径の変化の両方を数える（つばのように横へ広がる形でも絵が伸びない）
                    float dr = 0.5f * (samples[s].Rx + samples[s].Zf - samples[s - 1].Rx - samples[s - 1].Zf);
                    length += Mathf.Sqrt((samples[s].C - samples[s - 1].C).sqrMagnitude + dr * dr);
                }
                samples[s].Length = length;
                girth = Mathf.Max(girth, Mathf.PI * (samples[s].Rx + 0.5f * (samples[s].Zf + samples[s].Zb)));
            }
            Length = Mathf.Max(1e-4f, length);
            Girth = girth;
            return samples;
        }

        private static float Cubic(float a, float b, float c, float d, float t)
        {
            // 行き過ぎを抑えた Catmull-Rom（傾きを隣の差の 1.5 倍までにする）
            float slope = c - b;
            float m1 = Limit(0.5f * (c - a), slope, b - a), m2 = Limit(0.5f * (d - b), slope, d - c);
            float t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * b + (t3 - 2f * t2 + t) * m1 + (3f * t2 - 2f * t3) * c + (t3 - t2) * m2;
        }

        private static float Limit(float m, float s, float other)
        {
            if (s * other <= 0f) return 0f;
            float most = 2.5f * Mathf.Min(Mathf.Abs(s), Mathf.Abs(other));
            return Mathf.Clamp(m, -most, most);
        }

        private static float Along(CharacterBone bone, Vector3 offset)
        {
            var axis = bone.End - bone.Position;
            return Vector3.Dot(offset, axis) / Mathf.Max(1e-6f, axis.sqrMagnitude);
        }

        private CharacterWeights WeightsOf(CharacterRing ring, CharacterSkeleton skeleton, bool rigid, float t)
        {
            var result = new CharacterWeights();
            int main = skeleton.Index(Side(ring.b));
            if (!string.IsNullOrEmpty(ring.b2))
            {
                result.Add(main, 1f - ring.w);
                result.Add(skeleton.Index(Side(ring.b2)), ring.w);
                return result;
            }
            var bone = skeleton.Bones[main];
            float near = 0f, far = 0f;
            if (!rigid && ring.b != "Head")
            {
                if (bone.Next >= 0) far = Mathf.Clamp01((t - 0.8f) / 0.4f);
                if (bone.Parent >= 0) near = Mathf.Clamp01((0.2f - t) / 0.4f);
            }
            result.Add(main, 1f - near - far);
            if (far > 0f) result.Add(bone.Next, far);
            if (near > 0f) result.Add(bone.Parent, near);
            return result;
        }

        private Sample At(float v)
        {
            // v は面に沿った長さの割合
            float target = Mathf.Clamp01(v) * Length;
            int lo = 0, hi = _samples.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (_samples[mid].Length <= target) lo = mid; else hi = mid;
            }
            Sample p = _samples[lo], q = _samples[hi];
            float t = q.Length > p.Length ? (target - p.Length) / (q.Length - p.Length) : 0f;
            return new Sample
            {
                C = Vector3.Lerp(p.C, q.C, t), U = Vector3.Slerp(p.U, q.U, t), F = Vector3.Slerp(p.F, q.F, t),
                Rx = Mathf.Lerp(p.Rx, q.Rx, t), Zf = Mathf.Lerp(p.Zf, q.Zf, t), Zb = Mathf.Lerp(p.Zb, q.Zb, t), N = Mathf.Lerp(p.N, q.N, t),
                SideWeight = Mathf.Lerp(p.SideWeight, q.SideWeight, t), SideL = p.SideL, SideR = p.SideR,
                Weights = t < 0.5f ? p.Weights : q.Weights, Length = target
            };
        }

        public Vector3 Point(float a, float v)
        {
            var s = At(v);
            float r = a * Mathf.Deg2Rad;
            float sin = Mathf.Sin(r), cos = Mathf.Cos(r);
            float e = 2f / s.N;
            float x = Mathf.Sign(sin) * Mathf.Pow(Mathf.Abs(sin), e) * s.Rx;
            float z = Mathf.Sign(cos) * Mathf.Pow(Mathf.Abs(cos), e) * (cos >= 0f ? s.Zf : s.Zb);
            var outward = s.U * x + s.F * z;
            float push = 0f;
            var fold = Shape.fold;
            if (fold != null && InArc(fold.arc, a))
                push += fold.depth * Mathf.Sin(fold.n * r + fold.phase + fold.shear * v) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fold.from, 1f, v));
            var groove = Shape.groove;
            if (groove != null && InArc(groove.arc, a))
                push += groove.depth * (Mathf.Abs(Mathf.Sin(0.5f * groove.n * r + groove.phase + groove.shear * v)) - 0.6f)
                    * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(groove.from, groove.from + 0.3f, v));
            if (Shape.bumps != null)
                foreach (var bump in Shape.bumps)
                {
                    float da = Mathf.DeltaAngle(a, bump.a) / bump.da, dv = (v - bump.v) / bump.dv;
                    push += bump.h * Mathf.Exp(-da * da - dv * dv);
                }
            if (push != 0f && outward.sqrMagnitude > 1e-10f) outward += outward.normalized * push;
            return Flip(s.C + outward);
        }

        public Vector3 Center(float v) { return Flip(At(v).C); }
        public Vector3 Frame(float v, float x, float z) { var s = At(v); return Flip(s.C + s.U * x + s.F * z); }
        public float Radius(float v) { return At(v).Rx; }

        public CharacterWeights WeightsAt(float a, float v)
        {
            if (Host != null) return Host.WeightsAt(0f, Shape.hostAt);
            var result = BaseWeights(a, v);
            if (_sway == null) return result;
            var at = Shape.sway.at;
            float from = StartAt(a), to = HemAt(a);
            float q = Mathf.InverseLerp(from, to, v);
            float amount = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(at[0] - 0.08f, at[0] + 0.12f, q));
            if (amount <= 0f) return result;
            var mixed = new CharacterWeights();
            mixed.Add(result, 1f - amount);
            float k = ChainPosition(a);
            int left = Mathf.FloorToInt(k);
            float across = k - left;
            AddJoints(mixed, Wrap(left), q, amount * (1f - across));
            AddJoints(mixed, Wrap(left + 1), q, amount * across);
            return mixed;
        }

        private float ChainPosition(float a)
        {
            int n = _sway.Length;
            if (n == 1) return 0f;
            float u = (a - ArcFrom) / (ArcTo - ArcFrom);
            return Closed ? u * n : Mathf.Clamp(u * n - 0.5f, 0f, n - 1f);
        }

        private int Wrap(int i) { int n = _sway.Length; return Closed ? (i % n + n) % n : Mathf.Clamp(i, 0, n - 1); }

        private void AddJoints(CharacterWeights weights, int chain, float q, float amount)
        {
            if (amount <= 0f) return;
            var at = Shape.sway.at;
            int i = 0;
            while (i < at.Length - 2 && q > at[i + 1]) i++;
            // 関節の手前と先で隣の骨へなめらかに移す
            float t = Mathf.InverseLerp(at[i], at[i + 1], q);
            float next = i < at.Length - 2 ? Mathf.Clamp01((t - 0.6f) / 0.8f) : 0f;
            float back = i > 0 ? Mathf.Clamp01((0.4f - t) / 0.8f) : 0f;
            weights.Add(_sway[chain][i], amount * (1f - next - back));
            if (next > 0f) weights.Add(_sway[chain][i + 1], amount * next);
            if (back > 0f) weights.Add(_sway[chain][i - 1], amount * back);
        }

        /// <summary>左右の手足へ寄せる重みと、その骨（無ければ -1）。</summary>
        private static float SideOf(Sample s, float a, out int bone)
        {
            float side = 0f;
            bone = -1;
            if (s.SideR >= 0 && s.SideWeight > 0f)
            {
                float sin = Mathf.Sin(a * Mathf.Deg2Rad);
                side = s.SideWeight * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.85f, Mathf.Abs(sin)));
                bone = sin >= 0f ? s.SideR : s.SideL;
            }
            return side;
        }

        /// <summary>揺れる骨の付け根。体の重みは背骨の隣どうしに分かれるので、手足とは合計で比べる。</summary>
        private int AnchorAt(float a, float v)
        {
            var s = At(v);
            return SideOf(s, a, out int bone) > 0.5f ? bone : s.Weights.Dominant();
        }

        private CharacterWeights BaseWeights(float a, float v)
        {
            var s = At(v);
            var result = new CharacterWeights();
            float side = SideOf(s, a, out int bone);
            result.Add(s.Weights, 1f - side);
            if (bone >= 0) result.Add(bone, side);
            return result;
        }

        /// <summary>揺れる骨を面の上に置く。先頭の関節の親は、その場所で一番強い骨。</summary>
        public void AddSway(CharacterSkeleton skeleton, string prefix, List<CharacterChain> chains)
        {
            var sway = Shape.sway;
            if (sway == null) return;
            if (sway.at.Length < 2) throw new FormatException("形 " + Shape.id + " の sway.at は 2 つ以上");
            int n = Mathf.Max(1, sway.count);
            var made = new int[n][];
            for (int c = 0; c < n; c++)
            {
                float a = n == 1 ? 0.5f * (ArcFrom + ArcTo) : Mathf.Lerp(ArcFrom, ArcTo, Closed ? c / (float)n : (c + 0.5f) / n);
                float from = StartAt(a), to = HemAt(a);
                made[c] = new int[sway.at.Length];
                for (int j = 0; j < sway.at.Length; j++)
                {
                    float v = Mathf.Lerp(from, to, sway.at[j]);
                    var p = n == 1 && Closed ? Center(v) : Point(a, v);
                    int parent = j == 0 ? AnchorAt(a, v) : made[c][j - 1];
                    made[c][j] = skeleton.AddSway(prefix + (Mirrored ? ".L" : "") + "." + c + "." + j, parent, p);
                }
                chains.Add(new CharacterChain { Bones = made[c], Settings = sway });
            }
            _sway = made;
        }

        // ---- 絵の座標 ----

        public float ToU(float a)
        {
            float focus = Shape.focus;
            if (focus <= 0f || !Closed) return (a - ArcFrom) / (ArcTo - ArcFrom);
            float rest = 0.5f * (1f - focus);
            if (a < -65f) return Mathf.InverseLerp(-180f, -65f, a) * rest;
            if (a > 65f) return 1f - rest + Mathf.InverseLerp(65f, 180f, a) * rest;
            return rest + (a + 65f) / 130f * focus;
        }

        public float ToAngle(float u)
        {
            float focus = Shape.focus;
            if (focus <= 0f || !Closed) return Mathf.LerpUnclamped(ArcFrom, ArcTo, u);
            float rest = 0.5f * (1f - focus);
            if (u < rest) return Mathf.Lerp(-180f, -65f, u / rest);
            if (u > 1f - rest) return Mathf.Lerp(65f, 180f, (u - 1f + rest) / rest);
            return -65f + (u - rest) / focus * 130f;
        }
    }
}
