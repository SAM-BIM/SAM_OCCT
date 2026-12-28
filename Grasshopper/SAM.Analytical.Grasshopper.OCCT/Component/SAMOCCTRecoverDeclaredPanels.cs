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
    public class SAMOCCTRecoverDeclaredPanels : GH_SAMVariableOutputParameterComponent
    {
        public override Guid ComponentGuid => new Guid("0bdecd80-6e68-4058-b939-7f8f9fb34c75");

        public override string LatestComponentVersion => "0.4.0";

        public override GH_Exposure Exposure => GH_Exposure.tertiary;

        protected override System.Drawing.Bitmap Icon => SAMOCCTIcon.SAM_GH_ClusterCreate;

        public SAMOCCTRecoverDeclaredPanels()
            : base("SAMOCCT.RecoverDeclaredPanels", "SAMOCCT.RecoverDeclaredPanels",
                "Recover a geometry-only adjacency candidate from original panels with declared surface positions. " +
                "Alternatively enable room skins for separate closed rooms. No openings or metadata transfer.",
                "SAM", "OCCT")
        {
        }

        protected override GH_SAMParam[] Inputs
        {
            get
            {
                var panels = new GooPanelParam
                {
                    Name = "_panels", NickName = "_panels", Access = GH_ParamAccess.list, DataMapping = GH_DataMapping.Flatten,
                    Description = "Original polygonal panels in metres. Each requires SurfacePosition unless _joinRoomSkins_ is true. RoomSideSurface internal walls need positive construction thickness and an opposite skin."
                };
                var run = new Param_Boolean
                {
                    Name = "_run", NickName = "_run", Access = GH_ParamAccess.item,
                    Description = "Set true to recover boundaries. Defaults to false."
                };
                run.SetPersistentData(false);
                var join = new Param_Boolean
                {
                    Name = "_joinRoomSkins_", NickName = "_joinRoomSkins_", Access = GH_ParamAccess.item, Optional = true,
                    Description = "Recover planar polygonal rooms or supported outline panels. Join facing walls up to 0.50 m and slabs up to 0.15 m. Separate intentional gaps first. Defaults to false."
                };
                join.SetPersistentData(false);
                var detail = new Param_Integer
                {
                    Name = "diagnosticDetail_", NickName = "diagnosticDetail_", Access = GH_ParamAccess.item, Optional = true,
                    Description = "0 Summary (fallback), 1 Standard with panel moves, 2 Detailed. Errors and warnings are always reported."
                };
                return new[]
                {
                    new GH_SAMParam(panels, ParamVisibility.Binding),
                    new GH_SAMParam(run, ParamVisibility.Binding),
                    new GH_SAMParam(join, ParamVisibility.Binding),
                    new GH_SAMParam(detail, ParamVisibility.Voluntary)
                };
            }
        }

        protected override GH_SAMParam[] Outputs => new[]
        {
            new GH_SAMParam(new GooAdjacencyClusterParam
            {
                Name = "AdjacencyCluster", NickName = "AdjacencyCluster", Access = GH_ParamAccess.item,
                Description = "New spaces and default constructions. Verify ground datum, panel types and design intent before simulation."
            }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String
            {
                Name = "Diagnostics", NickName = "Diagnostics", Access = GH_ParamAccess.list,
                Description = "Recovery decisions, movements in metres and reasons for refusal."
            }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_Boolean
            {
                Name = "Successful", NickName = "Successful", Access = GH_ParamAccess.item,
                Description = "True only when a candidate was built and its boundary and ownership checks passed."
            }, ParamVisibility.Binding)
        };

        protected override void SolveInstance(IGH_DataAccess dataAccess)
        {
            int success = Params.IndexOfOutputParam("Successful");
            bool run = false;
            if (!dataAccess.GetData(Params.IndexOfInputParam("_run"), ref run) || !run)
            {
                dataAccess.SetData(success, false);
                return;
            }

            var panels = new List<Panel>();
            if (!dataAccess.GetDataList(Params.IndexOfInputParam("_panels"), panels))
                panels.Clear();

            int index = Params.IndexOfInputParam("_joinRoomSkins_");
            bool join = false;
            if (index >= 0)
                dataAccess.GetData(index, ref join);
            Recover(this, dataAccess, panels, join);
        }

        internal static void Recover(GH_SAMVariableOutputParameterComponent component, IGH_DataAccess dataAccess,
            List<Panel> panels, bool join, IEnumerable<DiagnosticRecord> leading = null)
        {
            var detail = OcctDiagnosticReporter.ReadDetail(component, dataAccess, out var invalid);
            var cluster = join
                ? global::SAM.Analytical.OCCT.Solver.Create.RecoverRoomSkins(panels, out var diagnostics)
                : global::SAM.Analytical.OCCT.Solver.Create.RecoverDeclaredPanels(panels, out diagnostics);
            var records = new List<DiagnosticRecord>(leading ?? new List<DiagnosticRecord>());
            records.AddRange(SolverReportFormat.FormatDiagnosticRecords(diagnostics, "SAM_OCCT_RECOVERY"));
            if (invalid != null)
                records.Add(invalid);
            if (cluster != null)
            {
                records.Add(global::SAM.Core.OCCT.Query.CreateDiagnosticRecord(
                    $"SAM_OCCT_RECOVERY: Created {cluster.GetSpaces().Count} spaces with default constructions. Verify ground and panel types.",
                    DiagnosticSeverity.Info, DiagnosticDetail.Summary));
                int adjacency = component.Params.IndexOfOutputParam("AdjacencyCluster");
                if (adjacency >= 0)
                    dataAccess.SetData(adjacency, new GooAdjacencyCluster(cluster));
                int output = component.Params.IndexOfOutputParam("Panels");
                if (output >= 0)
                    dataAccess.SetDataList(output, cluster.GetPanels().ConvertAll(p => new GooPanel(p)));
            }
            var messages = OcctDiagnosticReporter.Report(component, records, detail);
            int diagnosticsIndex = component.Params.IndexOfOutputParam("Diagnostics");
            if (diagnosticsIndex >= 0)
                dataAccess.SetDataList(diagnosticsIndex, messages);
            int success = component.Params.IndexOfOutputParam("Successful");
            if (success >= 0)
                dataAccess.SetData(success, cluster != null);
        }
    }
}
