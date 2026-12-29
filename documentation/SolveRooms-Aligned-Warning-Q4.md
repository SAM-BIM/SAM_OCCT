# SolveRooms: keep the alignment Warning after a rebuild

[Draft #124](https://github.com/SAM-BIM/SAM_OCCT/pull/124) into `sow/2026-Q4` (base `cb39847`), not merged: merge needs the owner's approval. Tested content: `0ee3365`, which is the fix `2fbc355` with the base merged in (record-only commits follow). Final head and hosted checks are in the PR description.

## Problem

Found by review of [#122](https://github.com/SAM-BIM/SAM_OCCT/pull/122). When faces less than 1 mm apart were aligned, a `bucketBetweenLevels_` merge or a storey alignment rebuilt the model and the result no longer carried the Warning. `StoreyAlignment.Apply` aligns the faces again and discarded the movement, so `FinishRooms` received faces that needed nothing.

## Change

- `StoreyAlignment` keeps the movement (`SmallPieceMovement`).
- `FinishRooms` takes it, writes the same Warning as before and sets `SmallPiecesAligned`. It is written once, only for a result with rooms, so a refusal keeps its own reason.
- The three `FinishRooms` callers pass it (`RecoverRoomSkins.cs`, two in `RecoverPolygonalSkins.cs`).

Diagnostics only. No geometry, threshold, tolerance, Clean3D, Extend3D or native change.

## Tests

`RoomSmallPieceIntegrationTests`:

- The merge test now asserts the Warning once, its 0.1 mm movement and the flag. It failed before the fix (no Warning in the result).
- New: the same for a storey alignment and for rooms off the six-face route (split wall), and no Warning for a merge without small pieces.
- The stamp test is now a theory over `MaxExtend 0` and `Weight`.
- Mutation check: passing 0 on the non-box route fails the split-wall test; switching off the height tracking (`Follow`) fails both stamp cases.

Local, Release:

| Suite | Content | Result |
| --- | --- | --- |
| Unit | `2fbc355`, and `0ee3365` with the base merged in | 2537 passed, 0 failed |
| Native integration, full, 12 shards | `2fbc355` on `fb1c64c` | 1031 run: 1010 passed, 14 failed, 7 not run. `Compare-NativeBaseline.ps1`: matches the baseline, exit 0 |
| Native, the five room recovery classes | `0ee3365` | 346 passed, 0 failed. Inventory matches all 1135 test ids |

The 14 failures and 7 not-run tests are the 21 known baseline entries. Eight fail with a different message from the stored one, the same count as recorded for #122. The full suite was not repeated locally after merging #123; the hosted native check covers that head.

Reproduce with `APPDATA` redirected for the build, so nothing is installed, and `SAM` and `SAM_Solver` as sibling folders. If `USERPROFILE` is redirected too, copy `SAM/files/resources` to `Documents\SAM\resources` under it before testing: without it the default constructions are missing and 10 tests fail.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests -c Release --no-build
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --no-build --logger "trx;LogFileName=native.trx" --results-directory TestResults
.\tools\ci\Compare-NativeBaseline.ps1 -Trx TestResults\native.trx -Baseline Testing\SAM.OCCT.IntegrationTests\native-test-baseline.json -Inventory Testing\SAM.OCCT.IntegrationTests\native-test-inventory.txt -RequireIssue
```

## Limits

- If a level merge leaves new pieces that need a second alignment, the Warning gives the larger of the two movements, not their sum per corner. No test reaches that case.
- Not run in Rhino. The component already lists these diagnostics.

## Next step

Hosted checks and review of the draft PR, then the owner's merge decision.
