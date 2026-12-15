# Clean3D deterministic ranking, midplane survivor and exact cap overlap (SAM_OCCT #93, OD-2, OD-3, OD-5)

PR record for the second part of [SAM_OCCT #93](https://github.com/SAM-BIM/SAM_OCCT/issues/93). Branch
`claude/93-ranking-midplane-exact-q4` into `sow/2026-Q4`, from Q4 `57b5c69` (the #104 closeout, after merge `00d30635`).
The first part, [#104](https://github.com/SAM-BIM/SAM_OCCT/pull/104) (presentation-independent cap overlap gates, OD-1),
is recorded in [Clean3D-Presentation-Independence-Q4.md](Clean3D-Presentation-Independence-Q4.md). #93 stays open.

## Status

**Stopped at the combined validation; no PR opened; nothing re-pinned.** The brief's stop conditions are met (see
Findings). The branch is kept as evidence for the owner's decision and is not for merge.

- R (ranking) and M (midplane) each lose rooms in place on several fixtures (class (b)), and their combination loses a
  nine-space room in place (North0 and North1 merge at every capture) without OD-4. Neither can be fixed within
  OD-2/OD-3/OD-5; the only remedies found are outside them (see Options).
- X (exact cap overlap, OD-5) is clean on its own: every integration result, outcome and message on both ABI 5 bridges is
  identical to Q4, and the only unit changes are 16 class (a) value shifts.

Commits (tested content per step is named in each table):

| Commit | Content |
| --- | --- |
| `94cb2e5` | This record with the owner decisions verbatim |
| `ba4b608` | Step R |
| `2d798ca` | Step M (on R) |
| `b0aa8da` | Step X (on M); the branch head before this record's update |

## Owner decisions (Michał, 15 December 2026)

Recorded verbatim:

> Accept OD-2, OD-3 and OD-5 with the safeguards above. Defer OD-4. Approve managed NetTopologySuite for projected
> polygon intersection.
>
> Record these decisions and prepare the implementation brief. Start from current Q4, selectively port the evidence
> branch, and preserve #104.
>
> Validate ranking, midplane and exact overlap independently before combining them. Classify every new regression at
> each step. Preserve room ownership, topology, closure and intentional geometric features. Re-pin once, only after
> engineering justification.
>
> Require all six rigid-motion acceptance tests to pass, full regression comparison on both ABI 5 bridges, and
> performance comparison against #104. No merge without my approval.

What the decisions mean (from the implementation brief of the same day):

- **OD-2 (accepted): midplane survivor.** Congruent opposed skins, tied within the tie tolerance, collapse onto their
  midplane, the wall centreline. Skins that are not congruent keep the area-descending choice with a deterministic
  tie-break.
- **OD-3 (accepted, with a safeguard).** A golden is re-pinned only when its change is explained by the new rule, for
  example a volume that moves by half the wall gap. A lost room or cell, a lost opening or face ownership, a closure or
  topology regression, or a lost intentional geometric feature is a bug to fix, never a re-pin. All six
  `AcceptanceChain_RigidMotion_SameSpatialResultAfterInverseMotion` cases must pass.
- **OD-4 (deferred).** `CloseCapGapsAtWalls` and the `CapGapClosed` diagnostic are not ported. If nine-space loses a
  room in place, stop and report: try the Extend3D cover first, and add no Stage A move.
- **OD-5 (accepted).** The cap gates (`OverlapsInPlane`, `InPlaneOverlapRatio`, `InPlaneOverlapRatioVsSmaller`) use the
  exact overlap area of the two footprints, projected onto the pair's bisecting-normal plane, with managed
  NetTopologySuite polygon intersection honouring holes: an approved exception to the prefer-OCCT rule (the gates run
  per pair, many times per solve, and a native call would also need an ABI change). The 0.5, 0.75 and 0.97 thresholds,
  the #104 wall path and the symmetric wall/cap test are kept. This removes F1; its six recorded-limit tests change
  expected values, with justification.

## Plan

Selective port from the unmerged evidence branch `claude/93-tiebreak-variant-evidence` (`6b25069`), without its
`DEBUG-93` switches or `SAMOCCT93_*` variables, and without `CloseCapGapsAtWalls` / `CapGapClosed` (OD-4):

- **R, ranking.** Tolerance-banded ranking, ties broken by distance from the area-weighted model centroid, then plane
  offset, then source index, at the opposed-collapse order, `OrderForSnap` with the weight-tie guard,
  `ConsolidateWallStacks` / `NormalizeCaps` dominant, the level-frame seeds and the coplanar-union order. Tie tolerance:
  1e-13 relative to start with.
- **M, midplane (OD-2).**
- **X, exact overlap (OD-5).**

R, M and X are each validated alone on Q4, then combined. Every new failure is classified at each step: (a) value shift
explained by the rule; (b) room or cell loss; (c) room, face or opening ownership change; (d) closure or topology
regression; (e) loss of an intentional geometric feature; (f) other. Only (a) may be re-pinned, once, in one separate
commit after the combined validation.

## What was implemented

- **R (`ba4b608`).** New `TieBreak` (internal): a key ties within 1e-13 relative (`RelativeTolerance`; areas have no
  absolute band, positional keys 1e-6 m); ties are broken by distance from the area-weighted model centroid, then
  plane offset from it (farthest first), then the lowest source index. Applied at `SnapOpposedPartitions` order,
  `OrderForSnap` plus the weight-tie guard in `Snap`, the `ConsolidateWallStacks` dominant, both `NormalizeCaps`
  dominants, the `LevelFrame.Cluster` and `GroupFrames` seeds, and the coplanar-union order and dominant record in
  `SnapStage`. Ported from `6b25069` without the `DEBUG-93` switches, `SAMOCCT93_*` variables, `CloseCapGapsAtWalls` or
  `CapGapClosed`. Tests: `TieBreakTests`, `RankingPresentationTests`.
- **M (`2d798ca`).** In `SnapOpposedPartitions`, two opposed skins whose areas tie within 1e-13 relative
  (`TieBreak.AreasTie`) both project onto `TieBreak.SymmetricMidplane` (bisecting normal, through the midpoint of the two
  vertex centroids); the record carries half the separation. Unequal skins keep larger-onto-smaller. As specified, the
  rule applies to every opposed pair, walls and slab skins alike. Tests: `MidplaneSurvivorTests`, `TieBreakTests`.
- **X (`b0aa8da`).** In `SnappedPanel`, a pair read as caps (either normal at least 20 degrees from horizontal, as #104)
  is projected, holes included, onto the #104 bisecting plane, with the normal's sign fixed and in-plane axes derived from
  it alone, so both footprints get the same coordinates whichever cap is `this`. NetTopologySuite
  `OverlayNGRobust` intersects them in a canonical order (area, envelope, coordinates), so swapping the caps gives the same
  bits; invalid footprints go through `GeometryFixer`. Ratios are intersection area over the larger (smaller) footprint
  area. `OverlapsInPlane` requires intersection area > tolerance × half its perimeter ((w − t)(l − t) > t² for a
  rectangle, close to the box test). Walls keep the #103/#104 `FootprintBounds` path, arithmetic unchanged. The per-edge
  frame code of #104 is removed. Tests: `ExactCapOverlapTests`.

Test first: against Q4 production code, 5 of the 8 `RankingPresentationTests` failed (the other 3 are guards: the
weight-tie guard case only arises under R's order), 4 of the 6 `MidplaneSurvivorTests` failed (2 are unchanged-rule
guards), and 20 of the 33 `ExactCapOverlapTests` failed (the 13 that pass are guards: touching caps, opposed slab skins,
wall boxes). With each step's production code all of them pass.

## Validation method

Machine-local harness `SAM-BIM/.work-occt-93-20261214/ranking-midplane-exact/` (copies of the #104 review harness; not
committed). Release builds with the saved SAM and SAM_Solver builds and offline feed; ABI 5 bridges exact `c993df64…`
and rebuilt `70a1759b…`, hash-checked on staging. Each step was built as its own source tree:

| Tree | Content |
| --- | --- |
| `base` | Q4 `57b5c69` (production identical to #104's tested `8fe4211`) |
| `R` | `ba4b608` |
| `M` | Q4 + `TieBreak.cs` and the `Panel3DSnapSolver` hunk of `2d798ca` + its tests (M alone) |
| `X` | Q4 + `SnappedPanel.cs` of `b0aa8da` + `ExactCapOverlapTests` (X alone) |
| `RMX` | `b0aa8da` (combined, before any re-pin) |

The harness's own `base` run reproduces the #104 reference (`independent-352bc41/harness/results-8fe4211`) exactly:
unit 1,618/1,618, Grasshopper 43/43, focused 254/8 on each bridge, full native 551/20/2, every identity, outcome and
message the same. Every step is compared with it test by test (`cmp.ps1`).

## Findings

### Summary per step

| Step | Targeted 55 (Q4: 3 fail) | Six rigid-motion cases (Q4: 0/6) | Nine-space in place, 3 captures | Nine-space, 22 presentations: largest \|dV\| |
| --- | --- | --- | --- | --- |
| Q4 | 3 fail | 0 pass | 9/9 | 8.588 m³; 9 or 10 rows of 22 lose or mis-bound a room |
| R alone | 38 fail (35 new) | 3 pass (the translations) | **6/6**: three rooms missing (East1, North1 and South1 at 0.55/0.65; East1, North0, North1 at 0.45), West1 and West3 mis-bounded | 0.005 m³ (invariant, but wrong in place) |
| M alone | 37 fail (34 new) | 0 pass | 9/9, volumes moved by half a wall gap | 8.374 m³; 2 rows (R45, RX5) |
| X alone | 3 fail (identical to Q4) | 0 pass | 9/9, identical to Q4 | identical to Q4 |
| R+M+X | 44 fail (41 new) | 3 pass; the three Z-45 cases fail | **8/8**: North0 and North1 merged | 0.007 m³ (invariant, but a room short in place) |

The six rigid-motion cases on R+M+X: `translate` passes at 0.45, 0.55 and 0.65; `rotate Z 45` fails at all three, and the
message shows the in-place solve is the short one ("8 cells vs 9 / North0: Merged vs Matched").

Per-test grid of the targeted 55 for every variant: `ranking-midplane-exact/grid-targeted.md` (machine-local).

### Bisection of R (one R site at a time on Q4; targeted 55, Q4 fails 3)

| Site on | Fail |
| --- | --- |
| none (control, `TieBreak.cs` present, no caller) | 3 |
| opposed-collapse order | 33 |
| snap order (`OrderForSnap`) | 21 |
| snap order + weight-tie guard | 21 |
| coplanar-union order | 12 |
| `NormalizeCaps` dominant | 6 |
| level-frame seeds | 5 |
| `ConsolidateWallStacks` dominant | 4 |
| weight-tie guard alone | 3 (no-op under the Q4 sort) |

### Which R site costs the nine-space room under M (nine-space matrix, 3 captures × 22 presentations, X included)

| Variant | In place | Rows not 9/9 per capture | Largest \|dV\| |
| --- | --- | --- | --- |
| M+X, no R site | 9/9 | 2 | 8.374 m³ |
| M+X + opposed order | 9/9 | 1 | 10.081 m³ |
| M+X + **snap order** | **8/8** | 22 | 8.271 m³ |
| M+X + wall-stack dominant | 9/9 | 2 | 8.374 m³ |
| M+X + cap dominant | 9/9 | 2 | 8.374 m³ |
| M+X + level-frame seeds | 9/9 | 1 | 7.052 m³ |
| M+X + union order | 9/9 | 2 | 8.375 m³ |
| R+M+X without opposed order | 8/8 | 22 | 0.359 m³ |
| R+M+X **without snap order** | **9/9** | 1 (RX5, 0 cells in every variant) | 1.583 m³ |
| R+M+X without wall-stack dominant | 8/8 | 22 | 2.220 m³ |
| R+M+X without cap dominant | 8/8 | 22 | 0.007 m³ |
| R+M+X without level-frame seeds | 8/8 | 22 | 7.134 m³ |
| R+M+X without union order | 8/8 | 22 | 0.009 m³ |

The snap-order tie-break alone decides the in-place nine-space room. Without it nine-space keeps 9/9 in place and in
every presentation but RX5, yet Z turns still move volumes by up to 1.58 m³ (East1, North0, North2), so the Z-45
rigid-motion cases still fail, and the other fixtures still lose rooms (39 of the targeted 55 fail).

### Classification of the new targeted failures

Counts are tests of the targeted 55 that pass on Q4 and fail on the step. Every class other than (a) is a bug under
OD-3; none was re-pinned.

| Effect (fixture) | Class | R | M | R+M+X |
| --- | --- | --- | --- | --- |
| Rooms missing, merged or mis-bounded in place: nine-space (0.55, 0.65), North0 follow, two-level-tilted north and south rooms (and its `CreateSpaces` space), towers (31 → 28–30 cells, the 0.5 strip room, 32 → 30–31 parity spaces), tilted-two-spaces 2 → 1 (M and R+M+X), whole-level-tilted 22 → 19 (M only), east-south isolated fixture (3 → 2 or 0 matched) | (b) | 14 | 20 | 20 |
| Residual-contact middle room: volume outside its 0.1 m³ band (2), residual closure reported twice instead of once (4) | (b)/(f) | 6 | 6 | 6 |
| Native naked edges from 0: whole-level-flat (4–8), Face3D-home (12–25) | (d) | 4 | 2 | 4 |
| Face3D-home decoded faces 160 → 163 (coplanar merge groups differ) | (c) | 2 | 0 | 2 |
| Level datums or groups: nine-space and bucket-021 read 12.20/18.30 (M collapses slab skins onto the slab midplane) or gain a fourth group at 12.47 (R) | (e) slab interfaces | 5 | 5 | 5 |
| North0 inset roof edge 3.675 → 3.706 m | (e) inset | 3 | 0 | 3 |
| South2/West1 pair no longer closed by the align pass | (f) | 1 | 0 | 1 |
| North0 unstamped band volume 80.05 → 81.10 m³ (half the wall gap) | (a) | 0 | 1 | 0 |
| **New failures in total** | | **35** | **34** | **41** |

The pre-existing three (two-level-tilted and whole-level-towers goldens, two-level-tilted parity) fail in every variant,
with changed counts (for example two-level-tilted 15 → 28–30 cells); they are not counted above.

Unit suite: R 1,639/1,639. M fails one existing case,
`SnapOpposedPartitions_CongruentOpposingSkinsWithinBucket_CollapseOntoOnePlane`
(expects the y = 0.15 skin plane; M gives the 0.075 midplane): class (a). R+M+X fails that case plus the 16 of X below.

### Full regression per step (both ABI 5 bridges)

Compared test by test with the harness's Q4 run. The exact-bridge full shards give the same identities, outcomes and
messages as the rebuilt-bridge shards for every step (Q4, R, M, X and R+M+X alike), so one column stands for both.

| Suite | Q4 | R | M | X | R+M+X |
| --- | --- | --- | --- | --- | --- |
| Unit | 1,618/1,618 | 1,639/1,639 (+21 new) | 1,638/1,639: 1 (a) | 1,635/1,651: 16 (a) | 1,663/1,680: 17 (a) |
| Grasshopper | 43/43 | 42/43 | 39/43 | 43/43 | 39/43 |
| Focused, each bridge | 254 pass, 8 fail | 237/25: 17 new | 243/19: 11 new | identical | 234/28: 20 new |
| Full native, each bridge | 551/20/2 | 497/74/2: 57 new, 3 fixed | 515/56/2: 36 new | identical | 493/78/2: 61 new, 3 fixed |
| Messages changed, already failing | | 9 | 14 | 0 | 11 |

The three fixed are the rigid-motion `translate` cases. Grasshopper's new failures are the forced-managed towers
sew-guard components (`CreateShellsSewGuardComponentTests`, the room references and the direct-build match): room changes.

New full-native failures by class (rule-based on test identity and message, `classify2.ps1`; unmatched rows default to
(b) and were checked by hand):

| Class | R | M | R+M+X |
| --- | --- | --- | --- |
| (a) value shift explained by the rule | 0 | 1 | 0 |
| (b) room or cell loss | 25 | 22 | 29 |
| (b)/(f) residual-contact middle room | 6 | 6 | 6 |
| (c) face or opening ownership: Face3D-home faces 160 → 163; opposed-partition copies lose an aperture | 3 | 0 | 3 |
| (d) closure or topology: naked edges or wires, sewn Face3D-home under-split | 13 | 2 | 13 |
| (e) slab interfaces (level datums) and the North0 inset | 9 | 5 | 9 |
| (f) other (align pass) | 1 | 0 | 1 |
| **Total** | **57** | **36** | **61** |

### X alone

Identical to Q4, test by test (identity, outcome, message), in Grasshopper 43/43, focused native 254/8 on each bridge, and
full native 551/20/2 on the rebuilt bridge (the exact-bridge full shards: see Full regression). The targeted 55 and the
nine-space matrix are identical to Q4 as well. Unit: 1,651 tests, 1,635 pass. The 33 new `ExactCapOverlapTests` pass, and
16 existing #104 cases change value, all class (a):

| #104 test | Old expected | X | Justification |
| --- | --- | --- | --- |
| `InPlaneOverlapRatio_ElongatedCapsWithOneShortDiagonalEdge_RecordedLimitInEveryOrderAndTurn`, edge 1.1e-6 m, turns 0 and 30 (2 cases; the other 4 F1 rows stay 0.51) | 0.3075 | 0.51 | F1 removed: the true overlap is 20.4 of 40 m²; the chamfer takes edge²/4 ≈ 3e-13 m². The ratio no longer depends on one short edge (OD-5). |
| `InPlaneOverlapRatio_TrianglesWithTwoEqualLongestSides_SameRatioBelowTheSnapGateInEveryPresentation` (14 cases) | 0.384 | 0.284444 | 0.384 was the per-frame box ratio. The true overlap of (0,0)-(6,0)-(3,6) and its copy offset by (1.4, 2.8) is the triangle (1.4, 2.8)-(4.6, 2.8)-(3, 6): 5.12 of 18 m². The test's purpose holds: the same value in every presentation and both orders, below the 0.5 gate. |

These 16 differ from the brief's expectation that only the six F1 tests change: the triangle probe also pinned a box
ratio. All other #104 tests (turned rectangles 0.5/0.6, caps apart, wall pair 0.96, disjoint triangles, kink and tilted
pairs, straddle pairs, the towers turned-45 integration test) pass unchanged. No re-pin was committed, because the
combined validation stopped.

## Options for the owner

None of these is implemented here; each needs an owner decision.

1. **Land X alone.** It is clean on its own (above): a PR with `b0aa8da`'s `SnappedPanel.cs`, its tests and the 16 class (a)
   re-pins. It does not change any integration result.
2. **Midplane for walls only.** An experiment outside OD-2 as specified (`Mw`: the midplane only when both skins are
   within 20 degrees of vertical) cuts M's new targeted failures from 34 to 5, still class (b) or (b)/(f): towers (cell
   count and slivers in three tests, a residual-contact volume) and the North0 band volume 6.57 → 5.48 m³.
   Nine-space is then identical to Q4 under motion (up to 8.6 m³), so it does not give presentation independence on
   its own.
3. **Snap order.** The `OrderForSnap` tie-break is what costs the nine-space room under M. Without it, R+M+X keeps
   nine-space 9/9 in place and in 21 of 22 presentations (RX5 is 0 cells in every variant) with |dV| ≤ 1.58 m³, but the
   Z-45 cases still fail on volume and the other fixtures still lose rooms (39 of the targeted 55 fail).
4. **OD-4 or the Extend3D cover.** The losses under M are consistent with the historical note in `SnapOpposedPartitions`
   ("the midplane ... leaves an unmet gap on BOTH rooms"): with both skins moved half the gap, the caps authored against
   each skin may no longer reach the partition, and Extend3D extends a wall only to a covering cap
   (`NearestCoveringCap`). This was not traced room by room. The brief points to the Extend3D cover rather than a Stage A
   move; either is new scope.

## Clean3D invariance (cleaninv)

Clean3D faces after the inverse motion against Clean3D in place: clean panels moved/in place, and the largest two-way
vertex Hausdorff deviation (m). Same fixtures and motions as the #104 record.

| Fixture, motion | Q4 | R | M | X | R+M+X |
| --- | --- | --- | --- | --- | --- |
| whole-level-towers, T | 159/160, 0.118 | 160/160, 0 | 160/160, 0.232 | as Q4 | 160/160, 0 |
| whole-level-towers, R1 | 160/160, 3.471 | 160/160, 3.471 | 160/160, 3.471 | as Q4 | 160/160, 3.471 |
| whole-level-towers, R17 | 159/160, 3.542 | 160/160, 3.541 | 159/160, 3.541 | as Q4 | 160/160, 3.541 |
| whole-level-towers, R45 | 160/160, 1.999 | 160/160, 0.120 | 160/160, 1.999 | as Q4 | 160/160, 0.120 |
| whole-level-towers, R90 | 159/160, 0.144 | 160/160, 0 | 160/160, 0.232 | as Q4 | 160/160, 0 |
| two-level-tilted, T | 191/186, 11.163 | 191/191, 0 | 186/186, 0.211 | as Q4 | 186/186, 0 |
| two-level-tilted, R1 | 191/186, 11.162 | 191/191, 0 | 186/186, 0.094 | as Q4 | 186/186, 0 |
| whole-level-tilted, R1 | 106/106, 0.080 | 106/106, 0 | 106/106, 0.060 | as Q4 | 106/106, 0 |
| whole-level-tilted, R45 | 106/106, 0.080 | 106/106, 0 | 106/106, 0 | as Q4 | 106/106, 0 |
| Face3D-home, R1 | 40/39, 3.000 | 42/41, 3.000 | as Q4 | as Q4 | 42/41, 3.000 |
| Face3D-home, R17 | 41/39, 2.160 | 43/41, 2.160 | as Q4 | as Q4 | 43/41, 2.160 |

R makes Stage A itself presentation-free for translations and turns of 45 and 90 degrees on three of the four fixtures;
the deterministic choices it makes are the ones that lose rooms in place downstream (Findings). Towers R1/R17 and
Face3D-home keep their deviations (coplanar-merge roles, as recorded for #104).

## Performance of X against #104 (Q4 production = #104's `8fe4211`)

Measured on a quiet machine, the same day and build harness, after the other runs (fastest of three processes for the
probe, two runs for the rest). The probe is the #104 review's (`independent-352bc41/probe4`, sections `cost` and
`snapcost`), copied unchanged.

| Gate triple (`OverlapsInPlane` + both ratios), circular caps | Q4 | X |
| --- | --- | --- |
| 4 vertices | 0.020 ms | 0.224 ms |
| 50 | 0.345 ms | 0.305 ms |
| 100 | 0.882 ms | 0.347 ms |
| 200 | 2.98 ms | 0.51 ms |
| 400 | 5.15 ms | 0.81 ms |
| 800 | 10.4 ms | 1.53 ms |
| 1,600 | 43.2 ms | 4.44 ms |

| 10 stacked slabs, vertices per cap | `SnapOpposedPartitions` Q4 / X | `Snap` Q4 / X |
| --- | --- | --- |
| 64 | 10.0 / 8.0 ms | 6.7 / 7.0 ms |
| 200 | 24.1 / 12.3 ms | 31.1 / 18.4 ms |
| 400 | 57.3 / 21.9 ms | 42.3 / 32.8 ms |
| 800 | 86.8 / 30.7 ms | 92.4 / 39.1 ms |

- **Slowdown: rectangular (4-vertex) caps, about 0.2 ms more per gate triple.** Cause: each call builds two
  NetTopologySuite polygons, checks validity and runs the robust overlay, where #104 compared a handful of box extents.
  It is fixed overhead per call, not growth: from 50 vertices X is faster, and its growth is near-linear where #104's was
  quadratic. It does not show on the fixtures below. If X lands alone, a projected-envelope pre-check (no overlay when
  the boxes are apart) and skipping the validity check for simple footprints could cut it; neither was tried or measured.
- Towers Clean3D (`cleaninv`, in place and R45, 3 + 3 runs per round, two rounds): Q4 132–401 ms, X 94–388 ms; run-to-run
  noise. Same output (160/160, R45 deviation 1.99874 m).
- Benchmark1500 alone (`AutoTune3D_Benchmark1500…`): Q4 4.0 and 4.3 s, X 4.8 and 4.2 s; 250 cells, 0 naked in both.
- Full native wall time (unit, Grasshopper, focused on both bridges and five shards on the rebuilt bridge, then five
  shards on the exact bridge): Q4 580 s + 598 s, X 567 s + 494 s.

R and M were not timed: they stop at the stop conditions, and their cost is the ranking (sort plus a centroid per call
site), which the brief's performance comparison targets only for the combined result.

## Reproduce

Machine-local harness `C:\Users\michal\Documents\GitHub\SAM-BIM\.work-occt-93-20261214\ranking-midplane-exact` (not
committed; copies of the #104 review harness in `independent-352bc41/harness`, the root `cleaninv.sh`, `matrix.sh` and
`bisect.ps1` test list). It needs the review's saved SAM and SAM_Solver builds, the offline feed and the two ABI 5 bridges,
as in the #104 record. Results are in `results-<variant>`, `results-unit`, `matrix/<variant>`, `cleaninv`, `probe`.

| Script | What it does |
| --- | --- |
| `buildv.sh <v>` | Release build of Integration, Unit and Grasshopper from `src-<v>` (`build.ps1 -Src -Variant -Suites`) |
| `mkrsite.sh <name> <sites…>` | `src-<name>` = `src-$FROM` (default `R`) with every R site not listed reverted to Q4 |
| `runfull.ps1 -Tag <v> -Variant <v> -ExactFull` | Unit, Grasshopper, focused on both bridges, five full shards on the rebuilt then the exact bridge |
| `targeted.ps1 -Tag <v>` | The 55 targeted tests (`bis-tests.txt`) on `runtime/<v>-rebuilt` |
| `filtrun.ps1 -Tag <v> -Label <l> -Filter <f>` | One filtered run, for example the six rigid-motion cases |
| `matrix.sh <v>` | Nine-space matrix, captures 0.45/0.55/0.65 × 22 presentations |
| `cleaninv.sh <v> <fixture> <motions>` | Clean3D invariance |
| `runprobe.sh <section> <v…>` | The #104 review probe against `source-<v>`'s unit build |
| `cmp.ps1`, `classify.ps1`, `grid.ps1`, `trxlist.ps1` | Test-by-test comparison, class assignment, pass/fail grid, failure list |

```bash
# Bash, from ranking-midplane-exact; src-<v> trees as in Validation method
for v in base R M X RMX; do ./buildv.sh $v; done
for v in base R M X RMX; do powershell -NoProfile -ExecutionPolicy Bypass -File runfull.ps1 -Tag $v -Variant $v -ExactFull; done
for v in R M X RMX; do for p in unit.trx grasshopper.trx focused-exact.trx focused-rebuilt.trx 'full-*.trx'; do
  powershell -NoProfile -ExecutionPolicy Bypass -File cmp.ps1 -New results-$v -Base results-base -Pattern "$p"; done; done
for v in base R M X RMX; do powershell -NoProfile -ExecutionPolicy Bypass -File targeted.ps1 -Tag $v; ./matrix.sh $v
  powershell -NoProfile -ExecutionPolicy Bypass -File filtrun.ps1 -Tag $v -Label rigid -Filter "FullyQualifiedName~AcceptanceChain_RigidMotion_SameSpatialResultAfterInverseMotion"; done
./mkrsite.sh r-snaporder snaporder; FROM=RMX ./mkrsite.sh rmx-no-snaporder opporder guard dominant capdom lf union
```

## Remaining limits

- R as specified (all seven sites, ties by distance from the model centroid, farthest first) and M as specified (every
  congruent opposed pair, slab skins included) each lose rooms in place; this is the stop.
- Not tried, because each is outside the decisions: a different positional key (nearest first, plane offset first), a tie
  tolerance other than 1e-13 relative, a subset of R sites in production, the midplane for walls only (measured as an
  experiment only), a change to the Extend3D cover, and OD-4.
- RX5 (5-degree turn about a horizontal axis) gives 0 cells in every variant, as recorded for #104.
- X keeps #104's 20-degree wall/cap threshold and world Z axis.

## Next step

The owner decides between the options above. Until then nothing is re-pinned, no PR is open, and #93 stays open. If X
alone is chosen, open a draft PR into `sow/2026-Q4` with `SnappedPanel.cs`, `ExactCapOverlapTests.cs`, the 16 class (a)
re-pins in one commit and this record, then an independent review. Suggested setup for that review: Claude Opus, high
effort, a new session in Plan mode, read-only, because it checks a geometry gate change against a recorded harness.
