// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Step X of SAM-BIM/SAM_OCCT#93, OD-5 (accepted by the owner on 15 December 2026): the cap overlap gates
    /// (<see cref="SnappedPanel.OverlapsInPlane"/>, <see cref="SnappedPanel.InPlaneOverlapRatio"/>,
    /// <see cref="SnappedPanel.InPlaneOverlapRatioVsSmaller"/>) read the exact overlap area of the two footprints, holes honoured,
    /// projected onto the pair's bisecting plane. Walls keep the #103/#104 footprint boxes. Every expected value below is
    /// derived by hand from the stated polygons.
    /// </summary>
    public class ExactCapOverlapTests
    {
        private static Face3D Quad(params Point3D[] points) => TestGeometry.CreatePlanarFace(points);

        /// <summary>Points (x, y) at elevation z turned by <paramref name="degrees"/> about the vertical axis through (1, -12) and
        /// moved by (dx, dy, dz).</summary>
        private static Point3D[] Place(double degrees, double dx, double dy, double dz, double z, params (double X, double Y)[] points)
        {
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            return points.Select(p => new Point3D(dx + 1 + ((p.X - 1) * cos) - ((p.Y + 12) * sin), dy - 12 + ((p.X - 1) * sin) + ((p.Y + 12) * cos), dz + z)).ToArray();
        }

        /// <summary>A horizontal cap with the given outline and holes (each a plan polygon), placed as <see cref="Place"/>.</summary>
        private static Face3D Holed(double degrees, double dx, double dy, double dz, double z, (double X, double Y)[] outline, params (double X, double Y)[][] holes)
        {
            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D> { new Polygon3D(Place(degrees, dx, dy, dz, z, outline).ToList()) };
            loops.AddRange(holes.Select(h => new Polygon3D(Place(degrees, dx, dy, dz, z, h).ToList())));
            return Face3D.Create(loops);
        }

        private static (double X, double Y)[] Rect(double x0, double y0, double x1, double y1) => new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };

        private static SnappedPanel Panel(int index, Face3D face)
        {
            return new SnappedPanel(index, face, 1.0, 0.3, 0.5);
        }

        /// <summary>The loop of <paramref name="face"/> (no holes) restarted at <paramref name="start"/> and optionally reversed.</summary>
        private static Face3D Restart(Face3D face, int start, bool reversed)
        {
            List<Point3D> ring = ((ISegmentable3D)face.GetExternalEdge3D()).GetPoints();
            if (reversed)
            {
                ring.Reverse();
            }

            return Quad(Enumerable.Range(0, ring.Count).Select(i => ring[(i + start) % ring.Count]).ToArray());
        }

        public static IEnumerable<object[]> Presentations()
        {
            yield return new object[] { 0.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 17.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 45.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 90.0, 0.0, 0.0, 0.0 };
            yield return new object[] { 0.0, 1234.5, -678.9, 12.0 };
            yield return new object[] { 30.0, -50000.25, 25000.75, 0.0 };
            yield return new object[] { 0.0, 10000.0, 10000.0, 0.0 };
        }

        /// <summary>Asserts both orders of a pair give the same bits for every gate, and returns the ratios.</summary>
        private static (double Ratio, double VsSmaller, bool Overlaps) BothOrders(SnappedPanel a, SnappedPanel b, double tolerance = 1e-6)
        {
            double ab = a.InPlaneOverlapRatio(b), ba = b.InPlaneOverlapRatio(a);
            double sab = a.InPlaneOverlapRatioVsSmaller(b), sba = b.InPlaneOverlapRatioVsSmaller(a);
            bool oab = a.OverlapsInPlane(b, tolerance), oba = b.OverlapsInPlane(a, tolerance);
            Assert.Equal(ab, ba);
            Assert.Equal(sab, sba);
            Assert.Equal(oab, oba);
            return (ab, sab, oab);
        }

        // ---------- concavity, holes and voids ----------

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_CapInsideTheNotchOfAnL_NoOverlapInEveryPresentation(double degrees, double dx, double dy, double dz)
        {
            // Arrange: an L-shaped cap (6 x 6 with the 3 x 3 north-east quarter cut away) and a 2.5 x 2.5 cap inside the notch,
            // 0.1 m above. Their boxes overlap in every frame of #104 (all edges orthogonal), but the footprints do not.
            SnappedPanel l = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.0, (0, 0), (6, 0), (6, 3), (3, 3), (3, 6), (0, 6))));
            SnappedPanel square = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, (3.25, 3.25), (5.75, 3.25), (5.75, 5.75), (3.25, 5.75))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(l, square);

            // Assert
            Assert.False(overlaps);
            Assert.Equal(0.0, ratio);
            Assert.Equal(0.0, vsSmaller);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_CapOverHoleOfAnother_HoleIsHonouredInEveryPresentation(double degrees, double dx, double dy, double dz)
        {
            // Arrange: a 10 x 10 cap with a 4 x 4 hole (84 m2) and a full 10 x 10 cap 0.1 m above it.
            Face3D holed = Holed(degrees, dx, dy, dz, 3.0, Rect(0, 0, 10, 10), Rect(3, 3, 7, 7));
            Assert.Single(holed.GetInternalEdge3Ds());
            SnappedPanel a = Panel(0, holed);
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(0, 0, 10, 10))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b);

            // Assert: the overlap is 84 m2 (the hole is not shared): 0.84 of the larger, all of the smaller.
            Assert.True(overlaps);
            Assert.Equal(0.84, ratio, 9);
            Assert.Equal(1.0, vsSmaller, 9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_CapOverlappingOnlyTheHoleOfAnother_NoOverlap(double degrees, double dx, double dy, double dz)
        {
            // Arrange: the 4 x 4 hole of a 10 x 10 cap and a 3 x 3 cap inside it, 0.1 m above. The boxes overlap fully.
            SnappedPanel a = Panel(0, Holed(degrees, dx, dy, dz, 3.0, Rect(0, 0, 10, 10), Rect(3, 3, 7, 7)));
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(3.5, 3.5, 6.5, 6.5))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.False(overlaps);
            Assert.Equal(0.0, ratio);
            Assert.Equal(0.0, vsSmaller);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_NarrowVoid_IsHonoured(double degrees, double dx, double dy, double dz)
        {
            // Arrange: a 10 x 10 cap with an 8 x 0.01 m slot (0.08 m2), a full 10 x 10 cap above it, and a 6 x 0.01 m strip
            // that lies entirely over the slot.
            SnappedPanel slotted = Panel(0, Holed(degrees, dx, dy, dz, 3.0, Rect(0, 0, 10, 10), Rect(1, 4.995, 9, 5.005)));
            SnappedPanel full = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(0, 0, 10, 10))));
            SnappedPanel strip = Panel(2, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(2, 4.995, 8, 5.005))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(slotted, full);
            (double stripRatio, double _, bool stripOverlaps) = BothOrders(slotted, strip);

            // Assert: 99.92 of 100 m2; the strip over the slot shares nothing.
            Assert.True(overlaps);
            Assert.Equal(0.9992, ratio, 9);
            Assert.Equal(1.0, vsSmaller, 9);
            Assert.False(stripOverlaps);
            Assert.Equal(0.0, stripRatio, 9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_TwoOverlappingHoles_TheirUnionIsSubtractedOnce(double degrees, double dx, double dy, double dz)
        {
            // Arrange: a 10 x 10 cap given two 4 x 4 holes overlapping in a 2 x 2 square. SAM stores their union as one
            // non-convex hole (16 + 16 - 4 = 28 m2), so the footprint is 72 m2; a full 10 x 10 cap above it. (Overlapping holes
            // that reach the reader unmerged are covered by CapFootprint_OverlappingHoles_UnionSubtractedOnce.)
            Face3D face = Holed(degrees, dx, dy, dz, 3.0, Rect(0, 0, 10, 10), Rect(2, 2, 6, 6), Rect(4, 4, 8, 8));
            IClosedPlanar3D hole = Assert.Single(face.GetInternalEdge3Ds());
            SnappedPanel a = Panel(0, face);
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(0, 0, 10, 10))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b);

            // Assert: the whole stored hole is subtracted. SAM's union snaps the turned hole's vertices within its 1e-6 m
            // tolerance, so the stored hole is 28 m2 only to about 1e-5 m2.
            Assert.True(overlaps);
            Assert.Equal((100.0 - hole.GetArea()) / 100.0, ratio, 9);
            Assert.Equal(0.72, ratio, 6);
            Assert.Equal(1.0, vsSmaller, 9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_HoleSharingAnEdgeWithTheOutline_RepairedWithoutLosingTheHole(double degrees, double dx, double dy, double dz)
        {
            // Arrange: a 10 x 10 cap whose 4 x 4 hole runs along the outline at x = 0 (a notch stored as a hole: invalid, because
            // the hole and the outline share a segment). The footprint is 84 m2 whatever the repair; a full 10 x 10 cap above it.
            Face3D face = Holed(degrees, dx, dy, dz, 3.0, Rect(0, 0, 10, 10), Rect(0, 3, 4, 7));
            Assert.Single(face.GetInternalEdge3Ds());
            SnappedPanel a = Panel(0, face);
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(0, 0, 10, 10))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.True(overlaps);
            Assert.Equal(0.84, ratio, 9);
            Assert.Equal(1.0, vsSmaller, 9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_HoleThatGivesNoPoints_ReadIsRefusedRatherThanTheHoleDropped(double degrees, double dx, double dy, double dz)
        {
            // Arrange: a 10 x 10 cap whose 4 x 4 hole is stored as a nested face (a Face2D, which SAM returns as a Face3D: not
            // segmentable, so it gives no points), under a full 10 x 10 cap. Reading the cap without the hole would overstate
            // the overlap (1.0 instead of 0.84), so the pair reads as no overlap: no snap, consolidation or collapse is made on
            // a footprint that cannot be read. (A circular hole cannot be tested: SAM cannot convert a Circle2D hole to 3D.)
            Plane plane = new Plane(Place(degrees, dx, dy, dz, 3.0, (0, 0))[0], Vector3D.WorldZ);
            SAM.Geometry.Planar.Polygon2D outline = plane.Convert(new Polygon3D(Place(degrees, dx, dy, dz, 3.0, Rect(0, 0, 10, 10)).ToList()));
            SAM.Geometry.Planar.Face2D nested = new SAM.Geometry.Planar.Face2D(plane.Convert(new Polygon3D(Place(degrees, dx, dy, dz, 3.0, Rect(3, 3, 7, 7)).ToList())));
            Face3D face = Face3D.Create(plane, outline, new SAM.Geometry.Planar.IClosed2D[] { nested });
            IClosedPlanar3D hole = Assert.Single(face.GetInternalEdge3Ds());
            Assert.False(hole is ISegmentable3D);
            SnappedPanel a = Panel(0, face);
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(0, 0, 10, 10))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.False(overlaps);
            Assert.Equal(0.0, ratio);
            Assert.Equal(0.0, vsSmaller);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_SelfIntersectingOutline_ReadAsBothLobes(double degrees, double dx, double dy, double dz)
        {
            // Arrange: the outline (0,0)-(4,4)-(4,0)-(0,2) crosses itself at (4/3, 4/3): lobes of 4/3 and 16/3 m2, 20/3 m2 in all,
            // inside a 4 x 4 cap 0.1 m above. The repair keeps both lobes.
            SnappedPanel bowTie = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.0, (0, 0), (4, 4), (4, 0), (0, 2))));
            SnappedPanel square = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(0, 0, 4, 4))));
            Assert.NotNull(bowTie.Plane);

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(bowTie, square);

            // Assert: 20/3 of 16 m2 over the larger, all of the smaller.
            Assert.True(overlaps);
            Assert.Equal(20.0 / 48.0, ratio, 9);
            Assert.Equal(1.0, vsSmaller, 9);
        }

        // ---------- disconnected overlap, touching boundaries and slivers ----------

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_BarAcrossAU_TwoDisconnectedPiecesAreSummed(double degrees, double dx, double dy, double dz)
        {
            // Arrange: a U (6 x 5 less the 2 x 3 slot x 2..4, y 2..5: 24 m2) and a 8 x 1 bar across its arms at y 3..4, 0.1 m
            // above. The overlap is two 2 x 1 pieces (x 0..2 and 4..6): 4 m2. #104 read the boxes: 6 m2.
            SnappedPanel u = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.0, (0, 0), (6, 0), (6, 5), (4, 5), (4, 2), (2, 2), (2, 5), (0, 5))));
            SnappedPanel bar = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(-1, 3, 7, 4))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(u, bar);

            // Assert
            Assert.True(overlaps);
            Assert.Equal(4.0 / 24.0, ratio, 9);
            Assert.Equal(4.0 / 8.0, vsSmaller, 9);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(30.0)]
        public void OverlapsInPlane_RealPiecePlusLongSliver_EachPieceIsJudgedOnItsOwn(double degrees)
        {
            // Arrange: A is 101 x 1. B overlaps A in the 1 x 1 square x 0..1 and, separately, in a 98 m x 0.1 mm sliver
            // (x 3..101, y 0.9999..1). With a 0.05 m tolerance the square passes (1 m wide) and the sliver does not (0.1 mm wide).
            // Judged as one (area against tolerance x half perimeter: 1.0098 against 0.05 x 100.0001, as at b0aa8da) the sliver
            // would hide the real overlap.
            SnappedPanel a = Panel(0, Quad(Place(degrees, 0, 0, 0, 3.0, Rect(0, 0, 101, 1))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, 0, 0, 0, 3.1, (0, 0), (1, 0), (1, 1.2), (3, 1.2), (3, 0.9999), (101, 0.9999), (101, 1.5), (0, 1.5))));

            // Act
            (double ratio, double _, bool overlaps) = BothOrders(a, b, 0.05);

            // Assert
            Assert.True(overlaps);
            Assert.Equal(1.0098 / 101.0, ratio, 9);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(30.0)]
        public void OverlapsInPlane_OnlyASliver_NoOverlap(double degrees)
        {
            // Arrange: the same A, and B covering only the 98 m x 0.1 mm sliver of the previous case.
            SnappedPanel a = Panel(0, Quad(Place(degrees, 0, 0, 0, 3.0, Rect(0, 0, 101, 1))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, 0, 0, 0, 3.1, Rect(3, 0.9999, 101, 1.5))));

            // Act
            (double ratio, double _, bool overlaps) = BothOrders(a, b, 0.05);

            // Assert
            Assert.False(overlaps);
            Assert.Equal(0.0098 / 101.0, ratio, 9);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(30.0)]
        public void OverlapsInPlane_OverlapTouchingAlongALine_TheTouchingLineDoesNotCount(double degrees)
        {
            // Arrange: A is 4 x 3. B overlaps A in the 0.3 x 3 strip x 3.7..4 and runs along A's top edge (y = 3, x 0..3.7),
            // touching it. With a 0.2 m tolerance the strip passes (0.3 m wide). The touching segment has no area; turned, it can
            // come back from the overlay as a rounding sliver joined to the strip, which must not block it (it did when the piece
            // was judged by area against tolerance x half perimeter: 0.9 against 0.2 x 7.0).
            SnappedPanel a = Panel(0, Quad(Place(degrees, 0, 0, 0, 3.0, Rect(0, 0, 4, 3))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, 0, 0, 0, 3.1, (3.7, 0), (5, 0), (5, 4), (0, 4), (0, 3), (3.7, 3))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b, 0.2);

            // Assert: B is 1.3 x 4 + 3.7 x 1 = 8.9 m2.
            Assert.True(overlaps);
            Assert.Equal(0.9 / 12.0, ratio, 9);
            Assert.Equal(0.9 / 8.9, vsSmaller, 9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void OverlapsInPlane_CapsSharingOnlyAnEdge_NoOverlapInEveryPresentation(double degrees, double dx, double dy, double dz)
        {
            // Arrange: two 4 x 3 caps meeting along x = 4, 0.1 m apart vertically.
            SnappedPanel a = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.0, Rect(0, 0, 4, 3))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(4, 0, 8, 3))));

            // Act
            (double ratio, double _, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.False(overlaps);
            Assert.True(ratio < 1e-9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void OverlapsInPlane_CapsTouchingAtACorner_NoOverlapInEveryPresentation(double degrees, double dx, double dy, double dz)
        {
            // Arrange: two 4 x 3 caps meeting at the point (4, 3).
            SnappedPanel a = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.0, Rect(0, 0, 4, 3))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.1, Rect(4, 3, 8, 6))));

            // Act
            (double ratio, double _, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.False(overlaps);
            Assert.True(ratio < 1e-9);
        }

        // ---------- the boolean tolerance ----------

        [Theory]
        [InlineData(1e-6, 0.0, 0.999, 1000.0, false)]
        [InlineData(1e-6, 0.0, 1.001, 1000.0, true)]
        [InlineData(1e-6, 0.0, 0.999, 0.999, false)]
        [InlineData(1e-6, 0.0, 1.001, 1.001, true)]
        [InlineData(1e-6, 30.0, 1.001, 1.001, true)]
        [InlineData(1e-6, 30.0, 0.999, 1.001, false)]
        [InlineData(0.01, 0.0, 0.999, 1000.0, false)]
        [InlineData(0.01, 0.0, 1.001, 1000.0, true)]
        [InlineData(0.01, 0.0, 1.001, 1.001, true)]
        [InlineData(0.01, 45.0, 1.001, 1.001, true)]
        [InlineData(0.01, 45.0, 0.999, 1.001, false)]
        public void OverlapsInPlane_RectangularOverlap_SameDecisionAsTheBoxTestAtEveryTurn(double tolerance, double degrees, double widthInTolerances, double lengthInTolerances, bool expected)
        {
            // Arrange: two 10 x 10 caps 0.1 m apart overlapping in a w x l rectangle (w, l in multiples of the tolerance t). A
            // rectangle's minimum width is min(w, l), so the gate is w > t and l > t: the #103/#104 box test, here read in the
            // piece's own frame, so a turn about Z changes nothing. 0.1 % either side of t decides it.
            double w = widthInTolerances * tolerance, l = lengthInTolerances * tolerance;
            SnappedPanel a = Panel(0, Quad(Place(degrees, 0, 0, 0, 3.0, Rect(0, 0, 10, 10))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, 0, 0, 0, 3.1, Rect(10 - w, 10 - l, 20 - w, 20 - l))));

            // Act
            (double _, double _, bool overlaps) = BothOrders(a, b, tolerance);

            // Assert
            Assert.Equal(expected, overlaps);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(30.0)]
        public void OverlapsInPlane_ThinLShapedOverlap_JudgedByItsWidthNotItsArms(double degrees)
        {
            // Arrange: A is 10 x 10; B is an L whose two 0.05 m arms lie inside A along x = 9.95..10 and y = 9.95..10 (one
            // L-shaped piece, 0.05 m wide arms, but 1 m across). With a 0.2 m tolerance the piece's minimum width (its narrowest
            // strip, 1.05 / sqrt(2) = 0.742 m across the L's diagonal) passes, as the box test did; with a 1 m tolerance it does not.
            SnappedPanel a = Panel(0, Quad(Place(degrees, 0, 0, 0, 3.0, Rect(0, 0, 10, 10))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, 0, 0, 0, 3.1, (9, 9.95), (9.95, 9.95), (9.95, 9), (11, 9), (11, 11), (9, 11))));

            // Act + Assert
            Assert.True(BothOrders(a, b, 0.2).Overlaps);
            Assert.False(BothOrders(a, b, 1.0).Overlaps);
        }

        // ---------- tilt, order, loop presentation and position ----------

        [Theory]
        [InlineData(0.0, 5.0)]
        [InlineData(30.0, 5.0)]
        [InlineData(0.0, 25.0)]
        public void InPlaneOverlapRatio_CapsTiltedEqualAndOppositeAboutOneAxis_SameRatioAsFlat(double degrees, double tilt)
        {
            // Arrange: 6 x 4 caps, B offset 3 m along the 6 m side (flat ratio 0.5), each tilted about the X axis, A by +tilt and
            // B by -tilt (not parallel). Their bisecting plane is horizontal and foreshortens both alike, so the ratio is 0.5.
            double t = tilt * System.Math.PI / 180;
            Point3D[] Tilted(double sign, double x0, double z0)
            {
                return Place(degrees, 0, 0, 0, 0, Rect(x0, -2, x0 + 6, 2))
                    .Select(p => new Point3D(p.X, p.Y, z0 + (sign * System.Math.Tan(t) * (((p.X - 1) * -System.Math.Sin(degrees * System.Math.PI / 180)) + ((p.Y + 12) * System.Math.Cos(degrees * System.Math.PI / 180)) - 12))))
                    .ToArray();
            }

            SnappedPanel a = Panel(0, Quad(Tilted(+1, 0, 3.0)));
            SnappedPanel b = Panel(1, Quad(Tilted(-1, 3, 3.1)));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.True(overlaps);
            Assert.Equal(0.5, ratio, 9);
            Assert.Equal(0.5, vsSmaller, 9);
        }

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_TrianglesOffset_ExactOverlapBitIdenticalInBothOrders(double degrees, double dx, double dy, double dz)
        {
            // Arrange: the #104 probe triangles (0,0)-(6,0)-(3,6) and the same offset by (1.4, 2.8), 0.1 m above. The offset is
            // along the left side, so both left sides lie on y = 2x and the overlap is bounded by y >= 2.8, y <= 2x and
            // y <= 12 - 2x: the triangle (1.4, 2.8)-(4.6, 2.8)-(3, 6), 1/2 x 3.2 x 3.2 = 5.12 m2 of 18 m2.
            SnappedPanel a = Panel(0, Quad(Place(degrees, dx, dy, dz, 0.0, (0, 0), (6, 0), (3, 6))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, dx, dy, dz, 0.1, (1.4, 2.8), (7.4, 2.8), (4.4, 8.8))));

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.True(overlaps);
            Assert.Equal(5.12 / 18.0, ratio, 9);
            Assert.Equal(5.12 / 18.0, vsSmaller, 9);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(45.0)]
        public void InPlaneOverlapRatio_AnyLoopStartOrWinding_SameRatioAndDecision(double degrees)
        {
            // Arrange: the U and bar of the disconnected case, every loop start and both windings of each.
            Face3D u = Quad(Place(degrees, 0, 0, 0, 3.0, (0, 0), (6, 0), (6, 5), (4, 5), (4, 2), (2, 2), (2, 5), (0, 5)));
            Face3D bar = Quad(Place(degrees, 0, 0, 0, 3.1, Rect(-1, 3, 7, 4)));
            foreach (bool reversed in new[] { false, true })
            {
                for (int startU = 0; startU < 8; startU++)
                {
                    for (int startBar = 0; startBar < 4; startBar++)
                    {
                        // Act
                        (double ratio, double vsSmaller, bool overlaps) = BothOrders(Panel(0, Restart(u, startU, reversed)), Panel(1, Restart(bar, startBar, !reversed)));

                        // Assert: equal to well within the last bits of the area sum, and the same decision.
                        Assert.True(overlaps);
                        Assert.Equal(4.0 / 24.0, ratio, 12);
                        Assert.Equal(0.5, vsSmaller, 12);
                    }
                }
            }
        }

        [Theory]
        [InlineData(10000.0, 10000.0, 0.0)]
        [InlineData(1e6, -1e6, 250.0)]
        public void InPlaneOverlapRatio_LargeCoordinateOffset_SameReadingAsInPlace(double dx, double dy, double dz)
        {
            // Arrange: the holed cap and the U/bar pair, in place and moved far from the origin.
            double Ratio(double ox, double oy, double oz, bool holed)
            {
                SnappedPanel a = holed
                    ? Panel(0, Holed(17, ox, oy, oz, 3.0, Rect(0, 0, 10, 10), Rect(3, 3, 7, 7)))
                    : Panel(0, Quad(Place(17, ox, oy, oz, 3.0, (0, 0), (6, 0), (6, 5), (4, 5), (4, 2), (2, 2), (2, 5), (0, 5))));
                SnappedPanel b = holed
                    ? Panel(1, Quad(Place(17, ox, oy, oz, 3.1, Rect(0, 0, 10, 10))))
                    : Panel(1, Quad(Place(17, ox, oy, oz, 3.1, Rect(-1, 3, 7, 4))));
                return BothOrders(a, b).Ratio;
            }

            // Act + Assert: the far coordinates carry about 1e-10 m of rounding; the ratio holds to 1e-9.
            Assert.Equal(Ratio(0, 0, 0, true), Ratio(dx, dy, dz, true), 9);
            Assert.Equal(Ratio(0, 0, 0, false), Ratio(dx, dy, dz, false), 9);
            Assert.Equal(0.84, Ratio(dx, dy, dz, true), 9);
            Assert.Equal(4.0 / 24.0, Ratio(dx, dy, dz, false), 9);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(30.0)]
        public void InPlaneOverlapRatio_ElongatedCapsWithOneShortDiagonalEdge_TrueOverlapNotTheF1Reading(double degrees)
        {
            // Arrange: review finding F1 of #104. Two 20 x 2 m caps, the second shifted 9.8 m, A with one 1.1e-6 m diagonal corner
            // edge: #104 read 0.3075; the true overlap is 10.2 x 2 = 20.4 of 40 m2 (51 %) less the chamfer triangle, whose legs
            // are 1.1e-6 / sqrt(2): edge^2 / 4 = 3.0e-13 m2. That is 0.51 - 7.6e-15, above the 50 % co-parallel gate.
            double leg = 1.1e-6 / System.Math.Sqrt(2);
            SnappedPanel a = Panel(0, Quad(Place(degrees, 0, 0, 0, 0.0, (0, 0), (20 - leg, 0), (20, leg), (20, 2), (0, 2))));
            SnappedPanel b = Panel(1, Quad(Place(degrees, 0, 0, 0, 0.1, Rect(9.8, 0, 29.8, 2))));

            // Act
            (double ratio, double _, bool overlaps) = BothOrders(a, b);

            // Assert
            Assert.True(overlaps);
            Assert.Equal(0.51, ratio, 9);
            Assert.True(ratio >= Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO);
        }

        // ---------- the downstream snap decision across the 0.5 gate ----------

        public static IEnumerable<object[]> ElongatedSnapCases()
        {
            foreach (double edge in new[] { 0.0, 0.9e-6, 1.1e-6 })
            {
                foreach (double degrees in new[] { 0.0, 30.0 })
                {
                    yield return new object[] { edge, degrees };
                }
            }
        }

        private static (Face3D A, Face3D B) Elongated(double edge, double degrees, double shift)
        {
            double leg = edge / System.Math.Sqrt(2);
            Face3D faceA = leg > 0
                ? Quad(Place(degrees, 0, 0, 0, 0.0, (0, 0), (20 - leg, 0), (20, leg), (20, 2), (0, 2)))
                : Quad(Place(degrees, 0, 0, 0, 0.0, Rect(0, 0, 20, 2)));
            Face3D faceB = Quad(Place(degrees, 0, 0, 0, 0.1, Rect(shift, 0, shift + 20, 2)));
            return (faceA, faceB);
        }

        [Theory]
        [MemberData(nameof(ElongatedSnapCases))]
        public void Snap_ElongatedCapsOverlappingFiftyOnePercent_SnapWhateverTheShortEdge(double edge, double degrees)
        {
            // Arrange: the F1 pair (true overlap 51 %, B shifted 9.8 m). At #104 the 1.1e-6 m chamfer read 0.307520642, under
            // the 0.5 co-parallel gate, so Stage A left the caps 0.1 m apart while the unchamfered pair snapped; the exact
            // reading is 0.51 for every chamfer, so every pair snaps onto one plane, in either list order.
            (Face3D faceA, Face3D faceB) = Elongated(edge, degrees, 9.8);
            foreach (bool ab in new[] { true, false })
            {
                List<SnappedPanel> panels = ab
                    ? new List<SnappedPanel> { Panel(0, faceA), Panel(1, faceB) }
                    : new List<SnappedPanel> { Panel(0, faceB), Panel(1, faceA) };

                // Act
                bool moved = Panel3DSnapSolver.Snap(panels, SAM.Core.Tolerance.Angle, SAM.Core.Tolerance.Angle);

                // Assert
                Assert.True(moved);
                Assert.Equal(panels[0].Plane.Origin.Z, panels[1].Plane.Origin.Z, 9);
            }
        }

        [Theory]
        [MemberData(nameof(ElongatedSnapCases))]
        public void Snap_ElongatedCapsOverlappingFortyNinePercent_NoSnapWhateverTheShortEdge(double edge, double degrees)
        {
            // Arrange: the same pair with B shifted 10.2 m: the true overlap is 9.8 x 2 = 19.6 of 40 m2 (49 %), under the gate.
            (Face3D faceA, Face3D faceB) = Elongated(edge, degrees, 10.2);
            foreach (bool ab in new[] { true, false })
            {
                List<SnappedPanel> panels = ab
                    ? new List<SnappedPanel> { Panel(0, faceA), Panel(1, faceB) }
                    : new List<SnappedPanel> { Panel(0, faceB), Panel(1, faceA) };
                Assert.Equal(0.49, panels[0].InPlaneOverlapRatio(panels[1]), 9);

                // Act
                bool moved = Panel3DSnapSolver.Snap(panels, SAM.Core.Tolerance.Angle, SAM.Core.Tolerance.Angle);

                // Assert
                Assert.False(moved);
                Assert.Equal(0.1, System.Math.Abs(panels[0].Plane.Origin.Z - panels[1].Plane.Origin.Z), 9);
            }
        }

        // ---------- the footprint reader on rings SAM itself would not build ----------

        private static List<Point3D> Loop(params (double X, double Y)[] points) => points.Select(p => new Point3D(p.X, p.Y, 0)).ToList();

        private static NetTopologySuite.Geometries.Geometry Footprint(List<Point3D> shell, List<List<Point3D>> holes, out SnappedPanel.CapFootprintReading reading)
        {
            return SnappedPanel.CapFootprint(shell, holes, 0, 0, 0, new Vector3D(1, 0, 0), new Vector3D(0, 1, 0), out reading);
        }

        [Fact]
        public void CapFootprint_ValidOutlineWithHole_ReadAsGiven()
        {
            // Act
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), new List<List<Point3D>> { Loop(Rect(3, 3, 7, 7)) }, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Equal(SnappedPanel.CapFootprintReading.Valid, reading);
            Assert.Equal(84.0, result.Area, 12);
        }

        [Fact]
        public void CapFootprint_HoleReachingOutsideTheOutline_OnlyItsInsidePartIsSubtracted()
        {
            // Arrange: a 4 x 4 hole at x 8..12 over a 10 x 10 outline: 2 x 4 = 8 m2 of it lies inside.
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), new List<List<Point3D>> { Loop(Rect(8, 3, 12, 7)) }, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Equal(SnappedPanel.CapFootprintReading.Repaired, reading);
            Assert.Equal(92.0, result.Area, 12);
        }

        [Fact]
        public void CapFootprint_OverlappingHoles_UnionSubtractedOnce()
        {
            // Arrange: two 4 x 4 holes overlapping in a 2 x 2 square (holes of a valid polygon may not overlap): 28 m2 of void.
            List<List<Point3D>> holes = new List<List<Point3D>> { Loop(Rect(2, 2, 6, 6)), Loop(Rect(4, 4, 8, 8)) };

            // Act
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), holes, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Equal(SnappedPanel.CapFootprintReading.Repaired, reading);
            Assert.Equal(72.0, result.Area, 12);
        }

        [Fact]
        public void CapFootprint_HoleSharingAnEdgeWithTheOutline_Subtracted()
        {
            // Arrange: a 4 x 4 hole along the outline at x = 0 (invalid: hole and outline share a segment).
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), new List<List<Point3D>> { Loop(Rect(0, 3, 4, 7)) }, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Equal(SnappedPanel.CapFootprintReading.Repaired, reading);
            Assert.Equal(84.0, result.Area, 12);
        }

        [Fact]
        public void CapFootprint_HoleEntirelyOutsideTheOutline_NothingSubtracted()
        {
            // Act
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), new List<List<Point3D>> { Loop(Rect(12, 3, 14, 7)) }, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Equal(SnappedPanel.CapFootprintReading.Repaired, reading);
            Assert.Equal(100.0, result.Area, 12);
        }

        [Fact]
        public void CapFootprint_HoleWithSelfCrossingLoop_BothLobesSubtracted()
        {
            // Arrange: the hole (2,2)-(6,6)-(6,2)-(2,4) crosses itself at (10/3, 10/3): lobes of 4/3 and 16/3 m2.
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), new List<List<Point3D>> { Loop((2, 2), (6, 6), (6, 2), (2, 4)) }, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Equal(SnappedPanel.CapFootprintReading.Repaired, reading);
            Assert.Equal(100.0 - (20.0 / 3.0), result.Area, 9);
        }

        [Fact]
        public void CapFootprint_HolesWithNoArea_SubtractNothing()
        {
            // Arrange: a collinear three-point hole and a two-point hole.
            List<List<Point3D>> holes = new List<List<Point3D>> { Loop((2, 2), (4, 2), (6, 2)), Loop((1, 1), (2, 2)) };

            // Act
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), holes, out SnappedPanel.CapFootprintReading _);

            // Assert
            Assert.Equal(100.0, result.Area, 12);
        }

        [Fact]
        public void CapFootprint_NonFiniteOutlineCannotBeRepairedByDroppingAVertex()
        {
            var shell = Loop(Rect(0, 0, 10, 10));
            shell[0] = new Point3D(double.NaN, 0, 0);

            Assert.Null(Footprint(shell, null, out var reading));
            Assert.Equal(SnappedPanel.CapFootprintReading.Degenerate, reading);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void CapFootprint_UnreadableHoleCannotBecomeSolidMaterial(int variant)
        {
            var hole = Loop(Rect(3, 3, 7, 7));
            if (variant == 0)
            {
                hole.Clear();
            }
            else
            {
                hole[0] = variant == 1 ? null : new Point3D(3, 3, variant == 2 ? double.NaN : double.PositiveInfinity);
            }

            var result = Footprint(Loop(Rect(0, 0, 10, 10)), new List<List<Point3D>> { hole }, out var reading);

            Assert.Null(result);
            Assert.Equal(SnappedPanel.CapFootprintReading.UnreadableHole, reading);
        }

        [Fact]
        public void CapFootprint_HoleThatGivesNoPoints_NotRead()
        {
            // Act
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), new List<List<Point3D>> { Loop(Rect(3, 3, 7, 7)), null }, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Null(result);
            Assert.Equal(SnappedPanel.CapFootprintReading.UnreadableHole, reading);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        [InlineData(3)]
        public void CapFootprint_OutlineWithNoArea_Degenerate(int points)
        {
            // Arrange: no outline, two points, or three collinear points.
            List<Point3D> shell = points == 0 ? null : Loop((0, 0), (5, 0), (10, 0)).Take(points).ToList();

            // Act
            NetTopologySuite.Geometries.Geometry result = Footprint(shell, new List<List<Point3D>>(), out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Null(result);
            Assert.Equal(SnappedPanel.CapFootprintReading.Degenerate, reading);
        }

        [Fact]
        public void CapFootprint_HoleCoveringTheWholeOutline_Degenerate()
        {
            // Arrange: overlapping holes that together cover the outline.
            List<List<Point3D>> holes = new List<List<Point3D>> { Loop(Rect(-1, -1, 6, 11)), Loop(Rect(5, -1, 11, 11)) };

            // Act
            NetTopologySuite.Geometries.Geometry result = Footprint(Loop(Rect(0, 0, 10, 10)), holes, out SnappedPanel.CapFootprintReading reading);

            // Assert
            Assert.Null(result);
            Assert.Equal(SnappedPanel.CapFootprintReading.Degenerate, reading);
        }

        // ---------- walls and slab skins keep their readings ----------

        [Theory]
        [MemberData(nameof(Presentations))]
        public void InPlaneOverlapRatio_OpposedSlabSkins_FullOverlapInBothOrders(double degrees, double dx, double dy, double dz)
        {
            // Arrange: the two skins of a slab (opposite windings, so opposite normals), 0.2 m apart, one 1 % shorter.
            SnappedPanel top = Panel(0, Quad(Place(degrees, dx, dy, dz, 3.2, Rect(0, 0, 8, 5))));
            SnappedPanel bottom = Panel(1, Quad(Place(degrees, dx, dy, dz, 3.0, (0, 0), (0, 5), (7.92, 5), (7.92, 0))));
            Assert.True(top.Plane.Normal.Unit.DotProduct(bottom.Plane.Normal.Unit) < -0.999);

            // Act
            (double ratio, double vsSmaller, bool overlaps) = BothOrders(top, bottom);

            // Assert
            Assert.True(overlaps);
            Assert.Equal(0.99, ratio, 9);
            Assert.Equal(1.0, vsSmaller, 9);
        }

        [Fact]
        public void InPlaneOverlapRatio_WallPair_StillReadsTheFootprintBoxes()
        {
            // Arrange: two opposed wall skins, the second with a door notch cut from its foot: its area is smaller, but its
            // footprint box is the same, so the wall reading stays 1.0 (the door-cut rule of SnapOpposedPartitions).
            SnappedPanel a = Panel(0, Quad(new Point3D(4, 0, 0), new Point3D(4, 5, 0), new Point3D(4, 5, 3), new Point3D(4, 0, 3)));
            SnappedPanel b = Panel(1, Quad(new Point3D(4.1, 0, 0), new Point3D(4.1, 0, 3), new Point3D(4.1, 5, 3), new Point3D(4.1, 5, 0),
                new Point3D(4.1, 3, 0), new Point3D(4.1, 3, 2.1), new Point3D(4.1, 2, 2.1), new Point3D(4.1, 2, 0)));

            // Act + Assert
            Assert.Equal(1.0, a.InPlaneOverlapRatio(b), 12);
            Assert.Equal(1.0, b.InPlaneOverlapRatio(a), 12);
            Assert.True(a.OverlapsInPlane(b, 1e-6));
        }
    }
}
