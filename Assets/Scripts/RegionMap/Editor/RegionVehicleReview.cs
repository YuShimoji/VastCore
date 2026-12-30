using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 地図の地点へダイブして乗車し、今のモデルと前の基本図形を、同じ場所・同じ光・同じ視点で撮り比べる。
    /// Unity.exe -projectPath . -executeMethod Vastcore.RegionMap.Editor.RegionVehicleReview.RunFromCommandLine
    ///           -regionOut (出力先) -vehicleLook (地図の x,y) [-regionSeed 9] [-regionModern true]
    /// -vehicleDrive true を付けると、走りながら曲がる所と、ブレーキをかけた所の2枚だけを撮る。
    /// </summary>
    [InitializeOnLoad]
    internal static class RegionVehicleReview
    {
        private const string OutputKey = "RegionVehicleReview.Output", PointKey = "RegionVehicleReview.Point", DriveKey = "RegionVehicleReview.Drive";
        private static readonly (string Name, Vector3 Eye, Vector3 Aim, float Fov)[] Views =
        {
            ("follow", Vector3.zero, Vector3.zero, 0f),
            ("rear", new Vector3(-2.7f, 2.1f, -4.6f), new Vector3(0f, 0.55f, -0.1f), 40f),
            ("front", new Vector3(2.9f, 1.2f, 4.4f), new Vector3(0f, 0.5f, 0f), 40f),
            ("side", new Vector3(6.2f, 1.0f, 0.2f), new Vector3(0f, 0.55f, 0f), 36f),
        };

        private static double _started, _readyAt;
        private static int _step, _wait;
        private static RegionBuggyController _primitive;
        private static readonly List<GameObject> Extras = new List<GameObject>();
        private static readonly List<string> Notes = new List<string>();
        private static readonly List<Transform> Parked = new List<Transform>();
        private static int _parkedAll;
        private static float _driveFrom, _wheelTop = float.NegativeInfinity;
        private static readonly SortedSet<string> Hits = new SortedSet<string>();
        private static readonly HashSet<string> _shots = new HashSet<string>();

        static RegionVehicleReview()
        {
            if (SessionState.GetString(OutputKey, "").Length > 0) EditorApplication.update += Tick;
        }

        public static void RunFromCommandLine()
        {
            string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/vehicles"));
            Directory.CreateDirectory(output);
            try
            {
                if (RegionMapMenu.Argument("-vehicleRebuild", "false") == "true") RegionVehicleAssets.Rebuild();
                RegionVehicleAssets.CheckImports();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(output, "FAIL: " + error.Message, 1);
                return;
            }
            RegionMapMenu.EnsureExplorerScene();
            EditorSceneManager.OpenScene(RegionMapMenu.ExplorerScenePath);
            RegionExplorerSmoke.ApplyRegionArguments();
            RegionTerrainViewMenu.UseBuildQuality();
            SessionState.SetString(OutputKey, output);
            SessionState.SetString(PointKey, RegionMapMenu.Argument("-vehicleLook", "59.30,68.41"));
            SessionState.SetBool(DriveKey, RegionMapMenu.Argument("-vehicleDrive", "false") == "true");
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            PlayModeWindow.SetCustomRenderingResolution(1600, 900, "Vehicles 1600x900");
            EditorApplication.update += Tick;
            EditorApplication.isPlaying = true;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            double now = EditorApplication.timeSinceStartup;
            if (_started <= 0.0) _started = now;
            string output = SessionState.GetString(OutputKey, "");
            try
            {
                if (now - _started > 420.0) throw new TimeoutException("手順 " + _step + " で時間切れ");
                var explorer = Object.FindFirstObjectByType<RegionExplorer>();
                if (explorer == null || !explorer.IsReady) return;
                if (_step == 3 && SessionState.GetBool(DriveKey, false))
                {
                    if (Drive(explorer.WorldSession.Locomotion.Buggy, output)) Finish(output, "PASS\n" + string.Join("\n", Notes), 0);
                    return;
                }
                if (_wait > 0) { _wait--; return; }
                if (Step(explorer, output)) _step++;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(output, "FAIL: " + error.Message, 1);
            }
        }

        private static bool Step(RegionExplorer explorer, string output)
        {
            RegionWorldSession world = explorer.WorldSession;
            if (_step == 0)
            {
                string[] point = SessionState.GetString(PointKey, "").Split(',');
                var culture = System.Globalization.CultureInfo.InvariantCulture;
                explorer.MoveCursor(float.Parse(point[0], culture), float.Parse(point[1], culture));
                if (!explorer.DiveToOpenWorldAtCursor()) throw new InvalidOperationException("ダイブを開始できない");
                return true;
            }
            if (_step == 1)
            {
                if (world.Mode != RegionWorldMode.OpenWorld3D || world.Streamer.PendingBuildCount != 0) return false;
                _wait = 120;
                return true;
            }
            RegionBuggyController buggy = world.Locomotion.Buggy;
            if (_step == 2)
            {
                if (!world.Locomotion.ToggleMountVehicle()) throw new InvalidOperationException("乗車できない");
                if (!SessionState.GetBool(DriveKey, false) && !buggy.GetComponentInChildren<RegionVehicleRig>()) throw new InvalidOperationException("新しいモデルが使われていない");
                MoveToOpenGround(world, buggy);
                _wait = 150;
                return true;
            }
            int shot = _step - 3;
            int count = Views.Length;
            if (shot < 2 * count * 2)
            {
                bool primitive = shot >= count * 2;
                if (shot == count * 2 && _primitive == null)
                {
                    // 同じ場所へ前の見た目の車を置き、新しい方は隠す
                    RegionVehicleRig.ForcePrimitives = true;
                    _primitive = new GameObject("Primitive Buggy").AddComponent<RegionBuggyController>();
                    _primitive.Initialize(world.Streamer);
                    RegionVehicleRig.ForcePrimitives = false;
                    _primitive.Teleport(buggy.Root.position - Vector3.up * 0.5f, buggy.Root.eulerAngles.y);
                    _primitive.SetActive(true);
                    foreach (Renderer part in buggy.GetComponentsInChildren<Renderer>(true)) part.enabled = false;
                    foreach (Collider part in buggy.GetComponentsInChildren<Collider>()) part.enabled = false;
                    buggy.GetComponent<Rigidbody>().isKinematic = true;
                    _wait = 150;
                    return false;
                }
                (string name, Vector3 eye, Vector3 aim, float fov) = Views[shot / 2 % count];
                string file = Path.Combine(output, (primitive ? "before-" : "after-") + name + ".png");
                Transform root = primitive ? _primitive.Root : buggy.Root;
                if (shot % 2 == 0)
                {
                    Aim(root, eye, aim, fov, primitive ? _primitive : buggy);
                    _wait = 20;
                    return true;
                }
                if (!File.Exists(file))
                {
                    if (name == "follow") Notes.Add($"{(primitive ? "before" : "after")}: batches {UnityStats.batches}, setPass {UnityStats.setPassCalls}, triangles {UnityStats.triangles}, parts of the car {VisibleParts(root)}");
                    ScreenCapture.CaptureScreenshot(file);
                    _wait = 5;
                    return false;
                }
                return true;
            }
            string extra = Path.Combine(output, "extras.png");
            if (Extras.Count == 0)
            {
                Transform root = _primitive.Root;
                foreach (Renderer part in _primitive.GetComponentsInChildren<Renderer>(true)) part.enabled = false;
                Extras.Add(Place("hauler_buggy", root.TransformPoint(new Vector3(-1.5f, 0f, 0f)), root.rotation * Quaternion.Euler(0f, 24f, 0f)));
                Extras.Add(Place("survey_drone", root.TransformPoint(new Vector3(1.9f, 1.35f, -0.6f)), root.rotation * Quaternion.Euler(0f, -30f, 0f)));
                Aim(root, new Vector3(1.0f, 2.3f, -6.4f), new Vector3(0.2f, 0.75f, -0.2f), 44f, _primitive);
                _wait = 30;
                return false;
            }
            if (!File.Exists(extra))
            {
                ScreenCapture.CaptureScreenshot(extra);
                _wait = 5;
                return false;
            }
            // 町の駐車車両: レシピの車を、まわりに車が多い所から順に2台撮る
            int town = shot - 2 * count * 2;
            if (town == 0)
            {
                CollectParked();
                Notes.Add($"parked: {Parked.Count} of {_parkedAll} cars come from the recipes");
            }
            if (town / 2 < Mathf.Min(2, Parked.Count))
            {
                Transform car = Parked[town / 2];
                if (town % 2 == 0)
                {
                    foreach (GameObject holder in Extras) holder.SetActive(false);
                    float side = town == 0 ? 1f : -1f;
                    Frame(car.TransformPoint(new Vector3(3.9f * side, 1.9f, 5.6f)), car.TransformPoint(new Vector3(0f, 0.8f, 0f)), 46f);
                    _wait = 40;
                    return true;
                }
                string file = Path.Combine(output, "town-" + (town / 2 + 1) + ".png");
                if (File.Exists(file)) return true;
                Notes.Add($"town-{town / 2 + 1}: {car.name}, batches {UnityStats.batches}, setPass {UnityStats.setPassCalls}, triangles {UnityStats.triangles}");
                ScreenCapture.CaptureScreenshot(file);
                _wait = 5;
                return false;
            }
            Finish(output, "PASS\n" + string.Join("\n", Notes), 0);
            return true;
        }

        /// <summary>入力を止めて操作の値を直接入れ、斜め前から追いながら撮る。</summary>
        private static bool Drive(RegionBuggyController buggy, string output)
        {
            if (_wait-- > 0) return false;
            if (_driveFrom <= 0f) _driveFrom = Time.time;
            float t = Time.time - _driveFrom;
            bool braking = t > 2.6f;
            RegionHost.InputBlocked = true;
            void Set(string field, object value) => typeof(RegionBuggyController)
                .GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(buggy, value);
            Set("_throttleInput", braking ? 0f : 0.22f);
            Set("_steerInput", t > 0.8f ? 0.8f : 0f);
            Set("_brakeInput", braking);
            WatchWheels(buggy);
            Quaternion yaw = Quaternion.Euler(0f, buggy.Root.eulerAngles.y, 0f);
            Vector3 eye = braking ? new Vector3(-2.9f, 1.5f, -4.8f) : new Vector3(3.1f, 1.1f, 4.6f);
            Frame(buggy.Root.position + yaw * eye, buggy.Root.position + Vector3.up * 0.4f, 42f);
            string file = Path.Combine(output, t > 2.9f ? "brake.png" : "drive.png");
            if ((t > 2.0f && !braking || t > 2.9f) && !_shots.Contains(file))
            {
                _shots.Add(file);
                Notes.Add($"{Path.GetFileNameWithoutExtension(file)}: {buggy.Velocity.magnitude:F1} m/s, braking {buggy.IsBraking}, highest wheel centre {_wheelTop:F2} m, wheel rays hit {string.Join(" / ", Hits)}");
                ScreenCapture.CaptureScreenshot(file);
            }
            return t > 4f && File.Exists(Path.Combine(output, "brake.png")) && File.Exists(Path.Combine(output, "drive.png"));
        }

        /// <summary>車輪の中心が車体座標でどこまで上がったかと、車輪の光線が当たった相手。</summary>
        private static void WatchWheels(RegionBuggyController buggy)
        {
            foreach (Transform node in buggy.GetComponentsInChildren<Transform>())
            {
                if (!node.name.StartsWith("WheelSpin ")) continue;
                float height = buggy.Root.InverseTransformPoint(node.position).y;
                _wheelTop = Mathf.Max(_wheelTop, height);
                Transform anchor = node.parent.parent;
                if (Physics.Raycast(anchor.position, -buggy.Root.up, out RaycastHit hit, 1.2f)) Hits.Add(hit.collider.name + (hit.distance < 0.3f ? " (close)" : ""));
            }
        }

        /// <summary>前後左右から撮れるよう、車と撮影位置のまわりに建物・木・段差が無い一番近い所へ移す。</summary>
        private static void MoveToOpenGround(RegionWorldSession world, RegionBuggyController buggy)
        {
            Vector3 start = buggy.Root.position;
            float Ground(Vector3 p)
            {
                world.Streamer.Coordinates.LocalToWorld(p.x, p.y, p.z, out double east, out _, out double south);
                float height = world.Streamer.SampleGroundHeight(east, south);
                world.Streamer.Coordinates.WorldToLocal(east, height, south, out _, out float y, out _);
                return y;
            }
            for (float radius = 0f; radius <= 120f; radius += 4f)
            for (int i = 0; i < (radius > 0f ? 24 : 1); i++)
            {
                Vector3 spot = start + Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward * radius;
                spot.y = Ground(spot);
                float slope = 0f;
                for (int k = 0; k < 4; k++) slope = Mathf.Max(slope, Mathf.Abs(Ground(spot + Quaternion.Euler(0f, k * 90f, 0f) * Vector3.forward * 5f) - spot.y));
                if (slope > 0.6f) continue;
                bool blocked = false;
                foreach (Collider hit in Physics.OverlapBox(spot + Vector3.up * 3.5f, new Vector3(7f, 2.4f, 7f)))
                    blocked |= !hit.transform.IsChildOf(buggy.transform);
                if (blocked) continue;
                Notes.Add($"moved {radius:F0} m to open ground, slope {slope:F2} m");
                buggy.Teleport(spot, buggy.Root.eulerAngles.y);
                return;
            }
            Notes.Add("no open ground within 120 m");
        }

        /// <summary>1段（LOD0）で描く部品の数。</summary>
        private static int VisibleParts(Transform car)
        {
            int count = 0;
            foreach (MeshRenderer part in car.GetComponentsInChildren<MeshRenderer>())
                if (part.enabled && (!part.name.StartsWith("LOD") || part.name == "LOD0")) count++;
            return count;
        }

        private static void CollectParked()
        {
            var all = new List<Transform>();
            foreach (LODGroup group in Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None))
                if (group.transform.parent && group.transform.parent.name == "Parked Cars") all.Add(group.transform);
            _parkedAll = all.Count;
            int Neighbours(Transform car) => all.FindAll(other => (other.position - car.position).sqrMagnitude < 144f).Count;
            Parked.AddRange(all.FindAll(car => car.name != "parked_hatchback"));
            Parked.Sort((a, b) => Neighbours(b).CompareTo(Neighbours(a)));
            // 2枚目は1枚目と違う車種
            int other = Parked.FindIndex(car => car.name != Parked[0].name);
            if (other > 1) (Parked[1], Parked[other]) = (Parked[other], Parked[1]);
        }

        private static GameObject Place(string id, Vector3 position, Quaternion rotation)
        {
            var holder = new GameObject(id + " holder");
            holder.transform.SetPositionAndRotation(position, rotation);
            if (!RegionVehicleRig.Create(id, holder.transform)) throw new InvalidOperationException(id + " の prefab が無い");
            return holder;
        }

        private static void Aim(Transform root, Vector3 eye, Vector3 aim, float fov, ILocomotionAgent agent)
        {
            var follow = Object.FindFirstObjectByType<RegionOpenWorldCamera>();
            follow.enabled = fov <= 0f;
            if (follow.enabled)
            {
                follow.SetTarget(agent, root.eulerAngles.y - 35f, 14f);
                return;
            }
            Quaternion yaw = Quaternion.Euler(0f, root.eulerAngles.y, 0f);
            Frame(root.position + yaw * eye, root.position + yaw * aim, fov);
        }

        private static void Frame(Vector3 from, Vector3 to, float fov)
        {
            var follow = Object.FindFirstObjectByType<RegionOpenWorldCamera>();
            follow.enabled = false;
            follow.transform.SetPositionAndRotation(from, Quaternion.LookRotation(to - from));
            follow.GetComponent<Camera>().fieldOfView = fov;
        }

        private static void Finish(string output, string result, int exitCode)
        {
            EditorApplication.update -= Tick;
            SessionState.EraseString(OutputKey);
            SessionState.EraseString(PointKey);
            SessionState.EraseBool(DriveKey);
            File.WriteAllText(Path.Combine(output, "result.txt"), result);
            Debug.Log("[Vehicles] " + result);
            EditorApplication.Exit(exitCode);
        }
    }
}
