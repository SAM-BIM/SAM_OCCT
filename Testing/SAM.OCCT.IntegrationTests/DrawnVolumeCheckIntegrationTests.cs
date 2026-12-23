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
    /// <summary>Drawn volumes that a managed solve lost or merged are named (<see cref="DiagnosticCode.DrawnVolumeMissing"/>,
    /// <see cref="DiagnosticCode.DrawnVolumesMerged"/>), and complete results stay quiet.</summary>
    public class DrawnVolumeCheckIntegrationTests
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

        private static List<SolverDiagnostic> DrawnVolumes(SolverDiagnostics diagnostics)
        {
            return diagnostics.All.Where(x => x.Code >= DiagnosticCode.DrawnVolumeMissing && x.Code <= DiagnosticCode.DrawnVolumeCheckSkipped).ToList();
        }

        [SkippableFact]
        public void Solve3D_TowersForcedManaged_NamesEveryDrawnVolumeWithoutARoom()
        {
            // Arrange: the raw route keeps all 32 drawn rooms
            List<Panel> panels = LoadPanels("whole-level-towers.sam");
            panels.Solve3D(out _, out _, out _, out Solve3DReport drawn);
            Assert.True(drawn.RawAdopted);

            // Act
            panels.Solve3D(out _, out List<string> lines, out _, out Solve3DReport managed, forceManagedPipeline: true);

            // Assert: the count matches the drawn cells whose centre is in no managed cell. The 0.11 m wide partition cavity S-02 (2.0 m3) is
            // one of them: it is no room, so it is ambiguous and not in the Warning.
            int lost = drawn.Cells.Count(x => x.Volume > 5 && !managed.Cells.Any(y => y.Shell.Inside(x.Center)));
            Assert.True(lost > 0, "The managed route kept every drawn room: choose another model for this test.");
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(managed.Diagnostics), x => x.Code == DiagnosticCode.DrawnVolumeMissing);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal(lost, diagnostic.Point3Ds.Count);
            SolverDiagnostic cavity = Assert.Single(DrawnVolumes(managed.Diagnostics), x => x.Code == DiagnosticCode.DrawnVolumeAmbiguous);
            Assert.Equal(OcctDiagnosticSeverity.Info, cavity.Severity);
            Assert.Contains("2.0 m3", cavity.Message);
            Assert.Contains(managed.DiagnosticRecords, x => x.Text.Contains("DrawnVolumeMissing") && x.Diagnostic.Severity == DiagnosticSeverity.Warning);
            Assert.Contains(lines, x => x.Contains("DrawnVolumeMissing"));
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
            SolverDiagnostic diagnostic = Assert.Single(diagnostics.All, x => x.Code == DiagnosticCode.DrawnVolumeMissing);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.NotEmpty(diagnostic.Point3Ds);
            Assert.Single(diagnostics.All, x => x.Message.Contains(diagnostic.Message)); // not repeated as an Info line
        }

        [SkippableTheory]
        [InlineData(9)]  // its roof
        [InlineData(10)] // its floor
        public void Solve3D_OneLargeBucketAboveOrBelowALostRoom_KeepsTheWarning(int panel)
        {
            // Arrange: a 3.01 m bucket on one cap of East1, which the managed solve loses with or without it
            List<Panel> panels = LoadPanels(Path.Combine("ControlledWorkflow", "Panels-EastSouth-Isolated.sam"));
            panels[panel].SetValue(SAM.Analytical.Solver.SolverParameter.BucketSize, 3.01);

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(report.Diagnostics));
            Assert.Equal(DiagnosticCode.DrawnVolumeMissing, diagnostic.Code);
            Assert.Contains("88.4 m3", diagnostic.Message);
        }

        [SkippableFact]
        public void Solve3D_EastSouthForcedManaged_NamesTheSpaceThatValidateSpacesFindsMissing()
        {
            // Arrange: this model has its own expected Spaces, so the drawn volumes can be checked against the intended rooms
            List<Panel> panels = LoadPanels(Path.Combine("ControlledWorkflow", "Panels-EastSouth-Isolated.sam"));
            List<Space> spaces = SAM.Core.Convert.ToSAM(Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "ControlledWorkflow", "Spaces-EastSouth-Isolated.sam")).OfType<Space>().ToList();

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true, bucketBetweenLevels: 0.21);
            List<CellGeometry> cells = report.Cells.Select((x, i) => new CellGeometry(i, x.Shell, x.Center, x.Volume)).ToList();
            SpaceMatchReport match = SpaceMatcher.Match(ExpectedSpaceSet.Create(spaces, panels), cells);

            // Assert: the same room, and only that one
            SpaceMatchRecord missing = Assert.Single(match.SpaceMatches, x => x.Outcome == SpaceMatchOutcome.Missing);
            Assert.Equal("East1", missing.Name);
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(report.Diagnostics));
            Assert.Equal(DiagnosticCode.DrawnVolumeMissing, diagnostic.Code);
            Assert.True(Assert.Single(diagnostic.Point3Ds).Distance(missing.Location) < 0.5);
        }

        [SkippableTheory]
        [InlineData("whole-level-flat.sam", true)]
        [InlineData("whole-level-tilted.sam", true)]
        [InlineData("AdjacencyCluster-home.sam", true)]
        [InlineData("AdjacencyCluster-home.sam", false)]
        [InlineData("whole-level-towers.sam", false)]
        public void Solve3D_EveryDrawnVolumeKept_ReportsNothing(string fixture, bool forceManagedPipeline)
        {
            // Arrange
            List<Panel> panels = LoadPanels(fixture);

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: forceManagedPipeline);

            // Assert
            Assert.Empty(DrawnVolumes(report.Diagnostics));
        }

        [SkippableFact]
        public void Solve3D_NarrowSpacesClosedByTheBucket_AreInfoNotWarning()
        {
            // Arrange: four drawn 0.4 m3 spaces whose facing walls the stamped 0.40 m buckets join
            List<Panel> panels = LoadPanels(Path.Combine("Revit-Reconstruction", "Revit-home-solved-july-105panels.sam"));

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(report.Diagnostics));
            Assert.Equal(DiagnosticCode.DrawnVolumeConsolidated, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Info, diagnostic.Severity);
            Assert.Equal(4, diagnostic.Point3Ds.Count);
        }
    }
}
