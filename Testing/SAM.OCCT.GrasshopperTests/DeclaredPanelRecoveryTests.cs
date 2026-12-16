// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using SAM.Analytical;
using SAM.Analytical.Grasshopper;
using SAM.Analytical.Grasshopper.OCCT;
using SAM.Core;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using Recorder = SAM.OCCT.GrasshopperTests.CreateShellsSewGuardComponentTests.RecordingDataAccess;

namespace SAM.OCCT.GrasshopperTests
{
    public class DeclaredPanelRecoveryTests
    {
        private static readonly string[] Inputs = { "_panels", "_run", "_joinRoomSkins_" };
        private static readonly string[] Outputs = { "AdjacencyCluster", "Diagnostics", "Successful" };
        private static readonly int[] Levels = { 10, 13 };

        [Fact]
        public void RecoverDeclaredPanels_NewComponent_IsExplicitlyOptIn()
        {
            var component = new SAMOCCTRecoverDeclaredPanels();
            Assert.Equal(new Guid("0bdecd80-6e68-4058-b939-7f8f9fb34c75"), component.ComponentGuid);
            Assert.Equal("SAMOCCT.RecoverDeclaredPanels", component.Name);
            Assert.Equal(Inputs, component.Params.Input.Select(p => p.Name));
            Assert.Equal(GH_ParamAccess.list, component.Params.Input[0].Access);
            var run = Assert.IsType<global::Grasshopper.Kernel.Parameters.Param_Boolean>(component.Params.Input[1]);
            Assert.False(run.PersistentData.get_DataItem(new GH_Path(0), 0).Value);
            Assert.Equal(Outputs, component.Params.Output.Select(p => p.Name));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SolveInstance_NoSurfaceDeclaration_NeverPublishesCluster(bool run)
        {
            var outputs = Run(run, false);

            Assert.False((bool)outputs[2]);
            Assert.False(outputs.ContainsKey(0));
            if (run)
                Assert.Contains((IEnumerable<string>)outputs[1], text => text.Contains("SurfacePosition"));
            else
                Assert.False(outputs.ContainsKey(1));
        }

        [SkippableFact]
        public void SolveInstance_DeclaredRoom_OutputsCluster()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            var outputs = Run(true, true);

            Assert.True((bool)outputs[2]);
            var cluster = Assert.IsType<GooAdjacencyCluster>(outputs[0]).Value;
            Assert.Single(cluster.GetSpaces());
            Assert.Equal(6, cluster.GetPanels().Count);
        }

        [SkippableFact]
        public void SolveInstance_OptInRoomSkins_DoesNotRequireDeclarations()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");
            var outputs = Run(true, false, true);
            Assert.True((bool)outputs[2]);
            Assert.Single(Assert.IsType<GooAdjacencyCluster>(outputs[0]).Value.GetSpaces());
        }

        private static Dictionary<int, object> Run(bool run, bool declared, bool join = false)
        {
            var component = new SAMOCCTRecoverDeclaredPanels();
            var points = new[] { (0, 0), (4, 0), (4, 3), (0, 3) }
                .SelectMany(p => Levels.Select(z => new Point3D(p.Item1, p.Item2, z))).ToArray();
            var faces = new[] { new[] { 6, 4, 2, 0 }, new[] { 1, 3, 5, 7 }, new[] { 0, 2, 3, 1 },
                new[] { 2, 4, 5, 3 }, new[] { 4, 6, 7, 5 }, new[] { 6, 0, 1, 7 } };
            var panels = faces.Select((indices, index) =>
            {
                var face = new Face3D(new Polygon3D(indices.Select(i => points[i])));
                var type = index == 0 ? PanelType.FloorExposed : index == 1 ? PanelType.Roof : PanelType.WallExternal;
                var panel = Analytical.Create.Panel(new Construction("Test"), type, face);
                if (declared)
                {
                    var set = new ParameterSet("Input");
                    set.Add("SurfacePosition", "AnalyticalBoundary");
                    panel.Add(set);
                }
                return new GooPanel(panel);
            }).ToList();
            component.Params.Input[0].AddVolatileDataList(new GH_Path(0), panels);
            component.Params.Input[1].AddVolatileDataList(new GH_Path(0), new[] { new GH_Boolean(run) });

            component.Params.Input[2].AddVolatileDataList(new GH_Path(0), new[] { new GH_Boolean(join) });
            var iterator = typeof(GH_Component).GetNestedType("GH_StructureIterator", BindingFlags.NonPublic | BindingFlags.Public);
            var access = DispatchProxy.Create<IGH_DataAccess, Recorder>();
            var recorder = (Recorder)(object)access;
            recorder.Inner = (IGH_DataAccess)Activator.CreateInstance(iterator, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance,
                null, new object[] { component }, null);
            typeof(GH_Component).GetMethod("SolveInstance", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(component, new object[] { access });
            return recorder.Outputs;
        }
    }
}
