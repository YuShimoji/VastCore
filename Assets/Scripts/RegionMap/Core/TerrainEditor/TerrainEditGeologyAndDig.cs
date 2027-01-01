using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace Vastcore.RegionMap.TerrainEditor
{
    /// <summary>VTE-002 地形スカルプトのブラシモード。</summary>
    public enum TerrainSculptMode : byte
    {
        Raise = 0,
        Lower = 1,
        Smooth = 2,
        Terrace = 3,
    }

    /// <summary>近景・中景・遠景での岩棚輪郭の維持・消失・ずれを検出した診断結果。</summary>
    public sealed class TerrainEditLodContourReport
    {
        public double StartEastM;
        public double EndEastM;
        public double SouthM;
        public float NearPeakDeltaM;
        public float MidPeakDeltaM;
        public float FarPeakDeltaM;
        public float MidRetentionRatio;
        public float FarRetentionRatio;
        public float MidPeakShiftM;
        public float FarPeakShiftM;
        public float NearWidthM, MidWidthM, FarWidthM;
        public bool MidWidened, FarWidened;
        public float MaxNormalChange, MaxExposureChange;
        public bool MidFeatureLost;
        public bool FarFeatureLost;
        public List<RegionWorldPoint> SimplifiedContourPoints = new List<RegionWorldPoint>();
    }

    /// <summary>
    /// VTE-002: 地形ブラシ（隆起・掘下げ・平滑化・段丘）、線に沿う地質岩棚（走向・傾斜・割れ目・地質3種）、
    /// 表土・堆積・露出の連動評価、局所掘削（RegionDigVolume）接続、距離別輪郭検出を提供する。
    /// </summary>
    public static class TerrainEditGeologyAndDig
    {
        // Origin is in East/height/South metres. Use local vectors for triangle math.
        public readonly struct SupportHit
        {
            public readonly double EastM, SouthM, HeightM, DistanceM;
            public readonly TerrainEditSurfaceFace Face;
            public readonly string SupportId;
            public readonly int Revision;

            internal SupportHit(double east, double south, double height, double distance,
                TerrainEditSurfaceFace face, string supportId, int revision)
            {
                EastM = east;
                SouthM = south;
                HeightM = height;
                DistanceM = distance;
                Face = face;
                SupportId = supportId;
                Revision = revision;
            }
        }

        // Sample the first downward crossing. A dig patch replaces the height field
        // inside its bounds, so its ceiling cannot be mistaken for the floor.
        public static bool TryPickSurface(TerrainEditSession session, double east, double south, double height,
            Vector3 direction, double reach, out SupportHit hit, IReadOnlyList<RegionDigBrick> patch = null,
            double patchEast = 0, double patchSouth = 0, double patchSize = 0)
        {
            hit = default;
            if (!(direction.LengthSquared() > 1e-12f) || !(reach > 0 && reach <= 10000)) return false;
            direction = Vector3.Normalize(direction);
            double nearest = reach;
            bool found = false;
            if (patch != null)
            {
                if (!(patchSize > 0)) throw new ArgumentOutOfRangeException(nameof(patchSize));
                var origin = new Vector3((float)(east - patchEast), (float)height, (float)(south - patchSouth));
                foreach (var brick in patch)
                {
                    if (brick == null) continue;
                    Vector3 Vertex(int i) => new Vector3(brick.Positions[i*3], brick.Positions[i*3+1], brick.Positions[i*3+2]);
                    for (int i = 0; i < brick.Indices.Length; i += 3)
                    {
                        int a = brick.Indices[i], b = brick.Indices[i+1], c = brick.Indices[i+2];
                        Vector3 p = Vertex(a), ab = Vertex(b) - p, ac = Vertex(c) - p;
                        Vector3 cross = Vector3.Cross(direction, ac);
                        float det = Vector3.Dot(ab, cross);
                        if (Math.Abs(det) < 1e-8f) continue;
                        Vector3 delta = origin - p;
                        float u = Vector3.Dot(delta, cross) / det;
                        if (u < 0 || u > 1) continue;
                        Vector3 q = Vector3.Cross(delta, ab);
                        float v = Vector3.Dot(direction, q) / det;
                        if (v < 0 || u + v > 1) continue;
                        float t = Vector3.Dot(ac, q) / det;
                        if (t < 0 || t > nearest) continue;
                        float w = 1 - u - v;
                        float ny = w * brick.Normals[3*a+1] + u * brick.Normals[3*b+1] + v * brick.Normals[3*c+1];
                        float depth = w * brick.Depth[a] + u * brick.Depth[b] + v * brick.Depth[c];
                        var face = ClassifyDigFace(ny, depth);
                        var id = FormattableString.Invariant($"dig/{patchEast:R}/{patchSouth:R}/{brick.Index}/{i/3}");
                        hit = new SupportHit(east + t*direction.X, south + t*direction.Z, height + t*direction.Y,
                            t, face, id, session.Revision);
                        nearest = t;
                        found = true;
                    }
                }
            }
            double Gap(double t)
            {
                double e = east + t*direction.X, s = south + t*direction.Z;
                double extent = session.Document.Header.RegionSizeKm * 1000.0;
                if (e < 0 || s < 0 || e >= extent || s >= extent ||
                    (patch != null && e >= patchEast && e < patchEast + patchSize &&
                     s >= patchSouth && s < patchSouth + patchSize)) return double.NaN;
                return height + t*direction.Y - session.SampleAt(e, s).HeightM;
            }
            double previous = Gap(0);
            for (double start = 0; start < nearest; start += 0.5)
            {
                double end = Math.Min(start + 0.5, nearest);
                double current = Gap(end);
                if (previous >= 0 && current <= 0)
                {
                    for (int j = 0; j < 16; j++)
                    {
                        double mid = (start + end) * 0.5;
                        if (Gap(mid) > 0) start = mid;
                        else end = mid;
                    }
                    double e = east + end*direction.X, s = south + end*direction.Z;
                    var sample = session.SampleAt(e, s);
                    string id = FormattableString.Invariant($"terrain/{Math.Floor(e/2)}/{Math.Floor(s/2)}/{sample.SurfaceFace}");
                    hit = new SupportHit(e, s, sample.HeightM, end, sample.SurfaceFace, id, session.Revision);
                    return true;
                }
                previous = current;
            }
            return found;
        }

        /// <summary>線分 (ax,az)-(bx,bz) までの水平距離（m）と線分上のパラメータ t (0..1) を返す。</summary>
        public static double DistanceToSegment(
            double px, double pz, double ax, double az, double bx, double bz, out double t)
        {
            double dx = bx - ax;
            double dz = bz - az;
            double lenSq = dx * dx + dz * dz;
            if (lenSq <= 1e-12)
            {
                t = 0.0;
                double ex = px - ax, ez = pz - az;
                return Math.Sqrt(ex * ex + ez * ez);
            }
            t = ((px - ax) * dx + (pz - az) * dz) / lenSq;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            double cx = ax + dx * t;
            double cz = az + dz * t;
            double rx = px - cx;
            double rz = pz - cz;
            return Math.Sqrt(rx * rx + rz * rz);
        }

        /// <summary>
        /// 地形・地質コマンドの高度な評価（段丘・線分岩棚・走向傾斜・割れ目・地質3種重み・表土と岩屑の連動）。
        /// 境界外では厳密に 0 を返し、範囲外の変化を起こさない。
        /// </summary>
        public static void ApplyExtendedSurface(ref TerrainEditSample sample, TerrainEditCommand cmd, double baseWeight, float? neighborHeight = null)
        {
            if (baseWeight <= 0.0) return;

            if (cmd.Kind == TerrainEditOperationKind.Sculpt)
            {
                string mode = cmd.GetStringParam("sculptMode", "raise");
                float delta = (float)cmd.GetParam("deltaHeightM", 0.0);
                if (string.Equals(mode, "terrace", StringComparison.OrdinalIgnoreCase))
                {
                    float stepM = (float)Math.Max(0.25, cmd.GetParam("terraceStepM", 2.0));
                    float snapped = (float)Math.Round(sample.HeightM / stepM) * stepM;
                    float strength = (float)Math.Max(0.0, Math.Min(1.0, cmd.GetParam("strength", 0.85))) * (float)baseWeight;
                    float nextH = sample.HeightM + (snapped - sample.HeightM) * strength;
                    float dH = nextH - sample.HeightM;
                    sample.HeightM = nextH;
                    sample.BedrockM += dH;
                    sample.LastCommandId = cmd.CommandId;
                }
                else if (string.Equals(mode, "smooth", StringComparison.OrdinalIgnoreCase))
                {
                    float targetH = neighborHeight ?? throw new InvalidOperationException("Smooth requires neighboring samples");
                    float strength = (float)Math.Max(0.0, Math.Min(1.0, cmd.GetParam("strength", 0.5))) * (float)baseWeight;
                    float dH = (targetH - sample.HeightM) * strength;
                    sample.HeightM += dH;
                    sample.BedrockM += dH;
                    sample.LastCommandId = cmd.CommandId;
                }
                else
                {
                    float sign = string.Equals(mode, "lower", StringComparison.OrdinalIgnoreCase) && delta > 0f ? -1f : 1f;
                    float dH = sign * delta * (float)baseWeight;
                    sample.HeightM += dH;
                    sample.BedrockM += dH;
                    sample.LastCommandId = cmd.CommandId;
                }
                return;
            }

            if (cmd.Kind == TerrainEditOperationKind.GeologicalLedge)
            {
                double weight = baseWeight;
                if (cmd.Parameters.ContainsKey("startEastM") && cmd.Parameters.ContainsKey("endEastM"))
                {
                    double ax = cmd.GetParam("startEastM", cmd.Bounds.MinEastM);
                    double az = cmd.GetParam("startSouthM", cmd.Bounds.CenterSouthM);
                    double bx = cmd.GetParam("endEastM", cmd.Bounds.MaxEastM);
                    double bz = cmd.GetParam("endSouthM", cmd.Bounds.CenterSouthM);
                    double halfW = Math.Max(1.0, cmd.GetParam("halfWidthM", 6.0));
                    double dist = DistanceToSegment(sample.EastM, sample.SouthM, ax, az, bx, bz, out _);
                    if (dist >= halfW) return;
                    double u = 1.0 - dist / halfW;
                    double segW = u * u * (3.0 - 2.0 * u);
                    // 境界ガードのため bounds 減衰と乗算し、bounds 外で厳密 0 を維持
                    weight = segW * Math.Min(1.0, baseWeight * 2.0);
                }

                // 走向（strikeDeg）と傾斜（dipDeg）と割れ目（fractureSpacingM）
                double strikeRad = cmd.GetParam("strikeDeg", 0.0) * Math.PI / 180.0;
                double dipTan = Math.Tan(Math.Max(-45.0, Math.Min(45.0, cmd.GetParam("dipDeg", 6.0))) * Math.PI / 180.0);
                double relE = sample.EastM - cmd.Bounds.CenterEastM;
                double relS = sample.SouthM - cmd.Bounds.CenterSouthM;
                double acrossStrike = -relE * Math.Sin(strikeRad) + relS * Math.Cos(strikeRad);
                double alongStrike = relE * Math.Cos(strikeRad) + relS * Math.Sin(strikeRad);

                double fractureSpacing = Math.Max(1.5, cmd.GetParam("fractureSpacingM", 5.5));
                double fracturePhase = Math.Abs(Math.Sin(alongStrike * Math.PI / fractureSpacing));
                double fractureNotch = 1.0 - 0.18 * (1.0 - fracturePhase);

                float ledgeHeight = (float)((cmd.GetParam("ledgeHeightM", 1.5) + acrossStrike * dipTan * 0.25) * fractureNotch * weight);
                float soilStrip = (float)(cmd.GetParam("soilStripM", 0.85) * weight);
                float exposureBoost = (float)(cmd.GetParam("exposureBoost", 0.70) * weight);
                float skirtDebris = (float)(cmd.GetParam("skirtDebrisM", 0.35) * Math.Max(0.0, 1.0 - weight) * baseWeight);

                string mode = cmd.GetStringParam("ledgeMode", "coupled");
                if (mode == "exposure")
                {
                    sample.Exposure = RegionNoise.Clamp01(sample.Exposure + exposureBoost);
                    sample.LastCommandId = cmd.CommandId;
                    return;
                }
                // 地質3種の重み更新（指定がある場合のみ正規化してブレンド）
                if (mode == "coupled" && (cmd.Parameters.ContainsKey("lithologyLayered") ||
                    cmd.Parameters.ContainsKey("lithologyMassive") ||
                    cmd.Parameters.ContainsKey("lithologyFriable")))
                {
                    float w = (float)Math.Min(1.0, weight);
                    float m = (float)Math.Max(0.0, cmd.GetParam("lithologyMassive", sample.Lithology.Massive));
                    float l = (float)Math.Max(0.0, cmd.GetParam("lithologyLayered", sample.Lithology.Layered));
                    float f = (float)Math.Max(0.0, cmd.GetParam("lithologyFriable", sample.Lithology.Friable));
                    float sum = m + l + f;
                    if (sum > 1e-4f)
                    {
                        m /= sum; l /= sum; f /= sum;
                        // Massive rock keeps relief. Friable rock supplies the apron and retains moisture.
                        float resistance = m - f;
                        ledgeHeight *= 1 + w*(0.22f*resistance + 0.06f*l);
                        // Limit erosion by the locally available column before applying resistance.
                        // An absolute subtraction on a thin soil patch erased every material distinction.
                        float removable = Math.Min(sample.SoilM,Math.Max(0,soilStrip));
                        soilStrip = removable * (1 - w*(0.05f*m + 0.18f*l + 0.32f*f));
                        exposureBoost *= 1 + w*(0.12f*resistance - 0.06f*l);
                        skirtDebris += w*(0.18f*f + 0.05f*l);
                        sample.Lithology = new RegionLithologyWeights
                        {
                            Massive = sample.Lithology.Massive + (m - sample.Lithology.Massive) * w,
                            Layered = sample.Lithology.Layered + (l - sample.Lithology.Layered) * w,
                            Friable = sample.Lithology.Friable + (f - sample.Lithology.Friable) * w,
                        };
                    }
                }

                sample.BedrockM += ledgeHeight;
                if (mode == "shape")
                {
                    sample.HeightM += ledgeHeight;
                    sample.SurfaceFace = cmd.Face;
                    sample.LastCommandId = cmd.CommandId;
                    return;
                }
                sample.Wetness = RegionNoise.Clamp01(sample.Wetness * (1 - 0.28f * exposureBoost)
                    + (1 - sample.Wetness) * (0.35f * skirtDebris + 0.025f * sample.Lithology.Friable * (float)weight));
                sample.HeightM += ledgeHeight + skirtDebris * 0.4f;
                sample.SoilM = Math.Max(0f, sample.SoilM - soilStrip);
                sample.DebrisM = Math.Min(RegionSurfaceState.MaxDebrisMeters, sample.DebrisM + skirtDebris);
                sample.Exposure = RegionNoise.Clamp01(sample.Exposure + exposureBoost);

                sample.SurfaceFace = cmd.Face;
                sample.LastCommandId = cmd.CommandId;
            }
        }

        /// <summary>
        /// VTE-002: DigVolume 系の共通編集コマンドを既存の RegionDigEdit に変換し、
        /// VGS-025 の RegionDigVolume へ局所適用・再生・床/壁/天井の分類を行う。
        /// </summary>
        public static RegionDigEdit ToDigEdit(TerrainEditCommand cmd, float originEastM, float originSouthM, float defaultY)
        {
            if (cmd == null) throw new ArgumentNullException("cmd");
            float ax = (float)(cmd.GetParam("axEastM", cmd.Bounds.CenterEastM) - originEastM);
            float az = (float)(cmd.GetParam("azSouthM", cmd.Bounds.CenterSouthM) - originSouthM);
            float bx = (float)(cmd.GetParam("bxEastM", cmd.Bounds.CenterEastM) - originEastM);
            float bz = (float)(cmd.GetParam("bzSouthM", cmd.Bounds.CenterSouthM) - originSouthM);
            float ay = (float)cmd.GetParam("ayHeightM", defaultY);
            float by = (float)cmd.GetParam("byHeightM", defaultY);
            return new RegionDigEdit
            {
                Ax = ax,
                Ay = ay,
                Az = az,
                Bx = bx,
                By = by,
                Bz = bz,
                Radius = (float)Math.Max(0.5, cmd.GetParam("radiusM", 2.0)),
                Roughness = (float)Math.Max(0.0, cmd.GetParam("roughnessM", 0.15)),
                HasFloor = cmd.GetParam("hasFloor", 0.0) > 0.5,
                FloorY = (float)cmd.GetParam("floorY", defaultY - 1.0),
            };
        }

        /// <summary>RegionDigBrick の法線 Y 成分から床・壁・天井を分類する。</summary>
        public static TerrainEditSurfaceFace ClassifyDigFace(float normalY, float depthM)
        {
            if (depthM <= 1e-4f) return TerrainEditSurfaceFace.Ground;
            if (normalY < -0.45f) return TerrainEditSurfaceFace.Ceiling;
            if (normalY < 0.45f) return TerrainEditSurfaceFace.Wall;
            return TerrainEditSurfaceFace.Bedrock;
        }

        /// <summary>
        /// 近景（2 m）・中景（12 m）・遠景（46.5 m）の既定格子で岩棚断面をサンプリングし、
        /// 段の消失・広がり・ずれを検出し、VTE-004/005 向けの代表簡略輪郭を返す。
        /// </summary>
        public static TerrainEditLodContourReport AnalyzeLodContours(
            TerrainEditSession session, double startEastM, double endEastM, double southM)
        {
            if (session == null) throw new ArgumentNullException("session");
            double span = Math.Abs(endEastM - startEastM);
            int nearCount = Math.Max(4, (int)Math.Round(span / 2.0) + 1);
            int midCount = Math.Max(4, (int)Math.Round(span / 12.0) + 1);
            int farCount = Math.Max(4, (int)Math.Round(span / 46.5) + 1);

            var near = session.SampleCrossSection(startEastM, southM, endEastM, southM, nearCount);
            var mid = session.SampleCrossSection(startEastM, southM, endEastM, southM, midCount);
            var far = session.SampleCrossSection(startEastM, southM, endEastM, southM, farCount);

            FindPeakDelta(near, out float nearPeak, out double nearPeakEast);
            FindPeakDelta(mid, out float midPeak, out double midPeakEast);
            FindPeakDelta(far, out float farPeak, out double farPeakEast);

            float midRatio = nearPeak > 1e-4f ? midPeak / nearPeak : 1f;
            float farRatio = nearPeak > 1e-4f ? farPeak / nearPeak : 1f;

            var report = new TerrainEditLodContourReport
            {
                StartEastM = startEastM,
                EndEastM = endEastM,
                SouthM = southM,
                NearPeakDeltaM = nearPeak,
                MidPeakDeltaM = midPeak,
                FarPeakDeltaM = farPeak,
                MidRetentionRatio = midRatio,
                FarRetentionRatio = farRatio,
                MidPeakShiftM = (float)Math.Abs(midPeakEast - nearPeakEast),
                FarPeakShiftM = (float)Math.Abs(farPeakEast - nearPeakEast),
                MidFeatureLost = nearPeak > 0.25f && midRatio < 0.5f,
                FarFeatureLost = nearPeak > 0.25f && farRatio < 0.35f,
            };

            float Width(TerrainEditCrossSection sec, float peak)
            {
                if (peak < 0.01f) return 0;
                int count = sec.Samples.FindAll(v => Math.Abs(v.HeightDeltaM) >= peak*0.5f).Count;
                return (float)(count*span/(sec.Samples.Count-1));
            }
            report.NearWidthM = Width(near,nearPeak);
            report.MidWidthM = Width(mid,midPeak);
            report.FarWidthM = Width(far,farPeak);
            report.MidWidened = report.MidWidthM > report.NearWidthM*1.25f + 2;
            report.FarWidened = report.FarWidthM > report.NearWidthM*1.25f + 2;
            report.MidFeatureLost |= nearPeak > 0.25f && report.MidPeakShiftM > 6;
            report.FarFeatureLost |= nearPeak > 0.25f && report.FarPeakShiftM > 23.25;
            for (int i=1; i<near.Samples.Count; i++)
            {
                var p = near.Samples[i-1];
                var q = near.Samples[i];
                double dx = Math.Abs(q.EastM-p.EastM);
                double turn = Math.Atan2(q.HeightM-p.HeightM,dx) - Math.Atan2(q.BaseHeightM-p.BaseHeightM,dx);
                report.MaxNormalChange = Math.Max(report.MaxNormalChange,(float)Math.Abs(turn));
                report.MaxExposureChange = Math.Max(report.MaxExposureChange,
                    Math.Abs(q.Exposure-session.BaseSample(q.EastM,q.SouthM).Exposure));
            }

            // 代表簡略輪郭（変化量が閾値を超える近景頂点を間引いて返す）
            for (int i = 0; i < near.Samples.Count; i += 4)
            {
                var s = near.Samples[i];
                if (Math.Abs(s.HeightDeltaM) >= 0.15f)
                    report.SimplifiedContourPoints.Add(new RegionWorldPoint(s.EastM, s.HeightM, s.SouthM));
            }
            return report;
        }

        private static void FindPeakDelta(TerrainEditCrossSection sec, out float peak, out double peakEast)
        {
            peak = 0f;
            peakEast = sec.StartEastM;
            for (int i = 0; i < sec.Samples.Count; i++)
            {
                float d = Math.Abs(sec.Samples[i].HeightDeltaM);
                if (d > peak)
                {
                    peak = d;
                    peakEast = sec.Samples[i].EastM;
                }
            }
        }
    }
}
