// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Recovery = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// PR #105 review items R1-R3 on hand-built clusters, so they run without the native OCCT layer: the ground,
    /// excluded-panel and sliver reports, and the diagnostic codes they publish.
    /// </summary>
    public class RecoveryReportTests
    {
        private static Face3D Rectangle(double x0, double y0, double x1, double y1, double z) =>
            new Face3D(new Polygon3D(new List<Point3D> { new Point3D(x0, y0, z), new Point3D(x1, y0, z), new Point3D(x1, y1, z), new Point3D(x0, y1, z) }));

        private static Face3D Wall(double x0, double x1, double z0, double z1) =>
            new Face3D(new Polygon3D(new List<Point3D> { new Point3D(x0, 0, z0), new Point3D(x1, 0, z0), new Point3D(x1, 0, z1), new Point3D(x0, 0, z1) }));

        /// <summary>A room as SAM stores it: a space, its floor and roof panels and their relations.</summary>
        private static Space Room(AdjacencyCluster cluster, string name, double x0, double y0, double x1, double y1, double floor, double height = 3,
            PanelType floorType = PanelType.FloorExposed, Func<Point3D, Point3D> move = null)
        {
            move = move ?? (p => p);
            Face3D Moved(Face3D face) => new Face3D(new Polygon3D(((ISegmentable3D)face.GetExternalEdge3D()).GetPoints().Select(move).ToList()));
            var space = new Space(name, move(new Point3D((x0 + x1) / 2, (y0 + y1) / 2, floor + height / 2)));
            cluster.AddObject(space);
            foreach (var (type, face) in new[] { (floorType, Rectangle(x0, y0, x1, y1, floor)), (PanelType.Roof, Rectangle(x0, y0, x1, y1, floor + height)) })
            {
                var panel = Analytical.Create.Panel((Construction)null, type, Moved(face));
                cluster.AddObject(panel);
                cluster.AddRelation(space, panel);
            }
            return space;
        }

        private static Panel Excluded(double x0, double y0, double x1, double y1, double z, Func<Point3D, Point3D> move = null)
        {
            move = move ?? (p => p);
            var face = Rectangle(x0, y0, x1, y1, z);
            return Analytical.Create.Panel((Construction)null, PanelType.Roof,
                new Face3D(new Polygon3D(((ISegmentable3D)face.GetExternalEdge3D()).GetPoints().Select(move).ToList())));
        }

        private static string Report(AdjacencyCluster cluster, Panel excluded, Vector3D up = null)
        {
            var diagnostics = new SolverDiagnostics();
            Recovery.ReportExcluded(cluster, new[] { excluded }, diagnostics, up);
            var line = Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoveryExcluded));
            Assert.Equal(OcctDiagnosticSeverity.Warning, line.Severity);
            Assert.Contains(excluded.Guid.ToString(), line.Message);
            return line.Message;
        }

        // ── R3: slivers ────────────────────────────────────────────────────────

        [Theory]
        [InlineData(0.001, 13.8)]   // the 1 mm tower roof strips
        [InlineData(0.0005, 27.0)]  // as recovered: 0.51 mm x 27 m
        [InlineData(0.015, 3.0)]
        public void IsSliver_NarrowLongStrip_IsReported(double width, double length)
        {
            Assert.True(Recovery.IsSliver(Rectangle(0, 0, length, width, 5), out double measured, out double measuredLength));
            Assert.Equal(width, measured, 9);
            Assert.Equal(length, measuredLength, 9);
        }

        [Theory]
        [InlineData(0.042, 27.0)]   // tower intermediate FloorExposed strip
        [InlineData(0.0225, 7.2)]   // narrowest legitimate tower wall
        [InlineData(0.111, 6.22)]   // S-02 cavity panel
        [InlineData(0.15, 4.0)]     // split-level step wall
        [InlineData(0.01, 0.05)]    // small, but not elongated
        [InlineData(5.0, 5.0)]
        public void IsSliver_LegitimateNarrowOrSmallPanel_IsNotReported(double width, double length)
        {
            Assert.False(Recovery.IsSliver(Rectangle(0, 0, length, width, 5), out _, out _));
        }

        [Fact]
        public void IsSliver_ThinBentStrip_UsesMeanWidthNotHull()
        {
            // An L-shaped strip 1 mm wide with 5 m arms: its convex hull is 5 m wide.
            var points = new List<Point3D>
            {
                new Point3D(0, 0, 0), new Point3D(5, 0, 0), new Point3D(5, .001, 0),
                new Point3D(.001, .001, 0), new Point3D(.001, 5, 0), new Point3D(0, 5, 0)
            };
            Assert.True(Recovery.IsSliver(new Face3D(new Polygon3D(points)), out double width, out _));
            Assert.InRange(width, .0009, .0011);
        }

        [Fact]
        public void IsSliver_TiltedStrip_MeasuresInItsOwnPlane()
        {
            double c = Math.Cos(.3), s = Math.Sin(.3);
            var points = ((ISegmentable3D)Rectangle(0, 0, 10, .002, 0).GetExternalEdge3D()).GetPoints()
                .Select(p => new Point3D(c * p.X + s * p.Z, p.Y, c * p.Z - s * p.X)).ToList();
            Assert.True(Recovery.IsSliver(new Face3D(new Polygon3D(points)), out double width, out _));
            Assert.Equal(.002, width, 9);
        }

        [Fact]
        public void ReportSlivers_KeepsPanelAndNamesItsSpace()
        {
            var cluster = new AdjacencyCluster();
            var space = Room(cluster, "Room", 0, 0, 4, 3, 10);
            var strip = Analytical.Create.Panel((Construction)null, PanelType.Roof, Rectangle(4, 0, 4.001, 3, 13));
            cluster.AddObject(strip);
            cluster.AddRelation(space, strip);
            var diagnostics = new SolverDiagnostics();

            Recovery.ReportSlivers(cluster, diagnostics);

            var line = Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoverySliver));
            Assert.Equal(OcctDiagnosticSeverity.Warning, line.Severity);
            Assert.Contains(strip.Guid.ToString(), line.Message);
            Assert.Contains("'Room'", line.Message);
            Assert.Contains("1 mm wide", line.Message);
            Assert.Equal(3, cluster.GetPanels().Count);
        }

        // ── R1: ground report ──────────────────────────────────────────────────

        [Fact]
        public void ReportGround_NoPanelOnDatum_SaysSoAndKeepsTypes()
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Lower", 0, 0, 4, 3, 12.24);
            Room(cluster, "Upper", 5, 0, 9, 3, 12.603);
            var diagnostics = new SolverDiagnostics();

            Recovery.ReportGround(cluster, diagnostics);

            var line = Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoveryGround));
            Assert.Equal(OcctDiagnosticSeverity.Info, line.Severity);
            Assert.Contains("0 SlabOnGrade and 0 underground", line.Message);
            Assert.Contains("2 unshared floors above the datum stay FloorExposed, from z = 12.24 to 12.603 m", line.Message);
            Assert.Contains("UpdatePanelTypes or SetPanelType", line.Message);
            Assert.Equal(2, cluster.GetPanels().Count(p => p.PanelType == PanelType.FloorExposed));
        }

        [Fact]
        public void ReportGround_SlabOnDatum_CountsWithoutAdvice()
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Ground", 0, 0, 4, 3, 0, floorType: PanelType.SlabOnGrade);
            var diagnostics = new SolverDiagnostics();

            Recovery.ReportGround(cluster, diagnostics);

            var line = Assert.Single(diagnostics.All);
            Assert.Contains("1 SlabOnGrade and 0 underground", line.Message);
            Assert.DoesNotContain("SetPanelType", line.Message);
        }

        [Theory]
        [InlineData(0.005, true)]
        [InlineData(-0.02, true)]
        [InlineData(0.03, true)]
        [InlineData(0.0005, false)]
        [InlineData(0.05, false)]
        public void ReportGround_FloorNearDatumOutsideTolerance_Warns(double z, bool warn)
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Near", 0, 0, 4, 3, z);
            var diagnostics = new SolverDiagnostics();

            Recovery.ReportGround(cluster, diagnostics);

            var warnings = diagnostics.OfCode(DiagnosticCode.PanelRecoveryGround).Where(d => d.Severity == OcctDiagnosticSeverity.Warning).ToList();
            Assert.Equal(warn ? 1 : 0, warnings.Count);
            if (warn)
                Assert.Contains("Confirm whether it is in ground contact", warnings[0].Message);
        }

        // ── R2: excluded panels ────────────────────────────────────────────────

        [Fact]
        public void ReportExcluded_PodiumSlabUnderOneRoom_NamesItAndTheGap()
        {
            var cluster = new AdjacencyCluster();
            var room = Room(cluster, "Wing", 0, 0, 4, 3, 12.24);
            Room(cluster, "Other", 10, 0, 14, 3, 12.24);

            string message = Report(cluster, Excluded(0, 0, 4, 3, 12.16));

            Assert.Contains($"'Wing' {room.Guid} (12 m2, 0.08 m above)", message);
            Assert.Contains("covering 100 %", message);
            Assert.DoesNotContain("'Other'", message);
            Assert.DoesNotContain("ambiguous", message);
            Assert.Contains("horizontal", message);
        }

        [Fact]
        public void ReportExcluded_SpansTwoRoomsAtDifferentHeights_ListsBoth()
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Low", 0, 0, 2, 3, 12.368);
            Room(cluster, "High", 2, 0, 4, 3, 12.603);

            string message = Report(cluster, Excluded(0, 0, 4, 3, 12.262));

            Assert.Contains("'Low'", message);
            Assert.Contains("'High'", message);
            Assert.Contains("0.106 m above", message);
            Assert.Contains("0.341 m above", message);
            Assert.DoesNotContain("ambiguous", message);
        }

        [Fact]
        public void ReportExcluded_StackedRooms_OnlyTheLowerIsDirectlyAbove()
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Storey1", 0, 0, 4, 3, 12.24);
            Room(cluster, "Storey2", 0, 0, 4, 3, 15.29);

            string message = Report(cluster, Excluded(0, 0, 4, 3, 12.16));

            Assert.Contains("'Storey1'", message);
            Assert.DoesNotContain("'Storey2'", message);
        }

        [Fact]
        public void ReportExcluded_PartlyUnderNoRoom_IsMarkedAmbiguous()
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Room", 0, 0, 4, 3, 12.24);

            string message = Report(cluster, Excluded(0, 0, 4, 6, 12.16));

            Assert.Contains("covering 50 %", message);
            Assert.Contains("The association is ambiguous", message);
        }

        [Fact]
        public void ReportExcluded_EdgeContactOnly_IsIgnored()
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Main", 0, 0, 3.99, 3, 12.24);
            Room(cluster, "Far", 3.99, 0, 8, 3, 27.0);

            string message = Report(cluster, Excluded(0, 0, 4, 3, 12.16));

            Assert.Contains("'Main'", message);
            Assert.DoesNotContain("'Far'", message);
        }

        [Fact]
        public void ReportExcluded_DetachedRoofAboveRooms_HasNoRoomAbove()
        {
            var cluster = new AdjacencyCluster();
            Room(cluster, "Room", 0, 0, 4, 3, 10);

            string message = Report(cluster, Excluded(0, 0, 4, 3, 14));

            Assert.Contains("Rooms above: none.", message);
        }

        [Fact]
        public void ReportExcluded_RecoveryRefused_SaysNotAssessed()
        {
            string message = Report(null, Excluded(0, 0, 4, 3, 12));

            Assert.Contains("not assessed", message);
        }

        [Fact]
        public void ReportExcluded_RigidlyTiltedBuilding_GivesTheSameAssociation()
        {
            double angle = .1638;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            Point3D Tilt(Point3D p) => new Point3D(c * p.X + s * p.Z, p.Y, c * p.Z - s * p.X);
            var cluster = new AdjacencyCluster();
            Room(cluster, "Low", 0, 0, 2, 3, 12.368, move: Tilt);
            Room(cluster, "High", 2, 0, 4, 3, 12.603, move: Tilt);
            Room(cluster, "Away", 20, 0, 24, 3, 9.0, move: Tilt);
            var up = new Vector3D(s, 0, c); // the rotated world Z

            string tilted = Report(cluster, Excluded(0, 0, 4, 3, 12.262, Tilt), up);

            Assert.Contains("'Low' ", tilted);
            Assert.Contains("'High' ", tilted);
            Assert.DoesNotContain("'Away'", tilted);
            Assert.Contains("0.106 m above", tilted);
            Assert.Contains("0.341 m above", tilted);
            Assert.Contains("horizontal", tilted);
        }

        // ── Codes ──────────────────────────────────────────────────────────────

        [Fact]
        public void DiagnosticCode_RecoveryCodes_AreAppendedAfterTheExistingCodes()
        {
            Assert.Equal(29, (int)DiagnosticCode.PanelRecoveryRefused);
            Assert.Equal(30, (int)DiagnosticCode.PanelRecoveryMove);
            Assert.Equal(31, (int)DiagnosticCode.PanelRecoveryGround);
            Assert.Equal(32, (int)DiagnosticCode.PanelRecoveryExcluded);
            Assert.Equal(33, (int)DiagnosticCode.PanelRecoverySliver);
            Assert.Equal(38, Enum.GetValues(typeof(DiagnosticCode)).Cast<int>().Max()); // DrawnVolumeCheckSkipped, the last code
        }

        [Fact]
        public void GetDiagnosticDetail_GroundAssumption_IsShownAtSummary()
        {
            Assert.Equal(DiagnosticDetail.Summary, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.PanelRecoveryGround));
            Assert.Equal(DiagnosticDetail.Standard, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.PanelRecoveryMove));
            Assert.Equal(DiagnosticDetail.Standard, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.PanelRecoveryExcluded));
            Assert.Equal(DiagnosticDetail.Standard, SolverDiagnosticExtensions.GetDiagnosticDetail(DiagnosticCode.PanelRecoverySliver));
        }

        [Fact]
        public void ReportedWarnings_SurviveSummaryFiltering()
        {
            var cluster = new AdjacencyCluster();
            var space = Room(cluster, "Room", 0, 0, 4, 3, .005);
            var strip = Analytical.Create.Panel((Construction)null, PanelType.Roof, Rectangle(4, 0, 4.001, 3, 3.005));
            cluster.AddObject(strip);
            cluster.AddRelation(space, strip);
            var diagnostics = new SolverDiagnostics();
            Recovery.ReportGround(cluster, diagnostics);
            Recovery.ReportSlivers(cluster, diagnostics);
            Recovery.ReportExcluded(cluster, new[] { Excluded(0, 0, 4, 3, -.1) }, diagnostics);

            var summary = new Diagnostics(DiagnosticDetail.Summary);
            foreach (var record in SAM.Analytical.OCCT.Solver.SolverReportFormat.FormatDiagnosticRecords(diagnostics, "SAM_OCCT_RECOVERY"))
                summary.Add(record.Diagnostic);

            Assert.Equal(4, summary.Count);
            Assert.Equal(3, summary.Count(d => d.Severity == DiagnosticSeverity.Warning));
        }
    }
}
