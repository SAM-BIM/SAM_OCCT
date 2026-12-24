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
    /// SAM-BIM/SAM_OCCT#93: a wall extends to the cap whose material lies over it, at the edge where the wall meets that cap's
    /// elevation. The empty notch of an L-shaped slab and a floor opening are not material. Pure managed: no native OCCT required.
    /// </summary>
    [Collection(ExtendCensusCollection.Name)]
    public class CapMaterialCoverTests
    {
        private const double Overshoot = 0.05;
        private const double Tolerance = 1e-6;
        private static readonly double VerticalAngle = 20 * (System.Math.PI / 180);

        public static IEnumerable<object[]> Turns() => new[] { 0.0, 1.0, 17.0, 45.0, 90.0, 133.0 }.Select(x => new object[] { x });

        private static Point3D Turn(double degrees, double x, double y, double z)
        {
            double c = System.Math.Cos(degrees * System.Math.PI / 180), s = System.Math.Sin(degrees * System.Math.PI / 180);
            return new Point3D((x * c) - (y * s), (x * s) + (y * c), z);
        }

        private static List<Point3D> Loop(double degrees, double z, params (double X, double Y)[] points) => points.Select(p => Turn(degrees, p.X, p.Y, z)).ToList();

        private static SnappedPanel Cap(int index, List<Point3D> outline, params List<Point3D>[] openings)
        {
            List<IClosedPlanar3D> loops = new List<IClosedPlanar3D> { new Polygon3D(outline) };
            loops.AddRange(openings.Select(x => new Polygon3D(x)));
            return new SnappedPanel(index, Face3D.Create(loops), 1, 0.3, 0.5);
        }

        private static List<Point3D> Rectangle(double degrees, double z, double x0, double x1, double y0, double y1) => Loop(degrees, z, (x0, y0), (x1, y0), (x1, y1), (x0, y1));

        /// <summary>A wall 2.8 m high from (x0, 5) to (x1, 5), leaning by <paramref name="lean"/> m towards +y at its top.</summary>
        private static SnappedPanel Wall(double degrees, double x0, double x1, double lean = 0)
        {
            return new SnappedPanel(0, TestGeometry.CreatePlanarFace(new[] { Turn(degrees, x0, 5, 0), Turn(degrees, x1, 5, 0), Turn(degrees, x1, 5 + lean, 2.8), Turn(degrees, x0, 5 + lean, 2.8) }), 1, 0.3, 0.5);
        }

        private static double TopAfterExtend(SnappedPanel wall, params SnappedPanel[] caps)
        {
            Panel3DSnapSolver.Extend(new[] { wall }.Concat(caps).ToList(), VerticalAngle, Overshoot, Tolerance);
            return wall.GetBoundingBox().Max.Z;
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void Extend_WallInTheNotchOfALowerSlab_ReachesTheContinuousSlab(double degrees)
        {
            // Arrange: the slab at 3.0 is an L whose notch (x 3 to 10, y 2 to 10) holds the wall; the slab at 3.2 is continuous.
            SnappedPanel wall = Wall(degrees, 5, 9);
            SnappedPanel lower = Cap(1, Loop(degrees, 3.0, (0, 0), (10, 0), (10, 2), (3, 2), (3, 10), (0, 10)));

            // Act
            double top = TopAfterExtend(wall, lower, Cap(2, Rectangle(degrees, 3.2, 0, 10, 0, 10)));

            // Assert
            Assert.Equal(3.25, top, 5);
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void Extend_WallInAFloorOpening_ReachesTheContinuousSlab(double degrees)
        {
            // Arrange
            SnappedPanel lower = Cap(1, Rectangle(degrees, 3.0, 0, 10, 0, 10), Rectangle(degrees, 3.0, 3, 9.5, 3, 7));

            // Act
            double top = TopAfterExtend(Wall(degrees, 5, 9), lower, Cap(2, Rectangle(degrees, 3.2, 0, 10, 0, 10)));

            // Assert
            Assert.Equal(3.25, top, 5);
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void Extend_WallSpanningAnOpeningEdgeToEdge_ReachesTheContinuousSlab(double degrees)
        {
            // Arrange: the wall ends exactly at the opening's edges, so it meets the lower slab in two points only.
            SnappedPanel lower = Cap(1, Rectangle(degrees, 3.0, 0, 10, 0, 10), Rectangle(degrees, 3.0, 5, 9, 3, 7));

            // Act
            double top = TopAfterExtend(Wall(degrees, 5, 9), lower, Cap(2, Rectangle(degrees, 3.2, 0, 10, 0, 10)));

            // Assert
            Assert.Equal(3.25, top, 5);
        }

        [Theory]
        [MemberData(nameof(Turns))]
        public void Extend_WallOnTheEdgeOfAnOpening_MeetsTheSlabWithTheOpening(double degrees)
        {
            // Arrange: control. The opening starts at the wall's line, so the lower slab bears on the wall.
            SnappedPanel lower = Cap(1, Rectangle(degrees, 3.0, 0, 10, 0, 10), Rectangle(degrees, 3.0, 3, 9.5, 5, 7));

            // Act
            double top = TopAfterExtend(Wall(degrees, 5, 9), lower, Cap(2, Rectangle(degrees, 3.2, 0, 10, 0, 10)));

            // Assert
            Assert.Equal(3.05, top, 5);
        }

        [Theory]
        [InlineData(0.90)]
        [InlineData(-0.90)]
        [InlineData(0.30)]
        [InlineData(0.0001)]
        [InlineData(0)]
        public void Extend_LeaningWall_MeetsTheSlabAboveItsTopEdge(double lean)
        {
            // Arrange: the slab covers only the 0.2 m strip about the point the wall's plane reaches at its elevation, 0.90 m of
            // lean over 2.8 m putting that point 0.51 m from the wall's plan centre.
            double y = 5 + (lean * 3.0 / 2.8);

            // Act
            double top = TopAfterExtend(Wall(0, 5, 9, lean), Cap(1, Rectangle(0, 3.0, 0, 10, y - 0.1, y + 0.1)));

            // Assert
            Assert.Equal(3.05, top, 5);
        }

        [Fact]
        public void Extend_LeaningWall_IgnoresTheSlabOverItsFootOnly()
        {
            // Arrange: the lower slab ends 0.4 m before the wall's plane at its elevation, though it covers the wall's foot.
            double y = 5 + (0.90 * 3.0 / 2.8);

            // Act
            double top = TopAfterExtend(Wall(0, 5, 9, 0.90), Cap(1, Rectangle(0, 3.0, 0, 10, 0, y - 0.4)), Cap(2, Rectangle(0, 3.2, 0, 10, 0, 10)));

            // Assert
            Assert.Equal(3.25, top, 5);
        }

        [Theory]
        [InlineData(0.0, 0.6)]   // levels not grouped: the wall's own reach (0.5 m) ends short of the slab
        [InlineData(0.4, -0.05)]  // grouped over 0.4 m: the slab may have been moved that far off the wall
        public void Extend_FloorBesideTheWallLoweredByLevelGrouping_IsReachedWithinTheGroupingBand(double levelTravel, double expectedBase)
        {
            // Arrange: the slab edge stops 0.17 m beside the wall; its level was lowered to 0 while the wall stands 0.6 m above.
            SnappedPanel wall = new SnappedPanel(0, TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0.6), new Point3D(5, 0, 0.6), new Point3D(5, 0, 3), new Point3D(0, 0, 3)), 1, 0.3, 0.5);
            SnappedPanel floor = Cap(1, Rectangle(0, 0, 0, 5, 0.17, 4));

            // Act
            Panel3DSnapSolver.Extend(new List<SnappedPanel> { wall, floor }, VerticalAngle, Overshoot, Tolerance, 0.5, true, null, levelTravel);

            // Assert
            Assert.Equal(expectedBase, wall.GetBoundingBox().Min.Z, 6);
        }
    }
}
