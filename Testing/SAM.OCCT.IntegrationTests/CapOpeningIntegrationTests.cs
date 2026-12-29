// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// A stair between two storeys through Clean3D, Extend3D and the native cell build. The intermediate slab is four pieces round
    /// a 2 x 3 m gap: with an Air panel over it the stair stays open at the Air panel's size and still separates the two rooms;
    /// without one the gap is closed with a Warning. Neither may join the storeys.
    /// </summary>
    public class CapOpeningIntegrationTests
    {
        private static readonly Construction Construction = new Construction("Test");

        private static Panel Panel(PanelType panelType, params Point3D[] point3Ds)
        {
            return SAM.Analytical.Create.Panel(panelType == PanelType.Air ? null : Construction, panelType, new Face3D(new Polygon3D(point3Ds)));
        }

        private static Panel Horizontal(PanelType panelType, double x1, double y1, double x2, double y2, double z)
        {
            return Panel(panelType, new Point3D(x1, y1, z), new Point3D(x2, y1, z), new Point3D(x2, y2, z), new Point3D(x1, y2, z));
        }

        private static Panel Wall(double x1, double y1, double x2, double y2, double z)
        {
            return Panel(PanelType.WallExternal, new Point3D(x1, y1, z), new Point3D(x2, y2, z), new Point3D(x2, y2, z + 3), new Point3D(x1, y1, z + 3));
        }

        /// <summary>A 10 x 8 m, two-storey box; the slab at z 3 leaves x 4..6, y 3..6 open.</summary>
        private static List<Panel> TwoStoreysWithStair()
        {
            List<Panel> result = new List<Panel>
            {
                Horizontal(PanelType.Floor, 0, 0, 10, 8, 0),
                Horizontal(PanelType.Floor, 0, 0, 10, 3, 3),
                Horizontal(PanelType.Floor, 0, 6, 10, 8, 3),
                Horizontal(PanelType.Floor, 0, 3, 4, 6, 3),
                Horizontal(PanelType.Floor, 6, 3, 10, 6, 3),
                Horizontal(PanelType.Roof, 0, 0, 10, 8, 6)
            };

            foreach (double z in new[] { 0.0, 3.0 })
            {
                result.Add(Wall(0, 0, 10, 0, z));
                result.Add(Wall(10, 0, 10, 8, z));
                result.Add(Wall(10, 8, 0, 8, z));
                result.Add(Wall(0, 8, 0, 0, z));
            }

            return result;
        }

        [SkippableTheory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void CleanExtendAndBuild_StairBetweenStoreys_KeepsTwoRooms(bool air, bool reversed)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - the Air panel is 25 mm off the slab and 0.2 m narrower than the gap
            List<Panel> panels = TwoStoreysWithStair();
            if (air)
            {
                panels.Add(Horizontal(PanelType.Air, 4, 3, 5.8, 6, 3.025));
            }

            if (reversed)
            {
                panels.Reverse();
            }

            // Act
            List<Panel> extended = panels.Clean3D(out _).Extend3D(out List<string> diagnostics, inputAlreadyClean: true);
            OcctBuildOptions options = new OcctBuildOptions { Tolerance = Tolerance.Distance, FuzzyTolerance = Tolerance.MacroDistance, AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };
            AdjacencyCluster adjacencyCluster = SAM.Analytical.OCCT.Create.AdjacencyCluster(new List<Space>(), extended, out OcctCellComplexResult result, new Log(), options);

            // Assert
            using (result)
            {
                Assert.Equal(new[] { 240.0, 240.0 }, result.Cells.Select(x => System.Math.Round(x.Volume, 3)));
                List<Panel> airPanels = adjacencyCluster.GetPanels().Where(x => x.PanelType == PanelType.Air).ToList();
                Assert.Equal(air ? 5.4 : 0.0, airPanels.Sum(x => x.GetArea()), 3);
                Assert.All(airPanels, x => Assert.Equal(2, adjacencyCluster.GetSpaces(x).Count));
                Assert.Contains(air ? "a 0.6 m2 gap, 0.2 m wide" : "a 6 m2 gap, 2 m wide", Assert.Single(diagnostics, x => x.StartsWith("SAM_OCCT_EXTEND3D_SLAB_GAP_CLOSED")));
            }
        }

        [SkippableTheory]
        [InlineData(false, 0.0, 1)]
        [InlineData(false, 1.9, 1)]
        [InlineData(false, 2.0, 2)]
        [InlineData(true, 0.0, 1)]
        [InlineData(true, 0.2, 2)]
        public void CleanExtendAndBuild_OpeningWithAWidthLimit_JoinsTheStoreysOnlyWhereItStaysOpen(bool air, double closeGapsUpTo, int rooms)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            foreach (bool reversed in new[] { false, true })
            {
                // Arrange - the Air panel leaves 0.2 m of the 2 x 3 m opening uncovered
                List<Panel> panels = TwoStoreysWithStair();
                if (air)
                {
                    panels.Add(Horizontal(PanelType.Air, 4, 3, 5.8, 6, 3.025));
                }

                if (reversed)
                {
                    panels.Reverse();
                }

                // Act
                List<Panel> extended = panels.Clean3D(out _, out _, closeGapsUpTo).Extend3D(out List<string> diagnostics, out _, closeGapsUpTo, inputAlreadyClean: true);
                OcctBuildOptions options = new OcctBuildOptions { Tolerance = Tolerance.Distance, FuzzyTolerance = Tolerance.MacroDistance, AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };
                SAM.Analytical.OCCT.Create.AdjacencyCluster(new List<Space>(), extended, out OcctCellComplexResult result, new Log(), options);

                // Assert - 480 m3 in one room through the opening, or 240 m3 in each of two
                using (result)
                {
                    Assert.Equal(Enumerable.Repeat(480.0 / rooms, rooms), result.Cells.Select(x => System.Math.Round(x.Volume, 3)));
                    Assert.Single(diagnostics, x => x.StartsWith(rooms == 1 ? "SAM_OCCT_EXTEND3D_OPENING_UNDECLARED" : "SAM_OCCT_EXTEND3D_SLAB_GAP_CLOSED"));
                }
            }
        }

        /// <summary>
        /// With a fill margin of 0 only the internal clean closes openings, so the limit decides about the one drawn in a supplied
        /// floor and not about the gap between slab pieces. Whatever stays open and joins the storeys is reported once.
        /// No limit (null) is the overload that existed before the limit.
        /// </summary>
        [SkippableTheory]
        [InlineData(true, false, 0.0, 1)]
        [InlineData(true, false, 2.0, 2)]
        [InlineData(true, false, null, 2)]
        [InlineData(true, true, 0.0, 1)]
        [InlineData(true, true, 2.0, 1)]
        [InlineData(true, true, null, 1)]
        [InlineData(false, false, 0.0, 1)]
        [InlineData(false, false, 2.0, 1)]
        [InlineData(false, false, null, 1)]
        [InlineData(false, true, 2.0, 1)]
        public void ExtendAndBuild_FillMarginZero_ReportsTheOpeningThatJoinsTheStoreys(bool singleFloor, bool inputAlreadyClean, double? closeGapsUpTo, int rooms)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            foreach (bool reversed in new[] { false, true })
            {
                // Arrange
                List<Panel> panels = TwoStoreysWithStair();
                if (singleFloor)
                {
                    panels.RemoveAll(x => x.PanelType == PanelType.Floor && x.GetFace3D().GetBoundingBox().Min.Z == 3);
                    panels.Add(SAM.Analytical.Create.Panel(Construction, PanelType.Floor, Face3D.Create(new[] { Horizontal(PanelType.Floor, 0, 0, 10, 8, 3), Horizontal(PanelType.Floor, 4, 3, 6, 6, 3) }
                        .Select(x => x.GetFace3D().GetExternalEdge3D()).ToList())));
                }

                if (reversed)
                {
                    panels.Reverse();
                }

                if (inputAlreadyClean)
                {
                    panels = panels.Clean3D(out _, out _, 0, bucketBetweenLevels: 0.21);
                }

                // Act
                List<string> diagnostics;
                List<Panel> extended = closeGapsUpTo == null
                    ? panels.Extend3D(out diagnostics, fillMargin: 0, bucketBetweenLevels: 0.21, inputAlreadyClean: inputAlreadyClean)
                    : panels.Extend3D(out diagnostics, out _, closeGapsUpTo.Value, fillMargin: 0, bucketBetweenLevels: 0.21, inputAlreadyClean: inputAlreadyClean);
                OcctBuildOptions options = new OcctBuildOptions { Tolerance = Tolerance.Distance, FuzzyTolerance = Tolerance.MacroDistance, AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };
                SAM.Analytical.OCCT.Create.AdjacencyCluster(new List<Space>(), extended, out OcctCellComplexResult result, new Log(), options);

                // Assert
                using (result)
                {
                    Assert.Equal(Enumerable.Repeat(480.0 / rooms, rooms), result.Cells.Select(x => System.Math.Round(x.Volume, 3)));
                    List<string> undeclared = diagnostics.FindAll(x => x.StartsWith("SAM_OCCT_EXTEND3D_OPENING_UNDECLARED"));
                    Assert.Equal(rooms == 1 ? 1 : 0, undeclared.Count);
                    Assert.All(undeclared, x => Assert.Contains("a 6 m2 opening, 2 m wide, at (5, 4.5, 3)", x));
                    Assert.Equal(rooms == 1 ? 0 : 1, diagnostics.Count(x => x.Contains("Closed a ")));
                }
            }
        }

        [SkippableTheory]
        [InlineData(RoomMethod.Construction)]
        [InlineData(RoomMethod.Snapped)]
        [InlineData(RoomMethod.Standard)]
        public void SolveRooms_StairWithoutAir_WarnsOnceThatItWasClosed(RoomMethod method)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - Standard only cleans and extends when the supplied panels do not close: there the top walls stop 0.1 m short
            List<Panel> panels = TwoStoreysWithStair();
            if (method == RoomMethod.Standard)
            {
                panels.RemoveAll(x => x.PanelType == PanelType.Roof);
                panels.Add(Horizontal(PanelType.Roof, 0, 0, 10, 8, 6.1));
            }

            panels.ForEach(x => x.SetValue(PanelSourceParameter.PhysicalThickness, 0.2));

            // Act
            RoomWorkflow result = RoomWorkflow.Solve(panels, method, 2);

            // Assert
            Assert.Null(result.Failure);
            Assert.Equal(2, result.RoomCount);
            Assert.Contains("a 6 m2 gap, 2 m wide, at (5, 4.5, 3)", Assert.Single(result.Warnings, x => x.Contains("Closed a ")));
        }
    }
}
