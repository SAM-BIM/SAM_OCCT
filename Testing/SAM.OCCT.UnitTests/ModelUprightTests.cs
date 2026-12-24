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

        /// <summary>A 10 x 4 m room of a building tilted by <paramref name="tilt"/> about the Y axis, then turned by <paramref name="turn"/>.
        /// Its roof falls from 3 m by <paramref name="fall"/>, so it is larger than the floor.</summary>
        private static List<Face3D> SlopedRoofRoom(double fall, double tilt, double turn)
        {
            Point3D At(double x, double y, double z)
            {
                double u = x * System.Math.Cos(tilt) + z * System.Math.Sin(tilt);
                return new Point3D(u * System.Math.Cos(turn) - y * System.Math.Sin(turn), u * System.Math.Sin(turn) + y * System.Math.Cos(turn), z * System.Math.Cos(tilt) - x * System.Math.Sin(tilt));
            }

            double low = 3 - fall;
            return new List<Face3D>
            {
                TestGeometry.CreatePlanarFace(At(0, 0, 0), At(10, 0, 0), At(10, 0, low), At(0, 0, 3)), TestGeometry.CreatePlanarFace(At(10, 0, 0), At(10, 4, 0), At(10, 4, low), At(10, 0, low)),
                TestGeometry.CreatePlanarFace(At(10, 4, 0), At(0, 4, 0), At(0, 4, 3), At(10, 4, low)), TestGeometry.CreatePlanarFace(At(0, 4, 0), At(0, 0, 0), At(0, 0, 3), At(0, 4, 3)),
                TestGeometry.CreatePlanarFace(At(0, 0, 0), At(10, 0, 0), At(10, 4, 0), At(0, 4, 0)), TestGeometry.CreatePlanarFace(At(0, 0, 3), At(10, 0, low), At(10, 4, low), At(0, 4, 3))
            };
        }

        [Theory]
        [InlineData(0.002, 0)]
        [InlineData(0.01, 0)]
        [InlineData(0.1, 0.5)]
        [InlineData(0.9, 0)]
        [InlineData(3, 0.5)]
        public void ModelUp_RoofLargerThanTheFloor_WallsKeepWorldZ(double fall, double turn)
        {
            // Arrange
            List<Face3D> faces = SlopedRoofRoom(fall, 0, turn);

            // Act & Assert
            Assert.Null(LevelFrame.ModelUp(faces));
        }

        [Theory]
        [InlineData(0.01, 0.1, 0)]
        [InlineData(0.1, 0.1, 0.5)]
        [InlineData(0.9, 0.1, 0)]
        [InlineData(0.9, -0.2, 0.5)]
        [InlineData(0.9, 0.3, 1.2)]
        public void ModelUp_TiltedRoomUnderALargerRoof_IsTheNormalOfItsFloor(double fall, double tilt, double turn)
        {
            // Arrange
            List<Face3D> faces = SlopedRoofRoom(fall, tilt, turn);

            // Act
            Vector3D up = LevelFrame.ModelUp(faces);

            // Assert
            Assert.Equal(System.Math.Sin(tilt) * System.Math.Cos(turn), up.X, fall < 0.05 ? 2 : 9);
            Assert.Equal(System.Math.Sin(tilt) * System.Math.Sin(turn), up.Y, fall < 0.05 ? 2 : 9);
            Assert.Equal(System.Math.Cos(tilt), up.Z, fall < 0.05 ? 2 : 9);
        }

        [Fact]
        public void ModelUp_OneLeaningWall_KeepsWorldZ()
        {
            // Arrange: the end wall leans the way the roof falls
            List<Face3D> faces = SlopedRoofRoom(0.9, 0, 0);
            faces[1] = TestGeometry.CreatePlanarFace(new Point3D(10, 0, 0), new Point3D(10, 4, 0), new Point3D(9.7, 4, 2.1), new Point3D(9.7, 0, 2.1));

            // Act & Assert
            Assert.Null(LevelFrame.ModelUp(faces));
        }

        [Theory]
        [InlineData(0, 0.41, 0)]
        [InlineData(0.9, 0.41, 0.5)]
        [InlineData(0.9, -0.41, 0)]
        [InlineData(0.3, 0.7, 1.2)]
        [InlineData(0, 0.95, 0.5)]
        public void ModelUp_RoomTiltedBeyondTheVerticalAngle_IsTheNormalOfItsFloorNearTheReference(double fall, double tilt, double turn)
        {
            // Arrange: the reference is 2 degrees off the floor normal, as the mean of floors with a ramp among them is.
            List<Face3D> faces = SlopedRoofRoom(fall, tilt, turn);
            Vector3D normal = new Vector3D(System.Math.Sin(tilt) * System.Math.Cos(turn), System.Math.Sin(tilt) * System.Math.Sin(turn), System.Math.Cos(tilt));
            Vector3D reference = new Vector3D(normal.X + (fall == 0 ? 0 : 0.035), normal.Y, normal.Z);

            // Act
            Vector3D up = LevelFrame.ModelUp(faces, reference);

            // Assert
            Assert.True((up - normal).Length < 1e-9, $"({up.X}, {up.Y}, {up.Z})");
        }

        [Fact]
        public void ModelUp_SteepRampAsReferenceBetweenUprightWalls_KeepsWorldZ()
        {
            // Arrange: the only floor panel is a ramp of 25 degrees. The walls and the ceiling are level.
            List<Face3D> faces = SlopedRoofRoom(0, 0, 0);
            faces[4] = Quad(0, 10, 0, 4, 0, 4 * System.Math.Tan(25 * System.Math.PI / 180));
            Vector3D reference = faces[4].GetPlane().Normal.Unit;

            // Act & Assert
            Assert.Null(LevelFrame.ModelUp(faces, reference));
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
