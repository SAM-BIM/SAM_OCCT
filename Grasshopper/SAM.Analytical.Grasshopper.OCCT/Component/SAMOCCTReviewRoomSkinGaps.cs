// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using GH_IO.Serialization;
using System.Windows.Forms;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using SAM.Analytical.OCCT.Solver;
using SAM.Core;
using SAM.Core.Grasshopper;
using SAM.Core.Grasshopper.OCCT;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Analytical.Grasshopper.OCCT
{
    public class SAMOCCTReviewRoomSkinGaps : GH_SAMVariableOutputParameterComponent
    {
        public override Guid ComponentGuid => new Guid("7f2eb387-3ce0-4be6-b0a2-80216b305bca");
        public override string LatestComponentVersion => "1.0.3";
        public override GH_Exposure Exposure => GH_Exposure.secondary;

        protected override System.Drawing.Bitmap Icon => SAMOCCTIcon.SAM_GH_SpacePluralValidate;

        public SAMOCCTReviewRoomSkinGaps() : base("SAMOCCT.ReviewRoomSkinGaps", "SAMOCCT.ReviewRoomSkinGaps",
            "Find gaps between parallel room surfaces that may represent a missing wall or slab. Use metres.\n\n" +
            "1. Connect the original panels here. Connect Panels to SolveRooms and run both components.\n" +
            "2. Read Review or right-click this component and choose Preview gap. Check the blue and orange outlines in Rhino.\n" +
            "3. If both faces bound the same solid partition, right-click again and choose Approve gap. Leave shafts, expansion joints and deliberate separations alone.\n" +
            "4. Set _applyApproved_ to True. Compare room counts and shared boundaries. False restores the input panels. Save the definition to retain approvals.\n\n" +
            "Review always describes the original input. Diagnostics reports what was applied. A gap scan cannot certify room closure. " +
            "Openings, Air panels and already shared analytical boundaries need a different workflow.\nLegacy route for saved definitions: Panels into Solve3D with _joinRoomSkins_ enabled.", "SAM", "OCCT") { }

        private readonly HashSet<string> approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<(RoomSkinGapReview.Pair Pair, string Label, bool Allowed)> rows =
            new List<(RoomSkinGapReview.Pair, string, bool)>();
        private int previewIndex = -1;

        public override bool Write(GH_IWriter writer)
        {
            writer.SetString("ReviewedPartitions", string.Join("\n", approved.OrderBy(s => s, StringComparer.Ordinal)));
            return base.Write(writer);
        }

        public override bool Read(GH_IReader reader)
        {
            approved.Clear();
            string stored = "";
            if (reader.TryGetString("ReviewedPartitions", ref stored))
                approved.UnionWith(stored.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
            return base.Read(reader);
        }

        protected override void BeforeSolveInstance()
        {
            base.BeforeSolveInstance();
            rows.Clear();
            previewIndex = -1;
            Message = "";
        }

        private void Preview(int index)
        {
            previewIndex = index;
            Message = index < 0 ? "" : rows[index].Label;
            ExpirePreview(true);
            OnDisplayExpired(true);
        }

        public override void DrawViewportMeshes(IGH_PreviewArgs args)
        {
            if (previewIndex < 0) base.DrawViewportMeshes(args);
        }

        public override void DrawViewportWires(IGH_PreviewArgs args)
        {
            if (previewIndex < 0 || previewIndex >= rows.Count) { base.DrawViewportWires(args); return; }
            var pair = rows[previewIndex].Pair;
            void Outline(Panel p, System.Drawing.Color colour)
            {
                var polygon = (SAM.Geometry.Spatial.Polygon3D)p.GetFace3D().GetExternalEdge3D();
                var points = polygon.GetPoints().Select(v => new global::Rhino.Geometry.Point3d(v.X, v.Y, v.Z)).ToList();
                points.Add(points[0]);
                args.Display.DrawPolyline(points, colour, 4);
            }
            Outline(pair.First, System.Drawing.Color.DeepSkyBlue);
            Outline(pair.Second, System.Drawing.Color.OrangeRed);
        }

        protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
        {
            base.AppendAdditionalComponentMenuItems(menu);
            Menu_AppendSeparator(menu);
            var pick = Menu_AppendItem(menu, "Preview gap", null, rows.Count > 0);
            ToolStripDropDown list = pick.DropDown;
            for (int i = 0; i < rows.Count; i++)
            {
                int index = i;
                if (rows.Count > 25 && i % 25 == 0)
                    list = Menu_AppendItem(pick.DropDown, $"Gaps {i + 1} to {System.Math.Min(i + 25, rows.Count)}", null).DropDown;
                Menu_AppendItem(list, rows[i].Label, (s, e) => Preview(index), true, i == previewIndex);
            }
            if (previewIndex >= 0 && previewIndex < rows.Count)
            {
                var row = rows[previewIndex];
                string key = row.Pair.ApprovalKey;
                bool remove = key != null && approved.Contains(key);
                string action = remove ? "Remove approval" : "Approve";
                Menu_AppendItem(menu, row.Allowed ? $"{action} gap {previewIndex + 1}" : "Review only - no safe trial",
                    (s, e) =>
                    {
                        if (!row.Allowed || key == null) return;
                        RecordUndoEvent("Change gap approval");
                        if (remove) approved.Remove(key); else approved.Add(key);
                        ExpireSolution(true);
                    }, row.Allowed);
                Menu_AppendItem(menu, "Show all gaps", (s, e) => Preview(-1));
            }
            else
                Menu_AppendItem(menu, rows.Count == 0 ? "No gaps to preview" : "Preview a gap before approving", null, false);
            Menu_AppendItem(menu, $"Clear all saved gap approvals ({approved.Count})", (s, e) =>
            {
                RecordUndoEvent("Clear gap approvals");
                approved.Clear();
                ExpireSolution(true);
            }, approved.Count > 0);
        }



        protected override GH_SAMParam[] Inputs
        {
            get
            {
                var run = new Param_Boolean { Name = "_run", NickName = "_run", Access = GH_ParamAccess.item,
                    Description = "True scans the input. False passes the original list to Panels and clears this scan. Saved decisions remain. Default False." };
                run.SetPersistentData(false);
                var distance = new Param_Number { Name = "_searchDistance_", NickName = "_searchDistance_",
                    Access = GH_ParamAccess.item, Optional = true, Description = "Largest clear distance to inspect, in metres (default 0.75). This limits the search only. Increasing it will not move a panel. Look for nearby parallel faces with more than 55% projected overlap of the smaller face." };
                distance.SetPersistentData(.75);
                var covered = new Param_Boolean { Name = "_includeCovered_", NickName = "_includeCovered_",
                    Access = GH_ParamAccess.item, Optional = true, Description = "True also lists gaps beyond usual limits already covered by local panel settings. These pairs require no change. Default False." };
                covered.SetPersistentData(false);
                var apply = new Param_Boolean { Name = "_applyApproved_", NickName = "_applyApproved_",
                    Access = GH_ParamAccess.item, Optional = true, Description = "Default False. After inspecting a gap, right-click and approve it. True sets the suggested local bucket on copies of approved panels and recomputes the connected solve. False restores originals. Check Diagnostics for conflicts." };
                apply.SetPersistentData(false);
                return new[]
                {
                    new GH_SAMParam(new GooPanelParam { Name = "_panels", NickName = "_panels", Access = GH_ParamAccess.list,
                        Description = "Original planar polygonal surfaces around rooms, in metres. Use one building per branch. Preserve local SolverProperties. Do not feed already extended panels, a solved cluster or a mixture of different models." }, ParamVisibility.Binding),
                    new GH_SAMParam(run, ParamVisibility.Binding),
                    new GH_SAMParam(distance, ParamVisibility.Binding),
                    new GH_SAMParam(covered, ParamVisibility.Binding),
                    new GH_SAMParam(apply, ParamVisibility.Binding),
                    new GH_SAMParam(new Param_String { Name = "approvedPairs_", NickName = "approvedPairs_", Access = GH_ParamAccess.list,
                        Optional = true, Description = "Legacy input for saved v4 definitions only. For new work, use Preview gap and Approve gap from the component menu." }, ParamVisibility.Voluntary)
                };
            }
        }

        protected override GH_SAMParam[] Outputs => new[]
        {
            new GH_SAMParam(new GooPanelParam { Name = "First", NickName = "First", Access = GH_ParamAccess.list, Description = "First source panel of each pair. The first list item is Gap 1 in Review. Preview gap draws this boundary in blue." }, ParamVisibility.Binding),
            new GH_SAMParam(new GooPanelParam { Name = "Second", NickName = "Second", Access = GH_ParamAccess.list, Description = "Partner of First at the same list position. Preview gap draws it in orange. Confirm the space between them should be solid." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_Number { Name = "Gaps", NickName = "Gaps", Access = GH_ParamAccess.list, Description = "Perpendicular plane separation in metres, in the same order as Review. This measures the gap and does not specify how far to move either face." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "TrialBuckets", NickName = "TrialBuckets", Access = GH_ParamAccess.list, Description = "Text for each pair. Trial is the suggested local joining limit rounded up to 1 mm. Covered means an existing limit is sufficient. Check only means there is insufficient geometric evidence to recommend a change." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "Review", NickName = "Review", Access = GH_ParamAccess.list, Description = "One line per gap on the original input. Compare distance, current joining limit, suggested action and overlap as a percentage of the smaller panel. Right-click and preview the same gap number before approving." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "Diagnostics", NickName = "Diagnostics", Access = GH_ParamAccess.list, Description = "Read this after each run. Reports incomplete scans, skipped geometry, approved changes or why nothing changed. Check the SolveRooms Diagnostics separately for room recovery and closure." }, ParamVisibility.Binding),
            new GH_SAMParam(new GooPanelParam { Name = "Panels", NickName = "Panels", Access = GH_ParamAccess.list,
                Description = "Complete panel list in input order. Connect directly to SolveRooms _panels. Changes affect copies only. Legacy route: Solve3D with _joinRoomSkins_ enabled, where a downstream global bucket can overwrite them." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "ApprovalKeys", NickName = "ApprovalKeys", Access = GH_ParamAccess.list,
                Description = "Compatibility output for older definitions. New approvals are stored in the Grasshopper document automatically." }, ParamVisibility.Voluntary)
        };

        protected override void SolveInstance(IGH_DataAccess data)
        {
            bool run = false;
            var panels = new List<Panel>();
            int output = Params.IndexOfOutputParam("Panels");
            void Publish(IEnumerable<Panel> values)
            {
                if (output < 0) return;
                if (Params.Output[output] is IGH_PreviewObject preview) preview.Hidden = true;
                data.SetDataList(output, values.Select(p => new GooPanel(p)).ToList());
            }
            int runInput = Params.IndexOfInputParam("_run");
            int panelsInput = Params.IndexOfInputParam("_panels");
            void Set<T>(string name, List<T> values)
            {
                int index = Params.IndexOfOutputParam(name);
                if (index >= 0) data.SetDataList(index, values);
            }
            if (runInput < 0 || !data.GetData(runInput, ref run) || !run)
            {
                if (output >= 0 && panelsInput >= 0 && data.GetDataList(panelsInput, panels)) Publish(panels);
                return;
            }
            double distance = .75;
            int distanceInput = Params.IndexOfInputParam("_searchDistance_");
            if (distanceInput >= 0) data.GetData(distanceInput, ref distance);
            void Report(string text, DiagnosticSeverity severity)
            {
                var record = global::SAM.Core.OCCT.Query.CreateDiagnosticRecord("SAM_OCCT_GAP_REVIEW: " + text, severity, DiagnosticDetail.Summary);
                Set("Diagnostics", OcctDiagnosticReporter.Report(this, new[] { record }, DiagnosticDetail.Summary));
            }
            if (panelsInput < 0 || !data.GetDataList(panelsInput, panels) || panels.Count == 0 || !(distance > 0 && distance < double.PositiveInfinity))
            {
                Report("Supply original panels and a positive finite search distance in metres.", DiagnosticSeverity.Error);
                return;
            }
            bool includeCovered = false;
            int coveredInput = Params.IndexOfInputParam("_includeCovered_");
            if (coveredInput >= 0) data.GetData(coveredInput, ref includeCovered);
            bool apply = false;
            var keys = new List<string>();
            int toggle = Params.IndexOfInputParam("_applyApproved_");
            int approvals = Params.IndexOfInputParam("approvedPairs_");
            if (toggle >= 0 && output >= 0) data.GetData(toggle, ref apply);
            if (apply && approvals >= 0) data.GetDataList(approvals, keys);
            if (apply) keys.AddRange(approved);
            RoomSkinGapReview review;
            try { review = RoomSkinGapReview.Scan(panels, distance, includeCovered: includeCovered, approvedPairs: apply ? keys : null); }
            catch (ArgumentException e) { Report(e.Message, DiagnosticSeverity.Error); return; }
            var pairs = review.Pairs;
            Publish(review.PreparedPanels);
            int keyOutput = Params.IndexOfOutputParam("ApprovalKeys");
            if (keyOutput >= 0) data.SetDataList(keyOutput, pairs.Select(p => p.ApprovalKey ?? "").ToList());
            Set("First", pairs.Select(p => new GooPanel(p.First)).ToList());
            Set("Second", pairs.Select(p => new GooPanel(p.Second)).ToList());
            Set("Gaps", pairs.Select(p => p.Gap).ToList());
            string Advice(RoomSkinGapReview.Pair pair) => pair.Covered ? "covered by stamp" :
                pair.TrialBucket.HasValue ? FormattableString.Invariant($"trial {pair.TrialBucket.Value:0.###} m") : "check only - unconfirmed sides";
            Set("TrialBuckets", pairs.Select(Advice).ToList());
            var notes = new List<string>();
            foreach (var p in pairs)
            {
                bool saved = p.ApprovalKey != null && approved.Contains(p.ApprovalKey);
                string label = FormattableString.Invariant($"Gap {rows.Count + 1} | {p.Gap:0.####} m | {Advice(p)}") + (saved ? " | approved" : "");
                rows.Add((p, label, p.TrialBucket.HasValue && !review.Truncated && review.Skipped == 0));
                notes.Add(label + FormattableString.Invariant($" | limit {p.CurrentLimit:0.####} m | overlap {p.OverlapFraction:P0}"));
            }
            Set("Review", notes);
            Message = rows.Count == 0 ? "No candidates" : "Right-click to preview";
            Report((review.Truncated ? "Partial scan. Limit reached. Isolate a region and retry. " : "") +
                $"{pairs.Count} pairs from {panels.Count} panels. Skipped {review.Skipped} unsupported inputs or projections. " +
                (apply ? review.ApplicationMessage : "No changes applied. Right-click to preview a gap. Approve solid partitions only, then enable Apply approved."),
                review.Truncated || review.Skipped > 0 || (apply && review.AppliedCount == 0) ? DiagnosticSeverity.Warning : DiagnosticSeverity.Info);
        }
    }
}
