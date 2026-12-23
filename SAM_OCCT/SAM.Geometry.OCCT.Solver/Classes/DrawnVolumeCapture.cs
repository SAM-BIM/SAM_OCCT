// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>What the capture settings (bucket, step alignment, double-wall gap, level band) say about a closed volume of the
    /// input as drawn.</summary>
    internal enum CaptureEvidence
    {
        /// <summary>The settings do not explain why the volume is gone.</summary>
        None,

        /// <summary>The volume is narrow and the bucket sizes of both facing sides reach across it, but Stage A did not join them. A
        /// cavity, a shaft and a small room all look like this.</summary>
        WithinReach,

        /// <summary>Stage A put its facing sides on each other: the settings closed it on purpose.</summary>
        Consolidated
    }

    /// <summary>Tells a volume that the capture settings closed from one that was lost. Reads geometry only.</summary>
    internal static class DrawnVolumeCapture
    {
        /// <summary>The part of a side for which a statement about it must hold. One fragment or one panel does not speak for a side.</summary>
        internal const double SideShare = 2.0 / 3.0;

        /// <summary>The largest width of a narrow volume, as a part of the side of a square as large as its facing sides.</summary>
        internal const double NarrowRatio = 0.5;

        private const int PointsPerSide = 30;

        /// <summary>A flat part of the boundary of a volume: the faces in one plane that are connected along edges. A wall that meets
        /// partitions is several faces of the cell but one side.</summary>
        private sealed class Side
        {
            internal List<Face3D> Face3Ds { get; } = new List<Face3D>();

            /// <summary>The plane of the largest face.</summary>
            internal Plane Plane { get; set; }

            /// <summary>A point on the largest face.</summary>
            internal Point3D Point { get; set; }

            /// <summary>The area without openings. Until <see cref="Points"/> are known, faces that overlap count twice.</summary>
            internal double Area { get; set; }

            /// <summary>Points spread evenly over the whole side; null until a facing side is found.</summary>
            internal List<Point3D> Points { get; set; }

            /// <summary>For each point, the input face it was drawn as; -1 for none.</summary>
            internal List<int> Sources { get; set; }

            /// <summary>The faces after Stage A that come from those input faces.</summary>
            internal List<Face3D> CleanFace3Ds { get; set; }
        }

        /// <param name="cell">A cell of the input as drawn.</param>
        /// <param name="drawnFace3Ds">The input faces.</param>
        /// <param name="bucketSizes">The bucket size of each input face.</param>
        /// <param name="cleanFace3Ds">The faces after Stage A.</param>
        /// <param name="sourceIndicesPerCleanFace">For each clean face, the input faces in it; null when they are not known from its
        /// geometry.</param>
        /// <param name="toleranceMatch">How far a cell face may lie from the input face it was drawn as (the sewing tolerance).</param>
        internal static CaptureEvidence Evidence(SolverCell cell, IReadOnlyList<Face3D> drawnFace3Ds, IReadOnlyList<double> bucketSizes, IReadOnlyList<Face3D> cleanFace3Ds, IReadOnlyList<List<int>> sourceIndicesPerCleanFace, double toleranceMatch)
        {
            List<Side> sides = Sides(cell, toleranceMatch);

            CaptureEvidence result = CaptureEvidence.None;
            for (int i = 0; i < sides.Count; i++)
            {
                for (int j = i + 1; j < sides.Count; j++)
                {
                    Side a = sides[i];
                    Side b = sides[j];
                    if (!Parallel(a.Plane, b.Plane))
                    {
                        continue;
                    }

                    // Two facing sides that enclose most of the volume between them. The areas alone rule most pairs out.
                    double separation = b.Plane.Distance(a.Point);
                    if (separation <= Tolerance.MacroDistance || separation * System.Math.Min(a.Area, b.Area) < 0.5 * cell.Volume)
                    {
                        continue;
                    }

                    Sample(a, drawnFace3Ds, bucketSizes, cleanFace3Ds, sourceIndicesPerCleanFace, toleranceMatch);
                    Sample(b, drawnFace3Ds, bucketSizes, cleanFace3Ds, sourceIndicesPerCleanFace, toleranceMatch);
                    if (separation * System.Math.Min(FacingArea(a, b), FacingArea(b, a)) < 0.5 * cell.Volume)
                    {
                        continue;
                    }

                    if (Joined(a, b, toleranceMatch) && Joined(b, a, toleranceMatch))
                    {
                        return CaptureEvidence.Consolidated;
                    }

                    if (separation <= NarrowRatio * System.Math.Sqrt(System.Math.Min(a.Area, b.Area)) && Reaches(a, bucketSizes, separation) && Reaches(b, bucketSizes, separation))
                    {
                        result = CaptureEvidence.WithinReach;
                    }
                }
            }

            return result;
        }

        /// <summary>Groups the faces of a cell into sides. Faces in one plane that do not meet along an edge stay apart: they may be walls of
        /// different parts of the volume.</summary>
        private static List<Side> Sides(SolverCell cell, double toleranceMatch)
        {
            List<(Face3D Face3D, Plane Plane, double Area, BoundingBox3D Box, List<Segment3D> Edges)> remaining = (cell?.Shell?.Face3Ds ?? new List<Face3D>())
                .Where(x => x != null && x.IsValid() && x.GetPlane() != null)
                .Select(x => (x, x.GetPlane(), x.GetArea(), x.GetBoundingBox(), x.GetEdge3Ds().SelectMany(SamplePoints.Segments).ToList()))
                .OrderByDescending(x => System.Math.Round(x.Item3, 3)).ToList();

            // Parts of one wall can be drawn a few millimetres out of line. The drawing is built with the sewing tolerance, so a step up to
            // that size is not a corner. Half the width of a thin cell is the limit, or its two sides would be one.
            double tolerance = remaining.Count == 0 ? 0 : System.Math.Min(toleranceMatch, cell.Volume / remaining.Sum(x => x.Area));

            List<Side> result = new List<Side>();
            while (remaining.Count != 0)
            {
                Side side = new Side { Plane = remaining[0].Plane, Point = remaining[0].Face3D.GetInternalPoint3D() };
                var connected = remaining.GetRange(0, 1);
                remaining.RemoveAt(0);

                // Compared with the largest face, not with the neighbour, so a curved wall of many flat faces is not one side.
                var candidates = remaining.FindAll(x => Parallel(x.Plane, side.Plane) && x.Edges.TrueForAll(y => side.Plane.Distance(y[0]) <= tolerance));
                for (int i = 0; i < connected.Count; i++)
                {
                    var next = candidates.FindAll(x => x.Box.InRange(connected[i].Box, tolerance) && x.Edges.Exists(y => connected[i].Edges.Exists(z => ShareLength(y, z, tolerance))));
                    connected.AddRange(next);
                    candidates.RemoveAll(next.Contains);
                }

                remaining.RemoveAll(x => connected.Exists(y => ReferenceEquals(x.Face3D, y.Face3D)));
                side.Face3Ds.AddRange(connected.Select(x => x.Face3D));
                side.Area = connected.Sum(x => x.Area);
                if (side.Point != null)
                {
                    result.Add(side);
                }
            }

            return result;
        }

        /// <summary>True when two edges run along each other. Faces that meet in one point only are not connected.</summary>
        private static bool ShareLength(Segment3D a, Segment3D b, double tolerance)
        {
            Vector3D direction = a.Direction.Unit;
            double length = a.GetLength(), start = new Vector3D(a[0], b[0]).DotProduct(direction), end = new Vector3D(a[0], b[1]).DotProduct(direction);
            if (System.Math.Min(length, System.Math.Max(start, end)) - System.Math.Max(0, System.Math.Min(start, end)) <= tolerance)
            {
                return false;
            }

            bool Near(Point3D point3D, double along)
            {
                Vector3D offset = new Vector3D(a[0], point3D);
                return offset.DotProduct(offset) - along * along <= tolerance * tolerance;
            }

            return Near(b[0], start) && Near(b[1], end);
        }

        /// <summary>Spreads points over the side and finds what each of them was drawn as and became. Does it once.</summary>
        private static void Sample(Side side, IReadOnlyList<Face3D> drawnFace3Ds, IReadOnlyList<double> bucketSizes, IReadOnlyList<Face3D> cleanFace3Ds, IReadOnlyList<List<int>> sourceIndicesPerCleanFace, double toleranceMatch)
        {
            if (side.Points != null)
            {
                return;
            }

            side.Points = SamplePoints.On(side.Face3Ds, PointsPerSide);
            if (side.Points.Count != 0)
            {
                side.Area /= side.Points.Average(x => side.Face3Ds.Count(y => Covers(y, x)));
            }

            // The input face at each point: the nearest one; of two that coincide, the one with the smaller bucket.
            List<int> candidates = Enumerable.Range(0, drawnFace3Ds.Count).Where(i => drawnFace3Ds[i]?.GetPlane() != null && Parallel(drawnFace3Ds[i].GetPlane(), side.Plane)).ToList();
            side.Sources = side.Points.ConvertAll(point => candidates
                .Select(i => (Index: i, Distance: drawnFace3Ds[i].GetPlane().Distance(point)))
                .Where(x => x.Distance <= toleranceMatch && Covers(drawnFace3Ds[x.Index], point))
                .OrderBy(x => System.Math.Round(x.Distance, 4)).ThenBy(x => bucketSizes[x.Index]).Select(x => x.Index).DefaultIfEmpty(-1).First());

            HashSet<int> sources = new HashSet<int>(side.Sources.Where(x => x >= 0));
            side.CleanFace3Ds = Enumerable.Range(0, System.Math.Min(cleanFace3Ds.Count, sourceIndicesPerCleanFace.Count))
                .Where(i => sourceIndicesPerCleanFace[i] != null && cleanFace3Ds[i]?.GetPlane() != null && sourceIndicesPerCleanFace[i].Any(sources.Contains))
                .Select(i => cleanFace3Ds[i]).ToList();
        }

        /// <summary>The area of a side that has the other side opposite.</summary>
        private static double FacingArea(Side side, Side other)
        {
            return side.Points.Count == 0 ? 0 : side.Area * side.Points.Count(x => other.Face3Ds.Exists(y => Covers(y, x))) / side.Points.Count;
        }

        /// <summary>True when Stage A joined the side with the other one: over most of its area the clean faces of both lie on each other, and
        /// the side is no longer where it was drawn unless that is where they meet. Each place is judged by itself, because Stage A can put
        /// the parts of a divided side on different planes.</summary>
        private static bool Joined(Side side, Side other, double toleranceMatch)
        {
            return Holds(side, i =>
            {
                Point3D point = side.Points[i];
                List<Plane> own = CleanPlanes(side, side.Plane, point);
                List<Plane> opposite = CleanPlanes(other, side.Plane, point);
                return own.Exists(x => opposite.Exists(y => Coplanar(x, y, point)) && !own.Exists(y => !Coplanar(x, y, point) && y.Distance(point) <= toleranceMatch));
            });
        }

        /// <summary>The planes of the clean faces of a side that hold the point.</summary>
        private static List<Plane> CleanPlanes(Side side, Plane plane, Point3D point)
        {
            return side.CleanFace3Ds.FindAll(x => Parallel(x.GetPlane(), plane) && Covers(x, point)).ConvertAll(x => x.GetPlane());
        }

        private static bool Reaches(Side side, IReadOnlyList<double> bucketSizes, double separation)
        {
            return Holds(side, i => side.Sources[i] >= 0 && separation <= bucketSizes[side.Sources[i]] + Tolerance.MacroDistance);
        }

        private static bool Holds(Side side, System.Func<int, bool> predicate)
        {
            return side.Points.Count != 0 && Enumerable.Range(0, side.Points.Count).Count(predicate) >= SideShare * side.Points.Count;
        }

        /// <summary>True when the face holds the point, seen along its normal.</summary>
        private static bool Covers(Face3D face3D, Point3D point3D)
        {
            return face3D.Inside(face3D.GetPlane().Project(point3D), Tolerance.MacroDistance);
        }

        private static bool Coplanar(Plane a, Plane b, Point3D near)
        {
            return Parallel(a, b) && a.Distance(b.Project(near)) <= Tolerance.MacroDistance;
        }

        private static bool Parallel(Plane a, Plane b)
        {
            return System.Math.Abs(a.Normal.Unit.DotProduct(b.Normal.Unit)) > 1 - 1e-4;
        }
    }
}
