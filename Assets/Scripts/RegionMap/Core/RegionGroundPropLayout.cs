using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    internal enum RegionPropSite { Camp, Ruins, OldTrack, ServiceYard }

    internal readonly struct RegionPropAnchor
    {
        internal readonly RegionPropSite Site;
        internal readonly RegionPosition Position;
        internal readonly float Angle;

        internal RegionPropAnchor(RegionPropSite site, RegionPosition position, float angle = 0f)
        {
            Site = site;
            Position = position;
            Angle = angle;
        }
    }

    internal static class RegionGroundPropLayout
    {
        private readonly struct Item
        {
            internal readonly string Id, Variant;
            internal readonly float East, South, Yaw;

            internal Item(string id, string variant, float east, float south, float yaw = 0f)
            {
                Id = id;
                Variant = variant;
                East = east;
                South = south;
                Yaw = yaw;
            }
        }

        private static readonly Item[] Camp =
        {
            new Item("set_expedition_tent", "canvas_aframe_open", 0f, -1.7f),
            new Item("cnt_fabric_sack", "tied_upright_sack", -2.3f, .4f, 22f),
            new Item("cnt_fabric_sack", "open_rolled_top_sack", -1.7f, 1f, 305f),
            new Item("cnt_supply_pallet", "pallet_standard_intact", -3.6f, -1.2f, 12f),
            new Item("cnt_wood_crate", "framed_xbrace_1m", 2.4f, -2.2f, 15f),
            new Item("cnt_wood_barrel", "tipped_on_side_chocked", -3.3f, .55f, 48f),
            new Item("set_lantern_beacon", "iron_oil_lantern", 1.15f, 1.2f, 25f),
            new Item("set_work_table_bench", "rough_plank_table", 2.7f, -.25f, 344f),
            new Item("rub_wood_splinters", "shattered_crate_corner", -2.65f, 2.3f),
            new Item("exp_survey_marker", "ground_benchmark_plate", 3.3f, 2.8f),
        };

        private static readonly Item[] Ruins =
        {
            new Item("str_stone_stair_slab", "stair_chipped_settled", 0f, 1.62f, 180f),
            new Item("exp_stone_altar_pedestal", "stepped_plinth_altar", 0f, -1.25f),
            new Item("exp_carved_relief_stele", "tall_stele_intact", -2.3f, -.65f, 192f),
            new Item("exp_carved_relief_stele", "tall_stele_intact", 2.15f, -.90f, 169f),
            new Item("cnt_relic_chest", "banded_oak_chest", 2.3f, .75f, 30f),
        };

        private static readonly Item[] OldTrack =
        {
            new Item("mac_ore_cart_rail", "ore_cart_filled", 0f, 0f, 26f),
            new Item("rub_wood_splinters", "shattered_crate_corner", -.7f, -1.8f, 29f),
        };

        private static readonly Item[] ServiceYard =
        {
            new Item("cnt_metal_cargo_container", "iso_20ft_closed", -3.75f, 0f),
            new Item("str_scaffold_frame", "frame_bay_2m", 3.2f, .15f, 90f),
            new Item("str_utility_pole", "wooden_power_pole", 7.85f, 3.75f),
            new Item("mac_pipe_module", "valve_wheel_unit", 4.55f, 2.75f, 22f),
            new Item("mac_antenna_relay", "lattice_mast_4m", 1.1f, -3.25f),
            new Item("mac_solar_array", "single_frame_tilt", 6.15f, -3.6f, 192f),
            new Item("mac_field_generator", "open_cage_diesel_gen", 1.35f, 1.5f, 344f),
            new Item("cnt_steel_drum", "ribbed_200L_upright", -2f, 2.1f),
            new Item("str_metal_barricade", "damaged_chipped_barrier", .2f, 5.35f),
            new Item("rub_concrete_debris", "slab_with_rebar", 3.9f, 5.05f, 43f),
            new Item("rub_scrap_metal_pile", "corrugated_sheet_bent", 6.95f, 1.05f, 15f),
        };

        internal static List<RegionPropAnchor> Anchors(RegionData region, ExpeditionCamp camp)
        {
            var anchors = new List<RegionPropAnchor>();
            float metres = region.SizeKm * 1000f / RegionData.MapUnits;
            if (camp != null)
            {
                float east = camp.MapX * metres, south = camp.MapY * metres;
                anchors.Add(new RegionPropAnchor(RegionPropSite.Camp, new RegionPosition(east + 14f, south + 6f)));
                if (region.Development == null)
                    anchors.Add(new RegionPropAnchor(RegionPropSite.ServiceYard, new RegionPosition(east + 68f, south - 28f)));
            }

            foreach (RegionSite site in region.Sites)
            {
                if (site.Kind != RegionSiteKind.Ring && site.Kind != RegionSiteKind.Terrace &&
                    site.Kind != RegionSiteKind.Monolith) continue;
                if (site.Biome == RegionBiome.Ocean || site.Biome == RegionBiome.Lake || site.Biome == RegionBiome.River)
                    continue;
                // Dress the approaches. Leave the discovery location clear.
                float angle = RegionNoise.Hash01(site.Id, 69, unchecked((uint)region.Spec.Seed)) * (float)(Math.PI * 2);
                var position = new RegionPosition(site.MapX * metres + 27f * (float)Math.Cos(angle),
                    site.MapY * metres + 27f * (float)Math.Sin(angle));
                anchors.Add(new RegionPropAnchor(RegionPropSite.Ruins, position, angle));
                if (site.Kind == RegionSiteKind.Terrace)
                {
                    anchors.Add(new RegionPropAnchor(RegionPropSite.OldTrack,
                        new RegionPosition(site.MapX * metres + 51f, site.MapY * metres + 25f)));
                }
            }
            if (region.Development != null)
            {
                RegionDevelopmentFeature airport = region.Development.Airport;
                // This strip is outside the apron, runway, roof and access alignments.
                anchors.Add(new RegionPropAnchor(RegionPropSite.ServiceYard, airport.Offset(385f, 328f), airport.Angle));
            }
            return anchors;
        }

        internal static List<RegionPropInstance> Place(RegionChunkData chunk, IReadOnlyList<RegionPropAnchor> anchors,
            RegionPropCatalog catalog, RegionData region)
        {
            if (chunk.Id.Ring != RegionChunkRing.Near || catalog == null) return null;
            List<RegionPropInstance> result = null;
            foreach (RegionPropAnchor anchor in anchors)
            {
                float x = (float)(anchor.Position.X - chunk.MinEastM);
                float z = (float)(anchor.Position.Y - chunk.MinSouthM);
                if (x < 0f || z < 0f || x >= chunk.SizeMeters || z >= chunk.SizeMeters) continue;
                Item[] items = anchor.Site == RegionPropSite.Camp ? Camp : anchor.Site == RegionPropSite.Ruins ? Ruins
                    : anchor.Site == RegionPropSite.OldTrack ? OldTrack : ServiceYard;
                const float margin = 15f;
                if (chunk.SizeMeters < 2f * margin) continue;
                x = Math.Clamp(x, margin, chunk.SizeMeters - margin);
                z = Math.Clamp(z, margin, chunk.SizeMeters - margin);
                RegionDevelopment development = region.Development;
                bool airportYard = anchor.Site == RegionPropSite.ServiceYard && development != null;
                if (!FindFootprint(chunk, development, anchor, items, catalog, airportYard, ref x, ref z)) continue;

                result ??= new List<RegionPropInstance>();
                int group = unchecked((int)anchor.Position.X * 397 ^ (int)anchor.Position.Y);
                for (int i = 0; i < items.Length; i++)
                {
                    Item item = items[i];
                    if (!catalog.TryGetProp(item.Id, out RegionPropDefinition definition)) continue;
                    Offset(item, anchor.Angle, x, z, out float px, out float pz);
                    double e = chunk.MinEastM + px, s = chunk.MinSouthM + pz;
                    float y = chunk.HeightAt(e, s);
                    float dx = chunk.HeightAt(e + .5, s) - chunk.HeightAt(e - .5, s);
                    float dz = chunk.HeightAt(e, s + .5) - chunk.HeightAt(e, s - .5);
                    float slope = (float)(Math.Atan(Math.Sqrt(dx * dx + dz * dz)) * 180.0 / Math.PI);
                    float yaw = item.Yaw + anchor.Angle * (180f / (float)Math.PI);
                    RegionPropInstance instance = RegionPropPlacementSolver.ResolveSingle(definition,
                        unchecked((uint)region.Spec.Seed), group + i, px, y, pz, slope, -dx, -dz,
                        role: "GroundProp", scaleOverride: 1f, yawOverride: yaw,
                        biome: chunk.PrimaryBiome);
                    if (RigidBase(definition))
                    {
                        // Seat long feet on the low side of the small grade we accepted for this item.
                        instance.Y = Footing(chunk, px, pz, item, anchor.Angle, definition, airportYard, out _) - instance.EmbedDepthM;
                        instance.PitchDeg = 0f;
                        instance.RollDeg = 0f;
                    }
                    if (item.Id == "mac_solar_array") instance.TopDust *= .24f;
                    instance.MeshVariant = item.Variant;
                    instance.ClusterIndex = group;
                    instance.MemberIndex = i;
                    result.Add(instance);
                }
            }
            return result;
        }

        private static bool FindFootprint(RegionChunkData chunk, RegionDevelopment development, RegionPropAnchor anchor,
            Item[] items, RegionPropCatalog catalog, bool airportYard, ref float x, ref float z)
        {
            float best = float.PositiveInfinity, outX = x, outZ = z;
            for (int j = -4; j <= 4; j++)
            for (int i = -4; i <= 4; i++)
            {
                float trialX = x + i * 2.5f, trialZ = z + j * 2.5f;
                if (trialX < 11f || trialZ < 11f || trialX > chunk.SizeMeters - 11f || trialZ > chunk.SizeMeters - 11f)
                    continue;
                float grade = FootprintGrade(chunk, development, anchor, items, catalog, airportYard, trialX, trialZ);
                float score = grade + .009f * (Math.Abs(i) + Math.Abs(j));
                if (score >= best) continue;
                best = score;
                outX = trialX;
                outZ = trialZ;
            }
            if (float.IsPositiveInfinity(best)) return false;
            x = outX;
            z = outZ;
            return true;
        }

        private static float FootprintGrade(RegionChunkData chunk, RegionDevelopment development, RegionPropAnchor anchor,
            Item[] items, RegionPropCatalog catalog, bool airportYard, float x, float z)
        {
            // The airport texture tags the entire maintained strip as paved. Keep the yard off the
            // actual road geometry while allowing it on the service ground outside the apron and runway.
            if (airportYard)
            {
                var center = new RegionPosition((float)(chunk.MinEastM + x), (float)(chunk.MinSouthM + z));
                if (NearPath(center, development.AirportAccess, 32f) || NearPath(center, development.Highway, 52f))
                    return float.PositiveInfinity;
            }
            float grade = 0f;
            foreach (Item item in items)
            {
                if (!catalog.TryGetProp(item.Id, out RegionPropDefinition definition)) return float.PositiveInfinity;
                Offset(item, anchor.Angle, x, z, out float px, out float pz);
                double east = chunk.MinEastM + px, south = chunk.MinSouthM + pz;
                if (Blocked(chunk, px, pz, airportYard)) return float.PositiveInfinity;
                if (development != null)
                {
                    var position = new RegionPosition((float)east, (float)south);
                    foreach (RegionDevelopmentFeature feature in development.Features)
                        if (feature.Kind != RegionDevelopmentFeatureKind.AirportGround && feature.Contains(position))
                            return float.PositiveInfinity;
                }
                float slope = chunk.SlopeAt(east, south);
                if (slope > Math.Tan(definition.SpawningRules.MaxSlopeDeg * Math.PI / 180.0))
                    return float.PositiveInfinity;
                grade = Math.Max(grade, slope);
                if (!RigidBase(definition)) continue;
                float low = Footing(chunk, px, pz, item, anchor.Angle, definition, airportYard, out float high);
                if (high - low > .25f) return float.PositiveInfinity;
                grade = Math.Max(grade, (high - low) * .5f);
            }
            return grade;
        }

        private static bool RigidBase(RegionPropDefinition definition) =>
            definition.Id == "cnt_metal_cargo_container" || definition.Id == "str_scaffold_frame" ||
            definition.Id == "mac_ore_cart_rail" || definition.Id == "mac_solar_array";

        private static float Footing(RegionChunkData chunk, float x, float z, Item item, float angle,
            RegionPropDefinition definition, bool airportYard, out float high)
        {
            RegionPropDimensions size = definition.DimensionsM;
            double yaw = angle + item.Yaw * Math.PI / 180.0;
            float sin = (float)Math.Sin(yaw), cos = (float)Math.Cos(yaw);
            float low = chunk.HeightAt(chunk.MinEastM + x, chunk.MinSouthM + z);
            high = low;
            for (int dx = -1; dx <= 1; dx += 2)
            for (int dz = -1; dz <= 1; dz += 2)
            {
                float de = .46f * size.X * dx, ds = .46f * size.Z * dz;
                float px = x + de * cos - ds * sin, pz = z + de * sin + ds * cos;
                if (Blocked(chunk, px, pz, airportYard)) return float.NegativeInfinity;
                float y = chunk.HeightAt(chunk.MinEastM + px, chunk.MinSouthM + pz);
                low = Math.Min(low, y);
                high = Math.Max(high, y);
            }
            return low;
        }

        private static bool Blocked(RegionChunkData chunk, float x, float z, bool airportYard)
        {
            if (chunk.HeightAt(chunk.MinEastM + x, chunk.MinSouthM + z) < .2f) return true;
            float gx = x / chunk.CellMeters, gz = z / chunk.CellMeters;
            RegionData terrain = chunk.TerrainData;
            float Coverage(float[] samples) => samples == null ? 0f : RegionChunkData.SampleBilinear(samples, chunk.Resolution, gx, gz);
            return Coverage(terrain.LakeDepth) > .12f || Coverage(terrain.WaterCoverage) > .20f ||
                   (!airportYard && Coverage(terrain.StructureCoverage) > .25f);
        }

        private static bool NearPath(RegionPosition point, IReadOnlyList<RegionPosition> path, float margin)
        {
            for (int i = 1; i < path.Count; i++)
            {
                RegionPosition a = path[i - 1], b = path[i];
                if (point.X < Math.Min(a.X, b.X) - margin || point.X > Math.Max(a.X, b.X) + margin ||
                    point.Y < Math.Min(a.Y, b.Y) - margin || point.Y > Math.Max(a.Y, b.Y) + margin) continue;
                float x = point.X - a.X, y = point.Y - a.Y, dx = b.X - a.X, dy = b.Y - a.Y;
                float t = Math.Clamp((x * dx + y * dy) / Math.Max(1f, dx * dx + dy * dy), 0f, 1f);
                x -= t * dx;
                y -= t * dy;
                if (x * x + y * y < margin * margin) return true;
            }
            return false;
        }

        private static void Offset(Item item, float angle, float x, float z, out float east, out float south)
        {
            float sin = (float)Math.Sin(angle), cos = (float)Math.Cos(angle);
            east = x + item.East * cos - item.South * sin;
            south = z + item.East * sin + item.South * cos;
        }
    }
}
