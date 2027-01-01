using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// VGS-026: Seed 49・38 における地形 A〜D（現行・侵食・多層・多層＋局所岩盤メッシュ）の
    /// 単色陰影（材質/草/散布物OFF・Dの岩盤構造保持）および通常描画（4視点＋降下/歩行/境界往復/振り返り/再降下）
    /// を消音・非前面の Unity 実描画で自動撮影・計測する入口。
    /// </summary>
    [InitializeOnLoad]
    public static class RegionMultilayerCompareCapture
    {
        private const string OutKey = "Vastcore.VGS026.Out";
        private const string ModeKey = "Vastcore.VGS026.Mode";
        private const string MonoKey = "Vastcore.VGS026.Mono";
        private const string SiteKey = "Vastcore.VGS026.Site";
        private const string StepKey = "Vastcore.VGS026.Step";

        private struct PoseSpec
        {
            public string Id;
            public double EastM, SouthM;
            public float AglM, YawDeg, PitchDeg, FovDeg;
        }

        private static readonly PoseSpec[] Seed49Poses =
        {
            new PoseSpec { Id = "foot",   EastM = 77312, SouthM = 198400, AglM = 1.7f, YawDeg = 270f, PitchDeg = 22f, FovDeg = 55f },
            new PoseSpec { Id = "slope",  EastM = 77312, SouthM = 198400, AglM = 1.7f, YawDeg = 195f, PitchDeg = 4f,  FovDeg = 55f },
            new PoseSpec { Id = "ridge",  EastM = 77312, SouthM = 198400, AglM = 3.0f, YawDeg = 0f,   PitchDeg = 2f,  FovDeg = 55f },
            new PoseSpec { Id = "border", EastM = 79020, SouthM = 201216, AglM = 6.0f, YawDeg = 90f,  PitchDeg = 12f, FovDeg = 55f },
        };

        private static readonly (double East, double South)[] Seed49Walk =
        {
            (77312, 198400),
            (77280, 198400),
            (77312, 198460),
            (77312, 198400),
        };

        private static readonly PoseSpec[] Seed38Poses =
        {
            new PoseSpec { Id = "foot",   EastM = 85760, SouthM = 128000, AglM = 1.7f, YawDeg = 0f,   PitchDeg = 18f, FovDeg = 55f },
            new PoseSpec { Id = "slope",  EastM = 85760, SouthM = 128000, AglM = 1.7f, YawDeg = 180f, PitchDeg = 6f,  FovDeg = 55f },
            new PoseSpec { Id = "ridge",  EastM = 85760, SouthM = 128000, AglM = 3.0f, YawDeg = 90f,  PitchDeg = 4f,  FovDeg = 55f },
            new PoseSpec { Id = "border", EastM = 86016, SouthM = 128000, AglM = 6.0f, YawDeg = 270f, PitchDeg = 12f, FovDeg = 55f },
        };

        private static readonly (double East, double South)[] Seed38Walk =
        {
            (85760, 128000),
            (85810, 128000),
            (86016, 128000),
            (85760, 128000),
        };

        private static double _startedAt;
        private static int _waitFrames;
        private static double _diveStartedAt;
        private static double _landedAt;
        private static double _settledAt;
        private static ProfilerRecorder _playerLoop;
        private static readonly List<float> _frameMs = new List<float>(512);
        private static readonly List<string> _walkLogs = new List<string>(32);
        private static int _colliderHits;
        private static int _colliderChecks;
        private static float _maxHeightErrM;

        static RegionMultilayerCompareCapture()
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(OutKey, "")))
            {
                ApplyTerrainFlagsFromSession();
                EditorApplication.update += Tick;
            }
        }

        public static void RunFromCommandLine()
        {
            string outDir = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/quality/VGS-026/capture"));
            string site = RegionMapMenu.Argument("-vgsSite", "seed49");
            string mode = RegionMapMenu.Argument("-terrainMode", "A").ToUpperInvariant();
            bool mono = RegionMapMenu.Argument("-monochrome", "false") == "true";
            int seed = site == "seed38" ? 38 : 49;

            Directory.CreateDirectory(outDir);
            RegionMapMenu.EnsureExplorerScene();
            EditorSceneManager.OpenScene(RegionMapMenu.ExplorerScenePath);
            RegionTerrainViewMenu.UseBuildQuality();

            RegionExplorer explorer = UnityEngine.Object.FindFirstObjectByType<RegionExplorer>();
            if (explorer == null)
            {
                WriteStatusAndExit(outDir, "FAIL: RegionExplorer not found", 1);
                return;
            }

            var serialized = new SerializedObject(explorer);
            serialized.FindProperty("_spec.Seed").intValue = seed;
            serialized.FindProperty("_spec.ModernDevelopment").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            SessionState.SetString(OutKey, outDir);
            SessionState.SetString(ModeKey, mode);
            SessionState.SetBool(MonoKey, mono);
            SessionState.SetString(SiteKey, site);
            SessionState.SetInt(StepKey, 0);

            ApplyTerrainFlagsFromSession();
            AudioListener.pause = true;
            AudioListener.volume = 0f;

            EditorApplication.ExecuteMenuItem("Window/General/Game");
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "VGS026 1920x1080");
            EditorApplication.isPlaying = true;
        }

        private static void ApplyTerrainFlagsFromSession()
        {
            string mode = SessionState.GetString(ModeKey, "A");
            bool mono = SessionState.GetBool(MonoKey, false);

            RegionChunkBuilder.WaterChannels = true;
            RegionChunkBuilder.StreetMeshes = true;
            RegionChunkBuilder.SetComparisonMode(
                erosionFilter: mode == "B" || mode == "C" || mode == "D",
                multilayerTerrain: mode == "C" || mode == "D",
                localRockMesh: mode == "D",
                monochromeComparison: mono,
                extraRelief: 1f);
            RegionSurfaceState.Enabled = mode == "C" || mode == "D";
        }

        private static void ResetTerrainFlags()
        {
            RegionChunkBuilder.SetComparisonMode(false, false, false, false, 0f);
            RegionSurfaceState.Enabled = false;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            AudioListener.pause = true;
            AudioListener.volume = 0f;

            string outDir = SessionState.GetString(OutKey, "");
            if (string.IsNullOrEmpty(outDir)) return;

            if (_startedAt <= 0.0)
            {
                _startedAt = EditorApplication.timeSinceStartup;
                _playerLoop = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "PlayerLoop");
            }
            if (EditorApplication.timeSinceStartup - _startedAt > 420.0)
            {
                Finish(outDir, "FAIL: VGS-026 capture timeout (>420s)", 1);
                return;
            }
            if (_playerLoop.Valid && _playerLoop.LastValue > 0)
                _frameMs.Add(_playerLoop.LastValue * 1e-6f);

            if (_waitFrames > 0) { _waitFrames--; return; }

            RegionExplorer explorer = UnityEngine.Object.FindFirstObjectByType<RegionExplorer>();
            if (explorer == null || !explorer.IsReady || explorer.WorldSession == null) return;

            RegionWorldSession world = explorer.WorldSession;
            string site = SessionState.GetString(SiteKey, "seed49");
            string mode = SessionState.GetString(ModeKey, "A");
            bool mono = SessionState.GetBool(MonoKey, false);
            int step = SessionState.GetInt(StepKey, 0);
            PoseSpec[] poses = site == "seed38" ? Seed38Poses : Seed49Poses;
            (double East, double South)[] walk = site == "seed38" ? Seed38Walk : Seed49Walk;
            float mapX = site == "seed38" ? 33.50f : 30.20f;
            float mapY = site == "seed38" ? 50.00f : 77.50f;

            // Step 0: Dive to site
            if (step == 0)
            {
                ApplyTerrainFlagsFromSession();
                _diveStartedAt = EditorApplication.timeSinceStartup;
                explorer.MoveCursor(mapX, mapY);
                if (!explorer.DiveToOpenWorldAtCursor())
                {
                    Finish(outDir, "FAIL: DiveToOpenWorldAtCursor failed", 1);
                    return;
                }
                SessionState.SetInt(StepKey, 1);
                _waitFrames = 10;
                return;
            }

            // Step 1: Wait for OpenWorld3D + chunks settled
            if (step == 1)
            {
                if (world.Mode != RegionWorldMode.OpenWorld3D) return;
                if (_landedAt <= 0.0) _landedAt = EditorApplication.timeSinceStartup;
                if (world.Streamer == null || world.Streamer.PendingBuildCount > 0) return;
                if (_settledAt <= 0.0) _settledAt = EditorApplication.timeSinceStartup;
                if (mono)
            {
                DisableGroundCover(world);
                SuppressNonTerrainVisuals();
            }
                SessionState.SetInt(StepKey, 2);
                _waitFrames = 30;
                return;
            }

            // Steps 2..(2 + poses.Length*2 - 1): position camera & capture 4 poses
            int poseStart = 2;
            int poseEnd = poseStart + poses.Length * 2;
            if (step >= poseStart && step < poseEnd)
            {
                int idx = (step - poseStart) / 2;
                bool isShoot = ((step - poseStart) % 2) == 1;
                PoseSpec p = poses[idx];
                if (!isShoot)
                {
                    if (mono)
                    {
                        DisableGroundCover(world);
                        SuppressNonTerrainVisuals();
                    }
                    world.Streamer.Coordinates.WorldToLocal(p.EastM, 0f, p.SouthM, out float tx, out _, out float tz);
                    if (world.Locomotion != null && Vector2.Distance(new Vector2(world.Locomotion.transform.position.x, world.Locomotion.transform.position.z), new Vector2(tx, tz)) > 80f)
                    {
                        world.Locomotion.transform.position = new Vector3(tx, world.Locomotion.transform.position.y, tz);
                        _waitFrames = 20;
                        return;
                    }
                    if (world.Streamer.PendingBuildCount > 0) return;
                    PlaceCamera(world, p.EastM, p.SouthM, p.AglM, p.YawDeg, p.PitchDeg, p.FovDeg, out float gH, out bool hit, out float hitH);
                    _colliderChecks++;
                    if (hit)
                    {
                        _colliderHits++;
                        float err = Math.Abs(hitH - gH);
                        if (err > _maxHeightErrM) _maxHeightErrM = err;
                    }
                    SessionState.SetInt(StepKey, step + 1);
                    _waitFrames = 18;
                    return;
                }
                else
                {
                    string fname = string.Format(CultureInfo.InvariantCulture, "{0}_{1}_{2}_{3}.png",
                        site, mode, mono ? "mono" : "normal", p.Id);
                    ScreenCapture.CaptureScreenshot(Path.Combine(outDir, fname));
                    SessionState.SetInt(StepKey, step + 1);
                    _waitFrames = 10;
                    return;
                }
            }

            // Monochrome pass ends right after the 4 poses
            if (mono)
            {
                WriteMetrics(outDir, site, mode, mono, world);
                Finish(outDir, string.Format("PASS: {0} {1} mono 4 poses captured", site, mode), 0);
                return;
            }

            // Normal pass: descent/walk/border round-trip/turn-back sequence (walk waypoints + turn-back)
            int walkStart = poseEnd;
            int walkCount = walk.Length + 1; // +1 turn-back frame at end
            int walkEnd = walkStart + walkCount * 2;
            if (step >= walkStart && step < walkEnd)
            {
                int wIdx = (step - walkStart) / 2;
                bool isShoot = ((step - walkStart) % 2) == 1;
                bool isTurnBack = wIdx == walk.Length;
                (double East, double South) wp = isTurnBack ? walk[walk.Length - 1] : walk[wIdx];
                float yaw = isTurnBack ? 180f : (wIdx == 0 ? 270f : (wIdx == 1 ? 180f : (wIdx == 2 ? 90f : 0f)));
                if (!isShoot)
                {
                    world.Streamer.Coordinates.WorldToLocal(wp.East, 0f, wp.South, out float tx, out _, out float tz);
                    if (world.Locomotion != null && Vector2.Distance(new Vector2(world.Locomotion.transform.position.x, world.Locomotion.transform.position.z), new Vector2(tx, tz)) > 80f)
                    {
                        world.Locomotion.transform.position = new Vector3(tx, world.Locomotion.transform.position.y, tz);
                        _waitFrames = 20;
                        return;
                    }
                    if (world.Streamer.PendingBuildCount > 0) return;
                    PlaceCamera(world, wp.East, wp.South, 1.7f, yaw, 8f, 55f, out float gH, out bool hit, out float hitH);
                    _colliderChecks++;
                    if (hit)
                    {
                        _colliderHits++;
                        float err = Math.Abs(hitH - gH);
                        if (err > _maxHeightErrM) _maxHeightErrM = err;
                    }
                    _walkLogs.Add(string.Format(CultureInfo.InvariantCulture,
                        "{{\"step\":{0},\"east\":{1:F1},\"south\":{2:F1},\"ground_m\":{3:F2},\"collider_hit\":{4},\"hit_m\":{5:F2} }}",
                        wIdx, wp.East, wp.South, gH, hit ? "true" : "false", hitH));
                    SessionState.SetInt(StepKey, step + 1);
                    _waitFrames = 16;
                    return;
                }
                else
                {
                    string fname = string.Format(CultureInfo.InvariantCulture, "{0}_{1}_walk_{2:D2}.png", site, mode, wIdx);
                    ScreenCapture.CaptureScreenshot(Path.Combine(outDir, fname));
                    SessionState.SetInt(StepKey, step + 1);
                    _waitFrames = 8;
                    return;
                }
            }

            // Redescent check: ascend & dive back once
            if (step == walkEnd)
            {
                world.ReturnToOverviewImmediate();
                SessionState.SetInt(StepKey, step + 1);
                _waitFrames = 10;
                return;
            }
            if (step == walkEnd + 1)
            {
                explorer.MoveCursor(mapX, mapY);
                explorer.DiveToOpenWorldAtCursor();
                SessionState.SetInt(StepKey, step + 1);
                _waitFrames = 10;
                return;
            }
            if (step == walkEnd + 2)
            {
                if (world.Mode != RegionWorldMode.OpenWorld3D || world.Streamer.PendingBuildCount > 0) return;
                PlaceCamera(world, poses[1].EastM, poses[1].SouthM, poses[1].AglM, poses[1].YawDeg, poses[1].PitchDeg, poses[1].FovDeg, out _, out _, out _);
                SessionState.SetInt(StepKey, step + 1);
                _waitFrames = 18;
                return;
            }
            if (step == walkEnd + 3)
            {
                ScreenCapture.CaptureScreenshot(Path.Combine(outDir, string.Format("{0}_{1}_redescent.png", site, mode)));
                SessionState.SetInt(StepKey, step + 1);
                _waitFrames = 10;
                return;
            }

            WriteMetrics(outDir, site, mode, mono, world);
            Finish(outDir, string.Format("PASS: {0} {1} normal 4 poses + walk + redescent captured", site, mode), 0);
        }

        private static void DisableGroundCover(RegionWorldSession world)
        {
            if (world == null || world.Streamer == null) return;
            var m = world.Streamer.GetType().GetMethod(
                "BindGroundCamera",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (m != null)
                m.Invoke(world.Streamer, new object[] { world.WorldCamera, (Func<bool>)(() => false) });
        }

        private static void SuppressNonTerrainVisuals()
        {
            // 単色比較時は草・散布物・植生・GPUインスタンス描画を全面停止し、地形メッシュと D の LocalRockMesh のみを残す
            foreach (Renderer r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null) continue;
                string n = r.gameObject.name;
                bool keep = n.StartsWith("Chunk ", StringComparison.Ordinal) || n == "LocalRockMesh";
                if (!keep) r.enabled = false;
            }
            foreach (MonoBehaviour mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb == null) continue;
                string t = mb.GetType().Name;
                if (t.IndexOf("Harvest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Grass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Ecology", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Foliage", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Scatter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Prop", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("GroundCover", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("FracturedRock", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mb.enabled = false;
                }
            }
        }

        private static void PlaceCamera(RegionWorldSession world, double eastM, double southM, float aglM,
            float yawDeg, float pitchDeg, float fovDeg, out float groundH, out bool colliderHit, out float hitH)
        {
            Camera cam = world.WorldCamera != null ? world.WorldCamera : Camera.main;
            groundH = 0f;
            colliderHit = false;
            hitH = 0f;
            if (cam == null || world.Streamer == null) return;

            // RegionOpenWorldCamera と Locomotion が LateUpdate でカメラ位置・向きを上書きするのを止める
            if (world.Locomotion != null)
                world.Locomotion.enabled = false;
            foreach (MonoBehaviour mb in cam.GetComponentsInParent<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                string t = mb.GetType().Name;
                if (t.IndexOf("OpenWorldCamera", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Locomotion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("CameraRig", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Walk", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mb.enabled = false;
                }
            }

            world.Streamer.Coordinates.WorldToLocal(eastM, 0f, southM, out float lx, out _, out float lz);
            Vector3 rayStart = new Vector3(lx, 4000f, lz);
            if (Physics.Raycast(rayStart, Vector3.down, out RaycastHit hit, 8000f))
            {
                colliderHit = true;
                hitH = hit.point.y;
                groundH = hitH;
            }
            if (world.Locomotion != null)
                world.Locomotion.transform.position = new Vector3(lx, groundH + 0.1f, lz);
            cam.fieldOfView = fovDeg;
            cam.transform.SetPositionAndRotation(new Vector3(lx, groundH + aglM, lz), Quaternion.Euler(pitchDeg, yawDeg, 0f));
        }

        private static void WriteMetrics(string outDir, string site, string mode, bool mono, RegionWorldSession world)
        {
            float maxMs = 0f, sumMs = 0f;
            var sorted = new List<float>(_frameMs);
            sorted.Sort();
            foreach (float v in sorted) { if (v > maxMs) maxMs = v; sumMs += v; }
            float meanMs = sorted.Count > 0 ? sumMs / sorted.Count : 0f;
            float p95Ms = sorted.Count > 0 ? sorted[(int)(0.95f * (sorted.Count - 1))] : 0f;
            float fps = meanMs > 1e-3f ? 1000f / meanMs : 0f;
            long memBytes = Profiler.GetTotalAllocatedMemoryLong();
            double settleSec = Math.Max(0.0, _settledAt - _diveStartedAt);
            double postLandSec = Math.Max(0.0, _settledAt - _landedAt);

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"site\": \"{0}\", \"mode\": \"{1}\", \"monochrome\": {2},\n", site, mode, mono ? "true" : "false");
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"loaded_chunks\": {0}, \"frame_samples\": {1},\n",
                world.Streamer != null ? world.Streamer.LoadedChunkCount : 0, sorted.Count);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"frame_mean_ms\": {0:F2}, \"frame_p95_ms\": {1:F2}, \"frame_max_ms\": {2:F2}, \"mean_fps\": {3:F1},\n",
                meanMs, p95Ms, maxMs, fps);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"allocated_mb\": {0:F1}, \"dive_to_settle_s\": {1:F2}, \"land_to_settle_s\": {2:F2},\n",
                memBytes / (1024.0 * 1024.0), settleSec, postLandSec);
            sb.AppendFormat(CultureInfo.InvariantCulture, "  \"collider_checks\": {0}, \"collider_hits\": {1}, \"max_height_err_m\": {2:F3},\n",
                _colliderChecks, _colliderHits, _maxHeightErrM);
            sb.Append("  \"walk_log\": [" + string.Join(", ", _walkLogs) + "]\n}\n");
            File.WriteAllText(Path.Combine(outDir, string.Format("{0}_{1}_{2}_metrics.json", site, mode, mono ? "mono" : "normal")),
                sb.ToString(), new UTF8Encoding(false));
        }

        private static void Finish(string outDir, string message, int exitCode)
        {
            EditorApplication.update -= Tick;
            if (_playerLoop.Valid) _playerLoop.Dispose();
            ResetTerrainFlags();
            SessionState.EraseString(OutKey);
            SessionState.EraseString(ModeKey);
            SessionState.EraseBool(MonoKey);
            SessionState.EraseString(SiteKey);
            SessionState.EraseInt(StepKey);
            WriteStatusAndExit(outDir, message, exitCode);
        }

        private static void WriteStatusAndExit(string outDir, string message, int exitCode)
        {
            File.WriteAllText(Path.Combine(outDir, "status.txt"), message + "\n", new UTF8Encoding(false));
            Debug.Log("[VGS-026] " + message);
            EditorApplication.Exit(exitCode);
        }
    }
}
