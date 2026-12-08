using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 地域探索の湖・川・海の水面の共通設定。湖と川はチャンクごとの水面（<see cref="RegionChunkView"/>）、
    /// 海は全域の海面（<see cref="RegionOpenSea"/>）が描く。
    /// </summary>
    public static class RegionWaterView
    {
        /// <summary>波の模様の位置を地域の座標に固定するときの折り返しの周期（m）。小さいと継ぎ目、大きいと精度が落ちる。</summary>
        internal const double PatternPeriodMeters = 65536.0;

        private static readonly int OriginId = Shader.PropertyToID("_RegionWaterOrigin");
        private static Material s_chunk;

        /// <summary>
        /// 水路と水面を描くか。起動引数 <c>-regionWater true</c> で入れる（Play Mode のドメイン再読み込みを
        /// またぐため引数から読む）。Unity での確認と本人の採否が済むまでは既定で切り、他のラインの撮影を変えない。
        /// </summary>
        internal static bool Enabled = Argument();

        private static bool Argument()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-regionWater") return args[i + 1] == "true";
            return false;
        }

        /// <summary>湖と川の材質。川の見本と同じシェーダーで、流れの向きと早瀬をメッシュから読む。</summary>
        internal static Material ChunkMaterial()
        {
            if (s_chunk != null) return s_chunk;
            Shader shader = Resources.Load<Shader>("RegionMap3D/RegionAlpineWater");
            if (shader == null || !shader.isSupported) return null;
            s_chunk = new Material(shader) { name = "Region lakes and rivers", hideFlags = HideFlags.DontSave };
            s_chunk.SetFloat("_RegionWater", 1f);
            return s_chunk;
        }

        /// <summary>波の模様を地域の座標へ固定する（Floating Origin の移動で模様が跳ばない）。</summary>
        internal static void SetOrigin(RegionWorldCoordinates coordinates)
        {
            if (coordinates == null) return;
            Shader.SetGlobalVector(OriginId, new Vector4(
                (float)Wrap(coordinates.OriginEastM), (float)Wrap(-coordinates.OriginSouthM), 0f, 0f));
        }

        private static double Wrap(double metres)
        {
            double r = metres % PatternPeriodMeters;
            return r < 0 ? r + PatternPeriodMeters : r;
        }
    }

    /// <summary>
    /// 地域の海。標高 0 の高さに同心の正方形の格子（内側ほど細かい）を置き、描くカメラの真下へ毎回動かす。
    /// 陸の地形が手前を隠すので、任意の海岸線にそのまま合う。水深・泡はシェーダーが深度の差から読む。
    /// </summary>
    public sealed class RegionOpenSea : MonoBehaviour
    {
        /// <summary>いちばん内側の格子の間隔（m）と半幅（m）。外側へ 1 段ごとに両方を 2 倍にする。</summary>
        private const float InnerCell = 2f;
        private const float InnerHalf = 256f;
        private const int Levels = 8;            // 半幅 256 m … 32 km
        private const float SkirtHalf = 62000f;  // 地平線（カメラの描画距離 65 km の手前）まで 1 段で覆う
        /// <summary>格子を動かす刻み（m）。内側 3 段の間隔の倍数にして、波を動かす範囲の頂点が揺れないようにする。</summary>
        private const float Snap = 8f;

        private Mesh _mesh;
        private Material _material;
        private Func<RegionWorldCoordinates> _coordinates;

        internal static RegionOpenSea AddTo(Transform parent, Func<RegionWorldCoordinates> coordinates)
        {
            Shader shader = Resources.Load<Shader>("RegionMap3D/RegionOpenSea");
            if (shader == null || !shader.isSupported) return null;
            var go = new GameObject("Open Sea");
            go.transform.SetParent(parent, false);
            var sea = go.AddComponent<RegionOpenSea>();
            sea._coordinates = coordinates;
            sea._mesh = BuildMesh();
            sea._material = new Material(shader) { name = "Region open sea", hideFlags = HideFlags.DontSave };
            go.AddComponent<MeshFilter>().sharedMesh = sea._mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = sea._material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            return sea;
        }

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += Follow;
        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= Follow;

        private void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
            if (_material != null) Destroy(_material);
        }

        // 描く直前に、そのカメラの真下へ格子を寄せる（ドローンと地上のカメラが別でも同じ海が付いて行く）
        private void Follow(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera.cameraType == CameraType.Preview) return;
            Vector3 eye = camera.transform.position;
            Transform parent = transform.parent;
            Vector3 local = parent != null ? parent.InverseTransformPoint(eye) : eye;
            transform.localPosition = new Vector3(Mathf.Round(local.x / Snap) * Snap, 0f, Mathf.Round(local.z / Snap) * Snap);
            RegionWaterView.SetOrigin(_coordinates?.Invoke());
        }

        /// <summary>同心の正方形の輪。段の境目は外側の頂点が内側の 2 つおきに重なる（平らな所なので隙間は出ない）。</summary>
        internal static Mesh BuildMesh()
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            float cell = InnerCell;
            float half = InnerHalf;
            AddRing(vertices, indices, 0f, half, cell);
            for (int level = 1; level < Levels; level++)
            {
                float inner = half;
                half *= 2f;
                cell *= 2f;
                AddRing(vertices, indices, inner, half, cell);
            }
            AddRing(vertices, indices, half, SkirtHalf, SkirtHalf - half);
            var mesh = new Mesh { name = "Region open sea", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.SetVertices(vertices);
            var normals = new Vector3[vertices.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            mesh.SetNormals(normals);
            mesh.SetTriangles(indices, 0, true);
            // 頂点は波で上下・水平に動くので、範囲を広めにとって視錐台の判定で消えないようにする
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(SkirtHalf * 2f, 8f, SkirtHalf * 2f));
            return mesh;
        }

        /// <summary>半幅 inner〜outer の正方形の輪を、間隔 cell の四角で埋める（inner が 0 なら塗りつぶし）。</summary>
        private static void AddRing(List<Vector3> vertices, List<int> indices, float inner, float outer, float cell)
        {
            int count = Mathf.RoundToInt(outer * 2f / cell);
            int hole = Mathf.RoundToInt(inner * 2f / cell);
            int holeStart = (count - hole) / 2;
            int first = vertices.Count;
            for (int z = 0; z <= count; z++)
                for (int x = 0; x <= count; x++)
                    vertices.Add(new Vector3(-outer + x * cell, 0f, -outer + z * cell));
            int row = count + 1;
            for (int z = 0; z < count; z++)
            {
                for (int x = 0; x < count; x++)
                {
                    if (hole > 0 && x >= holeStart && x < holeStart + hole && z >= holeStart && z < holeStart + hole) continue;
                    int a = first + x + z * row;
                    int b = a + 1;
                    int c = a + row;
                    int d = c + 1;
                    // 上から見て時計回り（表）
                    indices.Add(a); indices.Add(c); indices.Add(b);
                    indices.Add(b); indices.Add(c); indices.Add(d);
                }
            }
        }
    }
}
