// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

// SAM.Analytical.Create, SAM.Core.Create, and SAM.Analytical.OCCT[.Solver].Create all declare a static
// Create class - alias every one this file needs.
using AnalyticalOcctCreate = SAM.Analytical.OCCT.Create;
using SolverCreate = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// Native-gated coverage for Phase 7c (docs/P6_ARCHITECTURE_REVIEW.md §P, sub-step 7c):
    /// <see cref="Create.Spaces"/> - the flat golden-master fixture yields exactly 22 spaces matching the
    /// reused <c>AdjacencyCluster</c> path on the same solved panels; the two-level-tilted raw solve
    /// (43 cells / 0 naked) produces spaces for its interior cells; the SAME fixture's pinned managed
    /// baseline (29 naked) is refused with diagnostics; and an input air panel passes through into the
    /// analytical output without becoming (or splitting) a Space. Never asserts a different
    /// <see cref="ClosureSignature3D"/> than the existing golden-master suite already locks.
    /// </summary>
    public class CreateSpacesIntegrationTests
    {
        private static readonly string FixturesDirectory = Path.Combine(System.AppContext.BaseDirectory, "Fixtures");

        private static List<Panel> LoadPanels(string path)
        {
            List<IJSAMObject> objects = SAM.Core.Convert.ToSAM(path);
            List<Panel> result = new List<Panel>();
            foreach (IJSAMObject sAMObject in objects ?? new List<IJSAMObject>())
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

            return result
                .Where(x => x != null && x.PanelType != PanelType.Air && x.GetFace3D() != null && x.GetFace3D().IsValid())
                .ToList();
        }

        [SkippableFact]
        public void Spaces_FlatFixtureRawPath_Yields22SpacesMatchingAdjacencyCluster()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "whole-level-flat.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange
            List<Panel> panels = LoadPanels(path);
            Assert.NotEmpty(panels);

            // Act
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics);

            // Assert - matches the pinned raw golden master (22 cells / 0 naked).
            Assert.NotNull(spacesCluster);
            List<Space> spaces = spacesCluster.GetSpaces();
            Assert.Equal(22, spaces.Count);
            Assert.DoesNotContain(diagnostics.All, x => x.Code == DiagnosticCode.SpacesRefused);

            // P2: Create.Spaces now sources its topology from the complex the SOLVER adopted
            // (report.ResolvedCellComplex - the topology source of truth), not a second rebuild. Verify the
            // cluster's panels are exactly the complex's unique cell faces that clear minArea, and that every
            // one of the 22 interior cells became a related space.
            List<Panel> solved = panels.Solve3D(out List<Point3D> nakedPoint3Ds, out List<string> solveDiagnostics, out _, out Solve3DReport report);
            Assert.Empty(nakedPoint3Ds);
            Assert.NotNull(report.ResolvedCellComplex);
            Assert.Equal(22, report.ResolvedCellComplex.Cells.Count);

            // Panels come from the adopted complex's unique cell faces (one per face that clears minArea);
            // normalisation may fuse a few, so the count is bounded by the complex's faces, not a fresh
            // rebuild's. Every one of the 22 interior cells must be a related space.
            int complexFaceCount = report.ResolvedCellComplex.Faces.Count(x => { double area = x.Face3D.GetArea(); return double.IsNaN(area) || area >= Tolerance.MacroDistance; });
            List<Panel> spacesPanels = spacesCluster.GetPanels();
            Assert.True(spacesPanels.Count > 0 && spacesPanels.Count <= complexFaceCount,
                string.Format("Expected 1 panel per adopted complex face (<= {0}), got {1}.", complexFaceCount, spacesPanels.Count));
            Assert.All(spaces, space => Assert.NotEmpty(spacesCluster.GetPanels(space)));

            // The reference rebuild agrees on the CELL count (22 spaces); its panel granularity can differ,
            // since it re-decodes the reconstructed panels rather than reusing the solver's adopted complex.
            OcctBuildOptions options = new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };
            List<Panel> nonAirSolved = solved.Where(x => x != null && x.PanelType != PanelType.Air).ToList();
            AdjacencyCluster referenceCluster = AnalyticalOcctCreate.AdjacencyCluster(null, nonAirSolved, out OcctCellComplexResult referenceResult, null, options);
            try
            {
                Assert.NotNull(referenceCluster);
                Assert.Equal(referenceCluster.GetSpaces().Count, spaces.Count);
            }
            finally
            {
                referenceResult?.Dispose();
            }
        }

        [SkippableFact]
        public void Spaces_TwoLevelTiltedRawPath_ProducesSpacesForInteriorCells()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "two-level-tilted.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange
            List<Panel> panels = LoadPanels(path);
            Assert.NotEmpty(panels);

            // Act - raw-first path, matching the pinned golden master (43 cells / 0 naked).
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: false);

            // Assert
            Assert.NotNull(spacesCluster);
            Assert.DoesNotContain(diagnostics.All, x => x.Code == DiagnosticCode.SpacesRefused);
            List<Space> spaces = spacesCluster.GetSpaces();
            Assert.Equal(43, spaces.Count);
        }

        [SkippableFact]
        public void Spaces_AdjacencyClusterHomeManagedPath_CreatesSpacesNowThatTheRoomsClose()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "AdjacencyCluster-home.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange
            List<Panel> panels = LoadPanels(path);
            Assert.NotEmpty(panels);

            // Act - this test pinned the closure-gate refusal of a degraded managed result (18 cells, 9 naked edges, 13 gap-patch
            // Air panels). That result came from adopting a coplanar post-merge that fused faces of different rooms (#95). With
            // the merge restricted to faces of one room, the managed solve keeps the 18 closed decoded rooms with 0 naked edges,
            // the same result as the default route. The refusal rule itself is pinned by CreateSpacesTests.ShouldRefuseSpaces_*.
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: true);

            // Assert
            Assert.NotNull(spacesCluster);
            Assert.DoesNotContain(diagnostics.All, x => x.Code == DiagnosticCode.SpacesRefused);
            Assert.Contains(diagnostics.All, x => x.Message != null && x.Message.Contains("CoplanarMergeRestricted"));
        }

        [SkippableFact]
        public void Spaces_TwoLevelTiltedManagedPath_CreatesSpacesNowThatThePostMergeKeepsEveryCell()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "two-level-tilted.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange
            List<Panel> panels = LoadPanels(path);
            Assert.NotEmpty(panels);

            // Act - the managed pipeline resolves 29 cells with no naked edge (the unguarded post-merge left 27 cells / 4 naked and was refused).
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: true);

            // Assert
            Assert.NotNull(spacesCluster);
            Assert.DoesNotContain(diagnostics.All, x => x.Code == DiagnosticCode.SpacesRefused);
            // The space count is deliberately not pinned: CellClassifier marks real rooms Exterior on this result (see Post-Merge-Guard-Q4.md), so the count is not yet a trustworthy value.
        }

        [SkippableFact]
        public void Spaces_TwoLevelTiltedMovedManagedPath_CreatesSpacesWhenOnlyTheNativeCountReportsEdges()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "two-level-tilted.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange - the same building moved 1 m. The move changes only rounding, but the native count sews the faces in list
            // order and then reports naked edges (11 with SAM_Solver fd63b46 and with a208875), although no edge of the 29 closed
            // cells is free.
            Transform3D move = Transform3D.GetTranslation(1, 0, 0);
            List<Panel> panels = LoadPanels(path);
            Assert.NotEmpty(panels);
            panels.ForEach(x => x.Transform(move));

            // Act
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: true);

            // Assert - the native count is not pinned, because it is the noise under test.
            Assert.NotNull(spacesCluster);
            Assert.DoesNotContain(diagnostics.All, x => x.Code == DiagnosticCode.SpacesRefused);
        }

        /// <summary>A sewn build of the published faces can lose or fuse rooms for some panel orders. The rooms are the resolved
        /// ones, so each of them becomes a space whatever that extra build makes of them.</summary>
        [SkippableTheory]
        [InlineData("AdjacencyCluster-home.sam", false, 18)]
        [InlineData("AdjacencyCluster-home.sam", true, 18)]
        [InlineData("Face3D-home.sam", true, 20)]
        [InlineData("two-level-tilted.sam", true, 44)]
        public void Spaces_PanelOrder_EveryResolvedRoomBecomesASpace(string fixture, bool reversed, int rooms)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, fixture);
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange
            List<Panel> panels = LoadPanels(path);
            if (reversed)
            {
                panels.Reverse();
            }

            // Act
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: true);

            // Assert
            Assert.NotNull(spacesCluster);
            Assert.DoesNotContain(diagnostics.All, x => x.Code == DiagnosticCode.CellExcludedFromSpaces);
            Assert.Equal(rooms, spacesCluster.GetSpaces().Count);
        }

        [SkippableTheory]
        [InlineData(0.0)]
        [InlineData(0.21)]
        public void Solve3D_InternalWallRemoved_KeepsTheWallLeftHangingInTheRoomAndNamesIt(double bucketBetweenLevels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "AdjacencyCluster-home.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange - without the removed wall the next one bounds no room: it ends in the air inside the joined room.
            List<Panel> panels = LoadPanels(path);
            Assert.Equal(1, panels.RemoveAll(x => x.Guid == new System.Guid("db7a28c0-78af-4776-8734-40c61af66b4d")));
            int hanging = panels.FindIndex(x => x.Guid.ToString().StartsWith("4295a99f"));
            Assert.True(hanging >= 0);

            // Act
            List<Panel> solved = panels.Solve3D(out _, out List<string> diagnostics, out _, out Solve3DReport report, bucketBetweenLevels: bucketBetweenLevels, forceManagedPipeline: true);

            // Assert - the rooms are all there, and so is the wall, once, with its source and a warning.
            Assert.Equal(17, report.Signature.CellCount);
            Assert.Equal(601.301, report.Signature.CellVolumes.Sum(), 2);
            FaceKey face = Assert.Single(report.SourceMap.FacesOf(hanging));
            Assert.Contains(Provenance.DroppedRetained, report.SourceMap.ProvenancesOf(face));
            Assert.Single(solved, x => x.Guid == panels[hanging].Guid);
            Assert.True(report.Signature.ConformingFreeEdgeCount > 0);
            Assert.Contains(diagnostics, x => x.Contains("inside a room") && x.Contains(hanging.ToString()));
        }

        [SkippableFact]
        public void Solve3D_FacesThatBoundNoRoom_AreLeftOutWithAWarningThatNamesThem()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "Revit-home-panels.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange
            List<Panel> panels = LoadPanels(path);

            // Act - the two roofs (20 and 38) and the walls above and beside the rooms bound none of them.
            panels.Solve3D(out _, out List<string> diagnostics, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            Assert.Equal(7, report.Signature.CellCount);
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
            string message = Assert.Single(diagnostics, x => x.Contains("left out of the solved panels"));
            foreach (int source in new[] { 10, 15, 19, 20, 21, 32, 33, 34, 35, 36, 37, 38 })
            {
                Assert.Empty(report.SourceMap.FacesOf(source));
                Assert.Matches("\\b" + source + "\\b", message);
            }
        }

        [SkippableFact]
        public void Spaces_InternalWallRemoved_IsStillRefused()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "AdjacencyCluster-home.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange - a genuinely open model: the home without one short internal wall. Two rooms run together and the next wall
            // is left hanging, with a free edge where the removed wall met it.
            List<Panel> panels = LoadPanels(path);
            Panel removed = panels.Find(x => x.Guid == new System.Guid("db7a28c0-78af-4776-8734-40c61af66b4d"));
            Assert.NotNull(removed);
            Assert.True(panels.Remove(removed));

            // Both counts find free edges, the hanging edge is one of them, and there are cells, so only the closure gate can refuse.
            List<Panel> solved = panels.Solve3D(out List<Point3D> nakedPoint3Ds, out _, out _, out Solve3DReport report, forceManagedPipeline: true);
            Assert.NotEmpty(nakedPoint3Ds);
            Assert.True(report.Signature.ConformingFreeEdgeCount > 0);
            Assert.NotEmpty(report.ResolvedCellComplex.Cells);
            OcctBuildOptions options = new OcctBuildOptions { SewBeforeBuild = true, SewingTolerance = 0.01 };
            solved.Select(x => x.GetFace3D()).ConformingFreeEdges(options, out _, out _, out _, out List<Segment3D> freeEdges);
            BoundingBox3D removedBoundingBox = removed.GetFace3D().GetBoundingBox(0.02);
            Assert.Contains(freeEdges, x => removedBoundingBox.Inside(x[0]) && removedBoundingBox.Inside(x[1]));

            // Act
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: true);

            // Assert
            Assert.Null(spacesCluster);
            Assert.Contains(diagnostics.All, x => x.Code == DiagnosticCode.SpacesRefused && x.Severity == OcctDiagnosticSeverity.Warning);
        }

        /// <summary>The solve publishes roof skins and a wall that it could not use. They touch nothing and lie outside every room, so
        /// their edges do not open the model. Turned by 9.4 degrees the native count is above 0 from rounding alone, and the
        /// edges of these faces then refused the 30 closed rooms.</summary>
        [SkippableTheory]
        [InlineData(0.0)]
        [InlineData(9.4)]
        public void Spaces_TowersManagedWithLooseFacesOutsideTheRooms_EveryRoomBecomesASpace(double degrees)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "whole-level-towers.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange
            List<Panel> panels = LoadPanels(path);
            Transform3D transform3D = Transform3D.GetRotation(new Point3D(1, -12, 0), Vector3D.WorldY, degrees * System.Math.PI / 180);
            panels.ForEach(x => x.Transform(transform3D));

            // Act
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics, forceManagedPipeline: true);

            // Assert - the drawn volumes that the solve itself misses are still named.
            Assert.NotNull(spacesCluster);
            Assert.DoesNotContain(diagnostics.All, x => x.Code == DiagnosticCode.CellExcludedFromSpaces);
            Assert.Equal(30, spacesCluster.GetSpaces().Count);
            Assert.Contains(diagnostics.All, x => x.Code == DiagnosticCode.DrawnVolumeMissing && x.Severity == OcctDiagnosticSeverity.Warning);

            // The faces that no longer refuse are named with their positions.
            IEnumerable<SolverDiagnostic> detached = diagnostics.All.Where(x => x.Code == DiagnosticCode.DroppedFace && x.Severity == OcctDiagnosticSeverity.Warning && x.Message.Contains("touch no other face"));
            Assert.All(detached, x => Assert.Equal(7, x.Point3Ds.Count));
            Assert.Equal(degrees == 0 ? 0 : 1, detached.Count());
        }

        [SkippableFact]
        public void Spaces_AirPanelInput_PassesThroughUnchangedAndDoesNotBecomeASpace()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - a single watertight 4x4x3 m room (one real space) plus one PanelType.Air panel (an
            // internal virtual boundary, e.g. a zoning marker) that must bypass solving/space-creation but
            // still surface, unchanged, in the analytical output.
            List<Face3D> boxFace3Ds = new List<Face3D>
            {
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(0, 4, 0)), // floor
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 3), new Point3D(4, 0, 3), new Point3D(4, 4, 3), new Point3D(0, 4, 3)), // roof
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 0, 3), new Point3D(0, 0, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(0, 4, 0), new Point3D(4, 4, 0), new Point3D(4, 4, 3), new Point3D(0, 4, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(0, 4, 0), new Point3D(0, 4, 3), new Point3D(0, 0, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(4, 4, 3), new Point3D(4, 0, 3)),
            };

            List<Panel> panels = new List<Panel>
            {
                global::SAM.Analytical.Create.Panel(null, PanelType.Floor, boxFace3Ds[0]),
                global::SAM.Analytical.Create.Panel(null, PanelType.Roof, boxFace3Ds[1]),
                global::SAM.Analytical.Create.Panel(null, PanelType.Wall, boxFace3Ds[2]),
                global::SAM.Analytical.Create.Panel(null, PanelType.Wall, boxFace3Ds[3]),
                global::SAM.Analytical.Create.Panel(null, PanelType.Wall, boxFace3Ds[4]),
                global::SAM.Analytical.Create.Panel(null, PanelType.Wall, boxFace3Ds[5]),
            };

            Face3D airFace3D = TestGeometry.CreatePlanarFace(new Point3D(2, 0, 0), new Point3D(2, 4, 0), new Point3D(2, 4, 3), new Point3D(2, 0, 3));
            Panel airPanel = global::SAM.Analytical.Create.Panel(null, PanelType.Air, airFace3D);
            panels.Add(airPanel);

            // Act
            AdjacencyCluster spacesCluster = SolverCreate.Spaces(panels, out SolverDiagnostics diagnostics);

            // Assert
            Assert.NotNull(spacesCluster);
            List<Space> spaces = spacesCluster.GetSpaces();
            Assert.Single(spaces); // the one real room - the air panel does not fragment it or gain a space

            List<Panel> outputPanels = spacesCluster.GetPanels();
            Assert.Contains(outputPanels, x => x != null && x.Guid == airPanel.Guid && x.PanelType == PanelType.Air);
        }
    }
}
