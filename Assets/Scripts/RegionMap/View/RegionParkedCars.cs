using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap
{
    /// <summary>近景チャンクで、地図と同じ車室・車寄せに実寸の駐車車両を立てる。</summary>
    internal static class RegionParkedCars
    {
        private const string PrefabResource = "RegionMap3D/ParkedCars/parked_hatchback";
        private const float SpawnRange = 88f;
        private static readonly Material[] s_paints = new Material[4];
        private static GameObject s_prefab;

        internal readonly struct Placement
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly int Paint;

            public Placement(Vector3 position, Quaternion rotation, int paint)
            {
                Position = position;
                Rotation = rotation;
                Paint = paint;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
        {
            for (int i = 1; i < s_paints.Length; i++)
            {
                if (s_paints[i]) Object.Destroy(s_paints[i]);
                s_paints[i] = null;
            }
            // 同じ Player の比較用。旧表示は近景でも地面の地図に車を描く。
            bool painted = Array.IndexOf(Environment.GetCommandLineArgs(), "-paintedParkedCars") >= 0;
            s_prefab = painted ? null : Resources.Load<GameObject>(PrefabResource);
            RegionTownSolids.DrawParkedCarModels = s_prefab;
            if (!s_prefab) return;

            s_paints[0] = s_prefab.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            for (int i = 1; i < s_paints.Length; i++)
            {
                var paint = new Material(s_paints[0]) { hideFlags = HideFlags.DontSave };
                paint.SetTextureOffset("_BaseMap", new Vector2(0f, i / (float)s_paints.Length));
                s_paints[i] = paint;
            }
        }

        internal static List<Placement> Build(RegionTownParkedCar[] cars, RegionChunkData chunk)
        {
            if (cars == null || cars.Length == 0) return null;
            var placements = new List<Placement>(cars.Length);
            foreach (RegionTownParkedCar car in cars)
            {
                // 車輪中心の4点から路面の傾きを求める。原点は車体中央の接地面。
                const float frontAxle = 1.22f, rearAxle = -1.38f, halfTrack = 0.77f;
                float Ground(float forward, float right) => chunk.HeightAt(
                    car.X + car.Cos * forward - car.Sin * right, car.Y + car.Sin * forward + car.Cos * right);
                float fl = Ground(frontAxle, -halfTrack), fr = Ground(frontAxle, halfTrack);
                float rl = Ground(rearAxle, -halfTrack), rr = Ground(rearAxle, halfTrack);
                float pitch = (fl + fr - rl - rr) / (2f * (frontAxle - rearAxle));
                float roll = (fr + rr - fl - rl) / (4f * halfTrack);
                float ground = (fl + fr + rl + rr) * 0.25f - pitch * ((frontAxle + rearAxle) * 0.5f);
                var forwardAxis = new Vector3(car.Cos, pitch, -car.Sin);
                var rightAxis = new Vector3(-car.Sin, roll, -car.Cos);
                var position = new Vector3((float)(car.X - chunk.MinEastM), ground, -(float)(car.Y - chunk.MinSouthM));
                var rotation = Quaternion.LookRotation(forwardAxis, Vector3.Cross(forwardAxis, rightAxis));
                int paint = (int)((car.Key ^ (car.Key >> 16)) & 3u);
                placements.Add(new Placement(position, rotation, paint));
            }
            return placements;
        }

        internal static void Attach(Transform parent, List<Placement> placements)
        {
            if (!s_prefab || placements == null || placements.Count == 0) return;
            Camera camera = parent.GetComponentInParent<RegionChunkStreamer>()?.GroundCamera;
            if (!camera) return;
            var holder = new GameObject("Parked Cars");
            holder.transform.SetParent(parent, false);
            var spawner = holder.AddComponent<Spawner>();
            spawner.Pending = placements;
            spawner.Focus = camera.transform;
        }

        private sealed class Spawner : MonoBehaviour
        {
            public List<Placement> Pending;
            public Transform Focus;
            private Vector2 _lastFocus;
            private bool _sorted;

            private static float DistanceSquared(Vector3 position, Vector2 focus)
            {
                return (new Vector2(position.x, position.z) - focus).sqrMagnitude;
            }

            private void Update()
            {
                Vector3 eye = transform.InverseTransformPoint(Focus.position);
                var focus = new Vector2(eye.x, eye.z);
                if (!_sorted || (focus - _lastFocus).sqrMagnitude > 36f)
                {
                    Pending.Sort((a, b) => DistanceSquared(b.Position, focus).CompareTo(DistanceSquared(a.Position, focus)));
                    _sorted = true;
                    _lastFocus = focus;
                }
                while (Pending.Count > 0 && RegionStreetTrees.WithinBudget())
                {
                    int last = Pending.Count - 1;
                    Placement placement = Pending[last];
                    if (DistanceSquared(placement.Position, focus) > SpawnRange * SpawnRange) break;
                    Pending.RemoveAt(last);
                    GameObject car = Object.Instantiate(s_prefab, transform, false);
                    car.name = s_prefab.name;
                    car.transform.SetLocalPositionAndRotation(placement.Position, placement.Rotation);
                    if (placement.Paint == 0) continue;
                    foreach (LOD lod in car.GetComponent<LODGroup>().GetLODs())
                        lod.renderers[0].sharedMaterial = s_paints[placement.Paint];
                }
                if (Pending.Count == 0) Destroy(this);
            }
        }
    }
}
