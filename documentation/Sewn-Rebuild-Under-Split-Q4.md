# Sewn rebuild under-split recovery (SAM_OCCT #94)

Draft PR record for [SAM_OCCT #94](https://github.com/SAM-BIM/SAM_OCCT/issues/94) on branch
`fix/94-sewn-rebuild-under-split` into `sow/2026-Q4`. The base is Q4 `c13c55e187b3e94ae1fc44c4038577e9dcfbec06`,
the tip that the independent Q4 release validation (13 December 2026) tested. The tested source and tests are at
`ec71d3e` (full SHA below). Owner review is pending. #95 stays open. SAM_Deploy and SAM are not changed.

## Status

This is a draft for owner review. Implementation, regression tests and local Release validation are complete at
the tested content SHA `ec71d3e0d0e2c2af69717a655d7715c08b508552`. This record is added by a later docs-only
commit, and the PR description names the final head. Hosted CI runs only the managed tests and does not exercise
the native geometry (#92).

## Cause

The independent review replayed Face3D-home with the input panel order reversed. `Solve3D` and an independent
direct rebuild both give 20 closed rooms. A downstream sewn rebuild of the published non-Air faces
(`Create.Shells`, `SewBeforeBuild`, 10 mm sewing, 1 mm fuzzy) returned 13 cells, with only 12 matching the direct
rooms. It reported success on both ABI 5 bridges.

The path through `OcctCellComplexBuilder.TryBuild` is:

1. Native sew-then-MakerVolume gives 13 cells. Every cell is valid on its own, with positive volume and no
   overlap, so `ReplaceInvalidSew` is not entered.
2. `TryRecoverPartitionSew` builds a face-preserving retry with more cells. Its refinement check fails, so it
   sets `validateLegacy`, which forces coverage validation even when the caller turned coverage off.
3. `AdoptSewCandidate` finds 26 input faces (97.1 m²) cutting through sew cells
   (`SAM_OCCT_SEW_UNDER_SPLIT_SUSPECTED`). The total volume agrees, so there is no volume conflict.
4. The under-split route `OcctUnderSplitGuard.Evaluate` rejects the 20-room direct build for two reasons:
   - three direct cells do not close at the strict `Tolerance`, although all 20 close at the 1 mm glue band;
   - one sew cell (252.788 m³) is not exactly partitioned by direct cells (116.468 m³). The sew build is not a
     pure merge of direct rooms that the direct build can refine.
5. The stand-alone replacement route (`EvaluateReplacement`) was reached only for a volume conflict or an
   invalid sew build. The incomplete sew build was therefore kept with `SAM_OCCT_BUILD_UNRELIABLE` (a Warning),
   and `Success` was true with 13 cells.

The same output appeared with coverage checking on and off. Checking was off on the raw route, and the
`validateLegacy` promotion turned it on.

## Change

`AdoptSewCandidate` also offers the stand-alone replacement when input faces cut through the sew cells
(`interior` coverage). Before this change it did so only for a suspect build in volume conflict. The direct build
replaces the sew build only if it passes the existing `EvaluateReplacement`: every cell closed at the glue band,
positive volume, no slivers, no overlap, and complete input-face coverage. These are the same checks that already
judge a replacement for an invalid sew build. When the direct build fails them, the existing Warning path is
unchanged. `RetainTopology` still keeps the sew build, because the direct build cannot provide a live handle.

The adopted result reports `SAM_OCCT_BUILD_FALLBACK_DIRECT` (Warning). Its message names the interior faces and
the failed refinement. No public signature, tolerance, ABI, Grasshopper parameter or golden pin changes.

Recovery was chosen over rejection. The direct build meets every acceptance check independently. Rejection would
have removed a correct result and changed the contract for every caller of the under-split path.

Files:

- `SAM_OCCT/SAM.Geometry.OCCT/Native/OcctCellComplexBuilder.cs`: the replacement condition, its diagnostic
  message and documentation.
- `Testing/SAM.OCCT.IntegrationTests/GoldenMasterIntegrationTests.cs`: the native-gated
  `Shells_SewnFace3DHomeOutput_RecoversAllDirectRooms` theory, covering the as-stored and reversed order with
  coverage checking on and off. It requires 20 rooms, all closed at 1 mm, and a one-to-one match with the
  independent direct build by centre and bounds within 1 mm and volume within 0.001 m³. The reversed order must
  report the under-split and the direct fallback. `SAM_OCCT_BUILD_UNRELIABLE` must be absent.
- `Testing/SAM.OCCT.UnitTests/SewInvalidCellGuardTests.cs`:
  `AdoptSewCandidate_UnderSplitSewNotRefinedByValidDirect_AdoptsDirect`. This is a managed case where interior
  faces leave the total volume unchanged and the direct build does not refine the sew build. The existing
  `AdoptSewCandidate_UnderSplitSewOverlappingDirect_KeepsSewWithUnreliable` still pins the rejected-replacement
  path.

## Local validation

All runs are Release builds of `ec71d3e`, using the saved reference set from the independent review (SAM
`4a43dc41`, SAM_Solver `fd63b467`), on .NET 8 x64. The process-level module audit recorded the loaded paths and
SHA-256 hashes:

| Arm | Loaded `SAM.Occt.Native.dll` | SHA-256 |
|---|---|---|
| Exact PR #99 ABI 5 bridge | `.work-occt-94-20261214\runtime\ec71d3e-exact\` | `c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d` |
| Independently rebuilt Q4 ABI 5 bridge | `.work-occt-94-20261214\runtime\ec71d3e-rebuilt\` | `70a1759bd77248348b6f20030da47a73679854584fc701f2c387c7d169863e8f` |

`SAM.Geometry.OCCT.dll` is `8c1f4420…3fb8` and `SAM.Geometry.OCCT.Solver.dll` is `a3f6b020…65b5`. The OCCT
companion DLLs are the review's `native-q4` closure.

- **Reproduction before the fix (c13c55e + the new test).** On both bridges the reversed sewn rebuild returned
  13 cells with `Success = true`, `SAM_OCCT_SEW_UNDER_SPLIT_SUSPECTED` and `SAM_OCCT_BUILD_UNRELIABLE`. The
  Unreliable message gave the cause shown above.
- **Unit suite:** 1,482/1,482 passed (Q4 1,481 plus the new case).
- **Grasshopper suite**, including the native-gated `CreateShells` cases: 43/43 passed.
- **Focused native set**, 197 cases on each bridge: all passed. The set covers the new theory, the #99 focus
  filter, `HouseUnderSplit*` and `SewGuardInvalidCell*`.
- **Full native integration** (rebuilt bridge, the review's five shard filters): 540 cases, 517 passed,
  21 failed, 2 skipped. Compared by test identity, outcome and failure message:
  - **Against the independent review's c13c55e run on the same bridge:** all 536 shared identities are the same,
    and the four new cases pass.
  - **Against the saved Q4 baseline:** 522 are the same and 13 are new identities (nine from #99, four here). The
    five changed diagnostics are the ones recorded for #99. There are no new failures or skips.
  - **Skips:** the unset large-panel fixture, and the native-missing test in a process with native available.
  - **Failures:** the same 21 inherited identities (#93 nine-space motion, managed golden pins, plane-target pins,
    workflow parity and the Face3D-home parity pin).
- **Independent geometry audit.** The review's `audit/Program.cs` was copied unchanged and run against these
  assemblies on both bridges. It measures free edges by native validation, closure at 1 mm, and one-to-one room
  matching by centre, bounds and volume plus mutual boundary coverage against an independent direct build:

  | Case | Sewn rebuild, coverage off / on | Other quantities |
  |---|---|---|
  | Face3D-home as stored | 20/20 matched, 20 boundary-matched, 20 closed | 160 non-Air faces, 0 measured free edges: identical to Q4 |
  | Face3D-home reversed | 20/20, 20, 20, now through the direct fallback | Q4: 13 rooms, 12 matched. The solve is unchanged: 20 rooms, 161 non-Air faces plus one Air, 21 measured free edges |
  | Whole-level-tilted, translated (Tz) | 22/22, 22, 22 (`SEW_PARTITIONS_RECOVERED`) | identical to Q4 |
  | Two-level-tilted, rotated (R90) | 44/44, 44, 44 (`SEW_PARTITIONS_RECOVERED`) | identical to Q4 |
  | Whole-level-tilted, managed, 0.21 m | 22/22, 22, 22 (`SEW_CLOSURE_RECOVERED`) | identical to Q4 |

  Apart from the reversed sewn rebuild, every recorded audit quantity is identical to the review's c13c55e
  control records.

Evidence lives in machine-local `SAM-BIM/.work-occt-94-20261214/`. It holds `results-ec71d3e/` (TRX files,
logs, audit JSONL, `comparison.csv`, `loaded-modules.csv`), `logs/` (builds and the source SHA) and the scripts.

## Reproduce

Machine-local prerequisites: the independent review folder `SAM-BIM/.review-occt-q4-release-20261213`, which
supplies the saved SAM `4a43dc41` and SAM_Solver `fd63b467` reference DLLs, the staged OCCT runtime closure,
SAM resources and the module-audit startup hook. You also need the offline NuGet feed and the exact PR #99 bridge
under `Documents/Codex/2026-12-09/.../work/occt-94-raw-only/`. The scripts are in machine-local
`SAM-BIM/.work-occt-94-20261214/`:

```powershell
cd C:\Users\michal\Documents\GitHub\SAM-BIM\.work-occt-94-20261214
foreach ($s in 'Integration','Unit','Grasshopper') { powershell -File .\build.ps1 -Suites $s }
powershell -File .\runfull.ps1 -Tag <sha>   # unit, Grasshopper, focused on both bridges, five native shards
powershell -File .\audit.ps1 -Tag <sha>     # independent geometry audit (the review's audit/Program.cs)
powershell -File .\compare.ps1 -Tag <sha>   # identity/outcome/message comparison against both baselines
```

With the native layer in `<repo>/build`, the repository commands in `TESTING.md` run the same tests:

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter "FullyQualifiedName~Shells_SewnFace3DHomeOutput"
```

## Risks and next step

- **Wider replacement route.** Any sew build with input faces cutting through a cell can now be replaced by a
  direct build that passes `EvaluateReplacement`. Before, it was kept with a Warning. Neither the full suite nor
  the audited cases showed another such change, but other models can now take this path. The adopted result
  always carries `SAM_OCCT_BUILD_FALLBACK_DIRECT`.
- **Kept with a Warning, not rejected.** When the direct build fails the replacement checks, an under-split sew
  build is still returned as before, flagged `SAM_OCCT_BUILD_UNRELIABLE`. The same holds under `RetainTopology`.
  This PR does not make that case fail closed. It would need an owner decision, because it changes the contract
  for callers such as `HouseUnderSplit` (RetainTopology).
- **Order sensitivity stays.** The reversed solve still publishes 161 non-Air faces with 21 independently
  measured free edges, against 160 and 0 as stored. That output contract belongs to #95, which stays open.
- **Not covered here:** native CI (#92) and coordinate-sensitive conditioning (#93). The installer and ABI 5
  packaging stay separate in SAM_Deploy.

Next step: owner review of this draft. If the owner accepts the recovery behaviour, mark the PR ready, run the
hosted checks at the final head, and merge on owner approval. Then add the `PROJECT_PROGRESS.md` closeout with
the merge SHA.
