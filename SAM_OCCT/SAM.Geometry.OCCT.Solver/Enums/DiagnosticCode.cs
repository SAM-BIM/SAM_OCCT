// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// The full <see cref="SolverDiagnostic"/> code taxonomy
    /// (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md §N) every later phase emits into. Phase 1
    /// only produces a subset (<see cref="SliverCell"/>, <see cref="DroppedFace"/>,
    /// <see cref="NakedEdge"/>, <see cref="AdoptedLevel"/>) - the rest are reserved for the stages
    /// that measure them (Phase 3 history/naked-loop export, Phase 5 escalation/sew, Phase 9 budget).
    /// </summary>
    public enum DiagnosticCode
    {
        /// <summary>A single naked (free) boundary edge - a validated gap.</summary>
        NakedEdge,

        /// <summary>A naked boundary resolved to a closed wire loop (native free-bounds).</summary>
        NakedLoop,

        /// <summary>A measured gap between near, non-touching faces.</summary>
        Gap,

        /// <summary>Two faces overlapping where they should abut.</summary>
        Overlap,

        /// <summary>Two faces occupying (near-)identical geometry.</summary>
        DuplicateFace,

        /// <summary>A resolved face below the minimum meaningful area.</summary>
        SliverFace,

        /// <summary>A resolved cell below <see cref="Panel3DSnapSolver.MinCellVolume"/>.</summary>
        SliverCell,

        /// <summary>An edge shared by more than two faces.</summary>
        NonManifoldEdge,

        /// <summary>Native shape tolerance grew beyond the expected budget for a stage.</summary>
        ToleranceDrift,

        /// <summary>An input face has no surviving representation in the resolved output.</summary>
        DroppedFace,

        /// <summary>
        /// A native-history composition gap: an input face that the history neither mapped to an
        /// output nor recorded as deleted, or an output face no input maps to (reverse gap). The
        /// affected face falls back to the geometric <c>NearestSourceIndex</c> heuristic - never silent.
        /// </summary>
        HistoryGap,

        /// <summary>An adaptive/expanded sew was attempted and rejected (would fuse distinct faces).</summary>
        RejectedSew,

        /// <summary>An opposed-partition collapse was attempted and rejected (gate failed).</summary>
        RejectedCollapse,

        /// <summary>A wall stack was consolidated onto one plane by the explicit double-wall pass
        /// (<see cref="Panel3DSnapSolver.ConsolidateWallStacks"/>, opt-in via <c>doubleWallGap</c>).</summary>
        ConsolidatedStack,

        /// <summary>Records which resolve level (raw/snapped/conditioned) was adopted, and why.</summary>
        AdoptedLevel,

        /// <summary>A panel's reach (MaxExtend/bucket) was raised during diagnosis-driven closure.</summary>
        EscalatedPanel,

        /// <summary>A configured cost/time/round budget was exceeded.</summary>
        BudgetExceeded,

        /// <summary>
        /// A cap or wall face could not be assigned to a single <see cref="LevelFrame"/> unambiguously -
        /// it lies within the elevation band of more than one level frame, or (a wall) spans none of the
        /// clustered datums (Phase 6). Never silent: the face is assigned to a deterministic fallback frame
        /// (the nearest datum, or for a wall the nearest by centroid) and this diagnostic records the choice.
        /// </summary>
        AmbiguousLevelFrame,

        /// <summary>
        /// Reports how frame-aware cap normalization (Phase 6c) grouped a level's caps: the number of
        /// level frames formed, the cap count normalized within each, or that no cap formed a frame and
        /// the legacy world-frame <see cref="Panel3DSnapSolver.NormalizeCapOffset"/> band was used instead
        /// (Phase 7-pre diagnostics parity - geometry is unchanged by this diagnostic).
        /// </summary>
        FrameNormalization,

        /// <summary>
        /// Phase 7c closure gate: spaces were NOT created because the resolved geometry is not fully
        /// closed (naked edges remain) or the adjacency/space construction failed. A degraded solve (e.g.
        /// a multi-level managed result that falls short of closure) returns this diagnostic and no
        /// <c>AdjacencyCluster</c>, rather than building spaces on an incomplete cell complex.
        /// </summary>
        SpacesRefused,

        /// <summary>
        /// Phase 7c: a classified cell (<see cref="CellRole.Sliver"/>, <see cref="CellRole.Exterior"/>, or
        /// <see cref="CellRole.Unknown"/>) did not become a <c>Space</c>. Complements the classifier's own
        /// per-role diagnostic (e.g. <see cref="SliverCell"/>) with the space-layer consequence - never
        /// silent, so a room that unexpectedly did not get a Space is traceable to its cause.
        /// </summary>
        CellExcludedFromSpaces,

        /// <summary>Raw adoption rejected because a dropped room-dividing partition sits strictly inside an
        /// adopted cell (rooms merged watertight-but-wrong) - the under-split gate (P4). Appended at
        /// the end of the enum so existing members keep their ordinal values (public-enum binary contract).</summary>
        UnderSplit,

        /// <summary>Level-group near-miss (P2, docs/CONTROLLED_WORKFLOW_PLAN.md §4.5): a raw <see cref="LevelFrame"/>
        /// datum sits just OUTSIDE the <c>bucketBetweenLevels</c> band of a group datum (band &lt; distance &lt;=
        /// 2×band), so it was NOT merged. Never silent: the diagnostic states exactly what <c>bucketBetweenLevels</c>
        /// value would merge it, so a user can see a near-miss split without guessing. Appended at the end of the
        /// enum so existing members keep their ordinal values (public-enum binary contract).</summary>
        LevelBandNearMiss,

        /// <summary>
        /// P3 (docs/CONTROLLED_WORKFLOW_PLAN.md §5, risk #3): a <see cref="LevelGroup"/>'s member frames span
        /// more than <see cref="LevelFrame.OverMergeSpreadWarning"/> - wide enough that <c>bucketBetweenLevels</c>
        /// may be merging a genuine split-level landing rather than a single physical floor's slab-skin noise.
        /// Never blocks the merge (the user's chosen band is honoured); this is visibility, not a rejection.
        /// Appended at the end of the enum so existing members keep their ordinal values (public-enum binary
        /// contract).
        /// </summary>
        LevelGroupOverMerge,

        /// <summary>Consolidation near-miss (Phase 1c): a wall pair passes the parallel+overlap+ratio gates
        /// for <see cref="Panel3DSnapSolver.ConsolidateWallStacks"/> but fails ONLY the gap — the
        /// separation is within 2× the pair gap — so raising <c>doubleWallGap</c> (or stamping a larger
        /// per-panel range) would merge them. Never silent: the diagnostic names both centroids and the
        /// required value so the user can see a near-merge without guessing. Appended at the end so
        /// existing members keep their ordinal values (public-enum binary contract).</summary>
        ConsolidationNearMiss,

        /// <summary>The Stage A coplanar merge lost post-snap panel faces (SAM's union dropped a merged face it had turned
        /// invalid, e.g. a sliver hole reconverted as a 2-point loop) and <see cref="SnapStage.Clean"/> recovered them: the
        /// group re-unioned with its degenerate inner loops removed, or kept unmerged when that is rejected. Warning, one per
        /// recovered coplanar group, never silent. Appended at the end so existing members keep their ordinal values
        /// (public-enum binary contract).</summary>
        CoplanarMergeRecovered,

        /// <summary>The native coplanar post-merge of the resolved faces would have lost cells MakerVolume had formed (two rooms
        /// vanished, or two rooms fused into one cell), so <see cref="PostMergeGuard"/> reverted the merge groups on the lost cells'
        /// boundary (or all groups) to their pre-merge faces. Warning, once per solve, never silent. Appended at the end so existing
        /// members keep their ordinal values (public-enum binary contract).</summary>
        RejectedMerge,

        /// <summary>The post-merge could not demonstrate that each output retained its room ownership.
        /// Decoded cell faces were kept. This warning is separate from rejecting a merge that loses cells.</summary>
        CoplanarMergeOwnershipUnverified,

        /// <summary>The native coplanar post-merge of the resolved faces combined faces that bound different cells or cell sets
        /// (for example one room's copy of a shared partition with another room's envelope strip, or the floors of several
        /// rooms), and those merge groups were reverted to their pre-merge faces so every output face bounds one cell set
        /// (#95). Info, once per solve. Appended at the end so existing members keep their ordinal values (public-enum binary
        /// contract).</summary>
        CoplanarMergeRestricted,

        /// <summary>Declared-panel recovery could not prove a complete physical boundary assignment.</summary>
        PanelRecoveryRefused,

        /// <summary>Declared construction offset or supported plane correction, in metres.</summary>
        PanelRecoveryMove,

        /// <summary>Recovery ground classification against the SAM datum z = 0 m (Info, Summary), or a floor close to
        /// the datum but outside its 1 mm tolerance (Warning). Classification only; geometry is unchanged.</summary>
        PanelRecoveryGround,

        /// <summary>A room-skin input panel that bounds no closed room was excluded (Warning, one per panel), with the
        /// recovered rooms directly above it where they can be identified.</summary>
        PanelRecoveryExcluded,

        /// <summary>A recovered panel is a sliver: narrower than 20 mm and at least ten times as long as wide (Warning,
        /// one per panel). The panel is kept unchanged.</summary>
        PanelRecoverySliver,

        /// <summary>Closed volumes of the input as drawn have no room in the managed result, although the rooms that remain may be
        /// closed (zero free edges). Warning, once per solve, with the size and position of each. Appended at the end so existing
        /// members keep their ordinal values (public-enum binary contract).</summary>
        DrawnVolumeMissing,

        /// <summary>Two or more closed volumes of the input as drawn are one room in the managed result. Warning, once per solve.</summary>
        DrawnVolumesMerged,

        /// <summary>A closed volume of the input as drawn is gone because the capture settings put its facing sides on one plane.
        /// Info, once per solve.</summary>
        DrawnVolumeConsolidated,

        /// <summary>A closed volume of the input as drawn is not in the result as drawn, but the geometry does not show that a room was
        /// lost: it is as narrow as a cavity, or part of it is in a room. Info, once per solve.</summary>
        DrawnVolumeAmbiguous,

        /// <summary>The comparison with the input as drawn failed, so lost or merged volumes are not reported. The solve itself is
        /// complete. Warning, once per solve.</summary>
        DrawnVolumeCheckSkipped,

        /// <summary>A place that the panels of the input enclose on most sides is in no room of the result and is no closed volume of the
        /// input: a room there would lack a wall, floor or ceiling. Warning, once per solve, with the positions.</summary>
        DrawnRoomOpen
    }
}
