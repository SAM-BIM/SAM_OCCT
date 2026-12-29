// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Recovery = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// A room face can be cut into a piece smaller than Tolerance.MacroDistance m2. Dropping it leaves a hole.
    /// </summary>
    public class RoomSmallPieceIntegrationTests
    {
        private static Panel Surface(PanelType type, params Point3D[] points)
        {
            return Analytical.Create.Panel((Construction)null, type, new Face3D(new Polygon3D(points)));
        }

        // Room skins over x 0..4: floor at 10 m, ceiling at top(x), walls on y0 and y1.
        private static IEnumerable<Panel> Room(double y0, double y1, Func<double, double> top)
        {
            Point3D F(double x, double y) => new Point3D(x, y, 10);
            Point3D C(double x, double y) => new Point3D(x, y, top(x));
            yield return Surface(PanelType.FloorExposed, F(0, y0), F(0, y1), F(4, y1), F(4, y0));
            yield return Surface(PanelType.Roof, C(0, y0), C(4, y0), C(4, y1), C(0, y1));
            yield return Surface(PanelType.WallExternal, F(0, y0), F(4, y0), C(4, y0), C(0, y0));
            yield return Surface(PanelType.WallExternal, F(4, y1), F(0, y1), C(0, y1), C(4, y1));
            yield return Surface(PanelType.WallExternal, F(0, y1), F(0, y0), C(0, y0), C(0, y1));
            yield return Surface(PanelType.WallExternal, F(4, y0), F(4, y1), C(4, y1), C(4, y0));
        }

        [SkippableFact]
        public void RecoverRoomSkins_RoofJustBelowCeiling_KeepsTheSmallTriangleUnmoved()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: the roof starts 10 mm below the flat ceiling beside it, which leaves a 0.0005 m2 wall triangle.
            double Top(double x) => 12.99 + .1 * x;
            var panels = Room(0, 3, x => 13).Concat(Room(3.2, 6, Top)).ToList();

            // Act
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);

            // Assert
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            var spaces = cluster.GetSpaces();
            Assert.Equal(2, spaces.Count);
            Assert.All(spaces, s => Assert.True(cluster.Shell(s).IsClosed(Tolerance.Distance)));
            Assert.Contains(cluster.GetPanels(), p => p.GetFace3D().GetArea() < Tolerance.MacroDistance);
            foreach (var panel in cluster.GetPanels())
            {
                var points = ((ISegmentable3D)panel.GetFace3D().GetExternalEdge3D()).GetPoints();
                Assert.All(points, p => Assert.True(System.Math.Abs(p.Z - 10) < 1e-6 || System.Math.Abs(p.Z - 13) < 1e-6 ||
                    System.Math.Abs(p.Z - Top(p.X)) < 1e-6, $"moved corner {p.X}, {p.Y}, {p.Z}"));
            }
        }

        [SkippableFact]
        public void RecoverRoomSkins_CeilingsWithinTolerance_ClosesRoomsOnOneLevelWithoutStrip()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: 0.1 mm between the ceilings leaves a 0.0004 m2 wall strip.
            var panels = Room(0, 3, x => 13).Concat(Room(3.2, 6, x => 13.0001)).ToList();

            // Act
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);

            // Assert
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            var spaces = cluster.GetSpaces();
            Assert.Equal(2, spaces.Count);
            Assert.All(spaces, s => Assert.True(cluster.Shell(s).IsClosed(Tolerance.Distance)));
            Assert.Equal(11, cluster.GetPanels().Count);
            Assert.All(cluster.GetPanels().SelectMany(p => ((ISegmentable3D)p.GetFace3D().GetExternalEdge3D()).GetPoints()),
                p => Assert.True(System.Math.Abs(p.Z - 10) < 1e-6 || System.Math.Abs(p.Z - 13) < 1e-6, $"corner at {p.Z}"));
            Assert.Contains(diagnostics.All, d => d.Message.Contains("aligned to close the rooms"));
        }

        [SkippableFact]
        public void SolveAligned_CeilingsWithinToleranceAndLevelsToMerge_MergesTheAlignedRooms()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: the third ceiling is 60 mm higher, so the bucket has a level to merge after the alignment.
            var panels = Room(0, 3, x => 13).Concat(Room(3.2, 6, x => 13.0001)).Concat(Room(6.2, 9, x => 13.06)).ToList();

            // Act
            var result = RoomWorkflow.SolveAligned(panels, RoomMethod.RoomSkins, 0, false, null, .21);

            // Assert
            Assert.True(result.Cluster != null, result.Failure);
            Assert.True(result.Alignment?.Contains("Merged levels") == true, string.Join(" ", result.Warnings));
            Assert.Equal(3, result.Cluster.GetSpaces().Count);
            Assert.All(result.Cluster.GetSpaces(), s => Assert.True(result.Cluster.Shell(s).IsClosed(Tolerance.Distance)));
            // The merge builds the rooms again. The alignment that lets them close must still be reported, once.
            AssertAlignmentReported(result);
        }

        [SkippableFact]
        public void SolveAligned_CeilingsWithinToleranceAndStoreyAlignment_ReportsTheAlignmentOnce()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: the third room is 3.06 m high and the storey alignment lowers it to 3 m.
            var panels = Room(0, 3, x => 13).Concat(Room(3.2, 6, x => 13.0001)).Concat(Room(6.2, 9, x => 13.06)).ToList();

            // Act
            var result = RoomWorkflow.SolveAligned(panels, RoomMethod.RoomSkins, 0, false, "Storey 1 0.1 0 3 0:3.06");

            // Assert
            Assert.True(result.Alignment?.StartsWith("Aligned Storey", StringComparison.Ordinal) == true, string.Join(" ", result.Warnings));
            AssertAlignmentReported(result);
        }

        [SkippableFact]
        public void SolveAligned_SmallPiecesInRoomsWithSplitWall_ReportsTheAlignmentOnce()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: two panels on one wall take the rooms off the six-face route.
            var panels = Room(0, 3, x => 13).Concat(Room(3.2, 6, x => 13.0001)).Concat(Room(6.2, 9, x => 13.06)).ToList();
            panels.RemoveAt(4);
            panels.Add(Surface(PanelType.WallExternal, new Point3D(0, 3, 10), new Point3D(0, 1.5, 10), new Point3D(0, 1.5, 13), new Point3D(0, 3, 13)));
            panels.Add(Surface(PanelType.WallExternal, new Point3D(0, 1.5, 10), new Point3D(0, 0, 10), new Point3D(0, 0, 13), new Point3D(0, 1.5, 13)));

            // Act
            var result = RoomWorkflow.SolveAligned(panels, RoomMethod.RoomSkins, 0, false, null, .21);

            // Assert
            Assert.True(result.Alignment?.Contains("Merged levels") == true, string.Join(" ", result.Warnings));
            AssertAlignmentReported(result);
        }

        [SkippableFact]
        public void SolveAligned_LevelsToMergeWithoutSmallPieces_ReportsNoAlignment()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            var panels = Room(0, 3, x => 13).Concat(Room(3.2, 6, x => 13)).Concat(Room(6.2, 9, x => 13.06)).ToList();

            // Act
            var result = RoomWorkflow.SolveAligned(panels, RoomMethod.RoomSkins, 0, false, null, .21);

            // Assert
            Assert.True(result.Alignment?.Contains("Merged levels") == true, string.Join(" ", result.Warnings));
            Assert.DoesNotContain(result.Recovery.All, d => d.Message.Contains("aligned to close the rooms"));
            Assert.False(((SkinDiagnostics)result.Recovery).SmallPiecesAligned);
        }

        private static void AssertAlignmentReported(RoomWorkflow result)
        {
            var warning = Assert.Single(result.Recovery.All, d => d.Message.Contains("aligned to close the rooms"));
            Assert.Equal(OcctDiagnosticSeverity.Warning, warning.Severity);
            Assert.EndsWith("Largest corner movement 0.1 mm.", warning.Message);
            Assert.True(((SkinDiagnostics)result.Recovery).SmallPiecesAligned);
        }

        [SkippableTheory]
        [InlineData(SolverParameter.MaxExtend, 0d)]
        [InlineData(SolverParameter.Weight, 1d)]
        public void SolveAligned_AlignedCeilingStampedToStay_DoesNotMoveInTheMerge(SolverParameter stamp, double value)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange: the alignment moves the stamped ceiling by 0.1 mm. Two larger ceilings are 60 mm higher.
            var stamped = Room(3.2, 6, x => 13.0001).ToList();
            foreach (var panel in stamped.Where(p => p.PanelType != PanelType.WallExternal))
                panel.SetValue(stamp, value);
            var panels = Room(0, 3, x => 13).Concat(stamped).Concat(Room(6.2, 11, x => 13.06)).Concat(Room(11.2, 16, x => 13.06)).ToList();

            // Act
            var result = RoomWorkflow.SolveAligned(panels, RoomMethod.RoomSkins, 0, false, null, .21);

            // Assert
            Assert.True(result.Alignment?.Contains("Merged levels") == true, string.Join(" ", result.Warnings));
            var space = Assert.Single(result.Cluster.GetSpaces(new Point3D(2, 4.5, 11.5), false));
            double top = result.Cluster.Shell(space).Face3Ds.SelectMany(f => ((ISegmentable3D)f.GetExternalEdge3D()).GetPoints()).Max(p => p.Z);
            Assert.True(System.Math.Abs(top - 13) < .00011, $"ceiling at {top}");
        }
    }
}
