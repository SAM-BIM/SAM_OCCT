// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using M = System.Math;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// Removes the tiny pieces left where room faces miss each other by less than a tolerance. Faces that near to
    /// one plane take the plane of the largest one, and every corner is solved again from its planes, so each face
    /// stays flat and no corner is moved off a plane it belongs to.
    /// </summary>
    internal static class SmallPieceWeld
    {
        private sealed class Loop
        {
            internal int Shell;
            internal Vector3D Normal;
            internal double Area;
            internal List<Point3D> Points;
            internal Point3D[] Moved;
            internal int Plane;
        }

        /// <param name="movement">Largest corner movement, in metres.</param>
        /// <returns>The aligned rooms, or null when nothing needs to move or a corner cannot keep all of its planes.</returns>
        internal static List<Shell> Weld(IReadOnlyList<Shell> shells, double tolerance, out double movement)
        {
            movement = 0;
            bool Parallel(Vector3D a, Vector3D b) => M.Abs(Dot(a, b)) > 1 - Tolerance.MacroDistance;
            var loops = new List<Loop>();
            for (int i = 0; i < shells.Count; i++)
                foreach (var face in shells[i].Face3Ds)
                {
                    if (face.GetInternalEdge3Ds()?.Count > 0)
                        return null;
                    var points = (face.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
                    var normal = face.GetPlane()?.Normal?.Unit;
                    if (points == null || points.Count < 3 || normal == null)
                        return null;
                    loops.Add(new Loop { Shell = i, Normal = normal, Area = face.GetArea(), Points = points });
                }

            // The largest face of a plane fixes it, so the large surfaces do not move.
            var planes = new List<(Vector3D Normal, double Offset)>();
            foreach (var loop in loops.OrderByDescending(l => l.Area))
            {
                int k = planes.FindIndex(p => Parallel(p.Normal, loop.Normal) &&
                    loop.Points.All(q => M.Abs(Dot(p.Normal, new Vector3D(q)) - p.Offset) <= tolerance));
                if (k < 0)
                {
                    k = planes.Count;
                    planes.Add((loop.Normal, loop.Points.Average(q => Dot(loop.Normal, new Vector3D(q)))));
                }
                loop.Plane = k;
            }

            // Corners within the tolerance of each other become one point.
            var corners = new List<List<(Loop Loop, int Index)>>();
            foreach (var loop in loops)
            {
                loop.Moved = new Point3D[loop.Points.Count];
                for (int i = 0; i < loop.Points.Count; i++)
                {
                    var found = corners.Find(c => c[0].Loop.Points[c[0].Index].Distance(loop.Points[i]) <= tolerance);
                    if (found == null)
                        corners.Add(found = new List<(Loop, int)>());
                    found.Add((loop, i));
                }
            }

            // Slightly twisted faces can give two planes that pass within the tolerance of one corner. They are one
            // plane when no face has to turn away from it by more than a corner may move: keep the one fixed by the
            // larger face, which has the lower number. A shallow roof meeting a flat ceiling stays a roof.
            bool Fits(int from, int to) => loops.Where(l => l.Plane == from).All(l => l.Points.All(q =>
                M.Abs(Dot(planes[to].Normal, new Vector3D(q)) - planes[to].Offset) <= 2 * tolerance));
            var same = Enumerable.Range(0, planes.Count).ToArray();
            int Root(int k) => same[k] == k ? k : same[k] = Root(same[k]);
            foreach (var corner in corners)
            {
                var at = new Vector3D(corner[0].Loop.Points[corner[0].Index]);
                foreach (int a in corner.Select(c => c.Loop.Plane))
                    foreach (int b in corner.Select(c => c.Loop.Plane))
                    {
                        double side = Dot(planes[a].Normal, planes[b].Normal);
                        double gap = Dot(planes[a].Normal, at) - planes[a].Offset -
                            M.Sign(side) * (Dot(planes[b].Normal, at) - planes[b].Offset);
                        int first = Root(a), second = Root(b);
                        if (first != second && Parallel(planes[a].Normal, planes[b].Normal) && M.Abs(gap) <= tolerance &&
                            Fits(M.Max(first, second), M.Min(first, second)))
                            same[M.Max(first, second)] = M.Min(first, second);
                    }
            }

            Point3D Place(List<(Loop Loop, int Index)> members) => Solve(members[0].Loop.Points[members[0].Index],
                members.Select(c => Root(c.Loop.Plane)).Distinct().OrderBy(k => k).Select(k => planes[k]).ToList(), tolerance);

            foreach (var corner in corners)
            {
                var point = Place(corner);
                if (point != null)
                {
                    foreach (var member in corner)
                        member.Loop.Moved[member.Index] = point;
                    continue;
                }
                // No single point lies on all of these planes, for example where a roof passes just under a
                // ceiling. That step is real: keep its corners apart and solve each on its own planes.
                var left = corner.ToList();
                while (left.Count > 0)
                {
                    var here = left[0].Loop.Points[left[0].Index];
                    var group = left.Where(c => c.Loop.Points[c.Index].Distance(here) <= Tolerance.Distance).ToList();
                    point = Place(group);
                    if (point == null)
                        return null;
                    foreach (var member in group)
                        member.Loop.Moved[member.Index] = point;
                    left.RemoveAll(group.Contains);
                }
            }

            movement = loops.Max(l => l.Points.Select((p, i) => p.Distance(l.Moved[i])).Max());
            if (movement <= Tolerance.Distance)
                return null;

            var result = new List<Shell>();
            for (int i = 0; i < shells.Count; i++)
            {
                var faces = new List<Face3D>();
                foreach (var loop in loops.Where(l => l.Shell == i))
                {
                    var points = new List<Point3D>();
                    foreach (var p in loop.Moved)
                        if (points.Count == 0 || points[points.Count - 1].Distance(p) > Tolerance.Distance)
                            points.Add(p);
                    if (points.Count > 1 && points[0].Distance(points[points.Count - 1]) <= Tolerance.Distance)
                        points.RemoveAt(points.Count - 1);
                    // A piece that closed up has no width left.
                    if (points.Count < 3 || Width(points) <= Tolerance.Distance)
                        continue;
                    faces.Add(new Face3D(new Polygon3D(points)));
                }
                if (faces.Count < 4)
                    return null;
                result.Add(new Shell(faces));
            }
            return result;
        }

        // The nearest point to the corner that lies on all of its planes.
        private static Point3D Solve(Point3D corner, List<(Vector3D Normal, double Offset)> planes, double tolerance)
        {
            var chosen = new List<(Vector3D Normal, double Offset)>();
            var basis = new List<Vector3D>();
            foreach (var plane in planes)
            {
                var rest = plane.Normal;
                foreach (var axis in basis)
                    rest = rest - axis * Dot(rest, axis);
                if (basis.Count == 3 || rest.Length <= Tolerance.MacroDistance)
                    continue;
                basis.Add(rest.Unit);
                chosen.Add(plane);
            }

            // The move lies in the span of the chosen normals: solve their Gram system.
            int n = chosen.Count;
            var system = new double[n, n + 1];
            var from = new Vector3D(corner);
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                    system[i, j] = Dot(chosen[i].Normal, chosen[j].Normal);
                system[i, n] = chosen[i].Offset - Dot(chosen[i].Normal, from);
            }
            for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++)
                {
                    if (k == i) continue;
                    double factor = system[k, i] / system[i, i];
                    for (int j = i; j <= n; j++)
                        system[k, j] -= factor * system[i, j];
                }

            var move = new Vector3D(0, 0, 0);
            for (int i = 0; i < n; i++)
                move = move + chosen[i].Normal * (system[i, n] / system[i, i]);
            var result = corner.GetMoved(move) as Point3D;
            if (move.Length > 2 * tolerance ||
                planes.Any(p => M.Abs(Dot(p.Normal, new Vector3D(result)) - p.Offset) > Tolerance.Distance))
                return null;
            return result;
        }

        // Twice the area over the longest edge: the height of a triangle, about the width of a strip.
        private static double Width(List<Point3D> points)
        {
            var sum = new Vector3D(0, 0, 0);
            double longest = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var next = points[(i + 1) % points.Count];
                longest = M.Max(longest, points[i].Distance(next));
                if (i > 0 && i < points.Count - 1)
                    sum = sum + new Vector3D(points[0], points[i]).CrossProduct(new Vector3D(points[0], next));
            }
            return longest <= 0 ? 0 : sum.Length / longest;
        }

        private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }
}
