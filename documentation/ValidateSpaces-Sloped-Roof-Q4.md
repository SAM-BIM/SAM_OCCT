# ValidateSpaces: rooms with a sloped roof or floor (2026-Q4)

Branch `fix/validate-spaces-sloped-roof-q4`, base `sow/2026-Q4` (from `1479cf6`). PR2 of the component surface review.

## Problem and cause

On `Generic-LShape-PitchedRoof-Audited`, `SAMOCCT.ValidateSpaces` reported all three rooms `IncorrectlyBounded`
(`expectedZ=[0,3.560]`, cell `z=[0,4.200]`).

The roof pitch is 8.5 degrees, inside the 20 degree cap test of `ExpectedSpaceSet.ExtractCaps`, so the roof is not dropped.
Each roof slope becomes a "level datum" equal to its plane's offset from the world origin along its normal (3.560 and
4.747). That is not a height, and it changes when the model is moved. A level datum is one height, so no datum can
describe a pitched ceiling. A roof steeper than 20 degrees gives no datum at all.

## Behaviour

A room uses the new check when its cell has a sloped floor or ceiling (height range above `levelBand_`), or when the
source floor or roof next above or below its location is sloped. All other rooms use the level datum check, unchanged.

| Case | Outcome |
| --- | --- |
| `sourcePanels_` connected, floor and ceiling agree with them | `Matched` |
| `sourcePanels_` connected, a sampled point of the floor or ceiling has no source panel of the same slope (within `levelBand_`, 5 degrees), or a source floor or roof crosses the room | `IncorrectlyBounded`, with the point in `detail` |
| `sourcePanels_` not connected | new `SpanNotVerifiable`: report line `UNVERIFIED`, warning `SAM_OCCT_SPACEMATCH_UNVERIFIED`, `Valid=false` |

Without `sourcePanels_` the only panels are the cluster's own, which would confirm any cell against itself.

## Decisions

- Level datums (`ExpectedSpaceSet`) are not changed, so merged-pair `MISSING_WALL` evidence is unchanged.
- `DrawnVolumeCheck` (the `SolveRooms` drawn-room warnings) reads only each record's cell index, without source panels;
  the assignment of locations to cells is unchanged.
- `SeparatorPanelFinder` receives the same spans as before.
- `SpaceMatchOutcome.SpanNotVerifiable` is appended last, so existing numeric values are unchanged.
- The `SUMMARY` line gains ` unverified=N` only when N is above 0.

## Component

`SAMOCCT.ValidateSpaces` 1.0.1: exposure secondary; `_adjacencyCluster` and `sourcePanels_` tooltips name the current
entry components; new `Voluntary` output `UnverifiedSpaces`, last. GUID, other ports, order and defaults unchanged.

## Files

- `SAM_OCCT/SAM.Analytical.OCCT.Solver/Classes/SlopedSpanCheck.cs` (new), `SpaceMatcher.cs`, `SpaceMatchReport.cs`,
  `Enums/SpaceMatchOutcome.cs`
- `Grasshopper/SAM.Analytical.Grasshopper.OCCT/Component/SAMOCCTValidateSpaces.cs`
- Tests: `SlopedSpanCheckTests.cs` (unit), `ValidateSpacesSlopedRoofIntegrationTests.cs` (integration, existing
  fixture), `GHComponentContractTests.cs`, `native-test-inventory.txt`

## Validation

Base `sow/2026-Q4`, tested content `4acd2d9` (includes #125, merge `f5218871`); local Windows, Release. Later commits
change only this record and `native-test-inventory.txt`.

| Suite | Result |
|---|---|
| Unit | 2544 passed, 0 failed |
| Grasshopper | 85 passed, 0 failed |
| Integration, baseline comparison | 1140 tests: 1119 passed, 14 failed (known), 7 not run; matches baseline (exit 0) |

The comparison is composed from two runs. The full run (87 failed) ran with a redirected `USERPROFILE` that had no
`Documents\SAM\resources`, where SAM reads its libraries, so 73 tests in `OutlinePanelType`, `HouseAirAndAttic` and
`RecoveryGroundAndReport` failed on missing constructions. After copying the resources there, those three classes were
rerun (103/103 passed) and their results replaced the first run's before `Compare-NativeBaseline.ps1`. The comparator
reports `MESSAGE_CHANGED` warnings on known failures in the golden-master and `Extend3DPlaneTarget` tests; the solver
is not changed here, and it was not checked whether the base gives the same messages.

With the fix disabled, the 5 new integration tests fail.

Reproduce (Release; `SAM` and `SAM_Solver` built beside the repository):

```powershell
dotnet test Testing/SAM.OCCT.UnitTests/SAM.OCCT.UnitTests.csproj -c Release
dotnet test Testing/SAM.OCCT.GrasshopperTests/SAM.OCCT.GrasshopperTests.csproj -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests/SAM.OCCT.IntegrationTests.csproj -c Release --filter ValidateSpacesSlopedRoof
```

The Grasshopper tests are not run by CI. The expected rooms in the integration test are the names and locations of the
machine-local `reference.sam` of the model (`.geometry-examples-20261024`), constructed in the test.

## Limitations

- The check is sampled (triangle centres, points near corners and edge midpoints). A source feature smaller than the
  sampling can be missed.
- Faces steeper than 70 degrees are treated as walls.
- Level datums included the offset values of sloped roofs, so a flat room in a mixed model could be reported
  `IncorrectlyBounded`. Fixed by the follow-up below.
- Not run inside Rhino.

## Next step

Owner review. Do not merge before approval. The user documentation PR (PR5) should describe the `sourcePanels_`
requirement and `UnverifiedSpaces`.

## Follow-up: flat rooms in a mixed pitched and flat model

Branch `claude/validate-spaces-mixed-flat-q4`, base `sow/2026-Q4` (from `ef5faca`). Status: PR open, awaiting owner review.

**Problem.** With a flat 4 x 4 x 4.2 m room beside the pitched L-shape, the correct flat room was `IncorrectlyBounded`:
`expectedZ=[0,3.560]`, cell `z=[0,4.200]`. The 3.560 is a roof slope's plane offset, not a height. A roof with a slight
fall far from the world origin had the same fault (0.1 m fall over 4 m, 200 m away).

**Change** (`ExpectedSpaceSet.cs`; `SlopedSpanCheck.cs` only exposes two existing tests):

- A cap with a height range above `levelBand_` gives no level datum.
- A cap with a smaller fall gives its middle height. Horizontal caps are used as before.
- A room with a sloped source floor or roof next above or below its location keeps its previous span, sloped caps included.
  That span only feeds the missing-wall evidence of merged pairs, so sloped-room results are unchanged.
- The report's `LEVELS` line no longer lists offsets of sloped roofs. No component input, output or default changed.

**Files.** The two classes above; `SlopedSpanCheckTests.cs`, `ValidateSpacesSlopedRoofIntegrationTests.cs`,
`native-test-inventory.txt` (4 new ids); `docs/Modeling-Guide.md`; this record.

**Validation.** Tested content `215c990`, local Windows, Release, native DLL rebuilt from this branch. Later commits change
only documentation.

| Suite | Result |
|---|---|
| Unit | 2548 passed, 0 failed |
| Grasshopper (not run by CI) | 88 passed, 0 failed |
| Integration, baseline comparison | 1167 tests: 1146 passed, 14 failed (known), 7 not run; matches baseline (exit 0) |

The integration suite ran as one process per test class (115 `.trx` files, all given to `Compare-NativeBaseline.ps1`).
`MESSAGE_CHANGED` warnings remain on 8 known solver failures; the solver is not changed here, and the base was not rerun
to compare the messages. Before the fix, 3 of the 4 new unit cases and 3 of the 4 new integration cases for flat rooms
failed. The other two passed by design or by chance: the unchanged sloped-room span, and the model moved to (120, 250),
where the offsets fall outside the room.

**Limitation.** Level datums are one list for the whole model. A flat floor or ceiling elsewhere, at a height inside a
room, can still make that room `IncorrectlyBounded`. This also applies to models without sloped roofs. Not run inside Rhino.

**Next step.** Owner review and CI. Do not merge before approval.
