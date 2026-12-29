// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary><see cref="OpenRoomCheck"/>: a room with one side missing in the input is named, and complete buildings stay quiet.</summary>
    public class OpenRoomCheckTests
    {
        private static Face3D Quad(params double[] c)
        {
            return new Face3D(new Polygon3D(Enumerable.Range(0, c.Length / 3).Select(i => new Point3D(c[3 * i], c[3 * i + 1], c[3 * i + 2])).ToList()));
        }

        /// <summary>The six sides of a box: west, east, south, north, floor, ceiling.</summary>
        private static List<Face3D> Box(double x0, double x1, double y0, double y1, double z0, double z1)
        {
            return new List<Face3D>
            {
                Quad(x0, y0, z0, x0, y1, z0, x0, y1, z1, x0, y0, z1),
                Quad(x1, y0, z0, x1, y1, z0, x1, y1, z1, x1, y0, z1),
                Quad(x0, y0, z0, x1, y0, z0, x1, y0, z1, x0, y0, z1),
                Quad(x0, y1, z0, x1, y1, z0, x1, y1, z1, x0, y1, z1),
                Quad(x0, y0, z0, x1, y0, z0, x1, y1, z0, x0, y1, z0),
                Quad(x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1)
            };
        }

        /// <summary>Turned about z, tilted about x, then moved.</summary>
        private static Point3D Pose(Point3D p, int pose)
        {
            double turn = new[] { 0, 0.3, 1.1, 0 }[pose], tilt = new[] { 0, 0, 0.6, 0 }[pose], move = new[] { 0, 0, 0, 5e5 }[pose];
            double x = p.X * System.Math.Cos(turn) - p.Y * System.Math.Sin(turn), y = p.X * System.Math.Sin(turn) + p.Y * System.Math.Cos(turn);
            return new Point3D(x + move, y * System.Math.Cos(tilt) - p.Z * System.Math.Sin(tilt) + move, y * System.Math.Sin(tilt) + p.Z * System.Math.Cos(tilt));
        }

        private static List<Face3D> Pose(IEnumerable<Face3D> faces, int pose)
        {
            return faces.Select(x => new Face3D(new Polygon3D(((ISegmentable3D)x.GetExternalEdge3D()).GetPoints().ConvertAll(y => Pose(y, pose))))).ToList();
        }

        public static IEnumerable<object[]> MissingSides()
        {
            return from side in new[] { 0, 2, 3, 4, 5 } from pose in Enumerable.Range(0, 4) from reversed in new[] { false, true } select new object[] { side, pose, reversed };
        }

        [Theory]
        [MemberData(nameof(MissingSides))]
        public void Find_RoomWithOneSideMissing_NamesOnePlaceInIt(int side, int pose, bool reversed)
        {
            // Arrange: two rooms with a common wall; only the second is in the result
            List<Face3D> open = Box(0, 4, 0, 4, 0, 3), closed = Box(4, 9, 0, 4, 0, 3);
            List<Face3D> drawn = Pose(open.Where((x, i) => i != side).Concat(closed.Skip(1)), pose);
            if (reversed)
            {
                drawn.Reverse();
            }

            // Act
            List<Point3D> places = OpenRoomCheck.Find(drawn, new[] { new Shell(Pose(closed, pose)) });

            // Assert
            Assert.True(new Shell(Pose(open, pose)).Inside(Assert.Single(places)));
        }

        [Theory]
        [InlineData(4)] // floor
        [InlineData(5)] // ceiling
        public void Find_WideLowRoomWithoutFloorOrCeiling_IsNamed(int side)
        {
            // Arrange: the opening takes up almost half of the view
            List<Face3D> drawn = Box(0, 20, 0, 15, 0, 2.7).Where((x, i) => i != side).ToList();

            // Act and assert
            Assert.Single(OpenRoomCheck.Find(drawn, new[] { new Shell(Box(50, 54, 0, 4, 0, 3)) }));
        }

        [Fact]
        public void Find_CompleteBuilding_NamesNothing()
        {
            // Arrange: both rooms are in the result
            List<Face3D> first = Box(0, 4, 0, 4, 0, 3), second = Box(4, 9, 0, 4, 0, 3);

            // Act and assert
            Assert.Empty(OpenRoomCheck.Find(first.Concat(second.Skip(1)), new[] { new Shell(first), new Shell(second) }));
        }

        [Fact]
        public void Find_RoomKnownFromTheDrawing_IsNotNamedAgain()
        {
            // Arrange: a closed volume of the input is DrawnVolumeCheck's business
            List<Face3D> lost = Box(0, 4, 0, 4, 0, 3);

            // Act and assert
            Assert.Single(OpenRoomCheck.Find(lost, new Shell[0]));
            Assert.Empty(OpenRoomCheck.Find(lost, new[] { new Shell(lost) }));
        }

        public static IEnumerable<object[]> OutdoorPlaces()
        {
            yield return new object[] { "balcony with parapets", Box(0, 4, -1.5, 0, 0, 1.1).Where((x, i) => i != 5 && i != 3).ToArray() };
            yield return new object[] { "canopy and floor", new[] { Quad(0, -2, 0, 4, -2, 0, 4, 0, 0, 0, 0, 0), Quad(0, -2, 3, 4, -2, 3, 4, 0, 3, 0, 0, 3) } };
            yield return new object[] { "roof with parapets", Box(0, 4, 0, 4, 3, 4.1).Where((x, i) => i < 4).ToArray() };
            yield return new object[] { "second skin", Box(-0.3, 4.3, -0.3, 4.3, -0.3, 3.3).ToArray() };
            yield return new object[] { "garden walls", new[] { Quad(0, -5, 0, 0, 0, 0, 0, 0, 2, 0, -5, 2), Quad(4, -5, 0, 4, 0, 0, 4, 0, 2, 4, -5, 2) } };
        }

        [Theory]
        [MemberData(nameof(OutdoorPlaces))]
        public void Find_PlaceOutsideACompleteRoom_IsNotNamed(string name, Face3D[] outside)
        {
            // Arrange
            List<Face3D> room = Box(0, 4, 0, 4, 0, 3);

            // Act
            List<Point3D> places = OpenRoomCheck.Find(room.Concat(outside), new[] { new Shell(room) });

            // Assert
            Assert.True(places.Count == 0, name);
        }

        [Fact]
        public void Find_RecessBetweenRooms_IsNotNamed()
        {
            // Arrange: open to the south only, and every panel around it bounds a room
            List<List<Face3D>> rooms = new List<List<Face3D>>
            {
                Box(-4, 0, -2, 4, 0, 3), Box(3, 7, -2, 4, 0, 3), Box(0, 3, 0, 4, 0, 3), Box(-4, 7, -2, 4, 3, 6), Box(-4, 7, -2, 4, -3, 0)
            };

            // Act and assert
            Assert.Empty(OpenRoomCheck.Find(rooms.SelectMany(x => x), rooms.Select(x => new Shell(x))));
        }

        [Fact]
        public void Run_FailureInTheCheck_IsReportedAndNotThrown()
        {
            // Arrange
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            SolverCell cell = new SolverCell(0, 48, null, new Shell(Box(0, 4, 0, 4, 0, 3)));

            // Act
            OpenRoomCheck.Run(Box(0, 4, 0, 4, 0, 3), new[] { cell }, () => throw new System.InvalidOperationException("test"), diagnostics);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(diagnostics.All);
            Assert.Equal(DiagnosticCode.DrawnVolumeCheckSkipped, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
        }

        [Fact]
        public void Report_ManyPlaces_IsOneWarningThatReachesTheWorkflow()
        {
            // Arrange
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            List<string> warnings = new List<string>();

            // Act
            OpenRoomCheck.Report(new List<Point3D>(), diagnostics);
            OpenRoomCheck.Report(Enumerable.Range(0, 12).Select(x => new Point3D(x, 0, 0)).ToList(), diagnostics);
            RoomSolvers.AddDrawnVolumes(warnings, diagnostics);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(diagnostics.All);
            Assert.Equal(DiagnosticCode.DrawnRoomOpen, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal(12, diagnostic.Point3Ds.Count);
            Assert.Contains("and 2 more", diagnostic.Message);
            Assert.Equal((int)DiagnosticCode.DrawnVolumeCheckSkipped + 1, (int)DiagnosticCode.DrawnRoomOpen);
            Assert.Equal(diagnostic.Message, Assert.Single(warnings));
        }
    }
}
