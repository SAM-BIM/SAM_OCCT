// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using SAM.Analytical.Grasshopper;
using SAM.Analytical.Grasshopper.OCCT;
using SAM.Core.Grasshopper;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using Recorder = SAM.OCCT.GrasshopperTests.CreateShellsSewGuardComponentTests.RecordingDataAccess;

namespace SAM.OCCT.GrasshopperTests
{
    /// <summary>
    /// SAMOCCT.CreateAdjacencyClusterByShells follows the diagnostics standard: Info is filtered by the appended
    /// diagnosticDetail_ and never raises a balloon; Warnings and Errors always remain.
    /// </summary>
    public class ByShellsDiagnosticsTests
    {
        private static Shell Box(double x0, bool open = false)
        {
            double x1 = x0 + 3;
            List<Face3D> face3Ds = new List<Face3D>
            {
                NativeRuntime.Quad(x0, 0, 0, x1, 0, 0, x1, 3, 0, x0, 3, 0),
                NativeRuntime.Quad(x0, 0, 0, x1, 0, 0, x1, 0, 3, x0, 0, 3),
                NativeRuntime.Quad(x0, 3, 0, x1, 3, 0, x1, 3, 3, x0, 3, 3),
                NativeRuntime.Quad(x0, 0, 0, x0, 3, 0, x0, 3, 3, x0, 0, 3),
                NativeRuntime.Quad(x1, 0, 0, x1, 3, 0, x1, 3, 3, x1, 0, 3),
            };
            if (!open)
            {
                face3Ds.Add(NativeRuntime.Quad(x0, 0, 3, x1, 0, 3, x1, 3, 3, x0, 3, 3));
            }

            return new Shell(face3Ds);
        }

        [Fact]
        public void Inputs_ExistingOrderKept_DiagnosticDetailAppendedLast()
        {
            // Arrange
            SAMOCCTCreateAdjacencyClusterByShells component = new SAMOCCTCreateAdjacencyClusterByShells();

            // Act
            GH_SAMParam[] inputs = (GH_SAMParam[])component.GetType().GetProperty("Inputs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(component);

            // Assert
            Assert.Equal(new Guid("d6950fec-cea4-4b48-9099-8943a7765e81"), component.ComponentGuid);
            Assert.Equal(new[] { "_shells", "spaces_", "names_", "elevationGround_", "maxDistance_", "maxAngle_", "fuzzyTolerance_", "minArea_", "tolerance_", "meshInput_", "sew_", "meshDeflection_", "weldMesh_", "_run", "diagnosticDetail_" },
                inputs.Select(x => x.Param.Name));
            GH_SAMParam detail = inputs.Last();
            Assert.Equal(ParamVisibility.Voluntary, detail.ParamVisibility);
            Assert.True(detail.Param.Optional);
            Assert.Equal(0, ((GH_Integer)((global::Grasshopper.Kernel.Parameters.Param_Integer)detail.Param).PersistentData.AllData(true).Single()).Value);
        }

        [Fact]
        public void SolveInstance_NothingBecomesAShell_RaisesOneErrorAndKeepsTheLine()
        {
            // Arrange / Act
            var run = Run(null, "not geometry");

            // Assert
            Assert.False((bool)run.Outputs["Successful"]);
            Assert.StartsWith("SAM_OCCT_ANALYTICAL_SHELL_INPUT_EMPTY", Assert.Single((IEnumerable<string>)run.Outputs["Diagnostics"]));
            Assert.Single(run.Component.RuntimeMessages(GH_RuntimeMessageLevel.Error));
            Assert.Empty(run.Component.RuntimeMessages(GH_RuntimeMessageLevel.Remark));
        }

        [SkippableFact]
        public void SolveInstance_TwoRooms_SummaryFiltersInfoAndDetailDoesNotChangeTheCluster()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange / Act
            var summary = Run(null, Box(0), Box(3));
            var detailed = Run(2, Box(0), Box(3));

            // Assert
            List<string> lines = ((IEnumerable<string>)summary.Outputs["Diagnostics"]).ToList();
            List<string> allLines = ((IEnumerable<string>)detailed.Outputs["Diagnostics"]).ToList();
            Assert.Contains(lines, x => x.StartsWith("SAM_OCCT_ANALYTICAL_SHELL_SUCCESS", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, x => x.StartsWith("SAM_OCCT_TIMING_", StringComparison.Ordinal));
            Assert.Contains(allLines, x => x.StartsWith("SAM_OCCT_TIMING_TOTAL", StringComparison.Ordinal));
            Assert.All(lines, x => Assert.Contains(allLines, y => y.Split(':')[0] == x.Split(':')[0]));
            Assert.Empty(summary.Component.RuntimeMessages(GH_RuntimeMessageLevel.Remark));
            Assert.Empty(summary.Component.RuntimeMessages(GH_RuntimeMessageLevel.Error));
            foreach (var run in new[] { summary, detailed })
            {
                Assert.True((bool)run.Outputs["Successful"]);
                var cluster = ((GooAdjacencyCluster)run.Outputs["AdjacencyCluster"]).Value;
                Assert.Equal(2, cluster.GetSpaces().Count);
                Assert.Equal(11, cluster.GetPanels().Count);
            }
        }

        [SkippableFact]
        public void SolveInstance_UndefinedDetail_WarnsAndUsesSummary()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            // Arrange / Act
            var run = Run(7, Box(0));

            // Assert
            Assert.Contains((IEnumerable<string>)run.Outputs["Diagnostics"], x => x.StartsWith("SAM_OCCT_DIAGNOSTIC_DETAIL_INVALID", StringComparison.Ordinal));
            Assert.Contains(run.Component.RuntimeMessages(GH_RuntimeMessageLevel.Warning), x => x.Contains("SAM_OCCT_DIAGNOSTIC_DETAIL_INVALID"));
            Assert.True((bool)run.Outputs["Successful"]);
        }

        private static (GH_Component Component, Dictionary<string, object> Outputs) Run(int? detail, params object[] shells)
        {
            SAMOCCTCreateAdjacencyClusterByShells component = new SAMOCCTCreateAdjacencyClusterByShells();
            if (detail.HasValue)
            {
                component.Params.RegisterInputParam(((IGH_VariableParameterComponent)component).CreateParameter(GH_ParameterSide.Input, component.Params.Input.Count));
                component.Params.OnParametersChanged();
                component.Params.Input[component.Params.IndexOfInputParam("diagnosticDetail_")].AddVolatileData(new GH_Path(0), 0, new GH_Integer(detail.Value));
            }

            component.Params.Input[component.Params.IndexOfInputParam("_shells")].AddVolatileDataList(new GH_Path(0), shells.Select(x => new GH_ObjectWrapper(x)).ToList());
            component.Params.Input[component.Params.IndexOfInputParam("_run")].AddVolatileData(new GH_Path(0), 0, new GH_Boolean(true));

            Type iterator = typeof(GH_Component).GetNestedType("GH_StructureIterator", BindingFlags.NonPublic | BindingFlags.Public);
            IGH_DataAccess access = DispatchProxy.Create<IGH_DataAccess, Recorder>();
            Recorder recorder = (Recorder)(object)access;
            recorder.Inner = (IGH_DataAccess)Activator.CreateInstance(iterator, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, new object[] { component }, null);
            typeof(SAMOCCTCreateAdjacencyClusterByShells).GetMethod("SolveInstance", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, new object[] { access });
            return (component, recorder.Outputs.ToDictionary(x => component.Params.Output[x.Key].Name, x => x.Value));
        }
    }
}
