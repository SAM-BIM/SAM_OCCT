// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT;
using SAM.Analytical.OCCT.Solver;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// The documented chain on the three Generic open-outline models, at library level (the Grasshopper components call
    /// these methods): gap review, SolveRooms, the two merge tools, ValidateSpaces, ByShells, Validate and ShellsRepair.
    /// The expected Spaces are the rooms of each model's reference file (names and locations), built here.
    /// </summary>
    public class GenericChainIntegrationTests
    {
        private const string LShape = "Generic-LShape-PitchedRoof-Audited";
        private const string NarrowShaft = "Generic-NarrowShaft";
        private const string SplitLevels = "Generic-SplitLevels";

        public static IEnumerable<object[]> Models() => new[]
        {
            new object[] { LShape, 3, 4, 19 },
            new object[] { NarrowShaft, 3, 2, 16 },
            new object[] { SplitLevels, 2, 1, 12 },
        };

        private static List<Panel> Load(string model) =>
            (Core.Convert.ToSAM(Path.Combine(AppContext.BaseDirectory, "Fixtures", "RoomSkins", model + ".sam")) ?? new List<Core.IJSAMObject>())
                .SelectMany(o => o is Panel panel ? new List<Panel> { panel }
                    : o is AdjacencyCluster cluster ? cluster.GetPanels()
                    : o is AnalyticalModel analyticalModel ? analyticalModel.AdjacencyCluster?.GetPanels() ?? new List<Panel>()
                    : new List<Panel>())
                .ToList();

        private static List<Space> Rooms(string model)
        {
            var rooms = model == LShape ? new[] { ("Room A", 2.0, 2.0, 1.5), ("Room B", 11.0, 2.0, 1.5), ("Room C", 7.0, 6.0, 1.5) }
                : model == NarrowShaft ? new[] { ("A", 2.0, 1.5, 11.5), ("S", 4.15, 1.5, 11.5), ("B", 6.3, 1.5, 11.5) }
                : new[] { ("A", 2.0, 2.0, 11.5), ("B", 6.0, 2.0, 11.575) };
            return rooms.Select(x => new Space(Guid.NewGuid(), x.Item1, new Point3D(x.Item2, x.Item3, x.Item4))).ToList();
        }

        private static AdjacencyCluster Solve(List<Panel> panels)
        {
            var solved = RoomWorkflow.SolveAligned(panels, RoomMethod.Auto, 0, false, null);
            Assert.True(solved.Cluster != null, solved.Failure);
            return solved.Cluster;
        }

        // The build recipe of SAMOCCT.CreateAdjacencyClusterByShells.
        private static OcctBuildOptions ByShellsOptions() =>
            new OcctBuildOptions { AvoidInternalShapes = false, SewBeforeBuild = true, SewingTolerance = 0.01 };

        private static AdjacencyCluster ByShells(IEnumerable<Shell> shells)
        {
            var cluster = Analytical.OCCT.Create.AdjacencyCluster(shells, null, out OcctCellComplexResult result, null, ByShellsOptions(), minArea: 0.01);
            Assert.True(cluster != null, string.Join(" ", result?.Diagnostics?.Select(d => d.Message) ?? Enumerable.Empty<string>()));
            return cluster;
        }

        private static void AssertValidShell(Shell shell)
        {
            Assert.True(Geometry.OCCT.Query.Validate(shell.Face3Ds, out OcctValidationReport report, out _));
            Assert.True(report.IsValid && report.IsWatertight, string.Join(" ", report.Issues.Select(x => x.ToString())));
        }

        private static Shell Box(double x0, double x1)
        {
            Face3D Quad(params (double X, double Y, double Z)[] points) =>
                new Face3D(new Polygon3D(points.Select(p => new Point3D(p.X, p.Y, p.Z)).ToList()));
            return new Shell(new List<Face3D>
            {
                Quad((x0, 0, 0), (x1, 0, 0), (x1, 4, 0), (x0, 4, 0)),
                Quad((x0, 0, 3), (x1, 0, 3), (x1, 4, 3), (x0, 4, 3)),
                Quad((x0, 0, 0), (x1, 0, 0), (x1, 0, 3), (x0, 0, 3)),
                Quad((x0, 4, 0), (x1, 4, 0), (x1, 4, 3), (x0, 4, 3)),
                Quad((x0, 0, 0), (x0, 4, 0), (x0, 4, 3), (x0, 0, 3)),
                Quad((x1, 0, 0), (x1, 4, 0), (x1, 4, 3), (x1, 0, 3)),
            });
        }

        [SkippableTheory]
        [MemberData(nameof(Models))]
        public void Scan_GenericModel_IsCompleteWithNoCandidatesAndKeepsPanels(string model, int rooms, int sharedWalls, int clusterPanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            _ = (rooms, sharedWalls, clusterPanels);
            var panels = Load(model);

            var review = RoomSkinGapReview.Scan(panels);

            // No candidates at the default limits. This is not evidence of closure: SolveRooms decides that.
            Assert.True(review.Complete, review.ScreeningMessage);
            Assert.Empty(review.Pairs);
            Assert.Equal(panels, review.PreparedPanels);
        }

        [SkippableTheory]
        [MemberData(nameof(Models))]
        public void SolveAligned_GenericModel_ReturnsExpectedRoomsAndSharedWalls(string model, int rooms, int sharedWalls, int clusterPanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var solved = RoomWorkflow.SolveAligned(Load(model), RoomMethod.Auto, rooms, false, null);

            Assert.True(solved.Cluster != null, solved.Failure);
            Assert.Equal(RoomMethod.RoomSkins, solved.Method);
            Assert.Equal(rooms, solved.RoomCount);
            Assert.Equal(sharedWalls, solved.SharedWalls);
            Assert.Equal(clusterPanels, solved.Cluster.GetPanels().Count);
        }

        [SkippableTheory]
        [MemberData(nameof(Models))]
        public void SolveAligned_WrongExpectedRoomCount_PublishesNoCluster(string model, int rooms, int sharedWalls, int clusterPanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            _ = (sharedWalls, clusterPanels);

            var solved = RoomWorkflow.SolveAligned(Load(model), RoomMethod.Auto, rooms + 1, false, null);

            Assert.Null(solved.Cluster);
            Assert.False(string.IsNullOrWhiteSpace(solved.Failure));
        }

        [SkippableTheory]
        [MemberData(nameof(Models))]
        public void MergeTools_GenericSolvedCluster_ChangeNothing(string model, int rooms, int sharedWalls, int clusterPanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            _ = sharedWalls;

            var small = Solve(Load(model)).MergeSmallSpaces(out List<Space> merged, out List<Space> unmerged, out _, minVolume: null);
            var coplanar = small.MergeCoplanarPanels(out _);

            Assert.Empty(merged);
            Assert.Empty(unmerged);
            Assert.Equal(rooms, coplanar.GetSpaces().Count);
            Assert.Equal(clusterPanels, coplanar.GetPanels().Count);
        }

        [SkippableTheory]
        [MemberData(nameof(Models))]
        public void Match_GenericReferenceRoomsWithSourcePanels_IsValid(string model, int rooms, int sharedWalls, int clusterPanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            _ = (sharedWalls, clusterPanels);
            var panels = Load(model);
            var cluster = Solve(panels);
            var options = new SpaceMatchOptions();

            var set = ExpectedSpaceSet.Create(Rooms(model), panels, options);
            var report = SpaceMatcher.Match(set, CellGeometry.FromCluster(cluster, options), null, cluster, panels);

            Assert.True(report.Valid, string.Join(Environment.NewLine, report.ToLines()));
            Assert.Equal(rooms, report.SpaceMatches.Count(m => m.Outcome == SpaceMatchOutcome.Matched));
        }

        [SkippableTheory]
        [MemberData(nameof(Models))]
        public void ByShells_GenericSolvedShells_ReproducesRoomsAndPanelsWithValidShells(string model, int rooms, int sharedWalls, int clusterPanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            _ = sharedWalls;
            var shells = Solve(Load(model)).GetShells();

            var cluster = ByShells(shells);

            Assert.Equal(rooms, cluster.GetSpaces().Count);
            Assert.Equal(clusterPanels, cluster.GetPanels().Count);
            Assert.All(cluster.GetShells(), AssertValidShell);
        }

        [SkippableTheory]
        [MemberData(nameof(Models))]
        public void ShellsRepair_GenericSolvedShells_ReturnsOneValidShellPerRoom(string model, int rooms, int sharedWalls, int clusterPanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            _ = (sharedWalls, clusterPanels);
            var shells = Solve(Load(model)).GetShells();

            var repaired = Geometry.OCCT.Query.ShellsRepair(shells, out _, new OcctBuildOptions(), 0.01);

            Assert.Equal(rooms, repaired.Count);
            Assert.All(repaired, AssertValidShell);
        }

        [SkippableFact]
        public void MergeSmallSpaces_SliverBesideRoom_MergesItIntoTheRoom()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // A 0.05 m sliver: 0.2 m2 floor area, below the 0.3 m2 default.
            var cluster = ByShells(new[] { Box(0, 4), Box(4, 4.05) });
            Assert.Equal(2, cluster.GetSpaces().Count);

            var result = cluster.MergeSmallSpaces(out List<Space> merged, out List<Space> unmerged, out _, minVolume: null);

            Assert.Single(merged);
            Assert.Empty(unmerged);
            Assert.Single(result.GetSpaces());
        }

        [SkippableFact]
        public void MergeCoplanarPanels_WallSplitInTwo_JoinsTheHalves()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var cluster = new AdjacencyCluster();
            var space = new Space(Guid.NewGuid(), "A", new Point3D(2, 2, 1.5));
            cluster.AddObject(space);
            var construction = new Construction("Wall");
            foreach (var x in new[] { 0.0, 2.0 })
            {
                var half = Analytical.Create.Panel(construction, PanelType.WallExternal, new Face3D(new Polygon3D(new List<Point3D>
                {
                    new Point3D(x, 0, 0), new Point3D(x + 2, 0, 0), new Point3D(x + 2, 0, 3), new Point3D(x, 0, 3)
                })));
                cluster.AddObject(half);
                cluster.AddRelation(space, half);
            }

            var result = cluster.MergeCoplanarPanels(out _);

            var wall = Assert.Single(result.GetPanels());
            Assert.Equal(12, wall.GetFace3D().GetArea(), 3);
        }
    }
}
