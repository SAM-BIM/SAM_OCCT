// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;

// SAM.Core.OCCT and SAM.Geometry.OCCT both declare a static Query/Create class.
using GeometryQuery = SAM.Geometry.OCCT.Query;
using GeometryCreate = SAM.Geometry.OCCT.Create;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Classifies resolved cells (Phase 7b, docs/P6_ARCHITECTURE_REVIEW.md §P sub-step 7b) into
    /// <see cref="CellRole.Interior"/>/<see cref="CellRole.Exterior"/>/<see cref="CellRole.Sliver"/>/
    /// <see cref="CellRole.Unknown"/> using only managed geometric matching plus the existing native
    /// <c>Query.IsPointInside</c> verifier - no new native ABI, no solver geometry change.
    /// </summary>
    public static class CellClassifier
    {
        /// <summary>
        /// The pure classification decision, unit-testable without any native kernel: a cell whose volume
        /// falls below <paramref name="minCellVolume"/> is always <see cref="CellRole.Sliver"/> regardless of
        /// where its centre sits (a sliver is diagnosed and excluded, never spaced); otherwise the role is
        /// decided by <paramref name="insideEnvelope"/> - true -&gt; Interior, false -&gt; Exterior, null
        /// (unevaluated, e.g. native unavailable or no centre) -&gt; Unknown. Never defaults to Interior.
        /// </summary>
        public static CellRole Classify(double volume, double minCellVolume, bool? insideEnvelope)
        {
            if (volume < minCellVolume)
            {
                return CellRole.Sliver;
            }

            if (insideEnvelope == null)
            {
                return CellRole.Unknown;
            }

            return insideEnvelope.Value ? CellRole.Interior : CellRole.Exterior;
        }

        /// <summary>
        /// Classifies every entry in <paramref name="cells"/>. A resolved cell that is closed by its own faces and holds its own
        /// centre and no other cell's (<see cref="EnclosesOwnCentre"/>) is Interior: it is the room itself, so no second build is
        /// asked about it. That build sews the faces of the whole model again, and depending on their order and position it
        /// can lose or fuse rooms that the resolve closed.
        /// <para>
        /// Every other cell (no shell, an open one, or one that overlaps another) is tested against the model's own outer envelope: builds
        /// ONE extra <c>Create.Shells</c> decode of <paramref name="resolvedFace3Ds"/> - the same face set the
        /// cells were resolved from - with <c>AvoidInternalShapes = true</c> (collapsing internal partitions
        /// so only the true outside boundary remains) and <c>RetainTopology = true</c>, then tests each cell's
        /// <see cref="SolverCell.Center"/> against that single outer solid via the existing
        /// <c>Query.IsPointInside</c>. This is the "outer envelope" the plan's Phase 7 describes, expressed as
        /// a solid rather than a per-face adjacency count: for a normally-partitioned model every sub-cell's
        /// centre stays inside the same outer envelope it was subdivided from (all Interior); a cell whose
        /// centre falls outside it is a bounded complement/background region the resolve happened to produce
        /// alongside the real rooms, not a room itself. The two ways of sewing the faces for that decode each lose or
        /// fuse rooms for some face orders, and not the same ones, so a centre outside the first envelope is tested
        /// against the other before the cell is called Exterior. Reuses native metadata the kernel already exposes
        /// (cell centre, point-in-solid) - no new native entry point. Never silently defaults an
        /// unevaluated cell to Interior (native/topology unavailable, or no centre, -&gt; Unknown). Emits a
        /// <see cref="DiagnosticCode.SliverCell"/> Warning per sliver cell (never silent) when
        /// <paramref name="diagnostics"/> is supplied.
        /// </para>
        /// </summary>
        public static IReadOnlyList<CellRole> ClassifyCells(
            IReadOnlyList<SolverCell> cells,
            List<Face3D> resolvedFace3Ds,
            double minCellVolume,
            OcctBuildOptions options,
            SolverDiagnostics diagnostics = null)
        {
            List<CellRole> roles = new List<CellRole>();
            if (cells == null || cells.Count == 0)
            {
                return roles;
            }

            // SewBeforeBuild = true is required, not just consistent with the rest of the solver's builds:
            // RetainTopology is only honoured by the native sew-then-MakerVolume path
            // (OcctCellComplexBuilder.TrySewThenMakeVolume) - the plain direct MakerVolume build discards its
            // topology handle before returning, so a build without it would always report Unknown here.
            OcctBuildOptions envelopeOptions = new OcctBuildOptions(options ?? new OcctBuildOptions())
            {
                AvoidInternalShapes = true,
                // Keep faces the manifold sew leaves outside its shells. In
                // particular, opposed room-side copies can make legacy sewing
                // omit one room's boundary before MakerVolume sees the envelope.
                PreserveFacesInRawSew = true,
                RetainTopology = true,
                SewBeforeBuild = true
            };

            // Each envelope is built only when a cell needs it: the first when the cell's own shell does not decide, the
            // second when the cell lies outside the first.
            OcctBuildOptions secondEnvelopeOptions = new OcctBuildOptions(envelopeOptions) { PreserveFacesInRawSew = false };

            OcctCellComplexResult envelopeResult = null;
            OcctCellComplexResult secondEnvelopeResult = null;
            bool envelopeBuilt = false;
            bool secondEnvelopeBuilt = false;
            try
            {
                OcctTopology envelopeTopology = null;
                OcctTopology secondEnvelopeTopology = null;

                for (int i = 0; i < cells.Count; i++)
                {
                    SolverCell cell = cells[i];
                    double volume = cell?.Volume ?? 0;

                    // Skip every test for a cell already known to be a sliver by volume alone - Classify would discard
                    // the flag anyway.
                    bool? insideEnvelope = null;
                    if (volume >= minCellVolume && EnclosesOwnCentre(cells, i, envelopeOptions))
                    {
                        insideEnvelope = true;
                    }
                    else if (volume >= minCellVolume && cell?.Center != null)
                    {
                        if (!envelopeBuilt)
                        {
                            envelopeTopology = Envelope(resolvedFace3Ds, envelopeOptions, out envelopeResult);
                            envelopeBuilt = true;
                        }

                        insideEnvelope = envelopeTopology == null ? null : GeometryQuery.IsPointInside(envelopeTopology, cell.Center);
                        if (insideEnvelope == false)
                        {
                            if (!secondEnvelopeBuilt)
                            {
                                secondEnvelopeTopology = Envelope(resolvedFace3Ds, secondEnvelopeOptions, out secondEnvelopeResult);
                                secondEnvelopeBuilt = true;
                            }

                            insideEnvelope = secondEnvelopeTopology != null && GeometryQuery.IsPointInside(secondEnvelopeTopology, cell.Center) == true;
                        }
                    }

                    CellRole role = Classify(volume, minCellVolume, insideEnvelope);
                    roles.Add(role);

                    if (role == CellRole.Sliver)
                    {
                        diagnostics?.Add(SolverStage.Resolve, DiagnosticCode.SliverCell, OcctDiagnosticSeverity.Warning,
                            string.Format("Cell {0}: volume {1:0.#####} m3 is below the minimum ({2} m3); classified sliver, not spaced.",
                                cell?.Index ?? -1, volume, minCellVolume));
                    }
                }
            }
            finally
            {
                envelopeResult?.Dispose();
                secondEnvelopeResult?.Dispose();
            }

            return roles;
        }

        /// <summary>
        /// True when the shell of the cell at <paramref name="index"/> is closed, holds the cell's centre and overlaps no other
        /// cell as far as the centres show: it holds none of theirs, and none of them holds this one. The outside of the model,
        /// returned as a cell, holds the centres of the rooms, so neither it nor they pass.
        /// </summary>
        internal static bool EnclosesOwnCentre(IReadOnlyList<SolverCell> cells, int index, OcctBuildOptions options)
        {
            SolverCell cell = cells[index];
            if (cell?.Center == null || !IsClosed(cell.Shell, options) || !Holds(cell.Shell, cell.Center, options))
            {
                return false;
            }

            for (int i = 0; i < cells.Count; i++)
            {
                if (i != index && (Holds(cells[i]?.Shell, cell.Center, options) || Holds(cell.Shell, cells[i]?.Center, options)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>True when the faces of the shell have no free edge at the sewing tolerance. The corners of two faces that the
        /// kernel joined can differ by more than its build tolerance once they are decoded to plain points.</summary>
        internal static bool IsClosed(Shell shell, OcctBuildOptions options)
        {
            return shell != null && GeometryQuery.ConformingFreeEdges(shell.Face3Ds, options, out _, out int freeEdgeCount, out _) && freeEdgeCount == 0;
        }

        private static bool Holds(Shell shell, Point3D point3D, OcctBuildOptions options)
        {
            return shell != null && point3D != null && shell.Inside(point3D, options.FuzzyTolerance, options.Tolerance);
        }

        /// <summary>The topology of one envelope decode, or null when there is nothing to build or no native library. The caller
        /// disposes <paramref name="result"/>.</summary>
        private static OcctTopology Envelope(List<Face3D> face3Ds, OcctBuildOptions options, out OcctCellComplexResult result)
        {
            result = null;
            if (face3Ds == null || face3Ds.Count == 0)
            {
                return null;
            }

            GeometryCreate.Shells(face3Ds, out result, options);
            return result != null && result.NativeAvailable ? result.Topology : null;
        }
    }
}
