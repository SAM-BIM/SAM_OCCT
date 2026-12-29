// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;
using SAM.Analytical.Grasshopper.OCCT;
using SAM.Core.Grasshopper;
using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace SAM.OCCT.GrasshopperTests
{
    /// <summary>
    /// PR #61 GH component contract tests.
    /// Instantiates production components and inspects registered inputs, outputs,
    /// GUIDs, names, access, and persistent defaults via the Grasshopper API.
    /// Uses reflection to access the declared Inputs/Outputs properties, avoiding
    /// the need for a Rhino document context.
    /// <para>
    /// These tests never skip: the Grasshopper SDK assembly is resolved from the
    /// restored NuGet package by <see cref="GrasshopperTestAssembly"/>, so a failure
    /// to load it is a test FAILURE (loud), not a silent skip.
    /// </para>
    /// </summary>
    public class GHComponentContractTests
    {
        // ── Legacy AutoTune3D (original GUID 9de8b4c0) ──

        [Fact]
        public void AutoTune3D_Legacy_ComponentGuid_IsOriginal()
        {
            AssertAutoTune3DLegacy_Guid();
        }

        [Fact]
        public void AutoTune3D_Legacy_Version_Is020()
        {
            AssertAutoTune3DLegacy_Version();
        }

        [Fact]
        public void AutoTune3D_Legacy_DisplayName_IsExpected()
        {
            AssertAutoTune3DLegacy_DisplayName();
        }

        [Fact]
        public void AutoTune3D_Legacy_Inputs_OrderAndNames()
        {
            AssertAutoTune3DLegacy_Inputs();
        }

        [Fact]
        public void AutoTune3D_Legacy_InputAccess_IsExpected()
        {
            AssertAutoTune3DLegacy_Access();
        }

        [Fact]
        public void AutoTune3D_Legacy_InputDefaults_AreExpected()
        {
            AssertAutoTune3DLegacy_Defaults();
        }

        [Fact]
        public void AutoTune3D_Legacy_Outputs_OrderAndNames()
        {
            AssertAutoTune3DLegacy_Outputs();
        }

        // ── New AutoTune3D Discover (GUID dce4ce6d) ──

        [Fact]
        public void AutoTune3D_Discover_ComponentGuid_IsExpected()
        {
            AssertAutoTune3DDiscover_Guid();
        }

        [Fact]
        public void AutoTune3D_Discover_Version_Is050()
        {
            // 0.4.0 -> 0.5.0: the Clean3D coplanar-merge coverage guard and the managed extend/clip its trials run (Extend3D
            // no-invented-walls) change the computed panels; one bump covers both (GH-F2/H2). GUID and parameters unchanged.
            Assert.Equal("0.5.0", new SAMOCCTAutoTune3DDiscover().LatestComponentVersion);
        }

        [Fact]
        public void AutoTune3D_LegacyAndDiscover_HaveDistinctGuids()
        {
            AssertAutoTune3D_DistinctGuids();
        }

        [Fact]
        public void AutoTune3D_Discover_HasDiscoveryInputs()
        {
            AssertAutoTune3DDiscover_Inputs();
        }

        // ── CreateAdjacencyCluster ──

        [Fact]
        public void CreateAdjacencyCluster_Guid_IsExpected()
        {
            AssertCreateAdjacencyCluster_Guid();
        }

        [Fact]
        public void CreateAdjacencyCluster_InputOrder_Keeps_RunAt5()
        {
            AssertCreateAdjacencyCluster_RunAt5();
        }

        [Fact]
        public void CreateAdjacencyCluster_InputOrder_MergeCoplanarAfterRun()
        {
            AssertCreateAdjacencyCluster_MergeAfterRun();
        }

        [Fact]
        public void CreateAdjacencyCluster_MergeCoplanar_DefaultIsFalse()
        {
            AssertCreateAdjacencyCluster_MergeDefault();
        }

        [Fact]
        public void CreateAdjacencyCluster_IsVoluntaryOrVolatile()
        {
            AssertCreateAdjacencyCluster_Voluntary();
        }

        // ── Clean3D / Extend3D closing limit ──

        [Theory]
        [InlineData(typeof(SAMOCCTClean3D))]
        [InlineData(typeof(SAMOCCTExtend3D))]
        public void CloseGapsUpTo_NewComponent_IsShownAndDefaultsToKeepingEveryOpening(Type type)
        {
            // Arrange
            GH_Component component = (GH_Component)Activator.CreateInstance(type);

            // Act
            GH_SAMParam declared = GetInputs(component).Single(x => x.Param.Name == "closeGapsUpTo_");
            int index = component.Params.IndexOfInputParam("closeGapsUpTo_");

            // Assert - always present on a new component, so its absence identifies one saved before the input existed
            Assert.Equal(ParamVisibility.Binding, declared.ParamVisibility);
            Assert.True(index >= 0);
            var number = Assert.IsType<global::Grasshopper.Kernel.Parameters.Param_Number>(component.Params.Input[index]);
            Assert.Equal(GH_ParamAccess.item, number.Access);
            Assert.Equal(0.0, Assert.Single(number.PersistentData.AllData(true).Cast<GH_Number>()).Value);
        }

        [Fact]
        public void CloseGapsUpTo_Extend3DGuidance_ExplainsWhatStillAppliesWithoutGrowth()
        {
            // Arrange
            string text = GetInputs(new SAMOCCTExtend3D()).Single(x => x.Param.Name == "closeGapsUpTo_").Param.Description;

            // Assert - both stages, and the way to close a gap between slab pieces
            Assert.DoesNotContain("No effect when fillMargin_ is 0", text);
            Assert.Contains("inputAlreadyClean_", text);
            Assert.Contains("between slab pieces", text);
            Assert.Contains("fillMargin_ above 0", text);
        }

        [Fact]
        public void ValidateSpaces_Component_IsSecondaryAndAddsUnverifiedSpacesLast()
        {
            // Arrange
            SAMOCCTValidateSpaces component = new SAMOCCTValidateSpaces();

            // Act
            GH_SAMParam[] outputs = GetOutputs(component);

            // Assert
            Assert.Equal("1.0.1", component.LatestComponentVersion);
            Assert.Equal(GH_Exposure.secondary, component.Exposure);
            Assert.Equal(new[] { "Report", "Valid", "MatchedSpaces", "MissingSpaces", "MergedSpaces", "SplitSpaces", "IncorrectlyBoundedSpaces", "ExtraShells", "SuspectedSeparatorPanels", "OrphanClusterPanels", "UnusedInputPanels", "DoubleHeightOk", "CellMatches", "UnverifiedSpaces" },
                outputs.Select(x => x.Param.Name).ToArray());
            Assert.Equal(ParamVisibility.Voluntary, outputs.Last().ParamVisibility);
            string description = GetInputs(component).Single(x => x.Param.Name == "_adjacencyCluster").Param.Description;
            Assert.Contains("SAMOCCT.SolveRooms", description);
            Assert.Contains("SAMOCCT.CreateAdjacencyClusterByShells", description);
        }

        // ── Implementation (only JIT'd after Grasshopper is confirmed available) ──

        private static GH_SAMParam[] GetInputs(GH_Component comp)
        {
            var prop = comp.GetType().GetProperty("Inputs",
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (prop == null)
                throw new InvalidOperationException("Inputs property not found on " + comp.GetType().Name);
            return (GH_SAMParam[])prop.GetValue(comp);
        }

        private static GH_SAMParam[] GetOutputs(GH_Component comp)
        {
            var prop = comp.GetType().GetProperty("Outputs",
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (prop == null)
                throw new InvalidOperationException("Outputs property not found on " + comp.GetType().Name);
            return (GH_SAMParam[])prop.GetValue(comp);
        }

        private static void AssertAutoTune3DLegacy_Guid()
        {
            var comp = new SAMOCCTAutoTune3DLegacy();
            Assert.Equal(new Guid("9de8b4c0-14f6-4828-b966-aa57cf58143b"), comp.ComponentGuid);
        }

        private static void AssertAutoTune3DLegacy_Version()
        {
            var comp = new SAMOCCTAutoTune3DLegacy();
            // 0.1.0 -> 0.2.0: the Clean3D coplanar-merge coverage guard and the managed extend/clip (Extend3D
            // no-invented-walls) change the panels its solve computes; one bump covers both unreleased changes (GH-F2/H2).
            Assert.Equal("0.2.0", comp.LatestComponentVersion);
        }

        private static void AssertAutoTune3DLegacy_DisplayName()
        {
            var comp = new SAMOCCTAutoTune3DLegacy();
            Assert.Equal("SAMOCCT.AutoTune3D", comp.Name);
            Assert.Equal("SAMOCCT.AutoTune3D", comp.NickName);
        }

        private static void AssertAutoTune3DLegacy_Inputs()
        {
            var comp = new SAMOCCTAutoTune3DLegacy();
            var inputs = GetInputs(comp);
            Assert.NotNull(inputs);
            Assert.Equal(9, inputs.Length);

            Assert.Equal("_panels", inputs[0].Param.Name);
            Assert.Equal("minBucketSize_", inputs[1].Param.Name);
            Assert.Equal("thicknessFactor_", inputs[2].Param.Name);
            Assert.Equal("alignColinearOffset_", inputs[3].Param.Name);
            Assert.Equal("normalizeCapOffset_", inputs[4].Param.Name);
            Assert.Equal("maxRounds_", inputs[5].Param.Name);
            Assert.Equal("maxExtendLadder_", inputs[6].Param.Name);
            Assert.Equal("escalateBucket_", inputs[7].Param.Name);
            Assert.Equal("_run", inputs[8].Param.Name);
        }

        private static void AssertAutoTune3DLegacy_Access()
        {
            var comp = new SAMOCCTAutoTune3DLegacy();
            var inputs = GetInputs(comp);

            Assert.Equal(GH_ParamAccess.list, inputs[0].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[1].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[2].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[3].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[4].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[5].Param.Access);
            Assert.Equal(GH_ParamAccess.list, inputs[6].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[7].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[8].Param.Access);
        }

        private static void AssertAutoTune3DLegacy_Defaults()
        {
            var comp = new SAMOCCTAutoTune3DLegacy();
            var inputs = GetInputs(comp);

            double v;
            bool b;
            var path = new GH_Path(0);

            v = ((GH_Number)((Grasshopper.Kernel.Parameters.Param_Number)inputs[1].Param).PersistentData.get_DataItem(path, 0)).Value;
            Assert.Equal(0.4, v, 5);

            v = ((GH_Number)((Grasshopper.Kernel.Parameters.Param_Number)inputs[2].Param).PersistentData.get_DataItem(path, 0)).Value;
            Assert.Equal(0.6, v, 5);

            v = ((GH_Number)((Grasshopper.Kernel.Parameters.Param_Number)inputs[3].Param).PersistentData.get_DataItem(path, 0)).Value;
            Assert.Equal(0.3, v, 5);

            v = ((GH_Number)((Grasshopper.Kernel.Parameters.Param_Number)inputs[4].Param).PersistentData.get_DataItem(path, 0)).Value;
            Assert.Equal(0.3, v, 5);

            b = ((GH_Boolean)((Grasshopper.Kernel.Parameters.Param_Boolean)inputs[7].Param).PersistentData.get_DataItem(path, 0)).Value;
            Assert.False(b);
        }

        private static void AssertAutoTune3DLegacy_Outputs()
        {
            var comp = new SAMOCCTAutoTune3DLegacy();
            var outputs = GetOutputs(comp);
            Assert.NotNull(outputs);
            Assert.Equal(9, outputs.Length);

            Assert.Equal("Panels", outputs[0].Param.Name);
            Assert.Equal("NakedPoints", outputs[1].Param.Name);
            Assert.Equal("Diagnostics", outputs[2].Param.Name);
            Assert.Equal("Successful", outputs[3].Param.Name);
            Assert.Equal("NakedWires", outputs[4].Param.Name);
            Assert.Equal("SourceMap", outputs[5].Param.Name);
            Assert.Equal("ClosureReport", outputs[6].Param.Name);
            Assert.Equal("Rounds", outputs[7].Param.Name);
            Assert.Equal("RoundsAccepted", outputs[8].Param.Name);
        }

        private static void AssertAutoTune3DDiscover_Guid()
        {
            var comp = new SAMOCCTAutoTune3DDiscover();
            Assert.Equal(new Guid("dce4ce6d-581a-4225-b792-3ad04f239460"), comp.ComponentGuid);
        }

        private static void AssertAutoTune3D_DistinctGuids()
        {
            var legacy = new SAMOCCTAutoTune3DLegacy();
            var discover = new SAMOCCTAutoTune3DDiscover();
            Assert.NotEqual(legacy.ComponentGuid, discover.ComponentGuid);
        }

        private static void AssertAutoTune3DDiscover_Inputs()
        {
            var comp = new SAMOCCTAutoTune3DDiscover();
            var inputNames = GetInputs(comp).Select(i => i.Param.Name).ToList();

            Assert.Contains("_discover", inputNames);
            Assert.Contains("sweepBands_", inputNames);
            Assert.Contains("sweepMargins_", inputNames);
            Assert.Contains("_panels", inputNames);
            Assert.Contains("_run", inputNames);
        }

        private static void AssertCreateAdjacencyCluster_Guid()
        {
            var comp = new SAMOCCTCreateAdjacencyCluster();
            Assert.Equal(new Guid("c104f272-9b10-454f-9825-16e2d41adfa6"), comp.ComponentGuid);
        }

        private static void AssertCreateAdjacencyCluster_RunAt5()
        {
            var comp = new SAMOCCTCreateAdjacencyCluster();
            var inputs = GetInputs(comp);
            Assert.NotNull(inputs);
            Assert.True(inputs.Length >= 6, "Expected at least 6 inputs");

            Assert.Equal("_run", inputs[5].Param.Name);
        }

        private static void AssertCreateAdjacencyCluster_MergeAfterRun()
        {
            var comp = new SAMOCCTCreateAdjacencyCluster();
            var inputs = GetInputs(comp);
            Assert.NotNull(inputs);
            Assert.True(inputs.Length >= 7, "Expected at least 7 inputs");

            Assert.Equal("_run", inputs[5].Param.Name);
            Assert.Equal("mergeCoplanarBeforeBuild_", inputs[6].Param.Name);
        }

        private static void AssertCreateAdjacencyCluster_MergeDefault()
        {
            var comp = new SAMOCCTCreateAdjacencyCluster();
            var inputs = GetInputs(comp);
            var mergeInput = inputs.FirstOrDefault(i => i.Param.Name == "mergeCoplanarBeforeBuild_");
            Assert.NotNull(mergeInput);

            bool val = ((GH_Boolean)((Grasshopper.Kernel.Parameters.Param_Boolean)mergeInput.Param).PersistentData.get_DataItem(new GH_Path(0), 0)).Value;
            Assert.False(val, "mergeCoplanarBeforeBuild_ must default to false");
        }

        private static void AssertCreateAdjacencyCluster_Voluntary()
        {
            var comp = new SAMOCCTCreateAdjacencyCluster();
            var inputs = GetInputs(comp);

            Assert.Equal(GH_ParamAccess.list, inputs[0].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[5].Param.Access);
            Assert.Equal(GH_ParamAccess.item, inputs[6].Param.Access);
        }
    }
}

