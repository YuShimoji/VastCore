using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>設定と部品から、骨付きの1つのメッシュ・1枚の絵・揺れる骨を作る。</summary>
    public static class CharacterBuilder
    {
        public const string ShaderName = "Vastcore/RegionCharacter";
        private const int AtlasWidth = 2048;
        private const int Gutter = 4;

        private sealed class Item
        {
            public CharacterShape Shape;
            public CharacterSurface Surface;
            public CharacterPart Part;
            public string Slot;
            public bool Owner;       // 左右の形は右の絵を共有する
            public Item Source;
            public RectInt Tile;
        }

        private sealed class Buffers
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Color> Colors = new List<Color>();
            public readonly List<BoneWeight> Weights = new List<BoneWeight>();
            public readonly List<int> Triangles = new List<int>();

            public int Add(Vector3 p, Vector3 n, Vector2 uv, Color color, BoneWeight weight)
            {
                Vertices.Add(p); Normals.Add(n); Uvs.Add(uv); Colors.Add(color); Weights.Add(weight);
                return Vertices.Count - 1;
            }
        }

        public static CharacterRig Build(CharacterLibrary library, CharacterRecipe recipe, Transform parent)
        {
            var skeleton = new CharacterSkeleton(recipe.body);
            var chains = new List<CharacterChain>();
            var items = Collect(library, recipe, skeleton, chains);
            var atlas = PaintAtlas(items, skeleton, recipe);
            var root = new GameObject("Character " + recipe.id) { hideFlags = HideFlags.DontSave };
            root.transform.SetParent(parent, false);
            try
            {
                var bones = MakeBones(root.transform, skeleton);
                var mesh = MakeMesh(items, skeleton, bones, root.transform, atlas);
                var shader = Shader.Find(ShaderName) ?? Resources.Load<Shader>("Characters/RegionCharacter");
                if (shader == null) throw new InvalidOperationException("シェーダー " + ShaderName + " が無い");
                var material = new Material(shader) { hideFlags = HideFlags.DontSave, name = recipe.id };
                material.SetTexture("_BaseMap", atlas);
                var body = new GameObject("Body") { hideFlags = HideFlags.DontSave };
                body.transform.SetParent(root.transform, false);
                var renderer = body.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.bones = bones;
                renderer.rootBone = bones[0];
                renderer.sharedMaterial = material;
                renderer.updateWhenOffscreen = true;
                var rig = root.AddComponent<CharacterRig>();
                rig.ArmSwing = library.Resolve(recipe).Min(r => r.part.armSwing);
                rig.Bind(skeleton, bones, chains, renderer, new UnityEngine.Object[] { mesh, atlas, material });
                return rig;
            }
            catch
            {
                Release(root);
                Release(atlas);
                throw;
            }
        }

        internal static void Release(UnityEngine.Object item)
        {
            if (item == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(item); else UnityEngine.Object.DestroyImmediate(item);
        }

        private static List<Item> Collect(CharacterLibrary library, CharacterRecipe recipe, CharacterSkeleton skeleton, List<CharacterChain> chains)
        {
            var resolved = library.Resolve(recipe).ToList();
            var hidden = new HashSet<string>(resolved.SelectMany(r => r.part.hides), StringComparer.Ordinal);
            var items = new List<Item>();
            foreach (var (slot, use, part) in resolved)
            {
                var pivot = part.shapes.Length > 0 ? PivotOf(part, skeleton) : Vector3.zero;
                foreach (var shape in part.shapes)
                {
                    if (slot == "body" && shape.region.Length > 0 && hidden.Contains(shape.region)) continue;
                    if (shape.kind != "loft" && shape.kind != "braid" && shape.kind != "fringe")
                        throw new FormatException("部品 " + part.id + " の形 " + shape.id + " の種類 " + shape.kind + " は無い");
                    Item first = null;
                    for (int m = 0; m < (shape.mirror ? 2 : 1); m++)
                    {
                        CharacterSurface surface;
                        var host = shape.host.Length == 0 ? null : items.FirstOrDefault(i => i.Part == part && i.Shape.id == shape.host && (i.Surface.Mirrored == (m == 1) || !i.Shape.mirror));
                        if (shape.kind == "fringe" || shape.host.Length > 0)
                        {
                            if (host == null) throw new FormatException("部品 " + part.id + " の形 " + shape.id + " の付け先 " + shape.host + " が前に無い");
                        }
                        if (shape.kind == "fringe") surface = host.Surface;
                        else
                        {
                            surface = new CharacterSurface(shape, skeleton, use, pivot, m == 1) { Host = host?.Surface };
                            surface.AddSway(skeleton, "Sway." + slot + "." + shape.id, chains);
                        }
                        var item = new Item { Shape = shape, Surface = surface, Part = part, Slot = slot, Owner = m == 0, Source = first };
                        if (m == 0) first = item;
                        items.Add(item);
                    }
                }
            }
            return items;
        }

        private static Vector3 PivotOf(CharacterPart part, CharacterSkeleton skeleton)
        {
            var shape = part.shapes[0];
            if (shape.rings.Length == 0) return Vector3.zero;
            var ring = shape.rings[0];
            var bone = skeleton.Bones[skeleton.Index(ring.b)];
            return bone.Position + (bone.End - bone.Position) * ring.t + new Vector3(ring.x, ring.y, ring.z);
        }

        // ---- 絵 ----

        private static Texture2D PaintAtlas(List<Item> items, CharacterSkeleton skeleton, CharacterRecipe recipe)
        {
            var owners = items.Where(i => i.Owner).ToList();
            foreach (var item in owners)
            {
                bool plain = item.Shape.paint.Length == 0 || item.Shape.kind != "loft";
                var size = item.Shape.tex != null && item.Shape.tex.Length == 2 ? new Vector2Int(item.Shape.tex[0], item.Shape.tex[1])
                    : plain ? new Vector2Int(8, 8) : new Vector2Int(128, 128);
                item.Tile = new RectInt(0, 0, Mathf.Clamp(size.x, 8, AtlasWidth - 2 * Gutter), Mathf.Clamp(size.y, 8, 1024));
            }
            int x = 0, y = 0, shelf = 0;
            foreach (var item in owners.OrderByDescending(i => i.Tile.height).ThenByDescending(i => i.Tile.width))
            {
                int w = item.Tile.width + 2 * Gutter, h = item.Tile.height + 2 * Gutter;
                if (x + w > AtlasWidth) { x = 0; y += shelf; shelf = 0; }
                item.Tile = new RectInt(x + Gutter, y + Gutter, item.Tile.width, item.Tile.height);
                x += w;
                shelf = Mathf.Max(shelf, h);
            }
            int height = Mathf.Max(256, Mathf.NextPowerOfTwo(y + shelf));
            if (height > 4096) throw new InvalidOperationException("部品の絵が大きすぎる（" + height + " px）。tex を小さくする");
            var pixels = new Color32[AtlasWidth * height];
            foreach (var item in owners)
            {
                var tile = item.Tile;
                Func<string, Color> colorOf = key => CharacterLibrary.ColorOf(recipe, item.Slot, item.Part, key);
                Color[] art;
                if (item.Shape.kind == "loft") art = CharacterPainter.Paint(item.Surface, skeleton, colorOf, tile.width, tile.height);
                else
                {
                    var flat = colorOf(item.Shape.color);
                    flat.a = 0f;
                    art = Enumerable.Repeat(flat, tile.width * tile.height).ToArray();
                    // 三つ編みの絵は縦に、編み目の谷（暗い）から束の表（明るい）まで
                    if (item.Shape.kind == "braid")
                        for (int k = 0; k < art.Length; k++)
                        {
                            float up = (k / tile.width) / (tile.height - 1f);
                            art[k] = up < 0.5f ? Color.Lerp(flat * 0.45f, flat, up * 2f) : Color.Lerp(flat, Color.Lerp(flat, Color.white, 0.20f), up * 2f - 1f);
                            art[k].a = 0f;
                        }
                }
                for (int j = -Gutter; j < tile.height + Gutter; j++)
                    for (int i = -Gutter; i < tile.width + Gutter; i++)
                        pixels[(tile.y + j) * AtlasWidth + tile.x + i] =
                            art[Mathf.Clamp(j, 0, tile.height - 1) * tile.width + Mathf.Clamp(i, 0, tile.width - 1)];
            }
            foreach (var item in items) if (!item.Owner) item.Tile = item.Source.Tile;
            var texture = new Texture2D(AtlasWidth, height, TextureFormat.RGBA32, 3, false)
            {
                hideFlags = HideFlags.DontSave, name = recipe.id + " atlas", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 4
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            return texture;
        }

        // ---- 骨と形 ----

        private static Transform[] MakeBones(Transform root, CharacterSkeleton skeleton)
        {
            var bones = new Transform[skeleton.Bones.Count];
            var frame = new GameObject("Skeleton") { hideFlags = HideFlags.DontSave }.transform;
            frame.SetParent(root, false);
            frame.localScale = Vector3.one * skeleton.Scale;
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = skeleton.Bones[i];
                var t = new GameObject(bone.Name) { hideFlags = HideFlags.DontSave }.transform;
                t.SetParent(bone.Parent < 0 ? frame : bones[bone.Parent], false);
                t.localPosition = bone.Position - (bone.Parent < 0 ? Vector3.zero : skeleton.Bones[bone.Parent].Position);
                bones[i] = t;
            }
            return bones;
        }

        private static Mesh MakeMesh(List<Item> items, CharacterSkeleton skeleton, Transform[] bones, Transform root, Texture2D atlas)
        {
            var buffers = new Buffers();
            foreach (var item in items)
            {
                if (item.Shape.kind == "braid") AddBraid(buffers, item, atlas);
                else if (item.Shape.kind == "fringe") AddFringe(buffers, item, atlas);
                else AddLoft(buffers, item, atlas);
            }
            float scale = skeleton.Scale;
            for (int i = 0; i < buffers.Vertices.Count; i++) buffers.Vertices[i] *= scale;
            var mesh = new Mesh { name = "Character", hideFlags = HideFlags.DontSave, indexFormat = buffers.Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(buffers.Vertices);
            mesh.SetNormals(buffers.Normals);
            mesh.SetUVs(0, buffers.Uvs);
            mesh.SetColors(buffers.Colors);
            mesh.boneWeights = buffers.Weights.ToArray();
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * root.localToWorldMatrix).ToArray();
            mesh.SetTriangles(buffers.Triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Vector2 TileUv(RectInt tile, Texture2D atlas, float u, float v)
        {
            return new Vector2((tile.x + u * tile.width) / atlas.width, (tile.y + v * tile.height) / atlas.height);
        }

        private static void AddLoft(Buffers buffers, Item item, Texture2D atlas)
        {
            var surface = item.Surface;
            var shape = item.Shape;
            int cols = Mathf.Max(3, shape.sides), rows = Mathf.Max(1, (shape.rings.Length - 1) * Mathf.Max(1, shape.sub));
            var grid = new Vector3[rows + 1, cols + 1];
            var angle = new float[cols + 1];
            var along = new float[rows + 1, cols + 1];
            for (int j = 0; j <= cols; j++)
            {
                angle[j] = Mathf.Lerp(surface.ArcFrom, surface.ArcTo, j / (float)cols);
                float from = surface.StartAt(angle[j]), to = surface.HemAt(angle[j]);
                for (int i = 0; i <= rows; i++)
                {
                    along[i, j] = Mathf.Lerp(from, to, i / (float)rows);
                    grid[i, j] = surface.Point(angle[j], along[i, j]);
                }
            }
            var middle = Vector3.zero;
            for (int i = 0; i <= rows; i++) middle += surface.Center(i / (float)rows);
            middle /= rows + 1;
            float flip = surface.Mirrored ? -1f : 1f;
            var color = new Color(shape.gloss, shape.outline * 0.5f, shape.round, 1f);
            int first = buffers.Vertices.Count;
            for (int i = 0; i <= rows; i++)
                for (int j = 0; j <= cols; j++)
                {
                    int jl = j > 0 ? j - 1 : surface.Closed ? cols - 1 : 0, jr = j < cols ? j + 1 : surface.Closed ? 1 : cols;
                    var across = grid[i, jr] - grid[i, jl];
                    var down = grid[Mathf.Min(rows, i + 1), j] - grid[Mathf.Max(0, i - 1), j];
                    var normal = Vector3.Cross(down, across) * flip;
                    if (normal.sqrMagnitude < 1e-14f) normal = i == 0 ? surface.Center(0f) - surface.Center(0.05f) : surface.Center(1f) - surface.Center(0.95f);
                    normal = normal.normalized;
                    if (shape.round > 0f) normal = Vector3.Lerp(normal, (grid[i, j] - middle).normalized, shape.round).normalized;
                    buffers.Add(grid[i, j], normal, TileUv(item.Tile, atlas, surface.ToU(angle[j]), along[i, j]), color, surface.WeightsAt(angle[j], along[i, j]).ToBoneWeight());
                }
            for (int i = 0; i < rows; i++)
                for (int j = 0; j < cols; j++)
                {
                    int a = first + i * (cols + 1) + j;
                    Quad(buffers.Triangles, a, a + cols + 1, a + 1, a + cols + 2, surface.Mirrored);
                }
            if (shape.cap == "start" || shape.cap == "both") AddCap(buffers, item, atlas, first, cols, 0f, true, color);
            if (shape.cap == "end" || shape.cap == "both") AddCap(buffers, item, atlas, first + rows * (cols + 1), cols, 1f, false, color);
        }

        private static void Quad(List<int> triangles, int a, int below, int right, int belowRight, bool flip)
        {
            if (flip) { triangles.Add(a); triangles.Add(right); triangles.Add(below); triangles.Add(right); triangles.Add(belowRight); triangles.Add(below); }
            else { triangles.Add(a); triangles.Add(below); triangles.Add(right); triangles.Add(right); triangles.Add(below); triangles.Add(belowRight); }
        }

        private static void AddCap(Buffers buffers, Item item, Texture2D atlas, int row, int cols, float v, bool start, Color color)
        {
            var surface = item.Surface;
            var normal = (start ? surface.Center(0f) - surface.Center(0.05f) : surface.Center(1f) - surface.Center(0.95f)).normalized;
            var center = Vector3.zero;
            for (int j = 0; j < cols; j++) center += buffers.Vertices[row + j];
            center /= cols;
            var uv = TileUv(item.Tile, atlas, 0.5f, v);
            int middle = buffers.Add(center, normal, uv, color, buffers.Weights[row]);
            int first = buffers.Vertices.Count;
            for (int j = 0; j <= cols; j++) buffers.Add(buffers.Vertices[row + j], normal, uv, color, buffers.Weights[row + j]);
            for (int j = 0; j < cols; j++)
            {
                buffers.Triangles.Add(middle);
                bool flip = start == surface.Mirrored;
                buffers.Triangles.Add(first + (flip ? j + 1 : j));
                buffers.Triangles.Add(first + (flip ? j : j + 1));
            }
        }

        /// <summary>三つ編み。中心線に沿って 3 本の束を、横に 1 回・前後に 2 回振れる線で編む。</summary>
        private static void AddBraid(Buffers buffers, Item item, Texture2D atlas)
        {
            var surface = item.Surface;
            var shape = item.Shape;
            int rows = Mathf.Max(24, Mathf.RoundToInt(shape.turns * 12f));
            const int cols = 10;
            var color = new Color(shape.gloss, shape.outline * 0.5f, 0f, 1f);
            for (int strand = 0; strand < 3; strand++)
            {
                Vector3 Middle(float v)
                {
                    float phase = v * shape.turns * 2f * Mathf.PI + strand * 2f * Mathf.PI / 3f;
                    float r = surface.Radius(v);
                    return surface.Frame(v, 0.52f * r * Mathf.Sin(phase), 0.30f * r * Mathf.Sin(2f * phase));
                }
                int first = buffers.Vertices.Count;
                for (int i = 0; i <= rows; i++)
                {
                    float v = i / (float)rows;
                    var p = Middle(v);
                    var tangent = (Middle(Mathf.Min(1f, v + 0.004f)) - Middle(Mathf.Max(0f, v - 0.004f))).normalized;
                    var side = Vector3.Cross(tangent, Vector3.forward).normalized;
                    if (side.sqrMagnitude < 0.5f) side = Vector3.right;
                    var front = Vector3.Cross(side, tangent);
                    float radius = surface.Radius(v) * 0.56f;
                    var weight = surface.WeightsAt(0f, v).ToBoneWeight();
                    for (int j = 0; j <= cols; j++)
                    {
                        float a = j * 2f * Mathf.PI / cols;
                        var n = side * Mathf.Cos(a) + front * Mathf.Sin(a);
                        var at = p + side * (Mathf.Cos(a) * radius) + front * (Mathf.Sin(a) * radius * 0.8f);
                        float outer = Mathf.InverseLerp(0.45f, 0.95f, Vector3.Distance(at, surface.Center(v)) / Mathf.Max(1e-4f, surface.Radius(v)));
                        buffers.Add(at, n, TileUv(item.Tile, atlas, 0.5f, Mathf.Lerp(0.06f, 0.94f, outer)), color, weight);
                    }
                }
                for (int i = 0; i < rows; i++)
                    for (int j = 0; j < cols; j++)
                    {
                        int a = first + i * (cols + 1) + j;
                        // 外向きになる並びを、実際の法線で決める（左右反転でも正しくなる）
                        var face = Vector3.Cross(buffers.Vertices[a + cols + 1] - buffers.Vertices[a], buffers.Vertices[a + 1] - buffers.Vertices[a]);
                        Quad(buffers.Triangles, a, a + cols + 1, a + 1, a + cols + 2, Vector3.Dot(face, buffers.Normals[a]) < 0f);
                    }
            }
        }

        /// <summary>付け先の裾に並ぶ房。重みは裾と同じなので、布と一緒に揺れる。</summary>
        private static void AddFringe(Buffers buffers, Item item, Texture2D atlas)
        {
            var surface = item.Surface;
            var shape = item.Shape;
            float from = shape.arc != null && shape.arc.Length == 2 ? shape.arc[0] : surface.ArcFrom;
            float to = shape.arc != null && shape.arc.Length == 2 ? shape.arc[1] : surface.ArcTo;
            var color = new Color(shape.gloss, shape.outline * 0.5f, 0f, 1f);
            float[] radii = { 0.55f, 1f, 0.6f, 1.15f, 0.85f };
            float[] drops = { -0.08f, 0.10f, 0.26f, 0.60f, 1f };
            const int cols = 6;
            for (int k = 0; k < shape.count; k++)
            {
                float a = Mathf.Lerp(from, to, (k + 0.5f) / shape.count);
                if (surface.Closed && a > 180f) a -= 360f;
                float hem = surface.HemAt(a);
                var top = surface.Point(a, hem);
                var weight = surface.WeightsAt(a, hem).ToBoneWeight();
                int first = buffers.Vertices.Count;
                for (int i = 0; i < drops.Length; i++)
                    for (int j = 0; j <= cols; j++)
                    {
                        float r = j * 2f * Mathf.PI / cols;
                        var n = new Vector3(Mathf.Cos(r), 0f, Mathf.Sin(r));
                        buffers.Add(top + Vector3.down * (drops[i] * shape.drop) + n * (radii[i] * shape.size), n, TileUv(item.Tile, atlas, 0.5f, 0.5f), color, weight);
                    }
                for (int i = 0; i < drops.Length - 1; i++)
                    for (int j = 0; j < cols; j++)
                    {
                        int v = first + i * (cols + 1) + j;
                        Quad(buffers.Triangles, v, v + cols + 1, v + 1, v + cols + 2, true);
                    }
            }
        }
    }
}
