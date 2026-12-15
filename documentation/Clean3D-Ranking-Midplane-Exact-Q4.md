# Clean3D deterministic ranking, midplane survivor and exact cap overlap (SAM_OCCT #93, OD-2, OD-3, OD-5)

PR record for the second part of [SAM_OCCT #93](https://github.com/SAM-BIM/SAM_OCCT/issues/93). Branch
`claude/93-ranking-midplane-exact-q4` into `sow/2026-Q4`, from Q4 `57b5c69` (the #104 closeout, after merge `00d30635`).
The first part, [#104](https://github.com/SAM-BIM/SAM_OCCT/pull/104) (presentation-independent cap overlap gates, OD-1),
is recorded in [Clean3D-Presentation-Independence-Q4.md](Clean3D-Presentation-Independence-Q4.md). #93 stays open.

## Status

In progress: draft, not for merge without the owner's approval.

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
