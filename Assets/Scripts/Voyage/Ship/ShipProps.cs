using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.Voyage
{
    /// <summary>名前付きの模型（シーンを作るエディタのメニューが ModernCity と CNT の模型を入れる）。</summary>
    [Serializable]
    public struct VoyageProp
    {
        public string Name;
        public GameObject Prefab;
    }

    /// <summary>
    /// 手持ちの模型を、置き場所の大きさに合わせて置く。模型の原点の位置に頼らず、
    /// 描画の範囲（Renderer.bounds）を測って、床に底を付け、指定の点に中心を合わせる。
    /// 模型が無い時は、同じ大きさの箱で代える（船の動線と当たり判定は変わらない）。
    /// </summary>
    public sealed class ShipProps
    {
        private readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        private readonly ShipMeshBuilder _mesh;

        public ShipProps(IEnumerable<VoyageProp> props, ShipMeshBuilder mesh)
        {
            _mesh = mesh;
            if (props == null) return;
            foreach (VoyageProp p in props)
                if (!string.IsNullOrEmpty(p.Name) && p.Prefab != null) _prefabs[p.Name] = p.Prefab;
        }

        public bool Has(string name)
        {
            return _prefabs.ContainsKey(name);
        }

        /// <summary>
        /// 模型を置く。floor は底の高さ、center は水平の中心、yaw は向き（度）。
        /// fit は収める大きさ（幅, 高さ, 奥行き）。0 の成分は合わせない。全部 0 なら元の大きさ。
        /// 縦横比は保つ（一番きつい成分に合わせる）。
        /// </summary>
        public GameObject Place(string name, Vector3 floorCenter, float yaw, Vector3 fit, bool collider = true, string fallbackMaterial = "paint_grey")
        {
            GameObject prefab;
            Transform parent = _mesh.Root;
            if (!_prefabs.TryGetValue(name, out prefab))
            {
                Vector3 size = new Vector3(fit.x > 0f ? fit.x : 0.6f, fit.y > 0f ? fit.y : 0.6f, fit.z > 0f ? fit.z : 0.6f);
                _mesh.Box(fallbackMaterial, floorCenter + Vector3.up * size.y * 0.5f, size, yaw, collider);
                return null;
            }

            var holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = floorCenter;
            holder.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            GameObject instance = UnityEngine.Object.Instantiate(prefab, holder.transform, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.name = name + " Model";

            // 収める大きさは船の座標の軸で測る（向きを回した後の幅・高さ・奥行き）
            Bounds measured;
            if (!MeasureIn(instance.transform, parent, out measured))
                return holder;
            float scale = 1f;
            if (fit != Vector3.zero)
            {
                scale = float.MaxValue;
                if (fit.x > 0f) scale = Mathf.Min(scale, fit.x / Mathf.Max(0.001f, measured.size.x));
                if (fit.y > 0f) scale = Mathf.Min(scale, fit.y / Mathf.Max(0.001f, measured.size.y));
                if (fit.z > 0f) scale = Mathf.Min(scale, fit.z / Mathf.Max(0.001f, measured.size.z));
                if (scale == float.MaxValue) scale = 1f;
            }
            instance.transform.localScale = instance.transform.localScale * scale;
            MeasureIn(instance.transform, parent, out measured);
            // 底を床に、水平の中心を指定の点に合わせる
            holder.transform.localPosition += new Vector3(floorCenter.x - measured.center.x, floorCenter.y - measured.min.y, floorCenter.z - measured.center.z);

            if (collider && holder.GetComponentInChildren<Collider>() == null)
            {
                Bounds own;
                MeasureIn(instance.transform, holder.transform, out own);
                var box = holder.AddComponent<BoxCollider>();
                box.center = own.center;
                box.size = own.size;
            }
            if (!collider)
                foreach (Collider existing in holder.GetComponentsInChildren<Collider>()) existing.enabled = false;
            return holder;
        }

        /// <summary>measured の子の描画範囲の合計を、frame の座標で出す。</summary>
        public static bool MeasureIn(Transform measured, Transform frame, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Matrix4x4 toFrame = frame.worldToLocalMatrix;
            foreach (Renderer r in measured.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Bounds mb;
                if (mf != null && mf.sharedMesh != null) mb = mf.sharedMesh.bounds;
                else if (r is SkinnedMeshRenderer skinned && skinned.sharedMesh != null) mb = skinned.sharedMesh.bounds;
                else continue;
                Matrix4x4 m = toFrame * r.transform.localToWorldMatrix;
                Vector3 e = mb.extents;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        bounds = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else bounds.Encapsulate(p);
                }
            }
            return any;
        }
    }

    /// <summary>
    /// 調べられる物（端末・寝床・ラジオ・ロボット）。当たり判定と同じ物か親に付ける。
    /// </summary>
    public sealed class ShipInteractable : MonoBehaviour
    {
        /// <summary>案内の文（「話す」「端末を使う」など）。</summary>
        public string Verb = "調べる";
        /// <summary>対象の名前（「航路端末」など）。</summary>
        public string Title;
        /// <summary>案内に出す行動の印（Resources/Voyage/UI の画像の名前）。</summary>
        public string Icon = "inspect";
        public Action Interact;
        /// <summary>false の間は調べられない（会話中のロボットなど）。</summary>
        public Func<bool> Available;
        /// <summary>この距離（m）より遠いと案内を出さない。</summary>
        public float Reach = 2.4f;
    }
}
