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
    /// SAM-BIM/SAM_OCCT#93: a wall end closes onto the walls beside it, not onto a wall of another storey on the same plan line.
    /// Pure managed: no native OCCT required.
    /// </summary>
    [Collection(ExtendCensusCollection.Name)]
    public class ExtendWallsStoreyTests
    {
        private const double Overshoot = 0.05;
        private const double Tolerance = 1e-6;
        private static readonly double VerticalAngle = 20 * (System.Math.PI / 180);

        private static SnappedPanel Wall(int index, double x0, double y0, double x1, double y1, double z0, double z1)
        {
            return new SnappedPanel(index, TestGeometry.CreatePlanarFace(new Point3D(x0, y0, z0), new Point3D(x1, y1, z0), new Point3D(x1, y1, z1), new Point3D(x0, y0, z1)), 1, 0.4, 0.4);
        }

        /// <summary>Upper storey: a wall along y ending 0.15 m short of the wall along x that closes its corner.</summary>
        private static List<SnappedPanel> UpperCorner() => new List<SnappedPanel>
        {
            Wall(0, 0, 0, 0, 7.85, 3, 6),
            Wall(1, -4, 8, 5, 8, 3, 6),
        };

        private static double UpperEnd(IEnumerable<SnappedPanel> walls) => walls.Single(x => x.SourceIndices.Contains(0)).GetBoundingBox().Max.Y;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ExtendWalls_LowerStoreyWallOnTheSameLine_DoesNotStopTheUpperWallAtItsShortEnd(bool reversed)
        {
            // Arrange: the lower wall runs past the upper wall's end, so in plan that end lies on it.
            List<SnappedPanel> walls = UpperCorner();
            walls.Add(Wall(2, 0, 0, 0, 9, 0, 2.95));
            if (reversed)
            {
                walls.Reverse();
            }

            // Act
            Panel3DSnapSolver.ExtendWalls(walls, VerticalAngle, Overshoot, Tolerance);

            // Assert
            Assert.Equal(8 + Overshoot, UpperEnd(walls), 6);
        }

        [Fact]
        public void ExtendWalls_WallsOfTwoStoreys_AreSolvedAsEachStoreyAlone()
        {
            // Arrange
            List<SnappedPanel> alone = UpperCorner();
            List<SnappedPanel> stacked = UpperCorner();
            stacked.AddRange(new[] { Wall(2, 0, 0, 0, 9, 0, 3), Wall(3, -4, 8.1, 5, 8.1, 0, 3) });

            // Act
            Panel3DSnapSolver.ExtendWalls(alone, VerticalAngle, Overshoot, Tolerance);
            Panel3DSnapSolver.ExtendWalls(stacked, VerticalAngle, Overshoot, Tolerance);

            // Assert
            Assert.Equal(UpperEnd(alone), UpperEnd(stacked), 9);
        }

        [Fact]
        public void ExtendWalls_DoubleHeightWallBesideBothStoreys_IsMetByBoth()
        {
            // Arrange: the closing wall runs through both storeys.
            List<SnappedPanel> walls = new List<SnappedPanel> { Wall(0, 0, 0, 0, 7.85, 3, 6), Wall(1, 0, 0, 0, 7.8, 0, 3), Wall(2, -4, 8, 5, 8, 0, 6) };

            // Act
            Panel3DSnapSolver.ExtendWalls(walls, VerticalAngle, Overshoot, Tolerance);

            // Assert
            Assert.Equal(8 + Overshoot, walls[0].GetBoundingBox().Max.Y, 6);
            Assert.Equal(8 + Overshoot, walls[1].GetBoundingBox().Max.Y, 6);
        }

        [Theory]
        [InlineData(0, 3, 3, 6, false)]    // consecutive storeys
        [InlineData(0, 3.2, 3, 6, false)]  // overlapping by a slab
        [InlineData(0, 3, 0, 0.4, true)]   // an upstand beside a wall
        [InlineData(0, 6, 3, 6, true)]     // a double-height wall
        [InlineData(0, 3, 1.5, 4.5, true)] // a split level
        public void StandBeside_SharedHeight_DecidesWhetherWallsAreNeighbours(double a0, double a1, double b0, double b1, bool expected)
        {
            // Arrange
            BoundingBox3D a = new BoundingBox3D(new Point3D(0, 0, a0), new Point3D(1, 1, a1));
            BoundingBox3D b = new BoundingBox3D(new Point3D(0, 0, b0), new Point3D(1, 1, b1));

            // Act and assert
            Assert.Equal(expected, Panel3DSnapSolver.StandBeside(a, b));
            Assert.Equal(expected, Panel3DSnapSolver.StandBeside(b, a));
        }
    }
}
