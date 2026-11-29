using System;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 2D 見下ろし画面 ⇄ 3D 空間（OpenWorld3D / DroneRecon3D）のシームレス降下・上昇遷移を制御する。
    /// 雲通過フォグと 2D オーバーレイフェードを同期させる。
    /// </summary>
    public sealed class DiveTransitionController : MonoBehaviour
    {
        public float DiveDurationSeconds = 2.1f;
        public float AscendDurationSeconds = 1.6f;

        [Tooltip("降下の終わり（進み具合）から先は、チャンクの生成待ちが残る間ゆっくり進める。")]
        public float LandingHoldFrom = 0.8f;
        [Tooltip("生成待ちの間の降下の速さ（通常を 1 とした倍率）。")]
        public float LandingHoldRate = 0.15f;
        [Tooltip("生成待ちのために着地を遅らせる最長の秒数。")]
        public float MaxLandingHoldSeconds = 2f;
        [Tooltip("生成待ちが 0 になってから着地するまでに置く秒数（最後に作ったチャンクの初回の描画を降下中に済ませる）。")]
        public float LandingSettleSeconds = 0.2f;

        /// <summary>直近のダイブで、生成待ちのために着地を遅らせた秒数。</summary>
        public float LastLandingHoldSeconds { get { return _held; } }

        public bool IsTransitioning { get { return _active; } }
        public bool IsAscending { get { return _ascending; } }
        public float Progress { get { return _progress; } }

        private readonly DiveTransitionCurve _curve = new DiveTransitionCurve();
        private bool _active;
        private bool _ascending;
        private float _elapsed;
        private float _duration;
        private float _progress;
        private float _held;
        private float _settled;
        private double _targetEastM;
        private double _targetSouthM;
        private float _cloudCover;
        private float _baseFogDensity;
        private float _yawDegrees;
        private Pose _handoff;
        private Pose _approachStart;
        private bool _approach;

        private Camera _camera;
        private CanvasGroup _overlay2D;
        private RegionChunkStreamer _streamer;
        private Action _onComplete;

        public void BeginDive(Camera camera, CanvasGroup overlay2D, RegionChunkStreamer streamer,
            double targetEastM, double targetSouthM, float visibleWidthMeters,
            Pose arrival, float cloudCover, float baseFogDensity,
            Action onComplete)
        {
            _camera = camera;
            _overlay2D = overlay2D;
            _streamer = streamer;
            _targetEastM = targetEastM;
            _targetSouthM = targetSouthM;
            _cloudCover = cloudCover;
            _baseFogDensity = baseFogDensity;
            _yawDegrees = 0f;
            _onComplete = onComplete;

            SetCurve(visibleWidthMeters, arrival);

            _approach = false;
            _ascending = false;
            _elapsed = 0f;
            _duration = Mathf.Max(0.4f, DiveDurationSeconds);
            _progress = 0f;
            _held = 0f;
            _settled = 0f;
            _active = true;

            ApplyFrame(0f);
        }

        public void BeginAscend(Camera camera, CanvasGroup overlay2D, RegionChunkStreamer streamer,
            double currentEastM, double currentSouthM, float visibleWidthMeters,
            Pose departure,
            float cloudCover, float baseFogDensity, Action onComplete)
        {
            _camera = camera;
            _overlay2D = overlay2D;
            _streamer = streamer;
            _targetEastM = currentEastM;
            _targetSouthM = currentSouthM;
            _cloudCover = cloudCover;
            _baseFogDensity = baseFogDensity;
            _yawDegrees = departure.rotation.eulerAngles.y;
            _onComplete = onComplete;

            SetCurve(visibleWidthMeters, departure);

            _approach = false;
            _ascending = true;
            _elapsed = 0f;
            _duration = Mathf.Max(0.4f, AscendDurationSeconds);
            _progress = 0f;
            _active = true;

            ApplyFrame(0f);
        }

        public void BeginGroundApproach(Camera camera, Pose departure, Pose arrival, float baseFogDensity, Action onComplete)
        {
            _camera = camera;
            _approachStart = departure;
            _handoff = arrival;
            _baseFogDensity = baseFogDensity;
            _onComplete = onComplete;
            _approach = true;
            _ascending = false;
            _elapsed = 0f;
            _progress = 0f;
            _duration = 1.2f;
            _active = true;
            ApplyFrame(0f);
        }

        private void SetCurve(float visibleWidthMeters, Pose pose)
        {
            _handoff = pose;
            float ground = _streamer.SampleGroundHeight(_targetEastM, _targetSouthM);
            // 広域表示からも、準備済みの遠景を越える高さで地図を透かさない。
            float maxBackdropAltitude = 12000f / (2f * Mathf.Tan(_camera.fieldOfView * Mathf.Deg2Rad * 0.5f) * _camera.aspect);
            _curve.StartAglMeters = Mathf.Min(maxBackdropAltitude,
                DiveTransitionCurve.ComputeSyncAltitude(visibleWidthMeters, _camera.fieldOfView, _camera.aspect));
            _curve.TargetAglMeters = Mathf.Max(1.5f, pose.position.y - ground);
            _curve.TargetPitchDegrees = Mathf.Clamp(Mathf.DeltaAngle(0f, pose.rotation.eulerAngles.x), -15f, 90f);
        }

        public void Cancel()
        {
            if (_active) RestoreBaseFog();
            _active = false;
            _onComplete = null;
        }

        private void Update()
        {
            if (!_active) return;

            float dt = Time.unscaledDeltaTime;
            // 着地の瞬間にチャンクの実体化が重なると、着地後に 60 ms 台のフレームが出る（2026-11-29 計測、
            // 生成待ちが残った回だけ）。降下の終わりは高さも向きもほとんど動かないので、そこで生成を待つ。
            _settled = _streamer != null && _streamer.PendingBuildCount > 0 ? 0f : _settled + dt;
            if (!_ascending && !_approach && _streamer != null && _settled < LandingSettleSeconds &&
                _elapsed >= _duration * LandingHoldFrom && _held < MaxLandingHoldSeconds)
            {
                float slowed = dt * LandingHoldRate;
                _held += dt - slowed;
                dt = slowed;
            }
            _elapsed += dt;
            _progress = Mathf.Clamp01(_elapsed / _duration);
            ApplyFrame(_progress);

            if (_progress >= 1f)
            {
                _active = false;
                RestoreBaseFog();
                Action done = _onComplete;
                _onComplete = null;
                done?.Invoke();
            }
        }

        private void ApplyFrame(float t)
        {
            if (_approach)
            {
                float blend = Mathf.SmoothStep(0f, 1f, t);
                _camera.transform.SetPositionAndRotation(Vector3.Lerp(_approachStart.position, _handoff.position, blend),
                    Quaternion.Slerp(_approachStart.rotation, _handoff.rotation, blend));
                return;
            }
            if (_streamer == null || _streamer.Coordinates == null || _camera == null) return;
            float groundH = _streamer.SampleGroundHeight(_targetEastM, _targetSouthM);
            _curve.Evaluate(t, groundH, _cloudCover, _ascending,
                out float altM, out float pitchDeg, out float alpha2D, out float cloudPassFog);

            _streamer.Coordinates.WorldToLocal(_targetEastM, altM, _targetSouthM,
                out float lx, out float ly, out float lz);
            float handoff = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 1f, _ascending ? 1f - t : t));
            _camera.transform.SetPositionAndRotation(Vector3.Lerp(new Vector3(lx, ly, lz), _handoff.position, handoff),
                Quaternion.Slerp(Quaternion.Euler(pitchDeg, _yawDegrees, 0f), _handoff.rotation, handoff));

            if (_overlay2D != null) _overlay2D.alpha = alpha2D;

            // 雲層通過時の柔らかなフォグ加算
            Vector4 fogParams = Shader.GetGlobalVector("_RegionFogParams");
            fogParams.x = _baseFogDensity + cloudPassFog * 0.00055f;
            Shader.SetGlobalVector("_RegionFogParams", fogParams);
        }

        private void RestoreBaseFog()
        {
            Vector4 fogParams = Shader.GetGlobalVector("_RegionFogParams");
            fogParams.x = _baseFogDensity;
            Shader.SetGlobalVector("_RegionFogParams", fogParams);
        }
    }
}
