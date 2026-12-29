// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using SAM.Analytical;
using SAM.Analytical.Grasshopper;
using SAM.Analytical.Grasshopper.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using Recorder = SAM.OCCT.GrasshopperTests.CreateShellsSewGuardComponentTests.RecordingDataAccess;

namespace SAM.OCCT.GrasshopperTests
{
    public class SolveRoomsTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SolveInstance_InvalidBuildingOrRunFalse_PublishesNoCluster(bool run)
        {
            var component = new SAMOCCTSolveRooms();
            Assert.Equal(new[] { "_panels", "_run", "_workflow_", "_expectedRooms_", "_closeGaps_" }, component.Params.Input.Select(p => p.Name));
            Assert.Equal(new[] { "AdjacencyCluster", "Diagnostics", "Successful", "Workflow", "RoomCount", "SharedWalls" },
                component.Params.Output.Select(p => p.Name));
            var path = new GH_Path(0);
            var face = new Face3D(new Polygon3D(new[] { new Point3D(0,0,0), new Point3D(0,3,0), new Point3D(0,3,3) }));
            var panel = new GooPanel(Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, face));
            component.Params.Input[0].AddVolatileDataList(path, Enumerable.Repeat(panel, 4).ToList());
            component.Params.Input[1].AddVolatileDataList(path, new[] { new GH_Boolean(run) });
            component.Params.Input[2].AddVolatileDataList(path, new[] { new GH_Integer(0) });
            component.Params.Input[3].AddVolatileDataList(path, new[] { new GH_Integer(0) });
            var outputs = Run(component);
            Assert.False((bool)outputs[2]);
            Assert.False(outputs.ContainsKey(0));
            Assert.Equal(run, outputs.ContainsKey(1));
        }

        [Fact]
        public void SolveInstance_CloseGapsOnRefusedInput_KeepsRefusalWithoutRetry()
        {
            // Arrange: four walls, physical thickness on the first only. Auto refuses the mixed preparation stage.
            var component = new SAMOCCTSolveRooms();
            Assert.Equal("1.3.2", component.LatestComponentVersion);
            var close = component.Params.Input[4];
            Assert.True(close.Optional);
            var path = new GH_Path(0);
            var panels = Enumerable.Range(0, 4).Select(i =>
            {
                var face = new Face3D(new Polygon3D(new[] { new Point3D(i, 0, 0), new Point3D(i, 3, 0), new Point3D(i, 3, 3) }));
                var panel = Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, face);
                if (i == 0) Assert.True(panel.SetValue(PanelSourceParameter.PhysicalThickness, .2));
                return new GooPanel(panel);
            }).ToList();
            component.Params.Input[0].AddVolatileDataList(path, panels);
            component.Params.Input[1].AddVolatileDataList(path, new[] { new GH_Boolean(true) });
            component.Params.Input[2].AddVolatileDataList(path, new[] { new GH_Integer(0) });
            component.Params.Input[3].AddVolatileDataList(path, new[] { new GH_Integer(0) });
            close.AddVolatileDataList(path, new[] { new GH_Boolean(true) });

            // Act
            var outputs = Run(component);

            // Assert
            Assert.False((bool)outputs[2]);
            Assert.False(outputs.ContainsKey(0));
            Assert.Equal("Auto", outputs[3]);
            var diagnostics = ((System.Collections.IEnumerable)outputs[1]).Cast<object>().Select(o => o?.ToString()).ToList();
            Assert.Contains(diagnostics, d => d.Contains("Ambiguous preparation stage."));
            Assert.Contains(diagnostics, d => d.Contains("Gap closing not attempted. The input was refused before solving."));
            Assert.DoesNotContain(diagnostics, d => d.Contains("Applied") && d.Contains("bucket trial"));
        }

        private static Dictionary<int, object> Run(SAMOCCTSolveRooms component)
        {
            var iterator = typeof(GH_Component).GetNestedType("GH_StructureIterator", BindingFlags.NonPublic | BindingFlags.Public);
            var access = DispatchProxy.Create<IGH_DataAccess, Recorder>();
            var recorder = (Recorder)(object)access;
            recorder.Inner = (IGH_DataAccess)Activator.CreateInstance(iterator, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance,
                null, new object[] { component }, null);
            typeof(GH_Component).GetMethod("SolveInstance", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(component, new object[] { access });
            return recorder.Outputs;
        }

        [Fact]
        public void SolveRooms_Alignment_IsVoluntaryAfterCloseGaps()
        {
            var component = new SAMOCCTSolveRooms();
            var side = GH_ParameterSide.Input;
            Assert.Equal(5, component.Params.Input.Count);
            Assert.True(component.CanInsertParameter(side, 5));
            var port = component.CreateParameter(side, 5);
            Assert.Equal(new Guid("4829316b-3364-4132-9440-3fae81c62063"), component.ComponentGuid);
            Assert.Equal("_alignment_", port.Name);
            Assert.True(port.Optional);
            Assert.Equal(GH_ParamAccess.item, port.Access);
            component.Params.RegisterInputParam(port);
            Assert.True(component.CanInsertParameter(side, 6));
            var bucket = Assert.IsType<Grasshopper.Kernel.Parameters.Param_Number>(component.CreateParameter(side, 6));
            Assert.Equal("bucketBetweenLevels_", bucket.Name);
            Assert.True(bucket.Optional);
            Assert.Equal(GH_ParamAccess.item, bucket.Access);
            Assert.Equal(0, bucket.PersistentDataCount);
            Assert.Contains("[m]", bucket.Description);
            Assert.Contains("Off when absent or 0. This differs from Solve3D, where the default is 0.21.", bucket.Description);
        }
    }
}
