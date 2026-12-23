// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary><see cref="DrawnRoomCheck"/>: closed rooms of the input against the rooms of a solve.</summary>
    public class DrawnRoomCheckTests
    {
        private static Face3D Quad(params double[] c)
        {
            return new Face3D(new Polygon3D(Enumerable.Range(0, c.Length / 3).Select(i => new Point3D(c[3 * i], c[3 * i + 1], c[3 * i + 2])).ToList()));
        }

        /// <summary>The six sides of a box 4 m deep and 3 m high: west, east, south, north, floor, ceiling.</summary>
        private static List<Face3D> Sides(double x0, double x1)
        {
            return new List<Face3D>
            {
                Quad(x0, 0, 0, x0, 4, 0, x0, 4, 3, x0, 0, 3),
                Quad(x1, 0, 0, x1, 4, 0, x1, 4, 3, x1, 0, 3),
                Quad(x0, 0, 0, x1, 0, 0, x1, 0, 3, x0, 0, 3),
                Quad(x0, 4, 0, x1, 4, 0, x1, 4, 3, x0, 4, 3),
                Quad(x0, 0, 0, x1, 0, 0, x1, 4, 0, x0, 4, 0),
                Quad(x0, 0, 3, x1, 0, 3, x1, 4, 3, x0, 4, 3)
            };
        }

        private static SolverCell Box(int index, double x0, double x1)
        {
            return new SolverCell(index, (x1 - x0) * 12, null, new Shell(Sides(x0, x1)));
        }

        private static List<SolverDiagnostic> Report(DrawnRoomCheck.Result result)
        {
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            DrawnRoomCheck.Report(result, diagnostics);
            return diagnostics.All.ToList();
        }

        [Fact]
        public void Compare_SameRooms_ReportsNothing()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9) };

            // Act
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(drawn, new[] { Box(0, 4, 9), Box(1, 0, 4) }, 0.05);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void Compare_WallMovedByCapture_ReportsNothing()
        {
            // Arrange: a 0.3 m gap between two rooms closed on its midline
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4.3, 9) };

            // Act
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(drawn, new[] { Box(0, 0, 4.15), Box(1, 4.15, 9) }, 0.05);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void Compare_RoomWithoutSolvedCell_IsMissing()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9) };

            // Act
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(drawn, new[] { Box(0, 0, 4) }, 0.05);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(DiagnosticCode.DrawnRoomLost, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.StartsWith("1 closed room drawn in the input is missing from the result: 60.0 m3 at (6.50, 2.00, 1.50).", diagnostic.Message);
            Assert.Single(diagnostic.Point3Ds);
        }

        [Fact]
        public void Compare_NoSolvedCells_AllAreMissing()
        {
            // Act
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(new[] { Box(0, 0, 4), Box(1, 4, 9) }, null, 0.05);

            // Assert
            Assert.Equal(2, result.Missing.Count);
            Assert.Empty(result.Joined);
        }

        [Fact]
        public void Compare_TwoRoomsInOneSolvedCell_AreJoined()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9), Box(2, 20, 24) };

            // Act
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(drawn, new[] { Box(0, 0, 9), Box(1, 20, 24) }, 0.05);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(DiagnosticCode.DrawnRoomsJoined, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Contains("60.0 m3 at (6.50, 2.00, 1.50), 48.0 m3 at (2.00, 2.00, 1.50) became one room of 108.0 m3", diagnostic.Message);
        }

        [Fact]
        public void Compare_DrawnSliver_IsIgnored()
        {
            // Act
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(new[] { Box(0, 0, 0.004) }, new SolverCell[0], 0.05);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void Compare_NarrowRoomLostWithoutCapture_IsStillMissing()
        {
            // Act: narrow alone is no excuse, only a proven capture is
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(new[] { Box(0, 0, 0.3) }, new SolverCell[0], 0.05, x => false);

            // Assert
            Assert.Equal(DiagnosticCode.DrawnRoomLost, Assert.Single(Report(result)).Code);
        }

        [Fact]
        public void Compare_RoomOrder_DoesNotChangeTheMessages()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9), Box(2, 20, 24), Box(3, 30, 34) };
            SolverCell[] solved = { Box(0, 0, 9) };

            // Act
            IEnumerable<string> forward = Report(DrawnRoomCheck.Compare(drawn, solved, 0.05)).Select(x => x.Message);
            drawn.Reverse();
            IEnumerable<string> reversed = Report(DrawnRoomCheck.Compare(drawn, solved, 0.05)).Select(x => x.Message);

            // Assert
            Assert.Equal(forward, reversed);
        }

        [Fact]
        public void Report_ManyMissingRooms_NamesTenAndCountsTheRest()
        {
            // Arrange
            List<SolverCell> drawn = Enumerable.Range(0, 13).Select(i => Box(i, 10 * i, 10 * i + 4)).ToList();

            // Act
            SolverDiagnostic diagnostic = Assert.Single(Report(DrawnRoomCheck.Compare(drawn, new SolverCell[0], 0.05)));

            // Assert
            Assert.StartsWith("13 closed rooms", diagnostic.Message);
            Assert.Contains(" and 3 more.", diagnostic.Message);
            Assert.Equal(13, diagnostic.Point3Ds.Count);
        }

        /// <summary>Two rooms with a drawn 0.3 m space between them. Stage A either puts the two sides of the space on one plane or
        /// leaves them apart.</summary>
        [Theory]
        [InlineData(4.15, 4.15, true)]
        [InlineData(4.0, 4.3, false)]
        public void ClosedByCapture_SidesOfANarrowSpace_FollowsTheCleanPlanes(double west, double east, bool expected)
        {
            // Arrange
            List<Face3D> drawn = Sides(0, 4).Concat(Sides(4, 4.3)).Concat(Sides(4.3, 9)).ToList();
            List<Face3D> clean = Sides(0, west).Concat(Sides(west, west + 0.001)).Concat(Sides(east, 9)).ToList();
            clean[6] = Quad(west, 0, 0, west, 4, 0, west, 4, 3, west, 0, 3);
            clean[7] = Quad(east, 0, 0, east, 4, 0, east, 4, 3, east, 0, 3);
            List<List<int>> sources = Enumerable.Range(0, clean.Count).Select(i => new List<int> { i }).ToList();

            // Act
            bool closed = DrawnRoomCheck.ClosedByCapture(Box(1, 4, 4.3), drawn, clean, sources, 0.01);
            bool room = DrawnRoomCheck.ClosedByCapture(Box(0, 0, 4), drawn, clean, sources, 0.01);

            // Assert
            Assert.Equal(expected, closed);
            Assert.False(room);
        }

        [Fact]
        public void Compare_SpaceClosedByCapture_IsInfoAndDoesNotJoinItsNeighbour()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 4.3), Box(2, 4.3, 9) };

            // Act
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(drawn, new[] { Box(0, 0, 4.3), Box(1, 4.3, 9) }, 0.05, x => x.Index == 1);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(DiagnosticCode.DrawnSpaceClosed, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Info, diagnostic.Severity);
        }

        [Fact]
        public void Compare_SpaceThatSurvives_IsNotReportedAsClosed()
        {
            // Act: the capture test is only asked for rooms that are not in the result on their own
            DrawnRoomCheck.Result result = DrawnRoomCheck.Compare(new[] { Box(0, 0, 4) }, new[] { Box(0, 0, 4) }, 0.05, x => true);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void AddDrawnRooms_OnlyWarnings_ReachTheWorkflow()
        {
            // Arrange
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnRoomLost, OcctDiagnosticSeverity.Warning, "lost");
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnRoomsJoined, OcctDiagnosticSeverity.Warning, "joined");
            diagnostics.Add(SolverStage.Snap, DiagnosticCode.DrawnSpaceClosed, OcctDiagnosticSeverity.Info, "closed");
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Info, "dropped");
            List<string> warnings = new List<string>();

            // Act
            RoomSolvers.AddDrawnRooms(warnings, diagnostics);
            RoomSolvers.AddDrawnRooms(warnings, null);

            // Assert
            Assert.Equal(new[] { "lost", "joined" }, warnings);
        }

        [Fact]
        public void DiagnosticCode_DrawnRoomCodes_AreAppendedAndClosedSpaceIsShownAtSummary()
        {
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 1, (int)DiagnosticCode.DrawnRoomLost);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 2, (int)DiagnosticCode.DrawnRoomsJoined);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 3, (int)DiagnosticCode.DrawnSpaceClosed);
            Assert.Equal(DiagnosticDetail.Summary, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.DrawnSpaceClosed));
        }
    }
}
