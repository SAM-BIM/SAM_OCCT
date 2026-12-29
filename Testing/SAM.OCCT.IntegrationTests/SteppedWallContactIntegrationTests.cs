// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// A managed solve keeps every drawn room beside a wall that Clean3D joined from two walls of different height
    /// (<see cref="SteppedWallContact"/>). The drawn rooms are the cells of the default route, which builds the panels as drawn.
    /// Native-gated.
    /// </summary>
    public class SteppedWallContactIntegrationTests
    {
        private static readonly string FixturesDirectory = Path.Combine(System.AppContext.BaseDirectory, "Fixtures");

        [SkippableTheory]
        [InlineData(0.0, false)]
        [InlineData(0.21, false)]
        [InlineData(0.0, true)]
        public void Solve3D_TwoLevelTiltedManaged_KeepsEveryDrawnRoom(double bucketBetweenLevels, bool reversed)
        {
            // Arrange
            List<Panel> panels = Load("two-level-tilted.sam");
            List<SolverCell> drawn = Rooms(panels, false, 0);
            if (reversed)
            {
                panels.Reverse();
            }

            // Act
            List<SolverCell> solved = Rooms(panels, true, bucketBetweenLevels);

            // Assert: one solved room holds the centre of each drawn room, and there is no other room.
            Assert.Equal(44, drawn.Count);
            Assert.Equal(drawn.Count, solved.Count);
            Assert.All(drawn, x => Assert.Single(solved, y => y.Shell.Inside(x.Center)));
            Assert.Equal(drawn.Count, drawn.Select(x => solved.FindIndex(y => y.Shell.Inside(x.Center))).Distinct().Count());
        }

        [SkippableFact]
        public void Solve3D_RevitHomeManaged_WallDrawnShortOfItsFloorMakesNoRoom()
        {
            // Arrange: a stepped wall of this model ends 0.2 m above the floor in the drawing. Closing that gap would invent rooms.
            List<Panel> panels = Load("Revit-home-panels.sam");

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);

            // Assert
            Assert.Equal(7, report.Cells.Count);
            Assert.DoesNotContain(report.ExtendRecords, x => x.TargetKind == SteppedWallContact.TargetKind);
        }

        [SkippableTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Spaces_TowersManaged_RoomsBesideTheSteppedWallStaySeparate(bool reversed)
        {
            // Arrange: without the stepped wall's low stretches two drawn rooms of about 75 and 61 m3 are one, and the spaces are refused.
            List<Panel> panels = Load("whole-level-towers.sam");
            if (reversed)
            {
                panels.Reverse();
            }

            // Act
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: true);
            AdjacencyCluster cluster = SAM.Analytical.OCCT.Solver.Create.Spaces(panels, out _, forceManagedPipeline: true);

            // Assert
            Assert.Equal(30, report.Cells.Count);
            Assert.Equal(0, report.Signature.ConformingFreeEdgeCount);
            Assert.DoesNotContain(report.Diagnostics.All, x => x.Code == DiagnosticCode.DrawnVolumesMerged);
            Assert.Contains(report.ExtendRecords, x => x.TargetKind == SteppedWallContact.TargetKind);
            Assert.Equal(30, cluster?.GetSpaces()?.Count);
        }

        [SkippableTheory]
        [InlineData(8)]  // 0 rooms, 28 and 27 before: one room whose corners differ by 1.7 mm made the whole model count as open
        [InlineData(12)]
        [InlineData(15)]
        public void Solve3D_TowersManagedTilted_KeepsTheRoomsOfTheUprightModel(double degrees)
        {
            // Arrange: turned about the Y axis
            List<Panel> panels = Load("whole-level-towers.sam");
            Transform3D tilt = Transform3D.GetRotation(new Point3D(1, -12, 0), Vector3D.WorldY, degrees * System.Math.PI / 180);
            panels.ForEach(x => x.Transform(tilt));

            // Act
            List<SolverCell> rooms = Rooms(panels, true, 0);

            // Assert
            Assert.Equal(30, rooms.Count);
            Assert.Equal(9465.8, rooms.Sum(x => x.Volume), 0);
        }

        [SkippableTheory]
        [InlineData(0.0, 9465.8)]
        [InlineData(0.21, 9569.7)]
        public void Solve3D_TowersManagedTiltedAboutTheOrigin_RebuildWithFewerRoomsIsNotTaken(double bucketBetweenLevels, double volume)
        {
            // Arrange: in this pose the consolidation rebuild has 29 rooms, one of 617.7 m3 fewer than the 30 already resolved closed.
            List<Panel> panels = Load("whole-level-towers.sam");
            Transform3D tilt = Transform3D.GetRotation(Point3D.Zero, Vector3D.WorldY, 4.2 * System.Math.PI / 180);
            panels.ForEach(x => x.Transform(tilt));

            // Act
            List<SolverCell> rooms = Rooms(panels, true, bucketBetweenLevels);

            // Assert
            Assert.Equal(30, rooms.Count);
            Assert.Equal(volume, rooms.Sum(x => x.Volume), 0);
        }

        private static List<SolverCell> Rooms(List<Panel> panels, bool managed, double bucketBetweenLevels)
        {
            panels.Solve3D(out _, out _, out _, out Solve3DReport report, forceManagedPipeline: managed, bucketBetweenLevels: bucketBetweenLevels);
            return report.Cells.ToList();
        }

        private static List<Panel> Load(string fixture)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            string path = Path.Combine(FixturesDirectory, fixture);
            Skip.IfNot(File.Exists(path), "Fixture not found: " + path);
            return SAM.Core.Convert.ToSAM(path)
                .SelectMany(x => x is AdjacencyCluster cluster ? cluster.GetPanels() : x is AnalyticalModel model ? model.GetPanels() : x is Panel panel ? new List<Panel> { panel } : new List<Panel>())
                .Where(x => x?.GetFace3D()?.IsValid() == true && x.PanelType != PanelType.Air)
                .ToList();
        }
    }
}
