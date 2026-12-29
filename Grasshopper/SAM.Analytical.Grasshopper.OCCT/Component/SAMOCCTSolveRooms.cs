// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors


using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.Grasshopper;
using SAM.Core.Grasshopper.OCCT;
using SAM.Core.OCCT;
using System;
using System.Collections.Generic;

namespace SAM.Analytical.Grasshopper.OCCT
{
    public class SAMOCCTSolveRooms : GH_SAMVariableOutputParameterComponent
    {
        public override Guid ComponentGuid => new Guid("4829316b-3364-4132-9440-3fae81c62063");
        public override string LatestComponentVersion => "1.3.2";
        public override GH_Exposure Exposure => GH_Exposure.primary;

        protected override System.Drawing.Bitmap Icon => SAMOCCTIcon.SAM_GH_ClusterCreate;

        public SAMOCCTSolveRooms() : base("SAMOCCT.SolveRooms", "SAMOCCT.SolveRooms",
            "Primary entry point for panel models (see docs/Modeling-Guide.md in SAM_OCCT).\n" +
            "Connect one building in metres, set Run to True and start with Auto. Supply the intended room count if known.\n" +
            "Auto reads declarations, construction thickness and solver settings. Otherwise it checks for separate room skins before trying a partition network.\n" +
            "Solver settings do not prove extension: stamped panels are checked as room skins first, then built as prepared only if adjacent rooms share boundaries.\n" +
            "Room skins assume opposing faces within 0.50 m for walls and 0.15 m for slabs are partitions unless panel buckets override them. Separate deliberate joints first.\n" +
            "Close gaps applies the ReviewRoomSkinGaps trials as bucket stamps on panel copies and solves again with the resolved workflow. " +
            "A passing result is replaced only at the same room count with more shared walls. A failed solve is replaced if the trial solve passes. " +
            "Refused inputs are never retried. Only counts are compared: inspect each trial joint and shaft.\n" +
            "Read Diagnostics and check shared walls, cavities, levels and ground before simulation. Only a passing geometry candidate reaches AdjacencyCluster.",
            "SAM", "OCCT") { }

        protected override GH_SAMParam[] Inputs
        {
            get
            {
                var run = new Param_Boolean { Name = "_run", NickName = "_run", Access = GH_ParamAccess.item,
                    Description = "True starts solving. False clears the result." };
                run.SetPersistentData(false);
                var method = new Param_Integer { Name = "_workflow_", NickName = "_workflow_", Access = GH_ParamAccess.item,
                    Description = "0 Auto, 1 separate room skins, 2 standard Solve3D partition network, 3 prepared extended boundaries, 4 physical construction panels, 5 declared SurfacePosition, 6 already snapped construction panels." };
                method.SetPersistentData(0);
                var count = new Param_Integer { Name = "_expectedRooms_", NickName = "_expectedRooms_", Access = GH_ParamAccess.item,
                    Description = "Intended rooms excluding cavities. Zero checks geometry only. A positive mismatch blocks the cluster." };
                count.SetPersistentData(0);
                var close = new Param_Boolean { Name = "_closeGaps_", NickName = "_closeGaps_", Access = GH_ParamAccess.item, Optional = true,
                    Description = "Default False. True applies every trial ReviewRoomSkinGaps would offer as a bucket stamp on panel copies and solves again with the resolved workflow. " +
                    "A passing result is replaced only if the room count is unchanged and shared walls increase. A failed solve is replaced if the trial solve passes. " +
                    "Refused inputs and incomplete screens are never retried. Check-only gaps stay open. Room identity, volumes and joint intent are not verified. " +
                    "Diagnostics list applied and refused trials." };
                close.SetPersistentData(false);
                return new[]
                {
                    new GH_SAMParam(new GooPanelParam { Name = "_panels", NickName = "_panels", Access = GH_ParamAccess.list,
                        Description = "One building per branch. Supply unique polygon panels in metres or Panels from ReviewRoomSkinGaps. Transfer apertures separately." }, ParamVisibility.Binding),
                    new GH_SAMParam(run, ParamVisibility.Binding),
                    new GH_SAMParam(method, ParamVisibility.Binding),
                    new GH_SAMParam(count, ParamVisibility.Binding),
                    new GH_SAMParam(close, ParamVisibility.Binding),
                    new GH_SAMParam(new Param_String { Name = "_alignment_", NickName = "_alignment_", Optional = true,
                        Access = GH_ParamAccess.item, Description = "Optional single group in metres. Role, target, then ALL approved source heights, e.g. Roof 13 13 13.008 or Floor 10 10 10.03. Includes every matching exterior cap on this branch. For a whole storey enter Storey to list local offsets, then Storey count maxMove floor ceiling low:high ... in metres from the lowest recovered point along building up. List only approved pairs. Leave blank when bucketBetweenLevels_ is used. Check Diagnostics for rollback." }, ParamVisibility.Voluntary),
                    new GH_SAMParam(new Param_Number { Name = "bucketBetweenLevels_", NickName = "bucketBetweenLevels_", Optional = true,
                        Access = GH_ParamAccess.item, Description = "Level-group merge band [m]. Flat floors and ceilings of connected rooms closer than this become one level, as with the same setting on Solve3D. " +
                        "Off when absent or 0. This differs from Solve3D, where the default is 0.21. Applies to separate room skins. " +
                        "Larger values can consume genuine split levels: every merge is listed in Diagnostics. A group that cannot merge stays as drawn, with the reason and any value that was tried and works. " +
                        "Shared slabs, pitched roofs and ramps never move. To keep a level as drawn, stamp Weight or MaxExtend 0 on its panels. Leave _alignment_ blank." }, ParamVisibility.Voluntary)
                };
            }
        }

        protected override GH_SAMParam[] Outputs => new[]
        {
            new GH_SAMParam(new GooAdjacencyClusterParam { Name = "AdjacencyCluster", NickName = "AdjacencyCluster", Access = GH_ParamAccess.item,
                Description = "Validated geometry candidate. Empty when a check fails. Verify room intent and constructions." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "Diagnostics", NickName = "Diagnostics", Access = GH_ParamAccess.list,
                Description = "Selected method, reason, assumptions, warnings and first failed check." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_Boolean { Name = "Successful", NickName = "Successful", Access = GH_ParamAccess.item,
                Description = "True after closure, positive volume, interior point, ownership and any requested count checks." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "Workflow", NickName = "Workflow", Access = GH_ParamAccess.item,
                Description = "Method selected for this branch. See Diagnostics for the reason." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_Integer { Name = "RoomCount", NickName = "RoomCount", Access = GH_ParamAccess.item,
                Description = "Rooms found before validation, including rejected candidates. Zero if no candidate." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_Integer { Name = "SharedWalls", NickName = "SharedWalls", Access = GH_ParamAccess.item,
                Description = "Wall panels with two room owners. Available only for a passing cluster." }, ParamVisibility.Binding)
        };

        protected override void SolveInstance(IGH_DataAccess data)
        {
            int In(string name) => Params.IndexOfInputParam(name);
            int Out(string name) => Params.IndexOfOutputParam(name);
            int successful = Out("Successful");
            bool run = false;
            if (!data.GetData(In("_run"), ref run) || !run) { data.SetData(successful, false); return; }
            int method = 0, expected = 0;
            bool closeGaps = false;
            int closeInput = In("_closeGaps_");
            if (closeInput >= 0) data.GetData(closeInput, ref closeGaps);
            var panels = new List<Panel>();
            if (!data.GetDataList(In("_panels"), panels) || !data.GetData(In("_workflow_"), ref method) ||
                !data.GetData(In("_expectedRooms_"), ref expected))
            { data.SetData(successful, false); return; }
            string alignment = null;
            int alignInput = In("_alignment_");
            if (alignInput >= 0) data.GetData(alignInput, ref alignment);
            double bucketBetweenLevels = 0;
            int bucketInput = In("bucketBetweenLevels_");
            if (bucketInput >= 0) data.GetData(bucketInput, ref bucketBetweenLevels);
            var result = RoomWorkflow.SolveAligned(panels, (RoomMethod)method, expected, closeGaps, alignment, bucketBetweenLevels);
            bool ok = result.Cluster != null;
            var records = new List<DiagnosticRecord>();
            void Add(string text, DiagnosticSeverity severity) => records.Add(global::SAM.Core.OCCT.Query.CreateDiagnosticRecord(
                "SAM_OCCT_ROOMS: " + text, severity, DiagnosticDetail.Summary));
            Add($"{result.Method}. {result.Reason} Found {result.RoomCount} rooms. " +
                (expected == 0 ? "Expected count unspecified." : $"Expected {expected}."), DiagnosticSeverity.Info);
            foreach (var line in result.Alignment?.Split('\n') ?? new string[0]) Add(line, DiagnosticSeverity.Info);
            if (!ok) Add(result.Failure, DiagnosticSeverity.Warning);
            foreach (var warning in result.Warnings) Add(warning, DiagnosticSeverity.Warning);
            if (result.Recovery != null)
                records.AddRange(SolverReportFormat.FormatDiagnosticRecords(result.Recovery, "SAM_OCCT_RECOVERY"));
            data.SetDataList(Out("Diagnostics"), OcctDiagnosticReporter.Report(this, records, DiagnosticDetail.Summary));
            data.SetData(successful, ok);
            data.SetData(Out("Workflow"), result.Method.ToString());
            data.SetData(Out("RoomCount"), result.RoomCount);
            if (!ok) return;
            data.SetData(Out("AdjacencyCluster"), new GooAdjacencyCluster(result.Cluster));
            data.SetData(Out("SharedWalls"), result.SharedWalls);
        }
    }
}
