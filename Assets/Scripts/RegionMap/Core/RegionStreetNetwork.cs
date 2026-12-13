using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 街路（<see cref="RegionDevelopment.Streets"/>）を交差点の節点と節点の間の区間に分けた網（R1、DS-011 6.2節）。
    /// 交差点の隅は縁石の線どうしに接する円弧（隅切り）で丸め、区間の車道は隅切りの接点より外から始める。
    /// 座標は地域北西端からの東・南の m（地図・チャンクと同じ）。UnityEngine 非依存。
    /// 寸法は豪州の地方都市の街路（縁石と側溝・歩道 3 m）。歩道の外の端は 2D の地図の歩道の帯（車道 + 6 m）に揃える。
    /// </summary>
    public sealed class RegionStreetNetwork
    {
        /// <summary>縁石の線から外の歩道の端まで（縁石の天端を含む）。</summary>
        public const float FootpathWidth = 3f;
        /// <summary>縁石の高さ（側溝の底から天端）。</summary>
        public const float KerbHeight = 0.15f;
        /// <summary>車道の端の側溝（コンクリート）の幅。車道の幅に含む。</summary>
        public const float GutterWidth = 0.45f;
        /// <summary>車道の横断勾配（中央から縁へ下がる）。</summary>
        public const float CrossFall = 0.02f;
        /// <summary>歩道の外の端から地形を道路の高さに保つ幅と、自然の地形へ戻す幅。</summary>
        public const float FlatBeyondFootpath = 2.5f;
        public const float BlendBeyondFlat = 6f;

        private const float SnapTolerance = 0.5f;
        private const float BucketMeters = 128f;

        internal sealed class Node
        {
            public float X, Y;
            public readonly List<Arm> Arms = new List<Arm>();
            /// <summary>交差点の車道の多角形（中心から扇に張る。null は板を作らない節点：直進・行き止まり）。</summary>
            public float[] Plate;
            /// <summary>板の扇の中心。</summary>
            public float OriginX, OriginY;
            /// <summary>隅（腕 i の左と腕 i+1 の右の間）の縁石の線。車道を左に見る向き。</summary>
            public readonly List<float[]> Corners = new List<float[]>();
            public float MaxHalf;
            public float MinX, MinY, MaxX, MaxY;
        }

        internal sealed class Arm
        {
            public Span Span;
            public bool AtStart;
            public float Dx, Dy;
            public float Half;
            public float Angle;
            /// <summary>車道の区間が始まる、節点からの距離。</summary>
            public float Cut;
            /// <summary>左（角度の大きい次の腕の側）・右の縁石が直線になる所の、節点からの距離。</summary>
            public float TanLeft, TanRight;
            /// <summary>交差点へ入る車が止まる腕（譲れの線）。</summary>
            public bool GiveWay;
            /// <summary>横断歩道を描く腕。</summary>
            public bool Crossing;
        }

        internal sealed class Span
        {
            public Node A, B;
            public int Index;
            public float Width, Half, Length;
            public float Ux, Uy;
            public Arm ArmA, ArmB;
            public float MinX, MinY, MaxX, MaxY;

            public float CutA => ArmA.Cut;
            public float CutB => ArmB.Cut;
        }

        internal readonly List<Node> Nodes = new List<Node>();
        internal readonly List<Span> Spans = new List<Span>();
        private readonly Dictionary<long, List<Span>> _spanBuckets = new Dictionary<long, List<Span>>();
        private readonly Dictionary<long, List<Node>> _nodeBuckets = new Dictionary<long, List<Node>>();

        public int NodeCount => Nodes.Count;
        public int SpanCount => Spans.Count;
        /// <summary>交差点の板を持つ節点の数（3 本以上の腕、または曲がり角）。</summary>
        public int JunctionCount { get; private set; }

        private static readonly ConditionalWeakTable<RegionDevelopment, RegionStreetNetwork> Cache =
            new ConditionalWeakTable<RegionDevelopment, RegionStreetNetwork>();

        /// <summary>配置ごとに 1 回だけ作る（チャンクのワーカーから同時に呼ばれてもよい）。</summary>
        public static RegionStreetNetwork For(RegionDevelopment plan)
        {
            if (plan == null) return null;
            return Cache.GetValue(plan, p => Build(p.Streets));
        }

        public static RegionStreetNetwork Build(IReadOnlyList<(RegionPosition Start, RegionPosition End, float Width)> streets)
        {
            var network = new RegionStreetNetwork();
            if (streets != null) network.Construct(streets);
            return network;
        }

        // ---- 網の組み立て ----

        private void Construct(IReadOnlyList<(RegionPosition Start, RegionPosition End, float Width)> streets)
        {
            int count = streets.Count;
            var splits = new List<float>[count];
            var bucket = new Dictionary<long, List<int>>();
            for (int i = 0; i < count; i++)
            {
                var s = streets[i];
                splits[i] = new List<float> { 0f, s.Start.DistanceTo(s.End) };
                ForBuckets(Math.Min(s.Start.X, s.End.X) - 1f, Math.Min(s.Start.Y, s.End.Y) - 1f,
                    Math.Max(s.Start.X, s.End.X) + 1f, Math.Max(s.Start.Y, s.End.Y) + 1f, key => Add(bucket, key, i));
            }

            // 交わる所・端が他の線の上に乗る所で切る
            var tested = new HashSet<long>();
            foreach (List<int> list in bucket.Values)
            for (int p = 0; p < list.Count; p++)
            for (int q = p + 1; q < list.Count; q++)
            {
                int i = Math.Min(list[p], list[q]), j = Math.Max(list[p], list[q]);
                if (!tested.Add(((long)i << 32) | (uint)j)) continue;
                if (Intersect(streets[i].Start, streets[i].End, streets[j].Start, streets[j].End, out float ti, out float tj))
                {
                    splits[i].Add(ti);
                    splits[j].Add(tj);
                }
            }

            var snap = new Dictionary<long, List<Node>>();
            for (int i = 0; i < count; i++)
            {
                var s = streets[i];
                float length = s.Start.DistanceTo(s.End);
                if (length < 1f || s.Width <= 0f) continue;
                float ux = (s.End.X - s.Start.X) / length, uy = (s.End.Y - s.Start.Y) / length;
                List<float> t = splits[i];
                t.Sort();
                Node previous = null;
                float previousT = 0f;
                for (int k = 0; k < t.Count; k++)
                {
                    float at = Math.Max(0f, Math.Min(length, t[k]));
                    if (previous != null && at - previousT < SnapTolerance) continue;
                    Node node = NodeAt(snap, s.Start.X + ux * at, s.Start.Y + uy * at);
                    if (previous != null && previous != node) AddSpan(previous, node, s.Width);
                    previous = node;
                    previousT = at;
                }
            }

            foreach (Node node in Nodes) Shape(node);
            foreach (Node node in Nodes) Mark(node);
            foreach (Span span in Spans) IndexSpan(span);
            foreach (Node node in Nodes)
            {
                if (node.Plate != null) JunctionCount++;
                Add(_nodeBuckets, BucketKey(node.X, node.Y), node);
            }
        }

        private Node NodeAt(Dictionary<long, List<Node>> snap, float x, float y)
        {
            int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!snap.TryGetValue(Key(cx + dx, cy + dy), out List<Node> list)) continue;
                foreach (Node n in list)
                    if (Math.Abs(n.X - x) < SnapTolerance && Math.Abs(n.Y - y) < SnapTolerance) return n;
            }
            var node = new Node { X = x, Y = y };
            Nodes.Add(node);
            Add(snap, Key(cx, cy), node);
            return node;
        }

        private void AddSpan(Node a, Node b, float width)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < SnapTolerance) return;
            // 同じ 2 点を結ぶ区間は 1 本（重なった線）
            foreach (Arm arm in a.Arms)
                if ((arm.Span.A == b || arm.Span.B == b)) return;
            var span = new Span { A = a, B = b, Width = width, Half = width * 0.5f, Length = length, Ux = dx / length, Uy = dy / length };
            span.ArmA = new Arm { Span = span, AtStart = true, Dx = span.Ux, Dy = span.Uy, Half = span.Half };
            span.ArmB = new Arm { Span = span, AtStart = false, Dx = -span.Ux, Dy = -span.Uy, Half = span.Half };
            span.Index = Spans.Count;
            a.Arms.Add(span.ArmA);
            b.Arms.Add(span.ArmB);
            Spans.Add(span);
        }

        /// <summary>腕を角度の順に並べ、隣り合う腕の間の隅（隅切り・直進・外側の角）と交差点の板を決める。</summary>
        private static void Shape(Node node)
        {
            List<Arm> arms = node.Arms;
            foreach (Arm arm in arms)
            {
                arm.Angle = (float)Math.Atan2(arm.Dy, arm.Dx);
                node.MaxHalf = Math.Max(node.MaxHalf, arm.Half);
            }
            arms.Sort((p, q) => p.Angle.CompareTo(q.Angle));
            int n = arms.Count;
            node.MinX = node.MaxX = node.X;
            node.MinY = node.MaxY = node.Y;
            if (n == 1)
            {
                // 行き止まり：車道は節点で終わり、縁石が端を横切る
                Arm only = arms[0];
                only.Cut = only.TanLeft = only.TanRight = 0f;
                float nx = -only.Dy, ny = only.Dx;
                node.Corners.Add(new[] { node.X + nx * only.Half, node.Y + ny * only.Half, node.X - nx * only.Half, node.Y - ny * only.Half });
                return;
            }

            var corners = new float[n][];
            for (int i = 0; i < n; i++)
            {
                Arm a = arms[i], b = arms[(i + 1) % n];
                float wedge = b.Angle - a.Angle;
                if (i == n - 1) wedge += (float)(2 * Math.PI);
                corners[i] = Corner(node, a, b, wedge);
            }

            bool plate = false;
            for (int i = 0; i < n; i++)
            {
                Arm a = arms[i];
                a.Cut = Math.Max(0f, Math.Max(a.TanLeft, a.TanRight));
                a.Cut = Math.Min(a.Cut, a.Span.Length * 0.45f);
                a.TanLeft = Math.Min(a.TanLeft, a.Cut);
                a.TanRight = Math.Min(a.TanRight, a.Cut);
                if (a.Cut > 0.01f) plate = true;
            }
            for (int i = 0; i < n; i++)
                if (corners[i] != null && corners[i].Length >= 4) node.Corners.Add(corners[i]);
            if (!plate) return;

            // 板：腕ごとに右の切り口・中央・左の切り口、左の縁石の接点、隅の線、次の腕の右の接点の順（節点の周りに角度の順）
            var ring = new List<float>();
            for (int i = 0; i < n; i++)
            {
                Arm a = arms[i], b = arms[(i + 1) % n];
                float lx = -a.Dy, ly = a.Dx;
                Push(ring, node.X + a.Dx * a.Cut - lx * a.Half, node.Y + a.Dy * a.Cut - ly * a.Half);
                Push(ring, node.X + a.Dx * a.Cut, node.Y + a.Dy * a.Cut);
                Push(ring, node.X + a.Dx * a.Cut + lx * a.Half, node.Y + a.Dy * a.Cut + ly * a.Half);
                Push(ring, node.X + a.Dx * a.TanLeft + lx * a.Half, node.Y + a.Dy * a.TanLeft + ly * a.Half);
                float[] corner = corners[i];
                if (corner != null)
                    for (int k = 0; k < corner.Length; k += 2) Push(ring, corner[k], corner[k + 1]);
                float bx = -b.Dy, by = b.Dx;
                Push(ring, node.X + b.Dx * b.TanRight - bx * b.Half, node.Y + b.Dy * b.TanRight - by * b.Half);
            }
            node.Plate = ring.ToArray();
            node.OriginX = node.X;
            node.OriginY = node.Y;
            if (n == 2 && Math.Abs(Math.Abs(arms[1].Angle - arms[0].Angle) - Math.PI) < 0.06)
            {
                // 幅の変わる直進（すり付け）は節点が板の縁に来るので、切り口の中央の間から張る
                node.OriginX = node.X + (arms[0].Dx * arms[0].Cut + arms[1].Dx * arms[1].Cut) * 0.5f;
                node.OriginY = node.Y + (arms[0].Dy * arms[0].Cut + arms[1].Dy * arms[1].Cut) * 0.5f;
            }
            for (int k = 0; k < ring.Count; k += 2)
            {
                node.MinX = Math.Min(node.MinX, ring[k]);
                node.MaxX = Math.Max(node.MaxX, ring[k]);
                node.MinY = Math.Min(node.MinY, ring[k + 1]);
                node.MaxY = Math.Max(node.MaxY, ring[k + 1]);
            }
        }

        private static void Push(List<float> ring, float x, float y)
        {
            int c = ring.Count;
            if (c >= 2 && Math.Abs(ring[c - 2] - x) < 0.01f && Math.Abs(ring[c - 1] - y) < 0.01f) return;
            ring.Add(x);
            ring.Add(y);
        }

        /// <summary>
        /// 腕 a の左と腕 b の右の間の縁石の線（a の接点から b の接点まで、車道を左に見る向き）。
        /// a.TanLeft と b.TanRight を決める。直進で同じ幅の時は線が無い（null）。
        /// </summary>
        private static float[] Corner(Node node, Arm a, Arm b, float wedge)
        {
            float lx = -a.Dy, ly = a.Dx;        // a の左（b の側）
            float rx = b.Dy, ry = -b.Dx;        // b の右（a の側）
            if (Math.Abs(wedge - Math.PI) < 0.06f)
            {
                if (Math.Abs(a.Half - b.Half) < 0.05f)
                {
                    a.TanLeft = 0f;
                    b.TanRight = 0f;
                    return null;
                }
                // 幅の変わる直進：狭い側へ斜めにすり付ける
                float taper = 3f * Math.Abs(a.Half - b.Half) + 2f;
                bool aWide = a.Half > b.Half;
                a.TanLeft = aWide ? 0f : taper;
                b.TanRight = aWide ? taper : 0f;
                return new[]
                {
                    node.X + a.Dx * a.TanLeft + lx * a.Half, node.Y + a.Dy * a.TanLeft + ly * a.Half,
                    node.X + b.Dx * b.TanRight + rx * b.Half, node.Y + b.Dy * b.TanRight + ry * b.Half,
                };
            }
            if (wedge > Math.PI)
            {
                // 曲がり角の外側：二つの縁石の線が交わる角（隅切り無し）
                if (!LineCross(node.X + lx * a.Half, node.Y + ly * a.Half, a.Dx, a.Dy,
                        node.X + rx * b.Half, node.Y + ry * b.Half, b.Dx, b.Dy, out float ta, out float tb))
                {
                    a.TanLeft = 0f;
                    b.TanRight = 0f;
                    return null;
                }
                a.TanLeft = ta;
                b.TanRight = tb;
                return new[] { node.X + a.Dx * ta + lx * a.Half, node.Y + a.Dy * ta + ly * a.Half };
            }

            // 隅切り：二つの縁石の線に接する半径 radius の円。中心は街区の側
            float radius = Math.Max(a.Half, b.Half) >= 6.5f ? 9f : 7f;
            float dotDN = a.Dx * rx + a.Dy * ry;     // a の向きと b の右の法線
            float dotNN = lx * rx + ly * ry;
            if (dotDN < 0.2f)
            {
                a.TanLeft = 0f;
                b.TanRight = 0f;
                return null;
            }
            float x = (b.Half + radius - (a.Half + radius) * dotNN) / dotDN;
            float cx = node.X + a.Dx * x + lx * (a.Half + radius);
            float cy = node.Y + a.Dy * x + ly * (a.Half + radius);
            float tb2 = (cx - node.X) * b.Dx + (cy - node.Y) * b.Dy;
            a.TanLeft = x;
            b.TanRight = tb2;
            float sx = node.X + a.Dx * x + lx * a.Half, sy = node.Y + a.Dy * x + ly * a.Half;
            float ex = node.X + b.Dx * tb2 + rx * b.Half, ey = node.Y + b.Dy * tb2 + ry * b.Half;
            float a0 = (float)Math.Atan2(sy - cy, sx - cx);
            float a1 = (float)Math.Atan2(ey - cy, ex - cx);
            float sweep = a1 - a0;
            while (sweep > Math.PI) sweep -= (float)(2 * Math.PI);
            while (sweep < -Math.PI) sweep += (float)(2 * Math.PI);
            int steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / (12f * Math.PI / 180f)));
            var arc = new float[(steps + 1) * 2];
            for (int k = 0; k <= steps; k++)
            {
                float t = a0 + sweep * k / steps;
                arc[k * 2] = cx + radius * (float)Math.Cos(t);
                arc[k * 2 + 1] = cy + radius * (float)Math.Sin(t);
            }
            arc[0] = sx; arc[1] = sy;
            arc[steps * 2] = ex; arc[steps * 2 + 1] = ey;
            return arc;
        }

        /// <summary>
        /// 標示：3 本以上の交差点で、幅の狭い腕（同じ幅なら短い区間の通り）に譲れの線、
        /// 集散路・目抜き通りの腕に横断歩道。
        /// </summary>
        private static void Mark(Node node)
        {
            if (node.Arms.Count < 3) return;
            float widest = 0f;
            foreach (Arm arm in node.Arms) widest = Math.Max(widest, arm.Half);
            bool any = false;
            foreach (Arm arm in node.Arms)
                if (arm.Half < widest - 0.05f) { arm.GiveWay = true; any = true; }
            if (!any)
            {
                // 同じ幅：直進する組のうち、区間の長い方を通りとし、他を止める
                Arm through = null;
                foreach (Arm arm in node.Arms)
                    if (through == null || arm.Span.Length > through.Span.Length + 0.5f) through = arm;
                foreach (Arm arm in node.Arms)
                {
                    bool collinear = through != null && arm.Dx * through.Dx + arm.Dy * through.Dy < -0.98f;
                    arm.GiveWay = arm != through && !collinear;
                }
            }
            foreach (Arm arm in node.Arms) arm.Crossing = arm.Half >= 6.5f;
        }

        // ---- 問い合わせ ----

        internal void SpansNear(float minX, float minY, float maxX, float maxY, HashSet<Span> into)
        {
            ForBuckets(minX, minY, maxX, maxY, key =>
            {
                if (!_spanBuckets.TryGetValue(key, out List<Span> list)) return;
                foreach (Span span in list)
                    if (span.MaxX >= minX && span.MinX <= maxX && span.MaxY >= minY && span.MinY <= maxY) into.Add(span);
            });
        }

        internal void NodesIn(float minX, float minY, float maxX, float maxY, List<Node> into)
        {
            ForBuckets(minX, minY, maxX, maxY, key =>
            {
                if (!_nodeBuckets.TryGetValue(key, out List<Node> list)) return;
                foreach (Node node in list)
                    if (node.X >= minX && node.X < maxX && node.Y >= minY && node.Y < maxY) into.Add(node);
            });
        }

        /// <summary>この範囲に街路があるか。</summary>
        public bool AnyIn(float minX, float minY, float maxX, float maxY)
        {
            var spans = new HashSet<Span>();
            SpansNear(minX, minY, maxX, maxY, spans);
            return spans.Count > 0;
        }

        internal bool TryMatchFrontage(RegionStreetFrontage frontage, out Span span, out RegionStreetEntrances.Entry entry)
        {
            span = null;
            entry = default;
            if (!_spanBuckets.TryGetValue(BucketKey(frontage.X, frontage.Y), out List<Span> list)) return false;
            float best = float.MaxValue;
            float halfWidth = frontage.Width * 0.5f;
            foreach (Span s in list)
            {
                // 住宅の区画道路。広い集散路、交差点の隅切り、行き止まりは元の断面。
                if (s.Width > 10.05f) continue;
                float dx = frontage.X - s.A.X, dy = frontage.Y - s.A.Y;
                float across = -dx * s.Uy + dy * s.Ux;
                int side = across < 0f ? -1 : 1;
                float direction = side * (-s.Uy * frontage.IntoX + s.Ux * frontage.IntoY);
                if (direction < 0.998f) continue;
                float depth = Math.Abs(across) - s.Half;
                if (depth < FootpathWidth + 0.4f || depth > FootpathWidth + FlatBeyondFootpath - 0.1f || depth >= best) continue;
                float along = dx * s.Ux + dy * s.Uy;
                float from = side < 0 ? s.ArmA.TanRight : s.ArmA.TanLeft;
                float to = s.Length - (side < 0 ? s.ArmB.TanLeft : s.ArmB.TanRight);
                float clearance = halfWidth + RegionStreetEntrances.Wing + 2f;
                if (along < from + clearance || along > to - clearance) continue;
                best = depth;
                span = s;
                entry = new RegionStreetEntrances.Entry(side, along, halfWidth, depth);
            }
            return span != null;
        }

        /// <summary>
        /// 地形の頂点の高さを道路に合わせる。車道の下は道路の高さより少し下、歩道と外の帯は歩道より少し下、
        /// その外は自然の高さへ滑らかに戻す。level は道路の高さ（<see cref="RegionStreetLevel"/>）、natural は元の高さ。
        /// 戻り値 false は街路から遠く、高さを変えない所。
        /// </summary>
        public bool GroundAt(float x, float y, float level, float natural, out float ground)
        {
            ground = natural;
            float reach = FootpathWidth + FlatBeyondFootpath + BlendBeyondFlat;
            if (!_spanBuckets.TryGetValue(BucketKey(x, y), out List<Span> list)) return false;
            float weight = 0f;
            bool underCarriageway = false;
            foreach (Span s in list)
            {
                float limit = s.Half + reach;
                if (x < s.MinX || x > s.MaxX || y < s.MinY || y > s.MaxY) continue;
                float px = x - s.A.X, py = y - s.A.Y;
                float along = px * s.Ux + py * s.Uy;
                if (along < -limit || along > s.Length + limit) continue;
                float ca = Math.Max(0f, Math.Min(s.Length, along));
                float qx = px - s.Ux * ca, qy = py - s.Uy * ca;
                float d = (float)Math.Sqrt(qx * qx + qy * qy);
                if (d > limit) continue;
                if (d <= s.Half + LowBeyondKerb) underCarriageway = true;
                float beyond = d - s.Half - FootpathWidth - FlatBeyondFootpath;
                float w = beyond <= 0f ? 1f : 1f - Smooth(beyond / BlendBeyondFlat);
                if (w > weight) weight = w;
            }
            if (!underCarriageway && weight > 0f) underCarriageway = NearPlate(x, y, LowBeyondKerb);
            if (underCarriageway)
            {
                ground = level - 0.08f;
                return true;
            }
            if (weight <= 0f) return false;
            float top = level + 0.1f;
            ground = weight >= 1f ? top : natural + (top - natural) * weight;
            return true;
        }

        /// <summary>
        /// 路面（車道・側溝・縁石・歩道・交差点の板と隅切りの歩道）から margin 以内か。地形の頂点ごとに草・植物を止める所に使う。
        /// 交差点の側の端は、隅切りの歩道を含めるため区間の端より先まで丸く測る。行き止まりの端は区間の端で切る。
        /// </summary>
        public bool Covers(float x, float y, float margin) => Covers(x, y, margin, null);

        internal bool Covers(float x, float y, float margin, RegionStreetEntrances entrances)
        {
            if (!_spanBuckets.TryGetValue(BucketKey(x, y), out List<Span> list)) return false;
            foreach (Span s in list)
            {
                if (x < s.MinX || x > s.MaxX || y < s.MinY || y > s.MaxY) continue;
                float limit = s.Half + FootpathWidth + margin;
                float px = x - s.A.X, py = y - s.A.Y;
                float along = px * s.Ux + py * s.Uy;
                if (along < 0f && (s.A.Plate == null || along < -limit)) continue;
                if (along > s.Length && (s.B.Plate == null || along > s.Length + limit)) continue;
                float ca = Math.Max(0f, Math.Min(s.Length, along));
                float qx = px - s.Ux * ca, qy = py - s.Uy * ca;
                if (qx * qx + qy * qy <= limit * limit) return true;
                if (entrances != null && entrances.CoversApron(s, along, -px * s.Uy + py * s.Ux, margin)) return true;
            }
            return NearPlate(x, y, margin);
        }

        /// <summary>
        /// 路面のメッシュの上面の高さ（車・建物の足元・カメラの接地用。cm の精度）。車道は中央が高い横断勾配、
        /// 側溝・縁石・歩道は断面の高さ。交差点の板の中は最も近い区間の車道の高さ。街路の外は false。
        /// 隅切りの円弧の歩道は最も近い区間からの距離で測るので、外れた所は地形（歩道の 7 cm 下）を使う。
        /// </summary>
        public bool SurfaceAt(float x, float y, float level, out float surface) =>
            SurfaceAt(x, y, level, null, out surface);

        internal bool SurfaceAt(float x, float y, float level, RegionStreetEntrances entrances, out float surface)
        {
            surface = level;
            if (!_spanBuckets.TryGetValue(BucketKey(x, y), out List<Span> list)) return false;
            float best = float.MaxValue, half = 0f;
            Span selected = null;
            float selectedAlong = 0f, selectedAcross = 0f;
            foreach (Span s in list)
            {
                float px = x - s.A.X, py = y - s.A.Y;
                float along = px * s.Ux + py * s.Uy;
                if (along < 0f || along > s.Length) continue;
                float across = px * -s.Uy + py * s.Ux;
                float d = Math.Abs(across);
                if (d - s.Half < best - half)
                {
                    best = d;
                    half = s.Half;
                    selected = s;
                    selectedAlong = along;
                    selectedAcross = across;
                }
            }
            if (best == float.MaxValue)
            {
                if (!NearPlate(x, y, 0f)) return false;
                surface = level;
                return true;
            }
            float beyond = best - half;
            if (beyond <= -GutterWidth || (beyond > 0.03f && NearPlate(x, y, 0f)))
                surface = level + CrossFall * Math.Max(0f, -beyond);
            else if (entrances != null && entrances.TryHeight(selected, selectedAlong, selectedAcross, out float lift))
                surface = level + lift;
            else if (beyond <= 0.03f)
                surface = level + (beyond <= 0f ? 0.02f : KerbHeight);
            else if (beyond <= FootpathWidth)
                surface = level + KerbHeight + 0.02f * Math.Min(1f, beyond / FootpathWidth);
            else
                return false;
            return true;
        }

        /// <summary>
        /// 縁石の外でも地形を車道の下の高さに保つ幅。地形の格子（2 m、対角 2.8 m）の三角形が、
        /// 歩道の下の高い頂点から側溝の上へ斜めに出ないようにする。
        /// </summary>
        private const float LowBeyondKerb = 1.5f;

        private bool NearPlate(float x, float y, float margin)
        {
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                long key = BucketKey(x + dx * BucketMeters, y + dy * BucketMeters);
                if (!_nodeBuckets.TryGetValue(key, out List<Node> list)) continue;
                foreach (Node node in list)
                {
                    if (node.Plate == null || x < node.MinX - margin || x > node.MaxX + margin ||
                        y < node.MinY - margin || y > node.MaxY + margin) continue;
                    if (Inside(node.Plate, x, y) || EdgeDistance(node.Plate, x, y) <= margin) return true;
                }
            }
            return false;
        }

        private static float EdgeDistance(float[] ring, float x, float y)
        {
            float best = float.MaxValue;
            int n = ring.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float ax = ring[j * 2], ay = ring[j * 2 + 1], bx = ring[i * 2], by = ring[i * 2 + 1];
                float ex = bx - ax, ey = by - ay;
                float t = Math.Max(0f, Math.Min(1f, ((x - ax) * ex + (y - ay) * ey) / Math.Max(1e-6f, ex * ex + ey * ey)));
                float qx = x - ax - ex * t, qy = y - ay - ey * t;
                best = Math.Min(best, qx * qx + qy * qy);
            }
            return (float)Math.Sqrt(best);
        }

        private static bool Inside(float[] ring, float x, float y)
        {
            bool inside = false;
            int n = ring.Length / 2;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float xi = ring[i * 2], yi = ring[i * 2 + 1], xj = ring[j * 2], yj = ring[j * 2 + 1];
                if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
            }
            return inside;
        }

        // ---- 小さな道具 ----

        private void IndexSpan(Span span)
        {
            float pad = span.Half + FootpathWidth + FlatBeyondFootpath + BlendBeyondFlat + 1f;
            span.MinX = Math.Min(span.A.X, span.B.X) - pad;
            span.MaxX = Math.Max(span.A.X, span.B.X) + pad;
            span.MinY = Math.Min(span.A.Y, span.B.Y) - pad;
            span.MaxY = Math.Max(span.A.Y, span.B.Y) + pad;
            ForBuckets(span.MinX, span.MinY, span.MaxX, span.MaxY, key => Add(_spanBuckets, key, span));
        }

        private static bool Intersect(RegionPosition a0, RegionPosition a1, RegionPosition b0, RegionPosition b1, out float ta, out float tb)
        {
            ta = tb = 0f;
            float ax = a1.X - a0.X, ay = a1.Y - a0.Y, bx = b1.X - b0.X, by = b1.Y - b0.Y;
            float la = (float)Math.Sqrt(ax * ax + ay * ay), lb = (float)Math.Sqrt(bx * bx + by * by);
            if (la < 1f || lb < 1f) return false;
            float denom = ax * by - ay * bx;
            if (Math.Abs(denom) < 1e-4f * la * lb) return false;
            float cx = b0.X - a0.X, cy = b0.Y - a0.Y;
            float u = (cx * by - cy * bx) / denom;
            float v = (cx * ay - cy * ax) / denom;
            float ea = SnapTolerance / la, eb = SnapTolerance / lb;
            if (u < -ea || u > 1f + ea || v < -eb || v > 1f + eb) return false;
            ta = Math.Max(0f, Math.Min(1f, u)) * la;
            tb = Math.Max(0f, Math.Min(1f, v)) * lb;
            return true;
        }

        private static bool LineCross(float px, float py, float dx, float dy, float qx, float qy, float ex, float ey, out float t, out float s)
        {
            t = s = 0f;
            float denom = dx * ey - dy * ex;
            if (Math.Abs(denom) < 1e-4f) return false;
            float cx = qx - px, cy = qy - py;
            t = (cx * ey - cy * ex) / denom;
            s = (cx * dy - cy * dx) / denom;
            return true;
        }

        internal static float Smooth(float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return t * t * (3f - 2f * t);
        }

        private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

        private static long BucketKey(float x, float y) =>
            Key((int)Math.Floor(x / BucketMeters), (int)Math.Floor(y / BucketMeters));

        private static void ForBuckets(float minX, float minY, float maxX, float maxY, Action<long> action)
        {
            int x0 = (int)Math.Floor(minX / BucketMeters), x1 = (int)Math.Floor(maxX / BucketMeters);
            int y0 = (int)Math.Floor(minY / BucketMeters), y1 = (int)Math.Floor(maxY / BucketMeters);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++) action(Key(x, y));
        }

        private static void Add<T>(Dictionary<long, List<T>> map, long key, T value)
        {
            if (!map.TryGetValue(key, out List<T> list)) map[key] = list = new List<T>();
            list.Add(value);
        }
    }

    /// <summary>
    /// 道路の高さ：自然の地形を道路の尺度（約 30 m）で均した面。世界座標に揃えた 8 m の格子の値を双一次で補う。
    /// 格子の値は世界座標だけで決まるので、隣のチャンクと縁で同じ高さになり、交差する街路どうしも同じ面に乗る。
    /// </summary>
    public sealed class RegionStreetLevel
    {
        private const float Step = 8f;
        private static readonly float[] Taps = { -32f, -16f, 0f, 16f, 32f };
        private static readonly float[] TapWeights = { 1f, 4f, 6f, 4f, 1f };
        private readonly int _x0, _y0, _nx, _ny;
        private readonly float[] _values;

        public RegionStreetLevel(double minX, double minY, double maxX, double maxY, Func<double, double, float> natural)
        {
            _x0 = (int)Math.Floor(minX / Step) - 1;
            _y0 = (int)Math.Floor(minY / Step) - 1;
            _nx = (int)Math.Ceiling(maxX / Step) + 2 - _x0;
            _ny = (int)Math.Ceiling(maxY / Step) + 2 - _y0;
            _values = new float[_nx * _ny];
            float total = 0f;
            foreach (float a in TapWeights) foreach (float b in TapWeights) total += a * b;
            float inv = 1f / total;
            int nx = _nx, x0 = _x0, y0 = _y0;
            float[] values = _values;
            Parallel.For(0, _ny, j =>
            {
                double wy = (y0 + j) * (double)Step;
                for (int i = 0; i < nx; i++)
                {
                    double wx = (x0 + i) * (double)Step;
                    float sum = 0f;
                    for (int b = 0; b < Taps.Length; b++)
                    for (int a = 0; a < Taps.Length; a++)
                        sum += TapWeights[a] * TapWeights[b] * natural(wx + Taps[a], wy + Taps[b]);
                    values[i + j * nx] = sum * inv;
                }
            });
        }

        public float At(double x, double y)
        {
            float gx = (float)(x / Step) - _x0, gy = (float)(y / Step) - _y0;
            gx = Math.Max(0f, Math.Min(_nx - 1.001f, gx));
            gy = Math.Max(0f, Math.Min(_ny - 1.001f, gy));
            int i = (int)gx, j = (int)gy;
            float fx = gx - i, fy = gy - j;
            int k = i + j * _nx;
            float top = _values[k] + (_values[k + 1] - _values[k]) * fx;
            float bottom = _values[k + _nx] + (_values[k + _nx + 1] - _values[k + _nx]) * fx;
            return top + (bottom - top) * fy;
        }

        /// <summary>近景・中景のチャンクと同じ自然の地形の高さ（世界座標の東・南 m）。</summary>
        public static Func<double, double, float> Natural(RegionData region)
        {
            int coarse = region.Resolution;
            float coarseCell = region.CellMeters;
            float[] coarseHeight = region.Height;
            uint seed = unchecked((uint)region.Spec.Seed * 1597334677u + 3812015801u);
            return (worldX, worldY) =>
            {
                RegionChunkBuilder.WarpDetailPoint(worldX, worldY, coarseCell, seed, out float qx, out float qy);
                int sx = Math.Max(0, Math.Min(coarse - 1, (int)Math.Floor(qx + 0.5f)));
                int sy = Math.Max(0, Math.Min(coarse - 1, (int)Math.Floor(qy + 0.5f)));
                float baseH = RegionChunkBuilder.SampleCoarseBilinear(coarseHeight, coarse, qx, qy);
                return RegionChunkBuilder.DetailHeight(baseH, coarseHeight, coarse, sx, sy, worldX, worldY, seed);
            };
        }
    }
}
