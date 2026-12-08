using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 環境パッケージの <c>layout.json</c> の <c>ecology</c> ブロック。地域の seed と地図座標の1点を指し、その周りの地面と生態の層を
    /// ゲーム内のチャンクと同じ関数（<see cref="RegionChunkBuilder"/>・<see cref="RegionEcologyScatter.ForChunk"/>）で作る。
    /// mapX・mapY を書かない時は使わない（JsonUtility は無いブロックも既定値の物で埋める）。
    /// </summary>
    [Serializable]
    public sealed class RegionPackageEcologySettings
    {
        /// <summary>Resources/RegionMap3D/Biomes/ のプロファイル名。</summary>
        public string profile = "grassland";
        public int seed = 8;
        /// <summary>パッケージの原点にする地図座標（0〜100、ゲーム内の -lookCenter と同じ）。</summary>
        public float mapX = float.NaN, mapY = float.NaN;
        /// <summary>作る範囲の一辺（m）。原点を中心に、重なる近景のチャンクを丸ごと作る。</summary>
        public float size = 160f;

        public bool Active => !float.IsNaN(mapX) && !float.IsNaN(mapY);

        public void Validate(string path)
        {
            if (!Active) return;
            if (string.IsNullOrWhiteSpace(profile) || !(mapX >= 0f && mapX <= 100f) || !(mapY >= 0f && mapY <= 100f) ||
                !(size >= 16f && size <= 1024f))
                throw new ArgumentException("ecology needs a profile, mapX and mapY within 0-100 and size within 16-1024 m in " + path);
        }
    }

    /// <summary>
    /// 環境パッケージの地面と生態の層を、有効化した時に地域から作る。prefab には設定だけを保存し（<see cref="RegionPackageGrassScatter"/>
    /// と同じ）、地形のメッシュ・材質・個体はシーンに保存しない。置き場所はゲーム内のチャンクと同じ関数の出力そのもので、
    /// パッケージの座標へ写すだけ（原点＝指定の地図座標、高さ＝そこの地面）。
    /// </summary>
    [ExecuteAlways]
    public sealed class RegionPackageEcology : MonoBehaviour
    {
        private const string Built = "Region ground";
        private static readonly Dictionary<int, RegionData> Regions = new Dictionary<int, RegionData>();

        [SerializeField] private RegionPackageEcologySettings settings;
        /// <summary>層を描く部品を付ける先（パッケージの ecology 組。切ると層だけが消え、部品なしの比較画像になる）。</summary>
        [SerializeField] private Transform layers;

        private readonly List<RegionChunkView> _chunks = new List<RegionChunkView>();
        private GameObject _ground;
        private RegionEcologyLayers _layers;
        private RegionGrasslandCover _grassland;

        /// <summary>作った個体の数（層のプールが空の物も数える）。</summary>
        public int Placed { get; private set; }
        /// <summary>描けるアセットのある個体の数。</summary>
        public int Drawable { get; private set; }
        public int Chunks => _chunks.Count;
        public RegionPackageEcologySettings Settings => settings;

        public void Configure(RegionPackageEcologySettings value, Transform layerGroup)
        {
            settings = value;
            layers = layerGroup;
        }

        private void OnEnable()
        {
            if (!gameObject.scene.IsValid() || settings == null || !settings.Active) return;
#if UNITY_EDITOR
            // A prefab being rebuilt in a preview scene keeps only the settings.
            if (UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(gameObject.scene)) return;
#endif
            if (_ground) return;
            // スクリプトの再読み込みの後は前回の地面と層の部品が残る（参照は消える）ので作り直す
            for (int i = transform.childCount - 1; i >= 0; i--)
                if (transform.GetChild(i).name == Built && (transform.GetChild(i).hideFlags & HideFlags.DontSave) != 0)
                    DestroyImmediate(transform.GetChild(i).gameObject);
            if (layers)
            {
                foreach (RegionEcologyLayers stale in layers.GetComponents<RegionEcologyLayers>()) DestroyImmediate(stale);
                for (int i = layers.childCount - 1; i >= 0; i--)
                {
                    Transform child = layers.GetChild(i);
                    if (child.GetComponent<RegionGrasslandCover>() != null && (child.gameObject.hideFlags & HideFlags.DontSave) != 0)
                        DestroyImmediate(child.gameObject);
                }
            }
            Build();
        }

        // 親を無効にしている間は子を消せないので、GameObject は階層と一緒に消え、アセットだけをここで放す
        private void OnDestroy()
        {
            if (_grassland) _grassland.Clear();
            _grassland = null;
            if (_layers) _layers.Clear();
            foreach (RegionChunkView view in _chunks) view.ReleaseAssets();
            _chunks.Clear();
        }

        /// <summary>作り直す（設定を変えた後）。</summary>
        public void Rebuild()
        {
            Clear();
            Build();
        }

        private void Build()
        {
            RegionBiomeEcologyProfile profile = RegionEcologyLayers.LoadProfile(settings.profile);
            if (profile == null) throw new InvalidOperationException("Missing ecology profile " + settings.profile);
            if (!Regions.TryGetValue(settings.seed, out RegionData region))
                Regions[settings.seed] = region = RegionGenerator.Generate(new RegionSpec { Seed = settings.seed });

            var coords = new RegionWorldCoordinates(region.SizeKm);
            coords.MapToWorldMeters(settings.mapX, settings.mapY, out double east, out double south);
            coords.SetOrigin(east, south);
            var world = new RegionEcologyWorld(profile, region);
            var planner = new RegionChunkPlanner();
            double half = settings.size * .5;
            RegionChunkId from = planner.ChunkAt(RegionChunkRing.Near, east - half, south - half);
            RegionChunkId to = planner.ChunkAt(RegionChunkRing.Near, east + half, south + half);

            _ground = new GameObject(Built) { hideFlags = HideFlags.DontSave };
            _ground.transform.SetParent(transform, false);
            IRegionPropAssetSource source = RegionPropAssets.ResolveSource();
            if (source != null)
                _layers = RegionEcologyLayers.Bind(layers ? layers : _ground.transform, null, profile,
                    RegionEcologyLayers.LoadCatalog(RegionPropAssetRegistry.LoadFromResources()), source);

            float originHeight = float.NaN;
            Placed = Drawable = 0;
            for (int x = from.X; x <= to.X; x++)
            for (int z = from.Z; z <= to.Z; z++)
            {
                RegionChunkData data = RegionChunkBuilder.Build(region, planner, new RegionChunkId(RegionChunkRing.Near, x, z), renderAlbedo: true);
                if (float.IsNaN(originHeight) && east >= data.MinEastM && south >= data.MinSouthM &&
                    east < data.MinEastM + data.SizeMeters && south < data.MinSouthM + data.SizeMeters)
                    originHeight = data.HeightAt(east, south);
                RegionChunkView.PreparedChunk prepared = RegionChunkView.Prepare(data);
                prepared.Ecology = RegionEcologyScatter.ForChunk(data, world);
                RegionChunkView view = RegionChunkView.Create(_ground.transform, prepared, coords);
                view.Root.hideFlags = HideFlags.DontSave;
                view.AttachColliderNow();
                if (!view.Collider) view.Root.AddComponent<MeshCollider>().sharedMesh = view.Root.GetComponent<MeshFilter>().sharedMesh;
                _chunks.Add(view);
                Placed += prepared.Ecology?.Length ?? 0;
                if (_layers != null) Drawable += _layers.Attach(view, coords);
            }
            // 原点の地面をパッケージの y=0 に（views・walk はパッケージの座標で書く）
            float yOffset = float.IsNaN(originHeight) ? 0f : -originHeight;
            _ground.transform.localPosition = new Vector3(0f, yOffset, 0f);
            if (profile.Grass.Coverage > 0f && _chunks.Count > 0)
                _grassland = RegionGrasslandCover.AddTo(layers ? layers : _ground.transform, _chunks, coords, yOffset);
            Physics.SyncTransforms();
        }

        private void Clear()
        {
            if (_grassland)
            {
                _grassland.Clear();
                if (Application.isPlaying) Destroy(_grassland.gameObject);
                else DestroyImmediate(_grassland.gameObject);
            }
            _grassland = null;
            if (_layers)
            {
                _layers.Clear();
                if (Application.isPlaying) Destroy(_layers);
                else DestroyImmediate(_layers);
            }
            _layers = null;
            foreach (RegionChunkView view in _chunks) view.Dispose();
            _chunks.Clear();
            if (_ground)
            {
                if (Application.isPlaying) Destroy(_ground);
                else DestroyImmediate(_ground);
            }
            _ground = null;
        }
    }
}
