using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// Ring 0（近景・Collider有効）/ Ring 1（中景）/ Ring 2（遠景スカート）を
    /// バックグラウンドスレッドで非同期生成し、メインスレッドで時間予算制（FrameBudgetMs）適用するストリーマー。
    /// Floating Origin リセンタリングも一元管理する。
    /// </summary>
    public sealed class RegionChunkStreamer : MonoBehaviour
    {
        private static readonly ProfilerMarker StreamMarker = new ProfilerMarker(ProfilerCategory.Scripts, "VastCore.Region.Stream");
        private static readonly ProfilerMarker AttachMarker = new ProfilerMarker(ProfilerCategory.Scripts, "VastCore.Region.AttachChunk");
        // Parallel.For inside each build also uses this scheduler; leave capacity for Unity's render and input threads.
        private static readonly TaskScheduler BackgroundBuilds = new ConcurrentExclusiveSchedulerPair(
            TaskScheduler.Default, Math.Max(1, Environment.ProcessorCount / 2)).ConcurrentScheduler;

        [Tooltip("1 フレームあたりのチャンク実体化・破棄に使う最大時間（ms）。")]
        public float FrameBudgetMs = 3.5f;

        /// <summary>ダイブ降下中の準備など、Prop の実体化上限を一時的に引き上げる。</summary>
        public bool HighSpeedPropUpload;

        [Tooltip("同時にバックグラウンド生成する最大タスク数。")]
        public int MaxConcurrentBuilds = 3;

        public event Action<Vector3> OnOriginShifted;

        public RegionData Region { get; private set; }
        public RegionWorldCoordinates Coordinates { get; private set; }
        public RegionChunkPlanner Planner { get; private set; }
        public RegionTraversalSpec TraversalSpec { get; private set; } = new RegionTraversalSpec();

        public int LoadedChunkCount { get { return _loaded.Count; } }
        /// <summary>読み込み済みのチャンク（探索の通し試験の計測用）。</summary>
        /// <summary>
        /// 探索版の起伏の強さ。起動引数 <c>-terrainRelief 1</c> で入れる（2026-12-20 所見「山肌がのっぺり」）。
        /// 見た目の採否は本人が決めるので、既定は 0 で他のラインの撮影を変えない。
        /// </summary>
        private static float TerrainReliefArgument()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-terrainRelief" &&
                    float.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v))
                    return Mathf.Clamp(v, 0f, 3f);
            return 0f;
        }

        private static string TerrainEditArgument()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
                if (args[i] == "-terrainEdit")
                {
                    if (i+1==args.Length || string.IsNullOrWhiteSpace(args[i+1]) || args[i+1].StartsWith("-"))
                        throw new ArgumentException("-terrainEdit requires a document path");
                    return args[i+1];
                }
            return null;
        }

        internal IEnumerable<RegionChunkView> LoadedViews { get { return _loaded.Values; } }
        public int PendingBuildCount { get { return _inFlight.Count + _buildOrder.Count + _scheduledCoverage.Count + _propUploads.Count; } }
        /// <summary>直近の TickStreaming がメインスレッドで使った時間（ms）。</summary>
        public float LastStreamMs { get; private set; }
        /// <summary>板草の未生成タイル数。通常は草の初回描画かチャンク準備完了まで地上で1。</summary>
        public int GrassMissingTiles => _grassland ? _grassland.MissingTiles :
            (_harvest && _harvest.AwaitingCollection ? 1 : 0);
        /// <summary>直前のフレームで生態の層が描いた個体の数（層が無い・切った時は 0）。着地の計測で読む。</summary>
        public int EcologyDrawnInstances { get { return EcologyEnabled ? CountEcologyDrawnInstances() : 0; } }
        /// <summary>直近の草の生成・描画要求に使ったメインスレッド時間（ms）。</summary>
        public float GrassBuildMs => _grassland ? _grassland.LastBuildMs : (_harvest ? _harvest.LastBuildMs : 0f);
        internal RegionHarvestView Harvest => _harvest;
        public bool UsesLegacyBoards => _grassland != null;
        /// <summary>今回の着地から立体草の初回描画要求までの秒数。未描画なら null。</summary>
        public double? FirstGrassSeconds => _harvest ? _harvest.FirstGrassSeconds : null;
        internal bool BoardsReady => _grassland && _grassland.MissingTiles == 0 && _grassland.transform.childCount > 0;

        private readonly Dictionary<RegionChunkId, RegionChunkView> _loaded = new Dictionary<RegionChunkId, RegionChunkView>();
        private readonly HashSet<RegionChunkId> _inFlight = new HashSet<RegionChunkId>();
        private readonly HashSet<RegionChunkId> _desired = new HashSet<RegionChunkId>();
        private readonly List<RegionChunkId> _buildOrder = new List<RegionChunkId>();
        private ConcurrentQueue<(RegionChunkId Id, RegionChunkView.PreparedChunk Data, Exception Error)> _readyQueue =
            new ConcurrentQueue<(RegionChunkId, RegionChunkView.PreparedChunk, Exception)>();
        private readonly Queue<RegionChunkView> _coverageQueue = new Queue<RegionChunkView>();
        private readonly HashSet<RegionChunkView> _scheduledCoverage = new HashSet<RegionChunkView>();
        private readonly Stopwatch _frameWatch = new Stopwatch();
        private readonly Queue<PropUpload> _propUploads = new Queue<PropUpload>();

        internal const string GroundPropsRootName = "DS-011 Ground Props";

        private sealed class PropUpload
        {
            internal RegionChunkView View;
            internal IReadOnlyList<RegionPropInstance> Placements;
            internal int Next;
            internal Transform Root;
        }

        private IReadOnlyList<RegionPropAnchor> _propAnchors;
        private RegionPropCatalog _propCatalog;
        private RegionPropView.GroundModels _groundModels;

        private Transform _chunkRoot;
        private CancellationTokenSource _cts;
        private RegionChunkId _planCenter;
        private RegionChunkId? _planDroneCenter;
        private List<RegionChunkId> _divePriority;
        private bool _hasNormalPlan;
        private bool _hasFocus;
        private bool _materialsBound;
        private RegionGrasslandCover _grassland;
        private RegionHarvestView _harvest;
        private RegionFracturedRocks _fracturedRocks;
        private readonly Dictionary<string, RegionEcologyLayers> _ecologyLayersById = new Dictionary<string, RegionEcologyLayers>();
        private Dictionary<string, RegionEcologyWorld> _ecologyWorlds;
        private RegionPropCatalog _ecologyCatalog;
        private IRegionPropAssetSource _ecologySource;

        /// <summary>草原の生態プロファイル（Resources）。環境パッケージと同じ散布をゲーム内のチャンクにも使う。</summary>
        internal const string EcologyProfile = "grassland";

        /// <summary>生態の層を描くか。比較の計測では起動引数 <c>-ecology false</c> で切る（Play Mode のドメイン再読み込みをまたぐため引数から読む）。</summary>
        internal static bool EcologyEnabled = EcologyArgument();

        private static bool EcologyArgument()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-ecology") return args[i + 1] != "false";
            return true;
        }

        internal Camera GroundCamera { get; private set; }
        private RegionOpenSea _openSea;
        internal RegionEcologyLayers EcologyLayers => _ecologyLayersById.TryGetValue(EcologyProfile, out RegionEcologyLayers l) ? l : null;

        /// <summary>生態の層の個体を、役割ごとに水平の半径の中で数える（全プロファイル）。</summary>
        internal void CountEcologyRoles(Vector3 center, float radius, IDictionary<string, int> into)
        {
            if (!EcologyEnabled) return;
            foreach (RegionEcologyLayers layer in _ecologyLayersById.Values)
                if (layer != null) layer.CountRoles(center, radius, into);
        }

        private int CountEcologyDrawnInstances()
        {
            if (_ecologyLayersById.Count == 0) return 0;
            int frame = Time.frameCount;
            int total = 0;
            bool anyCurrent = false;
            foreach (RegionEcologyLayers layer in _ecologyLayersById.Values)
            {
                if (layer != null && layer.LastFrameNumber == frame)
                {
                    total += layer.LastFrameDrawn;
                    anyCurrent = true;
                }
            }
            return anyCurrent ? total : RegionEcologyLayers.LastDrawnInstances;
        }

        internal void BindGroundCamera(Camera camera, Func<bool> onGround)
        {
            GroundCamera = camera;
            BindVegetation(camera, onGround, Environment.GetCommandLineArgs());
            _fracturedRocks = RegionFracturedRocks.Bind(transform, camera, onGround);
            BindEcologyLayers();
        }

        private void BindVegetation(Camera camera, Func<bool> onGround, string[] args)
        {
            bool Requested(string flag)
            {
                int i = Array.IndexOf(args, flag);
                return i >= 0 && i + 1 < args.Length && args[i + 1] == "true";
            }

            if (Requested("-legacyGrassBoards"))
                _grassland = RegionGrasslandCover.AddTo(transform, camera, this);
            _harvest = RegionHarvestView.Attach(this, camera, onGround, Requested("-regionHarvest"));
        }

        internal RegionChunkData NearChunkAt(double eastM, double southM)
        {
            if (Coordinates == null || !Coordinates.ContainsWorld(eastM, southM)) return null;
            return _loaded.TryGetValue(ChunkAt(RegionChunkRing.Near, eastM, southM), out RegionChunkView view)
                ? view.Data : null;
        }

        public void Initialize(RegionData region, RegionWorldCoordinates coordinates, RegionChunkPlanner planner = null,
            ExpeditionCamp startCamp = null)
        {
            ClearAll();
            Region = null;
            if(region==null) throw new ArgumentNullException(nameof(region));
            RegionChunkBuilder.WaterChannels = RegionWaterView.Enabled;
            RegionChunkBuilder.ExtraRelief = TerrainReliefArgument();
            RegionChunkBuilder.ReliefMask=RegionChunkBuilder.ExtraRelief>0 ?
                RegionChunkBuilder.DevelopmentReliefMask(region.Development) : null;
            if(RegionChunkBuilder.ExtraRelief>0) RegionChunkBuilder.BroadRelief(region.Height,region.Resolution);
            RegionChunkBuilder.ActiveEditSession = null;
            _terrainEdit=null;
            string editJsonPath = TerrainEditArgument();
            if (!string.IsNullOrEmpty(editJsonPath))
            {
                try
                {
                    var adapter = new TerrainEditor.RegionTerrainEditWorldAdapter(region);
                    RegionChunkBuilder.ActiveEditSession = _terrainEdit = TerrainEditor.TerrainEditSession.ImportJson(
                        adapter, System.IO.File.ReadAllText(editJsonPath));
                }
                catch (Exception ex)
                {
                    throw new System.IO.InvalidDataException("Cannot start exploration with -terrainEdit " + editJsonPath, ex);
                }
            }
            Region = region;
            Coordinates = coordinates ?? RegionWorldCoordinates.ForRegion(region);
            Planner = planner ?? new RegionChunkPlanner();
            _cts = new CancellationTokenSource();
            RegionPropAssetRegistry registry = RegionPropAssetRegistry.LoadFromResources();
            _propCatalog = registry ? registry.PlacementCatalog : null;
            if (_propCatalog != null)
            {
                _propAnchors = RegionGroundPropLayout.Anchors(region, startCamp);
                _groundModels = new RegionPropView.GroundModels(registry);
            }
            InitializeEcology(region, registry);

            if (_chunkRoot == null)
            {
                var rootGo = new GameObject("Streamed Chunks");
                rootGo.transform.SetParent(transform, false);
                _chunkRoot = rootGo.transform;
            }

            RegionChunkBuilder.StreetMeshes = RegionStreetView.Enabled;
            if (RegionWaterView.Enabled && _openSea == null) _openSea = RegionOpenSea.AddTo(transform, () => Coordinates);
            RegionWaterView.SetOrigin(Coordinates);

            if (!_materialsBound)
            {
                RegionSurfaceRelief.Bind();
                RegionSurfaceMaterials.Bind();
                _materialsBound = true;
            }
        }

        private void InitializeEcology(RegionData region, RegionPropAssetRegistry registry)
        {
            var worlds = new Dictionary<string, RegionEcologyWorld>(StringComparer.Ordinal);
            foreach (string id in RegionBiomeEcologyProfile.DefaultProfileIds)
            {
                RegionBiomeEcologyProfile profile = RegionEcologyLayers.LoadProfile(id);
                if (profile != null) worlds[id] = new RegionEcologyWorld(profile, region);
            }
            _ecologyWorlds = worlds.Count > 0 ? worlds : null;
            _ecologyCatalog = RegionEcologyLayers.LoadCatalog(registry);
            _ecologySource = RegionPropAssets.Source != null ? RegionPropAssets.Source : (registry ? registry : null);
            BindEcologyLayers();
        }

        private void BindEcologyLayers()
        {
            if (GroundCamera == null || _ecologyWorlds == null || _ecologySource == null) return;
            foreach (var kv in _ecologyWorlds)
            {
                if (_ecologyLayersById.ContainsKey(kv.Key)) continue;
                RegionEcologyLayers bound = RegionEcologyLayers.Bind(transform, GroundCamera, kv.Value.Profile, _ecologyCatalog, _ecologySource);
                if (bound != null) _ecologyLayersById[kv.Key] = bound;
            }
        }

        /// <summary>現在のフォーカス絶対座標を更新し、必要チャンクのロード・不要チャンクのアンロードを計画する。</summary>
        public void SetFocusWorld(double eastM, double southM, DroneTelemetry? visibleDrone = null)
        {
            if (Region == null || Planner == null) return;
            RegionChunkId center = ChunkAt(RegionChunkRing.Near, eastM, southM);
            RegionChunkId? droneCenter = visibleDrone.HasValue
                ? ChunkAt(RegionChunkRing.Mid, visibleDrone.Value.EastM, visibleDrone.Value.SouthM)
                : (RegionChunkId?)null;
            if (_hasNormalPlan && center == _planCenter && droneCenter == _planDroneCenter) return;
            _hasNormalPlan = true;
            _planCenter = center;
            _planDroneCenter = droneCenter;

            _hasFocus = true;
            _desired.Clear();
            _buildOrder.Clear();
            AddToPlan(Planner.PlanRequiredChunks(eastM, southM, Coordinates.WorldSizeMeters));
            if (visibleDrone.HasValue)
            {
                DroneTelemetry drone = visibleDrone.Value;
                AddToPlan(Planner.PlanRequiredChunks(drone.EastM, drone.SouthM, Coordinates.WorldSizeMeters), RegionChunkRing.Mid);
            }
        }

        /// <summary>ダイブ直前の最優先プリフェッチ（着地チャンク＋周辺中景・遠景）を投入する。</summary>
        public void PrefetchDive(double targetEastM, double targetSouthM, bool backdropOnly = false)
        {
            if (Region == null || Planner == null) return;
            _hasFocus = true;
            _hasNormalPlan = false;
            _divePriority = Planner.PlanDivePrefetch(targetEastM, targetSouthM, Coordinates.WorldSizeMeters);
            _desired.Clear();
            _buildOrder.Clear();
            AddToPlan(_divePriority);
            if (!backdropOnly)
                AddToPlan(Planner.PlanRequiredChunks(targetEastM, targetSouthM, Coordinates.WorldSizeMeters));
        }

        /// <summary>
        /// ダイブの背景が揃った後、着地後の通常の計画（全リング）を降下中に読み込み始める。
        /// 着地の瞬間に数十チャンクの生成が一度に始まると、歩き出しの数秒が重くなる（2026-11-29 計測）。
        /// </summary>
        public void PrefetchLanding(double targetEastM, double targetSouthM)
        {
            if (Region == null || Planner == null) return;
            AddToPlan(Planner.PlanRequiredChunks(targetEastM, targetSouthM, Coordinates.WorldSizeMeters));
        }

        private void AddToPlan(List<RegionChunkId> plan, RegionChunkRing nearest = RegionChunkRing.Near)
        {
            foreach (RegionChunkId id in plan)
            {
                if (id.Ring >= nearest && _desired.Add(id) && !_loaded.ContainsKey(id) && !_inFlight.Contains(id))
                    _buildOrder.Add(id);
            }
        }

        public bool IsDiveBackdropReady()
        {
            if (_divePriority == null) return false;
            foreach (RegionChunkId id in _divePriority)
                if (!_loaded.TryGetValue(id, out RegionChunkView view) || (view.Data.Spec.HasCollider && view.Collider == null) ||
                    _scheduledCoverage.Contains(view) || view.CoveragePending)
                    return false;
            return true;
        }

        /// <summary>着地地点直下の Ring 0 チャンクが実体化済みか。</summary>
        public bool IsTargetNearReady(double targetEastM, double targetSouthM)
        {
            if (Coordinates == null || !Coordinates.ContainsWorld(targetEastM, targetSouthM)) return false;
            return _loaded.TryGetValue(ChunkAt(RegionChunkRing.Near, targetEastM, targetSouthM), out RegionChunkView view) &&
                   view.Collider != null;
        }

        private RegionChunkId ChunkAt(RegionChunkRing ring, double eastM, double southM)
        {
            return Planner.ChunkWithinWorld(ring, eastM, southM, Coordinates.WorldSizeMeters);
        }

        /// <summary>
        /// フォーカス対象がローカル原点から閾値を超えた場合に Floating Origin をリセンタリングする。
        /// </summary>
        public bool CheckAndRecenter(Vector3 focusLocalPos)
        {
            if (Coordinates == null || !Coordinates.NeedsRecenter(focusLocalPos.x, focusLocalPos.z))
                return false;

            Coordinates.LocalToWorld(focusLocalPos.x, focusLocalPos.y, focusLocalPos.z,
                out double eastM, out _, out double southM);
            RegionWorldCoordinates.SnapToGrid(eastM, southM, 512.0, out double newOriginE, out double newOriginS);
            if (!Coordinates.Recenter(newOriginE, newOriginS, out float shiftX, out float shiftZ))
                return false;

            var delta = new Vector3(shiftX, 0f, shiftZ);
            foreach (var kv in _loaded)
                kv.Value.ApplyOriginShift(delta);

            OnOriginShifted?.Invoke(delta);
            return true;
        }

        private void Update()
        {
            if (Region == null || !_hasFocus) return;
            TickStreaming();
        }

        public void TickStreaming()
        {
            if (Region == null || _cts == null) return;
            using var streamScope = StreamMarker.Auto();
            _frameWatch.Restart();
            try { StreamWithinBudget(); }
            finally { LastStreamMs = (float)_frameWatch.Elapsed.TotalMilliseconds; }
        }

        private void StreamWithinBudget()
        {
            foreach (RegionChunkView view in _loaded.Values)
            {
                view.AttachColliderWhenReady();
                if (_frameWatch.Elapsed.TotalMilliseconds >= FrameBudgetMs) return;
            }

            // Each coarse tile needs only one update even if several neighbouring tiles arrived or left.
            UpdateCoverageWithinBudget();

            while (_frameWatch.Elapsed.TotalMilliseconds < FrameBudgetMs && _readyQueue.TryDequeue(out var result))
            {
                _inFlight.Remove(result.Id);
                if (!_desired.Contains(result.Id) || _loaded.ContainsKey(result.Id)) continue;
                if (result.Error != null)
                {
                    UnityEngine.Debug.LogException(result.Error);
                    continue;
                }
                RegionChunkView view;
                using (AttachMarker.Auto()) view = RegionChunkView.Create(_chunkRoot, result.Data, Coordinates);
                _loaded[result.Id] = view;
                if (_terrainEdit!=null && result.Id.Ring==RegionChunkRing.Near)
                    AttachEdits(view.Root.transform,view.Data,_terrainEdit);
                if (_fracturedRocks) _fracturedRocks.Attach(view, Coordinates);
                if (view.EcologyProfileId != null && _ecologyLayersById.TryGetValue(view.EcologyProfileId, out RegionEcologyLayers ecoLayers))
                    ecoLayers.Attach(view, Coordinates);
                RegionDungeonEntrance.AttachForChunk(view, Region, Coordinates);
                if (result.Data.GroundProps?.Count > 0)
                    _propUploads.Enqueue(new PropUpload { View = view, Placements = result.Data.GroundProps });
                if (result.Id.Ring != RegionChunkRing.Near) ScheduleCoverage(view);
                ScheduleCoarserCoverage(view);
            }

            UpdateCoverageWithinBudget();

            // 2. 不要になったチャンクを時間予算内でアンロード
            if (_frameWatch.Elapsed.TotalMilliseconds < FrameBudgetMs)
            {
                List<RegionChunkId> toRemove = null;
                foreach (var kv in _loaded)
                {
                    if (_desired.Contains(kv.Key)) continue;
                    if (toRemove == null) toRemove = new List<RegionChunkId>();
                    toRemove.Add(kv.Key);
                }
                if (toRemove != null)
                {
                    for (int i = 0; i < toRemove.Count; i++)
                    {
                        RegionChunkId id = toRemove[i];
                        RegionChunkView view = _loaded[id];
                        _loaded.Remove(id);
                        _scheduledCoverage.Remove(view);
                        if (_fracturedRocks) _fracturedRocks.Detach(view);
                        if (view.EcologyProfileId != null && _ecologyLayersById.TryGetValue(view.EcologyProfileId, out RegionEcologyLayers ecoLayers))
                            ecoLayers.Detach(view);
                        view.Dispose();
                        ScheduleCoarserCoverage(view);
                        if (_frameWatch.Elapsed.TotalMilliseconds >= FrameBudgetMs)
                            break;
                    }
                }
            }

            UploadGroundProps();

            // 3. バックグラウンド生成タスクを空きスロットへ投入
            while (_inFlight.Count < MaxConcurrentBuilds && _buildOrder.Count > 0)
            {
                RegionChunkId next = _buildOrder[0];
                _buildOrder.RemoveAt(0);
                if (_loaded.ContainsKey(next) || _inFlight.Contains(next) || !_desired.Contains(next))
                    continue;
                _inFlight.Add(next);
                RegionData region = Region;
                RegionChunkPlanner planner = Planner;
                IReadOnlyList<RegionPropAnchor> anchors = _propAnchors;
                RegionPropCatalog catalog = _propCatalog;
                Dictionary<string, RegionEcologyWorld> ecologyWorlds = EcologyEnabled ? _ecologyWorlds : null;
                var editSnapshot=_terrainEdit;
                CancellationToken token = _cts.Token;
                var prepareFields = _harvest ? _harvest.PrepareFields : null;
                var queue = _readyQueue;
                Task.Factory.StartNew(() =>
                {
                    if (token.IsCancellationRequested) return;
                    try
                    {
                        RegionChunkData built = RegionChunkBuilder.Build(region, planner, next, renderAlbedo: true);
                        if (token.IsCancellationRequested) return;
                        prepareFields?.Invoke(region, built);
                        if (token.IsCancellationRequested) return;
                        RegionChunkView.PreparedChunk prepared = RegionChunkView.Prepare(built,
                            RegionWaterView.Enabled ? planner.FinerChunkMeters(next.Ring) : -1f);
                        if (ecologyWorlds != null)
                        {
                            RegionBiome targetBiome = built.BiomeSurface != null ? built.BiomeSurface.Biome : built.PrimaryBiome;
                            string profileId = RegionBiomeEcologyProfile.ProfileIdFor(targetBiome)
                                ?? RegionBiomeEcologyProfile.ProfileIdFor(built.PrimaryBiome);
                            if (profileId != null && ecologyWorlds.TryGetValue(profileId, out RegionEcologyWorld ecoWorld))
                            {
                                prepared.EcologyProfileId = profileId;
                                prepared.Ecology = RegionEcologyScatter.ForChunk(built, ecoWorld, editSnapshot);
                                if(editSnapshot!=null)
                                    prepared.Ecology=editSnapshot.FilterPopulation(prepared.Ecology,ecoWorld.Profile);
                            }
                        }
                        if (anchors != null)
                            prepared.GroundProps = RegionGroundPropLayout.Place(built, anchors, catalog, region);
                        if (!token.IsCancellationRequested) queue.Enqueue((next, prepared, null));
                    }
                    catch (Exception error)
                    {
                        if (!token.IsCancellationRequested) queue.Enqueue((next, null, error));
                    }
                }, token, TaskCreationOptions.DenyChildAttach, BackgroundBuilds);
            }
        }

        private void UploadGroundProps()
        {
            int maxProps = HighSpeedPropUpload ? 8 : 2;
            for (int remaining = maxProps; remaining > 0 && _propUploads.Count != 0 &&
                 _frameWatch.Elapsed.TotalMilliseconds < FrameBudgetMs; remaining--)
            {
                PropUpload upload = _propUploads.Peek();
                RegionChunkData data = upload.View.Data;
                if (!_loaded.TryGetValue(data.Id, out RegionChunkView current) || current != upload.View)
                {
                    _propUploads.Dequeue();
                    continue;
                }
                if (upload.Root == null)
                {
                    upload.Root = new GameObject(GroundPropsRootName).transform;
                    upload.Root.SetParent(current.Root.transform, false);
                }
                _groundModels.Add(upload.Root, data, upload.Placements[upload.Next++],
                    (x, z) => data.HeightAt(data.MinEastM + x, data.MinSouthM + z));
                if (upload.Next == upload.Placements.Count) _propUploads.Dequeue();
            }
        }

        private void ScheduleCoarserCoverage(RegionChunkView changed)
        {
            foreach (RegionChunkView view in _loaded.Values)
                if (view.Data.Id.Ring > changed.Data.Id.Ring && _desired.Contains(view.Data.Id) && view.TouchesOrOverlaps(changed))
                    ScheduleCoverage(view);
        }

        private void ScheduleCoverage(RegionChunkView view)
        {
            if (_scheduledCoverage.Add(view)) _coverageQueue.Enqueue(view);
        }

        private void UpdateCoverageWithinBudget()
        {
            // Starting a rebuild only snapshots the finer chunks; the surface is computed on a worker thread.
            while (_coverageQueue.Count != 0)
            {
                RegionChunkView view = _coverageQueue.Dequeue();
                if (_scheduledCoverage.Remove(view) && _desired.Contains(view.Data.Id))
                    view.ScheduleTerrainCoverage(_loaded.Values);
            }
            foreach (RegionChunkView view in _loaded.Values)
            {
                if (_frameWatch.Elapsed.TotalMilliseconds >= FrameBudgetMs) return;
                view.ApplyTerrainCoverageWhenReady(_loaded.Values);
            }
        }

        /// <summary>
        /// ロード済みチャンク（Near → Mid → Far の優先順）または広域 RegionData から標高（m）をサンプリングする。
        /// </summary>
        public float SampleGroundHeight(double eastM, double southM)
        {
            if (Coordinates != null && Coordinates.ContainsWorld(eastM, southM))
            {
                for (int r = 0; r < 3; r++)
                {
                    RegionChunkId id = ChunkAt((RegionChunkRing)r, eastM, southM);
                    if (_loaded.TryGetValue(id, out RegionChunkView view))
                        return view.Data.HeightAt(eastM, southM);
                }
            }
            return SampleCoarseHeight(eastM, southM);
        }

        /// <summary>任意絶対座標の通行区分（RegionTraversal 基準）を返す。</summary>
        public RegionGround SampleGroundType(double eastM, double southM)
        {
            if (Coordinates == null || !Coordinates.ContainsWorld(eastM, southM)) return RegionGround.Water;
            float h = SampleGroundHeight(eastM, southM);
            float slope = 0f;
            float lakeDepth = 0f;
            float waterCov = 0f;

            if (Planner != null)
            {
                RegionChunkId nearId = ChunkAt(RegionChunkRing.Near, eastM, southM);
                if (_loaded.TryGetValue(nearId, out RegionChunkView view))
                {
                    slope = view.Data.SlopeAt(eastM, southM);
                    RegionData td = view.Data.TerrainData;
                    int gx = Mathf.Clamp(Mathf.RoundToInt((float)((eastM - view.Data.MinEastM) / view.Data.CellMeters)), 0, td.Resolution - 1);
                    int gz = Mathf.Clamp(Mathf.RoundToInt((float)((southM - view.Data.MinSouthM) / view.Data.CellMeters)), 0, td.Resolution - 1);
                    int idx = gx + gz * td.Resolution;
                    lakeDepth = td.LakeDepth[idx];
                    waterCov = td.WaterCoverage != null ? td.WaterCoverage[idx] : 0f;
                    return RegionLocomotionMath.ClassifyGround(h, lakeDepth, waterCov, slope, TraversalSpec);
                }
            }

            Coordinates.WorldMetersToMap(eastM, southM, out float mapX, out float mapY);
            int cell = Region.CellFromMap(mapX, mapY);
            lakeDepth = Region.LakeDepth[cell];
            float step = Math.Max(4f, Region.CellMeters * 0.25f);
            float dx = (SampleCoarseHeight(eastM + step, southM) - SampleCoarseHeight(eastM - step, southM)) / (2f * step);
            float dz = (SampleCoarseHeight(eastM, southM + step) - SampleCoarseHeight(eastM, southM - step)) / (2f * step);
            slope = Mathf.Sqrt(dx * dx + dz * dz);
            return RegionLocomotionMath.ClassifyGround(h, lakeDepth, waterCov, slope, TraversalSpec);
        }

        private float SampleCoarseHeight(double eastM, double southM)
        {
            if (Region == null) return 0f;
            float gx = (float)(eastM / Region.CellMeters - 0.5);
            float gz = (float)(southM / Region.CellMeters - 0.5);
            float h = RegionChunkData.SampleBilinear(Region.Height, Region.Resolution, gx, gz);
            return h > 0f ? h : 0f;
        }

        internal bool IsOpenSea(double eastM, double southM)
        {
            // The detail sampler warps by a fraction of a coarse cell. Only reject water early
            // when all surrounding coarse samples are below sea level.
            int resolution = Region.Resolution;
            int x = Mathf.FloorToInt((float)(eastM / Region.CellMeters - 0.5));
            int z = Mathf.FloorToInt((float)(southM / Region.CellMeters - 0.5));
            for (int y = z - 1; y <= z + 2; y++)
            {
                for (int i = x - 1; i <= x + 2; i++)
                {
                    int index = Mathf.Clamp(i, 0, resolution - 1) + Mathf.Clamp(y, 0, resolution - 1) * resolution;
                    if (Region.Height[index] > 0f) return false;
                }
            }
            return true;
        }

        public void SetChunksVisible(bool visible)
        {
            if (_chunkRoot != null && _chunkRoot.gameObject.activeSelf != visible)
                _chunkRoot.gameObject.SetActive(visible);
        }

        public void ClearAll()
        {
            if (_grassland != null) _grassland.Clear();
            if (_harvest) _harvest.ResetLanding();
            if (_fracturedRocks) _fracturedRocks.Clear();
            foreach (RegionEcologyLayers ecoLayers in _ecologyLayersById.Values)
                if (ecoLayers) ecoLayers.Clear();
            _ecologyWorlds = null;
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
            _readyQueue = new ConcurrentQueue<(RegionChunkId, RegionChunkView.PreparedChunk, Exception)>();
            _coverageQueue.Clear();
            _scheduledCoverage.Clear();
            _propUploads.Clear();
            _inFlight.Clear();
            _desired.Clear();
            _buildOrder.Clear();
            foreach (var kv in _loaded)
                kv.Value.Dispose();
            _loaded.Clear();
            _groundModels?.Dispose();
            _groundModels = null;
            _propAnchors = null;
            _propCatalog = null;
            _hasFocus = false;
            _hasNormalPlan = false;
            _divePriority = null;
            if(_terrainEdit!=null && ReferenceEquals(RegionChunkBuilder.ActiveEditSession,_terrainEdit))
                RegionChunkBuilder.ActiveEditSession=null;
            _terrainEdit=null;
            Region = null;
            Coordinates = null;
            Planner = null;
        }

        private TerrainEditor.TerrainEditSession _terrainEdit;

        public static void AttachEdits(Transform root, RegionChunkData data, TerrainEditor.TerrainEditSession edit)
        {
            var source=RegionPropAssets.ResolveSource();
            foreach(var e in edit.ResolveEntities())
            {
                double x=e.EastM-data.MinEastM, z=e.SouthM-data.MinSouthM;
                if(e.Excluded || e.RuleBased || x<0 || z<0 || x>=data.SizeMeters || z>=data.SizeMeters) continue;
                var models=source?.Models(RegionPropAssets.DomainOf(e.CatalogId),e.CatalogId);
                if(models==null || models.Count==0 || !models[0].Lod0)
                {
                    UnityEngine.Debug.LogWarning("Terrain edit: missing model "+e.CatalogId+" ("+e.StableId+")");
                    continue;
                }
                var instance=UnityEngine.Object.Instantiate(models[0].Lod0,root,false);
                instance.name=e.StableId;
                instance.transform.localPosition=new Vector3((float)x,e.HeightM,-(float)z);
                instance.transform.localRotation=Quaternion.Euler(e.PitchDeg,e.YawDeg,e.RollDeg);
                instance.transform.localScale*=e.Scale;
                if(!instance.GetComponentInChildren<Collider>())
                {
                    foreach(var filter in instance.GetComponentsInChildren<MeshFilter>())
                        if(filter.sharedMesh) filter.gameObject.AddComponent<MeshCollider>().sharedMesh=filter.sharedMesh;
                }
            }
        }

        private void OnDestroy()
        {
            ClearAll();
        }
    }
}
