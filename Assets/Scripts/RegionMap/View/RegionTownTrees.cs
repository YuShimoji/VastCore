using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 街の木を、林・道路と同じ共通部品で立てる（段9 の3巡目）。位置と大きさは 2D の地図の木（RegionTownSolids が集める）。
    /// 道路サンプルと同じ塊2つの樹冠（RegionWoodlandGeometry.Crown）で、近景は幹のある近い型と木の下の丸い影の板、
    /// 中景は遠い型。材質は林のサンプルと同じ。遠景は地面の地図の色だけ。
    /// 型はワーカーでも作れる（UnityEngine の Mesh には触れない）。Mesh にするのはメインスレッド。
    /// </summary>
    internal static class RegionTownTrees
    {
        /// <summary>まとめて 1 つのメッシュにする正方形の一辺（m）。視錐台の外を描かずに済む大きさ。</summary>
        internal const float TileMeters = 256f;

        private const int CrownVariations = 8;
        // 0.68〜0.90 は RegionParkFoliage で葉の塊（0.90 以上は樹皮として扱われる）
        private const byte CrownLeafAlpha = 190;
        private const byte ShadowStrength = 200;

        private static readonly object s_lock = new object();
        private static readonly Dictionary<int, (RegionWoodlandGeometry Geometry, float Radius)> s_forms =
            new Dictionary<int, (RegionWoodlandGeometry, float)>();
        // 街の木の樹高は樹冠の半径の 2.6 倍以上（2巡目の値。幹が見え、樹冠が地面に座らない）
        private const float HeightPerRadius = 2.6f;
        private static Material s_plants;
        private static Material s_shadows;

        internal sealed class Tile
        {
            public Vector2Int Key;
            public RegionWoodlandGeometry Trees;
            public RegionWoodlandGeometry Shadows;
            /// <summary>近景の写実の街路樹（段9-2、<see cref="RegionStreetTrees"/>）の置き場所。プレハブがあれば Trees の代わりに使う。</summary>
            public List<RegionStreetTrees.Placement> Placements;
        }

        /// <summary>チャンク（または中景の区画）の左上を原点にした Unity の座標（南を -Z）で、木の型を並べる。</summary>
        internal static List<Tile> Build(RegionTownTree[] trees, double originEast, double originSouth, bool near)
        {
            var tiles = new Dictionary<Vector2Int, Tile>();
            if (trees == null) return new List<Tile>();
            foreach (RegionTownTree t in trees)
            {
                float east = (float)(t.X - originEast), south = (float)(t.Y - originSouth);
                var key = new Vector2Int(Mathf.FloorToInt(east / TileMeters), Mathf.FloorToInt(south / TileMeters));
                if (!tiles.TryGetValue(key, out Tile tile))
                    tiles.Add(key, tile = new Tile { Key = key, Trees = new RegionWoodlandGeometry() });
                uint k = t.Key;
                float yaw = 360f * RegionNoise.Hash01((int)(k & 0xffff), (int)(k >> 16), 911u);
                var root = new Vector3(east, t.Ground - 0.1f, -south);
                // 高さは街の木の比で決め、横は型の樹冠の実際の半径を地図の樹冠の半径に合わせる
                var (geometry, radius) = Crown((int)(k % CrownVariations), !near);
                float height = Mathf.Max(t.Height, t.Radius * HeightPerRadius);
                tile.Trees.Append(geometry, root, height, Mathf.Max(height, t.Radius / radius), yaw);
                if (near)
                {
                    (tile.Shadows ??= new RegionWoodlandGeometry()).AddShadowDisc(root, t.Radius * 1.2f, height * 0.62f);
                    (tile.Placements ??= new List<RegionStreetTrees.Placement>()).Add(
                        new RegionStreetTrees.Placement(root, height, t.Radius, yaw));
                }
            }
            return new List<Tile>(tiles.Values);
        }

        /// <summary>
        /// 型と、その樹冠の横の半径（高さ 1 あたり、頂点から測る）。
        /// 林の公園の木（Plant NaturePark）は細い幹に高く疎な樹冠で想定図の丸い街路樹にならず、詳細形（1 本約 3,030 三角形）は
        /// 着地が間に合わなかったため、近景も道路サンプルの樹冠の近い型にした（2026-11-29 本人選択）。
        /// </summary>
        private static (RegionWoodlandGeometry, float) Crown(int variation, bool distant) =>
            Cached((distant ? -1 : -101) - variation, () => RegionWoodlandGeometry.Crown(variation, distant, CrownLeafAlpha));

        private static (RegionWoodlandGeometry, float) Cached(int id, System.Func<RegionWoodlandGeometry> make)
        {
            lock (s_lock)
            {
                if (!s_forms.TryGetValue(id, out var entry))
                {
                    RegionWoodlandGeometry geometry = make();
                    entry = (geometry, Mathf.Max(0.05f, geometry.CrownRadius()));
                    s_forms.Add(id, entry);
                }
                return entry;
            }
        }

        /// <summary>木の板（1 枚 2 三角形）。中心の高さと濃さは頂点の色に入れ、ずらしはシェーダーが太陽から決める。</summary>
        private static void AddShadowDisc(this RegionWoodlandGeometry geometry, Vector3 root, float radius, float crownHeight)
        {
            var colour = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(crownHeight / 0.25f), 0, 255), 0, 0, ShadowStrength);
            Vector3 centre = root + Vector3.up * 0.35f;
            int a = geometry.Add(centre + new Vector3(-radius, 0f, -radius), Vector3.up, colour, new Vector2(-1f, -1f));
            int b = geometry.Add(centre + new Vector3(radius, 0f, -radius), Vector3.up, colour, new Vector2(1f, -1f));
            int c = geometry.Add(centre + new Vector3(radius, 0f, radius), Vector3.up, colour, new Vector2(1f, 1f));
            int d = geometry.Add(centre + new Vector3(-radius, 0f, radius), Vector3.up, colour, new Vector2(-1f, 1f));
            geometry.Tri(a, c, b);
            geometry.Tri(a, d, c);
        }

        /// <summary>林のサンプルと同じ材質（RegionParkFoliage、CC0 の樹皮と葉）。</summary>
        internal static Material PlantMaterial()
        {
            if (s_plants == null) s_plants = RegionWoodlandView.CreatePlantMaterial("Town trees");
            return s_plants;
        }

        internal static Material ShadowMaterial()
        {
            if (s_shadows == null)
            {
                Shader shader = Resources.Load<Shader>("RegionMap3D/RegionTreeContactShadow");
                if (shader != null && shader.isSupported)
                    s_shadows = new Material(shader) { name = "Town tree contact shadows", hideFlags = HideFlags.DontSave };
            }
            return s_shadows;
        }

        /// <summary>メインスレッドで、タイルを親の下のメッシュにする。作ったメッシュは meshes に足す（持ち主が破棄する）。</summary>
        internal static int Attach(Transform parent, List<Tile> tiles, bool near, List<Mesh> meshes)
        {
            int triangles = 0;
            if (tiles == null || tiles.Count == 0) return 0;
            var group = new GameObject(near ? "Town trees" : "Town trees (mid)");
            group.transform.SetParent(parent, false);
            bool realistic = near && RegionStreetTrees.Prefab != null;
            foreach (Tile tile in tiles)
            {
                string name = $"{tile.Key.x},{tile.Key.y}";
                if (realistic && tile.Placements != null)
                    triangles += RegionStreetTrees.Attach(group.transform, tile.Placements);
                else
                    triangles += Add(group.transform, name, tile.Trees, PlantMaterial(),
                        near ? ShadowCastingMode.On : ShadowCastingMode.Off, meshes);
                Material shadows = near ? ShadowMaterial() : null;
                if (shadows != null && tile.Shadows != null)
                    triangles += Add(group.transform, name + " shadows", tile.Shadows, shadows, ShadowCastingMode.Off, meshes);
            }
            return triangles;
        }

        private static int Add(Transform parent, string name, RegionWoodlandGeometry geometry, Material material,
            ShadowCastingMode cast, List<Mesh> meshes)
        {
            if (geometry == null || geometry.TriangleCount == 0) return 0;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Mesh mesh = geometry.ToMesh(name);
            mesh.UploadMeshData(true);
            meshes.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = cast;
            renderer.receiveShadows = material != s_shadows;
            return geometry.TriangleCount;
        }
    }
}
