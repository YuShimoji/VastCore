using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>路面のメッシュの面（サブメッシュの順）。</summary>
    public enum RegionStreetSurface : byte { Asphalt = 0, Concrete = 1, Footpath = 2, Paint = 3 }

    /// <summary>
    /// 1 チャンクの街路のメッシュ（R1）。頂点はチャンクの北西角からの東・高さ・南（m）で、
    /// <see cref="RegionTownMesh"/> と同じく View が南を -Z へ写す。三角形はその写し先で表が外（上・車道の側）を向く順。
    /// Uv は m（車道・歩道はチャンクの北西角からの東・南、縁石と側溝は線に沿う長さ・断面に沿う長さ）。
    /// </summary>
    public sealed class RegionStreetMeshData
    {
        public float[] Positions;
        public float[] Normals;
        public float[] Uv;
        /// <summary><see cref="RegionStreetSurface"/> の順のサブメッシュ。</summary>
        public int[][] Indices;
        public int TriangleCount;
    }

    /// <summary>
    /// <see cref="RegionStreetNetwork"/> から 1 チャンク分の路面を作る。
    /// 区間の車道（中央が高い横断勾配）・交差点の板・縁石の線に沿った側溝と縁石と歩道（隅切りの円弧も同じ断面）・標示。
    /// 区間と縁石の線はチャンクの枠で切るので、隣のチャンクと同じ切り口で継がる。交差点と標示は中心が枠に入るチャンクが持つ。
    /// </summary>
    public static class RegionStreetMesh
    {
        private const float Station = 8f;
        private const float GutterLift = 0.02f;
        private const float PaintLift = 0.015f;

        // 縁石の線から外への断面（横の距離、高さ、面）。各区間は頂点を分けて硬い角にする
        private static readonly float[] ProfileOffset = { -RegionStreetNetwork.GutterWidth, 0f, 0.03f, 0.15f, RegionStreetNetwork.FootpathWidth, RegionStreetNetwork.FootpathWidth };
        private static readonly float[] ProfileHeight = { GutterLift, GutterLift, RegionStreetNetwork.KerbHeight, RegionStreetNetwork.KerbHeight, RegionStreetNetwork.KerbHeight + 0.02f, -0.12f };
        private static readonly RegionStreetSurface[] ProfileSurface = { RegionStreetSurface.Concrete, RegionStreetSurface.Concrete, RegionStreetSurface.Concrete, RegionStreetSurface.Footpath, RegionStreetSurface.Footpath };
        private static readonly float[] EntranceOffset = { -RegionStreetNetwork.GutterWidth, 0f, 0.03f, 0.15f, 0.575f, RegionStreetEntrances.RampDepth, RegionStreetNetwork.FootpathWidth, RegionStreetNetwork.FootpathWidth };
        private static readonly RegionStreetSurface[] EntranceSurface = { RegionStreetSurface.Concrete, RegionStreetSurface.Concrete, RegionStreetSurface.Concrete, RegionStreetSurface.Footpath, RegionStreetSurface.Footpath, RegionStreetSurface.Footpath, RegionStreetSurface.Footpath };

        public static RegionStreetMeshData Build(RegionStreetNetwork network, RegionStreetLevel level,
            double minEast, double minSouth, float size) => Build(network, level, minEast, minSouth, size, null);

        internal static RegionStreetMeshData Build(RegionStreetNetwork network, RegionStreetLevel level,
            double minEast, double minSouth, float size, RegionStreetEntrances entrances)
        {
            if (network == null || level == null) return null;
            var b = new Builder(level, minEast, minSouth);
            float x0 = (float)minEast, y0 = (float)minSouth, x1 = x0 + size, y1 = y0 + size;

            var spans = new HashSet<RegionStreetNetwork.Span>();
            network.SpansNear(x0, y0, x1, y1, spans);
            var sorted = new List<RegionStreetNetwork.Span>(spans);
            sorted.Sort((p, q) => p.Index.CompareTo(q.Index));
            foreach (RegionStreetNetwork.Span span in sorted)
            {
                Carriageway(b, span, x0, y0, x1, y1);
                SideKerbs(b, span, x0, y0, x1, y1, entrances?.On(span));
                CentreLine(b, span, x0, y0, x1, y1);
            }

            var nodes = new List<RegionStreetNetwork.Node>();
            network.NodesIn(x0, y0, x1, y1, nodes);
            foreach (RegionStreetNetwork.Node node in nodes)
            {
                Plate(b, node);
                foreach (float[] corner in node.Corners) Kerb(b, corner, 0, corner.Length / 2);
                foreach (RegionStreetNetwork.Arm arm in node.Arms) ArmMarkings(b, node, arm);
            }
            return b.Count == 0 ? null : b.ToData();
        }

        // ---- 車道 ----

        private static void Carriageway(Builder b, RegionStreetNetwork.Span s, float x0, float y0, float x1, float y1)
        {
            float from = s.CutA, to = s.Length - s.CutB;
            if (to - from < 0.05f) return;
            if (!Clip(s.A.X, s.A.Y, s.Ux, s.Uy, from, to, x0, y0, x1, y1, out float c0, out float c1)) return;
            float nx = -s.Uy, ny = s.Ux;
            int previous = -1;
            foreach (float t in Stations(c0, c1))
            {
                float cx = s.A.X + s.Ux * t, cy = s.A.Y + s.Uy * t;
                int left = b.Vertex(cx + nx * s.Half, cy + ny * s.Half, 0f);
                int mid = b.Vertex(cx, cy, RegionStreetNetwork.CrossFall * s.Half);
                int right = b.Vertex(cx - nx * s.Half, cy - ny * s.Half, 0f);
                b.WorldUv(left); b.WorldUv(mid); b.WorldUv(right);
                if (previous >= 0)
                {
                    b.QuadUp(RegionStreetSurface.Asphalt, previous, previous + 1, mid, left);
                    b.QuadUp(RegionStreetSurface.Asphalt, previous + 1, previous + 2, right, mid);
                }
                previous = left;
            }
        }

        private static void Plate(Builder b, RegionStreetNetwork.Node node)
        {
            float[] ring = node.Plate;
            if (ring == null) return;
            int origin = b.Vertex(node.OriginX, node.OriginY, RegionStreetNetwork.CrossFall * node.MaxHalf);
            b.WorldUv(origin);
            int n = ring.Length / 2;
            int first = -1, previous = -1;
            for (int k = 0; k < n; k++)
            {
                float x = ring[k * 2], y = ring[k * 2 + 1];
                // 腕の切り口の中央は区間の車道と同じ高さ（横断勾配の頂）
                float crown = 0f;
                foreach (RegionStreetNetwork.Arm arm in node.Arms)
                {
                    float mx = node.X + arm.Dx * arm.Cut, my = node.Y + arm.Dy * arm.Cut;
                    if (Math.Abs(mx - x) < 0.01f && Math.Abs(my - y) < 0.01f) crown = RegionStreetNetwork.CrossFall * arm.Half;
                }
                int v = b.Vertex(x, y, crown);
                b.WorldUv(v);
                if (previous >= 0) b.TriUp(RegionStreetSurface.Asphalt, origin, previous, v);
                else first = v;
                previous = v;
            }
            if (first >= 0 && previous != first) b.TriUp(RegionStreetSurface.Asphalt, origin, previous, first);
        }

        // ---- 縁石・側溝・歩道 ----

        private static void SideKerbs(Builder b, RegionStreetNetwork.Span s, float x0, float y0, float x1, float y1,
            IReadOnlyList<RegionStreetEntrances.Entry> entries)
        {
            float nx = -s.Uy, ny = s.Ux;
            // 右（-n）は A→B の向きで車道が左。左（+n）は B→A の向きで車道が左
            KerbLine(b, s.A.X - nx * s.Half, s.A.Y - ny * s.Half, s.Ux, s.Uy, s.ArmA.TanRight, s.Length - s.ArmB.TanLeft, x0, y0, x1, y1, s.Length, -1, entries);
            KerbLine(b, s.B.X + nx * s.Half, s.B.Y + ny * s.Half, -s.Ux, -s.Uy, s.ArmB.TanRight, s.Length - s.ArmA.TanLeft, x0, y0, x1, y1, s.Length, 1, entries);
        }

        private static void KerbLine(Builder b, float ox, float oy, float ux, float uy, float from, float to,
            float x0, float y0, float x1, float y1, float length, int side, IReadOnlyList<RegionStreetEntrances.Entry> entries)
        {
            if (to - from < 0.05f) return;
            if (!Clip(ox, oy, ux, uy, from, to, x0, y0, x1, y1, out float c0, out float c1)) return;
            var stations = new List<float>(Stations(c0, c1));
            List<RegionStreetEntrances.Entry> openings = null;
            if (entries != null)
            foreach (RegionStreetEntrances.Entry entry in entries)
            {
                if (entry.Side != side) continue;
                float center = side < 0 ? entry.Along : length - entry.Along;
                float end = entry.HalfWidth + RegionStreetEntrances.Wing;
                if (center + end <= c0 || center - end >= c1) continue;
                if (openings == null) openings = new List<RegionStreetEntrances.Entry>();
                openings.Add(entry);
                AddStations(center, entry.HalfWidth - RegionStreetEntrances.ApronEdgeWidth);
                AddStations(center, entry.HalfWidth);
                AddStations(center, entry.HalfWidth + RegionStreetEntrances.Wing * 0.5f);
                AddStations(center, end);
                Apron(b, ox, oy, ux, uy, center, entry, c0, c1);
            }
            if (openings != null) stations.Sort();
            var points = new List<float>();
            var cuts = openings == null ? null : new List<float>();
            float previous = float.NegativeInfinity;
            foreach (float t in stations)
            {
                if (t - previous < 0.002f) continue;
                previous = t;
                points.Add(ox + ux * t);
                points.Add(oy + uy * t);
                if (cuts == null) continue;
                float along = side < 0 ? t : length - t;
                float cut = 0f;
                foreach (RegionStreetEntrances.Entry entry in openings) cut = Math.Max(cut, entry.CutAt(along));
                cuts.Add(cut);
            }
            float[] line = points.ToArray();
            // 切下げ前後で断面列を切らず、車寄せと同じ直線の法線で歩道の外端を合わせる。
            (float, float)? straightRight = cuts == null ? null : (uy, -ux);
            Kerb(b, line, 0, line.Length / 2, c0, cuts, straightRight);

            void AddStations(float center, float offset)
            {
                if (center - offset > c0 + 0.002f && center - offset < c1 - 0.002f) stations.Add(center - offset);
                if (center + offset > c0 + 0.002f && center + offset < c1 - 0.002f) stations.Add(center + offset);
            }
        }

        private static void Apron(Builder b, float ox, float oy, float ux, float uy, float center,
            RegionStreetEntrances.Entry entry, float c0, float c1)
        {
            float left = center - entry.HalfWidth, right = center + entry.HalfWidth;
            float from = Math.Max(left, c0), to = Math.Min(right, c1);
            if (to - from <= 0.01f) return;
            float nx = uy, ny = -ux;
            int previous = -1;
            var surface = RegionStreetSurface.Concrete;
            float pathEdge = RegionStreetNetwork.FootpathWidth;
            float[] offsets = { pathEdge, pathEdge + RegionStreetEntrances.ApronEdgeRun, entry.Depth };
            var stations = new List<float>(Stations(from, to));
            foreach (float t in new[] { left + RegionStreetEntrances.ApronEdgeWidth, right - RegionStreetEntrances.ApronEdgeWidth })
                if (t > from && t < to) stations.Add(t);
            stations.Sort();
            foreach (float t in stations)
            {
                float x = ox + ux * t, y = oy + uy * t;
                float fromCenter = Math.Abs(t - center);
                int row = b.Count;
                foreach (float offset in offsets) b.WorldUv(Vertex(offset, 0f));
                if (previous >= 0)
                    for (int k = 1; k < offsets.Length; k++)
                        b.QuadUp(surface, previous + k - 1, previous + k, row + k, row + k - 1);
                previous = row;

                // 路肩側は、舗装の内側で地面の高さへ落としてから埋める。チャンクの切り口には側面を作らない。
                if (t != left && t != right) continue;
                const float thickness = 0.08f;
                int edge = b.Count;
                foreach (float offset in offsets)
                {
                    b.SetUv(Vertex(offset, -thickness), offset - pathEdge, 0f);
                    b.SetUv(Vertex(offset, 0f), offset - pathEdge, thickness);
                }
                for (int k = 0; k < offsets.Length - 1; k++)
                {
                    int a = edge + k * 2;
                    b.QuadFacing(surface, a, a + 2, a + 3, a + 1, t == left ? -1f : 1f, ux, uy);
                }

                int Vertex(float offset, float lift) => b.Vertex(x + nx * offset, y + ny * offset,
                    entry.ApronHeight(fromCenter, offset) + lift);
            }
        }

        /// <summary>縁石の線（車道を左に見る向き）に沿って断面を押し出す。右が街区の側。</summary>
        private static void Kerb(Builder b, float[] line, int start, int count, float along0 = 0f,
            IReadOnlyList<float> cuts = null, (float X, float Y)? straightRight = null)
        {
            if (count < 2) return;
            var lat = new float[count * 2];
            var along = new float[count];
            along[0] = along0;
            for (int i = 0; i < count; i++)
            {
                int p = start + Math.Max(0, i - 1), q = start + Math.Min(count - 1, i + 1);
                float tx = line[q * 2] - line[p * 2], ty = line[q * 2 + 1] - line[p * 2 + 1];
                float tl = (float)Math.Sqrt(tx * tx + ty * ty);
                if (tl < 1e-5f) { tx = 1f; ty = 0f; tl = 1f; }
                tx /= tl; ty /= tl;
                // 右の法線。折れ目では隣の 2 辺の法線の平均を、幅が保たれるように伸ばす
                float rx = ty, ry = -tx;
                float scale = 1f;
                if (i > 0 && i < count - 1)
                {
                    float ax = line[(start + i) * 2] - line[(start + i - 1) * 2], ay = line[(start + i) * 2 + 1] - line[(start + i - 1) * 2 + 1];
                    float al = (float)Math.Sqrt(ax * ax + ay * ay);
                    if (al > 1e-5f)
                    {
                        float cos = (ay / al) * rx + (-ax / al) * ry;
                        if (cos > 0.3f) scale = 1f / cos;
                    }
                }
                lat[i * 2] = straightRight?.X ?? rx * scale;
                lat[i * 2 + 1] = straightRight?.Y ?? ry * scale;
                if (i > 0)
                {
                    float dx = line[(start + i) * 2] - line[(start + i - 1) * 2], dy = line[(start + i) * 2 + 1] - line[(start + i - 1) * 2 + 1];
                    along[i] = along[i - 1] + (float)Math.Sqrt(dx * dx + dy * dy);
                }
            }

            float[] offsets = cuts == null ? ProfileOffset : EntranceOffset;
            var surfaces = cuts == null ? ProfileSurface : EntranceSurface;
            var uvAcross = new float[offsets.Length];
            for (int k = 1; k < offsets.Length; k++)
                uvAcross[k] = uvAcross[k - 1] + Distance(offsets[k] - offsets[k - 1], Height(k, 0f) - Height(k - 1, 0f));

            for (int seg = 0; seg < surfaces.Length; seg++)
            {
                RegionStreetSurface surface = surfaces[seg];
                bool vertical = Math.Abs(offsets[seg + 1] - offsets[seg]) < 0.05f;
                int previous = -1;
                for (int i = 0; i < count; i++)
                {
                    float px = line[(start + i) * 2], py = line[(start + i) * 2 + 1];
                    float ax = px + lat[i * 2] * offsets[seg], ay = py + lat[i * 2 + 1] * offsets[seg];
                    float bx = px + lat[i * 2] * offsets[seg + 1], by = py + lat[i * 2 + 1] * offsets[seg + 1];
                    // 高さは頂点ごとの道路の高さから（側溝の内の縁が、隣の車道の面より必ず上に来る）
                    float cut = cuts == null ? 0f : cuts[start + i];
                    int va = b.Vertex(ax, ay, Height(seg, cut));
                    int vb = b.Vertex(bx, by, Height(seg + 1, cut));
                    if (surface == RegionStreetSurface.Footpath && !vertical)
                    {
                        b.WorldUv(va);
                        b.WorldUv(vb);
                    }
                    else
                    {
                        b.SetUv(va, along[i], uvAcross[seg]);
                        b.SetUv(vb, along[i], uvAcross[seg + 1]);
                    }
                    if (previous >= 0)
                    {
                        if (vertical)
                            b.QuadFacing(surface, previous, previous + 1, vb, va, seg == surfaces.Length - 1 ? 1f : -1f, lat[i * 2], lat[i * 2 + 1]);
                        else
                            b.QuadUp(surface, previous, previous + 1, vb, va);
                    }
                    previous = va;
                }
            }

            float Height(int index, float cut)
            {
                if (cuts == null) return ProfileHeight[index];
                if (index < 2) return GutterLift;
                if (index == offsets.Length - 1) return ProfileHeight[ProfileHeight.Length - 1];
                return RegionStreetEntrances.RampHeight(offsets[index], cut);
            }
        }

        // ---- 標示 ----

        private static void CentreLine(Builder b, RegionStreetNetwork.Span s, float x0, float y0, float x1, float y1)
        {
            float from = s.CutA + 2f, to = s.Length - s.CutB - 2f;
            if (s.ArmA.Crossing) from = Math.Max(from, s.CutA + 6.5f);
            if (s.ArmB.Crossing) to = Math.Min(to, s.Length - s.CutB - 6.5f);
            if (to - from < 3f) return;
            float nx = -s.Uy, ny = s.Ux;
            bool main = s.Half >= 9.5f;
            if (main)
            {
                // 目抜き通り：中央の二重の実線と、両側の駐車帯の縁の線
                for (int side = -1; side <= 1; side += 2)
                {
                    StripeRun(b, s, from, to, side * 0.15f, 0.12f, x0, y0, x1, y1);
                    StripeRun(b, s, from, to, side * (s.Half - 2.7f), 0.1f, x0, y0, x1, y1);
                }
                return;
            }
            // 中央の破線（3 m 引いて 6 m 空ける。区間の始まりから数えるので隣のチャンクと揃う）
            for (float t = from; t + 3f <= to; t += 9f)
            {
                float cx = s.A.X + s.Ux * t, cy = s.A.Y + s.Uy * t;
                if (cx < x0 || cx >= x1 || cy < y0 || cy >= y1) continue;
                Stripe(b, cx, cy, s.Ux, s.Uy, 3f, 0.12f, s.Half);
            }
            if (s.Half >= 6.5f)
                for (int side = -1; side <= 1; side += 2)
                    StripeRun(b, s, from, to, side * (s.Half - 2.4f), 0.1f, x0, y0, x1, y1);
        }

        /// <summary>区間に沿った実線（offset は中心線からの横の距離）。8 m ごとに折って道路の高さに沿わせる。</summary>
        private static void StripeRun(Builder b, RegionStreetNetwork.Span s, float from, float to, float offset, float width,
            float x0, float y0, float x1, float y1)
        {
            float nx = -s.Uy, ny = s.Ux;
            float ox = s.A.X + nx * offset, oy = s.A.Y + ny * offset;
            if (!Clip(ox, oy, s.Ux, s.Uy, from, to, x0, y0, x1, y1, out float c0, out float c1)) return;
            float crown = RegionStreetNetwork.CrossFall * (s.Half - Math.Abs(offset)) + PaintLift;
            int previous = -1;
            foreach (float t in Stations(c0, c1))
            {
                float cx = ox + s.Ux * t, cy = oy + s.Uy * t;
                int l = b.Vertex(cx + nx * width * 0.5f, cy + ny * width * 0.5f, crown);
                int r = b.Vertex(cx - nx * width * 0.5f, cy - ny * width * 0.5f, crown);
                b.WorldUv(l); b.WorldUv(r);
                if (previous >= 0) b.QuadUp(RegionStreetSurface.Paint, previous, previous + 1, r, l);
                previous = l;
            }
        }

        /// <summary>短い線（長さ length を向き (ux, uy) へ）。half は車道の半分の幅（横断勾配の高さ）。</summary>
        private static void Stripe(Builder b, float cx, float cy, float ux, float uy, float length, float width, float half,
            float offsetFromCentre = 0f)
        {
            float nx = -uy, ny = ux;
            float crown = RegionStreetNetwork.CrossFall * Math.Max(0f, half - Math.Abs(offsetFromCentre)) + PaintLift;
            float hw = width * 0.5f;
            int a = b.Vertex(cx + nx * hw, cy + ny * hw, crown);
            int c = b.Vertex(cx - nx * hw, cy - ny * hw, crown);
            int d = b.Vertex(cx - nx * hw + ux * length, cy - ny * hw + uy * length, crown);
            int e = b.Vertex(cx + nx * hw + ux * length, cy + ny * hw + uy * length, crown);
            b.WorldUv(a); b.WorldUv(c); b.WorldUv(d); b.WorldUv(e);
            b.QuadUp(RegionStreetSurface.Paint, a, c, d, e);
        }

        /// <summary>腕の横断歩道（縞）と譲れの線（交差点へ入る車線を横切る破線。左側通行なので腕の左の半分）。</summary>
        private static void ArmMarkings(Builder b, RegionStreetNetwork.Node node, RegionStreetNetwork.Arm arm)
        {
            float dx = arm.Dx, dy = arm.Dy;
            float lx = -dy, ly = dx;
            float edge = arm.Half - RegionStreetNetwork.GutterWidth - 0.2f;
            float at = arm.Cut + 0.6f;
            if (arm.Span.Length - arm.Cut - (arm.AtStart ? arm.Span.CutB : arm.Span.CutA) < 12f) return;
            if (arm.Crossing)
            {
                // 縞は車道を横切って 0.6 m の白と 0.6 m の空き、長さ（道路の向き）3 m
                for (float o = -edge; o + 0.6f <= edge; o += 1.2f)
                {
                    float cx = node.X + dx * at + lx * (o + 0.3f), cy = node.Y + dy * at + ly * (o + 0.3f);
                    Stripe(b, cx, cy, dx, dy, 3f, 0.6f, arm.Half, o + 0.3f);
                }
                at += 4f;
            }
            if (!arm.GiveWay) return;
            // 譲れの線：幅 0.6 m の破線（0.6 m 引いて 0.6 m 空ける。WA Main Roads の標準図 200431-0002 の線幅）を、
            // 中心線から入る側の車線の縁まで。幅 0.3 m では 20 m 先で読めなかった（2026-12-09）
            for (float o = 0.15f; o + 0.6f <= edge; o += 1.2f)
            {
                float cx = node.X + dx * at + lx * o, cy = node.Y + dy * at + ly * o;
                Stripe(b, cx, cy, lx, ly, 0.6f, GiveWayWidth, arm.Half, o + 0.3f);
            }
        }

        /// <summary>譲れの線の幅（道路の向き）。</summary>
        internal const float GiveWayWidth = 0.6f;

        // ---- 道具 ----

        private static float Distance(float a, float b) => (float)Math.Sqrt(a * a + b * b);

        /// <summary>from から to まで、区間の始まりから 8 m ごとの点（両端を含む）。</summary>
        private static IEnumerable<float> Stations(float from, float to)
        {
            yield return from;
            float t = (float)Math.Floor(from / Station + 1f) * Station;
            for (; t < to - 0.25f; t += Station)
                if (t > from + 0.25f) yield return t;
            yield return to;
        }

        /// <summary>線 o + u·t（t ∈ [from, to]）をチャンクの枠 [x0, x1) × [y0, y1) で切る（Liang–Barsky）。</summary>
        internal static bool Clip(float ox, float oy, float ux, float uy, float from, float to,
            float x0, float y0, float x1, float y1, out float c0, out float c1)
        {
            c0 = from;
            c1 = to;
            if (!Edge(-ux, ox - x0, ref c0, ref c1)) return false;
            if (!Edge(ux, x1 - ox, ref c0, ref c1)) return false;
            if (!Edge(-uy, oy - y0, ref c0, ref c1)) return false;
            if (!Edge(uy, y1 - oy, ref c0, ref c1)) return false;
            return c1 - c0 > 0.01f;
        }

        private static bool Edge(float p, float q, ref float c0, ref float c1)
        {
            if (Math.Abs(p) < 1e-7f) return q >= 0f;
            float r = q / p;
            if (p < 0f) { if (r > c1) return false; if (r > c0) c0 = r; }
            else { if (r < c0) return false; if (r < c1) c1 = r; }
            return true;
        }

        private sealed class Builder
        {
            private readonly RegionStreetLevel _level;
            private readonly double _minEast, _minSouth;
            private readonly List<float> _positions = new List<float>();
            private readonly List<float> _uv = new List<float>();
            private readonly List<int>[] _indices = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };

            public Builder(RegionStreetLevel level, double minEast, double minSouth)
            {
                _level = level;
                _minEast = minEast;
                _minSouth = minSouth;
            }

            public int Count => _positions.Count / 3;

            /// <summary>世界座標 (x, y) の道路の高さに lift を足した頂点。</summary>
            public int Vertex(float x, float y, float lift) => VertexAt(x, y, _level.At(x, y) + lift);

            public int VertexAt(float x, float y, float height)
            {
                _positions.Add((float)(x - _minEast));
                _positions.Add(height);
                _positions.Add((float)(y - _minSouth));
                _uv.Add(0f);
                _uv.Add(0f);
                return Count - 1;
            }

            /// <summary>
            /// 面の Uv はチャンクの北西角からの m。世界座標（100 km 台）のままでは float の桁が足りず画像が粗く量子化される。
            /// チャンクの大きさ（512 m）は舗装・歩道の画像の繰り返しの倍数なので、隣のチャンクと模様が継がる。
            /// </summary>
            public void WorldUv(int v)
            {
                _uv[v * 2] = _positions[v * 3];
                _uv[v * 2 + 1] = _positions[v * 3 + 2];
            }

            public void SetUv(int v, float u, float w)
            {
                _uv[v * 2] = u;
                _uv[v * 2 + 1] = w;
            }

            public void QuadUp(RegionStreetSurface surface, int a, int b, int c, int d)
            {
                TriUp(surface, a, b, c);
                TriUp(surface, a, c, d);
            }

            /// <summary>Unity の座標（南を -Z）で表が上を向く順に入れる。</summary>
            public void TriUp(RegionStreetSurface surface, int a, int b, int c) => Tri(surface, a, b, c, 0f, 1f, 0f);

            /// <summary>縦の面：表が sign·(lx, ly)（東・南の水平の向き）を向く順に入れる。</summary>
            public void QuadFacing(RegionStreetSurface surface, int a, int b, int c, int d, float sign, float lx, float ly)
            {
                Tri(surface, a, b, c, sign * lx, 0f, -sign * ly);
                Tri(surface, a, c, d, sign * lx, 0f, -sign * ly);
            }

            // hx, hy, hz は Unity の座標の向き
            private void Tri(RegionStreetSurface surface, int a, int b, int c, float hx, float hy, float hz)
            {
                Unity(a, out float ax, out float ay, out float az);
                Unity(b, out float bx, out float by, out float bz);
                Unity(c, out float cx, out float cy, out float cz);
                float ex = bx - ax, ey = by - ay, ez = bz - az, fx = cx - ax, fy = cy - ay, fz = cz - az;
                float nx = ey * fz - ez * fy, ny = ez * fx - ex * fz, nz = ex * fy - ey * fx;
                float area = nx * nx + ny * ny + nz * nz;
                if (area < 1e-10f) return;
                List<int> list = _indices[(int)surface];
                if (nx * hx + ny * hy + nz * hz >= 0f) { list.Add(a); list.Add(b); list.Add(c); }
                else { list.Add(a); list.Add(c); list.Add(b); }
            }

            private void Unity(int v, out float x, out float y, out float z)
            {
                x = _positions[v * 3];
                y = _positions[v * 3 + 1];
                z = -_positions[v * 3 + 2];
            }

            public RegionStreetMeshData ToData()
            {
                int count = Count;
                var normals = new float[count * 3];
                var data = new RegionStreetMeshData
                {
                    Positions = _positions.ToArray(),
                    Uv = _uv.ToArray(),
                    Normals = normals,
                    Indices = new int[4][],
                };
                int triangles = 0;
                for (int s = 0; s < 4; s++)
                {
                    int[] list = _indices[s].ToArray();
                    data.Indices[s] = list;
                    triangles += list.Length / 3;
                    // 面の法線を頂点へ足す（Unity の座標で求め、南の向きを戻して入れる）
                    for (int k = 0; k < list.Length; k += 3)
                    {
                        Unity(list[k], out float ax, out float ay, out float az);
                        Unity(list[k + 1], out float bx, out float by, out float bz);
                        Unity(list[k + 2], out float cx, out float cy, out float cz);
                        float ex = bx - ax, ey = by - ay, ez = bz - az, fx = cx - ax, fy = cy - ay, fz = cz - az;
                        float nx = ey * fz - ez * fy, ny = ez * fx - ex * fz, nz = ex * fy - ey * fx;
                        for (int j = 0; j < 3; j++)
                        {
                            int v = list[k + j];
                            normals[v * 3] += nx;
                            normals[v * 3 + 1] += ny;
                            normals[v * 3 + 2] -= nz;
                        }
                    }
                }
                for (int v = 0; v < count; v++)
                {
                    float x = normals[v * 3], y = normals[v * 3 + 1], z = normals[v * 3 + 2];
                    float l = (float)Math.Sqrt(x * x + y * y + z * z);
                    if (l < 1e-8f) { normals[v * 3 + 1] = 1f; continue; }
                    normals[v * 3] = x / l;
                    normals[v * 3 + 1] = y / l;
                    normals[v * 3 + 2] = z / l;
                }
                data.TriangleCount = triangles;
                return data;
            }
        }
    }
}
