using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    public sealed partial class RegionOrchardGrass
    {
        // Record sections while growing the near plant. No second random stream:
        // each retained tiller has exactly the same foot, joints and blade path.
        sealed class GrassLod
        {
            readonly float keep, scale;
            readonly List<(int start, int end, int columns, int shoot)> parts = new();
            int shoots;
            readonly List<int> heads = new();

            public GrassLod(float keep, float scale)
            {
                this.keep = keep;
                this.scale = scale;
            }

            public void Shoot() => shoots++;
            public void Blade(int start, int end, int columns) => parts.Add((start,end,columns,shoots));
            public void Support(int start, int end, bool attached = false) =>
                parts.Add((start,end,0,attached ? shoots : 0));

            public void Head(int start) => heads.Add(start);

            HashSet<int> SelectShoots(List<Vector3> points)
            {
                // Always include the leaves that define the silhouette, then
                // distribute the remaining slots over the full growth order.
                var selected = new HashSet<int> { 0 };
                var outerHeads = new SortedSet<int>();
                int tallest = -1;
                for (int axis = 0; axis < 3; axis++)
                {
                    float min = float.PositiveInfinity, max = float.NegativeInfinity;
                    int first = 0, last = 0;
                    foreach (var part in parts)
                    {
                        if (part.columns == 0) continue;
                        for (int i = part.start; i < part.end; i++)
                        {
                            float x = points[i][axis];
                            if (x < min) { min = x; first = part.shoot; }
                            if (x > max) { max = x; last = part.shoot; }
                        }
                    }
                    // Flat understory roots all share one elevation.
                    if (axis != 1 || parts[0].columns != 2) selected.Add(first);
                    selected.Add(last);
                    int low = -1, high = -1;
                    foreach (int head in heads)
                    for (int i = head; i < head+24; i++)
                    {
                        float x = points[i][axis];
                        if (x < min) { min = x; low = head; }
                        if (x > max) { max = x; high = head; }
                    }
                    if (low >= 0) outerHeads.Add(low);
                    if (high >= 0) outerHeads.Add(high);
                    if (axis == 1) tallest = high;
                }
                // A stalk and one spikelet at the peak, stalks at outer edges.
                foreach (int head in outerHeads) Support(head,head+(head == tallest ? 8 : 4));
                int target = Mathf.Max(1, Mathf.RoundToInt(shoots * keep));
                int needed = target + 1 - selected.Count;
                int available = shoots + 1 - selected.Count;
                int error = available / 2;
                for (int i = 1; i <= shoots && needed > 0; i++)
                {
                    if (selected.Contains(i)) continue;
                    error += needed;
                    if (error < available) continue;
                    error -= available;
                    selected.Add(i);
                }
                return selected;
            }

            public RegionOrchardGrass Reduce(RegionOrchardGrass source)
            {
                var selected = SelectShoots(source.vertices);
                var result = new RegionOrchardGrass(0,false);
                var remap = new int[source.vertices.Count];
                var leaf = new bool[remap.Length];
                var offsets = new List<Vector3>();
                var bounds = new Bounds(source.vertices[0],Vector3.zero);
                foreach (var v in source.vertices) bounds.Encapsulate(v);

                foreach (var part in parts)
                {
                    bool retain = selected.Contains(part.shoot);
                    int cols = part.columns;
                    for (int i = part.start; i < part.end; i++)
                    {
                        leaf[i] = cols > 0;
                        if (!retain) continue;
                        remap[i] = result.vertices.Count + 1;
                        var tex = source.uv[i];
                        result.Point(source.vertices[i],source.pigment[i],cols == 0 ? -1 : tex.x,tex.y,0,false);
                        // Expand across each section only. This leaves the keel and
                        // the centre of a two-point root in their original places.
                        Vector3 delta = Vector3.zero;
                        if (cols > 0)
                        {
                            int column = (i-part.start)%cols;
                            int left = i-column;
                            delta = (source.vertices[left+cols-1]-source.vertices[left]) *
                                (column/(cols-1f)-.5f);
                        }
                        offsets.Add(delta);
                    }
                }

                double target = 0;
                var blades = new List<int>();
                for (int i = 0; i < source.indices.Count; i += 3)
                {
                    int a = source.indices[i], b = source.indices[i+1], c = source.indices[i+2];
                    if (leaf[a]) target += Area(source.vertices,a,b,c);
                    if (remap[a] == 0 || remap[b] == 0 || remap[c] == 0) continue;
                    if (leaf[a]) blades.Add(result.indices.Count);
                    result.indices.Add(remap[a]-1);
                    result.indices.Add(remap[b]-1);
                    result.indices.Add(remap[c]-1);
                }

                // Fold, twist and variable blade lengths make a fixed 1/keep
                // multiplier inaccurate. Correct leafScale against actual 3D area.
                var original = result.vertices.ToArray();
                var margin = bounds.size * .04f;
                var min = bounds.min-margin;
                var max = bounds.max+margin;
                float width = scale;
                for (int pass = 0; pass < 12; pass++)
                {
                    for (int i = 0; i < original.Length; i++)
                    {
                        var delta = offsets[i]*(width-1);
                        // Limit both edges equally so clipping never shifts a root.
                        var centre = original[i]-offsets[i];
                        var room = Vector3.Min(max-centre,centre-min);
                        var p = centre + Vector3.Max(-1*room,Vector3.Min(room,offsets[i]+delta));
                        result.vertices[i] = result.farPositions[i] = p;
                    }
                    double area = 0;
                    foreach (int i in blades)
                        area += Area(result.vertices,result.indices[i],result.indices[i+1],result.indices[i+2]);
                    if (area <= 0 || System.Math.Abs(target-area) <= target*.001) break;
                    width *= (float)(target/area);
                }
                return result;
            }

            static double Area(List<Vector3> points, int a, int b, int c) =>
                .5 * Vector3.Cross(points[b]-points[a],points[c]-points[a]).magnitude;
        }
    }
}
