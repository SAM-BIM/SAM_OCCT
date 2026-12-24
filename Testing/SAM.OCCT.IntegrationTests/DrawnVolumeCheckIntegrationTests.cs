// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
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

            // Assert: the count matches the drawn cells whose centre is in no managed cell. The partition cavity S-02 is kept, so it is not named.
            int lost = drawn.Cells.Count(x => x.Volume > 5 && !managed.Cells.Any(y => y.Shell.Inside(x.Center)));
            Assert.True(lost > 0, "The managed route kept every drawn room: choose another model for this test.");
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(managed.Diagnostics), x => x.Code == DiagnosticCode.DrawnVolumeMissing);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal(lost, diagnostic.Point3Ds.Count);
            Assert.Single(DrawnVolumes(managed.Diagnostics));
            Assert.Contains(managed.DiagnosticRecords, x => x.Text.Contains("DrawnVolumeMissing") && x.Diagnostic.Severity == DiagnosticSeverity.Warning);
            Assert.Contains(lines, x => x.Contains("DrawnVolumeMissing"));
        }

        [SkippableFact]
        public void Spaces_TowersForcedManaged_CreatesSpacesWithAWarningForTheLostRooms()
        {
            // Arrange
            List<Panel> panels = LoadPanels("whole-level-towers.sam");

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

        [SkippableFact]
        public void Run_PartitionMissingFromTheResult_WarnsThatTwoDrawnRoomsAreJoined()
        {
            // Arrange: two native 36 m3 rooms, and the one 72 m3 room that is left without their partition
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            List<SolverCell> Cells(params double[] walls)
            {
                Func<double, double, double, Point3D> pose = Pose(0, 0, 0, 0, 0);
                List<Face3D> faces = walls.Select(x => Face(pose, x, 0, 0, x, 6, 0, x, 6, 3, x, 0, 3)).ToList();
                faces.AddRange(new[] { Face(pose, 0, 0, 0, 4, 0, 0, 4, 0, 3, 0, 0, 3), Face(pose, 0, 6, 0, 4, 6, 0, 4, 6, 3, 0, 6, 3),
                    Face(pose, 0, 0, 0, 4, 0, 0, 4, 6, 0, 0, 6, 0), Face(pose, 0, 0, 3, 4, 0, 3, 4, 6, 3, 0, 6, 3) });
                SAM.Geometry.OCCT.Create.Shells(faces, out SAM.Geometry.OCCT.OcctCellComplexResult result, new OcctBuildOptions { AvoidInternalShapes = false });
                using (result)
                {
                    return result.Cells.Select((x, i) => new SolverCell(i, x.Volume, x.Center, x.Shell)).ToList();
                }
            }

            List<SolverCell> drawn = Cells(0, 2, 4);
            List<SolverCell> solved = Cells(0, 4);
            SolverDiagnostics diagnostics = new SolverDiagnostics();

            // Act
            DrawnVolumeCheck.Run(() => drawn, solved, 0.05, null, diagnostics);

            // Assert
            Assert.Equal(new[] { 36.0, 36.0 }, drawn.Select(x => System.Math.Round(x.Volume, 6)));
            Assert.Equal(72, Assert.Single(solved).Volume, 6);
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(diagnostics));
            Assert.Equal(DiagnosticCode.DrawnVolumesMerged, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal(2, diagnostic.Point3Ds.Count);
            Assert.Contains("one room of 72.0 m3", diagnostic.Message);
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

        /// <summary>Turns about the vertical, then tilts about the X axis, then moves.</summary>
        private static Func<double, double, double, Point3D> Pose(double turn, double tilt, double dx, double dy, double dz)
        {
            double a = turn * System.Math.PI / 180, b = tilt * System.Math.PI / 180;
            return (x, y, z) =>
            {
                double u = x * System.Math.Cos(a) - y * System.Math.Sin(a), v = x * System.Math.Sin(a) + y * System.Math.Cos(a);
                return new Point3D(dx + u, dy + v * System.Math.Cos(b) - z * System.Math.Sin(b), dz + v * System.Math.Sin(b) + z * System.Math.Cos(b));
            };
        }

        private static Face3D Face(Func<double, double, double, Point3D> pose, params double[] c)
        {
            return new Face3D(new Polygon3D(Enumerable.Range(0, c.Length / 3).Select(i => pose(c[3 * i], c[3 * i + 1], c[3 * i + 2])).ToList()));
        }

        [SkippableTheory]
        [InlineData(0, 0, 0)]
        [InlineData(2350, 0, 0)]
        [InlineData(10000, 0, 0)]
        [InlineData(-10000, 0, 0)]
        [InlineData(512345.6, 187654.3, 95.4)]
        public void Solve3D_RoomWithAShallowRoofFarFromTheOrigin_IsJudgedByItsVolume(double dx, double dy, double dz)
        {
            // Arrange: 10 x 4 m, a level floor and a roof that falls 10 mm
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            List<Face3D> Room(double height, double fall)
            {
                double low = height - fall;
                Func<double, double, double, Point3D> pose = Pose(0, 0, dx, dy, dz);
                return new List<Face3D>
                {
                    Face(pose, 0, 0, 0, 10, 0, 0, 10, 0, low, 0, 0, height), Face(pose, 10, 0, 0, 10, 4, 0, 10, 4, low, 10, 0, low),
                    Face(pose, 10, 4, 0, 0, 4, 0, 0, 4, height, 10, 4, low), Face(pose, 0, 4, 0, 0, 0, 0, 0, 0, height, 0, 4, height),
                    Face(pose, 0, 0, 0, 10, 0, 0, 10, 4, 0, 0, 4, 0), Face(pose, 0, 0, height, 10, 0, low, 10, 4, low, 0, 4, height)
                };
            }

            List<Panel> panels = Room(3, 0.01).Select((x, i) => SAM.Analytical.Create.Panel(null, i < 4 ? PanelType.Wall : i == 4 ? PanelType.Floor : PanelType.Roof, x)).ToList();
            panels.Solve3D(out _, out _, out _, out Solve3DReport drawn);
            DrawnVolumeCheck.Result Compare(params SolverCell[] solved) => DrawnVolumeCheck.Compare(drawn.Cells, solved, 0.05);

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport managed, forceManagedPipeline: true);
            DrawnVolumeCheck.Result most = Compare(new SolverCell(0, 96, null, new Shell(Room(2.4, 0))));
            DrawnVolumeCheck.Result little = Compare(new SolverCell(0, 24, null, new Shell(Room(0.6, 0))));

            // Assert: the native cell is kept; 80 % of it is a room, 20 % is not
            Assert.Equal(119.8, Assert.Single(drawn.Cells).Volume, 3);
            Assert.Equal(119.8, Assert.Single(managed.Cells).Volume, 3);
            Assert.Empty(DrawnVolumes(managed.Diagnostics));
            Assert.Empty(most.Missing.Concat(most.Ambiguous));
            Assert.InRange(Assert.Single(little.Missing).Kept, 0.17, 0.23);
            Assert.Single(Compare().Missing);
        }

        /// <summary>A 72 m3 room, a cavity and a 72 m3 room, 6 m deep and 3 m high. Partitions meet the cavity at the given places and
        /// divide its walls.</summary>
        private static List<Panel> Cavity(Func<double, double, double, Point3D> pose, double width, double bucketSize, double[] west, double[] east, double step = 0)
        {
            List<Panel> result = new List<Panel>();
            void Add(PanelType panelType, params double[] c)
            {
                Panel panel = SAM.Analytical.Create.Panel(null, panelType, Face(pose, c));
                panel.SetValue(SAM.Analytical.Solver.SolverParameter.BucketSize, bucketSize);
                result.Add(panel);
            }

            foreach ((double x0, double x1) in new[] { (-4, 0), (0, width), (width, width + 4) })
            {
                Add(PanelType.Wall, x0, 0, 0, x1, 0, 0, x1, 0, 3, x0, 0, 3);
                Add(PanelType.Wall, x0, 6, 0, x1, 6, 0, x1, 6, 3, x0, 6, 3);
                Add(PanelType.Floor, x0, 0, 0, x1, 0, 0, x1, 6, 0, x0, 6, 0);
                Add(PanelType.Roof, x0, 0, 3, x1, 0, 3, x1, 6, 3, x0, 6, 3);
            }

            foreach ((double x, double outer, double[] cuts) in new[] { (0, -4, west), (width, width + 4, east) })
            {
                Add(PanelType.Wall, outer, 0, 0, outer, 6, 0, outer, 6, 3, outer, 0, 3);
                double[] ends = new[] { 0.0 }.Concat(cuts).Concat(new[] { 6.0 }).ToArray();
                for (int i = 0; i + 1 < ends.Length; i++)
                {
                    double wall = x + (i % 2 == 1 ? step : 0);
                    Add(PanelType.Wall, wall, ends[i], 0, wall, ends[i + 1], 0, wall, ends[i + 1], 3, wall, ends[i], 3);
                    if (i > 0)
                    {
                        Add(PanelType.Wall, x, ends[i], 0, outer, ends[i], 0, outer, ends[i], 3, x, ends[i], 3);
                    }
                }
            }

            return result;
        }

        public static IEnumerable<object[]> DividedCavities()
        {
            double[] none = { }, half = { 3 }, thirds = { 2, 4 }, quarters = { 1.5, 3, 4.5 }, unequal = { 0.5, 2.1, 5.2 };
            yield return new object[] { "none", none, none, 0, 0, 0, 0, false };
            yield return new object[] { "right half", none, half, 0, 0, 0, 0, false };
            yield return new object[] { "right thirds", none, thirds, 0, 0, 0, 0, false }; // the reviewed case
            yield return new object[] { "right quarters", none, quarters, 0, 0, 0, 0, false };
            yield return new object[] { "right unequal", none, unequal, 0, 0, 0, 0, false };
            yield return new object[] { "left thirds", thirds, none, 0, 0, 0, 0, false };
            yield return new object[] { "left half, right quarters", half, quarters, 0, 0, 0, 0, false };
            yield return new object[] { "right thirds, reversed", none, thirds, 0, 0, 0, 0, true };
            yield return new object[] { "right thirds, turned", none, thirds, 30, 0, 0, 0, false };
            yield return new object[] { "right thirds, turned 90, reversed", none, thirds, 90, 0, 0, 0, true };
            yield return new object[] { "right thirds, tilted", none, thirds, 0, 20, 0, 0, false };
            yield return new object[] { "left thirds, turned and tilted, reversed", thirds, none, 30, 20, 0, 0, true };
            yield return new object[] { "right thirds, moved", none, thirds, 0, 0, -10000, 0, false };
            yield return new object[] { "right thirds, far", none, thirds, 0, 0, 512345.6, 0, false };
            yield return new object[] { "right thirds, 5 mm out of line, tilted", none, thirds, 0, 20, 0, 0.005, false };
        }

        [SkippableTheory]
        [MemberData(nameof(DividedCavities))]
        public void Solve3D_CavityClosedBetweenPartitions_IsConsolidatedNotMerged(string name, double[] west, double[] east, double turn, double tilt, double dx, double step, bool reversed)
        {
            // Arrange: 0.15 m wide, 0.2 m buckets
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            List<Panel> panels = Cavity(Pose(turn, tilt, dx, 0, 0), 0.15, 0.2, west, east, step);
            if (reversed)
            {
                panels.Reverse();
            }

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert: Stage A left one wall, every real room is there, and the 2.7 m3 cavity is the only volume that is named
            Assert.True(report.Cells.Count == west.Length + east.Length + 2, name);
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(report.Diagnostics));
            Assert.Equal(DiagnosticCode.DrawnVolumeConsolidated, diagnostic.Code);
            Assert.Equal(OcctDiagnosticSeverity.Info, diagnostic.Severity);
            Assert.Contains(": 2.7 m3 at ", diagnostic.Message);
            Assert.True(Assert.Single(diagnostic.Point3Ds).Distance(Pose(turn, tilt, dx, 0, 0)(0.075, 3, 1.5)) < 0.05);
        }

        [SkippableTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Solve3D_CavityJoinedInParts_KeepsEveryRoomAndNamesOnlyTheCavity(bool reversed)
        {
            // Arrange: partitions meet both walls of the cavity at the same places, so Stage A joins the cavity in parts. The parts must stay
            // in line, or two of the six 24 m3 rooms run into each other.
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            List<Panel> panels = Cavity(Pose(0, 0, 0, 0, 0), 0.15, 0.2, new double[] { 2, 4 }, new double[] { 2, 4 });
            if (reversed)
            {
                panels.Reverse();
            }

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            Assert.Equal(6, report.Cells.Count);
            SolverDiagnostic diagnostic = Assert.Single(DrawnVolumes(report.Diagnostics));
            Assert.Equal(DiagnosticCode.DrawnVolumeConsolidated, diagnostic.Code);
            Assert.Contains(": 2.7 m3 at ", diagnostic.Message);
        }

        [SkippableFact]
        public void Solve3D_CavityBetweenPartitionsThatSurvives_ReportsNothing()
        {
            // Arrange: 0.4 m wide, 0.3 m buckets
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            List<Panel> panels = Cavity(Pose(0, 0, 0, 0, 0), 0.4, 0.3, new double[] { }, new double[] { 2, 4 });

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            Assert.Equal(5, report.Cells.Count);
            Assert.Contains(report.Cells, x => System.Math.Abs(x.Volume - 7.2) < 0.01);
            Assert.Empty(DrawnVolumes(report.Diagnostics));
        }
    }
}
