using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    // Reusable plant forms have a ground pivot and unit height. Crown/branch shape and
    // foliage density vary together, while a plant's site and overall size are set by the layout.
    internal sealed class RegionWoodlandGeometry
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Color32> colours = new List<Color32>();
        private readonly List<int> indices = new List<int>();
        private readonly List<Vector2> uv;

        public RegionWoodlandGeometry(bool hasGrassAtlas = false)
        {
            if (hasGrassAtlas) uv = new List<Vector2>();
        }

        public int TriangleCount => indices.Count / 3;

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colours);
            if (uv != null) mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            return mesh;
        }

        public void Append(RegionWoodlandGeometry form, Vector3 origin, float height, float yaw)
        {
            Quaternion rotation = Quaternion.Euler(0, yaw, 0);
            int start = vertices.Count;
            for (int i = 0; i < form.vertices.Count; i++)
                Add(origin + rotation * (form.vertices[i] * height), rotation * form.normals[i], form.colours[i]);
            foreach (int index in form.indices) indices.Add(index + start);
        }

        public int Add(Vector3 position, Vector3 normal, Color32 colour, Vector2 textureCoordinate = default)
        {
            int i = vertices.Count;
            vertices.Add(position);
            normals.Add(normal);
            colours.Add(colour);
            uv?.Add(textureCoordinate);
            return i;
        }

        public void Tri(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        public static RegionWoodlandGeometry Plant(RegionWoodlandForm form, int shape, bool detailed, bool fineLeaves = false,
            RegionWoodlandPreset preset = RegionWoodlandPreset.Forest)
        {
            var geometry = new RegionWoodlandGeometry();
            var rng = new System.Random(71 * (int)form + 1103 * shape + 509);
            bool rainforest = preset == RegionWoodlandPreset.Rainforest;
            bool broadFronds = rainforest && fineLeaves;
            switch (form)
            {
                case RegionWoodlandForm.Conifer:
                case RegionWoodlandForm.SpreadingTree:
                case RegionWoodlandForm.TallBroadleaf:
                    geometry.Tree(rng, form, shape, detailed, fineLeaves, rainforest, preset == RegionWoodlandPreset.NaturePark);
                    break;
                case RegionWoodlandForm.Shrub: geometry.Shrub(rng, fineLeaves, preset == RegionWoodlandPreset.NaturePark); break;
                case RegionWoodlandForm.Fern:
                    geometry.GroundPlant(rng, broadFronds ? 8 : detailed ? 7 : rainforest ? 3 : 4, true,
                        broadFronds ? 0.96f : 0.83f, detailed, broadFronds);
                    break;
                case RegionWoodlandForm.BroadleafHerb: geometry.GroundPlant(rng, detailed ? 10 : 6, false, 0.92f, detailed); break;
                case RegionWoodlandForm.Grass:
                    if (preset == RegionWoodlandPreset.NaturePark) geometry.MeadowGrass(rng, detailed);
                    else geometry.Grass(rng);
                    break;
                case RegionWoodlandForm.ShortGrass:
                    geometry.ShortGrass(rng, detailed);
                    break;
                case RegionWoodlandForm.FloorCover:
                    geometry.FloorMat(rng, shape, rainforest);
                    break;
            }
            return geometry;
        }

        private static float Range(System.Random rng, float low, float high) => Mathf.Lerp(low, high, (float)rng.NextDouble());
        private static Vector3 Compass(float angle) => new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        private static Color32 Tone(Color32 colour, float factor) => new Color32(
            (byte)Mathf.Min(255, colour.r * factor), (byte)Mathf.Min(255, colour.g * factor),
            (byte)Mathf.Min(255, colour.b * factor), colour.a);

        private void Tree(System.Random rng, RegionWoodlandForm form, int shape, bool detailed, bool fineLeaves, bool rainforest, bool park)
        {
            bool conifer = form == RegionWoodlandForm.Conifer;
            bool tall = form == RegionWoodlandForm.TallBroadleaf;
            bool lowCrown = rainforest && form == RegionWoodlandForm.SpreadingTree;
            var bark = tall ? new Color32(83, 68, 53, 255) : new Color32(97, 71, 51, 255);
            var leaf = conifer ? new Color32(52, 80, 56, 190) : tall ? new Color32(63, 96, 41, 190) : new Color32(85, 117, 60, 190);
            if (park) leaf = new Color32(81, 105, 46, 190);
            leaf = Tone(leaf, Range(rng, 0.83f, 1.17f));
            Vector3 lean = Compass(Range(rng, 0, 6.28f)) * Range(rng, 0.018f, tall ? 0.058f : 0.11f);
            float waist = conifer ? 0.45f : Range(rng, tall ? 0.51f : 0.36f, tall ? 0.72f : 0.61f);
            if (lowCrown) waist *= 0.86f;
            float rootRadius = Range(rng, 0.021f, tall ? 0.034f : 0.028f);
            Vector3 fork = lean * 0.54f + Vector3.up * waist;
            int crownSeed = rng.Next();
            Vector3 trunkBase = Vector3.down * 0.02f;
            Vector3 lowerTrunk = lean * 0.10f + Vector3.up * 0.17f;
            Tube(trunkBase, lowerTrunk, rootRadius, rootRadius * 0.66f, bark, detailed ? 8 : 5);
            Tube(lowerTrunk, fork, rootRadius * 0.66f, rootRadius * 0.43f, bark, detailed ? 8 : 5);
            Tube(fork, lean + Vector3.up * (conifer ? 0.99f : 0.89f), rootRadius * 0.43f, 0.0035f, bark, 5);
            if (detailed)
            {
                int roots = tall ? 6 : 4;
                for (int i = 0; i < roots; i++)
                {
                    Vector3 step = Compass(i * 6.283f / roots + Range(rng, -0.3f, 0.3f));
                    Vector3 tip = step * Range(rng, rootRadius * 1.5f, tall ? 0.092f : 0.060f) - Vector3.up * 0.035f;
                    Vector3 knee = tip * 0.35f + Vector3.up * 0.012f;
                    Tube(Vector3.up * (tall ? 0.12f : 0.042f), knee, rootRadius * 0.47f, rootRadius * 0.31f, bark, 5);
                    Tube(knee, tip, rootRadius * 0.31f, 0.0025f, bark, 5);
                }
            }

            var crown = new System.Random(crownSeed);
            if (conifer)
            {
                // Separate whorls and layered needle fans build dense conifer volume without sphere blobs.
                const int tiers = 8;
                for (int tier = 0; tier < tiers; tier++)
                {
                    float t = tier / (float)tiers;
                    float level = 0.27f + 0.69f * t + Range(crown, -0.015f, 0.015f);
                    float radius = (0.27f - 0.20f * t) * Range(crown, 0.78f, 1.12f);
                    Vector3 middle = level * (lean + Vector3.up);
                    var tierRng = new System.Random(crown.Next());
                    int branches = detailed ? 6 : 5;
                    for (int j = 0; j < branches; j++)
                    {
                        float a = (tier * 0.91f + j * 6.283f / branches) + Range(tierRng, -0.18f, 0.18f);
                        Vector3 direction = Compass(a);
                        Vector3 tip = middle + direction * radius - Vector3.up * Range(tierRng, 0.010f, 0.058f);
                        if (detailed) Tube(middle, tip, 0.0065f, 0.0015f, bark, 4);
                        Color32 branchColour = Tone(leaf, Range(tierRng, 0.78f, 1.15f) * (0.84f + 0.22f * t));
                        if (fineLeaves)
                        {
                            NeedleSprays(middle, tip, direction, radius, branchColour, tierRng);
                            continue;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            Vector3 c = Vector3.Lerp(middle, tip, 0.22f + k * 0.34f);
                            Vector3 s = Vector3.Cross(direction, Vector3.up) * radius * (0.48f - k * 0.10f);
                            Color32 fanTone = Tone(branchColour, 0.78f + 0.14f * k);
                            Leaf(c - direction * radius * 0.50f + Vector3.up * 0.028f, c + direction * radius * 0.56f - Vector3.up * 0.016f,
                                s, fanTone);
                        }
                    }
                }
                Vector3 apex = (lean + Vector3.up) * 0.95f;
                for (int k = 0; k < 6; k++)
                {
                    float a = k * 1.047f + 0.25f;
                    Vector3 dir = Compass(a);
                    Vector3 side = Compass(a + 1.57f);
                    float h = 0.048f + (k % 2) * 0.018f;
                    Leaf(apex - Vector3.up * 0.040f + dir * 0.008f, apex + Vector3.up * h + dir * 0.012f, side * 0.016f, Tone(leaf, 1.05f));
                }
                return;
            }

            const int boughs = 7;
            float spin = Range(crown, 0, 6.28f);
            float crownWidth = Range(crown, tall ? 0.17f : 0.24f, tall ? 0.27f : 0.35f);
            if (lowCrown) crownWidth *= 1.12f;
            bool carriesVines = tall ? shape % 3 == 0 : shape % 2 == 1;
            int vineBough = rainforest && fineLeaves && carriesVines ? crownSeed % 3 : -1;
            int detailedSprigs = rainforest ? lowCrown ? 8 : 11 : 18;
            for (int j = 0; j < boughs; j++)
            {
                var bough = new System.Random(crown.Next());
                if (!detailed && (j == 1 || j == 4)) continue;
                Vector3 radial = Compass(spin + j * 2.40f + Range(bough, -0.55f, 0.55f));
                float rise = Mathf.Pow((j + Range(bough, 0.1f, 0.65f)) / boughs, 0.69f);
                float branchHeight = Mathf.Lerp(Mathf.Max(lowCrown ? 0.49f : 0.58f, waist + 0.03f),
                    lowCrown ? 0.90f : 0.96f, rise);
                Vector3 knot = Vector3.Lerp(fork, lean + Vector3.up * 0.89f, 0.68f * rise);
                Vector3 tip = lean * branchHeight + Vector3.up * branchHeight + radial * crownWidth * (1.05f - 0.77f * rise);
                Vector3 elbow = Vector3.Lerp(knot, tip, 0.59f) - Vector3.up * Range(bough, 0.020f, 0.069f);
                Tube(knot, elbow, rootRadius * 0.33f, rootRadius * 0.19f, bark, 5);
                Tube(elbow, tip, rootRadius * 0.20f, 0.002f, bark, detailed ? 5 : 3);
                float spread = crownWidth * Range(bough, 0.49f, 0.71f);
                float crownHeight = park ? 0.73f : tall || lowCrown ? 0.60f : 0.87f;
                var scale = new Vector3(1.07f * spread, spread * crownHeight, spread);
                Color32 tint = Tone(leaf, Range(bough, 0.83f, 1.15f));
                if (park) ParkBoughLeaves(tip, scale, tint, bough, detailed, fineLeaves);
                else Foliage(tip, scale, tint, bough, detailed, fineLeaves, detailedSprigs);
                if (j == vineBough)
                {
                    ClimbingLiana(trunkBase, lowerTrunk, rootRadius, Vector3.Lerp(elbow, tip, 0.77f), radial, bough, tall);
                }
            }
            if (tall && detailed && !rainforest && rng.NextDouble() < 0.86)
            {
                Vector3 from = Vector3.zero;
                float end = waist + 0.06f;
                for (int i = 0; i <= 13; i++)
                {
                    float t = i / 13f;
                    float a = spin + t * 6.8f;
                    float groundToFork = Mathf.Min(waist, 0.04f + t * end);
                    Vector3 anchor = Vector3.Lerp(new Vector3(lean.x * 0.10f, 0.17f, lean.z * 0.10f), fork,
                        Mathf.InverseLerp(0.17f, waist, groundToFork));
                    anchor.y = groundToFork;
                    float radius = groundToFork <= 0.17f
                        ? Mathf.Lerp(rootRadius, rootRadius * 0.66f, groundToFork / 0.17f)
                        : Mathf.Lerp(rootRadius * 0.66f, rootRadius * 0.43f, Mathf.InverseLerp(0.17f, waist, groundToFork));
                    Vector3 p = anchor + Compass(a) * radius * 1.04f;
                    if (i > 0) Tube(from, p, 0.0034f, 0.0031f, bark, 4);
                    if ((i & 1) == 0) Leaf(p, p + Compass(a) * 0.038f + Vector3.up * 0.026f,
                        Compass(a + 1.57f) * 0.012f, leaf);
                    from = p;
                }
            }
        }

        private void ClimbingLiana(Vector3 trunkBase, Vector3 lowerTrunk, float trunkRadius, Vector3 branch,
            Vector3 outward, System.Random rng, bool tall)
        {
            Vector3 across = Vector3.Cross(outward, Vector3.up);
            var stem = new Color32(124, 106, 65, 255);
            var leaf = new Color32(100, 129, 58, 255);
            float thickness = tall ? 0.0019f : 0.0042f;
            float wrap = Range(rng, 0.9f, 1.45f) * (rng.Next(2) == 0 ? -1f : 1f);
            Vector3 previous = trunkBase + outward * (trunkRadius * 0.94f);
            const int barkSegments = 5;
            for (int i = 1; i <= barkSegments; i++)
            {
                float t = i / (float)barkSegments;
                float height = t * 0.58f;
                float turn = wrap * t;
                Vector3 direction = outward * Mathf.Cos(turn) + across * Mathf.Sin(turn);
                Vector3 contact = Vector3.Lerp(trunkBase, lowerTrunk, height)
                    + direction * (trunkRadius * Mathf.Lerp(0.94f, 0.66f, height));
                Tube(previous, contact, thickness, thickness, stem, 5);
                previous = contact;
            }

            // From the bark follow a bowed stem to a point inside the outer branch.
            Vector3 root = previous;
            Vector3 low = root + outward * Range(rng, 0.085f, 0.145f) + across * (0.065f * wrap)
                + Vector3.up * Range(rng, 0.025f, 0.059f);
            Vector3 high = branch + outward * 0.090f - across * (0.028f * wrap) - Vector3.up * Range(rng, 0.23f, 0.34f);
            const int segments = 12;
            for (int i = 1; i <= segments; i++)
            {
                float t = i / (float)segments, u = 1f - t;
                Vector3 node = root * (u * u * u) + low * (3f * u * u * t) + high * (3f * u * t * t) + branch * (t * t * t);
                float radius = Mathf.Lerp(thickness, thickness * 0.56f, t);
                Tube(previous, node, radius, radius * 0.96f, stem, 5);
                if (i < segments)
                {
                    Vector3 direction = (across * ((i & 1) == 0 ? -1f : 1f) + outward * 0.35f
                        + Vector3.up * Range(rng, -0.30f, 0.65f)).normalized;
                    float length = Range(rng, 0.017f, 0.031f) * (tall ? 1f : 1.65f);
                    BroadBlade(node, node + direction * length, Vector3.Cross(direction, Vector3.up) * (length * 0.34f),
                        Tone(leaf, Range(rng, 0.79f, 1.26f)), 0.38f);
                }
                previous = node;
            }
        }

        private void NeedleSprays(Vector3 branch, Vector3 tip, Vector3 forward, float radius, Color32 colour, System.Random rng)
        {
            Vector3 side = Vector3.Cross(forward, Vector3.up);
            for (int j = 0; j < 9; j++)
            {
                float phase = j / 9f;
                float sign = j % 2 == 0 ? -1f : 1f;
                Vector3 start = Vector3.Lerp(branch, tip, 0.16f + 0.90f * phase);
                Vector3 axis = (forward * 0.55f + side * sign * 0.83f + Vector3.up * Range(rng, -0.23f, 0.38f)).normalized;
                float length = radius * (0.38f - 0.17f * phase) * Range(rng, 0.87f, 1.20f);
                Vector3 cross = Vector3.Cross(axis, Vector3.up).normalized;
                Color32 twig = Tone(colour, Range(rng, 0.84f, 1.24f));
                BroadBlade(start, start + axis * length, cross * length * 0.23f, twig, 0.45f);
                for (int k = 0; k < 3; k++)
                {
                    Vector3 fork = start + axis * (length * (0.20f + 0.22f * k));
                    Vector3 leaf = (axis * 0.68f + cross * ((k & 1) == 0 ? -0.68f : 0.68f) + Vector3.up * 0.21f).normalized;
                    float span = length * (0.45f - 0.07f * k);
                    Leaf(fork, fork + leaf * span, Vector3.Cross(leaf, Vector3.up).normalized * span * 0.22f, Tone(twig, 1.07f));
                }
            }
        }

        private void Foliage(Vector3 centre, Vector3 scale, Color32 colour, System.Random rng, bool detailed, bool fineLeaves,
            int detailedSprigs = 18)
        {
            if (fineLeaves)
            {
                // Layered leafy sprigs with inner/lower crown occlusion replace the exposed sphere blob.
                BroadleafSprigs(centre, scale * 0.90f, Tone(colour, 0.96f), rng, detailed ? detailedSprigs : 10);
                BroadleafSprigs(centre - Vector3.up * (scale.y * 0.14f), scale * 0.56f, Tone(colour, 0.68f), rng, detailed ? 7 : 4);
                return;
            }
            int count = detailed ? 42 : 16;
            for (int i = 0; i < count; i++)
            {
                float a = i * 2.40f;
                float y = Range(rng, -0.62f, 0.83f);
                Vector3 d = Compass(a);
                float radial = Range(rng, 0.28f, 1.05f);
                Vector3 p = centre + Vector3.Scale(scale, new Vector3(d.x, y, d.z)) * radial;
                Vector3 w = Compass(a + 1.57f) * scale.x * Range(rng, 0.24f, 0.46f);
                float ao = Mathf.Lerp(0.68f, 1.14f, Mathf.Clamp01(0.45f * (y + 0.62f) / 1.45f + 0.55f * radial));
                Leaf(p - d * scale.x * 0.34f, p + d * scale.x * 0.56f + Vector3.up * scale.y * Range(rng, -0.3f, 0.5f),
                    w, Tone(colour, ao * Range(rng, 0.86f, 1.12f)));
            }
        }

        private void ParkBoughLeaves(Vector3 centre, Vector3 scale, Color32 colour, System.Random rng,
            bool detailed, bool fineLeaves)
        {
            int clusters = detailed ? 5 : 2;
            int leaves = fineLeaves ? 15 : detailed ? 9 : 5;
            float spin = Range(rng, 0f, 6.28f);
            for (int cluster = 0; cluster < clusters; cluster++)
            {
                float angle = spin + cluster * (detailed ? 2.40f : 3.10f);
                Vector3 outward = Compass(angle);
                Vector3 offset = outward * Range(rng, 0.42f, 0.70f) + Vector3.up * Range(rng, -0.53f, 0.62f);
                Vector3 sprig = centre + Vector3.Scale(scale, offset);
                float size = detailed ? Range(rng, 0.46f, 0.60f) : Range(rng, 0.59f, 0.78f);
                Vector3 spread = scale * size;
                Color32 tint = Tone(colour, Range(rng, 0.86f, 1.15f) * (1f + offset.y * 0.17f));
                if (fineLeaves)
                    Tube(centre, sprig, scale.x * 0.027f, scale.x * 0.010f, new Color32(87, 70, 49, 255), 3);
                // Small inner masses hold the distant silhouette. Near the trail, individual
                // leaves cover their edges and leave gaps between the branches.
                Blob(sprig, spread * (fineLeaves ? 0.40f : 0.76f), Tone(tint, 0.88f), rng, detailed ? 7 : 5, detailed ? 3 : 2);
                for (int i = 0; i < leaves; i++)
                {
                    float y = 1f - 2f * (i + 0.5f) / leaves;
                    Vector3 radial = Compass(angle + i * 2.40f + Range(rng, -0.28f, 0.28f));
                    Vector3 direction = radial * Mathf.Sqrt(1f - y * y) + Vector3.up * y;
                    Vector3 root = sprig + Vector3.Scale(spread, direction) * Range(rng, 0.35f, 0.69f);
                    Vector3 axis = (radial * 0.74f + outward * 0.38f + Vector3.up * (0.18f + 0.54f * y)).normalized;
                    float length = spread.x * Range(rng, 0.51f, 0.86f);
                    Vector3 tip = root + axis * length;
                    Vector3 width = (Vector3.Cross(axis, Vector3.up).normalized + Vector3.up * Range(rng, -0.34f, 0.30f)) *
                        (length * Range(rng, 0.28f, 0.42f));
                    Color32 leaf = Tone(tint, Range(rng, 0.87f, 1.21f));
                    if (fineLeaves) BroadBlade(root, tip, width, leaf, 0.40f);
                    else Leaf(root, tip, width, leaf);
                }
            }
        }

        private void BroadleafSprigs(Vector3 centre, Vector3 scale, Color32 colour, System.Random rng, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float up = 1f - 2f * (i + 0.5f) / count;
                Vector3 radial = Compass(i * 2.40f + Range(rng, -0.24f, 0.24f));
                Vector3 direction = radial * Mathf.Sqrt(1f - up * up) + Vector3.up * up;
                Vector3 radius = Vector3.Scale(direction, scale);
                Vector3 start = centre + radius * Range(rng, 0.50f, 0.70f);
                Vector3 axis = (direction + Vector3.up * 0.22f).normalized;
                Vector3 side = Vector3.Cross(axis, Vector3.up).normalized;
                float stem = radius.magnitude * Range(rng, 0.36f, 0.50f);
                Color32 tint = Tone(colour, Range(rng, 0.84f, 1.24f));
                Tube(start - axis * stem * 0.35f, start + axis * stem, scale.x * 0.016f, scale.x * 0.005f,
                    Tone(tint, 0.58f), 3);
                for (int j = 0; j < 6; j++)
                {
                    float sign = (j & 1) == 0 ? -1f : 1f;
                    Vector3 node = start + axis * (stem * (0.18f + 0.14f * j));
                    Vector3 leaf = (axis * 0.73f + side * sign * 0.67f + Vector3.up * Range(rng, -0.34f, 0.30f)).normalized;
                    Vector3 cross = Vector3.Cross(leaf, Vector3.up).normalized + Vector3.up * Range(rng, -0.36f, 0.36f);
                    float length = scale.x * Range(rng, 0.24f, 0.43f) * (1f - 0.065f * j);
                    BroadBlade(node, node + leaf * length, cross * length * Range(rng, 0.26f, 0.40f),
                        Tone(tint, Range(rng, 0.86f, 1.19f)), 0.64f);
                }
            }
        }

        private void Shrub(System.Random rng, bool fineLeaves, bool park)
        {
            var colour = park ? new Color32(90, 113, 51, 190) : new Color32(85, 111, 59, 190);
            for (int j = 0; j < 6; j++)
            {
                Vector3 crown = Compass(j * 2.40f) * Range(rng, 0.16f, 0.50f) + Vector3.up * Range(rng, 0.24f, 0.72f);
                Tube(Vector3.down * 0.035f, crown, 0.024f, 0.007f, new Color32(89, 68, 45, 255), 5);
                var size = new Vector3(0.46f, 0.30f, 0.40f);
                Color32 tint = Tone(colour, Range(rng, 0.85f, 1.18f));
                if (park) ParkBoughLeaves(crown, size, tint, rng, fineLeaves, fineLeaves);
                else Foliage(crown, size, tint, rng, fineLeaves, fineLeaves, 10);
            }
        }

        private void GroundPlant(System.Random rng, int fronds, bool fern, float reach, bool detailed, bool broadFronds = false)
        {
            var green = fern ? new Color32(98, 133, 54, 190) : new Color32(74, 116, 54, 190);
            for (int i = 0; i < fronds; i++)
            {
                float a = i * 6.283f / fronds + Range(rng, -0.30f, 0.30f);
                Vector3 d = Compass(a);
                Vector3 side = Compass(a + 1.57f);
                float length = reach * Range(rng, 0.66f, 1.28f);
                float height = Range(rng, 0.42f, 1.02f);
                Vector3 tip = d * length + Vector3.up * height * 0.59f;
                if (!fern)
                {
                    Vector3 basePoint = d * length * Range(rng, 0.31f, 0.50f) + Vector3.up * height * Range(rng, 0.58f, 0.98f);
                    Tube(Vector3.zero, basePoint, 0.018f, 0.010f, green, 4);
                    Vector3 width = side * Range(rng, 0.15f, 0.31f);
                    Color32 tone = Tone(green, Range(rng, 0.73f, 1.27f));
                    if (detailed) BroadBlade(basePoint, tip, width, tone);
                    else Leaf(basePoint, tip, width, tone);
                    continue;
                }
                Vector3 previous = Vector3.zero;
                int segments = detailed ? 8 : 5;
                for (int j = 1; j <= segments; j++)
                {
                    float t = j / (float)segments;
                    Vector3 p = Vector3.Lerp(Vector3.zero, tip, t) + Vector3.up * Mathf.Sin(t * Mathf.PI) * height * 0.46f;
                    Tube(previous, p, 0.007f, 0.006f, green, 3);
                    if (j > 1)
                    {
                        float leafWidth = (broadFronds ? 0.31f : 0.22f) * length * Mathf.Sin(t * 2.74f);
                        Vector3 tipOffset = d * 0.16f - Vector3.up * (leafWidth * 0.28f);
                        Color32 left = Tone(green, Range(rng, 0.81f, 1.15f));
                        Color32 right = Tone(green, Range(rng, 0.81f, 1.15f));
                        if (broadFronds)
                        {
                            Vector3 leaflet = d * Mathf.Lerp(0.089f, 0.035f, t);
                            BroadBlade(p, p + side * leafWidth + tipOffset * 0.66f, leaflet, left, 0.30f);
                            BroadBlade(p, p - side * leafWidth + tipOffset * 0.66f, leaflet, right, 0.30f);
                        }
                        else
                        {
                            Leaf(p, p + side * leafWidth + tipOffset, d * 0.067f, left);
                            Leaf(p, p - side * leafWidth + tipOffset, d * 0.067f, right);
                        }
                    }
                    previous = p;
                }
            }
        }

        private void Grass(System.Random rng)
        {
            var green = new Color32(111, 130, 58, 255);
            for (int i = 0; i < 15; i++)
            {
                float a = i * 2.40f;
                Vector3 root = Compass(a) * Range(rng, 0.035f, 0.52f);
                Vector3 tip = root + Compass(a) * Range(rng, 0.12f, 0.56f) + Vector3.up * Range(rng, 0.28f, 1.00f);
                Leaf(root, tip, Compass(a + 1.57f) * Range(rng, 0.022f, 0.063f), Tone(green, Range(rng, 0.68f, 1.21f)));
            }
        }

        private void MeadowGrass(System.Random rng, bool detailed)
        {
            var green = Color32.Lerp(new Color32(92, 112, 52, 190), new Color32(129, 127, 72, 190),
                Range(rng, 0.08f, 0.76f));
            float sway = Range(rng, -0.39f, 0.41f);
            int blades = detailed ? 17 : 11;
            for (int i = 0; i < blades; i++)
            {
                float angle = i * 2.40f + sway;
                Vector3 outward = Compass(angle);
                Vector3 side = Compass(angle + 1.57f);
                Vector3 root = outward * Range(rng, 0.035f, 0.90f) - Vector3.up * 0.025f;
                float height = Range(rng, 0.31f, 0.94f);
                Vector3 reach = outward * Range(rng, 0.22f, 0.63f);
                Vector3 bend = root + reach * 0.31f + Vector3.up * (height * 0.63f);
                Vector3 tip = root + reach + Vector3.up * height;
                Vector3 width = side * Range(rng, 0.016f, 0.034f);
                Color32 blade = Tone(green, Range(rng, 0.79f, 1.20f));
                BentGrassBlade(root, bend, tip, width, blade);
                if (detailed && i % 4 == 0 && height > 0.62f)
                {
                    Vector3 stalk = Vector3.Lerp(bend, tip, 0.60f);
                    var straw = new Color32(161, 144, 89, 190);
                    Leaf(stalk, tip + Vector3.up * 0.11f, side * 0.027f, straw);
                }
            }
        }

        // A low herb clump (wood sorrel, seedlings, small ferns) that hides most of its own reach
        // from above (RegionGroundCover.Fill 0.72). An outer ring of arching leaves rises to about
        // half the reach; a few upright inner leaves give it height against the light. Colours stay
        // close to the floor so clumps blend into the litter instead of reading as pasted paper.
        private void FloorMat(System.Random rng, int shape, bool rainforest)
        {
            Color32 herb = rainforest ? new Color32(58, 92, 42, 190) : new Color32(70, 96, 46, 190);
            Color32 pale = rainforest ? new Color32(84, 116, 52, 190) : new Color32(104, 118, 60, 190);
            Color32 dry = new Color32(122, 104, 70, 190);
            float dryShare = rainforest ? 0.04f : shape % 3 == 0 ? 0.16f : 0.06f;
            float turn = Range(rng, 0f, 6.283f);
            const int outer = 9;
            for (int i = 0; i < outer; i++)
            {
                float a = turn + i * 6.283f / outer + Range(rng, -0.25f, 0.25f);
                Vector3 d = Compass(a);
                float length = Range(rng, 0.62f, 1.02f);
                Vector3 root = d * Range(rng, 0.05f, 0.20f) + Vector3.up * Range(rng, 0.10f, 0.22f);
                Vector3 tip = d * length + Vector3.up * Range(rng, 0.06f, 0.30f);
                Vector3 side = Compass(a + 1.57f) * length * Range(rng, 0.20f, 0.28f);
                double pick = rng.NextDouble();
                Color32 tone = pick < dryShare ? dry : pick < 0.45 ? pale : herb;
                Leaf(root, tip, side, Tone(tone, Range(rng, 0.80f, 1.12f)));
            }
            const int inner = 4;
            for (int i = 0; i < inner; i++)
            {
                float a = turn + 0.4f + i * 6.283f / inner + Range(rng, -0.3f, 0.3f);
                Vector3 d = Compass(a);
                Vector3 tip = d * Range(rng, 0.30f, 0.48f) + Vector3.up * Range(rng, 0.42f, 0.62f);
                Leaf(Vector3.up * 0.04f, tip, Compass(a + 1.57f) * Range(rng, 0.10f, 0.15f),
                    Tone(i % 2 == 0 ? pale : herb, Range(rng, 0.90f, 1.15f)));
            }
        }

        private void ShortGrass(System.Random rng, bool detailed)
        {
            var green = Color32.Lerp(new Color32(75, 93, 46, 190), new Color32(130, 128, 75, 190),
                Range(rng, 0.08f, 0.78f));
            float swirl = Range(rng, 0f, 6.28f);
            int blades = detailed ? 10 : 8;
            for (int i = 0; i < blades; i++)
            {
                float angle = swirl + i * 2.40f;
                Vector3 outward = Compass(angle);
                float length = Range(rng, 0.32f, 0.92f);
                Vector3 root = outward * Range(rng, 0.045f, 0.69f) - Vector3.up * 0.012f;
                Vector3 reach = outward * Range(rng, 0.47f, 1.03f);
                Vector3 tip = root + reach + Vector3.up * (length * 0.75f);
                Vector3 width = Compass(angle + 1.57f) * Range(rng, 0.030f, 0.061f);
                Color32 tint = Tone(green, Range(rng, 0.85f, 1.22f));
                if (detailed)
                {
                    Vector3 bend = root + reach * 0.36f + Vector3.up * (length * 0.62f);
                    BentGrassBlade(root, bend, tip, width, tint);
                }
                else
                {
                    Vector3 n = Vector3.Cross(tip - root, width).normalized;
                    if (n.y < 0f) n = -n;
                    int first = Add(root - width, n, Tone(tint, 0.77f));
                    Add(root + width, n, Tone(tint, 0.86f));
                    Add(tip, n, Tone(tint, 1.18f));
                    Tri(first, first + 1, first + 2);
                }
            }
        }

        private void BentGrassBlade(Vector3 root, Vector3 bend, Vector3 tip, Vector3 width, Color32 tint)
        {
            Vector3 n = Vector3.Cross(tip - root, width).normalized;
            if (n.y < 0f) n = -n;
            int first = Add(root - width, n, Tone(tint, 0.76f));
            Add(root + width, n, Tone(tint, 0.79f));
            Add(bend - width * 0.68f, n, tint);
            Add(bend + width * 0.68f, n, Tone(tint, 0.94f));
            Add(tip, n, Tone(tint, 1.12f));
            Tri(first, first + 1, first + 2);
            Tri(first + 1, first + 3, first + 2);
            Tri(first + 2, first + 3, first + 4);
        }

        public void Tube(Vector3 a, Vector3 b, float first, float last, Color32 col, int sides)
        {
            Vector3 axis = (b - a).normalized;
            Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.85f ? Vector3.up : Vector3.forward).normalized;
            Vector3 v = Vector3.Cross(axis, u);
            int start = vertices.Count;
            for (int i = 0; i < sides; i++)
            {
                float angle = i * 6.283185f / sides;
                Vector3 n = Mathf.Cos(angle) * u + Mathf.Sin(angle) * v;
                Color32 shade = Tone(col, i % 3 == 0 ? 0.79f : i % 3 == 1 ? 1.09f : 1f);
                Add(a + n * first, n, shade);
                Add(b + n * last, n, shade);
            }
            for (int i = 0; i < sides; i++)
            {
                int side = start + 2 * i, next = start + 2 * ((i + 1) % sides);
                Tri(side, next, side + 1);
                Tri(side + 1, next, next + 1);
            }
        }

        public void Blob(Vector3 centre, Vector3 scale, Color32 colour, System.Random rng, int sides, int bands)
        {
            int start = vertices.Count;
            for (int j = 0; j <= bands; j++)
            for (int i = 0; i < sides; i++)
            {
                float angle = (i + 0.23f * (j & 1)) * 6.283185f / sides;
                float t = Mathf.Lerp(-1.50f, 1.50f, j / (float)bands);
                Vector3 n = Compass(angle) * Mathf.Cos(t) + Vector3.up * Mathf.Sin(t);
                Color32 shade = Tone(colour, Mathf.Lerp(0.74f, 1.10f, 0.5f + n.y * 0.5f) * Range(rng, 0.88f, 1.15f));
                Add(centre + Vector3.Scale(n, scale) * Range(rng, 0.83f, 1.15f),
                    new Vector3(n.x / scale.x, n.y / scale.y, n.z / scale.z).normalized, shade);
            }
            for (int j = 0; j < bands; j++)
            for (int i = 0; i < sides; i++)
            {
                int a = start + j * sides + i, b = start + j * sides + (i + 1) % sides;
                Tri(a, a + sides, b);
                Tri(b, a + sides, b + sides);
            }
        }

        public void Leaf(Vector3 root, Vector3 tip, Vector3 side, Color32 colour)
        {
            Vector3 centre = Vector3.Lerp(root, tip, 0.55f);
            Vector3 n = Vector3.Cross(tip - root, side).normalized;
            if (n.y < 0f) n = -n;
            int a = Add(root, n, Tone(colour, 0.78f));
            int b = Add(centre + side, n, colour);
            int c = Add(tip, n, Tone(colour, 1.12f));
            int d = Add(centre - side, n, Tone(colour, 0.92f));
            int e = Add(centre + Vector3.up * side.magnitude * 0.22f, n, Tone(colour, 1.09f));
            Tri(a, b, e);
            Tri(b, c, e);
            Tri(c, d, e);
            Tri(d, a, e);
        }

        private void BroadBlade(Vector3 root, Vector3 tip, Vector3 width, Color32 colour, float fold = 0f)
        {
            Vector3 up = Vector3.Cross(tip - root, width).normalized;
            if (up.y < 0f) up = -up;
            Vector3 a = Vector3.Lerp(root, tip, 0.29f);
            Vector3 b = Vector3.Lerp(root, tip, 0.67f);
            Vector3 left = (up + width.normalized * fold).normalized;
            Vector3 right = (up - width.normalized * fold).normalized;
            int i = Add(root, up, Tone(colour, 0.80f));
            Add(a + width * 0.88f, left, colour);
            Add(b + width * 0.72f, left, colour);
            Add(tip, up, Tone(colour, 1.09f));
            Add(b - width * 0.72f, right, Tone(colour, 0.88f));
            Add(a - width * 0.88f, right, Tone(colour, 0.89f));
            int rib = Add(Vector3.Lerp(a, b, 0.4f) + up * width.magnitude * (0.34f + fold * 0.39f), up, Tone(colour, 1.16f));
            for (int k = 0; k < 6; k++) Tri(i + k, i + (k + 1) % 6, rib);
        }
    }
}
