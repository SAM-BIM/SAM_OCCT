// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// The order-independent evidence behind <c>Create.Spaces</c>: which free edges of the published faces say that a room is
    /// open (<see cref="RoomClosure"/>), and which cell is a room by its own shell
    /// (<see cref="CellClassifier.EnclosesOwnCentre"/>). Every case is checked in several positions and in both face orders.
    /// </summary>
    public class RoomClosureTests
    {
        private static readonly OcctBuildOptions Options = new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };

        public static IEnumerable<object[]> Poses()
        {
            foreach (bool reversed in new[] { false, true })
            {
                yield return new object[] { "stored", reversed };
                yield return new object[] { "move", reversed };
                yield return new object[] { "z17", reversed };
                yield return new object[] { "x20", reversed };
                yield return new object[] { "y9.4", reversed };
            }
        }

        /// <summary>The point moved, or turned about an axis through (1, -12, 0).</summary>
        private static Point3D Pose(Point3D point3D, string pose)
        {
            double x = point3D.X - 1, y = point3D.Y + 12, z = point3D.Z;
            (double, double) Turn(double u, double v, double degrees)
            {
                double angle = degrees * Math.PI / 180;
                return (u * Math.Cos(angle) - v * Math.Sin(angle), u * Math.Sin(angle) + v * Math.Cos(angle));
            }

            switch (pose)
            {
                case "move": return new Point3D(point3D.X + 7.3, point3D.Y - 4.1, z);
                case "z17": (x, y) = Turn(x, y, 17); break;
                case "x20": (y, z) = Turn(y, z, 20); break;
                case "y9.4": (z, x) = Turn(z, x, 9.4); break;
                default: return point3D;
            }

            return new Point3D(x + 1, y - 12, z);
        }

        private static Face3D Quad(double[] a, double[] b, double[] c, double[] d)
        {
            Point3D P(double[] x) => new Point3D(x[0], x[1], x[2]);
            return TestGeometry.CreatePlanarFace(P(a), P(b), P(c), P(d));
        }

        /// <summary>Floor, roof, and the walls at y0, y1, x0 and x1 of a box 3 m high.</summary>
        private static List<Face3D> Box(double x0, double y0, double x1, double y1, double z0 = 0, double z1 = 3)
        {
            return new List<Face3D>
            {
                Quad(new[] { x0, y0, z0 }, new[] { x1, y0, z0 }, new[] { x1, y1, z0 }, new[] { x0, y1, z0 }),
                Quad(new[] { x0, y0, z1 }, new[] { x1, y0, z1 }, new[] { x1, y1, z1 }, new[] { x0, y1, z1 }),
                Quad(new[] { x0, y0, z0 }, new[] { x1, y0, z0 }, new[] { x1, y0, z1 }, new[] { x0, y0, z1 }),
                Quad(new[] { x0, y1, z0 }, new[] { x1, y1, z0 }, new[] { x1, y1, z1 }, new[] { x0, y1, z1 }),
                Quad(new[] { x0, y0, z0 }, new[] { x0, y1, z0 }, new[] { x0, y1, z1 }, new[] { x0, y0, z1 }),
                Quad(new[] { x1, y0, z0 }, new[] { x1, y1, z0 }, new[] { x1, y1, z1 }, new[] { x1, y0, z1 }),
            };
        }

        private static List<Face3D> Move(IEnumerable<Face3D> face3Ds, string pose, bool reversed)
        {
            List<Face3D> result = face3Ds.Select(x => TestGeometry.CreatePlanarFace(((ISegmentable3D)x.GetExternalEdge3D()).GetPoints().Select(y => Pose(y, pose)).ToArray())).ToList();
            if (reversed)
            {
                result.Reverse();
            }

            return result;
        }

        private static int FreeEdgeCount(IEnumerable<Face3D> loose, string pose, bool reversed, out List<Face3D> detachedFaces)
        {
            List<Face3D> first = Box(0, 0, 4, 4), second = Box(4, 0, 8, 4);
            List<Face3D> published = first.Concat(second.Where((x, i) => i != 4)).Concat(loose).ToList();
            Shell[] cells = { new Shell(Move(first, pose, false)), new Shell(Move(second, pose, false)) };
            return RoomClosure.FreeEdgeCount(Move(published, pose, reversed), cells, Options, out detachedFaces);
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void FreeEdgeCount_SecondRoofSkinAndWallBesideTheRooms_AreNotCounted(string pose, bool reversed)
        {
            // Arrange: a roof skin 62 mm above the roof and a wall 0.21 m from the outside wall, as the solver retains them.
            List<Face3D> loose = new List<Face3D>
            {
                Quad(new[] { 0, 0, 3.062 }, new[] { 4, 0, 3.062 }, new[] { 4, 4, 3.062 }, new[] { 0, 4, 3.062 }),
                Quad(new[] { 0, -0.21, 0 }, new[] { 3, -0.21, 0 }, new[] { 3, -0.21, 3 }, new[] { 0, -0.21, 3 }),
            };

            // Act
            int count = FreeEdgeCount(loose, pose, reversed, out List<Face3D> detachedFaces);

            // Assert
            Assert.Equal(0, count);
            Assert.Equal(2, detachedFaces.Count);
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void FreeEdgeCount_FaceInsideARoomThatTouchesNothing_IsCounted(string pose, bool reversed)
        {
            // Arrange
            Face3D face3D = Quad(new[] { 2, 1, 1.0 }, new[] { 2, 3, 1.0 }, new[] { 2, 3, 2.0 }, new[] { 2, 1, 2.0 });

            // Act
            int count = FreeEdgeCount(new[] { face3D }, pose, reversed, out List<Face3D> detachedFaces);

            // Assert
            Assert.Equal(4, count);
            Assert.Equal(0, detachedFaces.Count);
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void FreeEdgeCount_WallThatReachesFromOutsideIntoARoom_IsCounted(string pose, bool reversed)
        {
            // Arrange: 3 m of the wall stand outside and 1 m inside, where it ends in the air.
            Face3D face3D = Quad(new[] { 1, 2, 1.0 }, new[] { -3, 2, 1.0 }, new[] { -3, 2, 2.0 }, new[] { 1, 2, 2.0 });

            // Act
            int count = FreeEdgeCount(new[] { face3D }, pose, reversed, out List<Face3D> detachedFaces);

            // Assert
            Assert.Equal(4, count);
            Assert.Equal(0, detachedFaces.Count);
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void FreeEdgeCount_WallHangingInARoomFromItsWall_IsCounted(string pose, bool reversed)
        {
            // Arrange: joined to floor, wall and roof, it ends in the middle of the room.
            Face3D face3D = Quad(new[] { 4, 2, 0.0 }, new[] { 6, 2, 0.0 }, new[] { 6, 2, 3.0 }, new[] { 4, 2, 3.0 });

            // Act
            int count = FreeEdgeCount(new[] { face3D }, pose, reversed, out List<Face3D> detachedFaces);

            // Assert
            Assert.True(count > 0);
            Assert.Equal(0, detachedFaces.Count);
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void FreeEdgeCount_ThirdRoomWithoutARoof_IsCounted(string pose, bool reversed)
        {
            // Arrange: a room that leaks. Its faces bound no cell and lie outside both, but they hang together.
            List<Face3D> loose = Box(20, 0, 24, 4).Where((x, i) => i != 1).ToList();

            // Act
            int count = FreeEdgeCount(loose, pose, reversed, out List<Face3D> detachedFaces);

            // Assert
            Assert.Equal(4, count);
            Assert.Equal(0, detachedFaces.Count);
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void FreeEdgeCount_ThirdRoomWhoseRoofStopsShort_CountsTheWallsUnderTheGap(string pose, bool reversed)
        {
            // Arrange: the roof hangs 50 mm above the walls and touches nothing, so only the open tops of the walls tell.
            List<Face3D> loose = Box(20, 0, 24, 4);
            loose[1] = Quad(new[] { 20, 0, 3.05 }, new[] { 24, 0, 3.05 }, new[] { 24, 4, 3.05 }, new[] { 20, 4, 3.05 });

            // Act
            int count = FreeEdgeCount(loose, pose, reversed, out List<Face3D> detachedFaces);

            // Assert
            Assert.Equal(4, count);
            Assert.Equal(1, detachedFaces.Count);
        }

        [Fact]
        public void FreeEdgeCount_CellThatIsNotClosed_CountsEveryFace()
        {
            // Arrange
            List<Face3D> open = Box(0, 0, 4, 4).Where((x, i) => i != 1).ToList();
            Face3D skin = Quad(new[] { 0, 0, 3.062 }, new[] { 4, 0, 3.062 }, new[] { 4, 4, 3.062 }, new[] { 0, 4, 3.062 });

            // Act
            int count = RoomClosure.FreeEdgeCount(open.Concat(new[] { skin }), new[] { new Shell(open) }, Options, out List<Face3D> detachedFaces);

            // Assert
            Assert.Equal(8, count);
            Assert.Equal(0, detachedFaces.Count);
        }

        [Fact]
        public void FreeEdgeCount_NoCells_CountsEveryFace()
        {
            // Arrange
            Face3D skin = Quad(new[] { 0, 0, 3.0 }, new[] { 4, 0, 3.0 }, new[] { 4, 4, 3.0 }, new[] { 0, 4, 3.0 });

            // Act & Assert
            Assert.Equal(4, RoomClosure.FreeEdgeCount(new[] { skin }, null, Options, out List<Face3D> detachedFaces));
            Assert.Equal(0, detachedFaces.Count);
        }

        private static SolverCell Cell(int index, IEnumerable<Face3D> face3Ds, double[] centre, string pose, bool reversed)
        {
            return new SolverCell(index, 48, Pose(new Point3D(centre[0], centre[1], centre[2]), pose), new Shell(Move(face3Ds, pose, reversed)));
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void EnclosesOwnCentre_ClosedNeighbours_AreRooms(string pose, bool reversed)
        {
            // Arrange: the roof of the second room is 1.7 mm off its walls, as a decoded tilted roof can be.
            List<Face3D> second = Box(4, 0, 8, 4);
            second[1] = Quad(new[] { 4, 0, 3.0017 }, new[] { 8, 0, 3.0017 }, new[] { 8, 4, 3.0017 }, new[] { 4, 4, 3.0017 });
            List<SolverCell> cells = new List<SolverCell> { Cell(0, Box(0, 0, 4, 4), new[] { 1.9, 2.1, 1.4 }, pose, reversed), Cell(1, second, new[] { 6.1, 1.8, 1.6 }, pose, reversed) };

            // Act & Assert
            Assert.True(CellClassifier.EnclosesOwnCentre(cells, 0, Options));
            Assert.True(CellClassifier.EnclosesOwnCentre(cells, 1, Options));
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void EnclosesOwnCentre_OpenShellOrCentreOutsideIt_IsNoRoom(string pose, bool reversed)
        {
            // Arrange
            List<SolverCell> cells = new List<SolverCell>
            {
                Cell(0, Box(0, 0, 4, 4).Where((x, i) => i != 5), new[] { 1.9, 2.1, 1.4 }, pose, reversed),
                Cell(1, Box(4, 0, 8, 4), new[] { 12.0, 2.1, 1.4 }, pose, reversed),
            };

            // Act & Assert
            Assert.False(CellClassifier.EnclosesOwnCentre(cells, 0, Options));
            Assert.False(CellClassifier.EnclosesOwnCentre(cells, 1, Options));
        }

        [Theory]
        [MemberData(nameof(Poses))]
        public void EnclosesOwnCentre_OutsideOfTheModelReturnedAsACell_DecidesNeitherItNorTheRooms(string pose, bool reversed)
        {
            // Arrange: the third cell is the outer boundary of the first two.
            List<SolverCell> cells = new List<SolverCell>
            {
                Cell(0, Box(0, 0, 4, 4), new[] { 1.9, 2.1, 1.4 }, pose, reversed),
                Cell(1, Box(4, 0, 8, 4), new[] { 6.1, 1.8, 1.6 }, pose, reversed),
                Cell(2, Box(0, 0, 8, 4), new[] { 3.3, 1.7, 1.2 }, pose, reversed),
            };

            // Act & Assert
            Assert.All(Enumerable.Range(0, 3), x => Assert.False(CellClassifier.EnclosesOwnCentre(cells, x, Options)));
        }

        [Fact]
        public void EnclosesOwnCentre_NoShellOrNoCentre_IsNoRoom()
        {
            // Arrange
            List<SolverCell> cells = new List<SolverCell> { new SolverCell(0, 48, new Point3D(1, 1, 1), null), new SolverCell(1, 48, null, new Shell(Box(0, 0, 4, 4))) };

            // Act & Assert
            Assert.False(CellClassifier.EnclosesOwnCentre(cells, 0, Options));
            Assert.False(CellClassifier.EnclosesOwnCentre(cells, 1, Options));
        }
    }
}
