using System;
using UnityEngine;

namespace Vastcore.RegionMap
{
    public sealed partial class RegionOrchardGrass
    {
        // Nominal dimensions describe the compact meadow. Preserve the relative
        // stature and density of the study, turf, thin and panicle growth habits.
        readonly struct Grass
        {
            public readonly float Height, Width, Bend, Spread, Dry, Panicles;
            public readonly int Tillers;
            public Grass(RegionPropRecipe recipe, int variant)
            {
                if (recipe.Family != "grass") throw new ArgumentException("Expected grass", nameof(recipe));
                var p = recipe.Resolve(variant).Parameters;
                float Read(string key, float fallback, float max = float.MaxValue)
                {
                    if (!p.TryGetValue(key, out double value)) return fallback;
                    if (value < 0 || value > max) throw new ArgumentOutOfRangeException(key);
                    return (float)value;
                }
                Height = Read("heightM", .6f) / .6f;
                Width = Read("bladeWidthM", .0063f) / .0063f;
                Spread = Read("spreadM", .2f) / .2f;
                Bend = Read("bend", 1);
                Dry = Read("dryRatio", .18f, 1);
                Panicles = Read("panicleRatio", .065f, 1);
                Tillers = Mathf.RoundToInt(Read("tillers", 54));
                if (Height <= 0 || Width <= 0 || Tillers < 1)
                    throw new ArgumentException("Grass needs positive height, width and tillers");
            }
            public int Count(int original) => Mathf.Max(1, Mathf.RoundToInt(original * (Tillers / 54f)));
            public int Heads(int original, int count) => Panicles == .065f
                ? Mathf.Min(original, count) : Mathf.RoundToInt(Panicles * count);
        }

        Grass? grass;
        GrassLod lod;

        public static Mesh BuildMeadow(uint seed, bool compact, bool sturdy, RegionPropRecipe recipe,
            int variant = 0, bool simplified = false)
        {
            var plant = new RegionOrchardGrass(seed, !compact) { revised = true, reinforced = sturdy };
            plant.Configure(recipe, variant, simplified);
            if (compact) plant.GrowCrown();
            else plant.GrowFromStudy();
            return plant.FinishGrass(seed);
        }

        public static Mesh BuildUnderstory(uint seed, bool low, bool tall, RegionPropRecipe recipe,
            int variant = 0, bool simplified = false)
        {
            var plant = new RegionOrchardGrass(seed, false);
            plant.Configure(recipe, variant, simplified);
            plant.Understory(low, tall);
            return plant.FinishGrass(seed);
        }

        void Configure(RegionPropRecipe recipe, int variant, bool simplified)
        {
            grass = new Grass(recipe, variant);
            if (!simplified) return;
            if (recipe.Lods.Count < 2) throw new ArgumentException("Missing grass LOD", nameof(recipe));
            var level = recipe.Lods[1];
            lod = new GrassLod((float)level.LeafKeep, (float)level.LeafScale);
        }

        Mesh FinishGrass(uint seed)
        {
            var plant = lod == null ? this : lod.Reduce(this);
            var mesh = plant.Bake(seed);
            // Authored tall or wide variants can exceed the old wind bounds.
            var bounds = mesh.bounds;
            foreach (var point in plant.vertices) bounds.Encapsulate(point);
            mesh.bounds = bounds;
            return mesh;
        }
    }
}
