// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Analytical.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Recovery = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.IntegrationTests
{
    public class DeclaredPanelRecoveryTests
    {
        private static Panel Surface(PanelType type, params Point3D[] points)
        {
            var construction = new Construction("Partition", new[] { new ConstructionLayer("Core", .2) });
            var panel = Analytical.Create.Panel(construction, type, new Face3D(new Polygon3D(points)));
            var set = new ParameterSet("Input");
            set.Add("SurfacePosition", type == PanelType.WallInternal ? "RoomSideSurface" : "AnalyticalBoundary");
            panel.Add(set);
            return panel;
        }

        // Room-side wall skins are 100 mm inside the intended boundary. Floors, facade
        // and roof edges span the analytical footprint. Roof noise is independent.
        private static IEnumerable<Panel> Room(double left, double right, bool innerLeft, bool innerRight,
            double floor = 10, double roofError = .008, double? rightStep = null)
        {
            Point3D P(double x, double y, double z) => new Point3D(x, y, z);
            double roof = 13 + roofError;
            yield return Surface(PanelType.FloorExposed, P(left, 0, floor), P(left, 3, floor), P(right, 3, floor), P(right, 0, floor));
            yield return Surface(PanelType.Roof, P(left, 0, roof), P(right, 0, roof), P(right, 3, roof), P(left, 3, roof));
            yield return Surface(PanelType.WallExternal, P(left, 0, floor), P(right, 0, floor), P(right, 0, 13), P(left, 0, 13));
            yield return Surface(PanelType.WallExternal, P(right, 3, floor), P(left, 3, floor), P(left, 3, 13), P(right, 3, 13));
            double a = innerLeft ? left + .1 : left;
            double b = innerRight ? right - .1 : right;
            yield return Surface(innerLeft ? PanelType.WallInternal : PanelType.WallExternal,
                P(a, 3, floor), P(a, 0, floor), P(a, 0, 13), P(a, 3, 13));
            yield return Surface(innerRight ? PanelType.WallInternal : PanelType.WallExternal,
                P(b, 0, rightStep ?? floor), P(b, 3, rightStep ?? floor), P(b, 3, 13), P(b, 0, 13));
            if (rightStep.HasValue)
                yield return Surface(PanelType.WallExternal, P(right, 0, floor), P(right, 3, floor),
                    P(right, 3, rightStep.Value), P(right, 0, rightStep.Value));
        }

        private static IEnumerable<Panel> PolygonRoom(params (double X, double Y)[] loop)
        {
            var bottom = loop.Select(p => new Point3D(p.X, p.Y, 10)).ToList();
            var top = loop.Select(p => new Point3D(p.X, p.Y, 13 + .12 * p.Y)).ToList();
            Panel Make(PanelType type, IEnumerable<Point3D> vertices) =>
                Analytical.Create.Panel((Construction)null, type, new Face3D(new Polygon3D(vertices.ToList())));
            yield return Make(PanelType.FloorExposed, bottom.AsEnumerable().Reverse());
            yield return Make(PanelType.Roof, top);
            for (int i = 0; i < loop.Length; i++)
            {
                int j = (i + 1) % loop.Length;
                yield return Make(PanelType.WallExternal, new[] { bottom[i], bottom[j], top[j], top[i] });
            }
        }

        [SkippableTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void RecoverRoomSkins_ConcaveAndObliqueRooms_KeepPitchAndReentrantCorner(bool reverse)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var left = PolygonRoom((0, 0), (3.9, 0), (3.9, 3), (2, 3), (2, 6), (0, 6));
            var right = PolygonRoom((4.1, 0), (8, 0), (9, 1), (7, 3), (4.1, 3));
            var panels = left.Concat(right).ToList();
            if (reverse) panels.Reverse();
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(2, cluster.GetSpaces().Count);
            var wall = Assert.Single(cluster.GetPanels(), p => cluster.GetSpaces(p).Count == 2);
            Assert.Equal(PanelType.WallInternal, wall.PanelType);
            Assert.Equal(4, wall.GetFace3D().GetCentroid().X, 6);
            Assert.Equal(3 * 3.18, wall.GetFace3D().GetArea(), 6);
            Assert.Empty(cluster.GetSpaces(new Point3D(3, 5, 11), false) ?? new List<Space>());
            var roofs = cluster.GetPanels().Where(p => p.PanelType == PanelType.Roof).ToList();
            Assert.Equal(2, roofs.Count);
            foreach (var roof in roofs)
                Assert.All(((ISegmentable3D)roof.GetFace3D().GetExternalEdge3D()).GetPoints(),
                    p => Assert.Equal(13 + .12 * p.Y, p.Z, 6));
        }

        [SkippableFact]
        public void RecoverRoomSkins_LShape_RejectsBoundingBoxCornerAsSpaceLocation()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = PolygonRoom((0, 0), (8, 0), (8, 4), (4, 4), (4, 8), (0, 8));
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            var room = Assert.Single(cluster.GetSpaces());
            var shell = cluster.Shell(room);
            Assert.False(shell.On(room.Location));
            Assert.True(shell.Inside(room.Location));
            Assert.True(room.Location.X < 4 || room.Location.Y < 4);
            Assert.Equal(8, cluster.GetPanels().Count);
        }

        [SkippableFact]
        public void RecoverRoomSkins_UnsupportedCornerMove_RespectsLateralReach()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = PolygonRoom((0, 0), (3.9, 0), (3.9, 3))
                .Concat(PolygonRoom((4.1, 0), (8, 0), (4.1, 3))).ToList();
            panels[0].SetValue(SolverParameter.MaxExtend, .03);
            Assert.Null(Recovery.RecoverRoomSkins(panels, out var diagnostics));
            Assert.Contains(diagnostics.All, d => d.Message.Contains("MaxExtend"));
        }

        [SkippableTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void RecoverRoomSkins_IncompleteOutlines_UseFiniteEdgesWithoutMetadata(bool narrow)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var input = narrow
                ? Room(0, 4, false, true).Concat(Room(4, 4.3, true, true)).Concat(Room(4.3, 8, true, false))
                : Room(0, 4, false, true, rightStep: 10.15).Concat(Room(4, 8, true, false, 10.15));
            var panels = input.Select(p => Analytical.Create.Panel((Construction)null, p.PanelType, p.GetFace3D())).ToList();
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(narrow ? 3 : 2, cluster.GetSpaces().Count);
            var walls = cluster.GetPanels().Where(p => cluster.GetSpaces(p).Count == 2).ToList();
            Assert.Equal(narrow ? 2 : 1, walls.Count);
            if (narrow)
                Assert.Equal(2.7, cluster.GetSpaces().Min(s => cluster.Shell(s).Volume()), 6);
            else
                Assert.Equal(3 * 2.85, walls.Single().GetFace3D().GetArea(), 6);
            foreach (var panel in panels)
                panel.SetValue(SolverParameter.BucketSize, .05);
            Assert.Null(Recovery.RecoverRoomSkins(panels, out _));
        }

        private static IEnumerable<Panel> Skins(double start, double end, double floor = 10) =>
            Room(start, end, false, false, roofError: 0)
                .Select(p => Analytical.Create.Panel((Construction)null, p.PanelType,
                    (Face3D)p.GetFace3D().GetMoved(Vector3D.WorldZ * (floor - 10))));

        [SkippableTheory]
        [InlineData(0)]
        [InlineData(.14)]
        public void RecoverRoomSkins_TiltedNarrowRoomAndSlab_PreservesNeighbours(double tilt)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Skins(0, 4).Concat(Skins(4.15, 4.25)).Concat(Skins(4.4, 8))
                .Concat(Skins(0, 4, 13.1)).Reverse().ToList();
            double c = System.Math.Cos(tilt), s = System.Math.Sin(tilt);
            Point3D Rotate(Point3D p) => new Point3D(c * p.X + s * p.Z, p.Y, c * p.Z - s * p.X);
            panels = panels.Select(p => Analytical.Create.Panel(p.Guid, p, new Face3D(new Polygon3D(
                ((ISegmentable3D)p.GetFace3D().GetExternalEdge3D()).GetPoints().Select(Rotate).ToList())))).ToList();

            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);

            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(4, cluster.GetSpaces().Count);
            var shared = cluster.GetPanels().Where(p => cluster.GetSpaces(p).Count == 2).ToList();
            Assert.Equal(3, shared.Count);
            Assert.Single(shared, p => p.PanelType == PanelType.FloorInternal);
            var walls = shared.Where(p => p.PanelType == PanelType.WallInternal).ToList();
            Assert.Equal(2, walls.Count);
            var middle = Assert.Single(cluster.GetSpaces(), space => walls.All(w => cluster.GetSpaces(w).Any(r => r.Guid == space.Guid)));
            Assert.Equal(.25 * 3 * 3, cluster.Shell(middle).Volume(), 6);
        }

        [SkippableTheory]
        [InlineData(.3, 1, 1, 4.1)]
        [InlineData(.3, 1, .2, 4)]
        [InlineData(.3, .2, 1, 4.2)]
        [InlineData(.1, 1, 1, -1)]
        public void RecoverRoomSkins_SolverProperties_ControlPairAndAnchor(double range, double first, double second, double expected)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var left = Skins(0, 4).ToList();
            var right = Skins(4.2, 8).ToList();
            left[5].SetValue(SolverParameter.BucketSize, range);
            left[5].SetValue(SolverParameter.Weight, first);
            right[4].SetValue(SolverParameter.Weight, second);
            var cluster = Recovery.RecoverRoomSkins(right.Concat(left), out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(2, cluster.GetSpaces().Count);
            var shared = cluster.GetPanels().Where(p => cluster.GetSpaces(p).Count == 2);
            if (expected < 0)
                Assert.Empty(shared);
            else
                Assert.Equal(expected, Assert.Single(shared).GetFace3D().GetCentroid().X, 6);
            Assert.Equal(4, left[5].GetFace3D().GetCentroid().X, 6);
        }

        [SkippableFact]
        public void RecoverRoomSkins_OneSidedSlabStamp_ControlsStackedRooms()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Skins(0, 4).Concat(Skins(0, 4, 13.2)).ToList();
            var separate = Recovery.RecoverRoomSkins(panels, out _);
            Assert.All(separate.GetPanels(), p => Assert.Single(separate.GetSpaces(p)));
            panels[1].SetValue(SolverParameter.BucketSize, .21);
            var joined = Recovery.RecoverRoomSkins(panels, out _);
            var slab = Assert.Single(joined.GetPanels(), p => joined.GetSpaces(p).Count == 2);
            Assert.Equal(PanelType.FloorInternal, slab.PanelType);
            Assert.Equal(13.1, slab.GetFace3D().GetCentroid().Z, 6);
        }

        [SkippableFact]
        public void RecoverRoomSkins_OneLongWall_TwoShortWallsKeepSeparateOwners()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Skins(0, 4).Concat(Skins(4.2, 8)).ToList();
            // The two lower rooms face a single long wall across the Y gap.
            panels.AddRange(Skins(0, 8).Select(p => Analytical.Create.Panel(p.Guid, p,
                (Face3D)p.GetFace3D().GetMoved(Vector3D.WorldY * 3.2))));
            foreach (var panel in panels)
                panel.SetValue(SolverParameter.BucketSize, .25);
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(3, cluster.GetSpaces().Count);
            var shared = cluster.GetPanels().Where(p => p.PanelType == PanelType.WallInternal).ToList();
            Assert.Equal(3, shared.Count);
            Assert.All(shared, p => Assert.Equal(2, cluster.GetSpaces(p).Count));
            Assert.Equal(2, shared.Count(p => System.Math.Abs(p.GetFace3D().GetCentroid().Y - 3.1) < 1e-6));
        }

        [SkippableFact]
        public void RecoverRoomSkins_MaxExtend_LimitsAdjoiningFloorOnly()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Skins(0, 4).Concat(Skins(4.2, 8)).ToList();
            panels[5].SetValue(SolverParameter.MaxExtend, .01);
            panels[0].SetValue(SolverParameter.MaxExtend, .05);
            Assert.Null(Recovery.RecoverRoomSkins(panels, out var diagnostics));
            Assert.Contains(diagnostics.All, d => d.Message.Contains("MaxExtend") && d.Message.Contains(panels[0].Guid.ToString()));
            panels[0].SetValue(SolverParameter.MaxExtend, .11);
            Assert.NotNull(Recovery.RecoverRoomSkins(panels, out _));
        }

        [SkippableFact]
        public void RecoverRoomSkins_GapsAboveConfiguredLimits_StayOpen()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Skins(0, 4).Concat(Skins(4.2, 8)).Concat(Skins(0, 4, 13.16));
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics, maxWallGap: .1);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(3, cluster.GetSpaces().Count);
            Assert.All(cluster.GetPanels(), p => Assert.Single(cluster.GetSpaces(p)));
        }

        [SkippableFact]
        public void RecoverRoomSkins_StepAndDetachedRoof_ReportsExclusionAndRetainsStrip()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var roof = Skins(15, 20).Single(p => p.PanelType == PanelType.Roof);
            var panels = Skins(0, 4).Concat(Skins(4.2, 8, 10.23)).Concat(new[] { roof });
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Contains(diagnostics.All, d => d.Message.Contains(roof.Guid.ToString()));
            var shared = Assert.Single(cluster.GetPanels(), p => p.PanelType == PanelType.WallInternal);
            Assert.Equal(3 * 2.77, shared.GetFace3D().GetArea(), 6);
            Assert.Equal(2, cluster.GetPanels().Count(p => p.PanelType == PanelType.WallExternal &&
                System.Math.Abs(p.GetFace3D().GetArea() - .69) < 1e-6));
        }

        [Fact]
        public void RecoverRoomSkins_DeclaredSurfaces_AreNeverOverridden()
        {
            Assert.Null(Recovery.RecoverRoomSkins(Room(0, 4, false, false), out var diagnostics));
            Assert.Contains(diagnostics.All, d => d.Message.Contains("SurfacePosition"));
        }

        [SkippableFact]
        public void RecoverRoomSkins_MissingWall_RefusesPartialResult()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            Assert.Null(Recovery.RecoverRoomSkins(Skins(0, 4).Concat(Skins(4.2, 8).Take(5)), out _));
        }

        [SkippableTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void RecoverDeclaredPanels_NarrowRoom_RetainsBothPartitions(bool reverse)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Room(0, 4, false, true).Concat(Room(4, 4.3, true, true))
                .Concat(Room(4.3, 8.3, true, false, roofError: -.006)).ToList();
            if (reverse)
                panels.Reverse();

            var cluster = Recovery.RecoverDeclaredPanels(panels, out var diagnostics);

            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(3, cluster.GetSpaces().Count);
            Assert.Equal(16, cluster.GetPanels().Count);
            var shared = cluster.GetPanels().Where(p => cluster.GetSpaces(p).Count == 2).OrderBy(p => p.GetFace3D().GetCentroid().X).ToList();
            Assert.Equal(2, shared.Count);
            Assert.Equal(4, shared[0].GetFace3D().GetCentroid().X, 6);
            Assert.Equal(4.3, shared[1].GetFace3D().GetCentroid().X, 6);
            Assert.All(shared, p => Assert.Equal(9, p.GetFace3D().GetArea(), 6));
            Assert.Equal(2.7, cluster.GetSpaces().Min(s => cluster.Shell(s).Volume()), 6);
        }

        [SkippableFact]
        public void RecoverDeclaredPanels_Step_PreservesLowerExposedStrip()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Room(0, 5, false, true, rightStep: 10.23).Concat(Room(5, 8, true, false, 10.23, -.006));

            var cluster = Recovery.RecoverDeclaredPanels(panels, out var diagnostics);

            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(2, cluster.GetSpaces().Count);
            var wall = Assert.Single(cluster.GetPanels(), p => cluster.GetSpaces(p).Count == 2);
            Assert.Equal(3 * 2.77, wall.GetFace3D().GetArea(), 6);
            Assert.Contains(cluster.GetPanels(), p => cluster.GetSpaces(p).Count == 1 &&
                System.Math.Abs(p.GetFace3D().GetArea() - .69) < 1e-6);
        }

        [SkippableFact]
        public void RecoverDeclaredPanels_ConcaveFootprintAndPitchedRoof_UsesInclinedEdgeSupport()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var xy = new[] { (0, 0), (7, 0), (7, 3), (3, 3), (3, 6), (0, 6) };
            var bottom = xy.Select(t => new Point3D(t.Item1, t.Item2, 10)).ToArray();
            var top = xy.Select(t => new Point3D(t.Item1, t.Item2, 13 + .15 * t.Item2)).ToArray();
            var offset = new Vector3D(0, -.15, 1).Unit * .012;
            var panels = new List<Panel>
            {
                Surface(PanelType.FloorExposed, bottom.Reverse().ToArray()),
                Surface(PanelType.Roof, top.Select(p => (Point3D)p.GetMoved(offset)).ToArray())
            };
            for (int i = 0; i < xy.Length; i++)
            {
                int next = (i + 1) % xy.Length;
                panels.Add(Surface(PanelType.WallExternal, bottom[i], bottom[next], top[next], top[i]));
            }

            var cluster = Recovery.RecoverDeclaredPanels(panels, out var diagnostics);

            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Single(cluster.GetSpaces());
            var roof = Assert.Single(cluster.GetPanels(), p => p.PanelType == PanelType.Roof);
            Assert.Equal(30 * System.Math.Sqrt(1 + .15 * .15), roof.GetFace3D().GetArea(), 6);
            Assert.All(((ISegmentable3D)roof.GetFace3D().GetExternalEdge3D()).GetPoints(),
                p => Assert.Equal(13 + .15 * p.Y, p.Z, 6));
        }

        [Fact]
        public void RecoverDeclaredPanels_EqualEvidenceForTwoPlanes_Refuses()
        {
            var panels = Room(0, 4, false, false).Concat(Room(4.02, 8, false, false)).ToList();
            var face = panels[5].GetFace3D();
            var moved = (Face3D)face.GetMoved(new Vector3D(.01, 0, 0));
            panels[5] = Analytical.Create.Panel(panels[5].Guid, panels[5], moved);

            Assert.Null(Recovery.RecoverDeclaredPanels(panels, out var diagnostics));
            var refusal = Assert.Single(diagnostics.OfCode(Geometry.OCCT.Solver.DiagnosticCode.PanelRecoveryRefused));
            Assert.Contains("support", refusal.Message);
        }

        [SkippableFact]
        public void RecoverDeclaredPanels_UnclosedRoom_RejectsPartialResult()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Room(0, 4, false, false).Concat(Room(6, 9, false, false).Skip(1));

            Assert.Null(Recovery.RecoverDeclaredPanels(panels, out var diagnostics));
            Assert.True(diagnostics.HasErrors);
        }

        [SkippableTheory]
        [InlineData(.015)]
        [InlineData(.18)]
        public void RecoverDeclaredPanels_SeparateBuildings_DoesNotBridgeGap(double gap)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Room(0, 4, false, false).Concat(Room(4 + gap, 7, false, false));

            var cluster = Recovery.RecoverDeclaredPanels(panels, out var diagnostics);

            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            Assert.Equal(2, cluster.GetSpaces().Count);
            Assert.All(cluster.GetPanels(), p => Assert.Single(cluster.GetSpaces(p)));
        }

        [SkippableTheory]
        [InlineData(0, true)]
        [InlineData(2, true)]
        [InlineData(1, false)]
        public void RoomWorkflow_ExpectedCountAcrossWideVoid_ChecksCountWithoutJoining(int count, bool accepted)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var left = PolygonRoom((0, 0), (3, 0), (3, 3), (0, 3));
            var right = PolygonRoom((5, 0), (8, 0), (8, 3), (5, 3));
            var result = RoomWorkflow.Solve(left.Concat(right), expectedRooms: count);
            Assert.Equal(RoomMethod.RoomSkins, result.Method);
            Assert.Equal(2, result.RoomCount);
            Assert.Equal(0, result.SharedWalls);
            Assert.Equal(accepted, result.Cluster != null);
            Assert.Equal(accepted, result.Failure == null);
        }

        [SkippableFact]
        public void RoomWorkflow_DeclaredPositions_UsesDeclaredWorkflow()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var result = RoomWorkflow.Solve(Room(0, 4, false, true).Concat(Room(4, 8, true, false)));
            Assert.Equal(RoomMethod.Declared, result.Method);
            Assert.True(result.Cluster != null, result.Failure);
            Assert.Equal(2, result.RoomCount);
        }

        /// <summary>Two room skins with a deliberate 0.5312 m joint between the opposing walls (indices 5 and 10).
        /// Generic Floor and Wall types, Weight and MaxExtend 1 everywhere, BucketSize 0.05 m on all but the two
        /// opposing walls. With <paramref name="thickness"/> the first floor alone also carries physical thickness.</summary>
        private static List<Panel> JointedSkins(bool thickness)
        {
            var panels = Skins(0, 4).Concat(Skins(4.5312, 8))
                .Select((p, i) => Analytical.Create.Panel((Construction)null, i % 6 < 2 ? PanelType.Floor : PanelType.Wall, p.GetFace3D()))
                .ToList();
            for (int i = 0; i < panels.Count; i++)
            {
                if (thickness && i == 0) Assert.True(panels[i].SetValue(PanelSourceParameter.PhysicalThickness, .2));
                Assert.True(panels[i].SetValue(SolverParameter.Weight, 1.0));
                Assert.True(panels[i].SetValue(SolverParameter.MaxExtend, 1.0));
                if (i != 5 && i != 10) Assert.True(panels[i].SetValue(SolverParameter.BucketSize, .05));
            }
            return panels;
        }

        // Identity, type, exact vertices and every solver or source value the workflow reads.
        private static List<string> Snapshot(IEnumerable<Panel> panels) => panels.Select(p =>
        {
            string Value(System.Enum parameter) => p.TryGetValue(parameter, out double v) ? v.ToString("R") : "-";
            var points = ((Polygon3D)p.GetFace3D().GetExternalEdge3D()).GetPoints().Select(q => $"{q.X:R},{q.Y:R},{q.Z:R}");
            return $"{p.Guid} {p.PanelType} {p.Construction?.Name} {string.Join(";", points)} " +
                $"{Value(SolverParameter.BucketSize)} {Value(SolverParameter.Weight)} {Value(SolverParameter.MaxExtend)} " +
                $"{Value(PanelSourceParameter.PhysicalThickness)}";
        }).ToList();

        private static double Volume(RoomWorkflow result) => result.Cluster.GetSpaces().Sum(s => result.Cluster.Shell(s).Volume());

        [SkippableTheory]
        [InlineData(0)]
        [InlineData(2)]
        public void RoomWorkflow_CloseGapsOnAmbiguousPreparation_KeepsOriginalRefusal(int expected)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            // Arrange
            var panels = JointedSkins(thickness: true);
            var before = Snapshot(panels);

            // Act
            var explicitSkins = RoomWorkflow.Solve(panels, RoomMethod.RoomSkins, 2, false);
            var trials = RoomSkinGapReview.CloseTrials(panels);
            var open = RoomWorkflow.Solve(panels, RoomMethod.Auto, expected, false);
            var closed = RoomWorkflow.Solve(panels, RoomMethod.Auto, expected, true);

            // Assert
            Assert.True(explicitSkins.Cluster != null, explicitSkins.Failure);
            Assert.Equal(2, explicitSkins.RoomCount);
            Assert.Equal(0, explicitSkins.SharedWalls);
            var trial = Assert.Single(trials.Pairs, p => p.Supported && p.TrialBucket.HasValue);
            Assert.Equal(1, trials.AppliedCount);
            Assert.Null(open.Cluster);
            Assert.StartsWith("Ambiguous preparation stage.", open.Failure);
            Assert.True(closed.Cluster == null, $"{closed.Method} published {closed.RoomCount} rooms and {closed.SharedWalls} shared walls. " +
                string.Join(" ", closed.Warnings));
            Assert.Equal(RoomMethod.Auto, closed.Method);
            Assert.Equal(open.Failure, closed.Failure);
            Assert.Equal(0, closed.SharedWalls);
            Assert.Equal(before, Snapshot(panels));
        }

        [SkippableFact]
        public void RoomWorkflow_CloseGapsAcrossJointWithoutRefusal_AcceptsCountCheckedTrialWithWarning()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            // Arrange
            var panels = JointedSkins(thickness: false);
            var before = Snapshot(panels);

            // Act
            var open = RoomWorkflow.Solve(panels, RoomMethod.Auto, 0, false);
            var closed = RoomWorkflow.Solve(panels, RoomMethod.Auto, 0, true);

            // Assert: the count check cannot tell a missing partition from the deliberate joint.
            Assert.True(open.Cluster != null, open.Failure);
            Assert.True(closed.Cluster != null, closed.Failure);
            Assert.Equal(RoomMethod.RoomSkins, open.Method);
            Assert.Equal(open.Method, closed.Method);
            Assert.Equal(open.Reason, closed.Reason);
            Assert.Equal(2, open.RoomCount);
            Assert.Equal(2, closed.RoomCount);
            Assert.Equal(0, open.SharedWalls);
            Assert.Equal(1, closed.SharedWalls);
            Assert.Equal(67.2192, Volume(open), 3);
            Assert.Equal(72, Volume(closed), 3);
            var note = Assert.Single(closed.Warnings, w => w.StartsWith("Applied 1 bucket trial"));
            Assert.Contains("Room count compared: 2 before and after.", note);
            Assert.Contains("Room identity, volumes, topology and joint intent were not verified.", note);
            Assert.Contains("joint or shaft", note);
            Assert.Equal(before, Snapshot(panels));
        }

        [Fact]
        public void CloseTrials_MixedTrialsWithThirdOverlappingWall_LenientAppliesOneStrictAppliesNone()
        {
            // Arrange: the joint above, a second pair 0.5312 m apart and a third wall overlapping the second pair.
            var mixed = JointedSkins(thickness: false).Concat(Skins(12, 16)).Concat(Skins(16.5312, 20)).ToList();
            mixed.Add(Skins(16.4, 22).ElementAt(4));
            var before = Snapshot(mixed);

            // Act
            var lenient = RoomSkinGapReview.CloseTrials(mixed);
            var keys = lenient.Pairs.Where(p => p.ApprovalKey != null).Select(p => p.ApprovalKey).ToList();
            var strict = RoomSkinGapReview.Scan(mixed, approvedPairs: keys);

            // Assert
            Assert.Equal(2, keys.Count);
            Assert.Equal(1, lenient.AppliedCount);
            Assert.Contains("also overlaps", Assert.Single(lenient.RefusedTrials));
            Assert.Equal(0, strict.AppliedCount);
            Assert.Contains("also overlaps", strict.ApplicationMessage);
            Assert.Equal(mixed.Count, strict.PreparedPanels.Count);
            Assert.All(mixed.Zip(strict.PreparedPanels, (a, b) => (a, b)), t => Assert.Same(t.a, t.b));
            Assert.Equal(before, Snapshot(mixed));
        }

    }
}
