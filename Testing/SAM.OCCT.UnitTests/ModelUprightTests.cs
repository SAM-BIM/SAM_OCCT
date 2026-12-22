// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// The up direction of a tilted model, and the removal of
    /// zero-width spikes from clean loops (SAM-BIM/SAM_OCCT#93).
    /// </summary>
    public class ModelUprightTests
    {
        private static Face3D Quad(double x0, double x1, double y0, double y1, double z0, double z1)
        {
            // z0 on the y0 side, z1 on the y1 side
            return TestGeometry.CreatePlanarFace(new Point3D(x0, y0, z0), new Point3D(x1, y0, z0), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1));
        }

        /// <summary>A 10 x 10 m level at the given height, in a model tilted by <paramref name="angle"/> about the X axis.</summary>
        private static Face3D TiltedLevel(double height, double angle)
        {
            Point3D At(double x, double y) => new Point3D(x, y * System.Math.Cos(angle) - height * System.Math.Sin(angle), y * System.Math.Sin(angle) + height * System.Math.Cos(angle));
            return TestGeometry.CreatePlanarFace(At(0, 0), At(10, 0), At(10, 10), At(0, 10));
        }

        [Fact]
        public void ModelUp_LevelFloorsUnderAPitchedRoof_IsNotTilted()
        {
            // Arrange: 100 m2 of level floor under 80 m2 of roof at about 11 degrees.
            List<Face3D> faces = new List<Face3D> { Quad(0, 10, 0, 10, 0, 0), Quad(0, 10, 0, 8, 3, 4.6) };

            // Act & Assert
            Assert.Null(LevelFrame.ModelUp(faces));
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(0.15)]
        [InlineData(-0.15)]
        public void ModelUp_TiltedLevels_IsTheirCommonNormal(double angle)
        {
            // Arrange: two levels of the tilted model, and a smaller roof that is level in the world.
            List<Face3D> faces = new List<Face3D> { TiltedLevel(0, angle), TiltedLevel(3, angle), Quad(0, 5, 0, 5, 6, 6) };

            // Act
            Vector3D up = LevelFrame.ModelUp(faces);

            // Assert
            Assert.Equal(0, up.X, 9);
            Assert.Equal(-System.Math.Sin(angle), up.Y, 9);
            Assert.Equal(System.Math.Cos(angle), up.Z, 9);
        }

        [Fact]
        public void WithoutSpikes_LoopThatTurnsBackOnItself_KeepsTheAreaWithoutTheSpike()
        {
            // Arrange: a square with a spike of no width from its corner.
            List<Point3D> loop = new List<Point3D> { new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(4, 6, 0), new Point3D(4, 4, 0), new Point3D(0, 4, 0) };

            // Act
            List<Point3D> result = SnappedPanel.WithoutSpikes(loop, 1e-6);

            // Assert
            Assert.DoesNotContain(result, x => x.Y > 5);
            Assert.Equal(16, TestGeometry.CreatePlanarFace(result.ToArray()).GetArea(), 9);
        }

        [Fact]
        public void WithoutSpikes_NarrowButRealTooth_IsKept()
        {
            // Arrange: a tooth 1 mm wide.
            List<Point3D> loop = new List<Point3D> { new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(4, 6, 0), new Point3D(3.999, 6, 0), new Point3D(3.999, 4, 0), new Point3D(0, 4, 0) };

            // Act & Assert
            Assert.Equal(loop.Count, SnappedPanel.WithoutSpikes(loop, 1e-6).Count);
        }
    }
}
