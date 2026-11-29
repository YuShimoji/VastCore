using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    public readonly struct RegionPosition
    {
        public readonly float X;
        public readonly float Y;

        public RegionPosition(float x, float y) { X = x; Y = y; }

        internal float DistanceTo(RegionPosition other)
        {
            float dx = other.X - X;
            float dy = other.Y - Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }

    public enum RegionDevelopmentFeatureKind { Block, Roof, AirportGround, Runway, Apron, RuralLot, RuralRoof }

    /// <summary>
    /// 街区の用途（段9 の4巡目、豪州・北米の地方都市の型）。
    /// MainStreet は目抜き通りに面した店の列、Shops は中心の周りの店と事務所、BigBox は大型店と駐車場。
    /// Park・School は 2 街区を合わせた敷地、Woodland は水辺の林の帯。
    /// </summary>
    public enum RegionBlockUse : byte { None, Houses, MainStreet, Shops, BigBox, Industrial, Park, School, Woodland }

    public readonly struct RegionDevelopmentFeature
    {
        public readonly RegionDevelopmentFeatureKind Kind;
        public readonly RegionPosition Center;
        public readonly float LengthMeters;
        public readonly float WidthMeters;
        public readonly float Angle;
        public readonly RegionBlockUse Use;

        internal RegionDevelopmentFeature(RegionDevelopmentFeatureKind kind, RegionPosition center, float length, float width, float angle,
            RegionBlockUse use = RegionBlockUse.None)
        {
            Kind = kind;
            Center = center;
            LengthMeters = length;
            WidthMeters = width;
            Angle = angle;
            Use = use;
        }

        internal RegionPosition Offset(float length, float width)
        {
            float sin = (float)Math.Sin(Angle);
            float cos = (float)Math.Cos(Angle);
            return new RegionPosition(Center.X + length * cos - width * sin, Center.Y + length * sin + width * cos);
        }

        internal bool Contains(RegionPosition point)
        {
            float x = point.X - Center.X;
            float y = point.Y - Center.Y;
            float sin = (float)Math.Sin(Angle);
            float cos = (float)Math.Cos(Angle);
            return Math.Abs(x * cos + y * sin) <= LengthMeters * 0.5f &&
                Math.Abs(y * cos - x * sin) <= WidthMeters * 0.5f;
        }
    }

    /// <summary>同じ地域・拡大窓で共有する配置。座標は地域北西端からのメートル。</summary>
    public sealed class RegionDevelopment
    {
        public RegionPosition PrimaryCity { get; }
        public RegionPosition SecondaryCity { get; }
        public RegionDevelopmentFeature Airport { get; }
        public RegionPosition RuralBuildings { get; }
        public IReadOnlyList<RegionPosition> Highway { get; }
        public IReadOnlyList<RegionPosition> AirportAccess { get; }
        public IReadOnlyList<(RegionPosition Start, RegionPosition End, float Width)> Streets { get; }
        public IReadOnlyList<RegionDevelopmentFeature> Features { get; }

        internal RegionDevelopment(RegionPosition primary, RegionPosition secondary, RegionDevelopmentFeature airport,
            RegionPosition rural, List<RegionPosition> highway, List<RegionPosition> access,
            List<(RegionPosition, RegionPosition, float)> streets, List<RegionDevelopmentFeature> features)
        {
            PrimaryCity = primary;
            SecondaryCity = secondary;
            Airport = airport;
            RuralBuildings = rural;
            Highway = highway.AsReadOnly();
            AirportAccess = access.AsReadOnly();
            Streets = streets.AsReadOnly();
            Features = features.AsReadOnly();
        }

        public IEnumerable<(string Name, RegionPosition Center)> Views()
        {
            yield return ("city-1", PrimaryCity);
            yield return ("city-2", SecondaryCity);
            yield return ("airport", Airport.Center);
            yield return ("rural", RuralBuildings);
        }
    }

    internal sealed class RegionDevelopmentBuilder
    {
        internal const float PrimaryRadius = 8600f;
        internal const float SecondaryRadius = 5500f;
        private const float HighwayReserve = 42f;
        private const float AccessReserve = 24f;
        private readonly RegionData _terrain;
        private readonly int _grid;
        private readonly float _step;
        private readonly float _river;
        private readonly uint _seed;

        private RegionDevelopmentBuilder(RegionData terrain)
        {
            _terrain = terrain;
            _grid = Math.Max(16, Math.Min(256, (int)Math.Ceiling(terrain.SizeKm)));
            _step = terrain.SizeKm * 1000f / _grid;
            _river = RegionGenerator.RiverThreshold(terrain);
            _seed = unchecked((uint)terrain.Spec.Seed * 2654435761u + 7829u);
        }

        internal static RegionDevelopment Build(RegionData terrain)
        {
            return new RegionDevelopmentBuilder(terrain).Build();
        }

        private RegionDevelopment Build()
        {
            var sites = new List<(int Node, float Score)>();
            for (int i = 0; i < _grid * _grid; i++)
            {
                RegionPosition point = Position(i);
                if (!Dry(point, false, out float height) || height > 900f) continue;
                int suitable = 0;
                for (int k = 0; k < 8; k++)
                {
                    double angle = k * Math.PI / 4;
                    var sample = new RegionPosition(point.X + 4200f * (float)Math.Cos(angle), point.Y + 4200f * (float)Math.Sin(angle));
                    if (Dry(sample, false, out float h) && Math.Abs(h - height) < 240f) suitable++;
                }
                if (suitable < 6) continue;
                float score = suitable * 14f - height * 0.06f + RegionNoise.Hash01(i, 0, _seed) * 8f;
                sites.Add((i, score));
            }
            sites.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Node.CompareTo(b.Node));

            var tried = new List<RegionPosition>();
            foreach (var first in sites)
            {
                RegionPosition primary = Position(first.Node);
                if (tried.Exists(p => p.DistanceTo(primary) < 12000f)) continue;
                tried.Add(primary);
                var partners = new List<RegionPosition>();
                foreach (var second in sites)
                {
                    RegionPosition secondary = Position(second.Node);
                    float distance = primary.DistanceTo(secondary);
                    if (distance < 30000f || distance > 95000f || partners.Exists(p => p.DistanceTo(secondary) < 10000f)) continue;
                    partners.Add(secondary);
                    List<RegionPosition> highway = Route(first.Node, second.Node, null);
                    if (highway != null && TryAirport(primary, secondary, highway, out var airport, out var access))
                    {
                        var features = new List<RegionDevelopmentFeature>();
                        var streets = new List<(RegionPosition, RegionPosition, float)>();
                        if (AddCity(features, streets, primary, PrimaryRadius, 0, highway, access) &&
                            AddCity(features, streets, secondary, SecondaryRadius, 1, highway, access) &&
                            AddRural(features, primary, secondary, airport, highway, access, out RegionPosition rural))
                        {
                            AddAirport(features, airport);
                            return new RegionDevelopment(primary, secondary, airport, rural, highway, access, streets, features);
                        }
                    }
                    if (partners.Count == 5) break;
                }
                if (tried.Count == 6) break;
            }
            return null;
        }

        private bool TryAirport(RegionPosition primary, RegionPosition secondary, List<RegionPosition> highway,
            out RegionDevelopmentFeature airport, out List<RegionPosition> access)
        {
            var candidates = new List<(RegionDevelopmentFeature Ground, int Join, float Score)>();
            for (int i = 0; i < _grid * _grid; i++)
            {
                RegionPosition p = Position(i);
                if (p.DistanceTo(primary) < PrimaryRadius + 2500f || p.DistanceTo(secondary) < SecondaryRadius + 2500f) continue;
                int join = Nearest(highway, p);
                float distance = p.DistanceTo(highway[join]);
                if (distance < 2800f || distance > 14000f || NearRoad(highway, p, 2400f)) continue;
                for (int direction = 0; direction < 4; direction++)
                {
                    var ground = new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.AirportGround, p, 4300f, 1050f,
                        direction * (float)Math.PI / 4f);
                    if (!DryFootprint(ground, 55f, 6, out float relief)) continue;
                    candidates.Add((ground, join, relief + distance * 0.0035f + p.DistanceTo(primary) * 0.00035f));
                }
            }
            // List.Sort is unstable, so preserve a deterministic order for equal-cost orientations and sites.
            candidates.Sort((a, b) =>
            {
                int score = a.Score.CompareTo(b.Score);
                if (score != 0) return score;
                int index = Node(a.Ground.Center).CompareTo(Node(b.Ground.Center));
                return index != 0 ? index : a.Ground.Angle.CompareTo(b.Ground.Angle);
            });
            for (int i = 0; i < Math.Min(24, candidates.Count); i++)
            {
                var candidate = candidates[i];
                int end = Node(candidate.Ground.Offset(0f, 1320f));
                access = Route(Node(highway[candidate.Join]), end, candidate.Ground);
                if (access == null) continue;
                RegionPosition entrance = candidate.Ground.Offset(0f, 470f);
                if (!RoadSegment(access[access.Count - 1], entrance, null, out _)) continue;
                access.Add(entrance);
                airport = candidate.Ground;
                return true;
            }
            airport = default;
            access = null;
            return false;
        }

        // 街区の寸法は豪州の地方都市の町割り（NSW の測量規則：街路の間隔 10 chains × 5 chains、街路の幅 1 chain = 20.1 m）。
        // 3巡目までの 570 m 格子（1 街区 506×480 m）は、実在の街区の数倍の大きさだった。
        internal const float BlockPitchU = 201.2f;
        internal const float BlockPitchV = 100.6f;
        internal const float StreetReserve = 20.1f;
        // 街路の車道の幅（m）。区画道路・集散路（約 800 m ごと）・目抜き通り
        private const float LocalStreet = 10f;
        private const float CollectorStreet = 14f;
        private const float MainStreetWidth = 20f;

        /// <summary>
        /// 1 つの町を置く。街区は 201×101 m の格子で、4×4 街区のまとまりごとに町に入るかを決める（町の縁が街路に沿う）。
        /// 中心を通る目抜き通りの両側は店、中心の周りは店と事務所、幹線の沿道は大型店と工場、水際は林の帯。
        /// 約 800 m 四方の近隣ごとに公園（楕円の運動場）を、1 つおきに学校を、どちらも 2 街区を合わせて置く。
        /// </summary>
        private bool AddCity(List<RegionDevelopmentFeature> features, List<(RegionPosition Start, RegionPosition End, float Width)> streets,
            RegionPosition center, float radius, int city,
            List<RegionPosition> highway, List<RegionPosition> access)
        {
            const float pu = BlockPitchU, pv = BlockPitchV;
            int ex = (int)Math.Ceiling(radius / pu) + 1;
            int ey = (int)Math.Ceiling(radius / pv) + 1;
            float angle = (RegionNoise.Hash01(city, 0, _seed) - 0.5f) * 1.15f;
            var grid = new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Block, center, 0f, 0f, angle);
            uint citySeed = _seed + (uint)city * 7919u;
            int mainHalf = city == 0 ? 5 : 3;
            int columns = 2 * ex + 1;
            var use = new RegionBlockUse[columns * (2 * ey + 1)];
            // 2 街区を合わせた敷地：下の街区が 1、上の街区が 2
            var pair = new byte[use.Length];
            int firstStreet = streets.Count;
            int firstFeature = features.Count;

            // 1. 町に入る街区。4×4 街区のまとまり（集散路で囲まれる）ごとに外形を決める
            for (int y = -ey; y <= ey; y++)
            for (int x = -ex; x <= ex; x++)
            {
                int gx = FloorDiv(x + 2, 4), gy = FloorDiv(y, 4);
                float cu = (gx * 4 - 0.5f) * pu, cv = (gy * 4 + 2f) * pv;
                float r = (float)Math.Sqrt(cu * cu + cv * cv) / radius;
                if (r > 0.82f + 0.24f * RegionNoise.Hash01(gx, gy, citySeed + 11u)) continue;
                RegionPosition p = CellCenter(x, y);
                var block = new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Block, p, pu - StreetReserve, pv - StreetReserve, angle);
                if (NearRoad(highway, p, HighwayReserve + 105f) || NearRoad(access, p, AccessReserve + 100f)) continue;
                if (!DryFootprint(block, 24f, 2, out _))
                {
                    // 川の氾濫原（川の流れの所だけが湿る）は、街路の無い川沿いの林の帯にする
                    if (DryFootprint(block, 24f, 2, out _, true)) use[Cell(x, y)] = RegionBlockUse.Woodland;
                    continue;
                }
                float radial = p.DistanceTo(center) / radius;
                RegionBlockUse kind = RegionBlockUse.Houses;
                if (WetNear(p, 160f)) kind = RegionBlockUse.Woodland;
                else if (y >= -2 && y <= 1 && Math.Abs(x) <= mainHalf + 2)
                    kind = (y == -1 || y == 0) && Math.Abs(x) <= mainHalf ? RegionBlockUse.MainStreet : RegionBlockUse.Shops;
                else if (radial > 0.18f && NearRoad(highway, p, 430f) &&
                         RegionNoise.Hash01(x, y, citySeed + 17u) < 0.7f)
                    kind = radial < 0.55f ? RegionBlockUse.BigBox : RegionBlockUse.Industrial;
                use[Cell(x, y)] = kind;
            }

            // 2. 近隣（4×8 街区、約 800 m 四方）ごとに公園を 1 つ、1 つおきに学校を置く
            for (int gn = FloorDiv(-ey, 8); gn <= FloorDiv(ey, 8); gn++)
            for (int gx = FloorDiv(-ex + 2, 4); gx <= FloorDiv(ex + 2, 4); gx++)
            {
                uint h = RegionNoise.Hash(gx, gn, citySeed + 29u);
                int px = gx * 4 - 2 + (int)(h % 4u), py = gn * 8 + 2 * (int)((h >> 2) % 4u);
                Pair(px, py, RegionBlockUse.Park);
                if (((gx + gn) & 1) != 0) continue;
                int sx = gx * 4 - 2 + (int)((h >> 4) % 4u), sy = gn * 8 + 2 * (int)((h >> 6) % 4u);
                if (sx == px && sy == py) sy = gn * 8 + (sy + 4) % 8;
                Pair(sx, sy, RegionBlockUse.School);
            }

            // 3. 街区（2 街区の敷地は 1 つ）
            for (int y = -ey; y <= ey; y++)
            for (int x = -ex; x <= ex; x++)
            {
                int i = Cell(x, y);
                if (use[i] == RegionBlockUse.None || pair[i] == 2) continue;
                bool merged = pair[i] == 1;
                RegionPosition p = merged ? grid.Offset(x * pu, (y + 1f) * pv) : CellCenter(x, y);
                features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Block, p,
                    pu - StreetReserve, (merged ? 2f : 1f) * pv - StreetReserve, angle, use[i]));
            }
            if (features.Count == firstFeature) return false;

            // 4. 街路。同じ線の上で続く辺を 1 本にまとめる（東西の線 v = j·pv、南北の線 u = (i − 0.5)·pu）
            for (int j = -ey; j <= ey + 1; j++)
            {
                float w = FloorMod(j, 8) == 0 ? CollectorStreet : LocalStreet;
                Line(-ex, ex, x =>
                    {
                        if (!Used(x, j - 1) && !Used(x, j)) return 0f;
                        if (Used(x, j - 1) && pair[Cell(x, j - 1)] == 1) return 0f;
                        return j == 0 && Math.Abs(x) <= mainHalf + 2 ? MainStreetWidth : w;
                    },
                    x => grid.Offset((x - 0.5f) * pu, j * pv));
            }
            for (int i = -ex; i <= ex + 1; i++)
            {
                float w = FloorMod(i, 4) == 2 ? CollectorStreet : LocalStreet;
                Line(-ey, ey, y => Used(i - 1, y) || Used(i, y) ? w : 0f, y => grid.Offset((i - 0.5f) * pu, y * pv));
            }

            // 5. 幹線の起点（町の中心）は目抜き通りの上にある。目抜き通りを中心で 2 本に分け、後ろの 1 本を中心から始める
            for (int k = firstStreet; k < streets.Count; k++)
            {
                var s = streets[k];
                if (s.Width != MainStreetWidth || DistanceToSegment(center, s.Start, s.End) > 1f ||
                    s.Start.DistanceTo(center) < 1f || s.End.DistanceTo(center) < 1f) continue;
                streets[k] = (s.Start, center, s.Width);
                streets.Add((center, s.End, s.Width));
                return true;
            }
            // 中心の街区が置けない地形では、従来どおり最寄りの街路の端から中心へつなぐ
            float bestDistance = 3100f;
            RegionPosition endpoint = default;
            for (int k = firstStreet; k < streets.Count; k++)
            {
                Consider(streets[k].Start);
                Consider(streets[k].End);
            }
            if (bestDistance >= 3100f) return false;
            streets.Add((center, endpoint, MainStreetWidth));
            return true;

            int Cell(int x, int y) => x + ex + (y + ey) * columns;
            bool Inside(int x, int y) => x >= -ex && x <= ex && y >= -ey && y <= ey;
            // 街路は林の帯の中を通さない（林の帯に接する辺は、反対側の街区が使う時だけ通す）
            bool Used(int x, int y) => Inside(x, y) && use[Cell(x, y)] != RegionBlockUse.None && use[Cell(x, y)] != RegionBlockUse.Woodland;
            RegionPosition CellCenter(int x, int y) => grid.Offset(x * pu, (y + 0.5f) * pv);

            void Pair(int x, int y, RegionBlockUse kind)
            {
                if (!Inside(x, y) || !Inside(x, y + 1)) return;
                int a = Cell(x, y), b = Cell(x, y + 1);
                if (use[a] != RegionBlockUse.Houses || use[b] != RegionBlockUse.Houses) return;
                use[a] = use[b] = kind;
                pair[a] = 1;
                pair[b] = 2;
            }

            // 線の上の辺 [k, k+1) を順に見て、幅が同じで地形を通れる辺を続けて 1 本にする
            void Line(int from, int to, Func<int, float> width, Func<int, RegionPosition> point)
            {
                int start = int.MinValue;
                float runWidth = 0f;
                for (int k = from; k <= to + 1; k++)
                {
                    float w = k <= to ? width(k) : 0f;
                    if (w > 0f && !RoadSegment(point(k), point(k + 1), null, out _)) w = 0f;
                    if (start != int.MinValue && w != runWidth)
                    {
                        streets.Add((point(start), point(k), runWidth));
                        start = int.MinValue;
                    }
                    if (start == int.MinValue && w > 0f)
                    {
                        start = k;
                        runWidth = w;
                    }
                }
            }

            void Consider(RegionPosition point)
            {
                float distance = point.DistanceTo(center);
                if (distance >= bestDistance || distance < 1f || !RoadSegment(center, point, null, out _)) return;
                bestDistance = distance;
                endpoint = point;
            }
        }

        /// <summary>点から distance m 以内に湖・川・海があるか（水辺の林の帯を置く街区）。</summary>
        private bool WetNear(RegionPosition p, float distance)
        {
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                var q = new RegionPosition(p.X + distance * (float)Math.Cos(a), p.Y + distance * (float)Math.Sin(a));
                if (!Dry(q, false, out _)) return true;
            }
            return false;
        }

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
        private static int FloorMod(int a, int b) => a - FloorDiv(a, b) * b;

        private static float DistanceToSegment(RegionPosition p, RegionPosition a, RegionPosition b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float t = RegionNoise.Clamp01(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(1f, dx * dx + dy * dy));
            return p.DistanceTo(new RegionPosition(a.X + dx * t, a.Y + dy * t));
        }

        private static void AddAirport(List<RegionDevelopmentFeature> features, RegionDevelopmentFeature ground)
        {
            features.Add(ground);
            features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Runway, ground.Offset(0f, -165f), 3550f, 85f, ground.Angle));
            features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Apron, ground.Offset(0f, 180f), 2100f, 240f, ground.Angle));
            features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Apron, ground.Offset(0f, 0f), 55f, 360f, ground.Angle));
            features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Apron, ground.Offset(0f, 461f), 560f, 115f, ground.Angle));
            features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Roof, ground.Offset(0f, 350f), 440f, 146f, ground.Angle));
            features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Roof, ground.Offset(-574f, 347f), 160f, 106f, ground.Angle));
            features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.Roof, ground.Offset(695f, 342f), 195f, 130f, ground.Angle));
        }

        private bool AddRural(List<RegionDevelopmentFeature> features, RegionPosition primary, RegionPosition secondary,
            RegionDevelopmentFeature airport, List<RegionPosition> highway, List<RegionPosition> access, out RegionPosition first)
        {
            first = default;
            int placed = 0;
            float nextCluster = 0f;
            for (int i = 1; i < highway.Count; i++)
            {
                RegionPosition a = highway[i - 1];
                RegionPosition b = highway[i];
                nextCluster -= a.DistanceTo(b);
                if (nextCluster > 0f || b.DistanceTo(primary) < PrimaryRadius + 1500f ||
                    b.DistanceTo(secondary) < SecondaryRadius + 1500f || b.DistanceTo(airport.Center) < 4300f) continue;
                float angle = (float)Math.Atan2(b.Y - a.Y, b.X - a.X);
                var neighborhood = new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.RuralLot, b, 0f, 0f, angle);
                int before = placed;
                for (int k = 0; k < 7; k++)
                {
                    float offset = (330f + 930f * RegionNoise.Hash01(i, k, _seed)) * (k % 2 == 0 ? 1f : -1f);
                    RegionPosition center = neighborhood.Offset((k - 3) * 235f, offset);
                    var lot = new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.RuralLot, center, 161f, 110f, angle);
                    if (!DryFootprint(lot, 13f, 2, out _) || NearRoad(highway, center, 135f) || NearRoad(access, center, 135f)) continue;
                    if (placed++ == 0) first = center;
                    features.Add(lot);
                    features.Add(new RegionDevelopmentFeature(RegionDevelopmentFeatureKind.RuralRoof, center, 68f, 45f, angle));
                }
                if (placed > before) nextCluster = 2840f;
            }
            return placed > 0;
        }

        private bool DryFootprint(RegionDevelopmentFeature feature, float maximumRelief, int steps, out float relief, bool allowRiver = false)
        {
            float low = float.MaxValue;
            float high = float.MinValue;
            for (int y = 0; y <= 2; y++)
            for (int x = 0; x <= steps; x++)
            {
                RegionPosition p = feature.Offset((x / (float)steps - 0.5f) * feature.LengthMeters, (y * 0.5f - 0.5f) * feature.WidthMeters);
                if (!Dry(p, allowRiver, out float height)) { relief = 0f; return false; }
                low = Math.Min(low, height);
                high = Math.Max(high, height);
            }
            relief = high - low;
            return relief <= maximumRelief;
        }

        private bool Dry(RegionPosition point, bool allowRiver, out float height)
        {
            int x = (int)(point.X / _terrain.CellMeters);
            int y = (int)(point.Y / _terrain.CellMeters);
            if (x < 0 || y < 0 || x >= _terrain.Resolution || y >= _terrain.Resolution) { height = 0f; return false; }
            int i = _terrain.Index(x, y);
            height = _terrain.Height[i];
            return height > 0f && _terrain.LakeDepth[i] <= 0f && (allowRiver || _terrain.Flow[i] <= _river);
        }

        private List<RegionPosition> Route(int start, int end, RegionDevelopmentFeature? exclusion)
        {
            var cost = new float[_grid * _grid];
            var parent = new int[cost.Length];
            for (int i = 0; i < cost.Length; i++) { cost[i] = float.PositiveInfinity; parent[i] = -1; }
            var pending = new SortedSet<(float Priority, int Node)>();
            cost[start] = 0f;
            RegionPosition goal = Position(end);
            pending.Add((Position(start).DistanceTo(goal), start));
            while (pending.Count != 0)
            {
                var next = pending.Min;
                pending.Remove(next);
                int i = next.Node;
                RegionPosition from = Position(i);
                if (next.Priority > cost[i] + from.DistanceTo(goal)) continue;
                if (i == end) return Outline(parent, end, exclusion);
                int x = i % _grid;
                int y = i / _grid;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= _grid || ny >= _grid) continue;
                    int j = nx + ny * _grid;
                    RegionPosition to = Position(j);
                    if (!RoadSegment(from, to, exclusion, out float edge)) continue;
                    float value = cost[i] + edge;
                    if (value >= cost[j]) continue;
                    cost[j] = value;
                    parent[j] = i;
                    pending.Add((value + to.DistanceTo(goal), j));
                }
            }
            return null;
        }

        private List<RegionPosition> Outline(int[] parent, int end, RegionDevelopmentFeature? exclusion)
        {
            var path = new List<RegionPosition>();
            for (int i = end; i >= 0; i = parent[i]) path.Add(Position(i));
            path.Reverse();
            var outline = new List<RegionPosition> { path[0] };
            for (int i = 0; i < path.Count - 1;)
            {
                int farthest = Math.Min(i + 3, path.Count - 1);
                while (farthest > i + 1 && !RoadSegment(path[i], path[farthest], exclusion, out _)) farthest--;
                i = farthest;
                outline.Add(path[i]);
            }
            return outline;
        }

        private bool RoadSegment(RegionPosition a, RegionPosition b, RegionDevelopmentFeature? exclusion, out float cost)
        {
            float length = a.DistanceTo(b);
            int steps = Math.Max(1, (int)Math.Ceiling(length / (_terrain.CellMeters * 0.5f)));
            float grade = 0f;
            float previous = 0f;
            int channels = 0;
            cost = 0f;
            for (int k = 0; k <= steps; k++)
            {
                float t = k / (float)steps;
                var p = new RegionPosition(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                if ((exclusion.HasValue && exclusion.Value.Contains(p)) || !Dry(p, true, out float h)) return false;
                if (k > 0) grade += Math.Abs(h - previous);
                previous = h;
                if (!Dry(p, false, out _)) channels++;
            }
            if (grade > length * 0.24f) return false;
            cost = length + grade * 14f + length * channels / (steps + 1) * 2.3f;
            return true;
        }

        private int Node(RegionPosition point)
        {
            int x = Math.Max(0, Math.Min(_grid - 1, (int)(point.X / _step)));
            int y = Math.Max(0, Math.Min(_grid - 1, (int)(point.Y / _step)));
            return x + y * _grid;
        }
        private RegionPosition Position(int node) => new RegionPosition((node % _grid + 0.5f) * _step, (node / _grid + 0.5f) * _step);

        private static int Nearest(List<RegionPosition> points, RegionPosition p)
        {
            int closest = 0;
            float distance = float.MaxValue;
            for (int i = 0; i < points.Count; i++)
            {
                float candidate = p.DistanceTo(points[i]);
                if (candidate >= distance) continue;
                distance = candidate;
                closest = i;
            }
            return closest;
        }

        private static bool NearRoad(List<RegionPosition> points, RegionPosition p, float distance)
        {
            for (int i = 1; i < points.Count; i++)
            {
                RegionPosition a = points[i - 1], b = points[i];
                if (p.X < Math.Min(a.X, b.X) - distance || p.X > Math.Max(a.X, b.X) + distance ||
                    p.Y < Math.Min(a.Y, b.Y) - distance || p.Y > Math.Max(a.Y, b.Y) + distance) continue;
                float dx = b.X - a.X, dy = b.Y - a.Y;
                float t = RegionNoise.Clamp01(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(1f, dx * dx + dy * dy));
                if (p.DistanceTo(new RegionPosition(a.X + dx * t, a.Y + dy * t)) < distance) return true;
            }
            return false;
        }
    }
}
