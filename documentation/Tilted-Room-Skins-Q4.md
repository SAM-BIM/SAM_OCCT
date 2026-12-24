# Room skins on tilted buildings

Status: implemented on `claude/tilted-room-skins-q4`, based on `sow/2026-Q4` at `9dac14c`. Draft PR, awaiting independent review. Not merged.

## Problem

`RecoverRoomSkins` chose the cap and wall axes by world Z, so above about 20 degrees of tilt the box route found no cap axis and
fell back to the polyhedral route. That route needs facing walls to be coplanar-parallel within 1 µm, so slightly skewed walls lost
their neighbour. It also chose the 0.50 m wall or 0.15 m slab limit by world Z, so walls became slabs at larger tilts. No diagnostic
named the loss.

Tower input (209 panels) rotated about X or Y through (1, -12, 0), `RoomWorkflow.Solve`, rooms / shared walls / shared slabs:

| Tilt | Before, X | Before, Y | After, X and Y |
| --- | --- | --- | --- |
| 0, 19.9 | 31 / 23 / 10 | 31 / 23 / 10 | 31 / 23 / 10 |
| 20.1 | 31 / 19 / 10 | 31 / 19 / 10 | 31 / 23 / 10 |
| 30 | refused | refused | 31 / 23 / 10 |
| 45 | 31 / 18 / 11 | 31 / 1 / 20 | 31 / 23 / 10 |
| 60 | 31 / 18 / 11 | refused | 31 / 23 / 10 |
| 80 | 31 / 32 / 1 | 31 / 11 / 11 | 31 / 23 / 10 |
| 89 | not run | not run | 31 / 23 / 10 |

Total volume after the fix stays within 9712.8220 to 9712.8224 m³ at every tilt.

## Change

- `BuildingUp` returns the vertical that separates caps from walls. It is the normal shared by most floor panels, or most roof
  panels when there are no floors. World Z is kept unless the declared walls are measurably closer to parallel to that normal.
  Vertical walls over ramped floors or under pitched roofs therefore stay upright.
- The box, polyhedral and outline routes use that vertical for cap and wall limits. The box and polyhedral routes also use it for
  panel roles. The polyhedral route passes it to the excluded-panel report.
- A box room is convex, so its exposed panels are now oriented outward from the room centre. At exactly 45 degrees
  the SAM `Shell.Normal` inside test misread one roof in about 1 of 9 runs, and the ground convention then labelled it a floor.
- No port, GUID, default or diagnostic code changes.

Files: `Create/RecoverRoomSkins.cs`, `Create/RecoverPolygonalSkins.cs`, `BuildingUpTests.cs`, `DeclaredPanelRecoveryTests.cs`,
`native-test-inventory.txt`. Draft PR 112 also edits the inventory, on other lines. It edits none of the other files.

## Validation

Local, Release, SAM `74c67019`, SAM_Solver `a208875b`, native bridge built from `9dac14c`. Tested code: `208c57f`.

- The 63 new native cases (box, concave and outline rooms; axes X, Y and oblique; 19 to 89 degrees) ran on the old product code
  first: 41 failed (18 box, 14 concave, 9 outline). All 63 pass with the fix.
- Six repeats of the 63 cases passed. Panel IDs, and so the solve order, differ on every run.
- Unit tests 2,004 of 2,004, including 11 new. Native `DeclaredPanelRecoveryTests` 133 of 133. Ground, report and room-skin
  selection 100 of 100, which overlaps the previous set. No skips.
- Upright Tower and the existing TowerTilted input: panel types, areas, centroids, normals, constructions, room volumes, locations
  and diagnostics are identical to a `9dac14c` build (676 lines compared).
- Room-related Grasshopper tests 27 of 27, no skips.
- Not run locally: the full native suite. The hosted native check covers it.

```powershell
dotnet test Testing/SAM.OCCT.UnitTests -c Release
dotnet test Testing/SAM.OCCT.IntegrationTests -c Release --filter "FullyQualifiedName~DeclaredPanelRecovery|FullyQualifiedName~RecoveryGround"
```

The Tower input is machine-local: `IBPSA2027-SAM-OCCT/evidence-2026-12-23-towers/inputs/Tower-S02cavity-panel-input.sam`.

## Limits

- Tilts of 90 degrees or more are not supported. Up is the end of the axis with positive world Z.
- Detection needs declared floor or roof types and wall types. Otherwise world Z is used, as before.
- The outline and declared routes take panel types from SAM `UpdatePanelTypes`, which reads any panel more than 2 degrees off
  vertical as a floor or roof. Their shared boundaries are kept, but a shared wall can be labelled `FloorInternal` at any tilt.
- The polyhedral route still leaves facing walls apart, without a warning, when they are not parallel within 1 µm. This is
  independent of tilt.
- Ground contact still uses world z = 0.

## Next step

Independent review of the draft PR, then an owner decision on merging.
