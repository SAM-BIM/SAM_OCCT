// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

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
        public override string LatestComponentVersion => "1.0.0";
        protected override System.Drawing.Bitmap Icon => SAMOCCTIcon.SAM_GH_SpacePluralValidate;

        public SAMOCCTReviewRoomSkinGaps() : base("SAMOCCT.ReviewRoomSkinGaps", "SAMOCCT.ReviewRoomSkinGaps",
            "Find parallel original panels beyond room-skin joining limits. Check ownership, intervening rooms and intentional separations before testing any local change.", "SAM", "OCCT") { }

        protected override GH_SAMParam[] Inputs
        {
            get
            {
                var run = new Param_Boolean { Name = "_run", NickName = "_run", Access = GH_ParamAccess.item,
                    Description = "Run a read-only scan. Default false." };
                run.SetPersistentData(false);
                var distance = new Param_Number { Name = "_searchDistance_", NickName = "_searchDistance_",
                    Access = GH_ParamAccess.item, Optional = true, Description = "Maximum gap to inspect in metres. Default 0.75. Does not change the solver." };
                distance.SetPersistentData(.75);
                var covered = new Param_Boolean { Name = "_includeCovered_", NickName = "_includeCovered_",
                    Access = GH_ParamAccess.item, Optional = true, Description = "Also show gaps above defaults already within local bucket limits. Default false." };
                covered.SetPersistentData(false);
                return new[]
                {
                    new GH_SAMParam(new GooPanelParam { Name = "_panels", NickName = "_panels", Access = GH_ParamAccess.list,
                        Description = "Original polygonal room skins with local SolverProperties. Supply one building per branch." }, ParamVisibility.Binding),
                    new GH_SAMParam(run, ParamVisibility.Binding),
                    new GH_SAMParam(distance, ParamVisibility.Binding),
                    new GH_SAMParam(covered, ParamVisibility.Binding)
                };
            }
        }

        protected override GH_SAMParam[] Outputs => new[]
        {
            new GH_SAMParam(new GooPanelParam { Name = "First", NickName = "First", Access = GH_ParamAccess.list, Description = "First original panel of each candidate pair." }, ParamVisibility.Binding),
            new GH_SAMParam(new GooPanelParam { Name = "Second", NickName = "Second", Access = GH_ParamAccess.list, Description = "Second original panel at the same index." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_Number { Name = "Gaps", NickName = "Gaps", Access = GH_ParamAccess.list, Description = "Measured perpendicular distances in metres." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "TrialBuckets", NickName = "TrialBuckets", Access = GH_ParamAccess.list, Description = "Local trial values in metres rounded up to 1 mm. Verify intent first. A stamp can affect other neighbours." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "Review", NickName = "Review", Access = GH_ParamAccess.list, Description = "One note per pair. Overlap is relative to the smaller panel." }, ParamVisibility.Binding),
            new GH_SAMParam(new Param_String { Name = "Diagnostics", NickName = "Diagnostics", Access = GH_ParamAccess.list, Description = "Scan coverage and limits. No model changes." }, ParamVisibility.Binding)
        };

        protected override void SolveInstance(IGH_DataAccess data)
        {
            bool run = false;
            if (!data.GetData(1, ref run) || !run) return;
            var panels = new List<Panel>();
            double distance = .75;
            data.GetData(2, ref distance);
            void Report(string text, DiagnosticSeverity severity)
            {
                var record = global::SAM.Core.OCCT.Query.CreateDiagnosticRecord("SAM_OCCT_GAP_REVIEW: " + text, severity, DiagnosticDetail.Summary);
                data.SetDataList(5, OcctDiagnosticReporter.Report(this, new[] { record }, DiagnosticDetail.Summary));
            }
            if (!data.GetDataList(0, panels) || panels.Count == 0 || !(distance > 0 && distance < double.PositiveInfinity))
            {
                Report("Supply original panels and a positive finite search distance in metres.", DiagnosticSeverity.Error);
                return;
            }
            bool includeCovered = false;
            data.GetData(3, ref includeCovered);
            RoomSkinGapReview review;
            try { review = RoomSkinGapReview.Scan(panels, distance, includeCovered: includeCovered); }
            catch (ArgumentException e) { Report(e.Message, DiagnosticSeverity.Error); return; }
            var pairs = review.Pairs;
            data.SetDataList(0, pairs.Select(p => new GooPanel(p.First)).ToList());
            data.SetDataList(1, pairs.Select(p => new GooPanel(p.Second)).ToList());
            data.SetDataList(2, pairs.Select(p => p.Gap).ToList());
            string Advice(RoomSkinGapReview.Pair pair) => pair.Covered ? "covered by stamp" :
                pair.TrialBucket.HasValue ? FormattableString.Invariant($"trial {pair.TrialBucket.Value:0.###} m") : "check only - unconfirmed sides";
            data.SetDataList(3, pairs.Select(Advice).ToList());
            data.SetDataList(4, pairs.Select((p, i) => FormattableString.Invariant(
                $"[{i}] Gap {p.Gap:0.####} m | limit {p.CurrentLimit:0.####} m | {Advice(p)} | overlap {p.OverlapFraction:P0} | {p.First.Guid} / {p.Second.Guid}")).ToList());
            Report((review.Truncated ? "Partial scan. Limit reached. Isolate a region and retry. " : "") +
                $"{pairs.Count} pairs from {panels.Count} panels. Skipped {review.Skipped} unsupported inputs or projections. " +
                "Check for rooms, voids or deliberate joints between panels. No changes applied.",
                review.Truncated || review.Skipped > 0 ? DiagnosticSeverity.Warning : DiagnosticSeverity.Info);
        }
    }
}
