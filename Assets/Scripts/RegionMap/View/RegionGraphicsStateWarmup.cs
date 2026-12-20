using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 描画状態（D3D12 の PSO など）を起動時に先に作る。初めて描く組み合わせに出会った時に作ると、
    /// 最初の降下で 1 フレーム 170〜230 ms 止まっていた（2026-12-20 探索 v1 の K8。2回目以降の降下では出ない）。
    /// <list type="bullet">
    /// <item><c>-traceGraphicsStates &lt;path&gt;</c>：起動から終了までに使った描画状態を記録し、終了時に path へ保存する。</item>
    /// <item>それ以外：StreamingAssets/RegionMap/explore-&lt;API&gt;.graphicsstate があれば、起動時に温める（<c>-noGraphicsWarmup</c> で切る）。</item>
    /// </list>
    /// 記録は同じグラフィックス API・品質設定の時だけ効く。描くものを大きく変えたら記録を取り直す。
    /// </summary>
    internal static class RegionGraphicsStateWarmup
    {
        /// <summary>起動時に温めた描画状態の数と時間（ms）。温めていない時は -1。</summary>
        internal static int WarmedStates { get; private set; } = -1;
        internal static float WarmupMs { get; private set; }
        internal static string Note { get; private set; } = "";

        private static GraphicsStateCollection _trace;
        private static string _tracePath;

        internal static string BundledPath =>
            Path.Combine(Application.streamingAssetsPath, "RegionMap", "explore-" + SystemInfo.graphicsDeviceType + ".graphicsstate");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Begin()
        {
            if (Application.isEditor) return;
            string trace = Argument("-traceGraphicsStates");
            if (!string.IsNullOrEmpty(trace))
            {
                _tracePath = Path.GetFullPath(trace);
                _trace = new GraphicsStateCollection();
                // 場面の読み込み前は記録を始められないことがある（12-20 の fix7 で 0 状態）。断られたら読み込み後に取り直す
                if (_trace.BeginTrace()) Note = "記録中 → " + _tracePath;
                else
                {
                    Note = "記録を始められない（場面の読み込み前）";
                    _retryTrace = true;
                }
                Application.quitting += SaveTrace;
                return;
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-noGraphicsWarmup") >= 0)
            {
                Note = "切（-noGraphicsWarmup）";
                return;
            }
            string path = BundledPath;
            if (!File.Exists(path))
            {
                Note = "記録なし（" + Path.GetFileName(path) + "）";
                return;
            }
            var collection = new GraphicsStateCollection();
            if (!collection.LoadFromFile(path))
            {
                Note = "読めない（" + Path.GetFileName(path) + "）";
                return;
            }
            var watch = Stopwatch.StartNew();
            collection.WarmUp(default(Unity.Jobs.JobHandle)).Complete();
            WarmupMs = (float)watch.Elapsed.TotalMilliseconds;
            WarmedStates = collection.totalGraphicsStateCount;
            Note = Path.GetFileName(path);
        }

        private static bool _retryTrace;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void RetryTrace()
        {
            if (!_retryTrace || _trace == null) return;
            _retryTrace = false;
            Note = _trace.BeginTrace() ? "記録中（場面の読み込み後から）→ " + _tracePath : "記録を始められない（この Player では記録できない）";
        }

        /// <summary>記録を保存する（通し試験は終了の前に呼ぶ。終了時にも呼ばれる）。</summary>
        internal static void SaveTrace()
        {
            if (_trace == null) return;
            if (!_trace.isTracing)
            {
                _trace = null;
                return;
            }
            _trace.EndTrace();
            Directory.CreateDirectory(Path.GetDirectoryName(_tracePath));
            _trace.SaveToFile(_tracePath);
            Note = string.Format(System.Globalization.CultureInfo.InvariantCulture, "記録 {0} 状態 → {1}", _trace.totalGraphicsStateCount, _tracePath);
            _trace = null;
        }

        private static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
