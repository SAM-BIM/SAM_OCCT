// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using GeometryQuery = SAM.Geometry.OCCT.Query;
using GeometryCreate = SAM.Geometry.OCCT.Create;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// Stage B (native half) - RESOLVE: hand the conditioned face set to the OCCT kernel. Coplanar
    /// pre-merge → MakerVolume cell build → coplanar post-merge → adaptive residual sew → validate →
    /// gap-fill candidate loops (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md §D/§F). Extracted
    /// verbatim from the pre-Phase-2 <c>Panel3DSnapSolver.Resolve</c> as a façade seam; the sew and
    /// gap-fill sub-passes stay here in Phase 2 (they are intertwined with the native resolve and its
    /// validation) and move to <see cref="HealStage"/> when Phase 5 reworks them with per-loop
    /// acceptance.
    /// </summary>
    public static class ResolveStage
    {
        /// <summary>Outputs of <see cref="Resolve"/> - what the pre-Phase-2 method wrote to instance fields.</summary>
        public class Result
        {
            public List<Face3D> ResolvedFace3Ds { get; set; } = new List<Face3D>();

            public bool NativeResolved { get; set; }

            public int ResolvedCellCount { get; set; }

            public List<Face3D> BucketMergedFace3Ds { get; set; } = new List<Face3D>();

            public List<Point3D> NakedEdgePoint3Ds { get; set; } = new List<Point3D>();

            public List<Face3D> HoleFillFace3Ds { get; set; } = new List<Face3D>();

            /// <summary>
            /// Native-history source map (Phase 3): the input face index -> the output flat ordinal
            /// (index into <see cref="ResolvedFace3Ds"/>) composed across the adopted resolve hops via
            /// <c>BRepTools_History</c>. Null when native history was unavailable for any load-bearing
            /// hop (pre-v4 native, the sew-before-build path, or an adopted sew hop - the §7.1 scope
            /// cut), in which case callers keep the geometric <c>NearestSourceIndex</c> heuristic.
            /// </summary>
            public SourceMap SourceMap { get; set; }

            internal Dictionary<int, (Shell Owner, Shell Neighbour)> PartitionOwners { get; set; }

            internal List<SolverCell> ClosedDecodedCells { get; set; }

            internal ResolvedCellComplex ClosedDecodedComplex { get; set; }

            /// <summary>Free-boundary wires as ordered polylines (Phase 3, native); empty on a pre-v4 native.</summary>
            public List<OcctNakedWire> NakedWires { get; set; } = new List<OcctNakedWire>();

            /// <summary>Max sub-shape tolerance the native resolve left on its result; 0 when not captured.</summary>
            public double MaxTolerance { get; set; }
        }

        /// <summary>
        /// Runs the native resolve over <paramref name="snappedFace3Ds"/>. Behaviour is identical to the
        /// pre-Phase-2 inline method; the read-only flags it used (tolerance angle, sew, fill-holes) are now
        /// explicit parameters and its outputs are returned rather than written to instance fields. When the
        /// native kernel is unavailable the result carries <see cref="Result.NativeResolved"/> = false and no
        /// resolved faces (the façade then keeps the managed snap result).
        /// </summary>
        public static Result Resolve(
            List<Face3D> snappedFace3Ds,
            OcctBuildOptions options,
            double toleranceAngle,
            bool sewResidualGaps,
            double sewExpandTolerance,
            double sewSafetyFactor,
            bool fillHoles,
            SolverDiagnostics diagnostics = null)
        {
            Result result = new Result();
            if (snappedFace3Ds == null || snappedFace3Ds.Count == 0)
            {
                return result;
            }

            // Phase 3 (observational): compose an exact input->output SourceMap across the adopted
            // resolve hops from each hop's native BRepTools_History, keyed from an identity over this
            // stage's input. Any load-bearing hop without history (pre-v4 native, the sew-before-build
            // path, or an adopted residual-sew hop - the §7.1 scope cut) disables the composition, so
            // the caller keeps the geometric NearestSourceIndex heuristic instead of a map that lies.
            SourceMap historyMap = IdentitySourceMap(snappedFace3Ds.Count);
            bool historyUsable = true;

            // Healing defaults for the solver use-case: sew near-touching faces before the volume build
            // (bridges residual sub-mm gaps the managed fill leaves) and keep internal floors/partitions as
            // shared cell faces (a zoned complex, not just the outer envelope). Callers can override.
            options = options != null ? new OcctBuildOptions(options) : new OcctBuildOptions
            {
                AvoidInternalShapes = false,
                SewBeforeBuild = true,
                SewingTolerance = 0.01 // 1 cm: bridges the cm-scale floor/wall gaps typical of Revit exports
            };
            options.SkipTighterPartitionSew = true;

            // Native coplanar pre-merge BEFORE the volume build. After Step 2's fill/extend, extended walls
            // and grown caps overlap coplanar neighbours; collapsing those overlaps (the share of
            // self-intersections MakerVolume cannot otherwise digest) is what lets the kernel form a zoned
            // cell complex instead of a single envelope cell.
            List<Face3D> buildFace3Ds = snappedFace3Ds;
            List<Face3D> preMerged = GeometryQuery.MergeCoplanarFace3Ds(snappedFace3Ds, out OcctCellComplexResult preMergeResult, toleranceAngle, options);
            OcctHistory preMergeHistory = preMergeResult?.History;
            preMergeResult?.Dispose();
            if (preMerged != null && preMerged.Count != 0)
            {
                buildFace3Ds = preMerged;

                // Pre-merge adopted: compose its history (input -> pre-merged ordinals).
                SourceMap hop = HistorySourceMap.ToSourceMap(preMergeHistory, Provenance.Resolved, diagnostics);
                if (hop == null)
                {
                    historyUsable = false;
                }
                else
                {
                    historyMap = historyMap.Compose(hop);
                }
            }

            result.BucketMergedFace3Ds = buildFace3Ds; // expose the MakerVolume input for debugging

            // MakerVolume: split panels at mutual intersections and resolve 3-way junctions.
            List<Shell> shells = GeometryCreate.Shells(buildFace3Ds, out OcctCellComplexResult cellResult, options);
            if (cellResult == null || !cellResult.NativeAvailable)
            {
                // Native kernel not present (e.g. non-Windows agent): keep the managed snap result.
                cellResult?.Dispose();
                return result;
            }

            result.NativeResolved = true;
            result.ResolvedCellCount = cellResult.Cells?.Count ?? 0;

            List<Face3D> resolved = shells == null
                ? new List<Face3D>()
                : shells.Where(x => x != null).SelectMany(x => x.Face3Ds ?? new List<Face3D>()).Where(x => x != null).ToList();
            var decoded = resolved;
            OcctHistory cellBuildHistory = cellResult.History;

            // The MakerVolume cells, kept (managed, serialisable) for PostMergeGuard before the native result is released.
            ResolvedCellComplex initialCells = ResolvedCellComplex.Project(cellResult, null, System.Guid.Empty);
            var decodedCells = cellResult.Cells.Select((cell, index) =>
                new SolverCell(index, cell.Volume, cell.Center, cell.Shell)).ToList();
            Dictionary<int, (Shell Owner, Shell Neighbour)> decodedPartitions = initialCells.Cells.Count > 1 && resolved.All(face => face.IsValid())
                ? PartitionOwners(initialCells, decodedCells.Select(cell => cell.Shell).ToList(), resolved.Count)
                : null;
            result.PartitionOwners = decodedPartitions;
            double closureTolerance = System.Math.Max(options.Tolerance, options.FuzzyTolerance);
            // The kernel closes a room within its own vertex tolerances. Decoded to plain points, the corners of two such faces can
            // differ by more than the closure tolerance (1.7 mm at a tilted cap). The room is still closed when its own faces have
            // no free edge.
            bool decodedClosed = decodedPartitions?.Count > 0
                && decodedCells.All(cell => cell.Shell != null && (cell.Shell.IsClosed(closureTolerance) || NakedEdgeCount(cell.Shell.Face3Ds, options) == 0));
            bool retainedForOwnership = false, revertedByGuard = false;
            cellResult.Dispose();

            if (resolved.Count == 0)
            {
                // No closed cells formed (open wall soup): fall back to the pre-merged faces.
                // There is no meaningful build history over an empty cell set.
                resolved = buildFace3Ds;
                historyUsable = false;
            }
            else if (historyUsable)
            {
                // MakerVolume hop (always run when cells formed). The build history's output
                // ordinals are the cell-major/face-minor enumeration - exactly the SelectMany
                // order that produced `resolved`, which is what makes the composition valid.
                SourceMap hop = HistorySourceMap.ToSourceMap(cellBuildHistory, Provenance.Resolved, diagnostics);
                if (hop == null)
                {
                    historyUsable = false;
                }
                else
                {
                    historyMap = historyMap.Compose(hop);
                    result.MaxTolerance = System.Math.Max(result.MaxTolerance, cellBuildHistory.MaxTolerance);
                }
            }

            // Merge resolved coplanar neighbours (the colinear-merge analogue). Tightened to SAM's
            // canonical Tolerance.Angle (~2 deg) rather than the caller's (typically 5 deg) toleranceAngle:
            // post-resolve, faces are already snapped/split by the kernel, so 5 deg is generous enough to
            // fuse slightly-sloped roof planes that should stay distinct (docs plan §C live-defect list).
            List<Face3D> merged = GeometryQuery.MergeCoplanarFace3Ds(resolved, out OcctCellComplexResult mergeResult, SAM.Core.Tolerance.Angle, options);
            OcctHistory postMergeHistory = mergeResult?.History;
            mergeResult?.Dispose();
            // #95: the kernel merge is global, so it also fuses faces of different rooms (a floor across three rooms, a
            // partition copy with an envelope strip). When every decoded room is closed, keep only the merge groups whose
            // faces bound the same cell set. A decode with open rooms keeps the unrestricted merge: its gaps are repaired
            // from the merged faces downstream (SewV2, GapFill), and a cross-room merge can be what lets that repair close.
            PostMergeGuard.CellSetRestriction restriction = null;
            if (merged != null && merged.Count != 0)
            {
                SourceMap kernelHop = HistorySourceMap.ToSourceMap(postMergeHistory, Provenance.Resolved, null);
                restriction = decodedClosed
                    ? PostMergeGuard.RestrictToCellSets(resolved, merged, kernelHop, initialCells)
                    : new PostMergeGuard.CellSetRestriction { Faces = merged, Hop = kernelHop };
                if (decodedClosed)
                {
                    ReportRestriction(restriction, diagnostics);
                }
            }

            // Only when the restriction reverted every group: a merge that combined nothing keeps its previous route.
            bool keptDecoded = restriction != null && restriction.LineageAvailable && restriction.RevertedGroupCount > 0
                && restriction.RemainingGroupCount == 0;
            if (restriction != null && !keptDecoded)
            {
                merged = restriction.Faces;

                // The merge is global and can change which faces share a boundary: keep it only if the merged faces still
                // decode to every cell MakerVolume formed, else revert the groups that cost cells (PostMergeGuard).
                SourceMap postMergeHop = restriction.Hop;
                PostMergeGuard.Result guard = PostMergeGuard.Evaluate(resolved, merged, postMergeHop, initialCells, options, diagnostics);
                SourceMap adoptedHop = guard.RepairedHop ?? postMergeHop;
                revertedByGuard = guard.Outcome == PostMergeGuardOutcome.FellBack;
                var acceptedPartitions = guard.Outcome == PostMergeGuardOutcome.FellBack ? decodedPartitions : null;
                // Every decoded room is closed, so the merge can only reduce the face count. Adopt it only when it keeps
                // each room's boundary and leaves no free edge; otherwise keep the closed decoded rooms (#95: a merge that
                // reopened them was adopted before and gap-filled into extra cells).
                bool ownersPreserved = false;
                int mergedNakedEdges = 0;
                if (decodedClosed && guard.Outcome != PostMergeGuardOutcome.FellBack)
                {
                    ownersPreserved = TryPreserveOwners(initialCells, resolved, guard.Faces, adoptedHop, decodedPartitions, options.Tolerance,
                        out acceptedPartitions);
                    mergedNakedEdges = NakedEdgeCount(guard.Faces, options);
                    retainedForOwnership = !ownersPreserved || mergedNakedEdges > 0;
                }

                if (retainedForOwnership)
                {
                    diagnostics?.Add(SolverStage.Resolve, DiagnosticCode.CoplanarMergeOwnershipUnverified, OcctDiagnosticSeverity.Warning,
                        ownersPreserved
                            ? string.Format(CultureInfo.InvariantCulture,
                                "The coplanar post-merge left {0} free edge(s) between closed rooms. The decoded cell faces were retained.", mergedNakedEdges)
                            : "The coplanar post-merge could not preserve separate room boundaries. The decoded cell faces were retained.");
                }
                else
                {
                    result.PartitionOwners = acceptedPartitions;
                    resolved = guard.Faces;
                    if (historyUsable)
                    {
                        double maxTolerance = result.MaxTolerance;
                        historyUsable = TryComposePostMerge(guard, postMergeHistory, ref historyMap, ref maxTolerance, diagnostics,
                            restriction.RevertedGroupCount > 0 ? restriction.Hop : null);
                        result.MaxTolerance = maxTolerance;
                    }
                }
            }

            // ---- Adaptive residual sew (Phase 5d: HealStage.SewV2) ----
            // The pre-build sew (SewingTolerance ~1 cm) only bridges sub-cm gaps; the floor/wall slot gaps that
            // survive into the resolved faces are wider. SewV2 re-sews at an expanded tolerance CAPPED below half
            // the closest near-parallel gap (MinPairSeparation × SewSafetyFactor) - so a global sew cannot fuse a
            // genuine double wall while it stitches an unrelated slot - with per-loop bookkeeping and a fusion
            // veto, adopting the sewn faces only when the naked-edge count strictly drops with no fusion
            // (docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §F). GapFill then handles only what sewing could
            // not close. Replaces the pre-5d inline sew (uncapped, no veto); the native sew itself stays global.
            // Validate closed cell boundaries per owner. The flattened list contains two
            // copies of a shared face, so free edges of that list can be false gap candidates.
            if ((retainedForOwnership || ((keptDecoded || revertedByGuard) && decodedClosed)) && resolved.SequenceEqual(decoded))
            {
                result.ClosedDecodedCells = decodedCells;
                result.ClosedDecodedComplex = initialCells;
            }

            if (sewResidualGaps && result.ClosedDecodedCells == null)
            {
                HealStage.SewResult sew = HealStage.SewV2(resolved, options, sewExpandTolerance, sewSafetyFactor, diagnostics);
                if (sew.Adopted)
                {
                    resolved = sew.ResolvedFace3Ds;
                    result.PartitionOwners = null;

                    // §7.1 scope cut: the standalone sew->decode hop captures no history, so once it is
                    // adopted the composed ordinals no longer address the output faces. Disable the
                    // composition; those faces fall back to NearestSourceIndex.
                    historyUsable = false;
                }
            }

            // Report the free boundaries of the actual face presentation. An
            // individually closed cell can still contribute free edges when manifold
            // sewing pairs coincident edges in the flattened face set.
            OcctValidationReport report = ValidateFaces(resolved, options);
            if (result.ClosedDecodedCells != null && report != null
                && report.CountOf(OcctValidationIssueCategory.NakedEdge) > 0
                && TryOrderClosedRoomFaces(ref resolved, options, out int[] newOrdinals, out OcctValidationReport orderedReport))
            {
                var hop = new SourceMap();
                for (int i = 0; i < newOrdinals.Length; i++)
                {
                    hop.Record(i, new FaceKey(newOrdinals[i]), Provenance.Resolved);
                }

                historyMap = historyMap.Compose(hop);
                result.PartitionOwners = decodedPartitions.ToDictionary(pair => newOrdinals[pair.Key], pair => pair.Value);
                var faces = initialCells.Faces.Select(face => face.WithFlatOrdinals(face.FlatOrdinals.Select(i => i < 0 ? i : newOrdinals[i])));
                result.ClosedDecodedComplex = new ResolvedCellComplex(initialCells.SolveId, initialCells.Cells, faces,
                    initialCells.Adjacencies, initialCells.NakedWires, initialCells.TopologyKeyZeroFaceCount);
                diagnostics?.Add(SolverStage.Resolve, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                    string.Format("Spatially ordered the same closed room faces. Validation measured {0} free edges before ordering and zero after.",
                        report.CountOf(OcctValidationIssueCategory.NakedEdge)));
                report = orderedReport;
            }

            result.ResolvedFace3Ds = resolved;

            // Keep native history only when every hop supplied it. Reverse gaps
            // fall back to geometric attribution.
            if (historyUsable)
            {
                result.SourceMap = historyMap;
                HistorySourceMap.ReportReverseGaps(historyMap, resolved.Count, diagnostics);
            }

            if (report != null)
            {
                result.NakedEdgePoint3Ds = report
                    .IssuesOf(OcctValidationIssueCategory.NakedEdge)
                    .Where(x => x?.Location != null)
                    .Select(x => x.Location)
                    .ToList();

                // Phase 3 (native): ordered free-boundary wires from the same free-bounds pass.
                result.NakedWires = report.NakedWires?.ToList() ?? new List<OcctNakedWire>();
            }

            // Close the residual holes: build a Face3D over each naked-boundary loop. These are added to the
            // air-panel candidates so every space is fully enclosed.
            if (fillHoles && result.ClosedDecodedCells == null && result.NakedEdgePoint3Ds.Count != 0)
            {
                List<Face3D> gapFace3Ds = GapFill.NakedLoopFace3Ds(resolved, result.NakedEdgePoint3Ds, 0.01);
                if (gapFace3Ds.Count != 0)
                {
                    result.HoleFillFace3Ds = gapFace3Ds;
                }
            }

            return result;
        }

        private static void ReportRestriction(PostMergeGuard.CellSetRestriction restriction, SolverDiagnostics diagnostics)
        {
            if (diagnostics == null || restriction.GroupCount == 0)
            {
                return;
            }

            if (!restriction.LineageAvailable)
            {
                diagnostics.Add(SolverStage.Resolve, DiagnosticCode.CoplanarMergeOwnershipUnverified, OcctDiagnosticSeverity.Warning,
                    string.Format(CultureInfo.InvariantCulture,
                        "The room ownership of the {0} coplanar post-merge group(s) could not be read from the cell decode, so faces of different rooms may have been merged.",
                        restriction.GroupCount));
                return;
            }

            if (restriction.RevertedGroupCount > 0)
            {
                diagnostics.Add(SolverStage.Resolve, DiagnosticCode.CoplanarMergeRestricted, OcctDiagnosticSeverity.Info,
                    string.Format(CultureInfo.InvariantCulture,
                        "{0} of {1} coplanar post-merge group(s) combined faces of different rooms and were reverted. {2} group(s) within one room were kept.",
                        restriction.RevertedGroupCount, restriction.GroupCount, restriction.RemainingGroupCount));
            }
        }

        private static OcctValidationReport ValidateFaces(List<Face3D> faces, OcctBuildOptions options)
        {
            bool validated = GeometryQuery.Validate(faces, out OcctValidationReport report,
                out OcctCellComplexResult result, options, false);
            result?.Dispose();
            return validated ? report : null;
        }

        // Try the two directions of a spatial sweep. Nearby faces enter the
        // manifold sew together instead of following the decoded room blocks.
        // Accept only a measured closure, keeping all original faces and windings.
        private static bool TryOrderClosedRoomFaces(ref List<Face3D> faces, OcctBuildOptions options,
            out int[] newOrdinals, out OcctValidationReport report)
        {
            newOrdinals = null;
            report = null;
            List<Face3D> decoded = faces;
            var bounds = decoded.Select(face => face.GetBoundingBox()).ToList();
            var ordinals = Enumerable.Range(0, decoded.Count);
            var lowToHigh = ordinals.OrderBy(i => bounds[i].Min.X).ThenBy(i => bounds[i].Min.Y);
            var highToLow = ordinals.OrderByDescending(i => bounds[i].Max.X).ThenBy(i => bounds[i].Min.Y);
            foreach (var order in new[] { lowToHigh, highToLow })
            {
                List<int> oldOrdinals = order.ToList();
                List<Face3D> ordered = oldOrdinals.Select(i => decoded[i]).ToList();
                OcctValidationReport candidate = ValidateFaces(ordered, options);
                if (candidate == null || candidate.CountOf(OcctValidationIssueCategory.NakedEdge) != 0)
                {
                    continue;
                }

                newOrdinals = new int[oldOrdinals.Count];
                for (int i = 0; i < oldOrdinals.Count; i++)
                {
                    newOrdinals[oldOrdinals[i]] = i;
                }

                faces = ordered;
                report = candidate;
                return true;
            }

            return false;
        }

        internal static Dictionary<int, (Shell Owner, Shell Neighbour)> PartitionOwners(ResolvedCellComplex complex,
            IReadOnlyList<Shell> shells, int faceCount)
        {
            var partitions = new Dictionary<int, (Shell Owner, Shell Neighbour)>();
            foreach (ResolvedCellFace face in complex.Faces)
            {
                if (face.OwnerCellIndices.Count == 2 && face.FlatOrdinals.Count == 2
                    && face.FlatOrdinals.All(i => i >= 0 && i < faceCount)
                    && face.OwnerCellIndices[0] != face.OwnerCellIndices[1])
                {
                    Shell first = shells[face.OwnerCellIndices[0]];
                    Shell second = shells[face.OwnerCellIndices[1]];
                    partitions[face.FlatOrdinals[0]] = (first, second);
                    partitions[face.FlatOrdinals[1]] = (second, first);
                }
            }

            return partitions;
        }

        private static bool TryPreserveOwners(ResolvedCellComplex complex, List<Face3D> decoded, List<Face3D> output,
            SourceMap hop, Dictionary<int, (Shell Owner, Shell Neighbour)> partitions, double tolerance,
            out Dictionary<int, (Shell Owner, Shell Neighbour)> mapped)
        {
            mapped = null;
            if (hop == null || partitions == null)
            {
                return false;
            }

            var owners = new Dictionary<int, int>();
            foreach (ResolvedCellFace face in complex.Faces)
            {
                for (int i = 0; i < face.FlatOrdinals.Count; i++)
                {
                    int ordinal = face.FlatOrdinals[i];
                    if (ordinal >= 0)
                    {
                        owners[ordinal] = face.OwnerCellIndices[i];
                    }
                }
            }

            const double areaTolerance = global::SAM.Core.Tolerance.MacroDistance * global::SAM.Core.Tolerance.MacroDistance;
            var seen = new HashSet<int>();
            var result = new Dictionary<int, (Shell Owner, Shell Neighbour)>();
            for (int i = 0; i < output.Count; i++)
            {
                IReadOnlyList<int> sources = hop.SourcesOf(new FaceKey(i));
                if (sources.Count == 0 || sources.Any(index => index < 0 || index >= decoded.Count))
                {
                    return false;
                }

                int first = sources[0];
                if (sources.Count > 1)
                {
                    if (!owners.TryGetValue(first, out int owner)
                        || sources.Any(index => partitions.ContainsKey(index)
                            || !owners.TryGetValue(index, out int candidateOwner) || candidateOwner != owner))
                    {
                        return false;
                    }
                }
                else if (partitions.TryGetValue(first, out var partition))
                {
                    Face3D face = decoded[first];
                    Plane plane = face.GetPlane();
                    Face3D mergedFace = output[i];
                    Plane mergedPlane = mergedFace?.GetPlane();
                    if (!seen.Add(first) || mergedPlane == null
                        || System.Math.Abs(plane.Distance(mergedPlane.Origin)) > tolerance
                        || plane.Normal.Unit.DotProduct(mergedPlane.Normal.Unit) < 0.99)
                    {
                        return false;
                    }

                    double common = Geometry.Planar.Query.Intersection(plane.Convert(face), plane.Convert(mergedFace), tolerance)
                        ?.Sum(piece => piece.GetArea()) ?? 0;
                    if (!(System.Math.Abs(common - face.GetArea()) <= areaTolerance
                        && System.Math.Abs(common - mergedFace.GetArea()) <= areaTolerance))
                    {
                        return false;
                    }

                    result.Add(i, partition);
                }
            }

            if (seen.Count != partitions.Count)
            {
                return false;
            }

            mapped = result;
            return true;
        }

        /// <summary>
        /// The identity map over an <paramref name="count"/>-element input list (input i -> FaceKey i),
        /// the seed the native-history hops compose onto (docs/P3 review §H).
        /// </summary>
        private static SourceMap IdentitySourceMap(int count)
        {
            SourceMap map = new SourceMap();
            for (int i = 0; i < count; i++)
            {
                map.Record(i, new FaceKey(i), Provenance.Resolved);
            }

            return map;
        }

        /// <summary>
        /// Composes the post-merge hop onto <paramref name="historyMap"/>: the guard's repaired map when it has one, else the
        /// kernel's history. Returns false (leave the map unusable) when neither exists. The kernel history is null when the
        /// native merge captured none; the guard's repaired map can exist without it (verification failed, so the pre-merge
        /// faces were restored), in which case there is no merge tolerance to carry over.
        /// </summary>
        internal static bool TryComposePostMerge(
            PostMergeGuard.Result guard,
            OcctHistory postMergeHistory,
            ref SourceMap historyMap,
            ref double maxTolerance,
            SolverDiagnostics diagnostics,
            SourceMap restrictedHop = null)
        {
            // A cell-set restriction (#95) replaces the kernel history: the merge it kept is a subset of the kernel's.
            SourceMap hop = guard?.RepairedHop ?? restrictedHop ?? HistorySourceMap.ToSourceMap(postMergeHistory, Provenance.Resolved, diagnostics);
            if (hop == null)
            {
                return false;
            }

            historyMap = historyMap.Compose(hop);
            if (postMergeHistory != null)
            {
                maxTolerance = System.Math.Max(maxTolerance, postMergeHistory.MaxTolerance);
            }

            return true;
        }

        /// <summary>
        /// Counts the naked (free) boundary edges in a resolved face set via the native validator. Used by the
        /// adaptive sew pass (accept a re-sew only when it strictly reduces the count) and by the raw-first
        /// adoption gate. Returns <see cref="int.MaxValue"/> when the validator is unavailable, so a sew is
        /// never accepted on a count it could not measure.
        /// </summary>
        public static int NakedEdgeCount(List<Face3D> face3Ds, OcctBuildOptions options)
        {
            if (face3Ds == null || face3Ds.Count == 0)
            {
                return 0;
            }

            GeometryQuery.Validate(face3Ds, out OcctValidationReport report, out OcctCellComplexResult result, options, false);
            result?.Dispose();
            return report?.CountOf(OcctValidationIssueCategory.NakedEdge) ?? int.MaxValue;
        }
    }
}
