// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors


using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Linq;
using Xunit;

namespace SAM.OCCT.UnitTests
{
    public class RoomWorkflowTests
    {
        [Theory]
        [InlineData(-1, 0)]
        [InlineData(7, 0)]
        [InlineData(0, -1)]
        public void RejectsUnknownSettingsBeforeSolving(int method, int count)
        {
            var result = RoomWorkflow.Solve(null, (RoomMethod)method, count);
            Assert.Null(result.Cluster);
            Assert.Contains("workflow", result.Failure);
        }

        [Fact]
        public void DuplicateIdentityStopsBeforeNativeBuild()
        {
            var face = new Face3D(new Polygon3D(new[] { new Point3D(0,0,0), new Point3D(0,3,0), new Point3D(0,3,3) }));
            var panel = Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, face);
            var result = RoomWorkflow.Solve(Enumerable.Repeat(panel, 4));
            Assert.Null(result.Cluster);
            Assert.Contains(panel.Guid.ToString(), result.Failure);
        }
    }
}
