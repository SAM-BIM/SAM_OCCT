// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using SAM.Analytical.Grasshopper.OCCT;
using SAM.Geometry.Grasshopper.OCCT;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.GrasshopperTests
{
    /// <summary>
    /// The ribbon surface: two entry points, the fix tools for their results, the advanced and geometry toolkit, and
    /// hidden test or redundant components (still loadable from saved definitions).
    /// </summary>
    public class ComponentExposureTests
    {
        [Fact]
        public void Exposure_EveryComponent_IsWhereTheSurfacePutsIt()
        {
            // Arrange: ValidateSpaces is left out; its exposure belongs to the sloped-roof pull request.
            string[] primary = { "SolveRooms", "CreateAdjacencyClusterByShells" };
            string[] secondary = { "ReviewRoomSkinGaps", "MergeSmallSpaces", "MergeCoplanarAdjacencyCluster", "Validate", "ShellsRepair" };
            string[] hidden = { "CreateTower", "AutoTune3DLegacy", "MergeSmallShells", "MergeCoplanarFace3Ds", "MergeCoplanarShells", "MergeCoplanarPanels" };
            string[] tertiary =
            {
                "AutoTune3DDiscover", "Clean3D", "CreateAdjacencyCluster", "CreateShells", "CreateShellsFromVerticalFace3Ds", "ExportIges", "ExportStep",
                "Extend3D", "ExtrudeFootprints", "ImportIges", "ImportStep", "PanelsFromShells", "RecoverDeclaredPanels", "Sew", "ShellsDifference",
                "ShellsDistance", "ShellsImprint", "ShellsIntersection", "ShellsOffset", "ShellsSectionByPlane", "ShellsSplit", "ShellsThicken",
                "ShellsUnion", "Solve3D", "TriangulateSurface"
            };

            Dictionary<string, GH_Exposure> expected = new Dictionary<string, GH_Exposure>();
            foreach ((string[] names, GH_Exposure exposure) in new[] { (primary, GH_Exposure.primary), (secondary, GH_Exposure.secondary), (tertiary, GH_Exposure.tertiary), (hidden, GH_Exposure.hidden) })
            {
                foreach (string name in names)
                {
                    expected.Add("SAMOCCT" + name, exposure);
                }
            }

            // Act
            Dictionary<string, GH_Exposure> actual = new[] { typeof(SAMOCCTSolveRooms).Assembly, typeof(SAMOCCTValidate).Assembly }
                .SelectMany(x => x.GetTypes())
                .Where(x => !x.IsAbstract && typeof(GH_Component).IsAssignableFrom(x) && x.Name != "SAMOCCTValidateSpaces")
                .ToDictionary(x => x.Name, x => ((GH_Component)Activator.CreateInstance(x)).Exposure);

            // Assert
            Assert.Equal(expected.OrderBy(x => x.Key, StringComparer.Ordinal), actual.OrderBy(x => x.Key, StringComparer.Ordinal));
        }
    }
}
