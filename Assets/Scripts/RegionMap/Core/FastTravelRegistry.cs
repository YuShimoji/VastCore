using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    public enum FastTravelKind
    {
        Airship = 0,
        Camp = 1,
        DiscoveredDungeon = 2,
        DiscoveredSite = 3,
    }

    /// <summary>
    /// 2D探索画面と3D探索を統合するファストトラベル拠点。
    /// 飛空艇・野営地・発見済みダンジョン・発見済み探索地点を統一的に扱い、安全な着地座標（LandingMapX/Y）を提供する。
    /// </summary>
    public sealed class FastTravelPoint
    {
        public string Id;
        public FastTravelKind Kind;
        public string Title;
        public string Subtitle;
        public float MapX;
        public float MapY;
        public float LandingMapX;
        public float LandingMapY;
        public RegionSite Site;
        public RegionDungeon Dungeon;
        public bool IsDiscovered;
    }

    public static class FastTravelRegistry
    {
        public static List<FastTravelPoint> Build(
            RegionData region,
            ExplorationSession session,
            RegionExpedition expedition,
            bool hasShip,
            float shipX,
            float shipY)
        {
            var points = new List<FastTravelPoint>();
            if (region == null) return points;

            if (hasShip)
            {
                points.Add(new FastTravelPoint
                {
                    Id = "ship",
                    Kind = FastTravelKind.Airship,
                    Title = "飛空艇の停泊位置",
                    Subtitle = region.PlaceNameAtMap(shipX, shipY),
                    MapX = shipX,
                    MapY = shipY,
                    LandingMapX = shipX,
                    LandingMapY = shipY,
                    IsDiscovered = true,
                });
            }

            if (expedition != null && expedition.StartCamp != null)
            {
                ExpeditionCamp camp = expedition.StartCamp;
                points.Add(new FastTravelPoint
                {
                    Id = "start_camp",
                    Kind = FastTravelKind.Camp,
                    Title = camp.Name,
                    Subtitle = "出発野営地",
                    MapX = camp.MapX,
                    MapY = camp.MapY,
                    LandingMapX = camp.MapX,
                    LandingMapY = camp.MapY,
                    IsDiscovered = true,
                });
            }

            if (session != null)
            {
                for (int i = 0; i < region.Dungeons.Count; i++)
                {
                    RegionDungeon d = region.Dungeons[i];
                    if (!session.IsDungeonDiscovered(d.Id)) continue;
                    points.Add(new FastTravelPoint
                    {
                        Id = "dungeon_" + d.Id,
                        Kind = FastTravelKind.DiscoveredDungeon,
                        Title = d.Name,
                        Subtitle = RegionDungeonKinds.Label(d.Kind) + " Lv." + d.DepthTier,
                        MapX = d.MapX,
                        MapY = d.MapY,
                        LandingMapX = d.ApproachMapX,
                        LandingMapY = d.ApproachMapY,
                        Dungeon = d,
                        IsDiscovered = true,
                    });
                }

                for (int i = 0; i < session.Discovered.Count; i++)
                {
                    RegionSite s = session.Discovered[i];
                    points.Add(new FastTravelPoint
                    {
                        Id = "site_" + s.Id,
                        Kind = FastTravelKind.DiscoveredSite,
                        Title = s.Name,
                        Subtitle = RegionSiteKinds.Label(s.Kind),
                        MapX = s.MapX,
                        MapY = s.MapY,
                        LandingMapX = s.MapX,
                        LandingMapY = s.MapY,
                        Site = s,
                        IsDiscovered = true,
                    });
                }
            }

            return points;
        }
    }
}
