using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap
{
    public sealed class RegionDryCreekCover
    {
        private const int Tussocks = 286;
        private const int PebbleGroups = 25;
        private const int FallenBranches = 5;
        private static readonly float[] GrassStands = { 6.5f, 11f, 17.5f, 25f, 31f, 40f, 48f, 54f };
        private static readonly float[] GravelBars = { 10f, 15.5f, 22f, 35.5f, 43f, 48f };
        private static readonly float[] LogStations = { 8.4f, 15.3f, 23.5f, 35f, 45.5f };
        private readonly List<(GameObject node, float z)> detail = new List<(GameObject, float)>();
        private readonly RegionDryCreekTerrain ground;
        private readonly bool grouped;

        public RegionDryCreekCover(Transform parent, RegionDryCreekTerrain ground, bool grouped)
        {
            this.ground = ground;
            this.grouped = grouped;
            Root = new GameObject("Bank grass, round gravel and deadwood");
            Root.transform.SetParent(parent, false);
            PlantGrass();
            var pebbles = PlaceProps("nat_pebble_cluster", "wash_sorted_cobbles", PebbleGroups, true);
            var logs = PlaceProps("nat_dry_root_log", "mossy_fallen_branch", FallenBranches, false);
            Counts = new Vector3Int(Tussocks, pebbles.RealModelCount, logs.RealModelCount);
            Contact = pebbles.ContactMeasurements.Find(text => text.StartsWith("loose pieces:", StringComparison.Ordinal));
            Models = pebbles.RealSummary + "; " + logs.RealSummary;
        }

        public GameObject Root { get; }
        public Vector3Int Counts { get; }
        public string Contact { get; }
        public string Models { get; }

        public void AddToDetailComparison(GameObject node, float z) => detail.Add((node, z));

        public void KeepDetailUntil(float z)
        {
            foreach ((GameObject node, float position) in detail)
                node.SetActive(position < z);
        }

        private void PlantGrass()
        {
            const float bandLength = 8f;
            var rng = new System.Random(ground.Seed * 307 + 557);
            var bands = new SortedDictionary<int, List<RegionPlant>>();
            for (int i = 0; i < Tussocks; i++)
            {
                int stand = i % GrassStands.Length;
                float along = Next(rng);
                float across = Next(rng);
                float side = Next(rng);
                float height = 0.13f + Next(rng) * Next(rng) * 0.37f;
                float z = grouped ? GrassStands[stand] + (along - 0.5f) * (4.0f + 1.1f * (stand % 3)) :
                    Mathf.Lerp(3f, 57f, along);
                bool left = side < (grouped && stand % 3 == 1 ? 0.55f : 0.28f);
                float x = left ? ground.Path(z) - ground.PathHalfWidth(z) - Mathf.Lerp(0.18f, 1.95f, across) :
                    ground.Channel(z) + Mathf.Lerp(1.78f, 5.35f, across);
                if (!left && grouped && stand % 2 == 0)
                    x = ground.Channel(z) + Mathf.Lerp(1.67f, 3.25f, across * across);
                var plant = new RegionPlant
                {
                    X = x, Y = ground.Height(x, z), Z = -z,
                    Kind = RegionPlantKind.Grass, Variant = rng.Next(5) < 4 ? 2 : 3, Height = height,
                    Yaw = Next(rng) * 2f * Mathf.PI, Sun = 1f, Sky = 0.91f,
                };
                int band = Mathf.FloorToInt(z / bandLength);
                if (!bands.TryGetValue(band, out List<RegionPlant> plants))
                    bands.Add(band, plants = new List<RegionPlant>());
                plants.Add(plant);
            }
            foreach (var band in bands)
            {
                string name = $"Bank grass {band.Key * bandLength:0} m";
                RegionPlantView.AddMeadowTufts(Root.transform, band.Value, ground.Height, name,
                    new Color(0.71f, 0.78f, 0.60f));
                detail.Add((Root.transform.Find(name).gameObject, band.Key * bandLength));
            }
        }

        private RegionPropView.Result PlaceProps(string id, string variant, int count, bool gravel)
        {
            var rng = new System.Random(ground.Seed * 811 + (gravel ? 59 : 113));
            var slice = new RegionPropProofSlice
            {
                UseRealAssets = true, UseGrasslandVariants = true, Biome = RegionBiome.Forest,
                HasGroundColor = true, GroundRed = 0.51f, GroundGreen = 0.45f, GroundBlue = 0.37f,
            };
            for (int i = 0; i < count; i++)
            {
                float along = Next(rng);
                float across = Next(rng);
                float scale = Mathf.Lerp(0.55f, 1.12f, Next(rng));
                float heading = (Next(rng) - 0.5f) * 62f;
                float z, x;
                if (gravel)
                {
                    z = grouped ? GravelBars[i % GravelBars.Length] + (along - 0.5f) * 2.8f :
                        Mathf.Lerp(5f, 53f, (i + along) / count);
                    x = grouped ? ground.BarCenter(z) + (across - 0.5f) * 0.92f :
                        ground.Channel(z) + (across - 0.5f) * 2.4f;
                }
                else
                {
                    z = grouped ? LogStations[i] + along * 0.45f : Mathf.Lerp(5f, 53f, (i + along) / count);
                    x = ground.Channel(z) + (grouped ? Mathf.Lerp(1.95f, 2.75f, across) : Mathf.Lerp(2.11f, 5.4f, across));
                }

                float slope = ground.Channel(z + 0.5f) - ground.Channel(z - 0.5f);
                float alongChannel = Mathf.Atan(slope) * Mathf.Rad2Deg;
                float yaw = alongChannel + 90f + heading * (grouped ? 0.46f : 1f);
                Vector3 axis = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
                float trackGradient = ground.Height(x + 0.5f * axis.x, z + 0.5f * axis.z) -
                                      ground.Height(x - 0.5f * axis.x, z - 0.5f * axis.z);
                slice.Instances.Add(new RegionPropInstance
                {
                    PropId = id, MeshVariant = id + "__" + variant,
                    ClusterIndex = i + 1, X = x, Y = ground.Height(x, z) - (gravel ? 0.025f : 0.078f), Z = -z,
                    YawDeg = yaw, RollDeg = gravel ? 0f : -Mathf.Atan(trackGradient) * Mathf.Rad2Deg,
                    DimensionsX = scale * (gravel ? 1.60f : 3.25f), DimensionsY = scale * (gravel ? 0.17f : 0.41f),
                    DimensionsZ = scale * (gravel ? 0.74f : 0.81f), MossMask = gravel ? 0f : 0.23f,
                    EmbedDepthM = gravel ? 0.024f : 0.08f, GroundSkirtBlendM = 0.065f,
                    PivotRule = RegionPropPivotRule.NaturalEmbed,
                });
            }
            float Surface(float x, float south) => ground.Height(x, -south);
            var result = RegionPropView.AddTo(Root.transform, slice, Surface);
            if (result.RealModelCount != count || result.RealSummary != $"{id}/{id}__{variant}×{count}")
                throw new InvalidOperationException($"Dry Creek requires the imported FBX {variant} ({result.RealModelCount}/{count}).");
            Object.DestroyImmediate(result.Root); // Discard the comparison-only placeholders.
            result.RealRoot.name = gravel ? "Sorted cobble deposits" : "Bank deadwood";
            if (gravel) RegionPropView.SettleLoosePieces(result, Surface, 0.024f);
            foreach (Transform child in result.RealRoot.transform)
                detail.Add((child.gameObject, child.position.z));
            return result;
        }

        private static float Next(System.Random rng) => (float)rng.NextDouble();
    }
}
