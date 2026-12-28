// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    public class SmallPieceWeldTests
    {
        // A room over x0..x1, y 0..3, floor at 10 m, ceiling at top0 on x0 and top1 on x1.
        private static Shell Room(double x0, double x1, double top0, double top1)
        {
            Point3D P(double x, double y, double z) => new Point3D(x, y, z);
            Face3D F(params Point3D[] points) => new Face3D(new Polygon3D(points));
            return new Shell(new List<Face3D>
            {
                F(P(x0, 0, 10), P(x0, 3, 10), P(x1, 3, 10), P(x1, 0, 10)),
                F(P(x0, 0, top0), P(x1, 0, top1), P(x1, 3, top1), P(x0, 3, top0)),
                F(P(x0, 0, 10), P(x1, 0, 10), P(x1, 0, top1), P(x0, 0, top0)),
                F(P(x1, 3, 10), P(x0, 3, 10), P(x0, 3, top0), P(x1, 3, top1)),
                F(P(x0, 3, 10), P(x0, 0, 10), P(x0, 0, top0), P(x0, 3, top0)),
                F(P(x1, 0, 10), P(x1, 3, 10), P(x1, 3, top1), P(x1, 0, top1))
            });
        }

        private static List<Point3D> Corners(Shell shell) => shell.Face3Ds
            .SelectMany(f => ((ISegmentable3D)f.GetExternalEdge3D()).GetPoints()).ToList();

        [Fact]
        public void Weld_CeilingsWithinTolerance_TakeThePlaneOfTheLargerRoom()
        {
            // Arrange
            var shells = new[] { Room(0, 4, 13, 13), Room(4, 6, 13.0004, 13.0004) };

            // Act
            var result = SmallPieceWeld.Weld(shells, Tolerance.MacroDistance, out double movement);

            // Assert
            Assert.Equal(2, result.Count);
            Assert.Equal(.0004, movement, 9);
            foreach (var shell in result)
            {
                Assert.Equal(6, shell.Face3Ds.Count);
                Assert.All(Corners(shell), p => Assert.True(Math.Abs(p.Z - 10) < 1e-9 || Math.Abs(p.Z - 13) < 1e-9, $"z {p.Z}"));
            }
        }

        [Fact]
        public void Weld_StepBeyondTolerance_ReturnsNull()
        {
            // Arrange
            var shells = new[] { Room(0, 4, 13, 13), Room(4, 6, 13.01, 13.01) };

            // Act
            var result = SmallPieceWeld.Weld(shells, Tolerance.MacroDistance, out double movement);

            // Assert
            Assert.Null(result);
            Assert.Equal(0, movement);
        }

        [Fact]
        public void Weld_ShallowRoofMeetingAFlatCeiling_KeepsTheRoof()
        {
            // Arrange: a 1 in 40 roof is almost parallel to the ceiling it meets, and the shared wall is 0.3 mm off.
            var shells = new[] { Room(0, 4, 13, 13), Room(4.0003, 8, 13, 13.1) };

            // Act
            var result = SmallPieceWeld.Weld(shells, Tolerance.MacroDistance, out double movement);

            // Assert
            Assert.True(movement < 2 * Tolerance.MacroDistance);
            Assert.Equal(13.1, Corners(result[1]).Max(p => p.Z), 6);
            Assert.Equal(13, Corners(result[0]).Max(p => p.Z), 9);
            Assert.Equal(Corners(result[0]).Max(p => p.X), Corners(result[1]).Min(p => p.X), 9);
        }

        [Fact]
        public void Weld_RoofJustUnderAFlatCeiling_IsARealStepAndReturnsNull()
        {
            // Arrange: the low eave is 0.5 mm under the ceiling beside it.
            var shells = new[] { Room(0, 4, 13, 13), Room(4, 8, 12.9995, 13.4) };

            // Act
            var result = SmallPieceWeld.Weld(shells, Tolerance.MacroDistance, out _);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void Weld_SharedWallSlightlyApart_GivesOnePlane()
        {
            // Arrange
            var shells = new[] { Room(0, 4, 13, 13), Room(4.0003, 6, 13, 13) };

            // Act
            var result = SmallPieceWeld.Weld(shells, Tolerance.MacroDistance, out double movement);

            // Assert
            Assert.Equal(Corners(result[0]).Max(p => p.X), Corners(result[1]).Min(p => p.X), 9);
        }
    }
}
