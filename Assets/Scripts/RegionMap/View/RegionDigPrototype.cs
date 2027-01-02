using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 掘れる地形の試作の場面（VGS-025）。<see cref="RegionDigSample"/> の 1 か所の周りだけを、地域探索と同じ関数と材質で作る。
    /// 地域探索（広い世界）にはつながない。再生すると作られ、場面には何も保存しない。
    /// </summary>
    public sealed class RegionDigPrototype : MonoBehaviour
    {
        /// <summary>体積の升目（m）。</summary>
        public float voxelMeters = 0.25f;
        /// <summary>周りに作る近景のチャンクの輪の数（1 で 3×3 枚、1 枚 512 m）。</summary>
        public int rings = 1;

        public RegionDigSite Site { get; private set; }
        public RegionDigSample Sample { get; private set; }
        public Camera Eye { get; private set; }

        private readonly List<RegionChunkView> _chunks = new List<RegionChunkView>();
        private RegionGrasslandCover _grass;
        private RegionWorldCoordinates _coords;
        private Transform _digChunk, _sun;
        private RegionChunkData _home;
        private Quaternion _northWest;

        private void Awake()
        {
            if (Application.isPlaying) Build();
        }

        /// <summary>場面を作る（再生の開始時と、Editor の撮影）。穴はまだ掘らない。</summary>
        public void Build()
        {
            RegionData region = RegionGenerator.Generate(new RegionSpec { Seed = RegionDigSample.Seed });
            // 地域探索の既定（-terrainRelief 1）と同じ起伏にする
            float relief = RegionChunkBuilder.ExtraRelief;
            Func<double, double, float> mask = RegionChunkBuilder.ReliefMask;
            RegionChunkBuilder.ExtraRelief = 1f;
            RegionChunkBuilder.ReliefMask = RegionChunkBuilder.DevelopmentReliefMask(region.Development);
            RegionChunkBuilder.BroadRelief(region.Height, region.Resolution);
            RegionChunkView.PreparedChunk[] prepared;
            const double east = RegionDigSample.EastM, south = RegionDigSample.SouthM;
            var planner = new RegionChunkPlanner();
            RegionChunkId center = planner.ChunkAt(RegionChunkRing.Near, east, south);
            int side = rings * 2 + 1;
            try
            {
                prepared = new RegionChunkView.PreparedChunk[side * side];
                Parallel.For(0, prepared.Length, i => prepared[i] = RegionChunkView.Prepare(RegionChunkBuilder.Build(region, planner,
                    new RegionChunkId(RegionChunkRing.Near, center.X + i % side - rings, center.Z + i / side - rings), renderAlbedo: true)));
            }
            finally
            {
                RegionChunkBuilder.ExtraRelief = relief;
                RegionChunkBuilder.ReliefMask = mask;
            }

            _coords = new RegionWorldCoordinates(region.SizeKm);
            _coords.SetOrigin(east, south);
            RegionChunkView home = null;
            foreach (RegionChunkView.PreparedChunk chunk in prepared)
            {
                RegionChunkView view = RegionChunkView.Create(transform, chunk, _coords);
                view.Root.hideFlags = HideFlags.DontSave;
                view.AttachColliderNow();
                _chunks.Add(view);
                if (view.Data.Contains(east, south) && view.Data.Id.Equals(center)) home = view;
            }

            RegionChunkData data = _home = home.Data;
            float ground = data.HeightAt(east, south);
            Stage(ground);
            _digChunk = home.Root.transform;
            Sample = RegionDigSample.Create((float)(east - data.MinEastM), (float)(south - data.MinSouthM), voxelMeters,
                (x, z) => data.HeightAt(data.MinEastM + x, data.MinSouthM + z));
            Site = RegionDigSite.Create(home, Sample.Volume, (x, z) =>
            {
                RegionSurfaceState state = RegionSurfaceState.EvaluateAt(region, data.MinEastM + x, data.MinSouthM + z, (e, s) => data.HeightAt(e, s), out _);
                return state.Soil + state.Debris;
            });
            _grass = RegionGrasslandCover.AddTo(transform, _chunks, _coords);
        }

        /// <summary>見た目を確かめる穴を掘る。</summary>
        public void DigSample()
        {
            foreach (RegionDigEdit edit in Sample.Edits) Site.Dig(edit);
            Site.Finish();
        }

        /// <summary>草の葉を消す・出す（地面だけの絵を撮る時）。</summary>
        public void ShowGrass(bool on) => _grass.SetVisible(on);

        /// <summary>場面の座標の真上・真下にある、掘る前の地面の高さ（場面の Y）。</summary>
        public float OriginalGround(Vector3 scene)
        {
            Vector3 local = _digChunk.InverseTransformPoint(scene);
            float height = _home.HeightAt(_home.MinEastM + local.x, _home.MinSouthM - local.z);
            return _digChunk.TransformPoint(new Vector3(local.x, height, local.z)).y;
        }

        /// <summary>場面の座標を、体積の座標（東・高さ・南、m）へ。</summary>
        public Vector3 ToVolume(Vector3 scene)
        {
            Vector3 local = _digChunk.InverseTransformPoint(scene);
            return new Vector3(local.x, local.y, -local.z);
        }

        /// <summary>チャンクの北西の角からの位置（東・高さ・南、m）を、場面の座標へ。</summary>
        public Vector3 ToScene(float x, float y, float z) => _digChunk.TransformPoint(new Vector3(x, y, -z));

        public void Look(RegionDigSample.View view)
        {
            Vector3 eye = ToScene(view.EyeX, view.EyeY, view.EyeZ), target = ToScene(view.TargetX, view.TargetY, view.TargetZ);
            Eye.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye));
            Eye.fieldOfView = view.Fov;
        }

        private void Stage(float ground)
        {
            var sun = new GameObject("Sun") { hideFlags = HideFlags.DontSave };
            sun.transform.SetParent(transform, false);
            var light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            var eye = new GameObject("Main Camera") { tag = "MainCamera", hideFlags = HideFlags.DontSave };
            eye.transform.SetParent(transform, false);
            Eye = eye.AddComponent<Camera>();
            Eye.nearClipPlane = 0.08f;
            Eye.farClipPlane = 3000f;
            RegionAtmosphere atmosphere = RegionAtmosphere.Create(RegionAtmosphere.Preset.ClearAfternoon);
            atmosphere.PrepareSun();
            GameObject volume = atmosphere.Apply(Eye, light, ground);
            volume.transform.SetParent(transform, false);
            _sun = sun.transform;
            _northWest = _sun.rotation;
            Backlit(false);
        }

        /// <summary>
        /// 太陽の向き。true は既定の北西（穴は南東を向くので逆光で、断面は全部日陰）、false は南（断面に日が当たる）。
        /// </summary>
        public void Backlit(bool on) => _sun.rotation = on ? _northWest : Quaternion.Euler(_northWest.eulerAngles.x, 23f, 0f);

        private void OnDestroy()
        {
            foreach (RegionChunkView view in _chunks) view.ReleaseAssets();
            _chunks.Clear();
        }
    }
}
