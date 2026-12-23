// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Points spread evenly through a volume or over a face. Their share in a part estimates the size of that part. The box that is
    /// filled follows the largest face, not the world axes, so turning a model does not change how well its volumes are covered. The
    /// points are a low-discrepancy sequence: no two share a coordinate, so they cannot all fall on one plane as those of a grid can.
    /// </summary>
    internal static class SamplePoints
    {
        /// <summary>Up to <paramref name="count"/> points inside the shell. Fewer when the shell fills little of its box.</summary>
        /// <param name="centre">The centre of the box; it may be outside the shell. Null when the shell has no box.</param>
        internal static List<Point3D> Inside(Shell shell, int count, out Point3D centre)
        {
            return Spread(shell?.Face3Ds, count, x => shell.Inside(x) ? x : null, out centre);
        }

        /// <summary>Up to <paramref name="count"/> points on faces that form one side, none in an opening. Every part of the side gets
        /// points by its area, however the side is divided, and a part that two faces cover counts once.</summary>
        internal static List<Point3D> On(IReadOnlyList<Face3D> face3Ds, int count)
        {
            return Spread(face3Ds, count, x => face3Ds.Select(y => (Face3D: y, Point: y.GetPlane().Project(x))).FirstOrDefault(y => y.Face3D.Inside(y.Point, Tolerance.MacroDistance)).Point, out _);
        }

        /// <param name="keep">Gives the point to use for a point of the box; null when there is none.</param>
        private static List<Point3D> Spread(IEnumerable<Face3D> face3Ds, int count, Func<Point3D, Point3D> keep, out Point3D centre)
        {
            centre = null;
            List<Point3D> result = new List<Point3D>();

            List<Face3D> valid = (face3Ds ?? Enumerable.Empty<Face3D>()).Where(x => x != null && x.IsValid() && x.GetPlane() != null).ToList();
            List<Segment3D> edges = valid.SelectMany(Edges).ToList();
            if (edges.Count == 0)
            {
                return result;
            }

            // Equal faces and edges are ordered by direction, not by their place in the list.
            Vector3D w = Largest(valid.Select(x => (x.GetPlane().Normal, x.GetArea())));
            if (w == null)
            {
                return result;
            }

            // The longest edge can belong to a face that is only nearly parallel to the largest one, such as the floor below a shallow
            // roof. Its direction is put into the plane, because axes that are not square to each other move every point by the skew
            // times its distance from the origin. The origin is near the volume, so its place in the world does not matter either.
            Plane plane = new Plane(new BoundingBox3D(edges.SelectMany(x => new[] { x[0], x[1] })).GetCentroid(), w);
            Vector3D u = Largest(valid.Where(x => System.Math.Abs(x.GetPlane().Normal.Unit.DotProduct(w)) > 1 - 1e-6).SelectMany(Edges).Select(x => (plane.Project(x.Direction.Unit), x.GetLength()))) ?? plane.AxisX;
            Vector3D[] axes = { u, w.CrossProduct(u).Unit, w };
            Point3D origin = plane.Origin;

            double[] min = new double[3], size = new double[3];
            for (int i = 0; i < 3; i++)
            {
                List<double> values = edges.SelectMany(x => new[] { x[0], x[1] }).Select(x => new Vector3D(origin, x).DotProduct(axes[i])).ToList();
                min[i] = values.Min();
                size[i] = values.Max() - min[i];
            }

            Point3D At(double a, double b, double c)
            {
                double[] t = { min[0] + a * size[0], min[1] + b * size[1], min[2] + c * size[2] };
                return new Point3D(
                    origin.X + t[0] * axes[0].X + t[1] * axes[1].X + t[2] * axes[2].X,
                    origin.Y + t[0] * axes[0].Y + t[1] * axes[1].Y + t[2] * axes[2].Y,
                    origin.Z + t[0] * axes[0].Z + t[1] * axes[1].Z + t[2] * axes[2].Z);
            }

            centre = At(0.5, 0.5, 0.5);

            // The additive recurrence on the generalised golden ratio. 1.2207 is the real root of x^4 = x + 1.
            const double root = 1.2207440846057596;
            for (int n = 1; n <= 10 * count && result.Count < count; n++)
            {
                Point3D point3D = keep(At(Fraction(n / root), Fraction(n / (root * root)), Fraction(n / (root * root * root))));
                if (point3D != null)
                {
                    result.Add(point3D);
                }
            }

            return result;
        }

        private static double Fraction(double value)
        {
            return (0.5 + value) % 1;
        }

        private static IEnumerable<Segment3D> Edges(Face3D face3D)
        {
            return Segments(face3D.GetExternalEdge3D());
        }

        internal static IEnumerable<Segment3D> Segments(IClosedPlanar3D loop)
        {
            return ((loop as ISegmentable3D)?.GetSegments() ?? new List<Segment3D>()).Where(x => x != null && x.GetLength() > Tolerance.Distance);
        }

        /// <summary>The direction with the largest size, as a unit vector with a positive first component; null when no value has a
        /// direction.</summary>
        private static Vector3D Largest(IEnumerable<(Vector3D Direction, double Size)> values)
        {
            return values.Where(x => x.Direction != null && x.Direction.Length > Tolerance.MacroDistance).Select(x =>
            {
                Vector3D unit = x.Direction.Unit;
                double first = new[] { unit.X, unit.Y, unit.Z }.First(y => System.Math.Abs(y) > 1e-3);
                return (Unit: first < 0 ? unit.GetNegated() : unit, x.Size);
            }).OrderByDescending(x => System.Math.Round(x.Size, 3)).ThenByDescending(x => System.Math.Round(x.Unit.X, 3)).ThenByDescending(x => System.Math.Round(x.Unit.Y, 3))
                .ThenByDescending(x => System.Math.Round(x.Unit.Z, 3)).FirstOrDefault().Unit;
        }
    }
}
