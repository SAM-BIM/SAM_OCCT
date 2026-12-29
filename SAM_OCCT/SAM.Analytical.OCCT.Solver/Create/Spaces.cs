// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.OCCT;
using SAM.Geometry.OCCT.Solver;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

// SAM.Analytical.OCCT and SAM.Analytical.OCCT.Solver both declare a static Create class.
using AnalyticalOcctCreate = SAM.Analytical.OCCT.Create;

namespace SAM.Analytical.OCCT.Solver
{
    public static partial class Create
    {
        /// <summary>
        /// Phase 7c analytical spaces handoff (docs/P6_ARCHITECTURE_REVIEW.md §P sub-step 7c): solves
        /// <paramref name="panels"/> (<see cref="Modify.Solve3D"/>), classifies the resolved cells
        /// (<see cref="CellClassifier"/>), and builds one <c>Space</c> per <see cref="CellRole.Interior"/>
        /// cell - location = cell centre - by REUSING the existing
        /// <see cref="global::SAM.Analytical.OCCT.Create.AdjacencyCluster(IEnumerable{Space}, IEnumerable{Panel}, out OcctCellComplexResult, Log, OcctBuildOptions, double, double, double, double)"/>
        /// path (the Tower prior art) for adjacency/panel construction, never reimplementing it.
        /// </summary>
        /// <remarks>
        /// <b>Closure gate:</b> when the solve leaves free boundary edges, spaces are NOT created - a degraded
        /// result returns null and a <see cref="DiagnosticCode.SpacesRefused"/> diagnostic rather than building
        /// spaces on an incomplete cell complex. The native naked-edge count sews the faces in list order, so
        /// rounding noise alone can raise it on a closed building; it refuses only when the order-independent
        /// <see cref="ClosureSignature3D.ConformingFreeEdgeCount"/> of the same faces does not show them closed
        /// (see <see cref="ShouldRefuseSpaces(int, int)"/>). Faces that share no edge with another face and lie outside every
        /// closed cell are left out of that count, as they are of the native one (<see cref="RoomClosure"/>). The ignored native
        /// count is recorded as a <see cref="DiagnosticCode.NakedEdge"/> Info, and the faces left out as a
        /// <see cref="DiagnosticCode.DroppedFace"/> Warning. The gate checks closure, not completeness: a room
        /// the solve itself lost or merged is reported as a <see cref="DiagnosticCode.DrawnVolumeMissing"/> or
        /// <see cref="DiagnosticCode.DrawnVolumesMerged"/> Warning, a place that looks like a room with a side missing in the input as a
        /// <see cref="DiagnosticCode.DrawnRoomOpen"/> Warning, and the remaining spaces are still created.
        /// <para>
        /// <b>Cell exclusion:</b> a cell classifying <see cref="CellRole.Sliver"/>, <see cref="CellRole.Exterior"/>,
        /// or <see cref="CellRole.Unknown"/> does not become a <c>Space</c> - it is removed from the full
        /// adjacency cluster the reused entry point builds (which creates one Space per decoded cell,
        /// matched back to its cell by centre location), and a <see cref="DiagnosticCode.CellExcludedFromSpaces"/>
        /// diagnostic records it (in addition to the classifier's own <see cref="DiagnosticCode.SliverCell"/>).
        /// </para>
        /// <para>
        /// <b>Air policy:</b> input air panels are excluded from the solve (<see cref="Modify.Solve3D"/>'s
        /// existing behaviour) and never seen by the cell build; this method re-adds them, and any
        /// solver-fabricated gap-fill air panel (<c>PanelProvenanceParameter.Provenance == "GapFill"</c>),
        /// into the returned cluster unchanged, so no air panel is silently dropped from the analytical
        /// output. Air panels never contribute a Space.
        /// </para>
        /// </remarks>
        /// <param name="panels">The panels to solve and turn into spaces. Not modified; a new
        /// <c>AdjacencyCluster</c> is returned.</param>
        /// <param name="diagnostics">Machine-readable events from the solve, classification, and space
        /// construction - the closure-gate refusal and every excluded cell are recorded here, never silent.</param>
        /// <param name="forceManagedPipeline">As <see cref="Modify.Solve3D"/>: skip the raw-first attempt
        /// and always run the managed clean/extend/resolve pipeline. Default false.</param>
        /// <param name="minCellVolume">Minimum cell volume (m3) below which a cell classifies
        /// <see cref="CellRole.Sliver"/> - the same semantics as <see cref="Panel3DSnapSolver.MinCellVolume"/>.</param>
        /// <param name="minArea">Minimum panel area, forwarded to the reused <c>AdjacencyCluster</c> build.</param>
        /// <param name="maxAngle">Coplanar-merge angle tolerance, forwarded to the reused <c>AdjacencyCluster</c> build.</param>
        /// <param name="options">OCCT build options (distance/fuzzy/glue tolerances).</param>
        /// <returns>An <c>AdjacencyCluster</c> with one Space per interior cell, its panels (including
        /// re-joined air panels), and their adjacency relations; or null when no usable panels were
        /// supplied, the solve/build failed, or the closure gate refused (see <paramref name="diagnostics"/>).</returns>
        /// <summary>
        /// The closure-gate decision when only the native count is known: any naked edge refuses. Same as
        /// <see cref="ShouldRefuseSpaces(int, int)"/> with an unknown conforming count.
        /// </summary>
        public static bool ShouldRefuseSpaces(int nakedEdgeCount)
        {
            return ShouldRefuseSpaces(nakedEdgeCount, -1);
        }

        /// <summary>
        /// The Phase 7c closure-gate decision, pure and native-free so it is unit-testable without a kernel:
        /// spaces are refused when the native validator reports naked edges and the order-independent count of the
        /// same faces does not show them closed.
        /// </summary>
        /// <param name="nakedEdgeCount">The native naked-edge count. It depends on face order and rounding, so above
        /// 0 it is evidence of an open model, not proof. 0 always proceeds.</param>
        /// <param name="conformingFreeEdgeCount"><see cref="ClosureSignature3D.ConformingFreeEdgeCount"/> of the same
        /// faces. 0 shows every edge is shared; -1 (not measured) shows nothing, so the native count refuses. It never
        /// refuses on its own, because it also counts loose retained faces that bound no room. <c>Spaces</c> passes the count
        /// without the detached faces outside every room.</param>
        public static bool ShouldRefuseSpaces(int nakedEdgeCount, int conformingFreeEdgeCount)
        {
            return nakedEdgeCount > 0 && conformingFreeEdgeCount != 0;
        }

        public static AdjacencyCluster Spaces(
            IEnumerable<Panel> panels,
            out SolverDiagnostics diagnostics,
            bool forceManagedPipeline = false,
            double minCellVolume = 0.05,
            double minArea = Tolerance.MacroDistance,
            double maxAngle = 0.0872664626,
            OcctBuildOptions options = null)
        {
            diagnostics = new SolverDiagnostics();

            List<Panel> panelList = panels?.Where(x => x != null).ToList();
            if (panelList == null || panelList.Count == 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.SpacesRefused, OcctDiagnosticSeverity.Error, "No panels were supplied; cannot create spaces.");
                return null;
            }

            // Air policy: input air panels bypass solving unchanged (Modify.Solve3D already excludes them
            // from the solve and does not re-add them to its own output) - rejoin them here.
            List<Panel> inputAirPanels = panelList.Where(x => x.PanelType == PanelType.Air).ToList();

            List<Panel> solved = panelList.Solve3D(out List<Point3D> nakedPoint3Ds, out List<string> solveDiagnostics, out _, out Solve3DReport report, forceManagedPipeline: forceManagedPipeline, options: options);

            // The lines are added as Info whatever the solver said. The messages about drawn volumes keep their own code, severity and
            // points instead: the spaces below are closed and would otherwise look complete.
            HashSet<string> drawnVolumeLines = new HashSet<string>((report?.DiagnosticRecords ?? new List<DiagnosticRecord>())
                .Where(x => System.Enum.TryParse(x.Diagnostic?.Code, out DiagnosticCode code) && DrawnVolumeCheck.IsCode(code)).Select(x => x.Text));
            foreach (string message in (solveDiagnostics ?? new List<string>()).Where(x => !drawnVolumeLines.Contains(x)))
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info, message);
            }

            foreach (SolverDiagnostic drawnVolume in report?.Diagnostics?.All.Where(x => DrawnVolumeCheck.IsCode(x.Code)) ?? Enumerable.Empty<SolverDiagnostic>())
            {
                diagnostics.Add(drawnVolume);
            }

            if (solved == null || solved.Count == 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.SpacesRefused, OcctDiagnosticSeverity.Error, "Solve3D produced no panels; cannot create spaces.");
                return null;
            }

            OcctBuildOptions occtOptions = options ?? new OcctBuildOptions
            {
                AvoidInternalShapes = false,
                SewBeforeBuild = true,
                SewingTolerance = 0.01
            };

            // Closure gate (Phase 7c): a degraded solve (free edges remain) never gets spaces, even
            // though Solve3D itself always returns a best-effort panel set. Both counts describe the same
            // published faces; a missing signature is an unknown conforming count and still refuses.
            int nakedCount = nakedPoint3Ds?.Count ?? 0;
            int conformingCount = report?.Signature?.ConformingFreeEdgeCount ?? -1;
            List<Face3D> detachedFaces = new List<Face3D>();
            if (conformingCount > 0 && ShouldRefuseSpaces(nakedCount, conformingCount))
            {
                conformingCount = RoomClosure.FreeEdgeCount(solved.Select(x => x?.GetFace3D()), report.Cells?.Select(x => x?.Shell), occtOptions, out detachedFaces);
            }

            if (ShouldRefuseSpaces(nakedCount, conformingCount))
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.SpacesRefused, OcctDiagnosticSeverity.Warning,
                    string.Format("Refused to create spaces: {0} naked edge(s) remain in the resolved geometry.", nakedCount),
                    point3Ds: nakedPoint3Ds);
                return null;
            }

            if (nakedCount > 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.NakedEdge, OcctDiagnosticSeverity.Info,
                    detachedFaces.Count == 0
                        ? string.Format("The native validator reported {0} naked edge(s), but the order-independent check found no free edge on the same faces; the geometry is treated as closed.", nakedCount)
                        : string.Format("The native validator reported {0} naked edge(s), but the order-independent check found free edges only on {1} face(s) that touch no other face and lie outside every room; the rooms are treated as closed.", nakedCount, detachedFaces.Count),
                    point3Ds: nakedPoint3Ds);

                if (detachedFaces.Count > 0)
                {
                    diagnostics.Add(SolverStage.Heal, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Warning,
                        string.Format("{0} face(s) touch no other face and lie outside every room; the spaces are created without them. If one of them belongs to a room, that room is open and has no space.", detachedFaces.Count),
                        point3Ds: detachedFaces.ConvertAll(x => x.InternalPoint3D()));
                }
            }

            // P2 (docs/CELLCOMPLEX_FIRST_HANDOVER.md): consume the complex the solver ALREADY validated
            // (report.ResolvedCellComplex) instead of rebuilding it with a second CellComplexByPanels decode
            // (the diagnosed seam). The only native build this method now pays for is the classifier's
            // envelope point-in-solid decode below.
            ResolvedCellComplex resolvedCellComplex = report?.ResolvedCellComplex;
            if (resolvedCellComplex == null || resolvedCellComplex.Cells == null || resolvedCellComplex.Cells.Count == 0)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.SpacesRefused, OcctDiagnosticSeverity.Error, "The solve produced no adopted cell complex; cannot create spaces (native unavailable?).");
                return null;
            }

            List<Panel> nonAirSolved = solved.Where(x => x != null && x.PanelType != PanelType.Air).ToList();
            List<Panel> solvedAirPanels = solved.Where(x => x != null && x.PanelType == PanelType.Air).ToList();

            // Classify the adopted cells (from the DTO - no rebuild), each with its own shell from the same decode. The
            // classifier decodes the envelope of the resolved faces only for a cell whose own shell does not decide.
            List<Face3D> nonAirFace3Ds = nonAirSolved.Select(x => x.GetFace3D()).Where(x => x != null && x.IsValid()).ToList();
            List<SolverCell> cells = resolvedCellComplex.Cells.Select((x, i) => new SolverCell(x.Index, x.Volume, x.Centre, report.Cells?.Count == resolvedCellComplex.Cells.Count ? report.Cells[i]?.Shell : null)).ToList();
            IReadOnlyList<CellRole> roles = CellClassifier.ClassifyCells(cells, nonAirFace3Ds, minCellVolume, occtOptions, diagnostics);

            // Exclude every non-Interior cell BY CELL INDEX (relation filtering), never a centre-distance match.
            List<int> excludeCellIndices = new List<int>();
            for (int i = 0; i < roles.Count; i++)
            {
                if (roles[i] == CellRole.Interior)
                {
                    continue;
                }

                excludeCellIndices.Add(i);
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.CellExcludedFromSpaces, OcctDiagnosticSeverity.Info,
                    string.Format("Cell {0} classified {1}; excluded from spaces.", i, roles[i]));
            }

            AdjacencyCluster cluster = AnalyticalOcctCreate.AdjacencyCluster(nonAirSolved, resolvedCellComplex, out List<string> clusterDiagnostics, minArea: minArea, maxAngle: maxAngle, tolerance: occtOptions.Tolerance, fuzzyTolerance: occtOptions.FuzzyTolerance, excludeCellIndices: excludeCellIndices);
            foreach (string message in clusterDiagnostics ?? new List<string>())
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info, message);
            }

            if (cluster == null)
            {
                diagnostics.Add(SolverStage.Heal, DiagnosticCode.SpacesRefused, OcctDiagnosticSeverity.Error, "Building the adjacency cluster from the adopted complex produced no usable spaces; cannot create spaces.");
                return null;
            }

            // Air policy: rejoin the caller's original air panels and every solver-fabricated GapFill air
            // panel - both bypass solving/space creation but belong in the analytical output.
            //
            // Known limitation: these panels are only added as objects, never related to a Space. That
            // pairing has never been built here - the cells the solve resolves are matched to spaces by
            // centre location, and air panels take no part in the cell build at all, so there is nothing
            // to relate them to at this point. Consequently Query.FloorArea cannot see them: it collects a
            // space's boundaries through Query.NormalDictionary, which walks the cluster's space-to-panel
            // relations, so an unrelated air panel contributes nothing to SpaceParameter.Area even though
            // Air is an accepted floor type. Moving the UpdateFloorAreas recalculation after this loop
            // would therefore be a no-op, not a fix.
            //
            // Closing the gap needs new geometry rather than a floor-area change: each air panel would
            // have to be matched to the cell whose boundary its face lies on (for example by testing its
            // face centroid against the resolved cell shells) before a relation could be added. That is
            // solver work and is deliberately out of scope here.
            foreach (Panel airPanel in inputAirPanels.Concat(solvedAirPanels))
            {
                cluster.AddObject(airPanel);
            }

            return cluster;
        }
    }
}
