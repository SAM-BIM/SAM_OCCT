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
using ContextMenuStrip = System.Windows.Forms.ContextMenuStrip;
using ToolStripMenuItem = System.Windows.Forms.ToolStripMenuItem;
using GH_IO.Serialization;
using Xunit;
using Recorder = SAM.OCCT.GrasshopperTests.CreateShellsSewGuardComponentTests.RecordingDataAccess;

namespace SAM.OCCT.GrasshopperTests
{
    public class ReviewRoomSkinGapsTests
    {
        private static List<Panel> Partition()
        {
            var panels = new List<Panel>();
            void Add(params Point3D[] pts) => panels.Add(Analytical.Create.Panel(new Construction("Test"), PanelType.Wall, new Face3D(new Polygon3D(pts))));
            foreach (var x in new[] { 0.0, .53 })
            {
                Add(new Point3D(x,0,0), new Point3D(x,3,0), new Point3D(x,3,3), new Point3D(x,0,3));
                double end = x == 0 ? -3 : 3;
                foreach (var z in new[] { 0.0, 3.0 })
                    Add(new Point3D(x,0,z), new Point3D(x,3,z), new Point3D(end,3,z), new Point3D(end,0,z));
            }
            return panels;
        }

        [Fact]
        public void Menu_PreviewApproveAndClear_RetainsDecisionOnlyForMatchingSurfaces()
        {
            var c = new SAMOCCTReviewRoomSkinGaps();
            var path = new GH_Path(0);
            var panels = Partition();
            c.Params.Input[0].AddVolatileDataList(path, panels.Select(p => new GooPanel(p)).ToList());
            c.Params.Input[1].AddVolatileData(path, 0, new GH_Boolean(true));
            c.Params.Input[2].AddVolatileData(path, 0, new GH_Number(.75));
            c.Params.Input[3].AddVolatileData(path, 0, new GH_Boolean(false));
            c.Params.Input[4].AddVolatileData(path, 0, new GH_Boolean(false));
            Run(c);

            ContextMenuStrip Menu()
            {
                var menu = new ContextMenuStrip();
                typeof(SAMOCCTReviewRoomSkinGaps).GetMethod("AppendAdditionalComponentMenuItems",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(c, new object[] { menu });
                return menu;
            }
            using (var menu = Menu())
            {
                var pick = menu.Items.OfType<ToolStripMenuItem>().Single(x => x.Text == "Preview gap");
                Assert.Single(pick.DropDownItems.OfType<ToolStripMenuItem>()).PerformClick();
            }
            using (var menu = Menu())
                menu.Items.OfType<ToolStripMenuItem>().Single(x => x.Text == "Approve gap 1").PerformClick();

            var saved = new GH_LooseChunk("Gap review");
            Assert.True(c.Write(saved));
            var restored = new SAMOCCTReviewRoomSkinGaps();
            Assert.True(restored.Read(saved));
            var copy = new GH_LooseChunk("Saved");
            Assert.True(restored.Write(copy));
            var key = Assert.Single(Analytical.OCCT.Solver.RoomSkinGapReview.Scan(panels).Pairs).ApprovalKey;
            Assert.Equal(key, copy.GetString("ReviewedPartitions"));
            using (var menu = Menu())
                menu.Items.OfType<ToolStripMenuItem>().Single(x => x.Text.StartsWith("Clear all saved", StringComparison.Ordinal)).PerformClick();
            var empty = new GH_LooseChunk("Cleared");
            Assert.True(c.Write(empty));
            Assert.Empty(empty.GetString("ReviewedPartitions"));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void SolveInstance_TrialRequiresBothToggleAndKey(bool apply, bool approve)
        {
            var c = new SAMOCCTReviewRoomSkinGaps();
            var variable = (IGH_VariableParameterComponent)c;
            c.Params.RegisterInputParam(variable.CreateParameter(GH_ParameterSide.Input, 5));
            c.Params.RegisterOutputParam(variable.CreateParameter(GH_ParameterSide.Output, 7));
            c.Params.OnParametersChanged();
            var panels = Partition();
            var key = Assert.Single(Analytical.OCCT.Solver.RoomSkinGapReview.Scan(panels).Pairs).ApprovalKey;
            var path = new GH_Path(0);
            c.Params.Input[0].AddVolatileDataList(path, panels.Select(p => new GooPanel(p)).ToList());
            c.Params.Input[1].AddVolatileData(path, 0, new GH_Boolean(true));
            c.Params.Input[2].AddVolatileData(path, 0, new GH_Number(.75));
            c.Params.Input[3].AddVolatileData(path, 0, new GH_Boolean(false));
            c.Params.Input[4].AddVolatileData(path, 0, new GH_Boolean(apply));
            if (approve) c.Params.Input[5].AddVolatileData(path, 0, new GH_String(key));
            var outputs = Run(c);
            var result = ((IEnumerable<GooPanel>)outputs[6]).Select(p => (Panel)p.Value).ToList();
            Assert.Equal(panels.Select(p => p.Guid), result.Select(p => p.Guid));
            Assert.Equal(key, Assert.Single((IEnumerable<string>)outputs[7]));
            Assert.Equal(apply && approve ? 0 : 1, Analytical.OCCT.Solver.RoomSkinGapReview.Scan(result).Pairs.Count);
            Assert.Single(Analytical.OCCT.Solver.RoomSkinGapReview.Scan(panels).Pairs);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SolveInstance_ReviewOnly_AlignsPairOutputs(bool run)
        {
            var component = new SAMOCCTReviewRoomSkinGaps();
            Assert.Equal(new Guid("7f2eb387-3ce0-4be6-b0a2-80216b305bca"), component.ComponentGuid);
            Assert.Equal(new[] { "_panels", "_run", "_searchDistance_", "_includeCovered_", "_applyApproved_" }, component.Params.Input.Select(p => p.Name));
            Assert.Equal(new[] { "First", "Second", "Gaps", "TrialBuckets", "Review", "Diagnostics", "Panels" },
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
            component.Params.Input[4].AddVolatileDataList(new GH_Path(0), new[] { new GH_Boolean(false) });
            var outputs = Run(component);
            Assert.Equal(panels.Select(p => p.Value.Guid), ((IEnumerable<GooPanel>)outputs[6]).Select(p => p.Value.Guid));
            if (!run) { Assert.Single(outputs); return; }
            var first = Assert.Single((IEnumerable<GooPanel>)outputs[0]).Value;
            var second = Assert.Single((IEnumerable<GooPanel>)outputs[1]).Value;
            Assert.NotEqual(first.Guid, second.Guid);
            Assert.Equal(.53, Assert.Single((IEnumerable<double>)outputs[2]), 6);
            Assert.Contains("check only", Assert.Single((IEnumerable<string>)outputs[3]));
            Assert.Contains("Gap 1", Assert.Single((IEnumerable<string>)outputs[4]));
            Assert.All(component.Params.Input.Concat(component.Params.Output), p => Assert.True(p.Description.Length > 60));
            Assert.Contains("No changes", Assert.Single((IEnumerable<string>)outputs[5]));
        }
        [Fact]
        public void SolveInstance_OutputRemoved_RemainingOutputsAreFoundByName()
        {
            // Arrange: without First, every later output moves up one place
            var component = new SAMOCCTReviewRoomSkinGaps();
            component.Params.UnregisterOutputParameter(component.Params.Output[0]);
            component.Params.OnParametersChanged();
            var path = new GH_Path(0);
            component.Params.Input[0].AddVolatileDataList(path, Partition().Select(p => new GooPanel(p)).ToList());
            component.Params.Input[1].AddVolatileData(path, 0, new GH_Boolean(true));

            // Act
            var outputs = Run(component).ToDictionary(x => component.Params.Output[x.Key].Name, x => x.Value);

            // Assert
            Assert.Equal(.53, Assert.Single((IEnumerable<double>)outputs["Gaps"]), 6);
            Assert.Contains("Gap 1", Assert.Single((IEnumerable<string>)outputs["Review"]));
            Assert.Contains("No changes", Assert.Single((IEnumerable<string>)outputs["Diagnostics"]));
            Assert.False(outputs.ContainsKey("First"));
        }

        private static Dictionary<int, object> Run(SAMOCCTReviewRoomSkinGaps component)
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
    }
}
