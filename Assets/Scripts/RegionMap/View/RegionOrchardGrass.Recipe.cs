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

        // The Player's original Panicle uses the grass_meadow defaults. Keep
        // this path independent of editor asset paths and check both streams
        // against the authored recipe in EditMode.
        public static Mesh BuildMeadowPanicleLod(uint seed)
        {
            var plant = new RegionOrchardGrass(seed, false) { lod = new GrassLod(.18f, 5.55f) };
            plant.Understory(false, true);
            return plant.FinishGrass(seed);
        }

        public static Mesh BuildMeadowClump(uint seed) =>
            Clump(seed,.07f,.7f,.31f,.66f,new Color(.04f,.07f,.015f),new Color(.16f,.19f,.055f));

        // Low tuft between the panicles of the middle band.
        public static Mesh BuildMeadowTurf(uint seed) =>
            Clump(seed,.032f,.42f,.2f,.42f,new Color(.05f,.085f,.018f),new Color(.2f,.23f,.06f));

        static Mesh Clump(uint seed,float half,float tallest,float low,float high,Color dark,Color light)
        {
            var plant = new RegionOrchardGrass(seed, false);
            float phase = plant.Range(0, 6.28f);
            for (int i = 0; i < 4; i++)
            {
                float angle = phase + i * 2.4f;
                var foot = Axis(angle) * (i == 0 ? 0 : plant.Range(.19f, .39f));
                var hue = Color.Lerp(dark, light, plant.Range(0,1));
                for (int j = 0; j < 3; j++)
                {
                    var dir = Axis(angle + j * 2.094f + plant.Range(-.36f,.36f));
                    var across = Vector3.Cross(Up, dir);
                    float height = i == 0 && j == 0 ? tallest : plant.Range(low,high);
                    var tip = foot + Up * height + dir * plant.Range(.24f,.55f);
                    var knee = foot + Up * (.62f * height) + dir * .12f;
                    // Bent taper, two broad basal triangles and a pointed tip.
                    plant.Point(foot-across*half, hue*.8f, 0, 0, 2, false);
                    plant.Point(foot+across*half, hue*.8f, 1, 0, 2, false);
                    plant.Point(knee-across*(.8f*half), hue, 0, .62f, 2, false);
                    plant.Point(knee+across*(.8f*half), hue, 1, .62f, 2, true);
                    int next = plant.vertices.Count;
                    plant.Point(tip, hue, .5f, 1, 2, false);
                    plant.indices.Add(next-2);
                    plant.indices.Add(next);
                    plant.indices.Add(next-1);
                }
            }
            var mesh = plant.Bake(seed);
            mesh.bounds = new Bounds(Up*.35f, new Vector3(2.2f,1,2.2f));
            return mesh;
        }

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
