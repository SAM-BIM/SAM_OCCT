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
        /// <summary>A whole loop narrower than this (m) is modelling noise: closed, but without a Warning. What an Air panel leaves
        /// uncovered of a wider loop is not noise, however narrow: the limit decides.</summary>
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

        /// <summary>What to do about an opening that stays open because it is wider than the limit.</summary>
        private const string CloseAdvice = "Cover it with an Air panel to keep them apart, or close it with a closeGapsUpTo_ of at least its width.";

        /// <summary>What to do about an opening that stays open because the caps do not grow, whatever the limit.</summary>
        private const string CloseAdviceWithoutGrowth = "Cover it with an Air panel to keep them apart. closeGapsUpTo_ was not applied here because fillMargin_ is 0: to close it, set fillMargin_ above 0 and closeGapsUpTo_ to at least its width.";

        /// <summary>No declared openings and no limit: every loop is a gap.</summary>
        internal static readonly CapOpenings None = new CapOpenings(null, 0);

        private readonly List<Face3D> face3Ds;
        private readonly double band;
        private readonly double closeGapsUpTo;
        private readonly Transform3D toWorld;

        /// <summary>The axis that tells a floor or roof from a wall; null leaves it to the caller.</summary>
        internal Vector3D Up { get; }

        /// <param name="face3Ds">The declared openings (Air panel faces); vertical ones never match a cap.</param>
        /// <param name="bucketBetweenLevels">The level band of the solve; never less than <see cref="LevelFrame.DEFAULT_ElevationBand"/>.</param>
        /// <param name="closeGapsUpTo">The widest undeclared opening to close (m, see <see cref="Width"/>). 0 keeps them all;
        /// <see cref="NoLimit"/> closes them all.</param>
        /// <param name="toWorld">Set when the caps are conditioned in a rotated frame: brings reported points back.</param>
        /// <param name="up">See <see cref="Up"/>.</param>
        internal CapOpenings(IEnumerable<Face3D> face3Ds, double bucketBetweenLevels, double closeGapsUpTo = NoLimit, Transform3D toWorld = null, Vector3D up = null)
        {
            this.face3Ds = face3Ds?.Where(x => x != null && x.IsValid()).ToList() ?? new List<Face3D>();
            band = System.Math.Max(LevelFrame.DEFAULT_ElevationBand, bucketBetweenLevels);
            this.closeGapsUpTo = closeGapsUpTo;
            this.toWorld = toWorld;
            Up = up;
        }

        /// <summary>
        /// The face moved onto the cap it lies over (same level and overlapping outline), so that an Air panel shares the plane of
        /// the slab opening it closes. The nearest cap wins. Returned unchanged when no cap qualifies or it is already on the plane.
        /// </summary>
        /// <param name="face3Ds">The faces of the stage; its walls (<see cref="SnappedPanel.IsVertical(double, Vector3D)"/>) are skipped.</param>
        /// <param name="up">The up axis of the level; null is world Z.</param>
        internal static Face3D Align(Face3D opening, IEnumerable<Face3D> face3Ds, double bucketBetweenLevels, Vector3D up)
        {
            CapOpenings capOpenings = new CapOpenings(new[] { opening }, bucketBetweenLevels);
            Plane plane = face3Ds?
                .Where(x => x != null && x.IsValid() && !new SnappedPanel(0, x, 0, 0, 0).IsVertical(LevelFrame.DEFAULT_VerticalAngleTolerance, up))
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

        /// <summary>
        /// As <see cref="Settle"/>, for the loops a floor or roof was supplied with: the clean stage reports only what it closes,
        /// and the openings that stay are reported where the caps grow.
        /// </summary>
        /// <param name="gaps">The size and place of each part closed.</param>
        internal List<IClosed2D> Close(Plane plane, IEnumerable<IClosed2D> loops, out List<string> gaps)
        {
            List<IClosed2D> result = new List<IClosed2D>();
            gaps = new List<string>();
            foreach (IClosed2D loop in loops)
            {
                if (Split(plane, loop, result, out NetTopologySuite.Geometries.Geometry kept, out _, out List<NetTopologySuite.Geometries.Geometry> closed))
                {
                    gaps.AddRange(closed.ConvertAll(x => Describe(plane, x, "gap", !kept.IsEmpty)));
                }
            }

            return result;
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
                if (!Split(plane, loop, result, out NetTopologySuite.Geometries.Geometry kept, out List<NetTopologySuite.Geometries.Geometry> open, out List<NetTopologySuite.Geometries.Geometry> closed))
                {
                    collapsed++;
                    continue;
                }

                bool declared = !kept.IsEmpty;
                AddOpen(lines, plane, kept, open, CloseAdvice);
                foreach (NetTopologySuite.Geometries.Geometry geometry in closed)
                {
                    lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(
                        "{0}: Closed {1} of a floor or roof. {2}", GapClosed, Describe(plane, geometry, "gap", declared), Advice), OcctDiagnosticSeverity.Warning));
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
        /// The lines of <see cref="Settle"/> for a cap that does not grow: its loops all stay as they are, so what no Air panel
        /// covers is open whatever the limit is.
        /// </summary>
        internal List<KeyValuePair<string, OcctDiagnosticSeverity>> Report(Plane plane, IEnumerable<IClosed2D> loops)
        {
            List<KeyValuePair<string, OcctDiagnosticSeverity>> result = new List<KeyValuePair<string, OcctDiagnosticSeverity>>();
            foreach (NetTopologySuite.Geometries.Geometry region in loops.Select(Region).Where(x => !x.IsEmpty))
            {
                NetTopologySuite.Geometries.Geometry kept = Kept(plane, region);
                AddOpen(result, plane, kept, Uncovered(region, kept), CloseAdviceWithoutGrowth);
            }

            return result;
        }

        /// <summary>Adds the lines for the parts of one loop that stay open: what an Air panel covers, then each other piece.</summary>
        private void AddOpen(List<KeyValuePair<string, OcctDiagnosticSeverity>> lines, Plane plane, NetTopologySuite.Geometries.Geometry kept, List<NetTopologySuite.Geometries.Geometry> open, string advice)
        {
            if (!kept.IsEmpty)
            {
                lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(
                    "{0}: Kept a {1} m2 opening at {2}: an Air panel covers it.", Declared, Number(kept.Area), At(plane, kept)), OcctDiagnosticSeverity.Info));
            }

            foreach (NetTopologySuite.Geometries.Geometry geometry in open)
            {
                lines.Add(new KeyValuePair<string, OcctDiagnosticSeverity>(string.Format(
                    "{0}: Kept {1} in a floor or roof. No Air panel covers it, so it joins the spaces on both sides. {2}",
                    Undeclared, Describe(plane, geometry, "opening", !kept.IsEmpty), advice), OcctDiagnosticSeverity.Warning));
            }
        }

        /// <summary>The connected pieces of a loop that no Air panel covers.</summary>
        private static List<NetTopologySuite.Geometries.Geometry> Uncovered(NetTopologySuite.Geometries.Geometry region, NetTopologySuite.Geometries.Geometry kept) => kept.IsEmpty
            ? new List<NetTopologySuite.Geometries.Geometry> { region }
            : Polygons(region.Difference(kept), Core.Tolerance.Distance).ConvertAll(x => (NetTopologySuite.Geometries.Geometry)x);

        /// <summary>Decides one loop and adds what stays open of it to <paramref name="result"/>.</summary>
        /// <param name="kept">What Air panels cover.</param>
        /// <param name="open">The uncovered pieces that stay open.</param>
        /// <param name="closed">The uncovered pieces that are closed.</param>
        /// <returns>False when the whole loop is narrower than <see cref="MinWidth"/>, which closes it.</returns>
        private bool Split(Plane plane, IClosed2D loop, List<IClosed2D> result, out NetTopologySuite.Geometries.Geometry kept, out List<NetTopologySuite.Geometries.Geometry> open, out List<NetTopologySuite.Geometries.Geometry> closed)
        {
            NetTopologySuite.Geometries.Geometry region = Region(loop);
            kept = null;
            open = closed = null;
            if (IsNarrow(region))
            {
                return false;
            }

            kept = Kept(plane, region);
            List<NetTopologySuite.Geometries.Geometry> pieces = Uncovered(region, kept);
            open = pieces.FindAll(x => !Closes(x));
            closed = pieces.FindAll(Closes);

            // Nothing to close: the loop stays as supplied, unless it is covered and has a fault, such as a spike, that the region has not.
            if (closed.Count == 0 && (open.Count != 0 || new Polygon(loop.ToNTS(Core.Tolerance.MicroDistance)).IsValid))
            {
                result.Add(loop);
                return true;
            }

            List<Polygon> polygons = Polygons(open.Count == 0 ? kept : closed.Aggregate(region, (x, y) => x.Difference(y)), MinWidth).ConvertAll(x => new Polygon((LinearRing)x.ExteriorRing));
            result.AddRange(polygons.Select(x => (IClosed2D)((LinearRing)x.ExteriorRing).ToSAM(Core.Tolerance.MicroDistance)));

            // A closed piece surrounded by the opening would be an island: a face cannot carry it, so it is open too.
            List<NetTopologySuite.Geometries.Geometry> islands = closed.FindAll(x => polygons.Any(y => y.Contains(x.InteriorPoint)));
            closed.RemoveAll(islands.Contains);
            open.AddRange(islands);
            return true;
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

        private string Describe(Plane plane, NetTopologySuite.Geometries.Geometry geometry, string name, bool besideAir) =>
            string.Format("a {0} m2 {1}, {2} m wide, at {3}{4}", Number(geometry.Area), name, Number(Width(geometry)), At(plane, geometry), besideAir ? " beside an Air panel" : string.Empty);

        /// <summary>Three decimals, five below 0.001 so that a very narrow remainder does not read as 0.</summary>
        private static string Number(double value) => value.ToString(value < Core.Tolerance.MacroDistance ? "0.#####" : "0.###", CultureInfo.InvariantCulture);

        private NetTopologySuite.Geometries.Geometry Kept(Plane plane, NetTopologySuite.Geometries.Geometry region)
        {
            NetTopologySuite.Geometries.Geometry covered = null;
            foreach (Face3D face3D in face3Ds.Where(x => OnLevel(plane, x)))
            {
                NetTopologySuite.Geometries.Geometry footprint = Footprint(plane, face3D);
                covered = covered == null ? footprint : covered.Union(footprint);
            }

            List<Polygon> polygons = Polygons(covered?.Intersection(region), MinWidth);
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

        /// <summary>The cap counts with its openings, where the Air panel lies; the Air panel with its real area.</summary>
        private static bool Overlaps(Plane plane, Face3D cap, Face3D opening) =>
            !IsNarrow(Footprint(plane, new Face3D(cap.GetExternalEdge3D())).Intersection(Footprint(plane, opening)));

        /// <summary>The area the face covers on the plane, without the holes in the face.</summary>
        private static NetTopologySuite.Geometries.Geometry Footprint(Plane plane, Face3D face3D)
        {
            NetTopologySuite.Geometries.Geometry Projected(IClosedPlanar3D edge) =>
                Region(new Polygon2D(((ISegmentable3D)edge).GetPoints().ConvertAll(x => plane.Convert(plane.Project(x)))));

            return (face3D.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>()).Aggregate(Projected(face3D.GetExternalEdge3D()), (x, y) => x.Difference(Projected(y)));
        }

        private static NetTopologySuite.Geometries.Geometry Region(IClosed2D loop) =>
            GeometryFixer.Fix(new Polygon(loop.ToNTS(Core.Tolerance.MicroDistance)));

        /// <summary>The parts at least <paramref name="width"/> wide.</summary>
        private static List<Polygon> Polygons(NetTopologySuite.Geometries.Geometry geometry, double width) =>
            geometry == null ? new List<Polygon>() : Enumerable.Range(0, geometry.NumGeometries).Select(geometry.GetGeometryN).OfType<Polygon>().Where(x => !IsNarrow(x, width)).ToList();

        /// <summary>True when nothing of the geometry is <paramref name="width"/> wide.</summary>
        private static bool IsNarrow(NetTopologySuite.Geometries.Geometry geometry, double width = MinWidth) => geometry.Buffer(-width / 2).IsEmpty;

        private string At(Plane plane, NetTopologySuite.Geometries.Geometry geometry)
        {
            Point3D point3D = plane.Convert(geometry.InteriorPoint.Coordinate.ToSAM());
            point3D = toWorld == null ? point3D : point3D.Transform(toWorld);
            return string.Format(CultureInfo.InvariantCulture, "({0:0.##}, {1:0.##}, {2:0.##})", point3D.X, point3D.Y, point3D.Z);
        }
    }
}
