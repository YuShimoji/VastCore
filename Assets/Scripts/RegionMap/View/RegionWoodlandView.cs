using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    public static class RegionWoodlandView
    {
        public sealed class Result
        {
            internal GameObject Baseline, Canopy, Trail, Understory;
            public GameObject ShortGrass { get; internal set; }
            internal MeshRenderer Ground;
            internal Material BaselineGround, WoodlandGround;
            public int CanopyTriangles { get; internal set; }
            public int UnderstoryTriangles { get; internal set; }
            public int ShortGrassTriangles { get; internal set; }
            public int RealProps { get; internal set; }

            public void Show(bool woodland, bool detail)
            {
                if (Baseline) Baseline.SetActive(!woodland);
                Canopy.SetActive(woodland);
                Trail.SetActive(woodland && !detail);
                Understory.SetActive(woodland && detail);
                Ground.sharedMaterial = woodland && detail ? WoodlandGround : BaselineGround;
            }
        }

        private const string MeadowAtlas = "RegionMap3D/MeadowTussocks";

        [Serializable]
        private sealed class MeadowAtlasLayout
        {
            public Vector4[] frames = Array.Empty<Vector4>();
        }

        public static Result AddTo(RegionTerrainView.LookResult look, RegionWoodlandLayout layout, Texture2D parkLeafDetail = null)
        {
            RegionLookScene scene = look.Scene;
            Transform parent = look.Root.transform;
            Shader shader = Resources.Load<Shader>("RegionMap3D/RegionWoodland");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("The woodland sample needs the RegionWoodland URP shader.");
            bool park = layout.Preset == RegionWoodlandPreset.NaturePark;
            Material plants = CreatePlantMaterial("Woodland", parkLeafDetail);
            Vector4[] meadowFrames = null;
            if (park)
            {
                Texture2D atlas = Resources.Load<Texture2D>(MeadowAtlas);
                TextAsset coordinates = Resources.Load<TextAsset>(MeadowAtlas + "Layout");
                meadowFrames = coordinates ? JsonUtility.FromJson<MeadowAtlasLayout>(coordinates.text)?.frames : null;
                if (!atlas || meadowFrames == null || meadowFrames.Length != 12)
                    throw new InvalidOperationException("The park needs the meadow grass atlas and its projection bounds.");
                plants.SetTexture("_ParkGrassAtlas", atlas);
            }
            var trail = new Material(shader) { name = "Woodland Trail", hideFlags = HideFlags.DontSave };
            trail.SetFloat("_Ground", 1f);
            MeshRenderer ground = parent.Find(scene.InnerTerrain.Name).GetComponent<MeshRenderer>();
            var result = new Result
            {
                Baseline = parent.Find("Vegetation")?.gameObject,
                Canopy = Group(parent, "Trees"),
                Trail = Group(parent, "Footpath"),
                Understory = Group(parent, "Understory and deadwood"),
                Ground = ground,
                BaselineGround = ground.sharedMaterial,
                WoodlandGround = BakeForestFloor(scene, layout, ground.sharedMaterial),
            };
            result.CanopyTriangles = BuildPlants(result.Canopy.transform, plants, scene, layout, layout.Canopy, true);
            result.UnderstoryTriangles = BuildPlants(result.Understory.transform, plants, scene, layout, layout.Understory, false);
            if (park)
            {
                result.ShortGrass = Group(result.Understory.transform, "Short grass");
                result.ShortGrassTriangles = BuildPlants(result.ShortGrass.transform, plants, scene, layout,
                    layout.Understory, false, meadowFrames);
                result.UnderstoryTriangles += result.ShortGrassTriangles;
            }
            result.RealProps = AddForestFloor(result.Understory.transform, plants, scene, layout);
            RegionWoodlandGeometry ribbon = BuildTrail(scene, layout, result.WoodlandGround);
            AddMesh(result.Trail.transform, "Ground ribbon", ribbon, trail, ShadowCastingMode.Off);
            result.Show(true, true);
            return result;
        }

        /// <summary>
        /// The woodland plant material (RegionParkFoliage over RegionWoodland, CC0 bark and foliage atlas).
        /// The woodland sample and the dive chunks' town trees both draw with it.
        /// </summary>
        internal static Material CreatePlantMaterial(string name, Texture2D parkLeafDetail = null)
        {
            Shader shader = Resources.Load<Shader>("RegionMap3D/RegionWoodland");
            Shader foliageShader = Resources.Load<Shader>("RegionMap3D/RegionParkFoliage") ?? shader;
            if (!foliageShader || !foliageShader.isSupported)
                throw new InvalidOperationException("The woodland plants need their URP foliage shader.");
            var plants = new Material(foliageShader) { name = name, hideFlags = HideFlags.DontSave };
            plants.SetFloat("_ParkFoliage", 1f);
            plants.SetFloat("_ParkDapple", 1f);
            if (parkLeafDetail) plants.SetTexture("_ParkLeafDetail", parkLeafDetail);
            Texture2D barkDiff = Resources.Load<Texture2D>("RegionMap3D/Woodland/bark_brown_02_diff_1k");
            Texture2D barkNormal = Resources.Load<Texture2D>("RegionMap3D/Woodland/bark_brown_02_nor_gl_1k");
            Texture2D barkRough = Resources.Load<Texture2D>("RegionMap3D/Woodland/bark_brown_02_rough_1k");
            if (barkDiff && barkNormal && barkRough)
            {
                plants.SetFloat("_HasBark", 1f);
                plants.SetTexture("_BarkDiff", barkDiff);
                plants.SetTexture("_BarkNormal", barkNormal);
                plants.SetTexture("_BarkRough", barkRough);
            }
            Texture2D foliageAtlas = Resources.Load<Texture2D>("RegionMap3D/WoodlandFoliage");
            if (foliageAtlas)
            {
                plants.SetFloat("_HasFoliageAtlas", 1f);
                plants.SetTexture("_WoodlandFoliageAtlas", foliageAtlas);
            }
            return plants;
        }

        private static GameObject Group(Transform parent, string name)
        {
            var group = new GameObject(name);
            group.transform.SetParent(parent, false);
            return group;
        }

        private static void AddMesh(Transform parent, string name, RegionWoodlandGeometry geometry, Material material, ShadowCastingMode cast)
        {
            if (geometry.TriangleCount == 0) return;
            GameObject go = Group(parent, name);
            go.AddComponent<MeshFilter>().sharedMesh = geometry.ToMesh(name);
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = cast;
        }

        private static int BuildPlants(Transform parent, Material material, RegionLookScene scene,
            RegionWoodlandLayout layout, List<RegionWoodlandPlant> plants, bool tall, Vector4[] meadowFrames = null)
        {
            bool shortGrass = meadowFrames != null;
            RegionWoodlandPreset preset = layout.Preset;
            bool rainforest = preset == RegionWoodlandPreset.Rainforest;
            bool park = preset == RegionWoodlandPreset.NaturePark;
            var forms = new Dictionary<(RegionWoodlandForm, int, bool, bool), RegionWoodlandGeometry>();
            var tiles = new Dictionary<Vector2Int, RegionWoodlandGeometry>();
            foreach (RegionWoodlandPlant plant in plants)
            {
                if ((plant.Form == RegionWoodlandForm.ShortGrass) != shortGrass) continue;
                // The closer meshes cover the whole park route. The same stands remain visible
                // while walking; camera-driven LOD belongs to the ground view.
                float east = Mathf.Abs(plant.East), south = Mathf.Abs(plant.South);
                bool detailed = park
                    ? tall ? east < 57f && south < 106f : east < 38f && south < 76f
                    : tall ? east < 54f && south < 82f
                        : east < (rainforest ? 25f : 29f) && south < (rainforest ? 46f : 52f);
                bool fineLeaves = detailed && (park
                    ? tall ? east < 34f : plant.Form == RegionWoodlandForm.Shrub && east < 23f
                    : rainforest ? east < 33f && south < 43f : east < 38f && south < 55f);
                float size = tall ? 52f : 23f;
                var cell = new Vector2Int(Mathf.FloorToInt(plant.East / size), Mathf.FloorToInt(plant.South / size));
                if (!tiles.TryGetValue(cell, out RegionWoodlandGeometry tile))
                {
                    tile = new RegionWoodlandGeometry(true);
                    tiles.Add(cell, tile);
                }
                float inset = tall ? 0f : shortGrass ? 0.006f : 0.035f;
                var basePoint = new Vector3(scene.CenterX + plant.East, plant.Ground - inset, -scene.CenterZ - plant.South);
                if (shortGrass)
                {
                    AppendGrassCards(tile, scene, layout, plant, basePoint, meadowFrames);
                    if (Mathf.Abs(plant.East - layout.TrailEast(plant.South)) > 10f) continue;
                }
                var form = (plant.Form, plant.Shape, detailed, fineLeaves);
                if (!forms.TryGetValue(form, out RegionWoodlandGeometry template))
                {
                    template = RegionWoodlandGeometry.Plant(plant.Form, plant.Shape, detailed, fineLeaves, preset);
                    forms.Add(form, template);
                }
                tile.Append(template, basePoint, plant.Height, plant.Yaw);
            }
            int triangles = 0;
            foreach (var pair in tiles)
            {
                AddMesh(parent, $"{pair.Key.x},{pair.Key.y}", pair.Value, material,
                    shortGrass ? ShadowCastingMode.Off : ShadowCastingMode.On);
                triangles += pair.Value.TriangleCount;
            }
            return triangles;
        }

        private static void AppendGrassCards(RegionWoodlandGeometry tile, RegionLookScene scene, RegionWoodlandLayout layout,
            RegionWoodlandPlant plant, Vector3 ground, Vector4[] frames)
        {
            int row = (plant.Shape % 5) switch { 0 or 1 => 0, 2 or 3 => 1, _ => 2 };
            float verge = layout.TrailClearance(plant.East, plant.South);
            float width = Mathf.Min(0.26f + 0.34f * plant.Height, 0.035f + verge);
            float yaw = plant.Yaw * Mathf.Deg2Rad;
            var rootColor = new Color32(151, 139, 118, 120);
            var tipColor = new Color32(216, 205, 173, 120);
            for (int face = 0; face < 2; face++)
            {
                float angle = yaw + face * Mathf.PI * 0.5f;
                var side = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * width;
                if (!layout.TryGround(scene, plant.East - side.x, plant.South + side.z, out float leftHeight, out _) ||
                    !layout.TryGround(scene, plant.East + side.x, plant.South - side.z, out float rightHeight, out _))
                    continue;
                Vector3 left = ground - side, right = ground + side;
                left.y = leftHeight - 0.024f;
                right.y = rightHeight - 0.024f;
                float height = plant.Height * (row == 0 ? 0.94f : 1.21f);
                var tip = Vector3.up * height + Vector3.Cross(side, Vector3.up) * 0.20f;
                Vector4 f = frames[row * 3 + face];
                var uvMin = new Vector2(face + f.x, 3 - row + f.y) * 0.25f;
                var uvMax = new Vector2(face + f.z, 3 - row + f.w) * 0.25f;
                int first = tile.Add(left, Vector3.up, rootColor, uvMin);
                tile.Add(right, Vector3.up, rootColor, new Vector2(uvMax.x, uvMin.y));
                tile.Add(left + tip, Vector3.up, tipColor, new Vector2(uvMin.x, uvMax.y));
                tile.Add(right + tip, Vector3.up, tipColor, uvMax);
                tile.Tri(first, first + 1, first + 2);
                tile.Tri(first + 2, first + 1, first + 3);
            }
        }

        private static Material BakeForestFloor(RegionLookScene scene, RegionWoodlandLayout layout, Material original)
        {
            var baseline = (Texture2D)original.GetTexture("_BaseMap");
            int n = baseline.width;
            Color32[] pixels = baseline.GetPixels32();
            var shelter = new float[pixels.Length];
            float cell = (scene.InnerMaxX - scene.InnerMinX) / (n - 1);
            float eastStart = scene.InnerMinX - scene.CenterX;
            float southStart = scene.InnerMinZ - scene.CenterZ;
            foreach (RegionWoodlandPlant plant in layout.Canopy)
            {
                float radius = plant.Height * (plant.Form == RegionWoodlandForm.Conifer ? 0.25f : 0.33f);
                int ix0 = Mathf.Max(0, Mathf.FloorToInt((plant.East - eastStart - radius) / cell));
                int ix1 = Mathf.Min(n - 1, Mathf.CeilToInt((plant.East - eastStart + radius) / cell));
                int iz0 = Mathf.Max(0, Mathf.FloorToInt((plant.South - southStart - radius) / cell));
                int iz1 = Mathf.Min(n - 1, Mathf.CeilToInt((plant.South - southStart + radius) / cell));
                for (int z = iz0; z <= iz1; z++)
                for (int x = ix0; x <= ix1; x++)
                {
                    float dx = eastStart + x * cell - plant.East, dz = southStart + z * cell - plant.South;
                    float influence = Mathf.Clamp01(1.22f - (dx * dx + dz * dz) / (radius * radius));
                    int index = x + z * n;
                    shelter[index] = Mathf.Max(influence, shelter[index]);
                }
            }
            bool tropical = layout.Preset == RegionWoodlandPreset.Rainforest;
            bool park = layout.Preset == RegionWoodlandPreset.NaturePark;
            var dry = tropical ? new Color32(114, 91, 65, 255) : new Color32(118, 90, 58, 255);
            var shaded = tropical ? new Color32(64, 53, 38, 255) : new Color32(72, 50, 34, 255);
            var grass = new Color32(113, 129, 68, 255);
            var darkMeadow = new Color32(60, 73, 46, 255);
            var paleMeadow = new Color32(122, 111, 75, 255);
            var tread = new Color32(139, 112, 91, 255);
            RegionData ground = scene.Inner.Data;
            for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int index = x + z * n;
                if (ground.Height[index] <= 0f || ground.LakeDepth[index] > 0f || ground.Biome[index] == RegionBiome.River) continue;
                float east = eastStart + x * cell, south = southStart + z * cell;
                float patch = RegionNoise.Gradient(east / 15f, south / 17f, 1851u);
                float area = 1f - RegionNoise.Smooth(320f, 386f, Mathf.Max(Mathf.Abs(east), Mathf.Abs(south)));
                float cover = Mathf.Clamp01(shelter[index] * 0.75f + patch * 0.30f + (tropical ? 0.26f : 0.11f));
                Color32 soil = Color32.Lerp(dry, shaded, cover);
                float meadow = layout.Meadow(east, south);
                float sunlight = Mathf.Clamp01(0.2f + patch * 0.65f - shelter[index] * 0.20f);
                if (tropical) sunlight *= 0.20f;
                Color32 floor = Color32.Lerp(soil, grass, Mathf.Max(meadow * 0.88f, sunlight));
                if (park)
                {
                    float finePatch = RegionNoise.Gradient(east / 6f, south / 8f, 1723u);
                    Color32 field = Color32.Lerp(darkMeadow, paleMeadow, RegionNoise.Smooth(-0.39f, 0.41f, patch + 0.43f * finePatch));
                    Color32 woodland = Color32.Lerp(new Color32(111, 103, 74, 255), new Color32(73, 68, 49, 255), cover);
                    floor = Color32.Lerp(woodland, field, Mathf.Max(meadow * 0.94f, sunlight * 0.44f));
                    float shelteredVerge = shelter[index] * (1f - RegionNoise.Smooth(0.28f, 0.88f, meadow));
                    floor = Color32.Lerp(floor, new Color32(68, 69, 45, 255), 0.38f * shelteredVerge);
                    float trail = 1f - RegionNoise.Smooth(-0.74f, 0.65f, layout.TrailClearance(east, south));
                    float trailEnd = 1f - RegionNoise.Smooth(173f, 180f, Mathf.Abs(south));
                    floor = Color32.Lerp(floor, tread, trail * trailEnd * 0.76f);
                }
                else
                {
                    // Beyond the clump rings a ground pixel spans more than half a metre from the far
                    // viewpoint, so the herb layer is carried by the floor colour (DS-015 far band).
                    // The share follows the same coverage target as the clumps, darker under crowns.
                    float distance = Mathf.Sqrt(east * east + south * south);
                    // Close ground (inside the first clump ring) keeps its soil so no green paint shows
                    // between real clumps; the middle ring gets half the tint so no ring edge appears.
                    float far = 0.55f * RegionNoise.Smooth(RegionWoodlandLayout.FloorCoverRadius - 6f, 110f, distance) +
                        0.45f * RegionNoise.Smooth(110f, RegionWoodlandLayout.MiddleFloorRadius + 5f, distance);
                    if (far > 0f)
                    {
                        var herb = tropical ? new Color32(52, 78, 38, 255) : new Color32(70, 88, 44, 255);
                        var shadedHerb = tropical ? new Color32(34, 50, 28, 255) : new Color32(46, 58, 32, 255);
                        Color32 layer = Color32.Lerp(herb, shadedHerb, shelter[index]);
                        floor = Color32.Lerp(floor, layer, 0.9f * far * layout.FloorCoverTarget(east, south));
                    }
                }
                int pixel = x + (n - 1 - z) * n;
                pixels[pixel] = Color32.Lerp(pixels[pixel], floor, area * 0.92f);
            }
            var texture = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = "Woodland floor", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var material = new Material(original) { name = "Woodland ground", hideFlags = HideFlags.DontSave };
            material.SetTexture("_BaseMap", texture);
            Vector4 blend = material.GetVector("_RegionBiomeGroundBlend");
            blend.x = Mathf.Min(blend.x, 0.35f);
            if (park) blend.x = 0.32f;
            if (!park)
            {
                const string folder = "RegionMap3D/Woodland/forest_floor_";
                var litter = new RegionBiomeSurfaceTextures.TextureSet
                {
                    Color = Resources.Load<Texture2D>(folder + "diff_1k"),
                    Normal = Resources.Load<Texture2D>(folder + "nor_gl_1k"),
                    Roughness = Resources.Load<Texture2D>(folder + "rough_1k"),
                };
                if (!litter.IsComplete) throw new InvalidOperationException("The woodland leaf-litter material is incomplete.");
                RegionSurfaceMaterials.BindBiomeTextureSet(material, "_BiomeGround", litter);
                Vector4 tile = material.GetVector("_RegionBiomeTile");
                tile.x = 1f / 2.1f;
                material.SetVector("_RegionBiomeTile", tile);
                blend.x = tropical ? 0.48f : 0.78f;
            }
            material.SetVector("_RegionBiomeGroundBlend", blend);
            return material;
        }

        private static RegionWoodlandGeometry BuildTrail(RegionLookScene scene, RegionWoodlandLayout layout, Material surface)
        {
            var mesh = new RegionWoodlandGeometry();
            const int columns = RegionWoodlandLayout.TrailSectionColumns;
            const float halfLength = RegionWoodlandLayout.TrailLength / 2f;
            int rowCount = Mathf.CeilToInt(RegionWoodlandLayout.TrailLength / RegionWoodlandLayout.TrailSectionSpacing) + 1;
            var rows = new Vector4[rowCount];
            var heights = new float[columns];
            Color32 trailColour = layout.Preset switch
            {
                RegionWoodlandPreset.Rainforest => new Color32(122, 108, 86, 255),
                RegionWoodlandPreset.NaturePark => new Color32(157, 141, 107, 255),
                _ => new Color32(143, 122, 94, 255),
            };
            int previous = -1;
            for (int r = 0; r < rowCount; r++)
            {
                float south = Mathf.Lerp(-halfLength, halfLength, r / (float)(rowCount - 1));
                float centre = layout.TrailEast(south);
                float width = layout.TrailWidth(south);
                bool supported = layout.TryTrailSection(scene, centre, south, width, heights);
                bool shoulder = true;
                for (int j = 0; j < columns; j++)
                {
                    float t = j * (2f / (columns - 1)) - 1f;
                    shoulder &= layout.TryGround(scene, centre + t * (width + 0.68f), south, out _, out _);
                }
                float cap = Mathf.Clamp01((halfLength - Mathf.Abs(south)) / 5f);
                rows[r] = new Vector4(centre, width, supported ? cap : 0f, shoulder ? 1f : 0f);
                if (!supported)
                {
                    previous = -1;
                    continue;
                }
                int row = -1;
                for (int j = 0; j < columns; j++)
                {
                    float t = j * (2f / (columns - 1)) - 1f;
                    float x = scene.CenterX + centre + t * width * 1.34f;
                    float z = scene.CenterZ + south;
                    float y = heights[j] + 0.041f;
                    bool edge = j == 0 || j == columns - 1;
                    Color32 color = trailColour;
                    color.a = edge ? (byte)0 : (byte)(255f * cap);
                    int v = mesh.Add(new Vector3(x, y, -z), Vector3.up, color);
                    if (row < 0) row = v;
                }
                if (previous >= 0)
                {
                    for (int j = 0; j < columns - 1; j++)
                    {
                        mesh.Tri(previous + j, previous + j + 1, row + j);
                        mesh.Tri(row + j, previous + j + 1, row + j + 1);
                    }
                }
                previous = row;
            }
            var sections = new Texture2D(rowCount, 1, TextureFormat.RGBAFloat, false, true)
            {
                name = "Woodland trail sections", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            sections.SetPixelData(rows, 0);
            sections.Apply(false, true);
            surface.SetTexture("_WoodlandTrailRows", sections);
            surface.SetVector("_WoodlandTrail", new Vector4(scene.CenterX, -scene.CenterZ, 1f / RegionWoodlandLayout.TrailLength, rowCount));
            surface.EnableKeyword("REGION_WOODLAND_TRAIL");
            return mesh;
        }

        private static int AddForestFloor(Transform parent, Material plants, RegionLookScene scene, RegionWoodlandLayout layout)
        {
            RegionBiomeSurfaceProfile biome = scene.BiomeSurface;
            var slice = new RegionPropProofSlice
            {
                Biome = scene.PrimaryBiome, RenderedHeightAt = scene.RenderedHeightAt, UseRealAssets = true, UseGrasslandVariants = true,
                HasGroundColor = true, GroundRed = biome.GroundSkirtR, GroundGreen = biome.GroundSkirtG, GroundBlue = biome.GroundSkirtB,
            };
            var debris = new RegionWoodlandGeometry();
            var rng = new System.Random(5021);
            bool tropical = layout.Preset == RegionWoodlandPreset.Rainforest;
            float[] stations = { -64f, -34f, -17f, 1.5f, 16f, 33f, 61f };
            for (int i = 0; i < stations.Length; i++)
            {
                float z = stations[i];
                float x = layout.TrailEast(z) + (i % 2 == 0 ? -1f : 1f) * (layout.TrailHalfWidth + 2.6f + i % 3);
                if (!layout.TryGround(scene, x, z, out float y, out float moisture)) continue;
                bool rock = (i & 1) == 0;
                float moss = Mathf.Clamp01((moisture - (tropical ? 0.36f : 0.49f)) * 2.25f);
                string id = rock ? "nat_grassland_outcrop" : "nat_dry_root_log";
                string variant = rock ? moss > 0.27f ? "moss_capped_boulder" : "rounded_granite_shelf"
                    : moss > 0.27f ? "mossy_fallen_branch" : "bleached_trunk";
                slice.Instances.Add(new RegionPropInstance
                {
                    PropId = id, MeshVariant = id + "__" + variant, ClusterIndex = i + 1,
                    X = scene.CenterX + x, Y = y - 0.12f, Z = scene.CenterZ + z,
                    YawDeg = i * 49f, DimensionsX = rock ? 1.8f : 2.6f, DimensionsY = rock ? 0.87f : 0.49f, DimensionsZ = rock ? 1.4f : 0.69f,
                    EmbedDepthM = 0.12f, GroundSkirtBlendM = 0.11f, MossMask = moss, PivotRule = RegionPropPivotRule.NaturalEmbed,
                });
                // Small brackets share the support geometry of this broken-off piece of deadwood.
                // They are absent from bare soil and never need a separate terrain scatter pass.
                if (rock || moisture < 0.47f) continue;
                float logX = scene.CenterX + x + (i % 2 == 0 ? -0.6f : 0.6f);
                float logZ = scene.CenterZ + z + 0.8f;
                float ground = scene.RenderedHeightAt(logX, logZ);
                var start = new Vector3(logX - 0.51f, ground + 0.02f, -logZ);
                var end = new Vector3(logX + 0.51f, ground + 0.105f, -logZ);
                debris.Tube(start, end, 0.10f, 0.065f, new Color32(91, 64, 42, 255), 7);
                for (int j = 0; j < 3; j++)
                {
                    Vector3 p = Vector3.Lerp(start, end, 0.34f + 0.19f * j) + new Vector3(0, 0.054f + 0.016f * j, -0.069f);
                    debris.Blob(p, new Vector3(0.089f, 0.023f, 0.065f), new Color32(169, 129, 85, 255), rng, 7, 3);
                }
            }
            AddLeafLitter(debris, scene, layout, rng);
            AddMesh(parent, "Fallen twigs and bracket fungi", debris, plants, ShadowCastingMode.On);
            return RegionPropView.AddTo(parent, slice, scene.RenderedHeightAt, true).RealModelCount;
        }

        private static void AddLeafLitter(RegionWoodlandGeometry mesh, RegionLookScene scene, RegionWoodlandLayout layout, System.Random rng)
        {
            bool surfaceTrail = layout.Preset != RegionWoodlandPreset.NaturePark;
            for (int i = 0; i < 88; i++)
            {
                float south = -19f + 64f * (float)rng.NextDouble();
                float scatter = (float)rng.NextDouble();
                float fringe = surfaceTrail ? layout.TrailWidth(south) - 0.26f + 2.05f * scatter : layout.TrailHalfWidth + 0.10f + 3.1f * scatter;
                float east = layout.TrailEast(south) + ((i & 1) == 0 ? fringe : -fringe);
                if (!layout.TryGround(scene, east, south, out _, out _)) continue;
                for (int j = 0; j < 13; j++)
                {
                    float angle = Mathf.PI * 2f * (float)rng.NextDouble();
                    float x = scene.CenterX + east + 0.66f * ((float)rng.NextDouble() - 0.5f);
                    float z = scene.CenterZ + south + 0.88f * ((float)rng.NextDouble() - 0.5f);
                    float size = 0.05f + 0.16f * (float)rng.NextDouble();
                    var direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * size;
                    float height = scene.RenderedHeightAt(x, z);
                    if (surfaceTrail)
                    {
                        float localZ = z - scene.CenterZ;
                        float localX = x - scene.CenterX;
                        float edge = Mathf.Abs(localX - layout.TrailEast(localZ)) - layout.TrailWidth(localZ);
                        if (edge < -0.28f || rng.NextDouble() > Mathf.InverseLerp(-0.29f, 0.50f, edge) ||
                            !layout.TryGround(scene, localX, localZ, out height, out _)) continue;
                    }
                    var a = new Vector3(x, height + 0.032f, -z);
                    var b = a + direction;
                    b.y = scene.RenderedHeightAt(b.x, -b.z) + 0.019f;
                    var colour = Color32.Lerp(new Color32(91, 62, 40, 255), new Color32(168, 126, 72, 255), (float)rng.NextDouble());
                    mesh.Leaf(a, b, Vector3.Cross(direction, Vector3.up) * 0.23f, colour);
                }
            }
        }
    }
}
