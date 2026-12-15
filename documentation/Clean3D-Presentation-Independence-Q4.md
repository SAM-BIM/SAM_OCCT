# Clean3D presentation independence (SAM_OCCT #93)

PR record for [SAM_OCCT #93](https://github.com/SAM-BIM/SAM_OCCT/issues/93). Branch
`claude/fix-93-clean3d-order-independence-d0cda8` into `sow/2026-Q4`. The base is Q4 `1952f59` (the #103 closeout,
after merge `abb7864f`). SAM, SAM_Solver, SAM_Deploy, the native bridge and its ABI are not changed.

## Status

**Merged as #104 (`00d30635`).** OD-2, OD-3 and OD-5 were accepted and OD-4 deferred on 15 December 2026; the ranking,
midplane and exact-overlap work continues in
[Clean3D-Ranking-Midplane-Exact-Q4.md](Clean3D-Ranking-Midplane-Exact-Q4.md), which records the decisions verbatim. The
text below is the #104 record as merged.

This is a draft for the owner's review; #93 stays open. The tested content SHA is
`8fe42110e598688c63cc7acaf87d31c99ded6e65`. Earlier tested content is superseded:

- `a814dc3`: the first independent probe reproduced two regressions in its cap frame, which `5d0d0dd` fixed;
- `5d0d0dd`: the second independent review reproduced two more presentation dependences, which `352bc41` fixes (see
  Independent probes);
- `352bc41`: the third independent review (accept with conditions, findings F1 to F4) found a list-order dependence for
  pairs either side of the 20-degree wall/cap test (F3) and a quadratic cost (F2), both fixed at `8fe4211`; F1 is accepted
  as a recorded limit and F4 is corrected in this record (see Independent review of `352bc41`).

**OD-1 is accepted (owner, 14 December 2026).** #104 is limited to cap overlap, and #93 stays open for the ranking
work. **F1 is accepted as a recorded limit, and OD-5 is opened (owner, 15 December 2026).** OD-2 to OD-5 stay open.

This PR ships one change that alters no golden: the cap overlap gates are independent of presentation.

The main finding is that the tie-break fix the issue asks for cannot be made without changing goldens. Several pinned
in-place results depend on last-bit area noise, so every presentation-independent ranking that was tried changes them
(see Cause). The full variant is kept, unmerged, on branch `claude/93-tiebreak-variant-evidence` (`6b25069`).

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

## Independent probes

**First probe (fixed at `5d0d0dd`).** `SAM-BIM/.work-occt-93-20261214/independent-cap-review/Program.cs` (machine-local)
builds horizontal triangles (x, y), (x + 6, y), (x + 3, y + 6): two equally long, nonparallel sides of 6.708 m and a 6 m
base. At `a814dc3` the frame was taken along the first longest edge in the loop, so the result depended on the start
vertex:

| Pair offset | `a814dc3`, by loop start of the first cap | `5d0d0dd` and `352bc41`, every start, both orders |
| --- | --- | --- |
| (1.4, 2.8) m | ratio 38.4 % or 53.3 %, across the 50 % co-parallel snap gate | overlap, ratio 38.4 % (vs smaller 38.4 %) |
| (6.2, 2.0) m, disjoint footprints | an overlap was reported along a slanted side | no overlap, ratio 0 |

**Second probe (fixed at `352bc41`).** `SAM-BIM/.work-occt-93-20261214/independent-104-final/Program.cs` (machine-local)
found two more dependences at `5d0d0dd`, both of which pass the existing 2-degree parallel and capture checks:

| Pair | #103 (`a4c415e`) | `5d0d0dd` | `352bc41` |
| --- | --- | --- | --- |
| Parallel caps 0.1 m apart with a nearly straight boundary (0,0), (3, ±6e-5), (6,0), (2,4), the second offset (1.200045, 1.5) | 49.99998 % (kink −) and 49.99953 % (kink +); no snap | 49.99966 % or 50.00030 % by loop start; Stage A snaps in 5 of the 8 probe rows | 49.99966 % in every start, both orders; no snap |
| 6 × 4 m caps, the second tilted 1 degree and offset 2.99892 m | 50.01038 % A→B, 49.99237 % B→A | the same | 50.00709 % in both orders (one gate decision: snap) |

Causes:

- **Kink.** The two halves of the nearly straight side are exactly equally long and 4e-5 rad apart, within the 1e-9 |dot|
  parallel class. "Longest member represents the class" was then a tie, decided by the stable sort, so by loop order.
- **Tilt.** Both footprints were projected onto the calling cap's plane, which foreshortened only the other cap.

## Independent review of `352bc41`

Report: `SAM-BIM/.work-occt-93-20261214/independent-352bc41/REPORT.md` (machine-local), verdict **accept with
conditions**. It reproduced every claim above and the full validation test by test. Its adversarial probes
(`independent-352bc41/probe3/Program.cs`) found the gates bit-symmetric for opposed caps, invariant under far translation
(530 km: 9e-12, as in #103), tilts up to 2 degrees, mirrors and rigid rotations that keep both panels caps. Faces with
holes read their external boundary, as in #103. Its findings:

- **F1 (accepted as a recorded limit, owner, 15 December 2026).** Every edge longer than 1e-6 m sets a frame, so one short
  off-axis edge can lower the ratio sharply on an elongated cap. 20 × 2 m caps with 51 % true overlap read 0.51 without it,
  and 0.3075 (no snap) with a 1.1e-6 m diagonal edge, in every order and turn; #103 read 0.51 in place and 0.3126 turned
  30 degrees. OD-5 (exact polygon-overlap area) is the open alternative. Pinned by the recorded-limit tests (see Tests).
- **F2 (fixed at `8fe4211`).** The cost was quadratic and re-extracted the boundary in every frame (see Cost).
- **F3 (fixed at `8fe4211`).** The wall/cap test read only `this` panel's normal. For 4 × 3 m rectangles on planes at 69.6
  and 70.4 degrees of slope, turned 30 degrees in-plane and offset 1.85 m, `352bc41` read 0.48385 one way and 0.52510 the
  other, and `Snap` moved both caps in one list order only (#103: 0.52530 and 0.52510, both orders snap). At `8fe4211`:
  0.48385 both ways (the true overlap is 0.48384), no snap in either order.
- **F4 (corrected in this record).** The difference from #103, the caller table, the 20-degree test and the timings.

## Change

The change is in `SnappedPanel`, private members only. `OverlapsInPlane`, `InPlaneOverlapRatio` and
`InPlaneOverlapRatioVsSmaller` keep their signatures and read both footprints through `ReadOverlap`, `FrameOverlap`
and `FrameBounds`.

- **Walls.** A pair of walls has one frame, `FootprintBounds` in `this` panel's plane, exactly as before.
- **Caps (symmetric at `8fe4211`).** The pair is read as caps when either unit normal is at least 20 degrees from
  horizontal (sin 20° on |n.Z|, the solver's default vertical-angle tolerance). Before `8fe4211` only `this` panel's
  normal was read. The test hard-codes 20 degrees and world Z: it does not follow `VerticalAngleTolerance` or the solver's
  `up` axis, so in a level tilted more than 20 degrees the walls are read as caps. No fixture has such a tilt.
- **Projection plane (geometry rule, new at `352bc41`).** Both caps are projected onto the plane whose unit normal bisects
  their two unit normals (the other normal is first turned to this one's side), through the midpoint of the two plane
  origins.
  - It is the only plane the pair defines without preferring either cap. Swapping the caps gives the same sum of normals,
    or for opposed caps its exact negation, which reads the same extents; the midpoint is the same.
  - Each footprint is foreshortened by cos(θ/2), where θ is the angle between the caps. Projecting onto one cap's plane
    put the whole cos θ on the other cap, which is why the order mattered.
  - For parallel caps it is their common plane, so parallel pairs read as before.
- **Frames (new at `352bc41`).** One frame per edge of both external boundaries, its first axis along the edge projected
  onto that plane. Edges of 1e-6 m or less are ignored. No edge represents another, so there is no tie to break: the
  direction classes and their 1e-9 tolerance are gone. Parallel and perpendicular edges give the same box, so a
  footprint whose edges are all orthogonal keeps its edge-aligned bounds; one off-axis edge adds its own frame (F1).
- **One projection per call (new at `8fe4211`).** Each external boundary is projected once, as offsets from the midpoint
  origin, and each frame direction is kept once with a fixed sign (a frame and its exact negation read exactly negated
  coordinates, so the same overlaps and areas). The arithmetic per point is unchanged, so every result is bit-identical
  to `352bc41` with the F3 change alone.
- **Combining the frames.** The caps overlap only if their boxes overlap, by more than the tolerance, in every frame; a
  frame in which they are apart separates them, as a separating axis does. Each ratio is the smallest over the frames.
- **Invariance.** The plane and the frame set depend only on the two footprints, so the result does not change with:
  - the loop start;
  - the winding;
  - which cap is `this` (plane, frames and the max/min box areas are symmetric);
  - a turn about Z.
- **Unchanged:** thresholds (`COPARALLEL_SNAP_MIN_OVERLAP_RATIO` 0.5, `OPPOSED_PARTITION_MIN_OVERLAP_RATIO` 0.97,
  `STACK_CONSOLIDATION_MIN_OVERLAP_RATIO` 0.75), public signatures, GH parameter names and goldens.

**Callers of the shared helpers** are all in `SAM.Geometry.OCCT.Solver`:

| Caller | Helper |
| --- | --- |
| `SnapOpposedPartitions` | `OverlapsInPlane`, `InPlaneOverlapRatio` |
| `Snap` co-parallel gate | `OverlapsInPlane`, `InPlaneOverlapRatio` |
| `ConsolidateWallStacks` (walls, and caps with a stamped `ConsolidationRange`, which take the cap path) | `InPlaneOverlapRatioVsSmaller` |
| `HasNewCoplanarOverlap` (the cap-growth check used by Extend3D) | `OverlapsInPlane` |
| `StackedSlabInterfaceDetector` | `InPlaneOverlapRatio` |

They are covered without any outcome or message change by:

- `StackedSlabInterfaceDetectorTests` (unit);
- `StackedSlabInterfaceIntegrationTests`;
- the `Extend3D*` integration classes (`Census`, `IntermediateCap`, `Observability`, `PlaneTarget`, `Regression`,
  `RepresentationInvariance`);
- `ExtendIntermediateCapTests`.

## Tests

- Unit `InPlaneCapFrameTests`, 90 cases in total:
  - **Third review, pair either side of the wall/cap angle (new at `8fe4211`, 20 cases).** Planes at 69.6 and 70.4 degrees
    of slope; offsets 1.7, 1.8, 1.85, 1.9 and 2.0 m; in-plane turns of 0 and 30 degrees; turns about Z of 0 and 45 degrees.
    Asserts the preconditions (one cap, one wall, parallel, captured), bit-equal ratios and vs-smaller ratios in both
    orders, and the same `Snap` decision in both list orders, which agrees with the gate.
  - **Third review, recorded limit F1 (new at `8fe4211`, 6 cases).** 20 × 2 m caps, the second shifted 9.8 m, one 45-degree
    corner edge of 0, 0.9e-6 and 1.1e-6 m, turns of 0 and 30 degrees: 0.51, 0.51 and 0.3075, the same in both orders. These
    pin a recorded limit, not desired behaviour; OD-5 may change them.
  - **Second probe, kink pair (new, 20 cases).** Kink ±6e-5 m, turns of 0, 17, 45, 90 and 270 degrees about Z, both
    windings, every loop start of both caps (4 × 4). Asserts an overlap and the same ratio in both orders, below the 0.5
    gate, and runs `Panel3DSnapSolver.Snap` in both list orders: no cap moves.
  - **Second probe, tilted pair (new, 4 cases).** Turns of 0, 17, 45 and 90 degrees. Asserts the parallel and capture
    preconditions, the same ratio and vs-smaller ratio in both orders, the same gate decision, and the same `Snap`
    decision in both list orders, which agrees with the gate.
  - **First probe triangles, offsets (1.4, 2.8) m and (6.2, 2.0) m.** Every loop start of both caps, both windings, both
    cap orders, and turns of 0 to 270 degrees: overlap at 0.384, and no overlap.
  - **Rectangular caps.** Every loop start, either winding, both orders: ratio 0.5, and 0.6 against the smaller.
  - **Earlier cases.** Turned rectangular caps (0 to 180 degrees), caps apart in plan, and the wall pair at 0.96.
- **Test-first evidence.** The 24 new cases were run against the `5d0d0dd` production code before it changed: 16 failed
  (12 kink presentations, all 4 tilted turns, for example "Expected 0.500103820163 ... not within 12 decimal places"); the
  other 8 kink presentations happened to fall under the gate. The 40 earlier cases passed. At `352bc41` all 64 pass.
  The 26 cases new at `8fe4211` were run against the `352bc41` production code first: all 20 straddle cases failed on the
  order assertion (for example "Expected: 0.48385144968802607 Actual: 0.52510420931989243"), and the 6 recorded-limit
  cases passed. At `8fe4211` all 90 pass.
- Integration `Clean3DCapFrameIntegrationTests.Clean3D_TowersTurnedAboutZ_KeepsEveryCleanPanel(45)` (managed). It pins
  160 clean panels both in place and turned by 45 degrees; the base keeps 158 when turned.

## Validation at `8fe4211`

Local Release run on 15 December 2026, source HEAD `8fe4211` (clean, detached worktree), with the review's harness copies
(`.work-occt-93-20261214/independent-352bc41/harness`; results in `results-8fe4211`). Same bridges as below (re-hashed in
the staged runtimes). Compared test by test (identity, outcome, message) with the independent review's own run of
`352bc41` (`results-review-352bc41`), which matched the `352bc41` run below exactly:

| Suite | `8fe4211` | Difference from `352bc41` |
| --- | --- | --- |
| Unit | 1,618/1,618 | +26 new `InPlaneCapFrameTests` (20 straddle, 6 recorded limit), all pass; nothing else |
| Grasshopper | 43/43 | none |
| Focused, exact bridge | 254 pass, 8 fail of 262 | none |
| Focused, rebuilt bridge | 254 pass, 8 fail of 262 | none |
| Full native, 5 shards, rebuilt | 551 pass, 20 fail, 2 skip of 573 | none |

`compare.ps1`: vs `c13c55e` 529 same, 45 identities absent, 2 messages, 1 outcome, as at `352bc41` and as recorded for
#103.

Probe evidence (`independent-352bc41/probe4`, the review's probe on three builds: `352bc41`, `f3` = `352bc41` with only the
one-line F3 change, and `8fe4211`):

- `8fe4211` and `f3` give byte-identical output in every section but the timings, including 4,000 random cap pairs
  (`random-*.csv`) and 3,000 random wall pairs (`randwall-*.csv`): the F2 change alters no result.
- Against `352bc41` the only differences are the 24 straddle rows (now bit-equal in both orders, one `Snap` decision) and 6
  of the 3,000 wall pairs, the ones in which the second panel leans past 20 degrees. Every wall pair in which both panels
  are within 20 degrees of vertical is byte-identical, so walls read exactly as in #103.

Runtime: Clean3D on whole-level-towers (`cleaninv.sh`, warmed, 2 rounds × 3 in-place and 3 R45 runs per build, one process
per round): `352bc41` 93 to 293 ms, `8fe4211` 109 to 225 ms; 160/160 clean panels and the same largest R45 deviation
(1.998740633 m) in both. The range is run-to-run noise on a shared machine. For many-vertex caps see Cost.

### Validation at `352bc41` (superseded)

Local Release run on 15 December 2026, source HEAD `352bc41` (clean). Machine-local results are in
`.work-occt-93-20261214/results-352bc41`. Bridges (SHA-256, checked by `stage.ps1` and re-hashed in the staged runtimes):

- exact (PR #99): `c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d`;
- rebuilt (independent Q4 build): `70a1759bd77248348b6f20030da47a73679854584fc701f2c387c7d169863e8f` (also used by the
  Grasshopper suite).

The comparison base is #103's tested content `a4c415e` (`.work-occt-102-20261214/results-a4c415e`), compared test by test:
identity, outcome and message (`cmp.ps1`).

| Suite | `352bc41` | `a4c415e` | Difference |
| --- | --- | --- | --- |
| Unit | 1,592/1,592 | 1,528/1,528 | +64 new `InPlaneCapFrameTests`, all pass; no other difference |
| Grasshopper | 43/43 | 43/43 | none |
| Focused, exact bridge | 254 pass, 8 fail of 262 | 254/8 of 262 | none (same identities and messages) |
| Focused, rebuilt bridge | 254 pass, 8 fail of 262 | 254/8 of 262 | none |
| Full native, 5 shards, rebuilt | 551 pass, 20 fail, 2 skip of 573 | 550/20/2 of 572 | +1 new `Clean3DCapFrameIntegrationTests` (passes); every other outcome and message identical |

Against the `5d0d0dd` full run the 573 identities, outcomes and messages are identical. So the #94, #100, #101 and #103
guarantees hold unchanged, because the pinned tests that carry them have the same outcomes and messages:

- Face3D-home as stored: 20 rooms, 160 non-Air faces, 0 native free edges;
- the sewn recoveries;
- Face3D-home with 20 closed rooms in every presentation;
- Revit-home-panels workflow A: 7 rooms, 158.222 m³.

The 20 failures and 2 skips are the pre-existing set of the Q4 baseline. `compare.ps1` against the saved Q4 baseline and the
review's `c13c55e` run gives the same counts as at `5d0d0dd` (vs `c13c55e`: 529 same, 45 identities absent from that run,
2 messages and 1 outcome as recorded for #103).

The second probe re-run on the `352bc41` unit build is in `.work-occt-93-20261214/results/probe-104fix.txt`; the
first-probe rows are unchanged (38.4 %, and no overlap).

Runtime: Clean3D on whole-level-towers, warmed, in one process per build: 140 to 220 ms in place and 146 to 226 ms at R45 for
both `5d0d0dd` and `352bc41` (two rounds of 6 + 4 runs). Per-edge frames show no measurable cost here. Hosted CI runs only
the managed tests (#92).

## Clean3D invariance (machine-local harness)

These are `cleaninv` runs: Clean3D faces after the inverse motion, compared with Clean3D in place, as the two-way
vertex Hausdorff over all clean faces. The base is all switches off. The last column was measured at `a814dc3`, `5d0d0dd` and `352bc41`, with the same figures.

| Fixture, motion | Base: clean panels, largest deviation | This PR: clean panels, largest deviation |
| --- | --- | --- |
| whole-level-towers, R45 | 158/160, 8.509 m | **160/160, 1.999 m** |
| whole-level-towers, R1 / R17 / R90 / T | 160, 3.47 m; 159, 3.54 m; 159, 0.14 m; 159, 0.12 m | unchanged |
| two-level-tilted, T / R1 | 191/186, 11.16 m | unchanged |
| whole-level-tilted, R1 / R45 | 106/106, 0.08 m | unchanged |
| Face3D-home, R1 / R17 | 40/39, 3.0 m; 41/39, 2.16 m | unchanged |

Clean3D runtime is unchanged within noise. (The figure given here before, 330 ms against 336 ms in place, was a single run recorded at `a814dc3`; the repeated, warmed timings under Validation supersede it.)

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

OD-1 is accepted, and F1 is accepted as a recorded limit. OD-2, OD-3, OD-4 and OD-5 are open.

- **OD-1. Partial scope: accepted (owner, 14 December 2026).** #104 is limited to cap overlap, and #93 stays open for the ranking work.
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
- **F1. Short off-axis edges in the cap gates: accepted as a recorded limit of #104 (owner, 15 December 2026).** See
  Independent review of `352bc41` and Remaining limits.
- **OD-5. Exact polygon-overlap area for the cap gates (open, opened 15 December 2026).** Replace the box ratio with the
  exact overlap area of the two projected footprints: continuous, invariant and O(n log n), with no frame set. It changes
  what the ratio means and probably needs re-pinning, so it is decided together with OD-2 and OD-3 and the goldens are
  re-pinned once. It is not implemented in #104.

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

The test-first run, the probes, the towers check and the full validation at `352bc41`:

```bash
# Bash, from .work-occt-93-20261214; build.ps1 copies the worktree source (with the new tests and the 5d0d0dd production code first)
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Suites Unit
powershell -NoProfile -ExecutionPolicy Bypass -File stage.ps1 -Suite Unit -Arm none -Name pre-unit
powershell -NoProfile -ExecutionPolicy Bypass -File run.ps1 -Stage pre-unit -Label pre-capframe -Dll SAM.OCCT.UnitTests.dll -Filter "FullyQualifiedName~InPlaneCapFrameTests"
# then at 352bc41
./buildall.sh && powershell -NoProfile -ExecutionPolicy Bypass -File runfull.ps1 -Tag 352bc41
for p in unit.trx grasshopper.trx focused-exact.trx focused-rebuilt.trx 'full-*.trx'; do
  powershell -NoProfile -ExecutionPolicy Bypass -File cmp.ps1 -New results-352bc41 -Base ../.work-occt-102-20261214/results-a4c415e -Pattern "$p"; done
powershell -NoProfile -ExecutionPolicy Bypass -File compare.ps1 -Tag 352bc41
mkdir probe-104fix && cp independent-104-final/{Program.cs,CapFrameProbe.csproj} probe-104fix/ && cd probe-104fix
dotnet build -c Release -o out -p:ProbeRuntime=../runtime/352bc41-unit && dotnet out/CapFrameProbe.dll && cd ..
./cleaninv.sh 352bc41 whole-level-towers none,T,R1,R17,R45,R90
```

The test-first run, the probes, the towers check and the full validation at `8fe4211` used the independent review's harness
copies in `.work-occt-93-20261214/independent-352bc41` (machine-local; same saved builds, feed and bridges). `-Variant`
names a source tree `harness/source-<variant>`; `src-f3` is `git archive 352bc41` with only the F3 condition changed.

```bash
# Bash, from .work-occt-93-20261214/independent-352bc41; <wt> = a clean worktree at the commit to test
powershell -NoProfile -ExecutionPolicy Bypass -File harness/build.ps1 -Src <wt: 352bc41 + the new tests> -Variant t1 -Suites Unit   # test-first
powershell -NoProfile -ExecutionPolicy Bypass -File harness/build.ps1 -Src "$(cygpath -w $PWD/src-f3)" -Variant f3 -Suites Unit
for s in Unit Integration Grasshopper; do
  powershell -NoProfile -ExecutionPolicy Bypass -File harness/build.ps1 -Src <wt: 8fe4211> -Variant 8fe4211 -Suites $s; done
powershell -NoProfile -ExecutionPolicy Bypass -File harness/runfull.ps1 -Tag 8fe4211 -Variant 8fe4211
for p in unit.trx grasshopper.trx focused-exact.trx focused-rebuilt.trx 'full-*.trx'; do
  powershell -NoProfile -ExecutionPolicy Bypass -File harness/cmp.ps1 -New harness/results-8fe4211 -Base harness/results-review-352bc41 -Pattern "$p"; done
(cd harness && powershell -NoProfile -ExecutionPolicy Bypass -File compare.ps1 -Tag 8fe4211)
./runprobe.sh probe4 352bc41 f3 fix   # 'fix' = the 8fe4211 unit build (harness/source-fix); outputs probe4/out-<variant>.txt
diff <(grep -vE '^(#|cost |snapcost )' probe4/out-f3.txt) <(grep -vE '^(#|cost |snapcost )' probe4/out-fix.txt)   # expect nothing
harness/cleaninv.sh 8fe4211 whole-level-towers none,R45,none,R45,none,R45
```

## Remaining limits

These follow-ups are outside this PR:

- **Rotation about a non-vertical axis.** RX5 (5 degrees) gives 0 cells in the base and in every variant.
- **Revit-home-panels.** Its Clean3D output is invariant, yet the solve gives 7 or 6 rooms by order and 21 at R45 and R17.
  The variation is downstream of Stage A.
- **Face3D-home with seed s1.** It gives 18 rooms in both the base and the variants.
- **towers.** R1 and R17 Clean3D deviations remain (3.5 m); these are coplanar-merge role differences.
- **Other sites** need audit: `BuildConditionOnlyResult` index use, `BuildPanels` SourceMap, `NearestCoveringCap`.

Remaining uncertainty in the cap gates themselves:

- **Difference from #103 (a behaviour change of the rule, not knife-edge noise).** For caps whose edges are not all
  orthogonal, the in-place ratio differs from #103's world-axis reading by several points: the first-probe triangles read
  38.40 % (#103: 40.89 %), a pentagon pair 61.41 % (#103: 64.45 %). In 4,000 random in-place cap pairs (review probe,
  section `random`), 774 decisions change at the 0.5 gate, every one from snap under #103 to no snap here, and 625 at the
  0.75 gate; the median ratio change is 5.1 points and the largest 53.6. Against the true polygon overlap the new reading
  is more accurate on average (RMS error 0.074 against 0.121; of the 774 changed decisions, the true-area decision agrees
  with this PR in 544 and with #103 in 230) but systematically more conservative. Orthogonal footprints in place read as
  before. No pinned test changed.
- **Short off-axis edges (F1, recorded limit).** One edge longer than 1e-6 m in any direction adds a frame. On an
  elongated cap that frame can lower the ratio sharply: 20 × 2 m caps with 51 % true overlap read 0.3075 with a 1.1e-6 m
  diagonal edge (no co-parallel snap); opposed 20 × 2 m skins offset 0.3 m read 0.9729 instead of 0.985, still above the
  0.97 collapse gate. OD-5 is the open alternative.
- **Wall or cap.** Fixed at `8fe4211` for the pair (either normal decides). The 20-degree threshold and world Z remain
  hard-coded (see Change).
- **Cost.** Per-edge frames remain O((n + m)²) per cap pair, but the per-frame work is now a dot product per point (see
  Cost); footprints of 1,600 vertices cost 32 ms per gate triple.

## Cost

Measured with the review's probe (`independent-352bc41/probe4`, sections `cost` and `snapcost`), the same machine and
run for both builds. Gate triple = `OverlapsInPlane` + `InPlaneOverlapRatio` + `InPlaneOverlapRatioVsSmaller` on one pair
of circular caps; stack = `SnapOpposedPartitions` and `Snap` on 10 stacked circular slabs (top and bottom skins).

| Vertices per cap | Gate triple, #103 | `352bc41` | `8fe4211` |
| --- | --- | --- | --- |
| 100 | 0.04 ms | 5.3 ms | 0.24 ms |
| 400 | 0.14 ms | 86.5 ms | 2.4 ms |
| 800 | 0.30 ms | 335 ms | 8.7 ms |
| 1,600 | 0.60 ms | 1,376 ms | 32.5 ms |

| Vertices, 10 slabs | `SnapOpposedPartitions`, #103 / `352bc41` / `8fe4211` | `Snap`, #103 / `352bc41` / `8fe4211` |
| --- | --- | --- |
| 200 | 5.9 / 145 / 6.6 ms | 13.0 / 134 / 12.1 ms |
| 400 | 11.7 / 527 / 22.6 ms | 21.1 / 539 / 32.1 ms |
| 800 | 26.6 / 2,341 / 64.7 ms | 46.0 / 2,586 / 89.0 ms |

The #103 column is from the review run (`independent-352bc41/probe3`); its build is `1952f59`, whose production code is
identical to `a4c415e`.

## Next step

A short independent check of F2 and F3 at `8fe4211` (the review's probe, sections `straddle`, `randwall`, `cost` and
`snapcost`, plus the bit-identity comparison), then the owner's review of this draft for merge under OD-1. #93 stays
open. Suggested setup for the check: Claude Opus, medium effort, a new session in Plan mode, so that it stays independent
and read-only.

Afterwards, OD-2 to OD-5 decide the ranking work and the cap-gate measure. That work continues on a new branch from the
evidence branch:

- remove the `DEBUG-93` switches;
- implement the chosen survivor rule, and exact-area overlap if OD-5 is accepted;
- re-pin the listed goldens once, with before/after evidence.

Suggested setup: Claude Opus, high effort, in Build mode. Use a new session, because the evidence branch and this record
hold the context.
