using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>地域内に配置される進入可能なダンジョン・洞窟の種類。</summary>
    public enum RegionDungeonKind
    {
        CollapseCave = 0,
        CliffCavern = 1,
        CoastalGrotto = 2,
        MesaAlcove = 3,
    }

    /// <summary>
    /// 地域の崖や海岸段丘に自動配置される、3D探索で内部へ入れる洞窟・ダンジョンの登録情報。
    /// MapX/MapY が入口位置、ApproachMapX/ApproachMapY が入口前の安全に着地・接近できる位置。
    /// </summary>
    public sealed class RegionDungeon
    {
        public int Id;
        public RegionDungeonKind Kind;
        public string Name;
        public float MapX;
        public float MapY;
        public float ApproachMapX;
        public float ApproachMapY;
        public float ElevationMeters;
        public float EntranceYawDeg;
        public int LayoutSeed;
        public int AreaId;
        public int DepthTier;
        public string Summary;
    }

    public static class RegionDungeonKinds
    {
        public static string Label(RegionDungeonKind kind)
        {
            switch (kind)
            {
                case RegionDungeonKind.CollapseCave: return "崩落洞窟";
                case RegionDungeonKind.CliffCavern: return "断崖洞穴";
                case RegionDungeonKind.CoastalGrotto: return "海食洞";
                case RegionDungeonKind.MesaAlcove: return "岩棚アルコーブ";
                default: return "洞窟";
            }
        }
    }

    /// <summary>
    /// RegionData.Sites とは独立した決定論的乱数で、進入可能な洞窟・ダンジョンを地域へ配置する。
    /// 既存地点（RegionData.Sites）の座標・数・順序には一切影響を与えない。
    /// </summary>
    public static class RegionDungeonGenerator
    {
        private struct Candidate
        {
            public RegionDungeonKind Kind;
            public float MapX;
            public float MapY;
            public float ApproachMapX;
            public float ApproachMapY;
            public float Elevation;
            public float YawDeg;
            public float Score;
            public int AreaId;
        }

        public static void Populate(RegionData data)
        {
            if (data == null) return;
            data.Dungeons.Clear();

            int n = data.Resolution;
            if (n < 16) return;

            uint rng = unchecked((uint)data.Spec.Seed * 2654435761u ^ 0x51A7C4E3u);
            var candidates = new List<Candidate>(128);
            float cellMeters = data.CellMeters;
            int step = Math.Max(2, n / 64);

            for (int y = 3; y < n - 3; y += step)
            {
                for (int x = 3; x < n - 3; x += step)
                {
                    int idx = data.Index(x, y);
                    float h = data.Height[idx];
                    if (h <= 3f || data.LakeDepth[idx] > 0f) continue;

                    float slope = RegionGenerator.SlopeAt(data.Height, n, x, y, cellMeters);
                    RegionBiome biome = data.Biome[idx];
                    if (biome == RegionBiome.River || biome == RegionBiome.Lake || biome == RegionBiome.Ocean) continue;

                    float mx = data.MapXFromCell(idx);
                    float my = data.MapYFromCell(idx);

                    // 入口前の安全な立脚点（外向き・低勾配・陸地）を探す
                    if (!FindApproach(data, x, y, out float appX, out float appY, out float yawDeg, out float dropM)) continue;

                    RegionDungeonKind kind;
                    float score = slope * 25f + Math.Min(40f, dropM) * 0.6f;
                    if (h < 65f && NearOcean(data, x, y, 4))
                    {
                        kind = RegionDungeonKind.CoastalGrotto;
                        score += 18f;
                    }
                    else if (biome == RegionBiome.Desert || biome == RegionBiome.Savanna || (h > 140f && slope > 0.25f))
                    {
                        kind = RegionDungeonKind.MesaAlcove;
                        score += 12f;
                    }
                    else if (slope > 0.34f || dropM > 14f)
                    {
                        kind = RegionDungeonKind.CliffCavern;
                        score += 15f;
                    }
                    else
                    {
                        kind = RegionDungeonKind.CollapseCave;
                        score += 8f;
                    }

                    score += Next01(ref rng) * 3f;
                    candidates.Add(new Candidate
                    {
                        Kind = kind,
                        MapX = mx,
                        MapY = my,
                        ApproachMapX = appX,
                        ApproachMapY = appY,
                        Elevation = h,
                        YawDeg = yawDeg,
                        Score = score,
                        AreaId = data.Area[idx],
                    });
                }
            }

            // どの陸地でも最低 1 件は進入可能な洞窟を確保するための緩和パス
            if (candidates.Count == 0)
            {
                for (int y = 3; y < n - 3; y += Math.Max(1, step / 2))
                {
                    for (int x = 3; x < n - 3; x += Math.Max(1, step / 2))
                    {
                        int idx = data.Index(x, y);
                        float h = data.Height[idx];
                        if (h <= 2f || data.LakeDepth[idx] > 0f) continue;
                        float mx = data.MapXFromCell(idx);
                        float my = data.MapYFromCell(idx);
                        candidates.Add(new Candidate
                        {
                            Kind = RegionDungeonKind.CollapseCave,
                            MapX = mx,
                            MapY = my,
                            ApproachMapX = mx,
                            ApproachMapY = my,
                            Elevation = h,
                            YawDeg = Next01(ref rng) * 360f,
                            Score = h * 0.05f + Next01(ref rng),
                            AreaId = data.Area[idx],
                        });
                    }
                }
            }

            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));

            const float minSpacing = 11f;
            const int targetMax = 7;
            var picked = new List<Candidate>(targetMax);

            // 種類の多様性を保ちつつ距離を離して選出
            for (int pass = 0; pass < 2 && picked.Count < targetMax; pass++)
            {
                for (int i = 0; i < candidates.Count && picked.Count < targetMax; i++)
                {
                    Candidate c = candidates[i];
                    if (pass == 0 && HasKind(picked, c.Kind)) continue;
                    if (!FarEnough(picked, c.MapX, c.MapY, minSpacing)) continue;
                    picked.Add(c);
                }
            }

            for (int i = 0; i < picked.Count; i++)
            {
                Candidate c = picked[i];
                int id = i + 1;
                RegionArea area = data.AreaById(c.AreaId);
                string areaPrefix = area != null && !string.IsNullOrEmpty(area.Name)
                    ? area.Name + "の"
                    : data.PlaceNameAtMap(c.MapX, c.MapY) + "の";
                string kindLabel = RegionDungeonKinds.Label(c.Kind);
                string name = areaPrefix + kindLabel;
                // 同名重複を防ぐ
                for (int prev = 0; prev < data.Dungeons.Count; prev++)
                {
                    if (data.Dungeons[prev].Name == name)
                    {
                        name = name + "（第" + id + "入口）";
                        break;
                    }
                }

                int tier = 1 + (id % 3);
                int layoutSeed = unchecked((int)(rng ^ (uint)(id * 7919 + data.Spec.Seed * 131)));
                if (layoutSeed == 0) layoutSeed = id + 9;

                data.Dungeons.Add(new RegionDungeon
                {
                    Id = id,
                    Kind = c.Kind,
                    Name = name,
                    MapX = c.MapX,
                    MapY = c.MapY,
                    ApproachMapX = c.ApproachMapX,
                    ApproachMapY = c.ApproachMapY,
                    ElevationMeters = c.Elevation,
                    EntranceYawDeg = c.YawDeg,
                    LayoutSeed = layoutSeed,
                    AreaId = c.AreaId,
                    DepthTier = tier,
                    Summary = "進入可能な" + kindLabel + "（深さ Lv." + tier + "・標高 " + (int)Math.Round(c.Elevation) + " m）",
                });
            }
        }

        private static bool FindApproach(RegionData data, int cx, int cy, out float appX, out float appY, out float yawDeg, out float dropM)
        {
            appX = 0f;
            appY = 0f;
            yawDeg = 0f;
            dropM = 0f;

            int n = data.Resolution;
            float centerH = data.Height[data.Index(cx, cy)];
            float cellM = data.CellMeters;
            float bestScore = float.MinValue;
            bool found = false;

            // 8方位で最も低く立ちやすい隣接手前セルを選ぶ
            int[] dx = { 1, 1, 0, -1, -1, -1, 0, 1 };
            int[] dy = { 0, 1, 1, 1, 0, -1, -1, -1 };

            for (int dir = 0; dir < 8; dir++)
            {
                int nx = cx + dx[dir];
                int ny = cy + dy[dir];
                if (nx < 2 || nx >= n - 2 || ny < 2 || ny >= n - 2) continue;
                int ni = data.Index(nx, ny);
                float nh = data.Height[ni];
                if (nh <= 2f || data.LakeDepth[ni] > 0f) continue;

                float slope = RegionGenerator.SlopeAt(data.Height, n, nx, ny, cellM);
                if (slope > 0.65f) continue;

                float drop = Math.Max(0f, centerH - nh);
                float score = drop - slope * 18f;
                if (score > bestScore)
                {
                    bestScore = score;
                    dropM = drop;
                    // 入口とアプローチの中間寄り（確実に立脚でき、入口にも近い）
                    float mx = data.MapXFromCell(data.Index(cx, cy));
                    float my = data.MapYFromCell(data.Index(cx, cy));
                    float ax = data.MapXFromCell(ni);
                    float ay = data.MapYFromCell(ni);
                    appX = mx + (ax - mx) * 0.65f;
                    appY = my + (ay - my) * 0.65f;
                    // 入口がアプローチ方向を向く（+X east, -Z south in Unity world）
                    yawDeg = (float)(Math.Atan2(ax - mx, -(ay - my)) * 180.0 / Math.PI);
                    found = true;
                }
            }
            return found;
        }

        private static bool NearOcean(RegionData data, int cx, int cy, int radius)
        {
            int n = data.Resolution;
            for (int oy = -radius; oy <= radius; oy++)
            {
                for (int ox = -radius; ox <= radius; ox++)
                {
                    int x = cx + ox;
                    int y = cy + oy;
                    if (x < 0 || x >= n || y < 0 || y >= n) continue;
                    if (data.Height[data.Index(x, y)] <= 0f) return true;
                }
            }
            return false;
        }

        private static bool HasKind(List<Candidate> list, RegionDungeonKind kind)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Kind == kind) return true;
            return false;
        }

        private static bool FarEnough(List<Candidate> list, float x, float y, float minDist)
        {
            float minSq = minDist * minDist;
            for (int i = 0; i < list.Count; i++)
            {
                float dx = list[i].MapX - x;
                float dy = list[i].MapY - y;
                if (dx * dx + dy * dy < minSq) return false;
            }
            return true;
        }

        private static float Next01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 16777216f;
        }
    }
}
