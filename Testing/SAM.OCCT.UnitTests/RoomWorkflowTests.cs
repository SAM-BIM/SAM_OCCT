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
            internal Func<List<Panel>, bool, AdjacencyCluster> OnBuildPanels;
            internal bool MissingEdgeSupport;
            internal readonly List<bool> ReverseUnions = new List<bool>();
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

            internal override AdjacencyCluster Standard(List<Panel> panels, out string failure, List<string> warnings, bool reverseUnion = false)
            {
                ReverseUnions.Add(reverseUnion);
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
                return OnBuildPanels != null ? OnBuildPanels(panels, snap) : OnBuild?.Invoke(snap);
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
        public void CoversHeight_TiltedUp_RejectsMissingTopOrBottomBeyondReach()
        {
            Face3D Cap(double x) => Quad((x, 0, 0), (x, 3, 0), (x, 3, 3), (x, 0, 3));
            var clean = new[] { Cap(10), Cap(16) };
            var up = new Vector3D(1, 0, 0);
            Assert.True(RoomSolvers.CoversHeight(clean, new[] { Cap(10.4), Cap(15.6) }, up, .4));
            Assert.False(RoomSolvers.CoversHeight(clean, new[] { Cap(10), Cap(14) }, up, .4));
            Assert.False(RoomSolvers.CoversHeight(clean, new[] { Cap(12), Cap(16) }, up, .4));
        }

        [Theory]
        [InlineData(-.1, null, "finite non-negative")]
        [InlineData(double.NaN, null, "finite non-negative")]
        [InlineData(double.PositiveInfinity, null, "finite non-negative")]
        [InlineData(.3, "Storey", "either")]
        [InlineData(.3, "Roof 3 3.01", "either")]
        public void SolveAligned_InvalidBucketBetweenLevels_PreservesOriginalRefusal(double bucket, string text, string reason)
        {
            var empty = new List<Panel>();
            var baseline = RoomWorkflow.SolveAligned(empty, RoomMethod.Auto, 0, false, null);
            var result = RoomWorkflow.SolveAligned(empty, RoomMethod.Auto, 0, false, text, bucket);
            Assert.Null(result.Cluster);
            Assert.Equal(baseline.Failure, result.Failure);
            Assert.Contains(result.Warnings, w => w.Contains("Skipped alignment") && w.Contains(reason));
        }

        [Theory]
        [InlineData("Storey", "0.000000:3.000000")]
        [InlineData("Storey 1 0.1 0 3.05 0:3", "Selected 2 rooms")]
        [InlineData("Storey 2 0.1 0 3.05 0:3 0:3", "Overlapping source pairs")]
        [InlineData("Storey 2 0.1 0 3.05 0:3.01", "Missing source pair")]
        public void StoreySelection_ReportsExactPairsBeforeMovement(string request, string reason)
        {
            var ac = TwoAdjacentRooms();
            var storey = new StoreyAlignment(ac.GetPanels(), request);
            var shells = ac.GetSpaces().Select(s => ac.Shell(s)).ToList();
            var error = Assert.Throws<InvalidOperationException>(() =>
                storey.Apply(shells, new List<List<Face3D>>(), new Dictionary<Face3D,int>()));
            Assert.Contains(reason, error.Message);
            Assert.All(shells, shell => Assert.Equal(27, shell.Volume(), 6));
        }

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
            Assert.Equal(new[] { false, true }, solvers.ReverseUnions);
            Assert.StartsWith("Order-sensitive solve. Forward 2 rooms, reversed 1.", result.Failure);
        }

        [Fact]
        public void Solve_StandardSameSortedVolumesButShiftedPartition_WithholdsCluster()
        {
            var input = Inputs();
            var solvers = new FakeSolvers
            {
                OnStandard = panels => panels[0].Guid == input[0].Guid
                    ? Rooms(new[] { (0.0, 2.5), (2.5, 6.0) })
                    : Rooms(new[] { (0.0, 3.5), (3.5, 6.0) })
            };
            var result = RoomWorkflow.Solve(input, RoomMethod.Standard, 0, solvers);
            Assert.Null(result.Cluster);
            Assert.StartsWith("Order-sensitive solve. Forward 2 rooms, reversed 2.", result.Failure);
        }

        [Fact]
        public void Solve_StandardSameVolumesButDifferentNeighbours_WithholdsCluster()
        {
            var input = Inputs();
            var solvers = new FakeSolvers
            {
                OnStandard = panels => panels[0].Guid == input[0].Guid
                    ? Rooms(new[] { (0.0, 3.0), (3.0, 6.0), (6.2, 9.2) })
                    : Rooms(new[] { (0.0, 3.0), (3.2, 6.2), (6.2, 9.2) })
            };
            var result = RoomWorkflow.Solve(input, RoomMethod.Standard, 0, solvers);
            Assert.Null(result.Cluster);
            Assert.StartsWith("Order-sensitive solve. Forward 3 rooms, reversed 3.", result.Failure);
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

        /// <summary>GapInputs with complete solver settings, as SolverProperties stamps room skins. Without wall buckets the
        /// two opposing walls carry only Weight and MaxExtend.</summary>
        private static List<Panel> StampedGapInputs(bool wallBuckets = true)
        {
            var panels = GapInputs();
            foreach (var panel in panels)
            {
                if (wallBuckets || panel.PanelType != PanelType.Wall) Assert.True(panel.SetValue(SolverParameter.BucketSize, .3));
                Assert.True(panel.SetValue(SolverParameter.Weight, 1.0));
                Assert.True(panel.SetValue(SolverParameter.MaxExtend, .4));
            }
            return panels;
        }

        private static bool Closed(List<Panel> panels) => panels.Any(p => p.TryGetValue(SolverParameter.BucketSize, out double b) && b > .5);

        private static AdjacencyCluster OneRoom() => Rooms(new[] { (0.0, 6.0) });

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Solve_CloseGapsAddsSharedWall_KeepsClosedResultOnlyWhenRequested(bool close)
        {
            // Arrange
            var solvers = new FakeSolvers { OnSkins = panels => Closed(panels) ? TwoAdjacentRooms() : TwoSeparateRooms() };
            var input = GapInputs();

            // Act
            var result = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, close, solvers);

            // Assert
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(RoomMethod.RoomSkins, result.Method);
            Assert.Equal("Check polygonal boundaries for closed individual rooms.", result.Reason);
            Assert.Equal(close ? 1 : 0, result.SharedWalls);
            Assert.Equal(close ? new[] { "skins", "skins" } : new[] { "skins" }, solvers.Calls);
            Assert.Equal(close, result.Warnings.Any(w => w.StartsWith("Applied 1 bucket trial up to 0.532 m on panel copies and solved again with RoomSkins. " +
                "Room count compared: 2 before and after. Shared walls 0 to 1. Room identity, volumes, topology and joint intent were not verified.")));
            Assert.DoesNotContain(result.Warnings, w => w.Contains("rooms unchanged") || w.Contains("Selected by user"));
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
        public void Solve_CloseGapsOnlyClosedResultPasses_PublishesWithoutClaimingComparison()
        {
            var solvers = new FakeSolvers { OnSkins = panels => Closed(panels) ? TwoAdjacentRooms() : null };
            var result = RoomWorkflow.Solve(GapInputs(), RoomMethod.Auto, 0, true, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(1, result.SharedWalls);
            Assert.Equal("Check polygonal boundaries for closed individual rooms.", result.Reason);
            var note = result.Warnings[0];
            Assert.StartsWith("Applied 1 bucket trial up to 0.532 m on panel copies and solved again with RoomSkins. The original solve failed: No reliable rooms.", note);
            Assert.Contains("No passing original to compare.", note);
            Assert.Contains("joint intent were not verified", note);
            Assert.DoesNotContain("unchanged", note);
            Assert.DoesNotContain("only with", note);
        }

        [Fact]
        public void Solve_CloseGapsWithoutTrials_ReportsCompleteScanAndKeepsResult()
        {
            var solvers = new FakeSolvers { OnSkins = panels => TwoAdjacentRooms() };
            var result = RoomWorkflow.Solve(Inputs(), RoomMethod.Auto, 0, true, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "skins" }, solvers.Calls);
            Assert.Contains("Gap closing: complete scan, no candidate gaps. Screened all 4 panels. 0 candidate pairs.", result.Warnings);
        }

        [Fact]
        public void Solve_CloseGapsIncompleteScreen_ReportsScopeAndAppliesNothing()
        {
            // Arrange: Prepared accepts Air, but the gap screen skips it, so the screen is incomplete.
            var input = GapInputs();
            input.Add(Analytical.Create.Panel(new Construction("Test"), PanelType.Air, Quad((-2, 0, 1), (-2, 4, 1), (-2, 4, 2), (-2, 0, 2))));
            var solvers = new FakeSolvers { OnBuild = snap => TwoSeparateRooms() };

            // Act
            var result = RoomWorkflow.Solve(input, RoomMethod.Prepared, 0, true, solvers);

            // Assert
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(new[] { "build" }, solvers.Calls);
            Assert.Contains("Gap closing not attempted. Screening incomplete: Screened 6 of 7 panels. Skipped 1 unsupported panels or failed projections. " +
                "No trials applied. An incomplete screen is not evidence that no gaps exist.", result.Warnings);
        }

        [Fact]
        public void Solve_CloseGapsInvalidInput_DoesNotScan()
        {
            var solvers = new FakeSolvers();
            var result = RoomWorkflow.Solve(GapInputs().Take(3), RoomMethod.Auto, 0, true, solvers);
            Assert.Null(result.Cluster);
            Assert.StartsWith("Connect at least four", result.Failure);
            Assert.Empty(solvers.Calls);
            Assert.StartsWith("Gap closing not attempted. The input was refused before solving.", Assert.Single(result.Warnings));
        }

        // ── Gap closing never cures a refusal ──────────────────────────────────

        [Theory]
        [InlineData("ambiguous", RoomMethod.Auto, "Ambiguous preparation stage.")]
        [InlineData("declared", RoomMethod.RoomSkins, "Use Declared to respect SurfacePosition.")]
        [InlineData("air", RoomMethod.RoomSkins, "Only Prepared accepts Air or internal loops.")]
        [InlineData("thin", RoomMethod.Snapped, "Construction requires physical thickness on every panel.")]
        public void Solve_CloseGapsOnRoutingRefusal_KeepsRefusalWithoutRetry(string kind, RoomMethod method, string refusal)
        {
            // Arrange: a solver that would accept anything, so any retry would publish rooms.
            var input = GapInputs();
            if (kind == "ambiguous" || kind == "thin") Assert.True(input[0].SetValue(PanelSourceParameter.PhysicalThickness, .2));
            if (kind == "declared")
            {
                var set = new global::SAM.Core.ParameterSet("Input");
                set.Add("SurfacePosition", "RoomSideSurface");
                input[0].Add(set);
            }
            if (kind == "air") input[5] = Analytical.Create.Panel(new Construction("Test"), PanelType.Air, input[5].GetFace3D());
            var solvers = new FakeSolvers { OnSkins = p => TwoAdjacentRooms(), OnStandard = p => TwoAdjacentRooms(), OnBuild = s => TwoAdjacentRooms() };

            // Act
            var open = RoomWorkflow.Solve(input, method, 0, false, solvers);
            var closed = RoomWorkflow.Solve(input, method, 0, true, solvers);

            // Assert
            Assert.Null(open.Cluster);
            Assert.StartsWith(refusal, open.Failure);
            Assert.Null(closed.Cluster);
            Assert.Equal(open.Failure, closed.Failure);
            Assert.Equal(method, closed.Method);
            Assert.Empty(solvers.Calls);
            Assert.StartsWith("Gap closing not attempted. The input was refused before solving.", Assert.Single(closed.Warnings));
            Assert.False(Closed(input));
        }

        // ── Gap-trial retry reuses the resolved method ─────────────────────────

        [Fact]
        public void Solve_CloseGapsCompletesStamps_DoesNotReclassifySource()
        {
            // Arrange: complete stamps except on the two opposing walls, so Auto routes the source as plain room skins.
            // The trial stamps complete the set, which re-routed would reach stamped skins and then a passing Prepared build.
            var input = StampedGapInputs(wallBuckets: false);
            var solvers = new FakeSolvers { OnSkins = p => null, OnBuild = s => TwoAdjacentRooms() };
            var open = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, false, new FakeSolvers());

            // Act
            var result = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, true, solvers);

            // Assert
            Assert.Null(result.Cluster);
            Assert.Equal(open.Failure, result.Failure);
            Assert.Equal(RoomMethod.RoomSkins, result.Method);
            Assert.Equal("Check polygonal boundaries for closed individual rooms.", result.Reason);
            Assert.Equal(new[] { "skins", "skins" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.StartsWith("Kept the original result. Applied 1 bucket trial up to 0.532 m on panel copies with RoomSkins"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Solve_CloseGapsAfterStandardFallback_RetriesStandardWithReverseCheck(bool consistent)
        {
            // Arrange: room skins lack edge support, so Auto falls back to Standard. The closed solve is
            // order-sensitive when not consistent.
            var input = GapInputs();
            var solvers = new FakeSolvers
            {
                MissingEdgeSupport = true,
                OnStandard = p => !Closed(p) ? TwoSeparateRooms() : consistent || p[0].Guid == input[0].Guid ? TwoAdjacentRooms() : OneRoom()
            };
            var original = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, false, new FakeSolvers { MissingEdgeSupport = true, OnStandard = p => TwoSeparateRooms() });

            // Act
            var result = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, true, solvers);

            // Assert
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(RoomMethod.Standard, result.Method);
            Assert.Equal(original.Reason, result.Reason);
            Assert.Equal("Edges do not support separate skins. Solve the partition network.", result.Reason);
            Assert.Equal(new[] { "skins", "standard", "standard", "standard", "standard" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.StartsWith("Room skins refused"));
            Assert.Equal(consistent ? 1 : 0, result.SharedWalls);
            if (consistent)
                Assert.StartsWith("Applied 1 bucket trial up to 0.532 m on panel copies and solved again with Standard. Room count compared: 2 before and after.", result.Warnings[0]);
            else
                Assert.Contains(result.Warnings, w => w.StartsWith("Kept the original result.") && w.Contains("Order-sensitive solve. Forward 2 rooms, reversed 1."));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Solve_CloseGapsAfterStampedPreparedFallback_KeepsSharedBoundaryGuard(bool pairs)
        {
            // Arrange: stamped skins refuse, the Prepared fallback builds rooms that share nothing and is withheld.
            var input = StampedGapInputs();
            var solvers = new FakeSolvers { OnBuildPanels = (p, snap) => Closed(p) && pairs ? TwoAdjacentRooms() : TwoSeparateRooms() };
            var open = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, false, new FakeSolvers { OnBuild = snap => TwoSeparateRooms() });

            // Act
            var result = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, true, solvers);

            // Assert
            Assert.Null(open.Cluster);
            Assert.StartsWith("2 rooms share no wall or slab.", open.Failure);
            Assert.Equal(RoomMethod.Prepared, result.Method);
            Assert.Equal(open.Reason, result.Reason);
            Assert.Equal("Stamped boundaries do not form separate room skins. Treated as prepared boundaries.", result.Reason);
            Assert.Equal(new[] { "skins", "build", "build" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.StartsWith("Room skins refused"));
            if (pairs)
            {
                Assert.True(result.Cluster != null, result.Failure);
                Assert.Equal(1, result.SharedWalls);
                Assert.StartsWith("Applied 1 bucket trial up to 0.532 m on panel copies and solved again with Prepared. " +
                    "The original solve failed: 2 rooms share no wall or slab.", result.Warnings[0]);
            }
            else
            {
                Assert.Null(result.Cluster);
                Assert.Equal(open.Failure, result.Failure);
                Assert.Contains(result.Warnings, w => w.StartsWith("Kept the original result.") && w.Contains("2 rooms share no wall or slab."));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Solve_CloseGapsAfterConstructionRetry_RetriesSnapped(bool accepted)
        {
            // Arrange: snapping opens a shell, the original panels build as Snapped. The closed Snapped build adds
            // a shared wall when accepted and merges the rooms otherwise.
            var input = GapInputs();
            foreach (var panel in input) Assert.True(panel.SetValue(PanelSourceParameter.PhysicalThickness, .2));
            var solvers = new FakeSolvers
            {
                OnBuildPanels = (p, snap) => snap ? Rooms(new[] { (0.0, 3.0), (3.0, 6.0) }, openFirst: true) :
                    !Closed(p) ? TwoSeparateRooms() : accepted ? TwoAdjacentRooms() : OneRoom()
            };

            // Act
            var result = RoomWorkflow.Solve(input, RoomMethod.Auto, 0, true, solvers);

            // Assert
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(RoomMethod.Snapped, result.Method);
            Assert.Equal("Original physical boundaries may already meet at junctions.", result.Reason);
            Assert.Equal(new[] { "build:snap", "build:extend", "build:extend" }, solvers.Calls);
            Assert.Contains(result.Warnings, w => w.Contains("Retried without snapping"));
            Assert.Equal(accepted ? 1 : 0, result.SharedWalls);
            Assert.Equal(2, result.RoomCount);
            if (!accepted)
                Assert.Contains(result.Warnings, w => w.StartsWith("Kept the original result.") && w.Contains("1 rooms instead of 2"));
        }

        [Fact]
        public void Solve_CloseGapsManualPrepared_KeepsUserSelectionWithoutStampGuard()
        {
            var solvers = new FakeSolvers { OnBuildPanels = (p, snap) => Closed(p) ? TwoAdjacentRooms() : TwoSeparateRooms() };
            var result = RoomWorkflow.Solve(GapInputs(), RoomMethod.Prepared, 0, true, solvers);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(RoomMethod.Prepared, result.Method);
            Assert.Equal("Selected by user.", result.Reason);
            Assert.Equal(1, result.SharedWalls);
            Assert.Equal(new[] { "build", "build" }, solvers.Calls);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Floor 0 0.008")]
        public void SolveAligned_RefusedRoute_CannotRetry(string request)
        {
            var result = RoomWorkflow.SolveAligned(null, RoomMethod.Auto, 0, true, request);
            Assert.Null(result.Cluster);
            Assert.Null(result.Alignment);
            Assert.NotNull(result.Failure);
            Assert.Equal(request != null, result.Warnings.Any(w => w.Contains("Skipped alignment")));
        }
    }
}
