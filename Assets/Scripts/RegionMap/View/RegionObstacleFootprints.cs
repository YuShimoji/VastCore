using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 建物と駐車車両が地面で占める矩形。生成を待たず、当たり判定の有無にもよらず、車の呼び出し地点から避ける。
    /// 座標は持ち主の Transform の中（チャンクの移動と原点の付け替えに付いていく）。
    /// </summary>
    internal sealed class RegionObstacleFootprints : MonoBehaviour
    {
        private struct Footprint
        {
            public Vector3 Center, Right;
            public float HalfWidth, HalfLength;
        }

        private readonly List<Footprint> _items = new List<Footprint>();

        internal void Add(Vector3 center, Quaternion rotation, float width, float length)
        {
            _items.Add(new Footprint { Center = center, Right = rotation * Vector3.right, HalfWidth = width * 0.5f, HalfLength = length * 0.5f });
        }

        /// <summary>世界座標の (x, z) に置く矩形が、どれかと重なるか。</summary>
        internal bool Overlaps(float x, float z, Vector3 right, float halfWidth, float halfLength)
        {
            foreach (Footprint item in _items)
            {
                Vector3 center = transform.TransformPoint(item.Center);
                Vector3 axis = Vector3.ProjectOnPlane(transform.TransformDirection(item.Right), Vector3.up).normalized;
                if (RegionLocomotionMath.FootprintsOverlap(x, z, right.x, right.z, halfWidth, halfLength,
                        center.x, center.z, axis.x, axis.z, item.HalfWidth, item.HalfLength)) return true;
            }
            return false;
        }
    }
}
