// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical;
using SAM.Core;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Recovery = SAM.Analytical.OCCT.Solver.Create;

namespace SAM.OCCT.UnitTests
{
    public class DeclaredPanelRecoveryTests
    {
        private static Panel Wall(double x, string position, bool reverse = false, double thickness = .2)
        {
            var points = new List<Point3D>
            {
                new Point3D(x, 0, 0), new Point3D(x, 4, 0), new Point3D(x, 4, 3), new Point3D(x, 0, 3)
            };
            if (reverse)
                points.Reverse();
            var construction = new Construction("Partition", new[] { new ConstructionLayer("Core", thickness) });
            var panel = Analytical.Create.Panel(construction, PanelType.WallInternal, new Face3D(new Polygon3D(points)));
            if (position != null)
            {
                var set = new ParameterSet("Input");
                set.Add("SurfacePosition", position);
                panel.Add(set);
            }
            return panel;
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Unknown")]
        [InlineData("RoomSideSurfaceWrong")]
        public void RecoverDeclaredPanels_UndeclaredPosition_RefusesBeforeNative(string position)
        {
            var result = Recovery.RecoverDeclaredPanels(new[] { Wall(0, position) }, out var diagnostics);

            Assert.Null(result);
            Assert.Contains("SurfacePosition", Assert.Single(diagnostics.OfCode(DiagnosticCode.PanelRecoveryRefused)).Message);
        }

        [Fact]
        public void RecoverDeclaredPanels_ConflictingDeclarations_Refuses()
        {
            var panel = Wall(0, "RoomSideSurface");
            var set = new ParameterSet(System.Guid.NewGuid(), "Other");
            set.Add("SurfacePosition", "AnalyticalBoundary");
            panel.Add(set);

            Assert.Null(Recovery.RecoverDeclaredPanels(new[] { panel }, out var diagnostics));
            Assert.Contains("SurfacePosition", diagnostics.All.Single().Message);
        }

        [Theory]
        [InlineData(.2, true, .2)]
        [InlineData(.1, false, .2)]
        [InlineData(.3, false, .4)]
        public void RecoverDeclaredPanels_InconsistentSkins_RefusesWithoutMovingSources(double gap, bool inverted, double thickness)
        {
            var left = Wall(0, "RoomSideSurface", inverted);
            var right = Wall(gap, "RoomSideSurface", !inverted, thickness);

            Assert.Null(Recovery.RecoverDeclaredPanels(new[] { left, right }, out var diagnostics));
            Assert.Contains("opposite skin", diagnostics.All.Single().Message);
            Assert.Equal(0, left.GetFace3D().GetCentroid().X, 8);
            Assert.Equal(gap, right.GetFace3D().GetCentroid().X, 8);
        }

        [Fact]
        public void RecoverDeclaredPanels_IsolatedFace_RefusesWithoutEdgeEvidence()
        {
            Assert.Null(Recovery.RecoverDeclaredPanels(new[] { Wall(0, "AnalyticalReferencePlane") }, out var diagnostics));
            Assert.Contains("support", diagnostics.All.Single().Message);
        }
    }
}
