# Coplanar room boundaries and ownership (SAM_OCCT #95)

Draft for [SAM_OCCT #95](https://github.com/SAM-BIM/SAM_OCCT/issues/95) against
`sow/2026-Q4`. Tested source and tests are at
`19cd8485930385d2344d8e8d7a36f18502720111` on base
`4651db5bc5fc3037fa44048631302e46b1969a99`. The branch head adds this record.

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

The full native comparison on the final implementation, independent PR review
and hosted checks remain pending at draft creation. Next, compare the full native
suite to the saved Q4 baseline and review any changed failures before requesting merge.
