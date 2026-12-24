// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using NetTopologySuite.Geometries;
using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// The 3D analogue of <c>SAM.Geometry.Solver.SnappedWall</c>. Where the 2D solver
    /// modelled a panel by its projected <c>Segment2D</c> axis on a level, a
    /// <see cref="SnappedPanel"/> models the panel by its supporting <see cref="Plane"/>
    /// and planar boundary (<see cref="Face3D"/>) in full 3D, carrying the same
    /// backer (<see cref="Weight"/>) and width (<see cref="BucketSize"/>) semantics.
    /// </summary>
    /// <remarks>
    /// The geometric predicates here are pure managed code (no native OCCT dependency)
    /// so they are deterministic and unit-testable on any platform. Junction splitting,
    /// coplanar merge and naked-edge detection are delegated to the native kernel by
    /// <see cref="Panel3DSnapSolver"/>.
    /// </remarks>
    public class SnappedPanel
    {
        private Face3D face3D;
        private Plane plane;
        private readonly List<string> extendDiagnostics = new List<string>();
        private readonly List<OcctDiagnosticSeverity> extendDiagnosticSeverities = new List<OcctDiagnosticSeverity>();

        // E1 extend-path census (docs/EXTEND3D_ROBUST_HANDOVER.md). Counts, since the last
        // ResetExtendCensus(), how many extend/footprint operations took the byte-identical legacy
        // re-extrude fast path vs the profile-preserving plane-ops path, plus how many internal
        // openings a trim dropped. Pure test instrumentation - never read by production logic; the
        // golden-freeze gate asserts PlaneOpsExtendCount == 0 on the five golden fixtures (every
        // wall there is a plain vertical rectangle and must take the fast path).
        internal static int FastPathExtendCount;
        internal static int PlaneOpsExtendCount;
        internal static int HoleDroppedCount;
        internal static int LevelClipCount;

        internal static void ResetExtendCensus()
        {
            FastPathExtendCount = 0;
            PlaneOpsExtendCount = 0;
            HoleDroppedCount = 0;
            LevelClipCount = 0;
        }

        /// <summary>Indices of the source panels represented by this snapped panel.</summary>
        public List<int> SourceIndices { get; private set; }

        /// <summary>The original (pre-snap) source faces represented by this snapped panel.</summary>
        public List<Face3D> SourceFace3Ds { get; private set; }

        /// <summary>Priority / dominance ("backer"): higher-weight panels win; lower ones snap onto them.</summary>
        public double Weight { get; private set; }

        /// <summary>Tolerance band ("width") around the supporting plane: half-width of the capture slab.</summary>
        public double BucketSize { get; private set; }

        /// <summary>Trim/extend reach (carried for parity with the 2D solver; reserved for junction logic).</summary>
        public double MaxExtension { get; private set; }

        /// <summary>True once this panel's boundary has been projected onto a higher-weight backer plane.</summary>
        public bool Snapped { get; private set; }

        /// <summary>Per-panel consolidation range (metres). A stamped value overrides the global
        /// <c>doubleWallGap</c> for this panel: a non-zero range means this panel participates in
        /// <see cref="Panel3DSnapSolver.ConsolidateWallStacks"/> at its own reach, even when the global
        /// gap is zero. Walls use <c>max(range, global doubleWallGap)</c>; caps (non-vertical panels)
        /// use the range directly — they only participate when stamped.</summary>
        public double ConsolidationRange { get; private set; }

        /// <summary>
        /// Half the distance (metres) between the two authored skins this panel stands for after an opposed pair was collapsed
        /// onto its midplane (<see cref="Panel3DSnapSolver.SnapOpposedPartitions(List{SnappedPanel}, double, double, SolverDiagnostics, List{CleanRecord})"/>);
        /// 0 otherwise. The slab still occupies that thickness, so distances to it are measured from its nearest skin.
        /// </summary>
        internal double CollapsedHalfThickness { get; set; }

        /// <summary>
        /// The panels that lie on this panel's plane as one body because they were moved onto a common midplane, this panel
        /// included; null for a panel on its own. A later move takes the whole body along (<see cref="TryMoveBody"/>): moving
        /// one skin alone would undo the collapse and leave a sliver between the two.
        /// </summary>
        internal List<SnappedPanel> Body { get; private set; }

        /// <summary>The panels that move with this one: its <see cref="Body"/>, or the panel alone.</summary>
        internal IReadOnlyList<SnappedPanel> Members => (IReadOnlyList<SnappedPanel>)Body ?? new[] { this };

        /// <summary>Makes <paramref name="other"/> and its own body, which lie on this panel's plane, part of this panel's
        /// <see cref="Body"/>.</summary>
        internal void JoinBody(SnappedPanel other)
        {
            List<SnappedPanel> joined = Members.Union(other.Members).ToList();
            foreach (SnappedPanel member in joined)
            {
                member.Body = joined;
            }
        }

        /// <summary>
        /// Projects the whole <see cref="Body"/>, and <paramref name="also"/> when given, onto <paramref name="target"/>. Every
        /// projection is made before any panel changes: when one of them is not a valid face nothing moves and the result is
        /// false, so a body can never be left partly on two planes.
        /// </summary>
        internal bool TryMoveBody(Plane target, SnappedPanel also = null)
        {
            List<(SnappedPanel Panel, Face3D Face)> moves = Members.Union(also?.Members ?? new SnappedPanel[0]).Select(x => (x, x.Projected(target))).ToList();
            if (moves.Any(x => x.Face == null))
            {
                return false;
            }

            foreach ((SnappedPanel panel, Face3D projected) in moves)
            {
                panel.face3D = projected;
                panel.plane = projected.GetPlane();
                panel.Snapped = true;
            }

            return true;
        }

        /// <summary>
        /// True when merging this panel's body with <paramref name="other"/>'s would bring two skins together that were drawn
        /// facing opposite ways, over each other, more than <paramref name="maxSeparation"/> apart: the sides of a possible void
        /// (a shaft) that no pair of the two bodies crosses in one step. Contact proven from the source evidence of such a pair
        /// (<see cref="ContactVoidGuard"/>) is no void. The separation is measured as drawn, whatever has moved since. Two single
        /// panels are the direct pair, which the caller judges itself.
        /// </summary>
        internal bool ClosesAuthoredVoid(SnappedPanel other, double maxSeparation, double tolerance)
        {
            if (Members.Count == 1 && other.Members.Count == 1)
            {
                return false;
            }

            foreach (SnappedPanel a in Members)
            {
                Plane planeA = a.SourceFace3Ds.FirstOrDefault()?.GetPlane();
                foreach (SnappedPanel b in other.Members)
                {
                    Plane planeB = b.SourceFace3Ds.FirstOrDefault()?.GetPlane();
                    if (planeA == null || planeB == null || planeA.Normal.Unit.DotProduct(planeB.Normal.Unit) >= 0)
                    {
                        continue;
                    }

                    Point3D centroidA = TieBreak.Centroid(a.SourceFace3Ds[0]), centroidB = TieBreak.Centroid(b.SourceFace3Ds[0]);
                    double separation = 0.5 * (planeA.Distance(centroidB) + planeB.Distance(centroidA));
                    if (separation > maxSeparation + tolerance && a.OverlapsInPlane(b, tolerance) && !ContactVoidGuard.Releases(a, b, out string _))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// The distance (metres) between the nearest two skins of this panel's body and <paramref name="other"/>'s, as drawn and
        /// whatever has moved since. Infinite when no source plane is known.
        /// </summary>
        internal double AuthoredSeparation(SnappedPanel other)
        {
            double result = double.PositiveInfinity;
            foreach (SnappedPanel a in Members)
            {
                Plane planeA = a.SourceFace3Ds.FirstOrDefault()?.GetPlane();
                foreach (SnappedPanel b in other.Members)
                {
                    Plane planeB = b.SourceFace3Ds.FirstOrDefault()?.GetPlane();
                    if (planeA != null && planeB != null)
                    {
                        result = System.Math.Min(result, 0.5 * (planeA.Distance(TieBreak.Centroid(b.SourceFace3Ds[0])) + planeB.Distance(TieBreak.Centroid(a.SourceFace3Ds[0]))));
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// The largest distance (metres) any authored skin of this panel's <see cref="Body"/> would stand from
        /// <paramref name="target"/>: how far the body would have travelled in total from where it was drawn.
        /// </summary>
        internal double AuthoredTravel(Plane target)
        {
            return Members.SelectMany(x => x.SourceFace3Ds).Select(TieBreak.Centroid).Where(x => x != null).Select(x => target.Distance(x)).DefaultIfEmpty(0).Max();
        }

        /// <summary>
        /// The share of the distance to <paramref name="other"/> this panel covers when both move to their common plane: one half,
        /// or less when this panel's <see cref="Body"/> stands for more walls, so that the plane is the mean of all of them.
        /// </summary>
        internal double MidplaneShare(SnappedPanel other)
        {
            double count = Members.Sum(x => x.WallShare);
            double otherCount = other?.Members.Sum(x => x.WallShare) ?? 1;
            return otherCount / (count + otherCount);
        }

        /// <summary>
        /// The part of one wall this panel stands for when walls of equal weight meet on their mean plane: 1 for a wall drawn as
        /// one panel, a half for each of the two skins of a partition collapsed onto its midplane. The two skins are one wall
        /// (OD-2); counted as two they would pull a third wall twice as far as the wall they form.
        /// </summary>
        internal double WallShare { get; private set; } = 1;

        /// <summary>Joins the bodies of the two skins of one partition (<see cref="JoinBody"/>) and counts them as one wall.</summary>
        internal void JoinSkin(SnappedPanel other)
        {
            JoinBody(other);
            foreach (SnappedPanel member in Members)
            {
                member.WallShare = 1.0 / Members.Count;
            }
        }

        private ContactEvidence contactEvidence;

        public SnappedPanel(int sourceIndex, Face3D face3D, double weight, double bucketSize, double maxExtension, double consolidationRange = 0.0)
        {
            this.face3D = face3D ?? throw new System.ArgumentNullException(nameof(face3D));
            plane = face3D.GetPlane();
            Weight = weight;
            BucketSize = bucketSize;
            MaxExtension = maxExtension;
            ConsolidationRange = consolidationRange;
            Snapped = false;
            SourceIndices = new List<int> { sourceIndex };
            SourceFace3Ds = new List<Face3D> { face3D };
        }

        /// <summary>
        /// As the constructor above, additionally carrying the <see cref="ContactEvidence"/> the analytical adapter accepted for
        /// this source panel (null: no evidence, the panel behaves exactly as without it).
        /// </summary>
        public SnappedPanel(int sourceIndex, Face3D face3D, double weight, double bucketSize, double maxExtension, double consolidationRange, ContactEvidence contactEvidence)
            : this(sourceIndex, face3D, weight, bucketSize, maxExtension, consolidationRange)
        {
            this.contactEvidence = contactEvidence;
        }

        /// <summary>
        /// The record this panel was registered with, while it still describes the panel; else null. It stops describing the
        /// panel when: it is incomplete; (d) the panel stands for more than one source (<see cref="Absorb"/>); (c) the panel's
        /// plane has moved since registration - any vertex of the current boundary farther than
        /// <see cref="Core.Tolerance.Distance"/> from the record's plane (checked live, so a Stage A snap of 2e-6 invalidates it);
        /// or its in-plane boundary was rewritten by a grow/extend/trim writer (<see cref="GrowOutward"/>, the
        /// <c>Adopt</c> family), after which the extraction footprint no longer bounds the panel.
        /// </summary>
        internal ContactEvidence LiveContactEvidence
        {
            get
            {
                if (contactEvidence == null || !contactEvidence.IsComplete || SourceIndices.Count != 1 || face3D == null)
                {
                    return null;
                }

                List<Point3D> point3Ds = BoundaryPoints(face3D);
                if (point3Ds == null || point3Ds.Count == 0)
                {
                    return null;
                }

                foreach (Point3D point3D in point3Ds)
                {
                    if (System.Math.Abs(contactEvidence.Plane.Distance(point3D)) > Core.Tolerance.Distance)
                    {
                        return null;
                    }
                }

                return contactEvidence;
            }
        }

        /// <summary>The current (possibly snapped) planar boundary.</summary>
        public Face3D Face3D => face3D;

        /// <summary>The supporting plane of the current boundary. Null when the source face is degenerate.</summary>
        public Plane Plane => plane;

        /// <summary>
        /// Coded diagnostics accumulated by the profile-preserving extend/trim path:
        /// <c>SAM_OCCT_EXTEND3D_HOLE_DROPPED</c>, emitted when a footprint trim clips or drops an internal
        /// opening (a window/door) rather than dropping it silently (E1 / R6), and the level-clip lines of
        /// <see cref="ClipBeyondLevels"/>. Empty on the byte-identical rectangular fast path, which never
        /// touches openings. Each line's severity is in <see cref="ExtendDiagnosticSeverities"/>.
        /// </summary>
        public IReadOnlyList<string> ExtendDiagnostics => extendDiagnostics;

        /// <summary>
        /// The severity of each line of <see cref="ExtendDiagnostics"/> (same index), set where the line is
        /// produced: Info for what was done (<c>SAM_OCCT_EXTEND3D_HOLE_DROPPED</c>,
        /// <c>SAM_OCCT_EXTEND3D_LEVEL_CLIP</c>), Warning for a completed clip that dropped a kept extension piece
        /// (<c>SAM_OCCT_EXTEND3D_LEVEL_CLIP_PIECE_DROPPED</c>), Error for a required clip that could not be made
        /// (<c>SAM_OCCT_EXTEND3D_LEVEL_CLIP_FAILED</c>). Never read back from the text.
        /// </summary>
        public IReadOnlyList<OcctDiagnosticSeverity> ExtendDiagnosticSeverities => extendDiagnosticSeverities;

        /// <summary>
        /// Coplanar test: the two supporting planes are parallel within
        /// <paramref name="angleTolerance"/> (radians) AND coincident within
        /// <paramref name="distanceTolerance"/>. Mirrors the colinear test of the 2D solver,
        /// lifted from a <c>Segment2D</c> to a <see cref="Plane"/>.
        /// </summary>
        public bool IsCoplanarWith(SnappedPanel other, double angleTolerance, double distanceTolerance)
        {
            if (other?.plane == null || plane == null)
            {
                return false;
            }

            double minDotProduct = System.Math.Cos(angleTolerance);
            if (System.Math.Abs(plane.Normal.Unit.DotProduct(other.plane.Normal.Unit)) < minDotProduct)
            {
                return false;
            }

            return plane.Distance(other.plane.Origin) <= distanceTolerance;
        }

        /// <summary>
        /// True when the two supporting planes are parallel within <paramref name="angleTolerance"/>
        /// (radians), irrespective of offset. Offset is governed separately by the capture slab
        /// (<see cref="BucketContains"/>), which carries the width semantics.
        /// </summary>
        public bool IsParallelWith(SnappedPanel other, double angleTolerance)
        {
            if (other?.plane == null || plane == null)
            {
                return false;
            }

            double minDotProduct = System.Math.Cos(angleTolerance);
            return System.Math.Abs(plane.Normal.Unit.DotProduct(other.plane.Normal.Unit)) >= minDotProduct;
        }

        /// <summary>
        /// True when <paramref name="other"/>'s boundary lies within this panel's capture
        /// slab - the band of half-width <see cref="BucketSize"/> either side of this plane.
        /// The 3D analogue of <c>SnappedWall.BucketContains</c> (band around an axis).
        /// </summary>
        /// <param name="fully">True when the whole of <paramref name="other"/>'s boundary is inside the slab.</param>
        public bool BucketContains(SnappedPanel other, out bool fully)
        {
            fully = false;
            if (plane == null || other?.face3D == null)
            {
                return false;
            }

            List<Point3D> point3Ds = BoundaryPoints(other.face3D);
            if (point3Ds == null || point3Ds.Count == 0)
            {
                return false;
            }

            bool anyInside = false;
            bool allInside = true;
            foreach (Point3D point3D in point3Ds)
            {
                if (System.Math.Abs(plane.Distance(point3D)) <= BucketSize)
                {
                    anyInside = true;
                }
                else
                {
                    allInside = false;
                }
            }

            fully = allInside;
            return anyInside;
        }

        /// <summary>
        /// True when <paramref name="other"/>, projected onto this panel's plane (dropping the
        /// perpendicular bucket offset), actually shares surface area with this panel's face in-plane -
        /// i.e. the two are the same wall seen twice (a genuine double-wall), not two distinct parallel
        /// walls that merely pass through each other's capture slab. <see cref="BucketContains"/> decides
        /// nearness (the perpendicular band); this decides whether a snap would collapse a real duplicate
        /// or wrongly drag a separate wall (e.g. the next bay's wall, colinear but offset along the plane)
        /// onto its neighbour. The 3D analogue of the 2D solver's along-axis overlap requirement, lifted
        /// from a <c>Segment2D</c> to a <see cref="Face3D"/>: both footprints are compared in this plane's
        /// own 2D frame, so a real overlap in both in-plane directions (not just a touching end) is
        /// required. Conservative - never blocks a true double-wall, only the unnecessary moves.
        /// <para>A pair of caps (see <see cref="ReadsAsCaps"/>) overlaps when one connected piece of the exact intersection of the two
        /// footprints, projected onto the pair's bisecting plane (<see cref="ReadCapOverlap"/>), is wider than
        /// <paramref name="tolerance"/> in every direction: its minimum width (the narrowest strip that holds it) exceeds the
        /// tolerance. For a rectangular piece w x l that is min(w, l) &gt; tolerance, exactly the box test (w &gt; tolerance and
        /// l &gt; tolerance) the walls keep, read in the piece's own frame and so independent of a turn. Each piece is judged on its
        /// own, so a sliver beside a real overlap neither passes nor blocks it; footprints that only touch along an edge or at a point
        /// have no overlap piece (OD-5, SAM-BIM/SAM_OCCT#93).</para>
        /// </summary>
        public bool OverlapsInPlane(SnappedPanel other, double tolerance)
        {
            if (plane == null || face3D == null || other?.face3D == null)
            {
                return false;
            }

            if (!ReadsAsCaps(other))
            {
                if (!WallFootprintOverlap(other, out double overlapU, out double overlapV, out double _, out double _))
                {
                    return false;
                }

                return overlapU > tolerance && overlapV > tolerance;
            }

            CapOverlap overlap = ReadCapOverlap(other);
            if (overlap == null || overlap.Overlap <= 0)
            {
                return false;
            }

            foreach ((double area, double width) in overlap.Pieces)
            {
                if (area > 0 && width > tolerance)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The overlap ratio of the pair over the larger (or, with <paramref name="vsSmaller"/>, the smaller) footprint: for
        /// walls the footprint boxes in this panel's plane (<see cref="FootprintBounds"/>, as before), for caps the exact projected
        /// footprints (<see cref="ReadCapOverlap"/>). 0 when they do not overlap or a footprint is degenerate.</summary>
        private double OverlapRatio(SnappedPanel other, bool vsSmaller)
        {
            if (plane == null || face3D == null || other?.face3D == null)
            {
                return 0;
            }

            double overlapArea, areaA, areaB;
            if (!ReadsAsCaps(other))
            {
                if (!WallFootprintOverlap(other, out double overlapU, out double overlapV, out areaA, out areaB))
                {
                    return 0;
                }

                if (overlapU <= 0 || overlapV <= 0)
                {
                    return 0;
                }

                overlapArea = overlapU * overlapV;
            }
            else
            {
                CapOverlap overlap = ReadCapOverlap(other);
                if (overlap == null || overlap.Overlap <= 0)
                {
                    return 0;
                }

                overlapArea = overlap.Overlap;
                areaA = overlap.AreaA;
                areaB = overlap.AreaB;
            }

            double reference = vsSmaller ? System.Math.Min(areaA, areaB) : System.Math.Max(areaA, areaB);
            if (reference <= 0)
            {
                return 0;
            }

            return overlapArea / reference;
        }

        /// <summary>
        /// True when the pair is read as caps: either unit normal is at least 20 degrees from horizontal (the plane more than 20
        /// degrees from vertical; the solver's default vertical-angle tolerance). The test reads both panels, so a near-parallel
        /// pair either side of 70 degrees of slope takes the same path in either order (#104, independent review of 352bc41, F3).
        /// A pair of walls is read through <see cref="FootprintBounds"/>, whose in-plane axes already turn with the wall's normal.
        /// </summary>
        private bool ReadsAsCaps(SnappedPanel other)
        {
            Vector3D thisNormal = plane?.Normal?.Unit;
            Vector3D otherNormal = other?.plane?.Normal?.Unit;
            double capMinZ = System.Math.Sin(20 * System.Math.PI / 180);
            return thisNormal != null && otherNormal != null && (System.Math.Abs(thisNormal.Z) >= capMinZ || System.Math.Abs(otherNormal.Z) >= capMinZ);
        }

        /// <summary>The overlap of the two wall footprint boxes in this panel's plane (<see cref="FootprintBounds"/>) along each
        /// in-plane axis, and each box's area: the wall reading, unchanged since #103.</summary>
        private bool WallFootprintOverlap(SnappedPanel other, out double overlapU, out double overlapV, out double areaA, out double areaB)
        {
            overlapU = overlapV = areaA = areaB = 0;
            if (!FootprintBounds(plane, face3D, out double aMinU, out double aMaxU, out double aMinV, out double aMaxV)
                || !FootprintBounds(plane, other.face3D, out double bMinU, out double bMaxU, out double bMinV, out double bMaxV))
            {
                return false;
            }

            overlapU = System.Math.Min(aMaxU, bMaxU) - System.Math.Max(aMinU, bMinU);
            overlapV = System.Math.Min(aMaxV, bMaxV) - System.Math.Max(aMinV, bMinV);
            areaA = (aMaxU - aMinU) * (aMaxV - aMinV);
            areaB = (bMaxU - bMinU) * (bMaxV - bMinV);
            return true;
        }

        /// <summary>The exact overlap of a pair of caps on their bisecting plane (<see cref="ReadCapOverlap"/>): the area of each
        /// projected footprint (holes subtracted), the area of their intersection, and its connected polygonal pieces (lines and
        /// points where the footprints only touch are not pieces).</summary>
        private sealed class CapOverlap
        {
            public double AreaA;
            public double AreaB;
            public double Overlap;
            public List<NetTopologySuite.Geometries.Geometry> Polygons;

            /// <summary>The area and minimum width (rotating calipers on the piece's convex hull) of each piece.</summary>
            public IEnumerable<(double Area, double Width)> Pieces => Polygons.Select(x => (x.Area, new NetTopologySuite.Algorithm.MinimumDiameter(x).Length));
        }

        private static readonly GeometryFactory capOverlapFactory = new GeometryFactory();

        /// <summary>
        /// The exact overlap of this cap and <paramref name="other"/> (OD-5, accepted by the owner on 15 December 2026,
        /// SAM-BIM/SAM_OCCT#93). Null when either footprint is degenerate or cannot be read (<see cref="CapFootprint"/>), or the
        /// overlay fails.
        /// <para>Plane (as in #104): both footprints, holes included, are projected onto the plane whose unit normal bisects their
        /// two unit normals (the other cap's turned to this one's side), through the midpoint of their origins. It is the same plane
        /// whichever cap is <c>this</c> and foreshortens the two footprints alike; for parallel caps it is their common plane. The
        /// normal's sign is fixed and the in-plane axes are derived from it alone, so both footprints get the same 2D coordinates,
        /// bit for bit, whichever cap is <c>this</c>.</para>
        /// <para>Overlap: the exact intersection area of the two projected polygons, honouring holes, which depends only on the two
        /// footprints: not on the loop start, the winding, the order of the caps or where the model stands. It replaces the #104
        /// per-edge frame boxes, whose minimum over frames one short off-axis edge could lower sharply (review finding F1). The
        /// intersection is always taken in one canonical order of the two polygons, so swapping the caps gives the same bits.</para>
        /// <para>Managed NetTopologySuite (overlay with its robust fallback) rather than the OCCT kernel: an exception to the
        /// prefer-OCCT rule approved by the owner (OD-5), because the gates run per cap pair, many times per solve, and a native call
        /// would also need an ABI change.</para>
        /// </summary>
        private CapOverlap ReadCapOverlap(SnappedPanel other)
        {
            Vector3D thisNormal = plane?.Normal?.Unit;
            Vector3D otherNormal = other?.plane?.Normal?.Unit;
            if (thisNormal == null || otherNormal == null || face3D == null || other.face3D == null)
            {
                return null;
            }

            // Swapping the caps gives the same sum, or for opposed caps its exact negation; the sign is then fixed.
            Vector3D sum = thisNormal.DotProduct(otherNormal) >= 0
                ? new Vector3D(thisNormal.X + otherNormal.X, thisNormal.Y + otherNormal.Y, thisNormal.Z + otherNormal.Z)
                : new Vector3D(thisNormal.X - otherNormal.X, thisNormal.Y - otherNormal.Y, thisNormal.Z - otherNormal.Z);
            if (sum.Length <= 1e-12)
            {
                return null;
            }

            Vector3D normal = sum.Unit;
            if (normal.Z < 0 || (normal.Z == 0 && (normal.Y < 0 || (normal.Y == 0 && normal.X < 0))))
            {
                normal = new Vector3D(-normal.X, -normal.Y, -normal.Z);
            }

            // In-plane axes from the normal alone: u is horizontal (normal x Z), or world X for a horizontal plane.
            Vector3D axisU = new Vector3D(normal.Y, -normal.X, 0);
            if (axisU.Length <= 1e-9)
            {
                axisU = new Vector3D(1, 0, 0);
            }

            axisU = axisU.Unit;
            Vector3D axisV = normal.CrossProduct(axisU).Unit;
            double originX = (plane.Origin.X + other.plane.Origin.X) / 2, originY = (plane.Origin.Y + other.plane.Origin.Y) / 2, originZ = (plane.Origin.Z + other.plane.Origin.Z) / 2;

            NetTopologySuite.Geometries.Geometry a, b, intersection;
            try
            {
                a = ProjectedFootprint(face3D, originX, originY, originZ, axisU, axisV);
                b = ProjectedFootprint(other.face3D, originX, originY, originZ, axisU, axisV);
                if (a == null || b == null)
                {
                    return null;
                }

                NetTopologySuite.Geometries.Geometry first = a, second = b;
                if (CompareFootprints(a, b) > 0)
                {
                    first = b;
                    second = a;
                }

                intersection = NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(first, second, NetTopologySuite.Operation.Overlay.SpatialFunction.Intersection);
            }
            catch (System.Exception)
            {
                // The repair and the robust overlay fall back to snapping and snap-rounding; a footprint they still cannot read or
                // intersect reads as no overlap, so no snap is made on it.
                return null;
            }

            if (intersection == null || intersection.IsEmpty)
            {
                return new CapOverlap { AreaA = a.Area, AreaB = b.Area, Overlap = 0, Polygons = new List<NetTopologySuite.Geometries.Geometry>() };
            }

            // Only the polygonal pieces count: a non-strict overlay also returns the lines and points where the footprints merely
            // touch, which have no area.
            List<NetTopologySuite.Geometries.Geometry> polygons = new List<NetTopologySuite.Geometries.Geometry>();
            double overlap = 0;
            foreach (NetTopologySuite.Geometries.Geometry piece in NetTopologySuite.Geometries.Utilities.PolygonExtracter.GetPolygons(intersection))
            {
                double area = piece.Area;
                if (area > 0)
                {
                    polygons.Add(piece);
                    overlap += area;
                }
            }

            return new CapOverlap { AreaA = a.Area, AreaB = b.Area, Overlap = overlap, Polygons = polygons };
        }

        /// <summary>The footprint of <paramref name="face"/> (external boundary and holes) on the plane through the given origin
        /// spanned by <paramref name="axisU"/> and <paramref name="axisV"/> (<see cref="CapFootprint"/>); null when it cannot be read.
        /// A hole that gives no points (a boundary SAM does not segment) makes the whole footprint unreadable: dropping it would
        /// overstate the overlap.</summary>
        internal static NetTopologySuite.Geometries.Geometry ProjectedFootprint(Face3D face, double originX, double originY, double originZ, Vector3D axisU, Vector3D axisV)
        {
            List<List<Point3D>> holes = (face.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>())
                .Select(x => (x as ISegmentable3D)?.GetPoints())
                .ToList();
            return CapFootprint(BoundaryPoints(face), holes, originX, originY, originZ, axisU, axisV, out CapFootprintReading _);
        }

        /// <summary>How <see cref="CapFootprint"/> read a footprint.</summary>
        internal enum CapFootprintReading
        {
            /// <summary>The outline and holes form a valid polygon, used as given.</summary>
            Valid,

            /// <summary>The polygon was invalid (a crossing outline, overlapping holes, a hole touching the outline along a segment
            /// or reaching outside it): the outline was repaired on its own and the union of the repaired holes subtracted from it.</summary>
            Repaired,

            /// <summary>The outline is missing, has fewer than three points, or encloses no area after repair.</summary>
            Degenerate,

            /// <summary>A hole gives no points or contains an unreadable vertex.</summary>
            UnreadableHole,
        }

        /// <summary>
        /// The footprint with outline <paramref name="shell"/> and holes <paramref name="holes"/> (each a point loop; a null loop is a
        /// hole that could not be read), projected onto the plane through the given origin spanned by <paramref name="axisU"/> and
        /// <paramref name="axisV"/>, as a polygonal geometry; null when it cannot be read (<paramref name="reading"/> says why).
        /// <para>No hole is lost: a valid polygon keeps every hole by definition; an invalid one is rebuilt as the repaired outline
        /// less the union of the repaired holes, so every part of a hole that lies inside the outline is subtracted, once, whatever
        /// made the polygon invalid. A hole with fewer than three points encloses no area and subtracts nothing.</para>
        /// </summary>
        internal static NetTopologySuite.Geometries.Geometry CapFootprint(IReadOnlyList<Point3D> shell, IReadOnlyList<List<Point3D>> holes, double originX, double originY, double originZ, Vector3D axisU, Vector3D axisV, out CapFootprintReading reading)
        {
            LinearRing Ring(IReadOnlyList<Point3D> point3Ds)
            {
                Coordinate[] coordinates = new Coordinate[point3Ds.Count + 1];
                for (int i = 0; i < point3Ds.Count; i++)
                {
                    double dx = point3Ds[i].X - originX, dy = point3Ds[i].Y - originY, dz = point3Ds[i].Z - originZ;
                    coordinates[i] = new Coordinate((dx * axisU.X) + (dy * axisU.Y) + (dz * axisU.Z), (dx * axisV.X) + (dy * axisV.Y) + (dz * axisV.Z));
                }

                coordinates[point3Ds.Count] = coordinates[0].Copy();
                return capOverlapFactory.CreateLinearRing(coordinates);
            }

            // GeometryFixer can discard invalid coordinates and silently fill part or all of a void.
            bool Unreadable(Point3D point) => point == null || point.IsNaN() ||
                double.IsInfinity(point.X) || double.IsInfinity(point.Y) || double.IsInfinity(point.Z);

            reading = CapFootprintReading.Degenerate;
            if (shell == null || shell.Count < 3 || shell.Any(Unreadable))
            {
                return null;
            }

            if (holes != null && holes.Any(x => x == null || x.Count == 0 || x.Any(Unreadable)))
            {
                reading = CapFootprintReading.UnreadableHole;
                return null;
            }

            LinearRing outline = Ring(shell);
            LinearRing[] holeRings = (holes ?? new List<List<Point3D>>()).Where(x => x.Count >= 3).Select(Ring).ToArray();
            NetTopologySuite.Geometries.Geometry result = capOverlapFactory.CreatePolygon(outline, holeRings);
            if (result.IsValid)
            {
                reading = CapFootprintReading.Valid;
            }
            else
            {
                reading = CapFootprintReading.Repaired;
                result = NetTopologySuite.Geometries.Utilities.GeometryFixer.Fix(capOverlapFactory.CreatePolygon(outline));
                if (holeRings.Length > 0 && result != null && !result.IsEmpty)
                {
                    NetTopologySuite.Geometries.Geometry[] repairedHoles = holeRings
                        .Select(x => NetTopologySuite.Geometries.Utilities.GeometryFixer.Fix(capOverlapFactory.CreatePolygon(x)))
                        .Where(x => x != null && !x.IsEmpty)
                        .ToArray();
                    if (repairedHoles.Length > 0)
                    {
                        NetTopologySuite.Geometries.Geometry voids = NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Union((NetTopologySuite.Geometries.Geometry)capOverlapFactory.CreateGeometryCollection(repairedHoles));
                        result = NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(result, voids, NetTopologySuite.Operation.Overlay.SpatialFunction.Difference);
                    }
                }
            }

            if (result == null || result.IsEmpty || result.Area <= 0)
            {
                reading = CapFootprintReading.Degenerate;
                return null;
            }

            return result;
        }

        /// <summary>A fixed order of two projected footprints that does not depend on which cap is <c>this</c>: area, then the
        /// envelope, then the vertex count, then the coordinates.</summary>
        private static int CompareFootprints(NetTopologySuite.Geometries.Geometry a, NetTopologySuite.Geometries.Geometry b)
        {
            int result = a.Area.CompareTo(b.Area);
            if (result != 0)
            {
                return result;
            }

            Envelope ea = a.EnvelopeInternal, eb = b.EnvelopeInternal;
            foreach ((double x, double y) in new[] { (ea.MinX, eb.MinX), (ea.MinY, eb.MinY), (ea.MaxX, eb.MaxX), (ea.MaxY, eb.MaxY) })
            {
                result = x.CompareTo(y);
                if (result != 0)
                {
                    return result;
                }
            }

            Coordinate[] ca = a.Coordinates, cb = b.Coordinates;
            result = ca.Length.CompareTo(cb.Length);
            for (int i = 0; result == 0 && i < ca.Length; i++)
            {
                result = ca[i].CompareTo(cb[i]);
            }

            return result;
        }

        /// <summary>
        /// Orthographically projects <paramref name="face3D"/>'s external boundary onto
        /// <paramref name="plane"/> and returns its 2D bounding extents in that plane's (AxisX, AxisY)
        /// frame. Used by <see cref="OverlapsInPlane"/> to compare two parallel panels' footprints in a
        /// common frame after the perpendicular offset is dropped.
        /// </summary>
        private static bool FootprintBounds(Plane plane, Face3D face3D, out double minU, out double maxU, out double minV, out double maxV)
        {
            minU = minV = double.MaxValue;
            maxU = maxV = double.MinValue;

            List<Point3D> point3Ds = BoundaryPoints(face3D);
            if (point3Ds == null || point3Ds.Count == 0)
            {
                return false;
            }

            foreach (Point3D point3D in point3Ds)
            {
                Geometry.Planar.Point2D point2D = plane.Convert(point3D);
                if (point2D == null)
                {
                    continue;
                }

                if (point2D.X < minU) { minU = point2D.X; }
                if (point2D.X > maxU) { maxU = point2D.X; }
                if (point2D.Y < minV) { minV = point2D.Y; }
                if (point2D.Y > maxV) { maxV = point2D.Y; }
            }

            return maxU >= minU && maxV >= minV;
        }

        /// <summary>The model-up unit axis a wall frame is read against: null when <paramref name="up"/> is null, not a finite
        /// non-zero vector, or world Z (the default frame, read exactly as before). Sign-normalised to the +Z hemisphere, so
        /// <c>up</c> and <c>-up</c> give the same frame.</summary>
        private static Vector3D ModelUp(Vector3D up)
        {
            double length = up == null ? double.NaN : up.Length;
            if (double.IsNaN(length) || double.IsInfinity(length) || length <= Core.Tolerance.Distance)
            {
                return null;
            }

            Vector3D unit = up.Unit;
            if (unit.Z < 0)
            {
                unit = unit.GetNegated();
            }

            return System.Math.Abs(unit.X) <= 1e-12 && System.Math.Abs(unit.Y) <= 1e-12 ? null : unit;
        }

        /// <summary>The level-horizontal unit direction along a wall of the given plane normal: (-Ny, Nx, 0) of the unit
        /// normal for world Z, <c>up x normal</c> for a model-up axis. Null when the normal has no part across the up axis
        /// (a cap). It depends on the normal alone, not on the face's vertex order, and flips sign with the normal: read
        /// extents through it only as differences.</summary>
        private static Vector3D RunAxis(Vector3D normal, Vector3D modelUp)
        {
            Vector3D unit = normal?.Unit;
            if (unit == null)
            {
                return null;
            }

            Vector3D u = modelUp == null ? new Vector3D(-unit.Y, unit.X, 0) : modelUp.CrossProduct(unit);
            return u.Length <= 1e-9 ? null : u.Unit;
        }

        /// <summary>
        /// The 2D bounding extents of <paramref name="face"/>'s external boundary in this panel's wall frame: the run
        /// (U) along <see cref="RunAxis"/> of this plane's normal, measured from the plane
        /// origin, and the height (V) along <paramref name="up"/> - world Z when null (the vertical-wall reading
        /// <see cref="IsVertical(double)"/> already assumes), or the model-up axis of a tilted level, so a level-relative
        /// height gap stays a gap. Unlike <see cref="FootprintBounds"/> it does not depend on which way the plane's own axes
        /// point, which follows the face's vertex order. The run axis flips with the normal, so only differences of U are
        /// meaningful. A plane with no run across the up axis (a cap) reads through <see cref="FootprintBounds"/> as before.
        /// </summary>
        private bool RunHeightBounds(Face3D face, Vector3D up, out double minU, out double maxU, out double minV, out double maxV)
        {
            Vector3D modelUp = ModelUp(up);
            Vector3D run = RunAxis(plane.Normal, modelUp);
            if (run == null)
            {
                return FootprintBounds(plane, face, out minU, out maxU, out minV, out maxV);
            }

            minU = minV = double.MaxValue;
            maxU = maxV = double.MinValue;

            List<Point3D> point3Ds = BoundaryPoints(face);
            if (point3Ds == null || point3Ds.Count == 0)
            {
                return false;
            }

            Point3D origin = plane.Origin;
            foreach (Point3D point3D in point3Ds)
            {
                double u;
                double v;
                if (modelUp == null)
                {
                    u = (point3D.X - origin.X) * run.X + (point3D.Y - origin.Y) * run.Y;
                    v = point3D.Z;
                }
                else
                {
                    u = (point3D.X - origin.X) * run.X + (point3D.Y - origin.Y) * run.Y + (point3D.Z - origin.Z) * run.Z;
                    v = point3D.X * modelUp.X + point3D.Y * modelUp.Y + point3D.Z * modelUp.Z;
                }

                if (u < minU) { minU = u; }
                if (u > maxU) { maxU = u; }
                if (v < minV) { minV = v; }
                if (v > maxV) { maxV = v; }
            }

            return maxU >= minU && maxV >= minV;
        }

        /// <summary>
        /// True when <paramref name="other"/> is a near-colinear continuation of this panel offset by no
        /// more than <paramref name="maxOffset"/> perpendicular: parallel (the caller checks that), their
        /// height (V) bands overlap, and their along-run (U) extents overlap or abut within
        /// <paramref name="maxOffset"/>. This distinguishes consecutive segments of one stepped wall - a
        /// small perpendicular jog at a step, which should align onto one plane - from genuinely separate
        /// parallel walls (a larger offset, or segments far apart along the run, which stay put). Where
        /// <see cref="OverlapsInPlane"/> collapses a true overlapping double-wall, this closes the end-to-end
        /// jog the overlap test deliberately leaves alone. Measured in this panel's wall frame (<see cref="RunHeightBounds"/>):
        /// the run along the level-horizontal axis of its normal and the height along <paramref name="up"/>, so the answer
        /// does not depend on the order the face's vertices were written in. <paramref name="up"/> is the model-up axis of the
        /// level the panels sit on (the solver's <c>Up</c>); null, zero, non-finite or world Z reads the height as world Z.
        /// </summary>
        public bool AbutsColinearWithin(SnappedPanel other, double maxOffset, double tolerance)
        {
            return AbutsColinearWithin(other, maxOffset, tolerance, (Vector3D)null);
        }

        /// <summary>As <see cref="AbutsColinearWithin(SnappedPanel, double, double)"/>, with the wall height read along
        /// <paramref name="up"/> - the model-up axis of the level the panels sit on - instead of world Z.</summary>
        public bool AbutsColinearWithin(SnappedPanel other, double maxOffset, double tolerance, Vector3D up)
        {
            if (plane == null || face3D == null || other?.plane == null || other.face3D == null)
            {
                return false;
            }

            if (System.Math.Abs(plane.Distance(other.plane.Origin)) > maxOffset)
            {
                return false; // offset too large to be the same wall
            }

            if (!RunHeightBounds(face3D, up, out double aMinU, out double aMaxU, out double aMinV, out double aMaxV))
            {
                return false;
            }

            if (!RunHeightBounds(other.face3D, up, out double bMinU, out double bMaxU, out double bMinV, out double bMaxV))
            {
                return false;
            }

            double overlapV = System.Math.Min(aMaxV, bMaxV) - System.Math.Max(aMinV, bMinV);
            if (overlapV <= tolerance)
            {
                return false; // not in the same height band - not the same run of wall
            }

            // Along-run gap: negative when the U-extents overlap, positive (and small) when they abut.
            double gapU = System.Math.Max(aMinU, bMinU) - System.Math.Min(aMaxU, bMaxU);
            return gapU <= maxOffset;
        }

        /// <summary>
        /// Projects this panel's boundary onto <paramref name="backerPlane"/> (the analogue of
        /// snapping a lower-weight axis onto a higher-weight one) and records the snap. Every
        /// boundary loop - external and internal (holes) - is projected so the face stays valid.
        /// </summary>
        /// <returns>True when the boundary was re-projected onto a valid face.</returns>
        public bool SnapToBacker(Plane backerPlane)
        {
            Face3D projected = Projected(backerPlane);
            if (projected == null)
            {
                return false;
            }

            face3D = projected;
            plane = projected.GetPlane();
            Snapped = true;
            return true;
        }

        /// <summary>True when <see cref="SnapToBacker"/> would succeed.</summary>
        internal bool CanProjectOnto(Plane backerPlane)
        {
            return Projected(backerPlane) != null;
        }

        /// <summary>This panel's boundary, holes included, projected onto <paramref name="backerPlane"/>; null when that is not a
        /// valid face. The panel itself does not change.</summary>
        private Face3D Projected(Plane backerPlane)
        {
            if (backerPlane == null || face3D == null)
            {
                return null;
            }

            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D>();

            IClosedPlanar3D external = ProjectLoop(face3D.GetExternalEdge3D(), backerPlane);
            if (external == null)
            {
                return null;
            }
            loops.Add(external);

            List<IClosedPlanar3D> internalEdge3Ds = face3D.GetInternalEdge3Ds();
            if (internalEdge3Ds != null)
            {
                foreach (IClosedPlanar3D internalEdge3D in internalEdge3Ds)
                {
                    IClosedPlanar3D projected = ProjectLoop(internalEdge3D, backerPlane);
                    if (projected != null)
                    {
                        loops.Add(projected);
                    }
                }
            }

            Face3D snappedFace3D = Geometry.Spatial.Face3D.Create(loops);
            return snappedFace3D == null || !snappedFace3D.IsValid() || snappedFace3D.GetPlane() == null ? null : snappedFace3D;
        }

        /// <summary>
        /// Signed perpendicular offset from this panel's plane to <paramref name="other"/>'s centroid,
        /// measured along this plane's own normal (positive on the side the normal points to). The raw
        /// building block for <see cref="PerpendicularSeparation"/> and the equal-weight midpoint rule
        /// (<see cref="MoveToMidplaneWith"/>). <see cref="double.MaxValue"/> when undefined.
        /// </summary>
        private double SignedSeparationTo(SnappedPanel other)
        {
            if (plane == null || other == null)
            {
                return double.MaxValue;
            }

            Point3D otherCentroid = TieBreak.Centroid(other.face3D); // on its plane at any tilt, unlike the centre of the bounding box
            if (otherCentroid == null)
            {
                return double.MaxValue;
            }

            Vector3D normal = plane.Normal.Unit;
            Point3D origin = plane.Origin;
            return normal.X * (otherCentroid.X - origin.X)
                + normal.Y * (otherCentroid.Y - origin.Y)
                + normal.Z * (otherCentroid.Z - origin.Z);
        }

        /// <summary>
        /// The perpendicular separation (metres) between this panel's plane and <paramref name="other"/>'s
        /// centroid - the thickness of the gap between two near-parallel skins. Used by
        /// <see cref="Panel3DSnapSolver.SnapOpposedPartitions"/> to tell a back-to-back partition (skins within
        /// a wall thickness) from a genuine void/shaft (a wider gap that must survive). Winding-independent
        /// (a magnitude), unlike a normal-sign test - see the remarks on SnapOpposedPartitions for why the
        /// sign approach proved unreliable on real import geometry.
        /// </summary>
        public double PerpendicularSeparation(SnappedPanel other)
        {
            double signed = SignedSeparationTo(other);
            return signed == double.MaxValue ? double.MaxValue : System.Math.Abs(signed);
        }

        /// <summary>
        /// Moves this panel halfway toward <paramref name="other"/>'s plane (along this plane's own normal)
        /// and grows this panel's <see cref="BucketSize"/> by the distance moved - the 3D analogue of the 2D
        /// solver's equal-weight tie-break (average position + bucket bump,
        /// <c>SnapSolver.TryBucketSnap</c>/<c>SnappedWall.cs:417-426</c>), used when two panels of (near) equal
        /// <see cref="Weight"/> are captured together so neither is treated as unconditionally subordinate to
        /// the other. No-op (returns false) when the two are already effectively coincident. A panel that belongs to a
        /// <see cref="Body"/> takes the body along, and moves by <see cref="MidplaneShare"/> instead of one half.
        /// </summary>
        public bool MoveToMidplaneWith(SnappedPanel other, double tolerance)
        {
            if (plane == null || other?.plane == null)
            {
                return false;
            }

            double halfOffset = SignedSeparationTo(other) * MidplaneShare(other);
            if (System.Math.Abs(halfOffset) <= tolerance)
            {
                return false; // already effectively coincident - nothing to move
            }

            if (!TryMoveBody((Plane)plane.GetMoved(plane.Normal.Unit * halfOffset)))
            {
                return false;
            }

            foreach (SnappedPanel member in Members)
            {
                member.GrowBucket(System.Math.Abs(halfOffset));
            }

            return true;
        }

        /// <summary>
        /// The plane <see cref="MoveToMidplaneWith"/> would move this panel to, without moving it: this plane translated along its own
        /// normal by its share (<see cref="MidplaneShare"/>, normally half) of the signed separation to <paramref name="other"/>, or this plane itself when that half offset is within
        /// <paramref name="tolerance"/> (the case in which <see cref="MoveToMidplaneWith"/> leaves the panel where it is). The two differ
        /// only if the move itself fails (the projected face is not valid): the panel then stays and this still returns the midplane.
        /// </summary>
        internal Plane MidplaneWith(SnappedPanel other, double tolerance)
        {
            if (plane == null || other?.plane == null)
            {
                return plane;
            }

            double signed = SignedSeparationTo(other);
            if (signed == double.MaxValue || System.Math.Abs(signed * MidplaneShare(other)) <= tolerance)
            {
                return plane;
            }

            return (Plane)plane.GetMoved(plane.Normal.Unit * (signed * MidplaneShare(other)));
        }

        /// <summary>
        /// The boundary segments at the two run ends of this wall: the segments of the external loop whose two end points both lie,
        /// within <paramref name="tolerance"/>, at the smallest or at the largest run coordinate of the face, read in the same wall frame
        /// as <see cref="AbutsColinearWithin(SnappedPanel, double, double, Vector3D)"/> (the run along the level-horizontal axis of the
        /// normal, <paramref name="up"/> the model-up axis; null reads world Z). Consecutive such segments at the same end that run on
        /// in the same direction are one continuous straight edge (the points of the plane at one run coordinate lie on one line) and
        /// are returned as a single segment from the first one's start to the last one's end, wherever the loop starts: a redundant
        /// collinear vertex does not split an end. Segments that are not consecutive stay separate, so a notched end gives its separate
        /// pieces; an edge no longer than <paramref name="tolerance"/> is left out. Empty for a cap. A recessed end (a stepped outline
        /// whose upper part stops short of the lower) is not at the extreme and is not returned.
        /// </summary>
        internal List<Segment3D> RunEndSegments(Vector3D up, double tolerance)
        {
            List<Segment3D> result = new List<Segment3D>();
            Vector3D modelUp = ModelUp(up);
            Vector3D run = plane == null ? null : RunAxis(plane.Normal, modelUp);
            List<Segment3D> segments = (face3D?.GetExternalEdge3D() as ISegmentable3D)?.GetSegments();
            if (run == null || segments == null || segments.Count == 0)
            {
                return result;
            }

            Point3D origin = plane.Origin;
            double U(Point3D point3D)
            {
                double u = ((point3D.X - origin.X) * run.X) + ((point3D.Y - origin.Y) * run.Y);
                return modelUp == null ? u : u + ((point3D.Z - origin.Z) * run.Z);
            }

            double minU = segments.Min(x => U(x[0]));
            double maxU = segments.Max(x => U(x[0]));
            int count = segments.Count;

            // The end each segment lies on: -1 at the smallest run coordinate, 1 at the largest, 0 neither.
            int[] end = new int[count];
            for (int i = 0; i < count; i++)
            {
                double u0 = U(segments[i][0]);
                double u1 = U(segments[i][1]);
                if (System.Math.Abs(u0 - minU) <= tolerance && System.Math.Abs(u1 - minU) <= tolerance)
                {
                    end[i] = -1;
                }
                else if (System.Math.Abs(u0 - maxU) <= tolerance && System.Math.Abs(u1 - maxU) <= tolerance)
                {
                    end[i] = 1;
                }
            }

            // Segment i continues segment i - 1 (in loop order) when both lie on the same end and it does not turn back.
            bool Continues(int i)
            {
                int previous = (i + count - 1) % count;
                if (end[i] == 0 || end[i] != end[previous])
                {
                    return false;
                }

                Segment3D a = segments[previous], b = segments[i];
                if (a.GetLength() <= tolerance || b.GetLength() <= tolerance)
                {
                    return true;
                }

                return ((a[1].X - a[0].X) * (b[1].X - b[0].X)) + ((a[1].Y - a[0].Y) * (b[1].Y - b[0].Y)) + ((a[1].Z - a[0].Z) * (b[1].Z - b[0].Z)) > 0;
            }

            // Walk the loop from a segment that does not continue its predecessor, so the loop start never splits an edge.
            int first = Enumerable.Range(0, count).FirstOrDefault(i => !Continues(i));
            Point3D edgeStart = null, edgeEnd = null;
            void Close()
            {
                if (edgeStart != null && edgeStart.Distance(edgeEnd) > tolerance)
                {
                    result.Add(new Segment3D(edgeStart, edgeEnd));
                }

                edgeStart = edgeEnd = null;
            }

            for (int k = 0; k < count; k++)
            {
                int i = (first + k) % count;
                if (edgeStart != null && !Continues(i))
                {
                    Close();
                }

                if (end[i] != 0)
                {
                    edgeStart = edgeStart ?? segments[i][0];
                    edgeEnd = segments[i][1];
                }
            }

            Close();
            return result;
        }

        /// <summary>Widens the capture slab by <paramref name="amount"/> (never negative) - the bucket-growth
        /// half of the equal-weight midpoint rule (<see cref="MoveToMidplaneWith"/>).</summary>
        public void GrowBucket(double amount)
        {
            if (amount > 0)
            {
                BucketSize += amount;
            }
        }

        /// <summary>
        /// Ratio of the in-plane overlap footprint to the larger of the two panels' footprints, both
        /// measured in this panel's plane frame (so a near-coplanar/anti-parallel partner is projected onto
        /// this plane first). 1.0 when the two occupy the same footprint - one partition's two skins, even
        /// when one carries a door notch that cuts its <em>area</em> but not its bounding footprint - and
        /// small when one footprint is much larger than the other (a long shared wall caught against a short
        /// partition skin, or two distinct walls). Used by <see cref="Panel3DSnapSolver.SnapOpposedPartitions"/>
        /// to tell a real back-to-back partition from a mis-pair without being fooled by a door cut (which the
        /// old full-<em>area</em> ratio was). 0 when either footprint is degenerate or they do not overlap.
        /// For a pair of caps the ratio is exact: the intersection area of the two footprints, holes honoured,
        /// over the larger footprint area, both projected onto the pair's bisecting plane (OD-5,
        /// SAM-BIM/SAM_OCCT#93; see <see cref="OverlapsInPlane"/>).
        /// </summary>
        public double InPlaneOverlapRatio(SnappedPanel other)
        {
            return OverlapRatio(other, vsSmaller: false);
        }

        /// <summary>
        /// Ratio of the in-plane overlap footprint to the SMALLER of the two panels' footprints, both
        /// measured in this panel's plane frame. 1.0 when the smaller footprint lies entirely inside the
        /// larger one - a short wall facing a long facade (the sub-segment case), or one partition's two
        /// skins - and small when the two merely clip corners. The companion of
        /// <see cref="InPlaneOverlapRatio"/> (which divides by the LARGER footprint and so deliberately
        /// scores a short-wall-inside-long-wall pair low): wall-stack consolidation
        /// (<see cref="Panel3DSnapSolver.ConsolidateWallStacks"/>) needs the sub-segment case to score
        /// HIGH, because a user-declared double wall is often a room's wall facing a much longer
        /// building face. 0 when either footprint is degenerate or they do not overlap. For a pair of caps the
        /// ratio is exact, over the smaller footprint area (OD-5; see <see cref="InPlaneOverlapRatio"/>).
        /// </summary>
        public double InPlaneOverlapRatioVsSmaller(SnappedPanel other)
        {
            return OverlapRatio(other, vsSmaller: true);
        }

        /// <summary>Merges another panel's source references into this one (used when two equal-weight panels collapse).</summary>
        public void Absorb(SnappedPanel other)
        {
            if (other == null)
            {
                return;
            }

            SourceIndices.AddRange(other.SourceIndices);
            SourceFace3Ds.AddRange(other.SourceFace3Ds);
            contactEvidence = null; // the panel now stands for several sources: no single element's record describes it
        }

        /// <summary>The axis-aligned bounds of the current boundary, or null when degenerate.</summary>
        public BoundingBox3D GetBoundingBox()
        {
            return face3D?.GetBoundingBox();
        }

        /// <summary>Planar area of the current boundary (0 when degenerate).</summary>
        public double GetArea()
        {
            return face3D?.GetArea() ?? 0;
        }

        /// <summary>
        /// Discards any internal edges (holes / openings) so only the external shape of the panel remains.
        /// Step 1 keeps clean single-loop panels; window/door openings are not carried into the bucket/merge.
        /// </summary>
        /// <returns>True when holes were present and removed.</returns>
        public bool StripInternalEdges()
        {
            if (face3D == null)
            {
                return false;
            }

            List<IClosedPlanar3D> internalEdge3Ds = face3D.GetInternalEdge3Ds();
            if (internalEdge3Ds == null || internalEdge3Ds.Count == 0)
            {
                return false; // already a clean external shape
            }

            IClosedPlanar3D external = face3D.GetExternalEdge3D();
            if (external == null)
            {
                return false;
            }

            Face3D stripped = Geometry.Spatial.Face3D.Create(new List<IClosedPlanar3D> { external });
            if (stripped == null || !stripped.IsValid())
            {
                return false;
            }

            face3D = stripped;
            plane = stripped.GetPlane();
            return true;
        }

        /// <summary>Replaces the internal edges with <paramref name="kept"/>, which cover no more than they did.</summary>
        /// <returns>False when the face could not be rebuilt, or had no internal edges, and is unchanged.</returns>
        internal bool KeepInternalEdges(List<Geometry.Planar.IClosed2D> kept)
        {
            if (kept.Count == 0)
            {
                return StripInternalEdges();
            }

            Face3D result = Face3D.Create(plane, face3D.ExternalEdge2D, kept);
            if (result == null || !result.IsValid() || (result.InternalEdge2Ds?.Count ?? 0) != kept.Count)
            {
                return false;
            }

            face3D = result;
            plane = result.GetPlane();
            return true;
        }

        /// <summary>True when the outline neither crosses nor retraces itself.</summary>
        internal bool HasSimpleOutline(double tolerance)
        {
            return face3D != null && Geometry.Planar.Convert.ToNTS(face3D.ExternalEdge2D, tolerance)?.IsSimple == true;
        }

        /// <summary>
        /// Takes zero-width spikes out of the outline, which the native kernel would otherwise reject with the whole face. Only an
        /// outline that encloses exactly one region of its own area is repaired: one that crosses itself is ambiguous and is left.
        /// </summary>
        internal void RemoveOutlineSpikes(double tolerance)
        {
            Geometry.Planar.IClosed2D outline = face3D.ExternalEdge2D;
            List<Geometry.Planar.Face2D> regions = Geometry.Planar.Create.Face2Ds(new[] { outline });
            if (regions?.Count != 1 || (regions[0].InternalEdge2Ds?.Count ?? 0) != 0
                || System.Math.Abs(regions[0].GetArea() - outline.GetArea()) > tolerance * Geometry.Planar.Query.Perimeter(outline))
            {
                return;
            }

            Face3D repaired = Face3D.Create(plane, regions[0].ExternalEdge2D, face3D.InternalEdge2Ds);
            if (repaired == null || !repaired.IsValid() || (repaired.InternalEdge2Ds?.Count ?? 0) != (face3D.InternalEdge2Ds?.Count ?? 0))
            {
                return;
            }

            Adopt(repaired);
            AddExtendDiagnostic(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "SAM_OCCT_EXTEND3D_SPIKE_REMOVED: Removed a zero-width spike from the outline of a {0:0.###} m2 floor or roof and did not grow it. Check the source outline.", GetArea()), OcctDiagnosticSeverity.Warning);
        }

        /// <summary>
        /// Keeps the openings of this cap that are declared or wider than the closing limit and closes every other loop,
        /// recording one line for each - see <see cref="CapOpenings"/>. The external boundary does not move.
        /// </summary>
        internal void SettleOpenings(CapOpenings capOpenings)
        {
            List<Geometry.Planar.IClosed2D> loops = face3D?.InternalEdge2Ds;
            if (loops == null || loops.Count == 0)
            {
                return;
            }

            List<Geometry.Planar.IClosed2D> kept = capOpenings.Settle(plane, loops, out List<KeyValuePair<string, OcctDiagnosticSeverity>> lines);
            Face3D settled = Face3D.Create(plane, face3D.ExternalEdge2D, kept);
            if (settled == null || !settled.IsValid() || (settled.InternalEdge2Ds?.Count ?? 0) != kept.Count)
            {
                AddExtendDiagnostic("SAM_OCCT_EXTEND3D_OPENINGS_NOT_SETTLED: The openings of a floor or roof could not be rebuilt and were left as supplied. Check the panel for overlapping openings.", OcctDiagnosticSeverity.Warning);
                return;
            }

            Adopt(settled);
            lines.ForEach(x => AddExtendDiagnostic(x.Key, x.Value));
        }

        /// <summary>
        /// For a cap that does not grow: records the same lines about its openings as <see cref="SettleOpenings"/>, but closes none.
        /// </summary>
        internal void ReportOpenings(CapOpenings capOpenings)
        {
            List<Geometry.Planar.IClosed2D> loops = face3D?.InternalEdge2Ds;
            if (loops != null)
            {
                capOpenings.Report(plane, loops).ForEach(x => AddExtendDiagnostic(x.Key, x.Value));
            }
        }

        /// <summary>
        /// Grows a (horizontal/sloped) cap - a floor or roof - outward in its own plane by
        /// <paramref name="margin"/> metres, so it overshoots the surrounding walls and the native kernel
        /// can trim it back at them (closing the floor/roof-to-wall gap). Only the external boundary is
        /// offset; openings keep their size and position. No-op when the boundary crosses or retraces itself (growing it
        /// would guess what is inside), or when the offset fails or shrinks the face.
        /// </summary>
        /// <returns>True when the cap was grown to a valid larger face.</returns>
        public bool GrowOutward(double margin, double tolerance)
        {
            if (face3D == null || plane == null || margin <= tolerance)
            {
                return false;
            }

            Geometry.Planar.Face2D face2D = plane.Convert(face3D);
            if (face2D == null)
            {
                return false;
            }

            if (!HasSimpleOutline(tolerance))
            {
                return false;
            }

            // The outline alone is offset, never the openings: the result then does not depend on how SAM offsets holes.
            // A concave outline can close on itself; the face with the largest outline is the one that contains the cap.
            Geometry.Planar.Face2D outline = new Geometry.Planar.Face2D(face2D.ExternalEdge2D);
            Geometry.Planar.Face2D grown = Geometry.Planar.Query.Offset(outline, margin, true, true, tolerance)?
                .OrderByDescending(x => new Geometry.Planar.Face2D(x.ExternalEdge2D).GetArea()).FirstOrDefault();
            if (grown == null || grown.GetArea() <= outline.GetArea())
            {
                return false; // offset went inward or failed
            }

            List<Geometry.Planar.IClosed2D> openings = face2D.InternalEdge2Ds;
            Face3D grown3D = plane.Convert(grown);
            if (openings != null && openings.Count != 0)
            {
                openings = openings.Concat(grown.InternalEdge2Ds ?? new List<Geometry.Planar.IClosed2D>()).ToList();
                grown3D = Face3D.Create(plane, grown.ExternalEdge2D, openings);
                if ((grown3D?.InternalEdge2Ds?.Count ?? 0) != openings.Count)
                {
                    return false; // an opening would be lost
                }
            }

            if (grown3D == null || !grown3D.IsValid())
            {
                return false;
            }

            Adopt(grown3D); // clears the contact evidence: the extraction footprint no longer bounds the panel
            return true;
        }

        /// <summary>
        /// Moves one contiguous run of this cap's external-boundary points, <paramref name="first"/> to
        /// <paramref name="last"/> (cyclic, at least two), by the plan displacement (<paramref name="dx"/>,
        /// <paramref name="dy"/>), each moved point kept on the cap's own plane. The neighbouring edges stay: where
        /// one already runs along the displacement (within <paramref name="angleTolerance"/>) its old end point is
        /// dropped so that edge simply lengthens; otherwise a stub along the displacement joins it to the moved run.
        /// Every other point and every hole is kept. The caller guarantees the swept strip lies outside the cap (the
        /// run is the cap's extreme in that direction). No-op (false) when the result is invalid or not larger.
        /// </summary>
        internal bool MoveBoundaryRun(int first, int last, double dx, double dy, double angleTolerance, double tolerance)
        {
            List<Point3D> point3Ds = BoundaryPoints(face3D);
            double length = System.Math.Sqrt((dx * dx) + (dy * dy));
            if (point3Ds == null || plane == null || length <= tolerance)
            {
                return false;
            }

            int count = point3Ds.Count;
            int runCount = ((((last - first) % count) + count) % count) + 1;
            Vector3D normal = plane.Normal.Unit;
            if (count < 3 || runCount < 2 || runCount >= count || System.Math.Abs(normal.Z) <= tolerance)
            {
                return false;
            }

            double dz = -((normal.X * dx) + (normal.Y * dy)) / normal.Z;
            double minDot = System.Math.Cos(angleTolerance);
            bool RunsAlongMove(Point3D a, Point3D b)
            {
                double ex = b.X - a.X, ey = b.Y - a.Y;
                double edgeLength = System.Math.Sqrt((ex * ex) + (ey * ey));
                return edgeLength > tolerance && System.Math.Abs(((ex * dx) + (ey * dy)) / (edgeLength * length)) >= minDot;
            }

            Point3D runStart = point3Ds[first];
            Point3D runEnd = point3Ds[last];
            List<Point3D> loop = new List<Point3D>();
            if (!RunsAlongMove(point3Ds[(first - 1 + count) % count], runStart))
            {
                loop.Add(runStart);
            }

            for (int k = 0; k < runCount; k++)
            {
                Point3D point3D = point3Ds[(first + k) % count];
                loop.Add(new Point3D(point3D.X + dx, point3D.Y + dy, point3D.Z + dz));
            }

            if (!RunsAlongMove(runEnd, point3Ds[(last + 1) % count]))
            {
                loop.Add(runEnd);
            }

            for (int k = 1; k < count - runCount + 1; k++)
            {
                loop.Add(point3Ds[(last + k) % count]);
            }

            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D> { new Polygon3D(loop) };
            loops.AddRange(face3D.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>());
            Face3D moved = Geometry.Spatial.Face3D.Create(loops);
            if (moved == null || !moved.IsValid() || moved.GetArea() <= face3D.GetArea() + tolerance)
            {
                return false;
            }

            Adopt(moved);
            return true;
        }

        /// <summary>
        /// <see cref="MoveBoundaryRun"/> on a copy of this cap's external loop that already carries the split points
        /// (<paramref name="splitExternal"/>: the same boundary with extra points inserted on existing edges; holes are
        /// kept). The result is adopted only when the move succeeds and <paramref name="accept"/> (when supplied)
        /// approves it; otherwise this cap is left exactly as it was.
        /// </summary>
        internal bool MoveSplitBoundaryRun(List<Point3D> splitExternal, int first, int last, double dx, double dy, double angleTolerance, double tolerance, System.Func<Face3D, bool> accept = null)
        {
            if (splitExternal == null || splitExternal.Count < 3)
            {
                return false;
            }

            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D> { new Polygon3D(splitExternal) };
            loops.AddRange(face3D.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>());
            Face3D split = Geometry.Spatial.Face3D.Create(loops);
            if (split == null || !split.IsValid())
            {
                return false;
            }

            Face3D original = face3D;
            Adopt(split);
            if (!MoveBoundaryRun(first, last, dx, dy, angleTolerance, tolerance) || (accept != null && !accept(face3D)))
            {
                Adopt(original);
                return false;
            }

            return true;
        }

        /// <summary>Replaces the external loop with <paramref name="external"/>, which adds <paramref name="addedArea"/> to it; openings
        /// are kept. The face is left as it was when <see cref="WithOutline"/> refuses.</summary>
        internal bool ReplaceOutline(List<Point3D> external, double addedArea, double tolerance)
        {
            Face3D replaced = WithOutline(external, addedArea, tolerance);
            if (replaced != null)
            {
                Adopt(replaced);
            }

            return replaced != null;
        }

        /// <summary>This face with the external loop <paramref name="external"/> and its own openings. Null when the outline crosses or
        /// touches itself or an opening, or when the area does not grow by exactly <paramref name="addedArea"/>.</summary>
        internal Face3D WithOutline(List<Point3D> external, double addedArea, double tolerance)
        {
            if (external == null || external.Count < 3)
            {
                return null;
            }

            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D> { new Polygon3D(external) };
            loops.AddRange(face3D.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>());
            Face3D replaced = Geometry.Spatial.Face3D.Create(loops);
            double perimeter = external.Select((x, i) => x.Distance(external[(i + 1) % external.Count])).Sum();
            if (replaced == null || !replaced.IsValid() || System.Math.Abs(replaced.GetArea() - face3D.GetArea() - addedArea) > tolerance * perimeter)
            {
                return null;
            }

            // Face3D.IsValid does not look for crossings. On a grid of the tolerance, so that rounding makes none.
            Vector3D normal = face3D.GetPlane().Normal.Unit;
            Vector3D axisX = normal.CrossProduct(System.Math.Abs(normal.Z) < 0.5 ? Vector3D.WorldZ : Vector3D.WorldX).Unit, axisY = normal.CrossProduct(axisX);
            LinearRing Ring(List<Point3D> points)
            {
                List<Coordinate> coordinates = points.ConvertAll(x =>
                {
                    Vector3D offset = new Vector3D(external[0], x);
                    return new Coordinate(System.Math.Round(offset.DotProduct(axisX) / tolerance) * tolerance, System.Math.Round(offset.DotProduct(axisY) / tolerance) * tolerance);
                });
                coordinates.Add(coordinates[0]);
                return new LinearRing(coordinates.ToArray());
            }

            LinearRing[] openings = loops.Skip(1).Select(x => Ring(((ISegmentable3D)x).GetPoints())).ToArray();
            return new Polygon(Ring(external), openings).IsValid ? replaced : null;
        }

        /// <summary>
        /// Smart analogue of <see cref="GrowOutward"/>: instead of growing this cap by a blind fixed
        /// margin, grows it by the <em>measured</em> gap to the walls it is short of. For each in-reach
        /// vertical wall, the smallest perpendicular distance from this cap's boundary to the wall plane is
        /// how far the cap falls short on that side; the cap is offset outward by the largest such gap
        /// (clamped to <paramref name="maxReach"/>) plus a small <paramref name="overshoot"/> the native
        /// kernel trims back at the walls. This reaches every wall in range without the blanket overshoot of
        /// the fixed margin, and never grows further than that margin. No-op (returns false) when no wall
        /// borders this cap, so the caller can fall back to the fixed-margin <see cref="GrowOutward"/>.
        /// </summary>
        /// <param name="walls">Candidate (vertical) wall panels that may bound this cap.</param>
        /// <param name="maxReach">Upper bound on how far the cap may grow (the fill margin / panel reach).</param>
        /// <param name="overshoot">Small extra growth past the wall so the kernel trims a clean edge.</param>
        /// <returns>True when the cap was grown toward its walls; false when no wall is in reach.</returns>
        public bool GrowOutwardTo(IEnumerable<SnappedPanel> walls, double maxReach, double overshoot, double tolerance)
        {
            if (face3D == null || plane == null || walls == null || maxReach <= tolerance)
            {
                return false;
            }

            // Corners only: a vertex on a straight edge (left by a union or a trim, in one presentation and not in another) would
            // measure a smaller gap than the corners the cap is offset by (SAM-BIM/SAM_OCCT#93).
            List<Point3D> capPoints = Corners(BoundaryPoints(face3D), tolerance);
            if (capPoints == null || capPoints.Count == 0)
            {
                return false;
            }

            bool anyWallInReach = false;
            double maxGap = 0;
            foreach (SnappedPanel wall in walls)
            {
                Plane wallPlane = wall?.Plane;
                if (wallPlane == null)
                {
                    continue;
                }

                // Locality: the wall must border this cap in plan (within reach), not be a parallel wall
                // elsewhere that merely shares a near perpendicular offset with the cap's plane.
                if (!BordersInPlan(capPoints, wall, maxReach))
                {
                    continue;
                }

                // How far this cap currently falls short of the wall plane: the nearest its boundary gets.
                double gap = double.MaxValue;
                foreach (Point3D capPoint in capPoints)
                {
                    double distance = System.Math.Abs(wallPlane.Distance(capPoint));
                    if (distance < gap)
                    {
                        gap = distance;
                    }
                }

                if (gap > maxReach + tolerance)
                {
                    continue; // wall is out of reach - growing to it would overshoot past the cap
                }

                anyWallInReach = true;
                if (gap > maxGap)
                {
                    maxGap = gap;
                }
            }

            if (!anyWallInReach)
            {
                return false; // no wall borders this cap - let the caller fall back to the fixed margin
            }

            double reach = System.Math.Min(maxGap, maxReach) + System.Math.Max(overshoot, 0);
            return GrowOutward(reach, tolerance);
        }

        /// <summary>Half-angle cone (radians) within which a candidate wall's plane normal counts as "facing"
        /// a cap edge - i.e. the wall runs ALONG the edge (the edge would meet it if grown outward), not
        /// across it (a side wall, which offers no meaningful outward gap). Mirrors the spirit of
        /// <see cref="Panel3DSnapSolver"/>'s other classification cones (15-20 degrees).</summary>
        private const double DirectionalFacingAngleTolerance = 15.0 * (System.Math.PI / 180.0);

        /// <summary>
        /// Directional analogue of <see cref="GrowOutwardTo"/> (P3, docs/CONTROLLED_WORKFLOW_PLAN.md §5.2):
        /// instead of offsetting the WHOLE cap boundary uniformly by the single largest in-reach wall gap -
        /// which can push a mid-level cap bordering a double-height void into that void (the false-floor risk,
        /// D4) - this grows each STRAIGHT external edge independently, by only its OWN measured gap to the
        /// nearest wall that actually FACES it (a wall running along the edge, positioned outward, whose own
        /// extent overlaps the edge's span). An edge with no such wall within <paramref name="maxReach"/> grows
        /// exactly 0 - it stays on its own original line and can never be dragged into a void by a neighbour's
        /// gap. Only the shared CORNER with a growing neighbour may slide along that stationary line (a mitred
        /// per-edge offset: vertex j is the intersection of edge j-1's and edge j's own offset lines). Holes are
        /// preserved (only the external boundary is rebuilt).
        /// </summary>
        /// <param name="walls">Candidate (vertical) wall panels that may bound this cap.</param>
        /// <param name="maxReach">Upper bound on how far any single edge may grow (the fill margin).</param>
        /// <param name="overshoot">Small extra growth past each edge's measured gap so the kernel trims a clean edge.</param>
        /// <returns>True when at least one edge had a facing-wall target AND the rebuilt loop is valid, larger
        /// and non-self-intersecting; false when no edge has evidence, or the reconstruction is rejected - the
        /// caller then falls back to <see cref="GrowOutwardTo"/>.</returns>
        public bool GrowEdgesToWalls(IEnumerable<SnappedPanel> walls, double maxReach, double overshoot, double tolerance)
        {
            if (face3D == null || plane == null || walls == null || maxReach <= tolerance)
            {
                return false;
            }

            List<Point3D> boundary3D = BoundaryPoints(face3D);
            Geometry.Planar.ISegmentable2D externalEdge2D = face3D.ExternalEdge2D as Geometry.Planar.ISegmentable2D;
            List<Geometry.Planar.Point2D> boundary2D = externalEdge2D?.GetPoints();
            int n = boundary3D?.Count ?? 0;
            if (boundary2D == null || boundary2D.Count != n || n < 3)
            {
                return false; // not a simple straight-edged polygon this operation understands
            }

            List<SnappedPanel> wallList = walls.Where(x => x?.Plane != null && x.GetBoundingBox() != null).ToList();
            if (wallList.Count == 0)
            {
                return false;
            }

            // Outward sense per edge via the 2D vertex-average centroid - robust to either winding without
            // needing to know this polygon's Orientation convention.
            double centroidX = 0, centroidY = 0;
            foreach (Geometry.Planar.Point2D point2D in boundary2D)
            {
                centroidX += point2D.X;
                centroidY += point2D.Y;
            }
            Geometry.Planar.Point2D centroid2D = new Geometry.Planar.Point2D(centroidX / n, centroidY / n);

            double[] growth = new double[n];
            bool anyGrowth = false;
            for (int i = 0; i < n; i++)
            {
                if (!TryOutward2D(boundary2D[i], boundary2D[(i + 1) % n], centroid2D, tolerance, out Geometry.Planar.Vector2D outward2D))
                {
                    continue; // degenerate (near-zero-length) edge - no direction, no growth
                }

                Vector3D outward3D = plane.Convert(outward2D)?.Unit;
                if (outward3D == null)
                {
                    continue;
                }

                double gap = NearestFacingWallGap(boundary3D[i], boundary3D[(i + 1) % n], outward3D, wallList, maxReach, tolerance);
                if (gap < 0)
                {
                    continue; // no facing wall within reach - this edge grows 0 (D4 false-floor guard)
                }

                growth[i] = gap + System.Math.Max(overshoot, 0);
                anyGrowth = true;
            }

            if (!anyGrowth)
            {
                return false; // no edge had evidence at all - let the caller fall back
            }

            // Mitred per-edge offset: each edge's own (possibly unmoved) infinite line, offset outward by its
            // own growth; vertex j is the intersection of edge (j-1)'s and edge j's offset lines, so a
            // zero-growth edge keeps its own line exactly and only its shared corners may slide along it.
            List<Geometry.Planar.Point2D> offsetStart = new List<Geometry.Planar.Point2D>(n);
            List<Geometry.Planar.Point2D> offsetEnd = new List<Geometry.Planar.Point2D>(n);
            for (int i = 0; i < n; i++)
            {
                Geometry.Planar.Point2D a2 = boundary2D[i];
                Geometry.Planar.Point2D b2 = boundary2D[(i + 1) % n];
                if (growth[i] <= tolerance || !TryOutward2D(a2, b2, centroid2D, tolerance, out Geometry.Planar.Vector2D outward2D))
                {
                    offsetStart.Add(a2);
                    offsetEnd.Add(b2);
                    continue;
                }

                Geometry.Planar.Vector2D offset = outward2D * growth[i];
                offsetStart.Add(a2.GetMoved(offset));
                offsetEnd.Add(b2.GetMoved(offset));
            }

            List<Geometry.Planar.Point2D> newVertices = new List<Geometry.Planar.Point2D>(n);
            for (int j = 0; j < n; j++)
            {
                int prev = (j - 1 + n) % n;
                Geometry.Planar.Point2D intersection = Geometry.Planar.Query.Intersection(
                    offsetStart[prev], offsetEnd[prev], offsetStart[j], offsetEnd[j], false, tolerance);

                // Parallel offset lines (a straight run of colinear edges, or two zero-growth edges sharing a
                // line): the shared vertex is just this edge's own (possibly moved) start.
                newVertices.Add(intersection ?? offsetStart[j]);
            }

            List<Geometry.Planar.Segment2D> newSegments = new List<Geometry.Planar.Segment2D>(n);
            for (int j = 0; j < n; j++)
            {
                newSegments.Add(new Geometry.Planar.Segment2D(newVertices[j], newVertices[(j + 1) % n]));
            }

            // Fail closed: a mitred reconstruction that crosses itself (a sharp reflex corner overshooting past
            // an adjacent edge) is rejected outright - the caller falls back to the uniform GrowOutwardTo rather
            // than adopting a self-intersecting face.
            List<Geometry.Planar.Segment2D> selfIntersections = Geometry.Planar.Query.SelfIntersectionSegment2Ds(newSegments, double.MaxValue, tolerance);
            if (selfIntersections != null && selfIntersections.Count > n)
            {
                return false;
            }

            Geometry.Planar.Polygon2D newPolygon2D = new Geometry.Planar.Polygon2D(newVertices);
            newPolygon2D.SetOrientation(Geometry.Planar.Query.Orientation(boundary2D));

            int holesBefore = face3D.GetInternalEdge3Ds()?.Count ?? 0;
            Face3D grown3D = Face3D.Create(plane, newPolygon2D, face3D.InternalEdge2Ds);
            if (grown3D == null || !grown3D.IsValid())
            {
                return false;
            }

            if (grown3D.GetArea() <= face3D.GetArea() + tolerance)
            {
                return false; // the reconstruction did not actually grow the face - let the caller fall back
            }

            RecordHoleDrop(holesBefore, grown3D, "directional cap grow");
            Adopt(grown3D);
            return true;
        }

        /// <summary>
        /// Cap-to-cap analogue of <see cref="GrowEdgesToWalls"/>: grows each straight external edge of this
        /// cap toward the nearest FACING edge of another coplanar cap (an edge whose outward direction
        /// opposes this edge's outward direction — two caps on the same plane with a gap between them).
        /// Each edge grows independently by only its own measured gap to the facing cap edge plus overshoot.
        /// An edge with no facing cap edge within <paramref name="maxReach"/> grows exactly 0.
        /// </summary>
        /// <param name="caps">All caps (non-vertical panels), including this one (skipped by identity).</param>
        /// <param name="maxReach">Upper bound on how far any single edge may grow (the fill margin).</param>
        /// <param name="overshoot">Small extra growth past the measured gap so the kernel trims cleanly.</param>
        /// <param name="tolerance">Linear tolerance for degenerate-edge and overlap checks.</param>
        /// <returns>True when at least one edge grew toward a facing cap edge.</returns>
        public bool GrowEdgesToCaps(IEnumerable<SnappedPanel> caps, double maxReach, double overshoot, double tolerance)
        {
            if (face3D == null || plane == null || caps == null || maxReach <= tolerance)
            {
                return false;
            }

            List<Point3D> boundary3D = BoundaryPoints(face3D);
            Geometry.Planar.ISegmentable2D externalEdge2D = face3D.ExternalEdge2D as Geometry.Planar.ISegmentable2D;
            List<Geometry.Planar.Point2D> boundary2D = externalEdge2D?.GetPoints();
            int n = boundary3D?.Count ?? 0;
            if (boundary2D == null || boundary2D.Count != n || n < 3)
            {
                return false;
            }

            // Other caps on the same plane (within tolerance), excluding this one.
            List<SnappedPanel> otherCaps = caps
                .Where(x => x != null && !ReferenceEquals(x, this) && x.Plane != null && IsCoplanarWith(x, Core.Tolerance.Angle, 0.01))
                .Where(x => x.GetBoundingBox() != null)
                .ToList();

            if (otherCaps.Count == 0)
            {
                return false;
            }

            double centroidX = 0, centroidY = 0;
            foreach (Geometry.Planar.Point2D p in boundary2D)
            {
                centroidX += p.X;
                centroidY += p.Y;
            }
            Geometry.Planar.Point2D centroid2D = new Geometry.Planar.Point2D(centroidX / n, centroidY / n);

            double[] growth = new double[n];
            bool anyGrowth = false;
            for (int i = 0; i < n; i++)
            {
                if (!TryOutward2D(boundary2D[i], boundary2D[(i + 1) % n], centroid2D, tolerance, out Geometry.Planar.Vector2D outward2D))
                {
                    continue;
                }

                Vector3D outward3D = plane.Convert(outward2D)?.Unit;
                if (outward3D == null)
                {
                    continue;
                }

                double gap = NearestFacingCapEdgeGap(boundary3D[i], boundary3D[(i + 1) % n], outward3D, otherCaps, maxReach, tolerance);
                if (gap < 0)
                {
                    continue;
                }

                growth[i] = gap + System.Math.Max(overshoot, 0);
                anyGrowth = true;
            }

            if (!anyGrowth)
            {
                return false;
            }

            // Mitred per-edge offset — same reconstruction as GrowEdgesToWalls.
            List<Geometry.Planar.Point2D> offsetStart = new List<Geometry.Planar.Point2D>(n);
            List<Geometry.Planar.Point2D> offsetEnd = new List<Geometry.Planar.Point2D>(n);
            for (int i = 0; i < n; i++)
            {
                Geometry.Planar.Point2D a2 = boundary2D[i];
                Geometry.Planar.Point2D b2 = boundary2D[(i + 1) % n];
                if (growth[i] <= tolerance || !TryOutward2D(a2, b2, centroid2D, tolerance, out Geometry.Planar.Vector2D outward2D))
                {
                    offsetStart.Add(a2);
                    offsetEnd.Add(b2);
                    continue;
                }

                Geometry.Planar.Vector2D offset = outward2D * growth[i];
                offsetStart.Add(a2.GetMoved(offset));
                offsetEnd.Add(b2.GetMoved(offset));
            }

            List<Geometry.Planar.Point2D> newVertices = new List<Geometry.Planar.Point2D>(n);
            for (int j = 0; j < n; j++)
            {
                int prev = (j - 1 + n) % n;
                Geometry.Planar.Point2D intersection = Geometry.Planar.Query.Intersection(
                    offsetStart[prev], offsetEnd[prev], offsetStart[j], offsetEnd[j], false, tolerance);
                newVertices.Add(intersection ?? offsetStart[j]);
            }

            List<Geometry.Planar.Segment2D> newSegments = new List<Geometry.Planar.Segment2D>(n);
            for (int j = 0; j < n; j++)
            {
                newSegments.Add(new Geometry.Planar.Segment2D(newVertices[j], newVertices[(j + 1) % n]));
            }

            List<Geometry.Planar.Segment2D> selfIntersections = Geometry.Planar.Query.SelfIntersectionSegment2Ds(newSegments, double.MaxValue, tolerance);
            if (selfIntersections != null && selfIntersections.Count > n)
            {
                return false;
            }

            Geometry.Planar.Polygon2D newPolygon2D = new Geometry.Planar.Polygon2D(newVertices);
            newPolygon2D.SetOrientation(Geometry.Planar.Query.Orientation(boundary2D));

            int holesBefore = face3D.GetInternalEdge3Ds()?.Count ?? 0;
            Face3D grown3D = Face3D.Create(plane, newPolygon2D, face3D.InternalEdge2Ds);
            if (grown3D == null || !grown3D.IsValid())
            {
                return false;
            }

            if (grown3D.GetArea() <= face3D.GetArea() + tolerance)
            {
                return false;
            }

            RecordHoleDrop(holesBefore, grown3D, "cap-to-cap gap close");
            Adopt(grown3D);
            return true;
        }

        /// <summary>
        /// The gap from edge (a3→b3) in direction <paramref name="outward3D"/> to the nearest COPLANAR cap
        /// sitting in that direction. Unlike walls (which face the edge with their normal), a coplanar cap
        /// on the same plane has the SAME normal — the edge just needs another cap to exist in its outward
        /// direction within <paramref name="maxReach"/>, regardless of which way that cap's own edges face.
        /// </summary>
        /// <returns>The gap in metres, or -1 when no coplanar cap sits in the outward direction.</returns>
        private static double NearestFacingCapEdgeGap(Point3D a3, Point3D b3, Vector3D outward3D, List<SnappedPanel> otherCaps, double maxReach, double tolerance)
        {
            Vector3D tangent3D = new Vector3D(b3.X - a3.X, b3.Y - a3.Y, b3.Z - a3.Z);
            if (tangent3D.Length <= tolerance)
            {
                return -1;
            }

            tangent3D = tangent3D.Unit;
            double edgeMinT = 0.0;
            double edgeLen = tangent3D.DotProduct(new Vector3D(b3.X - a3.X, b3.Y - a3.Y, b3.Z - a3.Z));
            double edgeMaxT = edgeLen;
            double aOutward = OutwardParameter(a3, outward3D);
            double bOutward = OutwardParameter(b3, outward3D);

            double best = -1;

            foreach (SnappedPanel other in otherCaps)
            {
                List<Point3D> otherPoints = BoundaryPoints(other.face3D);
                if (otherPoints == null || otherPoints.Count == 0)
                {
                    continue;
                }

                // The other cap must overlap this edge's tangent span (so they share the same corridor).
                if (!TangentOverlap(otherPoints, a3, tangent3D, edgeMinT, edgeMaxT, tolerance))
                {
                    continue;
                }

                // The other cap's nearest corner in the outward direction.
                double otherOutward = NearestOutwardPoint(otherPoints, outward3D);
                double gapA = otherOutward - aOutward;
                double gapB = otherOutward - bOutward;
                double gap = System.Math.Min(gapA, gapB);
                if (gap <= tolerance || gap > maxReach + tolerance)
                {
                    continue;
                }

                if (best < 0 || gap < best)
                {
                    best = gap;
                }
            }

            return best;
        }

        /// <summary>The outward-pointing unit normal (in THIS panel's own plane) of the edge <paramref name="a2"/>
        /// -&gt; <paramref name="b2"/>, decided by which perpendicular sense points away from <paramref name="centroid2D"/>
        /// - robust to either polygon winding. False for a degenerate (near-zero-length) edge.</summary>
        private static bool TryOutward2D(Geometry.Planar.Point2D a2, Geometry.Planar.Point2D b2, Geometry.Planar.Point2D centroid2D, double tolerance, out Geometry.Planar.Vector2D outward2D)
        {
            outward2D = null;
            Geometry.Planar.Vector2D edgeDir2D = new Geometry.Planar.Vector2D(a2, b2);
            if (edgeDir2D.Length <= tolerance)
            {
                return false;
            }

            edgeDir2D = edgeDir2D.Unit;
            Geometry.Planar.Vector2D candidate = new Geometry.Planar.Vector2D(edgeDir2D.Y, -edgeDir2D.X);
            Geometry.Planar.Point2D mid2D = new Geometry.Planar.Point2D(0.5 * (a2.X + b2.X), 0.5 * (a2.Y + b2.Y));
            Geometry.Planar.Vector2D toMid2D = new Geometry.Planar.Vector2D(centroid2D, mid2D);
            outward2D = toMid2D * candidate < 0 ? candidate * -1 : candidate;
            return true;
        }

        /// <summary>
        /// The gap (metres, &gt;= 0) from the edge (<paramref name="a3"/> -&gt; <paramref name="b3"/>) to the
        /// NEAREST wall plane that FACES it - the wall's own normal nearly parallel to <paramref name="outward3D"/>
        /// (a wall running ALONG the edge, not across it), sitting on the outward side (a positive gap), whose
        /// own extent along the edge's tangent overlaps the edge's own span, within <paramref name="maxReach"/>.
        /// The gap is the SMALLER of the two endpoint distances (mirrors <see cref="GrowOutwardTo"/>: "how far
        /// short at the closest point"), so growing the edge by it reaches the wall everywhere along the span.
        /// -1 when no wall qualifies - the edge then grows 0 (D4 false-floor guard: an edge bordering open air
        /// or a void, with nothing facing it, is never dragged along by a neighbour's gap).
        /// </summary>
        private static double NearestFacingWallGap(Point3D a3, Point3D b3, Vector3D outward3D, List<SnappedPanel> walls, double maxReach, double tolerance)
        {
            Vector3D tangent3D = new Vector3D(b3.X - a3.X, b3.Y - a3.Y, b3.Z - a3.Z);
            if (tangent3D.Length <= tolerance)
            {
                return -1;
            }

            tangent3D = tangent3D.Unit;
            double edgeMinT = 0.0;
            double edgeMaxT = tangent3D.DotProduct(new Vector3D(b3.X - a3.X, b3.Y - a3.Y, b3.Z - a3.Z)); // = edge length (a3 is t=0 by construction)
            double aOutward = OutwardParameter(a3, outward3D);
            double bOutward = OutwardParameter(b3, outward3D);

            double minDot = System.Math.Cos(DirectionalFacingAngleTolerance);
            double best = -1;

            foreach (SnappedPanel wall in walls)
            {
                Plane wallPlane = wall.Plane;
                Vector3D wallNormal = wallPlane?.Normal?.Unit;
                List<Point3D> wallPoints = BoundaryPoints(wall.face3D);
                if (wallNormal == null || wallPoints == null || wallPoints.Count == 0)
                {
                    continue;
                }

                // Facing: the wall's normal is nearly parallel to this edge's outward direction - a wall
                // running ALONG the edge, which the edge would meet if grown outward - not a side wall.
                if (System.Math.Abs(wallNormal.DotProduct(outward3D)) < minDot)
                {
                    continue;
                }

                // Plan-extent overlap of the edge's own outward corridor: the wall's boundary, projected
                // onto the edge's tangent axis, must overlap the edge's own [minT, maxT] span.
                if (!TangentOverlap(wallPoints, a3, tangent3D, edgeMinT, edgeMaxT, tolerance))
                {
                    continue;
                }

                // Outward side + reach: the wall's own extreme corners, projected onto the outward axis,
                // give the nearest face of the wall the edge could actually reach.
                double wallOutward = NearestOutwardPoint(wallPoints, outward3D);
                double gapA = wallOutward - aOutward;
                double gapB = wallOutward - bOutward;
                double gap = System.Math.Min(gapA, gapB);
                if (gap <= tolerance || gap > maxReach + tolerance)
                {
                    continue; // behind the edge, or out of reach
                }

                if (best < 0 || gap < best)
                {
                    best = gap;
                }
            }

            return best;
        }

        /// <summary>A point's coordinate along the outward axis (world-origin-relative; only differences
        /// between two such values are meaningful).</summary>
        private static double OutwardParameter(Point3D point3D, Vector3D outward3D)
        {
            return outward3D.X * point3D.X + outward3D.Y * point3D.Y + outward3D.Z * point3D.Z;
        }

        /// <summary>The nearest (smallest) outward-axis coordinate among <paramref name="points"/> - where the panel is first
        /// met when travelling in the outward direction. Read from the boundary itself: the corners of a world-aligned box lie
        /// off a rotated panel and moved with the model's orientation (SAM-BIM/SAM_OCCT#93).</summary>
        private static double NearestOutwardPoint(List<Point3D> points, Vector3D outward3D)
        {
            return points.Min(x => OutwardParameter(x, outward3D));
        }

        /// <summary>True when <paramref name="points"/>, projected onto the tangent axis through <paramref name="origin"/>,
        /// share more than <paramref name="tolerance"/> with [<paramref name="minT"/>, <paramref name="maxT"/>] - the panel's own
        /// extent overlaps the edge's span along the edge, rather than touching it at a corner.</summary>
        private static bool TangentOverlap(List<Point3D> points, Point3D origin, Vector3D tangent3D, double minT, double maxT, double tolerance)
        {
            double pointsMinT = double.MaxValue, pointsMaxT = double.MinValue;
            foreach (Point3D point in points)
            {
                double parameter = tangent3D.X * (point.X - origin.X) + tangent3D.Y * (point.Y - origin.Y) + tangent3D.Z * (point.Z - origin.Z);
                pointsMinT = System.Math.Min(pointsMinT, parameter);
                pointsMaxT = System.Math.Max(pointsMaxT, parameter);
            }

            return pointsMinT <= maxT - tolerance && pointsMaxT >= minT + tolerance;
        }

        /// <summary>
        /// True when the supporting plane is (near) vertical - the normal lies (near) horizontal,
        /// i.e. |normal.Z| is within <paramref name="angleTolerance"/> of zero. Walls are vertical;
        /// floors and roofs are not. Used to decide which panels are extended up to a cap.
        /// <para>
        /// This is the world-Z special case of the frame-aware
        /// <see cref="IsVertical(double, Vector3D)"/> (Phase 6): it delegates with the world up-axis, so
        /// every existing caller is byte-identical. A caller with a <see cref="LevelFrame"/> passes the
        /// level's up-axis instead, so a wall on a tilted level is still recognised as a wall past the 20°
        /// world-frame ceiling.
        /// </para>
        /// </summary>
        public bool IsVertical(double angleTolerance)
        {
            return IsVertical(angleTolerance, new Vector3D(0, 0, 1));
        }

        /// <summary>
        /// Frame-aware verticality: true when the supporting plane's normal is (near) perpendicular to
        /// <paramref name="upAxis"/> - i.e. within <paramref name="angleTolerance"/> of the plane through the
        /// origin normal to <paramref name="upAxis"/> (the level's "horizontal"). Reduces exactly to the
        /// world-Z <see cref="IsVertical(double)"/> when <paramref name="upAxis"/> is world Z: the dot product
        /// with (0,0,1) is just the normal's Z. Phase 6 removes the hard world-Z assumption here without
        /// changing any existing (world-Z) result. A null/degenerate up-axis falls back to world Z.
        /// </summary>
        public bool IsVertical(double angleTolerance, Vector3D upAxis)
        {
            if (plane == null)
            {
                return false;
            }

            Vector3D up = upAxis == null || upAxis.Length <= Core.Tolerance.Distance ? new Vector3D(0, 0, 1) : upAxis.Unit;
            return System.Math.Abs(plane.Normal.Unit.DotProduct(up)) <= System.Math.Sin(angleTolerance);
        }

        /// <summary>
        /// Lengthens this (vertical) panel upward so its top reaches <paramref name="targetZ"/>. The 3D
        /// analogue of the 2D solver's extend-to-junction: a wall that stops short of the floor/roof above
        /// is grown so the native kernel can trim it against that cap. A plain vertical rectangle takes the
        /// byte-identical legacy re-extrude; any other profile (sloped/shifted/gable/M-top, or a wall with a
        /// window) is extended to the horizontal plane at <paramref name="targetZ"/> via
        /// <see cref="Geometry.Spatial.Query.Extend(Face3D, Plane, double, double)"/>, which preserves the
        /// base profile, the openings, and the supporting plane while giving a flat top at the target (the
        /// kernel re-cuts the true roofline). The E1 fix: the legacy path collapsed non-rectangular walls to
        /// a degenerate sliver ("walls disappear after Extend3D").
        /// </summary>
        /// <returns>True when the panel was extended to a valid taller face.</returns>
        public bool ExtendTopTo(double targetZ, double tolerance)
        {
            if (face3D == null || plane == null)
            {
                return false;
            }

            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            if (boundingBox3D == null)
            {
                return false;
            }

            if (targetZ <= boundingBox3D.Max.Z + tolerance)
            {
                return false; // already tall enough
            }

            if (IsRectangularHoleFreeVertical(face3D, boundingBox3D, tolerance))
            {
                return LegacyExtendTop(targetZ, boundingBox3D, tolerance);
            }

            return ExtendToPlane(Geometry.Spatial.Create.Plane(targetZ), tolerance);
        }

        /// <summary>
        /// Lengthens this (vertical) panel downward so its base reaches <paramref name="targetZ"/>. The
        /// mirror of <see cref="ExtendTopTo"/>: a rectangle re-extrudes byte-identically, any other profile
        /// is extended to the horizontal plane at <paramref name="targetZ"/> (base flattened to the target,
        /// top profile and openings preserved).
        /// </summary>
        /// <returns>True when the panel was extended to a valid taller face.</returns>
        public bool ExtendBottomTo(double targetZ, double tolerance)
        {
            if (face3D == null || plane == null)
            {
                return false;
            }

            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            if (boundingBox3D == null)
            {
                return false;
            }

            if (targetZ >= boundingBox3D.Min.Z - tolerance)
            {
                return false; // already low enough
            }

            if (IsRectangularHoleFreeVertical(face3D, boundingBox3D, tolerance))
            {
                return LegacyExtendBottom(targetZ, boundingBox3D, tolerance);
            }

            return ExtendToPlane(Geometry.Spatial.Create.Plane(targetZ), tolerance);
        }

        /// <summary>
        /// E2 (docs/EXTEND3D_ROBUST_HANDOVER.md): lengthen this (vertical) panel UP so its top reaches the
        /// ACTUAL cap plane <paramref name="capPlane"/> (a sloped roof or a flat ceiling/floor) offset by
        /// <paramref name="overshoot"/>, so the native kernel trims the wall cleanly along the real surface.
        /// Where the scalar <see cref="ExtendTopTo(double, double)"/> grows the wall to a FLAT top at a single
        /// Z, this follows the cap's true (possibly sloped) surface: a wall under a pitched roof gains a sloped
        /// top matching the roof. The extension is COLUMN-WISE within the wall's own plan extent (E2 review
        /// finding: the generic <c>Query.Extend</c> extreme-projection construction is horizontal-target-only -
        /// on an inclined line it spills sideways in plan, the room-merge vector, and under-covers the high
        /// side as pitch grows), and the target is CLAMPED at <paramref name="capTopZ"/> +
        /// <paramref name="overshoot"/> - the cap's real top - so a cap plane extrapolated far beyond the cap's
        /// physical extent (a small angled shed clipping a long wall's bbox) can never drag the wall past what
        /// the cap could actually trim (the pre-E2 scalar bound). A (near) horizontal cap routes to the scalar
        /// path (byte-identical for a plain rectangle); a cap plane parallel to the wall, diving below the wall
        /// base, or with no usable slope across the wall falls back to the scalar path - never a throw, never
        /// material below the base.
        /// </summary>
        /// <returns>True when the panel was grown to a valid taller face; false on a no-op or a hard failure.</returns>
        public bool ExtendTopToPlane(Plane capPlane, double capTopZ, double overshoot, double tolerance)
        {
            return ExtendToCapPlane(capPlane, capTopZ, overshoot, true, tolerance);
        }

        /// <summary>
        /// The mirror of <see cref="ExtendTopToPlane"/>: lengthen this (vertical) panel DOWN so its base
        /// reaches the cap plane below (a sloped or flat floor), offset by <paramref name="overshoot"/> and
        /// clamped at <paramref name="capBottomZ"/> - <paramref name="overshoot"/> (the floor's real bottom).
        /// Same construction (column-wise within the wall's plan extent) and the mirrored guards (parallel /
        /// rising-above-the-top / no-slope fall back to the scalar path; never material above the top).
        /// </summary>
        /// <returns>True when the panel was grown to a valid lower face; false on a no-op or a hard failure.</returns>
        public bool ExtendBottomToPlane(Plane capPlane, double capBottomZ, double overshoot, double tolerance)
        {
            return ExtendToCapPlane(capPlane, capBottomZ, overshoot, false, tolerance);
        }

        /// <summary>
        /// The plan foot of a (vertical) wall: a horizontal segment at the wall's base elevation whose
        /// direction is the wall's longest external edge projected into plan, and whose two endpoints are
        /// the FULL plan extent of the wall's boundary along that direction. Feeds the plan-loop solver
        /// (<c>Panel3DSnapSolver.ExtendWalls</c>/<c>OpenWallEnds</c>). The E1 fix (R7): the old horizontal
        /// cut just above the base under-measured a wall with a door notch or a stepped foot to the notched
        /// width; the extent-of-all-boundary-points span is the wall's true plan length. The direction
        /// tie-breaks longer edge, then lower mean Z, then lower index, so a parallelogram's equal-length
        /// base/top no longer resolves by point order. For a vertical wall every boundary point projects
        /// onto one plan line, so the direction choice is safe. Null for a degenerate face.
        /// </summary>
        public Segment3D GetBaseSegment(double tolerance)
        {
            if (face3D == null)
            {
                return null;
            }

            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            if (boundingBox3D == null)
            {
                return null;
            }

            List<Point3D> point3Ds = BoundaryPoints(face3D);
            if (point3Ds == null || point3Ds.Count < 2)
            {
                return null;
            }

            double toleranceSquared = tolerance * tolerance;
            bool found = false;
            double bestLengthSquared = -1, bestMeanZ = double.MaxValue;
            double ux = 0, uy = 0;
            for (int i = 0; i < point3Ds.Count; i++)
            {
                Point3D a = point3Ds[i];
                Point3D b = point3Ds[(i + 1) % point3Ds.Count];
                if (a == null || b == null)
                {
                    continue;
                }

                double dx = b.X - a.X, dy = b.Y - a.Y;
                double lengthSquared = dx * dx + dy * dy;
                if (lengthSquared <= toleranceSquared)
                {
                    continue; // vertical (in-plan degenerate) edge - no plan direction
                }

                double meanZ = 0.5 * (a.Z + b.Z);
                bool better = lengthSquared > bestLengthSquared + toleranceSquared
                    || (System.Math.Abs(lengthSquared - bestLengthSquared) <= toleranceSquared && meanZ < bestMeanZ - tolerance);
                if (!found || better)
                {
                    found = true;
                    bestLengthSquared = lengthSquared;
                    bestMeanZ = meanZ;
                    double length = System.Math.Sqrt(lengthSquared);
                    ux = dx / length;
                    uy = dy / length;
                }
            }

            if (!found)
            {
                return null;
            }

            double minParameter = double.MaxValue, maxParameter = double.MinValue;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            foreach (Point3D point3D in point3Ds)
            {
                if (point3D == null)
                {
                    continue;
                }

                double parameter = point3D.X * ux + point3D.Y * uy;
                if (parameter < minParameter) { minParameter = parameter; minX = point3D.X; minY = point3D.Y; }
                if (parameter > maxParameter) { maxParameter = parameter; maxX = point3D.X; maxY = point3D.Y; }
            }

            if (maxParameter - minParameter <= tolerance)
            {
                return null;
            }

            double baseZ = boundingBox3D.Min.Z;
            return new Segment3D(new Point3D(minX, minY, baseZ), new Point3D(maxX, maxY, baseZ));
        }

        /// <summary>
        /// Moves this (vertical) wall's two plan ends onto a new plan foot (the extended/trimmed segment the
        /// plan-loop solver resolved), so a wall can be both lengthened and shortened to meet its junctions.
        /// A plain vertical rectangle is re-extruded onto the new foot byte-identically; any other profile
        /// moves each plan end independently along the wall's plan axis - lengthening via
        /// <see cref="Geometry.Spatial.Query.Extend(Face3D, Plane, double, double)"/> and shortening via
        /// <see cref="Geometry.Spatial.Query.Cut(Face3D, Plane, out List{Face3D}, out List{Face3D}, double)"/>
        /// (keeping the wall-body side) - preserving the top/base profile and the openings. A trim that clips
        /// or drops an opening emits <c>SAM_OCCT_EXTEND3D_HOLE_DROPPED</c> (never silent - R6). No-op when
        /// the new foot is degenerate.
        /// </summary>
        public bool SetVerticalFootprint(Geometry.Planar.Point2D newStart, Geometry.Planar.Point2D newEnd, double tolerance)
        {
            if (face3D == null || plane == null || newStart == null || newEnd == null)
            {
                return false;
            }

            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            if (boundingBox3D == null)
            {
                return false;
            }

            double baseZ = boundingBox3D.Min.Z;
            double topZ = boundingBox3D.Max.Z;
            if (topZ - baseZ <= tolerance)
            {
                return false;
            }

            if (IsRectangularHoleFreeVertical(face3D, boundingBox3D, tolerance))
            {
                Segment3D foot = new Segment3D(
                    new Point3D(newStart.X, newStart.Y, baseZ),
                    new Point3D(newEnd.X, newEnd.Y, baseZ));
                if (foot.GetLength() <= tolerance)
                {
                    return false;
                }

                Face3D extended = Geometry.Spatial.Create.Face3D(foot, new Vector3D(0, 0, topZ - baseZ));
                if (extended == null || !extended.IsValid())
                {
                    return false;
                }

                Adopt(extended);
                FastPathExtendCount++;
                return true;
            }

            return SetVerticalFootprintPlaneOps(newStart, newEnd, tolerance);
        }

        // ── E1 plane-ops helpers ─────────────────────────────────────────────────────────────

        /// <summary>Fast-path gate: a plain vertical rectangle (exactly 4 corners, a horizontal bottom edge
        /// at bbox Min.Z, a horizontal top edge at bbox Max.Z, no openings, AND vertical sides - each bottom
        /// corner sits directly under a top corner in plan) is exactly the prismatic wall the legacy
        /// straight-up re-extrude reproduces perfectly, so it takes the byte-identical fast path and the
        /// golden fixtures (whose walls are all such rectangles in the solver's canonical frame) stay frozen.
        /// The vertical-sides requirement is what keeps a TILTED rectangle (whose re-extrude would verticalize
        /// it, dropping its plane - R5) and a shifted-top/sloped parallelogram off the fast path and onto the
        /// profile-preserving plane-ops path.</summary>
        private static bool IsRectangularHoleFreeVertical(Face3D face3D, BoundingBox3D boundingBox3D, double tolerance)
        {
            if ((face3D.GetInternalEdge3Ds()?.Count ?? 0) > 0)
            {
                return false;
            }

            List<Point3D> point3Ds = BoundaryPoints(face3D);
            if (point3Ds == null || point3Ds.Count != 4)
            {
                return false;
            }

            double minZ = boundingBox3D.Min.Z, maxZ = boundingBox3D.Max.Z;
            if (maxZ - minZ <= tolerance)
            {
                return false; // flat - not a wall
            }

            List<Point3D> bottom = new List<Point3D>();
            List<Point3D> top = new List<Point3D>();
            foreach (Point3D point3D in point3Ds)
            {
                if (System.Math.Abs(point3D.Z - minZ) <= tolerance)
                {
                    bottom.Add(point3D);
                }
                else if (System.Math.Abs(point3D.Z - maxZ) <= tolerance)
                {
                    top.Add(point3D);
                }
                else
                {
                    return false; // a corner off the top/bottom rails - not a plain rectangle
                }
            }

            if (bottom.Count != 2 || top.Count != 2)
            {
                return false;
            }

            // Vertical sides: the two bottom plan positions equal the two top plan positions as a set.
            return (PlanClose(bottom[0], top[0], tolerance) && PlanClose(bottom[1], top[1], tolerance))
                || (PlanClose(bottom[0], top[1], tolerance) && PlanClose(bottom[1], top[0], tolerance));
        }

        private static bool PlanClose(Point3D a, Point3D b, double tolerance)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y;
            return dx * dx + dy * dy <= tolerance * tolerance;
        }

        private bool LegacyExtendTop(double targetZ, BoundingBox3D boundingBox3D, double tolerance)
        {
            Segment3D baseSegment3D = LegacyBaseSegment(tolerance);
            if (baseSegment3D == null)
            {
                return false;
            }

            Face3D extended = Geometry.Spatial.Create.Face3D(baseSegment3D, new Vector3D(0, 0, targetZ - boundingBox3D.Min.Z));
            if (extended == null || !extended.IsValid())
            {
                return false;
            }

            Adopt(extended);
            FastPathExtendCount++;
            return true;
        }

        private bool LegacyExtendBottom(double targetZ, BoundingBox3D boundingBox3D, double tolerance)
        {
            Segment3D baseSegment3D = LegacyBaseSegment(tolerance);
            if (baseSegment3D == null)
            {
                return false;
            }

            Point3D start = baseSegment3D.GetStart();
            Point3D end = baseSegment3D.GetEnd();
            Segment3D loweredSegment3D = new Segment3D(
                new Point3D(start.X, start.Y, targetZ),
                new Point3D(end.X, end.Y, targetZ));

            Face3D extended = Geometry.Spatial.Create.Face3D(loweredSegment3D, new Vector3D(0, 0, boundingBox3D.Max.Z - targetZ));
            if (extended == null || !extended.IsValid())
            {
                return false;
            }

            Adopt(extended);
            FastPathExtendCount++;
            return true;
        }

        /// <summary>The frozen legacy foot recovery (a horizontal cut just above the base) used ONLY by the
        /// rectangular fast path, so its byte-identical output is insulated from the public
        /// <see cref="GetBaseSegment"/>'s R7 change.</summary>
        private Segment3D LegacyBaseSegment(double tolerance)
        {
            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            if (boundingBox3D == null)
            {
                return null;
            }

            Plane basePlane = Geometry.Spatial.Create.Plane(boundingBox3D.Min.Z + tolerance);
            Segment3D baseSegment3D = Geometry.Spatial.Query.MaxIntersectionSegment3D(basePlane, face3D);
            if (baseSegment3D == null || baseSegment3D.GetLength() <= tolerance)
            {
                return null;
            }

            return baseSegment3D;
        }

        // The retry groups short edges, then checks the actual distance moved by every vertex.
        // A chain of individually short edges can span much more than the distance tolerance.
        private const double ShortEdgeFactor = 10.0;
        private const double MaximumWeldDisplacementFactor = 5.0;

        private static bool TryWeldExterior(Polygon original, double tolerance, out Polygon welded)
        {
            welded = null;
            NetTopologySuite.Geometries.Geometry originalMaterial = WallMaterial(original);
            if (originalMaterial == null)
            {
                return false;
            }
            Coordinate[] vertices = original.ExteriorRing.Coordinates;
            int count = vertices.Length - 1;
            double shortEdgeLimit = ShortEdgeFactor * tolerance;
            double maximumDisplacement = MaximumWeldDisplacementFactor * tolerance;
            bool[] joinNext = new bool[count];
            int start = -1;
            int shortEdges = 0;
            for (int i = 0; i < count; i++)
            {
                joinNext[i] = vertices[i].Distance(vertices[i + 1]) < shortEdgeLimit;
                if (joinNext[i])
                {
                    shortEdges++;
                }
                else
                {
                    start = (i + 1) % count;
                }
            }

            if (start < 0 || shortEdges == 0 || count - shortEdges < 3)
            {
                return false;
            }

            List<Coordinate> output = new List<Coordinate>(count - shortEdges + 1);
            List<LineString> affected = new List<LineString>();
            double displacement = 0;
            for (int begin = 0, end; begin < count; begin = end + 1)
            {
                end = begin;
                int firstIndex = (start + begin) % count;
                Coordinate first = vertices[firstIndex];
                double dx = 0, dy = 0;
                while (joinNext[(start + end) % count])
                {
                    end++;
                    Coordinate next = vertices[(start + end) % count];
                    dx += next.X - first.X;
                    dy += next.Y - first.Y;
                }

                if (begin == end)
                {
                    output.Add(first);
                    continue;
                }

                int runLength = end - begin + 1;
                Coordinate centre = new Coordinate(first.X + dx / runLength, first.Y + dy / runLength);
                for (int i = begin - 1; i <= end; i++)
                {
                    int index = (start + i + count) % count;
                    Coordinate vertex = vertices[index];
                    if (i >= begin)
                    {
                        double movement = vertex.Distance(centre);
                        if (movement > maximumDisplacement)
                        {
                            return false;
                        }
                        displacement = System.Math.Max(displacement, movement);
                    }
                    Coordinate next = vertices[index + 1];
                    if (!vertex.Equals2D(next))
                    {
                        affected.Add(original.Factory.CreateLineString(new[] { vertex, next }));
                    }
                }
                output.Add(centre);
            }

            output.Add(output[0]);
            LinearRing exterior = original.Factory.CreateLinearRing(output.ToArray());
            welded = original.Factory.CreatePolygon(exterior, Enumerable.Range(0, original.NumInteriorRings)
                .Select(i => (LinearRing)original.GetInteriorRingN(i)).ToArray());
            NetTopologySuite.Geometries.Geometry weldedMaterial = WallMaterial(welded);
            if (weldedMaterial == null)
            {
                return false;
            }

            // An incident edge between a moved endpoint and a retained endpoint deviates by no
            // more than the endpoint movement. Reject any lost material elsewhere in the face.
            NetTopologySuite.Geometries.Geometry lost = originalMaterial.Difference(weldedMaterial);
            return lost.Area <= tolerance * tolerance
                || lost.Difference(original.Factory.CreateMultiLineString(affected.ToArray()).Buffer(displacement + tolerance)).Area <= tolerance * tolerance;
        }

        private static Polygon PlanePolygon(Face3D face, Plane wallPlane, double tolerance, bool useStoredCoordinates = false)
        {
            double grid = System.Math.Min(Core.Tolerance.MicroDistance, tolerance / 16);
            LinearRing ConvertCoordinates(List<Geometry.Planar.Point2D> coordinates)
            {
                if (coordinates == null || coordinates.Count < 3
                    || coordinates.Any(p => p == null || double.IsNaN(p.X) || double.IsNaN(p.Y) || double.IsInfinity(p.X) || double.IsInfinity(p.Y)))
                {
                    return null;
                }

                if (useStoredCoordinates)
                {
                    Coordinate[] ring = new Coordinate[coordinates.Count + 1];
                    for (int i = 0; i < coordinates.Count; i++)
                    {
                        ring[i] = new Coordinate(coordinates[i].X, coordinates[i].Y);
                    }
                    ring[ring.Length - 1] = ring[0];
                    return new LinearRing(ring);
                }
                return Geometry.Planar.Convert.ToNTS((Geometry.Planar.IClosed2D)new Geometry.Planar.Polygon2D(coordinates), grid);
            }

            LinearRing ConvertLoop(IClosedPlanar3D loop)
            {
                List<Point3D> points = (loop as ISegmentable3D)?.GetPoints();
                if (points == null || points.Count < 3 || points.Any(p => p == null || System.Math.Abs(wallPlane.Distance(p)) > tolerance))
                {
                    return null;
                }
                return ConvertCoordinates(points.ConvertAll(p => wallPlane.Convert(wallPlane.Project(p))));
            }

            LinearRing shell;
            List<LinearRing> holes;
            if (useStoredCoordinates)
            {
                // Weld against the original 2D vertices before rounding or plane conversion.
                // The displacement limit includes the entire change made by the retry.
                LinearRing StoredLoop(Geometry.Planar.IClosed2D loop) => ConvertCoordinates((loop as Geometry.Planar.ISegmentable2D)?.GetPoints());
                shell = StoredLoop(face.ExternalEdge2D);
                holes = (face.InternalEdge2Ds ?? new List<Geometry.Planar.IClosed2D>()).ConvertAll(StoredLoop);
            }
            else
            {
                shell = ConvertLoop(face.GetExternalEdge3D());
                holes = (face.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>()).ConvertAll(ConvertLoop);
            }

            if (shell == null || holes.Any(h => h == null))
            {
                return null;
            }
            Polygon polygon = shell.Factory.CreatePolygon(shell, holes.ToArray());
            return polygon.Area > 0 ? polygon : null;
        }

        private static NetTopologySuite.Geometries.Geometry WallMaterial(Polygon loops)
        {
            if (loops == null)
            {
                return null;
            }
            if (loops.IsValid)
            {
                return loops;
            }

            // SAM can retain a door opening that shares part of the wall boundary. NTS disallows
            // the shared edge in its interior-ring representation. Subtract the opening for the
            // material test only; the original hole loops are checked and retained separately.
            Polygon shell = loops.Factory.CreatePolygon((LinearRing)loops.ExteriorRing);
            if (!shell.IsValid)
            {
                return null;
            }

            List<Polygon> holes = new List<Polygon>(loops.NumInteriorRings);
            bool sharesShellEdge = false;
            for (int i = 0; i < loops.NumInteriorRings; i++)
            {
                Polygon hole = loops.Factory.CreatePolygon((LinearRing)loops.GetInteriorRingN(i));
                if (!hole.IsValid || hole.Area <= 0 || !shell.Covers(hole) || holes.Any(x => x.Intersection(hole).Area > 0))
                {
                    return null;
                }

                sharesShellEdge |= shell.Boundary.Intersection(hole.Boundary).Length > 0;
                holes.Add(hole);
            }
            if (!sharesShellEdge)
            {
                return null;
            }

            NetTopologySuite.Geometries.Geometry material = shell;
            foreach (Polygon hole in holes)
            {
                material = material.Difference(hole);
            }
            return material is Polygon && material.IsValid && material.Area > 0 ? material : null;
        }

        private static bool CoversMaterial(NetTopologySuite.Geometries.Geometry original, NetTopologySuite.Geometries.Geometry result, double tolerance)
        {
            if (result.Covers(original))
            {
                return true;
            }

            NetTopologySuite.Geometries.Geometry loss = original.Difference(result);
            double areaTolerance = tolerance * tolerance;
            if (loss.Area <= areaTolerance)
            {
                return true;
            }
            return loss.Area <= original.Length * tolerance + areaTolerance
                && loss.Difference(result.Buffer(tolerance)).Area <= areaTolerance;
        }

        private static bool PreservesOpenings(Polygon original, Polygon result, double tolerance)
        {
            if (original.NumInteriorRings != result.NumInteriorRings)
            {
                return false;
            }
            List<Polygon> apertures = Enumerable.Range(0, result.NumInteriorRings)
                .Select(i => result.Factory.CreatePolygon((LinearRing)result.GetInteriorRingN(i))).ToList();
            for (int i = 0; i < original.NumInteriorRings; i++)
            {
                Polygon opening = original.Factory.CreatePolygon((LinearRing)original.GetInteriorRingN(i));
                int match = apertures.FindIndex(x => CoversMaterial(opening, x, tolerance) && CoversMaterial(x, opening, tolerance));
                if (match < 0)
                {
                    return false;
                }
                apertures.RemoveAt(match);
            }
            return true;
        }

        internal static bool PreservesExtendBoundary(Face3D original, Face3D result, double tolerance, Face3D openingSource = null)
        {
            if (original == null || result == null || !(tolerance > 0) || double.IsInfinity(tolerance))
            {
                return false;
            }
            try
            {
                Plane wallPlane = original.GetPlane();
                if (wallPlane == null)
                {
                    return false;
                }
                Polygon input = PlanePolygon(original, wallPlane, tolerance);
                Polygon output = PlanePolygon(result, wallPlane, tolerance);
                NetTopologySuite.Geometries.Geometry inputMaterial = WallMaterial(input);
                NetTopologySuite.Geometries.Geometry outputMaterial = WallMaterial(output);
                Polygon openings = openingSource == null ? input : PlanePolygon(openingSource, wallPlane, tolerance);
                return inputMaterial != null && outputMaterial != null && openings != null
                    && PreservesOpenings(openings, output, tolerance) && CoversMaterial(inputMaterial, outputMaterial, tolerance);
            }
            catch (TopologyException)
            {
                return false;
            }
            catch (System.ArgumentException)
            {
                return false;
            }
        }

        internal static Face3D WeldExteriorForExtend(Face3D original, double tolerance)
        {
            if (original == null || !(tolerance > 0) || double.IsInfinity(tolerance))
            {
                return null;
            }
            try
            {
                Plane wallPlane = original.GetPlane();
                Polygon input = wallPlane == null ? null : PlanePolygon(original, wallPlane, tolerance, useStoredCoordinates: true);
                if (input == null || !TryWeldExterior(input, tolerance, out Polygon welded))
                {
                    return null;
                }

                List<Geometry.Planar.Point2D> points = welded.ExteriorRing.Coordinates.Take(welded.ExteriorRing.NumPoints - 1)
                    .Select(x => new Geometry.Planar.Point2D(x.X, x.Y)).ToList();
                Face3D retry = Face3D.Create(wallPlane, new Geometry.Planar.Polygon2D(points), original.InternalEdge2Ds);
                Polygon retryPolygon = retry == null ? null : PlanePolygon(retry, wallPlane, tolerance, useStoredCoordinates: true);
                return WallMaterial(retryPolygon) != null && PreservesOpenings(input, retryPolygon, tolerance) ? retry : null;
            }
            catch (TopologyException)
            {
                return null;
            }
            catch (System.ArgumentException)
            {
                return null;
            }
        }

        private static Face3D ExtendWithFallback(Face3D original, Plane target, double tolerance, out bool coverageRefused)
        {
            Face3D result = original.Extend(target, Core.Tolerance.Angle, tolerance);
            coverageRefused = result != null && result.IsValid();
            if (coverageRefused && PreservesExtendBoundary(original, result, tolerance))
            {
                coverageRefused = false;
                return result;
            }

            Face3D welded = WeldExteriorForExtend(original, tolerance);
            Face3D retry = welded?.Extend(target, Core.Tolerance.Angle, tolerance);
            if (retry != null && retry.IsValid())
            {
                if (PreservesExtendBoundary(welded, retry, tolerance, original))
                {
                    coverageRefused = false;
                    return retry;
                }
                coverageRefused = true;
            }
            return null;
        }

        private void RecordExtendRefused(string operation)
        {
            AddExtendDiagnostic($"SAM_OCCT_EXTEND3D_RISKY: {operation} refused because wall boundary or openings would change (left unchanged).",
                OcctDiagnosticSeverity.Warning);
        }

        /// <summary>Extends the face to <paramref name="targetPlane"/> in its own plane, preserving profile,
        /// openings and supporting plane. Records a hole-drop diagnostic if an opening is lost (never happens
        /// for a union-only extend, but checked for safety).</summary>
        private bool ExtendToPlane(Plane targetPlane, double tolerance)
        {
            int holesBefore = face3D.GetInternalEdge3Ds()?.Count ?? 0;
            Face3D extended = ExtendWithFallback(face3D, targetPlane, tolerance, out bool coverageRefused);
            if (extended == null)
            {
                if (coverageRefused)
                {
                    RecordExtendRefused("extend");
                }
                return false;
            }

            RecordHoleDrop(holesBefore, extended, "extend");
            Adopt(extended);
            PlaneOpsExtendCount++;
            return true;
        }

        /// <summary>
        /// E2 core (shared by <see cref="ExtendTopToPlane"/>/<see cref="ExtendBottomToPlane"/>).
        /// <paramref name="up"/> selects the grow direction: true extends the top upward to a roof/ceiling,
        /// false extends the base downward to a floor. <paramref name="capExtremeZ"/> is the cap's REAL
        /// extreme elevation (bbox Max.Z above / Min.Z below), the clamp that bounds the sloped target.
        /// </summary>
        /// <remarks>
        /// E2 review rewrite: the first implementation reused <c>Query.Extend</c> (extend to the offset
        /// plane's intersection line via extreme perpendicular projections). That construction is correct
        /// ONLY for a horizontal target line (E1's use): on an INCLINED line the perpendicular is oblique, so
        /// the union (a) spills sideways in plan past the wall's ends - lengthening the wall into
        /// neighbouring rooms, the room-merge vector - and (b) under-covers the high side as pitch grows (at
        /// 70 degrees the "extension" barely rose above the original top while reporting success). This
        /// version builds the extension explicitly COLUMN-WISE: a polygon spanning exactly the wall's own
        /// plan extent [uMin, uMax], from the anchor edge to the intersection line, with the line CLAMPED at
        /// the cap's real extreme +/- overshoot (so an extrapolated plane from a cap that only clips the
        /// wall's bbox corner cannot drag the wall past what the cap can trim - the pre-E2 scalar bound).
        /// No plan growth, full-span coverage at any pitch, holes preserved.
        /// </remarks>
        private bool ExtendToCapPlane(Plane capPlane, double capExtremeZ, double overshoot, bool up, double tolerance)
        {
            if (face3D == null || plane == null || capPlane == null)
            {
                return false;
            }

            Vector3D capNormal = capPlane.Normal?.Unit;
            Point3D capOrigin = capPlane.Origin;
            if (capNormal == null || capOrigin == null)
            {
                return false;
            }

            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            if (boundingBox3D == null)
            {
                return false;
            }

            // A (near) horizontal cap is a flat floor/ceiling: route to the scalar path so a plain rectangular
            // wall keeps the byte-identical rectangular fast path (the golden fixtures' flat levels) and any
            // other profile takes E1's extend-to-horizontal-plane. capOrigin.Z is the flat cap's elevation, so
            // the scalar target reproduces E1 (nearestCap.Max.Z +/- overshoot) exactly.
            double absNz = System.Math.Abs(capNormal.Z);
            if (absNz >= 1.0 - 1e-6)
            {
                double horizontalTargetZ = up ? capOrigin.Z + overshoot : capOrigin.Z - overshoot;
                return up ? ExtendTopTo(horizontalTargetZ, tolerance) : ExtendBottomTo(horizontalTargetZ, tolerance);
            }

            // A (near) vertical cap plane has no meaningful surface directly above/below the wall and gives a
            // near-parallel, unstable intersection with a vertical wall: nothing to extend to.
            if (absNz <= 1e-6)
            {
                return false;
            }

            // The wall's in-plane axes: u (horizontal, along the wall in plan) and w (in-plane up). Degenerate
            // u (a horizontal wall - not a wall) or degenerate w falls back to the scalar path.
            Vector3D wallNormal = plane.Normal?.Unit;
            if (wallNormal == null)
            {
                return false;
            }

            Vector3D uAxis = new Vector3D(-wallNormal.Y, wallNormal.X, 0);
            if (uAxis.Length <= 1e-9)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            uAxis = uAxis.Unit;
            Vector3D wAxis = wallNormal.CrossProduct(uAxis).Unit;
            if (System.Math.Abs(wAxis.Z) <= 1e-9)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            // Offset the cap plane along its own normal so its SURFACE moves in the grow direction (up in
            // world Z for a roof, down for a floor); the vertical shift over a fixed plan point is
            // overshoot/|normal.Z| - the wall overshoots the cap and the native kernel trims it back along
            // the true surface. The clamp below caps the total reach at the cap's real extreme + overshoot.
            double sign = capNormal.Z >= 0 ? 1.0 : -1.0;
            double delta = (up ? overshoot : -overshoot) * sign;
            Point3D offsetOrigin = capOrigin.GetMoved(capNormal * delta) as Point3D;
            if (offsetOrigin == null)
            {
                return false;
            }

            Plane offsetPlane = new Plane(offsetOrigin, capPlane.Normal);

            // Intersection line of the offset cap plane with the wall plane. Parallel (no line) -> scalar.
            PlanarIntersectionResult planarIntersectionResult = Geometry.Spatial.Create.PlanarIntersectionResult(plane, offsetPlane);
            Line3D line3D = planarIntersectionResult == null || !planarIntersectionResult.Intersecting ? null : planarIntersectionResult.GetGeometry3D<Line3D>();
            if (line3D?.Origin == null || line3D.Direction == null)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            // z(u): the line's height over plan-parameter u (u = p . uAxis). A line (near) vertical in the
            // wall plane (cap sloping along the wall's own direction ~ wall-parallel slope) has no usable
            // z-per-u - scalar fallback.
            Vector3D lineDirection = line3D.Direction.Unit;
            double dU = lineDirection.DotProduct(uAxis);
            if (System.Math.Abs(dU) <= 1e-9)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            Point3D lineOrigin = line3D.Origin;
            double lineOriginU = lineOrigin.X * uAxis.X + lineOrigin.Y * uAxis.Y;
            double slope = lineDirection.Z / dU;

            List<Point3D> boundaryPoint3Ds = BoundaryPoints(face3D);
            if (boundaryPoint3Ds == null || boundaryPoint3Ds.Count < 3)
            {
                return false;
            }

            double uMin = double.MaxValue, uMax = double.MinValue;
            foreach (Point3D point3D in boundaryPoint3Ds)
            {
                double u = point3D.X * uAxis.X + point3D.Y * uAxis.Y;
                if (u < uMin) uMin = u;
                if (u > uMax) uMax = u;
            }

            if (uMax - uMin <= tolerance)
            {
                return false;
            }

            double zA = lineOrigin.Z + (uMin - lineOriginU) * slope;
            double zB = lineOrigin.Z + (uMax - lineOriginU) * slope;

            // Diving guard: a cap plane crossing past the wall's OPPOSITE extreme within the wall's own span
            // (a steep roof passing below the base at one end, a floor rising above the top) cannot be a
            // whole-wall sloped target - scalar fallback (grows in the intended direction only).
            if (up ? System.Math.Min(zA, zB) < boundingBox3D.Min.Z + tolerance
                   : System.Math.Max(zA, zB) > boundingBox3D.Max.Z - tolerance)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            // Clamp at the cap's REAL extreme + overshoot: beyond it there is no cap surface to trim against,
            // so following the extrapolated plane further would build a phantom wall (E2 review finding A1).
            double clampZ = up ? capExtremeZ + overshoot : capExtremeZ - overshoot;
            double zAClamped = up ? System.Math.Min(zA, clampZ) : System.Math.Max(zA, clampZ);
            double zBClamped = up ? System.Math.Min(zB, clampZ) : System.Math.Max(zB, clampZ);

            // No-grow: the (clamped) target does not clear the wall's extreme anywhere on the span - the
            // conforming case, or a failed/afield target. The scalar path decides (it no-ops when the cap
            // surface over the wall centre does not clear the extreme either) - never a silent swallow.
            if (up ? System.Math.Max(zAClamped, zBClamped) <= boundingBox3D.Max.Z + tolerance
                   : System.Math.Min(zAClamped, zBClamped) >= boundingBox3D.Min.Z - tolerance)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            // The extension polygon, column-wise over exactly [uMin, uMax]: anchored at the wall's opposite
            // extreme, rising (dropping) to the clamped line - with the clamp crossing vertex when the line
            // pierces the clamp inside the span.
            double anchorZ = up ? boundingBox3D.Min.Z : boundingBox3D.Max.Z;
            List<Point3D> extension3Ds = new List<Point3D>
            {
                InPlanePoint(uAxis, wAxis, uMin, anchorZ),
                InPlanePoint(uAxis, wAxis, uMax, anchorZ),
                InPlanePoint(uAxis, wAxis, uMax, zBClamped)
            };

            bool crossesClamp = (zA - clampZ) * (zB - clampZ) < 0 && System.Math.Abs(zB - zA) > 1e-12;
            if (crossesClamp)
            {
                double uStar = uMin + (clampZ - zA) * (uMax - uMin) / (zB - zA);
                extension3Ds.Add(InPlanePoint(uAxis, wAxis, uStar, clampZ));
            }

            extension3Ds.Add(InPlanePoint(uAxis, wAxis, uMin, zAClamped));

            // Union the extension with the existing boundary in the wall plane (holes carried through).
            List<Geometry.Planar.Point2D> extension2Ds = extension3Ds.ConvertAll(x => plane.Convert(x));
            Geometry.Planar.ISegmentable2D externalEdge2D = face3D.ExternalEdge2D as Geometry.Planar.ISegmentable2D;
            if (externalEdge2D == null || extension2Ds.Any(x => x == null))
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            List<Geometry.Planar.Polygon2D> polygon2Ds = Geometry.Planar.Query.Union(new List<Geometry.Planar.Polygon2D>
            {
                new Geometry.Planar.Polygon2D(externalEdge2D.GetPoints()),
                new Geometry.Planar.Polygon2D(extension2Ds)
            }, tolerance);

            if (polygon2Ds == null || polygon2Ds.Count == 0)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            if (polygon2Ds.Count > 1)
            {
                polygon2Ds.Sort((x, y) => y.GetArea().CompareTo(x.GetArea()));
            }

            Geometry.Planar.Polygon2D polygon2D = polygon2Ds[0];
            polygon2D.SetOrientation(Geometry.Planar.Query.Orientation(externalEdge2D.GetPoints()));

            int holesBefore = face3D.GetInternalEdge3Ds()?.Count ?? 0;
            Face3D extended = Face3D.Create(plane, polygon2D, face3D.InternalEdge2Ds);
            if (extended == null || !extended.IsValid())
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            BoundingBox3D extendedBox = extended.GetBoundingBox();
            if (extendedBox == null)
            {
                return false;
            }

            // Belt-and-braces: by construction the extension spans only [uMin, uMax] from the anchor to the
            // clamped line, so the opposite extreme and the plan extent are preserved; verify and refuse a
            // degenerate union rather than adopting it.
            if (up ? extendedBox.Min.Z < boundingBox3D.Min.Z - tolerance : extendedBox.Max.Z > boundingBox3D.Max.Z + tolerance)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            double grewTo = up ? extendedBox.Max.Z : extendedBox.Min.Z;
            double from = up ? boundingBox3D.Max.Z : boundingBox3D.Min.Z;
            if (up ? grewTo <= from + tolerance : grewTo >= from - tolerance)
            {
                return ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
            }

            string operation = up ? "extend to roof plane" : "extend to floor plane";
            if (!PreservesExtendBoundary(face3D, extended, tolerance))
            {
                int diagnosticCount = extendDiagnostics.Count;
                bool applied = ExtendToCapScalarFallback(capNormal, capOrigin, boundingBox3D, overshoot, up, tolerance);
                if (!applied && diagnosticCount == extendDiagnostics.Count)
                {
                    RecordExtendRefused(operation);
                }
                return applied;
            }

            RecordHoleDrop(holesBefore, extended, operation);
            Adopt(extended);
            PlaneOpsExtendCount++;
            return true;
        }

        /// <summary>
        /// Removes from a vertical extension the area that lies beyond an intermediate level (a floor or ceiling
        /// between the wall's opposite extreme and its extend target) in the columns where the
        /// <paramref name="original"/> wall itself does not continue past that level. A wall extends to its own
        /// cap; it does not grow through another storey's floor to reach a cap a storey away.
        /// <para>The extend constructions (<see cref="Spatial.Query.Extend(Face3D, Plane, double, double)"/> and
        /// the column-wise sloped-cap polygon) fill every notch between the outline and the target line. Within
        /// one storey that is intended (an M-top or gable lifted to the roof, a door notch closed to the floor),
        /// but a wall merged across storeys (Clean3D) whose lower storey is narrower would otherwise gain a wall
        /// where the lower storey has none.</para>
        /// </summary>
        /// <param name="original">The face before the extension; never reduced.</param>
        /// <param name="levels">Elevation of each intermediate level and the stretches of the wall (u from, u to; u =
        /// p . uAxis, the plan axis of the wall) where it stops the extension, and the walls crossing this one in the
        /// storey beyond it: the u of each and the elevations over which it has material at the junction (where that
        /// material runs to the crossing wall's own base or top, as far as that wall's own extend is verified to take it).</param>
        /// <param name="up">The direction of the extension.</param>
        /// <param name="band">Material of <paramref name="original"/> within this distance beyond a level does not
        /// count as continuing past it (the wall resting on, or overshooting, the level).</param>
        /// <param name="tolerance">Distance tolerance.</param>
        /// <returns>True when area was removed.</returns>
        internal bool ClipBeyondLevels(Face3D original, IList<(double Z, IList<(double From, double To)> Columns, IList<(double U, double ZMin, double ZMax)> Crossings)> levels, bool up, double band, double tolerance)
        {
            return ClipBeyondLevels(original, levels, up, band, tolerance, out _);
        }

        /// <summary>As the overload above; <paramref name="failed"/> is true when a clip was required and could not be made
        /// (<c>SAM_OCCT_EXTEND3D_LEVEL_CLIP_FAILED</c>): the face is then left as extended.</summary>
        internal bool ClipBeyondLevels(Face3D original, IList<(double Z, IList<(double From, double To)> Columns, IList<(double U, double ZMin, double ZMax)> Crossings)> levels, bool up, double band, double tolerance, out bool failed)
        {
            failed = false;
            if (original == null || face3D == null || plane == null || levels == null || levels.Count == 0 || ReferenceEquals(original, face3D))
            {
                return false;
            }

            Vector3D wallNormal = plane.Normal?.Unit;
            Vector3D uAxis = wallNormal == null ? null : new Vector3D(-wallNormal.Y, wallNormal.X, 0);
            if (uAxis == null || uAxis.Length <= 1e-9)
            {
                return false;
            }

            uAxis = uAxis.Unit;
            Vector3D wAxis = wallNormal.CrossProduct(uAxis).Unit;
            if (System.Math.Abs(wAxis.Z) <= 1e-9)
            {
                return false;
            }

            Geometry.Planar.Face2D original2D = plane.Convert(original);
            Geometry.Planar.Face2D extended2D = plane.Convert(face3D);
            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            List<Point3D> boundaryPoint3Ds = BoundaryPoints(face3D);
            if (original2D == null || extended2D == null || boundingBox3D == null || boundaryPoint3Ds == null || boundaryPoint3Ds.Count < 3)
            {
                return false;
            }

            double uMin = boundaryPoint3Ds.Min(x => U(x, uAxis)) - 1, uMax = boundaryPoint3Ds.Max(x => U(x, uAxis)) + 1;
            double zMin = boundingBox3D.Min.Z - 1, zMax = boundingBox3D.Max.Z + 1;

            List<Geometry.Planar.Face2D> shadows = new List<Geometry.Planar.Face2D>();
            foreach ((double z, IList<(double From, double To)> columns, IList<(double U, double ZMin, double ZMax)> crossings) in levels)
            {
                // Beyond the level: below it for a downward extension, above it for an upward one.
                double from = up ? z + band + tolerance : zMin;
                double to = up ? zMax : z - band - tolerance;
                if (to - from <= tolerance)
                {
                    continue;
                }

                // Columns where the original wall continues past the level keep their extension.
                List<(double From, double To)> continuing = new List<(double, double)>();
                Geometry.Planar.Face2D beyond = Column(uAxis, wAxis, uMin, uMax, from, to);
                foreach (Geometry.Planar.Face2D face2D in beyond == null ? new List<Geometry.Planar.Face2D>() : Geometry.Planar.Query.Intersection(original2D, beyond, tolerance) ?? new List<Geometry.Planar.Face2D>())
                {
                    List<double> us = (face2D?.ExternalEdge2D as Geometry.Planar.ISegmentable2D)?.GetPoints()?.ConvertAll(x => U(plane.Convert(x), uAxis));
                    if (us != null && us.Count != 0 && face2D.GetArea() > tolerance)
                    {
                        continuing.Add((us.Min(), us.Max()));
                    }
                }

                continuing = PlanIntervals.Normalise(continuing, tolerance);
                List<(double From, double To)> free = PlanIntervals.Difference(columns, continuing, tolerance);

                // A junction keeps its extension too: the stretch from where the original continues up to the line of a
                // wall crossing this one in the storey beyond the level (the wall stopping short of it there), up to the
                // wall's lateral reach, over the elevations at which the crossing wall has material at the junction. A
                // stretch without a crossing wall is an intentional set-back or void, however narrow, and is clipped; so
                // are the elevations at which the crossing wall does not meet this wall's line (an opening there).
                List<(double From, double To, double ZFrom, double ZTo)> junctions = new List<(double, double, double, double)>();
                foreach ((double freeFrom, double freeTo) in free)
                {
                    bool fromContinuing = continuing.Any(x => System.Math.Abs(x.To - freeFrom) <= tolerance);
                    bool toContinuing = continuing.Any(x => System.Math.Abs(x.From - freeTo) <= tolerance);
                    foreach ((double crossing, double crossingZMin, double crossingZMax) in crossings ?? new List<(double, double, double)>())
                    {
                        double zFrom = System.Math.Max(from, crossingZMin), zTo = System.Math.Min(to, crossingZMax);
                        if (zTo - zFrom <= tolerance)
                        {
                            continue;
                        }

                        if (fromContinuing && crossing > freeFrom + tolerance && crossing <= freeTo + tolerance && crossing - freeFrom <= MaxExtension + tolerance)
                        {
                            junctions.Add((freeFrom, System.Math.Min(freeTo, crossing), zFrom, zTo));
                        }

                        if (toContinuing && crossing < freeTo - tolerance && crossing >= freeFrom - tolerance && freeTo - crossing <= MaxExtension + tolerance)
                        {
                            junctions.Add((System.Math.Max(freeFrom, crossing), freeTo, zFrom, zTo));
                        }
                    }
                }

                foreach ((double freeFrom, double freeTo) in PlanIntervals.Difference(free, junctions.Select(x => (x.From, x.To)), tolerance))
                {
                    AddColumn(shadows, uAxis, wAxis, freeFrom, freeTo, from, to, tolerance);
                }

                // Within the junction stretches, the elevations no crossing wall's material covers (intervals of elevation).
                List<double> breaks = junctions.SelectMany(x => new[] { x.From, x.To }).Distinct().OrderBy(x => x).ToList();
                for (int i = 0; i + 1 < breaks.Count; i++)
                {
                    double uFrom = breaks[i], uTo = breaks[i + 1], u = 0.5 * (uFrom + uTo);
                    List<(double From, double To)> material = junctions.Where(x => x.From <= u && x.To >= u).Select(x => (x.ZFrom, x.ZTo)).ToList();
                    if (uTo - uFrom <= tolerance || material.Count == 0)
                    {
                        continue;
                    }

                    foreach ((double zFrom, double zTo) in PlanIntervals.Difference(new[] { (from, to) }, material, tolerance))
                    {
                        AddColumn(shadows, uAxis, wAxis, uFrom, uTo, zFrom, zTo, tolerance);
                    }
                }
            }

            if (shadows.Count == 0)
            {
                return false;
            }

            // Only the extension is clipped: what is removed is the extension's part in the shadows, never material the wall
            // had before the extend, whatever the shadows overlap. (SAM's planar Difference returns null for an empty result
            // as well as on failure, so null reads as empty here.)
            // Every residual piece - an addition, a removed part of one, original material missing from the result, a piece
            // left apart from the wall - is judged by its own width (IsSliver): noise of the planar operations is a
            // sliver along an edge, however long the wall.
            List<Geometry.Planar.Face2D> additions = (Geometry.Planar.Query.Difference(extended2D, original2D, tolerance) ?? new List<Geometry.Planar.Face2D>()).FindAll(x => x != null && !IsSliver(x, tolerance));

            // Nothing but slivers removed (a shadow grazing the extension's edge): no clip. Softhouse wall #17: a graze removed
            // 1e-5 m2 along the wall; compared as an area with the 1e-6 m distance tolerance it read as a clip.
            List<Geometry.Planar.Face2D> removed = additions.SelectMany(x => shadows.SelectMany(y => Geometry.Planar.Query.Intersection(x, y, tolerance) ?? new List<Geometry.Planar.Face2D>())).Where(x => x != null && !IsSliver(x, tolerance)).ToList();
            if (removed.Count == 0)
            {
                return false;
            }

            // The clipped face is the extended face cut by the removed pieces - a local cut where the extension is removed.
            // It is not re-assembled from the original and the kept extension pieces: such a union can leave a crack of the
            // tolerance's width between pieces whose shared edge is offset by it (AdjacencyCluster-home #20 on the Clean3D ->
            // Extend3D path: a 1 um slit down the wall from its top, through which the native build lost every room along
            // it). The wall is one face, the piece holding the original; a kept extension piece not connected to it is
            // reported, never dropped silently. A clip that cannot keep the whole original (beyond slivers) or gives an
            // invalid face is not made.
            List<Geometry.Planar.Face2D> united = (Geometry.Planar.Query.Difference(extended2D, removed, tolerance) ?? new List<Geometry.Planar.Face2D>()).FindAll(x => x != null && !IsSliver(x, tolerance));
            Geometry.Planar.Face2D kept = united.OrderByDescending(x => x.GetArea()).FirstOrDefault();
            List<Geometry.Planar.Face2D> lost = kept == null ? null : (Geometry.Planar.Query.Difference(original2D, kept, tolerance) ?? new List<Geometry.Planar.Face2D>()).FindAll(x => x != null && !IsSliver(x, tolerance));
            Face3D clipped = null;
            string failure = null;
            if (lost == null || lost.Count != 0)
            {
                failure = string.Format(System.Globalization.CultureInfo.InvariantCulture, "the clipped face would not hold the whole original wall: {0:0.######} m2 of it left out", lost == null ? original2D.GetArea() : lost.Sum(x => x.GetArea()));
            }
            else
            {
                clipped = plane.Convert(kept);
                if (clipped == null || !clipped.IsValid())
                {
                    failure = "the clipped face is not valid";
                }
            }

            if (failure != null)
            {
                failed = true;
                return ClipFailed(levels, up, failure);
            }

            List<Geometry.Planar.Face2D> discarded = united.OrderByDescending(x => x.GetArea()).Skip(1).ToList();

            List<Point3D> removedPoints = (Geometry.Planar.Query.Difference(extended2D, kept, tolerance) ?? new List<Geometry.Planar.Face2D>())
                .FindAll(x => x != null)
                .SelectMany(x => (x.ExternalEdge2D as Geometry.Planar.ISegmentable2D)?.GetPoints() ?? new List<Geometry.Planar.Point2D>())
                .Select(x => plane.Convert(x))
                .ToList();
            BoundingBox3D removedBox = removedPoints.Count == 0 ? null : new BoundingBox3D(removedPoints);
            double removedArea = extended2D.GetArea() - kept.GetArea();

            RecordHoleDrop(original.GetInternalEdge3Ds()?.Count ?? 0, clipped, "clip beyond level");
            Adopt(clipped);
            LevelClipCount++;
            AddExtendDiagnostic(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "SAM_OCCT_EXTEND3D_LEVEL_CLIP: panel (#{0}) {1} extension kept from growing past the level(s) at z = {2} where the wall does not continue: {3:0.###} m2 removed{4}.",
                SourceIndices?.FirstOrDefault() ?? -1, up ? "top" : "bottom",
                string.Join(", ", levels.Select(x => x.Z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Distinct()), removedArea,
                removedBox == null ? string.Empty : string.Format(System.Globalization.CultureInfo.InvariantCulture, " within ({0:0.###}, {1:0.###}, {2:0.###})-({3:0.###}, {4:0.###}, {5:0.###})", removedBox.Min.X, removedBox.Min.Y, removedBox.Min.Z, removedBox.Max.X, removedBox.Max.Y, removedBox.Max.Z)), OcctDiagnosticSeverity.Info);
            if (discarded.Count != 0)
            {
                // The clip is made and removes only extension: the result is usable, but a permitted extension piece (a
                // junction or continuation fill) is missing, so the wall may leave an opening there - a Warning.
                BoundingBox3D discardedBox = new BoundingBox3D(discarded.SelectMany(x => (x.ExternalEdge2D as Geometry.Planar.ISegmentable2D)?.GetPoints() ?? new List<Geometry.Planar.Point2D>()).Select(x => plane.Convert(x)).ToList());
                AddExtendDiagnostic(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "SAM_OCCT_EXTEND3D_LEVEL_CLIP_PIECE_DROPPED: panel (#{0}) {1} extension: {2:0.###} m2 kept beside the level(s) at z = {3} is not connected to the wall and was dropped, within ({4:0.###}, {5:0.###}, {6:0.###})-({7:0.###}, {8:0.###}, {9:0.###}); the wall may leave an opening there.",
                    SourceIndices?.FirstOrDefault() ?? -1, up ? "top" : "bottom", discarded.Sum(x => x.GetArea()),
                    string.Join(", ", levels.Select(x => x.Z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Distinct()),
                    discardedBox.Min.X, discardedBox.Min.Y, discardedBox.Min.Z, discardedBox.Max.X, discardedBox.Max.Y, discardedBox.Max.Z), OcctDiagnosticSeverity.Warning);
            }

            return true;
        }

        /// <summary>Reports a required clip that could not be made (<c>SAM_OCCT_EXTEND3D_LEVEL_CLIP_FAILED</c>, an Error):
        /// the extension is kept whole, including where it grows past the level(s), so the wall may stand where the input
        /// has none. The caller marks the extend record of that extension (<see cref="ExtendRiskFlag.LevelClipFailed"/>).</summary>
        private bool ClipFailed(IList<(double Z, IList<(double From, double To)> Columns, IList<(double U, double ZMin, double ZMax)> Crossings)> levels, bool up, string reason)
        {
            AddExtendDiagnostic(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "SAM_OCCT_EXTEND3D_LEVEL_CLIP_FAILED: panel (#{0}) {1} extension past the level(s) at z = {2} could not be clipped ({3}); the extension is kept whole and may stand where the input has no wall.",
                SourceIndices?.FirstOrDefault() ?? -1, up ? "top" : "bottom",
                string.Join(", ", levels.Select(x => x.Z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Distinct()), reason), OcctDiagnosticSeverity.Error);
            return false;
        }

        /// <summary>True when <paramref name="face2D"/> is a sliver: its mean width - twice its area over the length of its
        /// boundary (outer and inner loops) - is within the distance <paramref name="tolerance"/>, the measure Clean3D's
        /// collapse test uses (<c>SnapStage.MeanWidth</c>). A strip w wide has mean width about w however long it is, so the
        /// judgement depends on the piece's own geometry, never on the size of the wall it came from. An empty piece is a
        /// sliver; a loop with no measurable length is not.</summary>
        private static bool IsSliver(Geometry.Planar.Face2D face2D, double tolerance)
        {
            if (face2D?.ExternalEdge2D == null)
            {
                return true;
            }

            double perimeter = Geometry.Planar.Query.Perimeter(face2D.ExternalEdge2D) + (face2D.InternalEdge2Ds ?? new List<Geometry.Planar.IClosed2D>()).Sum(x => Geometry.Planar.Query.Perimeter(x));
            if (double.IsNaN(perimeter))
            {
                return false;
            }

            return perimeter <= 0 || 2 * face2D.GetArea() / perimeter <= tolerance;
        }

        private static double U(Point3D point3D, Vector3D uAxis)
        {
            return point3D.X * uAxis.X + point3D.Y * uAxis.Y;
        }

        /// <summary>The rectangle of this panel's plane spanning plan parameters [<paramref name="uFrom"/>,
        /// <paramref name="uTo"/>] and elevations [<paramref name="zFrom"/>, <paramref name="zTo"/>].</summary>
        private Geometry.Planar.Face2D Column(Vector3D uAxis, Vector3D wAxis, double uFrom, double uTo, double zFrom, double zTo)
        {
            List<Geometry.Planar.Point2D> point2Ds = new List<Point3D>
            {
                InPlanePoint(uAxis, wAxis, uFrom, zFrom), InPlanePoint(uAxis, wAxis, uTo, zFrom),
                InPlanePoint(uAxis, wAxis, uTo, zTo), InPlanePoint(uAxis, wAxis, uFrom, zTo)
            }.ConvertAll(x => plane.Convert(x));

            return point2Ds.Any(x => x == null) ? null : Geometry.Planar.Create.Face2D(new Geometry.Planar.Polygon2D(point2Ds), null);
        }

        private void AddColumn(List<Geometry.Planar.Face2D> face2Ds, Vector3D uAxis, Vector3D wAxis, double uFrom, double uTo, double zFrom, double zTo, double tolerance)
        {
            if (uTo - uFrom <= tolerance)
            {
                return;
            }

            Geometry.Planar.Face2D face2D = Column(uAxis, wAxis, uFrom, uTo, zFrom, zTo);
            if (face2D != null)
            {
                face2Ds.Add(face2D);
            }
        }

        /// <summary>A point in this panel's plane with plan-parameter <paramref name="u"/> (its projection on
        /// <paramref name="uAxis"/>) and world elevation <paramref name="z"/> - the column-wise coordinates
        /// <see cref="ExtendToCapPlane"/> builds its extension polygon from. <paramref name="wAxis"/> is the
        /// in-plane up axis (non-degenerate Z-component guaranteed by the caller).</summary>
        private Point3D InPlanePoint(Vector3D uAxis, Vector3D wAxis, double u, double z)
        {
            Point3D origin = plane.Origin;
            double a = u - (origin.X * uAxis.X + origin.Y * uAxis.Y);
            double b = (z - origin.Z) / wAxis.Z;
            return new Point3D(
                origin.X + uAxis.X * a + wAxis.X * b,
                origin.Y + uAxis.Y * a + wAxis.Y * b,
                origin.Z + wAxis.Z * b);
        }

        /// <summary>Scalar-Z fallback shared by the parallel-cap and base/top-preservation guards of
        /// <see cref="ExtendToCapPlane"/>: extend to the cap surface directly over the wall's plan centre
        /// (offset by <paramref name="overshoot"/> in the grow direction), which grows the wall in that
        /// direction only. Mirrors E1's flat-target behaviour for a cap that cannot be used as a sloped plane
        /// target here. Returns false when the cap surface does not actually clear the wall's current extreme.</summary>
        private bool ExtendToCapScalarFallback(Vector3D capNormal, Point3D capOrigin, BoundingBox3D boundingBox3D, double overshoot, bool up, double tolerance)
        {
            if (System.Math.Abs(capNormal.Z) <= 1e-9)
            {
                return false;
            }

            double centreX = 0.5 * (boundingBox3D.Min.X + boundingBox3D.Max.X);
            double centreY = 0.5 * (boundingBox3D.Min.Y + boundingBox3D.Max.Y);
            double capZ = capOrigin.Z - ((capNormal.X * (centreX - capOrigin.X)) + (capNormal.Y * (centreY - capOrigin.Y))) / capNormal.Z;
            double targetZ = up ? capZ + overshoot : capZ - overshoot;
            return up ? ExtendTopTo(targetZ, tolerance) : ExtendBottomTo(targetZ, tolerance);
        }

        private bool SetVerticalFootprintPlaneOps(Geometry.Planar.Point2D newStart, Geometry.Planar.Point2D newEnd, double tolerance)
        {
            double dx = newEnd.X - newStart.X, dy = newEnd.Y - newStart.Y;
            double length = System.Math.Sqrt(dx * dx + dy * dy);
            if (length <= tolerance)
            {
                return false;
            }

            double ux = dx / length, uy = dy / length;
            double tStart = newStart.X * ux + newStart.Y * uy;
            double tEnd = newEnd.X * ux + newEnd.Y * uy;
            double tMin = System.Math.Min(tStart, tEnd), tMax = System.Math.Max(tStart, tEnd);

            if (!TryMovePlanEnd(face3D, ux, uy, tMin, true, tolerance, out Face3D first, out string firstOperation, out bool firstRefused))
            {
                if (firstRefused)
                {
                    RecordExtendRefused(firstOperation);
                }
                return false;
            }

            if (!TryMovePlanEnd(first, ux, uy, tMax, false, tolerance, out Face3D second, out string secondOperation, out bool secondRefused))
            {
                if (secondRefused)
                {
                    RecordExtendRefused(secondOperation);
                }
                return false;
            }

            if (firstOperation == null && secondOperation == null)
            {
                return false;
            }

            // Both ends succeeded. Publish their effects together, including trim telemetry.
            if (firstOperation != null)
            {
                RecordHoleDrop(face3D.GetInternalEdge3Ds()?.Count ?? 0, first, firstOperation);
                PlaneOpsExtendCount++;
            }
            if (secondOperation != null)
            {
                RecordHoleDrop(first.GetInternalEdge3Ds()?.Count ?? 0, second, secondOperation);
                PlaneOpsExtendCount++;
            }
            Adopt(second);
            return true;
        }

        /// <summary>Calculates one footprint end on a working face. A null operation indicates a no-op.</summary>
        private static bool TryMovePlanEnd(Face3D input, double ux, double uy, double targetParameter, bool keepGreater, double tolerance,
            out Face3D result, out string operation, out bool coverageRefused)
        {
            result = input;
            operation = null;
            coverageRefused = false;
            List<Point3D> point3Ds = BoundaryPoints(input);
            if (point3Ds == null || point3Ds.Count < 3)
            {
                return false;
            }

            double currentMin = double.MaxValue, currentMax = double.MinValue;
            foreach (Point3D point3D in point3Ds)
            {
                if (point3D == null)
                {
                    continue;
                }

                double parameter = point3D.X * ux + point3D.Y * uy;
                if (parameter < currentMin) currentMin = parameter;
                if (parameter > currentMax) currentMax = parameter;
            }

            double edge = keepGreater ? currentMin : currentMax;
            if (System.Math.Abs(targetParameter - edge) <= tolerance)
            {
                return true; // this end already at the target
            }

            // Vertical plane {p : p·u == targetParameter}; normal is the horizontal plan axis.
            Plane cuttingPlane = new Plane(new Point3D(ux * targetParameter, uy * targetParameter, 0), new Vector3D(ux, uy, 0));
            bool lengthen = keepGreater ? targetParameter < currentMin : targetParameter > currentMax;
            if (lengthen)
            {
                operation = "footprint extend";
                result = ExtendWithFallback(input, cuttingPlane, tolerance, out coverageRefused);
                return result != null;
            }

            List<Face3D> pieces = input.Cut(cuttingPlane, out List<Face3D> above, out List<Face3D> below, tolerance);
            if (pieces == null)
            {
                return false;
            }

            // The body is above the cut for the minimum end and below it for the maximum end.
            operation = "footprint trim";
            result = LargestValid(keepGreater ? above : below);
            return result != null;
        }

        private static Face3D LargestValid(List<Face3D> face3Ds)
        {
            Face3D best = null;
            double bestArea = double.MinValue;
            foreach (Face3D face3D in face3Ds ?? new List<Face3D>())
            {
                if (face3D == null || !face3D.IsValid())
                {
                    continue;
                }

                double area = face3D.GetArea();
                if (area > bestArea)
                {
                    bestArea = area;
                    best = face3D;
                }
            }

            return best;
        }

        private void Adopt(Face3D newFace3D)
        {
            face3D = newFace3D;
            plane = newFace3D.GetPlane();
            contactEvidence = null; // every Adopt caller rewrites the in-plane boundary (grow, extend, trim, move of a run)
        }

        private void RecordHoleDrop(int holesBefore, Face3D result, string operation)
        {
            int holesAfter = result.GetInternalEdge3Ds()?.Count ?? 0;
            if (holesAfter >= holesBefore)
            {
                return;
            }

            HoleDroppedCount += holesBefore - holesAfter;
            AddExtendDiagnostic(string.Format(
                "SAM_OCCT_EXTEND3D_HOLE_DROPPED: {0} of {1} internal opening(s) dropped or clipped to the boundary during {2}.",
                holesBefore - holesAfter, holesBefore, operation), OcctDiagnosticSeverity.Info);
        }

        /// <summary>Records one <see cref="ExtendDiagnostics"/> line with the severity its producer states.</summary>
        private void AddExtendDiagnostic(string text, OcctDiagnosticSeverity severity)
        {
            extendDiagnostics.Add(text);
            extendDiagnosticSeverities.Add(severity);
        }

        private static IClosedPlanar3D ProjectLoop(IClosedPlanar3D loop, Plane backerPlane)
        {
            List<Point3D> point3Ds = (loop as ISegmentable3D)?.GetPoints();
            if (point3Ds == null || point3Ds.Count < 3)
            {
                return null;
            }

            List<Point3D> projected = point3Ds.Select(backerPlane.Project).ToList();
            return new Polygon3D(projected);
        }

        internal static List<Point3D> BoundaryPoints(Face3D face3D)
        {
            return (face3D?.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
        }

        /// <summary>True when <paramref name="wall"/> borders the outline <paramref name="points"/> in plan: across the wall's line and
        /// along it, the two extents overlap once the outline is grown by <paramref name="reach"/>. Measured in the wall's own axes:
        /// a world-aligned box of a rotated outline reaches walls the outline itself does not, and a cap then grew towards them
        /// (SAM-BIM/SAM_OCCT#93).</summary>
        internal static bool BordersInPlan(List<Point3D> points, SnappedPanel wall, double reach)
        {
            Vector3D normal = wall?.plane?.Normal?.Unit;
            List<Point3D> wallPoints = BoundaryPoints(wall?.face3D);
            if (normal == null || points == null || points.Count == 0 || wallPoints == null || wallPoints.Count == 0)
            {
                return false;
            }

            double length = System.Math.Sqrt(normal.X * normal.X + normal.Y * normal.Y);
            if (length <= 1e-9)
            {
                return false; // a horizontal panel has no line in plan
            }

            double x = normal.X / length, y = normal.Y / length;
            return Overlap(p => p.X * x + p.Y * y) && Overlap(p => p.Y * x - p.X * y);

            bool Overlap(System.Func<Point3D, double> coordinate)
            {
                return points.Min(coordinate) - reach <= wallPoints.Max(coordinate) && points.Max(coordinate) + reach >= wallPoints.Min(coordinate);
            }
        }

        /// <summary>The plan distance between the external outlines of two (non-vertical) panels, zero when they overlap;
        /// <see cref="double.MaxValue"/> when either has no usable outline.</summary>
        internal static double PlanDistance(SnappedPanel a, SnappedPanel b)
        {
            Polygon polygonA = PlanPolygon(a?.face3D), polygonB = PlanPolygon(b?.face3D);
            return polygonA == null || polygonB == null ? double.MaxValue : polygonA.Distance(polygonB);
        }

        private static Polygon PlanPolygon(Face3D face3D)
        {
            List<Coordinate> coordinates = BoundaryPoints(face3D)?.Select(x => new Coordinate(x.X, x.Y)).ToList();
            if (coordinates == null || coordinates.Count < 3)
            {
                return null;
            }

            if (!coordinates[0].Equals2D(coordinates[coordinates.Count - 1]))
            {
                coordinates.Add(coordinates[0].Copy());
            }

            return coordinates.Count < 4 ? null : capOverlapFactory.CreatePolygon(coordinates.ToArray());
        }

        /// <summary>The corners of the closed loop <paramref name="points"/>: the vertices lying within <paramref name="tolerance"/> of
        /// the straight line between their neighbours, and between them, are left out. Never fewer than three points.</summary>
        internal static List<Point3D> Corners(List<Point3D> points, double tolerance)
        {
            if (points == null || points.Count < 4)
            {
                return points;
            }

            List<Point3D> result = new List<Point3D>(points);
            int i = 0;
            while (i < result.Count && result.Count > 3)
            {
                Point3D previous = result[(i - 1 + result.Count) % result.Count];
                Point3D next = result[(i + 1) % result.Count];
                Vector3D span = new Vector3D(previous, next);
                Vector3D offset = new Vector3D(previous, result[i]);
                double length = span.Length;
                double along = offset.DotProduct(span);
                if (length > tolerance && offset.CrossProduct(span).Length / length <= tolerance && along >= 0 && along <= length * length)
                {
                    result.RemoveAt(i);
                }
                else
                {
                    i++;
                }
            }

            return result;
        }

        /// <summary><paramref name="face3D"/> without zero-width spikes in its loops (<see cref="WithoutSpikes(List{Point3D}, double)"/>);
        /// the same instance when it has none or when the result would not be a valid face.</summary>
        internal static Face3D WithoutSpikes(Face3D face3D, double tolerance)
        {
            bool changed = false;
            IClosedPlanar3D Clean(IClosedPlanar3D loop)
            {
                List<Point3D> points = (loop as ISegmentable3D)?.GetPoints();
                List<Point3D> cleaned = WithoutSpikes(points, tolerance);
                if (points == null || cleaned.Count == points.Count)
                {
                    return loop;
                }

                changed = true;
                return new Polygon3D(cleaned);
            }

            IClosedPlanar3D external = face3D?.GetExternalEdge3D();
            if (external == null)
            {
                return face3D;
            }

            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D> { Clean(external) };
            loops.AddRange((face3D.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>()).Select(Clean));
            Face3D result = changed ? Geometry.Spatial.Face3D.Create(loops) : null;
            return result != null && result.IsValid() ? result : face3D;
        }

        /// <summary>The closed loop <paramref name="points"/> without the vertices at which it turns back on itself: such a vertex is
        /// the tip of a spike of no width, one of its neighbours lying within <paramref name="tolerance"/> of the edge to the other.
        /// The enclosed area does not change. Never fewer than three points.</summary>
        internal static List<Point3D> WithoutSpikes(List<Point3D> points, double tolerance)
        {
            if (points == null || points.Count < 4)
            {
                return points;
            }

            List<Point3D> result = new List<Point3D>(points);
            int i = 0;
            while (i < result.Count && result.Count > 3)
            {
                Vector3D back = new Vector3D(result[i], result[(i - 1 + result.Count) % result.Count]);
                Vector3D ahead = new Vector3D(result[i], result[(i + 1) % result.Count]);
                double longer = System.Math.Max(back.Length, ahead.Length);
                if (back.Length > tolerance && ahead.Length > tolerance && back.DotProduct(ahead) > 0 && back.CrossProduct(ahead).Length / longer <= tolerance)
                {
                    result.RemoveAt(i);
                    i = System.Math.Max(0, i - 1); // the vertex before it may have become a tip
                }
                else
                {
                    i++;
                }
            }

            return result;
        }
    }
}
