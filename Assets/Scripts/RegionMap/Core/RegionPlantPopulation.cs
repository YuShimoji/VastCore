using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>Stable roots shared by different plant renderers. No camera, wind or save state.</summary>
    public readonly struct RegionPlantRoot
    {
        public readonly RegionEcologyInstance Instance;
        public readonly string LayerId, Role;
        public readonly float Moisture, Slope, Clump, Lean;

        public RegionPlantRoot(RegionEcologyInstance instance, RegionEcologyLayer layer, RegionGroundSample ground)
        {
            Instance = instance;
            LayerId = layer.Id;
            Role = layer.Role;
            Moisture = ground.Moisture;
            Slope = ground.Slope;
            Clump = RegionMeadowField.ClumpHeight((float)instance.East, (float)instance.South);
            Lean = RegionMeadowField.ClumpLean((float)instance.East, (float)instance.South);
        }
    }

    public static class RegionPlantPopulation
    {
        // Build once per extent. Presentation may simplify the plant but must not re-roll its position.
        public static RegionPlantRoot[] Build(IRegionGroundSampler ground, RegionBiomeEcologyProfile profile,
            double west, double north, double east, double south, uint seed)
        {
            var items = RegionEcologyScatter.Build(ground,profile,RegionChunkRing.Near,west,north,east,south,seed);
            var roots = new List<RegionPlantRoot>(items.Length);
            foreach (var item in items)
                if (ground.TrySample(item.East,item.South,out var sample))
                    roots.Add(new RegionPlantRoot(item,profile.Layers[item.Layer],sample));
            return roots.ToArray();
        }
    }
}
