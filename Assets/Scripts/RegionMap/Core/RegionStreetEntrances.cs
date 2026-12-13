using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>中心と向きは宅地側の既存舗装から取る。座標は地域の東・南の m。</summary>
    internal readonly struct RegionStreetFrontage
    {
        public readonly float X, Y, IntoX, IntoY, Width;

        public RegionStreetFrontage(float x, float y, float intoX, float intoY, float width)
        {
            X = x;
            Y = y;
            IntoX = intoX;
            IntoY = intoY;
            Width = width;
        }
    }

    /// <summary>R1の区画道路と既存の車寄せを、直線部の同じ縁石断面でつなぐ。</summary>
    internal sealed class RegionStreetEntrances
    {
        internal const float Wing = 1f;
        internal const float RampDepth = 1f;
        internal const float LoweredKerb = 0.032f;
        internal const float FootpathEdge = RegionStreetNetwork.KerbHeight + 0.02f;
        internal const float ApronEdgeWidth = 0.18f;
        internal const float ApronEdgeRun = 0.22f;
        private const float ApronEnd = 0.104f;
        private const float VergeLevel = 0.098f;

        internal readonly struct Entry
        {
            public readonly int Side;
            public readonly float Along, HalfWidth, Depth;

            public Entry(int side, float along, float halfWidth, float depth)
            {
                Side = side;
                Along = along;
                HalfWidth = halfWidth;
                Depth = depth;
            }

            public float CutAt(float along) => Math.Clamp((HalfWidth + Wing - Math.Abs(along - Along)) / Wing, 0f, 1f);

            public bool CoversApron(float along, float beyond, float margin) =>
                beyond >= RegionStreetNetwork.FootpathWidth - margin && beyond <= Depth + margin &&
                Math.Abs(along - Along) <= HalfWidth + margin;

            public float ApronHeight(float fromCenter, float beyond)
            {
                float progress = (beyond - RegionStreetNetwork.FootpathWidth) / (Depth - RegionStreetNetwork.FootpathWidth);
                float top = FootpathEdge + (ApronEnd - FootpathEdge) * progress;
                float edge = Math.Clamp((fromCenter - HalfWidth + ApronEdgeWidth) / ApronEdgeWidth, 0f, 1f);
                float run = Math.Clamp((beyond - RegionStreetNetwork.FootpathWidth) / ApronEdgeRun, 0f, 1f);
                return top + (VergeLevel - top) * run * edge;
            }
        }

        private readonly Dictionary<RegionStreetNetwork.Span, List<Entry>> _bySpan =
            new Dictionary<RegionStreetNetwork.Span, List<Entry>>();

        internal static RegionStreetEntrances Build(RegionStreetNetwork network, IReadOnlyList<RegionStreetFrontage> frontages,
            IReadOnlyList<RegionTownTree> trees)
        {
            if (frontages.Count == 0) return null;
            var result = new RegionStreetEntrances();
            foreach (RegionStreetFrontage frontage in frontages)
            {
                if (!network.TryMatchFrontage(frontage, out RegionStreetNetwork.Span span, out Entry entry)) continue;
                if (TreesBlockApron(span, entry, trees)) continue;
                if (!result._bySpan.TryGetValue(span, out List<Entry> entries))
                    result._bySpan[span] = entries = new List<Entry>();
                entries.Add(entry);
            }
            return result._bySpan.Count == 0 ? null : result;
        }

        internal IReadOnlyList<Entry> On(RegionStreetNetwork.Span span) =>
            _bySpan.TryGetValue(span, out List<Entry> entries) ? entries : Array.Empty<Entry>();

        // 家の側は元の歩道の勾配を使う。三角形の断面と接地の高さを同じ式にする。
        internal static float RampHeight(float beyond, float cut)
        {
            const float kerbTop = 0.15f;
            float original = RegionStreetNetwork.KerbHeight + 0.02f * Math.Clamp(
                (beyond - kerbTop) / (RegionStreetNetwork.FootpathWidth - kerbTop), 0f, 1f);
            float across = Math.Clamp((RampDepth - beyond) / (RampDepth - kerbTop), 0f, 1f);
            return original - (RegionStreetNetwork.KerbHeight - LoweredKerb) * cut * across;
        }

        internal bool TryHeight(RegionStreetNetwork.Span span, float along, float signedAcross, out float height)
        {
            height = 0f;
            if (!_bySpan.TryGetValue(span, out List<Entry> entries)) return false;
            int side = signedAcross < 0f ? -1 : 1;
            float beyond = Math.Abs(signedAcross) - span.Half;
            float cut = 0f;
            foreach (Entry entry in entries)
            {
                if (entry.Side != side) continue;
                if (beyond > RegionStreetNetwork.FootpathWidth && entry.CoversApron(along, beyond, 0f))
                {
                    height = entry.ApronHeight(Math.Abs(along - entry.Along), beyond);
                    return true;
                }
                cut = Math.Max(cut, entry.CutAt(along));
            }
            if (cut <= 0f || beyond <= 0f || beyond >= RampDepth) return false;
            height = beyond < 0.03f
                ? 0.02f + (RampHeight(0.03f, cut) - 0.02f) * (beyond / 0.03f)
                : RampHeight(beyond, cut);
            return true;
        }

        internal bool CoversApron(RegionStreetNetwork.Span span, float along, float signedAcross, float margin)
        {
            if (!_bySpan.TryGetValue(span, out List<Entry> entries)) return false;
            int side = signedAcross < 0f ? -1 : 1;
            float beyond = Math.Abs(signedAcross) - span.Half;
            foreach (Entry entry in entries)
                if (entry.Side == side && entry.CoversApron(along, beyond, margin)) return true;
            return false;
        }

        private static bool TreesBlockApron(RegionStreetNetwork.Span span, Entry entry, IReadOnlyList<RegionTownTree> trees)
        {
            foreach (RegionTownTree tree in trees)
            {
                float dx = tree.X - span.A.X, dy = tree.Y - span.A.Y;
                float along = dx * span.Ux + dy * span.Uy;
                float beyond = entry.Side * (-dx * span.Uy + dy * span.Ux) - span.Half;
                if (entry.CoversApron(along, beyond, 0.45f)) return true;
            }
            return false;
        }
    }
}
