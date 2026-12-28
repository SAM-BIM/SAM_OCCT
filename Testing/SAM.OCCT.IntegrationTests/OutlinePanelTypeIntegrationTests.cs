// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Recovery = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// The outline route of room skin recovery must type panels in the building frame, so a tilted building gets the
    /// same types and constructions as the upright one.
    /// </summary>
    public class OutlinePanelTypeIntegrationTests
    {
        private static readonly string[] Models = { "Generic-SplitLevels", "Generic-LShape-PitchedRoof-Audited", "Generic-NarrowShaft" };

        private static List<Panel> Load(string model) =>
            (Core.Convert.ToSAM(Path.Combine(AppContext.BaseDirectory, "Fixtures", "RoomSkins", model + ".sam")) ?? new List<Core.IJSAMObject>())
                .SelectMany(o => o is Panel panel ? new List<Panel> { panel }
                    : o is AdjacencyCluster cluster ? cluster.GetPanels()
                    : o is AnalyticalModel analyticalModel ? analyticalModel.AdjacencyCluster?.GetPanels() ?? new List<Panel>()
                    : new List<Panel>())
                .ToList();

        // Lifted 100 m, so no tilt reaches the ground datum and both sides of a comparison see the same ground rules.
        private static List<Panel> Tilt(List<Panel> panels, string axis, double degrees)
        {
            var vector = axis == "X" ? Vector3D.WorldX : axis == "Y" ? Vector3D.WorldY : new Vector3D(1, 2, 0).Unit;
            var transform = Transform3D.GetTranslation(Vector3D.WorldZ * 100) *
                Transform3D.GetRotation(new Point3D(0, 0, 0), vector, degrees * System.Math.PI / 180);
            return panels.Select(p => Analytical.Create.Panel(p.Guid, p, p.GetFace3D().Transform(transform) as Face3D)).ToList();
        }

        private static List<string> Types(List<Panel> panels)
        {
            var cluster = Recovery.RecoverRoomSkins(panels, out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));
            return Types(cluster);
        }

        private static List<string> Types(AdjacencyCluster cluster)
        {
            return cluster.GetPanels()
                .Select(p => $"{(cluster.GetSpaces(p).Count == 2 ? "shared" : "outside")} {p.PanelType} " +
                    $"'{p.Construction?.Name}' {p.GetFace3D().GetArea():0.00} m2")
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
        }

        public static IEnumerable<object[]> Tilts() =>
            from model in Models
            from axis in new[] { "X", "Y", "XY" }
            // 2.9 and 8.6 degrees are the 0.05 and 0.15 rad of the review that found the fault. At 85 degrees about X one
            // slope of the 8.5 degree pitched roof has passed vertical.
            from degrees in new[] { 2.9, 8.6, 20, 45, 60, 80, 85 }
            select new object[] { model, axis, degrees };

        [SkippableTheory]
        [MemberData(nameof(Tilts))]
        public void RecoverRoomSkins_TiltedOutlineModel_KeepsUprightTypesAndConstructions(string model, string axis, double degrees)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var panels = Load(model);
            Assert.NotEmpty(panels);

            var upright = Types(Tilt(panels, "X", 0));
            var tilted = Types(Tilt(panels, axis, degrees));

            // Without the SAM libraries every construction is empty and the comparison below would prove nothing about them.
            Assert.DoesNotContain(upright, x => x.Contains("''"));
            Assert.Equal(upright, tilted);
        }

        [SkippableTheory]
        [InlineData("Generic-SplitLevels", 2, 0, 2, 7, 1)]
        [InlineData("Generic-LShape-PitchedRoof-Audited", 0, 3, 4, 8, 4)]
        [InlineData("Generic-NarrowShaft", 3, 0, 3, 8, 2)]
        public void RecoverRoomSkins_UprightOutlineModel_KeepsTypes(string model, int exposedFloors, int groundSlabs, int roofs, int outsideWalls, int sharedWalls)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var cluster = Recovery.RecoverRoomSkins(Load(model), out var diagnostics);
            Assert.True(cluster != null, string.Join(" ", diagnostics.All.Select(d => d.Message)));

            var panels = cluster.GetPanels();
            int Count(PanelType type) => panels.Count(p => p.PanelType == type);
            Assert.Equal(exposedFloors, Count(PanelType.FloorExposed));
            Assert.Equal(groundSlabs, Count(PanelType.SlabOnGrade));
            Assert.Equal(roofs, Count(PanelType.Roof));
            Assert.Equal(outsideWalls, Count(PanelType.WallExternal));
            Assert.Equal(sharedWalls, Count(PanelType.WallInternal));
            Assert.Equal(exposedFloors + groundSlabs + roofs + outsideWalls + sharedWalls, panels.Count);
        }

        // The Grasshopper SolveRooms component goes through the workflow, not through RecoverRoomSkins.
        [SkippableTheory]
        [InlineData("Generic-SplitLevels")]
        [InlineData("Generic-LShape-PitchedRoof-Audited")]
        [InlineData("Generic-NarrowShaft")]
        public void SolveAligned_TiltedOutlineModel_KeepsUprightTypes(string model)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            List<string> Solve(double degrees)
            {
                var solved = RoomWorkflow.SolveAligned(Tilt(Load(model), "Y", degrees), RoomMethod.Auto, 0, false, null);
                Assert.True(solved.Cluster != null, solved.Failure);
                Assert.Equal(RoomMethod.RoomSkins, solved.Method);
                return solved.Cluster.GetPanels().Select(p => $"{p.PanelType} {p.GetFace3D().GetArea():0.00}")
                    .OrderBy(x => x, StringComparer.Ordinal).ToList();
            }

            Assert.Equal(Solve(0), Solve(8.6));
        }

        // Generic-SplitLevels merges its 0.15 m step at this bucket. The other two models have nothing to merge.
        [SkippableTheory]
        [InlineData("Generic-SplitLevels", 8.6)]
        [InlineData("Generic-SplitLevels", 85)]
        [InlineData("Generic-LShape-PitchedRoof-Audited", 8.6)]
        [InlineData("Generic-LShape-PitchedRoof-Audited", 85)]
        [InlineData("Generic-NarrowShaft", 8.6)]
        [InlineData("Generic-NarrowShaft", 85)]
        public void SolveAligned_TiltedOutlineModelWithBucket_KeepsUprightTypesAndMessages(string model, double degrees)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");
            var upright = RoomWorkflow.SolveAligned(Tilt(Load(model), "X", 0), RoomMethod.Auto, 0, false, null, .21);
            var tilted = RoomWorkflow.SolveAligned(Tilt(Load(model), "X", degrees), RoomMethod.Auto, 0, false, null, .21);

            Assert.True(tilted.Cluster != null, tilted.Failure);
            Assert.Equal(Types(upright.Cluster), Types(tilted.Cluster));
            Assert.Equal(upright.Warnings, tilted.Warnings);
            Assert.DoesNotContain("typed as", tilted.Alignment ?? "");
        }

        private static readonly Vector3D Up85 = new Vector3D(0, -System.Math.Sin(85 * System.Math.PI / 180), System.Math.Cos(85 * System.Math.PI / 180));

        // Two rooms under one 30 degree roof, floors 0.15 m apart, tilted by 85 degrees so that the building's vertical is
        // Up85. The roof has then passed vertical and its world normal points down.
        private static List<Panel> StepUnderPitchedRoof(bool outlines, double lift)
        {
            Point3D P(double x, double y, double z) => new Point3D(x, Up85.Z * y + Up85.Y * z, -Up85.Y * y + Up85.Z * z + lift);
            Panel Face(PanelType type, params Point3D[] points) => Analytical.Create.Panel((Construction)null, type, new Face3D(new Polygon3D(points)));
            double depth = 4, step = .15, high = 3 + depth * System.Math.Tan(System.Math.PI / 6);
            var panels = new List<Panel>();
            for (int room = 0; room < 2; room++)
            {
                double skin = room == 0 ? 3.85 : 4.15, low = room * step;
                double from = room == 0 ? 0 : outlines ? 4 : skin, to = room == 1 ? 8 : outlines ? 4 : skin;
                panels.Add(Face(PanelType.Floor, P(from, 0, low), P(from, depth, low), P(to, depth, low), P(to, 0, low)));
                panels.Add(Face(PanelType.Roof, P(from, 0, 3), P(to, 0, 3), P(to, depth, high), P(from, depth, high)));
                panels.Add(Face(PanelType.WallExternal, P(from, 0, low), P(to, 0, low), P(to, 0, 3), P(from, 0, 3)));
                panels.Add(Face(PanelType.WallExternal, P(to, depth, low), P(from, depth, low), P(from, depth, high), P(to, depth, high)));

                void Side(PanelType type, bool right, params Point3D[] points) =>
                    panels.Add(Face(type, right ? points : Enumerable.Reverse(points).ToArray()));
                Side(PanelType.WallExternal, room == 1, P(room * 8, 0, low), P(room * 8, depth, low), P(room * 8, depth, high), P(room * 8, 0, 3));
                double foot = outlines ? step : low;
                Side(PanelType.WallInternal, room == 0, P(skin, 0, foot), P(skin, depth, foot), P(skin, depth, high), P(skin, 0, 3));
                if (outlines && room == 0)
                    Side(PanelType.WallExternal, true, P(4, 0, 0), P(4, depth, 0), P(4, depth, step), P(4, 0, step));
            }
            return panels;
        }

        [SkippableTheory]
        [InlineData(true, 0, 100, PanelType.Roof)]
        [InlineData(true, .21, 100, PanelType.Roof)]
        [InlineData(false, 0, 100, PanelType.Roof)]
        [InlineData(false, .21, 100, PanelType.Roof)]
        [InlineData(true, 0, -50, PanelType.UndergroundCeiling)]
        [InlineData(true, .21, -50, PanelType.UndergroundCeiling)]
        [InlineData(false, 0, -50, PanelType.UndergroundCeiling)]
        [InlineData(false, .21, -50, PanelType.UndergroundCeiling)]
        public void SolveAligned_RoofTiltedPastVertical_StaysARoof(bool outlines, double bucket, double lift, PanelType expected)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var solved = RoomWorkflow.SolveAligned(StepUnderPitchedRoof(outlines, lift), RoomMethod.Auto, 0, false, null, bucket);

            Assert.True(solved.Cluster != null, solved.Failure);
            Assert.Equal(RoomMethod.RoomSkins, solved.Method);
            var roofs = solved.Cluster.GetPanels().Where(p => p.PanelType == expected).ToList();
            Assert.Equal(2, roofs.Count);
            // The normal still points out of the room, along the building's own vertical.
            Assert.All(roofs, p => Assert.True(p.Normal.DotProduct(Up85) > 0 && p.Normal.Z < 0));
            Assert.All(roofs, p => Assert.Equal(Analytical.Query.DefaultConstruction(expected)?.Name, p.Construction?.Name));
            Assert.Equal(2, solved.Cluster.GetPanels().Count(p => p.PanelType == (lift > 0 ? PanelType.FloorExposed : PanelType.UndergroundSlab)));
        }
    }
}
