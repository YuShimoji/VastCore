using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 段9-2 の基準部品の写実の街路樹を近景の街の木として立てる。2種を混ぜる：樹冠の疎なジャカランダ
    /// （Poly Haven CC0 の jacaranda_tree を Blender で LOD0〜2 にしたもの、Assets/Art/StreetTrees/Jacaranda/）と、
    /// 樹冠の密なプラタナス（ambientCG CC0 の LeafSet010 の葉で Blender で育てたもの、Assets/Art/StreetTrees/Plane/）。
    /// プレハブは Editor の RegionStreetTreeAssets が Resources へ作る。無ければ呼び出し側（RegionTownTrees）が
    /// 共通部品の樹冠を使う。
    /// </summary>
    public static class RegionStreetTrees
    {
        public const string ResourcePath = "RegionMap3D/StreetTrees/StreetTreeJacaranda";
        public const string PlaneResourcePath = "RegionMap3D/StreetTrees/StreetTreePlane";

        /// <summary>
        /// プラタナスの割合。想定図（方向2）の街の木は丸く密な樹冠が多く、ジャカランダだけでは樹冠の面積が
        /// 想定図の約半分だった（2026-11-30、3地点の比較）。
        /// </summary>
        private const float PlaneShare = 0.65f;

        /// <summary>プレハブの木の高さと樹冠の横の半径（m、Blender で 11 m に揃えた値）。</summary>
        private static readonly float[] ModelHeight = { 11f, 11f };
        private static readonly float[] ModelCrownRadius = { 6.9f, 5.3f };

        private static GameObject s_prefab, s_plane;
        private static bool s_loaded;

        public readonly struct Placement
        {
            public readonly Vector3 Root;
            public readonly float Height, Radius, Yaw;

            public Placement(Vector3 root, float height, float radius, float yaw)
            {
                Root = root;
                Height = height;
                Radius = radius;
                Yaw = yaw;
            }
        }

        /// <summary>メインスレッドで呼ぶ（Resources を読む）。</summary>
        public static GameObject Prefab
        {
            get
            {
                if (!s_loaded)
                {
                    s_loaded = true;
                    s_prefab = Resources.Load<GameObject>(ResourcePath);
                    s_plane = Resources.Load<GameObject>(PlaneResourcePath);
                }
                return s_prefab;
            }
        }

        /// <summary>
        /// 1 フレームに木を立てる時間の上限（ms、全タイルで共有）。近景 3×3 の街の木は約 3,000 本あり、
        /// 一度に立てると着地後に 79 ms のフレームが出た（2026-11-29、seed 9 の街）。
        /// </summary>
        private const float FrameBudgetMs = 1.2f;
        private static readonly Stopwatch s_watch = new Stopwatch();
        private static int s_budgetFrame = -1;

        /// <summary>
        /// 置き場所ごとにプレハブを立てる予約をする。近い木から、フレームあたりの時間の上限の内で立てる。
        /// 高さは地図の木の高さ、横は地図の樹冠の半径に寄せる（縦の 0.55〜1 倍）。
        /// 戻り値は 0（三角形は LODGroup が距離で選ぶため、近景の合計に足さない）。
        /// </summary>
        internal static int Attach(Transform parent, List<Placement> placements)
        {
            if (Prefab == null || placements == null || placements.Count == 0) return 0;
            var holder = new GameObject("Street trees");
            holder.transform.SetParent(parent, false);
            holder.AddComponent<Spawner>().Pending = new List<Placement>(placements);
            return 0;
        }

        /// <summary>このフレームの時間の上限の内か（街路樹と家で共有）。</summary>
        internal static bool WithinBudget()
        {
            if (s_budgetFrame != Time.frameCount)
            {
                s_budgetFrame = Time.frameCount;
                s_watch.Restart();
            }
            return s_watch.Elapsed.TotalMilliseconds < FrameBudgetMs;
        }

        private static void Spawn(Transform parent, Placement p)
        {
            // 置き場所から決まる値で種を選ぶ（同じ街は何度読み込んでも同じ並び）
            uint h = unchecked((uint)Mathf.RoundToInt(p.Root.x * 7f) * 73856093u ^ (uint)Mathf.RoundToInt(p.Root.z * 7f) * 19349663u);
            h = unchecked((h ^ (h >> 13)) * 0x5bd1e995u);
            h ^= h >> 15;
            int kind = s_plane != null && (h % 1000u) < PlaneShare * 1000f ? 1 : 0;
            float vertical = p.Height / ModelHeight[kind];
            float horizontal = Mathf.Clamp(p.Radius * 1.25f / ModelCrownRadius[kind], vertical * 0.55f, vertical);
            GameObject tree = Object.Instantiate(kind == 1 ? s_plane : Prefab, parent, false);
            tree.hideFlags = HideFlags.DontSave;
            tree.transform.localPosition = p.Root;
            tree.transform.localRotation = Quaternion.Euler(0f, p.Yaw, 0f);
            tree.transform.localScale = new Vector3(horizontal, vertical, horizontal);
        }

        private sealed class Spawner : MonoBehaviour
        {
            public List<Placement> Pending;
            private bool _sorted;

            private void Update()
            {
                if (Pending == null || Pending.Count == 0)
                {
                    Destroy(this);
                    return;
                }
                if (!_sorted)
                {
                    // 遠い木を先頭に並べ、末尾（近い木）から取り出す
                    Camera cam = Camera.main;
                    Vector3 eye = cam != null ? transform.InverseTransformPoint(cam.transform.position) : Vector3.zero;
                    Pending.Sort((a, b) => (b.Root - eye).sqrMagnitude.CompareTo((a.Root - eye).sqrMagnitude));
                    _sorted = true;
                }
                while (Pending.Count > 0 && WithinBudget())
                {
                    int last = Pending.Count - 1;
                    Spawn(transform, Pending[last]);
                    Pending.RemoveAt(last);
                }
            }
        }
    }
}
