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
            Assert.StartsWith("1 closed volume drawn in the input is missing in the result: 60.0 m3 at (6.50, 2.00, 1.50) m. If it is a room,", diagnostic.Message);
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
            Assert.Contains("60.0 m3 at (6.50, 2.00, 1.50) m, 48.0 m3 at (2.00, 2.00, 1.50) m became one room of 108.0 m3", diagnostic.Message);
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
            Assert.Contains("3.6 m3 at (4.15, 2.00, 1.50) m (no wider than the bucket size", diagnostic.Message);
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

        /// <summary>A room from <paramref name="x0"/> to <paramref name="x1"/> and <paramref name="y0"/> to <paramref name="y1"/>, 3 m high, turned about the origin.</summary>
        private static SolverCell Turned(int index, double x0, double x1, double y0, double y1, double degrees)
        {
            double cos = System.Math.Cos(degrees * System.Math.PI / 180), sin = System.Math.Sin(degrees * System.Math.PI / 180);
            Face3D Side(params (double X, double Y, double Z)[] c)
            {
                return Quad(c.SelectMany(p => new[] { p.X * cos - p.Y * sin, p.X * sin + p.Y * cos, p.Z }).ToArray());
            }

            return new SolverCell(index, (x1 - x0) * (y1 - y0) * 3, null, new Shell(new List<Face3D>
            {
                Side((x0, y0, 0), (x0, y1, 0), (x0, y1, 3), (x0, y0, 3)),
                Side((x1, y0, 0), (x1, y1, 0), (x1, y1, 3), (x1, y0, 3)),
                Side((x0, y0, 0), (x1, y0, 0), (x1, y0, 3), (x0, y0, 3)),
                Side((x0, y1, 0), (x1, y1, 0), (x1, y1, 3), (x0, y1, 3)),
                Side((x0, y0, 0), (x1, y0, 0), (x1, y1, 0), (x0, y1, 0)),
                Side((x0, y0, 3), (x1, y0, 3), (x1, y1, 3), (x0, y1, 3))
            }));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(15)]
        [InlineData(44)]
        [InlineData(45)]
        [InlineData(46)]
        [InlineData(90)]
        public void Compare_TurnedCorridor_GivesTheSameAnswerAtEveryAngle(double degrees)
        {
            // Arrange: a 10 x 1 m corridor. At 45 degrees every point of a grid along the world axes is on its middle plane.
            SolverCell corridor = Turned(0, 0, 10, 0, 1, degrees);

            // Act
            DrawnVolumeCheck.Result outer = DrawnVolumeCheck.Compare(new[] { corridor }, new[] { Turned(0, 0, 10, 0, 0.45, degrees), Turned(1, 0, 10, 0.55, 1, degrees) }, 0.05);
            DrawnVolumeCheck.Result inner = DrawnVolumeCheck.Compare(new[] { corridor }, new[] { Turned(0, 0, 10, 0.4, 0.6, degrees) }, 0.05);
            DrawnVolumeCheck.Result strip = DrawnVolumeCheck.Compare(new[] { corridor, Turned(1, -10, 0, 0, 1, degrees) }, new[] { Turned(0, -10, 10, 0.4, 0.6, degrees) }, 0.05);
            DrawnVolumeCheck.Result lost = DrawnVolumeCheck.Compare(new[] { corridor }, new[] { Turned(0, 0, 10, 5, 6, degrees) }, 0.05);

            // Assert
            Assert.Empty(Report(outer)); // 90 % is kept, in two parts
            Assert.Contains("(about 20 % of it is in a room)", Assert.Single(Report(inner), x => x.Code == DiagnosticCode.DrawnVolumeMissing).Message);
            Assert.Equal(2, strip.Missing.Count); // a 12 m3 strip is not two 30 m3 rooms made one
            Assert.Empty(strip.Merged);
            Assert.DoesNotContain("%", Assert.Single(Report(lost), x => x.Code == DiagnosticCode.DrawnVolumeMissing).Message);
        }

        [Fact]
        public void Compare_VolumeWithoutAnInterior_IsAmbiguous()
        {
            // Arrange: one side only, so no point can be shown to be inside
            SolverCell open = new SolverCell(0, 48, null, new Shell(Sides(0, 4).Take(1).ToList()));

            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { open }, new SolverCell[0], 0.05);

            // Assert
            Assert.Empty(result.Missing);
            Assert.Equal(DrawnVolumeCheck.ReasonNoPoint, Assert.Single(result.Ambiguous).Reason);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(45)]
        public void Compare_MarkersOnSolvedBoundaries_DoNotDependOnTheOrderOfTheResult(double degrees)
        {
            // Arrange: two rooms, and three solved rooms whose shared walls go through the middle of both
            SolverCell[] drawn = { Turned(0, 0, 10, 0, 1, degrees), Turned(1, 0, 10, 1, 2, degrees) };
            SolverCell[] solved = { Turned(0, 0, 10, -0.5, 0.5, degrees), Turned(1, 0, 10, 0.5, 1.5, degrees), Turned(2, 0, 10, 1.5, 2.5, degrees) };

            // Act
            DrawnVolumeCheck.Result forward = DrawnVolumeCheck.Compare(drawn, solved, 0.05);
            DrawnVolumeCheck.Result reversed = DrawnVolumeCheck.Compare(drawn, Enumerable.Reverse(solved), 0.05);

            // Assert: neither room has a solved room of its own, so both are uncertain
            Assert.Equal(2, forward.Ambiguous.Count);
            Assert.Equal(Report(forward).Select(x => x.Message), Report(reversed).Select(x => x.Message));
        }

        [Fact]
        public void Compare_CavityMergedIntoARoom_NamesTheRoomThatHoldsIt()
        {
            // Act
            DrawnVolumeCheck.Result result = DrawnVolumeCheck.Compare(new[] { Box(0, 0, 4), Box(1, 4, 4.3) }, new[] { Box(0, 0, 4.3) }, 0.05,
                x => x.Index == 1 ? CaptureEvidence.WithinReach : CaptureEvidence.None);

            // Assert
            Assert.Contains("now part of a room of 51.6 m3", Assert.Single(Report(result)).Message);
        }

        private static CaptureEvidence BoxEvidence(double x0, double x1, IEnumerable<double> buckets, List<Face3D> clean = null, List<List<int>> sources = null, params Face3D[] extra)
        {
            List<Face3D> drawn = Sides(x0, x1).Concat(extra).ToList();
            clean = clean ?? drawn;
            return DrawnVolumeCapture.Evidence(Box(0, x0, x1), drawn, buckets.ToList(), clean, sources ?? Enumerable.Range(0, clean.Count).Select(i => new List<int> { i }).ToList(), 0.01);
        }

        [Theory]
        [InlineData(0, 4.01)] // one wall
        [InlineData(4, 3.01)] // the floor only
        public void Evidence_OneLargeBucket_DoesNotExplainALostRoom(int side, double bucket)
        {
            // Arrange
            double[] buckets = Enumerable.Repeat(0.4, 6).ToArray();
            buckets[side] = bucket;

            // Act and Assert: the opposite side does not reach
            Assert.Equal(CaptureEvidence.None, BoxEvidence(0, 4, buckets));
        }

        [Fact]
        public void Evidence_LargeBucketsOnBothSidesOfARoom_DoNotMakeItNarrow()
        {
            // Act and Assert: a 4 x 4 x 3 m room is no cavity, whatever the bucket sizes
            Assert.Equal(CaptureEvidence.None, BoxEvidence(0, 4, Enumerable.Repeat(5.0, 6)));
        }

        [Fact]
        public void Evidence_FragmentNearASide_DoesNotLendItsBucket()
        {
            // Arrange: a 0.3 m space whose walls do not reach, and a 0.2 m strip with a large bucket 8 mm from each wall
            Face3D west = Quad(4.008, 1.9, 0, 4.008, 2.1, 0, 4.008, 2.1, 3, 4.008, 1.9, 3);
            Face3D east = Quad(4.292, 1.9, 0, 4.292, 2.1, 0, 4.292, 2.1, 3, 4.292, 1.9, 3);

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, BoxEvidence(4, 4.3, new[] { 0.2, 0.2, 0.2, 0.2, 0.2, 0.2, 1, 1 }, null, null, west, east));
        }

        [Fact]
        public void Evidence_DisjointFragmentsOnOnePlane_AreNotAJoin()
        {
            // Arrange: both walls are still there. Two strips attributed to them share a plane, but no area.
            List<Face3D> clean = Sides(0, 4);
            clean.Add(Quad(2, 0, 0, 2, 0.1, 0, 2, 0.1, 3, 2, 0, 3));
            clean.Add(Quad(2, 3.9, 0, 2, 4, 0, 2, 4, 3, 2, 3.9, 3));
            List<List<int>> sources = new[] { 0, 1, 2, 3, 4, 5, 0, 1 }.Select(i => new List<int> { i }).ToList();

            // Act and Assert
            Assert.Equal(CaptureEvidence.None, BoxEvidence(0, 4, Enumerable.Repeat(0.1, 6), clean, sources));
        }

        [Fact]
        public void Evidence_JoinedPlaneWhileBothSidesRemain_IsNotAJoin()
        {
            // Arrange: a full face attributed to both sides, but the sides are still where they were drawn
            List<Face3D> clean = Sides(4, 4.3);
            clean.Add(Quad(4.15, 0, 0, 4.15, 4, 0, 4.15, 4, 3, 4.15, 0, 3));
            List<List<int>> sources = Enumerable.Range(0, 6).Select(i => new List<int> { i }).ToList();
            sources.Add(new List<int> { 0, 1 });

            // Act and Assert
            Assert.Equal(CaptureEvidence.WithinReach, BoxEvidence(4, 4.3, Enumerable.Repeat(0.4, 6), clean, sources));
        }

        [Fact]
        public void Evidence_FaceWithoutReliableSources_IsNotUsed()
        {
            // Arrange
            List<Face3D> clean = new List<Face3D> { Quad(4.15, 0, 0, 4.15, 4, 0, 4.15, 4, 3, 4.15, 0, 3) };

            // Act: null stands for a face whose sources are only the nearest panels
            CaptureEvidence known = BoxEvidence(4, 4.3, Enumerable.Repeat(0.4, 6), clean, new List<List<int>> { new List<int> { 0, 1 } });
            CaptureEvidence guessed = BoxEvidence(4, 4.3, Enumerable.Repeat(0.4, 6), clean, new List<List<int>> { null });

            // Assert
            Assert.Equal(CaptureEvidence.Consolidated, known);
            Assert.Equal(CaptureEvidence.WithinReach, guessed);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Run_FailureInTheCheck_IsReportedAndNotThrown(bool inDrawing)
        {
            // Arrange
            SolverDiagnostics diagnostics = new SolverDiagnostics();

            // Act: the solve is complete at this point, so its caller must get the result
            DrawnVolumeCheck.Run(() => inDrawing ? throw new System.InvalidOperationException("test") : new[] { Box(0, 0, 4) }, new SolverCell[0], 0.05,
                x => throw new System.InvalidOperationException("test"), diagnostics);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(diagnostics.All);
            Assert.Equal(DiagnosticCode.DrawnVolumeCheckSkipped, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Contains("The solved geometry is not affected", diagnostic.Message);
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
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DrawnVolumeCheckSkipped, OcctDiagnosticSeverity.Warning, "not checked");
            diagnostics.Add(SolverStage.Heal, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Info, "dropped");
            List<string> warnings = new List<string>();

            // Act
            RoomSolvers.AddDrawnVolumes(warnings, diagnostics);
            RoomSolvers.AddDrawnVolumes(warnings, null);

            // Assert
            Assert.Equal(new[] { "lost", "joined", "not checked" }, warnings);
        }

        [Fact]
        public void DiagnosticCode_DrawnVolumeCodes_AreAppendedAndTheInfosAreShownAtSummary()
        {
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 1, (int)DiagnosticCode.DrawnVolumeMissing);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 2, (int)DiagnosticCode.DrawnVolumesMerged);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 3, (int)DiagnosticCode.DrawnVolumeConsolidated);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 4, (int)DiagnosticCode.DrawnVolumeAmbiguous);
            Assert.Equal((int)DiagnosticCode.PanelRecoverySliver + 5, (int)DiagnosticCode.DrawnVolumeCheckSkipped);
            Assert.Equal(DiagnosticDetail.Summary, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.DrawnVolumeAmbiguous));
            Assert.Equal(DiagnosticDetail.Summary, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.DrawnVolumeConsolidated));
        }
    }
}
