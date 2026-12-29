// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Analytical.OCCT.Solver
{
    /// <summary>
    /// Verifies the floor and ceiling of a room with a sloped roof or floor against the source panels. A level datum is one height,
    /// so <see cref="ExpectedSpaceSet"/> spans cannot describe such a room. The check is sampled: every sampled point of the cell's
    /// floor and ceiling must lie on a source floor or roof of the same slope, and no source floor or roof may cross the room.
    /// </summary>
    internal static class SlopedSpanCheck
    {
        /// <summary>Same wall/cap split as <c>LevelFrame</c>: a face is a cap up to 70 degrees from horizontal.</summary>
        private static readonly double CapNormalZ = System.Math.Sin(20.0 * (System.Math.PI / 180.0));

        /// <summary>A cell face and its source panel must have the same orientation within 5 degrees.</summary>
        private static readonly double SlopeDot = System.Math.Cos(5.0 * (System.Math.PI / 180.0));

        /// <summary>
        /// True when a level datum cannot describe the room: the cell has a sloped floor or ceiling, or the source floor or roof
        /// next above or below <paramref name="location"/> is sloped. Sloped means a height range above the level band.
        /// </summary>
        public static bool Applies(Shell shell, Point3D location, List<Face3D> sourceCaps, SpaceMatchOptions options)
        {
            return Caps(shell?.Face3Ds).Any(x => IsSloped(x, options)) || IsBesideSlope(location, sourceCaps, options);
        }

        /// <summary>True when the floor or roof next above or below <paramref name="location"/> is sloped.</summary>
        public static bool IsBesideSlope(Point3D location, List<Face3D> sourceCaps, SpaceMatchOptions options)
        {
            if (location == null || sourceCaps == null)
            {
                return false;
            }

            Face3D above = null;
            Face3D below = null;
            double aboveZ = double.MaxValue;
            double belowZ = double.MinValue;
            foreach (Face3D cap in sourceCaps)
            {
                Point3D point3D = Vertical(cap, location, options);
                if (point3D == null)
                {
                    continue;
                }

                if (point3D.Z >= location.Z && point3D.Z < aboveZ)
                {
                    above = cap;
                    aboveZ = point3D.Z;
                }
                else if (point3D.Z < location.Z && point3D.Z > belowZ)
                {
                    below = cap;
                    belowZ = point3D.Z;
                }
            }

            return (above != null && IsSloped(above, options)) || (below != null && IsSloped(below, options));
        }

        /// <summary>The floor and roof faces of the source panels.</summary>
        public static List<Face3D> SourceCaps(IEnumerable<Panel> panels)
        {
            return panels == null ? null : Caps(panels.Select(x => x?.GetFace3D()));
        }

        /// <summary>Null when the cell's floor and ceiling agree with the source panels, otherwise the reason they do not.</summary>
        public static string Failure(Shell shell, List<Face3D> sourceCaps, SpaceMatchOptions options)
        {
            List<Point3D> cellSamples = new List<Point3D>();
            foreach (Face3D face3D in Caps(shell?.Face3Ds))
            {
                Vector3D normal = face3D.GetPlane().Normal.Unit;
                foreach (Point3D point3D in Samples(face3D, options))
                {
                    if (!sourceCaps.Any(x => OnCap(x, normal, point3D, options)))
                    {
                        return string.Format("no source floor or roof at ({0:0.###},{1:0.###},{2:0.###})", point3D.X, point3D.Y, point3D.Z);
                    }

                    cellSamples.Add(point3D);
                }
            }

            if (cellSamples.Count == 0)
            {
                return "the cell has no floor or ceiling face";
            }

            foreach (Face3D cap in sourceCaps)
            {
                IEnumerable<Point3D> point3Ds = cellSamples.Select(x => Vertical(cap, x, options)).Where(x => x != null).Concat(Samples(cap, options));
                foreach (Point3D point3D in point3Ds)
                {
                    if (Inside(shell, point3D, options.LevelBand, options) && Inside(shell, point3D, -options.LevelBand, options))
                    {
                        return string.Format("a source floor or roof crosses the room at ({0:0.###},{1:0.###},{2:0.###})", point3D.X, point3D.Y, point3D.Z);
                    }
                }
            }

            return null;
        }

        private static List<Face3D> Caps(IEnumerable<Face3D> face3Ds)
        {
            return (face3Ds ?? Enumerable.Empty<Face3D>())
                .Where(x => x?.GetPlane() != null && System.Math.Abs(x.GetPlane().Normal.Unit.Z) > CapNormalZ)
                .ToList();
        }

        /// <summary>True when the height range of the face is above the level band, so one height cannot describe it.</summary>
        public static bool IsSloped(Face3D face3D, SpaceMatchOptions options)
        {
            BoundingBox3D box = face3D.GetBoundingBox();
            return box != null && box.Max.Z - box.Min.Z > options.LevelBand;
        }

        private static bool Inside(Shell shell, Point3D point3D, double offsetZ, SpaceMatchOptions options)
        {
            return shell.Inside(new Point3D(point3D.X, point3D.Y, point3D.Z + offsetZ), options.SilverSpacing, options.Tolerance);
        }

        /// <summary>The point of <paramref name="cap"/> straight above or below <paramref name="point3D"/>, or null.</summary>
        private static Point3D Vertical(Face3D cap, Point3D point3D, SpaceMatchOptions options)
        {
            Plane plane = cap.GetPlane();
            Vector3D normal = plane.Normal.Unit;
            double z = plane.Origin.Z - (normal.X * (point3D.X - plane.Origin.X) + normal.Y * (point3D.Y - plane.Origin.Y)) / normal.Z;
            Point3D result = new Point3D(point3D.X, point3D.Y, z);
            return cap.Inside(result, options.Tolerance) ? result : null;
        }

        /// <summary>True when the point lies on the cap, within the level band, and the cap has the given orientation.</summary>
        private static bool OnCap(Face3D cap, Vector3D normal, Point3D point3D, SpaceMatchOptions options)
        {
            Plane plane = cap.GetPlane();
            Vector3D capNormal = plane.Normal.Unit;
            if (System.Math.Abs(capNormal.DotProduct(normal)) < SlopeDot)
            {
                return false;
            }

            double distance = capNormal.X * (point3D.X - plane.Origin.X) + capNormal.Y * (point3D.Y - plane.Origin.Y) + capNormal.Z * (point3D.Z - plane.Origin.Z);
            if (System.Math.Abs(distance) > options.LevelBand)
            {
                return false;
            }

            Point3D projected = new Point3D(point3D.X - capNormal.X * distance, point3D.Y - capNormal.Y * distance, point3D.Z - capNormal.Z * distance);
            return cap.Inside(projected, options.Tolerance) || cap.DistanceToEdges(projected) <= options.LevelBand;
        }

        /// <summary>For each triangle of the face: its centre, and points just inside its corners and edge midpoints.</summary>
        private static IEnumerable<Point3D> Samples(Face3D face3D, SpaceMatchOptions options)
        {
            foreach (Triangle3D triangle3D in face3D.Triangulate() ?? new List<Triangle3D>())
            {
                List<Point3D> corners = triangle3D.GetPoints();
                Point3D centre = new Point3D(corners.Average(x => x.X), corners.Average(x => x.Y), corners.Average(x => x.Z));
                yield return centre;
                for (int i = 0; i < corners.Count; i++)
                {
                    yield return Towards(corners[i], centre);
                    Point3D next = corners[(i + 1) % corners.Count];
                    yield return Towards(new Point3D((corners[i].X + next.X) / 2, (corners[i].Y + next.Y) / 2, (corners[i].Z + next.Z) / 2), centre);
                }
            }
        }

        private static Point3D Towards(Point3D from, Point3D to)
        {
            return new Point3D(from.X + 0.1 * (to.X - from.X), from.Y + 0.1 * (to.Y - from.Y), from.Z + 0.1 * (to.Z - from.Z));
        }
    }
}
