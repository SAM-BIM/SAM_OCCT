// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// Joins the pieces of one room wall that were cut at a level edge, for example a strip below the wall shared with a higher
    /// neighbour. Such a cut is no step of the room itself. The rebuild cuts the wall again wherever a neighbour still needs it.
    /// </summary>
    internal static class WallPieces
    {
        /// <summary>The same room with joined walls. Returns the given shell when no wall is cut or the result would not close.</summary>
        internal static Shell Join(Shell shell, Vector3D up)
        {
            var faces = shell.Face3Ds;
            if (faces.Any(f => f.GetInternalEdge3Ds()?.Count > 0)) return shell;
            var loops = faces.Select(f => ((ISegmentable3D)f.GetExternalEdge3D()).GetPoints()).ToList();
            var whole = Enumerable.Repeat(true, loops.Count).ToList();
            for (int i = 0; i < loops.Count; i++)
                for (int j = i + 1; j < loops.Count; j++)
                {
                    Vector3D a = RoomVolume.AreaVector(loops[i]), b = RoomVolume.AreaVector(loops[j]);
                    if (M.Abs(a.Unit.DotProduct(up)) >= .5 || M.Abs(b.Unit.DotProduct(up)) >= .5) continue; // walls only, as in the recovery
                    var origin = loops[i][0];
                    if (loops[j].Any(p => M.Abs(a.Unit.DotProduct(new Vector3D(origin, p))) > Tolerance.Distance)) continue;
                    var other = a.DotProduct(b) > 0 ? loops[j] : Enumerable.Reverse(loops[j]).ToList();
                    var joined = Join(loops[i], other, up);
                    if (joined == null) continue;
                    loops[i] = joined;
                    whole[i] = false;
                    loops.RemoveAt(j);
                    whole.RemoveAt(j);
                    faces.RemoveAt(j);
                    j = i; // the larger piece can now meet others
                }
            // Points left on straight edges, also those from the cuts of a diagonal neighbour.
            foreach (var point in loops.SelectMany(l => l).ToList()) Drop(point, loops, whole);
            if (whole.All(w => w)) return shell;
            var result = new Shell(loops.Select((l, i) => whole[i] ? faces[i] : new Face3D(new Polygon3D(l))).ToList());
            return result.IsClosed(Tolerance.Distance) ? result : shell;
        }

        // Both loops run the same way round, so an edge between them appears once in each direction and cancels.
        private static List<Point3D> Join(List<Point3D> a, List<Point3D> b, Vector3D up)
        {
            var points = new List<Point3D>();
            int Index(Point3D p)
            {
                int k = points.FindIndex(q => q.Distance(p) <= Tolerance.Distance);
                if (k < 0) { k = points.Count; points.Add(p); }
                return k;
            }
            List<int> first = a.Select(Index).ToList(), second = b.Select(Index).ToList();
            List<(int From, int To)> Edges(List<int> ring)
            {
                var edges = new List<(int, int)>();
                for (int i = 0; i < ring.Count; i++)
                {
                    int from = ring[i], to = ring[(i + 1) % ring.Count];
                    double length = points[from].Distance(points[to]);
                    if (from == to) continue;
                    var along = new Vector3D(points[from], points[to]).Unit;
                    var between = Enumerable.Range(0, points.Count).Select(k => (Index: k, At: along.DotProduct(new Vector3D(points[from], points[k]))))
                        .Where(k => k.Index != from && k.Index != to && k.At > 0 && k.At < length &&
                            points[k.Index].Distance((Point3D)points[from].GetMoved(along * k.At)) <= Tolerance.Distance).OrderBy(k => k.At);
                    foreach (var k in between) { edges.Add((from, k.Index)); from = k.Index; }
                    edges.Add((from, to));
                }
                return edges;
            }
            List<(int From, int To)> x = Edges(first), y = Edges(second);
            List<(int From, int To)> shared = x.Where(e => y.Contains((e.To, e.From))).ToList();
            if (!shared.Any(e => M.Abs(up.DotProduct(new Vector3D(points[e.From], points[e.To]))) <= Tolerance.Distance)) return null;
            List<(int From, int To)> rest = x.Except(shared).Concat(y.Except(shared.Select(e => (e.To, e.From)))).ToList();
            var next = new Dictionary<int, int>();
            foreach (var e in rest)
            {
                if (next.ContainsKey(e.From)) return null;
                next.Add(e.From, e.To);
            }
            if (rest.Count < 3) return null;
            var loop = new List<int>();
            int at = rest[0].From;
            do
            {
                loop.Add(at);
                if (!next.TryGetValue(at, out at)) return null;
            } while (at != loop[0] && loop.Count <= rest.Count);
            if (loop.Count != rest.Count) return null;
            return loop.Select(k => points[k]).ToList();
        }

        // A point goes when it lies on a straight edge of every face around it.
        private static void Drop(Point3D point, List<List<Point3D>> loops, List<bool> whole)
        {
            var found = new List<(int Loop, int At)>();
            for (int i = 0; i < loops.Count; i++)
            {
                int k = loops[i].FindIndex(p => p.Distance(point) <= Tolerance.Distance);
                if (k < 0) continue;
                int n = loops[i].Count;
                Point3D from = loops[i][(k + n - 1) % n], to = loops[i][(k + 1) % n];
                var along = new Vector3D(from, to).Unit;
                double t = along.DotProduct(new Vector3D(from, point));
                if (n < 4 || t <= 0 || t >= from.Distance(to) || point.Distance((Point3D)from.GetMoved(along * t)) > Tolerance.Distance) return;
                found.Add((i, k));
            }
            foreach (var (i, k) in found)
            {
                loops[i] = loops[i].Where((p, n) => n != k).ToList();
                whole[i] = false;
            }
        }
    }
}
