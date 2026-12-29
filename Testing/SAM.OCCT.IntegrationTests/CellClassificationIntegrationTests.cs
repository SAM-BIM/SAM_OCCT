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

// SAM.Core.OCCT and SAM.Geometry.OCCT both declare a static Create class.
using GeometryCreate = SAM.Geometry.OCCT.Create;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// Native-gated coverage for Phase 7b (docs/P6_ARCHITECTURE_REVIEW.md §P, sub-step 7b):
    /// <see cref="CellClassifier.ClassifyCells"/> against real resolved geometry - a genuine sliver is
    /// reported and excluded, a genuinely enclosed room classifies Interior, and the flat golden-master
    /// fixture's 22 real rooms all classify Interior (matching the plan's Phase 7 acceptance: "exterior
    /// cell(s) excluded; sliver cells reported, not spaced"). Never asserts a different
    /// <see cref="ClosureSignature3D"/> than the existing golden-master suite already locks.
    /// </summary>
    public class CellClassificationIntegrationTests
    {
        private static readonly string FixturesDirectory = Path.Combine(System.AppContext.BaseDirectory, "Fixtures");

        /// <summary>A watertight 4x4x3 m box split by a partition at x = d: a large room (volume (4-d)*4*3)
        /// and, when d is hairline-thin, a sliver room (volume d*4*3) below the default MinCellVolume
        /// (0.05 m3). Same 7-face pattern as <c>DeterminismIntegrationTests.PartitionedBox</c>.</summary>
        private static List<Face3D> PartitionedBox(double d)
        {
            return new List<Face3D>
            {
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 0, 3), new Point3D(0, 0, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(0, 4, 0), new Point3D(4, 4, 0), new Point3D(4, 4, 3), new Point3D(0, 4, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(0, 4, 0), new Point3D(0, 4, 3), new Point3D(0, 0, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(4, 4, 3), new Point3D(4, 0, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 0), new Point3D(4, 0, 0), new Point3D(4, 4, 0), new Point3D(0, 4, 0)),
                TestGeometry.CreatePlanarFace(new Point3D(0, 0, 3), new Point3D(4, 0, 3), new Point3D(4, 4, 3), new Point3D(0, 4, 3)),
                TestGeometry.CreatePlanarFace(new Point3D(d, 0, 0), new Point3D(d, 4, 0), new Point3D(d, 4, 3), new Point3D(d, 0, 3)),
            };
        }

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
        public void ClassifyCells_HandBuiltSliverAndRealRoom_SliverDiagnosedRealRoomInterior()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - analytically known cell metadata (axis-aligned box slices, so volume/centre are
            // exact) for a large real room and a hairline sliver, sitting either side of the same partition.
            const double d = 0.003; // 3 mm: above OCCT's fuzzy tolerance, well below MinCellVolume (0.05 m3)
            const double minCellVolume = 0.05;
            List<Face3D> resolvedFace3Ds = PartitionedBox(d);

            List<SolverCell> cells = new List<SolverCell>
            {
                new SolverCell(0, volume: d * 4 * 3, center: new Point3D(d / 2.0, 2, 1.5), shell: null),
                new SolverCell(1, volume: (4 - d) * 4 * 3, center: new Point3D(d + (4 - d) / 2.0, 2, 1.5), shell: null),
            };

            SolverDiagnostics diagnostics = new SolverDiagnostics();

            // Act
            IReadOnlyList<CellRole> roles = CellClassifier.ClassifyCells(cells, resolvedFace3Ds, minCellVolume, new OcctBuildOptions(), diagnostics);

            // Assert
            Assert.Equal(2, roles.Count);
            Assert.Equal(CellRole.Sliver, roles[0]);
            Assert.Equal(CellRole.Interior, roles[1]);

            Assert.Contains(diagnostics.All, x => x.Code == DiagnosticCode.SliverCell && x.Severity == OcctDiagnosticSeverity.Warning);
        }

        [SkippableFact]
        public void ClassifyCells_RawPathTwoRoomBox_BothRoomsClassifyInterior()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange & Act - a genuine two-room box (no sliver): both cells' centres must fall inside the
            // box's own outer envelope.
            Panel3DSnapSolver solver = new Panel3DSnapSolver(PartitionedBox(2.0));
            solver.Execute(new OcctBuildOptions());

            Assert.Equal(2, solver.Cells.Count);

            IReadOnlyList<CellRole> roles = CellClassifier.ClassifyCells(solver.Cells, solver.ResolvedFace3Ds, solver.MinCellVolume, new OcctBuildOptions(), solver.Diagnostics);

            // Assert
            Assert.Equal(2, roles.Count);
            Assert.All(roles, x => Assert.Equal(CellRole.Interior, x));
        }

        [SkippableFact]
        public void ClassifyCells_CentreOutsideTheBuilding_ClassifiesExterior()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - one room of the box and one cell beside it, which no envelope of the faces contains.
            List<SolverCell> cells = new List<SolverCell>
            {
                new SolverCell(0, volume: 24, center: new Point3D(1, 2, 1.5), shell: null),
                new SolverCell(1, volume: 24, center: new Point3D(9, 2, 1.5), shell: null),
            };

            // Act
            IReadOnlyList<CellRole> roles = CellClassifier.ClassifyCells(cells, PartitionedBox(2.0), 0.05, new OcctBuildOptions());

            // Assert
            Assert.Equal(new[] { CellRole.Interior, CellRole.Exterior }, roles);
        }

        /// <summary>Two rooms side by side, with the corners of the rooms around them in their outlines: the room of each face and
        /// its points. Every face is flat and every room closed. The order of the faces is part of the case.</summary>
        private static readonly (int Room, string Points)[] TwoRooms =
        {
            (1, "31.635 5.1467 1.2637, 31.635 8.5621 1.2637, 28.107 8.5621 1.2637, 28.107 1.5 1.2637, 31.585 1.5 1.2637, 31.635 1.5 1.2637"),
            (0, "38.1048 10.3871 1.2637, 31.635 10.3871 1.2637, 31.635 8.5621 1.2637, 31.635 5.1467 1.2637, 38.1048 5.1467 1.2637"),
            (0, "31.635 10.3871 -1.8906, 38.1048 10.3871 -1.8906, 38.1048 5.1467 -1.8906, 31.635 5.1467 -1.8906"),
            (1, "31.635 5.1467 1.2637, 31.635 1.5 1.2637, 31.635 1.5 -1.7063, 31.635 5.1467 -1.7063"),
            (1, "31.635 1.5 -1.7063, 31.635 1.5 1.2637, 31.585 1.5 1.2637, 31.585 1.5 -1.7063"),
            (1, "28.107 8.5621 -1.7063, 28.107 8.5621 1.1594, 28.107 8.5621 1.2637, 31.635 8.5621 1.2637, 31.635 8.5621 -1.7063"),
            (1, "28.107 1.5 -1.7063, 31.585 1.5 -1.7063, 31.585 1.5 1.2637, 28.107 1.5 1.2637, 28.107 1.5 1.1594"),
            (0, "31.635 5.1467 -1.7063, 31.635 5.1467 -1.7563, 31.635 5.1467 -1.8906, 38.1048 5.1467 -1.8906, 38.1048 5.1467 -1.7563, 38.1048 5.1467 -1.7063"),
            (0, "31.635 5.1467 1.2637, 31.635 8.5621 1.2637, 31.635 8.5621 -1.7063, 31.635 5.1467 -1.7063"),
            (0, "38.1048 5.1467 -1.4879, 38.1048 10.3871 -1.4879, 38.1048 10.3871 1.2637, 38.1048 5.1467 1.2637"),
            (1, "28.107 1.5 -1.7063, 28.107 1.5 1.1594, 28.107 8.5621 1.1594, 28.107 8.5621 -1.7063"),
            (1, "28.107 1.5 1.1594, 28.107 1.5 1.2637, 28.107 8.5621 1.2637, 28.107 8.5621 1.1594"),
            (0, "38.1048 5.1467 -1.8906, 38.1048 10.3871 -1.8906, 38.1048 10.3871 -1.5379, 38.1048 10.3871 -1.4879, 38.1048 5.1467 -1.4879, 38.1048 5.1467 -1.7063, 38.1048 5.1467 -1.7563"),
            (0, "31.635 8.5621 1.2637, 31.635 10.3871 1.2637, 31.635 10.3871 -1.8906, 31.635 5.1467 -1.8906, 31.635 5.1467 -1.7563, 31.635 5.1467 -1.7063, 31.635 8.5621 -1.7063"),
            (1, "31.635 5.1467 -1.7063, 31.635 1.5 -1.7063, 31.585 1.5 -1.7063, 28.107 1.5 -1.7063, 28.107 8.5621 -1.7063, 31.635 8.5621 -1.7063"),
            (0, "38.1048 10.3871 -1.8906, 31.635 10.3871 -1.8906, 31.635 10.3871 1.2637, 38.1048 10.3871 1.2637, 38.1048 10.3871 -1.4879, 38.1048 10.3871 -1.5379"),
            (1, "31.635 8.5621 1.2637, 31.635 5.1467 1.2637, 31.635 5.1467 -1.7063, 31.635 8.5621 -1.7063"),
            (0, "31.635 5.1467 1.2637, 31.635 5.1467 -1.7063, 38.1048 5.1467 -1.7063, 38.1048 5.1467 -1.4879, 38.1048 5.1467 1.2637"),
        };

        /// <summary>The builds of the envelope sew all faces again. In the stored order both lose the second room, so its centre
        /// lies outside them although its own faces close it. In the other orders they keep it.</summary>
        [SkippableTheory]
        [InlineData("stored")]
        [InlineData("reversed")]
        [InlineData("shuffled")]
        public void ClassifyCells_EnvelopeBuildLosesAClosedRoomForOneFaceOrder_BothRoomsAreInterior(string order)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            Point3D ToPoint(string text)
            {
                double[] values = text.Trim().Split(' ').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                return new Point3D(values[0], values[1], values[2]);
            }

            List<(int Room, Face3D Face3D)> faces = TwoRooms.Select(x => (x.Room, TestGeometry.CreatePlanarFace(x.Points.Split(',').Select(ToPoint).ToArray()))).ToList();
            Point3D[] centres = { new Point3D(34.8699, 7.7669, -0.3135), new Point3D(29.871, 5.031, -0.2213) };
            List<SolverCell> cells = centres.Select((x, i) => new SolverCell(i, 50, x, new Shell(faces.Where(y => y.Room == i).Select(y => y.Face3D)))).ToList();
            List<Face3D> face3Ds = faces.ConvertAll(x => x.Face3D);
            if (order == "reversed")
            {
                face3Ds.Reverse();
            }
            else if (order == "shuffled")
            {
                System.Random random = new System.Random(41);
                face3Ds = face3Ds.OrderBy(x => random.Next()).ToList();
            }

            OcctBuildOptions options = new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };
            Assert.All(cells, x => Assert.True(CellClassifier.IsClosed(x.Shell, options)));

            // Act
            IReadOnlyList<CellRole> roles = CellClassifier.ClassifyCells(cells, face3Ds, 0.05, options);

            // Assert
            Assert.Equal(new[] { CellRole.Interior, CellRole.Interior }, roles);
        }

        [SkippableFact]
        public void ClassifyCells_ClosedShellAwayFromItsCentre_StaysExterior()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange - the second cell has a closed shell, but its centre lies outside it and outside the building.
            Shell shell = new Shell(PartitionedBox(2.0).Take(6));
            List<SolverCell> cells = new List<SolverCell>
            {
                new SolverCell(0, volume: 48, center: new Point3D(1, 2, 1.5), shell: null),
                new SolverCell(1, volume: 48, center: new Point3D(9, 2, 1.5), shell: shell),
                new SolverCell(2, volume: 48, center: null, shell: shell),
            };

            // Act
            IReadOnlyList<CellRole> roles = CellClassifier.ClassifyCells(cells, PartitionedBox(2.0), 0.05, new OcctBuildOptions());

            // Assert
            Assert.Equal(new[] { CellRole.Interior, CellRole.Exterior, CellRole.Unknown }, roles);
        }

        [SkippableFact]
        public void ClassifyCells_FlatFixtureRawPath_All22RoomsClassifyInterior()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, "whole-level-flat.sam");
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);

            // Arrange - solve via the analytical entry point (the same one the pinned golden master uses),
            // so bucket/weight/maxExtend are the fixture's own derived values, not solver defaults.
            List<Panel> panels = LoadPanels(path);
            Assert.NotEmpty(panels);
            List<Panel> solved = panels.Solve3D(out List<Point3D> nakedPoint3Ds, out List<string> diagnostics);
            Assert.NotNull(solved);
            Assert.Empty(nakedPoint3Ds);

            List<Face3D> face3Ds = solved
                .Where(x => x != null && x.PanelType != PanelType.Air)
                .Select(x => x.GetFace3D())
                .Where(x => x != null && x.IsValid())
                .ToList();

            // Act - independently decode the solved panels into a cell complex (matching
            // GoldenMasterIntegrationTests.CaptureSignature's own re-decode), then classify.
            OcctBuildOptions options = new OcctBuildOptions
            {
                AvoidInternalShapes = false,
                SewBeforeBuild = true,
                SewingTolerance = 0.01
            };

            GeometryCreate.Shells(face3Ds, out OcctCellComplexResult result, options);
            List<SolverCell> cells;
            try
            {
                Assert.NotNull(result);
                Assert.True(result.NativeAvailable);
                Assert.Equal(22, result.Cells.Count);
                cells = result.Cells.Select((x, idx) => new SolverCell(idx, x.Volume, x.Center, x.Shell)).ToList();
            }
            finally
            {
                result.Dispose();
            }

            IReadOnlyList<CellRole> roles = CellClassifier.ClassifyCells(cells, face3Ds, minCellVolume: 0.05, options);

            // Assert - every real room in this golden-master fixture is a genuine, fully-enclosed space.
            Assert.Equal(22, roles.Count);
            Assert.All(roles, x => Assert.Equal(CellRole.Interior, x));
        }
    }
}
