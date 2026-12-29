using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Profiling;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 歩いて掘る操作の自動の測定（VGS-025）。立つ・歩く・掘り進む・真下を掘る、の順に動かし、
    /// 全フレームの時間と、足元の当たり判定が抜けた回数を書き出す。
    /// </summary>
    public sealed class RegionDigWalkCheck : MonoBehaviour
    {
        private const float LimitMs = 33f;

        private struct Frame
        {
            public string Phase;
            public float Ms, LoopMs;
            public bool Swap;
        }

        /// <summary>結果を書くフォルダー。</summary>
        public string Output;
        /// <summary>今の画面を撮る（名前）。無ければ撮らない。</summary>
        public Action<string> Shot;
        /// <summary>終わった時に呼ぶ。引数はエラー（無ければ null）。</summary>
        public Action<Exception> Finished;

        private readonly List<Frame> _frames = new List<Frame>();
        private RegionDigWalk _walk;
        private ProfilerRecorder _loop;
        private string _phase;
        private int _shown, _solid, _downDigs, _noGround, _below, _inRock;
        private float _deepestSink, _bottom, _deepest;

        private IEnumerator Start()
        {
            _walk = GetComponent<RegionDigWalk>();
            _walk.Automatic = true;
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _loop = ProfilerRecorder.StartNew(new ProfilerCategory("Any"), "PlayerLoop");
            IEnumerator run = Run();
            while (true)
            {
                try
                {
                    if (!run.MoveNext()) break;
                }
                catch (Exception error)
                {
                    Finished?.Invoke(error);
                    yield break;
                }
                yield return run.Current;
            }
            Finished?.Invoke(null);
        }

        private void OnDestroy() => _loop.Dispose();

        private void Update()
        {
            if (_phase == null) return;
            RegionDigSite site = _walk.Prototype.Site;
            _frames.Add(new Frame
            {
                Phase = _phase, Ms = Time.unscaledDeltaTime * 1000f, LoopMs = _loop.Valid ? _loop.LastValue / 1e6f : 0f,
                Swap = site.Shown != _shown || site.Solid != _solid,
            });
            _shown = site.Shown;
            _solid = site.Solid;
        }

        private void LateUpdate()
        {
            if (_phase == null) return;
            Vector3 feet = _walk.Feet;
            if (feet.y < _bottom) _below++;
            if (!Physics.Raycast(feet + Vector3.up, Vector3.down, out RaycastHit hit, 60f)) _noGround++;
            else _deepestSink = Mathf.Max(_deepestSink, hit.point.y - feet.y);
            _deepest = Mathf.Max(_deepest, _walk.Prototype.OriginalGround(feet) - feet.y);
            RegionDigSite site = _walk.Prototype.Site;
            if (site.Busy) return;
            Vector3 chest = _walk.Prototype.ToVolume(feet + Vector3.up);
            if (site.Volume.Density(chest.x, chest.y, chest.z) > 0.05f) _inRock++;
        }

        private void Begin(string phase)
        {
            _shown = _walk.Prototype.Site.Shown;
            _solid = _walk.Prototype.Site.Solid;
            _phase = phase;
        }

        private IEnumerator Run()
        {
            while (!_walk.Ready) yield return null;
            RegionDigPrototype stage = _walk.Prototype;
            _bottom = stage.ToScene(0f, stage.Site.Volume.MinY, 0f).y;
            float[] mouth = stage.Sample.Mouth, end = stage.Sample.End;
            Vector3 goal = stage.ToScene(mouth[0], mouth[1], mouth[2]);
            Vector3 ahead = Vector3.ProjectOnPlane(goal - _walk.Feet, Vector3.up).normalized;
            for (float t = 0f; t < 6f; t += Time.unscaledDeltaTime)
            {
                _walk.Walk(Vector3.zero, Time.deltaTime);
                yield return null;
            }

            Begin("stand");
            for (float t = 0f; t < 5f; t += Time.unscaledDeltaTime)
            {
                _walk.Walk(Vector3.zero, Time.deltaTime);
                yield return null;
            }

            Begin("walk");
            for (float t = 0f; t < 6f; t += Time.unscaledDeltaTime)
            {
                Vector3 way = t < 3f ? ahead : -ahead;
                _walk.LookAt(_walk.Feet + way * 4f + Vector3.up * 1.4f);
                _walk.Walk(way * 0.7f, Time.deltaTime);
                yield return null;
            }
            _phase = null;
            _walk.Return();
            yield return null;

            // 斜面へ向かって、足元から頭の上までを順に削りながら歩く
            Vector3 from = _walk.Feet;
            Begin("tunnel");
            var heights = new[] { 0.9f, 1.9f, 1.4f };
            int next = 0;
            for (float t = 0f; t < 30f; t += Time.unscaledDeltaTime)
            {
                _walk.LookAt(_walk.Feet + ahead * 2f + Vector3.up * heights[next % heights.Length]);
                if (_walk.DigAhead()) next++;
                _walk.Walk(ahead * 0.45f, Time.deltaTime);
                if (Vector3.ProjectOnPlane(_walk.Feet - from, Vector3.up).magnitude > 22f) break;
                yield return null;
            }
            while (stage.Site.Busy) yield return null;
            _phase = null;
            float advanced = Vector3.ProjectOnPlane(_walk.Feet - from, Vector3.up).magnitude;
            float tunnelDepth = stage.OriginalGround(_walk.Feet) - _walk.Feet.y;
            Shot?.Invoke("play-tunnel-ahead");
            _walk.LookAt(from + Vector3.up * 1.6f);
            Shot?.Invoke("play-tunnel-back");
            for (int i = 0; i < 20; i++) yield return null;

            // 立っている真下を掘り続ける。古い当たり判定が先に消えると、ここで落ちる
            Begin("down");
            float top = _walk.Feet.y;
            int before = _walk.Digs;
            for (float t = 0f; t < 6f; t += Time.unscaledDeltaTime)
            {
                _walk.LookAt(_walk.Feet + ahead * 0.15f);
                _walk.DigAhead();
                _walk.Walk(Vector3.zero, Time.deltaTime);
                yield return null;
            }
            for (float t = 0f; t < 1.5f; t += Time.unscaledDeltaTime)
            {
                _walk.Walk(Vector3.zero, Time.deltaTime);
                yield return null;
            }
            while (stage.Site.Busy) yield return null;
            _phase = null;
            float down = top - _walk.Feet.y;
            _downDigs = _walk.Digs - before;
            _walk.LookAt(_walk.Feet + ahead * 1.5f + Vector3.up * 3f);
            Shot?.Invoke("play-down");
            _walk.Return();
            _walk.LookAt(goal + Vector3.up);
            Shot?.Invoke("play-mouth");
            Write(advanced, tunnelDepth, down);
        }

        private void Write(float advanced, float tunnelDepth, float down)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            var text = new StringBuilder();
            text.AppendLine($"screen,{Screen.width}x{Screen.height},editor,{Application.isEditor},gpu,{SystemInfo.graphicsDeviceName}");
            text.AppendLine("phase,frames,median_ms,p95_ms,p99_ms,max_ms,over_33ms,swap_frames,swap_median_ms,swap_max_ms,swap_over_33ms,loop_median_ms,loop_max_ms");
            foreach (string phase in new[] { "stand", "walk", "tunnel", "down" })
            {
                // 差し替えの重さは、同じフレームか次のフレームに出る
                List<Frame> all = _frames.Where(f => f.Phase == phase).ToList();
                var swaps = new List<float>();
                for (int i = 0; i < all.Count; i++)
                    if (all[i].Swap || i > 0 && all[i - 1].Swap || i + 1 < all.Count && all[i + 1].Swap) swaps.Add(all[i].Ms);
                float[] ms = all.Select(f => f.Ms).OrderBy(v => v).ToArray(), loop = all.Select(f => f.LoopMs).OrderBy(v => v).ToArray();
                float[] swap = swaps.OrderBy(v => v).ToArray();
                text.AppendLine(string.Join(",", phase, ms.Length.ToString(c), At(ms, 0.5f), At(ms, 0.95f), At(ms, 0.99f), At(ms, 1f),
                    ms.Count(v => v > LimitMs).ToString(c), swap.Length.ToString(c), At(swap, 0.5f), At(swap, 1f),
                    swap.Count(v => v > LimitMs).ToString(c), At(loop, 0.5f), At(loop, 1f)));
            }
            List<RegionDigSite.Timing> digs = _walk.Prototype.Site.Timings;
            text.AppendLine("digs,batches,bricks_median,worker_median_ms,worker_max_ms,upload_max_ms,collider_max_ms,seen_median_ms,seen_p95_ms,seen_max_ms,solid_median_ms,solid_max_ms");
            float[] Sorted(Func<RegionDigSite.Timing, double> pick) => digs.Select(d => (float)pick(d)).OrderBy(v => v).ToArray();
            float[] worker = Sorted(d => d.WorkerMs), seen = Sorted(d => d.SeenMs), solid = Sorted(d => d.SolidMs);
            text.AppendLine(string.Join(",", _walk.Digs.ToString(c), digs.Count.ToString(c), At(Sorted(d => d.Bricks), 0.5f), At(worker, 0.5f), At(worker, 1f),
                At(Sorted(d => d.UploadMs), 1f), At(Sorted(d => d.ColliderMs), 1f), At(seen, 0.5f), At(seen, 0.95f), At(seen, 1f), At(solid, 0.5f), At(solid, 1f)));
            text.AppendLine("no_ground_frames,below_volume_frames,chest_in_rock_frames,deepest_sink_m,tunnel_advanced_m,tunnel_depth_m,dug_down_m,deepest_m,down_digs");
            text.AppendLine(string.Join(",", _noGround.ToString(c), _below.ToString(c), _inRock.ToString(c), _deepestSink.ToString("F3", c),
                advanced.ToString("F2", c), tunnelDepth.ToString("F2", c), down.ToString("F2", c), _deepest.ToString("F2", c), _downDigs.ToString(c)));
            Directory.CreateDirectory(Output);
            File.WriteAllText(Path.Combine(Output, "dig-walk.csv"), text.ToString());
            var each = new StringBuilder("phase,ms,loop_ms,swap\n");
            foreach (Frame f in _frames)
                each.Append(f.Phase).Append(',').Append(f.Ms.ToString("F2", c)).Append(',').Append(f.LoopMs.ToString("F2", c)).Append(',').Append(f.Swap ? 1 : 0).Append('\n');
            File.WriteAllText(Path.Combine(Output, "dig-walk-frames.csv"), each.ToString());
            Debug.Log("[RegionMap] 歩いて掘る測定\n" + text);
        }

        private static string At(float[] sorted, float share) => sorted.Length == 0 ? ""
            : sorted[Mathf.Clamp(Mathf.CeilToInt(share * sorted.Length) - 1, 0, sorted.Length - 1)].ToString("F2", CultureInfo.InvariantCulture);
    }
}
