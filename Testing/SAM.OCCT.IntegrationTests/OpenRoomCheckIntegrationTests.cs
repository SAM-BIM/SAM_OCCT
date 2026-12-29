// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using SolverCreate = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>A room that lacks a panel in the input gets no space, and <see cref="DiagnosticCode.DrawnRoomOpen"/> says where.</summary>
    public class OpenRoomCheckIntegrationTests
    {
        private static List<Panel> LoadPanels(string fixture)
        {
            string path = Path.Combine(System.AppContext.BaseDirectory, "Fixtures", fixture);
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);
            List<IJSAMObject> objects = SAM.Core.Convert.ToSAM(path) ?? new List<IJSAMObject>();
            return objects.OfType<Panel>().Concat(objects.OfType<AdjacencyCluster>().SelectMany(x => x.GetPanels() ?? new List<Panel>()))
                .Concat(objects.OfType<AnalyticalModel>().SelectMany(x => x.GetPanels() ?? new List<Panel>()))
                .Where(x => x != null && x.PanelType != PanelType.Air && x.GetFace3D()?.IsValid() == true).ToList();
        }

        [SkippableTheory]
        [InlineData(105, true)]  // external wall, 2.9 m2
        [InlineData(105, false)]
        [InlineData(71, true)]   // exposed floor, 5.0 m2
        [InlineData(78, true)]   // ground slab, 21.8 m2
        public void Spaces_HomeWithoutOnePanel_WarnsWhereTheRoomIsOpen(int missing, bool managed)
        {
            // Arrange: the complete model has 18 rooms
            List<Panel> panels = LoadPanels("AdjacencyCluster-home.sam");
            panels.RemoveAt(missing);

            // Act
            AdjacencyCluster cluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: managed);

            // Assert: the other rooms still get their spaces, so only the Warning tells that one is lost
            Assert.Equal(17, cluster.GetSpaces().Count);
            SolverDiagnostic diagnostic = Assert.Single(diagnostics.All, x => x.Code == DiagnosticCode.DrawnRoomOpen);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Single(diagnostic.Point3Ds);
        }

        [SkippableTheory]
        [InlineData("AdjacencyCluster-home.sam")]
        [InlineData("Face3D-home.sam")]
        [InlineData("three-spaces.sam")]
        [InlineData("tilted-two-spaces.sam")]
        [InlineData("two-level-tilted.sam")]
        [InlineData("whole-level-flat.sam")]
        [InlineData("whole-level-tilted.sam")]
        [InlineData("whole-level-towers.sam")]
        public void Solve3D_CompleteModel_NamesNoOpenRoom(string fixture)
        {
            // Act
            LoadPanels(fixture).Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            Assert.NotEmpty(report.Cells);
            Assert.DoesNotContain(report.Diagnostics.All, x => x.Code == DiagnosticCode.DrawnRoomOpen);
        }
    }
}
