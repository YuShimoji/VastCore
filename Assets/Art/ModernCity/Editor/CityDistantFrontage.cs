using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.ModernCity.Editor
{
    internal static class CityDistantFrontage
    {
        internal const string GroupName = "Distant street frontage";
        private const string Masonry = "Distant masonry frontage";
        private const string Glazed = "Distant glazed frontage";

        internal static void Bake(CityKitAssets kit, CityPalette p)
        {
            kit.Bake(CityKitAssets.Buildings, Masonry, m =>
            {
                Volume(m, p.Stone, p.Dark, new Vector2(0, 0), 18, 13, 0, 3);
                Volume(m, p.Concrete, p.Blue, new Vector2(-2.1f, 1.6f), 11, 9, 3, 2);
            });
            kit.Bake(CityKitAssets.Buildings, Glazed, m =>
            {
                Volume(m, p.Concrete, p.Dark, new Vector2(0, 0), 20, 13, 0, 1);
                Volume(m, p.Blue, p.Dark, new Vector2(1.6f, 0.65f), 15, 11, 1, 4, true);
                m.Box(p.Concrete, new Vector3(-2.2f, 15.96f, 2.4f), new Vector3(5.3f, 1.92f, 5.1f));
            });
        }

        internal static void Assemble(CityKitAssets kit, Transform city)
        {
            var root = CityKitAssets.Group(GroupName, city, Vector3.zero).transform;
            // Place beyond the paved routes and independent of the kit's walkable plot list.
            Place(Masonry, 143, -4, 90, new Vector3(1.21f, 1.02f, 1.04f));
            Place(Glazed, 157, 23, 90, new Vector3(1.32f, 1.13f, 1.16f));
            Place(Masonry, 144, 49, 90, new Vector3(1.02f, 0.82f, 1.16f));
            Place(Masonry, 152, -32, 90, new Vector3(1.37f, 0.74f, 1.08f));
            Place(Glazed, 125, -60, 170, new Vector3(1.13f, 0.89f, 1.13f));
            Place(Glazed, 105, 65, 0, new Vector3(1.27f, 0.82f, 1.1f));
            Place(Masonry, 65, 70, 0, new Vector3(1.46f, 0.97f, 1.28f));
            Place(Glazed, 35, 63, 0, new Vector3(1.1f, 0.66f, 1.05f));
            Place(Masonry, 4, 69, 0, new Vector3(1.38f, 1.13f, 1.2f));
            Place(Glazed, -29, 64, 5, new Vector3(1.22f, 1.16f, 1.06f));
            Place(Masonry, -57, 55, 0, new Vector3(1.22f, 0.67f, 1.05f));
            Place(Masonry, -76, 18, -90, new Vector3(1.48f, 0.84f, 1.16f));
            Place(Glazed, -72, -40, -88, new Vector3(1.3f, 0.81f, 1.24f));
            Place(Masonry, -50, -61, 180, new Vector3(1.25f, 0.78f, 1.2f));
            Place(Glazed, -23, -68, 180, new Vector3(1.1f, 0.63f, 1.02f));
            Place(Masonry, 9, -78, 171, new Vector3(1.37f, 0.81f, 1.24f));

            void Place(string name, float x, float z, float yaw, Vector3 scale)
            {
                var frontage = kit.Place(CityKitAssets.Buildings, name, root, new Vector3(x, -0.06f, z), yaw);
                frontage.transform.localScale = scale;
                frontage.GetComponent<MeshRenderer>().lightProbeUsage = LightProbeUsage.Off;
            }
        }

        // Solid opaque bands give the far building street-facing openings on all four sides in one mesh.
        private static void Volume(CityModel m, Material wall, Material glass, Vector2 centre,
            float width, float depth, int firstFloor, int floors, bool ribbon = false)
        {
            const float storey = CityBuildingKit.Storey;
            float baseY = firstFloor * storey;
            float height = floors * storey;
            m.Box(wall, new Vector3(centre.x, baseY + height * 0.5f, centre.y), new Vector3(width, height, depth));
            m.Box(wall, new Vector3(centre.x, baseY + height + 0.12f, centre.y),
                new Vector3(width + 0.35f, 0.24f, depth + 0.35f));

            for (int floor = 0; floor < floors; floor++)
            {
                float y = baseY + floor * storey + 1.53f;
                float opening = ribbon ? 1.86f : 1.52f;
                Strips(width, depth, false);
                Strips(depth, width, true);

                void Strips(float along, float across, bool sideWall)
                {
                    int count = ribbon ? 2 : Mathf.FloorToInt(along / 3);
                    float stride = along / count;
                    for (int bay = 0; bay < count; bay++)
                    {
                        float a = (bay + 0.5f) * stride - along * 0.5f;
                        float window = ribbon ? stride * 0.91f : stride * 0.63f;
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            float b = sign * (across * 0.5f + 0.018f);
                            var position = new Vector3(centre.x + (sideWall ? b : a), y,
                                centre.y + (sideWall ? a : b));
                            var alongFace = (sideWall ? Vector3.forward : Vector3.right) * (window * 0.5f);
                            var up = Vector3.up * (opening * 0.5f);
                            var bottomLeft = position - alongFace - up;
                            var topLeft = position - alongFace + up;
                            var topRight = position + alongFace + up;
                            var bottomRight = position + alongFace - up;
                            if (sideWall ? sign > 0 : sign < 0)
                                m.Quad(glass, bottomLeft, topLeft, topRight, bottomRight);
                            else
                                m.Quad(glass, bottomRight, topRight, topLeft, bottomLeft);
                        }
                    }
                }
            }
        }
    }
}
