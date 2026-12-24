// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core.OCCT;
using NetTopologySuite.Geometries;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// Floor and roof openings through Clean3D and Extend3D: growing a cap moves its outline only; what an Air panel covers stays
    /// open; everything else is closed up to the width limit and kept above it, each with a Warning; without a limit it is all closed;
    /// Air panels are carried through. Pure-managed (no native). The results do not depend on how SAM's Face2D.Offset treats holes.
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
        private const string Undeclared = "SAM_OCCT_EXTEND3D_OPENING_UNDECLARED";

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
            Assert.Contains("a 4 m2 gap, 2 m wide, at (5, 5, 0)", line);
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
            Assert.Contains(diagnostics, x => x.StartsWith("SAM_OCCT_EXTEND3D_OPENING_KEPT") && x.Contains("Kept a 3.2 m2"));
            Assert.Contains("a 0.8 m2 gap, 0.4 m wide, at (5.8, 5, 0) beside an Air panel", Assert.Single(Closures(diagnostics))); // by whichever stage meets it as a loop first
        }

        [Fact]
        public void Clean3D_SuppliedSlabOpening_StaysOnlyWithAir()
        {
            // Arrange
            Panel slab = Slab(SlabWithOpening().Face3D);

            // Act
            List<Panel> without = new[] { slab }.Clean3D(out List<string> diagnostics, out Solve3DReport report);
            List<Panel> with = new[] { Air(Rectangle(4, 4, 6, 6, 0)), slab }.Clean3D(out List<string> diagnostics_Air);

            // Assert
            Assert.Null(Assert.Single(without).GetFace3D().GetInternalEdge3Ds());
            Assert.Contains(diagnostics, x => x.Contains("Closed a 4 m2 gap, 2 m wide, at (5, 5, 0) of a supplied floor or roof"));
            DiagnosticRecord closure = Assert.Single(SolverReportFormat.FormatClosureRecords(report.Diagnostics, "SAM_OCCT_CLEAN3D")); // what the component raises
            Assert.Contains(closure.Text, diagnostics);
            Assert.Equal(SAM.Core.DiagnosticSeverity.Warning, closure.Diagnostic.Severity);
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
            CapOpenings capOpenings = new CapOpenings(null, 0, toWorld: Transform3D.GetTranslation(100, 0, 7));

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

        private static List<double> OpeningAreas(List<Panel> panels)
        {
            return panels.Where(x => x.PanelType != PanelType.Air).SelectMany(x => x.GetFace3D().GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>())
                .Select(x => System.Math.Round(x.GetArea(), 6)).OrderBy(x => x).ToList();
        }

        [Theory]
        [InlineData(0.0, true)]
        [InlineData(1.99, true)]
        [InlineData(2.0, false)]
        [InlineData(1000.0, false)]
        public void Extend3D_GapBetweenSlabPiecesWithLimit_ClosesOnlyUpToTheLimitWithAWarning(double closeGapsUpTo, bool open)
        {
            foreach (bool reversed in new[] { false, true })
            {
                // Arrange
                List<Panel> panels = SlabPiecesRoundGap();
                if (reversed)
                {
                    panels.Reverse();
                }

                // Act
                List<Panel> result = panels.Extend3D(out List<string> diagnostics, out Solve3DReport report, closeGapsUpTo);

                // Assert
                Assert.Equal(open ? new List<double> { 4.0 } : new List<double>(), OpeningAreas(result));
                string line = Assert.Single(diagnostics, x => x.StartsWith(open ? Undeclared : GapClosed));
                Assert.DoesNotContain(diagnostics, x => x.StartsWith(open ? GapClosed : Undeclared));
                Assert.Contains(open ? "a 4 m2 opening, 2 m wide, at (5, 5, 0)" : "a 4 m2 gap, 2 m wide, at (5, 5, 0)", line);
                Assert.Equal(SAM.Core.DiagnosticSeverity.Warning, Assert.Single(report.ExtendPanelDiagnosticRecords, x => x.Text == line).Diagnostic.Severity);
            }
        }

        [Theory]
        [InlineData(0.0, 4.0)]
        [InlineData(0.39, 4.0)]
        [InlineData(0.4, 3.2)]
        public void Extend3D_AirOverPartOfTheGap_AppliesTheLimitToTheUncoveredPart(double closeGapsUpTo, double openArea)
        {
            // Arrange - the gap is 2 x 2 m and the Air panel 1.6 x 2 m: 0.4 m beside it is uncovered
            List<Panel> panels = SlabPiecesRoundGap();
            panels.Add(Air(Rectangle(4, 4, 5.6, 6, 0.025)));

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, out _, closeGapsUpTo);

            // Assert
            Assert.Equal(new List<double> { openArea }, OpeningAreas(result));
            Assert.Equal(3.2, Assert.Single(result, x => x.PanelType == PanelType.Air).GetArea(), 6);
            Assert.Contains("0.4 m wide, at (5.8, 5, 0) beside an Air panel", Assert.Single(diagnostics, x => x.StartsWith(openArea == 4.0 ? Undeclared : GapClosed)));
            Assert.Single(diagnostics, x => x.StartsWith("SAM_OCCT_EXTEND3D_OPENING_KEPT"));
        }

        [Fact]
        public void Extend3D_AirBetweenTwoUncoveredParts_MeasuresEachPartOnItsOwn()
        {
            // Arrange - 0.2 m uncovered on one side of the Air panel, 0.6 m on the other
            List<Panel> panels = SlabPiecesRoundGap();
            panels.Add(Air(Rectangle(4.2, 4, 5.4, 6, 0)));

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, out _, 0.3);

            // Assert - open from x 4.2 to 6
            Assert.Equal(new List<double> { 3.6 }, OpeningAreas(result));
            Assert.Contains("a 0.4 m2 gap, 0.2 m wide", Assert.Single(diagnostics, x => x.StartsWith(GapClosed)));
            Assert.Contains("a 1.2 m2 opening, 0.6 m wide", Assert.Single(diagnostics, x => x.StartsWith(Undeclared)));
        }

        [Fact]
        public void Extend3D_NarrowPartSurroundedByAir_StaysOpenAndIsReportedAsOpen()
        {
            // Arrange - four Air panels round an uncovered 0.2 x 0.2 m: closing it would leave a floating piece of slab
            List<Panel> panels = SlabPiecesRoundGap();
            panels.Add(Air(Rectangle(4, 4, 6, 4.9, 0)));
            panels.Add(Air(Rectangle(4, 5.1, 6, 6, 0)));
            panels.Add(Air(Rectangle(4, 4.9, 4.9, 5.1, 0)));
            panels.Add(Air(Rectangle(5.1, 4.9, 6, 5.1, 0)));

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, out _, 0.3);

            // Assert
            Assert.Equal(new List<double> { 4.0 }, OpeningAreas(result));
            Assert.DoesNotContain(diagnostics, x => x.StartsWith(GapClosed));
            Assert.Contains("a 0.04 m2 opening, 0.2 m wide, at (5, 5, 0)", Assert.Single(diagnostics, x => x.StartsWith(Undeclared)));
        }

        /// <summary>A 20 x 20 m slab with a 6 x 6 m atrium, a 1 x 1.5 m shaft, a 0.3 x 0.3 m riser and a 0.1 x 3 m strip.</summary>
        private static Face3D SlabWithFourOpenings()
        {
            return Face3D.Create(new[]
            {
                Rectangle(0, 0, 20, 20, 0), Rectangle(2, 2, 8, 8, 0), Rectangle(12, 2, 13, 3.5, 0), Rectangle(12, 12, 12.3, 12.3, 0), Rectangle(2, 15, 5, 15.1, 0)
            }.Select(x => x.GetExternalEdge3D()).ToList());
        }

        [Theory]
        [InlineData(0.0, new[] { 0.09, 0.3, 1.5, 36.0 })]
        [InlineData(0.1, new[] { 0.09, 1.5, 36.0 })]
        [InlineData(0.4, new[] { 1.5, 36.0 })]
        [InlineData(1000.0, new double[0])]
        public void CleanThenExtend_AtriumShaftRiserAndStripWithoutAir_KeepsEveryOneWiderThanTheLimit(double closeGapsUpTo, double[] openAreas)
        {
            foreach (bool reversed in new[] { false, true })
            {
                // Arrange - a second slab beside it, so that the two merge
                List<Panel> panels = new List<Panel> { Slab(SlabWithFourOpenings()), Slab(Rectangle(20, 0, 25, 20, 0)) };
                if (reversed)
                {
                    panels.Reverse();
                }

                // Act
                List<Panel> clean = panels.Clean3D(out List<string> diagnostics, out _, closeGapsUpTo);
                List<Panel> result = clean.Extend3D(out List<string> diagnostics_Extend, out _, closeGapsUpTo, inputAlreadyClean: true);

                // Assert
                Assert.Equal(openAreas, OpeningAreas(clean));
                Assert.Equal(openAreas, OpeningAreas(result));
                Assert.Equal(4 - openAreas.Length, diagnostics.Count(x => x.Contains("Closed a ")));
                Assert.Equal(openAreas.Length, diagnostics_Extend.Count(x => x.StartsWith(Undeclared)));
                Assert.Equal(26.0 * 21.0, result[0].GetFace3D().GetExternalEdge3D().GetArea(), 4);
            }
        }

        [Fact]
        public void CleanAndExtend_CallsWithoutALimit_CloseEveryUndeclaredOpeningAsBefore()
        {
            // Arrange
            List<Panel> panels = new List<Panel> { Slab(SlabWithFourOpenings()) };

            // Act
            List<Panel> clean = panels.Clean3D(out _);
            List<Panel> extended = SlabPiecesRoundGap().Extend3D(out List<string> diagnostics);
            List<Panel> extended_NoLimit = SlabPiecesRoundGap().Extend3D(out List<string> diagnostics_NoLimit, out _, double.PositiveInfinity);

            // Assert
            Assert.Empty(OpeningAreas(clean));
            Assert.Empty(OpeningAreas(extended));
            Assert.Equal(extended.Select(x => x.GetArea()), extended_NoLimit.Select(x => x.GetArea()));
            Assert.Equal(diagnostics.Count, diagnostics_NoLimit.Count);
        }

        [Theory]
        [InlineData(-0.1)]
        [InlineData(double.NaN)]
        public void CleanAndExtend_InvalidLimit_Throws(double closeGapsUpTo)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => SlabPiecesRoundGap().Clean3D(out _, out _, closeGapsUpTo));
            Assert.Throws<ArgumentOutOfRangeException>(() => SlabPiecesRoundGap().Extend3D(out _, out _, closeGapsUpTo));
        }

        [Fact]
        public void Width_IrregularOpenings_IsTheDiameterOfTheLargestCircleInside()
        {
            // Arrange
            Polygon Shape(params double[] xy) => new GeometryFactory().CreatePolygon(Enumerable.Range(0, (xy.Length / 2) + 1).Select(i => new Coordinate(xy[(2 * i) % xy.Length], xy[((2 * i) + 1) % xy.Length])).ToArray());
            double width = 0.17;

            // Act and assert - the short side, whatever the length
            Assert.Equal(1.5, CapOpenings.Width(Shape(0, 0, 9, 0, 9, 1.5, 0, 1.5)), 5);

            // a round shaft: its diameter
            Assert.Equal(0.6, CapOpenings.Width(new Point(3, 4).Buffer(0.3, 64)), 3);

            // a right triangle with sides 3, 4 and 5: the inscribed circle has radius 1
            Assert.Equal(2.0, CapOpenings.Width(Shape(0, 0, 4, 0, 0, 3)), 5);

            // a 0.17 m strip with a 1 x 1 m bulge: the bulge
            Assert.Equal(1.0, CapOpenings.Width(Shape(0, 0, 9, 0, 9, width, 5, width, 5, 1, 4, 1, 4, width, 0, width)), 2);

            // an L-shaped 0.17 m strip: the circle in the bend, 2 * sqrt(2) / (1 + sqrt(2)) = 1.172 times the leg
            Assert.Equal(width * 2 * System.Math.Sqrt(2) / (1 + System.Math.Sqrt(2)), CapOpenings.Width(Shape(0, 0, 5, 0, 5, width, width, width, width, 5, 0, 5)), 4);
        }

        [Fact]
        public void OpenPanels3D_SlabWithAStair_LeavesTheOpeningsToExtend3D()
        {
            // Arrange - this check runs without the Air panel and the limit, so its own lines would call the stair closed
            List<Panel> panels = SlabPiecesRoundGap();
            panels.Add(Air(Rectangle(4, 4, 6, 6, 0)));

            // Act
            panels.OpenPanels3D(out _, out List<string> diagnostics);

            // Assert
            Assert.NotEmpty(diagnostics);
            Assert.DoesNotContain(diagnostics, x => x.StartsWith(GapClosed));
        }

        [Fact]
        public void AddClosures_LinesOfBothStages_AddsEachClosedGapOnce()
        {
            // Arrange
            new[] { Slab(SlabWithOpening().Face3D) }.Clean3D(out List<string> clean);
            SlabPiecesRoundGap().Extend3D(out List<string> extended);
            List<string> warnings = new List<string> { "other" };

            // Act
            RoomSolvers.AddClosures(warnings, clean);
            RoomSolvers.AddClosures(warnings, extended);
            RoomSolvers.AddClosures(warnings, extended);

            // Assert
            Assert.Equal(3, warnings.Count);
            Assert.All(warnings.Skip(1), x => Assert.Contains("Closed a 4 m2 gap, 2 m wide, at (5, 5, 0)", x));
        }

        /// <summary>One stage of the analytical API on the panels in either order. "extend" cleans as well, as in a one-step Extend3D.</summary>
        private static List<Panel> Run(string stage, bool reversed, double closeGapsUpTo, out List<string> diagnostics, params Panel[] panels)
        {
            IEnumerable<Panel> ordered = reversed ? Enumerable.Reverse(panels) : panels;
            return stage == "clean" ? ordered.Clean3D(out diagnostics, out _, closeGapsUpTo) : ordered.Extend3D(out diagnostics, out _, closeGapsUpTo);
        }

        private static List<string> Closures(IEnumerable<string> diagnostics) => diagnostics.Where(CapOpenings.IsClosure).ToList();

        private static Panel Tilted(Panel panel, double degrees)
        {
            Transform3D transform3D = Transform3D.GetRotation(new Point3D(0, 0, 0), new Vector3D(1, 0, 0), degrees * System.Math.PI / 180);
            return SAM.Analytical.Create.Panel(panel.Guid, panel, panel.GetFace3D().GetTransformed(transform3D) as Face3D);
        }

        private static Face3D UprightRectangle(double x1, double x2, double y, double z1, double z2)
        {
            return new Face3D(new Polygon3D(new List<Point3D> { new Point3D(x1, y, z1), new Point3D(x2, y, z1), new Point3D(x2, y, z2), new Point3D(x1, y, z2) }));
        }

        [Theory]
        [InlineData("clean", false, 0)]
        [InlineData("clean", true, 0)]
        [InlineData("extend", false, 0)]
        [InlineData("extend", true, 0)]
        [InlineData("clean", false, 30)]
        [InlineData("clean", true, 30)]
        [InlineData("extend", false, 30)]
        [InlineData("extend", true, 30)]
        public void CleanAndExtend_VerticalAirBesideAParallelWall_IsCarriedUnchanged(string stage, bool reversed, double tilt)
        {
            // Arrange - an Air panel 0.1 m in front of a wall; the floor gives the level its up axis when the model is tilted
            Panel wall = Tilted(SAM.Analytical.Create.Panel(new Construction("Wall"), PanelType.Wall, UprightRectangle(0, 4, 0, 0, 3)), tilt);
            Panel floor = Tilted(Slab(Rectangle(0, 0, 4, 8, 0)), tilt);
            Panel air = Tilted(Air(UprightRectangle(0, 4, 0.1, 0, 3)), tilt);

            // Act
            List<Panel> withFloor = Run(stage, reversed, 0, out List<string> diagnostics, wall, floor, air);

            // Assert
            Assert.Same(air, Assert.Single(withFloor, x => x.PanelType == PanelType.Air));
            Assert.Contains(diagnostics, x => x.Contains("Carried 1 Air panel(s) through; 0 moved"));
            if (tilt == 0)
            {
                Assert.Same(air, Assert.Single(Run(stage, reversed, 0, out _, wall, air), x => x.PanelType == PanelType.Air));
            }
        }

        [Theory]
        [InlineData("clean", 0)]
        [InlineData("extend", 0)]
        [InlineData("clean", 30)]
        [InlineData("extend", 30)]
        public void CleanAndExtend_HorizontalAirJustAboveTheSlab_IsMovedOntoIt(string stage, double tilt)
        {
            // Arrange - 25 mm above, as in Softhouse
            Panel slab = Tilted(Slab(SlabWithOpening().Face3D), tilt);
            Panel air = Tilted(Air(Rectangle(4, 4, 6, 6, 0.025)), tilt);

            // Act
            List<Panel> result = Run(stage, false, 0, out List<string> diagnostics, slab, air);

            // Assert
            Plane plane = slab.GetFace3D().GetPlane();
            Panel moved = Assert.Single(result, x => x.PanelType == PanelType.Air);
            Assert.Equal(air.Guid, moved.Guid);
            Assert.All(((ISegmentable3D)moved.GetFace3D().GetExternalEdge3D()).GetPoints(), x => Assert.Equal(0.0, plane.Project(x).Distance(x), 6));
            Assert.Contains(diagnostics, x => x.Contains("; 1 moved"));
        }

        /// <summary>Up to 20 degrees a tilted model is cleaned and extended in its own upright frame (#93): the Air panels go with it, and
        /// the reported place comes back.</summary>
        [Theory]
        [InlineData("clean", false)]
        [InlineData("clean", true)]
        [InlineData("extend", false)]
        [InlineData("extend", true)]
        public void CleanAndExtend_ModelCleanedInItsUprightFrame_KeepsTheAirOpeningAndReportsTheWorldPlace(string stage, bool reversed)
        {
            // Arrange - the Air panel leaves a 0.4 m strip of the 2 x 2 m opening; the wall has a window
            const double tilt = 10;
            Face3D wall = Face3D.Create(new List<IClosedPlanar3D> { UprightRectangle(0, 10, 0, 0, 3).GetExternalEdge3D(), UprightRectangle(1, 2, 0, 1, 2).GetExternalEdge3D() });
            Panel[] panels =
            {
                Tilted(Slab(SlabWithOpening().Face3D), tilt),
                Tilted(SAM.Analytical.Create.Panel(new Construction("Wall"), PanelType.Wall, wall), tilt),
                Tilted(Air(Rectangle(4, 4, 5.6, 6, 0.025)), tilt)
            };
            Point3D strip = Tilted(Slab(Rectangle(5.6, 4, 6, 6, 0)), tilt).GetFace3D().GetBoundingBox().GetCentroid();
            string place = string.Format(System.Globalization.CultureInfo.InvariantCulture, "at ({0:0.##}, {1:0.##}, {2:0.##})", strip.X, strip.Y, strip.Z);

            // Act
            List<Panel> result = Run(stage, reversed, 0.5, out List<string> diagnostics, panels);

            // Assert
            Assert.NotNull(LevelFrame.ModelUp(panels.Take(2).Select(x => x.GetFace3D()))); // the frame under test is used
            Assert.Equal(3.2, Assert.Single(OpeningAreas(result)), 6);
            Assert.Contains("a 0.8 m2 gap, 0.4 m wide, " + place + " beside an Air panel", Assert.Single(Closures(diagnostics)));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(double.PositiveInfinity)]
        public void Clean3D_WindowInATiltedModel_IsNotAFloorOpening(double closeGapsUpTo)
        {
            // Arrange - at 30 degrees this wall leans more than the 20 degrees that still count as vertical against world Z
            Face3D wall = Face3D.Create(new List<IClosedPlanar3D> { UprightRectangle(0, 4, 0, 0, 3).GetExternalEdge3D(), UprightRectangle(1, 2, 0, 1, 2).GetExternalEdge3D() });
            Panel panel = Tilted(SAM.Analytical.Create.Panel(new Construction("Wall"), PanelType.Wall, wall), 30);
            Panel floor = Tilted(Slab(SlabWithOpening().Face3D), 30);

            // Act
            List<Panel> result = Run("clean", false, closeGapsUpTo, out List<string> diagnostics, panel, floor);

            // Assert - the window goes, as in an upright model; the floor opening follows the limit
            Assert.Equal(closeGapsUpTo == 0 ? new List<double> { 4.0 } : new List<double>(), OpeningAreas(result));
            Assert.Equal(closeGapsUpTo == 0 ? 0 : 1, Closures(diagnostics).Count);
        }

        [Theory]
        [InlineData("clean", 0.0)]
        [InlineData("clean", 1.99)]
        [InlineData("clean", 2.0)]
        [InlineData("clean", double.PositiveInfinity)]
        [InlineData("extend", 0.0)]
        [InlineData("extend", 1.99)]
        [InlineData("extend", 2.0)]
        [InlineData("extend", double.PositiveInfinity)]
        public void CleanAndExtend_AirWithAHoleRoundTheOpening_CoversNothing(string stage, double closeGapsUpTo)
        {
            foreach (bool reversed in new[] { false, true })
            {
                // Arrange - the hole in the Air panel is larger than the slab opening, so none of the opening is covered
                Panel slab = Slab(SlabWithOpening().Face3D);
                Panel ring = Air(Face3D.Create(new List<IClosedPlanar3D> { Rectangle(3, 3, 7, 7, 0).GetExternalEdge3D(), Rectangle(3.5, 3.5, 6.5, 6.5, 0).GetExternalEdge3D() }));

                // Act
                List<Panel> with = Run(stage, reversed, closeGapsUpTo, out List<string> diagnostics, slab, ring);
                List<Panel> without = Run(stage, reversed, closeGapsUpTo, out List<string> diagnostics_Without, slab);

                // Assert - the same decision and messages as without the Air panel, which is carried through with its hole
                Assert.Equal(closeGapsUpTo < 2 ? new List<double> { 4.0 } : new List<double>(), OpeningAreas(with));
                Assert.Equal(OpeningAreas(without), OpeningAreas(with));
                Assert.Equal(Closures(diagnostics_Without), Closures(diagnostics));
                Assert.Equal(closeGapsUpTo < 2 ? 0 : 1, Closures(diagnostics).Count);
                Assert.Equal(diagnostics_Without.Where(x => x.StartsWith(Undeclared)), diagnostics.Where(x => x.StartsWith(Undeclared)));
                Assert.DoesNotContain(diagnostics, x => x.StartsWith("SAM_OCCT_EXTEND3D_OPENING_KEPT"));
                Assert.Equal(7.0, Assert.Single(with, x => x.PanelType == PanelType.Air).GetArea(), 6);
            }
        }

        [Theory]
        [InlineData("clean")]
        [InlineData("extend")]
        public void CleanAndExtend_AirWithAHoleOverPartOfTheOpening_CountsOnlyItsRealArea(string stage)
        {
            // Arrange - the hole in the Air panel leaves x 5..6 of the opening uncovered
            Panel slab = Slab(SlabWithOpening().Face3D);
            Panel air = Air(Face3D.Create(new List<IClosedPlanar3D> { Rectangle(3, 3, 7, 7, 0).GetExternalEdge3D(), Rectangle(5, 3.5, 6.5, 6.5, 0).GetExternalEdge3D() }));

            // Act
            List<double> below = OpeningAreas(Run(stage, false, 0.99, out _, slab, air));
            List<double> at = OpeningAreas(Run(stage, false, 1.0, out List<string> diagnostics, slab, air));

            // Assert
            Assert.Equal(new List<double> { 4.0 }, below);
            Assert.Equal(new List<double> { 2.0 }, at);
            Assert.Contains("a 2 m2 gap, 1 m wide, at (5.5, 5, 0) beside an Air panel", Assert.Single(Closures(diagnostics)));
        }

        [Theory]
        [InlineData(0.0, 4.0)]
        [InlineData(0.39, 4.0)]
        [InlineData(0.4, 3.2)]
        [InlineData(double.PositiveInfinity, 3.2)]
        public void CleanAndExtend_AirOverPartOfASuppliedOpening_EachStageSettlesTheUncoveredPart(double closeGapsUpTo, double openArea)
        {
            foreach (bool reversed in new[] { false, true })
            {
                // Arrange - 0.4 m beside the Air panel is uncovered
                Panel[] panels = { Slab(SlabWithOpening().Face3D), Air(Rectangle(4, 4, 5.6, 6, 0)) };
                int closed = openArea == 4.0 ? 0 : 1;

                // Act
                List<Panel> clean = Run("clean", reversed, closeGapsUpTo, out List<string> diagnostics_Clean, panels);
                List<Panel> extend = Run("extend", reversed, closeGapsUpTo, out List<string> diagnostics_Extend, panels);

                // Assert - each stage on its own closes the same part and says so once
                foreach ((List<Panel> result, List<string> diagnostics) in new[] { (clean, diagnostics_Clean), (extend, diagnostics_Extend) })
                {
                    Assert.Equal(new List<double> { openArea }, OpeningAreas(result));
                    Assert.Equal(closed, Closures(diagnostics).Count);
                    Assert.All(Closures(diagnostics), x => Assert.Contains("a 0.8 m2 gap, 0.4 m wide, at (5.8, 5, 0) beside an Air panel", x));
                }

                Assert.Equal(1 - closed, diagnostics_Extend.Count(x => x.StartsWith(Undeclared)));

                // In sequence the second stage finds nothing left to close
                foreach (bool inputAlreadyClean in new[] { false, true })
                {
                    List<Panel> both = clean.Extend3D(out List<string> diagnostics, out _, closeGapsUpTo, inputAlreadyClean: inputAlreadyClean);
                    Assert.Equal(new List<double> { openArea }, OpeningAreas(both));
                    Assert.Empty(Closures(diagnostics));
                    Assert.Equal(1 - closed, diagnostics.Count(x => x.StartsWith(Undeclared)));
                    Assert.Single(diagnostics, x => x.StartsWith("SAM_OCCT_EXTEND3D_OPENING_KEPT"));
                }
            }
        }

        [Theory]
        [InlineData("clean", 0.0, 4.0)]
        [InlineData("clean", 0.0004, 4.0)]
        [InlineData("clean", 0.0005, 3.999)]
        [InlineData("clean", double.PositiveInfinity, 3.999)]
        [InlineData("extend", 0.0, 4.0)]
        [InlineData("extend", 0.0004, 4.0)]
        [InlineData("extend", 0.0005, 3.999)]
        [InlineData("extend", double.PositiveInfinity, 3.999)]
        public void CleanAndExtend_AirLeavingLessThanAMillimetre_FollowsTheLimitAndIsReported(string stage, double closeGapsUpTo, double openArea)
        {
            foreach (bool reversed in new[] { false, true })
            {
                // Arrange - half a millimetre is uncovered: a remainder of a valid opening, not a collapsed one
                Panel[] panels = { Slab(SlabWithOpening().Face3D), Air(Rectangle(4, 4, 5.9995, 6, 0)) };

                // Act
                List<Panel> result = Run(stage, reversed, closeGapsUpTo, out List<string> diagnostics, panels);

                // Assert
                Assert.Equal(new List<double> { openArea }, OpeningAreas(result));
                Assert.Equal(openArea == 4.0 ? 0 : 1, Closures(diagnostics).Count);
                Assert.Equal(openArea == 4.0 && stage == "extend" ? 1 : 0, diagnostics.Count(x => x.StartsWith(Undeclared)));
                Assert.All(diagnostics.Where(x => CapOpenings.IsClosure(x) || x.StartsWith(Undeclared)), x => Assert.Contains("a 0.001 m2 ", x));
                Assert.All(diagnostics.Where(x => CapOpenings.IsClosure(x) || x.StartsWith(Undeclared)), x => Assert.Contains(", 0.0005 m wide, ", x));
                Assert.DoesNotContain(diagnostics, x => x.Contains("COLLAPSED_LOOP"));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(double.PositiveInfinity)]
        public void Extend3D_AirCoveringTheOpeningWithinTheDistanceTolerance_KeepsItAsSuppliedWithoutAWarning(double closeGapsUpTo)
        {
            // Act
            List<Panel> result = Run("extend", false, closeGapsUpTo, out List<string> diagnostics, Slab(SlabWithOpening().Face3D), Air(Rectangle(4, 4, 6 - 5e-7, 6, 0)));

            // Assert
            Assert.Equal(new List<double> { 4.0 }, OpeningAreas(result));
            Assert.DoesNotContain(diagnostics, x => CapOpenings.IsClosure(x) || x.StartsWith(Undeclared));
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

        /// <summary>The same 2 x 2 m opening at x/y 4..6 as <see cref="SlabPiecesRoundGap"/>, drawn in one supplied slab.</summary>
        private static Panel SlabWithSuppliedOpening()
        {
            return Slab(Face3D.Create(new[] { Rectangle(0, 0, 10, 10, 0), Rectangle(4, 4, 6, 6, 0) }.Select(x => x.GetExternalEdge3D()).ToList()));
        }

        /// <summary>Without growth only the internal clean closes openings: those drawn in a supplied slab, and only when it runs.</summary>
        [Theory]
        [InlineData("supplied", false, 0.0, true)]
        [InlineData("supplied", false, 2.0, false)]
        [InlineData("supplied", false, double.PositiveInfinity, false)]
        [InlineData("supplied", true, 0.0, true)]
        [InlineData("supplied", true, 2.0, true)]
        [InlineData("supplied", true, double.PositiveInfinity, true)]
        [InlineData("pieces", false, 0.0, true)]
        [InlineData("pieces", false, 2.0, true)]
        [InlineData("pieces", false, double.PositiveInfinity, true)]
        [InlineData("pieces", true, 0.0, true)]
        [InlineData("pieces", true, 2.0, true)]
        [InlineData("pieces", true, double.PositiveInfinity, true)]
        public void Extend3D_WithoutGrowth_WarnsOnceAboutTheOpeningThatIsClosedOrStaysOpen(string source, bool inputAlreadyClean, double closeGapsUpTo, bool open)
        {
            foreach (double fillMargin in new[] { 0.0, Tolerance })
            {
                foreach (bool reversed in new[] { false, true })
                {
                    // Arrange - a second slab on another level, so that the order can differ
                    List<Panel> panels = source == "pieces" ? SlabPiecesRoundGap() : new List<Panel> { SlabWithSuppliedOpening() };
                    panels.Add(Slab(Rectangle(0, 0, 10, 10, 3)));
                    if (reversed)
                    {
                        panels.Reverse();
                    }

                    if (inputAlreadyClean)
                    {
                        panels = panels.Clean3D(out _, out _, 0);
                    }

                    // Act
                    List<Panel> result = panels.Extend3D(out List<string> diagnostics, out Solve3DReport report, closeGapsUpTo, fillMargin: fillMargin, inputAlreadyClean: inputAlreadyClean);

                    // Assert
                    Assert.Equal(open ? new List<double> { 4.0 } : new List<double>(), OpeningAreas(result));
                    Assert.All(result, x => Assert.Equal(100.0, x.GetFace3D().GetExternalEdge3D().GetArea(), 6));
                    Assert.Equal(open ? 0 : 1, Closures(diagnostics).Count);
                    List<string> undeclared = diagnostics.FindAll(x => x.StartsWith(Undeclared));
                    Assert.Equal(open ? 1 : 0, undeclared.Count);
                    Assert.All(undeclared, x =>
                    {
                        Assert.Contains("a 4 m2 opening, 2 m wide, at (5, 5, 0)", x);
                        Assert.Contains("fillMargin_", x);
                        Assert.Equal(SAM.Core.DiagnosticSeverity.Warning, Assert.Single(report.ExtendPanelDiagnosticRecords, y => y.Text == x).Diagnostic.Severity);
                    });
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Extend3D_WithoutGrowthOverloadsWithoutALimit_KeepTheirGeometryAndWarn(bool inputAlreadyClean)
        {
            // Arrange - the overload that existed before the limit
            List<Panel> panels = SlabPiecesRoundGap().Clean3D(out _, out _, 0);

            // Act - with the internal clean the opening of the merged slab is a supplied one, which the limit closes
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, fillMargin: 0, inputAlreadyClean: inputAlreadyClean);

            // Assert
            Assert.Equal(inputAlreadyClean ? new List<double> { 4.0 } : new List<double>(), OpeningAreas(result));
            Assert.Equal(inputAlreadyClean ? 1 : 0, diagnostics.Count(x => x.StartsWith(Undeclared)));
            Assert.Equal(inputAlreadyClean ? 0 : 1, Closures(diagnostics).Count);
        }

        [Fact]
        public void Extend3D_WithoutGrowthSeveralOpenings_WarnsAboutEachWithItsSizeAndPlace()
        {
            // Arrange
            List<Panel> panels = new List<Panel> { Slab(SlabWithFourOpenings()) }.Clean3D(out _, out _, 0);

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, out _, 0.4, fillMargin: 0, inputAlreadyClean: true);

            // Assert
            Assert.Equal(new[] { 0.09, 0.3, 1.5, 36.0 }, OpeningAreas(result));
            List<string> undeclared = diagnostics.FindAll(x => x.StartsWith(Undeclared));
            Assert.Equal(4, undeclared.Count);
            foreach (string text in new[] { "a 36 m2 opening, 6 m wide, at (5, 5, 0)", "a 1.5 m2 opening, 1 m wide, at (12.5, 2.75, 0)", "a 0.09 m2 opening, 0.3 m wide, at (12.15, 12.15, 0)", "a 0.3 m2 opening, 0.1 m wide, at (3.5, 15.05, 0)" })
            {
                Assert.Single(undeclared, x => x.Contains(text));
            }
        }

        [Theory]
        [InlineData(6.0, false, 0.0, 0, 0)]
        [InlineData(6.0, true, 0.0, 0, 0)]
        [InlineData(6.0, true, double.PositiveInfinity, 0, 0)]
        [InlineData(5.6, false, 0.0, 1, 0)]
        [InlineData(5.6, false, 0.4, 0, 1)]
        [InlineData(5.6, true, 0.0, 1, 0)]
        [InlineData(5.6, true, 0.4, 1, 0)]
        public void Extend3D_WithoutGrowthAirOverTheOpening_WarnsOnlyAboutWhatItLeavesUncovered(double airEnd, bool inputAlreadyClean, double closeGapsUpTo, int undeclared, int closures)
        {
            // Arrange
            List<Panel> panels = new List<Panel> { SlabWithSuppliedOpening(), Air(Rectangle(4, 4, airEnd, 6, 0)) };

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, out _, closeGapsUpTo, fillMargin: 0, inputAlreadyClean: inputAlreadyClean);

            // Assert
            Assert.Equal(new List<double> { closures == 0 ? 4.0 : 3.2 }, OpeningAreas(result));
            Assert.Equal(undeclared, diagnostics.Count(x => x.StartsWith(Undeclared)));
            Assert.All(diagnostics.Where(x => x.StartsWith(Undeclared)), x => Assert.Contains("a 0.8 m2 opening, 0.4 m wide, at (5.8, 5, 0) beside an Air panel", x));
            Assert.Equal(closures, Closures(diagnostics).Count);
            Assert.Single(diagnostics, x => x.StartsWith("SAM_OCCT_EXTEND3D_OPENING_KEPT"));
        }

        [Fact]
        public void Extend3D_WithoutGrowthTiltedModel_ReportsThePlaceInTheWorldFrame()
        {
            // Arrange - the centre of the opening, taken from the tilted panel itself
            List<Panel> panels = new List<Panel> { Tilted(SlabWithSuppliedOpening(), 30) };
            Point3D centre = panels[0].GetFace3D().GetInternalEdge3Ds()[0].GetBoundingBox().GetCentroid();
            string place = string.Format(System.Globalization.CultureInfo.InvariantCulture, "at ({0:0.##}, {1:0.##}, {2:0.##})", centre.X, centre.Y, centre.Z);

            // Act
            List<Panel> result = panels.Extend3D(out List<string> diagnostics, out _, 0, fillMargin: 0);

            // Assert
            Assert.Equal(new List<double> { 4.0 }, OpeningAreas(result));
            Assert.Equal(2.5, System.Math.Abs(centre.Z), 6);
            Assert.Contains("a 4 m2 opening, 2 m wide, " + place, Assert.Single(diagnostics, x => x.StartsWith(Undeclared)));
        }

        [Fact]
        public void Fill_WithoutGrowthLoopNarrowerThanAMillimetre_IsReportedAsOpenBecauseItStaysOpen()
        {
            // Arrange
            SnappedPanel slab = new SnappedPanel(0, Face3D.Create(new[] { Rectangle(0, 0, 10, 10, 0), Rectangle(4, 4, 6, 4.0005, 0) }.Select(x => x.GetExternalEdge3D()).ToList()), 1, 0.3, 0.5);

            // Act
            Panel3DSnapSolver.Fill(new List<SnappedPanel> { slab }, 0.35, 0, Tolerance);

            // Assert
            Assert.Single(slab.Face3D.GetInternalEdge3Ds());
            Assert.StartsWith(Undeclared, Assert.Single(slab.ExtendDiagnostics));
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
