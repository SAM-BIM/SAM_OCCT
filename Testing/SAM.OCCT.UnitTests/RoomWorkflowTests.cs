// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors


using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Analytical.Solver;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    /// <summary>
    /// RoomWorkflow routing, retries and validation with managed stand-ins for the native solvers.
    /// Native behaviour is covered by the RoomWorkflow cases in DeclaredPanelRecoveryTests.
    /// </summary>
    public class RoomWorkflowTests
    {
        // ── Fixtures ───────────────────────────────────────────────────────────

        private sealed class FakeSolvers : RoomSolvers
        {
            internal Func<List<Panel>, AdjacencyCluster> OnSkins, OnStandard;
            internal Func<bool, AdjacencyCluster> OnBuild;
            internal bool MissingEdgeSupport;
            internal readonly List<string> Calls = new List<string>();

            internal override AdjacencyCluster RoomSkins(List<Panel> panels, out SolverDiagnostics report)
            {
                Calls.Add("skins");
                report = new SkinDiagnostics { MissingEdgeSupport = MissingEdgeSupport };
                return OnSkins?.Invoke(panels);
            }

            internal override AdjacencyCluster Declared(List<Panel> panels, out SolverDiagnostics report)
            {
                Calls.Add("declared");
                report = new SolverDiagnostics();
                return null;
            }

            internal override AdjacencyCluster Standard(List<Panel> panels, out string failure)
            {
                Calls.Add("standard");
                failure = null;
                return OnStandard?.Invoke(panels);
            }

            internal override AdjacencyCluster Build(List<Panel> panels, bool extend, bool snap, List<string> warnings,
                out string failure, out SolverDiagnostics recovery)
            {
                Calls.Add(!extend ? "build" : snap ? "build:snap" : "build:extend");
                failure = null;
                recovery = null;
                return OnBuild?.Invoke(snap);
            }
        }

        private static Face3D Quad(params (double x, double y, double z)[] points) =>
            new Face3D(new Polygon3D(points.Select(p => new Point3D(p.x, p.y, p.z)).ToList()));

        /// <summary>Box rooms 3 m deep and high along x. Boxes that touch share one wall panel.</summary>
        private static AdjacencyCluster Rooms((double x0, double x1)[] boxes, bool openFirst = false, Point3D lastLocation = null)
        {
            var cluster = new AdjacencyCluster();
            var walls = new Dictionary<double, Panel>();
            for (int i = 0; i < boxes.Length; i++)
            {
                var (x0, x1) = boxes[i];
                var location = i == boxes.Length - 1 && lastLocation != null ? lastLocation : new Point3D((x0 + x1) / 2, 1.5, 1.5);
                var space = new Space($"Room {i}", location);
                cluster.AddObject(space);
                var faces = new List<(PanelType type, Face3D face, double? x)>
                {
                    (PanelType.Floor, Quad((x0, 0, 0), (x1, 0, 0), (x1, 3, 0), (x0, 3, 0)), null),
                    (PanelType.Wall, Quad((x0, 0, 0), (x1, 0, 0), (x1, 0, 3), (x0, 0, 3)), null),
                    (PanelType.Wall, Quad((x0, 3, 0), (x1, 3, 0), (x1, 3, 3), (x0, 3, 3)), null),
                    (PanelType.Wall, Quad((x0, 0, 0), (x0, 3, 0), (x0, 3, 3), (x0, 0, 3)), x0),
                    (PanelType.Wall, Quad((x1, 0, 0), (x1, 3, 0), (x1, 3, 3), (x1, 0, 3)), x1),
                };
                if (!(openFirst && i == 0))
                    faces.Add((PanelType.Roof, Quad((x0, 0, 3), (x1, 0, 3), (x1, 3, 3), (x0, 3, 3)), null));
                foreach (var (type, face, x) in faces)
                {
                    if (!x.HasValue || !walls.TryGetValue(x.Value, out var panel))
                    {
                        panel = Analytical.Create.Panel(new Construction("Test"), type, face);
                        cluster.AddObject(panel);
                        if (x.HasValue) walls[x.Value] = panel;
                    }
                    cluster.AddRelation(space, panel);
                }
            }
            return cluster;
        }

        private static AdjacencyCluster TwoAdjacentRooms() => Rooms(new[] { (0.0, 3.0), (3.0, 6.0) });

        private static AdjacencyCluster TwoSeparateRooms() => Rooms(new[] { (0.0, 3.0), (3.2, 6.2) });

        private static List<Panel> Inputs(int count = 4, bool physical = false, bool stamped = false, bool bucketOnly = false, bool air = false)
        {
            var result = new List<Panel>();
            for (int i = 0; i < count; i++)
            {
                var face = Quad((i, 0, 0), (i, 3, 0), (i, 3, 3));
                var panel = Analytical.Create.Panel(new Construction("Test"), air && i == 0 ? PanelType.Air : PanelType.Wall, face);
                if (physical) Assert.True(panel.SetValue(PanelSourceParameter.PhysicalThickness, .2));
                if (stamped || bucketOnly) Assert.True(panel.SetValue(SolverParameter.BucketSize, .3));
                if (stamped)
                {
                    Assert.True(panel.SetValue(SolverParameter.Weight, 1.0));
                    Assert.True(panel.SetValue(SolverParameter.MaxExtend, .4));
                }
                result.Add(panel);
            }
            return result;
        }

        // ── Input refusal ──────────────────────────────────────────────────────

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(7, 0)]
        [InlineData(0, -1)]
        public void Solve_UnknownSettings_RefusesBeforeSolving(int method, int count)
        {
            var result = RoomWorkflow.Solve(null, (RoomMethod)method, count);
            Assert.Null(result.Cluster);
            Assert.Contains("workflow", result.Failure);
        }

        [Fact]
        public void Solve_DuplicatePanelIds_RefusesBeforeNativeBuild()
        {
            var face = new Face3D(new Polygon3D(new[] { new Point3D(0,0,0), new Point3D(0,3,0), new Point3D(0,3,3) }));
            var panel = Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, face);
            var result = RoomWorkflow.Solve(Enumerable.Repeat(panel, 4));
            Assert.Null(result.Cluster);
            Assert.Contains(panel.Guid.ToString(), result.Failure);
        }

        // ── Auto routing ───────────────────────────────────────────────────────

        [Fact]
        public void Solve_AutoPhysicalPanels_SnapsAndBuildsConstruction()
        {
            var solvers = new FakeSolvers { OnBuild = snap => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(physical: true), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.Construction, result.Method);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(1, result.SharedWalls);
            Assert.Equal(new[] { "build:snap" }, solvers.Calls);
        }

        [Fact]
        public void Solve_AutoStampedRoomSkins_PrefersRoomSkinsOverPrepared()
        {
            var solvers = new FakeSolvers { OnSkins = panels => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(stamped: true), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.RoomSkins, result.Method);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "skins" }, solvers.Calls);
        }

        [Fact]
        public void Solve_AutoStampedBoundariesWithoutSkins_BuildsPrepared()
        {
            var solvers = new FakeSolvers { OnBuild = snap => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(stamped: true), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.Prepared, result.Method);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "skins", "build" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.StartsWith("Room skins refused"));
        }

        [Fact]
        public void Solve_AutoStampedUnpairedSkins_WithholdsRoomsSharingNothing()
        {
            var solvers = new FakeSolvers { OnBuild = snap => TwoSeparateRooms() };
            var result = RoomWorkflow.Solve(Inputs(stamped: true), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.Prepared, result.Method);
            Assert.Null(result.Cluster);
            Assert.Equal(2, result.RoomCount);
            Assert.Contains("share no wall or slab", result.Failure);
        }

        [Fact]
        public void Solve_ManualPreparedSeparateRooms_PublishesCluster()
        {
            var solvers = new FakeSolvers { OnBuild = snap => TwoSeparateRooms() };
            var result = RoomWorkflow.Solve(Inputs(), RoomMethod.Prepared, 0, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(0, result.SharedWalls);
        }

        [Fact]
        public void Solve_AutoStampedWithAir_BuildsPreparedWithoutSkinCheck()
        {
            var solvers = new FakeSolvers { OnBuild = snap => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(stamped: true, air: true), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.Prepared, result.Method);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "build" }, solvers.Calls);
        }

        [Fact]
        public void Solve_AutoStampedPreparedOpenShell_ExplainsStampsDoNotProveExtension()
        {
            var solvers = new FakeSolvers { OnBuild = snap => Rooms(new[] { (0.0, 3.0), (3.0, 6.0) }, openFirst: true) };
            var result = RoomWorkflow.Solve(Inputs(stamped: true), RoomMethod.Auto, 0, solvers);
            Assert.Null(result.Cluster);
            Assert.StartsWith("Open room", result.Failure);
            Assert.Contains("do not prove the boundaries were extended", result.Failure);
            Assert.Equal(new[] { "skins", "build" }, solvers.Calls);
        }

        [Fact]
        public void Solve_AutoSkinsWithoutEdgeSupport_FallsBackToStandard()
        {
            var solvers = new FakeSolvers { MissingEdgeSupport = true, OnStandard = panels => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.Standard, result.Method);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "skins", "standard", "standard" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.StartsWith("Room skins refused"));
        }

        [Fact]
        public void Solve_AutoSkinsWithoutEdgeSupportAndLocalBucket_DoesNotFallBack()
        {
            var solvers = new FakeSolvers { MissingEdgeSupport = true, OnStandard = panels => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(bucketOnly: true), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.RoomSkins, result.Method);
            Assert.Null(result.Cluster);
            Assert.Equal(new[] { "skins" }, solvers.Calls);
        }

        // ── Construction retry ─────────────────────────────────────────────────

        [Fact]
        public void Solve_AutoConstructionOpenShell_RetriesOnceWithoutSnapping()
        {
            var solvers = new FakeSolvers { OnBuild = snap => Rooms(new[] { (0.0, 3.0), (3.0, 6.0) }, openFirst: snap) };
            var result = RoomWorkflow.Solve(Inputs(physical: true), RoomMethod.Auto, 0, solvers);
            Assert.Equal(RoomMethod.Snapped, result.Method);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "build:snap", "build:extend" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.Contains("Retried without snapping"));
        }

        [Fact]
        public void Solve_AutoConstructionCountMismatch_DoesNotRetry()
        {
            var solvers = new FakeSolvers { OnBuild = snap => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(physical: true), RoomMethod.Auto, 3, solvers);
            Assert.Equal(RoomMethod.Construction, result.Method);
            Assert.Null(result.Cluster);
            Assert.StartsWith("Found 2 rooms. Expected 3.", result.Failure);
            Assert.Equal(new[] { "build:snap" }, solvers.Calls);
        }

        [Fact]
        public void Solve_ManualSnappedOpenShell_DoesNotRetry()
        {
            var solvers = new FakeSolvers { OnBuild = snap => Rooms(new[] { (0.0, 3.0), (3.0, 6.0) }, openFirst: true) };
            var result = RoomWorkflow.Solve(Inputs(physical: true), RoomMethod.Construction, 0, solvers);
            Assert.Null(result.Cluster);
            Assert.Equal(new[] { "build:snap" }, solvers.Calls);
        }

        // ── Standard order check ───────────────────────────────────────────────

        [Fact]
        public void Solve_StandardOrderSensitive_WithholdsCluster()
        {
            var input = Inputs();
            var solvers = new FakeSolvers
            {
                OnStandard = panels => panels[0].Guid == input[0].Guid ? TwoAdjacentRooms() : Rooms(new[] { (0.0, 6.0) })
            };
            var result = RoomWorkflow.Solve(input, RoomMethod.Standard, 0, solvers);
            Assert.Null(result.Cluster);
            Assert.StartsWith("Order-sensitive solve. Forward 2 rooms, reversed 1.", result.Failure);
        }

        [Fact]
        public void Solve_StandardAboveReverseLimit_SkipsReverseWithWarning()
        {
            var solvers = new FakeSolvers { OnStandard = panels => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(RoomWorkflow.ReverseLimit + 1), RoomMethod.Standard, 0, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "standard" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.StartsWith("Reverse verification skipped"));
        }

        // ── Validation ─────────────────────────────────────────────────────────

        [Fact]
        public void Solve_LocationInsideAnotherRoom_WithholdsCluster()
        {
            var overlap = Rooms(new[] { (0.0, 3.0), (2.0, 5.0) }, lastLocation: new Point3D(2.5, 1.5, 1.5));
            var solvers = new FakeSolvers { OnBuild = snap => overlap };
            var result = RoomWorkflow.Solve(Inputs(), RoomMethod.Prepared, 0, solvers);
            Assert.Null(result.Cluster);
            Assert.StartsWith("Ambiguous location", result.Failure);
        }

        [Fact]
        public void Solve_PanelWithoutRoom_WithholdsCluster()
        {
            var cluster = TwoAdjacentRooms();
            cluster.AddObject(Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, Quad((9, 0, 0), (9, 3, 0), (9, 3, 3))));
            var solvers = new FakeSolvers { OnBuild = snap => cluster };
            var result = RoomWorkflow.Solve(Inputs(), RoomMethod.Prepared, 0, solvers);
            Assert.Null(result.Cluster);
            Assert.Contains("must belong to one or two rooms", result.Failure);
        }

        // ── Trial gap closing ──────────────────────────────────────────────────

        private static Panel GapWall(double x, double z = 0) => Analytical.Create.Panel(new Construction("Test"), PanelType.Wall,
            Quad((x, 0, z), (x, 4, z), (x, 4, z + 3), (x, 0, z + 3)));

        private static Panel GapCap(double x, double end, double z) => Analytical.Create.Panel(new Construction("Test"), PanelType.Floor,
            Quad((x, 0, z), (x, 4, z), (end, 4, z), (end, 0, z)));

        /// <summary>Two room skins 0.5312 m apart: one supported 0.532 m trial gap.</summary>
        private static List<Panel> GapInputs() => new List<Panel> { GapWall(0), GapWall(.5312), GapCap(0, -2, 0), GapCap(0, -2, 3),
            GapCap(.5312, 2, 0), GapCap(.5312, 2, 3) };

        private static bool Closed(List<Panel> panels) => panels.Any(p => p.TryGetValue(SolverParameter.BucketSize, out double _));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Solve_CloseGapsAddsSharedWall_KeepsClosedResultOnlyWhenRequested(bool close)
        {
            var solvers = new FakeSolvers { OnSkins = panels => Closed(panels) ? TwoAdjacentRooms() : TwoSeparateRooms() };
            var input = GapInputs();
            var result = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, close, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(RoomMethod.RoomSkins, result.Method);
            Assert.Equal(close ? 1 : 0, result.SharedWalls);
            Assert.Equal(close ? new[] { "skins", "skins" } : new[] { "skins" }, solvers.Calls);
            Assert.Equal(close, result.Warnings.Any(w => w.StartsWith("Closed 1 trial gaps up to 0.532 m. Shared walls 0 to 1, 2 rooms unchanged.")));
            Assert.False(Closed(input));
        }

        [Fact]
        public void Solve_CloseGapsChangesRoomCount_KeepsOriginal()
        {
            var solvers = new FakeSolvers { OnSkins = panels => Closed(panels) ? Rooms(new[] { (0.0, 3.0) }) : TwoSeparateRooms() };
            var result = RoomWorkflow.Solve(GapInputs(), RoomMethod.Auto, 0, true, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(2, result.RoomCount);
            Assert.Contains(result.Warnings, w => w.StartsWith("Kept the original result") && w.Contains("1 rooms instead of 2"));
        }

        [Fact]
        public void Solve_CloseGapsClosedResultFails_KeepsOriginal()
        {
            var solvers = new FakeSolvers { OnSkins = panels => Closed(panels) ? null : TwoSeparateRooms() };
            var result = RoomWorkflow.Solve(GapInputs(), RoomMethod.Auto, 0, true, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(0, result.SharedWalls);
            Assert.Contains(result.Warnings, w => w.StartsWith("Kept the original result") && w.Contains("No reliable rooms"));
        }

        [Fact]
        public void Solve_CloseGapsOnlyClosedResultPasses_PublishesWithWarning()
        {
            var solvers = new FakeSolvers { OnSkins = panels => Closed(panels) ? TwoAdjacentRooms() : null };
            var result = RoomWorkflow.Solve(GapInputs(), RoomMethod.Auto, 0, true, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(1, result.SharedWalls);
            Assert.Contains(result.Warnings, w => w.Contains("Rooms pass only with these gaps closed"));
        }

        [Fact]
        public void Solve_CloseGapsWithoutTrials_ReportsAndKeepsResult()
        {
            var solvers = new FakeSolvers { OnSkins = panels => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(), RoomMethod.Auto, 0, true, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "skins" }, solvers.Calls);
            Assert.Contains("Gap closing: no gaps found.", result.Warnings);
        }

        [Fact]
        public void Solve_CloseGapsInvalidInput_DoesNotScan()
        {
            var result = RoomWorkflow.Solve(GapInputs().Take(3), RoomMethod.Auto, 0, true, new FakeSolvers());
            Assert.Null(result.Cluster);
            Assert.Empty(result.Warnings);
        }
    }
}
