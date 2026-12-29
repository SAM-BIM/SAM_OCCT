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
    /// The in-plane overlap gates of a cap read both footprints projected onto the plane bisecting the two caps (#104), so they do not
    /// change with the loop start, the winding, the order of the two caps or a turn about Z (SAM-BIM/SAM_OCCT#93). #104 read them in one
    /// frame per edge of either cap; since OD-5 they read the exact overlap (ExactCapOverlapTests). A wall keeps its footprint frame.
    /// </summary>
    public class InPlaneCapFrameTests
    {
        private static Face3D Quad(params Point3D[] points) => TestGeometry.CreatePlanarFace(points);

        /// <summary>A horizontal cap over the plan rectangle [x0, x1] x [y0, y1] at elevation z, turned by
        /// <paramref name="degrees"/> about the vertical axis through (1, -12).</summary>
        private static Face3D TurnedCap(double x0, double x1, double y0, double y1, double z, double degrees)
        {
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Turn(double x, double y) => new Point3D(1 + ((x - 1) * cos) - ((y + 12) * sin), -12 + ((x - 1) * sin) + ((y + 12) * cos), z);
            return Quad(Turn(x0, y0), Turn(x1, y0), Turn(x1, y1), Turn(x0, y1));
        }

        private static SnappedPanel Panel(int index, Face3D face)
        {
            return new SnappedPanel(index, face, 1.0, 0.3, 0.5);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(17.0)]
        [InlineData(45.0)]
        [InlineData(90.0)]
        [InlineData(180.0)]
        public void InPlaneOverlapRatio_CapsTurnedAboutZ_SameRatiosAsInPlace(double degrees)
        {
            // Arrange: two overlapping horizontal caps (6 x 2 m and 4 x 2.5 m), turned together about a vertical axis.
            SnappedPanel a = Panel(0, TurnedCap(0, 6, 0, 2, 3, degrees));
            SnappedPanel b = Panel(1, TurnedCap(1, 5, 0.5, 3, 3.1, degrees));

            // Act
            double ratio = a.InPlaneOverlapRatio(b);
            double ratioVsSmaller = a.InPlaneOverlapRatioVsSmaller(b);

            // Assert: the overlap is 4 x 1.5 m whatever the turn.
            Assert.Equal(6.0 / 12.0, ratio, 9);
            Assert.Equal(6.0 / 10.0, ratioVsSmaller, 9);
            Assert.True(a.OverlapsInPlane(b, 1e-6));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(45.0)]
        public void OverlapsInPlane_CapsApartInPlan_NoOverlapWhateverTheTurn(double degrees)
        {
            // Arrange: two caps side by side with a 0.5 m plan gap; at 45 degrees their world-axis boxes would overlap.
            SnappedPanel a = Panel(0, TurnedCap(0, 6, 0, 2, 3, degrees));
            SnappedPanel b = Panel(1, TurnedCap(0, 6, 2.5, 4.5, 3, degrees));

            // Act + Assert
            Assert.False(a.OverlapsInPlane(b, 1e-6));
            Assert.Equal(0.0, a.InPlaneOverlapRatio(b), 9);
        }

        [Fact]
        public void InPlaneOverlapRatio_WallsUnchanged_FootprintFrameStillApplies()
        {
            // Arrange: two opposed wall skins in x = 4 and x = 4.1, the second 4.8 m of the first's 5 m.
            SnappedPanel a = Panel(0, Quad(new Point3D(4, 0, 0), new Point3D(4, 5, 0), new Point3D(4, 5, 3), new Point3D(4, 0, 3)));
            SnappedPanel b = Panel(1, Quad(new Point3D(4.1, 0, 0), new Point3D(4.1, 0, 3), new Point3D(4.1, 4.8, 3), new Point3D(4.1, 4.8, 0)));

            // Act + Assert
            Assert.Equal(4.8 / 5.0, a.InPlaneOverlapRatio(b), 9);
        }

        /// <summary>A horizontal triangle (x, y), (x + 6, y), (x + 3, y + 6) at elevation z: two equally long, nonparallel sides
        /// (6.708 m) and a 6 m base. The loop starts at vertex <paramref name="start"/>, runs the other way when
        /// <paramref name="reversed"/>, and the whole is turned by <paramref name="degrees"/> about the vertical axis through (1, -12).</summary>
        private static Face3D Triangle(double x, double y, double z, int start, bool reversed, double degrees)
        {
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Turn(double px, double py) => new Point3D(1 + ((px - 1) * cos) - ((py + 12) * sin), -12 + ((px - 1) * sin) + ((py + 12) * cos), z);
            List<Point3D> ring = new List<Point3D> { Turn(x, y), Turn(x + 6, y), Turn(x + 3, y + 6) };
            if (reversed)
            {
                ring.Reverse();
            }

            return Quad(Enumerable.Range(0, ring.Count).Select(i => ring[(i + start) % ring.Count]).ToArray());
        }

        public static IEnumerable<object[]> TrianglePresentations()
        {
            foreach (double degrees in new[] { 0.0, 1.0, 17.0, 45.0, 90.0, 180.0, 270.0 })
            {
                foreach (bool reversed in new[] { false, true })
                {
                    yield return new object[] { degrees, reversed };
                }
            }
        }

        [Theory]
        [MemberData(nameof(TrianglePresentations))]
        public void InPlaneOverlapRatio_TrianglesWithTwoEqualLongestSides_SameRatioBelowTheSnapGateInEveryPresentation(double degrees, bool reversed)
        {
            // Arrange: the probe pair of SAM-BIM/SAM_OCCT#104 offset by (1.4, 2.8) m; at a814dc3 the ratio moved from 38.4 % to
            // 53.3 %, across the 50 % co-parallel snap gate, when only the loop start changed. #104 pinned 0.384, its per-frame box
            // ratio. Re-pinned for OD-5 (#93): the exact overlap. The offset runs along the left side, so both left sides lie on
            // y = 2x and the overlap is the triangle (1.4, 2.8)-(4.6, 2.8)-(3, 6): 1/2 x 3.2 x 3.2 = 5.12 of 18 m2 (0.284444),
            // still under the gate.
            foreach (int startA in new[] { 0, 1, 2 })
            {
                foreach (int startB in new[] { 0, 1, 2 })
                {
                    SnappedPanel a = Panel(0, Triangle(0, 0, 0, startA, reversed, degrees));
                    SnappedPanel b = Panel(1, Triangle(1.4, 2.8, 0.1, startB, reversed, degrees));

                    // Act + Assert: both cap orders.
                    foreach ((SnappedPanel first, SnappedPanel second) in new[] { (a, b), (b, a) })
                    {
                        Assert.True(first.OverlapsInPlane(second, 1e-6));
                        Assert.Equal(5.12 / 18.0, first.InPlaneOverlapRatio(second), 9);
                        Assert.Equal(5.12 / 18.0, first.InPlaneOverlapRatioVsSmaller(second), 9);
                        Assert.True(first.InPlaneOverlapRatio(second) < Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO);
                    }
                }
            }
        }

        [Theory]
        [MemberData(nameof(TrianglePresentations))]
        public void OverlapsInPlane_DisjointTrianglesWithTwoEqualLongestSides_NoOverlapInEveryPresentation(double degrees, bool reversed)
        {
            // Arrange: the probe pair offset by (6.2, 2.0) m: the footprints are apart (the base separates them), yet at a814dc3
            // the frame along a slanted side reported an overlap.
            foreach (int startA in new[] { 0, 1, 2 })
            {
                foreach (int startB in new[] { 0, 1, 2 })
                {
                    SnappedPanel a = Panel(0, Triangle(0, 0, 0, startA, reversed, degrees));
                    SnappedPanel b = Panel(1, Triangle(6.2, 2.0, 0.1, startB, reversed, degrees));

                    // Act + Assert: both cap orders.
                    foreach ((SnappedPanel first, SnappedPanel second) in new[] { (a, b), (b, a) })
                    {
                        Assert.False(first.OverlapsInPlane(second, 1e-6));
                        Assert.Equal(0.0, first.InPlaneOverlapRatio(second));
                        Assert.Equal(0.0, first.InPlaneOverlapRatioVsSmaller(second));
                    }
                }
            }
        }

        [Theory]
        [InlineData(0.0, false)]
        [InlineData(45.0, true)]
        [InlineData(270.0, false)]
        public void InPlaneOverlapRatio_RectangularCapsAnyLoopStartOrOrder_SameRatio(double degrees, bool reversed)
        {
            // Arrange: the rectangular pair of the turned-cap test, every loop start and both orders.
            foreach (int start in new[] { 0, 1, 2, 3 })
            {
                SnappedPanel a = Panel(0, Restart(TurnedCap(0, 6, 0, 2, 3, degrees), start, reversed));
                SnappedPanel b = Panel(1, TurnedCap(1, 5, 0.5, 3, 3.1, degrees));

                // Act + Assert
                Assert.Equal(0.5, a.InPlaneOverlapRatio(b), 9);
                Assert.Equal(0.5, b.InPlaneOverlapRatio(a), 9);
                Assert.Equal(0.6, b.InPlaneOverlapRatioVsSmaller(a), 9);
            }
        }

        /// <summary>The quadrilateral (x, y), (x + 3, y + kink), (x + 6, y), (x + 2, y + 4) at elevation z: a nearly straight
        /// 6 m boundary of two exactly equally long sides 4e-5 rad apart. The loop starts at vertex <paramref name="start"/>, runs
        /// the other way when <paramref name="reversed"/>, and the whole is turned by <paramref name="degrees"/> about the vertical
        /// axis through (1, -12).</summary>
        private static Face3D KinkedCap(double x, double y, double z, double kink, int start, bool reversed, double degrees)
        {
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Turn(double px, double py) => new Point3D(1 + ((px - 1) * cos) - ((py + 12) * sin), -12 + ((px - 1) * sin) + ((py + 12) * cos), z);
            List<Point3D> ring = new List<Point3D> { Turn(x, y), Turn(x + 3, y + kink), Turn(x + 6, y), Turn(x + 2, y + 4) };
            if (reversed)
            {
                ring.Reverse();
            }

            return Quad(Enumerable.Range(0, ring.Count).Select(i => ring[(i + start) % ring.Count]).ToArray());
        }

        public static IEnumerable<object[]> KinkedCapPresentations()
        {
            foreach (double kink in new[] { -0.00006, 0.00006 })
            {
                foreach (double degrees in new[] { 0.0, 17.0, 45.0, 90.0, 270.0 })
                {
                    foreach (bool reversed in new[] { false, true })
                    {
                        yield return new object[] { kink, degrees, reversed };
                    }
                }
            }
        }

        [Theory]
        [MemberData(nameof(KinkedCapPresentations))]
        public void Snap_ParallelCapsWithNearlyStraightBoundary_NoCapMovesInEveryPresentation(double kink, double degrees, bool reversed)
        {
            // Arrange: the second probe pair of SAM-BIM/SAM_OCCT#104 (independent review of 5d0d0dd): two parallel caps 0.1 m apart
            // whose overlap sits just under the 50 % co-parallel snap gate (#103: 49.99998 % and 49.99953 %, no snap). At 5d0d0dd the
            // two equally long sides of the nearly straight boundary shared one frame class, and the loop start chose which of them
            // set the frame: 49.99966 % or 50.00030 %, and Stage A then snapped.
            foreach (int startA in new[] { 0, 1, 2, 3 })
            {
                foreach (int startB in new[] { 0, 1, 2, 3 })
                {
                    Face3D faceA = KinkedCap(0, 0, 0, kink, startA, reversed, degrees);
                    Face3D faceB = KinkedCap(1.200045, 1.5, 0.1, kink, startB, reversed, degrees);
                    SnappedPanel a = Panel(0, faceA);
                    SnappedPanel b = Panel(1, faceB);

                    // Act + Assert: the gate's inputs agree in both cap orders and stay under the gate.
                    Assert.True(a.OverlapsInPlane(b, 1e-6));
                    Assert.True(b.OverlapsInPlane(a, 1e-6));
                    Assert.Equal(a.InPlaneOverlapRatio(b), b.InPlaneOverlapRatio(a), 12);
                    Assert.True(a.InPlaneOverlapRatio(b) < Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO,
                        string.Format("start {0}/{1}: ratio {2:R}", startA, startB, a.InPlaneOverlapRatio(b)));

                    // Act + Assert: the Stage A snap itself leaves both caps in place, in either list order.
                    foreach (bool swapped in new[] { false, true })
                    {
                        SnappedPanel first = Panel(0, swapped ? faceB : faceA);
                        SnappedPanel second = Panel(1, swapped ? faceA : faceB);
                        bool moved = Panel3DSnapSolver.Snap(new List<SnappedPanel> { first, second }, SAM.Core.Tolerance.Angle, SAM.Core.Tolerance.Angle);
                        Assert.False(moved, string.Format("start {0}/{1}, swapped {2}: Stage A snapped a cap", startA, startB, swapped));
                    }
                }
            }
        }

        /// <summary>A 6 x 4 m rectangle centred on (x, 0, z), its 4 m sides tilted by <paramref name="tilt"/> degrees out of the
        /// horizontal, and the whole turned by <paramref name="degrees"/> about the vertical axis through (1, -12).</summary>
        private static Face3D TiltedRectangle(double x, double z, double tilt, double degrees)
        {
            double t = tilt * System.Math.PI / 180.0;
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Point(double u, double v)
            {
                double px = x + u, py = v * System.Math.Cos(t), pz = z + (v * System.Math.Sin(t));
                return new Point3D(1 + ((px - 1) * cos) - ((py + 12) * sin), -12 + ((px - 1) * sin) + ((py + 12) * cos), pz);
            }

            return Quad(Point(-3, -2), Point(3, -2), Point(3, 2), Point(-3, 2));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(17.0)]
        [InlineData(45.0)]
        [InlineData(90.0)]
        public void InPlaneOverlapRatio_CapTiltedOneDegree_SameRatiosAndGateDecisionInEitherOrder(double degrees)
        {
            // Arrange: the third probe pair of SAM-BIM/SAM_OCCT#104: 6 x 4 m caps, the second tilted by 1 degree and offset
            // 2.99892 m along the 6 m side. Both pass the 2-degree parallel check and each captures the other. At 5d0d0dd the
            // ratio was read in the calling cap's plane: 50.01038 % one way and 49.99237 % the other, either side of the gate.
            Face3D faceA = TiltedRectangle(0, 0, 0, degrees);
            Face3D faceB = TiltedRectangle(2.99892, 0.1, 1, degrees);
            SnappedPanel a = Panel(0, faceA);
            SnappedPanel b = Panel(1, faceB);
            Assert.True(a.IsParallelWith(b, System.Math.PI / 90) && b.IsParallelWith(a, System.Math.PI / 90));
            Assert.True(a.BucketContains(b, out bool _) && b.BucketContains(a, out bool _));

            // Act
            double ratioAB = a.InPlaneOverlapRatio(b), ratioBA = b.InPlaneOverlapRatio(a);
            double smallerAB = a.InPlaneOverlapRatioVsSmaller(b), smallerBA = b.InPlaneOverlapRatioVsSmaller(a);

            // Assert: one ratio in either order, so one gate decision.
            Assert.True(a.OverlapsInPlane(b, 1e-6));
            Assert.True(b.OverlapsInPlane(a, 1e-6));
            Assert.Equal(ratioAB, ratioBA, 12);
            Assert.Equal(smallerAB, smallerBA, 12);
            Assert.Equal(ratioAB >= Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO, ratioBA >= Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO);

            // Assert: the Stage A snap decision is the same in either list order.
            bool movedAB = Panel3DSnapSolver.Snap(new List<SnappedPanel> { Panel(0, faceA), Panel(1, faceB) }, SAM.Core.Tolerance.Angle, SAM.Core.Tolerance.Angle);
            bool movedBA = Panel3DSnapSolver.Snap(new List<SnappedPanel> { Panel(0, faceB), Panel(1, faceA) }, SAM.Core.Tolerance.Angle, SAM.Core.Tolerance.Angle);
            Assert.Equal(movedAB, movedBA);
            Assert.Equal(ratioAB >= Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO, movedAB);
        }

        /// <summary>A 4 x 3 m rectangle, offset by (<paramref name="du"/>, <paramref name="dv"/>) and turned by
        /// <paramref name="psi"/> degrees in its own plane, on the plane through world X rising at <paramref name="slope"/> degrees
        /// and lying <paramref name="offset"/> m along its normal; the whole is turned by <paramref name="degrees"/> about the
        /// vertical axis through (1, -12).</summary>
        private static Face3D SlopedRectangle(double slope, double offset, double du, double dv, double psi, double degrees)
        {
            double s = slope * System.Math.PI / 180.0, p = psi * System.Math.PI / 180.0;
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Point(double u0, double v0)
            {
                double u = ((u0 + du) * System.Math.Cos(p)) - ((v0 + dv) * System.Math.Sin(p));
                double v = ((u0 + du) * System.Math.Sin(p)) + ((v0 + dv) * System.Math.Cos(p));
                double px = u, py = (v * System.Math.Cos(s)) - (offset * System.Math.Sin(s)), pz = (v * System.Math.Sin(s)) + (offset * System.Math.Cos(s));
                return new Point3D(1 + ((px - 1) * cos) - ((py + 12) * sin), -12 + ((px - 1) * sin) + ((py + 12) * cos), pz);
            }

            return Quad(Point(0, 0), Point(4, 0), Point(4, 3), Point(0, 3));
        }

        public static IEnumerable<object[]> StraddlingPairs()
        {
            foreach (double du in new[] { 1.7, 1.8, 1.85, 1.9, 2.0 })
            {
                foreach (double psi in new[] { 0.0, 30.0 })
                {
                    foreach (double degrees in new[] { 0.0, 45.0 })
                    {
                        yield return new object[] { du, psi, degrees };
                    }
                }
            }
        }

        [Theory]
        [MemberData(nameof(StraddlingPairs))]
        public void InPlaneOverlapRatio_PairEitherSideOfTheWallCapAngle_SameRatiosAndSnapDecisionInEitherOrder(double du, double psi, double degrees)
        {
            // Arrange: the straddle probe of the independent review of 352bc41 (SAM-BIM/SAM_OCCT#104, F3): two near-parallel planes
            // at 69.6 and 70.4 degrees of slope (0.8 degrees apart, inside the 2-degree parallel gate). A's normal is 20.4 degrees
            // from horizontal (a cap), B's 19.6 degrees (a wall). At 352bc41 the calling panel alone chose the wall or the cap path:
            // 0.48385 one way and 0.52510 the other at du = 1.85, psi = 30, and Stage A snapped in one list order only.
            Face3D faceA = SlopedRectangle(69.6, 0, 0, 0, psi, degrees);
            Face3D faceB = SlopedRectangle(70.4, 0.05, du, 0.3, psi, degrees);
            SnappedPanel a = Panel(0, faceA);
            SnappedPanel b = Panel(1, faceB);
            double verticalTolerance = 20 * System.Math.PI / 180.0;
            Assert.False(a.IsVertical(verticalTolerance));
            Assert.True(b.IsVertical(verticalTolerance));
            Assert.True(a.IsParallelWith(b, SAM.Core.Tolerance.Angle));
            Assert.True(a.BucketContains(b, out bool _));

            // Act
            double ratioAB = a.InPlaneOverlapRatio(b), ratioBA = b.InPlaneOverlapRatio(a);
            double smallerAB = a.InPlaneOverlapRatioVsSmaller(b), smallerBA = b.InPlaneOverlapRatioVsSmaller(a);

            // Assert: one reading in either order.
            Assert.Equal(ratioAB, ratioBA);
            Assert.Equal(smallerAB, smallerBA);
            Assert.Equal(a.OverlapsInPlane(b, 1e-6), b.OverlapsInPlane(a, 1e-6));

            // Assert: the Stage A snap decision is the same in either list order and agrees with the gate.
            bool movedAB = Panel3DSnapSolver.Snap(new List<SnappedPanel> { Panel(0, faceA), Panel(1, faceB) }, SAM.Core.Tolerance.Angle, SAM.Core.Tolerance.Angle);
            bool movedBA = Panel3DSnapSolver.Snap(new List<SnappedPanel> { Panel(0, faceB), Panel(1, faceA) }, SAM.Core.Tolerance.Angle, SAM.Core.Tolerance.Angle);
            Assert.Equal(movedAB, movedBA);
            Assert.Equal(ratioAB >= Panel3DSnapSolver.COPARALLEL_SNAP_MIN_OVERLAP_RATIO, movedAB);
        }

        [Theory]
        [InlineData(0.0, 0.0, 0.51)]
        [InlineData(0.9e-6, 0.0, 0.51)]
        [InlineData(1.1e-6, 0.0, 0.51)]
        [InlineData(0.0, 30.0, 0.51)]
        [InlineData(0.9e-6, 30.0, 0.51)]
        [InlineData(1.1e-6, 30.0, 0.51)]
        public void InPlaneOverlapRatio_ElongatedCapsWithOneShortDiagonalEdge_RecordedLimitInEveryOrderAndTurn(double edge, double degrees, double expected)
        {
            // Arrange: the recorded limit F1 of #104 (independent review of 352bc41; owner decision 15 December 2026). Two 20 x 2 m
            // caps 0.1 m apart, the second shifted 9.8 m along the long side: the true overlap is 10.2 x 2 = 20.4 of 40 m2 (51 %).
            // A carries one 45-degree corner edge of length `edge`. At #104 every edge longer than 1e-6 m set a frame and the
            // smallest frame ratio counted, so the 1.1e-6 m edge read the pair at 0.307520642, under the 50 % co-parallel gate.
            // Re-pinned for OD-5 (#93): the exact overlap loses only the chamfer triangle, edge^2 / 4 = 3.0e-13 m2, so every edge
            // reads 0.51 (0.51 - 7.6e-15), in either order and at either turn.
            double leg = edge / System.Math.Sqrt(2);
            double angle = degrees * System.Math.PI / 180.0, cos = System.Math.Cos(angle), sin = System.Math.Sin(angle);
            Point3D Turn(double x, double y, double z) => new Point3D(1 + ((x - 1) * cos) - ((y + 12) * sin), -12 + ((x - 1) * sin) + ((y + 12) * cos), z);
            Face3D faceA = leg > 0
                ? Quad(Turn(0, 0, 0), Turn(20 - leg, 0, 0), Turn(20, leg, 0), Turn(20, 2, 0), Turn(0, 2, 0))
                : Quad(Turn(0, 0, 0), Turn(20, 0, 0), Turn(20, 2, 0), Turn(0, 2, 0));
            Face3D faceB = Quad(Turn(9.8, 0, 0.1), Turn(29.8, 0, 0.1), Turn(29.8, 2, 0.1), Turn(9.8, 2, 0.1));
            SnappedPanel a = Panel(0, faceA);
            SnappedPanel b = Panel(1, faceB);

            // Act + Assert: the same reading in either order and at either turn.
            Assert.Equal(expected, a.InPlaneOverlapRatio(b), 9);
            Assert.Equal(a.InPlaneOverlapRatio(b), b.InPlaneOverlapRatio(a));
            Assert.True(a.OverlapsInPlane(b, 1e-6) && b.OverlapsInPlane(a, 1e-6));
        }

        private static Face3D Restart(Face3D face, int start, bool reversed)
        {
            List<Point3D> ring = ((ISegmentable3D)face.GetExternalEdge3D()).GetPoints();
            if (reversed)
            {
                ring.Reverse();
            }

            return Quad(Enumerable.Range(0, ring.Count).Select(i => ring[(i + start) % ring.Count]).ToArray());
        }
    }
}
