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
    /// The in-plane overlap gates of a cap read both footprints in one frame per class of edge directions, so they do not change with the
    /// loop start, the winding, the order of the two caps or a turn about Z (SAM-BIM/SAM_OCCT#93, #104). A wall keeps its footprint frame.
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
            // 53.3 %, across the 50 % co-parallel snap gate, when only the loop start changed.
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
                        Assert.Equal(0.384, first.InPlaneOverlapRatio(second), 9);
                        Assert.Equal(0.384, first.InPlaneOverlapRatioVsSmaller(second), 9);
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
