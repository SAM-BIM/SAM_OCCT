// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Operation.Buffer;
using SAM.Core.OCCT;
using SAM.Geometry.Planar;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Decides which loops in a floor or roof stay open. The geometry alone cannot tell a stair, shaft or atrium from a gap the
    /// source left between two slab pieces. What an Air panel on that level covers is a declared opening and always stays. Every
    /// other part is closed only when it is no wider than the limit the caller sets (see <see cref="Width"/>); wider parts stay
    /// open. Each part closed, or kept without an Air panel, gets a Warning with its size and place.
    /// </summary>
    internal sealed class CapOpenings
    {
        /// <summary>Loops and strips narrower than this (m) are modelling noise: closed, but without a Warning each.</summary>
        private const double MinWidth = Core.Tolerance.MacroDistance;

        /// <summary>The limit that closes every undeclared opening: the behaviour before the limit existed.</summary>
        internal const double NoLimit = double.PositiveInfinity;


        /// <summary>How the clean stage starts the message for a closed gap (<see cref="SolverDiagnostic.ToString"/>).</summary>
        private const string CleanClosure = "/Gap/Warning] Closed a ";
        private const string GapClosed = "SAM_OCCT_EXTEND3D_SLAB_GAP_CLOSED";
        private const string Undeclared = "SAM_OCCT_EXTEND3D_OPENING_UNDECLARED";
        private const string Declared = "SAM_OCCT_EXTEND3D_OPENING_KEPT";

        /// <summary>What to do when a closed gap was a real opening.</summary>
        internal const string Advice = "If it is a real opening, such as a stair or shaft, keep it with an Air panel or a smaller closeGapsUpTo_ in Clean3D and Extend3D.";

        /// <summary>No declared openings and no limit: every loop is a gap.</summary>
        internal static readonly CapOpenings None = new CapOpenings(null, 0);

        private readonly List<Face3D> face3Ds;
        private readonly double band;
        private readonly double closeGapsUpTo;
        private readonly Transform3D toWorld;

        /// <param name="face3Ds">The declared openings (Air panel faces); vertical ones never match a cap.</param>
        /// <param name="bucketBetweenLevels">The level band of the solve; never less than <see cref="LevelFrame.DEFAULT_ElevationBand"/>.</param>
        /// <param name="closeGapsUpTo">The widest undeclared opening to close (m, see <see cref="Width"/>). 0 keeps them all;
        /// <see cref="NoLimit"/> closes them all.</param>
        /// <param name="toWorld">Set when the caps are conditioned in a rotated frame: brings reported points back.</param>
        internal CapOpenings(IEnumerable<Face3D> face3Ds, double bucketBetweenLevels, double closeGapsUpTo = NoLimit, Transform3D toWorld = null)
        {
            this.face3Ds = face3Ds?.Where(x => x != null && x.IsValid()).ToList() ?? new List<Face3D>();
            band = System.Math.Max(LevelFrame.DEFAULT_ElevationBand, bucketBetweenLevels);
            this.closeGapsUpTo = closeGapsUpTo;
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

        /// <summary>True when some of the loop stays open: a declared opening overlaps it, or it is wider than the limit.</summary>
        internal bool Keeps(Plane plane, IClosed2D loop)
        {
            NetTopologySuite.Geometries.Geometry region = Region(loop);
            return !IsNarrow(region) && (!Kept(plane, region).IsEmpty || !Closes(region));
        }

        /// <summary>The size and place of a loop for a message; null when it is too narrow to report.</summary>
        internal string Describe(Plane plane, IClosed2D loop)
        {
            NetTopologySuite.Geometries.Geometry region = Region(loop);
            return IsNarrow(region) ? null : Describe(plane, region, "gap");
        }

        /// <summary>True for a line, from any stage, that reports a closed gap.</summary>
        internal static bool IsClosure(string line) => line != null && (line.StartsWith(GapClosed) || line.Contains(CleanClosure));

        /// <summary>True for a line about an opening of a floor or roof written by <see cref="Settle"/>.</summary>
        internal static bool IsOpeningLine(string line) => line != null && new[] { GapClosed, Undeclared, Declared }.Any(x => line.StartsWith(x));

        /// <summary>
        /// Splits the loops of a cap into the openings to keep and the gaps to close. Where an Air panel covers part of a loop, the
        /// limit applies to each connected piece it leaves uncovered. A loop that stays open as a whole is returned as supplied.
        /// </summary>
        /// <param name="lines">One line per opening or gap worth reporting, with its severity.</param>
        internal List<IClosed2D> Settle(Plane plane, IEnumerable<IClosed2D> loops, out List<KeyValuePair<string, OcctDiagnosticSeverity>> lines)
        {
            List<IClosed2D> result = new List<IClosed2D>();
            lines = new List<KeyValuePair<string, OcctDiagnosticSeverity>>();
            int collapsed = 0;
            foreach (IClosed2D loop in loops)
            {
                NetTopologySuite.Geometries.Geometry region = Region(loop);
                if (IsNarrow(region))
                {
                    collapsed++;
                    continue;
                }

                NetTopologySuite.Geometries.Geometry kept = Kept(plane, region);
                bool declared = !kept.IsEmpty;
                string beside = declared ? " beside an Air panel" : string.Empty;
                List<NetTopologySuite.Geometries.Geometry> closed = declared
                    ? Polygons(region.Difference(kept)).ConvertAll(x => (NetTopologySuite.Geometries.Geometry)x)
                    : new List<NetTopologySuite.Geometries.Geometry> { region };
                List<NetTopologySuite.Geometries.Geometry> open = closed.FindAll(x => !Closes(x));
                closed.RemoveAll(open.Contains);

                if (closed.Count == 0 && open.Count != 0)
                {
                    result.Add(loop);
                }
                else
                {
                    List<Polygon> polygons = Polygons(open.Count == 0 ? kept : closed.Aggregate(region, (x, y) => x.Difference(y))).ConvertAll(x => new Polygon((LinearRing)x.ExteriorRing));
                    result.AddRange(polygons.Select(x => (IClosed2D)((LinearRing)x.ExteriorRing).ToSAM(Core.Tolerance.MicroDistance)));

                    // A closed piece surrounded by the opening would be an island: a face cannot carry it, so it is open too.
                    List<NetTopologySuite.Geometries.Geometry> islands = closed.FindAll(x => polygons.Any(y => y.Contains(x.InteriorPoint)));
                    closed.RemoveAll(islands.Contains);
                    open.AddRange(islands);
                }

                if (declared)
                {
                    lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(CultureInfo.InvariantCulture,
                        "{0}: Kept a {1:0.###} m2 opening at {2}: an Air panel covers it.", Declared, kept.Area, At(plane, kept)), OcctDiagnosticSeverity.Info));
                }

                foreach (NetTopologySuite.Geometries.Geometry geometry in open)
                {
                    lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(
                        "{0}: Kept {1}{2} in a floor or roof. No Air panel covers it, so it joins the spaces on both sides. Cover it with an Air panel to keep them apart, or close it with a closeGapsUpTo_ of at least its width.",
                        Undeclared, Describe(plane, geometry, "opening"), beside), OcctDiagnosticSeverity.Warning));
                }

                foreach (NetTopologySuite.Geometries.Geometry geometry in closed)
                {
                    lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(
                        "{0}: Closed {1}{2} of a floor or roof. {3}", GapClosed, Describe(plane, geometry, "gap"), beside, Advice), OcctDiagnosticSeverity.Warning));
                }
            }

            if (collapsed != 0)
            {
                lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(CultureInfo.InvariantCulture,
                    "SAM_OCCT_EXTEND3D_COLLAPSED_LOOP: Closed {0} loop(s) in a floor or roof narrower than {1} m.", collapsed, MinWidth), OcctDiagnosticSeverity.Info));
            }

            return result;
        }

        /// <summary>
        /// The width of an opening of any shape (m): the diameter of the largest circle that fits inside it. A rectangle or a strip
        /// has its short side, a round shaft its diameter. An irregular opening counts at its widest place, not its average: a 0.17 m
        /// strip with a 1 m bulge is 1 m wide, and the bend of an L-shaped strip counts up to 17 % more than its legs. Found by
        /// shrinking the outline until nothing is left, to <see cref="Core.Tolerance.Distance"/>.
        /// </summary>
        internal static double Width(NetTopologySuite.Geometries.Geometry geometry)
        {
            BufferParameters parameters = new BufferParameters(32) { SimplifyFactor = 0 };
            double low = 0;
            double high = 2 * System.Math.Sqrt(geometry.Area / System.Math.PI); // no circle inside can be larger than the opening
            while (high - low > Core.Tolerance.Distance)
            {
                double width = (low + high) / 2;
                if (BufferOp.Buffer(geometry, -width / 2, parameters).IsEmpty)
                {
                    high = width;
                }
                else
                {
                    low = width;
                }
            }

            return high;
        }

        private bool Closes(NetTopologySuite.Geometries.Geometry geometry) =>
            double.IsPositiveInfinity(closeGapsUpTo) || Width(geometry) <= closeGapsUpTo + Core.Tolerance.Distance;

        private string Describe(Plane plane, NetTopologySuite.Geometries.Geometry geometry, string name) =>
            string.Format(CultureInfo.InvariantCulture, "a {0:0.###} m2 {1}, {2:0.###} m wide, at {3}", geometry.Area, name, Width(geometry), At(plane, geometry));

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
