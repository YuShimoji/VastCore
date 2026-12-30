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

        // レシピから作った車（Assets/Art/Vehicles）。20台あたりの台数で混ぜ、残りはハッチバック
        private static readonly (string Id, int Share, bool Repaint)[] KitModels =
            { ("town_wagon", 5, true), ("town_pickup", 4, true), ("survey_truck", 1, false) };
        private static readonly Color[] KitPaints =
        {
            new Color(0.80f, 0.80f, 0.78f), new Color(0.52f, 0.54f, 0.55f), new Color(0.19f, 0.26f, 0.21f),
            new Color(0.13f, 0.18f, 0.27f), new Color(0.46f, 0.13f, 0.10f), new Color(0.63f, 0.56f, 0.43f),
        };
        private static readonly GameObject[] s_kitPrefabs = new GameObject[KitModels.Length];
        private static readonly Material[,] s_kitPaints = new Material[KitModels.Length, KitPaints.Length];

        internal readonly struct Placement
        {
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly int Paint;
            /// <summary>0 はハッチバック、1 からは KitModels の並び。</summary>
            public readonly int Model;

            public Placement(Vector3 position, Quaternion rotation, int paint, int model)
            {
                Position = position;
                Rotation = rotation;
                Paint = paint;
                Model = model;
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
            LoadKit();
        }

        private static void LoadKit()
        {
            bool primitive = Array.IndexOf(Environment.GetCommandLineArgs(), RegionVehicleRig.PrimitiveArgument) >= 0;
            for (int model = 0; model < KitModels.Length; model++)
            {
                for (int i = 0; i < KitPaints.Length; i++)
                {
                    if (s_kitPaints[model, i]) Object.Destroy(s_kitPaints[model, i]);
                    s_kitPaints[model, i] = null;
                }
                GameObject prefab = primitive ? null : Resources.Load<GameObject>("RegionMap3D/Vehicles/" + KitModels[model].Id);
                s_kitPrefabs[model] = prefab;
                if (!prefab || !KitModels[model].Repaint) continue;
                Material original = prefab.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                for (int i = 0; i < KitPaints.Length; i++)
                {
                    var paint = new Material(original) { hideFlags = HideFlags.DontSave };
                    paint.SetColor("_Paint", KitPaints[i]);
                    s_kitPaints[model, i] = paint;
                }
            }
        }

        /// <summary>車の番号から車種を選ぶ。同じ場所には、いつも同じ車が停まる。</summary>
        private static int ModelFor(uint key)
        {
            int pick = (int)((key * 2654435761u >> 12) % 20u);
            for (int model = 0; model < KitModels.Length; model++)
            {
                pick -= KitModels[model].Share;
                if (pick < 0) return s_kitPrefabs[model] is null ? 0 : model + 1;
            }
            return 0;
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
                int model = ModelFor(car.Key);
                uint tone = car.Key ^ (car.Key >> 16);
                int paint = (int)(model == 0 ? tone & 3u : tone % (uint)KitPaints.Length);
                placements.Add(new Placement(position, rotation, paint, model));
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
            // 車はカメラの近くから少しずつ生成するので、当たり判定がまだ無い車も呼び出し地点から避けられるように、占める範囲を残す（いちばん長い車種に合わせる）
            var footprints = holder.AddComponent<RegionObstacleFootprints>();
            foreach (Placement p in placements)
                footprints.Add(p.Position, p.Rotation, 2.1f, 5.4f);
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
                    GameObject prefab = placement.Model == 0 ? s_prefab : s_kitPrefabs[placement.Model - 1];
                    GameObject car = Object.Instantiate(prefab, transform, false);
                    car.name = prefab.name;
                    car.transform.SetLocalPositionAndRotation(placement.Position, placement.Rotation);
                    Material paint = placement.Model > 0 ? s_kitPaints[placement.Model - 1, placement.Paint]
                        : placement.Paint > 0 ? s_paints[placement.Paint] : null;
                    if (!paint) continue;
                    foreach (LOD lod in car.GetComponent<LODGroup>().GetLODs())
                        lod.renderers[0].sharedMaterial = paint;
                }
                if (Pending.Count == 0) Destroy(this);
            }
        }
    }
}
