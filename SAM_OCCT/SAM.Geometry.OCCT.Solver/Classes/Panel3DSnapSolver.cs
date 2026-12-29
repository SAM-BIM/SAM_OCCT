// SPDX-License-Identifier: LGPL-3.0-or-later
// Copyright (c) 2020-2026 Michal Dengusiak & Jakub Ziolkowski and contributors

using SAM.Core;
using SAM.Core.OCCT;
using SAM.Geometry.Spatial;
using System.Collections.Generic;
using System.Linq;

// SAM.Core.OCCT and SAM.Geometry.OCCT both declare a static Query class.
using GeometryQuery = SAM.Geometry.OCCT.Query;
using GeometryCreate = SAM.Geometry.OCCT.Create;

namespace SAM.Geometry.OCCT.Solver
{
    /// <summary>
    /// True 3D analogue of <c>SAM.Geometry.Solver.SnapSolver</c>. Reuses the proven
    /// backer (<c>Weight</c>) + width (<c>BucketSize</c>) semantics, but operates on panels
    /// as faces in full 3D space instead of per-level 2D slices.
    /// </summary>
    /// <remarks>
    /// Pipeline:
    /// <list type="number">
    /// <item>Register panels as <see cref="SnappedPanel"/>s (pad parameter lists).</item>
    /// <item><b>Snap (managed):</b> within near-parallel clusters, project each lower-<c>Weight</c>
    /// panel that lies inside a higher-<c>Weight</c> backer's <c>BucketSize</c> slab onto the backer plane.</item>
    /// <item><b>Resolve (native):</b> hand the snapped face set to the OCCT kernel - MakerVolume
    /// (<c>Create.Shells</c>) splits mutual intersections and resolves junctions, then
    /// <c>MergeCoplanarFace3Ds</c> unifies resolved coplanar faces.</item>
    /// <item><b>Report:</b> <c>Validate</c> flags naked (free) boundary edges.</item>
    /// </list>
    /// When the native kernel is unavailable the managed snap result is returned unresolved and
    /// <see cref="NativeResolved"/> is false.
    /// </remarks>
    public class Panel3DSnapSolver
    {
        public const double DEFAULT_BucketSize = 0.3;
        public const double DEFAULT_Weight = 1.0;

        /// <summary>Default lateral reach a wall may grow along its axis to meet the next wall (metres) - the
        /// 3D analogue of the Solver's <c>SolverParameter.MaxExtend</c>. 0.4 m so a short wall between two
        /// door openings can still reach its neighbour. Override per panel via the <c>maxExtensions</c> input.</summary>
        public const double DEFAULT_MaxExtension = 0.4;

        /// <summary>A wall's lateral reach is additionally capped at this fraction of its own length, so a short
        /// stub cannot extend unrealistically far. Mirrors the 2D <c>SnappedWall.ExtensionLimitLengthRatio</c>.</summary>
        public const double EXTENSION_LIMIT_LENGTH_RATIO = 0.49;

        /// <summary>Angle in radians (5 degrees) below which a grown wall end that meets only walls crossing it this
        /// shallowly stops on the junction instead of overshooting (<see cref="ExtendWalls"/>). Provisional: the failure
        /// it prevents was seen at 2.15 degrees, and every other grown end in the Softhouse runs crosses at 86 degrees
        /// or more, so the limit is a margin, not a measured threshold. Tip clearance does not set it: at 2.15 degrees
        /// the failure persists from 1 mm to 18.8 mm clear of the target wall.</summary>
        public const double SHALLOW_JUNCTION_MAX_ANGLE = 5.0 * (System.Math.PI / 180.0);

        /// <summary>Under-split gate: a dropped wall-like face counts as a room-dividing partition
        /// only when its vertical extent spans at least this fraction of the cell it sits inside AND its plan
        /// width (perpendicular to its own normal) spans at least <see cref="UNDER_SPLIT_MIN_PLAN_RATIO"/> of the
        /// cell - i.e. it very nearly fills the cell's cross-section, the way a wall that genuinely divides a
        /// room into two must. A partial-height fin, a short balcony upstand, or a fragment interior to a large
        /// real room all fall short of one bound and are ignored. Deliberately high (conservative): a false
        /// positive pushes a well-modelled input onto the weaker managed pipeline.</summary>
        public const double UNDER_SPLIT_MIN_HEIGHT_RATIO = 0.8;

        /// <summary>Under-split gate: the minimum fraction of the containing cell's plan width - in
        /// the horizontal direction perpendicular to the dropped partition's own normal - the partition must
        /// span to count as a room divider (a real partition reaches wall-to-wall). Paired with
        /// <see cref="UNDER_SPLIT_MIN_HEIGHT_RATIO"/>; both must hold.</summary>
        public const double UNDER_SPLIT_MIN_PLAN_RATIO = 0.7;

        /// <summary>Under-split gate: the minimum fraction of its own (height x plan) bounding
        /// rectangle a dropped partition's actual area must fill to count as a room divider. Height/plan alone
        /// are just extrema (max-min of the vertex projections), so a sparse or triangular face (a brace, gusset,
        /// stair stringer, or small triangular infill panel) can touch all four extremes of its bounding
        /// rectangle - satisfying both ratio checks - without nearly FILLING the cross-section a real partition
        /// would. A right triangle covers exactly 50% of its bounding rectangle; 0.6 excludes that and any
        /// sparser shape while comfortably admitting a genuine partition even with a header/sill cut removed.</summary>
        public const double UNDER_SPLIT_MIN_COVERAGE_RATIO = 0.6;

        private readonly List<Face3D> face3Ds;
        private readonly List<double> bucketSizes;
        private readonly List<double> weights;
        private readonly List<double> maxExtensions;

        public double ToleranceAngle { get; set; } = 5 * (System.Math.PI / 180);
        public double ToleranceArcAngle { get; set; } = 0.3 * (System.Math.PI / 180);
        public double ToleranceDistance { get; set; } = Tolerance.Distance;

        /// <summary>
        /// When true, walls that stop short of the floor/roof above are extended up to that cap before
        /// the native resolve, so the kernel can trim them (e.g. split a gable wall at the roof pitch)
        /// and close the under-roof volume. The floor/roof elevations a wall is extended to become the
        /// implicit levels. Default true.
        /// </summary>
        public bool ExtendToCaps { get; set; } = true;

        /// <summary>How far past a flat floor cap a wall is over-extended so the native trim cuts cleanly (metres).</summary>
        public double ExtendOvershoot { get; set; } = 0.05;

        /// <summary>
        /// Walls first: before the caps are touched, grow each wall sideways along its own axis until its end
        /// runs into the next wall it points at, so the plan loop closes (the X/Y gap, not just the up/down
        /// one). Each end is extended a different distance - only as far as the wall it finds - so corners
        /// meet without distorting the layout. The reach per wall is that wall's <c>MaxExtension</c> (the
        /// 3D analogue of the Solver's <c>SolverParameter.MaxExtend</c>); set it per panel to control which
        /// walls may extend and how far. Default true.
        /// </summary>
        public bool ExtendWallsToWalls { get; set; } = true;

        /// <summary>How far past the wall it meets a wall end is over-extended, so the native trim cuts the
        /// corner cleanly (metres).</summary>
        public double WallExtendOvershoot { get; set; } = 0.05;

        /// <summary>How far past a sloped roof's ridge an under-roof wall is over-extended, so it clears the
        /// highest point of the roof and the kernel can cut it along the full pitch (metres).</summary>
        public double RoofOvershoot { get; set; } = 0.5;

        /// <summary>Stop after Step 1 (clean bucket): return the clean single panels without fill/extend/resolve.
        /// Lets bucket values be tuned and reviewed in isolation. Default false.</summary>
        public bool StopAfterClean { get; set; } = false;

        /// <summary>Stop after Step 2's managed fill + extend, before the native resolve (the split): return the
        /// filled floors/roofs and the walls extended up to their caps (overshooting), untrimmed. Lets the
        /// pre-resolve geometry be reviewed before <c>Solve3D</c> runs the native MakerVolume split. Default false.</summary>
        public bool StopAfterExtend { get; set; } = false;

        /// <summary>
        /// Diagnostic-only override: skip the raw-first attempt (<see cref="TryRawResolve"/>) and always run
        /// the managed clean/extend/resolve pipeline (Steps 1-2 + native resolve), even on an input the raw
        /// solve would otherwise adopt watertight. Lets golden-master tests capture the managed-pipeline
        /// signature on the SAME fixtures the raw-first optimization exists to bypass (see
        /// docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md, Phase 0). Default false preserves the existing
        /// raw-first-then-managed-fallback behaviour for every other caller.
        /// </summary>
        public bool ForceManagedPipeline { get; set; } = false;

        /// <summary>Step 2: grow floors/roofs out to the surrounding walls (close floor-to-wall gaps). Default true.</summary>
        public bool FillCapsToWalls { get; set; } = true;

        /// <summary>How far a floor/roof is grown outward so it overshoots the walls (and a roof reaches the
        /// ridge / the next roof slope) and trims cleanly (metres).</summary>
        public double FillMargin { get; set; } = 0.5;

        /// <summary>How far past the wall plane a cap is grown once the measured gap is closed - a small hedge
        /// so the floor genuinely crosses the wall (which MakerVolume can cut) rather than touching it
        /// tangentially. Independent of <see cref="ExtendOvershoot"/> (the wall→cap reach). Set to 0 to grow
        /// each cap *exactly* to the wall plane and let the post-resolve sew bond the coincident edges
        /// instead (the grow-to-plane-and-sew alternative). Default 0.05 m.</summary>
        public double FillOvershoot { get; set; } = 0.05;

        /// <summary>
        /// P3 (docs/CONTROLLED_WORKFLOW_PLAN.md §5.2-§5.3): per-edge evidence-based cap growth. When true,
        /// <see cref="Fill"/> tries <see cref="SnappedPanel.GrowEdgesToWalls"/> first for every cap - each
        /// straight external edge grows only by its OWN measured gap to a wall that actually faces it; an edge
        /// with no facing wall in reach grows exactly 0, so a cap bordering a double-height void can never be
        /// pushed into it (the false-floor risk, D4). Falls back to the legacy uniform
        /// <see cref="SnappedPanel.GrowOutwardTo"/>/<see cref="SnappedPanel.GrowOutward"/> only when the
        /// per-edge reconstruction itself finds no evidence or fails validation - never a silent guess. Default
        /// false (the legacy uniform grow, byte-identical to pre-P3 behaviour).
        /// </summary>
        public bool DirectionalCapGrow { get; set; } = false;

        /// <summary>
        /// Re-attach any face the native MakerVolume dropped - walls AND caps (floors/roofs) alike. The
        /// kernel returns only faces that bound a closed cell, so a face whose cell fails to form (e.g. a
        /// stepped/tilted region the kernel cannot close, or a roof lid the cells cap off) is silently
        /// discarded, leaving a hole. This re-adds every face that went into the volume build but has no
        /// representation in the resolved output, using its extended geometry (the exact face the kernel
        /// saw, grown/overshooting) so the re-added face reaches its neighbours and closes the gap. Subsumes
        /// the old separate roof-lid re-attach: a dropped sloped roof is just another dropped face. Default true.
        /// </summary>
        public bool RetainDropped { get; set; } = true;

        /// <summary>
        /// Minimum cell volume (cubic metres) for the raw-first adoption gate (<see cref="TryRawResolve"/>): a
        /// resolved cell smaller than this is a sliver artifact (e.g. a thin void where two modelled faces
        /// leave a hair's-width gap), not a genuine room, and its presence means the raw solve is not trusted
        /// as-is - the managed clean/extend pipeline runs instead. Default 0.05 m3.
        /// </summary>
        public double MinCellVolume { get; set; } = 0.05;

        /// <summary>
        /// Maximum fraction of input faces the raw-first adoption gate (<see cref="TryRawResolve"/>) tolerates
        /// having no surviving representation in the resolved output. A face gets dropped when it bounds no
        /// closed cell - a common symptom of a modelling defect (e.g. a partition that stops short of the
        /// ceiling and so cannot split the room it was meant to divide), which is exactly the
        /// "watertight-but-wrong" case a plain naked-edge check misses (two rooms silently merge into one
        /// cell while the outer envelope stays watertight). Exceeding this ratio rejects the raw adoption so
        /// the managed pipeline gets a chance to close it properly.
        /// <para>
        /// Default 0.30 (30%), calibrated against the 5 golden-master fixtures (docs/
        /// TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md Phase 0): a correctly-adopted, watertight raw solve
        /// naturally drops 0-25% of its input faces on real models (e.g. a back-to-back partition's two
        /// coincident room-facing skins, one of which is absorbed into the other during the coplanar merge) -
        /// this is the existing <see cref="RetainDropped"/> recovery path working as intended, not a defect.
        /// The plan's originally-proposed 0.10 default rejected 3 of the 5 real fixtures outright and is only
        /// meaningful as an explicit, tighter override on a specific model (or in a unit/integration test that
        /// sets it directly) - never as the global default.
        /// </para>
        /// </summary>
        public double MaxDroppedRatio { get; set; } = 0.30;

        /// <summary>Machine-readable events from every stage of this solve (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md
        /// §N) - every gate rejection carries its reason here. Reset at the start of each <see cref="Execute"/> call.</summary>
        public SolverDiagnostics Diagnostics { get; private set; } = new SolverDiagnostics();

        /// <summary>Provenance of the managed pipeline's output faces: which source panel(s) each
        /// <see cref="ResolvedFace3Ds"/> entry came from, and how (<see cref="Provenance"/>). Populated on the
        /// managed path (Phase 2, managed-only); the native resolve/heal record a coarse per-output mapping.
        /// Null-safe: always non-null after <see cref="Execute"/>.</summary>
        public SourceMap SourceMap { get; private set; } = new SourceMap();

        /// <summary>
        /// The exact native-history resolve map (Phase 3): source panel -> resolved output ordinal,
        /// composed from <c>BRepTools_History</c> across the adopted resolve hops. Non-null ONLY when
        /// native history was available for every load-bearing hop; null in the geometric-fallback path
        /// (pre-v4 native, the sew-before-build path, or an adopted residual sew - the §7.1 scope cut).
        /// Consumers prefer it and fall back to the geometric heuristic face-by-face, which is what
        /// demotes <c>NearestSourceIndex</c> to a fallback without perturbing the fallback path.
        /// </summary>
        public SourceMap ResolveHistorySourceMap { get; private set; }

        /// <summary>Free-boundary (naked) wires of the resolved output as ordered polylines (Phase 3, native
        /// ABI v4). Empty on a pre-v4 native build; the <see cref="NakedEdgePoint3Ds"/> remain the
        /// always-available naked-edge signal. Reset at the start of each <see cref="Execute"/> call.</summary>
        public List<OcctNakedWire> NakedWires { get; private set; } = new List<OcctNakedWire>();

        /// <summary>The closure signature of the ADOPTED result (raw-first, when it was adopted). Null when the
        /// managed pipeline ran instead (Phase 2+ populates it for the managed levels too).</summary>
        public ClosureSignature3D Signature { get; private set; }

        /// <summary>The closure signature <see cref="TryRawResolve"/> measured for the raw (L0) attempt,
        /// whether or not it was adopted - lets a rejected raw attempt still be inspected/diagnosed.</summary>
        public ClosureSignature3D RawAttemptSignature { get; private set; }

        /// <summary>
        /// The inter-storey stacked-slab interfaces detected in the input (Phase 6d,
        /// <see cref="StackedSlabInterfaceDetector"/>): near-congruent, opposite-facing floor/ceiling skin pairs
        /// that represent one physical inter-storey boundary. Purely observational - detecting them does NOT
        /// change the resolved geometry or the <see cref="SourceMap"/>; the geometric "one interface for the cell
        /// build" is done by the existing sew / opposed-partition collapse, and this records/verifies/diagnoses it
        /// (both source panels preserved, unsafe cavities/landings rejected). Reset each <see cref="Execute"/>.
        /// </summary>
        public List<StackedSlabInterface> StackedSlabInterfaces { get; private set; } = new List<StackedSlabInterface>();

        /// <summary>Step 2: after the resolve, re-sew the resolved faces at an expanded tolerance to stitch the
        /// floor/wall slot gaps that survive the volume build, instead of patching them with fabricated faces.
        /// The sewn result is kept only when it strictly reduces the naked-edge count. Default true.</summary>
        public bool SewResidualGaps { get; set; } = true;

        /// <summary>Upper bound (metres) on the post-resolve sew tolerance - how wide a residual floor/wall slot
        /// the sew may bridge. Larger than the pre-build <c>SewingTolerance</c> (which only closes sub-cm gaps),
        /// but clamped (≤ 0.3 m) so unrelated near edges are not over-merged. Additionally capped below half the
        /// closest near-parallel gap by <see cref="SewSafetyFactor"/> (Phase 5d). Default 0.1 m.</summary>
        public double SewExpandTolerance { get; set; } = 0.1;

        /// <summary>
        /// Phase 5d: the fraction of the closest near-parallel gap the adaptive sew tolerance is capped at
        /// (<c>HealStage.SewV2</c>). The measured <see cref="MinPairSeparation"/> × this factor bounds the sew,
        /// so a global sew can never bridge more than half a genuine double-wall / cavity gap and fuse it. At the
        /// default 0.5 an 0.08 m double wall caps the sew at 0.04 m - it stays unsewable while an unrelated wider
        /// gap is closed (docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §F). Default 0.5.
        /// </summary>
        public double SewSafetyFactor { get; set; } = HealStage.DEFAULT_SewSafetyFactor;

        /// <summary>Step 2: after the resolve (and the sew pass), build a Face3D over each residual naked-boundary
        /// loop (air-panel candidate) so every space is fully enclosed. Default true. (Step 1 strips input holes
        /// outright.)</summary>
        public bool FillHoles { get; set; } = true;

        /// <summary>
        /// Phase 5b: after gap-fill patches and retained faces are assembled, run ONE signature-gated
        /// consolidation rebuild (<c>Create.Shells</c> over resolved + patches + retained) instead of appending
        /// them unimprinted - the kernel then mutually imprints and trims them into the cell complex. The
        /// rebuilt faces are adopted only when they do not regress the closure (cells not reduced, naked not
        /// increased vs the appended set); otherwise the appended set is kept with a Warning. Default true; set
        /// false to keep the pre-5b append-unimprinted behaviour (docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §H).
        /// </summary>
        public bool ConsolidateRebuild { get; set; } = true;

        /// <summary>Angle within which a panel's normal counts as horizontal, so the panel is "vertical" (a wall).</summary>
        public double VerticalAngleTolerance { get; set; } = 20 * (System.Math.PI / 180);

        /// <summary>
        /// Max perpendicular offset (metres) at which two consecutive segments of one vertical wall run -
        /// abutting/overlapping along the run, heights overlapping - are aligned onto a single plane. Closes
        /// the small Y-jog where an imported side wall steps from one segment to the next. Kept below the
        /// gap between genuinely separate parallel walls (e.g. adjacent rooms) so those are not merged.
        /// Default 0.3 m; raise to align larger jogs, set to 0 to disable colinear alignment.
        /// </summary>
        public double AlignColinearOffset { get; set; } = 0.3;

        /// <summary>
        /// The OPTIONAL explicit double-wall gap (metres): after the snap fixed point, chains of near-parallel,
        /// in-plane-overlapping vertical walls whose neighbouring planes sit within this gap are consolidated
        /// onto each chain's dominant (largest-area) plane in one deterministic pass
        /// (<see cref="ConsolidateWallStacks"/>). This is the lever for the two merges the weighted snap cannot
        /// perform: (1) the residue planes a multi-wall stack leaves behind when the pairwise midpoint cascade
        /// freezes (each pairwise merge marks its panels <c>Snapped</c>, so a third wall can never pull them
        /// further - observed as the 0.055 m / 0.139 m sliver cells on <c>whole-level-towers.sam</c>), and
        /// (2) an anti-parallel pair wider than the <see cref="OPPOSED_PARTITION_MAX_SEPARATION"/> void guard
        /// that the USER declares a modeling artifact, not a real shaft (the towers' 0.345 m tower-face /
        /// block-wall gap). <b>Default 0 = off</b> - the solver is byte-identical unless a caller opts in;
        /// the void guard and opposed-partition ceilings are untouched either way. Raise deliberately: gaps up
        /// to this width are treated as one wall, so a REAL corridor/shaft narrower than the value will be
        /// closed too.
        /// </summary>
        public double DoubleWallGap { get; set; } = 0.0;

        /// <summary>
        /// Per-panel consolidation ranges (metres), index-aligned with the input <c>face3Ds</c>. When set,
        /// each panel participates in <see cref="ConsolidateWallStacks"/> at its own range — a stamped
        /// <c>SolverParameter.BucketSize</c> doubles as that panel's consolidation range. Padded to
        /// <c>face3Ds.Count</c> with 0 (no per-panel override) when shorter. Works alongside
        /// <see cref="DoubleWallGap"/>: the effective pair gap is <c>max(ConsolidationRange, DoubleWallGap
        /// for walls)</c>. Caps only participate when stamped (non-zero range).
        /// </summary>
        public List<double> ConsolidationRanges { get; set; }

        /// <summary>
        /// What was proved about each input panel's source element (index-aligned with the input <c>face3Ds</c>; an entry may be null,
        /// and a shorter or null list means no evidence for the rest). Supplied by the analytical adapter, which accepts a panel's
        /// <c>SourceEvidence</c> only when it still describes the panel. With evidence on both panels of an anti-parallel pair, Stage A
        /// lifts its wall-thickness void guard for a pair whose clipped common region is proved to be in contact
        /// (<see cref="ContactVoidGuard"/>). Default null: today's behaviour. Only the first Stage A reads it; the panels of every later
        /// stage are registered without evidence.
        /// </summary>
        public List<ContactEvidence> ContactEvidences { get; set; }

        /// <summary>
        /// Max perpendicular offset (metres) within which the floor/roof caps of one level are normalized
        /// onto a single plane. After the bucket snap, near-parallel caps whose planes lie within this band
        /// of one another are all projected onto the dominant (largest-area) cap's plane - the "level plane".
        /// This collapses the small plane differences left when several separately-imported floor/roof tiles
        /// covering one space were merged at slightly different tilts/elevations; those differences otherwise
        /// stop the native kernel closing the cell. Floors and roofs separate automatically (a floor and the
        /// roof above are parallel but far more than this offset apart). Default 0.3 m; set to 0 to disable.
        /// </summary>
        public double NormalizeCapOffset { get; set; } = 0.3;

        internal System.Func<List<Face3D>, double, List<Face3D>> CoplanarUnion { get; set; }

        /// <summary>
        /// P2 (docs/CONTROLLED_WORKFLOW_PLAN.md §4): the OPTIONAL level-group merge band (metres) that merges the
        /// several near-coplanar slab-skin datums a single physical floor was imported as (e.g. the fixture's
        /// 12.240 m and 12.436 m frames) onto ONE storey datum for cap normalization. Distinct from the raw
        /// <see cref="LevelFrame.Cluster"/> band (a pinned 0.15 m, UNCHANGED): this is a wider grouping ON TOP of
        /// the frames (<see cref="LevelFrame.GroupFrames"/>). <b>Default 0 = off</b> (groups ≡ frames), so the
        /// solver is byte-identical to before P2 unless a caller opts in. Set to e.g. 0.21 to merge the 0.196 m /
        /// 0.183 m slab-skin gaps of the controlled fixture (5 raw frames -> 3 level groups).
        /// </summary>
        public double BucketBetweenLevels { get; set; } = 0.0;

        /// <summary>
        /// P2 (docs/CONTROLLED_WORKFLOW_PLAN.md §2): condition-only mode for the exact Clean -> Extend handoff.
        /// When true, the supplied faces are treated as the EXACT Stage A clean result - the managed Snap stage
        /// (strip/opposed-collapse/bucket-snap/normalize/merge) is SKIPPED, an identity source map is built, the
        /// stamped BucketSize/Weight/MaxExtend are reused as-is, the level frames/groups are clustered for
        /// REPORTING ONLY (no normalization), and conditioning (<see cref="ConditionStage"/>) runs directly - so
        /// a <c>Extend3D(Clean3D(panels))</c> chain does not clean twice. A coded CLEAN-SKIPPED diagnostic
        /// records that Stage A was bypassed. <b>Default false = off</b>, byte-identical to the legacy double-clean
        /// path. Only meaningful on the condition passes (<see cref="StopAfterExtend"/>); a full Solve still
        /// raw-first-then-managed resolves.
        /// </summary>
        public bool InputAlreadyClean { get; set; } = false;

        /// <summary>
        /// The faces of the Air panels supplied with the input. A floor/roof loop always stays open where one of these lies on that
        /// level and covers it; <see cref="CloseGapsUpTo"/> decides about the rest. The faces take no other part in the solve.
        /// Null (default) declares no opening.
        /// </summary>
        public List<Face3D> OpeningFace3Ds { get; set; }

        /// <summary>
        /// The widest floor/roof opening (m) without an Air panel that is closed before the caps grow, each with a Warning. The width
        /// is the diameter of the largest circle that fits inside the opening. 0 keeps every such opening, also with a Warning. The
        /// default, positive infinity, closes them all: the behaviour before this property existed.
        /// </summary>
        public double CloseGapsUpTo { get; set; } = CapOpenings.NoLimit;

        /// <summary>The up axis that tells a floor or roof opening from a window when the panels are cleaned; null uses <see cref="Up"/>.
        /// For a clean that must not set <see cref="Up"/>, which also changes how walls snap.</summary>
        internal Vector3D OpeningUp { get; set; }

        /// <summary>Also extend walls up to a sloped roof above (not just horizontal floor caps), so the kernel
        /// can cut them at the pitch and enclose the under-roof space. Default true.</summary>
        public bool ExtendToRoofs { get; set; } = true;

        /// <summary>The registered panels after the managed snap stage. Carries source mapping.</summary>
        public List<SnappedPanel> SnappedPanels { get; private set; } = new List<SnappedPanel>();

        /// <summary>Per-operation observability for the managed conditioning passes (E3,
        /// docs/EXTEND3D_ROBUST_HANDOVER.md): one <see cref="ExtendRecord"/> per applied extend/fill
        /// mutation (which panel, which edge, from where to where, toward what target). Populated only on
        /// the managed path (empty when the raw solve is adopted, and on <c>StopAfterClean</c>). Points are
        /// in the world frame. Recording only - the geometry is byte-identical to a run without it.</summary>
        public IReadOnlyList<ExtendRecord> ExtendRecords { get; private set; } = new List<ExtendRecord>();

        /// <summary>The resolved faces. After native resolve these are split/merged; otherwise the snapped faces.</summary>
        public List<Face3D> ResolvedFace3Ds { get; private set; } = new List<Face3D>();

        /// <summary>Locations of naked (free) boundary edges reported by the native validator.</summary>
        public List<Point3D> NakedEdgePoint3Ds { get; private set; } = new List<Point3D>();

        /// <summary>True when the native OCCT kernel ran the resolve stage; false for a managed-only result.</summary>
        public bool NativeResolved { get; private set; }

        /// <summary>
        /// True when the raw-first (L0) attempt was adopted (<see cref="TryRawResolve"/> returned true) -
        /// i.e. the managed clean/extend/resolve pipeline below never ran. False when the managed pipeline
        /// produced the adopted result (raw rejected, or <see cref="ForceManagedPipeline"/>/<see cref="StopAfterClean"/>/
        /// <see cref="StopAfterExtend"/> skipped the raw attempt). Additive (Phase 8): lets a caller report
        /// which path was adopted without re-deriving it from diagnostic message text.
        /// </summary>
        public bool RawAdopted { get; private set; }

        /// <summary>Number of closed cells (rooms/levels) the native MakerVolume formed. 1 = single space; 0 = none.</summary>
        public int ResolvedCellCount { get; private set; }

        /// <summary>
        /// Per-cell metadata (index, volume, centre, boundary shell) for the ADOPTED resolve (Phase 7a).
        /// Captured at the exact point <see cref="Signature"/> is produced on both paths (raw:
        /// <see cref="TryRawResolve"/>; managed: <see cref="FinalizeAndValidate"/>), so
        /// <see cref="ClosureSignature3D.CellCount"/>/<see cref="ClosureSignature3D.CellVolumes"/> and this
        /// list always agree. Reuses cell metadata the native decode already exposes - no new native ABI.
        /// Reset (empty) at the start of each <see cref="Execute"/> call.
        /// </summary>
        public IReadOnlyList<SolverCell> Cells { get; private set; } = new List<SolverCell>();

        /// <summary>Identifies this solve (a fresh GUID per <see cref="Execute"/> call). Stamped onto
        /// <see cref="ResolvedCellComplex.SolveId"/> so a downstream consumer can prove a panel set came from
        /// THIS solve before consuming the complex directly (P3 roster gate).</summary>
        public System.Guid SolveId { get; private set; }

        /// <summary>
        /// The cell complex the solver ADOPTED, as a first-class pure-managed product (Phase P2). Projected
        /// once from the same native decode that produced <see cref="Cells"/>/<see cref="Signature"/>, before
        /// that result is disposed - so it carries no native lifetime. Null when no cell complex was adopted
        /// (native unavailable, no result, or a Stop-after-clean/extend pass that never resolves). Additive:
        /// capturing it changes no adopted geometry, cell count, or signature.
        /// </summary>
        public ResolvedCellComplex ResolvedCellComplex { get; private set; }

        /// <summary>Step 1 output: clean single panels - external shape only, within-bucket parallels snapped
        /// onto one backer, contained/overlapping coplanar faces merged. The input to Step 2 (fill/extend).</summary>
        public List<Face3D> CleanFace3Ds { get; private set; } = new List<Face3D>();

        /// <summary>
        /// The level datums (Phase 6a <see cref="LevelFrame"/>) clustered from the managed clean bucket's caps
        /// (<see cref="SnapStage.Clean"/>), captured for reporting (Phase 8). Empty when <see cref="RawAdopted"/>
        /// is true (the raw path never clusters caps into frames - see <see cref="RawAttemptSignature"/>) or
        /// when no cap formed a frame (the legacy world-frame fallback ran instead). Read-only capture of data
        /// the managed pipeline already computes; does not change any solver geometry or algorithm.
        /// </summary>
        public IReadOnlyList<LevelFrame> LevelFrames { get; private set; } = new List<LevelFrame>();

        /// <summary>
        /// The level GROUPS (P2, docs/CONTROLLED_WORKFLOW_PLAN.md §4.1) the managed clean bucket merged its
        /// <see cref="LevelFrames"/> into over <see cref="BucketBetweenLevels"/> - the storey datums caps
        /// normalize onto. With the default <see cref="BucketBetweenLevels"/> = 0 this is the identity of
        /// <see cref="LevelFrames"/> (one group per frame). Empty when <see cref="RawAdopted"/> is true (the raw
        /// path never clusters caps) or when no cap formed a frame. Read-only reporting capture.
        /// </summary>
        public IReadOnlyList<LevelGroup> LevelGroups { get; private set; } = new List<LevelGroup>();

        /// <summary>
        /// Per-decision observability for the managed clean bucket (P2, docs/CONTROLLED_WORKFLOW_PLAN.md §4.4):
        /// one <see cref="CleanRecord"/> per applied Stage A mutation (opposed collapse, bucket snap, cap
        /// normalization, coplanar merge, drop), captured at the REAL mutation site. Populated only on the managed
        /// path (empty when the raw solve is adopted, and on <see cref="InputAlreadyClean"/> where Stage A is
        /// skipped). Recording only - a null recorder is byte-identical to the geometry.
        /// </summary>
        public IReadOnlyList<CleanRecord> CleanRecords { get; private set; } = new List<CleanRecord>();

        /// <summary>The face set fed to the native MakerVolume - after the clean bucket, fill, extend and the
        /// coplanar pre-merge ("after bucket merge"). Exposed for visual debugging of the pre-resolve state.</summary>
        public List<Face3D> BucketMergedFace3Ds { get; private set; } = new List<Face3D>();

        /// <summary>New faces created to close holes (internal openings) in the input panels. These are the
        /// air-panel candidates: the analytical wrapper turns them into <c>PanelType.Air</c> panels.</summary>
        public List<Face3D> HoleFillFace3Ds { get; private set; } = new List<Face3D>();

        /// <summary>
        /// Plan-closure diagnostic, measured on the walls AFTER the managed extend/fill but BEFORE the native
        /// resolve: the locations of wall-foot endpoints that no other wall meets in plan (XY). A naked end
        /// here means the wall loop is still open at that corner, so floors/roofs cannot fill into a closed
        /// polysurface. Empty means every wall end is met by another wall (the loops close). These are the
        /// spots to upgrade extend or bucket size. See also <see cref="OpenWallFace3Ds"/>.
        /// </summary>
        public List<Point3D> OpenWallEndPoint3Ds { get; private set; } = new List<Point3D>();

        /// <summary>The wall faces that still have at least one open (naked-in-plan) end after the managed
        /// extend/fill - the panels to upgrade (raise MaxExtend / bucket) so their loop closes.</summary>
        public List<Face3D> OpenWallFace3Ds { get; private set; } = new List<Face3D>();

        /// <summary>How close (in plan) another wall foot must come to a wall end for that end to count as
        /// "met" (closed). Above the extend overshoot so a wall extended up to its neighbour reads as
        /// connected; tight enough to flag a real gap. Default 0.1 m.</summary>
        public double ConnectionTolerance { get; set; } = 0.1;

        /// <summary>
        /// The building/level "up" axis. The Step-2 extend logic (walls vertical, caps above/below, plan =
        /// XY) is expressed in world Z; when a whole level is tilted - its floors/roofs (and the walls that
        /// run across the slope) are not aligned with world Z - that logic must run in the level's own frame.
        /// Setting <see cref="Up"/> to the level normal makes Step 2 rotate the clean faces so this axis maps
        /// to world Z, extend there, then rotate back. Null or world Z = no rotation (the ordinary case).
        /// When the caps of the model share a direction within <see cref="VerticalAngleTolerance"/> of world Z
        /// (<see cref="LevelFrame.ModelUp"/>), that direction is used, exactly, for Step 1 as well: both steps read storeys,
        /// wall feet and plan in world axes, so a tilted model is conditioned standing upright and gives the same result as
        /// the upright one. The native resolve is unaffected.
        /// </summary>
        public Vector3D Up { get; set; }

        /// <summary>The up direction read from the caps of the model (<see cref="LevelFrame.ModelUp"/>), or null when the model
        /// stands upright, tilts too far for its caps to be told from its walls, or the caller's <see cref="Up"/> says otherwise.</summary>
        private Vector3D LevelUp()
        {
            if (Up != null && Up.Length > ToleranceDistance && System.Math.Abs(Up.Unit.Z) < System.Math.Cos(VerticalAngleTolerance))
            {
                return LevelFrame.ModelUp(face3Ds, Up, VerticalAngleTolerance);
            }

            Vector3D result = LevelFrame.ModelUp(face3Ds, VerticalAngleTolerance);
            if (result == null || Up == null || Up.Length <= ToleranceDistance)
            {
                return result;
            }

            Vector3D up = Up.Unit;
            // A caller's Up is a mean of floor normals: a ramp among the floors turns it by a few degrees.
            return up.Z < 0 ? null : result.SmallestAngle(up) <= ToleranceAngle || up.SmallestAngle(new Vector3D(0, 0, 1)) <= ToleranceAngle ? result : null;
        }

        /// <summary>The record of <paramref name="evidence"/> moved by a rigid motion.</summary>
        private static ContactEvidence Moved(ContactEvidence evidence, Transform3D transform3D)
        {
            return evidence?.Plane == null
                ? evidence
                : new ContactEvidence(evidence.Plane.Transform(transform3D), evidence.GuaranteedThickness, evidence.Support, evidence.Origin, evidence.RegionIntersection);
        }

        /// <summary>Moves the clean faces, the level frames and the level groups of <paramref name="result"/> by a rigid motion.</summary>
        private static void Move(SnapStage.Result result, Transform3D transform3D)
        {
            for (int i = 0; i < result.CleanFace3Ds.Count; i++)
            {
                result.CleanFace3Ds[i] = result.CleanFace3Ds[i].Transform(transform3D);
            }

            List<LevelFrame> frames = result.LevelFrames?.Select(x => x.Moved(transform3D)).ToList() ?? new List<LevelFrame>();
            result.LevelGroups = result.LevelGroups?.Select(x => x.Moved(new LevelFrame(x.Normal, x.Origin).Moved(transform3D))).ToList() ?? new List<LevelGroup>();
            result.LevelFrames = frames;
        }

        public Panel3DSnapSolver(
            IEnumerable<Face3D> face3Ds,
            IEnumerable<double> bucketSizes = null,
            IEnumerable<double> weights = null,
            IEnumerable<double> maxExtensions = null)
        {
            this.face3Ds = face3Ds == null ? new List<Face3D>() : face3Ds.ToList();
            this.bucketSizes = bucketSizes?.ToList();
            this.weights = weights?.ToList();
            this.maxExtensions = maxExtensions?.ToList();
        }

        /// <summary>The closed cells of the input as drawn, null until a raw build ran for this solve.</summary>
        private List<SolverCell> drawnCells;

        /// <summary>Stage A of this solve and its options, for the questions about the input as drawn; null unless the managed route ran.</summary>
        private SnapStage.Result managedSnapResult;
        private OcctBuildOptions managedOptions;

        public void Execute(OcctBuildOptions options = null)
        {
            SnappedPanels = new List<SnappedPanel>();
            CleanFace3Ds = new List<Face3D>();
            ResolvedFace3Ds = new List<Face3D>();
            NakedEdgePoint3Ds = new List<Point3D>();
            HoleFillFace3Ds = new List<Face3D>();
            BucketMergedFace3Ds = new List<Face3D>();
            OpenWallEndPoint3Ds = new List<Point3D>();
            OpenWallFace3Ds = new List<Face3D>();
            NativeResolved = false;
            RawAdopted = false;
            ResolvedCellCount = 0;
            Cells = new List<SolverCell>();
            LevelFrames = new List<LevelFrame>();
            LevelGroups = new List<LevelGroup>();
            CleanRecords = new List<CleanRecord>();
            ExtendRecords = new List<ExtendRecord>();
            Diagnostics = new SolverDiagnostics();
            Signature = null;
            RawAttemptSignature = null;
            StackedSlabInterfaces = new List<StackedSlabInterface>();
            NakedWires = new List<OcctNakedWire>();
            ResolveHistorySourceMap = null;
            ResolvedCellComplex = null;
            SolveId = System.Guid.NewGuid();
            drawnCells = null;
            managedSnapResult = null;
            managedOptions = null;

            if (face3Ds == null || face3Ds.Count == 0)
            {
                return;
            }

            // ---- Raw-first ----
            // A well-modelled export resolves directly through the kernel; the managed clean+extend below is
            // built to REPAIR gappy exports and only degrades an already-watertight solve (it merges/normalizes
            // caps and extends walls, which on good input loses room separations). Hand the kernel the raw input
            // faces first and keep that result when it is watertight (no naked edges); only fall through to the
            // managed pipeline when the raw solve leaves gaps. Skipped for the diagnostic StopAfter* modes, which
            // exist to inspect the managed clean/extend geometry itself.
            if (!ForceManagedPipeline && !StopAfterClean && !StopAfterExtend && TryRawResolve(options))
            {
                RawAdopted = true;
                DetectStackedSlabInterfaces(); // Phase 6d: observational - detect/verify/diagnose, no geometry change
                return;
            }

            List<double> bucketSizes_Adjusted = AdjustListLength(bucketSizes, face3Ds.Count, DEFAULT_BucketSize);
            List<double> weights_Adjusted = AdjustListLength(weights, face3Ds.Count, DEFAULT_Weight);
            List<double> maxExtensions_Adjusted = AdjustListLength(maxExtensions, face3Ds.Count, DEFAULT_MaxExtension);
            List<double> consolidationRanges_Adjusted = AdjustListLength(ConsolidationRanges, face3Ds.Count, 0.0);

            // The clean and extend steps read storeys, wall feet and plan in world axes: a tilted model is conditioned standing
            // upright and turned back, so that its tilt does not decide anything (SAM-BIM/SAM_OCCT#93).
            Vector3D levelUp = LevelUp();
            Transform3D toUpright = LevelFrame.Upright(levelUp);
            Transform3D fromUpright = null;
            if (toUpright != null)
            {
                fromUpright = new Transform3D(toUpright);
                fromUpright.Inverse();
            }

            List<Face3D> inputFace3Ds = toUpright == null ? face3Ds : face3Ds.Select(x => x?.Transform(toUpright)).ToList();
            SnappedPanels = Register(inputFace3Ds, bucketSizes_Adjusted, weights_Adjusted, maxExtensions_Adjusted, consolidationRanges_Adjusted,
                toUpright == null ? ContactEvidences : ContactEvidences?.Select(x => Moved(x, toUpright)).ToList());

            ToleranceBudget tolerances = new ToleranceBudget
            {
                Angle = ToleranceAngle,
                ArcAngle = ToleranceArcAngle,
                Distance = ToleranceDistance,
                VerticalAngle = VerticalAngleTolerance
            };

            // ---- Stage A: SNAP (managed, native-free) ----
            // Strip holes -> collapse opposed partitions -> bucket-snap -> normalize caps -> merge coplanar.
            // SnapStage additionally attributes each clean face to the source panels that merged into it, so
            // its MaxExtend is carried by source identity (snapResult.CleanMaxExtensions), not list position -
            // the fix for the positional-MaxExtend bug in the pre-Phase-2 re-Register below.
            //
            // P2 (§2): InputAlreadyClean SKIPS Stage A entirely - the supplied faces are treated as the exact
            // clean result (identity source map, stamped parameters reused, frames/groups clustered for reporting
            // only), so a Extend3D(Clean3D(panels)) chain does not clean twice. Byte-identical to the legacy
            // double-clean path when false (the default).
            SourceMap snapSourceMap = new SourceMap();
            List<CleanRecord> cleanRecordSink = new List<CleanRecord>();
            SolverDiagnostics snapDiagnostics = toUpright == null ? Diagnostics : new SolverDiagnostics();
            // The Air panels follow the panels into the upright frame, where a floor or roof is told from a wall by world Z.
            CapOpenings cleanOpenings = new CapOpenings(toUpright == null ? OpeningFace3Ds : OpeningFace3Ds?.ConvertAll(x => x?.Transform(toUpright)),
                BucketBetweenLevels, CloseGapsUpTo, fromUpright, toUpright == null ? OpeningUp : null);
            SnapStage.Result snapResult = InputAlreadyClean
                ? BuildConditionOnlyResult(SnappedPanels, maxExtensions_Adjusted, snapSourceMap)
                : SnapStage.Clean(SnappedPanels, tolerances, AlignColinearOffset, NormalizeCapOffset, snapDiagnostics, snapSourceMap, BucketBetweenLevels, cleanRecordSink, DoubleWallGap, CoplanarUnion, toUpright == null ? Up : null, cleanOpenings);
            List<Face3D> uprightFace3Ds = snapResult.CleanFace3Ds.ToList();
            if (toUpright != null)
            {
                Move(snapResult, fromUpright);
                foreach (SolverDiagnostic diagnostic in snapDiagnostics.All)
                {
                    Diagnostics.Add(new SolverDiagnostic(diagnostic.Stage, diagnostic.Code, diagnostic.Severity, diagnostic.Message,
                        diagnostic.Point3Ds?.Select(x => x?.Transform(fromUpright)), diagnostic.Face3D?.Transform(fromUpright), diagnostic.ToleranceUsed, diagnostic.ElapsedMs));
                }
            }

            CleanFace3Ds = snapResult.CleanFace3Ds;
            LevelFrames = snapResult.LevelFrames;
            LevelGroups = snapResult.LevelGroups;
            CleanRecords = cleanRecordSink;

            if (StopAfterClean)
            {
                ResolvedFace3Ds = CleanFace3Ds;
                SourceMap = snapSourceMap; // source -> clean face (exact: output == clean faces)
                return;
            }

            // ---- Stage B/C: condition + resolve ----
            // The conditioning logic is written for a world-Z-up building (walls vertical, caps above/below
            // in Z, plan = XY). When the whole level is tilted, rotate the clean faces into a canonical
            // Z-up frame (mapping the level Up axis onto world Z), run the conditioning there, then rotate the
            // result back. For the ordinary upright case (Up null or already Z) no rotation happens.
            //
            // TODO (Phase 6c deferral): the plan calls for running extend/fill PER LEVEL FRAME rather than in
            // this single global-Up frame. A prototype that clustered the caps into level frames and conditioned
            // each orientation group in its own frame was measured to regress the whole-level-tilted RAW golden
            // master (22 -> 8 cells): that fixture is ONE analytical level whose caps span two very different
            // tilts (~34° floors and ~56° roof faces), and splitting the conditioning across those orientations
            // severs the walls/caps that must meet between them. Per-frame extend/fill therefore needs a safer
            // design (condition in a dominant frame, and split ONLY across proven-separate storeys, never within
            // a single multi-orientation level) and is deferred to a later focused sub-phase. 6c lands the
            // frame-aware cap normalization (NormalizeCaps per LevelFrame) only, which preserves split-level
            // landings without touching this conditioning path. Raw golden masters stay byte-identical.
            Vector3D up = (Up == null || Up.Length <= ToleranceDistance) ? new Vector3D(0, 0, 1) : Up.Unit;
            if (up.Z < 0)
            {
                up = up.GetNegated(); // axis only: pick the +Z hemisphere so the tilt angle stays below 90 deg
            }

            Transform3D toCanonical = toUpright;
            Transform3D fromCanonical = fromUpright;
            double tiltAngle = up.SmallestAngle(new Vector3D(0, 0, 1));
            if (toUpright == null && tiltAngle > ToleranceAngle)
            {
                // The level plane (normal = up) at the world origin. GetOriginToPlane expresses a world
                // vector in that plane's frame, so it maps up -> world Z (and the level plane -> XY);
                // GetPlaneToOrigin is its inverse, rotating the extended result back.
                Plane levelPlane = new Plane(new Point3D(0, 0, 0), up);
                toCanonical = Transform3D.GetOriginToPlane(levelPlane);
                fromCanonical = Transform3D.GetPlaneToOrigin(levelPlane);
            }

            // Re-wrap the clean panels for conditioning. Weight/bucket are re-derived from geometry (defaults),
            // but the per-panel MaxExtend is now carried by SOURCE IDENTITY via SnapStage's attribution
            // (snapResult.CleanMaxExtensions, index-aligned to CleanFace3Ds) - so a wall the caller marked to
            // extend further keeps that reach even though Step 1 merged/reordered panels. The rotation preserves
            // order and validity, so the carried MaxExtend stays index-aligned. (Pre-Phase-2 this list was the
            // ORIGINAL input maxExtensions applied positionally, landing the wrong reach on the wrong panel.)
            List<Face3D> step2Face3Ds = toCanonical == null
                ? CleanFace3Ds
                : toUpright != null ? uprightFace3Ds : CleanFace3Ds.Select(x => x.Transform(toCanonical)).ToList();

            SnappedPanels = Register(
                step2Face3Ds,
                AdjustListLength(null, step2Face3Ds.Count, DEFAULT_BucketSize),
                AdjustListLength(null, step2Face3Ds.Count, DEFAULT_Weight),
                AdjustListLength(snapResult.CleanMaxExtensions, step2Face3Ds.Count, DEFAULT_MaxExtension),
                AdjustListLength(null, step2Face3Ds.Count, 0.0));

            // E3: collect one observability record per applied extend/fill mutation (recording only - the
            // geometry is byte-identical to a run with a null recorder).
            List<ExtendRecord> extendRecords = new List<ExtendRecord>();

            // Phase 1b: warn when the consolidation move distance may exceed the fill reach, so caps
            // displaced by consolidation might not be re-grown by the fill pass — the cap-drag (1a) fixes
            // this for caps on the same storey, but caps on a storey boundary also need the warning.
            if (DoubleWallGap > ToleranceDistance && FillMargin <= ToleranceDistance)
            {
                Diagnostics.Add(SolverStage.Snap, DiagnosticCode.ConsolidatedStack, OcctDiagnosticSeverity.Info,
                    string.Format("fillMargin_ ({0:0.###} m) is at or near tolerance while doubleWallGap_ ({1:0.###} m) is active: consolidated walls may move further than the fill pass can re-grow caps. Raise fillMargin_ to at least doubleWallGap_ to guarantee caps close across the vacated strip.",
                        FillMargin, DoubleWallGap));
            }

            // Residual cap-edge closure lineage (original sources per clean face, from Stage A's own attribution): only
            // when Stage A ran (not InputAlreadyClean), the original faces are in the frame of the conditioning and
            // growth is uniform. Everywhere else it stays null and Fill is unchanged.
            ResidualContactLineage residualContactLineage = null;
            if (!InputAlreadyClean && !DirectionalCapGrow && (toCanonical == null || toUpright != null)
                && snapResult.GeometricAttributionPerFace.Count == snapResult.SourceIndicesPerFace.Count)
            {
                double maxCapture = new[]
                {
                    AlignColinearOffset, DoubleWallGap,
                    bucketSizes_Adjusted.DefaultIfEmpty(0.0).Max(), consolidationRanges_Adjusted.DefaultIfEmpty(0.0).Max()
                }.Max();
                residualContactLineage = new ResidualContactLineage(
                    inputFace3Ds, snapResult.SourceIndicesPerFace, snapResult.GeometricAttributionPerFace,
                    System.Math.Max(BucketBetweenLevels, NormalizeCapOffset), maxCapture, ToleranceAngle);
            }

            ConditionStage.Condition(
                SnappedPanels,
                new ConditionStage.Settings
                {
                    ExtendWallsToWalls = ExtendWallsToWalls,
                    WallExtendOvershoot = WallExtendOvershoot,
                    ExtendToCaps = ExtendToCaps,
                    ExtendOvershoot = ExtendOvershoot,
                    RoofOvershoot = RoofOvershoot,
                    ExtendToRoofs = ExtendToRoofs,
                    FillCapsToWalls = FillCapsToWalls,
                    FillMargin = FillMargin,
                    FillOvershoot = FillOvershoot,
                    DirectionalCapGrow = DirectionalCapGrow,
                    LevelTravel = BucketBetweenLevels,
                    ResidualContactLineage = residualContactLineage,
                    CapOpenings = new CapOpenings(toCanonical == null ? OpeningFace3Ds : OpeningFace3Ds?.ConvertAll(x => x?.Transform(toCanonical)), BucketBetweenLevels, CloseGapsUpTo, fromCanonical)
                },
                tolerances,
                extendRecords);

            if (residualContactLineage != null)
            {
                foreach (string message in residualContactLineage.Messages)
                {
                    Diagnostics.Add(SolverStage.Snap, DiagnosticCode.Gap, OcctDiagnosticSeverity.Info, message);
                }
            }

            // Plan-closure diagnostic: which wall ends are STILL open after conditioning? These are the panels
            // to upgrade (raise MaxExtend / bucket) before the floors/roofs can fill a closed polysurface.
            OpenWallEndPoint3Ds = OpenWallEnds(SnappedPanels, VerticalAngleTolerance, ConnectionTolerance, ToleranceDistance, out List<Face3D> openWallFace3Ds);
            OpenWallFace3Ds = openWallFace3Ds;

            List<Face3D> snappedFace3Ds = SnappedPanels.Select(x => x.Face3D).Where(x => x != null && x.IsValid()).ToList();

            // Back to the world frame: conditioning ran in the canonical Z-up frame, so rotate the conditioned
            // faces and the plan-closure diagnostics back to where the input lives before resolving/output.
            if (fromCanonical != null)
            {
                snappedFace3Ds = snappedFace3Ds.Select(x => x.Transform(fromCanonical)).Where(x => x != null && x.IsValid()).ToList();
                OpenWallEndPoint3Ds = OpenWallEndPoint3Ds?.Where(x => x != null).Select(x => x.Transform(fromCanonical)).ToList() ?? new List<Point3D>();
                OpenWallFace3Ds = OpenWallFace3Ds?.Where(x => x != null && x.IsValid()).Select(x => x.Transform(fromCanonical)).Where(x => x != null && x.IsValid()).ToList() ?? new List<Face3D>();

                // The extend records' preview points were captured in the canonical frame - rotate them too so
                // the moved-edge preview segments land where the world-frame geometry does.
                foreach (ExtendRecord extendRecord in extendRecords)
                {
                    extendRecord.From = extendRecord.From?.Transform(fromCanonical);
                    extendRecord.To = extendRecord.To?.Transform(fromCanonical);
                }
            }

            // E3 source attribution: the records carry CLEAN-face ordinals (Register stamps the clean ordinal
            // as each SnappedPanel's source index, and conditioning never merges panels). Map them back to the
            // ORIGINAL input source index via the snap stage's per-clean-face attribution, so the analytical
            // layer resolves the right source Guid even when Stage A merged/reordered faces (before this the
            // SAM_OCCT_EXTEND3D_PANEL line could name the wrong panel). Recording-only - geometry untouched.
            RemapExtendRecordSourceIndices(extendRecords, snapResult.SourceIndicesPerFace);

            ExtendRecords = extendRecords;
            ResolvedFace3Ds = snappedFace3Ds;

            // Stop before the native resolve: the split (MakerVolume trim) stays in Solve3D. The output here
            // is the filled caps + extended (overshooting) walls, for reviewing the pre-resolve geometry.
            if (StopAfterExtend)
            {
                SourceMap = ConditionedSourceMap(SnappedPanels, fromCanonical, snapResult.SourceIndicesPerFace, ResolvedFace3Ds.Count) ?? BuildResolvedSourceMap(ResolvedFace3Ds, face3Ds);
                return;
            }

            // Native RESOLVE (Stage B). Gap-fill is NOT run here any more (fillHoles: false): Phase 5b moves
            // it into FinalizeAndValidate so the FINAL naked count is measured AFTER patches/retains, not
            // before (the "pre-patch naked-count lie" §B/§H). The wires/naked points the resolve reports are
            // INTERMEDIATE diagnostics only - the outward truth is produced by FinalizeAndValidate.
            ResolveStage.Result resolveResult = ResolveStage.Resolve(snappedFace3Ds, options, ToleranceAngle, SewResidualGaps, SewExpandTolerance, SewSafetyFactor, false, Diagnostics);
            BucketMergedFace3Ds = resolveResult.BucketMergedFace3Ds;
            NativeResolved = resolveResult.NativeResolved;

            if (!resolveResult.NativeResolved)
            {
                // Native kernel unavailable (e.g. non-Windows agent): keep the managed snap result
                // (ResolvedFace3Ds already = snappedFace3Ds) and report a best-effort zero-cell signature.
                NakedWires = resolveResult.NakedWires ?? new List<OcctNakedWire>();
                ResolveHistorySourceMap = null;
                SourceMap = BuildResolvedSourceMap(ResolvedFace3Ds, face3Ds);
                Signature = new ClosureSignature3D(0, new List<double>(), NakedEdgePoint3Ds?.Count ?? 0, ResolvedFace3Ds?.Count ?? 0, DroppedSourceCount());
                return;
            }

            List<Face3D> resolvedFace3Ds = resolveResult.ResolvedFace3Ds ?? new List<Face3D>();

            // Base source map over the INTERMEDIATE resolved faces (pre-heal, pre-patch): exact via composed
            // native history when available, geometric fallback otherwise. FinalizeAndValidate carries this
            // forward across the consolidation rebuild, never discarding it (owner caution 2).
            SourceMap resolvedSourceMap;
            if (resolveResult.SourceMap != null)
            {
                SourceMap snappedToSource = BuildResolvedSourceMap(snappedFace3Ds, face3Ds);
                ResolveHistorySourceMap = snappedToSource.Compose(resolveResult.SourceMap);
                resolvedSourceMap = BackfillGeometric(CloneSourceMap(ResolveHistorySourceMap), resolvedFace3Ds, face3Ds);
            }
            else
            {
                ResolveHistorySourceMap = null;
                resolvedSourceMap = BuildResolvedSourceMap(resolvedFace3Ds, face3Ds);
            }

            // Stage C - HEAL (RetainDropped v2, Phase 5c): re-add the ORIGINAL CLEAN geometry (SnapStage
            // output) for every input source the native resolve DROPPED - detected map-side
            // (resolvedSourceMap.FacesOf(source) empty), not via a geometric nearest-source guess - behind
            // area/dedup safety filters, tagged for Provenance.DroppedRetained and diagnosed. The clean faces
            // (snapResult.CleanFace3Ds) and their per-face source indices are world-frame and index-aligned to
            // the resolved output, so IsRepresented dedups correctly. The imprint into the cell complex is the
            // consolidation rebuild's job (FinalizeAndValidate), not a raw append.
            HealStage.RetainDroppedResult retainResult = RetainDropped
                ? HealStage.RetainDroppedV2(resolvedFace3Ds, snapResult.CleanFace3Ds, snapResult.SourceIndicesPerFace, resolvedSourceMap, Diagnostics)
                : new HealStage.RetainDroppedResult();
            List<Face3D> retainedFace3Ds = retainResult.RetainedFace3Ds;

            // GapFill v2: patch the residual naked loops from the NATIVE ordered wires (the legacy managed
            // walk survives only as the pre-v4 fallback). Every loop outcome is diagnosed.
            List<Face3D> patchFace3Ds = FillHoles && resolveResult.ClosedDecodedCells == null
                ? BuildGapFillPatches(resolvedFace3Ds, resolveResult.NakedWires, resolveResult.NakedEdgePoint3Ds)
                : new List<Face3D>();

            // The single final-truth step: assemble resolved + patches + retained, run the signature-gated
            // consolidation rebuild, compose provenance, and produce the FINAL naked count / wires / cells /
            // signature (docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §H).
            FinalizeAndValidate(resolvedFace3Ds, patchFace3Ds, retainedFace3Ds, retainResult.RetainedSourceIndices, resolvedSourceMap,
                resolveResult, options);

            managedSnapResult = snapResult;
            managedOptions = options;

            DetectStackedSlabInterfaces(); // Phase 6d: observational - detect/verify/diagnose, no geometry change
        }

        /// <summary>
        /// The closed cells of the input as drawn, to compare with a managed result. They are the cells of the raw attempt;
        /// <see cref="ForceManagedPipeline"/> skips that attempt, so they are built on the first call. Empty when the raw attempt was
        /// adopted, because the result is then those cells.
        /// </summary>
        internal IReadOnlyList<SolverCell> GetDrawnCells()
        {
            if (managedSnapResult == null)
            {
                return new List<SolverCell>();
            }

            if (drawnCells == null)
            {
                OcctCellComplexResult result = null;
                try
                {
                    GeometryCreate.Shells(face3Ds.Where(x => x != null && x.IsValid()).ToList(), out result, RawOptions(managedOptions));
                    drawnCells = SolverCells(result);
                }
                finally
                {
                    result?.Dispose();
                }
            }

            return drawnCells;
        }

        /// <summary>What the capture settings of this solve say about a cell of <see cref="GetDrawnCells"/>.</summary>
        internal CaptureEvidence GetCaptureEvidence(SolverCell drawnCell)
        {
            if (managedSnapResult == null)
            {
                return CaptureEvidence.None;
            }

            // A clean face that no panel lies in got the nearest panel as its source. That is no evidence.
            List<bool> geometric = managedSnapResult.GeometricAttributionPerFace;
            List<List<int>> sources = managedSnapResult.SourceIndicesPerFace.Select((x, i) => i < geometric.Count && !geometric[i] ? null : x).ToList();
            return DrawnVolumeCapture.Evidence(drawnCell, face3Ds, AdjustListLength(bucketSizes, face3Ds.Count, DEFAULT_BucketSize), managedSnapResult.CleanFace3Ds, sources,
                RawOptions(managedOptions).EffectiveSewingTolerance + ToleranceDistance);
        }

        /// <summary>The options of the raw (L0) build: the same healing defaults as Resolve - sew sub-cm gaps and keep internal
        /// floors/partitions as shared cell faces (a zoned complex, not just the outer envelope).</summary>
        private static OcctBuildOptions RawOptions(OcctBuildOptions options)
        {
            return new OcctBuildOptions(options ?? new OcctBuildOptions
            {
                AvoidInternalShapes = false,
                SewBeforeBuild = true,
                SewingTolerance = 0.01
            })
            {
                PreserveFacesInRawSew = true
            };
        }

        /// <summary>A disposal-safe copy of the decoded cells (index, volume, centre, shell).</summary>
        private static List<SolverCell> SolverCells(OcctCellComplexResult result)
        {
            return result?.Cells == null ? new List<SolverCell>() : result.Cells.Select((x, idx) => new SolverCell(idx, x.Volume, x.Center, x.Shell)).ToList();
        }

        /// <summary>
        /// P2 (docs/CONTROLLED_WORKFLOW_PLAN.md §2): builds the condition-only <see cref="SnapStage.Result"/> for
        /// <see cref="InputAlreadyClean"/> WITHOUT running any Stage A snap/normalize/merge. The supplied panels
        /// are treated as the EXACT clean result: an identity clean-face-per-source mapping, the stamped MaxExtend
        /// reused verbatim, and the level frames/groups clustered for REPORTING ONLY (no cap normalization moves
        /// any geometry). Emits a coded CLEAN-SKIPPED diagnostic so the handoff is never silent. The conditioning
        /// (<see cref="ConditionStage"/>) then runs directly on these faces, exactly as it would on Stage A output.
        /// </summary>
        private SnapStage.Result BuildConditionOnlyResult(List<SnappedPanel> panels, List<double> maxExtensions, SourceMap sourceMap)
        {
            SnapStage.Result result = new SnapStage.Result { SnapIterationCount = 0 };

            for (int i = 0; i < panels.Count; i++)
            {
                SnappedPanel panel = panels[i];
                Face3D face3D = panel?.Face3D;
                if (face3D == null || !face3D.IsValid())
                {
                    continue; // an invalid supplied face is not "clean"; skip it rather than fabricate one
                }

                result.CleanFace3Ds.Add(face3D);
                result.CleanMaxExtensions.Add(maxExtensions != null && i < maxExtensions.Count ? maxExtensions[i] : DEFAULT_MaxExtension);
                result.SourceIndicesPerFace.Add(new List<int> { i });
                sourceMap?.Record(i, new FaceKey(result.CleanFace3Ds.Count - 1), Provenance.Snapped); // identity source map
            }

            // Level frames/groups clustered for REPORTING ONLY - no NormalizeCaps runs, so no geometry moves.
            List<LevelFrame> capFrames = LevelFrame.Cluster(
                panels.Where(x => x?.Face3D != null && x.Face3D.IsValid() && x.Plane != null && !x.IsVertical(VerticalAngleTolerance))
                    .Select(x => x.Face3D)
                    .ToList(),
                LevelFrame.DEFAULT_NormalConeTolerance,
                LevelFrame.DEFAULT_ElevationBand);
            result.LevelFrames = capFrames;
            result.LevelGroups = LevelFrame.GroupFrames(capFrames, BucketBetweenLevels, LevelFrame.DEFAULT_NormalConeTolerance, Diagnostics);

            Diagnostics.Add(SolverStage.Snap, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                string.Format("SAM_OCCT_CLEAN3D_SKIPPED: inputAlreadyClean=true - Stage A snap/normalize/merge skipped; {0} supplied panel(s) treated as the exact clean result (identity source map, stamped parameters reused, frames/groups clustered for reporting only).",
                    result.CleanFace3Ds.Count));

            return result;
        }

        /// <summary>
        /// The exact source -&gt; conditioned face map: conditioning grows panels but never merges or reorders them, so each output
        /// face keeps the sources Stage A attributed to its clean face. Null when the faces cannot be aligned with
        /// <paramref name="panels"/> (the caller then attributes geometrically).
        /// </summary>
        private static SourceMap ConditionedSourceMap(List<SnappedPanel> panels, Transform3D fromCanonical, List<List<int>> sourceIndicesPerCleanFace, int faceCount)
        {
            SourceMap result = new SourceMap();
            int ordinal = 0;
            foreach (SnappedPanel panel in panels)
            {
                // The filters the conditioned faces went through.
                if (panel.Face3D == null || !panel.Face3D.IsValid() || (fromCanonical != null && panel.Face3D.Transform(fromCanonical)?.IsValid() != true))
                {
                    continue;
                }

                int clean = panel.SourceIndices == null || panel.SourceIndices.Count == 0 ? -1 : panel.SourceIndices[0];
                List<int> sources = clean >= 0 && clean < sourceIndicesPerCleanFace.Count ? sourceIndicesPerCleanFace[clean] : null;
                if (sources == null || sources.Count == 0)
                {
                    return null;
                }

                result.RecordMerge(sources, new FaceKey(ordinal++), Provenance.Resolved);
            }

            return ordinal == faceCount ? result : null;
        }

        /// <summary>
        /// Phase 6d: detects the inter-storey stacked-slab interfaces in the input and verifies that both
        /// analytical source panels of each survive into the <see cref="SourceMap"/>. Purely observational -
        /// it records <see cref="StackedSlabInterfaces"/> and emits diagnostics (accepted interface / rejected
        /// cavity-or-landing / incomplete provenance) but changes NO geometry and NO source mapping, so every
        /// golden-master signature (raw and managed) is byte-identical to before it ran. The geometric merge of
        /// two congruent skins into one interface is already performed by the native sew (raw path) and
        /// <see cref="SnapOpposedPartitions"/> (managed path); this makes that handling explicit, frame-aware,
        /// and provenance-checked.
        /// </summary>
        private void DetectStackedSlabInterfaces()
        {
            StackedSlabInterfaces = StackedSlabInterfaceDetector.DetectStackedInterfaces(
                face3Ds,
                ToleranceAngle,
                StackedSlabInterfaceDetector.DEFAULT_MaxSlabSeparation,
                StackedSlabInterfaceDetector.DEFAULT_MinOverlapRatio,
                VerticalAngleTolerance,
                Diagnostics);

            StackedSlabInterfaceDetector.VerifyRepresented(StackedSlabInterfaces, SourceMap, Diagnostics);
        }

        /// <summary>
        /// Builds the residual-loop patch faces for the managed pipeline. Primary input: the native ordered
        /// naked <paramref name="nakedWires"/> (ABI v4) via <see cref="GapFill.FromNakedWires"/>. Falls back to
        /// the legacy managed loop-walk (<see cref="GapFill.NakedLoopFace3Ds"/>) ONLY when the wires are
        /// unavailable (a pre-v4 native) but naked points remain - emitting an Info diagnostic that the
        /// fallback ran (docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §G).
        /// </summary>
        private List<Face3D> BuildGapFillPatches(List<Face3D> resolvedFace3Ds, List<OcctNakedWire> nakedWires, List<Point3D> nakedPoint3Ds)
        {
            List<OcctNakedWire> wires = nakedWires ?? new List<OcctNakedWire>();
            if (wires.Count != 0)
            {
                return GapFill.FromNakedWires(wires, Diagnostics, ToleranceDistance).Patches;
            }

            if (nakedPoint3Ds != null && nakedPoint3Ds.Count != 0)
            {
                Diagnostics.Add(SolverStage.Heal, DiagnosticCode.NakedLoop, OcctDiagnosticSeverity.Info,
                    "GapFill: native naked wires unavailable; using the legacy managed loop-walk fallback.");
                return GapFill.NakedLoopFace3Ds(resolvedFace3Ds, nakedPoint3Ds, 0.01);
            }

            return new List<Face3D>();
        }

        /// <summary>
        /// The single final-truth step (Phase 5b, docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §H).
        /// Assembles <paramref name="resolvedFace3Ds"/> + <paramref name="patchFace3Ds"/> +
        /// <paramref name="retainedFace3Ds"/>; when either the patches or retained set is non-empty and
        /// <see cref="ConsolidateRebuild"/> is on, runs ONE <c>Create.Shells</c> consolidation rebuild
        /// (the direct build path, which captures ABI v4 history) and adopts its faces only when they do not
        /// regress the closure (cells &gt;= pre-rebuild cells AND naked &lt;= the appended set's naked) -
        /// otherwise keeps the appended (unimprinted) set with a Warning. Provenance is preserved: the
        /// pre-rebuild map is composed with the rebuild history (patch faces keep their GapFill identity via
        /// history), and geometric backfill runs ONLY for faces left unmapped - never overwriting a mapped
        /// entry. Ends with the ONE outward <c>Validate</c> that produces the reported naked count / wires,
        /// and the managed-path <see cref="Signature"/>.
        /// </summary>
        private void FinalizeAndValidate(
            List<Face3D> resolvedFace3Ds,
            List<Face3D> patchFace3Ds,
            List<Face3D> retainedFace3Ds,
            List<List<int>> retainedSourceIndices,
            SourceMap resolvedSourceMap,
            ResolveStage.Result resolveResult,
            OcctBuildOptions options)
        {
            OcctBuildOptions occtOptions = options != null ? new OcctBuildOptions(options) : new OcctBuildOptions
            {
                AvoidInternalShapes = false,
                SewBeforeBuild = true,
                SewingTolerance = 0.01
            };
            occtOptions.SkipTighterPartitionSew = true;

            int patchStart = resolvedFace3Ds.Count;
            int retainedStart = patchStart + patchFace3Ds.Count;

            // The appended (unimprinted) set: resolved, then patches, then retained - a fixed order the
            // pre-rebuild source map and the rebuild history are both keyed against.
            List<Face3D> appended = new List<Face3D>(resolvedFace3Ds);
            appended.AddRange(patchFace3Ds);
            appended.AddRange(retainedFace3Ds);

            // Pre-rebuild map over `appended`: resolved keep their attribution; patches are fabricated GapFill;
            // retained (Phase 5c) are recorded DroppedRetained against the exact dropped source(s) RetainDroppedV2
            // detected, so the retained wall keeps its source Guid through reconstruction (P4) rather than being
            // re-attributed geometrically.
            SourceMap preMap = CloneSourceMap(resolvedSourceMap);
            for (int i = 0; i < patchFace3Ds.Count; i++)
            {
                preMap.RecordFabricated(new FaceKey(patchStart + i), Provenance.GapFill);
            }

            RecordRetainedProvenance(preMap, retainedStart, retainedFace3Ds.Count, retainedSourceIndices);

            List<Face3D> finalFaces = appended;
            List<double> cellVolumes = new List<double>();
            List<SolverCell> solverCells = new List<SolverCell>();
            int cellCount = resolveResult.ResolvedCellCount;
            SourceMap finalMap = null;
            bool adoptedRebuild = false;
            // P2: the adopted complex, projected from whichever decode produces the final cells below
            // (the rebuild result if adopted, else the DecodeCellVolumes decode). Naked wires are stitched
            // in at the end, once the single outward Validate has measured them.
            ResolvedCellComplex managedComplex = null;

            bool reuseClosedDecode = resolveResult.ClosedDecodedCells != null && appended.Count == patchStart;
            bool tryRebuild = ConsolidateRebuild && (patchFace3Ds.Count + retainedFace3Ds.Count) > 0;

            // The APPENDED (unimprinted) set is the fallback kept if the consolidation rebuild is rejected, so
            // its OWN decoded cell/naked counts are the correct no-regress baseline - NOT the pre-append
            // resolveCellCount. That count is measured before patches/retained were appended
            // and is typically LOWER, which let a rebuild that DISSOLVED a separator (fewer cells than the
            // appended fallback = two rooms merged into one) still pass rebuiltCells >= resolveCellCount and be
            // wrongly adopted. Decode the appended set ONCE here (only when a rebuild is attempted) and reuse it
            // in the reject path below, so the reject path adds no second decode.
            int appendedNaked = 0;
            int appendedCells = resolveResult.ResolvedCellCount;
            List<double> appendedVolumes = new List<double>();
            List<SolverCell> appendedSolverCells = new List<SolverCell>();
            ResolvedCellComplex appendedComplex = null;
            if (tryRebuild)
            {
                appendedNaked = ResolveStage.NakedEdgeCount(appended, occtOptions);
                appendedVolumes = DecodeCellVolumes(appended, occtOptions, SolveId, out appendedCells, out appendedSolverCells, out appendedComplex);
            }

            if (tryRebuild)
            {
                // The DIRECT build path (SewBeforeBuild = false) - the only one that captures ABI v4 history,
                // so the rebuild's provenance can be composed onto the existing map.
                OcctBuildOptions rebuildOptions = new OcctBuildOptions(occtOptions)
                {
                    SewBeforeBuild = false,
                    AvoidInternalShapes = false
                };

                List<Shell> shells = GeometryCreate.Shells(appended, out OcctCellComplexResult rebuildResult, rebuildOptions);
                if (rebuildResult != null && rebuildResult.NativeAvailable)
                {
                    List<Face3D> rebuiltFaces = shells == null
                        ? new List<Face3D>()
                        : shells.Where(x => x != null).SelectMany(x => x.Face3Ds ?? new List<Face3D>()).Where(x => x != null && x.IsValid()).ToList();
                    int rebuiltCells = rebuildResult.Cells?.Count ?? 0;
                    List<double> rebuiltVolumes = rebuildResult.Cells == null ? new List<double>() : rebuildResult.Cells.Select(x => x.Volume).ToList();
                    // Phase 7a: the same per-cell snapshot, captured alongside rebuiltVolumes so it reflects
                    // exactly the cells the acceptance rule below measures.
                    List<SolverCell> rebuiltSolverCells = rebuildResult.Cells == null ? new List<SolverCell>() : rebuildResult.Cells.Select((x, idx) => new SolverCell(idx, x.Volume, x.Center, x.Shell)).ToList();
                    OcctHistory rebuildHistory = rebuildResult.History;
                    int rebuiltNaked = ResolveStage.NakedEdgeCount(rebuiltFaces, occtOptions);

                    // Accept iff the rebuild does not regress versus the appended-unimprinted fallback it would
                    // replace (§H / §I acceptance rule); baseline is the appended set's OWN counts.
                    // An appended set that no longer decodes to the resolved rooms, or that adds input faces which bound none of
                    // its rooms, is no fallback its free-edge count could defend; the rebuild is then measured against the rooms.
                    int resolvedCells = resolveResult.ClosedDecodedCells?.Count ?? resolveResult.ResolvedCellCount;
                    double closureTolerance = System.Math.Max(occtOptions.Tolerance, occtOptions.FuzzyTolerance);
                    bool rebuiltClosed = rebuildResult.Success && rebuildResult.Cells != null
                        && rebuildResult.Cells.All(x => x.Shell != null && x.Shell.IsClosed(closureTolerance));
                    // Rooms already resolved closed are never given up for a rebuild that has fewer.
                    if ((resolveResult.ClosedDecodedCells == null || rebuiltCells >= resolvedCells)
                        && (AcceptConsolidationRebuild(rebuiltFaces.Count, rebuiltCells, rebuiltNaked, appendedCells, appendedNaked)
                        || AcceptRebuildOfLossySet(rebuiltFaces.Count, rebuiltCells, rebuiltClosed, appendedCells, resolvedCells)
                        || (rebuiltCells >= appendedCells && AnyLoose(retainedFace3Ds, appendedSolverCells, occtOptions)
                            && AcceptRebuildOfLossySet(rebuiltFaces.Count, rebuiltCells, rebuiltClosed, 0, resolvedCells))))
                    {
                        finalFaces = rebuiltFaces;
                        cellCount = rebuiltCells;
                        cellVolumes = rebuiltVolumes;
                        solverCells = rebuiltSolverCells;
                        finalMap = ComposeRebuildMap(preMap, rebuildHistory, patchStart, patchFace3Ds.Count, retainedStart, retainedFace3Ds.Count, retainedSourceIndices, rebuiltFaces);
                        adoptedRebuild = true;
                        managedComplex = ResolvedCellComplex.Project(rebuildResult, null, SolveId); // this decode is the adopted one
                        RefineRebuiltSources(finalMap, rebuiltFaces, managedComplex, rebuiltSolverCells, occtOptions.Tolerance);
                        Diagnostics.Add(SolverStage.Heal, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                            string.Format("Consolidation rebuild adopted: {0} cell(s), {1} naked edge(s) (appended alternative had {2}).", rebuiltCells, rebuiltNaked, appendedNaked));
                        finalFaces = PublishLeftOut(rebuiltFaces, rebuiltSolverCells, retainedFace3Ds, retainedSourceIndices, finalMap, occtOptions);
                    }
                    else
                    {
                        Diagnostics.Add(SolverStage.Heal, DiagnosticCode.RejectedSew, OcctDiagnosticSeverity.Warning,
                            string.Format("Consolidation rebuild regressed (cells {0} vs appended {1}; naked {2} vs appended {3}); patches/retained appended unimprinted.", rebuiltCells, appendedCells, rebuiltNaked, appendedNaked));
                    }
                }

                rebuildResult?.Dispose();
            }

            if (!adoptedRebuild)
            {
                // Keep the appended set. Attribute it geometrically, then re-assert the explicit GapFill mark
                // on the patch faces (so they still surface as air, not solids) and the DroppedRetained mark on
                // the retained faces (so they stay identifiable as recovered dropped geometry) downstream.
                finalMap = BuildResolvedSourceMap(appended, face3Ds, resolveResult.PartitionOwners, patchStart, occtOptions.Tolerance);
                for (int i = 0; i < patchFace3Ds.Count; i++)
                {
                    finalMap.RecordFabricated(new FaceKey(patchStart + i), Provenance.GapFill);
                }

                RecordRetainedProvenance(finalMap, retainedStart, retainedFace3Ds.Count, retainedSourceIndices);

                if (tryRebuild && resolveResult.ClosedDecodedCells != null && patchFace3Ds.Count == 0
                    && LosesClosedRooms(resolveResult.ClosedDecodedCells.ConvertAll(cell => cell.Volume), appendedVolumes))
                {
                    // #95: the closed rooms were kept and only dropped input faces were appended. A decode that lets
                    // those loose faces cost rooms is not the room set: report the closed decode, as the raw route
                    // does for its retained faces (they follow the cell faces and are not part of the complex).
                    solverCells = resolveResult.ClosedDecodedCells;
                    cellCount = solverCells.Count;
                    cellVolumes = solverCells.Select(cell => cell.Volume).ToList();
                    ResolvedCellComplex decoded = resolveResult.ClosedDecodedComplex;
                    managedComplex = new ResolvedCellComplex(SolveId, decoded.Cells, decoded.Faces, decoded.Adjacencies,
                        decoded.NakedWires, decoded.TopologyKeyZeroFaceCount);
                    Diagnostics.Add(SolverStage.Heal, DiagnosticCode.RejectedSew, OcctDiagnosticSeverity.Warning,
                        appendedCells < cellCount
                            ? string.Format("The retained input faces reduced the decoded rooms from {0} to {1}; the {0} closed rooms are reported and the retained faces are kept as separate faces.",
                                cellCount, appendedCells)
                            : string.Format("The retained input faces changed the volumes of the {0} decoded rooms; the {0} closed rooms are reported and the retained faces are kept as separate faces.",
                                cellCount));
                }
                else if (tryRebuild)
                {
                    // Reuse the up-front appended decode - the fallback geometry is exactly `appended`,
                    // already decoded for the acceptance baseline, so do not decode it a second time.
                    cellVolumes = appendedVolumes;
                    cellCount = appendedCells;
                    solverCells = appendedSolverCells;
                    managedComplex = appendedComplex;
                }
                else if (reuseClosedDecode)
                {
                    solverCells = resolveResult.ClosedDecodedCells;
                    cellCount = solverCells.Count;
                    cellVolumes = solverCells.Select(cell => cell.Volume).ToList();
                    ResolvedCellComplex decoded = resolveResult.ClosedDecodedComplex;
                    managedComplex = new ResolvedCellComplex(SolveId, decoded.Cells, decoded.Faces, decoded.Adjacencies,
                        decoded.NakedWires, decoded.TopologyKeyZeroFaceCount);
                }
                else
                {
                    cellVolumes = DecodeCellVolumes(appended, occtOptions, SolveId, out cellCount, out solverCells, out managedComplex);
                }
            }

            // Publish the adopted geometry + provenance. HoleFillFace3Ds stays the patch set (the air-panel
            // candidates) - empty when fill+sew closed everything, so the "no fabricated air face" contract holds.
            ResolvedFace3Ds = finalFaces;
            ResolvedCellCount = cellCount;
            Cells = solverCells;
            HoleFillFace3Ds = patchFace3Ds ?? new List<Face3D>();
            SourceMap = finalMap ?? new SourceMap();

            // The ONE outward validate: naked count + wires measured AFTER patches/retains (the single
            // final-truth producer; every earlier validate is an intermediate diagnostic only).
            GeometryQuery.Validate(finalFaces, out OcctValidationReport report, out OcctCellComplexResult validateResult, occtOptions, false);
            validateResult?.Dispose();

            List<Point3D> nakedPoint3Ds = new List<Point3D>();
            List<OcctNakedWire> nakedWires = new List<OcctNakedWire>();
            if (report != null)
            {
                nakedPoint3Ds = report
                    .IssuesOf(OcctValidationIssueCategory.NakedEdge)
                    .Where(x => x?.Location != null)
                    .Select(x => x.Location)
                    .ToList();
                nakedWires = report.NakedWires?.ToList() ?? new List<OcctNakedWire>();
            }

            NakedEdgePoint3Ds = nakedPoint3Ds;
            NakedWires = nakedWires;
            // P2: publish the complex captured from the adopted decode, now with the naked wires the single
            // outward Validate just measured stitched in.
            ResolvedCellComplex = managedComplex?.WithNakedWires(nakedWires);
            // #102: the order-independent free-edge count of the same published faces, beside the native one.
            Signature = new ClosureSignature3D(cellCount, cellVolumes, nakedPoint3Ds.Count, finalFaces.Count, DroppedSourceCount(), cellVolumes.Count(x => x < MinCellVolume), ConformingFreeEdgeCount(finalFaces, occtOptions));
        }

        /// <summary>
        /// The rebuild holds the faces of its cells only, so a retained input face that bounds no cell is not in it. One that
        /// stands inside a room is a wall the model has there: it is published after the cell faces, as the faces kept apart from
        /// the closed rooms are, and its free edges count. Any other says nothing about the rooms and would only open the model, so
        /// it stays out. Both are named in a Warning.
        /// </summary>
        private List<Face3D> PublishLeftOut(List<Face3D> rebuiltFaces, List<SolverCell> rebuiltCells, List<Face3D> retainedFace3Ds,
            List<List<int>> retainedSourceIndices, SourceMap sourceMap, OcctBuildOptions options)
        {
            List<int> insideARoom = InsideARoom(retainedFace3Ds, rebuiltCells, options);

            List<Face3D> result = new List<Face3D>(rebuiltFaces);
            result.AddRange(insideARoom.Select(x => retainedFace3Ds[x]));
            RecordRetainedProvenance(sourceMap, rebuiltFaces.Count, insideARoom.Count, insideARoom.Select(x => retainedSourceIndices[x]).ToList());

            string Sources(List<int> indices) => string.Join(", ", indices.SelectMany(x => retainedSourceIndices[x]).Distinct().OrderBy(x => x));
            if (insideARoom.Count != 0)
            {
                Diagnostics.Add(SolverStage.Heal, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Warning,
                    string.Format("{0} input face(s) end inside a room and bound none (source(s) {1}); kept as separate faces, so the model has free edges there.", insideARoom.Count, Sources(insideARoom)));
            }

            List<int> leftOut = Enumerable.Range(0, retainedFace3Ds.Count)
                .Where(x => !insideARoom.Contains(x) && retainedSourceIndices[x].Any(y => sourceMap.FacesOf(y).Count == 0)).ToList();
            if (leftOut.Count != 0)
            {
                Diagnostics.Add(SolverStage.Heal, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Warning,
                    string.Format("{0} input face(s) bound no room and stand inside none (source(s) {1}); left out of the solved panels.", leftOut.Count, Sources(leftOut)));
            }

            return result;
        }

        /// <summary>The indices of the <paramref name="face3Ds"/> with a part that stands inside one of the
        /// <paramref name="cells"/> without bounding it.</summary>
        internal static List<int> InsideARoom(List<Face3D> face3Ds, List<SolverCell> cells, OcctBuildOptions options)
        {
            return face3Ds.Count == 0 ? new List<int>() : Coverage(face3Ds, cells, options).Entries.Where(x => x.InteriorArea > 0).Select(x => x.FaceIndex).ToList();
        }

        private static FaceCoverageReport Coverage(List<Face3D> face3Ds, List<SolverCell> cells, OcctBuildOptions options)
        {
            return GeometryQuery.FaceCoverage(face3Ds, cells.Select(x => x.Shell).Where(x => x != null), Core.Tolerance.MacroDistance, options.Tolerance, options.FuzzyTolerance, Core.Tolerance.Angle);
        }

        /// <summary>
        /// The order-independent free-edge count (issue #102) of <paramref name="face3Ds"/>, clustered at
        /// <paramref name="options"/>' sewing tolerance. Observational: recorded in
        /// <see cref="ClosureSignature3D.ConformingFreeEdgeCount"/> and read by no solver decision.
        /// </summary>
        internal static int ConformingFreeEdgeCount(List<Face3D> face3Ds, OcctBuildOptions options)
        {
            GeometryQuery.ConformingFreeEdges(face3Ds ?? new List<Face3D>(), options, out _, out int freeEdgeCount, out _);
            return freeEdgeCount;
        }

        /// <summary>
        /// Composes the pre-rebuild source map onto the consolidation rebuild's ABI v4 history so every
        /// existing source is carried from its appended-set ordinal to its rebuilt ordinal (owner caution 2 -
        /// provenance is never discarded). Patch faces keep their <see cref="Provenance.GapFill"/> identity via
        /// the same history (their input ordinals -&gt; rebuilt ordinals). Geometric backfill runs ONLY for
        /// rebuilt faces still unmapped (retained-derived, or a history gap), never overwriting a mapped entry.
        /// When history is unavailable, falls back to a full geometric attribution over the rebuilt faces.
        /// </summary>
        private SourceMap ComposeRebuildMap(SourceMap preMap, OcctHistory rebuildHistory, int patchStart, int patchCount, int retainedStart, int retainedCount, List<List<int>> retainedSourceIndices, List<Face3D> rebuiltFaces)
        {
            if (rebuildHistory == null)
            {
                return BuildResolvedSourceMap(rebuiltFaces, face3Ds);
            }

            SourceMap historyHop = HistorySourceMap.ToSourceMap(rebuildHistory, Provenance.Resolved, Diagnostics);
            SourceMap composed = preMap.Compose(historyHop);

            // Re-assert GapFill on the patch-derived rebuilt faces (Compose adopts the later hop's provenance,
            // which would otherwise relabel them Resolved). History-precise, no geometry.
            for (int p = 0; p < patchCount; p++)
            {
                int input = patchStart + p;
                foreach (int ordinal in rebuildHistory.ModifiedOrdinals(input))
                {
                    composed.RecordFabricated(new FaceKey(ordinal), Provenance.GapFill);
                }

                foreach (int ordinal in rebuildHistory.GeneratedOrdinals(input))
                {
                    composed.RecordFabricated(new FaceKey(ordinal), Provenance.GapFill);
                }
            }

            // Re-assert DroppedRetained on the retained-derived rebuilt faces (Phase 5c) against the exact
            // dropped source(s), for the same reason - Compose would otherwise relabel them Resolved. The real
            // source is preserved so reconstruction keeps its Guid (P4); history-precise, no geometry.
            for (int r = 0; r < retainedCount; r++)
            {
                int input = retainedStart + r;
                List<int> sources = retainedSourceIndices != null && r < retainedSourceIndices.Count ? retainedSourceIndices[r] : null;
                foreach (int ordinal in rebuildHistory.ModifiedOrdinals(input).Concat(rebuildHistory.GeneratedOrdinals(input)))
                {
                    RecordDroppedRetainedAt(composed, new FaceKey(ordinal), sources);
                }
            }

            return BackfillGeometric(composed, rebuiltFaces, face3Ds);
        }

        /// <summary>
        /// Records <see cref="Provenance.DroppedRetained"/> for the retained faces at their appended-set ordinals
        /// (Phase 5c). Each retained face is keyed against the exact dropped source(s)
        /// <see cref="HealStage.RetainDroppedV2"/> recovered - so panel reconstruction keeps the source Guid (P4) -
        /// or, if none is known, as a fabricated retained face.
        /// </summary>
        private static void RecordRetainedProvenance(SourceMap sourceMap, int retainedStart, int retainedCount, List<List<int>> retainedSourceIndices)
        {
            for (int i = 0; i < retainedCount; i++)
            {
                List<int> sources = retainedSourceIndices != null && i < retainedSourceIndices.Count ? retainedSourceIndices[i] : null;
                RecordDroppedRetainedAt(sourceMap, new FaceKey(retainedStart + i), sources);
            }
        }

        /// <summary>Records <see cref="Provenance.DroppedRetained"/> for output <paramref name="key"/> against
        /// each source in <paramref name="sources"/> (or as fabricated when none is known).</summary>
        private static void RecordDroppedRetainedAt(SourceMap sourceMap, FaceKey key, List<int> sources)
        {
            if (sources != null && sources.Count != 0)
            {
                foreach (int source in sources)
                {
                    sourceMap.Record(source, key, Provenance.DroppedRetained);
                }
            }
            else
            {
                sourceMap.RecordFabricated(key, Provenance.DroppedRetained);
            }
        }

        /// <summary>Decodes <paramref name="face3Ds"/> into a cell complex once to read its cell count/volumes
        /// (the appended-set signature metrics when the consolidation rebuild is off or rejected), plus the
        /// Phase 7a per-cell <paramref name="cells"/> snapshot (index/volume/centre/shell) and the P2
        /// <paramref name="complex"/> product (projected before dispose, sans naked wires) for the same build -
        /// one decode, three outputs, so they always describe the same cell complex.</summary>
        private static List<double> DecodeCellVolumes(List<Face3D> face3Ds, OcctBuildOptions options, System.Guid solveId, out int cellCount, out List<SolverCell> cells, out ResolvedCellComplex complex)
        {
            cellCount = 0;
            cells = new List<SolverCell>();
            complex = null;
            if (face3Ds == null || face3Ds.Count == 0)
            {
                return new List<double>();
            }

            GeometryCreate.Shells(face3Ds, out OcctCellComplexResult result, options);
            try
            {
                cellCount = result?.Cells?.Count ?? 0;
                cells = result?.Cells == null ? new List<SolverCell>() : result.Cells.Select((x, idx) => new SolverCell(idx, x.Volume, x.Center, x.Shell)).ToList();
                complex = result == null ? null : ResolvedCellComplex.Project(result, null, solveId);
                return result?.Cells == null ? new List<double>() : result.Cells.Select(x => x.Volume).ToList();
            }
            finally
            {
                result?.Dispose();
            }
        }

        /// <summary>
        /// Number of input source faces with no surviving representation in the resolved output, driven by
        /// the composed <see cref="SourceMap"/> (a source whose <c>FacesOf</c> is empty is genuinely
        /// unrepresented - docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §B). The geometric backfill
        /// guarantees every OUTPUT face carries a source, so this measures dropped INPUTS, by index.
        /// </summary>
        private int DroppedSourceCount()
        {
            if (face3Ds == null || face3Ds.Count == 0)
            {
                return 0;
            }

            int dropped = 0;
            for (int i = 0; i < face3Ds.Count; i++)
            {
                if (SourceMap == null || SourceMap.FacesOf(i).Count == 0)
                {
                    dropped++;
                }
            }

            return dropped;
        }

        /// <summary>Shallow copy of a <see cref="SourceMap"/>'s records, so backfilling the solver's public
        /// <see cref="SourceMap"/> does not mutate the exact <see cref="ResolveHistorySourceMap"/>.</summary>
        private static SourceMap CloneSourceMap(SourceMap source)
        {
            SourceMap copy = new SourceMap();
            if (source == null)
            {
                return copy;
            }

            foreach (int sourceIndex in source.Sources)
            {
                foreach (FaceKey key in source.FacesOf(sourceIndex))
                {
                    copy.Record(sourceIndex, key, Provenance.Resolved);
                }
            }

            return copy;
        }

        /// <summary>
        /// Fills the gaps a native-history composition leaves: any output face the composed
        /// <paramref name="composed"/> map has no source for (an adopted-sew face, a heal-appended
        /// face, or a reverse-gap ordinal) is attributed geometrically so it is never source-orphaned.
        /// Faces the history did resolve keep their exact composed sources.
        /// </summary>
        private static SourceMap BackfillGeometric(SourceMap composed, List<Face3D> outputFace3Ds, List<Face3D> inputFace3Ds)
        {
            if (outputFace3Ds == null)
            {
                return composed ?? new SourceMap();
            }

            SourceMap geometric = BuildResolvedSourceMap(outputFace3Ds, inputFace3Ds);
            for (int k = 0; k < outputFace3Ds.Count; k++)
            {
                FaceKey key = new FaceKey(k);
                if (composed.SourcesOf(key).Count != 0)
                {
                    continue;
                }

                foreach (int source in geometric.SourcesOf(key))
                {
                    composed.Record(source, key, Provenance.Resolved);
                }
            }

            return composed;
        }

        /// <summary>
        /// Builds a coarse source mapping over <paramref name="outputFace3Ds"/>: each output face is attributed
        /// to the input source(s) it is coplanar with and overlaps (bbox), falling back to the single nearest
        /// input so every output keeps at least one source (never orphaned). This is the managed-only stand-in
        /// (Phase 2) for the precise native <c>BRepTools_History</c> composed in Phase 3; the
        /// <see cref="NearestSourceIndex"/>-style heuristic is honest about being coarse.
        /// </summary>
        private static SourceMap BuildResolvedSourceMap(List<Face3D> outputFace3Ds, List<Face3D> inputFace3Ds,
            Dictionary<int, (Shell Owner, Shell Neighbour)> rawPartitions = null, int rawDecodedCount = 0,
            double tolerance = Tolerance.Distance)
        {
            SourceMap map = new SourceMap();
            if (outputFace3Ds == null)
            {
                return map;
            }

            List<Face3D> inputs = inputFace3Ds ?? new List<Face3D>();
            for (int k = 0; k < outputFace3Ds.Count; k++)
            {
                Face3D output = outputFace3Ds[k];
                if (output == null || !output.IsValid())
                {
                    continue;
                }

                FaceKey key = new FaceKey(k);
                List<int> sources = new List<int>();
                for (int i = 0; i < inputs.Count; i++)
                {
                    if (CoplanarBoxOverlap(output, inputs[i]))
                    {
                        sources.Add(i);
                    }
                }

                if (sources.Count != 0)
                {
                    if (rawPartitions != null && k < rawDecodedCount && sources.Count > 1)
                    {
                        rawPartitions.TryGetValue(k, out var partition);
                        sources = RefineRawSources(output, inputs, sources, partition.Owner, partition.Neighbour, tolerance);
                    }

                    map.RecordMerge(sources, key, Provenance.Resolved);
                    continue;
                }

                int nearest = NearestCoplanarInputIndex(output, inputs);
                if (nearest >= 0)
                {
                    map.Record(nearest, key, Provenance.Resolved);
                }
                else
                {
                    map.RecordFabricated(key, Provenance.Resolved);
                }
            }

            return map;
        }

        private void RefineRebuiltSources(SourceMap map, List<Face3D> rebuiltFaces,
            ResolvedCellComplex complex, List<SolverCell> cells, double tolerance)
        {
            if (complex == null || complex.Faces.Sum(face => face.FlatOrdinals.Count) != rebuiltFaces.Count)
            {
                return;
            }

            var partitions = ResolveStage.PartitionOwners(complex, cells.Select(cell => cell.Shell).ToList(), rebuiltFaces.Count);
            if (partitions.Count == 0)
            {
                return;
            }

            // Consolidation history can carry both sides of a partition or a source that only touches an
            // output edge. Use measured overlap and the rebuilt room side to refine resolved history.
            for (int ordinal = 0; ordinal < rebuiltFaces.Count; ordinal++)
            {
                var key = new FaceKey(ordinal);
                IReadOnlyList<Provenance> provenance = map.ProvenancesOf(key);
                bool shared = partitions.TryGetValue(ordinal, out var partition);
                if (provenance.Contains(Provenance.DroppedRetained)
                    || (provenance.Contains(Provenance.GapFill) && (!shared || !map.HasSource(key))))
                {
                    continue;
                }

                Face3D face = rebuiltFaces[ordinal];
                List<int> candidates = Enumerable.Range(0, face3Ds.Count)
                    .Where(i => CoplanarBoxOverlap(face, face3Ds[i])).ToList();
                if (candidates.Count == 0)
                {
                    continue;
                }

                List<int> eligible = RefineRawSources(face, face3Ds, candidates, partition.Owner,
                    partition.Neighbour, tolerance, keepWithoutOverlap: false);
                if (eligible.Count > 0)
                {
                    map.RefineResolvedSources(key, eligible);
                }
            }
        }

        private static List<int> RefineRawSources(Face3D output, List<Face3D> inputs, List<int> sources,
            Shell owner, Shell neighbour, double tolerance, bool keepWithoutOverlap = true)
        {
            Plane plane = output.GetPlane();
            Geometry.Planar.Face2D output2D = plane.Convert(output);
            double minArea = System.Math.Max(tolerance * tolerance, Tolerance.MacroDistance * Tolerance.MacroDistance);
            List<int> overlapping = new List<int>();
            foreach (int source in sources)
            {
                Geometry.Planar.Face2D input2D = plane.Convert(inputs[source]);
                List<Geometry.Planar.Face2D> intersection = Geometry.Planar.Query.Intersection(output2D, input2D, tolerance);
                if (intersection != null && intersection.Sum(face => face.GetArea()) > minArea)
                {
                    overlapping.Add(source);
                }
            }

            if (overlapping.Count == 0)
            {
                return keepWithoutOverlap ? sources : overlapping;
            }

            if (owner == null || neighbour == null || overlapping.Count < 2)
            {
                return overlapping;
            }

            Vector3D normal = plane.Normal.Unit;
            List<int> alongNormal = overlapping.Where(i => inputs[i].GetPlane().Normal.Unit.DotProduct(normal) > 0).ToList();
            List<int> againstNormal = overlapping.Where(i => inputs[i].GetPlane().Normal.Unit.DotProduct(normal) < 0).ToList();
            if (alongNormal.Count == 0 || againstNormal.Count == 0)
            {
                return overlapping;
            }

            // Source winding is meaningful here only when both directions are represented
            // and the decoded neighbours occupy opposite sides at the shared boundary.
            Point3D point = output.GetInternalPoint3D(tolerance);
            if (point == null)
            {
                return overlapping;
            }

            double offset = System.Math.Max(4 * tolerance, Tolerance.MacroDistance);
            Point3D plus = point.GetMoved(normal * offset) as Point3D;
            Point3D minus = point.GetMoved(normal * -offset) as Point3D;
            bool ownerPlus = owner.Inside(plus, offset, tolerance);
            bool ownerMinus = owner.Inside(minus, offset, tolerance);
            bool neighbourPlus = neighbour.Inside(plus, offset, tolerance);
            bool neighbourMinus = neighbour.Inside(minus, offset, tolerance);
            if (ownerMinus && !ownerPlus && neighbourPlus && !neighbourMinus)
            {
                return alongNormal;
            }

            if (ownerPlus && !ownerMinus && neighbourMinus && !neighbourPlus)
            {
                return againstNormal;
            }

            return overlapping;
        }

        /// <summary>Coarse coplanar-and-overlapping test: parallel normals, near-coincident planes, and 3D bounding
        /// boxes overlapping (grown by a small tolerance). Used only for the Phase-2 coarse source mapping.</summary>
        private static bool CoplanarBoxOverlap(Face3D a, Face3D b)
        {
            Plane planeA = a?.GetPlane();
            Plane planeB = b?.GetPlane();
            if (planeA == null || planeB == null)
            {
                return false;
            }

            if (System.Math.Abs(planeA.Normal.Unit.DotProduct(planeB.Normal.Unit)) < 0.99)
            {
                return false;
            }

            if (System.Math.Abs(planeA.Distance(planeB.Origin)) > 0.05)
            {
                return false;
            }

            BoundingBox3D boxA = a.GetBoundingBox();
            BoundingBox3D boxB = b.GetBoundingBox();
            if (boxA == null || boxB == null)
            {
                return false;
            }

            const double tolerance = 0.05;
            return boxA.Min.X - tolerance <= boxB.Max.X && boxA.Max.X + tolerance >= boxB.Min.X
                && boxA.Min.Y - tolerance <= boxB.Max.Y && boxA.Max.Y + tolerance >= boxB.Min.Y
                && boxA.Min.Z - tolerance <= boxB.Max.Z && boxA.Max.Z + tolerance >= boxB.Min.Z;
        }

        /// <summary>Index of the input whose centroid is nearest <paramref name="output"/>'s centroid, preferring a
        /// coplanar input; -1 when there are no inputs. The nearest-source fallback for the coarse mapping.</summary>
        private static int NearestCoplanarInputIndex(Face3D output, List<Face3D> inputs)
        {
            Point3D outputCentre = output?.GetBoundingBox()?.GetCentroid();
            Plane outputPlane = output?.GetPlane();
            if (outputCentre == null || inputs == null || inputs.Count == 0)
            {
                return inputs != null && inputs.Count != 0 ? 0 : -1;
            }

            int best = -1;
            double bestDistance = double.MaxValue;
            int bestAny = -1;
            double bestAnyDistance = double.MaxValue;
            for (int i = 0; i < inputs.Count; i++)
            {
                Point3D centre = inputs[i]?.GetBoundingBox()?.GetCentroid();
                if (centre == null)
                {
                    continue;
                }

                double distance = outputCentre.Distance(centre);
                if (distance < bestAnyDistance)
                {
                    bestAnyDistance = distance;
                    bestAny = i;
                }

                Plane inputPlane = inputs[i]?.GetPlane();
                bool coplanar = inputPlane != null && outputPlane != null
                    && System.Math.Abs(outputPlane.Normal.Unit.DotProduct(inputPlane.Normal.Unit)) >= 0.99;
                if (coplanar && distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best >= 0 ? best : bestAny;
        }

        /// <summary>
        /// True when some resolved face actually covers <paramref name="face3D"/> (a wall or a cap): lies on
        /// the same plane (parallel normal, near-coincident) AND its boundary contains the face's centre. A
        /// face the native resolve kept (whole or split into sub-faces) is represented; a face it dropped is
        /// not. The centre-inside-boundary test (not a bbox test) is what distinguishes faces sharing one
        /// infinite plane: the stepped ramp's slabs all lie on one plane and only touch at their edges, and
        /// a tiny wall's centre can fall inside a coplanar neighbour's bounding box without being inside the
        /// neighbour's actual face - either would be wrongly called "represented" by a looser test. Used by
        /// RetainDropped.
        /// </summary>
        internal static bool IsRepresented(Face3D face3D, List<Face3D> resolvedFace3Ds)
        {
            Plane plane = face3D?.GetPlane();
            BoundingBox3D box = face3D?.GetBoundingBox();
            if (plane == null || box == null)
            {
                return true; // cannot test - do not re-add an untestable face
            }

            Point3D centre = box.GetCentroid();
            if (centre == null)
            {
                return true;
            }

            Vector3D normal = plane.Normal.Unit;
            foreach (Face3D resolved in resolvedFace3Ds)
            {
                Plane resolvedPlane = resolved?.GetPlane();
                if (resolvedPlane == null)
                {
                    continue;
                }

                if (System.Math.Abs(normal.DotProduct(resolvedPlane.Normal.Unit)) < 0.99)
                {
                    continue; // not parallel - a different orientation
                }

                if (System.Math.Abs(plane.Distance(resolvedPlane.Origin)) > 0.05)
                {
                    continue; // parallel but a different (offset) plane
                }

                if (!ContainsPoint(resolved.GetBoundingBox(), centre, 0.05))
                {
                    continue; // cheap reject before the planar containment test
                }

                // Accurate: is the centre actually inside this resolved face's boundary (not just its box)?
                Geometry.Planar.Face2D resolved2D = resolvedPlane.Convert(resolved);
                Geometry.Planar.Point2D centre2D = resolvedPlane.Convert(centre);
                if (resolved2D != null && centre2D != null
                    && (Geometry.Planar.Query.Inside(resolved2D, centre2D, 0.01) || resolved2D.On(centre2D, 0.01)))
                {
                    return true; // a resolved sub-face on this plane genuinely covers this face's centre
                }
            }

            return false;
        }

        /// <summary>True when <paramref name="point3D"/> lies inside the box, grown by <paramref name="tolerance"/>.</summary>
        private static bool ContainsPoint(BoundingBox3D boundingBox3D, Point3D point3D, double tolerance)
        {
            if (boundingBox3D == null || point3D == null)
            {
                return false;
            }

            Point3D min = boundingBox3D.Min;
            Point3D max = boundingBox3D.Max;
            return point3D.X >= min.X - tolerance && point3D.X <= max.X + tolerance
                && point3D.Y >= min.Y - tolerance && point3D.Y <= max.Y + tolerance
                && point3D.Z >= min.Z - tolerance && point3D.Z <= max.Z + tolerance;
        }

        /// <summary>
        /// Counts adopted cells that harbour a dropped room-dividing partition - the under-split gate's
        /// geometric measurement (P4). Dropped (unrepresented) faces are first grouped by shared
        /// infinite plane (<see cref="GroupCoplanarFaces"/>), then split into spatially-CONNECTED clusters within
        /// each plane (<see cref="SplitByConnectivity"/> - disconnected coplanar elements, e.g. separate
        /// decorative fins scattered across one room, must never be pooled just because they share a plane). A
        /// resulting cluster counts as a room-dividing partition when it is: (1) wall-like (its normal is within
        /// <see cref="VerticalAngleTolerance"/> of horizontal, measured relative to the LEVEL - only a wall
        /// divides rooms in plan); (2) strictly INTERIOR to one cell (some member's interior point is inside the
        /// cell and not merely on its boundary - a face used AS a separator sits on the boundary and is
        /// represented, so is never a dropped face); (3) spanning at least <see cref="UNDER_SPLIT_MIN_HEIGHT_RATIO"/>
        /// of the cell's height AND <see cref="UNDER_SPLIT_MIN_PLAN_RATIO"/> of its plan width, pooled across every
        /// member (a real partition, even one stopping short of the ceiling or split into touching pieces - not a
        /// short decorative fin or a fragment interior to a large room); and (4) filling at least
        /// <see cref="UNDER_SPLIT_MIN_COVERAGE_RATIO"/> of that pooled (height x plan) bounding rectangle with
        /// actual UNION area (<see cref="ComputeUnionCoverageRatio"/> - excludes a sparse/triangular brace or
        /// gusset that merely touches all four extremes without filling the cross-section, and never double-counts
        /// overlapping/duplicate-exported members). Such a cluster is a partition the raw build failed to
        /// imprint, so the rooms it should have separated merged into one watertight cell.
        /// <para><b>Vertex-projected measurement.</b> Height/plan-width are
        /// measured by projecting the ACTUAL boundary vertices of the face/shell onto a direction (<see cref="Up"/>
        /// for height, the in-level tangent for plan-width) and taking max-min - never a bounding box's extent,
        /// which is only tight when the room happens to be axis-aligned to it (a tilted OR merely plan-yawed room
        /// inflates any axis-aligned box and can understate the ratio). A dot product with a fixed world
        /// direction is frame-invariant by construction, so no canonical-frame transform is needed at all.</para>
        /// <para>Deliberately conservative (errs toward NOT rejecting, since a false positive pushes a
        /// well-modelled input onto the weaker managed pipeline): a horizontal cap sliver, a stray face outside
        /// every cell, a boundary-coincident face, a short fin, a sparse/triangular brace, and a scatter of
        /// disconnected coplanar elements are all excluded - so atria, courtyard rings, double-height rooms and
        /// legitimate diagonal bracing do not trip it. Native-free (pure managed Shell/Face3D/Face2D geometry);
        /// the pure decision stays in <see cref="EvaluateRawAdoption"/>, which just receives this count.</para>
        /// </summary>
        private static int CountUnderSplitCells(List<Face3D> droppedFace3Ds, IReadOnlyList<SolverCell> cells, Vector3D up, double verticalAngleTolerance, double fuzzyTolerance, double tolerance, out List<string> details)
        {
            details = new List<string>();
            if (droppedFace3Ds == null || droppedFace3Ds.Count == 0 || cells == null || cells.Count == 0)
            {
                return 0;
            }

            Vector3D upUnit = (up == null || up.Length <= tolerance) ? new Vector3D(0, 0, 1) : up.Unit;
            double maxVerticalNormalZ = System.Math.Sin(verticalAngleTolerance); // |n.Up| at/below this => wall-like
            HashSet<int> underSplitCells = new HashSet<int>();

            foreach (List<Face3D> coplanarGroup in GroupCoplanarFaces(droppedFace3Ds))
            {
                Plane plane = coplanarGroup[0]?.GetPlane();
                Vector3D normal = plane?.Normal?.Unit;
                if (normal == null || System.Math.Abs(normal.DotProduct(upUnit)) > maxVerticalNormalZ)
                {
                    continue; // only a group vertical relative to the level (wall-like) can be a room divider
                }

                // The in-level horizontal tangent along the partition (perpendicular to both Up and the
                // partition normal): the direction a room divider runs. Zero-length only if normal || Up, which
                // the wall-like test above already excluded.
                Vector3D tangent = upUnit.CrossProduct(normal);
                if (tangent.Length <= tolerance)
                {
                    continue;
                }
                Vector3D tangentUnit = tangent.Unit;

                foreach (List<Face3D> cluster in SplitByConnectivity(coplanarGroup, upUnit, tangentUnit, tolerance))
                {
                    // Pool every member's vertices/interior point - a divider split into TOUCHING pieces is
                    // measured as the one physical element it represents; a scatter of
                    // disconnected elements was already split into separate clusters above.
                    double faceHeightMin = double.PositiveInfinity, faceHeightMax = double.NegativeInfinity;
                    double facePlanMin = double.PositiveInfinity, facePlanMax = double.NegativeInfinity;
                    List<Point3D> internalPoints = new List<Point3D>();
                    foreach (Face3D member in cluster)
                    {
                        if (TryVertexExtent(member, upUnit, out double hMin, out double hMax))
                        {
                            faceHeightMin = System.Math.Min(faceHeightMin, hMin);
                            faceHeightMax = System.Math.Max(faceHeightMax, hMax);
                        }

                        if (TryVertexExtent(member, tangentUnit, out double pMin, out double pMax))
                        {
                            facePlanMin = System.Math.Min(facePlanMin, pMin);
                            facePlanMax = System.Math.Max(facePlanMax, pMax);
                        }

                        Point3D internalPoint = member.GetInternalPoint3D(tolerance);
                        if (internalPoint != null)
                        {
                            internalPoints.Add(internalPoint);
                        }
                    }

                    if (internalPoints.Count == 0 || double.IsInfinity(faceHeightMin) || double.IsInfinity(facePlanMin))
                    {
                        continue;
                    }

                    double faceHeight = faceHeightMax - faceHeightMin;
                    double facePlan = facePlanMax - facePlanMin;

                    // Coverage: a sparse/triangular fragment (a brace, gusset, stair stringer) can touch all four
                    // extrema of its bounding rectangle without nearly FILLING it;
                    // union (not summed) area also protects against overlapping/duplicate-exported members.
                    double coverage = ComputeUnionCoverageRatio(cluster, plane, upUnit, tangentUnit, faceHeightMin, faceHeightMax, facePlanMin, facePlanMax, tolerance);
                    if (coverage < UNDER_SPLIT_MIN_COVERAGE_RATIO)
                    {
                        continue; // does not fill its own footprint - not a real divider, even if it spans it
                    }

                    for (int c = 0; c < cells.Count; c++)
                    {
                        if (underSplitCells.Contains(c))
                        {
                            continue; // this cell is already counted
                        }

                        Shell shell = cells[c]?.Shell;
                        if (shell == null)
                        {
                            continue;
                        }

                        // Strictly interior: some member's interior point is inside the cell AND not merely on its
                        // boundary. Per-member (not pooled) so two UNRELATED but coincidentally coplanar dividers
                        // in two different rooms are never credited to the wrong cell.
                        Point3D interiorHit = internalPoints.Find(p => shell.Inside(p, fuzzyTolerance, tolerance) && !shell.On(p, tolerance));
                        if (interiorHit == null)
                        {
                            continue;
                        }

                        if (!TryVertexExtent(shell, upUnit, out double cellHeightMin, out double cellHeightMax)
                            || !TryVertexExtent(shell, tangentUnit, out double cellPlanMin, out double cellPlanMax))
                        {
                            continue;
                        }
                        double cellHeight = cellHeightMax - cellHeightMin;
                        double cellPlan = cellPlanMax - cellPlanMin;

                        if (cellHeight <= tolerance || faceHeight < UNDER_SPLIT_MIN_HEIGHT_RATIO * cellHeight)
                        {
                            continue; // a partial-height fin, not a room-height partition
                        }

                        if (cellPlan <= tolerance || facePlan < UNDER_SPLIT_MIN_PLAN_RATIO * cellPlan)
                        {
                            continue; // does not span the cell wall-to-wall - a partial element, not a divider
                        }

                        underSplitCells.Add(c);
                        details.Add(string.Format(
                            "cell {0} (vol {1:0.###} m3, height {2:0.###} m) harbours {3} dropped fragment(s) ({4:P0} coverage) spanning {5:P0} of its height and {6:P0} of its plan width at ({7:0.##}, {8:0.##}, {9:0.##})",
                            c, cells[c].Volume, cellHeight, cluster.Count, coverage, faceHeight / cellHeight, facePlan / cellPlan, interiorHit.X, interiorHit.Y, interiorHit.Z));
                        break;
                    }
                }
            }

            return underSplitCells.Count;
        }

        /// <summary>Splits one <see cref="GroupCoplanarFaces"/> group into spatially-connected sub-clusters, in
        /// the group's own (tangent, up) 2D system: two members are in the same cluster only when their 2D
        /// bounding boxes overlap or nearly touch (within 0.05 m - the same "same feature" tolerance
        /// <see cref="GroupCoplanarFaces"/> uses for plane offset). Union-find over all pairs (the group is always
        /// small - a handful of dropped faces at most). Prevents disconnected coplanar elements sharing one
        /// infinite plane (e.g. separate decorative fins scattered across a room) from being pooled into one
        /// fictitious "divider" just because they happen to lie on the same plane.</summary>
        private static List<List<Face3D>> SplitByConnectivity(List<Face3D> group, Vector3D upUnit, Vector3D tangentUnit, double tolerance)
        {
            int n = group.Count;
            if (n <= 1)
            {
                return new List<List<Face3D>> { group };
            }

            double[] planMin = new double[n], planMax = new double[n];
            double[] heightMin = new double[n], heightMax = new double[n];
            for (int i = 0; i < n; i++)
            {
                TryVertexExtent(group[i], tangentUnit, out planMin[i], out planMax[i]);
                TryVertexExtent(group[i], upUnit, out heightMin[i], out heightMax[i]);
            }

            const double gap = 0.05;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++)
            {
                parent[i] = i;
            }

            int Find(int x)
            {
                while (parent[x] != x)
                {
                    x = parent[x] = parent[parent[x]];
                }

                return x;
            }

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    bool overlapPlan = planMin[i] - gap <= planMax[j] && planMin[j] - gap <= planMax[i];
                    bool overlapHeight = heightMin[i] - gap <= heightMax[j] && heightMin[j] - gap <= heightMax[i];
                    if (overlapPlan && overlapHeight)
                    {
                        int rootI = Find(i);
                        int rootJ = Find(j);
                        if (rootI != rootJ)
                        {
                            parent[rootI] = rootJ;
                        }
                    }
                }
            }

            Dictionary<int, List<Face3D>> clusters = new Dictionary<int, List<Face3D>>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(i);
                if (!clusters.TryGetValue(root, out List<Face3D> cluster))
                {
                    cluster = new List<Face3D>();
                    clusters[root] = cluster;
                }

                cluster.Add(group[i]);
            }

            return clusters.Values.ToList();
        }

        /// <summary>The fraction of <paramref name="cluster"/>'s pooled (height x plan) bounding rectangle
        /// actually covered by the UNION of its members' faces, sampled on a bounded grid:
        /// each sample point counts once if it lands inside ANY member, so overlapping or duplicate-exported
        /// members never inflate the ratio the way summing individual face areas would. All members share
        /// <paramref name="referencePlane"/> (by construction of <see cref="GroupCoplanarFaces"/>), so one 2D
        /// conversion per member (via <see cref="Plane.Convert(Face3D)"/>, the same primitive
        /// <see cref="IsRepresented"/> already uses) suffices for every sample.</summary>
        private static double ComputeUnionCoverageRatio(List<Face3D> cluster, Plane referencePlane, Vector3D upUnit, Vector3D tangentUnit, double heightMin, double heightMax, double planMin, double planMax, double tolerance)
        {
            double heightSpan = heightMax - heightMin;
            double planSpan = planMax - planMin;
            if (referencePlane == null || heightSpan <= tolerance || planSpan <= tolerance)
            {
                return 0;
            }

            List<Geometry.Planar.Face2D> face2Ds = new List<Geometry.Planar.Face2D>();
            foreach (Face3D member in cluster)
            {
                Geometry.Planar.Face2D face2D = referencePlane.Convert(member);
                if (face2D != null)
                {
                    face2Ds.Add(face2D);
                }
            }

            if (face2Ds.Count == 0)
            {
                return 0;
            }

            // Bounded grid (<=15 per axis) - this is a heuristic threshold check on a handful of dropped faces,
            // not exact geometry, so sampling resolution trades a little precision for guaranteed-cheap cost.
            int heightSamples = System.Math.Max(2, System.Math.Min(15, (int)System.Math.Ceiling(heightSpan / 0.2)));
            int planSamples = System.Math.Max(2, System.Math.Min(15, (int)System.Math.Ceiling(planSpan / 0.2)));

            Point3D origin = referencePlane.Origin;
            double originHeight = (origin.X * upUnit.X) + (origin.Y * upUnit.Y) + (origin.Z * upUnit.Z);
            double originPlan = (origin.X * tangentUnit.X) + (origin.Y * tangentUnit.Y) + (origin.Z * tangentUnit.Z);

            int covered = 0;
            int total = heightSamples * planSamples;
            for (int i = 0; i < heightSamples; i++)
            {
                double h = heightMin + ((i + 0.5) / heightSamples * heightSpan);
                double dh = h - originHeight;
                for (int j = 0; j < planSamples; j++)
                {
                    double p = planMin + ((j + 0.5) / planSamples * planSpan);
                    double dp = p - originPlan;

                    // Move purely in-plane (tangent/up directions only - both orthogonal to the plane's normal
                    // by construction) from the plane's own origin to the target absolute (height, plan)
                    // coordinate, so the sample point stays on the group's plane.
                    Point3D samplePoint = new Point3D(
                        origin.X + (dp * tangentUnit.X) + (dh * upUnit.X),
                        origin.Y + (dp * tangentUnit.Y) + (dh * upUnit.Y),
                        origin.Z + (dp * tangentUnit.Z) + (dh * upUnit.Z));

                    Geometry.Planar.Point2D point2D = referencePlane.Convert(samplePoint);
                    if (point2D == null)
                    {
                        continue;
                    }

                    foreach (Geometry.Planar.Face2D face2D in face2Ds)
                    {
                        if (Geometry.Planar.Query.Inside(face2D, point2D, tolerance) || face2D.On(point2D, tolerance))
                        {
                            covered++;
                            break;
                        }
                    }
                }
            }

            return total == 0 ? 0 : (double)covered / total;
        }

        /// <summary>Groups <paramref name="face3Ds"/> by shared infinite plane (parallel normal within 0.99 dot
        /// product, and within 0.05 m of the same plane offset - the same "same plane" tolerances
        /// <see cref="IsRepresented"/> already uses) - so a single physical partition exported as several
        /// coplanar fragments (e.g. split at a door head) is measured as ONE element
        /// rather than each fragment independently. A face with no plane starts its own singleton group.</summary>
        private static List<List<Face3D>> GroupCoplanarFaces(List<Face3D> face3Ds)
        {
            List<List<Face3D>> groups = new List<List<Face3D>>();
            List<Plane> groupPlanes = new List<Plane>();

            foreach (Face3D face3D in face3Ds ?? new List<Face3D>())
            {
                Plane plane = face3D?.GetPlane();
                Vector3D normal = plane?.Normal?.Unit;
                if (normal == null)
                {
                    groups.Add(new List<Face3D> { face3D });
                    groupPlanes.Add(null);
                    continue;
                }

                int matchIndex = -1;
                for (int i = 0; i < groupPlanes.Count; i++)
                {
                    Plane groupPlane = groupPlanes[i];
                    Vector3D groupNormal = groupPlane?.Normal?.Unit;
                    if (groupNormal == null || System.Math.Abs(normal.DotProduct(groupNormal)) < 0.99)
                    {
                        continue; // not parallel - a different orientation
                    }

                    if (System.Math.Abs(plane.Distance(groupPlane.Origin)) > 0.05)
                    {
                        continue; // parallel but a different (offset) plane
                    }

                    matchIndex = i;
                    break;
                }

                if (matchIndex >= 0)
                {
                    groups[matchIndex].Add(face3D);
                }
                else
                {
                    groups.Add(new List<Face3D> { face3D });
                    groupPlanes.Add(plane);
                }
            }

            return groups;
        }

        /// <summary>The min/max of every boundary vertex of <paramref name="face3D"/> dotted with
        /// <paramref name="direction"/> - the exact support of the face's actual shape along that direction
        /// (never a bounding box's, which is only tight when the shape happens to be axis-aligned to it).</summary>
        private static bool TryVertexExtent(Face3D face3D, Vector3D direction, out double min, out double max)
        {
            min = double.PositiveInfinity;
            max = double.NegativeInfinity;
            List<Point3D> point3Ds = (face3D?.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
            if (point3Ds == null || point3Ds.Count == 0)
            {
                return false;
            }

            foreach (Point3D point3D in point3Ds)
            {
                double d = (point3D.X * direction.X) + (point3D.Y * direction.Y) + (point3D.Z * direction.Z);
                min = System.Math.Min(min, d);
                max = System.Math.Max(max, d);
            }

            return true;
        }

        /// <summary>The min/max of every boundary vertex across all of <paramref name="shell"/>'s faces dotted
        /// with <paramref name="direction"/> - the cell's true extent along that direction.</summary>
        private static bool TryVertexExtent(Shell shell, Vector3D direction, out double min, out double max)
        {
            min = double.PositiveInfinity;
            max = double.NegativeInfinity;
            bool any = false;
            foreach (Face3D face3D in shell?.Face3Ds ?? new List<Face3D>())
            {
                if (TryVertexExtent(face3D, direction, out double faceMin, out double faceMax))
                {
                    any = true;
                    min = System.Math.Min(min, faceMin);
                    max = System.Math.Max(max, faceMax);
                }
            }

            return any;
        }

        /// <summary>
        /// Step 1 - clean bucket (managed, native-free). Produces clean single panels: each panel is reduced to
        /// its external shape (internal openings stripped), within-bucket near-parallel lower-weight panels are
        /// projected onto their backer plane, then coplanar faces - including a smaller panel contained in a
        /// larger one - are merged via the managed union. The output feeds Step 2 (fill/extend), or is returned
        /// as-is when only cleaning is wanted (<see cref="StopAfterClean"/>).
        /// <para>
        /// As of Phase 2 the body lives in <see cref="SnapStage"/> (which additionally attributes each clean
        /// face to its source panels so <c>MaxExtend</c> is carried by identity); this static remains as the
        /// public, geometry-only entry point and delegates there, returning the same faces it always did.
        /// </para>
        /// </summary>
        public static List<Face3D> CleanBucket(List<SnappedPanel> panels, double toleranceAngle, double toleranceArcAngle, double toleranceDistance, double verticalAngleTolerance = 20 * (System.Math.PI / 180), double alignColinearOffset = 0.3, double normalizeCapOffset = 0.3)
        {
            if (panels == null || panels.Count == 0)
            {
                return new List<Face3D>();
            }

            ToleranceBudget tolerances = new ToleranceBudget
            {
                Angle = toleranceAngle,
                ArcAngle = toleranceArcAngle,
                Distance = toleranceDistance,
                VerticalAngle = verticalAngleTolerance
            };

            return SnapStage.Clean(panels, tolerances, alignColinearOffset, normalizeCapOffset).CleanFace3Ds;
        }

        /// <summary>
        /// Walls first - close the plan loop. Grow each (vertical) wall sideways along its own axis until
        /// each end runs into the next wall it points at, so the X/Y gaps between wall ends close into
        /// corners (the up/down <see cref="Extend"/> cannot touch these - it only moves a wall's top and
        /// base). Each end is handled independently: it extends only as far as the nearest other wall its
        /// axis crosses within that wall's own <c>MaxExtension</c> reach (the Solver's
        /// <c>SolverParameter.MaxExtend</c> - a different reach per direction, and per panel), plus a small
        /// <paramref name="overshoot"/> so the native trim cuts the corner cleanly. A wall whose
        /// <c>MaxExtension</c> is non-positive is not extended at all; an end with no wall in reach, and a
        /// wall parallel to its neighbour, are left where they are. Walls are matched in plan (XY), each against the walls that
        /// stand beside it at some height (<see cref="StandBeside"/>). A wall of another storey is not a neighbour: one standing on
        /// the same line counted as meeting an end, which then stayed short of its own corner (SAM-BIM/SAM_OCCT#93).
        /// </summary>
        public static void ExtendWalls(List<SnappedPanel> panels, double verticalAngleTolerance, double overshoot, double toleranceDistance, List<ExtendRecord> records = null)
        {
            if (panels == null || panels.Count < 2)
            {
                return;
            }

            // Collect the walls and their foot segments (axis + plan footprint) once, up front, so every
            // reach is measured against the original wall lines (deterministic, order-independent).
            List<SnappedPanel> walls = new List<SnappedPanel>();
            List<Segment3D> feet = new List<Segment3D>();
            List<int> wallPanelIndices = new List<int>(); // position in `panels` (= SnappedPanels), for E3 records
            for (int panelIndex = 0; panelIndex < panels.Count; panelIndex++)
            {
                SnappedPanel panel = panels[panelIndex];
                if (!panel.IsVertical(verticalAngleTolerance))
                {
                    continue; // only walls run along the plan; floors/roofs are the caps
                }

                Segment3D foot = panel.GetBaseSegment(toleranceDistance);
                if (foot == null)
                {
                    continue;
                }

                walls.Add(panel);
                feet.Add(foot);
                wallPanelIndices.Add(panelIndex);
            }

            if (walls.Count < 2)
            {
                return;
            }

            // Hand the wall foot-lines (in plan) to the proven 2D ExtensionSolver: it builds each end's
            // extension reach (capped at min(MaxExtension, length * ExtensionLimitLengthRatio)), registers
            // the intersections of every extended end against every other wall, and greedily resolves each
            // naked end to the cheapest junction - extending BOTH walls to a shared corner where neither
            // currently reaches the other, and trimming overshoots. This closes L-corners and T-junctions
            // the old per-end ray scan (which only reached a wall it already crossed) left open.
            List<Geometry.Planar.Segment2D> lines = new List<Geometry.Planar.Segment2D>(walls.Count);
            List<double> maxExtensions = new List<double>(walls.Count);
            foreach (Segment3D foot in feet)
            {
                Point3D s = foot.GetStart();
                Point3D e = foot.GetEnd();
                lines.Add(new Geometry.Planar.Segment2D(new Geometry.Planar.Point2D(s.X, s.Y), new Geometry.Planar.Point2D(e.X, e.Y)));
            }

            foreach (SnappedPanel wall in walls)
            {
                maxExtensions.Add(System.Math.Max(0, wall.MaxExtension));
            }

            // Real decision point (P3 §5.4): a wall whose own length caps its lateral reach
            // (EXTENSION_LIMIT_LENGTH_RATIO) at or below tolerance cannot move regardless of MaxExtend -
            // recorded once per such wall (both plan ends) rather than silently falling through to the
            // generic "unchanged" branch below.
            bool[] lengthCapped = new bool[walls.Count];
            if (records != null)
            {
                for (int i = 0; i < walls.Count; i++)
                {
                    double length = lines[i].GetLength();
                    double cap = System.Math.Min(maxExtensions[i], length * EXTENSION_LIMIT_LENGTH_RATIO);
                    if (cap > toleranceDistance)
                    {
                        continue;
                    }

                    lengthCapped[i] = true;
                    string detail = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "length {0:0.###} m x ratio {1:0.##} = {2:0.###} m reach", length, EXTENSION_LIMIT_LENGTH_RATIO, cap);
                    Geometry.Planar.Point2D start2D = lines[i].GetStart();
                    Geometry.Planar.Point2D end2D = lines[i].GetEnd();
                    double baseZ = feet[i].GetStart().Z;
                    records.Add(ExtendRecord.Skip(wallPanelIndices[i], RepresentativeSource(walls[i]), ExtendOperationKind.PlanStart, ExtendSkipReason.CappedByLengthRatio, detail, new Point3D(start2D.X, start2D.Y, baseZ)));
                    records.Add(ExtendRecord.Skip(wallPanelIndices[i], RepresentativeSource(walls[i]), ExtendOperationKind.PlanEnd, ExtendSkipReason.CappedByLengthRatio, detail, new Point3D(end2D.X, end2D.Y, baseZ)));
                }
            }

            // Each wall is solved together with the walls beside it. Walls with the same neighbours share one solve, so a model of
            // one storey is solved once, as a whole.
            List<BoundingBox3D> boxes = walls.ConvertAll(x => x.GetBoundingBox());
            Dictionary<string, List<Geometry.Planar.Segment2D>> solves = new Dictionary<string, List<Geometry.Planar.Segment2D>>();
            List<Geometry.Planar.Segment2D> resolved = new List<Geometry.Planar.Segment2D>(walls.Count);
            List<List<int>> neighbours = new List<List<int>>(walls.Count);
            for (int i = 0; i < walls.Count; i++)
            {
                List<int> members = Enumerable.Range(0, walls.Count).Where(k => k == i || StandBeside(boxes[i], boxes[k])).ToList();
                string key = string.Join(",", members);
                if (!solves.TryGetValue(key, out List<Geometry.Planar.Segment2D> solve))
                {
                    try
                    {
                        solve = new global::SAM.Geometry.Solver.ExtensionSolver(members.ConvertAll(k => lines[k]), members.ConvertAll(k => maxExtensions[k]), toleranceDistance).Solve();
                    }
                    catch
                    {
                        solve = null; // never let the plan-loop close abort the solve
                    }

                    solves[key] = solve;
                }

                resolved.Add(solve == null || solve.Count != members.Count ? null : solve[members.IndexOf(i)]);
                neighbours.Add(members);
            }

            for (int i = 0; i < walls.Count; i++)
            {
                Geometry.Planar.Segment2D original = lines[i];
                Geometry.Planar.Segment2D result = resolved[i];
                if (result == null)
                {
                    continue;
                }

                Geometry.Planar.Point2D oStart = original.GetStart();
                Geometry.Planar.Point2D oEnd = original.GetEnd();
                Geometry.Planar.Point2D rStart = result.GetStart();
                Geometry.Planar.Point2D rEnd = result.GetEnd();

                // Unchanged within tolerance -> leave the wall exactly where it was (no needless move).
                if (rStart.Distance(oStart) <= toleranceDistance && rEnd.Distance(oEnd) <= toleranceDistance)
                {
                    if (records != null && !lengthCapped[i])
                    {
                        RecordUnchangedPlanEnds(records, walls[i], wallPanelIndices[i], oStart, oEnd, neighbours[i].IndexOf(i), neighbours[i].ConvertAll(k => lines[k]), feet[i].GetStart().Z, maxExtensions[i], toleranceDistance);
                    }

                    continue;
                }

                // Over-extend the ends that grew (not the trimmed ones) by the overshoot, so the native
                // MakerVolume gets a clean crossing at the corner rather than an exact touch.
                double length = original.GetLength();
                if (length <= toleranceDistance)
                {
                    continue;
                }

                double ux = (oEnd.X - oStart.X) / length;
                double uy = (oEnd.Y - oStart.Y) / length;
                double startParam = (rStart.X - oStart.X) * ux + (rStart.Y - oStart.Y) * uy; // <0 => start end extended
                double endParam = (rEnd.X - oStart.X) * ux + (rEnd.Y - oStart.Y) * uy;       // >length => end end extended

                double nsX = rStart.X, nsY = rStart.Y, neX = rEnd.X, neY = rEnd.Y;
                double startOvershoot = 0, endOvershoot = 0;
                bool startShallow = false, endShallow = false;
                if (overshoot > toleranceDistance && startParam < -toleranceDistance)
                {
                    if (MeetsOnlyShallowWalls(rStart, i, ux, uy, lines, resolved, toleranceDistance))
                    {
                        startShallow = true; // ends on the junction: see MeetsOnlyShallowWalls
                    }
                    else
                    {
                        startOvershoot = overshoot;
                        nsX -= ux * overshoot;
                        nsY -= uy * overshoot;
                    }
                }

                if (overshoot > toleranceDistance && endParam > length + toleranceDistance)
                {
                    if (MeetsOnlyShallowWalls(rEnd, i, ux, uy, lines, resolved, toleranceDistance))
                    {
                        endShallow = true;
                    }
                    else
                    {
                        endOvershoot = overshoot;
                        neX += ux * overshoot;
                        neY += uy * overshoot;
                    }
                }

                bool changed = walls[i].SetVerticalFootprint(new Geometry.Planar.Point2D(nsX, nsY), new Geometry.Planar.Point2D(neX, neY), toleranceDistance);

                if (records != null && changed)
                {
                    RecordPlanFootprintMoves(records, walls[i], wallPanelIndices[i], oStart, oEnd, ux, uy, length,
                        nsX, nsY, neX, neY, startParam, endParam, feet[i].GetStart().Z, startOvershoot, endOvershoot, startShallow, endShallow, toleranceDistance);
                }
            }
        }

        /// <summary>True when two walls share more height than a slab takes (<see cref="OPPOSED_PARTITION_MAX_SEPARATION"/>), or more
        /// than half of the lower one: they stand beside each other and can meet at a corner. Walls of consecutive storeys overlap by
        /// a slab at most.</summary>
        internal static bool StandBeside(BoundingBox3D a, BoundingBox3D b)
        {
            if (a == null || b == null)
            {
                return false;
            }

            double shared = System.Math.Min(a.Max.Z, b.Max.Z) - System.Math.Max(a.Min.Z, b.Min.Z);
            double lower = System.Math.Min(a.Max.Z - a.Min.Z, b.Max.Z - b.Min.Z);
            return shared > System.Math.Min(OPPOSED_PARTITION_MAX_SEPARATION, 0.5 * lower);
        }

        /// <summary>
        /// True when a grown plan end, already solved onto its junction, meets only walls that cross its line at less
        /// than <see cref="SHALLOW_JUNCTION_MAX_ANGLE"/> (and at least one). The extend overshoot gives the native
        /// build a clean crossing, but past a shallow joint the tip lies <c>overshoot x sin(angle)</c> clear of the
        /// target wall (1.9 mm at 2.15 degrees and 0.05 m): neither a crossing nor a touch, and the build
        /// then joined the cells on either side of the wall (Softhouse R, houses A and B). Such an end stops
        /// on the junction the 2D solver found. An end that also meets a steeper wall keeps its overshoot.
        /// The walls are those whose line (resolved or original) passes through the end within the distance
        /// tolerance; plan only, like the rest of <see cref="ExtendWalls"/>.
        /// </summary>
        private static bool MeetsOnlyShallowWalls(
            Geometry.Planar.Point2D end, int self, double ux, double uy,
            List<Geometry.Planar.Segment2D> lines, List<Geometry.Planar.Segment2D> resolved, double toleranceDistance)
        {
            bool any = false;
            for (int k = 0; k < lines.Count; k++)
            {
                if (k == self)
                {
                    continue;
                }

                Geometry.Planar.Segment2D line = lines[k];
                Geometry.Planar.Segment2D grown = resolved[k] ?? line;
                if (!PlanLineThrough(end, line, toleranceDistance) && !PlanLineThrough(end, grown, toleranceDistance))
                {
                    continue;
                }

                Geometry.Planar.Point2D a = line.GetStart();
                Geometry.Planar.Point2D b = line.GetEnd();
                double length = line.GetLength();
                if (length <= toleranceDistance)
                {
                    continue;
                }

                // Acute angle between the two lines, from the sine (stable at small angles, unlike acos).
                double cross = System.Math.Abs((ux * (b.Y - a.Y)) - (uy * (b.X - a.X))) / length;
                double dot = System.Math.Abs((ux * (b.X - a.X)) + (uy * (b.Y - a.Y))) / length;
                if (System.Math.Atan2(cross, dot) >= SHALLOW_JUNCTION_MAX_ANGLE)
                {
                    return false;
                }

                any = true;
            }

            return any;
        }

        private static bool PlanLineThrough(Geometry.Planar.Point2D point, Geometry.Planar.Segment2D segment, double toleranceDistance)
        {
            Geometry.Planar.Point2D a = segment.GetStart();
            Geometry.Planar.Point2D b = segment.GetEnd();
            return PlanDistancePointToSegment(point.X, point.Y, a.X, a.Y, b.X, b.Y) <= toleranceDistance;
        }

        /// <summary>Real decision point (P3 §5.4) for a plan end the 2D plan-loop solver left exactly where it
        /// was: per end, either it already touches another wall's line within tolerance
        /// (<see cref="ExtendSkipReason.AlreadyMeetsTarget"/>), or no other wall's line lies within this
        /// wall's own reach at all (<see cref="ExtendSkipReason.NoTargetWithinReach"/>). Recording only.</summary>
        private static void RecordUnchangedPlanEnds(
            List<ExtendRecord> records, SnappedPanel wall, int panelIndex,
            Geometry.Planar.Point2D oStart, Geometry.Planar.Point2D oEnd,
            int self, List<Geometry.Planar.Segment2D> lines, double baseZ, double reach, double toleranceDistance)
        {
            RecordUnchangedPlanEnd(records, wall, panelIndex, oStart, ExtendOperationKind.PlanStart, self, lines, baseZ, reach, toleranceDistance);
            RecordUnchangedPlanEnd(records, wall, panelIndex, oEnd, ExtendOperationKind.PlanEnd, self, lines, baseZ, reach, toleranceDistance);
        }

        private static void RecordUnchangedPlanEnd(
            List<ExtendRecord> records, SnappedPanel wall, int panelIndex, Geometry.Planar.Point2D endpoint,
            ExtendOperationKind kind, int self, List<Geometry.Planar.Segment2D> lines, double baseZ, double reach, double toleranceDistance)
        {
            double nearest = double.MaxValue;
            for (int k = 0; k < lines.Count; k++)
            {
                if (k == self)
                {
                    continue;
                }

                Geometry.Planar.Point2D a = lines[k].GetStart();
                Geometry.Planar.Point2D b = lines[k].GetEnd();
                double distance = PlanDistancePointToSegment(endpoint.X, endpoint.Y, a.X, a.Y, b.X, b.Y);
                if (distance < nearest)
                {
                    nearest = distance;
                }
            }

            Point3D at = new Point3D(endpoint.X, endpoint.Y, baseZ);
            if (nearest <= toleranceDistance)
            {
                records.Add(ExtendRecord.Skip(panelIndex, RepresentativeSource(wall), kind, ExtendSkipReason.AlreadyMeetsTarget,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture, "already meets a neighbouring wall within {0:0.###} m", toleranceDistance), at));
            }
            else
            {
                records.Add(ExtendRecord.Skip(panelIndex, RepresentativeSource(wall), kind, ExtendSkipReason.NoTargetWithinReach,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture, "nearest wall {0:0.###} m away, reach {1:0.###} m", nearest == double.MaxValue ? -1 : nearest, reach), at));
            }
        }

        /// <summary>E3 observability for a lateral foot move (<see cref="SnappedPanel.SetVerticalFootprint"/>):
        /// emits one <see cref="ExtendRecord"/> per plan end that actually moved (start and/or end), measured as
        /// the plan parameter along the wall axis relative to the original start. The lateral-capped flag is set
        /// when an EXTENDED end reached the wall's extension cap <c>min(MaxExtend, 0.49 * length)</c> (the same
        /// cap the 2D <c>ExtensionSolver</c> enforces); a trimmed (inward) end is never capped and carries no
        /// overshoot. Recording only.</summary>
        private static void RecordPlanFootprintMoves(
            List<ExtendRecord> records, SnappedPanel wall, int panelIndex,
            Geometry.Planar.Point2D oStart, Geometry.Planar.Point2D oEnd,
            double ux, double uy, double length,
            double nsX, double nsY, double neX, double neY,
            double startParam, double endParam, double baseZ,
            double startOvershoot, double endOvershoot, bool startShallow, bool endShallow, double toleranceDistance)
        {
            int sourceIndex = RepresentativeSource(wall);
            double cap = System.Math.Min(System.Math.Max(0, wall.MaxExtension), length * EXTENSION_LIMIT_LENGTH_RATIO);

            // Applied plan parameters (post-overshoot), relative to the original start along the wall axis.
            double nsParam = (nsX - oStart.X) * ux + (nsY - oStart.Y) * uy;
            double neParam = (neX - oStart.X) * ux + (neY - oStart.Y) * uy;

            // START end (original plan parameter 0). Extended when the resolved start moved past the original.
            if (System.Math.Abs(nsParam) > toleranceDistance)
            {
                bool extended = startParam < -toleranceDistance;
                double extensionDistance = extended ? -startParam : 0;
                bool capped = extended && cap > toleranceDistance && extensionDistance >= cap - toleranceDistance;
                ExtendRecord record = new ExtendRecord(
                    panelIndex, sourceIndex, ExtendOperationKind.PlanStart,
                    0, nsParam, "plan",
                    new Point3D(oStart.X, oStart.Y, baseZ), new Point3D(nsX, nsY, baseZ),
                    -1, -1, "walls", startShallow ? ShallowJunctionDescription : "2D plan-loop junction",
                    startOvershoot,
                    capped);
                AddLateralRiskFlags(record, wall, extended, extensionDistance, cap, length);
                records.Add(record);
            }

            // END end (original plan parameter == length).
            if (System.Math.Abs(neParam - length) > toleranceDistance)
            {
                bool extended = endParam > length + toleranceDistance;
                double extensionDistance = extended ? endParam - length : 0;
                bool capped = extended && cap > toleranceDistance && extensionDistance >= cap - toleranceDistance;
                ExtendRecord record = new ExtendRecord(
                    panelIndex, sourceIndex, ExtendOperationKind.PlanEnd,
                    length, neParam, "plan",
                    new Point3D(oEnd.X, oEnd.Y, baseZ), new Point3D(neX, neY, baseZ),
                    -1, -1, "walls", endShallow ? ShallowJunctionDescription : "2D plan-loop junction",
                    endOvershoot,
                    capped);
                AddLateralRiskFlags(record, wall, extended, extensionDistance, cap, length);
                records.Add(record);
            }
        }

        private const string ShallowJunctionDescription = "2D plan-loop junction (shallow, no overshoot)";

        /// <summary>P3 §5.5: metadata on an applied lateral (wall-to-wall) move - near its available reach
        /// (<see cref="ExtendRiskFlag.NearReachLimit"/>, &gt;= 90% of <paramref name="cap"/>), and, when it
        /// actually reached the cap, WHICH term bound it - the panel's own <c>MaxExtend</c>
        /// (<see cref="ExtendRiskFlag.MaxExtendLimited"/>) or the length-ratio cap
        /// (<see cref="ExtendRiskFlag.LengthRatioLimited"/>).</summary>
        private static void AddLateralRiskFlags(ExtendRecord record, SnappedPanel wall, bool extended, double extensionDistance, double cap, double length)
        {
            if (!extended || cap <= 0)
            {
                return;
            }

            if (extensionDistance >= 0.9 * cap)
            {
                record.AddRisk(ExtendRiskFlag.NearReachLimit);
            }

            if (extensionDistance >= cap - Core.Tolerance.Distance)
            {
                double maxExtensionTerm = System.Math.Max(0, wall.MaxExtension);
                double lengthRatioTerm = length * EXTENSION_LIMIT_LENGTH_RATIO;
                record.AddRisk(maxExtensionTerm <= lengthRatioTerm ? ExtendRiskFlag.MaxExtendLimited : ExtendRiskFlag.LengthRatioLimited);
            }
        }

        /// <summary>The panel's representative source-face index (its first <see cref="SnappedPanel.SourceIndices"/>)
        /// for an <see cref="ExtendRecord"/>; -1 when it carries none. On the managed path this is the CLEAN-face
        /// ordinal (see <see cref="Register"/>); <see cref="RemapExtendRecordSourceIndices"/> converts it to the
        /// original input source index once conditioning is done.</summary>
        private static int RepresentativeSource(SnappedPanel panel)
        {
            List<int> sourceIndices = panel?.SourceIndices;
            return sourceIndices != null && sourceIndices.Count > 0 ? sourceIndices[0] : -1;
        }

        /// <summary>Remaps every record's <see cref="ExtendRecord.SourceIndex"/>/<see cref="ExtendRecord.TargetSourceIndex"/>
        /// from the CLEAN-face ordinal it was emitted with to the ORIGINAL input source index, via the snap
        /// stage's per-clean-face attribution (<c>SnapStage.Result.SourceIndicesPerFace</c>, index-aligned to the
        /// clean faces the panels were registered from). A clean face is dropped/merged from one or more input
        /// sources; the representative is the first. Leaves an index untouched when there is no attribution to
        /// map it through (keeps -1 as -1). Recording-only.</summary>
        private static void RemapExtendRecordSourceIndices(List<ExtendRecord> records, List<List<int>> sourceIndicesPerFace)
        {
            if (records == null)
            {
                return;
            }

            foreach (ExtendRecord record in records)
            {
                if (record == null)
                {
                    continue;
                }

                record.SourceIndex = MapCleanOrdinalToSource(record.SourceIndex, sourceIndicesPerFace);
                record.TargetSourceIndex = MapCleanOrdinalToSource(record.TargetSourceIndex, sourceIndicesPerFace);
            }
        }

        /// <summary>The representative original input source index for a clean-face ordinal (first of its
        /// <c>SourceIndicesPerFace</c> entry); -1 when the ordinal is -1, out of range, or has no recorded
        /// source.</summary>
        private static int MapCleanOrdinalToSource(int cleanOrdinal, List<List<int>> sourceIndicesPerFace)
        {
            if (cleanOrdinal < 0 || sourceIndicesPerFace == null || cleanOrdinal >= sourceIndicesPerFace.Count)
            {
                return -1;
            }

            List<int> sources = sourceIndicesPerFace[cleanOrdinal];
            return sources != null && sources.Count > 0 ? sources[0] : -1;
        }

        /// <summary>
        /// Plan-closure diagnostic. For each wall (vertical panel), checks whether each of its two foot
        /// endpoints is met by another wall in plan (XY) - i.e. some other wall's foot passes within
        /// <paramref name="connectionTolerance"/> of the endpoint (an L-corner, a T-junction, or a crossing).
        /// An endpoint no wall meets is "open": the wall loop does not close there, so a floor/roof cannot
        /// fill into a closed polysurface around it. Returns the open endpoint locations (the corners to fix)
        /// and, via <paramref name="openWallFace3Ds"/>, the wall faces that own at least one open end (the
        /// panels to upgrade - raise MaxExtend or bucket size). This is the managed, native-free analogue of
        /// the 2D solver's naked-node marking, and the signal a future auto-tune would escalate on.
        /// </summary>
        public static List<Point3D> OpenWallEnds(List<SnappedPanel> panels, double verticalAngleTolerance, double connectionTolerance, double toleranceDistance, out List<Face3D> openWallFace3Ds)
        {
            List<Point3D> openEnds = new List<Point3D>();
            openWallFace3Ds = new List<Face3D>();
            if (panels == null || panels.Count == 0)
            {
                return openEnds;
            }

            // Collect the walls and their plan feet once.
            List<SnappedPanel> walls = new List<SnappedPanel>();
            List<Segment3D> feet = new List<Segment3D>();
            foreach (SnappedPanel panel in panels)
            {
                if (!panel.IsVertical(verticalAngleTolerance))
                {
                    continue;
                }

                Segment3D foot = panel.GetBaseSegment(toleranceDistance);
                if (foot == null)
                {
                    continue;
                }

                walls.Add(panel);
                feet.Add(foot);
            }

            for (int i = 0; i < walls.Count; i++)
            {
                Point3D start = feet[i].GetStart();
                Point3D end = feet[i].GetEnd();

                bool startOpen = !EndMetByAnotherWall(start, i, feet, connectionTolerance);
                bool endOpen = !EndMetByAnotherWall(end, i, feet, connectionTolerance);

                if (startOpen)
                {
                    openEnds.Add(start);
                }

                if (endOpen)
                {
                    openEnds.Add(end);
                }

                if ((startOpen || endOpen) && walls[i].Face3D != null)
                {
                    openWallFace3Ds.Add(walls[i].Face3D);
                }
            }

            return openEnds;
        }

        /// <summary>True when some wall other than <paramref name="self"/> passes within
        /// <paramref name="connectionTolerance"/> of the endpoint in plan (XY), so the end is met (closed).</summary>
        private static bool EndMetByAnotherWall(Point3D endpoint, int self, List<Segment3D> feet, double connectionTolerance)
        {
            for (int k = 0; k < feet.Count; k++)
            {
                if (k == self)
                {
                    continue;
                }

                Point3D a = feet[k].GetStart();
                Point3D b = feet[k].GetEnd();
                if (PlanDistancePointToSegment(endpoint.X, endpoint.Y, a.X, a.Y, b.X, b.Y) <= connectionTolerance)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Shortest distance in the XY plane from point (px, py) to the segment (ax, ay)-(bx, by).</summary>
        private static double PlanDistancePointToSegment(double px, double py, double ax, double ay, double bx, double by)
        {
            double ex = bx - ax;
            double ey = by - ay;
            double lengthSquared = ex * ex + ey * ey;
            double t = lengthSquared <= 1e-18 ? 0 : ((px - ax) * ex + (py - ay) * ey) / lengthSquared;
            t = System.Math.Max(0, System.Math.Min(1, t));
            double cx = ax + t * ex;
            double cy = ay + t * ey;
            double dx = px - cx;
            double dy = py - cy;
            return System.Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Managed extend: grow each (vertical) wall up to the nearest cap - the floor or roof that sits above
        /// it and covers it in plan - so the native resolve can trim the wall against that surface and close the
        /// volume. E2 (docs/EXTEND3D_ROBUST_HANDOVER.md): the SELECTION is the pre-E2 nearest-cap-over-the-wall
        /// -centre rule (so rigidly-tilted and flat levels stay byte-identical), but the TARGET is now the
        /// cap's real surface. A cap that is flat relative to the wall (a level floor/ceiling, incl. a tilted
        /// level) still uses the scalar extend to the cap elevation + overshoot; only a cap genuinely PITCHED
        /// relative to the wall (a real sloped roof over a vertical wall) is followed as a sloped plane, so the
        /// wall gains a matching sloped top instead of a flat one at the ridge height - the sloped-roof models
        /// E2 targets. Walls with no cap above (true parapets/outer tops) are left untouched. Vertical reach
        /// stays MaxExtension-UNCAPPED (as before E2 - MaxExtension governs the lateral wall-to-wall reach only;
        /// changing that is out of E2 scope).
        /// </summary>
        public static void Extend(List<SnappedPanel> panels, double verticalAngleTolerance, double overshoot, double toleranceDistance, double roofOvershoot = 0.5, bool includeRoofs = true, List<ExtendRecord> records = null)
        {
            Extend(panels, verticalAngleTolerance, overshoot, toleranceDistance, roofOvershoot, includeRoofs, records, 0);
        }

        /// <param name="levelTravel">How far level grouping may have moved a cap away from the walls standing at it
        /// (<see cref="BucketBetweenLevels"/>): added to a wall's reach to a cap that stops beside it, see <see cref="NearestCoveringCap"/>.</param>
        internal static void Extend(List<SnappedPanel> panels, double verticalAngleTolerance, double overshoot, double toleranceDistance, double roofOvershoot, bool includeRoofs, List<ExtendRecord> records, double levelTravel)
        {
            if (panels == null || panels.Count < 2)
            {
                return;
            }

            List<SnappedPanel> walls = new List<SnappedPanel>();
            List<int> wallPanelIndices = new List<int>();      // position in `panels` per wall, for E3 records
            List<BoundingBox3D> capBoxes = new List<BoundingBox3D>();
            List<Plane> capPlanes = new List<Plane>();
            List<int> capPanelIndices = new List<int>();        // position in `panels` per cap, for E3 records
            List<int> capSourceIndices = new List<int>();       // representative source per cap, for E3 records
            List<Face3D> capFaces = new List<Face3D>();         // actual cap geometry per cap, for the intermediate-level clip
            for (int panelIndex = 0; panelIndex < panels.Count; panelIndex++)
            {
                SnappedPanel panel = panels[panelIndex];
                BoundingBox3D boundingBox3D = panel.GetBoundingBox();
                if (boundingBox3D == null)
                {
                    continue;
                }

                if (panel.IsVertical(verticalAngleTolerance))
                {
                    walls.Add(panel);
                    wallPanelIndices.Add(panelIndex);
                    continue;
                }

                // Floors/flat ceilings are always caps. Sloped roofs are caps only when includeRoofs:
                // a wall under the roof is over-extended past the ridge so the kernel cuts it at the pitch
                // and encloses the under-roof space. With it off, a roof would bury the wall in a tall box.
                bool horizontal = boundingBox3D.Max.Z - boundingBox3D.Min.Z <= toleranceDistance + 0.1;
                if (horizontal || includeRoofs)
                {
                    capBoxes.Add(boundingBox3D);
                    capPlanes.Add(panel.Plane);
                    capPanelIndices.Add(panelIndex);
                    capSourceIndices.Add(RepresentativeSource(panel));
                    capFaces.Add(panel.Face3D);
                }
            }

            // The walls' plan feet and faces before any of them moves, so the crossing walls the clip reads
            // (ClipBeyondIntermediateCaps) do not depend on the order the walls are extended in.
            List<(SnappedPanel Wall, Segment3D Foot, Face3D Face)> wallFeet = walls
                .Select(x => (x, x.GetBaseSegment(toleranceDistance), x.Face3D))
                .Where(x => x.Item2 != null && x.Item3 != null)
                .ToList();

            for (int w = 0; w < walls.Count; w++)
            {
                SnappedPanel wall = walls[w];
                BoundingBox3D wallBox = wall.GetBoundingBox();
                if (wallBox == null)
                {
                    continue;
                }

                ExtendWallToNearestCap(wall, wallBox, capBoxes, capPlanes, overshoot, roofOvershoot, toleranceDistance, true, records, wallPanelIndices[w], capPanelIndices, capSourceIndices, capFaces, wallFeet, levelTravel);
                ExtendWallToNearestCap(wall, wallBox, capBoxes, capPlanes, overshoot, roofOvershoot, toleranceDistance, false, records, wallPanelIndices[w], capPanelIndices, capSourceIndices, capFaces, wallFeet, levelTravel);
            }
        }

        /// <summary>
        /// Extends one wall in one direction (<paramref name="up"/> = to a roof/ceiling above; false = to a
        /// floor below) to the single nearest covering cap over the wall centre. Cap SELECTION is the pre-E2
        /// rule verbatim (nearest cap whose surface over the wall centre clears the wall extreme, whole-wall
        /// plan overlap), so the accepted managed baselines do not move on the fixtures E1 already conditioned.
        /// <para>What E2 changes is the TARGET: a cap that is flat RELATIVE TO THIS WALL (its normal aligned
        /// with the wall's own up-axis - a level floor/ceiling, including a rigidly TILTED level where wall and
        /// slab tilt together) takes the pre-E2 scalar extend to the cap's world extreme + overshoot
        /// (byte-identical - a level cap has a single target elevation). Only a cap genuinely PITCHED relative
        /// to the wall (a real sloped roof over a vertical wall - the case E2 exists for) takes the sloped plane
        /// target, so the wall gains a matching sloped top instead of a flat one at the ridge.</para>
        /// <para>A three-sample / multi-cap covering test (feet + centre, extend to every covering plane) was
        /// implemented and REJECTED: on the rigidly-tilted golden fixtures it selected extra/farther caps in
        /// world-Z and collapsed the managed solve (docs/EXTEND3D_ROBUST_HANDOVER.md E2 review notes). A wall
        /// spanning two roof planes still receives its correct multi-slope top from the native kernel, which
        /// trims it against every roof face in the cell complex.</para>
        /// </summary>
        private static void ExtendWallToNearestCap(SnappedPanel wall, BoundingBox3D wallBox, List<BoundingBox3D> capBoxes, List<Plane> capPlanes, double overshoot, double roofOvershoot, double toleranceDistance, bool up, List<ExtendRecord> records = null, int wallPanelIndex = -1, List<int> capPanelIndices = null, List<int> capSourceIndices = null, List<Face3D> capFaces = null, List<(SnappedPanel Wall, Segment3D Foot, Face3D Face)> wallFeet = null, double levelTravel = 0)
        {
            double wallExtreme = up ? wallBox.Max.Z : wallBox.Min.Z;
            double centreX = 0.5 * (wallBox.Min.X + wallBox.Max.X);
            double centreY = 0.5 * (wallBox.Min.Y + wallBox.Max.Y);

            // A wall whose extreme already passes its cap by no more than the extend overshoot (the state this extend
            // itself leaves a wall in) meets that cap: it is not grown on to the next cap, a storey away - unless the
            // passed caps leave part of the wall uncovered or are a split level beside it (RestsOnPassedCaps).
            int capIndex = NearestCoveringCap(wallBox, centreX, centreY, capBoxes, capPlanes, toleranceDistance, up, wallExtreme, out List<int> passedCaps, overshoot, wall, capFaces, levelTravel);
            if (RestsOnPassedCaps(wall, passedCaps, capIndex, capBoxes, capPlanes, capFaces, overshoot, toleranceDistance, wallFeet))
            {
                records?.Add(ExtendRecord.Skip(
                    wallPanelIndex, RepresentativeSource(wall), up ? ExtendOperationKind.Top : ExtendOperationKind.Bottom,
                    ExtendSkipReason.AlreadyMeetsTarget,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture, "wall {0} {1:0.###} already passes its cap by at most the overshoot ({2:0.###} m)", up ? "top" : "base", wallExtreme, overshoot)));
                return;
            }

            if (capIndex < 0)
            {
                if (records != null)
                {
                    records.Add(ExtendRecord.Skip(
                        wallPanelIndex, RepresentativeSource(wall), up ? ExtendOperationKind.Top : ExtendOperationKind.Bottom,
                        ExtendSkipReason.NoTargetWithinReach,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture, "no cap covers this wall {0}", up ? "above" : "below")));
                }

                return;
            }

            Plane capPlane = capPlanes[capIndex];
            BoundingBox3D capBox = capBoxes[capIndex];
            if (capPlane == null || capBox == null)
            {
                return;
            }

            // Overshoot selection: a thin (flat) cap keeps the small wall overshoot; a thick (sloped/roof)
            // cap on the SCALAR path keeps the larger roof overshoot - E1's flat-at-ridge target needs the
            // wall to clear the whole pitch from below. The PLANE target follows the surface itself, so it
            // needs only the small overshoot to guarantee the kernel intersection (E2 review: the large
            // roof overshoot applied to a surface-following target pierces 0.5 m PAST the roof everywhere,
            // shredding adjacent geometry into naked fragments on the real-export fixtures).
            bool capIsRoof = capBox.Max.Z - capBox.Min.Z > toleranceDistance + 0.1;
            double scalarOvershoot = capIsRoof ? roofOvershoot : overshoot;

            // E3: snapshot the wall's real extreme BEFORE the mutation so the record measures the actual move
            // (the passed wallBox is captured once per wall for cap SELECTION and is stale after the first of
            // the two up/down calls - the fresh box here is the honest from-value).
            BoundingBox3D preBox = records != null ? wall.GetBoundingBox() : null;

            bool flatRelative = IsCapFlatRelativeToWall(wall, capPlane);
            Face3D before = wall.Face3D;
            if (up)
            {
                if (flatRelative)
                {
                    wall.ExtendTopTo(capBox.Max.Z + scalarOvershoot, toleranceDistance);
                }
                else
                {
                    wall.ExtendTopToPlane(capPlane, capBox.Max.Z, overshoot, toleranceDistance);
                }
            }
            else
            {
                if (flatRelative)
                {
                    wall.ExtendBottomTo(capBox.Min.Z - scalarOvershoot, toleranceDistance);
                }
                else
                {
                    wall.ExtendBottomToPlane(capPlane, capBox.Min.Z, overshoot, toleranceDistance);
                }
            }

            bool levelClipFailed = ClipBeyondIntermediateCaps(wall, before, wallBox, capBoxes, capPlanes, capFaces, capIndex, up, overshoot, roofOvershoot, toleranceDistance, wallFeet);

            if (records != null && preBox != null)
            {
                RecordCapExtend(records, wall, wallPanelIndex, preBox, up, capIndex, capBox, capPlane, flatRelative,
                    flatRelative ? scalarOvershoot : overshoot, capPanelIndices, capSourceIndices, toleranceDistance, levelClipFailed);
            }
        }

        /// <summary>
        /// After a vertical extend, removes the area grown past an intermediate level: a flat cap (floor or
        /// ceiling) lying between the wall's opposite extreme and the extend target, over columns of the wall
        /// that do not themselves continue past that level (<see cref="SnappedPanel.ClipBeyondLevels"/>). A wall
        /// merged across storeys extends to its own cap and never through another storey's floor.
        /// <para>Where a level stops the wall is read from the caps' actual geometry beside the wall
        /// (<see cref="SideCoverage"/>); the wall's reach only bounds a move that geometry justifies:</para>
        /// <list type="bullet">
        /// <item>A level is one surface: the caps coplanar with each other (<see cref="SameSurface"/>), their coverage
        /// united. A floor in one piece, in unequal pieces or listed twice covers the wall identically and clips at the
        /// same elevation; caps at different elevations, however close, are different levels.</item>
        /// <item>A column the level covers on neither side of the wall (an opening, a double-height corner) keeps the
        /// extension.</item>
        /// <item>A stretch where the space beside the wall continues past the level to the target
        /// (<see cref="ContinuationStretches"/>: a split level) keeps the extension when the growth past the level is
        /// within the wall's reach (<see cref="SnappedPanel.MaxExtension"/>); a level covering every side the target
        /// covers is a storey of its own and always clips.</item>
        /// <item>A stretch where the wall stops short of a wall crossing it beyond the level keeps the extension up to
        /// that wall's line, within the wall's reach (<see cref="SnappedPanel.ClipBeyondLevels"/>).</item>
        /// </list>
        /// Walls without such a level - every plain rectangle - are left exactly as extended.
        /// </summary>
        /// <returns>True when a clip was required and could not be made (<see cref="SnappedPanel.ClipBeyondLevels"/>
        /// reports it as an Error); the wall is then left as extended.</returns>
        private static bool ClipBeyondIntermediateCaps(SnappedPanel wall, Face3D before, BoundingBox3D wallBox, List<BoundingBox3D> capBoxes, List<Plane> capPlanes, List<Face3D> capFaces, int capIndex, bool up, double band, double roofOvershoot, double toleranceDistance, List<(SnappedPanel Wall, Segment3D Foot, Face3D Face)> wallFeet = null)
        {
            if (before == null || ReferenceEquals(before, wall.Face3D) || capIndex < 0 || capFaces == null || capFaces.Count != capBoxes.Count || capPlanes == null || capPlanes.Count != capBoxes.Count)
            {
                return false;
            }

            WallPlanFrame frame = WallPlanFrame.Create(wall, before, band);
            if (frame == null)
            {
                return false;
            }

            double targetZ = CapZAtPlan(capPlanes[capIndex], frame.CentreX, frame.CentreY, up ? capBoxes[capIndex].Min.Z : capBoxes[capIndex].Max.Z);
            // Where other walls cross this wall's line (plan parameter u) and over which elevations they have material there:
            // the room boundaries the caps' coverage is aligned to (AlignToCrossings), and the junctions ClipBeyondLevels keeps.
            List<(double U, double ZMin, double ZMax, double ReachMin, double ReachMax)> crossings = Crossings(wall, frame, wallFeet, band, toleranceDistance, (capBoxes, capPlanes, capFaces, roofOvershoot));
            (List<(double From, double To)> Minus, List<(double From, double To)> Plus) target = AlignToCrossings(
                LevelCoverage(SameSurfaceCaps(capIndex, capBoxes, capPlanes, frame, toleranceDistance), capBoxes, capFaces, frame, toleranceDistance),
                crossings, wallBox.Min.Z, wallBox.Max.Z, wall.BucketSize, toleranceDistance);

            // The flat caps strictly between the wall's opposite extreme and the target, near the wall in plan.
            List<(int Index, double Z)> intermediate = new List<(int, double)>();
            for (int i = 0; i < capBoxes.Count; i++)
            {
                BoundingBox3D capBox = capBoxes[i];
                if (capBox == null || capFaces[i] == null || capBox.Max.Z - capBox.Min.Z > toleranceDistance + 0.1 || !frame.Near(capBox, toleranceDistance))
                {
                    continue;
                }

                double z = CapZAtPlan(capPlanes[i], frame.CentreX, frame.CentreY, 0.5 * (capBox.Min.Z + capBox.Max.Z));
                bool between = up ? z > wallBox.Min.Z + toleranceDistance && z < targetZ - toleranceDistance : z < wallBox.Max.Z - toleranceDistance && z > targetZ + toleranceDistance;
                if (between)
                {
                    intermediate.Add((i, z));
                }
            }

            List<(double Z, IList<(double From, double To)> Columns, IList<(double U, double ZMin, double ZMax)> Crossings)> levels = new List<(double, IList<(double, double)>, IList<(double, double, double)>)>();
            foreach (List<(int Index, double Z)> level in GroupSameSurface(intermediate, capPlanes, toleranceDistance))
            {
                // The level's extreme towards the wall's own part: the clip never reaches past any of its caps.
                double z = up ? level.Max(x => x.Z) : level.Min(x => x.Z);
                (List<(double From, double To)> Minus, List<(double From, double To)> Plus) coverage = AlignToCrossings(
                    LevelCoverage(level.ConvertAll(x => x.Index), capBoxes, capFaces, frame, toleranceDistance),
                    crossings, wallBox.Min.Z, wallBox.Max.Z, wall.BucketSize, toleranceDistance);

                List<(double From, double To)> columns = PlanIntervals.Union(coverage.Minus, coverage.Plus, toleranceDistance);
                if (System.Math.Abs(targetZ - z) <= wall.MaxExtension + toleranceDistance)
                {
                    columns = PlanIntervals.Difference(columns, ContinuationStretches(coverage, target, toleranceDistance), toleranceDistance);
                }

                if (columns.Count != 0)
                {
                    // The walls crossing the line beyond the level (between it and the target), where the storey beyond
                    // the level has a wall for this one to meet: material at the junction there, not the crossing wall's
                    // overall extent (a wall merged across storeys may meet this line in one storey only). Its material
                    // counts over the elevations it has it; material running to the crossing wall's own base or top
                    // counts on only as far as that wall's own extend is verified to take it (Crossings: its own cap, cut
                    // at a level that clips it at the junction; nowhere when its extend finds no cap).
                    double beyondFrom = up ? z : targetZ, beyondTo = up ? targetZ : z;
                    List<(double U, double ZMin, double ZMax)> junctionCrossings = crossings
                        .Where(x => System.Math.Min(x.ZMax, beyondTo) - System.Math.Max(x.ZMin, beyondFrom) > band + toleranceDistance)
                        .Select(x => (x.U, x.ReachMin, x.ReachMax))
                        .ToList();
                    levels.Add((z, columns, junctionCrossings));
                }
            }

            bool failed = false;
            if (levels.Count != 0)
            {
                wall.ClipBeyondLevels(before, levels, up, band, toleranceDistance, out failed);
            }

            return failed;
        }

        /// <summary>
        /// Aligns a level's coverage of the wall line to the room boundaries: an end of a covered stretch within the
        /// wall's capture half-width (<paramref name="capture"/>) of a wall crossing the line where this wall stands
        /// (with material at the junction within its elevations <paramref name="zMin"/>..<paramref name="zMax"/>,
        /// <see cref="Crossings"/>) is moved onto that wall's line. Caps are modelled to the faces of the walls that bound
        /// them, half a wall short of (or past) the crossing wall's line; read as they are, the clip would step a wall's
        /// base or top a few centimetres beside the junction, leaving an open sliver there.
        /// </summary>
        private static (List<(double From, double To)> Minus, List<(double From, double To)> Plus) AlignToCrossings((List<(double From, double To)> Minus, List<(double From, double To)> Plus) coverage, List<(double U, double ZMin, double ZMax, double ReachMin, double ReachMax)> crossings, double zMin, double zMax, double capture, double toleranceDistance)
        {
            List<double> us = (crossings ?? new List<(double, double, double, double, double)>())
                .Where(x => System.Math.Min(x.ZMax, zMax) - System.Math.Max(x.ZMin, zMin) > toleranceDistance)
                .Select(x => x.U)
                .ToList();
            if (us.Count == 0)
            {
                return coverage;
            }

            double Snap(double u)
            {
                double nearest = us.OrderBy(x => System.Math.Abs(x - u)).First();
                return System.Math.Abs(nearest - u) <= capture + toleranceDistance ? nearest : u;
            }

            List<(double From, double To)> Align(List<(double From, double To)> intervals) =>
                PlanIntervals.Normalise(intervals.Select(x => (Snap(x.From), Snap(x.To))), toleranceDistance);

            return (Align(coverage.Minus), Align(coverage.Plus));
        }

        /// <summary>
        /// The other walls whose plan foot meets this wall's line (within <paramref name="band"/> of the foot's ends): the
        /// plan parameter u of the meeting point and each stretch of elevations over which the crossing wall has material
        /// at the meeting point (<see cref="MaterialAtJunction"/>), and how far below and above that stretch the crossing
        /// wall's own extend is verified to take that material (<see cref="CrossingReach"/>; the stretch itself unless it
        /// runs to the crossing wall's own base or top and <paramref name="caps"/> are given). The foot is the crossing
        /// wall's whole plan extent; its material at the junction is what tells whether it meets this wall's line in a
        /// storey: a wall merged across storeys whose other storey stops short of the line, or an opening at the junction,
        /// gives no material there. A wall parallel to the line never crosses it.
        /// </summary>
        private static List<(double U, double ZMin, double ZMax, double ReachMin, double ReachMax)> Crossings(SnappedPanel wall, WallPlanFrame frame, List<(SnappedPanel Wall, Segment3D Foot, Face3D Face)> wallFeet, double band, double toleranceDistance, (List<BoundingBox3D> Boxes, List<Plane> Planes, List<Face3D> Faces, double RoofOvershoot)? caps = null)
        {
            List<(double U, double ZMin, double ZMax, double ReachMin, double ReachMax)> result = new List<(double, double, double, double, double)>();
            foreach ((SnappedPanel other, Segment3D foot, Face3D face3D) in wallFeet ?? new List<(SnappedPanel, Segment3D, Face3D)>())
            {
                BoundingBox3D box = face3D?.GetBoundingBox();
                if (ReferenceEquals(other, wall) || foot == null || box == null)
                {
                    continue;
                }

                Point3D a = foot.GetStart(), b = foot.GetEnd();
                double uA = a.X * frame.U.X + a.Y * frame.U.Y, wA = a.X * frame.W.X + a.Y * frame.W.Y;
                double uB = b.X * frame.U.X + b.Y * frame.U.Y, wB = b.X * frame.W.X + b.Y * frame.W.Y;
                double length = System.Math.Sqrt((uB - uA) * (uB - uA) + (wB - wA) * (wB - wA));
                if (length <= toleranceDistance || System.Math.Abs(wB - wA) <= toleranceDistance)
                {
                    continue;
                }

                double t = (frame.Line - wA) / (wB - wA);
                double slack = (band + toleranceDistance) / length;
                if (t < -slack || t > 1 + slack)
                {
                    continue;
                }

                // The meeting point in plan, and the crossing wall's material within the band of it along its plan axis.
                double planLength = System.Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                if (planLength <= toleranceDistance)
                {
                    continue;
                }

                Vector3D along = new Vector3D((b.X - a.X) / planLength, (b.Y - a.Y) / planLength, 0);
                Point3D meeting = new Point3D(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y), 0);
                foreach ((double zMin, double zMax) in MaterialAtJunction(face3D, meeting, along, band + toleranceDistance, toleranceDistance))
                {
                    double reachMin = caps.HasValue && zMin <= box.Min.Z + toleranceDistance ? CrossingReach(other, face3D, box, meeting, false, caps.Value, band, toleranceDistance) : zMin;
                    double reachMax = caps.HasValue && zMax >= box.Max.Z - toleranceDistance ? CrossingReach(other, face3D, box, meeting, true, caps.Value, band, toleranceDistance) : zMax;
                    result.Add((uA + t * (uB - uA), zMin, zMax, System.Math.Min(zMin, reachMin), System.Math.Max(zMax, reachMax)));
                }
            }

            return result;
        }

        /// <summary>
        /// How far a crossing wall's own vertical extend is verified to take its material at a junction past its own base
        /// (<paramref name="up"/> false) or top (true), read from the caps as <see cref="ExtendWallToNearestCap"/> reads them
        /// for that wall (<paramref name="face3D"/> and <paramref name="box"/> are its geometry before any wall moves):
        /// <list type="bullet">
        /// <item>its extreme already passes a cap by at most the overshoot (<paramref name="band"/>): that cap plus the
        /// overshoot - where the wall rests, or where that cap clips it;</item>
        /// <item>otherwise the cap it is extended to, plus that extend's overshoot (the scalar or roof overshoot of a level
        /// cap, the cap plane at the junction for a pitched one) - cut at the first level between its extreme and that cap
        /// whose coverage reaches its line at the junction (within its capture width), since its own clip
        /// (<see cref="ClipBeyondIntermediateCaps"/>) may stop it there;</item>
        /// <item>its extreme itself when no cap covers it in that direction: its extend is refused.</item>
        /// </list>
        /// A conservative bound: the crossing wall's own continuation and junction exceptions are not followed, so a fill
        /// it would justify further is left open rather than kept where it may never meet this wall.
        /// </summary>
        private static double CrossingReach(SnappedPanel crossing, Face3D face3D, BoundingBox3D box, Point3D meeting, bool up, (List<BoundingBox3D> Boxes, List<Plane> Planes, List<Face3D> Faces, double RoofOvershoot) caps, double band, double toleranceDistance)
        {
            double extreme = up ? box.Max.Z : box.Min.Z;
            double sign = up ? 1 : -1;
            List<BoundingBox3D> capBoxes = caps.Boxes;
            List<Plane> capPlanes = caps.Planes;
            if (capBoxes == null || capPlanes == null || caps.Faces == null || capPlanes.Count != capBoxes.Count || caps.Faces.Count != capBoxes.Count)
            {
                return extreme;
            }

            int capIndex = NearestCoveringCap(box, 0.5 * (box.Min.X + box.Max.X), 0.5 * (box.Min.Y + box.Max.Y), capBoxes, capPlanes, toleranceDistance, up, extreme, out List<int> passedCaps, band, crossing, caps.Faces);
            if (passedCaps.Count != 0)
            {
                double passed = up
                    ? passedCaps.Max(i => CapZAtPlan(capPlanes[i], meeting.X, meeting.Y, capBoxes[i].Max.Z))
                    : passedCaps.Min(i => CapZAtPlan(capPlanes[i], meeting.X, meeting.Y, capBoxes[i].Min.Z));
                return passed + sign * band;
            }

            if (capIndex < 0 || capPlanes[capIndex] == null || capBoxes[capIndex] == null)
            {
                return extreme;
            }

            BoundingBox3D capBox = capBoxes[capIndex];
            Plane capPlane = capPlanes[capIndex];
            double capExtreme = up ? capBox.Max.Z : capBox.Min.Z;
            double reach = IsCapFlatRelativeToWall(crossing, capPlane)
                ? capExtreme + sign * (capBox.Max.Z - capBox.Min.Z > toleranceDistance + 0.1 ? caps.RoofOvershoot : band)
                : (up ? System.Math.Min(CapZAtPlan(capPlane, meeting.X, meeting.Y, capExtreme) + band, capExtreme + band) : System.Math.Max(CapZAtPlan(capPlane, meeting.X, meeting.Y, capExtreme) - band, capExtreme - band));

            // The levels between the extreme and the target that may clip the crossing wall at the junction, as its own
            // clip finds them (flat caps near it, strictly between), nearest first.
            WallPlanFrame frame = WallPlanFrame.Create(crossing, face3D, band);
            if (frame == null)
            {
                return reach;
            }

            double targetZ = CapZAtPlan(capPlane, frame.CentreX, frame.CentreY, up ? capBox.Min.Z : capBox.Max.Z);
            double u = meeting.X * frame.U.X + meeting.Y * frame.U.Y;
            for (int i = 0; i < capBoxes.Count; i++)
            {
                BoundingBox3D levelBox = capBoxes[i];
                if (i == capIndex || levelBox == null || caps.Faces[i] == null || levelBox.Max.Z - levelBox.Min.Z > toleranceDistance + 0.1 || !frame.Near(levelBox, toleranceDistance))
                {
                    continue;
                }

                double z = CapZAtPlan(capPlanes[i], frame.CentreX, frame.CentreY, 0.5 * (levelBox.Min.Z + levelBox.Max.Z));
                bool between = up ? z > extreme + toleranceDistance && z < targetZ - toleranceDistance : z < extreme - toleranceDistance && z > targetZ + toleranceDistance;
                if (!between || (up ? z + band >= reach : z - band <= reach))
                {
                    continue;
                }

                (List<(double From, double To)> Minus, List<(double From, double To)> Plus) coverage = LevelCoverage(new[] { i }, capBoxes, caps.Faces, frame, toleranceDistance);
                if (coverage.Minus.Concat(coverage.Plus).Any(x => u >= x.From - crossing.BucketSize - toleranceDistance && u <= x.To + crossing.BucketSize + toleranceDistance))
                {
                    reach = z + sign * band;
                }
            }

            return reach;
        }

        /// <summary>
        /// The stretches of elevation over which <paramref name="face3D"/> (a wall, its openings excluded) has material
        /// within <paramref name="halfWidth"/> of the plan point <paramref name="point"/>, measured along the wall's plan
        /// axis <paramref name="along"/>: the face cut by the column of its own plane over that stretch of the axis. A
        /// tilted wall is read in its own plane (the column follows the tilt).
        /// </summary>
        private static List<(double From, double To)> MaterialAtJunction(Face3D face3D, Point3D point, Vector3D along, double halfWidth, double toleranceDistance)
        {
            List<(double From, double To)> result = new List<(double, double)>();
            Plane plane = face3D?.GetPlane();
            Vector3D normal = plane?.Normal?.Unit;
            BoundingBox3D box = face3D?.GetBoundingBox();
            if (normal == null || box == null)
            {
                return result;
            }

            // A point of the plane at plan offset s along the axis from the point and elevation z: moved across the axis
            // (horizontally) onto the plane.
            Vector3D across = new Vector3D(-along.Y, along.X, 0);
            double denominator = normal.DotProduct(across);
            if (System.Math.Abs(denominator) <= 1e-9)
            {
                return result;
            }

            Point3D origin = plane.Origin;
            Point3D InPlane(double s, double z)
            {
                double x = point.X + s * along.X, y = point.Y + s * along.Y;
                double k = -(normal.X * (x - origin.X) + normal.Y * (y - origin.Y) + normal.Z * (z - origin.Z)) / denominator;
                return new Point3D(x + k * across.X, y + k * across.Y, z);
            }

            double zLow = box.Min.Z - 1, zHigh = box.Max.Z + 1;
            Geometry.Planar.Face2D face2D = plane.Convert(face3D);
            Geometry.Planar.Face2D column = Geometry.Planar.Create.Face2D(new Geometry.Planar.Polygon2D(new List<Point3D>
            {
                InPlane(-halfWidth, zLow), InPlane(halfWidth, zLow), InPlane(halfWidth, zHigh), InPlane(-halfWidth, zHigh),
            }.ConvertAll(x => plane.Convert(x))), null);
            if (face2D == null || column == null)
            {
                return result;
            }

            foreach (Geometry.Planar.Face2D piece in Geometry.Planar.Query.Intersection(face2D, column, toleranceDistance) ?? new List<Geometry.Planar.Face2D>())
            {
                List<Geometry.Planar.Point2D> point2Ds = (piece?.ExternalEdge2D as Geometry.Planar.ISegmentable2D)?.GetPoints();
                if (point2Ds != null && point2Ds.Count != 0 && piece.GetArea() > toleranceDistance)
                {
                    List<double> zs = point2Ds.ConvertAll(x => plane.Convert(x).Z);
                    result.Add((zs.Min(), zs.Max()));
                }
            }

            // Elevations, as intervals: merged as the plan stretches are.
            return PlanIntervals.Normalise(result, toleranceDistance);
        }

        /// <summary>
        /// The stretches of the wall line where the space beside the wall continues past <paramref name="level"/> to the
        /// target: on some side of the wall the target covers the line and the level does not (a split level - a raised
        /// floor or lowered ceiling on the other side only - or a floor stacked over the target on the other side only).
        /// There the wall, bounding that space beyond the level, is grown on to the target, as far as the wall's reach
        /// permits (the caller bounds the move). Where the level covers every side the target covers, nothing beside the
        /// wall continues past it: it is a storey of its own and the extension is clipped, however close it is.
        /// </summary>
        private static List<(double From, double To)> ContinuationStretches((List<(double From, double To)> Minus, List<(double From, double To)> Plus) level, (List<(double From, double To)> Minus, List<(double From, double To)> Plus) target, double toleranceDistance)
        {
            return PlanIntervals.Union(
                PlanIntervals.Difference(target.Minus, level.Minus, toleranceDistance),
                PlanIntervals.Difference(target.Plus, level.Plus, toleranceDistance),
                toleranceDistance);
        }

        /// <summary>True when the wall rests on the caps it already passes (<paramref name="passedCaps"/>): together they
        /// cover the whole wall line (on either side), and nowhere does the space beside the wall continue past them to the
        /// target within the wall's reach (<see cref="ContinuationStretches"/>). Otherwise the wall is extended to the
        /// target and the passed caps, as intermediate levels, are clipped column by column
        /// (<see cref="ClipBeyondIntermediateCaps"/>).</summary>
        private static bool RestsOnPassedCaps(SnappedPanel wall, List<int> passedCaps, int capIndex, List<BoundingBox3D> capBoxes, List<Plane> capPlanes, List<Face3D> capFaces, double band, double toleranceDistance, List<(SnappedPanel Wall, Segment3D Foot, Face3D Face)> wallFeet = null)
        {
            if (passedCaps == null || passedCaps.Count == 0)
            {
                return false;
            }

            if (capIndex < 0 || capFaces == null || capFaces.Count != capBoxes.Count || capPlanes == null || capPlanes.Count != capBoxes.Count)
            {
                return true;
            }

            WallPlanFrame frame = WallPlanFrame.Create(wall, wall.Face3D, band);
            if (frame == null)
            {
                return true;
            }

            double CapZ(int i) => CapZAtPlan(capPlanes[i], frame.CentreX, frame.CentreY, 0.5 * (capBoxes[i].Min.Z + capBoxes[i].Max.Z));
            List<(double U, double ZMin, double ZMax, double ReachMin, double ReachMax)> crossings = Crossings(wall, frame, wallFeet, band, toleranceDistance);
            double targetZ = CapZ(capIndex);
            BoundingBox3D wallBox = wall.GetBoundingBox();

            (List<(double From, double To)> Minus, List<(double From, double To)> Plus) passed = AlignToCrossings(
                LevelCoverage(passedCaps, capBoxes, capFaces, frame, toleranceDistance), crossings, wallBox.Min.Z, wallBox.Max.Z, wall.BucketSize, toleranceDistance);
            List<(double From, double To)> uncovered = PlanIntervals.Difference(
                new[] { (frame.UMin + wall.BucketSize, frame.UMax - wall.BucketSize) },
                PlanIntervals.Union(passed.Minus, passed.Plus, toleranceDistance),
                toleranceDistance);
            if (uncovered.Count != 0)
            {
                return false;
            }

            // Growing on past the passed caps to the target is a move the wall's reach must permit.
            if (passedCaps.Max(i => System.Math.Abs(CapZ(i) - targetZ)) > wall.MaxExtension + toleranceDistance)
            {
                return true;
            }

            List<(double From, double To)> continuation = ContinuationStretches(
                passed,
                AlignToCrossings(LevelCoverage(SameSurfaceCaps(capIndex, capBoxes, capPlanes, frame, toleranceDistance), capBoxes, capFaces, frame, toleranceDistance), crossings, wallBox.Min.Z, wallBox.Max.Z, wall.BucketSize, toleranceDistance),
                toleranceDistance);

            return PlanIntervals.Intersection(continuation, PlanIntervals.Union(passed.Minus, passed.Plus, toleranceDistance), toleranceDistance).Count == 0;
        }

        /// <summary>The union of the side coverage (<see cref="SideCoverage"/>) of <paramref name="caps"/> on each side of
        /// the wall.</summary>
        private static (List<(double From, double To)> Minus, List<(double From, double To)> Plus) LevelCoverage(IEnumerable<int> caps, List<BoundingBox3D> capBoxes, List<Face3D> capFaces, WallPlanFrame frame, double toleranceDistance)
        {
            List<(double From, double To)> minus = new List<(double, double)>(), plus = new List<(double, double)>();
            foreach (int i in caps)
            {
                if (capFaces[i] == null || !frame.Near(capBoxes[i], toleranceDistance))
                {
                    continue;
                }

                minus.AddRange(SideCoverage(capFaces[i], frame, -1, toleranceDistance));
                plus.AddRange(SideCoverage(capFaces[i], frame, 1, toleranceDistance));
            }

            return (PlanIntervals.Normalise(minus, toleranceDistance), PlanIntervals.Normalise(plus, toleranceDistance));
        }

        /// <summary>The caps forming one surface with cap <paramref name="capIndex"/> (<see cref="SameSurface"/>),
        /// itself included.</summary>
        private static List<int> SameSurfaceCaps(int capIndex, List<BoundingBox3D> capBoxes, List<Plane> capPlanes, WallPlanFrame frame, double toleranceDistance)
        {
            List<int> result = new List<int>();
            for (int i = 0; i < capBoxes.Count; i++)
            {
                if (i == capIndex || (capBoxes[i] != null && frame.Near(capBoxes[i], toleranceDistance) && SameSurface(capPlanes[capIndex], capPlanes[i], frame.CentreX, frame.CentreY, toleranceDistance)))
                {
                    result.Add(i);
                }
            }

            return result;
        }

        /// <summary>Groups caps into surfaces: caps coplanar with one another (<see cref="SameSurface"/>, transitively).
        /// Coplanarity, not nearness, makes caps one level.</summary>
        private static List<List<(int Index, double Z)>> GroupSameSurface(List<(int Index, double Z)> caps, List<Plane> capPlanes, double toleranceDistance)
        {
            List<List<(int Index, double Z)>> groups = new List<List<(int, double)>>();
            foreach ((int Index, double Z) cap in caps.OrderBy(x => x.Z))
            {
                List<List<(int Index, double Z)>> joined = groups.FindAll(g => g.Any(x => System.Math.Abs(x.Z - cap.Z) <= toleranceDistance && Parallel(capPlanes[x.Index], capPlanes[cap.Index])));
                List<(int Index, double Z)> group = new List<(int, double)> { cap };
                foreach (List<(int Index, double Z)> other in joined)
                {
                    group.AddRange(other);
                    groups.Remove(other);
                }

                groups.Add(group);
            }

            return groups;
        }

        /// <summary>True when two cap planes are one surface at the plan point (<paramref name="x"/>,
        /// <paramref name="y"/>): parallel and at the same elevation there within <paramref name="toleranceDistance"/>.</summary>
        private static bool SameSurface(Plane a, Plane b, double x, double y, double toleranceDistance)
        {
            return a != null && b != null && Parallel(a, b) && System.Math.Abs(CapZAtPlan(a, x, y, double.NaN) - CapZAtPlan(b, x, y, double.NaN)) <= toleranceDistance;
        }

        private static bool Parallel(Plane a, Plane b)
        {
            Vector3D na = a?.Normal?.Unit, nb = b?.Normal?.Unit;
            return na != null && nb != null && System.Math.Abs(na.DotProduct(nb)) >= 1 - 1e-9;
        }

        /// <summary>
        /// The stretches of the wall line beside which <paramref name="cap"/> lies on one side of the wall
        /// (<paramref name="side"/> -1 or +1 along the frame's across axis): the plan parameters u at which the cap
        /// covers the band from the wall's capture half-width to twice that (<see cref="WallPlanFrame.Reach"/>) on that
        /// side. A cap that only reaches the wall from the other side, or stops within its capture width, does not
        /// cover the side. Read from the cap's actual outline with its openings; the projection of each connected piece
        /// is one stretch, so the result is exact and independent of how the cap is split.
        /// </summary>
        private static List<(double From, double To)> SideCoverage(Face3D cap, WallPlanFrame frame, int side, double toleranceDistance)
        {
            List<(double From, double To)> result = new List<(double, double)>();
            Geometry.Planar.Point2D ToPlan(Point3D x) => new Geometry.Planar.Point2D(x.X * frame.U.X + x.Y * frame.U.Y, x.X * frame.W.X + x.Y * frame.W.Y);

            List<Point3D> external = (cap.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
            if (external == null || external.Count < 3)
            {
                return result;
            }

            // Openings are subtracted one at a time from the outline's pieces in the band: a plan face built with several
            // openings at once unions them, and that union can yield null edges (Softhouse slabs with several openings).
            List<Geometry.Planar.Face2D> openings = (cap.GetInternalEdge3Ds() ?? new List<IClosedPlanar3D>())
                .Select(x => (x as ISegmentable3D)?.GetPoints())
                .Where(x => x != null && x.Count >= 3)
                .Select(x => Geometry.Planar.Create.Face2D(new Geometry.Planar.Polygon2D(x.ConvertAll(ToPlan)), null))
                .Where(x => x != null && x.GetArea() > toleranceDistance)
                .ToList();

            double near = frame.Line + side * frame.Reach, far = frame.Line + side * 2 * frame.Reach;
            Geometry.Planar.Face2D plan = Geometry.Planar.Create.Face2D(new Geometry.Planar.Polygon2D(external.ConvertAll(ToPlan)), null);
            Geometry.Planar.Face2D strip = Geometry.Planar.Create.Face2D(new Geometry.Planar.Polygon2D(new List<Geometry.Planar.Point2D>
            {
                new Geometry.Planar.Point2D(frame.UMin, System.Math.Min(near, far)), new Geometry.Planar.Point2D(frame.UMax, System.Math.Min(near, far)),
                new Geometry.Planar.Point2D(frame.UMax, System.Math.Max(near, far)), new Geometry.Planar.Point2D(frame.UMin, System.Math.Max(near, far)),
            }), null);

            if (plan == null || strip == null)
            {
                return result;
            }

            List<Geometry.Planar.Face2D> pieces = (Geometry.Planar.Query.Intersection(plan, strip, toleranceDistance) ?? new List<Geometry.Planar.Face2D>()).FindAll(x => x != null);
            foreach (Geometry.Planar.Face2D opening in openings)
            {
                Geometry.Planar.BoundingBox2D openingBox = opening.GetBoundingBox();
                pieces = pieces.SelectMany(x => !x.GetBoundingBox().InRange(openingBox, toleranceDistance)
                    ? new List<Geometry.Planar.Face2D> { x }
                    : (Geometry.Planar.Query.Difference(x, opening, toleranceDistance) ?? new List<Geometry.Planar.Face2D>()).FindAll(y => y != null)).ToList();
            }

            foreach (Geometry.Planar.Face2D piece in pieces)
            {
                List<Geometry.Planar.Point2D> point2Ds = (piece?.ExternalEdge2D as Geometry.Planar.ISegmentable2D)?.GetPoints();
                if (point2Ds != null && point2Ds.Count != 0 && piece.GetArea() > toleranceDistance)
                {
                    result.Add((point2Ds.Min(x => x.X), point2Ds.Max(x => x.X)));
                }
            }

            return PlanIntervals.Normalise(result, toleranceDistance);
        }

        /// <summary>A wall's plan frame for the cap-coverage queries: plan axis <see cref="U"/> along the wall, across axis
        /// <see cref="W"/>, the wall line at W = <see cref="Line"/>, its extent [<see cref="UMin"/>, <see cref="UMax"/>]
        /// (widened by the capture half-width) and the capture half-width <see cref="Reach"/>.</summary>
        private sealed class WallPlanFrame
        {
            public Vector3D U { get; private set; }
            public Vector3D W { get; private set; }
            public double Line { get; private set; }
            public double UMin { get; private set; }
            public double UMax { get; private set; }
            public double Reach { get; private set; }
            public double CentreX { get; private set; }
            public double CentreY { get; private set; }
            private BoundingBox3D planBox;
            private double lean;
            private double middle;

            public static WallPlanFrame Create(SnappedPanel wall, Face3D face3D, double band)
            {
                Vector3D normal = wall?.Plane?.Normal?.Unit;
                Vector3D u = normal == null ? null : new Vector3D(-normal.Y, normal.X, 0);
                List<Point3D> points = (face3D?.GetExternalEdge3D() as ISegmentable3D)?.GetPoints();
                if (u == null || u.Length <= 1e-9 || points == null || points.Count == 0)
                {
                    return null;
                }

                u = u.Unit;
                Vector3D w = new Vector3D(u.Y, -u.X, 0);
                WallPlanFrame frame = new WallPlanFrame
                {
                    U = u,
                    W = w,
                    Line = points.Average(x => x.X * w.X + x.Y * w.Y),
                    UMin = points.Min(x => x.X * u.X + x.Y * u.Y) - wall.BucketSize,
                    UMax = points.Max(x => x.X * u.X + x.Y * u.Y) + wall.BucketSize,
                    Reach = System.Math.Max(wall.BucketSize, band),
                };

                // W is the plan direction of the normal, so along the plane the across offset falls by normal.Z / |plan normal| per metre up.
                frame.lean = normal.Z / System.Math.Sqrt(normal.X * normal.X + normal.Y * normal.Y);
                frame.middle = points.Average(x => x.Z);

                double uCentre = 0.5 * (frame.UMin + frame.UMax);
                frame.CentreX = uCentre * u.X + frame.Line * w.X;
                frame.CentreY = uCentre * u.Y + frame.Line * w.Y;

                List<Point3D> corners = new List<Point3D>();
                foreach (double uu in new[] { frame.UMin, frame.UMax })
                {
                    foreach (double ww in new[] { frame.Line - 2 * frame.Reach, frame.Line + 2 * frame.Reach })
                    {
                        corners.Add(new Point3D(uu * u.X + ww * w.X, uu * u.Y + ww * w.Y, 0));
                    }
                }

                frame.planBox = new BoundingBox3D(corners);
                return frame;
            }

            /// <summary>The wall line at elevation <paramref name="z"/>: the across offset at which the wall's plane passes it. Equal to
            /// <see cref="Line"/> for an upright wall.</summary>
            public double LineAt(double z)
            {
                return Line - lean * (z - middle);
            }

            /// <summary>The plan point at <paramref name="u"/> along and <paramref name="w"/> across the wall, at elevation zero.</summary>
            public Point3D PointAt(double u, double w)
            {
                return new Point3D(u * U.X + w * W.X, u * U.Y + w * W.Y, 0);
            }

            /// <summary>True when <paramref name="box"/> overlaps, in plan, the region the coverage queries look at.</summary>
            public bool Near(BoundingBox3D box, double tolerance)
            {
                return box != null && box.Min.X <= planBox.Max.X + tolerance && box.Max.X >= planBox.Min.X - tolerance && box.Min.Y <= planBox.Max.Y + tolerance && box.Max.Y >= planBox.Min.Y - tolerance;
            }
        }

        /// <summary>E3 observability for a vertical cap extend (<see cref="SnappedPanel.ExtendTopTo"/> /
        /// <c>ExtendTopToPlane</c> and their bottom mirrors): emits one <see cref="ExtendRecord"/> when the
        /// wall's top/base actually moved, recording the elevation delta at the wall centre, the target cap
        /// (its panel index) and whether the scalar (E1 flat-Z) or the sloped-plane (E2) branch was taken.
        /// Vertical reach is MaxExtend-UNCAPPED by policy, so the lateral-capped flag is always false. A move whose
        /// level clip could not be made (<paramref name="levelClipFailed"/>) carries
        /// <see cref="ExtendRiskFlag.LevelClipFailed"/>, so its ordinary record never reads as a completed clip. Recording
        /// only.</summary>
        private static void RecordCapExtend(
            List<ExtendRecord> records, SnappedPanel wall, int wallPanelIndex, BoundingBox3D preBox, bool up,
            int capIndex, BoundingBox3D capBox, Plane capPlane, bool flatRelative, double overshoot,
            List<int> capPanelIndices, List<int> capSourceIndices, double toleranceDistance, bool levelClipFailed = false)
        {
            BoundingBox3D postBox = wall.GetBoundingBox();
            if (postBox == null)
            {
                return;
            }

            double fromValue = up ? preBox.Max.Z : preBox.Min.Z;
            double toValue = up ? postBox.Max.Z : postBox.Min.Z;
            double capExtremeZ = up ? capBox.Max.Z : capBox.Min.Z;
            if (System.Math.Abs(toValue - fromValue) <= toleranceDistance)
            {
                // Real no-op branch (P3 §5.4): either the wall already reached the cap's real surface before
                // this call (AlreadyMeetsTarget), or a target existed but the (possibly clamped) geometric
                // construction did not actually clear the wall's extreme (DegenerateGeometry) - never silent.
                bool alreadyMet = up ? fromValue >= capExtremeZ - toleranceDistance : fromValue <= capExtremeZ + toleranceDistance;
                records.Add(ExtendRecord.Skip(
                    wallPanelIndex, RepresentativeSource(wall), up ? ExtendOperationKind.Top : ExtendOperationKind.Bottom,
                    alreadyMet ? ExtendSkipReason.AlreadyMeetsTarget : ExtendSkipReason.DegenerateGeometry,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture, "wall {0} {1:0.###}, cap {2:0.###}", up ? "top" : "base", fromValue, capExtremeZ),
                    new Point3D(0.5 * (preBox.Min.X + preBox.Max.X), 0.5 * (preBox.Min.Y + preBox.Max.Y), fromValue)));
                return;
            }

            double centreX = 0.5 * (preBox.Min.X + preBox.Max.X);
            double centreY = 0.5 * (preBox.Min.Y + preBox.Max.Y);

            int targetPanelIndex = capPanelIndices != null && capIndex >= 0 && capIndex < capPanelIndices.Count ? capPanelIndices[capIndex] : -1;
            int targetSourceIndex = capSourceIndices != null && capIndex >= 0 && capIndex < capSourceIndices.Count ? capSourceIndices[capIndex] : -1;

            string targetDescription;
            if (flatRelative)
            {
                targetDescription = string.Format("cap z={0:0.###}", capExtremeZ);
            }
            else
            {
                Vector3D n = capPlane.Normal?.Unit;
                targetDescription = n == null
                    ? string.Format("cap z={0:0.###}", capExtremeZ)
                    : string.Format("cap plane n=({0:0.##},{1:0.##},{2:0.##}) z={3:0.###}", n.X, n.Y, n.Z, capExtremeZ);
            }

            ExtendRecord record = new ExtendRecord(
                wallPanelIndex, RepresentativeSource(wall),
                up ? ExtendOperationKind.Top : ExtendOperationKind.Bottom,
                fromValue, toValue, flatRelative ? "elevation" : "distance-to-plane",
                new Point3D(centreX, centreY, fromValue), new Point3D(centreX, centreY, toValue),
                targetPanelIndex, targetSourceIndex, flatRelative ? "cap-scalar" : "cap-plane", targetDescription,
                overshoot, false);
            if (levelClipFailed)
            {
                record.AddRisk(ExtendRiskFlag.LevelClipFailed);
            }

            records.Add(record);
        }

        /// <summary>
        /// True when <paramref name="capPlane"/> is a level floor/ceiling FOR THIS WALL - its normal aligned
        /// (within <see cref="CapFlatnessConeTolerance"/>) with the wall's own in-plane up-axis (world Z
        /// projected onto the wall plane). A rigidly tilted level (wall and slab tilted together by the same
        /// frame angle) is flat in this sense - the slab has one target elevation over the wall, so the pre-E2
        /// scalar extend is correct and byte-identical. Only a cap genuinely pitched relative to the wall (a
        /// sloped roof over a vertical wall) is NOT flat-relative and takes the E2 sloped plane target. Safe
        /// default (true = scalar) when either normal is unavailable or the wall is degenerate.
        /// </summary>
        private static bool IsCapFlatRelativeToWall(SnappedPanel wall, Plane capPlane)
        {
            Vector3D wallNormal = wall?.Plane?.Normal?.Unit;
            Vector3D capNormal = capPlane?.Normal?.Unit;
            if (wallNormal == null || capNormal == null)
            {
                return true;
            }

            // The wall's in-plane up-axis: world +Z with its wall-normal component removed. Zero only for a
            // (near) horizontal wall, which is not a wall - fall back to scalar.
            Vector3D up = new Vector3D(0, 0, 1) - (wallNormal * (wallNormal.Z));
            if (up.Length <= 1e-6)
            {
                return true;
            }

            return System.Math.Abs(capNormal.DotProduct(up.Unit)) >= System.Math.Cos(CapFlatnessConeTolerance);
        }

        /// <summary>Half-angle cone (radians) within which a cap normal counts as aligned with the wall's
        /// up-axis - i.e. a level floor/ceiling for that wall rather than a pitched roof. 15 degrees: comfortably
        /// admits rigidly tilted levels (the golden fixtures tilt ~13 degrees, plus modelling noise about the
        /// frame) while a real roof pitch (typically &gt;=15-20 degrees) reads as pitched and takes the sloped
        /// plane target.</summary>
        private const double CapFlatnessConeTolerance = 15.0 * (System.Math.PI / 180.0);

        /// <summary>The nearest cap over plan point (<paramref name="x"/>, <paramref name="y"/>) whose surface
        /// is beyond the wall extreme in the grow direction (<paramref name="up"/> = above the wall top; false
        /// = below the base), or -1 if none. Whole-wall plan overlap (<see cref="CoverInPlan"/>), so a slightly-inset cap
        /// is still found; the surface is read from the cap PLANE at the point (sloped roofs evaluate correctly,
        /// not by bounding-box Z).
        /// <para>When no cap covers the wall in this direction and the wall passes none, a cap whose edge stops beside the wall
        /// (<see cref="PlanCover.Beside"/>) is taken, provided its surface lies within the wall's own reach
        /// (<see cref="SnappedPanel.MaxExtension"/>) of the extreme, plus <paramref name="levelTravel"/>: level grouping moves a
        /// slab off the walls standing on it by up to that much. Stage A leaves a wall and the slab that ends at it up to a
        /// wall thickness apart: the wall snaps onto a neighbour's line, the slab edge does not follow. Such a wall was left
        /// unextended and the room below the slab stayed open, or closed, depending on which skin of the slab survived
        /// (SAM-BIM/SAM_OCCT#93). The fill step then grows the slab over the gap.</para>
        /// <para><paramref name="passedCaps"/> lists the caps the wall already passes by at most
        /// <paramref name="reached"/> (the state this extend itself leaves a wall in), when the nearest of them is nearer
        /// the extreme than the cap returned: the wall may already meet its cap and must then not be grown on to the next
        /// cap beyond it, a storey away. A cap passed below the wall's mid-height (the floor a short wall stands on, seen
        /// from its top) is never such a cap. With <paramref name="reached"/> 0 the list is empty and the selection is the
        /// previous rule.</para></summary>
        private static int NearestCoveringCap(BoundingBox3D wallBox, double x, double y, List<BoundingBox3D> capBoxes, List<Plane> capPlanes, double toleranceDistance, bool up, double wallExtreme, out List<int> passedCaps, double reached, SnappedPanel wall, List<Face3D> capFaces, double levelTravel = 0)
        {
            int best = -1;
            double bestZ = up ? double.MaxValue : double.MinValue;
            double passedDistance = double.MaxValue;
            passedCaps = new List<int>();
            double middle = 0.5 * (wallBox.Min.Z + wallBox.Max.Z);
            PlanCover[] cover = CoverInPlan(wall, wallBox, capBoxes, capPlanes, capFaces, toleranceDistance, up);
            for (int i = 0; i < capBoxes.Count; i++)
            {
                if (cover[i] != PlanCover.Over)
                {
                    continue;
                }

                double capZ = CapZAtPlan(capPlanes[i], x, y, up ? capBoxes[i].Max.Z : capBoxes[i].Min.Z);
                if (up ? capZ < wallExtreme - toleranceDistance : capZ > wallExtreme + toleranceDistance)
                {
                    // The cap surface here is beyond the wall extreme on the WRONG side - not a cap to grow to, but
                    // possibly the one the wall already passes.
                    double distance = System.Math.Abs(capZ - wallExtreme);
                    if (reached > 0 && distance <= reached + toleranceDistance && (up ? capZ > middle : capZ < middle))
                    {
                        passedDistance = System.Math.Min(passedDistance, distance);
                        passedCaps.Add(i);
                    }

                    continue;
                }

                if (up ? capZ < bestZ : capZ > bestZ)
                {
                    bestZ = capZ;
                    best = i;
                }
            }

            if (best < 0 && passedCaps.Count == 0)
            {
                for (int i = 0; i < capBoxes.Count; i++)
                {
                    if (cover[i] != PlanCover.Beside)
                    {
                        continue;
                    }

                    double capZ = CapZAtPlan(capPlanes[i], x, y, up ? capBoxes[i].Max.Z : capBoxes[i].Min.Z);
                    double beyond = up ? capZ - wallExtreme : wallExtreme - capZ;
                    if (beyond < -toleranceDistance || beyond > wall.MaxExtension + levelTravel + toleranceDistance)
                    {
                        continue;
                    }

                    if (up ? capZ < bestZ : capZ > bestZ)
                    {
                        bestZ = capZ;
                        best = i;
                    }
                }
            }

            // A cap surface beyond the extreme nearer than every passed one is the wall's own cap.
            if (best >= 0 && System.Math.Abs(bestZ - wallExtreme) <= passedDistance)
            {
                passedCaps.Clear();
            }

            return best;
        }

        /// <summary>Where a cap lies in plan relative to a wall (<see cref="CoverInPlan"/>).</summary>
        private enum PlanCover
        {
            /// <summary>Elsewhere.</summary>
            None,

            /// <summary>The cap's material reaches the wall's line along part of the wall.</summary>
            Over,

            /// <summary>The cap's material runs along the wall but stops short of its line, by at most
            /// <see cref="OPPOSED_PARTITION_MAX_SEPARATION"/> (a wall thickness).</summary>
            Beside,
        }

        /// <summary>
        /// Where each cap lies in plan relative to <paramref name="wall"/>. The cap is its actual material: its outline with the
        /// openings cut out, so a wall standing in the notch of an L-shaped slab or in a floor opening is not under that slab. The
        /// wall is the line in which its plane meets the cap's elevation, over the wall's own run: a leaning wall reaches the cap up
        /// to its whole lean away from its plan centre. World-aligned bounding boxes were compared before; they fill notches and
        /// openings, and the box of a rotated shape is larger than the shape, so the same wall found, or lost, its cap depending on
        /// how the model was turned (SAM-BIM/SAM_OCCT#93). A cap without a usable boundary, or a wall without a usable frame, keeps
        /// the box test.
        /// </summary>
        private static PlanCover[] CoverInPlan(SnappedPanel wall, BoundingBox3D wallBox, List<BoundingBox3D> capBoxes, List<Plane> capPlanes, List<Face3D> capFaces, double toleranceDistance, bool up)
        {
            PlanCover[] result = new PlanCover[capBoxes.Count];
            WallPlanFrame frame = WallPlanFrame.Create(wall, wall?.Face3D, toleranceDistance);
            double from = 0, to = 0;
            if (frame != null)
            {
                // The frame's span is padded by the bucket size, the wall's own ends are not.
                from = frame.UMin + wall.BucketSize;
                to = frame.UMax - wall.BucketSize;
            }

            for (int i = 0; i < capBoxes.Count; i++)
            {
                Face3D capFace = frame == null || capFaces == null || i >= capFaces.Count ? null : capFaces[i];
                double line = capFace == null ? 0 : frame.LineAt(CapZAtPlan(capPlanes[i], frame.CentreX, frame.CentreY, up ? capBoxes[i].Max.Z : capBoxes[i].Min.Z));

                // The boxes bound the shapes, so caps farther than the largest gap accepted below are rejected cheaply here.
                BoundingBox3D runBox = capFace == null ? wallBox : new BoundingBox3D(new[] { frame.PointAt(from, line), frame.PointAt(to, line) });
                if (!OverlapsInPlan(capBoxes[i], runBox, OPPOSED_PARTITION_MAX_SEPARATION + toleranceDistance))
                {
                    continue;
                }

                NetTopologySuite.Geometries.Geometry material = capFace == null ? null : SnappedPanel.ProjectedFootprint(capFace, 0, 0, 0, frame.U, frame.W);
                if (material == null || material.IsEmpty)
                {
                    result[i] = OverlapsInPlan(capBoxes[i], wallBox, toleranceDistance) ? PlanCover.Over : PlanCover.None;
                    continue;
                }

                // A cap met in one point only (a slab starting where the wall ends, an opening the wall spans from edge to edge)
                // lies beside the wall, not over it.
                if (RunWithin(material, from, to, line, toleranceDistance) > Core.Tolerance.MacroDistance)
                {
                    result[i] = PlanCover.Over;
                }
                else if (RunWithin(material, from, to, line, OPPOSED_PARTITION_MAX_SEPARATION + toleranceDistance) > toleranceDistance)
                {
                    result[i] = PlanCover.Beside;
                }
            }

            return result;
        }

        /// <summary>The length of the run [<paramref name="from"/>, <paramref name="to"/>] of a wall line at <paramref name="line"/>
        /// beside which <paramref name="material"/> lies within <paramref name="distance"/> across the wall, in the wall's plan axes.</summary>
        private static double RunWithin(NetTopologySuite.Geometries.Geometry material, double from, double to, double line, double distance)
        {
            if (!(to > from))
            {
                return 0;
            }

            NetTopologySuite.Geometries.Geometry strip = material.Factory.ToGeometry(new NetTopologySuite.Geometries.Envelope(from, to, line - distance, line + distance));
            NetTopologySuite.Geometries.Geometry pieces = NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(material, strip, NetTopologySuite.Operation.Overlay.SpatialFunction.Intersection);
            List<(double From, double To)> runs = new List<(double, double)>();
            for (int i = 0; i < pieces.NumGeometries; i++)
            {
                NetTopologySuite.Geometries.Envelope envelope = pieces.GetGeometryN(i).EnvelopeInternal;
                if (!envelope.IsNull)
                {
                    runs.Add((envelope.MinX, envelope.MaxX));
                }
            }

            double length = 0, end = from;
            foreach ((double From, double To) run in runs.OrderBy(x => x.From))
            {
                length += System.Math.Max(0, run.To - System.Math.Max(end, run.From));
                end = System.Math.Max(end, run.To);
            }

            return length;
        }

        /// <summary>
        /// Elevation of a (non-vertical) cap's plane directly above/below the plan point (<paramref name="x"/>,
        /// <paramref name="y"/>) - the Z at which the cap surface crosses the vertical line through that point.
        /// For a flat cap this is just the cap elevation; for a sloped roof it is the roof height at that plan
        /// location, which is what decides whether the roof sits above a given wall (its bounding-box Min/Max Z
        /// does not). Falls back to <paramref name="fallback"/> when the plane is (near) vertical, so its Z over
        /// a plan point is undefined.
        /// </summary>
        private static double CapZAtPlan(Plane capPlane, double x, double y, double fallback)
        {
            if (capPlane == null)
            {
                return fallback;
            }

            Vector3D normal = capPlane.Normal?.Unit;
            Point3D origin = capPlane.Origin;
            if (normal == null || origin == null || System.Math.Abs(normal.Z) <= 1e-9)
            {
                return fallback;
            }

            return origin.Z - (normal.X * (x - origin.X) + normal.Y * (y - origin.Y)) / normal.Z;
        }

        /// <summary>
        /// Step 2 - fill floors/roofs to walls: grow each (non-vertical) cap outward in its plane so it
        /// overshoots the surrounding walls, closing the floor/roof-to-wall gaps that otherwise leave naked
        /// edges and prevent any cell from closing. The native resolve trims the overshoot back at the walls.
        /// </summary>
        /// <param name="directionalCapGrow">P3 §5.2-§5.3: when true, try the per-edge evidence-based
        /// <see cref="SnappedPanel.GrowEdgesToWalls"/> before the legacy uniform grows (never in place of the
        /// fallback chain - only ahead of it). Default false.</param>
        public static void Fill(List<SnappedPanel> panels, double verticalAngleTolerance, double margin, double toleranceDistance, double overshoot = 0.05, List<ExtendRecord> records = null, bool directionalCapGrow = false)
        {
            FillCore(panels, verticalAngleTolerance, margin, toleranceDistance, overshoot, records, directionalCapGrow, null);
        }

        /// <summary>
        /// <see cref="Fill(List{SnappedPanel}, double, double, double, double, List{ExtendRecord}, bool)"/> plus, on the
        /// uniform path only and only when <paramref name="residualContactLineage"/> is supplied (one-step, untilted
        /// Extend3D), the residual cap-edge closure of <see cref="ResidualContactClosure"/> after every cap's grow.
        /// </summary>
        internal static void FillCore(List<SnappedPanel> panels, double verticalAngleTolerance, double margin, double toleranceDistance, double overshoot, List<ExtendRecord> records, bool directionalCapGrow, ResidualContactLineage residualContactLineage, CapOpenings capOpenings = null)
        {
            if (panels == null || panels.Count == 0)
            {
                return;
            }

            // The walls each cap grows toward. Measuring the gap to these (rather than blindly offsetting by
            // the full margin) lets a cap reach exactly the walls it is short of and no further - the kernel
            // trims the small overshoot. A cap with no wall in reach falls back to the fixed-margin grow.
            List<SnappedPanel> walls = panels.Where(x => x.IsVertical(verticalAngleTolerance)).ToList();
            List<SnappedPanel> caps = panels.Where(x => !x.IsVertical(verticalAngleTolerance)).ToList();

            if (margin <= toleranceDistance)
            {
                // Real decision point (P3 §5.4): the configured margin/reach has nothing meaningful to grow by -
                // every cap is left untouched, recorded rather than silently returning. Its openings stay as they are too.
                caps.ForEach(x => x.ReportOpenings(capOpenings ?? CapOpenings.None));
                if (records != null)
                {
                    for (int panelIndex = 0; panelIndex < panels.Count; panelIndex++)
                    {
                        if (!panels[panelIndex].IsVertical(verticalAngleTolerance))
                        {
                            records.Add(ExtendRecord.Skip(
                                panelIndex, RepresentativeSource(panels[panelIndex]), ExtendOperationKind.CapGrow,
                                ExtendSkipReason.FillTooSmall,
                                string.Format(System.Globalization.CultureInfo.InvariantCulture, "margin {0:0.###} m <= tolerance {1:0.###} m", margin, toleranceDistance)));
                        }
                    }
                }

                return;
            }

            for (int panelIndex = 0; panelIndex < panels.Count; panelIndex++)
            {
                SnappedPanel panel = panels[panelIndex];
                if (panel.IsVertical(verticalAngleTolerance)) // floors and roofs are the caps
                {
                    continue;
                }

                // Openings are kept or closed here, visibly; growing must not be what hides a gap in a slab.
                bool simple = panel.HasSimpleOutline(toleranceDistance);
                if (!simple)
                {
                    panel.RemoveOutlineSpikes(toleranceDistance);
                }

                panel.SettleOpenings(capOpenings ?? CapOpenings.None);
                if (!simple)
                {
                    // Where the source outline is faulty the walls it should meet are unknown: growing it can cover the next roof.
                    records?.Add(ExtendRecord.Skip(panelIndex, RepresentativeSource(panel), ExtendOperationKind.CapGrow,
                        ExtendSkipReason.DegenerateGeometry, "the source outline crosses or retraces itself"));
                    continue;
                }

                double areaBefore = panel.GetArea();

                bool grewToWalls = false;
                string wallKind = null;
                if (directionalCapGrow && panel.GrowEdgesToWalls(walls, margin, overshoot, toleranceDistance))
                {
                    wallKind = "walls-directional";
                    grewToWalls = true;
                }
                else if (panel.GrowOutwardTo(walls, margin, overshoot, toleranceDistance))
                {
                    wallKind = "walls-measured";
                    grewToWalls = true;
                }

                string targetKind;
                if (grewToWalls)
                {
                    targetKind = wallKind;
                }
                else if (panel.GrowOutward(margin, toleranceDistance))
                {
                    targetKind = "fixed-margin";
                }
                else
                {
                    targetKind = null;
                }

                double areaAfter = panel.GetArea();
                bool grew = areaAfter > areaBefore + toleranceDistance;

                if (records == null)
                {
                    continue;
                }

                if (!grew)
                {
                    // No wall was in reach for the whole-cap fallback either, or the fixed-margin offset itself
                    // failed (a degenerate boundary) - a real no-op, recorded rather than silently skipped.
                    ExtendSkipReason reason = targetKind == null ? ExtendSkipReason.DegenerateGeometry : ExtendSkipReason.NoTargetWithinReach;
                    records.Add(ExtendRecord.Skip(
                        panelIndex, RepresentativeSource(panel), ExtendOperationKind.CapGrow, reason,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture, "no wall within reach {0:0.###} m", margin)));
                    continue;
                }

                // E3: record the cap grow (area before -> after). A cap grow is an in-plane offset of the whole
                // boundary - no single moved edge - so it carries no preview segment (null From/To); the target
                // kind tells the reviewer which mode actually reached this cap.
                ExtendRecord record = new ExtendRecord(
                    panelIndex, RepresentativeSource(panel), ExtendOperationKind.CapGrow,
                    areaBefore, areaAfter, "area",
                    null, null,
                    -1, -1, targetKind, string.Empty,
                    overshoot, false);

                if (directionalCapGrow && targetKind != null && !targetKind.StartsWith("walls-directional"))
                {
                    // Directional growth was requested but this cap did not get it - visible, not silent.
                    record.AddRisk(ExtendRiskFlag.LegacyUniformCapGrow);
                }

                if (HasNewCoplanarOverlap(panel, caps))
                {
                    record.AddRisk(ExtendRiskFlag.NewCoplanarOverlap);
                }

                records.Add(record);
            }

            // Second pass (directionalCapGrow only): when directional wall-based growth is active,
            // caps only grow toward facing walls — inter-cap regions may be left with insufficient
            // overlap for MakerVolume to form watertight intersections. A targeted uniform growth
            // for caps that have coplanar neighbours within the margin closes these gaps without
            // the blind full-model overshoot of raising fillMargin. Skipped when directionalCapGrow
            // is false because GrowOutwardTo/GrowOutward already handle uniform expansion.
            if (directionalCapGrow)
            {
                for (int i = 0; i < caps.Count; i++)
                {
                    SnappedPanel cap = caps[i];

                    bool hasCoplanarNeighbour = false;
                    for (int j = 0; j < caps.Count; j++)
                    {
                        if (i == j) continue;
                        SnappedPanel other = caps[j];
                        if (!cap.IsCoplanarWith(other, Core.Tolerance.Angle, 0.01)) continue;

                        // Neighbour within reach: the plan distance between the two outlines, not between their world boxes,
                        // which grow when the model is turned (SAM-BIM/SAM_OCCT#93).
                        if (SnappedPanel.PlanDistance(cap, other) <= margin + toleranceDistance)
                        {
                            hasCoplanarNeighbour = true;
                            break;
                        }
                    }

                    if (hasCoplanarNeighbour)
                    {
                        cap.GrowOutward(margin, toleranceDistance);
                    }
                }
            }

            // Residual cap-edge closure (uniform path only): an authored cap/wall contact that conditioning broke and
            // the whole-cap grow above did not close. Null lineage (every other path) = no change.
            if (!directionalCapGrow && residualContactLineage != null)
            {
                foreach (ResidualContactClosure.Closure closure in ResidualContactClosure.Apply(panels, residualContactLineage, margin, overshoot, toleranceDistance))
                {
                    records?.Add(new ExtendRecord(
                        closure.CapIndex, RepresentativeSource(panels[closure.CapIndex]), ExtendOperationKind.CapGrow,
                        closure.AreaBefore, closure.AreaAfter, "area",
                        closure.From, closure.To,
                        closure.WallIndex, RepresentativeSource(panels[closure.WallIndex]), "walls-source-contact", closure.Message,
                        overshoot, false));
                }
            }
        }

        /// <summary>P3 §5.5 (<see cref="ExtendRiskFlag.NewCoplanarOverlap"/>): true when <paramref name="grown"/>,
        /// after its cap grow, now shares in-plane surface (<see cref="SnappedPanel.OverlapsInPlane"/>) with
        /// another cap on (near-)the same plane - two different caps growing toward each other and now
        /// overlapping is worth a reviewer's attention, even though nothing here blocks the move.</summary>
        private static bool HasNewCoplanarOverlap(SnappedPanel grown, List<SnappedPanel> caps)
        {
            foreach (SnappedPanel other in caps)
            {
                if (ReferenceEquals(other, grown) || other?.Plane == null)
                {
                    continue;
                }

                if (!grown.IsCoplanarWith(other, Core.Tolerance.Angle, 0.05))
                {
                    continue;
                }

                if (grown.OverlapsInPlane(other, Core.Tolerance.Distance))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>True when the two boxes overlap in the XY (plan) projection within a tolerance.</summary>
        private static bool OverlapsInPlan(BoundingBox3D a, BoundingBox3D b, double tolerance)
        {
            return a.Min.X <= b.Max.X + tolerance && a.Max.X >= b.Min.X - tolerance
                && a.Min.Y <= b.Max.Y + tolerance && a.Max.Y >= b.Min.Y - tolerance;
        }

        /// <summary>
        /// Collapse each back-to-back partition pair onto the <em>smaller</em> skin's plane. Two faces are a
        /// partition pair when their supporting planes are <em>anti-parallel</em> (normals oppose, within
        /// <paramref name="toleranceAngle"/>), each lies inside the other's capture slab, and they share
        /// surface in-plane - i.e. the two room-facing skins of one shared wall, one per room.
        /// <para>
        /// The general <see cref="Snap"/> projects the lighter-weight skin onto the heavier backer, which on a
        /// default (length-weighted) solve is the LARGER room's skin. That lands the partition ~a wall-thickness
        /// off the SMALLER room's cap edges; the native resolve only closes a room when the partition meets its
        /// caps exactly, and the post-resolve fill reliably re-grows the larger room's caps over such a gap but
        /// not the smaller (more fragile) room's - so the smaller room fails to close and the two rooms merge
        /// into one cell. Snapping the pair onto the smaller skin instead makes the fragile room close exactly
        /// and leaves the recoverable gap on the larger room, which the fill closes - so both rooms form their
        /// own cell. (The midplane was tried for every pair and is worse: it leaves an unmet gap on BOTH rooms,
        /// closing neither.) Same-facing duplicates (parallel, not anti-parallel) are left to the weighted bucket snap.
        /// </para>
        /// <para>
        /// Congruent skins - areas equal within the tie tolerance - have no smaller side. Which one survived was decided by
        /// floating-point noise or input order, so the same model gave different rooms when it was moved or reordered. Both
        /// collapse onto the plane midway between them (OD-2, SAM-BIM/SAM_OCCT#93).
        /// </para>
        /// Largest-area first so each larger skin is projected onto its smaller partner; each face is consumed once.
        /// </summary>
        /// <summary>
        /// Minimum in-plane <em>overlap</em> ratio (<see cref="SnappedPanel.InPlaneOverlapRatio"/>) for a pair to
        /// count as one partition's two skins. The two skins of a real back-to-back partition occupy the SAME
        /// footprint, so their overlap-to-larger ratio is ~1.0 - even when one skin carries a door notch that
        /// cuts its <em>area</em> (the old full-area gate wrongly rejected such a door-cut skin at ~0.68 and left
        /// the partition split). A pair whose footprints differ by more - a long shared wall caught against a
        /// short partition skin, or the differently-sized walls of two adjacent grid rooms - overlaps only
        /// partially and is a mis-pair whose collapse would drag one wall off its room and merge the two rooms
        /// into one cell. Observed genuine pairs sit at 1.000 and mis-pairs well below, so this 0.97 floor
        /// separates them. (Replaces the pre-Phase-2 full-area ratio, which a door cut defeated.)
        /// </summary>
        public const double OPPOSED_PARTITION_MIN_OVERLAP_RATIO = 0.97;

        /// <summary>
        /// Minimum in-plane overlap-to-larger-footprint ratio for a CO-parallel pair to snap together in
        /// <see cref="Snap"/> (Phase 2b distinct-wall guard). Below this the two share a supporting plane but
        /// sit at different in-plane locations - two distinct walls, not one double-wall - and collapsing them
        /// would merge two cells (observed on whole-level-tilted.sam, where the Phase-2b ordering/midpoint
        /// change first exposed such a mis-pair at ratio ~0.10). Set well below
        /// <see cref="OPPOSED_PARTITION_MIN_OVERLAP_RATIO"/> because a genuine co-parallel double-wall (skins
        /// offset along the run, or of unequal size) overlaps less fully than a coincident opposed partition:
        /// observed genuine co-parallel snaps sit at 0.78-0.97, mis-pairs at or below 0.30.
        /// </summary>
        public const double COPARALLEL_SNAP_MIN_OVERLAP_RATIO = 0.5;

        /// <summary>
        /// Ceiling (metres) on the perpendicular separation between two skins for them to count as one
        /// back-to-back partition rather than a genuine void. A partition's two room-facing skins sit within a
        /// wall thickness of one another (typically 0.1-0.3 m); a shaft/void gap is wider. Gating on this
        /// thickness scale - rather than the <c>BucketSize</c> slab, which the analytical wrapper floors at 0.4 m
        /// (§I) - is what lets a real 0.3-0.4 m void survive Stage A while a thin partition still collapses.
        /// 0.3 m is a generous maximum wall thickness; a pair separated by more is not one wall's two skins.
        /// </summary>
        public const double OPPOSED_PARTITION_MAX_SEPARATION = 0.3;

        /// <summary>
        /// Collapse each back-to-back partition pair onto the smaller skin's plane, with gates that distinguish a
        /// real shared partition from geometry that merely looks like one:
        /// <list type="number">
        /// <item><b>Anti-parallel normals</b> - the two skins face opposite rooms (a same-facing duplicate is
        /// left to the weighted bucket snap).</item>
        /// <item><b>Within-bucket and in-plane overlap</b> - near-coincident and sharing surface, not two walls
        /// a room apart.</item>
        /// <item><b>Thickness-scale separation</b> (Phase 2, <see cref="OPPOSED_PARTITION_MAX_SEPARATION"/>,
        /// <see cref="SnappedPanel.PerpendicularSeparation"/>) - the skins must sit within a wall thickness, not
        /// the 0.4 m-floored bucket slab. A wider gap is a genuine void (a shaft) and must survive Stage A.</item>
        /// <item><b>In-plane overlap ratio</b> (Phase 2, <see cref="OPPOSED_PARTITION_MIN_OVERLAP_RATIO"/>) - gated
        /// on the overlap <em>footprint</em>, not full face area, so a door-cut skin (same footprint, smaller area)
        /// collapses while a partial-overlap mis-pair (a long wall vs a short partition) does not.</item>
        /// </list>
        /// <para>
        /// The plan (§E Phase 2) proposed a <em>normal-sign</em> separation test (collapse only "facing-away"
        /// skins). That proved unreliable on the real fixtures: SAM/Revit import winding orients a real
        /// partition's skin normals <em>toward</em> each other (into the wall core), the opposite of a clean
        /// synthetic model, so the sign test mis-classified genuine partitions as voids and regressed
        /// <c>whole-level-tilted</c> from 22 to 20 cells. The winding-independent thickness-separation gate
        /// achieves the same goal (keep a wide void, collapse a thin partition) without depending on normal
        /// orientation - the empirical-recalibration methodology of §A.
        /// </para>
        /// Rejections are recorded as <see cref="DiagnosticCode.RejectedCollapse"/> so every kept pair carries its
        /// reason. Largest-area first, so the outer (larger) skin is projected onto its smaller partner's plane
        /// (the fragile room's side, which the post-resolve fill cannot re-grow); each face is consumed once.
        /// </summary>
        /// <summary>
        /// Appends a <see cref="CleanRecord"/> for a Stage A clean mutation, keyed by the panels' representative
        /// source-face indices (their first <see cref="SnappedPanel.SourceIndices"/>). A NO-OP when
        /// <paramref name="records"/> is null - the null-recorder geometry-parity guarantee
        /// (docs/CONTROLLED_WORKFLOW_PLAN.md §4.4): recording is a pure side effect on an optional sink and never
        /// touches the geometry.
        /// </summary>
        internal static void RecordClean(List<CleanRecord> records, SnappedPanel panel, SnappedPanel backer, CleanRecordKind kind, double distanceMoved, int levelGroupIndex = -1)
        {
            if (records == null || panel == null)
            {
                return;
            }

            int sourceIndex = RepresentativeSource(panel);
            int backerIndex = backer == null || ReferenceEquals(panel, backer) ? -1 : RepresentativeSource(backer);
            records.Add(new CleanRecord(sourceIndex, backerIndex, kind, distanceMoved, levelGroupIndex));
        }

        public static void SnapOpposedPartitions(List<SnappedPanel> panels, double toleranceAngle, double toleranceDistance, SolverDiagnostics diagnostics = null, List<CleanRecord> records = null)
        {
            if (panels == null || panels.Count < 2)
            {
                return;
            }

            double minDot = System.Math.Cos(toleranceAngle);

            // Largest area first: the outer (larger) skin a is projected onto the inner (smaller) skin b's plane. Equal areas are
            // ranked by position relative to the model centroid, not by floating-point noise or input order (SAM-BIM/SAM_OCCT#93).
            List<SnappedPanel> ordered = TieBreak.ByAreaDescending(panels.Where(x => x != null && x.Plane != null));
            // Two areas tie exactly when the ranking treats them as equal, also across a chain of near-ties.
            Dictionary<SnappedPanel, int> areaClass = TieBreak.Classes(ordered.Distinct(), x => x.GetArea(), TieBreak.AreaTolerance);

            for (int i = 0; i < ordered.Count; i++)
            {
                SnappedPanel a = ordered[i];
                if (a.Snapped || a.Plane == null)
                {
                    continue;
                }

                for (int j = i + 1; j < ordered.Count; j++)
                {
                    SnappedPanel b = ordered[j];
                    if (b.Snapped || b.Plane == null)
                    {
                        continue;
                    }

                    // Opposing (anti-parallel) normals only: the two skins face opposite rooms. A same-facing
                    // pair (dot > 0) is a genuine double-wall - leave it to the weighted bucket snap.
                    if (a.Plane.Normal.Unit.DotProduct(b.Plane.Normal.Unit) > -minDot)
                    {
                        continue;
                    }

                    // Near-coincident (within the capture slab) AND sharing surface in-plane: a real
                    // back-to-back partition, not two distinct parallel walls a room apart.
                    if (!a.BucketContains(b, out bool _) || !a.OverlapsInPlane(b, toleranceDistance))
                    {
                        continue;
                    }

                    // Thickness-scale separation gate (Phase 2): the two skins must sit within a wall thickness,
                    // not the 0.4 m-floored bucket. A wider anti-parallel, overlapping pair bounds a genuine void
                    // (a shaft) and must survive Stage A - the shaft-void fix.
                    if (a.PerpendicularSeparation(b) > OPPOSED_PARTITION_MAX_SEPARATION)
                    {
                        // Contact proven from the source evidence of both panels (design rev 5): the pair is two skins of one
                        // solid wall, not the sides of a void. It is not collapsed onto the smaller skin here (and no void is
                        // reported); the weighted snap below applies its own eligibility and moves both to the midpoint.
                        if (ContactVoidGuard.Releases(a, b, out string _))
                        {
                            continue;
                        }

                        diagnostics?.Add(SolverStage.Snap, DiagnosticCode.RejectedCollapse, OcctDiagnosticSeverity.Info,
                            string.Format("Opposed pair is {0:0.###} m apart (> {1} m wall thickness) - a real void (e.g. a shaft), not collapsed.",
                                a.PerpendicularSeparation(b), OPPOSED_PARTITION_MAX_SEPARATION),
                            face3D: a.Face3D, toleranceUsed: OPPOSED_PARTITION_MAX_SEPARATION);
                        continue;
                    }

                    // Overlap-footprint gate (Phase 2): the two skins must occupy (near) the same footprint.
                    // Gated on the overlap region, not full face area, so a door-cut skin (same footprint,
                    // smaller area) still collapses while a partial-overlap mis-pair (a long shared wall caught
                    // against a short partition) is left put.
                    double overlapRatio = a.InPlaneOverlapRatio(b);
                    if (overlapRatio < OPPOSED_PARTITION_MIN_OVERLAP_RATIO)
                    {
                        diagnostics?.Add(SolverStage.Snap, DiagnosticCode.RejectedCollapse, OcctDiagnosticSeverity.Info,
                            string.Format("Opposed pair overlaps only {0:P2} of the larger footprint (< {1:P2}) - distinct walls, not one partition.",
                                overlapRatio, OPPOSED_PARTITION_MIN_OVERLAP_RATIO),
                            face3D: a.Face3D, toleranceUsed: toleranceDistance);
                        continue;
                    }

                    // Project the larger skin onto the smaller skin's plane (the fragile room's side), and mark
                    // the smaller skin consumed (a no-op self-projection) so the weighted snap leaves it put.
                    double collapseDistance = a.PerpendicularSeparation(b); // captured before the move

                    // Congruent skins: no smaller side to prefer, so each moves half the separation onto the shared midplane, the
                    // same plane whichever skin ranks first (OD-2, SAM-BIM/SAM_OCCT#93).
                    Plane midplane = areaClass[a] == areaClass[b] ? TieBreak.SymmetricMidplane(a, b) : null;
                    if (midplane != null)
                    {
                        if (!a.TryMoveBody(midplane, b))
                        {
                            continue; // a skin cannot be projected: neither moves
                        }

                        a.CollapsedHalfThickness = collapseDistance / 2.0;
                        b.CollapsedHalfThickness = collapseDistance / 2.0;
                        a.JoinSkin(b);
                        RecordClean(records, a, b, CleanRecordKind.OpposedCollapsed, collapseDistance / 2.0);
                        break; // a is consumed; move to the next a
                    }

                    a.SnapToBacker(b.Plane);
                    b.SnapToBacker(b.Plane);
                    RecordClean(records, a, b, CleanRecordKind.OpposedCollapsed, collapseDistance);
                    break; // a is consumed; move to the next a
                }
            }
        }

        /// <summary>
        /// Sorts <paramref name="panels"/> by the snap-priority law (Phase 2b - the 2D
        /// <c>SnapAndAdjustWalls</c> ordering, SAM_Solver <c>SnapSolver.cs:962-967</c>, lifted to 3D): backers
        /// are processed before subordinates, and a tie at one key is broken by the next. <b>Weight</b>
        /// descending (primary - who dominates), then <b>BucketSize</b> descending (secondary - a wider
        /// capture reach outranks a narrower one at equal weight, so the panel that can actually reach a
        /// distant equal-weight partner is the one whose bucket does the reaching), then <b>Area</b>
        /// descending (tertiary - the larger surface anchors the smaller, mirroring the 2D law's Length key).
        /// Exposed (not inlined into <see cref="Snap"/>) so the ordering law itself is unit-testable.
        /// </summary>
        public static List<SnappedPanel> OrderForSnap(IEnumerable<SnappedPanel> panels)
        {
            // Each key is compared within a tolerance, and panels equal on all three are ranked by position relative to the model
            // centroid, then by source index: neither floating-point noise in a length-derived weight nor the input order decides
            // who backs whom (SAM-BIM/SAM_OCCT#93). Values that do not tie keep the plain descending order.
            return TieBreak.BySnapPriority(panels);
        }

        /// <summary>
        /// Cheap bounding-box pre-filter for <see cref="Snap"/>'s candidate scan (Phase 2b, "shared with
        /// Phase 9"): only panels whose 3D bounding box lies within <paramref name="margin"/> of
        /// <paramref name="backer"/>'s box can possibly satisfy <c>BucketContains</c>/<c>AbutsColinearWithin</c>,
        /// so this rejects the rest before the more expensive plane/footprint predicates run. A superset, never
        /// a false negative: <paramref name="margin"/> should be at least as large as the reach any downstream
        /// test can accept (the caller passes backer's bucket size plus the colinear-align offset).
        /// </summary>
        public static IEnumerable<SnappedPanel> CandidatePanelsNear(SnappedPanel backer, IEnumerable<SnappedPanel> panels, double margin)
        {
            BoundingBox3D backerBox = backer?.GetBoundingBox();
            if (backerBox == null || panels == null)
            {
                yield break;
            }

            foreach (SnappedPanel candidate in panels)
            {
                BoundingBox3D box = candidate?.GetBoundingBox();
                if (box == null)
                {
                    continue;
                }

                if (backerBox.Min.X - margin <= box.Max.X && backerBox.Max.X + margin >= box.Min.X
                    && backerBox.Min.Y - margin <= box.Max.Y && backerBox.Max.Y + margin >= box.Min.Y
                    && backerBox.Min.Z - margin <= box.Max.Z && backerBox.Max.Z + margin >= box.Min.Z)
                {
                    yield return candidate;
                }
            }
        }

        /// <summary>
        /// Managed snap - ONE pass (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md §F "the live one-shot
        /// greedy pass"; <see cref="SnapStage.SnapToFixedPoint"/> is what iterates this to convergence,
        /// Phase 2b). Sorts by <see cref="OrderForSnap"/> so backers are processed first, then projects each
        /// not-yet-snapped, near-parallel panel within reach onto the backer plane when either: (a) it lies
        /// within the backer's bucket slab AND overlaps it in-plane (a genuine double-wall); or (b) backer
        /// and candidate are both (near) vertical walls that are consecutive segments of one run - abutting
        /// or overlapping along the run, heights overlapping - offset by no more than
        /// <paramref name="alignColinearOffset"/> (a small Y-jog at a step). A near-parallel panel that
        /// merely passes through the slab but covers a different part of the plane (the next bay's wall),
        /// or is offset by more than the align distance, is a distinct wall and is left where it is.
        /// <para>
        /// Equal-weight (within 1%) pairs use the midpoint rule (Phase 2b, mirrors the 2D solver's tie-break,
        /// <see cref="SnappedPanel.MoveToMidplaneWith"/>): BOTH panels move to the midplane and BOTH buckets
        /// grow by the distance moved, rather than the earlier-sorted panel staying an unconditional backer.
        /// </para>
        /// <para>
        /// A pair admitted by (b) alone is left where it is when the move would turn the candidate by more than the arc tolerance
        /// and break a finite run-end connection with a third, near-parallel panel (<see cref="BendVeto"/>): a genuine bend is
        /// kept rather than straightened into a step.
        /// </para>
        /// </summary>
        /// <returns>True when at least one panel moved this pass - the fixed-point loop's convergence signal.</returns>
        public static bool Snap(List<SnappedPanel> panels, double toleranceAngle, double toleranceArcAngle, double toleranceDistance = Tolerance.Distance, double verticalAngleTolerance = 20 * (System.Math.PI / 180), double alignColinearOffset = 0.3, List<CleanRecord> records = null)
        {
            return Snap(panels, toleranceAngle, toleranceArcAngle, toleranceDistance, verticalAngleTolerance, alignColinearOffset, records, (Vector3D)null);
        }

        /// <summary>As the one-pass <c>Snap</c>, with the wall-abut rule (b) reading heights along <paramref name="up"/> - the
        /// model-up axis of the level (the solver's <c>Up</c>); null keeps world Z.</summary>
        public static bool Snap(List<SnappedPanel> panels, double toleranceAngle, double toleranceArcAngle, double toleranceDistance, double verticalAngleTolerance, double alignColinearOffset, List<CleanRecord> records, Vector3D up)
        {
            if (panels == null || panels.Count < 2)
            {
                return false;
            }

            List<SnappedPanel> ordered = OrderForSnap(panels);
            // Weights are equal exactly when the ranking treats them as equal, also across a chain of near-ties.
            Dictionary<SnappedPanel, int> weightClass = TieBreak.Classes(ordered.Where(x => x != null).Distinct(), x => x.Weight, 0.0);
            bool anyChanged = false;

            for (int i = 0; i < ordered.Count; i++)
            {
                SnappedPanel backer = ordered[i];
                if (backer.Plane == null)
                {
                    continue;
                }

                double margin = backer.BucketSize + alignColinearOffset;
                foreach (SnappedPanel candidate in CandidatePanelsNear(backer, ordered.Skip(i + 1), margin).ToList())
                {
                    if (candidate.Snapped || candidate.Plane == null)
                    {
                        continue;
                    }

                    // Near-parallel panels snap onto the backer. Equal-weight neighbours are captured too
                    // (see the midpoint rule below); the sort guarantees candidate.Weight <= backer.Weight,
                    // so only a strictly higher-weight candidate (never produced by the sort) is skipped. Weights equal within the
                    // sort's tolerance are equal here too: noise in a length-derived weight must not refuse the pair
                    // (SAM-BIM/SAM_OCCT#93).
                    if (weightClass[candidate] > weightClass[backer])
                    {
                        continue;
                    }

                    // A fully captured neighbour tolerates a larger angle (it is clearly the same
                    // surface); a partially captured one must be near-parallel. Mirrors the 2D solver.
                    bool withinBucket = backer.BucketContains(candidate, out bool fully);
                    double angleTolerance = fully ? toleranceAngle : toleranceArcAngle;
                    if (!backer.IsParallelWith(candidate, angleTolerance))
                    {
                        continue;
                    }

                    // (a) A genuine double-wall: within the bucket slab AND sharing surface in-plane. A
                    // near-parallel wall that sits over a different part of the plane (the next bay's wall)
                    // is a separate wall and must not be dragged onto its neighbour. The in-plane overlap must
                    // also cover a real fraction of the larger footprint (Phase 2b): two distinct walls that
                    // merely share a supporting plane - e.g. two perimeter walls of a tilted level at a similar
                    // plane offset but metres apart in-plane - touch only at a corner (ratio well below the
                    // floor) and must NOT collapse together, which would drag one wall off its room and merge
                    // two cells. The co-parallel analogue of SnapOpposedPartitions' overlap-ratio gate, but at
                    // a lower floor because a genuine co-parallel double-wall (offset along the run, or unequal
                    // skins) legitimately overlaps less fully than a coincident opposed partition.
                    bool overlap = withinBucket
                        && backer.OverlapsInPlane(candidate, toleranceDistance)
                        && backer.InPlaneOverlapRatio(candidate) >= COPARALLEL_SNAP_MIN_OVERLAP_RATIO;

                    // (b) Consecutive segments of one vertical wall run with a small perpendicular jog at a
                    // step: abutting/overlapping along the run, heights overlapping, offset within the align
                    // distance. Aligns the jog onto one plane. Restricted to walls so stacked floor/roof
                    // tiles at different levels are never merged; independent of the bucket so a jog wider
                    // than the bucket still aligns.
                    bool abut = alignColinearOffset > toleranceDistance
                        && backer.IsVertical(verticalAngleTolerance) && candidate.IsVertical(verticalAngleTolerance)
                        && backer.AbutsColinearWithin(candidate, alignColinearOffset, toleranceDistance, up);

                    if (!overlap && !abut)
                    {
                        continue;
                    }

                    // Void guard (Phase 2): never collapse an OPPOSING (anti-parallel) pair separated by more
                    // than a wall thickness - that is a genuine void (a shaft), not a double-wall. Thin opposing
                    // partitions were already consumed by SnapOpposedPartitions (marked Snapped, skipped above),
                    // so any opposing pair reaching here beyond the thickness ceiling bounds real space and must
                    // survive Stage A. IsParallelWith treats anti-parallel as parallel, so without this the
                    // weighted snap would delete the void just like the pre-Phase-2 opposed-collapse did.
                    // Released only when the pair is eligible through the overlap branch (not merely an abutting jog) AND the
                    // source evidence of both panels proves contact (design rev 5, ContactVoidGuard).
                    if (backer.Plane.Normal.Unit.DotProduct(candidate.Plane.Normal.Unit) < 0
                        && backer.PerpendicularSeparation(candidate) > OPPOSED_PARTITION_MAX_SEPARATION
                        && !(overlap && ContactVoidGuard.Releases(backer, candidate, out string _)))
                    {
                        continue;
                    }

                    // The same guard across the bodies: a panel must not reach the far side of a void through a panel that stands
                    // between the two sides (SAM-BIM/SAM_OCCT#93).
                    if (backer.Body != null && backer.ClosesAuthoredVoid(candidate, OPPOSED_PARTITION_MAX_SEPARATION, toleranceDistance))
                    {
                        continue;
                    }

                    // Equal-weight (within 1%) midpoint rule (Phase 2b): move BOTH to the midplane and grow
                    // BOTH buckets by the distance moved, instead of treating the earlier-sorted panel as an
                    // unconditional backer. Reads backer.Plane live, so a backer already moved by an earlier
                    // candidate in this SAME pass is reached from its updated position.
                    bool equalWeight = System.Math.Abs(backer.Weight - candidate.Weight) <= backer.Weight * 0.01;

                    // Bend veto: a pair admitted by rule (b) alone is not moved when the move would rotate the candidate and break a
                    // finite connection at one of its run ends with a third, near-parallel panel (a continuation or junction block of a
                    // real bend). The target is the plane the move below gives the candidate: the equal-weight midplane, or the backer.
                    if (abut && !overlap
                        && BendVeto.Refuses(candidate, backer, equalWeight ? backer.MidplaneWith(candidate, toleranceDistance) : backer.Plane, ordered, toleranceAngle, toleranceArcAngle, toleranceDistance, up, out string _))
                    {
                        continue;
                    }

                    if (equalWeight)
                    {
                        // Both move or neither does: the candidate is known to have a valid projection before the backer moves.
                        if (!candidate.CanProjectOnto(backer.MidplaneWith(candidate, toleranceDistance)))
                        {
                            continue;
                        }

                        double halfOffset = backer.PerpendicularSeparation(candidate) * (1.0 - backer.MidplaneShare(candidate));
                        bool backerMoved = backer.MoveToMidplaneWith(candidate, toleranceDistance);
                        bool candidateMoved = candidate.SnapToBacker(backer.Plane);
                        if (candidateMoved)
                        {
                            candidate.GrowBucket(halfOffset);
                            // From now on they move together, so a third equal wall brings all of them to the mean of the stack
                            // whichever pair of it was captured first.
                            backer.JoinBody(candidate);
                            RecordClean(records, candidate, backer, CleanRecordKind.SnappedToBacker, halfOffset);
                        }

                        anyChanged = anyChanged || backerMoved || candidateMoved;
                    }
                    else
                    {
                        double snapDistance = backer.PerpendicularSeparation(candidate); // captured before the move
                        if (candidate.SnapToBacker(backer.Plane))
                        {
                            RecordClean(records, candidate, backer, CleanRecordKind.SnappedToBacker, snapDistance);
                            anyChanged = true;
                        }
                    }
                }
            }

            return anyChanged;
        }

        /// <summary>
        /// Minimum in-plane overlap ratio, measured against the SMALLER footprint
        /// (<see cref="SnappedPanel.InPlaneOverlapRatioVsSmaller"/>), for two walls to belong to one stack in
        /// <see cref="ConsolidateWallStacks"/>. Genuine double-wall skins and a room wall facing a longer
        /// building face both score 0.95+; corner-touch mis-pairs (the whole-level-tilted class the
        /// <see cref="COPARALLEL_SNAP_MIN_OVERLAP_RATIO"/> guard was calibrated on) score far below.
        /// </summary>
        public const double STACK_CONSOLIDATION_MIN_OVERLAP_RATIO = 0.75;

        /// <summary>
        /// Explicit double-wall consolidation (opt-in, <paramref name="doubleWallGap"/> &gt; 0): collapses each
        /// CHAIN of near-parallel, in-plane-overlapping vertical walls whose neighbouring planes sit within
        /// <paramref name="doubleWallGap"/> onto the chain's dominant (largest-area) plane, in ONE deterministic
        /// closed-form pass - the wall analogue of <see cref="NormalizeCaps"/>' group-then-project. Runs AFTER
        /// <see cref="SnapStage.SnapToFixedPoint"/> because it exists to finish what the pairwise snap cannot:
        /// (1) the snap's midpoint cascade marks every merged panel <c>Snapped</c>, so a 3+ wall stack freezes
        /// into residue planes a bucket of ANY size can no longer move (the towers 0.055/0.139 m sliver cells);
        /// (2) the snap's void guard (<see cref="OPPOSED_PARTITION_MAX_SEPARATION"/>) rightly refuses anti-parallel
        /// pairs wider than a wall thickness, and this pass is the USER's explicit declaration that such a gap
        /// (up to <paramref name="doubleWallGap"/>) is a modeling artifact, not a real shaft.
        /// <para>
        /// Stack membership is transitive (union-find over pairwise edges), but every member's final projection
        /// distance onto the dominant plane is capped at <paramref name="doubleWallGap"/> - a chain can span
        /// wider than the gap, yet no individual wall may travel farther than the user allowed, which bounds
        /// drift by construction (the runaway-chain failure mode of the align collapse zone cannot occur).
        /// A member beyond the cap stays put and is reported. <c>Snapped</c> flags are ignored on entry (the
        /// residue planes ARE Snapped panels) and set by the projection itself.
        /// </para>
        /// </summary>
        /// <returns>The number of panels moved.</returns>
        public static int ConsolidateWallStacks(
            List<SnappedPanel> panels,
            double doubleWallGap,
            double toleranceAngle,
            double toleranceDistance,
            double verticalAngleTolerance = 20 * (System.Math.PI / 180),
            SolverDiagnostics diagnostics = null,
            List<CleanRecord> records = null)
        {
            bool anyRange = panels != null && panels.Any(x => x?.ConsolidationRange > toleranceDistance);
            if ((doubleWallGap <= toleranceDistance && !anyRange) || panels == null)
            {
                return 0;
            }

            // Walls always participate. Caps (non-vertical panels) participate only when they carry a
            // stamped range (the user explicitly opted this cap in). The dominant-is-largest-area rule
            // keeps walls as the natural dominants; a cap becomes dominant only when it is the sole
            // stamped panel in its component (a deliberate user cue).
            List<SnappedPanel> walls = panels
                .Where(x => x?.Plane != null && x.Face3D != null && x.Face3D.IsValid() &&
                    (x.IsVertical(verticalAngleTolerance) || x.ConsolidationRange > toleranceDistance))
                .ToList();

            // Effective consolidation range for a panel: stamped range wins; for unstamped walls the
            // global doubleWallGap applies; for unstamped caps the range is zero (no participation
            // without a stamp — the wall-only filter above already removed them).
            double EffRange(SnappedPanel p)
            {
                double range = p.ConsolidationRange;
                if (range > toleranceDistance)
                {
                    return range;
                }
                return p.IsVertical(verticalAngleTolerance) ? doubleWallGap : 0.0;
            }

            // Skins collapsed onto one plane move as one body, so the range of any of them is the range of all.
            double BodyRange(SnappedPanel p)
            {
                return p.Members.Max(EffRange);
            }

            // True for a body that is consolidated because doubleWallGap says so, not because of a range stamped on its panels.
            bool Declared(SnappedPanel p)
            {
                return doubleWallGap > toleranceDistance && p.Members.All(x => x.ConsolidationRange <= toleranceDistance && x.IsVertical(verticalAngleTolerance));
            }

            if (walls.Count < 2)
            {
                return 0;
            }

            // Union-find over the pairwise stack test: near-parallel, planes within the gap, sharing
            // in-plane surface, and the smaller footprint (near-)inside the larger. All four predicates are
            // evaluated on the CURRENT (post-snap) geometry.
            int[] parent = new int[walls.Count];
            for (int i = 0; i < walls.Count; i++)
            {
                parent[i] = i;
            }

            int Find(int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }

                return i;
            }

            double minDot = System.Math.Cos(toleranceAngle);
            int nearMissCount = 0;
            const int nearMissMax = 10;
            for (int i = 0; i < walls.Count; i++)
            {
                for (int j = i + 1; j < walls.Count; j++)
                {
                    SnappedPanel a = walls[i];
                    SnappedPanel b = walls[j];

                    if (System.Math.Abs(a.Plane.Normal.Unit.DotProduct(b.Plane.Normal.Unit)) < minDot)
                    {
                        continue;
                    }

                    double separation = a.PerpendicularSeparation(b);
                    if (separation <= toleranceDistance)
                    {
                        continue; // already coplanar (nothing to consolidate)
                    }

                    if (!a.OverlapsInPlane(b, toleranceDistance))
                    {
                        continue;
                    }

                    if (a.InPlaneOverlapRatioVsSmaller(b) < STACK_CONSOLIDATION_MIN_OVERLAP_RATIO)
                    {
                        continue;
                    }

                    // Pair passes all consolidation gates except possibly the gap.
                    double pairGap = System.Math.Max(BodyRange(a), BodyRange(b));
                    if (pairGap <= toleranceDistance)
                    {
                        continue; // neither side allows a meaningful merge
                    }

                    // doubleWallGap is a statement about the walls as drawn: an earlier snap that moved one of them a little
                    // further off does not take the pair out of it.
                    if (separation > pairGap && !(Declared(a) && Declared(b) && a.AuthoredSeparation(b) <= doubleWallGap))
                    {
                        // Near-miss: pair passes parallel+overlap+ratio but the gap is wide.
                        if (separation <= 2 * pairGap)
                        {
                            nearMissCount++;
                            if (nearMissCount <= nearMissMax)
                            {
                                diagnostics?.Add(SolverStage.Snap, DiagnosticCode.ConsolidationNearMiss, OcctDiagnosticSeverity.Info,
                                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                        "Consolidation near-miss: pair at ({0:0.###},{1:0.###},{2:0.###}) and ({3:0.###},{4:0.###},{5:0.###}) separated by {6:0.###} m > pair gap ({7:0.###} m); raise doubleWallGap_ or stamp to >= {8:0.###} m to merge.",
                                        a.GetBoundingBox()?.GetCentroid()?.X ?? 0, a.GetBoundingBox()?.GetCentroid()?.Y ?? 0, a.GetBoundingBox()?.GetCentroid()?.Z ?? 0,
                                        b.GetBoundingBox()?.GetCentroid()?.X ?? 0, b.GetBoundingBox()?.GetCentroid()?.Y ?? 0, b.GetBoundingBox()?.GetCentroid()?.Z ?? 0,
                                        separation, pairGap, separation),
                                    face3D: a.Face3D, toleranceUsed: pairGap);
                            }
                        }
                        continue;
                    }

                    int rootA = Find(i);
                    int rootB = Find(j);
                    if (rootA != rootB)
                    {
                        parent[rootB] = rootA;
                    }
                }
            }

            // The panels of one body move together: they are in one component even when none of their pairs qualifies.
            Dictionary<SnappedPanel, int> wallIndex = new Dictionary<SnappedPanel, int>();
            for (int i = 0; i < walls.Count; i++)
            {
                wallIndex[walls[i]] = i;
            }

            for (int i = 0; i < walls.Count; i++)
            {
                foreach (SnappedPanel member in walls[i].Members)
                {
                    if (wallIndex.TryGetValue(member, out int j) && Find(i) != Find(j))
                    {
                        parent[Find(j)] = Find(i);
                    }
                }
            }

            // Per component: project every member onto the dominant (largest-area) member's plane, each move
            // capped at the gap. Largest-area dominant mirrors NormalizeCaps / SnapOpposedPartitions ordering. When several members
            // tie for the largest area there is no dominant one, and they meet on their mean plane, as two congruent opposed skins
            // do (OD-2, SAM-BIM/SAM_OCCT#93): neither the input order nor a panel elsewhere decides which of them stays.
            int moved = 0;
            int movedCapEdges = 0;
            HashSet<SnappedPanel> insetCapsMoved = new HashSet<SnappedPanel>();
            foreach (var component in Enumerable.Range(0, walls.Count).GroupBy(Find).Where(g => g.Count() > 1))
            {
                List<SnappedPanel> members = TieBreak.ByAreaDescending(component.Select(k => walls[k]));
                SnappedPanel dominant = members[0];
                Dictionary<SnappedPanel, int> areaClass = TieBreak.Classes(members, x => x.GetArea(), TieBreak.AreaTolerance);
                List<SnappedPanel> leaders = members.Where(x => areaClass[x] == areaClass[dominant]).ToList();
                Plane target = leaders.All(x => dominant.PerpendicularSeparation(x) <= toleranceDistance) ? dominant.Plane : TieBreak.MeanPlane(leaders);
                if (target == null)
                {
                    continue;
                }

                double dominantRange = leaders.Max(BodyRange);
                double Off(SnappedPanel p) => System.Math.Abs(target.Distance(TieBreak.Centroid(p.Face3D)));

                // The bodies of the stack, nearest to the target plane first. Each goes there as a whole or stays as a whole.
                List<SnappedPanel> bodies = members.GroupBy(x => x.Members[0]).Select(x => x.First()).ToList();
                Dictionary<SnappedPanel, int> rank = bodies.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i);
                bodies = TieBreak.Order(bodies, new[] { TieBreak.Key(Off, false, TieBreak.LengthTolerance) }, x => rank[x]);

                List<SnappedPanel> onTarget = new List<SnappedPanel>();
                foreach (SnappedPanel body in bodies)
                {
                    double distance = Off(body);
                    double travelCap = System.Math.Max(BodyRange(body), dominantRange);
                    // A slab or partition collapsed onto its midplane has already travelled: its skins are held to the cap from
                    // where they were drawn.
                    double travel = body.Members.Any(x => x.CollapsedHalfThickness > 0) ? System.Math.Max(distance, body.AuthoredTravel(target)) : distance;
                    bool tooFar = distance > toleranceDistance && (travelCap <= toleranceDistance || travel > travelCap);
                    // doubleWallGap declares that walls chained within it are one double wall, whatever the depth of the chain. A
                    // range stamped on a panel says how far that panel reaches, not what lies between: there the drawn void counts.
                    bool declared = Declared(body) && travelCap <= doubleWallGap + toleranceDistance;
                    if (!tooFar && (declared || !onTarget.Any(x => x.ClosesAuthoredVoid(body, System.Math.Max(travelCap, BodyRange(x)), toleranceDistance))))
                    {
                        onTarget.Add(body);
                        continue;
                    }

                    diagnostics?.Add(SolverStage.Snap, DiagnosticCode.RejectedCollapse, OcctDiagnosticSeverity.Info,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            tooFar
                                ? "Wall-stack consolidation left one wall put: {0:0.###} m from the stack's dominant plane (> travel cap {1:0.###} m)."
                                : "Wall-stack consolidation left one wall put: {0:0.###} m from the stack's dominant plane, it faces a wall of the stack drawn more than {1:0.###} m away (a possible void).",
                            travel, travelCap),
                        face3D: body.Face3D, toleranceUsed: travelCap);
                }

                if (onTarget.Count < 2)
                {
                    continue; // a single body has nothing to meet there
                }

                int movedInStack = 0;
                foreach (SnappedPanel body in onTarget.OrderBy(x => x.Members.Contains(dominant) ? 0 : 1))
                {
                    List<(SnappedPanel Member, double Distance, Plane OldPlane, Segment3D OldFoot, BoundingBox3D OldBox)> before = body.Members
                        .Select(x => (x, Off(x), x.Plane, x.GetBaseSegment(toleranceDistance), x.GetBoundingBox()))
                        .ToList();
                    if (before.All(x => x.Distance <= toleranceDistance) || !body.TryMoveBody(target))
                    {
                        continue; // already on the plane, or a member has no valid projection and the whole body stays
                    }

                    foreach ((SnappedPanel member, double distance, Plane oldPlane, Segment3D oldFoot, BoundingBox3D oldBox) in before)
                    {
                        RecordClean(records, member, dominant, CleanRecordKind.StackConsolidated, distance);
                        movedInStack++;

                        // Drag abutting wall ends only for vertical walls (walls have junction partners).
                        List<Segment3D> sourceFeet = null;
                        if (member.IsVertical(verticalAngleTolerance))
                        {
                            sourceFeet = SourceFeet(member, toleranceDistance);
                            DragAbuttingWallEnds(walls, member, dominant, oldPlane, oldFoot, oldBox, sourceFeet, toleranceDistance, diagnostics);
                        }

                        // The move also vacates the plane for caps (floors/roofs) whose edge abutted the old
                        // plane - without this drag, the cap's edge stays at the old plane, leaving an open
                        // seam the fill pass (capped by fillMargin) may not bridge. Drag the cap edge by the
                        // actual move distance (d + tol), never fillMargin, so the cap follows the wall.
                        int capDragged = DragAbuttingCapEdges(panels, member, oldPlane, oldFoot, oldBox, sourceFeet, distance, toleranceAngle, toleranceDistance, verticalAngleTolerance, insetCapsMoved, diagnostics);
                        movedCapEdges += capDragged;
                    }
                }

                if (movedInStack > 0)
                {
                    moved += movedInStack;
                    diagnostics?.Add(SolverStage.Snap, DiagnosticCode.ConsolidatedStack, OcctDiagnosticSeverity.Info,
                        string.Format("Wall-stack consolidation (doubleWallGap {0:0.###} m): {1} of {2} stacked wall(s) projected onto the dominant plane, {3} cap edge(s) dragged.",
                            doubleWallGap, movedInStack, members.Count, movedCapEdges),
                        face3D: dominant.Face3D, toleranceUsed: doubleWallGap);
                    movedCapEdges = 0;
                }
            }

            if (nearMissCount > nearMissMax)
            {
                diagnostics?.Add(SolverStage.Snap, DiagnosticCode.ConsolidationNearMiss, OcctDiagnosticSeverity.Info,
                    string.Format("(+{0} more consolidation near-misses suppressed; raise doubleWallGap_ to merge them.)", nearMissCount - nearMissMax));
            }

            return moved;
        }

        /// <summary>
        /// How far (metres) a perpendicular wall's plan END may sit off a consolidated wall's OLD plane and
        /// still count as having terminated ON it (a T/L junction), so <see cref="DragAbuttingWallEnds"/>
        /// carries it to the new plane. Sized to the native sew tolerance scale (0.01) with margin for the
        /// end sloppiness real imports show (observed 0.003 m on whole-level-towers) - far below any real
        /// wall-to-wall gap, so an end belonging to a DIFFERENT junction is never grabbed.
        /// </summary>
        public const double STACK_FOLLOW_END_TOLERANCE = 0.02;

        /// <summary>
        /// After <see cref="ConsolidateWallStacks"/> moved <paramref name="movedWall"/> off
        /// <paramref name="oldPlane"/>: every other (non-parallel) wall whose plan foot END terminated on the
        /// old plane - within <see cref="STACK_FOLLOW_END_TOLERANCE"/> of the old foot segment, storeys
        /// overlapping - has that end dragged onto the wall's NEW plane, keeping the T/L junction closed.
        /// The plan-loop extend cannot substitute for this: it matches wall lines in plan only (Z-ignorant),
        /// so on a model whose storey faces step in plan (the towers) a hanging end reads as already met by
        /// an upper storey's line and is never re-extended.
        /// <para>
        /// An earlier plane snap of the PARTNER slides its end along the old plane, possibly past the end of the
        /// old foot (the nine-space North0 north wall: snapped 0.046 m onto North1's, so its end overshoots the
        /// foot by 0.046 m). Such an end is still this junction's when the lineage says so
        /// (<see cref="IsSourceAssociatedEnd"/>): its source end lay on the moved wall's source foot, it has since
        /// moved only across the partner's own run, and it still lies on the old plane. It follows only when its
        /// new position lands on the existing wall of the new plane - the stack's <paramref name="dominant"/>, same
        /// storey, within <see cref="STACK_FOLLOW_END_TOLERANCE"/> of its foot - so the junction it closes exists; an
        /// end that would land past the end of that wall is left to the extend pass as before.
        /// </para>
        /// </summary>
        private static void DragAbuttingWallEnds(
            List<SnappedPanel> walls,
            SnappedPanel movedWall,
            SnappedPanel dominant,
            Plane oldPlane,
            Segment3D oldFoot,
            BoundingBox3D oldBox,
            List<Segment3D> movedSourceFeet,
            double toleranceDistance,
            SolverDiagnostics diagnostics)
        {
            if (walls == null || movedWall?.Plane == null || oldPlane == null || oldFoot == null || oldBox == null)
            {
                return;
            }

            Geometry.Planar.Point2D oldFootStart = new Geometry.Planar.Point2D(oldFoot.GetStart().X, oldFoot.GetStart().Y);
            Geometry.Planar.Point2D oldFootEnd = new Geometry.Planar.Point2D(oldFoot.GetEnd().X, oldFoot.GetEnd().Y);
            Segment3D dominantFoot = dominant?.GetBaseSegment(toleranceDistance);
            BoundingBox3D dominantBox = dominant?.GetBoundingBox();

            // A source-associated end follows only onto the existing wall of the new plane (same storey).
            Geometry.Planar.Point2D OntoDominant(Geometry.Planar.Point2D projected, BoundingBox3D partnerBox)
            {
                if (projected == null || dominantFoot == null || dominantBox == null
                    || partnerBox.Min.Z > dominantBox.Max.Z - toleranceDistance || partnerBox.Max.Z < dominantBox.Min.Z + toleranceDistance)
                {
                    return null;
                }

                double toDominant = PlanDistancePointToSegment(projected.X, projected.Y, dominantFoot.GetStart().X, dominantFoot.GetStart().Y, dominantFoot.GetEnd().X, dominantFoot.GetEnd().Y);
                return toDominant <= STACK_FOLLOW_END_TOLERANCE ? projected : null;
            }

            foreach (SnappedPanel wall in walls)
            {
                if (ReferenceEquals(wall, movedWall) || wall?.Plane == null)
                {
                    continue;
                }

                // Only junction partners: a wall near-PARALLEL to the moved one is a stack sibling (its own
                // move is the consolidation's business), not an abutting end.
                if (System.Math.Abs(wall.Plane.Normal.Unit.DotProduct(oldPlane.Normal.Unit)) > 0.7)
                {
                    continue;
                }

                // Same storey only - the Z-band overlap the plan-loop lacks.
                BoundingBox3D wallBox = wall.GetBoundingBox();
                if (wallBox == null || wallBox.Min.Z > oldBox.Max.Z - toleranceDistance || wallBox.Max.Z < oldBox.Min.Z + toleranceDistance)
                {
                    continue;
                }

                Segment3D foot = wall.GetBaseSegment(toleranceDistance);
                if (foot == null)
                {
                    continue;
                }

                Geometry.Planar.Point2D start = new Geometry.Planar.Point2D(foot.GetStart().X, foot.GetStart().Y);
                Geometry.Planar.Point2D end = new Geometry.Planar.Point2D(foot.GetEnd().X, foot.GetEnd().Y);

                Geometry.Planar.Point2D newStart = DraggedEnd(start, oldFootStart, oldFootEnd, movedWall.Plane, foot.GetStart().Z);
                Geometry.Planar.Point2D newEnd = DraggedEnd(end, oldFootStart, oldFootEnd, movedWall.Plane, foot.GetEnd().Z);

                // Lineage fallback, only for an end the geometric test missed.
                bool sourceAssociated = false;
                if (newStart == null && IsSourceAssociatedEnd(start, foot, wall, oldPlane, oldFoot, movedSourceFeet, toleranceDistance))
                {
                    newStart = OntoDominant(ProjectedEnd(start, movedWall.Plane, foot.GetStart().Z), wallBox);
                    sourceAssociated = newStart != null;
                }

                if (newEnd == null && IsSourceAssociatedEnd(end, foot, wall, oldPlane, oldFoot, movedSourceFeet, toleranceDistance))
                {
                    newEnd = OntoDominant(ProjectedEnd(end, movedWall.Plane, foot.GetEnd().Z), wallBox);
                    sourceAssociated |= newEnd != null;
                }

                if (newStart == null && newEnd == null)
                {
                    continue;
                }

                double dragged = System.Math.Max(
                    newStart == null ? 0 : newStart.Distance(start),
                    newEnd == null ? 0 : newEnd.Distance(end));

                if (wall.SetVerticalFootprint(newStart ?? start, newEnd ?? end, toleranceDistance))
                {
                    diagnostics?.Add(SolverStage.Snap, DiagnosticCode.ConsolidatedStack, OcctDiagnosticSeverity.Info,
                        sourceAssociated
                            ? string.Format("Wall-stack consolidation dragged a source-associated wall end {0:0.###} m onto the moved plane (end displaced by an earlier snap; junction kept closed).", dragged)
                            : string.Format("Wall-stack consolidation dragged an abutting wall end {0:0.###} m onto the moved plane (junction kept closed).", dragged),
                        face3D: wall.Face3D, toleranceUsed: STACK_FOLLOW_END_TOLERANCE);
                }
            }
        }

        /// <summary>
        /// Lineage test for a partner wall's plan <paramref name="end"/> that is NOT on the moved wall's old foot:
        /// true only when (1) the end still lies on the old plane (within <see cref="STACK_FOLLOW_END_TOLERANCE"/>),
        /// (2) one of the partner's SOURCE foot ends lay on one of the moved wall's SOURCE feet (the authored
        /// junction), (3) since then that end moved only across the partner's own run (a plane snap of the
        /// partner, not a slide along it), and (4) that displacement accounts for the whole overshoot past the
        /// old foot. An end of a different junction fails (2); a wall that was lengthened or trimmed fails (3).
        /// </summary>
        private static bool IsSourceAssociatedEnd(
            Geometry.Planar.Point2D end,
            Segment3D foot,
            SnappedPanel partner,
            Plane oldPlane,
            Segment3D oldFoot,
            List<Segment3D> movedSourceFeet,
            double toleranceDistance)
        {
            if (end == null || foot == null || partner == null || oldPlane == null || oldFoot == null || movedSourceFeet == null || movedSourceFeet.Count == 0)
            {
                return false;
            }

            if (System.Math.Abs(oldPlane.Distance(new Point3D(end.X, end.Y, foot.GetStart().Z))) > STACK_FOLLOW_END_TOLERANCE)
            {
                return false;
            }

            double runX = foot.GetEnd().X - foot.GetStart().X;
            double runY = foot.GetEnd().Y - foot.GetStart().Y;
            double runLength = System.Math.Sqrt((runX * runX) + (runY * runY));
            if (runLength <= toleranceDistance)
            {
                return false;
            }

            runX /= runLength;
            runY /= runLength;

            double overshoot = PlanDistancePointToSegment(end.X, end.Y, oldFoot.GetStart().X, oldFoot.GetStart().Y, oldFoot.GetEnd().X, oldFoot.GetEnd().Y);
            foreach (Segment3D sourceFoot in SourceFeet(partner, toleranceDistance))
            {
                foreach (Point3D sourceEnd in new[] { sourceFoot.GetStart(), sourceFoot.GetEnd() })
                {
                    if (!movedSourceFeet.Any(x => PlanDistancePointToSegment(sourceEnd.X, sourceEnd.Y, x.GetStart().X, x.GetStart().Y, x.GetEnd().X, x.GetEnd().Y) <= STACK_FOLLOW_END_TOLERANCE))
                    {
                        continue;
                    }

                    double dx = end.X - sourceEnd.X;
                    double dy = end.Y - sourceEnd.Y;
                    if (System.Math.Abs((dx * runX) + (dy * runY)) > STACK_FOLLOW_END_TOLERANCE)
                    {
                        continue;
                    }

                    if (overshoot <= System.Math.Sqrt((dx * dx) + (dy * dy)) + STACK_FOLLOW_END_TOLERANCE)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>True when an original (pre-snap) source face of <paramref name="cap"/> meets the height range of a source face of
        /// <paramref name="wall"/>, ends included.</summary>
        private static bool SourcesShareStorey(SnappedPanel cap, SnappedPanel wall, double toleranceDistance)
        {
            List<BoundingBox3D> wallBoxes = (wall?.SourceFace3Ds ?? new List<Face3D>()).Select(x => x?.GetBoundingBox()).Where(x => x != null).ToList();
            return (cap?.SourceFace3Ds ?? new List<Face3D>()).Select(x => x?.GetBoundingBox()).Where(x => x != null)
                .Any(x => wallBoxes.Any(y => x.Min.Z <= y.Max.Z + toleranceDistance && x.Max.Z >= y.Min.Z - toleranceDistance));
        }

        /// <summary>The plan feet of <paramref name="panel"/>'s original (pre-snap) source faces.</summary>
        private static List<Segment3D> SourceFeet(SnappedPanel panel, double toleranceDistance)
        {
            List<Segment3D> result = new List<Segment3D>();
            foreach (Face3D sourceFace3D in panel?.SourceFace3Ds ?? new List<Face3D>())
            {
                if (sourceFace3D == null || sourceFace3D.GetPlane() == null)
                {
                    continue;
                }

                Segment3D foot = new SnappedPanel(-1, sourceFace3D, 0, 0, 0).GetBaseSegment(toleranceDistance);
                if (foot != null)
                {
                    result.Add(foot);
                }
            }

            return result;
        }

        /// <summary>
        /// After <see cref="ConsolidateWallStacks"/> moved <paramref name="movedWall"/> off
        /// <paramref name="oldPlane"/>: every cap (non-vertical panel) whose boundary edge lay on the old
        /// plane — within tolerance along the wall's footprint and whose z-band overlaps the wall — gets
        /// that edge extended by the actual move distance onto the new plane. Without this drag the cap's
        /// edge stays at the old plane, leaving an open seam the <see cref="Fill"/> pass (capped by
        /// <see cref="FillMargin"/>) may not bridge when the move distance exceeds <see cref="FillMargin"/>.
        /// Reach is move-derived (<paramref name="distance"/> + tol), never <see cref="FillMargin"/>.
        /// <para>
        /// A same-storey cap that does not qualify for that drag may still be bounded by the moved wall with an
        /// authored inset (the nine-space North0 roof: its edge 0.088 m inside the wall's plane). Only that one
        /// edge follows, by the wall's signed displacement, when <see cref="MoveInsetCapEdge"/> proves the
        /// association; the inset is kept for the existing fill. Each cap follows that way at most once per pass.
        /// </para>
        /// </summary>
        /// <returns>Number of cap edges dragged.</returns>
        private static int DragAbuttingCapEdges(
            List<SnappedPanel> panels,
            SnappedPanel movedWall,
            Plane oldPlane,
            Segment3D oldFoot,
            BoundingBox3D oldBox,
            List<Segment3D> movedSourceFeet,
            double distance,
            double toleranceAngle,
            double toleranceDistance,
            double verticalAngleTolerance,
            HashSet<SnappedPanel> insetCapsMoved,
            SolverDiagnostics diagnostics)
        {
            if (panels == null || movedWall?.Plane == null || oldPlane == null || oldBox == null || distance <= toleranceDistance)
            {
                return 0;
            }

            Vector3D oldNormal = oldPlane.Normal.Unit;
            int dragged = 0;

            foreach (SnappedPanel panel in panels)
            {
                if (ReferenceEquals(panel, movedWall) || panel?.Face3D == null || !panel.Face3D.IsValid() || panel.Plane == null)
                {
                    continue;
                }

                // Caps only: non-vertical panels (floors/roofs). Skip walls.
                // Use IsVertical check but reversed: a cap is NOT vertical.
                if (panel.IsVertical(20 * (System.Math.PI / 180)))
                {
                    continue;
                }

                BoundingBox3D panelBox = panel.GetBoundingBox();
                if (panelBox == null)
                {
                    continue;
                }

                // Same storey: z-band overlap with the moved wall's old box.
                // A floor at z=0 is at the wall's base, not below it — use inclusive bounds.
                // The source faces are asked too: collapsing the two skins of a slab moves the floor off the base of the wall it was
                // authored under, by up to half the slab. It is still that wall's floor; left behind, the room stays open
                // (SAM-BIM/SAM_OCCT#93).
                if ((panelBox.Min.Z >= oldBox.Max.Z + toleranceDistance || panelBox.Max.Z <= oldBox.Min.Z - toleranceDistance)
                    && !SourcesShareStorey(panel, movedWall, toleranceDistance))
                {
                    continue;
                }

                // Plan-footprint overlap: the cap must border the moved wall in plan.
                // Use a generous plan overlap check - the cap's footprint must span the old plane region.
                // Does the cap's boundary touch the old plane? Check the cap's normal-aligned bounding extent.
                // For a near-horizontal cap and a vertical wall, the cap's bbox in the wall-normal direction
                // must include the old plane position.
                bool abutting = !(panelBox.Min.X > oldBox.Max.X + toleranceDistance || panelBox.Max.X < oldBox.Min.X - toleranceDistance ||
                    panelBox.Min.Y > oldBox.Max.Y + toleranceDistance || panelBox.Max.Y < oldBox.Min.Y - toleranceDistance)
                    && NearestBoundaryDistanceToPlane(panel, oldPlane, toleranceDistance) <= toleranceDistance;
                if (!abutting)
                {
                    if (!insetCapsMoved.Contains(panel)
                        && MoveInsetCapEdge(panel, panels, movedWall, oldPlane, oldFoot, movedSourceFeet, toleranceAngle, toleranceDistance, verticalAngleTolerance, out double inset, out double moved))
                    {
                        insetCapsMoved.Add(panel);
                        dragged++;
                        diagnostics?.Add(SolverStage.Snap, DiagnosticCode.ConsolidatedStack, OcctDiagnosticSeverity.Info,
                            string.Format("Wall-stack consolidation moved an inset cap edge {0:0.###} m with the moved wall (authored inset {1:0.###} m kept for the fill).",
                                moved, inset),
                            face3D: panel.Face3D, toleranceUsed: OPPOSED_PARTITION_MAX_SEPARATION);
                    }

                    continue;
                }

                // The cap touches the old wall plane. Drag its edge onto the new plane by exactly
                // the move distance (the wall already moved this far, and the cap must follow).
                double margin = distance + toleranceDistance;
                if (panel.GrowOutward(margin, toleranceDistance))
                {
                    dragged++;
                    diagnostics?.Add(SolverStage.Snap, DiagnosticCode.ConsolidatedStack, OcctDiagnosticSeverity.Info,
                        string.Format("Wall-stack consolidation dragged a cap edge {0:0.###} m onto the moved plane.",
                            distance),
                        face3D: panel.Face3D, toleranceUsed: distance);
                }
            }

            return dragged;
        }

        /// <summary>
        /// Moves the one edge of <paramref name="cap"/> that the consolidated wall bounded with an authored inset,
        /// by the wall's signed plan displacement, leaving the inset itself to the fill. Every condition must hold,
        /// otherwise nothing moves:
        /// <list type="bullet">
        /// <item>Side: the whole cap lies on the side the wall moved AWAY from (the room the move enlarges), clear
        /// of the old plane.</item>
        /// <item>Edge: the cap's boundary points nearest the old plane (within <see cref="STACK_FOLLOW_END_TOLERANCE"/>)
        /// form one contiguous run of at least two points - one edge facing the wall.</item>
        /// <item>Inset: that edge sits at most <see cref="OPPOSED_PARTITION_MAX_SEPARATION"/> (a wall thickness)
        /// inside the old plane AND inside a source foot of the moved wall (the authored relationship), never as
        /// the only evidence.</item>
        /// <item>Run: the edge lies within the old foot's run and within that source foot's run, each widened by
        /// <see cref="STACK_FOLLOW_END_TOLERANCE"/> - a cap edge longer than the wall is not this wall's.</item>
        /// <item>Authored: no other same-storey vertical wall's SOURCE foot lies along the edge's run between the edge and
        /// the old plane - an edge authored against a wall that an earlier snap moved away is that wall's, not this one's.</item>
        /// <item>Unique: no other same-storey vertical wall crosses the strip from the edge to its new position, so
        /// no wall stands between the edge and the moved wall and the edge never crosses one.</item>
        /// </list>
        /// </summary>
        private static bool MoveInsetCapEdge(
            SnappedPanel cap,
            List<SnappedPanel> panels,
            SnappedPanel movedWall,
            Plane oldPlane,
            Segment3D oldFoot,
            List<Segment3D> movedSourceFeet,
            double toleranceAngle,
            double toleranceDistance,
            double verticalAngleTolerance,
            out double inset,
            out double moved)
        {
            inset = 0;
            moved = 0;
            if (cap?.Face3D == null || oldFoot == null || movedSourceFeet == null || movedSourceFeet.Count == 0)
            {
                return false;
            }

            // The wall's signed plan displacement: old foot midpoint onto the new plane.
            Point3D middle = oldFoot.GetCenter();
            Vector3D newNormal = movedWall.Plane.Normal.Unit;
            Point3D newOrigin = movedWall.Plane.Origin;
            double signed = (newNormal.X * (middle.X - newOrigin.X)) + (newNormal.Y * (middle.Y - newOrigin.Y)) + (newNormal.Z * (middle.Z - newOrigin.Z));
            double moveX = -signed * newNormal.X;
            double moveY = -signed * newNormal.Y;
            moved = System.Math.Sqrt((moveX * moveX) + (moveY * moveY));
            if (moved <= toleranceDistance)
            {
                return false;
            }

            // Plan frame: u along the move, so g = -(p - middle).u is the depth on the room side of the old plane.
            double ux = moveX / moved;
            double uy = moveY / moved;
            if (!FootRun(oldFoot, ux, uy, toleranceAngle, out double runX, out double runY, out double runMin, out double runMax))
            {
                return false;
            }

            List<Point3D> points = SnappedPanel.BoundaryPoints(cap.Face3D);
            if (points == null || points.Count < 3)
            {
                return false;
            }

            int count = points.Count;
            double[] depth = points.Select(p => -(((p.X - middle.X) * ux) + ((p.Y - middle.Y) * uy))).ToArray();
            double nearest = depth.Min();
            if (nearest <= toleranceDistance || nearest > OPPOSED_PARTITION_MAX_SEPARATION)
            {
                return false;
            }

            bool[] onEdge = depth.Select(x => x <= nearest + STACK_FOLLOW_END_TOLERANCE).ToArray();
            int first = Enumerable.Range(0, count).Where(i => onEdge[i] && !onEdge[(i - 1 + count) % count]).DefaultIfEmpty(-1).First();
            int edgeCount = onEdge.Count(x => x);
            if (first < 0 || edgeCount < 2 || edgeCount >= count || Enumerable.Range(0, edgeCount).Any(k => !onEdge[(first + k) % count]))
            {
                return false; // not one contiguous edge facing the wall
            }

            int last = (first + edgeCount - 1) % count;
            List<Point3D> edge = Enumerable.Range(0, edgeCount).Select(k => points[(first + k) % count]).ToList();
            double edgeMin = edge.Min(p => (p.X * runX) + (p.Y * runY));
            double edgeMax = edge.Max(p => (p.X * runX) + (p.Y * runY));
            if (edgeMax - edgeMin <= STACK_FOLLOW_END_TOLERANCE
                || edgeMin < runMin - STACK_FOLLOW_END_TOLERANCE || edgeMax > runMax + STACK_FOLLOW_END_TOLERANCE)
            {
                return false;
            }

            // Source evidence: the same edge is inset from, and within the run of, one of the wall's authored feet.
            bool authored = false;
            foreach (Segment3D sourceFoot in movedSourceFeet)
            {
                if (!FootRun(sourceFoot, ux, uy, toleranceAngle, out double sourceRunX, out double sourceRunY, out double sourceMin, out double sourceMax))
                {
                    continue;
                }

                Point3D sourceMiddle = sourceFoot.GetCenter();
                bool insetFromSource = edge.All(p =>
                {
                    double sourceDepth = -(((p.X - sourceMiddle.X) * ux) + ((p.Y - sourceMiddle.Y) * uy));
                    double along = (p.X * sourceRunX) + (p.Y * sourceRunY);
                    return sourceDepth > toleranceDistance && sourceDepth <= OPPOSED_PARTITION_MAX_SEPARATION
                        && along >= sourceMin - STACK_FOLLOW_END_TOLERANCE && along <= sourceMax + STACK_FOLLOW_END_TOLERANCE;
                });

                if (insetFromSource)
                {
                    authored = true;
                    break;
                }
            }

            if (!authored)
            {
                return false;
            }

            // Authored uniqueness: the edge must not have been authored against another wall. No other same-storey
            // wall's SOURCE foot may lie, along the edge's run, between the edge and the moved wall's old plane - an
            // earlier snap can carry that wall away (the towers South1 roof edge sat on its own north wall, snapped
            // onto the band before this pass), leaving no CURRENT wall for the strip test below to see.
            BoundingBox3D capBox = cap.GetBoundingBox();
            foreach (SnappedPanel other in panels)
            {
                if (ReferenceEquals(other, cap) || ReferenceEquals(other, movedWall) || other?.Face3D == null || !other.IsVertical(verticalAngleTolerance))
                {
                    continue;
                }

                BoundingBox3D otherBox = other.GetBoundingBox();
                if (otherBox == null || otherBox.Min.Z > capBox.Max.Z + toleranceDistance || otherBox.Max.Z < capBox.Min.Z - toleranceDistance)
                {
                    continue;
                }

                foreach (Segment3D otherFoot in SourceFeet(other, toleranceDistance))
                {
                    if (!FootRun(otherFoot, ux, uy, toleranceAngle, out _, out _, out _, out _))
                    {
                        continue;
                    }

                    Point3D otherMiddle = otherFoot.GetCenter();
                    double otherDepth = -(((otherMiddle.X - middle.X) * ux) + ((otherMiddle.Y - middle.Y) * uy));
                    double alongStart = (otherFoot.GetStart().X * runX) + (otherFoot.GetStart().Y * runY);
                    double alongEnd = (otherFoot.GetEnd().X * runX) + (otherFoot.GetEnd().Y * runY);
                    double runOverlap = System.Math.Min(System.Math.Max(alongStart, alongEnd), edgeMax) - System.Math.Max(System.Math.Min(alongStart, alongEnd), edgeMin);
                    if (runOverlap > STACK_FOLLOW_END_TOLERANCE && otherDepth >= -STACK_FOLLOW_END_TOLERANCE && otherDepth <= nearest + STACK_FOLLOW_END_TOLERANCE)
                    {
                        return false;
                    }
                }
            }

            // Unique association: no other same-storey wall crosses the swept strip (edge run x depth from the
            // edge's new position to the edge), shrunk by the tolerance so walls merely touching it do not count.
            double stripMinDepth = nearest - moved + toleranceDistance;
            double stripMaxDepth = nearest + STACK_FOLLOW_END_TOLERANCE - toleranceDistance;
            foreach (SnappedPanel wall in panels)
            {
                if (ReferenceEquals(wall, cap) || ReferenceEquals(wall, movedWall) || wall?.Face3D == null || wall.Plane == null || !wall.IsVertical(verticalAngleTolerance))
                {
                    continue;
                }

                BoundingBox3D wallBox = wall.GetBoundingBox();
                if (wallBox == null || wallBox.Min.Z > capBox.Max.Z + toleranceDistance || wallBox.Max.Z < capBox.Min.Z - toleranceDistance)
                {
                    continue;
                }

                Segment3D foot = wall.GetBaseSegment(toleranceDistance);
                if (foot == null)
                {
                    continue;
                }

                Point3D a = foot.GetStart();
                Point3D b = foot.GetEnd();
                if (SegmentCrossesBox(
                    (a.X * runX) + (a.Y * runY), -(((a.X - middle.X) * ux) + ((a.Y - middle.Y) * uy)),
                    (b.X * runX) + (b.Y * runY), -(((b.X - middle.X) * ux) + ((b.Y - middle.Y) * uy)),
                    edgeMin + toleranceDistance, edgeMax - toleranceDistance, stripMinDepth, stripMaxDepth))
                {
                    return false;
                }
            }

            inset = nearest;
            return cap.MoveBoundaryRun(first, last, moveX, moveY, toleranceAngle, toleranceDistance);
        }

        /// <summary>The plan run direction of <paramref name="foot"/> and its parameter range along it; false when
        /// the foot is degenerate or not parallel (within <paramref name="toleranceAngle"/>) to a wall whose plan
        /// normal is (<paramref name="ux"/>, <paramref name="uy"/>).</summary>
        private static bool FootRun(Segment3D foot, double ux, double uy, double toleranceAngle, out double runX, out double runY, out double runMin, out double runMax)
        {
            runX = foot.GetEnd().X - foot.GetStart().X;
            runY = foot.GetEnd().Y - foot.GetStart().Y;
            runMin = runMax = 0;
            double length = System.Math.Sqrt((runX * runX) + (runY * runY));
            if (length <= Tolerance.Distance)
            {
                return false;
            }

            runX /= length;
            runY /= length;
            if (System.Math.Abs((runX * ux) + (runY * uy)) > System.Math.Sin(toleranceAngle))
            {
                return false;
            }

            double start = (foot.GetStart().X * runX) + (foot.GetStart().Y * runY);
            double end = (foot.GetEnd().X * runX) + (foot.GetEnd().Y * runY);
            runMin = System.Math.Min(start, end);
            runMax = System.Math.Max(start, end);
            return true;
        }

        /// <summary>True when the segment (s1, t1)-(s2, t2) passes through the open box
        /// (<paramref name="sMin"/>, <paramref name="sMax"/>) x (<paramref name="tMin"/>, <paramref name="tMax"/>)
        /// (Liang-Barsky clip); false for an empty box.</summary>
        private static bool SegmentCrossesBox(double s1, double t1, double s2, double t2, double sMin, double sMax, double tMin, double tMax)
        {
            if (sMin >= sMax || tMin >= tMax)
            {
                return false;
            }

            double enter = 0, exit = 1;
            double ds = s2 - s1, dt = t2 - t1;
            double[] p = { -ds, ds, -dt, dt };
            double[] q = { s1 - sMin, sMax - s1, t1 - tMin, tMax - t1 };
            for (int i = 0; i < 4; i++)
            {
                if (p[i] == 0)
                {
                    if (q[i] <= 0)
                    {
                        return false;
                    }

                    continue;
                }

                double r = q[i] / p[i];
                if (p[i] < 0)
                {
                    enter = System.Math.Max(enter, r);
                }
                else
                {
                    exit = System.Math.Min(exit, r);
                }
            }

            return enter < exit;
        }

        /// <summary>
        /// The minimum distance from any vertex of <paramref name="panel"/>'s boundary to
        /// <paramref name="plane"/>, or <see cref="double.MaxValue"/> when the panel has no boundary.
        /// </summary>
        private static double NearestBoundaryDistanceToPlane(SnappedPanel panel, Plane plane, double toleranceDistance)
        {
            Face3D face3D = panel?.Face3D;
            if (face3D == null || plane == null)
            {
                return double.MaxValue;
            }

            double best = double.MaxValue;
            List<Point3D> boundary = SnappedPanel.BoundaryPoints(face3D);
            if (boundary == null)
            {
                return double.MaxValue;
            }

            foreach (Point3D point in boundary)
            {
                double dist = System.Math.Abs(plane.Distance(point));
                if (dist < best)
                {
                    best = dist;
                }
            }

            return best;
        }

        /// <summary>The dragged position for one plan end: when <paramref name="end"/> lies on the moved
        /// wall's OLD foot segment (within <see cref="STACK_FOLLOW_END_TOLERANCE"/>), its projection onto the
        /// NEW plane in plan; null when the end did not belong to the old wall.</summary>
        private static Geometry.Planar.Point2D DraggedEnd(
            Geometry.Planar.Point2D end,
            Geometry.Planar.Point2D oldFootStart,
            Geometry.Planar.Point2D oldFootEnd,
            Plane newPlane,
            double z)
        {
            double toOldFoot = PlanDistancePointToSegment(end.X, end.Y, oldFootStart.X, oldFootStart.Y, oldFootEnd.X, oldFootEnd.Y);
            if (toOldFoot > STACK_FOLLOW_END_TOLERANCE)
            {
                return null;
            }

            return ProjectedEnd(end, newPlane, z);
        }

        /// <summary>The plan position of <paramref name="end"/> slid onto <paramref name="newPlane"/> along its
        /// normal; null when the slide is negligible.</summary>
        private static Geometry.Planar.Point2D ProjectedEnd(Geometry.Planar.Point2D end, Plane newPlane, double z)
        {
            // Slide the end along the NEW plane's normal onto the new plane (in plan - the normal of a
            // vertical wall is horizontal). The signed offset is computed directly (normal dot (end -
            // origin)) - the same convention as SnappedPanel.SignedSeparationTo - so the slide direction
            // does not depend on Plane.Distance's sign convention.
            Vector3D normal = newPlane.Normal.Unit;
            Point3D origin = newPlane.Origin;
            double signedDistance = (normal.X * (end.X - origin.X))
                + (normal.Y * (end.Y - origin.Y))
                + (normal.Z * (z - origin.Z));
            Geometry.Planar.Point2D moved = new Geometry.Planar.Point2D(
                end.X - (normal.X * signedDistance),
                end.Y - (normal.Y * signedDistance));

            // A vertical-wall normal has a negligible Z component, so the plan slide lands the end on the
            // plane; a degenerate (near-horizontal-normal-less) case moves nothing.
            return moved.Distance(end) <= Tolerance.Distance ? null : moved;
        }

        /// <summary>
        /// Normalize a level's caps onto one plane. Groups the (non-vertical) floor/roof panels that are
        /// near-parallel and whose planes sit within <paramref name="normalizeCapOffset"/> perpendicular of
        /// one another, and projects every cap in a group onto the dominant (largest-area) cap's plane - the
        /// level plane. This collapses the small plane differences left when several separately-imported
        /// floor/roof tiles covering one space were merged at slightly different tilts/elevations; the kernel
        /// cannot close a cell whose lid is several barely-offset planes. Unlike <see cref="Snap"/> (which
        /// requires an in-plane overlap so it never drags a separate parallel wall onto its neighbour), this
        /// groups purely by perpendicular nearness, so adjacent edge-touching (non-overlapping) tiles of one
        /// slab are still brought onto a single plane. Floors and roofs separate out automatically: a floor
        /// and the roof above are parallel but far more than the offset apart, so they never merge; two roof
        /// slopes that meet at a ridge are not parallel, so each keeps its own pitch. Restricted to caps so
        /// vertical walls (handled by the bucket snap) are untouched.
        /// </summary>
        public static void NormalizeCaps(List<SnappedPanel> panels, double toleranceAngle, double normalizeCapOffset, double toleranceDistance, double verticalAngleTolerance = 20 * (System.Math.PI / 180))
        {
            if (panels == null || panels.Count < 2 || normalizeCapOffset <= toleranceDistance)
            {
                return;
            }

            // Caps only, largest area first so the dominant slab is the backer each group snaps onto; equal areas are ranked
            // by position relative to the model centroid, not by input order (SAM-BIM/SAM_OCCT#93).
            List<SnappedPanel> caps = TieBreak.ByAreaDescending(
                panels.Where(x => x != null && x.Plane != null && !x.IsVertical(verticalAngleTolerance)),
                TieBreak.ModelCentroid(panels));

            if (caps.Count < 2)
            {
                return;
            }

            bool[] grouped = new bool[caps.Count];
            for (int i = 0; i < caps.Count; i++)
            {
                if (grouped[i])
                {
                    continue;
                }

                SnappedPanel backer = caps[i];
                grouped[i] = true;

                for (int j = i + 1; j < caps.Count; j++)
                {
                    if (grouped[j])
                    {
                        continue;
                    }

                    SnappedPanel candidate = caps[j];
                    if (!backer.IsParallelWith(candidate, toleranceAngle))
                    {
                        continue;
                    }

                    // Perpendicular nearness to the backer level plane (no in-plane overlap required): a
                    // candidate whose centre lies within the offset band of the backer plane is the same level.
                    Point3D centre = TieBreak.Centroid(candidate.Face3D);
                    if (centre == null || System.Math.Abs(backer.Plane.Distance(centre)) > normalizeCapOffset)
                    {
                        continue;
                    }

                    if (candidate.SnapToBacker(backer.Plane))
                    {
                        grouped[j] = true;
                    }
                }
            }
        }

        /// <summary>
        /// Frame-aware cap normalization (Phase 6c): classifies caps by <see cref="LevelFrame"/> rather than the
        /// flat <see cref="NormalizeCapOffset"/> band. In legacy/raw-frame mode each bucket uses its largest cap
        /// as the backer and a one-cap bucket is unchanged. With <paramref name="normalizeToFrameDatum"/> enabled,
        /// every claimed cap (including a one-cap bucket) is projected onto the supplied frame plane exactly;
        /// this is the P2 level-group path, whose synthetic datum must not be replaced by another slab skin.
        /// Cap membership is frame-aware (<see cref="LevelFrame.ClassifyFace"/>), so a wall on a tilted level is
        /// never mistaken for a cap. When <paramref name="frames"/> is null/empty the caller falls back to the
        /// legacy world-frame overload.
        /// </summary>
        public static void NormalizeCaps(
            List<SnappedPanel> panels,
            IReadOnlyList<LevelFrame> frames,
            double toleranceAngle,
            double toleranceDistance,
            double verticalAngleTolerance = 20 * (System.Math.PI / 180),
            SolverDiagnostics diagnostics = null,
            double elevationBand = LevelFrame.DEFAULT_ElevationBand,
            List<CleanRecord> records = null,
            bool normalizeToFrameDatum = false)
        {
            NormalizeCaps(panels, frames, toleranceAngle, toleranceDistance, verticalAngleTolerance, diagnostics, elevationBand, records, normalizeToFrameDatum, null);
        }

        /// <summary>
        /// As the public frame-aware overload, with the frame already decided for the caps in <paramref name="frameOfCap"/>. Only
        /// a cap that is not in it is classified by distance.
        /// </summary>
        internal static void NormalizeCaps(
            List<SnappedPanel> panels,
            IReadOnlyList<LevelFrame> frames,
            double toleranceAngle,
            double toleranceDistance,
            double verticalAngleTolerance,
            SolverDiagnostics diagnostics,
            double elevationBand,
            List<CleanRecord> records,
            bool normalizeToFrameDatum,
            IReadOnlyDictionary<SnappedPanel, int> frameOfCap)
        {
            if (panels == null || panels.Count < 2 || frames == null || frames.Count == 0)
            {
                return;
            }

            // Bucket the cap panels by the level frame they belong to. ClassifyFace is frame-aware, so a wall on a
            // >20°-tilted level classifies as a wall (not a cap) and is skipped - the world-frame ceiling the
            // legacy overload's IsVertical carries. `diagnostics` is threaded through to ClassifyFace so an
            // ambiguous cap-to-frame assignment (AmbiguousLevelFrame) is reported rather than silently resolved;
            // the per-frame grouping summary below (FrameNormalization) is the routine, non-spammy report.
            Dictionary<int, List<SnappedPanel>> capsByFrame = new Dictionary<int, List<SnappedPanel>>();
            // Reference point of the backer tie-break (SAM-BIM/SAM_OCCT#93): the centroid of every panel, not of one bucket.
            Point3D reference = TieBreak.ModelCentroid(panels);
            foreach (SnappedPanel panel in panels)
            {
                if (panel?.Plane == null || panel.Face3D == null || !panel.Face3D.IsValid())
                {
                    continue;
                }

                int frameIndex = -1;
                if (frameOfCap == null || !frameOfCap.TryGetValue(panel, out frameIndex))
                {
                    FaceRole role = LevelFrame.ClassifyFace(panel.Face3D, frames, out frameIndex, verticalAngleTolerance, diagnostics, elevationBand);
                    if (role != FaceRole.Cap || frameIndex < 0)
                    {
                        continue;
                    }
                }

                if (!capsByFrame.TryGetValue(frameIndex, out List<SnappedPanel> bucket))
                {
                    bucket = new List<SnappedPanel>();
                    capsByFrame[frameIndex] = bucket;
                }

                bucket.Add(panel);
            }

            diagnostics?.Add(SolverStage.Snap, DiagnosticCode.FrameNormalization, OcctDiagnosticSeverity.Info,
                string.Format("Frame-aware cap normalization: {0} level frame(s) formed from {1} level frame(s) supplied, {2} cap(s) classified onto a frame.", capsByFrame.Count, frames.Count, capsByFrame.Values.Sum(x => x.Count)));

            // The legacy/raw-frame path snaps every member cap onto the largest-area member's plane. The P2
            // level-GROUP path instead snaps onto the supplied synthetic datum frame exactly. The distinction is
            // intentional: a group datum comes from the dominant raw frame and must remain the canonical target;
            // choosing a largest panel again after grouping can silently select another slab skin. In datum mode a
            // one-cap bucket is still normalized (it may be the 0.196 m skin claimed by a merged group).
            foreach (KeyValuePair<int, List<SnappedPanel>> entry in capsByFrame.OrderBy(x => x.Key))
            {
                List<SnappedPanel> bucket = entry.Value;
                if (!normalizeToFrameDatum && bucket.Count < 2)
                {
                    diagnostics?.Add(SolverStage.Snap, DiagnosticCode.FrameNormalization, OcctDiagnosticSeverity.Info,
                        string.Format("Level frame {0}: 1 cap - nothing to normalize onto.", entry.Key));
                    continue;
                }

                LevelFrame datumFrame = frames[entry.Key];
                SnappedPanel backer = normalizeToFrameDatum
                    ? null // the synthetic group datum has no source panel; do not misreport a slab skin as it
                    : TieBreak.ByAreaDescending(bucket, reference).First();
                Plane targetPlane = normalizeToFrameDatum ? datumFrame.Plane : backer.Plane;
                diagnostics?.Add(SolverStage.Snap, DiagnosticCode.FrameNormalization, OcctDiagnosticSeverity.Info,
                    normalizeToFrameDatum
                        ? string.Format("Level group {0}: {1} cap(s) normalized onto the supplied group datum plane.", entry.Key, bucket.Count)
                        : string.Format("Level frame {0}: {1} cap(s) normalized onto the largest-area cap's datum plane.", entry.Key, bucket.Count));

                foreach (SnappedPanel candidate in bucket)
                {
                    if (!normalizeToFrameDatum && ReferenceEquals(candidate, backer))
                    {
                        continue;
                    }

                    if (normalizeToFrameDatum || backer.IsParallelWith(candidate, toleranceAngle))
                    {
                        Point3D candidateCentre = TieBreak.Centroid(candidate.Face3D);
                        double capDistance = candidateCentre == null ? 0.0 : System.Math.Abs(targetPlane.Distance(candidateCentre)); // before the move
                        if (candidate.SnapToBacker(targetPlane))
                        {
                            RecordClean(records, candidate, backer, CleanRecordKind.CapNormalized, capDistance, entry.Key);
                        }
                    }
                }
            }
        }

        // Raw-first attempt: build cells straight from the input faces (no managed clean/extend) and keep the
        // result only when the kernel returns a watertight envelope (zero naked edges). A well-modelled export
        // resolves this way directly; a gappy one leaves naked edges and we fall back to the managed pipeline.
        // Returns true (and populates ResolvedFace3Ds / NativeResolved / ResolvedCellCount) when adopted.
        private bool TryRawResolve(OcctBuildOptions options)
        {
            List<Face3D> rawFace3Ds = face3Ds.Where(x => x != null && x.IsValid()).ToList();
            if (rawFace3Ds.Count == 0)
            {
                return false;
            }

            OcctBuildOptions rawOptions = RawOptions(options);
            List<Shell> shells = GeometryCreate.Shells(rawFace3Ds, out OcctCellComplexResult result, rawOptions);
            if (result == null || !result.NativeAvailable)
            {
                // Native kernel unavailable (e.g. non-Windows agent): let the managed pipeline run.
                result?.Dispose();
                return false;
            }

            bool facePreservingSew = int.TryParse(result.NativeVersion, out int nativeAbi) && nativeAbi >= 5;
            int cells = result.Cells?.Count ?? 0;
            // Captured before Dispose() (which only tears down a retained native topology handle, never used
            // here): Cells itself is plain managed data, but reading it after Dispose() would be fragile.
            List<double> cellVolumes = result.Cells == null ? new List<double>() : result.Cells.Select(x => x.Volume).ToList();
            // Phase 7a: the same per-cell snapshot (index/volume/centre/shell), captured alongside cellVolumes
            // so it reflects exactly the cells the adoption gate below measures.
            List<SolverCell> solverCells = SolverCells(result);
            drawnCells = solverCells; // the input as drawn, kept to compare with a managed result (GetDrawnCells)
            List<Face3D> resolved = shells == null
                ? new List<Face3D>()
                : shells.Where(x => x != null).SelectMany(x => x.Face3Ds ?? new List<Face3D>()).Where(x => x != null && x.IsValid()).ToList();
            // P2: project the adopted complex from THIS decode before Dispose (raw is adopted only when
            // watertight, so no naked wires). Only published as ResolvedCellComplex if the gate below adopts.
            ResolvedCellComplex rawComplex = ResolvedCellComplex.Project(result, null, SolveId);
            result.Dispose();

            if (cells < 1 || resolved.Count == 0)
            {
                return false;
            }

            // Adopt the raw solve only when it is watertight; a gappy one leaves naked edges and the managed
            // clean+extend (gap repair) earns its keep. Short-circuit here (skip the merge/sliver/dropped work
            // below) exactly as before - EvaluateRawAdoption still sees the real naked-edge count and checks it
            // first, so passing placeholder zeros for the not-yet-computed sliver/dropped inputs is safe: the
            // rule never reaches them while naked edges are present.
            int nakedEdgeCount = ResolveStage.NakedEdgeCount(resolved, rawOptions);
            int sliverCellCount = 0;
            List<Face3D> droppedFace3Ds = new List<Face3D>();
            List<int> droppedSourceIndices = new List<int>();
            double droppedRatio = 0;
            int underSplitCellCount = 0;
            List<string> underSplitDetails = new List<string>();

            if (nakedEdgeCount == 0)
            {
                // A watertight envelope that resolves into a cell smaller than MinCellVolume is an artifact (a
                // hair's-width void), not evidence the raw solve got the room layout right.
                sliverCellCount = cellVolumes.Count(x => x < MinCellVolume);

                // Input faces the volume build did not use as a cell boundary (a partial/internal panel, or a
                // face that bounds no closed cell) - e.g. a partition that stops short of the ceiling and so
                // cannot split the room it was meant to divide. MakerVolume returns only cell-bounding faces,
                // and the watertight check above only validates those, so an unrepresented input panel would
                // otherwise be silently dropped, and the rooms it should have separated silently merge into one
                // cell even though the outer envelope stays watertight - the "watertight-but-wrong" gap a
                // naked-edge check alone cannot see.
                for (int idx = 0; idx < rawFace3Ds.Count; idx++)
                {
                    Face3D rawFace3D = rawFace3Ds[idx];
                    if (rawFace3D != null && rawFace3D.IsValid() && !IsRepresented(rawFace3D, resolved))
                    {
                        droppedFace3Ds.Add(rawFace3D);
                        droppedSourceIndices.Add(idx); // the exact input source this dropped face is (Phase 5c provenance)
                    }
                }

                droppedRatio = rawFace3Ds.Count == 0 ? 0 : (double)droppedFace3Ds.Count / rawFace3Ds.Count;

                // The finer "watertight-but-wrong" net the dropped-RATIO check misses - a dropped
                // wall-like face sitting strictly inside an adopted cell is a partition that failed to split its
                // room, so two rooms merged into one cell (droppedRatio stays low because only one face dropped).
                underSplitCellCount = CountUnderSplitCells(droppedFace3Ds, solverCells, Up, VerticalAngleTolerance, rawOptions.FuzzyTolerance, rawOptions.Tolerance, out underSplitDetails);
            }

            RawAdoptionOutcome outcome = EvaluateRawAdoption(cells, resolved.Count, nakedEdgeCount, sliverCellCount, droppedRatio, MaxDroppedRatio, underSplitCellCount);
            switch (outcome)
            {
                case RawAdoptionOutcome.RejectedNakedEdges:
                    Diagnostics.Add(SolverStage.Resolve, DiagnosticCode.NakedEdge, OcctDiagnosticSeverity.Info,
                        string.Format("Raw (L0) resolve left {0} naked edge(s); falling through to the managed pipeline.", nakedEdgeCount),
                        toleranceUsed: rawOptions.EffectiveSewingTolerance);
                    return false;

                case RawAdoptionOutcome.RejectedSliverCell:
                    Diagnostics.Add(SolverStage.Resolve, DiagnosticCode.SliverCell, OcctDiagnosticSeverity.Warning,
                        string.Format("Raw (L0) resolve produced {0} sliver cell(s) (< {1} m3); not adopted.", sliverCellCount, MinCellVolume),
                        toleranceUsed: MinCellVolume);
                    return false;

                case RawAdoptionOutcome.RejectedDroppedRatio:
                    Diagnostics.Add(SolverStage.Resolve, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Warning,
                        string.Format("Raw (L0) resolve dropped {0} of {1} input face(s) ({2:P0} > {3:P0} max); not adopted.",
                            droppedFace3Ds.Count, rawFace3Ds.Count, droppedRatio, MaxDroppedRatio));
                    return false;

                case RawAdoptionOutcome.RejectedUnderSplit:
                    Diagnostics.Add(SolverStage.Resolve, DiagnosticCode.UnderSplit, OcctDiagnosticSeverity.Warning,
                        string.Format("Raw (L0) resolve under-split: {0} adopted cell(s) harbour a dropped room-dividing partition (a watertight-but-wrong merge the {1:P0}-max dropped-ratio check did not catch at {2:P0}); not adopted. {3}",
                            underSplitCellCount, MaxDroppedRatio, droppedRatio, string.Join("; ", underSplitDetails)));
                    return false;

                case RawAdoptionOutcome.RejectedNoCells:
                    return false; // unreachable here (already returned above); kept for switch exhaustiveness
            }

            // Geometric representation by a resolved face does not prove that the input face
            // still divides rooms. Before adopting the face-preserving raw route, check input
            // dividers that may have been counted as represented as well as dropped faces.
            if (facePreservingSew)
            {
                int dividedCellCount = CountUnderSplitCells(rawFace3Ds, solverCells, Up, VerticalAngleTolerance,
                    rawOptions.FuzzyTolerance, rawOptions.Tolerance, out _);
                if (dividedCellCount > 0)
                {
                    Diagnostics.Add(SolverStage.Resolve, DiagnosticCode.UnderSplit, OcctDiagnosticSeverity.Warning,
                        string.Format("Raw (L0) resolve found input partitions inside {0} raw cell(s); falling through to the managed pipeline.",
                            dividedCellCount));
                    return false;
                }
            }

            // Re-add the dropped faces (RetainDropped contract) - same faces the gate above already measured,
            // so this does not re-run IsRepresented. On the raw path the candidates ARE the clean raw input
            // faces, so this is filter-only (docs/P5_DIAGNOSIS_DRIVEN_CLOSURE_DESIGN_REVIEW.md §H): the face
            // SET is unchanged from before Phase 5c, keeping the raw closure signature byte-identical.
            int retainedStart = resolved.Count; // the index the first re-added face lands at (0 retained => no-op below)
            if (RetainDropped && droppedFace3Ds.Count != 0)
            {
                resolved = resolved.Concat(droppedFace3Ds).ToList();
            }

            ResolvedFace3Ds = resolved;
            NativeResolved = true;
            ResolvedCellCount = cells;
            Cells = solverCells;
            NakedEdgePoint3Ds = new List<Point3D>();

            // The raw output keeps the decode's flat ordinals. Keep coincident copies distinct
            // so reconstruction sees the sources and aperture candidates for the owning side.
            var rawPartitions = ResolveStage.PartitionOwners(rawComplex, solverCells.Select(cell => cell.Shell).ToList(), retainedStart);
            SourceMap = BuildResolvedSourceMap(resolved, rawFace3Ds, rawPartitions, retainedStart, rawOptions.Tolerance);

            // Phase 5c: mark each re-added face DroppedRetained against its EXACT input source and emit a
            // DroppedFace Info diagnostic, so a retained face is identifiable downstream (and keeps its source
            // Guid through reconstruction, P4). Provenance/diagnostics only - the face set, geometry, cell and
            // naked counts are untouched, so the raw golden-master signature stays byte-identical.
            if (RetainDropped && droppedFace3Ds.Count != 0)
            {
                for (int i = 0; i < droppedFace3Ds.Count; i++)
                {
                    SourceMap.Record(droppedSourceIndices[i], new FaceKey(retainedStart + i), Provenance.DroppedRetained);
                    Diagnostics.Add(SolverStage.Heal, DiagnosticCode.DroppedFace, OcctDiagnosticSeverity.Info,
                        string.Format("RetainDropped (raw): re-added clean input geometry for dropped source {0}.", droppedSourceIndices[i]));
                }
            }

            RawAttemptSignature = new ClosureSignature3D(cells, cellVolumes, 0, resolved.Count, droppedFace3Ds.Count, 0, ConformingFreeEdgeCount(resolved, rawOptions));
            Signature = RawAttemptSignature;
            ResolvedCellComplex = rawComplex; // adopted: publish the complex captured from this decode
            Diagnostics.Add(SolverStage.Resolve, DiagnosticCode.AdoptedLevel, OcctDiagnosticSeverity.Info,
                string.Format("Adopted raw (L0): {0}", Signature));

            return true;
        }

        /// <summary>
        /// The pre-P4 six-argument gate signature, preserved for binary compatibility: a downstream binary
        /// compiled against it keeps resolving this exact overload (no <see cref="System.MissingMethodException"/>
        /// after a DLL swap). Delegates with no under-split cells - i.e. the pre-P4 behaviour exactly.
        /// </summary>
        public static RawAdoptionOutcome EvaluateRawAdoption(int cellCount, int resolvedFaceCount, int nakedEdgeCount, int sliverCellCount, double droppedRatio, double maxDroppedRatio)
        {
            return EvaluateRawAdoption(cellCount, resolvedFaceCount, nakedEdgeCount, sliverCellCount, droppedRatio, maxDroppedRatio, 0);
        }

        /// <summary>
        /// The raw-first (L0) adoption gate's decision rule, pure and native-free so it is unit-testable
        /// without a kernel: given what a raw resolve measured, decides whether it is trusted as-is or the
        /// managed pipeline should run instead. Checked in this order - no cells formed, a gappy envelope
        /// (naked edges), then the two "watertight-but-wrong" cases a naked-edge check alone cannot see (a
        /// sliver artifact cell, or too many input faces silently dropped because they bound no closed cell) -
        /// each closes a distinct failure mode found on real fixtures
        /// (docs/TRUE_3D_PANEL_SOLVER_IMPLEMENTATION_PLAN.md §C, Phase 1). <paramref name="underSplitCellCount"/>
        /// is the count of adopted cells found to harbour a dropped room-dividing partition -
        /// the caller computes it geometrically (<see cref="CountUnderSplitCells"/>) and passes it here so this
        /// rule stays pure and unit-testable across every branch.
        /// </summary>
        public static RawAdoptionOutcome EvaluateRawAdoption(int cellCount, int resolvedFaceCount, int nakedEdgeCount, int sliverCellCount, double droppedRatio, double maxDroppedRatio, int underSplitCellCount)
        {
            if (cellCount < 1 || resolvedFaceCount == 0)
            {
                return RawAdoptionOutcome.RejectedNoCells;
            }

            if (nakedEdgeCount > 0)
            {
                return RawAdoptionOutcome.RejectedNakedEdges;
            }

            if (sliverCellCount > 0)
            {
                return RawAdoptionOutcome.RejectedSliverCell;
            }

            if (droppedRatio > maxDroppedRatio)
            {
                return RawAdoptionOutcome.RejectedDroppedRatio;
            }

            // The finer net after the coarse dropped-RATIO check: even when only a few faces are dropped (ratio
            // under the max), a single dropped partition sitting strictly inside a cell means rooms merged.
            if (underSplitCellCount > 0)
            {
                return RawAdoptionOutcome.RejectedUnderSplit;
            }

            return RawAdoptionOutcome.Adopted;
        }

        /// <summary>
        /// The consolidation-rebuild acceptance rule (P4), pure and native-free so it is unit-testable:
        /// the direct (history-capturing) rebuild of the appended set is adopted only when it does NOT regress
        /// versus the appended-unimprinted fallback it would replace - it produced faces, kept AT LEAST as many
        /// cells (a rebuild that DISSOLVED a room-dividing separator would form fewer, silently merging rooms),
        /// and did not open new naked edges. The baseline is the appended set's OWN decoded cell count
        /// (<paramref name="appendedCellCount"/>), never the pre-append resolve count - which, being measured
        /// before patches/retained were added, was typically lower and let a separator-dissolving rebuild through.
        /// </summary>
        public static bool AcceptConsolidationRebuild(int rebuiltFaceCount, int rebuiltCellCount, int rebuiltNakedEdgeCount, int appendedCellCount, int appendedNakedEdgeCount)
        {
            return rebuiltFaceCount != 0 && rebuiltCellCount >= appendedCellCount && rebuiltNakedEdgeCount <= appendedNakedEdgeCount;
        }

        /// <summary>
        /// The consolidation-rebuild acceptance rule when the appended-unimprinted set decodes to fewer cells than were resolved
        /// (SAM-BIM/SAM_OCCT#93), pure and native-free. Publishing that set would publish faces that no build can turn back
        /// into the rooms, so its free-edge count is not a baseline. The rebuild is adopted when it is a successful build in
        /// which every cell is closed (<paramref name="rebuiltCellsClosed"/>) and it kept at least the
        /// <paramref name="resolvedCellCount"/> cells resolved before the append.
        /// </summary>
        internal static bool AcceptRebuildOfLossySet(int rebuiltFaceCount, int rebuiltCellCount, bool rebuiltCellsClosed, int appendedCellCount, int resolvedCellCount)
        {
            return (appendedCellCount == 0 || appendedCellCount < resolvedCellCount) && rebuiltFaceCount != 0 && rebuiltCellCount != 0 && rebuiltCellsClosed && rebuiltCellCount >= resolvedCellCount;
        }

        /// <summary>True when a decode with loose faces added is not the closed rooms any more: it has fewer, or as many but with other
        /// volumes (one room lost and the envelope of several counted as another). More cells than rooms is a room that a retained face
        /// divides, and is kept.</summary>
        internal static bool LosesClosedRooms(List<double> closedVolumes, List<double> appendedVolumes)
        {
            if (appendedVolumes.Count != closedVolumes.Count)
            {
                return appendedVolumes.Count < closedVolumes.Count;
            }

            return closedVolumes.OrderBy(x => x).Zip(appendedVolumes.OrderBy(x => x), (x, y) => System.Math.Abs(x - y) > 0.01 * System.Math.Max(x, y)).Any(x => x);
        }

        /// <summary>True when one of <paramref name="face3Ds"/> stands loose in or beside the rooms <paramref name="cells"/>, wholly
        /// or in part, so that its free edges are published with it. A part that runs on outside the room it bounds does not count.</summary>
        internal static bool AnyLoose(List<Face3D> face3Ds, List<SolverCell> cells, OcctBuildOptions options)
        {
            return face3Ds.Count != 0 && !Coverage(face3Ds, cells, options).IsClean;
        }

        private static List<SnappedPanel> Register(List<Face3D> face3Ds, List<double> bucketSizes, List<double> weights, List<double> maxExtensions, List<double> consolidationRanges, List<ContactEvidence> contactEvidences = null)
        {
            List<SnappedPanel> panels = new List<SnappedPanel>();
            for (int i = 0; i < face3Ds.Count; i++)
            {
                Face3D face3D = face3Ds[i];
                if (face3D == null || !face3D.IsValid() || face3D.GetPlane() == null)
                {
                    continue;
                }

                double range = consolidationRanges != null && i < consolidationRanges.Count ? consolidationRanges[i] : 0.0;
                ContactEvidence contactEvidence = contactEvidences != null && i < contactEvidences.Count ? contactEvidences[i] : null;
                panels.Add(contactEvidence == null
                    ? new SnappedPanel(i, face3D, weights[i], bucketSizes[i], maxExtensions[i], range)
                    : new SnappedPanel(i, face3D, weights[i], bucketSizes[i], maxExtensions[i], range, contactEvidence));
            }

            return panels;
        }

        /// <summary>
        /// Pads or trims <paramref name="values"/> to <paramref name="targetCount"/>, filling the
        /// shortfall with <paramref name="defaultValue"/>. Same pad pattern as the 2D <c>SnapSolver</c>.
        /// </summary>
        public static List<double> AdjustListLength(List<double> values, int targetCount, double defaultValue)
        {
            List<double> adjusted = new List<double>(targetCount);
            int existing = values?.Count ?? 0;
            for (int i = 0; i < targetCount; i++)
            {
                adjusted.Add(i < existing ? values[i] : defaultValue);
            }

            return adjusted;
        }
    }
}
