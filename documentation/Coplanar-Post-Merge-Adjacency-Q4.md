# Coplanar post-merge restricted to room cell sets (SAM_OCCT #95)

Draft PR record for [SAM_OCCT #95](https://github.com/SAM-BIM/SAM_OCCT/issues/95), branch
`fix/95-coplanar-post-merge-adjacency`, into `sow/2026-Q4`. The base is Q4 `596cbffdc8e8ec6a56e438be542a79d61c97cb40`
(the #100 closeout; merge `7ff52150`). SAM, SAM_Solver, SAM_Deploy, the native bridge and its ABI are not changed.

## Status

Ready for review (owner decisions accepted 2026-12-14; merge needs separate owner approval). The tested content SHA is `0ccce8400e952a8ae0261515197a5867933f0c10`. It adds the OD-6
correction (the Revit-home-panels workflow A regression) to the earlier tested `01b609e`. Later documentation-only commits update this record,
and the PR description names the final head. Hosted CI runs only the managed tests (#92).

## What remained of #95 on the Q4 base

The base scan ran the independent review's `audit/Program.cs` (unchanged) over the three committed tilted/flat
fixtures, Face3D-home and the synthetic three-room model, × {none, T, Tz, R1, R45, R90}, on the #100 build (`055145d`,
rebuilt bridge).

- **Raw route: already fixed by #99.** #99 removed the raw post-merge (`TryRawResolve` keeps the decoded per-room
  faces). On the base, every raw-adopted case has 0 strictly contained faces and 0 cross-room caps. Panel counts no
  longer depend on position: whole-level-flat 152, whole-level-tilted 152, two-level-tilted 290 in all six motions.
  The synthetic model (raw route) is clean in all motions, and with one construction per room every piece carries its
  own room's construction and panel type.
- **Managed route: still open.** `ResolveStage` still merged the resolved faces with one global kernel call
  (`MergeCoplanarFace3Ds`), guarded only for lost cells (`PostMergeGuard`) and, since #99, for room ownership when
  every decoded room is closed. Instrumented runs of Face3D-home (managed: the raw route finds an input partition
  inside a raw cell) showed that in every presentation every decoded room is closed and **every** merge group the
  kernel forms combines faces of different rooms (4/4 as stored, 4/4 reversed, 15/15 T, 3/3 Tz, 5/5 R1, 11/11 R45,
  2/2 R90). The #99 rule kept the decoded faces only when that cross-room merge happened to be watertight (as stored,
  R1). Otherwise it adopted it. SewV2 and GapFill then patched the gaps the merge had opened, and the consolidation
  rebuild re-imprinted them.

| Face3D-home (managed) | none | none+rev | T | Tz | R1 | R45 | R90 |
|---|---|---|---|---|---|---|---|
| Base rooms / Air panels | 20 / 0 | 20 / 1 | 20 / 1 | 20 / 2 | 20 / 0 | **25 / 22** | 20 / 1 |
| Base non-Air faces | 160 | 161 | 160 | 159 | 164 | 163 | 155 |
| Base measured free edges | 0 | **21** | 16 | 19 | 5 | 7 (8) | 4 |
| Base coplanar overlaps | 0 | 0 | 0 | 0 | 0 | 0 | **1 contained + 12 partial** |
| Candidate rooms / Air panels | 20 / 0 | 20 / 0 | 20 / 0 | 20 / 0 | 20 / 0 | 20 / 0 | 20 / 0 |
| Candidate non-Air faces | 160 | 161 | 160 | 160 | 164 | 160 | 160 |
| Candidate measured free edges | 0 | **7** | 12 | 10 | 5 | 7 | 4 |
| Candidate coplanar overlaps | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

Every room is closed at 1 mm in every cell of both rows, and the direct rebuild matches 20/20 on the candidate (base
R45: 18/20). The 161 and 164 face counts come from the kernel's own split in those presentations, before any merge.

**The remaining free edges are a property of the measurement, not of the rooms.** The published faces of the reversed
solve (20 closed rooms) measure anywhere from 0 to 29 free edges depending only on the order they are given to the
native validator: published 7, reversed 10, x-sweeps 8 and 14, y-sweeps 10 and 29, z-sweep 17, area-descending 0.
T, Tz and R45 behave the same way (0 to 39). The existing #99 reorder (two x-sweeps) closes the as-stored order only.
Adding more sweep orders until one measures zero would hide this without fixing it, so this PR does not do that. An
order-independent measure (for example per closed room) is listed as an owner decision.

## Change

- **`PostMergeGuard.RestrictToCellSets` (new, public).** It reads each pre-merge face's room key from the decode's
  flat ordinals (`TryCellSetKeys`): the owner cell of that face's block of the flatten, plus the sorted set of cells
  the face bounds. A face the complex does not address gets a key of its own. Merge groups whose faces have different
  keys (`CrossCellSetGroups`) are reverted in place with the existing `RevertGroups`. When a reverted face also feeds a
  kept face, every group is reverted. Groups within one room are kept exactly as the kernel produced them.
  No native call is added.
- **`ResolveStage.Resolve`.** When every decoded room is closed, it runs the restriction before the cell guard. The
  restricted hop replaces the kernel history in the provenance composition (`TryComposePostMerge` gains an optional
  `restrictedHop`). If the restriction reverted every group, the decoded faces are kept unchanged and take the
  existing closed-room route (#99 reorder, no SewV2 or GapFill). When the lineage is missing, nothing is restricted
  and a `CoplanarMergeOwnershipUnverified` Warning says so.
  - **Not restricted: a decode with open rooms.** Its gaps are repaired from the merged faces, and a cross-room merge
    can be what lets that repair close. Restricting it on Revit-home-panels left 9 instead of 4 naked edges.
  - **Unchanged: a kernel merge that combined nothing.** It keeps its previous route and face order.
- **Closed-room retain rule.** With every decoded room closed, a remaining (same-room) merge is adopted only if it
  preserves every room boundary **and** leaves no free edge. Before, a merge that broke ownership was adopted whenever
  it was not watertight. Same-room merges still break edge conformity with the neighbouring rooms. Forced-managed
  whole-level-tilted showed the effect: 10 kept groups opened 46 free edges, GapFill fan-patched them, and the
  rebuild decoded 24 cells with 11 Air panels.
- **Closed rooms with retained faces (`Panel3DSnapSolver.FinalizeAndValidate`).** When the closed decoded rooms are
  kept, only RetainDropped input faces are appended, the consolidation rebuild is rejected, and the appended decode
  has fewer cells than the closed decode, the closed decode is reported, with a Warning. The raw route already does
  this for its retained faces. Forced-managed two-level-tilted at R45 had published 0 cells this way, because
  rebuild acceptance compares against the appended decode. This gap was already present on the #99 retain route;
  this PR sends more cases down that route.
- **Coverage-off sew screen (`OcctCellComplexBuilder.SewBuildNeedsValidation`, OD-6).** Workflow A rebuilds the
  solved faces with a sewn build and coverage checking off. On Revit-home-panels it kept the 4 western rooms
  (84.163 of 158.222 m³) and reported `SAM_OCCT_SEW_SUCCESS`. The #94 screen sends a coverage-off sew build to the
  validated adoption only for an inverted cell or interior face area. Here the interior area was 0: the 16 faces of the
  3 dropped rooms (126.577 m²) were whole faces outside every cell (`Unused`). The screen now also escalates on
  unused face area, which the validated adoption already treats as suspect (`OcctUnderSplitGuard.IsSuspect`). The
  existing direct fallback (`SAM_OCCT_BUILD_FALLBACK_DIRECT`) then returns all 7 rooms. The new trigger is skipped
  on the solver's managed-conditioning decodes (`SkipTighterPartitionSew`, set only by `ResolveStage` and
  `FinalizeAndValidate`). This is the same split between independent rebuilds and managed conditioning that the
  tighter partition retry already uses. Without it, AutoTune's GappyRoom baseline decode, whose floor and ceiling
  duplicates bound no cell, was replaced by a 3-cell direct refinement. AutoTune then rejected its 48 m³ round as a
  cell regression (two AutoTune tests failed at `12d9a78`). Options, public defaults, tolerances and the
  inverted-cell and interior checks are unchanged.
- **Diagnostics.** The new `DiagnosticCode.CoplanarMergeRestricted` (Info, Standard detail) is appended at the end,
  so existing values are unchanged. It reports the reverted and kept group counts.

Public signatures, tolerances and the ABI are unchanged; the additions are new members and an optional parameter on
an internal method. Grasshopper is not touched.

### Partition-copy attribution (the issue's C3)

No change is needed. #99 already attributes by positive planar overlap and the decoded room side
(`RefineRawSources`, `RefineRebuiltSources`). With one construction per room and an aperture on each wall region,
the synthetic model shows 0 wrong constructions, 0 wrong panel types, 0 wrong sources and 0 orphaned apertures on
both routes. That holds in all motions including a rigid 34° rotation about y (`Ry34-rigid`), on the base and on the
candidate. The audit's `Ry34` (12 wrong constructions on the base raw route) uses `Transform3D.GetRotation` about
the y axis, which does not preserve volume (183 → 68.553 m³). It is a motion artefact, not an attribution defect.

## Tests

- **Unit** (`CoplanarMergeRestrictionTests`, 18 cases): partition copy and envelope strip get different keys; same
  room and cell set share a key; faces the decode does not address get their own key; out-of-range, repeated and
  misaligned ordinals mean no lineage; negative ordinals are skipped. The tests also cover cross-room selection
  (partition plus envelope, floors of two rooms), the in-place revert in first-appearance order with a hop that
  covers every ordinal exactly once, keeping same-room groups, the no-history and misaligned cases, the all-revert
  fallback, `TryComposePostMerge` with the restricted hop, and the appended enum value.
- **Unit, OD-6** (`SewInvalidCellGuardTests`, 4 cases):
  - a sew build that drops a separate room escalates;
  - the validated adoption of it returns both rooms via the direct fallback;
  - a free-standing unused face escalates but keeps the sew build (`SAM_OCCT_SEW_UNUSED_FACES` Info);
  - a managed-conditioning decode screens interior faces only.
- **Native integration, OD-6** (`CoplanarPostMergeAdjacencyIntegrationTests.Solve3D_RevitHomePanelsWorkflowA_RebuildsEverySolvedRoom`).
  Workflow A's coverage-off AdjacencyCluster of the solved Revit-home-panels faces must return 7 spaces and 7 closed
  cells. Each solver room must match one rebuilt cell (centre within 0.01 m, volume within 0.1 %), and the total
  volume must agree within 0.1 %. Before the fix (`01b609e`) the rebuild gave 4 spaces and 84.163 m³.
- **Native integration** (`CoplanarPostMergeAdjacencyIntegrationTests`, 7 cases): Face3D-home as stored, reversed,
  T, Tz, R45 and R90 keep 20 closed rooms with no Air panel, report `CoplanarMergeRestricted`, and publish no
  coplanar overlap other than opposed room-side copies. As stored, they keep 160 non-Air faces and 0 measured free
  edges. On the base build, 5 of the 6 presentation cases fail on geometry (Air panels; 25 cells at R45). The as-stored
  cases fail only on the new diagnostic wording.
- **Changed tests** (owner decision OD-3). Each pinned a route the restriction removes; none loosens a geometry check.
  - `PostMergeGuardIntegrationTests.Solve3D_TwoLevelTilted_ReportsEveryMergeRevertInDiagnostics` (bucket 0) now also
    accepts `CoplanarMergeRestricted`. The cross-room groups are reverted before the cell guard runs, so the guard
    has nothing left to revert. Both north rooms are still kept (its sibling test passes).
  - `AperturePreservationIntegrationTests.Solve3D_OpposedPartitionCopies_…(managed, rotated)` asserted
    "Consolidation rebuild adopted", a step that ran only because the adopted cross-room merge needed a gap patch.
    It now asserts `CoplanarMergeRestricted`. All construction, aperture and ownership checks are unchanged and pass.
  - `CreateSpacesIntegrationTests.Spaces_AdjacencyClusterHomeManagedPath_RefusesWithDiagnostics` is renamed
    `…_CreatesSpacesNowThatTheRoomsClose`. The forced-managed AdjacencyCluster-home solve was degraded (18 cells,
    9 naked edges, 13 Air) because of the cross-room merge. It now keeps 18 closed rooms with 0 naked edges, the same
    result as the default route: direct and sewn rebuilds 18/18, no overlaps. The closure-gate rule itself stays
    pinned by `CreateSpacesTests.ShouldRefuseSpaces_*`. No end-to-end refusal fixture remains (OD-3).

## Validation

### OD-6 correction at `0ccce8400e952a8ae0261515197a5867933f0c10`

Runs use the same references, APPDATA isolation and module-audit hook as below. Loaded bridges: rebuilt
`70a1759b…63e8f` and exact `c993df64…0c97c0d`. `SAM.Geometry.OCCT.dll` is
`b6a685cea003299a69ed16a126e9c374eee758b122ddcaa454cf3076e0bdbcaf`; the solver assemblies are unchanged in source
and differ only by version stamp. Evidence is in `results-0ccce84/`, `cmp-01b609e-0ccce84.txt` and
`timing-0ccce84.txt`.

- **Before the fix (`01b609e`, both bridges):** workflow A gives 4 spaces and 84.163 m³ with `SAM_OCCT_SEW_SUCCESS`.
  Its coverage is 39 faces covered and 16 unused, 126.577 m² unused, interior 0.
- **After the fix (both bridges):** workflow A gives 7 spaces and 7 cells, 158.222 m³. The cells match the 7 solver
  rooms by centre and volume, all 55 faces are covered, and the build reports `SAM_OCCT_BUILD_FALLBACK_DIRECT`. All
  9 face orders tested give 7.
- **Unit** 1,508/1,508. **Grasshopper** 43/43.
- **Focused native** (250 cases, now including Revit-home-panels parity): 242 passed and 8 inherited failures on each
  bridge, with identical identities.
- **Full native** (rebuilt bridge): 560 cases, 538 passed, 20 failed (all inherited), 2 skipped.
  - Against `01b609e`, 558 are identical in outcome and message. Revit-home-panels parity goes Failed → Passed, and
    the new OD-6 case passes.
  - Against saved Q4, 515 are identical. The one outcome change is AdjacencyCluster-home parity, Failed → Passed.
  - The intermediate `12d9a78` (unscoped screen) broke two AutoTune GappyRoom tests; `0ccce84` fixes them.
- **Audit** (both bridges), unchanged:
  - Face3D-home: 20 rooms, 160 faces, 0 free edges;
  - reversed: 20 rooms, 161 faces, 0 Air, 7 free edges;
  - Tz 22/22, R90 44/44, and 0.21 m 22/22.
- **Coverage-off runtime** (median of 5 rebuilds of the solved output, `01b609e` → `0ccce84`):

  | Fixture | Before (ms) | After (ms) | Change |
  |---|---|---|---|
  | Revit-home-panels | 162 | 331 | now 7 rooms instead of 4 |
  | Face3D-home | 1488 | 1518 | |
  | AdjacencyCluster-home | 1135 | 1168 | |
  | three-spaces | 40 | 92 | |
  | tilted-two-spaces | 29 | 73 | |
  | whole-level-flat | 221 | 337 | |
  | whole-level-tilted | 249 | 387 | |
  | two-level-tilted | 497 | 786 | |
  | whole-level-towers | 225 | 561 | |

  Cell counts and volumes are unchanged on the 8 other fixtures. Outputs with legitimately unused faces (eaves,
  shading) now also run the validated check, keep the sew build, and gain a `SAM_OCCT_SEW_UNUSED_FACES` Info
  (OD-7).

### Earlier validation at `01b609e`

All runs are local Release builds of `01b609e8f2879bf37dd1b44b3fd6bb6540e2c755`, against the saved SAM `4a43dc41` and SAM_Solver
`fd63b467` references, with APPDATA redirected (`%APPDATA%\SAM` untouched). Loaded native bridges, checked by the
module-audit hook: rebuilt `70a1759bd77248348b6f20030da47a73679854584fc701f2c387c7d169863e8f` and exact (PR #99)
`c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d`. Changed managed assemblies (rebuilt stage):
`SAM.Geometry.OCCT.Solver.dll` `f50702d9add5c90877289ddd65573b3bb6257a82b9fbdafcb77066160072653e`,
`SAM.Geometry.OCCT.dll` `13165b026813064b18333c8feae17c012f521a9300b085cf239d4207ef25ba7f`,
`SAM.Analytical.OCCT.Solver.dll` `1b351b8026e05f3afcbf814edb0b950f060f1327ae759fb5c381b7e7f72e1b9c`.

- **Unit:** 1,504/1,504 passed (1,486 on Q4 plus the 18 new cases).
- **Grasshopper**, including the native-gated `CreateShells` cases: 43/43 passed.
- **Focused native** (248 cases: the #94/#99/#100 focus set, `CoplanarPostMergeAdjacency*`, `PostMergeGuardIntegrationTests`,
  `GoldenMasterIntegrationTests`, `CreateSpacesIntegrationTests`, `DeterminismIntegrationTests`): 240 passed and 8 failed
  on **each** bridge, with identical identities. All 8 are inherited golden-master or space failures.
- **Full native** (rebuilt bridge, the review's five shard filters): 559 cases, 536 passed, 21 failed, 2 skipped.
  - **Against the review's c13c55e run:** 528 shared identities have the same outcome and message.
    - Two inherited failures have a changed message, both improvements:
      - `Extend3DPlaneTarget…AdjacencyClusterHome_PlaneTargetCutsNaked`: expected 4 naked edges; was 9, now 0.
      - whole-level-flat 0.21 golden: face count 236 → 259 against an expected 219.
    - Two outcomes changed:
      - `WorkflowParity` AdjacencyCluster-home: Failed → **Passed**.
      - `WorkflowParity` Revit-home-panels: Passed → **Failed** (OD-6).
    - The other identity differences are the 7 new cases, the renamed AdjacencyCluster-home spaces test, and #100's new
      or renamed tests that the c13c55e run predates. All of them pass.
  - **Against the saved Q4 baseline:** 514 identical; the message changes are the five recorded for #99 plus the two
    above. The 21 failures are the 21 inherited ones, with AdjacencyCluster-home parity swapped for Revit-home-panels
    parity.
  - **Skips:** the unset large-panel fixture, and the native-missing test with native present.
- **Independent geometry audit** (the review's `audit/Program.cs`, unchanged), identical on both bridges:
  - as-stored Face3D-home: 20 rooms, 160 non-Air faces, 0 measured free edges; direct and sewn rebuilds 20/20;
  - reversed: 20 rooms, 161 non-Air faces, **0 Air (was 1), 7 free edges (was 21)**; the sewn rebuild is 20/20 with
    coverage off and on;
  - translated whole-level-tilted (Tz, raw, sewn): 22/22; rotated two-level-tilted (R90, raw, sewn): 44/44;
  - whole-level-tilted 0.21 m (managed): 22 rooms, 0 free edges, sewn 22/22 with coverage off and on.
- **#95 scan** (5 fixtures × 6 motions plus `Ry34-rigid`, default and forced-managed): every raw row and every
  synthetic row is unchanged from the base. Managed rows: Face3D-home as in the table above. whole-level-flat 259
  faces and 0 Air in every motion (base 231–268, up to 2 Air). whole-level-tilted Tz 23 → 22 rooms and 9 → 0 Air;
  R45 14 → 0 free edges. two-level-tilted: 0 Air everywhere (base 1–5); R90 28 → 0 free edges; R45 as in OD-4.

The base for every before/after figure is the #100 build (`055145d`, the same tree as `7ff52150`).

Commands and evidence: `SAM-BIM/.work-occt-95-20261214/` (machine-local):

- `results-01b609e/`: TRX files, logs, module lists, `comparison.csv` and the audit JSONL;
- `scan-base/` and `scan-01b609e/`, with `scansum-*.txt`: the fixture × motion scans;
- `results/`: the base runs of the new tests (`base-new-integration.*`) and the investigation runs;
- `probe/`: the diagnostics and face-order probe.

## Owner decisions

All seven are accepted. OD-1 to OD-6 were accepted by the owner on 14 December 2026: "Accept OD-1 to OD-6, mark
ready". For OD-2 this is the recommended option (a): accept and record. OD-7 was accepted separately on the same day.

- **OD-1. Accept the managed post-merge behaviour change.** A managed solve no longer merges faces of different
  rooms. On closed rooms it keeps the decoded faces unless a same-room merge is exact and watertight. Panel counts
  rise on forced-managed solves (whole-level-flat 236 → 259, two-level-tilted 487 → 516) and are
  motion-invariant on whole-level-flat. Gap-patch Air panels disappear in every measured case.
- **OD-2. The free-edge measure stays order-dependent.** It is not gamed with more sweep orders. Options: (a) accept
  and record (recommended for this PR); (b) a follow-up issue for an order-independent measure, such as free edges per
  closed room or a non-manifold validator, which would change what `NakedEdgeCount` reports.
- **OD-3. Accept the three changed tests** described under Tests, including the loss of the only end-to-end
  `SpacesRefused` fixture (the rule stays unit-tested).
- **OD-4. Accept the retained-face residual.** On forced-managed two-level-tilted R45, the 29 rooms are now reported
  with 20 free edges from the loose retained input faces. The base imprinted them through a gap-patched rebuild and
  reported 0. This is a diagnostic sweep; the production default for this fixture is the raw route (44 rooms,
  unchanged).
- **OD-5. Raw golden-master decode (issue OD-C2) is not touched.** The raw route has no post-merge since #99.
- **OD-6. Revit-home-panels workflow A (resolved at `0ccce84`).** The coverage-off sew screen missed a build that
  dropped 3 whole rooms, because their faces were unused rather than interior. The screen now escalates on unused area
  for independent rebuilds (see Change), and the 7-space expectation passes unchanged. The earlier face-order analysis
  (commit `e4ef5b9`) still describes the underlying order-dependent sew; the screen now catches its result.
- **OD-7. Accept the coverage-off runtime cost.** Independent coverage-off rebuilds whose input has unused faces now
  run the validated check (direct build plus coverage). On the measured fixtures this costs +30 to +340 ms (about 1.5
  to 2.5 times), with unchanged cells and a new Info diagnostic. Coverage-on runtime is unchanged.
  **Accepted by the owner on 14 December 2026: "Accept OD-7".**

## Reproduce

Machine-local, in `SAM-BIM/.work-occt-95-20261214/` (copied from `.work-occt-94-20261214`, same saved references,
offline feed and module-audit hook from `SAM-BIM/.review-occt-q4-release-20261213`):

```powershell
cd C:\Users\michal\Documents\GitHub\SAM-BIM\.work-occt-95-20261214
foreach ($s in 'Unit','Grasshopper','Integration') { powershell -ExecutionPolicy Bypass -File .\build.ps1 -Suites $s }
powershell -ExecutionPolicy Bypass -File .\runfull.ps1 -Tag <sha>   # unit, Grasshopper, focused on both bridges, five native shards
powershell -ExecutionPolicy Bypass -File .\audit.ps1 -Tag <sha>     # the review's independent geometry audit
powershell -ExecutionPolicy Bypass -File .\compare.ps1 -Tag <sha>   # identity/outcome/message comparison against both baselines
powershell -ExecutionPolicy Bypass -File .\scan.ps1 -Stage <sha>-audit-rebuilt -Tag <sha>   # #95 fixture x motion scan
powershell -ExecutionPolicy Bypass -File .\scansum.ps1 -Tag <sha>
```

`build.ps1` mirrors this worktree (`SAM_OCCT/.claude/worktrees/fix-95-coplanar-adjacency-80b52f`); point `$src` at
the checkout under test. With the native layer in `<repo>/build`:

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release --filter "FullyQualifiedName~CoplanarMergeRestrictionTests|FullyQualifiedName~PostMergeGuardTests"
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~CoplanarPostMergeAdjacency|FullyQualifiedName~PostMergeGuardIntegrationTests"
```

## Risks and next step

- The restriction trusts the decode's flat ordinals. If they cannot address the pre-merge faces, the merge runs
  unrestricted, as before, with a Warning.
- A same-room merge that is exact and watertight is still adopted. None occurred on the measured fixtures.
- Measured free edges remain presentation-dependent (OD-2), and downstream coverage-off sewn rebuilds of the output
  stay exposed to the #94-class, order-dependent room drop (OD-6). The OD-6 probe is machine-local:
  `probe/WorkflowA.cs`, run with `./probe.sh <runtime> Revit-home-panels workflowA` after rebuilding the probe
  against that runtime (`-p:AuditRuntime=<runtime dir>`). The face lists are in `results-wfA-faces-*.txt`.

Next step: OD-1 to OD-7 are accepted (2026-12-14) and the PR is marked ready. Confirm hosted checks at the final head, then merge
on owner approval. After that, add the `PROJECT_PROGRESS.md` closeout with the merge SHA.
