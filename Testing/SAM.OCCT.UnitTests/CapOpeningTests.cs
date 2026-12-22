// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Floor and roof openings through Clean3D and Extend3D: growing a cap moves its outline only; a loop stays open only where an
    /// Air panel declares it, cut to that panel; every other loop is a source gap and is closed with a Warning; Air panels are
    /// carried through. Pure-managed (no native). The results do not depend on how SAM's Face2D.Offset treats holes.
    /// </summary>
    public class CapOpeningTests
    {
        private const double Tolerance = 1e-6;
        private const double AreaTolerance = 1e-4;

        /// <summary>A 10 x 10 m slab (z=0, x/y 0..10) with a 2 x 2 m opening at x/y 4..6.</summary>
        private static SnappedPanel SlabWithOpening()
        {
            Face3D face = Face3D.Create(new List<IClosedPlanar3D>
            {
                new Polygon3D(new List<Point3D> { new Point3D(0, 0, 0), new Point3D(10, 0, 0), new Point3D(10, 10, 0), new Point3D(0, 10, 0) }),
                new Polygon3D(new List<Point3D> { new Point3D(4, 4, 0), new Point3D(6, 4, 0), new Point3D(6, 6, 0), new Point3D(4, 6, 0) })
            });
            return new SnappedPanel(0, face, 1, 0.3, 0.5);
        }

        private static SnappedPanel WallAlongX(double x)
        {
            return new SnappedPanel(1, TestGeometry.CreatePlanarFace(
                new Point3D(x, 0, 0), new Point3D(x, 10, 0), new Point3D(x, 10, 3), new Point3D(x, 0, 3)), 1, 0.3, 0.5);
        }

        private static void AssertOpeningUnchanged(SnappedPanel slab)
        {
            List<IClosedPlanar3D> holes = slab.Face3D.GetInternalEdge3Ds();
            Assert.NotNull(holes);
            Assert.Single(holes);
            BoundingBox3D box = holes[0].GetBoundingBox();
            Assert.Equal(4.0, box.Min.X, 6);
            Assert.Equal(4.0, box.Min.Y, 6);
            Assert.Equal(6.0, box.Max.X, 6);
            Assert.Equal(6.0, box.Max.Y, 6);
            Assert.Equal(4.0, holes[0].GetArea(), 6); // same 2 x 2 shape
        }

        [Fact]
        public void GrowOutward_SlabWithOpening_GrowsPerimeterAndKeepsOpeningInPlace()
        {
            // Arrange
            SnappedPanel slab = SlabWithOpening();

            // Act
            bool grown = slab.GrowOutward(0.5, Tolerance);

            // Assert - 11 x 11 perimeter, opening at its original position and shape, 121 - 4 = 117 m2 net
            Assert.True(grown);
            BoundingBox3D outer = slab.Face3D.GetExternalEdge3D().GetBoundingBox();
            Assert.Equal(-0.5, outer.Min.X, 6);
            Assert.Equal(-0.5, outer.Min.Y, 6);
            Assert.Equal(10.5, outer.Max.X, 6);
            Assert.Equal(10.5, outer.Max.Y, 6);
            Assert.Equal(121.0, slab.Face3D.GetExternalEdge3D().GetArea(), 4);
            AssertOpeningUnchanged(slab);
            Assert.Equal(117.0, slab.GetArea(), 4);
        }

        [Fact]
        public void GrowOutward_SlabWithOpening_PreservedOpeningEmitsNoHoleDropDiagnostic()
        {
            // Arrange
            SnappedPanel slab = SlabWithOpening();

            // Act
            slab.GrowOutward(0.5, Tolerance);

            // Assert - nothing was lost, so nothing is reported (instance diagnostics; the static counter is shared across tests)
            Assert.DoesNotContain(slab.ExtendDiagnostics, d => d.Contains("SAM_OCCT_EXTEND3D_HOLE_DROPPED"));
        }

        [Fact]
        public void GrowOutward_SolidSlab_StillGrows()
        {
            // Arrange - guard that the opening-free path is unchanged
            SnappedPanel slab = new SnappedPanel(0, TestGeometry.CreatePlanarFace(
                new Point3D(0, 0, 0), new Point3D(10, 0, 0), new Point3D(10, 10, 0), new Point3D(0, 10, 0)), 1, 0.3, 0.5);

            // Act
            bool grown = slab.GrowOutward(0.5, Tolerance);

            // Assert
            Assert.True(grown);
            Assert.Equal(121.0, slab.GetArea(), 4);
            Assert.Null(slab.Face3D.GetInternalEdge3Ds());
        }

        [Fact]
        public void GrowOutwardTo_SlabWithOpeningShortOfWall_GrowsToWallAndKeepsOpeningInPlace()
        {
            // Arrange - a wall plane 0.3 m outside the x=0 edge; measured grow = 0.3 gap + 0.05 overshoot = 0.35
            SnappedPanel slab = SlabWithOpening();
            List<SnappedPanel> walls = new List<SnappedPanel> { WallAlongX(-0.3) };

            // Act
            bool grown = slab.GrowOutwardTo(walls, maxReach: 0.5, overshoot: 0.05, tolerance: Tolerance);

            // Assert - uniform 0.35 m growth -> 10.7 x 10.7 outline, opening untouched
            Assert.True(grown);
            BoundingBox3D outer = slab.Face3D.GetExternalEdge3D().GetBoundingBox();
            Assert.Equal(-0.35, outer.Min.X, 6);
            Assert.Equal(10.35, outer.Max.X, 6);
            AssertOpeningUnchanged(slab);
            Assert.Equal((10.7 * 10.7) - 4.0, slab.GetArea(), 4);
        }

        [Fact]
        public void GrowOutwardTo_SlabWithOpeningNoWallInReach_ReturnsFalseAndKeepsOpening()
        {
            // Arrange - the only wall is far away: the measured grow is a no-op and must not touch the opening
            SnappedPanel slab = SlabWithOpening();
            List<SnappedPanel> walls = new List<SnappedPanel> { WallAlongX(-20) };

            // Act
            bool grown = slab.GrowOutwardTo(walls, maxReach: 0.5, overshoot: 0.05, tolerance: Tolerance);

            // Assert
            Assert.False(grown);
            AssertOpeningUnchanged(slab);
            Assert.Equal(96.0, slab.GetArea(), 4);
        }

        private const string GapClosed = "SAM_OCCT_EXTEND3D_SLAB_GAP_CLOSED";

        private static Face3D Rectangle(double x1, double y1, double x2, double y2, double z)
        {
            return new Face3D(new Polygon3D(new List<Point3D> { new Point3D(x1, y1, z), new Point3D(x2, y1, z), new Point3D(x2, y2, z), new Point3D(x1, y2, z) }));
        }

        private static Panel Slab(Face3D face3D) => SAM.Analytical.Create.Panel(new Construction("Slab"), PanelType.Floor, face3D);

        private static Panel Air(Face3D face3D) => SAM.Analytical.Create.Panel(null, PanelType.Air, face3D);

        /// <summary>Four slab pieces round a 2 x 2 m gap at x/y 4..6: no piece has a loop, their union does.</summary>
        private static List<Panel> SlabPiecesRoundGap()
        {
            return new List<Panel> { Slab(Rectangle(0, 0, 10, 4, 0)), Slab(Rectangle(0, 6, 10, 10, 0)), Slab(Rectangle(0, 4, 4, 6, 0)), Slab(Rectangle(6, 4, 10, 6, 0)) };
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Extend3D_GapBetweenSlabPiecesWithoutAir_IsClosedWithAWarningNamingThePlace(bool reversed)
        {
            // Arrange
            List<Panel> panels = SlabPiecesRoundGap();
            if (reversed)
            {
                panels.Reverse();
            }

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, out Solve3DReport report);

            // Assert
            Assert.Null(Assert.Single(result).GetFace3D().GetInternalEdge3Ds());
            string line = Assert.Single(diagnostics, x => x.StartsWith(GapClosed));
            Assert.Contains("a 4 m2 gap at (5, 5, 0)", line);
            Assert.Equal(SAM.Core.DiagnosticSeverity.Warning, Assert.Single(report.ExtendPanelDiagnosticRecords, x => x.Text == line).Diagnostic.Severity);
        }

        [Theory]
        [InlineData(false, 0.0)]
        [InlineData(false, 0.025)]
        [InlineData(true, 0.025)]
        [InlineData(true, -0.1)]
        public void CleanThenExtend_AirOverPartOfTheGap_KeepsExactlyTheAirOutlineOnTheSlabPlane(bool inputAlreadyClean, double airOffset)
        {
            // Arrange - the source gap is 2 x 2 m, the stair 1.6 x 2 m: a 0.4 m strip beside it is a gap
            Panel air = Air(Rectangle(4, 4, 5.6, 6, airOffset));
            List<Panel> panels = SlabPiecesRoundGap();
            panels.Insert(1, air);

            // Act
            List<Panel> clean = panels.Clean3D(out _);
            List<Panel> result = clean.Extend3D(out List<string> diagnostics, inputAlreadyClean: inputAlreadyClean);

            // Assert
            Assert.Equal(2, clean.Count);
            Assert.Equal(2, result.Count);
            Panel resultAir = Assert.Single(result, x => x.PanelType == PanelType.Air);
            Assert.Equal(air.Guid, resultAir.Guid);
            Assert.Equal(3.2, resultAir.GetArea(), 6);
            Assert.Equal(0.0, resultAir.GetFace3D().GetBoundingBox().Max.Z, 6);
            Face3D opening = new Face3D(Assert.Single(result.Single(x => x.PanelType != PanelType.Air).GetFace3D().GetInternalEdge3Ds()));
            Assert.Equal(3.2, opening.GetArea(), 6);
            Assert.Equal(5.6, opening.GetBoundingBox().Max.X, 6);
            Assert.Contains(diagnostics, x => x.StartsWith("SAM_OCCT_EXTEND3D_OPENING_KEPT") && x.Contains("Kept a 3.2 m2") && x.Contains("0.8 m2 of gap"));
            Assert.DoesNotContain(diagnostics, x => x.StartsWith(GapClosed));
        }

        [Fact]
        public void Clean3D_SuppliedSlabOpening_StaysOnlyWithAir()
        {
            // Arrange
            Panel slab = Slab(SlabWithOpening().Face3D);

            // Act
            List<Panel> without = new[] { slab }.Clean3D(out List<string> diagnostics);
            List<Panel> with = new[] { Air(Rectangle(4, 4, 6, 6, 0)), slab }.Clean3D(out List<string> diagnostics_Air);

            // Assert
            Assert.Null(Assert.Single(without).GetFace3D().GetInternalEdge3Ds());
            Assert.Contains(diagnostics, x => x.Contains("Closed a 4 m2 gap at (5, 5, 0) of a supplied floor or roof"));
            Assert.Single(with.Single(x => x.PanelType != PanelType.Air).GetFace3D().GetInternalEdge3Ds());
            Assert.DoesNotContain(diagnostics_Air, x => x.Contains("Closed a"));
        }

        [Fact]
        public void Extend3D_AirOnAnotherLevelOrVertical_DeclaresNothingAndIsCarriedUnchanged()
        {
            // Arrange
            Panel above = Air(Rectangle(4, 4, 6, 6, 3));
            Panel vertical = Air(new Face3D(new Polygon3D(new List<Point3D> { new Point3D(5, 4, 0), new Point3D(5, 6, 0), new Point3D(5, 6, 3), new Point3D(5, 4, 3) })));
            List<Panel> panels = SlabPiecesRoundGap();
            panels.Add(above);
            panels.Add(vertical);

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics);

            // Assert
            Assert.Single(diagnostics, x => x.StartsWith(GapClosed));
            Assert.Same(above, result.Single(x => x.Guid == above.Guid));
            Assert.Same(vertical, result.Single(x => x.Guid == vertical.Guid));
        }

        [Fact]
        public void Settle_RotatedFrame_ReportsThePlaceInTheWorldFrame()
        {
            // Arrange
            Face3D face3D = SlabWithOpening().Face3D;
            CapOpenings capOpenings = new CapOpenings(null, 0, Transform3D.GetTranslation(100, 0, 7));

            // Act
            List<SAM.Geometry.Planar.IClosed2D> kept = capOpenings.Settle(face3D.GetPlane(), face3D.InternalEdge2Ds, out List<KeyValuePair<string, OcctDiagnosticSeverity>> lines);

            // Assert
            Assert.Empty(kept);
            Assert.Contains("(105, 5, 7)", Assert.Single(lines).Key);
        }

        [Fact]
        public void Fill_LoopNarrowerThanAMillimetre_IsClosedWithoutAWarning()
        {
            // Arrange
            Face3D face3D = Face3D.Create(new List<IClosedPlanar3D> { Rectangle(0, 0, 10, 10, 0).GetExternalEdge3D(), Rectangle(4, 4, 6, 4.0002, 0).GetExternalEdge3D() });
            SnappedPanel slab = new SnappedPanel(0, face3D, 1, 0.3, 0.5);

            // Act
            Panel3DSnapSolver.Fill(new List<SnappedPanel> { slab }, 0.35, 0.5, Tolerance);

            // Assert
            Assert.Null(slab.Face3D.GetInternalEdge3Ds());
            Assert.Contains("SAM_OCCT_EXTEND3D_COLLAPSED_LOOP", Assert.Single(slab.ExtendDiagnostics));
            Assert.Equal(121.0, slab.GetArea(), 4);
        }

        [Fact]
        public void GrowOutward_OutlineRetracingItself_IsLeftAlone()
        {
            // Arrange - a 1 m spike without width, as in the Face3D-home roof; growing it would overlap the next roof
            SnappedPanel roof = new SnappedPanel(0, new Face3D(new Polygon3D(new List<Point3D>
            {
                new Point3D(0, 0, 0), new Point3D(10, 0, 0), new Point3D(10, 10, 0), new Point3D(5, 10, 0), new Point3D(5, 11, 0), new Point3D(5, 10, 0), new Point3D(0, 10, 0)
            })), 1, 0.3, 0.5);

            // Act and assert
            Assert.False(roof.GrowOutward(0.5, Tolerance));
            Assert.Equal(100.0, roof.GetArea(), 6);
        }

        [Fact]
        public void Fill_OutlineWithASpike_LosesTheSpikeWithAWarningAndIsNotGrown()
        {
            // Arrange
            SnappedPanel roof = new SnappedPanel(0, new Face3D(new Polygon3D(new List<Point3D>
            {
                new Point3D(0, 0, 0), new Point3D(10, 0, 0), new Point3D(10, 10, 0), new Point3D(5, 10, 0), new Point3D(5, 11, 0), new Point3D(5, 10, 0), new Point3D(0, 10, 0)
            })), 1, 0.3, 0.5);
            List<ExtendRecord> records = new List<ExtendRecord>();

            // Act
            Panel3DSnapSolver.Fill(new List<SnappedPanel> { roof }, 0.35, 0.5, Tolerance, records: records);

            // Assert
            Assert.Equal(100.0, roof.GetArea(), 6);
            Assert.Equal(10.0, roof.GetBoundingBox().Max.Y, 6);
            Assert.StartsWith("SAM_OCCT_EXTEND3D_SPIKE_REMOVED", Assert.Single(roof.ExtendDiagnostics));
            Assert.Equal(ExtendSkipReason.DegenerateGeometry, Assert.Single(records).SkipReason);
        }

        [Fact]
        public void GrowOutward_CShapeClosingOnItself_LeavesTheCourtyardOpen()
        {
            // Arrange - 10 x 10 m with an 8 x 8 m courtyard reached through a 0.4 m slot
            SnappedPanel slab = new SnappedPanel(0, new Face3D(new Polygon3D(new List<Point3D>
            {
                new Point3D(0, 0, 0), new Point3D(10, 0, 0), new Point3D(10, 10, 0), new Point3D(0, 10, 0), new Point3D(0, 5.2, 0), new Point3D(1, 5.2, 0),
                new Point3D(1, 9, 0), new Point3D(9, 9, 0), new Point3D(9, 1, 0), new Point3D(1, 1, 0), new Point3D(1, 4.8, 0), new Point3D(0, 4.8, 0)
            })), 1, 0.3, 0.5);

            // Act and assert - 10.6 x 10.6 outline, 7.4 x 7.4 courtyard
            Assert.True(slab.GrowOutward(0.3, Tolerance));
            Assert.Equal((10.6 * 10.6) - (7.4 * 7.4), slab.GetArea(), 4);
        }
    }
}
