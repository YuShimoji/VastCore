#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Vastcore.RegionMap
{
    /// <summary>Windows Player で通常ダイブの着地、駐車車両の画と描画負荷を記録する。</summary>
    internal sealed class RegionParkedCarReview : MonoBehaviour
    {
        [Serializable]
        private sealed class Target
        {
            public double east, south;
            public float height, yaw;
        }

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private const int Width = 1600, Height = 900;
        private string _output;
        private RenderTexture _target, _fence;
        private CustomSampler _renderSampler;
        private Recorder _renderRecorder;
        private RegionHarvestView _manualGrass;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartRequestedRun()
        {
            string output = Argument("-reviewParkedCar", "");
            if (string.IsNullOrEmpty(output)) return;
            Application.runInBackground = true;
            var host = new GameObject("Parked car review");
            host.AddComponent<RegionParkedCarReview>()._output = output;
        }

        private static string Argument(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(_output);
            _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            _fence = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGB32);
            _renderSampler = CustomSampler.Create("VastCore Parked Car Camera", true);
            _renderRecorder = _renderSampler.GetRecorder();
            _renderRecorder.enabled = true;
            using var run = Measure();
            int status = 0;
            while (true)
            {
                object instruction;
                try
                {
                    if (!run.MoveNext()) break;
                    instruction = run.Current;
                }
                catch (Exception e)
                {
                    File.WriteAllText(Path.Combine(_output, "error.txt"), e.ToString());
                    Debug.LogException(e);
                    status = 1;
                    break;
                }
                yield return instruction;
            }
            _renderRecorder.enabled = false;
            _target.Release();
            _fence.Release();
            Application.Quit(status);
        }

        private IEnumerator<object> Measure()
        {
            int pc = Array.IndexOf(QualitySettings.names, "PC");
            if (pc < 0) throw new InvalidOperationException("PC quality level is missing");
            QualitySettings.SetQualityLevel(pc, true);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var map = FindFirstObjectByType<RegionExplorer>();
            if (!map) throw new InvalidOperationException("Start the region exploration scene");
            float deadline = Time.realtimeSinceStartup + 180f;
            while (!map.IsReady)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Map generation");
                yield return null;
            }
            if (map.Region.Spec.Seed != 9 || !map.Region.Spec.ModernDevelopment)
                throw new InvalidOperationException("Expected seed 9 with Modern Development");
            string point = Argument("-parkedCarLook", "59.30,68.41");
            string[] xy = point.Split(',');
            map.MoveCursor(float.Parse(xy[0], Invariant), float.Parse(xy[1], Invariant));
            if (!map.DiveToOpenWorldAtCursor()) throw new InvalidOperationException("Dive did not start");
            RegionWorldSession world = map.WorldSession;
            var source = world.WorldCamera;
            while (world.Mode != RegionWorldMode.OpenWorld3D)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Dive and landing");
                if (world.Mode == RegionWorldMode.Diving && source.isActiveAndEnabled)
                    RenderAndWait(source, out _);
                yield return null;
            }

            RegionChunkStreamer streamer = world.Streamer;
            source.enabled = false;
            bool legacy = streamer.UsesLegacyBoards;
            _manualGrass = legacy ? null : streamer.Harvest;
            double landed = Time.realtimeSinceStartupAsDouble;
            double grass = -1;
            var landing = new List<(double at, double frame, double render, double gpu)>(1500);
            while (Time.realtimeSinceStartupAsDouble - landed < 6)
            {
                double at = Time.realtimeSinceStartupAsDouble - landed;
                bool boardsReady = legacy && grass < 0 && streamer.BoardsReady;
                double render = RenderAndWait(source, out bool submittedGrass);
                if (grass < 0)
                    grass = GrassTime(legacy, boardsReady, at, submittedGrass, Time.realtimeSinceStartupAsDouble - landed);
                yield return null;
                landing.Add((at, Time.unscaledDeltaTime * 1000d, render, _renderRecorder.gpuElapsedNanoseconds * 1e-6));
            }
            WriteTimings("landing.csv", landing);
            while (streamer.PendingBuildCount > 0)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Town streaming");
                yield return null;
            }

            var cars = FindObjectsByType<LODGroup>(FindObjectsSortMode.None)
                .Where(group => group.name == "parked_hatchback").ToArray();
            var coords = streamer.Coordinates;
            string sourceTarget = Argument("-parkedCarTarget", "");
            Target target;
            if (!string.IsNullOrEmpty(sourceTarget)) target = JsonUtility.FromJson<Target>(File.ReadAllText(sourceTarget));
            else
            {
                int pick = int.Parse(Argument("-parkedCarPick", "0"), Invariant);
                if (pick < 0 || pick >= cars.Length) throw new InvalidOperationException($"Car {pick} of {cars.Length}");
                Vector3 eye = source.transform.position;
                var chosen = cars.OrderBy(car => (car.transform.position - eye).sqrMagnitude).ElementAt(pick).transform;
                Vector3 p = chosen.position;
                coords.LocalToWorld(p.x, p.y, p.z, out double east, out float height, out double south);
                target = new Target { east = east, south = south, height = height, yaw = chosen.eulerAngles.y };
            }
            coords.WorldToLocal(target.east, target.height, target.south, out float x, out float y, out float z);
            var center = new Vector3(x, y, z);
            File.WriteAllText(Path.Combine(_output, "target.json"), JsonUtility.ToJson(target, true));

            LODGroup selected = cars.FirstOrDefault(group => (group.transform.position - center).sqrMagnitude < 0.05f);
            Physics.SyncTransforms();
            var colliders = selected ? selected.GetComponents<BoxCollider>() : Array.Empty<BoxCollider>();
            int hits = colliders.Count(c => c.Raycast(new Ray(center + Vector3.up * 3f, Vector3.down), out _, 4f));
            // Preserve the existing output precision unless it would turn a real sample into zero.
            string grassText = grass.ToString(grass > 0 && grass < 0.0005 ? "0.000######" : "F3", Invariant);
            File.WriteAllLines(Path.Combine(_output, "conditions.txt"), new[]
            {
                $"seed 9, modern, map {point}, {Width}x{Height} offscreen render, PC, vSync {QualitySettings.vSyncCount}",
                $"Unity {Application.unityVersion}, {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}, {SystemInfo.processorType}",
                $"{GraphicsSettings.currentRenderPipeline.name}, lodBias {QualitySettings.lodBias}, RenderRequest + GPU readback fence",
                FormattableString.Invariant($"parked cars {cars.Length}, collider downward ray hits {hits}/{colliders.Length}, grass {grassText} s")
            });
            Capture(source, "landing");

            var camera = new GameObject("Parked car review camera").AddComponent<Camera>();
            camera.CopyFrom(source);
            var cameraData = camera.GetUniversalAdditionalCameraData();
            var sourceData = source.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = sourceData.renderPostProcessing;
            cameraData.antialiasing = sourceData.antialiasing;
            cameraData.renderShadows = sourceData.renderShadows;

            var orbit = new List<(double at, double frame, double render, double gpu)>(1500);
            double start = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - start < 6)
            {
                double at = Time.realtimeSinceStartupAsDouble - start;
                Place(camera, center, target.yaw + (float)(at * 60), 14f, 2f);
                double render = RenderAndWait(camera, out _);
                yield return null;
                orbit.Add((at, Time.unscaledDeltaTime * 1000d, render, _renderRecorder.gpuElapsedNanoseconds * 1e-6));
            }
            WriteTimings("orbit.csv", orbit);

            foreach (var view in new[] { ("front", 35f, 6.7f, 1.8f), ("rear", 145f, 7f, 1.8f),
                         ("street", 55f, 18f, 3.0f), ("lot", 33f, 48f, 25f) })
            {
                Place(camera, center, target.yaw + view.Item2, view.Item3, view.Item4);
                Capture(camera, view.Item1);
                yield return null;
            }
        }

        // Boards are checked before rendering. Instanced grass belongs to the frame that just cleared the GPU fence.
        private static double GrassTime(bool legacy, bool boardsReady, double at, bool submittedGrass, double completed)
        {
            if (legacy) return boardsReady && at > 0 ? at : -1;
            return submittedGrass && completed > 0 ? completed : -1;
        }

        private bool SubmitCamera(Camera camera)
        {
            bool submittedGrass = _manualGrass && _manualGrass.SubmitForReview(camera);
            RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = _target });
            return submittedGrass;
        }

        private double RenderAndWait(Camera camera, out bool submittedGrass)
        {
            long start = Stopwatch.GetTimestamp();
            _renderSampler.Begin();
            submittedGrass = SubmitCamera(camera);
            _renderSampler.End();
            Graphics.Blit(_target, _fence);
            var readback = AsyncGPUReadback.Request(_fence);
            readback.WaitForCompletion();
            if (readback.hasError) throw new InvalidOperationException("Camera GPU readback failed");
            return (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        }

        private void Capture(Camera camera, string file)
        {
            SubmitCamera(camera);
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            RenderTexture.active = previous;
            File.WriteAllBytes(Path.Combine(_output, file + ".png"), image.EncodeToPNG());
            Destroy(image);
        }

        private void WriteTimings(string file, List<(double at, double frame, double render, double gpu)> timings)
        {
            using var writer = new StreamWriter(Path.Combine(_output, file));
            writer.WriteLine("seconds,frame_ms,render_fence_ms,gpu_ms");
            foreach (var (at, frame, render, gpu) in timings)
                writer.WriteLine(FormattableString.Invariant($"{at:F6},{frame:F3},{render:F3},{gpu:F3}"));
        }

        private static void Place(Camera camera, Vector3 center, float azimuth, float distance, float eyeHeight)
        {
            float angle = azimuth * Mathf.Deg2Rad;
            Vector3 eye = center + new Vector3(Mathf.Sin(angle) * distance, eyeHeight, Mathf.Cos(angle) * distance);
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(center + Vector3.up * 0.75f - eye));
        }
    }
}
#endif
