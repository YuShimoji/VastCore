using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 近景のチャンクの街路（R1）を描く。メッシュは Core の <see cref="RegionStreetMesh"/> がワーカーで作り、
    /// ここでは Unity の座標（南を -Z）への写しと接線をワーカーで詰め、主スレッドで 4 つの面のサブメッシュにする。
    /// 材質は UrbanMainStreet の舗装・縁石・歩道・標示の写し（Resources/RegionMap3D/Streets、Player にも入る）。
    /// </summary>
    internal static class RegionStreetView
    {
        private static readonly string[] MaterialNames = { "Asphalt", "Concrete", "Footpath", "Paint" };
        private static Material[] s_materials;

        /// <summary>
        /// 街路を立体の道路にするか。起動引数 <c>-regionStreets true</c> で入れる（Play Mode のドメイン再読み込みを
        /// またぐため引数から読む）。Unity での確認が済むまでは既定で切り、他のラインの撮影を変えない。
        /// </summary>
        internal static bool Enabled = Argument();

        private static bool Argument()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-regionStreets") return args[i + 1] == "true";
            return false;
        }

        internal sealed class Parts
        {
            public Vector3[] Positions, Normals;
            public Vector4[] Tangents;
            public Vector2[] Uv;
            public int[][] Indices;
        }

        /// <summary>ワーカーで Unity の配列へ詰める。接線は UV の向きから三角形ごとに足し合わせる（標示と縁石の法線の模様の向き）。</summary>
        internal static Parts Prepare(RegionStreetMeshData data)
        {
            if (data == null || data.TriangleCount == 0) return null;
            int count = data.Positions.Length / 3;
            var parts = new Parts
            {
                Positions = new Vector3[count],
                Normals = new Vector3[count],
                Tangents = new Vector4[count],
                Uv = new Vector2[count],
                Indices = data.Indices,
            };
            for (int v = 0; v < count; v++)
            {
                parts.Positions[v] = new Vector3(data.Positions[v * 3], data.Positions[v * 3 + 1], -data.Positions[v * 3 + 2]);
                parts.Normals[v] = new Vector3(data.Normals[v * 3], data.Normals[v * 3 + 1], -data.Normals[v * 3 + 2]);
                parts.Uv[v] = new Vector2(data.Uv[v * 2], data.Uv[v * 2 + 1]);
            }

            var tan = new Vector3[count];
            var bit = new Vector3[count];
            foreach (int[] indices in data.Indices)
            {
                if (indices == null) continue;
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                    Vector3 e1 = parts.Positions[b] - parts.Positions[a], e2 = parts.Positions[c] - parts.Positions[a];
                    Vector2 d1 = parts.Uv[b] - parts.Uv[a], d2 = parts.Uv[c] - parts.Uv[a];
                    float det = d1.x * d2.y - d2.x * d1.y;
                    if (Mathf.Abs(det) < 1e-8f) continue;
                    float r = 1f / det;
                    Vector3 s = (e1 * d2.y - e2 * d1.y) * r;
                    Vector3 q = (e2 * d1.x - e1 * d2.x) * r;
                    tan[a] += s; tan[b] += s; tan[c] += s;
                    bit[a] += q; bit[b] += q; bit[c] += q;
                }
            }
            for (int v = 0; v < count; v++)
            {
                Vector3 n = parts.Normals[v];
                Vector3 t = tan[v] - n * Vector3.Dot(n, tan[v]);
                if (t.sqrMagnitude < 1e-10f)
                {
                    t = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.forward);
                    if (t.sqrMagnitude < 1e-10f) t = Vector3.right;
                }
                t.Normalize();
                float w = Vector3.Dot(Vector3.Cross(n, t), bit[v]) < 0f ? -1f : 1f;
                parts.Tangents[v] = new Vector4(t.x, t.y, t.z, w);
            }
            return parts;
        }

        /// <summary>チャンクの子に路面を付ける。戻り値のメッシュは呼び出し側が解放し、当たり判定の焼き込みにも使う。</summary>
        internal static Mesh Attach(Transform parent, Parts parts, string chunkName)
        {
            if (parts == null) return null;
            Material[] materials = Materials();
            if (materials == null) return null;
            var mesh = new Mesh { name = "Streets " + chunkName, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(parts.Positions);
            mesh.SetNormals(parts.Normals);
            mesh.SetTangents(parts.Tangents);
            mesh.SetUVs(0, parts.Uv);
            mesh.subMeshCount = parts.Indices.Length;
            for (int s = 0; s < parts.Indices.Length; s++)
                mesh.SetTriangles(parts.Indices[s] ?? Array.Empty<int>(), s, false);
            mesh.RecalculateBounds();

            var go = new GameObject("Streets");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            var shared = new Material[parts.Indices.Length];
            for (int s = 0; s < shared.Length; s++) shared[s] = materials[Math.Min(s, materials.Length - 1)];
            renderer.sharedMaterials = shared;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return mesh;
        }

        private static Material[] Materials()
        {
            if (s_materials != null) return s_materials;
            var loaded = new List<Material>();
            foreach (string name in MaterialNames)
            {
                Material m = Resources.Load<Material>("RegionMap3D/Streets/" + name);
                // 水面の材質と同じく、無ければ描かない（地形の焼いた色の道路が残る）
                if (m == null) return null;
                loaded.Add(m);
            }
            s_materials = loaded.ToArray();
            return s_materials;
        }
    }
}
