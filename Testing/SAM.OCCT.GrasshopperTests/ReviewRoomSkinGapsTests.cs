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
    public class ReviewRoomSkinGapsTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SolveInstance_ReviewOnly_AlignsPairOutputs(bool run)
        {
            var component = new SAMOCCTReviewRoomSkinGaps();
            Assert.Equal(new Guid("7f2eb387-3ce0-4be6-b0a2-80216b305bca"), component.ComponentGuid);
            Assert.Equal(new[] { "_panels", "_run", "_searchDistance_", "_includeCovered_" }, component.Params.Input.Select(p => p.Name));
            Assert.Equal(new[] { "First", "Second", "Gaps", "TrialBuckets", "Review", "Diagnostics" },
                component.Params.Output.Select(p => p.Name));
            var panels = new[] { 0.0, .53 }.Select(x =>
            {
                var face = new Face3D(new Polygon3D(new[] { new Point3D(x,0,0), new Point3D(x,3,0),
                    new Point3D(x,3,3), new Point3D(x,0,3) }));
                return new GooPanel(Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, face));
            }).ToList();
            component.Params.Input[0].AddVolatileDataList(new GH_Path(0), panels);
            component.Params.Input[1].AddVolatileDataList(new GH_Path(0), new[] { new GH_Boolean(run) });
            component.Params.Input[2].AddVolatileDataList(new GH_Path(0), new[] { new GH_Number(.75) });
            component.Params.Input[3].AddVolatileDataList(new GH_Path(0), new[] { new GH_Boolean(false) });
            var iterator = typeof(GH_Component).GetNestedType("GH_StructureIterator", BindingFlags.NonPublic | BindingFlags.Public);
            var access = DispatchProxy.Create<IGH_DataAccess, Recorder>();
            var recorder = (Recorder)(object)access;
            recorder.Inner = (IGH_DataAccess)Activator.CreateInstance(iterator, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance,
                null, new object[] { component }, null);
            typeof(GH_Component).GetMethod("SolveInstance", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(component, new object[] { access });
            var outputs = recorder.Outputs;
            if (!run) { Assert.Empty(outputs); return; }
            var first = Assert.Single((IEnumerable<GooPanel>)outputs[0]).Value;
            var second = Assert.Single((IEnumerable<GooPanel>)outputs[1]).Value;
            Assert.NotEqual(first.Guid, second.Guid);
            Assert.Equal(.53, Assert.Single((IEnumerable<double>)outputs[2]), 6);
            Assert.Contains("check only", Assert.Single((IEnumerable<string>)outputs[3]));
            Assert.Contains(first.Guid.ToString(), Assert.Single((IEnumerable<string>)outputs[4]));
            Assert.Contains("No changes", Assert.Single((IEnumerable<string>)outputs[5]));
        }
    }
}
