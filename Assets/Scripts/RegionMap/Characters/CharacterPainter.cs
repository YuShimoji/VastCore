using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>形の表面の絵を CPU で描く。rgb は色（sRGB）、a は光る強さ。</summary>
    internal static class CharacterPainter
    {
        private struct Dot
        {
            public float A, V, FromHem;
            public Vector3 P;
        }

        private sealed class Layer
        {
            public CharacterPaint Paint;
            public Color Color;
        }

        public static Color[] Paint(CharacterSurface surface, CharacterSkeleton skeleton, Func<string, Color> colorOf, int width, int height)
        {
            var shape = surface.Shape;
            var pixels = new Color[width * height];
            var ground = colorOf(shape.color);
            ground.a = 0f;
            var layers = new List<Layer>();
            bool needPoint = false;
            FaceColors face = null;
            foreach (var paint in shape.paint)
            {
                layers.Add(new Layer { Paint = paint, Color = paint.mul > 0f || paint.op == "face" || paint.op == "strands" && paint.color == "" ? Color.black : colorOf(paint.color) });
                needPoint |= paint.view != null || paint.h != null || paint.op == "face";
                if (paint.op == "face") face = new FaceColors(colorOf);
                if (paint.op == "pattern" && Array.IndexOf(Patterns, paint.name) < 0) throw new FormatException("形 " + shape.id + " の模様 " + paint.name + " は無い");
                if (Array.IndexOf(Ops, paint.op) < 0) throw new FormatException("形 " + shape.id + " の絵 " + paint.op + " は無い");
            }

            // 絵の座標は体の基準寸法で書く。脚の長さと頭の大きさを戻してから照らし合わせる
            float rise = skeleton.Bones[skeleton.Index("Hips")].Position.y - 0.80f;
            var head = skeleton.Bones[skeleton.Index("Head")].Position;
            bool onHead = shape.rings.Length > 0 && shape.rings[0].b == "Head";
            float headScale = skeleton.Body.head;

            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    var dot = new Dot { A = surface.ToAngle(u), V = (y + 0.5f) / height };
                    dot.FromHem = (surface.HemAt(dot.A) - dot.V) * surface.Length;
                    if (needPoint)
                    {
                        dot.P = surface.Point(dot.A, dot.V);
                        if (onHead) dot.P = (dot.P - head) / headScale + new Vector3(0f, 1.37f, 0f);
                        else dot.P.y -= rise;
                    }
                    float texel = Mathf.Max(surface.Girth / width, surface.Length / height);
                    var c = ground;
                    foreach (var layer in layers) c = Apply(c, layer, dot, texel, surface, face);
                    pixels[y * width + x] = c;
                }
            });
            return pixels;
        }

        private static readonly string[] Ops = { "fill", "grad", "poly", "line", "disc", "pattern", "strands", "halo", "face" };
        private static readonly string[] Patterns = { "interlace", "scroll", "stripes", "crosses" };

        private static float Range(float[] range, float value, float soft)
        {
            if (range == null || range.Length < 2) return 1f;
            return Mathf.Clamp01((value - range[0]) / soft + 0.5f) * Mathf.Clamp01((range[1] - value) / soft + 0.5f);
        }

        private static Color Apply(Color c, Layer layer, Dot dot, float texel, CharacterSurface surface, FaceColors face)
        {
            var paint = layer.Paint;
            if (paint.op == "face") return face.Apply(c, dot.P, dot.A, texel);
            float degrees = 360f * texel / Mathf.Max(0.01f, surface.Girth);
            var span = paint.h ?? paint.v;
            float along = paint.h != null ? dot.P.y : paint.rel ? dot.FromHem : dot.V;
            float alongSoft = paint.rel || paint.h != null ? texel : texel / surface.Length;
            float angle = paint.both ? Mathf.Abs(dot.A) : dot.A;
            float cover = Range(paint.a, angle, degrees);
            Vector2 q = default;
            bool drawn = paint.op == "poly" || paint.op == "line" || paint.op == "disc";
            if ((drawn || paint.view != null) && !Project(paint, dot, out q)) return c;
            if (paint.op == "pattern" && paint.view != null) cover *= Range(new[] { paint.pts[0], paint.pts[1] }, q.x, texel) * Range(new[] { paint.pts[2], paint.pts[3] }, q.y, texel);
            else if (paint.op != "grad" && paint.op != "halo") cover *= Range(span, along, alongSoft);
            if (cover <= 0f) return c;
            switch (paint.op)
            {
                case "grad":
                    cover *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(span[0], span[1], along));
                    break;
                case "poly":
                    cover *= Mathf.Clamp01(0.5f - Polygon(paint.pts, q) / texel);
                    break;
                case "line":
                    cover *= Mathf.Clamp01(0.5f - (Polyline(paint.pts, q) - 0.5f * paint.width) / texel);
                    break;
                case "disc":
                    cover *= Mathf.Clamp01(0.5f - (Vector2.Distance(q, new Vector2(paint.pts[0], paint.pts[1])) - paint.pts[2]) / texel);
                    break;
                case "pattern":
                    cover *= Pattern(paint, dot.A, along, q, texel, surface);
                    break;
                case "strands":
                    cover *= Strands(dot.A, dot.V, paint.repeat);
                    break;
                case "halo":
                    cover *= Halo(dot.A, along, span, paint.repeat, alongSoft);
                    break;
            }
            cover *= paint.opacity;
            if (cover <= 0f) return c;
            float mul = paint.mul > 0f ? paint.mul : paint.op == "strands" && paint.color == "" ? 0.72f : 0f;
            var target = mul > 0f ? new Color(c.r * mul, c.g * mul, c.b * mul, c.a) : layer.Color;
            target.a = mul > 0f ? c.a : paint.glow;
            return Color.Lerp(c, target, Mathf.Clamp01(cover));
        }

        private static bool Project(CharacterPaint paint, Dot dot, out Vector2 q)
        {
            switch (paint.view)
            {
                case "front": q = new Vector2(dot.P.x, dot.P.y); if (Mathf.Abs(dot.A) > 95f) return false; break;
                case "back": q = new Vector2(dot.P.x, dot.P.y); if (Mathf.Abs(dot.A) < 85f) return false; break;
                case "side": q = new Vector2(dot.P.z, dot.P.y); if (!paint.both && dot.A < 0f) return false; return true;
                case "top": q = new Vector2(dot.P.x, dot.P.z); if (Mathf.Abs(dot.A) > 95f) return false; break;
                default: q = new Vector2(dot.A, dot.V); break;
            }
            if (paint.both) q.x = Mathf.Abs(q.x);
            return true;
        }

        private static float Segment(Vector2 p, Vector2 a, Vector2 b)
        {
            var d = b - a;
            float t = d.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector2.Dot(p - a, d) / d.sqrMagnitude) : 0f;
            return Vector2.Distance(p, a + d * t);
        }

        private static float Polyline(float[] pts, Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 3 < pts.Length; i += 2)
                best = Mathf.Min(best, Segment(p, new Vector2(pts[i], pts[i + 1]), new Vector2(pts[i + 2], pts[i + 3])));
            return best;
        }

        private static float Polygon(float[] pts, Vector2 p)
        {
            int n = pts.Length / 2;
            float best = float.MaxValue;
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                var a = new Vector2(pts[2 * i], pts[2 * i + 1]);
                var b = new Vector2(pts[2 * j], pts[2 * j + 1]);
                best = Mathf.Min(best, Segment(p, a, b));
                if (a.y > p.y != b.y > p.y && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside ? -best : best;
        }

        private static float Hash(float n) { return Mathf.Repeat(Mathf.Sin(n * 127.1f + 11.7f) * 43758.5453f, 1f); }

        private static float Strands(float a, float v, float repeat)
        {
            float p = (a + 180f) / 360f * repeat + 0.35f * Mathf.Sin(v * 5f + a * 0.05f);
            float cell = Mathf.Floor(p);
            float h = Hash(cell), at = p - cell;
            float line = Mathf.Clamp01(1f - Mathf.Abs(at - 0.2f - 0.6f * h) / (0.05f + 0.09f * Hash(cell + 31f)));
            float from = 0.5f * Hash(cell + 7f);
            return line * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, from + 0.25f, v)) * (0.4f + 0.6f * h);
        }

        /// <summary>髪の光の輪。毛束ごとに長さと高さの違う細い光を並べ、上下の端をそろえない。</summary>
        private static float Halo(float a, float along, float[] span, float repeat, float soft)
        {
            float p = (a + 180f) / 360f * repeat;
            float cell = Mathf.Floor(p), at = 2f * (p - cell) - 1f;
            float h = Hash(cell + 3f);
            float half = 0.5f * Mathf.Abs(span[1] - span[0]) * (0.30f + 0.70f * h) * Mathf.Sqrt(Mathf.Max(0f, 1f - at * at));
            float middle = 0.5f * (span[0] + span[1]) + (Hash(cell + 17f) - 0.5f) * 0.22f * Mathf.Abs(span[1] - span[0]);
            return Mathf.Clamp01((half - Mathf.Abs(along - middle)) / (2f * soft) + 0.5f) * (h < 0.16f ? 0f : 1f);
        }

        /// <summary>帯の模様。横は形を repeat 回で一周、縦は帯の幅（v の範囲）を 0〜1 とする。</summary>
        private static float Pattern(CharacterPaint paint, float a, float along, Vector2 q, float texel, CharacterSurface surface)
        {
            var span = paint.h ?? paint.v;
            bool metres = paint.rel || paint.h != null;
            float across, bandWidth, u;
            if (paint.view != null)
            {
                // 平面の座標で書いた縦の帯。pts は [左, 右, 下, 上]
                across = Mathf.InverseLerp(paint.pts[0], paint.pts[1], q.x);
                bandWidth = paint.pts[1] - paint.pts[0];
                u = q.y / Mathf.Max(1e-3f, bandWidth) * paint.repeat;
            }
            else
            {
                across = Mathf.InverseLerp(span[0], span[1], along);
                bandWidth = Mathf.Abs(span[1] - span[0]) * (metres ? 1f : surface.Length);
                u = (a - surface.ArcFrom) / (surface.ArcTo - surface.ArcFrom) * paint.repeat;
            }
            float f = Mathf.Repeat(u, 1f);
            float w = paint.width / Mathf.Max(1e-3f, bandWidth);
            float soft = Mathf.Max(0.02f, texel / Mathf.Max(1e-3f, bandWidth));
            float Line(float distance) { return Mathf.Clamp01(0.5f - (distance - 0.5f * w) / soft); }
            switch (paint.name)
            {
                case "interlace":
                {
                    float s = 0.34f * Mathf.Sin(f * 2f * Mathf.PI);
                    float slope = Mathf.Sqrt(1f + 2f * Mathf.Cos(f * 2f * Mathf.PI) * Mathf.Cos(f * 2f * Mathf.PI));
                    float two = Mathf.Max(Line(Mathf.Abs(across - 0.5f - s) / slope), Line(Mathf.Abs(across - 0.5f + s) / slope));
                    float eye = Line(Mathf.Abs(new Vector2((Mathf.Repeat(u * 2f, 1f) - 0.5f) * 0.8f, across - 0.5f).magnitude - 0.1f));
                    return Mathf.Max(two, eye);
                }
                case "scroll":
                {
                    float flip = Mathf.Repeat(Mathf.Floor(u), 2f) < 1f ? 1f : -1f;
                    var p = new Vector2((f - 0.5f) * 1.1f, (across - 0.5f) * flip);
                    float r = p.magnitude, turn = Mathf.Atan2(p.y, p.x) / (2f * Mathf.PI) + 0.5f;
                    float spiral = Line(Mathf.Abs(Mathf.Repeat(r / 0.17f - turn, 1f) - 0.5f) * 0.17f) * (r < 0.36f ? 1f : 0f);
                    float stem = Line(Mathf.Abs(across - 0.5f - flip * 0.36f * Mathf.Cos((f - 0.5f) * Mathf.PI)) / 1.3f);
                    return Mathf.Max(spiral, stem);
                }
                case "crosses":
                    return Mathf.Max(Line(Mathf.Abs(f - across) * 0.7f), Line(Mathf.Abs(1f - f - across) * 0.7f));
                default:
                    return f < 0.5f ? 1f : 0f;
            }
        }

        /// <summary>顔。正面から見た m の座標で、目・眉・鼻・口を描く（部品化せず色だけ設定から受け取る）。</summary>
        private sealed class FaceColors
        {
            private readonly Color _eye, _lash, _brow, _mouth, _white, _blush;

            public FaceColors(Func<string, Color> colorOf)
            {
                _eye = colorOf("eye"); _lash = colorOf("lash"); _brow = colorOf("brow");
                _mouth = colorOf("mouth"); _white = colorOf("white"); _blush = colorOf("blush");
            }

            private static float Below(float distance, float texel) { return Mathf.Clamp01(0.5f - distance / texel); }

            private static Color Over(Color c, Color top, float cover) { top.a = 0f; return Color.Lerp(c, top, Mathf.Clamp01(cover)); }

            private static float Ellipse(float x, float y, float rx, float ry) { return (Mathf.Sqrt(x * x / (rx * rx) + y * y / (ry * ry)) - 1f) * Mathf.Min(rx, ry); }

            public Color Apply(Color c, Vector3 p, float a, float texel)
            {
                if (Mathf.Abs(a) > 90f) return c;
                float side = Mathf.Sign(p.x), x = Mathf.Abs(p.x), y = p.y;
                float bx = (x - 0.046f) / 0.017f, by = (y - 1.4275f) / 0.0085f;
                c = Over(c, _blush, 0.30f * Mathf.Exp(-bx * bx - by * by));

                const float cx = 0.0335f, cy = 1.4560f, hw = 0.0215f;
                float ex = (x - cx) / hw, ey = y - cy;
                float bend = Mathf.Clamp(ex, -1.35f, 1.35f);
                float up = 0.0158f * (1f - Mathf.Pow(Mathf.Min(1f, Mathf.Abs(bend + 0.05f)), 2.6f)) + 0.0022f * bend;
                float low = -0.0150f * (1f - Mathf.Pow(Mathf.Min(1f, Mathf.Abs(bend - 0.08f)), 2.4f)) + 0.0012f * bend;
                float inEye = Below(Mathf.Max(ey - up, low - ey), texel) * Below((Mathf.Abs(ex) - 1f) * hw, texel);
                if (inEye > 0f)
                {
                    var eye = Color.Lerp(_white, _white * 0.78f, Mathf.InverseLerp(up - 0.008f, up, ey));
                    float ix = x - cx + 0.0016f, iy = ey + 0.0004f;
                    float iris = Below(Ellipse(ix, iy, 0.0128f, 0.0163f), texel);
                    float t = Mathf.InverseLerp(0.013f, -0.014f, iy);
                    var tone = Color.Lerp(_eye * 0.30f, Color.Lerp(_eye, Color.white, 0.30f), t * t * 0.6f + t * 0.4f);
                    float rim = Below(-Ellipse(ix, iy, 0.0112f, 0.0147f), texel);
                    tone = Color.Lerp(tone, _eye * 0.28f, rim * 0.85f);
                    tone = Color.Lerp(tone, _eye * 0.14f, Below(Ellipse(ix, iy - 0.0004f, 0.0050f, 0.0078f), texel));
                    float glowBelow = Mathf.Exp(-Mathf.Pow(ix / 0.007f, 2f) - Mathf.Pow((iy + 0.0105f) / 0.0035f, 2f));
                    tone = Color.Lerp(tone, Color.Lerp(_eye, Color.white, 0.62f), glowBelow * 0.75f);
                    eye = Color.Lerp(eye, tone, iris);
                    float sx = side * ix;
                    float shine = Mathf.Max(Below(Ellipse(sx + 0.0045f, iy - 0.0066f, 0.0036f, 0.0044f), texel), Below(Ellipse(sx - 0.0050f, iy + 0.0072f, 0.0018f, 0.0022f), texel));
                    eye = Color.Lerp(eye, Color.white, shine);
                    c = Over(c, eye, inEye);
                }
                // 上まつげ：目尻へ向かって太くし、外へ少しはねる
                float lashUp = 0.0158f * (1f - Mathf.Pow(Mathf.Min(1.12f, Mathf.Abs(bend + 0.05f)), 2.6f)) + 0.0022f * bend;
                float thick = Mathf.Lerp(0.0016f, 0.0042f, Mathf.InverseLerp(-1f, 0.7f, ex)) * Mathf.Clamp01((1.24f - ex) / 0.3f) * Mathf.Clamp01((ex + 1.10f) / 0.18f);
                c = Over(c, _lash, Below(Mathf.Abs(ey - lashUp - 0.25f * thick) - 0.5f * thick, texel) * (ex > -1.12f && ex < 1.26f ? 1f : 0f));
                float lowThick = 0.0011f * Mathf.InverseLerp(-0.3f, 0.7f, ex) * Mathf.Clamp01((1.05f - ex) / 0.15f);
                if (lowThick > 0f) c = Over(c, _lash, 0.8f * Below(Mathf.Abs(ey - low) - lowThick, texel));
                float crease = Mathf.Abs(ey - lashUp - 0.0066f) - 0.0004f * Mathf.Clamp01(1.1f - Mathf.Abs(ex));
                c = Over(c, _lash, 0.45f * Below(crease, texel) * Mathf.Clamp01((0.95f - Mathf.Abs(ex)) * 4f));
                float along = Mathf.InverseLerp(0.014f, 0.055f, x);
                float brow = 1.4850f + 0.0052f * Mathf.Sin(along * 2.5f) - 0.0025f * along;
                c = Over(c, _brow, 0.9f * Below(Mathf.Abs(y - brow) - 0.0011f * Mathf.Clamp01(5f * along) * Mathf.Clamp01(3f * (1f - along)), texel) * (along > 0f && along < 1f ? 1f : 0f));
                c = Over(c, _mouth, 0.35f * Below(Ellipse(p.x - 0.0012f, y - 1.4205f, 0.0018f, 0.0009f), texel));
                float mouth = 1.3985f + 0.0011f * Mathf.Pow(x / 0.0085f, 2f);
                c = Over(c, _mouth, 0.9f * Below(Mathf.Abs(y - mouth) - 0.00055f, texel) * Mathf.Clamp01((0.0098f - x) / 0.002f));
                c = Over(c, _mouth, 0.16f * Below(Mathf.Abs(y - 1.3920f) - 0.0004f, texel) * Mathf.Clamp01((0.0045f - x) / 0.001f));
                return c;
            }
        }
    }
}
