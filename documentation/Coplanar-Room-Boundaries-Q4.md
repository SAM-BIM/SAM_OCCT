# Coplanar room boundaries and ownership (SAM_OCCT #95)

Draft for [SAM_OCCT #95](https://github.com/SAM-BIM/SAM_OCCT/issues/95) against
`sow/2026-Q4`. Tested source and tests are at
`19cd8485930385d2344d8e8d7a36f18502720111` on base
`4651db5bc5fc3037fa44048631302e46b1969a99`. The first draft head added this record.
The follow-up below records the current tested source.

## Changes

- Preserve the decoded boundary for each room in the raw solver. In the managed
  solve, retain verified closed boundaries when the proposed merge cannot keep
  ownership and the existing post-merge output has no unresolved edges.
- Attribute output faces by positive planar overlap and use the decoded room side
  to distinguish opposed copies of shared walls. Apply the same check after
  managed consolidation so each construction and aperture follows its room.
- Keep the face-preserving sewing recovery for missing rooms. For a downstream
  sew with coincident opposed partitions and shells that fail the glue tolerance
  check, allow a tighter retry. The retry must close every shell, match the
  direct rebuild one-to-one and pass the existing replacement checks. The usual
  10 mm sewing request remains in place. The retry used 3 mm in the test case.

The implementation touches `OcctBuildOptions`, `OcctCellComplexBuilder`,
`ResolveStage`, `Panel3DSnapSolver`, `SourceMap` and the solver diagnostic enum.
The regression tests cover apertures, golden-master rebuilds and the managed
post-merge guard.

## Local validation

- Whole-level-tilted at the 0.21 m bucket improved from 18 to 22 closed rooms at
  1 mm against the saved implementation. The saved Q4 comparison closed 20.
  The new result matches all 22 direct rooms by centre, volume and bounds. It
  used the sewn retry with face coverage validation enabled and disabled.
- Raw and managed ownership replays preserved the checked room boundaries, wall
  constructions and aperture hosts. The 45° managed consolidation case now
  carries the correct constructions and gives each opening one host.
- The translated whole-level-tilted and rotated two-level-tilted sewn rebuilds
  returned 22 and 44 rooms respectively. The other four reviewed comparisons
  retained their results.
- Nine focused native tests and two existing managed safeguard tests passed.
  The two closure cases and the rotated ownership case failed on the saved
  implementation and passed on this candidate. The existing managed safeguards
  retain the 20-room Face3D-home fallback and refuse the incomplete
  adjacency-cluster model.

## Reproduce

Build the pinned SAM and SAM_Solver dependencies and the native bridge using
`TESTING.md`. This validation reused the ABI 5 bridge from the Q4 #94 validation
and compiled the changed managed assemblies against the saved references.
Run the integration tests with native OCCT available and the repository fixtures
in the test output. The fixture names in this record refer to the committed fixtures.

```powershell
$filter = @(
  'Solve3D_OpposedPartitionCopies_KeepRoomConstructionsAndApertures',
  'Shells_ManagedTiltedLevel021_ClosesAllRoomsAtTheGlueTolerance',
  'Shells_SewnRawOutputWithOpposedPartitions_PreservesSolverRooms',
  'Spaces_AdjacencyClusterHomeManagedPath_RefusesWithDiagnostics',
  'Solve3D_Face3DHome_InteriorDividerKeepsManagedRoomPartition'
) | ForEach-Object { "FullyQualifiedName~$_" }
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter ($filter -join '|') --logger trx
```

| Validation input | SHA-256 |
|---|---|
| Approved source and test patch | `58ef81df3b2c9eb7a17ce6f69fbad2826cd918405e84b4e5cbcf57b3a288b827` |
| `SAM.Occt.Native.dll` | `c993df64769c2125f9a528654b37a23cf625df9185c806400588c0c537a97c0d` |
| `SAM.Core.OCCT.dll` | `7eea78c802f18390786323b563bef86daeff5ade4cd4b31a3587d4d0f37f72e6` |
| `SAM.Geometry.OCCT.dll` | `5067e115c859ec8ef7cce06189ec7fd7a9529511b87a08e7607ba6560ca69304` |
| `SAM.Geometry.OCCT.Solver.dll` | `f80e1bfaaa34d7dca79fd27365f75221680ec11650fea2bcd38cb5aa42f6130c` |

Machine-local evidence is in `work/occt-95-closure-retry/` in the coordination
workspace. The directory contains the exact commands and assembly hashes in
`inputs.json`, before and after TRX files, the safeguard TRX and fixture
comparisons in `audit-comparison.json`. These files require the saved native and
managed references to reproduce the original run.

The first draft was referred for full native comparison and independent PR review.

## Independent review follow-up for draft PR #99

The fixes are in `2f405399e5e8b0b38ebffe17a65e7320bfaa4fb5`, based on
the reviewed draft `67c0ed1dad6fcd0e58c95fd54cbbcb47647ab527`.

- **Interior classification.** The two-room probe found two opposed 12 m²
  copies of the shared wall. Legacy manifold sewing supplied one 24 m³
  solid to the envelope point test. Keeping one divider gave two 24 m³
  solids. Removing both gave a single 48 m³ envelope. `CellClassifier`
  now uses the existing ABI 5 sew path that retains faces left outside the
  sewn shells, so both room centres are evaluated against the recovered
  volume. It keeps the existing point test and sliver rule.
- **Final geometry.** The managed ownership guard retained 20 individually
  closed rooms in Face3D-home. Manifold sewing of the 160 decoded faces in
  cell order reported 13 free edges. `ResolveStage` tries a bounded spatial
  reorder only for already closed room shells with measured free edges.
  It accepts a reorder only after native validation measures zero free edges
  and carries the ownership and history to the reordered face ordinals.
  `Panel3DSnapSolver` always validates the final managed face list, including
  when it reuses the cell decode. It keeps the measured edges if the reorder
  cannot establish closure. It avoids fabricating gap patches for closed
  room shells. The published Face3D-home output retains the same 160 faces
  and 20 rooms and passes independent validation with zero free edges.
  The reversed ownership control also passes, with 16 initial free edges
  reduced to zero by the same rule.

### Final local validation

- Tested the saved Q4 controls again (2/2), the focused candidate filter
  above plus the classification class and the Face3D-home workflow parity
  case (15/15), and the complete Release unit suite (1,481/1,481).
- Whole-level-tilted at 0.21 m retained 22/22 closed rooms at 1 mm with
  coverage checking enabled and disabled. All 22 matched the direct
  rebuild one-to-one by centre, volume and bounding box. The translated
  22-room and rotated 44-room sewn cases passed. All five construction and
  aperture ownership checks and both managed fallback controls passed.
- The complete ABI 5 run covered 536 cases: 513 passed, 21 inherited
  failures and two unchanged skips. Saved Q4 had 504 passes, 21 failures
  and two skips across 527 cases. Both regressions in the reviewed draft
  now pass. There are no new failures against Q4 and the nine added cases
  pass. Sixteen inherited failure messages are identical to Q4. The five
  changes below were already present on the reviewed draft. Its two changed
  volume expectations also pass at the same values. This follow-up changed
  no tests or expectations.

| Inherited fixture failure | Saved Q4 → final | Geometry audit |
|---|---|---|
| Tilted two spaces, 0.21 m | 10 → 20 faces | Distinct room-side copies. Both sewn rooms match direct. |
| Whole-level tilted, 0.21 m | 195 → 256 faces | Distinct room boundaries. All 22 sewn rooms match direct and close at 1 mm. |
| Two-level tilted, default | 15 → 29 rooms. The first failing assertion moved from naked-edge count to room count. | Sewing was rejected and the direct fallback returned 29 rooms. All match the separate direct rebuild one-to-one and close at 1 mm. |
| Two-level tilted, 0.21 m | 12 → 29 rooms | Sewing was rejected and the direct fallback returned 29 rooms. All match the separate direct rebuild one-to-one and close at 1 mm. |
| Whole-level towers, default | 22 → 24 rooms | Sewing was rejected and the direct fallback returned 24 rooms. All match the separate direct rebuild one-to-one and close at 1 mm. The solver reported nine naked edges. |

The solver and integration test assemblies were rebuilt in Release from the
tested source using the saved managed references and the pinned ABI 5 bridge
above. The remaining test runtime DLLs and baseline TRX files were checked
against the saved hashes. The isolated solver build reported an MSBuild
`System.Memory` reference-version warning and completed with zero errors.

Reproduce with the commands above, adding `CellClassificationIntegrationTests`
and `WorkflowParity_AllWorkflows_ObservedAcrossAllFixtures` to the focused
filter. Then run the complete integration assembly with native OCCT enabled
and compare its TRX against the saved Q4 results. The five disjoint filters,
paired controls, final TRX, full comparison, geometry audit and hashes are
in machine-local `work/occt-99-follow-up/` in the coordination workspace. The geometry audits used the same
saved fixtures and probe binaries with the final solver assembly.

The free-edge result still depends on the face presentation given to OCCT.
The reorder is checked against the exact published face order and is
restricted to independently closed room shells. An order-independent
validator is outside this PR. Keep PR #99 draft and request independent
GPT-6 review against the tested source commit and the final record.
