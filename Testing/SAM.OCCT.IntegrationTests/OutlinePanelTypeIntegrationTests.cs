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
    }
}
