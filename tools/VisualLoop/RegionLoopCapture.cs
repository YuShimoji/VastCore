// scripts/visual-loop.ps1 が写しの Assets/Scripts/RegionMap/Editor/ へ置いて使い、終わったら消す。製品には入れない。
// 通常の入口と同じ手順で着地し、固定視点を歩行カメラで描いて PNG と1フレームの時間にする。
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    [InitializeOnLoad]
    public static class RegionLoopCapture
    {
        [Serializable] class Shot { public string name; public double east, south; public float agl, yaw, pitch, fov; }
        [Serializable] class Place { public string look; public Shot[] shots; }

        const string Key = "RegionLoop.Out";
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly StringBuilder Perf = new StringBuilder("what,frame_ms,gpu_ms,grass_triangles\n");
        static Place _place;
        static int _phase, _wait, _shot, _frames, _gpuFrames;
        static double _started, _dive, _until, _cpu, _gpu;
        static RenderTexture _target;

        static RegionLoopCapture() { if (SessionState.GetString(Key, "").Length > 0) EditorApplication.update += Tick; }

        public static void Run()
        {
            string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", ""));
            EditorUtility.audioMasterMute = true;
            RegionMapMenu.EnsureExplorerScene();
            EditorSceneManager.OpenScene(RegionMapMenu.ExplorerScenePath);
            typeof(RegionExplorerSmoke).GetMethod("ApplyRegionArguments", Any).Invoke(null, null);
            SessionState.SetString(Key, output);
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "visual loop 1920x1080");
            EditorApplication.isPlaying = true;
        }

        static void Finish(string text, int code)
        {
            EditorApplication.update -= Tick;
            string output = SessionState.GetString(Key, "");
            File.WriteAllText(Path.Combine(output, "perf.csv"), Perf.ToString());
            File.WriteAllText(Path.Combine(output, "status.txt"), text);
            SessionState.EraseString(Key);
            EditorApplication.Exit(code);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            try { Step(SessionState.GetString(Key, "")); }
            catch (Exception e) { Debug.LogException(e); Finish("FAIL: " + e, 1); }
        }

        static void Step(string output)
        {
            double now = EditorApplication.timeSinceStartup;
            if (_started <= 0)
            {
                _started = now;
                Application.runInBackground = true;
                _place = JsonUtility.FromJson<Place>(File.ReadAllText(Path.Combine(output, "place.json")));
            }
            AudioListener.volume = 0f;
            var explorer = UnityEngine.Object.FindFirstObjectByType<RegionExplorer>();
            if (_phase < 2 && now - _started > 240) { Finish("FAIL: 着地まで進まない phase " + _phase, 1); return; }
            if (!explorer || !explorer.IsReady) return;
            RegionWorldSession world = explorer.WorldSession;
            if (_phase == 0)
            {
                if (explorer.MotionBusy) return;
                string[] p = _place.look.Split(',');
                explorer.MoveCursor(float.Parse(p[0], Inv), float.Parse(p[1], Inv));
                if (!explorer.DiveToOpenWorldAtCursor()) { Finish("FAIL: ダイブできない", 1); return; }
                _dive = now; _phase = 1; return;
            }
            if (_phase == 1)
            {
                // 着地に失敗すると地図へ戻る。その時だけやり直す。
                if (world.Mode == RegionWorldMode.Overview2D && !explorer.MotionBusy && now - _dive > 3) { _phase = 0; return; }
                if (world.Mode != RegionWorldMode.OpenWorld3D || world.Streamer.PendingBuildCount != 0) return;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                world.WorldCamera.GetComponent<RegionOpenWorldCamera>().enabled = false;
                foreach (Renderer r in world.Locomotion.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = true;
                _target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                world.WorldCamera.targetTexture = _target;
                Pose(world, _place.shots[0], now);
                _phase = 2; return;
            }
            if (_wait > 0) { _wait--; return; }
            if (now < _until) return;
            Shot s = _place.shots[_shot];
            if (_frames == 0) Save(Path.Combine(output, s.name + ".png"));
            FrameTimingManager.CaptureFrameTimings();
            var t = new FrameTiming[1];
            if (FrameTimingManager.GetLatestTimings(1, t) == 1 && t[0].gpuFrameTime > 0) { _gpu += t[0].gpuFrameTime; _gpuFrames++; }
            _cpu += Time.unscaledDeltaTime;
            if (++_frames < 200) return;
            var grass = world.Streamer.GetComponent("RegionHarvestView");
            object triangles = grass ? grass.GetType().GetProperty("SubmittedTriangles", Any)?.GetValue(grass) : null;
            Perf.AppendLine(string.Format(Inv, "{0},{1:0.00},{2:0.00},{3}", s.name, 1000 * _cpu / _frames, _gpuFrames > 0 ? _gpu / _gpuFrames : -1, triangles ?? "-"));
            if (++_shot >= _place.shots.Length) { Finish("PASS " + DateTime.Now.ToString("s"), 0); return; }
            Pose(world, _place.shots[_shot], now);
        }

        static void Pose(RegionWorldSession world, Shot s, double now)
        {
            float g = world.Streamer.SampleGroundHeight(s.east, s.south);
            world.Streamer.Coordinates.WorldToLocal(s.east, g + s.agl, s.south, out float x, out float y, out float z);
            world.WorldCamera.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(s.pitch, s.yaw, 0));
            world.WorldCamera.fieldOfView = s.fov;
            _frames = _gpuFrames = 0; _cpu = _gpu = 0; _wait = 90; _until = now + 3;
        }

        static void Save(string path)
        {
            RenderTexture old = RenderTexture.active;
            RenderTexture.active = _target;
            var tex = new Texture2D(_target.width, _target.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, _target.width, _target.height), 0, 0);
            tex.Apply();
            RenderTexture.active = old;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }
}
