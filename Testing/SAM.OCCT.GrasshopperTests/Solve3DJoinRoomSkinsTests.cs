// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;
using SAM.Analytical;
using SAM.Analytical.Grasshopper;
using SAM.Analytical.Grasshopper.OCCT;
using SAM.Core;
using SAM.Core.Grasshopper;
using SAM.Geometry.Spatial;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using Recorder = SAM.OCCT.GrasshopperTests.CreateShellsSewGuardComponentTests.RecordingDataAccess;

namespace SAM.OCCT.GrasshopperTests
{
    /// <summary>
    /// PR #105 review item R5: SAMOCCT.Solve3D's own SolveInstance with and without the voluntary _joinRoomSkins_
    /// input, its outputs, refusals, the R4 ignored-input warning and the R1-R3 diagnostics as a user sees them.
    /// Voluntary parameters are inserted from the component's own declaration, as the + button does.
    /// </summary>
    public class Solve3DJoinRoomSkinsTests
    {
        private sealed class Solve3DRun
        {
            public SAMOCCTSolve3D Component;
            public Dictionary<int, object> Outputs;

            public object Output(string name)
            {
                int index = Component.Params.IndexOfOutputParam(name);
                return index >= 0 && Outputs.TryGetValue(index, out object value) ? value : null;
            }

            public bool? Successful => Output("Successful") as bool?;
            public List<string> Diagnostics => (Output("Diagnostics") as IEnumerable)?.Cast<object>().Select(x => x?.ToString()).ToList() ?? new List<string>();
            public List<Panel> Panels => (Output("Panels") as IEnumerable)?.Cast<object>().OfType<GooPanel>().Select(x => x.Value).OfType<Panel>().ToList();
            public AdjacencyCluster Cluster => (Output("AdjacencyCluster") as GooAdjacencyCluster)?.Value;
            public List<string> Warnings => Component.RuntimeMessages(GH_RuntimeMessageLevel.Warning).ToList();
            public List<string> Errors => Component.RuntimeMessages(GH_RuntimeMessageLevel.Error).ToList();
        }

        private static GH_SAMParam[] Declared(SAMOCCTSolve3D component, string property) =>
            (GH_SAMParam[])typeof(SAMOCCTSolve3D).GetProperty(property, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(component);

        private static IGH_Param Insert(SAMOCCTSolve3D component, string name)
        {
            var param = Declared(component, "Inputs").Single(x => x.Param.Name == name).Param;
            component.Params.RegisterInputParam(param);
            return param;
        }

        private static Point3D P(double x, double y, double z) => new Point3D(x, y, z);

        /// <summary>An unlabelled box room with outward-facing skins; declared adds SurfacePosition to every panel.</summary>
        private static IEnumerable<Panel> Box(double x0, double x1, double z0, double z1, bool declared = false)
        {
            Panel Make(PanelType type, params Point3D[] points)
            {
                var panel = Analytical.Create.Panel((Construction)null, type, new Face3D(new Polygon3D(points.ToList())));
                if (declared)
                {
                    var set = new ParameterSet("Input");
                    set.Add("SurfacePosition", "AnalyticalBoundary");
                    panel.Add(set);
                }
                return panel;
            }

            yield return Make(PanelType.FloorExposed, P(x0, 0, z0), P(x0, 3, z0), P(x1, 3, z0), P(x1, 0, z0));
            yield return Make(PanelType.Roof, P(x0, 0, z1), P(x1, 0, z1), P(x1, 3, z1), P(x0, 3, z1));
            yield return Make(PanelType.WallExternal, P(x0, 0, z0), P(x1, 0, z0), P(x1, 0, z1), P(x0, 0, z1));
            yield return Make(PanelType.WallExternal, P(x1, 3, z0), P(x0, 3, z0), P(x0, 3, z1), P(x1, 3, z1));
            yield return Make(PanelType.WallExternal, P(x0, 3, z0), P(x0, 0, z0), P(x0, 0, z1), P(x0, 3, z1));
            yield return Make(PanelType.WallExternal, P(x1, 0, z0), P(x1, 3, z0), P(x1, 3, z1), P(x1, 0, z1));
        }

        private static List<Panel> TwoRooms(double z = 0) => Box(0, 4, z, z + 3).Concat(Box(4.2, 8, z, z + 3)).ToList();

        /// <param name="join">Null leaves the voluntary input out, as in a definition saved before it existed.</param>
        private static Solve3DRun Run(IEnumerable<Panel> panels, bool? join, bool clusterOutput = true, Action<SAMOCCTSolve3D> configure = null)
        {
            var component = new SAMOCCTSolve3D();
            if (join.HasValue)
            {
                var param = (Param_Boolean)Insert(component, "_joinRoomSkins_");
                param.PersistentData.Clear();
                param.PersistentData.Append(new GH_Boolean(join.Value));
                param.AddVolatileDataList(new GH_Path(0), new[] { new GH_Boolean(join.Value) });
            }
            if (clusterOutput)
                component.Params.RegisterOutputParam(Declared(component, "Outputs").Single(x => x.Param.Name == "AdjacencyCluster").Param);
            configure?.Invoke(component);

            component.Params.Input[component.Params.IndexOfInputParam("_panels")].AddVolatileDataList(new GH_Path(0), panels.Select(p => new GooPanel(p)).ToList());
            component.Params.Input[component.Params.IndexOfInputParam("_run")].AddVolatileDataList(new GH_Path(0), new[] { new GH_Boolean(true) });

            var iterator = typeof(GH_Component).GetNestedType("GH_StructureIterator", BindingFlags.NonPublic | BindingFlags.Public);
            var access = DispatchProxy.Create<IGH_DataAccess, Recorder>();
            var recorder = (Recorder)(object)access;
            recorder.Inner = (IGH_DataAccess)Activator.CreateInstance(iterator, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance,
                null, new object[] { component }, null);
            typeof(GH_Component).GetMethod("SolveInstance", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, new object[] { access });
            return new Solve3DRun { Component = component, Outputs = recorder.Outputs };
        }

        // ── Compatibility: definitions without the new input ──────────────────

        [Fact]
        public void Solve3D_NewOrPreviouslySavedInstance_HasNeitherJoinInputNorClusterOutput()
        {
            var component = new SAMOCCTSolve3D();

            Assert.Equal(-1, component.Params.IndexOfInputParam("_joinRoomSkins_"));
            Assert.Equal(-1, component.Params.IndexOfOutputParam("AdjacencyCluster"));
            Assert.Equal(new Guid("3d6b9e02-4a17-4c8d-b5e3-1f9a2c7d4e8b"), component.ComponentGuid);
            Assert.Equal(new[] { "_panels", "bucket_", "_run" }, component.Params.Input.Select(x => x.Name));
        }

        [SkippableFact]
        public void SolveInstance_WithoutJoinInput_RunsTheStandardSolveOnly()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            var run = Run(TwoRooms(), join: null);

            Assert.Null(run.Cluster);
            Assert.DoesNotContain(run.Diagnostics, x => x.Contains("SAM_OCCT_RECOVERY"));
            Assert.NotNull(run.Panels);
        }

        [SkippableFact]
        public void SolveInstance_JoinFalse_MatchesTheDefinitionWithoutTheInput()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");
            var panels = TwoRooms();

            var without = Run(panels, join: null);
            var disabled = Run(panels, join: false);

            Assert.Null(disabled.Cluster);
            Assert.Equal(without.Successful, disabled.Successful);
            Assert.Equal(without.Panels.Count, disabled.Panels.Count);
            Assert.DoesNotContain(disabled.Diagnostics, x => x.Contains("SAM_OCCT_RECOVERY"));
        }

        // ── Join enabled: recovery outputs ─────────────────────────────────────

        [SkippableFact]
        public void SolveInstance_JoinTrue_PublishesClusterPanelsAndGroundDiagnostics()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");

            var run = Run(TwoRooms(), join: true);

            Assert.True(run.Successful);
            var cluster = Assert.IsType<AdjacencyCluster>(run.Cluster);
            Assert.Equal(2, cluster.GetSpaces().Count);
            Assert.Equal(cluster.GetPanels().Select(p => p.Guid).OrderBy(x => x), run.Panels.Select(p => p.Guid).OrderBy(x => x));
            Assert.Equal(2, run.Panels.Count(p => p.PanelType == PanelType.SlabOnGrade));
            Assert.Single(run.Panels, p => p.PanelType == PanelType.WallInternal);
            // The ground convention is an assumption, so its Info line is shown at the default Summary level.
            Assert.Contains(run.Diagnostics, x => x.Contains("PanelRecoveryGround") && x.Contains("2 SlabOnGrade"));
            Assert.DoesNotContain(run.Diagnostics, x => x.Contains("IGNORED_INPUTS"));
            Assert.Empty(run.Errors);
        }

        [SkippableFact]
        public void SolveInstance_JoinTrue_ReportsExcludedPanelAndSliverAsWarnings()
        {
            Skip.IfNot(NativeRuntime.Available, "Native SAM.Occt.Native library is not available.");
            var podium = Analytical.Create.Panel((Construction)null, PanelType.Roof,
                new Face3D(new Polygon3D(new List<Point3D> { P(0, 0, 9.92), P(0, 3, 9.92), P(4, 3, 9.92), P(4, 0, 9.92) })));
            var panels = Box(0, 4, 10, 13).Concat(Box(4.2, 8, 10.005, 13.005)).Concat(new[] { podium });

            var run = Run(panels, join: true);

            Assert.True(run.Successful);
            Assert.DoesNotContain(run.Panels, p => p.Guid == podium.Guid);
            Assert.Contains(run.Diagnostics, x => x.Contains("PanelRecoveryExcluded") && x.Contains(podium.Guid.ToString()) && x.Contains("0.08 m above"));
            Assert.Equal(2, run.Diagnostics.Count(x => x.Contains("PanelRecoverySliver")));
            Assert.Contains(run.Warnings, x => x.Contains(podium.Guid.ToString()));
            Assert.Contains(run.Warnings, x => x.Contains("sliver"));
        }

        [Fact]
        public void SolveInstance_JoinTrue_DeclaredInput_IsRefusedWithoutOutputs()
        {
            var run = Run(TwoRooms().Select(p =>
            {
                var set = new ParameterSet("Input");
                set.Add("SurfacePosition", "AnalyticalBoundary");
                p.Add(set);
                return p;
            }), join: true);

            Assert.False(run.Successful);
            Assert.Null(run.Cluster);
            Assert.Null(run.Panels);
            Assert.Contains(run.Diagnostics, x => x.Contains("SurfacePosition"));
            Assert.NotEmpty(run.Errors);
        }

        [Fact]
        public void SolveInstance_JoinTrue_ClusterOutputHidden_StillReportsTheOutcome()
        {
            var run = Run(new List<Panel>(Box(0, 4, 0, 3, declared: true)), join: true, clusterOutput: false);

            Assert.Equal(-1, run.Component.Params.IndexOfOutputParam("AdjacencyCluster"));
            Assert.False(run.Successful);
            Assert.Contains(run.Diagnostics, x => x.Contains("SurfacePosition"));
        }

        // ── R4: ignored legacy inputs ──────────────────────────────────────────

        [Fact]
        public void SolveInstance_JoinTrue_UntouchedDefaults_RaiseNoIgnoredInputWarning()
        {
            // thicknessFactor_ is shown but keeps its declared default; bucket_ is visible by default.
            var run = Run(Box(0, 4, 0, 3, declared: true), join: true, configure: c => Insert(c, "thicknessFactor_"));

            Assert.DoesNotContain(run.Diagnostics, x => x.Contains("IGNORED_INPUTS"));
            Assert.DoesNotContain(run.Warnings, x => x.Contains("ignores"));
        }

        [Fact]
        public void SolveInstance_JoinTrue_ConnectedOrChangedLegacyInputs_AreNamedInOneWarning()
        {
            var run = Run(Box(0, 4, 0, 3, declared: true), join: true, configure: c =>
            {
                var slider = new Param_Number();
                slider.SetPersistentData(.6);
                c.Params.Input[c.Params.IndexOfInputParam("bucket_")].AddSource(slider);
                var gap = (Param_Number)Insert(c, "doubleWallGap_");
                gap.PersistentData.Clear();
                gap.PersistentData.Append(new GH_Number(.3));
                Insert(c, "classifyCells_");
            });

            var line = Assert.Single(run.Diagnostics, x => x.Contains("SAM_OCCT_RECOVERY_IGNORED_INPUTS"));
            Assert.Contains("bucket_ (connected)", line);
            Assert.Contains("doubleWallGap_ (set to 0.3)", line);
            Assert.DoesNotContain("classifyCells_", line);
            Assert.Contains("SolverProperties", line);
            Assert.Contains("BucketSize", line);
            Assert.Contains(run.Warnings, x => x.Contains("bucket_ (connected)"));
        }

        [Fact]
        public void IgnoredJoinInputs_JoinInputsThemselves_AreNeverListed()
        {
            var component = new SAMOCCTSolve3D();
            Insert(component, "diagnosticDetail_");
            Insert(component, "_joinRoomSkins_");
            foreach (var param in component.Params.Input)
                param.AddSource(new Param_GenericObject());

            Assert.Equal(new[] { "bucket_ (connected)" }, component.IgnoredJoinInputs());
        }
    }
}
