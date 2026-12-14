# Clean3D presentation independence (SAM_OCCT #93)

PR record for [SAM_OCCT #93](https://github.com/SAM-BIM/SAM_OCCT/issues/93). Branch
`claude/fix-93-clean3d-order-independence-d0cda8` into `sow/2026-Q4`. The base is Q4 `1952f59` (the #103 closeout,
after merge `abb7864f`). SAM, SAM_Solver, SAM_Deploy, the native bridge and its ABI are not changed.

## Status

Draft, partial fix. The tested content SHA is `a814dc3e6c37766d5146cc40cbcca8c10aa7f093`.

This PR ships one change that alters no golden: the cap overlap gates are now rotation-invariant.

The main finding is that the tie-break fix the issue asks for cannot be made without changing goldens. Several pinned
in-place results depend on last-bit area noise, so every presentation-independent ranking that was tried changes them
(see Cause). Owner decisions OD-1 to OD-4 below are needed before that part can go further. The full variant is kept,
unmerged, on branch `claude/93-tiebreak-variant-evidence` (`6b25069`).

## Cause

Stage A (`Panel3DSnapSolver`, `SnapStage`) makes greedy, list-ordered choices ranked by floating-point keys:

| Site | Ranking | What changes with presentation |
| --- | --- | --- |
| Opposed collapse (`SnapOpposedPartitions`) | area descending, stable | Congruent skins tie, so noise or list order picks which plane survives. |
| Snap order (`OrderForSnap`) | weight, bucket, area | Noise in a length-derived weight (for example 0.41091251102447**09** against **12** after a translation) reorders the backers. |
| Wall-stack dominant, cap backer (`ConsolidateWallStacks`, `NormalizeCaps`) | largest area, first wins | Ties are decided by list order. |
| Level-frame seeds (`LevelFrame.Cluster`, `GroupFrames`) | area, then elevation | The same as above. |
| Coplanar union (`SnapStage`) | the SAM `Union` seeds on the first face | Input order. |
| Cap overlap gates (`SnappedPanel.OverlapsInPlane`, `InPlaneOverlapRatio*`) | bounds on the plane's world-derived axes | A turn about Z changes the bounding boxes. **Fixed here.** |

**Key measurement.** The tie tolerance was tightened until it absorbed only last-bit noise: area ties at 1e-13
relative. This is the ranking used by the evidence branch with the switches set to
`srcidx,oppmid,gap,union,snaporder`. On the 55 targeted golden and acceptance tests it still fails 8 more than the base:

- whole-level-flat volume, −91 m³;
- two-level-tilted north and south rooms;
- nine-space capture at 0.55 and 0.65;
- North0 follow (two cases).

At a tolerance of exactly 0 (the base behaviour) those 8 pass. The in-place goldens therefore pin outcomes that floating-point
noise decides: the same models lose those rooms in the base under a translation or a permutation. A deterministic rule
cannot keep them all unless it is a new geometric survivor rule that happens to match each of them (see OD-2).

## Change

`SnappedPanel.InPlaneBounds` is a new private method; `OverlapsInPlane`, `InPlaneOverlapRatio` and
`InPlaneOverlapRatioVsSmaller` now call it.

- A cap is a panel whose normal is more than 20 degrees from horizontal, matching the solver's default vertical-angle
  tolerance. Its footprint is read in a frame along this panel's own longest external edge (`LongestEdgeAxis`; edges
  within 1e-6 m of the longest count as equal, and the first along the loop wins). Both faces of a comparison use that frame.
- Walls keep `FootprintBounds`, whose axes already turn with the wall.
- For a cap whose edges run along world X and Y, the bounds are unchanged (up to swapping the two axes).
- No public signature, tolerance, parameter name or golden changes.

## Tests

- Unit `InPlaneCapFrameTests` (9 cases):
  - two caps turned by 0, 1, 17, 45, 90 and 180 degrees give the same overlap ratios (6/12 and 6/10);
  - caps 0.5 m apart in plan never overlap at 0 or 45 degrees;
  - a wall pair keeps its footprint ratio of 0.96.

  The turned-cap theory fails at 1, 17 and 45 degrees without the fix (evidence branch, switch `capframe` off: 3 of 5 cases fail).
- Integration `Clean3DCapFrameIntegrationTests.Clean3D_TowersTurnedAboutZ_KeepsEveryCleanPanel(45)` (managed, needs no
  native kernel): whole-level-towers turned by 45 degrees keeps as many clean panels as in place (160). Before the fix it
  kept 158.

## Validation at `a814dc3`

Local Release run on 14 December 2026, source HEAD `a814dc3` (clean). Machine-local results are in
`.work-occt-93-20261214/results-a814dc3`. Bridges (SHA-256 prefix):

- exact (PR #99): `c993df64769c2125…`;
- rebuilt (independent Q4 build): `70a1759bd7724834…`.

The comparison base is #103's tested content `a4c415e` (`.work-occt-102-20261214/results-a4c415e`), compared test by test:
outcome and message.

| Suite | `a814dc3` | `a4c415e` | Difference |
| --- | --- | --- | --- |
| Unit | 1,537/1,537 | 1,528/1,528 | +9 new `InPlaneCapFrameTests`, all pass |
| Grasshopper | 43/43 | 43/43 | none |
| Focused, exact bridge | 254 pass, 8 fail of 262 | 254/8 of 262 | none (same identities and messages) |
| Focused, rebuilt bridge | 254 pass, 8 fail of 262 | 254/8 of 262 | none |
| Full native, 5 shards, rebuilt | 551 pass, 20 fail, 2 skip of 573 | 550/20/2 of 572 | +1 new `Clean3DCapFrameIntegrationTests` (passes); every other outcome and message identical |

So the #94, #100, #101 and #103 guarantees hold unchanged, because the pinned tests that carry them have the same outcomes
and messages:

- Face3D-home as stored: 20 rooms, 160 non-Air faces, 0 native free edges;
- the sewn recoveries;
- Face3D-home with 20 closed rooms in every presentation;
- Revit-home-panels workflow A: 7 rooms, 158.222 m³.

The 20 failures and 2 skips are the pre-existing set of the Q4 baseline. The `compare.ps1` comparison against the saved Q4 baseline
and the review's `c13c55e` run gives the same counts as #103's record, plus the one new test.

Runtime: the full shards took 7.5 min of wall clock against 6.8 min for `a4c415e`. This run had the unit, Grasshopper and both
focused suites running at the same time, so the two wall-clock times are not directly comparable. Hosted CI runs only the
managed tests (#92).

## Clean3D invariance (machine-local harness)

These are `cleaninv` runs: Clean3D faces after the inverse motion, compared with Clean3D in place, as the two-way
vertex Hausdorff over all clean faces. The base is all switches off; the second column is the cap frame only.

| Fixture, motion | Base: clean panels, largest deviation | This PR: clean panels, largest deviation |
| --- | --- | --- |
| whole-level-towers, R45 | 158/160, 8.509 m | **160/160, 1.999 m** |
| whole-level-towers, R1 / R17 / R90 / T | 160, 3.47 m; 159, 3.54 m; 159, 0.14 m; 159, 0.12 m | unchanged |
| two-level-tilted, T / R1 | 191/186, 11.16 m | unchanged |
| whole-level-tilted, R1 / R45 | 106/106, 0.08 m | unchanged |
| Face3D-home, R1 / R17 | 40/39, 3.0 m; 41/39, 2.16 m | unchanged |

Clean3D runtime is unchanged within noise (towers in place 330 ms against 336 ms).

## What the evidence branch shows

Branch `claude/93-tiebreak-variant-evidence` (`6b25069`) holds the complete variant, with `DEBUG-93` switches. Set
`SAMOCCT93_OFF` to a comma list of sites: `opporder`, `oppmid`, `snaporder`, `guard`, `dominant`, `lf`, `gap`, `union`,
`capframe`, `pos`, `srcidx`. `SAMOCCT93_ATOL` and `SAMOCCT93_RTOL` set the tie tolerances; `SAMOCCT93_SLAB` takes
`upper`, `lower` or `mid`. The variant has:

- tolerance-banded ranking, with ties broken by distance from the area-weighted model centroid, then plane offset, then
  source index;
- congruent opposed skins collapsing onto their midplane;
- `CloseCapGapsAtWalls`, a new Info diagnostic `CapGapClosed` (a partition standing in a plan gap between two
  same-level caps pulls both facing cap edges onto its plane);
- canonical coplanar-union order;
- level-frame seed order;
- the weight-tie guard in `Snap`;
- the cap frame.

Nine-space matrix: 3 captures by 22 presentations (translations, Z turns, the XZ mirror, permutations):

| Variant | In place | Z motions, mirror, permutations | Targeted 55 tests (base fails 3) |
| --- | --- | --- | --- |
| Base | 9/9 | 9 rooms under motion, but volumes vary up to 8.6 m³; permutations lose 2 or 3 rooms | 3 |
| Full variant (v4) | 9/9 | **9/9 in all 63 rows, max dV 0.009 m³** | 42 more, including real room losses |
| Without positional keys, midplane, gap, union, snap order (`np-B`) | 9/9 | translations invariant (≤0.009 m³); Z turns up to 3.3 m³; permutations lose rooms | 15 |
| `np-B` at tolerance 1e-13 | 9/9 | (not run) | 11 |
| Cap frame only (this PR) | 9/9 | as base | 3 |

The v4 full native run: 514 pass, 56 fail, 2 skip, against base 550/20/2.

- All six `AcceptanceChain_RigidMotion_SameSpatialResultAfterInverseMotion` cases, which fail in the base, pass.
- 42 others newly fail:
  - goldens: tilted-two-spaces 2 → 1 cell, whole-level-flat −91 m³, whole-level-tilted 22 → 19;
  - two-level-tilted rooms;
  - Face3D-home native naked count 0 → 16 (conforming 0);
  - towers diagnostics;
  - parity tests.

Single-site bisection of the 55 targeted tests (only that site on; base 3 failures):

| Site | Failures |
| --- | --- |
| `opporder` | 37 |
| `oppmid` | 41 |
| `snaporder` | 21 |
| `gap` | 12 |
| `union` | 12 |
| `dominant` | 7 |
| `lf` | 5 |
| `guard` | 3 |
| `capframe` | 3 |

The weight guard is a no-op with the base's exact sort.

## Owner decisions

- **OD-1. Accept the partial scope.** Merge the cap-frame fix alone, with #93 left open for the ranking work.
- **OD-2. Survivor rule for congruent opposed skins.** The choices are:
  - the midplane (as on the evidence branch: presentation-free, but it moves both rooms by half the gap and changes goldens);
  - a new geometric rule, for example keep the skin of the smaller adjacent room, which needs room evidence Stage A does not have;
  - the current noise-decided choice.

  This one site decides most of the outcomes (bisection 37 and 41).
- **OD-3. Re-pin noise-dependent goldens.** If a deterministic ranking is accepted, these in-place results change at any
  tolerance: whole-level-flat (−91 m³), two-level-tilted north and south rooms, nine-space capture 0.55 and 0.65,
  North0 follow, and Face3D-home native naked 0 (conforming stays 0). Under the noise-decided choice the same models
  already lose these results after a translation or permutation in the base.
- **OD-4. Cap-gap closure.** `CloseCapGapsAtWalls` (evidence branch) restores nine-space in place to 9/9 under the full
  ranking. It is a new Stage A move and overlaps the Extend3D cover. Decide whether it belongs in Stage A.

## Reproduce

The harness is machine-local in `C:\Users\michal\Documents\GitHub\SAM-BIM\.work-occt-93-20261214`; it was copied from the #102
harness and is not committed. It needs:

- the independent review's saved SAM and SAM_Solver builds and the offline feed;
- the two ABI 5 bridges.

| Script | What it does |
| --- | --- |
| `build.ps1 -Suites <Unit\|Integration\|Grasshopper>` | Builds one suite per call. |
| `stage.ps1` | Stages a suite with a bridge. |
| `runfull.ps1 -Tag <sha>` | Full validation run. |
| `compare.ps1 -Tag <sha>` | Compares the run's identities with the baselines. |
| `cleaninv.sh <tag> <fixture> <specs>` | Clean3D invariance. |
| `matrix.sh <runtime> <label> <captures> <specs>` | Nine-space matrix (GeoDiag). |
| `bisect.ps1 -Off <sites> -Label <label>` | Targeted 55 tests, run on the evidence-branch build. |

## Remaining limits

These follow-ups are outside this PR:

- **Rotation about a non-vertical axis.** RX5 (5 degrees) gives 0 cells in the base and in every variant.
- **Revit-home-panels.** Its Clean3D output is invariant, yet the solve gives 7 or 6 rooms by order and 21 at R45 and R17.
  The variation is downstream of Stage A.
- **Face3D-home with seed s1.** It gives 18 rooms in both the base and the variants.
- **towers.** R1 and R17 Clean3D deviations remain (3.5 m); these are coplanar-merge role differences.
- **Other sites** need audit: `BuildConditionOnlyResult` index use, `BuildPanels` SourceMap, `NearestCoveringCap`.

## Next step

The owner decides OD-1 to OD-4.

- With OD-1 only: review and merge this PR (after its final checks).
- With OD-2/OD-3: continue on a new branch from the evidence branch:
  - remove the `DEBUG-93` switches;
  - implement the chosen survivor rule;
  - re-pin the listed goldens with before/after evidence.

Suggested setup: Claude Opus, high effort, a new session in Build mode, because the evidence branch and this record hold
the context.
