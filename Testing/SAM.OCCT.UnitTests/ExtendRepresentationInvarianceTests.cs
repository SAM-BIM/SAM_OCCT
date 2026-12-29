// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020–2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Planar;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    [Collection(ExtendCensusCollection.Name)]
    public class ExtendRepresentationInvarianceTests
    {
        private const double Tolerance = 1e-6;

        private static Face3D Wall((double Y, double Z)[] outline, params (double Y, double Z)[][] holes)
        {
            Plane plane = new Plane(new Point3D(4, 3.1, 1.75), new Vector3D(0, 1, 0), new Vector3D(0, 0, -1));
            Polygon2D Loop(IEnumerable<(double Y, double Z)> loop)
                => new Polygon2D(loop.Select(p => new Point2D(p.Y - 3.1, 1.75 - p.Z)).ToList());
            return Face3D.Create(plane, Loop(outline), holes.Select(x => (IClosed2D)Loop(x)));
        }

        private static (double Y, double Z)[] Box(double left, double bottom, double right, double top)
            => new[] { (left, bottom), (right, bottom), (right, top), (left, top) };

        private static (double Y, double Z)[] Jog(double width)
            => new[] { (0.0, 3.0), (0.0, 0.0), (10.0, 0.0), (10.0, 3.0), (10.0 - width, 3.0), (10.0 - width, 6.0), (0.0, 6.0) };

        private static SnappedPanel Panel(Face3D face) => new SnappedPanel(0, face, 1.0, 0.2, 0.5);

        [Fact]
        public void PreservesExtendBoundary_AddedAreaDoesNotHideMissingWall()
        {
            Face3D original = Wall(Box(0, 0, 10, 4));
            Face3D missingMiddle = Wall(new[] { (0.0, 0.0), (3.0, 0.0), (3.0, 1.0), (7.0, 1.0), (7.0, 0.0), (10.0, 0.0), (10.0, 6.0), (0.0, 6.0) });
            Assert.True(missingMiddle.GetArea() > original.GetArea());
            Assert.False(SnappedPanel.PreservesExtendBoundary(original, missingMiddle, Tolerance));
        }

        [Fact]
        public void PreservesExtendBoundary_MovedOrFilledOpeningIsRefused()
        {
            Face3D original = Wall(Box(0, 0, 10, 4), Box(2, 1, 4, 2));
            Face3D moved = Wall(Box(0, 0, 10, 6), Box(3, 1, 5, 2));
            Face3D filled = Wall(Box(0, 0, 10, 6));
            Face3D preserved = Wall(Box(0, 0, 10, 6), Box(2, 1, 4, 2));
            Assert.True(SnappedPanel.PreservesExtendBoundary(original, preserved, Tolerance));
            Assert.False(SnappedPanel.PreservesExtendBoundary(original, moved, Tolerance));
            Assert.False(SnappedPanel.PreservesExtendBoundary(original, filled, Tolerance));
        }

        [Theory]
        [InlineData(2e-6, true)]
        [InlineData(4.9998e-6, true)]
        [InlineData(5.0002e-6, false)]
        [InlineData(6e-6, false)]
        public void WeldExteriorForExtend_LimitsVertexDisplacementIndependentlyOfLoopStart(double gap, bool accepted)
        {
            (double Y, double Z)[] loop = new[] { (0.0, 0.0), (5.0, 0.0), (5.0, 3.0), (5.0 - gap, 3.0), (5.0 - 2 * gap, 3.0), (5.0 - 2 * gap, 6.0), (0.0, 6.0) };
            foreach (int start in Enumerable.Range(0, loop.Length))
            {
                Face3D source = Wall(loop.Skip(start).Concat(loop.Take(start)).ToArray(), Box(1, 1, 2, 2));
                Face3D welded = SnappedPanel.WeldExteriorForExtend(source, Tolerance);
                if (!accepted)
                {
                    Assert.Null(welded);
                    continue;
                }

                Assert.NotNull(welded);
                Assert.Single(welded.GetInternalEdge3Ds());
                Assert.Equal(5, ((ISegmentable2D)welded.ExternalEdge2D).GetPoints().Count);
            }
        }

        [Fact]
        public void ExtendTopTo_FallbackRetainsApertureNearWallBoundary()
        {
            Face3D original = Wall(Jog(0.9e-6), Box(9.8, 3.5, 9.99998, 4.5));
            SnappedPanel panel = Panel(original);
            Assert.True(panel.ExtendTopTo(6.05, Tolerance));
            Assert.Equal(0, panel.Face3D.GetBoundingBox().Min.Z, 5);
            Assert.Equal(6.05, panel.Face3D.GetBoundingBox().Max.Z, 5);
            Assert.Equal(60.5 - (9.99998 - 9.8), panel.Face3D.GetArea(), 4);
            Assert.Single(panel.Face3D.GetInternalEdge3Ds());
            Assert.Empty(panel.ExtendDiagnostics);
        }

        [Fact]
        public void ExtendTopTo_DoorSharesWallBase_PreservesTheOpening()
        {
            Face3D original = Wall(new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 4.0), (5.0, 4.0), (5.0, 5.0), (0.0, 5.0) },
                Box(2, 0, 3, 2));
            Assert.True(original.IsValid());
            Assert.Single(original.GetInternalEdge3Ds());
            Face3D ordinary = original.Extend(new Plane(new Point3D(0, 0, 6), Vector3D.WorldZ), SAM.Core.Tolerance.Angle, Tolerance);
            Assert.NotNull(ordinary);
            Assert.True(ordinary.IsValid());
            Assert.Single(ordinary.GetInternalEdge3Ds());

            SnappedPanel panel = Panel(original);
            Assert.True(panel.ExtendTopTo(6, Tolerance));
            Assert.Equal(6, panel.Face3D.GetBoundingBox().Max.Z, 6);
            Face3D result = panel.Face3D;
            Assert.Equal(ordinary.GetArea(), result.GetArea(), 6);
            BoundingBox3D opening = new BoundingBox3D(((ISegmentable3D)Assert.Single(result.GetInternalEdge3Ds())).GetPoints());
            Assert.Equal(2, opening.Min.Y, 6);
            Assert.Equal(3, opening.Max.Y, 6);
            Assert.Equal(0, opening.Min.Z, 6);
            Assert.Equal(2, opening.Max.Z, 6);
            Assert.Empty(panel.ExtendDiagnostics);
        }

        [Theory]
        [InlineData(7.0, 0.1, 8.0, 7.0, 8.0)]
        [InlineData(-1.0, 2.0, 19.0, 9.0, 9.0)]
        public void ExtendTopToPlane_SlopedCapOrScalarFallbackKeepsOpeningAndSpan(double intercept, double slope, double capExtreme,
            double expectedNear, double expectedFar)
        {
            SnappedPanel panel = Panel(Wall(Jog(0.9e-6), Box(2, 1, 4, 2)));
            Plane cap = new Plane(new Point3D(4, 0, intercept), new Vector3D(0, -slope, 1));
            Assert.True(panel.ExtendTopToPlane(cap, capExtreme, 0, Tolerance));
            List<Point3D> boundary = ((ISegmentable3D)panel.Face3D.GetExternalEdge3D()).GetPoints();
            Assert.Equal(expectedNear, boundary.Where(x => Math.Abs(x.Y) < 1e-5).Max(x => x.Z), 5);
            Assert.Equal(expectedFar, boundary.Where(x => Math.Abs(x.Y - 10) < 1e-5).Max(x => x.Z), 5);
            Assert.Equal(0, boundary.Min(x => x.Y), 5);
            Assert.Equal(10, boundary.Max(x => x.Y), 5);
            Assert.Single(panel.Face3D.GetInternalEdge3Ds());
            Assert.Empty(panel.ExtendDiagnostics);
        }

        [Fact]
        public void ExtendTopTo_OrdinaryRectangleKeepsTheFastPathAndNoOp()
        {
            SnappedPanel panel = Panel(Wall(Box(0, 0, 10, 6)));
            Assert.True(panel.ExtendTopTo(6.05, Tolerance));
            Face3D extended = panel.Face3D;
            Assert.Equal(60.5, extended.GetArea(), 6);
            Assert.False(panel.ExtendTopTo(6.05, Tolerance));
            Assert.Same(extended, panel.Face3D);
            Assert.Empty(panel.ExtendDiagnostics);
        }

        [Fact]
        public void SetVerticalFootprint_SecondEndFails_LeavesFaceAndTelemetryUnchanged()
        {
            Face3D original = Wall(Jog(2e-3), Box(1, 1, 2, 2));
            ContactEvidence contact = ContactFixtures.Evidence(original, 0.1);
            SnappedPanel panel = ContactFixtures.Skin(0, original, contact);
            Plane originalPlane = panel.Plane;
            int extendCount = SnappedPanel.PlaneOpsExtendCount;
            int holeCount = SnappedPanel.HoleDroppedCount;

            Assert.False(panel.SetVerticalFootprint(new Point2D(4, -1), new Point2D(4, -1 + 2e-6), Tolerance));
            Assert.Same(original, panel.Face3D);
            Assert.Same(originalPlane, panel.Plane);
            Assert.Same(contact, panel.LiveContactEvidence);
            Assert.Equal(extendCount, SnappedPanel.PlaneOpsExtendCount);
            Assert.Equal(holeCount, SnappedPanel.HoleDroppedCount);
            Assert.Empty(panel.ExtendDiagnostics);
            Assert.Empty(panel.ExtendDiagnosticSeverities);
        }

        [Fact]
        public void SetVerticalFootprint_SecondEndFails_DoesNotReportTheDiscardedHoleTrim()
        {
            Face3D original = Wall(Jog(2e-3), Box(1, 1, 2, 2));
            int holeCount = SnappedPanel.HoleDroppedCount;
            SnappedPanel panel = Panel(original);
            Assert.False(panel.SetVerticalFootprint(new Point2D(4, 2.1), new Point2D(4, 2.1 + 2e-6), Tolerance));
            Assert.Same(original, panel.Face3D);
            Assert.Single(panel.Face3D.GetInternalEdge3Ds());
            Assert.Equal(holeCount, SnappedPanel.HoleDroppedCount);
            Assert.Empty(panel.ExtendDiagnostics);
        }

        [Fact]
        public void ExtendTopTo_WhenBoundedRetryCannotKeepWall_LeavesOneWarning()
        {
            Face3D original = Wall(new[]
            {
                (0.0, 3.0), (0.0, 0.0), (10.0, 0.0), (10.0, 3.0), (9.9999992, 3.0),
                (9.9999992, 3.000006), (9.9999992, 3.000012), (9.9999992, 3.000018),
                (9.9999992, 6.0), (0.0, 6.0)
            });
            SnappedPanel panel = Panel(original);
            Assert.False(panel.ExtendTopTo(6.05, Tolerance));
            Assert.Same(original, panel.Face3D);
            Assert.StartsWith("SAM_OCCT_EXTEND3D_RISKY:", Assert.Single(panel.ExtendDiagnostics), StringComparison.Ordinal);
            Assert.Equal(OcctDiagnosticSeverity.Warning, Assert.Single(panel.ExtendDiagnosticSeverities));
            DiagnosticRecord summary = Assert.Single(SolverReportFormat.FormatExtendPanelDiagnosticRecords(new[] { panel })
                .FilterDiagnosticRecords(DiagnosticDetail.Summary));
            Assert.Equal(DiagnosticSeverity.Warning, summary.Diagnostic.Severity);
        }
    }
}
