// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using SAM.Analytical;
using SAM.Analytical.Grasshopper;
using SAM.Analytical.Grasshopper.OCCT;
using SAM.Geometry.Grasshopper.OCCT;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using Recorder = SAM.OCCT.GrasshopperTests.CreateShellsSewGuardComponentTests.RecordingDataAccess;

namespace SAM.OCCT.GrasshopperTests
{
    /// <summary>
    /// The documented chain wired component to component on the three Generic models: ReviewRoomSkinGaps, SolveRooms,
    /// MergeSmallSpaces, MergeCoplanarAdjacencyCluster, ValidateSpaces, then CreateAdjacencyClusterByShells, Validate and
    /// ShellsRepair on the room shells.
    /// </summary>
    public class GenericChainComponentTests
    {
        [SkippableTheory]
        [InlineData("Generic-LShape-PitchedRoof-Audited", 3, 4, 19)]
        [InlineData("Generic-NarrowShaft", 3, 2, 16)]
        [InlineData("Generic-SplitLevels", 2, 1, 12)]
        public void Chain_GenericModel_KeepsRoomsAndPanelsAndValidates(string model, int rooms, int sharedWalls, int panelCount)
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange
            var source = (Core.Convert.ToSAM(Path.Combine(AppContext.BaseDirectory, "Fixtures", "RoomSkins", model + ".sam")) ?? new List<Core.IJSAMObject>())
                .SelectMany(o => o is Panel panel ? new List<Panel> { panel }
                    : o is AdjacencyCluster cluster ? cluster.GetPanels()
                    : o is AnalyticalModel analyticalModel ? analyticalModel.AdjacencyCluster?.GetPanels() ?? new List<Panel>()
                    : new List<Panel>())
                .ToList();
            var panels = source.Select(x => (IGH_Goo)new GooPanel(x)).ToArray();
            var spaces = Rooms(model).Select(x => (IGH_Goo)new GooSpace(x)).ToArray();

            // Act / Assert: the gap review passes the panels through.
            var review = Run(new SAMOCCTReviewRoomSkinGaps(), ("_panels", panels), ("_run", On()));
            var reviewed = Items(review["Panels"]).Cast<IGH_Goo>().ToArray();
            Assert.Equal(source.Count, reviewed.Length);
            Assert.Empty(Items(review["Gaps"]));

            var solved = Run(new SAMOCCTSolveRooms(), ("_panels", reviewed), ("_run", On()), ("_workflow_", Int(0)), ("_expectedRooms_", Int(rooms)));
            Assert.True((bool)solved["Successful"], string.Join(" ", Items(solved["Diagnostics"]).Cast<object>()));
            Assert.Equal(sharedWalls, solved["SharedWalls"]);
            var cluster = (GooAdjacencyCluster)solved["AdjacencyCluster"];

            var small = Run(new SAMOCCTMergeSmallSpaces(), ("_adjacencyCluster", One(cluster)), ("_run", On()));
            var coplanar = Run(new SAMOCCTMergeCoplanarAdjacencyCluster(), ("_adjacencyCluster", One((IGH_Goo)small["adjacencyCluster"])), ("_run", On()));
            var merged = (GooAdjacencyCluster)coplanar["AdjacencyCluster"];
            Assert.Empty(Items(small["mergedSpaces"]));
            Assert.Equal(rooms, merged.Value.GetSpaces().Count);
            Assert.Equal(panelCount, merged.Value.GetPanels().Count);

            var validate = new SAMOCCTValidateSpaces();
            Insert(validate, 2, "sourcePanels_");
            var checkedSpaces = Run(validate, ("_adjacencyCluster", One(merged)), ("_expectedSpaces", spaces), ("sourcePanels_", panels), ("_run", On()));
            Assert.True((bool)checkedSpaces["Valid"], string.Join(Environment.NewLine, Items(checkedSpaces["Report"]).Cast<object>()));

            var shells = merged.Value.GetShells().Select(x => (IGH_Goo)new GH_ObjectWrapper(x)).ToArray();
            var byShells = Run(new SAMOCCTCreateAdjacencyClusterByShells(), ("_shells", shells), ("_run", On()));
            var rebuilt = ((GooAdjacencyCluster)byShells["AdjacencyCluster"]).Value;
            Assert.Equal(rooms, rebuilt.GetSpaces().Count);
            Assert.Equal(panelCount, rebuilt.GetPanels().Count);

            var geometry = Run(new SAMOCCTValidate(), ("_geometry", shells), ("_run", On()));
            Assert.True((bool)geometry["IsValid"]);
            Assert.True((bool)geometry["IsWatertight"]);

            var repair = Run(new SAMOCCTShellsRepair(), ("_shells", shells), ("_run", On()));
            Assert.True((bool)repair["Successful"]);
            Assert.Equal(rooms, Items(repair["Shells"]).Count());
        }

        private static List<Space> Rooms(string model)
        {
            var rooms = model.Contains("LShape") ? new[] { ("Room A", 2.0, 2.0, 1.5), ("Room B", 11.0, 2.0, 1.5), ("Room C", 7.0, 6.0, 1.5) }
                : model.Contains("NarrowShaft") ? new[] { ("A", 2.0, 1.5, 11.5), ("S", 4.15, 1.5, 11.5), ("B", 6.3, 1.5, 11.5) }
                : new[] { ("A", 2.0, 2.0, 11.5), ("B", 6.0, 2.0, 11.575) };
            return rooms.Select(x => new Space(Guid.NewGuid(), x.Item1, new Point3D(x.Item2, x.Item3, x.Item4))).ToList();
        }

        private static IGH_Goo[] One(IGH_Goo value) => new[] { value };

        private static IGH_Goo[] On() => One(new GH_Boolean(true));

        private static IGH_Goo[] Int(int value) => One(new GH_Integer(value));

        private static IEnumerable<object> Items(object value) => ((System.Collections.IEnumerable)value).Cast<object>();

        // Adds a hidden (voluntary) input, as zoom + does on the canvas.
        private static void Insert(GH_Component component, int index, string name)
        {
            var port = ((IGH_VariableParameterComponent)component).CreateParameter(GH_ParameterSide.Input, index);
            Assert.Equal(name, port.Name);
            component.Params.RegisterInputParam(port, index);
            component.Params.OnParametersChanged();
        }

        private static Dictionary<string, object> Run(GH_Component component, params (string Name, IGH_Goo[] Values)[] inputs)
        {
            foreach (var input in inputs)
            {
                component.Params.Input[component.Params.IndexOfInputParam(input.Name)].AddVolatileDataList(new GH_Path(0), input.Values.ToList());
            }

            Type iterator = typeof(GH_Component).GetNestedType("GH_StructureIterator", BindingFlags.NonPublic | BindingFlags.Public);
            IGH_DataAccess access = DispatchProxy.Create<IGH_DataAccess, Recorder>();
            Recorder recorder = (Recorder)(object)access;
            recorder.Inner = (IGH_DataAccess)Activator.CreateInstance(iterator, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, new object[] { component }, null);
            component.GetType().GetMethod("BeforeSolveInstance", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, null);
            component.GetType().GetMethod("SolveInstance", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, new object[] { access });
            return recorder.Outputs.ToDictionary(x => component.Params.Output[x.Key].Name, x => x.Value);
        }
    }
}
