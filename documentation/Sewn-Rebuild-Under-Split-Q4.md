# Sewn rebuild under-split recovery (SAM_OCCT #94)

Draft PR record for [SAM_OCCT #94](https://github.com/SAM-BIM/SAM_OCCT/issues/94). The PR is
[#100](https://github.com/SAM-BIM/SAM_OCCT/pull/100), branch `fix/94-sewn-rebuild-under-split`, into
`sow/2026-Q4`. The base is Q4 `c13c55e187b3e94ae1fc44c4038577e9dcfbec06`, unchanged since the independent Q4
release validation of 13 December 2026. #95 stays open. SAM, SAM_Solver and SAM_Deploy are not changed.

## Status

This is ready for review, round 2. On 14 December 2026 the owner accepted the five behaviour changes listed
under "Risks and next step" and the roughly 12 % runtime cost ("Accept, mark ready"). Merging still needs
owner approval and passing hosted checks at the final head.

- **Round 1:** tested `ec71d3e`, recorded at `25c39fa`. The independent review
  (`SAM-BIM/.issue94-sewn-validation/REVIEW.md`, machine-local) asked for revision: the public shell API still
  returned 13 rooms as a success with the default `AvoidInternalShapes` and coverage checking off, and under
  `RetainTopology` in either coverage mode.
- **Round 2:** commits `cbdb46f` and `055145d`. The tested content SHA is
  `055145db4dfc076faab4b6115710288335aac883`. A later docs-only commit updates this record, and the PR
  description names the final head.

Hosted CI runs only the managed tests and does not exercise native geometry (#92).

## Cause

The review's case reverses the committed Face3D-home panels before `Solve3D`. It then rebuilds the published
valid non-Air faces through public `Create.Shells` with 10 mm sewing and 1 mm fuzzy tolerance. `Solve3D` and a
direct rebuild both give 20 rooms. The native sew-then-MakerVolume build merges rooms. Four gaps let the merged
result through:

1. **Under-split kept.** With coverage validated, 26 input faces cut through the 13 sew cells. The under-split
   route rejected the 20-room direct build: three cells were not closed at the strict `Tolerance`, and one sew
   cell was not exactly partitioned. The stand-alone replacement route ran only for a volume conflict or an
   invalid sew build, so the 13 cells were kept with `SAM_OCCT_BUILD_UNRELIABLE`. Fixed in round 1.
2. **Coverage off was unchecked.** Only the face-preserving partition retry could ask for validation, and it
   exits early when `AvoidInternalShapes` is set. With the default `AvoidInternalShapes = true` and coverage off,
   the 13 cells came back with only `SAM_OCCT_SEW_SUCCESS`. The same combination returned the **as-stored**
   order as 18 cells, one of them an inverted envelope (signed volume −593.212 m³, total 8.089 m³). The review
   did not cover that case; it was found while reproducing this round.
3. **RetainTopology skipped every check.** `AdoptSewCandidate` kept the suspect sew build with its live handle
   before any alternative was evaluated, because the isolated direct build frees its native handle.
4. **Invalid build under RetainTopology.** With `RetainTopology`, an invalid sew build always failed closed,
   even when a verified direct build existed.

Reproduction on `25c39fa` with both bridges (all 16 combinations of order, `AvoidInternalShapes`,
`ValidateSewCoverage` and `RetainTopology`): the reversed order gave 13 cells as a success in five cases. The
as-stored order gave 18 cells in two cases. As stored with `RetainTopology`, the result failed closed in the
other cases.

## Change

All checks are the existing ones. Public signatures, tolerances, ABI, Grasshopper parameters and golden pins
are unchanged.

- **Under-split replacement (round 1).** When input faces cut through sew cells, a direct build that passes
  `EvaluateReplacement` replaces the sew build. That check requires glue-band closure, positive volume, no
  slivers, no overlap and complete face coverage. Before, this ran only for a volume conflict or an invalid sew
  build.
- **Coverage-off screen (`SewBuildNeedsValidation`).** When coverage checking is off, `TryBuild` screens every
  public caller's sew build with the managed `CheckSignedVolumes` and `Query.FaceCoverage`. An inverted cell or
  a face cutting through a cell runs the same validated adoption. If the screen cannot run, the build is
  validated anyway.
  - The screen skips the solver's internal face-preserving builds (`PreserveFacesInRawSew`). The raw route has
    its own adoption gate, and the classifier's outer envelope merges rooms on purpose. These builds are
    unchanged from Q4, just as the existing partition retry already skipped them.
  - Public callers cannot set that flag, so every public `Create.Shells`, `CellComplexByPanels` and
    `AdjacencyCluster` sew build is screened.
- **RetainTopology (`AdoptVerifiedDirect`).** The early keep is removed. A direct build that passes the checks
  is rebuilt as a live handle with the existing `OcctShapeBuilder.TryCreateTopology`
  (`sam_occt_shape_create_cell_complex`), then decoded. It is adopted only when its rooms match the verified
  rooms one-to-one at the glue band (`MatchesRoomGeometry`: centre and bounds within the band, volume within
  0.001 m³). Otherwise the build fails closed: `SAM_OCCT_BUILD_REJECTED` (Error), no cells, no handle, the sew
  handle released, and a message that names RetainTopology off (or SewBeforeBuild off) as the next step.
  - The invalid-sew route (`ReplaceInvalidSew`) uses the same adoption. RetainTopology now recovers there too,
    instead of always failing closed.

Files:

- `SAM_OCCT/SAM.Geometry.OCCT/Native/OcctCellComplexBuilder.cs`: the changes above, with their documentation.
- `Testing/SAM.OCCT.IntegrationTests/GoldenMasterIntegrationTests.cs`:
  `Shells_SewnFace3DHomeOutput_RecoversAllDirectRoomsInEveryOptionCombination`. This is the review's public API
  case for both orders and all eight option combinations, 16 cases. It pins recovery: success, 20 rooms closed
  at 1 mm, one-to-one with an independent direct rebuild (centre and bounds within 1 mm, volume within
  0.001 m³), a live handle under `RetainTopology`, `SAM_OCCT_BUILD_FALLBACK_DIRECT`, and no Error or
  Unreliable.
- `Testing/SAM.OCCT.UnitTests/SewInvalidCellGuardTests.cs`:
  - the under-split replacement;
  - under-split plus RetainTopology with no live handle, which fails closed and releases the handle;
  - the screen: a clean build, an inverted cell, and a face cutting through a cell;
  - the existing RetainTopology invalid-sew case, now with an explicit no-handle stand-in.
- Tests that pinned the old outcomes, updated:
  - `HouseUnderSplitIntegrationTests`, coverage off: 4 merged rooms as a success → 11 verified rooms.
  - `HouseUnderSplitIntegrationTests`, RetainTopology: under-split kept with Unreliable → 11 verified rooms with
    a live handle.
  - `SewGuardInvalidCellIntegrationTests`, RetainTopology on an inverted sew build: fail-closed → recovery that
    matches the non-retained build, cell count and total volume within 0.001 m³. Its probe now finds the case
    from the validated recipe's `SAM_OCCT_SEW_BUILD_INVALID` diagnostic.
  - `HistoryExportIntegrationTests`, "no history on the sew path": now uses a plain box. The split fixture's sew
    build merged its two halves and is replaced by the direct build, which carries history.
  - `EastSouthGapDiagnosticIntegrationTests`, 0.20 m sewing sweep: the aggressive sew build fails the existing
    disjointness proof, and no direct build covers the faces. It is now refused with
    `SAM_OCCT_BUILD_REJECTED`, exactly as with coverage checking on. Before, it was returned degraded. The
    sweep accepts matched rooms or that explicit refusal.
- `TESTING.md`: the sew-guard section.

## Local validation

All runs are Release builds of `055145d`, using the saved reference set from the independent review (SAM
`4a43dc41`, SAM_Solver `fd63b467`), on .NET 8 x64. The module audit recorded every loaded path and SHA-256 hash:

| Arm | Loaded `SAM.Occt.Native.dll` | SHA-256 |
|---|---|---|
| Exact PR #99 ABI 5 bridge | `.work-occt-94-20261214\runtime\055145d-exact\` | `c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d` |
| Independently rebuilt Q4 ABI 5 bridge | `.work-occt-94-20261214\runtime\055145d-rebuilt\` | `70a1759bd77248348b6f20030da47a73679854584fc701f2c387c7d169863e8f` |

`SAM.Geometry.OCCT.dll` is `1feb447a…84aa` and `SAM.Geometry.OCCT.Solver.dll` is `2d1238df…51b1`.

- **Face3D-home option matrix:** 16/16 cases recover 20 verified rooms on each bridge, with a live handle in
  all 8 `RetainTopology` cases.
  - The reversed order reports `SAM_OCCT_SEW_UNDER_SPLIT_SUSPECTED`; the as-stored order reports
    `SAM_OCCT_SEW_BUILD_INVALID`. Both then report `SAM_OCCT_BUILD_FALLBACK_DIRECT`.
  - None of the 16 fails closed.
- **Unit:** 1,486/1,486 passed.
- **Grasshopper**, including the native-gated `CreateShells` cases: 43/43 passed.
- **Focused native set** (209 cases): all passed on each bridge. It covers the matrix, the #99 focus filter,
  `HouseUnderSplit*`, `SewGuardInvalidCell*` and `CellClassificationIntegrationTests`.
- **Full native integration** (rebuilt bridge, the review's five shard filters): 552 cases, 529 passed,
  21 failed, 2 skipped.
  - **Against the review's c13c55e run:** all 533 shared identities have the same outcome and message.
  - The other 22 identity differences are the 16 new matrix cases, plus three renamed tests (two house, one
    RetainTopology sew-guard) counted as old and new identities. All new identities pass.
  - **Against the saved Q4 baseline:** 519 are the same. The five changed diagnostics are those recorded for
    #99. There are no new failures or skips.
  - **Skips:** the unset large-panel fixture, and the native-missing test with native present.
  - **Failures:** the inherited 21, with identical messages.
- **Independent geometry audit.** The review's `audit/Program.cs` was run unchanged on both bridges:
  - the reversed sewn rebuild gives 20/20 rooms, matched, boundary-matched and closed, with coverage off and on
    (Q4: 13 rooms, 12 matched);
  - every other recorded quantity is identical to the Q4 review records;
  - that includes as-stored Face3D-home (20 rooms, 160 non-Air faces, 0 measured free edges), the translated
    22-room (Tz) and rotated 44-room (R90) sewn recoveries, and the 0.21 m 22-room recovery in both coverage
    modes.
- **44-room RetainTopology recovery:** `Shells_SewnRawOutputWithOpposedPartitions_PreservesSolverRooms`
  (rotated, RetainTopology) passes on both bridges, still through `SAM_OCCT_SEW_PARTITIONS_RECOVERED` without
  the direct fallback.
- **Performance.** The parallel full-suite wall time is too noisy to compare: the unchanged Q4 review run took
  1,411 s for the shared tests, against 1,229 s here. Instead, two paired runs one after another, on the Q4
  build and on `055145d`, used the heaviest sew-using set: the performance guard, `ParameterDiscovery` (nine
  spaces), the towers align sweep, `HouseUnderSplit*` and `SewGuardInvalidCell*` (181 cases).
  - **Total:** Q4 190.5 / 191.8 s against 214.4 / 213.5 s, about +12 %.
  - **ParameterDiscovery:** about +16 %. **Towers sweep:** about +10 %. **Sew guard:** about +8 %.
  - **Benchmark1500 performance guard:** passed in all four runs (2.1–2.6 s).

  The cost is the managed coverage screen on unvalidated sew builds, plus the validated adoptions it triggers.

Evidence is machine-local in `SAM-BIM/.work-occt-94-20261214/`:

- `results-055145d/`: TRX files and logs, audit JSONL, `comparison.csv` and `loaded-modules.csv`;
- `results/r2repro-*.trx`: the reproduction on `25c39fa`;
- `results/timing-*`: the paired timing runs;
- `logs/`: builds and the source SHA;
- the scripts.

## Reproduce

Machine-local prerequisites:

- the independent review folder `SAM-BIM/.review-occt-q4-release-20261213`, which supplies the reference DLLs,
  the OCCT runtime closure, SAM resources and the module-audit hook;
- the offline NuGet feed and the exact PR #99 bridge under
  `Documents/Codex/2026-12-09/.../work/occt-94-raw-only/`.

```powershell
cd C:\Users\michal\Documents\GitHub\SAM-BIM\.work-occt-94-20261214
foreach ($s in 'Integration','Unit','Grasshopper') { powershell -File .\build.ps1 -Suites $s }
powershell -File .\runfull.ps1 -Tag <sha>   # unit, Grasshopper, focused on both bridges, five native shards
powershell -File .\audit.ps1 -Tag <sha>     # independent geometry audit (the review's audit/Program.cs)
powershell -File .\compare.ps1 -Tag <sha>   # identity/outcome/message comparison against both baselines
powershell -File .\summarize.ps1 -Trx results-<sha>\focused-rebuilt.trx   # the 16-case option matrix
```

With the native layer in `<repo>/build`:

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~Shells_SewnFace3DHomeOutput|FullyQualifiedName~HouseUnderSplit|FullyQualifiedName~SewGuardInvalidCell"
```

## Risks and next step

- **Behaviour change for public callers with coverage off.** A sew build that is inverted, or has a face
  cutting through a cell, is now validated. It is either replaced by a verified direct build or refused with an
  Error. Before, it was returned as a success.
  - Five existing tests pinned the old outcomes, and the updates above change them on purpose. The owner should
    confirm these behaviour changes.
  - The EastSouth 0.20 m refusal is a diagnostic sweep, not a production default.
- **The screen is partial.** It skips the native disjointness proof, the costly part. A coverage-off sew build
  whose cells overlap but cover every face without an inverted cell is still kept. One Revit-home offset hits
  this: 14 cells, the same count as direct. Enable `ValidateSewCoverage` for the full guard.
- **Under-split kept when no alternative verifies.** If no direct build passes the replacement checks, the sew
  build is still returned with `SAM_OCCT_BUILD_UNRELIABLE` (a Warning). With RetainTopology, the build fails
  closed only when a verified direct build exists but no matching live handle can be built.
- **Runtime.** Sew-heavy workflows with coverage checking off run about 12 % longer on the measured set. The
  screen could be limited further, for example to the signed-volume check only, at the cost of missing
  under-splits like the reversed Face3D-home case.
- **Order sensitivity stays (#95).** The reversed solve still publishes 161 non-Air faces with 21 measured free
  edges. #95 remains open. Native CI (#92), coordinate conditioning (#93) and SAM_Deploy packaging are separate.

Next step: the owner has accepted the behaviour changes and the PR is ready for review. Confirm the hosted checks
at the final head, then merge on owner approval. Then add the `PROJECT_PROGRESS.md` closeout with the merge SHA.
