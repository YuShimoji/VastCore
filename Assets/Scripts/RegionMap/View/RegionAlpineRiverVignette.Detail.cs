using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Vastcore.RegionMap
{
    public sealed partial class RegionAlpineRiverVignette
    {
        private const string Boulder = MapResources + "AlpineRock/AlpineBoulders_";
        private const string Fir = MapResources + "AlpineFir/Fir";

        private void BuildCliff()
        {
            Transform ledges = Child(transform, "Fractured right-bank ledges");
            _clay = Own(new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Clay review surface" });
            _clay.SetColor("_BaseColor", new Color(.58f, .56f, .53f));
            _clay.SetFloat("_Smoothness", .16f);

            GameObject bankStone = Require<GameObject>(Assets + "WaterlineCliff");
            Material bankSurface = WaterlineRockMaterial("WaterlineCliff", .84f);
            AddLedge(bankStone, ledges, bankSurface, "Continuous right-bank rock face", new Vector3(9.56f, -.72f, 21.1f),
                new Vector3(19.4f, 5.60f, 6.25f), new Vector3(-3f, -118f - ScanHeading(bankStone), -8f));
            Physics.SyncTransforms();
        }

        private static float ScanHeading(GameObject source)
        {
            MeshFilter filter = source.GetComponentInChildren<MeshFilter>();
            Vector3 average = Vector3.zero;
            foreach (Vector3 n in filter.sharedMesh.normals) average += n;
            average = filter.transform.TransformDirection(average);
            return Mathf.Atan2(average.x, average.z) * Mathf.Rad2Deg;
        }

        private void AddLedge(GameObject scan, Transform parent, Material material, string name,
            Vector3 position, Vector3 size, Vector3 rotation)
        {
            MeshRenderer[] faces = FitModel(scan, parent, name, position, size, Quaternion.Euler(rotation));
            foreach (MeshRenderer face in faces)
            {
                face.sharedMaterial = material;
                _cliffMeshes.Add((face, material));
                var collider = face.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = face.GetComponent<MeshFilter>().sharedMesh;
            }
        }

        private void BuildShore(Material riverStone)
        {
            var rocks = Child(_cover.transform, "Waterline boulders and smaller stone");
            var models = Require<GameObject>(Boulder + "near").GetComponentsInChildren<MeshFilter>()
                .OrderBy(x => x.name, StringComparer.Ordinal).Select(part => part.sharedMesh).ToArray();
            if (models.Length < 7) throw new InvalidOperationException("The vignette requires the seven alpine boulder scans.");

            Material boulder = StoneMaterial("Lichen and cracked stone", Boulder, new Color(.91f, .91f, .86f), .33f);
            Material wet = StoneMaterial("Wet edges of the shallows", Boulder, new Color(.72f, .76f, .75f), .52f);
            AddBoulder(rocks, models[2], boulder, new Vector3(-1.35f, 0f, 4.88f),
                new Vector3(1.40f, .66f, 1.31f), new Vector3(-8f, 36f, 11f));
            GameObject hero = Require<GameObject>(Assets + "WaterlineBoulder");
            Vector3 heroFoot = new Vector3(-.76f, SurfaceHeight(-.76f, 6.42f) - .11f * 1.23f, 6.42f);
            foreach (MeshRenderer face in FitModel(hero, rocks, "Fractured foreground boulder", heroFoot,
                new Vector3(1.98f, 1.23f, 1.56f), Quaternion.Euler(-10f, 27f, -22f)))
                face.sharedMaterial = riverStone;
            AddBoulder(rocks, models[1], wet, new Vector3(1.46f, 0f, 6.05f),
                new Vector3(2.02f, .49f, 1.62f), new Vector3(-6f, -47f, 9f));

            var riffle = new[]
            {
                (-1.65f, 25.80f, 1.24f), (-.13f, 25.85f, 1.66f), (1.75f, 24.75f, 1.08f),
                (3.35f, 22.15f, 1.25f), (5.40f, 20.23f, 1.04f), (6.82f, 18.82f, .87f),
                (-1.7f, 28.4f, 1.29f), (-.29f, 28.3f, 1.88f), (1.52f, 28.22f, .99f),
                (2.84f, 27.2f, 1.18f), (4.21f, 26.2f, .98f), (5.86f, 24.02f, 1.12f)
            };
            var random = new Random(15983);
            for (int i = 0; i < riffle.Length; i++)
            {
                var (x, z, span) = riffle[i];
                float y = Mathf.Max(SurfaceHeight(x, z) - .05f, WaterLevel(z) - .19f);
                AddBoulder(rocks, models[(i + 1) % models.Length], wet, new Vector3(x, y, z),
                    new Vector3(span, span * .43f, span * .74f),
                    new Vector3(-4f, Range(random, -68f, 76f), Range(random, -7f, 8f)), false);
            }

            GameObject pathRubble = Require<GameObject>(Assets + "TrailGravel");
            GameObject smallRubble = Require<GameObject>(Assets + "AngularGravel");
            GameObject riverRubble = Require<GameObject>(Assets + "RiverCobble");
            Material gravelStone = StoneMaterial("Pebble contact material", Assets + "Cliff_", new Color(1.06f, 1.04f, .93f), .25f);
            Material submergedStone = StoneMaterial("Submerged round cobbles", Assets + "Cliff_", new Color(.84f, .88f, .81f), .50f);
            var deposits = Child(rocks, "Path gravel and visible riverbed pebbles");
            for (int i = 0; i < 78; i++)
            {
                float z = Range(random, 2.7f, 15.5f);
                var section = Section(z);
                float x = section.Trail + Range(random, -.89f, .91f);
                float span = Range(random, .11f, .37f) * Mathf.Lerp(1f, .75f, Ramp(8f, 17f, z));
                ScatterGravel(i % 3 == 0 ? pathRubble : smallRubble, deposits, gravelStone, x, z, span, random);
            }
            for (int i = 0; i < 84; i++)
            {
                float z = Range(random, 2.6f, 11.7f);
                var section = Section(z);
                float x = section.Left + Range(random, .13f, 3.21f);
                float span = Range(random, .16f, .52f);
                ScatterGravel(riverRubble, deposits, submergedStone, x, z, span, random);
            }

            var bank = new[] { (-2.2f, 8.1f), (-3.36f, 13.1f), (-4.96f, 16.1f), (-5.41f, 19.1f),
                (-5.21f, 22.7f), (-4.61f, 25.2f), (-3.5f, 29.2f) };
            foreach (var (x, z) in bank)
            {
                float span = Range(random, .48f, .96f);
                AddBoulder(rocks, models[random.Next(models.Length)], boulder, new Vector3(x, 0, z),
                    new Vector3(span, span * .51f, span * .77f), new Vector3(0, Range(random, 0f, 360f), 0));
            }
        }

        private void AddBoulder(Transform parent, Mesh scan, Material surface, Vector3 position, Vector3 size,
            Vector3 rotation, bool restOnBed = true)
        {
            if (restOnBed) position.y = SurfaceHeight(position.x, position.z) - .11f * size.y;
            Transform root = Child(parent, "Alpine boulder scan");
            root.localPosition = position;
            root.localRotation = Quaternion.Euler(rotation);
            Bounds bounds = scan.bounds;
            MeshRenderer mesh = Draw(root, scan.name, scan, surface, true);
            Transform node = mesh.transform;
            node.localScale = FitScale(size, bounds);
            node.localPosition = -Vector3.Scale(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), node.localScale);
        }

        private static void ScatterGravel(GameObject model, Transform parent, Material material, float x, float z,
            float span, Random random)
        {
            float height = span * Range(random, .13f, .25f);
            var position = new Vector3(x, SurfaceHeight(x, z) - .015f, z);
            var size = new Vector3(span, height, span * Range(random, .58f, .95f));
            MeshRenderer[] stones = FitModel(model, parent, "Gravel cluster", position, size,
                Quaternion.Euler(0f, Range(random, 0f, 360f), 0f));
            foreach (MeshRenderer renderer in stones)
                renderer.sharedMaterials = Array.ConvertAll(renderer.sharedMaterials, _ => material);
        }

        private void BuildGrass()
        {
            Material meadow = Own(RegionGrasslandCover.CreateMaterial(RegionGrasslandStyle.Colonies));
            meadow.SetVector("_MeadowLeafTint", new Vector4(1.08f, .97f, .78f, 1f));
            var grass = Child(_cover.transform, "Continuous dry bank grass");
            var cameraRocks = new[]
            {
                (new Vector2(-1.35f, 4.88f), .61f), (new Vector2(-.76f, 6.42f), .83f),
                (new Vector2(1.46f, 6.05f), .77f)
            };
            var random = new Random(34309);
            for (int band = 0; band < 6; band++)
            {
                float spacing = band < 3 ? .205f : .27f;
                var batch = new RegionGrasslandCover.MeadowCurtainMesh();
                for (float row = -2f + band * 5.35f; row < -2f + (band + 1) * 5.35f; row += spacing)
                {
                    float z = row + Range(random, 0f, spacing);
                    var section = Section(z);
                    float visibleLeft = Mathf.Max(-16.8f, -.88f * z - 2.1f);
                    for (float col = visibleLeft; col < section.Left + .32f; col += spacing)
                    {
                        float x = col + Range(random, 0f, spacing);
                        float margin = section.Left - x;
                        float path = Mathf.Abs(x - section.Trail);
                        float open = Noise(x, z, .91f);
                        float edge = Mathf.Lerp(.31f, .63f, open);
                        if (margin < .11f || path < edge) continue;
                        if (margin < 2f && cameraRocks.Any(item => (new Vector2(x, z) - item.Item1).sqrMagnitude < item.Item2 * item.Item2))
                            continue;

                        float growth = Noise(x, z, .47f);
                        float cover = Mathf.Lerp(.87f, .99f, growth);
                        if (random.NextDouble() > cover) continue;
                        float variety = Range(random, 0f, 1f);
                        float tilt = Range(random, 0f, Mathf.PI);
                        float shoulder = Mathf.Lerp(.66f, 1f, Ramp(.49f, .90f, path));
                        float height = Mathf.Lerp(.20f, .37f, growth * .63f + variety * .37f) * shoulder;
                        float width = Mathf.Lerp(.44f, .64f, variety) * shoulder;
                        tilt = tilt * .39f + Noise(x, z, .31f) * 1.28f;
                        height *= Mathf.Lerp(.67f, 1.09f, Noise(x + 2f, z, .84f));
                        width *= Mathf.Lerp(.83f, 1.18f, Noise(x, z - 2f, 1.6f));
                        PlantGrass(batch, x, z, height, width, tilt, growth, variety, band < 3, true);
                    }
                }
                Mesh mesh = batch.ToMesh("Dry meadow section " + band);
                if (mesh) Draw(grass, mesh.name, Own(mesh), meadow, false);
            }

            var verge = new RegionGrasslandCover.MeadowCurtainMesh();
            for (int i = 0; i < 95; i++)
            {
                float z = Range(random, 4.1f, 14.5f);
                float x = Section(z).Left + Range(random, -.27f, .20f);
                if (cameraRocks.Any(item => (new Vector2(x, z) - item.Item1).sqrMagnitude < item.Item2 * item.Item2)) continue;
                PlantGrass(verge, x, z, Range(random, .19f, .42f), Range(random, .18f, .34f),
                    Range(random, 0f, Mathf.PI), .33f, Range(random, 0f, 1f), true);
            }
            Mesh vergeMesh = verge.ToMesh("Fine grass at the waterline");
            if (vergeMesh) Draw(grass, vergeMesh.name, Own(vergeMesh), meadow, false);
        }

        private static void PlantGrass(RegionGrasslandCover.MeadowCurtainMesh mesh, float x, float z,
            float height, float width, float yaw, float growth, float variation, bool detail, bool dryBank = false)
        {
            float slopeX = (SurfaceHeight(x + .08f, z) - SurfaceHeight(x - .08f, z)) / .16f;
            float slopeZ = (SurfaceHeight(x, z + .08f) - SurfaceHeight(x, z - .08f)) / .16f;
            Vector3 n = new Vector3(-slopeX, 1f, -slopeZ).normalized;
            var tint = new Color32((byte)(growth * 255f), (byte)(variation * 255f), 255, detail ? (byte)215 : (byte)88);
            var foot = new Vector3(x, SurfaceHeight(x, z) - .075f * height, z);
            var slope = new Vector2(slopeX, slopeZ);
            if (!dryBank)
            {
                mesh.PlantFineLeaves(foot, n, slope, tint, yaw, width, height);
                return;
            }

            // At ground level use the calibrated meadow atlas; real blades break up its upper edge.
            int atlasTile = variation > .60f ? 0 : 1;
            mesh.Plant(foot, n, slope, tint, yaw, width * 1.13f, height * .75f, atlasTile, true);
            if (detail && variation > .43f)
                mesh.PlantFineLeaves(foot, n, slope, tint, yaw, width * .68f, height * 1.42f, 12);
        }

        private void BuildTrees()
        {
            var canopy = Child(_cover.transform, "Fir crowns above the valley banks");
            GameObject tree = Require<GameObject>(MapResources + "AlpineFir/AlpineFir-near");
            Material bark = StoneMaterial("Fir branch and bark", Fir + "Branches_", new Color(.78f, .72f, .62f), .28f);
            Material needles = StoneMaterial("Dappled fir needles", Fir + "Twigs_", new Color(.54f, .60f, .40f), .35f);
            needles.SetFloat("_Cull", (int)CullMode.Off);
            needles.SetFloat("_AlphaClip", 1f);
            needles.SetFloat("_Cutoff", .39f);
            needles.EnableKeyword("_ALPHATEST_ON");
            needles.SetOverrideTag("RenderType", "TransparentCutout");
            needles.renderQueue = (int)RenderQueue.AlphaTest;

            (float x, float z, float height, float yaw)[] trees =
            {
                (-4.76f, 7.75f, 7.10f, 71f), (-7.4f, 13.2f, 5.75f, 178f),
                (-6.70f, 17.35f, 4.75f, 4f), (-8.6f, 18.65f, 7.20f, 105f),
                (-7.12f, 23.50f, 5.03f, 28f), (-9.0f, 26.2f, 6.9f, 183f),
                (-6.6f, 28.9f, 4.25f, 83f), (-4.74f, 29.3f, 4.35f, 246f),
                (14.2f, 14.65f, 7.65f, 120f), (12.45f, 18.63f, 6.7f, 44f),
                (14.91f, 21.15f, 7.42f, 164f), (11.3f, 20.5f, 6.42f, 5f),
                (10.24f, 23.4f, 7.22f, 86f), (12.8f, 24.8f, 8.13f, 240f),
                (8.0f, 25.24f, 4.95f, 175f), (9.03f, 27.45f, 6.37f, 312f),
                (10.77f, 28.3f, 6.12f, 132f), (6.68f, 29.43f, 5.23f, 203f),
                (7.35f, 29.60f, 6.38f, 24f), (4.93f, 29.96f, 3.25f, 297f)
            };
            foreach (var (x, z, height, yaw) in trees)
            {
                float baseHeight = SurfaceHeight(x, z);
                var ray = new Ray(new Vector3(x, 16f, z), Vector3.down);
                if (Physics.Raycast(ray, out RaycastHit hit, 16f) && hit.collider.transform.IsChildOf(transform))
                    baseHeight = Mathf.Max(baseHeight, hit.point.y);
                Vector3 position = new Vector3(x, baseHeight - .08f, z);
                Vector3 size = new Vector3(height * .55f, height, height * .51f);
                MeshRenderer[] branches = FitModel(tree, canopy, "Alpine fir", position, size, Quaternion.Euler(0, yaw, 0));
                foreach (MeshRenderer branch in branches)
                    branch.sharedMaterials = Array.ConvertAll(branch.sharedMaterials, slot =>
                        slot && slot.name.IndexOf("twigs", StringComparison.OrdinalIgnoreCase) >= 0 ? needles : bark);
            }
        }

        private Material WaterlineRockMaterial(string asset, float value)
        {
            Shader shader = Require<Shader>(Assets + "WaterlineRock");
            var surface = Own(new Material(shader) { name = asset });
            surface.SetTexture("_BaseMap", Require<Texture2D>(Assets + asset + "_Color"));
            surface.SetTexture("_NormalMap", Require<Texture2D>(Assets + asset + "_NormalGL"));
            surface.SetTexture("_SurfaceMap", Require<Texture2D>(Assets + asset + "_Surface"));
            surface.SetFloat("_StoneValue", value);
            surface.SetVector("_ShoreWet", new Vector4(WaterSlope, WaterLevel(0f), .23f, .91f));
            return surface;
        }

        private Material StoneMaterial(string label, string root, Color tint, float smoothness)
        {
            var material = Own(new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = label });
            material.SetTexture("_BaseMap", Require<Texture2D>(root + "Color"));
            material.SetTexture("_BumpMap", Require<Texture2D>(root + "NormalGL"));
            Texture2D mask = Require<Texture2D>(root + "mask");
            material.SetTexture("_MetallicGlossMap", mask);
            material.SetTexture("_OcclusionMap", mask);
            material.SetColor("_BaseColor", tint);
            material.SetFloat("_Smoothness", smoothness);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");
            return material;
        }

        private static Vector3 FitScale(Vector3 size, Bounds bbox) => new Vector3(
            size.x / Mathf.Max(.0001f, bbox.size.x), size.y / Mathf.Max(.0001f, bbox.size.y), size.z / Mathf.Max(.0001f, bbox.size.z));

        private static MeshRenderer[] FitModel(GameObject asset, Transform parent, string label, Vector3 position,
            Vector3 size, Quaternion rotation)
        {
            Transform root = Child(parent, label);
            Transform holder = Child(root, "Model bounds");
            GameObject model = Instantiate(asset, holder, false);
            MeshRenderer[] renderers = model.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length == 0) throw new InvalidOperationException("No geometry in " + asset.name);
            var bounds = new Bounds();
            bool first = true;
            foreach (MeshRenderer renderer in renderers)
            {
                Bounds local = renderer.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x,
                        (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z);
                    corner = holder.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                    if (first)
                    {
                        bounds = new Bounds(corner, Vector3.zero);
                        first = false;
                    }
                    else bounds.Encapsulate(corner);
                }
            }
            holder.localScale = FitScale(size, bounds);
            holder.localPosition = -Vector3.Scale(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), holder.localScale);
            root.SetLocalPositionAndRotation(position, rotation);
            return renderers;
        }

        private static float Range(Random random, float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
    }
}
