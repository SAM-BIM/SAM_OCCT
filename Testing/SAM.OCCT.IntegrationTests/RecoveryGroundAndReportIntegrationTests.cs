// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Recovery = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// PR #105 review items R1-R3 through the real recovery paths: one SAM ground convention (z = 0 m datum via
    /// UpdatePanelTypes) for closed rooms, outlines and declared panels; excluded panels reported with the rooms above
    /// them; slivers reported and kept.
    /// </summary>
    public class RecoveryGroundAndReportIntegrationTests
    {
        private static Point3D P(double x, double y, double z) => new Point3D(x, y, z);

        /// <summary>An unlabelled box room 3 m deep with outward-facing skins.</summary>
        private static List<Panel> Box(double x0, double x1, double z0, double z1, Func<Point3D, Point3D> move = null, bool declared = false)
        {
            move = move ?? (p => p);
            Panel Make(PanelType type, params Point3D[] points)
            {
                var panel = Analytical.Create.Panel((Construction)null, type, new Face3D(new Polygon3D(points.Select(move).ToList())));
                if (declared)
                {
                    var set = new ParameterSet("Input");
                    set.Add("SurfacePosition", "AnalyticalBoundary");
                    panel.Add(set);
                }
                return panel;
            }

            return new List<Panel>
            {
                Make(PanelType.FloorExposed, P(x0, 0, z0), P(x0, 3, z0), P(x1, 3, z0), P(x1, 0, z0)),
                Make(PanelType.Roof, P(x0, 0, z1), P(x1, 0, z1), P(x1, 3, z1), P(x0, 3, z1)),
                Make(PanelType.WallExternal, P(x0, 0, z0), P(x1, 0, z0), P(x1, 0, z1), P(x0, 0, z1)),
                Make(PanelType.WallExternal, P(x1, 3, z0), P(x0, 3, z0), P(x0, 3, z1), P(x1, 3, z1)),
                Make(PanelType.WallExternal, P(x0, 3, z0), P(x0, 0, z0), P(x0, 0, z1), P(x0, 3, z1)),
                Make(PanelType.WallExternal, P(x1, 0, z0), P(x1, 3, z0), P(x1, 3, z1), P(x1, 0, z1)),
            };
        }

        private static AdjacencyCluster Recover(IEnumerable<Panel> panels, out SolverDiagnostics diagnostics)
        {
            var cluster = Recovery.RecoverRoomSkins(panels, out diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            return cluster;
        }

        private static int Count(AdjacencyCluster cluster, PanelType type) => cluster.GetPanels().Count(p => p.PanelType == type);

        private static string Ground(SolverDiagnostics diagnostics) =>
            Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoveryGround), d => d.Severity == OcctDiagnosticSeverity.Info).Message;

        // ── R1: ground ─────────────────────────────────────────────────────────

        [SkippableFact]
        public void RecoverRoomSkins_RoomsOnDatum_ClosedRoomPathGivesSlabOnGradeWithItsConstruction()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var cluster = Recover(Box(0, 4, 0, 3).Concat(Box(4.2, 8, 0, 3)), out var diagnostics);

            Assert.Contains(diagnostics.All, d => d.Message.StartsWith("Room skins.", StringComparison.Ordinal));
            Assert.Equal(2, Count(cluster, PanelType.SlabOnGrade));
            Assert.Equal(0, Count(cluster, PanelType.FloorExposed));
            Assert.Equal(1, Count(cluster, PanelType.WallInternal));
            Assert.Equal(6, Count(cluster, PanelType.WallExternal));
            var construction = Analytical.Query.DefaultConstruction(PanelType.SlabOnGrade);
            Assert.All(cluster.GetPanels().Where(p => p.PanelType == PanelType.SlabOnGrade), p => Assert.Equal(construction.Name, p.Construction?.Name));
            Assert.Contains("2 SlabOnGrade and 0 underground", Ground(diagnostics));
        }

        [SkippableFact]
        public void RecoverRoomSkinsAndDeclaredPanels_SameRoomOnDatum_ClassifyIdentically()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var skins = Recover(Box(0, 4, 0, 3), out _);
            var declared = Recovery.RecoverDeclaredPanels(Box(0, 4, 0, 3, declared: true), out var declaredDiagnostics);

            Assert.True(declared != null, string.Join(" ", declaredDiagnostics.All.Select(d => d.Message)));
            string Types(AdjacencyCluster c) => string.Join(",", c.GetPanels().Select(p => p.PanelType + ":" + p.Construction?.Name).OrderBy(x => x));
            Assert.Equal(Types(declared), Types(skins));
            Assert.Equal(1, Count(skins, PanelType.SlabOnGrade));
            Assert.Contains("1 SlabOnGrade", Ground(declaredDiagnostics));
        }

        [SkippableFact]
        public void RecoverRoomSkins_SplitLevelAtDatum_KeepsTheRaisedFloorExposed()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var cluster = Recover(Box(0, 4, 0, 3).Concat(Box(4.2, 8, .15, 3.15)), out var diagnostics);

            Assert.Equal(2, cluster.GetSpaces().Count);
            Assert.Equal(1, Count(cluster, PanelType.SlabOnGrade));
            var raised = Assert.Single(cluster.GetPanels(), p => p.PanelType == PanelType.FloorExposed);
            Assert.Equal(.15, raised.GetFace3D().GetCentroid().Z, 6);
            Assert.DoesNotContain(diagnostics.OfCode(DiagnosticCode.PanelRecoveryGround), d => d.Severity == OcctDiagnosticSeverity.Warning);
        }

        [SkippableFact]
        public void RecoverRoomSkins_RoomBelowDatum_UsesSamUndergroundTypes()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var cluster = Recover(Box(0, 4, -3, 0), out var diagnostics);

            Assert.Equal(1, Count(cluster, PanelType.UndergroundSlab));
            Assert.Equal(4, Count(cluster, PanelType.UndergroundWall));
            Assert.Equal(1, Count(cluster, PanelType.UndergroundCeiling));
            Assert.Contains("0 SlabOnGrade and 6 underground", Ground(diagnostics));
        }

        [SkippableFact]
        public void RecoverRoomSkins_ElevatedRoom_StaysExposedAndSaysNoGroundWasFound()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var cluster = Recover(Box(0, 4, 10, 13), out var diagnostics);

            Assert.Equal(1, Count(cluster, PanelType.FloorExposed));
            Assert.Equal(4, Count(cluster, PanelType.WallExternal));
            Assert.Contains("No panel lies on or below the datum", Ground(diagnostics));
        }

        [SkippableFact]
        public void RecoverRoomSkins_FloorFiveMillimetresAboveDatum_IsExposedAndWarns()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var cluster = Recover(Box(0, 4, .005, 3.005), out var diagnostics);

            Assert.Equal(1, Count(cluster, PanelType.FloorExposed));
            var warning = Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoveryGround), d => d.Severity == OcctDiagnosticSeverity.Warning);
            Assert.Contains("+5 mm", warning.Message);
        }

        [SkippableFact]
        public void RecoverRoomSkins_SlopedFloorTouchingDatum_IsNotAssumedToBeGround()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            double c = System.Math.Cos(.14), s = System.Math.Sin(.14);
            Point3D Tilt(Point3D p) => new Point3D(c * p.X + s * p.Z, p.Y, c * p.Z - s * p.X + 4 * s);

            var cluster = Recover(Box(0, 4, 0, 3, Tilt), out _);

            Assert.Equal(0, Count(cluster, PanelType.SlabOnGrade));
            var floor = Assert.Single(cluster.GetPanels(), p => p.PanelType == PanelType.FloorExposed);
            Assert.Equal(0, floor.GetFace3D().GetBoundingBox().Min.Z, 6);
        }

        // ── R2: excluded panels ────────────────────────────────────────────────

        [SkippableFact]
        public void RecoverRoomSkins_PodiumSlabUnderRoom_IsExcludedAndAssociated()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var podium = Analytical.Create.Panel((Construction)null, PanelType.Roof,
                new Face3D(new Polygon3D(new List<Point3D> { P(0, 0, 9.92), P(0, 3, 9.92), P(4, 3, 9.92), P(4, 0, 9.92) })));

            var cluster = Recover(Box(0, 4, 10, 13).Concat(Box(4.2, 8, 10, 13)).Concat(new[] { podium }), out var diagnostics);

            Assert.Equal(2, cluster.GetSpaces().Count);
            Assert.DoesNotContain(cluster.GetPanels(), p => p.Guid == podium.Guid);
            var line = Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoveryExcluded));
            Assert.Equal(OcctDiagnosticSeverity.Warning, line.Severity);
            Assert.Contains(podium.Guid.ToString(), line.Message);
            var above = Assert.Single(cluster.GetSpaces(), s => s.Location.X < 4.1);
            Assert.Contains($"{above.Guid} (12 m2, 0.08 m above)", line.Message);
            Assert.Contains("covering 100 %", line.Message);
            Assert.DoesNotContain("ambiguous", line.Message);
        }

        [SkippableFact]
        public void RecoverRoomSkins_DetachedRoofBesideRooms_IsExcludedWithNoRoomAbove()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var roof = Box(15, 20, 10, 13).Single(p => p.PanelType == PanelType.Roof);

            Recover(Box(0, 4, 10, 13).Concat(new[] { roof }), out var diagnostics);

            Assert.Contains("Rooms above: none.", Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoveryExcluded)).Message);
        }

        // ── R3: slivers ────────────────────────────────────────────────────────

        [SkippableFact]
        public void RecoverRoomSkins_FiveMillimetreLevelOffset_ReportsAndKeepsTheSliverWalls()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var cluster = Recover(Box(0, 4, 10, 13).Concat(Box(4.2, 8, 10.005, 13.005)), out var diagnostics);

            Assert.Equal(2, cluster.GetSpaces().Count);
            var slivers = diagnostics.OfCode(DiagnosticCode.PanelRecoverySliver).ToList();
            Assert.Equal(2, slivers.Count);
            Assert.All(slivers, d => Assert.Equal(OcctDiagnosticSeverity.Warning, d.Severity));
            Assert.All(slivers, d => Assert.Contains("5 mm wide and 3 m long", d.Message));
            foreach (var sliver in slivers)
                Assert.Contains(cluster.GetPanels(), p => sliver.Message.Contains(p.Guid.ToString()) && System.Math.Abs(p.GetFace3D().GetArea() - .015) < 1e-6);
        }

        [SkippableFact]
        public void RecoverRoomSkins_StepOf230Millimetres_HasNoSliverWarning()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            Recover(Box(0, 4, 10, 13).Concat(Box(4.2, 8, 10.23, 13.23)), out var diagnostics);

            Assert.Empty(diagnostics.OfCode(DiagnosticCode.PanelRecoverySliver));
        }
    }
}
