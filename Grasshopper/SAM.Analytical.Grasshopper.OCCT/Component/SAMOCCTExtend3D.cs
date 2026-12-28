// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using Grasshopper.Kernel;
using SAM.Analytical;
using SAM.Analytical.OCCT.Solver;
using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Core.Grasshopper;
using SAM.Geometry.Grasshopper;
using SAM.Geometry.Spatial;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Analytical.Grasshopper.OCCT
{
    /// <summary>
    /// Step 2 (managed) of the 3D panel solver, before the split: clean bucket (Step 1) then fill floors/roofs
    /// out to the surrounding walls and extend walls up to the cap above / down to the floor below. The walls
    /// overshoot their caps and the caps overshoot the walls on purpose - the native MakerVolume split that
    /// trims them back runs in SAMOCCT.Solve3D. Use this to review the pre-resolve fill/extend geometry.
    /// </summary>
    public class SAMOCCTExtend3D : GH_SAMVariableOutputParameterComponent
    {
        public override Guid ComponentGuid => new Guid("a7e4c92f-1b53-4d8a-9f26-3c70e1b8d4a5");

        public override string LatestComponentVersion => "0.12.0";

        public override GH_Exposure Exposure => GH_Exposure.tertiary;

        protected override System.Drawing.Bitmap Icon => SAMOCCTIcon.SAM_GH_PanelPluralExtend;

        public SAMOCCTExtend3D()
          : base("SAMOCCT.Extend3D", "SAMOCCT.Extend3D", "Step 2 (managed) of the 3D panel solver, before the split: clean bucket then fill floors/roofs out to the walls and extend walls up to the cap above / down to the floor below. Walls overshoot their caps on purpose - the native split that trims them runs in SAMOCCT.Solve3D. Use to review the fill/extend geometry before resolving.", "SAM", "OCCT")
        {
        }

        protected override GH_SAMParam[] Inputs
        {
            get
            {
                List<GH_SAMParam> result = new List<GH_SAMParam>();

                GooPanelParam panels = new GooPanelParam() { Name = "_panels", NickName = "_panels", Description = "SAM Analytical Panels to fill/extend. Air panels are carried through; the part of a floor/roof opening they cover always stays open, closeGapsUpTo_ decides about the rest. Typically the SAMOCCT.Clean3D output.", Access = GH_ParamAccess.list };
                panels.DataMapping = GH_DataMapping.Flatten;
                result.Add(new GH_SAMParam(panels, ParamVisibility.Binding));

                global::Grasshopper.Kernel.Parameters.Param_Number minBucketSize = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "bucket_", NickName = "bucket_", Description = "ACTIVE when inputAlreadyClean_=false (default). Capture half-width (m) for the general bucket snap: merges parallel walls whose perpendicular gap is <= this value. Larger = more merging. Works ALONGSIDE alignColinearOffset_ which controls a separate colinear-abut merge path. Default 0.4. Wire from SAMOCCT.AutoTune3D Bucket output. Renamed from minBucketSize_ in v0.10.0; reads the old name for backward compatibility.", Access = GH_ParamAccess.item };
                minBucketSize.SetPersistentData(0.4);
                result.Add(new GH_SAMParam(minBucketSize, ParamVisibility.Binding));

                global::Grasshopper.Kernel.Parameters.Param_Number thicknessFactor = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "thicknessFactor_", NickName = "thicknessFactor_", Description = "INERT when inputAlreadyClean_=true. Fraction of construction thickness used as capture half-width (floored at minBucketSize_). Default 0.6.", Access = GH_ParamAccess.item };
                thicknessFactor.SetPersistentData(0.6);
                result.Add(new GH_SAMParam(thicknessFactor, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Number fillMargin = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "fillMargin_", NickName = "fillMargin_", Description = "ACTIVE. Cap growth reach (m). How far floors/roofs grow outward past walls. Wire from SAMOCCT.AutoTune3D OptimalFill output. Default 0.5.", Access = GH_ParamAccess.item };
                fillMargin.SetPersistentData(0.5);
                result.Add(new GH_SAMParam(fillMargin, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Number alignColinearOffset = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "alignColinearOffset_", NickName = "alignColinearOffset_", Description = "ACTIVE when inputAlreadyClean_=false (default). Colinear wall abut merge distance (m): merges walls that are nearly colinear (same line, offset in plan). SEPARATE merge path from minBucketSize_ — both run independently. Smaller = stricter (fewer merges). Larger = more merging of close-colinear walls. Default 0.3. Wire from SAMOCCT.AutoTune3D Align output.", Access = GH_ParamAccess.item };
                alignColinearOffset.SetPersistentData(0.3);
                result.Add(new GH_SAMParam(alignColinearOffset, ParamVisibility.Binding));

                global::Grasshopper.Kernel.Parameters.Param_Number doubleWallGap = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "doubleWallGap_", NickName = "doubleWallGap_", Description = "ACTIVE when inputAlreadyClean_=false (default). EXPLICIT double-wall merge gap (m), default 0 = OFF. When set (> 0), after the bucket/align snap converges every chain of overlapping parallel walls whose planes sit within this gap is consolidated onto ONE plane (each wall moves at most this distance) — including anti-parallel pairs WIDER than the 0.3 m void guard that minBucketSize_/alignColinearOffset_ can never merge. Use for stacked multi-skin walls that leave tiny sliver spaces (e.g. 0.06/0.15 m) and for small building-to-building gaps (e.g. 0.35 m) that are modeling artifacts. STAMPED BUCKET SIZE: a per-panel SolverParameter.BucketSize stamp also acts as that panel's consolidation range (walls AND floors/roofs; one side suffices) — wire from SAM_Solver SolverProperties. The 3D analogue of the 2D SnapSolver.PerpendicularMergeTolerance. CAUTION: (a) a REAL corridor/shaft narrower than this value will be closed too; (b) when doubleWallGap_ exceeds fillMargin_, caps displaced by consolidation may not be re-grown — raise fillMargin_ to at least doubleWallGap_.", Access = GH_ParamAccess.item };
                doubleWallGap.SetPersistentData(0.0);
                result.Add(new GH_SAMParam(doubleWallGap, ParamVisibility.Binding));

                global::Grasshopper.Kernel.Parameters.Param_Number normalizeCapOffset = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "normalizeCapOffset_", NickName = "normalizeCapOffset_", Description = "INERT when inputAlreadyClean_=true. Cap plane normalization offset (m). Default 0.3.", Access = GH_ParamAccess.item };
                normalizeCapOffset.SetPersistentData(0.3);
                result.Add(new GH_SAMParam(normalizeCapOffset, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Number bucketBetweenLevels = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "bucketBetweenLevels_", NickName = "bucketBetweenLevels_", Description = "ACTIVE. Level-group merge band (m). Wire from SAMOCCT.AutoTune3D OptimalBand output. Default 0.21; 0 = off.", Access = GH_ParamAccess.item };
                bucketBetweenLevels.SetPersistentData(SolverComponentDefaults.BucketBetweenLevels);
                result.Add(new GH_SAMParam(bucketBetweenLevels, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Boolean inputAlreadyClean = new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "inputAlreadyClean_", NickName = "inputAlreadyClean_", Description = "Condition-only mode (P2, §2): when true, the supplied panels are treated as the EXACT Clean3D result - Stage A (clean bucket) is SKIPPED, stamped parameters are reused and only the extend/fill conditioning runs. Use for the exact Clean3D -> Extend3D handoff so the chain does not clean twice. false = the legacy path (an internal clean runs first; default).", Access = GH_ParamAccess.item };
                inputAlreadyClean.SetPersistentData(false);
                result.Add(new GH_SAMParam(inputAlreadyClean, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Boolean directionalCapGrow = new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "directionalCapGrow_", NickName = "directionalCapGrow_", Description = "ACTIVE. Directional (true) vs uniform (false) cap growth. Wire from SAMOCCT.AutoTune3D OptimalDirCap output. Default false.", Access = GH_ParamAccess.item };
                directionalCapGrow.SetPersistentData(false);
                result.Add(new GH_SAMParam(directionalCapGrow, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Number closeGapsUpTo = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "closeGapsUpTo_", NickName = "closeGapsUpTo_", Description = "The widest floor/roof opening (m) without an Air panel to close. 0 (default) keeps every opening; a very large value, e.g. 1000, closes them all. Width = diameter of the largest circle that fits inside the opening: the short side of a rectangle, the widest place of an irregular shape. Where an Air panel covers part of an opening, each uncovered piece is measured on its own. Every opening closed, or kept without an Air panel, gives a warning with its size and place. It applies twice: to openings drawn in a supplied floor or roof, when the input is cleaned (skipped when inputAlreadyClean_ is true), and to every opening left, such as a gap between slab pieces, when floors and roofs grow (skipped when fillMargin_ is 0; the openings left then stay open). To close a gap between slab pieces use a fillMargin_ above 0. Use the same value in SAMOCCT.Clean3D. A definition saved without this input keeps closing every opening that has no Air panel.", Access = GH_ParamAccess.item };
                closeGapsUpTo.SetPersistentData(SolverComponentDefaults.CloseGapsUpTo);
                result.Add(new GH_SAMParam(closeGapsUpTo, ParamVisibility.Binding));

                global::Grasshopper.Kernel.Parameters.Param_Number slitMinGap = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "slitMinGap_", NickName = "slitMinGap_", Description = "Minimum perpendicular gap (m) of a remaining double-wall/slit to report. Floored at the bucket capture width so only parallel panels OUTSIDE the bucket (not captured/merged by it) are reported.", Access = GH_ParamAccess.item };
                slitMinGap.SetPersistentData(0.02);
                result.Add(new GH_SAMParam(slitMinGap, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Number slitMaxGap = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "slitMaxGap_", NickName = "slitMaxGap_", Description = "Maximum perpendicular gap (m) of a remaining double-wall/slit to report in the slits diagnostics.", Access = GH_ParamAccess.item };
                slitMaxGap.SetPersistentData(0.5);
                result.Add(new GH_SAMParam(slitMaxGap, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Number slitMaxOverlap = new global::Grasshopper.Kernel.Parameters.Param_Number() { Name = "slitMaxOverlap_", NickName = "slitMaxOverlap_", Description = "Maximum parallel overlap length (m) reported as a slit. Longer side-by-side runs are ignored. 0 = no limit.", Access = GH_ParamAccess.item };
                slitMaxOverlap.SetPersistentData(2.0);
                result.Add(new GH_SAMParam(slitMaxOverlap, ParamVisibility.Voluntary));

                global::Grasshopper.Kernel.Parameters.Param_Boolean run = new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "_run", NickName = "_run", Description = "Run", Access = GH_ParamAccess.item };
                run.SetPersistentData(false);
                result.Add(new GH_SAMParam(run, ParamVisibility.Binding));

                return result.ToArray();
            }
        }

        protected override GH_SAMParam[] Outputs
        {
            get
            {
                List<GH_SAMParam> result = new List<GH_SAMParam>();
                result.Add(new GH_SAMParam(new GooPanelParam() { Name = "Panels", NickName = "Panels", Description = "Filled/extended panels (pre-resolve), for REVIEW only. Floors/roofs grown out to the walls and walls extended to their caps (overshooting); not yet trimmed. Carry BucketSize/Weight so SAMAnalytical.Visualize draws the capture slab (bucket). Do NOT pipe these into SAMOCCT.Solve3D - it re-extends internally; feed Solve3D the original (or Clean3D) panels instead.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new GooSAMGeometryParam() { Name = "Slits", NickName = "Slits", Description = "Remaining double-wall/slit diagnostics as short connector Segment3Ds between near-parallel wall axes. Same detection as AutoTuneSolver.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new GooPanelParam() { Name = "SlitPanels", NickName = "SlitPanels", Description = "Panels whose section axes touch a remaining slit. Use these to spot double-wall/problem panels before Solve3D.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new GooPanelParam() { Name = "OpenPanels", NickName = "OpenPanels", Description = "Walls whose feet do NOT close into a loop in plan after the extend - they still have an end no other wall meets. Raise their MaxExtend (SolverParameter.MaxExtend) or bucket size and re-run so floors/roofs can fill a closed polysurface.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_Point() { Name = "OpenEnds", NickName = "OpenEnds", Description = "Locations of the open (naked-in-plan) wall-foot ends - the corners where the loop does not close.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "Diagnostics", NickName = "Diagnostics", Description = "Diagnostics", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_Boolean() { Name = "Successful", NickName = "Successful", Description = "Run successfully?", Access = GH_ParamAccess.item }, ParamVisibility.Binding));

                // Phase 8: pre-resolve reporting.
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "SourceMap", NickName = "SourceMap", Description = "One line per input source: which filled/extended output face(s) it contributed to.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "LevelFrames", NickName = "LevelFrames", Description = "One line per clustered RAW level datum (elevation, tilt, cap count) - the pinned 0.15 m band. Empty when the model formed no frames.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));

                // P2 (docs/CONTROLLED_WORKFLOW_PLAN.md §4): level groups + clean observability.
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "LevelGroups", NickName = "LevelGroups", Description = "One line per level GROUP (P2): the merged storey datum caps normalize onto (elevation, the raw frames it merged, cap count, spread, tilt). Equals LevelFrames when bucketBetweenLevels = 0. Empty on the inputAlreadyClean path only if the supplied panels form no cap frame.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "CleanReport", NickName = "CleanReport", Description = "Per-panel clean observability (P2): SAM_OCCT_CLEAN3D_LEVELS/_LEVELGROUP + one SAM_OCCT_CLEAN3D_PANEL line per applied clean action, with the resolved BucketSize/Weight/MaxExtend and their provenance. Empty on the inputAlreadyClean path (Stage A skipped - only a CLEAN-SKIPPED diagnostic appears instead).", Access = GH_ParamAccess.list }, ParamVisibility.Binding));

                // E3 (docs/EXTEND3D_ROBUST_HANDOVER.md): per-panel extend observability.
                result.Add(new GH_SAMParam(new global::Grasshopper.Kernel.Parameters.Param_String() { Name = "ExtendReport", NickName = "ExtendReport", Description = "One SAM_OCCT_EXTEND3D_PANEL line per applied extend/fill op: which panel (source Guid + solver index), which edge (top / bottom / plan-start / plan-end / cap-grow), measured from -> to, toward what target (cap index + scalar or sloped-plane branch, or the 2D plan-loop, or walls-directional/walls-measured/fixed-margin for a cap grow), the overshoot and the lateral-cap flag - followed by any SAM_OCCT_EXTEND3D_RISKY line it carries (P3: near a reach limit, a fallback to a less precise grow, a new coplanar overlap). Real decision points that left a panel untouched instead emit SAM_OCCT_EXTEND3D_SKIP (P3: no target in reach, already at target, length-ratio capped, ambiguous target, degenerate geometry, or the fill margin too small) - never silent. Also carries any SAM_OCCT_EXTEND3D_HOLE_DROPPED a footprint trim recorded.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));
                result.Add(new GH_SAMParam(new GooSAMGeometryParam() { Name = "ExtendPreview", NickName = "ExtendPreview", Description = "Moved-edge preview: a Segment3D from -> to for each wall edge the extend moved (top/base raised/lowered at the wall centre, plan ends grown). Cap grows are in-plane offsets with no single edge and contribute none. Drop alongside the panels to see what moved and how far.", Access = GH_ParamAccess.list }, ParamVisibility.Binding));

                return result.ToArray();
            }
        }

        protected override void SolveInstance(IGH_DataAccess dataAccess)
        {
            int index_Successful = Params.IndexOfOutputParam("Successful");
            if (index_Successful != -1)
            {
                dataAccess.SetData(index_Successful, false);
            }

            int index;

            bool run = false;
            index = Params.IndexOfInputParam("_run");
            if (index == -1 || !dataAccess.GetData(index, ref run) || !run)
            {
                return;
            }

            List<Panel> panels = new List<Panel>();
            index = Params.IndexOfInputParam("_panels");
            if (index == -1 || !dataAccess.GetDataList(index, panels) || panels.Count == 0)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Invalid panels");
                return;
            }

            double minBucketSize = 0.4;
            index = Params.IndexOfInputParam("bucket_");
            if (index == -1) index = Params.IndexOfInputParam("minBucketSize_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref minBucketSize);
            }

            double thicknessFactor = 0.6;
            index = Params.IndexOfInputParam("thicknessFactor_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref thicknessFactor);
            }

            double fillMargin = 0.5;
            index = Params.IndexOfInputParam("fillMargin_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref fillMargin);
            }

            double alignColinearOffset = 0.3;
            index = Params.IndexOfInputParam("alignColinearOffset_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref alignColinearOffset);
            }

            double doubleWallGap = 0.0;
            index = Params.IndexOfInputParam("doubleWallGap_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref doubleWallGap);
            }

            double normalizeCapOffset = 0.3;
            index = Params.IndexOfInputParam("normalizeCapOffset_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref normalizeCapOffset);
            }

            // The voluntary input is absent on old saved components AND fresh placements, so this fallback is
            // the effective GH default. Version-gated: documents saved before 0.7.0 keep the core default 0.
            double bucketBetweenLevels = SolverComponentDefaults.BucketBetweenLevelsFallback(ComponentVersion, "0.7.0");
            index = Params.IndexOfInputParam("bucketBetweenLevels_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref bucketBetweenLevels);
            }

            bool inputAlreadyClean = false;
            index = Params.IndexOfInputParam("inputAlreadyClean_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref inputAlreadyClean);
            }

            bool directionalCapGrow = false;
            index = Params.IndexOfInputParam("directionalCapGrow_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref directionalCapGrow);
            }

            double slitMinGap = 0.02;
            index = Params.IndexOfInputParam("slitMinGap_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref slitMinGap);
            }

            double slitMaxGap = 0.5;
            index = Params.IndexOfInputParam("slitMaxGap_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref slitMaxGap);
            }

            double slitMaxOverlap = 2.0;
            index = Params.IndexOfInputParam("slitMaxOverlap_");
            if (index != -1)
            {
                dataAccess.GetData(index, ref slitMaxOverlap);
            }

            // The input is mandatory on a new component, so it is absent only on one saved before it existed: that keeps its result.
            double closeGapsUpTo = double.PositiveInfinity;
            index = Params.IndexOfInputParam("closeGapsUpTo_");
            if (index != -1)
            {
                closeGapsUpTo = SolverComponentDefaults.CloseGapsUpTo;
                dataAccess.GetData(index, ref closeGapsUpTo);
            }

            if (double.IsNaN(closeGapsUpTo) || closeGapsUpTo < 0)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "closeGapsUpTo_ must be 0 or more. Use 0 to keep every opening.");
                return;
            }

            // weights/maxExtends null => read SolverParameter.Weight / SolverParameter.MaxExtend off each
            // panel (the same parameters SAMAnalytical.Visualize shows), so they can be tuned per panel.
            List<Panel> extendedPanels = panels.Extend3D(out List<string> diagnostics, out Solve3DReport report, closeGapsUpTo, weights: null, maxExtends: null, minBucketSize: minBucketSize, thicknessFactor: thicknessFactor, fillMargin: fillMargin, alignColinearOffset: alignColinearOffset, normalizeCapOffset: normalizeCapOffset, bucketBetweenLevels: bucketBetweenLevels, inputAlreadyClean: inputAlreadyClean, directionalCapGrow: directionalCapGrow, doubleWallGap: doubleWallGap);

            index = Params.IndexOfOutputParam("Panels");
            if (index != -1)
            {
                dataAccess.SetDataList(index, extendedPanels?.Select(x => new GooPanel(x)));
            }

            // Remaining double-wall/slit diagnostics on the filled/extended panels (same detector as
            // AutoTuneSolver). Only surface slits the bucket did NOT close: parallel panels whose
            // perpendicular gap is OUTSIDE the capture slab (gap > bucket width). Pairs within the bucket
            // are snapped/merged by the clean step, so reporting them is noise - floor the slit gap at the
            // bucket capture width.
            double slitGapFloor = System.Math.Max(slitMinGap, BucketCaptureWidth(extendedPanels, minBucketSize));
            List<Segment3D> slits = extendedPanels.Slits(out List<Panel> slitPanels, null, 0.2, slitGapFloor, slitMaxGap, slitMaxOverlap);

            index = Params.IndexOfOutputParam("Slits");
            if (index != -1)
            {
                dataAccess.SetDataList(index, slits?.Where(x => x != null).Select(x => new GooSAMGeometry(x)));
            }

            index = Params.IndexOfOutputParam("SlitPanels");
            if (index != -1)
            {
                dataAccess.SetDataList(index, slitPanels?.Where(x => x != null).Select(x => new GooPanel(x)));
            }

            // Plan-closure diagnostic: the walls whose feet still leave an open end (no other wall meets them),
            // and the open-corner locations. These are the panels to upgrade (MaxExtend / bucket) so the loops
            // close and floors/roofs can fill a closed polysurface.
            List<Panel> openPanels = panels.OpenPanels3D(out List<Point3D> openEndPoint3Ds, out List<string> openDiagnostics, weights: null, maxExtends: null, minBucketSize: minBucketSize, thicknessFactor: thicknessFactor, alignColinearOffset: alignColinearOffset, normalizeCapOffset: normalizeCapOffset, bucketBetweenLevels: bucketBetweenLevels, inputAlreadyClean: inputAlreadyClean, directionalCapGrow: directionalCapGrow, doubleWallGap: doubleWallGap);
            if (openDiagnostics != null)
            {
                diagnostics.AddRange(openDiagnostics);
            }

            index = Params.IndexOfOutputParam("OpenPanels");
            if (index != -1)
            {
                dataAccess.SetDataList(index, openPanels?.Where(x => x != null).Select(x => new GooPanel(x)));
            }

            index = Params.IndexOfOutputParam("OpenEnds");
            if (index != -1)
            {
                dataAccess.SetDataList(index, openEndPoint3Ds?.Where(x => x != null).Select(x => new global::Rhino.Geometry.Point3d(x.X, x.Y, x.Z)));
            }

            // The per-panel extend lines carry the severity recorded where each is produced (a level clip that could not
            // be made is an Error, a dropped kept extension piece a Warning): those become runtime messages, Info stays
            // log only. Text is never parsed. The Diagnostics output keeps the full legacy list unchanged.
            global::SAM.Core.Grasshopper.OCCT.OcctDiagnosticReporter.Report(this, SolverReportFormat.FormatClosureRecords(report?.Diagnostics, "SAM_OCCT_EXTEND3D").Concat(report?.ExtendPanelDiagnosticRecords ?? new List<DiagnosticRecord>()), DiagnosticDetail.Summary);

            index = Params.IndexOfOutputParam("Diagnostics");
            if (index != -1)
            {
                dataAccess.SetDataList(index, diagnostics);
            }

            if (index_Successful != -1)
            {
                dataAccess.SetData(index_Successful, extendedPanels != null && extendedPanels.Count != 0);
            }

            index = Params.IndexOfOutputParam("SourceMap");
            if (index != -1)
            {
                dataAccess.SetDataList(index, report?.FormatSourceMap());
            }

            index = Params.IndexOfOutputParam("LevelFrames");
            if (index != -1)
            {
                dataAccess.SetDataList(index, report == null ? null : SolverReportFormat.FormatLevelFrames(report.LevelFrames));
            }

            index = Params.IndexOfOutputParam("LevelGroups");
            if (index != -1)
            {
                dataAccess.SetDataList(index, report?.FormatLevelGroups());
            }

            index = Params.IndexOfOutputParam("CleanReport");
            if (index != -1)
            {
                dataAccess.SetDataList(index, report?.FormatCleanReport());
            }

            // E3 observability: per-panel extend summary (incl. any HOLE_DROPPED) + moved-edge preview.
            index = Params.IndexOfOutputParam("ExtendReport");
            if (index != -1)
            {
                dataAccess.SetDataList(index, report?.FormatExtendReport());
            }

            index = Params.IndexOfOutputParam("ExtendPreview");
            if (index != -1)
            {
                dataAccess.SetDataList(index, report?.ExtendPreviewSegment3Ds()?.Where(x => x != null).Select(x => new GooSAMGeometry(x)));
            }
        }

        /// <summary>
        /// The bucket capture width to use as the slit-gap floor: the largest <c>SolverParameter.BucketSize</c>
        /// stamped on the panels, so a parallel pair within ANY panel's capture slab (which the clean bucket
        /// snaps/merges) is not reported as a slit. Only pairs whose gap exceeds the bucket - the ones the
        /// bucket did not capture - are surfaced. Falls back to <paramref name="minBucketSize"/>.
        /// </summary>
        private static double BucketCaptureWidth(IEnumerable<Panel> panels, double minBucketSize)
        {
            double result = minBucketSize;
            foreach (Panel panel in panels ?? Enumerable.Empty<Panel>())
            {
                if (panel != null && panel.TryGetValue(SolverParameter.BucketSize, out double bucketSize) && !double.IsNaN(bucketSize) && bucketSize > result)
                {
                    result = bucketSize;
                }
            }

            return result;
        }
    }
}
