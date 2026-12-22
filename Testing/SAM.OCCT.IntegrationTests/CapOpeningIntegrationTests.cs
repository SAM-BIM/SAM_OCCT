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
                Assert.Equal(air ? 0 : 1, diagnostics.Count(x => x.StartsWith("SAM_OCCT_EXTEND3D_SLAB_GAP_CLOSED")));
            }
        }
    }
}
