// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Analytical.Solver;
using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

namespace SAM.Analytical.OCCT.Solver
{
    public static partial class Modify
    {
        /// <summary>
        /// Analytical entry point for the true 3D panel solver. Wraps
        /// <see cref="Panel3DSnapSolver"/>: skips air panels, derives the capture width from each
        /// panel's real construction thickness, snaps lower-weight panels onto higher-weight
        /// backers in full 3D, and resolves junctions through the native OCCT kernel.
        /// </summary>
        /// <param name="panels">Panels to solve. Not modified; new panels are returned.</param>
        /// <param name="nakedPoint3Ds">Locations of naked (free) boundary edges reported by the validator.</param>
        /// <param name="diagnostics">Coded diagnostics describing the solve.</param>
        /// <param name="weights">Optional per-panel backer weights (aligned with the non-air panel order); null uses the default.</param>
        /// <param name="maxExtends">Optional per-panel lateral extend reach (the Solver's <c>SolverParameter.MaxExtend</c>),
        /// how far a wall may grow sideways to meet the next wall and close the plan loop; null reads
        /// <c>SolverParameter.MaxExtend</c> off each panel, falling back to 0.4 m.</param>
        /// <param name="minBucketSize">Lower bound on the capture half-width, in metres.</param>
        /// <param name="thicknessFactor">Fraction of construction thickness used as the capture half-width.</param>
        /// <param name="options">OCCT build options (distance/fuzzy/glue tolerances).</param>
        /// <param name="forceManagedPipeline">Diagnostic-only: skip the raw-first attempt and always run the
        /// managed clean/extend/resolve pipeline, even on input the raw solve would otherwise adopt watertight.
        /// Lets golden-master tests capture the managed-pipeline signature on well-modelled fixtures (see
        /// <see cref="Geometry.OCCT.Solver.Panel3DSnapSolver.ForceManagedPipeline"/>). Default false preserves
        /// the existing raw-first-then-managed-fallback behaviour.</param>
        /// <returns>The resolved panels, or null when no usable panels were supplied.</returns>
        public static List<Panel> Solve3D(
            this IEnumerable<Panel> panels,
            out List<Point3D> nakedPoint3Ds,
            out List<string> diagnostics,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            OcctBuildOptions options = null,
            bool forceManagedPipeline = false,
            double bucketBetweenLevels = 0.0,
            double doubleWallGap = 0.0)
        {
            return Solve3D(panels, out nakedPoint3Ds, out diagnostics, out _, weights, maxExtends, minBucketSize, thicknessFactor, alignColinearOffset, normalizeCapOffset, options, forceManagedPipeline, bucketBetweenLevels: bucketBetweenLevels, doubleWallGap: doubleWallGap);
        }

        /// <summary>
        /// Phase 4 overload: as <see cref="Solve3D(IEnumerable{Panel}, out List{Point3D}, out List{string}, IEnumerable{double}, IEnumerable{double}, double, double, double, double, OcctBuildOptions, bool)"/>,
        /// additionally reporting apertures that could not be re-hosted on any resolved panel (the
        /// orphan policy: docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md Phase 4). Solved panels
        /// preserve the source's Guid/parameters/construction on a clean 1:1 mapping, get a fresh Guid
        /// stamped with the original source's Guid on a split, and keep the dominant (largest-area)
        /// source's Guid (with the others stamped) on a merge - see <see cref="PanelReconstruction"/>.
        /// </summary>
        /// <param name="orphanedApertures">Apertures whose source panel contributed to the solve but no
        /// resolved output face came within <paramref name="maxApertureDistance"/> of them - original
        /// world-space geometry and source Guid, for manual re-hosting. Never silently dropped.</param>
        /// <param name="minApertureArea">Minimum aperture area to re-host onto a resolved panel (the Panel ctor's own gate).</param>
        /// <param name="maxApertureDistance">Max distance between a resolved panel and an aperture for it to be re-hosted there.</param>
        public static List<Panel> Solve3D(
            this IEnumerable<Panel> panels,
            out List<Point3D> nakedPoint3Ds,
            out List<string> diagnostics,
            out List<OrphanedAperture> orphanedApertures,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            OcctBuildOptions options = null,
            bool forceManagedPipeline = false,
            double minApertureArea = Tolerance.MacroDistance,
            double maxApertureDistance = Tolerance.MacroDistance,
            double bucketBetweenLevels = 0.0,
            double doubleWallGap = 0.0)
        {
            return Solve3D(panels, out nakedPoint3Ds, out diagnostics, out orphanedApertures, out _, weights, maxExtends, minBucketSize, thicknessFactor, alignColinearOffset, normalizeCapOffset, options, forceManagedPipeline, minApertureArea, maxApertureDistance, bucketBetweenLevels: bucketBetweenLevels, doubleWallGap: doubleWallGap);
        }

        /// <summary>
        /// Phase 8 overload: as <see cref="Solve3D(IEnumerable{Panel}, out List{Point3D}, out List{string}, out List{OrphanedAperture}, IEnumerable{double}, IEnumerable{double}, double, double, double, double, OcctBuildOptions, bool, double, double)"/>,
        /// additionally returning a <see cref="Solve3DReport"/> bundling every staged/diagnostic field the
        /// solver already produces (closure signatures, diagnostics, source map, cells, naked wires, Stage A
        /// clean faces, level frames) for Grasshopper inspection
        /// (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md Phase 8). Solves geometry identically to the
        /// other overloads; this only adds reporting.
        /// </summary>
        /// <param name="report">The staged solve snapshot; never null, even when the solve produced no result.</param>
        /// <param name="classifyCells">When true, runs the additive Phase 7b cell classification
        /// (<see cref="CellClassifier.ClassifyCells"/>) - one extra native envelope decode - and populates
        /// <see cref="Solve3DReport.CellRoles"/>. Default false (no extra native cost unless requested).</param>
        /// <param name="minCellVolume">Minimum cell volume (m3) below which a cell classifies <see cref="CellRole.Sliver"/>; only used when <paramref name="classifyCells"/> is true.</param>
        public static List<Panel> Solve3D(
            this IEnumerable<Panel> panels,
            out List<Point3D> nakedPoint3Ds,
            out List<string> diagnostics,
            out List<OrphanedAperture> orphanedApertures,
            out Solve3DReport report,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            OcctBuildOptions options = null,
            bool forceManagedPipeline = false,
            double minApertureArea = Tolerance.MacroDistance,
            double maxApertureDistance = Tolerance.MacroDistance,
            bool classifyCells = false,
            double minCellVolume = 0.05,
            double bucketBetweenLevels = 0.0,
            double doubleWallGap = 0.0)
            => Solve3DCore(panels, out nakedPoint3Ds, out diagnostics, out orphanedApertures, out report, null,
                weights, maxExtends, minBucketSize, thicknessFactor, alignColinearOffset, normalizeCapOffset, options,
                forceManagedPipeline, minApertureArea, maxApertureDistance, classifyCells, minCellVolume, bucketBetweenLevels, doubleWallGap);

        internal static List<Panel> Solve3DCore(
            IEnumerable<Panel> panels,
            out List<Point3D> nakedPoint3Ds,
            out List<string> diagnostics,
            out List<OrphanedAperture> orphanedApertures,
            out Solve3DReport report, System.Func<List<Face3D>, double, List<Face3D>> coplanarUnion,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            OcctBuildOptions options = null,
            bool forceManagedPipeline = false,
            double minApertureArea = Tolerance.MacroDistance,
            double maxApertureDistance = Tolerance.MacroDistance,
            bool classifyCells = false,
            double minCellVolume = 0.05,
            double bucketBetweenLevels = 0.0,
            double doubleWallGap = 0.0)
        {
            nakedPoint3Ds = new List<Point3D>();
            diagnostics = new List<string>();
            orphanedApertures = new List<OrphanedAperture>();
            report = null;

            // Structured twin of `diagnostics`, one record per line, built where each line is produced so the
            // severity is the producer's own (the text is never parsed). Additive: `diagnostics` is unchanged.
            List<DiagnosticRecord> diagnosticRecords = new List<DiagnosticRecord>();

            if (!PrepareInput(panels, minBucketSize, thicknessFactor, out List<Face3D> face3Ds, out List<double> bucketSizes, out List<Panel> sources))
            {
                AddDiagnosticLine(diagnostics, diagnosticRecords, "SAM_OCCT_SOLVE3D_INPUT_EMPTY: No valid non-air panel geometry was supplied.", DiagnosticSeverity.Error);
                report = new Solve3DReport(false, null, null, null, null, sources, null, null, null, null, null, false, 0) { DiagnosticRecords = diagnosticRecords };
                return null;
            }

            List<double> effectiveWeights = ResolveWeights(weights, sources);
            List<double> effectiveMaxExtends = ResolveMaxExtends(maxExtends, sources);

            Panel3DSnapSolver solver = new Panel3DSnapSolver(face3Ds, bucketSizes, effectiveWeights, effectiveMaxExtends)
            {
                CoplanarUnion = coplanarUnion,
                Up = ResolveUp(sources),
                AlignColinearOffset = alignColinearOffset,
                NormalizeCapOffset = normalizeCapOffset,
                ForceManagedPipeline = forceManagedPipeline,
                BucketBetweenLevels = bucketBetweenLevels,
                DoubleWallGap = doubleWallGap,
                ConsolidationRanges = ResolveConsolidationRanges(sources),
                ContactEvidences = ResolveContactEvidences(sources)
            };
            solver.Execute(options);

            // Diagnostics only: a managed result can be closed and still lack rooms that the input shows.
            DrawnVolumeCheck.Run(solver.GetDrawnCells, solver.Cells, solver.MinCellVolume, solver.GetCaptureEvidence, solver.Diagnostics);
            // A room that is open in the input is no closed volume there, so that check cannot miss it.
            OpenRoomCheck.Run(face3Ds, solver.Cells, solver.GetDrawnCells, solver.Diagnostics);

            nakedPoint3Ds = solver.NakedEdgePoint3Ds ?? new List<Point3D>();

            List<Face3D> resolved = solver.ResolvedFace3Ds;
            if (resolved == null || resolved.Count == 0)
            {
                AddDiagnosticLine(diagnostics, diagnosticRecords, "SAM_OCCT_SOLVE3D_NO_RESULT: The solver produced no resolved faces.", DiagnosticSeverity.Error);
                report = BuildReport(solver, sources, options, classifyCells, minCellVolume, diagnosticRecords: diagnosticRecords);
                return new List<Panel>();
            }

            double tolerance = options?.Tolerance ?? Tolerance.Distance;

            // Phase 4: rebuild via the source-set-aware policy (1:1 keeps the source's Guid, a split gets
            // fresh Guids stamped back to the source, a merge keeps the dominant source's Guid) instead of
            // the single-winner BuildPanels/NearestSourceIndex path. solver.SourceMap is always populated
            // (exact via composed native history when Phase 3 provided it, geometric fallback otherwise),
            // so every resolved face still gets a Panel even where history is unavailable.
            List<Panel> result = PanelReconstruction.Build(resolved, sources, solver.SourceMap, bucketSizes, effectiveWeights, effectiveMaxExtends, tolerance, out orphanedApertures, minApertureArea, maxApertureDistance);

            foreach (OrphanedAperture orphan in orphanedApertures)
            {
                AddDiagnosticLine(diagnostics, diagnosticRecords, string.Format(
                    "SAM_OCCT_SOLVE3D_APERTURE_ORPHANED: Aperture {0} from source panel {1} did not land within {2} m of any resolved panel; returned for manual re-hosting.",
                    orphan.Aperture?.Guid,
                    orphan.SourceGuid,
                    maxApertureDistance), DiagnosticSeverity.Warning, DiagnosticDetail.Summary);
            }

            // Step-2 gap-fill faces (residual naked-boundary loops) become air panels: each is emitted as a
            // PanelType.Air panel (null construction), a virtual boundary rather than solid wall. Sliver
            // loops (near-zero area) are micro-gaps the native resolve leaves around aligned/merged edges -
            // skip them so they do not surface as degenerate air panels.
            const double minAirArea = 1e-4; // 1 cm^2: below any real opening/gap, above float-noise slivers
            int airCount = 0;
            foreach (Face3D holeFace3D in solver.HoleFillFace3Ds ?? new List<Face3D>())
            {
                if (holeFace3D == null || !holeFace3D.IsValid() || holeFace3D.GetArea() <= minAirArea)
                {
                    continue;
                }

                Panel airPanel = global::SAM.Analytical.Create.Panel(null, PanelType.Air, holeFace3D);
                if (airPanel != null)
                {
                    // Provenance-stamped so a gap-fill air panel is distinguishable from a "real" opening
                    // an analytical model might otherwise carry (docs plan Phase 4).
                    airPanel.SetValue(PanelProvenanceParameter.Provenance, "GapFill");
                    result.Add(airPanel);
                    airCount++;
                }
            }

            AddDiagnosticLine(diagnostics, diagnosticRecords, string.Format(
                "SAM_OCCT_SOLVE3D_AIR: Created {0} air panel(s) from closed gaps.", airCount), DiagnosticSeverity.Info);

            AddDiagnosticLine(diagnostics, diagnosticRecords, string.Format(
                "SAM_OCCT_SOLVE3D_RESULT: Solved {0} panel(s) into {1} resolved panel(s); nativeResolved={2}; {3} cell(s); {4} naked edge(s).",
                face3Ds.Count,
                result.Count,
                solver.NativeResolved,
                solver.ResolvedCellCount,
                nakedPoint3Ds.Count), DiagnosticSeverity.Info);

            // Surface the structured solver diagnostics (gate rejections, adopted level, ...) alongside the
            // existing SAM_OCCT_* summary lines, so every rejection's reason is visible without changing this
            // method's List<string> diagnostics contract.
            List<DiagnosticRecord> solverDiagnosticRecords = SolverReportFormat.FormatDiagnosticRecords(solver.Diagnostics, "SAM_OCCT_SOLVE3D");
            diagnostics.AddRange(solverDiagnosticRecords.ConvertAll(x => x.Text));
            diagnosticRecords.AddRange(solverDiagnosticRecords);

            // E3 observability: one SAM_OCCT_EXTEND3D_PANEL line per applied managed extend/fill op (empty on a
            // raw-adopted solve), plus any SAM_OCCT_EXTEND3D_HOLE_DROPPED a footprint trim recorded (E1/R6).
            foreach (string line in SolverReportFormat.FormatExtendRecords(solver.ExtendRecords, sources))
            {
                AddDiagnosticLine(diagnostics, diagnosticRecords, line, DiagnosticSeverity.Info);
            }

            AppendExtendPanelDiagnostics(diagnostics, diagnosticRecords, solver.SnappedPanels);

            AppendInputEffectDiagnostics(diagnostics, sources, inputAlreadyClean: false, "SAM_OCCT_SOLVE3D", diagnosticRecords);

            report = BuildReport(solver, sources, options, classifyCells, minCellVolume, diagnosticRecords: diagnosticRecords);

            return result;
        }

        /// <summary>Assembles a <see cref="Solve3DReport"/> from a solver that has already run <c>Execute</c>,
        /// optionally running the additive Phase 7b cell classification.</summary>
        private static Solve3DReport BuildReport(Panel3DSnapSolver solver, List<Panel> sources, OcctBuildOptions options, bool classifyCells, double minCellVolume, List<string> cleanReportLines = null, List<DiagnosticRecord> diagnosticRecords = null)
        {
            IReadOnlyList<CellRole> cellRoles = null;
            if (classifyCells && solver.Cells != null && solver.Cells.Count != 0)
            {
                cellRoles = CellClassifier.ClassifyCells(solver.Cells, solver.ResolvedFace3Ds, minCellVolume, options, solver.Diagnostics);
            }

            return new Solve3DReport(
                solver.RawAdopted,
                solver.Signature,
                solver.RawAttemptSignature,
                solver.Diagnostics,
                solver.SourceMap,
                sources,
                solver.Cells,
                cellRoles,
                solver.NakedWires,
                solver.CleanFace3Ds,
                solver.LevelFrames,
                solver.NativeResolved,
                solver.ResolvedCellCount,
                resolvedCellComplex: solver.ResolvedCellComplex,
                extendRecords: solver.ExtendRecords,
                extendPanelDiagnostics: SolverReportFormat.FormatExtendPanelDiagnostics(solver.SnappedPanels),
                levelGroups: solver.LevelGroups,
                cleanRecords: solver.CleanRecords,
                cleanReportLines: cleanReportLines)
            {
                DiagnosticRecords = diagnosticRecords ?? new List<DiagnosticRecord>(),
                ExtendPanelDiagnosticRecords = SolverReportFormat.FormatExtendPanelDiagnosticRecords(solver.SnappedPanels),
            };
        }

        /// <summary>
        /// Adds one coded diagnostic line to the legacy list and its structured twin. The severity is supplied by the
        /// caller that produces the line; the code is the leading <c>CODE:</c> token and is used only to look up the
        /// Info detail level, never to decide the severity.
        /// </summary>
        /// <summary>
        /// Adds the per-panel extend lines of the conditioned panels (<see cref="SolverReportFormat.FormatExtendPanelDiagnostics"/>)
        /// to the legacy list and their structured twins, each with the severity the panel recorded where the line was
        /// produced (<see cref="SolverReportFormat.FormatExtendPanelDiagnosticRecords"/>): a level clip that could not be
        /// made stays an Error at every detail level. Solve3D's path for these lines.
        /// </summary>
        internal static void AppendExtendPanelDiagnostics(List<string> diagnostics, List<DiagnosticRecord> diagnosticRecords, IReadOnlyList<SnappedPanel> snappedPanels)
        {
            List<DiagnosticRecord> records = SolverReportFormat.FormatExtendPanelDiagnosticRecords(snappedPanels);
            diagnostics.AddRange(records.ConvertAll(x => x.Text));
            diagnosticRecords?.AddRange(records);
        }

        private static void AddDiagnosticLine(List<string> diagnostics, List<DiagnosticRecord> diagnosticRecords, string text, DiagnosticSeverity severity, DiagnosticDetail? detail = null)
        {
            diagnostics.Add(text);

            if (diagnosticRecords == null)
            {
                return;
            }

            diagnosticRecords.Add(SAM.Core.OCCT.Query.CreateDiagnosticRecord(text, severity, detail));
        }

        /// <summary>
        /// Step 1 only - the clean bucket. Carries air panels through (they are not snapped or merged), derives the capture width from construction
        /// thickness, then returns clean single panels: external shape only (openings stripped, except the floor/roof openings that stay open), within-bucket
        /// near-parallel panels snapped onto one backer, and contained/overlapping coplanar panels merged. No
        /// fill/extend/native-resolve is run, so bucket values can be tuned and reviewed in isolation.
        /// </summary>
        /// <param name="panels">Panels to clean. Not modified; new panels are returned.</param>
        /// <param name="diagnostics">Coded diagnostics describing the clean pass.</param>
        /// <param name="weights">Optional per-panel backer weights (aligned with the non-air panel order); null uses the default.</param>
        /// <param name="maxExtends">Optional per-panel lateral extend reach (the Solver's <c>SolverParameter.MaxExtend</c>);
        /// null reads it off each panel, falling back to 0.4 m. Carried through and stamped for <c>SAMAnalytical.Visualize</c>.</param>
        /// <param name="minBucketSize">Lower bound on the capture half-width, in metres.</param>
        /// <param name="thicknessFactor">Fraction of construction thickness used as the capture half-width.</param>
        /// <returns>The clean panels, or null when no usable panels were supplied.</returns>
        public static List<Panel> Clean3D(
            this IEnumerable<Panel> panels,
            out List<string> diagnostics,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            double bucketBetweenLevels = 0.0,
            double doubleWallGap = 0.0)
        {
            return Clean3D(panels, out diagnostics, out _, weights, maxExtends, minBucketSize, thicknessFactor, alignColinearOffset, normalizeCapOffset, bucketBetweenLevels, doubleWallGap);
        }

        /// <summary>
        /// Phase 8 overload: as <see cref="Clean3D(IEnumerable{Panel}, out List{string}, IEnumerable{double}, IEnumerable{double}, double, double, double, double)"/>,
        /// additionally returning a <see cref="Solve3DReport"/> for Grasshopper inspection of Stage A
        /// (diagnostics, source map, level frames). No native resolve happens on this path, so
        /// <see cref="Solve3DReport.Signature"/>/<see cref="Solve3DReport.Cells"/>/<see cref="Solve3DReport.NakedWires"/>
        /// stay null/empty - honestly reported, not fabricated.
        /// </summary>
        /// <param name="report">The staged Stage A snapshot; never null, even when the clean pass produced no result.</param>
        public static List<Panel> Clean3D(
            this IEnumerable<Panel> panels,
            out List<string> diagnostics,
            out Solve3DReport report,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            double bucketBetweenLevels = 0.0,
            double doubleWallGap = 0.0)
        {
            return Clean3D(panels, out diagnostics, out report, CapOpenings.NoLimit, weights, maxExtends, minBucketSize, thicknessFactor, alignColinearOffset, normalizeCapOffset, bucketBetweenLevels, doubleWallGap);
        }

        /// <summary>As the overload without <paramref name="closeGapsUpTo"/>, with a limit on which floor/roof openings are closed.</summary>
        /// <param name="closeGapsUpTo">The widest floor/roof opening (m) without an Air panel to close, each with a Warning. The width is
        /// the diameter of the largest circle that fits inside the opening: the short side of a rectangle, the widest place of an
        /// irregular one. Where an Air panel covers part of an opening, each uncovered piece is measured on its own. 0 keeps every
        /// such opening, also with a Warning; positive infinity closes them all, as the overloads without this parameter do.
        /// Clean3D decides about openings drawn in a supplied floor or roof; one that forms between slab pieces is left to Extend3D.</param>
        public static List<Panel> Clean3D(
            this IEnumerable<Panel> panels,
            out List<string> diagnostics,
            out Solve3DReport report,
            double closeGapsUpTo,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            double bucketBetweenLevels = 0.0,
            double doubleWallGap = 0.0)
        {
            CheckCloseGapsUpTo(closeGapsUpTo);
            diagnostics = new List<string>();
            report = null;

            List<Panel> airPanels = AirPanels(ref panels);
            if (!PrepareInput(panels, minBucketSize, thicknessFactor, out List<Face3D> face3Ds, out List<double> bucketSizes, out List<Panel> sources))
            {
                diagnostics.Add("SAM_OCCT_CLEAN3D_INPUT_EMPTY: No valid non-air panel geometry was supplied.");
                report = new Solve3DReport(false, null, null, null, null, sources, null, null, null, null, null, false, 0);
                return null;
            }

            List<double> effectiveWeights = ResolveWeights(weights, sources, out List<ParameterProvenance> weightProvenance);
            List<double> effectiveMaxExtends = ResolveMaxExtends(maxExtends, sources, out List<ParameterProvenance> maxExtendProvenance);
            List<ParameterProvenance> bucketProvenance = BucketProvenances(sources, minBucketSize, thicknessFactor);

            Panel3DSnapSolver solver = new Panel3DSnapSolver(face3Ds, bucketSizes, effectiveWeights, effectiveMaxExtends) { StopAfterClean = true, OpeningFace3Ds = airPanels.ConvertAll(x => x.GetFace3D()), CloseGapsUpTo = closeGapsUpTo, OpeningUp = ResolveUp(sources), AlignColinearOffset = alignColinearOffset, NormalizeCapOffset = normalizeCapOffset, BucketBetweenLevels = bucketBetweenLevels, DoubleWallGap = doubleWallGap, ConsolidationRanges = ResolveConsolidationRanges(sources), ContactEvidences = ResolveContactEvidences(sources) };
            solver.Execute(null);

            List<string> cleanReportLines = SolverReportFormat.FormatCleanReport(
                solver.CleanRecords, solver.LevelGroups, solver.LevelFrames, sources,
                bucketSizes, bucketProvenance, effectiveWeights, weightProvenance, effectiveMaxExtends, maxExtendProvenance,
                bucketBetweenLevels);

            List<Face3D> clean = solver.CleanFace3Ds;
            if (clean == null || clean.Count == 0)
            {
                diagnostics.Add("SAM_OCCT_CLEAN3D_NO_RESULT: The clean bucket produced no panels.");
                report = BuildStageReport(solver, sources, cleanReportLines);
                return new List<Panel>();
            }

            List<Panel> result = BuildPanels(clean, sources, bucketSizes, effectiveWeights, effectiveMaxExtends, Tolerance.Distance, solver.SourceMap);

            diagnostics.Add(string.Format(
                "SAM_OCCT_CLEAN3D_RESULT: Cleaned {0} panel(s) into {1} clean panel(s).",
                face3Ds.Count,
                result.Count));

            AddAirPanels(result, airPanels, bucketBetweenLevels, ResolveUp(sources), diagnostics, "SAM_OCCT_CLEAN3D");

            diagnostics.AddRange(SolverReportFormat.FormatDiagnostics(solver.Diagnostics, "SAM_OCCT_CLEAN3D"));

            // CleanReport (P2 §4): SAM_OCCT_CLEAN3D_LEVELS/_LEVELGROUP + per-panel _PANEL observability lines.
            diagnostics.AddRange(cleanReportLines);

            AppendInputEffectDiagnostics(diagnostics, sources, inputAlreadyClean: false, "SAM_OCCT_CLEAN3D");

            report = BuildStageReport(solver, sources, cleanReportLines);

            return result;
        }

        /// <summary>
        /// Step 1 + Step 2 managed fill/extend, WITHOUT the native resolve (the split). Cleans the panels, grows
        /// floors/roofs out to the surrounding walls, and extends walls up to the cap above / down to the floor
        /// below (overshooting their caps). Returns those filled/extended panels so the pre-resolve geometry can
        /// be reviewed before <see cref="Modify.Solve3D(IEnumerable{Panel}, out List{Point3D}, out List{string}, IEnumerable{double}, IEnumerable{double}, double, double, double, double, OcctBuildOptions, bool)"/> runs the native MakerVolume split - no cells are formed and
        /// no walls are trimmed here. Output panels carry the bucket/weight/max-extend stamps for
        /// <c>SAMAnalytical.Visualize</c>, so the extend assumptions can be seen (and the per-panel
        /// <c>SolverParameter.MaxExtend</c> adjusted) before solving.
        /// </summary>
        /// <param name="panels">Panels to fill/extend. Not modified; new panels are returned.</param>
        /// <param name="diagnostics">Coded diagnostics describing the pass.</param>
        /// <param name="weights">Optional per-panel backer weights (aligned with the non-air panel order); null uses the default.</param>
        /// <param name="maxExtends">Optional per-panel lateral extend reach (the Solver's <c>SolverParameter.MaxExtend</c>);
        /// null reads <c>SolverParameter.MaxExtend</c> off each panel, falling back to 0.4 m.</param>
        /// <param name="minBucketSize">Lower bound on the capture half-width, in metres.</param>
        /// <param name="thicknessFactor">Fraction of construction thickness used as the capture half-width.</param>
        /// <param name="fillMargin">How far floors/roofs are grown outward past the walls (and walls past their caps), in metres.</param>
        /// <param name="doubleWallGap">EXPLICIT double-wall merge gap (metres), default 0 = off. When set, chains of
        /// overlapping (anti)parallel walls whose planes sit within this gap consolidate onto one plane after the
        /// bucket/align snap (<see cref="Panel3DSnapSolver.ConsolidateWallStacks"/>) - including pairs wider than
        /// the 0.3 m void guard that <paramref name="minBucketSize"/>/<paramref name="alignColinearOffset"/> can
        /// never merge. Gaps up to this width are treated as modeling artifacts, so a REAL corridor/shaft narrower
        /// than the value is closed too - raise deliberately.</param>
        /// <returns>The filled/extended panels, or null when no usable panels were supplied.</returns>
        public static List<Panel> Extend3D(
            this IEnumerable<Panel> panels,
            out List<string> diagnostics,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double fillMargin = 0.5,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            double bucketBetweenLevels = 0.0,
            bool inputAlreadyClean = false,
            bool directionalCapGrow = false,
            double doubleWallGap = 0.0)
        {
            return Extend3D(panels, out diagnostics, out _, weights, maxExtends, minBucketSize, thicknessFactor, fillMargin, alignColinearOffset, normalizeCapOffset, bucketBetweenLevels, inputAlreadyClean, directionalCapGrow, doubleWallGap);
        }

        /// <summary>
        /// Phase 8 overload: as <see cref="Extend3D(IEnumerable{Panel}, out List{string}, IEnumerable{double}, IEnumerable{double}, double, double, double, double, double)"/>,
        /// additionally returning a <see cref="Solve3DReport"/> for Grasshopper inspection of the pre-resolve
        /// conditioned state (diagnostics, source map, level frames). No native resolve happens on this path,
        /// so <see cref="Solve3DReport.Signature"/>/<see cref="Solve3DReport.Cells"/>/<see cref="Solve3DReport.NakedWires"/>
        /// stay null/empty - honestly reported, not fabricated.
        /// </summary>
        /// <param name="report">The staged pre-resolve snapshot; never null, even when the pass produced no result.</param>
        public static List<Panel> Extend3D(
            this IEnumerable<Panel> panels,
            out List<string> diagnostics,
            out Solve3DReport report,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double fillMargin = 0.5,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            double bucketBetweenLevels = 0.0,
            bool inputAlreadyClean = false,
            bool directionalCapGrow = false,
            double doubleWallGap = 0.0)
        {
            return Extend3D(panels, out diagnostics, out report, CapOpenings.NoLimit, weights, maxExtends, minBucketSize, thicknessFactor, fillMargin, alignColinearOffset, normalizeCapOffset, bucketBetweenLevels, inputAlreadyClean, directionalCapGrow, doubleWallGap);
        }

        /// <summary>As the overload without <paramref name="closeGapsUpTo"/>, with a limit on which floor/roof openings are closed.</summary>
        /// <param name="closeGapsUpTo">The widest floor/roof opening (m) without an Air panel to close, each with a Warning. The width is
        /// the diameter of the largest circle that fits inside the opening: the short side of a rectangle, the widest place of an
        /// irregular one. Where an Air panel covers part of an opening, each uncovered piece is measured on its own. 0 keeps every
        /// such opening, also with a Warning; positive infinity closes them all, as the overloads without this parameter do.
        /// The limit applies twice. The internal clean applies it to openings drawn in a supplied floor or roof; it is skipped with
        /// <paramref name="inputAlreadyClean"/>. The growth of the floors and roofs applies it to every opening that is left, such as
        /// a gap between slab pieces; it is skipped with a <paramref name="fillMargin"/> of 0 (up to the distance tolerance), and then
        /// those openings stay open, each with a Warning. So closing a gap between slab pieces needs a fill margin above 0.</param>
        public static List<Panel> Extend3D(
            this IEnumerable<Panel> panels,
            out List<string> diagnostics,
            out Solve3DReport report,
            double closeGapsUpTo,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double fillMargin = 0.5,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            double bucketBetweenLevels = 0.0,
            bool inputAlreadyClean = false,
            bool directionalCapGrow = false,
            double doubleWallGap = 0.0)
        {
            CheckCloseGapsUpTo(closeGapsUpTo);
            diagnostics = new List<string>();
            report = null;

            List<Panel> airPanels = AirPanels(ref panels);
            if (!PrepareInput(panels, minBucketSize, thicknessFactor, out List<Face3D> face3Ds, out List<double> bucketSizes, out List<Panel> sources))
            {
                diagnostics.Add("SAM_OCCT_EXTEND3D_INPUT_EMPTY: No valid non-air panel geometry was supplied.");
                report = new Solve3DReport(false, null, null, null, null, sources, null, null, null, null, null, false, 0);
                return null;
            }

            List<double> effectiveWeights = ResolveWeights(weights, sources, out List<ParameterProvenance> weightProvenance);
            List<double> effectiveMaxExtends = ResolveMaxExtends(maxExtends, sources, out List<ParameterProvenance> maxExtendProvenance);
            List<ParameterProvenance> bucketProvenance = BucketProvenances(sources, minBucketSize, thicknessFactor);

            // StopAfterExtend keeps the pass managed (native-free, like Clean3D): clean bucket -> extend walls
            // to the next wall (close the plan loop) -> extend walls to caps -> fill caps to walls, then stop
            // before the native MakerVolume split (Solve3D's job). inputAlreadyClean (P2 §2) makes it
            // condition-only: the supplied panels are treated as the exact clean result (no second clean), for
            // the exact Clean3D -> Extend3D handoff.
            Panel3DSnapSolver solver = new Panel3DSnapSolver(face3Ds, bucketSizes, effectiveWeights, effectiveMaxExtends)
            {
                StopAfterExtend = true,
                OpeningFace3Ds = airPanels.ConvertAll(x => x.GetFace3D()),
                CloseGapsUpTo = closeGapsUpTo,
                FillMargin = fillMargin,
                Up = ResolveUp(sources),
                AlignColinearOffset = alignColinearOffset,
                NormalizeCapOffset = normalizeCapOffset,
                BucketBetweenLevels = bucketBetweenLevels,
                InputAlreadyClean = inputAlreadyClean,
                DirectionalCapGrow = directionalCapGrow,
                DoubleWallGap = doubleWallGap,
                ConsolidationRanges = ResolveConsolidationRanges(sources),
                ContactEvidences = ResolveContactEvidences(sources)
            };
            solver.Execute(null);

            List<string> cleanReportLines = SolverReportFormat.FormatCleanReport(
                solver.CleanRecords, solver.LevelGroups, solver.LevelFrames, sources,
                bucketSizes, bucketProvenance, effectiveWeights, weightProvenance, effectiveMaxExtends, maxExtendProvenance,
                bucketBetweenLevels);

            List<Face3D> extended = solver.ResolvedFace3Ds;
            if (extended == null || extended.Count == 0)
            {
                diagnostics.Add("SAM_OCCT_EXTEND3D_NO_RESULT: The fill/extend pass produced no panels.");
                report = BuildStageReport(solver, sources, cleanReportLines);
                return new List<Panel>();
            }

            List<Panel> result = BuildPanels(extended, sources, bucketSizes, effectiveWeights, effectiveMaxExtends, Tolerance.Distance, solver.SourceMap);

            diagnostics.Add(string.Format(
                "SAM_OCCT_EXTEND3D_RESULT: Filled/extended {0} panel(s) into {1} panel(s) (pre-resolve; the split runs in Solve3D).",
                face3Ds.Count,
                result.Count));

            AddAirPanels(result, airPanels, bucketBetweenLevels, ResolveUp(sources), diagnostics, "SAM_OCCT_EXTEND3D");

            // Truthful input-effect notes: which changed inputs had no geometric effect this run and why (so a
            // re-run with a different value that produces identical geometry is explained, never silent).
            AppendInputEffectDiagnostics(diagnostics, sources, inputAlreadyClean, "SAM_OCCT_EXTEND3D");

            // Plan-closure check: how many wall ends are still open after the managed extend. Non-zero means
            // the wall loops do not close there, so floors/roofs cannot fill a closed polysurface - raise
            // MaxExtend or bucket size on the OpenPanels3D panels at those corners.
            int openWallEndCount = solver.OpenWallEndPoint3Ds?.Count ?? 0;
            diagnostics.Add(string.Format(
                "SAM_OCCT_EXTEND3D_OPEN_ENDS: {0} wall end(s) still open in plan after extend ({1} wall panel(s) to upgrade).",
                openWallEndCount,
                solver.OpenWallFace3Ds?.Count ?? 0));

            diagnostics.AddRange(SolverReportFormat.FormatDiagnostics(solver.Diagnostics, "SAM_OCCT_EXTEND3D"));

            // CleanReport (P2 §4): the level-group summary + per-panel clean observability (also empty on the
            // inputAlreadyClean path, where Stage A was skipped - only the CLEAN-SKIPPED diagnostic appears above).
            diagnostics.AddRange(cleanReportLines);

            // E3 observability: per-panel extend summary (which edge moved, from -> to, toward what) plus any
            // SAM_OCCT_EXTEND3D_HOLE_DROPPED a footprint trim recorded (E1/R6, previously not surfaced).
            diagnostics.AddRange(SolverReportFormat.FormatExtendRecords(solver.ExtendRecords, sources));
            diagnostics.AddRange(SolverReportFormat.FormatExtendPanelDiagnostics(solver.SnappedPanels));

            report = BuildStageReport(solver, sources, cleanReportLines);

            return result;
        }

        /// <summary>Assembles a <see cref="Solve3DReport"/> from a solver run through a pre-resolve stage
        /// (<c>StopAfterClean</c>/<c>StopAfterExtend</c>) - no native resolve happens, so
        /// <see cref="Panel3DSnapSolver.Signature"/>/<see cref="Panel3DSnapSolver.Cells"/>/<see cref="Panel3DSnapSolver.NakedWires"/>
        /// stay null/empty on the solver itself; this reports that state honestly rather than fabricating it.</summary>
        private static Solve3DReport BuildStageReport(Panel3DSnapSolver solver, List<Panel> sources, List<string> cleanReportLines = null)
        {
            return new Solve3DReport(
                solver.RawAdopted,
                solver.Signature,
                solver.RawAttemptSignature,
                solver.Diagnostics,
                solver.SourceMap,
                sources,
                solver.Cells,
                null,
                solver.NakedWires,
                solver.CleanFace3Ds,
                solver.LevelFrames,
                solver.NativeResolved,
                solver.ResolvedCellCount,
                extendRecords: solver.ExtendRecords,
                extendPanelDiagnostics: SolverReportFormat.FormatExtendPanelDiagnostics(solver.SnappedPanels),
                levelGroups: solver.LevelGroups,
                cleanRecords: solver.CleanRecords,
                cleanReportLines: cleanReportLines)
            {
                ExtendPanelDiagnosticRecords = SolverReportFormat.FormatExtendPanelDiagnosticRecords(solver.SnappedPanels),
            };
        }

        /// <summary>
        /// Plan-closure diagnostic. Runs the managed clean + extend (no native resolve), then reports which
        /// walls still do NOT close into a loop in plan: their feet leave an end that no other wall meets.
        /// Until those ends close, the floors/roofs cannot fill a closed polysurface and the native
        /// <c>Create.Shells</c> (MakerVolume) will not form cells. The returned panels are the walls to
        /// upgrade - raise their <c>SolverParameter.MaxExtend</c> or bucket size and re-run - and
        /// <paramref name="openEndPoint3Ds"/> marks the exact open corners (drop them in Rhino to see the gaps).
        /// </summary>
        /// <param name="panels">Panels to diagnose. Not modified; new panels are returned.</param>
        /// <param name="openEndPoint3Ds">Locations of wall-foot ends that no other wall meets in plan.</param>
        /// <param name="diagnostics">Coded diagnostics describing the diagnosis.</param>
        /// <param name="weights">Optional per-panel backer weights; null reads SolverParameter.Weight (default).</param>
        /// <param name="maxExtends">Optional per-panel lateral extend reach; null reads SolverParameter.MaxExtend (default 0.4 m).</param>
        /// <param name="minBucketSize">Lower bound on the capture half-width, in metres.</param>
        /// <param name="thicknessFactor">Fraction of construction thickness used as the capture half-width.</param>
        /// <param name="connectionTolerance">How close another wall must come (in plan) for an end to count as met.</param>
        /// <returns>The open wall panels (carrying their BucketSize/Weight/MaxExtend stamps), or null when no usable panels were supplied.</returns>
        public static List<Panel> OpenPanels3D(
            this IEnumerable<Panel> panels,
            out List<Point3D> openEndPoint3Ds,
            out List<string> diagnostics,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtends = null,
            double minBucketSize = 0.4,
            double thicknessFactor = 0.6,
            double connectionTolerance = 0.1,
            double alignColinearOffset = 0.3,
            double normalizeCapOffset = 0.3,
            double bucketBetweenLevels = 0.0,
            bool inputAlreadyClean = false,
            bool directionalCapGrow = false,
            double doubleWallGap = 0.0)
        {
            openEndPoint3Ds = new List<Point3D>();
            diagnostics = new List<string>();

            if (!PrepareInput(panels, minBucketSize, thicknessFactor, out List<Face3D> face3Ds, out List<double> bucketSizes, out List<Panel> sources))
            {
                diagnostics.Add("SAM_OCCT_OPENPANELS3D_INPUT_EMPTY: No valid non-air panel geometry was supplied.");
                return null;
            }

            List<double> effectiveWeights = ResolveWeights(weights, sources);
            List<double> effectiveMaxExtends = ResolveMaxExtends(maxExtends, sources);

            Panel3DSnapSolver solver = new Panel3DSnapSolver(face3Ds, bucketSizes, effectiveWeights, effectiveMaxExtends)
            {
                StopAfterExtend = true,
                ConnectionTolerance = connectionTolerance,
                Up = ResolveUp(sources),
                AlignColinearOffset = alignColinearOffset,
                NormalizeCapOffset = normalizeCapOffset,
                BucketBetweenLevels = bucketBetweenLevels,
                InputAlreadyClean = inputAlreadyClean,
                DirectionalCapGrow = directionalCapGrow,
                DoubleWallGap = doubleWallGap,
                ConsolidationRanges = ResolveConsolidationRanges(sources),
                ContactEvidences = ResolveContactEvidences(sources)
            };
            solver.Execute(null);

            openEndPoint3Ds = solver.OpenWallEndPoint3Ds ?? new List<Point3D>();

            List<Face3D> openWallFace3Ds = solver.OpenWallFace3Ds ?? new List<Face3D>();
            List<Panel> result = BuildPanels(openWallFace3Ds, sources, bucketSizes, effectiveWeights, effectiveMaxExtends, Tolerance.Distance);

            diagnostics.Add(string.Format(
                "SAM_OCCT_OPENPANELS3D_RESULT: {0} wall(s) still open in plan ({1} open end(s)); raise MaxExtend or bucket size on these and re-run.",
                result.Count,
                openEndPoint3Ds.Count));

            AppendInputEffectDiagnostics(diagnostics, sources, inputAlreadyClean, "SAM_OCCT_OPENPANELS3D");

            // E3 observability: the same per-panel extend summary + hole-drop lines Extend3D surfaces, so the
            // open-ends diagnostic run shows how far each wall was extended (and toward what) before measuring.
            // Extend3D reports the openings: this run has no Air panels or closing limit, and openings do not change the wall feet.
            diagnostics.AddRange(SolverReportFormat.FormatExtendRecords(solver.ExtendRecords, sources));
            diagnostics.AddRange(SolverReportFormat.FormatExtendPanelDiagnostics(solver.SnappedPanels).Where(x => !CapOpenings.IsOpeningLine(x)));

            return result;
        }

        /// <summary>
        /// The level "up" axis for the Step-2 extend, derived from the cap panels' plane normals: floors
        /// define the level/slab plane, so their shared normal is the level normal. For an ordinary upright
        /// model this is world Z and no rotation happens; for a whole-level-tilted model it is the tilt
        /// direction, so the extend runs in the level's own frame. Floors are voted first (and roofs only
        /// when there are no floors) so an ordinary building with a pitched roof over flat floors keeps
        /// <c>up = Z</c> - only a genuinely tilted slab moves it. Falls back to world Z when there are no caps.
        /// </summary>
        internal static Vector3D ResolveUp(List<Panel> sources)
        {
            Vector3D up = AverageNormal(sources, global::SAM.Analytical.PanelGroup.Floor);
            if (up == null)
            {
                up = AverageNormal(sources, global::SAM.Analytical.PanelGroup.Roof);
            }

            return up ?? new Vector3D(0, 0, 1);
        }

        /// <summary>
        /// Mean unit plane-normal of the panels in <paramref name="panelGroup"/>, collapsed to one
        /// hemisphere so opposing caps (a floor below, the roof above) reinforce rather than cancel.
        /// Null when the group is empty or its normals cancel out.
        /// </summary>
        private static Vector3D AverageNormal(List<Panel> sources, global::SAM.Analytical.PanelGroup panelGroup)
        {
            double x = 0, y = 0, z = 0;
            int count = 0;
            foreach (Panel panel in sources ?? new List<Panel>())
            {
                if (panel == null || global::SAM.Analytical.Query.PanelGroup(panel.PanelType) != panelGroup)
                {
                    continue;
                }

                Vector3D normal = panel.GetFace3D()?.GetPlane()?.Normal?.Unit;
                if (normal == null)
                {
                    continue;
                }

                if (normal.Z < 0)
                {
                    normal = normal.GetNegated();
                }

                x += normal.X;
                y += normal.Y;
                z += normal.Z;
                count++;
            }

            Vector3D result = new Vector3D(x, y, z);
            return count != 0 && result.Length > Tolerance.Distance ? result.Unit : null;
        }

        private static void CheckCloseGapsUpTo(double closeGapsUpTo)
        {
            if (double.IsNaN(closeGapsUpTo) || closeGapsUpTo < 0)
            {
                throw new System.ArgumentOutOfRangeException(nameof(closeGapsUpTo), closeGapsUpTo, "The width limit must be 0 or more.");
            }
        }

        /// <summary>The valid Air panels of the input, which is read once (it may be a lazy sequence).</summary>
        private static List<Panel> AirPanels(ref IEnumerable<Panel> panels)
        {
            List<Panel> list = panels?.ToList();
            panels = list;
            return list?.Where(x => x?.PanelType == PanelType.Air && x.GetFace3D()?.IsValid() == true).ToList() ?? new List<Panel>();
        }

        /// <summary>
        /// Adds the supplied Air panels to the output of a pre-resolve stage, so an open stair still separates the rooms either
        /// side of it. They keep their Guid, type and outline; one that lies over a floor or roof is moved onto it, never onto a wall.
        /// </summary>
        private static void AddAirPanels(List<Panel> result, List<Panel> airPanels, double bucketBetweenLevels, Vector3D up, List<string> diagnostics, string prefix)
        {
            if (airPanels.Count == 0)
            {
                return;
            }

            List<Face3D> face3Ds = result.ConvertAll(x => x.GetFace3D());
            int moved = 0;
            foreach (Panel airPanel in airPanels)
            {
                Face3D face3D = airPanel.GetFace3D();
                Face3D aligned = CapOpenings.Align(face3D, face3Ds, bucketBetweenLevels, up);
                if (!ReferenceEquals(face3D, aligned))
                {
                    moved++;
                }

                result.Add(ReferenceEquals(face3D, aligned) ? airPanel : global::SAM.Analytical.Create.Panel(airPanel.Guid, airPanel, aligned));
            }

            diagnostics.Add(string.Format("{0}_AIR: Carried {1} Air panel(s) through; {2} moved onto the floor or roof they lie over.", prefix, airPanels.Count, moved));
        }

        /// <summary>Drops air panels and collects valid Face3Ds + thickness-derived bucket sizes + source panels.</summary>
        private static bool PrepareInput(IEnumerable<Panel> panels, double minBucketSize, double thicknessFactor, out List<Face3D> face3Ds, out List<double> bucketSizes, out List<Panel> sources)
        {
            face3Ds = new List<Face3D>();
            bucketSizes = new List<double>();
            sources = new List<Panel>();

            // Air panels carry no real surface to snap to; drop them up front (Query.Air analogue).
            List<Panel> panels_Temp = panels?.Where(x => x != null && x.PanelType != PanelType.Air).ToList();
            if (panels_Temp == null || panels_Temp.Count == 0)
            {
                return false;
            }

            foreach (Panel panel in panels_Temp)
            {
                Face3D face3D = panel.GetFace3D();
                if (face3D == null || !face3D.IsValid())
                {
                    continue;
                }

                face3Ds.Add(face3D);
                bucketSizes.Add(BucketSize(panel, minBucketSize, thicknessFactor));
                sources.Add(panel);
            }

            return face3Ds.Count != 0;
        }

        /// <summary>
        /// Rebuilds Panels from solved/clean faces, carrying construction/type from the nearest source and
        /// stamping the backer <c>Weight</c>, capture-slab <c>BucketSize</c> and lateral <c>MaxExtend</c> that
        /// source used, so the output feeds <c>SAMAnalytical.Visualize</c> (which reads those
        /// <see cref="SolverParameter"/>s) - letting the extend assumptions be seen and adjusted.
        /// </summary>
        private static List<Panel> BuildPanels(List<Face3D> face3Ds, List<Panel> sources, List<double> bucketSizes, List<double> weights, List<double> maxExtends, double tolerance, SAM.Geometry.OCCT.Solver.SourceMap sourceMap = null)
        {
            List<Panel> result = new List<Panel>();
            for (int faceIndex = 0; faceIndex < face3Ds.Count; faceIndex++)
            {
                Face3D face3D = face3Ds[faceIndex];

                // Phase 3: the exact native-history source for this output face, when available;
                // otherwise the geometric NearestSourceIndex heuristic (the demoted fallback).
                int index = DominantSourceIndex(sourceMap, faceIndex, sources);
                if (index < 0)
                {
                    index = NearestSourceIndex(face3D, sources, tolerance);
                }

                if (index < 0)
                {
                    continue;
                }

                Panel source = sources[index];
                Panel panel = global::SAM.Analytical.Create.Panel(source.Construction, source.PanelType, face3D);
                if (panel == null)
                {
                    continue;
                }

                // Stamp the bucket size + backer weight + max-extend used for this panel so the capture slab
                // and extend reach can be drawn directly from the Clean3D/Extend3D/Solve3D output (the bands
                // SAMAnalytical.Visualize renders in the middle of the panel).
                if (bucketSizes != null && index < bucketSizes.Count)
                {
                    panel.SetValue(SolverParameter.BucketSize, bucketSizes[index]);
                }

                if (weights != null && index < weights.Count)
                {
                    panel.SetValue(SolverParameter.Weight, weights[index]);
                }

                if (maxExtends != null && index < maxExtends.Count)
                {
                    panel.SetValue(SolverParameter.MaxExtend, maxExtends[index]);
                }

                result.Add(panel);
            }

            return result;
        }

        /// <summary>
        /// Resolves the per-panel backer weights: the caller's list when supplied, otherwise the canonical
        /// length-based weights (longer/larger panels dominate as backers) derived via
        /// <see cref="SAM.Analytical.Solver.Modify.SetWeights{T}(List{T}, bool, double)"/>. The metric runs
        /// on throwaway clones so the caller's panels are not mutated.
        /// </summary>
        private static List<double> ResolveWeights(IEnumerable<double> weights, List<Panel> sources)
        {
            return ResolveWeights(weights, sources, out _);
        }

        /// <summary>
        /// As <see cref="ResolveWeights(IEnumerable{double}, List{Panel})"/>, additionally reporting the
        /// provenance of each resolved value (<see cref="ParameterProvenance"/>) for the CleanReport
        /// (docs/CONTROLLED_WORKFLOW_PLAN.md §3).
        /// <para>
        /// <b>Precedence fix (D6):</b> a valid per-panel <c>SolverParameter.Weight</c> stamp now always wins.
        /// The derivation runs <c>SetWeights</c> on throwaway clones with <c>@override: false</c> so a stamped
        /// weight is never recomputed/clobbered (the pre-P2 default <c>@override: true</c> overwrote every
        /// stamp), and the stamp is read straight off the SOURCE so it wins regardless of clone-copy semantics.
        /// A model with no stamps derives identically to before (every clone is unstamped, so
        /// <c>@override: false</c> sets all - byte-identical to the old <c>@override: true</c>).
        /// </para>
        /// </summary>
        internal static List<double> ResolveWeights(IEnumerable<double> weights, List<Panel> sources, out List<ParameterProvenance> provenance)
        {
            provenance = new List<ParameterProvenance>();
            List<double> supplied = weights?.ToList();
            if (supplied != null && supplied.Count != 0)
            {
                for (int i = 0; i < supplied.Count; i++)
                {
                    provenance.Add(ParameterProvenance.Stamped); // a caller-supplied override list is an explicit stamp
                }

                return supplied;
            }

            // Keep clones index-aligned 1:1 with sources so the weights line up with bucketSizes/sources.
            // @override:false so a stamped Weight on a clone is left untouched (the precedence fix); the length
            // remap is unchanged for the unstamped panels (they all get set, exactly as before).
            // SetWeights measures each panel along a horizontal section just above its lowest point. On a tilted model that section
            // cuts a wall across a corner, so the model is measured standing on its own levels (SAM-BIM/SAM_OCCT#93).
            List<Panel> clones = sources.Select(x => global::SAM.Analytical.Create.Panel(x)).ToList();
            Transform3D upright = LevelFrame.Upright(LevelFrame.ModelUp(sources.Select(x => x?.GetFace3D()), ResolveUp(sources)));
            if (upright != null)
            {
                clones.ForEach(x => x?.Transform(upright));
            }

            clones.SetWeights(false);

            List<double> result = new List<double>(sources.Count);
            for (int i = 0; i < sources.Count; i++)
            {
                Panel source = sources[i];

                // A valid stamp on the SOURCE wins (read directly, independent of whether the clone copied it).
                if (source != null && source.TryGetValue(SolverParameter.Weight, out double stamped) && !double.IsNaN(stamped))
                {
                    result.Add(stamped);
                    provenance.Add(ParameterProvenance.Stamped);
                    continue;
                }

                Panel clone = i < clones.Count ? clones[i] : null;
                if (clone != null && clone.TryGetValue(SolverParameter.Weight, out double weight) && !double.IsNaN(weight))
                {
                    result.Add(weight);
                    provenance.Add(ParameterProvenance.DerivedLength);
                }
                else
                {
                    result.Add(Panel3DSnapSolver.DEFAULT_Weight);
                    provenance.Add(ParameterProvenance.Default);
                }
            }

            return result;
        }

        /// <summary>
        /// Resolves the per-panel lateral extend reach (<c>SolverParameter.MaxExtend</c>): the caller's list
        /// when supplied, otherwise a valid stamp on the panel, otherwise the flat solver default
        /// <see cref="Panel3DSnapSolver.DEFAULT_MaxExtension"/> (0.4 m). Reads the panels read-only; nothing is
        /// mutated. Using the same <see cref="SolverParameter.MaxExtend"/> the 2D Solver uses lets the reach be
        /// tuned (and seen via <c>SAMAnalytical.Visualize</c>) exactly as in the Solver.
        /// </summary>
        private static List<double> ResolveMaxExtends(IEnumerable<double> maxExtends, List<Panel> sources)
        {
            return ResolveMaxExtends(maxExtends, sources, out _);
        }

        /// <summary>
        /// As <see cref="ResolveMaxExtends(IEnumerable{double}, List{Panel})"/>, additionally reporting the
        /// provenance of each resolved value for the CleanReport (§3). A valid per-panel
        /// <c>SolverParameter.MaxExtend</c> stamp wins (<see cref="ParameterProvenance.Stamped"/>), read straight
        /// off the SOURCE; otherwise the flat solver default 0.4 m (<see cref="ParameterProvenance.Default"/>).
        /// <para>
        /// <b>P3 decision (docs/CONTROLLED_WORKFLOW_PLAN.md §5.6, revised):</b> the plan's first wording asked the
        /// unstamped fallback to derive via <c>SetMaxExtends</c> (mirroring <see cref="ResolveWeights(IEnumerable{double}, List{Panel}, out List{ParameterProvenance})"/>).
        /// That derivation pre-caps the reach at 0.49x each panel's own in-plane length (the
        /// <c>EXTENSION_LIMIT_LENGTH_RATIO</c>, measured on a horizontal slice), which crushes short/segmented wall
        /// panels to ~0.1 m and REGRESSED managed-pipeline closure on the golden masters (whole-level-tilted
        /// 22 -&gt; 16 cells, new naked edges). Per the plan's own step-5 rule (regression -&gt; keep the default)
        /// and the "do not change defaults" directive, the unstamped fallback stays the flat 0.4 m default -
        /// byte-identical to pre-P3 - so MaxExtend is a per-panel tuning knob (<c>SolverParameter.MaxExtend</c> via
        /// SolverProperties), and the 0.49x length-ratio cap applies only at the lateral extension operation itself
        /// (its intended home, not the derivation). The <c>EXTEND3D_SKIP</c>/<c>_RISKY</c> records
        /// (<c>CappedByLengthRatio</c>/<c>MaxExtendLimited</c>/<c>LengthRatioLimited</c>) surface whether a stamped
        /// reach is the binding limit, so the tuning is never a guess.
        /// </para>
        /// </summary>
        internal static List<double> ResolveMaxExtends(IEnumerable<double> maxExtends, List<Panel> sources, out List<ParameterProvenance> provenance)
        {
            provenance = new List<ParameterProvenance>();
            List<double> supplied = maxExtends?.ToList();
            if (supplied != null && supplied.Count != 0)
            {
                for (int i = 0; i < supplied.Count; i++)
                {
                    provenance.Add(ParameterProvenance.Stamped);
                }

                return supplied;
            }

            List<double> result = new List<double>(sources.Count);
            foreach (Panel source in sources)
            {
                if (source != null && source.TryGetValue(SolverParameter.MaxExtend, out double maxExtend) && !double.IsNaN(maxExtend) && maxExtend > 0)
                {
                    result.Add(maxExtend);
                    provenance.Add(ParameterProvenance.Stamped);
                }
                else
                {
                    result.Add(Panel3DSnapSolver.DEFAULT_MaxExtension);
                    provenance.Add(ParameterProvenance.Default);
                }
            }

            return result;
        }

        /// <summary>
        /// Capture half-width for a panel. Prefers the <c>SolverParameter.BucketSize</c> already stamped on
        /// the panel (the same one <c>SAMAnalytical.Visualize</c> shows and the user tunes, mirroring weight
        /// and max-extend), so a hand-set bucket is honoured. Otherwise derives it from construction
        /// thickness: thickness * factor, floored at a minimum.
        /// </summary>
        internal static double BucketSize(Panel panel, double minBucketSize, double thicknessFactor)
        {
            if (TryGetStampedBucket(panel, out double bucketSize))
            {
                return bucketSize;
            }

            double thickness = panel?.Construction?.GetThickness() ?? double.NaN;
            if (double.IsNaN(thickness) || thickness <= 0)
            {
                return minBucketSize;
            }

            return System.Math.Max(minBucketSize, thickness * thicknessFactor);
        }

        /// <summary>The <see cref="ParameterProvenance"/> of each source panel's resolved BucketSize, mirroring
        /// <see cref="BucketSize"/>'s stamp -&gt; thickness-derived -&gt; min-floor precedence, for the CleanReport
        /// (§3). Index-aligned to <paramref name="sources"/>.</summary>
        internal static List<ParameterProvenance> BucketProvenances(List<Panel> sources, double minBucketSize, double thicknessFactor)
        {
            List<ParameterProvenance> result = new List<ParameterProvenance>();
            foreach (Panel panel in sources ?? new List<Panel>())
            {
                if (TryGetStampedBucket(panel, out _))
                {
                    result.Add(ParameterProvenance.Stamped);
                    continue;
                }

                double thickness = panel?.Construction?.GetThickness() ?? double.NaN;
                result.Add(!double.IsNaN(thickness) && thickness > 0 && thickness * thicknessFactor >= minBucketSize
                    ? ParameterProvenance.DerivedThickness
                    : ParameterProvenance.MinFloor);
            }

            return result;
        }

        /// <summary>
        /// Probe <see cref="SolverParameter.BucketSize"/> stamped on a panel. Duplicated across
        /// <see cref="BucketSize"/>/<see cref="BucketProvenances"/>/<see cref="AppendInputEffectDiagnostics"/> —
        /// extracted so callers that need the raw stamped value do not repeat the probe.
        /// </summary>
        /// <returns>True when a valid stamp was read.</returns>
        internal static bool TryGetStampedBucket(Panel panel, out double bucketSize)
        {
            if (panel != null && panel.TryGetValue(SolverParameter.BucketSize, out bucketSize) && !double.IsNaN(bucketSize) && bucketSize > 0)
            {
                return true;
            }
            bucketSize = 0;
            return false;
        }

        /// <summary>
        /// Per-panel consolidation ranges: the stamped <see cref="SolverParameter.BucketSize"/> doubles
        /// as that panel's consolidation range when set, else 0 (the global <c>doubleWallGap</c>
        /// applies for unstamped walls; caps only participate when stamped).
        /// Index-aligned to <paramref name="sources"/>.
        /// </summary>
        internal static List<double> ResolveConsolidationRanges(List<Panel> sources)
        {
            List<double> result = new List<double>();
            foreach (Panel panel in sources ?? new List<Panel>())
            {
                double range = 0;
                if (TryGetStampedBucket(panel, out double stamped) && stamped > 0)
                {
                    range = stamped;
                }
                result.Add(range);
            }
            return result;
        }

        /// <summary>
        /// What was proved about each source panel's element, for the contact-aware void guard of Stage A (design rev 5): the
        /// panel's <see cref="Panel.SourceEvidence"/> when <see cref="Query.ValidSourceEvidence(Panel, double)"/> still accepts it
        /// (frame and footprint as bound; an edited, moved, flipped or unbound panel has none), else null. This is the one place
        /// the record is read: the solver gets a plain geometry carrier plus the definite region intersection
        /// (<see cref="Query.DefiniteIntersection(IEnumerable{Geometry.Planar.Face2D}, IEnumerable{Geometry.Planar.Face2D}, double)"/>),
        /// the one region operation the guard may use. Index-aligned to <paramref name="sources"/>.
        /// </summary>
        internal static List<ContactEvidence> ResolveContactEvidences(List<Panel> sources)
        {
            List<ContactEvidence> result = new List<ContactEvidence>();
            foreach (Panel panel in sources ?? new List<Panel>())
            {
                SourceEvidence sourceEvidence = panel?.ValidSourceEvidence();
                result.Add(sourceEvidence == null
                    ? null
                    : new ContactEvidence(
                        sourceEvidence.Plane,
                        sourceEvidence.GuaranteedThickness,
                        sourceEvidence.Support,
                        sourceEvidence.Origin,
                        (x, y, tolerance) => Query.DefiniteIntersection(x, y, tolerance)));
            }

            return result;
        }

        /// <summary>
        /// Honest input-effect notes for the extend/open passes (docs/CONTROLLED_WORKFLOW_PLAN.md §5, the
        /// "generic solution - each input's effect must be visible" review item). A GH input a user changed but
        /// that had NO geometric effect on THIS run is reported rather than silently ignored, so re-running with
        /// a different value and seeing the same geometry is explained, never a mystery. Both cases are provable
        /// from the pipeline, not guessed:
        /// <list type="bullet">
        /// <item><c>inputAlreadyClean = true</c> skips Stage A entirely (<see cref="Geometry.OCCT.Solver.Panel3DSnapSolver.InputAlreadyClean"/>),
        /// so every clean-stage input - <c>minBucketSize_</c>, <c>thicknessFactor_</c>, <c>alignColinearOffset_</c>,
        /// <c>normalizeCapOffset_</c> - is geometry-inert, and <c>bucketBetweenLevels_</c> only clusters the
        /// level groups for reporting (no cap normalization moves). Only <c>fillMargin_</c> and
        /// <c>directionalCapGrow_</c> change the fill/extend geometry on that path.</item>
        /// <item>a panel carrying a <see cref="SolverParameter.BucketSize"/> stamp overrides
        /// <c>minBucketSize_</c>/<c>thicknessFactor_</c> for itself (the stamp wins in <see cref="BucketSize"/>),
        /// so those two inputs move only the UNSTAMPED panels.</item>
        /// </list>
        /// Emits nothing on the plain path (no stamps, <c>inputAlreadyClean=false</c>) where every input is live.
        /// </summary>
        private static void AppendInputEffectDiagnostics(List<string> diagnostics, List<Panel> sources, bool inputAlreadyClean, string prefix, List<DiagnosticRecord> diagnosticRecords = null)
        {
            if (diagnostics == null)
            {
                return;
            }

            if (inputAlreadyClean)
            {
                AddDiagnosticLine(diagnostics, diagnosticRecords, prefix + "_INPUT_INERT: inputAlreadyClean=true -> Stage A (clean bucket) skipped; minBucketSize_, thicknessFactor_, alignColinearOffset_, normalizeCapOffset_, doubleWallGap_ had NO geometric effect this run, and bucketBetweenLevels_ affected LevelGroups reporting only (caps were normalized upstream by Clean3D). Stamped BucketSize ranges (per-panel consolidation) are also inert on this path. Only fillMargin_ and directionalCapGrow_ change the fill/extend geometry on the inputAlreadyClean path.", DiagnosticSeverity.Info);
                return;
            }

            int total = sources?.Count ?? 0;
            int stampedBuckets = 0;
            foreach (Panel panel in sources ?? new List<Panel>())
            {
                if (TryGetStampedBucket(panel, out _))
                {
                    stampedBuckets++;
                }
            }

            if (stampedBuckets > 0)
            {
                AddDiagnosticLine(diagnostics, diagnosticRecords, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    prefix + "_INPUT_OVERRIDDEN: {0} of {1} panel(s) carry a SolverParameter.BucketSize stamp -> minBucketSize_/thicknessFactor_ are overridden for those panel(s) (the per-panel stamp wins; tune it via SAM_Solver SolverProperties). The stamp also acts as that panel's consolidation range in double-wall merges (one side suffices; walls AND floors/roofs). They still move the {2} unstamped panel(s).",
                    stampedBuckets, total, total - stampedBuckets), DiagnosticSeverity.Info);
            }
        }

        /// <summary>
        /// The dominant source panel for the output face at <paramref name="faceIndex"/> per
        /// <paramref name="sourceMap"/> (the exact native history, or the Stage A mapping of the clean pass):
        /// the recorded source that most explains a merged/split output (<see cref="SourceRank.Dominant"/>).
        /// Returns -1 when the map is null, has no source for this face, or the sources are fabricated only - the
        /// caller then falls back to the geometric <see cref="NearestSourceIndex"/> heuristic.
        /// </summary>
        private static int DominantSourceIndex(SAM.Geometry.OCCT.Solver.SourceMap sourceMap, int faceIndex, List<Panel> sources)
        {
            if (sourceMap == null || sources == null || sources.Count == 0)
            {
                return -1;
            }

            return SourceRank.Dominant(sourceMap.SourcesOf(new SAM.Geometry.OCCT.Solver.FaceKey(faceIndex)), sources);
        }

        /// <summary>
        /// Index of the source panel that best explains a resolved face: parallel supporting planes,
        /// then the source whose centroid sits inside the resolved face's bounding box. Used to carry
        /// construction/type (and the bucket/weight stamps) forward, since native boolean resolution
        /// loses the 1:1 source mapping. Returns -1 only when there are no sources.
        /// </summary>
        /// <summary>Visible to <see cref="PanelReconstruction"/> as the last-resort fallback when a
        /// face has no <see cref="SAM.Geometry.OCCT.Solver.SourceMap"/> attribution at all.</summary>
        internal static int NearestSourceIndex(Face3D face3D, List<Panel> sources, double tolerance)
        {
            if (sources == null || sources.Count == 0)
            {
                return -1;
            }

            Plane plane = face3D?.GetPlane();
            if (plane == null)
            {
                return 0;
            }

            BoundingBox3D boundingBox3D = face3D.GetBoundingBox();
            Dictionary<int, double> distances = new Dictionary<int, double>();
            for (int i = 0; i < sources.Count; i++)
            {
                Face3D sourceFace3D = sources[i]?.GetFace3D();
                Plane sourcePlane = sourceFace3D?.GetPlane();
                if (sourcePlane == null)
                {
                    continue;
                }

                if (System.Math.Abs(plane.Normal.Unit.DotProduct(sourcePlane.Normal.Unit)) < 0.99)
                {
                    continue;
                }

                Point3D centroid = sourceFace3D.GetBoundingBox()?.GetCentroid();
                if (centroid == null)
                {
                    continue;
                }

                double distance = plane.Distance(centroid);
                if (boundingBox3D != null && Within(boundingBox3D, centroid, tolerance))
                {
                    distance -= 1.0; // prefer a source whose centroid actually lands on the resolved face
                }

                distances[i] = distance;
            }

            if (distances.Count == 0)
            {
                return 0;
            }

            // Sources that explain the face equally well are ranked by what they are, not by their input order.
            double nearest = distances.Values.Min();
            return SourceRank.Dominant(distances.Keys.Where(x => distances[x] <= nearest + Tolerance.Distance), sources);
        }

        private static bool Within(BoundingBox3D boundingBox3D, Point3D point3D, double tolerance)
        {
            Point3D min = boundingBox3D.Min;
            Point3D max = boundingBox3D.Max;
            return point3D.X >= min.X - tolerance && point3D.X <= max.X + tolerance
                && point3D.Y >= min.Y - tolerance && point3D.Y <= max.Y + tolerance
                && point3D.Z >= min.Z - tolerance && point3D.Z <= max.Z + tolerance;
        }
    }
}
