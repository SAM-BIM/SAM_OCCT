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
    /// <summary><see cref="DrawnVolumeCheck"/>: closed volumes of the input against the rooms of a solve.</summary>
    public class DrawnVolumeCheckTests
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

        private static List<SolverDiagnostic> Report(DrawnVolumeCheck.Result result)
        {
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            DrawnVolumeCheck.Report(result, diagnostics);
            return diagnostics.All.ToList();
        }

        [Fact]
        public void Compare_SameRooms_ReportsNothing()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9) };

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(drawn, new[] { Box(0, 4, 9), Box(1, 0, 4) }, 0.05);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void Compare_WallMovedByCapture_ReportsNothing()
        {
            // Arrange: a 0.3 m gap between two rooms closed on its midline
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4.3, 9) };

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(drawn, new[] { Box(0, 0, 4.15), Box(1, 4.15, 9) }, 0.05);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void Compare_RoomWithoutSolvedCell_IsMissing()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9) };

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(drawn, new[] { Box(0, 0, 4) }, 0.05);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(DiagnosticCode.DrawnVolumeMissing, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.StartsWith("1 closed volume drawn in the input has no room in the result: 60.0 m3 at (6.50, 2.00, 1.50). If it is a room,", diagnostic.Message);
            Assert.Single(diagnostic.Point3Ds);
        }

        [Fact]
        public void Compare_NoSolvedCells_AllAreMissing()
        {
            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { Box(0, 0, 4), Box(1, 4, 9) }, null, 0.05);

            // Assert
            Assert.Equal(2, result.Missing.Count);
            Assert.Empty(result.Merged);
        }

        [Fact]
        public void Compare_TwoRoomsInOneSolvedCell_AreMerged()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9), Box(2, 20, 24) };

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(drawn, new[] { Box(0, 0, 9), Box(1, 20, 24) }, 0.05);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(DiagnosticCode.DrawnVolumesMerged, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Contains("60.0 m3 at (6.50, 2.00, 1.50), 48.0 m3 at (2.00, 2.00, 1.50) became one room of 108.0 m3", diagnostic.Message);
        }

        [Fact]
        public void Compare_DrawnSliver_IsIgnored()
        {
            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { Box(0, 0, 0.004) }, new SolverCell[0], 0.05);

            // Assert
            Assert.Empty(Report(result));
        }

        [Theory]
        [InlineData((int)CaptureEvidence.None, DiagnosticCode.DrawnVolumeMissing, OcctDiagnosticSeverity.Warning)]
        [InlineData((int)CaptureEvidence.WithinReach, DiagnosticCode.DrawnVolumeAmbiguous, OcctDiagnosticSeverity.Info)]
        [InlineData((int)CaptureEvidence.Consolidated, DiagnosticCode.DrawnVolumeConsolidated, OcctDiagnosticSeverity.Info)]
        public void Compare_LostVolume_FollowsTheCaptureEvidence(int evidence, DiagnosticCode code, OcctDiagnosticSeverity severity)
        {
            // Act: only a volume that no capture setting explains is called missing
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { Box(0, 0, 0.3) }, new SolverCell[0], 0.05, x => (CaptureEvidence)evidence);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(code, diagnostic.Code);
            Assert.Equal(severity, diagnostic.Severity);
        }

        [Fact]
        public void Compare_CavityMergedIntoARoom_IsAmbiguousAndTheRoomIsKept()
        {
            // Arrange: a room, the 0.3 m cavity beside it, and one solved room that holds both
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 4.3) };

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(drawn, new[] { Box(0, 0, 4.3) }, 0.05, x => x.Index == 1 ? CaptureEvidence.WithinReach : CaptureEvidence.None);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(DiagnosticCode.DrawnVolumeAmbiguous, diagnostic.Code);
            Assert.Contains("3.6 m3 at (4.15, 2.00, 1.50) (no wider than the bucket size", diagnostic.Message);
        }

        [Theory]
        [InlineData(1.9, true)]  // the marker (x = 2) is outside, but most of the volume is in no room either
        [InlineData(2.1, true)]  // the marker is inside, but it alone would call the volume kept
        [InlineData(3.7, false)] // a wall moved by a bucket
        public void Compare_VolumeCutByAMovedWall_IsNotDecidedByTheMarkerAlone(double wall, bool reported)
        {
            // Act: a drawn room of 4 m of which the solve kept the part up to the wall
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { Box(0, 0, 4) }, new[] { Box(0, 0, wall) }, 0.05);

            // Assert
            Assert.Equal(reported, result.Missing.Count + result.Ambiguous.Count == 1);
            Assert.Empty(result.Merged);
        }

        [Fact]
        public void Compare_MarkerInANeighbourButMostOfTheVolumeLost_IsAmbiguousNotMerged()
        {
            // Arrange: the west room took the strip up to x = 6.6 of the room at 4..9, whose marker is at x = 6.5
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), new SolverCell(1, 60, null, Box(1, 4, 9).Shell) };

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(drawn, new[] { Box(0, 0, 6.6), Box(1, 6.6, 9) }, 0.05);

            // Assert: the matcher alone calls both merged, although a room of its own remains
            Assert.Empty(result.Merged);
            Assert.Empty(result.Missing);
        }

        [Fact]
        public void Compare_VolumeDividedByTheSolve_ReportsNothing()
        {
            // Act: every part of the drawn volume is in a room
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { Box(0, 0, 4) }, new[] { Box(0, 0, 2.1), Box(1, 2.1, 4) }, 0.05);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void Compare_RoomOrder_DoesNotChangeTheMessages()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 9), Box(2, 20, 24), Box(3, 30, 34) };
            SolverCell[] solved = { Box(0, 0, 9) };

            // Act
            IEnumerable<string> forward = Report(DrawnVolumeCheck.Compare(drawn, solved, 0.05)).Select(x => x.Message);
            drawn.Reverse();
            IEnumerable<string> reversed = Report(DrawnVolumeCheck.Compare(drawn, solved, 0.05)).Select(x => x.Message);

            // Assert
            Assert.Equal(forward, reversed);
        }

        [Fact]
        public void Report_ManyMissingRooms_NamesTenAndCountsTheRest()
        {
            // Arrange
            List<SolverCell> drawn = Enumerable.Range(0, 13).Select(i => Box(i, 10 * i, 10 * i + 4)).ToList();

            // Act
            SolverDiagnostic diagnostic = Assert.Single(Report(DrawnVolumeCheck.Compare(drawn, new SolverCell[0], 0.05)));

            // Assert
            Assert.StartsWith("13 closed volumes", diagnostic.Message);
            Assert.Contains(" and 3 more.", diagnostic.Message);
            Assert.Equal(13, diagnostic.Point3Ds.Count);
        }

        /// <summary>Two rooms with a drawn 0.3 m space between them. Stage A either puts the two sides of the space on one plane or
        /// leaves them apart.</summary>
        [Theory]
        [InlineData(4.15, 4.15, 0.4, (int)CaptureEvidence.Consolidated)]
        [InlineData(4.0, 4.3, 0.4, (int)CaptureEvidence.WithinReach)]
        [InlineData(4.0, 4.3, 0.2, (int)CaptureEvidence.None)]
        public void Evidence_SidesOfANarrowVolume_FollowsTheCleanPlanesAndTheBucket(double west, double east, double bucket, int expected)
        {
            // Arrange
            List<Face3D> drawn = Sides(0, 4).Concat(Sides(4, 4.3)).Concat(Sides(4.3, 9)).ToList();
            List<Face3D> clean = Sides(0, west).Concat(Sides(west, west + 0.001)).Concat(Sides(east, 9)).ToList();
            clean[6] = Quad(west, 0, 0, west, 4, 0, west, 4, 3, west, 0, 3);
            clean[7] = Quad(east, 0, 0, east, 4, 0, east, 4, 3, east, 0, 3);
            List<List<int>> sources = Enumerable.Range(0, clean.Count).Select(i => new List<int> { i }).ToList();

            // Act
            List<double> buckets = drawn.ConvertAll(x => bucket);
            CaptureEvidence narrow = DrawnVolumeCapture.Evidence(Box(1, 4, 4.3), drawn, buckets, clean, sources, 0.01);
            CaptureEvidence room = DrawnVolumeCapture.Evidence(Box(0, 0, 4), drawn, buckets, clean, sources, 0.01);

            // Assert
            Assert.Equal((CaptureEvidence)expected, narrow);
            Assert.Equal(CaptureEvidence.None, room);
        }

        [Fact]
        public void Compare_SpaceClosedByCapture_IsInfoAndDoesNotJoinItsNeighbour()
        {
            // Arrange
            List<SolverCell> drawn = new List<SolverCell> { Box(0, 0, 4), Box(1, 4, 4.3), Box(2, 4.3, 9) };

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(drawn, new[] { Box(0, 0, 4.3), Box(1, 4.3, 9) }, 0.05, x => x.Index == 1 ? CaptureEvidence.Consolidated : CaptureEvidence.None);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(Report(result));
            Assert.Equal(DiagnosticCode.DrawnVolumeConsolidated, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Info, diagnostic.Severity);
        }

        [Fact]
        public void Compare_SpaceThatSurvives_IsNotReportedAsClosed()
        {
            // Act: the capture test is only asked for rooms that are not in the result on their own
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { Box(0, 0, 4) }, new[] { Box(0, 0, 4) }, 0.05, x => CaptureEvidence.Consolidated);

            // Assert
            Assert.Empty(Report(result));
        }

        [Fact]
        public void AddDrawnVolumes_OnlyWarnings_ReachTheWorkflow()
        {
            // Arrange
            SolverDiagnostics diagnostics = new SolverDiagnostics();
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumeMissing, OcctDiagnosticSeverity.Warning, "lost");
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumesMerged, OcctDiagnosticSeverity.Warning, "joined");
            diagnostics.Add(SolverStage.Snap, DiagnosticCode.DrawnVolumeConsolidated, OcctDiagnosticSeverity.Info, "closed");
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumeAmbiguous, OcctDiagnosticSeverity.Info, "ambiguous");
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Info, "dropped");
            List<string> warnings = new List<string>();

            // Act
            RoomSolvers.AddDrawnVolumes(warnings, diagnostics);
            RoomSolvers.AddDrawnVolumes(warnings, null);

            // Assert
            Assert.Equal(new[] { "lost", "joined" }, warnings);
        }

        [Fact]
        public void DiagnosticCode_DrawnVolumeCodes_AreAppendedAndTheInfosAreShownAtSummary()
        {
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 1, (int)DiagnosticCode.DrawnVolumeMissing);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 2, (int)DiagnosticCode.DrawnVolumesMerged);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 3, (int)DiagnosticCode.DrawnVolumeConsolidated);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 4, (int)DiagnosticCode.DrawnVolumeAmbiguous);
            Assert.Equal(DiagnosticDetail.Summary, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.DrawnVolumeAmbiguous));
            Assert.Equal(DiagnosticDetail.Summary, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.DrawnVolumeConsolidated));
        }
    }
}
