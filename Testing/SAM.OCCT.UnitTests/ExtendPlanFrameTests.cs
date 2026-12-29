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
    /// SAM-BIM/SAM_OCCT#93: which cap a wall extends to, and which wall a cap grows to, is measured in the wall's own plan frame.
    /// World-aligned bounding boxes were compared before, so turning a model changed the answer. Also the cap whose edge stops
    /// beside the wall, within a wall thickness. Pure managed: no native OCCT required.
    /// </summary>
    [Collection(ExtendCensusCollection.Name)]
    public class ExtendPlanFrameTests
    {
        private const double Overshoot = 0.05;
        private const double Tolerance = 1e-6;
        private static readonly double VerticalAngle = 20 * (System.Math.PI / 180);

        public static IEnumerable<object[]> Turns() => new[] { 0.0, 30.0, 45.0, 90.0, 137.0 }.Select(x => new object[] { x });

        private static Face3D Face(double degrees, params Point3D[] points)
        {
            double c = System.Math.Cos(degrees * System.Math.PI / 180), s = System.Math.Sin(degrees * System.Math.PI / 180);
            return TestGeometry.CreatePlanarFace(points.Select(p => new Point3D((p.X * c) - (p.Y * s), (p.X * s) + (p.Y * c), p.Z)).ToArray());
        }

        /// <summary>A wall in the plane y = <paramref name="y"/>, x from 0 to 5, z from 0 to 2.8.</summary>
        private static SnappedPanel Wall(double degrees, double y, double maxExtension = 0.5)
        {
            return new SnappedPanel(0, Face(degrees, new Point3D(0, y, 0), new Point3D(5, y, 0), new Point3D(5, y, 2.8), new Point3D(0, y, 2.8)), 1, 0.3, maxExtension);
        }

        private static SnappedPanel Cap(int index, double degrees, double x0, double x1, double y0, double y1, double z)
        {
            return new SnappedPanel(index, Face(degrees, new Point3D(x0, y0, z), new Point3D(x1, y0, z), new Point3D(x1, y1, z), new Point3D(x0, y1, z)), 1, 0.3, 0.5);
        }

        private static double TopAfterExtend(SnappedPanel wall, params SnappedPanel[] caps)
        {
            Panel3DSnapSolver.Extend(new[] { wall }.Concat(caps).ToList(), VerticalAngle, Overshoot, Tolerance);
            return wall.GetBoundingBox().Max.Z;
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void Extend_CapDiagonallyBeyondTheWallEnd_IsNotItsCapInAnyOrientation(double degrees)
        {
            // Arrange: the slab at 3.2 covers the wall. The one at 3.0 lies 1 m past the wall's end and 1 m off its line; turned,
            // the world boxes of wall and slab overlap although the shapes stay 1 m apart.
            SnappedPanel wall = Wall(degrees, 0);

            // Act
            double top = TopAfterExtend(wall, Cap(1, degrees, 0, 5, 0, 4, 3.2), Cap(2, degrees, 1, 9, -6, -1, 3.0));

            // Assert
            Assert.Equal(3.2 + Overshoot, top, 5);
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void Extend_SlabEdgeJustShortOfTheWall_WallReachesTheSlab(double degrees)
        {
            // Arrange: the wall snapped 0.019 m beyond the edge of the only slab above it (tilted-two-spaces wall 7).
            // Act
            double top = TopAfterExtend(Wall(degrees, -0.019), Cap(1, degrees, 0, 5, 0, 4, 3.0));

            // Assert
            Assert.Equal(3.0 + Overshoot, top, 5);
        }

        [Theory]
        [InlineData(0.35, 3.0, 0.5)] // farther than a wall thickness beside the wall
        [InlineData(0.02, 3.4, 0.5)] // beside it, but higher than the wall may reach
        public void Extend_SlabBesideTheWallOutOfReach_WallKeepsItsTop(double gap, double slabZ, double maxExtension)
        {
            // Act
            double top = TopAfterExtend(Wall(0, -gap, maxExtension), Cap(1, 0, 0, 5, 0, 4, slabZ));

            // Assert
            Assert.Equal(2.8, top, 5);
        }

        [Fact]
        public void Extend_SlabOverTheWallAndLowerSlabBesideIt_TheSlabOverTheWallWins()
        {
            // Arrange: the beside rule applies only when no cap lies over the wall.
            // Act
            double top = TopAfterExtend(Wall(0, -0.02), Cap(1, 0, 0, 5, 0, 4, 3.0), Cap(2, 0, 0, 5, -4, 4, 3.2));

            // Assert
            Assert.Equal(3.2 + Overshoot, top, 5);
        }

        [Fact]
        public void Extend_SlabBesideOnlyTouchingTheWallEnd_WallKeepsItsTop()
        {
            // Arrange: the slab starts where the wall ends, 0.02 m off its line: no shared run.
            // Act
            double top = TopAfterExtend(Wall(0, -0.02), Cap(1, 0, 5, 9, 0, 4, 3.0));

            // Assert
            Assert.Equal(2.8, top, 5);
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void GrowOutwardTo_WallNearOnlyTheWorldBoxOfTheCap_DoesNotAttractTheCap(double degrees)
        {
            // Arrange: a wall in line with the slab's west edge plane (0.2 m off it) but starting 1 m past the slab's corner.
            SnappedPanel cap = Cap(1, degrees, 0, 6, 0, 4, 0);
            SnappedPanel wall = new SnappedPanel(0, Face(degrees, new Point3D(-0.2, 5, 0), new Point3D(-0.2, 9, 0), new Point3D(-0.2, 9, 3), new Point3D(-0.2, 5, 3)), 1, 0.3, 0.5);

            // Act
            bool grown = cap.GrowOutwardTo(new List<SnappedPanel> { wall }, maxReach: 0.5, overshoot: Overshoot, tolerance: Tolerance);

            // Assert
            Assert.False(grown);
        }

        [Fact]
        public void Corners_VerticesOnStraightEdges_AreLeftOut()
        {
            // Arrange: an L-shaped loop with two redundant vertices, one of them the first point.
            List<Point3D> loop = new List<Point3D>
            {
                new Point3D(3, 0, 0), new Point3D(6, 0, 0), new Point3D(6, 1, 0), new Point3D(1, 1, 0),
                new Point3D(1, 4, 0), new Point3D(0, 4, 0), new Point3D(0, 2, 0), new Point3D(0, 0, 0)
            };

            // Act
            List<Point3D> corners = SnappedPanel.Corners(loop, Tolerance);

            // Assert
            Assert.Equal(6, corners.Count);
            Assert.DoesNotContain(corners, x => x.X == 3 || x.Y == 2);
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void PlanDistance_DiagonalNeighbours_IsTheDistanceBetweenTheOutlines(double degrees)
        {
            // Arrange: corner to corner, 3 m and 4 m apart.
            SnappedPanel a = Cap(1, degrees, 0, 5, 0, 5, 0), b = Cap(2, degrees, 8, 9, 9, 12, 0);

            // Act and assert
            Assert.Equal(5.0, SnappedPanel.PlanDistance(a, b), 9);
        }
    }
}
