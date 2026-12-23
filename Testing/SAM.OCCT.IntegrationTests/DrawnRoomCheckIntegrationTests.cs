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
    /// <summary>Drawn rooms that a managed solve lost or joined are named (<see cref="DiagnosticCode.DrawnRoomLost"/>,
    /// <see cref="DiagnosticCode.DrawnRoomsJoined"/>), and complete results stay quiet.</summary>
    public class DrawnRoomCheckIntegrationTests
    {
        private static List<Panel> LoadPanels(string fixture)
        {
            string path = Path.Combine(System.AppContext.BaseDirectory, "Fixtures", fixture);
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            List<Panel> result = new List<Panel>();
            foreach (IJSAMObject sAMObject in SAM.Core.Convert.ToSAM(path) ?? new List<IJSAMObject>())
            {
                switch (sAMObject)
                {
                    case AnalyticalModel analyticalModel:
                        result.AddRange(analyticalModel.GetPanels() ?? new List<Panel>());
                        break;
                    case AdjacencyCluster adjacencyCluster:
                        result.AddRange(adjacencyCluster.GetPanels() ?? new List<Panel>());
                        break;
                    case Panel panel:
                        result.Add(panel);
                        break;
                }
            }

            return result.Where(x => x != null && x.PanelType != PanelType.Air && x.GetFace3D()?.IsValid() == true).ToList();
        }

        private static List<SolverDiagnostic> DrawnRooms(SolverDiagnostics diagnostics)
        {
            return diagnostics.All.Where(x => x.Code == DiagnosticCode.DrawnRoomLost || x.Code == DiagnosticCode.DrawnRoomsJoined || x.Code == DiagnosticCode.DrawnSpaceClosed).ToList();
        }

        [SkippableFact]
        public void Solve3D_TowersForcedManaged_NamesEveryDrawnRoomWithoutACell()
        {
            // Arrange: the raw route keeps all 32 drawn rooms
            List<Panel> panels = LoadPanels("whole-level-towers.sam");
            panels.Solve3D(out _, out _, out _, out Solve3DReport drawn);
            Assert.True(drawn.RawAdopted);

            // Act
            panels.Solve3D(out _, out List<string> lines, out _, out Solve3DReport managed, forceManagedPipeline: true);

            // Assert: the count matches the drawn cells whose centre is in no managed cell, and the lost rooms are Warnings
            int lost = drawn.Cells.Count(x => !managed.Cells.Any(y => y.Shell.Inside(x.Center)));
            Assert.True(lost > 0, "The managed route kept every drawn room: choose another model for this test.");
            SolverDiagnostic diagnostic = Assert.Single(DrawnRooms(managed.Diagnostics), x => x.Code == DiagnosticCode.DrawnRoomLost);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal(lost, diagnostic.Point3Ds.Count);
            Assert.Contains(managed.DiagnosticRecords, x => x.Text.Contains("DrawnRoomLost") && x.Diagnostic.Severity == DiagnosticSeverity.Warning);
            Assert.Contains(lines, x => x.Contains("DrawnRoomLost"));
        }

        [SkippableFact]
        public void Spaces_TwoLevelTiltedForcedManaged_CreatesSpacesWithAWarningForTheLostRooms()
        {
            // Arrange
            List<Panel> panels = LoadPanels("two-level-tilted.sam");

            // Act
            AdjacencyCluster cluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: true);

            // Assert: the free-edge gate passes, so only this warning tells that rooms are missing
            Assert.NotNull(cluster);
            SolverDiagnostic diagnostic = Assert.Single(diagnostics.All, x => x.Code == DiagnosticCode.DrawnRoomLost);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
        }

        [SkippableTheory]
        [InlineData("whole-level-flat.sam", true)]
        [InlineData("whole-level-tilted.sam", true)]
        [InlineData("AdjacencyCluster-home.sam", true)]
        [InlineData("AdjacencyCluster-home.sam", false)]
        [InlineData("whole-level-towers.sam", false)]
        public void Solve3D_EveryDrawnRoomKept_ReportsNothing(string fixture, bool forceManagedPipeline)
        {
            // Arrange
            List<Panel> panels = LoadPanels(fixture);

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: forceManagedPipeline);

            // Assert
            Assert.Empty(DrawnRooms(report.Diagnostics));
        }

        [SkippableFact]
        public void Solve3D_NarrowSpacesClosedByTheBucket_AreInfoNotWarning()
        {
            // Arrange: four drawn 0.4 m3 spaces whose facing walls the stamped 0.40 m buckets join
            List<Panel> panels = LoadPanels(Path.Combine("Revit-Reconstruction", "Revit-home-solved-july-105panels.sam"));

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(DrawnRooms(report.Diagnostics));
            Assert.Equal(DiagnosticCode.DrawnSpaceClosed, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Info, diagnostic.Severity);
            Assert.Equal(4, diagnostic.Point3Ds.Count);
        }
    }
}
