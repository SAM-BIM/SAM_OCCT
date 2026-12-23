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
        /// <summary>Its facing sides are farther apart than the settings reach.</summary>
        None,

        /// <summary>Its facing sides are no farther apart than their own bucket size, but Stage A did not join them. A cavity, a shaft
        /// and a small room all look like this.</summary>
        WithinReach,

        /// <summary>Stage A put its facing sides on one plane: the settings closed it on purpose.</summary>
        Consolidated
    }

    /// <summary>Tells a volume that the capture settings closed from one that was lost. Reads geometry only.</summary>
    internal static class DrawnVolumeCapture
    {
        /// <param name="cell">A cell of the input as drawn.</param>
        /// <param name="drawnFace3Ds">The input faces.</param>
        /// <param name="bucketSizes">The bucket size of each input face.</param>
        /// <param name="cleanFace3Ds">The faces after Stage A.</param>
        /// <param name="sourceIndicesPerCleanFace">For each clean face, the input faces in it.</param>
        /// <param name="toleranceMatch">How far a cell face may lie from the input face it was drawn as (the sewing tolerance).</param>
        internal static CaptureEvidence Evidence(SolverCell cell, IReadOnlyList<Face3D> drawnFace3Ds, IReadOnlyList<double> bucketSizes, IReadOnlyList<Face3D> cleanFace3Ds, IReadOnlyList<List<int>> sourceIndicesPerCleanFace, double toleranceMatch)
        {
            List<(Plane Plane, Point3D Point, double Area)> sides = (cell?.Shell?.Face3Ds ?? new List<Face3D>())
                .Where(x => x != null && x.IsValid()).Select(x => (x.GetPlane(), x.GetInternalPoint3D(), x.GetArea()))
                .Where(x => x.Item1 != null && x.Item2 != null).ToList();
            List<int>[] sources = new List<int>[sides.Count];

            // The input faces a side was drawn as.
            List<int> Sources(int index)
            {
                (Plane plane, Point3D point, double _) = sides[index];
                return sources[index] = sources[index] ?? Enumerable.Range(0, drawnFace3Ds.Count).Where(i =>
                {
                    Plane drawnPlane = drawnFace3Ds[i]?.GetPlane();
                    return drawnPlane != null && Parallel(drawnPlane, plane) && drawnPlane.Distance(point) <= toleranceMatch
                        && drawnFace3Ds[i].Inside(drawnPlane.Project(point), Tolerance.MacroDistance);
                }).ToList();
            }

            List<Plane> CleanPlanes(int index)
            {
                return Enumerable.Range(0, System.Math.Min(cleanFace3Ds.Count, sourceIndicesPerCleanFace.Count))
                    .Where(i => sourceIndicesPerCleanFace[i] != null && sourceIndicesPerCleanFace[i].Intersect(Sources(index)).Any())
                    .Select(i => cleanFace3Ds[i]?.GetPlane()).Where(x => x != null).ToList();
            }

            CaptureEvidence result = CaptureEvidence.None;
            for (int i = 0; i < sides.Count; i++)
            {
                for (int j = i + 1; j < sides.Count; j++)
                {
                    // Two facing sides that enclose most of the volume between them.
                    double separation = sides[j].Plane.Distance(sides[i].Point);
                    if (!Parallel(sides[i].Plane, sides[j].Plane) || separation <= Tolerance.MacroDistance
                        || separation * System.Math.Min(sides[i].Area, sides[j].Area) < 0.5 * cell.Volume)
                    {
                        continue;
                    }

                    List<Plane> opposite = CleanPlanes(j);
                    if (CleanPlanes(i).Any(x => opposite.Any(y => Parallel(x, y) && y.Distance(x.Project(sides[i].Point)) <= Tolerance.MacroDistance)))
                    {
                        return CaptureEvidence.Consolidated;
                    }

                    if (Sources(i).Concat(Sources(j)).Any(x => x < bucketSizes.Count && separation <= bucketSizes[x] + Tolerance.MacroDistance))
                    {
                        result = CaptureEvidence.WithinReach;
                    }
                }
            }

            return result;
        }

        private static bool Parallel(Plane a, Plane b)
        {
            return System.Math.Abs(a.Normal.Unit.DotProduct(b.Normal.Unit)) > 1 - 1e-4;
        }
    }
}
