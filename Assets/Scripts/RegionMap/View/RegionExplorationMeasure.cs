using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 探索 v1 の完了条件（2026-12-20 本人の所見）を、着地した所で数える。
    /// 切れ目（輪の境の段差）・起伏の細かさ・見える範囲の規模・作り込みの種類・仮の形のモデル。
    /// </summary>
    internal static class RegionExplorationMeasure
    {
        internal sealed class Seams
        {
            public int NearEdgeSamples, NearEdgeBreaks;
            public float NearEdgeMax;
            public int RingVertices, RingSteps, Gaps, Overlaps;
            /// <summary>地形の式そのものの跳び（着地点の半径 1.5 km の線の上で、1 mm 未満の間に 0.3 m 超）。斜面の黒い段の線になる。</summary>
            public int FormulaJumps;
            public float FormulaJumpMax;
            public float RingAboveMax, RingBelowMax;
            public readonly List<string> Examples = new List<string>();
            /// <summary>隙間の例（どのチャンクの縁から、外のどのチャンクの、角から何 m の所に面が無いか）。</summary>
            public readonly List<string> GapExamples = new List<string>();
            public readonly SortedDictionary<string, int> GapKinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        }

        internal sealed class Relief
        {
            public float FineRms, MesoRms, LocalRelief5Km;
            /// <summary>粗い升の起伏（m）と、町・空港・幹線の周りの起伏の抑え（1 で抑えない）。K2 の対象を分ける</summary>
            public float CoarseRelief, TownFree;
        }

        internal sealed class Scale
        {
            public float LoadedMinKm, LoadedMaxKm, FarClipKm, PeakAboveM, PeakDistanceKm;
        }

        internal sealed class Objects
        {
            public readonly SortedDictionary<string, int> Kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
            public readonly SortedDictionary<string, int> Placeholders = new SortedDictionary<string, int>(StringComparer.Ordinal);
            /// <summary>生態の層の個体を役割ごとに（半径の中、層の描く距離の内）。</summary>
            public readonly SortedDictionary<string, int> EcologyRoles = new SortedDictionary<string, int>(StringComparer.Ordinal);
            public int Ecology, GrassTiles;
            /// <summary>K4 の種類の数：描いている部品の種類と、生態の層の役割の数。</summary>
            public int KindCount => Kinds.Count + EcologyRoles.Count;
        }

        // ---- 切れ目 ----

        /// <summary>
        /// 近景どうしの共有の縁で高さが食い違う所（0.05 m 超）と、粗い輪（中景・遠景）の描いている頂点が
        /// 細かい輪の地面から 0.5 m 以上ずれる所（段・隙間として見える）を数える。
        /// </summary>
        internal static Seams CountSeams(RegionChunkStreamer streamer)
        {
            var result = new Seams();
            List<RegionChunkView> views = streamer.LoadedViews.ToList();
            var near = views.Where(v => v.Data.Id.Ring == RegionChunkRing.Near)
                .ToDictionary(v => (v.Data.Id.X, v.Data.Id.Z));
            foreach (RegionChunkView a in near.Values)
            {
                RegionChunkData da = a.Data;
                foreach ((int dx, int dz) in new[] { (1, 0), (0, 1) })
                {
                    if (!near.TryGetValue((da.Id.X + dx, da.Id.Z + dz), out RegionChunkView b)) continue;
                    for (float t = 0f; t <= da.SizeMeters; t += 4f)
                    {
                        double e = dx == 1 ? da.MinEastM + da.SizeMeters : da.MinEastM + t;
                        double s = dz == 1 ? da.MinSouthM + da.SizeMeters : da.MinSouthM + t;
                        float diff = Math.Abs(da.HeightAt(e, s) - b.Data.HeightAt(e, s));
                        result.NearEdgeSamples++;
                        result.NearEdgeMax = Math.Max(result.NearEdgeMax, diff);
                        if (diff > 0.05f) result.NearEdgeBreaks++;
                    }
                }
            }

            // 描いている面どうしを、各チャンクの縁の両側（0.25 m 内と外）で比べる（ストリーマーの座標の中で）
            Transform parent = streamer.transform;
            var surfaces = new List<Surface>();
            foreach (RegionChunkView v in views)
                if (v.Renderer != null && v.Renderer.enabled && v.SurfaceMesh != null && v.SurfaceMesh.isReadable)
                    surfaces.Add(new Surface(v, parent));
            float minX = surfaces.Count > 0 ? surfaces.Min(f => f.MinX) : 0f, maxX = surfaces.Count > 0 ? surfaces.Max(f => f.MaxX) : 0f;
            float minZ = surfaces.Count > 0 ? surfaces.Min(f => f.MinZ) : 0f, maxZ = surfaces.Count > 0 ? surfaces.Max(f => f.MaxZ) : 0f;
            var others = new List<float>();
            foreach (Surface a in surfaces)
            {
                float step = Math.Min(4f, a.View.Data.CellMeters);
                foreach ((Vector2 from, Vector2 to, Vector2 outward) in a.Edges())
                {
                    float length = Vector2.Distance(from, to);
                    for (float t = step * 0.5f; t < length; t += step)
                    {
                        Vector2 p = Vector2.Lerp(from, to, t / length);
                        // 縁のすぐ内と外（2 cm）。幅を広く取ると、急な斜面の傾きだけで段に数えてしまう
                        Vector2 inner = p - outward * 0.02f, outer = p + outward * 0.02f;
                        if (outer.x < minX + 1f || outer.x > maxX - 1f || outer.y < minZ + 1f || outer.y > maxZ - 1f) continue;
                        if (!a.HeightAt(inner.x, inner.y, out float mine)) continue;
                        others.Clear();
                        foreach (Surface b in surfaces)
                            if (b != a && b.HeightAt(outer.x, outer.y, out float h)) others.Add(h);
                        result.RingVertices++;
                        if (others.Count == 0)
                        {
                            // 外側の点を範囲に含むチャンク（いちばん細かい輪）と、それが描かれているか
                            string key = a.View.Data.Id.Ring + "→";
                            RegionChunkView owner = views.Where(v => Contains(v, parent, outer)).OrderBy(v => v.Data.Id.Ring).FirstOrDefault();
                            key += owner == null ? "なし" : owner.Data.Id.Ring + (owner.Renderer == null || !owner.Renderer.enabled ? "(無効)" :
                                surfaces.Any(f => f.View == owner) ? "(描画・面の外)" : "(描画・読めない)");
                            // 外側に読み込んだチャンクが無いのは、読み込みの外周（海の上で読まない遠景を含む）で切れ目ではない
                            if (owner == null) continue;
                            result.Gaps++;
                            if (result.GapExamples.Count < 8)
                                result.GapExamples.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "{0} の縁→{1}（外の点 {2:0.00},{3:0.00}、外のチャンクの角から {4}）", a.View.Data.Id, owner.Data.Id,
                                    outer.x, outer.y, OffsetInChunk(owner, parent, outer)));
                            result.GapKinds.TryGetValue(key, out int g);
                            result.GapKinds[key] = g + 1;
                            continue;
                        }
                        float best = others.Min(h => Math.Abs(h - mine));
                        if (best > 0.5f)
                        {
                            result.RingSteps++;
                            RegionChunkView stepOwner = views.Where(v => v != a.View && Contains(v, parent, outer)).OrderBy(v => v.Data.Id.Ring).FirstOrDefault();
                            string stepKey = "段 " + a.View.Data.Id.Ring + "→" + (stepOwner != null ? stepOwner.Data.Id.Ring.ToString() : "?");
                            result.GapKinds.TryGetValue(stepKey, out int sk);
                            result.GapKinds[stepKey] = sk + 1;
                            float signed = others.OrderBy(h => Math.Abs(h - mine)).First() - mine;
                            if (signed > 0f) result.RingAboveMax = Math.Max(result.RingAboveMax, signed);
                            else result.RingBelowMax = Math.Max(result.RingBelowMax, -signed);
                            if (result.Examples.Count < 6)
                                result.Examples.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}→外 {1:+0.0;-0.0} m",
                                    a.View.Data.Id, signed));
                        }
                        if (others.Count > 1 && others.Max() - others.Min() > 0.5f) result.Overlaps++;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 近景・中景と同じ自然の地形の式（<see cref="RegionStreetLevel.Natural"/>）を、着地点の半径 radius の
        /// 東西・南北の線（100 m おき）の上で 2 m ごとに読み、1.5 m を超えて変わる所を二分して、1 mm 未満の間に
        /// 0.3 m を超えて変わる所（式の跳び）を数える。崖のような急な斜面は二分で幅が縮むと差も縮むので数えない。
        /// </summary>
        internal static void CountFormulaJumps(RegionChunkStreamer streamer, double east, double south, float radius, Seams into)
        {
            if (streamer.Region == null) return;
            Func<double, double, float> h = RegionStreetLevel.Natural(streamer.Region);
            for (int dir = 0; dir < 2; dir++)
                for (double o = -radius; o <= radius; o += 100.0)
                {
                    double x0 = dir == 0 ? east - radius : east + o, y0 = dir == 0 ? south + o : south - radius;
                    float prev = h(x0, y0);
                    for (double t = 2.0; t <= 2.0 * radius; t += 2.0)
                    {
                        double x = dir == 0 ? x0 + t : x0, y = dir == 0 ? y0 : y0 + t;
                        float cur = h(x, y);
                        if (Math.Abs(cur - prev) > 1.5f)
                        {
                            double lo = t - 2.0, hi = t;
                            float hl = prev, hh = cur;
                            for (int k = 0; k < 12; k++)
                            {
                                double m = (lo + hi) * 0.5;
                                float hm = h(dir == 0 ? x0 + m : x0, dir == 0 ? y0 : y0 + m);
                                if (Math.Abs(hm - hl) > Math.Abs(hh - hm)) { hi = m; hh = hm; } else { lo = m; hl = hm; }
                            }
                            float jump = Math.Abs(hh - hl);
                            if (jump > 0.3f)
                            {
                                into.FormulaJumps++;
                                into.FormulaJumpMax = Math.Max(into.FormulaJumpMax, jump);
                            }
                        }
                        prev = cur;
                    }
                }
        }

        /// <summary>チャンクの描いている面（垂れ下がりの帯を除く）。高さは三角形の上で読む。</summary>
        private sealed class Surface
        {
            public readonly RegionChunkView View;
            public readonly float MinX, MaxX, MinZ, MaxZ;
            private readonly Vector3[] _v;
            private readonly List<int>[] _buckets;
            private readonly int _bx, _bz;
            private const float Bucket = 32f;

            public Surface(RegionChunkView view, Transform parent)
            {
                View = view;
                Mesh mesh = view.SurfaceMesh;
                Vector3[] local = mesh.vertices;
                _v = new Vector3[local.Length];
                Matrix4x4 m = parent.worldToLocalMatrix * view.Root.transform.localToWorldMatrix;
                for (int i = 0; i < local.Length; i++) _v[i] = m.MultiplyPoint3x4(local[i]);
                int[] tri = mesh.GetTriangles(0);
                Vector3 c = m.MultiplyPoint3x4(Vector3.zero);
                float size = view.Data.SizeMeters;
                MinX = c.x; MaxX = c.x + size; MaxZ = c.z; MinZ = c.z - size;
                if (MinX > MaxX) { float t = MinX; MinX = MaxX; MaxX = t; }
                _bx = Mathf.CeilToInt(size / Bucket) + 1;
                _bz = _bx;
                _buckets = new List<int>[_bx * _bz];
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    Vector3 a = _v[tri[i]], b = _v[tri[i + 1]], d = _v[tri[i + 2]];
                    Vector3 n = Vector3.Cross(b - a, d - a);
                    if (n.sqrMagnitude < 1e-8f || Math.Abs(n.normalized.y) < 0.2f) continue;
                    int x0 = Cell(Math.Min(a.x, Math.Min(b.x, d.x)) - MinX, _bx), x1 = Cell(Math.Max(a.x, Math.Max(b.x, d.x)) - MinX, _bx);
                    int z0 = Cell(Math.Min(a.z, Math.Min(b.z, d.z)) - MinZ, _bz), z1 = Cell(Math.Max(a.z, Math.Max(b.z, d.z)) - MinZ, _bz);
                    for (int z = z0; z <= z1; z++)
                        for (int x = x0; x <= x1; x++)
                        {
                            int k = x + z * _bx;
                            (_buckets[k] ??= new List<int>()).Add(i);
                        }
                    _tri ??= tri;
                }
            }

            private int[] _tri;

            private static int Cell(float offset, int count) => Mathf.Clamp(Mathf.FloorToInt(offset / Bucket), 0, count - 1);

            public IEnumerable<(Vector2, Vector2, Vector2)> Edges()
            {
                yield return (new Vector2(MinX, MinZ), new Vector2(MaxX, MinZ), Vector2.down);
                yield return (new Vector2(MinX, MaxZ), new Vector2(MaxX, MaxZ), Vector2.up);
                yield return (new Vector2(MinX, MinZ), new Vector2(MinX, MaxZ), Vector2.left);
                yield return (new Vector2(MaxX, MinZ), new Vector2(MaxX, MaxZ), Vector2.right);
            }

            public bool HeightAt(float x, float z, out float height)
            {
                height = 0f;
                if (_tri == null || x < MinX || x > MaxX || z < MinZ || z > MaxZ) return false;
                List<int> list = _buckets[Cell(x - MinX, _bx) + Cell(z - MinZ, _bz) * _bx];
                if (list == null) return false;
                foreach (int i in list)
                {
                    Vector3 a = _v[_tri[i]], b = _v[_tri[i + 1]], c = _v[_tri[i + 2]];
                    float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Math.Abs(det) < 1e-9f) continue;
                    float l1 = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / det;
                    float l2 = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / det;
                    float l3 = 1f - l1 - l2;
                    if (l1 < -1e-4f || l2 < -1e-4f || l3 < -1e-4f) continue;
                    height = l1 * a.y + l2 * b.y + l3 * c.y;
                    return true;
                }
                return false;
            }
        }

        private static bool Contains(RegionChunkView v, Transform parent, Vector2 p)
        {
            Vector3 c = parent.InverseTransformPoint(v.Root.transform.position);
            float size = v.Data.SizeMeters;
            return p.x >= c.x && p.x <= c.x + size && p.y <= c.z && p.y >= c.z - size;
        }

        /// <summary>チャンクの北西の角から東へ・南へ何 m か（隙間の場所を書くため）。</summary>
        private static string OffsetInChunk(RegionChunkView v, Transform parent, Vector2 p)
        {
            Vector3 c = parent.InverseTransformPoint(v.Root.transform.position);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "東 {0:0.0} m・南 {1:0.0} m（一辺 {2:0} m）",
                p.x - c.x, c.z - p.y, v.Data.SizeMeters);
        }

        private static bool Overlaps(RegionChunkData a, RegionChunkData b)
        {
            return a.MinEastM < b.MinEastM + b.SizeMeters && a.MinEastM + a.SizeMeters > b.MinEastM &&
                   a.MinSouthM < b.MinSouthM + b.SizeMeters && a.MinSouthM + a.SizeMeters > b.MinSouthM;
        }

        // ---- 起伏 ----

        /// <summary>
        /// 着地点の周りの起伏。FineRms は 1 m 格子（128 m 四方）で 33 m の移動平均を引いた残りの RMS（1〜32 m の起伏）、
        /// MesoRms は 16 m 格子（2 km 四方）で 528 m の移動平均を引いた残り（32〜512 m の起伏）、
        /// LocalRelief5Km は半径 5 km の最高と最低の差。
        /// </summary>
        internal static Relief MeasureRelief(RegionChunkStreamer streamer, double east, double south)
        {
            var relief = new Relief
            {
                FineRms = ResidualRms(streamer, east, south, 1f, 129, 16),
                MesoRms = ResidualRms(streamer, east, south, 16f, 129, 16),
                LocalRelief5Km = LocalRelief(streamer, east, south, 5000f, 50f),
            };
            if (streamer.Region != null)
            {
                RegionChunkBuilder.ReliefContext(streamer.Region, east, south, out float coarseRelief, out float townFree);
                relief.CoarseRelief = coarseRelief;
                relief.TownFree = townFree;
            }
            else relief.TownFree = 1f;
            return relief;
        }

        private static float ResidualRms(RegionChunkStreamer streamer, double east, double south, float step, int n, int half)
        {
            var h = new double[n, n];
            double origin = (n - 1) * 0.5 * step;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                    h[x, z] = streamer.SampleGroundHeight(east - origin + x * step, south - origin + z * step);
            double sum = 0;
            int count = 0;
            for (int z = half; z < n - half; z++)
                for (int x = half; x < n - half; x++)
                {
                    double mean = 0;
                    for (int dz = -half; dz <= half; dz += 2)
                        for (int dx = -half; dx <= half; dx += 2)
                            mean += h[x + dx, z + dz];
                    int side = half + 1;
                    mean /= side * side;
                    double r = h[x, z] - mean;
                    sum += r * r;
                    count++;
                }
            return count > 0 ? (float)Math.Sqrt(sum / count) : 0f;
        }

        private static float LocalRelief(RegionChunkStreamer streamer, double east, double south, float radius, float step)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (float dz = -radius; dz <= radius; dz += step)
                for (float dx = -radius; dx <= radius; dx += step)
                {
                    if (dx * dx + dz * dz > radius * radius) continue;
                    double e = east + dx, s = south + dz;
                    if (!streamer.Coordinates.ContainsWorld(e, s)) continue;
                    float h = streamer.SampleGroundHeight(e, s);
                    lo = Math.Min(lo, h);
                    hi = Math.Max(hi, h);
                }
            return hi >= lo ? hi - lo : 0f;
        }

        // ---- 見える範囲の規模 ----

        internal static Scale MeasureScale(RegionChunkStreamer streamer, Camera camera, double east, double south)
        {
            var scale = new Scale { FarClipKm = camera != null ? camera.farClipPlane / 1000f : 0f };
            double west = 0, eastReach = 0, north = 0, southReach = 0;
            foreach (RegionChunkView v in streamer.LoadedViews)
            {
                RegionChunkData d = v.Data;
                if (south >= d.MinSouthM && south <= d.MinSouthM + d.SizeMeters)
                {
                    eastReach = Math.Max(eastReach, d.MinEastM + d.SizeMeters - east);
                    west = Math.Max(west, east - d.MinEastM);
                }
                if (east >= d.MinEastM && east <= d.MinEastM + d.SizeMeters)
                {
                    southReach = Math.Max(southReach, d.MinSouthM + d.SizeMeters - south);
                    north = Math.Max(north, south - d.MinSouthM);
                }
            }
            double[] reach = { west, eastReach, north, southReach };
            scale.LoadedMinKm = (float)(reach.Min() / 1000.0);
            scale.LoadedMaxKm = (float)(reach.Max() / 1000.0);
            float here = streamer.SampleGroundHeight(east, south);
            for (float r = 500f; r <= 20000f; r += 500f)
                for (int a = 0; a < 48; a++)
                {
                    float ang = a * Mathf.PI * 2f / 48f;
                    double e = east + Math.Cos(ang) * r, s = south + Math.Sin(ang) * r;
                    if (!streamer.Coordinates.ContainsWorld(e, s)) continue;
                    float above = streamer.SampleGroundHeight(e, s) - here;
                    if (above > scale.PeakAboveM)
                    {
                        scale.PeakAboveM = above;
                        scale.PeakDistanceKm = r / 1000f;
                    }
                }
            return scale;
        }

        // ---- 作り込みの種類と仮の形 ----

        /// <summary>作り込みの種類に数えない物（自分の体・海・水面）。仮の形の一覧には体も入れる。</summary>
        private static readonly HashSet<string> NotDetail = new HashSet<string>(StringComparer.Ordinal) { "Open Sea", "Water" };

        private static readonly HashSet<string> Primitives = new HashSet<string>(StringComparer.Ordinal)
            { "Cube", "Sphere", "Capsule", "Cylinder", "Plane", "Quad" };

        /// <summary>
        /// 半径 radius の中で描いている物の種類（チャンクの下の部品名・地上の物の名前、数字は除く）と、
        /// Unity の標準の形（箱・球・カプセル・円柱・板）のままの物を数える。
        /// </summary>
        internal static Objects CountObjects(RegionChunkStreamer streamer, Vector3 center, float radius)
        {
            var objects = new Objects { Ecology = streamer.EcologyDrawnInstances };
            Transform grass = streamer.transform.Find("Grassland Cover");
            objects.GrassTiles = grass != null ? grass.childCount : 0;
            streamer.CountEcologyRoles(center, radius, objects.EcologyRoles);
            foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (!r.gameObject.scene.IsValid() || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                Bounds b = r.bounds;
                if (b.SqrDistance(center) > radius * radius) continue;
                if (r.transform.IsChildOf(streamer.transform) && r.name.StartsWith("Chunk ", StringComparison.Ordinal)) continue;
                string kind = Kind(r.transform, streamer.transform);
                if (kind == null || NotDetail.Contains(kind)) continue;
                if (kind != "Region Explorer")
                {
                    objects.Kinds.TryGetValue(kind, out int n);
                    objects.Kinds[kind] = n + 1;
                }
                var filter = r.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null && Primitives.Contains(filter.sharedMesh.name))
                {
                    string key = Path(r.transform, 3) + "（" + filter.sharedMesh.name + "）";
                    objects.Placeholders.TryGetValue(key, out int p);
                    objects.Placeholders[key] = p + 1;
                }
            }
            return objects;
        }

        /// <summary>
        /// チャンクの下ならチャンク直下の部品名とその下の役割の名前（町の街路樹・戸建て・中層棟・駐車車両など）、
        /// それ以外は一番上の物の名前（数字と括弧の番号は除く）。
        /// </summary>
        private static string Kind(Transform t, Transform streamer)
        {
            Transform cur = t, below = null;
            while (cur.parent != null)
            {
                if (cur.parent.name.StartsWith("Chunk ", StringComparison.Ordinal))
                    return below != null ? Clean(cur.name) + "/" + Clean(below.name) : Clean(cur.name);
                below = cur;
                if (cur.parent == streamer) return Clean(cur.name);
                cur = cur.parent;
            }
            return Clean(cur.name);
        }

        private static string Path(Transform t, int depth)
        {
            var names = new List<string>();
            for (Transform cur = t; cur != null && names.Count < depth; cur = cur.parent)
            {
                if (cur.name.StartsWith("Chunk ", StringComparison.Ordinal)) break;
                names.Add(Clean(cur.name));
            }
            names.Reverse();
            return string.Join("/", names);
        }

        private static string Clean(string name)
        {
            var b = new System.Text.StringBuilder(name.Length);
            foreach (char c in name)
                if (!char.IsDigit(c) && c != '(' && c != ')') b.Append(c);
            return b.ToString().Trim(' ', '_', '-', '.');
        }
    }
}
