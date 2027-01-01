using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 生態プロファイルの層（露岩・低木・草株・礫など）を、ストリーミングの近景のチャンクに GPU インスタンシングで描く。
    /// 置き場所は Core の <see cref="RegionEcologyScatter"/>（環境パッケージと共通）、アセットはカタログの
    /// <c>biomeTags</c>・<c>ecologyRole</c> から選ぶ。層ごとの描く距離・LOD1 の距離はプロファイルが持ち、アセットが増えても
    /// 描く数は増えない（変種が増えて反復が減るだけ）。
    /// </summary>
    [ExecuteAlways] // 環境パッケージは Edit Mode の撮影でも層を描く
    internal sealed class RegionEcologyLayers : MonoBehaviour
    {
        private const int BatchSize = 500;
        private const float CellM = 32f;
        private static readonly ProfilerMarker DrawMarker = new ProfilerMarker("VastCore.Region.Ecology");

        /// <summary>直前のフレームで描いた個体の数（計測用）。</summary>
        internal static int LastDrawnInstances { get; private set; }
        internal int LastFrameDrawn { get; private set; }
        internal int LastFrameNumber { get; private set; } = -1;

        private struct Part
        {
            internal Mesh Mesh;
            internal int Submesh;
            internal Material Material;
            internal Matrix4x4 Local;
            internal bool Identity;
        }

        private sealed class AssetParts
        {
            internal Part[] Lod0;
            internal Part[] Lod1;
            internal Part[] Lod2;
            /// <summary>葉束キットの切替距離の2乗。0 なら層の距離を使う。</summary>
            internal float Lod1Sq, Lod2Sq;
        }

        private sealed class Cell
        {
            internal Vector3 Center;
            internal double EastM;
            internal double SouthM;
            internal readonly List<int> Assets = new List<int>();
            internal readonly List<Matrix4x4> Poses = new List<Matrix4x4>();
        }

        private sealed class Batch
        {
            internal RegionChunkRing Ring;
            internal double MinEastM;
            internal double MinSouthM;
            internal double MaxEastM;
            internal double MaxSouthM;
            internal List<Cell>[] Layers;
        }

        private readonly Dictionary<RegionChunkView, Batch> _batches = new Dictionary<RegionChunkView, Batch>();
        private readonly Dictionary<int, List<Matrix4x4>> _draw = new Dictionary<int, List<Matrix4x4>>();
        private readonly List<Matrix4x4> _scratch = new List<Matrix4x4>(BatchSize);
        private readonly List<(double minE, double minS, double maxE, double maxS)> _nearBounds =
            new List<(double, double, double, double)>(16);
        private readonly Plane[] _frustum = new Plane[6];
        private Camera _camera;
        private RegionBiomeEcologyProfile _profile;
        private RegionEcologyPools _pools;
        private IRegionPropAssetSource _source;
        private AssetParts[][] _parts;

        internal RegionEcologyPools Pools => _pools;

        /// <summary>Resources/RegionMap3D/Biomes/ のプロファイルを読む。無い・壊れている時は null（壊れていればログに出す）。</summary>
        internal static RegionBiomeEcologyProfile LoadProfile(string id)
        {
            var text = Resources.Load<TextAsset>("RegionMap3D/Biomes/" + id);
            if (text == null) return null;
            try { return RegionBiomeEcologyProfile.Parse(text.text); }
            catch (FormatException error)
            {
                Debug.LogException(error);
                return null;
            }
        }

        /// <summary>アセットの入口のカタログ。Editor では正本（docs）を直接読み、Player ではレジストリの写しを使う。</summary>
        internal static RegionPropCatalog LoadCatalog(RegionPropAssetRegistry registry)
        {
            RegionPropCatalog catalog = registry ? registry.PlacementCatalog : null;
#if UNITY_EDITOR
            string path = RegionPropCatalog.FindDefaultCatalogPath(System.IO.Path.GetDirectoryName(Application.dataPath));
            if (path != null) catalog = RegionPropCatalog.LoadFromFile(path);
#endif
            return catalog;
        }

        /// <summary>
        /// 層を描く部品を parent に付ける。camera を渡すとそのカメラだけで描き（ゲーム内の地上カメラ）、null ならゲームとシーンの
        /// カメラすべてで描く（環境パッケージ）。部品はシーンに保存しない。
        /// </summary>
        internal static RegionEcologyLayers Bind(Transform parent, Camera camera, RegionBiomeEcologyProfile profile,
            RegionPropCatalog catalog, IRegionPropAssetSource source)
        {
            if (profile == null || source == null) return null;
            var layers = parent.gameObject.AddComponent<RegionEcologyLayers>();
            layers.hideFlags = HideFlags.DontSave;
            layers._camera = camera;
            layers._profile = profile;
            layers._source = source;
            layers._pools = RegionEcologyPools.Resolve(profile, catalog,
                (id, variant) => FindModel(source, id, variant) != null,
                (id, variant) => FindModel(source, id, variant)?.Lod1 != null);
            layers._parts = new AssetParts[profile.Layers.Count][];
            for (int i = 0; i < profile.Layers.Count; i++)
                layers._parts[i] = new AssetParts[layers._pools.ByLayer[i].Length];
            return layers;
        }

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += Prepare;
        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= Prepare;
        private void OnDestroy() => Clear();

        internal static RegionPropModel FindModel(IRegionPropAssetSource source, string propId, string variant)
        {
            IReadOnlyList<RegionPropModel> models = source.Models(RegionPropAssets.DomainOf(propId), propId);
            if (models == null) return null;
            string suffix = "__" + variant;
            for (int i = 0; i < models.Count; i++)
                if (models[i].Variant == variant) return models[i];
            for (int i = 0; i < models.Count; i++)
                if (models[i].Variant != null && models[i].Variant.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return models[i];
            return null;
        }

        /// <summary>チャンクの個体を描く対象に足す。描けるアセットのある個体の数を返す。</summary>
        internal int Attach(RegionChunkView chunk, RegionWorldCoordinates coords)
        {
            RegionEcologyInstance[] instances = chunk.Ecology;
            if (instances == null || instances.Length == 0 || _pools == null) return 0;
            RegionChunkData data = chunk.Data;
            var layers = new List<Cell>[_profile.Layers.Count];
            var lookup = new Dictionary<long, Cell>();
            int added = 0;
            foreach (RegionEcologyInstance inst in instances)
            {
                if (!_pools.TryPick(inst.Layer, inst.VariantHash, out RegionEcologyAsset _)) continue;
                if (!coords.ContainsWorld(inst.East, inst.South)) continue;
                int asset = (int)(inst.VariantHash % (uint)_pools.ByLayer[inst.Layer].Length);
                float east = (float)(inst.East - data.MinEastM), south = (float)(inst.South - data.MinSouthM);
                if (data.TerrainData.Fields is RegionFieldGrid fields)
                {
                    int x=Mathf.Clamp(Mathf.RoundToInt(east/data.CellMeters),0,data.Resolution-1);
                    int z=Mathf.Clamp(Mathf.RoundToInt(south/data.CellMeters),0,data.Resolution-1);
                    var parcel=fields.Cells[x+z*data.Resolution];
                    if(parcel.Crop!=0 || parcel.Track>.16f) continue;
                }
                int cx = Mathf.FloorToInt(east / CellM), cz = Mathf.FloorToInt(south / CellM);
                long key = ((long)inst.Layer << 40) ^ ((long)cx << 20) ^ (uint)cz;
                if (!lookup.TryGetValue(key, out Cell cell))
                {
                    cell = new Cell
                    {
                        Center = new Vector3((cx + .5f) * CellM, inst.Height, -(cz + .5f) * CellM),
                        EastM = data.MinEastM + (cx + 0.5) * CellM,
                        SouthM = data.MinSouthM + (cz + 0.5) * CellM
                    };
                    lookup.Add(key, cell);
                    (layers[inst.Layer] ??= new List<Cell>()).Add(cell);
                }
                Quaternion yaw = Quaternion.Euler(0f, inst.YawDeg, 0f);
                Quaternion tilt = inst.TiltDeg > 0f
                    ? Quaternion.AngleAxis(inst.TiltDeg, Quaternion.Euler(0f, inst.TiltAzimuthDeg, 0f) * Vector3.right)
                    : Quaternion.identity;
                RegionEcologyAsset picked = _pools.ByLayer[inst.Layer][asset];
                if (RegionFoliageKit.ClumpFor(picked.PropId, picked.Variant) is { } clump)
                {
                    float turn = inst.YawDeg * Mathf.Deg2Rad, cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
                    for (int i = 0; i < clump.count; i++)
                    {
                        RegionFoliageKit.ClumpMember(clump, inst.VariantHash, i, out float along, out float across, out float memberYaw, out float memberScale);
                        float e = east + along * cos + across * sin, s = south + along * sin - across * cos;
                        // 隣のチャンクの地面は手元に無い。境を越える木は置かない。
                        if (e < 0f || s < 0f || e >= data.SizeMeters || s >= data.SizeMeters) continue;
                        float ground = data.HeightAt(data.MinEastM + e, data.MinSouthM + s);
                        if (ground <= 0.5f || Mathf.Abs(ground - inst.Height) > clump.lengthM * 0.6f) continue;
                        cell.Assets.Add((asset + i) % _pools.ByLayer[inst.Layer].Length);
                        cell.Poses.Add(Matrix4x4.TRS(new Vector3(e, ground, -s), Quaternion.Euler(0f, memberYaw, 0f), Vector3.one * (inst.Scale * memberScale)));
                    }
                    added++;
                    continue;
                }
                cell.Assets.Add(asset);
                cell.Poses.Add(Matrix4x4.TRS(new Vector3(east, inst.Height, -south), tilt * yaw, Vector3.one * inst.Scale));
                added++;
            }
            if (added > 0)
            {
                _batches[chunk] = new Batch
                {
                    Ring = data.Id.Ring,
                    MinEastM = data.MinEastM,
                    MinSouthM = data.MinSouthM,
                    MaxEastM = data.MinEastM + data.SizeMeters,
                    MaxSouthM = data.MinSouthM + data.SizeMeters,
                    Layers = layers
                };
            }
            return added;
        }

        internal void Detach(RegionChunkView chunk) => _batches.Remove(chunk);

        internal void Clear() => _batches.Clear();

        /// <summary>
        /// 水平の半径 radius の中に置いた個体を、層の役割（<see cref="RegionEcologyLayer.Role"/>、無ければ層 ID）ごとに数える。
        /// 層の描く距離（DrawM）より遠い個体は、その場に立っても見えないので数えない。探索 v1 の K4 の材料。
        /// </summary>
        internal void CountRoles(Vector3 center, float radius, IDictionary<string, int> into)
        {
            foreach (var pair in _batches)
            {
                if (pair.Key == null || pair.Key.Root == null) continue;
                Vector3 origin = pair.Key.Root.transform.position;
                List<Cell>[] layers = pair.Value.Layers;
                for (int l = 0; l < layers.Length; l++)
                {
                    if (layers[l] == null) continue;
                    RegionEcologyLayer layer = _profile.Layers[l];
                    float reach = Mathf.Min(radius, layer.DrawM), reach2 = reach * reach;
                    int n = 0;
                    foreach (Cell cell in layers[l])
                        foreach (Matrix4x4 pose in cell.Poses)
                        {
                            float dx = origin.x + pose.m03 - center.x, dz = origin.z + pose.m23 - center.z;
                            if (dx * dx + dz * dz <= reach2) n++;
                        }
                    if (n == 0) continue;
                    string role = string.IsNullOrEmpty(layer.Role) ? layer.Id : layer.Role;
                    into.TryGetValue(role, out int c);
                    into[role] = c + n;
                }
            }
        }

        private AssetParts Parts(int layer, int asset)
        {
            AssetParts parts = _parts[layer][asset];
            if (parts != null) return parts;
            RegionEcologyAsset a = _pools.ByLayer[layer][asset];
            RegionPropModel model = FindModel(_source, a.PropId, a.Variant);
            var kitModels = new GameObject[3];
            if (RegionFoliageKit.TryResolve(a.PropId, asset, kitModels, out RegionFoliageKit.Kit kit, out float kitScale))
            {
                parts = new AssetParts
                {
                    Lod0 = Extract(kitModels[0], kit, kitScale),
                    Lod1 = kitModels[1] != null ? Extract(kitModels[1], kit, kitScale) : null,
                    Lod2 = kitModels[2] != null ? Extract(kitModels[2], kit, kitScale) : null,
                    Lod1Sq = kit.lod1M * kit.lod1M,
                    Lod2Sq = kit.lod2M * kit.lod2M,
                };
                _parts[layer][asset] = parts;
                return parts;
            }
            parts = new AssetParts
            {
                Lod0 = Extract(model?.Lod0),
                Lod1 = model?.Lod1 != null ? Extract(model.Lod1) : null,
                Lod2 = model?.Lod2 != null ? Extract(model.Lod2) : null,
            };
            _parts[layer][asset] = parts;
            return parts;
        }

        private Part[] Extract(GameObject model, RegionFoliageKit.Kit kit = null, float scale = 1f)
        {
            if (model == null) return Array.Empty<Part>();
            var parts = new List<Part>();
            Matrix4x4 toRoot = kit != null ? Matrix4x4.Scale(Vector3.one * scale) * model.transform.worldToLocalMatrix : model.transform.worldToLocalMatrix;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || !filter.TryGetComponent(out MeshRenderer renderer)) continue;
                Matrix4x4 local = toRoot * filter.transform.localToWorldMatrix;
                Material[] materials = renderer.sharedMaterials;
                RegionBiome materialBiome = _profile.Biomes.Length > 0 ? _profile.Biomes[0] : RegionBiome.Grassland;
                for (int s = 0; s < filter.sharedMesh.subMeshCount; s++)
                {
                    Material original = materials.Length > 0 ? materials[Math.Min(s, materials.Length - 1)] : null;
                    Material material = RegionPropView.InstancedMaterial(_source, materialBiome, original);
                    if (kit != null && original != null)
                        material = RegionFoliageKit.MaterialFor(kit, original.name, RegionPropAssets.GroundColorFor(materialBiome), material) ?? material;
                    if (material == null) continue;
                    parts.Add(new Part { Mesh = filter.sharedMesh, Submesh = s, Material = material, Local = local,
                        Identity = local == Matrix4x4.identity });
                }
            }
            return parts.ToArray();
        }

        private void Prepare(ScriptableRenderContext context, Camera camera)
        {
            if (_batches.Count == 0 || !SystemInfo.supportsInstancing) return;
            if (_camera != null ? camera != _camera : camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView) return;
            using var scope = DrawMarker.Auto();
            foreach (List<Matrix4x4> list in _draw.Values) list.Clear();
            GeometryUtility.CalculateFrustumPlanes(camera, _frustum);
            Vector3 eye = camera.transform.position;
            int drawn = 0;

            _nearBounds.Clear();
            foreach (var pair in _batches)
            {
                Batch b = pair.Value;
                if (b.Ring == RegionChunkRing.Near)
                    _nearBounds.Add((b.MinEastM, b.MinSouthM, b.MaxEastM, b.MaxSouthM));
            }

            foreach (var pair in _batches)
            {
                Vector3 origin = pair.Key.Root.transform.position;
                Batch batch = pair.Value;
                bool checkNearOverlap = batch.Ring == RegionChunkRing.Mid && _nearBounds.Count > 0;
                List<Cell>[] layers = batch.Layers;
                for (int l = 0; l < layers.Length; l++)
                {
                    if (layers[l] == null) continue;
                    RegionEcologyLayer layer = _profile.Layers[l];
                    float draw2 = layer.DrawM * layer.DrawM, lod1Sq = layer.Lod1M * layer.Lod1M;
                    float split = (layer.Lod1M + layer.DrawM) * 0.5f;
                    float lod2Sq = split * split;
                    float reach = layer.DrawM + CellM;
                    foreach (Cell cell in layers[l])
                    {
                        if (checkNearOverlap && CoveredByNear(cell.EastM, cell.SouthM)) continue;
                        Vector3 center = origin + cell.Center;
                        if ((center - eye).sqrMagnitude > reach * reach) continue;
                        if (!GeometryUtility.TestPlanesAABB(_frustum, new Bounds(center, new Vector3(CellM + 8f, 60f, CellM + 8f)))) continue;
                        for (int i = 0; i < cell.Poses.Count; i++)
                        {
                            Matrix4x4 pose = cell.Poses[i];
                            pose.m03 += origin.x;
                            pose.m13 += origin.y;
                            pose.m23 += origin.z;
                            float dx = pose.m03 - eye.x, dy = pose.m13 - eye.y, dz = pose.m23 - eye.z;
                            float d2 = dx * dx + dy * dy + dz * dz;
                            if (d2 > draw2) continue;
                            int asset = cell.Assets[i];
                            float toLod1 = lod1Sq, toLod2 = lod2Sq;
                            if (RegionFoliageKit.Enabled && Parts(l, asset) is { Lod1Sq: > 0f } own)
                            {
                                toLod1 = own.Lod1Sq;
                                toLod2 = own.Lod2Sq;
                                // 影は1段粗い形で、影が届く距離の個体だけを描く（インスタンス描画は個体を選別しないため）。
                                if (layer.KeepOutM > 0f && d2 < KitShadowM * KitShadowM) Add((l << 17) | (asset << 2) | KitShadowLevel, pose);
                            }
                            int lod = d2 > toLod1 ? 1 : 0;
                            if (lod == 1 && d2 > toLod2)
                            {
                                AssetParts candidate = Parts(l, asset);
                                if (candidate.Lod1 is { Length: > 0 } && candidate.Lod2 is { Length: > 0 }) lod = 2;
                            }
                            if (RegionLocalDetail.Active.Enabled)
                                lod = RegionLocalDetail.Active.Select(batch.MinEastM + cell.Poses[i].m03,
                                    batch.MinSouthM - cell.Poses[i].m23, lod);
                            int key = (l << 17) | (asset << 2) | lod;
                            Add(key, pose);
                            drawn++;
                        }
                    }
                }
            }

            foreach (var pair in _draw)
            {
                if (pair.Value.Count == 0) continue;
                int layer = pair.Key >> 17, asset = (pair.Key >> 2) & 0x7FFF;
                int level = pair.Key & 3;
                bool far = level != 0;
                AssetParts parts = Parts(layer, asset);
                bool kit = parts.Lod1Sq > 0f;
                Part[] lod = level == 2 ? parts.Lod2 :
                    far && parts.Lod1 != null && parts.Lod1.Length > 0 ? parts.Lod1 : parts.Lod0;
                ShadowCastingMode shadows = level == KitShadowLevel ? ShadowCastingMode.ShadowsOnly
                    : _profile.Layers[layer].KeepOutM > 0f && !far && !kit ? ShadowCastingMode.On : ShadowCastingMode.Off;
                foreach (Part part in lod) Draw(camera, part, pair.Value, shadows);
            }
            LastDrawnInstances = drawn;
            LastFrameDrawn = drawn;
            LastFrameNumber = Time.frameCount;
        }

        /// <summary>葉束キットの影だけを描く段。影の届く 50 m に、低い日で外から伸びる分を足した距離まで。</summary>
        private const int KitShadowLevel = 3;
        private const float KitShadowM = 75f;

        private void Add(int key, Matrix4x4 pose)
        {
            if (!_draw.TryGetValue(key, out List<Matrix4x4> list)) _draw[key] = list = new List<Matrix4x4>(256);
            list.Add(pose);
        }

        private bool CoveredByNear(double eastM, double southM)
        {
            for (int i = 0; i < _nearBounds.Count; i++)
            {
                var b = _nearBounds[i];
                if (eastM >= b.minE && eastM < b.maxE && southM >= b.minS && southM < b.maxS)
                    return true;
            }
            return false;
        }

        private void Draw(Camera camera, Part part, List<Matrix4x4> poses, ShadowCastingMode shadows)
        {
            var settings = new RenderParams(part.Material)
            {
                camera = camera,
                shadowCastingMode = shadows,
                receiveShadows = true,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off
            };
            List<Matrix4x4> matrices = poses;
            if (!part.Identity)
            {
                _scratch.Clear();
                for (int i = 0; i < poses.Count; i++) _scratch.Add(poses[i] * part.Local);
                matrices = _scratch;
            }
            for (int start = 0; start < matrices.Count; start += BatchSize)
                Graphics.RenderMeshInstanced(settings, part.Mesh, part.Submesh, matrices, Math.Min(BatchSize, matrices.Count - start), start);
        }
    }
}
