using System.Collections.Generic;
using NUnit.Framework;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    public class RegionGameplayOverhaulTests
    {
        private static RegionData CreateRegion(int seed = 17)
        {
            return RegionGenerator.Generate(new RegionSpec
            {
                Seed = seed,
                Resolution = 128,
                ErosionIterations = 8,
                SiteCount = 10,
                NameStyle = RegionNameStyle.Systematic,
            });
        }

        [Test]
        public void DungeonGenerator_IsDeterministic_AndDoesNotMutateSites()
        {
            RegionData a = CreateRegion(23);
            RegionData b = CreateRegion(23);

            Assert.IsNotNull(a.Dungeons);
            Assert.GreaterOrEqual(a.Dungeons.Count, 1);
            Assert.AreEqual(a.Dungeons.Count, b.Dungeons.Count);
            Assert.AreEqual(a.Sites.Count, b.Sites.Count);

            for (int i = 0; i < a.Dungeons.Count; i++)
            {
                RegionDungeon da = a.Dungeons[i];
                RegionDungeon db = b.Dungeons[i];
                Assert.AreEqual(da.Id, db.Id);
                Assert.AreEqual(da.Kind, db.Kind);
                Assert.AreEqual(da.Name, db.Name);
                Assert.AreEqual(da.MapX, db.MapX, 0.0001f);
                Assert.AreEqual(da.MapY, db.MapY, 0.0001f);
                Assert.GreaterOrEqual(da.ApproachMapX, 0f);
                Assert.LessOrEqual(da.ApproachMapX, RegionData.MapUnits);
                Assert.GreaterOrEqual(da.ApproachMapY, 0f);
                Assert.LessOrEqual(da.ApproachMapY, RegionData.MapUnits);
            }
        }

        [Test]
        public void SessionAndExpedition_SyncAndPersistDungeonAndWorldDiscoveries()
        {
            RegionData data = CreateRegion(11);
            var session = new ExplorationSession(data);
            var expedition = new RegionExpedition(session);

            RegionSite site = data.Sites[0];
            RegionDungeon dungeon = data.Dungeons[0];

            Assert.IsTrue(session.DiscoverSiteDirectly(site));
            Assert.IsFalse(session.DiscoverSiteDirectly(site));
            Assert.IsTrue(session.IsDiscovered(site));

            Assert.IsTrue(session.DiscoverDungeon(dungeon.Id));
            Assert.IsFalse(session.DiscoverDungeon(dungeon.Id));
            Assert.IsTrue(session.IsDungeonDiscovered(dungeon.Id));

            ExpeditionReward reward = expedition.GrantWorldDiscoveryReward(site);
            Assert.IsNotNull(reward);
            expedition.SyncWithSession();

            List<int> savedSites = session.SaveDiscoveredIds();
            List<int> savedDungeons = session.SaveDiscoveredDungeonIds();
            int savedDays = expedition.DaysLeft;

            var restoredSession = new ExplorationSession(data);
            var restoredExpedition = new RegionExpedition(restoredSession);
            restoredSession.Restore(savedSites);
            restoredSession.RestoreDungeons(savedDungeons);
            restoredExpedition.SyncWithSession();
            restoredExpedition.RestoreState(savedDays);

            Assert.IsTrue(restoredSession.IsDiscovered(site));
            Assert.IsTrue(restoredSession.IsDungeonDiscovered(dungeon.Id));
            Assert.AreEqual(savedDays, restoredExpedition.DaysLeft);
        }

        [Test]
        public void FastTravelRegistry_IncludesAirshipCampAndDiscoveredEntriesOnly()
        {
            RegionData data = CreateRegion(31);
            var session = new ExplorationSession(data);
            var expedition = new RegionExpedition(session);

            List<FastTravelPoint> initial = FastTravelRegistry.Build(data, session, expedition, true, 52f, 48f);
            bool hasAirship = false;
            bool hasCamp = false;
            foreach (FastTravelPoint p in initial)
            {
                if (p.Kind == FastTravelKind.Airship) hasAirship = true;
                if (p.Kind == FastTravelKind.Camp) hasCamp = true;
                Assert.AreNotEqual(FastTravelKind.DiscoveredSite, p.Kind);
                Assert.AreNotEqual(FastTravelKind.DiscoveredDungeon, p.Kind);
            }
            Assert.IsTrue(hasAirship);
            Assert.IsTrue(hasCamp);

            session.DiscoverSiteDirectly(data.Sites[0]);
            session.DiscoverDungeon(data.Dungeons[0].Id);
            List<FastTravelPoint> populated = FastTravelRegistry.Build(data, session, expedition, true, 52f, 48f);

            bool hasSite = false;
            bool hasDungeon = false;
            foreach (FastTravelPoint p in populated)
            {
                if (p.Kind == FastTravelKind.DiscoveredSite && p.Site == data.Sites[0]) hasSite = true;
                if (p.Kind == FastTravelKind.DiscoveredDungeon && p.Dungeon == data.Dungeons[0])
                {
                    hasDungeon = true;
                    Assert.AreEqual(data.Dungeons[0].ApproachMapX, p.LandingMapX, 0.0001f);
                    Assert.AreEqual(data.Dungeons[0].ApproachMapY, p.LandingMapY, 0.0001f);
                }
            }
            Assert.IsTrue(hasSite);
            Assert.IsTrue(hasDungeon);
        }

        [Test]
        public void DroneAutopilot_ManualControlAndResumeAutopilotTransitionCleanly()
        {
            var pilot = new DroneAutopilot();
            pilot.Dispatch(0.0, 0.0, 120f, 300.0, 200.0);
            pilot.Step(0.1f, (e, s) => 50f);
            Assert.AreNotEqual(DroneFlightState.ManualHover, pilot.Telemetry.State);

            pilot.ManualControl(1f, 0.2f, 0.5f, 15f, true);
            pilot.Step(0.05f, (e, s) => 50f);
            Assert.AreEqual(DroneFlightState.ManualHover, pilot.Telemetry.State);

            pilot.ResumeAutopilot();
            pilot.Step(0.05f, (e, s) => 50f);
            Assert.AreNotEqual(DroneFlightState.ManualHover, pilot.Telemetry.State);
        }
    }
}
