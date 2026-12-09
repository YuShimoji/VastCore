using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 段9 P3：街路の小物（街灯・電柱・標識・ベンチ・ゴミ箱など）の位置を、街路の線と置き方の規則（<see cref="RegionStreetPropRules"/>）から出す。
    /// 地図には描かず、近景の 3D（View の RegionTownProps）だけが使う。位置は縁石から歩道側へ規則の距離だけ入った所で、
    /// 交わる街路の車道と歩道の上には置かない。
    /// </summary>
    internal sealed partial class RegionDevelopmentSiteRendering
    {
        // 交わる街路の歩道の外から測る（RegionStreetNetwork の歩道幅）
        private const float PropFootpath = RegionStreetNetwork.FootpathWidth;
        // 背後の街区を調べる点：歩道の外へこれだけ出た所
        private const float FrontageReach = 10f;
        // 別の小物とこれより近ければ置かない（規則の順に先の種類が勝つ。電柱と交差点の標識などが重ならないように）
        private const float PropSpacingMin = 1.2f;

        private struct Crossing
        {
            public float S, OtherHalf;
            public int Other;
        }

        private void StreetProps(RegionDevelopment plan, RegionStreetPropRules rules, List<RegionTownProp> output)
        {
            if (rules.Rules.Length == 0) return;
            var streets = new List<Road>();
            const float margin = 60f;
            foreach (Road road in _roads)
            {
                if (!road.Street || road.Highway) continue;
                float minX = Math.Min(road.A.X, road.B.X) - road.Width - margin, maxX = Math.Max(road.A.X, road.B.X) + road.Width + margin;
                float minY = Math.Min(road.A.Y, road.B.Y) - road.Width - margin, maxY = Math.Max(road.A.Y, road.B.Y) + road.Width + margin;
                if (maxX < _ownMinX || minX > _ownMaxX || maxY < _ownMinY || minY > _ownMaxY) continue;
                streets.Add(road);
            }
            if (streets.Count == 0) return;
            List<RegionDevelopmentFeature> blocks = BlocksNearOwn(plan, margin + FrontageReach + 120f);
            var crossings = new List<Crossing>();
            var taken = new Dictionary<long, List<int>>();
            var placed = new List<RegionTownProp>();
            for (int i = 0; i < streets.Count; i++)
            {
                Road road = streets[i];
                float dx = road.B.X - road.A.X, dy = road.B.Y - road.A.Y;
                float length = (float)Math.Sqrt(dx * dx + dy * dy);
                if (length < 4f) continue;
                float ux = dx / length, uy = dy / length;
                float half = road.Width * 0.5f;
                RegionStreetClass cls = RegionStreetPropRules.ClassOf(road.Width);
                uint roadKey = RegionNoise.Hash((int)road.A.X, (int)road.A.Y, _seed + 401u) ^ RegionNoise.Hash((int)road.B.X, (int)road.B.Y, _seed + 409u);
                Crossings(streets, i, ux, uy, length, crossings);

                for (int k = 0; k < rules.Rules.Length; k++)
                {
                    RegionStreetPropRule rule = rules.Rules[k];
                    if ((rule.Streets & cls) == 0) continue;
                    uint ruleKey = roadKey + (uint)k * 7919u;
                    if (rule.Mode == RegionStreetPropMode.Junction)
                    {
                        foreach (Crossing c in crossings)
                        {
                            // 交差点 1 つに 1 本：番号の小さい街路の側だけが置く
                            if (c.Other < i) continue;
                            uint key = ruleKey ^ RegionNoise.Hash((int)Math.Round(c.S), c.Other, _seed + 419u);
                            float reach = c.OtherHalf + PropFootpath + rule.Clearance;
                            float dir = Unit(key, 1) < 0.5f ? -1f : 1f;
                            if (c.S + dir * reach > length || c.S + dir * reach < 0f) dir = -dir;
                            float s = c.S + dir * reach;
                            if (s < 0f || s > length) continue;
                            int side = Unit(key, 2) < 0.5f ? -1 : 1;
                            Place(rule, k, key, road, ux, uy, half, s, side, blocks, crossings, placed, taken, skipCrossing: false);
                        }
                        continue;
                    }

                    for (int side = -1; side <= 1; side += 2)
                    {
                        if (rule.Sides == RegionStreetPropSides.One && side != (Unit(ruleKey, 3) < 0.5f ? -1 : 1)) continue;
                        float phase = rule.Phase + (rule.Sides == RegionStreetPropSides.Stagger && side > 0 ? rule.Spacing * 0.5f : 0f);
                        int index = 0;
                        for (float s0 = phase; s0 <= length; s0 += rule.Spacing, index++)
                        {
                            uint key = ruleKey + (uint)(index * 2 + (side > 0 ? 1 : 0)) * 613u;
                            float s = s0 + rule.Jitter * (Unit(key, 4) - 0.5f);
                            if (s < 0f || s > length) continue;
                            Place(rule, k, key, road, ux, uy, half, s, side, blocks, crossings, placed, taken, skipCrossing: true);
                        }
                    }
                }
            }
            output.AddRange(placed);
        }

        private void Place(RegionStreetPropRule rule, int kind, uint key, Road road, float ux, float uy, float half, float s, int side,
            List<RegionDevelopmentFeature> blocks, List<Crossing> crossings, List<RegionTownProp> placed, Dictionary<long, List<int>> taken,
            bool skipCrossing)
        {
            if (Unit(key, 5) >= rule.Chance) return;
            if (skipCrossing)
                foreach (Crossing c in crossings)
                    if (Math.Abs(s - c.S) < c.OtherHalf + PropFootpath + rule.Clearance) return;
            // 歩道側の法線（side = −1 は線の左、+1 は右。東・南の座標で (−uy, ux) が左）
            float nx = -uy * side, ny = ux * side;
            float distance = half + rule.Offset;
            float x = road.A.X + ux * s + nx * distance;
            float y = road.A.Y + uy * s + ny * distance;
            if (!Owns(x, y)) return;
            if (_water != null && Wet(x, y, 0.5f)) return;
            if (rule.Frontage != 0)
            {
                float reach = half + PropFootpath + FrontageReach;
                RegionBlockUse use = BlockUseAt(blocks, road.A.X + ux * s + nx * reach, road.A.Y + uy * s + ny * reach);
                if ((rule.Frontage & (1u << (int)use)) == 0) return;
            }
            int gx = (int)Math.Floor(x / PropSpacingMin), gy = (int)Math.Floor(y / PropSpacingMin);
            for (int cy = gy - 1; cy <= gy + 1; cy++)
            for (int cx = gx - 1; cx <= gx + 1; cx++)
            {
                if (!taken.TryGetValue(Cell(cx, cy), out List<int> near)) continue;
                foreach (int index in near)
                {
                    float ex = placed[index].X - x, ey = placed[index].Y - y;
                    if (ex * ex + ey * ey < PropSpacingMin * PropSpacingMin) return;
                }
            }
            if (!taken.TryGetValue(Cell(gx, gy), out List<int> cell)) taken[Cell(gx, gy)] = cell = new List<int>(2);
            cell.Add(placed.Count);
            placed.Add(new RegionTownProp
            {
                X = x, Y = y, Cos = -nx, Sin = -ny, Key = key, Kind = (ushort)kind,
                Heavy = Unit(key, 6) < rule.Heavy,
            });
        }

        private static long Cell(int x, int y) => ((long)x << 32) ^ (uint)y;

        /// <summary>街路 i と交わる（T 字で突き当たる・突き当てられるを含む）他の街路の、i の上の位置と相手の半幅。</summary>
        private static void Crossings(List<Road> streets, int i, float ux, float uy, float length, List<Crossing> output)
        {
            output.Clear();
            Road road = streets[i];
            for (int j = 0; j < streets.Count; j++)
            {
                if (j == i) continue;
                Road other = streets[j];
                float ox = other.B.X - other.A.X, oy = other.B.Y - other.A.Y;
                float denom = ux * oy - uy * ox;
                float otherLength = (float)Math.Sqrt(ox * ox + oy * oy);
                if (otherLength < 1f || Math.Abs(denom) < 0.05f * otherLength) continue;
                float wx = other.A.X - road.A.X, wy = other.A.Y - road.A.Y;
                float s = (wx * oy - wy * ox) / denom;
                float t = (wx * uy - wy * ux) / denom;
                float slackS = other.Width * 0.5f + 1f, slackT = (road.Width * 0.5f + 1f) / otherLength;
                if (s < -slackS || s > length + slackS || t < -slackT || t > 1f + slackT) continue;
                output.Add(new Crossing { S = s, OtherHalf = other.Width * 0.5f, Other = j });
            }
        }

        private List<RegionDevelopmentFeature> BlocksNearOwn(RegionDevelopment plan, float margin)
        {
            var list = new List<RegionDevelopmentFeature>();
            foreach (RegionDevelopmentFeature feature in plan.Features)
            {
                if (feature.Kind != RegionDevelopmentFeatureKind.Block) continue;
                float reach = (feature.LengthMeters + feature.WidthMeters) * 0.5f + margin;
                if (feature.Center.X + reach < _ownMinX || feature.Center.X - reach > _ownMaxX ||
                    feature.Center.Y + reach < _ownMinY || feature.Center.Y - reach > _ownMaxY) continue;
                list.Add(feature);
            }
            return list;
        }

        private static RegionBlockUse BlockUseAt(List<RegionDevelopmentFeature> blocks, float x, float y)
        {
            foreach (RegionDevelopmentFeature block in blocks)
            {
                ToLocal(MakeFrame(block.Center, block.Angle), x, y, out float u, out float v);
                if (Math.Abs(u) <= block.LengthMeters * 0.5f && Math.Abs(v) <= block.WidthMeters * 0.5f) return block.Use;
            }
            return RegionBlockUse.None;
        }
    }
}
