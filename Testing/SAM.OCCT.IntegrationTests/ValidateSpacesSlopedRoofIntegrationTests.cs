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

namespace SAM.OCCT.IntegrationTests
{
    /// <summary>
    /// ValidateSpaces on the Generic L-shape pitched-roof model: SolveRooms, then the same matching the component runs. The
    /// expected Spaces are the three rooms of the model's reference file (Room A, B and C).
    /// </summary>
    public class ValidateSpacesSlopedRoofIntegrationTests
    {
        private const string Model = "Generic-LShape-PitchedRoof-Audited";

        private static List<Panel> Load() =>
            (Core.Convert.ToSAM(Path.Combine(AppContext.BaseDirectory, "Fixtures", "RoomSkins", Model + ".sam")) ?? new List<Core.IJSAMObject>())
                .SelectMany(o => o is Panel panel ? new List<Panel> { panel }
                    : o is AdjacencyCluster cluster ? cluster.GetPanels()
                    : o is AnalyticalModel analyticalModel ? analyticalModel.AdjacencyCluster?.GetPanels() ?? new List<Panel>()
                    : new List<Panel>())
                .ToList();

        private static SpaceMatchReport Validate(Vector3D move, bool withSourcePanels, List<Panel> flatRoom = null, Panel extraSourcePanel = null)
        {
            var panels = Load().Concat(flatRoom ?? new List<Panel>()).Select(x => Analytical.Create.Panel(x.Guid, x, x.GetFace3D().GetMoved(move) as Face3D)).ToList();
            var solved = RoomWorkflow.SolveAligned(panels, RoomMethod.Auto, 0, false, null);
            Assert.True(solved.Cluster != null, solved.Failure);

            var spaces = new[] { ("Room A", 2.0, 2.0), ("Room B", 11.0, 2.0), ("Room C", 7.0, 6.0), ("Flat room", 32.0, 2.0) }
                .Take(flatRoom == null ? 3 : 4)
                .Select(x => new Space(Guid.NewGuid(), x.Item1, new Point3D(x.Item2 + move.X, x.Item3 + move.Y, 1.5 + move.Z)))
                .ToList();
            var options = new SpaceMatchOptions();
            var sources = extraSourcePanel == null ? panels : panels.Append(extraSourcePanel).ToList();
            var set = ExpectedSpaceSet.Create(spaces, withSourcePanels ? sources : solved.Cluster.GetPanels(), options);
            return SpaceMatcher.Match(set, CellGeometry.FromCluster(solved.Cluster, options), null, solved.Cluster, withSourcePanels ? sources : null);
        }

        [SkippableTheory]
        [InlineData(0, 0, 0)]
        [InlineData(120, 250, 0)] // the sloped roofs' plane offsets change with the position of the model
        [InlineData(0, 0, 40)]
        public void Match_PitchedRoofRoomsWithSourcePanels_MatchesAllThree(double x, double y, double z)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var report = Validate(new Vector3D(x, y, z), true);

            Assert.True(report.Valid, string.Join(Environment.NewLine, report.ToLines()));
            Assert.Equal(3, report.SpaceMatches.Count(m => m.Outcome == SpaceMatchOutcome.Matched));
        }

        [SkippableFact]
        public void Match_PitchedRoofRoomsWithoutSourcePanels_AreNotVerifiable()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var report = Validate(new Vector3D(0, 0, 0), false);

            Assert.False(report.Valid);
            Assert.All(report.SpaceMatches, m => Assert.Equal(SpaceMatchOutcome.SpanNotVerifiable, m.Outcome));
        }

        [SkippableFact]
        public void Match_PitchedRoofRoomMissingItsCeiling_IsIncorrectlyBounded()
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            // The source panels have a ceiling in Room A only, which the solved cluster does not have.
            var ceiling = Analytical.Create.Panel((Construction)null, PanelType.Ceiling, new Face3D(new Polygon3D(new List<Point3D>
            {
                new Point3D(0, 0, 2.5), new Point3D(8, 0, 2.5), new Point3D(8, 4, 2.5), new Point3D(0, 4, 2.5)
            })));

            var report = Validate(new Vector3D(0, 0, 0), true, null, ceiling);

            Assert.False(report.Valid);
            var wrong = Assert.Single(report.SpaceMatches, m => m.Outcome != SpaceMatchOutcome.Matched);
            Assert.Equal("Room A", wrong.Name);
            Assert.Equal(SpaceMatchOutcome.IncorrectlyBounded, wrong.Outcome);
        }

        [SkippableTheory]
        [InlineData(0, 0, 0, true)]
        [InlineData(120, 250, 0, true)]
        [InlineData(0, 0, 40, true)]
        [InlineData(0, 0, 0, false)]
        public void Match_FlatRoomBesidePitchedRoofRooms_IsMatched(double x, double y, double z, bool withSourcePanels)
        {
            Skip.IfNot(NativeProbe.Available, "Native SAM.Occt.Native library is not available.");

            var report = Validate(new Vector3D(x, y, z), withSourcePanels, FlatRoom());

            string lines = string.Join(Environment.NewLine, report.ToLines());
            Assert.Equal(4, report.SpaceMatches.Count);
            Assert.True(report.SpaceMatches.Single(m => m.Name == "Flat room").Outcome == SpaceMatchOutcome.Matched, lines);
            Assert.All(report.SpaceMatches.Where(m => m.Name != "Flat room"),
                m => Assert.Equal(withSourcePanels ? SpaceMatchOutcome.Matched : SpaceMatchOutcome.SpanNotVerifiable, m.Outcome));
            Assert.Equal(withSourcePanels, report.Valid);
        }

        /// <summary>A flat-roofed 4 x 4 x 4.2 m room beside the pitched-roof building; the roofs' plane offsets are 3.560 and 4.747.</summary>
        private static List<Panel> FlatRoom()
        {
            Point3D P(double x, double y, double z) => new Point3D(30 + x, y, z);
            Panel Face(PanelType panelType, params Point3D[] points) =>
                Analytical.Create.Panel((Construction)null, panelType, new Face3D(new Polygon3D(points.ToList())));

            return new List<Panel>
            {
                Face(PanelType.Floor, P(0, 0, 0), P(4, 0, 0), P(4, 4, 0), P(0, 4, 0)),
                Face(PanelType.Roof, P(0, 0, 4.2), P(4, 0, 4.2), P(4, 4, 4.2), P(0, 4, 4.2)),
                Face(PanelType.Wall, P(0, 0, 0), P(4, 0, 0), P(4, 0, 4.2), P(0, 0, 4.2)),
                Face(PanelType.Wall, P(4, 0, 0), P(4, 4, 0), P(4, 4, 4.2), P(4, 0, 4.2)),
                Face(PanelType.Wall, P(4, 4, 0), P(0, 4, 0), P(0, 4, 4.2), P(4, 4, 4.2)),
                Face(PanelType.Wall, P(0, 4, 0), P(0, 0, 0), P(0, 0, 4.2), P(0, 4, 4.2))
            };
        }
    }
}
