# Clean3D exact cap overlap (SAM_OCCT #93, OD-5, step X only)

PR record for the exact cap overlap step of [SAM_OCCT #93](https://github.com/SAM-BIM/SAM_OCCT/issues/93). Branch
`feature/93-exact-cap-overlap-q4` into `sow/2026-Q4`, from Q4 `623b7a2` (the #108 closeout). #93 stays open: ranking (OD-2),
the midplane survivor (OD-3) and OD-4 are not part of this PR. The first part,
[#104](https://github.com/SAM-BIM/SAM_OCCT/pull/104) (presentation-independent cap overlap gates), is recorded in
[Clean3D-Presentation-Independence-Q4.md](Clean3D-Presentation-Independence-Q4.md). The design and the owner decisions of
15 December 2026 (OD-2, OD-3 and OD-5 accepted, OD-4 deferred, managed NetTopologySuite approved) are in
`documentation/Clean3D-Ranking-Midplane-Exact-Q4.md` at evidence commit `5aaaac0` (branch
`claude/93-ranking-midplane-exact-q4`, not for merge); read it with `git show 5aaaac0:documentation/Clean3D-Ranking-Midplane-Exact-Q4.md`.

## Status

Draft [#111](https://github.com/SAM-BIM/SAM_OCCT/pull/111) targets `sow/2026-Q4`. Independent review of `c73862f`
found that an empty hole list of points became a solid footprint. Null and non-finite vertices could throw or be
discarded during repair. Four new hole cases failed on the original reader. In tested commit `9b3560c`,
`SnappedPanel.CapFootprint` rejects those inputs before repair. Finite, nonempty zero-area holes retain their previous
semantics. `ExactCapOverlapTests` adds the four cases and a non-finite outline case.

Release build passed with assembly conflict and analyzer warnings. Unit tests passed 1,882/1,882. Using the harness
below, build Unit with variant review111 and run `.\unitrun.ps1 review111 fixed`. For the rooms replay, stage all five
managed OCCT assemblies from that build together with the rebuilt bridge (70a1759b). Mixing only the new solver
with older dependencies failed assembly loading. With matched assemblies all Q4 replay lines matched, including
both tower orders, Home and duplicate-ID refusal (local perf/rooms-final.txt, excluding the native directory header).
Grasshopper, both full native suites and timings below refer to the earlier version. Check final hosted CI separately.

## Original implementation evidence

- Tested content SHA: `ee0ac1f` (code `469a1ca` plus the re-pin `ee0ac1f`). This record follows as a record-only commit.
- Local Release validation: no integration, Grasshopper, matrix or named-suite difference from Q4 on either ABI 5 bridge.
  The only unit changes are the 16 class (a) value shifts, re-pinned in one separate commit.
- The native baseline is unchanged (52 entries). The existing #93 motion failures stay open (see Validation).
- Cost: a cap gate call is 10-30 times slower on simple caps (about 85 µs instead of 4-9 µs per triple of gates on a
  rectangle pair) and 4-15 times faster on caps of 256 or more vertices. This adds 10-40 ms per Clean3D on the tested
  fixtures. End-to-end solve time changes by less than the run-to-run spread (see Performance).
- Rooms replay: Tower and Tilted Tower keep 31 closed rooms, 23 shared walls, 10 shared slabs, 21 rooms aligned at
  3.010 m and ten unchanged upper rooms; the refusals are unchanged. Output identical to Q4.

## Work completed

`SnappedPanel` (Clean3D Stage A) reads the three cap overlap gates (`OverlapsInPlane`, `InPlaneOverlapRatio`,
`InPlaneOverlapRatioVsSmaller`) from the exact intersection of the two projected footprints instead of #104's per-edge
frame boxes. The projection plane is #104's symmetric bisecting-normal plane through the midpoint of the plane origins.
Operands are put in a canonical order, so swapping a pair gives bit-identical results. The intersection is computed by
managed NetTopologySuite 2.6.0 (`OverlayNGRobust`), already shipped with SAM.

Unchanged: the wall path (`WallFootprintOverlap`, the box test on walls), the mixed-pair classification (`ReadsAsCaps`, both
normals within 20 degrees of horizontal), the 0.5 / 0.75 / 0.97 thresholds, the tolerance passed by the callers, ranking,
midplanes, snapping rounds, Extend3D, cap movement, storey alignment, public APIs and Grasshopper contracts. No native
change. #97 is untouched.

### Corrections to the evidence step `b0aa8da`

X was ported selectively from `b0aa8da` (not cherry-picked) and corrected in three places:

1. **No silent hole loss.** `b0aa8da` dropped a hole that gives no points (a boundary SAM does not segment), and repaired
   an invalid polygon with `GeometryFixer`, which can drop or merge holes. Now a hole that cannot be read makes the
   footprint unreadable (no overlap, so no snap), and an invalid polygon is rebuilt as the repaired outline minus the
   union of the repaired holes, so every part of a hole inside the outline is subtracted once. The reading is exposed as
   `internal CapFootprint(...)` with `CapFootprintReading` (`Valid`, `Repaired`, `Degenerate`, `UnreadableHole`) for tests.
2. **Overlap boolean.** `b0aa8da` required area > tolerance x half perimeter, summed over all pieces. At 30 degrees a
   touching segment came back from the overlay as a rounding sliver attached to a real strip and changed the decision.
   Now a pair overlaps when any connected polygonal piece has minimum width (NetTopologySuite `MinimumDiameter`) greater
   than the tolerance. For a rectangular piece w x l this is min(w, l) > tolerance, exactly #104's and the walls' box test,
   read in the piece's own frame.
3. **Touching and failures.** Lines and points from footprints that only touch are not pieces (`PolygonExtracter`, area >
   0). Any exception in projection, repair or overlay reads as no overlap.

### Decisions and assumptions

- The tolerance is the callers' unchanged `ToleranceDistance` (default `Tolerance.Distance` = 1e-6). The minimum-width
  rule is defensible because it reproduces the box test on every rectangle at every turn (11 test rows at 1e-6 and 0.01,
  0.999t / 1.001t, turns 0 / 30 / 45; these rows pass on Q4 too), ignores slivers on their own, and judges a thin L by its
  width rather than its arms.
- A refused footprint gives no overlap, as a degenerate one already did on Q4. This can only prevent a snap.
- No fast path was added. The slowdown is explained (see Performance) and is within run-to-run spread end to end; a
  convexity or envelope short-circuit would add unvalidated code paths. Recommended as a follow-up only if Clean3D time
  matters.

## Files changed

| File | Change |
| --- | --- |
| `SAM_OCCT/SAM.Geometry.OCCT.Solver/Classes/SnappedPanel.cs` | Exact cap overlap, hole handling, width rule |
| `Testing/SAM.OCCT.UnitTests/ExactCapOverlapTests.cs` | New: 144 tests |
| `Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj` | NetTopologySuite reference (from `..\..\..\SAM\build`) |
| `Testing/SAM.OCCT.UnitTests/InPlaneCapFrameTests.cs` | Re-pin of 16 #104 expectations (commit `ee0ac1f`) |
| `documentation/Clean3D-Exact-Cap-Overlap-Q4.md` | This record |

## Tests

`ExactCapOverlapTests` covers: concave (L notch) and holed caps, a cap only over a hole, a 0.01 m slot void and a strip
over it, overlapping holes (SAM unions them itself; also covered directly on `CapFootprint`), a hole sharing an edge with
the outline, an unreadable hole (nested Face2D hole), a self-crossing outline, disconnected overlap (U and bar), a real
piece plus a long sliver, a sliver alone, overlap touching along a line, shared edges and corners, the rectangle
tolerance rows, a thin L, equal and opposite tilts (5 and 25 degrees), triangles in both operand orders, every loop start
and winding, offsets of 1e4 and 1e6 m, the F1 chamfer, opposed slab skins, a wall pair, and direct `CapFootprint` cases
(valid, hole outside or reaching outside, overlapping or self-crossing holes, zero-area holes, degenerate outlines,
holes covering the outline). Every gate is asserted bit-equal in both operand orders over seven presentations.

Downstream `Snap` coverage of the threshold crossing that #104's F1 left at 0.307520642: elongated caps overlapping 51 %
snap and become coplanar for a short off-axis edge of 0, 0.9e-6 and 1.1e-6 m at turns 0 and 30 in both list orders; the
same caps at 49 % do not move.

Test-first: the final public test file (132 cases, excluding the 13 `CapFootprint` cases that need the new internal API)
ran on Q4 production: 85 fail, 47 pass.

### Re-pin (class (a), commit `ee0ac1f`)

Before the re-pin X failed exactly 16 unit tests; every actual value was checked against analytical geometry:

- 14 triangle cases in `InPlaneCapFrameTests`: #104's boxes read 0.384; the exact overlap of the two right triangles
  (legs 6 and the 3.2-shifted copy) is 3.2^2/2 = 5.12 over 18, 0.284444. Actual 0.28444444... in all 14.
- 2 chamfer rows (short edge 1.1e-6 at 0 and 30 degrees): #104 read 0.307520642 (F1); the exact overlap is the 0.51
  rectangle less a 1.1e-6 x 5.5e-7 corner triangle, 0.51 - 3.025e-13 / 40 = 0.51 - 7.6e-15. Actual 0.50999999999999224 and
  0.50999999999999246. Re-pinned to 0.51 at the file's existing precision.

Test names are kept. No other expectation changed.

## Validation (local, machine-local evidence)

Windows, Release, isolated assemblies, both ABI 5 bridges: exact `c993df64769c2125...` and rebuilt `70a1759bd7724834...`.
SAM `4a43dc41` and SAM_Solver `fd63b467` (unchanged dependencies). No native change between `57b5c69` and `623b7a2`.

| Suite | Q4 `623b7a2` | X `ee0ac1f` |
| --- | --- | --- |
| Unit | 1,733 / 1,733 | 1,877 / 1,877 (1,861 before re-pin) |
| Grasshopper | 68 / 68 | 68 / 68, no difference |
| Focused native, each bridge | 254 pass / 8 fail | identical |
| Full native, each bridge | 731: 679 / 45 failed / 7 not run | identical, raw messages identical |
| `Compare-NativeBaseline.ps1`, each bridge | MATCHES BASELINE | MATCHES BASELINE |
| Exact vs rebuilt bridge | 0 differences | 0 differences |
| #110 motion, default route | 30 / 30 | 30 / 30 |
| #110 motion, managed route | 9 pass / 21 fail (open #93) | identical |
| #110 machine-local model | 5 not run | identical |
| Nine-space `AcceptanceChain_RigidMotion` | 0 / 10 (open #93: East1, North0 volume) | identical |
| Nine-space, other | 25 / 25 | 25 / 25 |
| Nine-space matrix, 3 captures x 22 presentations | 9 / 9 in place | byte-identical |
| #96 `Extend3DRepresentationInvariance` | 9 / 9 | 9 / 9 |
| #108 `RoomAlignment` / `SharedVertex` | 35 / 35, 8 / 8 | identical |
| `DeclaredPanelRecoveryTests` | 70 / 70 | 70 / 70 |
| Benchmark1500 guard | pass | pass |

The existing #93 motion failures (21 managed-route #110 cases and 10 nine-space rigid-motion cases) are unchanged in count
and message. X neither fixes nor worsens them.

### Gate traces

An instrumented copy of each build logged every gate call of Clean3D. Call sequence, decisions, clean records and clean
geometry are identical on whole-level-towers, whole-level-tilted, two-level-tilted, whole-level-flat,
tilted-two-spaces, three-spaces and Revit-home-panels.

Face3D-home: the clean output panels are identical (JSON identical apart from per-run GUIDs, as Q4 against itself). The
gate differences are all explained by the rule:

- 11 cap pairs change `OverlapsInPlane` from true to false: their boxes overlap, their polygons do not. Q4 then read their
  ratios at 0.05-0.19, below every threshold, so no move depended on them.
- One new sliver pair (21 / 45) with ratio 2.9e-8.
- Pair 109 / 45: panel 45 is an L-shaped roof (4.635 m2) lying inside floor 109 (5.038 m2 rectangle) on the same plane at
  z = 3. The ratio changes from 0.99999959 (box) to 0.92001 (exact). The Clean3D record changes from
  `OpposedCollapsed 109 -> 45 0` to `SnappedToBacker 109 -> 45 0`; distance 0, geometry unchanged.

### Rooms replay

`geo.sh <tag> rooms` replays the #108 selector inputs through `RoomWorkflow` in original and reversed panel order. The
Storey request is the Room-Alignment-Q4 example. The output on X is byte-identical to Q4.

| Input | Result on Q4 and X |
| --- | --- |
| Tower, both orders | RoomSkins, 31 rooms, 31 closed, 23 shared walls, 10 internal slabs, 217 panels, 9712.82215 m3. Storey: Aligned, 21 rooms at 0 / 3.010 m, the 10 upper rooms unchanged, +29.61293 m3, maximum movement 0.362691 m |
| Tilted Tower, both orders | The same counts, 9712.82228 m3. Storey: Aligned, 21 at 3.010 m, 10 upper unchanged, +29.61286 m3 |
| Generic L-shape pitched roof | 3 closed rooms, 4 shared walls. Storey request refused (Skipped alignment) |
| Generic narrow shaft (void) | 3 closed rooms, 2 shared walls. Storey request refused |
| Generic split levels | 2 closed rooms, 1 shared wall. Storey request refused |
| Face3D-home | Standard, 20 closed rooms, 33 shared walls, 14 internal slabs, 117 panels, 601.30151 m3 |
| Duplicate panel ID | Refused: "Missing or duplicate panel ID ..." |

None of the selector inputs has apertures. Openings are covered by the unchanged native and Grasshopper suites.

## Performance (local, machine-local evidence)

#104's tested `SnappedPanel` is production-identical to Q4 `8fe4211`, so Q4 stands for #104.

Release builds, warmed in-process, Q4 and X run alternately (Q4, X, Q4, X) on one laptop under normal load. The same
build varied by up to 2x between passes, so compare the order of magnitude, not single digits.

### Gate micro-benchmark

`perf gates`: synthetic pairs; every pair runs `OverlapsInPlane`, `InPlaneOverlapRatio` and
`InPlaneOverlapRatioVsSmaller` (one triple) in both operand orders; 15 rounds. Median µs per triple, pass 1 / pass 2.

| Population (pairs) | Q4 (= #104) | X |
| --- | ---: | ---: |
| Rectangles, any turn, within 10 km, a fifth turned to each other (3,000) | 4.4 / 8.9 | 84.9 / 88.6 |
| Opposed slab skins (500) | 3.8 / 8.2 | 122.5 / 119.8 |
| L over U (200) | 10.4 / 19.6 | 154.8 / 151.1 |
| Holed cap over a rectangle (200) | 4.1 / 6.7 | 141.4 / 236.6 |
| 50-point stars (200) | 108 / 154 | 1,590 / 1,618 |
| Circles, 16 points (20) | 18.6 / 41.2 | 73.2 / 135.8 |
| Circles, 64 points (20) | 138 / 314 | 251 / 248 |
| Circles, 256 points (20) | 1,171 / 2,601 | 386 / 611 |
| Circles, 1,024 points (20) | 22,022 / 32,158 | 2,045 / 2,071 |
| Walls, unchanged path (500) | 5.1 / 5.6 | 4.8 / 5.1 |

Decisions per pair (from the harness `perf/gates-*-final.csv`, machine-local):

- Aligned rectangles (2,400) and slabs (500): ratios agree to 5e-13, with no decision change.
- Changes appear only where the boxes and the polygons differ: rectangles turned to each other (3 at 0.5 and 14 at 0.75 of
  600), L over U (138 at 0.5, 26 at 0.75), stars (33 / 38), circles (1 at 0.75 each), and holed caps (15 / 19, plus one
  at 0.97). In that last pair #104 read 0.9715 because its boxes ignore the 1 m2 hole; X reads 0.8715.
- `OverlapsInPlane` decisions are unchanged in every population.
- Cap ratios are bit-identical in both operand orders on both builds. The wall ratio is order-dependent in 193 of 500
  pairs, identically on Q4 and X (unchanged path).

Where the time goes (`perf-parts`, NetTopologySuite steps for one rectangle pair, median µs): overlay 10.3
(`OverlayNGRobust`; floating `OverlayNG` 10.2), `IsValid` on both footprints 7.0, polygon creation 0.2, areas 0.2, piece
extraction 0.1, `MinimumDiameter` 0.8. A triple runs the overlay three times and validity six times; each gate reads the
overlap on its own, as on #104. On many-vertex caps the overlay (O(n log n)) beats #104's per-edge boxes (O(n²)).

### Gate calls and in-gate time per run (instrumented copies, one pass)

| Run | Gate calls on Q4 (cap / wall) | Time in gates, Q4 → X |
| --- | --- | ---: |
| whole-level-towers Clean3D | overlaps 517 / 178, ratio 90 / 52 | 6.0 → 44.6 ms |
| whole-level-towers Solve3D, forced | | 6.9 → 29.8 ms |
| whole-level-towers Solve3D, default | ratio 260 | 0.9 → 9.0 ms |
| whole-level-tilted Clean3D | | 2.0 → 11.9 ms |
| two-level-tilted Clean3D | | 10.3 → 19.5 ms |
| two-level-tilted Solve3D, forced | | 34.9 → 46.7 ms |
| Face3D-home Clean3D | | 2.5 → 16.5 ms |
| Benchmark1500 AutoTune3D | ratio 2,250 | 9.8 → 32 ms |

### End to end

`perf e2e`: 2 warm-up and 7 timed runs per case and pass. The result string (clean panel, panel or cell count) is
identical on every run of both builds. Median ms, pass 1 / pass 2.

| Case | Q4 (= #104) | X |
| --- | ---: | ---: |
| whole-level-towers Clean3D | 221 / 310 | 321 / 299 |
| whole-level-towers Solve3D, forced | 8,766 / 9,600 | 9,627 / 9,419 |
| whole-level-towers Solve3D, default | 502 / 550 | 542 / 244 |
| whole-level-tilted Clean3D | 112 / 125 | 135 / 61 |
| whole-level-tilted Solve3D, forced | 3,898 / 4,086 | 4,312 / 3,922 |
| two-level-tilted Clean3D | 297 / 324 | 327 / 322 |
| two-level-tilted Solve3D, forced | 18,367 / 19,325 | 19,287 / 18,968 |
| Face3D-home Clean3D | 70 / 74 | 88 / 85 |
| Face3D-home Solve3D, forced | 2,729 / 2,537 | 2,705 / 2,576 |
| Benchmark1500 AutoTune3D | 4,168 / 4,180 | 4,373 / 4,070 |

Interquartile and min-max spreads are in the harness `perf/e2e-final.txt` (machine-local). Apart from Face3D-home Clean3D,
every X median is within 8 % of the nearer Q4 median, while Q4 itself moved by 5-40 % between its two passes (most on
the short Clean3D runs). On Face3D-home Clean3D the added in-gate time (about 14 ms) is a visible 15-25 % of a 70 ms
run. By the instrumented in-gate time, solve runs change by less than 1 %.

### Assessment

The per-call slowdown is material (10-30 times on simple caps). It comes from the exact overlay and the validity check,
not from an unexpected path. In absolute terms it adds 10-40 ms per Clean3D on the tested fixtures and is not visible
end to end. No fast path was added, to keep the change bounded. If Clean3D time matters, the semantics-preserving
options are:

- read the overlap once per pair for all three gates, which needs care because the faces are mutable;
- return "no overlap" when the footprint envelopes are disjoint;
- skip `IsValid` for a hole-free, strictly convex ring.

## Commands

Harness (machine-local, not committed): `.work-occt-93-20261214/exact-cap-x/` beside the repositories. It needs the Q4
review inputs in `.review-occt-q4-release-20261213` (saved dependency builds, bridges, resources, module-audit hook) and,
for the rooms replay, the selector inputs in `.gh9-home-check/SAM-Selector-105/inputs`. Copy these to reproduce
elsewhere.

```powershell
# builds: source-q4 (623b7a2) and source-X (worktree at ee0ac1f)
.\build.ps1 -Src <worktree> -Variant X -Suites Unit,Grasshopper,Integration
# unit, Grasshopper, focused (both bridges), five native shards on each bridge
.\runfull.ps1 -Tag X -Variant X -ExactFull
.\cmpbase.ps1 -Tag X -Prefix full
.\cmpbase.ps1 -Tag X -Prefix fullexact
.\unitrun.ps1 -Variant X -Label exactcap -Filter "FullyQualifiedName~ExactCapOverlapTests"
```

```bash
./matrix.sh X                                   # nine-space matrix
./geo.sh X perf gates "$PWD/perf/gates-X-final.csv" 15
./geo.sh X perf e2e "$PWD/runtime/q4-rebuilt/Fixtures" 7
./geo.sh X rooms "<selector inputs>" "$PWD/runtime/q4-rebuilt/Fixtures"
```

Hosted CI: see the PR checks and description for the final head.

## Dependency and bridge hashes (SHA-256, first 16 hex)

| File | Hash |
| --- | --- |
| NetTopologySuite.dll (2.6.0, assembly 2.0.0.0) | `55288513bdd9a834` |
| SAM.Core.dll | `925c869f0120ad05` |
| SAM.Geometry.dll | `58219a66524125a8` |
| SAM.Analytical.dll | `88a1d56f7a1a1bb2` |
| SAM.Analytical.Solver.dll | `8b2576657588922e` |
| SAM.Geometry.Solver.dll | `2b3e23834459d5f4` |
| Bridge, exact | `c993df64769c2125` |
| Bridge, rebuilt | `70a1759bd7724834` |
| SAM.Geometry.OCCT.Solver.dll, Q4 | `7c1827c539f89e9f` |
| SAM.Geometry.OCCT.Solver.dll, X | `7dcd2142972c1902` |

## Limitations and risks

- Per-call cost (see Performance); a model with many simple cap pairs spends more time in Clean3D.
- A refused footprint (unreadable hole, degenerate outline, overlay failure) reads as no overlap with no diagnostic.
- SAM cannot represent a circular (Circle3D) hole as a Face3D hole; such a hole is never reached here.
- The 20 degree cap classification and the world Z reference stay hard-coded, as on #104.
- The width rule passes a thin L-shaped piece even when both arms are narrower than the tolerance, as the box test did.
- The Face3D-home Clean3D record label for pair 109 / 45 changes (geometry unchanged); a consumer reading record kinds
  would see it.
- The open #93 motion failures above remain.

## Next step

Verify final hosted checks and review the malformed-input fix before owner approval. Ranking (OD-2) and midplane (OD-3) remain separate #93 steps. OD-4 stays deferred.

Generated by Michal Dengusiak and CodeClaude
