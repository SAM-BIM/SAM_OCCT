// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;
using SAM.Core.OCCT;
using SAM.Geometry.Planar;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Decides which loops in a floor or roof are real openings. The geometry alone cannot tell a stair from a gap the source
    /// left between two slab pieces, so an opening is real only where the input declares it with an Air panel lying on that
    /// level. Everything else is a gap and is closed, each one with a Warning, before the cap grows.
    /// </summary>
    internal sealed class CapOpenings
    {
        /// <summary>Loops and strips narrower than this (m) are modelling noise: closed, but without a Warning each.</summary>
        private const double MinWidth = Core.Tolerance.MacroDistance;

        /// <summary>What to do when a closed gap was a real opening.</summary>
        internal const string Advice = "If it is a real opening, such as a stair or shaft, cover it with an Air panel.";

        /// <summary>No declared openings: every loop is a gap.</summary>
        internal static readonly CapOpenings None = new CapOpenings(null, 0);

        private readonly List<Face3D> face3Ds;
        private readonly double band;
        private readonly Transform3D toWorld;

        /// <param name="face3Ds">The declared openings (Air panel faces); vertical ones never match a cap.</param>
        /// <param name="bucketBetweenLevels">The level band of the solve; never less than <see cref="LevelFrame.DEFAULT_ElevationBand"/>.</param>
        /// <param name="toWorld">Set when the caps are conditioned in a rotated frame: brings reported points back.</param>
        internal CapOpenings(IEnumerable<Face3D> face3Ds, double bucketBetweenLevels, Transform3D toWorld = null)
        {
            this.face3Ds = face3Ds?.Where(x => x != null && x.IsValid()).ToList() ?? new List<Face3D>();
            band = System.Math.Max(LevelFrame.DEFAULT_ElevationBand, bucketBetweenLevels);
            this.toWorld = toWorld;
        }

        /// <summary>
        /// The face moved onto the cap it lies over (same level and overlapping outline), so that an Air panel shares the plane of
        /// the slab opening it closes. The nearest cap wins. Returned unchanged when no cap qualifies or it is already on the plane.
        /// </summary>
        internal static Face3D Align(Face3D opening, IEnumerable<Face3D> caps, double bucketBetweenLevels)
        {
            CapOpenings capOpenings = new CapOpenings(new[] { opening }, bucketBetweenLevels);
            Plane plane = caps?
                .Where(x => x != null && x.IsValid())
                .Select(x => new { Face3D = x, Plane = x.GetPlane() })
                .Where(x => capOpenings.OnLevel(x.Plane, opening))
                .OrderBy(x => Offset(x.Plane, opening))
                .FirstOrDefault(x => Overlaps(x.Plane, x.Face3D, opening))?.Plane;

            if (plane == null || Offset(plane, opening) <= Core.Tolerance.Distance)
            {
                return opening;
            }

            Face3D result = Face3D.Create(new[] { opening.GetExternalEdge3D() }
                .Concat(opening.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>())
                .Select(x => (IClosedPlanar3D)new Polygon3D(plane, ((ISegmentable3D)x).GetPoints().ConvertAll(y => plane.Convert(plane.Project(y)))))
                .ToList());
            return result != null && result.IsValid() ? result : opening;
        }

        /// <summary>True when a declared opening overlaps the loop.</summary>
        internal bool Declares(Plane plane, IClosed2D loop)
        {
            return !IsNarrow(Kept(plane, Region(loop)));
        }

        /// <summary>The area and position of a loop for a message; null when it is too narrow to report.</summary>
        internal string Describe(Plane plane, IClosed2D loop)
        {
            NetTopologySuite.Geometries.Geometry region = Region(loop);
            return IsNarrow(region) ? null : string.Format(CultureInfo.InvariantCulture, "a {0:0.###} m2 gap at {1}", region.Area, At(plane, region));
        }

        /// <summary>
        /// Splits the loops of a cap into the openings to keep - only the part a declared opening covers - and the gaps to close.
        /// </summary>
        /// <param name="lines">One line per loop worth reporting, with its severity.</param>
        internal List<IClosed2D> Settle(Plane plane, IEnumerable<IClosed2D> loops, out List<KeyValuePair<string, OcctDiagnosticSeverity>> lines)
        {
            List<IClosed2D> result = new List<IClosed2D>();
            lines = new List<KeyValuePair<string, OcctDiagnosticSeverity>>();
            int collapsed = 0;
            foreach (IClosed2D loop in loops)
            {
                NetTopologySuite.Geometries.Geometry region = Region(loop);
                NetTopologySuite.Geometries.Geometry kept = Kept(plane, region);
                List<Polygon> polygons = Polygons(kept);
                result.AddRange(polygons.Select(x => (IClosed2D)((LinearRing)x.ExteriorRing).ToSAM(Core.Tolerance.MicroDistance)));

                NetTopologySuite.Geometries.Geometry closed = polygons.Count == 0 ? region : region.Difference(kept);
                if (polygons.Count != 0)
                {
                    lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(CultureInfo.InvariantCulture,
                        "SAM_OCCT_EXTEND3D_OPENING_KEPT: Kept a {0:0.###} m2 opening at {1}: an Air panel covers it. {2:0.###} m2 of gap around it was closed.",
                        kept.Area, At(plane, kept), closed.Area), OcctDiagnosticSeverity.Info));
                }
                else if (Describe(plane, loop) is string gap)
                {
                    lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(
                        string.Format("SAM_OCCT_EXTEND3D_SLAB_GAP_CLOSED: Closed {0} of a floor or roof. {1}", gap, Advice), OcctDiagnosticSeverity.Warning));
                }
                else
                {
                    collapsed++;
                }
            }

            if (collapsed != 0)
            {
                lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(CultureInfo.InvariantCulture,
                    "SAM_OCCT_EXTEND3D_COLLAPSED_LOOP: Closed {0} loop(s) in a floor or roof narrower than {1} m.", collapsed, MinWidth), OcctDiagnosticSeverity.Info));
            }

            return result;
        }

        private NetTopologySuite.Geometries.Geometry Kept(Plane plane, NetTopologySuite.Geometries.Geometry region)
        {
            NetTopologySuite.Geometries.Geometry covered = null;
            foreach (Face3D face3D in face3Ds.Where(x => OnLevel(plane, x)))
            {
                NetTopologySuite.Geometries.Geometry footprint = Footprint(plane, face3D);
                covered = covered == null ? footprint : covered.Union(footprint);
            }

            List<Polygon> polygons = Polygons(covered?.Intersection(region));
            return region.Factory.CreateMultiPolygon(polygons.ToArray());
        }

        private bool OnLevel(Plane plane, Face3D face3D)
        {
            Plane plane_Temp = face3D.GetPlane();
            return System.Math.Abs(plane.Normal.Unit.DotProduct(plane_Temp.Normal.Unit)) >= System.Math.Cos(LevelFrame.DEFAULT_NormalConeTolerance)
                && Offset(plane, face3D) <= band + Core.Tolerance.Distance;
        }

        private static double Offset(Plane plane, Face3D face3D) =>
            ((ISegmentable3D)face3D.GetExternalEdge3D()).GetPoints().Max(x => plane.Project(x).Distance(x));

        private static bool Overlaps(Plane plane, Face3D cap, Face3D opening) =>
            !IsNarrow(Footprint(plane, new Face3D(cap.GetExternalEdge3D())).Intersection(Footprint(plane, opening)));

        private static NetTopologySuite.Geometries.Geometry Footprint(Plane plane, Face3D face3D) =>
            Region(new Polygon2D(((ISegmentable3D)face3D.GetExternalEdge3D()).GetPoints().ConvertAll(x => plane.Convert(plane.Project(x)))));

        private static NetTopologySuite.Geometries.Geometry Region(IClosed2D loop) =>
            GeometryFixer.Fix(new Polygon(loop.ToNTS(Core.Tolerance.MicroDistance)));

        /// <summary>The parts at least <see cref="MinWidth"/> wide.</summary>
        private static List<Polygon> Polygons(NetTopologySuite.Geometries.Geometry geometry) =>
            geometry == null ? new List<Polygon>() : Enumerable.Range(0, geometry.NumGeometries).Select(geometry.GetGeometryN).OfType<Polygon>().Where(x => !IsNarrow(x)).ToList();

        /// <summary>True when nothing of the geometry is <see cref="MinWidth"/> wide.</summary>
        private static bool IsNarrow(NetTopologySuite.Geometries.Geometry geometry) => geometry.Buffer(-MinWidth / 2).IsEmpty;

        private string At(Plane plane, NetTopologySuite.Geometries.Geometry geometry)
        {
            Point3D point3D = plane.Convert(geometry.InteriorPoint.Coordinate.ToSAM());
            point3D = toWorld == null ? point3D : point3D.Transform(toWorld);
            return string.Format(CultureInfo.InvariantCulture, "({0:0.##}, {1:0.##}, {2:0.##})", point3D.X, point3D.Y, point3D.Z);
        }
    }
}
