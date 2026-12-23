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

        /// <summary>Stage A put its facing sides on one plane: the settings closed it on purpose.</summary>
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

        private sealed class Side
        {
            internal Plane Plane { get; set; }
            internal double Area { get; set; }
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
            List<Face3D> face3Ds = (cell?.Shell?.Face3Ds ?? new List<Face3D>()).Where(x => x != null && x.IsValid() && x.GetPlane() != null).ToList();
            List<(Plane Plane, Point3D Point, double Area)> faces = face3Ds.ConvertAll(x => (x.GetPlane(), x.GetInternalPoint3D(), x.GetArea()));
            Side[] sides = new Side[face3Ds.Count];

            Side GetSide(int index)
            {
                return sides[index] = sides[index] ?? CreateSide(face3Ds[index], drawnFace3Ds, bucketSizes, cleanFace3Ds, sourceIndicesPerCleanFace, toleranceMatch);
            }

            CaptureEvidence result = CaptureEvidence.None;
            for (int i = 0; i < faces.Count; i++)
            {
                for (int j = i + 1; j < faces.Count; j++)
                {
                    if (faces[i].Point == null || faces[j].Point == null || !Parallel(faces[i].Plane, faces[j].Plane))
                    {
                        continue;
                    }

                    // Two facing sides that enclose most of the volume between them.
                    double separation = faces[j].Plane.Distance(faces[i].Point);
                    double area = System.Math.Min(faces[i].Area, faces[j].Area);
                    if (separation <= Tolerance.MacroDistance || separation * area < 0.5 * cell.Volume)
                    {
                        continue;
                    }

                    Side a = GetSide(i);
                    Side b = GetSide(j);
                    if (a.CleanFace3Ds.Concat(b.CleanFace3Ds).Any(x => IsOn(a, x.GetPlane(), toleranceMatch) && IsOn(b, x.GetPlane(), toleranceMatch)))
                    {
                        return CaptureEvidence.Consolidated;
                    }

                    if (separation <= NarrowRatio * System.Math.Sqrt(area) && Reaches(a, bucketSizes, separation) && Reaches(b, bucketSizes, separation))
                    {
                        result = CaptureEvidence.WithinReach;
                    }
                }
            }

            return result;
        }

        private static Side CreateSide(Face3D face3D, IReadOnlyList<Face3D> drawnFace3Ds, IReadOnlyList<double> bucketSizes, IReadOnlyList<Face3D> cleanFace3Ds, IReadOnlyList<List<int>> sourceIndicesPerCleanFace, double toleranceMatch)
        {
            Side result = new Side { Plane = face3D.GetPlane(), Area = face3D.GetArea(), Points = SamplePoints.On(face3D, PointsPerSide) };

            // The input face at each point: the nearest one; of two that coincide, the one with the smaller bucket.
            List<int> candidates = Enumerable.Range(0, drawnFace3Ds.Count).Where(i => drawnFace3Ds[i]?.GetPlane() != null && Parallel(drawnFace3Ds[i].GetPlane(), result.Plane)).ToList();
            result.Sources = result.Points.ConvertAll(point => candidates
                .Select(i => (Index: i, Distance: drawnFace3Ds[i].GetPlane().Distance(point)))
                .Where(x => x.Distance <= toleranceMatch && Covers(drawnFace3Ds[x.Index], point))
                .OrderBy(x => System.Math.Round(x.Distance, 4)).ThenBy(x => bucketSizes[x.Index]).Select(x => x.Index).DefaultIfEmpty(-1).First());

            HashSet<int> sources = new HashSet<int>(result.Sources.Where(x => x >= 0));
            result.CleanFace3Ds = Enumerable.Range(0, System.Math.Min(cleanFace3Ds.Count, sourceIndicesPerCleanFace.Count))
                .Where(i => sourceIndicesPerCleanFace[i] != null && cleanFace3Ds[i]?.GetPlane() != null && sourceIndicesPerCleanFace[i].Any(sources.Contains))
                .Select(i => cleanFace3Ds[i]).ToList();
            return result;
        }

        /// <summary>True when Stage A left the side on the plane and nowhere else: its own faces cover it there, and not where it was
        /// drawn when that is another plane.</summary>
        private static bool IsOn(Side side, Plane plane, double toleranceMatch)
        {
            if (side.Points.Count == 0 || !Parallel(side.Plane, plane))
            {
                return false;
            }

            List<Face3D> on = side.CleanFace3Ds.FindAll(x => Coplanar(x.GetPlane(), plane, side.Points[0]));
            if (!Holds(side, i => on.Any(x => Covers(x, side.Points[i]))))
            {
                return false;
            }

            List<Face3D> asDrawn = side.CleanFace3Ds.FindAll(x => !on.Contains(x) && Parallel(x.GetPlane(), plane));
            return Holds(side, i => !asDrawn.Any(x => x.GetPlane().Distance(side.Points[i]) <= toleranceMatch && Covers(x, side.Points[i])));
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
